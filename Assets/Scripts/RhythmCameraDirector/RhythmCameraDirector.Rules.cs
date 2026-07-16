using System;
using System.Collections;
using UnityEngine;

public partial class RhythmCameraDirector
{
    private bool CanMoveCamera()
    {
        if (!openingOrbitPlayed && playOpeningOrbit)
            return false;

        if (gameController.SongTime < minimumSongTimeBeforeSectionCuts)
            return false;

        if (GetSongTimeRemaining() < minimumSongTimeRemainingForCameraMove)
            return false;

        if (Time.time - lastCameraMoveTime < minimumSecondsBetweenShots)
            return false;

        if (avoidAngleCutsNearObstacles && HasObstacleNearAngleCut())
            return false;

        return true;
    }

    private float GetSongTimeRemaining()
    {
        float duration = gameController != null ? gameController.SongDuration : 0f;
        if (duration <= 0f)
            return float.PositiveInfinity;

        return Mathf.Max(0f, duration - gameController.SongTime);
    }

    private bool HasObstacleNearAngleCut()
    {
        if (gameController.ActiveObstacleCount > 0)
            return true;

        if (gameController.TimeUntilNextObstacle < minimumSecondsUntilNextObstacleForAngleCut)
            return true;

        float secondsSinceLastResolved = gameController.SongTime - gameController.LastResolvedSongTime;
        return secondsSinceLastResolved < minimumSecondsAfterResolvedObstacleForAngleCut;
    }

    private void UpdateSectionZoomCue()
    {
        if (!useSectionZoomCue || gameController == null || !gameController.IsStarted)
        {
            currentSectionZoom = Mathf.Lerp(currentSectionZoom, 1f, 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, sectionZoomSmoothSeconds)));
            return;
        }

        float targetZoom = GetTargetSectionZoom(GetCurrentSectionType());
        float t = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, sectionZoomSmoothSeconds));
        currentSectionZoom = Mathf.Lerp(currentSectionZoom, targetZoom, t);
    }

    private float GetTargetSectionZoom(string sectionType)
    {
        switch (sectionType)
        {
            case "calm": return calmSectionZoom;
            case "chorus": return chorusSectionZoom;
            case "chaotic": return chaoticSectionZoom;
            case "normal":
            default: return normalSectionZoom;
        }
    }

    private string GetCurrentSectionType()
    {
        return gameController.CurrentSection != null ? gameController.CurrentSection.type : string.Empty;
    }

    private bool IsLongGameplayPause()
    {
        if (songEnded)
            return false;

        if (GetSongTimeRemaining() < minimumSongTimeRemainingForCameraMove)
            return false;

        if (preventPauseOrbitAfterFinalObstacle && float.IsPositiveInfinity(gameController.TimeUntilNextObstacle))
            return false;

        float silenceTime = Mathf.Max(0f, gameController.SongTime - gameController.LastResolvedSongTime);
        return gameController.ActiveObstacleCount == 0 &&
               gameController.TimeUntilNextObstacle > minimumPauseTimeRemaining &&
               silenceTime >= longPauseDelay;
    }
}
