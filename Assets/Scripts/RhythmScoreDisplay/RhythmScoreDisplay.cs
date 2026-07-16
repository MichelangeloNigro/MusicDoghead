using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class RhythmScoreDisplay : MonoBehaviour
{
    private const int CouponCount = 7;
    private const int MaxShapeIndex = 14;

    [Header("References")]
    public RhythmScoreSystem scoreSystem;

    [Header("Debug")]
    public bool showDebugNumber = false;
    public TMP_Text debugScoreText;

    [Header("Debug Panel")]
    public bool showDebugPanel = true;
    public TMP_Text debugDetailsText;
    public TMP_Text debugCouponsText;

    [Header("Coupon Images")]
    public Image[] couponImages = new Image[CouponCount];

    [Header("Shape Sprites")]
    public Sprite[] shapeSprites = new Sprite[MaxShapeIndex + 1];

    [Header("Carousel Motion")]
    public float orbitWidth = 260f;
    public float orbitHeight = 32f;
    public float orbitSpeed = 1f;
    public float pulseScale = 1.15f;

    [Header("Coupon Reactions")]
    public float reactionPulseScale = 1.35f;
    public float reactionJumpDistance = 18f;
    public float reactionReturnSpeed = 8f;
    public float comboOrbitSpeedBoost = 2.5f;
    public float comboOrbitBoostDuration = 0.35f;

    [Header("Chaotic Coupon Visuals")]
    public bool useChaoticCouponPositions = true;
    public float chaosXAmount = 28f;
    public float chaosYAmount = 22f;
    public float chaosRotationAmount = 12f;
    [Range(0f, 0.5f)] public float orbitSpeedVariation = 0.18f;
    [Range(0f, 0.5f)] public float orbitRadiusVariation = 0.22f;
    [Range(0f, 0.5f)] public float couponScaleVariation = 0.16f;

    private Vector3[] basePositions;
    private Vector3[] reactionOffsets;
    private int[] lastShapes;
    private float orbitBoostUntil = -999f;

    private void Awake()
    {
        int count = couponImages != null ? couponImages.Length : 0;
        basePositions = new Vector3[count];
        reactionOffsets = new Vector3[count];
        lastShapes = new int[count];

        for (int i = 0; i < count; i++)
        {
            Image image = couponImages[i];
            if (image != null)
                basePositions[i] = image.rectTransform.anchoredPosition;

            lastShapes[i] = -1;
        }
    }

    private void OnEnable()
    {
        if (scoreSystem == null)
            return;

        scoreSystem.OnCouponsChanged += UpdateCoupons;
        scoreSystem.OnCouponReaction += PlayCouponReaction;
        UpdateCoupons(scoreSystem.couponShapes);
    }

    private void OnDisable()
    {
        if (scoreSystem == null)
            return;

        scoreSystem.OnCouponsChanged -= UpdateCoupons;
        scoreSystem.OnCouponReaction -= PlayCouponReaction;
    }

    private void Update()
    {
        AnimateCarousel();
        UpdateDebugNumber();
        UpdateDebugPanel();
    }

    private void UpdateDebugNumber()
    {
        if (debugScoreText == null)
            return;

        debugScoreText.text = showDebugNumber && scoreSystem != null
            ? scoreSystem.hiddenScore.ToString()
            : string.Empty;
    }

    private void UpdateDebugPanel()
    {
        if (!RhythmDebugManager.ScoreDebugPanelEnabled(showDebugPanel) || scoreSystem == null)
        {
            ClearDebugPanel();
            return;
        }

        if (debugDetailsText != null)
            debugDetailsText.text = BuildLatestScoreDebug();

        if (debugCouponsText != null)
            debugCouponsText.text = BuildCouponProgressDebug();
    }

    private void ClearDebugPanel()
    {
        if (debugDetailsText != null)
            debugDetailsText.text = string.Empty;
        if (debugCouponsText != null)
            debugCouponsText.text = string.Empty;
    }

    private string BuildLatestScoreDebug()
    {
        RhythmScoreDebugEntry entry = GetLatestDebugEntry();
        if (entry == null)
            return "Score Debug\nWaiting for first hit...";

        return
            "Score Debug\n" +
            $"{entry.judgement} {entry.eventType}\n" +
            $"Section: {entry.sectionType}\n" +
            "\nPOINTS\n" +
            $"Base Points: {entry.judgementBaseScore}\n" +
            $"Timing: {entry.timingDifference:0.000}s x{entry.timingMultiplier:0.00}\n" +
            $"Section: x{entry.sectionMultiplier:0.00}\n" +
            $"Combo: x{entry.comboMultiplier:0.00}\n" +
            $"Freestyle: x{entry.freestyleMultiplier:0.00}\n" +
            $"Coupons: x{entry.couponMultiplier:0.00}\n" +
            $"Queen Life: x{entry.queenLifeMultiplier:0.00} Charges {entry.queenLifeChargesAfter}\n" +
            $"Final Score Mult: x{entry.energyMultiplier:0.00}\n" +
            $"Points Gained: {entry.multipliedGain:+#;-#;0}\n" +
            $"Score: {entry.scoreBefore} -> {entry.scoreAfter}";
    }

    private RhythmScoreDebugEntry GetLatestDebugEntry()
    {
        if (scoreSystem == null || scoreSystem.debugEntries == null || scoreSystem.debugEntries.Count == 0)
            return null;

        return scoreSystem.debugEntries[scoreSystem.debugEntries.Count - 1];
    }

    private string BuildCouponProgressDebug()
    {
        if (scoreSystem.couponShapes == null || scoreSystem.couponGrowthCharges == null)
            return "Coupon Progress\nUnavailable";

        StringBuilder text = new("Coupon Progress\n");
        text.AppendLine($"Queen Life: Charges {scoreSystem.queenLifeMultiplierCharges:00}  x{scoreSystem.QueenLifeScoreMultiplier:0.00}");

        int count = Mathf.Min(scoreSystem.couponShapes.Length, scoreSystem.couponGrowthCharges.Length);
        for (int i = 0; i < count; i++)
            AppendCouponDebugRow(text, i);

        return text.ToString().TrimEnd();
    }

    private void AppendCouponDebugRow(StringBuilder text, int index)
    {
        int level = scoreSystem.couponShapes[index];
        float lastContribution = scoreSystem.lastCouponGrowthContributions != null &&
                                 index < scoreSystem.lastCouponGrowthContributions.Length
            ? scoreSystem.lastCouponGrowthContributions[index]
            : 0f;

        if (level >= scoreSystem.maxCouponValue)
        {
            text.AppendLine($"{index}: Lv {level:00}  MAX  | last +{lastContribution:0.000}");
            return;
        }

        float threshold = scoreSystem.GetCouponUpgradeThreshold(level);
        float remaining = Mathf.Max(0f, threshold - scoreSystem.couponGrowthCharges[index]);
        text.AppendLine($"{index}: Lv {level:00}  need {remaining:0.000}  | last +{lastContribution:0.000}");
    }

    private void UpdateCoupons(int[] shapes)
    {
        if (shapes == null || shapeSprites == null || shapeSprites.Length == 0 || couponImages == null)
            return;

        int count = Mathf.Min(couponImages.Length, shapes.Length);
        for (int i = 0; i < count; i++)
            UpdateCouponSprite(i, shapes[i]);
    }

    private void UpdateCouponSprite(int index, int shapeValue)
    {
        Image image = couponImages[index];
        if (image == null)
            return;

        int shape = Mathf.Clamp(shapeValue, 0, shapeSprites.Length - 1);
        if (shapeSprites[shape] != null)
            image.sprite = shapeSprites[shape];

        if (lastShapes[index] == shape)
            return;

        image.rectTransform.localScale = Vector3.one * pulseScale;
        lastShapes[index] = shape;
    }

    private void PlayCouponReaction(string obstacleType, RhythmJudgement judgement, int[] coupons)
    {
        if (couponImages == null || couponImages.Length == 0)
            return;

        bool isCombo = !string.IsNullOrEmpty(obstacleType) && obstacleType.Contains("_");
        if (isCombo)
        {
            orbitBoostUntil = Time.time + comboOrbitBoostDuration;
            PulseCoupons(0, couponImages.Length - 1, reactionPulseScale);
            return;
        }

        switch (obstacleType)
        {
            case "A":
                PulseCoupons(0, 2, reactionPulseScale);
                break;
            case "B":
                PulseCoupons(4, 6, reactionPulseScale);
                break;
            case "UP":
                JumpCoupons(Vector3.up * reactionJumpDistance);
                break;
            case "DOWN":
                JumpCoupons(Vector3.down * reactionJumpDistance);
                break;
            default:
                if (judgement == RhythmJudgement.Miss)
                    JumpCoupons(Vector3.down * reactionJumpDistance * 1.5f);
                break;
        }

        if (judgement == RhythmJudgement.Perfect)
            PulseCoupons(0, couponImages.Length - 1, reactionPulseScale * 1.08f);
    }

    private void PulseCoupons(int start, int end, float scale)
    {
        if (couponImages == null)
            return;

        start = Mathf.Max(0, start);
        end = Mathf.Min(couponImages.Length - 1, end);

        for (int i = start; i <= end; i++)
        {
            Image image = couponImages[i];
            if (image != null)
                image.rectTransform.localScale = Vector3.one * scale;
        }
    }

    private void JumpCoupons(Vector3 offset)
    {
        if (reactionOffsets == null)
            return;

        for (int i = 0; i < reactionOffsets.Length; i++)
            reactionOffsets[i] += offset;
    }

    private void AnimateCarousel()
    {
        if (couponImages == null || basePositions == null || reactionOffsets == null)
            return;

        float activeOrbitSpeed = Time.time < orbitBoostUntil ? orbitSpeed * comboOrbitSpeedBoost : orbitSpeed;
        float time = Time.time * activeOrbitSpeed;

        for (int i = 0; i < couponImages.Length; i++)
            AnimateCoupon(i, time);
    }

    private void AnimateCoupon(int index, float time)
    {
        Image image = couponImages[index];
        if (image == null)
            return;

        RectTransform rect = image.rectTransform;
        float visualSeed = Mathf.Sin((index + 1) * 91.345f);
        float phase = GetOrbitPhase(index, time, visualSeed);
        Vector3 orbitOffset = GetOrbitOffset(index, phase);
        Vector3 chaosOffset = GetChaosOffset(index, out float chaosRotation);

        reactionOffsets[index] = Vector3.Lerp(reactionOffsets[index], Vector3.zero, Time.deltaTime * reactionReturnSpeed);
        rect.anchoredPosition = basePositions[index] + orbitOffset + reactionOffsets[index] + chaosOffset;
        rect.localRotation = Quaternion.Euler(0f, 0f, chaosRotation);
        rect.localScale = Vector3.Lerp(rect.localScale, Vector3.one * GetCouponScale(index, phase, visualSeed), Time.deltaTime * 8f);
    }

    private float GetOrbitPhase(int index, float time, float visualSeed)
    {
        float individualSpeed = 1f + visualSeed * orbitSpeedVariation;
        return time * individualSpeed + ((float)index / Mathf.Max(1, couponImages.Length)) * Mathf.PI * 2f;
    }

    private Vector3 GetOrbitOffset(int index, float phase)
    {
        float radiusScale = 1f + Mathf.Cos((index + 1) * 47.123f) * orbitRadiusVariation;
        float x = Mathf.Cos(phase) * orbitWidth * 0.5f * radiusScale;
        float y = Mathf.Sin(phase) * orbitHeight * 0.5f * radiusScale;
        return new Vector3(x, y, 0f);
    }

    private Vector3 GetChaosOffset(int index, out float rotation)
    {
        rotation = 0f;
        if (!useChaoticCouponPositions || scoreSystem == null)
            return Vector3.zero;

        int couponValue = scoreSystem.couponShapes != null && index < scoreSystem.couponShapes.Length
            ? scoreSystem.couponShapes[index]
            : 0;

        float seed = index * 12.9898f + couponValue * 78.233f;
        rotation = Mathf.Sin(seed * 0.71f) * chaosRotationAmount;
        return new Vector3(Mathf.Sin(seed) * chaosXAmount, Mathf.Cos(seed * 1.37f) * chaosYAmount, 0f);
    }

    private float GetCouponScale(int index, float phase, float visualSeed)
    {
        float depth = Mathf.InverseLerp(-1f, 1f, Mathf.Sin(phase));
        float individualScale = 1f + visualSeed * couponScaleVariation;
        float scale = Mathf.Lerp(0.85f, 1.15f, depth) * individualScale;

        if (scoreSystem != null && scoreSystem.couponShapes != null && index < scoreSystem.couponShapes.Length)
        {
            float valueBoost = Mathf.Clamp01(scoreSystem.couponShapes[index] / (float)MaxShapeIndex);
            scale += valueBoost * 0.25f;
        }

        return scale;
    }
}
