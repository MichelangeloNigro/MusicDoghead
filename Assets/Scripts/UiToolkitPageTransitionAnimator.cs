using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
#if UNITY_EDITOR
using UnityEditor;
#endif

[DisallowMultipleComponent]
public class UiToolkitPageTransitionAnimator : MonoBehaviour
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
    [Header("Binding")]
    [SerializeField] private PanelRenderer document;
    [SerializeField] private bool autoBindDocumentRoot = true;
    [SerializeField] private ArcadeUiPageTransitionProfile profile;
    [SerializeField] private string resourcesProfilePath = "UI/RhythmArcadePageTransitionProfile";

    [Header("Persistent Transition Background")]
    [Tooltip("Optional separate PanelRenderer used only for the opaque transition cover. If empty, one is created as a child at runtime.")]
    [SerializeField] private PanelRenderer transitionBackgroundRenderer;
    [SerializeField] private VisualTreeAsset transitionBackgroundTree;
    [SerializeField] private string transitionBackgroundTreeResourcePath = "UI/Screens/PageTransitionBackgroundScreen";
    [SerializeField] private int transitionBackgroundSortingOffset = -1;
    [SerializeField] private bool autoCreateTransitionBackgroundRenderer = true;
    [Tooltip("When enabled, transition routes always get an opaque cover even if an old profile asset has Use Transition Background unchecked or missing from serialization.")]
    [SerializeField] private bool alwaysUseTransitionBackground = true;
    [Tooltip("Also draws the opaque cover inside the active page PanelRenderer. This covers gameplay/UI that may render between the separate background panel and the main page panel.")]
    [SerializeField] private bool useInlineTransitionCover = true;
    [SerializeField] private string inlineTransitionCoverName = "page-transition-inline-background";
    [Tooltip("Always keep page characters outside page preset motion. Character motion is controlled by the Character Transition section of the route or by the per-page UI Designer profile.")]
    [SerializeField] private bool alwaysExcludeCharactersFromPageMotion = true;

    [Header("Fallbacks")]
    [Tooltip("Used only when a route has a preset but its seconds value is 0.")]
    [SerializeField, Min(0f)] private float defaultPresetSeconds = 0.22f;
    [SerializeField] private bool resetRootWhenTransitionEnds = true;
    [Tooltip("Delay enter transitions so PanelRenderer/UI Toolkit has time to apply the new UXML/USS transforms before base transforms are captured.")]
    [SerializeField, Min(0)] private int enterTransitionCaptureDelayFrames = 2;

    private VisualElement root;
    private VisualElement persistentBackgroundRoot;
    private VisualElement persistentBackgroundElement;
    private ArcadeUiPageTransitionProfile.PageTransitionRoute persistentBackgroundRoute;
    private float persistentBackgroundHideAt = -1f;
    private float persistentBackgroundSafetyHideAt = -1f;
    private bool persistentBackgroundWaitingForEnter;

    private readonly List<RuntimeTransition> activeTransitions = new List<RuntimeTransition>();
    private readonly List<RuntimeCharacterTransition> activeCharacterTransitions = new List<RuntimeCharacterTransition>();
    private readonly List<RuntimeInlineBackdrop> activeInlineBackdrops = new List<RuntimeInlineBackdrop>();
    private bool panelReloadCallbackRegistered;
    private bool transitionBackgroundReloadCallbackRegistered;

    private void Awake()
    {
        if (profile == null)
            profile = Resources.Load<ArcadeUiPageTransitionProfile>(resourcesProfilePath);
        if (transitionBackgroundTree == null)
            transitionBackgroundTree = Resources.Load<VisualTreeAsset>(transitionBackgroundTreeResourcePath);
    }

    private void OnEnable()
    {
        if (autoBindDocumentRoot && document == null)
            document = GetComponent<PanelRenderer>() ?? FindAnyObjectByType<PanelRenderer>();
        RegisterPanelRendererCallback();
    }

    private void OnDisable()
    {
        UnregisterPanelRendererCallback();
        UnregisterTransitionBackgroundCallback();
        ClearRuntimeTransitions();
    }

    private void OnDestroy()
    {
        UnregisterPanelRendererCallback();
        UnregisterTransitionBackgroundCallback();
    }

    private void Update()
    {
        for (int i = activeTransitions.Count - 1; i >= 0; i--)
        {
            RuntimeTransition transition = activeTransitions[i];
            if (transition == null || transition.pageRoot == null || transition.pageRoot.panel == null || transition.animatedElements.Count == 0)
            {
                activeTransitions.RemoveAt(i);
                continue;
            }

            float t = transition.duration <= 0f ? 1f : Mathf.Clamp01((Time.unscaledTime - transition.startedAt) / transition.duration);
            ApplyPresetFrame(transition, t);
            ApplySpriteFrame(transition, t);

            if (t >= 1f)
            {
                FinishTransition(transition);
                activeTransitions.RemoveAt(i);
            }
        }

        for (int i = activeCharacterTransitions.Count - 1; i >= 0; i--)
        {
            RuntimeCharacterTransition transition = activeCharacterTransitions[i];
            if (transition == null || transition.targetElement == null || transition.targetElement.panel == null)
            {
                activeCharacterTransitions.RemoveAt(i);
                continue;
            }

            float t = transition.duration <= 0f ? 1f : Mathf.Clamp01((Time.unscaledTime - transition.startedAt) / transition.duration);
            ApplyCharacterFrame(transition, t);

            if (t >= 1f)
            {
                FinishCharacterTransition(transition);
                activeCharacterTransitions.RemoveAt(i);
            }
        }

        UpdateInlineBackdrops();
        UpdatePersistentBackground();
    }

    public void Bind(VisualElement documentRoot)
    {
        root = documentRoot;
    }

    public float PlayPageExit(VisualElement pageRoot, string fromPage, string toPage)
    {
        ArcadeUiPageTransitionProfile.PageTransitionRoute route = GetRoute(fromPage, toPage);
        VisualElement actualPageRoot = ResolvePageRoot(pageRoot, fromPage);

        ShowInlineBackdrop(actualPageRoot, route, false, 0f);
        float pageDuration = BeginTransition(actualPageRoot, route, false);
        float characterDuration = BeginCharacterTransition(actualPageRoot, route, false);
        float coverDuration = Mathf.Max(pageDuration, characterDuration);
        BeginBackdrop(route, coverDuration, false, toPage);
        ShowInlineBackdrop(actualPageRoot, route, false, coverDuration);

        float wait = 0f;
        if (route != null && route.waitForExit)
            wait = Mathf.Max(wait, pageDuration);
        if (route != null && route.useCharacterTransition && route.waitForCharacterExit)
            wait = Mathf.Max(wait, characterDuration);
        return wait;
    }

    public float PlayPageEnter(VisualElement pageRoot, string fromPage, string toPage)
    {
        ArcadeUiPageTransitionProfile.PageTransitionRoute route = GetRoute(fromPage, toPage);
        VisualElement actualPageRoot = ResolvePageRoot(pageRoot, toPage);

        // IMPORTANT: for enter transitions the new PanelRenderer tree may exist,
        // but USS/layout transforms on children such as connector lines are not
        // always resolved yet. Estimate the duration now, but start the actual
        // transition a couple of frames later so CaptureBaseTransforms() stores
        // the real rotations/positions.
        float pageDuration = GetPotentialPageTransitionDuration(actualPageRoot, route, true);
        float characterDuration = ResolveCharacterDuration(route, true);
        float enterDelaySeconds = enterTransitionCaptureDelayFrames > 0 ? Mathf.Max(0.02f, enterTransitionCaptureDelayFrames * Time.unscaledDeltaTime) : 0f;
        float coverDuration = Mathf.Max(pageDuration, characterDuration) + enterDelaySeconds;

        bool delayEnterTransition = enterTransitionCaptureDelayFrames > 0 && isActiveAndEnabled;
        List<VisualElement> hiddenEnterElements = null;
        if (delayEnterTransition)
        {
            // Hide only the page content that will be animated, not the whole screen root.
            // This keeps the inline opaque cover visible while UI Toolkit resolves layout.
            hiddenEnterElements = HideEnterContentUntilTransitionStarts(actualPageRoot, route);
        }

        ShowInlineBackdrop(actualPageRoot, route, true, 0f);
        BeginBackdrop(route, coverDuration, true, toPage);
        ShowInlineBackdrop(actualPageRoot, route, true, coverDuration);

        if (delayEnterTransition)
        {
            StartCoroutine(BeginEnterTransitionAfterLayout(actualPageRoot, route, toPage, hiddenEnterElements));
        }
        else
        {
            pageDuration = BeginTransition(actualPageRoot, route, true);
            characterDuration = BeginCharacterTransition(actualPageRoot, route, true);
            enterDelaySeconds = 0f;
        }

        float wait = 0f;
        if (route != null && route.waitForEnter)
            wait = Mathf.Max(wait, pageDuration + enterDelaySeconds);
        if (route != null && route.useCharacterTransition && route.waitForCharacterEnter)
            wait = Mathf.Max(wait, characterDuration + enterDelaySeconds);
        return wait;
    }

    private IEnumerator BeginEnterTransitionAfterLayout(
        VisualElement initialPageRoot,
        ArcadeUiPageTransitionProfile.PageTransitionRoute route,
        string toPage,
        List<VisualElement> initiallyHiddenElements)
    {
        int framesToWait = Mathf.Max(0, enterTransitionCaptureDelayFrames);
        for (int i = 0; i < framesToWait; i++)
            yield return null;

        // Re-resolve from the currently bound document root, because PanelRenderer
        // may have reloaded the tree after PlayPageEnter() was called.
        VisualElement pageRoot = ResolvePageRoot(root ?? initialPageRoot, toPage);
        if (pageRoot == null)
            pageRoot = ResolvePageRoot(initialPageRoot, toPage);

        if (pageRoot == null || pageRoot.panel == null)
        {
            RevealElements(initiallyHiddenElements);
            yield break;
        }

        pageRoot.MarkDirtyRepaint();

        // Start the enter transition while the animated content is still hidden.
        // BeginTransition applies t=0 immediately; then we reveal the content in
        // that same frame, so the user sees the first transition frame, not the
        // final layout followed by a jump.
        float pageDuration = BeginTransition(pageRoot, route, true);
        BeginCharacterTransition(pageRoot, route, true);

        if (pageDuration <= 0f)
            RevealElements(initiallyHiddenElements);
        else
            RevealElements(initiallyHiddenElements);
    }

    private List<VisualElement> HideEnterContentUntilTransitionStarts(VisualElement pageRoot, ArcadeUiPageTransitionProfile.PageTransitionRoute route)
    {
        List<VisualElement> elements = FindAnimatedPageElements(pageRoot, route);
        for (int i = 0; i < elements.Count; i++)
        {
            VisualElement element = elements[i];
            if (element == null)
                continue;
            element.style.visibility = Visibility.Hidden;
        }
        return elements;
    }

    private static void RevealElements(List<VisualElement> elements)
    {
        if (elements == null)
            return;

        for (int i = 0; i < elements.Count; i++)
        {
            VisualElement element = elements[i];
            if (element == null)
                continue;
            element.style.visibility = Visibility.Visible;
        }
    }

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

    public float GetPageExitDuration(string fromPage, string toPage)
    {
        ArcadeUiPageTransitionProfile.PageTransitionRoute route = GetRoute(fromPage, toPage);
        if (route == null)
            return 0f;

        float duration = 0f;
        if (route.waitForExit)
            duration = Mathf.Max(duration, ResolveDuration(route, false));
        if (route.useCharacterTransition && route.waitForCharacterExit)
            duration = Mathf.Max(duration, ResolveCharacterDuration(route, false));
        return duration;
    }

    public float GetPageEnterDuration(string fromPage, string toPage)
    {
        ArcadeUiPageTransitionProfile.PageTransitionRoute route = GetRoute(fromPage, toPage);
        if (route == null)
            return 0f;

        float duration = 0f;
        if (route.waitForEnter)
            duration = Mathf.Max(duration, ResolveDuration(route, true));
        if (route.useCharacterTransition && route.waitForCharacterEnter)
            duration = Mathf.Max(duration, ResolveCharacterDuration(route, true));
        return duration;
    }

    public void HideTransitionBackgroundNow()
    {
        persistentBackgroundWaitingForEnter = false;
        persistentBackgroundHideAt = -1f;
        persistentBackgroundSafetyHideAt = -1f;
        if (transitionBackgroundRenderer != null)
            transitionBackgroundRenderer.enabled = false;
    }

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

    private void RegisterPanelRendererCallback()
    {
        if (!autoBindDocumentRoot || panelReloadCallbackRegistered || document == null)
            return;
        document.RegisterUIReloadCallback(HandlePanelReload);
        panelReloadCallbackRegistered = true;
    }

    private void UnregisterPanelRendererCallback()
    {
        if (panelReloadCallbackRegistered && document != null)
            document.UnregisterUIReloadCallback(HandlePanelReload);
        panelReloadCallbackRegistered = false;
    }

    private void HandlePanelReload(PanelRenderer renderer, VisualElement rendererRoot)
    {
        if (renderer == document && rendererRoot != null)
            Bind(rendererRoot);
    }

    private static void AddClassToElements(List<VisualElement> elements, string className)
    {
        if (string.IsNullOrWhiteSpace(className) || elements == null)
            return;
        for (int i = 0; i < elements.Count; i++)
            elements[i]?.AddToClassList(className);
    }

    private static void RemoveClassFromElements(List<VisualElement> elements, string className)
    {
        if (string.IsNullOrWhiteSpace(className) || elements == null)
            return;
        for (int i = 0; i < elements.Count; i++)
            elements[i]?.RemoveFromClassList(className);
    }

    private static Sprite[] CombineFrames(Sprite[] first, Sprite[] second)
    {
        bool hasFirst = HasFrames(first);
        bool hasSecond = HasFrames(second);
        if (!hasFirst && !hasSecond)
            return null;
        if (!hasFirst)
            return second;
        if (!hasSecond)
            return first;

        Sprite[] combined = new Sprite[first.Length + second.Length];
        Array.Copy(first, 0, combined, 0, first.Length);
        Array.Copy(second, 0, combined, first.Length, second.Length);
        return combined;
    }

    private static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    private static bool HasFrames(Sprite[] frames)
    {
        return frames != null && frames.Length > 0;
    }

#if UNITY_EDITOR
    public static Sprite[] ExtractSpritesFromClip(AnimationClip clip)
    {
        if (clip == null)
            return null;

        List<Sprite> sprites = new List<Sprite>();
        EditorCurveBinding[] bindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
        foreach (EditorCurveBinding binding in bindings)
        {
            if (!binding.propertyName.Contains("Sprite") && binding.propertyName != "m_Sprite")
                continue;

            ObjectReferenceKeyframe[] frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            if (frames == null)
                continue;

            for (int i = 0; i < frames.Length; i++)
            {
                Sprite sprite = frames[i].value as Sprite;
                if (sprite != null)
                    sprites.Add(sprite);
            }
        }

        return sprites.Count == 0 ? null : sprites.ToArray();
    }
#endif
}
