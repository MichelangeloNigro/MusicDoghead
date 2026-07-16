using System;
using System.Collections;
using UnityEngine;

public partial class RhythmCameraDirector
{
    private void CutToShot(RhythmCameraShot targetShot)
    {
        persistentShot = targetShot.Copy();
        directedPoseActive = true;
        lastCameraMoveTime = Time.time;
        ApplyShot(persistentShot);
    }

    private IEnumerator TransitionToShot(RhythmCameraShot targetShot)
    {
        cinematicRunning = true;
        RhythmCameraShot startShot = directedPoseActive ? persistentShot.Copy() : ApproximateCurrentShot();

        for (float elapsed = 0f; elapsed < shotTransitionDuration; elapsed += Time.deltaTime)
        {
            ApplyShot(LerpShot(startShot, targetShot, Smooth01(elapsed / shotTransitionDuration)));
            yield return null;
        }

        persistentShot = targetShot.Copy();
        directedPoseActive = true;
        lastCameraMoveTime = Time.time;
        ApplyShot(persistentShot);
        cinematicRunning = false;
        activeCinematic = null;
    }

    private IEnumerator Play3DOrbit()
    {
        cinematicRunning = true;
        bool isOpeningOrbit = !openingOrbitPlayed && playOpeningOrbit;

        if (isOpeningOrbit && openingOrbitStartsFromCurrentCameraPose)
        {
            yield return PlayOpeningOrbitFromCurrentTransform();
            yield break;
        }

        RhythmCameraShot current = directedPoseActive ? persistentShot.Copy() : ApproximateCurrentShot();
        RhythmCameraShot start = defaultOrbitShot.Copy();
        RhythmCameraShot landing = GetDifferentRandomShot();
        float landingSweep = CalculateLandingSweep(start.yaw, landing.yaw);

        if (!isOpeningOrbit)
        {
            for (float elapsed = 0f; elapsed < returnToDefaultDuration; elapsed += Time.deltaTime)
            {
                ApplyShot(LerpShot(current, start, Smooth01(elapsed / returnToDefaultDuration)));
                yield return null;
            }
        }

        ApplyShot(start);

        for (float elapsed = 0f; elapsed < orbitDuration; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / orbitDuration);
            float orbitT = Smooth01(t);
            float closePulse = Mathf.Sin(orbitT * Mathf.PI);
            float direction = Mathf.Sign(landingSweep);
            RhythmCameraShot pose = landing.Copy();
            pose.yaw = start.yaw + landingSweep * orbitT;
            pose.pitch = Mathf.LerpAngle(start.pitch, landing.pitch, orbitT) + Mathf.Sin(orbitT * Mathf.PI * 2f) * orbitPitchAmount;
            pose.roll = Mathf.LerpAngle(start.roll, landing.roll, orbitT) + Mathf.Sin(orbitT * Mathf.PI) * 14f * direction;
            float baseDistance = Mathf.Lerp(start.distance, landing.distance, orbitT);
            float baseZoom = Mathf.Lerp(start.zoom, landing.zoom, orbitT);
            pose.distance = Mathf.Max(baseDistance * 0.82f, Mathf.Lerp(baseDistance, baseDistance * 0.7f, closePulse));
            pose.zoom = Mathf.Max(baseZoom * 0.85f, Mathf.Lerp(baseZoom, orbitClosestZoom, closePulse));
            pose.framingOffset = Vector2.Lerp(start.framingOffset, landing.framingOffset, orbitT) * (1f - closePulse * 0.85f);

            ApplyShot(pose);
            yield return null;
        }

        ApplyShot(landing);
        FinishOrbit(landing, false);
    }

    private IEnumerator PlayOpeningOrbitFromCurrentTransform()
    {
        Vector3 center = character.position;
        Vector3 startOffset = transform.position - center;
        float startDistance = Mathf.Max(0.1f, startOffset.magnitude);
        float startZoom = GetCurrentRawZoom();
        RhythmCameraShot landing = GetDifferentRandomShot();
        RhythmCameraShot start = ShotFromPose(new RhythmCameraPose(transform.position, transform.rotation, startZoom));
        float landingSweep = CalculateLandingSweep(start.yaw, landing.yaw);

        for (float elapsed = 0f; elapsed < orbitDuration; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / orbitDuration);
            float orbitT = Smooth01(t);
            float closePulse = Mathf.Sin(orbitT * Mathf.PI);
            float direction = Mathf.Sign(landingSweep);
            RhythmCameraShot pose = landing.Copy();
            pose.yaw = start.yaw + landingSweep * orbitT;
            pose.pitch = Mathf.LerpAngle(start.pitch, landing.pitch, orbitT) + Mathf.Sin(orbitT * Mathf.PI * 2f) * orbitPitchAmount;
            pose.roll = Mathf.LerpAngle(start.roll, landing.roll, orbitT) + Mathf.Sin(orbitT * Mathf.PI) * 14f * direction;
            float baseDistance = Mathf.Lerp(startDistance, landing.distance, orbitT);
            float baseZoom = Mathf.Lerp(startZoom, landing.zoom, orbitT);
            pose.distance = Mathf.Max(baseDistance * 0.82f, Mathf.Lerp(baseDistance, baseDistance * 0.7f, closePulse));
            pose.zoom = Mathf.Max(baseZoom * 0.85f, Mathf.Lerp(baseZoom, orbitClosestZoom, closePulse));
            pose.framingOffset = Vector2.Lerp(start.framingOffset, landing.framingOffset, orbitT) * (1f - closePulse * 0.85f);
            ApplyShot(pose);
            yield return null;
        }

        ApplyShot(landing);
        FinishOrbit(landing, false);
    }

    private float CalculateLandingSweep(float startYaw, float landingYaw)
    {
        float shortest = Mathf.DeltaAngle(startYaw, landingYaw);
        float backness = Mathf.Abs(shortest) / 180f;
        float desiredMagnitude = Mathf.Lerp(Mathf.Clamp(orbitDegrees, 240f, 360f), 180f, backness);
        float bestSweep = shortest;
        float bestError = float.PositiveInfinity;

        // Equivalent landing angles let us choose a long route for front shots
        // and a half orbit for rear shots while ending exactly on the preset.
        for (int turns = -2; turns <= 2; turns++)
        {
            float candidate = shortest + turns * 360f;
            if (Mathf.Abs(candidate) < 90f)
                continue;

            float error = Mathf.Abs(Mathf.Abs(candidate) - desiredMagnitude);
            if (error < bestError)
            {
                bestError = error;
                bestSweep = candidate;
            }
        }

        return bestSweep;
    }

    private void FinishOrbit(RhythmCameraShot landing, bool applyLandingShot = true)
    {
        persistentShot = landing.Copy();
        directedPoseActive = true;
        openingOrbitPlayed = true;
        lastCameraMoveTime = Time.time;

        if (applyLandingShot)
            ApplyShot(persistentShot);

        cinematicRunning = false;
        activeCinematic = null;
    }
}
