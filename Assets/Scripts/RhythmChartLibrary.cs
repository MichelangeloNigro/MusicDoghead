using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class RhythmTrackMetadata
{
    public string id = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
    public string sourceType = "builtin";
    public string sourceUrl = string.Empty;
    public string sourcePlatform = string.Empty;
    public string audioFile = string.Empty;
    public string[] availableDifficulties = Array.Empty<string>();
    public float duration = -1f;
    public string dateAdded = string.Empty;
    public string uploaderDeviceId = string.Empty;
    public string uploaderUsername = string.Empty;
    public string originalSource = string.Empty;
    public string originalTrackId = string.Empty;
    public string[] tags = Array.Empty<string>();
    [Tooltip("Enable this only to override CompanionServerManager.defaultAllowCompanionDownloads for this track.")]
    public bool overrideCompanionDownload;
    public bool allowCompanionDownload = true;
    [Tooltip("Optional preview start in seconds. Values below zero use normalized preview metadata or the global default.")]
    public float previewStartSeconds = -1f;
    [Tooltip("Optional preview start as a 0-1 fraction. Values below zero use the global default.")]
    public float previewStartNormalized = -1f;
    [Tooltip("Optional preview duration in seconds. Values at or below zero use the global default.")]
    public float previewDurationSeconds = -1f;
}

[Serializable]
public class RhythmChartLibraryEntry
{
    public string songName;
    public string difficulty;
    [Range(1, 10)] public int difficultyRating = 1;
    public TextAsset chart;
    public AudioClip song;
    [Tooltip("Optional shared metadata. Existing entries continue to use songName/audio/chart fallbacks when this is empty.")]
    public RhythmTrackMetadata metadata;
}

[Serializable]
public class RhythmPlaylist
{
    public string name = "NEW PLAYLIST";
    public List<string> songNames = new();
    [Tooltip("Optional built-in track metadata id or song name to preview without changing the selected playlist.")]
    public string previewTrackId = string.Empty;
}

[CreateAssetMenu(menuName = "Rhythm Game/Chart Library")]
public class RhythmChartLibrary : ScriptableObject
{
    public List<RhythmChartLibraryEntry> entries = new();
    public List<RhythmPlaylist> playlists = new();
}
