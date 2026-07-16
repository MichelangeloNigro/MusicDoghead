#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private void SetChartJson(TextAsset newJson)
    {
        if (newJson != null && !IsAssetInFolder(newJson, "Assets/Charts"))
        {
            Debug.LogWarning("Track Visualizer charts should live in Assets/Charts.");
            return;
        }

        chartJson = newJson;
        LoadChart();
    }

    private void SetAudioClip(AudioClip newClip)
    {
        if (newClip != null && !IsAssetInFolder(newClip, "Assets/Music"))
        {
            Debug.LogWarning("Track Visualizer audio clips should live in Assets/Music.");
            return;
        }

        audioClip = newClip;
    }

    private void LoadChart()
    {
        chart = null;
        selectedEventIndex = -1;
        selectedSectionIndex = -1;
        hoveredEventIndex = -1;
        currentTime = 0f;
        StopEditorPreview();

        if (chartJson == null)
            return;

        try
        {
            chart = JsonUtility.FromJson<RhythmChart>(chartJson.text);
            if (chart == null || chart.events == null)
            {
                Debug.LogError("Failed to parse chart JSON.");
                chart = null;
                return;
            }

            if (chart.sections == null)
                chart.sections = new System.Collections.Generic.List<RhythmSection>();

            SortEvents();
            SortSections();
            TryFindChartAudioClip();
            Debug.Log(string.Format("Loaded chart: {0} events, {1} sections.", chart.events.Count, chart.sections.Count));
        }
        catch (Exception ex)
        {
            Debug.LogError("Could not load chart JSON: " + ex.Message);
            chart = null;
        }
    }

    private void SaveChart()
    {
        if (chartJson == null || chart == null)
        {
            Debug.LogError("No chart loaded.");
            return;
        }

        SortEvents();
        SortSections();

        string assetPath = AssetDatabase.GetAssetPath(chartJson);
        if (string.IsNullOrEmpty(assetPath))
        {
            Debug.LogError("Could not get chart asset path.");
            return;
        }

        string fullPath = Path.GetFullPath(assetPath);
        File.WriteAllText(fullPath, JsonUtility.ToJson(chart, true));
        AssetDatabase.Refresh();
        EditorUtility.SetDirty(chartJson);
        Debug.Log("Saved chart: " + fullPath);
    }

    private void TryFindChartAudioClip()
    {
        if (chart == null || string.IsNullOrWhiteSpace(chart.source))
            return;

        string sourceName = Path.GetFileNameWithoutExtension(chart.source);
        string[] guids = AssetDatabase.FindAssets(sourceName + " t:AudioClip", new[] { "Assets/Music" });
        foreach (string guid in guids)
        {
            AudioClip candidate = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
            if (candidate != null && string.Equals(candidate.name, sourceName, StringComparison.OrdinalIgnoreCase))
            {
                audioClip = candidate;
                return;
            }
        }
    }

    private static bool IsAssetInFolder(UnityEngine.Object asset, string folder)
    {
        if (asset == null)
            return true;

        string path = AssetDatabase.GetAssetPath(asset).Replace('\\', '/');
        string normalizedFolder = folder.TrimEnd('/');
        return path.StartsWith(normalizedFolder + "/", StringComparison.OrdinalIgnoreCase);
    }
}
#endif
