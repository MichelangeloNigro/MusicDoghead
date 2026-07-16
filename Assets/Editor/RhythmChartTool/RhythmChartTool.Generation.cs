#if UNITY_EDITOR
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public partial class RhythmChartTool
{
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

        string difficulty = difficulties[Mathf.Clamp(difficultyIndex, 0, difficulties.Length - 1)];
        string assetPath = AssetDatabase.GetAssetPath(mp3File);
        string fullInputPath = Path.GetFullPath(assetPath);
        string songName = Path.GetFileNameWithoutExtension(assetPath);
        string outputFolder = Path.Combine(Application.dataPath, "Charts");
        Directory.CreateDirectory(outputFolder);

        string outputPath = Path.Combine(outputFolder, songName + "_" + difficulty + ".json");
        string scriptPath = Path.GetFullPath("Tools/analyze_song.py");

        if (!File.Exists(scriptPath))
        {
            UnityEngine.Debug.LogError("Python script not found: " + scriptPath);
            return;
        }

        StringBuilder arguments = BuildArguments(scriptPath, fullInputPath, outputPath, difficulty);
        UnityEngine.Debug.Log("Rhythm chart command line:\n" + pythonPath + " " + arguments);

        ProcessStartInfo startInfo = new ProcessStartInfo
        {
            FileName = pythonPath,
            Arguments = arguments.ToString(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using (Process process = new Process())
        {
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
                {
                    lock (stderrLines)
                        stderrLines.Add(e.Data);
                }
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

                UnityEngine.Debug.Log("Chart generated: " + outputPath);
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
        }
    }

    private StringBuilder BuildArguments(string scriptPath, string fullInputPath, string outputPath, string difficulty)
    {
        StringBuilder arguments = new StringBuilder();
        arguments.Append("\"").Append(scriptPath).Append("\"");
        arguments.Append(" --input \"").Append(fullInputPath).Append("\"");
        arguments.Append(" --output \"").Append(outputPath).Append("\"");
        arguments.Append(" --difficulty ").Append(difficulty);
        arguments.Append(" --seed ").Append(seed);

        float controllerTravelTime = targetController != null ? targetController.travelTime : 2.8f;
        arguments.Append(" --default-travel-time ").Append(F(controllerTravelTime));

        if (useCustomObstaclePool)
            arguments.Append(" --allowed-types \"").Append(BuildAllowedTypes()).Append("\"");
        if (overrideDensity)
            arguments.Append(" --density ").Append(F(density));
        if (overrideMinSpacing)
            arguments.Append(" --min-spacing ").Append(F(minSpacing));
        if (overrideMaxRepeats)
            arguments.Append(" --max-repeats ").Append(maxRepeats);
        if (overrideBeatAlignment)
        {
            arguments.Append(" --beat-alignment ").Append(F(beatAlignment));
            arguments.Append(" --beat-snap-tolerance ").Append(F(beatSnapTolerance));
            arguments.Append(" --grid-subdivision ").Append(gridSubdivision);
        }
        if (overrideTimingOffset)
            arguments.Append(" --timing-offset ").Append(F(timingOffset));
        if (overrideTravelTimeVariation)
        {
            arguments.Append(" --travel-time-chance ").Append(F(travelTimeChance));
            arguments.Append(" --travel-time-min ").Append(F(travelTimeMin));
            arguments.Append(" --travel-time-max ").Append(F(travelTimeMax));
        }
        if (overrideRotationVariation)
        {
            arguments.Append(" --rotation-chance ").Append(F(rotationChance));
            arguments.Append(" --rotation-min-degrees ").Append(F(rotationMinDegrees));
            arguments.Append(" --rotation-max-degrees ").Append(F(rotationMaxDegrees));
        }

        return arguments;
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
                UnityEngine.Debug.LogWarning("Generated chart was not found as a Unity asset: " + assetOutputPath);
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
