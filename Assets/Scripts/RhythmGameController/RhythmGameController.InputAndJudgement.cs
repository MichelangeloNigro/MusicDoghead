using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public partial class RhythmGameController
{
    private bool IsInputLocked()
    {
        return useInputLock && Time.time < inputLockedUntil;
    }

    private void LockInputForAction(string inputType)
    {
        if (!useInputLock)
            return;

        float lockTime = inputType.Contains("_")
            ? comboActionLockTime
            : defaultActionLockTime;

        inputLockedUntil = Time.time + lockTime;

        if (RhythmDebugManager.ShouldLogInputLock(debugInputLock))
        {
            Debug.Log($"Input locked for {lockTime:0.000}s after {inputType}");
        }
    }
    private void PlayObstacleSuccessSfx(string obstacleType)
    {
        if (obstacleSfxSet == null || sfxAudioSource == null)
            return;

        AudioClip clip = obstacleSfxSet.GetSuccessClip(obstacleType);

        if (clip == null)
            return;

        sfxAudioSource.PlayOneShot(clip, sfxVolume);
    }

    private void PlayObstacleFailSfx(string obstacleType)
    {
        if (obstacleSfxSet == null || sfxAudioSource == null)
            return;

        AudioClip clip = obstacleSfxSet.GetFailClip(obstacleType);

        if (clip == null)
            return;

        sfxAudioSource.PlayOneShot(clip, sfxVolume);
    }

    private void HandleInput(float songTime)
    {
        if (IsInputLocked())
            return;
        bool pressedA = Input.GetKeyDown(buttonAKey);
        bool pressedB = Input.GetKeyDown(buttonBKey);
        bool pressedUp = Input.GetKeyDown(upKey);
        bool pressedDown = Input.GetKeyDown(downKey);

        if (!pressedA && !pressedB && !pressedUp && !pressedDown)
            return;

        // Human combo presses rarely land on the exact same rendered frame. If the
        // first half belongs to a currently hittable combo, wait for its partner
        // instead of scoring an empty single input and locking out the second key.
        if (ShouldDeferForNearbyCombo(songTime, pressedA, pressedB, pressedUp, pressedDown))
            return;

        List<string> pressedTypes = GetPressedTypes(pressedA, pressedB, pressedUp, pressedDown);
        if (pressedTypes.Count > 0)
        {
            LockInputForAction(pressedTypes[0]);
        }
        bool hitSomething = false;

        foreach (string inputType in pressedTypes)
        {
            InputPressed?.Invoke(inputType);
            RhythmObstacle obstacle = FindBestMatchingObstacle(inputType, songTime);

            if (obstacle != null)
            {
                HitObstacle(obstacle, songTime);
                hitSomething = true;
            }
        }

        if (!hitSomething)
        {
            OnEmptyInput();
        }
    }

    private List<string> GetPressedTypes(bool pressedA, bool pressedB, bool pressedUp, bool pressedDown)
    {
        List<string> types = new();

        bool holdingA = Input.GetKey(buttonAKey);
        bool holdingB = Input.GetKey(buttonBKey);
        bool holdingUp = Input.GetKey(upKey);
        bool holdingDown = Input.GetKey(downKey);

        if ((pressedA || pressedB) && holdingA && holdingB)
            return new List<string> { "A_B" };

        if ((pressedA || pressedUp) && holdingA && holdingUp)
            return new List<string> { "A_UP" };

        if ((pressedA || pressedDown) && holdingA && holdingDown)
            return new List<string> { "A_DOWN" };

        if ((pressedB || pressedUp) && holdingB && holdingUp)
            return new List<string> { "B_UP" };

        if ((pressedB || pressedDown) && holdingB && holdingDown)
            return new List<string> { "B_DOWN" };

        if (pressedA)
            types.Add("A");

        if (pressedB)
            types.Add("B");

        if (pressedUp)
            types.Add("UP");

        if (pressedDown)
            types.Add("DOWN");

        return types;
    }

    private bool ShouldDeferForNearbyCombo(
        float songTime,
        bool pressedA,
        bool pressedB,
        bool pressedUp,
        bool pressedDown)
    {
        bool holdingA = Input.GetKey(buttonAKey);
        bool holdingB = Input.GetKey(buttonBKey);
        bool holdingUp = Input.GetKey(upKey);
        bool holdingDown = Input.GetKey(downKey);

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle == null || obstacle.Resolved ||
                Mathf.Abs(songTime - obstacle.HitTime) > badWindow)
                continue;

            switch (obstacle.Type)
            {
                case "A_B":
                    if ((pressedA && !holdingB) || (pressedB && !holdingA)) return true;
                    break;
                case "A_UP":
                    if ((pressedA && !holdingUp) || (pressedUp && !holdingA)) return true;
                    break;
                case "A_DOWN":
                    if ((pressedA && !holdingDown) || (pressedDown && !holdingA)) return true;
                    break;
                case "B_UP":
                    if ((pressedB && !holdingUp) || (pressedUp && !holdingB)) return true;
                    break;
                case "B_DOWN":
                    if ((pressedB && !holdingDown) || (pressedDown && !holdingB)) return true;
                    break;
            }
        }

        return false;
    }

    private RhythmObstacle FindBestMatchingObstacle(string inputType, float songTime)
    {
        RhythmObstacle bestObstacle = null;
        float bestDifference = float.MaxValue;

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle == null || obstacle.Resolved)
                continue;

            if (obstacle.Type != inputType)
                continue;

            float difference = Mathf.Abs(songTime - obstacle.HitTime);

            if (difference <= badWindow && difference < bestDifference)
            {
                bestDifference = difference;
                bestObstacle = obstacle;
            }
        }

        return bestObstacle;
    }

    private void HitObstacle(RhythmObstacle obstacle, float songTime)
    {
        float difference = Mathf.Abs(songTime - obstacle.HitTime);

        RhythmJudgement judgement;
        if (difference <= perfectWindow)
        {
            judgement = RhythmJudgement.Perfect;
        }
        else if (difference <= goodWindow)
        {
            judgement = RhythmJudgement.Good;
        }
        else
        {
            judgement = RhythmJudgement.Bad;
        }
        bool successfulHit = judgement is RhythmJudgement.Perfect or RhythmJudgement.Good;

        if (successfulHit)
        {
            pendingFreestyleInputs = 0;
        }
        if (scoreSystem != null)
            scoreSystem.RegisterJudgement(
                judgement,
                obstacle.Type,
                difference,
                perfectWindow,
                goodWindow,
                badWindow
            );
        if (successfulHit)
        {
            PlayObstacleSuccessSfx(obstacle.Type);
        }
        else
        {
            PlayObstacleFailSfx(obstacle.Type);
        }

        int score = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        int streak = scoreSystem != null ? scoreSystem.clearStreak : 0;
        if (RhythmDebugManager.ShouldLogGameplayEvents())
            Debug.Log($"{judgement} {obstacle.Type} | diff: {difference:0.000}s | Score: {score} | Streak: {streak}");

        obstacle.Resolve();
        LastResolvedSongTime = songTime;
        activeObstacles.Remove(obstacle);
        Destroy(obstacle.gameObject);
    }
    private void CleanupMissedObstacles(float songTime)
    {
        for (int i = activeObstacles.Count - 1; i >= 0; i--)
        {
            RhythmObstacle obstacle = activeObstacles[i];

            if (obstacle == null)
            {
                activeObstacles.RemoveAt(i);
                continue;
            }

            if (obstacle.Resolved)
            {
                activeObstacles.RemoveAt(i);
                continue;
            }

            if (songTime > obstacle.HitTime + badWindow)
            {
                MissObstacle(obstacle);
                if (!started)
                    break;
            }
        }
    }

    private void MissObstacle(RhythmObstacle obstacle)
    {
        if (scoreSystem != null)
        {
            scoreSystem.RegisterJudgement(
                RhythmJudgement.Miss,
                obstacle.Type,
                badWindow,
                perfectWindow,
                goodWindow,
                badWindow
            );
        }

        PlayObstacleFailSfx(obstacle.Type);
        pendingFreestyleInputs = 0;
        int score = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        if (RhythmDebugManager.ShouldLogGameplayEvents())
            Debug.Log($"Miss {obstacle.Type} | Score: {score}");

        obstacle.Resolve();
        LastResolvedSongTime = obstacle.HitTime;
        activeObstacles.Remove(obstacle);
        Destroy(obstacle.gameObject);
    }
    private void TryRegisterFreestyle(string reason)
    {
        if (Time.time - lastFreestyleTime < freestyleCooldown)
        {
            if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
                Debug.Log("Freestyle ignored: cooldown.");

            return;
        }

        if (pendingFreestyleInputs >= maxFreestyleInputsBeforeObstacle)
        {
            if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
                Debug.Log("Freestyle ignored: max pending freestyle reached.");

            return;
        }

        pendingFreestyleInputs++;
        lastFreestyleTime = Time.time;

        if (scoreSystem != null)
            scoreSystem.RegisterFreestyleInput();

        if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
            Debug.Log($"Freestyle +1 ({reason}) | pending={pendingFreestyleInputs}");
    }
    private void OnEmptyInput()
    {
        RhythmObstacle nearest = FindNearestObstacle(audioSource.time);

        if (nearest == null)
        {
            TryRegisterFreestyle("no nearby obstacle");
            return;
        }

        float diff = Mathf.Abs(audioSource.time - nearest.HitTime);

        if (diff > freestyleSafeDistanceFromObstacle)
        {
            TryRegisterFreestyle($"safe distance {diff:0.000}s");
        }
        else
        {
            if (scoreSystem != null)
                scoreSystem.RegisterWrongInput();

            if (RhythmDebugManager.ShouldLogFreestyle(debugFreestyle))
            {
                Debug.Log($"Wrong input too close to obstacle. No freestyle. diff={diff:0.000}s");
            }
        }
    }


    private RhythmObstacle FindNearestObstacle(float songTime)
    {
        RhythmObstacle nearest = null;
        float bestDifference = float.MaxValue;

        foreach (RhythmObstacle obstacle in activeObstacles)
        {
            if (obstacle == null || obstacle.Resolved)
                continue;

            float difference = Mathf.Abs(songTime - obstacle.HitTime);

            if (difference < bestDifference)
            {
                bestDifference = difference;
                nearest = obstacle;
            }
        }

        return nearest;
    }
}
