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
        else if (selectedPauseItem == 1)
        {
            bool stoppingPlaylist = playlistTrackIndex >= 0 && playlistQueue.Count > 0;
            ResumePausedGameplay(false);
            if (stoppingPlaylist) HandleStoppedPlaylist();
            else
            {
                CompleteRunHistory(RunEndReason.Quit);
                if (gameController != null) gameController.EditorStop();
                CancelPlaylistSession();
                if (activeTrackIsUser) ShowUserTrackSelection(); else ShowSingleTrackSelection();
            }
        }
        else if (selectedPauseItem == 3) { CompleteRunHistory(RunEndReason.Quit); ExitGame(); }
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
    private void RestoreLeaderboards()
    {
        BeginRestoreLeaderboardPasswordGate();
    }

    private void BeginRestoreLeaderboardPasswordGate()
    {
        restoreLeaderboardPasswordBuffer = string.Empty;
        restoreLeaderboardPasswordStartedAt = Time.unscaledTime;

        if (string.IsNullOrWhiteSpace(restoreLeaderboardPassword))
        {
            awaitingRestoreLeaderboardPassword = false;
            SetText("options-status", "RESTORE DISABLED: SET ADMIN CODE ON FLOW MANAGER");
            PlayRestoreLeaderboardInvalidFeedback();
            return;
        }

        awaitingRestoreLeaderboardPassword = true;
        SetText("options-status", "ENTER ADMIN CODE, THEN PRESS ENTER");
        SetText("options-prompt", "TYPE ADMIN CODE SILENTLY    ENTER: CONFIRM    B / ESC: CANCEL");
    }

    private void HandleRestoreLeaderboardPasswordInput()
    {
        if (state != ScreenState.Options)
        {
            CancelRestoreLeaderboardPasswordGate(string.Empty);
            return;
        }

        if (Time.unscaledTime - restoreLeaderboardPasswordStartedAt >= Mathf.Max(5f, restoreLeaderboardPasswordTimeoutSeconds))
        {
            CancelRestoreLeaderboardPasswordGate("RESTORE CANCELLED");
            return;
        }

        if (Input.GetKeyDown(GetBackKey()) || Input.GetKeyDown(KeyCode.Escape))
        {
            CancelRestoreLeaderboardPasswordGate("RESTORE CANCELLED");
            Back("options-wheel-active");
            Debounce();
            return;
        }

        string typed = Input.inputString ?? string.Empty;
        for (int i = 0; i < typed.Length; i++)
        {
            char c = typed[i];
            if (c == '\b')
            {
                if (restoreLeaderboardPasswordBuffer.Length > 0)
                    restoreLeaderboardPasswordBuffer = restoreLeaderboardPasswordBuffer.Substring(0, restoreLeaderboardPasswordBuffer.Length - 1);
                continue;
            }
            if (c == '\n' || c == '\r' || char.IsControl(c))
                continue;
            if (restoreLeaderboardPasswordBuffer.Length < 32)
                restoreLeaderboardPasswordBuffer += c;
        }

        if (!Input.GetKeyDown(KeyCode.Return) && !Input.GetKeyDown(KeyCode.KeypadEnter))
            return;

        bool matches = restoreLeaderboardPasswordCaseSensitive
            ? string.Equals(restoreLeaderboardPasswordBuffer, restoreLeaderboardPassword, StringComparison.Ordinal)
            : string.Equals(restoreLeaderboardPasswordBuffer, restoreLeaderboardPassword, StringComparison.OrdinalIgnoreCase);

        if (!matches)
        {
            restoreLeaderboardPasswordBuffer = string.Empty;
            restoreLeaderboardPasswordStartedAt = Time.unscaledTime;
            SetText("options-status", "INVALID ADMIN CODE");
            PlayRestoreLeaderboardInvalidFeedback();
            Debounce();
            return;
        }

        awaitingRestoreLeaderboardPassword = false;
        restoreLeaderboardPasswordBuffer = string.Empty;
        RestoreLeaderboardsNow();
        SetText("options-status", "LEADERBOARDS RESTORED");
        SetText("options-prompt", "UP / DOWN: CHOOSE    LEFT / RIGHT: VOLUME    A: APPLY    B: BACK");
        Submit("options-wheel-active");
        Debounce();
    }

    private void CancelRestoreLeaderboardPasswordGate(string status)
    {
        awaitingRestoreLeaderboardPassword = false;
        restoreLeaderboardPasswordBuffer = string.Empty;
        if (!string.IsNullOrWhiteSpace(status))
            SetText("options-status", status);
        SetText("options-prompt", "UP / DOWN: CHOOSE    LEFT / RIGHT: VOLUME    A: APPLY    B: BACK");
    }

    private void PlayRestoreLeaderboardInvalidFeedback()
    {
        // Invalid() expects a UI element name string, not the VisualElement instance.
        // Passing the options active element also triggers the persistent character invalid feedback.
        Invalid("options-wheel-active");
    }

    private void RestoreLeaderboardsNow()
    {
        IEnumerable<string> legacyNames = songNames.Concat(GetPlaylists().Select(p => "PLAYLIST:" + p.name)).Concat(userTracks.Select(t => t.LeaderboardName));
        IEnumerable<string> stableIds = songNames.Select(song => CompanionBuiltInTrackId(song, GetEntriesForSong(song).FirstOrDefault()))
            .Concat(GetPlaylists().Select(p => "playlist:" + p.name))
            .Concat(userTracks.Select(CompanionUserTrackId));
        foreach (string name in legacyNames.Concat(stableIds).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (string difficulty in new[] { "easy", "medium", "hard" })
                PlayerPrefs.DeleteKey(LeaderboardKey(name, difficulty));
            PlayerPrefs.DeleteKey(LegacyLeaderboardKey(name));
        }
        PlayerPrefs.Save();
    }
    private static void ExitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    private void SetGameplayUiHidden(bool hidden)
    {
        if (gameplayUiToHideWhileArcadeScreenVisible != null)
        {
            foreach (GameObject target in gameplayUiToHideWhileArcadeScreenVisible)
            {
                if (target == null || target == gameObject) continue;
                if (!cachedGameplayUiState.ContainsKey(target)) cachedGameplayUiState[target] = target.activeSelf;
                target.SetActive(hidden ? false : cachedGameplayUiState[target]);
            }
        }

        if (!hidden)
        {
            cachedGameplayUiState.Clear();
            HidePersistentPageCharacterNow();
        }
        else if (state == ScreenState.HighScoreCinematic || state == ScreenState.TrackStarting)
        {
            HidePersistentPageCharacterNow();
        }
    }

    private void LateUpdate()
    {
        // UiToolkitPageTransitionAnimator updates the persistent character every frame.
        // During gameplay the arcade flow state is Hidden, so keep the character suppressed
        // at the end of the frame without disabling its PanelRenderer. Disabling the renderer
        // caused it to fail to come back on pause, gameover, and leaderboard screens.
        if (state == ScreenState.Hidden || state == ScreenState.TrackStarting)
            HidePersistentPageCharacterNow();
    }

    private void HidePersistentPageCharacterNow()
    {
        if (pageTransitionAnimator == null)
            return;

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type animatorType = pageTransitionAnimator.GetType();

        // Prefer a real suppression API if the animator has one. Do not call generic
        // HidePersistentCharacterNow here because older versions implemented that by
        // disabling the PanelRenderer, which is exactly what made the character fail to return.
        MethodInfo suppress = animatorType.GetMethod("SetPersistentCharacterSuppressed", flags);
        if (suppress != null)
        {
            ParameterInfo[] parameters = suppress.GetParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType == typeof(bool))
            {
                suppress.Invoke(pageTransitionAnimator, new object[] { true });
                return;
            }
        }

        MethodInfo setVisible = animatorType.GetMethod("SetPersistentCharacterVisible", flags);
        if (setVisible != null)
        {
            ParameterInfo[] parameters = setVisible.GetParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType == typeof(bool))
            {
                setVisible.Invoke(pageTransitionAnimator, new object[] { false });
                return;
            }
        }

        // Current animator fallback: hide only the drawable element. Keep the independent
        // PanelRenderer alive so it can receive reload callbacks and be reused by the next page.
        FieldInfo elementField = animatorType.GetField("persistentCharacterElement", flags);
        if (elementField != null && elementField.GetValue(pageTransitionAnimator) is VisualElement persistentElement)
            HideVisualElement(persistentElement);

        FieldInfo rootField = animatorType.GetField("persistentCharacterRoot", flags);
        if (rootField != null && rootField.GetValue(pageTransitionAnimator) is VisualElement persistentRoot)
            persistentRoot.style.opacity = 0f;

        SetEmbeddedPageCharactersVisible(false);
    }

    private void ShowPersistentPageCharacterForArcadeScreen()
    {
        if (pageTransitionAnimator == null)
            return;
        if (state == ScreenState.Hidden || state == ScreenState.HighScoreCinematic || state == ScreenState.TrackStarting)
            return;

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type animatorType = pageTransitionAnimator.GetType();

        // Make sure the independent renderer exists and is active. This also repairs the case
        // where the renderer GameObject was accidentally included in gameplayUiToHideWhileArcadeScreenVisible.
        FieldInfo rendererField = animatorType.GetField("persistentCharacterRenderer", flags);
        if (rendererField != null && rendererField.GetValue(pageTransitionAnimator) is PanelRenderer persistentRenderer)
        {
            if (persistentRenderer.gameObject != null && !persistentRenderer.gameObject.activeSelf)
                persistentRenderer.gameObject.SetActive(true);
            persistentRenderer.enabled = true;
        }

        // Prefer a real unsuppress API if available.
        MethodInfo suppress = animatorType.GetMethod("SetPersistentCharacterSuppressed", flags);
        if (suppress != null)
        {
            ParameterInfo[] parameters = suppress.GetParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType == typeof(bool))
            {
                suppress.Invoke(pageTransitionAnimator, new object[] { false });
                SetEmbeddedPageCharactersVisible(true);
                return;
            }
        }

        foreach (string methodName in new[]
        {
            "ShowPersistentCharacterNow",
            "ShowPersistentPageCharacterNow",
            "ShowPersistentCharacterForArcadeScreen",
            "EnsurePersistentCharacterVisible"
        })
        {
            MethodInfo method = animatorType.GetMethod(methodName, flags);
            if (method != null && method.GetParameters().Length == 0)
            {
                method.Invoke(pageTransitionAnimator, null);
                SetEmbeddedPageCharactersVisible(true);
                return;
            }
        }

        // Current animator exposes RefreshPersistentCharacter. It calls EnsurePersistentCharacterRenderer(),
        // reapplies page settings, restarts idle, and restores embedded fallbacks when needed.
        MethodInfo refresh = animatorType.GetMethod("RefreshPersistentCharacter", flags);
        if (refresh != null && refresh.GetParameters().Length == 0)
            refresh.Invoke(pageTransitionAnimator, null);

        FieldInfo rootField = animatorType.GetField("persistentCharacterRoot", flags);
        if (rootField != null && rootField.GetValue(pageTransitionAnimator) is VisualElement persistentRoot)
        {
            persistentRoot.visible = true;
            persistentRoot.style.display = DisplayStyle.Flex;
            persistentRoot.style.visibility = Visibility.Visible;
            persistentRoot.style.opacity = 1f;
        }

        FieldInfo elementField = animatorType.GetField("persistentCharacterElement", flags);
        if (elementField != null && elementField.GetValue(pageTransitionAnimator) is VisualElement persistentElement)
            ShowVisualElement(persistentElement);

        SetEmbeddedPageCharactersVisible(true);
    }

    private static void HideVisualElement(VisualElement element)
    {
        if (element == null)
            return;
        element.visible = false;
        element.style.display = DisplayStyle.None;
        element.style.visibility = Visibility.Hidden;
        element.style.opacity = 0f;
    }

    private static void ShowVisualElement(VisualElement element)
    {
        if (element == null)
            return;
        element.visible = true;
        element.style.display = DisplayStyle.Flex;
        element.style.visibility = Visibility.Visible;
        element.style.opacity = 1f;
    }

    private void SetEmbeddedPageCharactersVisible(bool visible)
    {
        if (root == null)
            return;

        DisplayStyle display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        root.Query<VisualElement>(className: "page-menu-character-slot").ForEach(x => x.style.display = display);
        root.Query<VisualElement>(className: "menu-character-slot").ForEach(x => x.style.display = display);
        root.Query<VisualElement>(className: "character-stage").ForEach(x => x.style.display = display);

        string[] names =
        {
            "clear-character-sprite",
            "gameover-character-sprite",
            "result-character",
            "leaderboard-character-slot"
        };

        for (int i = 0; i < names.Length; i++)
        {
            VisualElement element = root.Q<VisualElement>(names[i]);
            if (element != null)
                element.style.display = display;
        }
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
        if (characterPresentation == null && evolutionSystem != null) characterPresentation = evolutionSystem.GetComponentInChildren<RhythmCharacterPresentation>();
        if (characterPresentation == null) characterPresentation = FindAnyObjectByType<RhythmCharacterPresentation>();
        if (characterRenderer == null && characterPresentation != null) characterRenderer = characterPresentation.CharacterRenderer;
        if (characterRenderer == null && evolutionSystem != null) characterRenderer = evolutionSystem.GetComponentInChildren<SpriteRenderer>();
        if (characterRenderer == null) characterRenderer = FindAnyObjectByType<SpriteRenderer>();
        if (chartLibrary == null) chartLibrary = Resources.Load<RhythmChartLibrary>("RhythmChartLibrary");
        if (companionServer == null) companionServer = GetComponent<CompanionServerManager>();
        if (companionServer == null) companionServer = gameObject.AddComponent<CompanionServerManager>();
        companionServer.Bind(this);
    }

    [ContextMenu("Find Child Managers")]
    private void FindChildManagers()
    {
        judgementCallouts ??= GetComponentInChildren<RhythmJudgementCalloutManager>(true);
        songPreview ??= GetComponentInChildren<RhythmSongPreviewManager>(true);
        qrPlayerDisplay ??= GetComponentInChildren<RhythmQrPlayerDisplayManager>(true);
        menuContent ??= GetComponentInChildren<RhythmMenuContentManager>(true);

        judgementCallouts?.ConfigureRuntimeReferences(
            scoreSystem, characterRenderer, characterPresentation, gameController);
        songPreview?.EnsureAudioSource(gameController != null ? gameController.audioSource : null);
        qrPlayerDisplay?.Bind(root, companionServer);
        if (menuContent != null)
            CacheInformationPageElements();
    }

    private void WarnForMissingFlowManagers()
    {
        if (judgementCallouts == null)
            Debug.LogWarning("RhythmArcadeFlow: no RhythmJudgementCalloutManager assigned; judgement callouts are disabled.", this);
        if (songPreview == null)
            Debug.LogWarning("RhythmArcadeFlow: no RhythmSongPreviewManager assigned; song and title-attract preview audio are disabled.", this);
        if (qrPlayerDisplay == null)
            Debug.LogWarning("RhythmArcadeFlow: no RhythmQrPlayerDisplayManager assigned; the Unity QR/player card is disabled. Phone-free play remains available.", this);
        if (menuContent == null)
            Debug.LogWarning("RhythmArcadeFlow: no RhythmMenuContentManager assigned; dog tips, attract/idle content, How To Play, and About content are disabled.", this);
    }

    private void AnimateResultCharacter()
    {
        RefreshCharacterSprite();
        if (characterImage == null || (state != ScreenState.Clear && state != ScreenState.GameOver)) return;
        float bob = Mathf.Sin(Time.unscaledTime * 2.2f) * 1.15f;
        float lean = Mathf.Sin(Time.unscaledTime * 1.3f) * 1.6f;
        characterImage.style.top = Length.Percent(state == ScreenState.GameOver ? 18f + bob : 22f + bob);
        characterImage.transform.rotation = Quaternion.Euler(0f, 0f, state == ScreenState.GameOver ? -5f + lean : lean);
    }

    private void RefreshCharacterSprite()
    {
        if (characterImage == null || characterRenderer == null)
            return;

        Sprite sprite = characterRenderer.sprite;
        characterImage.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
        characterImage.style.unityBackgroundImageTintColor = Color.white;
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
    private static string LegacyLeaderboardKey(string song) { string safe = string.IsNullOrWhiteSpace(song) ? "UNKNOWN" : song.Replace("/", "_").Replace("\\", "_"); return "MusicDoghead.Leaderboard." + safe; }
    private static string LeaderboardKey(string song, string difficulty) { return LegacyLeaderboardKey(song) + "." + RhythmChartGenerationDefaults.NormalizeDifficulty(difficulty); }
    private static List<ScoreEntry> LoadScores(string trackId, string difficulty, string legacyLeaderboardName = null)
    {
        string key = LeaderboardKey(trackId, difficulty);
        string json = PlayerPrefs.GetString(key, string.Empty);
        if (string.IsNullOrEmpty(json) && !string.IsNullOrWhiteSpace(legacyLeaderboardName) && !string.Equals(trackId, legacyLeaderboardName, StringComparison.OrdinalIgnoreCase))
        {
            json = PlayerPrefs.GetString(LeaderboardKey(legacyLeaderboardName, difficulty), string.Empty);
            if (!string.IsNullOrEmpty(json))
            {
                PlayerPrefs.SetString(key, json);
                PlayerPrefs.Save();
            }
        }
        if (string.IsNullOrEmpty(json)) return new List<ScoreEntry>();
        try
        {
            ScoreTable table = JsonUtility.FromJson<ScoreTable>(json);
            return table != null && table.entries != null
                ? table.entries
                    .Where(x => x != null)
                    .Select(x => new ScoreEntry
                    {
                        name = string.IsNullOrWhiteSpace(x.name) ? "AAAAA" : x.name.Trim().ToUpperInvariant(),
                        score = x.score,
                        timestampUtc = x.timestampUtc ?? string.Empty,
                        runId = x.runId ?? string.Empty,
                        wasQrRegistered = x.wasQrRegistered
                    })
                    .OrderByDescending(x => x.score)
                    .ThenBy(x => x.timestampUtc, StringComparer.Ordinal)
                    .ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : new List<ScoreEntry>();
        }
        catch { return new List<ScoreEntry>(); }
    }

    private static List<ScoreEntry> BestScorePerPlayer(IEnumerable<ScoreEntry> scores)
    {
        return (scores ?? Enumerable.Empty<ScoreEntry>())
            .GroupBy(x => string.IsNullOrWhiteSpace(x.name) ? "AAAAA" : x.name.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(x => x.score).ThenBy(x => x.timestampUtc, StringComparer.Ordinal).First())
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static ScoreSaveResult SaveScore(string trackId, string difficulty, string playerName, int score, string legacyLeaderboardName = null, bool wasQrRegistered = false)
    {
        string safeName = string.IsNullOrWhiteSpace(playerName) ? "AAAAA" : playerName.Trim().ToUpperInvariant();
        List<ScoreEntry> previousScores = LoadScores(trackId, difficulty, legacyLeaderboardName);
        int previousGlobalBest = previousScores.Count > 0 ? previousScores[0].score : -1;
        int previousPersonalBest = previousScores.Where(x => string.Equals(x.name, safeName, StringComparison.OrdinalIgnoreCase)).Select(x => x.score).DefaultIfEmpty(-1).Max();
        bool isGlobalBest = score > previousGlobalBest;
        bool isPersonalBest = score > previousPersonalBest;

        List<ScoreEntry> scores = previousScores.ToList();
        bool isExactDuplicate = scores.Any(x =>
            string.Equals(x.name?.Trim(), safeName, StringComparison.OrdinalIgnoreCase) &&
            x.score == score);
        if (!isExactDuplicate)
        {
            scores.Add(new ScoreEntry
            {
                name = safeName,
                score = score,
                timestampUtc = DateTime.UtcNow.ToString("O"),
                runId = Guid.NewGuid().ToString("N"),
                wasQrRegistered = wasQrRegistered
            });
        }
        scores = scores
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.timestampUtc, StringComparer.Ordinal)
            .ThenBy(x => x.name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!isExactDuplicate)
        {
            PlayerPrefs.SetString(LeaderboardKey(trackId, difficulty), JsonUtility.ToJson(new ScoreTable { entries = scores }));
            PlayerPrefs.Save();
        }

        ScoreEntry global = scores.FirstOrDefault();
        List<ScoreEntry> personalBestView = BestScorePerPlayer(scores);
        int personalIndex = personalBestView.FindIndex(x => string.Equals(x.name, safeName, StringComparison.OrdinalIgnoreCase));
        int currentRank = 1 + scores.Count(x => x.score > score);
        return new ScoreSaveResult(
            isGlobalBest,
            isPersonalBest,
            global?.score ?? score,
            global?.name ?? safeName,
            personalIndex >= 0 ? personalBestView[personalIndex].score : score,
            personalIndex >= 0 ? personalIndex + 1 : -1,
            currentRank,
            !isExactDuplicate);
    }
}
