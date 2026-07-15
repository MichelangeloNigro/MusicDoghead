using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
public class RhythmGameController : MonoBehaviour
{
    public event Action SongStarted;
    public event Action SongStopped;
    public event Action SongEnded;

    [Header("Freestyle")]
    public float freestyleSafeDistanceFromObstacle = 0.30f;
    public float freestyleCooldown = 0.25f;
    public int maxFreestyleInputsBeforeObstacle = 3;
    public bool debugFreestyle = true;
    [Header("Input Lock")]
    public bool useInputLock = true;
    public float defaultActionLockTime = 0.18f;
    public float comboActionLockTime = 0.24f;
    public bool debugInputLock = false;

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
    [Header("Debug")]
    public bool showDebugGizmos = true;
    public bool showHitWindowGizmo = true;
    public bool showObstacleDebugLabels = true;
    public bool showRuntimeObstacleInputLabels = true;
    public float debugHitRadius = 0.35f;
    public Color debugSpawnColor = Color.gray;
    public Color debugHitColor = Color.cyan;
    public Color debugTravelLineColor = Color.white;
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

    public float LastResolvedSongTime { get; private set; }
    public float ChartTempo => chart != null ? chart.tempo : 0f;
    public bool IsSongEnded => songEndRaised;
    public bool IsAudioPlaying => audioSource != null && audioSource.isPlaying;
    public RhythmChart LoadedChart => chart;
    public IReadOnlyList<RhythmObstacle> ActiveObstacles => activeObstacles;
    public int ActiveObstacleCount => activeObstacles.Count;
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
        UpdateCurrentSection(songTime);
        SpawnDueObstacles(songTime);
        UpdateActiveObstacles(songTime);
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
                break;
            }
        }

        if (scoreSystem != null && CurrentSection != null)
        {
            scoreSystem.SetSongSection(CurrentSection.type, CurrentSection.energy);
        }
    }
    private bool IsInputLocked()
    {
        return useInputLock && Time.time < inputLockedUntil;
    }

    private void LockInputForAction(string inputType)
    {
        if (!useInputLock)
            return;

        float lockTime = inputType.Contains("_")
            ? comboActionLockTime
            : defaultActionLockTime;

        inputLockedUntil = Time.time + lockTime;

        if (RhythmDebugManager.ShouldLogInputLock(debugInputLock))
        {
            Debug.Log($"Input locked for {lockTime:0.000}s after {inputType}");
        }
    }
    private void PlayObstacleSuccessSfx(string obstacleType)
    {
        if (obstacleSfxSet == null || sfxAudioSource == null)
            return;

        AudioClip clip = obstacleSfxSet.GetSuccessClip(obstacleType);

        if (clip == null)
            return;

        sfxAudioSource.PlayOneShot(clip, sfxVolume);
    }

    private void PlayObstacleFailSfx(string obstacleType)
    {
        if (obstacleSfxSet == null || sfxAudioSource == null)
            return;

        AudioClip clip = obstacleSfxSet.GetFailClip(obstacleType);

        if (clip == null)
            return;

        sfxAudioSource.PlayOneShot(clip, sfxVolume);
    }
    private void LoadChart()
    {
        if (chartJson == null)
        {
            Debug.LogError("No chart JSON assigned.");
            return;
        }

        chart = JsonUtility.FromJson<RhythmChart>(chartJson.text);

        if (chart == null || chart.events == null)
        {
            Debug.LogError("Failed to load rhythm chart.");
            return;
        }

        chart.events.Sort((a, b) => a.time.CompareTo(b.time));

        if (autoAssignAudioClipFromChart)
            TryAssignAudioClipFromChart();

        Debug.Log($"Loaded chart with {chart.events.Count} events.");
    }

    private void TryAssignAudioClipFromChart()
    {
        if (audioSource == null || chart == null || string.IsNullOrWhiteSpace(chart.source))
            return;

        if (audioSource.clip != null && AudioClipMatchesChartSource(audioSource.clip, chart.source))
            return;

#if UNITY_EDITOR
        AudioClip clip = FindAudioClipForChartSource(chart.source);
        if (clip == null)
        {
            Debug.LogWarning($"Could not find AudioClip for chart source: {chart.source}", this);
            return;
        }

        audioSource.clip = clip;
        UnityEditor.EditorUtility.SetDirty(audioSource);
        Debug.Log($"Assigned song from chart JSON: {clip.name}", this);
#else
        Debug.LogWarning("Auto assigning songs from chart JSON uses the Unity editor AssetDatabase. Assign the AudioSource clip manually for builds.", this);
#endif
    }

    private static bool AudioClipMatchesChartSource(AudioClip clip, string source)
    {
        if (clip == null || string.IsNullOrWhiteSpace(source))
            return false;

        string sourceName = System.IO.Path.GetFileNameWithoutExtension(source);
        return string.Equals(clip.name, sourceName, StringComparison.OrdinalIgnoreCase);
    }

#if UNITY_EDITOR
    private static AudioClip FindAudioClipForChartSource(string source)
    {
        string normalizedSource = source.Replace('\\', '/');
        string projectRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, ".."))
            .Replace('\\', '/');

        if (System.IO.Path.IsPathRooted(normalizedSource) && normalizedSource.StartsWith(projectRoot))
        {
            string assetPath = normalizedSource.Substring(projectRoot.Length).TrimStart('/');
            AudioClip directClip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (directClip != null)
                return directClip;
        }

        if (normalizedSource.StartsWith("Assets/"))
        {
            AudioClip directClip = AssetDatabase.LoadAssetAtPath<AudioClip>(normalizedSource);
            if (directClip != null)
                return directClip;
        }

        string sourceName = System.IO.Path.GetFileNameWithoutExtension(source);
        string[] guids = AssetDatabase.FindAssets($"{sourceName} t:AudioClip");
        foreach (string guid in guids)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip != null && string.Equals(clip.name, sourceName, StringComparison.OrdinalIgnoreCase))
                return clip;
        }

        return null;
    }
#endif

    private void StartSong(bool resetScore = true)
    {
        if (audioSource == null)
        {
            Debug.LogError("No AudioSource assigned.");
            return;
        }

        if (chart == null)
        {
            Debug.LogError("No chart loaded.");
            return;
        }

        ResetRuntimeState(resetScore);

        audioSource.Play();
        started = true;
        songEndRaised = false;
        SongStarted?.Invoke();
    }
    private float GetTravelTimeForEvent(RhythmEvent rhythmEvent)
    {
        if (rhythmEvent.travelTime > 0f)
            return rhythmEvent.travelTime;

        return travelTime;
    }
    private void SpawnDueObstacles(float songTime)
    {
        while (nextEventIndex < chart.events.Count)
        {
            RhythmEvent rhythmEvent = chart.events[nextEventIndex];

            float eventTravelTime = GetTravelTimeForEvent(rhythmEvent);
            float spawnTime = rhythmEvent.time - eventTravelTime;
            if (songTime < spawnTime)
                break;

            SpawnObstacle(rhythmEvent);

            nextEventIndex++;
        }
    }

    private void SpawnObstacle(RhythmEvent rhythmEvent)
    {
        if (prefabSet == null)
        {
            Debug.LogError("No obstacle prefab set assigned.");
            return;
        }

        if (spawnPoint == null || hitPoint == null)
        {
            Debug.LogError("Spawn Point and Hit Point must both be assigned.");
            return;
        }

        GameObject prefab = prefabSet.GetPrefab(rhythmEvent.type);

        if (prefab == null)
        {
            Debug.LogWarning($"No prefab assigned for obstacle type: {rhythmEvent.type}");
            return;
        }

        Vector3 spawnPosition = spawnPoint.position + GetLaneOffset(rhythmEvent.type);
        Vector3 hitPosition = hitPoint.position + GetLaneOffset(rhythmEvent.type);

        GameObject instance = Instantiate(
            prefab,
            spawnPosition,
            Quaternion.identity,
            obstacleParent
        );

        RhythmObstacle obstacle = instance.GetComponent<RhythmObstacle>();

        if (obstacle == null)
        {
            obstacle = instance.AddComponent<RhythmObstacle>();
        }

        float eventTravelTime = GetTravelTimeForEvent(rhythmEvent);

        obstacle.Initialize(
            rhythmEvent,
            spawnPosition,
            hitPosition,
            eventTravelTime
        );

        obstacle.SetRuntimeDebugLabel(GetRuntimeInputLabel(rhythmEvent.type));
        // Store only the controller/local preference here. RhythmDebugManager is
        // checked every time the label draws, so existing obstacles respond when
        // debug is disabled and re-enabled.
        obstacle.SetRuntimeDebugLabelVisible(showRuntimeObstacleInputLabels);

        activeObstacles.Add(obstacle);
    }

    private string GetRuntimeInputLabel(string type)
    {
        string a = buttonAKey.ToString();
        string b = buttonBKey.ToString();
        string up = upKey == KeyCode.UpArrow ? "↑" : upKey.ToString();
        string down = downKey == KeyCode.DownArrow ? "↓" : downKey.ToString();

        switch (type)
        {
            case "A": return a;
            case "B": return b;
            case "UP": return up;
            case "DOWN": return down;
            case "A_B": return $"{a}+{b}";
            case "A_UP": return $"{a}+{up}";
            case "A_DOWN": return $"{a}+{down}";
            case "B_UP": return $"{b}+{up}";
            case "B_DOWN": return $"{b}+{down}";
            default: return type;
        }
    }

    private Vector3 GetLaneOffset(string type)
    {
        // Keep the method as the single extension point for future lane layouts.
        return Vector3.zero;
    }

    private void UpdateActiveObstacles(float songTime)
    {
        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle != null && !obstacle.Resolved)
            {
                obstacle.UpdatePosition(songTime);
            }
        }
    }

    private void HandleInput(float songTime)
    {
        if (IsInputLocked())
            return;
        bool pressedA = Input.GetKeyDown(buttonAKey);
        bool pressedB = Input.GetKeyDown(buttonBKey);
        bool pressedUp = Input.GetKeyDown(upKey);
        bool pressedDown = Input.GetKeyDown(downKey);

        if (!pressedA && !pressedB && !pressedUp && !pressedDown)
            return;

        // Human combo presses rarely land on the exact same rendered frame. If the
        // first half belongs to a currently hittable combo, wait for its partner
        // instead of scoring an empty single input and locking out the second key.
        if (ShouldDeferForNearbyCombo(songTime, pressedA, pressedB, pressedUp, pressedDown))
            return;

        List<string> pressedTypes = GetPressedTypes(pressedA, pressedB, pressedUp, pressedDown);
        if (pressedTypes.Count > 0)
        {
            LockInputForAction(pressedTypes[0]);
        }
        bool hitSomething = false;

        foreach (string inputType in pressedTypes)
        {
            RhythmObstacle obstacle = FindBestMatchingObstacle(inputType, songTime);

            if (obstacle != null)
            {
                HitObstacle(obstacle, songTime);
                hitSomething = true;
            }
        }

        if (!hitSomething)
        {
            OnEmptyInput();
        }
    }

    private List<string> GetPressedTypes(bool pressedA, bool pressedB, bool pressedUp, bool pressedDown)
    {
        List<string> types = new();

        bool holdingA = Input.GetKey(buttonAKey);
        bool holdingB = Input.GetKey(buttonBKey);
        bool holdingUp = Input.GetKey(upKey);
        bool holdingDown = Input.GetKey(downKey);

        if ((pressedA || pressedB) && holdingA && holdingB)
            return new List<string> { "A_B" };

        if ((pressedA || pressedUp) && holdingA && holdingUp)
            return new List<string> { "A_UP" };

        if ((pressedA || pressedDown) && holdingA && holdingDown)
            return new List<string> { "A_DOWN" };

        if ((pressedB || pressedUp) && holdingB && holdingUp)
            return new List<string> { "B_UP" };

        if ((pressedB || pressedDown) && holdingB && holdingDown)
            return new List<string> { "B_DOWN" };

        if (pressedA)
            types.Add("A");

        if (pressedB)
            types.Add("B");

        if (pressedUp)
            types.Add("UP");

        if (pressedDown)
            types.Add("DOWN");

        return types;
    }

    private bool ShouldDeferForNearbyCombo(
        float songTime,
        bool pressedA,
        bool pressedB,
        bool pressedUp,
        bool pressedDown)
    {
        bool holdingA = Input.GetKey(buttonAKey);
        bool holdingB = Input.GetKey(buttonBKey);
        bool holdingUp = Input.GetKey(upKey);
        bool holdingDown = Input.GetKey(downKey);

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle == null || obstacle.Resolved ||
                Mathf.Abs(songTime - obstacle.HitTime) > badWindow)
                continue;

            switch (obstacle.Type)
            {
                case "A_B":
                    if ((pressedA && !holdingB) || (pressedB && !holdingA)) return true;
                    break;
                case "A_UP":
                    if ((pressedA && !holdingUp) || (pressedUp && !holdingA)) return true;
                    break;
                case "A_DOWN":
                    if ((pressedA && !holdingDown) || (pressedDown && !holdingA)) return true;
                    break;
                case "B_UP":
                    if ((pressedB && !holdingUp) || (pressedUp && !holdingB)) return true;
                    break;
                case "B_DOWN":
                    if ((pressedB && !holdingDown) || (pressedDown && !holdingB)) return true;
                    break;
            }
        }

        return false;
    }

    private RhythmObstacle FindBestMatchingObstacle(string inputType, float songTime)
    {
        RhythmObstacle bestObstacle = null;
        float bestDifference = float.MaxValue;

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle == null || obstacle.Resolved)
                continue;

            if (obstacle.Type != inputType)
                continue;

            float difference = Mathf.Abs(songTime - obstacle.HitTime);

            if (difference <= badWindow && difference < bestDifference)
            {
                bestDifference = difference;
                bestObstacle = obstacle;
            }
        }

        return bestObstacle;
    }

    private void HitObstacle(RhythmObstacle obstacle, float songTime)
    {
        float difference = Mathf.Abs(songTime - obstacle.HitTime);

        RhythmJudgement judgement;
        if (difference <= perfectWindow)
        {
            judgement = RhythmJudgement.Perfect;
        }
        else if (difference <= goodWindow)
        {
            judgement = RhythmJudgement.Good;
        }
        else
        {
            judgement = RhythmJudgement.Bad;
        }
        bool successfulHit = judgement is RhythmJudgement.Perfect or RhythmJudgement.Good;

        if (successfulHit)
        {
            pendingFreestyleInputs = 0;
        }
        if (scoreSystem != null)
            scoreSystem.RegisterJudgement(
                judgement,
                obstacle.Type,
                difference,
                perfectWindow,
                goodWindow,
                badWindow
            );
        if (successfulHit)
        {
            PlayObstacleSuccessSfx(obstacle.Type);
        }
        else
        {
            PlayObstacleFailSfx(obstacle.Type);
        }

        int score = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        int streak = scoreSystem != null ? scoreSystem.clearStreak : 0;
        if (RhythmDebugManager.ShouldLogGameplayEvents())
            Debug.Log($"{judgement} {obstacle.Type} | diff: {difference:0.000}s | Score: {score} | Streak: {streak}");

        obstacle.Resolve();
        LastResolvedSongTime = songTime;
        activeObstacles.Remove(obstacle);
        Destroy(obstacle.gameObject);
    }
    private void CleanupMissedObstacles(float songTime)
    {
        for (int i = activeObstacles.Count - 1; i >= 0; i--)
        {
            RhythmObstacle obstacle = activeObstacles[i];

            if (obstacle == null)
            {
                activeObstacles.RemoveAt(i);
                continue;
            }

            if (obstacle.Resolved)
            {
                activeObstacles.RemoveAt(i);
                continue;
            }

            if (songTime > obstacle.HitTime + badWindow)
            {
                MissObstacle(obstacle);
                if (!started)
                    break;
            }
        }
    }

    private void MissObstacle(RhythmObstacle obstacle)
    {
        if (scoreSystem != null)
        {
            scoreSystem.RegisterJudgement(
                RhythmJudgement.Miss,
                obstacle.Type,
                badWindow,
                perfectWindow,
                goodWindow,
                badWindow
            );
        }

        PlayObstacleFailSfx(obstacle.Type);
        pendingFreestyleInputs = 0;
        int score = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        if (RhythmDebugManager.ShouldLogGameplayEvents())
            Debug.Log($"Miss {obstacle.Type} | Score: {score}");

        obstacle.Resolve();
        LastResolvedSongTime = obstacle.HitTime;
        activeObstacles.Remove(obstacle);
        Destroy(obstacle.gameObject);
    }
    private void TryRegisterFreestyle(string reason)
    {
        if (Time.time - lastFreestyleTime < freestyleCooldown)
        {
            if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
                Debug.Log("Freestyle ignored: cooldown.");

            return;
        }

        if (pendingFreestyleInputs >= maxFreestyleInputsBeforeObstacle)
        {
            if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
                Debug.Log("Freestyle ignored: max pending freestyle reached.");

            return;
        }

        pendingFreestyleInputs++;
        lastFreestyleTime = Time.time;

        if (scoreSystem != null)
            scoreSystem.RegisterFreestyleInput();

        if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
            Debug.Log($"Freestyle +1 ({reason}) | pending={pendingFreestyleInputs}");
    }
    private void OnEmptyInput()
    {
        RhythmObstacle nearest = FindNearestObstacle(audioSource.time);

        if (nearest == null)
        {
            TryRegisterFreestyle("no nearby obstacle");
            return;
        }

        float diff = Mathf.Abs(audioSource.time - nearest.HitTime);

        if (diff > freestyleSafeDistanceFromObstacle)
        {
            TryRegisterFreestyle($"safe distance {diff:0.000}s");
        }
        else
        {
            if (scoreSystem != null)
                scoreSystem.RegisterWrongInput();

            if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
            {
                Debug.Log($"Wrong input too close to obstacle. No freestyle. diff={diff:0.000}s");
            }
        }
    }

    public bool IsStarted => started;

    public float SongTime
    {
        get
        {
            if (audioSource == null)
                return 0f;

            return audioSource.time;
        }
    }

    public float SongDuration
    {
        get
        {
            if (audioSource == null || audioSource.clip == null)
                return 0f;

            return audioSource.clip.length;
        }
    }

    public void PlayChart(TextAsset newChart, AudioClip songClip)
    {
        PlayChartInternal(newChart, songClip, true);
    }

    public void PlayChartContinuingScore(TextAsset newChart, AudioClip songClip)
    {
        // Playlist tracks are scored individually. Evolution/session state lives
        // outside the controller and remains intact while scoring starts fresh.
        PlayChartInternal(newChart, songClip, true);
    }

    private void PlayChartInternal(TextAsset newChart, AudioClip songClip, bool resetScore)
    {
        if (newChart == null || audioSource == null)
            return;

        audioSource.Stop();
        chartJson = newChart;
        if (songClip != null)
            audioSource.clip = songClip;

        LoadChart();
        if (chart == null || audioSource.clip == null)
        {
            Debug.LogError("The selected chart or its AudioClip could not be loaded.", this);
            return;
        }

        StartSong(resetScore);
    }

    public void StopForGameOver()
    {
        if (audioSource != null)
            audioSource.Stop();

        for (int i = activeObstacles.Count - 1; i >= 0; i--)
            if (activeObstacles[i] != null)
                Destroy(activeObstacles[i].gameObject);

        activeObstacles.Clear();
        started = false;
        songEndRaised = true;
        SongStopped?.Invoke();
    }

    public void DebugEndSongImmediately()
    {
        if (songEndRaised)
            return;

        StopSongWithoutReset();
        songEndRaised = true;
        SongEnded?.Invoke();
    }

    public void DebugPerfectClearRemainingSong()
    {
        if (chart?.events == null || scoreSystem == null)
            return;

        foreach (RhythmObstacle obstacle in activeObstacles.ToArray())
        {
            if (obstacle == null || obstacle.Resolved)
                continue;
            scoreSystem.RegisterJudgement(RhythmJudgement.Perfect, obstacle.Type, 0f, perfectWindow, goodWindow, badWindow);
        }

        for (int i = nextEventIndex; i < chart.events.Count; i++)
            scoreSystem.RegisterJudgement(RhythmJudgement.Perfect, chart.events[i].type, 0f, perfectWindow, goodWindow, badWindow);

        nextEventIndex = chart.events.Count;
        DebugEndSongImmediately();
    }

    private void StopSongWithoutReset()
    {
        if (audioSource != null)
            audioSource.Stop();
        for (int i = activeObstacles.Count - 1; i >= 0; i--)
            if (activeObstacles[i] != null)
                Destroy(activeObstacles[i].gameObject);
        activeObstacles.Clear();
        started = false;
    }

    public void EditorPlay()
    {
        if (audioSource == null)
            return;

        if (chart == null)
            LoadChart();

        if (chart == null)
            return;

        if (!started)
        {
            float resumeTime = Mathf.Clamp(audioSource.time, 0f, SongDuration);
            ResetRuntimeState();
            ApplyAudioTime(resumeTime);
            RebuildStateAtTime(resumeTime);
            UpdateCurrentSection(resumeTime);
            started = true;
            songEndRaised = false;
        }

        audioSource.Play();
        songEndRaised = false;
        SongStarted?.Invoke();
    }

    public void EditorPause()
    {
        if (audioSource == null)
            return;

        audioSource.Pause();
    }

    public void EditorStop()
    {
        if (audioSource == null)
            return;

        audioSource.Stop();
        ApplyAudioTime(0f);

        ResetRuntimeState();
        CurrentSection = null;
        UpdateCurrentSection(0f);
        started = false;
        SongStopped?.Invoke();
    }

    public void EditorSeek(float time)
    {
        if (audioSource == null)
            return;

        if (chart == null)
            LoadChart();

        bool wasPlaying = audioSource.isPlaying;
        bool shouldRemainStarted = started || wasPlaying;

        time = Mathf.Clamp(time, 0f, SongDuration);

        // Stop before setting the time so play-mode scrubbing changes the audible
        // runtime AudioSource instead of fighting the old playhead for a frame.
        audioSource.Stop();
        ApplyAudioTime(time);

        ResetRuntimeState();
        RebuildStateAtTime(time);
        UpdateCurrentSection(time);

        started = shouldRemainStarted;
        songEndRaised = false;

        if (wasPlaying)
        {
            audioSource.Play();
            SongStarted?.Invoke();
        }
        else
        {
            audioSource.Pause();
        }
    }

    private void ApplyAudioTime(float time)
    {
        if (audioSource == null)
            return;

        if (audioSource.clip != null)
            time = Mathf.Clamp(time, 0f, Mathf.Max(0f, audioSource.clip.length - 0.001f));
        else
            time = Mathf.Max(0f, time);

        try
        {
            audioSource.time = time;
        }
        catch (Exception)
        {
            if (audioSource.clip == null)
                return;
        }

        if (audioSource.clip == null)
            return;

        try
        {
            int sample = Mathf.Clamp(
                Mathf.RoundToInt(time * audioSource.clip.frequency),
                0,
                Mathf.Max(0, audioSource.clip.samples - 1)
            );
            audioSource.timeSamples = sample;
        }
        catch (Exception)
        {
            // Some compressed/streaming clips do not allow setting timeSamples.
            // In that case AudioSource.time above is the authoritative seek.
        }
    }

    public void SetRuntimeObstacleLabelsVisible(bool visible)
    {
        showRuntimeObstacleInputLabels = visible;

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle != null)
                obstacle.SetRuntimeDebugLabelVisible(visible);
        }
    }

    private RhythmObstacle FindNearestObstacle(float songTime)
    {
        RhythmObstacle nearest = null;
        float bestDifference = float.MaxValue;

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle == null || obstacle.Resolved)
                continue;

            float difference = Mathf.Abs(songTime - obstacle.HitTime);

            if (difference < bestDifference)
            {
                bestDifference = difference;
                nearest = obstacle;
            }
        }

        return nearest;
    }
    private void ResetRuntimeState(bool resetScore = true)
    {
        nextEventIndex = 0;
        songEndRaised = false;
        LastResolvedSongTime = 0f;

        for (int i = activeObstacles.Count - 1; i >= 0; i--)
        {
            if (activeObstacles[i] != null)
                Destroy(activeObstacles[i].gameObject);
        }

        activeObstacles.Clear();

        if (resetScore && scoreSystem != null)
            scoreSystem.ResetScore();
    }

    private void RebuildStateAtTime(float songTime)
    {
        if (chart == null || chart.events == null)
            return;

        nextEventIndex = 0;

        while (nextEventIndex < chart.events.Count)
        {
            RhythmEvent rhythmEvent = chart.events[nextEventIndex];

            float eventTravelTime = GetTravelTimeForEvent(rhythmEvent);
            float spawnTime = rhythmEvent.time - eventTravelTime;

            if (rhythmEvent.time < songTime)
            {
                nextEventIndex++;
                continue;
            }

            if (spawnTime <= songTime && songTime <= rhythmEvent.time + badWindow)
            {
                SpawnObstacle(rhythmEvent);
            }

            if (spawnTime > songTime)
                break;

            nextEventIndex++;
        }

        UpdateActiveObstacles(songTime);
    }
    private void OnDrawGizmos()
    {
        if (!RhythmDebugManager.SceneGizmosEnabled(showDebugGizmos))
            return;

        if (spawnPoint != null)
        {
            Gizmos.color = debugSpawnColor;
            Gizmos.DrawWireSphere(spawnPoint.position, 0.25f);
            Gizmos.DrawLine(
                spawnPoint.position + Vector3.up * 0.5f,
                spawnPoint.position + Vector3.down * 0.5f
            );
        }

        if (hitPoint != null)
        {
            Gizmos.color = debugHitColor;
            Gizmos.DrawWireSphere(hitPoint.position, debugHitRadius);
            Gizmos.DrawLine(
                hitPoint.position + Vector3.up * 1f,
                hitPoint.position + Vector3.down * 1f
            );
            Gizmos.DrawLine(
                hitPoint.position + Vector3.left * 0.35f,
                hitPoint.position + Vector3.right * 0.35f
            );
        }

        if (spawnPoint != null && hitPoint != null)
        {
            Gizmos.color = debugTravelLineColor;
            Gizmos.DrawLine(spawnPoint.position, hitPoint.position);
        }

        if (!RhythmDebugManager.HitWindowGizmoEnabled(showHitWindowGizmo) || hitPoint == null)
            return;

        Gizmos.color = new Color(0f, 1f, 1f, 0.25f);
        Gizmos.DrawWireCube(
            hitPoint.position,
            new Vector3(0.15f, 3f, 0.15f)
        );
    }
#if UNITY_EDITOR
private void OnDrawGizmosSelected()
{
    if (!RhythmDebugManager.SceneGizmosEnabled(showDebugGizmos) ||
        !RhythmDebugManager.ObstacleGizmoLabelsEnabled(showObstacleDebugLabels))
        return;

    if (activeObstacles == null)
        return;

    float songTime = 0f;

    if (Application.isPlaying && audioSource != null)
        songTime = audioSource.time;

    foreach (RhythmObstacle obstacle in activeObstacles)
    {
        if (obstacle == null)
            continue;

        float diff = obstacle.HitTime - songTime;

        string label =
            $"{obstacle.Type}\n" +
            $"hit: {obstacle.HitTime:0.000}s\n" +
            $"in: {diff:0.000}s";

        Handles.Label(
            obstacle.transform.position + Vector3.up * 0.5f,
            label
        );
    }
}
#endif
}
