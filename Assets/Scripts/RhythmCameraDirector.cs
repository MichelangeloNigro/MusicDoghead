using System;
using System.Collections;
using UnityEngine;

[Serializable]
public class RhythmCameraShot
{
    public string name = "Shot";
    [Range(-180f, 180f)] public float yaw;
    [Range(-75f, 75f)] public float pitch;
    [Range(-45f, 45f)] public float roll;
    [Min(0.1f)] public float distance = 10f;
    [Range(0.35f, 2f)] public float zoom = 1f;
    public Vector2 framingOffset = new(2f, 0f);

    public RhythmCameraShot Copy()
    {
        return (RhythmCameraShot)MemberwiseClone();
    }
}

[RequireComponent(typeof(Camera))]
public class RhythmCameraDirector : MonoBehaviour
{
    private struct RhythmCameraPose
    {
        public Vector3 position;
        public Quaternion rotation;
        public float zoom;

        public RhythmCameraPose(Vector3 position, Quaternion rotation, float zoom)
        {
            this.position = position;
            this.rotation = rotation;
            this.zoom = zoom;
        }
    }

    [Header("References")]
    [SerializeField] private RhythmGameController gameController;
    [SerializeField] private Transform character;

    [Header("Camera Change Rules")]
    [Tooltip("When the song starts, play one orbit before settling into the first persistent angle.")]
    [SerializeField] private bool playOpeningOrbit = true;

    [Tooltip("Minimum real seconds to hold an angle after any orbit or shot transition.")]
    [SerializeField, Min(0f)] private float minimumSecondsBetweenShots = 45f;

    [Tooltip("Minimum song seconds before section-based camera changes are allowed after the opening orbit.")]
    [SerializeField, Min(0f)] private float minimumSongTimeBeforeSectionCuts = 30f;

    [Tooltip("Prefer changing camera when the generated chart section changes, for example normal -> chorus.")]
    [SerializeField] private bool changeOnSectionChange = true;

    [Tooltip("If enabled, long empty gameplay gaps can trigger an orbit, but still obey the big cooldown and end-of-song guards.")]
    [SerializeField] private bool allowLongPauseOrbit = false;

    [Tooltip("How long a gap with no active or upcoming obstacle must be before a pause orbit is allowed.")]
    [SerializeField, Min(0f)] private float longPauseDelay = 6f;

    [Tooltip("Only count a pause if the next obstacle is at least this far away.")]
    [SerializeField, Min(0f)] private float minimumPauseTimeRemaining = 2.5f;

    [Header("Gameplay Safety")]
    [Tooltip("Prevents camera angle transitions while the player is reading or hitting obstacles. Section zoom still works.")]
    [SerializeField] private bool avoidAngleCutsNearObstacles = true;

    [Tooltip("A camera angle change is blocked if the next obstacle will arrive sooner than this many song seconds.")]
    [SerializeField, Min(0f)] private float minimumSecondsUntilNextObstacleForAngleCut = 1.75f;

    [Tooltip("A camera angle change is blocked for this many song seconds after the latest hit, bad, or miss.")]
    [SerializeField, Min(0f)] private float minimumSecondsAfterResolvedObstacleForAngleCut = 0.75f;

    [Header("Section Zoom Cue")]
    [Tooltip("Adds a slow zoom drift based on the current generated song section. This does not trigger angle cuts and can run even when obstacles are nearby.")]
    [SerializeField] private bool useSectionZoomCue = true;

    [Tooltip("Camera zoom multiplier during calm sections. Higher values are wider/farther away.")]
    [SerializeField, Range(0.75f, 1.35f)] private float calmSectionZoom = 1.08f;

    [Tooltip("Camera zoom multiplier during normal sections.")]
    [SerializeField, Range(0.75f, 1.35f)] private float normalSectionZoom = 1.00f;

    [Tooltip("Camera zoom multiplier during chorus sections. Lower values are closer/more intense.")]
    [SerializeField, Range(0.75f, 1.35f)] private float chorusSectionZoom = 0.94f;

    [Tooltip("Camera zoom multiplier during chaotic sections. Lower values are closer/more intense.")]
    [SerializeField, Range(0.75f, 1.35f)] private float chaoticSectionZoom = 0.88f;

    [Tooltip("How many seconds the section zoom takes to drift toward the new value. Large values make it very subtle.")]
    [SerializeField, Min(0.1f)] private float sectionZoomSmoothSeconds = 20f;

    [Header("Song End Rules")]
    [Tooltip("After the song ends or is stopped, do not start/continue cinematic camera moves.")]
    [SerializeField] private bool stopCameraMovesAfterSongEnd = true;

    [Tooltip("Do not start an orbit or angle cut if the song has less than this many seconds remaining.")]
    [SerializeField, Min(0f)] private float minimumSongTimeRemainingForCameraMove = 4f;

    [Tooltip("If the last chart obstacle has already passed and there is no next obstacle, do not use that empty tail as a pause orbit trigger.")]
    [SerializeField] private bool preventPauseOrbitAfterFinalObstacle = true;

    [Header("Persistent 3D Shots")]
    [SerializeField] private RhythmCameraShot[] shots =
    {
        new() { name = "Low Left", yaw = -18f, pitch = -18f, roll = -5f, distance = 9f, zoom = 0.8f, framingOffset = new Vector2(2.2f, -0.4f) },
        new() { name = "High Wide", yaw = 15f, pitch = 24f, roll = 4f, distance = 13f, zoom = 1.3f, framingOffset = new Vector2(2.5f, 0.5f) },
        new() { name = "Front Close", yaw = 0f, pitch = 2f, roll = 0f, distance = 7f, zoom = 0.65f, framingOffset = new Vector2(2f, 0f) },
        new() { name = "Back Right", yaw = 165f, pitch = 10f, roll = 8f, distance = 11f, zoom = 1.05f, framingOffset = new Vector2(-2f, 0.2f) },
        new() { name = "Tilted Wide", yaw = -35f, pitch = 15f, roll = -12f, distance = 14f, zoom = 1.4f, framingOffset = new Vector2(2.8f, 0.4f) }
    };
    [SerializeField, Min(0.05f)] private float shotTransitionDuration = 7f;

    [Header("Orbit")]
    [Tooltip("Experimental. Usually keep this OFF. When OFF, the opening orbit starts from Default Orbit Shot, which is safer and keeps focus/framing stable.")]
    [SerializeField] private bool openingOrbitStartsFromCurrentCameraPose = false;

    [SerializeField] private RhythmCameraShot defaultOrbitShot = new()
    {
        name = "Default Orbit Start",
        yaw = 0f,
        pitch = 0f,
        roll = 0f,
        distance = 10f,
        zoom = 1f,
        framingOffset = new Vector2(2f, 0f)
    };
    [SerializeField, Min(0.05f)] private float returnToDefaultDuration = 2.5f;
    [SerializeField, Min(0.5f)] private float orbitDuration = 7f;
    [SerializeField, Range(90f, 540f)] private float orbitDegrees = 270f;
    [SerializeField, Range(0f, 60f)] private float orbitPitchAmount = 28f;
    [SerializeField, Range(0.2f, 1f)] private float orbitClosestZoom = 0.55f;

    private Camera controlledCamera;
    private float baseOrthographicSize;
    private float baseFieldOfView;
    private RhythmCameraShot persistentShot;
    private float lastCameraMoveTime = float.NegativeInfinity;
    private bool directedPoseActive;
    private bool cinematicRunning;
    private bool openingOrbitPlayed;
    private bool wasStarted;
    private bool songEnded;
    private string lastSectionType = string.Empty;
    private int lastShotIndex = -1;
    private float currentSectionZoom = 1f;
    private Coroutine activeCinematic;

    public string CameraChangeCountdownText
    {
        get
        {
            if (cinematicRunning)
                return "Camera: changing angle...";
            if (gameController == null || !gameController.IsStarted)
                return "Camera: waiting for song";
            if (songEnded)
                return "Camera: song ended";
            if (!openingOrbitPlayed && playOpeningOrbit)
                return "Camera: opening orbit";

            float cooldown = Mathf.Max(0f, minimumSecondsBetweenShots - (Time.time - lastCameraMoveTime));
            float openingGuard = Mathf.Max(0f, minimumSongTimeBeforeSectionCuts - gameController.SongTime);
            float remaining = Mathf.Max(cooldown, openingGuard);
            if (remaining > 0f)
                return $"Next camera change: {remaining:0.0}s";
            if (avoidAngleCutsNearObstacles && HasObstacleNearAngleCut())
                return "Camera ready: waiting for a safe gap";
            return changeOnSectionChange
                ? "Camera ready: waiting for section change"
                : "Camera ready";
        }
    }

    private void Awake()
    {
        controlledCamera = GetComponent<Camera>();
        baseOrthographicSize = controlledCamera.orthographicSize;
        baseFieldOfView = controlledCamera.fieldOfView;
    }

    private void OnEnable()
    {
        SubscribeControllerEvents();
    }

    private void OnDisable()
    {
        UnsubscribeControllerEvents();
    }

    private void SubscribeControllerEvents()
    {
        if (gameController == null)
            return;

        gameController.SongStarted += HandleSongStarted;
        gameController.SongStopped += HandleSongStopped;
        gameController.SongEnded += HandleSongEnded;
    }

    private void UnsubscribeControllerEvents()
    {
        if (gameController == null)
            return;

        gameController.SongStarted -= HandleSongStarted;
        gameController.SongStopped -= HandleSongStopped;
        gameController.SongEnded -= HandleSongEnded;
    }

    private void HandleSongStarted()
    {
        songEnded = false;
    }

    private void HandleSongStopped()
    {
        songEnded = true;
        StopActiveCinematic();
    }

    private void HandleSongEnded()
    {
        songEnded = true;
        if (stopCameraMovesAfterSongEnd)
            StopActiveCinematic();
    }

    private void StopActiveCinematic()
    {
        if (activeCinematic != null)
        {
            StopCoroutine(activeCinematic);
            activeCinematic = null;
        }

        cinematicRunning = false;

        if (directedPoseActive)
            ApplyShot(persistentShot);
    }

    public void ResetForNewSong()
    {
        EnsureCameraInitialized();

        if (activeCinematic != null)
        {
            StopCoroutine(activeCinematic);
            activeCinematic = null;
        }

        cinematicRunning = false;
        songEnded = false;
        wasStarted = false;
        openingOrbitPlayed = false;
        directedPoseActive = true;
        persistentShot = defaultOrbitShot.Copy();
        lastCameraMoveTime = float.NegativeInfinity;
        lastSectionType = string.Empty;
        lastShotIndex = -1;
        currentSectionZoom = 1f;

        ApplyShot(persistentShot);
    }

    private void LateUpdate()
    {
        if (gameController == null || character == null)
            return;

        UpdateSectionZoomCue();

        if (stopCameraMovesAfterSongEnd && songEnded)
            return;

        if (cinematicRunning)
            return;

        if (!gameController.IsStarted)
        {
            if (!songEnded)
            {
                wasStarted = false;
                openingOrbitPlayed = false;
            }

            currentSectionZoom = 1f;
            return;
        }

        if (!wasStarted)
        {
            songEnded = false;
            wasStarted = true;
            lastSectionType = GetCurrentSectionType();

            if (playOpeningOrbit)
            {
                DebugPlayOrbit();
                return;
            }

            CutToShot(GetDifferentRandomShot());
        }

        if (directedPoseActive)
            ApplyShot(persistentShot);

        if (!CanMoveCamera())
            return;

        string currentSectionType = GetCurrentSectionType();
        bool sectionChanged = changeOnSectionChange &&
                              !string.IsNullOrEmpty(currentSectionType) &&
                              !string.IsNullOrEmpty(lastSectionType) &&
                              currentSectionType != lastSectionType;

        if (sectionChanged)
        {
            lastSectionType = currentSectionType;
            DebugChangeShot();
            return;
        }

        lastSectionType = currentSectionType;

        if (allowLongPauseOrbit && IsLongGameplayPause())
            DebugPlayOrbit();
    }

    public void DebugPlayOrbit()
    {
        if (cinematicRunning || character == null || shots == null || shots.Length == 0)
            return;

        if (stopCameraMovesAfterSongEnd && songEnded)
            return;

        if (!openingOrbitPlayed && playOpeningOrbit || GetSongTimeRemaining() >= minimumSongTimeRemainingForCameraMove)
            activeCinematic = StartCoroutine(Play3DOrbit());
    }

    public void DebugPlayPauseOrbit()
    {
        DebugPlayOrbit();
    }

    public float PlaylistTransitionDuration => orbitDuration;

    public void DebugChangeShot()
    {
        if (cinematicRunning || character == null || shots == null || shots.Length == 0)
            return;

        if (stopCameraMovesAfterSongEnd && songEnded)
            return;

        activeCinematic = StartCoroutine(TransitionToShot(GetDifferentRandomShot()));
    }

    public void PreviewShot(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length || character == null)
            return;

        EnsureCameraInitialized();
        ApplyShot(shots[index]);
    }

    public void PreviewDefaultShot()
    {
        if (character == null)
            return;

        EnsureCameraInitialized();
        ApplyShot(defaultOrbitShot);
    }

    public bool CaptureCurrentCameraToShot(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length || character == null)
            return false;

        EnsureCameraInitialized();
        string shotName = shots[index] != null ? shots[index].name : $"Shot {index + 1}";
        RhythmCameraShot captured = ShotFromPose(
            new RhythmCameraPose(transform.position, transform.rotation, GetCurrentRawZoom()));
        captured.name = shotName;
        shots[index] = captured;
        return true;
    }

    public int AddShotFromCurrentCamera()
    {
        if (character == null)
            return -1;

        EnsureCameraInitialized();
        RhythmCameraShot captured = ShotFromPose(
            new RhythmCameraPose(transform.position, transform.rotation, GetCurrentRawZoom()));
        int index = shots?.Length ?? 0;
        captured.name = $"Custom Shot {index + 1}";
        Array.Resize(ref shots, index + 1);
        shots[index] = captured;
        return index;
    }

    public bool ResetShotToDefault(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length)
            return false;

        shots[index] = CreateDefaultShot(index);
        return true;
    }

    private static RhythmCameraShot CreateDefaultShot(int index)
    {
        return index switch
        {
            0 => new RhythmCameraShot { name = "Low Left", yaw = -18f, pitch = -18f, roll = -5f, distance = 9f, zoom = 0.8f, framingOffset = new Vector2(2.2f, -0.4f) },
            1 => new RhythmCameraShot { name = "High Wide", yaw = 15f, pitch = 24f, roll = 4f, distance = 13f, zoom = 1.3f, framingOffset = new Vector2(2.5f, 0.5f) },
            2 => new RhythmCameraShot { name = "Front Close", yaw = 0f, pitch = 2f, roll = 0f, distance = 7f, zoom = 0.65f, framingOffset = new Vector2(2f, 0f) },
            3 => new RhythmCameraShot { name = "Back Right", yaw = 165f, pitch = 10f, roll = 8f, distance = 11f, zoom = 1.05f, framingOffset = new Vector2(-2f, 0.2f) },
            4 => new RhythmCameraShot { name = "Tilted Wide", yaw = -35f, pitch = 15f, roll = -12f, distance = 14f, zoom = 1.4f, framingOffset = new Vector2(2.8f, 0.4f) },
            _ => new RhythmCameraShot { name = $"Shot {index + 1}" }
        };
    }

    public string GetShotName(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length)
            return $"Shot {index + 1}";

        return string.IsNullOrWhiteSpace(shots[index].name) ? $"Shot {index + 1}" : shots[index].name;
    }

    private bool CanMoveCamera()
    {
        if (!openingOrbitPlayed && playOpeningOrbit)
            return false;

        if (gameController.SongTime < minimumSongTimeBeforeSectionCuts)
            return false;

        if (GetSongTimeRemaining() < minimumSongTimeRemainingForCameraMove)
            return false;

        if (Time.time - lastCameraMoveTime < minimumSecondsBetweenShots)
            return false;

        if (avoidAngleCutsNearObstacles && HasObstacleNearAngleCut())
            return false;

        return true;
    }

    private float GetSongTimeRemaining()
    {
        float duration = gameController != null ? gameController.SongDuration : 0f;
        if (duration <= 0f)
            return float.PositiveInfinity;

        return Mathf.Max(0f, duration - gameController.SongTime);
    }

    private bool HasObstacleNearAngleCut()
    {
        if (gameController.ActiveObstacleCount > 0)
            return true;

        if (gameController.TimeUntilNextObstacle < minimumSecondsUntilNextObstacleForAngleCut)
            return true;

        float secondsSinceLastResolved = gameController.SongTime - gameController.LastResolvedSongTime;
        return secondsSinceLastResolved < minimumSecondsAfterResolvedObstacleForAngleCut;
    }

    private void UpdateSectionZoomCue()
    {
        if (!useSectionZoomCue || gameController == null || !gameController.IsStarted)
        {
            currentSectionZoom = Mathf.Lerp(currentSectionZoom, 1f, 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, sectionZoomSmoothSeconds)));
            return;
        }

        float targetZoom = GetTargetSectionZoom(GetCurrentSectionType());
        float t = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, sectionZoomSmoothSeconds));
        currentSectionZoom = Mathf.Lerp(currentSectionZoom, targetZoom, t);
    }

    private float GetTargetSectionZoom(string sectionType)
    {
        switch (sectionType)
        {
            case "calm": return calmSectionZoom;
            case "chorus": return chorusSectionZoom;
            case "chaotic": return chaoticSectionZoom;
            case "normal":
            default: return normalSectionZoom;
        }
    }

    private string GetCurrentSectionType()
    {
        return gameController.CurrentSection != null ? gameController.CurrentSection.type : string.Empty;
    }

    private bool IsLongGameplayPause()
    {
        if (songEnded)
            return false;

        if (GetSongTimeRemaining() < minimumSongTimeRemainingForCameraMove)
            return false;

        if (preventPauseOrbitAfterFinalObstacle && float.IsPositiveInfinity(gameController.TimeUntilNextObstacle))
            return false;

        float silenceTime = Mathf.Max(0f, gameController.SongTime - gameController.LastResolvedSongTime);
        return gameController.ActiveObstacleCount == 0 &&
               gameController.TimeUntilNextObstacle > minimumPauseTimeRemaining &&
               silenceTime >= longPauseDelay;
    }

    private void CutToShot(RhythmCameraShot targetShot)
    {
        persistentShot = targetShot.Copy();
        directedPoseActive = true;
        lastCameraMoveTime = Time.time;
        ApplyShot(persistentShot);
    }

    private IEnumerator TransitionToShot(RhythmCameraShot targetShot)
    {
        cinematicRunning = true;
        RhythmCameraShot startShot = directedPoseActive ? persistentShot.Copy() : ApproximateCurrentShot();

        for (float elapsed = 0f; elapsed < shotTransitionDuration; elapsed += Time.deltaTime)
        {
            ApplyShot(LerpShot(startShot, targetShot, Smooth01(elapsed / shotTransitionDuration)));
            yield return null;
        }

        persistentShot = targetShot.Copy();
        directedPoseActive = true;
        lastCameraMoveTime = Time.time;
        ApplyShot(persistentShot);
        cinematicRunning = false;
        activeCinematic = null;
    }

    private IEnumerator Play3DOrbit()
    {
        cinematicRunning = true;
        bool isOpeningOrbit = !openingOrbitPlayed && playOpeningOrbit;

        if (isOpeningOrbit && openingOrbitStartsFromCurrentCameraPose)
        {
            yield return PlayOpeningOrbitFromCurrentTransform();
            yield break;
        }

        RhythmCameraShot current = directedPoseActive ? persistentShot.Copy() : ApproximateCurrentShot();
        RhythmCameraShot start = defaultOrbitShot.Copy();
        RhythmCameraShot landing = GetDifferentRandomShot();
        float landingSweep = CalculateLandingSweep(start.yaw, landing.yaw);

        if (!isOpeningOrbit)
        {
            for (float elapsed = 0f; elapsed < returnToDefaultDuration; elapsed += Time.deltaTime)
            {
                ApplyShot(LerpShot(current, start, Smooth01(elapsed / returnToDefaultDuration)));
                yield return null;
            }
        }

        ApplyShot(start);

        for (float elapsed = 0f; elapsed < orbitDuration; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / orbitDuration);
            float orbitT = Smooth01(t);
            float closePulse = Mathf.Sin(orbitT * Mathf.PI);
            float direction = Mathf.Sign(landingSweep);
            RhythmCameraShot pose = landing.Copy();
            pose.yaw = start.yaw + landingSweep * orbitT;
            pose.pitch = Mathf.LerpAngle(start.pitch, landing.pitch, orbitT) + Mathf.Sin(orbitT * Mathf.PI * 2f) * orbitPitchAmount;
            pose.roll = Mathf.LerpAngle(start.roll, landing.roll, orbitT) + Mathf.Sin(orbitT * Mathf.PI) * 14f * direction;
            float baseDistance = Mathf.Lerp(start.distance, landing.distance, orbitT);
            float baseZoom = Mathf.Lerp(start.zoom, landing.zoom, orbitT);
            pose.distance = Mathf.Max(baseDistance * 0.82f, Mathf.Lerp(baseDistance, baseDistance * 0.7f, closePulse));
            pose.zoom = Mathf.Max(baseZoom * 0.85f, Mathf.Lerp(baseZoom, orbitClosestZoom, closePulse));
            pose.framingOffset = Vector2.Lerp(start.framingOffset, landing.framingOffset, orbitT) * (1f - closePulse * 0.85f);

            ApplyShot(pose);
            yield return null;
        }

        ApplyShot(landing);
        FinishOrbit(landing, false);
    }

    private IEnumerator PlayOpeningOrbitFromCurrentTransform()
    {
        Vector3 center = character.position;
        Vector3 startOffset = transform.position - center;
        float startDistance = Mathf.Max(0.1f, startOffset.magnitude);
        float startZoom = GetCurrentRawZoom();
        RhythmCameraShot landing = GetDifferentRandomShot();
        RhythmCameraShot start = ShotFromPose(new RhythmCameraPose(transform.position, transform.rotation, startZoom));
        float landingSweep = CalculateLandingSweep(start.yaw, landing.yaw);

        for (float elapsed = 0f; elapsed < orbitDuration; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / orbitDuration);
            float orbitT = Smooth01(t);
            float closePulse = Mathf.Sin(orbitT * Mathf.PI);
            float direction = Mathf.Sign(landingSweep);
            RhythmCameraShot pose = landing.Copy();
            pose.yaw = start.yaw + landingSweep * orbitT;
            pose.pitch = Mathf.LerpAngle(start.pitch, landing.pitch, orbitT) + Mathf.Sin(orbitT * Mathf.PI * 2f) * orbitPitchAmount;
            pose.roll = Mathf.LerpAngle(start.roll, landing.roll, orbitT) + Mathf.Sin(orbitT * Mathf.PI) * 14f * direction;
            float baseDistance = Mathf.Lerp(startDistance, landing.distance, orbitT);
            float baseZoom = Mathf.Lerp(startZoom, landing.zoom, orbitT);
            pose.distance = Mathf.Max(baseDistance * 0.82f, Mathf.Lerp(baseDistance, baseDistance * 0.7f, closePulse));
            pose.zoom = Mathf.Max(baseZoom * 0.85f, Mathf.Lerp(baseZoom, orbitClosestZoom, closePulse));
            pose.framingOffset = Vector2.Lerp(start.framingOffset, landing.framingOffset, orbitT) * (1f - closePulse * 0.85f);
            ApplyShot(pose);
            yield return null;
        }

        ApplyShot(landing);
        FinishOrbit(landing, false);
    }

    private float CalculateLandingSweep(float startYaw, float landingYaw)
    {
        float shortest = Mathf.DeltaAngle(startYaw, landingYaw);
        float backness = Mathf.Abs(shortest) / 180f;
        float desiredMagnitude = Mathf.Lerp(Mathf.Clamp(orbitDegrees, 240f, 360f), 180f, backness);
        float bestSweep = shortest;
        float bestError = float.PositiveInfinity;

        // Equivalent landing angles let us choose a long route for front shots
        // and a half orbit for rear shots while ending exactly on the preset.
        for (int turns = -2; turns <= 2; turns++)
        {
            float candidate = shortest + turns * 360f;
            if (Mathf.Abs(candidate) < 90f)
                continue;

            float error = Mathf.Abs(Mathf.Abs(candidate) - desiredMagnitude);
            if (error < bestError)
            {
                bestError = error;
                bestSweep = candidate;
            }
        }

        return bestSweep;
    }

    private void FinishOrbit(RhythmCameraShot landing, bool applyLandingShot = true)
    {
        persistentShot = landing.Copy();
        directedPoseActive = true;
        openingOrbitPlayed = true;
        lastCameraMoveTime = Time.time;

        if (applyLandingShot)
            ApplyShot(persistentShot);

        cinematicRunning = false;
        activeCinematic = null;
    }

    private void EnsureCameraInitialized()
    {
        if (controlledCamera != null)
            return;

        controlledCamera = GetComponent<Camera>();
        baseOrthographicSize = controlledCamera.orthographicSize;
        baseFieldOfView = controlledCamera.fieldOfView;
    }

    private void ApplyShot(RhythmCameraShot shot)
    {
        ApplyPose(EvaluateShotPose(shot));
    }

    private RhythmCameraPose EvaluateShotPose(RhythmCameraShot shot)
    {
        Quaternion orbitRotation = Quaternion.Euler(shot.pitch, shot.yaw, 0f);
        Vector3 position = character.position - orbitRotation * Vector3.forward * shot.distance;
        Quaternion lookRotation = Quaternion.LookRotation(character.position - position, orbitRotation * Vector3.up);
        lookRotation *= Quaternion.AngleAxis(shot.roll, Vector3.forward);

        position += lookRotation * Vector3.right * shot.framingOffset.x;
        position += lookRotation * Vector3.up * shot.framingOffset.y;

        return new RhythmCameraPose(position, lookRotation, shot.zoom);
    }

    private void ApplyPose(RhythmCameraPose pose)
    {
        transform.SetPositionAndRotation(pose.position, pose.rotation);
        float zoomWithSectionCue = pose.zoom * currentSectionZoom;

        if (controlledCamera.orthographic)
            controlledCamera.orthographicSize = baseOrthographicSize * zoomWithSectionCue;
        else
            controlledCamera.fieldOfView = baseFieldOfView * zoomWithSectionCue;
    }

    private float GetCurrentRawZoom()
    {
        float currentZoom = controlledCamera.orthographic
            ? controlledCamera.orthographicSize / baseOrthographicSize
            : controlledCamera.fieldOfView / baseFieldOfView;

        return currentZoom / Mathf.Max(0.001f, currentSectionZoom);
    }

    private static RhythmCameraPose LerpPose(RhythmCameraPose from, RhythmCameraPose to, float t)
    {
        return new RhythmCameraPose(
            Vector3.Lerp(from.position, to.position, t),
            Quaternion.Slerp(from.rotation, to.rotation, t),
            Mathf.Lerp(from.zoom, to.zoom, t)
        );
    }

    private RhythmCameraShot ApproximateCurrentShot()
    {
        return ShotFromPose(new RhythmCameraPose(transform.position, transform.rotation, GetCurrentRawZoom()));
    }

    private RhythmCameraShot ShotFromPose(RhythmCameraPose pose)
    {
        Vector3 fromCharacter = pose.position - character.position;
        float distance = Mathf.Max(0.1f, fromCharacter.magnitude);
        Quaternion direction = Quaternion.LookRotation(-fromCharacter.normalized, Vector3.up);
        Vector3 euler = direction.eulerAngles;

        return new RhythmCameraShot
        {
            name = "Current",
            yaw = NormalizeAngle(euler.y),
            pitch = NormalizeAngle(euler.x),
            roll = NormalizeAngle(pose.rotation.eulerAngles.z),
            distance = distance,
            zoom = pose.zoom,
            framingOffset = Vector2.zero
        };
    }

    private RhythmCameraShot GetDifferentRandomShot()
    {
        if (shots == null || shots.Length == 0)
            return defaultOrbitShot.Copy();

        if (shots.Length == 1)
        {
            lastShotIndex = 0;
            return shots[0].Copy();
        }

        int index;
        do
        {
            index = UnityEngine.Random.Range(0, shots.Length);
        }
        while (index == lastShotIndex);

        lastShotIndex = index;
        return shots[index].Copy();
    }

    private static RhythmCameraShot LerpShot(RhythmCameraShot from, RhythmCameraShot to, float t)
    {
        return new RhythmCameraShot
        {
            name = to.name,
            yaw = Mathf.LerpAngle(from.yaw, to.yaw, t),
            pitch = Mathf.LerpAngle(from.pitch, to.pitch, t),
            roll = Mathf.LerpAngle(from.roll, to.roll, t),
            distance = Mathf.Lerp(from.distance, to.distance, t),
            zoom = Mathf.Lerp(from.zoom, to.zoom, t),
            framingOffset = Vector2.Lerp(from.framingOffset, to.framingOffset, t)
        };
    }

    private static float Smooth01(float value)
    {
        value = Mathf.Clamp01(value);
        return value * value * (3f - 2f * value);
    }

    private static float NormalizeAngle(float angle)
    {
        return angle > 180f ? angle - 360f : angle;
    }
}
