#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private float GetLastEventTime()
    {
        float last = 0f;
        if (chart == null || chart.events == null)
            return last;

        foreach (RhythmEvent rhythmEvent in chart.events)
            if (rhythmEvent.time > last)
                last = rhythmEvent.time;

        return last;
    }

    private string FormatTime(float time)
    {
        time = Mathf.Max(0f, time);
        int minutes = Mathf.FloorToInt(time / 60f);
        int seconds = Mathf.FloorToInt(time % 60f);
        int milliseconds = Mathf.FloorToInt((time - Mathf.Floor(time)) * 1000f);
        return string.Format("{0:00}:{1:00}.{2:000}", minutes, seconds, milliseconds);
    }
}

internal static class RhythmTrackVisualizerUi
{
    public static readonly Color HeaderColor = new Color(0.08f, 0.09f, 0.12f);

    public static GUIStyle CardStyle { get; private set; }
    public static GUIStyle TitleStyle { get; private set; }
    public static GUIStyle SubtitleStyle { get; private set; }
    public static GUIStyle SectionTitleStyle { get; private set; }
    public static GUIStyle DangerButtonStyle { get; private set; }

    public static void EnsureStyles()
    {
        if (CardStyle != null)
            return;

        CardStyle = new GUIStyle(EditorStyles.helpBox)
        {
            padding = new RectOffset(10, 10, 8, 10),
            margin = new RectOffset(6, 6, 6, 6)
        };

        TitleStyle = new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 18,
            normal = { textColor = Color.white }
        };

        SubtitleStyle = new GUIStyle(EditorStyles.miniLabel)
        {
            normal = { textColor = new Color(0.75f, 0.78f, 0.86f) }
        };

        SectionTitleStyle = new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 12
        };

        DangerButtonStyle = new GUIStyle(GUI.skin.button)
        {
            normal = { textColor = new Color(1f, 0.35f, 0.35f) },
            fontStyle = FontStyle.Bold
        };
    }

    public static void BeginCard(string title)
    {
        EnsureStyles();
        EditorGUILayout.BeginVertical(CardStyle);
        GUILayout.Label(title, SectionTitleStyle);
    }

    public static void EndCard()
    {
        EditorGUILayout.EndVertical();
    }

    public static void MiniStat(string label, string value)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(label, EditorStyles.miniBoldLabel, GUILayout.Width(82f));
            GUILayout.Label(value, EditorStyles.miniLabel);
        }
    }
}
#endif
