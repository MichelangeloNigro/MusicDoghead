using System;

[Serializable]
public class RhythmScoreDebugEntry
{
    public float time;
    public string eventType;
    public string judgement;
    public string sectionType;
    public float timingDifference;
    public float timingMultiplier;

    public float couponGrowthMultiplier;
    public float couponGrowthChargeBefore;
    public float couponGrowthChargeAfter;
    public float couponGrowthThreshold;
    public int streakBefore;
    public int streakAfter;

    public int judgementBaseScore;
    public int baseGain;
    public int accuracyBonus;
    public int typeBonus;
    public int freestyleBonus;

    public int rawGain;

    public float sectionMultiplier;
    public float comboMultiplier;
    public float freestyleMultiplier;
    public float couponMultiplier;
    public float queenLifeMultiplier;
    public int queenLifeChargesBefore;
    public int queenLifeChargesAfter;
    public float energyMultiplier;

    public int multipliedGain;

    public int scoreBefore;
    public int scoreAfterRawGain;
    public int couponMutationGain;
    public int finalScoreDelta;
    public int scoreAfter;

    public int couponDelta;
    public int couponPowerBefore;
    public int couponPowerAfter;

    public int freestyleBefore;
    public int freestyleAfter;

    public float musicEnergyBefore;
    public float musicEnergyAfter;

    public int[] couponsBefore;
    public int[] couponsAfter;
}
