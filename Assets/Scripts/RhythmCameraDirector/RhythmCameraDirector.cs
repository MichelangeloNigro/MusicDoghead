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
public partial class RhythmCameraDirector : MonoBehaviour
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
    [Tooltip("How far through the opening orbit gameplay begins. Keeping this below 1 lets the landing finish under the first beats.")]
    [SerializeField, Range(0f, 1f)] private float gameplayStartOrbitProgress = 0.9f;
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
    private bool preparingGameplayOrbit;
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

    /// <summary>
    /// Section zoom relative to the active angle's authored zoom. Zero means the
    /// angle is shown exactly as authored; positive is wider, negative is closer.
    /// </summary>
    public float RelativeSectionZoom => currentSectionZoom - 1f;
    public float TargetRelativeSectionZoom => GetTargetSectionZoom(GetCurrentSectionType()) - 1f;

    public string CameraZoomDebugText
    {
        get
        {
            float currentPercent = RelativeSectionZoom * 100f;
            float targetPercent = TargetRelativeSectionZoom * 100f;
            string direction = currentPercent > 0.05f ? "OUT" : currentPercent < -0.05f ? "IN" : "BASE";
            return $"Zoom: {currentPercent:+0.0;-0.0;0.0}% ({direction})  Target: {targetPercent:+0.0;-0.0;0.0}%";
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
        preparingGameplayOrbit = false;

        // Gameplay deliberately starts during the final part of the pre-roll orbit.
        // LateUpdate returns while that cinematic is running, so claim the song start
        // here; otherwise the first frame after landing is mistaken for a fresh start
        // and CutToShot immediately teleports to a second random angle.
        if (cinematicRunning && openingOrbitPlayed)
        {
            wasStarted = true;
            lastSectionType = GetCurrentSectionType();
        }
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
        preparingGameplayOrbit = false;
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
                if (!preparingGameplayOrbit)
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

            // Gameplay can begin during the final part of the pre-roll orbit.
            // Let that orbit land rather than cutting to a new shot on this frame.
            if (cinematicRunning)
                return;

            if (playOpeningOrbit && !openingOrbitPlayed)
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

}
