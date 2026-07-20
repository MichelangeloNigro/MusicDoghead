using System;
using System.Collections.Generic;

[Serializable]
public sealed class CompanionGameState
{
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
    public string dogState = "sleeping";
    public float volume = 1f;
}

[Serializable]
public sealed class CompanionLeaderboardEntry
{
    public int position;
    public string username = string.Empty;
    public int score;
}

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
    public string uploaderUsername = string.Empty;

    [NonSerialized] public string leaderboardKey = string.Empty;
    [NonSerialized] public string uploaderDeviceId = string.Empty;
    [NonSerialized] public string audioFilePath = string.Empty;
    [NonSerialized] public List<CompanionDifficultyLeaderboard> leaderboards = new();
}

/// <summary>A plain-data snapshot copied from Unity objects on the main thread.</summary>
public sealed class CompanionRuntimeSnapshot
{
    public CompanionGameState state = new();
    public List<CompanionTrackInfo> tracks = new();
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
    public List<CompanionLeaderboardEntry> entries = new();
    public int currentUserPosition = -1;
}

[Serializable]
public sealed class CompanionScoreRecord
{
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public int score;
    public int rankPosition;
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
    public List<CompanionScoreRecord> scores = new();
    public List<CompanionUploadRecord> uploads = new();
}

[Serializable]
public sealed class CompanionUserRecord
{
    public string deviceId = string.Empty;
    public string username = string.Empty;
    public string firstSeen = string.Empty;
    public string lastSeen = string.Empty;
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
public sealed class CompanionDogAnimationFrames
{
    public string[] sleeping = Array.Empty<string>();
    public string[] running = Array.Empty<string>();
}

[Serializable]
public sealed class CompanionDogAnimationConfigResponse
{
    public bool enabled;
    public int fps = 10;
    public CompanionDogAnimationFrames animations = new();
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
