#if UNITY_EDITOR

using UnityEditor;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text;
using UnityEngine;

public class RhythmChartTool : EditorWindow
{
    private const string DefaultPythonPath = @"C:\Program Files\Python311\python.exe";

    private AudioClip mp3File;
    private RhythmGameController targetController;
    private string pythonPath = DefaultPythonPath;
    private int difficultyIndex = 0;
    private readonly string[] difficulties = { "easy", "medium", "hard" };
    private int seed = 1234;

    private bool useCustomObstaclePool = false;
    private bool allowA = true;
    private bool allowB = true;
    private bool allowAB = true;
    private bool allowUp = false;
    private bool allowDown = false;
    private bool allowAUp = false;
    private bool allowADown = false;
    private bool allowBUp = false;
    private bool allowBDown = false;

    private bool overrideDensity = false;
    private float density = 0.45f;
    private bool overrideMinSpacing = false;
    private float minSpacing = 0.65f;
    private bool overrideMaxRepeats = false;
    private int maxRepeats = 3;

    private bool overrideTravelTimeVariation = false;
    private float travelTimeChance = 0f;
    private float travelTimeMin = 1.5f;
    private float travelTimeMax = 2.6f;

    private bool overrideRotationVariation = false;
    private float rotationChance = 0f;
    private float rotationMinDegrees = 120f;
    private float rotationMaxDegrees = 180f;

    private bool autoAssignGeneratedChart = true;
    private bool autoAssignSongOnController = true;

    private void OnEnable()
    {
        if (string.IsNullOrWhiteSpace(pythonPath) || pythonPath == "python")
            pythonPath = DefaultPythonPath;

        FindGameController();
        ApplyDifficultyDefaults(false);
    }

    private void FindGameController()
    {
        if (targetController != null)
            return;

        targetController = UnityEngine.Object.FindAnyObjectByType<RhythmGameController>(
            FindObjectsInactive.Include
        );
    }

    [MenuItem("Tools/Rhythm Game/Chart Generator")]
    public static void Open()
    {
        GetWindow<RhythmChartTool>("Chart Generator");
    }

    private static GUIContent Tip(string label, string tooltip)
    {
        return new GUIContent(label, tooltip);
    }

    private void OnGUI()
    {
        GUILayout.Label("Rhythm Chart Generator", EditorStyles.boldLabel);

        mp3File = (AudioClip)EditorGUILayout.ObjectField(
            Tip("Song AudioClip", "The song Unity asset to analyze. The generated JSON stores this file path in source, and the editor can also assign this clip to the target controller AudioSource."),
            mp3File,
            typeof(AudioClip),
            false
        );

        targetController = (RhythmGameController)EditorGUILayout.ObjectField(
            Tip("Target Controller", "Automatically finds the first RhythmGameController in the open scene, including inactive objects. You can still assign a different controller manually."),
            targetController,
            typeof(RhythmGameController),
            true
        );

        pythonPath = EditorGUILayout.TextField(Tip("Python Path", "Python executable used to run Tools/analyze_song.py. Defaults to C:/Program Files/Python311/python.exe."), pythonPath);

        EditorGUI.BeginChangeCheck();
        difficultyIndex = EditorGUILayout.Popup(
            Tip("Difficulty", "Main preset. Easy uses A, B, and A+B with more breathing room. Medium adds directions and some variation. Hard uses every obstacle type, denser spacing, more custom travel times, and more upside-down/rotated notes."),
            difficultyIndex,
            difficulties
        );
        if (EditorGUI.EndChangeCheck())
            ApplyDifficultyDefaults(false);

        seed = EditorGUILayout.IntField(Tip("Seed", "Repeatable randomness. Same song + same settings + same seed should produce the same chart. Change it to get a different obstacle order/variation without changing difficulty."), seed);

        EditorGUILayout.Space();
        GUILayout.Label("Obstacle Pool", EditorStyles.boldLabel);
        useCustomObstaclePool = EditorGUILayout.Toggle(
            Tip("Customize Obstacles", "OFF: the selected difficulty decides which obstacle types can appear. ON: you manually choose the exact obstacle types allowed, while difficulty still controls density, spacing, travel-time variety, and rotation chance."),
            useCustomObstaclePool
        );

        using (new EditorGUI.DisabledScope(!useCustomObstaclePool))
        {
            DrawObstacleToggleRow("Basic", ref allowA, "A", ref allowB, "B");
            allowAB = EditorGUILayout.ToggleLeft(Tip("A_B (A + B Combo)", GetObstacleTooltip("A_B")), allowAB);
            DrawObstacleToggleRow("Directions", ref allowUp, "UP", ref allowDown, "DOWN");
            DrawObstacleToggleRow("A Combos", ref allowAUp, "A_UP", ref allowADown, "A_DOWN");
            DrawObstacleToggleRow("B Combos", ref allowBUp, "B_UP", ref allowBDown, "B_DOWN");
        }

        EditorGUILayout.HelpBox(
            "Hover any label to see what it does. Difficulty controls the default density, spacing, repeats, travel-time variety and upside-down chance. Enable an override only when you want to lock a custom value instead of following the selected difficulty.",
            MessageType.Info
        );

        if (GUILayout.Button(Tip("Apply Selected Difficulty Defaults", "Reset obstacle pool, density, spacing, repeat limit, travel-time variation, and rotation variation back to the currently selected difficulty.")))
            ApplyDifficultyDefaults(true);

        EditorGUILayout.Space();
        GUILayout.Label("Difficulty Overrides", EditorStyles.boldLabel);
        DrawOptionalFloat("Density", "How full the chart tries to be relative to the selected minimum spacing. Example: with 100 playable seconds, 0.50s spacing, and density 0.50, desired events are about 100 / 0.50 * 0.50 = 100. The final count can be lower if the song has fewer readable musical points.", ref overrideDensity, ref density, 0f, 1f);
        DrawOptionalFloat("Minimum Spacing", "Minimum seconds between selected notes before the generator considers another note readable. Higher values make more breathing room. Lower values allow denser charts.", ref overrideMinSpacing, ref minSpacing, 0.05f, 2f);
        DrawOptionalInt("Max Repeats", "Maximum times the same obstacle type may appear in a row before the generator forces a different allowed type. Lower values create more visual/input variety.", ref overrideMaxRepeats, ref maxRepeats, 1, 8);

        EditorGUILayout.Space();
        GUILayout.Label("Visual / Timing Diversity", EditorStyles.boldLabel);
        overrideTravelTimeVariation = EditorGUILayout.Toggle(Tip("Override Travel Variation", "OFF: difficulty decides how often notes get non-default travelTime. ON: use the values below. A non-default travel time changes how fast/slow a note travels from spawn to hit point."), overrideTravelTimeVariation);
        using (new EditorGUI.DisabledScope(!overrideTravelTimeVariation))
        {
            travelTimeChance = EditorGUILayout.Slider(Tip("Custom Travel Chance", "Chance per event to write a custom travelTime into JSON. 0 means every event uses the controller default travelTime. 1 means every eligible event tries to get a custom travelTime."), travelTimeChance, 0f, 1f);
            travelTimeMin = EditorGUILayout.FloatField(Tip("Travel Time Min", "Lowest custom travelTime in seconds. Smaller values make obstacles arrive faster and feel more sudden."), Mathf.Max(0.05f, travelTimeMin));
            travelTimeMax = EditorGUILayout.FloatField(Tip("Travel Time Max", "Highest custom travelTime in seconds. Larger values make obstacles appear earlier and travel more slowly."), Mathf.Max(travelTimeMin, travelTimeMax));
        }

        overrideRotationVariation = EditorGUILayout.Toggle(Tip("Override Upside Down", "OFF: difficulty decides how often obstacles spawn rotated/upside-down. ON: use the values below. Rotated events are written with rotateOnApproach and spawnRotationDegrees."), overrideRotationVariation);
        using (new EditorGUI.DisabledScope(!overrideRotationVariation))
        {
            rotationChance = EditorGUILayout.Slider(Tip("Upside Down Chance", "Chance per event to spawn rotated and rotate back to normal while approaching the hit point. This chance is also weighted by musical intensity, so strong moments are more likely to rotate."), rotationChance, 0f, 1f);
            rotationMinDegrees = EditorGUILayout.Slider(Tip("Rotation Min Degrees", "Smallest absolute spawn rotation in degrees for rotated notes. 180 means fully upside-down. 90 means sideways can appear."), rotationMinDegrees, 0f, 180f);
            rotationMaxDegrees = EditorGUILayout.Slider(Tip("Rotation Max Degrees", "Largest absolute spawn rotation in degrees for rotated notes. Keep this at 180 if you want possible upside-down notes."), Mathf.Max(rotationMinDegrees, rotationMaxDegrees), rotationMinDegrees, 180f);
        }

        // Keep all non-overridden values visibly synced with the selected difficulty.
        ApplyDifficultyDefaults(false);

        EditorGUILayout.Space();
        GUILayout.Label("After Generation", EditorStyles.boldLabel);
        autoAssignGeneratedChart = EditorGUILayout.Toggle(Tip("Assign Chart To Controller", "After generation, assign the generated JSON TextAsset to targetController.chartJson."), autoAssignGeneratedChart);
        autoAssignSongOnController = EditorGUILayout.Toggle(Tip("Assign Song To AudioSource", "After generation, assign the selected Song AudioClip to the AudioSource referenced by the target controller."), autoAssignSongOnController);

        if (GUILayout.Button(Tip("Generate Chart", "Run the Python analyzer, create Assets/Charts/<song>_<difficulty>.json, refresh Unity assets, and optionally assign the chart/song to the target controller.")))
        {
            GenerateChart();
        }
    }

    private void DrawObstacleToggleRow(string label, ref bool leftValue, string leftLabel, ref bool rightValue, string rightLabel)
    {
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel(Tip(label, "Allowed obstacle input types. If Customize Obstacles is off, this row is shown only as the current difficulty preset."));
        leftValue = EditorGUILayout.ToggleLeft(Tip(leftLabel, GetObstacleTooltip(leftLabel)), leftValue, GUILayout.Width(90f));
        rightValue = EditorGUILayout.ToggleLeft(Tip(rightLabel, GetObstacleTooltip(rightLabel)), rightValue, GUILayout.Width(90f));
        EditorGUILayout.EndHorizontal();
    }

    private static string GetObstacleTooltip(string type)
    {
        switch (type)
        {
            case "A": return "Single A-button obstacle.";
            case "B": return "Single B-button obstacle.";
            case "UP": return "Single Up input obstacle.";
            case "DOWN": return "Single Down input obstacle.";
            case "A_B": return "Combo obstacle requiring A + B. Available from Easy difficulty.";
            case "A_UP": return "Combo obstacle requiring A + Up. Hard by default.";
            case "A_DOWN": return "Combo obstacle requiring A + Down. Hard by default.";
            case "B_UP": return "Combo obstacle requiring B + Up. Hard by default.";
            case "B_DOWN": return "Combo obstacle requiring B + Down. Hard by default.";
            default: return "Obstacle type.";
        }
    }

    private void DrawOptionalFloat(string label, string tooltip, ref bool enabled, ref float value, float min, float max)
    {
        EditorGUILayout.BeginHorizontal();
        enabled = EditorGUILayout.Toggle(Tip("", enabled ? "Override enabled. This value will be passed to Python instead of using the difficulty preset." : "Override disabled. The selected difficulty controls this value."), enabled, GUILayout.Width(18f));
        using (new EditorGUI.DisabledScope(!enabled))
            value = EditorGUILayout.Slider(Tip(label, tooltip), value, min, max);
        EditorGUILayout.EndHorizontal();
    }

    private void DrawOptionalInt(string label, string tooltip, ref bool enabled, ref int value, int min, int max)
    {
        EditorGUILayout.BeginHorizontal();
        enabled = EditorGUILayout.Toggle(Tip("", enabled ? "Override enabled. This value will be passed to Python instead of using the difficulty preset." : "Override disabled. The selected difficulty controls this value."), enabled, GUILayout.Width(18f));
        using (new EditorGUI.DisabledScope(!enabled))
            value = EditorGUILayout.IntSlider(Tip(label, tooltip), value, min, max);
        EditorGUILayout.EndHorizontal();
    }

    private void ApplyDifficultyDefaults(bool forceAllEditableValues)
    {
        string difficulty = difficulties[difficultyIndex];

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
            overrideTravelTimeVariation = false;
            overrideRotationVariation = false;
        }
    }

    private void GenerateChart()
    {
        FindGameController();

        if (mp3File == null)
        {
            UnityEngine.Debug.LogError("Select a song AudioClip first.");
            return;
        }

        if (useCustomObstaclePool && string.IsNullOrEmpty(BuildAllowedTypes()))
        {
            UnityEngine.Debug.LogError("Enable at least one obstacle type.");
            return;
        }

        string difficulty = difficulties[difficultyIndex];

        string assetPath = AssetDatabase.GetAssetPath(mp3File);
        string fullInputPath = Path.GetFullPath(assetPath);

        string songName = Path.GetFileNameWithoutExtension(assetPath);
        string outputFolder = Path.Combine(Application.dataPath, "Charts");

        Directory.CreateDirectory(outputFolder);

        string outputPath = Path.Combine(outputFolder, $"{songName}_{difficulty}.json");

        string scriptPath = Path.GetFullPath("Tools/analyze_song.py");

        if (!File.Exists(scriptPath))
        {
            UnityEngine.Debug.LogError($"Python script not found: {scriptPath}");
            return;
        }

        StringBuilder arguments = new StringBuilder();
        arguments.Append($"\"{scriptPath}\" --input \"{fullInputPath}\" --output \"{outputPath}\" --difficulty {difficulty} --seed {seed}");
        float controllerTravelTime = targetController != null ? targetController.travelTime : 2.8f;
        arguments.Append($" --default-travel-time {F(controllerTravelTime)}");

        if (useCustomObstaclePool)
            arguments.Append($" --allowed-types \"{BuildAllowedTypes()}\"");
        if (overrideDensity)
            arguments.Append($" --density {F(density)}");
        if (overrideMinSpacing)
            arguments.Append($" --min-spacing {F(minSpacing)}");
        if (overrideMaxRepeats)
            arguments.Append($" --max-repeats {maxRepeats}");
        if (overrideTravelTimeVariation)
        {
            arguments.Append($" --travel-time-chance {F(travelTimeChance)}");
            arguments.Append($" --travel-time-min {F(travelTimeMin)}");
            arguments.Append($" --travel-time-max {F(travelTimeMax)}");
        }
        if (overrideRotationVariation)
        {
            arguments.Append($" --rotation-chance {F(rotationChance)}");
            arguments.Append($" --rotation-min-degrees {F(rotationMinDegrees)}");
            arguments.Append($" --rotation-max-degrees {F(rotationMaxDegrees)}");
        }

        UnityEngine.Debug.Log($"Rhythm chart command line:\n{pythonPath} {arguments}");

        ProcessStartInfo startInfo = new ProcessStartInfo
        {
            FileName = pythonPath,
            Arguments = arguments.ToString(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        Process process = new Process();
        process.StartInfo = startInfo;

        List<string> stderrLines = new List<string>();

        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                UnityEngine.Debug.Log(e.Data);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                lock (stderrLines)
                    stderrLines.Add(e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        process.WaitForExit();

        AssetDatabase.Refresh();

        if (process.ExitCode == 0)
        {
            lock (stderrLines)
            {
                foreach (string line in stderrLines)
                    UnityEngine.Debug.LogWarning(line);
            }

            UnityEngine.Debug.Log($"Chart generated: {outputPath}");
            AssignGeneratedAssets(outputPath);
        }
        else
        {
            lock (stderrLines)
            {
                foreach (string line in stderrLines)
                    UnityEngine.Debug.LogError(line);
            }

            UnityEngine.Debug.LogError("Python chart generation failed.");
        }

        process.Dispose();
    }

    private static string F(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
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

    private void AssignGeneratedAssets(string outputPath)
    {
        if (targetController == null)
            return;

        SerializedObject serializedController = new SerializedObject(targetController);

        if (autoAssignGeneratedChart)
        {
            string assetOutputPath = ToAssetPath(outputPath);
            TextAsset generatedChart = AssetDatabase.LoadAssetAtPath<TextAsset>(assetOutputPath);
            if (generatedChart != null)
                serializedController.FindProperty("chartJson").objectReferenceValue = generatedChart;
            else
                UnityEngine.Debug.LogWarning($"Generated chart was not found as a Unity asset: {assetOutputPath}");
        }

        if (autoAssignSongOnController)
        {
            SerializedProperty audioSourceProperty = serializedController.FindProperty("audioSource");
            AudioSource source = audioSourceProperty.objectReferenceValue as AudioSource;
            if (source != null)
            {
                Undo.RecordObject(source, "Assign Rhythm Song");
                source.clip = mp3File;
                EditorUtility.SetDirty(source);
            }
        }

        serializedController.ApplyModifiedProperties();
        EditorUtility.SetDirty(targetController);
    }

    private static string ToAssetPath(string fullPath)
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string normalizedFullPath = Path.GetFullPath(fullPath);

        if (!normalizedFullPath.StartsWith(projectRoot))
            return fullPath;

        string relativePath = normalizedFullPath.Substring(projectRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return relativePath.Replace(Path.DirectorySeparatorChar, '/');
    }
}

#endif
