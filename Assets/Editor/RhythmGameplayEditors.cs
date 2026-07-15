#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RhythmGameController))]
public class RhythmGameControllerEditor : Editor
{
    private bool songOpen = true;
    private bool obstaclesOpen = true;
    private bool timingOpen = true;
    private bool inputOpen;
    private bool freestyleOpen;
    private bool audioOpen;
    private bool debugOpen;
    private bool runtimeOpen;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        DrawValidation();
        Section("Song & Systems", ref songOpen, () =>
        {
            Field("audioSource", "Song Audio Source", "AudioSource used as the authoritative song clock.");
            Field("chartJson", "Rhythm Chart", "JSON chart containing timed obstacles and song sections.");
            Field("autoAssignAudioClipFromChart", "Auto Assign Song From Chart", "In the Unity editor, tries to assign the AudioSource clip based on the chart JSON source path.");
            Field("scoreSystem", "Score System", "Owns all score, streak, coupon, flow, and freestyle state.");
            Field("autoStart", "Auto Start", "Start the song automatically when this component starts.");
        });
        Section("Obstacle Scene References", ref obstaclesOpen, () =>
        {
            Field("prefabSet", "Prefab Set", "Maps chart obstacle types to prefabs.");
            Field("spawnPoint", "Spawn Point", "All obstacles currently spawn at this position.");
            Field("hitPoint", "Hit Point", "Position obstacles reach at their chart hit time.");
            Field("obstacleParent", "Obstacle Parent", "Optional hierarchy parent for spawned obstacles.");
        });
        Section("Timing", ref timingOpen, () =>
        {
            Field("travelTime", "Default Travel Time", "Used when a chart event has no custom travel time.");
            Field("perfectWindow", "Perfect Window", "Maximum timing difference in seconds for Perfect.");
            Field("goodWindow", "Good Window", "Maximum timing difference in seconds for Good.");
            Field("badWindow", "Bad Window", "Maximum timing difference in seconds for Bad; later inputs miss.");
        });
        Section("Input", ref inputOpen, () =>
        {
            Field("buttonAKey", "Button A");
            Field("buttonBKey", "Button B");
            Field("upKey", "Up");
            Field("downKey", "Down");
            EditorGUILayout.Space(3f);
            Field("useInputLock", "Use Input Lock", "Prevents one physical action from registering repeatedly.");
            Field("defaultActionLockTime", "Single Action Lock");
            Field("comboActionLockTime", "Combo Action Lock");
            Field("debugInputLock", "Log Input Lock");
        });
        Section("Freestyle Input", ref freestyleOpen, () =>
        {
            Field("freestyleSafeDistanceFromObstacle", "Safe Distance", "Minimum time from the nearest obstacle for an empty input to count as freestyle.");
            Field("freestyleCooldown", "Cooldown");
            Field("maxFreestyleInputsBeforeObstacle", "Maximum Pending Inputs");
            Field("debugFreestyle", "Log Freestyle");
        });
        Section("Sound Effects", ref audioOpen, () =>
        {
            Field("obstacleSfxSet", "Obstacle SFX Set");
            Field("sfxAudioSource", "SFX Audio Source");
            Field("sfxVolume", "SFX Volume");
        });
        Section("Scene Debug", ref debugOpen, () =>
        {
            Field("showDebugGizmos", "Show Gizmos");
            Field("showHitWindowGizmo", "Show Hit Window");
            Field("showObstacleDebugLabels", "Show Scene Obstacle Labels");
            Field("showRuntimeObstacleInputLabels", "Show Runtime Input Labels", "Draw the required input text in the middle of each obstacle in the Game view.");
            Field("debugHitRadius", "Hit Radius");
            Field("debugSpawnColor", "Spawn Color");
            Field("debugHitColor", "Hit Color");
            Field("debugTravelLineColor", "Travel Line Color");
        });
        Section("Runtime State", ref runtimeOpen, () =>
        {
            RhythmGameController controller = (RhythmGameController)target;
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.Toggle("Started", controller.IsStarted);
                EditorGUILayout.FloatField("Song Time", controller.SongTime);
                EditorGUILayout.FloatField("Song Duration", controller.SongDuration);
                EditorGUILayout.TextField("Current Section", controller.CurrentSection?.type ?? "None");
            }
        });

        serializedObject.ApplyModifiedProperties();
    }

    private void DrawValidation()
    {
        string[] required = { "audioSource", "chartJson", "scoreSystem", "prefabSet", "spawnPoint", "hitPoint" };
        foreach (string name in required)
        {
            if (serializedObject.FindProperty(name).objectReferenceValue == null)
                EditorGUILayout.HelpBox($"Required reference missing: {ObjectNames.NicifyVariableName(name)}", MessageType.Warning);
        }
    }

    private void Field(string name, string label, string tooltip = "")
    {
        EditorGUILayout.PropertyField(serializedObject.FindProperty(name), new GUIContent(label, tooltip), true);
    }

    private static void Section(string title, ref bool open, System.Action draw)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        open = EditorGUILayout.Foldout(open, title, true, EditorStyles.foldoutHeader);
        if (open) draw();
        EditorGUILayout.EndVertical();
        EditorGUILayout.Space(2f);
    }
}

[CustomEditor(typeof(RhythmScoreDisplay))]
public class RhythmScoreDisplayEditor : Editor
{
    private bool referencesOpen = true;
    private bool motionOpen = true;
    private bool reactionsOpen;
    private bool variationOpen;
    private bool debugOpen;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        if (serializedObject.FindProperty("scoreSystem").objectReferenceValue == null)
            EditorGUILayout.HelpBox("Assign the RhythmScoreSystem this display observes.", MessageType.Warning);

        Section("References & Ordered Artwork", ref referencesOpen, () =>
        {
            Field("scoreSystem", "Score System", "The single source of score and coupon state.");
            Field("couponImages", "Coupon Images (Slots 0–6)", "Images are displayed in this exact logical order.");
            Field("shapeSprites", "Level Sprites (0–14)", "Sprite index corresponds to coupon level.");
        });
        Section("Carousel Motion", ref motionOpen, () =>
        {
            Field("orbitWidth", "Orbit Width");
            Field("orbitHeight", "Orbit Height");
            Field("orbitSpeed", "Orbit Speed");
            Field("pulseScale", "Upgrade Pulse Scale");
        });
        Section("Input Reactions", ref reactionsOpen, () =>
        {
            Field("reactionPulseScale", "Reaction Pulse");
            Field("reactionJumpDistance", "Jump Distance");
            Field("reactionReturnSpeed", "Return Speed");
            Field("comboOrbitSpeedBoost", "Combo Speed Boost");
            Field("comboOrbitBoostDuration", "Combo Boost Duration");
        });
        Section("Visual Variation", ref variationOpen, () =>
        {
            Field("useChaoticCouponPositions", "Use Position Variation");
            Field("chaosXAmount", "Horizontal Variation");
            Field("chaosYAmount", "Vertical Variation");
            Field("chaosRotationAmount", "Rotation Variation");
            Field("orbitSpeedVariation", "Speed Variation");
            Field("orbitRadiusVariation", "Radius Variation");
            Field("couponScaleVariation", "Scale Variation");
        });
        Section("Debug UI", ref debugOpen, () =>
        {
            Field("showDebugNumber", "Show Score Number");
            Field("debugScoreText", "Score Text");
            Field("showDebugPanel", "Show Detailed Panel");
            Field("debugDetailsText", "Details Text");
            Field("debugCouponsText", "Coupons Text");
        });

        serializedObject.ApplyModifiedProperties();
    }

    private void Field(string name, string label, string tooltip = "")
    {
        EditorGUILayout.PropertyField(serializedObject.FindProperty(name), new GUIContent(label, tooltip), true);
    }

    private static void Section(string title, ref bool open, System.Action draw)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        open = EditorGUILayout.Foldout(open, title, true, EditorStyles.foldoutHeader);
        if (open) draw();
        EditorGUILayout.EndVertical();
        EditorGUILayout.Space(2f);
    }
}

#endif
