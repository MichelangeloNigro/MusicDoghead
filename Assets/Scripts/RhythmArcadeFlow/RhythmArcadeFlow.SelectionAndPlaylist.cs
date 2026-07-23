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
        int itemCount = playlistTab ? playlists.Count : userTracksTab ? userTracks.Count : songNames.Count;
        if (back) { NavigateWithBack(SelectionElement("wheel-back"), ScreenState.MainMenu, ShowMainMenu); return; }
        if (itemCount == 0) { if (confirm || left || right) Invalid(SelectionElement("wheel-active")); return; }

        if (up || down)
        {
            string previousDifficulty = GetSelectedDifficultyName();
            if (playlistTab) selectedPlaylist = Mod(selectedPlaylist + (down ? 1 : -1), itemCount);
            else if (userTracksTab) selectedUserTrack = Mod(selectedUserTrack + (down ? 1 : -1), itemCount);
            else selectedSong = Mod(selectedSong + (down ? 1 : -1), itemCount);
            RefreshDifficultyEntriesForCurrentSelection(previousDifficulty);
            DrawSongSelection();
            RequestSelectedSongPreview();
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
            else if (userTracksTab) StartSelectedUserTrack(selectedEntry);
            else StartSelectedChart(selectedEntry);
        });
    }

    private void DrawSongSelection()
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        string prefix = SelectionPrefix;
        SetText(prefix + "-title", playlistTab ? "PLAYLISTS" : userTracksTab ? "CUSTOM TRACKS" : "CURATED TRACKS");
        SetText(prefix + "-mode-label", playlistTab ? "PLAYLISTS" : userTracksTab ? "CUSTOM TRACKS" : "CURATED TRACKS");
        SetText(prefix + "-difficulty-help", "LEFT / RIGHT: DIFFICULTY");
        SetDifficultyCyclerLabels(prefix);

        if (userTracksTab)
        {
            UserTrackRecord track = userTracks.Count == 0 ? null : userTracks[Mathf.Clamp(selectedUserTrack, 0, userTracks.Count - 1)];
            DrawWheel(prefix + "-wheel", userTracks.Select(x => x.DisplayName).ToList(), selectedUserTrack, "BACK");
            if (track == null) SetText(prefix + "-wheel-active", "NO UPLOADED TRACKS");
            bool noPlayableDifficulty = track != null && difficultyEntries.Count == 0;
            SetSelectionEmptyState(prefix, track == null || noPlayableDifficulty);
            SetText(prefix + "-song", track == null
                ? "NO UPLOADED TRACKS YET.\nSCAN THE QR CODE, OPEN THE COMPANION APP,\nAND UPLOAD AN MP3 FROM YOUR PHONE."
                : noPlayableDifficulty
                    ? "NO PLAYABLE TRACKS FOR THIS DIFFICULTY.\nTRY ANOTHER DIFFICULTY OR UPLOAD/GENERATE CHARTS FOR THIS ONE."
                    : track.DisplayName);
            SetText(prefix + "-difficulty", GetSelectedDifficultyLabel());
            SetDifficultyRating(prefix, GetCurrentDifficultyRating());
            DrawUserTrackLevelRatings(prefix, track, GetSelectedDifficultyName());
            SetText(prefix + "-detail-title", track == null ? "USER TRACKS" : "UPLOADED BY " + UserTrackUploader(track).ToUpperInvariant());
            DrawCompactLeaderboard(prefix + "-list", track == null ? null : CompanionUserTrackId(track), GetSelectedDifficultyName(), prefix + "-score-row", track?.LeaderboardName);
        }
        else if (!playlistTab)
        {
            DrawWheel(prefix + "-wheel", songNames, selectedSong, "BACK");
            string songName = songNames.Count == 0 ? string.Empty : songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)];
            if (string.IsNullOrWhiteSpace(songName)) SetText(prefix + "-wheel-active", "NO CURATED TRACKS");
            SetSelectionEmptyState(prefix, string.IsNullOrWhiteSpace(songName));
            SetText(prefix + "-song", string.IsNullOrWhiteSpace(songName)
                ? "NO PLAYABLE TRACKS FOR THIS DIFFICULTY.\nTRY ANOTHER DIFFICULTY OR ADD/GENERATE CHARTS FOR THIS ONE."
                : songName);
            SetText(prefix + "-difficulty", GetSelectedDifficultyLabel());
            SetDifficultyRating(prefix, GetCurrentDifficultyRating());
            DrawLevelRatings(prefix, songName, GetSelectedDifficultyName());
            SetText(prefix + "-detail-title", "LEADERBOARD");
            RhythmChartLibraryEntry selectedEntry = GetEntriesForSong(songName).FirstOrDefault();
            DrawCompactLeaderboard(prefix + "-list", CompanionBuiltInTrackId(songName, selectedEntry), GetSelectedDifficultyName(), prefix + "-score-row", songName);
        }
        else
        {
            RhythmPlaylist playlist = playlists.Count == 0 ? null : playlists[Mathf.Clamp(selectedPlaylist, 0, playlists.Count - 1)];
            DrawWheel(prefix + "-wheel", playlists.Select(x => x.name).ToList(), selectedPlaylist, "BACK");
            if (playlist == null) SetText(prefix + "-wheel-active", "NO PLAYLISTS");
            bool noSharedDifficulty = playlist != null && difficultyEntries.Count == 0;
            SetSelectionEmptyState(prefix, playlist == null || noSharedDifficulty);
            SetText(prefix + "-song", playlist == null
                ? "NO PLAYLISTS CONFIGURED YET.\nCREATE PLAYLISTS IN UNITY TO SHOW THEM HERE."
                : noSharedDifficulty
                    ? "NO PLAYABLE TRACKS FOR THIS DIFFICULTY.\nTRY ANOTHER DIFFICULTY OR ADD/GENERATE CHARTS FOR THIS ONE."
                    : playlist.name);
            SetText(prefix + "-difficulty", GetSelectedDifficultyLabel());
            SetDifficultyRating(prefix, GetCurrentDifficultyRating());
            DrawPlaylistLevelRatings(prefix, playlist, GetSelectedDifficultyName());
            SetText(prefix + "-detail-title", playlist == null ? "PLAYLIST" : playlist.name);
            DrawActivePlaylistDetails(playlist);
        }
        SetText(prefix + "-prompt", "UP / DOWN: SELECT    LEFT / RIGHT: DIFFICULTY    " + GetKeyDisplayName(GetConfirmKey()) + ": PLAY    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
    }

    private void SetSelectionEmptyState(string prefix, bool active)
    {
        Label song = root != null ? root.Q<Label>(prefix + "-song") : null;
        song?.EnableInClassList("selection-empty-state", active);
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
        List<bool> songAvailability = new List<bool>();
        bool hasOverflowRow = false;
        if (playlist == null)
        {
            SetText("playlist-summary", "NO PLAYLIST SELECTED");
            songRows.Add("CREATE PLAYLISTS IN UNITY TO SHOW THEM HERE.");
            songAvailability.Add(false);
        }
        else
        {
            string difficulty = GetSelectedDifficultyName();
            int totalTracks = playlist.songNames?.Count ?? 0;
            int playableTracks = CountPlaylistTracksAvailable(playlist, difficulty);
            SetText("playlist-summary", BuildPlaylistSummary(playlist, difficulty, playableTracks));

            const int visibleRowCount = 12;
            int listedTracks = totalTracks > visibleRowCount ? visibleRowCount - 1 : totalTracks;
            for (int i = 0; i < listedTracks; i++)
            {
                string song = playlist.songNames[i];
                RhythmChartLibraryEntry entry = GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
                bool available = entry != null;
                string title = string.IsNullOrWhiteSpace(song) ? "UNKNOWN TRACK" : song.Trim();
                songRows.Add(available
                    ? string.Format("{0}    {1} {2}", title, difficulty.ToUpperInvariant(), Mathf.Clamp(entry.difficultyRating, 1, 10) + "/10")
                    : string.Format("{0}    UNAVAILABLE ON {1}", title, DifficultyDisplayName(difficulty)));
                songAvailability.Add(available);
            }
            if (totalTracks > listedTracks)
            {
                songRows.Add("+ " + (totalTracks - listedTracks) + " more tracks");
                songAvailability.Add(true);
                hasOverflowRow = true;
            }
        }
        SetStaticRows(songs, "playlist-song-row", songRows);
        for (int i = 1; i <= 12; i++)
        {
            Label row = songs?.Q<Label>("playlist-song-row-" + i);
            if (row == null) continue;
            row.EnableInClassList("unavailable", i <= songAvailability.Count && !songAvailability[i - 1]);
            row.EnableInClassList("overflow-row", hasOverflowRow && i == songRows.Count);
        }
        if (playlist == null) SetStaticRows(leaderboard, "playlist-score-row", new List<string> { "NO PLAYLIST SELECTED" });
        else PopulateCompactLeaderboard(leaderboard, "playlist:" + playlist.name, GetSelectedDifficultyName(), "playlist-score-row", "PLAYLIST:" + playlist.name);
    }

    private string BuildPlaylistSummary(RhythmPlaylist playlist, string difficulty, int playableTracks)
    {
        int totalTracks = playlist?.songNames?.Count ?? 0;
        int unavailableTracks = Mathf.Max(0, totalTracks - playableTracks);
        string availability = playableTracks <= 0
            ? "No songs available on " + DifficultyDisplayName(difficulty)
            : unavailableTracks == 0
                ? "All available on " + DifficultyDisplayName(difficulty)
                : unavailableTracks + " unavailable on " + DifficultyDisplayName(difficulty);
        float duration = GetPlaylistTotalDuration(playlist);
        string durationText = duration > 0f ? " · " + FormatPlaylistDuration(duration) : string.Empty;
        return totalTracks + (totalTracks == 1 ? " track · " : " tracks · ") + availability + durationText;
    }

    private int CountPlaylistTracksAvailable(RhythmPlaylist playlist, string difficulty)
    {
        if (playlist?.songNames == null || string.IsNullOrWhiteSpace(difficulty)) return 0;
        return playlist.songNames.Count(song => !string.IsNullOrWhiteSpace(song) && GetEntriesForSong(song).Any(x =>
            x != null && string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase)));
    }

    private float GetPlaylistTotalDuration(RhythmPlaylist playlist)
    {
        if (playlist?.songNames == null || playlist.songNames.Count == 0) return -1f;
        float total = 0f;
        foreach (string song in playlist.songNames)
        {
            RhythmChartLibraryEntry entry = GetEntriesForSong(song).FirstOrDefault();
            RhythmTrackMetadata metadata = GetBuiltInMetadata(song, entry);
            float duration = metadata != null && metadata.duration > 0f
                ? metadata.duration
                : entry != null && entry.song != null ? entry.song.length : -1f;
            if (duration <= 0f) return -1f;
            total += duration;
        }
        return total;
    }

    private static string FormatPlaylistDuration(float seconds)
    {
        int rounded = Mathf.Max(0, Mathf.RoundToInt(seconds));
        int hours = rounded / 3600;
        int minutes = (rounded % 3600) / 60;
        int remainingSeconds = rounded % 60;
        return hours > 0
            ? string.Format("{0}:{1:00}:{2:00}", hours, minutes, remainingSeconds)
            : string.Format("{0}:{1:00}", minutes, remainingSeconds);
    }

    private static string DifficultyDisplayName(string difficulty)
    {
        return string.IsNullOrWhiteSpace(difficulty)
            ? "selected difficulty"
            : char.ToUpperInvariant(difficulty[0]) + difficulty.Substring(1).ToLowerInvariant();
    }

    private void DrawCompactLeaderboard(string containerName, string leaderboardName, string difficulty, string rowPrefix, string legacyLeaderboardName = null)
    {
        VisualElement container = root != null ? root.Q<VisualElement>(containerName) : null;
        if (container != null) PopulateCompactLeaderboard(container, leaderboardName, difficulty, rowPrefix, legacyLeaderboardName);
    }

    private static void PopulateCompactLeaderboard(VisualElement container, string leaderboardName, string difficulty, string rowPrefix, string legacyLeaderboardName = null)
    {
        if (container == null) return;
        List<string> rows = new List<string>();
        if (string.IsNullOrWhiteSpace(leaderboardName)) rows.Add("NO SONG SELECTED");
        else
        {
            List<ScoreEntry> scores = LoadScores(leaderboardName, difficulty, legacyLeaderboardName);
            if (scores.Count == 0) rows.Add("NO SCORES YET");
            else for (int i = 0; i < Mathf.Min(5, scores.Count); i++) rows.Add(string.Format("{0}.  {1}    {2:N0}", i + 1, scores[i].name, scores[i].score));
        }
        SetStaticRows(container, rowPrefix, rows);
    }

    private void DrawLevelRatings(string prefix, string songName, string active) { List<RhythmChartLibraryEntry> entries = string.IsNullOrWhiteSpace(songName) ? new List<RhythmChartLibraryEntry>() : GetEntriesForSong(songName); DrawLevelRating(prefix, "easy", entries, active); DrawLevelRating(prefix, "medium", entries, active); DrawLevelRating(prefix, "hard", entries, active); }
    private void DrawUserTrackLevelRatings(string prefix, UserTrackRecord track, string active)
    {
        IReadOnlyList<RhythmChartLibraryEntry> entries = track?.difficulties ?? (IReadOnlyList<RhythmChartLibraryEntry>)Array.Empty<RhythmChartLibraryEntry>();
        DrawLevelRating(prefix, "easy", entries, active);
        DrawLevelRating(prefix, "medium", entries, active);
        DrawLevelRating(prefix, "hard", entries, active);
    }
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
        difficultyEntries = playlistTab
            ? (GetPlaylists().Count == 0 ? new List<RhythmChartLibraryEntry>() : GetDifficultyEntriesForPlaylist(GetPlaylists()[Mathf.Clamp(selectedPlaylist, 0, GetPlaylists().Count - 1)]))
            : userTracksTab
                ? (userTracks.Count == 0 ? new List<RhythmChartLibraryEntry>() : userTracks[Mathf.Clamp(selectedUserTrack, 0, userTracks.Count - 1)].difficulties.OrderBy(x => DifficultyOrder(x.difficulty)).ToList())
                : (songNames.Count == 0 ? new List<RhythmChartLibraryEntry>() : GetEntriesForSong(songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)]));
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
        return playlist.songNames.SelectMany(GetEntriesForSong).Where(x => x != null && !string.IsNullOrWhiteSpace(x.difficulty)).GroupBy(x => x.difficulty, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(x => DifficultyOrder(x.difficulty)).ToList();
    }

    private void StartSelectedPlaylist(string difficulty)
    {
        StopSongPreviewImmediate();
        List<RhythmPlaylist> playlists = GetPlaylists();
        if (selectedPlaylist < 0 || selectedPlaylist >= playlists.Count) return;
        activeTrackIsUser = false;
        resultIsUserTrack = false;
        activeUserTrack = null;
        ReleaseRuntimeUserAudio();
        ReleaseRuntimeUserChart();
        CancelPendingChartStart();
        playlistQueue.Clear();
        foreach (string song in playlists[selectedPlaylist].songNames)
        {
            RhythmChartLibraryEntry entry = GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
            if (entry != null) playlistQueue.Add(entry);
        }
        if (playlistQueue.Count == 0) { Invalid(SelectionElement("wheel-active")); return; }
        activePlaylistName = playlists[selectedPlaylist].name;
        awaitingPlaylistResult = false;
        resultIsPlaylist = false;
        playlistStartingSongName = string.Empty;
        playlistTrackScores.Clear();
        resultPlaylistTotalSongs = playlistQueue.Count;
        resultPlaylistSongsCleared = 0;
        resultPlaylistStoppedSong = string.Empty;
        playlistTrackIndex = 0;
        if (evolutionSystem != null) evolutionSystem.PlaylistSessionActive = true;
        StartChartEntry(playlistQueue[0], true);
    }

    private void HandlePlaylistTrackEnded()
    {
        if (playlistTrackIndex < 0 || playlistQueue.Count == 0) return;
        CompleteRunHistory(RunEndReason.Cleared);
        RhythmChartLibraryEntry completedEntry = playlistQueue[playlistTrackIndex];
        playlistTrackScores.Add(new PlaylistTrackScore
        {
            songName = GetEntrySongName(completedEntry),
            trackId = CompanionBuiltInTrackId(GetEntrySongName(completedEntry), completedEntry),
            legacyLeaderboardName = GetEntrySongName(completedEntry),
            difficulty = completedEntry?.difficulty ?? "easy",
            score = scoreSystem != null ? scoreSystem.hiddenScore : 0,
            maxCombo = scoreSystem != null ? scoreSystem.highestStreak : 0,
            perfectCount = scoreSystem != null ? scoreSystem.runPerfectCount : 0,
            goodCount = scoreSystem != null ? scoreSystem.runGoodCount : 0,
            badCount = scoreSystem != null ? scoreSystem.runBadCount : 0,
            missCount = scoreSystem != null ? scoreSystem.runMissCount : 0
        });
        resultPlaylistSongsCleared = playlistTrackScores.Count;

        if (playlistTrackIndex >= playlistQueue.Count - 1)
        {
            awaitingPlaylistResult = true;
            playlistTrackIndex = -1;
            playlistQueue.Clear();
            if (playlistTransition != null) StopCoroutine(playlistTransition);
            playlistTransition = StartCoroutine(CompletePlaylistAfterSongEnded());
            return;
        }

        playlistTrackIndex++;
        if (playlistTransition != null) StopCoroutine(playlistTransition);
        playlistTransition = StartCoroutine(PlayPlaylistTransition(playlistQueue[playlistTrackIndex]));
    }

    private IEnumerator PlayPlaylistTransition(RhythmChartLibraryEntry nextEntry)
    {
        playlistStartingSongName = GetEntrySongName(nextEntry);
        float transitionStartedAt = Time.unscaledTime;
        ShowOnly(ScreenState.TrackStarting);
        DrawPlaylistTrackStartingOverlay();
        if (nextEntry == null || !gameController.PrepareChart(nextEntry.chart, nextEntry.song))
        {
            playlistTransition = null;
            yield break;
        }
        RhythmCameraDirector cameraDirector = FindAnyObjectByType<RhythmCameraDirector>();
        float duration = 1f;
        if (cameraDirector != null) { cameraDirector.ResetForNewSong(); duration = cameraDirector.BeginOpeningOrbitForGameplay(); }

        // PanelRenderer can finish swapping the UXML one frame after visualTreeAsset is set.
        // Retry until the real runtime label exists so the UXML placeholder is never relied on.
        while (!DrawPlaylistTrackStartingOverlay() && Time.unscaledTime - transitionStartedAt < Mathf.Max(0.1f, duration))
            yield return null;

        float remaining = Mathf.Max(0.1f, duration) - (Time.unscaledTime - transitionStartedAt);
        if (remaining > 0f) yield return new WaitForSecondsRealtime(remaining);
        playlistTransition = null;
        StartChartEntry(nextEntry, false);
    }

    private bool DrawPlaylistTrackStartingOverlay()
    {
        Label label = root != null ? root.Q<Label>("playlist-track-starting-text") : null;
        if (label == null) return false;
        label.text = "Now starting: " + playlistStartingSongName;
        return true;
    }

    private IEnumerator CompletePlaylistAfterSongEnded()
    {
        // Keep PlaylistSessionActive true until every SongEnded subscriber has run.
        // Otherwise RhythmEvolutionSystem can apply a second, normal-song clear after
        // the playlist clear and overwrite the result/leaderboard with the last song.
        yield return null;
        playlistTransition = null;
        if (!awaitingPlaylistResult) yield break;
        if (evolutionSystem != null) evolutionSystem.CompletePlaylistSession();
        else HandleClear(0);
    }

    private void CancelPlaylistSession(bool clearRecap = true)
    {
        if (playlistTransition != null) { StopCoroutine(playlistTransition); playlistTransition = null; }
        CancelPendingChartStart();
        playlistQueue.Clear();
        playlistTrackIndex = -1;
        awaitingPlaylistResult = false;
        activePlaylistName = string.Empty;
        playlistStartingSongName = string.Empty;
        if (clearRecap)
        {
            resultIsPlaylist = false;
            playlistTrackScores.Clear();
            resultPlaylistSongsCleared = 0;
            resultPlaylistTotalSongs = 0;
            resultPlaylistStoppedSong = string.Empty;
        }
        if (evolutionSystem != null) evolutionSystem.PlaylistSessionActive = false;
    }

    private void StartSelectedChart(RhythmChartLibraryEntry entry)
    {
        StopSongPreviewImmediate();
        activeTrackIsUser = false;
        resultIsUserTrack = false;
        activeUserTrack = null;
        ReleaseRuntimeUserAudio();
        ReleaseRuntimeUserChart();
        CancelPlaylistSession();
        StartChartEntry(entry, true);
    }
    private bool StartChartEntry(RhythmChartLibraryEntry entry, bool resetEvolution)
    {
        StopSongPreviewImmediate();
        if (entry == null || entry.chart == null || gameController == null) { Invalid(SelectionElement("wheel-active")); return false; }
        int requestId = BeginChartStartRequest();
        SetCompanionActiveTrack(entry);
        SetGameplayUiHidden(false);
        ShowOnly(ScreenState.Hidden);
        if (!gameController.PrepareChart(entry.chart, entry.song))
            return false;
        if (resetEvolution)
        {
            TryResetEvolution();
            RhythmCameraDirector cameraDirector = FindAnyObjectByType<RhythmCameraDirector>();
            cameraDirector?.ResetForNewSong();
            float gameplayDelay = cameraDirector != null ? cameraDirector.BeginOpeningOrbitForGameplay() : 0f;
            if (gameplayDelay > 0f)
            {
                startChartDelayRoutine = StartCoroutine(StartChartAfterDelay(entry, gameplayDelay, requestId));
                return true;
            }
        }
        bool started = gameController.StartPreparedChart();
        if (started) RecordCompanionTrackStarted(entry);
        return started;
    }

    private IEnumerator StartChartAfterDelay(RhythmChartLibraryEntry entry, float delay, int requestId)
    {
        yield return new WaitForSecondsRealtime(delay);
        if (requestId != startChartRequestId || entry == null || entry.chart == null || gameController == null)
            yield break;
        startChartDelayRoutine = null;
        if (gameController.StartPreparedChart())
            RecordCompanionTrackStarted(entry);
    }

    private int BeginChartStartRequest()
    {
        CancelPendingChartStart();
        startChartRequestId++;
        return startChartRequestId;
    }

    private void CancelPendingChartStart()
    {
        startChartRequestId++;
        if (startChartDelayRoutine != null)
        {
            StopCoroutine(startChartDelayRoutine);
            startChartDelayRoutine = null;
        }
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
