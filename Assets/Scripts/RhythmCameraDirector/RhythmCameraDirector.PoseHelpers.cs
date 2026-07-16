using System;
using System.Collections;
using UnityEngine;

public partial class RhythmCameraDirector
{
    private void EnsureCameraInitialized()
    {
        if (controlledCamera != null)
            return;

        controlledCamera = GetComponent<Camera>();
        baseOrthographicSize = controlledCamera.orthographicSize;
        baseFieldOfView = controlledCamera.fieldOfView;
    }

    private void ApplyShot(RhythmCameraShot shot)
    {
        ApplyPose(EvaluateShotPose(shot));
    }

    private RhythmCameraPose EvaluateShotPose(RhythmCameraShot shot)
    {
        Quaternion orbitRotation = Quaternion.Euler(shot.pitch, shot.yaw, 0f);
        Vector3 position = character.position - orbitRotation * Vector3.forward * shot.distance;
        Quaternion lookRotation = Quaternion.LookRotation(character.position - position, orbitRotation * Vector3.up);
        lookRotation *= Quaternion.AngleAxis(shot.roll, Vector3.forward);

        position += lookRotation * Vector3.right * shot.framingOffset.x;
        position += lookRotation * Vector3.up * shot.framingOffset.y;

        return new RhythmCameraPose(position, lookRotation, shot.zoom);
    }

    private void ApplyPose(RhythmCameraPose pose)
    {
        transform.SetPositionAndRotation(pose.position, pose.rotation);
        float zoomWithSectionCue = pose.zoom * currentSectionZoom;

        if (controlledCamera.orthographic)
            controlledCamera.orthographicSize = baseOrthographicSize * zoomWithSectionCue;
        else
            controlledCamera.fieldOfView = baseFieldOfView * zoomWithSectionCue;
    }

    private float GetCurrentRawZoom()
    {
        float currentZoom = controlledCamera.orthographic
            ? controlledCamera.orthographicSize / baseOrthographicSize
            : controlledCamera.fieldOfView / baseFieldOfView;

        return currentZoom / Mathf.Max(0.001f, currentSectionZoom);
    }

    private static RhythmCameraPose LerpPose(RhythmCameraPose from, RhythmCameraPose to, float t)
    {
        return new RhythmCameraPose(
            Vector3.Lerp(from.position, to.position, t),
            Quaternion.Slerp(from.rotation, to.rotation, t),
            Mathf.Lerp(from.zoom, to.zoom, t)
        );
    }

    private RhythmCameraShot ApproximateCurrentShot()
    {
        return ShotFromPose(new RhythmCameraPose(transform.position, transform.rotation, GetCurrentRawZoom()));
    }

    private RhythmCameraShot ShotFromPose(RhythmCameraPose pose)
    {
        Vector3 fromCharacter = pose.position - character.position;
        float distance = Mathf.Max(0.1f, fromCharacter.magnitude);
        Quaternion direction = Quaternion.LookRotation(-fromCharacter.normalized, Vector3.up);
        Vector3 euler = direction.eulerAngles;

        return new RhythmCameraShot
        {
            name = "Current",
            yaw = NormalizeAngle(euler.y),
            pitch = NormalizeAngle(euler.x),
            roll = NormalizeAngle(pose.rotation.eulerAngles.z),
            distance = distance,
            zoom = pose.zoom,
            framingOffset = Vector2.zero
        };
    }

    private RhythmCameraShot GetDifferentRandomShot()
    {
        if (shots == null || shots.Length == 0)
            return defaultOrbitShot.Copy();

        if (shots.Length == 1)
        {
            lastShotIndex = 0;
            return shots[0].Copy();
        }

        int index;
        do
        {
            index = UnityEngine.Random.Range(0, shots.Length);
        }
        while (index == lastShotIndex);

        lastShotIndex = index;
        return shots[index].Copy();
    }

    private static RhythmCameraShot LerpShot(RhythmCameraShot from, RhythmCameraShot to, float t)
    {
        return new RhythmCameraShot
        {
            name = to.name,
            yaw = Mathf.LerpAngle(from.yaw, to.yaw, t),
            pitch = Mathf.LerpAngle(from.pitch, to.pitch, t),
            roll = Mathf.LerpAngle(from.roll, to.roll, t),
            distance = Mathf.Lerp(from.distance, to.distance, t),
            zoom = Mathf.Lerp(from.zoom, to.zoom, t),
            framingOffset = Vector2.Lerp(from.framingOffset, to.framingOffset, t)
        };
    }

    private static float Smooth01(float value)
    {
        value = Mathf.Clamp01(value);
        return value * value * (3f - 2f * value);
    }

    private static float NormalizeAngle(float angle)
    {
        return angle > 180f ? angle - 360f : angle;
    }
}
