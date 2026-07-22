using UnityEngine;

public partial class RhythmArcadeFlow
{
    private RunAttempt activeRunAttempt;
    private string lastCompletedAttemptId = string.Empty;

    private void BeginRunHistory(string trackId, string trackTitle, string difficulty)
    {
        CompleteRunHistory(RunEndReason.Aborted);
        activeRunAttempt = companionServer != null ? companionServer.BeginRunAttempt(trackId, trackTitle, difficulty) : null;
    }

    private void CompleteRunHistory(RunEndReason reason)
    {
        if (activeRunAttempt == null || companionServer == null) return;
        float duration = gameController != null ? gameController.SongDuration : 0f;
        float progress = duration > 0f && gameController != null ? Mathf.Clamp01(gameController.SongTime / duration) : 0f;
        if (reason == RunEndReason.Cleared) progress = 1f;
        lastCompletedAttemptId = companionServer.CompleteRunAttempt(
            activeRunAttempt, reason, progress,
            scoreSystem != null ? scoreSystem.hiddenScore : 0,
            scoreSystem != null ? scoreSystem.highestStreak : 0,
            scoreSystem != null ? scoreSystem.runPerfectCount : 0,
            scoreSystem != null ? scoreSystem.runGoodCount : 0,
            scoreSystem != null ? scoreSystem.runBadCount : 0,
            scoreSystem != null ? scoreSystem.runMissCount : 0,
            evolutionSystem != null ? evolutionSystem.CurrentForm.ToString() : string.Empty);
        activeRunAttempt = null;
    }

    private void MarkLastRunAsLeaderboardScore()
    {
        companionServer?.MarkRunAttemptAsLeaderboardScore(lastCompletedAttemptId);
    }

    private void PrepareWeeklyScoreNotification()
    {
        companionServer?.PrepareWeeklyScoreNotification(lastCompletedAttemptId);
    }
}
