#if UNITY_EDITOR
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;

public partial class RhythmChartTool
{
    private void ApplyDifficultyDefaults(bool forceAllEditableValues)
    {
        string difficulty = difficulties[Mathf.Clamp(difficultyIndex, 0, difficulties.Length - 1)];

        if (!useCustomObstaclePool || forceAllEditableValues)
        {
            allowA = true;
            allowB = true;
            allowAB = true;
            allowUp = difficulty != "easy";
            allowDown = difficulty != "easy";
            allowAUp = difficulty == "hard";
            allowADown = difficulty == "hard";
            allowBUp = difficulty == "hard";
            allowBDown = difficulty == "hard";
        }

        if (!overrideDensity || forceAllEditableValues)
            density = difficulty == "easy" ? 0.40f : difficulty == "medium" ? 0.68f : 1.00f;

        if (!overrideMinSpacing || forceAllEditableValues)
            minSpacing = difficulty == "easy" ? 0.85f : difficulty == "medium" ? 0.44f : 0.25f;

        if (!overrideMaxRepeats || forceAllEditableValues)
            maxRepeats = difficulty == "easy" ? 3 : 2;

        if (!overrideBeatAlignment || forceAllEditableValues)
        {
            beatAlignment = difficulty == "easy" ? 1.00f : difficulty == "medium" ? 0.94f : 0.84f;
            beatSnapTolerance = difficulty == "easy" ? 0.140f : difficulty == "medium" ? 0.125f : 0.110f;
            gridSubdivision = difficulty == "easy" ? 1 : difficulty == "medium" ? 2 : 4;
        }

        if (!overrideTimingOffset || forceAllEditableValues)
            timingOffset = 0f;

        if (!overrideTravelTimeVariation || forceAllEditableValues)
        {
            travelTimeChance = difficulty == "easy" ? 0.00f : difficulty == "medium" ? 0.16f : 0.34f;
            travelTimeMin = difficulty == "easy" ? 1.50f : difficulty == "medium" ? 1.65f : 1.25f;
            travelTimeMax = difficulty == "easy" ? 2.60f : difficulty == "medium" ? 2.45f : 2.85f;
        }

        if (!overrideRotationVariation || forceAllEditableValues)
        {
            rotationChance = difficulty == "easy" ? 0.00f : difficulty == "medium" ? 0.12f : 0.38f;
            rotationMinDegrees = difficulty == "easy" ? 180f : difficulty == "medium" ? 90f : 120f;
            rotationMaxDegrees = 180f;
        }

        if (forceAllEditableValues)
        {
            overrideDensity = false;
            overrideMinSpacing = false;
            overrideMaxRepeats = false;
            overrideBeatAlignment = false;
            overrideTimingOffset = false;
            overrideTravelTimeVariation = false;
            overrideRotationVariation = false;
        }
    }

    private string GetDifficultyDescription()
    {
        string difficulty = difficulties[Mathf.Clamp(difficultyIndex, 0, difficulties.Length - 1)];
        switch (difficulty)
        {
            case "easy": return "Easy: A/B/A+B only, wide spacing, strongest beat snapping, no surprise travel or rotation. Best for onboarding and first-pass charting.";
            case "medium": return "Medium: adds directions, denser rhythm, eighth-note beat grid, light travel and rotation variation. Good default for readable arcade play.";
            case "hard": return "Hard: all obstacle types, dense spacing, sixteenth-note beat grid, stronger travel-time and rotation variation. Use after validating readability.";
            default: return string.Empty;
        }
    }

    private static string GetObstacleTooltip(string type)
    {
        switch (type)
        {
            case "A": return "Single A-button obstacle.";
            case "B": return "Single B-button obstacle.";
            case "UP": return "Single Up input obstacle.";
            case "DOWN": return "Single Down input obstacle.";
            case "A_B": return "Combo obstacle requiring A + B.";
            case "A_UP": return "Combo obstacle requiring A + Up.";
            case "A_DOWN": return "Combo obstacle requiring A + Down.";
            case "B_UP": return "Combo obstacle requiring B + Up.";
            case "B_DOWN": return "Combo obstacle requiring B + Down.";
            default: return "Obstacle type.";
        }
    }

    private string BuildAllowedTypes()
    {
        StringBuilder types = new StringBuilder();
        AppendAllowedType(types, allowA, "A");
        AppendAllowedType(types, allowB, "B");
        AppendAllowedType(types, allowAB, "A_B");
        AppendAllowedType(types, allowUp, "UP");
        AppendAllowedType(types, allowDown, "DOWN");
        AppendAllowedType(types, allowAUp, "A_UP");
        AppendAllowedType(types, allowADown, "A_DOWN");
        AppendAllowedType(types, allowBUp, "B_UP");
        AppendAllowedType(types, allowBDown, "B_DOWN");
        return types.ToString();
    }

    private static void AppendAllowedType(StringBuilder builder, bool allowed, string type)
    {
        if (!allowed)
            return;

        if (builder.Length > 0)
            builder.Append(',');

        builder.Append(type);
    }

    private static string F(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}

internal static class RhythmChartToolUi
{
    public static GUIStyle CardStyle { get; private set; }
    public static GUIStyle TitleStyle { get; private set; }
    public static GUIStyle SubtitleStyle { get; private set; }
    public static GUIStyle PrimaryButtonStyle { get; private set; }

    public static void EnsureStyles()
    {
        if (CardStyle != null)
            return;

        CardStyle = new GUIStyle(EditorStyles.helpBox)
        {
            padding = new RectOffset(12, 12, 10, 12),
            margin = new RectOffset(10, 10, 8, 8)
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

        PrimaryButtonStyle = new GUIStyle(GUI.skin.button)
        {
            fontStyle = FontStyle.Bold,
            fontSize = 13
        };
    }

    public static void BeginCard(string title)
    {
        EnsureStyles();
        EditorGUILayout.BeginVertical(CardStyle);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
    }

    public static void EndCard()
    {
        EditorGUILayout.EndVertical();
    }
}
#endif
