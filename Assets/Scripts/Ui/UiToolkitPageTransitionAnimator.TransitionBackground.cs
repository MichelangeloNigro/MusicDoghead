using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Persistent transition background PanelRenderer handling.

public partial class UiToolkitPageTransitionAnimator
{
    private bool ShouldUseTransitionBackground(ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        return route != null && (alwaysUseTransitionBackground || route.useTransitionBackground);
    }

    private void BeginBackdrop(ArcadeUiPageTransitionProfile.PageTransitionRoute route, float duration, bool entering, string toPage)
    {
        if (!ShouldUseTransitionBackground(route))
            return;

        if (!entering && duration <= 0f)
            return;

        bool isGoingToGameplayOrHidden = string.IsNullOrWhiteSpace(toPage);
        bool shouldHoldForEnter = !entering && route.keepTransitionBackgroundBetweenExitAndEnter && !isGoingToGameplayOrHidden;

        if (duration > 0f || entering || shouldHoldForEnter || persistentBackgroundWaitingForEnter)
            ShowPersistentBackground(route);

        if (entering)
        {
            persistentBackgroundWaitingForEnter = false;
            persistentBackgroundHideAt = Time.unscaledTime + Mathf.Max(0f, duration) + Mathf.Max(0f, route.transitionBackgroundHoldAfterEnter);
            persistentBackgroundSafetyHideAt = -1f;
            return;
        }

        if (shouldHoldForEnter)
        {
            persistentBackgroundWaitingForEnter = true;
            persistentBackgroundHideAt = -1f;
            persistentBackgroundSafetyHideAt = Time.unscaledTime + Mathf.Max(0.1f, duration + route.transitionBackgroundMaxWaitForEnter);
        }
        else
        {
            persistentBackgroundWaitingForEnter = false;
            persistentBackgroundHideAt = Time.unscaledTime + Mathf.Max(0.01f, duration) + Mathf.Max(0f, route.transitionBackgroundHoldAfterEnter);
            persistentBackgroundSafetyHideAt = -1f;
        }
    }

    private void ShowPersistentBackground(ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        if (route == null)
            return;

        persistentBackgroundRoute = route;
        EnsureTransitionBackgroundRenderer();
        if (transitionBackgroundRenderer == null)
            return;

        transitionBackgroundRenderer.sortingOrder = document != null ? document.sortingOrder + transitionBackgroundSortingOffset : 4999;
        transitionBackgroundRenderer.enabled = true;
        ApplyPersistentBackground(route);
    }

    private void UpdatePersistentBackground()
    {
        if (transitionBackgroundRenderer == null || !transitionBackgroundRenderer.enabled)
            return;

        float now = Time.unscaledTime;
        if (persistentBackgroundWaitingForEnter)
        {
            if (persistentBackgroundSafetyHideAt > 0f && now >= persistentBackgroundSafetyHideAt)
                HideTransitionBackgroundNow();
            return;
        }

        if (persistentBackgroundHideAt > 0f && now >= persistentBackgroundHideAt && activeTransitions.Count == 0 && activeCharacterTransitions.Count == 0)
        {
            ClearInlineBackdrops();
            HideTransitionBackgroundNow();
        }
    }

    private void EnsureTransitionBackgroundRenderer()
    {
        if (transitionBackgroundRenderer == null && autoCreateTransitionBackgroundRenderer)
        {
            Transform existing = transform.Find("PageTransitionBackgroundRenderer");
            GameObject host = existing != null ? existing.gameObject : new GameObject("PageTransitionBackgroundRenderer");
            host.transform.SetParent(transform, false);
            transitionBackgroundRenderer = host.GetComponent<PanelRenderer>() ?? host.AddComponent<PanelRenderer>();
        }

        if (transitionBackgroundRenderer == null)
            return;

        if (document != null)
            transitionBackgroundRenderer.panelSettings = document.panelSettings;
        if (transitionBackgroundTree == null)
            transitionBackgroundTree = Resources.Load<VisualTreeAsset>(transitionBackgroundTreeResourcePath);
        if (transitionBackgroundTree != null && transitionBackgroundRenderer.visualTreeAsset != transitionBackgroundTree)
            transitionBackgroundRenderer.visualTreeAsset = transitionBackgroundTree;

        RegisterTransitionBackgroundCallback();
    }

    private void RegisterTransitionBackgroundCallback()
    {
        if (transitionBackgroundReloadCallbackRegistered || transitionBackgroundRenderer == null)
            return;
        transitionBackgroundRenderer.RegisterUIReloadCallback(HandleTransitionBackgroundReload);
        transitionBackgroundReloadCallbackRegistered = true;
    }

    private void UnregisterTransitionBackgroundCallback()
    {
        if (transitionBackgroundReloadCallbackRegistered && transitionBackgroundRenderer != null)
            transitionBackgroundRenderer.UnregisterUIReloadCallback(HandleTransitionBackgroundReload);
        transitionBackgroundReloadCallbackRegistered = false;
    }

    private void HandleTransitionBackgroundReload(PanelRenderer renderer, VisualElement rendererRoot)
    {
        if (renderer != transitionBackgroundRenderer || rendererRoot == null)
            return;

        persistentBackgroundRoot = rendererRoot;
        PrepareBackgroundRoot(rendererRoot);
        persistentBackgroundElement = rendererRoot.Q<VisualElement>("page-transition-background") ?? rendererRoot;
        ApplyPersistentBackground(persistentBackgroundRoute);
    }

    private void ApplyPersistentBackground(ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        if (route == null || persistentBackgroundElement == null)
            return;

        PrepareBackgroundRoot(persistentBackgroundRoot ?? persistentBackgroundElement);
        persistentBackgroundElement.style.display = DisplayStyle.Flex;
        persistentBackgroundElement.style.backgroundColor = route.transitionBackgroundColor;
        persistentBackgroundElement.style.backgroundImage = route.transitionBackgroundSprite != null
            ? new StyleBackground(route.transitionBackgroundSprite)
            : StyleKeyword.None;
        persistentBackgroundElement.style.unityBackgroundScaleMode = route.transitionBackgroundScaleMode;
    }

    private static void PrepareBackgroundRoot(VisualElement element)
    {
        if (element == null)
            return;

        element.style.position = Position.Absolute;
        element.style.left = 0f;
        element.style.right = 0f;
        element.style.top = 0f;
        element.style.bottom = 0f;
        element.style.width = Length.Percent(100f);
        element.style.height = Length.Percent(100f);
        element.style.backgroundColor = Color.black;
        element.style.opacity = 1f;
        element.pickingMode = PickingMode.Ignore;
    }

}
