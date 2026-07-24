using UnityEngine;

// Manages all debug settings and features for rhythm gameplay
[DefaultExecutionOrder(-10000)]
public class RhythmDebugManager : MonoBehaviour
{
    [Header("Master Switch")]
    [Tooltip("Enable/disable all debug features. Press toggle key during play mode to quickly switch.")]
    public bool debugEnabled = true;
    public KeyCode toggleDebugKey = KeyCode.F10;
    public bool applyEveryFrame = false;

    [Header("Scene Debug")]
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
    [Tooltip("Shows section zoom relative to the active camera angle. Zero is the angle's authored zoom; positive is zoomed out and negative is zoomed in.")]
    public bool showCameraZoomLevel = true;
    public Vector2 cameraCountdownPosition = Vector2.zero;
    [Min(8)] public int cameraCountdownFontSize = 18;
    public Color cameraCountdownColor = Color.white;

    [Header("Gameplay Automation")]
    [Tooltip("Automatically resolves each obstacle as Perfect when it reaches its hit time, allowing the song and progression to be watched without input.")]
    public bool autoPerfectNotes = false;

    [Header("Companion Debug Login")]
    [Tooltip("When enabled, pressing the key below opens the local companion app with a fresh QR/join token. If the browser already has a registered 5-character username, it will become the active player automatically; otherwise it asks for a username first.")]
    public bool enableCompanionLoginShortcut = true;
    [Tooltip("Debug shortcut that opens the companion app login/join page. Set to None to disable.")]
    public KeyCode companionLoginKey = KeyCode.F9;
    [Tooltip("If enabled, the companion login shortcut only works while the debug master switch is enabled.")]
    public bool companionLoginRequiresDebugEnabled = true;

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

    // Direct references to game components
    public RhythmGameController gameController;
    public RhythmScoreSystem scoreSystem;
    public RhythmScoreDisplay scoreDisplay;
    public RhythmCameraDirector cameraDirector;
    public RhythmEvolutionSystem evolutionSystem;
    public RhythmArcadeFlow arcadeFlow;

    // Singleton instance
    public static RhythmDebugManager Instance { get; private set; }

    // Static properties for easy access to debug settings
    public static Camera LabelCamera => Instance != null ? Instance.labelCamera : null;
    public static int ObstacleInputLabelFontSize => Instance != null ? Mathf.Max(8, Instance.obstacleInputLabelFontSize) : 18;
    public static Color ObstacleInputLabelColor => Instance != null ? Instance.obstacleInputLabelColor : Color.white;
    public static Vector2 ObstacleInputLabelOffset => Instance != null ? Instance.obstacleInputLabelOffset : Vector2.zero;

    public static bool ShowSceneGizmos => Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos);
    public static bool ShowRuntimeObstacleButtonLabels => Instance == null || (Instance.debugEnabled && Instance.showObstacleInputLabels);

    private void Awake()
    {
        Instance = this;
        AutoFindMissingReferences();
        ApplyDebugSettingsNow();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void Update()
    {
        // Toggle debug mode with key press
        if (toggleDebugKey != KeyCode.None && Input.GetKeyDown(toggleDebugKey))
            SetDebugEnabled(!debugEnabled);

        if (ShouldOpenCompanionLogin())
            OpenCompanionLoginPage();

        // Apply settings every frame if enabled
        if (applyEveryFrame)
            ApplyDebugSettingsNow();
    }

    private void OnGUI()
    {
        if (!debugEnabled || cameraDirector == null || (arcadeFlow != null && arcadeFlow.IsShowingTitleScreen) ||
            (!showCameraChangeCountdown && !showCameraZoomLevel))
            return;

        GUIStyle style = new GUIStyle(GUI.skin.label)
        {
            fontSize = Mathf.Max(8, cameraCountdownFontSize),
            fontStyle = FontStyle.Bold
        };
        style.normal.textColor = cameraCountdownColor;
        
        float y = cameraCountdownPosition.y;
        if (showCameraChangeCountdown)
        {
            GUI.Label(
                new Rect(cameraCountdownPosition.x, y, 520f, 30f),
                cameraDirector.CameraChangeCountdownText,
                style
            );
            y += 22f;
        }

        if (showCameraZoomLevel)
        {
            GUI.Label(
                new Rect(cameraCountdownPosition.x, y, 520f, 30f),
                cameraDirector.CameraZoomDebugText,
                style
            );
        }
    }

    private void OnValidate()
    {
        if (Application.isPlaying)
            ApplyDebugSettingsNow();
    }

    // Enable/disable all debug features
    public void SetDebugEnabled(bool enabled)
    {
        debugEnabled = enabled;
        ApplyDebugSettingsNow();
    }

    // Apply current debug settings to all components
    public void ApplyDebugState()
    {
        ApplyDebugSettingsNow();
    }

    // Debug actions
    public void DebugEndSongNow() 
    { 
        if (gameController != null) 
            gameController.DebugEndSongImmediately(); 
    }
    
    public void DebugPerfectClearRemaining() 
    { 
        if (gameController != null) 
            gameController.DebugPerfectClearRemainingSong(); 
    }
    
    public void DebugTriggerGameOver() 
    { 
        if (evolutionSystem != null) 
            evolutionSystem.DebugTriggerGameOver(); 
    }
    
    public void DebugCycleForm() 
    { 
        if (evolutionSystem != null) 
            evolutionSystem.DebugCycleForm(); 
    }
    
    public void DebugMaxCoupons() 
    { 
        if (scoreSystem != null) 
            scoreSystem.DebugSetCouponsToMaximum(); 
    }
    
    public void DebugResetCoupons() 
    { 
        if (scoreSystem != null) 
            scoreSystem.DebugResetCoupons(); 
    }

    private bool ShouldOpenCompanionLogin()
    {
        if (!enableCompanionLoginShortcut || companionLoginKey == KeyCode.None)
            return false;
        if (companionLoginRequiresDebugEnabled && !debugEnabled)
            return false;
        return Input.GetKeyDown(companionLoginKey);
    }

    [ContextMenu("Open Companion Login Page")]
    public void OpenCompanionLoginPage()
    {
        CompanionServerManager companion = CompanionServerManager.Instance;
        if (companion == null)
            companion = FindAnyObjectByType<CompanionServerManager>();

        if (companion == null)
        {
            Debug.LogWarning("Cannot open companion login page: no CompanionServerManager was found in the scene.", this);
            return;
        }

        if (!companion.IsRunning)
            companion.StartServer();

        string joinUrl = companion.GetJoinUrl();
        if (string.IsNullOrWhiteSpace(joinUrl))
        {
            Debug.LogWarning("Cannot open companion login page: companion server has no join URL yet.", this);
            return;
        }

        Application.OpenURL(joinUrl);
        if (consoleLogs)
            Debug.Log("Opened companion login URL: " + joinUrl, this);
    }

    // Preset configurations
    [ContextMenu("Enable All Debug")]
    public void EnableAllDebug() => SetDebugEnabled(true);

    [ContextMenu("Disable All Debug")]
    public void DisableAllDebug() => SetDebugEnabled(false);

    [ContextMenu("Apply Debug Settings Now")]
    public void ApplyDebugSettingsNow()
    {
        AutoFindMissingReferences();

        bool active = debugEnabled;

        // Apply settings to game controllers
        foreach (RhythmGameController controller in Object.FindObjectsByType<RhythmGameController>())
            ApplyToController(controller, active);

        // Apply settings to score systems
        foreach (RhythmScoreSystem system in Object.FindObjectsByType<RhythmScoreSystem>())
            ApplyToScoreSystem(system, active);

        // Apply settings to score displays
        foreach (RhythmScoreDisplay display in Object.FindObjectsByType<RhythmScoreDisplay>())
            ApplyToScoreDisplay(display, active);

        // Apply settings to obstacles
        foreach (RhythmObstacle obstacle in Object.FindObjectsByType<RhythmObstacle>())
            obstacle.SetRuntimeDebugLabelVisible(active && showObstacleInputLabels);
    }

    private void ApplyToController(RhythmGameController controller, bool active)
    {
        if (controller == null) return;

        controller.showDebugGizmos = active && showSceneGizmos;
        controller.showHitWindowGizmo = active && showHitWindowGizmo;
        controller.showObstacleDebugLabels = active && showSelectedObstacleLabels;
        controller.debugFreestyle = active && consoleLogs && logFreestyle;
        controller.debugInputLock = active && consoleLogs && logInputLock;
        controller.debugAutoPerfectNotes = active && autoPerfectNotes;
        controller.SetRuntimeObstacleLabelsVisible(active && showObstacleInputLabels);
    }

    private void ApplyToScoreSystem(RhythmScoreSystem system, bool active)
    {
        if (system == null) return;

        system.enableScoreDebug = active && recordScoreDebugEntries;
        system.logScoreDebugToConsole = active && consoleLogs && logScoreDebug;
    }

    private void ApplyToScoreDisplay(RhythmScoreDisplay display, bool active)
    {
        if (display == null) return;

        display.showDebugNumber = active && showScoreNumber;
        display.showDebugPanel = active && showScoreDebugPanel;
    }

    // Preset configurations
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

    // Automatically find missing references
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

    // Static helper methods for checking debug settings
    public static bool SceneGizmosEnabled(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos));
    public static bool HitWindowGizmoEnabled(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos && Instance.showHitWindowGizmo));
    public static bool ObstacleGizmosEnabled(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSceneGizmos));
    public static bool ObstacleGizmoLabelsEnabled(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showSelectedObstacleLabels));
    public static bool ObstacleInputLabelsEnabled(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showObstacleInputLabels));
    public static bool RuntimeObstacleLabelsEnabled(bool localEnabled) => ObstacleInputLabelsEnabled(localEnabled);
    public static bool ScoreDebugPanelEnabled(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.showScoreDebugPanel));
    public static bool ShouldRecordScoreDebug(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.recordScoreDebugEntries));
    public static bool ShouldLogScoreDebug(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logScoreDebug));
    public static bool ShouldLogGameplayEvents(bool localEnabled = true) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logGameplayEvents));
    public static bool ShouldLogFreestyle(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logFreestyle));
    public static bool ShouldLogInputLock(bool localEnabled) => localEnabled && (Instance == null || (Instance.debugEnabled && Instance.consoleLogs && Instance.logInputLock));
}
