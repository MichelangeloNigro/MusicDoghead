using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class RhythmChartLibraryEntry
{
    public string songName;
    public string difficulty;
    public TextAsset chart;
    public AudioClip song;
}

[Serializable]
public class RhythmPlaylist
{
    public string name = "NEW PLAYLIST";
    public List<string> songNames = new();
}

[CreateAssetMenu(menuName = "Rhythm Game/Chart Library")]
public class RhythmChartLibrary : ScriptableObject
{
    public List<RhythmChartLibraryEntry> entries = new();
    public List<RhythmPlaylist> playlists = new();
}
