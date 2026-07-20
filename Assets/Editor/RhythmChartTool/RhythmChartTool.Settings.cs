#if UNITY_EDITOR
using System.Globalization;
using System.Linq;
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
            string[] allowed = RhythmChartGenerationDefaults.GetAllowedTypesForDifficulty(difficulty);
            allowA = allowed.Contains("A");
            allowB = allowed.Contains("B");
            allowAB = allowed.Contains("A_B");
            allowUp = allowed.Contains("UP");
            allowDown = allowed.Contains("DOWN");
            allowAUp = allowed.Contains("A_UP");
            allowADown = allowed.Contains("A_DOWN");
            allowBUp = allowed.Contains("B_UP");
            allowBDown = allowed.Contains("B_DOWN");
        }

        if (!overrideDensity || forceAllEditableValues)
            density = difficulty == "easy" ? 0.55f : difficulty == "medium" ? 0.62f : 0.72f;

        if (!overrideMinSpacing || forceAllEditableValues)
            minSpacing = difficulty == "easy" ? 0.70f : difficulty == "medium" ? 0.36f : 0.20f;

        if (!overrideMaxRepeats || forceAllEditableValues)
            maxRepeats = difficulty == "easy" ? 3 : 2;

        if (!overrideBeatAlignment || forceAllEditableValues)
        {
            beatAlignment = 1.00f;
            beatSnapTolerance = difficulty == "easy" ? 0.165f : difficulty == "medium" ? 0.160f : 0.150f;
            gridSubdivision = difficulty == "hard" ? 2 : 1;
        }

        if (!overrideTimingOffset || forceAllEditableValues)
            timingOffset = 0f;

        if (!overrideForceTempo || forceAllEditableValues)
            forceTempo = 120f;

        if (!overrideFirstBeat || forceAllEditableValues)
            firstBeatTime = 0f;

        if (!overrideTravelTimeVariation || forceAllEditableValues)
        {
            travelTimeChance = 0.00f;
            travelTimeMin = difficulty == "easy" ? 1.50f : difficulty == "medium" ? 1.65f : 1.85f;
            travelTimeMax = difficulty == "easy" ? 2.60f : difficulty == "medium" ? 2.45f : 2.55f;
        }

        if (!overrideRotationVariation || forceAllEditableValues)
        {
            rotationChance = 0.00f;
            rotationMinDegrees = difficulty == "easy" ? 180f : 90f;
            rotationMaxDegrees = 180f;
        }

        if (forceAllEditableValues)
        {
            overrideDensity = false;
            overrideMinSpacing = false;
            overrideMaxRepeats = false;
            overrideBeatAlignment = false;
            overrideTimingOffset = false;
            overrideForceTempo = false;
            overrideFirstBeat = false;
            overrideTravelTimeVariation = false;
            overrideRotationVariation = false;
            useAccurateTempoSearch = false;
            useHighQualityBeatAnalysis = false;
            RhythmChartGenerationDefaults.AnalyzerOptions analyzerDefaults = RhythmChartGenerationDefaults.GetDefaultAnalyzerOptions();
            useStudioAccuracyMode = analyzerDefaults.studioAccuracy;
            useDemucsVocalSeparation = analyzerDefaults.useDemucs;
            demucsModel = analyzerDefaults.demucsModel;
            demucsDevice = string.Empty;
            forceDemucsRefresh = false;
        }
    }

    private string GetDifficultyDescription()
    {
        string difficulty = difficulties[Mathf.Clamp(difficultyIndex, 0, difficulties.Length - 1)];
        switch (difficulty)
        {
            case "easy": return "Easy: A/B/A+B, wide spacing, strongest beat snapping, no surprise travel or rotation.";
            case "medium": return "Medium: A/B/A+B plus Up/Down, mostly on the main beat.";
            case "hard": return "Hard: all supported single and combo inputs on a denser beat grid.";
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
