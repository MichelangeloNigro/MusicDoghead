#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

public static class RhythmArcadeSceneSetup
{
    [MenuItem("Rhythm Arcade/Repair UI In Current Scene")]
    public static void RepairCurrentScene()
    {
        RhythmArcadeFlow flow = Object.FindObjectOfType<RhythmArcadeFlow>();
        GameObject host = flow != null ? flow.gameObject : (GameObject.Find("FlowManager") ?? new GameObject("FlowManager"));
        if (flow == null)
            flow = host.GetComponent<RhythmArcadeFlow>() ?? host.AddComponent<RhythmArcadeFlow>();

        PanelRenderer panelRenderer = host.GetComponent<PanelRenderer>() ?? host.AddComponent<PanelRenderer>();
        UiToolkitSpriteAnimator animator = host.GetComponent<UiToolkitSpriteAnimator>() ?? host.AddComponent<UiToolkitSpriteAnimator>();
        UiToolkitPageTransitionAnimator pageAnimator = host.GetComponent<UiToolkitPageTransitionAnimator>() ?? host.AddComponent<UiToolkitPageTransitionAnimator>();
        CompanionServerManager companionServer = host.GetComponent<CompanionServerManager>() ?? host.AddComponent<CompanionServerManager>();

        UIDocument oldDocument = host.GetComponent<UIDocument>();
        if (oldDocument != null)
            oldDocument.enabled = false;

        PanelSettings settings = panelRenderer.panelSettings != null ? panelRenderer.panelSettings : CreateOrLoadPanelSettings();
        ConfigurePanelSettingsForScreenOverlay(settings);
        panelRenderer.panelSettings = settings;
        panelRenderer.sortingOrder = 5000;
        panelRenderer.visualTreeAsset = LoadScreen("TitleScreen");
        panelRenderer.enabled = true;

        SerializedObject flowObject = new SerializedObject(flow);
        SetObject(flowObject, "document", panelRenderer);
        SetObject(flowObject, "panelSettings", settings);
        SetObject(flowObject, "uiAnimator", animator);
        SetObject(flowObject, "pageTransitionAnimator", pageAnimator);
        SetObject(flowObject, "companionServer", companionServer);
        SetBool(flowObject, "loadScreenAssetsFromResources", true);
        SetString(flowObject, "screenResourceFolder", "UI/Screens");
        SetObject(flowObject, "titleScreenTree", LoadScreen("TitleScreen"));
        SetObject(flowObject, "mainMenuScreenTree", LoadScreen("MainMenuScreen"));
        SetObject(flowObject, "singleTrackSelectionScreenTree", LoadScreen("SingleTrackSelectionScreen"));
        SetObject(flowObject, "playlistSelectionScreenTree", LoadScreen("PlaylistSelectionScreen"));
        SetObject(flowObject, "userTrackSelectionScreenTree", LoadScreen("UserTrackSelectionScreen"));
        SetObject(flowObject, "playlistTrackStartingScreenTree", LoadScreen("PlaylistTrackStartingScreen"));
        SetObject(flowObject, "optionsScreenTree", LoadScreen("OptionsScreen"));
        SetObject(flowObject, "aboutScreenTree", LoadScreen("AboutScreen"));
        SetObject(flowObject, "howToPlayScreenTree", LoadScreen("HowToPlayScreen"));
        SetObject(flowObject, "pauseScreenTree", LoadScreen("PauseScreen"));
        SetObject(flowObject, "clearScreenTree", LoadScreen("ClearScreen"));
        SetObject(flowObject, "gameOverScreenTree", LoadScreen("GameOverScreen"));
        SetObject(flowObject, "nameEntryScreenTree", LoadScreen("NameEntryScreen"));
        SetObject(flowObject, "highScoreScreenTree", LoadScreen("HighScoreScreen"));
        SetObject(flowObject, "leaderboardScreenTree", LoadScreen("LeaderboardScreen"));
        flowObject.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject animatorObject = new SerializedObject(animator);
        SetObject(animatorObject, "document", panelRenderer);
        SetObject(animatorObject, "profile", Resources.Load<ArcadeUiAnimationProfile>("UI/RhythmArcadeUiAnimationProfile"));
        SetBool(animatorObject, "autoBindDocumentRoot", true);
        SetBool(animatorObject, "triggerSharedCharacterOnPageTransitions", false);
        animatorObject.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject pageAnimatorObject = new SerializedObject(pageAnimator);
        SetObject(pageAnimatorObject, "document", panelRenderer);
        SetObject(pageAnimatorObject, "profile", Resources.Load<ArcadeUiPageTransitionProfile>("UI/RhythmArcadePageTransitionProfile"));
        SetBool(pageAnimatorObject, "autoBindDocumentRoot", true);
        pageAnimatorObject.ApplyModifiedPropertiesWithoutUndo();
        EnsureAuxiliaryPanelRenderers(pageAnimator, panelRenderer);

        EditorUtility.SetDirty(host);
        EditorUtility.SetDirty(flow);
        EditorUtility.SetDirty(panelRenderer);
        EditorUtility.SetDirty(animator);
        EditorUtility.SetDirty(pageAnimator);
        EditorUtility.SetDirty(companionServer);
        EditorSceneManager.MarkSceneDirty(host.scene);
        Debug.Log("Rhythm Arcade UI repaired: independent screen UXML assets are assigned to a PanelRenderer. UI Designer handles element/per-page character animation; Page Transitions handles screen and route-specific character transitions. UIDocument is disabled if it exists.");
    }

    public static void EnsureAuxiliaryPanelRenderers(UiToolkitPageTransitionAnimator pageAnimator = null, PanelRenderer mainRenderer = null)
    {
        pageAnimator ??= Object.FindAnyObjectByType<UiToolkitPageTransitionAnimator>();
        if (pageAnimator == null)
            return;
        mainRenderer ??= pageAnimator.GetComponent<PanelRenderer>();
        if (mainRenderer == null || mainRenderer.panelSettings == null)
            return;

        Transform parent = pageAnimator.transform.parent;
        PanelRenderer background = GetOrCreateAuxiliaryRenderer(parent, pageAnimator.gameObject.name + " Page Transition Background", mainRenderer.panelSettings, LoadScreen("PageTransitionBackgroundScreen"), mainRenderer.sortingOrder - 1);
        PanelRenderer character = GetOrCreateAuxiliaryRenderer(parent, pageAnimator.gameObject.name + " Persistent Character", mainRenderer.panelSettings, LoadScreen("PersistentCharacterScreen"), mainRenderer.sortingOrder + 1);

        SerializedObject pageAnimatorObject = new SerializedObject(pageAnimator);
        SetObject(pageAnimatorObject, "transitionBackgroundRenderer", background);
        SetObject(pageAnimatorObject, "transitionBackgroundTree", LoadScreen("PageTransitionBackgroundScreen"));
        SetObject(pageAnimatorObject, "persistentCharacterRenderer", character);
        SetObject(pageAnimatorObject, "persistentCharacterTree", LoadScreen("PersistentCharacterScreen"));
        SetString(pageAnimatorObject, "persistentCharacterTreeResourcePath", "UI/Screens/PersistentCharacterScreen");
        pageAnimatorObject.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(pageAnimator);
        EditorUtility.SetDirty(background);
        EditorUtility.SetDirty(character);
        if (pageAnimator.gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(pageAnimator.gameObject.scene);
    }

    private static PanelRenderer GetOrCreateAuxiliaryRenderer(Transform parent, string objectName, PanelSettings settings, VisualTreeAsset tree, int sortingOrder)
    {
        Transform existing = parent != null ? parent.Find(objectName) : null;
        GameObject host = existing != null ? existing.gameObject : GameObject.Find(objectName);
        if (host == null)
        {
            host = new GameObject(objectName);
            Undo.RegisterCreatedObjectUndo(host, "Create " + objectName);
        }
        host.transform.SetParent(parent, false);
        PanelRenderer renderer = host.GetComponent<PanelRenderer>();
        if (renderer == null)
            renderer = Undo.AddComponent<PanelRenderer>(host);
        renderer.panelSettings = settings;
        renderer.visualTreeAsset = tree;
        renderer.sortingOrder = sortingOrder;
        renderer.enabled = true;
        return renderer;
    }

    private static VisualTreeAsset LoadScreen(string name)
    {
        VisualTreeAsset asset = Resources.Load<VisualTreeAsset>("UI/Screens/" + name);
        if (asset == null)
            Debug.LogWarning("Missing Resources/UI/Screens/" + name + ".uxml");
        return asset;
    }

    private static PanelSettings CreateOrLoadPanelSettings()
    {
        const string folder = "Assets/Resources/UI";
        const string path = folder + "/RhythmArcadePanelSettings.asset";
        PanelSettings existing = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
        if (existing != null)
        {
            ConfigurePanelSettingsForScreenOverlay(existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.name = "RhythmArcadePanelSettings";
        ConfigurePanelSettingsForScreenOverlay(settings);
        AssetDatabase.CreateAsset(settings, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return settings;
    }

    private static void ConfigurePanelSettingsForScreenOverlay(PanelSettings settings)
    {
        if (settings == null)
            return;

        PropertyInfo renderModeProperty = typeof(PanelSettings).GetProperty("renderMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (renderModeProperty != null && renderModeProperty.CanWrite && renderModeProperty.PropertyType.IsEnum)
        {
            try
            {
                object overlay = Enum.Parse(renderModeProperty.PropertyType, "ScreenSpaceOverlay");
                renderModeProperty.SetValue(settings, overlay);
            }
            catch (Exception) { }
        }

        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 1024);
        settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        settings.match = 0.5f;
    }

    private static void SetObject(SerializedObject obj, string propertyName, UnityEngine.Object value)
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

    private static void SetString(SerializedObject obj, string propertyName, string value)
    {
        SerializedProperty property = obj.FindProperty(propertyName);
        if (property != null)
            property.stringValue = value;
    }
}
#endif
