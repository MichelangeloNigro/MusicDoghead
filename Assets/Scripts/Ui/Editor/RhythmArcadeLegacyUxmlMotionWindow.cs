#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

public class RhythmArcadeLegacyUxmlMotionWindow : EditorWindow
{
    private VisualTreeAsset uxmlAsset;
    private readonly List<string> elementNames = new List<string>();
    private int selectedElementIndex;
    private int selectedScreenIndex;
    private ArcadeUiAnimationProfile.MotionPreset motionPreset;

    private readonly string[] screenResourceNames =
    {
        "TitleScreen", "MainMenuScreen", "SingleTrackSelectionScreen", "PlaylistSelectionScreen", "UserTrackSelectionScreen",
        "OptionsScreen", "AboutScreen", "HowToPlayScreen", "PauseScreen",
        "ClearScreen", "GameOverScreen", "NameEntryScreen", "HighScoreScreen", "LeaderboardScreen"
    };

    private static readonly Dictionary<ArcadeUiAnimationProfile.MotionPreset, string> MotionClassNames = new Dictionary<ArcadeUiAnimationProfile.MotionPreset, string>
    {
        { ArcadeUiAnimationProfile.MotionPreset.None, string.Empty },
        { ArcadeUiAnimationProfile.MotionPreset.Breathing, "motion-breathing" },
        { ArcadeUiAnimationProfile.MotionPreset.Bouncing, "motion-bouncing" },
        { ArcadeUiAnimationProfile.MotionPreset.Scaling, "motion-scaling" },
        { ArcadeUiAnimationProfile.MotionPreset.Jiggle, "motion-jiggle" },
        { ArcadeUiAnimationProfile.MotionPreset.Rotate, "motion-rotate" },
        { ArcadeUiAnimationProfile.MotionPreset.Floating, "motion-floating" },
        { ArcadeUiAnimationProfile.MotionPreset.Wobble, "motion-wobble" }
    };

    [MenuItem("Rhythm Arcade/Legacy UXML Motion Classes")]
    public static void Open()
    {
        GetWindow<RhythmArcadeLegacyUxmlMotionWindow>("Legacy UXML Motion");
    }

    private void OnEnable()
    {
        if (uxmlAsset == null)
            uxmlAsset = Selection.activeObject as VisualTreeAsset ?? Resources.Load<VisualTreeAsset>("UI/Screens/TitleScreen");
        RefreshElementList();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "Legacy tool. This writes motion-* classes directly into UXML. The normal workflow should use Rhythm Arcade > UI Designer and ArcadeUiAnimationProfile instead. Keep this only for old UXML-driven experiments or quick editor previews.",
            MessageType.Warning);

        using (new EditorGUILayout.HorizontalScope())
        {
            selectedScreenIndex = Mathf.Clamp(selectedScreenIndex, 0, screenResourceNames.Length - 1);
            selectedScreenIndex = EditorGUILayout.Popup("Screen", selectedScreenIndex, screenResourceNames);
            if (GUILayout.Button("Load", GUILayout.Width(80)))
            {
                uxmlAsset = Resources.Load<VisualTreeAsset>("UI/Screens/" + screenResourceNames[selectedScreenIndex]);
                RefreshElementList();
            }
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Use Selected UXML") && Selection.activeObject is VisualTreeAsset selectedTree)
            {
                uxmlAsset = selectedTree;
                RefreshElementList();
            }
            if (GUILayout.Button("Open In UI Builder") && uxmlAsset != null)
                AssetDatabase.OpenAsset(uxmlAsset);
        }

        EditorGUI.BeginChangeCheck();
        uxmlAsset = (VisualTreeAsset)EditorGUILayout.ObjectField("UXML", uxmlAsset, typeof(VisualTreeAsset), false);
        if (EditorGUI.EndChangeCheck())
            RefreshElementList();

        if (elementNames.Count == 0)
        {
            EditorGUILayout.HelpBox("No named elements found. Give the target a Name in UI Builder first.", MessageType.Info);
            if (GUILayout.Button("Refresh Elements"))
                RefreshElementList();
            return;
        }

        selectedElementIndex = Mathf.Clamp(selectedElementIndex, 0, elementNames.Count - 1);
        selectedElementIndex = EditorGUILayout.Popup("Element", selectedElementIndex, elementNames.ToArray());
        string elementName = elementNames[selectedElementIndex];

        motionPreset = (ArcadeUiAnimationProfile.MotionPreset)EditorGUILayout.EnumPopup("Legacy Motion Class", motionPreset);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Apply Legacy Motion Class"))
                ApplyMotionClassToUxml(elementName, motionPreset);
            if (GUILayout.Button("Remove Legacy Motion Classes"))
                ClearMotionClassesFromUxml(elementName);
        }

        EditorGUILayout.Space(8);
        if (GUILayout.Button("Refresh Elements"))
            RefreshElementList();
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

    private void ApplyMotionClassToUxml(string elementName, ArcadeUiAnimationProfile.MotionPreset preset)
    {
        string className = MotionClassNames[preset];
        ModifyUxmlElementClasses(elementName, classes =>
        {
            RemoveMotionClasses(classes);
            if (!string.IsNullOrEmpty(className))
            {
                classes.Add("ui-tool-animated");
                classes.Add(className);
            }
        });
    }

    private void ClearMotionClassesFromUxml(string elementName)
    {
        ModifyUxmlElementClasses(elementName, RemoveMotionClasses);
    }

    private static void RemoveMotionClasses(HashSet<string> classes)
    {
        foreach (string className in MotionClassNames.Values.Where(x => !string.IsNullOrEmpty(x)).ToList())
            classes.Remove(className);
        classes.Remove("ui-tool-animated");
    }

    private void ModifyUxmlElementClasses(string elementName, Action<HashSet<string>> edit)
    {
        if (uxmlAsset == null)
            return;

        string path = AssetDatabase.GetAssetPath(uxmlAsset);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;

        XDocument doc = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        XElement target = doc.Descendants().FirstOrDefault(x => (string)x.Attribute("name") == elementName);
        if (target == null)
        {
            Debug.LogWarning("Element not found in UXML: " + elementName);
            return;
        }

        HashSet<string> classes = new HashSet<string>(StringComparer.Ordinal);
        XAttribute classAttribute = target.Attribute("class");
        if (classAttribute != null)
        {
            foreach (string className in classAttribute.Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                classes.Add(className);
        }

        edit(classes);
        if (classes.Count == 0)
            target.Attribute("class")?.Remove();
        else
            target.SetAttributeValue("class", string.Join(" ", classes));

        File.WriteAllText(path, doc.ToString(SaveOptions.DisableFormatting));
        AssetDatabase.ImportAsset(path);
        AssetDatabase.Refresh();
        RefreshElementList();
    }
}
#endif
