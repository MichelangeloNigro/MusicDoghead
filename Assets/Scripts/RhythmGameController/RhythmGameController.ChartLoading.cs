using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public partial class RhythmGameController
{
    private void LoadChart()
    {
        if (chartJson == null)
        {
            Debug.LogError("No chart JSON assigned.");
            return;
        }

        chart = JsonUtility.FromJson<RhythmChart>(chartJson.text);

        if (chart == null || chart.events == null)
        {
            Debug.LogError("Failed to load rhythm chart.");
            return;
        }

        chart.events.Sort((a, b) => a.time.CompareTo(b.time));
        chart.eventsPerTime = new List<RhythmEvent>(chart.events);
        chart.eventsPerTime.Sort((a, b) =>
            (a.time - GetTravelTimeForEvent(a))
                .CompareTo(b.time - GetTravelTimeForEvent(b)));
        if (autoAssignAudioClipFromChart)
            TryAssignAudioClipFromChart();

        Debug.Log($"Loaded chart with {chart.events.Count} events.");
    }

    private void TryAssignAudioClipFromChart()
    {
        if (audioSource == null || chart == null || string.IsNullOrWhiteSpace(chart.source))
            return;

        if (audioSource.clip != null && AudioClipMatchesChartSource(audioSource.clip, chart.source))
            return;

#if UNITY_EDITOR
        AudioClip clip = FindAudioClipForChartSource(chart.source);
        if (clip == null)
        {
            Debug.LogWarning($"Could not find AudioClip for chart source: {chart.source}", this);
            return;
        }

        audioSource.clip = clip;
        UnityEditor.EditorUtility.SetDirty(audioSource);
        Debug.Log($"Assigned song from chart JSON: {clip.name}", this);
#else
        Debug.LogWarning("Auto assigning songs from chart JSON uses the Unity editor AssetDatabase. Assign the AudioSource clip manually for builds.", this);
#endif
    }

    private static bool AudioClipMatchesChartSource(AudioClip clip, string source)
    {
        if (clip == null || string.IsNullOrWhiteSpace(source))
            return false;

        string sourceName = System.IO.Path.GetFileNameWithoutExtension(source);
        return string.Equals(clip.name, sourceName, StringComparison.OrdinalIgnoreCase);
    }

#if UNITY_EDITOR
    private static AudioClip FindAudioClipForChartSource(string source)
    {
        string normalizedSource = source.Replace('\\', '/');
        string projectRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, ".."))
            .Replace('\\', '/');

        if (System.IO.Path.IsPathRooted(normalizedSource) && normalizedSource.StartsWith(projectRoot))
        {
            string assetPath = normalizedSource.Substring(projectRoot.Length).TrimStart('/');
            AudioClip directClip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (directClip != null)
                return directClip;
        }

        if (normalizedSource.StartsWith("Assets/"))
        {
            AudioClip directClip = AssetDatabase.LoadAssetAtPath<AudioClip>(normalizedSource);
            if (directClip != null)
                return directClip;
        }

        string sourceName = System.IO.Path.GetFileNameWithoutExtension(source);
        string[] guids = AssetDatabase.FindAssets($"{sourceName} t:AudioClip");
        foreach (string guid in guids)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip != null && string.Equals(clip.name, sourceName, StringComparison.OrdinalIgnoreCase))
                return clip;
        }

        return null;
    }
#endif
}
