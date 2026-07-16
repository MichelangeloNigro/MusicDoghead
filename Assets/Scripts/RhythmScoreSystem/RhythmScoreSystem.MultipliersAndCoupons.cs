using System.Collections.Generic;
using System;
using UnityEngine;

public partial class RhythmScoreSystem
{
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
}
