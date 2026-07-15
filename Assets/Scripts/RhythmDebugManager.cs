using UnityEngine;

[DefaultExecutionOrder(-10000)]
public class RhythmDebugManager : MonoBehaviour
{
    [Header("Master Switch")]
    [Tooltip("Turn this off to hide gizmos, game-view obstacle labels, score debug UI, and debug console spam without editing every component.")]
    public bool debugEnabled = true;

    [Tooltip("Press this during Play Mode to quickly disable/re-enable all managed debug features.")]
    public KeyCode toggleDebugKey = KeyCode.F10;

    [Tooltip("When true, settings are pushed to scene components every frame. Usually leave this off and use Apply Debug Settings Now.")]
    public bool applyEveryFrame = false;

    [Header("Scene / Gizmo Debug")]
    public bool showSceneGizmos = true;
    public bool showHitWindowGizmo = true;
    public bool showSelectedObstacleLabels = true;

    [Header("Game View Debug")]
    public bool showObstacleInputLabels = true;
    public Camera labelCamera;
    [Min(8)] public int obstacleInputLabelFontSize = 18;
    public Color obstacleInputLabelColor = Color.white;
    public Vector2 obstacleInputLabelOffset = Vector2.zero;

    [Header("Camera Debug")]
    public bool showCameraChangeCountdown = true;
    public Vector2 cameraCountdownPosition = new Vector2(16f, 16f);
    [Min(8)] public int cameraCountdownFontSize = 18;
    public Color cameraCountdownColor = Color.white;

    [Header("Score Debug")]
    public bool showScoreNumber = false;
    public bool showScoreDebugPanel = true;
    public bool recordScoreDebugEntries = true;

    [Header("Console Logs")]
    public bool consoleLogs = false;
    public bool logGameplayEvents = false;
    public bool logScoreDebug = false;
    public bool logFreestyle = false;
    public bool logInputLock = false;

    [Header("Optional Direct References")]
    public RhythmGameController gameController;
    public RhythmScoreSystem scoreSystem;
    public RhythmScoreDisplay scoreDisplay;
    public RhythmCameraDirector cameraDirector;
    public RhythmEvolutionSystem evolutionSystem;
    public RhythmArcadeFlow arcadeFlow;

    public static RhythmDebugManager Instance { get; private set; }

    public static Camera LabelCamera => Instance != null ? Instance.labelCamera : null;
    public static int ObstacleInputLabelFontSize => Instance != null ? Mathf.Max(8, Instance.obstacleInputLabelFontSize) : 18;
    public static Color ObstacleInputLabelColor => Instance != null ? Instance.obstacleInputLabelColor : Color.white;
    public static Vector2 ObstacleInputLabelOffset => Instance != null ? Instance.obstacleInputLabelOffset : Vector2.zero;

    public static bool ShowSceneGizmos => Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos);
    public static bool ShowRuntimeObstacleButtonLabels => Instance == null || (Instance.debugEnabled && Instance.showObstacleInputLabels);

    private void OnEnable()
    {
        Instance = this;
        AutoFindMissingReferences();
        ApplyDebugSettingsNow();
    }

    private void OnDisable()
    {
        if (Instance == this)
            Instance = null;
    }

    private void Update()
    {
        if (toggleDebugKey != KeyCode.None && Input.GetKeyDown(toggleDebugKey))
            SetDebugEnabled(!debugEnabled);

        if (applyEveryFrame)
            ApplyDebugSettingsNow();
    }

    private void OnGUI()
    {
        if (!debugEnabled || !showCameraChangeCountdown || cameraDirector == null)
            return;

        GUIStyle style = new GUIStyle(GUI.skin.label)
        {
            fontSize = Mathf.Max(8, cameraCountdownFontSize),
            fontStyle = FontStyle.Bold
        };
        style.normal.textColor = cameraCountdownColor;
        GUI.Label(
            new Rect(cameraCountdownPosition.x, cameraCountdownPosition.y, 420f, 30f),
            cameraDirector.CameraChangeCountdownText,
            style
        );
    }

    private void OnValidate()
    {
        Instance = this;

        if (Application.isPlaying)
            ApplyDebugSettingsNow();
    }

    public void SetDebugEnabled(bool enabled)
    {
        debugEnabled = enabled;
        ApplyDebugSettingsNow();
    }

    public void ApplyDebugState()
    {
        ApplyDebugSettingsNow();
    }

    public void DebugEndSongNow() => gameController?.DebugEndSongImmediately();
    public void DebugPerfectClearRemaining() => gameController?.DebugPerfectClearRemainingSong();
    public void DebugTriggerGameOver() => evolutionSystem?.DebugTriggerGameOver();
    public void DebugCycleForm() => evolutionSystem?.DebugCycleForm();
    public void DebugMaxCoupons() => scoreSystem?.DebugSetCouponsToMaximum();
    public void DebugResetCoupons() => scoreSystem?.DebugResetCoupons();

    [ContextMenu("Enable All Debug")]
    public void EnableAllDebug()
    {
        SetDebugEnabled(true);
    }

    [ContextMenu("Disable All Debug")]
    public void DisableAllDebug()
    {
        SetDebugEnabled(false);
    }

    [ContextMenu("Apply Debug Settings Now")]
    public void ApplyDebugSettingsNow()
    {
        Instance = this;
        AutoFindMissingReferences();

        bool active = debugEnabled;

        foreach (RhythmGameController controller in FindObjectsOfType<RhythmGameController>(true))
            ApplyToController(controller, active);

        foreach (RhythmScoreSystem system in FindObjectsOfType<RhythmScoreSystem>(true))
            ApplyToScoreSystem(system, active);

        foreach (RhythmScoreDisplay display in FindObjectsOfType<RhythmScoreDisplay>(true))
            ApplyToScoreDisplay(display, active);

        foreach (RhythmObstacle obstacle in FindObjectsOfType<RhythmObstacle>(true))
            obstacle.SetRuntimeDebugLabelVisible(active && showObstacleInputLabels);
    }

    private void ApplyToController(RhythmGameController controller, bool active)
    {
        if (controller == null)
            return;

        controller.showDebugGizmos = active && showSceneGizmos;
        controller.showHitWindowGizmo = active && showHitWindowGizmo;
        controller.showObstacleDebugLabels = active && showSelectedObstacleLabels;
        controller.debugFreestyle = active && consoleLogs && logFreestyle;
        controller.debugInputLock = active && consoleLogs && logInputLock;
        controller.SetRuntimeObstacleLabelsVisible(active && showObstacleInputLabels);
    }

    private void ApplyToScoreSystem(RhythmScoreSystem system, bool active)
    {
        if (system == null)
            return;

        system.enableScoreDebug = active && recordScoreDebugEntries;
        system.logScoreDebugToConsole = active && consoleLogs && logScoreDebug;
    }

    private void ApplyToScoreDisplay(RhythmScoreDisplay display, bool active)
    {
        if (display == null)
            return;

        display.showDebugNumber = active && showScoreNumber;
        display.showDebugPanel = active && showScoreDebugPanel;
    }

    [ContextMenu("Preset: Clean Gameplay")]
    public void UseCleanGameplayPreset()
    {
        debugEnabled = false;
        ApplyDebugSettingsNow();
    }

    [ContextMenu("Preset: Labels Only")]
    public void UseLabelsOnlyPreset()
    {
        debugEnabled = true;
        showSceneGizmos = false;
        showHitWindowGizmo = false;
        showSelectedObstacleLabels = false;
        showObstacleInputLabels = true;
        showScoreNumber = false;
        showScoreDebugPanel = false;
        recordScoreDebugEntries = false;
        consoleLogs = false;
        logGameplayEvents = false;
        logScoreDebug = false;
        logFreestyle = false;
        logInputLock = false;
        ApplyDebugSettingsNow();
    }

    [ContextMenu("Preset: Full Debug")]
    public void UseFullDebugPreset()
    {
        debugEnabled = true;
        showSceneGizmos = true;
        showHitWindowGizmo = true;
        showSelectedObstacleLabels = true;
        showObstacleInputLabels = true;
        showScoreNumber = true;
        showScoreDebugPanel = true;
        recordScoreDebugEntries = true;
        consoleLogs = true;
        logGameplayEvents = true;
        logScoreDebug = true;
        logFreestyle = true;
        logInputLock = true;
        ApplyDebugSettingsNow();
    }

    private void AutoFindMissingReferences()
    {
        if (gameController == null)
            gameController = FindAnyObjectByType<RhythmGameController>();
        if (scoreSystem == null)
            scoreSystem = FindAnyObjectByType<RhythmScoreSystem>();
        if (scoreDisplay == null)
            scoreDisplay = FindAnyObjectByType<RhythmScoreDisplay>();
        if (cameraDirector == null)
            cameraDirector = FindAnyObjectByType<RhythmCameraDirector>();
        if (evolutionSystem == null)
            evolutionSystem = FindAnyObjectByType<RhythmEvolutionSystem>();
        if (arcadeFlow == null)
            arcadeFlow = FindAnyObjectByType<RhythmArcadeFlow>();
        if (labelCamera == null)
            labelCamera = Camera.main;
    }

    public static bool SceneGizmosEnabled(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos));
    }

    public static bool HitWindowGizmoEnabled(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos && Instance.showHitWindowGizmo));
    }

    public static bool ObstacleGizmosEnabled(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos));
    }

    public static bool ObstacleGizmoLabelsEnabled(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSelectedObstacleLabels));
    }

    public static bool ObstacleInputLabelsEnabled(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showObstacleInputLabels));
    }

    public static bool RuntimeObstacleLabelsEnabled(bool localEnabled)
    {
        return ObstacleInputLabelsEnabled(localEnabled);
    }

    public static bool ScoreDebugPanelEnabled(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showScoreDebugPanel));
    }

    public static bool ShouldRecordScoreDebug(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.recordScoreDebugEntries));
    }

    public static bool ShouldLogScoreDebug(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logScoreDebug));
    }

    public static bool ShouldLogGameplayEvents(bool localEnabled = true)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logGameplayEvents));
    }

    public static bool ShouldLogFreestyle(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logFreestyle));
    }

    public static bool ShouldLogInputLock(bool localEnabled)
    {
        return localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logInputLock));
    }
}
