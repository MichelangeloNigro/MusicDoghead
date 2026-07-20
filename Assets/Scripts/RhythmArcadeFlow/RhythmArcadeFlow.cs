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
[RequireComponent(typeof(CompanionServerManager))]
[DefaultExecutionOrder(-1000)]
public partial class RhythmArcadeFlow : MonoBehaviour
{
    private enum ScreenState { Hidden, Clear, GameOver, NameEntry, HighScoreCinematic, Leaderboard, SingleSelection, PlaylistSelection, UserTrackSelection, TrackStarting, Title, Pause, MainMenu, Options, About, HowToPlay }

    [Serializable] private class ScoreEntry { public string name; public int score; }
    [Serializable] private class ScoreTable { public List<ScoreEntry> entries = new List<ScoreEntry>(); }
    private class PlaylistTrackScore { public string songName; public string difficulty; public int score; }
    public enum HighScoreCelebrationMode { None, Video, InEngineEvent }

    private const string DefaultNameCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.-";

    [Header("Gameplay References")]
    [SerializeField] private RhythmGameController gameController;
    [SerializeField] private RhythmScoreSystem scoreSystem;
    [SerializeField] private RhythmEvolutionSystem evolutionSystem;
    [SerializeField] private SpriteRenderer characterRenderer;
    [SerializeField] private RhythmCharacterPresentation characterPresentation;
    [SerializeField] private RhythmChartLibrary chartLibrary;
    [SerializeField] private CompanionServerManager companionServer;

    [Header("UI Toolkit Panel Renderer")]
    [Tooltip("Runtime UI host. Uses Unity 6 PanelRenderer. Each independent screen UXML is assigned as the PanelRenderer Source Asset.")]
    [SerializeField] private PanelRenderer document;
    [SerializeField] private PanelSettings panelSettings;
    [SerializeField] private int sortingOrder = 5000;

    [Header("Independent Screen UXML Assets")]
    [Tooltip("When enabled, missing screen assets are loaded from Resources/UI/Screens. No RhythmArcadeUI.uxml root is required.")]
    [SerializeField] private bool loadScreenAssetsFromResources = true;
    [SerializeField] private string screenResourceFolder = "UI/Screens";
    [SerializeField] private string themeResourcePath = "UI/RhythmArcadeTheme";
    [SerializeField] private VisualTreeAsset titleScreenTree;
    [SerializeField] private VisualTreeAsset mainMenuScreenTree;
    [SerializeField] private VisualTreeAsset singleTrackSelectionScreenTree;
    [SerializeField] private VisualTreeAsset playlistSelectionScreenTree;
    [SerializeField] private VisualTreeAsset userTrackSelectionScreenTree;
    [SerializeField] private VisualTreeAsset playlistTrackStartingScreenTree;
    [SerializeField] private VisualTreeAsset optionsScreenTree;
    [SerializeField] private VisualTreeAsset aboutScreenTree;
    [SerializeField] private VisualTreeAsset howToPlayScreenTree;
    [SerializeField] private VisualTreeAsset pauseScreenTree;
    [SerializeField] private VisualTreeAsset clearScreenTree;
    [SerializeField] private VisualTreeAsset gameOverScreenTree;
    [SerializeField] private VisualTreeAsset nameEntryScreenTree;
    [SerializeField] private VisualTreeAsset leaderboardScreenTree;

    [Header("Arcade Flow")]
    [SerializeField] private bool showSongSelectionOnAwake = false;
    [SerializeField] private bool showTitleScreenOnAwake = true;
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
    [Tooltip("Owns menu idle drift, button pulses, SFX hooks, element PNG frame animation, and per-page character idle animations.")]
    [SerializeField] private UiToolkitSpriteAnimator uiAnimator;

    [Header("Page Transition Animator")]
    [Tooltip("Owns page enter/exit transitions only. This is separate from element animations so pages do not fade unless a page route asks for it.")]
    [SerializeField] private UiToolkitPageTransitionAnimator pageTransitionAnimator;

    [Header("Optional Gameplay UI To Hide")]
    [SerializeField] private GameObject[] gameplayUiToHideWhileArcadeScreenVisible;

    private VisualElement root, resultScreen;
    private VisualElement pauseList, characterImage, nameSlots, leaderboardRows, howToObstacleList, optionsVolumeFill;
    private Slider volumeSlider;

    private readonly Dictionary<GameObject, bool> cachedGameplayUiState = new Dictionary<GameObject, bool>();
    private readonly List<string> songNames = new List<string>();
    private List<RhythmChartLibraryEntry> difficultyEntries = new List<RhythmChartLibraryEntry>();
    private int[] nameCharacterIndices;
    private ScreenState state = ScreenState.Hidden;
    private float stateEnteredAt, inputEnabledAt, timeScaleBeforePause = 1f;
    private int finalScore, baseScore, formBonus, selectedNameSlot, selectedSong, selectedDifficulty, selectedPlaylist, selectedUserTrack, selectedPauseItem, selectedMainItem, selectedOptionsItem;
    private RhythmFinalForm resultFinalForm = RhythmFinalForm.Rabbit;
    private bool playlistTab, userTracksTab, activeTrackIsUser, resultIsUserTrack, awaitingPlaylistResult, resultIsPlaylist, subscribed;
    private readonly List<RhythmChartLibraryEntry> playlistQueue = new List<RhythmChartLibraryEntry>();
    private int playlistTrackIndex = -1;
    private Coroutine playlistTransition;
    private string resultSongName = "UNKNOWN SONG", resultLeaderboardName = "UNKNOWN SONG", resultDifficulty = "easy", activePlaylistName = string.Empty, playlistStartingSongName = string.Empty;
    private readonly List<PlaylistTrackScore> playlistTrackScores = new List<PlaylistTrackScore>();

    private readonly string[] pauseItems = { "CONTINUE", "BACK TO SONG SELECTION", "VOLUME", "EXIT" };
    private readonly string[] mainMenuItems = { "PLAY SINGLE", "PLAY PLAYLIST", "USER TRACKS", "OPTIONS", "ABOUT", "HOW TO PLAY", "EXIT" };
    private readonly string[] mainMenuDescriptions =
    {
        "PICK ONE BUILT-IN TRACK. LEFT / RIGHT CHANGES DIFFICULTY.",
        "PLAY A CURATED SET OF BUILT-IN TRACKS.",
        "PLAY TRACKS STORED LOCALLY IN YOUR USER TRACKS FOLDER.",
        "CHANGE AUDIO AND GAME SETTINGS.",
        "LEARN MORE ABOUT MUSIC DOGHEAD.",
        "VIEW THE CONTROLS AND OBSTACLE TYPES.",
        "EXIT THE GAME."
    };
    private readonly string[] optionsItems = { "VOLUME", "RESTORE LEADERBOARDS" };
    private VisualTreeAsset currentScreenTree;
    private bool panelReloadCallbackRegistered;
    private bool waitingForPanelReload;
    private bool uiNavigationBusy;
    private bool pendingPageEnter;
    private bool pendingPageEnterPlaySound;
    private ScreenState pendingPageEnterState;
    private ScreenState pendingPageEnterFromState;
    private Coroutine uiNavigationRoutine;

    public static bool IsGameplayPaused { get; private set; }
    public bool IsShowingArcadeScreen { get { return state != ScreenState.Hidden; } }

    private void Awake()
    {
        AutoFindReferences();
        BuildDocument();
        RefreshSongCatalog();
        RefreshUserTracks();
        nameCharacterIndices = new int[Mathf.Max(1, nameSlotCount)];
        AudioListener.volume = PlayerPrefs.GetFloat("MusicDoghead.MasterVolume", 1f);
        if (showTitleScreenOnAwake) ShowTitleScreen();
        else if (showSongSelectionOnAwake) ShowSingleTrackSelection();
        else ShowOnly(ScreenState.Hidden);
    }

    private void OnEnable() { AutoFindReferences(); RegisterPanelReloadCallback(); SubscribeEvents(); }
    private void OnDisable() { UnsubscribeEvents(); ResumePausedGameplay(false); SetGameplayUiHidden(false); }
    private void OnDestroy()
    {
        if (userTrackLoadRoutine != null)
            StopCoroutine(userTrackLoadRoutine);
        ReleaseUserTrackChartAssets();
        ReleaseRuntimeUserAudio();
        ReleaseRuntimeUserChart();
        if (panelReloadCallbackRegistered && document != null)
            document.UnregisterUIReloadCallback(HandlePanelReload);
    }

    private void Update()
    {
        if (state == ScreenState.Hidden && Input.GetKey(KeyCode.LeftArrow) && Input.GetKeyDown(GetConfirmKey())) { ShowPauseMenu(); return; }
        if (state == ScreenState.Hidden) return;
        AnimateResultCharacter();
        if (uiNavigationBusy) return;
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
            case ScreenState.Title: if (Input.anyKeyDown) NavigateWithSubmit("title-prompt", ScreenState.MainMenu, ShowMainMenu); break;
            case ScreenState.Pause: HandlePauseInput(up, down, left, right, confirm, back); break;
            case ScreenState.MainMenu: HandleMainMenu(up, down, confirm); break;
            case ScreenState.Options: HandleOptionsMenu(up, down, left, right, confirm, back); break;
            case ScreenState.About: case ScreenState.HowToPlay: if (confirm || back) NavigateWithBack(state == ScreenState.About ? "about-prompt" : "howto-prompt", ScreenState.MainMenu, ShowMainMenu); break;
            case ScreenState.HighScoreCinematic: UpdateHighScoreCelebration(confirm); break;
            case ScreenState.Clear: if (confirm) NavigateWithSubmit("result-prompt", ScreenState.NameEntry, ShowNameEntry); break;
            case ScreenState.GameOver:
                if (confirm)
                {
                    ScreenState target = resultIsUserTrack ? ScreenState.UserTrackSelection : ScreenState.SingleSelection;
                    NavigateWithSubmit("result-prompt", target, resultIsUserTrack ? ShowUserTrackSelection : ShowSingleTrackSelection);
                }
                break;
            case ScreenState.NameEntry: HandleNameInput(up, down, confirm, back); break;
            case ScreenState.Leaderboard:
                if (confirm)
                {
                    ScreenState selectionState = resultIsPlaylist ? ScreenState.PlaylistSelection : resultIsUserTrack ? ScreenState.UserTrackSelection : ScreenState.SingleSelection;
                    NavigateWithSubmit("leaderboard-prompt", selectionState, () =>
                    {
                        if (resultIsPlaylist) ShowPlaylistSelection(); else if (resultIsUserTrack) ShowUserTrackSelection(); else ShowSingleTrackSelection();
                    });
                }
                break;
            case ScreenState.SingleSelection: case ScreenState.PlaylistSelection: case ScreenState.UserTrackSelection: HandleSongSelection(up, down, left, right, confirm, back); break;
        }
    }
}
