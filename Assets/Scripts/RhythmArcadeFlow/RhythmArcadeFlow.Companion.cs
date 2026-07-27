using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

public partial class RhythmArcadeFlow
{
    private RhythmChartLibraryEntry companionActiveEntry;

    public CompanionRuntimeSnapshot BuildCompanionSnapshot()
    {
        CompanionRuntimeSnapshot snapshot = new();
        snapshot.state = BuildCompanionGameState();
        snapshot.tracks = BuildCompanionTrackCatalog();
        snapshot.allTimeLeaderboards = BuildCompanionAllTimeLeaderboardSnapshot(snapshot.tracks);
        return snapshot;
    }

    private List<CompanionAllTimeLeaderboardSnapshot> BuildCompanionAllTimeLeaderboardSnapshot(
        IEnumerable<CompanionTrackInfo> tracks)
    {
        List<CompanionAllTimeLeaderboardSnapshot> result = new();
        foreach (CompanionTrackInfo track in tracks ?? Enumerable.Empty<CompanionTrackInfo>())
        {
            foreach (CompanionDifficultyLeaderboard board in track?.leaderboards ?? new List<CompanionDifficultyLeaderboard>())
            {
                result.Add(new CompanionAllTimeLeaderboardSnapshot
                {
                    trackId = track.id ?? string.Empty,
                    trackTitle = track.title ?? string.Empty,
                    difficulty = board.difficulty ?? string.Empty,
                    entries = board.entries?.ToList() ?? new List<CompanionLeaderboardEntry>()
                });
            }
        }

        foreach (RhythmPlaylist playlist in GetPlaylists())
        {
            string trackId = "playlist:" + playlist.name;
            foreach (string difficulty in new[] { "easy", "medium", "hard" })
            {
                List<ScoreEntry> scores = LoadScores(trackId, difficulty, "PLAYLIST:" + playlist.name);
                if (scores.Count == 0) continue;
                result.Add(new CompanionAllTimeLeaderboardSnapshot
                {
                    trackId = trackId,
                    trackTitle = playlist.name,
                    difficulty = difficulty,
                    entries = scores.Select((score, index) => new CompanionLeaderboardEntry
                    {
                        position = index + 1,
                        username = score.name ?? string.Empty,
                        score = score.score,
                        timestampUtc = score.timestampUtc ?? string.Empty,
                        runId = score.runId ?? string.Empty,
                        wasQrRegistered = score.wasQrRegistered
                    }).ToList()
                });
            }
        }
        return result;
    }

    public CompanionLeaderboardMergeResult MergeCompanionAllTimeLeaderboards(
        IEnumerable<CompanionLeaderboardMergeCandidate> candidates)
    {
        CompanionLeaderboardMergeResult result = new();
        List<(string key, string json, bool existed, string original)> writes = new();
        foreach (IGrouping<string, CompanionLeaderboardMergeCandidate> group in
                 (candidates ?? Enumerable.Empty<CompanionLeaderboardMergeCandidate>())
                 .Where(x => x != null)
                 .GroupBy(x => (x.trackId ?? string.Empty) + "\n" +
                               RhythmChartGenerationDefaults.NormalizeDifficulty(x.difficulty),
                     StringComparer.OrdinalIgnoreCase))
        {
            CompanionLeaderboardMergeCandidate first = group.First();
            string trackId = first.trackId?.Trim() ?? string.Empty;
            string difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(first.difficulty);
            if (string.IsNullOrEmpty(trackId) || string.IsNullOrEmpty(difficulty))
            {
                result.unsupported += group.Count();
                continue;
            }

            List<ScoreEntry> scores = LoadScores(trackId, difficulty);
            HashSet<string> runIds = new(scores.Where(x => !string.IsNullOrWhiteSpace(x.runId))
                .Select(x => x.runId), StringComparer.Ordinal);
            HashSet<string> legacy = new(scores.Where(x => string.IsNullOrWhiteSpace(x.runId))
                .Select(x => CompanionLegacyScoreFingerprint(trackId, difficulty, x.name, x.score,
                    x.timestampUtc, x.wasQrRegistered)), StringComparer.Ordinal);
            foreach (CompanionLeaderboardMergeCandidate candidate in group)
            {
                string username = (candidate.username ?? string.Empty).Trim().ToUpperInvariant();
                if (username.Length != 5 || username.Any(x => x is < 'A' or > 'Z' && x is < '0' or > '9') ||
                    candidate.score < 0)
                {
                    result.unsupported++;
                    continue;
                }
                string runId = candidate.runId?.Trim() ?? string.Empty;
                string fingerprint = string.IsNullOrEmpty(runId)
                    ? CompanionLegacyScoreFingerprint(trackId, difficulty, username, candidate.score,
                        candidate.timestampUtc, candidate.wasQrRegistered)
                    : string.Empty;
                if ((!string.IsNullOrEmpty(runId) && !runIds.Add(runId)) ||
                    (string.IsNullOrEmpty(runId) && !legacy.Add(fingerprint)))
                {
                    result.duplicates++;
                    continue;
                }
                scores.Add(new ScoreEntry
                {
                    name = username,
                    score = candidate.score,
                    timestampUtc = candidate.timestampUtc ?? string.Empty,
                    runId = runId,
                    wasQrRegistered = candidate.wasQrRegistered
                });
                result.added++;
            }
            scores = scores.OrderByDescending(x => x.score)
                .ThenBy(x => x.timestampUtc, StringComparer.Ordinal)
                .ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase).ToList();
            string key = LeaderboardKey(trackId, difficulty);
            writes.Add((key, JsonUtility.ToJson(new ScoreTable { entries = scores }),
                PlayerPrefs.HasKey(key), PlayerPrefs.GetString(key, string.Empty)));
        }
        try
        {
            foreach (var write in writes)
                PlayerPrefs.SetString(write.key, write.json);
            PlayerPrefs.Save();
        }
        catch
        {
            foreach (var write in writes)
            {
                if (write.existed) PlayerPrefs.SetString(write.key, write.original);
                else PlayerPrefs.DeleteKey(write.key);
            }
            PlayerPrefs.Save();
            throw;
        }
        return result;
    }

    private static string CompanionLegacyScoreFingerprint(string trackId, string difficulty, string username,
        int score, string timestampUtc, bool wasQrRegistered)
    {
        string canonical = string.Join("\n", new[]
        {
            trackId ?? string.Empty,
            difficulty ?? string.Empty,
            (username ?? string.Empty).Trim().ToUpperInvariant(),
            Math.Max(0, score).ToString(CultureInfo.InvariantCulture),
            timestampUtc ?? string.Empty,
            wasQrRegistered ? "1" : "0"
        });
        using SHA256 sha = SHA256.Create();
        return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical))
            .Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
    }

    public string GetCompanionUrl()
    {
        return companionServer != null ? companionServer.CompanionUrl : string.Empty;
    }

    public void RefreshCompanionUserTracks()
    {
        RefreshUserTracks();
        if (state != ScreenState.UserTrackSelection)
            return;
        selectedUserTrack = Mathf.Clamp(selectedUserTrack, 0, Mathf.Max(0, userTracks.Count - 1));
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        DrawSongSelection();
    }

    private void SetCompanionActiveTrack(RhythmChartLibraryEntry entry)
    {
        companionActiveEntry = entry;
    }

    private void RecordCompanionTrackStarted(RhythmChartLibraryEntry entry)
    {
        if (entry == null || companionServer == null) return;
        string trackId = activeTrackIsUser && activeUserTrack != null
            ? CompanionUserTrackId(activeUserTrack)
            : CompanionBuiltInTrackId(GetEntrySongName(entry), entry);
        companionServer.RecordTrackStarted(trackId, entry.difficulty);
        string trackTitle = activeTrackIsUser && activeUserTrack != null ? activeUserTrack.DisplayName : GetEntrySongName(entry);
        BeginRunHistory(trackId, trackTitle, entry.difficulty);
    }

    private CompanionGameState BuildCompanionGameState()
    {
        bool retainTrack = state == ScreenState.Hidden ||
                           state == ScreenState.Pause ||
                           state == ScreenState.TrackStarting ||
                           state == ScreenState.Clear ||
                           state == ScreenState.GameOver ||
                           state == ScreenState.NameEntry ||
                           state == ScreenState.HighScoreCinematic ||
                           state == ScreenState.Leaderboard;
        bool selectionScreen = state == ScreenState.SingleSelection || state == ScreenState.UserTrackSelection || state == ScreenState.PlaylistSelection;
        bool sortableSelection = state == ScreenState.SingleSelection || state == ScreenState.UserTrackSelection;
        bool started = gameController != null && gameController.IsStarted;
        bool playing = started && gameController.IsAudioPlaying && !IsGameplayPaused;
        string leaderboard = activeTrackIsUser && activeUserTrack != null
            ? CompanionUserTrackId(activeUserTrack)
            : companionActiveEntry != null ? CompanionBuiltInTrackId(GetEntrySongName(companionActiveEntry), companionActiveEntry) : string.Empty;
        string legacyLeaderboard = activeTrackIsUser && activeUserTrack != null
            ? activeUserTrack.LeaderboardName
            : companionActiveEntry != null ? GetEntrySongName(companionActiveEntry) : string.Empty;

        if (state == ScreenState.Clear || state == ScreenState.GameOver ||
            state == ScreenState.NameEntry || state == ScreenState.HighScoreCinematic ||
            state == ScreenState.Leaderboard)
        {
            leaderboard = resultLeaderboardName;
            legacyLeaderboard = resultLegacyLeaderboardName;
        }

        string trackId = string.Empty;
        string title = string.Empty;
        string artist = string.Empty;
        string selectionType = "none";
        RhythmPlaylist companionPlaylist = null;
        bool playlistInProgress = !string.IsNullOrWhiteSpace(activePlaylistName) &&
                                  (playlistTrackIndex >= 0 || awaitingPlaylistResult || state == ScreenState.TrackStarting);
        if (state == ScreenState.PlaylistSelection)
        {
            List<RhythmPlaylist> availablePlaylists = GetPlaylists();
            companionPlaylist = availablePlaylists.Count > 0
                ? availablePlaylists[Mathf.Clamp(selectedPlaylist, 0, availablePlaylists.Count - 1)]
                : null;
            if (companionPlaylist != null) selectionType = "playlist";
        }
        else if (playlistInProgress)
        {
            companionPlaylist = GetPlaylists().FirstOrDefault(x =>
                string.Equals(x.name, activePlaylistName, StringComparison.OrdinalIgnoreCase));
            selectionType = "playlist";
        }
        else if (selectionScreen && state == ScreenState.UserTrackSelection && userTracks.Count > 0)
            selectionType = "user_track";
        else if (selectionScreen && state == ScreenState.SingleSelection && songNames.Count > 0)
            selectionType = "single_track";
        else if (retainTrack && companionActiveEntry != null)
            selectionType = activeTrackIsUser && activeUserTrack != null ? "user_track" : "single_track";

        if (retainTrack && companionActiveEntry != null)
        {
            if (activeTrackIsUser && activeUserTrack != null)
            {
                trackId = CompanionUserTrackId(activeUserTrack);
                title = activeUserTrack.Title;
                artist = activeUserTrack.metadata?.artist?.Trim() ?? string.Empty;
            }
            else
            {
                string songName = GetEntrySongName(companionActiveEntry);
                RhythmTrackMetadata metadata = GetBuiltInMetadata(songName, companionActiveEntry);
                title = string.IsNullOrWhiteSpace(metadata?.title) ? songName : metadata.title.Trim();
                trackId = CompanionBuiltInTrackId(songName, companionActiveEntry);
                artist = metadata?.artist?.Trim() ?? string.Empty;
            }
        }
        else if (selectionScreen && state == ScreenState.UserTrackSelection && userTracks.Count > 0)
        {
            UserTrackRecord selected = userTracks[Mathf.Clamp(selectedUserTrack, 0, userTracks.Count - 1)];
            trackId = CompanionUserTrackId(selected);
            title = selected.Title;
            artist = selected.metadata?.artist?.Trim() ?? string.Empty;
        }
        else if (selectionScreen && state == ScreenState.SingleSelection && songNames.Count > 0)
        {
            string songName = songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)];
            RhythmChartLibraryEntry selected = GetEntriesForSong(songName).FirstOrDefault();
            RhythmTrackMetadata metadata = GetBuiltInMetadata(songName, selected);
            title = string.IsNullOrWhiteSpace(metadata?.title) ? songName : metadata.title.Trim();
            trackId = CompanionBuiltInTrackId(songName, selected);
            artist = metadata?.artist?.Trim() ?? string.Empty;
        }
        // Playlist selection intentionally leaves the legacy track fields empty. The
        // playlist is the selection; a track only becomes current after gameplay starts.

        int liveScore = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        if (state == ScreenState.Clear || state == ScreenState.GameOver ||
            state == ScreenState.NameEntry || state == ScreenState.HighScoreCinematic ||
            state == ScreenState.Leaderboard)
            liveScore = finalScore;
        bool highScoreResultVisible = state == ScreenState.HighScoreCinematic || state == ScreenState.Leaderboard;

        int rank = -1;
        string activeDifficulty = companionActiveEntry?.difficulty?.ToLowerInvariant() ?? resultDifficulty;
        if (!string.IsNullOrWhiteSpace(leaderboard) && liveScore > 0)
            rank = 1 + LoadScores(leaderboard, activeDifficulty, legacyLeaderboard).Count(x => x.score > liveScore);

        string companionDifficulty = retainTrack
            ? RhythmChartGenerationDefaults.NormalizeDifficulty(activeDifficulty)
            : selectionScreen ? GetSelectedDifficultyName()?.Trim().ToLowerInvariant() ?? string.Empty : string.Empty;
        int playlistPlayableCount = CountPlaylistTracksAvailable(companionPlaylist, companionDifficulty);
        bool[] playlistTrackAvailable = companionPlaylist?.songNames?
            .Select(song => !string.IsNullOrWhiteSpace(song) && GetEntriesForSong(song).Any(x => x != null &&
                string.Equals(x.difficulty, companionDifficulty, StringComparison.OrdinalIgnoreCase)))
            .ToArray() ?? Array.Empty<bool>();

        return new CompanionGameState
        {
            selectionType = selectionType,
            isPlaying = playing,
            screen = CompanionScreenName(),
            trackId = trackId,
            trackTitle = title,
            artist = artist,
            difficulty = companionDifficulty,
            playbackTime = retainTrack && gameController != null ? gameController.SongTime : 0f,
            duration = retainTrack && gameController != null ? gameController.SongDuration : 0f,
            score = liveScore,
            combo = scoreSystem != null ? scoreSystem.clearStreak : 0,
            rankPosition = rank,
            lastScore = highScoreResultVisible ? finalScore : 0,
            isGlobalBest = highScoreResultVisible && resultIsGlobalBest,
            isPersonalBest = highScoreResultVisible && resultHasRegisteredPlayer && resultIsPersonalBest,
            dogState = (state == ScreenState.Hidden || state == ScreenState.Pause || state == ScreenState.TrackStarting) && started
                ? "running"
                : selectionScreen && selectionType != "none" ? "standing" : "sleeping",
            volume = AudioListener.volume,
            isTrackSelected = selectionScreen && selectionType != "none",
            canSortTracks = sortableSelection,
            playlistId = companionPlaylist == null ? string.Empty : "playlist:" + companionPlaylist.name,
            playlistName = companionPlaylist?.name ?? string.Empty,
            playlistTrackCount = companionPlaylist?.songNames?.Count ?? 0,
            playlistPlayableCount = playlistPlayableCount,
            playlistUnavailableCount = Mathf.Max(0, (companionPlaylist?.songNames?.Count ?? 0) - playlistPlayableCount),
            playlistDuration = Mathf.Max(0f, GetPlaylistTotalDuration(companionPlaylist)),
            currentPlaylistIndex = playlistInProgress ? playlistTrackIndex : -1,
            currentPlaylistTrackTitle = playlistInProgress && state == ScreenState.TrackStarting && !string.IsNullOrWhiteSpace(playlistStartingSongName)
                ? playlistStartingSongName
                : playlistInProgress ? title : string.Empty,
            playlistTracks = companionPlaylist?.songNames?.ToArray() ?? Array.Empty<string>(),
            playlistTrackAvailable = playlistTrackAvailable
        };
    }

    public void ApplyCompanionTrackSort(string mode, string deviceId, string username)
    {
        if (state != ScreenState.SingleSelection && state != ScreenState.UserTrackSelection)
            return;

        string preferredDifficulty = GetSelectedDifficultyName();
        mode = string.IsNullOrWhiteSpace(mode) ? "default" : mode.Trim().ToLowerInvariant();
        if (state == ScreenState.UserTrackSelection)
        {
            string selectedId = userTracks.Count > 0 ? CompanionUserTrackId(userTracks[Mathf.Clamp(selectedUserTrack, 0, userTracks.Count - 1)]) : string.Empty;
            RefreshUserTracks();
            IEnumerable<UserTrackRecord> ordered = userTracks;
            ordered = mode switch
            {
                "most_played" => ordered.OrderByDescending(x => companionServer.GetTrackStats(CompanionUserTrackId(x)).totalTimesPlayed).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
                "most_liked" => ordered.OrderByDescending(x => companionServer.GetTrackStats(CompanionUserTrackId(x)).likesTotal).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
                "newest" => ordered.OrderByDescending(x => ParseTrackDate(x.metadata?.dateAdded)).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
                "my_uploads" => ordered.OrderByDescending(x => IsUserTrackOwnedBy(x, deviceId, username)).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
                "weekly_challenge" => ordered.OrderByDescending(x => companionServer.GetTrackStats(CompanionUserTrackId(x)).weeklyChallengeCount).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
                _ => ordered.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
            };
            List<UserTrackRecord> sorted = ordered.ToList();
            userTracks.Clear();
            userTracks.AddRange(sorted);
            int restored = userTracks.FindIndex(x => string.Equals(CompanionUserTrackId(x), selectedId, StringComparison.OrdinalIgnoreCase));
            selectedUserTrack = restored >= 0 ? restored : 0;
        }
        else
        {
            string selectedId = songNames.Count > 0
                ? CompanionBuiltInTrackId(songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)], GetEntriesForSong(songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)]).FirstOrDefault())
                : string.Empty;
            RefreshSongCatalog();
            IEnumerable<string> ordered = songNames;
            ordered = mode switch
            {
                "most_played" => ordered.OrderByDescending(x => companionServer.GetTrackStats(GetBuiltInId(x)).totalTimesPlayed).ThenBy(x => x, StringComparer.OrdinalIgnoreCase),
                "most_liked" => ordered.OrderByDescending(x => companionServer.GetTrackStats(GetBuiltInId(x)).likesTotal).ThenBy(x => x, StringComparer.OrdinalIgnoreCase),
                "newest" => ordered.OrderByDescending(x => ParseTrackDate(GetEntriesForSong(x).Select(y => y.metadata).FirstOrDefault(y => y != null)?.dateAdded)).ThenBy(x => x, StringComparer.OrdinalIgnoreCase),
                "weekly_challenge" => ordered.OrderByDescending(x => companionServer.GetTrackStats(GetBuiltInId(x)).weeklyChallengeCount).ThenBy(x => x, StringComparer.OrdinalIgnoreCase),
                _ => ordered.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            };
            List<string> sorted = ordered.ToList();
            songNames.Clear();
            songNames.AddRange(sorted);
            int restored = songNames.FindIndex(x => string.Equals(GetBuiltInId(x), selectedId, StringComparison.OrdinalIgnoreCase));
            selectedSong = restored >= 0 ? restored : 0;
        }

        RefreshDifficultyEntriesForCurrentSelection(preferredDifficulty);
        DrawSongSelection();
    }

    public bool TrySelectCompanionTrack(string trackId, string difficulty, out string message)
    {
        if (state != ScreenState.MainMenu && state != ScreenState.SingleSelection &&
            state != ScreenState.UserTrackSelection && state != ScreenState.PlaylistSelection)
        {
            message = "The arcade must be on the main menu or a music-selection screen.";
            return false;
        }

        string normalizedDifficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(difficulty);
        bool userTrack = trackId?.StartsWith("user:", StringComparison.OrdinalIgnoreCase) == true;
        if (userTrack)
        {
            ShowSelection(false, true);
            int trackIndex = userTracks.FindIndex(x => string.Equals(CompanionUserTrackId(x), trackId, StringComparison.OrdinalIgnoreCase));
            if (trackIndex < 0)
            {
                message = "The weekly user-uploaded track is not available.";
                return false;
            }
            selectedUserTrack = trackIndex;
        }
        else
        {
            ShowSelection(false);
            int trackIndex = songNames.FindIndex(x => string.Equals(GetBuiltInId(x), trackId, StringComparison.OrdinalIgnoreCase));
            if (trackIndex < 0)
            {
                message = "The weekly built-in track is not available.";
                return false;
            }
            selectedSong = trackIndex;
        }

        RefreshDifficultyEntriesForCurrentSelection(normalizedDifficulty);
        int difficultyIndex = difficultyEntries.FindIndex(x =>
            string.Equals(x.difficulty, normalizedDifficulty, StringComparison.OrdinalIgnoreCase));
        if (difficultyIndex < 0)
        {
            message = "The weekly challenge difficulty is not available for this track.";
            return false;
        }
        selectedDifficulty = difficultyIndex;
        DrawSongSelection();
        RequestSelectedSongPreview();
        message = "Weekly challenge selected. Press confirm on the arcade when ready.";
        return true;
    }

    private string GetBuiltInId(string songName)
    {
        return CompanionBuiltInTrackId(songName, GetEntriesForSong(songName).FirstOrDefault());
    }

    private static DateTime ParseTrackDate(string value)
    {
        return DateTime.TryParse(value, out DateTime parsed) ? parsed.ToUniversalTime() : DateTime.MinValue;
    }

    private static bool IsUserTrackOwnedBy(UserTrackRecord track, string deviceId, string username)
    {
        if (track?.metadata == null) return false;
        return (!string.IsNullOrWhiteSpace(deviceId) && string.Equals(track.metadata.uploaderDeviceId, deviceId, StringComparison.Ordinal)) ||
               (!string.IsNullOrWhiteSpace(username) && string.Equals(CompanionUploaderUsername(track), username, StringComparison.OrdinalIgnoreCase));
    }

    private List<CompanionTrackInfo> BuildCompanionTrackCatalog()
    {
        List<CompanionTrackInfo> tracks = new();
        foreach (string songName in songNames)
        {
            List<RhythmChartLibraryEntry> entries = GetEntriesForSong(songName);
            RhythmTrackMetadata metadata = GetBuiltInMetadata(songName, entries.FirstOrDefault());
            float duration = metadata != null && metadata.duration > 0f
                ? metadata.duration
                : entries.Select(x => x?.song != null ? x.song.length : 0f).DefaultIfEmpty(0f).Max();
            string audioReference = !string.IsNullOrWhiteSpace(metadata?.audioFile)
                ? metadata.audioFile
                : entries.FirstOrDefault(x => x?.song != null)?.song?.name ?? string.Empty;
            tracks.Add(CreateCompanionTrack(
                CompanionBuiltInTrackId(songName, entries.FirstOrDefault()),
                string.IsNullOrWhiteSpace(metadata?.title) ? songName : metadata.title,
                metadata?.artist, false,
                entries.Select(x => x.difficulty), duration, metadata?.dateAdded, metadata?.sourceType,
                metadata?.uploaderUsername, metadata?.uploaderDeviceId, songName,
                ResolveCompanionBuiltInAudioPath(entries), audioReference,
                metadata?.sourceUrl, metadata?.sourcePlatform,
                metadata?.originalSource, metadata?.originalTrackId, metadata?.tags,
                metadata?.overrideCompanionDownload ?? false, metadata?.allowCompanionDownload ?? true,
                metadata?.previewStartSeconds ?? -1f, metadata?.previewStartNormalized ?? -1f,
                metadata?.previewDurationSeconds ?? -1f,
                songName));
        }

        foreach (UserTrackRecord track in userTracks)
        {
            if (track == null)
                continue;
            float duration = track.metadata != null && track.metadata.duration > 0f
                ? track.metadata.duration
                : track.difficulties.Select(x => x?.song != null ? x.song.length : 0f).DefaultIfEmpty(0f).Max();
            tracks.Add(CreateCompanionTrack(
                CompanionUserTrackId(track), track.Title, track.metadata?.artist, true,
                track.difficulties.Select(x => x.difficulty), duration, track.metadata?.dateAdded,
                track.metadata?.sourceType, CompanionUploaderUsername(track),
                track.metadata?.uploaderDeviceId, track.LeaderboardName, track.audioPath,
                track.metadata?.audioFile, track.metadata?.sourceUrl, track.metadata?.sourcePlatform,
                track.metadata?.originalSource, track.metadata?.originalTrackId, track.metadata?.tags,
                track.metadata?.overrideCompanionDownload ?? false, track.metadata?.allowCompanionDownload ?? true,
                track.metadata?.previewStartSeconds ?? -1f, track.metadata?.previewStartNormalized ?? -1f,
                track.metadata?.previewDurationSeconds ?? -1f,
                track.LeaderboardName));
        }

        return tracks;
    }

    private static CompanionTrackInfo CreateCompanionTrack(
        string id,
        string title,
        string artist,
        bool isUserTrack,
        IEnumerable<string> difficulties,
        float duration,
        string dateAdded,
        string sourceType,
        string uploaderUsername,
        string uploaderDeviceId,
        string leaderboardKey,
        string audioFilePath,
        string audioFile,
        string sourceUrl,
        string sourcePlatform,
        string originalSource,
        string originalTrackId,
        string[] tags,
        bool overrideCompanionDownload,
        bool allowCompanionDownload,
        float previewStartSeconds,
        float previewStartNormalized,
        float previewDurationSeconds,
        string legacyLeaderboardName)
    {
        CompanionTrackInfo track = new()
        {
            id = id ?? string.Empty,
            title = title?.Trim() ?? string.Empty,
            artist = artist?.Trim() ?? string.Empty,
            isUserTrack = isUserTrack,
            availableDifficulties = difficulties
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim().ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(DifficultyOrder)
                .ToArray(),
            duration = Mathf.Max(0f, duration),
            dateAdded = dateAdded?.Trim() ?? string.Empty,
            sourceType = string.IsNullOrWhiteSpace(sourceType) ? (isUserTrack ? "manual" : "builtin") : sourceType.Trim().ToLowerInvariant(),
            uploaderUsername = uploaderUsername?.Trim().ToUpperInvariant() ?? string.Empty,
            uploaderDeviceId = uploaderDeviceId?.Trim() ?? string.Empty,
            leaderboardKey = leaderboardKey ?? string.Empty,
            audioFilePath = audioFilePath ?? string.Empty,
            audioFile = string.IsNullOrWhiteSpace(audioFile) ? (isUserTrack ? "song.mp3" : string.Empty) : audioFile.Trim(),
            sourceUrl = sourceUrl?.Trim() ?? string.Empty,
            sourcePlatform = sourcePlatform?.Trim().ToLowerInvariant() ?? string.Empty,
            originalSource = originalSource?.Trim() ?? string.Empty,
            originalTrackId = originalTrackId?.Trim() ?? string.Empty,
            tags = tags ?? Array.Empty<string>(),
            overrideCompanionDownload = overrideCompanionDownload,
            allowCompanionDownload = allowCompanionDownload,
            previewStartSeconds = previewStartSeconds,
            previewStartNormalized = previewStartNormalized,
            previewDurationSeconds = previewDurationSeconds
        };

        foreach (string difficulty in track.availableDifficulties)
        {
            CompanionDifficultyLeaderboard leaderboard = new() { difficulty = difficulty };
            List<ScoreEntry> scores = LoadScores(track.id, difficulty, legacyLeaderboardName);
            for (int i = 0; i < scores.Count; i++)
            {
                leaderboard.entries.Add(new CompanionLeaderboardEntry
                {
                    position = i + 1,
                    username = scores[i].name ?? string.Empty,
                    score = scores[i].score,
                    timestampUtc = scores[i].timestampUtc ?? string.Empty,
                    runId = scores[i].runId ?? string.Empty,
                    wasQrRegistered = scores[i].wasQrRegistered
                });
            }
            track.leaderboards.Add(leaderboard);
        }
        return track;
    }

    private static string ResolveCompanionBuiltInAudioPath(IEnumerable<RhythmChartLibraryEntry> entries)
    {
        string clipName = entries?.FirstOrDefault(x => x?.song != null)?.song?.name;
        if (string.IsNullOrWhiteSpace(clipName))
            return string.Empty;

        foreach (string root in new[]
                 {
                     System.IO.Path.Combine(Application.dataPath, "Music"),
                     System.IO.Path.Combine(Application.streamingAssetsPath, "CompanionAudio")
                 })
        {
            foreach (string extension in new[] { ".mp3", ".ogg", ".wav" })
            {
                string candidate = System.IO.Path.Combine(root, clipName + extension);
                if (System.IO.File.Exists(candidate))
                    return candidate;
            }
        }
        return string.Empty;
    }

    private string CompanionScreenName()
    {
        return state switch
        {
            ScreenState.Hidden => "gameplay",
            ScreenState.Clear => "results",
            ScreenState.GameOver => "results",
            ScreenState.NameEntry => "name_entry",
            ScreenState.HighScoreCinematic => "results",
            ScreenState.Leaderboard => "leaderboard",
            ScreenState.SingleSelection => "single_tracks",
            ScreenState.PlaylistSelection => "playlists",
            ScreenState.UserTrackSelection => "user_tracks",
            ScreenState.TrackStarting => "track_starting",
            ScreenState.Title => "title",
            ScreenState.Pause => "pause",
            ScreenState.MainMenu => "main_menu",
            ScreenState.Options => "options",
            ScreenState.About => "about",
            ScreenState.HowToPlay => "how_to_play",
            _ => "unknown"
        };
    }

    private RhythmTrackMetadata GetBuiltInMetadata(string songName, RhythmChartLibraryEntry entry = null)
    {
        if (entry?.metadata != null)
            return entry.metadata;
        return GetEntriesForSong(songName).Select(x => x?.metadata).FirstOrDefault(x => x != null);
    }

    private string CompanionBuiltInTrackId(string songName, RhythmChartLibraryEntry entry = null)
    {
        RhythmTrackMetadata metadata = GetBuiltInMetadata(songName, entry);
        if (!string.IsNullOrWhiteSpace(metadata?.id))
            return "builtin:" + metadata.id.Trim();
        return "builtin:" + (songName?.Trim() ?? string.Empty);
    }

    private static string CompanionUserTrackId(UserTrackRecord track)
    {
        string id = !string.IsNullOrWhiteSpace(track?.metadata?.id)
            ? track.metadata.id.Trim()
            : track != null ? System.IO.Path.GetFileName(track.folderPath) : string.Empty;
        return "user:" + id;
    }

    private static string CompanionUploaderUsername(UserTrackRecord track)
    {
        if (!string.IsNullOrWhiteSpace(track?.metadata?.uploaderUsername))
            return track.metadata.uploaderUsername;
        if (!string.IsNullOrWhiteSpace(track?.metadata?.user))
            return track.metadata.user;
        if (!string.IsNullOrWhiteSpace(track?.metadata?.uploadedBy))
            return track.metadata.uploadedBy;
        return string.Empty;
    }
}
