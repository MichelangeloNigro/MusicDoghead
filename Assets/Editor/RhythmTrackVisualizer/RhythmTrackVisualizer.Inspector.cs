#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private void DrawRightInspector()
    {
        // Kept for compatibility with older layout code. The current layout uses
        // DrawSelectionInspectorColumn + DrawSectionListColumn under the timeline.
        using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
        {
            DrawSelectionInspectorColumn();
            DrawSectionListColumn();
        }
    }

    private void DrawSelectionInspectorColumn()
    {
        // No nested scrollview. The entire bottom deck scrolls as one stable area.
        DrawSelectionInspector();
        DrawSelectedTimelineToolsCard();
    }

    private void DrawSectionListColumn()
    {
        // No nested scrollview. Keeps the bottom panels visually aligned and avoids
        // IMGUI layout drift when the mouse moves over the section list.
        DrawSectionTools();
        DrawShortcutsCard();
    }

    private void DrawSelectionInspector()
    {
        if (selectedEventIndex >= 0 && chart != null && chart.events != null && selectedEventIndex < chart.events.Count)
        {
            DrawEventInspector(chart.events[selectedEventIndex]);
            return;
        }

        if (selectedSectionIndex >= 0 && chart != null && chart.sections != null && selectedSectionIndex < chart.sections.Count)
        {
            DrawSectionInspector(chart.sections[selectedSectionIndex]);
            return;
        }

        RhythmTrackVisualizerUi.BeginCard("Selection Inspector");
        EditorGUILayout.HelpBox("Select a note, or Shift-click a section band in the timeline. Empty click adds a note using the selected obstacle type.", MessageType.Info);
        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawEventInspector(RhythmEvent rhythmEvent)
    {
        RhythmTrackVisualizerUi.BeginCard("Selected Note");

        string oldType = rhythmEvent.type;
        rhythmEvent.type = EditorGUILayout.TextField("Obstacle", rhythmEvent.type);
        rhythmEvent.time = EditorGUILayout.FloatField("Hit Time", Mathf.Max(0f, rhythmEvent.time));
        rhythmEvent.intensity = EditorGUILayout.Slider("Intensity", rhythmEvent.intensity, 0f, 1f);

        GUILayout.Space(4f);
        EditorGUILayout.LabelField("Travel / Readability", EditorStyles.boldLabel);
        rhythmEvent.travelTime = EditorGUILayout.FloatField(
            new GUIContent("Travel Override", "0 uses the game controller default travel time."),
            Mathf.Max(0f, rhythmEvent.travelTime));
        if (GUILayout.Button("Use Controller Default Travel"))
            rhythmEvent.travelTime = 0f;

        GUILayout.Space(4f);
        EditorGUILayout.LabelField("Rotation Trick", EditorStyles.boldLabel);
        rhythmEvent.rotateOnApproach = EditorGUILayout.Toggle("Rotate On Approach", rhythmEvent.rotateOnApproach);
        using (new EditorGUI.DisabledScope(!rhythmEvent.rotateOnApproach))
        {
            if (rhythmEvent.rotateOnApproach && Mathf.Approximately(rhythmEvent.spawnRotationDegrees, 0f))
                rhythmEvent.spawnRotationDegrees = 180f;

            rhythmEvent.spawnRotationDegrees = EditorGUILayout.Slider("Spawn Rotation", rhythmEvent.spawnRotationDegrees, -360f, 360f);
        }

        GUILayout.Space(8f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Duplicate"))
                DuplicateSelectedEvent();

            if (GUILayout.Button("Delete", RhythmTrackVisualizerUi.DangerButtonStyle))
            {
                RemoveEvent(selectedEventIndex);
                RhythmTrackVisualizerUi.EndCard();
                return;
            }
        }

        if (oldType != rhythmEvent.type)
            selectedObstacleType = rhythmEvent.type;

        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawSectionInspector(RhythmSection section)
    {
        RhythmTrackVisualizerUi.BeginCard("Selected Section");

        section.start = EditorGUILayout.FloatField("Start", Mathf.Max(0f, section.start));
        section.end = EditorGUILayout.FloatField("End", Mathf.Max(section.start, section.end));
        section.type = EditorGUILayout.TextField("Type", section.type);
        section.energy = EditorGUILayout.Slider("Energy", section.energy, 0f, 1f);

        GUILayout.Space(5f);
        DrawSectionTypeButtons(section);

        GUILayout.Space(8f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Fit To Playhead"))
            {
                section.start = Mathf.Max(0f, currentTime);
                section.end = Mathf.Min(ChartDuration, currentTime + 8f);
            }

            if (GUILayout.Button("Delete", RhythmTrackVisualizerUi.DangerButtonStyle))
            {
                chart.sections.RemoveAt(selectedSectionIndex);
                selectedSectionIndex = -1;
                RhythmTrackVisualizerUi.EndCard();
                return;
            }
        }

        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawSelectedTimelineToolsCard()
    {
        RhythmTrackVisualizerUi.BeginCard("Timeline Actions");

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Jump to Selection"))
                JumpToSelectedItem();

            if (GUILayout.Button("Playhead Here"))
                SeekPreview(GetSelectedItemTime());
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Add Note at Playhead"))
                AddEventAtTime(currentTime);

            if (GUILayout.Button("Add Section"))
                AddSectionAtTime(currentTime);
        }

        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawSectionTools()
    {
        RhythmTrackVisualizerUi.BeginCard("Song Sections");

        if (chart.sections == null)
            chart.sections = new System.Collections.Generic.List<RhythmSection>();

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Add At Playhead"))
                AddSectionAtTime(currentTime);

            if (GUILayout.Button("Sort"))
                SortSections();
        }

        if (chart.sections.Count == 0)
        {
            EditorGUILayout.HelpBox("No song sections yet. Add sections to drive score multipliers and camera mood.", MessageType.None);
        }
        else
        {
            for (int i = 0; i < chart.sections.Count; i++)
            {
                RhythmSection section = chart.sections[i];
                string label = string.Format("{0:00}. {1}   {2} - {3}", i + 1, section.type, FormatTime(section.start), FormatTime(section.end));
                Color old = GUI.backgroundColor;
                GUI.backgroundColor = i == selectedSectionIndex ? GetSectionColor(section.type) : old;
                if (GUILayout.Button(label, GUILayout.Height(24f)))
                {
                    selectedSectionIndex = i;
                    selectedEventIndex = -1;
                    JumpToTime(section.start);
                }
                GUI.backgroundColor = old;
            }
        }

        RhythmTrackVisualizerUi.EndCard();
    }

    private void DrawSectionTypeButtons(RhythmSection section)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Calm")) section.type = "calm";
            if (GUILayout.Button("Normal")) section.type = "normal";
            if (GUILayout.Button("Chorus")) section.type = "chorus";
            if (GUILayout.Button("Chaotic")) section.type = "chaotic";
        }
    }

    private void DrawShortcutsCard()
    {
        RhythmTrackVisualizerUi.BeginCard("Quick Help");
        GUILayout.Label("Left click empty timeline: add note", EditorStyles.miniLabel);
        GUILayout.Label("Drag note: move hit time", EditorStyles.miniLabel);
        GUILayout.Label("Right click note: delete", EditorStyles.miniLabel);
        GUILayout.Label("Shift + click section: edit section", EditorStyles.miniLabel);
        GUILayout.Label("Space: play / pause preview", EditorStyles.miniLabel);
        RhythmTrackVisualizerUi.EndCard();
    }

    private void JumpToSelectedItem()
    {
        JumpToTime(GetSelectedItemTime());
    }

    private float GetSelectedItemTime()
    {
        if (selectedEventIndex >= 0 && chart != null && chart.events != null && selectedEventIndex < chart.events.Count)
            return chart.events[selectedEventIndex].time;

        if (selectedSectionIndex >= 0 && chart != null && chart.sections != null && selectedSectionIndex < chart.sections.Count)
            return chart.sections[selectedSectionIndex].start;

        return currentTime;
    }

    private void JumpToTime(float time)
    {
        currentTime = Mathf.Clamp(time, 0f, Mathf.Max(0.001f, ChartDuration));
        FocusPlayheadInTimeline(true, true);
        Repaint();
    }
}
#endif
