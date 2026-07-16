using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

[DisallowMultipleComponent]
public class UiToolkitSpriteAnimator : MonoBehaviour
{
    [Serializable] public class StringEvent : UnityEvent<string> { }
    [Serializable] public class ScreenEvent : UnityEvent<string> { }

    private class RuntimeEntry
    {
        public ArcadeUiAnimationProfile.ElementAnimation config;
        public VisualElement element;
        public Sprite[] eventFrames;
        public float eventStartedAt;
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

    [Header("Pulse Classes")]
    [SerializeField] private bool usePulseClasses = true;
    [SerializeField] private float pulseSeconds = 0.18f;
    [SerializeField] private float pagePulseSeconds = 0.24f;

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
        if (autoBindDocumentRoot && document != null)
        {
            document.RegisterUIReloadCallback(HandlePanelReload);
            panelReloadCallbackRegistered = true;
        }
    }

    private void OnDisable()
    {
        if (panelReloadCallbackRegistered && document != null)
            document.UnregisterUIReloadCallback(HandlePanelReload);
        panelReloadCallbackRegistered = false;
    }

    private void HandlePanelReload(PanelRenderer renderer, VisualElement rendererRoot)
    {
        if (renderer == document)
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
                profileEntries.Add(new RuntimeEntry { config = config, element = element, phaseOffset = i * 11 });
            }
        }

        if (animateMotionClasses)
        {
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
                    classMotionEntries.Add(new RuntimeEntry { config = tempConfig, element = element, phaseOffset = offset++ });
                });
            }
        }
    }

    public void TriggerCycle(string elementName)
    {
        PlayClip(menuCycleClip);
        onMenuCycle?.Invoke();
        TriggerElementEvent(elementName, "entry-change", GetFrames(elementName, EventKind.Cycle), pulseSeconds);
    }

    public void TriggerSubmit(string elementName)
    {
        PlayClip(menuSubmitClip);
        onMenuSubmit?.Invoke();
        TriggerElementEvent(elementName, "submit-pulse", GetFrames(elementName, EventKind.Submit), pulseSeconds);
    }

    public void TriggerBack(string elementName)
    {
        PlayClip(menuBackClip);
        onMenuBack?.Invoke();
        TriggerElementEvent(elementName, "back-pulse", GetFrames(elementName, EventKind.Back), pulseSeconds);
    }

    public void TriggerInvalid(string elementName)
    {
        PlayClip(menuInvalidClip);
        onMenuInvalid?.Invoke();
        TriggerElementEvent(elementName, "invalid-pulse", GetFrames(elementName, EventKind.Invalid), pulseSeconds);
    }

    public void TriggerDetail(string elementName)
    {
        onMenuDetail?.Invoke();
        TriggerElementEvent(elementName, "detail-refresh", GetFrames(elementName, EventKind.Detail), pulseSeconds);
    }

    public void TriggerPage(string elementName, string screenName, bool playSound)
    {
        if (playSound)
            PlayClip(menuPageClip);

        onMenuPageChanged?.Invoke();
        onScreenChanged?.Invoke(screenName);
        TriggerElementEvent(elementName, "page-enter", GetFrames(elementName, EventKind.Page), pagePulseSeconds);
    }


    public void PulseElementByName(string elementName)
    {
        TriggerElementEvent(elementName, "entry-change", null, pulseSeconds);
    }

    public void PulseElementByName(string elementName, string className)
    {
        TriggerElementEvent(elementName, className, null, pulseSeconds);
    }

    private enum EventKind { Cycle, Submit, Back, Invalid, Detail, Page }

    private Sprite[] GetFrames(string elementName, EventKind kind)
    {
        RuntimeEntry entry = FindEntry(elementName);
        if (entry == null || entry.config == null)
            return null;

        switch (kind)
        {
            case EventKind.Cycle: return entry.config.cycleFrames;
            case EventKind.Submit: return entry.config.submitFrames;
            case EventKind.Back: return entry.config.backFrames;
            case EventKind.Invalid: return entry.config.invalidFrames;
            case EventKind.Detail: return entry.config.detailFrames;
            case EventKind.Page: return entry.config.pageFrames;
            default: return null;
        }
    }

    private void TriggerElementEvent(string elementName, string className, Sprite[] frames, float seconds)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return;

        NotifyFocus(elementName);
        RuntimeEntry entry = FindEntry(elementName);
        VisualElement element = entry != null ? entry.element : root?.Q<VisualElement>(elementName);
        if (element == null)
            return;

        if (usePulseClasses)
        {
            element.RemoveFromClassList(className);
            element.AddToClassList(className);
            if (entry == null)
            {
                ArcadeUiAnimationProfile.ElementAnimation temp = new ArcadeUiAnimationProfile.ElementAnimation { elementName = elementName };
                entry = new RuntimeEntry { element = element, config = temp };
                profileEntries.Add(entry);
            }
            entry.pulseClass = className;
            entry.pulseUntil = Time.unscaledTime + seconds;
        }

        if (frames != null && frames.Length > 0 && entry != null)
        {
            entry.eventFrames = frames;
            entry.eventStartedAt = Time.unscaledTime;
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
        entry.element.style.unityBackgroundScaleMode = entry.config.scaleMode;
        entry.element.style.backgroundImage = hasSprite ? new StyleBackground(sprite) : StyleKeyword.None;
    }

    private Sprite GetCurrentSprite(RuntimeEntry entry, out int frameIndex)
    {
        ArcadeUiAnimationProfile.ElementAnimation c = entry.config;
        if (entry.eventFrames != null && entry.eventFrames.Length > 0)
        {
            int eventIndex = Mathf.FloorToInt((Time.unscaledTime - entry.eventStartedAt) * Mathf.Max(1f, c.eventFramesPerSecond));
            if (eventIndex < entry.eventFrames.Length)
            {
                frameIndex = 100000 + eventIndex;
                return entry.eventFrames[eventIndex] != null ? entry.eventFrames[eventIndex] : c.stillSprite;
            }
            entry.eventFrames = null;
        }

        if (c.idleFrames != null && c.idleFrames.Length > 0)
        {
            int rawIndex = Mathf.FloorToInt((Time.unscaledTime - idleStartedAt) * Mathf.Max(1f, c.framesPerSecond));
            int idleIndex = c.loopIdleFrames ? Mod(rawIndex, c.idleFrames.Length) : Mathf.Clamp(rawIndex, 0, c.idleFrames.Length - 1);
            frameIndex = idleIndex;
            return c.idleFrames[idleIndex] != null ? c.idleFrames[idleIndex] : c.stillSprite;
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

    private static int Mod(int value, int count)
    {
        if (count <= 0)
            return 0;
        return (value % count + count) % count;
    }
}
