#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

[CustomEditor(typeof(RhythmArcadeFlow))]
public class RhythmArcadeFlowEditor : Editor
{
    private readonly HashSet<string> drawnProperties = new();
    private bool showScreenAssets;
    private bool showHighScore;
    private bool showDebugAdmin;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        drawnProperties.Clear();

        EditorGUILayout.HelpBox(
            "RhythmArcadeFlow is the top-level state machine. Detailed callouts, preview audio, QR/player presentation, and menu content belong to the focused manager components.",
            MessageType.Info);

        DrawSection("Core References",
            "gameController", "scoreSystem", "evolutionSystem",
            "characterRenderer", "characterPresentation", "chartLibrary",
            "companionServer");

        DrawSection("UI Document / Screen Assets",
            "document", "panelSettings", "sortingOrder",
            "loadScreenAssetsFromResources", "screenResourceFolder",
            "themeResourcePath");

        showScreenAssets = EditorGUILayout.Foldout(
            showScreenAssets, "Screen UXML Overrides", true);
        if (showScreenAssets)
        {
            EditorGUILayout.HelpBox(
                "Null overrides load from Resources/UI/Screens when resource loading is enabled.",
                MessageType.None);
            DrawSection(null,
                "titleScreenTree", "mainMenuScreenTree",
                "singleTrackSelectionScreenTree",
                "playlistSelectionScreenTree",
                "userTrackSelectionScreenTree",
                "playlistTrackStartingScreenTree",
                "optionsScreenTree", "aboutScreenTree",
                "howToPlayScreenTree", "pauseScreenTree",
                "clearScreenTree", "gameOverScreenTree",
                "nameEntryScreenTree", "highScoreScreenTree",
                "leaderboardScreenTree");
        }
        else
        {
            MarkDeferred(
                "titleScreenTree", "mainMenuScreenTree",
                "singleTrackSelectionScreenTree",
                "playlistSelectionScreenTree",
                "userTrackSelectionScreenTree",
                "playlistTrackStartingScreenTree",
                "optionsScreenTree", "aboutScreenTree",
                "howToPlayScreenTree", "pauseScreenTree",
                "clearScreenTree", "gameOverScreenTree",
                "nameEntryScreenTree", "highScoreScreenTree",
                "leaderboardScreenTree");
        }

        DrawSection("Startup / Input / Safety",
            "showTitleScreenOnAwake", "showSongSelectionOnAwake",
            "inputDebounceSeconds", "clearScreenSeconds",
            "activePlayerResultTimeoutSeconds",
            "nameCharacters", "nameSlotCount",
            "allowBackButtonInNameEntry");

        DrawSection("Flow Managers",
            "judgementCallouts", "songPreview",
            "qrPlayerDisplay", "menuContent");
        DrawManagerStatus();

        DrawSection("UI Services",
            "uiAnimator", "pageTransitionAnimator",
            "gameplayUiToHideWhileArcadeScreenVisible");

        DrawSection("Result Text",
            "clearDialogue", "gameOverDialogue",
            "clearPrompt", "gameOverPrompt");

        showHighScore = EditorGUILayout.Foldout(
            showHighScore, "High Score Presentation", true);
        if (showHighScore)
        {
            EditorGUILayout.HelpBox(
                "This is optional result presentation only. It does not change scoring or introduce a victory state.",
                MessageType.None);
            DrawSection(null,
                "highScoreCelebrationMode", "highScoreVideoPlayer",
                "highScoreVideo", "highScoreCelebrationDuration",
                "allowSkippingHighScoreCelebration",
                "onHighScoreCelebrationStarted",
                "onHighScoreCelebrationFinished");
        }
        else
        {
            MarkDeferred(
                "highScoreCelebrationMode", "highScoreVideoPlayer",
                "highScoreVideo", "highScoreCelebrationDuration",
                "allowSkippingHighScoreCelebration",
                "onHighScoreCelebrationStarted",
                "onHighScoreCelebrationFinished");
        }

        showDebugAdmin = EditorGUILayout.Foldout(
            showDebugAdmin, "Debug / Admin", true);
        if (showDebugAdmin)
        {
            EditorGUILayout.HelpBox(
                "Restore Leaderboards deletes the cabinet's global all-time score data after password confirmation. Weekly leaderboards remain companion-app only.",
                MessageType.Warning);
            DrawSection(null,
                "restoreLeaderboardPassword",
                "restoreLeaderboardPasswordCaseSensitive",
                "restoreLeaderboardPasswordTimeoutSeconds");
        }
        else
        {
            MarkDeferred(
                "restoreLeaderboardPassword",
                "restoreLeaderboardPasswordCaseSensitive",
                "restoreLeaderboardPasswordTimeoutSeconds");
        }

        DrawAnyUndrawnProperties();
        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Runtime Debug", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            RhythmArcadeFlow flow = (RhythmArcadeFlow)target;
            if (GUILayout.Button("Show Music Selection"))
                flow.DebugShowSongSelection();
            if (GUILayout.Button("Hide Arcade UI"))
                flow.DebugHideArcadeUi();
            if (GUILayout.Button("Trigger Clear Now"))
                flow.DebugEndSongNow();
            if (GUILayout.Button("Perfect Clear Remaining"))
                flow.DebugPerfectClearRemaining();
            if (GUILayout.Button("Trigger Game Over"))
                flow.DebugTriggerGameOver();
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
            DrawProperty(propertyName);
    }

    private void DrawProperty(string propertyName)
    {
        if (!drawnProperties.Add(propertyName))
            return;
        SerializedProperty property =
            serializedObject.FindProperty(propertyName);
        if (property != null)
            EditorGUILayout.PropertyField(property, includeChildren: true);
    }

    private void MarkDeferred(params string[] propertyNames)
    {
        foreach (string propertyName in propertyNames)
            drawnProperties.Add(propertyName);
    }

    private void DrawAnyUndrawnProperties()
    {
        SerializedProperty iterator = serializedObject.GetIterator();
        bool enterChildren = true;
        bool wroteHeading = false;
        while (iterator.NextVisible(enterChildren))
        {
            enterChildren = false;
            if (iterator.depth != 0 ||
                iterator.propertyPath == "m_Script" ||
                drawnProperties.Contains(iterator.propertyPath))
                continue;
            if (!wroteHeading)
            {
                EditorGUILayout.Space(5f);
                EditorGUILayout.LabelField(
                    "Additional Serialized Fields",
                    EditorStyles.boldLabel);
                wroteHeading = true;
            }
            drawnProperties.Add(iterator.propertyPath);
            EditorGUILayout.PropertyField(iterator, includeChildren: true);
        }
    }

    private void DrawManagerStatus()
    {
        string[] names =
        {
            "judgementCallouts", "songPreview",
            "qrPlayerDisplay", "menuContent"
        };
        bool anyMissing = false;
        foreach (string name in names)
        {
            SerializedProperty property = serializedObject.FindProperty(name);
            anyMissing |= property == null ||
                          property.objectReferenceValue == null;
        }
        if (anyMissing)
            EditorGUILayout.HelpBox(
                "One or more focused managers are unassigned. Add them to this object or a child, then use the Flow component's 'Find Child Managers' context menu. Missing features disable themselves without blocking phone-free gameplay.",
                MessageType.Warning);
    }

    [MenuItem("Tools/Rhythm Game/Create Arcade Flow UI")]
    private static void CreateArcadeFlowUi()
    {
        GameObject existing = GameObject.Find("Rhythm Arcade Flow");
        GameObject go =
            existing != null ? existing : new GameObject("Rhythm Arcade Flow");
        Undo.RegisterCreatedObjectUndo(go, "Create Rhythm Arcade Flow UI");

        if (go.GetComponent<PanelRenderer>() == null)
            go.AddComponent<PanelRenderer>();
        if (go.GetComponent<RhythmArcadeFlow>() == null)
            go.AddComponent<RhythmArcadeFlow>();

        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
        Debug.Log(
            "Created/selected Rhythm Arcade Flow UI. Assign independent screen assets or keep Resources loading enabled.");
    }
}
#endif
