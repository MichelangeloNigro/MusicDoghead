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

    private const string CycleClass = "entry-change";
    private const string SubmitClass = "submit-pulse";
    private const string BackClass = "back-pulse";
    private const string InvalidClass = "invalid-pulse";
    private const string DetailClass = "detail-refresh";
    private const string PageEnterClass = "page-enter";
    private const string PageExitClass = "page-exit";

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
    }

    private void OnEnable()
    {
        idleStartedAt = Time.unscaledTime;

        if (autoBindDocumentRoot && document == null)
            document = GetComponent<PanelRenderer>() ?? FindAnyObjectByType<PanelRenderer>();

        RegisterPanelRendererCallback();
    }

    private void OnDisable() => UnregisterPanelRendererCallback();
    private void OnDestroy() => UnregisterPanelRendererCallback();

    private void Update()
    {
        if (root == null)
            return;

        float time = Time.unscaledTime - idleStartedAt;

        for (int i = 0; i < classMotionEntries.Count; i++)
            ApplyMotion(classMotionEntries[i], time);

        for (int i = 0; i < profileEntries.Count; i++)
        {
            RuntimeEntry entry = profileEntries[i];
            ApplyMotion(entry, time);
            ApplySprite(entry);
            UpdatePulseClass(entry);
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

        BuildProfileEntries();
        if (animateMotionClasses)
            BuildClassMotionEntries();
    }

    public void TriggerCycle(string elementName) => TriggerMenuEvent(elementName, UiEventKind.Cycle, CycleClass, menuCycleClip, onMenuCycle);
    public void TriggerSubmit(string elementName) => TriggerMenuEvent(elementName, UiEventKind.Submit, SubmitClass, menuSubmitClip, onMenuSubmit);
    public void TriggerBack(string elementName) => TriggerMenuEvent(elementName, UiEventKind.Back, BackClass, menuBackClip, onMenuBack);
    public void TriggerInvalid(string elementName) => TriggerMenuEvent(elementName, UiEventKind.Invalid, InvalidClass, menuInvalidClip, onMenuInvalid);
    public void TriggerDetail(string elementName) => TriggerMenuEvent(elementName, UiEventKind.Detail, DetailClass, null, onMenuDetail);

    public void TriggerAllPageEnter(string fromScreenName, string toScreenName) => TriggerConfiguredEvent(UiEventKind.PageEnter, PageEnterClass, null, fromScreenName, toScreenName);
    public void TriggerAllPageExit(string fromScreenName, string toScreenName) => TriggerConfiguredEvent(UiEventKind.PageExit, PageExitClass, null, fromScreenName, toScreenName);

    public void TriggerPage(string elementName, string screenName, bool playSound) => TriggerPageEnter(elementName, null, screenName, playSound);
    public void TriggerPageEnter(string elementName, string screenName, bool playSound) => TriggerPageEnter(elementName, null, screenName, playSound);
    public void TriggerPageExit(string elementName, string screenName, bool playSound) => TriggerPageExit(elementName, screenName, null, playSound);

    public void TriggerPageEnter(string elementName, string fromScreenName, string toScreenName, bool playSound)
    {
        TriggerPageEvent(elementName, UiEventKind.PageEnter, fromScreenName, toScreenName, playSound);
    }

    public void TriggerPageExit(string elementName, string fromScreenName, string toScreenName, bool playSound)
    {
        TriggerPageEvent(elementName, UiEventKind.PageExit, fromScreenName, toScreenName, playSound);
    }

    public void NotifyPageChanged(string fromScreenName, string toScreenName, bool playSound)
    {
        if (playSound)
            PlayClip(menuPageClip);

        onMenuPageChanged?.Invoke();
        onScreenChanged?.Invoke(toScreenName);
    }

    public void PulseElementByName(string elementName) => PulseElementByName(elementName, CycleClass);
    public void PulseElementByName(string elementName, string className) => TriggerElementEvent(elementName, className, null, pulseSeconds, 0f);

    public float GetCycleDuration(string elementName) => GetEventDuration(elementName, UiEventKind.Cycle, null, null, pulseSeconds);

    public float GetSubmitDuration(string elementName)
    {
        return Mathf.Max(minimumSubmitWaitSeconds,
            GetEventDuration(elementName, UiEventKind.Submit, null, null, pulseSeconds),
            GetLongestConfiguredEventDuration(UiEventKind.Submit, null, null));
    }

    public float GetBackDuration(string elementName)
    {
        return Mathf.Max(minimumSubmitWaitSeconds,
            GetEventDuration(elementName, UiEventKind.Back, null, null, pulseSeconds),
            GetLongestConfiguredEventDuration(UiEventKind.Back, null, null));
    }

    public float GetAllPageExitDuration(string fromScreenName, string toScreenName) => GetLongestConfiguredEventDuration(UiEventKind.PageExit, fromScreenName, toScreenName);
    public float GetPageExitDuration(string elementName) => Mathf.Max(minimumPageExitWaitSeconds, GetEventDuration(elementName, UiEventKind.PageExit, null, null, pagePulseSeconds));
    public float GetPageExitDuration(string elementName, string fromScreenName, string toScreenName) => Mathf.Max(minimumPageExitWaitSeconds, GetEventDuration(elementName, UiEventKind.PageExit, fromScreenName, toScreenName, pagePulseSeconds));
    public float GetPageEnterDuration(string elementName) => GetEventDuration(elementName, UiEventKind.PageEnter, null, null, pagePulseSeconds);
    public float GetPageEnterDuration(string elementName, string fromScreenName, string toScreenName) => GetEventDuration(elementName, UiEventKind.PageEnter, fromScreenName, toScreenName, pagePulseSeconds);

    [Obsolete("Legacy shared character animation was removed. Use UiToolkitPageTransitionAnimator for page characters.")]
    public void TriggerSharedCharacterTransition(string screenName) { }

    [Obsolete("Legacy shared character animation was removed. Use UiToolkitPageTransitionAnimator for page characters.")]
    public void TriggerSharedCharacterTransition(string fromScreenName, string toScreenName) { }

    [Obsolete("Legacy shared character animation was removed. Use UiToolkitPageTransitionAnimator for page characters.")]
    public void TriggerSharedCharacterPageEnter(string screenName) { }

    [Obsolete("Legacy shared character animation was removed. Use UiToolkitPageTransitionAnimator for page characters.")]
    public void TriggerSharedCharacterPageEnter(string fromScreenName, string toScreenName) { }

    [Obsolete("Legacy shared character animation was removed. Use UiToolkitPageTransitionAnimator for page characters.")]
    public float GetSharedCharacterTransitionDuration() => 0f;

    [Obsolete("Legacy shared character animation was removed. Use UiToolkitPageTransitionAnimator for page characters.")]
    public float GetSharedCharacterTransitionDuration(string fromScreenName, string toScreenName) => 0f;

    private void BuildProfileEntries()
    {
        if (profile == null || profile.elements == null)
            return;

        for (int i = 0; i < profile.elements.Count; i++)
        {
            ArcadeUiAnimationProfile.ElementAnimation config = profile.elements[i];
            if (config == null || string.IsNullOrWhiteSpace(config.elementName))
                continue;

            VisualElement element = root.Q<VisualElement>(config.elementName);
            if (element == null)
                continue;

            element.style.unityBackgroundScaleMode = config.scaleMode;
            profileEntries.Add(new RuntimeEntry
            {
                config = config,
                element = element,
                phaseOffset = i * 11,
                activeEventFramesPerSecond = config.eventFramesPerSecond
            });
        }
    }

    private void BuildClassMotionEntries()
    {
        int phaseOffset = 100;

        foreach (MotionClass motionClass in motionClasses)
        {
            root.Query<VisualElement>(className: motionClass.className).ForEach(element =>
            {
                if (HasProfileEntry(element))
                    return;

                ArcadeUiAnimationProfile.ElementAnimation config = new ArcadeUiAnimationProfile.ElementAnimation
                {
                    elementName = element.name,
                    motion = motionClass.motion,
                    amplitude = defaultAmplitude,
                    scaleAmount = defaultScaleAmount,
                    rotationDegrees = defaultRotationDegrees,
                    speed = defaultSpeed,
                    playMotion = true
                };

                classMotionEntries.Add(new RuntimeEntry
                {
                    config = config,
                    element = element,
                    phaseOffset = phaseOffset++,
                    activeEventFramesPerSecond = config.eventFramesPerSecond
                });
            });
        }
    }

    private void TriggerMenuEvent(string elementName, UiEventKind kind, string className, AudioClip clip, UnityEvent unityEvent)
    {
        PlayClip(clip);
        unityEvent?.Invoke();

        TriggerElementEvent(elementName, className, ResolveFrames(elementName, kind, null, null, out float fps), pulseSeconds, fps);
        TriggerConfiguredEvent(kind, className, elementName, null, null);
    }

    private void TriggerPageEvent(string elementName, UiEventKind kind, string fromScreenName, string toScreenName, bool playSound)
    {
        if (playSound)
            PlayClip(menuPageClip);

        onMenuPageChanged?.Invoke();
        onScreenChanged?.Invoke(kind == UiEventKind.PageExit ? fromScreenName : toScreenName);

        string className = kind == UiEventKind.PageExit ? PageExitClass : PageEnterClass;
        TriggerElementEvent(elementName, className, ResolveFrames(elementName, kind, fromScreenName, toScreenName, out float fps), pagePulseSeconds, fps);
    }

    private void TriggerConfiguredEvent(UiEventKind kind, string className, string skipElementName, string fromScreenName, string toScreenName)
    {
        float duration = IsPageEvent(kind) ? pagePulseSeconds : pulseSeconds;

        for (int i = 0; i < profileEntries.Count; i++)
        {
            RuntimeEntry entry = profileEntries[i];
            string elementName = entry?.config?.elementName;
            if (!CanTrigger(entry, elementName, skipElementName))
                continue;

            Sprite[] frames = ResolveFrames(elementName, kind, fromScreenName, toScreenName, out float fps);
            if (HasFrames(frames))
                TriggerElementEvent(elementName, className, frames, duration, fps);
        }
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

    private Sprite[] ResolveFrames(string elementName, UiEventKind kind, string fromScreenName, string toScreenName, out float framesPerSecond)
    {
        framesPerSecond = 12f;

        RuntimeEntry entry = FindEntry(elementName);
        if (entry == null || entry.config == null)
            return null;

        ArcadeUiAnimationProfile.ElementAnimation c = entry.config;
        framesPerSecond = Mathf.Max(1f, c.eventFramesPerSecond);

        Sprite[] frames = GetConfiguredFrames(c, kind);
#if UNITY_EDITOR
        if (!HasFrames(frames))
            frames = ExtractSpritesFromClip(GetClip(c, kind));
#endif
        return frames;
    }

    private static Sprite[] GetConfiguredFrames(ArcadeUiAnimationProfile.ElementAnimation c, UiEventKind kind)
    {
        if (c == null)
            return null;

        switch (kind)
        {
            case UiEventKind.Cycle: return c.cycleFrames;
            case UiEventKind.Submit: return c.submitFrames;
            case UiEventKind.Back: return c.backFrames;
            case UiEventKind.Invalid: return c.invalidFrames;
            case UiEventKind.Detail: return c.detailFrames;
            case UiEventKind.PageEnter: return HasFrames(c.pageEnterFrames) ? c.pageEnterFrames : c.pageFrames;
            case UiEventKind.PageExit: return c.pageExitFrames;
            case UiEventKind.SharedTransition: return c.sharedTransitionFrames;
            default: return null;
        }
    }

    private float GetEventDuration(string elementName, UiEventKind kind, string fromScreenName, string toScreenName, float fallbackSeconds)
    {
        Sprite[] frames = ResolveFrames(elementName, kind, fromScreenName, toScreenName, out float fps);
        return HasFrames(frames) ? frames.Length / Mathf.Max(1f, fps) : fallbackSeconds;
    }

    private float GetLongestConfiguredEventDuration(UiEventKind kind, string fromScreenName, string toScreenName)
    {
        float longest = 0f;

        for (int i = 0; i < profileEntries.Count; i++)
        {
            RuntimeEntry entry = profileEntries[i];
            if (entry?.config == null || entry.element == null || entry.element.panel == null)
                continue;

            Sprite[] frames = ResolveFrames(entry.config.elementName, kind, fromScreenName, toScreenName, out float fps);
            if (HasFrames(frames))
                longest = Mathf.Max(longest, frames.Length / Mathf.Max(1f, fps));
        }

        return longest;
    }

    private void ApplyMotion(RuntimeEntry entry, float time)
    {
        if (entry == null || entry.element == null || entry.config == null || !entry.config.playMotion)
            return;

        ArcadeUiAnimationProfile.ElementAnimation c = entry.config;
        if (c.motion == ArcadeUiAnimationProfile.MotionPreset.None || entry.element.resolvedStyle.display == DisplayStyle.None)
            return;

        float phase = time * Mathf.Max(0.01f, c.speed) + entry.phaseOffset * 0.37f;
        float wave = Mathf.Sin(phase * Mathf.PI * 2f);
        float scale = 1f;
        Vector3 pos = Vector3.zero;
        Quaternion rotation = Quaternion.identity;

        switch (c.motion)
        {
            case ArcadeUiAnimationProfile.MotionPreset.Breathing:
                scale = 1f + wave * c.scaleAmount;
                pos.y = Mathf.Cos(phase * Mathf.PI * 2f) * c.amplitude * 0.3f;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Bouncing:
                pos.y = Mathf.Abs(wave) * c.amplitude;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Scaling:
                scale = 1f + wave * c.scaleAmount;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Jiggle:
                pos.x = Mathf.Sin(phase * Mathf.PI * 12f) * c.amplitude * 0.35f;
                rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(phase * Mathf.PI * 14f) * c.rotationDegrees);
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Rotate:
                rotation = Quaternion.Euler(0f, 0f, wave * c.rotationDegrees);
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Floating:
                pos.x = wave * c.amplitude * 0.55f;
                pos.y = Mathf.Cos(phase * Mathf.PI * 1.7f) * c.amplitude * 0.45f;
                break;
            case ArcadeUiAnimationProfile.MotionPreset.Wobble:
                pos.x = wave * c.amplitude * 0.4f;
                pos.y = Mathf.Cos(phase * Mathf.PI * 2.4f) * c.amplitude * 0.25f;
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
        ApplySpriteToElement(entry.element, entry.config, sprite);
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

    private static void ApplySpriteToElement(VisualElement element, ArcadeUiAnimationProfile.ElementAnimation c, Sprite sprite)
    {
        bool hasSprite = sprite != null;
        element.EnableInClassList("has-png-background", hasSprite);
        element.EnableInClassList("png-replaces-sketch", hasSprite && c.hideSketchFallbackWhenSpriteAssigned);
        element.EnableInClassList("hide-ui-text", hasSprite && c.hideTextWhenSpriteAssigned);
        element.EnableInClassList("has-menu-sprite", hasSprite);
        element.EnableInClassList("empty-menu-sprite", !hasSprite);
        element.style.unityBackgroundScaleMode = c.scaleMode;
        element.style.backgroundImage = hasSprite ? new StyleBackground(sprite) : StyleKeyword.None;
    }

    private void UpdatePulseClass(RuntimeEntry entry)
    {
        if (entry == null || entry.element == null || string.IsNullOrWhiteSpace(entry.pulseClass) || Time.unscaledTime < entry.pulseUntil)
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
        return element != null && profileEntries.Exists(x => x != null && x.element == element);
    }

    private static bool CanTrigger(RuntimeEntry entry, string elementName, string skipElementName)
    {
        return !string.IsNullOrEmpty(elementName) &&
               !string.Equals(elementName, skipElementName, StringComparison.Ordinal) &&
               entry != null &&
               entry.element != null &&
               entry.element.panel != null;
    }

    private static bool IsPageEvent(UiEventKind kind)
    {
        return kind == UiEventKind.PageEnter || kind == UiEventKind.PageExit;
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

    private static bool HasFrames(Sprite[] frames) => frames != null && frames.Length > 0;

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
