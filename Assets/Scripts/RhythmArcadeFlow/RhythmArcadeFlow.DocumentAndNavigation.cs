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
    private void BuildDocument()
    {
        if (document == null)
            document = GetComponent<PanelRenderer>() ?? gameObject.AddComponent<PanelRenderer>();

        RegisterPanelReloadCallback();

        if (panelSettings == null)
            panelSettings = document.panelSettings;
        if (panelSettings == null)
            panelSettings = Resources.Load<PanelSettings>("UI/RhythmArcadePanelSettings");
        if (panelSettings == null)
            panelSettings = CreateRuntimePanelSettings();

        ConfigurePanelSettingsForScreenOverlay(panelSettings);
        document.panelSettings = panelSettings;
        document.sortingOrder = sortingOrder;
        document.enabled = true;
        LoadScreenAssetsFromResources();
    }

    private void RegisterPanelReloadCallback()
    {
        if (panelReloadCallbackRegistered)
            return;
        if (document == null)
            document = GetComponent<PanelRenderer>();
        if (document == null)
            return;
        document.RegisterUIReloadCallback(HandlePanelReload);
        panelReloadCallbackRegistered = true;
    }

    private void HandlePanelReload(PanelRenderer renderer, VisualElement rendererRoot)
    {
        if (renderer != document || rendererRoot == null)
            return;

        waitingForPanelReload = false;
        PrepareDocumentRoot(rendererRoot);
        CacheUiElements(rendererRoot);
        ShowPersistentPageCharacterForArcadeScreen();
        RedrawCurrentScreenAfterLoad();
        PlayPendingPageEnter();
    }

    private void PrepareDocumentRoot(VisualElement documentRoot)
    {
        if (documentRoot == null)
            return;

        documentRoot.style.position = Position.Absolute;
        documentRoot.style.left = 0f;
        documentRoot.style.right = 0f;
        documentRoot.style.top = 0f;
        documentRoot.style.bottom = 0f;
        documentRoot.style.flexGrow = 1f;
        documentRoot.style.backgroundColor = Color.clear;
    }

    private static void ConfigurePanelSettingsForScreenOverlay(PanelSettings settings)
    {
        if (settings == null)
            return;

        // Unity 6.5+ exposes PanelSettings.renderMode. Reflection keeps this script safer
        // across minor Unity 6 versions while still forcing screen overlay when available.
        PropertyInfo renderModeProperty = typeof(PanelSettings).GetProperty("renderMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (renderModeProperty != null && renderModeProperty.CanWrite && renderModeProperty.PropertyType.IsEnum)
        {
            try
            {
                object overlay = Enum.Parse(renderModeProperty.PropertyType, "ScreenSpaceOverlay");
                renderModeProperty.SetValue(settings, overlay);
            }
            catch (Exception) { }
        }

        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 1024);
        settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        settings.match = 0.5f;
    }

    private void LoadScreenAssetsFromResources()
    {
        if (!loadScreenAssetsFromResources)
            return;

        titleScreenTree ??= LoadScreenTree("TitleScreen");
        mainMenuScreenTree ??= LoadScreenTree("MainMenuScreen");
        singleTrackSelectionScreenTree ??= LoadScreenTree("SingleTrackSelectionScreen");
        playlistSelectionScreenTree ??= LoadScreenTree("PlaylistSelectionScreen");
        userTrackSelectionScreenTree ??= LoadScreenTree("UserTrackSelectionScreen");
        playlistTrackStartingScreenTree ??= LoadScreenTree("PlaylistTrackStartingScreen");
        optionsScreenTree ??= LoadScreenTree("OptionsScreen");
        aboutScreenTree ??= LoadScreenTree("AboutScreen");
        howToPlayScreenTree ??= LoadScreenTree("HowToPlayScreen");
        pauseScreenTree ??= LoadScreenTree("PauseScreen");
        clearScreenTree ??= LoadScreenTree("ClearScreen");
        gameOverScreenTree ??= LoadScreenTree("GameOverScreen");
        nameEntryScreenTree ??= LoadScreenTree("NameEntryScreen");
        highScoreScreenTree ??= LoadScreenTree("HighScoreScreen");
        leaderboardScreenTree ??= LoadScreenTree("LeaderboardScreen");
    }

    private VisualTreeAsset LoadScreenTree(string assetName)
    {
        string folder = string.IsNullOrWhiteSpace(screenResourceFolder) ? "UI/Screens" : screenResourceFolder.Trim('/');
        return Resources.Load<VisualTreeAsset>(folder + "/" + assetName);
    }

    private VisualTreeAsset GetScreenTree(ScreenState screenState)
    {
        switch (screenState)
        {
            case ScreenState.Clear:
                return clearScreenTree;
            case ScreenState.GameOver:
                return gameOverScreenTree;
            case ScreenState.NameEntry:
                return nameEntryScreenTree;
            case ScreenState.HighScoreCinematic:
                return highScoreScreenTree;
            case ScreenState.Leaderboard:
                return leaderboardScreenTree;
            case ScreenState.SingleSelection:
                return singleTrackSelectionScreenTree;
            case ScreenState.UserTrackSelection:
                return userTrackSelectionScreenTree != null ? userTrackSelectionScreenTree : singleTrackSelectionScreenTree;
            case ScreenState.PlaylistSelection:
                return playlistSelectionScreenTree;
            case ScreenState.TrackStarting:
                return playlistTrackStartingScreenTree;
            case ScreenState.Title:
                return titleScreenTree;
            case ScreenState.Pause:
                return pauseScreenTree;
            case ScreenState.MainMenu:
                return mainMenuScreenTree;
            case ScreenState.Options:
                return optionsScreenTree;
            case ScreenState.About:
                return aboutScreenTree;
            case ScreenState.HowToPlay:
                return howToPlayScreenTree;
            default:
                return null;
        }
    }

    private PanelSettings CreateRuntimePanelSettings()
    {
        PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.name = "Runtime Rhythm Arcade Panel Settings";
        settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>(themeResourcePath);
        ConfigurePanelSettingsForScreenOverlay(settings);
        return settings;
    }

    private void CacheUiElements(VisualElement documentRoot)
    {
        root = documentRoot;
        resultScreen = root == null ? null : (root.Q<VisualElement>("clear-screen") ?? root.Q<VisualElement>("gameover-screen") ?? root.Q<VisualElement>("result-screen"));
        pauseList = root == null ? null : root.Q<VisualElement>("pause-list");
        volumeSlider = root == null ? null : root.Q<Slider>("pause-volume");
        if (volumeSlider != null)
            volumeSlider.RegisterValueChangedCallback(e => SetMasterVolume(e.newValue));
        characterImage = root == null ? null :
            root.Q<VisualElement>("clear-character-sprite") ??
            root.Q<VisualElement>("gameover-character-sprite") ??
            root.Q<VisualElement>("result-character") ??
            root.Q<VisualElement>("leaderboard-character-sprite") ??
            root.Q<VisualElement>("leaderboard-character-slot");
        nameSlots = root == null ? null : root.Q<VisualElement>("name-slots");
        leaderboardRows = root == null ? null : root.Q<VisualElement>("leaderboard-rows");
        CacheInformationPageElements();
        qrPlayerDisplay?.Bind(root, companionServer);
        optionsVolumeFill = root == null ? null : root.Q<VisualElement>("options-volume-fill");
        if (uiAnimator != null)
            uiAnimator.Bind(root);
        if (pageTransitionAnimator != null)
            pageTransitionAnimator.Bind(root);
    }

    private void RedrawCurrentScreenAfterLoad()
    {
        switch (state)
        {
            case ScreenState.Clear:
                ConfigureResult(false, baseScore, formBonus, finalScore);
                break;
            case ScreenState.GameOver:
                ConfigureResult(true, baseScore, formBonus, finalScore);
                break;
            case ScreenState.HighScoreCinematic:
                DrawHighScoreContents();
                break;
            case ScreenState.Title:
                DrawTitleScreen();
                break;
            case ScreenState.MainMenu:
                DrawMainMenu();
                break;
            case ScreenState.Options:
                DrawOptionsMenu();
                break;
            case ScreenState.About:
                DrawAboutChangelog(true);
                break;
            case ScreenState.HowToPlay:
                DrawHowToPlay(true);
                break;
            case ScreenState.SingleSelection:
            case ScreenState.PlaylistSelection:
            case ScreenState.UserTrackSelection:
                DrawSongSelection();
                break;
            case ScreenState.TrackStarting:
                DrawPlaylistTrackStartingOverlay();
                break;
            case ScreenState.Pause:
                DrawPauseMenu();
                break;
            case ScreenState.NameEntry:
                DrawNameSlots();
                break;
            case ScreenState.Leaderboard:
                DrawLeaderboardContents();
                break;
        }
    }

    private void ShowOnly(ScreenState newState)
    {
        ScreenState oldState = state;
        bool leavingSelection = oldState is ScreenState.SingleSelection or ScreenState.PlaylistSelection or ScreenState.UserTrackSelection;
        bool enteringSelection = newState is ScreenState.SingleSelection or ScreenState.PlaylistSelection or ScreenState.UserTrackSelection;
        if (leavingSelection && !enteringSelection)
            StopSongPreviewImmediate();
        state = newState;
        ConfigureCharacterPresentationForState(newState);
        stateEnteredAt = Time.unscaledTime;
        inputEnabledAt = stateEnteredAt + inputDebounceSeconds;
        HandleMenuLoopScreenChanged(oldState, newState);

        bool visible = newState != ScreenState.Hidden;
        if (document == null)
            BuildDocument();

        if (!visible)
        {
            pendingPageEnter = false;
            if (document != null)
                document.enabled = false;
            currentScreenTree = null;
            // PanelRenderer keeps the same VisualTreeAsset between playlist tracks.
            // Retain the loaded overlay root so its label can be updated when that
            // same asset is enabled again (assigning it again does not reload it).
            if (oldState != ScreenState.TrackStarting)
                root = null;
            SetGameplayUiHidden(newState != ScreenState.Hidden);
            return;
        }

        LoadScreenAssetsFromResources();
        VisualTreeAsset nextTree = GetScreenTree(newState);
        if (nextTree == null)
        {
            Debug.LogError("Missing independent screen UXML for state " + newState + ". Assign it on RhythmArcadeFlow or place it under Resources/" + screenResourceFolder + ".", this);
            if (document != null)
                document.enabled = false;
            SetGameplayUiHidden(newState != ScreenState.Hidden);
            return;
        }

        ConfigurePanelSettingsForScreenOverlay(panelSettings);
        document.panelSettings = panelSettings;
        document.sortingOrder = sortingOrder;
        document.enabled = true;

        if (currentScreenTree != nextTree || document.visualTreeAsset != nextTree)
        {
            currentScreenTree = nextTree;
            if (document.visualTreeAsset != nextTree)
            {
                waitingForPanelReload = true;
                document.visualTreeAsset = nextTree;
            }
            else
            {
                // Re-enabling an unchanged asset does not invoke HandlePanelReload.
                waitingForPanelReload = false;
            }
        }

        // On current Unity versions, changing visualTreeAsset should call HandlePanelReload.
        // Some editor/play-mode transitions can delay it by one frame; this fallback keeps
        // input/state text refreshed when the same screen is reused.
        if (oldState != newState)
        {
            pendingPageEnter = true;
            pendingPageEnterFromState = oldState;
            pendingPageEnterState = newState;
            pendingPageEnterPlaySound = oldState != ScreenState.Hidden;
        }

        SetGameplayUiHidden(true);
        if (newState == ScreenState.Title)
            HidePersistentPageCharacterNow();
        else
            ShowPersistentPageCharacterForArcadeScreen();

        if (!waitingForPanelReload && root != null)
        {
            RedrawCurrentScreenAfterLoad();
            PlayPendingPageEnter();
        }
    }

    private void PlayPendingPageEnter()
    {
        if (!pendingPageEnter || root == null)
            return;

        // The between-track overlay accompanies the camera orbit; it is not an arcade
        // menu page and must not trigger the default opaque page-transition backdrop.
        if (pendingPageEnterState == ScreenState.TrackStarting)
        {
            pendingPageEnter = false;
            return;
        }

        string fromScreenName = GetScreenName(pendingPageEnterFromState);
        string screenName = GetScreenName(pendingPageEnterState);
        if (!string.IsNullOrEmpty(screenName))
        {
            uiAnimator?.NotifyPageChanged(fromScreenName, screenName, pendingPageEnterPlaySound);
            uiAnimator?.TriggerAllPageEnter(fromScreenName, screenName);
            pageTransitionAnimator?.PlayPageEnter(root, fromScreenName, screenName);
        }

        pendingPageEnter = false;
    }

    private void NavigateWithSubmit(string elementName, Action action)
    {
        StartUiNavigation(elementName, true, ScreenState.Hidden, action);
    }

    private void NavigateWithSubmit(string elementName, ScreenState targetState, Action action)
    {
        StartUiNavigation(elementName, true, targetState, action);
    }

    private void NavigateWithBack(string elementName, Action action)
    {
        StartUiNavigation(elementName, false, ScreenState.Hidden, action);
    }

    private void NavigateWithBack(string elementName, ScreenState targetState, Action action)
    {
        StartUiNavigation(elementName, false, targetState, action);
    }

    private void StartUiNavigation(string elementName, bool submit, ScreenState targetState, Action action)
    {
        if (uiNavigationBusy)
            return;
        if (uiNavigationRoutine != null)
            StopCoroutine(uiNavigationRoutine);
        uiNavigationRoutine = StartCoroutine(UiNavigationRoutine(elementName, submit, targetState, action));
    }

    private IEnumerator UiNavigationRoutine(string elementName, bool submit, ScreenState targetState, Action action)
    {
        uiNavigationBusy = true;
        if (submit) Submit(elementName); else Back(elementName);

        float elementWait = 0f;
        if (uiAnimator != null)
        {
            elementWait = submit ? uiAnimator.GetSubmitDuration(elementName) : uiAnimator.GetBackDuration(elementName);
            float characterWait = pageTransitionAnimator == null ? 0f :
                submit ? pageTransitionAnimator.GetCharacterSubmitDuration() : pageTransitionAnimator.GetCharacterBackDuration();
            elementWait = Mathf.Max(elementWait, characterWait);
        }
        if (elementWait > 0f)
            yield return new WaitForSecondsRealtime(elementWait);

        float pageWait = TriggerCurrentPageExit(targetState);
        if (pageWait > 0f)
            yield return new WaitForSecondsRealtime(pageWait);

        uiNavigationBusy = false;
        uiNavigationRoutine = null;
        action?.Invoke();
    }

    private float TriggerCurrentPageExit(ScreenState targetState)
    {
        if (root == null)
            return 0f;

        string fromScreenName = GetScreenName(state);
        if (string.IsNullOrEmpty(fromScreenName))
            return 0f;

        string toScreenName = GetScreenName(targetState);
        uiAnimator?.TriggerAllPageExit(fromScreenName, toScreenName);
        float elementExitWait = uiAnimator?.GetAllPageExitDuration(fromScreenName, toScreenName) ?? 0f;

        float routeWait = pageTransitionAnimator != null ? pageTransitionAnimator.PlayPageExit(root, fromScreenName, toScreenName) : 0f;
        return Mathf.Max(elementExitWait, routeWait);
    }

    private static void SetVisible(VisualElement element, bool visible) { if (element != null) element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None; }

    private void ConfigureCharacterPresentationForState(ScreenState screenState)
    {
        bool mirrorFinalForm = false;
        if (characterPresentation != null)
        {
            switch (screenState)
            {
                case ScreenState.Hidden:
                case ScreenState.TrackStarting:
                    characterPresentation.ShowGameplayForm(evolutionSystem != null ? evolutionSystem.CurrentForm : RhythmFinalForm.Rabbit);
                    break;
                case ScreenState.Clear:
                case ScreenState.GameOver:
                case ScreenState.NameEntry:
                    characterPresentation.ShowResultForm(resultFinalForm);
                    mirrorFinalForm = true;
                    break;
                case ScreenState.HighScoreCinematic:
                    characterPresentation.ResetToDefaultForm();
                    break;
                case ScreenState.Leaderboard:
                    characterPresentation.ShowLeaderboardForm(resultFinalForm);
                    mirrorFinalForm = true;
                    break;
                default:
                    characterPresentation.ResetToDefaultForm();
                    break;
            }
        }

        pageTransitionAnimator?.SetRuntimeCharacterSpriteSource(
            characterPresentation != null ? characterPresentation.CharacterRenderer : characterRenderer,
            mirrorFinalForm);
    }
    private string GetScreenName(ScreenState s)
    {
        switch (s)
        {
            case ScreenState.Clear: return "clear-screen";
            case ScreenState.GameOver: return "gameover-screen";
            case ScreenState.NameEntry: return "name-screen";
            case ScreenState.HighScoreCinematic: return "high-score-screen";
            case ScreenState.Leaderboard: return "leaderboard-screen";
            case ScreenState.SingleSelection: return "single-selection-screen";
            case ScreenState.UserTrackSelection: return "user-track-selection-screen";
            case ScreenState.PlaylistSelection: return "playlist-selection-screen";
            case ScreenState.TrackStarting: return "playlist-track-starting-screen";
            case ScreenState.Title: return "title-screen";
            case ScreenState.Pause: return "pause-screen";
            case ScreenState.MainMenu: return "main-menu-screen";
            case ScreenState.Options: return "options-screen";
            case ScreenState.About: return "about-screen";
            case ScreenState.HowToPlay: return "howto-screen";
            default: return string.Empty;
        }
    }

    private void Cycle(string elementName) { Debounce(); uiAnimator?.TriggerCycle(elementName); pageTransitionAnimator?.PlayCharacterCycle(); }
    private void Submit(string elementName) { uiAnimator?.TriggerSubmit(elementName); pageTransitionAnimator?.PlayCharacterSubmit(); }
    private void Back(string elementName) { uiAnimator?.TriggerBack(elementName); pageTransitionAnimator?.PlayCharacterBack(); }
    private void Invalid(string elementName) { uiAnimator?.TriggerInvalid(elementName); pageTransitionAnimator?.PlayCharacterInvalid(); }
    private void Detail(string elementName) { uiAnimator?.TriggerDetail(elementName); pageTransitionAnimator?.PlayCharacterDetail(); }
    private void Debounce() { inputEnabledAt = Time.unscaledTime + 0.12f; }
}
