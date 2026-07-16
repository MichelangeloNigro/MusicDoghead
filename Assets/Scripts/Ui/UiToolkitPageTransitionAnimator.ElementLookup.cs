using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Page root, character element, animated element, and overlay lookup helpers.

public partial class UiToolkitPageTransitionAnimator
{
    private VisualElement ResolvePageRoot(VisualElement documentOrPageRoot, string screenName)
    {
        if (documentOrPageRoot == null)
            return null;

        if (!string.IsNullOrWhiteSpace(screenName))
        {
            VisualElement named = documentOrPageRoot.Q<VisualElement>(screenName);
            if (named != null)
                return named;
        }

        if (LooksLikeScreenRoot(documentOrPageRoot))
            return documentOrPageRoot;

        for (int i = 0; i < documentOrPageRoot.childCount; i++)
        {
            VisualElement child = documentOrPageRoot[i];
            if (LooksLikeScreenRoot(child))
                return child;
        }

        return documentOrPageRoot;
    }

    private static bool LooksLikeScreenRoot(VisualElement element)
    {
        if (element == null)
            return false;

        string name = element.name ?? string.Empty;
        return name.EndsWith("-screen", StringComparison.OrdinalIgnoreCase) ||
               element.ClassListContains("screen") ||
               element.ClassListContains("page-root") ||
               element.ClassListContains("vribon-screen");
    }

    private ArcadeUiPageTransitionProfile.PageTransitionRoute GetRoute(string fromPage, string toPage)
    {
        return profile == null ? null : profile.FindBestRoute(fromPage, toPage);
    }

    private VisualElement FindCharacterElement(VisualElement pageRoot, string configuredName)
    {
        if (pageRoot == null)
            return null;

        if (!string.IsNullOrWhiteSpace(configuredName) &&
            !string.Equals(configuredName, "AUTO", StringComparison.OrdinalIgnoreCase) &&
            configuredName != "*")
        {
            VisualElement named = pageRoot.Q<VisualElement>(configuredName.Trim());
            if (named != null)
                return named;
        }

        VisualElement auto = pageRoot.Q<VisualElement>(className: "page-menu-character-sprite");
        if (auto != null)
            return auto;

        auto = pageRoot.Q<VisualElement>(className: "menu-character-sprite");
        if (auto != null)
            return auto;

        return pageRoot.Q<VisualElement>(className: "menu-character-image");
    }

    private List<VisualElement> FindAnimatedPageElements(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        List<VisualElement> result = new List<VisualElement>();
        if (pageRoot == null)
            return result;

        bool excludeCharacters = alwaysExcludeCharactersFromPageMotion || route == null || route.excludeCharacterFromPageMotion;

        if (route != null && !string.IsNullOrWhiteSpace(route.pageContentElementName))
        {
            string name = route.pageContentElementName.Trim();
            VisualElement named = pageRoot.Q<VisualElement>(name);
            if (named == null)
                named = pageRoot.Q<VisualElement>(className: name);

            if (named != null)
            {
                if (!excludeCharacters || !IsCharacterElementOrContainer(named))
                {
                    result.Add(named);
                    return result;
                }

                AddNonCharacterMotionChildren(named, result);
                if (result.Count > 0)
                    return result;
            }
        }

        if (!excludeCharacters)
        {
            result.Add(pageRoot);
            return result;
        }

        AddNonCharacterMotionChildren(pageRoot, result);
        return result;
    }

    private static void AddNonCharacterMotionChildren(VisualElement parent, List<VisualElement> result)
    {
        if (parent == null || result == null)
            return;

        for (int i = 0; i < parent.childCount; i++)
        {
            VisualElement child = parent[i];
            if (child == null || IsTransitionInternalElement(child) || IsCharacterElementOrContainer(child))
                continue;
            result.Add(child);
        }
    }

    private static bool IsTransitionInternalElement(VisualElement element)
    {
        if (element == null)
            return true;

        string name = element.name ?? string.Empty;
        if (name.Contains("page-transition-background") || name.Contains("page-transition-overlay") || name.Contains("page-transition-character-layer"))
            return true;
        return element.ClassListContains("page-transition-background") || element.ClassListContains("page-transition-frame-layer") || element.ClassListContains("page-transition-character-layer");
    }

    private static bool IsCharacterElementOrContainer(VisualElement element)
    {
        if (element == null)
            return false;

        string name = element.name ?? string.Empty;
        if (name.IndexOf("character", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        if (LooksLikeScreenRoot(element))
            return false;

        return element.ClassListContains("character") ||
               element.ClassListContains("character-stage") ||
               element.ClassListContains("menu-character-slot") ||
               element.ClassListContains("menu-character-sprite") ||
               element.ClassListContains("menu-character-image") ||
               element.ClassListContains("page-menu-character-slot") ||
               element.ClassListContains("page-menu-character-sprite");
    }

    private VisualElement FindCharacterContainer(VisualElement pageRoot)
    {
        if (pageRoot == null)
            return null;

        VisualElement character = pageRoot.Q<VisualElement>(className: "page-menu-character-slot") ??
                                  pageRoot.Q<VisualElement>(className: "menu-character-slot") ??
                                  pageRoot.Q<VisualElement>(className: "character-stage") ??
                                  pageRoot.Q<VisualElement>("clear-character-sprite") ??
                                  pageRoot.Q<VisualElement>("gameover-character-sprite") ??
                                  pageRoot.Q<VisualElement>("result-character") ??
                                  pageRoot.Q<VisualElement>("leaderboard-character-slot");
        return character;
    }

    private VisualElement GetOrCreateOverlay(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route, out bool created)
    {
        created = false;
        string overlayName = string.IsNullOrWhiteSpace(route.overlayElementName) ? "page-transition-overlay" : route.overlayElementName;
        VisualElement overlay = pageRoot.Q<VisualElement>(overlayName);
        if (overlay == null)
        {
            overlay = new VisualElement { name = overlayName };
            overlay.pickingMode = PickingMode.Ignore;
            overlay.AddToClassList("page-transition-frame-layer");
            pageRoot.Add(overlay);
            created = true;
        }

        overlay.style.position = Position.Absolute;
        overlay.style.left = 0f;
        overlay.style.right = 0f;
        overlay.style.top = 0f;
        overlay.style.bottom = 0f;
        overlay.style.width = Length.Percent(100f);
        overlay.style.height = Length.Percent(100f);
        overlay.style.opacity = 1f;

        VisualElement characterContainer = route.excludeCharacterFromPageMotion ? FindCharacterContainer(pageRoot) : null;
        if (characterContainer != null && characterContainer.parent == pageRoot)
            overlay.PlaceBehind(characterContainer);
        else
            overlay.BringToFront();

        return overlay;
    }

    private VisualElement GetOrCreateCharacterOverlay(VisualElement characterElement, ArcadeUiPageTransitionProfile.PageTransitionRoute route, out bool created)
    {
        created = false;
        string overlayName = string.IsNullOrWhiteSpace(route.characterOverlayElementName) ? "page-transition-character-layer" : route.characterOverlayElementName;
        VisualElement overlay = characterElement.Q<VisualElement>(overlayName);
        if (overlay == null)
        {
            overlay = new VisualElement { name = overlayName };
            overlay.pickingMode = PickingMode.Ignore;
            overlay.AddToClassList("page-transition-character-layer");
            characterElement.Add(overlay);
            created = true;
        }

        overlay.style.position = Position.Absolute;
        overlay.style.left = 0f;
        overlay.style.right = 0f;
        overlay.style.top = 0f;
        overlay.style.bottom = 0f;
        overlay.style.width = Length.Percent(100f);
        overlay.style.height = Length.Percent(100f);
        overlay.style.opacity = 1f;
        overlay.BringToFront();
        return overlay;
    }

}
