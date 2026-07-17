using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;
using UnityEngine.Video;

public partial class RhythmArcadeFlow
{
    private void HandleSongSelection(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        int itemCount = playlistTab ? playlists.Count : songNames.Count;
        if (back) { NavigateWithBack(SelectionElement("wheel-back"), ScreenState.MainMenu, ShowMainMenu); return; }
        if (itemCount == 0) { if (confirm || left || right) Invalid(SelectionElement("wheel-active")); return; }

        if (up || down)
        {
            string previousDifficulty = GetSelectedDifficultyName();
            if (playlistTab) selectedPlaylist = Mod(selectedPlaylist + (down ? 1 : -1), itemCount); else selectedSong = Mod(selectedSong + (down ? 1 : -1), itemCount);
            RefreshDifficultyEntriesForCurrentSelection(previousDifficulty);
            DrawSongSelection();
            Cycle(SelectionElement("wheel-active"));
        }

        if (left || right)
        {
            if (CycleSelectedDifficulty(right ? 1 : -1)) { DrawSongSelection(); Cycle(SelectionElement("difficulty-cycler")); }
            else Invalid(SelectionElement("difficulty-cycler"));
            return;
        }

        if (!confirm) return;
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        if (difficultyEntries == null || difficultyEntries.Count == 0) { Invalid(SelectionElement("wheel-active")); return; }
        string selectedDifficultyName = difficultyEntries[selectedDifficulty].difficulty;
        RhythmChartLibraryEntry selectedEntry = difficultyEntries[selectedDifficulty];
        NavigateWithSubmit(SelectionElement("wheel-active"), ScreenState.Hidden, () =>
        {
            if (playlistTab) StartSelectedPlaylist(selectedDifficultyName);
            else StartSelectedChart(selectedEntry);
        });
    }

    private void DrawSongSelection()
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        string prefix = SelectionPrefix;
        SetText(prefix + "-title", playlistTab ? "PLAYLISTS" : "SINGLE TRACKS");
        SetText(prefix + "-mode-label", playlistTab ? "PLAY PLAYLIST" : "PLAY SINGLE");
        SetText(prefix + "-difficulty-help", "LEFT / RIGHT: DIFFICULTY");
        SetDifficultyCyclerLabels(prefix);

        if (!playlistTab)
        {
            DrawWheel(prefix + "-wheel", songNames, selectedSong, "BACK");
            string songName = songNames.Count == 0 ? string.Empty : songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)];
            SetText(prefix + "-song", string.IsNullOrWhiteSpace(songName) ? "NO CHARTS FOUND" : songName);
            SetText(prefix + "-difficulty", GetSelectedDifficultyLabel());
            SetDifficultyRating(prefix, GetCurrentDifficultyRating());
            DrawLevelRatings(prefix, songName, GetSelectedDifficultyName());
            SetText(prefix + "-detail-title", "LEADERBOARD");
            DrawCompactLeaderboard(prefix + "-list", songName, prefix + "-score-row");
        }
        else
        {
            RhythmPlaylist playlist = playlists.Count == 0 ? null : playlists[Mathf.Clamp(selectedPlaylist, 0, playlists.Count - 1)];
            DrawWheel(prefix + "-wheel", playlists.Select(x => x.name).ToList(), selectedPlaylist, "BACK");
            SetText(prefix + "-song", playlist == null ? "NO PLAYLISTS" : playlist.name);
            SetText(prefix + "-difficulty", GetSelectedDifficultyLabel());
            SetDifficultyRating(prefix, GetCurrentDifficultyRating());
            DrawPlaylistLevelRatings(prefix, playlist, GetSelectedDifficultyName());
            SetText(prefix + "-detail-title", playlist == null ? "PLAYLIST" : playlist.name);
            DrawActivePlaylistDetails(playlist);
        }
        SetText(prefix + "-prompt", "UP / DOWN: SELECT    LEFT / RIGHT: DIFFICULTY    " + GetKeyDisplayName(GetConfirmKey()) + ": PLAY    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
    }

    private void SetDifficultyCyclerLabels(string prefix)
    {
        if (difficultyEntries == null || difficultyEntries.Count <= 1) { SetText(prefix + "-difficulty-previous", string.Empty); SetText(prefix + "-difficulty-next", string.Empty); return; }
        int i = Mod(selectedDifficulty, difficultyEntries.Count);
        SetText(prefix + "-difficulty-previous", "< " + difficultyEntries[Mod(i - 1, difficultyEntries.Count)].difficulty.ToUpperInvariant());
        SetText(prefix + "-difficulty-next", difficultyEntries[Mod(i + 1, difficultyEntries.Count)].difficulty.ToUpperInvariant() + " >");
    }

    private void DrawActivePlaylistDetails(RhythmPlaylist playlist)
    {
        VisualElement songs = root != null ? root.Q<VisualElement>("playlist-songs") : null;
        VisualElement leaderboard = root != null ? root.Q<VisualElement>("playlist-leaderboard") : null;
        List<string> songRows = new List<string>();
        if (playlist == null) songRows.Add("TAG PLAYLISTS IN THE CHART LIBRARY");
        else
        {
            string difficulty = GetSelectedDifficultyName();
            foreach (string song in playlist.songNames)
            {
                RhythmChartLibraryEntry entry = GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
                songRows.Add(string.Format("{0}    {1} {2}", song, difficulty.ToUpperInvariant(), entry == null ? "-/10" : Mathf.Clamp(entry.difficultyRating, 1, 10) + "/10"));
            }
        }
        SetStaticRows(songs, "playlist-song-row", songRows);
        if (playlist == null) SetStaticRows(leaderboard, "playlist-score-row", new List<string> { "NO PLAYLIST SELECTED" });
        else PopulateCompactLeaderboard(leaderboard, "PLAYLIST:" + playlist.name, "playlist-score-row");
    }

    private void DrawCompactLeaderboard(string containerName, string leaderboardName, string rowPrefix)
    {
        VisualElement container = root != null ? root.Q<VisualElement>(containerName) : null;
        if (container != null) PopulateCompactLeaderboard(container, leaderboardName, rowPrefix);
    }

    private static void PopulateCompactLeaderboard(VisualElement container, string leaderboardName, string rowPrefix)
    {
        if (container == null) return;
        List<string> rows = new List<string>();
        if (string.IsNullOrWhiteSpace(leaderboardName)) rows.Add("NO SONG SELECTED");
        else
        {
            List<ScoreEntry> scores = LoadScores(leaderboardName);
            if (scores.Count == 0) rows.Add("NO SCORES YET");
            else for (int i = 0; i < Mathf.Min(5, scores.Count); i++) rows.Add(string.Format("{0}.  {1}    {2:N0}", i + 1, scores[i].name, scores[i].score));
        }
        SetStaticRows(container, rowPrefix, rows);
    }

    private void DrawLevelRatings(string prefix, string songName, string active) { List<RhythmChartLibraryEntry> entries = string.IsNullOrWhiteSpace(songName) ? new List<RhythmChartLibraryEntry>() : GetEntriesForSong(songName); DrawLevelRating(prefix, "easy", entries, active); DrawLevelRating(prefix, "medium", entries, active); DrawLevelRating(prefix, "hard", entries, active); }
    private void DrawLevelRating(string prefix, string difficulty, IReadOnlyList<RhythmChartLibraryEntry> entries, string active)
    {
        RhythmChartLibraryEntry entry = entries.Where(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.difficultyRating).FirstOrDefault();
        VisualElement row = root != null ? root.Q<VisualElement>(prefix + "-level-" + difficulty) : null;
        if (row != null) { row.EnableInClassList("available", entry != null); row.EnableInClassList("active-difficulty", entry != null && string.Equals(active, difficulty, StringComparison.OrdinalIgnoreCase)); }
        SetText(prefix + "-level-" + difficulty + "-score", entry == null ? ": -/10" : ": " + Mathf.Clamp(entry.difficultyRating, 1, 10) + "/10");
    }

    private void DrawPlaylistLevelRatings(string prefix, RhythmPlaylist playlist, string active) { List<RhythmChartLibraryEntry> entries = playlist == null ? new List<RhythmChartLibraryEntry>() : GetDifficultyEntriesForPlaylist(playlist); DrawPlaylistLevelRating(prefix, "easy", playlist, entries, active); DrawPlaylistLevelRating(prefix, "medium", playlist, entries, active); DrawPlaylistLevelRating(prefix, "hard", playlist, entries, active); }
    private void DrawPlaylistLevelRating(string prefix, string difficulty, RhythmPlaylist playlist, IReadOnlyList<RhythmChartLibraryEntry> entries, string active)
    {
        bool available = entries != null && entries.Any(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
        VisualElement row = root != null ? root.Q<VisualElement>(prefix + "-level-" + difficulty) : null;
        if (row != null) { row.EnableInClassList("available", available); row.EnableInClassList("active-difficulty", available && string.Equals(active, difficulty, StringComparison.OrdinalIgnoreCase)); }
        SetText(prefix + "-level-" + difficulty + "-score", available ? ": " + GetPlaylistDifficultyRating(playlist, difficulty) + "/10" : ": -/10");
    }

    private void RefreshDifficultyEntriesForCurrentSelection(string preferred = null)
    {
        difficultyEntries = playlistTab ? (GetPlaylists().Count == 0 ? new List<RhythmChartLibraryEntry>() : GetDifficultyEntriesForPlaylist(GetPlaylists()[Mathf.Clamp(selectedPlaylist, 0, GetPlaylists().Count - 1)])) : (songNames.Count == 0 ? new List<RhythmChartLibraryEntry>() : GetEntriesForSong(songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)]));
        if (difficultyEntries.Count == 0) { selectedDifficulty = 0; return; }
        int preferredIndex = string.IsNullOrWhiteSpace(preferred) ? -1 : difficultyEntries.FindIndex(x => string.Equals(x.difficulty, preferred, StringComparison.OrdinalIgnoreCase));
        selectedDifficulty = preferredIndex >= 0 ? preferredIndex : Mathf.Clamp(selectedDifficulty, 0, difficultyEntries.Count - 1);
    }

    private bool CycleSelectedDifficulty(int direction) { RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName()); if (difficultyEntries.Count == 0) return false; selectedDifficulty = Mod(selectedDifficulty + direction, difficultyEntries.Count); return true; }
    private string GetSelectedDifficultyName() { return difficultyEntries == null || difficultyEntries.Count == 0 ? string.Empty : difficultyEntries[Mathf.Clamp(selectedDifficulty, 0, difficultyEntries.Count - 1)].difficulty ?? string.Empty; }
    private string GetSelectedDifficultyLabel() { string difficulty = GetSelectedDifficultyName(); return string.IsNullOrWhiteSpace(difficulty) ? (playlistTab ? "NO SHARED DIFFICULTY" : "NO DIFFICULTY") : difficulty.ToUpperInvariant(); }

    private int GetCurrentDifficultyRating()
    {
        if (difficultyEntries == null || difficultyEntries.Count == 0) return 0;
        string difficulty = GetSelectedDifficultyName();
        if (playlistTab) { List<RhythmPlaylist> lists = GetPlaylists(); return lists.Count == 0 ? 0 : GetPlaylistDifficultyRating(lists[Mathf.Clamp(selectedPlaylist, 0, lists.Count - 1)], difficulty); }
        return Mathf.Clamp(difficultyEntries[Mathf.Clamp(selectedDifficulty, 0, difficultyEntries.Count - 1)].difficultyRating, 1, 10);
    }

    private void SetDifficultyRating(string prefix, int rating) { for (int i = 1; i <= 10; i++) { VisualElement pip = root != null ? root.Q<VisualElement>(prefix + "-difficulty-pip-" + i) : null; if (pip != null) pip.EnableInClassList("active", i <= Mathf.Clamp(rating, 0, 10)); } }
    private int GetSongDifficultyRating(string songName) { List<RhythmChartLibraryEntry> entries = GetEntriesForSong(songName); return entries.Count == 0 ? 0 : Mathf.CeilToInt((float)entries.Average(x => Mathf.Clamp(x.difficultyRating, 1, 10))); }
    private int GetPlaylistDifficultyRating(RhythmPlaylist playlist) { return playlist == null || playlist.songNames == null || playlist.songNames.Count == 0 ? 0 : Mathf.CeilToInt((float)playlist.songNames.Average(GetSongDifficultyRating)); }
    private int GetPlaylistDifficultyRating(RhythmPlaylist playlist, string difficulty)
    {
        if (playlist == null || playlist.songNames == null || playlist.songNames.Count == 0 || string.IsNullOrWhiteSpace(difficulty)) return 0;
        List<int> ratings = playlist.songNames.Select(song => GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase))).Where(x => x != null).Select(x => Mathf.Clamp(x.difficultyRating, 1, 10)).ToList();
        return ratings.Count == 0 ? 0 : Mathf.CeilToInt((float)ratings.Average());
    }

    private List<RhythmPlaylist> GetPlaylists() { return chartLibrary == null || chartLibrary.playlists == null ? new List<RhythmPlaylist>() : chartLibrary.playlists.Where(x => x != null && !string.IsNullOrWhiteSpace(x.name) && x.songNames != null && x.songNames.Count > 0).ToList(); }
    private List<RhythmChartLibraryEntry> GetDifficultyEntriesForPlaylist(RhythmPlaylist playlist)
    {
        if (playlist == null || playlist.songNames == null || playlist.songNames.Count == 0) return new List<RhythmChartLibraryEntry>();
        return playlist.songNames.SelectMany(GetEntriesForSong).GroupBy(x => x.difficulty, StringComparer.OrdinalIgnoreCase).Where(g => playlist.songNames.All(song => GetEntriesForSong(song).Any(x => string.Equals(x.difficulty, g.Key, StringComparison.OrdinalIgnoreCase)))).Select(g => g.First()).OrderBy(x => DifficultyOrder(x.difficulty)).ToList();
    }

    private void StartSelectedPlaylist(string difficulty)
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        if (selectedPlaylist < 0 || selectedPlaylist >= playlists.Count) return;
        playlistQueue.Clear();
        foreach (string song in playlists[selectedPlaylist].songNames)
        {
            RhythmChartLibraryEntry entry = GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
            if (entry != null) playlistQueue.Add(entry);
        }
        if (playlistQueue.Count == 0) { Invalid(SelectionElement("wheel-active")); return; }
        activePlaylistName = playlists[selectedPlaylist].name;
        awaitingPlaylistResult = false;
        playlistTrackScores.Clear();
        playlistTrackIndex = 0;
        if (evolutionSystem != null) evolutionSystem.PlaylistSessionActive = true;
        StartChartEntry(playlistQueue[0], true);
    }

    private void HandlePlaylistTrackEnded()
    {
        if (playlistTrackIndex < 0 || playlistQueue.Count == 0) return;
        if (playlistTrackIndex >= playlistQueue.Count - 1)
        {
            awaitingPlaylistResult = true;
            playlistTrackIndex = -1;
            playlistQueue.Clear();
            if (evolutionSystem != null) evolutionSystem.CompletePlaylistSession();
            return;
        }
        playlistTrackScores.Add(new PlaylistTrackScore { songName = GetEntrySongName(playlistQueue[playlistTrackIndex]), score = scoreSystem != null ? scoreSystem.hiddenScore : 0 });
        playlistTrackIndex++;
        if (playlistTransition != null) StopCoroutine(playlistTransition);
        playlistTransition = StartCoroutine(PlayPlaylistTransition(playlistQueue[playlistTrackIndex]));
    }

    private IEnumerator PlayPlaylistTransition(RhythmChartLibraryEntry nextEntry)
    {
        ShowOnly(ScreenState.TrackStarting);
        SetText("playlist-title", "PLAYLIST");
        SetText("playlist-song", GetEntrySongName(nextEntry) + " IS NOW STARTING");
        SetText("playlist-difficulty", nextEntry.difficulty.ToUpperInvariant());
        SetText("playlist-prompt", string.Empty);
        VisualElement playlistSongs = root != null ? root.Q<VisualElement>("playlist-songs") : null;
        SetStaticRows(playlistSongs, "playlist-song-row", new List<string>());
        RhythmCameraDirector cameraDirector = FindAnyObjectByType<RhythmCameraDirector>();
        float duration = 1f;
        if (cameraDirector != null) { cameraDirector.ResetForNewSong(); cameraDirector.DebugPlayOrbit(); duration = cameraDirector.PlaylistTransitionDuration; }
        yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, duration));
        playlistTransition = null;
        StartChartEntry(nextEntry, false);
    }

    private void CancelPlaylistSession()
    {
        if (playlistTransition != null) { StopCoroutine(playlistTransition); playlistTransition = null; }
        playlistQueue.Clear(); playlistTrackIndex = -1; awaitingPlaylistResult = false; activePlaylistName = string.Empty; playlistTrackScores.Clear();
        if (evolutionSystem != null) evolutionSystem.PlaylistSessionActive = false;
    }

    private void StartSelectedChart(RhythmChartLibraryEntry entry) { CancelPlaylistSession(); StartChartEntry(entry, true); }
    private void StartChartEntry(RhythmChartLibraryEntry entry, bool resetEvolution)
    {
        if (entry == null || entry.chart == null || gameController == null) { Invalid(SelectionElement("wheel-active")); return; }
        SetGameplayUiHidden(false);
        ShowOnly(ScreenState.Hidden);
        if (resetEvolution) { TryResetEvolution(); FindAnyObjectByType<RhythmCameraDirector>()?.ResetForNewSong(); }
        if (!resetEvolution) { gameController.PlayChartContinuingScore(entry.chart, entry.song); return; }
        if (!TryPlayChartThroughController(entry.chart, entry.song)) StartChartFallback(entry.chart, entry.song);
    }

    private bool TryPlayChartThroughController(TextAsset chart, AudioClip song)
    {
        //gameController.PlayChart(chart,song);
        MethodInfo method = gameController.GetType().GetMethod("PlayChart", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(TextAsset), typeof(AudioClip) }, null);
        if (method == null) return false;
        method.Invoke(gameController, new object[] { chart, song });
        return true;
    }

    private void StartChartFallback(TextAsset chart, AudioClip song)
    {
        gameController.enabled = true;
        gameController.chartJson = chart;
        if (gameController.audioSource != null && song != null) gameController.audioSource.clip = song;
        gameController.EditorStop();
        gameController.EditorPlay();
    }

    private void StopGameplayForGameOver()
    {
        if (gameController == null) return;
        MethodInfo method = gameController.GetType().GetMethod("StopForGameOver", BindingFlags.Instance | BindingFlags.Public);
        if (method != null) method.Invoke(gameController, null); else if (gameController.audioSource != null) gameController.audioSource.Stop();
    }
}
