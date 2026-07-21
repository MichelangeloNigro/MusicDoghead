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
    private static readonly string[] EntryTabs =
    {
        "Quick",
        "Idle",
        "Input Events",
        "Page Events",
        "Advanced"
    };

    private readonly string[] screenResourceNames =
    {
        "TitleScreen",
        "MainMenuScreen",
        "SingleTrackSelectionScreen",
        "PlaylistSelectionScreen",
        "UserTrackSelectionScreen",
        "OptionsScreen",
        "AboutScreen",
        "HowToPlayScreen",
        "PauseScreen",
        "ClearScreen",
        "GameOverScreen",
        "NameEntryScreen",
        "HighScoreScreen",
        "LeaderboardScreen"
    };

    private VisualTreeAsset uxmlAsset;
    private ArcadeUiAnimationProfile profile;
    private readonly List<string> elementNames = new List<string>();
    private readonly HashSet<string> drawnFields = new HashSet<string>();
    private string selectedElementName;
    private string searchText = string.Empty;
    private Sprite newEntryStillSprite;
    private bool newEntryHideSketchFallback = true;
    private bool newEntryHideText;
    private Vector2 elementListScroll;
    private Vector2 detailScroll;
    private int selectedScreenIndex;
    private int selectedTab;
    private bool showTopHelp = true;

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
        DrawHeader();

        using (new EditorGUILayout.HorizontalScope())
        {
            DrawElementSidebar(GUILayout.Width(285));
            DrawSelectedElementDetails();
        }
    }

    private void DrawHeader()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Arcade UI Designer", EditorStyles.boldLabel);
                showTopHelp = EditorGUILayout.ToggleLeft("Help", showTopHelp, GUILayout.Width(60));
            }

            if (showTopHelp)
            {
                EditorGUILayout.HelpBox(
                    "Animate ordinary named UXML elements such as buttons, panels, labels, and icons. Persistent page characters are configured in Rhythm Arcade > Persistent Character.",
                    MessageType.Info);
            }
        }
    }

    private void DrawElementSidebar(params GUILayoutOption[] options)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, options))
        {
            EditorGUILayout.LabelField("Screen", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                selectedScreenIndex = Mathf.Clamp(selectedScreenIndex, 0, screenResourceNames.Length - 1);
                selectedScreenIndex = EditorGUILayout.Popup(selectedScreenIndex, screenResourceNames);
                if (GUILayout.Button("Load", GUILayout.Width(62)))
                    LoadSelectedScreen();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Use Selected UXML") && Selection.activeObject is VisualTreeAsset selectedTree)
                {
                    uxmlAsset = selectedTree;
                    SyncScreenIndexFromAsset();
                    RefreshElementList();
                }

                using (new EditorGUI.DisabledScope(uxmlAsset == null))
                {
                    if (GUILayout.Button("UI Builder"))
                        AssetDatabase.OpenAsset(uxmlAsset);
                }
            }

            EditorGUI.BeginChangeCheck();
            uxmlAsset = (VisualTreeAsset)EditorGUILayout.ObjectField("UXML", uxmlAsset, typeof(VisualTreeAsset), false);
            if (EditorGUI.EndChangeCheck())
            {
                SyncScreenIndexFromAsset();
                RefreshElementList();
            }

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Animation Profile", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                profile = (ArcadeUiAnimationProfile)EditorGUILayout.ObjectField(profile, typeof(ArcadeUiAnimationProfile), false);
                if (GUILayout.Button("Create/Find", GUILayout.Width(95)))
                    profile = CreateOrFindProfile();
            }

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Elements", EditorStyles.boldLabel);
            searchText = EditorGUILayout.TextField("Search", searchText ?? string.Empty);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Refresh"))
                    RefreshElementList();
                using (new EditorGUI.DisabledScope(uxmlAsset == null))
                {
                    if (GUILayout.Button("Select UXML"))
                        Selection.activeObject = uxmlAsset;
                }
            }

            DrawElementList();
        }
    }

    private void DrawElementList()
    {
        List<string> visibleElements = GetFilteredElements();
        if (visibleElements.Count == 0)
        {
            EditorGUILayout.HelpBox(elementNames.Count == 0
                ? "No named elements found. Give elements a Name in UI Builder first."
                : "No elements match the current search.", MessageType.Warning);
            return;
        }

        elementListScroll = EditorGUILayout.BeginScrollView(elementListScroll);
        for (int i = 0; i < visibleElements.Count; i++)
        {
            string elementName = visibleElements[i];
            bool selected = string.Equals(selectedElementName, elementName, StringComparison.Ordinal);
            bool configured = HasProfileEntry(elementName);
            string title = (configured ? "● " : "○ ") + elementName;

            GUIStyle style = selected ? new GUIStyle(EditorStyles.helpBox) : new GUIStyle(EditorStyles.miniButton);
            style.alignment = TextAnchor.MiddleLeft;
            style.padding = new RectOffset(8, 8, 5, 5);

            if (GUILayout.Button(title, style, GUILayout.Height(25)))
            {
                selectedElementName = elementName;
                selectedTab = Mathf.Clamp(selectedTab, 0, EntryTabs.Length - 1);
                SyncNewEntryDefaultsFromExisting();
                GUI.FocusControl(null);
            }
        }
        EditorGUILayout.EndScrollView();
    }

    private void DrawSelectedElementDetails()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            if (string.IsNullOrWhiteSpace(selectedElementName))
            {
                EditorGUILayout.HelpBox("Choose a named UXML element on the left.", MessageType.None);
                return;
            }

            EditorGUILayout.LabelField(selectedElementName, EditorStyles.boldLabel);

            if (profile == null)
            {
                EditorGUILayout.HelpBox("Create or assign the animation profile first.", MessageType.Warning);
                if (GUILayout.Button("Create / Find Animation Profile"))
                    profile = CreateOrFindProfile();
                return;
            }

            int entryIndex = FindEntryIndex(selectedElementName);
            if (entryIndex < 0)
            {
                DrawCreateEntryPanel(selectedElementName);
                return;
            }

            SerializedObject so = new SerializedObject(profile);
            so.Update();
            SerializedProperty elementsProperty = so.FindProperty("elements");
            if (elementsProperty == null || entryIndex >= elementsProperty.arraySize)
            {
                EditorGUILayout.HelpBox("Could not find the serialized profile entry.", MessageType.Warning);
                return;
            }

            SerializedProperty entry = elementsProperty.GetArrayElementAtIndex(entryIndex);
            selectedTab = GUILayout.Toolbar(selectedTab, EntryTabs);
            EditorGUILayout.Space(6f);

            drawnFields.Clear();
            detailScroll = EditorGUILayout.BeginScrollView(detailScroll);

            switch (selectedTab)
            {
                case 0:
                    DrawQuickTab(entry);
                    break;
                case 1:
                    DrawIdleTab(entry);
                    break;
                case 2:
                    DrawInputEventsTab(entry);
                    break;
                case 3:
                    DrawPageEventsTab(entry);
                    break;
                default:
                    DrawAdvancedTab(entry);
                    break;
            }

            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Extract Frames From Clips", GUILayout.Height(26)))
                    ExtractClipFrames(profile, profile.elements[entryIndex]);

                if (GUILayout.Button("Select Profile", GUILayout.Height(26)))
                    Selection.activeObject = profile;
            }

            if (so.ApplyModifiedProperties())
                EditorUtility.SetDirty(profile);
        }
    }

    private void DrawCreateEntryPanel(string elementName)
    {
        EditorGUILayout.HelpBox("This element has no animation profile entry yet. Create one to assign a still sprite, idle animation, input frames, and page event frames.", MessageType.None);

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("New Entry Defaults", EditorStyles.boldLabel);
            newEntryStillSprite = (Sprite)EditorGUILayout.ObjectField("Still Sprite", newEntryStillSprite, typeof(Sprite), false);
            newEntryHideSketchFallback = EditorGUILayout.Toggle("Hide Placeholder With Sprite", newEntryHideSketchFallback);
            newEntryHideText = EditorGUILayout.Toggle("Hide Child Text With Sprite", newEntryHideText);

            if (GUILayout.Button("Create Profile Entry", GUILayout.Height(30)))
                CreateOrUpdateProfileEntry(elementName);
        }
    }

    private void DrawQuickTab(SerializedProperty entry)
    {
        DrawCard("Identity", "The UXML element this entry controls.", () =>
        {
            DrawRelative(entry, "elementName", "Element Name");
        });

        DrawCard("Most Used", "These are the fields you usually need first.", () =>
        {
            DrawRelative(entry, "stillSprite", "Still Sprite");
            DrawRelative(entry, "scaleMode", "Sprite Scale Mode");
            DrawRelative(entry, "hideSketchFallbackWhenSpriteAssigned", "Hide Placeholder With Sprite");
            DrawRelative(entry, "hideTextWhenSpriteAssigned", "Hide Child Text With Sprite");
        });

        DrawCard("Basic Motion", "Optional idle movement while the page is waiting for input.", () =>
        {
            DrawRelative(entry, "playMotion", "Enable Motion");
            DrawRelative(entry, "motion", "Motion Preset");
            DrawRelative(entry, "amplitude", "Movement Amount");
            DrawRelative(entry, "scaleAmount", "Scale Amount");
            DrawRelative(entry, "rotationDegrees", "Rotation Amount");
            DrawRelative(entry, "speed", "Motion Speed");
        });
    }

    private void DrawIdleTab(SerializedProperty entry)
    {
        DrawCard("Idle Sprite Animation", "Frames used while no input event is playing.", () =>
        {
            DrawRelative(entry, "stillSprite", "Still Sprite");
            DrawRelative(entry, "idleFrames", "Idle Frames", true);
            DrawRelative(entry, "idleClip", "Idle Clip To Extract");
            DrawRelative(entry, "framesPerSecond", "Frames Per Second");
            DrawRelative(entry, "loopIdleFrames", "Loop Idle Frames");
        });

        DrawCard("Idle Motion", "Subtle transform animation applied on top of the sprite.", () =>
        {
            DrawRelative(entry, "playMotion", "Enable Motion");
            DrawRelative(entry, "motion", "Motion Preset");
            DrawRelative(entry, "amplitude", "Movement Amount");
            DrawRelative(entry, "scaleAmount", "Scale Amount");
            DrawRelative(entry, "rotationDegrees", "Rotation Amount");
            DrawRelative(entry, "speed", "Motion Speed");
        });
    }

    private void DrawInputEventsTab(SerializedProperty entry)
    {
        DrawCard("Input Reaction Frames", "One-shot animations for menu actions. Leave empty to keep the current idle frame.", () =>
        {
            DrawRelative(entry, "eventFramesPerSecond", "Frames Per Second");
            DrawRelative(entry, "cycleFrames", "Selection Changed", true);
            DrawRelative(entry, "submitFrames", "Confirm", true);
            DrawRelative(entry, "backFrames", "Back", true);
            DrawRelative(entry, "invalidFrames", "Invalid Input", true);
            DrawRelative(entry, "detailFrames", "Detail Changed", true);
        });

        DrawCard("Input Clips To Extract", "Assign clips here, then press Extract Frames From Clips.", () =>
        {
            DrawRelative(entry, "cycleClip", "Selection Clip");
            DrawRelative(entry, "submitClip", "Confirm Clip");
            DrawRelative(entry, "backClip", "Back Clip");
            DrawRelative(entry, "invalidClip", "Invalid Clip");
            DrawRelative(entry, "detailClip", "Detail Clip");
        });
    }

    private void DrawPageEventsTab(SerializedProperty entry)
    {
        DrawCard("Page Start / End", "Local animations for this element when the page appears or is replaced.", () =>
        {
            DrawRelative(entry, "pageEnterFrames", "Page Enter Frames", true);
            DrawRelative(entry, "pageEnterClip", "Page Enter Clip To Extract");
            DrawRelative(entry, "pageExitFrames", "Page Exit Frames", true);
            DrawRelative(entry, "pageExitClip", "Page Exit Clip To Extract");
        });

        DrawCard("Route / Legacy", "Usually leave these empty. Route-specific page visuals should mostly live in Rhythm Arcade > Page Transitions.", () =>
        {
            DrawRelative(entry, "pageRoutes", "Route-Specific Animations", true);
            DrawRelative(entry, "sharedTransitionFrames", "Legacy Shared Transition Frames", true);
            DrawRelative(entry, "sharedTransitionClip", "Legacy Shared Transition Clip");
            DrawRelative(entry, "pageFrames", "Legacy Page Frames", true);
        });
    }

    private void DrawAdvancedTab(SerializedProperty entry)
    {
        DrawCard("All Entry Fields", "Any field not shown in the friendly tabs appears here.", () =>
        {
            DrawKnownFields(entry);
            DrawUndrawnChildren(entry);
        });
    }

    private void DrawKnownFields(SerializedProperty entry)
    {
        DrawRelative(entry, "elementName", "Element Name");
        DrawRelative(entry, "stillSprite", "Still Sprite");
        DrawRelative(entry, "idleFrames", "Idle Frames", true);
        DrawRelative(entry, "cycleFrames", "Selection Changed", true);
        DrawRelative(entry, "submitFrames", "Confirm", true);
        DrawRelative(entry, "backFrames", "Back", true);
        DrawRelative(entry, "invalidFrames", "Invalid", true);
        DrawRelative(entry, "detailFrames", "Detail", true);
        DrawRelative(entry, "pageEnterFrames", "Page Enter", true);
        DrawRelative(entry, "pageExitFrames", "Page Exit", true);
        DrawRelative(entry, "scaleMode", "Scale Mode");
        DrawRelative(entry, "hideSketchFallbackWhenSpriteAssigned", "Hide Placeholder");
        DrawRelative(entry, "hideTextWhenSpriteAssigned", "Hide Text");
    }

    private void DrawCard(string title, string help, Action content)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            if (!string.IsNullOrWhiteSpace(help))
                EditorGUILayout.HelpBox(help, MessageType.None);
            content?.Invoke();
        }
        EditorGUILayout.Space(4f);
    }

    private void DrawRelative(SerializedProperty parent, string propertyName, string label, bool includeChildren = false)
    {
        SerializedProperty property = parent.FindPropertyRelative(propertyName);
        if (property == null)
            return;

        drawnFields.Add(propertyName);
        EditorGUILayout.PropertyField(property, new GUIContent(label), includeChildren);
    }

    private void DrawUndrawnChildren(SerializedProperty parent)
    {
        SerializedProperty iterator = parent.Copy();
        SerializedProperty end = iterator.GetEndProperty();
        bool enterChildren = true;
        bool foundAny = false;

        while (iterator.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iterator, end))
        {
            enterChildren = false;
            if (drawnFields.Contains(iterator.name))
                continue;

            EditorGUILayout.PropertyField(iterator, true);
            foundAny = true;
        }

        if (!foundAny)
            EditorGUILayout.HelpBox("No additional fields.", MessageType.None);
    }

    private void LoadSelectedScreen()
    {
        uxmlAsset = Resources.Load<VisualTreeAsset>("UI/Screens/" + screenResourceNames[Mathf.Clamp(selectedScreenIndex, 0, screenResourceNames.Length - 1)]);
        RefreshElementList();
    }

    private List<string> GetFilteredElements()
    {
        List<string> result = new List<string>();
        string filter = (searchText ?? string.Empty).Trim();

        for (int i = 0; i < elementNames.Count; i++)
        {
            string name = elementNames[i];
            if (string.IsNullOrEmpty(filter) || name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                result.Add(name);
        }

        return result;
    }

    private bool HasProfileEntry(string elementName)
    {
        return FindEntryIndex(elementName) >= 0;
    }

    private int FindEntryIndex(string elementName)
    {
        if (profile == null || profile.elements == null || string.IsNullOrWhiteSpace(elementName))
            return -1;

        return profile.elements.FindIndex(x => x != null && string.Equals(x.elementName, elementName, StringComparison.Ordinal));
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
        entry.stillSprite = newEntryStillSprite;
        entry.hideSketchFallbackWhenSpriteAssigned = newEntryHideSketchFallback;
        entry.hideTextWhenSpriteAssigned = newEntryHideText;
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        selectedElementName = elementName;
        selectedTab = 0;
    }

    private void SyncNewEntryDefaultsFromExisting()
    {
        int index = FindEntryIndex(selectedElementName);
        if (index < 0 || profile == null || profile.elements == null)
            return;

        ArcadeUiAnimationProfile.ElementAnimation entry = profile.elements[index];
        newEntryStillSprite = entry.stillSprite;
        newEntryHideSketchFallback = entry.hideSketchFallbackWhenSpriteAssigned;
        newEntryHideText = entry.hideTextWhenSpriteAssigned;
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
        {
            selectedElementName = string.Empty;
            return;
        }

        string path = AssetDatabase.GetAssetPath(uxmlAsset);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            selectedElementName = string.Empty;
            return;
        }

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

            if (string.IsNullOrWhiteSpace(selectedElementName) || !elementNames.Contains(selectedElementName))
                selectedElementName = elementNames.Count > 0 ? elementNames[0] : string.Empty;

            SyncNewEntryDefaultsFromExisting();
        }
        catch (Exception ex)
        {
            selectedElementName = string.Empty;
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
