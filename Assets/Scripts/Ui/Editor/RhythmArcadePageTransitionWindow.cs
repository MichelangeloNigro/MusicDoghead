#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public class RhythmArcadePageTransitionWindow : EditorWindow
{
    private static readonly string[] PageNames =
    {
        "ANY",
        "title-screen",
        "main-menu-screen",
        "single-selection-screen",
        "playlist-selection-screen",
        "user-track-selection-screen",
        "options-screen",
        "about-screen",
        "howto-screen",
        "pause-screen",
        "clear-screen",
        "gameover-screen",
        "name-screen",
        "high-score-screen",
        "leaderboard-screen"
    };

    private static readonly string[] RouteTabs =
    {
        "Overview",
        "Page Motion",
        "Frames",
        "Background",
        "Character",
        "Advanced"
    };

    private ArcadeUiPageTransitionProfile profile;
    private SerializedObject serializedProfile;
    private string fromPage = "ANY";
    private string toPage = "ANY";
    private Vector2 routeListScroll;
    private Vector2 detailsScroll;
    private int selectedRouteIndex = -1; // -1 means defaultRoute.
    private int selectedTab;
    private bool showRouteCreator = true;
    private bool showUtilities;

    private readonly HashSet<string> drawnFields = new HashSet<string>();

    [MenuItem("Rhythm Arcade/Page Transitions")]
    public static void Open()
    {
        GetWindow<RhythmArcadePageTransitionWindow>("Page Transitions");
    }

    private void OnEnable()
    {
        profile = Resources.Load<ArcadeUiPageTransitionProfile>("UI/RhythmArcadePageTransitionProfile");
        RebuildSerializedObject();
    }

    private void OnGUI()
    {
        DrawHeader();

        if (profile == null)
        {
            DrawMissingProfileUi();
            return;
        }

        RebuildSerializedObjectIfNeeded();
        serializedProfile.Update();

        using (new EditorGUILayout.HorizontalScope())
        {
            DrawRouteSidebar(GUILayout.Width(270));
            DrawRouteDetails();
        }

        if (serializedProfile.ApplyModifiedProperties())
            EditorUtility.SetDirty(profile);
    }

    private void DrawHeader()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Page Transitions", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Configure page-to-page routes without digging through one huge serialized list. Pick a route on the left, then edit only the section you need.",
                MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                profile = (ArcadeUiPageTransitionProfile)EditorGUILayout.ObjectField("Profile", profile, typeof(ArcadeUiPageTransitionProfile), false);
                if (EditorGUI.EndChangeCheck())
                    RebuildSerializedObject();

                if (GUILayout.Button("Select", GUILayout.Width(70)) && profile != null)
                    Selection.activeObject = profile;
            }
        }
    }

    private void DrawMissingProfileUi()
    {
        EditorGUILayout.HelpBox("No RhythmArcadePageTransitionProfile was found at Resources/UI/RhythmArcadePageTransitionProfile.", MessageType.Warning);
        if (GUILayout.Button("Create Profile In Assets/Resources/UI", GUILayout.Height(32)))
            CreateProfile();
    }

    private void DrawRouteSidebar(params GUILayoutOption[] options)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, options))
        {
            EditorGUILayout.LabelField("Routes", EditorStyles.boldLabel);
            DrawRouteCreator();

            EditorGUILayout.Space(4f);
            routeListScroll = EditorGUILayout.BeginScrollView(routeListScroll);

            DrawRouteButton(-1, "Default fallback", "Used when no specific route matches.");

            SerializedProperty routes = serializedProfile.FindProperty("routes");
            if (routes != null)
            {
                for (int i = 0; i < routes.arraySize; i++)
                {
                    SerializedProperty route = routes.GetArrayElementAtIndex(i);
                    DrawRouteButton(i, GetRouteLabel(route), GetRouteSummary(route));
                }
            }

            EditorGUILayout.EndScrollView();

            DrawRouteManagementButtons(routes);
            DrawUtilitiesBox();
        }
    }

    private void DrawRouteCreator()
    {
        showRouteCreator = EditorGUILayout.Foldout(showRouteCreator, "Create / Select Route", true);
        if (!showRouteCreator)
            return;

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            fromPage = PagePopup("From", fromPage);
            toPage = PagePopup("To", toPage);

            if (GUILayout.Button("Create / Select", GUILayout.Height(28)))
            {
                Undo.RecordObject(profile, "Create Page Transition Route");
                profile.GetOrCreateRoute(fromPage, toPage);
                EditorUtility.SetDirty(profile);
                RebuildSerializedObject();
                serializedProfile.Update();
                selectedRouteIndex = FindRouteIndex(fromPage, toPage);
                selectedTab = 0;
            }
        }
    }

    private void DrawRouteButton(int routeIndex, string title, string subtitle)
    {
        bool selected = selectedRouteIndex == routeIndex;
        GUIStyle style = selected ? new GUIStyle(EditorStyles.helpBox) : new GUIStyle(EditorStyles.miniButton);
        style.alignment = TextAnchor.MiddleLeft;
        style.padding = new RectOffset(8, 8, 6, 6);

        using (new EditorGUILayout.VerticalScope(style))
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 34f, GUILayout.ExpandWidth(true));
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                selectedRouteIndex = routeIndex;
                selectedTab = Mathf.Clamp(selectedTab, 0, RouteTabs.Length - 1);
                GUI.FocusControl(null);
            }

            Rect titleRect = new Rect(rect.x + 4f, rect.y + 1f, rect.width - 8f, 17f);
            Rect subtitleRect = new Rect(rect.x + 4f, rect.y + 18f, rect.width - 8f, 14f);
            EditorGUI.LabelField(titleRect, title, selected ? EditorStyles.boldLabel : EditorStyles.label);
            GUIStyle subStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = false };
            EditorGUI.LabelField(subtitleRect, subtitle, subStyle);
        }
    }

    private void DrawRouteManagementButtons(SerializedProperty routes)
    {
        if (routes == null || selectedRouteIndex < 0 || selectedRouteIndex >= routes.arraySize)
            return;

        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(selectedRouteIndex <= 0))
            {
                if (GUILayout.Button("Up"))
                {
                    routes.MoveArrayElement(selectedRouteIndex, selectedRouteIndex - 1);
                    selectedRouteIndex--;
                }
            }

            using (new EditorGUI.DisabledScope(selectedRouteIndex >= routes.arraySize - 1))
            {
                if (GUILayout.Button("Down"))
                {
                    routes.MoveArrayElement(selectedRouteIndex, selectedRouteIndex + 1);
                    selectedRouteIndex++;
                }
            }
        }

        GUI.backgroundColor = new Color(1f, 0.75f, 0.75f);
        if (GUILayout.Button("Remove Selected Route"))
        {
            if (EditorUtility.DisplayDialog("Remove route?", "Remove " + GetRouteLabel(routes.GetArrayElementAtIndex(selectedRouteIndex)) + "?", "Remove", "Cancel"))
            {
                routes.DeleteArrayElementAtIndex(selectedRouteIndex);
                selectedRouteIndex = Mathf.Clamp(selectedRouteIndex - 1, -1, routes.arraySize - 1);
            }
        }
        GUI.backgroundColor = Color.white;
    }

    private void DrawUtilitiesBox()
    {
        EditorGUILayout.Space(4f);
        showUtilities = EditorGUILayout.Foldout(showUtilities, "Utilities", true);
        if (!showUtilities)
            return;

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            if (GUILayout.Button("Extract Frames For Selected"))
                ExtractSelectedClipFrames();

            if (GUILayout.Button("Extract Frames For All Routes"))
                ExtractAllClipFrames();

            EditorGUILayout.HelpBox("Use this after assigning AnimationClips. Runtime should use Sprite[] frames, not clips.", MessageType.None);
        }
    }

    private void DrawRouteDetails()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            SerializedProperty route = GetSelectedRouteProperty();
            if (route == null)
            {
                EditorGUILayout.HelpBox("No route selected.", MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField(selectedRouteIndex < 0 ? "Default Fallback Route" : GetRouteLabel(route), EditorStyles.boldLabel);
            EditorGUILayout.LabelField(GetRouteSummary(route), EditorStyles.miniLabel);
            selectedTab = GUILayout.Toolbar(selectedTab, RouteTabs);
            EditorGUILayout.Space(6f);

            drawnFields.Clear();
            detailsScroll = EditorGUILayout.BeginScrollView(detailsScroll);

            switch (selectedTab)
            {
                case 0:
                    DrawOverviewTab(route);
                    break;
                case 1:
                    DrawPageMotionTab(route);
                    break;
                case 2:
                    DrawFrameTab(route);
                    break;
                case 3:
                    DrawBackgroundTab(route);
                    break;
                case 4:
                    DrawCharacterTab(route);
                    break;
                default:
                    DrawAdvancedTab(route);
                    break;
            }

            EditorGUILayout.EndScrollView();
        }
    }

    private void DrawOverviewTab(SerializedProperty route)
    {
        DrawCard("Route", "Which page transition this entry matches.", () =>
        {
            DrawRelative(route, "fromPage", "From Page");
            DrawRelative(route, "toPage", "To Page");
            DrawRelative(route, "pageContentElementName", "Animated Content Element");
        });

        DrawCard("Quick Timing", "The most common wait settings. Leave unchecked when you want the next page to load immediately.", () =>
        {
            DrawRelative(route, "waitForExit", "Wait For Page Exit");
            DrawRelative(route, "waitForEnter", "Wait For Page Enter");
            DrawRelative(route, "waitForCharacterExit", "Wait For Character Exit");
            DrawRelative(route, "waitForCharacterEnter", "Wait For Character Enter");
        });

        DrawCard("Quick Presets", "Choose simple page movement. Detailed frame/background/character settings live in the other tabs.", () =>
        {
            DrawRelative(route, "exitPreset", "Exit Preset");
            DrawRelative(route, "exitSeconds", "Exit Seconds");
            DrawRelative(route, "enterPreset", "Enter Preset");
            DrawRelative(route, "enterSeconds", "Enter Seconds");
        });
    }

    private void DrawPageMotionTab(SerializedProperty route)
    {
        DrawCard("Exit Motion", "Animation played before the old page is replaced.", () =>
        {
            DrawRelative(route, "exitPreset", "Preset");
            DrawRelative(route, "exitSeconds", "Seconds");
            DrawRelative(route, "customExitClass", "Custom USS Class");
            DrawRelative(route, "waitForExit", "Wait Before Loading Next Page");
        });

        DrawCard("Enter Motion", "Animation played after the new page UXML is loaded.", () =>
        {
            DrawRelative(route, "enterPreset", "Preset");
            DrawRelative(route, "enterSeconds", "Seconds");
            DrawRelative(route, "customEnterClass", "Custom USS Class");
            DrawRelative(route, "waitForEnter", "Wait Before Accepting Next Step");
        });

        DrawCard("Element Selection", "Use AUTO/default unless only one part of the page should move.", () =>
        {
            DrawRelative(route, "pageContentElementName", "Content Element Name / Class");
            DrawRelative(route, "excludeCharacterFromPageMotion", "Exclude Embedded Character");
            DrawRelative(route, "overlayElementName", "Frame Overlay Element Name");
        });
    }

    private void DrawFrameTab(SerializedProperty route)
    {
        DrawCard("Full Screen PNG Frames", "Optional frame-by-frame overlay animation. Assign either Sprite[] frames directly or clips, then extract.", () =>
        {
            DrawRelative(route, "framesPerSecond", "Frames Per Second");
            DrawRelative(route, "frameScaleMode", "Scale Mode");
            DrawRelative(route, "exitFrames", "Exit Frames", true);
            DrawRelative(route, "exitClip", "Exit Clip To Extract");
            DrawRelative(route, "enterFrames", "Enter Frames", true);
            DrawRelative(route, "enterClip", "Enter Clip To Extract");
        });

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Extract Frames For Selected", GUILayout.Height(26)))
                ExtractSelectedClipFrames();
            if (GUILayout.Button("Select Profile", GUILayout.Height(26)) && profile != null)
                Selection.activeObject = profile;
        }
    }

    private void DrawBackgroundTab(SerializedProperty route)
    {
        DrawCard("Transition Cover", "Opaque cover shown between page exit and page enter. This prevents old/new UI from flashing.", () =>
        {
            DrawRelative(route, "useTransitionBackground", "Use Background Cover");
            DrawRelative(route, "keepTransitionBackgroundBetweenExitAndEnter", "Hold Between Exit And Enter");
            DrawRelative(route, "transitionBackgroundColor", "Color");
            DrawRelative(route, "transitionBackgroundSprite", "Sprite");
            DrawRelative(route, "transitionBackgroundScaleMode", "Scale Mode");
            DrawRelative(route, "transitionBackgroundHoldAfterEnter", "Hold After Enter");
            DrawRelative(route, "transitionBackgroundMaxWaitForEnter", "Safety Max Wait For Enter");
        });
    }

    private void DrawCharacterTab(SerializedProperty route)
    {
        DrawCard("Route Character Transition", "Route-specific character frames. Per-page idle/input character behavior is in Rhythm Arcade > Persistent Character.", () =>
        {
            DrawRelative(route, "useCharacterTransition", "Use Route Character Frames");
            DrawRelative(route, "characterFramesPerSecond", "Frames Per Second");
            DrawRelative(route, "waitForCharacterExit", "Wait For Exit Frames");
            DrawRelative(route, "waitForCharacterEnter", "Wait For Enter Frames");
        });

        DrawCard("Character Target", "Usually leave these as AUTO unless the page has a special element name.", () =>
        {
            DrawRelative(route, "exitCharacterElementName", "Exit Character Element");
            DrawRelative(route, "enterCharacterElementName", "Enter Character Element");
            DrawRelative(route, "characterOverlayElementName", "Overlay Element Name");
            DrawRelative(route, "characterScaleMode", "Scale Mode");
        });

        DrawCard("Character Frames", "Exit frames play on the old page/character. Transition frames can bridge pages. Enter frames play on the new page/character.", () =>
        {
            DrawRelative(route, "characterExitFrames", "Exit Frames", true);
            DrawRelative(route, "characterExitClip", "Exit Clip To Extract");
            DrawRelative(route, "characterTransitionFrames", "Bridge / Transition Frames", true);
            DrawRelative(route, "characterTransitionClip", "Bridge Clip To Extract");
            DrawRelative(route, "characterEnterFrames", "Enter Frames", true);
            DrawRelative(route, "characterEnterClip", "Enter Clip To Extract");
        });
    }

    private void DrawAdvancedTab(SerializedProperty route)
    {
        DrawCard("All Route Fields", "Any field not already shown in the friendly tabs appears here. This keeps the window future-proof if the profile class changes.", () =>
        {
            DrawKnownFields(route);
            DrawUndrawnChildren(route);
        });
    }

    private void DrawKnownFields(SerializedProperty route)
    {
        DrawRelative(route, "fromPage", "From Page");
        DrawRelative(route, "toPage", "To Page");
        DrawRelative(route, "pageContentElementName", "Page Content Element");
        DrawRelative(route, "exitPreset", "Exit Preset");
        DrawRelative(route, "exitSeconds", "Exit Seconds");
        DrawRelative(route, "enterPreset", "Enter Preset");
        DrawRelative(route, "enterSeconds", "Enter Seconds");
        DrawRelative(route, "waitForExit", "Wait For Exit");
        DrawRelative(route, "waitForEnter", "Wait For Enter");
        DrawRelative(route, "exitFrames", "Exit Frames", true);
        DrawRelative(route, "enterFrames", "Enter Frames", true);
        DrawRelative(route, "useTransitionBackground", "Use Transition Background");
        DrawRelative(route, "useCharacterTransition", "Use Character Transition");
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

    private SerializedProperty GetSelectedRouteProperty()
    {
        if (serializedProfile == null)
            return null;

        if (selectedRouteIndex < 0)
            return serializedProfile.FindProperty("defaultRoute");

        SerializedProperty routes = serializedProfile.FindProperty("routes");
        if (routes == null || selectedRouteIndex >= routes.arraySize)
            return null;

        return routes.GetArrayElementAtIndex(selectedRouteIndex);
    }

    private string PagePopup(string label, string current)
    {
        int index = 0;
        for (int i = 0; i < PageNames.Length; i++)
        {
            if (PageNames[i] == current)
            {
                index = i;
                break;
            }
        }

        index = EditorGUILayout.Popup(label, index, PageNames);
        return PageNames[Mathf.Clamp(index, 0, PageNames.Length - 1)];
    }

    private static string GetRouteLabel(SerializedProperty route)
    {
        string from = GetString(route, "fromPage", "ANY");
        string to = GetString(route, "toPage", "ANY");
        return from + " -> " + to;
    }

    private static string GetRouteSummary(SerializedProperty route)
    {
        string exit = GetEnum(route, "exitPreset", "-");
        string enter = GetEnum(route, "enterPreset", "-");
        bool background = GetBool(route, "useTransitionBackground");
        bool character = GetBool(route, "useCharacterTransition");
        return "Exit " + exit + " | Enter " + enter + (background ? " | Cover" : "") + (character ? " | Character" : "");
    }

    private static string GetString(SerializedProperty parent, string name, string fallback)
    {
        SerializedProperty property = parent != null ? parent.FindPropertyRelative(name) : null;
        return property != null && !string.IsNullOrWhiteSpace(property.stringValue) ? property.stringValue : fallback;
    }

    private static string GetEnum(SerializedProperty parent, string name, string fallback)
    {
        SerializedProperty property = parent != null ? parent.FindPropertyRelative(name) : null;
        return property != null && property.propertyType == SerializedPropertyType.Enum ? property.enumDisplayNames[property.enumValueIndex] : fallback;
    }

    private static bool GetBool(SerializedProperty parent, string name)
    {
        SerializedProperty property = parent != null ? parent.FindPropertyRelative(name) : null;
        return property != null && property.propertyType == SerializedPropertyType.Boolean && property.boolValue;
    }

    private int FindRouteIndex(string from, string to)
    {
        if (profile == null || profile.routes == null)
            return -1;

        string normalizedFrom = NormalizePage(from);
        string normalizedTo = NormalizePage(to);

        for (int i = 0; i < profile.routes.Count; i++)
        {
            ArcadeUiPageTransitionProfile.PageTransitionRoute route = profile.routes[i];
            if (route == null)
                continue;

            if (NormalizePage(route.fromPage) == normalizedFrom && NormalizePage(route.toPage) == normalizedTo)
                return i;
        }

        return -1;
    }

    private static string NormalizePage(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().Replace("_", "-").Replace(" ", "-").ToLowerInvariant();
    }

    private void CreateProfile()
    {
        const string folder = "Assets/Resources/UI";
        const string path = folder + "/RhythmArcadePageTransitionProfile.asset";
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        profile = AssetDatabase.LoadAssetAtPath<ArcadeUiPageTransitionProfile>(path);
        if (profile == null)
        {
            profile = CreateInstance<ArcadeUiPageTransitionProfile>();
            AssetDatabase.CreateAsset(profile, path);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        RebuildSerializedObject();
    }

    private void RebuildSerializedObjectIfNeeded()
    {
        if (serializedProfile == null || serializedProfile.targetObject != profile)
            RebuildSerializedObject();
    }

    private void RebuildSerializedObject()
    {
        serializedProfile = profile != null ? new SerializedObject(profile) : null;
    }

    private void ExtractSelectedClipFrames()
    {
        ArcadeUiPageTransitionProfile.PageTransitionRoute route = GetSelectedRouteObject();
        if (route == null)
            return;

        Undo.RecordObject(profile, "Extract Selected Page Transition Clip Frames");
        ExtractRoute(route);
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        RebuildSerializedObject();
    }

    private ArcadeUiPageTransitionProfile.PageTransitionRoute GetSelectedRouteObject()
    {
        if (profile == null)
            return null;

        if (selectedRouteIndex < 0)
            return profile.defaultRoute;

        if (profile.routes == null || selectedRouteIndex >= profile.routes.Count)
            return null;

        return profile.routes[selectedRouteIndex];
    }

    private void ExtractAllClipFrames()
    {
        if (profile == null)
            return;

        Undo.RecordObject(profile, "Extract Page Transition Clip Frames");
        ExtractRoute(profile.defaultRoute);
        if (profile.routes != null)
        {
            for (int i = 0; i < profile.routes.Count; i++)
                ExtractRoute(profile.routes[i]);
        }

        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        RebuildSerializedObject();
    }

    private static void ExtractRoute(ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        if (route == null)
            return;

        Sprite[] exit = UiToolkitPageTransitionAnimator.ExtractSpritesFromClip(route.exitClip);
        if (exit != null && exit.Length > 0)
            route.exitFrames = exit;

        Sprite[] enter = UiToolkitPageTransitionAnimator.ExtractSpritesFromClip(route.enterClip);
        if (enter != null && enter.Length > 0)
            route.enterFrames = enter;

        Sprite[] characterExit = UiToolkitPageTransitionAnimator.ExtractSpritesFromClip(route.characterExitClip);
        if (characterExit != null && characterExit.Length > 0)
            route.characterExitFrames = characterExit;

        Sprite[] characterTransition = UiToolkitPageTransitionAnimator.ExtractSpritesFromClip(route.characterTransitionClip);
        if (characterTransition != null && characterTransition.Length > 0)
            route.characterTransitionFrames = characterTransition;

        Sprite[] characterEnter = UiToolkitPageTransitionAnimator.ExtractSpritesFromClip(route.characterEnterClip);
        if (characterEnter != null && characterEnter.Length > 0)
            route.characterEnterFrames = characterEnter;
    }
}
#endif
