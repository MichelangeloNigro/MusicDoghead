#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RhythmChartLibrary))]
public class RhythmChartLibraryEditor : Editor
{
    private readonly Dictionary<int, bool> playlistFoldouts = new();

    public override void OnInspectorGUI()
    {
        RhythmChartLibrary library = (RhythmChartLibrary)target;
        serializedObject.Update();
        EditorGUI.BeginChangeCheck();

        EditorGUILayout.PropertyField(serializedObject.FindProperty("entries"), true);
        EditorGUILayout.Space(10f);
        EditorGUILayout.LabelField("Playlists", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Create playlists here, then tick the tracks that belong to each one. Difficulty is chosen by the player at runtime.", MessageType.Info);

        library.playlists ??= new List<RhythmPlaylist>();
        List<string> songs = (library.entries ?? new List<RhythmChartLibraryEntry>())
            .Where(entry => entry != null && !string.IsNullOrWhiteSpace(entry.songName))
            .Select(entry => entry.songName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (int i = 0; i < library.playlists.Count; i++)
        {
            RhythmPlaylist playlist = library.playlists[i] ??= new RhythmPlaylist();
            playlist.songNames ??= new List<string>();
            playlistFoldouts.TryGetValue(i, out bool open);
            open = EditorGUILayout.BeginFoldoutHeaderGroup(open, string.IsNullOrWhiteSpace(playlist.name) ? $"Playlist {i + 1}" : playlist.name);
            playlistFoldouts[i] = open;
            if (open)
            {
                playlist.name = EditorGUILayout.TextField("Name", playlist.name);
                foreach (string song in songs)
                {
                    bool tagged = playlist.songNames.Any(value => string.Equals(value, song, StringComparison.OrdinalIgnoreCase));
                    bool newTagged = EditorGUILayout.ToggleLeft(song, tagged);
                    if (newTagged == tagged) continue;
                    Undo.RecordObject(library, "Tag Playlist Track");
                    if (newTagged) playlist.songNames.Add(song);
                    else playlist.songNames.RemoveAll(value => string.Equals(value, song, StringComparison.OrdinalIgnoreCase));
                    EditorUtility.SetDirty(library);
                }
                if (GUILayout.Button("Remove Playlist"))
                {
                    Undo.RecordObject(library, "Remove Playlist");
                    library.playlists.RemoveAt(i--);
                    EditorUtility.SetDirty(library);
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        if (GUILayout.Button("Add Playlist"))
        {
            Undo.RecordObject(library, "Add Playlist");
            library.playlists.Add(new RhythmPlaylist());
            EditorUtility.SetDirty(library);
        }

        serializedObject.ApplyModifiedProperties();
        if (EditorGUI.EndChangeCheck())
            EditorUtility.SetDirty(library);
    }
}
#endif
