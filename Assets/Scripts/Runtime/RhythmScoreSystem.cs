using System;
using UnityEngine;
using System.Collections.Generic;
public enum RhythmJudgement
{
    Perfect,
    Good,
    Bad,
    Miss
}

public enum RhythmFinalForm
{
    Crown,
    Normal,
    Small,
    Broken
}

public class RhythmScoreSystem : MonoBehaviour
{
    [Header("Timing Multiplier")]
    public float perfectCenterMultiplier = 1.25f;
    public float perfectEdgeMultiplier = 1.08f;
    public float goodCenterMultiplier = 1.00f;
    public float goodEdgeMultiplier = 0.82f;
    public float badTimingMultiplier = 0.50f;

    [Header("Current Song Section")]
    public string currentSectionType = "normal";

    [Range(0f, 1f)]
    public float currentSectionEnergy = 0.5f;

    [Header("Debug")]
    public bool enableScoreDebug = true;
    public bool logScoreDebugToConsole = true;
    public int maxDebugEntries = 200;

    public readonly List<RhythmScoreDebugEntry> debugEntries = new();

    [Header("Judgement Base Score")]
    public int goodBaseScore = 30;
    public int perfectBaseScore = 50;

    [Header("Combo Multiplier")]
    public int comboMultiplierCap = 35;
    public float maxComboMultiplierBonus = 1.50f;

    [Header("Freestyle Multiplier")]
    public float freestyleMultiplierPerCharge = 0.06f;
    public float maxFreestyleMultiplierBonus = 0.30f;

    [Header("Song Section Multiplier")]
    public float calmSectionMultiplier = 0.95f;
    public float normalSectionMultiplier = 1.00f;
    public float chorusSectionMultiplier = 1.08f;
    public float chaoticSectionMultiplier = 1.12f;

    public float sectionEnergyMinMultiplier = 0.98f;
    public float sectionEnergyMaxMultiplier = 1.08f;

    [Header("Coupon Power Multiplier")]
    public int maxCouponValue = 14;
    public float maxCouponMultiplierBonus = 2.00f;
    [Header("Coupon Growth Meter")]
    public float couponGrowthCharge = 0f;
    public float couponGrowthBaseThreshold = 0.65f;
    public float couponGrowthThresholdPerPower = 0.010f;

    public float perfectCouponGrowthWeight = 1.45f;
    public float goodCouponGrowthWeight = 0.65f;

    public int maxCouponDeltaPerHit = 2;

    [Header("Failure Penalties")]
    public int badScorePenalty = 75;
    public int missScorePenalty = 250;

    [Header("Coupon Damage")]
    public int badCouponDecay = 5;
    public float missCouponRemainingPercent = 0.15f;

    public float badCouponChargeLoss = 1.25f;
    public float missCouponChargeLoss = 999f;

    [Header("Music Energy / Flow")]
    [Range(0f, 1f)]
    public float musicEnergy = 0f;

    public float perfectEnergyGain = 0.08f;
    public float goodEnergyGain = 0.04f;
    public float badEnergyLoss = 0.18f;
    public float missEnergyLoss = 0.28f;
    public float freestyleEnergyGain = 0.005f;

    [Header("Freestyle")]
    public int maxFreestyleCharge = 12;
    public int freestyleCharge;

    [Header("Coupons")]
    public int couponSlotCount = 7;
    public int[] couponShapes = new int[7];

    [Header("Runtime Score")]
    public int maxScore = 999999;
    public int hiddenScore;
    public int clearStreak;
    public int highestStreak;

    public event Action OnScoreChanged;
    public event Action<int[]> OnCouponsChanged;
    public event Action<string, RhythmJudgement, int[]> OnCouponReaction;

    private void Awake()
    {
        ResetScore();
    }
    public void SetSongSection(string sectionType, float sectionEnergy)
    {
        currentSectionType = sectionType;
        currentSectionEnergy = Mathf.Clamp01(sectionEnergy);
    }
    public void ResetScore()
    {
        hiddenScore = 0;
        clearStreak = 0;
        highestStreak = 0;
        freestyleCharge = 0;
        musicEnergy = 0f;
        couponGrowthCharge = 0f;

        for (int i = 0; i < couponShapes.Length; i++)
            couponShapes[i] = 0;

        NotifyChanged();
    }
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
    }

    public void RegisterFreestyleInput()
    {
        freestyleCharge = Mathf.Clamp(freestyleCharge + 1, 0, maxFreestyleCharge);
        musicEnergy = Mathf.Clamp01(musicEnergy + freestyleEnergyGain);

        NotifyChanged();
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

        float couponGrowthMultiplier =
            timingMultiplier *
            sectionMultiplier *
            comboMultiplier *
            freestyleMultiplier;

        float totalMultiplier =
            couponGrowthMultiplier *
            couponMultiplier;

        int rawGain = judgementBaseScore;
        int multipliedGain = Mathf.Max(1, Mathf.RoundToInt(rawGain * totalMultiplier));

        hiddenScore = Mathf.Clamp(hiddenScore + multipliedGain, 0, maxScore);

        int scoreAfterRawGain = hiddenScore;

        float couponGrowthChargeBefore = couponGrowthCharge;
        float couponGrowthThreshold = GetCouponGrowthThreshold();

        int couponDelta = CalculateCouponDelta(
     judgement,
     couponGrowthMultiplier,
     timingMultiplier
 );

        couponDelta = Mathf.Clamp(
            couponDelta,
            0,
            maxCouponDeltaPerHit
        );

        float couponGrowthChargeAfter = couponGrowthCharge;
        ApplyCouponDelta(obstacleType, couponDelta);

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
        if (!enableScoreDebug)
            return;

        debugEntries.Add(entry);

        while (debugEntries.Count > maxDebugEntries)
            debugEntries.RemoveAt(0);

        if (logScoreDebugToConsole)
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

        float couponGrowthChargeBefore = couponGrowthCharge;
        float couponGrowthThreshold = GetCouponGrowthThreshold();

        int couponDelta = CalculateCouponDelta(
            judgement,
            couponGrowthMultiplier,
            timingMultiplier
        );

        if (couponDelta != 0)
            ApplyCouponDelta("", couponDelta);

        float couponGrowthChargeAfter = couponGrowthCharge;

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
    private int[] CopyCoupons()
{
    int[] copy = new int[couponShapes.Length];

    for (int i = 0; i < couponShapes.Length; i++)
        copy[i] = couponShapes[i];

    return copy;
}
    private float GetSectionMultiplier()
    {
        float typeMultiplier = 1f;

        switch (currentSectionType)
        {
            case "calm":
                typeMultiplier = calmSectionMultiplier;
                break;

            case "normal":
                typeMultiplier = normalSectionMultiplier;
                break;

            case "chorus":
                typeMultiplier = chorusSectionMultiplier;
                break;

            case "chaotic":
                typeMultiplier = chaoticSectionMultiplier;
                break;
        }

        float energyMultiplier = Mathf.Lerp(
            sectionEnergyMinMultiplier,
            sectionEnergyMaxMultiplier,
            currentSectionEnergy
        );

        return typeMultiplier * energyMultiplier;
    }

    private float GetComboMultiplier()
    {
        float t = Mathf.Clamp01((float)clearStreak / comboMultiplierCap);
        return 1f + (t * maxComboMultiplierBonus);
    }

    private float GetFreestyleMultiplier()
    {
        if (freestyleCharge <= 0)
            return 1f;

        float bonus = freestyleCharge * freestyleMultiplierPerCharge;
        bonus = Mathf.Clamp(bonus, 0f, maxFreestyleMultiplierBonus);

        return 1f + bonus;
    }

    private float GetCouponMultiplier()
    {
        int maxPower = couponShapes.Length * maxCouponValue;

        if (maxPower <= 0)
            return 1f;

        float t = Mathf.Clamp01((float)GetCouponPower() / maxPower);

        // Curve it slightly so early coupons matter less,
        // but a strong coupon board feels meaningful.
        float curved = Mathf.Pow(t, 0.75f);

        return 1f + (curved * maxCouponMultiplierBonus);
    }
    private int GetCouponPower()
    {
        int power = 0;

        for (int i = 0; i < couponShapes.Length; i++)
            power += Mathf.Clamp(couponShapes[i], 0, maxCouponValue);

        return power;
    }
    private float GetCouponGrowthThreshold()
    {
        return couponGrowthBaseThreshold +
               GetCouponPower() * couponGrowthThresholdPerPower;
    }
    private int CalculatePositiveCouponDelta(
      float couponGrowthMultiplier,
      float timingMultiplier,
      float judgementWeight
  )
    {
        float multiplierPower = Mathf.Max(0f, couponGrowthMultiplier - 1f);
        float timingPower = Mathf.Max(0f, timingMultiplier - 1f);

        float baseHitPower = judgementWeight >= 1f
            ? 0.35f
            : 0.12f;

        float growthPower =
            baseHitPower +
            multiplierPower * judgementWeight +
            timingPower * 0.65f;

        couponGrowthCharge += growthPower;

        int delta = 0;

        while (couponGrowthCharge >= GetCouponGrowthThreshold() &&
               delta < maxCouponDeltaPerHit)
        {
            couponGrowthCharge -= GetCouponGrowthThreshold();
            delta++;
        }

        return Mathf.Clamp(delta, 0, maxCouponDeltaPerHit);
    }
    private int CalculateCouponDelta(
    RhythmJudgement judgement,
    float couponGrowthMultiplier,
    float timingMultiplier
)
    {
        switch (judgement)
        {
            case RhythmJudgement.Perfect:
                return CalculatePositiveCouponDelta(
                    couponGrowthMultiplier,
                    timingMultiplier,
                    perfectCouponGrowthWeight
                );

            case RhythmJudgement.Good:
                return CalculatePositiveCouponDelta(
                    couponGrowthMultiplier,
                    timingMultiplier,
                    goodCouponGrowthWeight
                );

            case RhythmJudgement.Bad:
                couponGrowthCharge = Mathf.Max(
                    0f,
                    couponGrowthCharge - badCouponChargeLoss
                );

                return -badCouponDecay;

            case RhythmJudgement.Miss:
                couponGrowthCharge = 0f;
                return -GetMissCouponDecayAmount();

            default:
                return 0;
        }
    }
    private int GetMissCouponDecayAmount()
    {
        int currentPower = GetCouponPower();

        if (currentPower <= 0)
            return 0;

        int remainingPower = Mathf.FloorToInt(
            currentPower * missCouponRemainingPercent
        );

        return Mathf.Max(0, currentPower - remainingPower);
    }
    private void ApplyCouponDecay(int amount)
    {
        for (int i = 0; i < amount; i++)
        {
            int targetSlot = GetHighestCouponSlot();

            if (targetSlot < 0)
                return;

            couponShapes[targetSlot] = Mathf.Max(
                0,
                couponShapes[targetSlot] - 1
            );
        }
    }
    private void ApplyCouponGrowth(string obstacleType, int amount)
    {
        for (int i = 0; i < amount; i++)
        {
            int targetSlot = GetNextLayeredCouponSlot();

            if (targetSlot < 0)
                return;

            couponShapes[targetSlot] = Mathf.Clamp(
                couponShapes[targetSlot] + 1,
                0,
                maxCouponValue
            );
        }
    }
    private int GetNextLayeredCouponSlot()
    {
        if (couponShapes == null || couponShapes.Length == 0)
            return -1;

        int activeCount = 0;
        int activeMin = int.MaxValue;
        int activeMax = int.MinValue;

        for (int i = 0; i < couponShapes.Length; i++)
        {
            int value = couponShapes[i];

            if (value > 0)
            {
                activeCount++;
                activeMin = Mathf.Min(activeMin, value);
                activeMax = Mathf.Max(activeMax, value);
            }
        }

        // First ever coupon.
        if (activeCount == 0)
            return 0;

        // If every active coupon has the same level, sometimes open a new slot.
        //
        // This rule creates:
        // 1
        // 1 1
        // 2 1
        // 2 2
        // 2 2 1
        // 2 2 2
        // 3 2 2
        // 3 3 2
        // 3 3 3
        // 3 3 3 1
        if (activeMin == activeMax &&
            activeMin == activeCount &&
            activeCount < couponShapes.Length)
        {
            int emptySlot = GetFirstEmptyCouponSlot();

            if (emptySlot >= 0)
                return emptySlot;
        }

        // Otherwise raise the lowest active coupon.
        int lowestActiveSlot = GetLowestActiveCouponSlot();

        if (lowestActiveSlot >= 0)
            return lowestActiveSlot;

        // Fallback: if all active coupons are maxed, open an empty one.
        return GetFirstEmptyCouponSlot();
    }
    private int GetLowestActiveCouponSlot()
    {
        int bestSlot = -1;
        int bestValue = int.MaxValue;

        for (int i = 0; i < couponShapes.Length; i++)
        {
            int value = couponShapes[i];

            if (value <= 0)
                continue;

            if (value >= maxCouponValue)
                continue;

            if (value < bestValue)
            {
                bestValue = value;
                bestSlot = i;
            }
        }

        return bestSlot;
    }
    private int GetFirstEmptyCouponSlot()
    {
        for (int i = 0; i < couponShapes.Length; i++)
        {
            if (couponShapes[i] <= 0)
                return i;
        }

        return -1;
    }
    private int GetBestDeterministicGrowthSlot(int preferredSlot)
    {
        preferredSlot = Mathf.Clamp(preferredSlot, 0, couponShapes.Length - 1);

        if (couponShapes[preferredSlot] < maxCouponValue)
            return preferredSlot;

        int bestSlot = preferredSlot;
        int bestValue = int.MaxValue;
        int bestDistance = int.MaxValue;

        for (int i = 0; i < couponShapes.Length; i++)
        {
            if (couponShapes[i] >= maxCouponValue)
                continue;

            int value = couponShapes[i];
            int distance = Mathf.Abs(i - preferredSlot);

            if (value < bestValue || value == bestValue && distance < bestDistance)
            {
                bestValue = value;
                bestDistance = distance;
                bestSlot = i;
            }
        }

        return bestSlot;
    }
    private void ApplyCouponDelta(string obstacleType, int delta)
    {
        if (delta > 0)
        {
            ApplyCouponGrowth(obstacleType, delta);
        }
        else if (delta < 0)
        {
            ApplyCouponDecay(-delta);
        }
    }

    private int GetHighestCouponSlot()
    {
        int bestSlot = -1;
        int bestShape = 0;

        for (int i = 0; i < couponShapes.Length; i++)
        {
            if (couponShapes[i] > bestShape)
            {
                bestShape = couponShapes[i];
                bestSlot = i;
            }
        }

        return bestSlot;
    }

    private int GetPreferredSlotForObstacleType(string type)
    {
        switch (type)
        {
            case "A": return 0;
            case "B": return 1;
            case "UP": return 2;
            case "DOWN": return 3;
            case "A_UP": return 4;
            case "A_DOWN": return 5;
            case "B_UP": return 5;
            case "B_DOWN": return 6;
            default: return 6;
        }
    }

    public int CalculateEndBonus(RhythmFinalForm finalForm)
    {
        switch (finalForm)
        {
            case RhythmFinalForm.Crown:
                return Mathf.FloorToInt(hiddenScore / 3.0f);

            case RhythmFinalForm.Normal:
                return Mathf.FloorToInt(hiddenScore / 5.0f);

            case RhythmFinalForm.Small:
                return Mathf.FloorToInt(hiddenScore / 7.0f);

            case RhythmFinalForm.Broken:
            default:
                return 0;
        }
    }

    private void NotifyChanged()
    {
        OnScoreChanged?.Invoke();
        OnCouponsChanged?.Invoke(couponShapes);
    }
}