#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

public static class RhythmArcadeSceneSetup
{
    [MenuItem("Rhythm Arcade/Repair UI In Current Scene")]
    public static void RepairCurrentScene()
    {
        RhythmArcadeFlow flow = Object.FindObjectOfType<RhythmArcadeFlow>();
        GameObject host;
        if (flow != null)
        {
            host = flow.gameObject;
        }
        else
        {
            host = GameObject.Find("FlowManager") ?? new GameObject("FlowManager");
            flow = host.GetComponent<RhythmArcadeFlow>() ?? host.AddComponent<RhythmArcadeFlow>();
        }

        PanelRenderer document = host.GetComponent<PanelRenderer>() ?? host.AddComponent<PanelRenderer>();
        UiToolkitSpriteAnimator animator = host.GetComponent<UiToolkitSpriteAnimator>() ?? host.AddComponent<UiToolkitSpriteAnimator>();

        VisualTreeAsset tree = Resources.Load<VisualTreeAsset>("UI/RhythmArcadeUI");
        if (tree == null)
            Debug.LogError("Missing Resources/UI/RhythmArcadeUI.uxml. Import the v11 package before repairing the scene.");
        else
            document.visualTreeAsset = tree;

        PanelSettings panelSettings = document.panelSettings;
        if (panelSettings == null)
            panelSettings = CreateOrLoadPanelSettings();
        document.panelSettings = panelSettings;
        document.sortingOrder = 5000;

        SerializedObject flowObject = new SerializedObject(flow);
        SetObject(flowObject, "document", document);
        SetObject(flowObject, "panelSettings", panelSettings);
        SetObject(flowObject, "visualTree", tree);
        SetObject(flowObject, "uiAnimator", animator);
        SetBool(flowObject, "loadUiFromResources", true);
        flowObject.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject animatorObject = new SerializedObject(animator);
        SetObject(animatorObject, "document", document);
        SetObject(animatorObject, "profile", Resources.Load<ArcadeUiAnimationProfile>("UI/RhythmArcadeUiAnimationProfile"));
        SetBool(animatorObject, "autoBindDocumentRoot", true);
        animatorObject.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(host);
        EditorUtility.SetDirty(flow);
        EditorUtility.SetDirty(document);
        EditorUtility.SetDirty(animator);
        EditorSceneManager.MarkSceneDirty(host.scene);
        Debug.Log("Rhythm Arcade UI repaired: UIDocument, PanelSettings, UXML and animator references are now assigned on " + host.name + ".");
    }

    private static PanelSettings CreateOrLoadPanelSettings()
    {
        const string folder = "Assets/Resources/UI";
        const string path = folder + "/RhythmArcadePanelSettings.asset";
        PanelSettings existing = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
        if (existing != null)
            return existing;

        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.name = "RhythmArcadePanelSettings";
        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 1024);
        settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        settings.match = 0.5f;
        AssetDatabase.CreateAsset(settings, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return settings;
    }

    private static void SetObject(SerializedObject obj, string propertyName, Object value)
    {
        SerializedProperty property = obj.FindProperty(propertyName);
        if (property != null)
            property.objectReferenceValue = value;
    }

    private static void SetBool(SerializedObject obj, string propertyName, bool value)
    {
        SerializedProperty property = obj.FindProperty(propertyName);
        if (property != null)
            property.boolValue = value;
    }
}
#endif
