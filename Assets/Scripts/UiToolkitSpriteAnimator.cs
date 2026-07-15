using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-900)]
public class UiToolkitSpriteAnimator : MonoBehaviour
{
    public enum EventKind { Entry, Submit, Back, Invalid, Page, Detail }

    [Serializable]
    public class StringEvent : UnityEvent<string> { }

    [Serializable]
    public class Target
    {
        [Tooltip("UXML name. Examples: main-wheel-active, main-wheel-active-bg, selection-character-sprite, leaderboard-panel.")]
        public string elementName;

        [Header("Sprites / PNG Frames")]
        public Sprite stillSprite;
        public Sprite[] idleFrames;
        public Sprite[] entryFrames;
        public Sprite[] submitFrames;
        public Sprite[] backFrames;
        public Sprite[] invalidFrames;
        public Sprite[] pageFrames;
        public Sprite[] detailFrames;

        [Header("Playback")]
        [Min(1f)] public float framesPerSecond = 8f;
        [Min(1f)] public float eventFramesPerSecond = 12f;
        public bool play = true;
        public bool loop = true;
        public ScaleMode scaleMode = ScaleMode.ScaleToFit;

        [Header("Fallback Shape")]
        public bool hideSketchFallbackWhenSpriteAssigned = true;
        public bool hideTextWhenSpriteAssigned = false;
        public bool applyFallbackClassesToParent = true;
    }

    [Serializable]
    public class PulseLink
    {
        [Tooltip("When Source Element receives Event Kind, Target Element also receives Class Name.")]
        public string sourceElementName;
        public EventKind eventKind = EventKind.Entry;
        public string targetElementName;
        public string className = "detail-refresh";
        [Min(0.01f)] public float seconds = 0.16f;
    }

    private class RuntimeTarget
    {
        public Target config;
        public VisualElement element;
        public Sprite[] eventFrames;
        public float eventStartedAt;
        public int lastFrame = -9999;
    }

    [Header("Binding")]
    [SerializeField] private UIDocument document;
    [SerializeField] private bool autoBindDocumentRoot = true;

    [Header("PNG Sprite Targets")]
    [Tooltip("Optional PNG/stills/frame animations for named UXML elements. Empty entries keep the USS fallback.")]
    [SerializeField] private Target[] targets = new Target[0];
    [SerializeField] private bool playSpriteFrameAnimations = true;

    [Header("SFX + Event Hooks")]
    [Tooltip("Centralized feedback hooks moved out of RhythmArcadeFlow.")]
    [SerializeField] private bool playSfxAndEvents = true;
    [SerializeField] private AudioSource uiAudioSource;
    [SerializeField] private bool createAudioSourceIfMissing = true;
    [SerializeField] private AudioClip menuCycleClip;
    [SerializeField] private AudioClip menuSubmitClip;
    [SerializeField] private AudioClip menuBackClip;
    [SerializeField] private AudioClip menuPageClip;
    [SerializeField] private AudioClip menuInvalidClip;
    [SerializeField, Range(0f, 1f)] private float uiSfxVolume = 1f;
    [SerializeField] private UnityEvent onMenuCycle;
    [SerializeField] private UnityEvent onMenuSubmit;
    [SerializeField] private UnityEvent onMenuBack;
    [SerializeField] private UnityEvent onMenuInvalid;
    [SerializeField] private UnityEvent onMenuPageChanged;
    [SerializeField] private UnityEvent onMenuDetail;
    [SerializeField] private StringEvent onFocusedElementChanged;
    [SerializeField] private StringEvent onScreenChanged;
    [SerializeField] private StringEvent onElementCycled;
    [SerializeField] private StringEvent onElementSubmitted;
    [SerializeField] private StringEvent onElementBack;
    [SerializeField] private StringEvent onElementInvalid;
    [SerializeField] private StringEvent onElementDetailed;

    [Header("Default UI Motion")]
    [Tooltip("Keeps the old subtle breathing/drifting motion. Turn this off if your PNG frames include all motion already.")]
    [SerializeField] private bool playDefaultMotion = true;
    [SerializeField, Min(0f)] private float idleMovePixels = 3f;
    [SerializeField, Range(0f, 0.08f)] private float idleScaleAmount = 0.018f;
    [SerializeField, Min(0.1f)] private float idleAnimationSpeed = 1.25f;
    [SerializeField] private string[] primaryIdleElementNames =
    {
        "main-wheel-active", "selection-wheel-active", "options-wheel-active",
        "main-menu-detail-panel", "main-menu-description", "selection-context-card",
        "selection-difficulty-cycler", "selection-detail-panel", "options-volume-dial",
        "title-prompt", "name-slots", "leaderboard-rows", "pause-list", "result-character",
        "main-menu-character-slot", "selection-character-slot", "options-character-slot", "about-character-slot", "howto-character-slot"
    };
    [SerializeField] private string[] secondaryIdleElementNames =
    {
        "main-wheel-previous", "main-wheel-next", "selection-wheel-previous", "selection-wheel-next",
        "selection-wheel-back", "options-wheel-previous", "options-wheel-next", "options-wheel-back"
    };

    [Header("Default Class Pulses")]
    [Tooltip("Replays USS classes like entry-change, submit-pulse, back-pulse, invalid-pulse, page-enter, and detail-refresh.")]
    [SerializeField] private bool playDefaultClassPulses = true;
    [SerializeField, Min(0.01f)] private float entryPulseSeconds = 0.18f;
    [SerializeField, Min(0.01f)] private float pagePulseSeconds = 0.24f;
    [SerializeField] private bool playBuiltInLinkedPulses = true;
    [SerializeField] private PulseLink[] extraPulseLinks = new PulseLink[0];

    private VisualElement root;
    private readonly List<RuntimeTarget> runtimeTargets = new List<RuntimeTarget>();
    private readonly Dictionary<string, Coroutine> pulseRoutines = new Dictionary<string, Coroutine>();
    private float idleStartedAt;
    private string lastFocusedElementName = string.Empty;

    private void Awake()
    {
        if (document == null)
            document = GetComponent<UIDocument>();
        EnsureAudioSource();
        if (document != null)
            Bind(document.rootVisualElement);
    }

    private void OnDisable()
    {
        StopAllPulses();
    }

    private void Update()
    {
        if (root == null && autoBindDocumentRoot)
        {
            if (document == null)
                document = GetComponent<UIDocument>();
            if (document != null)
                Bind(document.rootVisualElement);
        }

        if (root == null || root.resolvedStyle.display == DisplayStyle.None)
            return;

        ApplySpriteTargets(false);
        AnimateDefaultMotion();
    }

    public void Bind(VisualElement newRoot)
    {
        root = newRoot;
        idleStartedAt = Time.unscaledTime;
        lastFocusedElementName = string.Empty;
        BuildRuntimeTargets();
        ApplySpriteTargets(true);
    }

    public void Refresh()
    {
        if (document == null)
            document = GetComponent<UIDocument>();
        Bind(document != null ? document.rootVisualElement : root);
    }

    public void RestartIdle()
    {
        idleStartedAt = Time.unscaledTime;
        foreach (RuntimeTarget target in runtimeTargets)
        {
            target.lastFrame = -9999;
            target.eventFrames = null;
        }
    }

    public void TriggerCycle(string elementName)
    {
        PlayClip(menuCycleClip);
        onMenuCycle?.Invoke();
        onElementCycled?.Invoke(elementName);
        Focus(elementName);
        PlayEventForElement(elementName, EventKind.Entry);
    }

    public void TriggerSubmit(string elementName)
    {
        PlayClip(menuSubmitClip);
        onMenuSubmit?.Invoke();
        onElementSubmitted?.Invoke(elementName);
        Focus(elementName);
        PlayEventForElement(elementName, EventKind.Submit);
    }

    public void TriggerBack(string elementName)
    {
        PlayClip(menuBackClip);
        onMenuBack?.Invoke();
        onElementBack?.Invoke(elementName);
        Focus(elementName);
        PlayEventForElement(elementName, EventKind.Back);
    }

    public void TriggerInvalid(string elementName)
    {
        PlayClip(menuInvalidClip);
        onMenuInvalid?.Invoke();
        onElementInvalid?.Invoke(elementName);
        Focus(elementName);
        PlayEventForElement(elementName, EventKind.Invalid);
    }

    public void TriggerDetail(string elementName)
    {
        onMenuDetail?.Invoke();
        onElementDetailed?.Invoke(elementName);
        PlayEventForElement(elementName, EventKind.Detail);
    }

    public void TriggerPage(string screenElementName, string screenStateName = null, bool playSound = true)
    {
        if (playSound)
            PlayClip(menuPageClip);
        onMenuPageChanged?.Invoke();
        onScreenChanged?.Invoke(string.IsNullOrWhiteSpace(screenStateName) ? screenElementName : screenStateName);
        Focus(screenElementName);
        PlayEventForElement(screenElementName, EventKind.Page);
    }

    public void PlayEventForElement(string elementName, EventKind kind)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return;
        PlaySpriteEvent(elementName, kind);
        PlayDefaultClassEvent(elementName, kind);
        PlayLinkedPulses(elementName, kind);
    }

    public void PulseElement(string elementName) { PulseElement(elementName, "entry-change", entryPulseSeconds); }
    public void PulseElementByName(string elementName) { PulseElement(elementName); }
    public void PulseElementByName(string elementName, string className, float seconds) { PulseElement(elementName, className, seconds); }
    public void AnimateDetailByName(string elementName) { TriggerDetail(elementName); }
    public void AnimatePageInByName(string elementName) { PulseElement(elementName, "page-enter", pagePulseSeconds); }
    public void PlayCycleFeedbackByName(string elementName) { TriggerCycle(elementName); }
    public void PlaySubmitFeedbackByName(string elementName) { TriggerSubmit(elementName); }
    public void PlayBackFeedbackByName(string elementName) { TriggerBack(elementName); }
    public void PlayInvalidFeedbackByName(string elementName) { TriggerInvalid(elementName); }

    public void PulseElement(string elementName, string className, float seconds)
    {
        if (!playDefaultClassPulses)
            return;
        ReplayClass(FindElement(elementName), className, seconds);
    }

    private void EnsureAudioSource()
    {
        if (!playSfxAndEvents || !createAudioSourceIfMissing)
            return;
        if (uiAudioSource == null)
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
        if (!playSfxAndEvents || clip == null)
            return;
        EnsureAudioSource();
        if (uiAudioSource != null)
            uiAudioSource.PlayOneShot(clip, uiSfxVolume);
    }

    private void Focus(string elementName)
    {
        if (!playSfxAndEvents || string.IsNullOrWhiteSpace(elementName) || elementName == lastFocusedElementName)
            return;
        lastFocusedElementName = elementName;
        onFocusedElementChanged?.Invoke(elementName);
    }

    private void BuildRuntimeTargets()
    {
        runtimeTargets.Clear();
        if (root == null || targets == null)
            return;

        foreach (Target target in targets)
        {
            if (target == null || string.IsNullOrWhiteSpace(target.elementName))
                continue;

            VisualElement element = FindElement(target.elementName);
            if (element == null && !target.elementName.EndsWith("-bg", StringComparison.Ordinal))
                element = FindElement(target.elementName + "-bg");
            if (element == null)
            {
                Debug.LogWarning("UI sprite target not found: " + target.elementName, this);
                continue;
            }

            element.AddToClassList("sprite-backed");
            element.AddToClassList("png-target");
            element.style.unityBackgroundScaleMode = target.scaleMode;
            runtimeTargets.Add(new RuntimeTarget { config = target, element = element });
        }
    }

    private void PlaySpriteEvent(string elementName, EventKind kind)
    {
        bool any = false;
        foreach (RuntimeTarget target in runtimeTargets.Where(item => Matches(item, elementName)))
        {
            Sprite[] frames = GetEventFrames(target.config, kind);
            if (frames == null || frames.Length == 0)
                continue;
            target.eventFrames = frames;
            target.eventStartedAt = Time.unscaledTime;
            target.lastFrame = -9999;
            any = true;
        }
        if (any)
            ApplySpriteTargets(true);
    }

    private static bool Matches(RuntimeTarget target, string elementName)
    {
        if (target == null || target.config == null || target.element == null)
            return false;
        if (string.Equals(target.config.elementName, elementName, StringComparison.Ordinal))
            return true;
        if (string.Equals(target.element.name, elementName, StringComparison.Ordinal))
            return true;
        return target.element.parent != null && string.Equals(target.element.parent.name, elementName, StringComparison.Ordinal);
    }

    private static Sprite[] GetEventFrames(Target target, EventKind kind)
    {
        switch (kind)
        {
            case EventKind.Entry: return target.entryFrames;
            case EventKind.Submit: return target.submitFrames;
            case EventKind.Back: return target.backFrames;
            case EventKind.Invalid: return target.invalidFrames;
            case EventKind.Page: return target.pageFrames;
            case EventKind.Detail: return target.detailFrames;
            default: return null;
        }
    }

    private void ApplySpriteTargets(bool force)
    {
        foreach (RuntimeTarget target in runtimeTargets)
        {
            Sprite sprite = GetCurrentSprite(target, out int frame, out bool eventPlaying);
            bool hasSprite = sprite != null;
            if (!force && frame == target.lastFrame)
                continue;

            target.lastFrame = frame;
            if (hasSprite)
            {
                target.element.style.backgroundImage = new StyleBackground(sprite);
                target.element.style.unityBackgroundScaleMode = target.config.scaleMode;
            }
            else
            {
                target.element.style.backgroundImage = StyleKeyword.None;
            }
            SetSkinClasses(target, hasSprite, eventPlaying);
        }
    }

    private Sprite GetCurrentSprite(RuntimeTarget target, out int frame, out bool eventPlaying)
    {
        Target config = target.config;
        eventPlaying = false;

        if (target.eventFrames != null && target.eventFrames.Length > 0)
        {
            int eventIndex = Mathf.FloorToInt((Time.unscaledTime - target.eventStartedAt) * Mathf.Max(1f, config.eventFramesPerSecond));
            if (eventIndex < target.eventFrames.Length)
            {
                frame = 100000 + eventIndex;
                eventPlaying = true;
                return target.eventFrames[eventIndex] != null ? target.eventFrames[eventIndex] : config.stillSprite;
            }
            target.eventFrames = null;
        }

        if (config.idleFrames != null && config.idleFrames.Length > 0)
        {
            if (!playSpriteFrameAnimations || !config.play)
            {
                frame = 0;
                return config.idleFrames[0] != null ? config.idleFrames[0] : config.stillSprite;
            }
            int rawFrame = Mathf.FloorToInt((Time.unscaledTime - idleStartedAt) * Mathf.Max(1f, config.framesPerSecond));
            frame = config.loop ? Mod(rawFrame, config.idleFrames.Length) : Mathf.Clamp(rawFrame, 0, config.idleFrames.Length - 1);
            return config.idleFrames[frame] != null ? config.idleFrames[frame] : config.stillSprite;
        }

        frame = -1;
        return config.stillSprite;
    }

    private void SetSkinClasses(RuntimeTarget target, bool hasSprite, bool eventPlaying)
    {
        VisualElement element = target.element;
        VisualElement parent = element.parent;
        bool hideFallback = hasSprite && target.config.hideSketchFallbackWhenSpriteAssigned;
        bool hideText = hasSprite && target.config.hideTextWhenSpriteAssigned;

        ApplySkinClassesTo(element, hasSprite, eventPlaying, hideFallback, hideText);
        if (target.config.applyFallbackClassesToParent && parent != null)
            ApplySkinClassesTo(parent, hasSprite, eventPlaying, hideFallback, hideText);

        bool isCharacterImage = element.ClassListContains("menu-character-image") || element.ClassListContains("menu-character-sprite");
        bool isCharacterSlot = element.ClassListContains("menu-character-slot");
        VisualElement slot = isCharacterSlot ? element : (isCharacterImage ? parent : null);
        if (slot != null)
        {
            slot.EnableInClassList("has-menu-sprite", hasSprite);
            slot.EnableInClassList("empty-menu-sprite", !hasSprite);
        }
    }

    private static void ApplySkinClassesTo(VisualElement element, bool hasSprite, bool eventPlaying, bool hideFallback, bool hideText)
    {
        if (element == null)
            return;
        element.EnableInClassList("has-png-background", hasSprite);
        element.EnableInClassList("empty-png-background", !hasSprite);
        element.EnableInClassList("png-event-playing", eventPlaying);
        element.EnableInClassList("uses-png-background", hideFallback);
        element.EnableInClassList("png-replaces-sketch", hideFallback);
        element.EnableInClassList("png-hides-text", hideText);
    }

    private void PlayDefaultClassEvent(string elementName, EventKind kind)
    {
        if (!playDefaultClassPulses)
            return;
        switch (kind)
        {
            case EventKind.Entry: PulseElement(elementName, "entry-change", entryPulseSeconds); break;
            case EventKind.Submit: PulseElement(elementName, "submit-pulse", entryPulseSeconds); break;
            case EventKind.Back: PulseElement(elementName, "back-pulse", entryPulseSeconds); break;
            case EventKind.Invalid: PulseElement(elementName, "invalid-pulse", entryPulseSeconds); break;
            case EventKind.Page: RestartIdle(); PulseElement(elementName, "page-enter", pagePulseSeconds); break;
            case EventKind.Detail: PulseElement(elementName, "detail-refresh", entryPulseSeconds); break;
        }
    }

    private void PlayLinkedPulses(string elementName, EventKind kind)
    {
        if (!playDefaultClassPulses)
            return;

        if (playBuiltInLinkedPulses && kind == EventKind.Entry)
        {
            if (elementName == "main-wheel-active") PulseElement("main-menu-detail-panel", "detail-refresh", entryPulseSeconds);
            if (elementName == "selection-wheel-active") PulseElement("selection-detail-panel", "detail-refresh", entryPulseSeconds);
            if (elementName == "selection-difficulty-cycler")
            {
                PulseElement("selection-context-card", "detail-refresh", entryPulseSeconds);
                PulseElement("selection-detail-panel", "detail-refresh", entryPulseSeconds);
            }
            if (elementName == "options-wheel-active") PulseElement("options-detail-panel", "detail-refresh", entryPulseSeconds);
        }

        if (extraPulseLinks == null)
            return;
        foreach (PulseLink link in extraPulseLinks)
        {
            if (link == null || link.eventKind != kind)
                continue;
            if (!string.Equals(link.sourceElementName, elementName, StringComparison.Ordinal))
                continue;
            PulseElement(link.targetElementName, string.IsNullOrWhiteSpace(link.className) ? "detail-refresh" : link.className, Mathf.Max(0.01f, link.seconds));
        }
    }

    private void ReplayClass(VisualElement element, string className, float seconds)
    {
        if (element == null || string.IsNullOrWhiteSpace(className) || !isActiveAndEnabled)
            return;

        string key = element.GetHashCode() + ":" + className;
        if (pulseRoutines.TryGetValue(key, out Coroutine routine) && routine != null)
            StopCoroutine(routine);
        pulseRoutines[key] = StartCoroutine(ReplayClassRoutine(element, className, Mathf.Max(0.01f, seconds), key));
    }

    private IEnumerator ReplayClassRoutine(VisualElement element, string className, float seconds, string key)
    {
        element.RemoveFromClassList(className);
        yield return null;
        element.AddToClassList(className);
        yield return new WaitForSecondsRealtime(seconds);
        element.RemoveFromClassList(className);
        pulseRoutines.Remove(key);
    }

    private void StopAllPulses()
    {
        foreach (Coroutine routine in pulseRoutines.Values)
            if (routine != null)
                StopCoroutine(routine);
        pulseRoutines.Clear();
    }

    private void AnimateDefaultMotion()
    {
        if (!playDefaultMotion || root == null)
            return;
        float t = Time.unscaledTime * idleAnimationSpeed;
        AnimateElementList(primaryIdleElementNames, t, 0, 1f);
        AnimateElementList(secondaryIdleElementNames, t, 31, 0.45f);
    }

    private void AnimateElementList(IReadOnlyList<string> names, float time, int offsetBase, float intensity)
    {
        if (names == null)
            return;
        for (int i = 0; i < names.Count; i++)
            AnimateIdleElement(names[i], time, offsetBase + i, intensity);
    }

    private void AnimateIdleElement(string elementName, float time, int offset, float intensity)
    {
        VisualElement element = FindElement(elementName);
        if (element == null || !IsElementVisible(element) || element.ClassListContains("no-default-idle"))
            return;
        float phase = time + offset * 0.71f;
        float x = Mathf.Sin(phase) * idleMovePixels * intensity;
        float y = Mathf.Cos(phase * 0.83f) * idleMovePixels * 0.62f * intensity;
        float scale = 1f + Mathf.Sin(phase * 1.17f) * idleScaleAmount * intensity;
        element.transform.position = new Vector3(x, y, 0f);
        element.transform.scale = new Vector3(scale, scale, 1f);
    }

    private static bool IsElementVisible(VisualElement element)
    {
        VisualElement current = element;
        while (current != null)
        {
            if (current.resolvedStyle.display == DisplayStyle.None)
                return false;
            current = current.parent;
        }
        return true;
    }

    private VisualElement FindElement(string elementName)
    {
        return string.IsNullOrWhiteSpace(elementName) || root == null ? null : root.Q<VisualElement>(elementName);
    }

    private static int Mod(int value, int count)
    {
        return count <= 0 ? 0 : (value % count + count) % count;
    }
}
