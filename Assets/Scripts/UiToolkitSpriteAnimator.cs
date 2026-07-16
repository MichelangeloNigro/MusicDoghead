using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;
#if UNITY_EDITOR
using UnityEditor;
#endif

[DisallowMultipleComponent]
public class UiToolkitSpriteAnimator : MonoBehaviour
{
    public enum UiEventKind { Cycle, Submit, Back, Invalid, Detail, PageEnter, PageExit, SharedTransition }

    [Serializable] public class StringEvent : UnityEvent<string> { }
    [Serializable] public class ScreenEvent : UnityEvent<string> { }

    private class RuntimeEntry
    {
        public ArcadeUiAnimationProfile.ElementAnimation config;
        public VisualElement element;
        public Sprite[] eventFrames;
        public float eventStartedAt;
        public float activeEventFramesPerSecond;
        public int lastFrame = int.MinValue;
        public string pulseClass;
        public float pulseUntil;
        public int phaseOffset;
    }

    private struct MotionClass
    {
        public string className;
        public ArcadeUiAnimationProfile.MotionPreset motion;
        public MotionClass(string className, ArcadeUiAnimationProfile.MotionPreset motion)
        {
            this.className = className;
            this.motion = motion;
        }
    }

    [Header("Binding")]
    [Tooltip("Optional PanelRenderer. RhythmArcadeFlow normally binds this animator after each screen reload.")]
    [SerializeField] private PanelRenderer document;
    [SerializeField] private bool autoBindDocumentRoot = true;
    [SerializeField] private ArcadeUiAnimationProfile profile;
    [SerializeField] private string resourcesProfilePath = "UI/RhythmArcadeUiAnimationProfile";

    [Header("Legacy Shared Menu Character")]
    [Tooltip("Legacy support only. Current v19 screens use page-specific character names such as main-menu-character-sprite and single-menu-character-sprite. Page-to-page character animation is handled by UiToolkitPageTransitionAnimator.")]
    [SerializeField] private string sharedMenuCharacterElementName = "shared-menu-character-sprite";
    [SerializeField] private bool triggerSharedCharacterOnPageTransitions = false;

    [Header("SFX")]
    [SerializeField] private AudioSource uiAudioSource;
    [SerializeField] private bool createAudioSourceIfMissing = true;
    [SerializeField] private AudioClip menuCycleClip;
    [SerializeField] private AudioClip menuSubmitClip;
    [SerializeField] private AudioClip menuBackClip;
    [SerializeField] private AudioClip menuPageClip;
    [SerializeField] private AudioClip menuInvalidClip;
    [SerializeField, Range(0f, 1f)] private float uiSfxVolume = 1f;

    [Header("Default Motion")]
    [SerializeField] private bool animateMotionClasses = true;
    [SerializeField] private float defaultAmplitude = 4f;
    [SerializeField] private float defaultScaleAmount = 0.02f;
    [SerializeField] private float defaultRotationDegrees = 2f;
    [SerializeField] private float defaultSpeed = 1.2f;

    [Header("Pulse / Navigation Durations")]
    [SerializeField] private bool usePulseClasses = true;
    [SerializeField, Min(0.01f)] private float pulseSeconds = 0.18f;
    [SerializeField, Min(0.01f)] private float pagePulseSeconds = 0.24f;
    [SerializeField, Min(0f)] private float minimumSubmitWaitSeconds = 0.08f;
    [SerializeField, Min(0f)] private float minimumPageExitWaitSeconds = 0.10f;

    [Header("Events")]
    public UnityEvent onMenuCycle;
    public UnityEvent onMenuSubmit;
    public UnityEvent onMenuBack;
    public UnityEvent onMenuInvalid;
    public UnityEvent onMenuPageChanged;
    public UnityEvent onMenuDetail;
    public StringEvent onFocusedElementChanged;
    public ScreenEvent onScreenChanged;

    private VisualElement root;
    private readonly List<RuntimeEntry> profileEntries = new List<RuntimeEntry>();
    private readonly List<RuntimeEntry> classMotionEntries = new List<RuntimeEntry>();
    private string focusedElementName;
    private float idleStartedAt;
    private bool panelReloadCallbackRegistered;

    private readonly MotionClass[] motionClasses =
    {
        new MotionClass("idle-target", ArcadeUiAnimationProfile.MotionPreset.Breathing),
        new MotionClass("motion-breathing", ArcadeUiAnimationProfile.MotionPreset.Breathing),
        new MotionClass("motion-bounce", ArcadeUiAnimationProfile.MotionPreset.Bouncing),
        new MotionClass("motion-bouncing", ArcadeUiAnimationProfile.MotionPreset.Bouncing),
        new MotionClass("motion-scale", ArcadeUiAnimationProfile.MotionPreset.Scaling),
        new MotionClass("motion-scaling", ArcadeUiAnimationProfile.MotionPreset.Scaling),
        new MotionClass("motion-jiggle", ArcadeUiAnimationProfile.MotionPreset.Jiggle),
        new MotionClass("motion-rotate", ArcadeUiAnimationProfile.MotionPreset.Rotate),
        new MotionClass("motion-floating", ArcadeUiAnimationProfile.MotionPreset.Floating),
        new MotionClass("motion-wobble", ArcadeUiAnimationProfile.MotionPreset.Wobble)
    };

    private void Awake()
    {
        if (profile == null)
            profile = Resources.Load<ArcadeUiAnimationProfile>(resourcesProfilePath);

        EnsureAudioSource();
        if (root != null)
            RebuildRuntimeEntries();
    }

    private void OnEnable()
    {
        idleStartedAt = Time.unscaledTime;
        if (autoBindDocumentRoot && document == null)
            document = GetComponent<PanelRenderer>() ?? FindAnyObjectByType<PanelRenderer>();
        RegisterPanelRendererCallback();
    }

    private void OnDisable()
    {
        UnregisterPanelRendererCallback();
    }

    private void OnDestroy()
    {
        UnregisterPanelRendererCallback();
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

    private void Update()
    {
        if (root == null)
            return;

        float time = Time.unscaledTime - idleStartedAt;
        for (int i = 0; i < classMotionEntries.Count; i++)
            ApplyMotion(classMotionEntries[i], time);
        for (int i = 0; i < profileEntries.Count; i++)
        {
            ApplyMotion(profileEntries[i], time);
            ApplySprite(profileEntries[i]);
            UpdatePulseClass(profileEntries[i]);
        }
    }

    public void Bind(VisualElement newRoot)
    {
        root = newRoot;
        RebuildRuntimeEntries();
    }

    public void RebuildRuntimeEntries()
    {
        profileEntries.Clear();
        classMotionEntries.Clear();
        if (root == null)
            return;

        if (profile != null && profile.elements != null)
        {
            for (int i = 0; i < profile.elements.Count; i++)
            {
                ArcadeUiAnimationProfile.ElementAnimation config = profile.elements[i];
                if (config == null || string.IsNullOrWhiteSpace(config.elementName))
                    continue;

                VisualElement element = root.Q<VisualElement>(config.elementName);
                if (element == null)
                    continue;

                element.style.unityBackgroundScaleMode = config.scaleMode;
                profileEntries.Add(new RuntimeEntry { config = config, element = element, phaseOffset = i * 11, activeEventFramesPerSecond = config.eventFramesPerSecond });
            }
        }

        if (!animateMotionClasses)
            return;

        int offset = 100;
        foreach (MotionClass motionClass in motionClasses)
        {
            root.Query<VisualElement>(className: motionClass.className).ForEach(element =>
            {
                if (HasProfileEntry(element))
                    return;

                ArcadeUiAnimationProfile.ElementAnimation tempConfig = new ArcadeUiAnimationProfile.ElementAnimation
                {
                    elementName = element.name,
                    motion = motionClass.motion,
                    amplitude = defaultAmplitude,
                    scaleAmount = defaultScaleAmount,
                    rotationDegrees = defaultRotationDegrees,
                    speed = defaultSpeed,
                    playMotion = true
                };
                classMotionEntries.Add(new RuntimeEntry { config = tempConfig, element = element, phaseOffset = offset++, activeEventFramesPerSecond = tempConfig.eventFramesPerSecond });
            });
        }
    }

    public void TriggerCycle(string elementName)
    {
        PlayClip(menuCycleClip);
        onMenuCycle?.Invoke();
        TriggerElementEvent(elementName, "entry-change", GetFrames(elementName, UiEventKind.Cycle, null, null, out float fps), pulseSeconds, fps);
        TriggerConfiguredPageEvent(UiEventKind.Cycle, "entry-change", elementName, null, null);
    }

    public void TriggerSubmit(string elementName)
    {
        PlayClip(menuSubmitClip);
        onMenuSubmit?.Invoke();
        TriggerElementEvent(elementName, "submit-pulse", GetFrames(elementName, UiEventKind.Submit, null, null, out float fps), pulseSeconds, fps);
        TriggerConfiguredPageEvent(UiEventKind.Submit, "submit-pulse", elementName, null, null);
    }

    public void TriggerBack(string elementName)
    {
        PlayClip(menuBackClip);
        onMenuBack?.Invoke();
        TriggerElementEvent(elementName, "back-pulse", GetFrames(elementName, UiEventKind.Back, null, null, out float fps), pulseSeconds, fps);
        TriggerConfiguredPageEvent(UiEventKind.Back, "back-pulse", elementName, null, null);
    }

    public void TriggerInvalid(string elementName)
    {
        PlayClip(menuInvalidClip);
        onMenuInvalid?.Invoke();
        TriggerElementEvent(elementName, "invalid-pulse", GetFrames(elementName, UiEventKind.Invalid, null, null, out float fps), pulseSeconds, fps);
        TriggerConfiguredPageEvent(UiEventKind.Invalid, "invalid-pulse", elementName, null, null);
    }

    public void TriggerDetail(string elementName)
    {
        onMenuDetail?.Invoke();
        TriggerElementEvent(elementName, "detail-refresh", GetFrames(elementName, UiEventKind.Detail, null, null, out float fps), pulseSeconds, fps);
        TriggerConfiguredPageEvent(UiEventKind.Detail, "detail-refresh", elementName, null, null);
    }

    public void TriggerAllPageEnter(string fromScreenName, string toScreenName)
    {
        TriggerConfiguredPageEvent(UiEventKind.PageEnter, "page-enter", null, fromScreenName, toScreenName);
    }

    public void TriggerAllPageExit(string fromScreenName, string toScreenName)
    {
        TriggerConfiguredPageEvent(UiEventKind.PageExit, "page-exit", null, fromScreenName, toScreenName);
    }

    public float GetAllPageExitDuration(string fromScreenName, string toScreenName)
    {
        float longest = 0f;
        for (int i = 0; i < profileEntries.Count; i++)
        {
            RuntimeEntry entry = profileEntries[i];
            if (entry?.config == null || entry.element == null || entry.element.panel == null)
                continue;
            Sprite[] frames = GetFrames(entry.config.elementName, UiEventKind.PageExit, fromScreenName, toScreenName, out float fps);
            if (HasFrames(frames))
                longest = Mathf.Max(longest, frames.Length / Mathf.Max(1f, fps));
        }
        return longest;
    }

    private void TriggerConfiguredPageEvent(UiEventKind kind, string className, string skipElementName, string fromScreenName, string toScreenName)
    {
        // A page event is broadcast to every configured element currently present in
        // the loaded UXML. Elements without frames for that event are left untouched.
        for (int i = 0; i < profileEntries.Count; i++)
        {
            RuntimeEntry entry = profileEntries[i];
            string name = entry?.config?.elementName;
            if (string.IsNullOrEmpty(name) || string.Equals(name, skipElementName, StringComparison.Ordinal) || entry.element == null || entry.element.panel == null)
                continue;
            Sprite[] frames = GetFrames(name, kind, fromScreenName, toScreenName, out float fps);
            if (HasFrames(frames))
                TriggerElementEvent(name, className, frames, kind == UiEventKind.PageEnter || kind == UiEventKind.PageExit ? pagePulseSeconds : pulseSeconds, fps);
        }
    }

    public void TriggerPage(string elementName, string screenName, bool playSound)
    {
        TriggerPageEnter(elementName, null, screenName, playSound);
    }

    public void TriggerPageEnter(string elementName, string screenName, bool playSound)
    {
        TriggerPageEnter(elementName, null, screenName, playSound);
    }

    public void TriggerPageEnter(string elementName, string fromScreenName, string toScreenName, bool playSound)
    {
        if (playSound)
            PlayClip(menuPageClip);
        onMenuPageChanged?.Invoke();
        onScreenChanged?.Invoke(toScreenName);
        TriggerElementEvent(elementName, "page-enter", GetFrames(elementName, UiEventKind.PageEnter, fromScreenName, toScreenName, out float fps), pagePulseSeconds, fps);
        if (triggerSharedCharacterOnPageTransitions)
            TriggerSharedCharacterPageEnter(fromScreenName, toScreenName);
    }

    public void TriggerPageExit(string elementName, string screenName, bool playSound)
    {
        TriggerPageExit(elementName, screenName, null, playSound);
    }

    public void TriggerPageExit(string elementName, string fromScreenName, string toScreenName, bool playSound)
    {
        if (playSound)
            PlayClip(menuPageClip);
        onMenuPageChanged?.Invoke();
        onScreenChanged?.Invoke(fromScreenName);
        TriggerElementEvent(elementName, "page-exit", GetFrames(elementName, UiEventKind.PageExit, fromScreenName, toScreenName, out float fps), pagePulseSeconds, fps);
        if (triggerSharedCharacterOnPageTransitions)
            TriggerSharedCharacterTransition(fromScreenName, toScreenName);
    }

    public void TriggerSharedCharacterTransition(string screenName)
    {
        TriggerSharedCharacterTransition(screenName, null);
    }

    public void TriggerSharedCharacterTransition(string fromScreenName, string toScreenName)
    {
        TriggerElementEvent(sharedMenuCharacterElementName, "shared-character-transition", GetFrames(sharedMenuCharacterElementName, UiEventKind.SharedTransition, fromScreenName, toScreenName, out float fps), pagePulseSeconds, fps);
    }

    public void NotifyPageChanged(string fromScreenName, string toScreenName, bool playSound)
    {
        if (playSound)
            PlayClip(menuPageClip);
        onMenuPageChanged?.Invoke();
        onScreenChanged?.Invoke(toScreenName);
    }

    public void TriggerSharedCharacterPageEnter(string screenName)
    {
        TriggerSharedCharacterPageEnter(null, screenName);
    }

    public void TriggerSharedCharacterPageEnter(string fromScreenName, string toScreenName)
    {
        TriggerElementEvent(sharedMenuCharacterElementName, "shared-character-page-enter", GetFrames(sharedMenuCharacterElementName, UiEventKind.PageEnter, fromScreenName, toScreenName, out float fps), pagePulseSeconds, fps);
    }

    public float GetSubmitDuration(string elementName) { return Mathf.Max(minimumSubmitWaitSeconds, GetEventDuration(elementName, UiEventKind.Submit, null, null, pulseSeconds), GetLongestConfiguredEventDuration(UiEventKind.Submit)); }
    public float GetBackDuration(string elementName) { return Mathf.Max(minimumSubmitWaitSeconds, GetEventDuration(elementName, UiEventKind.Back, null, null, pulseSeconds), GetLongestConfiguredEventDuration(UiEventKind.Back)); }
    public float GetCycleDuration(string elementName) { return GetEventDuration(elementName, UiEventKind.Cycle, null, null, pulseSeconds); }

    private float GetLongestConfiguredEventDuration(UiEventKind kind)
    {
        float longest = 0f;
        for (int i = 0; i < profileEntries.Count; i++)
        {
            RuntimeEntry entry = profileEntries[i];
            if (entry?.config == null || entry.element == null || entry.element.panel == null)
                continue;
            Sprite[] frames = GetFrames(entry.config.elementName, kind, null, null, out float fps);
            if (HasFrames(frames))
                longest = Mathf.Max(longest, frames.Length / Mathf.Max(1f, fps));
        }
        return longest;
    }
    public float GetPageExitDuration(string elementName) { return Mathf.Max(minimumPageExitWaitSeconds, GetEventDuration(elementName, UiEventKind.PageExit, null, null, pagePulseSeconds)); }
    public float GetPageExitDuration(string elementName, string fromScreenName, string toScreenName) { return Mathf.Max(minimumPageExitWaitSeconds, GetEventDuration(elementName, UiEventKind.PageExit, fromScreenName, toScreenName, pagePulseSeconds)); }
    public float GetPageEnterDuration(string elementName) { return GetEventDuration(elementName, UiEventKind.PageEnter, null, null, pagePulseSeconds); }
    public float GetPageEnterDuration(string elementName, string fromScreenName, string toScreenName) { return GetEventDuration(elementName, UiEventKind.PageEnter, fromScreenName, toScreenName, pagePulseSeconds); }
    public float GetSharedCharacterTransitionDuration() { return GetEventDuration(sharedMenuCharacterElementName, UiEventKind.SharedTransition, null, null, pagePulseSeconds); }
    public float GetSharedCharacterTransitionDuration(string fromScreenName, string toScreenName) { return GetEventDuration(sharedMenuCharacterElementName, UiEventKind.SharedTransition, fromScreenName, toScreenName, pagePulseSeconds); }

    public void PulseElementByName(string elementName)
    {
        TriggerElementEvent(elementName, "entry-change", null, pulseSeconds, 0f);
    }

    public void PulseElementByName(string elementName, string className)
    {
        TriggerElementEvent(elementName, className, null, pulseSeconds, 0f);
    }

    private Sprite[] GetFrames(string elementName, UiEventKind kind)
    {
        return GetFrames(elementName, kind, null, null, out _);
    }

    private Sprite[] GetFrames(string elementName, UiEventKind kind, string fromScreenName, string toScreenName, out float framesPerSecond)
    {
        framesPerSecond = 12f;
        RuntimeEntry entry = FindEntry(elementName);
        if (entry == null || entry.config == null)
            return null;

        ArcadeUiAnimationProfile.ElementAnimation c = entry.config;
        framesPerSecond = Mathf.Max(1f, c.eventFramesPerSecond);

        // Ordinary UXML elements are page-local. Their enter/exit behavior must not
        // depend on a route hidden elsewhere in the profile. Route-specific visuals
        // belong to UiToolkitPageTransitionAnimator.
        float routeFps = framesPerSecond;
        Sprite[] routeFrames = kind == UiEventKind.SharedTransition
            ? GetRouteFrames(c, kind, fromScreenName, toScreenName, out routeFps)
            : null;
        if (HasFrames(routeFrames))
        {
            framesPerSecond = routeFps;
            return routeFrames;
        }

        Sprite[] frames = null;
        switch (kind)
        {
            case UiEventKind.Cycle: frames = c.cycleFrames; break;
            case UiEventKind.Submit: frames = c.submitFrames; break;
            case UiEventKind.Back: frames = c.backFrames; break;
            case UiEventKind.Invalid: frames = c.invalidFrames; break;
            case UiEventKind.Detail: frames = c.detailFrames; break;
            case UiEventKind.PageEnter: frames = HasFrames(c.pageEnterFrames) ? c.pageEnterFrames : c.pageFrames; break;
            case UiEventKind.PageExit: frames = c.pageExitFrames; break;
            case UiEventKind.SharedTransition: frames = c.sharedTransitionFrames; break;
        }

#if UNITY_EDITOR
        if (!HasFrames(frames))
        {
            AnimationClip clip = GetClip(c, kind);
            frames = ExtractSpritesFromClip(clip);
        }
#endif
        return frames;
    }

    private Sprite[] GetRouteFrames(ArcadeUiAnimationProfile.ElementAnimation config, UiEventKind kind, string fromScreenName, string toScreenName, out float framesPerSecond)
    {
        framesPerSecond = config == null ? 12f : Mathf.Max(1f, config.eventFramesPerSecond);
        if (config == null || config.pageRoutes == null || config.pageRoutes.Count == 0)
            return null;
        if (kind != UiEventKind.PageEnter && kind != UiEventKind.PageExit && kind != UiEventKind.SharedTransition)
            return null;

        ArcadeUiAnimationProfile.PageRouteAnimation route = FindBestRoute(config.pageRoutes, fromScreenName, toScreenName);
        if (route == null)
            return null;

        framesPerSecond = Mathf.Max(1f, route.eventFramesPerSecond);
        Sprite[] frames = null;
        switch (kind)
        {
            case UiEventKind.PageEnter:
                frames = route.pageEnterFrames;
                break;
            case UiEventKind.PageExit:
                frames = route.pageExitFrames;
                break;
            case UiEventKind.SharedTransition:
                frames = CombineFrames(route.pageExitFrames, route.transitionFrames);
                break;
        }

#if UNITY_EDITOR
        if (!HasFrames(frames))
        {
            if (kind == UiEventKind.SharedTransition)
                frames = CombineFrames(ExtractSpritesFromClip(route.pageExitClip), ExtractSpritesFromClip(route.transitionClip));
            else
                frames = ExtractSpritesFromClip(GetRouteClip(route, kind));
        }
#endif
        return frames;
    }

    private ArcadeUiAnimationProfile.PageRouteAnimation FindBestRoute(List<ArcadeUiAnimationProfile.PageRouteAnimation> routes, string fromScreenName, string toScreenName)
    {
        ArcadeUiAnimationProfile.PageRouteAnimation best = null;
        int bestScore = -1;
        for (int i = 0; i < routes.Count; i++)
        {
            ArcadeUiAnimationProfile.PageRouteAnimation route = routes[i];
            if (route == null)
                continue;

            int fromScore = MatchPage(route.startPage, fromScreenName);
            int toScore = MatchPage(route.endPage, toScreenName);
            if (fromScore < 0 || toScore < 0)
                continue;

            int score = fromScore + toScore;
            if (score > bestScore)
            {
                best = route;
                bestScore = score;
            }
        }
        return best;
    }

    private static int MatchPage(string pattern, string actual)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.Equals(pattern, "ANY", StringComparison.OrdinalIgnoreCase) || pattern == "*")
            return 0;
        if (string.IsNullOrWhiteSpace(actual))
            return -1;
        if (string.Equals(NormalizePage(pattern), NormalizePage(actual), StringComparison.OrdinalIgnoreCase))
            return 10;
        return -1;
    }

    private static string NormalizePage(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().Replace("_", "-").Replace(" ", "-").ToLowerInvariant();
    }

    private float GetEventDuration(string elementName, UiEventKind kind, string fromScreenName, string toScreenName, float fallbackSeconds)
    {
        RuntimeEntry entry = FindEntry(elementName);
        if (entry == null || entry.config == null)
            return fallbackSeconds;
        Sprite[] frames = GetFrames(elementName, kind, fromScreenName, toScreenName, out float fps);
        if (HasFrames(frames))
            return frames.Length / Mathf.Max(1f, fps);
        return fallbackSeconds;
    }

    private void TriggerElementEvent(string elementName, string className, Sprite[] frames, float seconds, float framesPerSecond)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return;

        NotifyFocus(elementName);
        RuntimeEntry entry = FindEntry(elementName);
        VisualElement element = entry != null ? entry.element : root?.Q<VisualElement>(elementName);
        if (element == null)
            return;

        if (usePulseClasses && !string.IsNullOrWhiteSpace(className))
        {
            element.RemoveFromClassList(className);
            element.AddToClassList(className);
            if (entry == null)
            {
                ArcadeUiAnimationProfile.ElementAnimation temp = new ArcadeUiAnimationProfile.ElementAnimation { elementName = elementName };
                entry = new RuntimeEntry { element = element, config = temp, activeEventFramesPerSecond = temp.eventFramesPerSecond };
                profileEntries.Add(entry);
            }
            entry.pulseClass = className;
            entry.pulseUntil = Time.unscaledTime + Mathf.Max(0.01f, seconds);
        }

        if (HasFrames(frames) && entry != null)
        {
            entry.eventFrames = frames;
            entry.eventStartedAt = Time.unscaledTime;
            entry.activeEventFramesPerSecond = Mathf.Max(1f, framesPerSecond > 0f ? framesPerSecond : entry.config.eventFramesPerSecond);
            entry.lastFrame = int.MinValue;
        }
    }

    private void ApplyMotion(RuntimeEntry entry, float time)
    {
        if (entry == null || entry.element == null || entry.config == null || !entry.config.playMotion)
            return;

        ArcadeUiAnimationProfile.ElementAnimation c = entry.config;
        if (c.motion == ArcadeUiAnimationProfile.MotionPreset.None)
            return;
        if (entry.element.resolvedStyle.display == DisplayStyle.None)
            return;

        float speed = Mathf.Max(0.01f, c.speed);
        float phase = time * speed + entry.phaseOffset * 0.37f;
        float amp = c.amplitude;
        float scale = 1f;
        Vector3 pos = Vector3.zero;
        Quaternion rotation = Quaternion.identity;

        switch (c.motion)
        {
            case ArcadeUiAnimationProfile.MotionPreset.Breathing:
                scale = 1f + Mathf.Sin(phase * Mathf.PI * 2f) * c.scaleAmount;
                pos.y = Mathf.Cos(phase * Mathf.PI * 2f) * amp * 0.3f;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Bouncing:
                pos.y = Mathf.Abs(Mathf.Sin(phase * Mathf.PI * 2f)) * amp;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Scaling:
                scale = 1f + Mathf.Sin(phase * Mathf.PI * 2f) * c.scaleAmount;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Jiggle:
                pos.x = Mathf.Sin(phase * Mathf.PI * 12f) * amp * 0.35f;
                rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(phase * Mathf.PI * 14f) * c.rotationDegrees);
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Rotate:
                rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(phase * Mathf.PI * 2f) * c.rotationDegrees);
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Floating:
                pos.x = Mathf.Sin(phase * Mathf.PI * 2f) * amp * 0.55f;
                pos.y = Mathf.Cos(phase * Mathf.PI * 1.7f) * amp * 0.45f;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Wobble:
                pos.x = Mathf.Sin(phase * Mathf.PI * 2f) * amp * 0.4f;
                pos.y = Mathf.Cos(phase * Mathf.PI * 2.4f) * amp * 0.25f;
                scale = 1f + Mathf.Sin(phase * Mathf.PI * 1.6f) * c.scaleAmount;
                rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(phase * Mathf.PI * 2.8f) * c.rotationDegrees);
                break;
        }

        entry.element.transform.position = pos;
        entry.element.transform.scale = new Vector3(scale, scale, 1f);
        entry.element.transform.rotation = rotation;
    }

    private void ApplySprite(RuntimeEntry entry)
    {
        if (entry == null || entry.element == null || entry.config == null)
            return;

        Sprite sprite = GetCurrentSprite(entry, out int frameIndex);
        if (frameIndex == entry.lastFrame)
            return;

        entry.lastFrame = frameIndex;
        bool hasSprite = sprite != null;
        entry.element.EnableInClassList("has-png-background", hasSprite);
        entry.element.EnableInClassList("png-replaces-sketch", hasSprite && entry.config.hideSketchFallbackWhenSpriteAssigned);
        entry.element.EnableInClassList("hide-ui-text", hasSprite && entry.config.hideTextWhenSpriteAssigned);
        entry.element.EnableInClassList("has-menu-sprite", hasSprite);
        entry.element.EnableInClassList("empty-menu-sprite", !hasSprite);
        entry.element.style.unityBackgroundScaleMode = entry.config.scaleMode;
        entry.element.style.backgroundImage = hasSprite ? new StyleBackground(sprite) : StyleKeyword.None;
    }

    private Sprite GetCurrentSprite(RuntimeEntry entry, out int frameIndex)
    {
        ArcadeUiAnimationProfile.ElementAnimation c = entry.config;
        if (HasFrames(entry.eventFrames))
        {
            float fps = entry.activeEventFramesPerSecond > 0f ? entry.activeEventFramesPerSecond : c.eventFramesPerSecond;
            int eventIndex = Mathf.FloorToInt((Time.unscaledTime - entry.eventStartedAt) * Mathf.Max(1f, fps));
            if (eventIndex < entry.eventFrames.Length)
            {
                frameIndex = 100000 + eventIndex;
                return entry.eventFrames[eventIndex] != null ? entry.eventFrames[eventIndex] : c.stillSprite;
            }
            entry.eventFrames = null;
        }

        Sprite[] idleFrames = c.idleFrames;
#if UNITY_EDITOR
        if (!HasFrames(idleFrames))
            idleFrames = ExtractSpritesFromClip(c.idleClip);
#endif
        if (HasFrames(idleFrames))
        {
            int rawIndex = Mathf.FloorToInt((Time.unscaledTime - idleStartedAt) * Mathf.Max(1f, c.framesPerSecond));
            int idleIndex = c.loopIdleFrames ? Mod(rawIndex, idleFrames.Length) : Mathf.Clamp(rawIndex, 0, idleFrames.Length - 1);
            frameIndex = idleIndex;
            return idleFrames[idleIndex] != null ? idleFrames[idleIndex] : c.stillSprite;
        }

        frameIndex = -1;
        return c.stillSprite;
    }

    private void UpdatePulseClass(RuntimeEntry entry)
    {
        if (entry == null || entry.element == null || string.IsNullOrWhiteSpace(entry.pulseClass))
            return;
        if (Time.unscaledTime < entry.pulseUntil)
            return;

        entry.element.RemoveFromClassList(entry.pulseClass);
        entry.pulseClass = string.Empty;
    }

    private RuntimeEntry FindEntry(string elementName)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return null;
        return profileEntries.Find(x => x != null && x.element != null && string.Equals(x.element.name, elementName, StringComparison.Ordinal));
    }

    private bool HasProfileEntry(VisualElement element)
    {
        if (element == null)
            return false;
        return profileEntries.Exists(x => x != null && x.element == element);
    }

    private void NotifyFocus(string elementName)
    {
        if (string.Equals(focusedElementName, elementName, StringComparison.Ordinal))
            return;
        focusedElementName = elementName;
        onFocusedElementChanged?.Invoke(elementName);
    }

    private void EnsureAudioSource()
    {
        if (uiAudioSource == null && createAudioSourceIfMissing)
            uiAudioSource = GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();
        if (uiAudioSource == null)
            return;
        uiAudioSource.playOnAwake = false;
        uiAudioSource.loop = false;
        uiAudioSource.spatialBlend = 0f;
        uiAudioSource.ignoreListenerPause = true;
    }

    private void PlayClip(AudioClip clip)
    {
        if (clip == null)
            return;
        EnsureAudioSource();
        if (uiAudioSource != null)
            uiAudioSource.PlayOneShot(clip, uiSfxVolume);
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

    private static bool HasFrames(Sprite[] frames)
    {
        return frames != null && frames.Length > 0;
    }

    private static int Mod(int value, int count)
    {
        if (count <= 0)
            return 0;
        return (value % count + count) % count;
    }

#if UNITY_EDITOR
    private static AnimationClip GetClip(ArcadeUiAnimationProfile.ElementAnimation c, UiEventKind kind)
    {
        if (c == null)
            return null;
        switch (kind)
        {
            case UiEventKind.Cycle: return c.cycleClip;
            case UiEventKind.Submit: return c.submitClip;
            case UiEventKind.Back: return c.backClip;
            case UiEventKind.Invalid: return c.invalidClip;
            case UiEventKind.Detail: return c.detailClip;
            case UiEventKind.PageEnter: return c.pageEnterClip;
            case UiEventKind.PageExit: return c.pageExitClip;
            case UiEventKind.SharedTransition: return c.sharedTransitionClip;
            default: return null;
        }
    }

    private static AnimationClip GetRouteClip(ArcadeUiAnimationProfile.PageRouteAnimation route, UiEventKind kind)
    {
        if (route == null)
            return null;
        switch (kind)
        {
            case UiEventKind.PageEnter: return route.pageEnterClip;
            case UiEventKind.PageExit: return route.pageExitClip;
            case UiEventKind.SharedTransition: return route.transitionClip;
            default: return null;
        }
    }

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
