using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public partial class RhythmGameController
{
    private float GetTravelTimeForEvent(RhythmEvent rhythmEvent)
    {
        if (rhythmEvent.travelTime > 0f)
            return rhythmEvent.travelTime;

        return travelTime;
    }
    //Here the next note to be played is decided going by index number in the list, this is not right.
    private void SpawnDueObstacles(float songTime)
    {
        while (nextEventIndex < chart.eventsPerTime.Count)
        {
            RhythmEvent rhythmEvent = chart.eventsPerTime[nextEventIndex];

            float eventTravelTime = GetTravelTimeForEvent(rhythmEvent);
            float spawnTime = rhythmEvent.time - eventTravelTime;
            if (songTime < spawnTime)
                break;

            SpawnObstacle(rhythmEvent);

            nextEventIndex++;
        }
    }

    private void SpawnObstacle(RhythmEvent rhythmEvent)
    {
        if (prefabSet == null)
        {
            Debug.LogError("No obstacle prefab set assigned.");
            return;
        }

        if (spawnPoint == null || hitPoint == null)
        {
            Debug.LogError("Spawn Point and Hit Point must both be assigned.");
            return;
        }

        GameObject prefab = prefabSet.GetPrefab(rhythmEvent.type);

        if (prefab == null)
        {
            Debug.LogWarning($"No prefab assigned for obstacle type: {rhythmEvent.type}");
            return;
        }

        Vector3 spawnPosition = spawnPoint.position + GetLaneOffset(rhythmEvent.type);
        Vector3 hitPosition = hitPoint.position + GetLaneOffset(rhythmEvent.type);

        GameObject instance = Instantiate(
            prefab,
            spawnPosition,
            Quaternion.identity,
            obstacleParent
        );

        RhythmObstacle obstacle = instance.GetComponent<RhythmObstacle>();

        if (obstacle == null)
        {
            obstacle = instance.AddComponent<RhythmObstacle>();
        }

        float eventTravelTime = GetTravelTimeForEvent(rhythmEvent);

        obstacle.Initialize(
            rhythmEvent,
            spawnPosition,
            hitPosition,
            eventTravelTime
        );

        obstacle.SetRuntimeDebugLabel(GetRuntimeInputLabel(rhythmEvent.type));
        // Store only the controller/local preference here. RhythmDebugManager is
        // checked every time the label draws, so existing obstacles respond when
        // debug is disabled and re-enabled.
        obstacle.SetRuntimeDebugLabelVisible(showRuntimeObstacleInputLabels);

        activeObstacles.Add(obstacle);
    }

    private string GetRuntimeInputLabel(string type)
    {
        string a = buttonAKey.ToString();
        string b = buttonBKey.ToString();
        string up = upKey == KeyCode.UpArrow ? "↑" : upKey.ToString();
        string down = downKey == KeyCode.DownArrow ? "↓" : downKey.ToString();

        switch (type)
        {
            case "A": return a;
            case "B": return b;
            case "UP": return up;
            case "DOWN": return down;
            case "A_B": return $"{a}+{b}";
            case "A_UP": return $"{a}+{up}";
            case "A_DOWN": return $"{a}+{down}";
            case "B_UP": return $"{b}+{up}";
            case "B_DOWN": return $"{b}+{down}";
            default: return type;
        }
    }

    private Vector3 GetLaneOffset(string type)
    {
        // Keep the method as the single extension point for future lane layouts.
        return Vector3.zero;
    }

    private void UpdateActiveObstacles(float songTime)
    {
        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle != null && !obstacle.Resolved)
            {
                obstacle.UpdatePosition(songTime);
            }
        }
    }
}
