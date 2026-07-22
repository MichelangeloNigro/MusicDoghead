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
    private const int MaxNotificationsPerUser = 100;
    private readonly object notificationsLock = new();
    private readonly Dictionary<string, List<CompanionWeeklyLeaderboardEntry>> pendingWeeklyNotificationRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> recentAdminBroadcasts = new(StringComparer.Ordinal);
    private CompanionNotificationDatabase notificationDatabase = new();
    private string notificationsPath = string.Empty;

    private void InitializeNotifications()
    {
        notificationsPath = Path.Combine(companionProfilesRoot, "Notifications.json");
        lock (notificationsLock)
        {
            try
            {
                if (File.Exists(notificationsPath))
                    notificationDatabase = JsonUtility.FromJson<CompanionNotificationDatabase>(File.ReadAllText(notificationsPath)) ?? new CompanionNotificationDatabase();
            }
            catch (Exception ex)
            {
                notificationDatabase = new CompanionNotificationDatabase();
                QueueLog("Notification storage was unreadable and has been reset in memory: " + ex.Message);
            }
            notificationDatabase.notifications ??= new List<CompanionNotificationItem>();
            notificationDatabase.preferences ??= new List<CompanionNotificationPreferenceRecord>();
            notificationDatabase.notifications.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.id) || string.IsNullOrWhiteSpace(x.recipientUsername));
            notificationDatabase.preferences.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.username));
            TrimNotificationHistoryLocked();
        }
    }

    internal string GetNotifications(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 401);
        lock (notificationsLock)
        {
            List<CompanionNotificationItem> items = notificationDatabase.notifications
                .Where(x => IdEquals(x.recipientUsername, user.username))
                .OrderByDescending(x => x.createdUtc, StringComparer.Ordinal)
                .Take(MaxNotificationsPerUser).Select(CopyNotification).ToList();
            statusCode = 200;
            return JsonUtility.ToJson(new CompanionNotificationsResponse
            {
                unreadCount = items.Count(x => string.IsNullOrWhiteSpace(x.readUtc)),
                notifications = items
            });
        }
    }

    internal string MarkNotificationRead(string body, out int statusCode)
    {
        CompanionNotificationReadRequest request;
        try { request = JsonUtility.FromJson<CompanionNotificationReadRequest>(body ?? string.Empty); }
        catch { request = null; }
        CompanionUserRecord user = GetRegisteredUser(request?.deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 401);
        string id = request?.id?.Trim() ?? string.Empty;
        lock (notificationsLock)
        {
            CompanionNotificationItem item = notificationDatabase.notifications.FirstOrDefault(x => x.id == id && IdEquals(x.recipientUsername, user.username));
            if (item == null) return ErrorJson("Notification not found.", out statusCode, 404);
            if (string.IsNullOrWhiteSpace(item.readUtc))
            {
                item.readUtc = UtcNowText();
                SaveNotificationsLocked();
            }
        }
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = "Notification marked as read." });
    }

    internal string MarkAllNotificationsRead(string body, out int statusCode)
    {
        CompanionDeviceRequest request;
        try { request = JsonUtility.FromJson<CompanionDeviceRequest>(body ?? string.Empty); }
        catch { request = null; }
        CompanionUserRecord user = GetRegisteredUser(request?.deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 401);
        int changed = 0;
        lock (notificationsLock)
        {
            string now = UtcNowText();
            foreach (CompanionNotificationItem item in notificationDatabase.notifications.Where(x => IdEquals(x.recipientUsername, user.username) && string.IsNullOrWhiteSpace(x.readUtc)))
            {
                item.readUtc = now;
                changed++;
            }
            if (changed > 0) SaveNotificationsLocked();
        }
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = changed + " notification(s) marked as read." });
    }

    internal string DeleteNotification(string body, out int statusCode)
    {
        CompanionNotificationReadRequest request;
        try { request = JsonUtility.FromJson<CompanionNotificationReadRequest>(body ?? string.Empty); }
        catch { request = null; }
        CompanionUserRecord user = GetRegisteredUser(request?.deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 401);
        string id = request?.id?.Trim() ?? string.Empty;
        int removed;
        lock (notificationsLock)
        {
            removed = notificationDatabase.notifications.RemoveAll(x => x.id == id && IdEquals(x.recipientUsername, user.username));
            if (removed > 0) SaveNotificationsLocked();
        }
        if (removed == 0) return ErrorJson("Notification not found.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = "Notification deleted." });
    }

    internal string DeleteAllNotifications(string body, out int statusCode)
    {
        CompanionDeviceRequest request;
        try { request = JsonUtility.FromJson<CompanionDeviceRequest>(body ?? string.Empty); }
        catch { request = null; }
        CompanionUserRecord user = GetRegisteredUser(request?.deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 401);
        int removed;
        lock (notificationsLock)
        {
            removed = notificationDatabase.notifications.RemoveAll(x => IdEquals(x.recipientUsername, user.username));
            if (removed > 0) SaveNotificationsLocked();
        }
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = removed + " notification(s) deleted." });
    }

    internal string GetNotificationSettings(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 401);
        lock (notificationsLock)
        {
            CompanionNotificationPreferences preferences = CopyPreferences(GetPreferencesLocked(user.username));
            statusCode = 200;
            return JsonUtility.ToJson(preferences);
        }
    }

    internal string SaveNotificationSettings(string body, out int statusCode)
    {
        CompanionNotificationSettingsRequest request;
        try { request = JsonUtility.FromJson<CompanionNotificationSettingsRequest>(body ?? string.Empty); }
        catch { request = null; }
        CompanionUserRecord user = GetRegisteredUser(request?.deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 401);
        if (request == null) return ErrorJson("Invalid notification settings.", out statusCode, 400);
        lock (notificationsLock)
        {
            CompanionNotificationPreferenceRecord preferences = GetPreferencesLocked(user.username);
            preferences.titleUnlockedEnabled = request.titleUnlockedEnabled;
            preferences.achievementUnlockedEnabled = request.achievementUnlockedEnabled;
            preferences.weeklyScoreBeatenEnabled = request.weeklyScoreBeatenEnabled;
            preferences.uploadLikedEnabled = request.uploadLikedEnabled;
            preferences.adminAnnouncementEnabled = request.adminAnnouncementEnabled;
            SaveNotificationsLocked();
        }
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = "Notification settings saved." });
    }

    private bool CreateNotification(string recipientUsername, string category, string title, string message, string sourceId,
        string actorUsername = "", string trackId = "", string trackTitle = "", string achievementId = "", string titleId = "",
        string weeklyChallengeId = "", string actionType = "", string actionTarget = "")
    {
        string recipient = NormalizeUsername(recipientUsername);
        if (string.IsNullOrEmpty(recipient) || string.IsNullOrWhiteSpace(sourceId) || FindUserByUsername(recipient) == null) return false;
        lock (notificationsLock)
        {
            CompanionNotificationPreferenceRecord preferences = GetPreferencesLocked(recipient);
            if (!NotificationCategoryEnabled(preferences, category)) return false;
            if (notificationDatabase.notifications.Any(x => IdEquals(x.recipientUsername, recipient) && x.category == category && x.sourceId == sourceId)) return false;
            notificationDatabase.notifications.Add(new CompanionNotificationItem
            {
                id = Guid.NewGuid().ToString("N"), recipientUsername = recipient, category = category,
                title = SanitizeDisplayText(title, 80), message = SanitizeDisplayText(message, 500), createdUtc = UtcNowText(),
                actorUsername = NormalizeUsername(actorUsername), trackId = trackId?.Trim() ?? string.Empty,
                trackTitle = SanitizeDisplayText(trackTitle, 120), achievementId = achievementId?.Trim() ?? string.Empty,
                titleId = titleId?.Trim() ?? string.Empty, weeklyChallengeId = weeklyChallengeId?.Trim() ?? string.Empty,
                actionType = NormalizeNotificationActionType(actionType), actionTarget = SanitizeDisplayText(actionTarget, 500), sourceId = sourceId
            });
            TrimNotificationHistoryLocked();
            SaveNotificationsLocked();
            return true;
        }
    }

    private void NotifyUnlocks(string username, IEnumerable<AchievementDefinition> achievements, IEnumerable<PlayerTitleDefinition> titles)
    {
        foreach (AchievementDefinition definition in achievements ?? Enumerable.Empty<AchievementDefinition>())
            CreateNotification(username, "achievement_unlocked", "Achievement unlocked",
                "You unlocked the achievement: " + definition.displayName, "achievement:" + definition.id,
                achievementId: definition.id, actionType: "profile", actionTarget: "achievements");
        foreach (PlayerTitleDefinition definition in titles ?? Enumerable.Empty<PlayerTitleDefinition>())
            CreateNotification(username, "title_unlocked", "Title unlocked",
                "You unlocked the title: " + definition.displayName, "title:" + definition.id,
                titleId: definition.id, actionType: "profile", actionTarget: "titles");
    }

    public void PrepareWeeklyScoreNotification(string attemptId)
    {
        RunAttempt attempt;
        lock (runAttemptsLock)
            attempt = runAttemptDatabase.attempts.FirstOrDefault(x => x.attemptId == attemptId);
        if (attempt == null || attempt.endReason != RunEndReason.Cleared || !attempt.wasWeeklyChallenge || string.IsNullOrWhiteSpace(attempt.weeklyChallengeId)) return;
        WeeklyChallenge challenge = GetActiveWeeklyChallenge();
        if (challenge == null || !IdEquals(challenge.id, attempt.weeklyChallengeId)) return;
        lock (notificationsLock)
            pendingWeeklyNotificationRows[attemptId] = BuildWeeklyLeaderboardRows(challenge, "best").Take(3).ToList();
    }

    private void NotifyWeeklyScoreChanges(RunAttempt attempt)
    {
        if (attempt == null || attempt.endReason != RunEndReason.Cleared || !attempt.wasWeeklyChallenge || !attempt.isLeaderboardScore) return;
        List<CompanionWeeklyLeaderboardEntry> previous;
        lock (notificationsLock)
        {
            if (!pendingWeeklyNotificationRows.TryGetValue(attempt.attemptId, out previous)) return;
            pendingWeeklyNotificationRows.Remove(attempt.attemptId);
        }
        string actor = NormalizeUsername(attempt.username);
        if (string.IsNullOrEmpty(actor)) return;
        List<CompanionWeeklyLeaderboardEntry> candidates = previous.Select(x => new CompanionWeeklyLeaderboardEntry
        {
            rank = x.rank, profile = x.profile, score = x.score, timestampUtc = x.timestampUtc
        }).ToList();
        candidates.Add(new CompanionWeeklyLeaderboardEntry
        {
            profile = BuildWeeklyProfile(actor), score = attempt.score, timestampUtc = attempt.endedAtUtc
        });
        List<CompanionWeeklyLeaderboardEntry> current = candidates
            .GroupBy(x => x.profile?.username ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.OrderByDescending(y => y.score).ThenBy(y => y.timestampUtc, StringComparer.Ordinal).First())
            .OrderByDescending(x => x.score).ThenBy(x => x.timestampUtc, StringComparer.Ordinal)
            .ThenBy(x => x.profile?.username, StringComparer.OrdinalIgnoreCase)
            .Select((x, index) => { x.rank = index + 1; return x; }).Take(3).ToList();
        foreach (CompanionWeeklyLeaderboardEntry oldRow in previous.Where(x => x.rank is >= 1 and <= 3 && !IdEquals(x.profile?.username, actor)))
        {
            CompanionWeeklyLeaderboardEntry newRow = current.FirstOrDefault(x => IdEquals(x.profile?.username, oldRow.profile?.username));
            if (newRow != null && newRow.rank <= oldRow.rank) continue;
            string recipient = oldRow.profile?.username;
            CreateNotification(recipient, "weekly_score_beaten", "Weekly score beaten",
                actor + " passed you on this week's challenge.", "weekly-score:" + attempt.attemptId + ":" + recipient,
                actorUsername: actor, weeklyChallengeId: attempt.weeklyChallengeId, actionType: "weekly", actionTarget: attempt.weeklyChallengeId);
        }
    }

    internal string BroadcastAdminNotification(string body, string adminUsername, out int statusCode)
    {
        CompanionAdminNotificationBroadcastRequest request;
        try { request = JsonUtility.FromJson<CompanionAdminNotificationBroadcastRequest>(body ?? string.Empty); }
        catch { request = null; }
        string title = SanitizeDisplayText(request?.title, 80);
        string message = SanitizeDisplayText(request?.message, 500);
        string actionType = NormalizeNotificationActionType(request?.actionType);
        string actionTarget = SanitizeDisplayText(request?.actionTarget, 500);
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(message))
            return ErrorJson("Title and message are required.", out statusCode, 400);
        if (!string.Equals(actionType, request?.actionType?.Trim().ToLowerInvariant() ?? "none", StringComparison.Ordinal))
            return ErrorJson("Unknown notification action type.", out statusCode, 400);
        if (actionType == "url")
        {
            if (!Uri.TryCreate(actionTarget, UriKind.Absolute, out Uri actionUri) || actionUri.Scheme is not ("http" or "https"))
                return ErrorJson("URL actions require an http or https target.", out statusCode, 400);
        }
        else if (LooksLikeLocalPath(actionTarget))
            return ErrorJson("Action targets cannot be local file paths.", out statusCode, 400);
        if (actionType == "none") actionTarget = string.Empty;
        string fingerprint = NotificationHash(title + "\n" + message + "\n" + actionType + "\n" + actionTarget);
        lock (notificationsLock)
        {
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-15);
            foreach (string expired in recentAdminBroadcasts.Where(x => x.Value < cutoff).Select(x => x.Key).ToArray())
                recentAdminBroadcasts.Remove(expired);
            bool recentDuplicate = recentAdminBroadcasts.ContainsKey(fingerprint) || notificationDatabase.notifications.Any(x => x.category == "admin_announcement" &&
                x.sourceId.StartsWith(fingerprint + ":", StringComparison.Ordinal) && ParseUtc(x.createdUtc) >= cutoff);
            if (recentDuplicate)
            {
                statusCode = 200;
                return JsonUtility.ToJson(new CompanionAdminNotificationBroadcastResponse { success = true, recipientCount = 0, duplicateSuppressed = true, message = "Duplicate send suppressed." });
            }
            recentAdminBroadcasts[fingerprint] = DateTime.UtcNow;
        }
        string broadcastSourceId = fingerprint + ":" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
        int count = 0;
        foreach (string username in SnapshotUsers().Select(x => NormalizeUsername(x.username)).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (CreateNotification(username, "admin_announcement", title, message, broadcastSourceId,
                    actorUsername: adminUsername, actionType: actionType, actionTarget: actionTarget)) count++;
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionAdminNotificationBroadcastResponse { success = true, recipientCount = count, message = "Announcement sent." });
    }

    internal string GetAdminNotifications(out int statusCode)
    {
        lock (notificationsLock)
        {
            List<CompanionNotificationItem> recent = notificationDatabase.notifications.Where(x => x.category == "admin_announcement")
                .GroupBy(x => x.sourceId, StringComparer.Ordinal).Select(x => x.OrderBy(y => y.createdUtc, StringComparer.Ordinal).First())
                .OrderByDescending(x => x.createdUtc, StringComparer.Ordinal).Take(10).Select(CopyNotification).ToList();
            statusCode = 200;
            return JsonUtility.ToJson(new CompanionAdminNotificationsResponse { announcements = recent });
        }
    }

    internal string DeleteAdminAnnouncement(string body, out int statusCode)
    {
        CompanionAdminNotificationDeleteRequest request;
        try { request = JsonUtility.FromJson<CompanionAdminNotificationDeleteRequest>(body ?? string.Empty); }
        catch { request = null; }
        string sourceId = request?.sourceId?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(sourceId)) return ErrorJson("Announcement sourceId is required.", out statusCode, 400);
        int removed;
        lock (notificationsLock)
        {
            removed = notificationDatabase.notifications.RemoveAll(x => x.category == "admin_announcement" && x.sourceId == sourceId);
            if (removed > 0)
            {
                int separator = sourceId.LastIndexOf(':');
                if (separator > 0) recentAdminBroadcasts.Remove(sourceId[..separator]);
                SaveNotificationsLocked();
            }
        }
        if (removed == 0) return ErrorJson("Announcement not found.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = "Announcement deleted from " + removed + " player inbox(es)." });
    }

    private CompanionNotificationPreferenceRecord GetPreferencesLocked(string username)
    {
        CompanionNotificationPreferenceRecord preferences = notificationDatabase.preferences.FirstOrDefault(x => IdEquals(x.username, username));
        if (preferences != null) return preferences;
        preferences = new CompanionNotificationPreferenceRecord { username = NormalizeUsername(username) };
        notificationDatabase.preferences.Add(preferences);
        return preferences;
    }

    private static bool NotificationCategoryEnabled(CompanionNotificationPreferenceRecord preferences, string category) => category switch
    {
        "title_unlocked" => preferences.titleUnlockedEnabled,
        "achievement_unlocked" => preferences.achievementUnlockedEnabled,
        "weekly_score_beaten" => preferences.weeklyScoreBeatenEnabled,
        "upload_liked" => preferences.uploadLikedEnabled,
        "admin_announcement" => preferences.adminAnnouncementEnabled,
        _ => false
    };

    private void TrimNotificationHistoryLocked()
    {
        notificationDatabase.notifications = notificationDatabase.notifications
            .GroupBy(x => NormalizeUsername(x.recipientUsername), StringComparer.OrdinalIgnoreCase)
            .SelectMany(x => x.OrderByDescending(y => y.createdUtc, StringComparer.Ordinal).Take(MaxNotificationsPerUser)).ToList();
    }

    private void SaveNotificationsLocked()
    {
        try
        {
            Directory.CreateDirectory(companionProfilesRoot);
            string temporary = notificationsPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(notificationDatabase, true));
            CommitTemporaryFile(temporary, notificationsPath);
        }
        catch (Exception ex) { QueueLog("Could not save notifications: " + ex.Message); }
    }

    private static CompanionNotificationItem CopyNotification(CompanionNotificationItem x) => new()
    {
        id = x.id, recipientUsername = x.recipientUsername, category = x.category, title = x.title, message = x.message,
        createdUtc = x.createdUtc, readUtc = x.readUtc, actorUsername = x.actorUsername, trackId = x.trackId,
        trackTitle = x.trackTitle, achievementId = x.achievementId, titleId = x.titleId, weeklyChallengeId = x.weeklyChallengeId,
        actionType = x.actionType, actionTarget = x.actionTarget, sourceId = x.sourceId
    };

    private static CompanionNotificationPreferences CopyPreferences(CompanionNotificationPreferenceRecord x) => new()
    {
        titleUnlockedEnabled = x.titleUnlockedEnabled, achievementUnlockedEnabled = x.achievementUnlockedEnabled,
        weeklyScoreBeatenEnabled = x.weeklyScoreBeatenEnabled, uploadLikedEnabled = x.uploadLikedEnabled,
        adminAnnouncementEnabled = x.adminAnnouncementEnabled
    };

    private static string NormalizeNotificationActionType(string value)
    {
        string action = value?.Trim().ToLowerInvariant() ?? "none";
        return action is "none" or "weekly" or "track" or "profile" or "url" ? action : string.Empty;
    }

    private static string NotificationHash(string value)
    {
        using SHA256 sha = SHA256.Create();
        return "broadcast:" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty))).Replace("-", string.Empty).ToLowerInvariant();
    }

    private static bool LooksLikeLocalPath(string value)
    {
        string target = value?.Trim() ?? string.Empty;
        return target.StartsWith("/", StringComparison.Ordinal) || target.StartsWith("\\", StringComparison.Ordinal) ||
               (target.Length >= 3 && char.IsLetter(target[0]) && target[1] == ':' && (target[2] == '\\' || target[2] == '/'));
    }

    private static string UtcNowText() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
}

[Serializable] public sealed class CompanionNotificationItem
{
    public string id = string.Empty, recipientUsername = string.Empty, category = string.Empty, title = string.Empty, message = string.Empty;
    public string createdUtc = string.Empty, readUtc = string.Empty, actorUsername = string.Empty, trackId = string.Empty, trackTitle = string.Empty;
    public string achievementId = string.Empty, titleId = string.Empty, weeklyChallengeId = string.Empty, actionType = string.Empty, actionTarget = string.Empty, sourceId = string.Empty;
}

[Serializable] public class CompanionNotificationPreferences
{
    public bool titleUnlockedEnabled = true, achievementUnlockedEnabled = true, weeklyScoreBeatenEnabled = true;
    public bool uploadLikedEnabled = true, adminAnnouncementEnabled = true;
}

[Serializable] public sealed class CompanionNotificationPreferenceRecord : CompanionNotificationPreferences
{
    public string username = string.Empty;
}

[Serializable] public sealed class CompanionNotificationDatabase
{
    public List<CompanionNotificationItem> notifications = new();
    public List<CompanionNotificationPreferenceRecord> preferences = new();
}

[Serializable] public sealed class CompanionNotificationsResponse
{
    public int unreadCount;
    public List<CompanionNotificationItem> notifications = new();
}

[Serializable] public class CompanionDeviceRequest { public string deviceId = string.Empty; }
[Serializable] public sealed class CompanionNotificationReadRequest : CompanionDeviceRequest { public string id = string.Empty; }
[Serializable] public sealed class CompanionNotificationSettingsRequest : CompanionNotificationPreferences { public string deviceId = string.Empty; }

[Serializable] public sealed class CompanionAdminNotificationBroadcastRequest
{
    public string title = string.Empty, message = string.Empty, actionType = "none", actionTarget = string.Empty;
}

[Serializable] public sealed class CompanionAdminNotificationDeleteRequest { public string sourceId = string.Empty; }

[Serializable] public sealed class CompanionAdminNotificationBroadcastResponse
{
    public bool success;
    public int recipientCount;
    public bool duplicateSuppressed;
    public string message = string.Empty;
}

[Serializable] public sealed class CompanionAdminNotificationsResponse
{
    public List<CompanionNotificationItem> announcements = new();
}
