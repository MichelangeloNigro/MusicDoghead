using System.Collections.Generic;
using System;
using UnityEngine;

public partial class RhythmScoreSystem
{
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
