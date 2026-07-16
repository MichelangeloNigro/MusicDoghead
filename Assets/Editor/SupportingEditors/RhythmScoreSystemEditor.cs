#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RhythmScoreSystem))]
public class RhythmScoreSystemEditor : Editor
{
    private bool scoringOpen = true;
    private bool timingOpen = true;
    private bool couponsOpen = true;
    private bool couponMapOpen = true;
    private bool failuresOpen;
    private bool flowOpen;
    private bool runtimeOpen;
    private bool debugOpen;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        EditorGUILayout.HelpBox(
            "Core score tuning is grouped below. Runtime values are read-only while playing.",
            MessageType.Info
        );

        DrawScoringSection();
        DrawTimingSection();
        DrawCouponSection();
        DrawCouponMap();
        DrawFailureSection();
        DrawFlowSection();
        DrawRuntimeSection();
        DrawDebugSection();

        serializedObject.ApplyModifiedProperties();
    }

    private void DrawScoringSection()
    {
        if (!BeginSection("Base Score & Multipliers", ref scoringOpen))
            return;

        Draw("maxScore", "Maximum Score");
        Draw("perfectBaseScore", "Perfect Base Score");
        Draw("goodBaseScore", "Good Base Score");
        EditorGUILayout.Space(3f);
        Draw("comboMultiplierCap", "Combo At Maximum Bonus");
        Draw("maxComboMultiplierBonus", "Maximum Combo Bonus");
        Draw("freestyleMultiplierPerCharge", "Freestyle Bonus Per Charge");
        Draw("maxFreestyleMultiplierBonus", "Maximum Freestyle Bonus");
        EditorGUILayout.Space(3f);
        Draw("queenLifeMultiplierPerCharge", "Queen Life Bonus Per Charge");
        Draw("maxQueenLifeScoreMultiplierCharges", "Maximum Queen Life Charges");
        EndSection();
    }

    private void DrawTimingSection()
    {
        if (!BeginSection("Timing & Song Sections", ref timingOpen))
            return;

        Draw("perfectCenterMultiplier", "Perfect Center");
        Draw("perfectEdgeMultiplier", "Perfect Edge");
        Draw("goodCenterMultiplier", "Good Center");
        Draw("goodEdgeMultiplier", "Good Edge");
        Draw("badTimingMultiplier", "Bad Timing");
        EditorGUILayout.Space(3f);
        Draw("calmSectionMultiplier", "Calm");
        Draw("normalSectionMultiplier", "Normal");
        Draw("chorusSectionMultiplier", "Chorus");
        Draw("chaoticSectionMultiplier", "Chaotic");
        Draw("sectionEnergyMinMultiplier", "Minimum Section Energy");
        Draw("sectionEnergyMaxMultiplier", "Maximum Section Energy");
        EndSection();
    }

    private void DrawCouponSection()
    {
        if (!BeginSection("Coupon Growth & Score Power", ref couponsOpen))
            return;

        Draw("maxCouponValue", "Maximum Coupon Level");
        Draw("maxCouponMultiplierBonus", "Maximum Coupon Score Bonus");
        Draw("maxCouponUpgradesPerHit", "Maximum Upgrades Per Hit");
        EditorGUILayout.Space(3f);
        Draw("couponGrowthBaseThreshold", "Level 0 Threshold");
        Draw("couponThresholdGrowthPerLevel", "Threshold Growth Per Level");
        Draw("couponInfluenceFalloff", "Distance Influence Falloff");
        Draw("minimumCouponInfluence", "Minimum Influence");
        EditorGUILayout.Space(3f);
        Draw("perfectCouponGrowthBase", "Perfect Base Progress");
        Draw("perfectMultiplierGrowth", "Perfect Multiplier Progress");
        Draw("goodCouponGrowthBase", "Good Base Progress");
        Draw("goodMultiplierGrowth", "Good Multiplier Progress");
        EndSection();
    }

    private void DrawCouponMap()
    {
        if (!BeginSection("Obstacle → Preferred Coupon", ref couponMapOpen))
            return;

        EditorGUILayout.LabelField("Obstacle", "Coupon Slot", EditorStyles.boldLabel);
        DrawMapRow("A", "preferredCouponA");
        DrawMapRow("B", "preferredCouponB");
        DrawMapRow("Up", "preferredCouponUp");
        DrawMapRow("Down", "preferredCouponDown");
        DrawMapRow("A + B", "preferredCouponAB");
        DrawMapRow("A + Up", "preferredCouponAUp");
        DrawMapRow("A + Down", "preferredCouponADown");
        DrawMapRow("B + Up", "preferredCouponBUp");
        DrawMapRow("B + Down", "preferredCouponBDown");
        EditorGUILayout.HelpBox(
            "Slots use visual order 0–6. Mature preferred coupons automatically redirect more progress to adjacent slots.",
            MessageType.None
        );
        EndSection();
    }

    private void DrawFailureSection()
    {
        if (!BeginSection("Failures & Coupon Damage", ref failuresOpen))
            return;

        Draw("badScorePenalty", "Bad Score Penalty");
        Draw("missScorePenalty", "Miss Score Penalty");
        Draw("badCouponDecay", "Bad Coupon Damage");
        Draw("missCouponRemainingPercent", "Coupon Power Remaining After Miss");
        Draw("badCouponChargeLoss", "Bad Progress Loss");
        EndSection();
    }

    private void DrawFlowSection()
    {
        if (!BeginSection("Flow & Freestyle", ref flowOpen))
            return;

        Draw("perfectEnergyGain", "Perfect Flow Gain");
        Draw("goodEnergyGain", "Good Flow Gain");
        Draw("badEnergyLoss", "Bad Flow Loss");
        Draw("missEnergyLoss", "Miss Flow Loss");
        Draw("freestyleEnergyGain", "Freestyle Flow Gain");
        Draw("maxFreestyleCharge", "Maximum Freestyle Charge");
        EndSection();
    }

    private void DrawRuntimeSection()
    {
        if (!BeginSection("Runtime State", ref runtimeOpen))
            return;

        using (new EditorGUI.DisabledScope(true))
        {
            Draw("currentSectionType", "Current Section");
            Draw("currentSectionEnergy", "Section Energy");
            Draw("hiddenScore", "Score");
            Draw("clearStreak", "Current Streak");
            Draw("highestStreak", "Highest Streak");
            Draw("musicEnergy", "Flow");
            Draw("freestyleCharge", "Freestyle Charge");
            Draw("queenLifeMultiplierCharges", "Queen Life Charges");
            EditorGUILayout.LabelField("Queen Life Multiplier", ((RhythmScoreSystem)target).QueenLifeScoreMultiplier.ToString("0.00"));
            Draw("couponShapes", "Coupon Levels", true);
            Draw("couponGrowthCharges", "Coupon Progress", true);
        }
        EndSection();
    }

    private void DrawDebugSection()
    {
        if (!BeginSection("Debug", ref debugOpen))
            return;

        Draw("enableScoreDebug", "Record Debug Entries");
        Draw("logScoreDebugToConsole", "Log To Console");
        Draw("maxDebugEntries", "Maximum Entries");
        EndSection();
    }

    private void DrawMapRow(string obstacleName, string propertyName)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(obstacleName, GUILayout.Width(110f));
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            property.intValue = EditorGUILayout.IntSlider(property.intValue, 0, 6);
        }
    }

    private void Draw(string propertyName, string label, bool includeChildren = false)
    {
        EditorGUILayout.PropertyField(
            serializedObject.FindProperty(propertyName),
            new GUIContent(label),
            includeChildren
        );
    }

    private static bool BeginSection(string title, ref bool open)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        open = EditorGUILayout.Foldout(open, title, true, EditorStyles.foldoutHeader);

        if (!open)
            EditorGUILayout.EndVertical();

        return open;
    }

    private static void EndSection()
    {
        EditorGUILayout.EndVertical();
        EditorGUILayout.Space(2f);
    }
}
#endif
