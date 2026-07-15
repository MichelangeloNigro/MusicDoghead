using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;
using UnityEngine.Video;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-1000)]
public class RhythmArcadeFlow : MonoBehaviour
{
    private enum ScreenState { Hidden, Clear, GameOver, NameEntry, HighScoreCinematic, Leaderboard, SongSelection, TrackStarting, Title, Pause, MainMenu, Options, About, HowToPlay }

    [Serializable] private class ScoreEntry { public string name; public int score; }
    [Serializable] private class ScoreTable { public List<ScoreEntry> entries = new List<ScoreEntry>(); }
    private class PlaylistTrackScore { public string songName; public int score; }
    [Serializable] public class StringEvent : UnityEvent<string> { }
    public enum HighScoreCelebrationMode { None, Video, InEngineEvent }

    private const string DefaultNameCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.-";

    [Header("Gameplay References")]
    [SerializeField] private RhythmGameController gameController;
    [SerializeField] private RhythmScoreSystem scoreSystem;
    [SerializeField] private RhythmEvolutionSystem evolutionSystem;
    [SerializeField] private SpriteRenderer characterRenderer;
    [SerializeField] private RhythmChartLibrary chartLibrary;

    [Header("UI Toolkit Assets")]
    [SerializeField] private UIDocument document;
    [SerializeField] private PanelSettings panelSettings;
    [SerializeField] private VisualTreeAsset visualTree;
    [SerializeField] private StyleSheet styleSheet;
    [SerializeField] private bool loadUiFromResources = true;
    [SerializeField] private string resourcePath = "UI/RhythmArcadeUI";
    [SerializeField] private string styleResourcePath = "UI/RhythmArcadeStyles";
    [SerializeField] private string themeResourcePath = "UI/RhythmArcadeTheme";
    [SerializeField] private int sortingOrder = 5000;

    [Header("Arcade Flow")]
    [SerializeField] private bool showSongSelectionOnAwake = false;
    [SerializeField] private bool showTitleScreenOnAwake = true;
    [SerializeField] private string titleCredits = "MUSIC DOGHEAD\nA GAME BY YOUR NAME";
    [TextArea(5, 14)] [SerializeField] private string aboutText = "MUSIC DOGHEAD\n\nADD YOUR ABOUT TEXT IN RHYTHM ARCADE FLOW.";
    [SerializeField, Min(0f)] private float clearScreenSeconds = 10f;
    [SerializeField, Min(0f)] private float inputDebounceSeconds = 0.20f;
    [SerializeField] private string nameCharacters = DefaultNameCharacters;
    [SerializeField, Range(3, 8)] private int nameSlotCount = 5;
    [SerializeField] private bool allowBackButtonInNameEntry = true;

    [Header("New #1 High Score Celebration")]
    [SerializeField] private HighScoreCelebrationMode highScoreCelebrationMode = HighScoreCelebrationMode.None;
    [SerializeField] private VideoPlayer highScoreVideoPlayer;
    [SerializeField] private VideoClip highScoreVideo;
    [SerializeField, Min(0.1f)] private float highScoreCelebrationDuration = 8f;
    [SerializeField] private bool allowSkippingHighScoreCelebration = true;
    [SerializeField] private UnityEvent onHighScoreCelebrationStarted;
    [SerializeField] private UnityEvent onHighScoreCelebrationFinished;

    [Header("Result Text")]
    [TextArea] [SerializeField] private string clearDialogue = "That's {TOTAL} points!";
    [TextArea] [SerializeField] private string gameOverDialogue = "Only joking! Choose another song.";
    [SerializeField] private string clearPrompt = "A: CONTINUE";
    [SerializeField] private string gameOverPrompt = "A: MUSIC SELECT";

    [Header("UI Feedback + PNG Animator")]
    [Tooltip("Owns the menu idle drift, class pulses, SFX hooks, and PNG/Harmony frame animation. Kept out of the flow script so this file stays readable.")]
    [SerializeField] private UiToolkitSpriteAnimator uiAnimator;

    [Header("Optional Gameplay UI To Hide")]
    [SerializeField] private GameObject[] gameplayUiToHideWhileArcadeScreenVisible;

    private VisualElement root, resultScreen, nameScreen, leaderboardScreen, selectionScreen, titleScreen, pauseScreen, mainMenuScreen, optionsScreen, aboutScreen, howToPlayScreen;
    private VisualElement pauseList, characterImage, nameSlots, leaderboardRows, selectionList, selectionRating, selectionLevelRatings, selectionPlaylistColumns, selectionPlaylistSongs, selectionPlaylistLeaderboard, howToObstacleList, optionsVolumeFill;
    private Slider volumeSlider;

    private readonly Dictionary<GameObject, bool> cachedGameplayUiState = new Dictionary<GameObject, bool>();
    private readonly List<string> songNames = new List<string>();
    private List<RhythmChartLibraryEntry> difficultyEntries = new List<RhythmChartLibraryEntry>();
    private int[] nameCharacterIndices;
    private ScreenState state = ScreenState.Hidden;
    private float stateEnteredAt, inputEnabledAt, timeScaleBeforePause = 1f;
    private int finalScore, baseScore, formBonus, selectedNameSlot, selectedSong, selectedDifficulty, selectedPlaylist, selectedPauseItem, selectedMainItem, selectedOptionsItem;
    private bool playlistTab, awaitingPlaylistResult, subscribed;
    private readonly List<RhythmChartLibraryEntry> playlistQueue = new List<RhythmChartLibraryEntry>();
    private int playlistTrackIndex = -1;
    private Coroutine playlistTransition;
    private string resultSongName = "UNKNOWN SONG", resultLeaderboardName = "UNKNOWN SONG", activePlaylistName = string.Empty;
    private readonly List<PlaylistTrackScore> playlistTrackScores = new List<PlaylistTrackScore>();

    private readonly string[] pauseItems = { "CONTINUE", "BACK TO SONG SELECTION", "VOLUME", "EXIT" };
    private readonly string[] mainMenuItems = { "PLAY SINGLE", "PLAY PLAYLIST", "OPTIONS", "ABOUT", "HOW TO PLAY", "EXIT" };
    private readonly string[] mainMenuDescriptions =
    {
        "PICK ONE TRACK. LEFT / RIGHT CHANGES DIFFICULTY.",
        "PICK A PLAYLIST. LEFT / RIGHT CHANGES THE SHARED DIFFICULTY.",
        "AUDIO AND LEADERBOARD SETTINGS.",
        "CREDITS AND INFORMATION.",
        "OBSTACLES AND THEIR BUTTONS.",
        "CLOSE THE GAME."
    };
    private readonly string[] optionsItems = { "VOLUME", "RESTORE LEADERBOARDS" };

    public static bool IsGameplayPaused { get; private set; }
    public bool IsShowingArcadeScreen { get { return state != ScreenState.Hidden; } }

    private void Awake()
    {
        AutoFindReferences();
        BuildDocument();
        RefreshSongCatalog();
        nameCharacterIndices = new int[Mathf.Max(1, nameSlotCount)];
        AudioListener.volume = PlayerPrefs.GetFloat("MusicDoghead.MasterVolume", 1f);
        if (showTitleScreenOnAwake) ShowTitleScreen();
        else if (showSongSelectionOnAwake) ShowSingleTrackSelection();
        else ShowOnly(ScreenState.Hidden);
    }

    private void OnEnable() { AutoFindReferences(); SubscribeEvents(); }
    private void OnDisable() { UnsubscribeEvents(); ResumePausedGameplay(false); SetGameplayUiHidden(false); }

    private void Update()
    {
        if (state == ScreenState.Hidden && Input.GetKey(KeyCode.LeftArrow) && Input.GetKeyDown(GetConfirmKey())) { ShowPauseMenu(); return; }
        if (state == ScreenState.Hidden) return;
        AnimateResultCharacter();
        if (Time.unscaledTime < inputEnabledAt) return;
        if (state == ScreenState.Clear && Time.unscaledTime - stateEnteredAt >= clearScreenSeconds) { ShowNameEntry(); return; }

        bool confirm = Input.GetKeyDown(GetConfirmKey()) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space);
        bool back = Input.GetKeyDown(GetBackKey()) || Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace);
        bool up = Input.GetKeyDown(GetUpKey());
        bool down = Input.GetKeyDown(GetDownKey());
        bool left = Input.GetKeyDown(KeyCode.LeftArrow);
        bool right = Input.GetKeyDown(KeyCode.RightArrow);

        switch (state)
        {
            case ScreenState.Title: if (Input.anyKeyDown) { Submit("title-prompt"); ShowMainMenu(); } break;
            case ScreenState.Pause: HandlePauseInput(up, down, left, right, confirm, back); break;
            case ScreenState.MainMenu: HandleMainMenu(up, down, confirm); break;
            case ScreenState.Options: HandleOptionsMenu(up, down, left, right, confirm, back); break;
            case ScreenState.About: case ScreenState.HowToPlay: if (confirm || back) { Back(state == ScreenState.About ? "about-prompt" : "howto-prompt"); ShowMainMenu(); } break;
            case ScreenState.HighScoreCinematic: UpdateHighScoreCelebration(confirm); break;
            case ScreenState.Clear: if (confirm) { Submit("result-prompt"); ShowNameEntry(); } break;
            case ScreenState.GameOver: if (confirm) { Submit("result-prompt"); ShowSingleTrackSelection(); } break;
            case ScreenState.NameEntry: HandleNameInput(up, down, confirm, back); break;
            case ScreenState.Leaderboard: if (confirm) { Submit("leaderboard-prompt"); ShowSingleTrackSelection(); } break;
            case ScreenState.SongSelection: HandleSongSelection(up, down, left, right, confirm, back); break;
        }
    }

    private void SubscribeEvents()
    {
        if (subscribed || evolutionSystem == null) return;
        evolutionSystem.GameOver += HandleGameOver;
        evolutionSystem.EndBonusApplied += HandleClear;
        if (gameController != null) gameController.SongEnded += HandlePlaylistTrackEnded;
        subscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (!subscribed || evolutionSystem == null) return;
        evolutionSystem.GameOver -= HandleGameOver;
        evolutionSystem.EndBonusApplied -= HandleClear;
        if (gameController != null) gameController.SongEnded -= HandlePlaylistTrackEnded;
        subscribed = false;
    }

    private void HandleClear(int appliedFormBonus)
    {
        formBonus = Mathf.Max(0, appliedFormBonus);
        if (awaitingPlaylistResult)
        {
            int score = Mathf.Max(0, (scoreSystem != null ? scoreSystem.hiddenScore : formBonus) - formBonus);
            playlistTrackScores.Add(new PlaylistTrackScore { songName = GetCurrentSongName(), score = score });
            baseScore = playlistTrackScores.Sum(x => x.score);
            finalScore = baseScore + formBonus;
            resultSongName = activePlaylistName;
            resultLeaderboardName = "PLAYLIST:" + activePlaylistName;
            awaitingPlaylistResult = false;
        }
        else
        {
            finalScore = scoreSystem != null ? scoreSystem.hiddenScore : formBonus;
            baseScore = Mathf.Max(0, finalScore - formBonus);
            resultSongName = resultLeaderboardName = GetCurrentSongName();
            playlistTrackScores.Clear();
        }
        playlistQueue.Clear();
        playlistTrackIndex = -1;
        ConfigureResult(false, baseScore, formBonus, finalScore);
        ShowOnly(ScreenState.Clear);
    }

    private void HandleGameOver()
    {
        CancelPlaylistSession();
        finalScore = baseScore = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        formBonus = 0;
        resultSongName = GetCurrentSongName();
        StopGameplayForGameOver();
        ConfigureResult(true, baseScore, formBonus, finalScore);
        ShowOnly(ScreenState.GameOver);
    }

    private void ConfigureResult(bool gameOver, int basePoints, int bonus, int total)
    {
        if (resultScreen == null) return;
        resultScreen.EnableInClassList("game-over-layout", gameOver);
        SetText("result-title", gameOver ? "GAME OVER!" : "CLEAR!");
        string scoreText = playlistTrackScores.Count > 0 ? string.Join("\n", playlistTrackScores.Select(x => string.Format("{0}  {1:N0}", x.songName, x.score))) : string.Format("BASE POINTS  {0:N0}", basePoints);
        SetText("base-score", gameOver ? string.Format("POINTS  {0:N0}", basePoints) : scoreText);
        SetText("bonus-score", gameOver ? string.Empty : string.Format("+ FORM BONUS  {0:N0}", bonus));
        SetText("final-score", gameOver ? string.Empty : string.Format("TOTAL  {0:N0}", total));
        SetText("result-dialogue", FormatResultText(gameOver ? gameOverDialogue : clearDialogue, basePoints, bonus, total));
        SetText("result-prompt", FormatControlPrompt(gameOver ? gameOverPrompt : clearPrompt));
        ApplyCharacterSprite(gameOver);
    }

    private string FormatResultText(string template, int basePoints, int bonus, int total)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        return template.Replace("{BASE}", basePoints.ToString("N0")).Replace("{BONUS}", bonus.ToString("N0")).Replace("{TOTAL}", total.ToString("N0")).Replace("{SONG}", resultSongName);
    }

    private void ApplyCharacterSprite(bool gameOver)
    {
        if (characterImage == null) return;
        characterImage.RemoveFromClassList(gameOver ? "character-left" : "character-right");
        characterImage.AddToClassList(gameOver ? "character-right" : "character-left");
        if (characterRenderer == null || characterRenderer.sprite == null) { characterImage.style.backgroundImage = StyleKeyword.None; return; }
        characterImage.style.backgroundImage = new StyleBackground(characterRenderer.sprite);
        characterImage.style.unityBackgroundImageTintColor = characterRenderer.color;
    }

    private void ShowNameEntry()
    {
        int count = Mathf.Max(1, nameSlotCount);
        if (nameCharacterIndices == null || nameCharacterIndices.Length != count) nameCharacterIndices = new int[count];
        selectedNameSlot = 0;
        Array.Clear(nameCharacterIndices, 0, nameCharacterIndices.Length);
        DrawNameSlots();
        string confirm = GetKeyDisplayName(GetConfirmKey());
        string back = GetKeyDisplayName(GetBackKey());
        SetText("name-prompt", allowBackButtonInNameEntry ? string.Format("UP / DOWN: LETTER    {0}: CONFIRM    {1}: BACK", confirm, back) : string.Format("UP / DOWN: LETTER    {0}: CONFIRM", confirm));
        ShowOnly(ScreenState.NameEntry);
    }

    private void HandleNameInput(bool up, bool down, bool confirm, bool back)
    {
        if (nameCharacterIndices == null || nameCharacterIndices.Length == 0) return;
        string alphabet = GetNameAlphabet();
        if (up || down)
        {
            nameCharacterIndices[selectedNameSlot] = Mod(nameCharacterIndices[selectedNameSlot] + (up ? 1 : -1), alphabet.Length);
            DrawNameSlots();
            Cycle("name-slot-" + (selectedNameSlot + 1));
        }
        if (back && allowBackButtonInNameEntry)
        {
            selectedNameSlot = Mathf.Max(0, selectedNameSlot - 1);
            DrawNameSlots();
            Back("name-slots");
            Debounce();
            return;
        }
        if (!confirm) return;
        Submit("name-slot-" + (selectedNameSlot + 1));
        if (++selectedNameSlot < nameCharacterIndices.Length) { DrawNameSlots(); Debounce(); return; }
        string playerName = new string(nameCharacterIndices.Select(i => alphabet[i]).ToArray());
        foreach (PlaylistTrackScore track in playlistTrackScores) SaveScore(track.songName, playerName, track.score);
        if (SaveScore(resultLeaderboardName, playerName, finalScore)) StartHighScoreCelebration(); else ShowLeaderboard();
    }

    private void DrawNameSlots()
    {
        if (nameSlots == null) return;
        string alphabet = GetNameAlphabet();
        nameSlots.Clear();
        for (int i = 0; i < nameCharacterIndices.Length; i++)
        {
            Label slot = new Label(alphabet[nameCharacterIndices[i]].ToString());
            slot.name = "name-slot-" + (i + 1);
            slot.AddToClassList("name-slot");
            slot.EnableInClassList("active", i == selectedNameSlot);
            slot.EnableInClassList("active-entry", i == selectedNameSlot);
            nameSlots.Add(slot);
        }
    }

    private void ShowLeaderboard()
    {
        SetText("leaderboard-song", resultSongName);
        SetText("leaderboard-prompt", GetKeyDisplayName(GetConfirmKey()) + ": MUSIC SELECT");
        if (leaderboardRows != null)
        {
            leaderboardRows.Clear();
            List<ScoreEntry> scores = LoadScores(resultLeaderboardName);
            for (int i = 0; i < 5; i++)
            {
                ScoreEntry entry = i < scores.Count ? scores[i] : new ScoreEntry { name = "-----", score = 0 };
                VisualElement row = new VisualElement();
                row.AddToClassList("leaderboard-row");
                row.Add(LabelWithClass((i + 1).ToString(), "leaderboard-rank"));
                row.Add(LabelWithClass(entry.name, "leaderboard-name"));
                row.Add(LabelWithClass(entry.score.ToString("N0"), "leaderboard-score"));
                leaderboardRows.Add(row);
            }
        }
        ShowOnly(ScreenState.Leaderboard);
    }

    private void StartHighScoreCelebration()
    {
        if (highScoreCelebrationMode == HighScoreCelebrationMode.None) { ShowLeaderboard(); return; }
        if (highScoreCelebrationMode == HighScoreCelebrationMode.Video)
        {
            if (highScoreVideoPlayer == null || highScoreVideo == null) { Debug.LogWarning("High-score video mode is missing a VideoPlayer or VideoClip.", this); ShowLeaderboard(); return; }
            highScoreVideoPlayer.clip = highScoreVideo;
            highScoreVideoPlayer.isLooping = false;
            highScoreVideoPlayer.Play();
        }
        onHighScoreCelebrationStarted?.Invoke();
        ShowOnly(ScreenState.HighScoreCinematic);
    }

    private void UpdateHighScoreCelebration(bool confirm)
    {
        float elapsed = Time.unscaledTime - stateEnteredAt;
        bool videoFinished = highScoreCelebrationMode == HighScoreCelebrationMode.Video && elapsed > 0.25f && highScoreVideoPlayer != null && highScoreVideoPlayer.frame > 0 && !highScoreVideoPlayer.isPlaying;
        if ((allowSkippingHighScoreCelebration && confirm) || elapsed >= highScoreCelebrationDuration || videoFinished) FinishHighScoreCelebration();
    }

    private void FinishHighScoreCelebration()
    {
        if (highScoreVideoPlayer != null && highScoreVideoPlayer.isPlaying) highScoreVideoPlayer.Stop();
        onHighScoreCelebrationFinished?.Invoke();
        ShowLeaderboard();
    }

    public void ShowSongSelection() { ShowSongSelection(playlistTab); }
    public void ShowSingleTrackSelection() { ShowSongSelection(false); }
    public void ShowPlaylistSelection() { ShowSongSelection(true); }
    private void ShowTitleScreen() { ShowOnly(ScreenState.Title); }
    public void ShowMainMenu() { selectedMainItem = Mathf.Clamp(selectedMainItem, 0, mainMenuItems.Length - 1); DrawMainMenu(); ShowOnly(ScreenState.MainMenu); }

    private void ShowSongSelection(bool playlistMode)
    {
        RefreshSongCatalog();
        playlistTab = playlistMode;
        selectedSong = Mathf.Clamp(selectedSong, 0, Mathf.Max(0, songNames.Count - 1));
        selectedPlaylist = Mathf.Clamp(selectedPlaylist, 0, Mathf.Max(0, GetPlaylists().Count - 1));
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        DrawSongSelection();
        ShowOnly(ScreenState.SongSelection);
    }

    private void HandleMainMenu(bool up, bool down, bool confirm)
    {
        if (up || down) { selectedMainItem = Mod(selectedMainItem + (down ? 1 : -1), mainMenuItems.Length); DrawMainMenu(); Cycle("main-wheel-active"); }
        if (!confirm) return;
        Submit("main-wheel-active");
        switch (selectedMainItem)
        {
            case 0: ShowSingleTrackSelection(); break;
            case 1: ShowPlaylistSelection(); break;
            case 2: ShowOptionsMenu(); break;
            case 3: ShowAbout(); break;
            case 4: ShowHowToPlay(); break;
            case 5: ExitGame(); break;
        }
    }

    private void DrawMainMenu()
    {
        DrawWheel("main-wheel", mainMenuItems, selectedMainItem, null);
        SetText("main-menu-description", mainMenuDescriptions[selectedMainItem]);
        SetText("main-menu-prompt", "UP / DOWN: CHOOSE    " + GetKeyDisplayName(GetConfirmKey()) + ": ENTER");
    }

    private void ShowOptionsMenu() { selectedOptionsItem = Mathf.Clamp(selectedOptionsItem, 0, optionsItems.Length - 1); SetText("options-status", string.Empty); DrawOptionsMenu(); ShowOnly(ScreenState.Options); }

    private void HandleOptionsMenu(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (back) { Back("options-wheel-back"); ShowMainMenu(); return; }
        if (up || down) { selectedOptionsItem = Mod(selectedOptionsItem + (down ? 1 : -1), optionsItems.Length); SetText("options-status", string.Empty); DrawOptionsMenu(); Cycle("options-wheel-active"); }
        if (selectedOptionsItem == 0 && (left || right)) { SetMasterVolume(AudioListener.volume + (right ? 0.05f : -0.05f)); DrawOptionsMenu(); Cycle("options-volume-dial"); }
        if (!confirm) return;
        Submit("options-wheel-active");
        if (selectedOptionsItem == 1) { RestoreLeaderboards(); SetText("options-status", "LEADERBOARDS RESTORED"); }
    }

    private void DrawOptionsMenu()
    {
        DrawWheel("options-wheel", optionsItems, selectedOptionsItem, "BACK");
        int percent = Mathf.RoundToInt(AudioListener.volume * 100f);
        SetText("options-volume-percent", percent + "%");
        if (optionsVolumeFill != null) optionsVolumeFill.style.height = Length.Percent(Mathf.Max(5f, percent));
        SetText("options-prompt", "UP / DOWN: CHOOSE    LEFT / RIGHT: VOLUME    " + GetKeyDisplayName(GetConfirmKey()) + ": APPLY    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
    }

    private void ShowAbout() { SetText("about-text", aboutText); SetText("about-prompt", GetKeyDisplayName(GetConfirmKey()) + " / " + GetKeyDisplayName(GetBackKey()) + ": BACK"); ShowOnly(ScreenState.About); }
    private void ShowHowToPlay() { DrawHowToPlay(); ShowOnly(ScreenState.HowToPlay); }

    private void DrawHowToPlay()
    {
        if (howToObstacleList == null) return;
        string a = GetKeyDisplayName(GetConfirmKey()), b = GetKeyDisplayName(GetBackKey()), up = GetKeyDisplayName(GetUpKey()), down = GetKeyDisplayName(GetDownKey());
        string[] rows = { "OBSTACLE A                 " + a, "OBSTACLE B                 " + b, "OBSTACLE UP                " + up, "OBSTACLE DOWN              " + down, "OBSTACLE A + B             " + a + " + " + b, "OBSTACLE A + UP            " + a + " + " + up, "OBSTACLE A + DOWN          " + a + " + " + down, "OBSTACLE B + UP            " + b + " + " + up, "OBSTACLE B + DOWN          " + b + " + " + down };
        howToObstacleList.Clear();
        foreach (string row in rows) howToObstacleList.Add(LabelWithClass(row, "howto-row"));
        SetText("howto-prompt", a + " / " + b + ": BACK");
    }

    private void DrawWheel(string prefix, IReadOnlyList<string> items, int active, string backText)
    {
        if (items == null || items.Count == 0) { SetText(prefix + "-active", "NO ITEMS"); SetText(prefix + "-previous", string.Empty); SetText(prefix + "-next", string.Empty); }
        else
        {
            int safe = Mod(active, items.Count);
            SetText(prefix + "-active", items[safe]);
            SetText(prefix + "-previous", items[Mod(safe - 1, items.Count)]);
            SetText(prefix + "-next", items[Mod(safe + 1, items.Count)]);
        }
        bool hasBack = !string.IsNullOrWhiteSpace(backText);
        SetVisible(root != null ? root.Q<VisualElement>(prefix + "-back") : null, hasBack);
        SetVisible(root != null ? root.Q<VisualElement>(prefix.Replace("-wheel", "") + "-connector-back") : null, hasBack);
        if (hasBack) SetText(prefix + "-back", backText);
        uiAnimator?.PulseElementByName(prefix + "-active");
    }

    private void HandleSongSelection(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        int itemCount = playlistTab ? playlists.Count : songNames.Count;
        if (back) { Back("selection-wheel-back"); ShowMainMenu(); return; }
        if (itemCount == 0) { if (confirm || left || right) Invalid("selection-wheel-active"); return; }

        if (up || down)
        {
            string previousDifficulty = GetSelectedDifficultyName();
            if (playlistTab) selectedPlaylist = Mod(selectedPlaylist + (down ? 1 : -1), itemCount); else selectedSong = Mod(selectedSong + (down ? 1 : -1), itemCount);
            RefreshDifficultyEntriesForCurrentSelection(previousDifficulty);
            DrawSongSelection();
            Cycle("selection-wheel-active");
        }

        if (left || right)
        {
            if (CycleSelectedDifficulty(right ? 1 : -1)) { DrawSongSelection(); Cycle("selection-difficulty-cycler"); } else Invalid("selection-difficulty-cycler");
            return;
        }

        if (!confirm) return;
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        if (difficultyEntries == null || difficultyEntries.Count == 0) { Invalid("selection-wheel-active"); return; }
        Submit("selection-wheel-active");
        if (playlistTab) StartSelectedPlaylist(difficultyEntries[selectedDifficulty].difficulty); else StartSelectedChart(difficultyEntries[selectedDifficulty]);
    }

    private void DrawSongSelection()
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        SetText("selection-title", playlistTab ? "PLAYLISTS" : "SINGLE TRACKS");
        SetText("selection-mode-label", playlistTab ? "PLAY PLAYLIST" : "PLAY SINGLE");
        SetText("selection-difficulty-help", "LEFT / RIGHT: DIFFICULTY");
        SetDifficultyCyclerLabels();

        if (!playlistTab)
        {
            SetSelectionDetailMode(false);
            DrawWheel("selection-wheel", songNames, selectedSong, "BACK");
            string songName = songNames.Count == 0 ? string.Empty : songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)];
            SetText("selection-song", string.IsNullOrWhiteSpace(songName) ? "NO CHARTS FOUND" : songName);
            SetText("selection-difficulty", GetSelectedDifficultyLabel());
            SetDifficultyRating(GetCurrentDifficultyRating());
            DrawLevelRatings(songName, GetSelectedDifficultyName());
            SetText("selection-detail-title", "LEADERBOARD");
            DrawCompactLeaderboard(songName);
        }
        else
        {
            SetSelectionDetailMode(true);
            RhythmPlaylist playlist = playlists.Count == 0 ? null : playlists[Mathf.Clamp(selectedPlaylist, 0, playlists.Count - 1)];
            DrawWheel("selection-wheel", playlists.Select(x => x.name).ToList(), selectedPlaylist, "BACK");
            SetText("selection-song", playlist == null ? "NO PLAYLISTS" : playlist.name);
            SetText("selection-difficulty", GetSelectedDifficultyLabel());
            SetDifficultyRating(GetCurrentDifficultyRating());
            DrawPlaylistLevelRatings(playlist, GetSelectedDifficultyName());
            SetText("selection-detail-title", playlist == null ? "PLAYLIST" : playlist.name);
            DrawActivePlaylistDetails(playlist);
        }
        SetText("selection-prompt", "UP / DOWN: SELECT    LEFT / RIGHT: DIFFICULTY    " + GetKeyDisplayName(GetConfirmKey()) + ": PLAY    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
    }

    private void SetDifficultyCyclerLabels()
    {
        if (difficultyEntries == null || difficultyEntries.Count <= 1) { SetText("selection-difficulty-previous", string.Empty); SetText("selection-difficulty-next", string.Empty); return; }
        int i = Mod(selectedDifficulty, difficultyEntries.Count);
        SetText("selection-difficulty-previous", "< " + difficultyEntries[Mod(i - 1, difficultyEntries.Count)].difficulty.ToUpperInvariant());
        SetText("selection-difficulty-next", difficultyEntries[Mod(i + 1, difficultyEntries.Count)].difficulty.ToUpperInvariant() + " >");
    }

    private void DrawActivePlaylistDetails(RhythmPlaylist playlist)
    {
        if (selectionPlaylistSongs == null || selectionPlaylistLeaderboard == null) return;
        selectionPlaylistSongs.Clear();
        selectionPlaylistLeaderboard.Clear();
        if (playlist == null) { selectionPlaylistSongs.Add(LabelWithClass("TAG PLAYLISTS IN THE CHART LIBRARY", "selection-item")); selectionPlaylistLeaderboard.Add(LabelWithClass("NO PLAYLIST SELECTED", "selection-item")); return; }
        string difficulty = GetSelectedDifficultyName();
        foreach (string song in playlist.songNames)
        {
            RhythmChartLibraryEntry entry = GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
            selectionPlaylistSongs.Add(LabelWithClass(string.Format("{0}    {1} {2}", song, difficulty.ToUpperInvariant(), entry == null ? "-/10" : Mathf.Clamp(entry.difficultyRating, 1, 10) + "/10"), "selection-item"));
        }
        PopulateCompactLeaderboard(selectionPlaylistLeaderboard, "PLAYLIST:" + playlist.name);
    }

    private void DrawCompactLeaderboard(string leaderboardName) { if (selectionList != null) PopulateCompactLeaderboard(selectionList, leaderboardName); }
    private static void PopulateCompactLeaderboard(VisualElement container, string leaderboardName)
    {
        container.Clear();
        if (string.IsNullOrWhiteSpace(leaderboardName)) { container.Add(LabelWithClass("NO SONG SELECTED", "selection-item")); return; }
        List<ScoreEntry> scores = LoadScores(leaderboardName);
        if (scores.Count == 0) { container.Add(LabelWithClass("NO SCORES YET", "selection-item")); return; }
        for (int i = 0; i < Mathf.Min(5, scores.Count); i++) container.Add(LabelWithClass(string.Format("{0}.  {1}    {2:N0}", i + 1, scores[i].name, scores[i].score), "selection-item"));
    }

    private void SetSelectionDetailMode(bool playlistMode) { SetVisible(selectionList, !playlistMode); SetVisible(selectionPlaylistColumns, playlistMode); SetVisible(selectionLevelRatings, true); }
    private void DrawLevelRatings(string songName, string active) { List<RhythmChartLibraryEntry> entries = string.IsNullOrWhiteSpace(songName) ? new List<RhythmChartLibraryEntry>() : GetEntriesForSong(songName); DrawLevelRating("easy", entries, active); DrawLevelRating("medium", entries, active); DrawLevelRating("hard", entries, active); }
    private void DrawLevelRating(string difficulty, IReadOnlyList<RhythmChartLibraryEntry> entries, string active)
    {
        RhythmChartLibraryEntry entry = entries.Where(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.difficultyRating).FirstOrDefault();
        VisualElement row = root != null ? root.Q<VisualElement>("selection-level-" + difficulty) : null;
        if (row != null) { row.EnableInClassList("available", entry != null); row.EnableInClassList("active-difficulty", entry != null && string.Equals(active, difficulty, StringComparison.OrdinalIgnoreCase)); }
        SetText("selection-level-" + difficulty + "-score", entry == null ? ": -/10" : ": " + Mathf.Clamp(entry.difficultyRating, 1, 10) + "/10");
    }

    private void DrawPlaylistLevelRatings(RhythmPlaylist playlist, string active) { List<RhythmChartLibraryEntry> entries = playlist == null ? new List<RhythmChartLibraryEntry>() : GetDifficultyEntriesForPlaylist(playlist); DrawPlaylistLevelRating("easy", playlist, entries, active); DrawPlaylistLevelRating("medium", playlist, entries, active); DrawPlaylistLevelRating("hard", playlist, entries, active); }
    private void DrawPlaylistLevelRating(string difficulty, RhythmPlaylist playlist, IReadOnlyList<RhythmChartLibraryEntry> entries, string active)
    {
        bool available = entries != null && entries.Any(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
        VisualElement row = root != null ? root.Q<VisualElement>("selection-level-" + difficulty) : null;
        if (row != null) { row.EnableInClassList("available", available); row.EnableInClassList("active-difficulty", available && string.Equals(active, difficulty, StringComparison.OrdinalIgnoreCase)); }
        SetText("selection-level-" + difficulty + "-score", available ? ": " + GetPlaylistDifficultyRating(playlist, difficulty) + "/10" : ": -/10");
    }

    private void RefreshDifficultyEntriesForCurrentSelection(string preferred = null)
    {
        difficultyEntries = playlistTab ? (GetPlaylists().Count == 0 ? new List<RhythmChartLibraryEntry>() : GetDifficultyEntriesForPlaylist(GetPlaylists()[Mathf.Clamp(selectedPlaylist, 0, GetPlaylists().Count - 1)])) : (songNames.Count == 0 ? new List<RhythmChartLibraryEntry>() : GetEntriesForSong(songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)]));
        if (difficultyEntries.Count == 0) { selectedDifficulty = 0; return; }
        int preferredIndex = string.IsNullOrWhiteSpace(preferred) ? -1 : difficultyEntries.FindIndex(x => string.Equals(x.difficulty, preferred, StringComparison.OrdinalIgnoreCase));
        selectedDifficulty = preferredIndex >= 0 ? preferredIndex : Mathf.Clamp(selectedDifficulty, 0, difficultyEntries.Count - 1);
    }

    private bool CycleSelectedDifficulty(int direction) { RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName()); if (difficultyEntries.Count == 0) return false; selectedDifficulty = Mod(selectedDifficulty + direction, difficultyEntries.Count); return true; }
    private string GetSelectedDifficultyName() { return difficultyEntries == null || difficultyEntries.Count == 0 ? string.Empty : difficultyEntries[Mathf.Clamp(selectedDifficulty, 0, difficultyEntries.Count - 1)].difficulty ?? string.Empty; }
    private string GetSelectedDifficultyLabel() { string difficulty = GetSelectedDifficultyName(); return string.IsNullOrWhiteSpace(difficulty) ? (playlistTab ? "NO SHARED DIFFICULTY" : "NO DIFFICULTY") : difficulty.ToUpperInvariant(); }

    private int GetCurrentDifficultyRating()
    {
        if (difficultyEntries == null || difficultyEntries.Count == 0) return 0;
        string difficulty = GetSelectedDifficultyName();
        if (playlistTab) { List<RhythmPlaylist> lists = GetPlaylists(); return lists.Count == 0 ? 0 : GetPlaylistDifficultyRating(lists[Mathf.Clamp(selectedPlaylist, 0, lists.Count - 1)], difficulty); }
        return Mathf.Clamp(difficultyEntries[Mathf.Clamp(selectedDifficulty, 0, difficultyEntries.Count - 1)].difficultyRating, 1, 10);
    }

    private void SetDifficultyRating(int rating) { for (int i = 1; i <= 10; i++) { VisualElement pip = root != null ? root.Q<VisualElement>("difficulty-pip-" + i) : null; if (pip != null) pip.EnableInClassList("active", i <= Mathf.Clamp(rating, 0, 10)); } }
    private int GetSongDifficultyRating(string songName) { List<RhythmChartLibraryEntry> entries = GetEntriesForSong(songName); return entries.Count == 0 ? 0 : Mathf.CeilToInt((float)entries.Average(x => Mathf.Clamp(x.difficultyRating, 1, 10))); }
    private int GetPlaylistDifficultyRating(RhythmPlaylist playlist) { return playlist == null || playlist.songNames == null || playlist.songNames.Count == 0 ? 0 : Mathf.CeilToInt((float)playlist.songNames.Average(GetSongDifficultyRating)); }
    private int GetPlaylistDifficultyRating(RhythmPlaylist playlist, string difficulty)
    {
        if (playlist == null || playlist.songNames == null || playlist.songNames.Count == 0 || string.IsNullOrWhiteSpace(difficulty)) return 0;
        List<int> ratings = playlist.songNames.Select(song => GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase))).Where(x => x != null).Select(x => Mathf.Clamp(x.difficultyRating, 1, 10)).ToList();
        return ratings.Count == 0 ? 0 : Mathf.CeilToInt((float)ratings.Average());
    }

    private List<RhythmPlaylist> GetPlaylists() { return chartLibrary == null || chartLibrary.playlists == null ? new List<RhythmPlaylist>() : chartLibrary.playlists.Where(x => x != null && !string.IsNullOrWhiteSpace(x.name) && x.songNames != null && x.songNames.Count > 0).ToList(); }
    private List<RhythmChartLibraryEntry> GetDifficultyEntriesForPlaylist(RhythmPlaylist playlist)
    {
        if (playlist == null || playlist.songNames == null || playlist.songNames.Count == 0) return new List<RhythmChartLibraryEntry>();
        return playlist.songNames.SelectMany(GetEntriesForSong).GroupBy(x => x.difficulty, StringComparer.OrdinalIgnoreCase).Where(g => playlist.songNames.All(song => GetEntriesForSong(song).Any(x => string.Equals(x.difficulty, g.Key, StringComparison.OrdinalIgnoreCase)))).Select(g => g.First()).OrderBy(x => DifficultyOrder(x.difficulty)).ToList();
    }

    private void StartSelectedPlaylist(string difficulty)
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        if (selectedPlaylist < 0 || selectedPlaylist >= playlists.Count) return;
        playlistQueue.Clear();
        foreach (string song in playlists[selectedPlaylist].songNames)
        {
            RhythmChartLibraryEntry entry = GetEntriesForSong(song).FirstOrDefault(x => string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
            if (entry != null) playlistQueue.Add(entry);
        }
        if (playlistQueue.Count == 0) { Invalid("selection-wheel-active"); return; }
        activePlaylistName = playlists[selectedPlaylist].name;
        awaitingPlaylistResult = false;
        playlistTrackScores.Clear();
        playlistTrackIndex = 0;
        if (evolutionSystem != null) evolutionSystem.PlaylistSessionActive = true;
        StartChartEntry(playlistQueue[0], true);
    }

    private void HandlePlaylistTrackEnded()
    {
        if (playlistTrackIndex < 0 || playlistQueue.Count == 0) return;
        if (playlistTrackIndex >= playlistQueue.Count - 1)
        {
            awaitingPlaylistResult = true;
            playlistTrackIndex = -1;
            playlistQueue.Clear();
            if (evolutionSystem != null) evolutionSystem.CompletePlaylistSession();
            return;
        }
        playlistTrackScores.Add(new PlaylistTrackScore { songName = GetEntrySongName(playlistQueue[playlistTrackIndex]), score = scoreSystem != null ? scoreSystem.hiddenScore : 0 });
        playlistTrackIndex++;
        if (playlistTransition != null) StopCoroutine(playlistTransition);
        playlistTransition = StartCoroutine(PlayPlaylistTransition(playlistQueue[playlistTrackIndex]));
    }

    private IEnumerator PlayPlaylistTransition(RhythmChartLibraryEntry nextEntry)
    {
        SetText("selection-title", "PLAYLIST");
        SetText("selection-song", GetEntrySongName(nextEntry) + " IS NOW STARTING");
        SetText("selection-difficulty", nextEntry.difficulty.ToUpperInvariant());
        SetText("selection-prompt", string.Empty);
        if (selectionList != null) selectionList.Clear();
        ShowOnly(ScreenState.TrackStarting);
        RhythmCameraDirector cameraDirector = FindAnyObjectByType<RhythmCameraDirector>();
        float duration = 1f;
        if (cameraDirector != null) { cameraDirector.ResetForNewSong(); cameraDirector.DebugPlayOrbit(); duration = cameraDirector.PlaylistTransitionDuration; }
        yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, duration));
        playlistTransition = null;
        StartChartEntry(nextEntry, false);
    }

    private void CancelPlaylistSession()
    {
        if (playlistTransition != null) { StopCoroutine(playlistTransition); playlistTransition = null; }
        playlistQueue.Clear(); playlistTrackIndex = -1; awaitingPlaylistResult = false; activePlaylistName = string.Empty; playlistTrackScores.Clear();
        if (evolutionSystem != null) evolutionSystem.PlaylistSessionActive = false;
    }

    private void StartSelectedChart(RhythmChartLibraryEntry entry) { CancelPlaylistSession(); StartChartEntry(entry, true); }
    private void StartChartEntry(RhythmChartLibraryEntry entry, bool resetEvolution)
    {
        if (entry == null || entry.chart == null || gameController == null) { Invalid("selection-wheel-active"); return; }
        SetGameplayUiHidden(false);
        ShowOnly(ScreenState.Hidden);
        if (resetEvolution) { TryResetEvolution(); FindAnyObjectByType<RhythmCameraDirector>()?.ResetForNewSong(); }
        if (!resetEvolution) { gameController.PlayChartContinuingScore(entry.chart, entry.song); return; }
        if (!TryPlayChartThroughController(entry.chart, entry.song)) StartChartFallback(entry.chart, entry.song);
    }

    private bool TryPlayChartThroughController(TextAsset chart, AudioClip song)
    {
        MethodInfo method = gameController.GetType().GetMethod("PlayChart", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(TextAsset), typeof(AudioClip) }, null);
        if (method == null) return false;
        method.Invoke(gameController, new object[] { chart, song });
        return true;
    }

    private void StartChartFallback(TextAsset chart, AudioClip song)
    {
        gameController.enabled = true;
        gameController.chartJson = chart;
        if (gameController.audioSource != null && song != null) gameController.audioSource.clip = song;
        gameController.EditorStop();
        gameController.EditorPlay();
    }

    private void StopGameplayForGameOver()
    {
        if (gameController == null) return;
        MethodInfo method = gameController.GetType().GetMethod("StopForGameOver", BindingFlags.Instance | BindingFlags.Public);
        if (method != null) method.Invoke(gameController, null); else if (gameController.audioSource != null) gameController.audioSource.Stop();
    }

    private void BuildDocument()
    {
        if (document == null) document = GetComponent<UIDocument>() ?? gameObject.AddComponent<UIDocument>();
        if (panelSettings == null) panelSettings = document.panelSettings;
        if (panelSettings == null) panelSettings = CreateRuntimePanelSettings();
        document.panelSettings = panelSettings;
        document.sortingOrder = sortingOrder;
        document.enabled = true;
        if (loadUiFromResources)
        {
            visualTree = Resources.Load<VisualTreeAsset>(resourcePath) ?? visualTree;
            styleSheet = Resources.Load<StyleSheet>(styleResourcePath) ?? styleSheet;
        }
        document.rootVisualElement.Clear();
        document.rootVisualElement.style.flexGrow = 1f;
        document.rootVisualElement.style.position = Position.Absolute;
        document.rootVisualElement.style.left = 0f;
        document.rootVisualElement.style.right = 0f;
        document.rootVisualElement.style.top = 0f;
        document.rootVisualElement.style.bottom = 0f;
        if (visualTree != null) visualTree.CloneTree(document.rootVisualElement); else Debug.LogError("RhythmArcadeFlow has no VisualTreeAsset. Assign RhythmArcadeUI.uxml or enable Resources loading.", this);
        VisualElement arcadeRoot = document.rootVisualElement.Q<VisualElement>("arcade-root");
        if (arcadeRoot != null) LoadScreenTemplates(arcadeRoot);
        if (styleSheet != null) document.rootVisualElement.styleSheets.Add(styleSheet);
        CacheUiElements();
    }

    private void LoadScreenTemplates(VisualElement parent)
    {
        string[,] screens = { { "UI/Screens/ResultScreen", "result-screen" }, { "UI/Screens/NameEntryScreen", "name-screen" }, { "UI/Screens/LeaderboardScreen", "leaderboard-screen" }, { "UI/Screens/MusicSelectionScreen", "selection-screen" }, { "UI/Screens/TitleScreen", "title-screen" }, { "UI/Screens/PauseScreen", "pause-screen" }, { "UI/Screens/MainMenuScreen", "main-menu-screen" }, { "UI/Screens/OptionsScreen", "options-screen" }, { "UI/Screens/AboutScreen", "about-screen" }, { "UI/Screens/HowToPlayScreen", "howto-screen" } };
        for (int i = 0; i < screens.GetLength(0); i++)
        {
            if (parent.Q<VisualElement>(screens[i, 1]) != null) continue;
            VisualTreeAsset screen = Resources.Load<VisualTreeAsset>(screens[i, 0]);
            if (screen != null) screen.CloneTree(parent); else Debug.LogError("Missing arcade screen template at Resources/" + screens[i, 0] + ".uxml", this);
        }
    }

    private PanelSettings CreateRuntimePanelSettings()
    {
        PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.name = "Runtime Rhythm Arcade Panel Settings";
        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 1024);
        if (loadUiFromResources) settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>(themeResourcePath);
        return settings;
    }

    private void CacheUiElements()
    {
        root = document.rootVisualElement.Q<VisualElement>("arcade-root") ?? document.rootVisualElement;
        resultScreen = root.Q<VisualElement>("result-screen"); nameScreen = root.Q<VisualElement>("name-screen"); leaderboardScreen = root.Q<VisualElement>("leaderboard-screen"); selectionScreen = root.Q<VisualElement>("selection-screen"); titleScreen = root.Q<VisualElement>("title-screen"); pauseScreen = root.Q<VisualElement>("pause-screen"); mainMenuScreen = root.Q<VisualElement>("main-menu-screen"); optionsScreen = root.Q<VisualElement>("options-screen"); aboutScreen = root.Q<VisualElement>("about-screen"); howToPlayScreen = root.Q<VisualElement>("howto-screen");
        pauseList = root.Q<VisualElement>("pause-list"); volumeSlider = root.Q<Slider>("pause-volume"); if (volumeSlider != null) volumeSlider.RegisterValueChangedCallback(e => SetMasterVolume(e.newValue));
        characterImage = root.Q<VisualElement>("result-character"); nameSlots = root.Q<VisualElement>("name-slots"); leaderboardRows = root.Q<VisualElement>("leaderboard-rows"); selectionList = root.Q<VisualElement>("selection-list"); selectionRating = root.Q<VisualElement>("selection-rating"); selectionLevelRatings = root.Q<VisualElement>("selection-level-ratings"); selectionPlaylistColumns = root.Q<VisualElement>("selection-playlist-columns"); selectionPlaylistSongs = root.Q<VisualElement>("selection-playlist-songs"); selectionPlaylistLeaderboard = root.Q<VisualElement>("selection-playlist-leaderboard"); howToObstacleList = root.Q<VisualElement>("howto-obstacle-list"); optionsVolumeFill = root.Q<VisualElement>("options-volume-fill");
        SetText("title-credits", titleCredits);
        SetVisible(root.Q<VisualElement>("main-wheel-back"), false);
        SetVisible(root.Q<VisualElement>("main-connector-back"), false);
        if (uiAnimator != null) uiAnimator.Bind(root);
    }

    private void ShowOnly(ScreenState newState)
    {
        ScreenState oldState = state;
        state = newState;
        stateEnteredAt = Time.unscaledTime;
        inputEnabledAt = stateEnteredAt + inputDebounceSeconds;
        bool visible = newState != ScreenState.Hidden && newState != ScreenState.HighScoreCinematic;
        if (document != null) { document.enabled = true; document.sortingOrder = sortingOrder; }
        SetVisible(root, visible);
        SetVisible(resultScreen, newState == ScreenState.Clear || newState == ScreenState.GameOver);
        SetVisible(nameScreen, newState == ScreenState.NameEntry);
        SetVisible(leaderboardScreen, newState == ScreenState.Leaderboard);
        SetVisible(selectionScreen, newState == ScreenState.SongSelection || newState == ScreenState.TrackStarting);
        SetVisible(titleScreen, newState == ScreenState.Title);
        SetVisible(pauseScreen, newState == ScreenState.Pause);
        SetVisible(mainMenuScreen, newState == ScreenState.MainMenu);
        SetVisible(optionsScreen, newState == ScreenState.Options);
        SetVisible(aboutScreen, newState == ScreenState.About);
        SetVisible(howToPlayScreen, newState == ScreenState.HowToPlay);
        if (oldState != newState && visible) uiAnimator?.TriggerPage(GetScreenName(newState), newState.ToString(), oldState != ScreenState.Hidden);
        SetGameplayUiHidden(newState != ScreenState.Hidden);
    }

    private static void SetVisible(VisualElement element, bool visible) { if (element != null) element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None; }
    private string GetScreenName(ScreenState s) { switch (s) { case ScreenState.Clear: case ScreenState.GameOver: return "result-screen"; case ScreenState.NameEntry: return "name-screen"; case ScreenState.Leaderboard: return "leaderboard-screen"; case ScreenState.SongSelection: case ScreenState.TrackStarting: return "selection-screen"; case ScreenState.Title: return "title-screen"; case ScreenState.Pause: return "pause-screen"; case ScreenState.MainMenu: return "main-menu-screen"; case ScreenState.Options: return "options-screen"; case ScreenState.About: return "about-screen"; case ScreenState.HowToPlay: return "howto-screen"; default: return string.Empty; } }

    private void Cycle(string elementName) { Debounce(); uiAnimator?.TriggerCycle(elementName); }
    private void Submit(string elementName) { uiAnimator?.TriggerSubmit(elementName); }
    private void Back(string elementName) { uiAnimator?.TriggerBack(elementName); }
    private void Invalid(string elementName) { uiAnimator?.TriggerInvalid(elementName); }
    private void Detail(string elementName) { uiAnimator?.TriggerDetail(elementName); }
    private void Debounce() { inputEnabledAt = Time.unscaledTime + 0.12f; }

    private void ShowPauseMenu()
    {
        if (IsGameplayPaused) return;
        IsGameplayPaused = true;
        timeScaleBeforePause = Time.timeScale;
        Time.timeScale = 0f;
        if (gameController != null && gameController.audioSource != null) gameController.audioSource.Pause();
        selectedPauseItem = 0;
        if (volumeSlider != null) volumeSlider.SetValueWithoutNotify(AudioListener.volume);
        DrawPauseMenu();
        ShowOnly(ScreenState.Pause);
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
        pauseList.Clear();
        for (int i = 0; i < pauseItems.Length; i++)
        {
            Label label = new Label(i == 2 ? "VOLUME   " + Mathf.RoundToInt(AudioListener.volume * 100f) + "%" : pauseItems[i]);
            label.name = "pause-item-" + (i + 1);
            label.AddToClassList("pause-item");
            label.EnableInClassList("active", i == selectedPauseItem);
            label.style.height = 58f;
            label.style.fontSize = i == selectedPauseItem ? 34f : 28f;
            label.style.color = i == selectedPauseItem ? Color.white : new Color(0.55f, 0.55f, 0.55f);
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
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
        if (document == null) document = GetComponent<UIDocument>();
        if (uiAnimator == null) uiAnimator = GetComponent<UiToolkitSpriteAnimator>();
        if (uiAnimator == null) uiAnimator = gameObject.AddComponent<UiToolkitSpriteAnimator>();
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
