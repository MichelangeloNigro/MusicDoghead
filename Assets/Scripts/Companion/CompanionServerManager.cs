using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class CompanionServerManager : MonoBehaviour
{
    public static CompanionServerManager Instance { get; private set; }

    [Header("Companion Server")]
    [SerializeField] private bool enableCompanionServer = true;
    [SerializeField, Range(1024, 65535)] private int port = 8080;
    [SerializeField] private bool showDebugLogs = true;
    [Tooltip("Optional absolute web root. Leave empty to serve Assets/StreamingAssets/CompanionWeb.")]
    [SerializeField] private string webRootOverride = string.Empty;

    [Header("Companion Dog PNG Sequences")]
    [Tooltip("Folder containing alphabetically sortable sleeping PNG frames. Use StreamingAssets or persistentDataPath for builds; Assets folders are Editor-only.")]
    [SerializeField] private string sleepingDogFramesPath = string.Empty;
    [Tooltip("Folder containing alphabetically sortable running PNG frames. Use StreamingAssets or persistentDataPath for builds; Assets folders are Editor-only.")]
    [SerializeField] private string runningDogFramesPath = string.Empty;
    [Tooltip("Playback rate used by the phone webpage for both PNG sequences.")]
    [SerializeField, Range(1, 60)] private int dogAnimationFps = 10;
    [Tooltip("PNG filename search pattern inside each configured folder. The default accepts every PNG in the folder.")]
    [SerializeField] private string dogFrameFilePattern = "*.png";
    [Tooltip("When disabled, the companion webpage always uses its CSS placeholder dog.")]
    [SerializeField] private bool enableDogPngSequenceAnimation = true;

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
    private readonly ConcurrentQueue<Action> mainThreadActions = new();
    private readonly ConcurrentQueue<string> pendingLogs = new();
    private readonly ConcurrentDictionary<string, UploadJob> uploadJobs = new(StringComparer.Ordinal);
    private CompanionRuntimeSnapshot snapshot = new();
    private string stateJson = "{}";
    private CompanionUserDatabase userDatabase = new();
    private RhythmArcadeFlow flow;
    private LocalCompanionHttpServer server;
    private string persistentRoot;
    private string usersPath;
    private string userTracksRoot;
    private string projectRoot;
    private string defaultAnalyzerScript;
    private float nextSnapshotAt;
    private float nextJobCleanupAt;
    private string[] sleepingDogFrameFiles = Array.Empty<string>();
    private string[] runningDogFrameFiles = Array.Empty<string>();
    private string dogFrameCacheVersion = "0";

    public bool IsRunning => server != null && server.IsRunning;
    public string CompanionUrl => IsRunning ? "http://" + FindLanAddress() + ":" + Mathf.Clamp(port, 1024, 65535) : string.Empty;
    internal int MaxUploadBytes => Math.Clamp(maxUploadMegabytes, 1, 200) * 1024 * 1024;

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
        usersPath = Path.Combine(persistentRoot, "CompanionUsers.json");
        userTracksRoot = Path.Combine(persistentRoot, "UserTracks");
        projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        defaultAnalyzerScript = Path.Combine(projectRoot, "Tools", "analyze_song.py");
        RefreshDogAnimationFrames();
        LoadUsers();
    }

    private void OnEnable()
    {
        if (enableCompanionServer)
            StartServer();
    }

    private void Update()
    {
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

    internal CompanionRuntimeSnapshot GetSnapshot()
    {
        lock (snapshotLock)
            return snapshot;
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
                user = new CompanionUserRecord { deviceId = deviceId, firstSeen = now };
                userDatabase.users.Add(user);
            }
            user.username = username;
            user.lastSeen = now;
            SaveUsersLocked();
        }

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

    internal string GetTracks(bool userOnly)
    {
        CompanionRuntimeSnapshot current = GetSnapshot();
        CompanionTrackListResponse response = new();
        if (current?.tracks != null)
            response.tracks.AddRange(current.tracks.Where(x => x != null && (!userOnly || x.isUserTrack)));
        return JsonUtility.ToJson(response);
    }

    internal string GetLeaderboard(string trackId, string difficulty, string deviceId, out int statusCode)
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

        CompanionUserRecord user = string.IsNullOrWhiteSpace(deviceId) ? null : GetRegisteredUser(deviceId);
        CompanionLeaderboardResponse response = new()
        {
            trackId = track.id,
            trackTitle = track.title,
            difficulty = selectedDifficulty,
            entries = selected.entries ?? new List<CompanionLeaderboardEntry>(),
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
        if (GetRegisteredUser(deviceId) == null)
        {
            statusCode = 404;
            error = "Unknown or invalid deviceId. Register this device first.";
            return false;
        }

        CompanionRuntimeSnapshot current = GetSnapshot();
        if (string.IsNullOrWhiteSpace(trackId))
            trackId = current?.state?.trackId;
        CompanionTrackInfo track = current?.tracks?.FirstOrDefault(x =>
            string.Equals(x.id, trackId, StringComparison.OrdinalIgnoreCase));
        if (track == null)
        {
            statusCode = 404;
            error = "Unknown trackId.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(track.audioFilePath) || !File.Exists(track.audioFilePath))
        {
            statusCode = 404;
            error = "Spectator audio is not available for this track.";
            return false;
        }

        audioPath = track.audioFilePath;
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

    internal string GetDogAnimationConfig()
    {
        string[] sleeping = sleepingDogFrameFiles ?? Array.Empty<string>();
        string[] running = runningDogFrameFiles ?? Array.Empty<string>();
        return JsonUtility.ToJson(new CompanionDogAnimationConfigResponse
        {
            enabled = enableDogPngSequenceAnimation && (sleeping.Length > 0 || running.Length > 0),
            fps = Math.Clamp(dogAnimationFps, 1, 60),
            animations = new CompanionDogAnimationFrames
            {
                sleeping = BuildDogFrameUrls("sleeping", sleeping.Length),
                running = BuildDogFrameUrls("running", running.Length)
            }
        });
    }

    internal bool TryGetDogFrame(string state, string indexText, out byte[] png)
    {
        png = Array.Empty<byte>();
        if (!enableDogPngSequenceAnimation || !int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            return false;
        string[] frames = string.Equals(state, "sleeping", StringComparison.OrdinalIgnoreCase)
            ? sleepingDogFrameFiles
            : string.Equals(state, "running", StringComparison.OrdinalIgnoreCase) ? runningDogFrameFiles : null;
        if (frames == null || index < 0 || index >= frames.Length)
            return false;
        string path = frames[index];
        try
        {
            if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                return false;
            png = File.ReadAllBytes(path);
            return png.Length > 0;
        }
        catch (Exception ex)
        {
            QueueLog("Could not read companion dog frame: " + ex.Message);
            return false;
        }
    }

    [ContextMenu("Refresh Companion Dog PNG Frames")]
    private void RefreshDogAnimationFrames()
    {
        sleepingDogFrameFiles = ResolveDogFrameFiles(sleepingDogFramesPath, "sleeping");
        runningDogFrameFiles = ResolveDogFrameFiles(runningDogFramesPath, "running");
        dogFrameCacheVersion = DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
    }

    private string[] ResolveDogFrameFiles(string configuredPath, string state)
    {
        if (!enableDogPngSequenceAnimation || string.IsNullOrWhiteSpace(configuredPath))
            return Array.Empty<string>();
        string folder = ResolveDogFramesFolder(configuredPath);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            Debug.LogWarning("Companion " + state + " dog frame folder is not accessible: " + configuredPath, this);
            return Array.Empty<string>();
        }
        string pattern = dogFrameFilePattern?.Trim() ?? "*.png";
        if (string.IsNullOrWhiteSpace(pattern) || !string.Equals(Path.GetFileName(pattern), pattern, StringComparison.Ordinal) ||
            !string.Equals(Path.GetExtension(pattern), ".png", StringComparison.OrdinalIgnoreCase))
        {
            Debug.LogWarning("Invalid companion dog PNG pattern '" + pattern + "'. Falling back to *.png.", this);
            pattern = "*.png";
        }
        try
        {
            return Directory.GetFiles(folder, pattern, SearchOption.TopDirectoryOnly)
                .Where(IsSafeDogPngFile)
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Could not scan companion " + state + " dog frames: " + ex.Message, this);
            return Array.Empty<string>();
        }
    }

    private static bool IsSafeDogPngFile(string path)
    {
        try
        {
            return string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase) &&
                   (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }
        catch { return false; }
    }

    private string ResolveDogFramesFolder(string configuredPath)
    {
        try
        {
            string value = configuredPath.Trim().Replace('\\', '/');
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
                    Debug.LogWarning("Companion dog frames under Assets are Editor-only. Copy them into StreamingAssets or persistentDataPath for builds.", this);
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
            Debug.LogWarning("Companion dog frame folders must be inside StreamingAssets, persistentDataPath, or Assets while in the Editor.", this);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Invalid companion dog frame folder: " + ex.Message, this);
        }
        return string.Empty;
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

    private string[] BuildDogFrameUrls(string state, int count)
    {
        string[] urls = new string[Math.Max(0, count)];
        for (int i = 0; i < urls.Length; i++)
            urls[i] = "/api/dog-frame?state=" + state + "&index=" + i.ToString(CultureInfo.InvariantCulture) + "&v=" + dogFrameCacheVersion;
        return urls;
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
                originalFileName = job.originalFileName,
                audioFile = "song.mp3",
                availableDifficulties = difficulties,
                duration = duration,
                dateAdded = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                uploaderDeviceId = job.deviceId,
                uploaderUsername = job.username,
                generationStatus = "done",
                generationError = string.Empty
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
                        trackId = track.id,
                        trackTitle = track.title,
                        difficulty = leaderboard.difficulty,
                        score = entry.score,
                        rankPosition = entry.position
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
                uploads.Add(new CompanionUploadRecord
                {
                    id = string.IsNullOrWhiteSpace(metadata.id) ? Path.GetFileName(folder) : metadata.id.Trim(),
                    title = string.IsNullOrWhiteSpace(metadata.title) ? Path.GetFileName(folder) : metadata.title.Trim(),
                    artist = metadata.artist?.Trim() ?? string.Empty,
                    sourceType = metadata.sourceType?.Trim() ?? string.Empty,
                    availableDifficulties = metadata.availableDifficulties != null && metadata.availableDifficulties.Length > 0
                        ? metadata.availableDifficulties
                        : discoveredDifficulties,
                    duration = Math.Max(0f, metadata.duration),
                    dateAdded = metadata.dateAdded?.Trim() ?? string.Empty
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
                deviceId = user.deviceId,
                username = user.username,
                firstSeen = user.firstSeen,
                lastSeen = user.lastSeen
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
        }
    }

    private void SaveUsersLocked()
    {
        try
        {
            Directory.CreateDirectory(persistentRoot);
            string temporary = usersPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(userDatabase, true));
            if (File.Exists(usersPath))
            {
                try { File.Replace(temporary, usersPath, null); }
                catch
                {
                    File.Delete(usersPath);
                    File.Move(temporary, usersPath);
                }
            }
            else
                File.Move(temporary, usersPath);
        }
        catch (Exception ex)
        {
            QueueLog("Could not save CompanionUsers.json: " + ex.Message);
        }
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
        public string originalFileName = string.Empty;
        public string audioFile = "song.mp3";
        public string[] availableDifficulties = Array.Empty<string>();
        public float duration = -1f;
        public string dateAdded = string.Empty;
        public string uploaderDeviceId = string.Empty;
        public string uploaderUsername = string.Empty;
        public string generationStatus = string.Empty;
        public string generationError = string.Empty;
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
                        await ServeEvents(stream);
                        return;
                    }

                    await Route(stream, request);
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (Exception ex)
                {
                    owner.QueueLog("Request failed: " + ex.Message);
                }
            }
        }

        private async Task Route(NetworkStream stream, HttpRequest request)
        {
            int status = 200;
            string json;
            if (request.method == "GET" && request.path == "/api/state")
                await WriteResponse(stream, 200, "application/json", owner.GetStateJson());
            else if (request.method == "GET" && request.path == "/api/capabilities")
                await WriteResponse(stream, 200, "application/json", owner.GetCapabilities());
            else if (request.method == "GET" && request.path == "/api/dog-animation-config")
                await WriteResponse(stream, 200, "application/json", owner.GetDogAnimationConfig());
            else if (request.method == "GET" && request.path == "/api/dog-frame")
            {
                if (owner.TryGetDogFrame(request.Query("state"), request.Query("index"), out byte[] png))
                    await WriteResponse(stream, 200, "image/png", png, "private, max-age=86400");
                else
                    await WriteResponse(stream, 404, "text/plain; charset=utf-8", "Dog animation frame not found.");
            }
            else if (request.method == "POST" && request.path == "/api/register-user")
            {
                json = owner.RegisterUser(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/me")
            {
                json = owner.GetMe(request.Query("deviceId"), out status);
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
                json = owner.GetLeaderboard(request.Query("trackId"), request.Query("difficulty"), request.Query("deviceId"), out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "POST" && request.path == "/api/volume")
            {
                json = owner.SetVolume(request.body, out status);
                await WriteResponse(stream, status, "application/json", json);
            }
            else if (request.method == "GET" && request.path == "/api/audio")
                await ServeAudio(stream, request);
            else if (request.method == "GET" && request.path == "/api/tracks")
                await WriteResponse(stream, 200, "application/json", owner.GetTracks(false));
            else if (request.method == "GET" && request.path == "/api/user-tracks")
                await WriteResponse(stream, 200, "application/json", owner.GetTracks(true));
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

        private async Task ServeEvents(NetworkStream stream)
        {
            string headers = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\nX-Content-Type-Options: nosniff\r\n\r\n";
            byte[] headerBytes = Encoding.UTF8.GetBytes(headers);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, cancellation.Token);
            string previous = null;
            while (!cancellation.IsCancellationRequested)
            {
                string current = owner.GetStateJson();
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
            byte[] data = new byte[owner.MaxUploadBytes + HeaderAllowanceBytes];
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
            if (contentLength > owner.MaxUploadBytes + 64 * 1024 || bodyStart + contentLength > data.Length)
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
            fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            upload = null;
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
                    if (upload != null)
                    {
                        error = "Only one MP3 file may be uploaded at a time.";
                        return false;
                    }
                    string partContentType = partHeaders.Split(new[] { "\r\n" }, StringSplitOptions.None)
                        .FirstOrDefault(x => x.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase));
                    upload = new MultipartFile
                    {
                        fieldName = name,
                        fileName = fileName,
                        contentType = partContentType?.Substring(partContentType.IndexOf(':') + 1).Trim() ?? string.Empty,
                        data = CopyBytes(body, dataStart, dataEnd - dataStart)
                    };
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
            if (upload == null)
            {
                error = "The MP3 file field is missing.";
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
            string reason = status switch { 200 => "OK", 202 => "Accepted", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 413 => "Payload Too Large", 500 => "Internal Server Error", 501 => "Not Implemented", _ => "OK" };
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
