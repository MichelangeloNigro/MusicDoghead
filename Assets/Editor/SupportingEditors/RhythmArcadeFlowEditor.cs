#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

[CustomEditor(typeof(RhythmArcadeFlow))]
public class RhythmArcadeFlowEditor : Editor
{
    private bool showScreenAssets;
    private bool showHighScore;
    private bool showAdvanced;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        EditorGUILayout.HelpBox("RhythmArcadeFlow coordinates screen navigation and gameplay results. Configure How To Play topics and About changelog entries below; edit screen layout in UXML/USS.", MessageType.Info);

        DrawSection("Required Gameplay References", "gameController", "scoreSystem", "evolutionSystem", "characterRenderer", "characterPresentation", "chartLibrary");
        DrawSection("Startup and Player Input", "showTitleScreenOnAwake", "showSongSelectionOnAwake", "clearScreenSeconds", "inputDebounceSeconds", "nameSlotCount", "allowBackButtonInNameEntry");
        DrawSection("Dog Tips", "enableDogTips", "dogTipChangeSeconds", "dogTipFadeSeconds", "dogTipRandomize", "dogTips");
        DrawSection("Menu / Attract Loop", "enableMenuIdleReturn", "menuIdleReturnSeconds", "idleReturnTarget",
            "enableAttractCycle", "attractCycleSeconds", "enableTitleGameplayBackdrop",
            "titleGameplayDurationSeconds", "titleGameplayFadeSeconds",
            "titleGameplaySpawnInterval", "titleGameplayTravelSeconds");
        DrawSection("Song Selection Preview", "enableSongPreviews", "previewStartNormalized", "previewDurationSeconds", "previewFadeSeconds", "previewVolume", "previewSelectionDelaySeconds", "previewAudioSource");
        DrawSection("How To Play Booklet", "howToPlaySections");
        DrawSection("About Changelog", "aboutChangelogEntries", "showApplicationVersionOnAbout", "informationPageScrollStep");
        DrawSection("Result Screen Text", "clearDialogue", "gameOverDialogue", "clearPrompt", "gameOverPrompt");
        DrawSection("Judgement Callouts", "enableJudgementCallouts", "judgementCalloutAnchor", "judgementCalloutLocalOffset", "judgementCalloutConeDirection", "judgementCalloutConeAngle", "judgementCalloutDistance", "judgementCalloutDebugGizmos", "judgementCalloutDuration", "judgementCalloutFontSize", "judgementCalloutScalePunch", "judgementCalloutMaxActive");
        DrawSection("UI Services", "document", "panelSettings", "uiAnimator", "pageTransitionAnimator", "gameplayUiToHideWhileArcadeScreenVisible");

        showScreenAssets = EditorGUILayout.Foldout(showScreenAssets, "Screen UXML Overrides", true);
        if (showScreenAssets)
        {
            EditorGUILayout.HelpBox("Normally leave Load From Resources enabled and edit Assets/Resources/UI/Screens. Assign fields below only to override individual screens.", MessageType.None);
            DrawSection(null, "loadScreenAssetsFromResources", "titleScreenTree", "mainMenuScreenTree", "singleTrackSelectionScreenTree", "playlistSelectionScreenTree", "playlistTrackStartingScreenTree", "optionsScreenTree", "aboutScreenTree", "howToPlayScreenTree", "pauseScreenTree", "clearScreenTree", "gameOverScreenTree", "nameEntryScreenTree", "leaderboardScreenTree");
        }

        showHighScore = EditorGUILayout.Foldout(showHighScore, "Optional #1 High-score Celebration", true);
        if (showHighScore)
            DrawSection(null, "highScoreCelebrationMode", "highScoreVideoPlayer", "highScoreVideo", "highScoreCelebrationDuration", "allowSkippingHighScoreCelebration", "onHighScoreCelebrationStarted", "onHighScoreCelebrationFinished");

        showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced Panel Loading", true);
        if (showAdvanced)
            DrawSection(null, "sortingOrder", "screenResourceFolder", "themeResourcePath", "nameCharacters", "restoreLeaderboardPassword", "restoreLeaderboardPasswordCaseSensitive", "restoreLeaderboardPasswordTimeoutSeconds");

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Runtime Debug", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            RhythmArcadeFlow flow = (RhythmArcadeFlow)target;
            if (GUILayout.Button("Show Music Selection")) flow.DebugShowSongSelection();
            if (GUILayout.Button("Hide Arcade UI")) flow.DebugHideArcadeUi();
            if (GUILayout.Button("Trigger Clear Now")) flow.DebugEndSongNow();
            if (GUILayout.Button("Perfect Clear Remaining")) flow.DebugPerfectClearRemaining();
            if (GUILayout.Button("Trigger Game Over")) flow.DebugTriggerGameOver();
        }
    }

    private void DrawSection(string heading, params string[] propertyNames)
    {
        if (!string.IsNullOrEmpty(heading))
        {
            EditorGUILayout.Space(5f);
            EditorGUILayout.LabelField(heading, EditorStyles.boldLabel);
        }

        foreach (string propertyName in propertyNames)
        {
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property != null)
                EditorGUILayout.PropertyField(property, includeChildren: true);
        }
    }

    [MenuItem("Tools/Rhythm Game/Create Arcade Flow UI")]
    private static void CreateArcadeFlowUi()
    {
        GameObject existing = GameObject.Find("Rhythm Arcade Flow");
        GameObject go = existing != null ? existing : new GameObject("Rhythm Arcade Flow");
        Undo.RegisterCreatedObjectUndo(go, "Create Rhythm Arcade Flow UI");

        if (go.GetComponent<PanelRenderer>() == null)
            go.AddComponent<PanelRenderer>();
        if (go.GetComponent<RhythmArcadeFlow>() == null)
            go.AddComponent<RhythmArcadeFlow>();

        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
        Debug.Log("Created/selected Rhythm Arcade Flow UI. Put RhythmArcadeUI.uxml/.uss in Assets/Resources/UI, then enter Play Mode.");
    }
}
#endif
