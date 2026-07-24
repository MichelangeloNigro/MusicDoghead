using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Events;
using UnityEngine.UIElements;
using UnityEngine.Video;

[Serializable]
public sealed class DogTip
{
    public string id = string.Empty;
    [TextArea(1, 3)] public string text = string.Empty;
    public string category = string.Empty;
    [Min(0f)] public float weight = 1f;
    [Min(0f)] public float minSecondsBetweenRepeats;
}

public enum MenuIdleReturnTarget
{
    StartingMenu,
    MainMenu
}

[DisallowMultipleComponent]
[RequireComponent(typeof(CompanionServerManager))]
[DefaultExecutionOrder(-1000)]
public partial class RhythmArcadeFlow : MonoBehaviour
{
    private enum ScreenState { Hidden, Clear, GameOver, NameEntry, HighScoreCinematic, Leaderboard, SingleSelection, PlaylistSelection, UserTrackSelection, TrackStarting, Title, Pause, MainMenu, Options, About, HowToPlay }

    [Serializable] private class ScoreEntry
    {
        public string name;
        public int score;
        public string timestampUtc;
        public string runId;
        public bool wasQrRegistered;
    }
    [Serializable] private class ScoreTable { public List<ScoreEntry> entries = new List<ScoreEntry>(); }
    private class PlaylistTrackScore
    {
        public string songName;
        public string trackId;
        public string legacyLeaderboardName;
        public string difficulty;
        public int score;
        public int maxCombo;
        public int perfectCount;
        public int goodCount;
        public int badCount;
        public int missCount;
    }
    private readonly struct ScoreSaveResult
    {
        public readonly bool isGlobalBest;
        public readonly bool isPersonalBest;
        public readonly int globalBest;
        public readonly string globalBestName;
        public readonly int personalBest;
        public readonly int personalRank;
        public readonly int currentRank;
        public readonly bool wasSaved;

        public ScoreSaveResult(bool isGlobalBest, bool isPersonalBest, int globalBest, string globalBestName, int personalBest, int personalRank, int currentRank, bool wasSaved)
        {
            this.isGlobalBest = isGlobalBest;
            this.isPersonalBest = isPersonalBest;
            this.globalBest = globalBest;
            this.globalBestName = globalBestName;
            this.personalBest = personalBest;
            this.personalRank = personalRank;
            this.currentRank = currentRank;
            this.wasSaved = wasSaved;
        }
    }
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
    [SerializeField] private VisualTreeAsset highScoreScreenTree;
    [SerializeField] private VisualTreeAsset leaderboardScreenTree;

    [Header("Arcade Flow")]
    [SerializeField] private bool showSongSelectionOnAwake = false;
    [SerializeField] private bool showTitleScreenOnAwake = true;
    [SerializeField, Min(0f)] private float clearScreenSeconds = 10f;
    [Tooltip("When an active phone player leaves the final leaderboard/game-over screen idle this long, log them out and return to selection.")]
    [SerializeField, Min(5f)] private float activePlayerResultTimeoutSeconds = 30f;
    [SerializeField, Min(0f)] private float inputDebounceSeconds = 0.20f;
    [SerializeField] private string nameCharacters = DefaultNameCharacters;
    [SerializeField, Range(3, 8)] private int nameSlotCount = 5;
    [SerializeField] private bool allowBackButtonInNameEntry = true;

    [Header("Dog Tips")]
    [SerializeField] private List<DogTip> dogTips = new()
    {
        new DogTip { id = "perfect-hits", text = "Perfect hits build score faster.", category = "SCORING", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "scan-profile", text = "Scan the QR to save scores to your profile.", category = "COMPANION", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "uploaded-tracks", text = "Uploaded Tracks are generated from the companion app.", category = "TRACKS", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "weekly-challenge", text = "Weekly Challenge scores live on your phone.", category = "CHALLENGE", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "disconnect-player", text = "Press Back on the main menu to disconnect the player.", category = "PLAYER", weight = 1f, minSecondsBetweenRepeats = 20f }
    };
    [SerializeField] private bool enableDogTips = true;
    [SerializeField, Min(1f)] private float dogTipChangeSeconds = 7f;
    [SerializeField, Min(0f)] private float dogTipFadeSeconds = 0.4f;
    [SerializeField] private bool dogTipRandomize = true;

    [Header("Menu Idle Return")]
    [SerializeField] private bool enableMenuIdleReturn = true;
    [SerializeField, Min(5f)] private float menuIdleReturnSeconds = 60f;
    [SerializeField] private MenuIdleReturnTarget idleReturnTarget = MenuIdleReturnTarget.StartingMenu;

    [Header("Starting Menu Attract Cycle")]
    [SerializeField] private bool enableAttractCycle = true;
    [Tooltip("Seconds the complete title card remains visible before fading to the gameplay demo.")]
    [SerializeField, Min(2f)] private float attractCycleSeconds = 8f;

    [Header("Starting Menu Gameplay Backdrop")]
    [Tooltip("Runs a scoreless obstacle simulation over the real gameplay scene while the starting menu is open.")]
    [SerializeField] private bool enableTitleGameplayBackdrop = true;
    [SerializeField, Min(1f)] private float titleGameplayDurationSeconds = 10f;
    [SerializeField, Min(0.1f)] private float titleGameplayFadeSeconds = 1.25f;
    [SerializeField, Min(0.25f)] private float titleGameplaySpawnInterval = 0.8f;
    [SerializeField, Min(0.5f)] private float titleGameplayTravelSeconds = 2.8f;

    [Header("Song Selection Preview")]
    [SerializeField] private bool enableSongPreviews = true;
    [SerializeField, Range(0f, 1f)] private float previewStartNormalized = 0.45f;
    [SerializeField, Min(0.1f)] private float previewDurationSeconds = 6f;
    [SerializeField, Min(0f)] private float previewFadeSeconds = 0.75f;
    [SerializeField, Range(0f, 1f)] private float previewVolume = 0.6f;
    [SerializeField, Min(0f)] private float previewSelectionDelaySeconds = 0.25f;
    [Tooltip("Optional dedicated source. A separate 2D AudioSource is created automatically when empty or when this references gameplay audio.")]
    [SerializeField] private AudioSource previewAudioSource;

    [Header("Leaderboard Restore Protection")]
    [Tooltip("Hidden admin code required before Restore Leaderboards actually deletes saved scores. Leave empty to disable restore.")]
    [SerializeField] private string restoreLeaderboardPassword = string.Empty;
    [Tooltip("When disabled, the hidden restore code ignores letter case.")]
    [SerializeField] private bool restoreLeaderboardPasswordCaseSensitive = false;
    [Tooltip("Seconds before the hidden restore-password prompt cancels itself.")]
    [SerializeField, Range(5f, 120f)] private float restoreLeaderboardPasswordTimeoutSeconds = 20f;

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
    [SerializeField] private string gameOverPrompt = "A: CONTINUE";

    [Header("Judgement Callouts")]
    [SerializeField] private bool enableJudgementCallouts = true;
    [Tooltip("Optional muzzle/mouth anchor. When empty, the gameplay character root is used.")]
    [SerializeField] private Transform judgementCalloutAnchor;
    [Tooltip("Spawn offset in the selected anchor or persistent character root's local space. Reset near zero when assigning a muzzle anchor.")]
    [FormerlySerializedAs("judgementCalloutStartOffset")]
    [SerializeField] private Vector3 judgementCalloutLocalOffset = new(1.2f, 0.2f, 0f);
    [Tooltip("Main travel direction in the selected anchor or character root's local space.")]
    [SerializeField] private Vector3 judgementCalloutConeDirection = new(0.35f, 1f, 0f);
    [FormerlySerializedAs("judgementCalloutRandomAngleDegrees")]
    [Tooltip("Full width of the subtle randomized travel cone, in degrees.")]
    [SerializeField, Range(0f, 180f)] private float judgementCalloutConeAngle = 24f;
    [FormerlySerializedAs("judgementCalloutMoveDistance")]
    [SerializeField, Min(0f)] private float judgementCalloutDistance = 1.25f;
    [SerializeField] private bool judgementCalloutDebugGizmos;
    [SerializeField, Min(0.1f)] private float judgementCalloutDuration = 0.45f;
    [SerializeField, Min(1f)] private float judgementCalloutFontSize = 3.5f;
    [SerializeField, Min(1f)] private float judgementCalloutScalePunch = 1.15f;
    [SerializeField, Range(1, 32)] private int judgementCalloutMaxActive = 8;

    [Header("UI Feedback + PNG Animator")]
    [Tooltip("Owns menu idle drift, button pulses, SFX hooks, element PNG frame animation, and per-page character idle animations.")]
    [SerializeField] private UiToolkitSpriteAnimator uiAnimator;

    [Header("Page Transition Animator")]
    [Tooltip("Owns page enter/exit transitions only. This is separate from element animations so pages do not fade unless a page route asks for it.")]
    [SerializeField] private UiToolkitPageTransitionAnimator pageTransitionAnimator;

    [Header("Optional Gameplay UI To Hide")]
    [SerializeField] private GameObject[] gameplayUiToHideWhileArcadeScreenVisible;

    private VisualElement root, resultScreen;
    private VisualElement pauseList, characterImage, nameSlots, leaderboardRows, optionsVolumeFill;
    private Slider volumeSlider;

    private readonly Dictionary<GameObject, bool> cachedGameplayUiState = new Dictionary<GameObject, bool>();
    private readonly List<string> songNames = new List<string>();
    private List<RhythmChartLibraryEntry> difficultyEntries = new List<RhythmChartLibraryEntry>();
    private int[] nameCharacterIndices;
    private ScreenState state = ScreenState.Hidden;
    private float stateEnteredAt, inputEnabledAt, timeScaleBeforePause = 1f;
    private float nextCompanionQrRefreshAt;
    private Texture2D lastCompanionQrTexture;
    private float companionQrRefreshedNoticeUntil;
    private int finalScore, baseScore, formBonus, selectedNameSlot, selectedSong, selectedDifficulty, selectedPlaylist, selectedUserTrack, selectedPauseItem, selectedMainItem, selectedOptionsItem;
    private int resultGlobalBest, resultPersonalBest, resultPersonalRank = -1, resultCurrentRank = -1;
    private RhythmFinalForm resultFinalForm = RhythmFinalForm.Rabbit;
    private bool playlistTab, userTracksTab, activeTrackIsUser, resultIsUserTrack, awaitingPlaylistResult, resultIsPlaylist, resultWasGameOver, subscribed, resultIsGlobalBest, resultIsPersonalBest, resultHasRegisteredPlayer, highScoreCelebrationActive;
    private bool awaitingRestoreLeaderboardPassword;
    private string restoreLeaderboardPasswordBuffer = string.Empty;
    private float restoreLeaderboardPasswordStartedAt;
    private readonly List<RhythmChartLibraryEntry> playlistQueue = new List<RhythmChartLibraryEntry>();
    private int playlistTrackIndex = -1;
    private Coroutine playlistTransition;
    private Coroutine startChartDelayRoutine;
    private int startChartRequestId;
    private string resultSongName = "UNKNOWN SONG", resultLeaderboardName = "UNKNOWN SONG", resultLegacyLeaderboardName = string.Empty, resultDifficulty = "easy", resultPlayerName = "AAAAA", resultGlobalBestName = "-----", activePlaylistName = string.Empty, playlistStartingSongName = string.Empty;
    private readonly List<PlaylistTrackScore> playlistTrackScores = new List<PlaylistTrackScore>();
    private int resultMaxCombo, resultPerfectCount, resultGoodCount, resultBadCount, resultMissCount;
    private int resultPlaylistSongsCleared, resultPlaylistTotalSongs;
    private string resultPlaylistStoppedSong = string.Empty;
    private bool resultPlaylistWasStopped;
    private Texture2D resultAvatarTexture;
    private Texture2D resultFeaturedAchievementTexture;
    private Texture2D companionMenuAvatarTexture;
    private Texture2D companionMenuFeaturedAchievementTexture;
    private readonly List<Texture2D> resultPresentationTextures = new List<Texture2D>();
    private Coroutine resultPresentationAnimation;

    private readonly string[] pauseItems = { "CONTINUE", "BACK TO SONG SELECTION", "VOLUME", "EXIT" };
    private readonly string[] mainMenuItems = { "CURATED TRACKS", "PLAYLISTS", "CUSTOM TRACKS", "OPTIONS", "ABOUT", "HOW TO PLAY", "EXIT" };
    private readonly string[] mainMenuDescriptions =
    {
        "PICK ONE CURATED TRACK. LEFT / RIGHT CHANGES DIFFICULTY.",
        "PLAY A CURATED PLAYLIST.",
        "PLAY TRACKS UPLOADED FROM THE COMPANION APP.",
        "CHANGE AUDIO AND GAME SETTINGS.",
        "LEARN MORE ABOUT DOGBEAT.",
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
    private readonly Dictionary<int, float> dogTipLastShownAt = new();
    private int currentDogTipIndex = -1;
    private int sequentialDogTipCursor = -1;
    private float currentDogTipShownAt;
    private float nextDogTipChangeAt;
    private float lastMenuInputAt;
    private bool attractModeActive;
    private bool titleGameplayBackdropActive;
    private TitleAttractPhase titleAttractPhase;
    private float titleAttractPhaseStartedAt;
    private float titleGameplayTargetVolume;
    private float nextTitleGameplaySpawnAt;
    private readonly List<TitleGameplayObstacle> titleGameplayObstacles = new();

    private sealed class TitleGameplayObstacle
    {
        public RhythmObstacle obstacle;
        public float spawnedAt;
        public float travelSeconds;
    }

    private enum TitleAttractPhase
    {
        TitleHold,
        FadeToGameplay,
        GameplayHold,
        FadeToTitle
    }

    public static bool IsGameplayPaused { get; private set; }
    public bool IsShowingArcadeScreen { get { return state != ScreenState.Hidden; } }
    public bool IsShowingTitleScreen { get { return state == ScreenState.Title; } }

    private void Awake()
    {
        AutoFindReferences();
        EnsurePreviewAudioSource();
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
    private void OnDisable() { StopSongPreviewImmediate(); StopTitleGameplayBackdrop(); CompleteRunHistory(RunEndReason.Aborted); UnsubscribeEvents(); ResumePausedGameplay(false); SetGameplayUiHidden(false); }
    private void OnDestroy()
    {
        StopSongPreviewImmediate();
        StopHighScoreProfileVisual();
        if (resultAvatarTexture != null)
            Destroy(resultAvatarTexture);
        if (companionMenuAvatarTexture != null)
            Destroy(companionMenuAvatarTexture);
        if (companionMenuFeaturedAchievementTexture != null)
            Destroy(companionMenuFeaturedAchievementTexture);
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
        UpdateMenuLoopPresentation();
        bool menuInputThisFrame = HasMenuInputThisFrame();
        if (IsMenuIdleReturnState(state) && menuInputThisFrame)
            lastMenuInputAt = Time.unscaledTime;
        bool confirmPressed = Input.GetKeyDown(GetConfirmKey()) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space);
        if (state == ScreenState.Title && confirmPressed && !uiNavigationBusy && Time.unscaledTime >= inputEnabledAt)
        {
            ExitAttractModeImmediately();
            NavigateWithSubmit("title-prompt", ScreenState.MainMenu, ShowMainMenu);
            return;
        }
        if (state == ScreenState.MainMenu && Time.unscaledTime >= nextCompanionQrRefreshAt)
        {
            nextCompanionQrRefreshAt = Time.unscaledTime + 1f;
            DrawCompanionJoinPanel();
        }
        AnimateResultCharacter();
        if (uiNavigationBusy) return;
        if (Time.unscaledTime < inputEnabledAt) return;
        if (awaitingRestoreLeaderboardPassword)
        {
            HandleRestoreLeaderboardPasswordInput();
            return;
        }
        if (state == ScreenState.Clear && Time.unscaledTime - stateEnteredAt >= clearScreenSeconds) { ShowNameEntry(); return; }
        if ((state == ScreenState.HighScoreCinematic || state == ScreenState.Leaderboard || state == ScreenState.GameOver) &&
            companionServer != null && companionServer.HasActivePlayer &&
            Time.unscaledTime - stateEnteredAt >= Mathf.Max(5f, activePlayerResultTimeoutSeconds))
        {
            if (state == ScreenState.HighScoreCinematic)
                StopHighScoreCelebration();
            companionServer.LogoutActivePlayer("Result screen timeout");
            ReturnToResultSelection();
            return;
        }
        if (TryHandleMenuIdleReturn())
            return;

        bool confirm = confirmPressed;
        bool back = Input.GetKeyDown(GetBackKey()) || Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace);
        bool up = Input.GetKeyDown(GetUpKey());
        bool down = Input.GetKeyDown(GetDownKey());
        bool left = Input.GetKeyDown(KeyCode.LeftArrow);
        bool right = Input.GetKeyDown(KeyCode.RightArrow);

        switch (state)
        {
            case ScreenState.Pause: HandlePauseInput(up, down, left, right, confirm, back); break;
            case ScreenState.MainMenu: HandleMainMenu(up, down, confirm, back); break;
            case ScreenState.Options: HandleOptionsMenu(up, down, left, right, confirm, back); break;
            case ScreenState.About: HandleAboutInput(up, down, back); break;
            case ScreenState.HowToPlay: HandleHowToPlayInput(up, down, left, right, confirm, back); break;
            case ScreenState.HighScoreCinematic: UpdateHighScoreCelebration(confirm, back); break;
            case ScreenState.Clear: if (confirm) NavigateWithSubmit("result-prompt", ScreenState.NameEntry, ShowNameEntry); break;
            case ScreenState.GameOver:
                if (back && companionServer != null && companionServer.HasActivePlayer)
                {
                    companionServer?.LogoutActivePlayer("Back from game-over result");
                    ReturnToResultSelection();
                    break;
                }
                if (confirm) NavigateWithSubmit("result-prompt", ScreenState.NameEntry, ShowNameEntry);
                break;
            case ScreenState.NameEntry: HandleNameInput(up, down, confirm, back); break;
            case ScreenState.Leaderboard:
                if (back && companionServer != null && companionServer.HasActivePlayer)
                {
                    companionServer?.LogoutActivePlayer("Back from leaderboard");
                    ReturnToResultSelection();
                    break;
                }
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
