using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

public sealed partial class CompanionServerManager
{
    private static readonly TimeSpan DefaultWeeklyChallengeDuration = TimeSpan.FromDays(7);
    private readonly object weeklyChallengeLock = new();
    private WeeklyChallengeDatabase weeklyChallengeDatabase = new();
    private string weeklyChallengePath = string.Empty;
    private float nextWeeklyChallengeCheckAt;

    private void InitializeWeeklyChallenge()
    {
        weeklyChallengePath = Path.Combine(persistentRoot, "WeeklyChallenge.json");
        lock (weeklyChallengeLock)
        {
            try
            {
                if (File.Exists(weeklyChallengePath))
                    weeklyChallengeDatabase = JsonUtility.FromJson<WeeklyChallengeDatabase>(File.ReadAllText(weeklyChallengePath)) ?? new WeeklyChallengeDatabase();
            }
            catch (Exception ex)
            {
                weeklyChallengeDatabase = new WeeklyChallengeDatabase();
                QueueLog("WeeklyChallenge.json was unreadable; a fallback will be created: " + ex.Message);
            }
            weeklyChallengeDatabase.archivedChallenges ??= new List<WeeklyChallenge>();
            weeklyChallengeDatabase.archivedChallenges.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.id));
        }
    }

    private void UpdateWeeklyChallengeLifecycle()
    {
        if (Time.unscaledTime < nextWeeklyChallengeCheckAt) return;
        nextWeeklyChallengeCheckAt = Time.unscaledTime + 5f;
        EnsureActiveWeeklyChallenge();
    }

    public WeeklyChallenge GetActiveWeeklyChallenge()
    {
        EnsureActiveWeeklyChallenge();
        lock (weeklyChallengeLock)
            return CopyWeeklyChallenge(weeklyChallengeDatabase.activeChallenge);
    }

    public WeeklyChallenge SetWeeklyChallenge(string trackId, string difficulty, DateTime startUtc, DateTime endUtc,
        string createdByUsername = null, string createdFrom = "manual")
    {
        CompanionTrackInfo track = GetSnapshot()?.tracks?.FirstOrDefault(x =>
            string.Equals(x.id, trackId?.Trim(), StringComparison.OrdinalIgnoreCase));
        string normalizedDifficulty = NormalizeDifficulty(difficulty);
        if (track == null || track.availableDifficulties?.Contains(normalizedDifficulty, StringComparer.OrdinalIgnoreCase) != true)
            return null;

        DateTime start = startUtc == default ? DateTime.UtcNow : startUtc.Kind == DateTimeKind.Utc ? startUtc : startUtc.ToUniversalTime();
        DateTime end = endUtc == default ? start.Add(DefaultWeeklyChallengeDuration) : endUtc.Kind == DateTimeKind.Utc ? endUtc : endUtc.ToUniversalTime();
        if (end <= start) end = start.Add(DefaultWeeklyChallengeDuration);
        WeeklyChallenge challenge = CreateWeeklyChallenge(track, normalizedDifficulty, start, end,
            createdByUsername, NormalizeChallengeSource(createdFrom));
        lock (weeklyChallengeLock)
        {
            ArchiveActiveWeeklyChallengeLocked(DateTime.UtcNow);
            weeklyChallengeDatabase.activeChallenge = challenge;
            SaveWeeklyChallengeLocked();
        }
        IncrementWeeklyChallengeCount(track.id);
        return CopyWeeklyChallenge(challenge);
    }

    public bool ArchiveWeeklyChallenge()
    {
        lock (weeklyChallengeLock)
        {
            if (weeklyChallengeDatabase.activeChallenge == null) return false;
            ArchiveActiveWeeklyChallengeLocked(DateTime.UtcNow);
            SaveWeeklyChallengeLocked();
            return true;
        }
    }

    public bool SelectWeeklyChallengeOnArcade(out string message)
    {
        WeeklyChallenge challenge = GetActiveWeeklyChallenge();
        if (challenge == null)
        {
            message = "No weekly challenge is available.";
            return false;
        }
        if (flow == null)
        {
            message = "The arcade flow is not available.";
            return false;
        }
        return flow.TrySelectCompanionTrack(challenge.trackId, challenge.difficulty, out message);
    }

    public bool SelectWeeklyChallengeOnArcade() => SelectWeeklyChallengeOnArcade(out _);

    internal string GetWeeklyChallenge(string deviceId, out int statusCode)
    {
        WeeklyChallenge challenge = GetActiveWeeklyChallenge();
        if (challenge == null)
            return ErrorJson("No playable track is available for a weekly challenge.", out statusCode, 503);

        CompanionRuntimeSnapshot current = GetSnapshot();
        CompanionTrackInfo track = current?.tracks?.FirstOrDefault(x => IdEquals(x.id, challenge.trackId));
        bool trackAvailable = track != null;
        bool difficultyAvailable = track?.availableDifficulties?.Any(x => IdEquals(x, challenge.difficulty)) == true;
        List<CompanionWeeklyLeaderboardEntry> bestRows = BuildWeeklyLeaderboardRows(challenge, "best");
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        CompanionWeeklyLeaderboardEntry own = user == null ? null : bestRows.FirstOrDefault(x => IdEquals(x.profile?.username, user.username));
        CompanionTrackStatsRecord stats = trackAvailable ? GetTrackStats(track.id) : new CompanionTrackStatsRecord();
        CompanionGameState arcadeState = current?.state ?? new CompanionGameState();
        bool selectableState = IsWeeklySelectableScreen(arcadeState.screen);
        bool activePlayer = IsCurrentPlayerDevice(deviceId);
        string status = !trackAvailable ? "The challenge track is no longer available."
            : !difficultyAvailable ? "The challenge difficulty is no longer available."
            : !activePlayer ? "Scan the arcade QR code to select this challenge."
            : !selectableState ? "Return the arcade to the main menu or music selection first."
            : "Weekly challenge ready.";
        CompanionWeeklyResponse response = new()
        {
            challenge = challenge,
            timeRemainingSeconds = Math.Max(0L, (long)(ParseUtc(challenge.endUtc) - DateTime.UtcNow).TotalSeconds),
            trackAvailable = trackAvailable,
            difficultyAvailable = difficultyAvailable,
            likesTotal = stats.likesTotal,
            totalTimesPlayed = stats.totalTimesPlayed,
            weeklyBest = own?.score ?? 0,
            weeklyRank = own?.rank ?? -1,
            canSelectOnArcade = trackAvailable && difficultyAvailable && activePlayer && selectableState,
            status = status
        };
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    internal string GetWeeklyLeaderboard(string mode, out int statusCode)
    {
        WeeklyChallenge challenge = GetActiveWeeklyChallenge();
        if (challenge == null)
            return ErrorJson("No playable track is available for a weekly challenge.", out statusCode, 503);
        string normalizedMode = NormalizeWeeklyMode(mode);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionWeeklyLeaderboardResponse
        {
            challenge = challenge,
            mode = normalizedMode,
            rows = BuildWeeklyLeaderboardRows(challenge, normalizedMode)
        });
    }

    internal string SelectWeeklyChallenge(string body, out int statusCode)
    {
        CompanionWeeklySelectRequest request;
        try { request = JsonUtility.FromJson<CompanionWeeklySelectRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        if (!IsCurrentPlayerDevice(deviceId))
            return ErrorJson("Only the active QR player can select the weekly challenge.", out statusCode, 403);

        WeeklyChallenge challenge = GetActiveWeeklyChallenge();
        if (challenge == null)
            return ErrorJson("No weekly challenge is available.", out statusCode, 503);
        CompanionRuntimeSnapshot current = GetSnapshot();
        CompanionTrackInfo track = current?.tracks?.FirstOrDefault(x => IdEquals(x.id, challenge.trackId));
        if (track == null)
            return ErrorJson("The weekly challenge track is not available on this arcade.", out statusCode, 409);
        if (track.availableDifficulties?.Any(x => IdEquals(x, challenge.difficulty)) != true)
            return ErrorJson("The weekly challenge difficulty is not available on this arcade.", out statusCode, 409);
        if (!IsWeeklySelectableScreen(current?.state?.screen))
            return ErrorJson("Return the arcade to the main menu or a music-selection screen first.", out statusCode, 409);

        mainThreadActions.Enqueue(() =>
        {
            if (!SelectWeeklyChallengeOnArcade(out string error))
                QueueLog("Weekly challenge selection failed: " + error);
        });
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse
        {
            success = true,
            message = "Weekly challenge selected on the arcade. Gameplay was not started."
        });
    }

    public bool IsActiveWeeklyChallenge(string trackId, string difficulty, out string challengeId)
    {
        WeeklyChallenge challenge = GetActiveWeeklyChallenge();
        bool matches = challenge != null && IdEquals(challenge.trackId, trackId) && IdEquals(challenge.difficulty, difficulty) &&
                       DateTime.UtcNow >= ParseUtc(challenge.startUtc) && DateTime.UtcNow <= ParseUtc(challenge.endUtc);
        challengeId = matches ? challenge.id : string.Empty;
        return matches;
    }

    private void EnsureActiveWeeklyChallenge()
    {
        CompanionRuntimeSnapshot current = GetSnapshot();
        List<CompanionTrackInfo> playable = current?.tracks?.Where(IsPlayableTrack).ToList() ?? new List<CompanionTrackInfo>();
        if (playable.Count == 0) return;
        DateTime now = DateTime.UtcNow;
        lock (weeklyChallengeLock)
        {
            WeeklyChallenge active = weeklyChallengeDatabase.activeChallenge;
            CompanionTrackInfo activeTrack = active == null ? null : playable.FirstOrDefault(x => IdEquals(x.id, active.trackId));
            bool expired = active != null && ParseUtc(active.endUtc) <= now;
            bool unavailable = active != null && (activeTrack == null || activeTrack.availableDifficulties?.Any(x => IdEquals(x, active.difficulty)) != true);
            if (active != null && active.isActive && !expired && !unavailable) return;
            if (active != null) ArchiveActiveWeeklyChallengeLocked(now);
        }

        CompanionTrackInfo fallback = SelectFallbackTrack(playable);
        if (fallback == null) return;
        string difficulty = fallback.availableDifficulties.Contains("medium", StringComparer.OrdinalIgnoreCase)
            ? "medium"
            : fallback.availableDifficulties.OrderBy(WeeklyDifficultyOrder).First();
        WeeklyChallenge created = CreateWeeklyChallenge(fallback, difficulty, now, now.Add(DefaultWeeklyChallengeDuration), null, "auto");
        lock (weeklyChallengeLock)
        {
            if (weeklyChallengeDatabase.activeChallenge != null) return;
            weeklyChallengeDatabase.activeChallenge = created;
            SaveWeeklyChallengeLocked();
        }
        IncrementWeeklyChallengeCount(fallback.id);
        QueueLog("Created fallback weekly challenge: " + fallback.title + " / " + difficulty);
    }

    private CompanionTrackInfo SelectFallbackTrack(List<CompanionTrackInfo> playable)
    {
        CompanionTrackInfo liked = playable.Select(x => new { track = x, stats = GetTrackStats(x.id) })
            .Where(x => x.stats.likesTotal > 0)
            .OrderByDescending(x => x.stats.likesTotal).ThenBy(x => x.track.title, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.track).FirstOrDefault();
        if (liked != null) return liked;
        CompanionTrackInfo played = playable.Select(x => new { track = x, stats = GetTrackStats(x.id) })
            .Where(x => x.stats.totalTimesPlayed > 0)
            .OrderByDescending(x => x.stats.totalTimesPlayed).ThenBy(x => x.track.title, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.track).FirstOrDefault();
        return played ?? playable.Where(x => !x.isUserTrack).OrderBy(x => x.title, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
            ?? playable.OrderBy(x => x.title, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    private List<CompanionWeeklyLeaderboardEntry> BuildWeeklyLeaderboardRows(WeeklyChallenge challenge, string mode)
    {
        CompanionTrackInfo track = GetSnapshot()?.tracks?.FirstOrDefault(x => IdEquals(x.id, challenge.trackId));
        CompanionDifficultyLeaderboard board = track?.leaderboards?.FirstOrDefault(x => IdEquals(x.difficulty, challenge.difficulty));
        DateTime start = ParseUtc(challenge.startUtc);
        DateTime end = ParseUtc(challenge.endUtc);
        IEnumerable<CompanionLeaderboardEntry> validScores = (board?.entries ?? new List<CompanionLeaderboardEntry>())
            .Where(x => TryParseUtc(x.timestampUtc, out DateTime timestamp) && timestamp >= start && timestamp <= end);
        if (NormalizeWeeklyMode(mode) == "best")
            validScores = validScores.GroupBy(x => x.username?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderByDescending(x => x.score).ThenBy(x => x.timestampUtc, StringComparer.Ordinal).First());
        return validScores.OrderByDescending(x => x.score).ThenBy(x => x.timestampUtc, StringComparer.Ordinal)
            .ThenBy(x => x.username, StringComparer.OrdinalIgnoreCase)
            .Select((score, index) => new CompanionWeeklyLeaderboardEntry
            {
                rank = index + 1,
                profile = BuildWeeklyProfile(score.username),
                score = score.score,
                timestampUtc = score.timestampUtc
            }).ToList();
    }

    private CompanionWeeklyProfileInfo BuildWeeklyProfile(string username)
    {
        string normalized = NormalizeUsername(username);
        CompanionUserRecord user = GetPublicProfileUser(normalized);
        if (user == null) return new CompanionWeeklyProfileInfo { username = normalized };
        PlayerTitleDefinition title = Titles.FirstOrDefault(x => ContainsId(user.unlockedTitleIds, x.id) && IdEquals(x.id, user.selectedTitleId));
        AchievementDefinition featured = Achievements.FirstOrDefault(x => ContainsId(user.unlockedAchievementIds, x.id) && IdEquals(x.id, user.featuredAchievementId));
        return new CompanionWeeklyProfileInfo
        {
            username = user.username,
            hasPublicProfile = true,
            hasAvatar = !string.IsNullOrWhiteSpace(user.avatarFile),
            avatarUrl = BuildPublicAvatarUrl(user.username, user.avatarFile),
            selectedTitle = title?.displayName ?? string.Empty,
            featuredAchievement = BuildPublicAchievement(featured)
        };
    }

    private static WeeklyChallenge CreateWeeklyChallenge(CompanionTrackInfo track, string difficulty, DateTime start, DateTime end,
        string createdByUsername, string createdFrom) => new()
    {
        id = Guid.NewGuid().ToString("N"),
        trackId = track.id ?? string.Empty,
        difficulty = NormalizeDifficulty(difficulty),
        title = track.title ?? string.Empty,
        artist = track.artist ?? string.Empty,
        sourceType = track.sourceType ?? string.Empty,
        sourceUrl = NormalizePublicHttpUrl(track.sourceUrl),
        startUtc = start.ToString("O", CultureInfo.InvariantCulture),
        endUtc = end.ToString("O", CultureInfo.InvariantCulture),
        isActive = true,
        createdByUsername = NormalizeUsername(createdByUsername),
        createdFrom = createdFrom
    };

    private void ArchiveActiveWeeklyChallengeLocked(DateTime archivedAt)
    {
        WeeklyChallenge active = weeklyChallengeDatabase.activeChallenge;
        if (active == null) return;
        active.isActive = false;
        active.archivedAt = archivedAt.ToString("O", CultureInfo.InvariantCulture);
        weeklyChallengeDatabase.archivedChallenges.Add(CopyWeeklyChallenge(active));
        weeklyChallengeDatabase.activeChallenge = null;
    }

    private void IncrementWeeklyChallengeCount(string trackId)
    {
        lock (statsLock)
        {
            CompanionTrackStatsRecord stats = GetOrCreateTrackStatsLocked(trackId);
            stats.weeklyChallengeCount++;
            SaveTrackStatsLocked();
        }
    }

    private void SaveWeeklyChallengeLocked()
    {
        try
        {
            string temporary = weeklyChallengePath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(weeklyChallengeDatabase, true));
            CommitTemporaryFile(temporary, weeklyChallengePath);
        }
        catch (Exception ex) { QueueLog("Could not save WeeklyChallenge.json: " + ex.Message); }
    }

    private static WeeklyChallenge CopyWeeklyChallenge(WeeklyChallenge source) => source == null ? null : new WeeklyChallenge
    {
        id = source.id, trackId = source.trackId, difficulty = source.difficulty, title = source.title,
        artist = source.artist, sourceType = source.sourceType, sourceUrl = source.sourceUrl,
        startUtc = source.startUtc, endUtc = source.endUtc, isActive = source.isActive,
        createdByUsername = source.createdByUsername, createdFrom = source.createdFrom, archivedAt = source.archivedAt
    };

    private static bool IsPlayableTrack(CompanionTrackInfo track) => track != null && !string.IsNullOrWhiteSpace(track.id) &&
        track.availableDifficulties?.Any(x => !string.IsNullOrWhiteSpace(NormalizeDifficulty(x))) == true;
    private static string NormalizeWeeklyMode(string mode) => string.Equals(mode?.Trim(), "all", StringComparison.OrdinalIgnoreCase) ? "all" : "best";
    private static string NormalizeChallengeSource(string value) => value?.Trim().ToLowerInvariant() is "manual" or "admin" ? value.Trim().ToLowerInvariant() : "auto";
    private static int WeeklyDifficultyOrder(string difficulty) => NormalizeDifficulty(difficulty) switch { "easy" => 0, "medium" => 1, "hard" => 2, _ => 3 };
    private static bool IsWeeklySelectableScreen(string screen) => screen is "main_menu" or "single_tracks" or "user_tracks" or "playlists";
    private static bool TryParseUtc(string value, out DateTime result) => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result) && (result = result.ToUniversalTime()) != default;
    private static DateTime ParseUtc(string value) => TryParseUtc(value, out DateTime parsed) ? parsed : DateTime.MinValue;
}
