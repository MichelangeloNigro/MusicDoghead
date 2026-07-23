using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;

public partial class RhythmArcadeFlow
{
    private sealed class SongPreviewTarget
    {
        public string key;
        public AudioClip clip;
        public string audioPath;
        public float startSeconds = -1f;
        public float startNormalized = -1f;
        public float durationSeconds = -1f;
    }

    private Coroutine songPreviewRoutine;
    private AudioClip loadedPreviewClip;
    private string pendingPreviewKey = string.Empty;
    private string activePreviewKey = string.Empty;
    private int previewRequestVersion;

    private void EnsurePreviewAudioSource()
    {
        if (previewAudioSource == null || previewAudioSource == gameController?.audioSource)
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

    private void RequestSelectedSongPreview()
    {
        if (!enableSongPreviews || state is not (ScreenState.SingleSelection or ScreenState.PlaylistSelection or ScreenState.UserTrackSelection))
        {
            StopSongPreviewImmediate();
            return;
        }

        SongPreviewTarget target = ResolveSelectedPreviewTarget();
        if (target == null || string.IsNullOrWhiteSpace(target.key))
        {
            StopSongPreviewImmediate();
            return;
        }
        if (string.Equals(target.key, pendingPreviewKey, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(target.key, activePreviewKey, StringComparison.OrdinalIgnoreCase))
            return;

        previewRequestVersion++;
        pendingPreviewKey = target.key;
        if (songPreviewRoutine != null)
            StopCoroutine(songPreviewRoutine);
        songPreviewRoutine = StartCoroutine(ReplaceSongPreview(target, previewRequestVersion));
    }

    private SongPreviewTarget ResolveSelectedPreviewTarget()
    {
        if (userTracksTab)
        {
            if (userTracks.Count == 0) return null;
            UserTrackRecord track = userTracks[Mathf.Clamp(selectedUserTrack, 0, userTracks.Count - 1)];
            return track == null ? null : new SongPreviewTarget
            {
                key = CompanionUserTrackId(track),
                audioPath = track.audioPath,
                startSeconds = track.metadata?.previewStartSeconds ?? -1f,
                startNormalized = track.metadata?.previewStartNormalized ?? -1f,
                durationSeconds = track.metadata?.previewDurationSeconds ?? -1f
            };
        }

        string songName;
        if (playlistTab)
        {
            var playlists = GetPlaylists();
            if (playlists.Count == 0) return null;
            RhythmPlaylist playlist = playlists[Mathf.Clamp(selectedPlaylist, 0, playlists.Count - 1)];
            songName = ResolvePlaylistPreviewSong(playlist);
        }
        else
            songName = songNames.Count == 0 ? string.Empty : songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)];

        if (string.IsNullOrWhiteSpace(songName)) return null;
        var entries = GetEntriesForSong(songName);
        RhythmChartLibraryEntry entry = entries.FirstOrDefault(x => x?.song != null &&
            string.Equals(x.difficulty, GetSelectedDifficultyName(), StringComparison.OrdinalIgnoreCase)) ??
            entries.FirstOrDefault(x => x?.song != null);
        if (entry?.song == null) return null;
        RhythmTrackMetadata metadata = GetBuiltInMetadata(songName, entry);
        return new SongPreviewTarget
        {
            key = CompanionBuiltInTrackId(songName, entry),
            clip = entry.song,
            startSeconds = metadata?.previewStartSeconds ?? -1f,
            startNormalized = metadata?.previewStartNormalized ?? -1f,
            durationSeconds = metadata?.previewDurationSeconds ?? -1f
        };
    }

    private string ResolvePlaylistPreviewSong(RhythmPlaylist playlist)
    {
        if (playlist?.songNames == null) return string.Empty;
        string configured = playlist.previewTrackId?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(configured))
        {
            foreach (string candidate in songNames)
            {
                RhythmChartLibraryEntry entry = GetEntriesForSong(candidate).FirstOrDefault();
                RhythmTrackMetadata metadata = GetBuiltInMetadata(candidate, entry);
                if (string.Equals(candidate, configured, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(metadata?.id, configured, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(CompanionBuiltInTrackId(candidate, entry), configured, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
        }
        return playlist.songNames.FirstOrDefault(x => GetEntriesForSong(x).Any(entry => entry?.song != null)) ?? string.Empty;
    }

    private IEnumerator ReplaceSongPreview(SongPreviewTarget target, int requestVersion)
    {
        EnsurePreviewAudioSource();
        yield return FadeOutAndReleaseCurrentPreview(requestVersion);
        if (requestVersion != previewRequestVersion) yield break;

        float delayUntil = Time.unscaledTime + Mathf.Max(0f, previewSelectionDelaySeconds);
        while (Time.unscaledTime < delayUntil)
        {
            if (requestVersion != previewRequestVersion) yield break;
            yield return null;
        }

        AudioClip clip = target.clip;
        if (clip == null && !string.IsNullOrWhiteSpace(target.audioPath))
        {
            string uri;
            try { uri = new Uri(target.audioPath).AbsoluteUri; }
            catch { ClearPreviewRequest(target.key, requestVersion); yield break; }

            using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.MPEG);
            if (request.downloadHandler is DownloadHandlerAudioClip download)
                download.streamAudio = false;
            yield return request.SendWebRequest();
            if (requestVersion != previewRequestVersion) yield break;
            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("Song preview is unavailable: " + request.error, this);
                ClearPreviewRequest(target.key, requestVersion);
                yield break;
            }
            clip = DownloadHandlerAudioClip.GetContent(request);
            loadedPreviewClip = clip;
        }

        if (clip == null || clip.length <= 0.05f || requestVersion != previewRequestVersion)
        {
            ClearPreviewRequest(target.key, requestVersion);
            yield break;
        }

        float duration = target.durationSeconds > 0f ? target.durationSeconds : Mathf.Max(0.1f, previewDurationSeconds);
        float normalized = target.startNormalized >= 0f && target.startNormalized <= 1f
            ? target.startNormalized
            : previewStartNormalized >= 0f && previewStartNormalized <= 1f ? previewStartNormalized : 0.45f;
        float start = target.startSeconds >= 0f ? target.startSeconds : clip.length * normalized;
        start = Mathf.Clamp(start, 0f, Mathf.Max(0f, clip.length - 0.05f));
        duration = Mathf.Min(duration, clip.length - start);
        if (duration <= 0.05f)
        {
            ClearPreviewRequest(target.key, requestVersion);
            yield break;
        }

        pendingPreviewKey = string.Empty;
        activePreviewKey = target.key;
        previewAudioSource.clip = clip;
        previewAudioSource.time = start;
        previewAudioSource.volume = 0f;
        previewAudioSource.Play();

        float fade = Mathf.Min(Mathf.Max(0f, previewFadeSeconds), duration * 0.5f);
        yield return FadePreviewVolume(0f, previewVolume, fade, requestVersion);
        float holdUntil = Time.unscaledTime + Mathf.Max(0f, duration - fade * 2f);
        while (Time.unscaledTime < holdUntil && previewAudioSource.isPlaying)
        {
            if (requestVersion != previewRequestVersion) yield break;
            yield return null;
        }
        yield return FadePreviewVolume(previewAudioSource.volume, 0f, fade, requestVersion);
        if (requestVersion == previewRequestVersion)
        {
            StopAndReleasePreviewClip();
            activePreviewKey = string.Empty;
            songPreviewRoutine = null;
        }
    }

    private IEnumerator FadeOutAndReleaseCurrentPreview(int requestVersion)
    {
        if (previewAudioSource != null && previewAudioSource.isPlaying && previewAudioSource.volume > 0f)
            yield return FadePreviewVolume(previewAudioSource.volume, 0f, Mathf.Max(0f, previewFadeSeconds), requestVersion);
        StopAndReleasePreviewClip();
        activePreviewKey = string.Empty;
    }

    private IEnumerator FadePreviewVolume(float from, float to, float seconds, int requestVersion)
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
            if (requestVersion != previewRequestVersion) yield break;
            previewAudioSource.volume = Mathf.Lerp(from, to, (Time.unscaledTime - started) / seconds);
            yield return null;
        }
        previewAudioSource.volume = to;
    }

    private void ClearPreviewRequest(string key, int requestVersion)
    {
        if (requestVersion != previewRequestVersion) return;
        if (string.Equals(pendingPreviewKey, key, StringComparison.OrdinalIgnoreCase)) pendingPreviewKey = string.Empty;
        songPreviewRoutine = null;
        StopAndReleasePreviewClip();
    }

    private void StopSongPreviewImmediate()
    {
        previewRequestVersion++;
        if (songPreviewRoutine != null)
        {
            StopCoroutine(songPreviewRoutine);
            songPreviewRoutine = null;
        }
        pendingPreviewKey = string.Empty;
        activePreviewKey = string.Empty;
        StopAndReleasePreviewClip();
    }

    private void StopAndReleasePreviewClip()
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
