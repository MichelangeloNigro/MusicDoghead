#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public abstract class RhythmArcadeFocusedEditor : Editor
{
    protected void DrawProperties(params string[] names)
    {
        foreach (string name in names)
        {
            SerializedProperty property = serializedObject.FindProperty(name);
            if (property != null)
                EditorGUILayout.PropertyField(property, includeChildren: true);
        }
    }
}

[CustomEditor(typeof(UiToolkitSpriteAnimator))]
public sealed class UiToolkitSpriteAnimatorEditor : RhythmArcadeFocusedEditor
{
    private bool showSound;
    private bool showFallbacks;
    private bool showEvents;
    private bool showCompatibility;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        EditorGUILayout.HelpBox("Runtime player for the animation profile. You normally edit animations through Rhythm Arcade > UI Designer, not on this component.", MessageType.Info);

        EditorGUILayout.LabelField("Required", EditorStyles.boldLabel);
        DrawProperties("document", "profile");

        showSound = EditorGUILayout.Foldout(showSound, "Menu Sound Effects", true);
        if (showSound)
            DrawProperties("uiAudioSource", "createAudioSourceIfMissing", "menuCycleClip", "menuSubmitClip", "menuBackClip", "menuPageClip", "menuInvalidClip", "uiSfxVolume");

        showFallbacks = EditorGUILayout.Foldout(showFallbacks, "Fallback Timing and Motion", true);
        if (showFallbacks)
        {
            EditorGUILayout.HelpBox("Used only when an element has no explicit values in the animation profile.", MessageType.None);
            DrawProperties("animateMotionClasses", "defaultAmplitude", "defaultScaleAmount", "defaultRotationDegrees", "defaultSpeed", "usePulseClasses", "pulseSeconds", "pagePulseSeconds", "minimumSubmitWaitSeconds", "minimumPageExitWaitSeconds");
        }

        showEvents = EditorGUILayout.Foldout(showEvents, "Optional Unity Events", true);
        if (showEvents)
            DrawProperties("onMenuCycle", "onMenuSubmit", "onMenuBack", "onMenuInvalid", "onMenuPageChanged", "onMenuDetail", "onFocusedElementChanged", "onScreenChanged");

        showCompatibility = EditorGUILayout.Foldout(showCompatibility, "Advanced Binding / Legacy Compatibility", true);
        if (showCompatibility)
            DrawProperties("autoBindDocumentRoot", "resourcesProfilePath", "sharedMenuCharacterElementName", "triggerSharedCharacterOnPageTransitions");

        serializedObject.ApplyModifiedProperties();
    }
}

[CustomEditor(typeof(UiToolkitPageTransitionAnimator))]
public sealed class UiToolkitPageTransitionAnimatorEditor : RhythmArcadeFocusedEditor
{
    private bool showCover;
    private bool showFallbacks;
    private bool showAdvanced;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        EditorGUILayout.HelpBox("Runtime player for page-route transitions. Configure actual routes through Rhythm Arcade > Page Transitions.", MessageType.Info);

        EditorGUILayout.LabelField("Required", EditorStyles.boldLabel);
        DrawProperties("document", "profile");

        showCover = EditorGUILayout.Foldout(showCover, "Gameplay Cover", true);
        if (showCover)
        {
            EditorGUILayout.HelpBox("Keeps gameplay from flashing through while one UXML screen is replaced by another.", MessageType.None);
            DrawProperties("alwaysUseTransitionBackground", "useInlineTransitionCover", "transitionBackgroundTree", "transitionBackgroundRenderer");
        }

        showFallbacks = EditorGUILayout.Foldout(showFallbacks, "Fallback Behavior", true);
        if (showFallbacks)
            DrawProperties("defaultPresetSeconds", "resetRootWhenTransitionEnds", "alwaysExcludeCharactersFromPageMotion");

        showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Advanced Runtime Setup", true);
        if (showAdvanced)
            DrawProperties("autoBindDocumentRoot", "resourcesProfilePath", "transitionBackgroundTreeResourcePath", "transitionBackgroundSortingOffset", "autoCreateTransitionBackgroundRenderer", "inlineTransitionCoverName", "persistentCharacterRenderer", "persistentCharacterTree", "persistentCharacterTreeResourcePath", "persistentCharacterSortingOffset");

        serializedObject.ApplyModifiedProperties();
    }
}
#endif
