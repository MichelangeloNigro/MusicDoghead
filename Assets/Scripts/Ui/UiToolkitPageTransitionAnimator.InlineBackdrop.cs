using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Inline transition cover inserted into the active page root.

public partial class UiToolkitPageTransitionAnimator
{
    private void ShowInlineBackdrop(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering, float duration)
    {
        if (!useInlineTransitionCover || pageRoot == null || !ShouldUseTransitionBackground(route))
            return;

        VisualElement backdrop = GetOrCreateInlineBackdrop(pageRoot, route);
        if (backdrop == null)
            return;

        backdrop.style.display = DisplayStyle.Flex;
        backdrop.style.opacity = 1f;
        backdrop.SendToBack();

        float hold = entering ? Mathf.Max(0f, route.transitionBackgroundHoldAfterEnter) : 0f;
        float hideAt = entering ? Time.unscaledTime + Mathf.Max(0f, duration) + hold : -1f;
        RuntimeInlineBackdrop runtime = activeInlineBackdrops.Find(item => item != null && item.root == pageRoot && item.backdrop == backdrop);
        if (runtime == null)
        {
            runtime = new RuntimeInlineBackdrop { root = pageRoot, backdrop = backdrop };
            activeInlineBackdrops.Add(runtime);
        }
        runtime.hideAt = hideAt;
    }

    private VisualElement GetOrCreateInlineBackdrop(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        string coverName = string.IsNullOrWhiteSpace(inlineTransitionCoverName) ? "page-transition-inline-background" : inlineTransitionCoverName;
        VisualElement backdrop = pageRoot.Q<VisualElement>(coverName);
        if (backdrop == null)
        {
            backdrop = new VisualElement { name = coverName };
            backdrop.pickingMode = PickingMode.Ignore;
            backdrop.AddToClassList("page-transition-background");
            backdrop.AddToClassList("page-transition-inline-background");
            pageRoot.Insert(0, backdrop);
        }

        backdrop.style.position = Position.Absolute;
        backdrop.style.left = 0f;
        backdrop.style.right = 0f;
        backdrop.style.top = 0f;
        backdrop.style.bottom = 0f;
        backdrop.style.width = Length.Percent(100f);
        backdrop.style.height = Length.Percent(100f);
        backdrop.style.backgroundColor = route.transitionBackgroundColor;
        backdrop.style.backgroundImage = route.transitionBackgroundSprite != null
            ? new StyleBackground(route.transitionBackgroundSprite)
            : StyleKeyword.None;
        backdrop.style.unityBackgroundScaleMode = route.transitionBackgroundScaleMode;
        backdrop.style.opacity = 1f;
        return backdrop;
    }

    private void UpdateInlineBackdrops()
    {
        float now = Time.unscaledTime;
        for (int i = activeInlineBackdrops.Count - 1; i >= 0; i--)
        {
            RuntimeInlineBackdrop runtime = activeInlineBackdrops[i];
            if (runtime == null || runtime.backdrop == null || runtime.root == null || runtime.backdrop.panel == null)
            {
                activeInlineBackdrops.RemoveAt(i);
                continue;
            }

            if (runtime.hideAt > 0f && now >= runtime.hideAt && activeTransitions.Count == 0 && activeCharacterTransitions.Count == 0)
            {
                runtime.backdrop.style.display = DisplayStyle.None;
                activeInlineBackdrops.RemoveAt(i);
            }
        }
    }

    private void ClearInlineBackdrops()
    {
        for (int i = activeInlineBackdrops.Count - 1; i >= 0; i--)
        {
            RuntimeInlineBackdrop runtime = activeInlineBackdrops[i];
            if (runtime?.backdrop != null)
                runtime.backdrop.style.display = DisplayStyle.None;
        }
        activeInlineBackdrops.Clear();
    }

}
