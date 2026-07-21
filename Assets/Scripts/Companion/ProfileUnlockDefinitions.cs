using System;
using System.Collections.Generic;
using UnityEngine;

public enum UnlockMatchMode { All, Any }
public enum UnlockConditionType { RunCount, RunMetric, AggregateRunMetric, ProfileMetric, RecordMetric }
public enum UnlockComparison { Equals, NotEquals, AtLeast, AtMost, GreaterThan, LessThan, Exists }
public enum UnlockAggregation { Sum, Count, Max, Min, Average }
public enum UnlockRunMetric { Score, MaxCombo, PerfectCount, GoodCount, BadCount, MissCount, ProgressNormalized }
public enum UnlockProfileMetric
{
    TotalPlays, TotalClears, TotalFails, TotalQuits, PlayableUploadCount, TotalUploadCount,
    FailedUploadCount, TotalLikesReceived, AchievementsUnlockedCount, TitlesUnlockedCount,
    CustomAnimationSkinCount, CustomAnimationStateCount,
    // Appended to preserve the serialized numeric values of existing definition assets.
    TotalAborted
}
public enum UnlockRecordMetric { GlobalRecordsHeld, GlobalRecordsEverAchieved, PersonalBestCount, BestGlobalRank, BestScoreOnTrack }
public enum RunEndReason { Cleared, Failed, Quit, Aborted }
public enum RunEndReasonFilter { Any, AnyNonAborted, Cleared, Failed, Quit, Aborted }

[Serializable]
public sealed class UnlockRequirement
{
    public UnlockConditionType conditionType;
    public UnlockComparison comparison = UnlockComparison.AtLeast;
    public double value = 1;
    public UnlockRunMetric metric;
    public UnlockAggregation aggregation = UnlockAggregation.Sum;
    public UnlockProfileMetric profileMetric;
    public UnlockRecordMetric recordMetric;
    public string trackId = string.Empty;
    public string difficulty = string.Empty;
    public RunEndReasonFilter endReason = RunEndReasonFilter.AnyNonAborted;
    [Range(0f, 1f)] public float minProgressNormalized;
    [Range(0f, 1f)] public float maxProgressNormalized;
    public bool weeklyOnly;
    public bool includeAborted;
}

[Serializable]
public sealed class UnlockConditionGroup
{
    public UnlockMatchMode matchMode = UnlockMatchMode.All;
    public List<UnlockRequirement> requirements = new();
}

public abstract class ProfileUnlockDefinition : ScriptableObject
{
    public string id = string.Empty;
    public string displayName = string.Empty;
    [TextArea] public string description = string.Empty;
    public Sprite icon;
    public bool hiddenUntilUnlocked;
    public int sortOrder;
    public UnlockConditionGroup unlockConditionGroup = new();
}

[CreateAssetMenu(fileName = "PlayerTitle", menuName = "Dogbeat/Profile/Player Title")]
public sealed class PlayerTitleDefinition : ProfileUnlockDefinition
{
    public Color color = Color.white;
}

[CreateAssetMenu(fileName = "Achievement", menuName = "Dogbeat/Profile/Achievement")]
public sealed class AchievementDefinition : ProfileUnlockDefinition { }

[Serializable]
public sealed class RunAttempt
{
    public string attemptId = string.Empty;
    public string username = string.Empty;
    public string profileId = string.Empty;
    public string trackId = string.Empty;
    public string trackTitle = string.Empty;
    public string difficulty = string.Empty;
    public string startedAtUtc = string.Empty;
    public string endedAtUtc = string.Empty;
    public RunEndReason endReason;
    [Range(0f, 1f)] public float progressNormalized;
    public int score;
    public int maxCombo;
    public int perfectCount;
    public int goodCount;
    public int badCount;
    public int missCount;
    public string finalForm = string.Empty;
    public bool wasQrRegistered;
    public bool wasWeeklyChallenge;
    public string weeklyChallengeId = string.Empty;
    public bool isLeaderboardScore;
}

[Serializable]
public sealed class RunAttemptDatabase
{
    public List<RunAttempt> attempts = new();
}
