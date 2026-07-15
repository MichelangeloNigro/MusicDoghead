#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEditor;

public class RhythmTrackVisualizer : EditorWindow
{
private Vector2 controlsScrollPosition;

private bool showChartPanel = true;
private bool showPlaybackPanel = true;
private bool showViewPanel = true;
private bool showRuntimePanel = false;
private bool showEventPanel = true;
private bool showSectionPanel = true;
private bool showLegendPanel = false;

private const float controlsHeightRatio = 0.35f;
private int selectedSectionIndex = -1;
private bool showSections = true;
private RhythmGameController linkedGameController;
private bool syncWithRunningGame = true;
private bool gameplayPreviewMode = false;
private double lastControllerSearchTime;
private double lastHoverCheckTime;
private Vector2 lastHoverMousePosition;
private const double hoverCheckInterval = 1.0 / 20.0;
private float previewTrackHeight = 220f;

private float previewSpawnX = 850f;
private float previewHitX = 180f;

private bool drawTravelTimeBars = false;
private bool drawOnlyNearbyEventsInPreview = true;

private float previewLookBehind = 0.5f;
private float previewLookAhead = 5.0f;
    private TextAsset chartJson;
    private AudioClip audioClip;
    private RhythmChart chart;
    private int selectedEventIndex = -1;

private float defaultNewEventTravelTime = 0f;
    private Vector2 scrollPosition;

    private float pixelsPerSecond = 120f;
    private float trackHeight = 260f;
    private float markerSize = 14f;

    private bool showLabels = false;
    private bool showIntensity = true;
    private bool autoScroll = true;

    private bool isPlaying = false;
    private double editorStartTime;
    private float playbackStartTime;
    private float currentTime;
    private double lastRepaintTime;
    private string selectedObstacleType = "A";

    private int draggedEventIndex = -1;
    private float dragOffsetTime = 0f;

    private int hoveredEventIndex = -1;

    [MenuItem("Tools/Rhythm Game/Track Visualizer")]
    public static void Open()
    {
        GetWindow<RhythmTrackVisualizer>("Track Visualizer");
    }

    private void OnEnable()
    {
        EditorApplication.update += EditorUpdate;
    }

    private void OnDisable()
    {
        // Window layout changes (including maximizing another docked window) can
        // disable this EditorWindow. Never let that stop the running game.
        StopEditorPreview();
        EditorApplication.update -= EditorUpdate;
    }
    private void DrawSelectedSectionInspector()
{
    if (chart == null || chart.sections == null)
        return;

    if (selectedSectionIndex < 0 || selectedSectionIndex >= chart.sections.Count)
        return;

    RhythmSection section = chart.sections[selectedSectionIndex];

    EditorGUILayout.BeginVertical("box");

    EditorGUILayout.LabelField("Selected Song Section", EditorStyles.boldLabel);

    section.start = EditorGUILayout.FloatField("Start", section.start);
    section.end = EditorGUILayout.FloatField("End", section.end);
    section.type = EditorGUILayout.TextField("Type", section.type);
    section.energy = EditorGUILayout.Slider("Energy", section.energy, 0f, 1f);

    EditorGUILayout.BeginHorizontal();

    if (GUILayout.Button("Calm"))
        section.type = "calm";

    if (GUILayout.Button("Normal"))
        section.type = "normal";

    if (GUILayout.Button("Chorus"))
        section.type = "chorus";

    if (GUILayout.Button("Chaotic"))
        section.type = "chaotic";

    EditorGUILayout.EndHorizontal();

    if (GUILayout.Button("Delete Section"))
    {
        chart.sections.RemoveAt(selectedSectionIndex);
        selectedSectionIndex = -1;
    }

    EditorGUILayout.EndVertical();
}
  private void OnGUI()
{
    DrawTopControlsArea();

    if (chart == null)
    {
        EditorGUILayout.HelpBox("Select a generated chart JSON file.", MessageType.Info);
        return;
    }

    if (gameplayPreviewMode)
        DrawGameplayPreview();
    else
        DrawTimeline();
}
private bool BeginFoldoutPanel(string title, bool state)
{
    EditorGUILayout.BeginVertical("box");

    GUIStyle style = new GUIStyle(EditorStyles.foldout);
    style.fontStyle = FontStyle.Bold;

    state = EditorGUILayout.Foldout(state, title, true, style);

    if (state)
        EditorGUILayout.Space(4);

    return state;
}

private void EndFoldoutPanel()
{
    EditorGUILayout.EndVertical();
}
private void DrawChartPanel()
{
    showChartPanel = BeginFoldoutPanel("Chart", showChartPanel);

    if (showChartPanel)
    {
        TextAsset newJson = (TextAsset)EditorGUILayout.ObjectField(
            "Chart JSON",
            chartJson,
            typeof(TextAsset),
            false
        );

        if (newJson != chartJson)
        {
            if (newJson == null || IsAssetInFolder(newJson, "Assets/Charts"))
            {
                chartJson = newJson;
                LoadChart();
            }
            else
            {
                Debug.LogWarning("Track Visualizer charts must be in Assets/Charts.");
            }
        }

        EditorGUILayout.BeginHorizontal();

        GUI.enabled = chartJson != null;

        if (GUILayout.Button("Reload"))
            LoadChart();

        GUI.enabled = chartJson != null && chart != null;

        if (GUILayout.Button("Save Chart"))
            SaveChart();

        GUI.enabled = true;

        EditorGUILayout.EndHorizontal();

        AudioClip newAudioClip = (AudioClip)EditorGUILayout.ObjectField(
            "Audio Clip",
            audioClip,
            typeof(AudioClip),
            false
        );

        if (newAudioClip == null || IsAssetInFolder(newAudioClip, "Assets/Music"))
            audioClip = newAudioClip;
        else if (newAudioClip != audioClip)
            Debug.LogWarning("Track Visualizer audio clips must be in Assets/Music.");

        if (chart != null)
        {
            EditorGUILayout.LabelField("Source", chart.source);
            EditorGUILayout.LabelField("Difficulty", chart.difficulty);
            EditorGUILayout.LabelField("Tempo", chart.tempo.ToString("0.00"));
            EditorGUILayout.LabelField("Duration", chart.duration.ToString("0.00") + " sec");
            EditorGUILayout.LabelField("Events", chart.events != null ? chart.events.Count.ToString() : "0");
            EditorGUILayout.LabelField("Sections", chart.sections != null ? chart.sections.Count.ToString() : "0");
        }
    }

    EndFoldoutPanel();
}
private void DrawPlaybackPanel()
{
    showPlaybackPanel = BeginFoldoutPanel("Playback", showPlaybackPanel);

    if (showPlaybackPanel)
    {
        DrawPlaybackControls();
    }

    EndFoldoutPanel();
}
private void DrawViewPanel()
{
    showViewPanel = BeginFoldoutPanel("View", showViewPanel);

    if (showViewPanel)
    {
        gameplayPreviewMode = EditorGUILayout.Toggle(
            "Gameplay Preview Mode",
            gameplayPreviewMode
        );

        if (gameplayPreviewMode)
        {
            previewSpawnX = EditorGUILayout.FloatField("Preview Spawn X", previewSpawnX);
            previewHitX = EditorGUILayout.FloatField("Preview Hit X", previewHitX);

            drawOnlyNearbyEventsInPreview = EditorGUILayout.Toggle(
                "Only Draw Nearby Events",
                drawOnlyNearbyEventsInPreview
            );

            previewLookBehind = EditorGUILayout.FloatField("Preview Look Behind", previewLookBehind);
            previewLookAhead = EditorGUILayout.FloatField("Preview Look Ahead", previewLookAhead);
        }

        showSections = EditorGUILayout.Toggle("Show Sections", showSections);
        drawTravelTimeBars = EditorGUILayout.Toggle("Draw Travel Time Bars", drawTravelTimeBars);

        pixelsPerSecond = EditorGUILayout.Slider("Zoom", pixelsPerSecond, 40f, 500f);
        markerSize = EditorGUILayout.Slider("Marker Size", markerSize, 6f, 30f);

        showLabels = EditorGUILayout.Toggle("Show Labels", showLabels);
        showIntensity = EditorGUILayout.Toggle("Show Intensity", showIntensity);
        autoScroll = EditorGUILayout.Toggle("Auto Scroll", autoScroll);
    }

    EndFoldoutPanel();
}
private void DrawRuntimePanel()
{
    showRuntimePanel = BeginFoldoutPanel("Runtime Sync", showRuntimePanel);

    if (showRuntimePanel)
    {
        syncWithRunningGame = EditorGUILayout.Toggle(
            "Sync With Running Game",
            syncWithRunningGame
        );

        GUI.enabled = Application.isPlaying;

        if (GUILayout.Button("Find Running Game Controller"))
            FindRunningGameController();

        linkedGameController = (RhythmGameController)EditorGUILayout.ObjectField(
            "Linked Game",
            linkedGameController,
            typeof(RhythmGameController),
            true
        );

        GUI.enabled = true;

        if (!Application.isPlaying)
        {
            EditorGUILayout.HelpBox(
                "Runtime sync is available only while Unity is in Play Mode.",
                MessageType.None
            );
        }
    }

    EndFoldoutPanel();
}
private void DrawTopControlsArea()
{
    // Playback stays visible while the remaining controls scroll underneath it.
    if (chart != null)
        DrawPlaybackPanel();

    float controlsHeight = Mathf.Clamp(position.height * controlsHeightRatio, 160f, 420f);

    controlsScrollPosition = EditorGUILayout.BeginScrollView(
        controlsScrollPosition,
        GUILayout.Height(controlsHeight)
    );

    DrawChartPanel();

    if (chart != null)
    {
        DrawViewPanel();
        DrawRuntimePanel();
        DrawLegendPanel();
        DrawSelectedEventPanel();
        DrawSelectedSectionPanel();
    }

    EditorGUILayout.EndScrollView();

    EditorGUILayout.Space();
}
  private void DrawSelectedEventPanel()
{
    showEventPanel = BeginFoldoutPanel("Selected Event", showEventPanel);

    if (showEventPanel)
    {
        if (chart == null || chart.events == null)
        {
            EditorGUILayout.HelpBox("No chart loaded.", MessageType.None);
            EndFoldoutPanel();
            return;
        }

        if (selectedEventIndex < 0 || selectedEventIndex >= chart.events.Count)
        {
            EditorGUILayout.HelpBox("No event selected. Click an obstacle square to edit it.", MessageType.None);

            defaultNewEventTravelTime = EditorGUILayout.FloatField(
                "New Event Travel Time",
                defaultNewEventTravelTime
            );

            EndFoldoutPanel();
            return;
        }

        RhythmEvent selectedEvent = chart.events[selectedEventIndex];

        selectedEvent.type = EditorGUILayout.TextField("Type", selectedEvent.type);
        selectedEvent.time = EditorGUILayout.FloatField("Hit Time", selectedEvent.time);
        selectedEvent.intensity = EditorGUILayout.Slider("Intensity", selectedEvent.intensity, 0f, 1f);

        EditorGUI.BeginChangeCheck();
        selectedEvent.rotateOnApproach = EditorGUILayout.Toggle(
            new GUIContent("Rotate On Approach", "Start this individual note rotated and make it upright at the hit point."),
            selectedEvent.rotateOnApproach
        );
        if (EditorGUI.EndChangeCheck() && selectedEvent.rotateOnApproach &&
            Mathf.Approximately(selectedEvent.spawnRotationDegrees, 0f))
            selectedEvent.spawnRotationDegrees = 180f;

        if (selectedEvent.rotateOnApproach)
        {
            selectedEvent.spawnRotationDegrees = EditorGUILayout.Slider(
                new GUIContent("Spawn Rotation", "Rotation in degrees when this note appears."),
                selectedEvent.spawnRotationDegrees,
                -360f,
                360f
            );
        }

        EditorGUI.BeginChangeCheck();

        float newTravelTime = EditorGUILayout.FloatField(
            "Travel Time Override",
            selectedEvent.travelTime
        );

        if (EditorGUI.EndChangeCheck())
        {
            selectedEvent.travelTime = Mathf.Max(0f, newTravelTime);
            Repaint();
        }

        EditorGUILayout.HelpBox(
            "0 uses the RhythmGameController default travel time.",
            MessageType.None
        );

        defaultNewEventTravelTime = EditorGUILayout.FloatField(
            "New Event Travel Time",
            defaultNewEventTravelTime
        );

        EditorGUILayout.BeginHorizontal();

        if (GUILayout.Button("Use Default Travel"))
            selectedEvent.travelTime = 0f;

        if (GUILayout.Button("Delete Event"))
        {
            RemoveEvent(selectedEventIndex);
            EndFoldoutPanel();
            return;
        }

        EditorGUILayout.EndHorizontal();
    }

    EndFoldoutPanel();
}
private void DrawSelectedSectionPanel()
{
    showSectionPanel = BeginFoldoutPanel("Song Sections", showSectionPanel);

    if (showSectionPanel)
    {
        if (chart == null)
        {
            EditorGUILayout.HelpBox("No chart loaded.", MessageType.None);
            EndFoldoutPanel();
            return;
        }

        if (chart.sections == null)
            chart.sections = new List<RhythmSection>();

        EditorGUILayout.BeginHorizontal();

        if (GUILayout.Button("Add At Current Time"))
            AddSectionAtTime(currentTime);

        if (GUILayout.Button("Sort Sections"))
            SortSections();

        EditorGUILayout.EndHorizontal();

        EditorGUILayout.LabelField("Selected Section Index", selectedSectionIndex.ToString());

        if (selectedSectionIndex < 0 || selectedSectionIndex >= chart.sections.Count)
        {
            EditorGUILayout.HelpBox("Shift-click a section in the timeline to edit it.", MessageType.None);
            EndFoldoutPanel();
            return;
        }

        RhythmSection section = chart.sections[selectedSectionIndex];

        section.start = EditorGUILayout.FloatField("Start", section.start);
        section.end = EditorGUILayout.FloatField("End", section.end);

        EditorGUILayout.BeginHorizontal();

        if (GUILayout.Button("Calm"))
            section.type = "calm";

        if (GUILayout.Button("Normal"))
            section.type = "normal";

        if (GUILayout.Button("Chorus"))
            section.type = "chorus";

        if (GUILayout.Button("Chaotic"))
            section.type = "chaotic";

        EditorGUILayout.EndHorizontal();

        section.type = EditorGUILayout.TextField("Type", section.type);
        section.energy = EditorGUILayout.Slider("Energy", section.energy, 0f, 1f);

        section.start = Mathf.Clamp(section.start, 0f, chart.duration);
        section.end = Mathf.Clamp(section.end, section.start, chart.duration);

        if (GUILayout.Button("Delete Section"))
        {
            chart.sections.RemoveAt(selectedSectionIndex);
            selectedSectionIndex = -1;
        }
    }

    EndFoldoutPanel();
}
private void SortSections()
{
    if (chart == null || chart.sections == null)
        return;

    chart.sections.Sort((a, b) => a.start.CompareTo(b.start));
    Repaint();
}
private void DrawLegendPanel()
{
    showLegendPanel = BeginFoldoutPanel("Obstacle Palette", showLegendPanel);

    if (showLegendPanel)
    {
        DrawLegend();
    }

    EndFoldoutPanel();
}
private void FindRunningGameController()
{
    linkedGameController = UnityEngine.Object.FindAnyObjectByType<RhythmGameController>();

    if (linkedGameController == null)
    {
        Debug.LogWarning("No RhythmGameController found in the running scene.");
        return;
    }

    Debug.Log("Linked Track Visualizer to running RhythmGameController.");
}
private void EditorUpdate()
{
   if (Application.isPlaying && syncWithRunningGame && linkedGameController == null)
{
    double now = EditorApplication.timeSinceStartup;

    if (now - lastControllerSearchTime > 1.0)
    {
        lastControllerSearchTime = now;
        FindRunningGameController();
    }
}

    if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
    {
        currentTime = linkedGameController.SongTime;

        double now = EditorApplication.timeSinceStartup;

        if (now - lastRepaintTime >= 1.0 / 30.0)
        {
            lastRepaintTime = now;
            Repaint();
        }

        return;
    }

    if (!isPlaying)
        return;

    currentTime = playbackStartTime + (float)(EditorApplication.timeSinceStartup - editorStartTime);

    if (chart != null && currentTime >= chart.duration)
    {
        StopPreview();
        return;
    }

    double editorNow = EditorApplication.timeSinceStartup;

    if (editorNow - lastRepaintTime >= 1.0 / 30.0)
    {
        lastRepaintTime = editorNow;
        Repaint();
    }
}

    private void DrawToolbar()
    {
    EditorGUILayout.Space();
EditorGUILayout.LabelField("Runtime Sync", EditorStyles.boldLabel);
showSections = EditorGUILayout.Toggle("Show Sections", showSections);

if (GUILayout.Button("Add Section At Current Time"))
{
    AddSectionAtTime(currentTime);
}
syncWithRunningGame = EditorGUILayout.Toggle(
    "Sync With Running Game",
    syncWithRunningGame
);

GUI.enabled = Application.isPlaying;

if (GUILayout.Button("Find Running Game Controller"))
{
    FindRunningGameController();
}

linkedGameController = (RhythmGameController)EditorGUILayout.ObjectField(
    "Linked Game",
    linkedGameController,
    typeof(RhythmGameController),
    true
);

GUI.enabled = true;
    defaultNewEventTravelTime = EditorGUILayout.FloatField(
    "New Event Travel Time",
    defaultNewEventTravelTime
);

drawTravelTimeBars = EditorGUILayout.Toggle(
    "Draw Travel Time Bars",
    drawTravelTimeBars
);
        EditorGUILayout.Space();

        EditorGUILayout.BeginHorizontal();

        TextAsset newJson = (TextAsset)EditorGUILayout.ObjectField(
            "Chart JSON",
            chartJson,
            typeof(TextAsset),
            false
        );

        if (newJson != chartJson)
        {
            chartJson = newJson;
            LoadChart();
        }

        if (GUILayout.Button("Reload", GUILayout.Width(80)))
        {
            LoadChart();
        }

        GUI.enabled = chartJson != null && chart != null;

        if (GUILayout.Button("Save Chart", GUILayout.Width(100)))
        {
            SaveChart();
        }

        GUI.enabled = true;

        EditorGUILayout.EndHorizontal();

        audioClip = (AudioClip)EditorGUILayout.ObjectField(
            "Audio Clip",
            audioClip,
            typeof(AudioClip),
            false
        );
        gameplayPreviewMode = EditorGUILayout.Toggle(
    "Gameplay Preview Mode",
    gameplayPreviewMode
);

if (gameplayPreviewMode)
{
    previewSpawnX = EditorGUILayout.FloatField("Preview Spawn X", previewSpawnX);
    previewHitX = EditorGUILayout.FloatField("Preview Hit X", previewHitX);

    drawOnlyNearbyEventsInPreview = EditorGUILayout.Toggle(
        "Only Draw Nearby Events",
        drawOnlyNearbyEventsInPreview
    );

    previewLookAhead = EditorGUILayout.FloatField("Preview Look Ahead", previewLookAhead);
}
else
{
    drawTravelTimeBars = EditorGUILayout.Toggle(
        "Draw Travel Time Bars",
        drawTravelTimeBars
    );
}
        pixelsPerSecond = EditorGUILayout.Slider("Zoom", pixelsPerSecond, 40f, 500f);
        markerSize = EditorGUILayout.Slider("Marker Size", markerSize, 6f, 30f);

        showLabels = EditorGUILayout.Toggle("Show Labels", showLabels);
        showIntensity = EditorGUILayout.Toggle("Show Intensity", showIntensity);
        autoScroll = EditorGUILayout.Toggle("Auto Scroll", autoScroll);

        EditorGUILayout.Space();
    }

    private void DrawPlaybackControls()
    {
        EditorGUILayout.BeginHorizontal();

bool canUseEditorAudio = audioClip != null;
bool canUseRuntimeAudio = Application.isPlaying && syncWithRunningGame && linkedGameController != null;

GUI.enabled = canUseEditorAudio || canUseRuntimeAudio;
        if (GUILayout.Button("Play", GUILayout.Width(80)))
        {
            PlayPreview();
        }

        if (GUILayout.Button("Pause", GUILayout.Width(80)))
        {
            PausePreview();
        }

        if (GUILayout.Button("Stop", GUILayout.Width(80)))
        {
            StopPreview();
        }

        GUI.enabled = true;

        float duration = chart != null ? chart.duration : 0f;

        EditorGUILayout.LabelField(
            $"{FormatTime(currentTime)} / {FormatTime(duration)}",
            GUILayout.Width(140)
        );

        float newTime = EditorGUILayout.Slider(currentTime, 0f, duration);

        if (Mathf.Abs(newTime - currentTime) > 0.01f)
        {
            SeekPreview(newTime);
        }

        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space();
    }

   private void LoadChart()
{
    chart = null;
    currentTime = 0f;
    StopEditorPreview();

    if (chartJson == null)
        return;

    try
    {
        chart = JsonUtility.FromJson<RhythmChart>(chartJson.text);

        if (chart == null || chart.events == null)
        {
            Debug.LogError("Failed to parse chart JSON.");
            chart = null;
            return;
        }

        if (chart.sections == null)
            chart.sections = new List<RhythmSection>();

        SortEvents();
        TryFindChartAudioClip();
        Debug.Log($"Loaded chart: {chart.events.Count} events, {chart.sections.Count} sections.");
    }
    catch (Exception ex)
    {
        Debug.LogError($"Could not load chart JSON: {ex.Message}");
        chart = null;
    }
    }

    private void TryFindChartAudioClip()
    {
        if (chart == null || string.IsNullOrWhiteSpace(chart.source))
            return;

        string sourceName = System.IO.Path.GetFileNameWithoutExtension(chart.source);
        string[] guids = AssetDatabase.FindAssets($"{sourceName} t:AudioClip", new[] { "Assets/Music" });

        foreach (string guid in guids)
        {
            AudioClip candidate = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
            if (candidate != null && string.Equals(candidate.name, sourceName, StringComparison.OrdinalIgnoreCase))
            {
                audioClip = candidate;
                return;
            }
        }
    }

    private static bool IsAssetInFolder(UnityEngine.Object asset, string folder)
    {
        if (asset == null)
            return true;

        string path = AssetDatabase.GetAssetPath(asset).Replace('\\', '/');
        string normalizedFolder = folder.TrimEnd('/');
        return path.StartsWith(normalizedFolder + "/", StringComparison.OrdinalIgnoreCase);
    }
    private void DrawGameplayPreview()
{
    Rect rect = GUILayoutUtility.GetRect(
        position.width,
        previewTrackHeight,
        GUILayout.ExpandWidth(true),
        GUILayout.Height(previewTrackHeight)
    );

    EditorGUI.DrawRect(rect, Color.black);

    DrawPreviewSections(rect);

    float centerY = rect.y + rect.height * 0.5f;

    DrawPreviewTrackLine(rect, centerY);
    DrawPreviewHitLine(rect, centerY);
    DrawPreviewSpawnLine(rect, centerY);
    DrawPreviewEvents(rect, centerY);

    GUI.color = Color.white;
    GUI.Label(
        new Rect(rect.x + 10, rect.y + 10, 300, 20),
        $"Gameplay Preview | Time: {FormatTime(currentTime)}"
    );

    GUI.Label(
        new Rect(rect.x + 10, rect.y + 32, 400, 20),
        "Obstacle reaches the hit line at its event.time"
    );
}
private void DrawPreviewSections(Rect rect)
{
    if (!showSections || chart == null || chart.sections == null || chart.sections.Count == 0)
        return;

    float duration = Mathf.Max(0.001f, chart.duration);
    RhythmSection currentSection = null;

    foreach (RhythmSection section in chart.sections)
    {
        float startX = Mathf.Lerp(rect.x, rect.xMax, Mathf.Clamp01(section.start / duration));
        float endX = Mathf.Lerp(rect.x, rect.xMax, Mathf.Clamp01(section.end / duration));
        Color stripColor = GetSectionColor(section.type);
        stripColor.a = 0.85f;
        EditorGUI.DrawRect(
            new Rect(startX, rect.yMax - 8f, Mathf.Max(2f, endX - startX), 8f),
            stripColor
        );

        if (currentTime >= section.start && currentTime <= section.end)
            currentSection = section;
    }

    if (currentSection == null)
        return;

    Color background = GetSectionColor(currentSection.type);
    background.a = 0.16f;
    EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, rect.height - 8f), background);

    GUI.color = Color.white;
    GUI.Label(
        new Rect(rect.xMax - 230f, rect.y + 10f, 220f, 20f),
        $"Section: {currentSection.type} ({currentSection.energy:0.00})",
        EditorStyles.boldLabel
    );
}
private void DrawPreviewTrackLine(Rect rect, float centerY)
{
    Handles.BeginGUI();

    Handles.color = Color.white;
    Handles.DrawLine(
        new Vector3(rect.x + 20f, centerY, 0f),
        new Vector3(rect.x + rect.width - 20f, centerY, 0f)
    );

    Handles.EndGUI();
}
private void DrawPreviewHitLine(Rect rect, float centerY)
{
    float hitX = rect.x + previewHitX;

    Handles.BeginGUI();

    Handles.color = Color.cyan;
    Handles.DrawLine(
        new Vector3(hitX, rect.y + 15f, 0f),
        new Vector3(hitX, rect.y + rect.height - 15f, 0f)
    );

    Handles.EndGUI();

    GUI.color = Color.cyan;
    GUI.Label(new Rect(hitX + 6f, rect.y + rect.height - 28f, 100, 20), "HIT");
    GUI.color = Color.white;
}
private void DrawPreviewSpawnLine(Rect rect, float centerY)
{
    float spawnX = rect.x + previewSpawnX;

    Handles.BeginGUI();

    Handles.color = new Color(1f, 1f, 1f, 0.25f);
    Handles.DrawLine(
        new Vector3(spawnX, rect.y + 15f, 0f),
        new Vector3(spawnX, rect.y + rect.height - 15f, 0f)
    );

    Handles.EndGUI();

    GUI.color = new Color(1f, 1f, 1f, 0.5f);
    GUI.Label(new Rect(spawnX + 6f, rect.y + rect.height - 28f, 100, 20), "SPAWN");
    GUI.color = Color.white;
}
private void DrawPreviewEvents(Rect rect, float centerY)
{
    if (chart == null || chart.events == null)
        return;

    float spawnX = rect.x + previewSpawnX;
    float hitX = rect.x + previewHitX;

    foreach (RhythmEvent rhythmEvent in chart.events)
    {
        float eventTravelTime = GetPreviewTravelTime(rhythmEvent);

        float spawnTime = rhythmEvent.time - eventTravelTime;
        float despawnTime = rhythmEvent.time + 0.35f;
if (drawOnlyNearbyEventsInPreview)
{
    if (rhythmEvent.time < currentTime - previewLookBehind)
        continue;

    if (rhythmEvent.time > currentTime + previewLookAhead)
        continue;
}
        float t = Mathf.InverseLerp(spawnTime, rhythmEvent.time, currentTime);

        if (t < -0.1f || t > 1.2f)
            continue;

        float x = Mathf.LerpUnclamped(spawnX, hitX, t);
        float y = centerY + GetPreviewLaneOffset(rhythmEvent.type);

        float size = markerSize;

        if (showIntensity)
        {
            size += rhythmEvent.intensity * 8f;
        }

        Rect markerRect = new Rect(
            x - size * 0.5f,
            y - size * 0.5f,
            size,
            size
        );

        EditorGUI.DrawRect(markerRect, GetColorForType(rhythmEvent.type));

   if (showLabels)
{
    GUI.color = Color.white;
    GUI.Label(
        new Rect(markerRect.x + markerRect.width + 5f, markerRect.y - 2f, 80f, 20f),
        rhythmEvent.type
    );
}

        if (Mathf.Abs(currentTime - rhythmEvent.time) <= 0.16f)
        {
            DrawPreviewHitFlash(markerRect);
        }
    }

    GUI.color = Color.white;
}
private float GetPreviewTravelTime(RhythmEvent rhythmEvent)
{
    if (rhythmEvent.travelTime > 0f)
        return rhythmEvent.travelTime;

    // A zero value means "use the controller fallback", just like runtime.
    return linkedGameController != null ? linkedGameController.travelTime : 2.8f;
}
private float GetPreviewLaneOffset(string type)
{
    switch (type)
    {
        case "UP":
            return -50f;

        case "DOWN":
            return 50f;

        case "A_UP":
        case "B_UP":
            return -75f;

        case "A_DOWN":
        case "B_DOWN":
            return 75f;

        case "A":
            return -18f;

        case "B":
            return 18f;

        case "A_B":
            return 0f;

        default:
            return 0f;
    }
}
private void DrawPreviewHitFlash(Rect markerRect)
{
    Rect flashRect = new Rect(
        markerRect.x - 4f,
        markerRect.y - 4f,
        markerRect.width + 8f,
        markerRect.height + 8f
    );

    EditorGUI.DrawRect(flashRect, new Color(0f, 1f, 1f, 0.35f));
}
    private void SaveChart()
    {
        if (chartJson == null || chart == null)
        {
            Debug.LogError("No chart loaded.");
            return;
        }

        SortEvents();

        string assetPath = AssetDatabase.GetAssetPath(chartJson);

        if (string.IsNullOrEmpty(assetPath))
        {
            Debug.LogError("Could not get chart asset path.");
            return;
        }

        string fullPath = System.IO.Path.GetFullPath(assetPath);
        string json = JsonUtility.ToJson(chart, true);

        System.IO.File.WriteAllText(fullPath, json);

        AssetDatabase.Refresh();
        EditorUtility.SetDirty(chartJson);

        Debug.Log($"Saved chart: {fullPath}");
    }

    private void DrawChartInfo()
    {
        EditorGUILayout.LabelField("Source", chart.source);
        EditorGUILayout.LabelField("Difficulty", chart.difficulty);
        EditorGUILayout.LabelField("Tempo", chart.tempo.ToString("0.00"));
        EditorGUILayout.LabelField("Duration", chart.duration.ToString("0.00") + " sec");
        EditorGUILayout.LabelField("Events", chart.events.Count.ToString());

        EditorGUILayout.Space();
    }

    private void DrawLegend()
    {
        EditorGUILayout.LabelField("Selected Obstacle: " + selectedObstacleType);

        EditorGUILayout.BeginHorizontal();

        DrawLegendButton("A", GetColorForType("A"));
        DrawLegendButton("B", GetColorForType("B"));
        DrawLegendButton("A_B", GetColorForType("A_B"));
        DrawLegendButton("UP", GetColorForType("UP"));
        DrawLegendButton("DOWN", GetColorForType("DOWN"));
        DrawLegendButton("A_UP", GetColorForType("A_UP"));
        DrawLegendButton("A_DOWN", GetColorForType("A_DOWN"));
        DrawLegendButton("B_UP", GetColorForType("B_UP"));
        DrawLegendButton("B_DOWN", GetColorForType("B_DOWN"));

        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space();
    }
    private void DrawLegendButton(string label, Color color)
{
    GUIStyle style = new GUIStyle(GUI.skin.button);
    style.normal.textColor = Color.white;
    style.fontStyle = selectedObstacleType == label ? FontStyle.Bold : FontStyle.Normal;

    Color oldColor = GUI.backgroundColor;
    GUI.backgroundColor = selectedObstacleType == label ? color : Color.gray;

    if (GUILayout.Button(label, style, GUILayout.Width(70), GUILayout.Height(26)))
    {
        selectedObstacleType = label;
    }

    GUI.backgroundColor = oldColor;
}
  private void UpdateHoveredEvent(Vector2 mousePosition)
{
    Event e = Event.current;

    // Always update immediately when clicking or dragging.
    if (e.type == EventType.MouseDown ||
        e.type == EventType.MouseDrag ||
        e.type == EventType.MouseUp)
    {
        hoveredEventIndex = FindEventAtPosition(mousePosition);
        lastHoverMousePosition = mousePosition;
        lastHoverCheckTime = EditorApplication.timeSinceStartup;
        return;
    }

    // Ignore useless event types.
    if (e.type != EventType.MouseMove && e.type != EventType.Repaint)
        return;

    double now = EditorApplication.timeSinceStartup;

    bool mouseMovedEnough = Vector2.Distance(mousePosition, lastHoverMousePosition) > 4f;
    bool enoughTimePassed = now - lastHoverCheckTime >= hoverCheckInterval;

    if (!mouseMovedEnough && !enoughTimePassed)
        return;

    lastHoverMousePosition = mousePosition;
    lastHoverCheckTime = now;

    hoveredEventIndex = FindEventAtPosition(mousePosition);
}

    private void DrawTimeline()
    {
        float duration = Mathf.Max(chart.duration, GetLastEventTime() + 1f);
        float contentWidth = duration * pixelsPerSecond + 200f;

        Rect viewportRect = GUILayoutUtility.GetRect(
            position.width,
            trackHeight,
            GUILayout.ExpandWidth(true),
            GUILayout.Height(trackHeight)
        );

        Rect contentRect = new Rect(0, 0, contentWidth, trackHeight);

        if (isPlaying && autoScroll && draggedEventIndex == -1)
        {
            AutoScrollToPlayhead(viewportRect, contentRect);
        }

        scrollPosition = GUI.BeginScrollView(viewportRect, scrollPosition, contentRect);

 DrawBackground(contentRect);
DrawSections(contentRect);
DrawTimeGrid(contentRect, duration);
DrawTrackLine(contentRect);
DrawTravelTimeBars();
DrawEvents(contentRect);
DrawPlayhead(contentRect);

        HandleTimelineInput(contentRect);

        GUI.EndScrollView();
    }

    private void HandleTimelineInput(Rect contentRect)
    {
           Event e = Event.current;

    if (e.type != EventType.MouseMove &&
        e.type != EventType.MouseDown &&
        e.type != EventType.MouseDrag &&
        e.type != EventType.MouseUp &&
        e.type != EventType.Repaint)
    {
        return;
    }

    Vector2 mousePosition = e.mousePosition;

    UpdateHoveredEvent(mousePosition);


        if (hoveredEventIndex >= 0)
        {
            EditorGUIUtility.AddCursorRect(
                GetEventRect(chart.events[hoveredEventIndex]),
                MouseCursor.MoveArrow
            );
        }

       if (e.type == EventType.MouseDown && e.button == 0)
{
    if (hoveredEventIndex >= 0)
    {
        selectedEventIndex = hoveredEventIndex;

        draggedEventIndex = hoveredEventIndex;
        dragOffsetTime = chart.events[draggedEventIndex].time - MouseXToTime(mousePosition.x);

        e.Use();
    }
          else if (contentRect.Contains(mousePosition))
{
    int sectionIndex = FindSectionAtPosition(mousePosition);

    if (sectionIndex >= 0 && e.shift)
    {
        selectedSectionIndex = sectionIndex;
        selectedEventIndex = -1;
        e.Use();
    }
    else
    {
        AddEventAtPosition(mousePosition);
        e.Use();
    }
}
        }

        if (e.type == EventType.MouseDrag && e.button == 0 && draggedEventIndex >= 0)
        {
            float newTime = MouseXToTime(mousePosition.x) + dragOffsetTime;
            newTime = Mathf.Clamp(newTime, 0f, Mathf.Max(chart.duration, GetLastEventTime() + 1f));

            chart.events[draggedEventIndex].time = RoundTime(newTime);

            e.Use();
            Repaint();
        }

        if (e.type == EventType.MouseUp && e.button == 0 && draggedEventIndex >= 0)
        {
            draggedEventIndex = -1;
            SortEvents();
            e.Use();
            Repaint();
        }

        if (e.type == EventType.MouseDown && e.button == 1)
        {
            if (hoveredEventIndex >= 0)
            {
                RemoveEvent(hoveredEventIndex);
                e.Use();
            }
        }
    }

    private int FindSectionAtPosition(Vector2 mousePosition)
{
    if (chart == null || chart.sections == null)
        return -1;

    float time = MouseXToTime(mousePosition.x);

    for (int i = 0; i < chart.sections.Count; i++)
    {
        RhythmSection section = chart.sections[i];

        if (time >= section.start && time <= section.end)
            return i;
    }

    return -1;
}
private void AddSectionAtTime(float time)
{
    if (chart.sections == null)
        chart.sections = new List<RhythmSection>();

    RhythmSection section = new RhythmSection
    {
        start = Mathf.Max(0f, time),
        end = Mathf.Min(chart.duration, time + 8f),
        type = "normal",
        energy = 0.5f
    };

    chart.sections.Add(section);
    selectedSectionIndex = chart.sections.Count - 1;
    Repaint();
}
    private void DrawSections(Rect rect)
{
    if (!showSections)
        return;

    if (chart == null || chart.sections == null)
        return;

    float visibleStartX = scrollPosition.x - 100f;
    float visibleEndX = scrollPosition.x + position.width + 100f;

    foreach (RhythmSection section in chart.sections)
    {
        float startX = section.start * pixelsPerSecond;
        float endX = section.end * pixelsPerSecond;

        if (endX < visibleStartX || startX > visibleEndX)
            continue;

        Rect sectionRect = new Rect(
            startX,
            0f,
            Mathf.Max(2f, endX - startX),
            rect.height
        );

        EditorGUI.DrawRect(sectionRect, GetSectionColor(section.type));

        GUI.color = Color.white;
        GUI.Label(
            new Rect(startX + 5f, 22f, 120f, 20f),
            $"{section.type} {section.energy:0.00}"
        );
    }

    GUI.color = Color.white;
}
private Color GetSectionColor(string type)
{
    switch (type)
    {
        case "calm":
            return new Color(0.1f, 0.25f, 0.6f, 0.25f);

        case "normal":
            return new Color(0.3f, 0.3f, 0.3f, 0.18f);

        case "chorus":
            return new Color(0.8f, 0.6f, 0.1f, 0.28f);

        case "chaotic":
            return new Color(0.8f, 0.1f, 0.1f, 0.28f);

        default:
            return new Color(1f, 1f, 1f, 0.12f);
    }
}
    private void AddEventAtPosition(Vector2 mousePosition)
    {
        float time = RoundTime(MouseXToTime(mousePosition.x));

      RhythmEvent newEvent = new RhythmEvent
{
    time = time,
    type = selectedObstacleType,
    intensity = 1f,
    travelTime = defaultNewEventTravelTime,
    rotateOnApproach = false,
    spawnRotationDegrees = 180f
};

        chart.events.Add(newEvent);
        SortEvents();

        Debug.Log($"Added {selectedObstacleType} at {time:0.000}s");

        Repaint();
    }

    private void RemoveEvent(int index)
    {
        if (index < 0 || index >= chart.events.Count)
            return;

        RhythmEvent removed = chart.events[index];

        chart.events.RemoveAt(index);

        Debug.Log($"Removed {removed.type} at {removed.time:0.000}s");

        draggedEventIndex = -1;
        hoveredEventIndex = -1;
        selectedEventIndex = -1;
        Repaint();
    }

private int FindEventAtPosition(Vector2 mousePosition)
{
    if (chart == null || chart.events == null)
        return -1;

    float mouseTime = MouseXToTime(mousePosition.x);

    // Smaller search window = faster and less accidental hovering.
    float searchWindow = Mathf.Max(0.08f, 20f / pixelsPerSecond);

    for (int i = chart.events.Count - 1; i >= 0; i--)
    {
        RhythmEvent rhythmEvent = chart.events[i];

        float timeDiff = rhythmEvent.time - mouseTime;

        if (timeDiff < -searchWindow)
            break;

        if (timeDiff > searchWindow)
            continue;

        Rect rect = GetEventRect(rhythmEvent);

        Rect biggerRect = new Rect(
            rect.x - 5f,
            rect.y - 5f,
            rect.width + 10f,
            rect.height + 10f
        );

        if (biggerRect.Contains(mousePosition))
            return i;
    }

    return -1;
}
    private Rect GetEventRect(RhythmEvent rhythmEvent)
    {
        float centerY = trackHeight * 0.5f;

        float x = rhythmEvent.time * pixelsPerSecond;
        float y = GetYForType(rhythmEvent.type, centerY);

        float size = markerSize;

        if (showIntensity)
        {
            size += rhythmEvent.intensity * 10f;
        }

        return new Rect(
            x - size * 0.5f,
            y - size * 0.5f,
            size,
            size
        );
    }

    private float MouseXToTime(float mouseX)
    {
        return mouseX / pixelsPerSecond;
    }

    private float RoundTime(float time)
    {
        return Mathf.Round(time * 1000f) / 1000f;
    }

    private void SortEvents()
    {
        if (chart == null || chart.events == null)
            return;

        chart.events.Sort((a, b) => a.time.CompareTo(b.time));
    }

    private void AutoScrollToPlayhead(Rect viewportRect, Rect contentRect)
    {
        float playheadX = currentTime * pixelsPerSecond;
        float targetX = playheadX - viewportRect.width * 0.45f;

        targetX = Mathf.Clamp(targetX, 0f, Mathf.Max(0f, contentRect.width - viewportRect.width));

        scrollPosition.x = Mathf.Lerp(scrollPosition.x, targetX, 0.2f);
    }

    private void DrawBackground(Rect rect)
    {
        EditorGUI.DrawRect(rect, Color.black);
    }

    private void DrawTrackLine(Rect rect)
    {
        float centerY = rect.height * 0.5f;

        Handles.BeginGUI();
        Handles.color = Color.white;
        Handles.DrawLine(
            new Vector3(0, centerY, 0),
            new Vector3(rect.width, centerY, 0)
        );
        Handles.EndGUI();
    }

    private void DrawTimeGrid(Rect rect, float duration)
{
    float visibleStartTime = Mathf.Max(0f, scrollPosition.x / pixelsPerSecond);
    float visibleEndTime = Mathf.Min(duration, (scrollPosition.x + position.width) / pixelsPerSecond);

    int startSecond = Mathf.FloorToInt(visibleStartTime);
    int endSecond = Mathf.CeilToInt(visibleEndTime);

    Handles.BeginGUI();

    for (int second = startSecond; second <= endSecond; second++)
    {
        float x = second * pixelsPerSecond;

        bool major = second % 5 == 0;

        Handles.color = major
            ? new Color(1f, 1f, 1f, 0.35f)
            : new Color(1f, 1f, 1f, 0.12f);

        Handles.DrawLine(
            new Vector3(x, 0, 0),
            new Vector3(x, rect.height, 0)
        );

        if (major && pixelsPerSecond > 55f)
        {
            GUI.color = Color.white;
            GUI.Label(new Rect(x + 4, 4, 80, 20), second + "s");
        }
    }

    Handles.EndGUI();
}

   private void DrawEvents(Rect rect)
{
    float visibleStartX = scrollPosition.x - 100f;
    float visibleEndX = scrollPosition.x + position.width + 100f;

    for (int i = 0; i < chart.events.Count; i++)
    {
        RhythmEvent rhythmEvent = chart.events[i];

        float eventX = rhythmEvent.time * pixelsPerSecond;

        if (eventX < visibleStartX || eventX > visibleEndX)
            continue;

        Rect markerRect = GetEventRect(rhythmEvent);

        Color color = GetColorForType(rhythmEvent.type);

        if (i == selectedEventIndex)
        {
            Rect selectedRect = new Rect(
                markerRect.x - 5f,
                markerRect.y - 5f,
                markerRect.width + 10f,
                markerRect.height + 10f
            );

            EditorGUI.DrawRect(selectedRect, Color.cyan);
        }
        else if (i == hoveredEventIndex)
        {
            Rect outlineRect = new Rect(
                markerRect.x - 3f,
                markerRect.y - 3f,
                markerRect.width + 6f,
                markerRect.height + 6f
            );

            EditorGUI.DrawRect(outlineRect, Color.white);
        }

        EditorGUI.DrawRect(markerRect, color);

        if (showLabels && pixelsPerSecond > 90f)
        {
            GUI.color = Color.white;
            GUI.Label(
                new Rect(markerRect.x + markerRect.width + 5f, markerRect.y - 2f, 90, 20),
                rhythmEvent.type
            );
        }
    }

    GUI.color = Color.white;
}

private void DrawTravelTimeBars()
{
    if (chart == null || chart.events == null)
        return;

    bool hasSelectedEvent =
        selectedEventIndex >= 0 &&
        selectedEventIndex < chart.events.Count;

    if (!drawTravelTimeBars && !hasSelectedEvent)
        return;

    float visibleStartX = scrollPosition.x - 100f;
    float visibleEndX = scrollPosition.x + position.width + 100f;

    Handles.BeginGUI();

    float centerY = trackHeight * 0.5f;

    for (int i = 0; i < chart.events.Count; i++)
    {
        RhythmEvent rhythmEvent = chart.events[i];

        bool isSelected = i == selectedEventIndex;

        if (!drawTravelTimeBars && !isSelected)
            continue;

        float travel = rhythmEvent.travelTime;

        if (travel <= 0f)
            continue;

        float hitX = rhythmEvent.time * pixelsPerSecond;
        float spawnX = (rhythmEvent.time - travel) * pixelsPerSecond;

        if (hitX < visibleStartX || spawnX > visibleEndX)
            continue;

        float y = GetYForType(rhythmEvent.type, centerY);

        Handles.color = isSelected
            ? new Color(0f, 1f, 1f, 0.95f)
            : new Color(0f, 1f, 1f, 0.35f);

        Handles.DrawLine(
            new Vector3(spawnX, y, 0),
            new Vector3(hitX, y, 0)
        );

        Handles.DrawSolidDisc(
            new Vector3(spawnX, y, 0),
            Vector3.forward,
            isSelected ? 5f : 3f
        );

        Handles.DrawSolidDisc(
            new Vector3(hitX, y, 0),
            Vector3.forward,
            isSelected ? 4f : 2f
        );
    }

    Handles.EndGUI();
}
    private void DrawPlayhead(Rect rect)
    {
        float x = currentTime * pixelsPerSecond;

        Handles.BeginGUI();

        Handles.color = Color.cyan;
        Handles.DrawLine(
            new Vector3(x, 0, 0),
            new Vector3(x, rect.height, 0)
        );

        Handles.color = Color.white;
        Handles.EndGUI();

        GUI.color = Color.cyan;
        GUI.Label(new Rect(x + 6, rect.height - 24, 100, 20), FormatTime(currentTime));
        GUI.color = Color.white;
    }

    private float GetYForType(string type, float centerY)
    {
        switch (type)
        {
            case "UP":
                return centerY - 50f;

            case "DOWN":
                return centerY + 50f;

            case "A_UP":
            case "B_UP":
                return centerY - 75f;

            case "A_DOWN":
            case "B_DOWN":
                return centerY + 75f;

            case "A":
                return centerY - 18f;

            case "B":
                return centerY + 18f;

            case "A_B":
                return centerY;

            default:
                return centerY;
        }
    }

    private Color GetColorForType(string type)
    {
        switch (type)
        {
            case "A":
                return new Color(0.2f, 0.6f, 1f);

            case "B":
                return new Color(1f, 0.25f, 0.25f);

            case "A_B":
                return new Color(0.85f, 0.25f, 0.85f);

            case "UP":
                return new Color(0.2f, 1f, 0.35f);

            case "DOWN":
                return new Color(1f, 0.8f, 0.2f);

            case "A_UP":
                return new Color(0.7f, 0.3f, 1f);

            case "A_DOWN":
                return new Color(1f, 0.45f, 1f);

            case "B_UP":
                return new Color(1f, 0.55f, 0.2f);

            case "B_DOWN":
                return new Color(0.2f, 1f, 1f);

            default:
                return Color.gray;
        }
    }

    private float GetLastEventTime()
    {
        float last = 0f;

        if (chart == null || chart.events == null)
            return last;

        foreach (RhythmEvent rhythmEvent in chart.events)
        {
            if (rhythmEvent.time > last)
                last = rhythmEvent.time;
        }

        return last;
    }

   private void PlayPreview()
{
    if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
    {
        linkedGameController.EditorPlay();
        return;
    }

    if (audioClip == null)
    {
        Debug.LogError("Assign an AudioClip first.");
        return;
    }

    StopAllPreviewClips();

    int startSample = Mathf.FloorToInt(currentTime * audioClip.frequency);
    PlayClip(audioClip, startSample);

    playbackStartTime = currentTime;
    editorStartTime = EditorApplication.timeSinceStartup;
    isPlaying = true;
}

    private void PausePreview()
    {
       
if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
{
    linkedGameController.EditorPause();
    return;
} if (!isPlaying)
            return;
        currentTime = playbackStartTime + (float)(EditorApplication.timeSinceStartup - editorStartTime);

        StopAllPreviewClips();

        isPlaying = false;
        Repaint();
    }

    private void StopPreview()
    {
    if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
{
    linkedGameController.EditorStop();
    currentTime = 0f;
    Repaint();
    return;
}

        StopAllPreviewClips();

        isPlaying = false;
        currentTime = 0f;
        playbackStartTime = 0f;
        Repaint();
    }

    private void StopEditorPreview()
    {
        StopAllPreviewClips();
        isPlaying = false;
        playbackStartTime = 0f;
        Repaint();
    }

    private void SeekPreview(float newTime)
    {
    if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
{
    currentTime = Mathf.Clamp(newTime, 0f, chart.duration);
    linkedGameController.EditorSeek(currentTime);
    Repaint();
    return;
}
        currentTime = Mathf.Clamp(newTime, 0f, chart.duration);

        if (isPlaying)
        {
            PlayPreview();
        }

        Repaint();
    }

    private string FormatTime(float time)
    {
        int minutes = Mathf.FloorToInt(time / 60f);
        int seconds = Mathf.FloorToInt(time % 60f);
        int milliseconds = Mathf.FloorToInt((time - Mathf.Floor(time)) * 1000f);

        return $"{minutes:00}:{seconds:00}.{milliseconds:000}";
    }

    private static void PlayClip(AudioClip clip, int startSample)
    {
        Assembly unityEditorAssembly = typeof(AudioImporter).Assembly;
        Type audioUtilType = unityEditorAssembly.GetType("UnityEditor.AudioUtil");

        MethodInfo method = audioUtilType.GetMethod(
            "PlayPreviewClip",
            BindingFlags.Static | BindingFlags.Public,
            null,
            new Type[] { typeof(AudioClip), typeof(int), typeof(bool) },
            null
        );

        if (method != null)
        {
            method.Invoke(null, new object[] { clip, startSample, false });
            return;
        }

        method = audioUtilType.GetMethod(
            "PlayClip",
            BindingFlags.Static | BindingFlags.Public,
            null,
            new Type[] { typeof(AudioClip), typeof(int), typeof(bool) },
            null
        );

        if (method != null)
        {
            method.Invoke(null, new object[] { clip, startSample, false });
            return;
        }

        Debug.LogError("Could not find UnityEditor.AudioUtil.PlayPreviewClip or PlayClip.");
    }

    private static void StopAllPreviewClips()
    {
        Assembly unityEditorAssembly = typeof(AudioImporter).Assembly;
        Type audioUtilType = unityEditorAssembly.GetType("UnityEditor.AudioUtil");

        MethodInfo method = audioUtilType.GetMethod(
            "StopAllPreviewClips",
            BindingFlags.Static | BindingFlags.Public
        );

        if (method != null)
        {
            method.Invoke(null, null);
            return;
        }

        method = audioUtilType.GetMethod(
            "StopAllClips",
            BindingFlags.Static | BindingFlags.Public
        );

        if (method != null)
        {
            method.Invoke(null, null);
        }
    }
}

#endif
