using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

public sealed partial class CompanionServerManager
{
    private static readonly CompanionAnimationStateRegistryEntry[] KnownAnimationStates =
    {
        new() { id = "sleeping", label = "Sleeping / idle", description = "Used when the arcade is idle and no song is selected.", displayedWhere = "Companion Home idle state", triggeredBy = "dogState sleeping", currentlyUsed = true, userVisible = true, normalUploadOption = true },
        new() { id = "standing", label = "Standing / ready", description = "Used when a song is selected but not playing.", displayedWhere = "Companion Home while browsing tracks", triggeredBy = "dogState standing", currentlyUsed = true, userVisible = true, normalUploadOption = true },
        new() { id = "running", label = "Running / gameplay", description = "Used while gameplay is active.", displayedWhere = "Companion Home during gameplay", triggeredBy = "dogState running", currentlyUsed = true, userVisible = true, normalUploadOption = true },
        new() { id = "highscore", label = "High Score", description = "Generic High Score screen presentation animation.", displayedWhere = "Arcade High Score screen", triggeredBy = "High Score screen presentation fallback", currentlyUsed = true, userVisible = true, normalUploadOption = true },
        new() { id = "personal_best", label = "Personal Best", description = "Used when a registered active player beats their own saved best.", displayedWhere = "Arcade High Score screen", triggeredBy = "registered result with personal best", currentlyUsed = true, userVisible = true, normalUploadOption = true },
        new() { id = "global_record", label = "Global Record", description = "Used when the current run beats the global high score for the track and difficulty.", displayedWhere = "Arcade High Score screen", triggeredBy = "new global high score", currentlyUsed = true, userVisible = true, normalUploadOption = true }
    };

    private readonly object animationCatalogLock = new();
    private List<AnimationSkinRuntime> animationCatalog = new();
    private string defaultAnimationSkinId = string.Empty;

    private sealed class AnimationSkinRuntime
    {
        public string id = string.Empty;
        public string displayName = string.Empty;
        public string author = string.Empty;
        public string ownerDeviceId = string.Empty;
        public string root = string.Empty;
        public int fps = 10;
        public bool isDefault;
        public bool isPublic;
        public readonly List<AnimationStateRuntime> states = new();
    }

    private sealed class AnimationStateRuntime
    {
        public string id = string.Empty;
        public string[] frames = Array.Empty<string>();
    }

    internal string GetProfile(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);
        statusCode = 200;
        return JsonUtility.ToJson(BuildProfileResponse(user));
    }

    private CompanionProfileResponse BuildProfileResponse(CompanionUserRecord user)
    {
        PlayerTitleDefinition title = Titles.FirstOrDefault(x => IdEquals(x.id, user.selectedTitleId));
        return new CompanionProfileResponse
        {
            success = true,
            username = user.username,
            avatarUrl = BuildAvatarUrl(user.deviceId, user.avatarFile),
            selectedSkinId = user.selectedSkinId ?? string.Empty,
            selectedTitleId = title?.id ?? string.Empty,
            selectedTitle = title?.displayName ?? string.Empty,
            featuredAchievementId = user.featuredAchievementId ?? string.Empty,
            featuredAchievementIconUrl = BuildProfileIconUrl(Achievements.FirstOrDefault(x => IdEquals(x.id, user.featuredAchievementId))),
            createdAt = user.createdAt ?? string.Empty,
            updatedAt = user.updatedAt ?? string.Empty
        };
    }

    private string BuildAvatarUrl(string deviceId, string avatarFile)
    {
        if (string.IsNullOrWhiteSpace(avatarFile) || string.IsNullOrEmpty(NormalizeDeviceId(deviceId)))
            return string.Empty;
        return "/api/profile/avatar?deviceId=" + Uri.EscapeDataString(deviceId) + "&v=" + Uri.EscapeDataString(avatarFile);
    }

    private string GetProfileDeviceRoot(string deviceId)
    {
        string safeDevice = NormalizeDeviceId(deviceId);
        if (string.IsNullOrEmpty(safeDevice)) return string.Empty;
        string root = SafeRoot(Path.Combine(companionProfilesRoot, safeDevice));
        return IsInsideRoot(root, companionProfilesRoot) ? root : string.Empty;
    }

    public bool TryGetProfileAvatarPng(string deviceId, out byte[] png)
    {
        png = Array.Empty<byte>();
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null || string.IsNullOrWhiteSpace(user.avatarFile)) return false;
        try
        {
            string deviceRoot = GetProfileDeviceRoot(user.deviceId);
            string path = Path.GetFullPath(Path.Combine(deviceRoot, "avatar.png"));
            if (string.IsNullOrEmpty(deviceRoot) || !IsInsideRoot(path, deviceRoot) || !File.Exists(path)) return false;
            FileInfo info = new(path);
            if (info.Length <= 0 || info.Length > Math.Clamp(maxAvatarMegabytes, 1, 10) * 1024L * 1024L) return false;
            png = File.ReadAllBytes(path);
            return LooksLikePng(png);
        }
        catch (Exception ex)
        {
            QueueLog("Could not read profile avatar: " + ex.Message);
            return false;
        }
    }

    private string AcceptAvatarUpload(Dictionary<string, string> fields, List<MultipartFile> files, out int statusCode)
    {
        string deviceId = Field(fields, "deviceId", NormalizeDeviceId);
        string username = Field(fields, "username", NormalizeUsername);
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null)
            return ErrorJson("Unknown or invalid deviceId. Register this device first.", out statusCode, 404);
        if (string.IsNullOrEmpty(username) || !string.Equals(username, user.username, StringComparison.Ordinal))
            return ErrorJson("The profile username must match this registered device.", out statusCode, 400);
        if (files == null || files.Count != 1 || files[0]?.data == null || files[0].data.Length == 0)
            return ErrorJson("Upload exactly one PNG, JPG, or JPEG avatar.", out statusCode, 400);
        byte[] input = files[0].data;
        int maxBytes = Math.Clamp(maxAvatarMegabytes, 1, 10) * 1024 * 1024;
        if (input.Length > maxBytes)
            return ErrorJson("The avatar exceeds the " + maxAvatarMegabytes + " MB limit.", out statusCode, 413);
        if (!LooksLikePng(input) && !LooksLikeJpeg(input))
            return ErrorJson("Avatar data must be a valid PNG or JPEG image.", out statusCode, 400);

        byte[] normalized;
        try { normalized = NormalizeAvatarOnMainThread(input).GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            QueueLog("Avatar processing failed: " + ex.Message);
            return ErrorJson("The avatar could not be decoded or resized.", out statusCode, 400);
        }
        if (normalized == null || normalized.Length == 0 || normalized.Length > maxBytes)
            return ErrorJson("The normalized avatar is too large.", out statusCode, 413);

        try
        {
            string deviceRoot = GetProfileDeviceRoot(deviceId);
            if (string.IsNullOrEmpty(deviceRoot)) throw new InvalidOperationException("Invalid profile path.");
            Directory.CreateDirectory(deviceRoot);
            string target = Path.GetFullPath(Path.Combine(deviceRoot, "avatar.png"));
            if (!IsInsideRoot(target, deviceRoot)) throw new InvalidOperationException("Invalid avatar path.");
            string temporary = target + ".tmp";
            File.WriteAllBytes(temporary, normalized);
            CommitTemporaryFile(temporary, target);
            lock (usersLock)
            {
                CompanionUserRecord stored = userDatabase.users.First(x => string.Equals(x.deviceId, deviceId, StringComparison.Ordinal));
                stored.avatarFile = "avatar.png";
                stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                SaveUsersLocked();
                user = stored;
            }
        }
        catch (Exception ex)
        {
            QueueLog("Could not save avatar: " + ex.Message);
            return ErrorJson("The server could not save this avatar.", out statusCode, 500);
        }
        statusCode = 200;
        return JsonUtility.ToJson(BuildProfileResponse(user));
    }

    private Task<byte[]> NormalizeAvatarOnMainThread(byte[] sourceBytes)
    {
        TaskCompletionSource<byte[]> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        mainThreadActions.Enqueue(() =>
        {
            Texture2D source = null;
            Texture2D output = null;
            RenderTexture renderTarget = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!source.LoadImage(sourceBytes, false)) throw new InvalidDataException("Unsupported image data.");
                int width = source.width;
                int height = source.height;
                if (width <= 0 || height <= 0) throw new InvalidDataException("Invalid image dimensions.");
                float scale = Math.Min(1f, 512f / Math.Max(width, height));
                int targetWidth = Math.Max(1, Mathf.RoundToInt(width * scale));
                int targetHeight = Math.Max(1, Mathf.RoundToInt(height * scale));
                if (targetWidth != width || targetHeight != height)
                {
                    renderTarget = RenderTexture.GetTemporary(targetWidth, targetHeight, 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(source, renderTarget);
                    RenderTexture.active = renderTarget;
                    output = new Texture2D(targetWidth, targetHeight, TextureFormat.RGBA32, false);
                    output.ReadPixels(new Rect(0, 0, targetWidth, targetHeight), 0, 0);
                    output.Apply(false, false);
                }
                else
                    output = source;
                completion.TrySetResult(output.EncodeToPNG());
            }
            catch (Exception ex) { completion.TrySetException(ex); }
            finally
            {
                RenderTexture.active = previous;
                if (renderTarget != null) RenderTexture.ReleaseTemporary(renderTarget);
                if (output != null && output != source) Destroy(output);
                if (source != null) Destroy(source);
            }
        });
        return AwaitAvatarProcessing(completion.Task);
    }

    private static async Task<byte[]> AwaitAvatarProcessing(Task<byte[]> processing)
    {
        Task finished = await Task.WhenAny(processing, Task.Delay(TimeSpan.FromSeconds(10)));
        if (finished != processing) throw new TimeoutException("Unity did not process the avatar in time.");
        return await processing;
    }

    [ContextMenu("Rebuild Companion Animation Catalog")]
    public void RefreshAnimationCatalog()
    {
        List<AnimationSkinRuntime> discovered = new();
        string publicRoot = ResolveAnimationCatalogRoot();
        if (!string.IsNullOrEmpty(publicRoot) && Directory.Exists(publicRoot))
            DiscoverSkins(publicRoot, string.Empty, true, discovered);

        if (Directory.Exists(companionProfilesRoot))
        {
            foreach (string deviceFolder in Directory.GetDirectories(companionProfilesRoot))
            {
                string owner = NormalizeDeviceId(Path.GetFileName(deviceFolder));
                string skinsRoot = Path.Combine(deviceFolder, "skins");
                if (!string.IsNullOrEmpty(owner) && Directory.Exists(skinsRoot))
                    DiscoverSkins(skinsRoot, owner, false, discovered);
            }
        }

        string selectedDefault = discovered.FirstOrDefault(x => x.isPublic && x.isDefault)?.id
            ?? discovered.FirstOrDefault(x => x.isPublic)?.id ?? string.Empty;
        lock (animationCatalogLock)
        {
            animationCatalog = discovered;
            defaultAnimationSkinId = selectedDefault;
        }
        QueueLog("Animation catalog refreshed: " + discovered.Count + " skin(s), default=" + (selectedDefault.Length > 0 ? selectedDefault : "none"));
    }

    private string ResolveAnimationCatalogRoot()
    {
        string configured = companionAnimationSourceRoot?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(configured))
            configured = Path.Combine(Application.streamingAssetsPath, "CompanionWeb", "AnimationCatalog");
        return ResolveCompanionCatalogFolder(configured);
    }

    private void DiscoverSkins(string catalogRoot, string ownerDeviceId, bool publicCatalog, List<AnimationSkinRuntime> target)
    {
        try
        {
            string safeCatalogRoot = SafeRoot(catalogRoot);
            foreach (string folder in Directory.GetDirectories(catalogRoot).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 || !IsInsideRoot(folder, safeCatalogRoot)) continue;
                string folderId = SanitizeIdentifier(Path.GetFileName(folder), 48);
                if (string.IsNullOrEmpty(folderId)) continue;
                CompanionSkinMetadata metadata = ReadSkinMetadata(folder);
                string id = SanitizeIdentifier(metadata?.id, 48);
                if (string.IsNullOrEmpty(id)) id = folderId;
                AnimationSkinRuntime skin = new()
                {
                    id = id,
                    displayName = SanitizeDisplayText(metadata?.displayName, 60),
                    author = SanitizeDisplayText(metadata?.author, 40),
                    ownerDeviceId = ownerDeviceId,
                    root = SafeRoot(folder),
                    fps = Math.Clamp(metadata?.fps ?? 10, 1, 60),
                    isDefault = publicCatalog && (metadata?.isDefault ?? false),
                    isPublic = publicCatalog && (metadata == null || metadata.isPublic)
                };
                if (string.IsNullOrEmpty(skin.displayName)) skin.displayName = id;
                foreach (string stateFolder in Directory.GetDirectories(folder).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    if ((File.GetAttributes(stateFolder) & FileAttributes.ReparsePoint) != 0 || !IsInsideRoot(stateFolder, skin.root)) continue;
                    string stateId = SanitizeIdentifier(Path.GetFileName(stateFolder), 48);
                    if (string.IsNullOrEmpty(stateId) || !IsKnownAnimationState(stateId)) continue;
                    string safeStateRoot = SafeRoot(stateFolder);
                    string[] frames = Directory.GetFiles(stateFolder, "*.png", SearchOption.TopDirectoryOnly)
                        .Where(path => IsInsideRoot(path, safeStateRoot) && IsSafePngFrameFile(path) &&
                            new FileInfo(path).Length is > 0 and <= 25 * 1024 * 1024)
                        .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                        .Take(Math.Clamp(maxCustomAnimationFrames, 1, 300)).ToArray();
                    if (frames.Length > 0) skin.states.Add(new AnimationStateRuntime { id = stateId, frames = frames });
                }
                if (skin.states.Count > 0) target.Add(skin);
            }
        }
        catch (Exception ex) { QueueLog("Animation catalog scan failed: " + ex.Message); }
    }

    private static CompanionSkinMetadata ReadSkinMetadata(string skinFolder)
    {
        try
        {
            string path = Path.Combine(skinFolder, "skin.json");
            return File.Exists(path) ? JsonUtility.FromJson<CompanionSkinMetadata>(File.ReadAllText(path)) : null;
        }
        catch { return null; }
    }


    internal string GetAnimationStates()
    {
        return JsonUtility.ToJson(new CompanionAnimationStateRegistryResponse { states = KnownAnimationStates });
    }

    private static bool IsKnownAnimationState(string stateId)
    {
        return KnownAnimationStates.Any(state => string.Equals(state.id, stateId, StringComparison.OrdinalIgnoreCase));
    }

    internal string GetAnimationCatalog(string deviceId)
    {
        string safeDevice = NormalizeDeviceId(deviceId);
        CompanionUserRecord user = GetRegisteredUser(safeDevice);
        AnimationSkinRuntime[] visible;
        string defaultId;
        lock (animationCatalogLock)
        {
            visible = animationCatalog.Where(x => x.isPublic || user != null && x.ownerDeviceId == safeDevice).ToArray();
            defaultId = defaultAnimationSkinId;
        }
        string selectedId = user?.selectedSkinId ?? string.Empty;
        if (!visible.Any(x => x.id == selectedId)) selectedId = defaultId;
        CompanionAnimationCatalogResponse response = new()
        {
            enabled = visible.Length > 0,
            defaultSkinId = defaultId,
            selectedSkinId = selectedId,
            skins = visible.Select(skin => new CompanionAnimationSkinInfo
            {
                id = skin.id,
                displayName = skin.displayName,
                author = skin.author,
                fps = skin.fps,
                isDefault = skin.id == defaultId,
                isPublic = skin.isPublic,
                isReadOnly = skin.isPublic,
                states = skin.states.Select(state => new CompanionAnimationStateInfo
                {
                    id = state.id,
                    frameCount = state.frames.Length,
                    frames = Enumerable.Range(0, state.frames.Length).Select(index => BuildAnimationFrameUrl(safeDevice, skin.id, state.id, index)).ToArray()
                }).ToArray()
            }).ToArray()
        };
        return JsonUtility.ToJson(response);
    }

    private static string BuildAnimationFrameUrl(string deviceId, string skinId, string stateId, int index)
    {
        return "/api/animation-frame?deviceId=" + Uri.EscapeDataString(deviceId ?? string.Empty) +
            "&skinId=" + Uri.EscapeDataString(skinId) + "&state=" + Uri.EscapeDataString(stateId) +
            "&index=" + index.ToString(CultureInfo.InvariantCulture);
    }

    internal bool TryGetAnimationFrame(string deviceId, string skinId, string stateId, string indexText, out byte[] png)
    {
        png = Array.Empty<byte>();
        if (!int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out int index)) return false;
        AnimationSkinRuntime skin = FindAccessibleSkin(deviceId, skinId);
        AnimationStateRuntime state = skin?.states.FirstOrDefault(x => x.id == SanitizeIdentifier(stateId, 48));
        if (state == null || index < 0 || index >= state.frames.Length) return false;
        try
        {
            string path = Path.GetFullPath(state.frames[index]);
            if (!IsInsideRoot(path, skin.root) || !File.Exists(path) || !string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase)) return false;
            if (new FileInfo(path).Length is <= 0 or > 25 * 1024 * 1024) return false;
            png = File.ReadAllBytes(path);
            return LooksLikePng(png);
        }
        catch { return false; }
    }

    internal string GetPublicScore(string id, out int statusCode)
    {
        if (!TryResolvePublicScore(id, out CompanionTrackInfo track, out CompanionDifficultyLeaderboard leaderboard,
                out CompanionLeaderboardEntry entry))
            return ErrorJson("Score not found.", out statusCode, 404);

        CompanionUserRecord user = GetPublicProfileUser(NormalizeUsername(entry.username));
        PlayerTitleDefinition title = user == null ? null : Titles.FirstOrDefault(x =>
            ContainsId(user.unlockedTitleIds, x.id) && IdEquals(x.id, user.selectedTitleId));
        AchievementDefinition featured = user == null ? null : Achievements.FirstOrDefault(x =>
            ContainsId(user.unlockedAchievementIds, x.id) && IdEquals(x.id, user.featuredAchievementId));
        bool isGlobalRecord = entry.position == 1;
        int personalBest = leaderboard.entries
            .Where(x => string.Equals(x.username?.Trim(), entry.username?.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(x => x.score).DefaultIfEmpty(int.MinValue).Max();
        bool isPersonalBest = entry.score == personalBest;

        CompanionPublicScoreDetailResponse response = new()
        {
            id = entry.runId,
            username = entry.username?.Trim().ToUpperInvariant() ?? string.Empty,
            score = entry.score,
            trackId = track.id,
            trackTitle = track.title,
            difficulty = leaderboard.difficulty,
            rankPosition = entry.position,
            timestampUtc = entry.timestampUtc,
            isGlobalRecord = isGlobalRecord,
            isPersonalBest = isPersonalBest,
            hasAvatar = user != null && !string.IsNullOrWhiteSpace(user.avatarFile),
            avatarUrl = user == null ? string.Empty : BuildPublicAvatarUrl(user.username, user.avatarFile),
            selectedTitle = title?.displayName ?? string.Empty,
            featuredAchievement = BuildPublicAchievement(featured)
        };

        if (TryResolveScorePresentation(user, isGlobalRecord, isPersonalBest,
                out AnimationSkinRuntime skin, out AnimationStateRuntime state))
        {
            response.presentationAnimationState = state.id;
            response.presentationAnimationFps = skin.fps;
            response.presentationAnimationFrames = Enumerable.Range(0, state.frames.Length)
                .Select(index => BuildPublicScoreAnimationFrameUrl(entry.runId, state.id, index)).ToArray();
        }

        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    internal bool TryGetPublicScoreAnimationFrame(string id, string stateId, string indexText, out byte[] png)
    {
        png = Array.Empty<byte>();
        if (!TryResolvePublicScore(id, out _, out CompanionDifficultyLeaderboard leaderboard,
                out CompanionLeaderboardEntry entry))
            return false;
        CompanionUserRecord user = GetPublicProfileUser(NormalizeUsername(entry.username));
        bool isGlobalRecord = entry.position == 1;
        int personalBest = leaderboard.entries
            .Where(x => string.Equals(x.username?.Trim(), entry.username?.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(x => x.score).DefaultIfEmpty(int.MinValue).Max();
        if (!TryResolveScorePresentation(user, isGlobalRecord, entry.score == personalBest,
                out AnimationSkinRuntime skin, out AnimationStateRuntime state) ||
            !IdEquals(state.id, stateId))
            return false;
        return TryGetAnimationFrame(user.deviceId, skin.id, state.id, indexText, out png);
    }

    private bool TryResolvePublicScore(string id, out CompanionTrackInfo track,
        out CompanionDifficultyLeaderboard leaderboard, out CompanionLeaderboardEntry entry)
    {
        track = null;
        leaderboard = null;
        entry = null;
        string safeId = id?.Trim() ?? string.Empty;
        if (safeId.Length is < 8 or > 64 || safeId.Any(x => !char.IsLetterOrDigit(x) && x is not '-' and not '_'))
            return false;

        CompanionRuntimeSnapshot snapshot = GetSnapshot();
        foreach (CompanionTrackInfo candidateTrack in snapshot?.tracks ?? new List<CompanionTrackInfo>())
        {
            foreach (CompanionDifficultyLeaderboard candidateBoard in candidateTrack?.leaderboards ?? new List<CompanionDifficultyLeaderboard>())
            {
                CompanionLeaderboardEntry found = BuildLeaderboardView(candidateBoard.entries, "all")
                    .FirstOrDefault(x => string.Equals(x.runId, safeId, StringComparison.Ordinal));
                if (found == null) continue;
                track = candidateTrack;
                leaderboard = candidateBoard;
                entry = found;
                return true;
            }
        }
        return false;
    }

    private bool TryResolveScorePresentation(CompanionUserRecord user, bool isGlobalRecord, bool isPersonalBest,
        out AnimationSkinRuntime skin, out AnimationStateRuntime state)
    {
        skin = null;
        state = null;
        if (user != null && !string.IsNullOrWhiteSpace(user.selectedSkinId))
        {
            AnimationSkinRuntime selected = FindAccessibleSkin(user.deviceId, user.selectedSkinId);
            if (selected != null && !selected.isPublic && IdEquals(selected.ownerDeviceId, user.deviceId))
            {
                string specialState = isGlobalRecord ? "global_record" : isPersonalBest ? "personal_best" : string.Empty;
                state = selected.states.FirstOrDefault(x => IdEquals(x.id, specialState))
                    ?? selected.states.FirstOrDefault(x => IdEquals(x.id, "highscore"));
                if (state != null)
                {
                    skin = selected;
                    return true;
                }
            }
        }

        AnimationSkinRuntime system = FindAccessibleSkin(user?.deviceId, defaultAnimationSkinId);
        state = system?.states.FirstOrDefault(x => IdEquals(x.id, "highscore"));
        if (state == null) return false;
        skin = system;
        return true;
    }

    private static string BuildPublicScoreAnimationFrameUrl(string id, string stateId, int index)
    {
        return "/api/score/animation-frame?id=" + Uri.EscapeDataString(id ?? string.Empty) +
            "&state=" + Uri.EscapeDataString(stateId ?? string.Empty) +
            "&index=" + index.ToString(CultureInfo.InvariantCulture);
    }

    private AnimationSkinRuntime FindAccessibleSkin(string deviceId, string skinId)
    {
        string safeDevice = NormalizeDeviceId(deviceId);
        string safeSkin = SanitizeIdentifier(skinId, 48);
        lock (animationCatalogLock)
        {
            bool registered = GetRegisteredUser(safeDevice) != null;
            return animationCatalog.FirstOrDefault(x => x.id == safeSkin && registered && x.ownerDeviceId == safeDevice)
                ?? animationCatalog.FirstOrDefault(x => x.id == safeSkin && x.isPublic);
        }
    }

    private bool IsProtectedSystemSkinId(string skinId)
    {
        string safeSkin = SanitizeIdentifier(skinId, 48);
        if (string.IsNullOrEmpty(safeSkin)) return false;
        lock (animationCatalogLock)
            return IdEquals(safeSkin, defaultAnimationSkinId) ||
                   animationCatalog.Any(x => x.isPublic && IdEquals(x.id, safeSkin));
    }

    internal string SelectProfileSkin(string body, out int statusCode)
    {
        CompanionSkinSelectRequest request;
        try { request = JsonUtility.FromJson<CompanionSkinSelectRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        string username = NormalizeUsername(request?.username);
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 404);
        if (string.IsNullOrEmpty(username) || username != user.username)
            return ErrorJson("The profile username must match this registered device.", out statusCode, 400);
        AnimationSkinRuntime skin = FindAccessibleSkin(deviceId, request?.skinId);
        if (skin == null) return ErrorJson("That animation skin is not available to this profile.", out statusCode, 404);
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.First(x => x.deviceId == deviceId);
            stored.selectedSkinId = skin.id;
            stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            SaveUsersLocked();
            user = stored;
        }
        statusCode = 200;
        return JsonUtility.ToJson(BuildProfileResponse(user));
    }

    private string AcceptAnimationStateUpload(Dictionary<string, string> fields, List<MultipartFile> files, out int statusCode)
    {
        string deviceId = Field(fields, "deviceId", NormalizeDeviceId);
        string username = Field(fields, "username", NormalizeUsername);
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return ErrorJson("Register this device first.", out statusCode, 404);
        if (string.IsNullOrEmpty(username) || username != user.username)
            return ErrorJson("The profile username must match this registered device.", out statusCode, 400);
        if (files == null || files.Count == 0 || files.Count > Math.Clamp(maxCustomAnimationFrames, 1, 300))
            return ErrorJson("Upload between 1 and " + maxCustomAnimationFrames + " PNG frames.", out statusCode, 400);
        long maxBytes = Math.Clamp(maxCustomAnimationMegabytes, 1, 100) * 1024L * 1024L;
        if (files.Sum(x => (long)(x?.data?.Length ?? 0)) > maxBytes)
            return ErrorJson("Animation frames exceed the " + maxCustomAnimationMegabytes + " MB combined limit.", out statusCode, 413);
        if (files.Any(x => x?.data == null || !LooksLikePng(x.data) || !string.Equals(Path.GetExtension(x.fileName), ".png", StringComparison.OrdinalIgnoreCase)))
            return ErrorJson("Every animation frame must be a valid PNG file.", out statusCode, 400);

        string skinId = SanitizeIdentifier(Field(fields, "skinId"), 48);
        if (string.IsNullOrEmpty(skinId)) skinId = "custom-" + deviceId.Substring(0, Math.Min(8, deviceId.Length)).ToLowerInvariant();
        if (IsProtectedSystemSkinId(skinId))
            return ErrorJson("System/default animation skins are read-only. Choose a different custom skin ID.", out statusCode, 403);
        string stateId = SanitizeIdentifier(Field(fields, "stateId"), 48);
        if (string.IsNullOrEmpty(stateId) || !IsKnownAnimationState(stateId))
            return ErrorJson("Choose one of the listed animation states.", out statusCode, 400);
        string displayName = SanitizeDisplayText(Field(fields, "displayName"), 60);
        if (string.IsNullOrEmpty(displayName)) displayName = skinId;
        int fps = int.TryParse(Field(fields, "fps"), out int parsedFps) ? Math.Clamp(parsedFps, 1, 60) : 10;

        string deviceRoot = GetProfileDeviceRoot(deviceId);
        string skinsRoot = SafeRoot(Path.Combine(deviceRoot, "skins"));
        string skinRoot = SafeRoot(Path.Combine(skinsRoot, skinId));
        string stateRoot = Path.Combine(skinRoot, stateId);
        string staging = Path.Combine(skinRoot, ".staging-" + Guid.NewGuid().ToString("N"));
        if (!IsInsideRoot(skinRoot, skinsRoot) || !IsInsideRoot(stateRoot, skinRoot) || !IsInsideRoot(staging, skinRoot))
            return ErrorJson("Invalid animation destination.", out statusCode, 400);
        try
        {
            Directory.CreateDirectory(staging);
            for (int i = 0; i < files.Count; i++)
                File.WriteAllBytes(Path.Combine(staging, i.ToString("D3", CultureInfo.InvariantCulture) + ".png"), files[i].data);
            if (Directory.Exists(stateRoot)) Directory.Delete(stateRoot, true);
            Directory.Move(staging, stateRoot);
            CompanionSkinMetadata metadata = new()
            {
                id = skinId,
                displayName = displayName,
                author = username,
                fps = fps,
                isDefault = false,
                isPublic = false,
                ownerDeviceId = deviceId
            };
            File.WriteAllText(Path.Combine(skinRoot, "skin.json"), JsonUtility.ToJson(metadata, true));
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(staging) && IsInsideRoot(staging, skinRoot)) Directory.Delete(staging, true); } catch { }
            QueueLog("Custom animation upload failed: " + ex.Message);
            return ErrorJson("The server could not save these animation frames.", out statusCode, 500);
        }

        RefreshAnimationCatalog();
        lock (usersLock)
        {
            CompanionUserRecord stored = userDatabase.users.First(x => x.deviceId == deviceId);
            if (string.IsNullOrWhiteSpace(stored.selectedSkinId)) stored.selectedSkinId = skinId;
            stored.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            SaveUsersLocked();
        }
        statusCode = 200;
        return JsonUtility.ToJson(new CompanionSuccessResponse { success = true, message = "Animation state uploaded.", deviceId = deviceId, username = username });
    }

    public bool TryGetActivePlayerPresentationAnimation(string[] preferredStates, out byte[][] frames, out int fps)
    {
        frames = Array.Empty<byte[]>();
        fps = 10;
        string deviceId;
        lock (sessionLock)
            deviceId = ActiveSessionValidLocked() ? activePlayerSession.deviceId : string.Empty;
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null) return false;
        string skinId = string.IsNullOrWhiteSpace(user.selectedSkinId) ? defaultAnimationSkinId : user.selectedSkinId;
        AnimationSkinRuntime skin = FindAccessibleSkin(deviceId, skinId);
        if (skin == null) return false;
        IEnumerable<string> requestedStates = preferredStates ?? Array.Empty<string>();
        foreach (string requested in requestedStates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string stateId = SanitizeIdentifier(requested, 48);
            AnimationStateRuntime state = skin.states.FirstOrDefault(x => x.id == stateId);
            if (state == null) continue;
            try
            {
                byte[][] loaded = state.frames.Take(Math.Clamp(maxCustomAnimationFrames, 1, 300)).Select(File.ReadAllBytes).Where(LooksLikePng).ToArray();
                if (loaded.Length == 0) continue;
                frames = loaded;
                fps = skin.fps;
                return true;
            }
            catch (Exception ex) { QueueLog("Could not load High Score animation: " + ex.Message); }
        }
        return false;
    }

    private static string Field(Dictionary<string, string> fields, string key, Func<string, string> normalize = null)
    {
        string value = fields != null && fields.TryGetValue(key, out string found) ? found : string.Empty;
        return normalize == null ? value?.Trim() ?? string.Empty : normalize(value);
    }

    private static string SanitizeIdentifier(string value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string result = new(value.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is '_' or '-').Take(maxLength).ToArray());
        return result is "." or ".." ? string.Empty : result;
    }

    private static bool LooksLikePng(byte[] data)
    {
        return data?.Length > 24 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
               data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A;
    }

    private static bool LooksLikeJpeg(byte[] data)
    {
        return data?.Length > 4 && data[0] == 0xFF && data[1] == 0xD8 && data[^2] == 0xFF && data[^1] == 0xD9;
    }
}
