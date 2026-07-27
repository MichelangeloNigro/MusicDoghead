using System;
using System.Collections.Generic;

[Serializable]
public sealed class CompanionGameState
{
    public string selectionType = "none";
    public bool isPlaying;
    public string screen = "main_menu";
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string artist = string.Empty;
    public string difficulty = string.Empty;
    public float playbackTime;
    public float duration;
    public int score;
    public int combo;
    public int rankPosition = -1;
    public int personalBest;
    public int personalRank = -1;
    public bool isCurrentPlayer;
    public string username = string.Empty;
    public bool isTrackSelected;
    public bool canSortTracks;
    public int likesTotal;
    public int totalTimesPlayed;
    public bool likedByCurrentDevice;
    public string dogState = "sleeping";
    public float volume = 1f;
    public int lastScore;
    public bool isGlobalBest;
    public bool isPersonalBest;
    public string playlistId = string.Empty;
    public string playlistName = string.Empty;
    public int playlistTrackCount;
    public int playlistPlayableCount;
    public int playlistUnavailableCount;
    public float playlistDuration;
    public int currentPlaylistIndex = -1;
    public string currentPlaylistTrackTitle = string.Empty;
    public string[] playlistTracks = Array.Empty<string>();
    public bool[] playlistTrackAvailable = Array.Empty<bool>();
}

[Serializable]
public sealed class CompanionLeaderboardEntry
{
    public int position;
    public string username = string.Empty;
    public int score;
    public string timestampUtc = string.Empty;
    public string runId = string.Empty;
    public bool wasQrRegistered;
}

[Serializable]
public sealed class CompanionDifficultyLeaderboard
{
    public string difficulty = string.Empty;
    public List<CompanionLeaderboardEntry> entries = new();
}

[Serializable]
public sealed class CompanionTrackInfo
{
    public string id = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
    public bool isUserTrack;
    public string[] availableDifficulties = Array.Empty<string>();
    public float duration;
    public string dateAdded = string.Empty;
    public string sourceType = string.Empty;
    public string sourceUrl = string.Empty;
    public string sourcePlatform = string.Empty;
    public string uploaderUsername = string.Empty;
    public string audioFile = string.Empty;
    public string originalSource = string.Empty;
    public string originalTrackId = string.Empty;
    public string[] tags = Array.Empty<string>();
    public int totalTimesPlayed;
    public CompanionDifficultyPlayCount[] timesPlayedByDifficulty = Array.Empty<CompanionDifficultyPlayCount>();
    public int likesTotal;
    public bool likedByCurrentDevice;
    public bool allowCompanionDownload;
    public bool downloadAllowed;
    public bool audioAvailable;
    public float previewStartSeconds = -1f;
    public float previewStartNormalized = -1f;
    public float previewDurationSeconds = -1f;

    [NonSerialized] public string leaderboardKey = string.Empty;
    [NonSerialized] public string uploaderDeviceId = string.Empty;
    [NonSerialized] public string audioFilePath = string.Empty;
    [NonSerialized] public bool overrideCompanionDownload;
    [NonSerialized] public List<CompanionDifficultyLeaderboard> leaderboards = new();
}

/// <summary>A plain-data snapshot copied from Unity objects on the main thread.</summary>
public sealed class CompanionRuntimeSnapshot
{
    public CompanionGameState state = new();
    public List<CompanionTrackInfo> tracks = new();
    public List<CompanionAllTimeLeaderboardSnapshot> allTimeLeaderboards = new();
}

/// <summary>
/// Main-thread snapshot of one PlayerPrefs-backed global all-time leaderboard.
/// This lets the local HTTP server export portable JSON without reading Unity
/// PlayerPrefs from a worker thread.
/// </summary>
[Serializable]
public sealed class CompanionAllTimeLeaderboardSnapshot
{
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public List<CompanionLeaderboardEntry> entries = new();
}

[Serializable]
public sealed class CompanionTrackListResponse
{
    public List<CompanionTrackInfo> tracks = new();
}

[Serializable]
public sealed class CompanionLeaderboardResponse
{
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public string view = "all";
    public List<CompanionLeaderboardEntry> entries = new();
    public int currentUserPosition = -1;
}

[Serializable]
public sealed class CompanionScoreRecord
{
    public string id = string.Empty;
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public int score;
    public int rankPosition;
    public string timestampUtc = string.Empty;
    public string endReason = string.Empty;
    public float progressNormalized;
    public int maxCombo;
    public int perfectCount;
    public int goodCount;
    public int badCount;
    public int missCount;
    public bool isGlobalRecord;
    public bool isPersonalBest;
    public bool isLeaderboardScore;
}

[Serializable]
public sealed class CompanionScoresResponse
{
    public string username = string.Empty;
    public List<CompanionScoreRecord> scores = new();
}

[Serializable]
public sealed class CompanionUploadRecord
{
    public string id = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
    public string sourceType = string.Empty;
    public string[] availableDifficulties = Array.Empty<string>();
    public float duration;
    public string dateAdded = string.Empty;
    public string sourceUrl = string.Empty;
    public int plays;
    public int likes;
    public string generationStatus = "ready";
    public bool audioAvailable;
    public bool chartAvailable;
}

[Serializable]
public sealed class CompanionUploadsResponse
{
    public List<CompanionUploadRecord> uploads = new();
}

[Serializable]
public sealed class CompanionMeResponse
{
    public string deviceId = string.Empty;
    public string username = string.Empty;
    public string avatarUrl = string.Empty;
    public string selectedSkinId = string.Empty;
    public List<CompanionScoreRecord> scores = new();
    public List<CompanionUploadRecord> uploads = new();
}

[Serializable]
public sealed class CompanionUserRecord
{
    // Portable profile identity. It is deliberately independent of the local
    // browser/device binding and is safe to include in manual data exports.
    public string profileId = string.Empty;
    // Local browser/device binding. This must never be included in an export.
    public string deviceId = string.Empty;
    // Local-only marker for a profile imported before a browser claims it.
    // This flag and its synthetic binding are never exported.
    public bool isImportedUnbound;
    public string username = string.Empty;
    public string firstSeen = string.Empty;
    public string lastSeen = string.Empty;
    public string avatarFile = string.Empty;
    public string selectedSkinId = string.Empty;
    public string selectedTitleId = string.Empty;
    public string featuredAchievementId = string.Empty;
    public List<string> unlockedTitleIds = new();
    public List<string> unlockedAchievementIds = new();
    public string createdAt = string.Empty;
    public string updatedAt = string.Empty;
}

[Serializable]
public sealed class CompanionUserDatabase
{
    public List<CompanionUserRecord> users = new();
}

[Serializable]
public sealed class CompanionRegisterRequest
{
    public string deviceId = string.Empty;
    public string username = string.Empty;
}

[Serializable]
public sealed class CompanionVolumeRequest
{
    public string deviceId = string.Empty;
    public float volume;
}

[Serializable]
public sealed class CompanionSuccessResponse
{
    public bool success;
    public string message = string.Empty;
    public string deviceId = string.Empty;
    public string username = string.Empty;
    public float volume;
}

[Serializable]
public sealed class CompanionProfileResponse
{
    public bool success = true;
    public string username = string.Empty;
    public string avatarUrl = string.Empty;
    public string selectedSkinId = string.Empty;
    public string selectedTitleId = string.Empty;
    public string selectedTitle = string.Empty;
    public string featuredAchievementId = string.Empty;
    public string featuredAchievementIconUrl = string.Empty;
    public string createdAt = string.Empty;
    public string updatedAt = string.Empty;
}

[Serializable]
public sealed class CompanionProfileSelectionRequest
{
    public string deviceId = string.Empty;
    public string id = string.Empty;
}

[Serializable]
public sealed class CompanionUnlockDefinitionInfo
{
    public string id = string.Empty;
    public string displayName = string.Empty;
    public string description = string.Empty;
    public string iconUrl = string.Empty;
    public string color = string.Empty;
    public bool unlocked;
    public bool selected;
    public int sortOrder;
}

[Serializable]
public sealed class CompanionUnlockDefinitionsResponse
{
    public int unlockedCount;
    public int totalCount;
    public List<CompanionUnlockDefinitionInfo> items = new();
}

[Serializable]
public sealed class CompanionProfileSummaryResponse
{
    public string username = string.Empty;
    public string avatarUrl = string.Empty;
    public string selectedTitleId = string.Empty;
    public string selectedTitle = string.Empty;
    public string featuredAchievementId = string.Empty;
    public string featuredAchievementName = string.Empty;
    public string featuredAchievementIconUrl = string.Empty;
    public int achievementsCollected;
    public int totalAchievements;
    public int totalPlays;
    public int totalClears;
    public int totalFails;
    public int totalQuits;
    public int totalUploadedTracks;
    public int playableUploadedTracks;
    public int totalLikesReceived;
    public int bestGlobalRank = -1;
    public CompanionScoreRecord latestScore;
    public string selectedSkinId = string.Empty;
    public string selectedSkinName = string.Empty;
    public string updatedAt = string.Empty;
    public bool hasWeeklyChallengeData;
    public int weeklyChallengeRank = -1;
    public int weeklyChallengeBestScore;
}

[Serializable]
public sealed class CompanionPublicAchievementInfo
{
    public string id = string.Empty;
    public string displayName = string.Empty;
    public string description = string.Empty;
    public string iconUrl = string.Empty;
}

[Serializable]
public sealed class CompanionPublicScoreSummary
{
    public int leaderboardScores;
    public int tracksWithScores;
    public int globalRecordsHeld;
    public int bestGlobalRank = -1;
}

[Serializable]
public sealed class CompanionPublicBestScoreInfo
{
    public string id = string.Empty;
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public int score;
    public int rankPosition = -1;
    public string timestampUtc = string.Empty;
}

[Serializable]
public sealed class CompanionLeaderboardMergeCandidate
{
    public string runId = string.Empty;
    public string legacyFingerprint = string.Empty;
    public string username = string.Empty;
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public int score;
    public string timestampUtc = string.Empty;
    public bool wasQrRegistered;
}

public sealed class CompanionLeaderboardMergeResult
{
    public int added;
    public int duplicates;
    public int unsupported;
}

[Serializable]
public sealed class CompanionPublicScoreDetailResponse
{
    public string id = string.Empty;
    public string username = string.Empty;
    public int score;
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public int rankPosition = -1;
    public string timestampUtc = string.Empty;
    public bool isGlobalRecord;
    public bool isPersonalBest;
    public bool hasAvatar;
    public string avatarUrl = string.Empty;
    public string selectedTitle = string.Empty;
    public CompanionPublicAchievementInfo featuredAchievement;
    public string presentationAnimationState = string.Empty;
    public int presentationAnimationFps = 10;
    public string[] presentationAnimationFrames = Array.Empty<string>();
}

[Serializable]
public sealed class CompanionPublicUploadInfo
{
    public string id = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
    public string[] availableDifficulties = Array.Empty<string>();
    public float duration;
    public string dateAdded = string.Empty;
    public int plays;
    public int likes;
}

[Serializable]
public sealed class CompanionPublicProfileResponse
{
    public string username = string.Empty;
    public bool hasAvatar;
    public string avatarUrl = string.Empty;
    public string selectedTitle = string.Empty;
    public CompanionPublicAchievementInfo featuredAchievement;
    public int totalPlays;
    public int totalClears;
    public int achievementsCollected;
    public int totalAchievements;
    public List<CompanionPublicAchievementInfo> visibleAchievements = new();
    public CompanionPublicScoreSummary scoreSummary = new();
    public List<CompanionPublicBestScoreInfo> bestScores = new();
    public int uploadCount;
    public List<CompanionPublicUploadInfo> publicUploads = new();
}

[Serializable]
public sealed class CompanionPlayerSearchResult
{
    public string username = string.Empty;
    public bool hasAvatar;
    public string avatarUrl = string.Empty;
    public string selectedTitle = string.Empty;
    public CompanionPublicAchievementInfo featuredAchievement;
    public int totalPlays;
    public int achievementsCollected;
    public int totalAchievements;
}

[Serializable]
public sealed class CompanionPlayerSearchResponse
{
    public string query = string.Empty;
    public List<CompanionPlayerSearchResult> results = new();
}

[Serializable]
public sealed class WeeklyChallenge
{
    public string id = string.Empty;
    public string trackId = string.Empty;
    public string difficulty = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
    public string sourceType = string.Empty;
    public string sourceUrl = string.Empty;
    public string startUtc = string.Empty;
    public string endUtc = string.Empty;
    public bool isActive;
    public string createdByUsername = string.Empty;
    public string createdFrom = "auto";
    public string archivedAt = string.Empty;
}

[Serializable]
public sealed class WeeklyChallengeDatabase
{
    public WeeklyChallenge activeChallenge;
    public List<WeeklyChallenge> archivedChallenges = new();
}

[Serializable]
public sealed class CompanionWeeklyProfileInfo
{
    public string username = string.Empty;
    public bool hasPublicProfile;
    public bool hasAvatar;
    public string avatarUrl = string.Empty;
    public string selectedTitle = string.Empty;
    public CompanionPublicAchievementInfo featuredAchievement;
}

[Serializable]
public sealed class CompanionWeeklyLeaderboardEntry
{
    public int rank;
    public CompanionWeeklyProfileInfo profile = new();
    public int score;
    public string timestampUtc = string.Empty;
}

[Serializable]
public sealed class CompanionWeeklyResponse
{
    public WeeklyChallenge challenge;
    public long timeRemainingSeconds;
    public bool trackAvailable;
    public bool difficultyAvailable;
    public int likesTotal;
    public int totalTimesPlayed;
    public int weeklyBest;
    public int weeklyRank = -1;
    public bool canSelectOnArcade;
    public string status = string.Empty;
}

[Serializable]
public sealed class CompanionWeeklyLeaderboardResponse
{
    public WeeklyChallenge challenge;
    public string mode = "best";
    public List<CompanionWeeklyLeaderboardEntry> rows = new();
}

[Serializable]
public sealed class CompanionWeeklySelectRequest
{
    public string deviceId = string.Empty;
}

[Serializable]
public sealed class CompanionRunHistoryResponse
{
    public string username = string.Empty;
    public List<CompanionScoreRecord> attempts = new();
}

[Serializable]
public sealed class CompanionSkinSelectRequest
{
    public string deviceId = string.Empty;
    public string username = string.Empty;
    public string skinId = string.Empty;
}

[Serializable]
public sealed class CompanionAnimationStateInfo
{
    public string id = string.Empty;
    public int frameCount;
    public string[] frames = Array.Empty<string>();
}

[Serializable]
public sealed class CompanionAnimationSkinInfo
{
    public string id = string.Empty;
    public string displayName = string.Empty;
    public string author = string.Empty;
    public int fps = 10;
    public bool isDefault;
    public bool isPublic;
    public bool isReadOnly;
    public CompanionAnimationStateInfo[] states = Array.Empty<CompanionAnimationStateInfo>();
}

[Serializable]
public sealed class CompanionAnimationCatalogResponse
{
    public bool enabled;
    public string defaultSkinId = string.Empty;
    public string selectedSkinId = string.Empty;
    public CompanionAnimationSkinInfo[] skins = Array.Empty<CompanionAnimationSkinInfo>();
}


[Serializable]
public sealed class CompanionAnimationStateRegistryEntry
{
    public string id = string.Empty;
    public string label = string.Empty;
    public string description = string.Empty;
    public string displayedWhere = string.Empty;
    public string triggeredBy = string.Empty;
    public bool currentlyUsed;
    public bool userVisible;
    public bool normalUploadOption;
}

[Serializable]
public sealed class CompanionAnimationStateRegistryResponse
{
    public CompanionAnimationStateRegistryEntry[] states = Array.Empty<CompanionAnimationStateRegistryEntry>();
}

[Serializable]
public sealed class CompanionSkinMetadata
{
    public string id = string.Empty;
    public string displayName = string.Empty;
    public string author = string.Empty;
    public int fps = 10;
    public bool isDefault;
    public bool isPublic;
    public string ownerDeviceId = string.Empty;
}

[Serializable]
public sealed class CompanionActivePlayerSession
{
    public string sessionId = string.Empty;
    public string joinToken = string.Empty;
    public string deviceId = string.Empty;
    public string username = string.Empty;
    public string joinedAt = string.Empty;
    public string expiresAt = string.Empty;
    public bool isCurrentPlayer;
}

[Serializable]
public sealed class CompanionJoinSessionRequest
{
    public string joinToken = string.Empty;
    public string deviceId = string.Empty;
    public string username = string.Empty;
}

[Serializable]
public sealed class CompanionSessionResponse
{
    public bool success;
    public bool isCurrentPlayer;
    public string message = string.Empty;
    public CompanionActivePlayerSession session;
}

[Serializable]
public sealed class CompanionTrackLikeRequest
{
    public string deviceId = string.Empty;
    public string trackId = string.Empty;
}

[Serializable]
public sealed class CompanionTrackSortRequest
{
    public string deviceId = string.Empty;
    public string sortMode = string.Empty;
}

[Serializable]
public sealed class CompanionDifficultyPlayCount
{
    public string difficulty = string.Empty;
    public int count;
}

[Serializable]
public sealed class CompanionTrackStatsRecord
{
    public string trackId = string.Empty;
    public int totalTimesPlayed;
    public List<CompanionDifficultyPlayCount> timesPlayedByDifficulty = new();
    public int likesTotal;
    public List<string> likedByDeviceIds = new();
    public List<string> likedByUsernames = new();
    public List<string> likedByProfileIds = new();
    public string lastPlayedAt = string.Empty;
    public int weeklyChallengeCount;
    public int featuredCount;
}

[Serializable]
public sealed class CompanionTrackStatsDatabase
{
    public List<CompanionTrackStatsRecord> tracks = new();
}

[Serializable]
public sealed class CompanionTrackLikeResponse
{
    public bool success;
    public string trackId = string.Empty;
    public int likesTotal;
    public bool likedByCurrentDevice;
}

[Serializable]
public sealed class CompanionErrorResponse
{
    public bool success;
    public string error = string.Empty;
}

[Serializable]
public sealed class CompanionUploadAcceptedResponse
{
    public bool ok;
    public string jobId = string.Empty;
    public string trackId = string.Empty;
}

[Serializable]
public sealed class CompanionUploadJobResponse
{
    public bool ok = true;
    public string jobId = string.Empty;
    public string status = "queued";
    public float progress;
    public string message = string.Empty;
    public string trackId = string.Empty;
    public string error = string.Empty;
    public string debugInfo = string.Empty;
}

[Serializable]
public sealed class CompanionCapabilitiesResponse
{
    public bool youtubeImport;
    public int maxUploadMegabytes;
}

[Serializable]
public sealed class CompanionCurrentTrackContext
{
    public string mode = "idle";
    public string selectionType = "none";
    public string screen = string.Empty;
    public bool isActivePlayer;
    public bool isRegisteredUser;
    public string username = string.Empty;
    public CompanionTrackInfo track;
    public string difficulty = string.Empty;
    public List<CompanionLeaderboardEntry> leaderboard = new();
    public int userBest;
    public int userRank = -1;
    public int globalBest;
    public string globalBestName = string.Empty;
    public int personalBest;
    public int personalRank = -1;
    public int lastScore;
    public bool isPersonalBest;
    public bool isGlobalBest;
    public int liveScore;
    public int liveCombo;
    public int liveRank = -1;
    public bool canLike;
    public bool canSortTracks;
    public string dogState = "sleeping";
    public bool downloadAllowed;
    public string sourceUrl = string.Empty;
    public string playlistId = string.Empty;
    public string playlistName = string.Empty;
    public int playlistTrackCount;
    public int playlistPlayableCount;
    public int playlistUnavailableCount;
    public float playlistDuration;
    public int currentPlaylistIndex = -1;
    public string currentPlaylistTrackTitle = string.Empty;
    public string[] playlistTracks = Array.Empty<string>();
    public bool[] playlistTrackAvailable = Array.Empty<bool>();
}

[Serializable]
public sealed class CompanionYouTubeRequest
{
    public string deviceId = string.Empty;
    public string username = string.Empty;
    public string url = string.Empty;
    public string difficulty = string.Empty;
    public string title = string.Empty;
    public string artist = string.Empty;
}

/// <summary>Shared defaults for every analyze_song.py launch path.</summary>
public static class RhythmChartGenerationDefaults
{
    public const string DefaultDemucsModel = "htdemucs";

    private static readonly string[] EasyTypes = { "A", "B", "A_B" };
    private static readonly string[] MediumTypes = { "A", "B", "A_B", "UP", "DOWN" };
    private static readonly string[] HardTypes =
    {
        "A", "B", "A_B", "UP", "DOWN", "A_UP", "A_DOWN", "B_UP", "B_DOWN"
    };

    public sealed class AnalyzerOptions
    {
        public bool studioAccuracy = true;
        public bool useDemucs = true;
        public string demucsModel = DefaultDemucsModel;
        public float beatTightness = 300f;
        public float tempoScanStep = 0.1f;
        public float phaseScanStep = 0.002f;
    }

    public static string[] GetAllowedTypesForDifficulty(string difficulty)
    {
        string[] source = NormalizeDifficulty(difficulty) switch
        {
            "medium" => MediumTypes,
            "hard" => HardTypes,
            _ => EasyTypes
        };
        return (string[])source.Clone();
    }

    public static string GetAllowedTypesCsv(string difficulty)
    {
        return string.Join(",", GetAllowedTypesForDifficulty(difficulty));
    }

    public static AnalyzerOptions GetDefaultAnalyzerOptions()
    {
        return new AnalyzerOptions();
    }

    public static string GetChartFileNameForDifficulty(string difficulty)
    {
        return "chart_" + NormalizeDifficulty(difficulty) + ".json";
    }

    public static string NormalizeDifficulty(string difficulty)
    {
        string normalized = difficulty?.Trim().ToLowerInvariant() ?? string.Empty;
        return normalized is "easy" or "medium" or "hard" ? normalized : "easy";
    }
}
