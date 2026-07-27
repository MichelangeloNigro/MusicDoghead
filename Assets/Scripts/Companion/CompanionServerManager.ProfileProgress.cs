using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

public sealed partial class CompanionServerManager
{
    [Header("Profile Progress Definitions")]
    [SerializeField] private PlayerTitleDefinition[] playerTitleDefinitions = Array.Empty<PlayerTitleDefinition>();
    [SerializeField] private AchievementDefinition[] achievementDefinitions = Array.Empty<AchievementDefinition>();

    private readonly object runAttemptsLock = new();
    private RunAttemptDatabase runAttemptDatabase = new();
    private string runAttemptsPath = string.Empty;
    private PlayerTitleDefinition[] cachedTitleDefinitions = Array.Empty<PlayerTitleDefinition>();
    private AchievementDefinition[] cachedAchievementDefinitions = Array.Empty<AchievementDefinition>();
    private readonly Dictionary<string, byte[]> profileIconPng = new(StringComparer.OrdinalIgnoreCase);

    private IEnumerable<PlayerTitleDefinition> Titles => cachedTitleDefinitions;
    private IEnumerable<AchievementDefinition> Achievements => cachedAchievementDefinitions;

    private void InitializeProfileProgress()
    {
        cachedTitleDefinitions = (playerTitleDefinitions ?? Array.Empty<PlayerTitleDefinition>())
            .Concat(Resources.LoadAll<PlayerTitleDefinition>(string.Empty)).Where(x => x is not null && !string.IsNullOrWhiteSpace(x.id))
            .GroupBy(x => x.id.Trim(), StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToArray();
        cachedAchievementDefinitions = (achievementDefinitions ?? Array.Empty<AchievementDefinition>())
            .Concat(Resources.LoadAll<AchievementDefinition>(string.Empty)).Where(x => x is not null && !string.IsNullOrWhiteSpace(x.id))
            .GroupBy(x => x.id.Trim(), StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToArray();
        CacheProfileIcons();
        runAttemptsPath = Path.Combine(companionProfilesRoot, "RunAttempts.json");
        lock (runAttemptsLock)
        {
            try
            {
                if (File.Exists(runAttemptsPath))
                    runAttemptDatabase = JsonUtility.FromJson<RunAttemptDatabase>(File.ReadAllText(runAttemptsPath)) ?? new RunAttemptDatabase();
            }
            catch (Exception ex)
            {
                runAttemptDatabase = new RunAttemptDatabase();
                QueueLog("Run history was unreadable and has been reset in memory: " + ex.Message);
            }
            runAttemptDatabase.attempts ??= new List<RunAttempt>();
            runAttemptDatabase.attempts.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.attemptId));
            Dictionary<string, string> portableIdsByDevice;
            lock (usersLock)
                portableIdsByDevice = userDatabase.users.Where(x => x != null &&
                        !string.IsNullOrWhiteSpace(x.deviceId) && !string.IsNullOrWhiteSpace(x.profileId))
                    .GroupBy(x => x.deviceId, StringComparer.Ordinal)
                    .ToDictionary(x => x.Key, x => x.First().profileId, StringComparer.Ordinal);
            int migratedAttempts = 0;
            foreach (RunAttempt attempt in runAttemptDatabase.attempts)
            {
                if (!string.IsNullOrWhiteSpace(attempt.profileId) &&
                    portableIdsByDevice.TryGetValue(attempt.profileId, out string portableProfileId))
                {
                    attempt.profileId = portableProfileId;
                    migratedAttempts++;
                }
            }
            if (migratedAttempts > 0)
            {
                SaveRunAttemptsLocked();
                QueueLog("Migrated " + migratedAttempts + " run attempt profile binding(s) to portable profile IDs.");
            }
        }
    }

    private void CacheProfileIcons()
    {
        profileIconPng.Clear();
        foreach (ProfileUnlockDefinition definition in Titles.Cast<ProfileUnlockDefinition>().Concat(Achievements))
        {
            if (definition.icon == null) continue;
            try
            {
                const int size = 128;
                RenderTexture previous = RenderTexture.active;
                RenderTexture target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
                Texture2D output = null;
                try
                {
                    Rect rect = definition.icon.textureRect;
                    Texture2D source = definition.icon.texture;
                    Vector2 scale = new(rect.width / source.width, rect.height / source.height);
                    Vector2 offset = new(rect.x / source.width, rect.y / source.height);
                    Graphics.Blit(source, target, scale, offset);
                    RenderTexture.active = target;
                    output = new Texture2D(size, size, TextureFormat.RGBA32, false);
                    output.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                    output.Apply(false, false);
                    string kind = definition is PlayerTitleDefinition ? "title" : "achievement";
                    profileIconPng[kind + ":" + definition.id] = output.EncodeToPNG();
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(target);
                    if (output != null) Destroy(output);
                }
            }
            catch (Exception ex) { QueueLog("Could not cache profile icon " + definition.id + ": " + ex.Message); }
        }
    }

    internal bool TryGetProfileIcon(string kind, string id, out byte[] png)
    {
        return profileIconPng.TryGetValue((kind?.Trim() ?? string.Empty) + ":" + (id?.Trim() ?? string.Empty), out png) && png?.Length > 0;
    }

    public bool TryGetActivePlayerProfilePresentation(out string selectedTitle, out byte[] featuredAchievementIconPng)
    {
        selectedTitle = string.Empty;
        featuredAchievementIconPng = Array.Empty<byte>();
        string deviceId;
        lock (sessionLock)
            deviceId = ActiveSessionValidLocked() ? activePlayerSession.deviceId : string.Empty;
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return false;

        PlayerTitleDefinition title = Titles.FirstOrDefault(x =>
            ContainsId(user.unlockedTitleIds, x.id) && IdEquals(x.id, user.selectedTitleId));
        AchievementDefinition featured = Achievements.FirstOrDefault(x =>
            ContainsId(user.unlockedAchievementIds, x.id) && IdEquals(x.id, user.featuredAchievementId));
        selectedTitle = title?.displayName ?? string.Empty;
        if (featured != null)
            TryGetProfileIcon("achievement", featured.id, out featuredAchievementIconPng);
        featuredAchievementIconPng ??= Array.Empty<byte>();
        return true;
    }

    private bool HasProfileIcon(ProfileUnlockDefinition definition)
    {
        if (ReferenceEquals(definition, null) || string.IsNullOrWhiteSpace(definition.id)) return false;
        string kind = definition is PlayerTitleDefinition ? "title" : "achievement";
        return profileIconPng.ContainsKey(kind + ":" + definition.id.Trim());
    }

    private string BuildProfileIconUrl(ProfileUnlockDefinition definition)
    {
        if (!HasProfileIcon(definition)) return string.Empty;
        string kind = definition is PlayerTitleDefinition ? "title" : "achievement";
        return "/api/profile/icon?kind=" + kind + "&id=" + Uri.EscapeDataString(definition.id);
    }

    public RunAttempt BeginRunAttempt(string trackId, string trackTitle, string difficulty)
    {
        string deviceId = string.Empty;
        string username = string.Empty;
        lock (sessionLock)
            if (ActiveSessionValidLocked())
            {
                deviceId = activePlayerSession.deviceId;
                username = activePlayerSession.username;
            }
        CompanionUserRecord activeUser = GetRegisteredUser(deviceId);
        RunAttempt attempt = new RunAttempt
        {
            attemptId = Guid.NewGuid().ToString("N"), username = username, profileId = activeUser?.profileId ?? string.Empty,
            trackId = trackId ?? string.Empty, trackTitle = trackTitle ?? string.Empty,
            difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(difficulty),
            startedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture), wasQrRegistered = !string.IsNullOrEmpty(deviceId)
        };
        attempt.wasWeeklyChallenge = IsActiveWeeklyChallenge(attempt.trackId, attempt.difficulty, out string weeklyChallengeId);
        attempt.weeklyChallengeId = weeklyChallengeId;
        return attempt;
    }

    public string CompleteRunAttempt(RunAttempt attempt, RunEndReason reason, float progressNormalized, int score,
        int maxCombo, int perfectCount, int goodCount, int badCount, int missCount, string finalForm)
    {
        if (attempt == null || string.IsNullOrWhiteSpace(attempt.attemptId)) return string.Empty;
        attempt.endedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        attempt.endReason = reason;
        attempt.progressNormalized = Mathf.Clamp01(progressNormalized);
        attempt.score = Math.Max(0, score);
        attempt.maxCombo = Math.Max(0, maxCombo);
        attempt.perfectCount = Math.Max(0, perfectCount);
        attempt.goodCount = Math.Max(0, goodCount);
        attempt.badCount = Math.Max(0, badCount);
        attempt.missCount = Math.Max(0, missCount);
        attempt.finalForm = finalForm ?? string.Empty;
        lock (runAttemptsLock)
        {
            runAttemptDatabase.attempts.RemoveAll(x => x.attemptId == attempt.attemptId);
            runAttemptDatabase.attempts.Add(attempt);
            if (runAttemptDatabase.attempts.Count > 10000)
                runAttemptDatabase.attempts = runAttemptDatabase.attempts.OrderByDescending(x => x.endedAtUtc).Take(10000).ToList();
            SaveRunAttemptsLocked();
        }
        if (!string.IsNullOrEmpty(attempt.profileId))
        {
            CompanionUserRecord owner = FindUserByPortableProfileId(attempt.profileId);
            if (owner != null) RefreshUnlocks(owner.deviceId);
        }
        return attempt.attemptId;
    }

    public void MarkRunAttemptAsLeaderboardScore(string attemptId)
    {
        if (string.IsNullOrWhiteSpace(attemptId)) return;
        RunAttempt marked = null;
        lock (runAttemptsLock)
        {
            RunAttempt attempt = runAttemptDatabase.attempts.FirstOrDefault(x => x.attemptId == attemptId);
            if (attempt == null || attempt.endReason != RunEndReason.Cleared) return;
            attempt.isLeaderboardScore = true;
            marked = attempt;
            SaveRunAttemptsLocked();
        }
        NotifyWeeklyScoreChanges(marked);
    }

    private void SaveRunAttemptsLocked()
    {
        try
        {
            Directory.CreateDirectory(companionProfilesRoot);
            string temporary = runAttemptsPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(runAttemptDatabase, true));
            CommitTemporaryFile(temporary, runAttemptsPath);
        }
        catch (Exception ex) { QueueLog("Could not save run history: " + ex.Message); }
    }

    private List<RunAttempt> AttemptsFor(string deviceId)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        string portableProfileId = user?.profileId ?? string.Empty;
        if (string.IsNullOrEmpty(portableProfileId)) return new List<RunAttempt>();
        lock (runAttemptsLock)
            return runAttemptDatabase.attempts.Where(x => x != null && x.profileId == portableProfileId)
                .OrderByDescending(x => x.endedAtUtc, StringComparer.Ordinal).ToList();
    }

    private void RefreshUnlocks(string deviceId)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return;
        List<RunAttempt> attempts = AttemptsFor(deviceId);
        List<AchievementDefinition> newlyUnlockedAchievements = new();
        List<PlayerTitleDefinition> newlyUnlockedTitles = new();
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.FirstOrDefault(x => x.deviceId == user.deviceId);
            if (stored == null) return;
            stored.unlockedAchievementIds ??= new List<string>();
            stored.unlockedTitleIds ??= new List<string>();
            bool changed;
            bool anyChanged = false;
            do
            {
                changed = false;
                foreach (AchievementDefinition definition in Achievements)
                    if (!ContainsId(stored.unlockedAchievementIds, definition.id) && Evaluate(definition.unlockConditionGroup, stored, attempts))
                    { stored.unlockedAchievementIds.Add(definition.id); newlyUnlockedAchievements.Add(definition); changed = true; anyChanged = true; }
                foreach (PlayerTitleDefinition definition in Titles)
                    if (!ContainsId(stored.unlockedTitleIds, definition.id) && Evaluate(definition.unlockConditionGroup, stored, attempts))
                    { stored.unlockedTitleIds.Add(definition.id); newlyUnlockedTitles.Add(definition); changed = true; anyChanged = true; }
            } while (changed);

            if (!ContainsId(stored.unlockedAchievementIds, stored.featuredAchievementId) || Achievements.All(x => !IdEquals(x.id, stored.featuredAchievementId)))
            { stored.featuredAchievementId = string.Empty; anyChanged = true; }
            if (!ContainsId(stored.unlockedTitleIds, stored.selectedTitleId) || Titles.All(x => !IdEquals(x.id, stored.selectedTitleId)))
            { stored.selectedTitleId = string.Empty; anyChanged = true; }
            if (anyChanged)
            {
                stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                SaveUsersLocked();
            }
        }
        NotifyUnlocks(user.username, newlyUnlockedAchievements, newlyUnlockedTitles);
    }

    private bool Evaluate(UnlockConditionGroup group, CompanionUserRecord user, List<RunAttempt> attempts)
    {
        if (group?.requirements == null || group.requirements.Count == 0) return false;
        IEnumerable<bool> values = group.requirements.Where(x => x != null).Select(x => Evaluate(x, user, attempts));
        return group.matchMode == UnlockMatchMode.Any ? values.Any(x => x) : values.All(x => x);
    }

    private bool Evaluate(UnlockRequirement requirement, CompanionUserRecord user, List<RunAttempt> attempts)
    {
        if (requirement == null) return false;
        if (requirement.conditionType == UnlockConditionType.ProfileMetric)
            return Compare(ProfileMetricValue(requirement.profileMetric, user, attempts), requirement.comparison, requirement.value);
        if (requirement.conditionType == UnlockConditionType.RecordMetric)
        {
            if (requirement.recordMetric == UnlockRecordMetric.GlobalRecordsEverAchieved) return false;
            return Compare(RecordMetricValue(requirement, user), requirement.comparison, requirement.value);
        }

        List<RunAttempt> filtered = attempts.Where(x => MatchesRun(x, requirement)).ToList();
        if (requirement.conditionType == UnlockConditionType.RunCount)
            return Compare(filtered.Count, requirement.comparison, requirement.value);
        if (requirement.conditionType == UnlockConditionType.RunMetric)
            return filtered.Any(x => Compare(RunMetricValue(x, requirement.metric), requirement.comparison, requirement.value));
        if (filtered.Count == 0) return requirement.comparison == UnlockComparison.Exists ? false : Compare(0, requirement.comparison, requirement.value);
        IEnumerable<double> metrics = filtered.Select(x => RunMetricValue(x, requirement.metric));
        double aggregated = requirement.aggregation switch
        {
            UnlockAggregation.Count => filtered.Count,
            UnlockAggregation.Max => metrics.Max(),
            UnlockAggregation.Min => metrics.Min(),
            UnlockAggregation.Average => metrics.Average(),
            _ => metrics.Sum()
        };
        return Compare(aggregated, requirement.comparison, requirement.value);
    }

    private static bool MatchesRun(RunAttempt attempt, UnlockRequirement requirement)
    {
        if (attempt == null || requirement.weeklyOnly && !attempt.wasWeeklyChallenge) return false;
        if (!string.IsNullOrWhiteSpace(requirement.trackId) && !IdEquals(attempt.trackId, requirement.trackId)) return false;
        if (!string.IsNullOrWhiteSpace(requirement.difficulty) && !IdEquals(attempt.difficulty, requirement.difficulty)) return false;
        if (requirement.minProgressNormalized > 0f && attempt.progressNormalized < requirement.minProgressNormalized) return false;
        if (requirement.maxProgressNormalized > 0f && attempt.progressNormalized > requirement.maxProgressNormalized) return false;
        return requirement.endReason switch
        {
            RunEndReasonFilter.Cleared => attempt.endReason == RunEndReason.Cleared,
            RunEndReasonFilter.Failed => attempt.endReason == RunEndReason.Failed,
            RunEndReasonFilter.Quit => attempt.endReason == RunEndReason.Quit,
            RunEndReasonFilter.Aborted => attempt.endReason == RunEndReason.Aborted,
            RunEndReasonFilter.Any => requirement.includeAborted || attempt.endReason != RunEndReason.Aborted,
            _ => attempt.endReason != RunEndReason.Aborted
        };
    }

    private double ProfileMetricValue(UnlockProfileMetric metric, CompanionUserRecord user, List<RunAttempt> attempts)
    {
        List<CompanionAdminUploadInfo> uploads = ScanAdminUploads(user);
        return metric switch
        {
            UnlockProfileMetric.TotalPlays => attempts.Count(x => x.endReason != RunEndReason.Aborted),
            UnlockProfileMetric.TotalClears => attempts.Count(x => x.endReason == RunEndReason.Cleared),
            UnlockProfileMetric.TotalFails => attempts.Count(x => x.endReason == RunEndReason.Failed),
            UnlockProfileMetric.TotalQuits => attempts.Count(x => x.endReason == RunEndReason.Quit),
            UnlockProfileMetric.TotalAborted => attempts.Count(x => x.endReason == RunEndReason.Aborted),
            UnlockProfileMetric.PlayableUploadCount => uploads.Count(x => x.chartAvailable && x.audioAvailable),
            UnlockProfileMetric.TotalUploadCount => uploads.Count,
            UnlockProfileMetric.FailedUploadCount => uploads.Count(x => x.generationStatus == "failed"),
            UnlockProfileMetric.TotalLikesReceived => uploads.Sum(x => x.likes),
            UnlockProfileMetric.AchievementsUnlockedCount => user.unlockedAchievementIds?.Count ?? 0,
            UnlockProfileMetric.TitlesUnlockedCount => user.unlockedTitleIds?.Count ?? 0,
            UnlockProfileMetric.CustomAnimationSkinCount => CountCustomAnimationSkins(user.deviceId),
            UnlockProfileMetric.CustomAnimationStateCount => CountCustomAnimationStates(user.deviceId),
            _ => 0
        };
    }

    private double RecordMetricValue(UnlockRequirement requirement, CompanionUserRecord user)
    {
        List<CompanionScoreRecord> scores = BuildScores(user.username);
        IEnumerable<CompanionScoreRecord> filtered = scores.Where(x =>
            (string.IsNullOrWhiteSpace(requirement.trackId) || IdEquals(x.trackId, requirement.trackId)) &&
            (string.IsNullOrWhiteSpace(requirement.difficulty) || IdEquals(x.difficulty, requirement.difficulty)));
        return requirement.recordMetric switch
        {
            UnlockRecordMetric.GlobalRecordsHeld => filtered.Count(x => x.rankPosition == 1),
            UnlockRecordMetric.PersonalBestCount => filtered.Select(x => x.trackId + "|" + x.difficulty).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            UnlockRecordMetric.BestGlobalRank => filtered.Any() ? filtered.Min(x => x.rankPosition) : int.MaxValue,
            UnlockRecordMetric.BestScoreOnTrack => filtered.Any() ? filtered.Max(x => x.score) : 0,
            _ => 0
        };
    }

    private static double RunMetricValue(RunAttempt attempt, UnlockRunMetric metric) => metric switch
    {
        UnlockRunMetric.Score => attempt.score,
        UnlockRunMetric.MaxCombo => attempt.maxCombo,
        UnlockRunMetric.PerfectCount => attempt.perfectCount,
        UnlockRunMetric.GoodCount => attempt.goodCount,
        UnlockRunMetric.BadCount => attempt.badCount,
        UnlockRunMetric.MissCount => attempt.missCount,
        UnlockRunMetric.ProgressNormalized => attempt.progressNormalized,
        _ => 0
    };

    private static bool Compare(double actual, UnlockComparison comparison, double expected) => comparison switch
    {
        UnlockComparison.Equals => Math.Abs(actual - expected) < 0.000001,
        UnlockComparison.NotEquals => Math.Abs(actual - expected) >= 0.000001,
        UnlockComparison.AtLeast => actual >= expected,
        UnlockComparison.AtMost => actual <= expected,
        UnlockComparison.GreaterThan => actual > expected,
        UnlockComparison.LessThan => actual < expected,
        UnlockComparison.Exists => actual > 0,
        _ => false
    };

    internal string GetProfileSummary(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 404);
        RefreshUnlocks(user.deviceId);
        user = GetRegisteredUser(user.deviceId);
        List<RunAttempt> attempts = AttemptsFor(user.deviceId);
        List<CompanionUploadRecord> uploads = BuildUploads(user.deviceId, user.username);
        List<CompanionScoreRecord> scores = BuildScores(user.username);
        PlayerTitleDefinition title = Titles.FirstOrDefault(x => IdEquals(x.id, user.selectedTitleId));
        AchievementDefinition featured = Achievements.FirstOrDefault(x => IdEquals(x.id, user.featuredAchievementId));
        CompanionProfileSummaryResponse response = new()
        {
            username = user.username, avatarUrl = BuildAvatarUrl(user.deviceId, user.avatarFile),
            selectedTitleId = title?.id ?? string.Empty, selectedTitle = title?.displayName ?? string.Empty,
            featuredAchievementId = featured?.id ?? string.Empty, featuredAchievementName = featured?.displayName ?? string.Empty,
            featuredAchievementIconUrl = BuildProfileIconUrl(featured),
            achievementsCollected = user.unlockedAchievementIds?.Count ?? 0, totalAchievements = Achievements.Count(),
            totalPlays = attempts.Count(x => x.endReason != RunEndReason.Aborted),
            totalClears = attempts.Count(x => x.endReason == RunEndReason.Cleared),
            totalFails = attempts.Count(x => x.endReason == RunEndReason.Failed),
            totalQuits = attempts.Count(x => x.endReason == RunEndReason.Quit),
            totalUploadedTracks = uploads.Count, playableUploadedTracks = uploads.Count(x => x.audioAvailable && x.chartAvailable),
            totalLikesReceived = uploads.Sum(x => x.likes), bestGlobalRank = scores.Count > 0 ? scores.Min(x => x.rankPosition) : -1,
            latestScore = BuildAttemptScores(user.deviceId).FirstOrDefault(), selectedSkinId = user.selectedSkinId,
            selectedSkinName = FindAccessibleSkin(user.deviceId, user.selectedSkinId)?.displayName ?? user.selectedSkinId,
            updatedAt = user.updatedAt
        };
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    internal string GetProfileScores(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionRunHistoryResponse { username = user.username, attempts = BuildAttemptScores(user.deviceId) });
    }

    private List<CompanionScoreRecord> BuildAttemptScores(string deviceId)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        List<CompanionScoreRecord> leaderboardScores = user == null ? new List<CompanionScoreRecord>() : BuildScores(user.username);
        return AttemptsFor(deviceId).Select(attempt =>
        {
            List<CompanionScoreRecord> same = leaderboardScores.Where(x => IdEquals(x.trackId, attempt.trackId) && IdEquals(x.difficulty, attempt.difficulty)).ToList();
            int rank = same.Where(x => x.score == attempt.score).Select(x => x.rankPosition).DefaultIfEmpty(-1).Min();
            int best = same.Select(x => x.score).DefaultIfEmpty(0).Max();
            return new CompanionScoreRecord
            {
                id = same.Where(x => x.score == attempt.score && !string.IsNullOrWhiteSpace(x.id))
                    .OrderBy(x => x.rankPosition).Select(x => x.id).FirstOrDefault() ?? string.Empty,
                trackId = attempt.trackId, trackTitle = attempt.trackTitle, difficulty = attempt.difficulty,
                score = attempt.score, rankPosition = rank, timestampUtc = attempt.endedAtUtc,
                endReason = attempt.endReason.ToString(), progressNormalized = attempt.progressNormalized,
                maxCombo = attempt.maxCombo, perfectCount = attempt.perfectCount, goodCount = attempt.goodCount,
                badCount = attempt.badCount, missCount = attempt.missCount,
                isGlobalRecord = rank == 1, isPersonalBest = attempt.score > 0 && attempt.score >= best,
                isLeaderboardScore = attempt.isLeaderboardScore
            };
        }).ToList();
    }

    internal string GetProfileUploads(string deviceId, out int statusCode) => GetMyUploads(deviceId, out statusCode);
    internal string GetProfileAnimations(string deviceId, out int statusCode)
    {
        if (GetRegisteredUser(deviceId) == null) return ErrorJson("Register this device first.", out statusCode, 404);
        statusCode = 200;
        return GetAnimationCatalog(deviceId);
    }

    internal string GetProfileAchievements(string deviceId, out int statusCode) => GetDefinitions(deviceId, false, out statusCode);
    internal string GetProfileTitles(string deviceId, out int statusCode) => GetDefinitions(deviceId, true, out statusCode);

    internal string GetPublicProfile(string username, out int statusCode)
    {
        string safeUsername = NormalizeUsername(username);
        if (string.IsNullOrEmpty(safeUsername))
            return ErrorJson("username must be exactly 5 characters using A-Z and 0-9.", out statusCode, 400);

        CompanionUserRecord user = GetPublicProfileUser(safeUsername);
        if (user == null) return ErrorJson("Player not found.", out statusCode, 404);
        RefreshUnlocks(user.deviceId);
        user = GetPublicProfileUser(safeUsername);

        List<RunAttempt> attempts = AttemptsFor(user.deviceId);
        List<CompanionUploadRecord> uploads = BuildUploads(user.deviceId, user.username);
        List<CompanionScoreRecord> scores = BuildScores(user.username);
        List<CompanionPublicBestScoreInfo> bestScores = scores
            .GroupBy(x => (x.trackId ?? string.Empty) + "|" + (x.difficulty ?? string.Empty), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(x => x.score).ThenBy(x => x.rankPosition).First())
            .OrderBy(x => x.rankPosition <= 0 ? int.MaxValue : x.rankPosition).ThenByDescending(x => x.score)
            .Take(50)
            .Select(x => new CompanionPublicBestScoreInfo
            {
                id = x.id,
                trackId = x.trackId, trackTitle = x.trackTitle, difficulty = x.difficulty,
                score = x.score, rankPosition = x.rankPosition, timestampUtc = x.timestampUtc
            }).ToList();
        List<AchievementDefinition> unlockedAchievements = Achievements
            .Where(x => ContainsId(user.unlockedAchievementIds, x.id))
            .OrderBy(x => x.sortOrder).ThenBy(x => x.displayName, StringComparer.OrdinalIgnoreCase).ToList();
        PlayerTitleDefinition title = Titles.FirstOrDefault(x =>
            ContainsId(user.unlockedTitleIds, x.id) && IdEquals(x.id, user.selectedTitleId));
        AchievementDefinition featured = unlockedAchievements.FirstOrDefault(x => IdEquals(x.id, user.featuredAchievementId));

        CompanionPublicProfileResponse response = new()
        {
            username = user.username,
            hasAvatar = !string.IsNullOrWhiteSpace(user.avatarFile),
            avatarUrl = BuildPublicAvatarUrl(user.username, user.avatarFile),
            selectedTitle = title?.displayName ?? string.Empty,
            featuredAchievement = BuildPublicAchievement(featured),
            totalPlays = attempts.Count(x => x.endReason != RunEndReason.Aborted),
            totalClears = attempts.Count(x => x.endReason == RunEndReason.Cleared),
            achievementsCollected = unlockedAchievements.Count,
            totalAchievements = Achievements.Count(),
            visibleAchievements = unlockedAchievements.Select(BuildPublicAchievement).ToList(),
            scoreSummary = new CompanionPublicScoreSummary
            {
                leaderboardScores = scores.Count,
                tracksWithScores = scores.Select(x => x.trackId).Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                globalRecordsHeld = bestScores.Count(x => x.rankPosition == 1),
                bestGlobalRank = bestScores.Where(x => x.rankPosition > 0).Select(x => x.rankPosition).DefaultIfEmpty(-1).Min()
            },
            bestScores = bestScores,
            uploadCount = uploads.Count,
            publicUploads = BuildPublicUploads(user.username, uploads)
        };
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    internal string SearchPublicProfiles(string query, out int statusCode)
    {
        string safeQuery = query?.Trim().ToUpperInvariant() ?? string.Empty;
        if (safeQuery.Length is < 1 or > 5 || safeQuery.Any(x => x is not (>= 'A' and <= 'Z') and not (>= '0' and <= '9')))
            return ErrorJson("q must contain 1-5 letters or numbers.", out statusCode, 400);

        List<CompanionUserRecord> users;
        lock (usersLock)
            users = userDatabase.users.Where(x => x != null && !string.IsNullOrEmpty(NormalizeUsername(x.username)) &&
                                                  x.username.Contains(safeQuery, StringComparison.OrdinalIgnoreCase))
                .GroupBy(x => x.username, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderByDescending(x => x.updatedAt, StringComparer.Ordinal).First())
                .OrderBy(x => x.username.StartsWith(safeQuery, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(x => x.username, StringComparer.OrdinalIgnoreCase).Take(25)
                .Select(CopyPublicProfileUser).ToList();

        CompanionPlayerSearchResponse response = new() { query = safeQuery };
        foreach (CompanionUserRecord user in users)
        {
            List<RunAttempt> attempts = AttemptsFor(user.deviceId);
            List<AchievementDefinition> unlocked = Achievements.Where(x => ContainsId(user.unlockedAchievementIds, x.id)).ToList();
            PlayerTitleDefinition title = Titles.FirstOrDefault(x =>
                ContainsId(user.unlockedTitleIds, x.id) && IdEquals(x.id, user.selectedTitleId));
            AchievementDefinition featured = unlocked.FirstOrDefault(x => IdEquals(x.id, user.featuredAchievementId));
            response.results.Add(new CompanionPlayerSearchResult
            {
                username = user.username,
                hasAvatar = !string.IsNullOrWhiteSpace(user.avatarFile),
                avatarUrl = BuildPublicAvatarUrl(user.username, user.avatarFile),
                selectedTitle = title?.displayName ?? string.Empty,
                featuredAchievement = BuildPublicAchievement(featured),
                totalPlays = attempts.Count(x => x.endReason != RunEndReason.Aborted),
                achievementsCollected = unlocked.Count,
                totalAchievements = Achievements.Count()
            });
        }
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    internal bool TryGetPublicProfileAvatarPng(string username, out byte[] png)
    {
        CompanionUserRecord user = GetPublicProfileUser(NormalizeUsername(username));
        if (user == null)
        {
            png = Array.Empty<byte>();
            return false;
        }
        return TryGetProfileAvatarPng(user.deviceId, out png);
    }

    private CompanionUserRecord GetPublicProfileUser(string username)
    {
        if (string.IsNullOrEmpty(username)) return null;
        lock (usersLock)
        {
            CompanionUserRecord user = userDatabase.users.Where(x => x != null && IdEquals(x.username, username))
                .OrderByDescending(x => x.updatedAt, StringComparer.Ordinal).FirstOrDefault();
            return CopyPublicProfileUser(user);
        }
    }

    private static CompanionUserRecord CopyPublicProfileUser(CompanionUserRecord user)
    {
        if (user == null) return null;
        return new CompanionUserRecord
        {
            profileId = user.profileId,
            deviceId = user.deviceId,
            isImportedUnbound = user.isImportedUnbound,
            username = user.username,
            avatarFile = user.avatarFile,
            selectedTitleId = user.selectedTitleId,
            featuredAchievementId = user.featuredAchievementId,
            unlockedTitleIds = user.unlockedTitleIds != null ? new List<string>(user.unlockedTitleIds) : new List<string>(),
            unlockedAchievementIds = user.unlockedAchievementIds != null ? new List<string>(user.unlockedAchievementIds) : new List<string>(),
            updatedAt = user.updatedAt
        };
    }

    private static string BuildPublicAvatarUrl(string username, string avatarFile)
    {
        if (string.IsNullOrWhiteSpace(avatarFile) || string.IsNullOrEmpty(NormalizeUsername(username))) return string.Empty;
        return "/api/profile/public-avatar?username=" + Uri.EscapeDataString(username);
    }

    private CompanionPublicAchievementInfo BuildPublicAchievement(AchievementDefinition definition)
    {
        if (ReferenceEquals(definition, null)) return null;
        return new CompanionPublicAchievementInfo
        {
            id = definition.id,
            displayName = definition.displayName,
            description = definition.description,
            iconUrl = BuildProfileIconUrl(definition)
        };
    }

    private List<CompanionPublicUploadInfo> BuildPublicUploads(string username, List<CompanionUploadRecord> uploads)
    {
        HashSet<string> publicTrackIds = new(GetSnapshot()?.tracks?.Where(x => x != null && x.isUserTrack && IdEquals(x.uploaderUsername, username))
            .Select(x => x.id) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return (uploads ?? new List<CompanionUploadRecord>()).Where(x => publicTrackIds.Contains(x.id))
            .Select(x => new CompanionPublicUploadInfo
            {
                id = x.id, title = x.title, artist = x.artist,
                availableDifficulties = x.availableDifficulties ?? Array.Empty<string>(),
                duration = x.duration, dateAdded = x.dateAdded, plays = x.plays, likes = x.likes
            }).ToList();
    }

    private string GetDefinitions(string deviceId, bool titles, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 404);
        RefreshUnlocks(user.deviceId);
        user = GetRegisteredUser(user.deviceId);
        IEnumerable<ProfileUnlockDefinition> definitions = titles ? Titles.Cast<ProfileUnlockDefinition>() : Achievements;
        List<string> unlocked = titles ? user.unlockedTitleIds : user.unlockedAchievementIds;
        string selected = titles ? user.selectedTitleId : user.featuredAchievementId;
        List<CompanionUnlockDefinitionInfo> items = definitions
            .Where(x => ContainsId(unlocked, x.id) || !x.hiddenUntilUnlocked)
            .OrderBy(x => x.sortOrder).ThenBy(x => x.displayName, StringComparer.OrdinalIgnoreCase)
            .Select(x => new CompanionUnlockDefinitionInfo
            {
                id = x.id, displayName = x.displayName, description = x.description, iconUrl = BuildProfileIconUrl(x),
                color = x is PlayerTitleDefinition title ? "#" + ColorUtility.ToHtmlStringRGB(title.color) : string.Empty,
                unlocked = ContainsId(unlocked, x.id), selected = IdEquals(selected, x.id), sortOrder = x.sortOrder
            }).ToList();
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionUnlockDefinitionsResponse { unlockedCount = unlocked?.Count ?? 0, totalCount = definitions.Count(), items = items });
    }

    internal string SelectProfileTitle(string body, out int statusCode) => SelectProfileUnlock(body, true, out statusCode);
    internal string SelectFeaturedAchievement(string body, out int statusCode) => SelectProfileUnlock(body, false, out statusCode);

    private string SelectProfileUnlock(string body, bool title, out int statusCode)
    {
        CompanionProfileSelectionRequest request;
        try { request = JsonUtility.FromJson<CompanionProfileSelectionRequest>(body ?? string.Empty); }
        catch { request = null; }
        CompanionUserRecord user = GetRegisteredUser(request?.deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 404);
        string id = request?.id?.Trim() ?? string.Empty;
        List<string> unlocked = title ? user.unlockedTitleIds : user.unlockedAchievementIds;
        bool exists = title ? Titles.Any(x => IdEquals(x.id, id)) : Achievements.Any(x => IdEquals(x.id, id));
        if (!string.IsNullOrEmpty(id) && (!exists || !ContainsId(unlocked, id)))
            return ErrorJson(title ? "Only an unlocked title can be selected." : "Only an unlocked achievement can be featured.", out statusCode, 400);
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.First(x => x.deviceId == user.deviceId);
            if (title) stored.selectedTitleId = id; else stored.featuredAchievementId = id;
            stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            SaveUsersLocked();
        }
        statusCode = 200;
        return GetProfile(user.deviceId, out statusCode);
    }

    private int CountCustomAnimationSkins(string deviceId)
    {
        lock (animationCatalogLock) return animationCatalog.Count(x => x.ownerDeviceId == deviceId);
    }

    private int CountCustomAnimationStates(string deviceId)
    {
        lock (animationCatalogLock) return animationCatalog.Where(x => x.ownerDeviceId == deviceId).Sum(x => x.states.Count);
    }

    private static bool IdEquals(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static bool ContainsId(IEnumerable<string> values, string id) => !string.IsNullOrWhiteSpace(id) && values?.Any(x => IdEquals(x, id)) == true;
}
