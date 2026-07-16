using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;
using UnityEngine.Video;

public partial class RhythmArcadeFlow
{
    private void ShowPauseMenu()
    {
        if (IsGameplayPaused) return;
        IsGameplayPaused = true;
        timeScaleBeforePause = Time.timeScale;
        Time.timeScale = 0f;
        if (gameController != null && gameController.audioSource != null) gameController.audioSource.Pause();
        selectedPauseItem = 0;
        if (volumeSlider != null) volumeSlider.SetValueWithoutNotify(AudioListener.volume);
        ShowOnly(ScreenState.Pause);
        DrawPauseMenu();
    }

    private void HandlePauseInput(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (up || down) { selectedPauseItem = Mod(selectedPauseItem + (down ? 1 : -1), pauseItems.Length); DrawPauseMenu(); Cycle("pause-item-" + (selectedPauseItem + 1)); }
        if (selectedPauseItem == 2 && (left || right)) { SetMasterVolume(AudioListener.volume + (right ? 0.05f : -0.05f)); DrawPauseMenu(); Cycle("pause-volume"); }
        if (back) { Back("pause-list"); ResumePausedGameplay(true); return; }
        if (!confirm) return;
        Submit("pause-item-" + (selectedPauseItem + 1));
        if (selectedPauseItem == 0) ResumePausedGameplay(true);
        else if (selectedPauseItem == 1) { ResumePausedGameplay(false); if (gameController != null) gameController.EditorStop(); CancelPlaylistSession(); ShowSingleTrackSelection(); }
        else if (selectedPauseItem == 3) ExitGame();
    }

    private void DrawPauseMenu()
    {
        if (pauseList == null) return;
        string[] labels = new string[pauseItems.Length];
        for (int i = 0; i < pauseItems.Length; i++) labels[i] = i == 2 ? "VOLUME   " + Mathf.RoundToInt(AudioListener.volume * 100f) + "%" : pauseItems[i];
        bool usedStaticItems = false;
        for (int i = 0; i < labels.Length; i++)
        {
            Label label = root != null ? root.Q<Label>("pause-item-" + (i + 1)) : null;
            if (label == null) continue;
            usedStaticItems = true;
            label.text = labels[i];
            label.EnableInClassList("active", i == selectedPauseItem);
            label.EnableInClassList("active-entry", i == selectedPauseItem);
        }
        if (volumeSlider != null) volumeSlider.SetValueWithoutNotify(AudioListener.volume);
        if (usedStaticItems) return;

        pauseList.Clear();
        for (int i = 0; i < pauseItems.Length; i++)
        {
            Label label = new Label(labels[i]);
            label.name = "pause-item-" + (i + 1);
            label.AddToClassList("pause-item");
            label.EnableInClassList("active", i == selectedPauseItem);
            pauseList.Add(label);
            if (i == 2) { volumeSlider = new Slider(0f, 1f) { name = "pause-volume" }; volumeSlider.SetValueWithoutNotify(AudioListener.volume); volumeSlider.RegisterValueChangedCallback(e => SetMasterVolume(e.newValue)); pauseList.Add(volumeSlider); }
        }
    }

    private void ResumePausedGameplay(bool returnToGame)
    {
        if (!IsGameplayPaused) return;
        Time.timeScale = timeScaleBeforePause;
        IsGameplayPaused = false;
        if (returnToGame) { if (gameController != null && gameController.audioSource != null) gameController.audioSource.UnPause(); ShowOnly(ScreenState.Hidden); }
    }

    private void SetMasterVolume(float value) { value = Mathf.Clamp01(value); AudioListener.volume = value; if (volumeSlider != null) volumeSlider.SetValueWithoutNotify(value); PlayerPrefs.SetFloat("MusicDoghead.MasterVolume", value); PlayerPrefs.Save(); }
    private void RestoreLeaderboards() { foreach (string name in songNames.Concat(GetPlaylists().Select(p => "PLAYLIST:" + p.name)).Distinct()) PlayerPrefs.DeleteKey(LeaderboardKey(name)); PlayerPrefs.Save(); }
    private static void ExitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    private void SetGameplayUiHidden(bool hidden)
    {
        if (gameplayUiToHideWhileArcadeScreenVisible == null) return;
        foreach (GameObject target in gameplayUiToHideWhileArcadeScreenVisible)
        {
            if (target == null || target == gameObject) continue;
            if (!cachedGameplayUiState.ContainsKey(target)) cachedGameplayUiState[target] = target.activeSelf;
            target.SetActive(hidden ? false : cachedGameplayUiState[target]);
        }
        if (!hidden) cachedGameplayUiState.Clear();
    }

    private void RefreshSongCatalog()
    {
        if (chartLibrary == null) chartLibrary = Resources.Load<RhythmChartLibrary>("RhythmChartLibrary");
        songNames.Clear();
        if (chartLibrary == null || chartLibrary.entries == null) return;
        songNames.AddRange(chartLibrary.entries.Where(x => x != null && x.chart != null).Select(GetEntrySongName).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
    }

    private List<RhythmChartLibraryEntry> GetEntriesForSong(string songName)
    {
        return chartLibrary == null || chartLibrary.entries == null ? new List<RhythmChartLibraryEntry>() : chartLibrary.entries.Where(x => x != null && x.chart != null && string.Equals(GetEntrySongName(x), songName, StringComparison.OrdinalIgnoreCase)).OrderBy(x => DifficultyOrder(x.difficulty)).ThenBy(x => x.difficulty, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string GetEntrySongName(RhythmChartLibraryEntry entry) { if (entry == null) return string.Empty; if (!string.IsNullOrWhiteSpace(entry.songName)) return entry.songName; if (entry.song != null) return entry.song.name; return entry.chart != null ? StripDifficultySuffix(entry.chart.name) : string.Empty; }
    private string GetCurrentSongName() { string source = TryGetLoadedChartSource(); if (!string.IsNullOrWhiteSpace(source)) return StripDifficultySuffix(System.IO.Path.GetFileNameWithoutExtension(source)); if (gameController != null && gameController.audioSource != null && gameController.audioSource.clip != null) return gameController.audioSource.clip.name; return gameController != null && gameController.chartJson != null ? StripDifficultySuffix(gameController.chartJson.name) : "UNKNOWN SONG"; }
    private string TryGetLoadedChartSource() { if (gameController == null) return string.Empty; PropertyInfo p = gameController.GetType().GetProperty("LoadedChart", BindingFlags.Instance | BindingFlags.Public); object loaded = p != null ? p.GetValue(gameController) : null; if (loaded == null) return string.Empty; FieldInfo f = loaded.GetType().GetField("source", BindingFlags.Instance | BindingFlags.Public); return f != null ? f.GetValue(loaded) as string ?? string.Empty : string.Empty; }

    private void AutoFindReferences()
    {
        if (document == null) document = GetComponent<PanelRenderer>();
        if (uiAnimator == null) uiAnimator = GetComponent<UiToolkitSpriteAnimator>();
        if (uiAnimator == null) uiAnimator = gameObject.AddComponent<UiToolkitSpriteAnimator>();
        if (pageTransitionAnimator == null) pageTransitionAnimator = GetComponent<UiToolkitPageTransitionAnimator>();
        if (pageTransitionAnimator == null) pageTransitionAnimator = gameObject.AddComponent<UiToolkitPageTransitionAnimator>();
        if (evolutionSystem == null) evolutionSystem = GetComponent<RhythmEvolutionSystem>() ?? FindAnyObjectByType<RhythmEvolutionSystem>();
        if (gameController == null) gameController = FindAnyObjectByType<RhythmGameController>();
        if (scoreSystem == null) scoreSystem = FindAnyObjectByType<RhythmScoreSystem>();
        if (characterRenderer == null && evolutionSystem != null) characterRenderer = evolutionSystem.GetComponentInChildren<SpriteRenderer>();
        if (characterRenderer == null) characterRenderer = FindAnyObjectByType<SpriteRenderer>();
        if (chartLibrary == null) chartLibrary = Resources.Load<RhythmChartLibrary>("RhythmChartLibrary");
    }

    private void AnimateResultCharacter()
    {
        if (characterImage == null || state == ScreenState.Hidden) return;
        float bob = Mathf.Sin(Time.unscaledTime * 2.2f) * 1.15f;
        float lean = Mathf.Sin(Time.unscaledTime * 1.3f) * 1.6f;
        characterImage.style.top = Length.Percent(state == ScreenState.GameOver ? 18f + bob : 22f + bob);
        characterImage.transform.rotation = Quaternion.Euler(0f, 0f, state == ScreenState.GameOver ? -5f + lean : lean);
    }

    private void TryResetEvolution() { if (evolutionSystem == null) return; MethodInfo method = evolutionSystem.GetType().GetMethod("ResetEvolution", BindingFlags.Instance | BindingFlags.Public); if (method != null) method.Invoke(evolutionSystem, null); }
    public void DebugShowSongSelection() { ShowSingleTrackSelection(); }
    public void DebugShowSingleTrackSelection() { ShowSingleTrackSelection(); }
    public void DebugShowPlaylistSelection() { ShowPlaylistSelection(); }
    public void DebugHideArcadeUi() { ShowOnly(ScreenState.Hidden); }
    public void DebugEndSongNow() { InvokeOptional(gameController, "DebugEndSongImmediately"); }
    public void DebugPerfectClearRemaining() { InvokeOptional(gameController, "DebugPerfectClearRemainingSong"); }
    public void DebugTriggerGameOver() { InvokeOptional(evolutionSystem, "DebugTriggerGameOver"); }
    public void DebugCycleForm() { InvokeOptional(evolutionSystem, "DebugCycleForm"); }
    public void DebugMaxCoupons() { InvokeOptional(scoreSystem, "DebugSetCouponsToMaximum"); }
    public void DebugResetCoupons() { InvokeOptional(scoreSystem, "DebugResetCoupons"); }
    private static void InvokeOptional(object target, string methodName) { if (target != null) target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(target, null); }

    private KeyCode GetConfirmKey() { return gameController != null ? gameController.buttonAKey : KeyCode.Z; }
    private KeyCode GetBackKey() { return gameController != null ? gameController.buttonBKey : KeyCode.X; }
    private KeyCode GetUpKey() { return gameController != null ? gameController.upKey : KeyCode.UpArrow; }
    private KeyCode GetDownKey() { return gameController != null ? gameController.downKey : KeyCode.DownArrow; }
    private string FormatControlPrompt(string prompt) { return string.IsNullOrWhiteSpace(prompt) ? string.Empty : prompt.Replace("A:", GetKeyDisplayName(GetConfirmKey()) + ":").Replace("B:", GetKeyDisplayName(GetBackKey()) + ":"); }
    private static string GetKeyDisplayName(KeyCode key) { switch (key) { case KeyCode.UpArrow: return "UP"; case KeyCode.DownArrow: return "DOWN"; case KeyCode.LeftArrow: return "LEFT"; case KeyCode.RightArrow: return "RIGHT"; case KeyCode.Return: return "ENTER"; default: return key.ToString().ToUpperInvariant(); } }
    private string GetSubmittedName() { if (nameCharacterIndices == null || nameCharacterIndices.Length == 0) return string.Empty; string alphabet = GetNameAlphabet(); return new string(nameCharacterIndices.Select(i => alphabet[Mathf.Clamp(i, 0, alphabet.Length - 1)]).ToArray()); }
    private string GetNameAlphabet() { return string.IsNullOrEmpty(nameCharacters) ? DefaultNameCharacters : nameCharacters; }

    private static void SetStaticRows(VisualElement container, string rowPrefix, IReadOnlyList<string> rows)
    {
        if (container == null) return;
        bool foundStaticRows = false;
        for (int i = 1; i <= 20; i++)
        {
            Label label = container.Q<Label>(rowPrefix + "-" + i);
            if (label == null) continue;
            foundStaticRows = true;
            bool visible = rows != null && i <= rows.Count;
            label.text = visible ? rows[i - 1] : string.Empty;
            label.EnableInClassList("hidden-row", !visible);
            label.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }
        if (foundStaticRows) return;
        container.Clear();
        if (rows == null) return;
        foreach (string row in rows) container.Add(LabelWithClass(row, "selection-item"));
    }

    private void SetText(string name, string value)
    {
        string text = value ?? string.Empty;
        Label label = root != null ? root.Q<Label>(name) : null;
        if (label == null) label = root != null ? (root.Q<Label>(name + "-text") ?? root.Q<Label>(name + "-label")) : null;
        if (label == null && root != null)
        {
            VisualElement element = root.Q<VisualElement>(name);
            label = element != null ? (element.Q<Label>(name + "-text") ?? element.Q<Label>(name + "-label") ?? element.Q<Label>(className: "ui-text") ?? element.Q<Label>(className: "wheel-button-text") ?? element.Q<Label>()) : null;
        }
        if (label != null) label.text = text;
    }

    private static Label LabelWithClass(string text, string className) { Label label = new Label(text); label.AddToClassList(className); return label; }
    private static int Mod(int value, int count) { return count <= 0 ? 0 : (value % count + count) % count; }
    private static int DifficultyOrder(string value) { switch ((value ?? string.Empty).ToLowerInvariant()) { case "easy": return 0; case "medium": return 1; case "hard": return 2; default: return 3; } }
    private static string StripDifficultySuffix(string value) { if (string.IsNullOrWhiteSpace(value)) return string.Empty; string result = value.Trim(); foreach (string suffix in new[] { "_easy", "_medium", "_hard", " easy", " medium", " hard" }) if (result.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return result.Substring(0, result.Length - suffix.Length).Trim(); return result; }
    private static string LeaderboardKey(string song) { string safe = string.IsNullOrWhiteSpace(song) ? "UNKNOWN" : song.Replace("/", "_").Replace("\\", "_"); return "MusicDoghead.Leaderboard." + safe; }
    private static List<ScoreEntry> LoadScores(string song) { string json = PlayerPrefs.GetString(LeaderboardKey(song), string.Empty); if (string.IsNullOrEmpty(json)) return new List<ScoreEntry>(); try { ScoreTable table = JsonUtility.FromJson<ScoreTable>(json); return table != null && table.entries != null ? table.entries : new List<ScoreEntry>(); } catch { return new List<ScoreEntry>(); } }
    private static bool SaveScore(string song, string playerName, int score)
    {
        List<ScoreEntry> scores = LoadScores(song);
        int previousBest = scores.Count > 0 ? scores.Max(x => x.score) : -1;
        scores.Add(new ScoreEntry { name = string.IsNullOrWhiteSpace(playerName) ? "AAAAA" : playerName, score = score });
        scores = scores.OrderByDescending(x => x.score).ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        PlayerPrefs.SetString(LeaderboardKey(song), JsonUtility.ToJson(new ScoreTable { entries = scores }));
        PlayerPrefs.Save();
        return score > previousBest;
    }
}
