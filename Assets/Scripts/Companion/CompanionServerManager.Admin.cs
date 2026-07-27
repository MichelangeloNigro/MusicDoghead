using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

public sealed partial class CompanionServerManager
{
    private const string AdminUsername = "MICHE";

    [Header("Companion Admin")]
    [Tooltip("Password for the MICHE-only companion admin page. Leave empty to disable admin login.")]
    [SerializeField] private string adminPassword = string.Empty;
    [Tooltip("Lifetime of an authenticated browser admin session. Tokens live only in server memory.")]
    [SerializeField, Range(1, 1440)] private int adminSessionMinutes = 30;

    private readonly object adminSessionsLock = new();
    private readonly Dictionary<string, AdminSession> adminSessions = new(StringComparer.Ordinal);

    private sealed class AdminSession
    {
        public string token = string.Empty;
        public string deviceId = string.Empty;
        public string username = AdminUsername;
        public DateTime expiresUtc;
    }

    internal string AdminLogin(string body, out int statusCode)
    {
        if (string.IsNullOrEmpty(adminPassword))
            return ErrorJson("Admin login is disabled on this arcade.", out statusCode, 503);

        CompanionAdminLoginRequest request;
        try { request = JsonUtility.FromJson<CompanionAdminLoginRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        string username = NormalizeUsername(request?.username);
        CompanionUserRecord user = FindAdminUser(username, deviceId);
        bool correctUser = user != null && string.Equals(username, AdminUsername, StringComparison.OrdinalIgnoreCase);
        bool correctPassword = SecurePasswordEquals(request?.password, adminPassword);
        if (!correctUser || !correctPassword)
            return ErrorJson("Invalid admin credentials.", out statusCode, 401);

        int minutes = Math.Clamp(adminSessionMinutes, 1, 1440);
        AdminSession session = new()
        {
            token = CreateAdminToken(),
            deviceId = user.deviceId,
            expiresUtc = DateTime.UtcNow.AddMinutes(minutes)
        };
        lock (adminSessionsLock)
        {
            RemoveExpiredAdminSessionsLocked();
            foreach (string oldToken in adminSessions.Where(x => x.Value.deviceId == user.deviceId).Select(x => x.Key).ToArray())
                adminSessions.Remove(oldToken);
            adminSessions[session.token] = session;
        }
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionAdminSessionResponse
        {
            token = session.token,
            expiresAtUtc = session.expiresUtc.ToString("O", CultureInfo.InvariantCulture),
            sessionMinutes = minutes,
            message = "Admin session started."
        });
    }

    internal bool ValidateAdminToken(string token, out string username)
    {
        username = string.Empty;
        string candidate = token?.Trim() ?? string.Empty;
        if (candidate.Length == 0) return false;
        lock (adminSessionsLock)
        {
            RemoveExpiredAdminSessionsLocked();
            if (!adminSessions.TryGetValue(candidate, out AdminSession session)) return false;
            CompanionUserRecord user = FindAdminUser(session.username, session.deviceId);
            if (user == null)
            {
                adminSessions.Remove(candidate);
                return false;
            }
            username = session.username;
            return true;
        }
    }

    internal string AdminLogout(string token, out int statusCode)
    {
        lock (adminSessionsLock)
            adminSessions.Remove(token?.Trim() ?? string.Empty);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = "Admin session ended." });
    }

    internal string HandleAdminRequest(string method, string path, string body, Func<string, string> query,
        string adminUsername, out int statusCode)
    {
        if (method == "GET" && path == "/api/admin/status")
        {
            statusCode = 200;
            return JsonUtility.ToJson(new CompanionAdminSessionResponse
            {
                token = string.Empty,
                sessionMinutes = Math.Clamp(adminSessionMinutes, 1, 1440),
                message = "Admin session is active."
            });
        }
        if (method == "GET" && path == "/api/admin/users") return GetAdminUsers(out statusCode);
        if (method == "GET" && path == "/api/admin/user") return GetAdminUser(query("username"), out statusCode);
        if (method == "GET" && path == "/api/admin/user/metrics") return GetAdminUserMetrics(query("username"), out statusCode);
        if (method == "GET" && path == "/api/admin/user/runs") return GetAdminUserRuns(query("username"), out statusCode);
        if (method == "GET" && path == "/api/admin/user/uploads") return GetAdminUploads(query("username"), out statusCode);
        if (method == "GET" && path == "/api/admin/user/animations") return GetAdminAnimations(query("username"), out statusCode);
        if (method == "GET" && path == "/api/admin/user/unlocks") return GetAdminUserUnlocks(query("username"), out statusCode);
        if (method == "GET" && path == "/api/admin/uploads") return GetAdminUploads(string.Empty, out statusCode);
        if (method == "GET" && path == "/api/admin/tracks") return GetAdminTracks(out statusCode);
        if (method == "GET" && path == "/api/admin/animations") return GetAdminAnimations(string.Empty, out statusCode);
        if (method == "GET" && path == "/api/admin/avatars") return GetAdminAvatars(out statusCode);
        if (method == "GET" && path == "/api/admin/weekly") return GetAdminWeekly(out statusCode);
        if (method == "GET" && path == "/api/admin/definitions") return GetAdminDefinitions(out statusCode);
        if (method == "GET" && path == "/api/admin/notifications") return GetAdminNotifications(out statusCode);

        if (method == "POST" && path == "/api/admin/notifications/broadcast")
            return BroadcastAdminNotification(body, adminUsername, out statusCode);
        if (method == "POST" && path == "/api/admin/notifications/delete")
            return DeleteAdminAnnouncement(body, out statusCode);

        if (method != "POST") return ErrorJson("Admin endpoint not found.", out statusCode, 404);
        CompanionAdminActionRequest request;
        try { request = JsonUtility.FromJson<CompanionAdminActionRequest>(body ?? string.Empty) ?? new CompanionAdminActionRequest(); }
        catch { request = new CompanionAdminActionRequest(); }

        return path switch
        {
            "/api/admin/user/recalculate-unlocks" => AdminRecalculateUser(request.username, out statusCode),
            "/api/admin/user/rebuild-metrics" => AdminRecalculateUser(request.username, out statusCode),
            "/api/admin/user/clear-title" => AdminClearUserSelection(request.username, "title", out statusCode),
            "/api/admin/user/clear-featured-achievement" => AdminClearUserSelection(request.username, "achievement", out statusCode),
            "/api/admin/user/clear-invalid-title" => AdminClearInvalidUserSelection(request.username, true, out statusCode),
            "/api/admin/user/clear-invalid-featured-achievement" => AdminClearInvalidUserSelection(request.username, false, out statusCode),
            "/api/admin/user/grant-title" => AdminSetUserUnlock(request, true, true, out statusCode),
            "/api/admin/user/revoke-title" => AdminSetUserUnlock(request, true, false, out statusCode),
            "/api/admin/user/grant-achievement" => AdminSetUserUnlock(request, false, true, out statusCode),
            "/api/admin/user/revoke-achievement" => AdminSetUserUnlock(request, false, false, out statusCode),
            "/api/admin/user/clear-skin" => AdminClearUserSelection(request.username, "skin", out statusCode),
            "/api/admin/user/select-skin" => AdminSelectUserSkin(request, out statusCode),
            "/api/admin/user/reset-avatar" => AdminResetAvatar(request, out statusCode),
            "/api/admin/user/delete-animation-state" => AdminDeleteAnimationState(request, out statusCode),
            "/api/admin/upload/delete" => AdminDeleteUpload(request, out statusCode),
            "/api/admin/rescan-tracks" => AdminRescanTracks(out statusCode),
            "/api/admin/rescan-animations" => AdminRescanAnimations(out statusCode),
            "/api/admin/track/select" => AdminSelectTrack(request, out statusCode),
            "/api/admin/weekly/set" => AdminSetWeekly(request, adminUsername, out statusCode),
            "/api/admin/weekly/archive" => AdminArchiveWeekly(request, out statusCode),
            "/api/admin/recalculate-unlocks" => AdminRecalculateAll(out statusCode),
            "/api/admin/clear-invalid-selections" => AdminClearInvalidSelections(out statusCode),
            _ => ErrorJson("Admin endpoint not found.", out statusCode, 404)
        };
    }

    private string GetAdminUsers(out int statusCode)
    {
        List<CompanionUserRecord> users = SnapshotUsers();
        CompanionAdminUsersResponse response = new();
        response.users.AddRange(users.OrderBy(x => x.username, StringComparer.OrdinalIgnoreCase).Select(BuildAdminUserSummary));
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private string GetAdminUser(string username, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionAdminUserResponse { user = BuildAdminUserSummary(user) });
    }

    private string GetAdminUserRuns(string username, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionAdminRunsResponse { username = user.username, attempts = AttemptsFor(user.deviceId).Select(BuildAdminRunInfo).ToList() });
    }

    private string GetAdminUserMetrics(string username, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        List<RunAttempt> attempts = AttemptsFor(user.deviceId);
        List<CompanionScoreRecord> scores = BuildScores(user.username);
        CompanionAdminMetricsResponse response = new() { username = user.username };
        foreach (UnlockProfileMetric metric in Enum.GetValues(typeof(UnlockProfileMetric)))
            response.profileMetrics.Add(new CompanionAdminMetricValue { name = metric.ToString(), value = ProfileMetricValue(metric, user, attempts) });

        CompanionAdminRunMetrics aggregate = response.aggregateRunMetrics;
        aggregate.attemptCount = attempts.Count;
        aggregate.totalScore = attempts.Sum(x => (long)x.score);
        aggregate.bestScore = attempts.Select(x => x.score).DefaultIfEmpty().Max();
        aggregate.averageScore = attempts.Count == 0 ? 0 : attempts.Average(x => (double)x.score);
        aggregate.totalPerfects = attempts.Sum(x => (long)x.perfectCount);
        aggregate.totalGoods = attempts.Sum(x => (long)x.goodCount);
        aggregate.totalBads = attempts.Sum(x => (long)x.badCount);
        aggregate.totalMisses = attempts.Sum(x => (long)x.missCount);
        aggregate.bestCombo = attempts.Select(x => x.maxCombo).DefaultIfEmpty().Max();
        aggregate.averageCombo = attempts.Count == 0 ? 0 : attempts.Average(x => (double)x.maxCombo);
        aggregate.averageProgress = attempts.Count == 0 ? 0 : attempts.Average(x => (double)x.progressNormalized);
        aggregate.highestProgressOnFailedRun = attempts.Where(x => x.endReason == RunEndReason.Failed)
            .Select(x => (double)x.progressNormalized).DefaultIfEmpty().Max();
        aggregate.totalPlayTimeSeconds = attempts.Sum(AttemptDurationSeconds);
        aggregate.bestGlobalRank = scores.Count == 0 ? -1 : scores.Where(x => x.rankPosition > 0).Select(x => x.rankPosition).DefaultIfEmpty(-1).Min();
        aggregate.personalBestCount = scores.Select(x => x.trackId + "|" + x.difficulty).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        aggregate.globalRecordsHeld = scores.Count(x => x.rankPosition == 1);
        aggregate.weeklyChallengesPlayed = attempts.Count(x => x.wasWeeklyChallenge);
        aggregate.weeklyChallengesCleared = attempts.Count(x => x.wasWeeklyChallenge && x.endReason == RunEndReason.Cleared);
        WeeklyChallenge weekly = GetActiveWeeklyChallenge();
        if (weekly != null)
        {
            List<CompanionWeeklyLeaderboardEntry> rows = BuildWeeklyLeaderboardRows(weekly, "best");
            CompanionWeeklyLeaderboardEntry own = rows.FirstOrDefault(x => IdEquals(x.profile?.username, user.username));
            aggregate.currentWeeklyRank = own?.rank ?? -1;
            aggregate.currentWeeklyBestScore = own?.score ?? 0;
        }

        response.byDifficulty = BuildMetricBreakdowns(attempts.GroupBy(x => string.IsNullOrWhiteSpace(x.difficulty) ? "unknown" : x.difficulty));
        response.byEndReason = BuildMetricBreakdowns(attempts.GroupBy(x => x.endReason.ToString()));
        response.topTracks = BuildMetricBreakdowns(attempts.GroupBy(x => string.IsNullOrWhiteSpace(x.trackTitle) ? x.trackId : x.trackTitle))
            .OrderByDescending(x => x.attempts).Take(20).ToList();
        response.bestScoreByDifficulty = attempts.GroupBy(x => string.IsNullOrWhiteSpace(x.difficulty) ? "unknown" : x.difficulty)
            .Select(x => new CompanionAdminMetricValue { name = x.Key, value = x.Max(y => y.score) }).ToList();
        response.bestScoreByTrack = response.topTracks.OrderByDescending(x => x.bestScore).ToList();
        response.recentActivity = attempts.Take(20).Select(BuildAdminRunInfo).ToList();
        response.achievements = Achievements.OrderBy(x => x.sortOrder).ThenBy(x => x.displayName).Select(x => BuildDefinitionDebug(x, user, attempts)).ToList();
        response.titles = Titles.OrderBy(x => x.sortOrder).ThenBy(x => x.displayName).Select(x => BuildDefinitionDebug(x, user, attempts)).ToList();
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private static List<CompanionAdminMetricBreakdown> BuildMetricBreakdowns(IEnumerable<IGrouping<string, RunAttempt>> groups)
    {
        return groups.Select(group =>
        {
            List<RunAttempt> rows = group.ToList();
            return new CompanionAdminMetricBreakdown
            {
                key = group.Key,
                attempts = rows.Count,
                clears = rows.Count(x => x.endReason == RunEndReason.Cleared),
                fails = rows.Count(x => x.endReason == RunEndReason.Failed),
                quits = rows.Count(x => x.endReason == RunEndReason.Quit),
                aborted = rows.Count(x => x.endReason == RunEndReason.Aborted),
                totalScore = rows.Sum(x => (long)x.score),
                bestScore = rows.Select(x => x.score).DefaultIfEmpty().Max(),
                averageScore = rows.Count == 0 ? 0 : rows.Average(x => (double)x.score),
                averageProgress = rows.Count == 0 ? 0 : rows.Average(x => (double)x.progressNormalized)
            };
        }).OrderBy(x => x.key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private CompanionAdminDefinitionDebug BuildDefinitionDebug(ProfileUnlockDefinition definition, CompanionUserRecord user, List<RunAttempt> attempts)
    {
        bool isTitle = definition is PlayerTitleDefinition;
        bool unlocked = user != null && ContainsId(isTitle ? user.unlockedTitleIds : user.unlockedAchievementIds, definition.id);
        UnlockConditionGroup group = definition.unlockConditionGroup ?? new UnlockConditionGroup();
        CompanionAdminDefinitionDebug result = new()
        {
            kind = isTitle ? "Title" : "Achievement",
            id = definition.id,
            displayName = definition.displayName,
            description = definition.description,
            iconAssigned = HasProfileIcon(definition),
            hiddenUntilUnlocked = definition.hiddenUntilUnlocked,
            evaluated = user != null,
            sortOrder = definition.sortOrder,
            matchMode = group?.matchMode.ToString() ?? UnlockMatchMode.All.ToString(),
            unlocked = unlocked,
            conditionPassed = user != null && Evaluate(group, user, attempts ?? new List<RunAttempt>())
        };
        foreach (UnlockRequirement requirement in group?.requirements?.Where(x => x != null) ?? Enumerable.Empty<UnlockRequirement>())
            result.requirements.Add(BuildRequirementDebug(requirement, user, attempts ?? new List<RunAttempt>()));
        result.conditionSummary = result.requirements.Count == 0 ? "No requirements" :
            string.Join(group.matchMode == UnlockMatchMode.Any ? " OR " : " AND ", result.requirements.Select(x => x.summary));
        return result;
    }

    private CompanionAdminRequirementDebug BuildRequirementDebug(UnlockRequirement requirement, CompanionUserRecord user, List<RunAttempt> attempts)
    {
        double actual = ComputeRequirementValue(requirement, user, attempts);
        string metric = requirement.conditionType switch
        {
            UnlockConditionType.ProfileMetric => requirement.profileMetric.ToString(),
            UnlockConditionType.RecordMetric => requirement.recordMetric.ToString(),
            UnlockConditionType.RunCount => "Run count",
            _ => requirement.metric.ToString()
        };
        bool passed = user != null && Evaluate(requirement, user, attempts);
        return new CompanionAdminRequirementDebug
        {
            conditionType = requirement.conditionType.ToString(), metric = metric,
            aggregation = requirement.conditionType == UnlockConditionType.AggregateRunMetric ? requirement.aggregation.ToString() : string.Empty,
            comparison = requirement.comparison.ToString(), currentValue = actual, expectedValue = requirement.value, passed = passed,
            trackId = requirement.trackId, difficulty = requirement.difficulty, endReason = requirement.endReason.ToString(),
            minProgress = requirement.minProgressNormalized, maxProgress = requirement.maxProgressNormalized,
            weeklyOnly = requirement.weeklyOnly,
            summary = metric + " " + requirement.comparison + " " + requirement.value.ToString("0.###", CultureInfo.InvariantCulture) +
                      " (current " + actual.ToString("0.###", CultureInfo.InvariantCulture) + ", " + (passed ? "PASS" : "FAIL") + ")"
        };
    }

    private double ComputeRequirementValue(UnlockRequirement requirement, CompanionUserRecord user, List<RunAttempt> attempts)
    {
        if (user == null) return 0;
        if (requirement.conditionType == UnlockConditionType.ProfileMetric) return ProfileMetricValue(requirement.profileMetric, user, attempts);
        if (requirement.conditionType == UnlockConditionType.RecordMetric) return RecordMetricValue(requirement, user);
        List<RunAttempt> filtered = attempts.Where(x => MatchesRun(x, requirement)).ToList();
        if (requirement.conditionType == UnlockConditionType.RunCount) return filtered.Count;
        if (filtered.Count == 0) return 0;
        List<double> values = filtered.Select(x => RunMetricValue(x, requirement.metric)).ToList();
        if (requirement.conditionType == UnlockConditionType.RunMetric)
        {
            List<double> passing = values.Where(x => Compare(x, requirement.comparison, requirement.value)).ToList();
            if (passing.Count > 0) return passing[0];
            return requirement.comparison is UnlockComparison.AtMost or UnlockComparison.LessThan ? values.Min() : values.Max();
        }
        return requirement.aggregation switch
        {
            UnlockAggregation.Count => filtered.Count,
            UnlockAggregation.Max => values.Max(),
            UnlockAggregation.Min => values.Min(),
            UnlockAggregation.Average => values.Average(),
            _ => values.Sum()
        };
    }

    private string GetAdminUploads(string username, out int statusCode)
    {
        CompanionUserRecord user = string.IsNullOrWhiteSpace(username) ? null : FindUserByUsername(username);
        if (!string.IsNullOrWhiteSpace(username) && user == null) return ErrorJson("User not found.", out statusCode, 404);
        CompanionAdminUploadsResponse response = new() { uploads = ScanAdminUploads(user) };
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private List<CompanionAdminUploadInfo> ScanAdminUploads(CompanionUserRecord filter)
    {
        List<CompanionAdminUploadInfo> results = new();
        if (!Directory.Exists(userTracksRoot)) return results;
        string root = SafeRoot(userTracksRoot);
        try
        {
            foreach (string folder in Directory.GetDirectories(root))
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 || !IsInsideRoot(folder, root)) continue;
                string metadataPath = FindFile(folder, "metadata.json");
                UserTrackUploadMetadata metadata = null;
                try { if (!string.IsNullOrEmpty(metadataPath)) metadata = JsonUtility.FromJson<UserTrackUploadMetadata>(File.ReadAllText(metadataPath)); }
                catch { }
                string ownerDevice = NormalizeDeviceId(metadata?.uploaderDeviceId);
                string ownerName = NormalizeUsername(metadata?.uploaderUsername);
                if (filter != null && ownerDevice != filter.deviceId && !IdEquals(ownerName, filter.username)) continue;
                string id = string.IsNullOrWhiteSpace(metadata?.id) ? Path.GetFileName(folder) : metadata.id.Trim();
                string[] difficulties = new[] { "easy", "medium", "hard" }
                    .Where(x => !string.IsNullOrEmpty(FindFile(folder, "chart_" + x + ".json"))).ToArray();
                bool audio = !string.IsNullOrEmpty(FindFile(folder, "song.mp3"));
                bool chart = difficulties.Length > 0;
                CompanionTrackStatsRecord stats = GetTrackStats(id);
                string generation = metadata?.generationStatus?.Trim() ?? string.Empty;
                if (generation.Length == 0) generation = audio && chart ? "ready" : "incomplete";
                results.Add(new CompanionAdminUploadInfo
                {
                    id = id, title = string.IsNullOrWhiteSpace(metadata?.title) ? Path.GetFileName(folder) : metadata.title.Trim(),
                    artist = metadata?.artist?.Trim() ?? string.Empty, uploaderUsername = ownerName,
                    uploaderDeviceId = ownerDevice, sourceType = metadata?.sourceType?.Trim() ?? string.Empty,
                    sourceUrl = metadata?.sourceUrl?.Trim() ?? string.Empty,
                    availableDifficulties = metadata?.availableDifficulties?.Length > 0 ? metadata.availableDifficulties : difficulties,
                    uploadDate = metadata?.dateAdded?.Trim() ?? Directory.GetCreationTimeUtc(folder).ToString("O", CultureInfo.InvariantCulture),
                    plays = stats?.totalTimesPlayed ?? 0, likes = stats?.likesTotal ?? 0,
                    generationStatus = generation, generationError = metadata?.generationError?.Trim() ?? string.Empty,
                    audioAvailable = audio, chartAvailable = chart, filesAvailable = audio && chart
                });
            }
        }
        catch (Exception ex) { QueueLog("Admin upload scan failed: " + ex.Message); }
        return results.OrderByDescending(x => x.uploadDate, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private string GetAdminAnimations(string username, out int statusCode)
    {
        CompanionUserRecord filter = string.IsNullOrWhiteSpace(username) ? null : FindUserByUsername(username);
        if (!string.IsNullOrWhiteSpace(username) && filter == null) return ErrorJson("User not found.", out statusCode, 404);
        CompanionAdminAnimationsResponse response = new();
        Dictionary<string, CompanionUserRecord> owners = SnapshotUsers().ToDictionary(x => x.deviceId, StringComparer.Ordinal);
        lock (animationCatalogLock)
        {
            foreach (AnimationSkinRuntime skin in animationCatalog.Where(x => filter == null || x.ownerDeviceId == filter.deviceId || x.isPublic))
            {
                owners.TryGetValue(skin.ownerDeviceId, out CompanionUserRecord owner);
                CompanionAdminAnimationInfo item = new()
                {
                    skinId = skin.id, displayName = skin.displayName,
                    ownerUsername = skin.isPublic ? "Built-in" : owner?.username ?? "Unknown",
                    ownerDeviceId = skin.ownerDeviceId, isPublic = skin.isPublic, fps = skin.fps,
                    isDefault = IdEquals(skin.id, defaultAnimationSkinId), isReadOnly = skin.isPublic,
                    selected = filter != null ? IdEquals(filter.selectedSkinId, skin.id) : owners.Values.Any(x => IdEquals(x.selectedSkinId, skin.id))
                };
                foreach (AnimationStateRuntime state in skin.states)
                    item.states.Add(new CompanionAdminAnimationStateInfo { state = state.id, label = AnimationStateLabel(state.id), frameCount = state.frames.Length });
                response.skins.Add(item);
            }
        }
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private string GetAdminUserUnlocks(string username, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        List<RunAttempt> attempts = AttemptsFor(user.deviceId);
        CompanionAdminUnlocksResponse response = new()
        {
            username = user.username, selectedTitleId = user.selectedTitleId, featuredAchievementId = user.featuredAchievementId,
            titles = Titles.OrderBy(x => x.sortOrder).ThenBy(x => x.displayName).Select(x => BuildDefinitionDebug(x, user, attempts)).ToList(),
            achievements = Achievements.OrderBy(x => x.sortOrder).ThenBy(x => x.displayName).Select(x => BuildDefinitionDebug(x, user, attempts)).ToList()
        };
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private string GetAdminTracks(out int statusCode)
    {
        CompanionAdminTracksResponse response = new();
        foreach (CompanionTrackInfo track in GetSnapshot()?.tracks ?? new List<CompanionTrackInfo>())
        {
            CompanionTrackStatsRecord stats = GetTrackStats(track.id);
            response.tracks.Add(new CompanionAdminTrackInfo
            {
                id = track.id, title = track.title, artist = track.artist, sourceType = track.sourceType,
                sourceUrl = track.sourceUrl, isUserTrack = track.isUserTrack, uploaderUsername = track.uploaderUsername,
                availableDifficulties = track.availableDifficulties ?? Array.Empty<string>(), likes = stats?.likesTotal ?? track.likesTotal,
                plays = stats?.totalTimesPlayed ?? track.totalTimesPlayed, downloadAllowed = track.allowCompanionDownload,
                audioAvailable = track.audioAvailable, filesAvailable = track.audioAvailable && (track.availableDifficulties?.Length ?? 0) > 0
            });
        }
        response.tracks = response.tracks.OrderBy(x => x.title, StringComparer.OrdinalIgnoreCase).ToList();
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private string GetAdminAvatars(out int statusCode)
    {
        CompanionAdminAvatarsResponse response = new();
        response.users.AddRange(SnapshotUsers().Where(x => !string.IsNullOrWhiteSpace(x.avatarFile)).Select(BuildAdminUserSummary));
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private string GetAdminWeekly(out int statusCode)
    {
        CompanionAdminWeeklyResponse response = new();
        lock (weeklyChallengeLock)
        {
            response.current = CopyWeeklyChallenge(weeklyChallengeDatabase.activeChallenge);
            response.archived = weeklyChallengeDatabase.archivedChallenges.Select(CopyWeeklyChallenge).ToList();
        }
        CompanionAdminTracksResponse tracks = BuildAdminTracksResponse();
        response.tracks = tracks.tracks.Where(x => x.filesAvailable).ToList();
        if (response.current != null) response.leaderboard = BuildWeeklyLeaderboardRows(response.current, "best");
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private CompanionAdminTracksResponse BuildAdminTracksResponse()
    {
        CompanionAdminTracksResponse response = new();
        foreach (CompanionTrackInfo track in GetSnapshot()?.tracks ?? new List<CompanionTrackInfo>())
            response.tracks.Add(new CompanionAdminTrackInfo
            {
                id = track.id, title = track.title, artist = track.artist, sourceType = track.sourceType,
                sourceUrl = track.sourceUrl, isUserTrack = track.isUserTrack, uploaderUsername = track.uploaderUsername,
                availableDifficulties = track.availableDifficulties ?? Array.Empty<string>(), likes = track.likesTotal,
                plays = track.totalTimesPlayed, downloadAllowed = track.allowCompanionDownload,
                audioAvailable = track.audioAvailable, filesAvailable = track.audioAvailable && (track.availableDifficulties?.Length ?? 0) > 0
            });
        return response;
    }

    private string GetAdminDefinitions(out int statusCode)
    {
        IEnumerable<PlayerTitleDefinition> adminTitles = (playerTitleDefinitions ?? Array.Empty<PlayerTitleDefinition>())
            .Concat(Titles).Where(x => x is not null)
            .GroupBy(x => x.id ?? string.Empty, StringComparer.OrdinalIgnoreCase).Select(x => x.First());
        IEnumerable<AchievementDefinition> adminAchievements = (achievementDefinitions ?? Array.Empty<AchievementDefinition>())
            .Concat(Achievements).Where(x => x is not null)
            .GroupBy(x => x.id ?? string.Empty, StringComparer.OrdinalIgnoreCase).Select(x => x.First());
        CompanionAdminDefinitionsResponse response = new()
        {
            titles = adminTitles.OrderBy(x => x.sortOrder).ThenBy(x => x.displayName).Select(x => BuildDefinitionDebug(x, null, null)).ToList(),
            achievements = adminAchievements.OrderBy(x => x.sortOrder).ThenBy(x => x.displayName).Select(x => BuildDefinitionDebug(x, null, null)).ToList()
        };
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    private string AdminRecalculateUser(string username, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        RefreshUnlocks(user.deviceId);
        statusCode = 200;
        return SuccessAdminJson("Unlocks and metrics recalculated for " + user.username + ".");
    }

    private string AdminClearUserSelection(string username, string selection, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.FirstOrDefault(x => x.deviceId == user.deviceId);
            if (stored == null) return ErrorJson("User not found.", out statusCode, 404);
            if (selection == "title") stored.selectedTitleId = string.Empty;
            else if (selection == "achievement") stored.featuredAchievementId = string.Empty;
            else if (selection == "skin") stored.selectedSkinId = string.Empty;
            stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            SaveUsersLocked();
        }
        statusCode = 200;
        return SuccessAdminJson("Selection cleared.");
    }

    private string AdminSetUserUnlock(CompanionAdminActionRequest request, bool title, bool grant, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(request?.username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);

        string requestedId = request?.definitionId?.Trim() ?? string.Empty;
        ProfileUnlockDefinition definition = title
            ? Titles.FirstOrDefault(x => IdEquals(x.id, requestedId))
            : Achievements.FirstOrDefault(x => IdEquals(x.id, requestedId));
        if (ReferenceEquals(definition, null) || string.IsNullOrWhiteSpace(definition.id))
            return ErrorJson(title ? "Title definition not found." : "Achievement definition not found.", out statusCode, 404);

        bool changed = false;
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.FirstOrDefault(x => x.deviceId == user.deviceId);
            if (stored == null) return ErrorJson("User not found.", out statusCode, 404);
            stored.unlockedTitleIds ??= new List<string>();
            stored.unlockedAchievementIds ??= new List<string>();
            List<string> unlocked = title ? stored.unlockedTitleIds : stored.unlockedAchievementIds;

            if (grant)
            {
                if (!ContainsId(unlocked, definition.id))
                {
                    unlocked.Add(definition.id);
                    changed = true;
                }
            }
            else
            {
                changed = unlocked.RemoveAll(x => IdEquals(x, definition.id)) > 0;
                if (title && IdEquals(stored.selectedTitleId, definition.id))
                {
                    stored.selectedTitleId = string.Empty;
                    changed = true;
                }
                if (!title && IdEquals(stored.featuredAchievementId, definition.id))
                {
                    stored.featuredAchievementId = string.Empty;
                    changed = true;
                }
            }

            if (changed)
            {
                stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                SaveUsersLocked();
            }
        }

        statusCode = 200;
        string kind = title ? "title" : "achievement";
        string displayName = string.IsNullOrWhiteSpace(definition.displayName) ? definition.id : definition.displayName;
        return SuccessAdminJson(changed
            ? displayName + " " + kind + " " + (grant ? "granted to " : "revoked from ") + user.username + "."
            : displayName + " " + kind + " was already " + (grant ? "granted to " : "not granted to ") + user.username + ".");
    }

    private string AdminClearInvalidUserSelection(string username, bool title, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        bool changed = false;
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.First(x => x.deviceId == user.deviceId);
            stored.unlockedTitleIds ??= new List<string>();
            stored.unlockedAchievementIds ??= new List<string>();
            if (title && !string.IsNullOrWhiteSpace(stored.selectedTitleId) &&
                (!ContainsId(stored.unlockedTitleIds, stored.selectedTitleId) || Titles.All(x => !IdEquals(x.id, stored.selectedTitleId))))
            { stored.selectedTitleId = string.Empty; changed = true; }
            if (!title && !string.IsNullOrWhiteSpace(stored.featuredAchievementId) &&
                (!ContainsId(stored.unlockedAchievementIds, stored.featuredAchievementId) || Achievements.All(x => !IdEquals(x.id, stored.featuredAchievementId))))
            { stored.featuredAchievementId = string.Empty; changed = true; }
            if (changed)
            {
                stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                SaveUsersLocked();
            }
        }
        statusCode = 200;
        return SuccessAdminJson(changed ? "Invalid selection cleared." : "The current selection is already valid.");
    }

    private string AdminResetAvatar(CompanionAdminActionRequest request, out int statusCode)
    {
        if (!request.confirm) return ErrorJson("Avatar reset requires confirmation.", out statusCode, 400);
        CompanionUserRecord user = FindUserByUsername(request.username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        string root = GetProfileDeviceRoot(user.deviceId);
        string path = string.IsNullOrEmpty(root) ? string.Empty : Path.GetFullPath(Path.Combine(root, "avatar.png"));
        try
        {
            if (!string.IsNullOrEmpty(root) && Directory.Exists(root) && (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                return ErrorJson("Unsafe avatar path.", out statusCode, 400);
            if (!string.IsNullOrEmpty(path) && IsInsideRoot(path, root) && File.Exists(path)) File.Delete(path);
            lock (usersLock)
            {
                CompanionUserRecord stored = userDatabase.users.First(x => x.deviceId == user.deviceId);
                stored.avatarFile = string.Empty;
                stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                SaveUsersLocked();
            }
        }
        catch (Exception ex)
        {
            QueueLog("Admin avatar reset failed: " + ex.Message);
            return ErrorJson("The avatar could not be reset.", out statusCode, 500);
        }
        statusCode = 200;
        return SuccessAdminJson("Avatar reset.");
    }

    private string AdminSelectUserSkin(CompanionAdminActionRequest request, out int statusCode)
    {
        CompanionUserRecord user = FindUserByUsername(request.username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        AnimationSkinRuntime skin = FindAccessibleSkin(user.deviceId, request.skinId);
        if (skin == null) return ErrorJson("That animation skin is not available to this user.", out statusCode, 404);
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.First(x => x.deviceId == user.deviceId);
            stored.selectedSkinId = skin.id;
            stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            SaveUsersLocked();
        }
        statusCode = 200;
        return SuccessAdminJson("Selected animation skin updated.");
    }

    private string AdminDeleteUpload(CompanionAdminActionRequest request, out int statusCode)
    {
        if (!request.confirm) return ErrorJson("Upload deletion requires confirmation.", out statusCode, 400);
        string trackId = request.trackId?.Trim() ?? string.Empty;
        if (trackId.Length == 0) return ErrorJson("trackId is required.", out statusCode, 400);
        string root = SafeRoot(userTracksRoot);
        string target = FindAdminUploadFolder(trackId);
        if (string.IsNullOrEmpty(target)) return ErrorJson("Upload not found.", out statusCode, 404);
        try
        {
            target = Path.GetFullPath(target);
            if (!IsInsideRoot(target, root) || target == root || (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                return ErrorJson("Unsafe upload path.", out statusCode, 400);
            Directory.Delete(target, true);
            lock (statsLock)
            {
                trackStatsDatabase.tracks.RemoveAll(x => IdEquals(x.trackId, trackId));
                SaveTrackStatsLocked();
            }
            mainThreadActions.Enqueue(() => flow?.RefreshCompanionUserTracks());
        }
        catch (Exception ex)
        {
            QueueLog("Admin upload deletion failed: " + ex.Message);
            return ErrorJson("The upload could not be deleted.", out statusCode, 500);
        }
        statusCode = 200;
        return SuccessAdminJson("Uploaded track deleted.");
    }

    private string AdminDeleteAnimationState(CompanionAdminActionRequest request, out int statusCode)
    {
        if (!request.confirm) return ErrorJson("Animation state deletion requires confirmation.", out statusCode, 400);
        CompanionUserRecord user = FindUserByUsername(request.username);
        if (user == null) return ErrorJson("User not found.", out statusCode, 404);
        string skinId = SanitizeIdentifier(request.skinId, 48);
        string stateId = SanitizeIdentifier(request.state, 48);
        if (skinId.Length == 0 || stateId.Length == 0 || !IsKnownAnimationState(stateId))
            return ErrorJson("Choose a valid private skin and animation state.", out statusCode, 400);
        if (IsProtectedSystemSkinId(skinId))
            return ErrorJson("System/default animation skins are read-only and cannot be deleted.", out statusCode, 403);
        string deviceRoot = GetProfileDeviceRoot(user.deviceId);
        string skinsRoot = SafeRoot(Path.Combine(deviceRoot, "skins"));
        string skinRoot = SafeRoot(Path.Combine(skinsRoot, skinId));
        string stateRoot = Path.GetFullPath(Path.Combine(skinRoot, stateId));
        try
        {
            CompanionSkinMetadata metadata = ReadSkinMetadata(skinRoot);
            if (metadata?.isDefault == true || metadata?.isPublic == true)
                return ErrorJson("System/default animation skins are read-only and cannot be deleted.", out statusCode, 403);
            if (!IsInsideRoot(skinRoot, skinsRoot) || !IsInsideRoot(stateRoot, skinRoot) || !Directory.Exists(stateRoot))
                return ErrorJson("Private animation state not found.", out statusCode, 404);
            if ((File.GetAttributes(skinRoot) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(stateRoot) & FileAttributes.ReparsePoint) != 0)
                return ErrorJson("Unsafe animation path.", out statusCode, 400);
            Directory.Delete(stateRoot, true);
            if (!Directory.GetDirectories(skinRoot).Any(x => IsKnownAnimationState(Path.GetFileName(x)))) Directory.Delete(skinRoot, true);
            RefreshAnimationCatalog();
            lock (usersLock)
            {
                CompanionUserRecord stored = userDatabase.users.First(x => x.deviceId == user.deviceId);
                if (FindAccessibleSkin(user.deviceId, stored.selectedSkinId) == null) stored.selectedSkinId = string.Empty;
                stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                SaveUsersLocked();
            }
        }
        catch (Exception ex)
        {
            QueueLog("Admin animation deletion failed: " + ex.Message);
            return ErrorJson("The animation state could not be deleted.", out statusCode, 500);
        }
        statusCode = 200;
        return SuccessAdminJson("Private animation state deleted.");
    }

    private string AdminRescanTracks(out int statusCode)
    {
        mainThreadActions.Enqueue(() => flow?.RefreshCompanionUserTracks());
        statusCode = 200;
        return SuccessAdminJson("User track rescan queued.");
    }

    private string AdminRescanAnimations(out int statusCode)
    {
        RefreshAnimationCatalog();
        statusCode = 200;
        return SuccessAdminJson("Animation files rescanned.");
    }

    private string AdminSelectTrack(CompanionAdminActionRequest request, out int statusCode)
    {
        CompanionTrackInfo track = GetSnapshot()?.tracks?.FirstOrDefault(x => IdEquals(x.id, request.trackId));
        if (track == null) return ErrorJson("Track not found.", out statusCode, 404);
        string difficulty = NormalizeDifficulty(request.difficulty);
        if (track.availableDifficulties?.Any(x => IdEquals(x, difficulty)) != true)
            difficulty = track.availableDifficulties?.FirstOrDefault() ?? string.Empty;
        if (difficulty.Length == 0) return ErrorJson("This track has no playable difficulty.", out statusCode, 409);
        string selectedDifficulty = difficulty;
        mainThreadActions.Enqueue(() =>
        {
            string error = "The arcade flow is unavailable.";
            if (flow == null || !flow.TrySelectCompanionTrack(track.id, selectedDifficulty, out error))
                QueueLog("Admin track selection failed: " + error);
        });
        statusCode = 200;
        return SuccessAdminJson("Track selection queued. Gameplay was not started.");
    }

    private string AdminSetWeekly(CompanionAdminActionRequest request, string createdBy, out int statusCode)
    {
        DateTime start = TryParseUtc(request.startUtc, out DateTime parsedStart) ? parsedStart : DateTime.UtcNow;
        DateTime end = TryParseUtc(request.endUtc, out DateTime parsedEnd) ? parsedEnd : start.Add(DefaultWeeklyChallengeDuration);
        WeeklyChallenge challenge = SetWeeklyChallenge(request.trackId, request.difficulty, start, end, createdBy, "admin");
        if (challenge == null) return ErrorJson("Choose an available track and difficulty.", out statusCode, 400);
        statusCode = 200;
        return JsonUtility.ToJson(challenge);
    }

    private string AdminArchiveWeekly(CompanionAdminActionRequest request, out int statusCode)
    {
        if (!request.confirm) return ErrorJson("Archiving the current challenge requires confirmation.", out statusCode, 400);
        if (!ArchiveWeeklyChallenge()) return ErrorJson("There is no current weekly challenge.", out statusCode, 404);
        statusCode = 200;
        return SuccessAdminJson("Weekly challenge archived.");
    }

    private string AdminRecalculateAll(out int statusCode)
    {
        foreach (CompanionUserRecord user in SnapshotUsers()) RefreshUnlocks(user.deviceId);
        statusCode = 200;
        return SuccessAdminJson("Unlocks recalculated for all users.");
    }

    private string AdminClearInvalidSelections(out int statusCode)
    {
        int cleared = 0;
        lock (usersLock)
        {
            foreach (CompanionUserRecord user in userDatabase.users.Where(x => x != null))
            {
                user.unlockedTitleIds ??= new List<string>();
                user.unlockedAchievementIds ??= new List<string>();
                if (!string.IsNullOrWhiteSpace(user.selectedTitleId) &&
                    (!ContainsId(user.unlockedTitleIds, user.selectedTitleId) || Titles.All(x => !IdEquals(x.id, user.selectedTitleId))))
                { user.selectedTitleId = string.Empty; cleared++; }
                if (!string.IsNullOrWhiteSpace(user.featuredAchievementId) &&
                    (!ContainsId(user.unlockedAchievementIds, user.featuredAchievementId) || Achievements.All(x => !IdEquals(x.id, user.featuredAchievementId))))
                { user.featuredAchievementId = string.Empty; cleared++; }
            }
            if (cleared > 0) SaveUsersLocked();
        }
        statusCode = 200;
        return SuccessAdminJson("Cleared " + cleared + " invalid selection(s).");
    }

    private CompanionAdminUserSummary BuildAdminUserSummary(CompanionUserRecord user)
    {
        List<RunAttempt> attempts = AttemptsFor(user.deviceId);
        List<CompanionAdminUploadInfo> uploads = ScanAdminUploads(user);
        List<CompanionScoreRecord> scores = BuildScores(user.username);
        PlayerTitleDefinition title = Titles.FirstOrDefault(x => IdEquals(x.id, user.selectedTitleId));
        AchievementDefinition achievement = Achievements.FirstOrDefault(x => IdEquals(x.id, user.featuredAchievementId));
        AnimationSkinRuntime skin = FindAccessibleSkin(user.deviceId, user.selectedSkinId);
        return new CompanionAdminUserSummary
        {
            username = user.username, deviceId = user.deviceId, profileId = user.profileId,
            hasAvatar = !string.IsNullOrWhiteSpace(user.avatarFile),
            avatarUrl = string.IsNullOrWhiteSpace(user.avatarFile) ? string.Empty : "/api/profile/public-avatar?username=" + Uri.EscapeDataString(user.username),
            selectedTitleId = title?.id ?? user.selectedTitleId, selectedTitle = title?.displayName ?? string.Empty,
            featuredAchievementId = achievement?.id ?? user.featuredAchievementId, featuredAchievement = achievement?.displayName ?? string.Empty,
            selectedSkinId = user.selectedSkinId, selectedSkin = skin?.displayName ?? string.Empty,
            createdAt = string.IsNullOrWhiteSpace(user.createdAt) ? user.firstSeen : user.createdAt, lastSeen = user.lastSeen,
            uploadCount = uploads.Count, scoreAttemptCount = scores.Count, runAttemptCount = attempts.Count,
            achievementsCollected = user.unlockedAchievementIds?.Count ?? 0, totalAchievements = Achievements.Count(),
            titlesUnlocked = user.unlockedTitleIds?.Count ?? 0, totalTitles = Titles.Count(),
            totalPlays = attempts.Count(x => x.endReason != RunEndReason.Aborted),
            totalClears = attempts.Count(x => x.endReason == RunEndReason.Cleared),
            totalFails = attempts.Count(x => x.endReason == RunEndReason.Failed),
            totalQuits = attempts.Count(x => x.endReason == RunEndReason.Quit),
            totalAborted = attempts.Count(x => x.endReason == RunEndReason.Aborted)
        };
    }

    private CompanionUserRecord FindAdminUser(string username, string deviceId)
    {
        if (!string.Equals(username, AdminUsername, StringComparison.OrdinalIgnoreCase)) return null;
        string safeDevice = NormalizeDeviceId(deviceId);
        lock (usersLock)
            return CloneAdminUser(userDatabase.users.FirstOrDefault(x => x != null && x.deviceId == safeDevice &&
                string.Equals(x.username, AdminUsername, StringComparison.OrdinalIgnoreCase)));
    }

    private CompanionUserRecord FindUserByUsername(string username)
    {
        string normalized = NormalizeUsername(username);
        if (normalized.Length == 0) return null;
        lock (usersLock)
            return CloneAdminUser(userDatabase.users.Where(x => x != null && string.Equals(x.username, normalized, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.updatedAt, StringComparer.Ordinal).FirstOrDefault());
    }

    private List<CompanionUserRecord> SnapshotUsers()
    {
        lock (usersLock) return userDatabase.users.Where(x => x != null && !string.IsNullOrWhiteSpace(x.username)).Select(CloneAdminUser).ToList();
    }

    private static CompanionUserRecord CloneAdminUser(CompanionUserRecord user) => user == null ? null : new CompanionUserRecord
    {
        profileId = user.profileId, deviceId = user.deviceId, isImportedUnbound = user.isImportedUnbound,
        username = user.username, firstSeen = user.firstSeen, lastSeen = user.lastSeen,
        avatarFile = user.avatarFile, selectedSkinId = user.selectedSkinId,
        selectedTitleId = user.selectedTitleId,
        featuredAchievementId = user.featuredAchievementId,
        unlockedTitleIds = user.unlockedTitleIds == null ? new List<string>() : new List<string>(user.unlockedTitleIds),
        unlockedAchievementIds = user.unlockedAchievementIds == null ? new List<string>() : new List<string>(user.unlockedAchievementIds),
        createdAt = user.createdAt, updatedAt = user.updatedAt
    };

    private string FindAdminUploadFolder(string trackId)
    {
        if (!Directory.Exists(userTracksRoot)) return string.Empty;
        string root = SafeRoot(userTracksRoot);
        foreach (string folder in Directory.GetDirectories(root))
        {
            if (!IsInsideRoot(folder, root)) continue;
            if (IdEquals(Path.GetFileName(folder), trackId)) return folder;
            string metadataPath = FindFile(folder, "metadata.json");
            try
            {
                UserTrackUploadMetadata metadata = string.IsNullOrEmpty(metadataPath) ? null : JsonUtility.FromJson<UserTrackUploadMetadata>(File.ReadAllText(metadataPath));
                if (IdEquals(metadata?.id, trackId)) return folder;
            }
            catch { }
        }
        return string.Empty;
    }

    private static double AttemptDurationSeconds(RunAttempt attempt)
    {
        if (!TryParseUtc(attempt?.startedAtUtc, out DateTime start) || !TryParseUtc(attempt?.endedAtUtc, out DateTime end) || end < start) return 0;
        return Math.Min((end - start).TotalSeconds, 24 * 60 * 60);
    }

    private static CompanionAdminRunInfo BuildAdminRunInfo(RunAttempt attempt) => new()
    {
        attemptId = attempt.attemptId, trackId = attempt.trackId, trackTitle = attempt.trackTitle,
        difficulty = attempt.difficulty, startedAtUtc = attempt.startedAtUtc, endedAtUtc = attempt.endedAtUtc,
        endReason = attempt.endReason.ToString(), progressNormalized = attempt.progressNormalized, score = attempt.score,
        maxCombo = attempt.maxCombo, perfectCount = attempt.perfectCount, goodCount = attempt.goodCount,
        badCount = attempt.badCount, missCount = attempt.missCount, wasWeeklyChallenge = attempt.wasWeeklyChallenge,
        weeklyChallengeId = attempt.weeklyChallengeId, isLeaderboardScore = attempt.isLeaderboardScore
    };

    private static string AnimationStateLabel(string id) => KnownAnimationStates.FirstOrDefault(x => IdEquals(x.id, id))?.label ?? id;

    private static bool SecurePasswordEquals(string supplied, string configured)
    {
        byte[] left;
        byte[] right;
        using (SHA256 sha = SHA256.Create()) left = sha.ComputeHash(Encoding.UTF8.GetBytes(supplied ?? string.Empty));
        using (SHA256 sha = SHA256.Create()) right = sha.ComputeHash(Encoding.UTF8.GetBytes(configured ?? string.Empty));
        return CryptographicOperations.FixedTimeEquals(left, right);
    }

    private static string CreateAdminToken()
    {
        byte[] bytes = new byte[32];
        using (RandomNumberGenerator generator = RandomNumberGenerator.Create()) generator.GetBytes(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private void RemoveExpiredAdminSessionsLocked()
    {
        DateTime now = DateTime.UtcNow;
        foreach (string token in adminSessions.Where(x => x.Value == null || x.Value.expiresUtc <= now).Select(x => x.Key).ToArray())
            adminSessions.Remove(token);
    }

    private static string SuccessAdminJson(string message) => JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = message });
}
