#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private ArcadeUiAnimationProfile.MotionPreset motion;
    private Sprite stillSprite;
    private bool hideSketchFallback = true;
    private bool hideText;
    private Vector2 scroll;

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
            uxmlAsset = Resources.Load<VisualTreeAsset>("UI/RhythmArcadeUI");
        RefreshElementList();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("Choose a named UXML element, assign a motion preset or PNG/PNG sequence profile, then apply. Motion classes are written into the UXML so UI Builder previews the effect class. PNG frame sequences are saved into a profile because UXML cannot store sprite arrays by itself.", MessageType.Info);

        EditorGUI.BeginChangeCheck();
        uxmlAsset = (VisualTreeAsset)EditorGUILayout.ObjectField("UXML", uxmlAsset, typeof(VisualTreeAsset), false);
        if (EditorGUI.EndChangeCheck())
            RefreshElementList();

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
            EditorGUILayout.LabelField("Quick Motion", EditorStyles.boldLabel);
            motion = (ArcadeUiAnimationProfile.MotionPreset)EditorGUILayout.EnumPopup("Preset", motion);
            if (GUILayout.Button("Apply Motion Class To UXML"))
                ApplyMotionClassToUxml(elementName, motion);
            if (GUILayout.Button("Remove Motion Classes From Element"))
                ClearMotionClassesFromUxml(elementName);
        }

        using (new EditorGUILayout.VerticalScope("box"))
        {
            EditorGUILayout.LabelField("PNG / Frame Profile", EditorStyles.boldLabel);
            stillSprite = (Sprite)EditorGUILayout.ObjectField("Still Sprite", stillSprite, typeof(Sprite), false);
            hideSketchFallback = EditorGUILayout.Toggle("Hide Sketch Fallback", hideSketchFallback);
            hideText = EditorGUILayout.Toggle("Hide Text", hideText);

            if (GUILayout.Button("Create/Update Profile Entry"))
                CreateOrUpdateProfileEntry(elementName);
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
        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(360));
        EditorGUILayout.PropertyField(item, includeChildren: true);
        EditorGUILayout.EndScrollView();
        so.ApplyModifiedProperties();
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
        entry.motion = motion;
        entry.stillSprite = stillSprite;
        entry.hideSketchFallbackWhenSpriteAssigned = hideSketchFallback;
        entry.hideTextWhenSpriteAssigned = hideText;
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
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
