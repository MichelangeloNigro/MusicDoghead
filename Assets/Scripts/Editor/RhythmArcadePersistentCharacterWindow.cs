#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

public sealed class RhythmArcadePersistentCharacterWindow : EditorWindow
{
    private static readonly string[] PageNames =
    {
        "title-screen", "main-menu-screen", "single-selection-screen",
        "playlist-selection-screen", "options-screen", "about-screen",
        "howto-screen", "pause-screen", "clear-screen", "gameover-screen",
        "name-screen", "leaderboard-screen"
    };

    private ArcadeUiPageTransitionProfile profile;
    private SerializedObject serializedProfile;
    private int selectedPageIndex;
    private Vector2 scroll;
    private bool checkedSceneRenderers;

    [MenuItem("Rhythm Arcade/Persistent Character")]
    public static void Open()
    {
        GetWindow<RhythmArcadePersistentCharacterWindow>("Persistent Character");
    }

    private void OnEnable()
    {
        profile = Resources.Load<ArcadeUiPageTransitionProfile>("UI/RhythmArcadePageTransitionProfile");
        if (profile != null)
            serializedProfile = new SerializedObject(profile);
    }

    private void OnGUI()
    {
        if (!Application.isPlaying && !checkedSceneRenderers)
        {
            checkedSceneRenderers = true;
            RhythmArcadeSceneSetup.EnsureAuxiliaryPanelRenderers();
        }
        EditorGUILayout.LabelField("Persistent Character", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("The character is rendered in one persistent layer above every page. Choose a page to give it a unique position, idle, input reactions, and page-boundary animations. Route-specific movement between two pages stays in Rhythm Arcade > Page Transitions.", MessageType.Info);

        EditorGUI.BeginChangeCheck();
        profile = (ArcadeUiPageTransitionProfile)EditorGUILayout.ObjectField("Profile", profile, typeof(ArcadeUiPageTransitionProfile), false);
        if (EditorGUI.EndChangeCheck() && profile != null)
            serializedProfile = new SerializedObject(profile);
        if (profile == null)
        {
            EditorGUILayout.HelpBox("Create or assign a Rhythm Arcade Page Transition Profile first.", MessageType.Warning);
            return;
        }
        if (serializedProfile == null || serializedProfile.targetObject != profile)
            serializedProfile = new SerializedObject(profile);

        selectedPageIndex = EditorGUILayout.Popup("Page", Mathf.Clamp(selectedPageIndex, 0, PageNames.Length - 1), PageNames);
        string page = PageNames[selectedPageIndex];

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Create / Select"))
            {
                Undo.RecordObject(profile, "Create persistent page character");
                profile.GetOrCreatePageCharacter(page);
                EditorUtility.SetDirty(profile);
                serializedProfile.Update();
            }
            using (new EditorGUI.DisabledScope(FindPageCharacterIndex(page) < 0))
            {
                if (GUILayout.Button("Remove This Page"))
                {
                    int index = FindPageCharacterIndex(page);
                    Undo.RecordObject(profile, "Remove persistent page character");
                    profile.pageCharacters.RemoveAt(index);
                    EditorUtility.SetDirty(profile);
                    serializedProfile.Update();
                }
            }
        }

        serializedProfile.Update();
        scroll = EditorGUILayout.BeginScrollView(scroll);
        int selectedIndex = FindPageCharacterIndex(page);
        if (selectedIndex < 0)
        {
            EditorGUILayout.HelpBox("This page has no persistent character configuration. Its old embedded UXML character remains visible as a fallback until you create one.", MessageType.None);
        }
        else
        {
            SerializedProperty characters = serializedProfile.FindProperty("pageCharacters");
            SerializedProperty character = characters.GetArrayElementAtIndex(selectedIndex);
            EditorGUILayout.PropertyField(character, new GUIContent(page), true);
        }
        EditorGUILayout.EndScrollView();

        if (serializedProfile.ApplyModifiedProperties())
            EditorUtility.SetDirty(profile);

        EditorGUILayout.Space(6f);
        EditorGUILayout.LabelField("Scene Renderer Setup", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            if (GUILayout.Button("Install / Repair Scene Renderers"))
            {
                RhythmArcadeSceneSetup.EnsureAuxiliaryPanelRenderers();
                checkedSceneRenderers = true;
            }
        }
        if (Application.isPlaying)
            EditorGUILayout.HelpBox("Exit Play Mode before repairing the scene renderers. The title page may intentionally have no character; this renderer is shared and starts displaying the dog on the first page that has a character configuration.", MessageType.None);

        EditorGUILayout.Space(6f);
        EditorGUILayout.LabelField("Play Mode Status", EditorStyles.boldLabel);
        UiToolkitPageTransitionAnimator runtime = Application.isPlaying ? FindAnyObjectByType<UiToolkitPageTransitionAnimator>() : null;
        string status = runtime == null
            ? "Enter Play Mode to inspect the persistent renderer."
            : runtime.PersistentCharacterStatus == "Renderer missing"
                ? "Renderer missing. Exit Play Mode, use Install / Repair Scene Renderers, then enter Play Mode again."
                : runtime.PersistentCharacterStatus;
        EditorGUILayout.HelpBox(status, runtime != null && status.StartsWith("Ready", StringComparison.Ordinal) ? MessageType.Info : MessageType.Warning);
        using (new EditorGUI.DisabledScope(runtime == null))
        {
            if (GUILayout.Button("Refresh Persistent Character Now"))
                runtime.RefreshPersistentCharacter();
        }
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
}
#endif
