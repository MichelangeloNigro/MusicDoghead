using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
public class RhythmGameController : MonoBehaviour
{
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
    [Header("Debug")]
    public bool showDebugGizmos = true;
    public bool showHitWindowGizmo = true;
    public bool showObstacleDebugLabels = true;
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
    public float travelTime = 2.0f;
    public float despawnAfterHitTime = 1.0f;

    [Header("Hit Windows")]
    public float perfectWindow = 0.05f;
    public float goodWindow = 0.10f;
    public float badWindow = 0.16f;

    [Header("Input Keys")]
    public KeyCode buttonAKey = KeyCode.Z;
    public KeyCode buttonBKey = KeyCode.X;
    public KeyCode upKey = KeyCode.UpArrow;
    public KeyCode downKey = KeyCode.DownArrow;

    [Header("Score")]
    public int perfectScore = 1000;
    public int goodScore = 600;
    public int badScore = 250;
    public int missPenalty = 0;
    [Header("Scoring")]
    public RhythmScoreSystem scoreSystem;

    public int Score { get; private set; }
    public int Combo { get; private set; }
    public int MaxCombo { get; private set; }

    private RhythmChart chart;
    private int nextEventIndex;

    private readonly List<RhythmObstacle> activeObstacles = new();

    private bool started;

    private void Start()
    {
        LoadChart();

        if (autoStart)
            StartSong();
    }
    private void Update()
    {
        if (!started)
            return;

        float songTime = audioSource.time;
        UpdateCurrentSection(songTime);
        SpawnDueObstacles(songTime);
        UpdateActiveObstacles(songTime);
        HandleInput(songTime);
        CleanupMissedObstacles(songTime);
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

        if (debugInputLock)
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

        Debug.Log($"Loaded chart with {chart.events.Count} events.");
    }

    private void StartSong()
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

        ResetRuntimeState();

        audioSource.Play();
        started = true;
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

        activeObstacles.Add(obstacle);
    }

    private Vector3 GetLaneOffset(string type)
    {
        return Vector3.zero;
        float laneSpacing = 1.2f;

        switch (type)
        {
            case "UP":
                return Vector3.up * laneSpacing;

            case "DOWN":
                return Vector3.down * laneSpacing;

            case "A":
                return Vector3.up * (laneSpacing * 0.35f);

            case "B":
                return Vector3.down * (laneSpacing * 0.35f);

            case "A_UP":
            case "B_UP":
                return Vector3.up * (laneSpacing * 1.5f);

            case "A_DOWN":
            case "B_DOWN":
                return Vector3.down * (laneSpacing * 1.5f);

            default:
                return Vector3.zero;
        }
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

        if ((pressedA || pressedUp) && holdingA && holdingUp)
            types.Add("A_UP");

        if ((pressedA || pressedDown) && holdingA && holdingDown)
            types.Add("A_DOWN");

        if ((pressedB || pressedUp) && holdingB && holdingUp)
            types.Add("B_UP");

        if ((pressedB || pressedDown) && holdingB && holdingDown)
            types.Add("B_DOWN");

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

        string judgement;
        int points;

        if (difference <= perfectWindow)
        {
            judgement = "Perfect";
            points = perfectScore;
        }
        else if (difference <= goodWindow)
        {
            judgement = "Good";
            points = goodScore;
        }
        else
        {
            judgement = "Bad";
            points = badScore;
        }
        if (judgement == "Perfect" || judgement == "Good")
        {
            pendingFreestyleInputs = 0;
        }
        if (scoreSystem != null)
        {
            if (judgement == "Perfect")
            {
                scoreSystem.RegisterJudgement(
                    RhythmJudgement.Perfect,
                    obstacle.Type,
                    difference,
                    perfectWindow,
                    goodWindow,
                    badWindow
                );
            }
            else if (judgement == "Good")
            {
                scoreSystem.RegisterJudgement(
                    RhythmJudgement.Good,
                    obstacle.Type,
                    difference,
                    perfectWindow,
                    goodWindow,
                    badWindow
                );
            }
            else
            {
                scoreSystem.RegisterJudgement(
                    RhythmJudgement.Bad,
                    obstacle.Type,
                    difference,
                    perfectWindow,
                    goodWindow,
                    badWindow
                );
            }
        }

        if (judgement == "Perfect" || judgement == "Good")
        {
            PlayObstacleSuccessSfx(obstacle.Type);
            Combo++;
        }
        else
        {
            PlayObstacleFailSfx(obstacle.Type);
            Combo = 0;
        }

        MaxCombo = Mathf.Max(MaxCombo, Combo);


        int realScore = scoreSystem != null ? scoreSystem.hiddenScore : Score;

        Debug.Log($"{judgement} {obstacle.Type} | diff: {difference:0.000}s | Score: {realScore} | Combo: {Combo}"); activeObstacles.Remove(obstacle);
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
            }
        }
    }

    private void MissObstacle(RhythmObstacle obstacle)
    {
        Combo = 0;
        Score = Mathf.Max(0, Score - missPenalty);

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
        Debug.Log($"Miss {obstacle.Type} | Score: {Score}");

        obstacle.Resolve();
        activeObstacles.Remove(obstacle);
        Destroy(obstacle.gameObject);
    }
    private void TryRegisterFreestyle(string reason)
    {
        if (Time.time - lastFreestyleTime < freestyleCooldown)
        {
            if (debugFreestyle)
                Debug.Log("Freestyle ignored: cooldown.");

            return;
        }

        if (pendingFreestyleInputs >= maxFreestyleInputsBeforeObstacle)
        {
            if (debugFreestyle)
                Debug.Log("Freestyle ignored: max pending freestyle reached.");

            return;
        }

        pendingFreestyleInputs++;
        lastFreestyleTime = Time.time;

        if (scoreSystem != null)
            scoreSystem.RegisterFreestyleInput();

        if (debugFreestyle)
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
            Combo = 0;

            if (debugFreestyle)
            {
                Debug.Log($"Wrong input too close to obstacle. No freestyle. diff={diff:0.000}s");
            }
        }
    }

    private void RegisterFreestyle()
    {
        if (scoreSystem != null)
            scoreSystem.RegisterFreestyleInput();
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

    public void EditorPlay()
    {
        if (audioSource == null)
            return;

        if (!started)
        {
            LoadChart();
            ResetRuntimeState();
            started = true;
        }

        audioSource.Play();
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
        audioSource.time = 0f;

        ResetRuntimeState();
        started = false;
    }

    public void EditorSeek(float time)
    {
        if (audioSource == null)
            return;

        bool wasPlaying = audioSource.isPlaying;

        time = Mathf.Clamp(time, 0f, SongDuration);

        audioSource.Pause();
        audioSource.time = time;

        ResetRuntimeState();
        RebuildStateAtTime(time);

        if (wasPlaying)
            audioSource.Play();

        started = true;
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
    private void ResetRuntimeState()
    {
        nextEventIndex = 0;

        for (int i = activeObstacles.Count - 1; i >= 0; i--)
        {
            if (activeObstacles[i] != null)
                Destroy(activeObstacles[i].gameObject);
        }

        activeObstacles.Clear();

        Score = 0;
        Combo = 0;
        MaxCombo = 0;

        if (scoreSystem != null)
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
        if (!showDebugGizmos)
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

        if (!showHitWindowGizmo || hitPoint == null)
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
    if (!showDebugGizmos || !showObstacleDebugLabels)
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