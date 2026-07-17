#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer : EditorWindow
{
    private enum WorkspaceMode
    {
        Timeline,
        GameplayPreview
    }

    private static readonly string[] ObstacleTypes =
    {
        "A", "B", "A_B", "UP", "DOWN", "A_UP", "A_DOWN", "B_UP", "B_DOWN"
    };

    private const double HoverCheckInterval = 1.0 / 20.0;
    private const float TimelineMinHeight = 180f;
    private const float TimelineMaxHeight = 250f;
    private const float CompactColumnGap = 8f;

    private TextAsset chartJson;
    private AudioClip audioClip;
    private RhythmChart chart;
    private RhythmGameController linkedGameController;

    private Vector2 timelineScrollPosition;
    private Vector2 bottomScrollPosition;
    private float lastTimelineViewportWidth;
    private float lastTimelineContentWidth;

    private WorkspaceMode mode = WorkspaceMode.Timeline;
    private int selectedEventIndex = -1;
    private int selectedSectionIndex = -1;
    private string selectedObstacleType = "A";

    private bool syncWithRunningGame = true;
    private double lastControllerSearchTime;
    private double lastRepaintTime;

    private bool isPlaying;
    private double editorStartTime;
    private float playbackStartTime;
    private float currentTime;

    private float pixelsPerSecond = 120f;
    private float timelineHeight = 220f;
    private float markerSize = 15f;
    private bool showSections = true;
    private bool showLabels;
    private bool showIntensity = true;
    private bool autoScroll = true;
    private bool drawTravelTimeBars;

    private float previewTrackHeight = 260f;
    private float previewSpawnX = 850f;
    private float previewHitX = 180f;
    private bool drawOnlyNearbyEventsInPreview = true;
    private float previewLookBehind = 0.5f;
    private float previewLookAhead = 5.0f;

    private int hoveredEventIndex = -1;
    private int draggedEventIndex = -1;
    private float dragOffsetTime;
    private double lastHoverCheckTime;
    private Vector2 lastHoverMousePosition;

    private float defaultNewEventTravelTime;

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
        StopEditorPreview();
        EditorApplication.update -= EditorUpdate;
    }

    private void OnGUI()
    {
        RhythmTrackVisualizerUi.EnsureStyles();
        HandleKeyboardShortcuts();
        DrawHeader();

        if (chart == null)
        {
            DrawNoChartState();
            return;
        }

        DrawWorkspace();
    }

    private void DrawWorkspace()
    {
        using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
        {
            DrawMainTimelineArea();
            DrawBottomControlDeck();
        }
    }

    private void DrawMainTimelineArea()
    {
        DrawTransportStrip();
        DrawChartSummaryStrip();

        // Keep the timeline important, but do not let it swallow the whole window.
        // The bottom editor deck needs room for the palette, selected-note inspector,
        // section list, and audio-designer controls.
        float canvasHeight = Mathf.Clamp(position.height * 0.28f, TimelineMinHeight, TimelineMaxHeight);

        Rect canvasRect = GUILayoutUtility.GetRect(
            10f,
            canvasHeight,
            GUILayout.ExpandWidth(true),
            GUILayout.Height(canvasHeight));

        if (mode == WorkspaceMode.GameplayPreview)
            DrawGameplayPreview(canvasRect);
        else
            DrawTimeline(canvasRect);
    }

    private void DrawBottomControlDeck()
    {
        // Stable IMGUI layout: one full-width scroll area, no nested column scrollviews.
        // This avoids Unity's GUILayout state errors and prevents empty fixed-width panels.
        bottomScrollPosition = EditorGUILayout.BeginScrollView(
            bottomScrollPosition,
            false,
            true,
            GUILayout.ExpandWidth(true),
            GUILayout.ExpandHeight(true));

        using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandWidth(true)))
        {
            DrawColumnLayout(DrawLeftSidebar, 0.32f);
            GUILayout.Space(CompactColumnGap);
            DrawColumnLayout(DrawSelectionInspectorColumn, 0.34f);
            GUILayout.Space(CompactColumnGap);
            DrawColumnLayout(DrawSectionListColumn, 0.34f);
        }

        EditorGUILayout.EndScrollView();
    }

    private void DrawColumnLayout(Action drawContent, float widthRatio)
    {
        if (drawContent == null)
            return;

        float totalGap = CompactColumnGap * 2f + 28f;
        float availableWidth = Mathf.Max(720f, position.width - totalGap);
        float columnWidth = Mathf.Max(260f, availableWidth * Mathf.Clamp01(widthRatio));

        using (new EditorGUILayout.VerticalScope(
            EditorStyles.helpBox,
            GUILayout.Width(columnWidth),
            GUILayout.ExpandHeight(false)))
        {
            drawContent();
        }
    }

    private float GetColumnMinWidth()
    {
        // Column width is controlled by DrawBottomControlDeck's explicit areas.
        // Keep this tiny so nested IMGUI groups do not force fixed-width columns
        // and leave unused grey space on wide editor windows.
        return 260f;
    }

    private bool HasValidChart()
    {
        return chart != null && chart.events != null;
    }

    private float ChartDuration
    {
        get
        {
            if (chart == null)
                return 0f;

            return Mathf.Max(chart.duration, GetLastEventTime() + 1f);
        }
    }
}
#endif
