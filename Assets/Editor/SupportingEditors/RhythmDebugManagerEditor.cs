#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RhythmDebugManager))]
public class RhythmDebugManagerEditor : Editor
{
    private bool sceneOpen = true;
    private bool gameViewOpen = true;
    private bool scoreOpen = true;
    private bool cameraOpen = true;
    private bool automationOpen = true;
    private bool logsOpen = false;
    private bool refsOpen = false;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        RhythmDebugManager manager = (RhythmDebugManager)target;

        EditorGUILayout.HelpBox(
            "Master switch for rhythm-game debug. Use F10 in Play Mode by default, or the buttons below, to hide/show managed gizmos, obstacle labels, score debug UI, and debug console logs.",
            MessageType.Info
        );

        EditorGUILayout.PropertyField(serializedObject.FindProperty("debugEnabled"), new GUIContent("Debug Enabled"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("toggleDebugKey"), new GUIContent("Toggle Key"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("applyEveryFrame"), new GUIContent("Apply Every Frame"));

        EditorGUILayout.Space(6f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Enable All", GUILayout.Height(26f)))
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(manager, "Enable Rhythm Debug");
                manager.EnableAllDebug();
                EditorUtility.SetDirty(manager);
            }

            if (GUILayout.Button("Disable All", GUILayout.Height(26f)))
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(manager, "Disable Rhythm Debug");
                manager.DisableAllDebug();
                EditorUtility.SetDirty(manager);
            }

            if (GUILayout.Button("Apply Now", GUILayout.Height(26f)))
            {
                serializedObject.ApplyModifiedProperties();
                manager.ApplyDebugSettingsNow();
            }
        }

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Play Mode Gameplay Tests", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("These buttons use the real gameplay, scoring, evolution, and end-screen event paths.", MessageType.Info);
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("End Song Immediately", GUILayout.Height(26f))) manager.DebugEndSongNow();
            if (GUILayout.Button("Perfect-Clear All Remaining Obstacles", GUILayout.Height(26f))) manager.DebugPerfectClearRemaining();
            if (GUILayout.Button("Trigger Worm Game Over", GUILayout.Height(26f))) manager.DebugTriggerGameOver();
            if (GUILayout.Button("Cycle Character Form", GUILayout.Height(26f))) manager.DebugCycleForm();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Max Coupons")) manager.DebugMaxCoupons();
                if (GUILayout.Button("Reset Coupons")) manager.DebugResetCoupons();
            }
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Clean Gameplay"))
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(manager, "Rhythm Debug Clean Gameplay");
                manager.UseCleanGameplayPreset();
                EditorUtility.SetDirty(manager);
            }

            if (GUILayout.Button("Labels Only"))
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(manager, "Rhythm Debug Labels Only");
                manager.UseLabelsOnlyPreset();
                EditorUtility.SetDirty(manager);
            }

            if (GUILayout.Button("Full Debug"))
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(manager, "Rhythm Debug Full Debug");
                manager.UseFullDebugPreset();
                EditorUtility.SetDirty(manager);
            }
        }

        DrawSection("Gameplay Automation", ref automationOpen, () =>
        {
            Field("autoPerfectNotes", "Auto-Perfect Notes");
            EditorGUILayout.HelpBox(
                "While Debug Enabled is on, each note is resolved as Perfect at its real hit time. The song continues normally so you can watch scoring, forms, and animations progress.",
                MessageType.None
            );
        });

        DrawSection("Scene / Gizmo Debug", ref sceneOpen, () =>
        {
            Field("showSceneGizmos", "Show Scene Gizmos");
            Field("showHitWindowGizmo", "Show Hit Window Gizmo");
            Field("showSelectedObstacleLabels", "Show Selected Obstacle Labels");
        });

        DrawSection("Game View Debug", ref gameViewOpen, () =>
        {
            Field("showObstacleInputLabels", "Show Obstacle Input Labels");
            Field("labelCamera", "Label Camera");
            Field("obstacleInputLabelFontSize", "Label Font Size");
            Field("obstacleInputLabelColor", "Label Color");
            Field("obstacleInputLabelOffset", "Label Screen Offset");
        });

        DrawSection("Score Debug", ref scoreOpen, () =>
        {
            Field("showScoreNumber", "Show Score Number");
            Field("showScoreDebugPanel", "Show Score Debug Panel");
            Field("recordScoreDebugEntries", "Record Score Debug Entries");
        });

        DrawSection("Camera Debug", ref cameraOpen, () =>
        {
            Field("showCameraChangeCountdown", "Show Camera Countdown");
            Field("showCameraZoomLevel", "Show Relative Zoom Level");
            Field("cameraCountdownPosition", "Screen Position");
            Field("cameraCountdownFontSize", "Font Size");
            Field("cameraCountdownColor", "Text Color");
        });

        DrawSection("Console Logs", ref logsOpen, () =>
        {
            Field("consoleLogs", "Console Logs Master");
            Field("logGameplayEvents", "Log Gameplay Events");
            Field("logScoreDebug", "Log Score Debug");
            Field("logFreestyle", "Log Freestyle");
            Field("logInputLock", "Log Input Lock");
        });

        DrawSection("Optional Direct References", ref refsOpen, () =>
        {
            Field("gameController", "Game Controller");
            Field("scoreSystem", "Score System");
            Field("scoreDisplay", "Score Display");
            Field("cameraDirector", "Camera Director");
            Field("evolutionSystem", "Evolution System");
            Field("arcadeFlow", "Arcade Flow");
        });

        serializedObject.ApplyModifiedProperties();
    }

    private void Field(string propertyName, string label)
    {
        EditorGUILayout.PropertyField(serializedObject.FindProperty(propertyName), new GUIContent(label), true);
    }

    private static void DrawSection(string title, ref bool open, System.Action draw)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        open = EditorGUILayout.Foldout(open, title, true, EditorStyles.foldoutHeader);
        if (open)
        {
            EditorGUI.indentLevel++;
            draw();
            EditorGUI.indentLevel--;
        }
        EditorGUILayout.EndVertical();
        EditorGUILayout.Space(2f);
    }
}
#endif
