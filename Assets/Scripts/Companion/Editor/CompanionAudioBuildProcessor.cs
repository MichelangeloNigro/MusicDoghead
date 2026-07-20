#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public sealed class CompanionAudioBuildProcessor : IPostprocessBuildWithReport
{
    public int callbackOrder => 100;

    public void OnPostprocessBuild(BuildReport report)
    {
        string source = Path.Combine(Application.dataPath, "Music");
        if (!Directory.Exists(source))
            return;

        string streamingAssets = ResolveBuildStreamingAssets(report.summary.outputPath, report.summary.platform);
        if (string.IsNullOrWhiteSpace(streamingAssets))
        {
            Debug.LogWarning("Companion audio was not copied because this build platform's StreamingAssets path is not supported yet.");
            return;
        }

        string destination = Path.Combine(streamingAssets, "CompanionAudio");
        Directory.CreateDirectory(destination);
        foreach (string input in Directory.GetFiles(source))
        {
            string extension = Path.GetExtension(input);
            if (!string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase))
                continue;
            File.Copy(input, Path.Combine(destination, Path.GetFileName(input)), true);
        }
        string analyzerSource = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "analyze_song.py"));
        if (File.Exists(analyzerSource))
        {
            string buildRoot = report.summary.platform == BuildTarget.StandaloneOSX
                ? report.summary.outputPath
                : Path.GetDirectoryName(report.summary.outputPath) ?? string.Empty;
            string toolsFolder = Path.Combine(buildRoot, "Tools");
            Directory.CreateDirectory(toolsFolder);
            File.Copy(analyzerSource, Path.Combine(toolsFolder, "analyze_song.py"), true);
        }
        Debug.Log("Copied companion spectator audio to: " + destination);
    }

    private static string ResolveBuildStreamingAssets(string outputPath, BuildTarget target)
    {
        if (target == BuildTarget.StandaloneWindows || target == BuildTarget.StandaloneWindows64 || target == BuildTarget.StandaloneLinux64)
        {
            string folder = Path.GetDirectoryName(outputPath) ?? string.Empty;
            string name = Path.GetFileNameWithoutExtension(outputPath);
            return Path.Combine(folder, name + "_Data", "StreamingAssets");
        }
        if (target == BuildTarget.StandaloneOSX)
            return Path.Combine(outputPath, "Contents", "Resources", "Data", "StreamingAssets");
        return string.Empty;
    }
}
#endif
