#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public sealed class RhythmArcadePersistentCharacterWindow : EditorWindow
{
    private static readonly string[] PageNames =
    {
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
        "leaderboard-screen"
    };

    private static readonly string[] CharacterTabs =
    {
        "Layout",
        "Idle",
        "Input Events",
        "Page Events",
        "Advanced"
    };

    private ArcadeUiPageTransitionProfile profile;
    private SerializedObject serializedProfile;
    private int selectedPageIndex;
    private int selectedTab;
    private Vector2 pageListScroll;
    private Vector2 detailsScroll;
    private bool checkedSceneRenderers;
    private readonly HashSet<string> drawnFields = new HashSet<string>();

    [MenuItem("Rhythm Arcade/Persistent Character")]
    public static void Open()
    {
        GetWindow<RhythmArcadePersistentCharacterWindow>("Persistent Character");
    }

    private void OnEnable()
    {
        profile = Resources.Load<ArcadeUiPageTransitionProfile>("UI/RhythmArcadePageTransitionProfile");
        RebuildSerializedObject();
    }

    private void OnGUI()
    {
        if (!Application.isPlaying && !checkedSceneRenderers)
        {
            checkedSceneRenderers = true;
            RhythmArcadeSceneSetup.EnsureAuxiliaryPanelRenderers();
        }

        DrawHeader();

        if (profile == null)
        {
            EditorGUILayout.HelpBox("Create or assign a Rhythm Arcade Page Transition Profile first.", MessageType.Warning);
            return;
        }

        RebuildSerializedObjectIfNeeded();
        serializedProfile.Update();

        using (new EditorGUILayout.HorizontalScope())
        {
            DrawPageSidebar(GUILayout.Width(245));
            DrawCharacterDetails();
        }

        if (serializedProfile.ApplyModifiedProperties())
            EditorUtility.SetDirty(profile);
    }

    private void DrawHeader()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Persistent Character", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Configure the character layer page by page. Pick a page on the left, then edit layout, idle frames, input reactions, or page boundary frames.",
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

    private void DrawPageSidebar(params GUILayoutOption[] options)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, options))
        {
            EditorGUILayout.LabelField("Pages", EditorStyles.boldLabel);
            pageListScroll = EditorGUILayout.BeginScrollView(pageListScroll);

            for (int i = 0; i < PageNames.Length; i++)
            {
                string page = PageNames[i];
                bool configured = FindPageCharacterIndex(page) >= 0;
                string title = configured ? "● " + page : "○ " + page;
                bool selected = selectedPageIndex == i;

                GUIStyle style = selected ? new GUIStyle(EditorStyles.helpBox) : new GUIStyle(EditorStyles.miniButton);
                style.alignment = TextAnchor.MiddleLeft;
                style.padding = new RectOffset(8, 8, 6, 6);

                if (GUILayout.Button(title, style, GUILayout.Height(26)))
                {
                    selectedPageIndex = i;
                    selectedTab = Mathf.Clamp(selectedTab, 0, CharacterTabs.Length - 1);
                    GUI.FocusControl(null);
                }
            }

            EditorGUILayout.EndScrollView();

            DrawPageActions();
            DrawSceneStatus();
        }
    }

    private void DrawPageActions()
    {
        string page = GetSelectedPage();
        int index = FindPageCharacterIndex(page);

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Selected", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(page, EditorStyles.miniLabel);

            if (GUILayout.Button(index < 0 ? "Create Page Character" : "Select Existing", GUILayout.Height(28)))
            {
                Undo.RecordObject(profile, "Create persistent page character");
                profile.GetOrCreatePageCharacter(page);
                EditorUtility.SetDirty(profile);
                RebuildSerializedObject();
            }

            using (new EditorGUI.DisabledScope(index < 0))
            {
                GUI.backgroundColor = new Color(1f, 0.75f, 0.75f);
                if (GUILayout.Button("Remove Page Character"))
                {
                    if (EditorUtility.DisplayDialog("Remove page character?", "Remove persistent character settings for " + page + "?", "Remove", "Cancel"))
                    {
                        Undo.RecordObject(profile, "Remove persistent page character");
                        profile.pageCharacters.RemoveAt(index);
                        EditorUtility.SetDirty(profile);
                        RebuildSerializedObject();
                    }
                }
                GUI.backgroundColor = Color.white;
            }
        }
    }

    private void DrawSceneStatus()
    {
        EditorGUILayout.Space(4f);
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Scene Renderer", EditorStyles.boldLabel);

            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("Install / Repair Renderers"))
                {
                    RhythmArcadeSceneSetup.EnsureAuxiliaryPanelRenderers();
                    checkedSceneRenderers = true;
                }
            }

            UiToolkitPageTransitionAnimator runtime = Application.isPlaying ? FindAnyObjectByType<UiToolkitPageTransitionAnimator>() : null;
            string status = runtime == null
                ? "Enter Play Mode to inspect runtime status."
                : runtime.PersistentCharacterStatus;

            MessageType type = runtime != null && status.StartsWith("Ready", StringComparison.Ordinal) ? MessageType.Info : MessageType.Warning;
            EditorGUILayout.HelpBox(status, type);

            using (new EditorGUI.DisabledScope(runtime == null))
            {
                if (GUILayout.Button("Refresh Runtime Character"))
                    runtime.RefreshPersistentCharacter();
            }
        }
    }

    private void DrawCharacterDetails()
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            string page = GetSelectedPage();
            int index = FindPageCharacterIndex(page);

            EditorGUILayout.LabelField("Character: " + page, EditorStyles.boldLabel);

            if (index < 0)
            {
                EditorGUILayout.HelpBox("This page has no persistent character configuration. The old embedded UXML character remains visible as fallback until you create one.", MessageType.None);
                return;
            }

            SerializedProperty characters = serializedProfile.FindProperty("pageCharacters");
            if (characters == null || index >= characters.arraySize)
            {
                EditorGUILayout.HelpBox("Could not find serialized page character entry.", MessageType.Warning);
                return;
            }

            SerializedProperty character = characters.GetArrayElementAtIndex(index);
            selectedTab = GUILayout.Toolbar(selectedTab, CharacterTabs);
            EditorGUILayout.Space(6f);

            drawnFields.Clear();
            detailsScroll = EditorGUILayout.BeginScrollView(detailsScroll);

            switch (selectedTab)
            {
                case 0:
                    DrawLayoutTab(character);
                    break;
                case 1:
                    DrawIdleTab(character);
                    break;
                case 2:
                    DrawInputEventsTab(character);
                    break;
                case 3:
                    DrawPageEventsTab(character);
                    break;
                default:
                    DrawAdvancedTab(character);
                    break;
            }

            EditorGUILayout.EndScrollView();
        }
    }

    private void DrawLayoutTab(SerializedProperty character)
    {
        DrawCard("Visibility", "Use Visible to enable/disable the persistent character on this page.", () =>
        {
            DrawRelative(character, "page", "Page");
            DrawRelative(character, "visible", "Visible");
        });

        DrawCard("Screen Position", "Percent values. Left/Top choose the anchor area; Width/Height choose character size.", () =>
        {
            DrawRelative(character, "left", "Left %");
            DrawRelative(character, "top", "Top %");
            DrawRelative(character, "width", "Width %");
            DrawRelative(character, "height", "Height %");
            DrawRelative(character, "scaleMode", "Sprite Scale Mode");
        });

        DrawCard("Still Sprite", "Used when no idle frames are assigned, or as fallback if an animation frame is empty.", () =>
        {
            DrawRelative(character, "stillSprite", "Still Sprite");
        });
    }

    private void DrawIdleTab(SerializedProperty character)
    {
        DrawCard("Idle Animation", "Plays while the page waits for input.", () =>
        {
            DrawRelative(character, "stillSprite", "Still Sprite");
            DrawRelative(character, "idleFrames", "Idle Frames", true);
            DrawRelative(character, "idleClip", "Idle Clip To Extract");
            DrawRelative(character, "idleFramesPerSecond", "Frames Per Second");
            DrawRelative(character, "loopIdle", "Loop Idle");
        });
    }

    private void DrawInputEventsTab(SerializedProperty character)
    {
        DrawCard("Input Reaction Frames", "Optional one-shot animations triggered by menu input. They return to idle when finished.", () =>
        {
            DrawRelative(character, "eventFramesPerSecond", "Frames Per Second");
            DrawRelative(character, "cycleFrames", "Selection Changed", true);
            DrawRelative(character, "submitFrames", "Confirm", true);
            DrawRelative(character, "backFrames", "Back", true);
            DrawRelative(character, "invalidFrames", "Invalid Input", true);
            DrawRelative(character, "detailFrames", "Detail Changed", true);
        });
    }

    private void DrawPageEventsTab(SerializedProperty character)
    {
        DrawCard("Page Boundary Frames", "Page Exit plays before leaving this page. Page Enter plays when arriving on this page.", () =>
        {
            DrawRelative(character, "pageExitFrames", "Page Exit Frames", true);
            DrawRelative(character, "pageExitClip", "Page Exit Clip To Extract");
            DrawRelative(character, "pageEnterFrames", "Page Enter Frames", true);
            DrawRelative(character, "pageEnterClip", "Page Enter Clip To Extract");
            DrawRelative(character, "eventFramesPerSecond", "Frames Per Second");
        });
    }

    private void DrawAdvancedTab(SerializedProperty character)
    {
        DrawCard("All Character Fields", "Any fields not already shown above appear here.", () =>
        {
            DrawKnownFields(character);
            DrawUndrawnChildren(character);
        });
    }

    private void DrawKnownFields(SerializedProperty character)
    {
        DrawRelative(character, "page", "Page");
        DrawRelative(character, "visible", "Visible");
        DrawRelative(character, "left", "Left %");
        DrawRelative(character, "top", "Top %");
        DrawRelative(character, "width", "Width %");
        DrawRelative(character, "height", "Height %");
        DrawRelative(character, "stillSprite", "Still Sprite");
        DrawRelative(character, "idleFrames", "Idle Frames", true);
        DrawRelative(character, "pageEnterFrames", "Page Enter Frames", true);
        DrawRelative(character, "pageExitFrames", "Page Exit Frames", true);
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

    private string GetSelectedPage()
    {
        selectedPageIndex = Mathf.Clamp(selectedPageIndex, 0, PageNames.Length - 1);
        return PageNames[selectedPageIndex];
    }

    private int FindPageCharacterIndex(string page)
    {
        if (profile == null || profile.pageCharacters == null)
            return -1;

        string normalized = NormalizePage(page);
        for (int i = 0; i < profile.pageCharacters.Count; i++)
        {
            ArcadeUiPageTransitionProfile.PageCharacterAnimation entry = profile.pageCharacters[i];
            if (entry != null && string.Equals(NormalizePage(entry.page), normalized, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private static string NormalizePage(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().Replace("_", "-").Replace(" ", "-").ToLowerInvariant();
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
}
#endif
