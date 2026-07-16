#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

[CustomEditor(typeof(RhythmArcadeFlow))]
public class RhythmArcadeFlowEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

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
