#if UNITY_EDITOR

using UnityEditor;
using System.Diagnostics;
using System.IO;
using UnityEngine;

public class RhythmChartTool : EditorWindow
{
    private AudioClip mp3File;
    private string pythonPath = "python";
    private int difficultyIndex = 0;
    private readonly string[] difficulties = { "easy", "medium", "hard" };
    private int seed = 1234;

    [MenuItem("Tools/Rhythm Game/Chart Generator")]
    public static void Open()
    {
        GetWindow<RhythmChartTool>("Chart Generator");
    }

    private void OnGUI()
    {
        GUILayout.Label("Rhythm Chart Generator", EditorStyles.boldLabel);

        mp3File = (AudioClip)EditorGUILayout.ObjectField(
            "MP3 File",
            mp3File,
            typeof(AudioClip),
            false
        );

        pythonPath = EditorGUILayout.TextField("Python Path", pythonPath);

        difficultyIndex = EditorGUILayout.Popup(
            "Difficulty",
            difficultyIndex,
            difficulties
        );

        seed = EditorGUILayout.IntField("Seed", seed);

        if (GUILayout.Button("Generate Chart"))
        {
            GenerateChart();
        }
    }

    private void GenerateChart()
    {
        if (mp3File == null)
        {
            UnityEngine.Debug.LogError("Select an MP3 file first.");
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

        ProcessStartInfo startInfo = new ProcessStartInfo
        {
            FileName = pythonPath,
            Arguments = $"\"{scriptPath}\" --input \"{fullInputPath}\" --output \"{outputPath}\" --difficulty {difficulty} --seed {seed}",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        Process process = new Process();
        process.StartInfo = startInfo;

        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                UnityEngine.Debug.Log(e.Data);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                UnityEngine.Debug.LogError(e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();

        AssetDatabase.Refresh();

        if (process.ExitCode == 0)
        {
            UnityEngine.Debug.Log($"Chart generated: {outputPath}");
        }
        else
        {
            UnityEngine.Debug.LogError("Python chart generation failed.");
        }

        process.Dispose();
    }
}

#endif