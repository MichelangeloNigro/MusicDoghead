using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

public sealed partial class CompanionServerManager
{
    private const string DataExportSchemaVersion = "1";
    private readonly object dataExportLock = new();
    private string dataExportTemporaryRoot = string.Empty;
    private string dataExportGameVersion = string.Empty;

    private void InitializeDataExport()
    {
        dataExportTemporaryRoot = SafeRoot(Path.Combine(persistentRoot, "DataExports"));
        dataExportGameVersion = Application.version ?? string.Empty;
    }

    private static string CreatePortableProfileId() => Guid.NewGuid().ToString("N");

    private static string NormalizePortableProfileId(string value)
    {
        return Guid.TryParse(value?.Trim(), out Guid parsed) ? parsed.ToString("N") : string.Empty;
    }

    private CompanionUserRecord FindUserByPortableProfileId(string profileId)
    {
        string normalized = NormalizePortableProfileId(profileId);
        if (string.IsNullOrEmpty(normalized)) return null;
        lock (usersLock)
            return CloneExportUser(userDatabase.users.FirstOrDefault(x =>
                x != null && string.Equals(x.profileId, normalized, StringComparison.Ordinal)));
    }

    internal string GetDataExportInfo(string deviceId, out int statusCode)
    {
        CompanionUserRecord user = GetRegisteredUser(deviceId);
        if (user == null || !string.Equals(user.username, AdminUsername, StringComparison.OrdinalIgnoreCase))
            return ErrorJson("The MICHE admin identity is required to view Data Tools.", out statusCode, 403);

        DataExportInfoResponse response = BuildDataExportInfo();
        statusCode = 200;
        return JsonUtility.ToJson(response);
    }

    internal bool TryCreateDataExport(string body, out DataExportFile package, out string error, out int statusCode)
    {
        package = null;
        error = string.Empty;
        DataExportRequest request;
        try { request = JsonUtility.FromJson<DataExportRequest>(body ?? string.Empty); }
        catch { request = null; }
        if (request == null)
        {
            error = "Invalid export request.";
            statusCode = 400;
            return false;
        }

        string deviceId = NormalizeDeviceId(request.deviceId);
        string username = NormalizeUsername(request.username);
        if (string.IsNullOrEmpty(adminPassword))
        {
            error = "Data export is disabled because the arcade admin password is not configured.";
            statusCode = 503;
            return false;
        }
        if (FindAdminUser(username, deviceId) == null || !SecurePasswordEquals(request.password, adminPassword))
        {
            error = "Invalid admin credentials.";
            statusCode = 401;
            return false;
        }

        request.includeProfiles = true;
        try
        {
            lock (dataExportLock)
                package = BuildDataExportPackage(request);
            statusCode = 200;
            return true;
        }
        catch (Exception ex)
        {
            QueueLog("Data export failed: " + SanitizeDisplayText(ex.Message, 240));
            error = "The export package could not be created.";
            statusCode = 500;
            return false;
        }
        finally
        {
            // Do not retain the one-shot password beyond validation.
            request.password = string.Empty;
        }
    }

    internal void DeleteDataExportFile(DataExportFile package)
    {
        if (package == null || string.IsNullOrWhiteSpace(package.path)) return;
        try
        {
            string root = SafeRoot(dataExportTemporaryRoot);
            string path = Path.GetFullPath(package.path);
            if (IsInsideRoot(path, root) && File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            QueueLog("Could not remove temporary data export: " + SanitizeDisplayText(ex.Message, 160));
        }
    }

    private DataExportInfoResponse BuildDataExportInfo()
    {
        List<CompanionUserRecord> users = SnapshotExportUsers();
        CompanionRuntimeSnapshot current = GetSnapshot();
        int leaderboardEntries = current?.allTimeLeaderboards?.Sum(x => x?.entries?.Count ?? 0) ?? 0;
        int attempts;
        lock (runAttemptsLock) attempts = runAttemptDatabase.attempts?.Count ?? 0;
        int stats;
        lock (statsLock) stats = trackStatsDatabase.tracks?.Count ?? 0;
        int challenges;
        lock (weeklyChallengeLock)
            challenges = (weeklyChallengeDatabase.activeChallenge == null ? 0 : 1) +
                         (weeklyChallengeDatabase.archivedChallenges?.Count ?? 0);

        long avatarBytes = users.Sum(AvatarFileSize);
        UploadInventory uploadInventory = ScanUploadInventory();
        AnimationInventory animationInventory = ScanAnimationInventory(users);
        int notificationCount;
        long notificationBytes = 0;
        lock (notificationsLock)
        {
            notificationCount = notificationDatabase.notifications?.Count ?? 0;
            if (File.Exists(notificationsPath)) notificationBytes = new FileInfo(notificationsPath).Length;
        }

        return new DataExportInfoResponse
        {
            success = true,
            filenamePattern = "DogbeatData_YYYY-MM-DD_HH-mm.zip",
            sections = new List<DataExportSectionEstimate>
            {
                new() { id = "profiles", count = users.Count },
                new() { id = "avatars", count = users.Count(x => AvatarFileSize(x) > 0), byteSize = avatarBytes },
                new() { id = "leaderboards", count = leaderboardEntries },
                new() { id = "runAttempts", count = attempts },
                new() { id = "trackStats", count = stats },
                new() { id = "weeklyChallenges", count = challenges },
                new() { id = "uploadedTracks", count = uploadInventory.trackCount, byteSize = uploadInventory.chartAndMetadataBytes },
                new() { id = "uploadedAudio", count = uploadInventory.audioCount, byteSize = uploadInventory.audioBytes },
                new() { id = "customAnimations", count = animationInventory.skinCount, byteSize = animationInventory.bytes },
                new() { id = "notifications", count = notificationCount, byteSize = notificationBytes }
            }
        };
    }

    private DataExportFile BuildDataExportPackage(DataExportRequest request)
    {
        DateTime exportedAt = DateTime.UtcNow;
        string exportId = Guid.NewGuid().ToString("N");
        List<string> warnings = new();
        List<ExportSourceEntry> entries = new();
        Dictionary<string, int> sectionCounts = new(StringComparer.Ordinal);
        HashSet<string> packagePaths = new(StringComparer.OrdinalIgnoreCase);
        List<CompanionUserRecord> users = SnapshotExportUsers();
        Dictionary<string, string> portableByDevice = users
            .Where(x => !string.IsNullOrWhiteSpace(x.deviceId) && !string.IsNullOrWhiteSpace(x.profileId))
            .GroupBy(x => x.deviceId, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.First().profileId, StringComparer.Ordinal);
        Dictionary<string, string> portableByUniqueUsername = users
            .Where(x => !string.IsNullOrEmpty(NormalizeUsername(x.username)))
            .GroupBy(x => NormalizeUsername(x.username), StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() == 1)
            .ToDictionary(x => x.Key, x => x.First().profileId, StringComparer.OrdinalIgnoreCase);
        HashSet<string> knownPortableProfileIds =
            new(users.Select(x => x.profileId), StringComparer.Ordinal);

        List<RunAttempt> attempts = SnapshotRunAttempts();
        List<CompanionTrackStatsRecord> trackStats = SnapshotTrackStats();
        CompanionRuntimeSnapshot current = GetSnapshot();

        PortableProfilesDatabase profiles = new();
        foreach (CompanionUserRecord user in users)
        {
            List<RunAttempt> profileAttempts = attempts.Where(x => x != null &&
                string.Equals(x.profileId, user.profileId, StringComparison.Ordinal)).ToList();
            List<CompanionUploadRecord> uploads = BuildUploads(user.deviceId, user.username);
            profiles.profiles.Add(new PortableProfileRecord
            {
                profileId = user.profileId,
                username = NormalizeUsername(user.username),
                selectedTitleId = request.includeTitlesAchievements ? SafeDefinitionId(user.selectedTitleId) : string.Empty,
                featuredAchievementId = request.includeTitlesAchievements ? SafeDefinitionId(user.featuredAchievementId) : string.Empty,
                unlockedAchievementIds = request.includeTitlesAchievements
                    ? SanitizeDefinitionIds(user.unlockedAchievementIds) : new List<string>(),
                unlockedTitleIds = request.includeTitlesAchievements
                    ? SanitizeDefinitionIds(user.unlockedTitleIds) : new List<string>(),
                createdAtUtc = SafeUtcText(user.createdAt),
                updatedAtUtc = SafeUtcText(user.updatedAt),
                stats = new PortableProfileStats
                {
                    totalPlays = profileAttempts.Count(x => x.endReason != RunEndReason.Aborted),
                    totalClears = profileAttempts.Count(x => x.endReason == RunEndReason.Cleared),
                    totalFails = profileAttempts.Count(x => x.endReason == RunEndReason.Failed),
                    totalQuits = profileAttempts.Count(x => x.endReason == RunEndReason.Quit),
                    totalAborted = profileAttempts.Count(x => x.endReason == RunEndReason.Aborted),
                    uploadedTracks = uploads.Count,
                    likesReceived = uploads.Sum(x => Math.Max(0, x.likes)),
                    achievementsUnlocked = request.includeTitlesAchievements ? user.unlockedAchievementIds?.Count ?? 0 : 0,
                    titlesUnlocked = request.includeTitlesAchievements ? user.unlockedTitleIds?.Count ?? 0 : 0
                }
            });
        }
        AddJsonEntry(entries, packagePaths, "data/profiles.json", profiles, "profiles");
        sectionCounts["profiles"] = profiles.profiles.Count;
        if (request.includeTitlesAchievements) sectionCounts["titlesAchievements"] = profiles.profiles.Count;

        if (request.includeAvatars)
        {
            int avatarCount = 0;
            foreach (CompanionUserRecord user in users)
            {
                if (string.IsNullOrWhiteSpace(user.avatarFile)) continue;
                string avatarPath = GetSafeAvatarPath(user);
                if (string.IsNullOrEmpty(avatarPath) || !File.Exists(avatarPath))
                {
                    warnings.Add("Avatar missing for profile " + user.profileId + ".");
                    continue;
                }
                byte[] prefix = ReadFilePrefix(avatarPath, 32);
                if (!LooksLikePng(prefix))
                {
                    warnings.Add("Invalid avatar skipped for profile " + user.profileId + ".");
                    continue;
                }
                AddFileEntry(entries, packagePaths, "assets/avatars/" + user.profileId + "/avatar.png",
                    avatarPath, "avatars");
                avatarCount++;
            }
            sectionCounts["avatars"] = avatarCount;
        }

        if (request.includeLeaderboards)
        {
            PortableLeaderboardDatabase leaderboards = BuildPortableLeaderboards(
                current?.allTimeLeaderboards, portableByUniqueUsername);
            AddJsonEntry(entries, packagePaths, "data/leaderboards.json", leaderboards, "leaderboards");
            sectionCounts["leaderboards"] = leaderboards.entries.Count;
            if (leaderboards.unresolvedProfileCount > 0)
                warnings.Add(leaderboards.unresolvedProfileCount +
                             " leaderboard entry profile(s) could not be mapped uniquely; usernames were retained.");
        }

        if (request.includeRunAttempts)
        {
            PortableRunAttemptDatabase portableAttempts = new();
            foreach (RunAttempt attempt in attempts.Where(x => x != null))
            {
                string portableProfileId = NormalizePortableProfileId(attempt.profileId);
                if (string.IsNullOrEmpty(portableProfileId) ||
                    !knownPortableProfileIds.Contains(portableProfileId))
                {
                    portableProfileId = string.Empty;
                    portableAttempts.unresolvedProfileCount++;
                }
                portableAttempts.attempts.Add(new PortableRunAttempt
                {
                    attemptId = SafeOpaqueId(attempt.attemptId, 80),
                    profileId = portableProfileId,
                    username = NormalizeUsername(attempt.username),
                    trackId = SafeTrackId(attempt.trackId),
                    trackTitle = SanitizeDisplayText(attempt.trackTitle, 120),
                    difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(attempt.difficulty),
                    startedAtUtc = SafeUtcText(attempt.startedAtUtc),
                    endedAtUtc = SafeUtcText(attempt.endedAtUtc),
                    endReason = attempt.endReason.ToString(),
                    progressNormalized = Math.Clamp(attempt.progressNormalized, 0f, 1f),
                    score = Math.Max(0, attempt.score),
                    maxCombo = Math.Max(0, attempt.maxCombo),
                    perfectCount = Math.Max(0, attempt.perfectCount),
                    goodCount = Math.Max(0, attempt.goodCount),
                    badCount = Math.Max(0, attempt.badCount),
                    missCount = Math.Max(0, attempt.missCount),
                    finalForm = SanitizeIdentifier(attempt.finalForm, 48),
                    wasQrRegistered = attempt.wasQrRegistered,
                    wasWeeklyChallenge = attempt.wasWeeklyChallenge,
                    weeklyChallengeId = SafeOpaqueId(attempt.weeklyChallengeId, 80),
                    isLeaderboardScore = attempt.isLeaderboardScore
                });
            }
            AddJsonEntry(entries, packagePaths, "data/run-attempts.json", portableAttempts, "runAttempts");
            sectionCounts["runAttempts"] = portableAttempts.attempts.Count;
            if (portableAttempts.unresolvedProfileCount > 0)
                warnings.Add(portableAttempts.unresolvedProfileCount +
                             " run attempt profile(s) were not safely resolvable and were exported without profileId.");
        }

        if (request.includeTrackStats)
        {
            PortableTrackStatsDatabase portableStats = new();
            foreach (CompanionTrackStatsRecord stats in trackStats.Where(x => x != null))
            {
                HashSet<string> likerIds = new(StringComparer.Ordinal);
                foreach (string profileId in stats.likedByProfileIds ?? new List<string>())
                {
                    string normalized = NormalizePortableProfileId(profileId);
                    if (knownPortableProfileIds.Contains(normalized)) likerIds.Add(normalized);
                }
                foreach (string username in stats.likedByUsernames ?? new List<string>())
                    if (portableByUniqueUsername.TryGetValue(NormalizeUsername(username), out string profileId))
                        likerIds.Add(profileId);
                int unresolvedLikes = Math.Max(0, stats.likesTotal - likerIds.Count);
                portableStats.unresolvedLikeCount += unresolvedLikes;
                portableStats.tracks.Add(new PortableTrackStats
                {
                    trackId = SafeTrackId(stats.trackId),
                    totalTimesPlayed = Math.Max(0, stats.totalTimesPlayed),
                    timesPlayedByDifficulty = stats.timesPlayedByDifficulty?.Where(x => x != null)
                        .Select(x => new CompanionDifficultyPlayCount
                        {
                            difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(x.difficulty),
                            count = Math.Max(0, x.count)
                        }).ToList() ?? new List<CompanionDifficultyPlayCount>(),
                    likesTotal = Math.Max(0, stats.likesTotal),
                    likerProfileIds = likerIds.OrderBy(x => x, StringComparer.Ordinal).ToList(),
                    aggregateLikeCount = unresolvedLikes,
                    lastPlayedAtUtc = SafeUtcText(stats.lastPlayedAt),
                    weeklyChallengeCount = Math.Max(0, stats.weeklyChallengeCount),
                    featuredCount = Math.Max(0, stats.featuredCount),
                    aggregateCountersRequireConservativeMerge = true
                });
            }
            AddJsonEntry(entries, packagePaths, "data/track-stats.json", portableStats, "trackStats");
            sectionCounts["trackStats"] = portableStats.tracks.Count;
            if (portableStats.unresolvedLikeCount > 0)
                warnings.Add(portableStats.unresolvedLikeCount +
                             " like(s) are aggregate-only and will require conservative merge.");
        }

        if (request.includeWeeklyChallenges)
        {
            PortableWeeklyChallengeDatabase weekly = SnapshotPortableWeeklyChallenges();
            AddJsonEntry(entries, packagePaths, "data/weekly-challenges.json", weekly, "weeklyChallenges");
            sectionCounts["weeklyChallenges"] = (weekly.activeChallenge == null ? 0 : 1) + weekly.archivedChallenges.Count;
        }

        if (request.includeUploadedCharts || request.includeUploadedAudio)
        {
            ExportUploadedTracks(request, entries, packagePaths, sectionCounts, warnings,
                portableByDevice, portableByUniqueUsername);
        }

        if (request.includeCustomAnimations)
            ExportCustomAnimations(entries, packagePaths, sectionCounts, warnings, portableByDevice);

        if (request.includeNotifications)
        {
            PortableNotificationDatabase notifications =
                SnapshotPortableNotifications(portableByUniqueUsername);
            AddJsonEntry(entries, packagePaths, "data/notifications.json", notifications, "notifications");
            sectionCounts["notifications"] = notifications.notifications.Count;
            if (notifications.unresolvedProfileCount > 0)
                warnings.Add(notifications.unresolvedProfileCount +
                             " notification profile reference(s) could not be mapped uniquely.");
        }

        FinalizeEntryMetadata(entries);
        DataExportManifest manifest = BuildManifest(request, exportedAt, exportId, entries, sectionCounts, warnings);
        AddJsonEntry(entries, packagePaths, "manifest.json", manifest, "manifest");
        FinalizeEntryMetadata(entries.Where(x => string.IsNullOrEmpty(x.sha256)).ToList());

        DataExportChecksums checksums = new();
        foreach (ExportSourceEntry entry in entries.OrderBy(x => x.relativePath, StringComparer.Ordinal))
            checksums.files.Add(new DataExportChecksum
            {
                relativePath = entry.relativePath,
                sha256 = entry.sha256,
                byteSize = entry.byteSize
            });
        AddJsonEntry(entries, packagePaths, "checksums.json", checksums, "checksums");

        Directory.CreateDirectory(dataExportTemporaryRoot);
        string temporaryPath = Path.Combine(dataExportTemporaryRoot, ".export-" + exportId + ".zip");
        try
        {
            using FileStream output = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using ZipArchive archive = new(output, ZipArchiveMode.Create, false, Encoding.UTF8);
            foreach (ExportSourceEntry source in entries)
            {
                System.IO.Compression.CompressionLevel compression =
                    source.relativePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                    source.relativePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        ? System.IO.Compression.CompressionLevel.Fastest
                        : System.IO.Compression.CompressionLevel.Optimal;
                ZipArchiveEntry zipEntry = archive.CreateEntry(source.relativePath, compression);
                zipEntry.LastWriteTime = new DateTimeOffset(exportedAt);
                using Stream destination = zipEntry.Open();
                if (source.bytes != null)
                    destination.Write(source.bytes, 0, source.bytes.Length);
                else
                {
                    using FileStream input = new(source.sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    CopyExportSourceAndVerify(input, destination, source);
                }
            }
        }
        catch
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
            throw;
        }

        return new DataExportFile
        {
            path = temporaryPath,
            filename = "DogbeatData_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm", CultureInfo.InvariantCulture) + ".zip"
        };
    }

    private static void CopyExportSourceAndVerify(Stream input, Stream destination, ExportSourceEntry expected)
    {
        byte[] buffer = new byte[64 * 1024];
        long bytesWritten = 0;
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            bytesWritten += read;
            hash.AppendData(buffer, 0, read);
            destination.Write(buffer, 0, read);
        }
        string actualHash = ToLowerHex(hash.GetHashAndReset());
        if (bytesWritten != expected.byteSize ||
            !string.Equals(actualHash, expected.sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("An export source file changed while the package was being created.");
    }

    private PortableLeaderboardDatabase BuildPortableLeaderboards(
        IEnumerable<CompanionAllTimeLeaderboardSnapshot> source,
        Dictionary<string, string> portableByUniqueUsername)
    {
        PortableLeaderboardDatabase result = new();
        foreach (CompanionAllTimeLeaderboardSnapshot board in source ?? Enumerable.Empty<CompanionAllTimeLeaderboardSnapshot>())
        {
            string trackId = SafeTrackId(board?.trackId);
            string difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(board?.difficulty);
            foreach (CompanionLeaderboardEntry entry in board?.entries ?? new List<CompanionLeaderboardEntry>())
            {
                string username = NormalizeUsername(entry?.username);
                string profileId = portableByUniqueUsername.TryGetValue(username, out string mapped) ? mapped : string.Empty;
                if (string.IsNullOrEmpty(profileId) && !string.IsNullOrEmpty(username))
                    result.unresolvedProfileCount++;
                string runId = SafeOpaqueId(entry?.runId, 80);
                result.entries.Add(new PortableLeaderboardEntry
                {
                    runId = runId,
                    legacyFingerprint = string.IsNullOrEmpty(runId)
                        ? BuildLegacyScoreFingerprint(trackId, difficulty, username, entry?.score ?? 0,
                            SafeUtcText(entry?.timestampUtc), entry?.wasQrRegistered ?? false)
                        : string.Empty,
                    profileId = profileId,
                    username = username,
                    trackId = trackId,
                    trackTitle = SanitizeDisplayText(board?.trackTitle, 120),
                    difficulty = difficulty,
                    score = Math.Max(0, entry?.score ?? 0),
                    maxCombo = 0,
                    perfectCount = 0,
                    goodCount = 0,
                    badCount = 0,
                    missCount = 0,
                    hasDetailedMetrics = false,
                    timestampUtc = SafeUtcText(entry?.timestampUtc),
                    wasQrRegistered = entry?.wasQrRegistered ?? false,
                    chartHash = string.Empty,
                    leaderboardPositionAtExport = Math.Max(1, entry?.position ?? 1),
                    sourceContext = "playerprefs-global-all-time"
                });
            }
        }
        return result;
    }

    private void ExportUploadedTracks(DataExportRequest request, List<ExportSourceEntry> entries,
        HashSet<string> packagePaths, Dictionary<string, int> sectionCounts, List<string> warnings,
        Dictionary<string, string> portableByDevice, Dictionary<string, string> portableByUniqueUsername)
    {
        int exportedTracks = 0;
        int exportedAudio = 0;
        if (!Directory.Exists(userTracksRoot))
        {
            sectionCounts["uploadedTracks"] = 0;
            sectionCounts["uploadedAudio"] = 0;
            return;
        }

        string safeRoot = SafeRoot(userTracksRoot);
        foreach (string folder in Directory.GetDirectories(safeRoot).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            if (!IsInsideRoot(folder, safeRoot) ||
                (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
                string.Equals(Path.GetFileName(folder), "_staging", StringComparison.OrdinalIgnoreCase))
                continue;
            string metadataPath = FindFile(folder, "metadata.json");
            string audioPath = FindFile(folder, "song.mp3");
            if (string.IsNullOrEmpty(metadataPath) || string.IsNullOrEmpty(audioPath))
                continue;
            UserTrackUploadMetadata metadata;
            try { metadata = JsonUtility.FromJson<UserTrackUploadMetadata>(File.ReadAllText(metadataPath)); }
            catch { metadata = null; }
            if (metadata == null) continue;

            List<KeyValuePair<string, byte[]>> charts = new();
            foreach (string difficulty in new[] { "easy", "medium", "hard" })
            {
                string chartPath = FindFile(folder, "chart_" + difficulty + ".json");
                if (string.IsNullOrEmpty(chartPath)) continue;
                try
                {
                    RhythmChart chart = JsonUtility.FromJson<RhythmChart>(File.ReadAllText(chartPath));
                    if (chart?.events == null) continue;
                    chart.source = "song.mp3";
                    charts.Add(new KeyValuePair<string, byte[]>(difficulty,
                        Encoding.UTF8.GetBytes(JsonUtility.ToJson(chart, true))));
                }
                catch { }
            }
            if (charts.Count == 0) continue;

            string rawUploadId = string.IsNullOrWhiteSpace(metadata.id) ? Path.GetFileName(folder) : metadata.id.Trim();
            string uploadId = SanitizeIdentifier(rawUploadId, 80);
            if (string.IsNullOrEmpty(uploadId))
            {
                warnings.Add("An uploaded track with an unsafe ID was skipped.");
                continue;
            }
            string profileId = string.Empty;
            if (!string.IsNullOrWhiteSpace(metadata.uploaderDeviceId))
                portableByDevice.TryGetValue(metadata.uploaderDeviceId, out profileId);
            if (string.IsNullOrEmpty(profileId))
                portableByUniqueUsername.TryGetValue(NormalizeUsername(metadata.uploaderUsername), out profileId);

            if (request.includeUploadedCharts)
            {
                PortableUploadMetadata sanitized = new()
                {
                    id = uploadId,
                    trackId = "user:" + uploadId,
                    title = SanitizeDisplayText(metadata.title, 120),
                    artist = SanitizeDisplayText(metadata.artist, 120),
                    sourceType = SanitizeIdentifier(metadata.sourceType, 32),
                    sourceUrl = SafePublicUrl(metadata.sourceUrl),
                    sourcePlatform = SanitizeIdentifier(metadata.sourcePlatform, 32),
                    originalSourceUrl = SafePublicUrl(metadata.originalSource),
                    originalTrackId = SafeOpaqueId(metadata.originalTrackId, 120),
                    tags = (metadata.tags ?? Array.Empty<string>()).Select(x => SanitizeDisplayText(x, 40))
                        .Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(32).ToArray(),
                    audioFile = "song.mp3",
                    availableDifficulties = charts.Select(x => x.Key).ToArray(),
                    duration = Math.Max(0f, metadata.duration),
                    dateAddedUtc = SafeUtcText(metadata.dateAdded),
                    uploaderProfileId = profileId ?? string.Empty,
                    uploaderUsername = NormalizeUsername(metadata.uploaderUsername),
                    generationStatus = "ready",
                    allowCompanionDownload = metadata.allowCompanionDownload,
                    overrideCompanionDownload = metadata.overrideCompanionDownload
                };
                AddJsonEntry(entries, packagePaths, "uploads/" + uploadId + "/metadata.json", sanitized, "uploadedTracks");
                foreach (KeyValuePair<string, byte[]> chart in charts)
                    AddBytesEntry(entries, packagePaths,
                        "uploads/" + uploadId + "/chart_" + chart.Key + ".json", chart.Value, "uploadedTracks");
                exportedTracks++;
            }

            if (request.includeUploadedAudio)
            {
                if (File.Exists(audioPath) && new FileInfo(audioPath).Length > 0 && LooksLikeMp3(ReadFilePrefix(audioPath, 16)))
                {
                    AddFileEntry(entries, packagePaths, "uploads/" + uploadId + "/song.mp3", audioPath, "uploadedAudio");
                    exportedAudio++;
                }
                else
                    warnings.Add("Audio missing or invalid for uploaded track " + uploadId + ".");
            }
        }
        sectionCounts["uploadedTracks"] = exportedTracks;
        sectionCounts["uploadedAudio"] = exportedAudio;
    }

    private void ExportCustomAnimations(List<ExportSourceEntry> entries, HashSet<string> packagePaths,
        Dictionary<string, int> sectionCounts, List<string> warnings,
        Dictionary<string, string> portableByDevice)
    {
        List<AnimationSkinRuntime> skins;
        lock (animationCatalogLock)
            skins = animationCatalog.Where(x => x != null && !x.isPublic && !string.IsNullOrWhiteSpace(x.ownerDeviceId))
                .ToList();
        int skinCount = 0;
        foreach (AnimationSkinRuntime skin in skins)
        {
            if (!portableByDevice.TryGetValue(skin.ownerDeviceId, out string profileId)) continue;
            string skinId = SanitizeIdentifier(skin.id, 48);
            if (string.IsNullOrEmpty(skinId) || IsProtectedSystemSkinId(skinId)) continue;
            PortableSkinMetadata metadata = new()
            {
                id = skinId,
                displayName = SanitizeDisplayText(skin.displayName, 60),
                author = NormalizeUsername(skin.author),
                fps = Math.Clamp(skin.fps, 1, 60),
                isDefault = false,
                isPublic = false,
                ownerProfileId = profileId
            };
            string prefix = "animations/" + profileId + "/" + skinId + "/";
            AddJsonEntry(entries, packagePaths, prefix + "skin.json", metadata, "customAnimations");
            int framesAdded = 0;
            foreach (AnimationStateRuntime state in skin.states)
            {
                string stateId = SanitizeIdentifier(state.id, 48);
                if (string.IsNullOrEmpty(stateId) || !IsKnownAnimationState(stateId)) continue;
                int index = 0;
                foreach (string frame in state.frames ?? Array.Empty<string>())
                {
                    try
                    {
                        string path = Path.GetFullPath(frame);
                        if (!IsInsideRoot(path, skin.root) || !File.Exists(path) ||
                            !LooksLikePng(ReadFilePrefix(path, 32))) continue;
                        AddFileEntry(entries, packagePaths,
                            prefix + stateId + "/" + index.ToString("D3", CultureInfo.InvariantCulture) + ".png",
                            path, "customAnimations");
                        index++;
                        framesAdded++;
                    }
                    catch { }
                }
            }
            if (framesAdded == 0)
                warnings.Add("Custom animation " + skinId + " contained no exportable PNG frames.");
            else
                skinCount++;
        }
        sectionCounts["customAnimations"] = skinCount;
    }

    private PortableNotificationDatabase SnapshotPortableNotifications(
        Dictionary<string, string> portableByUniqueUsername)
    {
        PortableNotificationDatabase result = new();
        lock (notificationsLock)
        {
            foreach (CompanionNotificationItem item in notificationDatabase.notifications ?? new List<CompanionNotificationItem>())
            {
                string recipient = NormalizeUsername(item?.recipientUsername);
                string actor = NormalizeUsername(item?.actorUsername);
                portableByUniqueUsername.TryGetValue(recipient, out string recipientProfileId);
                portableByUniqueUsername.TryGetValue(actor, out string actorProfileId);
                if (!string.IsNullOrEmpty(recipient) && string.IsNullOrEmpty(recipientProfileId))
                    result.unresolvedProfileCount++;
                result.notifications.Add(new PortableNotification
                {
                    id = SafeOpaqueId(item?.id, 100),
                    recipientProfileId = recipientProfileId ?? string.Empty,
                    recipientUsername = recipient,
                    actorProfileId = actorProfileId ?? string.Empty,
                    actorUsername = actor,
                    category = SanitizeIdentifier(item?.category, 48),
                    title = SanitizeDisplayText(item?.title, 120),
                    message = SanitizeDisplayText(item?.message, 600),
                    createdUtc = SafeUtcText(item?.createdUtc),
                    readUtc = SafeUtcText(item?.readUtc),
                    trackId = SafeTrackId(item?.trackId),
                    trackTitle = SanitizeDisplayText(item?.trackTitle, 120),
                    achievementId = SafeDefinitionId(item?.achievementId),
                    titleId = SafeDefinitionId(item?.titleId),
                    weeklyChallengeId = SafeOpaqueId(item?.weeklyChallengeId, 80),
                    actionType = SanitizeIdentifier(item?.actionType, 32),
                    actionTarget = SafeNotificationTarget(item?.actionTarget),
                    sourceId = SafeOpaqueId(item?.sourceId, 160)
                });
            }
            foreach (CompanionNotificationPreferenceRecord preference in notificationDatabase.preferences ??
                     new List<CompanionNotificationPreferenceRecord>())
            {
                string username = NormalizeUsername(preference?.username);
                portableByUniqueUsername.TryGetValue(username, out string profileId);
                result.preferences.Add(new PortableNotificationPreference
                {
                    profileId = profileId ?? string.Empty,
                    username = username,
                    titleUnlockedEnabled = preference?.titleUnlockedEnabled ?? true,
                    achievementUnlockedEnabled = preference?.achievementUnlockedEnabled ?? true,
                    weeklyScoreBeatenEnabled = preference?.weeklyScoreBeatenEnabled ?? true,
                    uploadLikedEnabled = preference?.uploadLikedEnabled ?? true,
                    adminAnnouncementEnabled = preference?.adminAnnouncementEnabled ?? true
                });
            }
        }
        return result;
    }

    private PortableWeeklyChallengeDatabase SnapshotPortableWeeklyChallenges()
    {
        lock (weeklyChallengeLock)
            return new PortableWeeklyChallengeDatabase
            {
                activeChallenge = SanitizeWeeklyChallenge(weeklyChallengeDatabase.activeChallenge),
                archivedChallenges = (weeklyChallengeDatabase.archivedChallenges ?? new List<WeeklyChallenge>())
                    .Where(x => x != null).Select(SanitizeWeeklyChallenge).ToList()
            };
    }

    private static PortableWeeklyChallenge SanitizeWeeklyChallenge(WeeklyChallenge source)
    {
        if (source == null) return null;
        return new PortableWeeklyChallenge
        {
            id = SafeOpaqueId(source.id, 80),
            trackId = SafeTrackId(source.trackId),
            difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(source.difficulty),
            title = SanitizeDisplayText(source.title, 120),
            artist = SanitizeDisplayText(source.artist, 120),
            sourceType = SanitizeIdentifier(source.sourceType, 32),
            sourceUrl = SafePublicUrl(source.sourceUrl),
            startUtc = SafeUtcText(source.startUtc),
            endUtc = SafeUtcText(source.endUtc),
            isActive = source.isActive,
            createdByUsername = NormalizeUsername(source.createdByUsername),
            createdFrom = SanitizeIdentifier(source.createdFrom, 32),
            archivedAtUtc = SafeUtcText(source.archivedAt)
        };
    }

    private List<CompanionUserRecord> SnapshotExportUsers()
    {
        lock (usersLock)
            return userDatabase.users.Where(x => x != null && !string.IsNullOrEmpty(NormalizePortableProfileId(x.profileId)))
                .Select(CloneExportUser).ToList();
    }

    private static CompanionUserRecord CloneExportUser(CompanionUserRecord user)
    {
        if (user == null) return null;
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
            unlockedTitleIds = user.unlockedTitleIds?.ToList() ?? new List<string>(),
            unlockedAchievementIds = user.unlockedAchievementIds?.ToList() ?? new List<string>(),
            createdAt = user.createdAt,
            updatedAt = user.updatedAt
        };
    }

    private List<RunAttempt> SnapshotRunAttempts()
    {
        lock (runAttemptsLock)
            return (runAttemptDatabase.attempts ?? new List<RunAttempt>()).Where(x => x != null)
                .Select(x => new RunAttempt
                {
                    attemptId = x.attemptId, username = x.username, profileId = x.profileId,
                    trackId = x.trackId, trackTitle = x.trackTitle, difficulty = x.difficulty,
                    startedAtUtc = x.startedAtUtc, endedAtUtc = x.endedAtUtc, endReason = x.endReason,
                    progressNormalized = x.progressNormalized, score = x.score, maxCombo = x.maxCombo,
                    perfectCount = x.perfectCount, goodCount = x.goodCount, badCount = x.badCount,
                    missCount = x.missCount, finalForm = x.finalForm, wasQrRegistered = x.wasQrRegistered,
                    wasWeeklyChallenge = x.wasWeeklyChallenge, weeklyChallengeId = x.weeklyChallengeId,
                    isLeaderboardScore = x.isLeaderboardScore
                }).ToList();
    }

    private List<CompanionTrackStatsRecord> SnapshotTrackStats()
    {
        lock (statsLock)
            return (trackStatsDatabase.tracks ?? new List<CompanionTrackStatsRecord>())
                .Where(x => x != null).Select(x => CopyTrackStats(x, x.trackId)).ToList();
    }

    private string GetSafeAvatarPath(CompanionUserRecord user)
    {
        if (user == null || string.IsNullOrWhiteSpace(user.avatarFile)) return string.Empty;
        try
        {
            string root = GetProfileDeviceRoot(user.deviceId);
            string path = Path.GetFullPath(Path.Combine(root, "avatar.png"));
            return !string.IsNullOrEmpty(root) && IsInsideRoot(path, root) ? path : string.Empty;
        }
        catch { return string.Empty; }
    }

    private long AvatarFileSize(CompanionUserRecord user)
    {
        string path = GetSafeAvatarPath(user);
        try { return File.Exists(path) ? Math.Max(0, new FileInfo(path).Length) : 0; }
        catch { return 0; }
    }

    private UploadInventory ScanUploadInventory()
    {
        UploadInventory result = new();
        if (!Directory.Exists(userTracksRoot)) return result;
        try
        {
            string root = SafeRoot(userTracksRoot);
            foreach (string folder in Directory.GetDirectories(root))
            {
                if (!IsInsideRoot(folder, root) || string.Equals(Path.GetFileName(folder), "_staging", StringComparison.OrdinalIgnoreCase))
                    continue;
                string metadata = FindFile(folder, "metadata.json");
                string audio = FindFile(folder, "song.mp3");
                string[] charts = new[] { "easy", "medium", "hard" }.Select(x => FindFile(folder, "chart_" + x + ".json"))
                    .Where(x => !string.IsNullOrEmpty(x)).ToArray();
                if (string.IsNullOrEmpty(metadata) || string.IsNullOrEmpty(audio) || charts.Length == 0) continue;
                result.trackCount++;
                result.audioCount++;
                result.chartAndMetadataBytes += new FileInfo(metadata).Length + charts.Sum(x => new FileInfo(x).Length);
                result.audioBytes += new FileInfo(audio).Length;
            }
        }
        catch { }
        return result;
    }

    private AnimationInventory ScanAnimationInventory(List<CompanionUserRecord> users)
    {
        HashSet<string> devices = new(users.Select(x => x.deviceId), StringComparer.Ordinal);
        AnimationInventory result = new();
        lock (animationCatalogLock)
        {
            foreach (AnimationSkinRuntime skin in animationCatalog.Where(x => x != null && !x.isPublic &&
                         devices.Contains(x.ownerDeviceId)))
            {
                result.skinCount++;
                foreach (string frame in skin.states.SelectMany(x => x.frames ?? Array.Empty<string>()))
                    try { if (File.Exists(frame)) result.bytes += new FileInfo(frame).Length; } catch { }
                try
                {
                    string metadata = Path.Combine(skin.root, "skin.json");
                    if (File.Exists(metadata)) result.bytes += new FileInfo(metadata).Length;
                }
                catch { }
            }
        }
        return result;
    }

    private DataExportManifest BuildManifest(DataExportRequest request, DateTime exportedAt, string exportId,
        List<ExportSourceEntry> entries, Dictionary<string, int> sectionCounts, List<string> warnings)
    {
        List<string> included = new() { "profiles" };
        if (request.includeAvatars) included.Add("avatars");
        if (request.includeLeaderboards) included.Add("leaderboards");
        if (request.includeRunAttempts) included.Add("runAttempts");
        if (request.includeTrackStats) included.Add("trackStats");
        if (request.includeTitlesAchievements) included.Add("titlesAchievements");
        if (request.includeWeeklyChallenges) included.Add("weeklyChallenges");
        if (request.includeUploadedCharts) included.Add("uploadedTracks");
        if (request.includeUploadedAudio) included.Add("uploadedAudio");
        if (request.includeCustomAnimations) included.Add("customAnimations");
        if (request.includeNotifications) included.Add("notifications");
        return new DataExportManifest
        {
            schemaVersion = DataExportSchemaVersion,
            gameVersion = dataExportGameVersion,
            exportedAtUtc = exportedAt.ToString("O", CultureInfo.InvariantCulture),
            exportId = exportId,
            includedSections = included,
            sections = included.Select(id => new DataExportSectionSummary
            {
                id = id,
                count = sectionCounts.TryGetValue(id, out int count) ? count : 0,
                byteSize = entries.Where(x => string.Equals(x.section, id, StringComparison.Ordinal))
                    .Sum(x => x.byteSize)
            }).ToList(),
            includesUploadedAudio = request.includeUploadedAudio,
            includesUploadedCharts = request.includeUploadedCharts,
            includesCustomAnimations = request.includeCustomAnimations,
            includesNotifications = request.includeNotifications,
            warnings = warnings.Distinct(StringComparer.Ordinal).ToList()
        };
    }

    private static void AddJsonEntry(List<ExportSourceEntry> entries, HashSet<string> packagePaths,
        string relativePath, object value, string section)
    {
        AddBytesEntry(entries, packagePaths, relativePath,
            Encoding.UTF8.GetBytes(JsonUtility.ToJson(value, true)), section);
    }

    private static void AddBytesEntry(List<ExportSourceEntry> entries, HashSet<string> packagePaths,
        string relativePath, byte[] bytes, string section)
    {
        string safePath = ValidatePackagePath(relativePath);
        if (!packagePaths.Add(safePath)) throw new InvalidDataException("Duplicate export package path.");
        entries.Add(new ExportSourceEntry
        {
            relativePath = safePath,
            bytes = bytes ?? Array.Empty<byte>(),
            byteSize = bytes?.LongLength ?? 0,
            section = section ?? string.Empty
        });
    }

    private static void AddFileEntry(List<ExportSourceEntry> entries, HashSet<string> packagePaths,
        string relativePath, string sourcePath, string section)
    {
        string safePath = ValidatePackagePath(relativePath);
        string fullSource = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSource)) throw new FileNotFoundException("Export source file is missing.");
        if (!packagePaths.Add(safePath)) throw new InvalidDataException("Duplicate export package path.");
        entries.Add(new ExportSourceEntry
        {
            relativePath = safePath,
            sourcePath = fullSource,
            byteSize = new FileInfo(fullSource).Length,
            section = section ?? string.Empty
        });
    }

    private static string ValidatePackagePath(string value)
    {
        string rawPath = (value ?? string.Empty).Replace('\\', '/');
        if (string.IsNullOrEmpty(rawPath) || rawPath.StartsWith("/", StringComparison.Ordinal) ||
            Path.IsPathRooted(rawPath))
            throw new InvalidDataException("Unsafe export package path.");
        string path = rawPath.Trim('/');
        if (string.IsNullOrEmpty(path) || path.Contains("../", StringComparison.Ordinal) ||
            path.Contains("/..", StringComparison.Ordinal) ||
            path.Split('/').Any(segment => segment is "." or "..") ||
            path.Contains(':') || path.Any(char.IsControl))
            throw new InvalidDataException("Unsafe export package path.");
        return path;
    }

    private static void FinalizeEntryMetadata(List<ExportSourceEntry> entries)
    {
        foreach (ExportSourceEntry entry in entries)
        {
            if (!string.IsNullOrEmpty(entry.sha256)) continue;
            using SHA256 sha = SHA256.Create();
            byte[] hash;
            if (entry.bytes != null)
                hash = sha.ComputeHash(entry.bytes);
            else
            {
                using FileStream input = new(entry.sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                hash = sha.ComputeHash(input);
            }
            entry.sha256 = ToLowerHex(hash);
        }
    }

    private static string BuildLegacyScoreFingerprint(string trackId, string difficulty, string username,
        int score, string timestampUtc, bool wasQrRegistered)
    {
        string canonical = string.Join("\n", new[]
        {
            trackId ?? string.Empty,
            difficulty ?? string.Empty,
            username ?? string.Empty,
            Math.Max(0, score).ToString(CultureInfo.InvariantCulture),
            timestampUtc ?? string.Empty,
            wasQrRegistered ? "1" : "0"
        });
        using SHA256 sha = SHA256.Create();
        return ToLowerHex(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical)));
    }

    private static string ToLowerHex(byte[] bytes)
    {
        StringBuilder result = new((bytes?.Length ?? 0) * 2);
        foreach (byte value in bytes ?? Array.Empty<byte>())
            result.Append(value.ToString("x2", CultureInfo.InvariantCulture));
        return result.ToString();
    }

    private static string SafeOpaqueId(string value, int maxLength)
    {
        string cleaned = new((value ?? string.Empty).Trim()
            .Where(x => char.IsLetterOrDigit(x) || x is '-' or '_' or ':' or '.').ToArray());
        return cleaned.Length > maxLength ? cleaned.Substring(0, maxLength) : cleaned;
    }

    private static string SafeTrackId(string value)
    {
        string candidate = value?.Trim() ?? string.Empty;
        if (LooksLikeLocalPath(candidate)) return string.Empty;
        string cleaned = new(candidate.Where(x => !char.IsControl(x) && x != '<' && x != '>').ToArray());
        return cleaned.Length > 160 ? cleaned.Substring(0, 160) : cleaned;
    }
    private static string SafeDefinitionId(string value) => SafeOpaqueId(value, 100);

    private static List<string> SanitizeDefinitionIds(IEnumerable<string> values)
    {
        return (values ?? Enumerable.Empty<string>()).Select(SafeDefinitionId)
            .Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string SafeUtcText(string value)
    {
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsed)
            ? parsed.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    private static string SafePublicUrl(string value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out Uri uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            !uri.Host.Contains('.') ||
            System.Net.IPAddress.TryParse(uri.Host, out _))
            return string.Empty;
        UriBuilder sanitized = new(uri)
        {
            Query = string.Empty,
            Fragment = string.Empty,
            UserName = string.Empty,
            Password = string.Empty
        };
        return sanitized.Uri.AbsoluteUri;
    }

    private static string SafeNotificationTarget(string value)
    {
        string target = value?.Trim() ?? string.Empty;
        if (LooksLikeLocalPath(target)) return string.Empty;
        if (Uri.TryCreate(target, UriKind.Absolute, out Uri uri))
            return SafePublicUrl(uri.AbsoluteUri);
        return SafeOpaqueId(target, 160);
    }

    internal sealed class DataExportFile
    {
        public string path = string.Empty;
        public string filename = string.Empty;
    }

    private sealed class ExportSourceEntry
    {
        public string relativePath = string.Empty;
        public string sourcePath = string.Empty;
        public byte[] bytes;
        public long byteSize;
        public string sha256 = string.Empty;
        public string section = string.Empty;
    }

    private sealed class UploadInventory
    {
        public int trackCount;
        public int audioCount;
        public long chartAndMetadataBytes;
        public long audioBytes;
    }

    private sealed class AnimationInventory
    {
        public int skinCount;
        public long bytes;
    }

    [Serializable]
    private sealed class DataExportRequest
    {
        public string deviceId = string.Empty;
        public string username = string.Empty;
        public string password = string.Empty;
        public bool includeProfiles = true;
        public bool includeAvatars = true;
        public bool includeLeaderboards = true;
        public bool includeRunAttempts = true;
        public bool includeTrackStats = true;
        public bool includeTitlesAchievements = true;
        public bool includeWeeklyChallenges = true;
        public bool includeUploadedCharts = true;
        public bool includeUploadedAudio = false;
        public bool includeCustomAnimations = false;
        public bool includeNotifications = false;
    }

    [Serializable]
    private sealed class DataExportInfoResponse
    {
        public bool success;
        public string filenamePattern = string.Empty;
        public List<DataExportSectionEstimate> sections = new();
    }

    [Serializable]
    private sealed class DataExportSectionEstimate
    {
        public string id = string.Empty;
        public int count;
        public long byteSize;
    }

    [Serializable]
    private sealed class DataExportManifest
    {
        public string schemaVersion = string.Empty;
        public string gameVersion = string.Empty;
        public string exportedAtUtc = string.Empty;
        public string exportId = string.Empty;
        public List<string> includedSections = new();
        public List<DataExportSectionSummary> sections = new();
        public bool includesUploadedAudio;
        public bool includesUploadedCharts;
        public bool includesCustomAnimations;
        public bool includesNotifications;
        public List<string> warnings = new();
    }

    [Serializable]
    private sealed class DataExportSectionSummary
    {
        public string id = string.Empty;
        public int count;
        public long byteSize;
    }

    [Serializable]
    private sealed class DataExportChecksums
    {
        public string algorithm = "SHA-256";
        public bool checksumsFileExcluded = true;
        public List<DataExportChecksum> files = new();
    }

    [Serializable]
    private sealed class DataExportChecksum
    {
        public string relativePath = string.Empty;
        public string sha256 = string.Empty;
        public long byteSize;
    }

    [Serializable]
    private sealed class PortableProfilesDatabase
    {
        public List<PortableProfileRecord> profiles = new();
    }

    [Serializable]
    private sealed class PortableProfileRecord
    {
        public string profileId = string.Empty;
        public string username = string.Empty;
        public string selectedTitleId = string.Empty;
        public string featuredAchievementId = string.Empty;
        public List<string> unlockedAchievementIds = new();
        public List<string> unlockedTitleIds = new();
        public string createdAtUtc = string.Empty;
        public string updatedAtUtc = string.Empty;
        public PortableProfileStats stats = new();
    }

    [Serializable]
    private sealed class PortableProfileStats
    {
        public int totalPlays;
        public int totalClears;
        public int totalFails;
        public int totalQuits;
        public int totalAborted;
        public int uploadedTracks;
        public int likesReceived;
        public int achievementsUnlocked;
        public int titlesUnlocked;
    }

    [Serializable]
    private sealed class PortableLeaderboardDatabase
    {
        public string semantics = "global-all-time";
        public string legacyFingerprintAlgorithm =
            "SHA-256(trackId\\ndifficulty\\nnormalizedUsername\\nscore\\ntimestampUtc\\nwasQrRegistered)";
        public int unresolvedProfileCount;
        public List<PortableLeaderboardEntry> entries = new();
    }

    [Serializable]
    private sealed class PortableLeaderboardEntry
    {
        public string runId = string.Empty;
        public string legacyFingerprint = string.Empty;
        public string profileId = string.Empty;
        public string username = string.Empty;
        public string trackId = string.Empty;
        public string trackTitle = string.Empty;
        public string difficulty = string.Empty;
        public int score;
        public int maxCombo;
        public int perfectCount;
        public int goodCount;
        public int badCount;
        public int missCount;
        public bool hasDetailedMetrics;
        public string timestampUtc = string.Empty;
        public bool wasQrRegistered;
        public string chartHash = string.Empty;
        public int leaderboardPositionAtExport;
        public string sourceContext = string.Empty;
    }

    [Serializable]
    private sealed class PortableRunAttemptDatabase
    {
        public int unresolvedProfileCount;
        public List<PortableRunAttempt> attempts = new();
    }

    [Serializable]
    private sealed class PortableRunAttempt
    {
        public string attemptId = string.Empty;
        public string profileId = string.Empty;
        public string username = string.Empty;
        public string trackId = string.Empty;
        public string trackTitle = string.Empty;
        public string difficulty = string.Empty;
        public string startedAtUtc = string.Empty;
        public string endedAtUtc = string.Empty;
        public string endReason = string.Empty;
        public float progressNormalized;
        public int score;
        public int maxCombo;
        public int perfectCount;
        public int goodCount;
        public int badCount;
        public int missCount;
        public string finalForm = string.Empty;
        public bool wasQrRegistered;
        public bool wasWeeklyChallenge;
        public string weeklyChallengeId = string.Empty;
        public bool isLeaderboardScore;
    }

    [Serializable]
    private sealed class PortableTrackStatsDatabase
    {
        public int unresolvedLikeCount;
        public List<PortableTrackStats> tracks = new();
    }

    [Serializable]
    private sealed class PortableTrackStats
    {
        public string trackId = string.Empty;
        public int totalTimesPlayed;
        public List<CompanionDifficultyPlayCount> timesPlayedByDifficulty = new();
        public int likesTotal;
        public List<string> likerProfileIds = new();
        public int aggregateLikeCount;
        public string lastPlayedAtUtc = string.Empty;
        public int weeklyChallengeCount;
        public int featuredCount;
        public bool aggregateCountersRequireConservativeMerge;
    }

    [Serializable]
    private sealed class PortableWeeklyChallengeDatabase
    {
        public PortableWeeklyChallenge activeChallenge;
        public List<PortableWeeklyChallenge> archivedChallenges = new();
    }

    [Serializable]
    private sealed class PortableWeeklyChallenge
    {
        public string id = string.Empty;
        public string trackId = string.Empty;
        public string difficulty = string.Empty;
        public string title = string.Empty;
        public string artist = string.Empty;
        public string sourceType = string.Empty;
        public string sourceUrl = string.Empty;
        public string startUtc = string.Empty;
        public string endUtc = string.Empty;
        public bool isActive;
        public string createdByUsername = string.Empty;
        public string createdFrom = string.Empty;
        public string archivedAtUtc = string.Empty;
    }

    [Serializable]
    private sealed class PortableUploadMetadata
    {
        public string id = string.Empty;
        public string trackId = string.Empty;
        public string title = string.Empty;
        public string artist = string.Empty;
        public string sourceType = string.Empty;
        public string sourceUrl = string.Empty;
        public string sourcePlatform = string.Empty;
        public string originalSourceUrl = string.Empty;
        public string originalTrackId = string.Empty;
        public string[] tags = Array.Empty<string>();
        public string audioFile = "song.mp3";
        public string[] availableDifficulties = Array.Empty<string>();
        public float duration;
        public string dateAddedUtc = string.Empty;
        public string uploaderProfileId = string.Empty;
        public string uploaderUsername = string.Empty;
        public string generationStatus = "ready";
        public bool allowCompanionDownload;
        public bool overrideCompanionDownload;
    }

    [Serializable]
    private sealed class PortableSkinMetadata
    {
        public string id = string.Empty;
        public string displayName = string.Empty;
        public string author = string.Empty;
        public int fps = 10;
        public bool isDefault;
        public bool isPublic;
        public string ownerProfileId = string.Empty;
    }

    [Serializable]
    private sealed class PortableNotificationDatabase
    {
        public int unresolvedProfileCount;
        public List<PortableNotification> notifications = new();
        public List<PortableNotificationPreference> preferences = new();
    }

    [Serializable]
    private sealed class PortableNotification
    {
        public string id = string.Empty;
        public string recipientProfileId = string.Empty;
        public string recipientUsername = string.Empty;
        public string actorProfileId = string.Empty;
        public string actorUsername = string.Empty;
        public string category = string.Empty;
        public string title = string.Empty;
        public string message = string.Empty;
        public string createdUtc = string.Empty;
        public string readUtc = string.Empty;
        public string trackId = string.Empty;
        public string trackTitle = string.Empty;
        public string achievementId = string.Empty;
        public string titleId = string.Empty;
        public string weeklyChallengeId = string.Empty;
        public string actionType = string.Empty;
        public string actionTarget = string.Empty;
        public string sourceId = string.Empty;
    }

    [Serializable]
    private sealed class PortableNotificationPreference
    {
        public string profileId = string.Empty;
        public string username = string.Empty;
        public bool titleUnlockedEnabled;
        public bool achievementUnlockedEnabled;
        public bool weeklyScoreBeatenEnabled;
        public bool uploadLikedEnabled;
        public bool adminAnnouncementEnabled;
    }
}
