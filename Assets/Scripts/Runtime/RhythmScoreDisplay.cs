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
    [Header("Visual Coupon Shuffle")]
    public bool shuffleCouponVisualOrder = true;
    public bool reshuffleVisualOrderOnEnable = true;

    private int[] visualCouponOrder;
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
        if (shuffleCouponVisualOrder)
            ShuffleVisualCouponOrder();
    }
    private void ShuffleVisualCouponOrder()
    {
        visualCouponOrder = new int[couponImages.Length];

        for (int i = 0; i < visualCouponOrder.Length; i++)
            visualCouponOrder[i] = i;

        for (int i = visualCouponOrder.Length - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);

            int temp = visualCouponOrder[i];
            visualCouponOrder[i] = visualCouponOrder[j];
            visualCouponOrder[j] = temp;
        }
    }
    private void OnEnable()
    {
        if (shuffleCouponVisualOrder && reshuffleVisualOrderOnEnable)
            ShuffleVisualCouponOrder();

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

        UpdateDebugPanel();
    }
    private void UpdateDebugPanel()
    {
        if (!showDebugPanel || scoreSystem == null)
            return;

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
                 $"Final Score Mult: x{entry.energyMultiplier:0.00}\n" +
                 $"Points Gained: {entry.multipliedGain:+#;-#;0}\n" +
                 $"Score: {entry.scoreBefore} -> {entry.scoreAfter}";
            }
        
    }

        if (debugCouponsText != null)
        {
            string currentCoupons = FormatCoupons(scoreSystem.couponShapes);

            if (entry == null)
            {
                debugCouponsText.text =
                    "Coupons\n" +
                    $"Now: {currentCoupons}";
            }
            else
            {
                debugCouponsText.text =
                 "Coupons\n" +
                 $"Before: {FormatCoupons(entry.couponsBefore)}\n" +
                 $"After:  {FormatCoupons(entry.couponsAfter)}\n" +
                 $"Now:    {currentCoupons}\n" +
                 $"Gained: {entry.couponDelta:+#;-#;0}";
            }
        }
    }
    private string FormatCoupons(int[] coupons)
    {
        if (coupons == null || coupons.Length == 0)
            return "-";

        if (visualCouponOrder == null || visualCouponOrder.Length != coupons.Length)
            ShuffleVisualCouponOrder();

        string result = "";

        for (int visualIndex = 0; visualIndex < coupons.Length; visualIndex++)
        {
            if (visualIndex > 0)
                result += " ";

            int logicIndex = shuffleCouponVisualOrder
                ? visualCouponOrder[visualIndex]
                : visualIndex;

            if (logicIndex < 0 || logicIndex >= coupons.Length)
                result += "??";
            else
                result += coupons[logicIndex].ToString("00");
        }

        return result;
    }
    private void UpdateCoupons(int[] shapes)
    {
        if (shapes == null || shapeSprites == null || shapeSprites.Length == 0)
            return;

        if (visualCouponOrder == null || visualCouponOrder.Length != couponImages.Length)
            ShuffleVisualCouponOrder();

        int count = Mathf.Min(couponImages.Length, shapes.Length);

        for (int visualIndex = 0; visualIndex < count; visualIndex++)
        {
            if (couponImages[visualIndex] == null)
                continue;

            int logicIndex = shuffleCouponVisualOrder
                ? visualCouponOrder[visualIndex]
                : visualIndex;

            if (logicIndex < 0 || logicIndex >= shapes.Length)
                continue;

            int shape = Mathf.Clamp(shapes[logicIndex], 0, shapeSprites.Length - 1);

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

            float phase = time + ((float)i / couponImages.Length) * Mathf.PI * 2f;

            float x = Mathf.Cos(phase) * orbitWidth * 0.5f;
            float y = Mathf.Sin(phase) * orbitHeight * 0.5f;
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
            float scale = Mathf.Lerp(0.85f, 1.15f, depth);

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