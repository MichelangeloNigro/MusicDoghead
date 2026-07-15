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
    private enum ScreenState
    {
        Hidden,
        Clear,
        GameOver,
        NameEntry,
        HighScoreCinematic,
        Leaderboard,
        SongSelection,
        DifficultySelection,
        TrackStarting,
        Title,
        Pause,
        MainMenu,
        Options,
        About,
        HowToPlay
    }

    [Serializable]
    private class ScoreEntry
    {
        public string name;
        public int score;
    }

    [Serializable]
    private class ScoreTable
    {
        public List<ScoreEntry> entries = new();
    }

    private class PlaylistTrackScore
    {
        public string songName;
        public int score;
    }

    private const string DefaultNameCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.-";

    public enum HighScoreCelebrationMode
    {
        None,
        Video,
        InEngineEvent
    }

    [Serializable]
    public class StringEvent : UnityEvent<string> { }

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
    [Tooltip("Usually keep this OFF while testing gameplay. Turn it ON for the final arcade boot flow.")]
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
    [Tooltip("Used when Celebration Mode is Video. Configure the VideoPlayer render mode/camera or RenderTexture in the Inspector.")]
    [SerializeField] private VideoPlayer highScoreVideoPlayer;
    [SerializeField] private VideoClip highScoreVideo;
    [Tooltip("Maximum video time, or the duration of an in-engine celebration before the leaderboard appears.")]
    [SerializeField, Min(0.1f)] private float highScoreCelebrationDuration = 8f;
    [SerializeField] private bool allowSkippingHighScoreCelebration = true;
    [SerializeField] private UnityEvent onHighScoreCelebrationStarted;
    [SerializeField] private UnityEvent onHighScoreCelebrationFinished;

    [Header("Result Text")]
    [TextArea] [SerializeField] private string clearDialogue = "That's {TOTAL} points!";
    [TextArea] [SerializeField] private string gameOverDialogue = "Only joking! Choose another song.";
    [SerializeField] private string clearPrompt = "A: CONTINUE";
    [SerializeField] private string gameOverPrompt = "A: MUSIC SELECT";

    [Header("Menu Feedback + Animation Hooks")]
    [Tooltip("Optional source used for UI one-shots. If empty, one is created on this GameObject at runtime.")]
    [SerializeField] private AudioSource uiAudioSource;
    [SerializeField] private AudioClip menuCycleClip;
    [SerializeField] private AudioClip menuSubmitClip;
    [SerializeField] private AudioClip menuBackClip;
    [SerializeField] private AudioClip menuPageClip;
    [SerializeField] private AudioClip menuInvalidClip;
    [SerializeField, Range(0f, 1f)] private float uiSfxVolume = 1f;
    [SerializeField] private bool useBuiltInUiFeedback = true;
    [SerializeField] private bool animateIdleUi = true;
    [SerializeField, Min(0f)] private float idleMovePixels = 3f;
    [SerializeField, Range(0f, 0.08f)] private float idleScaleAmount = 0.018f;
    [SerializeField, Min(0.1f)] private float idleAnimationSpeed = 1.25f;
    [SerializeField, Min(0.01f)] private float entryPulseSeconds = 0.18f;
    [SerializeField, Min(0.01f)] private float pagePulseSeconds = 0.24f;
    [SerializeField] private UnityEvent onMenuCycle;
    [SerializeField] private UnityEvent onMenuSubmit;
    [SerializeField] private UnityEvent onMenuBack;
    [SerializeField] private UnityEvent onMenuPageChanged;
    [SerializeField] private UnityEvent onMenuInvalid;
    [SerializeField] private StringEvent onFocusedElementChanged;
    [SerializeField] private StringEvent onScreenChanged;

    [Header("Optional Gameplay UI To Hide")]
    [Tooltip("Canvas/HUD objects that should disappear while the clear, game-over, leaderboard, name-entry or song-select screens are visible.")]
    [SerializeField] private GameObject[] gameplayUiToHideWhileArcadeScreenVisible;

    private VisualElement root;
    private VisualElement resultScreen;
    private VisualElement nameScreen;
    private VisualElement leaderboardScreen;
    private VisualElement selectionScreen;
    private VisualElement titleScreen;
    private VisualElement pauseScreen;
    private VisualElement mainMenuScreen;
    private VisualElement optionsScreen;
    private VisualElement aboutScreen;
    private VisualElement howToPlayScreen;
    private VisualElement pauseList;
    private Slider volumeSlider;
    private VisualElement characterImage;
    private VisualElement nameSlots;
    private VisualElement leaderboardRows;
    private VisualElement selectionList;
    private VisualElement selectionRating;
    private VisualElement selectionLevelRatings;
    private VisualElement selectionPlaylistColumns;
    private VisualElement selectionPlaylistSongs;
    private VisualElement selectionPlaylistLeaderboard;
    private VisualElement howToObstacleList;
    private VisualElement optionsVolumeFill;
    private readonly Dictionary<string, Coroutine> uiFeedbackRoutines = new();
    private string lastFocusedElementName = string.Empty;
    private bool documentBuilt;

    private readonly Dictionary<GameObject, bool> cachedGameplayUiState = new();
    private readonly List<string> songNames = new();
    private List<RhythmChartLibraryEntry> difficultyEntries = new();
    private int[] nameCharacterIndices;

    private ScreenState state = ScreenState.Hidden;
    private float stateEnteredAt;
    private float inputEnabledAt;
    private int finalScore;
    private int baseScore;
    private int formBonus;
    private int selectedNameSlot;
    private int selectedSong;
    private int selectedDifficulty;
    private bool playlistTab;
    private int selectedPlaylist;
    private readonly List<RhythmChartLibraryEntry> playlistQueue = new();
    private int playlistTrackIndex = -1;
    private Coroutine playlistTransition;
    private string resultSongName = "UNKNOWN SONG";
    private string resultLeaderboardName = "UNKNOWN SONG";
    private string activePlaylistName = string.Empty;
    private bool awaitingPlaylistResult;
    private readonly List<PlaylistTrackScore> playlistTrackScores = new();
    private bool subscribed;
    private int selectedPauseItem;
    private int selectedMainItem;
    private int selectedOptionsItem;
    private float timeScaleBeforePause = 1f;
    private readonly string[] pauseItems = { "CONTINUE", "BACK TO SONG SELECTION", "VOLUME", "EXIT" };
    private readonly string[] mainMenuItems = { "MUSIC SELECTION", "OPTIONS", "ABOUT", "HOW TO PLAY", "EXIT" };
    private readonly string[] mainMenuDescriptions =
    {
        "CHOOSE A SINGLE TRACK OR PLAYLIST",
        "AUDIO AND LEADERBOARD SETTINGS",
        "CREDITS AND INFORMATION",
        "OBSTACLES AND THEIR BUTTONS",
        "CLOSE THE GAME"
    };
    private readonly string[] optionsItems = { "VOLUME", "RESTORE LEADERBOARDS" };

    public static bool IsGameplayPaused { get; private set; }

    public bool IsShowingArcadeScreen => state != ScreenState.Hidden;

    private void Awake()
    {
        AutoFindReferences();
        EnsureUiAudioSource();
        BuildDocument();
        documentBuilt = true;
        RefreshSongCatalog();
        nameCharacterIndices = new int[Mathf.Max(1, nameSlotCount)];

        AudioListener.volume = PlayerPrefs.GetFloat("MusicDoghead.MasterVolume", 1f);
        if (showTitleScreenOnAwake)
            ShowTitleScreen();
        else if (showSongSelectionOnAwake)
            ShowSongSelection();
        else
            ShowOnly(ScreenState.Hidden);
    }

    private void OnEnable()
    {
        AutoFindReferences();
        SubscribeEvents();
    }

    private void OnDisable()
    {
        UnsubscribeEvents();
        ResumePausedGameplay(false);
        SetGameplayUiHidden(false);
        ClearUiFeedbackRoutines();
    }

    private void Update()
    {
        bool pauseChord = Input.GetKey(KeyCode.LeftArrow) && Input.GetKeyDown(GetConfirmKey());
        if (state == ScreenState.Hidden && pauseChord)
        {
            ShowPauseMenu();
            return;
        }

        if (state == ScreenState.Hidden)
            return;

        AnimateCharacter();
        AnimateMenuIdle();

        if (Time.unscaledTime < inputEnabledAt)
            return;

        if (state == ScreenState.Clear && Time.unscaledTime - stateEnteredAt >= clearScreenSeconds)
        {
            ShowNameEntry();
            return;
        }

        bool confirm = Input.GetKeyDown(GetConfirmKey()) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space);
        bool back = Input.GetKeyDown(GetBackKey()) || Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace);
        bool up = Input.GetKeyDown(GetUpKey());
        bool down = Input.GetKeyDown(GetDownKey());
        bool left = Input.GetKeyDown(KeyCode.LeftArrow);
        bool right = Input.GetKeyDown(KeyCode.RightArrow);

        if (state == ScreenState.Title)
        {
            if (Input.anyKeyDown)
            {
                TriggerSubmitFeedback("title-prompt");
                ShowMainMenu();
            }
            return;
        }

        if (state == ScreenState.Pause)
        {
            HandlePauseInput(up, down, left, right, confirm, back);
            return;
        }

        if (state == ScreenState.MainMenu)
        {
            HandleMainMenu(up, down, confirm, back);
            return;
        }

        if (state == ScreenState.Options)
        {
            HandleOptionsMenu(up, down, left, right, confirm, back);
            return;
        }

        if (state is ScreenState.About or ScreenState.HowToPlay)
        {
            if (confirm || back)
            {
                TriggerBackFeedback(state == ScreenState.About ? "about-prompt" : "howto-prompt");
                ShowMainMenu();
            }
            return;
        }

        if (state == ScreenState.HighScoreCinematic)
        {
            UpdateHighScoreCelebration(confirm);
            return;
        }

        switch (state)
        {
            case ScreenState.Clear:
                if (confirm)
                {
                    TriggerSubmitFeedback("result-prompt");
                    ShowNameEntry();
                }
                break;

            case ScreenState.GameOver:
                if (confirm)
                {
                    TriggerSubmitFeedback("result-prompt");
                    ShowSongSelection();
                }
                break;

            case ScreenState.NameEntry:
                HandleNameInput(up, down, confirm, back);
                break;

            case ScreenState.Leaderboard:
                if (confirm)
                {
                    TriggerSubmitFeedback("leaderboard-prompt");
                    ShowSongSelection();
                }
                break;

            case ScreenState.SongSelection:
                HandleSongSelection(up, down, left, right, confirm, back);
                break;

            case ScreenState.DifficultySelection:
                HandleDifficultySelection(up, down, confirm, back);
                break;
        }
    }

    private void SubscribeEvents()
    {
        if (subscribed || evolutionSystem == null)
            return;

        evolutionSystem.GameOver += HandleGameOver;
        evolutionSystem.EndBonusApplied += HandleClear;
        if (gameController != null)
            gameController.SongEnded += HandlePlaylistTrackEnded;
        subscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (!subscribed || evolutionSystem == null)
            return;

        evolutionSystem.GameOver -= HandleGameOver;
        evolutionSystem.EndBonusApplied -= HandleClear;
        if (gameController != null)
            gameController.SongEnded -= HandlePlaylistTrackEnded;
        subscribed = false;
    }

    private void HandleClear(int appliedFormBonus)
    {
        formBonus = Mathf.Max(0, appliedFormBonus);
        if (awaitingPlaylistResult)
        {
            int finalTrackScore = Mathf.Max(0, (scoreSystem != null ? scoreSystem.hiddenScore : formBonus) - formBonus);
            playlistTrackScores.Add(new PlaylistTrackScore { songName = GetCurrentSongName(), score = finalTrackScore });
            baseScore = playlistTrackScores.Sum(track => track.score);
            finalScore = baseScore + formBonus;
            resultSongName = activePlaylistName;
            resultLeaderboardName = "PLAYLIST:" + activePlaylistName;
            awaitingPlaylistResult = false;
        }
        else
        {
            finalScore = scoreSystem != null ? scoreSystem.hiddenScore : formBonus;
            baseScore = Mathf.Max(0, finalScore - formBonus);
            resultSongName = GetCurrentSongName();
            resultLeaderboardName = resultSongName;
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
        finalScore = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        baseScore = finalScore;
        formBonus = 0;
        resultSongName = GetCurrentSongName();

        StopGameplayForGameOver();
        ConfigureResult(true, baseScore, formBonus, finalScore);
        ShowOnly(ScreenState.GameOver);
    }

    private void ConfigureResult(bool gameOver, int basePoints, int bonus, int total)
    {
        if (resultScreen == null)
            return;

        resultScreen.EnableInClassList("game-over-layout", gameOver);
        SetText("result-title", gameOver ? "GAME OVER!" : "CLEAR!");
        string scoreBreakdown = playlistTrackScores.Count > 0
            ? string.Join("\n", playlistTrackScores.Select(track => $"{track.songName}  {track.score:N0}"))
            : $"BASE POINTS  {basePoints:N0}";
        SetText("base-score", gameOver ? $"POINTS  {basePoints:N0}" : scoreBreakdown);
        SetText("bonus-score", gameOver ? string.Empty : $"+ FORM BONUS  {bonus:N0}");
        SetText("final-score", gameOver ? string.Empty : $"TOTAL  {total:N0}");
        SetText("result-dialogue", FormatResultText(gameOver ? gameOverDialogue : clearDialogue, basePoints, bonus, total));
        SetText("result-prompt", FormatControlPrompt(gameOver ? gameOverPrompt : clearPrompt));

        ApplyCharacterSprite(gameOver);
        ApplyResultInlineLayout(gameOver);
    }

    private string FormatResultText(string template, int basePoints, int bonus, int total)
    {
        if (string.IsNullOrEmpty(template))
            return string.Empty;

        return template
            .Replace("{BASE}", basePoints.ToString("N0"))
            .Replace("{BONUS}", bonus.ToString("N0"))
            .Replace("{TOTAL}", total.ToString("N0"))
            .Replace("{SONG}", resultSongName);
    }

    private void ApplyCharacterSprite(bool gameOver)
    {
        if (characterImage == null)
            return;

        characterImage.RemoveFromClassList(gameOver ? "character-left" : "character-right");
        characterImage.AddToClassList(gameOver ? "character-right" : "character-left");

        if (characterRenderer == null || characterRenderer.sprite == null)
        {
            characterImage.style.backgroundImage = StyleKeyword.None;
            return;
        }

        characterImage.style.backgroundImage = new StyleBackground(characterRenderer.sprite);
        characterImage.style.unityBackgroundImageTintColor = characterRenderer.color;
    }

    private void ShowNameEntry()
    {
        int count = Mathf.Max(1, nameSlotCount);
        if (nameCharacterIndices == null || nameCharacterIndices.Length != count)
            nameCharacterIndices = new int[count];

        selectedNameSlot = 0;
        Array.Clear(nameCharacterIndices, 0, nameCharacterIndices.Length);
        DrawNameSlots();
        string confirm = GetKeyDisplayName(GetConfirmKey());
        string back = GetKeyDisplayName(GetBackKey());
        SetText("name-prompt", allowBackButtonInNameEntry
            ? $"UP / DOWN: LETTER    {confirm}: CONFIRM    {back}: BACK"
            : $"UP / DOWN: LETTER    {confirm}: CONFIRM");
        ShowOnly(ScreenState.NameEntry);
    }

    private void HandleNameInput(bool up, bool down, bool confirm, bool back)
    {
        if (nameCharacterIndices == null || nameCharacterIndices.Length == 0)
            return;

        string alphabet = GetNameAlphabet();

        if (up || down)
        {
            int direction = up ? 1 : -1;
            nameCharacterIndices[selectedNameSlot] = Mod(nameCharacterIndices[selectedNameSlot] + direction, alphabet.Length);
            DrawNameSlots();
            Debounce($"name-slot-{selectedNameSlot + 1}");
        }

        if (back && allowBackButtonInNameEntry)
        {
            TriggerBackFeedback("name-slots");
            selectedNameSlot = Mathf.Max(0, selectedNameSlot - 1);
            DrawNameSlots();
            Debounce($"name-slot-{selectedNameSlot + 1}");
            return;
        }

        if (!confirm)
            return;

        TriggerSubmitFeedback($"name-slot-{selectedNameSlot + 1}");
        selectedNameSlot++;
        if (selectedNameSlot >= nameCharacterIndices.Length)
        {
            string playerName = new string(nameCharacterIndices.Select(index => alphabet[index]).ToArray());
            foreach (PlaylistTrackScore track in playlistTrackScores)
                SaveScore(track.songName, playerName, track.score);

            bool isNewNumberOne = SaveScore(resultLeaderboardName, playerName, finalScore);
            if (isNewNumberOne)
                StartHighScoreCelebration();
            else
                ShowLeaderboard();
        }
        else
        {
            DrawNameSlots();
            Debounce();
        }
    }

    private void DrawNameSlots()
    {
        if (nameSlots == null)
            return;

        string alphabet = GetNameAlphabet();
        nameSlots.Clear();

        for (int i = 0; i < nameCharacterIndices.Length; i++)
        {
            Label slot = new Label(alphabet[nameCharacterIndices[i]].ToString());
            slot.name = $"name-slot-{i + 1}";
            slot.AddToClassList("name-slot");
            slot.AddToClassList("idle-target");
            slot.EnableInClassList("active", i == selectedNameSlot);
            slot.EnableInClassList("active-entry", i == selectedNameSlot);
            nameSlots.Add(slot);
        }
    }

    private void ShowLeaderboard()
    {
        SetText("leaderboard-song", resultSongName);
        SetText("leaderboard-prompt", $"{GetKeyDisplayName(GetConfirmKey())}: MUSIC SELECT");

        VisualElement songBalloon = leaderboardScreen?.Q<VisualElement>(className: "song-balloon");
        if (songBalloon != null)
        {
            songBalloon.style.left = Length.Percent(4f);
            songBalloon.style.top = StyleKeyword.Auto;
            songBalloon.style.bottom = Length.Percent(5f);
            songBalloon.style.maxWidth = Length.Percent(40f);
        }

        if (leaderboardRows != null)
        {
            leaderboardRows.Clear();
            List<ScoreEntry> scores = LoadScores(resultLeaderboardName);

            for (int i = 0; i < 5; i++)
            {
                ScoreEntry entry = i < scores.Count ? scores[i] : new ScoreEntry { name = "-----", score = 0 };
                VisualElement row = new VisualElement();
                row.AddToClassList("leaderboard-row");
                row.EnableInClassList("new-score-row", string.Equals(entry.name, GetSubmittedName(), StringComparison.OrdinalIgnoreCase) && entry.score == finalScore);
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
        if (highScoreCelebrationMode == HighScoreCelebrationMode.None)
        {
            ShowLeaderboard();
            return;
        }

        if (highScoreCelebrationMode == HighScoreCelebrationMode.Video)
        {
            if (highScoreVideoPlayer == null || highScoreVideo == null)
            {
                Debug.LogWarning("New high-score video mode is selected, but no VideoPlayer or VideoClip is assigned.", this);
                ShowLeaderboard();
                return;
            }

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
        bool skipped = allowSkippingHighScoreCelebration && confirm;
        bool timedOut = elapsed >= highScoreCelebrationDuration;
        bool videoFinished = highScoreCelebrationMode == HighScoreCelebrationMode.Video &&
                             elapsed > 0.25f && highScoreVideoPlayer != null &&
                             highScoreVideoPlayer.frame > 0 && !highScoreVideoPlayer.isPlaying;

        if (skipped || timedOut || videoFinished)
            FinishHighScoreCelebration();
    }

    private void FinishHighScoreCelebration()
    {
        if (highScoreVideoPlayer != null && highScoreVideoPlayer.isPlaying)
            highScoreVideoPlayer.Stop();
        onHighScoreCelebrationFinished?.Invoke();
        ShowLeaderboard();
    }

    public void ShowSongSelection()
    {
        RefreshSongCatalog();
        selectedSong = Mathf.Clamp(selectedSong, 0, Mathf.Max(0, songNames.Count - 1));
        DrawSongSelection();
        ShowOnly(ScreenState.SongSelection);
    }

    private void ShowTitleScreen()
    {
        ShowOnly(ScreenState.Title);
    }

    public void ShowMainMenu()
    {
        selectedMainItem = Mathf.Clamp(selectedMainItem, 0, mainMenuItems.Length - 1);
        DrawMainMenu();
        ShowOnly(ScreenState.MainMenu);
    }

    private void HandleMainMenu(bool up, bool down, bool confirm, bool back)
    {
        if (up || down)
        {
            selectedMainItem = Mod(selectedMainItem + (down ? 1 : -1), mainMenuItems.Length);
            DrawMainMenu();
            Debounce("main-wheel-active");
        }

        if (back)
            return;

        if (!confirm)
            return;

        TriggerSubmitFeedback("main-wheel-active");
        switch (selectedMainItem)
        {
            case 0: ShowSongSelection(); break;
            case 1: ShowOptionsMenu(); break;
            case 2: ShowAbout(); break;
            case 3: ShowHowToPlay(); break;
            case 4: ExitGame(); break;
        }
    }

    private void DrawMainMenu()
    {
        DrawWheel("main-wheel", mainMenuItems, selectedMainItem, "EXIT");
        SetText("main-menu-description", mainMenuDescriptions[selectedMainItem]);
        SetText("main-menu-prompt", $"UP / DOWN: CHOOSE    {GetKeyDisplayName(GetConfirmKey())}: ENTER");
    }

    private void ShowOptionsMenu()
    {
        selectedOptionsItem = Mathf.Clamp(selectedOptionsItem, 0, optionsItems.Length - 1);
        SetText("options-status", string.Empty);
        DrawOptionsMenu();
        ShowOnly(ScreenState.Options);
    }

    private void HandleOptionsMenu(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (back)
        {
            TriggerBackFeedback("options-wheel-back");
            ShowMainMenu();
            return;
        }

        if (up || down)
        {
            selectedOptionsItem = Mod(selectedOptionsItem + (down ? 1 : -1), optionsItems.Length);
            SetText("options-status", string.Empty);
            DrawOptionsMenu();
            Debounce("options-wheel-active");
        }

        if (selectedOptionsItem == 0 && (left || right))
        {
            SetMasterVolume(AudioListener.volume + (right ? 0.05f : -0.05f));
            DrawOptionsMenu();
            Debounce("options-volume-dial");
        }

        if (!confirm)
            return;

        TriggerSubmitFeedback("options-wheel-active");
        if (selectedOptionsItem == 1)
        {
            RestoreLeaderboards();
            SetText("options-status", "LEADERBOARDS RESTORED");
            PulseElementByName("options-status", "detail-refresh", entryPulseSeconds);
        }
    }

    private void DrawOptionsMenu()
    {
        DrawWheel("options-wheel", optionsItems, selectedOptionsItem, "BACK");
        int percent = Mathf.RoundToInt(AudioListener.volume * 100f);
        SetText("options-volume-percent", $"{percent}%");
        if (optionsVolumeFill != null)
            optionsVolumeFill.style.height = Length.Percent(Mathf.Max(5f, percent));
        SetText("options-prompt", $"UP / DOWN: CHOOSE    LEFT / RIGHT: VOLUME    {GetKeyDisplayName(GetConfirmKey())}: APPLY    {GetKeyDisplayName(GetBackKey())}: BACK");
    }

    private void ShowAbout()
    {
        SetText("about-text", aboutText);
        SetText("about-prompt", $"{GetKeyDisplayName(GetConfirmKey())} / {GetKeyDisplayName(GetBackKey())}: BACK");
        ShowOnly(ScreenState.About);
    }

    private void ShowHowToPlay()
    {
        DrawHowToPlay();
        ShowOnly(ScreenState.HowToPlay);
    }

    private void DrawHowToPlay()
    {
        if (howToObstacleList == null)
            return;

        string a = GetKeyDisplayName(GetConfirmKey());
        string b = GetKeyDisplayName(GetBackKey());
        string up = GetKeyDisplayName(GetUpKey());
        string down = GetKeyDisplayName(GetDownKey());
        string[] rows =
        {
            $"OBSTACLE A                 {a}",
            $"OBSTACLE B                 {b}",
            $"OBSTACLE UP                {up}",
            $"OBSTACLE DOWN              {down}",
            $"OBSTACLE A + B             {a} + {b}",
            $"OBSTACLE A + UP            {a} + {up}",
            $"OBSTACLE A + DOWN          {a} + {down}",
            $"OBSTACLE B + UP            {b} + {up}",
            $"OBSTACLE B + DOWN          {b} + {down}"
        };

        howToObstacleList.Clear();
        foreach (string row in rows)
            howToObstacleList.Add(LabelWithClass(row, "howto-row"));
        SetText("howto-prompt", $"{a} / {b}: BACK");
    }

    private void DrawWheel(string prefix, IReadOnlyList<string> items, int active, string backText)
    {
        ApplyWheelRuntimeClasses(prefix);

        if (items == null || items.Count == 0)
        {
            SetText(prefix + "-active", "NO ITEMS");
            SetText(prefix + "-previous", string.Empty);
            SetText(prefix + "-next", string.Empty);
        }
        else
        {
            int safeActive = Mod(active, items.Count);
            SetText(prefix + "-active", items[safeActive]);
            SetText(prefix + "-previous", items[Mod(safeActive - 1, items.Count)]);
            SetText(prefix + "-next", items[Mod(safeActive + 1, items.Count)]);
        }

        SetText(prefix + "-back", backText);
        PulseElementByName(prefix + "-active", "entry-change", entryPulseSeconds);
        NotifyFocusedElement(prefix + "-active");
    }

    private void RestoreLeaderboards()
    {
        HashSet<string> leaderboardNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (string songName in songNames)
            leaderboardNames.Add(songName);
        foreach (RhythmPlaylist playlist in GetPlaylists())
            leaderboardNames.Add("PLAYLIST:" + playlist.name);
        if (!string.IsNullOrWhiteSpace(resultLeaderboardName))
            leaderboardNames.Add(resultLeaderboardName);

        foreach (string leaderboardName in leaderboardNames)
            PlayerPrefs.DeleteKey(LeaderboardKey(leaderboardName));
        PlayerPrefs.Save();
    }

    private static void ExitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    private void ShowPauseMenu()
    {
        if (IsGameplayPaused)
            return;

        IsGameplayPaused = true;
        timeScaleBeforePause = Time.timeScale;
        Time.timeScale = 0f;
        gameController?.audioSource?.Pause();
        selectedPauseItem = 0;
        if (volumeSlider != null)
            volumeSlider.SetValueWithoutNotify(AudioListener.volume);
        DrawPauseMenu();
        ShowOnly(ScreenState.Pause);
    }

    private void HandlePauseInput(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (up || down)
        {
            selectedPauseItem = Mod(selectedPauseItem + (down ? 1 : -1), pauseItems.Length);
            DrawPauseMenu();
            Debounce($"pause-item-{selectedPauseItem + 1}");
        }

        if (selectedPauseItem == 2 && (left || right))
        {
            SetMasterVolume(AudioListener.volume + (right ? 0.05f : -0.05f));
            DrawPauseMenu();
            Debounce("pause-volume");
        }

        if (back)
        {
            TriggerBackFeedback("pause-list");
            ResumePausedGameplay(true);
            return;
        }

        if (!confirm)
            return;

        TriggerSubmitFeedback($"pause-item-{selectedPauseItem + 1}");
        switch (selectedPauseItem)
        {
            case 0:
                ResumePausedGameplay(true);
                break;
            case 1:
                ResumePausedGameplay(false);
                gameController?.EditorStop();
                CancelPlaylistSession();
                ShowSongSelection();
                break;
            case 2:
                break;
            case 3:
                ResumePausedGameplay(false);
                Application.Quit();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#endif
                break;
        }
    }

    private void DrawPauseMenu()
    {
        if (pauseList == null)
            return;

        pauseList.Clear();
        for (int i = 0; i < pauseItems.Length; i++)
        {
            Label label = new Label(i == 2 ? $"VOLUME   {Mathf.RoundToInt(AudioListener.volume * 100f)}%" : pauseItems[i]);
            label.name = $"pause-item-{i + 1}";
            label.AddToClassList("pause-item");
            label.AddToClassList("idle-target");
            label.EnableInClassList("active", i == selectedPauseItem);
            label.EnableInClassList("active-entry", i == selectedPauseItem);
            label.style.height = 58f;
            label.style.fontSize = i == selectedPauseItem ? 34f : 28f;
            label.style.color = i == selectedPauseItem ? Color.white : new Color(0.55f, 0.55f, 0.55f);
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            pauseList.Add(label);

            if (i == 2)
            {
                volumeSlider ??= new Slider(0f, 1f);
                volumeSlider.name = "pause-volume";
                volumeSlider.SetValueWithoutNotify(AudioListener.volume);
                pauseList.Add(volumeSlider);
            }
        }
    }

    private void ResumePausedGameplay(bool returnToGame)
    {
        if (!IsGameplayPaused)
            return;

        Time.timeScale = timeScaleBeforePause;
        IsGameplayPaused = false;
        if (returnToGame)
        {
            gameController?.audioSource?.UnPause();
            ShowOnly(ScreenState.Hidden);
        }
    }

    private void SetMasterVolume(float value)
    {
        value = Mathf.Clamp01(value);
        AudioListener.volume = value;
        if (volumeSlider != null)
            volumeSlider.SetValueWithoutNotify(value);
        PlayerPrefs.SetFloat("MusicDoghead.MasterVolume", value);
        PlayerPrefs.Save();
    }

    private void HandleSongSelection(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        int itemCount = playlistTab ? GetPlaylists().Count : songNames.Count;

        if (back)
        {
            TriggerBackFeedback("selection-wheel-back");
            ShowMainMenu();
            return;
        }

        if (left || right)
        {
            playlistTab = !playlistTab;
            DrawSongSelection();
            Debounce("selection-wheel-active");
            PulseElementByName("selection-detail-panel", "detail-refresh", entryPulseSeconds);
            return;
        }

        if (itemCount == 0)
        {
            if (confirm)
                TriggerInvalidFeedback("selection-wheel-active");
            return;
        }

        if (up || down)
        {
            if (playlistTab)
                selectedPlaylist = Mod(selectedPlaylist + (down ? 1 : -1), itemCount);
            else
                selectedSong = Mod(selectedSong + (down ? 1 : -1), itemCount);
            DrawSongSelection();
            Debounce("selection-wheel-active");
            PulseElementByName("selection-detail-panel", "detail-refresh", entryPulseSeconds);
        }

        if (!confirm)
            return;

        TriggerSubmitFeedback("selection-wheel-active");
        difficultyEntries = playlistTab
            ? GetDifficultyEntriesForPlaylist(GetPlaylists()[selectedPlaylist])
            : GetEntriesForSong(songNames[selectedSong]);
        selectedDifficulty = 0;
        DrawDifficultySelection();
        ShowOnly(ScreenState.DifficultySelection);
    }

    private void HandleDifficultySelection(bool up, bool down, bool confirm, bool back)
    {
        if (back)
        {
            TriggerBackFeedback("selection-wheel-back");
            ShowSongSelection();
            return;
        }

        if (difficultyEntries == null || difficultyEntries.Count == 0)
        {
            if (confirm)
                TriggerInvalidFeedback("selection-wheel-active");
            return;
        }

        if (up || down)
        {
            selectedDifficulty = Mod(selectedDifficulty + (down ? 1 : -1), difficultyEntries.Count);
            DrawDifficultySelection();
            Debounce("selection-wheel-active");
            PulseElementByName("selection-detail-panel", "detail-refresh", entryPulseSeconds);
        }

        if (confirm)
        {
            TriggerSubmitFeedback("selection-wheel-active");
            if (playlistTab)
                StartSelectedPlaylist(difficultyEntries[selectedDifficulty].difficulty);
            else
                StartSelectedChart(difficultyEntries[selectedDifficulty]);
        }
    }

    private void DrawSongSelection()
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        SetText("selection-title", playlistTab ? "PLAYLISTS" : "SINGLE TRACKS");

        if (!playlistTab)
        {
            SetSelectionDetailMode(false);
            DrawWheel("selection-wheel", songNames, selectedSong, "BACK");
            SetText("selection-song", songNames.Count == 0 ? "NO CHARTS FOUND" : songNames[selectedSong]);
            SetText("selection-difficulty", "SELECT A TRACK");
            SetDifficultyRating(songNames.Count == 0 ? 0 : GetSongDifficultyRating(songNames[selectedSong]));
            DrawLevelRatings(songNames.Count == 0 ? string.Empty : songNames[selectedSong]);
            SetText("selection-detail-title", "LEADERBOARD");
            DrawCompactLeaderboard(songNames.Count == 0 ? string.Empty : songNames[selectedSong]);
        }
        else
        {
            SetSelectionDetailMode(true);
            RhythmPlaylist playlist = playlists.Count == 0 ? null : playlists[Mathf.Clamp(selectedPlaylist, 0, playlists.Count - 1)];
            DrawWheel("selection-wheel", playlists.Select(item => item.name).ToList(), selectedPlaylist, "BACK");
            SetText("selection-song", playlist == null ? "NO PLAYLISTS" : playlist.name);
            SetText("selection-difficulty", playlist == null ? "TAG TRACKS IN THE CHART LIBRARY" : $"{playlist.songNames.Count} TRACKS");
            SetDifficultyRating(playlist == null ? 0 : GetPlaylistDifficultyRating(playlist));
            SetText("selection-detail-title", playlist == null ? "PLAYLIST" : playlist.name);
            DrawActivePlaylistDetails(playlist);
        }

        SetText("selection-prompt", $"UP / DOWN: SELECT    LEFT / RIGHT: SINGLE / PLAYLIST    {GetKeyDisplayName(GetConfirmKey())}: DIFFICULTY    {GetKeyDisplayName(GetBackKey())}: BACK");
        PulseElementByName("selection-detail-panel", "detail-refresh", entryPulseSeconds);
    }

    private void DrawDifficultySelection()
    {
        SetSelectionDetailMode(false);
        SetVisible(selectionLevelRatings, false);
        SetText("selection-title", "DIFFICULTY");
        List<string> difficulties = difficultyEntries.Select(entry => entry.difficulty.ToUpperInvariant()).ToList();
        DrawWheel("selection-wheel", difficulties, selectedDifficulty, "BACK");
        SetText("selection-song", difficultyEntries.Count == 0 ? "NO DIFFICULTIES" : difficultyEntries[selectedDifficulty].difficulty.ToUpperInvariant());
        SetText("selection-difficulty", difficultyEntries.Count == 0 ? "NO DIFFICULTIES" : difficultyEntries[selectedDifficulty].difficulty.ToUpperInvariant());
        SetDifficultyRating(difficultyEntries.Count == 0 ? 0 : difficultyEntries[selectedDifficulty].difficultyRating);
        SetText("selection-detail-title", playlistTab ? GetPlaylists()[selectedPlaylist].name : (songNames.Count == 0 ? "SONG" : songNames[selectedSong]));
        DrawDifficultyDetails();
        SetText("selection-prompt", $"UP / DOWN: SELECT    {GetKeyDisplayName(GetConfirmKey())}: PLAY    {GetKeyDisplayName(GetBackKey())}: BACK");
        PulseElementByName("selection-detail-panel", "detail-refresh", entryPulseSeconds);
    }

    private void DrawActivePlaylistDetails(RhythmPlaylist playlist)
    {
        if (selectionPlaylistSongs == null || selectionPlaylistLeaderboard == null)
            return;
        selectionPlaylistSongs.Clear();
        selectionPlaylistLeaderboard.Clear();
        if (playlist == null)
        {
            selectionPlaylistSongs.Add(LabelWithClass("TAG PLAYLISTS IN THE CHART LIBRARY", "selection-item"));
            selectionPlaylistLeaderboard.Add(LabelWithClass("NO PLAYLIST SELECTED", "selection-item"));
            return;
        }

        foreach (string song in playlist.songNames)
            selectionPlaylistSongs.Add(LabelWithClass(song, "selection-item"));
        PopulateCompactLeaderboard(selectionPlaylistLeaderboard, "PLAYLIST:" + playlist.name);
    }

    private void DrawCompactLeaderboard(string leaderboardName)
    {
        if (selectionList == null)
            return;
        PopulateCompactLeaderboard(selectionList, leaderboardName);
    }

    private static void PopulateCompactLeaderboard(VisualElement container, string leaderboardName)
    {
        container.Clear();
        if (string.IsNullOrWhiteSpace(leaderboardName))
        {
            container.Add(LabelWithClass("NO SONG SELECTED", "selection-item"));
            return;
        }

        List<ScoreEntry> scores = LoadScores(leaderboardName);
        if (scores.Count == 0)
        {
            container.Add(LabelWithClass("NO SCORES YET", "selection-item"));
            return;
        }

        for (int i = 0; i < Mathf.Min(5, scores.Count); i++)
            container.Add(LabelWithClass($"{i + 1}.  {scores[i].name}    {scores[i].score:N0}", "selection-item"));
    }

    private void SetSelectionDetailMode(bool playlistMode)
    {
        SetVisible(selectionList, !playlistMode);
        SetVisible(selectionPlaylistColumns, playlistMode);
        SetVisible(selectionLevelRatings, !playlistMode);
    }

    private void DrawLevelRatings(string songName)
    {
        List<RhythmChartLibraryEntry> entries = string.IsNullOrWhiteSpace(songName)
            ? new List<RhythmChartLibraryEntry>()
            : GetEntriesForSong(songName);
        DrawLevelRating("easy", entries);
        DrawLevelRating("medium", entries);
        DrawLevelRating("hard", entries);
    }

    private void DrawLevelRating(string difficulty, IReadOnlyList<RhythmChartLibraryEntry> entries)
    {
        RhythmChartLibraryEntry entry = entries
            .Where(item => string.Equals(item.difficulty, difficulty, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.difficultyRating)
            .FirstOrDefault();
        VisualElement row = root?.Q<VisualElement>($"selection-level-{difficulty}");
        row?.EnableInClassList("available", entry != null);
        SetText($"selection-level-{difficulty}-score", entry == null ? ": -/10" : $": {Mathf.Clamp(entry.difficultyRating, 1, 10)}/10");
    }

    private void DrawDifficultyDetails()
    {
        if (selectionList == null)
            return;
        selectionList.Clear();
        if (difficultyEntries == null || difficultyEntries.Count == 0)
            return;

        RhythmChartLibraryEntry entry = difficultyEntries[selectedDifficulty];
        selectionList.Add(LabelWithClass($"DIFFICULTY  {entry.difficulty.ToUpperInvariant()}", "selection-item"));
        selectionList.Add(LabelWithClass($"RATING  {Mathf.Clamp(entry.difficultyRating, 1, 10)} / 10", "selection-item"));
        if (playlistTab)
            selectionList.Add(LabelWithClass($"{GetPlaylists()[selectedPlaylist].songNames.Count} TRACKS, NO PAUSE", "selection-item"));
    }

    private void SetDifficultyRating(int rating)
    {
        rating = Mathf.Clamp(rating, 0, 10);
        for (int i = 1; i <= 10; i++)
        {
            VisualElement pip = root?.Q<VisualElement>($"difficulty-pip-{i}");
            pip?.EnableInClassList("active", i <= rating);
        }
    }

    private int GetSongDifficultyRating(string songName)
    {
        List<RhythmChartLibraryEntry> entries = GetEntriesForSong(songName);
        return entries.Count == 0
            ? 0
            : Mathf.CeilToInt((float)entries.Average(entry => Mathf.Clamp(entry.difficultyRating, 1, 10)));
    }

    private int GetPlaylistDifficultyRating(RhythmPlaylist playlist)
    {
        if (playlist?.songNames == null || playlist.songNames.Count == 0)
            return 0;
        return Mathf.CeilToInt((float)playlist.songNames.Average(GetSongDifficultyRating));
    }

    private void DrawSelectionItems(IReadOnlyList<string> items, int active)
    {
        if (selectionList == null)
            return;

        selectionList.Clear();

        if (items == null || items.Count == 0)
        {
            Label empty = new Label("NO ITEMS");
            empty.AddToClassList("selection-item");
            empty.AddToClassList("active");
            selectionList.Add(empty);
            return;
        }

        for (int i = 0; i < items.Count; i++)
        {
            Label label = new Label(items[i]);
            label.AddToClassList("selection-item");
            label.EnableInClassList("active", i == active);
            selectionList.Add(label);
        }
    }

    private List<RhythmPlaylist> GetPlaylists()
    {
        if (chartLibrary == null || chartLibrary.playlists == null)
            return new List<RhythmPlaylist>();
        return chartLibrary.playlists
            .Where(playlist => playlist != null && !string.IsNullOrWhiteSpace(playlist.name) && playlist.songNames != null && playlist.songNames.Count > 0)
            .ToList();
    }

    private List<RhythmChartLibraryEntry> GetDifficultyEntriesForPlaylist(RhythmPlaylist playlist)
    {
        if (playlist?.songNames == null || playlist.songNames.Count == 0)
            return new List<RhythmChartLibraryEntry>();

        return playlist.songNames
            .SelectMany(GetEntriesForSong)
            .GroupBy(entry => entry.difficulty, StringComparer.OrdinalIgnoreCase)
            .Where(group => playlist.songNames.All(song => GetEntriesForSong(song).Any(entry => string.Equals(entry.difficulty, group.Key, StringComparison.OrdinalIgnoreCase))))
            .Select(group => group.First())
            .OrderBy(entry => DifficultyOrder(entry.difficulty))
            .ToList();
    }

    private void StartSelectedPlaylist(string difficulty)
    {
        List<RhythmPlaylist> playlists = GetPlaylists();
        if (selectedPlaylist < 0 || selectedPlaylist >= playlists.Count)
            return;

        playlistQueue.Clear();
        foreach (string songName in playlists[selectedPlaylist].songNames)
        {
            RhythmChartLibraryEntry entry = GetEntriesForSong(songName)
                .FirstOrDefault(candidate => string.Equals(candidate.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
            if (entry != null)
                playlistQueue.Add(entry);
        }

        if (playlistQueue.Count == 0)
        {
            TriggerInvalidFeedback("selection-wheel-active");
            return;
        }

        activePlaylistName = playlists[selectedPlaylist].name;
        awaitingPlaylistResult = false;
        playlistTrackScores.Clear();
        playlistTrackIndex = 0;
        if (evolutionSystem != null)
            evolutionSystem.PlaylistSessionActive = true;
        StartChartEntry(playlistQueue[0], true);
    }

    private void HandlePlaylistTrackEnded()
    {
        if (playlistTrackIndex < 0 || playlistQueue.Count == 0)
            return;

        if (playlistTrackIndex >= playlistQueue.Count - 1)
        {
            awaitingPlaylistResult = true;
            playlistTrackIndex = -1;
            playlistQueue.Clear();
            evolutionSystem?.CompletePlaylistSession();
            return;
        }

        playlistTrackScores.Add(new PlaylistTrackScore
        {
            songName = GetEntrySongName(playlistQueue[playlistTrackIndex]),
            score = scoreSystem != null ? scoreSystem.hiddenScore : 0
        });
        playlistTrackIndex++;
        if (playlistTransition != null)
            StopCoroutine(playlistTransition);
        playlistTransition = StartCoroutine(PlayPlaylistTransition(playlistQueue[playlistTrackIndex]));
    }

    private IEnumerator PlayPlaylistTransition(RhythmChartLibraryEntry nextEntry)
    {
        SetText("selection-title", "PLAYLIST");
        SetText("selection-song", $"{GetEntrySongName(nextEntry)} IS NOW STARTING");
        SetText("selection-difficulty", nextEntry.difficulty.ToUpperInvariant());
        SetText("selection-prompt", string.Empty);
        if (selectionList != null) selectionList.Clear();
        ShowOnly(ScreenState.TrackStarting);

        RhythmCameraDirector cameraDirector = FindAnyObjectByType<RhythmCameraDirector>();
        float duration = 1f;
        if (cameraDirector != null)
        {
            cameraDirector.ResetForNewSong();
            cameraDirector.DebugPlayOrbit();
            duration = cameraDirector.PlaylistTransitionDuration;
        }

        yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, duration));
        playlistTransition = null;
        StartChartEntry(nextEntry, false);
    }

    private void CancelPlaylistSession()
    {
        if (playlistTransition != null)
        {
            StopCoroutine(playlistTransition);
            playlistTransition = null;
        }
        playlistQueue.Clear();
        playlistTrackIndex = -1;
        awaitingPlaylistResult = false;
        activePlaylistName = string.Empty;
        playlistTrackScores.Clear();
        if (evolutionSystem != null)
            evolutionSystem.PlaylistSessionActive = false;
    }

    private void StartSelectedChart(RhythmChartLibraryEntry entry)
    {
        CancelPlaylistSession();
        StartChartEntry(entry, true);
    }

    private void StartChartEntry(RhythmChartLibraryEntry entry, bool resetEvolution)
    {
        if (entry == null || entry.chart == null || gameController == null)
        {
            TriggerInvalidFeedback("selection-wheel-active");
            return;
        }

        SetGameplayUiHidden(false);
        ShowOnly(ScreenState.Hidden);
        if (resetEvolution)
            TryResetEvolution();
        // A continuing playlist track has already completed its transition
        // orbit, so do not reset the director and trigger a second opening orbit.
        if (resetEvolution)
            FindAnyObjectByType<RhythmCameraDirector>()?.ResetForNewSong();

        if (!resetEvolution)
        {
            gameController.PlayChartContinuingScore(entry.chart, entry.song);
            return;
        }

        if (!TryPlayChartThroughController(entry.chart, entry.song))
            StartChartFallback(entry.chart, entry.song);
    }

    private bool TryPlayChartThroughController(TextAsset chart, AudioClip song)
    {
        MethodInfo method = gameController.GetType().GetMethod(
            "PlayChart",
            BindingFlags.Instance | BindingFlags.Public,
            null,
            new[] { typeof(TextAsset), typeof(AudioClip) },
            null);

        if (method == null)
            return false;

        method.Invoke(gameController, new object[] { chart, song });
        return true;
    }

    private void StartChartFallback(TextAsset chart, AudioClip song)
    {
        gameController.enabled = true;
        gameController.chartJson = chart;

        if (gameController.audioSource != null && song != null)
            gameController.audioSource.clip = song;

        gameController.EditorStop();
        gameController.EditorPlay();
    }

    private void StopGameplayForGameOver()
    {
        if (gameController == null)
            return;

        MethodInfo method = gameController.GetType().GetMethod("StopForGameOver", BindingFlags.Instance | BindingFlags.Public);
        if (method != null)
        {
            method.Invoke(gameController, null);
            return;
        }

        if (gameController.audioSource != null)
            gameController.audioSource.Stop();
    }

    private void BuildDocument()
    {
        if (document == null)
            document = GetComponent<UIDocument>();
        if (document == null)
            document = gameObject.AddComponent<UIDocument>();

        if (panelSettings == null)
            panelSettings = document.panelSettings;
        if (panelSettings == null)
            panelSettings = CreateRuntimePanelSettings();

        document.panelSettings = panelSettings;
        document.sortingOrder = sortingOrder;
        document.enabled = true;

        if (loadUiFromResources)
        {
            VisualTreeAsset resourceTreeAsset = Resources.Load<VisualTreeAsset>(resourcePath);
            if (resourceTreeAsset != null)
                visualTree = resourceTreeAsset;

            StyleSheet resourceStyleSheet = Resources.Load<StyleSheet>(styleResourcePath);
            if (resourceStyleSheet != null)
                styleSheet = resourceStyleSheet;
        }

        document.rootVisualElement.Clear();
        document.rootVisualElement.style.flexGrow = 1f;
        document.rootVisualElement.style.position = Position.Absolute;
        document.rootVisualElement.style.left = 0f;
        document.rootVisualElement.style.right = 0f;
        document.rootVisualElement.style.top = 0f;
        document.rootVisualElement.style.bottom = 0f;

        if (visualTree != null)
            visualTree.CloneTree(document.rootVisualElement);
        else
            BuildFallbackTree(document.rootVisualElement);

        VisualElement arcadeRoot = document.rootVisualElement.Q<VisualElement>("arcade-root");
        if (arcadeRoot != null)
            LoadScreenTemplates(arcadeRoot);

        if (styleSheet != null)
            document.rootVisualElement.styleSheets.Add(styleSheet);

        EnsureTitleAndPauseScreens();
        CacheUiElements();
        ApplySafetyLayoutStyles();
        ApplyEmergencyInlineStylesIfStylesheetMissing();
    }

    private void LoadScreenTemplates(VisualElement parent)
    {
        (string path, string elementName)[] screens =
        {
            ("UI/Screens/ResultScreen", "result-screen"),
            ("UI/Screens/NameEntryScreen", "name-screen"),
            ("UI/Screens/LeaderboardScreen", "leaderboard-screen"),
            ("UI/Screens/MusicSelectionScreen", "selection-screen"),
            ("UI/Screens/TitleScreen", "title-screen"),
            ("UI/Screens/PauseScreen", "pause-screen"),
            ("UI/Screens/MainMenuScreen", "main-menu-screen"),
            ("UI/Screens/OptionsScreen", "options-screen"),
            ("UI/Screens/AboutScreen", "about-screen"),
            ("UI/Screens/HowToPlayScreen", "howto-screen")
        };

        foreach ((string path, string elementName) in screens)
        {
            if (parent.Q<VisualElement>(elementName) != null)
                continue;
            VisualTreeAsset screen = Resources.Load<VisualTreeAsset>(path);
            if (screen != null)
                screen.CloneTree(parent);
            else
                Debug.LogError($"Missing arcade screen template at Resources/{path}.uxml", this);
        }
    }

    private PanelSettings CreateRuntimePanelSettings()
    {
        PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
        settings.name = "Runtime Rhythm Arcade Panel Settings";
        settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        settings.referenceResolution = new Vector2Int(1280, 1024);

        if (loadUiFromResources)
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>(themeResourcePath);

        return settings;
    }

    private void EnsureTitleAndPauseScreens()
    {
        VisualElement parent = document.rootVisualElement.Q<VisualElement>("arcade-root") ?? document.rootVisualElement;

        if (parent.Q<VisualElement>("title-screen") == null)
        {
            VisualElement screen = AddScreen(parent, "title-screen");
            VisualElement animation = new VisualElement { name = "title-animation" };
            animation.style.position = Position.Absolute;
            animation.style.left = Length.Percent(12f);
            animation.style.right = Length.Percent(12f);
            animation.style.top = Length.Percent(7f);
            animation.style.height = Length.Percent(58f);
            animation.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit;
            screen.Add(animation);

            Label prompt = new Label("PRESS A BUTTON TO PLAY");
            prompt.style.position = Position.Absolute;
            prompt.style.left = 0f;
            prompt.style.right = 0f;
            prompt.style.top = Length.Percent(70f);
            prompt.style.fontSize = 42f;
            prompt.style.unityTextAlign = TextAnchor.MiddleCenter;
            screen.Add(prompt);

            Label credits = new Label(titleCredits);
            credits.style.position = Position.Absolute;
            credits.style.left = Length.Percent(10f);
            credits.style.right = Length.Percent(10f);
            credits.style.bottom = Length.Percent(6f);
            credits.style.fontSize = 18f;
            credits.style.color = new Color(0.65f, 0.65f, 0.65f);
            credits.style.unityTextAlign = TextAnchor.MiddleCenter;
            screen.Add(credits);
        }

        if (parent.Q<VisualElement>("pause-screen") == null)
        {
            VisualElement screen = AddScreen(parent, "pause-screen");
            screen.style.backgroundColor = new Color(0f, 0f, 0f, 0.94f);
            Label title = new Label("PAUSED");
            title.style.position = Position.Absolute;
            title.style.left = 0f;
            title.style.right = 0f;
            title.style.top = Length.Percent(12f);
            title.style.fontSize = 64f;
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
            screen.Add(title);

            VisualElement list = new VisualElement { name = "pause-list" };
            list.style.position = Position.Absolute;
            list.style.left = Length.Percent(27f);
            list.style.right = Length.Percent(27f);
            list.style.top = Length.Percent(31f);
            list.style.bottom = Length.Percent(18f);
            screen.Add(list);

            Slider slider = new Slider(0f, 1f) { name = "pause-volume", value = AudioListener.volume };
            slider.style.marginTop = 8f;
            slider.style.marginBottom = 18f;
            slider.RegisterValueChangedCallback(evt => SetMasterVolume(evt.newValue));
            list.Add(slider);

            Label hint = new Label("UP / DOWN: SELECT    LEFT / RIGHT: VOLUME    A: CONFIRM");
            hint.style.position = Position.Absolute;
            hint.style.left = 0f;
            hint.style.right = 0f;
            hint.style.bottom = Length.Percent(7f);
            hint.style.fontSize = 20f;
            hint.style.color = new Color(0.7f, 0.7f, 0.7f);
            hint.style.unityTextAlign = TextAnchor.MiddleCenter;
            screen.Add(hint);
        }
    }

    private void BuildFallbackTree(VisualElement parent)
    {
        root = new VisualElement { name = "arcade-root" };
        root.AddToClassList("arcade-root");
        parent.Add(root);

        resultScreen = AddScreen(root, "result-screen", "result-screen");
        resultScreen.Add(new Label("CLEAR!") { name = "result-title" }.WithClass("mega-title"));
        resultScreen.Add(new VisualElement { name = "result-character" }.WithClass("character", "character-left"));
        VisualElement scoreBlock = new VisualElement().WithClass("score-block");
        scoreBlock.Add(new Label("BASE POINTS 0") { name = "base-score" }.WithClass("score-line"));
        scoreBlock.Add(new Label("+ FORM BONUS 0") { name = "bonus-score" }.WithClass("score-line", "bonus"));
        scoreBlock.Add(new VisualElement().WithClass("score-rule"));
        scoreBlock.Add(new Label("TOTAL 0") { name = "final-score" }.WithClass("score-total"));
        resultScreen.Add(scoreBlock);
        resultScreen.Add(new Label("That's a clear!") { name = "result-dialogue" }.WithClass("dialogue-box"));
        resultScreen.Add(new Label("A: CONTINUE") { name = "result-prompt" }.WithClass("prompt"));

        nameScreen = AddScreen(root, "name-screen");
        nameScreen.Add(new Label("ENTER YOUR NAME") { name = "name-title" }.WithClass("large-title"));
        nameScreen.Add(new VisualElement { name = "name-slots" }.WithClass("name-slots"));
        nameScreen.Add(new Label("UP / DOWN: LETTER    A: CONFIRM") { name = "name-prompt" }.WithClass("prompt"));

        leaderboardScreen = AddScreen(root, "leaderboard-screen");
        VisualElement balloon = new VisualElement().WithClass("song-balloon");
        balloon.Add(new Label("SONG") { name = "leaderboard-song" });
        leaderboardScreen.Add(balloon);
        leaderboardScreen.Add(new Label("HIGH SCORE") { name = "leaderboard-title" }.WithClass("large-title"));
        leaderboardScreen.Add(new VisualElement { name = "leaderboard-rows" }.WithClass("leaderboard-rows"));
        leaderboardScreen.Add(new Label("A: MUSIC SELECT") { name = "leaderboard-prompt" }.WithClass("prompt"));

        selectionScreen = AddScreen(root, "selection-screen");
        selectionScreen.Add(new Label("MUSIC SELECT") { name = "selection-title" }.WithClass("mega-title", "selection-title"));
        VisualElement frame = new VisualElement().WithClass("selection-frame");
        frame.Add(new Label("SONG") { name = "selection-song" }.WithClass("selected-song"));
        frame.Add(new Label("DIFFICULTY") { name = "selection-difficulty" }.WithClass("selected-difficulty"));
        frame.Add(new VisualElement { name = "selection-list" }.WithClass("selection-list"));
        selectionScreen.Add(frame);
        selectionScreen.Add(new Label("UP / DOWN: SELECT    A: CONFIRM") { name = "selection-prompt" }.WithClass("prompt"));
    }

    private VisualElement AddScreen(VisualElement parent, string name, params string[] extraClasses)
    {
        VisualElement screen = new VisualElement { name = name };
        screen.AddToClassList("screen");
        foreach (string className in extraClasses)
            screen.AddToClassList(className);
        parent.Add(screen);
        return screen;
    }

    private void CacheUiElements()
    {
        root = document.rootVisualElement.Q<VisualElement>("arcade-root") ?? document.rootVisualElement;
        resultScreen = root.Q<VisualElement>("result-screen");
        nameScreen = root.Q<VisualElement>("name-screen");
        leaderboardScreen = root.Q<VisualElement>("leaderboard-screen");
        selectionScreen = root.Q<VisualElement>("selection-screen");
        titleScreen = root.Q<VisualElement>("title-screen");
        pauseScreen = root.Q<VisualElement>("pause-screen");
        mainMenuScreen = root.Q<VisualElement>("main-menu-screen");
        optionsScreen = root.Q<VisualElement>("options-screen");
        aboutScreen = root.Q<VisualElement>("about-screen");
        howToPlayScreen = root.Q<VisualElement>("howto-screen");
        pauseList = root.Q<VisualElement>("pause-list");
        volumeSlider = root.Q<Slider>("pause-volume");
        if (volumeSlider != null)
            volumeSlider.RegisterValueChangedCallback(evt => SetMasterVolume(evt.newValue));
        SetText("title-credits", titleCredits);
        characterImage = root.Q<VisualElement>("result-character");
        nameSlots = root.Q<VisualElement>("name-slots");
        leaderboardRows = root.Q<VisualElement>("leaderboard-rows");
        selectionList = root.Q<VisualElement>("selection-list");
        selectionRating = root.Q<VisualElement>("selection-rating");
        selectionLevelRatings = root.Q<VisualElement>("selection-level-ratings");
        selectionPlaylistColumns = root.Q<VisualElement>("selection-playlist-columns");
        selectionPlaylistSongs = root.Q<VisualElement>("selection-playlist-songs");
        selectionPlaylistLeaderboard = root.Q<VisualElement>("selection-playlist-leaderboard");
        howToObstacleList = root.Q<VisualElement>("howto-obstacle-list");
        optionsVolumeFill = root.Q<VisualElement>("options-volume-fill");
        ApplyVribonsRuntimeClasses();
    }

    private void ApplySafetyLayoutStyles()
    {
        if (root == null)
            return;

        root.style.position = Position.Absolute;
        root.style.left = 0f;
        root.style.right = 0f;
        root.style.top = 0f;
        root.style.bottom = 0f;
        root.style.backgroundColor = new Color(0f, 0f, 0f, 1f);
        root.style.color = Color.white;
        root.style.flexGrow = 1f;

        ApplyScreenSafety(resultScreen);
        ApplyScreenSafety(nameScreen);
        ApplyScreenSafety(leaderboardScreen);
        ApplyScreenSafety(selectionScreen);
        ApplyScreenSafety(titleScreen);
        ApplyScreenSafety(pauseScreen);
        ApplyScreenSafety(mainMenuScreen);
        ApplyScreenSafety(optionsScreen);
        ApplyScreenSafety(aboutScreen);
        ApplyScreenSafety(howToPlayScreen);
    }

    private static void ApplyScreenSafety(VisualElement screen)
    {
        if (screen == null)
            return;

        screen.style.position = Position.Absolute;
        screen.style.left = 0f;
        screen.style.right = 0f;
        screen.style.top = 0f;
        screen.style.bottom = 0f;
    }


    private void ApplyEmergencyInlineStylesIfStylesheetMissing()
    {
        if (styleSheet != null || root == null)
            return;

        Label resultTitle = root.Q<Label>("result-title");
        if (resultTitle != null)
        {
            resultTitle.style.position = Position.Absolute;
            resultTitle.style.left = Length.Percent(35f);
            resultTitle.style.right = Length.Percent(5f);
            resultTitle.style.top = Length.Percent(7f);
            resultTitle.style.fontSize = 86f;
            resultTitle.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        Label nameTitle = root.Q<Label>("name-title");
        Label leaderboardTitle = root.Q<Label>("leaderboard-title");
        foreach (Label title in new[] { nameTitle, leaderboardTitle })
        {
            if (title == null)
                continue;
            title.style.position = Position.Absolute;
            title.style.left = Length.Percent(5f);
            title.style.right = Length.Percent(5f);
            title.style.top = Length.Percent(8f);
            title.style.fontSize = 54f;
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        VisualElement character = root.Q<VisualElement>("result-character");
        if (character != null)
        {
            character.style.position = Position.Absolute;
            character.style.left = Length.Percent(5f);
            character.style.top = Length.Percent(22f);
            character.style.width = Length.Percent(32f);
            character.style.height = Length.Percent(58f);
            character.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit;
        }

        VisualElement scoreBlock = root.Q<VisualElement>(className: "score-block");
        if (scoreBlock != null)
        {
            scoreBlock.style.position = Position.Absolute;
            scoreBlock.style.left = Length.Percent(44f);
            scoreBlock.style.right = Length.Percent(9f);
            scoreBlock.style.top = Length.Percent(31f);
        }

        foreach (string scoreLabel in new[] { "base-score", "bonus-score" })
        {
            Label label = root.Q<Label>(scoreLabel);
            if (label == null)
                continue;
            label.style.fontSize = 36f;
            label.style.unityTextAlign = TextAnchor.MiddleRight;
        }

        Label totalLabel = root.Q<Label>("final-score");
        if (totalLabel != null)
        {
            totalLabel.style.fontSize = 58f;
            totalLabel.style.unityTextAlign = TextAnchor.MiddleRight;
        }

        Label dialogue = root.Q<Label>("result-dialogue");
        if (dialogue != null)
        {
            dialogue.style.position = Position.Absolute;
            dialogue.style.left = Length.Percent(4f);
            dialogue.style.bottom = Length.Percent(5f);
            dialogue.style.width = Length.Percent(50f);
            dialogue.style.fontSize = 30f;
            dialogue.style.borderLeftWidth = 4f;
            dialogue.style.borderRightWidth = 4f;
            dialogue.style.borderTopWidth = 4f;
            dialogue.style.borderBottomWidth = 4f;
            dialogue.style.borderLeftColor = Color.white;
            dialogue.style.borderRightColor = Color.white;
            dialogue.style.borderTopColor = Color.white;
            dialogue.style.borderBottomColor = Color.white;
            dialogue.style.paddingLeft = 20f;
            dialogue.style.paddingRight = 20f;
            dialogue.style.paddingTop = 12f;
            dialogue.style.paddingBottom = 12f;
        }

        root.Query<Label>(className: "prompt").ForEach(prompt =>
        {
            prompt.style.position = Position.Absolute;
            prompt.style.right = Length.Percent(4f);
            prompt.style.bottom = Length.Percent(5f);
            prompt.style.fontSize = 22f;
            prompt.style.unityTextAlign = TextAnchor.MiddleRight;
        });

        if (nameSlots != null)
        {
            nameSlots.style.position = Position.Absolute;
            nameSlots.style.left = Length.Percent(10f);
            nameSlots.style.right = Length.Percent(10f);
            nameSlots.style.top = Length.Percent(34f);
            nameSlots.style.flexDirection = FlexDirection.Row;
            nameSlots.style.justifyContent = Justify.Center;
            nameSlots.style.alignItems = Align.Center;
        }

        if (leaderboardRows != null)
        {
            leaderboardRows.style.position = Position.Absolute;
            leaderboardRows.style.left = Length.Percent(23f);
            leaderboardRows.style.right = Length.Percent(23f);
            leaderboardRows.style.top = Length.Percent(25f);
        }

        VisualElement selectionFrame = root.Q<VisualElement>(className: "selection-frame");
        if (selectionFrame != null)
        {
            selectionFrame.style.position = Position.Absolute;
            selectionFrame.style.left = Length.Percent(11f);
            selectionFrame.style.right = Length.Percent(11f);
            selectionFrame.style.top = Length.Percent(23f);
            selectionFrame.style.bottom = Length.Percent(15f);
            selectionFrame.style.borderLeftWidth = 4f;
            selectionFrame.style.borderRightWidth = 4f;
            selectionFrame.style.borderTopWidth = 4f;
            selectionFrame.style.borderBottomWidth = 4f;
            selectionFrame.style.borderLeftColor = Color.white;
            selectionFrame.style.borderRightColor = Color.white;
            selectionFrame.style.borderTopColor = Color.white;
            selectionFrame.style.borderBottomColor = Color.white;
            selectionFrame.style.paddingLeft = 32f;
            selectionFrame.style.paddingRight = 32f;
            selectionFrame.style.paddingTop = 28f;
            selectionFrame.style.paddingBottom = 28f;
        }
    }

    private void ApplyResultInlineLayout(bool gameOver)
    {
        Label title = root?.Q<Label>("result-title");
        VisualElement scoreBlock = root?.Q<VisualElement>(className: "score-block");
        Label basePoints = root?.Q<Label>("base-score");
        Label bonus = root?.Q<Label>("bonus-score");
        VisualElement rule = root?.Q<VisualElement>(className: "score-rule");
        Label total = root?.Q<Label>("final-score");
        Label dialogue = root?.Q<Label>("result-dialogue");
        Label prompt = root?.Q<Label>("result-prompt");

        if (title != null)
        {
            title.style.position = Position.Absolute;
            title.style.left = Length.Percent(gameOver ? 22f : 33f);
            title.style.right = Length.Percent(gameOver ? 48f : 4f);
            title.style.top = Length.Percent(gameOver ? 24f : 7f);
            title.style.height = gameOver ? 105f : 140f;
            title.style.fontSize = gameOver ? 68f : 92f;
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        if (scoreBlock != null)
        {
            scoreBlock.style.position = Position.Absolute;
            scoreBlock.style.left = Length.Percent(gameOver ? 22f : 44f);
            scoreBlock.style.right = Length.Percent(gameOver ? 48f : 9f);
            scoreBlock.style.top = Length.Percent(gameOver ? 42f : 31f);
            scoreBlock.style.height = gameOver ? 80f : (playlistTrackScores.Count > 0 ? Mathf.Max(250f, playlistTrackScores.Count * 34f + 130f) : 250f);
        }

        if (basePoints != null)
        {
            basePoints.style.height = gameOver ? 80f : (playlistTrackScores.Count > 0 ? Mathf.Max(56f, playlistTrackScores.Count * 34f) : 56f);
            basePoints.style.fontSize = gameOver ? 42f : (playlistTrackScores.Count > 0 ? 27f : 36f);
            basePoints.style.unityTextAlign = gameOver ? TextAnchor.MiddleCenter : TextAnchor.MiddleRight;
        }
        if (bonus != null) bonus.style.display = gameOver ? DisplayStyle.None : DisplayStyle.Flex;
        if (rule != null) rule.style.display = gameOver ? DisplayStyle.None : DisplayStyle.Flex;
        if (total != null) total.style.display = gameOver ? DisplayStyle.None : DisplayStyle.Flex;

        if (characterImage != null)
        {
            characterImage.style.position = Position.Absolute;
            characterImage.style.left = Length.Percent(gameOver ? 54f : 5f);
            characterImage.style.right = StyleKeyword.Auto;
            characterImage.style.top = Length.Percent(gameOver ? 18f : 22f);
            characterImage.style.width = Length.Percent(gameOver ? 32f : 33f);
            characterImage.style.height = Length.Percent(gameOver ? 62f : 57f);
            characterImage.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit;
        }

        if (dialogue != null)
        {
            dialogue.style.position = Position.Absolute;
            dialogue.style.left = Length.Percent(4f);
            dialogue.style.bottom = Length.Percent(5f);
            dialogue.style.width = Length.Percent(gameOver ? 40f : 48f);
            dialogue.style.minHeight = gameOver ? 96f : 88f;
            dialogue.style.fontSize = 30f;
            dialogue.style.borderLeftWidth = 4f;
            dialogue.style.borderRightWidth = 4f;
            dialogue.style.borderTopWidth = 4f;
            dialogue.style.borderBottomWidth = 4f;
            dialogue.style.borderLeftColor = Color.white;
            dialogue.style.borderRightColor = Color.white;
            dialogue.style.borderTopColor = Color.white;
            dialogue.style.borderBottomColor = Color.white;
            dialogue.style.paddingLeft = 24f;
            dialogue.style.paddingRight = 24f;
            dialogue.style.paddingTop = 14f;
            dialogue.style.paddingBottom = 14f;
        }

        if (prompt != null)
        {
            prompt.style.position = Position.Absolute;
            prompt.style.right = Length.Percent(4f);
            prompt.style.bottom = Length.Percent(gameOver ? 5f : 16f);
            prompt.style.fontSize = 22f;
            prompt.style.unityTextAlign = TextAnchor.MiddleRight;
        }
    }

    private void ShowOnly(ScreenState newState)
    {
        ScreenState oldState = state;
        state = newState;
        stateEnteredAt = Time.unscaledTime;
        inputEnabledAt = stateEnteredAt + inputDebounceSeconds;

        bool arcadeActive = newState != ScreenState.Hidden;
        bool visible = arcadeActive && newState != ScreenState.HighScoreCinematic;
        if (document != null)
        {
            document.sortingOrder = sortingOrder;
            document.enabled = true;
        }

        SetVisible(root, visible);
        SetVisible(resultScreen, newState is ScreenState.Clear or ScreenState.GameOver);
        SetVisible(nameScreen, newState == ScreenState.NameEntry);
        SetVisible(leaderboardScreen, newState == ScreenState.Leaderboard);
        SetVisible(selectionScreen, newState is ScreenState.SongSelection or ScreenState.DifficultySelection or ScreenState.TrackStarting);
        SetVisible(titleScreen, newState == ScreenState.Title);
        SetVisible(pauseScreen, newState == ScreenState.Pause);
        SetVisible(mainMenuScreen, newState == ScreenState.MainMenu);
        SetVisible(optionsScreen, newState == ScreenState.Options);
        SetVisible(aboutScreen, newState == ScreenState.About);
        SetVisible(howToPlayScreen, newState == ScreenState.HowToPlay);

        if (oldState != newState)
            TriggerPageFeedback(GetScreenForState(newState), oldState, newState, visible);

        SetGameplayUiHidden(arcadeActive);
    }

    private static void SetVisible(VisualElement element, bool visible)
    {
        if (element == null)
            return;
        element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private VisualElement GetScreenForState(ScreenState screenState)
    {
        return screenState switch
        {
            ScreenState.Clear or ScreenState.GameOver => resultScreen,
            ScreenState.NameEntry => nameScreen,
            ScreenState.Leaderboard => leaderboardScreen,
            ScreenState.SongSelection or ScreenState.DifficultySelection or ScreenState.TrackStarting => selectionScreen,
            ScreenState.Title => titleScreen,
            ScreenState.Pause => pauseScreen,
            ScreenState.MainMenu => mainMenuScreen,
            ScreenState.Options => optionsScreen,
            ScreenState.About => aboutScreen,
            ScreenState.HowToPlay => howToPlayScreen,
            _ => null
        };
    }

    private void EnsureUiAudioSource()
    {
        if (!useBuiltInUiFeedback)
            return;

        if (uiAudioSource == null)
            uiAudioSource = GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();

        uiAudioSource.playOnAwake = false;
        uiAudioSource.loop = false;
        uiAudioSource.spatialBlend = 0f;
        uiAudioSource.ignoreListenerPause = true;
    }

    private void PlayUiClip(AudioClip clip)
    {
        if (!useBuiltInUiFeedback || clip == null)
            return;

        EnsureUiAudioSource();
        if (uiAudioSource != null)
            uiAudioSource.PlayOneShot(clip, uiSfxVolume);
    }

    private void TriggerCycleFeedback(string focusedElementName = null)
    {
        PlayUiClip(menuCycleClip);
        onMenuCycle?.Invoke();
        if (!string.IsNullOrWhiteSpace(focusedElementName))
        {
            PulseElementByName(focusedElementName, "entry-change", entryPulseSeconds);
            NotifyFocusedElement(focusedElementName);
        }
    }

    private void TriggerSubmitFeedback(string focusedElementName = null)
    {
        PlayUiClip(menuSubmitClip);
        onMenuSubmit?.Invoke();
        PulseElementByName(focusedElementName, "submit-pulse", entryPulseSeconds);
        NotifyFocusedElement(focusedElementName);
    }

    private void TriggerBackFeedback(string focusedElementName = null)
    {
        PlayUiClip(menuBackClip);
        onMenuBack?.Invoke();
        PulseElementByName(focusedElementName, "back-pulse", entryPulseSeconds);
        NotifyFocusedElement(focusedElementName);
    }

    private void TriggerInvalidFeedback(string focusedElementName = null)
    {
        PlayUiClip(menuInvalidClip);
        onMenuInvalid?.Invoke();
        PulseElementByName(focusedElementName, "invalid-pulse", entryPulseSeconds);
        NotifyFocusedElement(focusedElementName);
    }

    private void TriggerPageFeedback(VisualElement screen, ScreenState oldState, ScreenState newState, bool visible)
    {
        onScreenChanged?.Invoke(newState.ToString());
        if (!visible || screen == null || newState == ScreenState.HighScoreCinematic)
            return;

        if (documentBuilt && oldState != ScreenState.Hidden)
            PlayUiClip(menuPageClip);

        onMenuPageChanged?.Invoke();
        ReplayClass(screen, "page-enter", pagePulseSeconds);
        NotifyFocusedElement(screen.name);
    }

    public void PlayCycleFeedbackByName(string elementName) => TriggerCycleFeedback(elementName);
    public void PlaySubmitFeedbackByName(string elementName) => TriggerSubmitFeedback(elementName);
    public void PlayBackFeedbackByName(string elementName) => TriggerBackFeedback(elementName);
    public void PlayInvalidFeedbackByName(string elementName) => TriggerInvalidFeedback(elementName);
    public void PulseElementByName(string elementName) => PulseElementByName(elementName, "entry-change", entryPulseSeconds);
    public void AnimatePageInByName(string elementName) => PulseElementByName(elementName, "page-enter", pagePulseSeconds);
    public void AnimateDetailByName(string elementName) => PulseElementByName(elementName, "detail-refresh", entryPulseSeconds);

    private void PulseElementByName(string elementName, string className, float seconds)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return;

        VisualElement element = root?.Q<VisualElement>(elementName);
        ReplayClass(element, className, seconds);
    }

    private void ReplayClass(VisualElement element, string className, float seconds)
    {
        if (element == null || string.IsNullOrWhiteSpace(className) || !isActiveAndEnabled)
            return;

        string key = $"{element.GetHashCode()}:{className}";
        if (uiFeedbackRoutines.TryGetValue(key, out Coroutine routine) && routine != null)
            StopCoroutine(routine);

        uiFeedbackRoutines[key] = StartCoroutine(ReplayClassRoutine(element, className, Mathf.Max(0.01f, seconds), key));
    }

    private IEnumerator ReplayClassRoutine(VisualElement element, string className, float seconds, string key)
    {
        element.RemoveFromClassList(className);
        yield return null;
        element.AddToClassList(className);
        yield return new WaitForSecondsRealtime(seconds);
        element.RemoveFromClassList(className);
        uiFeedbackRoutines.Remove(key);
    }

    private void ClearUiFeedbackRoutines()
    {
        foreach (Coroutine routine in uiFeedbackRoutines.Values)
        {
            if (routine != null)
                StopCoroutine(routine);
        }
        uiFeedbackRoutines.Clear();
    }

    private void NotifyFocusedElement(string elementName)
    {
        if (string.IsNullOrWhiteSpace(elementName) || string.Equals(lastFocusedElementName, elementName, StringComparison.Ordinal))
            return;

        lastFocusedElementName = elementName;
        onFocusedElementChanged?.Invoke(elementName);
    }

    private void ApplyVribonsRuntimeClasses()
    {
        AddClasses("arcade-root", "arcade-root");
        foreach (string screenName in new[] { "result-screen", "name-screen", "leaderboard-screen", "selection-screen", "title-screen", "pause-screen", "main-menu-screen", "options-screen", "about-screen", "howto-screen" })
            AddClasses(screenName, "screen", "vribon-screen", "page-root");

        AddClasses("main-menu-screen", "wheel-screen", "main-menu-screen");
        AddClasses("options-screen", "wheel-screen", "options-screen");
        AddClasses("selection-screen", "wheel-screen", "selection-screen");
        AddClasses("about-screen", "about-screen");
        AddClasses("howto-screen", "howto-screen");

        ApplyWheelRuntimeClasses("main-wheel");
        ApplyWheelRuntimeClasses("options-wheel");
        ApplyWheelRuntimeClasses("selection-wheel");

        VisualElement selectionDetail = root?.Q<VisualElement>("selection-detail-panel") ?? root?.Q<VisualElement>(className: "selection-right-panel");
        if (selectionDetail != null && string.IsNullOrWhiteSpace(selectionDetail.name))
            selectionDetail.name = "selection-detail-panel";

        AddClasses("main-menu-description", "detail-copy", "idle-target");
        AddClasses("selection-detail-panel", "selection-right-panel", "sketch-panel", "idle-target");
        AddClasses("selection-list", "selection-list");
        AddClasses("selection-playlist-columns", "selection-playlist-columns");
        AddClasses("selection-rating", "difficulty-rating");
        AddClasses("selection-level-ratings", "selection-level-ratings");
        AddClasses("options-volume-dial", "circular-slider", "idle-target");
        AddClasses("options-volume-fill", "circular-slider-fill");
        AddClasses("options-volume-percent", "circular-slider-percent");
        AddClasses("name-slots", "name-slots", "sketch-panel");
        AddClasses("leaderboard-rows", "leaderboard-rows", "sketch-panel");
        AddClasses("pause-list", "pause-list", "sketch-panel");
        AddClasses("result-character", "character", "idle-target");
        AddClasses("result-dialogue", "dialogue-box", "sketch-panel");
        AddClasses("base-score", "score-line");
        AddClasses("bonus-score", "score-line");
        AddClasses("final-score", "score-total");
    }

    private void ApplyWheelRuntimeClasses(string prefix)
    {
        AddClasses(prefix + "-previous", "wheel-balloon", "wheel-balloon-previous", "menu-entry", "idle-target");
        AddClasses(prefix + "-active", "wheel-balloon", "wheel-balloon-active", "menu-entry", "active-entry", "idle-target");
        AddClasses(prefix + "-next", "wheel-balloon", "wheel-balloon-next", "menu-entry", "idle-target");
        AddClasses(prefix + "-back", "wheel-back", "sketch-balloon", "idle-target");
    }

    private void AddClasses(string elementName, params string[] classNames)
    {
        VisualElement element = root?.Q<VisualElement>(elementName);
        if (element == null)
            return;

        foreach (string className in classNames)
        {
            if (!string.IsNullOrWhiteSpace(className))
                element.AddToClassList(className);
        }
    }

    private void SetGameplayUiHidden(bool hidden)
    {
        if (gameplayUiToHideWhileArcadeScreenVisible == null)
            return;

        foreach (GameObject target in gameplayUiToHideWhileArcadeScreenVisible)
        {
            if (target == null || target == gameObject)
                continue;

            if (!cachedGameplayUiState.ContainsKey(target))
                cachedGameplayUiState[target] = target.activeSelf;

            target.SetActive(hidden ? false : cachedGameplayUiState[target]);
        }

        if (!hidden)
            cachedGameplayUiState.Clear();
    }

    private void RefreshSongCatalog()
    {
        if (chartLibrary == null)
            chartLibrary = Resources.Load<RhythmChartLibrary>("RhythmChartLibrary");

        songNames.Clear();

        if (chartLibrary == null || chartLibrary.entries == null)
            return;

        songNames.AddRange(chartLibrary.entries
            .Where(entry => entry != null && entry.chart != null)
            .Select(GetEntrySongName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
    }

    private List<RhythmChartLibraryEntry> GetEntriesForSong(string songName)
    {
        if (chartLibrary == null || chartLibrary.entries == null)
            return new List<RhythmChartLibraryEntry>();

        return chartLibrary.entries
            .Where(entry => entry != null && entry.chart != null && string.Equals(GetEntrySongName(entry), songName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(entry => DifficultyOrder(entry.difficulty))
            .ThenBy(entry => entry.difficulty, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string GetEntrySongName(RhythmChartLibraryEntry entry)
    {
        if (entry == null)
            return string.Empty;

        if (!string.IsNullOrWhiteSpace(entry.songName))
            return entry.songName;

        if (entry.song != null)
            return entry.song.name;

        if (entry.chart != null)
            return StripDifficultySuffix(entry.chart.name);

        return string.Empty;
    }

    private string GetCurrentSongName()
    {
        string source = TryGetLoadedChartSource();
        if (!string.IsNullOrWhiteSpace(source))
            return StripDifficultySuffix(System.IO.Path.GetFileNameWithoutExtension(source));

        if (gameController != null && gameController.audioSource != null && gameController.audioSource.clip != null)
            return gameController.audioSource.clip.name;

        if (gameController != null && gameController.chartJson != null)
            return StripDifficultySuffix(gameController.chartJson.name);

        return "UNKNOWN SONG";
    }

    private string TryGetLoadedChartSource()
    {
        if (gameController == null)
            return string.Empty;

        PropertyInfo property = gameController.GetType().GetProperty("LoadedChart", BindingFlags.Instance | BindingFlags.Public);
        object loadedChart = property?.GetValue(gameController);
        if (loadedChart == null)
            return string.Empty;

        FieldInfo sourceField = loadedChart.GetType().GetField("source", BindingFlags.Instance | BindingFlags.Public);
        return sourceField?.GetValue(loadedChart) as string ?? string.Empty;
    }

    private void AutoFindReferences()
    {
        if (document == null)
            document = GetComponent<UIDocument>();
        if (evolutionSystem == null)
            evolutionSystem = GetComponent<RhythmEvolutionSystem>() ?? FindAnyObjectByType<RhythmEvolutionSystem>();
        if (gameController == null)
            gameController = FindAnyObjectByType<RhythmGameController>();
        if (scoreSystem == null)
            scoreSystem = FindAnyObjectByType<RhythmScoreSystem>();
        if (characterRenderer == null && evolutionSystem != null)
            characterRenderer = evolutionSystem.GetComponentInChildren<SpriteRenderer>();
        if (characterRenderer == null)
            characterRenderer = FindAnyObjectByType<SpriteRenderer>();
        if (chartLibrary == null)
            chartLibrary = Resources.Load<RhythmChartLibrary>("RhythmChartLibrary");
    }

    private void AnimateMenuIdle()
    {
        if (!animateIdleUi || root == null || state == ScreenState.Hidden)
            return;

        float t = Time.unscaledTime * idleAnimationSpeed;
        string[] activeElements =
        {
            "main-wheel-active", "options-wheel-active", "selection-wheel-active",
            "main-menu-description", "selection-detail-panel", "options-volume-dial",
            "title-prompt", "name-slots", "leaderboard-rows", "pause-list"
        };

        for (int i = 0; i < activeElements.Length; i++)
            AnimateIdleElement(activeElements[i], t, i, 1f);

        string[] secondaryElements =
        {
            "main-wheel-previous", "main-wheel-next", "options-wheel-previous", "options-wheel-next",
            "selection-wheel-previous", "selection-wheel-next", "selection-wheel-back", "main-wheel-back", "options-wheel-back"
        };

        for (int i = 0; i < secondaryElements.Length; i++)
            AnimateIdleElement(secondaryElements[i], t, i + 17, 0.45f);
    }

    private void AnimateIdleElement(string elementName, float t, int offset, float intensity)
    {
        VisualElement element = root.Q<VisualElement>(elementName);
        if (element == null || element.resolvedStyle.display == DisplayStyle.None)
            return;

        float phase = t + offset * 0.71f;
        float x = Mathf.Sin(phase) * idleMovePixels * intensity;
        float y = Mathf.Cos(phase * 0.83f) * idleMovePixels * 0.62f * intensity;
        float scale = 1f + Mathf.Sin(phase * 1.17f) * idleScaleAmount * intensity;
        element.transform.position = new Vector3(x, y, 0f);
        element.transform.scale = new Vector3(scale, scale, 1f);
    }

    private void AnimateCharacter()
    {
        if (characterImage == null || state == ScreenState.Hidden)
            return;

        float bob = Mathf.Sin(Time.unscaledTime * 2.2f) * 1.15f;
        float lean = Mathf.Sin(Time.unscaledTime * 1.3f) * 1.6f;
        characterImage.style.top = Length.Percent(state == ScreenState.GameOver ? 18f + bob : 22f + bob);
        characterImage.transform.rotation = Quaternion.Euler(0f, 0f, state == ScreenState.GameOver ? -5f + lean : lean);
    }

    private void TryResetEvolution()
    {
        if (evolutionSystem == null)
            return;

        MethodInfo method = evolutionSystem.GetType().GetMethod("ResetEvolution", BindingFlags.Instance | BindingFlags.Public);
        method?.Invoke(evolutionSystem, null);
    }

    public void DebugShowSongSelection() => ShowSongSelection();
    public void DebugHideArcadeUi() => ShowOnly(ScreenState.Hidden);
    public void DebugEndSongNow() => InvokeControllerDebug("DebugEndSongImmediately");
    public void DebugPerfectClearRemaining() => InvokeControllerDebug("DebugPerfectClearRemainingSong");
    public void DebugTriggerGameOver() => InvokeEvolutionDebug("DebugTriggerGameOver");
    public void DebugCycleForm() => InvokeEvolutionDebug("DebugCycleForm");
    public void DebugMaxCoupons() => InvokeScoreDebug("DebugSetCouponsToMaximum");
    public void DebugResetCoupons() => InvokeScoreDebug("DebugResetCoupons");

    private void InvokeControllerDebug(string methodName) => InvokeOptional(gameController, methodName);
    private void InvokeEvolutionDebug(string methodName) => InvokeOptional(evolutionSystem, methodName);
    private void InvokeScoreDebug(string methodName) => InvokeOptional(scoreSystem, methodName);

    private static void InvokeOptional(object target, string methodName)
    {
        if (target == null)
            return;

        target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(target, null);
    }

    private KeyCode GetConfirmKey() => gameController != null ? gameController.buttonAKey : KeyCode.Z;
    private KeyCode GetBackKey() => gameController != null ? gameController.buttonBKey : KeyCode.X;
    private KeyCode GetUpKey() => gameController != null ? gameController.upKey : KeyCode.UpArrow;
    private KeyCode GetDownKey() => gameController != null ? gameController.downKey : KeyCode.DownArrow;
    private string FormatControlPrompt(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            return string.Empty;

        return prompt
            .Replace("A:", GetKeyDisplayName(GetConfirmKey()) + ":")
            .Replace("B:", GetKeyDisplayName(GetBackKey()) + ":");
    }

    private static string GetKeyDisplayName(KeyCode key) => key switch
    {
        KeyCode.UpArrow => "UP",
        KeyCode.DownArrow => "DOWN",
        KeyCode.LeftArrow => "LEFT",
        KeyCode.RightArrow => "RIGHT",
        KeyCode.Return => "ENTER",
        _ => key.ToString().ToUpperInvariant()
    };

    private string GetSubmittedName()
    {
        if (nameCharacterIndices == null || nameCharacterIndices.Length == 0)
            return string.Empty;

        string alphabet = GetNameAlphabet();
        return new string(nameCharacterIndices.Select(index => alphabet[Mathf.Clamp(index, 0, alphabet.Length - 1)]).ToArray());
    }

    private string GetNameAlphabet()
    {
        return string.IsNullOrEmpty(nameCharacters) ? DefaultNameCharacters : nameCharacters;
    }

    private void Debounce(string focusedElementName = null)
    {
        inputEnabledAt = Time.unscaledTime + 0.12f;
        TriggerCycleFeedback(focusedElementName);
    }

    private void SetText(string name, string value)
    {
        Label label = root?.Q<Label>(name);
        if (label != null)
            label.text = value ?? string.Empty;
    }

    private static Label LabelWithClass(string text, string className)
    {
        Label label = new Label(text);
        label.AddToClassList(className);
        if (className == "selection-item" || className == "leaderboard-row" || className == "howto-row")
            label.AddToClassList("idle-target");
        return label;
    }

    private static int Mod(int value, int count)
    {
        if (count <= 0)
            return 0;
        return (value % count + count) % count;
    }

    private static int DifficultyOrder(string value)
    {
        return value?.ToLowerInvariant() switch
        {
            "easy" => 0,
            "medium" => 1,
            "hard" => 2,
            _ => 3
        };
    }

    private static string StripDifficultySuffix(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        string result = value.Trim();
        foreach (string suffix in new[] { "_easy", "_medium", "_hard", " easy", " medium", " hard" })
        {
            if (result.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return result.Substring(0, result.Length - suffix.Length).Trim();
        }

        return result;
    }

    private static string LeaderboardKey(string song)
    {
        string safeSong = string.IsNullOrWhiteSpace(song) ? "UNKNOWN" : song.Replace("/", "_").Replace("\\", "_");
        return "MusicDoghead.Leaderboard." + safeSong;
    }

    private static List<ScoreEntry> LoadScores(string song)
    {
        string json = PlayerPrefs.GetString(LeaderboardKey(song), string.Empty);
        if (string.IsNullOrEmpty(json))
            return new List<ScoreEntry>();

        try
        {
            ScoreTable table = JsonUtility.FromJson<ScoreTable>(json);
            return table?.entries ?? new List<ScoreEntry>();
        }
        catch (Exception)
        {
            return new List<ScoreEntry>();
        }
    }

    private static bool SaveScore(string song, string playerName, int score)
    {
        List<ScoreEntry> scores = LoadScores(song);
        int previousBest = scores.Count > 0 ? scores.Max(entry => entry.score) : -1;
        scores.Add(new ScoreEntry { name = string.IsNullOrWhiteSpace(playerName) ? "AAAAA" : playerName, score = score });
        scores = scores
            .OrderByDescending(entry => entry.score)
            .ThenBy(entry => entry.name, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();

        PlayerPrefs.SetString(LeaderboardKey(song), JsonUtility.ToJson(new ScoreTable { entries = scores }));
        PlayerPrefs.Save();
        return score > previousBest;
    }
}

public static class RhythmArcadeUiBuilderExtensions
{
    public static T WithClass<T>(this T element, params string[] classNames) where T : VisualElement
    {
        foreach (string className in classNames)
            element.AddToClassList(className);
        return element;
    }
}
