using System;
using System.Collections.Generic;

[Serializable]
public sealed class CompanionAdminLoginRequest
{
    public string deviceId = string.Empty;
    public string username = string.Empty;
    public string password = string.Empty;
}

[Serializable]
public sealed class CompanionAdminActionRequest
{
    public string username = string.Empty;
    public string definitionId = string.Empty;
    public string trackId = string.Empty;
    public string difficulty = string.Empty;
    public string skinId = string.Empty;
    public string state = string.Empty;
    public string startUtc = string.Empty;
    public string endUtc = string.Empty;
    public bool confirm;
}

[Serializable]
public sealed class CompanionAdminSessionResponse
{
    public bool success = true;
    public bool authenticated = true;
    public string username = "MICHE";
    public string token = string.Empty;
    public string expiresAtUtc = string.Empty;
    public int sessionMinutes;
    public string message = string.Empty;
}

[Serializable]
public sealed class CompanionAdminUserSummary
{
    public string username = string.Empty;
    public string deviceId = string.Empty;
    public string profileId = string.Empty;
    public bool hasAvatar;
    public string avatarUrl = string.Empty;
    public string selectedTitleId = string.Empty;
    public string selectedTitle = string.Empty;
    public string featuredAchievementId = string.Empty;
    public string featuredAchievement = string.Empty;
    public string selectedSkinId = string.Empty;
    public string selectedSkin = string.Empty;
    public string createdAt = string.Empty;
    public string lastSeen = string.Empty;
    public int uploadCount;
    public int scoreAttemptCount;
    public int runAttemptCount;
    public int achievementsCollected;
    public int totalAchievements;
    public int titlesUnlocked;
    public int totalTitles;
    public int totalPlays;
    public int totalClears;
    public int totalFails;
    public int totalQuits;
    public int totalAborted;
}

[Serializable]
public sealed class CompanionAdminUsersResponse
{
    public List<CompanionAdminUserSummary> users = new();
}

[Serializable]
public sealed class CompanionAdminUserResponse
{
    public CompanionAdminUserSummary user = new();
}

[Serializable]
public sealed class CompanionAdminMetricValue
{
    public string name = string.Empty;
    public double value;
    public bool available = true;
    public string note = string.Empty;
}

[Serializable]
public sealed class CompanionAdminMetricBreakdown
{
    public string key = string.Empty;
    public int attempts;
    public int clears;
    public int fails;
    public int quits;
    public int aborted;
    public long totalScore;
    public int bestScore;
    public double averageScore;
    public double averageProgress;
}

[Serializable]
public sealed class CompanionAdminRequirementDebug
{
    public string conditionType = string.Empty;
    public string metric = string.Empty;
    public string aggregation = string.Empty;
    public string comparison = string.Empty;
    public double currentValue;
    public double expectedValue;
    public bool passed;
    public string trackId = string.Empty;
    public string difficulty = string.Empty;
    public string endReason = string.Empty;
    public float minProgress;
    public float maxProgress;
    public bool weeklyOnly;
    public string summary = string.Empty;
}

[Serializable]
public sealed class CompanionAdminDefinitionDebug
{
    public string kind = string.Empty;
    public string id = string.Empty;
    public string displayName = string.Empty;
    public string description = string.Empty;
    public bool iconAssigned;
    public bool hiddenUntilUnlocked;
    public bool evaluated;
    public int sortOrder;
    public string matchMode = string.Empty;
    public bool unlocked;
    public bool conditionPassed;
    public string conditionSummary = string.Empty;
    public List<CompanionAdminRequirementDebug> requirements = new();
}

[Serializable]
public sealed class CompanionAdminRunMetrics
{
    public int attemptCount;
    public long totalScore;
    public int bestScore;
    public double averageScore;
    public long totalPerfects;
    public long totalGoods;
    public long totalBads;
    public long totalMisses;
    public int bestCombo;
    public double averageCombo;
    public double averageProgress;
    public double highestProgressOnFailedRun;
    public double totalPlayTimeSeconds;
    public int bestGlobalRank = -1;
    public int personalBestCount;
    public int globalRecordsHeld;
    public int globalRecordsEverAchieved = -1;
    public int currentWeeklyRank = -1;
    public int currentWeeklyBestScore;
    public int weeklyChallengesPlayed;
    public int weeklyChallengesCleared;
    public int weeklyChallengesWon = -1;
}

[Serializable]
public sealed class CompanionAdminMetricsResponse
{
    public string username = string.Empty;
    public List<CompanionAdminMetricValue> profileMetrics = new();
    public CompanionAdminRunMetrics aggregateRunMetrics = new();
    public List<CompanionAdminMetricBreakdown> byDifficulty = new();
    public List<CompanionAdminMetricBreakdown> byEndReason = new();
    public List<CompanionAdminMetricBreakdown> topTracks = new();
    public List<CompanionAdminMetricValue> bestScoreByDifficulty = new();
    public List<CompanionAdminMetricBreakdown> bestScoreByTrack = new();
    public List<CompanionAdminRunInfo> recentActivity = new();
    public List<CompanionAdminDefinitionDebug> achievements = new();
    public List<CompanionAdminDefinitionDebug> titles = new();
}

[Serializable]
public sealed class CompanionAdminRunsResponse
{
    public string username = string.Empty;
    public List<CompanionAdminRunInfo> attempts = new();
}

[Serializable]
public sealed class CompanionAdminRunInfo
{
    public string attemptId = string.Empty;
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public string startedAtUtc = string.Empty;
    public string endedAtUtc = string.Empty;
    public string endReason = string.Empty;
    public float progressNormalized;
    public int score;
    public int maxCombo;
    public int perfectCount;
    public int goodCount;
    public int badCount;
    public int missCount;
    public bool wasWeeklyChallenge;
    public string weeklyChallengeId = string.Empty;
    public bool isLeaderboardScore;
}

[Serializable]
public sealed class CompanionAdminUploadInfo
{
    public string id = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
    public string uploaderUsername = string.Empty;
    public string uploaderDeviceId = string.Empty;
    public string sourceType = string.Empty;
    public string sourceUrl = string.Empty;
    public string[] availableDifficulties = Array.Empty<string>();
    public string uploadDate = string.Empty;
    public int plays;
    public int likes;
    public string generationStatus = string.Empty;
    public string generationError = string.Empty;
    public bool audioAvailable;
    public bool chartAvailable;
    public bool filesAvailable;
}

[Serializable]
public sealed class CompanionAdminUploadsResponse
{
    public List<CompanionAdminUploadInfo> uploads = new();
}

[Serializable]
public sealed class CompanionAdminAnimationStateInfo
{
    public string state = string.Empty;
    public string label = string.Empty;
    public int frameCount;
}

[Serializable]
public sealed class CompanionAdminAnimationInfo
{
    public string skinId = string.Empty;
    public string displayName = string.Empty;
    public string ownerUsername = string.Empty;
    public string ownerDeviceId = string.Empty;
    public bool isPublic;
    public bool isDefault;
    public bool isReadOnly;
    public bool selected;
    public int fps;
    public List<CompanionAdminAnimationStateInfo> states = new();
}

[Serializable]
public sealed class CompanionAdminAnimationsResponse
{
    public List<CompanionAdminAnimationInfo> skins = new();
}

[Serializable]
public sealed class CompanionAdminUnlocksResponse
{
    public string username = string.Empty;
    public string selectedTitleId = string.Empty;
    public string featuredAchievementId = string.Empty;
    public List<CompanionAdminDefinitionDebug> titles = new();
    public List<CompanionAdminDefinitionDebug> achievements = new();
}

[Serializable]
public sealed class CompanionAdminTrackInfo
{
    public string id = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
    public string sourceType = string.Empty;
    public string sourceUrl = string.Empty;
    public bool isUserTrack;
    public string uploaderUsername = string.Empty;
    public string[] availableDifficulties = Array.Empty<string>();
    public int likes;
    public int plays;
    public bool downloadAllowed;
    public bool audioAvailable;
    public bool filesAvailable;
}

[Serializable]
public sealed class CompanionAdminTracksResponse
{
    public List<CompanionAdminTrackInfo> tracks = new();
}

[Serializable]
public sealed class CompanionAdminAvatarsResponse
{
    public List<CompanionAdminUserSummary> users = new();
}

[Serializable]
public sealed class CompanionAdminWeeklyResponse
{
    public WeeklyChallenge current;
    public List<WeeklyChallenge> archived = new();
    public List<CompanionAdminTrackInfo> tracks = new();
    public List<CompanionWeeklyLeaderboardEntry> leaderboard = new();
}

[Serializable]
public sealed class CompanionAdminDefinitionsResponse
{
    public List<CompanionAdminDefinitionDebug> titles = new();
    public List<CompanionAdminDefinitionDebug> achievements = new();
}
