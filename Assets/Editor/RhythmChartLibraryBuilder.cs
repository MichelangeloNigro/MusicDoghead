#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class RhythmChartLibraryBuilder
{
    private const string DefaultLibraryPath = "Assets/Resources/RhythmChartLibrary.asset";
    private static readonly string[] DifficultySuffixes = { "_easy", "_medium", "_hard" };

    [MenuItem("Tools/Rhythm Game/Rebuild Chart Library")]
    public static void RebuildDefaultLibrary()
    {
        RhythmChartLibrary library = AssetDatabase.LoadAssetAtPath<RhythmChartLibrary>(DefaultLibraryPath);
        if (library == null)
        {
            Directory.CreateDirectory("Assets/Resources");
            library = ScriptableObject.CreateInstance<RhythmChartLibrary>();
            AssetDatabase.CreateAsset(library, DefaultLibraryPath);
        }

        Dictionary<string, int> savedRatings = (library.entries ?? new List<RhythmChartLibraryEntry>())
            .Where(entry => entry?.chart != null)
            .GroupBy(entry => AssetDatabase.GetAssetPath(entry.chart), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => Mathf.Clamp(group.First().difficultyRating, 1, 10), StringComparer.OrdinalIgnoreCase);

        library.entries = FindChartEntries();
        foreach (RhythmChartLibraryEntry entry in library.entries)
        {
            string chartPath = AssetDatabase.GetAssetPath(entry.chart);
            if (savedRatings.TryGetValue(chartPath, out int rating))
                entry.difficultyRating = rating;
        }
        library.playlists ??= new List<RhythmPlaylist>();
        EditorUtility.SetDirty(library);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"Rebuilt RhythmChartLibrary with {library.entries.Count} chart entries: {DefaultLibraryPath}");
    }

    private static List<RhythmChartLibraryEntry> FindChartEntries()
    {
        List<RhythmChartLibraryEntry> entries = new();
        if (!Directory.Exists("Assets/Charts"))
            return entries;
        string[] chartFolders = { "Assets/Charts" };

        foreach (string guid in AssetDatabase.FindAssets("t:TextAsset", chartFolders))
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            if (!assetPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;

            TextAsset textAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
            if (textAsset == null)
                continue;

            RhythmChart chart;
            try
            {
                chart = JsonUtility.FromJson<RhythmChart>(textAsset.text);
            }
            catch (Exception)
            {
                continue;
            }

            if (chart == null || chart.events == null)
                continue;

            string difficulty = string.IsNullOrWhiteSpace(chart.difficulty)
                ? GuessDifficultyFromName(textAsset.name)
                : chart.difficulty.Trim().ToLowerInvariant();

            string songName = GetSongName(chart, textAsset.name);
            AudioClip song = FindSongClip(chart.source, songName);

            entries.Add(new RhythmChartLibraryEntry
            {
                songName = songName,
                difficulty = difficulty,
                difficultyRating = DefaultDifficultyRating(difficulty),
                chart = textAsset,
                song = song
            });
        }

        return entries
            .OrderBy(entry => entry.songName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => DifficultyOrder(entry.difficulty))
            .ThenBy(entry => entry.difficulty, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string GetSongName(RhythmChart chart, string chartAssetName)
    {
        if (!string.IsNullOrWhiteSpace(chart.source))
            return Path.GetFileNameWithoutExtension(chart.source);

        return StripDifficultySuffix(chartAssetName);
    }

    private static string GuessDifficultyFromName(string assetName)
    {
        string lower = assetName.ToLowerInvariant();
        if (lower.EndsWith("_easy")) return "easy";
        if (lower.EndsWith("_medium")) return "medium";
        if (lower.EndsWith("_hard")) return "hard";
        return "unknown";
    }

    private static string StripDifficultySuffix(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        foreach (string suffix in DifficultySuffixes)
        {
            if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return value.Substring(0, value.Length - suffix.Length).Trim();
        }

        return value.Trim();
    }

    private static AudioClip FindSongClip(string chartSource, string songName)
    {
        AudioClip direct = LoadClipFromSourcePath(chartSource);
        if (direct != null)
            return direct;

        if (string.IsNullOrWhiteSpace(songName))
            return null;

        if (!Directory.Exists("Assets/Music"))
            return null;

        string[] guids = AssetDatabase.FindAssets($"{songName} t:AudioClip", new[] { "Assets/Music" });
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip != null && string.Equals(clip.name, songName, StringComparison.OrdinalIgnoreCase))
                return clip;
        }

        return null;
    }

    private static AudioClip LoadClipFromSourcePath(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return null;

        string normalizedSource = source.Replace('\\', '/');
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."))
            .Replace('\\', '/');

        if (Path.IsPathRooted(normalizedSource) && normalizedSource.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
        {
            string assetPath = normalizedSource.Substring(projectRoot.Length).TrimStart('/');
            if (assetPath.StartsWith("Assets/Music/", StringComparison.OrdinalIgnoreCase))
            {
                AudioClip directClip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                if (directClip != null)
                    return directClip;
            }
        }

        if (normalizedSource.StartsWith("Assets/Music/", StringComparison.OrdinalIgnoreCase))
        {
            AudioClip directClip = AssetDatabase.LoadAssetAtPath<AudioClip>(normalizedSource);
            if (directClip != null)
                return directClip;
        }

        return null;
    }

    private static int DifficultyOrder(string value)
    {
        return value?.ToLowerInvariant() switch
        {
            "easy" => 0,
            "medium" => 1,
            "hard" => 2,
            _ => 3
        };
    }

    private static int DefaultDifficultyRating(string value)
    {
        return value?.ToLowerInvariant() switch
        {
            "easy" => 3,
            "medium" => 6,
            "hard" => 9,
            _ => 1
        };
    }
}
#endif
