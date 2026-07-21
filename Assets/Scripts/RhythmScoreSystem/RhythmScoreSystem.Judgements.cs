using System.Collections.Generic;
using System;
using UnityEngine;

public partial class RhythmScoreSystem
{
    private float GetTimingMultiplier(
    RhythmJudgement judgement,
    float timingDifference,
    float perfectWindow,
    float goodWindow,
    float badWindow
)
    {
        timingDifference = Mathf.Abs(timingDifference);

        switch (judgement)
        {
            case RhythmJudgement.Perfect:
                {
                    float t = Mathf.Clamp01(timingDifference / perfectWindow);

                    return Mathf.Lerp(
                        perfectCenterMultiplier,
                        perfectEdgeMultiplier,
                        t
                    );
                }

            case RhythmJudgement.Good:
                {
                    float t = Mathf.InverseLerp(
                        perfectWindow,
                        goodWindow,
                        timingDifference
                    );

                    return Mathf.Lerp(
                        goodCenterMultiplier,
                        goodEdgeMultiplier,
                        t
                    );
                }

            case RhythmJudgement.Bad:
                return badTimingMultiplier;

            case RhythmJudgement.Miss:
            default:
                return 0f;
        }
    }

    public void RegisterJudgement(
        RhythmJudgement judgement,
        string obstacleType,
        float timingDifference,
        float perfectWindow,
        float goodWindow,
        float badWindow
    )
    {
        switch (judgement)
        {
            case RhythmJudgement.Perfect: runPerfectCount++; break;
            case RhythmJudgement.Good: runGoodCount++; break;
            case RhythmJudgement.Bad: runBadCount++; break;
            case RhythmJudgement.Miss: runMissCount++; break;
        }
        switch (judgement)
        {
            case RhythmJudgement.Perfect:
                RegisterSuccess(true, obstacleType, timingDifference, perfectWindow, goodWindow, badWindow);
                break;

            case RhythmJudgement.Good:
                RegisterSuccess(false, obstacleType, timingDifference, perfectWindow, goodWindow, badWindow);
                break;

            case RhythmJudgement.Bad:
                RegisterFailure(false);
                break;

            case RhythmJudgement.Miss:
                RegisterFailure(true);
                break;
        }

        NotifyChanged();
        OnJudgementResolved?.Invoke(judgement, obstacleType);
    }

    public void RegisterFreestyleInput()
    {
        freestyleCharge = Mathf.Clamp(freestyleCharge + 1, 0, maxFreestyleCharge);
        musicEnergy = Mathf.Clamp01(musicEnergy + freestyleEnergyGain);

        NotifyChanged();
    }

    public void RegisterWrongInput()
    {
        runBadCount++;
        clearStreak = 0;
        freestyleCharge = 0;
        EnsureCouponGrowthCharges();
        Array.Clear(lastCouponGrowthContributions, 0, lastCouponGrowthContributions.Length);
        NotifyChanged();
        OnJudgementResolved?.Invoke(RhythmJudgement.Bad, string.Empty);
    }

    private void RegisterSuccess(
        bool perfect,
        string obstacleType,
        float timingDifference,
        float perfectWindow,
        float goodWindow,
        float badWindow
    )
    {
        int scoreBefore = hiddenScore;
        int streakBefore = clearStreak;
        int freestyleBefore = freestyleCharge;
        int queenLifeChargesBefore = queenLifeMultiplierCharges;
        float flowBefore = musicEnergy;

        int[] couponsBefore = CopyCoupons();
        int couponPowerBefore = GetCouponPower();

        RhythmJudgement judgement = perfect ? RhythmJudgement.Perfect : RhythmJudgement.Good;
        float timingMultiplier = GetTimingMultiplier(
    judgement,
    timingDifference,
    perfectWindow,
    goodWindow,
    badWindow
);
        int judgementBaseScore = perfect ? perfectBaseScore : goodBaseScore;

        float sectionMultiplier = GetSectionMultiplier();
        float comboMultiplier = GetComboMultiplier();
        float freestyleMultiplier = GetFreestyleMultiplier();
        float couponMultiplier = GetCouponMultiplier();
        float queenLifeMultiplier = GetQueenLifeScoreMultiplier();

        float couponGrowthMultiplier =
            timingMultiplier *
            sectionMultiplier *
            comboMultiplier *
            freestyleMultiplier;

        float totalMultiplier =
            couponGrowthMultiplier *
            couponMultiplier *
            queenLifeMultiplier;

        int rawGain = judgementBaseScore;
        int multipliedGain = Mathf.Max(1, Mathf.RoundToInt(rawGain * totalMultiplier));

        hiddenScore = Mathf.Clamp(hiddenScore + multipliedGain, 0, maxScore);

        int scoreAfterRawGain = hiddenScore;

        int preferredCouponSlot = GetPreferredSlot(obstacleType);
        float couponGrowthChargeBefore = couponGrowthCharges[preferredCouponSlot];
        float couponGrowthThreshold = GetCouponUpgradeThreshold(couponShapes[preferredCouponSlot]);
        int couponDelta = ApplyCouponGrowthProgress(
            obstacleType,
            judgement,
            couponGrowthMultiplier
        );
        float couponGrowthChargeAfter = couponGrowthCharges[preferredCouponSlot];

        int couponPowerAfter = GetCouponPower();

        clearStreak++;
        highestStreak = Mathf.Max(highestStreak, clearStreak);

        musicEnergy = Mathf.Clamp01(
            musicEnergy + (perfect ? perfectEnergyGain : goodEnergyGain)
        );

        freestyleCharge = 0;

        int finalScoreDelta = hiddenScore - scoreBefore;

        AddScoreDebugEntry(new RhythmScoreDebugEntry
        {
            time = Time.time,
            eventType = obstacleType,
            judgement = perfect ? "Perfect" : "Good",
            sectionType = GetCurrentSectionDebugName(),

            streakBefore = streakBefore,
            streakAfter = clearStreak,

            judgementBaseScore = judgementBaseScore,
            baseGain = judgementBaseScore,
            accuracyBonus = 0,
            typeBonus = 0,
            freestyleBonus = 0,
            timingDifference = timingDifference,
            timingMultiplier = timingMultiplier,

            couponGrowthMultiplier = couponGrowthMultiplier,
            couponGrowthChargeBefore = couponGrowthChargeBefore,
            couponGrowthChargeAfter = couponGrowthChargeAfter,
            couponGrowthThreshold = couponGrowthThreshold,
            rawGain = rawGain,
            sectionMultiplier = sectionMultiplier,
            comboMultiplier = comboMultiplier,
            freestyleMultiplier = freestyleMultiplier,
            couponMultiplier = couponMultiplier,
            queenLifeMultiplier = queenLifeMultiplier,
            queenLifeChargesBefore = queenLifeChargesBefore,
            queenLifeChargesAfter = queenLifeMultiplierCharges,

            energyMultiplier = totalMultiplier,
            multipliedGain = multipliedGain,

            scoreBefore = scoreBefore,
            scoreAfterRawGain = scoreAfterRawGain,
            couponMutationGain = 0,
            finalScoreDelta = finalScoreDelta,
            scoreAfter = hiddenScore,

            couponDelta = couponDelta,
            couponPowerBefore = couponPowerBefore,
            couponPowerAfter = couponPowerAfter,

            freestyleBefore = freestyleBefore,
            freestyleAfter = freestyleCharge,

            musicEnergyBefore = flowBefore,
            musicEnergyAfter = musicEnergy,

            couponsBefore = couponsBefore,
            couponsAfter = CopyCoupons()
        });

        OnCouponReaction?.Invoke(obstacleType, judgement, couponShapes);
    }

    private string GetCurrentSectionDebugName()
    {
        return $"{currentSectionType} ({currentSectionEnergy:0.00})";
    }

    private void AddScoreDebugEntry(RhythmScoreDebugEntry entry)
    {
        if (!RhythmDebugManager.ShouldRecordScoreDebug(enableScoreDebug))
            return;

        debugEntries.Add(entry);

        while (debugEntries.Count > maxDebugEntries)
            debugEntries.RemoveAt(0);

        if (RhythmDebugManager.ShouldLogScoreDebug(logScoreDebugToConsole))
        {
            Debug.Log(
                $"[Score] {entry.judgement} {entry.eventType} | " +
                $"Score {entry.scoreBefore} -> {entry.scoreAfter} | " +
                $"Base {entry.judgementBaseScore} | " +
                $"Multipliers: section x{entry.sectionMultiplier:0.00}, " +
                $"combo x{entry.comboMultiplier:0.00}, " +
                $"Timing {entry.timingDifference:0.000}s x{entry.timingMultiplier:0.00} | " +
                $"freestyle x{entry.freestyleMultiplier:0.00}, " +
                $"coupon x{entry.couponMultiplier:0.00}, " +
                $"queen-life x{entry.queenLifeMultiplier:0.00}, " +
                $"total x{entry.energyMultiplier:0.00} | " +
                $"Gain +{entry.multipliedGain} | " +
                $"Coupon delta {entry.couponDelta:+#;-#;0} | " +
                $"Coupon power {entry.couponPowerBefore}->{entry.couponPowerAfter} | " +
                $"Final delta {entry.finalScoreDelta:+#;-#;0} | " +
                $"Streak {entry.streakBefore}->{entry.streakAfter} | " +
                $"Flow {entry.musicEnergyBefore:0.00}->{entry.musicEnergyAfter:0.00} | " +
                $"Section {entry.sectionType}"
            );
        }
    }
    private void RegisterFailure(bool miss)
    {
        int scoreBefore = hiddenScore;
        int streakBefore = clearStreak;
        int freestyleBefore = freestyleCharge;
        int queenLifeChargesBefore = queenLifeMultiplierCharges;
        float flowBefore = musicEnergy;

        int[] couponsBefore = CopyCoupons();
        int couponPowerBefore = GetCouponPower();

        RhythmJudgement judgement = miss
            ? RhythmJudgement.Miss
            : RhythmJudgement.Bad;

        int scorePenalty = miss
            ? missScorePenalty
            : badScorePenalty;

        float timingDifference = 0f;
        float timingMultiplier = miss ? 0f : badTimingMultiplier;

        float sectionMultiplier = GetSectionMultiplier();
        float comboMultiplier = 1f;
        float freestyleMultiplier = 1f;
        float couponMultiplier = GetCouponMultiplier();
        float queenLifeMultiplier = 1f;

        float couponGrowthMultiplier =
            timingMultiplier *
            sectionMultiplier *
            comboMultiplier *
            freestyleMultiplier;

        float totalMultiplier =
            couponGrowthMultiplier *
            couponMultiplier;

        int penaltyAfterMultiplier = Mathf.RoundToInt(
            scorePenalty * couponMultiplier
        );

        hiddenScore = Mathf.Max(
            0,
            hiddenScore - penaltyAfterMultiplier
        );

        int scoreAfterRawGain = hiddenScore;

        float couponGrowthChargeBefore = GetTotalCouponGrowthCharge();
        float couponGrowthThreshold = 0f;
        int couponDelta = ApplyCouponFailure(judgement);

        if (couponDelta != 0)
            ApplyCouponDelta(couponDelta);

        float couponGrowthChargeAfter = GetTotalCouponGrowthCharge();

        int couponPowerAfter = GetCouponPower();

        clearStreak = 0;
        freestyleCharge = 0;

        musicEnergy = Mathf.Clamp01(
            musicEnergy - (miss ? missEnergyLoss : badEnergyLoss)
        );

        int finalScoreDelta = hiddenScore - scoreBefore;

        AddScoreDebugEntry(new RhythmScoreDebugEntry
        {
            time = Time.time,
            eventType = "",
            judgement = miss ? "Miss" : "Bad",
            sectionType = GetCurrentSectionDebugName(),

            streakBefore = streakBefore,
            streakAfter = clearStreak,

            judgementBaseScore = -scorePenalty,
            baseGain = -scorePenalty,
            accuracyBonus = 0,
            typeBonus = 0,
            freestyleBonus = 0,

            rawGain = -scorePenalty,

            timingDifference = timingDifference,
            timingMultiplier = timingMultiplier,

            sectionMultiplier = sectionMultiplier,
            comboMultiplier = comboMultiplier,
            freestyleMultiplier = freestyleMultiplier,
            couponMultiplier = couponMultiplier,
            queenLifeMultiplier = queenLifeMultiplier,
            queenLifeChargesBefore = queenLifeChargesBefore,
            queenLifeChargesAfter = queenLifeMultiplierCharges,

            couponGrowthMultiplier = couponGrowthMultiplier,
            couponGrowthChargeBefore = couponGrowthChargeBefore,
            couponGrowthChargeAfter = couponGrowthChargeAfter,
            couponGrowthThreshold = couponGrowthThreshold,

            energyMultiplier = totalMultiplier,
            multipliedGain = -penaltyAfterMultiplier,

            scoreBefore = scoreBefore,
            scoreAfterRawGain = scoreAfterRawGain,
            couponMutationGain = 0,
            finalScoreDelta = finalScoreDelta,
            scoreAfter = hiddenScore,

            couponDelta = couponDelta,
            couponPowerBefore = couponPowerBefore,
            couponPowerAfter = couponPowerAfter,

            freestyleBefore = freestyleBefore,
            freestyleAfter = freestyleCharge,

            musicEnergyBefore = flowBefore,
            musicEnergyAfter = musicEnergy,

            couponsBefore = couponsBefore,
            couponsAfter = CopyCoupons()
        });

        OnCouponReaction?.Invoke("", judgement, couponShapes);
    }
}
