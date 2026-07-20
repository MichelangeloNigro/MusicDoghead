using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public partial class RhythmArcadeFlow
{
    private RhythmChartLibraryEntry companionActiveEntry;

    public CompanionRuntimeSnapshot BuildCompanionSnapshot()
    {
        CompanionRuntimeSnapshot snapshot = new();
        snapshot.state = BuildCompanionGameState();
        snapshot.tracks = BuildCompanionTrackCatalog();
        return snapshot;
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
        bool started = gameController != null && gameController.IsStarted;
        bool playing = started && gameController.IsAudioPlaying && !IsGameplayPaused;
        string leaderboard = activeTrackIsUser && activeUserTrack != null
            ? activeUserTrack.LeaderboardName
            : companionActiveEntry != null ? GetEntrySongName(companionActiveEntry) : string.Empty;

        if (state == ScreenState.Clear || state == ScreenState.GameOver ||
            state == ScreenState.NameEntry || state == ScreenState.HighScoreCinematic ||
            state == ScreenState.Leaderboard)
            leaderboard = resultLeaderboardName;

        string trackId = string.Empty;
        string title = string.Empty;
        string artist = string.Empty;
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
                title = GetEntrySongName(companionActiveEntry);
                trackId = CompanionBuiltInTrackId(title);
            }
        }

        int liveScore = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        if (state == ScreenState.Clear || state == ScreenState.GameOver ||
            state == ScreenState.NameEntry || state == ScreenState.HighScoreCinematic ||
            state == ScreenState.Leaderboard)
            liveScore = finalScore;

        int rank = -1;
        string activeDifficulty = companionActiveEntry?.difficulty?.ToLowerInvariant() ?? resultDifficulty;
        if (!string.IsNullOrWhiteSpace(leaderboard) && liveScore > 0)
            rank = 1 + LoadScores(leaderboard, activeDifficulty).Count(x => x.score > liveScore);

        return new CompanionGameState
        {
            isPlaying = playing,
            screen = CompanionScreenName(),
            trackId = trackId,
            trackTitle = title,
            artist = artist,
            difficulty = retainTrack ? RhythmChartGenerationDefaults.NormalizeDifficulty(activeDifficulty) : string.Empty,
            playbackTime = retainTrack && gameController != null ? gameController.SongTime : 0f,
            duration = retainTrack && gameController != null ? gameController.SongDuration : 0f,
            score = liveScore,
            combo = scoreSystem != null ? scoreSystem.clearStreak : 0,
            rankPosition = rank,
            dogState = started ? "running" : "sleeping",
            volume = AudioListener.volume
        };
    }

    private List<CompanionTrackInfo> BuildCompanionTrackCatalog()
    {
        List<CompanionTrackInfo> tracks = new();
        foreach (string songName in songNames)
        {
            List<RhythmChartLibraryEntry> entries = GetEntriesForSong(songName);
            float duration = entries.Select(x => x?.song != null ? x.song.length : 0f).DefaultIfEmpty(0f).Max();
            tracks.Add(CreateCompanionTrack(
                CompanionBuiltInTrackId(songName), songName, string.Empty, false,
                entries.Select(x => x.difficulty), duration, string.Empty, string.Empty,
                string.Empty, string.Empty, songName, ResolveCompanionBuiltInAudioPath(entries)));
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
                track.metadata?.uploaderDeviceId, track.LeaderboardName, track.audioPath));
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
        string audioFilePath)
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
            sourceType = sourceType?.Trim() ?? string.Empty,
            uploaderUsername = uploaderUsername?.Trim().ToUpperInvariant() ?? string.Empty,
            uploaderDeviceId = uploaderDeviceId?.Trim() ?? string.Empty,
            leaderboardKey = leaderboardKey ?? string.Empty,
            audioFilePath = audioFilePath ?? string.Empty
        };

        foreach (string difficulty in track.availableDifficulties)
        {
            CompanionDifficultyLeaderboard leaderboard = new() { difficulty = difficulty };
            List<ScoreEntry> scores = LoadScores(track.leaderboardKey, difficulty);
            for (int i = 0; i < scores.Count; i++)
            {
                leaderboard.entries.Add(new CompanionLeaderboardEntry
                {
                    position = i + 1,
                    username = scores[i].name ?? string.Empty,
                    score = scores[i].score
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

    private static string CompanionBuiltInTrackId(string songName)
    {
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
