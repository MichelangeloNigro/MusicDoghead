using System;
using System.Collections;
using UnityEngine;

public partial class RhythmCameraDirector
{
    public void DebugPlayOrbit()
    {
        if (cinematicRunning || character == null || shots == null || shots.Length == 0)
            return;

        if (stopCameraMovesAfterSongEnd && songEnded)
            return;

        if (!openingOrbitPlayed && playOpeningOrbit || GetSongTimeRemaining() >= minimumSongTimeRemainingForCameraMove)
            activeCinematic = StartCoroutine(Play3DOrbit());
    }

    public void DebugPlayPauseOrbit()
    {
        DebugPlayOrbit();
    }

    public float PlaylistTransitionDuration => orbitDuration;

    /// <summary>
    /// Starts the opening orbit and returns the real-time delay before gameplay should begin.
    /// Returns zero when no orbit can be played, so callers never delay a track for a missing camera setup.
    /// </summary>
    public float BeginOpeningOrbitForGameplay()
    {
        if (!playOpeningOrbit || cinematicRunning || character == null || shots == null || shots.Length == 0)
            return 0f;

        DebugPlayOrbit();
        if (!cinematicRunning)
            return 0f;

        // The song starts before the orbit's final frames. Claim the opening orbit now
        // so LateUpdate does not start another one when the chart becomes active.
        openingOrbitPlayed = true;
        preparingGameplayOrbit = true;
        return orbitDuration * gameplayStartOrbitProgress;
    }

    public void DebugChangeShot()
    {
        if (cinematicRunning || character == null || shots == null || shots.Length == 0)
            return;

        if (stopCameraMovesAfterSongEnd && songEnded)
            return;

        activeCinematic = StartCoroutine(TransitionToShot(GetDifferentRandomShot()));
    }

    public void PreviewShot(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length || character == null)
            return;

        EnsureCameraInitialized();
        ApplyShot(shots[index]);
    }

    public void PreviewDefaultShot()
    {
        if (character == null)
            return;

        EnsureCameraInitialized();
        ApplyShot(defaultOrbitShot);
    }

    public bool CaptureCurrentCameraToShot(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length || character == null)
            return false;

        EnsureCameraInitialized();
        string shotName = shots[index] != null ? shots[index].name : $"Shot {index + 1}";
        RhythmCameraShot captured = ShotFromPose(
            new RhythmCameraPose(transform.position, transform.rotation, GetCurrentRawZoom()));
        captured.name = shotName;
        shots[index] = captured;
        return true;
    }

    public int AddShotFromCurrentCamera()
    {
        if (character == null)
            return -1;

        EnsureCameraInitialized();
        RhythmCameraShot captured = ShotFromPose(
            new RhythmCameraPose(transform.position, transform.rotation, GetCurrentRawZoom()));
        int index = shots?.Length ?? 0;
        captured.name = $"Custom Shot {index + 1}";
        Array.Resize(ref shots, index + 1);
        shots[index] = captured;
        return index;
    }

    public bool ResetShotToDefault(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length)
            return false;

        shots[index] = CreateDefaultShot(index);
        return true;
    }

    private static RhythmCameraShot CreateDefaultShot(int index)
    {
        return index switch
        {
            0 => new RhythmCameraShot { name = "Low Left", yaw = -18f, pitch = -18f, roll = -5f, distance = 9f, zoom = 0.8f, framingOffset = new Vector2(2.2f, -0.4f) },
            1 => new RhythmCameraShot { name = "High Wide", yaw = 15f, pitch = 24f, roll = 4f, distance = 13f, zoom = 1.3f, framingOffset = new Vector2(2.5f, 0.5f) },
            2 => new RhythmCameraShot { name = "Front Close", yaw = 0f, pitch = 2f, roll = 0f, distance = 7f, zoom = 0.65f, framingOffset = new Vector2(2f, 0f) },
            3 => new RhythmCameraShot { name = "Back Right", yaw = 165f, pitch = 10f, roll = 8f, distance = 11f, zoom = 1.05f, framingOffset = new Vector2(-2f, 0.2f) },
            4 => new RhythmCameraShot { name = "Tilted Wide", yaw = -35f, pitch = 15f, roll = -12f, distance = 14f, zoom = 1.4f, framingOffset = new Vector2(2.8f, 0.4f) },
            _ => new RhythmCameraShot { name = $"Shot {index + 1}" }
        };
    }

    public string GetShotName(int index)
    {
        if (shots == null || index < 0 || index >= shots.Length)
            return $"Shot {index + 1}";

        return string.IsNullOrWhiteSpace(shots[index].name) ? $"Shot {index + 1}" : shots[index].name;
    }
}
