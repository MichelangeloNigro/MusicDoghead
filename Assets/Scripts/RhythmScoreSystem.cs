using System.Collections.Generic;
using System;
using UnityEngine;

public enum RhythmJudgement
{
    Perfect,
    Good,
    Bad,
    Miss
}

public enum RhythmFinalForm
{
    Worm,
    Frog,
    Rabbit,
    Queen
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

    [Header("Queen Life Score Multiplier")]
    [Tooltip("Extra filled life rings collected while already in Queen form. This score multiplier does not affect coupon growth.")]
    [Min(0)] public int queenLifeMultiplierCharges;
    [Min(0)] public int maxQueenLifeScoreMultiplierCharges = 20;
    [Min(0f)] public float queenLifeMultiplierPerCharge = 0.08f;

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
    public float[] couponGrowthCharges = new float[7];
    public float[] lastCouponGrowthContributions = new float[7];
    public float couponGrowthBaseThreshold = 1.25f;
    [Min(1f)] public float couponThresholdGrowthPerLevel = 1.28f;
    [Range(0f, 1f)] public float couponInfluenceFalloff = 0.65f;
    [Range(0f, 1f)] public float minimumCouponInfluence = 0.18f;
    public float perfectCouponGrowthBase = 0.12f;
    public float goodCouponGrowthBase = 0.04f;
    public float perfectMultiplierGrowth = 0.55f;
    public float goodMultiplierGrowth = 0.25f;
    [Range(1, 2)] public int maxCouponUpgradesPerHit = 2;

    [Header("Preferred Coupon Slots")]
    [Range(0, 6)] public int preferredCouponA = 0;
    [Range(0, 6)] public int preferredCouponB = 4;
    [Range(0, 6)] public int preferredCouponUp = 2;
    [Range(0, 6)] public int preferredCouponDown = 5;
    [Range(0, 6)] public int preferredCouponAB = 2;
    [Range(0, 6)] public int preferredCouponAUp = 1;
    [Range(0, 6)] public int preferredCouponADown = 3;
    [Range(0, 6)] public int preferredCouponBUp = 5;
    [Range(0, 6)] public int preferredCouponBDown = 6;

    [Header("Failure Penalties")]
    public int badScorePenalty = 75;
    public int missScorePenalty = 250;

    [Header("Coupon Damage")]
    public int badCouponDecay = 5;
    public float missCouponRemainingPercent = 0.15f;

    public float badCouponChargeLoss = 1.25f;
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
    public int[] couponShapes = new int[7];

    [Header("Runtime Score")]
    public int maxScore = 999999;
    public int hiddenScore;
    public int clearStreak;
    public int highestStreak;

    public event Action OnScoreChanged;
    public event Action<int[]> OnCouponsChanged;
    public event Action<string, RhythmJudgement, int[]> OnCouponReaction;
    public event Action<RhythmJudgement, string> OnJudgementResolved;
    public event Action<int, float> OnQueenLifeScoreMultiplierChanged;

    // Backwards-compatible event name for older UI/components.
    public event Action<int, float> OnQueenLifeMultiplierChanged;

    public float FormCouponGrowthMultiplier { get; private set; } = 1f;
    public float QueenLifeScoreMultiplier => GetQueenLifeScoreMultiplier();
    public float QueenLifeMultiplier => QueenLifeScoreMultiplier;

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
        queenLifeMultiplierCharges = 0;
        musicEnergy = 0f;
        couponShapes ??= new int[7];
        couponGrowthCharges = new float[couponShapes.Length];
        lastCouponGrowthContributions = new float[couponShapes.Length];

        for (int i = 0; i < couponShapes.Length; i++)
            couponShapes[i] = 0;

        NotifyQueenLifeChanged();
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
    public float GetCouponUpgradeThreshold(int currentLevel)
    {
        return couponGrowthBaseThreshold * Mathf.Pow(
            couponThresholdGrowthPerLevel,
            Mathf.Clamp(currentLevel, 0, maxCouponValue)
        );
    }

    private int ApplyCouponGrowthProgress(
        string obstacleType,
        RhythmJudgement judgement,
        float preCouponMultiplier
    )
    {
        EnsureCouponGrowthCharges();
        Array.Clear(lastCouponGrowthContributions, 0, lastCouponGrowthContributions.Length);

        bool perfect = judgement == RhythmJudgement.Perfect;
        float multiplierAboveOne = Mathf.Max(0f, preCouponMultiplier - 1f);
        float baseGrowth = perfect ? perfectCouponGrowthBase : goodCouponGrowthBase;
        float multiplierGrowth = perfect ? perfectMultiplierGrowth : goodMultiplierGrowth;
        float growthPower = (baseGrowth + multiplierAboveOne * multiplierGrowth) *
                            FormCouponGrowthMultiplier;
        int preferredSlot = GetPreferredSlot(obstacleType);
        float preferredMaturity = Mathf.Clamp01(
            (float)couponShapes[preferredSlot] / maxCouponValue
        );
        int upgrades = 0;

        for (int slot = 0; slot < couponShapes.Length; slot++)
        {
            if (couponShapes[slot] >= maxCouponValue)
                continue;

            int directDistance = Mathf.Abs(slot - preferredSlot);
            int wrappedDistance = couponShapes.Length - directDistance;
            int distance = Mathf.Min(directDistance, wrappedDistance);
            float influence = GetCouponInfluence(distance, preferredMaturity);

            float contribution = growthPower * influence;
            lastCouponGrowthContributions[slot] = contribution;
            couponGrowthCharges[slot] += contribution;
            float threshold = GetCouponUpgradeThreshold(couponShapes[slot]);

            if (couponGrowthCharges[slot] < threshold ||
                upgrades >= maxCouponUpgradesPerHit)
                continue;

            couponGrowthCharges[slot] -= threshold;
            couponShapes[slot]++;
            upgrades++;
        }

        return upgrades;
    }

    private float GetCouponInfluence(int distance, float preferredMaturity)
    {
        if (distance == 0)
        {
            // Mature preferred coupons yield more of their growth to their neighbors.
            return Mathf.Lerp(1f, minimumCouponInfluence, preferredMaturity);
        }

        float normalInfluence = Mathf.Pow(couponInfluenceFalloff, distance);
        float redistributedInfluence = Mathf.Pow(couponInfluenceFalloff, distance - 1);

        return Mathf.Max(
            minimumCouponInfluence,
            Mathf.Lerp(normalInfluence, redistributedInfluence, preferredMaturity)
        );
    }

    private int ApplyCouponFailure(RhythmJudgement judgement)
    {
        EnsureCouponGrowthCharges();
        Array.Clear(lastCouponGrowthContributions, 0, lastCouponGrowthContributions.Length);

        if (judgement == RhythmJudgement.Miss)
            Array.Clear(couponGrowthCharges, 0, couponGrowthCharges.Length);
        else if (judgement == RhythmJudgement.Bad)
            for (int i = 0; i < couponGrowthCharges.Length; i++)
                couponGrowthCharges[i] = Mathf.Max(0f, couponGrowthCharges[i] - badCouponChargeLoss);

        return judgement == RhythmJudgement.Miss
            ? -GetMissCouponDecayAmount()
            : -badCouponDecay;
    }

    private void EnsureCouponGrowthCharges()
    {
        if (couponGrowthCharges == null || couponGrowthCharges.Length != couponShapes.Length)
            couponGrowthCharges = new float[couponShapes.Length];
        if (lastCouponGrowthContributions == null ||
            lastCouponGrowthContributions.Length != couponShapes.Length)
            lastCouponGrowthContributions = new float[couponShapes.Length];
    }

    private float GetTotalCouponGrowthCharge()
    {
        EnsureCouponGrowthCharges();
        float total = 0f;

        for (int i = 0; i < couponGrowthCharges.Length; i++)
            total += couponGrowthCharges[i];

        return total;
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
    private int GetPreferredSlot(string obstacleType)
    {
        int preferredSlot;

        switch (obstacleType)
        {
            case "A": preferredSlot = preferredCouponA; break;
            case "B": preferredSlot = preferredCouponB; break;
            case "UP": preferredSlot = preferredCouponUp; break;
            case "DOWN": preferredSlot = preferredCouponDown; break;
            case "A_B": preferredSlot = preferredCouponAB; break;
            case "A_UP": preferredSlot = preferredCouponAUp; break;
            case "A_DOWN": preferredSlot = preferredCouponADown; break;
            case "B_UP": preferredSlot = preferredCouponBUp; break;
            case "B_DOWN": preferredSlot = preferredCouponBDown; break;
            default: preferredSlot = GetCouponPower(); break;
        }

        return Mathf.Abs(preferredSlot) % couponShapes.Length;
    }

    private void ApplyCouponDelta(int delta)
    {
        if (delta > 0)
            return;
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

    public int CalculateEndBonus(RhythmFinalForm finalForm)
    {
        switch (finalForm)
        {
            case RhythmFinalForm.Queen:
                return Mathf.FloorToInt(hiddenScore / 3.3333f);
            case RhythmFinalForm.Rabbit:
                return Mathf.FloorToInt(hiddenScore / 5.0f);
            case RhythmFinalForm.Frog:
                return Mathf.FloorToInt(hiddenScore / 6.6666f);
            case RhythmFinalForm.Worm:
            default:
                return 0;
        }
    }

    public int QueenLifeScoreMultiplierCharges => queenLifeMultiplierCharges;
    public int QueenLifeMultiplierCharges => QueenLifeScoreMultiplierCharges;

    public void AddQueenLifeMultiplierLevel(int amount = 1)
    {
        AddQueenLifeScoreMultiplierLevel(amount);
    }

    public void AddQueenLifeMultiplierCharge(int amount = 1)
    {
        AddQueenLifeScoreMultiplierCharge(amount);
    }

    public void ResetQueenLifeMultiplier()
    {
        ResetQueenLifeScoreMultiplier();
    }

    public void AddQueenLifeScoreMultiplierLevel(int amount = 1)
    {
        AddQueenLifeScoreMultiplierCharge(amount);
    }

    public void AddQueenLifeScoreMultiplierCharge(int amount = 1)
    {
        if (amount <= 0)
            return;

        int maxCharges = Mathf.Max(0, maxQueenLifeScoreMultiplierCharges);
        queenLifeMultiplierCharges = Mathf.Clamp(queenLifeMultiplierCharges + amount, 0, maxCharges);

        NotifyChanged();
        NotifyQueenLifeChanged();
    }

    public void ResetQueenLifeScoreMultiplier()
    {
        if (queenLifeMultiplierCharges == 0)
            return;

        queenLifeMultiplierCharges = 0;
        NotifyChanged();
        NotifyQueenLifeChanged();
    }

    private float GetQueenLifeScoreMultiplier()
    {
        int maxCharges = Mathf.Max(0, maxQueenLifeScoreMultiplierCharges);
        int charges = Mathf.Clamp(queenLifeMultiplierCharges, 0, maxCharges);
        return 1f + charges * Mathf.Max(0f, queenLifeMultiplierPerCharge);
    }

    public void SetFormCouponGrowthMultiplier(float multiplier)
    {
        FormCouponGrowthMultiplier = Mathf.Max(0f, multiplier);
    }

    private void NotifyQueenLifeChanged()
    {
        float multiplier = GetQueenLifeScoreMultiplier();
        OnQueenLifeScoreMultiplierChanged?.Invoke(queenLifeMultiplierCharges, multiplier);
        OnQueenLifeMultiplierChanged?.Invoke(queenLifeMultiplierCharges, multiplier);
    }

    public int ApplyEndBonus(RhythmFinalForm finalForm)
    {
        int bonus = CalculateEndBonus(finalForm);
        hiddenScore = Mathf.Clamp(hiddenScore + bonus, 0, maxScore);
        NotifyChanged();
        return bonus;
    }

    public void DebugSetCouponsToMaximum()
    {
        EnsureCouponGrowthCharges();
        for (int i = 0; i < couponShapes.Length; i++)
        {
            couponShapes[i] = maxCouponValue;
            couponGrowthCharges[i] = 0f;
            lastCouponGrowthContributions[i] = 0f;
        }
        NotifyChanged();
    }

    public void DebugResetCoupons()
    {
        EnsureCouponGrowthCharges();
        Array.Clear(couponShapes, 0, couponShapes.Length);
        Array.Clear(couponGrowthCharges, 0, couponGrowthCharges.Length);
        Array.Clear(lastCouponGrowthContributions, 0, lastCouponGrowthContributions.Length);
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        OnScoreChanged?.Invoke();
        OnCouponsChanged?.Invoke(couponShapes);
    }
}
