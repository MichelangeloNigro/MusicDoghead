using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
public partial class RhythmGameController : MonoBehaviour
{
    public event Action SongStarted;
    public event Action SongStopped;
    public event Action SongEnded;
    public event Action<string> InputPressed;

    [Header("Freestyle")]
    public float freestyleSafeDistanceFromObstacle = 0.30f;
    public float freestyleCooldown = 0.25f;
    public int maxFreestyleInputsBeforeObstacle = 3;
    [Header("Input Lock")]
    public bool useInputLock = true;
    public float defaultActionLockTime = 0.18f;
    public float comboActionLockTime = 0.24f;

    private float inputLockedUntil = 0f;
    private float lastFreestyleTime = -999f;
    private int pendingFreestyleInputs = 0;
    public RhythmSection CurrentSection { get; private set; }
    [Header("SFX")]
    public ObstacleSfxSet obstacleSfxSet;
    public AudioSource sfxAudioSource;
    public float sfxVolume = 1f;
    [Header("Runtime")]
    public bool autoStart = true;
    [Header("Song")]
    public AudioSource audioSource;
    public TextAsset chartJson;
    public bool autoAssignAudioClipFromChart = true;
    [Header("Obstacles")]
    public ObstaclePrefabSet prefabSet;
    public Transform spawnPoint;
    public Transform hitPoint;
    public Transform obstacleParent;

    [Header("Timing")]
    public float travelTime = 2.8f;

    [Header("Hit Windows")]
    public float perfectWindow = 0.05f;
    public float goodWindow = 0.10f;
    public float badWindow = 0.16f;

    [Header("Input Keys")]
    public KeyCode buttonAKey = KeyCode.Z;
    public KeyCode buttonBKey = KeyCode.X;
    public KeyCode upKey = KeyCode.UpArrow;
    public KeyCode downKey = KeyCode.DownArrow;

    [Header("Scoring")]
    public RhythmScoreSystem scoreSystem;

    private RhythmChart chart;
    private int nextEventIndex;

    private readonly List<RhythmObstacle> activeObstacles = new();

    private bool started;
    private bool songEndRaised;
    private bool runtimeStatePrepared;
    private bool preparedResetScore;

    public float LastResolvedSongTime { get; private set; }
    public float ChartTempo => chart != null ? chart.tempo : 0f;
    public bool IsSongEnded => songEndRaised;
    public bool IsAudioPlaying => audioSource != null && audioSource.isPlaying;
    public RhythmChart LoadedChart => chart;
    public IReadOnlyList<RhythmObstacle> ActiveObstacles => activeObstacles;
    public int ActiveObstacleCount => activeObstacles.Count;
    private RhythmTrackLineController TrackLineController;
    private bool audioPlayedThisRun;
    public float TimeUntilNextObstacle
    {
        get
        {
            if (chart?.events == null || nextEventIndex >= chart.events.Count)
                return float.PositiveInfinity;

            return Mathf.Max(0f, chart.events[nextEventIndex].time - SongTime);
        }
    }

    private void Start()
    {
        TrackLineController = FindObjectsByType<RhythmTrackLineController>()[0];

        if (scoreSystem == null)
            Debug.LogError("RhythmGameController requires a RhythmScoreSystem.", this);

        LoadChart();

        if (autoStart)
            StartSong();
    }
    private void Update()
    {
        if (RhythmArcadeFlow.IsGameplayPaused)
            return;

        if (!started)
            return;

        float songTime = audioSource.time;

        if (audioSource != null)
        {
            if (audioSource.isPlaying)
            {
                audioPlayedThisRun = true;
            }
            else if (audioPlayedThisRun && audioSource.clip != null && songTime <= 0.001f)
            {
                // Some runtime-loaded/compressed clips reset AudioSource.time to 0
                // when they naturally finish. Treat that as clip end.
                songTime = audioSource.clip.length;
            }
        }
        UpdateCurrentSection(songTime);
        SpawnDueObstacles(songTime);
        UpdateActiveObstacles(songTime);
        ProcessDebugAutoPerfectNotes(songTime);
        if (!started)
            return;
        HandleInput(songTime);
        if (!started)
            return;
        CleanupMissedObstacles(songTime);
        if (!started)
            return;
        CheckForSongEnd(songTime);
    }

    private void CheckForSongEnd(float songTime)
    {
        if (songEndRaised || audioSource == null || audioSource.clip == null)
            return;

        if (!audioSource.isPlaying && songTime >= audioSource.clip.length - 0.05f)
        {
            songEndRaised = true;
            started = false;
            SongEnded?.Invoke();
        }
    }
    private void UpdateCurrentSection(float songTime)
    {
        CurrentSection = null;

        if (chart == null || chart.sections == null)
            return;

        foreach (RhythmSection section in chart.sections)
        {
            if (songTime >= section.start && songTime <= section.end)
            {
                CurrentSection = section;
                switch (section.type)
                {
                    case "calm": TrackLineController.SetState(RhythmTrackLineState.Calm); break;
                    case "normal": TrackLineController.SetState(RhythmTrackLineState.Vibrating); break;
                    case "chorus": TrackLineController.SetState(RhythmTrackLineState.Excited); break;
                    case "chaotic": TrackLineController.SetState(RhythmTrackLineState.Danger); break;

                }
                break;
            }
        }

        if (scoreSystem != null && CurrentSection != null)
        {
            scoreSystem.SetSongSection(CurrentSection.type, CurrentSection.energy);
        }
    }
}
