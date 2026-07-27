using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public sealed class RhythmSongPreviewRequest
{
    public string key;
    public AudioClip clip;
    public string audioPath;
    public float startSeconds = -1f;
    public float startNormalized = -1f;
    public float durationSeconds = -1f;
}

[DisallowMultipleComponent]
public sealed class RhythmSongPreviewManager : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Dedicated 2D preview source. A source is created on this object when empty or when it references gameplay audio.")]
    [SerializeField] private AudioSource previewAudioSource;

    [Header("Timing")]
    [Tooltip("Enable music previews while browsing curated, uploaded, and playlist selections.")]
    [SerializeField] private bool enableSongPreviews = true;
    [Tooltip("Default normalized clip position used when track metadata has no preview start.")]
    [SerializeField, Range(0f, 1f)] private float previewStartNormalized = 0.45f;
    [Tooltip("Default preview duration when track metadata has no duration override.")]
    [SerializeField, Min(0.1f)] private float previewDurationSeconds = 6f;
    [Tooltip("Delay after changing selection before the new preview starts.")]
    [SerializeField, Min(0f)] private float previewSelectionDelaySeconds = 0.25f;

    [Header("Fade / Volume")]
    [Tooltip("Fade-in and fade-out time. It is clamped to half the selected preview duration.")]
    [SerializeField, Min(0f)] private float previewFadeSeconds = 0.75f;
    [Tooltip("Preview volume before AudioListener master volume is applied.")]
    [SerializeField, Range(0f, 1f)] private float previewVolume = 0.6f;

    [Header("User Track Preview")]
    [Tooltip("Write a warning when an uploaded-track MP3 cannot be loaded for preview.")]
    [SerializeField] private bool logUserTrackPreviewFailures = true;

    [Header("Safety")]
    [Tooltip("Stop and release preview audio when this component is disabled.")]
    [SerializeField] private bool stopOnDisable = true;

    private Coroutine previewRoutine;
    private AudioClip loadedPreviewClip;
    private string pendingPreviewKey = string.Empty;
    private string activePreviewKey = string.Empty;
    private int requestVersion;

    public bool EnableSongPreviews => enableSongPreviews;
    public float DefaultStartNormalized => previewStartNormalized;
    public float PreviewVolume => previewVolume;
    public AudioSource PreviewAudioSource => previewAudioSource;

    public void EnsureAudioSource(AudioSource gameplayAudioSource)
    {
        if (previewAudioSource == null || previewAudioSource == gameplayAudioSource)
        {
            previewAudioSource = gameObject.AddComponent<AudioSource>();
            previewAudioSource.name = "Song Preview AudioSource";
        }

        previewAudioSource.playOnAwake = false;
        previewAudioSource.loop = false;
        previewAudioSource.spatialBlend = 0f;
        previewAudioSource.ignoreListenerPause = true;
        previewAudioSource.volume = 0f;
    }

    public void RequestPreview(RhythmSongPreviewRequest request, AudioSource gameplayAudioSource)
    {
        if (!enableSongPreviews || request == null || string.IsNullOrWhiteSpace(request.key))
        {
            StopImmediate();
            return;
        }

        if (string.Equals(request.key, pendingPreviewKey, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(request.key, activePreviewKey, StringComparison.OrdinalIgnoreCase))
            return;

        EnsureAudioSource(gameplayAudioSource);
        requestVersion++;
        pendingPreviewKey = request.key;
        if (previewRoutine != null)
            StopCoroutine(previewRoutine);
        previewRoutine = StartCoroutine(ReplacePreview(request, requestVersion));
    }

    public void PlayAttractPreview(AudioClip clip, float startSeconds, AudioSource gameplayAudioSource)
    {
        StopImmediate();
        if (clip == null || clip.length <= 0.05f)
            return;

        EnsureAudioSource(gameplayAudioSource);
        previewAudioSource.clip = clip;
        previewAudioSource.time = Mathf.Clamp(startSeconds, 0f, Mathf.Max(0f, clip.length - 0.05f));
        previewAudioSource.volume = 0f;
        previewAudioSource.loop = false;
        previewAudioSource.Play();
    }

    public void SetOutputVolume(float value)
    {
        if (previewAudioSource != null)
            previewAudioSource.volume = Mathf.Clamp01(value);
    }

    public void StopImmediate()
    {
        requestVersion++;
        if (previewRoutine != null)
        {
            StopCoroutine(previewRoutine);
            previewRoutine = null;
        }
        pendingPreviewKey = string.Empty;
        activePreviewKey = string.Empty;
        StopAndReleaseClip();
    }

    private void OnDisable()
    {
        if (stopOnDisable)
            StopImmediate();
    }

    private void OnDestroy()
    {
        StopImmediate();
    }

    private IEnumerator ReplacePreview(RhythmSongPreviewRequest request, int version)
    {
        yield return FadeOutAndReleaseCurrent(version);
        if (version != requestVersion) yield break;

        float delayUntil = Time.unscaledTime + Mathf.Max(0f, previewSelectionDelaySeconds);
        while (Time.unscaledTime < delayUntil)
        {
            if (version != requestVersion) yield break;
            yield return null;
        }

        AudioClip clip = request.clip;
        if (clip == null && !string.IsNullOrWhiteSpace(request.audioPath))
        {
            string uri;
            try { uri = new Uri(request.audioPath).AbsoluteUri; }
            catch { ClearRequest(request.key, version); yield break; }

            using UnityWebRequest webRequest = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.MPEG);
            if (webRequest.downloadHandler is DownloadHandlerAudioClip download)
                download.streamAudio = false;
            yield return webRequest.SendWebRequest();
            if (version != requestVersion) yield break;
            if (webRequest.result != UnityWebRequest.Result.Success)
            {
                if (logUserTrackPreviewFailures)
                    Debug.LogWarning("Song preview is unavailable: " + webRequest.error, this);
                ClearRequest(request.key, version);
                yield break;
            }
            clip = DownloadHandlerAudioClip.GetContent(webRequest);
            loadedPreviewClip = clip;
        }

        if (clip == null || clip.length <= 0.05f || version != requestVersion)
        {
            ClearRequest(request.key, version);
            yield break;
        }

        float duration = request.durationSeconds > 0f
            ? request.durationSeconds
            : Mathf.Max(0.1f, previewDurationSeconds);
        float normalized = request.startNormalized >= 0f && request.startNormalized <= 1f
            ? request.startNormalized
            : Mathf.Clamp01(previewStartNormalized);
        float start = request.startSeconds >= 0f ? request.startSeconds : clip.length * normalized;
        start = Mathf.Clamp(start, 0f, Mathf.Max(0f, clip.length - 0.05f));
        duration = Mathf.Min(duration, clip.length - start);
        if (duration <= 0.05f)
        {
            ClearRequest(request.key, version);
            yield break;
        }

        pendingPreviewKey = string.Empty;
        activePreviewKey = request.key;
        previewAudioSource.clip = clip;
        previewAudioSource.time = start;
        previewAudioSource.volume = 0f;
        previewAudioSource.Play();

        float fade = Mathf.Min(Mathf.Max(0f, previewFadeSeconds), duration * 0.5f);
        yield return FadeVolume(0f, previewVolume, fade, version);
        float holdUntil = Time.unscaledTime + Mathf.Max(0f, duration - fade * 2f);
        while (Time.unscaledTime < holdUntil && previewAudioSource.isPlaying)
        {
            if (version != requestVersion) yield break;
            yield return null;
        }
        yield return FadeVolume(previewAudioSource.volume, 0f, fade, version);
        if (version == requestVersion)
        {
            StopAndReleaseClip();
            activePreviewKey = string.Empty;
            previewRoutine = null;
        }
    }

    private IEnumerator FadeOutAndReleaseCurrent(int version)
    {
        if (previewAudioSource != null && previewAudioSource.isPlaying && previewAudioSource.volume > 0f)
            yield return FadeVolume(previewAudioSource.volume, 0f, Mathf.Max(0f, previewFadeSeconds), version);
        StopAndReleaseClip();
        activePreviewKey = string.Empty;
    }

    private IEnumerator FadeVolume(float from, float to, float seconds, int version)
    {
        if (previewAudioSource == null) yield break;
        if (seconds <= 0f)
        {
            previewAudioSource.volume = to;
            yield break;
        }

        float started = Time.unscaledTime;
        while (Time.unscaledTime - started < seconds)
        {
            if (version != requestVersion) yield break;
            previewAudioSource.volume = Mathf.Lerp(from, to, (Time.unscaledTime - started) / seconds);
            yield return null;
        }
        previewAudioSource.volume = to;
    }

    private void ClearRequest(string key, int version)
    {
        if (version != requestVersion) return;
        if (string.Equals(pendingPreviewKey, key, StringComparison.OrdinalIgnoreCase))
            pendingPreviewKey = string.Empty;
        previewRoutine = null;
        StopAndReleaseClip();
    }

    private void StopAndReleaseClip()
    {
        if (previewAudioSource != null)
        {
            previewAudioSource.Stop();
            previewAudioSource.volume = 0f;
            previewAudioSource.clip = null;
        }
        if (loadedPreviewClip != null)
        {
            Destroy(loadedPreviewClip);
            loadedPreviewClip = null;
        }
    }
}
