using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Persistent character overlay, page-specific character setup, and frame playback.

public partial class UiToolkitPageTransitionAnimator
{
    public string PersistentCharacterStatus
    {
        get
        {
            if (persistentCharacterRenderer == null) return "Renderer missing";
            if (persistentCharacterTree == null) return "PersistentCharacterScreen UXML missing";
            if (persistentCharacterRoot == null) return "Waiting for PanelRenderer root";
            if (persistentCharacterElement == null) return "UXML element persistent-page-character missing";
            if (currentCharacterPage == null) return "No configuration for " + (string.IsNullOrEmpty(currentCharacterPageName) ? "the current page" : currentCharacterPageName);
            if (!currentCharacterPage.visible) return "Visible is disabled";
            if (currentCharacterPage.stillSprite == null && !HasFrames(currentCharacterPage.idleFrames)) return "Assign a Still Sprite or Idle Frames";
            return "Ready: " + currentCharacterPage.page;
        }
    }

    public void RefreshPersistentCharacter()
    {
        EnsurePersistentCharacterRenderer();
        if (!string.IsNullOrEmpty(currentCharacterPageName))
            currentCharacterPage = profile?.FindPageCharacter(currentCharacterPageName);
        ApplyPersistentCharacterPageSettings();
        StartPersistentCharacterIdle();
        SetEmbeddedCharacterFallbackVisible(currentCharacterPage == null || persistentCharacterElement == null);
    }

    private void PlayPersistentCharacterEvent(Sprite[] frames)
    {
        if (!HasFrames(frames) || currentCharacterPage == null)
            return;
        StartPersistentCharacterAnimation(frames, currentCharacterPage.eventFramesPerSecond, true);
    }

    private float GetPersistentCharacterEventDuration(Sprite[] frames)
    {
        return HasFrames(frames) && currentCharacterPage != null
            ? frames.Length / Mathf.Max(1f, currentCharacterPage.eventFramesPerSecond)
            : 0f;
    }

    private float PlayPersistentCharacterExit(string fromPage, ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        ArcadeUiPageTransitionProfile.PageCharacterAnimation pageCharacter = profile?.FindPageCharacter(fromPage) ?? currentCharacterPage;
        Sprite[] frames = CombineFrames(pageCharacter?.pageExitFrames, route != null && route.useCharacterTransition
            ? CombineFrames(route.characterExitFrames, route.characterTransitionFrames)
            : null);
        float fps = route != null && route.useCharacterTransition && (HasFrames(route.characterExitFrames) || HasFrames(route.characterTransitionFrames))
            ? route.characterFramesPerSecond
            : pageCharacter != null ? pageCharacter.eventFramesPerSecond : 12f;
        StartPersistentCharacterAnimation(frames, fps, false);
        return HasFrames(frames) ? frames.Length / Mathf.Max(1f, fps) : 0f;
    }

    private float PlayPersistentCharacterEnter(string toPage, ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        currentCharacterPageName = toPage ?? string.Empty;
        currentCharacterPage = profile?.FindPageCharacter(toPage);
        ApplyPersistentCharacterPageSettings();
        SetEmbeddedCharacterFallbackVisible(currentCharacterPage == null || persistentCharacterElement == null);
        Sprite[] frames = CombineFrames(route != null && route.useCharacterTransition ? route.characterEnterFrames : null, currentCharacterPage?.pageEnterFrames);
        float fps = route != null && route.useCharacterTransition && HasFrames(route.characterEnterFrames)
            ? route.characterFramesPerSecond
            : currentCharacterPage != null ? currentCharacterPage.eventFramesPerSecond : 12f;
        StartPersistentCharacterAnimation(frames, fps, true);
        if (!HasFrames(frames))
            StartPersistentCharacterIdle();
        return HasFrames(frames) ? frames.Length / Mathf.Max(1f, fps) : 0f;
    }

    private float ResolvePersistentCharacterEnterDuration(string toPage, ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        ArcadeUiPageTransitionProfile.PageCharacterAnimation pageCharacter = profile?.FindPageCharacter(toPage);
        int count = (route != null && route.useCharacterTransition && HasFrames(route.characterEnterFrames) ? route.characterEnterFrames.Length : 0) +
                    (HasFrames(pageCharacter?.pageEnterFrames) ? pageCharacter.pageEnterFrames.Length : 0);
        float fps = route != null && route.useCharacterTransition && HasFrames(route.characterEnterFrames)
            ? route.characterFramesPerSecond
            : pageCharacter != null ? pageCharacter.eventFramesPerSecond : 12f;
        return count > 0 ? count / Mathf.Max(1f, fps) : 0f;
    }

    private void StartPersistentCharacterAnimation(Sprite[] frames, float framesPerSecond, bool returnToIdle)
    {
        if (!HasFrames(frames) || persistentCharacterElement == null)
            return;
        persistentCharacterFrames = frames;
        persistentCharacterFramesPerSecond = Mathf.Max(1f, framesPerSecond);
        persistentCharacterAnimationStartedAt = Time.unscaledTime;
        persistentCharacterLastFrame = int.MinValue;
        persistentCharacterReturnToIdle = returnToIdle;
        persistentCharacterPlayingTransientFrames = true;
        ApplyPersistentCharacterFrame(0);
    }

    private void StartPersistentCharacterIdle()
    {
        if (currentCharacterPage == null || persistentCharacterElement == null)
            return;
        persistentCharacterPlayingTransientFrames = false;
        if (useRuntimeCharacterSpriteSource && runtimeCharacterSpriteSource != null)
        {
            persistentCharacterFrames = null;
            ApplyRuntimeCharacterSprite();
            return;
        }
        persistentCharacterFrames = HasFrames(currentCharacterPage.idleFrames) ? currentCharacterPage.idleFrames : null;
        persistentCharacterFramesPerSecond = Mathf.Max(1f, currentCharacterPage.idleFramesPerSecond);
        persistentCharacterAnimationStartedAt = Time.unscaledTime;
        persistentCharacterLastFrame = int.MinValue;
        persistentCharacterReturnToIdle = false;
        if (persistentCharacterFrames == null)
            persistentCharacterElement.style.backgroundImage = currentCharacterPage.stillSprite != null ? new StyleBackground(currentCharacterPage.stillSprite) : StyleKeyword.None;
        else
            ApplyPersistentCharacterFrame(0);
    }

    private void UpdatePersistentCharacter()
    {
        if (currentCharacterPage == null && !string.IsNullOrEmpty(currentCharacterPageName))
            currentCharacterPage = profile?.FindPageCharacter(currentCharacterPageName);
        ApplyPersistentCharacterPageSettings();
        if (useRuntimeCharacterSpriteSource && runtimeCharacterSpriteSource != null && !persistentCharacterPlayingTransientFrames)
        {
            ApplyRuntimeCharacterSprite();
            return;
        }
        if (persistentCharacterElement == null || currentCharacterPage == null || !HasFrames(persistentCharacterFrames))
        {
            if (persistentCharacterElement != null && currentCharacterPage != null && currentCharacterPage.stillSprite != null)
                persistentCharacterElement.style.backgroundImage = new StyleBackground(currentCharacterPage.stillSprite);
            return;
        }
        float elapsed = Mathf.Max(0f, Time.unscaledTime - persistentCharacterAnimationStartedAt);
        int rawFrame = Mathf.FloorToInt(elapsed * persistentCharacterFramesPerSecond);
        bool isIdle = ReferenceEquals(persistentCharacterFrames, currentCharacterPage.idleFrames);
        bool loop = isIdle && currentCharacterPage.loopIdle;
        if (!loop && rawFrame >= persistentCharacterFrames.Length)
        {
            if (persistentCharacterReturnToIdle)
                StartPersistentCharacterIdle();
            else
                ApplyPersistentCharacterFrame(persistentCharacterFrames.Length - 1);
            return;
        }
        int frame = loop ? rawFrame % persistentCharacterFrames.Length : Mathf.Clamp(rawFrame, 0, persistentCharacterFrames.Length - 1);
        ApplyPersistentCharacterFrame(frame);
    }

    private void ApplyRuntimeCharacterSprite()
    {
        if (persistentCharacterElement == null || runtimeCharacterSpriteSource == null)
            return;

        Sprite sprite = runtimeCharacterSpriteSource.sprite;
        persistentCharacterElement.style.backgroundImage = sprite != null
            ? new StyleBackground(sprite)
            : StyleKeyword.None;
        persistentCharacterElement.style.unityBackgroundImageTintColor = Color.white;
    }

    private void ApplyPersistentCharacterFrame(int frame)
    {
        if (persistentCharacterElement == null || !HasFrames(persistentCharacterFrames))
            return;
        frame = Mathf.Clamp(frame, 0, persistentCharacterFrames.Length - 1);
        if (frame == persistentCharacterLastFrame)
            return;
        persistentCharacterLastFrame = frame;
        Sprite sprite = persistentCharacterFrames[frame];
        persistentCharacterElement.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
    }

    private void EnsurePersistentCharacterRenderer()
    {
        if (persistentCharacterRenderer == null)
        {
            string hostName = gameObject.name + " Persistent Character Renderer";
            Transform parent = transform.parent;
            Transform existing = parent != null ? parent.Find(hostName) : null;
            GameObject host = existing != null ? existing.gameObject : GameObject.Find(hostName);
            if (host == null)
                host = new GameObject(hostName);
            // Keep an independent screen-space panel. Child PanelRenderers can be
            // interpreted as nested UI and fail to create a separate overlay root.
            host.transform.SetParent(parent, false);
            persistentCharacterRenderer = host.GetComponent<PanelRenderer>() ?? host.AddComponent<PanelRenderer>();
        }

        if (persistentCharacterRenderer == null)
            return;
        if (document != null)
        {
            persistentCharacterRenderer.panelSettings = document.panelSettings;
            persistentCharacterRenderer.sortingOrder = document.sortingOrder + persistentCharacterSortingOffset;
        }
        if (persistentCharacterTree == null)
            persistentCharacterTree = Resources.Load<VisualTreeAsset>(string.IsNullOrWhiteSpace(persistentCharacterTreeResourcePath) ? DefaultPersistentCharacterResourcePath : persistentCharacterTreeResourcePath);
        RegisterPersistentCharacterCallback();
        if (persistentCharacterTree != null && persistentCharacterRenderer.visualTreeAsset != persistentCharacterTree)
            persistentCharacterRenderer.visualTreeAsset = persistentCharacterTree;
        if (persistentCharacterRoot == null)
        {
            // PanelRenderer does not consistently invoke the reload callback when a
            // source asset is assigned while already enabled in Play Mode.
            persistentCharacterRenderer.enabled = false;
            persistentCharacterRenderer.enabled = true;
        }
        else
        {
            persistentCharacterRenderer.enabled = true;
        }
    }

    private void RegisterPersistentCharacterCallback()
    {
        if (persistentCharacterReloadCallbackRegistered || persistentCharacterRenderer == null)
            return;
        persistentCharacterRenderer.RegisterUIReloadCallback(HandlePersistentCharacterReload);
        persistentCharacterReloadCallbackRegistered = true;
    }

    private void UnregisterPersistentCharacterCallback()
    {
        if (persistentCharacterReloadCallbackRegistered && persistentCharacterRenderer != null)
            persistentCharacterRenderer.UnregisterUIReloadCallback(HandlePersistentCharacterReload);
        persistentCharacterReloadCallbackRegistered = false;
    }

    private void HandlePersistentCharacterReload(PanelRenderer renderer, VisualElement rendererRoot)
    {
        if (renderer != persistentCharacterRenderer || rendererRoot == null)
            return;
        persistentCharacterRoot = rendererRoot;
        PrepareTransparentOverlayRoot(rendererRoot);
        persistentCharacterElement = rendererRoot.Q<VisualElement>("persistent-page-character");
        ApplyPersistentCharacterPageSettings();
        StartPersistentCharacterIdle();
        SetEmbeddedCharacterFallbackVisible(currentCharacterPage == null);
    }

    private void ApplyPersistentCharacterPageSettings()
    {
        if (persistentCharacterElement == null)
            return;
        bool visible = currentCharacterPage != null && currentCharacterPage.visible;
        persistentCharacterElement.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (!visible)
            return;
        persistentCharacterElement.style.position = Position.Absolute;
        persistentCharacterElement.style.left = Length.Percent(currentCharacterPage.left);
        persistentCharacterElement.style.top = Length.Percent(currentCharacterPage.top);
        persistentCharacterElement.style.width = Length.Percent(currentCharacterPage.width);
        persistentCharacterElement.style.height = Length.Percent(currentCharacterPage.height);
        persistentCharacterElement.style.unityBackgroundScaleMode = currentCharacterPage.scaleMode;
    }

    private static void PrepareTransparentOverlayRoot(VisualElement element)
    {
        if (element == null)
            return;
        element.pickingMode = PickingMode.Ignore;
        element.style.position = Position.Absolute;
        element.style.left = 0f;
        element.style.right = 0f;
        element.style.top = 0f;
        element.style.bottom = 0f;
        element.style.width = Length.Percent(100f);
        element.style.height = Length.Percent(100f);
        element.style.backgroundColor = Color.clear;
    }

    private void SetEmbeddedCharacterFallbackVisible(bool visible)
    {
        if (root == null)
            return;
        root.Query<VisualElement>(className: "page-menu-character-slot").ForEach(x => x.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None);
        VisualElement clearCharacter = root.Q<VisualElement>("clear-character-sprite");
        VisualElement gameOverCharacter = root.Q<VisualElement>("gameover-character-sprite");
        VisualElement legacyResultCharacter = root.Q<VisualElement>("result-character");
        if (clearCharacter != null) clearCharacter.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (gameOverCharacter != null) gameOverCharacter.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (legacyResultCharacter != null) legacyResultCharacter.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }

}
