#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private void DrawHeader()
    {
        Rect rect = GUILayoutUtility.GetRect(10f, 58f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(rect, RhythmTrackVisualizerUi.HeaderColor);

        GUI.Label(new Rect(rect.x + 14f, rect.y + 9f, 360f, 22f), "Rhythm Track Visualizer", RhythmTrackVisualizerUi.TitleStyle);
        GUI.Label(new Rect(rect.x + 15f, rect.y + 32f, 520f, 18f), "Designer workspace for editing chart timing, sections, travel-time overrides, and previewing song feel.", RhythmTrackVisualizerUi.SubtitleStyle);

        float buttonWidth = 112f;
        float buttonHeight = 28f;
        float gap = 6f;
        float totalWidth = buttonWidth * 3f + gap * 2f;
        float x = rect.xMax - totalWidth - 14f;
        float y = rect.y + 14f;

        if (GUI.Button(new Rect(x, y, buttonWidth, buttonHeight), "Reload"))
            LoadChart();

        x += buttonWidth + gap;
        bool oldEnabled = GUI.enabled;
        GUI.enabled = HasValidChart() && chartJson != null;
        if (GUI.Button(new Rect(x, y, buttonWidth, buttonHeight), "Save"))
            SaveChart();
        GUI.enabled = oldEnabled;

        x += buttonWidth + gap;
        oldEnabled = GUI.enabled;
        GUI.enabled = HasValidChart();
        if (GUI.Button(new Rect(x, y, buttonWidth, buttonHeight), "Export PNG"))
            ExportTimelinePng();
        GUI.enabled = oldEnabled;
    }

    private void DrawNoChartState()
    {
        GUILayout.Space(14f);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(18f);
            using (new EditorGUILayout.VerticalScope(RhythmTrackVisualizerUi.CardStyle, GUILayout.Width(Mathf.Min(620f, position.width - 36f))))
            {
                GUILayout.Label("Load a rhythm chart", RhythmTrackVisualizerUi.SectionTitleStyle);
                EditorGUILayout.HelpBox("Pick a generated JSON TextAsset from Assets/Charts. The window will auto-find a matching AudioClip from Assets/Music when possible.", MessageType.Info);

                TextAsset newJson = (TextAsset)EditorGUILayout.ObjectField("Chart JSON", chartJson, typeof(TextAsset), false);
                if (newJson != chartJson)
                    SetChartJson(newJson);

                AudioClip newClip = (AudioClip)EditorGUILayout.ObjectField("Audio Clip", audioClip, typeof(AudioClip), false);
                if (newClip != audioClip)
                    SetAudioClip(newClip);

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(chartJson == null))
                    {
                        if (GUILayout.Button("Load Chart", GUILayout.Height(30f)))
                            LoadChart();
                    }

                    if (GUILayout.Button("Use Selected JSON", GUILayout.Height(30f)))
                    {
                        if (Selection.activeObject is TextAsset selectedJson)
                            SetChartJson(selectedJson);
                    }
                }
            }
            GUILayout.FlexibleSpace();
        }
    }

    private void DrawLeftSidebar()
    {
        // No nested scrollview here. The whole bottom deck scrolls as one stable area.
        DrawChartCard();
        DrawPaletteCard();
        DrawViewCard();
        DrawRuntimeCard();
    }

    private void DrawChartCard()
    {
        RhythmTrackVisualizerUi.BeginCard("Chart Setup");

        TextAsset newJson = (TextAsset)EditorGUILayout.ObjectField("Chart JSON", chartJson, typeof(TextAsset), false);
        if (newJson != chartJson)
            SetChartJson(newJson);

        AudioClip newClip = (AudioClip)EditorGUILayout.ObjectField("Audio Clip", audioClip, typeof(AudioClip), false);
        if (newClip != audioClip)
            SetAudioClip(newClip);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Reload"))
                LoadChart();

            using (new EditorGUI.DisabledScope(!HasValidChart()))
            {
                if (GUILayout.Button("Save"))
                    SaveChart();
            }
        }

        if (chart != null)
        {
            GUILayout.Space(4f);
            RhythmTrackVisualizerUi.MiniStat("Source", string.IsNullOrWhiteSpace(chart.source) ? "-" : chart.source);
            RhythmTrackVisualizerUi.MiniStat("Difficulty", string.IsNullOrWhiteSpace(chart.difficulty) ? "-" : chart.difficulty.ToUpperInvariant());
            RhythmTrackVisualizerUi.MiniStat("Tempo", chart.tempo.ToString("0.00"));
            RhythmTrackVisualizerUi.MiniStat("Duration", FormatTime(chart.duration));
        }

        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawPaletteCard()
    {
        RhythmTrackVisualizerUi.BeginCard("Obstacle Palette");
        GUILayout.Label("Click the timeline to add the selected obstacle.", EditorStyles.miniLabel);
        for (int i = 0; i < ObstacleTypes.Length; i++)
        {
            if (i % 5 == 0)
                EditorGUILayout.BeginHorizontal();

            DrawObstaclePill(ObstacleTypes[i]);

            if (i % 5 == 4 || i == ObstacleTypes.Length - 1)
                EditorGUILayout.EndHorizontal();
        }

        defaultNewEventTravelTime = EditorGUILayout.FloatField(new GUIContent("New Event Travel", "0 means use the controller default travel time."), Mathf.Max(0f, defaultNewEventTravelTime));
        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawObstaclePill(string type)
    {
        Color previousBackground = GUI.backgroundColor;
        GUI.backgroundColor = selectedObstacleType == type ? GetColorForType(type) : new Color(0.42f, 0.42f, 0.42f);

        GUIStyle style = new GUIStyle(GUI.skin.button)
        {
            fontStyle = selectedObstacleType == type ? FontStyle.Bold : FontStyle.Normal,
            normal = { textColor = Color.white }
        };

        if (GUILayout.Button(type, style, GUILayout.Height(24f), GUILayout.MinWidth(62f)))
            selectedObstacleType = type;

        GUI.backgroundColor = previousBackground;
    }

    private void DrawViewCard()
    {
        RhythmTrackVisualizerUi.BeginCard("View Options");
        GUILayout.Label("Switch Timeline / Preview with the buttons in the top-right transport bar.", EditorStyles.miniLabel);
        GUILayout.Space(5f);

        showSections = EditorGUILayout.Toggle("Show Sections", showSections);
        drawTravelTimeBars = EditorGUILayout.Toggle("Travel Bars", drawTravelTimeBars);
        showLabels = EditorGUILayout.Toggle("Labels", showLabels);
        showIntensity = EditorGUILayout.Toggle("Intensity Size", showIntensity);
        autoScroll = EditorGUILayout.Toggle("Auto Scroll", autoScroll);

        pixelsPerSecond = EditorGUILayout.Slider("Zoom", pixelsPerSecond, 40f, 500f);
        markerSize = EditorGUILayout.Slider("Marker Size", markerSize, 6f, 32f);

        if (mode == WorkspaceMode.GameplayPreview)
        {
            GUILayout.Space(4f);
            previewSpawnX = EditorGUILayout.FloatField("Spawn X", previewSpawnX);
            previewHitX = EditorGUILayout.FloatField("Hit X", previewHitX);
            drawOnlyNearbyEventsInPreview = EditorGUILayout.Toggle("Nearby Only", drawOnlyNearbyEventsInPreview);
            previewLookBehind = EditorGUILayout.FloatField("Look Behind", Mathf.Max(0f, previewLookBehind));
            previewLookAhead = EditorGUILayout.FloatField("Look Ahead", Mathf.Max(0.1f, previewLookAhead));
        }

        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawRuntimeCard()
    {
        RhythmTrackVisualizerUi.BeginCard("Runtime Sync");
        syncWithRunningGame = EditorGUILayout.Toggle("Sync With Play Mode", syncWithRunningGame);

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("Find Running Controller"))
                FindRunningGameController();

            linkedGameController = (RhythmGameController)EditorGUILayout.ObjectField("Controller", linkedGameController, typeof(RhythmGameController), true);
        }

        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("Enter Play Mode to drive the real RhythmGameController from this window.", MessageType.None);

        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawChartSummaryStrip()
    {
        Rect rect = GUILayoutUtility.GetRect(10f, 34f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(rect, new Color(0.13f, 0.13f, 0.15f));

        int eventCount = chart != null && chart.events != null ? chart.events.Count : 0;
        int sectionCount = chart != null && chart.sections != null ? chart.sections.Count : 0;
        GUI.Label(new Rect(rect.x + 10f, rect.y + 8f, 180f, 18f), $"Events: {eventCount}", EditorStyles.boldLabel);
        GUI.Label(new Rect(rect.x + 130f, rect.y + 8f, 180f, 18f), $"Sections: {sectionCount}", EditorStyles.boldLabel);
        GUI.Label(new Rect(rect.x + 260f, rect.y + 8f, 220f, 18f), $"Current: {FormatTime(currentTime)}", EditorStyles.boldLabel);

        string editing = selectedEventIndex >= 0 ? "Editing Event" : selectedSectionIndex >= 0 ? "Editing Section" : "Click timeline to add notes";
        GUI.Label(new Rect(rect.xMax - 260f, rect.y + 8f, 250f, 18f), editing, EditorStyles.miniBoldLabel);
    }
}
#endif
