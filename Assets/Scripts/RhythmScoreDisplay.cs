using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class RhythmScoreDisplay : MonoBehaviour
{
    [Header("Debug")]
    public bool showDebugNumber = false;
    public TMP_Text debugScoreText;
    [Header("Coupon Reactions")]
    public float reactionPulseScale = 1.35f;
    public float reactionJumpDistance = 18f;
    public float reactionReturnSpeed = 8f;
    public float comboOrbitSpeedBoost = 2.5f;
    public float comboOrbitBoostDuration = 0.35f;
    private Vector3[] reactionOffsets;
    private float orbitBoostUntil = -999f;
    [Header("Debug Panel")]
    public bool showDebugPanel = true;
    public TMP_Text debugDetailsText;
    public TMP_Text debugCouponsText;
    [Header("References")]
    public RhythmScoreSystem scoreSystem;

    [Header("Coupon Images")]
    public Image[] couponImages = new Image[7];

    [Header("Shape Sprites")]
    public Sprite[] shapeSprites = new Sprite[15];

    [Header("Carousel Motion")]
    public float orbitWidth = 260f;
    public float orbitHeight = 32f;
    public float orbitSpeed = 1f;
    public float pulseScale = 1.15f;
    [Header("Chaotic Coupon Visuals")]
    public bool useChaoticCouponPositions = true;
    public float chaosXAmount = 28f;
    public float chaosYAmount = 22f;
    public float chaosRotationAmount = 12f;
    [Range(0f, 0.5f)] public float orbitSpeedVariation = 0.18f;
    [Range(0f, 0.5f)] public float orbitRadiusVariation = 0.22f;
    [Range(0f, 0.5f)] public float couponScaleVariation = 0.16f;


    private Vector3[] basePositions;
    private int[] lastShapes;

    private void Awake()
    {
        basePositions = new Vector3[couponImages.Length];
        lastShapes = new int[couponImages.Length];
        reactionOffsets = new Vector3[couponImages.Length];
        for (int i = 0; i < couponImages.Length; i++)
        {
            if (couponImages[i] != null)
                basePositions[i] = couponImages[i].rectTransform.anchoredPosition;

            lastShapes[i] = -1;
        }
    }
    private void OnEnable()
    {
        if (scoreSystem != null)
        {
            scoreSystem.OnCouponsChanged += UpdateCoupons;
            scoreSystem.OnCouponReaction += PlayCouponReaction;
            UpdateCoupons(scoreSystem.couponShapes);
        }
    }
    private void OnDisable()
    {
        if (scoreSystem != null)
        {
            scoreSystem.OnCouponsChanged -= UpdateCoupons;
            scoreSystem.OnCouponReaction -= PlayCouponReaction;
        }
    }

    private void Update()
    {
        AnimateCarousel();

        if (showDebugNumber && debugScoreText != null && scoreSystem != null)
            debugScoreText.text = scoreSystem.hiddenScore.ToString();
        else if (!showDebugNumber && debugScoreText != null)
            debugScoreText.text = string.Empty;

        UpdateDebugPanel();
    }
    private void UpdateDebugPanel()
    {
        if (!RhythmDebugManager.ScoreDebugPanelEnabled(showDebugPanel) || scoreSystem == null)
        {
            if (debugDetailsText != null)
                debugDetailsText.text = string.Empty;
            if (debugCouponsText != null)
                debugCouponsText.text = string.Empty;
            return;
        }

        RhythmScoreDebugEntry entry = null;

        if (scoreSystem.debugEntries != null && scoreSystem.debugEntries.Count > 0)
            entry = scoreSystem.debugEntries[scoreSystem.debugEntries.Count - 1];

        if (debugDetailsText != null)
        {
            if (entry == null)
            {
                debugDetailsText.text =
                    "Score Debug\n" +
                    "Waiting for first hit...";
            }
            else
            {
                debugDetailsText.text =
                 "Score Debug\n" +
                 $"{entry.judgement} {entry.eventType}\n" +
                 $"Section: {entry.sectionType}\n" +

                 $"\nPOINTS\n" +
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
        
    }

        if (debugCouponsText != null)
            debugCouponsText.text = BuildCouponProgressDebug();
    }

    private string BuildCouponProgressDebug()
    {
        if (scoreSystem.couponShapes == null || scoreSystem.couponGrowthCharges == null)
            return "Coupon Progress\nUnavailable";

        StringBuilder text = new("Coupon Progress\n");
        text.AppendLine($"Queen Life: Charges {scoreSystem.queenLifeMultiplierCharges:00}  x{scoreSystem.QueenLifeScoreMultiplier:0.00}");
        int count = Mathf.Min(
            scoreSystem.couponShapes.Length,
            scoreSystem.couponGrowthCharges.Length
        );

        for (int i = 0; i < count; i++)
        {
            int level = scoreSystem.couponShapes[i];
            float lastContribution = scoreSystem.lastCouponGrowthContributions != null &&
                                     i < scoreSystem.lastCouponGrowthContributions.Length
                ? scoreSystem.lastCouponGrowthContributions[i]
                : 0f;

            if (level >= scoreSystem.maxCouponValue)
            {
                text.AppendLine($"{i}: Lv {level:00}  MAX  | last +{lastContribution:0.000}");
                continue;
            }

            float threshold = scoreSystem.GetCouponUpgradeThreshold(level);
            float remaining = Mathf.Max(0f, threshold - scoreSystem.couponGrowthCharges[i]);
            text.AppendLine(
                $"{i}: Lv {level:00}  need {remaining:0.000}  | last +{lastContribution:0.000}"
            );
        }

        return text.ToString().TrimEnd();
    }
    private void UpdateCoupons(int[] shapes)
    {
        if (shapes == null || shapeSprites == null || shapeSprites.Length == 0)
            return;

        int count = Mathf.Min(couponImages.Length, shapes.Length);

        for (int visualIndex = 0; visualIndex < count; visualIndex++)
        {
            if (couponImages[visualIndex] == null)
                continue;

            int shape = Mathf.Clamp(shapes[visualIndex], 0, shapeSprites.Length - 1);

            if (shapeSprites[shape] != null)
                couponImages[visualIndex].sprite = shapeSprites[shape];

            if (lastShapes[visualIndex] != shape)
            {
                couponImages[visualIndex].rectTransform.localScale = Vector3.one * pulseScale;
                lastShapes[visualIndex] = shape;
            }
        }
    }
    private void PulseCouponRange(int start, int end)
    {
        for (int i = start; i <= end; i++)
            PulseCoupon(i, reactionPulseScale);
    }

    private void PulseAllCoupons(float scaleMultiplier = 1f)
    {
        for (int i = 0; i < couponImages.Length; i++)
            PulseCoupon(i, reactionPulseScale * scaleMultiplier);
    }

    private void PulseCoupon(int index, float scale)
    {
        if (index < 0 || index >= couponImages.Length)
            return;

        if (couponImages[index] == null)
            return;

        couponImages[index].rectTransform.localScale = Vector3.one * scale;
    }

    private void JumpAllCoupons(Vector3 offset)
    {
        for (int i = 0; i < reactionOffsets.Length; i++)
            reactionOffsets[i] += offset;
    }
    private void PlayCouponReaction(string obstacleType, RhythmJudgement judgement, int[] coupons)
    {
        if (couponImages == null || couponImages.Length == 0)
            return;

        bool combo = !string.IsNullOrEmpty(obstacleType) && obstacleType.Contains("_");

        if (combo)
        {
            orbitBoostUntil = Time.time + comboOrbitBoostDuration;
            PulseAllCoupons();
            return;
        }

        switch (obstacleType)
        {
            case "A":
                PulseCouponRange(0, 2);
                break;

            case "B":
                PulseCouponRange(4, 6);
                break;

            case "UP":
                JumpAllCoupons(Vector3.up * reactionJumpDistance);
                break;

            case "DOWN":
                JumpAllCoupons(Vector3.down * reactionJumpDistance);
                break;

            default:
                if (judgement == RhythmJudgement.Miss)
                    JumpAllCoupons(Vector3.down * reactionJumpDistance * 1.5f);
                break;
        }

        if (judgement == RhythmJudgement.Perfect)
            PulseAllCoupons(1.08f);
    }
    private void AnimateCarousel()
    {
        float activeOrbitSpeed = orbitSpeed;

        if (Time.time < orbitBoostUntil)
            activeOrbitSpeed *= comboOrbitSpeedBoost;

        float time = Time.time * activeOrbitSpeed;
        for (int i = 0; i < couponImages.Length; i++)
        {
            if (couponImages[i] == null)
                continue;

            RectTransform rect = couponImages[i].rectTransform;

            float visualSeed = Mathf.Sin((i + 1) * 91.345f);
            float individualSpeed = 1f + visualSeed * orbitSpeedVariation;
            float phase = time * individualSpeed + ((float)i / couponImages.Length) * Mathf.PI * 2f;
            float radiusScale = 1f + Mathf.Cos((i + 1) * 47.123f) * orbitRadiusVariation;

            float x = Mathf.Cos(phase) * orbitWidth * 0.5f * radiusScale;
            float y = Mathf.Sin(phase) * orbitHeight * 0.5f * radiusScale;
            Vector3 chaosOffset = Vector3.zero;
            float chaosRotation = 0f;

            if (useChaoticCouponPositions && scoreSystem != null)
            {
                int couponValue = 0;

                if (scoreSystem.couponShapes != null && i < scoreSystem.couponShapes.Length)
                    couponValue = scoreSystem.couponShapes[i];

                float seed = i * 12.9898f + couponValue * 78.233f;

                float chaosX = Mathf.Sin(seed) * chaosXAmount;
                float chaosY = Mathf.Cos(seed * 1.37f) * chaosYAmount;

                chaosOffset = new Vector3(chaosX, chaosY, 0f);

                chaosRotation = Mathf.Sin(seed * 0.71f) * chaosRotationAmount;
            }
            reactionOffsets[i] = Vector3.Lerp(
                reactionOffsets[i],
                Vector3.zero,
                Time.deltaTime * reactionReturnSpeed
            );

            rect.anchoredPosition =
         basePositions[i] +
         new Vector3(x, y, 0f) +
         reactionOffsets[i] +
         chaosOffset;
            rect.localRotation = Quaternion.Euler(0f, 0f, chaosRotation);
            float depth = Mathf.InverseLerp(-1f, 1f, Mathf.Sin(phase));
            float individualScale = 1f + visualSeed * couponScaleVariation;
            float scale = Mathf.Lerp(0.85f, 1.15f, depth) * individualScale;

            if (scoreSystem != null &&
                scoreSystem.couponShapes != null &&
                i < scoreSystem.couponShapes.Length)
            {
                float valueBoost = Mathf.Clamp01(scoreSystem.couponShapes[i] / 14f);
                scale += valueBoost * 0.25f;
            }

            rect.localScale = Vector3.Lerp(
                rect.localScale,
                Vector3.one * scale,
                Time.deltaTime * 8f
            );
        }
    }

}
