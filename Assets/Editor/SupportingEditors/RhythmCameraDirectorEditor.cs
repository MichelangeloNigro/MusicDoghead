#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RhythmCameraDirector), true)]
public sealed class RhythmCameraDirectorEditor : Editor
{
    private SerializedProperty shots;
    private int previewingIndex = -1;

    private void OnEnable()
    {
        shots = serializedObject.FindProperty("shots");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        EditorGUI.BeginChangeCheck();
        DrawPropertiesExcluding(serializedObject, "m_Script", "shots");

        EditorGUILayout.Space(6f);
        EditorGUILayout.LabelField("Persistent 3D Shot Presets", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Expand a preset to edit it. Preview works outside Play Mode and moves the scene camera immediately.",
            MessageType.Info);

        if (GUILayout.Button("PREVIEW DEFAULT POSITION", GUILayout.Height(28f)))
        {
            previewingIndex = -1;
            PreviewDefault();
        }

        if (GUILayout.Button("ADD PRESET FROM CURRENT CAMERA", GUILayout.Height(28f)))
            AddPresetFromCurrentCamera();

        int newSize = Mathf.Max(0, EditorGUILayout.IntField("Preset Count", shots.arraySize));
        if (newSize != shots.arraySize)
            shots.arraySize = newSize;

        for (int i = 0; i < shots.arraySize; i++)
            DrawPreset(i);

        bool changed = EditorGUI.EndChangeCheck();
        serializedObject.ApplyModifiedProperties();

        if (changed && previewingIndex >= 0 && previewingIndex < shots.arraySize)
            ApplyLivePreview(previewingIndex);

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

        string previewLabel = previewingIndex == index ? "STOP PREVIEW" : "PREVIEW";
        if (GUILayout.Button(previewLabel, GUILayout.Width(105f), GUILayout.Height(22f)))
            TogglePreview(index);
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
            if (GUILayout.Button("BACK TO DEFAULT FOR THIS PRESET", GUILayout.Height(24f)))
                ResetPresetToDefault(index);
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.EndVertical();
    }

    private void TogglePreview(int index)
    {
        if (previewingIndex == index)
        {
            previewingIndex = -1;
            PreviewDefault();
            return;
        }

        previewingIndex = index;
        Preview(index);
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

    private void ApplyLivePreview(int index)
    {
        RhythmCameraDirector director = (RhythmCameraDirector)target;
        director.PreviewShot(index);
        SceneView.RepaintAll();
        UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
    }

    private void AddPresetFromCurrentCamera()
    {
        serializedObject.ApplyModifiedProperties();
        RhythmCameraDirector director = (RhythmCameraDirector)target;
        Undo.RecordObject(director, "Add Rhythm Camera Preset From Current Camera");
        int index = director.AddShotFromCurrentCamera();
        if (index < 0)
        {
            Debug.LogWarning("Could not add the camera preset. Assign the Character reference first.", director);
            return;
        }

        EditorUtility.SetDirty(director);
        serializedObject.Update();
        previewingIndex = index;
        ApplyLivePreview(index);
    }

    private void ResetPresetToDefault(int index)
    {
        serializedObject.ApplyModifiedProperties();
        RhythmCameraDirector director = (RhythmCameraDirector)target;
        Undo.RecordObject(director, "Reset Rhythm Camera Preset");
        if (!director.ResetShotToDefault(index))
            return;

        EditorUtility.SetDirty(director);
        serializedObject.Update();
        previewingIndex = index;
        ApplyLivePreview(index);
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
