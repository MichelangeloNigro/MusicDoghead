using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Page transition startup, per-frame preset/sprite application, and cleanup.

public partial class UiToolkitPageTransitionAnimator
{
    private float GetPotentialPageTransitionDuration(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering)
    {
        if (pageRoot == null || route == null)
            return 0f;

        if (FindAnimatedPageElements(pageRoot, route).Count == 0)
            return 0f;

        ArcadeUiPageTransitionProfile.PageTransitionPreset preset = entering ? route.enterPreset : route.exitPreset;
        string customClass = entering ? route.customEnterClass : route.customExitClass;
        Sprite[] frames = GetFrames(route, entering);
        bool hasFrames = HasFrames(frames);
        bool hasPreset = preset != ArcadeUiPageTransitionProfile.PageTransitionPreset.None;
        bool hasClass = preset == ArcadeUiPageTransitionProfile.PageTransitionPreset.CustomClass && !string.IsNullOrWhiteSpace(customClass);

        if (!hasFrames && !hasPreset && !hasClass)
            return 0f;

        float duration = ResolveDuration(route, entering);
        if (duration <= 0f)
            duration = hasFrames ? frames.Length / Mathf.Max(1f, route.framesPerSecond) : defaultPresetSeconds;

        return Mathf.Max(0.01f, duration);
    }

    private float BeginTransition(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering)
    {
        if (pageRoot == null || route == null)
            return 0f;

        List<VisualElement> animatedElements = FindAnimatedPageElements(pageRoot, route);
        if (animatedElements.Count == 0)
            return 0f;

        ArcadeUiPageTransitionProfile.PageTransitionPreset preset = entering ? route.enterPreset : route.exitPreset;
        string customClass = entering ? route.customEnterClass : route.customExitClass;
        Sprite[] frames = GetFrames(route, entering);
        float duration = ResolveDuration(route, entering);
        bool hasFrames = HasFrames(frames);
        bool hasPreset = preset != ArcadeUiPageTransitionProfile.PageTransitionPreset.None;
        bool hasClass = preset == ArcadeUiPageTransitionProfile.PageTransitionPreset.CustomClass && !string.IsNullOrWhiteSpace(customClass);

        if (!hasFrames && !hasPreset && !hasClass)
            return 0f;

        if (duration <= 0f)
            duration = hasFrames ? frames.Length / Mathf.Max(1f, route.framesPerSecond) : defaultPresetSeconds;

        RuntimeTransition transition = new RuntimeTransition
        {
            pageRoot = pageRoot,
            route = route,
            preset = preset,
            entering = entering,
            customClass = customClass,
            startedAt = Time.unscaledTime,
            duration = Mathf.Max(0.01f, duration),
            frames = frames,
            framesPerSecond = Mathf.Max(1f, route.framesPerSecond)
        };
        transition.animatedElements.AddRange(animatedElements);
        CaptureBaseTransforms(transition);
        if (hasFrames)
            transition.overlay = GetOrCreateOverlay(pageRoot, route, out transition.removeOverlayWhenDone);

        if (hasClass)
            AddClassToElements(transition.animatedElements, customClass);

        ApplyPresetFrame(transition, 0f);
        ApplySpriteFrame(transition, 0f);
        activeTransitions.Add(transition);
        return transition.duration;
    }

    private float BeginCharacterTransition(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering)
    {
        if (pageRoot == null || route == null || !route.useCharacterTransition)
            return 0f;

        Sprite[] frames = GetCharacterFrames(route, entering);
        if (!HasFrames(frames))
            return 0f;

        VisualElement target = FindCharacterElement(pageRoot, entering ? route.enterCharacterElementName : route.exitCharacterElementName);
        if (target == null)
        {
            Debug.LogWarning("Page transition route " + route.fromPage + " -> " + route.toPage + " has character frames but no character element was found. Use AUTO or assign the page-specific character element name.", this);
            return 0f;
        }

        float fps = Mathf.Max(1f, route.characterFramesPerSecond);
        RuntimeCharacterTransition transition = new RuntimeCharacterTransition
        {
            targetElement = target,
            route = route,
            entering = entering,
            startedAt = Time.unscaledTime,
            duration = Mathf.Max(0.01f, frames.Length / fps),
            frames = frames,
            framesPerSecond = fps
        };

        transition.overlay = GetOrCreateCharacterOverlay(target, route, out transition.removeOverlayWhenDone);
        ApplyCharacterFrame(transition, 0f);
        activeCharacterTransitions.Add(transition);
        return transition.duration;
    }

    private float ResolveDuration(ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering)
    {
        if (route == null)
            return 0f;

        Sprite[] frames = GetFrames(route, entering);
        if (HasFrames(frames))
            return frames.Length / Mathf.Max(1f, route.framesPerSecond);

        ArcadeUiPageTransitionProfile.PageTransitionPreset preset = entering ? route.enterPreset : route.exitPreset;
        if (preset == ArcadeUiPageTransitionProfile.PageTransitionPreset.None)
            return 0f;

        float seconds = entering ? route.enterSeconds : route.exitSeconds;
        return seconds > 0f ? seconds : defaultPresetSeconds;
    }

    private float ResolveCharacterDuration(ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering)
    {
        if (route == null || !route.useCharacterTransition)
            return 0f;
        Sprite[] frames = GetCharacterFrames(route, entering);
        return HasFrames(frames) ? frames.Length / Mathf.Max(1f, route.characterFramesPerSecond) : 0f;
    }

    private Sprite[] GetFrames(ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering)
    {
        if (route == null)
            return null;

        Sprite[] frames = entering ? route.enterFrames : route.exitFrames;
    #if UNITY_EDITOR
        if (!HasFrames(frames))
            frames = ExtractSpritesFromClip(entering ? route.enterClip : route.exitClip);
    #endif
        return frames;
    }

    private Sprite[] GetCharacterFrames(ArcadeUiPageTransitionProfile.PageTransitionRoute route, bool entering)
    {
        if (route == null || !route.useCharacterTransition)
            return null;

        Sprite[] frames = entering
            ? route.characterEnterFrames
            : CombineFrames(route.characterExitFrames, route.characterTransitionFrames);
    #if UNITY_EDITOR
        if (!HasFrames(frames))
        {
            frames = entering
                ? ExtractSpritesFromClip(route.characterEnterClip)
                : CombineFrames(ExtractSpritesFromClip(route.characterExitClip), ExtractSpritesFromClip(route.characterTransitionClip));
        }
    #endif
        return frames;
    }

    private void ApplyPresetFrame(RuntimeTransition transition, float t)
    {
        if (transition == null || transition.pageRoot == null || transition.animatedElements.Count == 0)
            return;

        if (transition.pageRoot.panel == null)
            return;

        float width = Mathf.Max(1f, transition.pageRoot.layout.width);
        float height = Mathf.Max(1f, transition.pageRoot.layout.height);
        if (width <= 1f) width = 1280f;
        if (height <= 1f) height = 1024f;

        Vector3 pos = Vector3.zero;
        Vector3 scale = Vector3.one;
        Quaternion rotation = Quaternion.identity;
        float opacity = 1f;

        switch (transition.preset)
        {
            case ArcadeUiPageTransitionProfile.PageTransitionPreset.None:
            case ArcadeUiPageTransitionProfile.PageTransitionPreset.CustomClass:
                return;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.Fade:
                opacity = transition.entering ? Mathf.Lerp(0f, 1f, t) : Mathf.Lerp(1f, 0f, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.SwipeLeft:
                pos.x = transition.entering ? Mathf.Lerp(width, 0f, t) : Mathf.Lerp(0f, -width, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.SwipeRight:
                pos.x = transition.entering ? Mathf.Lerp(-width, 0f, t) : Mathf.Lerp(0f, width, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.SwipeUp:
                pos.y = transition.entering ? Mathf.Lerp(height, 0f, t) : Mathf.Lerp(0f, -height, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.SwipeDown:
                pos.y = transition.entering ? Mathf.Lerp(-height, 0f, t) : Mathf.Lerp(0f, height, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.PushLeft:
                pos.x = transition.entering ? Mathf.Lerp(width * 0.35f, 0f, t) : Mathf.Lerp(0f, -width * 0.35f, t);
                opacity = transition.entering ? Mathf.Lerp(0.35f, 1f, t) : Mathf.Lerp(1f, 0.35f, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.PushRight:
                pos.x = transition.entering ? Mathf.Lerp(-width * 0.35f, 0f, t) : Mathf.Lerp(0f, width * 0.35f, t);
                opacity = transition.entering ? Mathf.Lerp(0.35f, 1f, t) : Mathf.Lerp(1f, 0.35f, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.Zoom:
                float zoomStart = transition.entering ? 0.86f : 1f;
                float zoomEnd = transition.entering ? 1f : 1.12f;
                float zoom = Mathf.Lerp(zoomStart, zoomEnd, t);
                scale = new Vector3(zoom, zoom, 1f);
                opacity = transition.entering ? Mathf.Lerp(0f, 1f, t) : Mathf.Lerp(1f, 0f, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.Pop:
                float pop = transition.entering
                    ? Mathf.LerpUnclamped(0.88f, 1f, EaseOutBack(t))
                    : Mathf.Lerp(1f, 0.82f, t);
                scale = new Vector3(pop, pop, 1f);
                opacity = transition.entering ? Mathf.Lerp(0.25f, 1f, t) : Mathf.Lerp(1f, 0f, t);
                break;

            case ArcadeUiPageTransitionProfile.PageTransitionPreset.Wobble:
                float direction = transition.entering ? 1f : -1f;
                pos.x = Mathf.Sin(t * Mathf.PI * 5f) * 12f * (1f - t) * direction;
                pos.y = Mathf.Cos(t * Mathf.PI * 3f) * 5f * (1f - t);
                rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * Mathf.PI * 6f) * 3.5f * (1f - t));
                opacity = transition.entering ? Mathf.Lerp(0.3f, 1f, t) : Mathf.Lerp(1f, 0.35f, t);
                break;
        }

        for (int i = 0; i < transition.animatedElements.Count; i++)
        {
            VisualElement element = transition.animatedElements[i];
            if (element == null || element.panel == null)
                continue;

            Vector3 basePosition = transition.basePositions.TryGetValue(element, out Vector3 savedPosition)
                ? savedPosition
                : Vector3.zero;

            Vector3 baseScale = transition.baseScales.TryGetValue(element, out Vector3 savedScale)
                ? savedScale
                : Vector3.one;

            Quaternion baseRotation = transition.baseRotations.TryGetValue(element, out Quaternion savedRotation)
                ? savedRotation
                : Quaternion.identity;

            float baseOpacity = transition.baseOpacities.TryGetValue(element, out float savedOpacity)
                ? savedOpacity
                : 1f;

            element.transform.position = basePosition + pos;
            element.transform.scale = new Vector3(
                baseScale.x * scale.x,
                baseScale.y * scale.y,
                baseScale.z * scale.z
            );
            element.transform.rotation = baseRotation * rotation;
            SafeSetOpacity(element, baseOpacity * opacity);
        }
    }

    private void ApplySpriteFrame(RuntimeTransition transition, float t)
    {
        if (transition == null || transition.overlay == null || !HasFrames(transition.frames))
            return;

        int frameIndex = Mathf.Clamp(Mathf.FloorToInt((Time.unscaledTime - transition.startedAt) * transition.framesPerSecond), 0, transition.frames.Length - 1);
        if (frameIndex == transition.lastFrame)
            return;

        transition.lastFrame = frameIndex;
        Sprite sprite = transition.frames[frameIndex];
        transition.overlay.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
        transition.overlay.style.unityBackgroundScaleMode = transition.route.frameScaleMode;
        transition.overlay.style.display = DisplayStyle.Flex;
    }

    private void ApplyCharacterFrame(RuntimeCharacterTransition transition, float t)
    {
        if (transition == null || transition.overlay == null || !HasFrames(transition.frames))
            return;

        int frameIndex = Mathf.Clamp(Mathf.FloorToInt((Time.unscaledTime - transition.startedAt) * transition.framesPerSecond), 0, transition.frames.Length - 1);
        if (frameIndex == transition.lastFrame)
            return;

        transition.lastFrame = frameIndex;
        Sprite sprite = transition.frames[frameIndex];
        transition.overlay.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
        transition.overlay.style.unityBackgroundScaleMode = transition.route.characterScaleMode;
        transition.overlay.style.display = DisplayStyle.Flex;
    }

    private void FinishTransition(RuntimeTransition transition)
    {
        if (transition == null)
            return;

        if (transition.preset == ArcadeUiPageTransitionProfile.PageTransitionPreset.CustomClass && !string.IsNullOrWhiteSpace(transition.customClass))
            RemoveClassFromElements(transition.animatedElements, transition.customClass);

        if (transition.overlay != null && transition.overlay.panel != null)
        {
            transition.overlay.style.backgroundImage = StyleKeyword.None;
            transition.overlay.style.display = DisplayStyle.None;
            if (transition.removeOverlayWhenDone)
                transition.overlay.RemoveFromHierarchy();
        }

        if (resetRootWhenTransitionEnds)
        {
            for (int i = 0; i < transition.animatedElements.Count; i++)
            {
                VisualElement element = transition.animatedElements[i];
                if (element == null)
                    continue;
                element.transform.position = transition.basePositions.TryGetValue(element, out Vector3 savedPosition)
     ? savedPosition
     : Vector3.zero;

                element.transform.scale = transition.baseScales.TryGetValue(element, out Vector3 savedScale)
                    ? savedScale
                    : Vector3.one;

                element.transform.rotation = transition.baseRotations.TryGetValue(element, out Quaternion savedRotation)
                    ? savedRotation
                    : Quaternion.identity;

                SafeSetOpacity(element, transition.baseOpacities.TryGetValue(element, out float savedOpacity)
                    ? savedOpacity
                    : 1f);
            }
        }
    }

    private void FinishCharacterTransition(RuntimeCharacterTransition transition)
    {
        if (transition == null || transition.overlay == null || transition.overlay.panel == null)
            return;

        transition.overlay.style.backgroundImage = StyleKeyword.None;
        transition.overlay.style.display = DisplayStyle.None;
        if (transition.removeOverlayWhenDone)
            transition.overlay.RemoveFromHierarchy();
    }

    private void ClearRuntimeTransitions()
    {
        for (int i = activeTransitions.Count - 1; i >= 0; i--)
            FinishTransition(activeTransitions[i]);
        activeTransitions.Clear();

        for (int i = activeCharacterTransitions.Count - 1; i >= 0; i--)
            FinishCharacterTransition(activeCharacterTransitions[i]);
        activeCharacterTransitions.Clear();

        ClearInlineBackdrops();
        HideTransitionBackgroundNow();
    }

}
