#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RhythmCameraDirector), true)]
public sealed class RhythmCameraDirectorEditor : Editor
{
    private SerializedProperty shots;

    private void OnEnable()
    {
        shots = serializedObject.FindProperty("shots");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script", "shots");

        EditorGUILayout.Space(6f);
        EditorGUILayout.LabelField("Persistent 3D Shot Presets", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Expand a preset to edit it. Preview works outside Play Mode and moves the scene camera immediately.",
            MessageType.Info);

        if (GUILayout.Button("PREVIEW DEFAULT POSITION", GUILayout.Height(28f)))
            PreviewDefault();

        int newSize = Mathf.Max(0, EditorGUILayout.IntField("Preset Count", shots.arraySize));
        if (newSize != shots.arraySize)
            shots.arraySize = newSize;

        for (int i = 0; i < shots.arraySize; i++)
            DrawPreset(i);

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(6f);
        EditorGUILayout.LabelField("Play Mode Debug", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            RhythmCameraDirector director = (RhythmCameraDirector)target;
            if (GUILayout.Button("Test 3D Pause Orbit"))
                director.DebugPlayPauseOrbit();
            if (GUILayout.Button("Test Random Persistent Shot"))
                director.DebugChangeShot();
        }
    }

    private void DrawPreset(int index)
    {
        SerializedProperty preset = shots.GetArrayElementAtIndex(index);
        string presetName = GetPresetName(preset, index);

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        preset.isExpanded = EditorGUILayout.Foldout(
            preset.isExpanded,
            $"{index + 1}. {presetName}",
            true,
            EditorStyles.foldoutHeader);

        if (GUILayout.Button("PREVIEW", GUILayout.Width(90f), GUILayout.Height(22f)))
            Preview(index);
        EditorGUILayout.EndHorizontal();

        if (preset.isExpanded)
        {
            EditorGUI.indentLevel++;
            DrawChild(preset, "name", "Name");
            DrawChild(preset, "yaw", "Yaw");
            DrawChild(preset, "pitch", "Pitch");
            DrawChild(preset, "roll", "Roll");
            DrawChild(preset, "distance", "Distance");
            DrawChild(preset, "zoom", "Zoom");
            DrawChild(preset, "framingOffset", "Framing Offset");
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.EndVertical();
    }

    private void Preview(int index)
    {
        serializedObject.ApplyModifiedProperties();
        RhythmCameraDirector director = (RhythmCameraDirector)target;
        Camera camera = director.GetComponent<Camera>();

        Undo.RecordObject(director.transform, "Preview Rhythm Camera Shot");
        Undo.RecordObject(camera, "Preview Rhythm Camera Shot");
        director.PreviewShot(index);
        EditorUtility.SetDirty(director.transform);
        EditorUtility.SetDirty(camera);
        SceneView.RepaintAll();
    }

    private void PreviewDefault()
    {
        serializedObject.ApplyModifiedProperties();
        RhythmCameraDirector director = (RhythmCameraDirector)target;
        Camera camera = director.GetComponent<Camera>();

        Undo.RecordObject(director.transform, "Preview Default Rhythm Camera Position");
        Undo.RecordObject(camera, "Preview Default Rhythm Camera Position");
        director.PreviewDefaultShot();
        EditorUtility.SetDirty(director.transform);
        EditorUtility.SetDirty(camera);
        SceneView.RepaintAll();
    }

    private static void DrawChild(SerializedProperty parent, string propertyName, string label)
    {
        EditorGUILayout.PropertyField(parent.FindPropertyRelative(propertyName), new GUIContent(label));
    }

    private static string GetPresetName(SerializedProperty preset, int index)
    {
        string value = preset.FindPropertyRelative("name").stringValue;
        return string.IsNullOrWhiteSpace(value) ? $"Shot {index + 1}" : value;
    }
}
#endif
