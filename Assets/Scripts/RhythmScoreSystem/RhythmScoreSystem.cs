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

public partial class RhythmScoreSystem : MonoBehaviour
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
    public int runPerfectCount { get; private set; }
    public int runGoodCount { get; private set; }
    public int runBadCount { get; private set; }
    public int runMissCount { get; private set; }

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
        runPerfectCount = 0;
        runGoodCount = 0;
        runBadCount = 0;
        runMissCount = 0;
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
}
