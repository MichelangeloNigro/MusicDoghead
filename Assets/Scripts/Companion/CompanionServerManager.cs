using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

[DisallowMultipleComponent]
public sealed partial class CompanionServerManager : MonoBehaviour
{
    public static CompanionServerManager Instance { get; private set; }

    [Header("Companion Server")]
    [SerializeField] private bool enableCompanionServer = true;
    [SerializeField, Range(1024, 65535)] private int port = 8080;
    [SerializeField] private bool showDebugLogs = true;
    [Tooltip("Optional absolute web root. Leave empty to serve Assets/StreamingAssets/CompanionWeb.")]
    [SerializeField] private string webRootOverride = string.Empty;

    [Header("Companion Audio Downloads")]
    [Tooltip("Default download permission for tracks without an explicit metadata override. Disable for public deployments.")]
    [SerializeField] private bool defaultAllowCompanionDownloads = true;

    [Header("QR Join + Active Player")]
    [Tooltip("Seconds before the QR join token is replaced with a new token.")]
    [SerializeField, Range(30, 600)] private int joinTokenLifetimeSeconds = 120;
    [Tooltip("Safety expiry for an active phone session. Result-screen Confirm keeps it active; Back/timeout explicitly logs it out.")]
    [SerializeField, Range(5, 480)] private int activeSessionLifetimeMinutes = 120;
    [Tooltip("QR texture size in pixels. The QR itself is generated locally with no web service.")]
    [SerializeField, Range(192, 1024)] private int qrTextureSize = 384;

    [Header("Companion Profiles + Animation Catalog")]
    [Tooltip("Public skin catalog root. Each child folder is a skin containing state folders of PNG frames. Leave empty to use StreamingAssets/CompanionWeb/AnimationCatalog. After changing files during Play Mode, use Tools/Dogbeat/Rebuild Companion Animation Catalog.")]
    [SerializeField] private string companionAnimationSourceRoot = string.Empty;
    [Tooltip("Maximum avatar request size. Accepted PNG/JPG images are normalized to avatar.png and clamped to 512x512.")]
    [SerializeField, Range(1, 10)] private int maxAvatarMegabytes = 2;
    [Tooltip("Maximum PNG frames accepted for one private custom animation state upload.")]
    [SerializeField, Range(1, 300)] private int maxCustomAnimationFrames = 120;
    [Tooltip("Maximum combined PNG size for one private custom animation state upload.")]
    [SerializeField, Range(1, 100)] private int maxCustomAnimationMegabytes = 25;

    [Header("MP3 Upload + Chart Generation")]
    [SerializeField, Range(1, 200)] private int maxUploadMegabytes = 50;
    [Tooltip("Optional Python executable. Leave empty to use the project .venv, then the system Python.")]
    [SerializeField] private string pythonExecutable = string.Empty;
    [Tooltip("Optional absolute analyze_song.py path. Leave empty to use Tools/analyze_song.py.")]
    [SerializeField] private string analyzerScriptPath = string.Empty;
    [SerializeField, Min(1)] private int generationTimeoutMinutes = 30;

    [Header("YouTube Import (Optional)")]
    [Tooltip("Disabled by default. Enable only when yt-dlp and ffmpeg are installed and local users are trusted.")]
    [SerializeField] private bool enableYouTubeImport = false;
    [Tooltip("Optional absolute yt-dlp path. Leave empty to use yt-dlp from PATH.")]
    [SerializeField] private string ytDlpExecutablePath = string.Empty;
    [SerializeField, Min(1)] private int youtubeDownloadTimeoutMinutes = 15;

    private readonly object snapshotLock = new();
    private readonly object usersLock = new();
    private readonly object sessionLock = new();
    private readonly object statsLock = new();
    private readonly ConcurrentQueue<Action> mainThreadActions = new();
    private readonly ConcurrentQueue<string> pendingLogs = new();
    private readonly ConcurrentDictionary<string, UploadJob> uploadJobs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> invalidSourceWarnings = new(StringComparer.Ordinal);
    private CompanionRuntimeSnapshot snapshot = new();
    private string stateJson = "{}";
    private CompanionUserDatabase userDatabase = new();
    private RhythmArcadeFlow flow;
    private LocalCompanionHttpServer server;
    private string persistentRoot;
    private string usersPath;
    private string companionProfilesRoot;
    private string companionAvatarsRoot;
    private string userTracksRoot;
    private string trackStatsPath;
    private string projectRoot;
    private string builtInMusicRoot;
    private string streamingCompanionAudioRoot;
    private string defaultAnalyzerScript;
    private float nextSnapshotAt;
    private float nextJobCleanupAt;
    private CompanionTrackStatsDatabase trackStatsDatabase = new();
    private string currentJoinToken = string.Empty;
    private DateTime currentJoinTokenExpiresUtc;
    private CompanionActivePlayerSession activePlayerSession;
    private int joinTokenRevision;
    private int renderedQrRevision = -1;
    private Texture2D joinQrTexture;
    private string cachedLanAddress = string.Empty;

    public bool IsRunning => server != null && server.IsRunning;
    public bool HasActiveUploadOrGeneration
    {
        get
        {
            foreach (UploadJob job in uploadJobs.Values)
            {
                if (job == null)
                    continue;
                lock (job.sync)
                    if (job.response != null && job.response.status is not ("done" or "failed"))
                        return true;
            }
            return false;
        }
    }
    public string CompanionUrl => IsRunning
        ? "http://" + (string.IsNullOrWhiteSpace(cachedLanAddress) ? FindLanAddress() : cachedLanAddress) + ":" + Mathf.Clamp(port, 1024, 65535)
        : string.Empty;
    internal int MaxUploadBytes => Math.Clamp(maxUploadMegabytes, 1, 200) * 1024 * 1024;
    internal int MaxRequestBytes => Math.Max(MaxUploadBytes,
        Math.Max(Math.Clamp(maxAvatarMegabytes, 1, 10), Math.Clamp(maxCustomAnimationMegabytes, 1, 100)) * 1024 * 1024);

    public void Bind(RhythmArcadeFlow arcadeFlow)
    {
        if (arcadeFlow != null)
            flow = arcadeFlow;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("Only one CompanionServerManager can run at a time.", this);
            enabled = false;
            return;
        }

        Instance = this;
        persistentRoot = Application.persistentDataPath;
        companionProfilesRoot = SafeRoot(Path.Combine(persistentRoot, "CompanionProfiles"));
        usersPath = Path.Combine(companionProfilesRoot, "Profiles.json");
        companionAvatarsRoot = companionProfilesRoot;
        userTracksRoot = Path.Combine(persistentRoot, "UserTracks");
        trackStatsPath = Path.Combine(persistentRoot, "TrackStats.json");
        projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        builtInMusicRoot = SafeRoot(Path.Combine(Application.dataPath, "Music"));
        streamingCompanionAudioRoot = SafeRoot(Path.Combine(Application.streamingAssetsPath, "CompanionAudio"));
        defaultAnalyzerScript = Path.Combine(projectRoot, "Tools", "analyze_song.py");
        InitializeDataExport();
        InitializeDataImport();
        LoadUsers();
        InitializeNotifications();
        InitializeProfileProgress();
        RefreshAnimationCatalog();
        LoadTrackStats();
        InitializeWeeklyChallenge();
        EnsureFreshJoinToken();
    }

    private void OnEnable()
    {
        if (enableCompanionServer)
            StartServer();
    }

    private void Update()
    {
        EnsureFreshJoinToken();
        ExpireActiveSessionIfNeeded();
        while (mainThreadActions.TryDequeue(out Action action))
        {
            try { action?.Invoke(); }
            catch (Exception ex) { Debug.LogWarning("Companion main-thread action failed: " + ex.Message, this); }
        }

        while (pendingLogs.TryDequeue(out string message))
            if (showDebugLogs) Debug.Log(message, this);

        if (Time.unscaledTime >= nextJobCleanupAt)
        {
            nextJobCleanupAt = Time.unscaledTime + 300f;
            DateTime cutoff = DateTime.UtcNow.AddHours(-2);
            foreach (KeyValuePair<string, UploadJob> pair in uploadJobs)
                if (pair.Value.createdUtc < cutoff && pair.Value.response.status is "done" or "failed")
                    uploadJobs.TryRemove(pair.Key, out _);
        }

        if (flow == null)
            flow = FindAnyObjectByType<RhythmArcadeFlow>();

        if (flow != null && Time.unscaledTime >= nextSnapshotAt)
        {
            nextSnapshotAt = Time.unscaledTime + 0.2f;
            try
            {
                CompanionRuntimeSnapshot next = flow.BuildCompanionSnapshot();
                string nextStateJson = JsonUtility.ToJson(next.state);
                lock (snapshotLock)
                {
                    snapshot = next;
                    stateJson = nextStateJson;
                }
            }
            catch (Exception ex)
            {
                if (showDebugLogs)
                    Debug.LogWarning("Could not update companion state: " + ex.Message, this);
            }
        }

        if (flow != null)
            UpdateWeeklyChallengeLifecycle();
    }

    private void OnDisable()
    {
        StopServer();
    }

    private void OnApplicationQuit()
    {
        StopServer();
    }

    private void OnDestroy()
    {
        StopServer();
        if (Instance == this)
            Instance = null;
        if (joinQrTexture != null)
            Destroy(joinQrTexture);
    }

    [ContextMenu("Start Companion Server")]
    public void StartServer()
    {
#if UNITY_WEBGL
        Debug.LogWarning("The local companion server is not available in WebGL builds.", this);
#else
        if (server != null && server.IsRunning)
            return;

        string webRoot = ResolveWebRoot();
        try
        {
            server = new LocalCompanionHttpServer(this, port, webRoot);
            server.Start();
            cachedLanAddress = FindLanAddress();
            if (showDebugLogs)
                Debug.Log("Companion server listening at " + CompanionUrl + " (web root: " + webRoot + ")", this);
        }
        catch (Exception ex)
        {
            server = null;
            Debug.LogWarning("Companion server could not start on port " + port + ": " + ex.Message, this);
        }
#endif
    }

    [ContextMenu("Stop Companion Server")]
    public void StopServer()
    {
        LocalCompanionHttpServer active = server;
        server = null;
        cachedLanAddress = string.Empty;
        if (active == null)
            return;
        try { active.Dispose(); }
        catch (Exception ex)
        {
            if (showDebugLogs)
                Debug.LogWarning("Companion server shutdown warning: " + ex.Message, this);
        }
    }

    private string ResolveWebRoot()
    {
        if (!string.IsNullOrWhiteSpace(webRootOverride) && Path.IsPathRooted(webRootOverride))
            return Path.GetFullPath(webRootOverride);

        string streamingRoot = Path.Combine(Application.streamingAssetsPath, "CompanionWeb");
        if (Directory.Exists(streamingRoot))
            return streamingRoot;

        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "companionApp"));
    }

    internal void QueueLog(string message)
    {
        if (showDebugLogs && !string.IsNullOrWhiteSpace(message))
            pendingLogs.Enqueue("Companion: " + message);
    }

    internal string GetStateJson()
    {
        lock (snapshotLock)
            return stateJson;
    }

    internal string GetStateJsonForDevice(string deviceId)
    {
        CompanionRuntimeSnapshot current = GetSnapshot();
        CompanionGameState source = current?.state ?? new CompanionGameState();
        bool isCurrentPlayer = IsCurrentPlayerDevice(deviceId);
        CompanionUserRecord registeredUser = GetRegisteredUser(deviceId);
        string username = registeredUser?.username ?? string.Empty;
        CompanionGameState result = new()
        {
            selectionType = source.selectionType,
            isPlaying = source.isPlaying,
            screen = source.screen,
            trackId = source.trackId,
            trackTitle = source.trackTitle,
            artist = source.artist,
            difficulty = source.difficulty,
            playbackTime = source.playbackTime,
            duration = source.duration,
            score = isCurrentPlayer ? source.score : 0,
            combo = isCurrentPlayer ? source.combo : 0,
            rankPosition = isCurrentPlayer ? source.rankPosition : -1,
            dogState = source.dogState,
            volume = source.volume,
            isCurrentPlayer = isCurrentPlayer,
            username = username,
            isTrackSelected = source.isTrackSelected,
            canSortTracks = source.canSortTracks,
            lastScore = source.lastScore,
            isGlobalBest = source.isGlobalBest,
            isPersonalBest = isCurrentPlayer && source.isPersonalBest,
            playlistId = source.playlistId,
            playlistName = source.playlistName,
            playlistTrackCount = source.playlistTrackCount,
            playlistPlayableCount = source.playlistPlayableCount,
            playlistUnavailableCount = source.playlistUnavailableCount,
            playlistDuration = source.playlistDuration,
            currentPlaylistIndex = source.currentPlaylistIndex,
            currentPlaylistTrackTitle = source.currentPlaylistTrackTitle,
            playlistTracks = source.playlistTracks ?? Array.Empty<string>(),
            playlistTrackAvailable = source.playlistTrackAvailable ?? Array.Empty<bool>()
        };
        if (!string.IsNullOrWhiteSpace(source.trackId))
        {
            CompanionTrackStatsRecord stats = GetTrackStats(source.trackId);
            result.likesTotal = stats.likesTotal;
            result.totalTimesPlayed = stats.totalTimesPlayed;
            result.likedByCurrentDevice = registeredUser != null && stats.likedByDeviceIds.Contains(NormalizeDeviceId(deviceId), StringComparer.Ordinal);
            if (registeredUser != null)
            {
                CompanionTrackInfo track = current?.tracks?.FirstOrDefault(x => string.Equals(x.id, source.trackId, StringComparison.OrdinalIgnoreCase));
                CompanionDifficultyLeaderboard board = track?.leaderboards?.FirstOrDefault(x =>
                    string.Equals(x.difficulty, source.difficulty, StringComparison.OrdinalIgnoreCase));
                CompanionLeaderboardEntry own = board?.entries?.FirstOrDefault(x =>
                    string.Equals(x.username, username, StringComparison.OrdinalIgnoreCase));
                result.personalBest = own?.score ?? 0;
                result.personalRank = own?.position ?? -1;
            }
        }
        return JsonUtility.ToJson(result);
    }

    internal CompanionRuntimeSnapshot GetSnapshot()
    {
        lock (snapshotLock)
            return snapshot;
    }

    public string GetJoinUrl()
    {
        EnsureFreshJoinToken();
        string address = CompanionUrl;
        if (string.IsNullOrWhiteSpace(address)) return string.Empty;
        lock (sessionLock)
            return address.TrimEnd('/') + "/?join=" + Uri.EscapeDataString(currentJoinToken);
    }

    public Texture2D GetJoinQrTexture()
    {
        EnsureFreshJoinToken();
        string url = GetJoinUrl();
        if (string.IsNullOrWhiteSpace(url)) return null;
        lock (sessionLock)
        {
            if (joinQrTexture != null && renderedQrRevision == joinTokenRevision)
                return joinQrTexture;
            if (joinQrTexture != null)
                Destroy(joinQrTexture);
            joinQrTexture = CompanionQrCode.CreateTexture(url, Math.Clamp(qrTextureSize, 192, 1024));
            renderedQrRevision = joinTokenRevision;
            return joinQrTexture;
        }
    }

    public string GetActivePlayerUsername()
    {
        lock (sessionLock)
            return ActiveSessionValidLocked() ? activePlayerSession.username : string.Empty;
    }

    public bool HasActivePlayer => !string.IsNullOrEmpty(GetActivePlayerUsername());

    public bool TryGetActivePlayerAvatarPng(out byte[] png)
    {
        string deviceId;
        lock (sessionLock)
            deviceId = ActiveSessionValidLocked() ? activePlayerSession.deviceId : string.Empty;
        return TryGetProfileAvatarPng(deviceId, out png);
    }

    public void LogoutActivePlayer(string reason = "Arcade logout")
    {
        lock (sessionLock)
        {
            if (activePlayerSession == null) return;
            QueueLog("Active player " + activePlayerSession.username + " logged out: " + reason);
            activePlayerSession = null;
        }
        EnsureFreshJoinToken(true);
    }

    internal string ClaimActivePlayer(string body, out int statusCode)
    {
        CompanionJoinSessionRequest request;
        try { request = JsonUtility.FromJson<CompanionJoinSessionRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        string username = NormalizeUsername(request?.username);
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Register this device before claiming the QR session.", out statusCode, 404);
        if (string.IsNullOrEmpty(username) || !string.Equals(username, user.username, StringComparison.Ordinal))
            return ErrorJson("The session username must match this registered device.", out statusCode, 400);

        string suppliedToken = request?.joinToken?.Trim() ?? string.Empty;
        CompanionActivePlayerSession claimed;
        lock (sessionLock)
        {
            if (string.IsNullOrEmpty(suppliedToken) ||
                !FixedTimeEquals(suppliedToken, currentJoinToken) || DateTime.UtcNow >= currentJoinTokenExpiresUtc)
                return ErrorJson("This QR join token is invalid or expired. Scan the refreshed arcade QR code.", out statusCode, 410);
            DateTime now = DateTime.UtcNow;
            claimed = new CompanionActivePlayerSession
            {
                sessionId = Guid.NewGuid().ToString("N"),
                joinToken = suppliedToken,
                deviceId = deviceId,
                username = username,
                joinedAt = now.ToString("O", CultureInfo.InvariantCulture),
                expiresAt = now.AddMinutes(Math.Clamp(activeSessionLifetimeMinutes, 5, 480)).ToString("O", CultureInfo.InvariantCulture),
                isCurrentPlayer = true
            };
            activePlayerSession = claimed;
            CreateJoinTokenLocked();
        }
        QueueLog("Active companion player joined: " + username);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSessionResponse
        {
            success = true,
            isCurrentPlayer = true,
            message = "This phone is now the active player.",
            session = CopySession(claimed, true)
        });
    }

    internal string GetSessionStatus(string deviceId, out int statusCode)
    {
        string safeDevice = NormalizeDeviceId(deviceId);
        lock (sessionLock)
        {
            bool current = ActiveSessionValidLocked() && string.Equals(activePlayerSession.deviceId, safeDevice, StringComparison.Ordinal);
            statusCode = 200;
            return JsonUtility.ToJson(new CompanionSessionResponse
            {
                success = true,
                isCurrentPlayer = current,
                message = current ? "Active player" : "Public spectator",
                session = current ? CopySession(activePlayerSession, true) : null
            });
        }
    }

    internal string LogoutActivePlayerFromPhone(string body, out int statusCode)
    {
        CompanionRegisterRequest request;
        try { request = JsonUtility.FromJson<CompanionRegisterRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        lock (sessionLock)
        {
            if (!ActiveSessionValidLocked() || !string.Equals(activePlayerSession.deviceId, deviceId, StringComparison.Ordinal))
                return ErrorJson("This phone is not the active player.", out statusCode, 403);
            activePlayerSession = null;
        }
        EnsureFreshJoinToken(true);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSessionResponse { success = true, message = "Player logged out." });
    }

    internal bool IsCurrentPlayerDevice(string deviceId)
    {
        string safe = NormalizeDeviceId(deviceId);
        lock (sessionLock)
            return ActiveSessionValidLocked() && string.Equals(activePlayerSession.deviceId, safe, StringComparison.Ordinal);
    }

    private void EnsureFreshJoinToken(bool force = false)
    {
        lock (sessionLock)
            if (force || string.IsNullOrEmpty(currentJoinToken) || DateTime.UtcNow >= currentJoinTokenExpiresUtc)
                CreateJoinTokenLocked();
    }

    private void CreateJoinTokenLocked()
    {
        byte[] bytes = new byte[9];
        using (RandomNumberGenerator generator = RandomNumberGenerator.Create())
            generator.GetBytes(bytes);
        StringBuilder token = new StringBuilder(bytes.Length * 2);
        for (int i = 0; i < bytes.Length; i++)
            token.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        currentJoinToken = token.ToString();
        currentJoinTokenExpiresUtc = DateTime.UtcNow.AddSeconds(Math.Clamp(joinTokenLifetimeSeconds, 30, 600));
        joinTokenRevision++;
    }

    private void ExpireActiveSessionIfNeeded()
    {
        lock (sessionLock)
            if (activePlayerSession != null && !ActiveSessionValidLocked())
            {
                QueueLog("Active player session expired.");
                activePlayerSession = null;
            }
    }

    private bool ActiveSessionValidLocked()
    {
        return activePlayerSession != null && DateTime.TryParse(activePlayerSession.expiresAt, CultureInfo.InvariantCulture,
                   DateTimeStyles.RoundtripKind, out DateTime expiry) && DateTime.UtcNow < expiry;
    }

    private static CompanionActivePlayerSession CopySession(CompanionActivePlayerSession source, bool includePrivate)
    {
        if (source == null) return null;
        return new CompanionActivePlayerSession
        {
            sessionId = includePrivate ? source.sessionId : string.Empty,
            joinToken = includePrivate ? source.joinToken : string.Empty,
            deviceId = includePrivate ? source.deviceId : string.Empty,
            username = includePrivate ? source.username : string.Empty,
            joinedAt = source.joinedAt,
            expiresAt = source.expiresAt,
            isCurrentPlayer = source.isCurrentPlayer
        };
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        byte[] a = Encoding.UTF8.GetBytes(left ?? string.Empty);
        byte[] b = Encoding.UTF8.GetBytes(right ?? string.Empty);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    internal string RegisterUser(string body, out int statusCode)
    {
        CompanionRegisterRequest request;
        try { request = JsonUtility.FromJson<CompanionRegisterRequest>(body ?? string.Empty); }
        catch { request = null; }

        string deviceId = NormalizeDeviceId(request?.deviceId);
        string username = NormalizeUsername(request?.username);
        if (string.IsNullOrEmpty(deviceId))
            return ErrorJson("deviceId must contain 8-64 letters, numbers, underscores, or hyphens.", out statusCode, 400);
        if (string.IsNullOrEmpty(username))
            return ErrorJson("Username must be exactly 5 characters using A-Z and 0-9.", out statusCode, 400);

        string now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        lock (usersLock)
        {
            CompanionUserRecord user = userDatabase.users.FirstOrDefault(x =>
                string.Equals(x.deviceId, deviceId, StringComparison.Ordinal));
            if (user == null)
            {
                List<CompanionUserRecord> importedMatches = userDatabase.users.Where(x => x != null &&
                    x.isImportedUnbound && string.Equals(x.username, username, StringComparison.OrdinalIgnoreCase)).ToList();
                if (importedMatches.Count == 1)
                {
                    user = importedMatches[0];
                    if (!TryRebindImportedProfileFiles(user.deviceId, deviceId))
                        return ErrorJson("The imported profile could not be bound to this browser.", out statusCode, 500);
                    user.deviceId = deviceId;
                    user.isImportedUnbound = false;
                }
                else
                {
                    user = new CompanionUserRecord
                    {
                        profileId = CreatePortableProfileId(),
                        deviceId = deviceId,
                        firstSeen = now,
                        createdAt = now
                    };
                    userDatabase.users.Add(user);
                }
            }
            user.username = username;
            user.lastSeen = now;
            user.createdAt = string.IsNullOrWhiteSpace(user.createdAt) ? user.firstSeen : user.createdAt;
            user.updatedAt = now;
            SaveUsersLocked();
        }
        lock (sessionLock)
            if (ActiveSessionValidLocked() && string.Equals(activePlayerSession.deviceId, deviceId, StringComparison.Ordinal))
                activePlayerSession.username = username;

        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse
        {
            success = true,
            message = "User registered.",
            deviceId = deviceId,
            username = username
        });
    }

    internal string GetMe(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);

        CompanionMeResponse response = new()
        {
            deviceId = user.deviceId,
            username = user.username,
            avatarUrl = BuildAvatarUrl(user.deviceId, user.avatarFile),
            selectedSkinId = user.selectedSkinId,
            scores = BuildScores(user.username),
            uploads = BuildUploads(user.deviceId, user.username)
        };
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    internal string GetMyScores(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionScoresResponse
        {
            username = user.username,
            scores = BuildScores(user.username)
        });
    }

    internal string GetMyUploads(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionUploadsResponse
        {
            uploads = BuildUploads(user.deviceId, user.username)
        });
    }

    internal string GetTracks(bool userOnly, string deviceId)
    {
        CompanionRuntimeSnapshot current = GetSnapshot();
        CompanionTrackListResponse response = new();
        if (current?.tracks != null)
            response.tracks.AddRange(current.tracks.Where(x => x != null && (!userOnly || x.isUserTrack))
                .Select(x => BuildPublicTrackInfo(x, deviceId)));
        return JsonUtility.ToJson(response);
    }

    internal string GetTrackInfo(string trackId, string deviceId, out int statusCode)
    {
        CompanionTrackInfo track = GetSnapshot()?.tracks?.FirstOrDefault(x =>
            string.Equals(x.id, trackId?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (track == null)
            return ErrorJson("Unknown trackId.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(BuildPublicTrackInfo(track, deviceId));
    }

    internal string GetCurrentTrackContext(string deviceId)
    {
        CompanionRuntimeSnapshot current = GetSnapshot();
        CompanionGameState state = current?.state ?? new CompanionGameState();
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        bool active = IsCurrentPlayerDevice(deviceId);
        CompanionTrackInfo sourceTrack = current?.tracks?.FirstOrDefault(x =>
            string.Equals(x.id, state.trackId, StringComparison.OrdinalIgnoreCase));
        CompanionTrackInfo track = sourceTrack != null ? BuildPublicTrackInfo(sourceTrack, deviceId) : null;
        string difficulty = NormalizeDifficulty(state.difficulty);
        CompanionDifficultyLeaderboard board = sourceTrack?.leaderboards?.FirstOrDefault(x =>
            string.Equals(x.difficulty, difficulty, StringComparison.OrdinalIgnoreCase));
        CompanionLeaderboardEntry own = user == null ? null : board?.entries?.FirstOrDefault(x =>
            string.Equals(x.username, user.username, StringComparison.OrdinalIgnoreCase));
        bool playlistSelection = string.Equals(state.selectionType, "playlist", StringComparison.OrdinalIgnoreCase) &&
                                 !string.IsNullOrWhiteSpace(state.playlistName);
        bool selected = state.isTrackSelected && (track != null || playlistSelection);
        bool hasRecentTrack = track != null;
        bool playingContext = (track != null || playlistSelection) &&
                              string.Equals(state.dogState, "running", StringComparison.OrdinalIgnoreCase);
        CompanionCurrentTrackContext response = new()
        {
            mode = playingContext ? "playing" : selected ? "selected" : hasRecentTrack ? "selected" : "idle",
            selectionType = state.selectionType ?? "none",
            screen = state.screen ?? string.Empty,
            isActivePlayer = active,
            isRegisteredUser = user != null,
            username = user?.username ?? string.Empty,
            track = track,
            difficulty = track == null && !playlistSelection ? string.Empty : difficulty,
            leaderboard = board?.entries ?? new List<CompanionLeaderboardEntry>(),
            userBest = own?.score ?? 0,
            userRank = own?.position ?? -1,
            globalBest = board?.entries?.FirstOrDefault()?.score ?? 0,
            globalBestName = board?.entries?.FirstOrDefault()?.username ?? string.Empty,
            personalBest = own?.score ?? 0,
            personalRank = own?.position ?? -1,
            lastScore = state.lastScore,
            isPersonalBest = active && state.isPersonalBest,
            isGlobalBest = state.isGlobalBest,
            liveScore = active && playingContext ? state.score : 0,
            liveCombo = active && playingContext ? state.combo : 0,
            liveRank = active && playingContext ? state.rankPosition : -1,
            canLike = active && track != null,
            canSortTracks = active && state.canSortTracks,
            dogState = state.dogState ?? "sleeping",
            downloadAllowed = track?.downloadAllowed == true,
            sourceUrl = track?.sourceUrl ?? string.Empty,
            playlistId = state.playlistId ?? string.Empty,
            playlistName = state.playlistName ?? string.Empty,
            playlistTrackCount = state.playlistTrackCount,
            playlistPlayableCount = state.playlistPlayableCount,
            playlistUnavailableCount = state.playlistUnavailableCount,
            playlistDuration = state.playlistDuration,
            currentPlaylistIndex = state.currentPlaylistIndex,
            currentPlaylistTrackTitle = state.currentPlaylistTrackTitle ?? string.Empty,
            playlistTracks = state.playlistTracks ?? Array.Empty<string>(),
            playlistTrackAvailable = state.playlistTrackAvailable ?? Array.Empty<bool>()
        };
        return JsonUtility.ToJson(response);
    }

    public void RecordTrackStarted(string trackId, string difficulty)
    {
        if (string.IsNullOrWhiteSpace(trackId)) return;
        string normalizedDifficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(difficulty);
        lock (statsLock)
        {
            CompanionTrackStatsRecord stats = GetOrCreateTrackStatsLocked(trackId);
            stats.totalTimesPlayed++;
            CompanionDifficultyPlayCount count = stats.timesPlayedByDifficulty.FirstOrDefault(x =>
                string.Equals(x.difficulty, normalizedDifficulty, StringComparison.OrdinalIgnoreCase));
            if (count == null)
            {
                count = new CompanionDifficultyPlayCount { difficulty = normalizedDifficulty };
                stats.timesPlayedByDifficulty.Add(count);
            }
            count.count++;
            stats.lastPlayedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            SaveTrackStatsLocked();
        }
        QueueLog("Play count incremented: " + trackId + " / " + normalizedDifficulty);
    }

    internal string LikeTrack(string body, out int statusCode)
    {
        CompanionTrackLikeRequest request;
        try { request = JsonUtility.FromJson<CompanionTrackLikeRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        if (!IsCurrentPlayerDevice(deviceId))
            return ErrorJson("Only the active player can like a track.", out statusCode, 403);
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        string trackId = request?.trackId?.Trim() ?? string.Empty;
        CompanionTrackInfo likedTrack = GetSnapshot()?.tracks?.FirstOrDefault(x => string.Equals(x.id, trackId, StringComparison.OrdinalIgnoreCase));
        if (likedTrack == null)
            return ErrorJson("Unknown trackId.", out statusCode, 404);
        int likes;
        bool createdLike = false;
        lock (statsLock)
        {
            CompanionTrackStatsRecord stats = GetOrCreateTrackStatsLocked(trackId);
            stats.likedByDeviceIds ??= new List<string>();
            stats.likedByUsernames ??= new List<string>();
            stats.likedByProfileIds ??= new List<string>();
            if (!stats.likedByDeviceIds.Contains(deviceId, StringComparer.Ordinal))
            {
                stats.likedByDeviceIds.Add(deviceId);
                bool newUsername = !string.IsNullOrWhiteSpace(user?.username) &&
                                   !stats.likedByUsernames.Contains(user.username, StringComparer.OrdinalIgnoreCase);
                if (newUsername)
                    stats.likedByUsernames.Add(user.username);
                if (!string.IsNullOrWhiteSpace(user?.profileId) &&
                    !stats.likedByProfileIds.Contains(user.profileId, StringComparer.Ordinal))
                    stats.likedByProfileIds.Add(user.profileId);
                if (newUsername || string.IsNullOrWhiteSpace(user?.username))
                    stats.likesTotal++;
                stats.likesTotal = Math.Max(stats.likesTotal, stats.likedByUsernames.Count);
                SaveTrackStatsLocked();
                createdLike = true;
            }
            likes = stats.likesTotal;
        }
        if (createdLike && !string.IsNullOrWhiteSpace(likedTrack.uploaderUsername) &&
            !IdEquals(likedTrack.uploaderUsername, user?.username))
        {
            CreateNotification(likedTrack.uploaderUsername, "upload_liked", "Song liked",
                "Someone liked your upload: " + likedTrack.title,
                "upload-like:" + trackId + ":" + NormalizeUsername(user?.username), actorUsername: user?.username,
                trackId: trackId, trackTitle: likedTrack.title, actionType: "track", actionTarget: trackId);
        }
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionTrackLikeResponse
        {
            success = true,
            trackId = trackId,
            likesTotal = likes,
            likedByCurrentDevice = true
        });
    }

    internal string SetTrackSort(string body, out int statusCode)
    {
        CompanionTrackSortRequest request;
        try { request = JsonUtility.FromJson<CompanionTrackSortRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        if (!IsCurrentPlayerDevice(deviceId))
            return ErrorJson("Only the active player can sort the arcade selection.", out statusCode, 403);
        if (GetSnapshot()?.state?.canSortTracks != true)
            return ErrorJson("Track sorting is only available while the arcade is on a music-selection screen.", out statusCode, 409);
        string mode = request?.sortMode?.Trim().ToLowerInvariant().Replace('-', '_') ?? string.Empty;
        if (mode is not ("default" or "most_played" or "most_liked" or "newest" or "my_uploads" or "weekly_challenge"))
            return ErrorJson("Unknown sort mode.", out statusCode, 400);
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        mainThreadActions.Enqueue(() => flow?.ApplyCompanionTrackSort(mode, deviceId, user?.username));
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = "Sort mode applied: " + mode });
    }

    public CompanionTrackStatsRecord GetTrackStats(string trackId)
    {
        lock (statsLock)
        {
            CompanionTrackStatsRecord source = trackStatsDatabase.tracks.FirstOrDefault(x =>
                string.Equals(x.trackId, trackId, StringComparison.OrdinalIgnoreCase));
            return CopyTrackStats(source, trackId);
        }
    }

    private CompanionTrackInfo BuildPublicTrackInfo(CompanionTrackInfo source, string deviceId)
    {
        string safeSourceUrl = NormalizePublicHttpUrl(source.sourceUrl);
        if (!string.IsNullOrWhiteSpace(source.sourceUrl) && string.IsNullOrEmpty(safeSourceUrl) && invalidSourceWarnings.TryAdd(source.id ?? source.sourceUrl, 0))
            QueueLog("Ignoring unsafe source URL for track '" + source.id + "'. Only http/https links are allowed.");
        CompanionTrackInfo result = new()
        {
            id = source.id,
            title = source.title,
            artist = source.artist,
            isUserTrack = source.isUserTrack,
            availableDifficulties = source.availableDifficulties ?? Array.Empty<string>(),
            duration = source.duration,
            dateAdded = source.dateAdded,
            sourceType = source.sourceType,
            sourceUrl = safeSourceUrl,
            sourcePlatform = string.IsNullOrWhiteSpace(source.sourcePlatform)
                ? InferSourcePlatform(source.sourceUrl, source.sourceType)
                : source.sourcePlatform,
            uploaderUsername = source.uploaderUsername,
            audioFile = source.audioFile,
            originalSource = source.originalSource,
            originalTrackId = source.originalTrackId,
            tags = source.tags ?? Array.Empty<string>(),
            previewStartSeconds = source.previewStartSeconds,
            previewStartNormalized = source.previewStartNormalized,
            previewDurationSeconds = source.previewDurationSeconds
        };
        CompanionTrackStatsRecord stats = GetTrackStats(source.id);
        result.totalTimesPlayed = stats.totalTimesPlayed;
        result.timesPlayedByDifficulty = stats.timesPlayedByDifficulty?.ToArray() ?? Array.Empty<CompanionDifficultyPlayCount>();
        result.likesTotal = stats.likesTotal;
        result.likedByCurrentDevice = GetRegisteredUser(deviceId) != null &&
                                      stats.likedByDeviceIds.Contains(NormalizeDeviceId(deviceId), StringComparer.Ordinal);
        result.allowCompanionDownload = source.allowCompanionDownload;
        result.audioAvailable = IsKnownAudioPath(source.audioFilePath);
        result.downloadAllowed = result.audioAvailable &&
                                 (source.overrideCompanionDownload ? source.allowCompanionDownload : defaultAllowCompanionDownloads);
        return result;
    }

    private static string NormalizePublicHttpUrl(string value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out Uri uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return string.Empty;
        return uri.AbsoluteUri;
    }

    private static string InferSourcePlatform(string sourceUrl, string sourceType)
    {
        if (Uri.TryCreate(sourceUrl, UriKind.Absolute, out Uri uri))
        {
            string host = uri.Host.ToLowerInvariant();
            if (host == "youtu.be" || host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal))
                return "youtube";
        }
        return string.IsNullOrWhiteSpace(sourceType) ? string.Empty : sourceType.Trim().ToLowerInvariant();
    }

    private bool IsKnownAudioPath(string path)
    {
        return TryResolveKnownAudioPath(path, out _, out _);
    }

    private bool TryResolveKnownAudioPath(string path, out string fullPath, out string error)
    {
        fullPath = string.Empty;
        error = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                error = "Audio file missing.";
                return false;
            }
            string full = Path.GetFullPath(path);
            if (!IsInsideRoot(full, SafeRoot(userTracksRoot)) && !IsInsideRoot(full, builtInMusicRoot) &&
                !IsInsideRoot(full, streamingCompanionAudioRoot))
            {
                error = "Unsupported audio source.";
                return false;
            }
            string extension = Path.GetExtension(full).ToLowerInvariant();
            if (extension is not (".mp3" or ".ogg" or ".wav"))
            {
                error = "Unsupported audio source.";
                return false;
            }
            fullPath = full;
            return true;
        }
        catch
        {
            error = "Preview endpoint failed to resolve the audio file.";
            return false;
        }
    }

    private CompanionTrackInfo FindTrack(string trackId, CompanionRuntimeSnapshot current = null)
    {
        string requested = trackId?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(requested))
            return null;
        current ??= GetSnapshot();
        CompanionTrackInfo exact = current?.tracks?.FirstOrDefault(x =>
            string.Equals(x.id, requested, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
            return exact;
        string userTrackId = "user:" + requested;
        return current?.tracks?.FirstOrDefault(x =>
            x.isUserTrack && string.Equals(x.id, userTrackId, StringComparison.OrdinalIgnoreCase));
    }

    internal string GetLeaderboard(string trackId, string difficulty, string deviceId, string view, out int statusCode)
    {
        CompanionRuntimeSnapshot current = GetSnapshot();
        if (string.IsNullOrWhiteSpace(trackId))
            trackId = current?.state?.trackId;
        CompanionTrackInfo track = current?.tracks?.FirstOrDefault(x =>
            string.Equals(x.id, trackId, StringComparison.OrdinalIgnoreCase));
        if (track == null)
            return ErrorJson("Unknown trackId.", out statusCode, 404);

        string selectedDifficulty = NormalizeDifficulty(difficulty);
        if (string.IsNullOrEmpty(selectedDifficulty) &&
            string.Equals(current?.state?.trackId, track.id, StringComparison.OrdinalIgnoreCase))
            selectedDifficulty = NormalizeDifficulty(current?.state?.difficulty);
        if (string.IsNullOrEmpty(selectedDifficulty))
            selectedDifficulty = track.availableDifficulties?.FirstOrDefault() ?? string.Empty;
        CompanionDifficultyLeaderboard selected = track.leaderboards?.FirstOrDefault(x =>
            string.Equals(x.difficulty, selectedDifficulty, StringComparison.OrdinalIgnoreCase));
        if (selected == null)
            return ErrorJson("That difficulty is not available for this track.", out statusCode, 400);

        CompanionUserRecord user = GetRegisteredUser(deviceId);
        string viewMode = NormalizeLeaderboardView(view);
        List<CompanionLeaderboardEntry> entries = BuildLeaderboardView(selected.entries, viewMode);
        CompanionLeaderboardResponse response = new()
        {
            trackId = track.id,
            trackTitle = track.title,
            difficulty = selectedDifficulty,
            view = viewMode,
            entries = entries,
            currentUserPosition = -1
        };
        if (user != null)
        {
            CompanionLeaderboardEntry own = response.entries.FirstOrDefault(x =>
                string.Equals(x.username, user.username, StringComparison.OrdinalIgnoreCase));
            if (own != null)
                response.currentUserPosition = own.position;
        }
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }


    private static string NormalizeLeaderboardView(string view)
    {
        string value = (view ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_');
        return value is "best" or "best_per_player" or "best_per_person" ? "best_per_player" : "all";
    }

    private static List<CompanionLeaderboardEntry> BuildLeaderboardView(IEnumerable<CompanionLeaderboardEntry> source, string view)
    {
        IEnumerable<CompanionLeaderboardEntry> entries = source ?? Enumerable.Empty<CompanionLeaderboardEntry>();
        if (NormalizeLeaderboardView(view) == "best_per_player")
        {
            entries = entries
                .GroupBy(x => string.IsNullOrWhiteSpace(x.username) ? "AAAAA" : x.username.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderByDescending(x => x.score).ThenBy(x => x.timestampUtc, StringComparer.Ordinal).First());
        }
        return entries
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.timestampUtc, StringComparer.Ordinal)
            .ThenBy(x => x.username, StringComparer.OrdinalIgnoreCase)
            .Select((entry, index) => new CompanionLeaderboardEntry
            {
                position = index + 1,
                username = entry.username ?? string.Empty,
                score = entry.score,
                timestampUtc = entry.timestampUtc ?? string.Empty,
                runId = entry.runId ?? string.Empty,
                wasQrRegistered = entry.wasQrRegistered
            })
            .ToList();
    }

    internal string SetVolume(string body, out int statusCode)
    {
        CompanionVolumeRequest request;
        try { request = JsonUtility.FromJson<CompanionVolumeRequest>(body ?? string.Empty); }
        catch { request = null; }
        CompanionUserRecord user = GetRegisteredUser(request?.deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);
        if (request == null || float.IsNaN(request.volume) || float.IsInfinity(request.volume) || request.volume < 0f || request.volume > 1f)
            return ErrorJson("volume must be between 0.0 and 1.0.", out statusCode, 400);

        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse
        {
            success = true,
            message = "Phone volume is controlled locally by the browser.",
            volume = request.volume
        });
    }

    internal bool TryGetAudioPath(string trackId, string deviceId, out string audioPath, out int statusCode, out string error)
    {
        audioPath = string.Empty;
        error = string.Empty;
        CompanionRuntimeSnapshot current = GetSnapshot();
        if (string.IsNullOrWhiteSpace(trackId))
            trackId = current?.state?.trackId;
        CompanionTrackInfo track = FindTrack(trackId, current);
        if (track == null)
        {
            statusCode = 404;
            error = "Track unavailable.";
            return false;
        }
        if (!TryResolveKnownAudioPath(track.audioFilePath, out string resolvedPath, out error))
        {
            statusCode = string.Equals(error, "Unsupported audio source.", StringComparison.Ordinal) ? 415 : 404;
            return false;
        }

        audioPath = resolvedPath;
        statusCode = 200;
        return true;
    }

    internal bool TryGetTrackDownload(string trackId, out string audioPath, out string downloadName, out int statusCode, out string error)
    {
        audioPath = string.Empty;
        downloadName = string.Empty;
        error = string.Empty;
        CompanionTrackInfo track = FindTrack(trackId);
        if (track == null)
        {
            statusCode = 404;
            error = "Unknown trackId.";
            return false;
        }
        bool allowed = track.overrideCompanionDownload ? track.allowCompanionDownload : defaultAllowCompanionDownloads;
        if (!allowed)
        {
            statusCode = 403;
            error = "Audio download is disabled for this track.";
            return false;
        }
        if (!IsKnownAudioPath(track.audioFilePath))
        {
            statusCode = 404;
            error = "The original audio file is not available for download.";
            return false;
        }
        audioPath = Path.GetFullPath(track.audioFilePath);
        string extension = Path.GetExtension(audioPath).ToLowerInvariant();
        downloadName = SanitizeFileName(string.IsNullOrWhiteSpace(track.title) ? "track" + extension : track.title + extension);
        statusCode = 200;
        return true;
    }

    private string AcceptUpload(Dictionary<string, string> fields, MultipartFile upload, out int statusCode)
    {
        string deviceId = fields != null && fields.TryGetValue("deviceId", out string rawDevice) ? NormalizeDeviceId(rawDevice) : string.Empty;
        string username = fields != null && fields.TryGetValue("username", out string rawName) ? NormalizeUsername(rawName) : string.Empty;
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);
        if (!IsCurrentPlayerDevice(deviceId))
            return ErrorJson("Scan the arcade QR code before uploading music.", out statusCode, 403);
        if (string.IsNullOrEmpty(username) || !string.Equals(username, user.username, StringComparison.OrdinalIgnoreCase))
            return ErrorJson("The upload username must match this registered device.", out statusCode, 400);
        if (upload?.data == null || upload.data.Length == 0)
            return ErrorJson("Select an MP3 file to upload.", out statusCode, 400);
        if (upload.data.Length > MaxUploadBytes)
            return ErrorJson("The MP3 exceeds the " + maxUploadMegabytes + " MB upload limit.", out statusCode, 413);

        string originalName = SanitizeFileName(upload.fileName);
        if (!string.Equals(Path.GetExtension(originalName), ".mp3", StringComparison.OrdinalIgnoreCase))
            return ErrorJson("Only .mp3 files are accepted.", out statusCode, 400);
        if (!LooksLikeMp3(upload.data))
            return ErrorJson("The uploaded file does not look like a valid MP3.", out statusCode, 400);

        string difficulty = fields != null && fields.TryGetValue("difficulty", out string rawDifficulty)
            ? rawDifficulty.Trim().ToLowerInvariant()
            : string.Empty;
        if (difficulty is not ("easy" or "medium" or "hard" or "all"))
            return ErrorJson("difficulty must be easy, medium, hard, or all.", out statusCode, 400);

        string fallbackTitle = Path.GetFileNameWithoutExtension(originalName);
        string title = SanitizeDisplayText(fields != null && fields.TryGetValue("title", out string rawTitle) ? rawTitle : fallbackTitle, 80);
        string artist = SanitizeDisplayText(fields != null && fields.TryGetValue("artist", out string rawArtist) ? rawArtist : string.Empty, 80);
        string sourceUrl = fields != null && fields.TryGetValue("sourceUrl", out string rawSourceUrl)
            ? NormalizePublicHttpUrl(rawSourceUrl)
            : string.Empty;
        if (fields != null && fields.TryGetValue("sourceUrl", out rawSourceUrl) && !string.IsNullOrWhiteSpace(rawSourceUrl) && string.IsNullOrEmpty(sourceUrl))
            return ErrorJson("Source / YouTube link must use http or https.", out statusCode, 400);
        if (string.IsNullOrWhiteSpace(title))
            title = "Uploaded Track";

        string jobId = Guid.NewGuid().ToString("N");
        string trackId = BuildSafeTrackId(title);
        string stagingRoot = Path.Combine(userTracksRoot, "_staging");
        string stagingPath = Path.Combine(stagingRoot, jobId);
        try
        {
            Directory.CreateDirectory(stagingPath);
            File.WriteAllBytes(Path.Combine(stagingPath, "song.mp3"), upload.data);
        }
        catch (Exception ex)
        {
            SafeDeleteStaging(stagingPath);
            QueueLog("Could not stage upload: " + ex.Message);
            return ErrorJson("The server could not save the uploaded MP3.", out statusCode, 500);
        }

        UploadJob job = new()
        {
            jobId = jobId,
            trackId = trackId,
            deviceId = deviceId,
            username = username,
            title = title,
            artist = artist,
            originalFileName = originalName,
            sourceType = "upload",
            sourceUrl = sourceUrl,
            sourcePlatform = InferSourcePlatform(sourceUrl, "upload"),
            requestedDifficulty = difficulty,
            analysisStartProgress = 0.02f,
            stagingPath = stagingPath,
            createdUtc = DateTime.UtcNow,
            response = new CompanionUploadJobResponse
            {
                ok = true,
                jobId = jobId,
                trackId = trackId,
                status = "queued",
                progress = 0.02f,
                message = "Upload saved. Waiting for analysis."
            }
        };
        uploadJobs[jobId] = job;
        _ = Task.Run(() => RunUploadJob(job));
        statusCode = 202;
        return JsonUtility.ToJson(new CompanionUploadAcceptedResponse { ok = true, jobId = jobId, trackId = trackId });
    }

    internal string GetCapabilities()
    {
        return JsonUtility.ToJson(new CompanionCapabilitiesResponse
        {
            youtubeImport = enableYouTubeImport,
            maxUploadMegabytes = Math.Clamp(maxUploadMegabytes, 1, 200)
        });
    }

    private string ResolveCompanionCatalogFolder(string configuredPath)
    {
        try
        {
            string value = (configuredPath ?? string.Empty).Trim().Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string candidate;
            if (Path.IsPathRooted(configuredPath))
                candidate = Path.GetFullPath(configuredPath);
            else if (value.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase))
                candidate = Path.Combine(Application.streamingAssetsPath, value.Substring("Assets/StreamingAssets/".Length));
            else if (value.StartsWith("StreamingAssets/", StringComparison.OrdinalIgnoreCase))
                candidate = Path.Combine(Application.streamingAssetsPath, value.Substring("StreamingAssets/".Length));
            else if (value.StartsWith("persistentDataPath/", StringComparison.OrdinalIgnoreCase))
                candidate = Path.Combine(persistentRoot, value.Substring("persistentDataPath/".Length));
            else if (value.StartsWith("PersistentData/", StringComparison.OrdinalIgnoreCase))
                candidate = Path.Combine(persistentRoot, value.Substring("PersistentData/".Length));
            else if (value.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                if (!Application.isEditor)
                {
                    Debug.LogWarning("Companion animation folders under Assets are Editor-only. Copy them into StreamingAssets or persistentDataPath for builds.", this);
                    return string.Empty;
                }
                candidate = Path.Combine(projectRoot, value);
            }
            else
                candidate = Path.Combine(Application.streamingAssetsPath, value);

            candidate = Path.GetFullPath(candidate);
            string streamingRoot = SafeRoot(Application.streamingAssetsPath);
            string persistentDataRoot = SafeRoot(persistentRoot);
            string editorAssetsRoot = Application.isEditor ? SafeRoot(Application.dataPath) : string.Empty;
            if (IsInsideRoot(candidate, streamingRoot) || IsInsideRoot(candidate, persistentDataRoot) ||
                Application.isEditor && IsInsideRoot(candidate, editorAssetsRoot))
                return candidate;
            Debug.LogWarning("Companion animation catalog folders must be inside StreamingAssets, persistentDataPath, or Assets while in the Editor.", this);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Invalid companion animation catalog folder: " + ex.Message, this);
        }
        return string.Empty;
    }

    private static bool IsSafePngFrameFile(string path)
    {
        try
        {
            return string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase) &&
                   (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }
        catch { return false; }
    }

    private static string SafeRoot(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    private static bool IsInsideRoot(string path, string root)
    {
        if (string.IsNullOrEmpty(root)) return false;
        string full = Path.GetFullPath(path);
        return (full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar)
            .StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    internal string AcceptYouTubeImport(string body, out int statusCode)
    {
        if (!enableYouTubeImport)
            return ErrorJson("YouTube import is disabled on this arcade.", out statusCode, 403);

        CompanionYouTubeRequest request;
        try { request = JsonUtility.FromJson<CompanionYouTubeRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        string username = NormalizeUsername(request?.username);
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);
        if (!IsCurrentPlayerDevice(deviceId))
            return ErrorJson("Scan the arcade QR code before importing music.", out statusCode, 403);
        if (string.IsNullOrEmpty(username) || !string.Equals(username, user.username, StringComparison.OrdinalIgnoreCase))
            return ErrorJson("The import username must match this registered device.", out statusCode, 400);
        if (!TryNormalizeYouTubeUrl(request?.url, out string sourceUrl))
            return ErrorJson("Enter a valid http/https YouTube URL.", out statusCode, 400);

        string difficulty = request?.difficulty?.Trim().ToLowerInvariant() ?? string.Empty;
        if (difficulty is not ("easy" or "medium" or "hard" or "all"))
            return ErrorJson("difficulty must be easy, medium, hard, or all.", out statusCode, 400);
        string requestedTitle = SanitizeDisplayText(request?.title, 80);
        string requestedArtist = SanitizeDisplayText(request?.artist, 80);
        string provisionalTitle = string.IsNullOrWhiteSpace(requestedTitle) ? "YouTube Track" : requestedTitle;
        string jobId = Guid.NewGuid().ToString("N");
        string trackId = BuildSafeTrackId(provisionalTitle);
        string stagingPath = Path.Combine(userTracksRoot, "_staging", jobId);
        try { Directory.CreateDirectory(stagingPath); }
        catch (Exception ex)
        {
            QueueLog("Could not create YouTube staging folder: " + ex.Message);
            return ErrorJson("The server could not prepare the import folder.", out statusCode, 500);
        }

        UploadJob job = new()
        {
            jobId = jobId,
            trackId = trackId,
            deviceId = deviceId,
            username = username,
            title = provisionalTitle,
            artist = requestedArtist,
            titleWasProvided = !string.IsNullOrWhiteSpace(requestedTitle),
            artistWasProvided = !string.IsNullOrWhiteSpace(requestedArtist),
            sourceType = "youtube",
            sourceUrl = sourceUrl,
            sourcePlatform = "youtube",
            requestedDifficulty = difficulty,
            stagingPath = stagingPath,
            analysisStartProgress = 0.15f,
            createdUtc = DateTime.UtcNow,
            response = new CompanionUploadJobResponse
            {
                ok = true,
                jobId = jobId,
                trackId = trackId,
                status = "queued",
                progress = 0.01f,
                message = "Waiting to download YouTube audio."
            }
        };
        uploadJobs[jobId] = job;
        _ = Task.Run(() => RunYouTubeJob(job));
        statusCode = 202;
        return JsonUtility.ToJson(new CompanionUploadAcceptedResponse { ok = true, jobId = jobId, trackId = trackId });
    }

    internal string GetUploadStatus(string jobId, string deviceId, out int statusCode)
    {
        string safeJobId = jobId?.Trim() ?? string.Empty;
        string safeDeviceId = NormalizeDeviceId(deviceId);
        if (!uploadJobs.TryGetValue(safeJobId, out UploadJob job) ||
            !string.Equals(job.deviceId, safeDeviceId, StringComparison.Ordinal))
            return ErrorJson("Unknown upload job.", out statusCode, 404);
        lock (job.sync)
        {
            statusCode = 200;
            return JsonUtility.ToJson(new CompanionUploadJobResponse
            {
                ok = job.response.ok,
                jobId = job.response.jobId,
                status = job.response.status,
                progress = job.response.progress,
                message = job.response.message,
                trackId = job.response.trackId,
                error = job.response.error,
                debugInfo = job.response.debugInfo
            });
        }
    }

    private void RunUploadJob(UploadJob job)
    {
        string[] difficulties = job.requestedDifficulty == "all"
            ? new[] { "easy", "medium", "hard" }
            : new[] { job.requestedDifficulty };
        try
        {
            string script = ResolveAnalyzerScript();
            string python = ResolvePythonExecutable();
            if (!File.Exists(script))
                throw new FileNotFoundException("Tools/analyze_song.py was not found.", script);
            if (Path.IsPathRooted(python) && !File.Exists(python))
                throw new FileNotFoundException("The configured Python executable was not found.", python);

            QueueLog("Analyzer executable: " + python);
            QueueLog("Analyzer script: " + script);

            float duration = 0f;
            for (int i = 0; i < difficulties.Length; i++)
            {
                string difficulty = difficulties[i];
                float difficultyStart = job.analysisStartProgress + (i / (float)difficulties.Length) * (1f - job.analysisStartProgress);
                SetJob(job, "analyzing", difficultyStart, "Generating " + difficulty + " chart…", string.Empty);
                string output = Path.Combine(job.stagingPath, RhythmChartGenerationDefaults.GetChartFileNameForDifficulty(difficulty));
                RunAnalyzer(job, python, script, Path.Combine(job.stagingPath, "song.mp3"), output, difficulty, i, difficulties.Length);
                RhythmChart chart;
                try { chart = JsonUtility.FromJson<RhythmChart>(File.ReadAllText(output)); }
                catch (Exception ex) { throw new InvalidDataException("Generated " + difficulty + " chart JSON is invalid: " + ex.Message); }
                if (chart?.events == null)
                    throw new InvalidDataException("Generated " + difficulty + " chart has no events array.");
                duration = Math.Max(duration, chart.duration);
            }

            UserTrackUploadMetadata metadata = new()
            {
                id = job.trackId,
                title = job.title,
                artist = job.artist,
                sourceType = job.sourceType,
                sourceUrl = job.sourceUrl,
                sourcePlatform = job.sourcePlatform,
                originalSource = job.sourceUrl,
                originalFileName = job.originalFileName,
                audioFile = "song.mp3",
                availableDifficulties = difficulties,
                duration = duration,
                dateAdded = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                uploaderDeviceId = job.deviceId,
                uploaderUsername = job.username,
                generationStatus = "done",
                generationError = string.Empty,
                allowCompanionDownload = true,
                overrideCompanionDownload = false
            };
            File.WriteAllText(Path.Combine(job.stagingPath, "metadata.json"), JsonUtility.ToJson(metadata, true));

            string finalPath = Path.Combine(userTracksRoot, job.trackId);
            if (Directory.Exists(finalPath))
                throw new IOException("A track with the generated id already exists.");
            Directory.Move(job.stagingPath, finalPath);
            job.stagingPath = string.Empty;
            SetJob(job, "done", 1f, "Track generated and added to User Tracks.", string.Empty);
            mainThreadActions.Enqueue(() => flow?.RefreshCompanionUserTracks());
            QueueLog("Upload completed: " + job.trackId + " for " + job.username);
        }
        catch (Exception ex)
        {
            SafeDeleteStaging(job.stagingPath);
            SetJob(job, "failed", 1f, "Chart generation failed.", CleanProcessError(ex.Message));
            QueueLog("Upload " + job.jobId + " failed: " + ex.Message);
        }
    }

    private void RunYouTubeJob(UploadJob job)
    {
        try
        {
            string executable = ResolveYtDlpExecutable();
            if (Path.IsPathRooted(executable) && !File.Exists(executable))
                throw new FileNotFoundException("The configured yt-dlp executable was not found.", executable);
            SetJob(job, "downloading", 0.02f, "Starting yt-dlp…", string.Empty);
            RunYtDlp(job, executable);

            string expected = Path.Combine(job.stagingPath, "song.mp3");
            if (!File.Exists(expected))
            {
                string downloaded = Directory.GetFiles(job.stagingPath, "*.mp3", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (string.IsNullOrEmpty(downloaded))
                    throw new InvalidOperationException("yt-dlp did not produce song.mp3. Ensure ffmpeg is installed and visible to yt-dlp.");
                File.Move(downloaded, expected);
            }
            long fileSize = new FileInfo(expected).Length;
            if (fileSize <= 0 || fileSize > MaxUploadBytes)
                throw new InvalidDataException("Downloaded audio is empty or exceeds the " + maxUploadMegabytes + " MB limit.");
            if (!LooksLikeMp3(ReadFilePrefix(expected, 16)))
                throw new InvalidDataException("yt-dlp output is not a valid MP3.");

            if (!job.titleWasProvided && string.Equals(job.title, "YouTube Track", StringComparison.Ordinal))
                job.title = "Imported YouTube Track";
            RunUploadJob(job);
        }
        catch (Exception ex)
        {
            SafeDeleteStaging(job.stagingPath);
            SetJob(job, "failed", 1f, "YouTube import failed.", CleanProcessError(ex.Message));
            QueueLog("YouTube job " + job.jobId + " failed: " + ex.Message);
        }
    }

    private void RunYtDlp(UploadJob job, string executable)
    {
        System.Diagnostics.ProcessStartInfo startInfo = new()
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = job.stagingPath
        };
        startInfo.ArgumentList.Add("--no-playlist");
        startInfo.ArgumentList.Add("--newline");
        startInfo.ArgumentList.Add("--no-write-thumbnail");
        startInfo.ArgumentList.Add("--no-write-info-json");
        startInfo.ArgumentList.Add("--max-filesize");
        startInfo.ArgumentList.Add(Math.Clamp(maxUploadMegabytes, 1, 200).ToString(CultureInfo.InvariantCulture) + "M");
        startInfo.ArgumentList.Add("--extract-audio");
        startInfo.ArgumentList.Add("--audio-format");
        startInfo.ArgumentList.Add("mp3");
        startInfo.ArgumentList.Add("--audio-quality");
        startInfo.ArgumentList.Add("0");
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(Path.Combine(job.stagingPath, "song.%(ext)s"));
        startInfo.ArgumentList.Add("--print");
        startInfo.ArgumentList.Add("after_move:MDH_YTDLP_TITLE:%(title)s");
        startInfo.ArgumentList.Add("--print");
        startInfo.ArgumentList.Add("after_move:MDH_YTDLP_ARTIST:%(uploader)s");
        startInfo.ArgumentList.Add(job.sourceUrl);

        StringBuilder errors = new();
        using System.Diagnostics.Process process = new() { StartInfo = startInfo };
        process.OutputDataReceived += (_, args) =>
        {
            string line = args.Data;
            if (string.IsNullOrWhiteSpace(line)) return;
            if (line.StartsWith("MDH_YTDLP_TITLE:", StringComparison.Ordinal))
            {
                if (!job.titleWasProvided)
                    job.title = SanitizeDisplayText(line.Substring("MDH_YTDLP_TITLE:".Length), 80);
                return;
            }
            if (line.StartsWith("MDH_YTDLP_ARTIST:", StringComparison.Ordinal))
            {
                if (!job.artistWasProvided)
                    job.artist = SanitizeDisplayText(line.Substring("MDH_YTDLP_ARTIST:".Length), 80);
                return;
            }
            if (TryParseYtDlpProgress(line, out float downloadProgress))
                SetJob(job, "downloading", 0.02f + downloadProgress * 0.12f, "Downloading audio… " + Math.Round(downloadProgress * 100f) + "%", string.Empty);
            else
                QueueLog("yt-dlp: " + line);
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data)) return;
            if (TryParseYtDlpProgress(args.Data, out float downloadProgress))
            {
                SetJob(job, "downloading", 0.02f + downloadProgress * 0.12f, "Downloading audio… " + Math.Round(downloadProgress * 100f) + "%", string.Empty);
                return;
            }
            lock (errors)
                if (errors.Length < 16000) errors.AppendLine(args.Data);
        };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("yt-dlp could not be started.");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("yt-dlp could not be started. Install it or configure Yt Dlp Executable Path. " + ex.Message, ex);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        DateTime deadline = DateTime.UtcNow.AddMinutes(Math.Max(1, youtubeDownloadTimeoutMinutes));
        while (!process.WaitForExit(250))
        {
            if (DateTime.UtcNow <= deadline) continue;
            try { process.Kill(); } catch { }
            throw new TimeoutException("YouTube download exceeded the " + youtubeDownloadTimeoutMinutes + " minute timeout.");
        }
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            string stderr;
            lock (errors) stderr = errors.ToString();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr)
                ? "yt-dlp exited with code " + process.ExitCode + ". Ensure yt-dlp and ffmpeg are installed."
                : stderr);
        }
    }

    private void RunAnalyzer(UploadJob job, string python, string script, string input, string output, string difficulty, int difficultyIndex, int difficultyCount)
    {
        RhythmChartGenerationDefaults.AnalyzerOptions options = RhythmChartGenerationDefaults.GetDefaultAnalyzerOptions();
        string normalizedDifficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(difficulty);
        string allowedTypes = RhythmChartGenerationDefaults.GetAllowedTypesCsv(normalizedDifficulty);
        string demucsCache = Path.Combine(persistentRoot, "RhythmChartDemucsCache");
        System.Diagnostics.ProcessStartInfo startInfo = new()
        {
            FileName = python,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(script) ?? string.Empty
        };
        startInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
        startInfo.ArgumentList.Add("-u");
        startInfo.ArgumentList.Add(script);
        startInfo.ArgumentList.Add("--input");
        startInfo.ArgumentList.Add(input);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(output);
        startInfo.ArgumentList.Add("--difficulty");
        startInfo.ArgumentList.Add(normalizedDifficulty);
        startInfo.ArgumentList.Add("--seed");
        startInfo.ArgumentList.Add("1234");
        startInfo.ArgumentList.Add("--allowed-types");
        startInfo.ArgumentList.Add(allowedTypes);
        if (options.studioAccuracy)
        {
            startInfo.ArgumentList.Add("--beat-analysis-mode");
            startInfo.ArgumentList.Add("studio");
            startInfo.ArgumentList.Add("--tempo-search-mode");
            startInfo.ArgumentList.Add("studio");
            startInfo.ArgumentList.Add("--beat-tightness");
            startInfo.ArgumentList.Add(options.beatTightness.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--tempo-scan-step");
            startInfo.ArgumentList.Add(options.tempoScanStep.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--phase-scan-step");
            startInfo.ArgumentList.Add(options.phaseScanStep.ToString(CultureInfo.InvariantCulture));
        }
        if (options.useDemucs)
        {
            startInfo.ArgumentList.Add("--use-demucs");
            startInfo.ArgumentList.Add("--demucs-model");
            startInfo.ArgumentList.Add(options.demucsModel);
            startInfo.ArgumentList.Add("--demucs-cache-dir");
            startInfo.ArgumentList.Add(demucsCache);
        }

        string debugInfo = "difficulty=" + normalizedDifficulty +
                           "; allowedTypes=" + allowedTypes +
                           "; studioAccuracy=" + options.studioAccuracy +
                           "; demucs=" + options.useDemucs +
                           "; demucsModel=" + options.demucsModel;
        lock (job.sync)
            job.response.debugInfo = debugInfo;
        QueueLog("Analyzer settings: " + debugInfo);
        QueueLog("Analyzer arguments: " + FormatArgumentListForLog(startInfo));

        StringBuilder errors = new();
        using System.Diagnostics.Process process = new() { StartInfo = startInfo };
        process.OutputDataReceived += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data)) return;
            if (TryParseAnalyzerProgress(args.Data, out float localProgress, out string message))
            {
                float analysisProgress = (difficultyIndex + localProgress) / difficultyCount;
                float totalProgress = job.analysisStartProgress + analysisProgress * (1f - job.analysisStartProgress);
                SetJob(job, "analyzing", totalProgress, difficulty + ": " + message, string.Empty);
            }
            else
                QueueLog("Analyzer: " + args.Data);
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data)) return;
            lock (errors)
                if (errors.Length < 16000) errors.AppendLine(args.Data);
        };
        if (!process.Start())
            throw new InvalidOperationException("Python could not be started.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        DateTime deadline = DateTime.UtcNow.AddMinutes(Math.Max(1, generationTimeoutMinutes));
        while (!process.WaitForExit(250))
        {
            if (DateTime.UtcNow <= deadline) continue;
            try { process.Kill(); } catch { }
            throw new TimeoutException("Chart generation exceeded the " + generationTimeoutMinutes + " minute timeout.");
        }
        process.WaitForExit();
        if (process.ExitCode != 0 || !File.Exists(output))
        {
            string stderr;
            lock (errors) stderr = errors.ToString();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr)
                ? "analyze_song.py exited with code " + process.ExitCode + "."
                : stderr);
        }
    }

    private void SetJob(UploadJob job, string status, float progress, string message, string error)
    {
        lock (job.sync)
        {
            job.response.status = status;
            job.response.progress = Math.Clamp(progress, 0f, 1f);
            job.response.message = message ?? string.Empty;
            job.response.error = error ?? string.Empty;
            job.response.ok = !string.Equals(status, "failed", StringComparison.Ordinal);
        }
    }

    private string ResolveAnalyzerScript()
    {
        if (!string.IsNullOrWhiteSpace(analyzerScriptPath) && Path.IsPathRooted(analyzerScriptPath))
            return Path.GetFullPath(analyzerScriptPath);
        if (File.Exists(defaultAnalyzerScript)) return defaultAnalyzerScript;
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Tools", "analyze_song.py"));
    }

    private string ResolvePythonExecutable()
    {
        if (!string.IsNullOrWhiteSpace(pythonExecutable))
            return pythonExecutable.Trim();
        foreach (string candidate in new[]
                 {
                     Path.Combine(projectRoot, ".venv", "Scripts", "python.exe"),
                     Path.Combine(projectRoot, ".venv", "bin", "python")
                 })
            if (File.Exists(candidate)) return candidate;
        return "python";
    }

    private static bool TryParseAnalyzerProgress(string line, out float value, out string message)
    {
        value = 0f;
        message = string.Empty;
        if (!line.StartsWith("MDH_PROGRESS:", StringComparison.Ordinal)) return false;
        string[] parts = line.Split(new[] { ':' }, 3);
        if (parts.Length < 3 || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
        value = Math.Clamp(value, 0f, 1f);
        message = parts[2].Trim();
        return true;
    }

    private static string FormatArgumentListForLog(System.Diagnostics.ProcessStartInfo startInfo)
    {
        IEnumerable<string> parts = new[] { startInfo.FileName }.Concat(startInfo.ArgumentList);
        return string.Join(" ", parts.Select(QuoteArgumentForLog));
    }

    private static string QuoteArgumentForLog(string value)
    {
        string safe = value ?? string.Empty;
        return safe.Length > 0 && safe.All(c => !char.IsWhiteSpace(c) && c != '"')
            ? safe
            : "\"" + safe.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private string BuildSafeTrackId(string title)
    {
        StringBuilder slug = new();
        foreach (char character in title.ToLowerInvariant())
        {
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(character);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
            if (slug.Length >= 32) break;
        }
        string prefix = slug.ToString().Trim('-');
        if (string.IsNullOrEmpty(prefix)) prefix = "track";
        string id;
        do id = prefix + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
        while (Directory.Exists(Path.Combine(userTracksRoot, id)));
        return id;
    }

    private static string SanitizeFileName(string value)
    {
        string name = Path.GetFileName(value ?? string.Empty);
        StringBuilder safe = new();
        foreach (char c in name)
            if (char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') safe.Append(c);
        string result = safe.ToString().Trim();
        return result.Length > 120 ? result[..120] : result;
    }

    private static string SanitizeDisplayText(string value, int maxLength)
    {
        string cleaned = new((value ?? string.Empty).Where(c => !char.IsControl(c) && c != '<' && c != '>').ToArray());
        cleaned = cleaned.Trim();
        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }

    private static bool LooksLikeMp3(byte[] data)
    {
        if (data == null || data.Length < 3) return false;
        if (data[0] == (byte)'I' && data[1] == (byte)'D' && data[2] == (byte)'3') return true;
        return data[0] == 0xff && (data[1] & 0xe0) == 0xe0;
    }

    private static string CleanProcessError(string value)
    {
        string cleaned = SanitizeDisplayText(value, 1200);
        return string.IsNullOrWhiteSpace(cleaned) ? "Unknown analyzer error." : cleaned;
    }

    private void SafeDeleteStaging(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            string stagingRoot = Path.GetFullPath(Path.Combine(userTracksRoot, "_staging")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(path);
            if (target.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(target))
                Directory.Delete(target, true);
        }
        catch (Exception ex) { QueueLog("Could not clean upload staging folder: " + ex.Message); }
    }

    private List<CompanionScoreRecord> BuildScores(string username)
    {
        List<CompanionScoreRecord> results = new();
        CompanionRuntimeSnapshot current = GetSnapshot();
        foreach (CompanionTrackInfo track in current?.tracks ?? new List<CompanionTrackInfo>())
        {
            if (track?.leaderboards == null)
                continue;
            foreach (CompanionDifficultyLeaderboard leaderboard in track.leaderboards)
            {
                foreach (CompanionLeaderboardEntry entry in leaderboard.entries.Where(x =>
                             string.Equals(x.username, username, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add(new CompanionScoreRecord
                    {
                        id = entry.runId,
                        trackId = track.id,
                        trackTitle = track.title,
                        difficulty = leaderboard.difficulty,
                        score = entry.score,
                        rankPosition = entry.position,
                        timestampUtc = entry.timestampUtc,
                        isGlobalRecord = entry.position == 1,
                        isLeaderboardScore = true
                    });
                }
            }
        }
        return results.OrderBy(x => x.trackTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.rankPosition).ToList();
    }

    private List<CompanionUploadRecord> BuildUploads(string deviceId, string username)
    {
        List<CompanionUploadRecord> uploads = new();
        if (!Directory.Exists(userTracksRoot))
            return uploads;

        try
        {
            foreach (string folder in Directory.GetDirectories(userTracksRoot))
            {
                string audio = FindFile(folder, "song.mp3");
                string metadataPath = FindFile(folder, "metadata.json");
                bool hasChart = new[] { "easy", "medium", "hard" }
                    .Any(x => !string.IsNullOrEmpty(FindFile(folder, "chart_" + x + ".json")));
                if (string.IsNullOrEmpty(audio) || string.IsNullOrEmpty(metadataPath) || !hasChart)
                    continue;

                UserTrackUploadMetadata metadata;
                try { metadata = JsonUtility.FromJson<UserTrackUploadMetadata>(File.ReadAllText(metadataPath)); }
                catch { continue; }
                if (metadata == null)
                    continue;
                bool ownedByDevice = !string.IsNullOrWhiteSpace(metadata.uploaderDeviceId) &&
                                     string.Equals(metadata.uploaderDeviceId, deviceId, StringComparison.Ordinal);
                bool ownedByName = !string.IsNullOrWhiteSpace(metadata.uploaderUsername) &&
                                   string.Equals(metadata.uploaderUsername, username, StringComparison.OrdinalIgnoreCase);
                if (!ownedByDevice && !ownedByName)
                    continue;

                string[] discoveredDifficulties = new[] { "easy", "medium", "hard" }
                    .Where(x => !string.IsNullOrEmpty(FindFile(folder, "chart_" + x + ".json"))).ToArray();
                string uploadId = string.IsNullOrWhiteSpace(metadata.id) ? Path.GetFileName(folder) : metadata.id.Trim();
                string trackId = "user:" + uploadId;
                CompanionTrackStatsRecord stats = GetTrackStats(trackId);
                uploads.Add(new CompanionUploadRecord
                {
                    id = trackId,
                    title = string.IsNullOrWhiteSpace(metadata.title) ? Path.GetFileName(folder) : metadata.title.Trim(),
                    artist = metadata.artist?.Trim() ?? string.Empty,
                    sourceType = metadata.sourceType?.Trim() ?? string.Empty,
                    availableDifficulties = metadata.availableDifficulties != null && metadata.availableDifficulties.Length > 0
                        ? metadata.availableDifficulties
                        : discoveredDifficulties,
                    duration = Math.Max(0f, metadata.duration),
                    dateAdded = metadata.dateAdded?.Trim() ?? string.Empty,
                    sourceUrl = metadata.sourceUrl?.Trim() ?? string.Empty,
                    plays = stats?.totalTimesPlayed ?? 0,
                    likes = stats?.likesTotal ?? 0,
                    generationStatus = "ready",
                    audioAvailable = IsKnownAudioPath(audio),
                    chartAvailable = hasChart
                });
            }
        }
        catch (Exception ex)
        {
            QueueLog("Could not scan uploads: " + ex.Message);
        }
        return uploads.OrderByDescending(x => x.dateAdded, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private CompanionUserRecord GetRegisteredUser(string deviceId)
    {
        string normalized = NormalizeDeviceId(deviceId);
        if (string.IsNullOrEmpty(normalized))
            return null;
        lock (usersLock)
        {
            CompanionUserRecord user = userDatabase.users.FirstOrDefault(x =>
                string.Equals(x.deviceId, normalized, StringComparison.Ordinal));
            if (user == null)
                return null;
            user.lastSeen = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            return new CompanionUserRecord
            {
                profileId = user.profileId,
                deviceId = user.deviceId,
                isImportedUnbound = user.isImportedUnbound,
                username = user.username,
                firstSeen = user.firstSeen,
                lastSeen = user.lastSeen,
                avatarFile = user.avatarFile,
                selectedSkinId = user.selectedSkinId,
                selectedTitleId = user.selectedTitleId,
                featuredAchievementId = user.featuredAchievementId,
                unlockedTitleIds = user.unlockedTitleIds != null ? new List<string>(user.unlockedTitleIds) : new List<string>(),
                unlockedAchievementIds = user.unlockedAchievementIds != null ? new List<string>(user.unlockedAchievementIds) : new List<string>(),
                createdAt = user.createdAt,
                updatedAt = user.updatedAt
            };
        }
    }

    private void LoadUsers()
    {
        lock (usersLock)
        {
            try
            {
                if (File.Exists(usersPath))
                    userDatabase = JsonUtility.FromJson<CompanionUserDatabase>(File.ReadAllText(usersPath)) ?? new CompanionUserDatabase();
            }
            catch (Exception ex)
            {
                userDatabase = new CompanionUserDatabase();
                Debug.LogWarning("Could not load CompanionUsers.json: " + ex.Message, this);
            }
            userDatabase.users ??= new List<CompanionUserRecord>();
            userDatabase.users.RemoveAll(x => x == null);
            bool migratedPortableIds = false;
            HashSet<string> assignedPortableIds = new(StringComparer.Ordinal);
            foreach (CompanionUserRecord user in userDatabase.users)
            {
                string normalizedProfileId = NormalizePortableProfileId(user.profileId);
                if (string.IsNullOrEmpty(normalizedProfileId) || !assignedPortableIds.Add(normalizedProfileId))
                {
                    do normalizedProfileId = CreatePortableProfileId();
                    while (!assignedPortableIds.Add(normalizedProfileId));
                    migratedPortableIds = true;
                }
                if (!string.Equals(user.profileId, normalizedProfileId, StringComparison.Ordinal))
                {
                    user.profileId = normalizedProfileId;
                    migratedPortableIds = true;
                }
                user.createdAt = string.IsNullOrWhiteSpace(user.createdAt) ? user.firstSeen : user.createdAt;
                user.updatedAt = string.IsNullOrWhiteSpace(user.updatedAt) ? user.lastSeen : user.updatedAt;
                user.unlockedTitleIds ??= new List<string>();
                user.unlockedAchievementIds ??= new List<string>();
            }
            if (migratedPortableIds)
            {
                SaveUsersLocked();
                QueueLog("Assigned stable portable profile IDs to existing profiles.");
            }
        }
    }

    private void SaveUsersLocked()
    {
        try
        {
            Directory.CreateDirectory(companionProfilesRoot);
            string temporary = usersPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(userDatabase, true));
            CommitTemporaryFile(temporary, usersPath);
        }
        catch (Exception ex)
        {
            QueueLog("Could not save CompanionUsers.json: " + ex.Message);
        }
    }

    private void LoadTrackStats()
    {
        lock (statsLock)
        {
            try
            {
                if (File.Exists(trackStatsPath))
                    trackStatsDatabase = JsonUtility.FromJson<CompanionTrackStatsDatabase>(File.ReadAllText(trackStatsPath)) ?? new CompanionTrackStatsDatabase();
            }
            catch (Exception ex)
            {
                trackStatsDatabase = new CompanionTrackStatsDatabase();
                Debug.LogWarning("Could not load TrackStats.json: " + ex.Message, this);
            }
            trackStatsDatabase.tracks ??= new List<CompanionTrackStatsRecord>();
            trackStatsDatabase.tracks.RemoveAll(x => x == null);
            foreach (CompanionTrackStatsRecord stats in trackStatsDatabase.tracks)
            {
                stats.timesPlayedByDifficulty ??= new List<CompanionDifficultyPlayCount>();
                stats.likedByDeviceIds ??= new List<string>();
                stats.likedByUsernames ??= new List<string>();
                stats.likedByProfileIds ??= new List<string>();
                int knownUniqueLikes = stats.likedByUsernames.Count > 0
                    ? stats.likedByUsernames.Distinct(StringComparer.OrdinalIgnoreCase).Count()
                    : stats.likedByDeviceIds.Distinct(StringComparer.Ordinal).Count();
                stats.likesTotal = Math.Max(stats.likesTotal, knownUniqueLikes);
            }
        }
    }

    private CompanionTrackStatsRecord GetOrCreateTrackStatsLocked(string trackId)
    {
        CompanionTrackStatsRecord stats = trackStatsDatabase.tracks.FirstOrDefault(x =>
            string.Equals(x.trackId, trackId, StringComparison.OrdinalIgnoreCase));
        if (stats != null) return stats;
        stats = new CompanionTrackStatsRecord { trackId = trackId };
        trackStatsDatabase.tracks.Add(stats);
        return stats;
    }

    private void SaveTrackStatsLocked()
    {
        try
        {
            Directory.CreateDirectory(persistentRoot);
            string temporary = trackStatsPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(trackStatsDatabase, true));
            CommitTemporaryFile(temporary, trackStatsPath);
        }
        catch (Exception ex) { QueueLog("Could not save TrackStats.json: " + ex.Message); }
    }

    private static void CommitTemporaryFile(string temporaryPath, string targetPath)
    {
        if (!File.Exists(targetPath))
        {
            File.Move(temporaryPath, targetPath);
            return;
        }

        try
        {
            File.Replace(temporaryPath, targetPath, null);
        }
        catch (PlatformNotSupportedException)
        {
            File.Copy(temporaryPath, targetPath, true);
            File.Delete(temporaryPath);
        }
        catch (IOException)
        {
            File.Copy(temporaryPath, targetPath, true);
            File.Delete(temporaryPath);
        }
    }

    private static CompanionTrackStatsRecord CopyTrackStats(CompanionTrackStatsRecord source, string trackId)
    {
        if (source == null) return new CompanionTrackStatsRecord { trackId = trackId ?? string.Empty };
        return new CompanionTrackStatsRecord
        {
            trackId = source.trackId,
            totalTimesPlayed = source.totalTimesPlayed,
            timesPlayedByDifficulty = source.timesPlayedByDifficulty?.Select(x => new CompanionDifficultyPlayCount
            {
                difficulty = x.difficulty,
                count = x.count
            }).ToList() ?? new List<CompanionDifficultyPlayCount>(),
            likesTotal = source.likesTotal,
            likedByDeviceIds = source.likedByDeviceIds?.ToList() ?? new List<string>(),
            likedByUsernames = source.likedByUsernames?.ToList() ?? new List<string>(),
            likedByProfileIds = source.likedByProfileIds?.ToList() ?? new List<string>(),
            lastPlayedAt = source.lastPlayedAt,
            weeklyChallengeCount = source.weeklyChallengeCount,
            featuredCount = source.featuredCount
        };
    }

    private static string FindFile(string folder, string name)
    {
        try
        {
            return Directory.GetFiles(folder).FirstOrDefault(x =>
                string.Equals(Path.GetFileName(x), name, StringComparison.OrdinalIgnoreCase));
        }
        catch { return null; }
    }

    private string ResolveYtDlpExecutable()
    {
        return string.IsNullOrWhiteSpace(ytDlpExecutablePath) ? "yt-dlp" : ytDlpExecutablePath.Trim();
    }

    private static bool TryNormalizeYouTubeUrl(string value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048 ||
            !Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
            return false;
        string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        bool youtube = host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal) || host == "youtu.be";
        if (!youtube) return false;
        normalized = uri.AbsoluteUri;
        return true;
    }

    private static bool TryParseYtDlpProgress(string line, out float progress)
    {
        progress = 0f;
        int percent = line.IndexOf('%');
        if (percent < 0) return false;
        int start = percent - 1;
        while (start >= 0 && (char.IsDigit(line[start]) || line[start] == '.')) start--;
        string number = line.Substring(start + 1, percent - start - 1);
        if (!float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)) return false;
        progress = Math.Clamp(value / 100f, 0f, 1f);
        return true;
    }

    private static byte[] ReadFilePrefix(string path, int count)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] data = new byte[Math.Max(3, count)];
        int read = stream.Read(data, 0, data.Length);
        if (read == data.Length) return data;
        byte[] trimmed = new byte[read];
        Buffer.BlockCopy(data, 0, trimmed, 0, read);
        return trimmed;
    }

    private static string NormalizeUsername(string value)
    {
        string username = value?.Trim().ToUpperInvariant() ?? string.Empty;
        return username.Length == 5 && username.All(x => x is >= 'A' and <= 'Z' or >= '0' and <= '9')
            ? username
            : string.Empty;
    }

    private static string NormalizeDeviceId(string value)
    {
        string id = value?.Trim() ?? string.Empty;
        return id.Length is >= 8 and <= 64 && id.All(x =>
            x is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')
            ? id
            : string.Empty;
    }

    private static string NormalizeDifficulty(string value)
    {
        string difficulty = value?.Trim().ToLowerInvariant() ?? string.Empty;
        return difficulty is "easy" or "medium" or "hard" ? difficulty : string.Empty;
    }

    private static string ErrorJson(string error, out int statusCode, int code)
    {
        statusCode = code;
        return JsonUtility.ToJson(new CompanionErrorResponse { success = false, error = error });
    }

    private static string FindLanAddress()
    {
        try
        {
            foreach (IPAddress address in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                if (address.AddressFamily == AddressFamily.InterNetwork && IsPrivateAddress(address) && !IPAddress.IsLoopback(address))
                    return address.ToString();
        }
        catch { }
        return "127.0.0.1";
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
            return true;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return bytes[0] == 10 || bytes[0] == 127 ||
                   bytes[0] == 192 && bytes[1] == 168 ||
                   bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
                   bytes[0] == 169 && bytes[1] == 254;
        return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || (bytes.Length > 0 && (bytes[0] & 0xfe) == 0xfc);
    }

    [Serializable]
    private sealed class UserTrackUploadMetadata
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public string artist = string.Empty;
        public string sourceType = string.Empty;
        public string sourceUrl = string.Empty;
        public string sourcePlatform = string.Empty;
        public string originalSource = string.Empty;
        public string originalTrackId = string.Empty;
        public string[] tags = Array.Empty<string>();
        public string originalFileName = string.Empty;
        public string audioFile = "song.mp3";
        public string[] availableDifficulties = Array.Empty<string>();
        public float duration = -1f;
        public string dateAdded = string.Empty;
        public string uploaderDeviceId = string.Empty;
        public string uploaderUsername = string.Empty;
        public string generationStatus = string.Empty;
        public string generationError = string.Empty;
        public bool allowCompanionDownload = true;
        public bool overrideCompanionDownload;
    }

    private sealed class UploadJob
    {
        public readonly object sync = new();
        public string jobId;
        public string trackId;
        public string deviceId;
        public string username;
        public string title;
        public string artist;
        public string originalFileName;
        public string sourceType;
        public string sourceUrl;
        public string sourcePlatform;
        public string requestedDifficulty;
        public string stagingPath;
        public bool titleWasProvided;
        public bool artistWasProvided;
        public float analysisStartProgress;
        public DateTime createdUtc;
        public CompanionUploadJobResponse response;
    }

    private sealed class MultipartFile
    {
        public string fieldName = string.Empty;
        public string fileName = string.Empty;
        public string contentType = string.Empty;
        public byte[] data = Array.Empty<byte>();
    }

    private sealed class LocalCompanionHttpServer : IDisposable
    {
        private const int HeaderAllowanceBytes = 128 * 1024;
        private readonly CompanionServerManager owner;
        private readonly int port;
        private readonly string webRoot;
        private readonly CancellationTokenSource cancellation = new();
        private TcpListener listener;
        private Task acceptLoop;

        public bool IsRunning { get; private set; }

        public LocalCompanionHttpServer(CompanionServerManager owner, int port, string webRoot)
        {
            this.owner = owner;
            this.port = Mathf.Clamp(port, 1024, 65535);
            this.webRoot = webRoot;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start(24);
            IsRunning = true;
            acceptLoop = Task.Run(AcceptLoop);
        }

        private async Task AcceptLoop()
        {
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    TcpClient client = await listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleClient(client));
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) when (cancellation.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    owner.QueueLog("Accept failed: " + ex.Message);
                }
            }
        }

        private async Task HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    if (client.Client.RemoteEndPoint is IPEndPoint remote && !IsPrivateAddress(remote.Address))
                    {
                        await WriteResponse(client.GetStream(), 403, "application/json", "{\"success\":false,\"error\":\"Local network access only.\"}");
                        return;
                    }

                    NetworkStream stream = client.GetStream();
                    HttpRequest request;
                    try { request = await ReadRequest(stream); }
                    catch (RequestTooLargeException)
                    {
                        await WriteResponse(stream, 413, "application/json", "{\"success\":false,\"error\":\"Upload exceeds the configured size limit.\"}");
                        return;
                    }
                    if (request == null)
                    {
                        await WriteResponse(stream, 400, "application/json", "{\"success\":false,\"error\":\"Invalid request.\"}");
                        return;
                    }

                    if (request.method == "GET" && request.path == "/api/events")
                    {
                        await ServeEvents(stream, request.Query("deviceId"));
                        return;
                    }

                    try
                    {
                        await Route(stream, request);
                    }
                    catch (Exception ex)
                    {
                        owner.QueueLog("Request failed: " + ex.Message);
                        try
                        {
                            await WriteResponse(stream, 500, "application/json",
                                "{\"success\":false,\"error\":\"The Companion server could not complete this request.\"}");
                        }
                        catch (IOException) { }
                        catch (ObjectDisposedException) { }
                    }
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (Exception ex) { owner.QueueLog("Request failed before routing: " + ex.Message); }
            }
        }

        private async Task Route(NetworkStream stream, HttpRequest request)
        {
            int status = 200;
            string json;
            if (request.method == "GET" && request.path == "/api/state")
                await WriteResponse(stream, 200, "application/json", owner.GetStateJsonForDevice(request.Query("deviceId")));
            else if (request.method == "GET" && request.path == "/api/current-track-context")
                await WriteResponse(stream, 200, "application/json", owner.GetCurrentTrackContext(request.Query("deviceId")));
            else if (request.method == "GET" && request.path == "/api/capabilities")
                await WriteResponse(stream, 200, "application/json", owner.GetCapabilities());
            else if (request.method == "GET" && request.path == "/api/settings/data-tools/export-info")
            {
                json = owner.GetDataExportInfo(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/settings/data-tools/export")
                await ServeDataExport(stream, request);
            else if (request.method == "POST" && request.path == "/api/settings/data-tools/import-preview")
            {
                if (!TryParseMultipartFiles(request, out Dictionary<string, string> fields,
                        out List<MultipartFile> files, out string parseError) ||
                    files.Count != 1)
                    await WriteResponse(stream, 400, "application/json",
                        JsonUtility.ToJson(new CompanionErrorResponse
                        {
                            success = false,
                            error = string.IsNullOrEmpty(parseError)
                                ? "Select exactly one DogbeatData ZIP."
                                : parseError
                        }));
                else
                {
                    json = owner.PreviewDataImport(fields, files[0].data, files[0].fileName, out status);
                    await WriteResponse(stream, status, "application/json", json);
                }
            }
            else if (request.method == "POST" && request.path == "/api/settings/data-tools/import-confirm")
            {
                json = owner.ConfirmDataImport(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/admin/login")
            {
                json = owner.AdminLogin(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.path.StartsWith("/api/admin/", StringComparison.OrdinalIgnoreCase))
            {
                string token = request.Header("X-Admin-Token");
                if (!owner.ValidateAdminToken(token, out string adminUsername))
                    await WriteResponse(stream, 401, "application/json", "{\"success\":false,\"error\":\"Admin session is missing or expired.\"}");
                else if (request.method == "POST" && request.path == "/api/admin/logout")
                {
                    json = owner.AdminLogout(token, out status);
                    await WriteResponse(stream, status, "application/json", json);
                }
                else
                {
                    json = owner.HandleAdminRequest(request.method, request.path, request.body, request.Query, adminUsername, out status);
                    await WriteResponse(stream, status, "application/json", json);
                }
            }
            else if (request.method == "GET" && request.path == "/api/profile")
            {
                json = owner.GetProfile(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/summary")
            {
                json = owner.GetProfileSummary(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/public")
            {
                json = owner.GetPublicProfile(request.Query("username"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profiles/search")
            {
                json = owner.SearchPublicProfiles(request.Query("q"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/public-avatar")
            {
                if (owner.TryGetPublicProfileAvatarPng(request.Query("username"), out byte[] avatar))
                    await WriteResponse(stream, 200, "image/png", avatar, "public, max-age=300");
                else
                    await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Avatar not found.");
            }
            else if (request.method == "GET" && request.path == "/api/score/public")
            {
                json = owner.GetPublicScore(request.Query("id"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/score/animation-frame")
            {
                if (owner.TryGetPublicScoreAnimationFrame(request.Query("id"), request.Query("state"), request.Query("index"), out byte[] frame))
                    await WriteResponse(stream, 200, "image/png", frame, "public, max-age=300");
                else
                    await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Score animation frame not found.");
            }
            else if (request.method == "GET" && request.path == "/api/profile/scores")
            {
                json = owner.GetProfileScores(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/uploads")
            {
                json = owner.GetProfileUploads(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/achievements")
            {
                json = owner.GetProfileAchievements(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/profile/featured-achievement")
            {
                json = owner.SelectFeaturedAchievement(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/titles")
            {
                json = owner.GetProfileTitles(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/profile/title")
            {
                json = owner.SelectProfileTitle(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/animations")
            {
                json = owner.GetProfileAnimations(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/profile/avatar")
            {
                if (owner.TryGetProfileAvatarPng(request.Query("deviceId"), out byte[] avatar))
                    await WriteResponse(stream, 200, "image/png", avatar, "private, max-age=300");
                else
                    await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Avatar not found.");
            }
            else if (request.method == "GET" && request.path == "/api/profile/icon")
            {
                if (owner.TryGetProfileIcon(request.Query("kind"), request.Query("id"), out byte[] icon))
                    await WriteResponse(stream, 200, "image/png", icon, "public, max-age=86400");
                else
                    await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Profile icon not found.");
            }
            else if (request.method == "POST" && request.path == "/api/profile/avatar")
            {
                if (!TryParseMultipartFiles(request, out Dictionary<string, string> fields, out List<MultipartFile> files, out string parseError))
                    await WriteResponse(stream, 400, "application/json", JsonUtility.ToJson(new CompanionErrorResponse { success = false, error = parseError }));
                else
                {
                    json = owner.AcceptAvatarUpload(fields, files, out status);
                    await WriteResponse(stream, status, "application/json", json);
                }
            }
            else if (request.method == "GET" && request.path == "/api/animation-catalog")
                await WriteResponse(stream, 200, "application/json", owner.GetAnimationCatalog(request.Query("deviceId")));
            else if (request.method == "GET" && request.path == "/api/animation-states")
                await WriteResponse(stream, 200, "application/json", owner.GetAnimationStates());
            else if (request.method == "GET" && request.path == "/api/animation-frame")
            {
                if (owner.TryGetAnimationFrame(request.Query("deviceId"), request.Query("skinId"), request.Query("state"), request.Query("index"), out byte[] frame))
                    await WriteResponse(stream, 200, "image/png", frame, "private, max-age=86400");
                else
                    await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Animation frame not found.");
            }
            else if (request.method == "POST" && request.path == "/api/profile/skin/select")
            {
                json = owner.SelectProfileSkin(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/profile/skin/upload-state")
            {
                if (!TryParseMultipartFiles(request, out Dictionary<string, string> fields, out List<MultipartFile> files, out string parseError))
                    await WriteResponse(stream, 400, "application/json", JsonUtility.ToJson(new CompanionErrorResponse { success = false, error = parseError }));
                else
                {
                    json = owner.AcceptAnimationStateUpload(fields, files, out status);
                    await WriteResponse(stream, status, "application/json", json);
                }
            }
            else if (request.method == "POST" && request.path == "/api/register-user")
            {
                json = owner.RegisterUser(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/session/join")
            {
                json = owner.ClaimActivePlayer(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/session")
            {
                json = owner.GetSessionStatus(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/session/logout")
            {
                json = owner.LogoutActivePlayerFromPhone(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/me")
            {
                json = owner.GetMe(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/notifications")
            {
                json = owner.GetNotifications(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/notifications/read")
            {
                json = owner.MarkNotificationRead(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/notifications/read-all")
            {
                json = owner.MarkAllNotificationsRead(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/notifications/delete")
            {
                json = owner.DeleteNotification(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/notifications/delete-all")
            {
                json = owner.DeleteAllNotifications(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/notifications/settings")
            {
                json = owner.GetNotificationSettings(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/notifications/settings")
            {
                json = owner.SaveNotificationSettings(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/my-scores")
            {
                json = owner.GetMyScores(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/my-uploads")
            {
                json = owner.GetMyUploads(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/leaderboard")
            {
                json = owner.GetLeaderboard(request.Query("trackId"), request.Query("difficulty"), request.Query("deviceId"), request.Query("view"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/weekly")
            {
                json = owner.GetWeeklyChallenge(request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/weekly/leaderboard")
            {
                json = owner.GetWeeklyLeaderboard(request.Query("mode"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/weekly/select")
            {
                json = owner.SelectWeeklyChallenge(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/volume")
            {
                json = owner.SetVolume(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/audio")
                await ServeAudio(stream, request);
            else if (request.method == "GET" && request.path == "/api/track-download")
                await ServeTrackDownload(stream, request);
            else if (request.method == "GET" && request.path == "/api/tracks")
                await WriteResponse(stream, 200, "application/json", owner.GetTracks(false, request.Query("deviceId")));
            else if (request.method == "GET" && request.path == "/api/user-tracks")
                await WriteResponse(stream, 200, "application/json", owner.GetTracks(true, request.Query("deviceId")));
            else if (request.method == "GET" && request.path == "/api/track-info")
            {
                json = owner.GetTrackInfo(request.Query("trackId"), request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/track-like")
            {
                json = owner.LikeTrack(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/track-sort")
            {
                json = owner.SetTrackSort(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/upload")
            {
                if (!TryParseMultipart(request, out Dictionary<string, string> fields, out MultipartFile file, out string parseError))
                    await WriteResponse(stream, 400, "application/json", JsonUtility.ToJson(new CompanionErrorResponse { success = false, error = parseError }));
                else
                {
                    json = owner.AcceptUpload(fields, file, out status);
                    await WriteResponse(stream, status, "application/json", json);
                }
            }
            else if (request.method == "GET" && request.path == "/api/upload-status")
            {
                json = owner.GetUploadStatus(request.Query("jobId"), request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/upload-youtube")
            {
                json = owner.AcceptYouTubeImport(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && !request.path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
                await ServeStaticFile(stream, request.path);
            else
                await WriteResponse(stream, 404, "application/json", "{\"success\":false,\"error\":\"Not found.\"}");
        }

        private async Task ServeAudio(NetworkStream stream, HttpRequest request)
        {
            if (!owner.TryGetAudioPath(request.Query("trackId"), request.Query("deviceId"), out string path, out int status, out string error))
            {
                await WriteResponse(stream, status, "application/json", JsonUtility.ToJson(new CompanionErrorResponse { success = false, error = error }));
                return;
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();
            string contentType = extension switch
            {
                ".mp3" => "audio/mpeg",
                ".ogg" => "audio/ogg",
                ".wav" => "audio/wav",
                _ => "application/octet-stream"
            };
            long fileLength = new FileInfo(path).Length;
            long start = 0;
            long end = Math.Max(0, fileLength - 1);
            bool partial = TryParseRange(request.Header("Range"), fileLength, out long requestedStart, out long requestedEnd);
            if (partial)
            {
                start = requestedStart;
                end = requestedEnd;
            }
            long length = Math.Max(0, end - start + 1);
            int responseStatus = partial ? 206 : 200;
            string reason = partial ? "Partial Content" : "OK";
            StringBuilder headers = new();
            headers.Append("HTTP/1.1 ").Append(responseStatus).Append(' ').Append(reason).Append("\r\n");
            headers.Append("Content-Type: ").Append(contentType).Append("\r\n");
            headers.Append("Content-Length: ").Append(length).Append("\r\n");
            headers.Append("Accept-Ranges: bytes\r\n");
            if (partial)
                headers.Append("Content-Range: bytes ").Append(start).Append('-').Append(end).Append('/').Append(fileLength).Append("\r\n");
            headers.Append("Cache-Control: private, max-age=3600\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers.ToString());
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, cancellation.Token);

            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            file.Seek(start, SeekOrigin.Begin);
            byte[] buffer = new byte[64 * 1024];
            long remaining = length;
            while (remaining > 0 && !cancellation.IsCancellationRequested)
            {
                int read = await file.ReadAsync(buffer, 0, (int)Math.Min(buffer.Length, remaining), cancellation.Token);
                if (read <= 0) break;
                await stream.WriteAsync(buffer, 0, read, cancellation.Token);
                remaining -= read;
            }
            await stream.FlushAsync(cancellation.Token);
        }

        private async Task ServeTrackDownload(NetworkStream stream, HttpRequest request)
        {
            if (!owner.TryGetTrackDownload(request.Query("trackId"), out string path, out string name, out int status, out string error))
            {
                await WriteResponse(stream, status, "application/json", JsonUtility.ToJson(new CompanionErrorResponse { success = false, error = error }));
                return;
            }
            string extension = Path.GetExtension(path).ToLowerInvariant();
            string contentType = extension switch { ".mp3" => "audio/mpeg", ".ogg" => "audio/ogg", ".wav" => "audio/wav", _ => "application/octet-stream" };
            long length = new FileInfo(path).Length;
            string safeName = name.Replace("\"", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);
            string headers = "HTTP/1.1 200 OK\r\nContent-Type: " + contentType + "\r\nContent-Length: " + length.ToString(CultureInfo.InvariantCulture) +
                             "\r\nContent-Disposition: attachment; filename=\"" + safeName + "\"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, cancellation.Token);
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] buffer = new byte[64 * 1024];
            int read;
            while ((read = await file.ReadAsync(buffer, 0, buffer.Length, cancellation.Token)) > 0)
                await stream.WriteAsync(buffer, 0, read, cancellation.Token);
            await stream.FlushAsync(cancellation.Token);
        }

        private async Task ServeDataExport(NetworkStream stream, HttpRequest request)
        {
            if (!owner.TryCreateDataExport(request.body, out DataExportFile package, out string error, out int status))
            {
                await WriteResponse(stream, status, "application/json",
                    JsonUtility.ToJson(new CompanionErrorResponse { success = false, error = error }));
                return;
            }

            try
            {
                if (package == null || !File.Exists(package.path))
                {
                    await WriteResponse(stream, 500, "application/json",
                        "{\"success\":false,\"error\":\"The export package is unavailable.\"}");
                    return;
                }
                long length = new FileInfo(package.path).Length;
                string safeName = (package.filename ?? "DogbeatData.zip")
                    .Replace("\"", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);
                string headers = "HTTP/1.1 200 OK\r\nContent-Type: application/zip\r\nContent-Length: " +
                                 length.ToString(CultureInfo.InvariantCulture) +
                                 "\r\nContent-Disposition: attachment; filename=\"" + safeName +
                                 "\"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
                                 "X-Frame-Options: DENY\r\nConnection: close\r\n\r\n";
                byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                await stream.WriteAsync(headerBytes, 0, headerBytes.Length, cancellation.Token);
                using FileStream file = new(package.path, FileMode.Open, FileAccess.Read, FileShare.Read);
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = await file.ReadAsync(buffer, 0, buffer.Length, cancellation.Token)) > 0)
                    await stream.WriteAsync(buffer, 0, read, cancellation.Token);
                await stream.FlushAsync(cancellation.Token);
            }
            finally
            {
                owner.DeleteDataExportFile(package);
            }
        }

        private static bool TryParseRange(string value, long fileLength, out long start, out long end)
        {
            start = 0;
            end = Math.Max(0, fileLength - 1);
            if (fileLength <= 0 || string.IsNullOrWhiteSpace(value) || !value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                return false;
            string range = value.Substring(6).Split(',')[0].Trim();
            int dash = range.IndexOf('-');
            if (dash < 0 || !long.TryParse(range.Substring(0, dash), out start))
                return false;
            string endText = range.Substring(dash + 1);
            if (!string.IsNullOrEmpty(endText) && !long.TryParse(endText, out end))
                return false;
            start = Math.Clamp(start, 0, fileLength - 1);
            end = Math.Clamp(end, start, fileLength - 1);
            return true;
        }

        private async Task ServeEvents(NetworkStream stream, string deviceId)
        {
            string headers = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\nX-Content-Type-Options: nosniff\r\n\r\n";
            byte[] headerBytes = Encoding.UTF8.GetBytes(headers);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, cancellation.Token);
            string previous = null;
            while (!cancellation.IsCancellationRequested)
            {
                string current = owner.GetStateJsonForDevice(deviceId);
                if (!string.Equals(previous, current, StringComparison.Ordinal))
                {
                    byte[] payload = Encoding.UTF8.GetBytes("event: state\ndata: " + current + "\n\n");
                    await stream.WriteAsync(payload, 0, payload.Length, cancellation.Token);
                    await stream.FlushAsync(cancellation.Token);
                    previous = current;
                }
                await Task.Delay(400, cancellation.Token);
            }
        }

        private async Task ServeStaticFile(NetworkStream stream, string requestPath)
        {
            string relative = string.IsNullOrWhiteSpace(requestPath) || requestPath == "/"
                ? "index.html"
                : requestPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            string root = Path.GetFullPath(webRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path;
            try { path = Path.GetFullPath(Path.Combine(root, relative)); }
            catch
            {
                await WriteResponse(stream, 400, "text/plain; charset=utf-8", "Invalid static asset path.");
                return;
            }
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !TryGetStaticContentType(path, out string contentType))
            {
                await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Static asset not found.");
                return;
            }
            if (!File.Exists(path))
            {
                await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Companion web file missing.");
                return;
            }
            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch
            {
                await WriteResponse(stream, 500, "text/plain; charset=utf-8", "Could not read companion web file.");
                return;
            }
            await WriteResponse(stream, 200, contentType, data);
        }

        private static bool TryGetStaticContentType(string path, out string contentType)
        {
            contentType = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8",
                ".js" => "application/javascript; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".json" => "application/json; charset=utf-8",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".svg" => "image/svg+xml; charset=utf-8",
                ".ico" => "image/x-icon",
                _ => string.Empty
            };
            return !string.IsNullOrEmpty(contentType);
        }

        private async Task<HttpRequest> ReadRequest(NetworkStream stream)
        {
            byte[] data = new byte[owner.MaxRequestBytes + HeaderAllowanceBytes];
            int total = 0;
            int headerEnd = -1;
            while (total < data.Length && headerEnd < 0)
            {
                int read = await stream.ReadAsync(data, total, data.Length - total, cancellation.Token);
                if (read <= 0) return null;
                total += read;
                headerEnd = FindHeaderEnd(data, total);
            }
            if (headerEnd < 0) return null;

            string headerText = Encoding.ASCII.GetString(data, 0, headerEnd);
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            if (first.Length < 2) return null;
            int contentLength = 0;
            Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines.Skip(1))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string headerName = line.Substring(0, colon).Trim();
                string headerValue = line.Substring(colon + 1).Trim();
                headers[headerName] = headerValue;
                if (string.Equals(headerName, "Content-Length", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(headerValue, out contentLength);
            }
            int bodyStart = headerEnd + 4;
            if (contentLength < 0) return null;
            if (contentLength > owner.MaxRequestBytes + 64 * 1024 || bodyStart + contentLength > data.Length)
                throw new RequestTooLargeException();
            while (total < bodyStart + contentLength)
            {
                int read = await stream.ReadAsync(data, total, bodyStart + contentLength - total, cancellation.Token);
                if (read <= 0) return null;
                total += read;
            }

            string target = first[1];
            int queryAt = target.IndexOf('?');
            string path = Uri.UnescapeDataString(queryAt >= 0 ? target.Substring(0, queryAt) : target);
            string query = queryAt >= 0 ? target.Substring(queryAt + 1) : string.Empty;
            return new HttpRequest
            {
                method = first[0].ToUpperInvariant(),
                path = path,
                query = ParseQuery(query),
                headers = headers,
                body = contentLength > 0 && contentLength <= 1024 * 1024 ? Encoding.UTF8.GetString(data, bodyStart, contentLength) : string.Empty,
                bodyBytes = contentLength > 0 ? CopyBytes(data, bodyStart, contentLength) : Array.Empty<byte>()
            };
        }

        private static bool TryParseMultipart(HttpRequest request, out Dictionary<string, string> fields, out MultipartFile upload, out string error)
        {
            bool parsed = TryParseMultipartFiles(request, out fields, out List<MultipartFile> uploads, out error);
            upload = parsed && uploads.Count == 1 ? uploads[0] : null;
            if (parsed && uploads.Count != 1)
            {
                error = "Exactly one file must be uploaded.";
                return false;
            }
            return parsed;
        }

        private static bool TryParseMultipartFiles(HttpRequest request, out Dictionary<string, string> fields, out List<MultipartFile> uploads, out string error)
        {
            fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            uploads = new List<MultipartFile>();
            error = string.Empty;
            string contentType = request.Header("Content-Type");
            int boundaryAt = contentType.IndexOf("boundary=", StringComparison.OrdinalIgnoreCase);
            if (boundaryAt < 0)
            {
                error = "Expected multipart/form-data with a boundary.";
                return false;
            }
            string boundary = contentType.Substring(boundaryAt + 9).Trim().Trim('"');
            if (boundary.Length is < 1 or > 100 || boundary.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_'))
            {
                error = "Invalid multipart boundary.";
                return false;
            }

            byte[] body = request.bodyBytes ?? Array.Empty<byte>();
            byte[] marker = Encoding.ASCII.GetBytes("--" + boundary);
            byte[] nextMarker = Encoding.ASCII.GetBytes("\r\n--" + boundary);
            int position = IndexOf(body, marker, 0);
            while (position >= 0)
            {
                position += marker.Length;
                if (position + 1 < body.Length && body[position] == '-' && body[position + 1] == '-') break;
                if (position + 1 >= body.Length || body[position] != '\r' || body[position + 1] != '\n')
                {
                    error = "Malformed multipart upload.";
                    return false;
                }
                position += 2;
                int headerEnd = IndexOf(body, new byte[] { 13, 10, 13, 10 }, position);
                if (headerEnd < 0 || headerEnd - position > 16 * 1024)
                {
                    error = "Malformed multipart headers.";
                    return false;
                }
                string partHeaders = Encoding.UTF8.GetString(body, position, headerEnd - position);
                int dataStart = headerEnd + 4;
                int dataEnd = IndexOf(body, nextMarker, dataStart);
                if (dataEnd < 0)
                {
                    error = "Incomplete multipart upload.";
                    return false;
                }

                string disposition = partHeaders.Split(new[] { "\r\n" }, StringSplitOptions.None)
                    .FirstOrDefault(x => x.StartsWith("Content-Disposition:", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
                string name = ExtractDispositionValue(disposition, "name");
                string fileName = ExtractDispositionValue(disposition, "filename");
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    string partContentType = partHeaders.Split(new[] { "\r\n" }, StringSplitOptions.None)
                        .FirstOrDefault(x => x.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase));
                    uploads.Add(new MultipartFile
                    {
                        fieldName = name,
                        fileName = fileName,
                        contentType = partContentType?.Substring(partContentType.IndexOf(':') + 1).Trim() ?? string.Empty,
                        data = CopyBytes(body, dataStart, dataEnd - dataStart)
                    });
                }
                else if (!string.IsNullOrWhiteSpace(name))
                {
                    int length = dataEnd - dataStart;
                    if (length > 4096)
                    {
                        error = "Upload form field is too large.";
                        return false;
                    }
                    fields[name] = Encoding.UTF8.GetString(body, dataStart, length).Trim();
                }
                position = dataEnd + 2;
                if (IndexOf(body, marker, position) != position) break;
            }
            if (uploads.Count == 0)
            {
                error = "The file field is missing.";
                return false;
            }
            return true;
        }

        private static string ExtractDispositionValue(string disposition, string key)
        {
            string token = key + "=\"";
            int start = disposition.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (start < 0) return string.Empty;
            start += token.Length;
            int end = disposition.IndexOf('"', start);
            return end > start ? disposition.Substring(start, end - start) : string.Empty;
        }

        private static int IndexOf(byte[] data, byte[] pattern, int start)
        {
            if (data == null || pattern == null || pattern.Length == 0) return -1;
            for (int i = Math.Max(0, start); i <= data.Length - pattern.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < pattern.Length; j++)
                    if (data[i + j] != pattern[j]) { match = false; break; }
                if (match) return i;
            }
            return -1;
        }

        private static byte[] CopyBytes(byte[] source, int start, int length)
        {
            byte[] result = new byte[Math.Max(0, length)];
            if (length > 0) Buffer.BlockCopy(source, start, result, 0, length);
            return result;
        }

        private static int FindHeaderEnd(byte[] data, int length)
        {
            for (int i = 3; i < length; i++)
                if (data[i - 3] == 13 && data[i - 2] == 10 && data[i - 1] == 13 && data[i] == 10)
                    return i - 3;
            return -1;
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
            foreach (string pair in (query ?? string.Empty).Split('&'))
            {
                if (string.IsNullOrEmpty(pair)) continue;
                int equals = pair.IndexOf('=');
                string key = equals >= 0 ? pair.Substring(0, equals) : pair;
                string value = equals >= 0 ? pair.Substring(equals + 1) : string.Empty;
                key = Uri.UnescapeDataString(key.Replace('+', ' '));
                value = Uri.UnescapeDataString(value.Replace('+', ' '));
                result[key] = value;
            }
            return result;
        }

        private static Task WriteResponse(NetworkStream stream, int status, string contentType, string body)
        {
            return WriteResponse(stream, status, contentType, Encoding.UTF8.GetBytes(body ?? string.Empty));
        }

        private static async Task WriteResponse(NetworkStream stream, int status, string contentType, byte[] body, string cacheControl = "no-store")
        {
            string reason = status switch { 200 => "OK", 202 => "Accepted", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 409 => "Conflict", 410 => "Gone", 413 => "Payload Too Large", 500 => "Internal Server Error", 501 => "Not Implemented", 503 => "Service Unavailable", _ => "OK" };
            string headers = "HTTP/1.1 " + status + " " + reason + "\r\n" +
                             "Content-Type: " + contentType + "\r\n" +
                             "Content-Length: " + body.Length + "\r\n" +
                             "Cache-Control: " + cacheControl + "\r\n" +
                             "X-Content-Type-Options: nosniff\r\n" +
                             "X-Frame-Options: DENY\r\n" +
                             "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length);
            await stream.WriteAsync(body, 0, body.Length);
            await stream.FlushAsync();
        }

        public void Dispose()
        {
            IsRunning = false;
            cancellation.Cancel();
            try { listener?.Stop(); } catch { }
            listener = null;
        }

        private sealed class HttpRequest
        {
            public string method;
            public string path;
            public Dictionary<string, string> query;
            public Dictionary<string, string> headers;
            public string body;
            public byte[] bodyBytes;
            public string Query(string name) => query != null && query.TryGetValue(name, out string value) ? value : string.Empty;
            public string Header(string name) => headers != null && headers.TryGetValue(name, out string value) ? value : string.Empty;
        }

        private sealed class RequestTooLargeException : Exception { }
    }
}

/// <summary>Small local QR encoder for the short companion join URL (byte mode, error correction L, versions 1-6).</summary>
internal static class CompanionQrCode
{
    private static readonly int[] DataCodewords = { 0, 19, 34, 55, 80, 108, 136 };
    private static readonly int[] RawCodewords = { 0, 26, 44, 70, 100, 134, 172 };
    private static readonly int[] EccPerBlock = { 0, 7, 10, 15, 20, 26, 18 };
    private static readonly int[] BlockCount = { 0, 1, 1, 1, 1, 1, 2 };

    public static Texture2D CreateTexture(string text, int requestedSize)
    {
        bool[,] modules = Encode(text ?? string.Empty);
        int moduleCount = modules.GetLength(0);
        const int quiet = 4;
        int scale = Math.Max(1, requestedSize / (moduleCount + quiet * 2));
        int size = (moduleCount + quiet * 2) * scale;
        Texture2D texture = new(size, size, TextureFormat.RGBA32, false)
        {
            name = "Companion Join QR",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        Color32 black = new(0, 0, 0, 255);
        Color32 white = new(255, 255, 255, 255);
        Color32[] pixels = new Color32[size * size];
        Array.Fill(pixels, white);
        for (int y = 0; y < moduleCount; y++)
        for (int x = 0; x < moduleCount; x++)
        {
            if (!modules[x, y]) continue;
            int startX = (x + quiet) * scale;
            int startY = (moduleCount - 1 - y + quiet) * scale;
            for (int py = 0; py < scale; py++)
            for (int px = 0; px < scale; px++)
                pixels[(startY + py) * size + startX + px] = black;
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static bool[,] Encode(string text)
    {
        byte[] payload = Encoding.UTF8.GetBytes(text);
        int version = 1;
        for (; version <= 6; version++)
            if (4 + 8 + payload.Length * 8 <= DataCodewords[version] * 8) break;
        if (version > 6)
            throw new ArgumentException("Companion join URL is too long for the local QR encoder.");

        List<bool> bits = new();
        AppendBits(bits, 0x4, 4);
        AppendBits(bits, payload.Length, 8);
        foreach (byte value in payload) AppendBits(bits, value, 8);
        int capacityBits = DataCodewords[version] * 8;
        AppendBits(bits, 0, Math.Min(4, capacityBits - bits.Count));
        while ((bits.Count & 7) != 0) bits.Add(false);
        List<byte> data = new();
        for (int i = 0; i < bits.Count; i += 8)
        {
            int value = 0;
            for (int j = 0; j < 8; j++) value = value << 1 | (bits[i + j] ? 1 : 0);
            data.Add((byte)value);
        }
        for (int pad = 0; data.Count < DataCodewords[version]; pad++)
            data.Add((byte)(pad % 2 == 0 ? 0xEC : 0x11));

        byte[] codewords = AddErrorCorrection(data.ToArray(), version);
        int size = version * 4 + 17;
        bool[,] modules = new bool[size, size];
        bool[,] function = new bool[size, size];
        DrawFunctionPatterns(modules, function, version);
        DrawCodewords(modules, function, codewords);
        ApplyMaskZero(modules, function);
        DrawFormatBits(modules, function, false);
        return modules;
    }

    private static void AppendBits(List<bool> bits, int value, int length)
    {
        for (int i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
    }

    private static byte[] AddErrorCorrection(byte[] data, int version)
    {
        int blocks = BlockCount[version];
        int eccLength = EccPerBlock[version];
        int raw = RawCodewords[version];
        int shortBlockLength = raw / blocks;
        int shortBlockCount = blocks - raw % blocks;
        int shortDataLength = shortBlockLength - eccLength;
        byte[] divisor = ReedSolomonDivisor(eccLength);
        List<byte[]> dataBlocks = new();
        List<byte[]> eccBlocks = new();
        int offset = 0;
        for (int block = 0; block < blocks; block++)
        {
            int length = shortDataLength + (block < shortBlockCount ? 0 : 1);
            byte[] part = new byte[length];
            Buffer.BlockCopy(data, offset, part, 0, length);
            offset += length;
            dataBlocks.Add(part);
            eccBlocks.Add(ReedSolomonRemainder(part, divisor));
        }
        List<byte> result = new(raw);
        int maxDataLength = dataBlocks.Max(x => x.Length);
        for (int i = 0; i < maxDataLength; i++)
            foreach (byte[] block in dataBlocks)
                if (i < block.Length) result.Add(block[i]);
        for (int i = 0; i < eccLength; i++)
            foreach (byte[] block in eccBlocks) result.Add(block[i]);
        return result.ToArray();
    }

    private static byte[] ReedSolomonDivisor(int degree)
    {
        byte[] result = new byte[degree];
        result[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < result.Length; j++)
            {
                result[j] = Multiply(result[j], (byte)root);
                if (j + 1 < result.Length) result[j] ^= result[j + 1];
            }
            root = Multiply((byte)root, 0x02);
        }
        return result;
    }

    private static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        byte[] result = new byte[divisor.Length];
        foreach (byte value in data)
        {
            byte factor = (byte)(value ^ result[0]);
            for (int i = 0; i < result.Length - 1; i++) result[i] = result[i + 1];
            result[^1] = 0;
            for (int i = 0; i < result.Length; i++) result[i] ^= Multiply(divisor[i], factor);
        }
        return result;
    }

    private static byte Multiply(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = z << 1 ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private static void DrawFunctionPatterns(bool[,] modules, bool[,] function, int version)
    {
        int size = modules.GetLength(0);
        for (int i = 0; i < size; i++)
        {
            SetFunction(modules, function, 6, i, i % 2 == 0);
            SetFunction(modules, function, i, 6, i % 2 == 0);
        }
        DrawFinder(modules, function, 3, 3);
        DrawFinder(modules, function, size - 4, 3);
        DrawFinder(modules, function, 3, size - 4);
        if (version > 1)
        {
            int end = size - 7;
            foreach (int x in new[] { 6, end })
            foreach (int y in new[] { 6, end })
                if (!function[x, y]) DrawAlignment(modules, function, x, y);
        }
        DrawFormatBits(modules, function, true);
    }

    private static void DrawFinder(bool[,] modules, bool[,] function, int centerX, int centerY)
    {
        for (int dy = -4; dy <= 4; dy++)
        for (int dx = -4; dx <= 4; dx++)
        {
            int x = centerX + dx, y = centerY + dy;
            if (x < 0 || y < 0 || x >= modules.GetLength(0) || y >= modules.GetLength(1)) continue;
            int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
            SetFunction(modules, function, x, y, distance != 2 && distance != 4);
        }
    }

    private static void DrawAlignment(bool[,] modules, bool[,] function, int centerX, int centerY)
    {
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
            SetFunction(modules, function, centerX + dx, centerY + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
    }

    private static void DrawFormatBits(bool[,] modules, bool[,] function, bool markFunction)
    {
        const int errorCorrectionLow = 1;
        const int mask = 0;
        int data = errorCorrectionLow << 3 | mask;
        int remainder = data;
        for (int i = 0; i < 10; i++) remainder = remainder << 1 ^ ((remainder >> 9) * 0x537);
        int bits = (data << 10 | remainder) ^ 0x5412;
        int size = modules.GetLength(0);
        Action<int, int, bool> set = (x, y, value) =>
        {
            modules[x, y] = value;
            if (markFunction) function[x, y] = true;
        };
        for (int i = 0; i <= 5; i++) set(8, i, GetBit(bits, i));
        set(8, 7, GetBit(bits, 6));
        set(8, 8, GetBit(bits, 7));
        set(7, 8, GetBit(bits, 8));
        for (int i = 9; i < 15; i++) set(14 - i, 8, GetBit(bits, i));
        for (int i = 0; i < 8; i++) set(size - 1 - i, 8, GetBit(bits, i));
        for (int i = 8; i < 15; i++) set(8, size - 15 + i, GetBit(bits, i));
        set(8, size - 8, true);
    }

    private static bool GetBit(int value, int index) => ((value >> index) & 1) != 0;

    private static void DrawCodewords(bool[,] modules, bool[,] function, byte[] codewords)
    {
        int size = modules.GetLength(0), bitIndex = 0;
        bool upward = true;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right--;
            for (int vertical = 0; vertical < size; vertical++)
            {
                int y = upward ? size - 1 - vertical : vertical;
                for (int column = 0; column < 2; column++)
                {
                    int x = right - column;
                    if (function[x, y]) continue;
                    bool value = bitIndex < codewords.Length * 8 &&
                                 ((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                    modules[x, y] = value;
                    bitIndex++;
                }
            }
            upward = !upward;
        }
    }

    private static void ApplyMaskZero(bool[,] modules, bool[,] function)
    {
        int size = modules.GetLength(0);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            if (!function[x, y] && ((x + y) & 1) == 0) modules[x, y] = !modules[x, y];
    }

    private static void SetFunction(bool[,] modules, bool[,] function, int x, int y, bool value)
    {
        modules[x, y] = value;
        function[x, y] = true;
    }
}
