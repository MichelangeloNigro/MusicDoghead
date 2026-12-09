using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public partial class RhythmGameController
{
    private void StartSong(bool resetScore = true)
    {
        if (audioSource == null)
        {
            Debug.LogError("No AudioSource assigned.");
            return;
        }

        if (chart == null)
        {
            Debug.LogError("No chart loaded.");
            return;
        }

        if (!runtimeStatePrepared || preparedResetScore != resetScore)
            ResetRuntimeState(resetScore);

        runtimeStatePrepared = false;
        ApplyAudioTime(0f);
        audioPlayedThisRun = false;
        audioSource.Play();
        started = true;
        songEndRaised = false;
        SongStarted?.Invoke();
    }

    public bool IsStarted => started;

    public float SongTime
    {
        get
        {
            if (audioSource == null)
                return 0f;

            return audioSource.time;
        }
    }

    public float SongDuration
    {
        get
        {
            if (audioSource == null || audioSource.clip == null)
                return 0f;

            return audioSource.clip.length;
        }
    }

    public void PlayChart(TextAsset newChart, AudioClip songClip)
    {
        PlayChartInternal(newChart, songClip, true);
    }

    /// <summary>Loads a chart and audio clip without starting playback.</summary>
    public bool PrepareChart(TextAsset newChart, AudioClip songClip, bool resetScore = true)
    {
        if (newChart == null || audioSource == null)
            return false;

        if (chartJson == newChart && chart != null && (songClip == null || audioSource.clip == songClip))
        {
            if (audioSource.clip == null)
                return false;

            PrepareRuntimeAndAudio(resetScore);
            return true;
        }

        audioSource.Stop();
        chartJson = newChart;

        LoadChart();
        // An explicitly selected clip (including a runtime-loaded User Track MP3)
        // must take precedence over editor-only chart-source auto detection.
        if (songClip != null)
            audioSource.clip = songClip;
        if (chart == null || audioSource.clip == null)
        {
            Debug.LogError("The selected chart or its AudioClip could not be loaded.", this);
            return false;
        }

        PrepareRuntimeAndAudio(resetScore);
        return true;
    }

    private void PrepareRuntimeAndAudio(bool resetScore)
    {
        if (audioSource != null)
        {
            audioSource.Stop();
            ApplyAudioTime(0f);
        }
        started = false;

        ResetRuntimeState(resetScore);
        runtimeStatePrepared = true;
        preparedResetScore = resetScore;

        // Music clips are imported without preloaded audio data. Decode/load them
        // during the camera pre-roll instead of making AudioSource.Play do that work
        // on the first audible frame.
        if (audioSource.clip.loadState == AudioDataLoadState.Unloaded)
            audioSource.clip.LoadAudioData();
    }

    /// <summary>Begins playback of the chart loaded by <see cref="PrepareChart"/>.</summary>
    public bool StartPreparedChart(bool resetScore = true)
    {
        if (chart == null || audioSource == null || audioSource.clip == null)
            return false;

        StartSong(resetScore);
        return started;
    }

    public void PlayChartContinuingScore(TextAsset newChart, AudioClip songClip)
    {
        // Playlist tracks are scored individually. Evolution/session state lives
        // outside the controller and remains intact while scoring starts fresh.
        PlayChartInternal(newChart, songClip, true);
    }

    private void PlayChartInternal(TextAsset newChart, AudioClip songClip, bool resetScore)
    {
        if (PrepareChart(newChart, songClip, resetScore))
            StartPreparedChart(resetScore);
    }

    public void StopForGameOver()
    {
        if (audioSource != null)
        {
            audioSource.Stop();
            ApplyAudioTime(0f);
        }

        for (int i = activeObstacles.Count - 1; i >= 0; i--)
            if (activeObstacles[i] != null)
                Destroy(activeObstacles[i].gameObject);

        activeObstacles.Clear();
        nextEventIndex = 0;
        LastResolvedSongTime = 0f;
        CurrentSection = null;
        started = false;
        runtimeStatePrepared = false;
        songEndRaised = true;
        SongStopped?.Invoke();
    }

    public void EditorPlay()
    {
        if (audioSource == null)
            return;

        if (chart == null)
            LoadChart();

        if (chart == null)
            return;

        if (!started)
        {
            float resumeTime = Mathf.Clamp(audioSource.time, 0f, SongDuration);
            ResetRuntimeState();
            ApplyAudioTime(resumeTime);
            RebuildStateAtTime(resumeTime);
            UpdateCurrentSection(resumeTime);
            started = true;
            songEndRaised = false;
        }

        audioSource.Play();
        songEndRaised = false;
        SongStarted?.Invoke();
    }

    public void EditorPause()
    {
        if (audioSource == null)
            return;

        audioSource.Pause();
    }

    public void EditorStop()
    {
        if (audioSource == null)
            return;

        audioSource.Stop();
        ApplyAudioTime(0f);

        ResetRuntimeState();
        runtimeStatePrepared = false;
        CurrentSection = null;
        UpdateCurrentSection(0f);
        started = false;
        SongStopped?.Invoke();
    }

    public void EditorSeek(float time)
    {
        if (audioSource == null)
            return;

        if (chart == null)
            LoadChart();

        bool wasPlaying = audioSource.isPlaying;
        bool shouldRemainStarted = started || wasPlaying;

        time = Mathf.Clamp(time, 0f, SongDuration);

        // Stop before setting the time so play-mode scrubbing changes the audible
        // runtime AudioSource instead of fighting the old playhead for a frame.
        audioSource.Stop();
        ApplyAudioTime(time);

        ResetRuntimeState();
        RebuildStateAtTime(time);
        UpdateCurrentSection(time);

        started = shouldRemainStarted;
        songEndRaised = false;

        if (wasPlaying)
        {
            audioSource.Play();
            SongStarted?.Invoke();
        }
        else
        {
            audioSource.Pause();
        }
    }

    private void ApplyAudioTime(float time)
    {
        if (audioSource == null)
            return;

        if (audioSource.clip != null)
            time = Mathf.Clamp(time, 0f, Mathf.Max(0f, audioSource.clip.length - 0.001f));
        else
            time = Mathf.Max(0f, time);

        try
        {
            audioSource.time = time;
        }
        catch (Exception)
        {
            if (audioSource.clip == null)
                return;
        }

        if (audioSource.clip == null)
            return;

        try
        {
            int sample = Mathf.Clamp(
                Mathf.RoundToInt(time * audioSource.clip.frequency),
                0,
                Mathf.Max(0, audioSource.clip.samples - 1)
            );
            audioSource.timeSamples = sample;
        }
        catch (Exception)
        {
            // Some compressed/streaming clips do not allow setting timeSamples.
            // In that case AudioSource.time above is the authoritative seek.
        }
    }


    private void ResetRuntimeState(bool resetScore = true)
    {
        nextEventIndex = 0;
        songEndRaised = false;
        LastResolvedSongTime = 0f;
        audioPlayedThisRun = false;
    
        for (int i = activeObstacles.Count - 1; i >= 0; i--)
        {
            if (activeObstacles[i] != null)
                Destroy(activeObstacles[i].gameObject);
        }

        activeObstacles.Clear();

        if (resetScore && scoreSystem != null)
            scoreSystem.ResetScore();
    }

    private void RebuildStateAtTime(float songTime)
    {
        if (chart == null || chart.eventsPerTime == null)
            return;

        nextEventIndex = 0;

        while (nextEventIndex < chart.eventsPerTime.Count)
        {
            RhythmEvent rhythmEvent = chart.eventsPerTime[nextEventIndex];

            float eventTravelTime = GetTravelTimeForEvent(rhythmEvent);
            float spawnTime = rhythmEvent.time - eventTravelTime;

            if (rhythmEvent.time < songTime)
            {
                nextEventIndex++;
                continue;
            }

            if (spawnTime <= songTime && songTime <= rhythmEvent.time + badWindow)
            {
                SpawnObstacle(rhythmEvent);
            }

            if (spawnTime > songTime)
                break;

            nextEventIndex++;
        }

        UpdateActiveObstacles(songTime);
    }
}
