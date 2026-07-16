#if UNITY_EDITOR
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
        "options-screen",
        "about-screen",
        "howto-screen",
        "pause-screen",
        "clear-screen",
        "gameover-screen",
        "name-screen",
        "leaderboard-screen"
    };

    private ArcadeUiPageTransitionProfile profile;
    private SerializedObject serializedProfile;
    private string fromPage = "ANY";
    private string toPage = "ANY";
    private Vector2 scroll;

    [MenuItem("Rhythm Arcade/Page Transitions")]
    public static void Open()
    {
        GetWindow<RhythmArcadePageTransitionWindow>("Page Transitions");
    }

    private void OnEnable()
    {
        profile = Resources.Load<ArcadeUiPageTransitionProfile>("UI/RhythmArcadePageTransitionProfile");
        if (profile != null)
            serializedProfile = new SerializedObject(profile);
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Arcade Page Transitions", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("This edits full-page transitions and route-specific character transitions. Element/button idle and in-page character loops stay in Rhythm Arcade > UI Designer. By default pages do not fade; fade/swipe/zoom happens only if a route here asks for it. Each route also has an Opaque Gameplay Cover section so transitions can draw a black or PNG background behind the UI and never reveal gameplay through transparent frames/fades. For character transitions, leave element names as AUTO to use the page character element on each screen.", MessageType.Info);

        profile = (ArcadeUiPageTransitionProfile)EditorGUILayout.ObjectField("Profile", profile, typeof(ArcadeUiPageTransitionProfile), false);
        if (profile == null)
        {
            if (GUILayout.Button("Create Profile In Resources/UI"))
                CreateProfile();
            return;
        }

        if (serializedProfile == null || serializedProfile.targetObject != profile)
            serializedProfile = new SerializedObject(profile);

        serializedProfile.Update();

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("Select Route", EditorStyles.boldLabel);
        fromPage = PagePopup("From", fromPage);
        toPage = PagePopup("To", toPage);
        if (GUILayout.Button("Create / Select Route"))
        {
            Undo.RecordObject(profile, "Create Page Transition Route");
            profile.GetOrCreateRoute(fromPage, toPage);
            EditorUtility.SetDirty(profile);
            serializedProfile.Update();
        }

        EditorGUILayout.Space(6);
        SerializedProperty defaultRoute = serializedProfile.FindProperty("defaultRoute");
        if (defaultRoute != null)
            EditorGUILayout.PropertyField(defaultRoute, new GUIContent("Default Route / Fallback"), true);

        EditorGUILayout.Space(8);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        SerializedProperty routes = serializedProfile.FindProperty("routes");
        if (routes != null)
            EditorGUILayout.PropertyField(routes, new GUIContent("Specific Routes"), true);
        EditorGUILayout.EndScrollView();

        if (serializedProfile.ApplyModifiedProperties())
            EditorUtility.SetDirty(profile);

        EditorGUILayout.Space(6);
        if (GUILayout.Button("Extract Sprite Frames From Assigned AnimationClips"))
            ExtractAllClipFrames();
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

        serializedProfile = new SerializedObject(profile);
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
        serializedProfile = new SerializedObject(profile);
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
