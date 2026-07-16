#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private void DrawGameplayPreview(Rect viewportRect)
    {
        Rect rect = new Rect(viewportRect.x, viewportRect.y, viewportRect.width, Mathf.Max(220f, viewportRect.height - 4f));
        EditorGUI.DrawRect(rect, new Color(0.035f, 0.035f, 0.045f));

        DrawPreviewSections(rect);
        float centerY = rect.y + rect.height * 0.5f;
        DrawPreviewTrackLine(rect, centerY);
        DrawPreviewHitLine(rect, centerY);
        DrawPreviewSpawnLine(rect, centerY);
        DrawPreviewEvents(rect, centerY);

        GUI.color = Color.white;
        GUI.Label(new Rect(rect.x + 14f, rect.y + 12f, 300f, 20f), "Gameplay Preview", RhythmTrackVisualizerUi.SectionTitleStyle);
        GUI.Label(new Rect(rect.x + 14f, rect.y + 36f, 420f, 20f), "Obstacle reaches HIT at event.time. Use this to check readability and travel-time overrides.");
    }

    private void DrawPreviewSections(Rect rect)
    {
        if (!showSections || chart == null || chart.sections == null || chart.sections.Count == 0)
            return;

        RhythmSection currentSection = GetCurrentSectionAtTime(currentTime);
        if (currentSection == null)
            return;

        Color background = GetSectionColor(currentSection.type);
        background.a = 0.18f;
        EditorGUI.DrawRect(rect, background);

        GUI.color = Color.white;
        GUI.Label(
            new Rect(rect.xMax - 260f, rect.y + 12f, 250f, 20f),
            string.Format("Section: {0} ({1:0.00})", currentSection.type, currentSection.energy),
            EditorStyles.boldLabel);
    }

    private RhythmSection GetCurrentSectionAtTime(float time)
    {
        if (chart == null || chart.sections == null)
            return null;

        for (int i = 0; i < chart.sections.Count; i++)
        {
            RhythmSection section = chart.sections[i];
            if (time >= section.start && time <= section.end)
                return section;
        }

        return null;
    }

    private void DrawPreviewTrackLine(Rect rect, float centerY)
    {
        Handles.BeginGUI();
        Handles.color = new Color(1f, 1f, 1f, 0.75f);
        Handles.DrawLine(new Vector3(rect.x + 20f, centerY, 0f), new Vector3(rect.xMax - 20f, centerY, 0f));
        Handles.EndGUI();
    }

    private void DrawPreviewHitLine(Rect rect, float centerY)
    {
        float hitX = rect.x + previewHitX;
        Handles.BeginGUI();
        Handles.color = Color.cyan;
        Handles.DrawLine(new Vector3(hitX, rect.y + 18f, 0f), new Vector3(hitX, rect.yMax - 18f, 0f));
        Handles.EndGUI();
        GUI.color = Color.cyan;
        GUI.Label(new Rect(hitX + 6f, rect.yMax - 30f, 80f, 20f), "HIT");
        GUI.color = Color.white;
    }

    private void DrawPreviewSpawnLine(Rect rect, float centerY)
    {
        float spawnX = rect.x + previewSpawnX;
        Handles.BeginGUI();
        Handles.color = new Color(1f, 1f, 1f, 0.25f);
        Handles.DrawLine(new Vector3(spawnX, rect.y + 18f, 0f), new Vector3(spawnX, rect.yMax - 18f, 0f));
        Handles.EndGUI();
        GUI.color = new Color(1f, 1f, 1f, 0.55f);
        GUI.Label(new Rect(spawnX + 6f, rect.yMax - 30f, 90f, 20f), "SPAWN");
        GUI.color = Color.white;
    }

    private void DrawPreviewEvents(Rect rect, float centerY)
    {
        if (!HasValidChart())
            return;

        float spawnX = rect.x + previewSpawnX;
        float hitX = rect.x + previewHitX;
        foreach (RhythmEvent rhythmEvent in chart.events)
        {
            if (drawOnlyNearbyEventsInPreview)
            {
                if (rhythmEvent.time < currentTime - previewLookBehind || rhythmEvent.time > currentTime + previewLookAhead)
                    continue;
            }

            float eventTravelTime = GetPreviewTravelTime(rhythmEvent);
            float spawnTime = rhythmEvent.time - eventTravelTime;
            float t = Mathf.InverseLerp(spawnTime, rhythmEvent.time, currentTime);
            if (t < -0.1f || t > 1.2f)
                continue;

            float x = Mathf.LerpUnclamped(spawnX, hitX, t);
            float y = centerY + GetPreviewLaneOffset(rhythmEvent.type);
            float size = markerSize + (showIntensity ? rhythmEvent.intensity * 8f : 0f);
            Rect markerRect = new Rect(x - size * 0.5f, y - size * 0.5f, size, size);
            EditorGUI.DrawRect(markerRect, GetColorForType(rhythmEvent.type));

            if (showLabels)
            {
                GUI.color = Color.white;
                GUI.Label(new Rect(markerRect.x + markerRect.width + 5f, markerRect.y - 2f, 80f, 20f), rhythmEvent.type);
            }

            if (Mathf.Abs(currentTime - rhythmEvent.time) <= 0.16f)
                EditorGUI.DrawRect(new Rect(markerRect.x - 4f, markerRect.y - 4f, markerRect.width + 8f, markerRect.height + 8f), new Color(0f, 1f, 1f, 0.35f));
        }

        GUI.color = Color.white;
    }

    private float GetPreviewTravelTime(RhythmEvent rhythmEvent)
    {
        if (rhythmEvent.travelTime > 0f)
            return rhythmEvent.travelTime;
        return linkedGameController != null ? linkedGameController.travelTime : 2.8f;
    }

    private float GetPreviewLaneOffset(string type)
    {
        switch (type)
        {
            case "UP": return -50f;
            case "DOWN": return 50f;
            case "A_UP":
            case "B_UP": return -75f;
            case "A_DOWN":
            case "B_DOWN": return 75f;
            case "A": return -18f;
            case "B": return 18f;
            default: return 0f;
        }
    }
}
#endif
