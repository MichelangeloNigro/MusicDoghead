using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Main Unity component: serialized fields, lifecycle, public facade, and PanelRenderer binding.

[DisallowMultipleComponent]
public partial class UiToolkitPageTransitionAnimator : MonoBehaviour
{
    private const string DefaultPersistentCharacterResourcePath = "UI/Screens/PersistentCharacterScreen";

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

    [Header("Persistent Page Character")]
    [Tooltip("Separate PanelRenderer that keeps the character alive while page UXML is replaced. Created automatically when empty.")]
    [SerializeField] private PanelRenderer persistentCharacterRenderer;

    [SerializeField] private VisualTreeAsset persistentCharacterTree;

    [SerializeField] private string persistentCharacterTreeResourcePath = "UI/Screens/PersistentCharacterScreen";

    [SerializeField] private int persistentCharacterSortingOffset = 1;

    [Header("Fallbacks")]
    [Tooltip("Used only when a route has a preset but its seconds value is 0.")]
    [SerializeField, Min(0f)] private float defaultPresetSeconds = 0.22f;

    [SerializeField] private bool resetRootWhenTransitionEnds = true;

    private VisualElement root;

    private VisualElement persistentBackgroundRoot;

    private VisualElement persistentBackgroundElement;

    private ArcadeUiPageTransitionProfile.PageTransitionRoute persistentBackgroundRoute;

    private float persistentBackgroundHideAt = -1f;

    private float persistentBackgroundSafetyHideAt = -1f;

    private bool persistentBackgroundWaitingForEnter;

    private VisualElement persistentCharacterRoot;

    private VisualElement persistentCharacterElement;

    private ArcadeUiPageTransitionProfile.PageCharacterAnimation currentCharacterPage;

    private string currentCharacterPageName = string.Empty;

    private Sprite[] persistentCharacterFrames;

    private float persistentCharacterAnimationStartedAt;

    private float persistentCharacterFramesPerSecond = 8f;

    private int persistentCharacterLastFrame = int.MinValue;

    private bool persistentCharacterReturnToIdle = true;

    private SpriteRenderer runtimeCharacterSpriteSource;

    private bool useRuntimeCharacterSpriteSource;

    private bool persistentCharacterPlayingTransientFrames;

    private readonly List<RuntimeTransition> activeTransitions = new List<RuntimeTransition>();

    private readonly List<RuntimeCharacterTransition> activeCharacterTransitions = new List<RuntimeCharacterTransition>();

    private readonly List<RuntimeInlineBackdrop> activeInlineBackdrops = new List<RuntimeInlineBackdrop>();

    private bool panelReloadCallbackRegistered;

    private bool transitionBackgroundReloadCallbackRegistered;

    private bool persistentCharacterReloadCallbackRegistered;

    private void Awake()
    {
        if (profile == null)
            profile = Resources.Load<ArcadeUiPageTransitionProfile>(resourcesProfilePath);
        if (transitionBackgroundTree == null)
            transitionBackgroundTree = Resources.Load<VisualTreeAsset>(transitionBackgroundTreeResourcePath);
        if (persistentCharacterTree == null)
            persistentCharacterTree = Resources.Load<VisualTreeAsset>(string.IsNullOrWhiteSpace(persistentCharacterTreeResourcePath) ? DefaultPersistentCharacterResourcePath : persistentCharacterTreeResourcePath);
    }

    private void OnEnable()
    {
        if (autoBindDocumentRoot && document == null)
            document = GetComponent<PanelRenderer>() ?? FindAnyObjectByType<PanelRenderer>();
        RegisterPanelRendererCallback();
        EnsurePersistentCharacterRenderer();
    }

    private void OnDisable()
    {
        UnregisterPanelRendererCallback();
        UnregisterTransitionBackgroundCallback();
        UnregisterPersistentCharacterCallback();
        ClearRuntimeTransitions();
    }

    private void OnDestroy()
    {
        UnregisterPanelRendererCallback();
        UnregisterTransitionBackgroundCallback();
        UnregisterPersistentCharacterCallback();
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
        UpdatePersistentCharacter();
    }

    public void Bind(VisualElement documentRoot)
    {
        root = documentRoot;
        EnsurePersistentCharacterRenderer();
    }

    /// <summary>
    /// Mirrors an Animator-driven SpriteRenderer into the persistent UI character.
    /// Page enter/exit frames still take priority and return to this live source afterward.
    /// </summary>
    public void SetRuntimeCharacterSpriteSource(SpriteRenderer source, bool enabled)
    {
        runtimeCharacterSpriteSource = source;
        useRuntimeCharacterSpriteSource = enabled && source != null;
        if (useRuntimeCharacterSpriteSource && !persistentCharacterPlayingTransientFrames)
            ApplyRuntimeCharacterSprite();
        else if (!useRuntimeCharacterSpriteSource)
            StartPersistentCharacterIdle();
    }

    public void PlayCharacterCycle() => PlayPersistentCharacterEvent(currentCharacterPage?.cycleFrames);

    public void PlayCharacterSubmit() => PlayPersistentCharacterEvent(currentCharacterPage?.submitFrames);

    public void PlayCharacterBack() => PlayPersistentCharacterEvent(currentCharacterPage?.backFrames);

    public void PlayCharacterInvalid() => PlayPersistentCharacterEvent(currentCharacterPage?.invalidFrames);

    public void PlayCharacterDetail() => PlayPersistentCharacterEvent(currentCharacterPage?.detailFrames);

    public float GetCharacterSubmitDuration() => GetPersistentCharacterEventDuration(currentCharacterPage?.submitFrames);

    public float GetCharacterBackDuration() => GetPersistentCharacterEventDuration(currentCharacterPage?.backFrames);

    public float PlayPageExit(VisualElement pageRoot, string fromPage, string toPage)
    {
        ArcadeUiPageTransitionProfile.PageTransitionRoute route = GetRoute(fromPage, toPage);
        VisualElement actualPageRoot = ResolvePageRoot(pageRoot, fromPage);

        ShowInlineBackdrop(actualPageRoot, route, false, 0f);
        float pageDuration = BeginTransition(actualPageRoot, route, false);
        float characterDuration = PlayPersistentCharacterExit(fromPage, route);
        float coverDuration = Mathf.Max(pageDuration, characterDuration);
        BeginBackdrop(route, coverDuration, false, toPage);
        ShowInlineBackdrop(actualPageRoot, route, false, coverDuration);

        float wait = 0f;
        if (route != null && route.waitForExit)
            wait = Mathf.Max(wait, pageDuration);
        // The persistent character's exit sequence must finish before its destination
        // enter sequence replaces it. Otherwise only the first exit frame is visible.
        wait = Mathf.Max(wait, characterDuration);
        return wait;
    }

    public float PlayPageEnter(VisualElement pageRoot, string fromPage, string toPage)
    {
        ArcadeUiPageTransitionProfile.PageTransitionRoute route = GetRoute(fromPage, toPage);
        VisualElement actualPageRoot = ResolvePageRoot(pageRoot, toPage);
        ShowInlineBackdrop(actualPageRoot, route, true, 0f);
        // Start at t=0 in the same callback that receives the new UXML root. Delaying
        // this by frames allowed the final layout to render once before the entrance.
        float pageDuration = BeginTransition(actualPageRoot, route, true);
        float characterDuration = PlayPersistentCharacterEnter(toPage, route);
        float coverDuration = Mathf.Max(pageDuration, characterDuration);
        BeginBackdrop(route, coverDuration, true, toPage);
        ShowInlineBackdrop(actualPageRoot, route, true, coverDuration);

        float wait = 0f;
        if (route != null && route.waitForEnter)
            wait = Mathf.Max(wait, pageDuration);
        if (route != null && route.useCharacterTransition && route.waitForCharacterEnter)
            wait = Mathf.Max(wait, characterDuration);
        return wait;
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

}
