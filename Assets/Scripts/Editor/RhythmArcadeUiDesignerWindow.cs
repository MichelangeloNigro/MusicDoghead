#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

public class RhythmArcadeUiDesignerWindow : EditorWindow
{
    private VisualTreeAsset uxmlAsset;
    private ArcadeUiAnimationProfile profile;
    private readonly List<string> elementNames = new List<string>();
    private int selectedElementIndex;
    private Sprite stillSprite;
    private bool hideSketchFallback = true;
    private bool hideText;
    private Vector2 scroll;
    private int selectedScreenIndex;
    private bool showEventAnimations;
    private bool showPageAnimations;
    private bool showAdvancedAnimationSettings;

    private readonly string[] screenResourceNames =
    {
        "TitleScreen", "MainMenuScreen", "SingleTrackSelectionScreen", "PlaylistSelectionScreen", "OptionsScreen", "AboutScreen", "HowToPlayScreen", "PauseScreen", "ClearScreen", "GameOverScreen", "NameEntryScreen", "LeaderboardScreen"
    };

    [MenuItem("Rhythm Arcade/UI Designer")]
    public static void Open()
    {
        GetWindow<RhythmArcadeUiDesignerWindow>("Arcade UI Designer");
    }

    private void OnEnable()
    {
        if (profile == null)
            profile = Resources.Load<ArcadeUiAnimationProfile>("UI/RhythmArcadeUiAnimationProfile");
        if (uxmlAsset == null)
            uxmlAsset = Selection.activeObject as VisualTreeAsset ?? Resources.Load<VisualTreeAsset>("UI/Screens/TitleScreen");
        SyncScreenIndexFromAsset();
        RefreshElementList();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("This tool animates ordinary named UXML elements such as buttons, labels, panels, and icons. Input, Page Start, and Page End frames are broadcast to every configured element on the active page. The persistent character is configured only in Rhythm Arcade > Page Transitions.", MessageType.Info);

        EditorGUILayout.BeginHorizontal();
        selectedScreenIndex = Mathf.Clamp(selectedScreenIndex, 0, screenResourceNames.Length - 1);
        selectedScreenIndex = EditorGUILayout.Popup("Screen", selectedScreenIndex, screenResourceNames);
        if (GUILayout.Button("Load Screen", GUILayout.Width(100)))
        {
            uxmlAsset = Resources.Load<VisualTreeAsset>("UI/Screens/" + screenResourceNames[selectedScreenIndex]);
            RefreshElementList();
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Use Selected UXML") && Selection.activeObject is VisualTreeAsset selectedTree)
        {
            uxmlAsset = selectedTree;
            SyncScreenIndexFromAsset();
            RefreshElementList();
        }
        if (GUILayout.Button("Open In UI Builder") && uxmlAsset != null)
            AssetDatabase.OpenAsset(uxmlAsset);
        EditorGUILayout.EndHorizontal();

        EditorGUI.BeginChangeCheck();
        uxmlAsset = (VisualTreeAsset)EditorGUILayout.ObjectField("UXML", uxmlAsset, typeof(VisualTreeAsset), false);
        if (EditorGUI.EndChangeCheck())
        {
            SyncScreenIndexFromAsset();
            RefreshElementList();
        }

        EditorGUILayout.BeginHorizontal();
        profile = (ArcadeUiAnimationProfile)EditorGUILayout.ObjectField("Animation Profile", profile, typeof(ArcadeUiAnimationProfile), false);
        if (GUILayout.Button("Create/Find", GUILayout.Width(100)))
            profile = CreateOrFindProfile();
        EditorGUILayout.EndHorizontal();

        if (elementNames.Count == 0)
        {
            EditorGUILayout.HelpBox("No named elements found in this UXML. Give elements a Name in UI Builder first.", MessageType.Warning);
            if (GUILayout.Button("Refresh Elements")) RefreshElementList();
            return;
        }

        selectedElementIndex = Mathf.Clamp(selectedElementIndex, 0, elementNames.Count - 1);
        selectedElementIndex = EditorGUILayout.Popup("Element", selectedElementIndex, elementNames.ToArray());
        string elementName = elementNames[selectedElementIndex];

        using (new EditorGUILayout.VerticalScope("box"))
        {
            EditorGUILayout.LabelField("PNG / Frame Profile", EditorStyles.boldLabel);
            stillSprite = (Sprite)EditorGUILayout.ObjectField("Still Sprite", stillSprite, typeof(Sprite), false);
            hideSketchFallback = EditorGUILayout.Toggle("Hide Sketch Fallback", hideSketchFallback);
            hideText = EditorGUILayout.Toggle("Hide Text", hideText);

            if (GUILayout.Button("Create/Update Profile Entry"))
                CreateOrUpdateProfileEntry(elementName);

            EditorGUILayout.HelpBox("For Unity sprite AnimationClips, assign clips inside the selected profile entry below, then click Extract Sprite Frames From Assigned Clips. Runtime uses the extracted Sprite[] arrays, which is safer for UI Toolkit/PanelRenderer.", MessageType.None);
        }

        if (profile != null)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Selected Profile Entry", EditorStyles.boldLabel);
            ArcadeUiAnimationProfile.ElementAnimation entry = profile.elements.Find(x => x != null && x.elementName == elementName);
            if (entry == null)
            {
                EditorGUILayout.HelpBox("No profile entry exists yet for this element.", MessageType.None);
            }
            else
            {
                DrawProfileEntry(profile, entry);
                if (GUILayout.Button("Extract Sprite Frames From Assigned AnimationClips"))
                    ExtractClipFrames(profile, entry);
            }
        }

        EditorGUILayout.Space(8);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Refresh Elements")) RefreshElementList();
            if (GUILayout.Button("Select UXML Asset") && uxmlAsset != null) Selection.activeObject = uxmlAsset;
            if (GUILayout.Button("Select Profile") && profile != null) Selection.activeObject = profile;
        }
    }

    private void DrawProfileEntry(ArcadeUiAnimationProfile profileAsset, ArcadeUiAnimationProfile.ElementAnimation entry)
    {
        SerializedObject so = new SerializedObject(profileAsset);
        SerializedProperty elementsProperty = so.FindProperty("elements");
        int index = profileAsset.elements.IndexOf(entry);
        if (index < 0 || index >= elementsProperty.arraySize)
            return;

        SerializedProperty item = elementsProperty.GetArrayElementAtIndex(index);
        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(560));

        EditorGUILayout.LabelField("Identity", EditorStyles.boldLabel);
        DrawChild(item, "elementName", "UXML Element Name");

        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("Idle Animation", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("These settings control what this element does while its page is waiting for input.", MessageType.None);
        DrawChild(item, "stillSprite", "Still Sprite");
        DrawChild(item, "idleFrames", "Idle Frames");
        DrawChild(item, "idleClip", "Idle AnimationClip (Import Only)");
        DrawChild(item, "framesPerSecond", "Idle Frames Per Second");
        DrawChild(item, "loopIdleFrames", "Loop Idle Frames");
        DrawChild(item, "motion", "Idle Motion");
        if (item.FindPropertyRelative("motion").enumValueIndex != 0)
        {
            DrawChild(item, "playMotion", "Enable Idle Motion");
            DrawChild(item, "amplitude", "Movement Amount");
            DrawChild(item, "scaleAmount", "Scale Amount");
            DrawChild(item, "rotationDegrees", "Rotation Amount");
            DrawChild(item, "speed", "Motion Speed");
        }

        showEventAnimations = EditorGUILayout.Foldout(showEventAnimations, "Button Event Animations", true);
        if (showEventAnimations)
        {
            EditorGUILayout.HelpBox("Optional one-shot animations played for menu input. Leave empty to keep using the idle animation.", MessageType.None);
            DrawChild(item, "cycleFrames", "Selection Changed");
            DrawChild(item, "submitFrames", "Confirm");
            DrawChild(item, "backFrames", "Back");
            DrawChild(item, "invalidFrames", "Invalid Input");
            DrawChild(item, "detailFrames", "Detail Changed");
            DrawChild(item, "eventFramesPerSecond", "Event Frames Per Second");
        }

        showPageAnimations = EditorGUILayout.Foldout(showPageAnimations, "Page Start / End Animations", true);
        if (showPageAnimations)
        {
            EditorGUILayout.HelpBox("Page Enter plays when this page appears. Page Exit plays before this page is replaced. Each screen character has its own profile entry.", MessageType.None);
            DrawChild(item, "pageEnterFrames", "Page Start Frames");
            DrawChild(item, "pageExitFrames", "Page End Frames");
            DrawChild(item, "pageEnterClip", "Page Start Clip (Import Only)");
            DrawChild(item, "pageExitClip", "Page End Clip (Import Only)");
            EditorGUILayout.HelpBox("These are local to this UXML page. Route-specific visuals belong in Rhythm Arcade > Page Transitions.", MessageType.None);
        }

        showAdvancedAnimationSettings = EditorGUILayout.Foldout(showAdvancedAnimationSettings, "Advanced / Compatibility", true);
        if (showAdvancedAnimationSettings)
        {
            DrawChild(item, "scaleMode", "Sprite Scale Mode");
            DrawChild(item, "hideSketchFallbackWhenSpriteAssigned", "Hide UXML Placeholder With Sprite");
            DrawChild(item, "hideTextWhenSpriteAssigned", "Hide Child Text With Sprite");
            DrawChild(item, "sharedTransitionFrames", "Legacy Shared Transition Frames");
            DrawChild(item, "pageFrames", "Legacy Page Frames");
            DrawChild(item, "cycleClip", "Selection Clip (Import Only)");
            DrawChild(item, "submitClip", "Confirm Clip (Import Only)");
            DrawChild(item, "backClip", "Back Clip (Import Only)");
            DrawChild(item, "invalidClip", "Invalid Clip (Import Only)");
            DrawChild(item, "detailClip", "Detail Clip (Import Only)");
            DrawChild(item, "sharedTransitionClip", "Legacy Transition Clip");
        }
        EditorGUILayout.EndScrollView();
        so.ApplyModifiedProperties();
    }

    private static void DrawChild(SerializedProperty parent, string propertyName, string label)
    {
        SerializedProperty property = parent.FindPropertyRelative(propertyName);
        if (property != null)
            EditorGUILayout.PropertyField(property, new GUIContent(label), includeChildren: true);
    }

    private ArcadeUiAnimationProfile CreateOrFindProfile()
    {
        ArcadeUiAnimationProfile existing = Resources.Load<ArcadeUiAnimationProfile>("UI/RhythmArcadeUiAnimationProfile");
        if (existing != null)
            return existing;

        const string folder = "Assets/Resources/UI";
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        ArcadeUiAnimationProfile created = CreateInstance<ArcadeUiAnimationProfile>();
        AssetDatabase.CreateAsset(created, folder + "/RhythmArcadeUiAnimationProfile.asset");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return created;
    }

    private void CreateOrUpdateProfileEntry(string elementName)
    {
        if (profile == null)
            profile = CreateOrFindProfile();
        if (profile == null)
            return;

        Undo.RecordObject(profile, "Update arcade UI animation profile");
        ArcadeUiAnimationProfile.ElementAnimation entry = profile.GetOrCreate(elementName);
        entry.stillSprite = stillSprite;
        entry.hideSketchFallbackWhenSpriteAssigned = hideSketchFallback;
        entry.hideTextWhenSpriteAssigned = hideText;
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
    }

    private void ExtractClipFrames(ArcadeUiAnimationProfile profileAsset, ArcadeUiAnimationProfile.ElementAnimation entry)
    {
        if (profileAsset == null || entry == null)
            return;

        Undo.RecordObject(profileAsset, "Extract arcade UI sprite frames");
        entry.idleFrames = ExtractOrKeep(entry.idleClip, entry.idleFrames);
        entry.cycleFrames = ExtractOrKeep(entry.cycleClip, entry.cycleFrames);
        entry.submitFrames = ExtractOrKeep(entry.submitClip, entry.submitFrames);
        entry.backFrames = ExtractOrKeep(entry.backClip, entry.backFrames);
        entry.invalidFrames = ExtractOrKeep(entry.invalidClip, entry.invalidFrames);
        entry.detailFrames = ExtractOrKeep(entry.detailClip, entry.detailFrames);
        entry.pageEnterFrames = ExtractOrKeep(entry.pageEnterClip, entry.pageEnterFrames);
        entry.pageExitFrames = ExtractOrKeep(entry.pageExitClip, entry.pageExitFrames);
        entry.sharedTransitionFrames = ExtractOrKeep(entry.sharedTransitionClip, entry.sharedTransitionFrames);
        if (entry.pageRoutes != null)
        {
            foreach (ArcadeUiAnimationProfile.PageRouteAnimation route in entry.pageRoutes)
            {
                if (route == null)
                    continue;
                route.pageExitFrames = ExtractOrKeep(route.pageExitClip, route.pageExitFrames);
                route.transitionFrames = ExtractOrKeep(route.transitionClip, route.transitionFrames);
                route.pageEnterFrames = ExtractOrKeep(route.pageEnterClip, route.pageEnterFrames);
            }
        }
        EditorUtility.SetDirty(profileAsset);
        AssetDatabase.SaveAssets();
    }

    private static Sprite[] ExtractOrKeep(AnimationClip clip, Sprite[] existing)
    {
        Sprite[] extracted = UiToolkitSpriteAnimator.ExtractSpritesFromClip(clip);
        return extracted != null && extracted.Length > 0 ? extracted : existing;
    }

    private void RefreshElementList()
    {
        elementNames.Clear();
        if (uxmlAsset == null)
            return;

        string path = AssetDatabase.GetAssetPath(uxmlAsset);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;

        try
        {
            XDocument doc = XDocument.Load(path);
            foreach (XElement element in doc.Descendants())
            {
                XAttribute name = element.Attribute("name");
                if (name == null || string.IsNullOrWhiteSpace(name.Value))
                    continue;
                if (IsEmbeddedCharacterElementName(name.Value))
                    continue;
                if (!elementNames.Contains(name.Value))
                    elementNames.Add(name.Value);
            }
            elementNames.Sort(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Debug.LogError("Could not read UXML: " + ex.Message);
        }
    }

    private static bool IsEmbeddedCharacterElementName(string elementName)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return false;
        return elementName.IndexOf("menu-character", StringComparison.OrdinalIgnoreCase) >= 0 ||
               string.Equals(elementName, "clear-character-sprite", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(elementName, "gameover-character-sprite", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(elementName, "result-character", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(elementName, "leaderboard-character-sprite", StringComparison.OrdinalIgnoreCase);
    }

    private void SelectElementByName(string elementName)
    {
        if (string.IsNullOrWhiteSpace(elementName))
        {
            EditorUtility.DisplayDialog("No character element", "This screen does not have a default page character element.", "OK");
            return;
        }

        int index = elementNames.IndexOf(elementName);
        if (index >= 0)
        {
            selectedElementIndex = index;
            return;
        }

        EditorUtility.DisplayDialog("Element not found", "The active UXML does not contain an element named " + elementName + ".", "OK");
    }


    private void MigrateSharedCharacterEntry()
    {
        if (profile == null)
            return;

        ArcadeUiAnimationProfile.ElementAnimation source = profile.elements.Find(x => x != null && x.elementName == "shared-menu-character-sprite");
        if (source == null)
        {
            EditorUtility.DisplayDialog("No legacy entry", "No profile entry named shared-menu-character-sprite was found.", "OK");
            return;
        }

        string[] targets =
        {
            "title-animation",
            "main-menu-character-sprite",
            "single-menu-character-sprite",
            "playlist-menu-character-sprite",
            "options-menu-character-sprite",
            "about-menu-character-sprite",
            "howto-menu-character-sprite",
            "clear-character-sprite",
            "gameover-character-sprite"
        };

        Undo.RecordObject(profile, "Migrate shared character profile entry");
        foreach (string targetName in targets)
        {
            ArcadeUiAnimationProfile.ElementAnimation target = profile.GetOrCreate(targetName);
            CopyEntryValues(source, target);
            target.elementName = targetName;
        }
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("Migration complete", "Copied the old shared-menu-character-sprite profile entry to the page-specific character entries.", "OK");
    }

    private static void CopyEntryValues(ArcadeUiAnimationProfile.ElementAnimation source, ArcadeUiAnimationProfile.ElementAnimation target)
    {
        target.motion = source.motion;
        target.amplitude = source.amplitude;
        target.scaleAmount = source.scaleAmount;
        target.rotationDegrees = source.rotationDegrees;
        target.speed = source.speed;
        target.playMotion = source.playMotion;
        target.stillSprite = source.stillSprite;
        target.idleFrames = source.idleFrames;
        target.cycleFrames = source.cycleFrames;
        target.submitFrames = source.submitFrames;
        target.backFrames = source.backFrames;
        target.invalidFrames = source.invalidFrames;
        target.detailFrames = source.detailFrames;
        target.pageEnterFrames = source.pageEnterFrames;
        target.pageExitFrames = source.pageExitFrames;
        target.sharedTransitionFrames = source.sharedTransitionFrames;
        target.pageFrames = source.pageFrames;
        target.framesPerSecond = source.framesPerSecond;
        target.eventFramesPerSecond = source.eventFramesPerSecond;
        target.loopIdleFrames = source.loopIdleFrames;
        target.scaleMode = source.scaleMode;
        target.idleClip = source.idleClip;
        target.cycleClip = source.cycleClip;
        target.submitClip = source.submitClip;
        target.backClip = source.backClip;
        target.invalidClip = source.invalidClip;
        target.detailClip = source.detailClip;
        target.pageEnterClip = source.pageEnterClip;
        target.pageExitClip = source.pageExitClip;
        target.sharedTransitionClip = source.sharedTransitionClip;
        target.hideSketchFallbackWhenSpriteAssigned = source.hideSketchFallbackWhenSpriteAssigned;
        target.hideTextWhenSpriteAssigned = source.hideTextWhenSpriteAssigned;
    }

    private string GetDefaultCharacterNameForSelectedScreen()
    {
        string screenName = screenResourceNames[Mathf.Clamp(selectedScreenIndex, 0, screenResourceNames.Length - 1)];
        switch (screenName)
        {
            case "TitleScreen": return "title-animation";
            case "MainMenuScreen": return "main-menu-character-sprite";
            case "SingleTrackSelectionScreen": return "single-menu-character-sprite";
            case "PlaylistSelectionScreen": return "playlist-menu-character-sprite";
            case "OptionsScreen": return "options-menu-character-sprite";
            case "AboutScreen": return "about-menu-character-sprite";
            case "HowToPlayScreen": return "howto-menu-character-sprite";
            case "LeaderboardScreen": return "leaderboard-character-sprite";
            case "ClearScreen": return "clear-character-sprite";
            case "GameOverScreen": return "gameover-character-sprite";
            default: return string.Empty;
        }
    }

    private void SyncScreenIndexFromAsset()
    {
        if (uxmlAsset == null)
            return;
        string name = uxmlAsset.name;
        for (int i = 0; i < screenResourceNames.Length; i++)
        {
            if (screenResourceNames[i] == name)
            {
                selectedScreenIndex = i;
                return;
            }
        }
    }
}
#endif
