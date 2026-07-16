using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Small runtime state containers and safe UI Toolkit transform/opacity helpers.

public partial class UiToolkitPageTransitionAnimator
{
    private class RuntimeTransition
    {
        public readonly Dictionary<VisualElement, Vector3> basePositions = new();
        public readonly Dictionary<VisualElement, Vector3> baseScales = new();
        public readonly Dictionary<VisualElement, Quaternion> baseRotations = new();
        public readonly Dictionary<VisualElement, float> baseOpacities = new();
        public VisualElement pageRoot;
        public readonly List<VisualElement> animatedElements = new List<VisualElement>();
        public VisualElement overlay;
        public bool removeOverlayWhenDone;
        public ArcadeUiPageTransitionProfile.PageTransitionRoute route;
        public ArcadeUiPageTransitionProfile.PageTransitionPreset preset;
        public bool entering;
        public string customClass;
        public float startedAt;
        public float duration;
        public Sprite[] frames;
        public float framesPerSecond;
        public int lastFrame = int.MinValue;
    }

    private class RuntimeCharacterTransition
    {
        public VisualElement targetElement;
        public VisualElement overlay;
        public bool removeOverlayWhenDone;
        public ArcadeUiPageTransitionProfile.PageTransitionRoute route;
        public bool entering;
        public float startedAt;
        public float duration;
        public Sprite[] frames;
        public float framesPerSecond;
        public int lastFrame = int.MinValue;
    }

    private class RuntimeInlineBackdrop
    {
        public VisualElement root;
        public VisualElement backdrop;
        public float hideAt;
    }

    private static void CaptureBaseTransforms(RuntimeTransition transition)
    {
        if (transition == null)
            return;

        transition.basePositions.Clear();
        transition.baseScales.Clear();
        transition.baseRotations.Clear();
        transition.baseOpacities.Clear();

        foreach (VisualElement element in transition.animatedElements)
        {
            if (element == null)
                continue;

            if (element.panel == null)
                continue;

            transition.basePositions[element] = element.transform.position;
            transition.baseScales[element] = element.transform.scale;
            transition.baseRotations[element] = element.transform.rotation;
            transition.baseOpacities[element] = SafeResolvedOpacity(element);
        }
    }

    private static float SafeResolvedOpacity(VisualElement element)
    {
        if (element == null || element.panel == null)
            return 1f;

        try
        {
            return element.resolvedStyle.opacity;
        }
        catch (NullReferenceException)
        {
            return 1f;
        }
    }

    private static void SafeSetOpacity(VisualElement element, float opacity)
    {
        if (element == null || element.panel == null)
            return;

        try
        {
            element.style.opacity = opacity;
        }
        catch (NullReferenceException)
        {
            // UI Toolkit can throw here if PanelRenderer swapped/detached the tree
            // during a transition. The element is gone, so there is nothing useful to restore.
        }
    }

}
