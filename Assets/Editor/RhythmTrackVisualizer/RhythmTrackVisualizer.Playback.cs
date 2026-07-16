#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private void DrawTransportStrip()
    {
        Rect rect = GUILayoutUtility.GetRect(10f, 46f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(rect, new Color(0.10f, 0.10f, 0.12f));

        bool canUseEditorAudio = audioClip != null;
        bool canUseRuntimeAudio = Application.isPlaying && syncWithRunningGame && linkedGameController != null;
        bool canPlay = canUseEditorAudio || canUseRuntimeAudio;

        float y = rect.y + 8f;
        float x = rect.x + 10f;

        using (new EditorGUI.DisabledScope(!canPlay))
        {
            if (GUI.Button(new Rect(x, y, 82f, 28f), isPlaying ? "Pause" : "Play"))
            {
                if (isPlaying) PausePreview(); else PlayPreview();
            }
        }

        x += 88f;
        if (GUI.Button(new Rect(x, y, 68f, 28f), "Stop"))
            StopPreview();

        x += 78f;
        if (GUI.Button(new Rect(x, y, 34f, 28f), "-1s"))
            SeekPreview(currentTime - 1f);

        x += 38f;
        if (GUI.Button(new Rect(x, y, 34f, 28f), "+1s"))
            SeekPreview(currentTime + 1f);

        x += 46f;
        GUI.Label(new Rect(x, y + 5f, 96f, 20f), FormatTime(currentTime), EditorStyles.boldLabel);

        x += 96f;
        float duration = Mathf.Max(0.001f, ChartDuration);
        Rect sliderRect = new Rect(x, y + 5f, Mathf.Max(140f, rect.xMax - x - 270f), 20f);
        EditorGUI.BeginChangeCheck();
        float newTime = GUI.HorizontalSlider(sliderRect, currentTime, 0f, duration);
        if (EditorGUI.EndChangeCheck())
            SeekPreview(newTime);

        x = sliderRect.xMax + 10f;
        GUI.Label(new Rect(x, y + 5f, 96f, 20f), FormatTime(duration), EditorStyles.boldLabel);

        x += 104f;
        int newMode = GUI.Toolbar(new Rect(x, y, 154f, 28f), (int)mode, new[] { "Timeline", "Preview" });
        if (newMode != (int)mode)
            mode = (WorkspaceMode)newMode;
    }

    private void EditorUpdate()
    {
        if (Application.isPlaying && syncWithRunningGame && linkedGameController == null)
        {
            double now = EditorApplication.timeSinceStartup;
            if (now - lastControllerSearchTime > 1.0)
            {
                lastControllerSearchTime = now;
                FindRunningGameController();
            }
        }

        if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
        {
            currentTime = linkedGameController.SongTime;
            if (mode == WorkspaceMode.Timeline)
                FocusPlayheadInTimeline(false, false);
            RepaintAt30Fps();
            return;
        }

        if (!isPlaying)
            return;

        currentTime = playbackStartTime + (float)(EditorApplication.timeSinceStartup - editorStartTime);
        if (mode == WorkspaceMode.Timeline)
            FocusPlayheadInTimeline(false, false);
        if (chart != null && currentTime >= ChartDuration)
        {
            StopPreview();
            return;
        }

        RepaintAt30Fps();
    }

    private void RepaintAt30Fps()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now - lastRepaintTime >= 1.0 / 30.0)
        {
            lastRepaintTime = now;
            Repaint();
        }
    }

    private void HandleKeyboardShortcuts()
    {
        if (focusedWindow != this)
            return;

        Event e = Event.current;
        if (e == null || e.type != EventType.KeyDown)
            return;

        if (e.keyCode == KeyCode.Space)
        {
            if (isPlaying) PausePreview(); else PlayPreview();
            e.Use();
        }
    }

    private void FindRunningGameController()
    {
        linkedGameController = UnityEngine.Object.FindAnyObjectByType<RhythmGameController>();
        if (linkedGameController == null)
            Debug.LogWarning("No RhythmGameController found in the running scene.");
        else
            Debug.Log("Linked Track Visualizer to running RhythmGameController.");
    }

    private void PlayPreview()
    {
        if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
        {
            linkedGameController.EditorPlay();
            isPlaying = true;
            return;
        }

        if (audioClip == null)
        {
            Debug.LogError("Assign an AudioClip first.");
            return;
        }

        StopAllPreviewClips();
        int startSample = Mathf.FloorToInt(currentTime * audioClip.frequency);
        PlayClip(audioClip, startSample);
        playbackStartTime = currentTime;
        editorStartTime = EditorApplication.timeSinceStartup;
        isPlaying = true;
    }

    private void PausePreview()
    {
        if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
        {
            linkedGameController.EditorPause();
            isPlaying = false;
            return;
        }

        if (!isPlaying)
            return;

        currentTime = playbackStartTime + (float)(EditorApplication.timeSinceStartup - editorStartTime);
        StopAllPreviewClips();
        isPlaying = false;
        Repaint();
    }

    private void StopPreview()
    {
        if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
        {
            linkedGameController.EditorStop();
            currentTime = 0f;
            isPlaying = false;
            if (mode == WorkspaceMode.Timeline)
                FocusPlayheadInTimeline(true, true);
            Repaint();
            return;
        }

        StopAllPreviewClips();
        isPlaying = false;
        currentTime = 0f;
        playbackStartTime = 0f;
        if (mode == WorkspaceMode.Timeline)
            FocusPlayheadInTimeline(true, true);
        Repaint();
    }

    private void StopEditorPreview()
    {
        StopAllPreviewClips();
        isPlaying = false;
        playbackStartTime = 0f;
        Repaint();
    }

    private void SeekPreview(float newTime)
    {
        currentTime = Mathf.Clamp(newTime, 0f, Mathf.Max(0.001f, ChartDuration));
        if (mode == WorkspaceMode.Timeline)
            FocusPlayheadInTimeline(true, true);

        if (Application.isPlaying && syncWithRunningGame && linkedGameController != null)
        {
            linkedGameController.EditorSeek(currentTime);
            Repaint();
            return;
        }

        if (isPlaying)
            PlayPreview();

        Repaint();
    }

    private static void PlayClip(AudioClip clip, int startSample)
    {
        Assembly unityEditorAssembly = typeof(AudioImporter).Assembly;
        Type audioUtilType = unityEditorAssembly.GetType("UnityEditor.AudioUtil");
        if (audioUtilType == null)
        {
            Debug.LogError("Could not find UnityEditor.AudioUtil.");
            return;
        }

        MethodInfo method = audioUtilType.GetMethod("PlayPreviewClip", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);
        if (method == null)
            method = audioUtilType.GetMethod("PlayClip", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);

        if (method != null)
            method.Invoke(null, new object[] { clip, Mathf.Max(0, startSample), false });
        else
            Debug.LogError("Could not find UnityEditor.AudioUtil.PlayPreviewClip or PlayClip.");
    }

    private static void StopAllPreviewClips()
    {
        Assembly unityEditorAssembly = typeof(AudioImporter).Assembly;
        Type audioUtilType = unityEditorAssembly.GetType("UnityEditor.AudioUtil");
        if (audioUtilType == null)
            return;

        MethodInfo method = audioUtilType.GetMethod("StopAllPreviewClips", BindingFlags.Static | BindingFlags.Public);
        if (method == null)
            method = audioUtilType.GetMethod("StopAllClips", BindingFlags.Static | BindingFlags.Public);

        if (method != null)
            method.Invoke(null, null);
    }
}
#endif
