using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public partial class RhythmGameController
{
    [Header("Debug")]
    public bool showDebugGizmos = true;
    public bool showHitWindowGizmo = true;
    public bool showObstacleDebugLabels = true;
    public bool showRuntimeObstacleInputLabels = true;
    public bool debugFreestyle = true;
    public bool debugInputLock = false;
    [HideInInspector] public bool debugAutoPerfectNotes = false;
    public float debugHitRadius = 0.35f;
    public Color debugSpawnColor = Color.gray;
    public Color debugHitColor = Color.cyan;
    public Color debugTravelLineColor = Color.white;

    public void SetRuntimeObstacleLabelsVisible(bool visible)
    {
        showRuntimeObstacleInputLabels = visible;

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle != null)
                obstacle.SetRuntimeDebugLabelVisible(visible);
        }
    }

    public void DebugEndSongImmediately()
    {
        if (songEndRaised)
            return;

        StopSongWithoutReset();
        songEndRaised = true;
        SongEnded?.Invoke();
    }

    public void DebugPerfectClearRemainingSong()
    {
        if (chart?.events == null || scoreSystem == null)
            return;

        foreach (RhythmObstacle obstacle in activeObstacles.ToArray())
        {
            if (obstacle == null || obstacle.Resolved)
                continue;

            scoreSystem.RegisterJudgement(
                RhythmJudgement.Perfect,
                obstacle.Type,
                0f,
                perfectWindow,
                goodWindow,
                badWindow
            );
        }

        for (int i = nextEventIndex; i < chart.events.Count; i++)
        {
            scoreSystem.RegisterJudgement(
                RhythmJudgement.Perfect,
                chart.events[i].type,
                0f,
                perfectWindow,
                goodWindow,
                badWindow
            );
        }

        nextEventIndex = chart.events.Count;
        DebugEndSongImmediately();
    }

    private void ProcessDebugAutoPerfectNotes(float songTime)
    {
        if (!debugAutoPerfectNotes)
            return;

        foreach (RhythmObstacle obstacle in activeObstacles.ToArray())
        {
            if (obstacle == null || obstacle.Resolved || songTime < obstacle.HitTime)
                continue;

            // Follow the same press and hit path as a perfectly timed player input.
            InputPressed?.Invoke(obstacle.Type);
            HitObstacle(obstacle, obstacle.HitTime);

            if (!started)
                return;
        }
    }

    private void StopSongWithoutReset()
    {
        if (audioSource != null)
        {
            audioSource.Stop();
            ApplyAudioTime(0f);
        }

        for (int i = activeObstacles.Count - 1; i >= 0; i--)
        {
            if (activeObstacles[i] != null)
                Destroy(activeObstacles[i].gameObject);
        }

        activeObstacles.Clear();
        nextEventIndex = 0;
        LastResolvedSongTime = 0f;
        CurrentSection = null;
        runtimeStatePrepared = false;
        started = false;
        SongStopped?.Invoke();
    }

    private void OnDrawGizmos()
    {
        if (!RhythmDebugManager.SceneGizmosEnabled(showDebugGizmos))
            return;

        if (spawnPoint != null)
        {
            Gizmos.color = debugSpawnColor;
            Gizmos.DrawWireSphere(spawnPoint.position, 0.25f);
            Gizmos.DrawLine(spawnPoint.position + Vector3.up * 0.5f, spawnPoint.position + Vector3.down * 0.5f);
        }

        if (hitPoint != null)
        {
            Gizmos.color = debugHitColor;
            Gizmos.DrawWireSphere(hitPoint.position, debugHitRadius);
            Gizmos.DrawLine(hitPoint.position + Vector3.up * 1f, hitPoint.position + Vector3.down * 1f);
            Gizmos.DrawLine(hitPoint.position + Vector3.left * 0.35f, hitPoint.position + Vector3.right * 0.35f);
        }

        if (spawnPoint != null && hitPoint != null)
        {
            Gizmos.color = debugTravelLineColor;
            Gizmos.DrawLine(spawnPoint.position, hitPoint.position);
        }

        if (!RhythmDebugManager.HitWindowGizmoEnabled(showHitWindowGizmo) || hitPoint == null)
            return;

        Gizmos.color = new Color(0f, 1f, 1f, 0.25f);
        Gizmos.DrawWireCube(hitPoint.position, new Vector3(0.15f, 3f, 0.15f));
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (!RhythmDebugManager.SceneGizmosEnabled(showDebugGizmos) ||
            !RhythmDebugManager.ObstacleGizmoLabelsEnabled(showObstacleDebugLabels))
            return;

        if (activeObstacles == null)
            return;

        float songTime = 0f;

        if (Application.isPlaying && audioSource != null)
            songTime = audioSource.time;

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle == null)
                continue;

            float diff = obstacle.HitTime - songTime;
            string label =
                $"{obstacle.Type}\n" +
                $"hit: {obstacle.HitTime:0.000}s\n" +
                $"in: {diff:0.000}s";

            Handles.Label(obstacle.transform.position + Vector3.up * 0.5f, label);
        }
    }
#endif
}
