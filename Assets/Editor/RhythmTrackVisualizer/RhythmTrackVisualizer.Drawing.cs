#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private void DrawTimelineBackground(Rect rect)
    {
        EditorGUI.DrawRect(rect, new Color(0.035f, 0.035f, 0.045f));
    }

    private void DrawTrackLine(Rect rect)
    {
        float centerY = rect.height * 0.5f;
        Handles.BeginGUI();
        Handles.color = new Color(1f, 1f, 1f, 0.72f);
        Handles.DrawLine(new Vector3(0f, centerY, 0f), new Vector3(rect.width, centerY, 0f));
        Handles.EndGUI();
    }

    private void DrawTimeGrid(Rect rect, float duration)
    {
        float visibleStartTime = Mathf.Max(0f, timelineScrollPosition.x / pixelsPerSecond);
        float visibleEndTime = Mathf.Min(duration, (timelineScrollPosition.x + position.width) / pixelsPerSecond);
        int startSecond = Mathf.FloorToInt(visibleStartTime);
        int endSecond = Mathf.CeilToInt(visibleEndTime);

        Handles.BeginGUI();
        for (int second = startSecond; second <= endSecond; second++)
        {
            float x = second * pixelsPerSecond;
            bool major = second % 5 == 0;
            Handles.color = major ? new Color(1f, 1f, 1f, 0.30f) : new Color(1f, 1f, 1f, 0.10f);
            Handles.DrawLine(new Vector3(x, 0f, 0f), new Vector3(x, rect.height, 0f));

            if (major && pixelsPerSecond > 55f)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.82f);
                GUI.Label(new Rect(x + 4f, 4f, 80f, 20f), second + "s");
            }
        }
        Handles.EndGUI();
        GUI.color = Color.white;
    }

    private void DrawSections(Rect rect)
    {
        if (!showSections || chart == null || chart.sections == null)
            return;

        float visibleStartX = timelineScrollPosition.x - 100f;
        float visibleEndX = timelineScrollPosition.x + position.width + 100f;

        for (int i = 0; i < chart.sections.Count; i++)
        {
            RhythmSection section = chart.sections[i];
            float startX = section.start * pixelsPerSecond;
            float endX = section.end * pixelsPerSecond;
            if (endX < visibleStartX || startX > visibleEndX)
                continue;

            Color color = GetSectionColor(section.type);
            if (i == selectedSectionIndex)
                color.a = 0.52f;

            Rect sectionRect = new Rect(startX, 0f, Mathf.Max(2f, endX - startX), rect.height);
            EditorGUI.DrawRect(sectionRect, color);

            GUI.color = Color.white;
            GUI.Label(new Rect(startX + 5f, 22f, 180f, 20f), string.Format("{0}  {1:0.00}", section.type, section.energy));
        }

        GUI.color = Color.white;
    }

    private void DrawEvents(Rect rect)
    {
        if (!HasValidChart())
            return;

        float visibleStartX = timelineScrollPosition.x - 100f;
        float visibleEndX = timelineScrollPosition.x + position.width + 100f;

        for (int i = 0; i < chart.events.Count; i++)
        {
            RhythmEvent rhythmEvent = chart.events[i];
            float eventX = rhythmEvent.time * pixelsPerSecond;
            if (eventX < visibleStartX || eventX > visibleEndX)
                continue;

            Rect markerRect = GetEventRect(rhythmEvent);
            if (i == selectedEventIndex)
                EditorGUI.DrawRect(Expand(markerRect, 6f), Color.cyan);
            else if (i == hoveredEventIndex)
                EditorGUI.DrawRect(Expand(markerRect, 4f), Color.white);

            EditorGUI.DrawRect(markerRect, GetColorForType(rhythmEvent.type));

            if (showLabels && pixelsPerSecond > 90f)
            {
                GUI.color = Color.white;
                GUI.Label(new Rect(markerRect.x + markerRect.width + 5f, markerRect.y - 2f, 90f, 20f), rhythmEvent.type);
            }
        }

        GUI.color = Color.white;
    }

    private void DrawTravelTimeBars(Rect rect)
    {
        if (chart == null || chart.events == null)
            return;

        bool hasSelectedEvent = selectedEventIndex >= 0 && selectedEventIndex < chart.events.Count;
        if (!drawTravelTimeBars && !hasSelectedEvent)
            return;

        float visibleStartX = timelineScrollPosition.x - 100f;
        float visibleEndX = timelineScrollPosition.x + position.width + 100f;
        float centerY = timelineHeight * 0.5f;

        Handles.BeginGUI();
        for (int i = 0; i < chart.events.Count; i++)
        {
            RhythmEvent rhythmEvent = chart.events[i];
            bool selected = i == selectedEventIndex;
            if (!drawTravelTimeBars && !selected)
                continue;

            float travel = rhythmEvent.travelTime;
            if (travel <= 0f)
                continue;

            float hitX = rhythmEvent.time * pixelsPerSecond;
            float spawnX = (rhythmEvent.time - travel) * pixelsPerSecond;
            if (hitX < visibleStartX || spawnX > visibleEndX)
                continue;

            float y = GetYForType(rhythmEvent.type, centerY);
            Handles.color = selected ? new Color(0f, 1f, 1f, 0.95f) : new Color(0f, 1f, 1f, 0.32f);
            Handles.DrawLine(new Vector3(spawnX, y, 0f), new Vector3(hitX, y, 0f));
            Handles.DrawSolidDisc(new Vector3(spawnX, y, 0f), Vector3.forward, selected ? 5f : 3f);
            Handles.DrawSolidDisc(new Vector3(hitX, y, 0f), Vector3.forward, selected ? 4f : 2f);
        }
        Handles.EndGUI();
    }

    private void DrawPlayhead(Rect rect)
    {
        float x = currentTime * pixelsPerSecond;
        Handles.BeginGUI();
        Handles.color = Color.cyan;
        Handles.DrawLine(new Vector3(x, 0f, 0f), new Vector3(x, rect.height, 0f));
        Handles.EndGUI();

        GUI.color = Color.cyan;
        GUI.Label(new Rect(x + 6f, rect.height - 24f, 100f, 20f), FormatTime(currentTime));
        GUI.color = Color.white;
    }

    private static Rect Expand(Rect rect, float amount)
    {
        return new Rect(rect.x - amount, rect.y - amount, rect.width + amount * 2f, rect.height + amount * 2f);
    }

    private Color GetSectionColor(string type)
    {
        switch (type)
        {
            case "calm": return new Color(0.1f, 0.25f, 0.6f, 0.25f);
            case "normal": return new Color(0.3f, 0.3f, 0.3f, 0.18f);
            case "chorus": return new Color(0.8f, 0.6f, 0.1f, 0.28f);
            case "chaotic": return new Color(0.8f, 0.1f, 0.1f, 0.28f);
            default: return new Color(1f, 1f, 1f, 0.12f);
        }
    }

    private Color GetColorForType(string type)
    {
        switch (type)
        {
            case "A": return new Color(0.2f, 0.6f, 1f);
            case "B": return new Color(1f, 0.25f, 0.25f);
            case "A_B": return new Color(0.85f, 0.25f, 0.85f);
            case "UP": return new Color(0.2f, 1f, 0.35f);
            case "DOWN": return new Color(1f, 0.8f, 0.2f);
            case "A_UP": return new Color(0.7f, 0.3f, 1f);
            case "A_DOWN": return new Color(1f, 0.45f, 1f);
            case "B_UP": return new Color(1f, 0.55f, 0.2f);
            case "B_DOWN": return new Color(0.2f, 1f, 1f);
            default: return Color.gray;
        }
    }

    private float GetYForType(string type, float centerY)
    {
        switch (type)
        {
            case "UP": return centerY - 50f;
            case "DOWN": return centerY + 50f;
            case "A_UP":
            case "B_UP": return centerY - 75f;
            case "A_DOWN":
            case "B_DOWN": return centerY + 75f;
            case "A": return centerY - 18f;
            case "B": return centerY + 18f;
            case "A_B": return centerY;
            default: return centerY;
        }
    }
}
#endif
