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
    private const int DataImportMaxFiles = 10000;
    private const long DataImportMaxExpandedBytes = 2L * 1024 * 1024 * 1024;
    private const long DataImportMaxSingleFileBytes = 256L * 1024 * 1024;
    private const long DataImportMaxJsonBytes = 64L * 1024 * 1024;
    private const double DataImportMaxCompressionRatio = 300d;
    private static readonly TimeSpan DataImportPreviewLifetime = TimeSpan.FromMinutes(10);
    private readonly object dataImportLock = new();
    private readonly Dictionary<string, StagedDataImport> stagedDataImports = new(StringComparer.Ordinal);
    private string dataImportStagingRoot = string.Empty;
    private string dataImportBackupRoot = string.Empty;
    private string dataImportLogRoot = string.Empty;

    private void InitializeDataImport()
    {
        dataImportStagingRoot = SafeRoot(Path.Combine(persistentRoot, "ImportStaging"));
        dataImportBackupRoot = SafeRoot(Path.Combine(persistentRoot, "ImportBackups"));
        dataImportLogRoot = SafeRoot(Path.Combine(persistentRoot, "ImportLogs"));
        Directory.CreateDirectory(dataImportStagingRoot);
        Directory.CreateDirectory(dataImportBackupRoot);
        Directory.CreateDirectory(dataImportLogRoot);
        CleanupExpiredDataImports();
    }

    internal string PreviewDataImport(Dictionary<string, string> fields, byte[] zipBytes, string fileName,
        out int statusCode)
    {
        string deviceId = fields != null && fields.TryGetValue("deviceId", out string rawDevice)
            ? NormalizeDeviceId(rawDevice) : string.Empty;
        string username = fields != null && fields.TryGetValue("username", out string rawUsername)
            ? NormalizeUsername(rawUsername) : string.Empty;
        string password = fields != null && fields.TryGetValue("password", out string supplied)
            ? supplied : string.Empty;
        try
        {
            if (string.IsNullOrEmpty(adminPassword))
                return ErrorJson("Data import is disabled because the arcade admin password is not configured.",
                    out statusCode, 503);
            if (FindAdminUser(username, deviceId) == null || !SecurePasswordEquals(password, adminPassword))
                return ErrorJson("Invalid admin credentials.", out statusCode, 401);
        }
        finally
        {
            password = string.Empty;
            if (fields != null && fields.ContainsKey("password")) fields["password"] = string.Empty;
        }

        if (zipBytes == null || zipBytes.Length < 4 || zipBytes.Length > MaxRequestBytes)
            return ErrorJson("Select a valid DogbeatData ZIP within the arcade import size limit.",
                out statusCode, 413);
        if (!string.Equals(Path.GetExtension(fileName), ".zip", StringComparison.OrdinalIgnoreCase) ||
            zipBytes[0] != (byte)'P' || zipBytes[1] != (byte)'K')
            return ErrorJson("The selected file is not a ZIP package.", out statusCode, 400);

        CleanupExpiredDataImports();
        string token = CreateDataImportToken();
        string stagingRoot = SafeRoot(Path.Combine(dataImportStagingRoot, token));
        try
        {
            Directory.CreateDirectory(stagingRoot);
            ValidatedImportPackage package = ValidateAndExtractDataImport(zipBytes, stagingRoot);
            DataImportPreviewResponse preview = BuildDataImportPreview(package);
            preview.previewToken = token;
            preview.expiresAtUtc = DateTime.UtcNow.Add(DataImportPreviewLifetime)
                .ToString("O", CultureInfo.InvariantCulture);
            lock (dataImportLock)
            {
                foreach (StagedDataImport old in stagedDataImports.Values
                             .Where(x => x.deviceId == deviceId).ToList())
                {
                    stagedDataImports.Remove(old.token);
                    SafeDeleteImportStaging(old.stagingRoot);
                }
                stagedDataImports[token] = new StagedDataImport
                {
                    token = token,
                    deviceId = deviceId,
                    username = username,
                    stagingRoot = stagingRoot,
                    expiresUtc = DateTime.UtcNow.Add(DataImportPreviewLifetime),
                    package = package
                };
            }
            statusCode = 200;
            return JsonUtility.ToJson(preview);
        }
        catch (InvalidDataException ex)
        {
            SafeDeleteImportStaging(stagingRoot);
            statusCode = 400;
            return JsonUtility.ToJson(new CompanionErrorResponse
            {
                success = false,
                error = SanitizeDisplayText(ex.Message, 300)
            });
        }
        catch (Exception ex)
        {
            SafeDeleteImportStaging(stagingRoot);
            QueueLog("Data import preview failed: " + SanitizeDisplayText(ex.Message, 180));
            return ErrorJson("The import package could not be previewed.", out statusCode, 500);
        }
    }

    internal string ConfirmDataImport(string body, out int statusCode)
    {
        DataImportConfirmRequest request;
        try { request = JsonUtility.FromJson<DataImportConfirmRequest>(body ?? string.Empty); }
        catch { request = null; }
        string deviceId = NormalizeDeviceId(request?.deviceId);
        string username = NormalizeUsername(request?.username);
        string token = request?.previewToken?.Trim() ?? string.Empty;
        if (request == null || string.IsNullOrEmpty(token))
            return ErrorJson("A successful import preview is required.", out statusCode, 400);

        CleanupExpiredDataImports();
        StagedDataImport staged;
        lock (dataImportLock)
        {
            if (!stagedDataImports.TryGetValue(token, out staged) || staged.expiresUtc <= DateTime.UtcNow ||
                staged.deviceId != deviceId || !IdEquals(staged.username, username))
            {
                statusCode = 401;
                return JsonUtility.ToJson(new CompanionErrorResponse
                {
                    success = false,
                    error = "The import preview token is missing, expired, or belongs to another browser."
                });
            }
            if (ImportBlockedByActiveGame())
            {
                statusCode = 409;
                return JsonUtility.ToJson(new CompanionErrorResponse
                {
                    success = false,
                    error = "Finish the active game before applying an import."
                });
            }
            stagedDataImports.Remove(token);
        }

        DataImportReport report;
        try
        {
            lock (dataImportLock)
                report = ApplyDataImport(staged.package, request.options ?? new DataImportOptions());
            statusCode = report.errors.Count == 0 ? 200 : 500;
            return JsonUtility.ToJson(report);
        }
        catch (Exception ex)
        {
            QueueLog("Data import apply failed: " + SanitizeDisplayText(ex.Message, 180));
            report = new DataImportReport
            {
                success = false,
                errors = new List<string> { "Import failed before all selected data could be applied." }
            };
            TryWriteImportLog(report);
            statusCode = 500;
            return JsonUtility.ToJson(report);
        }
        finally
        {
            SafeDeleteImportStaging(staged.stagingRoot);
        }
    }

    private ValidatedImportPackage ValidateAndExtractDataImport(byte[] zipBytes, string stagingRoot)
    {
        ValidatedImportPackage package = new() { stagingRoot = stagingRoot };
        Dictionary<string, ZipArchiveEntry> files = new(StringComparer.OrdinalIgnoreCase);
        long expandedBytes = 0;
        using MemoryStream input = new(zipBytes, false);
        using ZipArchive archive = new(input, ZipArchiveMode.Read, false, Encoding.UTF8);
        if (archive.Entries.Count > DataImportMaxFiles)
            throw new InvalidDataException("The ZIP contains too many files.");

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string raw = entry.FullName ?? string.Empty;
            string path = ValidatePackagePath(raw);
            if (raw.Contains('\\'))
                throw new InvalidDataException("The ZIP contains an unsupported file path.");
            if (raw.EndsWith("/", StringComparison.Ordinal)) continue;
            if (!IsSupportedDataImportPath(path))
                throw new InvalidDataException("The ZIP contains an unsupported file path.");
            if (!files.TryAdd(path, entry))
                throw new InvalidDataException("The ZIP contains duplicate file names.");
            int unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixMode == 0xA000)
                throw new InvalidDataException("ZIP symbolic links are not allowed.");
            if (entry.Length < 0 || entry.Length > DataImportMaxSingleFileBytes)
                throw new InvalidDataException("A ZIP entry exceeds the single-file size limit.");
            expandedBytes += entry.Length;
            if (expandedBytes > DataImportMaxExpandedBytes)
                throw new InvalidDataException("The ZIP exceeds the expanded-size limit.");
            if (entry.Length > 0 && entry.CompressedLength == 0)
                throw new InvalidDataException("The ZIP has an unsafe zero-length compressed entry.");
            if (entry.Length > 1024 * 1024 &&
                entry.Length / (double)entry.CompressedLength > DataImportMaxCompressionRatio)
                throw new InvalidDataException("The ZIP has an unsafe compression ratio.");
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && entry.Length > DataImportMaxJsonBytes)
                throw new InvalidDataException("A JSON file exceeds the import limit.");
        }

        if (!files.ContainsKey("manifest.json") || !files.ContainsKey("checksums.json"))
            throw new InvalidDataException("manifest.json and checksums.json are required.");

        long extractedBytes = 0;
        foreach ((string path, ZipArchiveEntry entry) in files)
        {
            string target = Path.GetFullPath(Path.Combine(stagingRoot,
                path.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsInsideRoot(target, stagingRoot))
                throw new InvalidDataException("Unsafe ZIP entry path.");
            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? stagingRoot);
            using Stream source = entry.Open();
            using FileStream destination = new(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            CopyImportEntryWithLimits(source, destination, entry.Length, ref extractedBytes);
        }

        package.manifest = ReadImportJson<DataExportManifest>(package, "manifest.json", true);
        if (package.manifest == null || package.manifest.schemaVersion != DataExportSchemaVersion)
            throw new InvalidDataException("Unsupported or missing DogbeatData schemaVersion.");
        DataExportChecksums checksums = ReadImportJson<DataExportChecksums>(package, "checksums.json", true);
        if (checksums == null || !string.Equals(checksums.algorithm, "SHA-256", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("checksums.json must use SHA-256.");
        ValidateImportChecksums(package, files.Keys, checksums);

        package.profiles = ReadImportJson<PortableProfilesDatabase>(package, "data/profiles.json", true);
        package.leaderboards = ReadImportJson<PortableLeaderboardDatabase>(package, "data/leaderboards.json", false);
        package.runAttempts = ReadImportJson<PortableRunAttemptDatabase>(package, "data/run-attempts.json", false);
        package.trackStats = ReadImportJson<PortableTrackStatsDatabase>(package, "data/track-stats.json", false);
        package.weekly = ReadImportJson<PortableWeeklyChallengeDatabase>(package, "data/weekly-challenges.json", false);
        package.notifications = ReadImportJson<PortableNotificationDatabase>(package, "data/notifications.json", false);
        package.relativeFiles = files.Keys.OrderBy(x => x, StringComparer.Ordinal).ToList();
        package.expandedBytes = extractedBytes;
        ValidateImportedAssets(package);
        return package;
    }

    private static void CopyImportEntryWithLimits(Stream source, Stream destination, long declaredLength,
        ref long extractedBytes)
    {
        byte[] buffer = new byte[64 * 1024];
        long entryBytes = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            entryBytes += read;
            extractedBytes += read;
            if (entryBytes > DataImportMaxSingleFileBytes ||
                extractedBytes > DataImportMaxExpandedBytes ||
                entryBytes > declaredLength)
                throw new InvalidDataException("The ZIP expanded beyond its declared safe size.");
            destination.Write(buffer, 0, read);
        }
        if (entryBytes != declaredLength)
            throw new InvalidDataException("A ZIP entry did not match its declared size.");
    }

    private void ValidateImportChecksums(ValidatedImportPackage package, IEnumerable<string> paths,
        DataExportChecksums checksums)
    {
        Dictionary<string, DataExportChecksum> declared = new(StringComparer.OrdinalIgnoreCase);
        foreach (DataExportChecksum checksum in checksums.files ?? new List<DataExportChecksum>())
        {
            string path = ValidatePackagePath(checksum?.relativePath);
            if (path == "checksums.json" || !declared.TryAdd(path, checksum))
                throw new InvalidDataException("checksums.json contains an invalid or duplicate path.");
        }
        foreach (string path in paths.Where(x => x != "checksums.json"))
        {
            if (!declared.TryGetValue(path, out DataExportChecksum expected))
                throw new InvalidDataException("A package file is missing its checksum.");
            string local = ImportStagedPath(package, path);
            FileInfo info = new(local);
            if (info.Length != expected.byteSize ||
                !string.Equals(HashFileSha256(local), expected.sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Package checksum validation failed.");
        }
        if (declared.Keys.Any(path => !paths.Contains(path, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("checksums.json references a missing package file.");
    }

    private void ValidateImportedAssets(ValidatedImportPackage package)
    {
        foreach (string path in package.relativeFiles)
        {
            string local = ImportStagedPath(package, path);
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                ContainsForbiddenImportField(File.ReadAllText(local)))
                throw new InvalidDataException("An import JSON file contains a forbidden local or secret field.");
            if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                !LooksLikePng(ReadFilePrefix(local, 32)))
                throw new InvalidDataException("An imported PNG failed signature validation.");
            if (path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) &&
                !LooksLikeMp3(ReadFilePrefix(local, 16)))
                throw new InvalidDataException("An imported MP3 failed signature validation.");
        }
        foreach (string upload in package.relativeFiles.Where(x => x.StartsWith("uploads/"))
                     .Select(x => x.Split('/').ElementAtOrDefault(1)).Where(x => !string.IsNullOrEmpty(x))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string metadataPath = "uploads/" + upload + "/metadata.json";
            if (!package.relativeFiles.Contains(metadataPath, StringComparer.OrdinalIgnoreCase))
                continue;
            PortableUploadMetadata metadata = ReadImportJson<PortableUploadMetadata>(package, metadataPath, true);
            if (metadata == null || SanitizeIdentifier(metadata.id, 80) != upload)
                throw new InvalidDataException("Uploaded track metadata has a mismatched or unsafe ID.");
            foreach (string chartPath in package.relativeFiles.Where(x =>
                         x.StartsWith("uploads/" + upload + "/chart_", StringComparison.OrdinalIgnoreCase)))
            {
                RhythmChart chart = ReadImportJson<RhythmChart>(package, chartPath, true);
                if (chart?.events == null)
                    throw new InvalidDataException("An uploaded track chart is invalid.");
            }
        }
        foreach (string skinPath in package.relativeFiles.Where(x =>
                     x.StartsWith("animations/", StringComparison.OrdinalIgnoreCase) &&
                     x.EndsWith("/skin.json", StringComparison.OrdinalIgnoreCase)))
        {
            string[] parts = skinPath.Split('/');
            PortableSkinMetadata metadata = ReadImportJson<PortableSkinMetadata>(package, skinPath, true);
            if (parts.Length != 4 || metadata == null ||
                NormalizePortableProfileId(metadata.ownerProfileId) !=
                NormalizePortableProfileId(parts[1]) ||
                SanitizeIdentifier(metadata.id, 48) != parts[2] ||
                metadata.isDefault || metadata.isPublic)
                throw new InvalidDataException("Custom animation metadata is invalid.");
        }
        foreach (string animation in package.relativeFiles.Where(x => x.StartsWith("animations/"))
                     .Select(x => string.Join("/", x.Split('/').Take(3)))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
            if (!package.relativeFiles.Contains(animation + "/skin.json", StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("A custom animation is missing skin.json.");
    }

    private DataImportPreviewResponse BuildDataImportPreview(ValidatedImportPackage package)
    {
        DataImportPreviewResponse result = new()
        {
            success = true,
            schemaVersion = package.manifest.schemaVersion,
            exportedAtUtc = package.manifest.exportedAtUtc,
            includedSections = package.manifest.includedSections ?? new List<string>(),
            estimatedImportBytes = package.expandedBytes,
            includesUploadedAudio = package.relativeFiles.Any(x => x.StartsWith("uploads/") &&
                                                                    x.EndsWith("/song.mp3")),
            counts = CountImportPackage(package)
        };
        List<CompanionUserRecord> localUsers = SnapshotExportUsers();
        HashSet<string> localProfiles = new(localUsers.Select(x => x.profileId), StringComparer.Ordinal);
        HashSet<string> localUsernames = new(localUsers.Select(x => NormalizeUsername(x.username)),
            StringComparer.OrdinalIgnoreCase);
        foreach (PortableProfileRecord profile in package.profiles?.profiles ?? new List<PortableProfileRecord>())
        {
            string profileId = NormalizePortableProfileId(profile?.profileId);
            string username = NormalizeUsername(profile?.username);
            if (string.IsNullOrEmpty(profileId) || string.IsNullOrEmpty(username))
            {
                result.unsupportedRecords++;
                continue;
            }
            if (localProfiles.Contains(profileId)) result.duplicatesSkipped++;
            else if (localUsernames.Contains(username))
            {
                result.conflicts++;
                result.warnings.Add("Username " + username + " already belongs to another local profile.");
            }
            else
            {
                localProfiles.Add(profileId);
                localUsernames.Add(username);
                result.additions++;
            }
            if (package.relativeFiles.Contains("assets/avatars/" + profileId + "/avatar.png",
                    StringComparer.OrdinalIgnoreCase))
            {
                CompanionUserRecord local = localUsers.FirstOrDefault(x => x.profileId == profileId);
                if (local != null && AvatarFileSize(local) > 0)
                    result.warnings.Add("Profile " + profileId + " already has a local avatar.");
            }
        }

        HashSet<string> localAttempts;
        lock (runAttemptsLock)
            localAttempts = new HashSet<string>((runAttemptDatabase.attempts ?? new List<RunAttempt>())
                .Select(x => x?.attemptId), StringComparer.Ordinal);
        foreach (PortableRunAttempt attempt in package.runAttempts?.attempts ?? new List<PortableRunAttempt>())
        {
            string id = SafeOpaqueId(attempt?.attemptId, 80);
            if (string.IsNullOrEmpty(id)) result.unsupportedRecords++;
            else if (localAttempts.Contains(id)) result.duplicatesSkipped++;
            else { localAttempts.Add(id); result.additions++; }
        }
        CompanionRuntimeSnapshot current = GetSnapshot();
        HashSet<string> localScoreKeys = new(StringComparer.Ordinal);
        foreach (CompanionAllTimeLeaderboardSnapshot board in current?.allTimeLeaderboards ??
                 new List<CompanionAllTimeLeaderboardSnapshot>())
        foreach (CompanionLeaderboardEntry score in board?.entries ?? new List<CompanionLeaderboardEntry>())
        {
            string runId = SafeOpaqueId(score?.runId, 80);
            localScoreKeys.Add(!string.IsNullOrEmpty(runId)
                ? "run:" + runId
                : "legacy:" + BuildLegacyScoreFingerprint(SafeTrackId(board?.trackId),
                    RhythmChartGenerationDefaults.NormalizeDifficulty(board?.difficulty),
                    NormalizeUsername(score?.username), score?.score ?? 0, SafeUtcText(score?.timestampUtc),
                    score?.wasQrRegistered ?? false));
        }
        foreach (PortableLeaderboardEntry score in package.leaderboards?.entries ??
                 new List<PortableLeaderboardEntry>())
        {
            string runId = SafeOpaqueId(score?.runId, 80);
            string key = !string.IsNullOrEmpty(runId)
                ? "run:" + runId
                : "legacy:" + BuildLegacyScoreFingerprint(SafeTrackId(score?.trackId),
                    RhythmChartGenerationDefaults.NormalizeDifficulty(score?.difficulty),
                    NormalizeUsername(score?.username), score?.score ?? 0, SafeUtcText(score?.timestampUtc),
                    score?.wasQrRegistered ?? false);
            if (localScoreKeys.Contains(key)) result.duplicatesSkipped++;
            else { localScoreKeys.Add(key); result.additions++; }
        }
        foreach (string uploadId in package.relativeFiles.Where(x => x.StartsWith("uploads/"))
                     .Select(x => x.Split('/').ElementAtOrDefault(1)).Where(x => !string.IsNullOrEmpty(x))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(Path.Combine(userTracksRoot, uploadId)))
            {
                result.conflicts++;
                result.warnings.Add("Upload ID " + uploadId + " already exists locally and will be hash-checked.");
            }
        }
        if (package.trackStats?.unresolvedLikeCount > 0)
            result.warnings.Add("Aggregate-only likes will merge using max(local, imported), never sum.");
        lock (weeklyChallengeLock)
            if (weeklyChallengeDatabase.activeChallenge != null && package.weekly?.activeChallenge != null)
                result.warnings.Add("A local active weekly challenge exists and will be preserved by default.");
        if (result.includesUploadedAudio)
            result.warnings.Add("The package contains uploaded audio; audio import is off by default.");
        DetectImportReferenceWarnings(package, result.warnings);
        return result;
    }

    private DataImportReport ApplyDataImport(ValidatedImportPackage package, DataImportOptions options)
    {
        if (ImportBlockedByActiveGame())
            throw new InvalidOperationException("Finish the active game before applying an import.");
        options.mergeProfiles = true;
        DataImportReport report = new() { success = false };
        string backupId = "Backup_" + DateTime.UtcNow.ToString("yyyy-MM-dd_HH-mm-ss",
            CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..8];
        report.backupId = backupId;

        List<CompanionUserRecord> users = SnapshotExportUsers();
        Dictionary<string, CompanionUserRecord> usersByProfile = users.ToDictionary(x => x.profileId,
            StringComparer.Ordinal);
        Dictionary<string, string> importedProfileToDevice = new(StringComparer.Ordinal);
        Dictionary<string, int> importedUsernameCounts =
            (package.profiles?.profiles ?? new List<PortableProfileRecord>())
            .Select(x => NormalizeUsername(x?.username)).Where(x => !string.IsNullOrEmpty(x))
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (PortableProfileRecord imported in package.profiles?.profiles ?? new List<PortableProfileRecord>())
        {
            string profileId = NormalizePortableProfileId(imported?.profileId);
            string username = NormalizeUsername(imported?.username);
            if (string.IsNullOrEmpty(username))
            {
                report.unsupportedRecords++;
                continue;
            }
            if (string.IsNullOrEmpty(profileId))
            {
                List<CompanionUserRecord> fallback = users.Where(x => IdEquals(x.username, username)).ToList();
                importedUsernameCounts.TryGetValue(username, out int importedUsernameCount);
                if (importedUsernameCount == 1 && fallback.Count == 1)
                {
                    MergeImportedProfile(fallback[0], imported, options, report);
                    report.profilesMerged++;
                    report.warnings.Add("One legacy profile was matched by a unique username because profileId was missing.");
                }
                else report.unsupportedRecords++;
                continue;
            }
            if (usersByProfile.TryGetValue(profileId, out CompanionUserRecord local))
            {
                MergeImportedProfile(local, imported, options, report);
                importedProfileToDevice[profileId] = local.deviceId;
                report.profilesMerged++;
                continue;
            }
            List<CompanionUserRecord> usernameMatches = users.Where(x => IdEquals(x.username, username)).ToList();
            if (usernameMatches.Count > 0)
            {
                report.profileConflictsSkipped++;
                report.warnings.Add("Skipped profile " + profileId + " because username " + username +
                                    " belongs to a different local profile.");
                continue;
            }
            CompanionUserRecord added = CreateImportedUnboundProfile(imported, options);
            users.Add(added);
            usersByProfile[profileId] = added;
            importedProfileToDevice[profileId] = added.deviceId;
            report.profilesAdded++;
        }

        List<RunAttempt> attempts = SnapshotRunAttempts();
        if (options.importRunAttempts && package.runAttempts != null)
            MergeImportedRunAttempts(package.runAttempts, attempts, usersByProfile, report);
        List<CompanionTrackStatsRecord> stats = SnapshotTrackStats();
        if (options.importTrackStats && package.trackStats != null)
            MergeImportedTrackStats(package.trackStats, stats, report);
        WeeklyChallengeDatabase weekly = SnapshotWeeklyDatabase();
        if (options.importWeeklyChallenges && package.weekly != null)
            MergeImportedWeekly(package.weekly, weekly, options.replaceActiveWeekly, report);
        CompanionNotificationDatabase notifications = SnapshotNotificationDatabase();
        if (options.importNotifications && package.notifications != null)
            MergeImportedNotifications(package.notifications, notifications, usersByProfile, report);

        List<CompanionLeaderboardMergeCandidate> leaderboardCandidates =
            options.importLeaderboards
                ? BuildLeaderboardCandidates(package, attempts, usersByProfile, report)
                : new();
        if (leaderboardCandidates.Count > 0 && flow == null)
            throw new InvalidOperationException("The arcade flow is unavailable for leaderboard merging.");

        CreateImportBackup(backupId, package, options);
        List<string> createdPaths = new();
        List<ImportFileRollback> rollbackFiles = CaptureImportRollbackFiles(options);
        try
        {
            if (options.importAvatars)
                ApplyImportedAvatars(package, usersByProfile, importedProfileToDevice, report, createdPaths);
            if (options.importUploadedTracks)
                ApplyImportedUploads(package, options.importUploadedAudio, usersByProfile, report, createdPaths);
            else if (package.relativeFiles.Any(x => x.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase)))
            {
                report.uploadedTracksSkipped += package.relativeFiles.Where(x => x.StartsWith("uploads/"))
                    .Select(x => x.Split('/').ElementAtOrDefault(1)).Distinct().Count();
                report.audioFilesSkipped += package.relativeFiles.Count(x =>
                    x.StartsWith("uploads/") && x.EndsWith("/song.mp3"));
            }
            if (options.importCustomAnimations)
                ApplyImportedAnimations(package, usersByProfile, report, createdPaths);
            else
                report.customAnimationsSkipped += package.relativeFiles.Where(x => x.StartsWith("animations/"))
                    .Select(x => string.Join("/", x.Split('/').Take(3))).Distinct().Count();
            if (!options.importNotifications)
                report.notificationsSkipped += package.notifications?.notifications?.Count ?? 0;
            if (!options.importWeeklyChallenges)
                report.weeklyChallengesSkipped += (package.weekly?.activeChallenge == null ? 0 : 1) +
                                                  (package.weekly?.archivedChallenges?.Count ?? 0);

            WriteImportJsonAtomically(usersPath, new CompanionUserDatabase { users = users });
            if (options.importRunAttempts)
                WriteImportJsonAtomically(runAttemptsPath, new RunAttemptDatabase { attempts = attempts });
            if (options.importTrackStats)
                WriteImportJsonAtomically(trackStatsPath, new CompanionTrackStatsDatabase { tracks = stats });
            if (options.importWeeklyChallenges)
                WriteImportJsonAtomically(weeklyChallengePath, weekly);
            if (options.importNotifications)
                WriteImportJsonAtomically(notificationsPath, notifications);

            if (leaderboardCandidates.Count > 0)
            {
                CompanionLeaderboardMergeResult leaderboardResult =
                    RunOnMainThread(() => flow.MergeCompanionAllTimeLeaderboards(leaderboardCandidates));
                report.scoresAdded = leaderboardResult.added;
                report.duplicateScoresSkipped = leaderboardResult.duplicates;
                report.unsupportedRecords += leaderboardResult.unsupported;
            }

            lock (usersLock) userDatabase = new CompanionUserDatabase { users = users };
            if (options.importRunAttempts)
                lock (runAttemptsLock) runAttemptDatabase = new RunAttemptDatabase { attempts = attempts };
            if (options.importTrackStats)
                lock (statsLock) trackStatsDatabase = new CompanionTrackStatsDatabase { tracks = stats };
            if (options.importWeeklyChallenges)
                lock (weeklyChallengeLock) weeklyChallengeDatabase = weekly;
            if (options.importNotifications)
                lock (notificationsLock) notificationDatabase = notifications;

            try
            {
                RunOnMainThread(() =>
                {
                    RefreshAnimationCatalog();
                    flow?.RefreshCompanionUserTracks();
                    return true;
                });
            }
            catch
            {
                report.warnings.Add("Import succeeded, but one runtime catalog refresh was deferred.");
            }
            report.success = true;
            TryWriteImportLog(report);
            return report;
        }
        catch (Exception ex)
        {
            RestoreImportRollbackFiles(rollbackFiles);
            foreach (string path in createdPaths.OrderByDescending(x => x.Length))
                SafeDeleteNewImportPath(path);
            report.errors.Add("The merge was rolled back after a critical write failed.");
            report.warnings.Add("The backup was preserved for manual recovery.");
            QueueLog("Data import merge rollback: " + SanitizeDisplayText(ex.Message, 180));
            TryWriteImportLog(report);
            return report;
        }
    }

    private void MergeImportedProfile(CompanionUserRecord local, PortableProfileRecord imported,
        DataImportOptions options, DataImportReport report)
    {
        if (options.importTitlesAchievements)
        {
            HashSet<string> validAchievements = new(Achievements.Select(x => x.id), StringComparer.OrdinalIgnoreCase);
            HashSet<string> validTitles = new(Titles.Select(x => x.id), StringComparer.OrdinalIgnoreCase);
            local.unlockedAchievementIds = (local.unlockedAchievementIds ?? new List<string>())
                .Concat(imported.unlockedAchievementIds ?? new List<string>())
                .Select(SafeDefinitionId).Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            local.unlockedTitleIds = (local.unlockedTitleIds ?? new List<string>())
                .Concat(imported.unlockedTitleIds ?? new List<string>())
                .Select(SafeDefinitionId).Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string selected = SafeDefinitionId(imported.selectedTitleId);
            if (string.IsNullOrEmpty(local.selectedTitleId) && validTitles.Contains(selected) &&
                local.unlockedTitleIds.Contains(selected, StringComparer.OrdinalIgnoreCase))
                local.selectedTitleId = selected;
            string featured = SafeDefinitionId(imported.featuredAchievementId);
            if (string.IsNullOrEmpty(local.featuredAchievementId) && validAchievements.Contains(featured) &&
                local.unlockedAchievementIds.Contains(featured, StringComparer.OrdinalIgnoreCase))
                local.featuredAchievementId = featured;
        }
        local.updatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    }

    private CompanionUserRecord CreateImportedUnboundProfile(PortableProfileRecord imported,
        DataImportOptions options)
    {
        string profileId = NormalizePortableProfileId(imported.profileId);
        string now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        CompanionUserRecord user = new()
        {
            profileId = profileId,
            deviceId = "imported-" + profileId,
            isImportedUnbound = true,
            username = NormalizeUsername(imported.username),
            firstSeen = now,
            lastSeen = now,
            createdAt = string.IsNullOrEmpty(SafeUtcText(imported.createdAtUtc)) ? now : SafeUtcText(imported.createdAtUtc),
            updatedAt = now
        };
        MergeImportedProfile(user, imported, options, new DataImportReport());
        return user;
    }

    private static void MergeImportedRunAttempts(PortableRunAttemptDatabase imported, List<RunAttempt> local,
        Dictionary<string, CompanionUserRecord> usersByProfile, DataImportReport report)
    {
        HashSet<string> ids = new(local.Select(x => x?.attemptId).Where(x => !string.IsNullOrEmpty(x)),
            StringComparer.Ordinal);
        foreach (PortableRunAttempt source in imported.attempts ?? new List<PortableRunAttempt>())
        {
            string id = SafeOpaqueId(source?.attemptId, 80);
            if (string.IsNullOrEmpty(id)) { report.unsupportedRecords++; continue; }
            if (!ids.Add(id)) { report.duplicateRunAttemptsSkipped++; continue; }
            if (!Enum.TryParse(source.endReason, true, out RunEndReason reason))
            { report.unsupportedRecords++; continue; }
            string profileId = NormalizePortableProfileId(source.profileId);
            usersByProfile.TryGetValue(profileId, out CompanionUserRecord mappedUser);
            if (mappedUser == null) profileId = string.Empty;
            local.Add(new RunAttempt
            {
                attemptId = id, profileId = profileId,
                username = mappedUser?.username ?? NormalizeUsername(source.username),
                trackId = SafeTrackId(source.trackId), trackTitle = SanitizeDisplayText(source.trackTitle, 120),
                difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(source.difficulty),
                startedAtUtc = SafeUtcText(source.startedAtUtc), endedAtUtc = SafeUtcText(source.endedAtUtc),
                endReason = reason, progressNormalized = Math.Clamp(source.progressNormalized, 0f, 1f),
                score = Math.Max(0, source.score), maxCombo = Math.Max(0, source.maxCombo),
                perfectCount = Math.Max(0, source.perfectCount), goodCount = Math.Max(0, source.goodCount),
                badCount = Math.Max(0, source.badCount), missCount = Math.Max(0, source.missCount),
                finalForm = SanitizeIdentifier(source.finalForm, 48),
                wasQrRegistered = source.wasQrRegistered, wasWeeklyChallenge = source.wasWeeklyChallenge,
                weeklyChallengeId = SafeOpaqueId(source.weeklyChallengeId, 80),
                isLeaderboardScore = source.isLeaderboardScore && reason == RunEndReason.Cleared
            });
            report.runAttemptsAdded++;
        }
    }

    private static void MergeImportedTrackStats(PortableTrackStatsDatabase imported,
        List<CompanionTrackStatsRecord> local, DataImportReport report)
    {
        foreach (PortableTrackStats source in imported.tracks ?? new List<PortableTrackStats>())
        {
            string trackId = SafeTrackId(source?.trackId);
            if (string.IsNullOrEmpty(trackId)) { report.unsupportedRecords++; continue; }
            CompanionTrackStatsRecord target = local.FirstOrDefault(x => IdEquals(x.trackId, trackId));
            if (target == null)
            {
                target = new CompanionTrackStatsRecord { trackId = trackId };
                local.Add(target);
            }
            target.totalTimesPlayed = Math.Max(target.totalTimesPlayed, Math.Max(0, source.totalTimesPlayed));
            target.likesTotal = Math.Max(target.likesTotal, Math.Max(0, source.likesTotal));
            target.weeklyChallengeCount = Math.Max(target.weeklyChallengeCount,
                Math.Max(0, source.weeklyChallengeCount));
            target.featuredCount = Math.Max(target.featuredCount, Math.Max(0, source.featuredCount));
            target.likedByProfileIds ??= new List<string>();
            target.likedByProfileIds = target.likedByProfileIds
                .Concat(source.likerProfileIds ?? new List<string>())
                .Select(NormalizePortableProfileId).Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.Ordinal).ToList();
            target.likesTotal = Math.Max(target.likesTotal, target.likedByProfileIds.Count);
            target.timesPlayedByDifficulty ??= new List<CompanionDifficultyPlayCount>();
            foreach (CompanionDifficultyPlayCount count in source.timesPlayedByDifficulty ??
                     new List<CompanionDifficultyPlayCount>())
            {
                string difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(count?.difficulty);
                CompanionDifficultyPlayCount existing = target.timesPlayedByDifficulty.FirstOrDefault(x =>
                    IdEquals(x.difficulty, difficulty));
                if (existing == null)
                    target.timesPlayedByDifficulty.Add(new CompanionDifficultyPlayCount
                        { difficulty = difficulty, count = Math.Max(0, count?.count ?? 0) });
                else existing.count = Math.Max(existing.count, Math.Max(0, count?.count ?? 0));
            }
            if (string.CompareOrdinal(SafeUtcText(source.lastPlayedAtUtc), target.lastPlayedAt) > 0)
                target.lastPlayedAt = SafeUtcText(source.lastPlayedAtUtc);
            report.trackStatsMerged++;
        }
        if (imported.unresolvedLikeCount > 0)
            report.warnings.Add("Aggregate-only likes were merged using max(local, imported).");
    }

    private static void MergeImportedWeekly(PortableWeeklyChallengeDatabase imported,
        WeeklyChallengeDatabase local, bool replaceActive, DataImportReport report)
    {
        local.archivedChallenges ??= new List<WeeklyChallenge>();
        HashSet<string> known = new(local.archivedChallenges.Select(x => x?.id)
            .Where(x => !string.IsNullOrEmpty(x)), StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(local.activeChallenge?.id)) known.Add(local.activeChallenge.id);
        foreach (PortableWeeklyChallenge item in imported.archivedChallenges ?? new List<PortableWeeklyChallenge>())
        {
            WeeklyChallenge challenge = ToWeeklyChallenge(item, false);
            if (challenge == null) { report.unsupportedRecords++; continue; }
            if (!known.Add(challenge.id)) { report.weeklyChallengesSkipped++; continue; }
            local.archivedChallenges.Add(challenge);
            report.weeklyChallengesImported++;
        }
        if (imported.activeChallenge != null && (replaceActive || local.activeChallenge == null))
        {
            WeeklyChallenge replacement = ToWeeklyChallenge(imported.activeChallenge, true);
            if (replacement != null)
            {
                if (local.activeChallenge != null &&
                    local.archivedChallenges.All(x => !IdEquals(x.id, local.activeChallenge.id)))
                {
                    WeeklyChallenge archived = CopyWeeklyChallenge(local.activeChallenge);
                    archived.isActive = false;
                    archived.archivedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                    local.archivedChallenges.Add(archived);
                }
                local.archivedChallenges.RemoveAll(x => IdEquals(x.id, replacement.id));
                local.activeChallenge = replacement;
                known.Add(replacement.id);
                report.weeklyChallengesImported++;
            }
        }
        else if (imported.activeChallenge != null)
        {
            WeeklyChallenge importedActive = ToWeeklyChallenge(imported.activeChallenge, false);
            if (importedActive == null) report.unsupportedRecords++;
            else if (!known.Add(importedActive.id)) report.weeklyChallengesSkipped++;
            else
            {
                local.archivedChallenges.Add(importedActive);
                report.weeklyChallengesImported++;
            }
        }
    }

    private static WeeklyChallenge ToWeeklyChallenge(PortableWeeklyChallenge source, bool active)
    {
        string id = SafeOpaqueId(source?.id, 80);
        string trackId = SafeTrackId(source?.trackId);
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(trackId)) return null;
        return new WeeklyChallenge
        {
            id = id, trackId = trackId,
            difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(source.difficulty),
            title = SanitizeDisplayText(source.title, 120), artist = SanitizeDisplayText(source.artist, 120),
            sourceType = SanitizeIdentifier(source.sourceType, 32), sourceUrl = SafePublicUrl(source.sourceUrl),
            startUtc = SafeUtcText(source.startUtc), endUtc = SafeUtcText(source.endUtc), isActive = active,
            createdByUsername = NormalizeUsername(source.createdByUsername),
            createdFrom = SanitizeIdentifier(source.createdFrom, 32),
            archivedAt = active ? string.Empty : SafeUtcText(source.archivedAtUtc)
        };
    }

    private static void MergeImportedNotifications(PortableNotificationDatabase imported,
        CompanionNotificationDatabase local, Dictionary<string, CompanionUserRecord> usersByProfile,
        DataImportReport report)
    {
        local.notifications ??= new List<CompanionNotificationItem>();
        local.preferences ??= new List<CompanionNotificationPreferenceRecord>();
        HashSet<string> ids = new(local.notifications.Select(x => x?.id), StringComparer.Ordinal);
        foreach (PortableNotification source in imported.notifications ?? new List<PortableNotification>())
        {
            string id = SafeOpaqueId(source?.id, 100);
            if (string.IsNullOrEmpty(id)) { report.unsupportedRecords++; continue; }
            if (!ids.Add(id)) { report.notificationsSkipped++; continue; }
            string recipient = usersByProfile.TryGetValue(NormalizePortableProfileId(source.recipientProfileId),
                out CompanionUserRecord user) ? user.username : NormalizeUsername(source.recipientUsername);
            if (string.IsNullOrEmpty(recipient)) { report.unsupportedRecords++; continue; }
            string actor = usersByProfile.TryGetValue(NormalizePortableProfileId(source.actorProfileId),
                out CompanionUserRecord actorUser) ? actorUser.username : NormalizeUsername(source.actorUsername);
            local.notifications.Add(new CompanionNotificationItem
            {
                id = id, recipientUsername = recipient, actorUsername = actor,
                category = SanitizeIdentifier(source.category, 48),
                title = SanitizeDisplayText(source.title, 120),
                message = SanitizeDisplayText(source.message, 600),
                createdUtc = SafeUtcText(source.createdUtc), readUtc = SafeUtcText(source.readUtc),
                trackId = SafeTrackId(source.trackId), trackTitle = SanitizeDisplayText(source.trackTitle, 120),
                achievementId = SafeDefinitionId(source.achievementId), titleId = SafeDefinitionId(source.titleId),
                weeklyChallengeId = SafeOpaqueId(source.weeklyChallengeId, 80),
                actionType = SanitizeIdentifier(source.actionType, 32),
                actionTarget = SafeNotificationTarget(source.actionTarget),
                sourceId = SafeOpaqueId(source.sourceId, 160)
            });
            report.notificationsImported++;
        }
        foreach (PortableNotificationPreference source in imported.preferences ??
                 new List<PortableNotificationPreference>())
        {
            string username = usersByProfile.TryGetValue(NormalizePortableProfileId(source.profileId),
                out CompanionUserRecord user) ? user.username : NormalizeUsername(source.username);
            if (string.IsNullOrEmpty(username) ||
                local.preferences.Any(x => IdEquals(x.username, username))) continue;
            local.preferences.Add(new CompanionNotificationPreferenceRecord
            {
                username = username, titleUnlockedEnabled = source.titleUnlockedEnabled,
                achievementUnlockedEnabled = source.achievementUnlockedEnabled,
                weeklyScoreBeatenEnabled = source.weeklyScoreBeatenEnabled,
                uploadLikedEnabled = source.uploadLikedEnabled,
                adminAnnouncementEnabled = source.adminAnnouncementEnabled
            });
        }
    }

    private List<CompanionLeaderboardMergeCandidate> BuildLeaderboardCandidates(ValidatedImportPackage package,
        List<RunAttempt> importedAndLocalAttempts, Dictionary<string, CompanionUserRecord> usersByProfile,
        DataImportReport report)
    {
        HashSet<string> invalidAttemptIds = new(importedAndLocalAttempts.Where(x => x != null &&
                (x.endReason != RunEndReason.Cleared || !x.isLeaderboardScore))
            .Select(x => x.attemptId), StringComparer.Ordinal);
        List<CompanionLeaderboardMergeCandidate> result = new();
        foreach (PortableLeaderboardEntry source in package.leaderboards?.entries ??
                 new List<PortableLeaderboardEntry>())
        {
            string runId = SafeOpaqueId(source?.runId, 80);
            if (!string.IsNullOrEmpty(runId) && invalidAttemptIds.Contains(runId))
            {
                report.unsupportedRecords++;
                continue;
            }
            string trackId = SafeTrackId(source?.trackId);
            usersByProfile.TryGetValue(NormalizePortableProfileId(source?.profileId),
                out CompanionUserRecord mappedUser);
            string username = mappedUser?.username ?? NormalizeUsername(source?.username);
            if (string.IsNullOrEmpty(trackId) || string.IsNullOrEmpty(username) || source.score < 0)
            {
                report.unsupportedRecords++;
                continue;
            }
            result.Add(new CompanionLeaderboardMergeCandidate
            {
                runId = runId,
                legacyFingerprint = SafeOpaqueId(source.legacyFingerprint, 64),
                username = username, trackId = trackId,
                trackTitle = SanitizeDisplayText(source.trackTitle, 120),
                difficulty = RhythmChartGenerationDefaults.NormalizeDifficulty(source.difficulty),
                score = source.score, timestampUtc = SafeUtcText(source.timestampUtc),
                wasQrRegistered = source.wasQrRegistered
            });
        }
        return result;
    }

    private void ApplyImportedAvatars(ValidatedImportPackage package,
        Dictionary<string, CompanionUserRecord> usersByProfile, Dictionary<string, string> importedProfileToDevice,
        DataImportReport report, List<string> createdPaths)
    {
        foreach (string relative in package.relativeFiles.Where(x =>
                     x.StartsWith("assets/avatars/", StringComparison.OrdinalIgnoreCase) &&
                     x.EndsWith("/avatar.png", StringComparison.OrdinalIgnoreCase)))
        {
            string[] parts = relative.Split('/');
            string profileId = parts.Length == 4 ? NormalizePortableProfileId(parts[2]) : string.Empty;
            if (string.IsNullOrEmpty(profileId) || !usersByProfile.TryGetValue(profileId, out CompanionUserRecord user) ||
                !importedProfileToDevice.ContainsKey(profileId))
            { report.unsupportedRecords++; continue; }
            string root = GetProfileDeviceRoot(user.deviceId);
            string target = Path.Combine(root, "avatar.png");
            if (File.Exists(target))
            {
                user.avatarFile = "avatar.png";
                report.avatarsSkippedLocalExists++;
                continue;
            }
            Directory.CreateDirectory(root);
            File.Copy(ImportStagedPath(package, relative), target, false);
            createdPaths.Add(target);
            user.avatarFile = "avatar.png";
            report.avatarsImported++;
        }
    }

    private void ApplyImportedUploads(ValidatedImportPackage package, bool includeAudio,
        Dictionary<string, CompanionUserRecord> usersByProfile, DataImportReport report,
        List<string> createdPaths)
    {
        foreach (IGrouping<string, string> group in package.relativeFiles
                     .Where(x => x.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase))
                     .GroupBy(x => x.Split('/').ElementAtOrDefault(1) ?? string.Empty,
                         StringComparer.OrdinalIgnoreCase))
        {
            string uploadId = SanitizeIdentifier(group.Key, 80);
            if (string.IsNullOrEmpty(uploadId) || !group.Contains("uploads/" + group.Key + "/metadata.json",
                    StringComparer.OrdinalIgnoreCase))
            { report.uploadedTracksSkipped++; continue; }
            List<string> charts = group.Where(x => Path.GetFileName(x).StartsWith("chart_",
                    StringComparison.OrdinalIgnoreCase) && x.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList();
            if (charts.Count == 0) { report.uploadedTracksSkipped++; continue; }
            string target = Path.GetFullPath(Path.Combine(userTracksRoot, uploadId));
            if (!IsInsideRoot(target, userTracksRoot)) { report.uploadedTracksSkipped++; continue; }
            if (Directory.Exists(target))
            {
                if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                {
                    report.uploadedTracksSkipped++;
                    report.warnings.Add("Upload " + uploadId + " points to an unsafe local folder and was skipped.");
                    continue;
                }
                PortableUploadMetadata importedMetadata = ReadImportJson<PortableUploadMetadata>(package,
                    "uploads/" + group.Key + "/metadata.json", true);
                string localMetadataPath = FindFile(target, "metadata.json");
                UserTrackUploadMetadata localMetadata = null;
                try
                {
                    if (!string.IsNullOrEmpty(localMetadataPath))
                        localMetadata = JsonUtility.FromJson<UserTrackUploadMetadata>(
                            File.ReadAllText(localMetadataPath));
                }
                catch { }
                bool sameMetadata = localMetadata != null &&
                                    string.Equals(SanitizeDisplayText(localMetadata.title, 120),
                                        SanitizeDisplayText(importedMetadata.title, 120), StringComparison.Ordinal) &&
                                    string.Equals(SanitizeDisplayText(localMetadata.artist, 120),
                                        SanitizeDisplayText(importedMetadata.artist, 120), StringComparison.Ordinal) &&
                                    string.Equals(SanitizeIdentifier(localMetadata.sourceType, 32),
                                        SanitizeIdentifier(importedMetadata.sourceType, 32), StringComparison.Ordinal) &&
                                    string.Equals(SafeOpaqueId(localMetadata.originalTrackId, 120),
                                        SafeOpaqueId(importedMetadata.originalTrackId, 120), StringComparison.Ordinal) &&
                                    Math.Abs(localMetadata.duration - importedMetadata.duration) < 0.01f;
                bool sameCharts = charts.All(x =>
                {
                    string existing = FindFile(target, Path.GetFileName(x));
                    return !string.IsNullOrEmpty(existing) &&
                           HashFileSha256(existing) == HashFileSha256(ImportStagedPath(package, x));
                });
                string packageAudio = group.FirstOrDefault(x => x.EndsWith("/song.mp3",
                    StringComparison.OrdinalIgnoreCase));
                string existingAudio = FindFile(target, "song.mp3");
                bool audioConflict = !string.IsNullOrEmpty(packageAudio) && !string.IsNullOrEmpty(existingAudio) &&
                                     HashFileSha256(existingAudio) !=
                                     HashFileSha256(ImportStagedPath(package, packageAudio));
                if (!sameMetadata || !sameCharts || audioConflict)
                {
                    report.uploadedTracksSkipped++;
                    report.warnings.Add("Upload " + uploadId + " conflicts with a different local track.");
                    continue;
                }
                string audioRelative = packageAudio;
                string localAudio = Path.Combine(target, "song.mp3");
                if (includeAudio && !string.IsNullOrEmpty(audioRelative) && !File.Exists(localAudio))
                {
                    File.Copy(ImportStagedPath(package, audioRelative), localAudio, false);
                    createdPaths.Add(localAudio);
                    report.audioFilesImported++;
                }
                else if (!string.IsNullOrEmpty(audioRelative)) report.audioFilesSkipped++;
                report.uploadedTracksSkipped++;
                continue;
            }
            string temporary = target + ".import-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(temporary);
            try
            {
                foreach (string relative in group.Where(x =>
                             !x.EndsWith("/metadata.json", StringComparison.OrdinalIgnoreCase) &&
                             (!x.EndsWith("/song.mp3", StringComparison.OrdinalIgnoreCase) || includeAudio)))
                {
                    string destination = Path.Combine(temporary, Path.GetFileName(relative));
                    if (Path.GetFileName(relative).StartsWith("chart_", StringComparison.OrdinalIgnoreCase))
                    {
                        RhythmChart chart = ReadImportJson<RhythmChart>(package, relative, true);
                        chart.source = "song.mp3";
                        File.WriteAllText(destination, JsonUtility.ToJson(chart, true));
                    }
                    else File.Copy(ImportStagedPath(package, relative), destination, false);
                }
                PortableUploadMetadata sourceMetadata = ReadImportJson<PortableUploadMetadata>(package,
                    "uploads/" + group.Key + "/metadata.json", true);
                string uploaderProfileId = NormalizePortableProfileId(sourceMetadata.uploaderProfileId);
                usersByProfile.TryGetValue(uploaderProfileId, out CompanionUserRecord uploader);
                UserTrackUploadMetadata safeMetadata = new()
                {
                    id = uploadId,
                    title = SanitizeDisplayText(sourceMetadata.title, 120),
                    artist = SanitizeDisplayText(sourceMetadata.artist, 120),
                    sourceType = SanitizeIdentifier(sourceMetadata.sourceType, 32),
                    sourceUrl = SafePublicUrl(sourceMetadata.sourceUrl),
                    sourcePlatform = SanitizeIdentifier(sourceMetadata.sourcePlatform, 32),
                    originalSource = SafePublicUrl(sourceMetadata.originalSourceUrl),
                    originalTrackId = SafeOpaqueId(sourceMetadata.originalTrackId, 120),
                    tags = (sourceMetadata.tags ?? Array.Empty<string>())
                        .Select(x => SanitizeDisplayText(x, 40)).Where(x => !string.IsNullOrEmpty(x))
                        .Distinct(StringComparer.OrdinalIgnoreCase).Take(32).ToArray(),
                    audioFile = "song.mp3",
                    availableDifficulties = charts.Select(x =>
                            Path.GetFileNameWithoutExtension(x).Replace("chart_", string.Empty))
                        .Select(RhythmChartGenerationDefaults.NormalizeDifficulty).Distinct().ToArray(),
                    duration = Math.Max(0f, sourceMetadata.duration),
                    dateAdded = SafeUtcText(sourceMetadata.dateAddedUtc),
                    uploaderDeviceId = uploader?.deviceId ?? string.Empty,
                    uploaderUsername = uploader?.username ?? NormalizeUsername(sourceMetadata.uploaderUsername),
                    generationStatus = "done",
                    generationError = string.Empty,
                    allowCompanionDownload = sourceMetadata.allowCompanionDownload,
                    overrideCompanionDownload = sourceMetadata.overrideCompanionDownload
                };
                File.WriteAllText(Path.Combine(temporary, "metadata.json"),
                    JsonUtility.ToJson(safeMetadata, true));
                Directory.Move(temporary, target);
                createdPaths.Add(target);
                report.uploadedTracksImported++;
                if (includeAudio && group.Any(x => x.EndsWith("/song.mp3",
                        StringComparison.OrdinalIgnoreCase))) report.audioFilesImported++;
                else if (group.Any(x => x.EndsWith("/song.mp3",
                             StringComparison.OrdinalIgnoreCase))) report.audioFilesSkipped++;
            }
            catch
            {
                try { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); } catch { }
                throw;
            }
        }
    }

    private void ApplyImportedAnimations(ValidatedImportPackage package,
        Dictionary<string, CompanionUserRecord> usersByProfile, DataImportReport report, List<string> createdPaths)
    {
        foreach (IGrouping<string, string> group in package.relativeFiles
                     .Where(x => x.StartsWith("animations/", StringComparison.OrdinalIgnoreCase))
                     .GroupBy(x =>
                     {
                         string[] parts = x.Split('/');
                         return parts.Length >= 4 ? parts[1] + "/" + parts[2] : string.Empty;
                     }, StringComparer.OrdinalIgnoreCase))
        {
            string[] identity = group.Key.Split('/');
            string profileId = identity.Length == 2 ? NormalizePortableProfileId(identity[0]) : string.Empty;
            string skinId = identity.Length == 2 ? SanitizeIdentifier(identity[1], 48) : string.Empty;
            if (string.IsNullOrEmpty(profileId) || string.IsNullOrEmpty(skinId) ||
                IsProtectedSystemSkinId(skinId) || !usersByProfile.TryGetValue(profileId, out CompanionUserRecord user))
            { report.customAnimationsSkipped++; continue; }
            if (!group.Any(x => x.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
            { report.customAnimationsSkipped++; continue; }
            string profileRoot = GetProfileDeviceRoot(user.deviceId);
            string target = Path.Combine(profileRoot, "animations", skinId);
            if (Directory.Exists(target)) { report.customAnimationsSkipped++; continue; }
            string temporary = target + ".import-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(temporary);
            try
            {
                PortableSkinMetadata importedMetadata = ReadImportJson<PortableSkinMetadata>(package,
                    "animations/" + identity[0] + "/" + identity[1] + "/skin.json", true);
                foreach (string relative in group.Where(x => x.EndsWith(".png",
                             StringComparison.OrdinalIgnoreCase)))
                {
                    string[] parts = relative.Split('/');
                    if (parts.Length != 5) continue;
                    string state = SanitizeIdentifier(parts[3], 48);
                    if (!IsKnownAnimationState(state)) continue;
                    string stateRoot = Path.Combine(temporary, state);
                    Directory.CreateDirectory(stateRoot);
                    File.Copy(ImportStagedPath(package, relative),
                        Path.Combine(stateRoot, Path.GetFileName(relative)), false);
                }
                CompanionSkinMetadata metadata = new()
                {
                    id = skinId,
                    displayName = SanitizeDisplayText(importedMetadata.displayName, 60),
                    author = string.IsNullOrEmpty(NormalizeUsername(importedMetadata.author))
                        ? user.username : NormalizeUsername(importedMetadata.author),
                    fps = Math.Clamp(importedMetadata.fps, 1, 60),
                    isDefault = false, isPublic = false, ownerDeviceId = user.deviceId
                };
                File.WriteAllText(Path.Combine(temporary, "skin.json"), JsonUtility.ToJson(metadata, true));
                Directory.CreateDirectory(Path.GetDirectoryName(target) ?? profileRoot);
                Directory.Move(temporary, target);
                createdPaths.Add(target);
                report.customAnimationsImported++;
            }
            catch
            {
                try { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); } catch { }
                throw;
            }
        }
    }

    private void CreateImportBackup(string backupId, ValidatedImportPackage package, DataImportOptions options)
    {
        Directory.CreateDirectory(dataImportBackupRoot);
        string path = Path.Combine(dataImportBackupRoot, backupId + ".zip");
        using FileStream output = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using ZipArchive archive = new(output, ZipArchiveMode.Create);
        ImportBackupManifest backupManifest = new()
        {
            backupId = backupId,
            createdAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            affectedStores = new List<string> { "profiles" }
        };
        if (options.importLeaderboards) backupManifest.affectedStores.Add("leaderboards");
        if (options.importRunAttempts) backupManifest.affectedStores.Add("runAttempts");
        if (options.importTrackStats) backupManifest.affectedStores.Add("trackStats");
        if (options.importWeeklyChallenges) backupManifest.affectedStores.Add("weeklyChallenges");
        if (options.importUploadedTracks) backupManifest.affectedStores.Add("uploadedTracks");
        if (options.importCustomAnimations) backupManifest.affectedStores.Add("customAnimations");
        if (options.importNotifications) backupManifest.affectedStores.Add("notifications");
        backupManifest.incomingProfileIds = (package.profiles?.profiles ?? new List<PortableProfileRecord>())
            .Select(x => NormalizePortableProfileId(x?.profileId)).Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.Ordinal).ToList();
        backupManifest.incomingUploadIds = package.relativeFiles.Where(x => x.StartsWith("uploads/"))
            .Select(x => x.Split('/').ElementAtOrDefault(1)).Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ZipArchiveEntry backupManifestEntry = archive.CreateEntry("backup-manifest.json",
            System.IO.Compression.CompressionLevel.Optimal);
        using (Stream destination = backupManifestEntry.Open())
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(backupManifest, true));
            destination.Write(bytes, 0, bytes.Length);
        }
        foreach ((string source, string name) in new[]
                 {
                     (usersPath, "CompanionProfiles/Profiles.json"),
                     (runAttemptsPath, "CompanionProfiles/RunAttempts.json"),
                     (trackStatsPath, "TrackStats.json"),
                     (weeklyChallengePath, "WeeklyChallenge.json"),
                     (notificationsPath, "CompanionProfiles/Notifications.json")
                 })
        {
            if (!File.Exists(source)) continue;
            ZipArchiveEntry entry = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
            using Stream destination = entry.Open();
            using FileStream input = new(source, FileMode.Open, FileAccess.Read, FileShare.Read);
            input.CopyTo(destination);
        }
        CompanionRuntimeSnapshot current = GetSnapshot();
        ZipArchiveEntry leaderboard = archive.CreateEntry("PlayerPrefs/global-all-time-leaderboards.json",
            System.IO.Compression.CompressionLevel.Optimal);
        using (Stream destination = leaderboard.Open())
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new CompanionLeaderboardBackup
                { leaderboards = current?.allTimeLeaderboards ?? new List<CompanionAllTimeLeaderboardSnapshot>() }, true));
            destination.Write(bytes, 0, bytes.Length);
        }
    }

    private void WriteImportJsonAtomically(string path, object data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? persistentRoot);
        string temporary = path + ".import-" + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, JsonUtility.ToJson(data, true));
        CommitTemporaryFile(temporary, path);
    }

    private List<ImportFileRollback> CaptureImportRollbackFiles(DataImportOptions options)
    {
        List<string> paths = new() { usersPath };
        if (options.importRunAttempts) paths.Add(runAttemptsPath);
        if (options.importTrackStats) paths.Add(trackStatsPath);
        if (options.importWeeklyChallenges) paths.Add(weeklyChallengePath);
        if (options.importNotifications) paths.Add(notificationsPath);
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => new ImportFileRollback
        {
            path = path,
            existed = File.Exists(path),
            bytes = File.Exists(path) ? File.ReadAllBytes(path) : Array.Empty<byte>()
        }).ToList();
    }

    private static void RestoreImportRollbackFiles(IEnumerable<ImportFileRollback> files)
    {
        foreach (ImportFileRollback file in files ?? Enumerable.Empty<ImportFileRollback>())
        {
            try
            {
                if (!file.existed)
                {
                    if (File.Exists(file.path)) File.Delete(file.path);
                    continue;
                }
                string temporary = file.path + ".rollback.tmp";
                File.WriteAllBytes(temporary, file.bytes ?? Array.Empty<byte>());
                CommitTemporaryFile(temporary, file.path);
            }
            catch { }
        }
    }

    private T RunOnMainThread<T>(Func<T> action)
    {
        if (action == null) return default;
        T result = default;
        Exception failure = null;
        using System.Threading.ManualResetEventSlim completed = new(false);
        mainThreadActions.Enqueue(() =>
        {
            try { result = action(); }
            catch (Exception ex) { failure = ex; }
            finally { completed.Set(); }
        });
        if (!completed.Wait(TimeSpan.FromSeconds(30)))
            throw new TimeoutException("The Unity main thread did not complete the import operation.");
        if (failure != null) throw new InvalidOperationException("A main-thread import operation failed.", failure);
        return result;
    }

    private bool ImportBlockedByActiveGame()
    {
        CompanionGameState state = GetSnapshot()?.state;
        return state?.isPlaying == true ||
               state?.screen is "gameplay" or "pause" or "track_starting";
    }

    private bool TryRebindImportedProfileFiles(string oldDeviceId, string newDeviceId)
    {
        try
        {
            string oldRoot = GetProfileDeviceRoot(oldDeviceId);
            string newRoot = GetProfileDeviceRoot(newDeviceId);
            if (string.IsNullOrEmpty(oldRoot) || string.IsNullOrEmpty(newRoot)) return false;
            if (!Directory.Exists(oldRoot))
            {
                RebindImportedUploadOwners(oldDeviceId, newDeviceId);
                return true;
            }
            if (Directory.Exists(newRoot)) return false;
            Directory.Move(oldRoot, newRoot);
            RebindImportedUploadOwners(oldDeviceId, newDeviceId);
            return true;
        }
        catch { return false; }
    }

    private void RebindImportedUploadOwners(string oldDeviceId, string newDeviceId)
    {
        if (!Directory.Exists(userTracksRoot)) return;
        foreach (string folder in Directory.GetDirectories(userTracksRoot))
        {
            string metadataPath = FindFile(folder, "metadata.json");
            if (string.IsNullOrEmpty(metadataPath)) continue;
            try
            {
                UserTrackUploadMetadata metadata =
                    JsonUtility.FromJson<UserTrackUploadMetadata>(File.ReadAllText(metadataPath));
                if (metadata == null || metadata.uploaderDeviceId != oldDeviceId) continue;
                metadata.uploaderDeviceId = newDeviceId;
                string temporary = metadataPath + ".rebind.tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(metadata, true));
                CommitTemporaryFile(temporary, metadataPath);
            }
            catch { }
        }
    }

    private WeeklyChallengeDatabase SnapshotWeeklyDatabase()
    {
        lock (weeklyChallengeLock)
            return new WeeklyChallengeDatabase
            {
                activeChallenge = CopyWeeklyChallenge(weeklyChallengeDatabase.activeChallenge),
                archivedChallenges = (weeklyChallengeDatabase.archivedChallenges ?? new List<WeeklyChallenge>())
                    .Select(CopyWeeklyChallenge).ToList()
            };
    }

    private CompanionNotificationDatabase SnapshotNotificationDatabase()
    {
        lock (notificationsLock)
            return new CompanionNotificationDatabase
            {
                notifications = (notificationDatabase.notifications ?? new List<CompanionNotificationItem>())
                    .Select(CopyNotification).ToList(),
                preferences = (notificationDatabase.preferences ??
                               new List<CompanionNotificationPreferenceRecord>())
                    .Select(x => new CompanionNotificationPreferenceRecord
                    {
                        username = x.username, titleUnlockedEnabled = x.titleUnlockedEnabled,
                        achievementUnlockedEnabled = x.achievementUnlockedEnabled,
                        weeklyScoreBeatenEnabled = x.weeklyScoreBeatenEnabled,
                        uploadLikedEnabled = x.uploadLikedEnabled,
                        adminAnnouncementEnabled = x.adminAnnouncementEnabled
                    }).ToList()
            };
    }

    private static DataImportCounts CountImportPackage(ValidatedImportPackage package)
    {
        return new DataImportCounts
        {
            profiles = package.profiles?.profiles?.Count ?? 0,
            avatars = package.relativeFiles.Count(x => x.StartsWith("assets/avatars/")),
            scores = package.leaderboards?.entries?.Count ?? 0,
            runAttempts = package.runAttempts?.attempts?.Count ?? 0,
            trackStats = package.trackStats?.tracks?.Count ?? 0,
            weeklyChallenges = (package.weekly?.activeChallenge == null ? 0 : 1) +
                               (package.weekly?.archivedChallenges?.Count ?? 0),
            uploadedTracks = package.relativeFiles.Where(x => x.StartsWith("uploads/"))
                .Select(x => x.Split('/').ElementAtOrDefault(1)).Distinct().Count(),
            uploadedAudio = package.relativeFiles.Count(x => x.StartsWith("uploads/") && x.EndsWith("/song.mp3")),
            customAnimations = package.relativeFiles.Where(x => x.StartsWith("animations/"))
                .Select(x => string.Join("/", x.Split('/').Take(3))).Distinct().Count(),
            notifications = package.notifications?.notifications?.Count ?? 0
        };
    }

    private static void DetectImportReferenceWarnings(ValidatedImportPackage package, List<string> warnings)
    {
        HashSet<string> files = new(package.relativeFiles, StringComparer.OrdinalIgnoreCase);
        foreach (PortableProfileRecord profile in package.profiles?.profiles ?? new List<PortableProfileRecord>())
        {
            string id = NormalizePortableProfileId(profile?.profileId);
            if (!string.IsNullOrEmpty(id) && !files.Contains("assets/avatars/" + id + "/avatar.png"))
                warnings.Add("No avatar file is present for profile " + id + ".");
        }
        foreach (string upload in package.relativeFiles.Where(x => x.StartsWith("uploads/"))
                     .Select(x => x.Split('/').ElementAtOrDefault(1)).Where(x => !string.IsNullOrEmpty(x))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string root = "uploads/" + upload + "/";
            if (!files.Contains(root + "metadata.json") ||
                !files.Any(x => x.StartsWith(root + "chart_", StringComparison.OrdinalIgnoreCase)))
                warnings.Add("Upload " + upload + " is missing metadata or chart data.");
            if (!files.Contains(root + "song.mp3"))
                warnings.Add("Upload " + upload + " has no audio in this package.");
        }
        foreach (string animation in package.relativeFiles.Where(x => x.StartsWith("animations/"))
                     .Select(x => string.Join("/", x.Split('/').Take(3)))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
            if (!files.Any(x => x.StartsWith(animation + "/", StringComparison.OrdinalIgnoreCase) &&
                                x.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
                warnings.Add("Custom animation " + animation + " has no PNG frames and will be skipped.");
    }

    private T ReadImportJson<T>(ValidatedImportPackage package, string relativePath, bool required) where T : class
    {
        string path = ImportStagedPath(package, relativePath);
        if (!File.Exists(path))
        {
            if (required) throw new InvalidDataException(relativePath + " is required.");
            return null;
        }
        if (new FileInfo(path).Length > DataImportMaxJsonBytes)
            throw new InvalidDataException("An import JSON file is too large.");
        try { return JsonUtility.FromJson<T>(File.ReadAllText(path)); }
        catch { throw new InvalidDataException(relativePath + " contains invalid JSON."); }
    }

    private static string ImportStagedPath(ValidatedImportPackage package, string relativePath)
    {
        string path = Path.GetFullPath(Path.Combine(package.stagingRoot,
            relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsInsideRoot(path, package.stagingRoot))
            throw new InvalidDataException("Unsafe staged import path.");
        return path;
    }

    private static bool IsSupportedDataImportPath(string path)
    {
        if (path is "manifest.json" or "checksums.json" or
            "data/profiles.json" or "data/leaderboards.json" or "data/run-attempts.json" or
            "data/track-stats.json" or "data/weekly-challenges.json" or "data/notifications.json")
            return true;
        string[] parts = path.Split('/');
        if (parts.Length == 4 && parts[0] == "assets" && parts[1] == "avatars" &&
            !string.IsNullOrEmpty(NormalizePortableProfileId(parts[2])) && parts[3] == "avatar.png")
            return true;
        if (parts.Length == 3 && parts[0] == "uploads" &&
            SanitizeIdentifier(parts[1], 80) == parts[1] &&
            parts[2] is "metadata.json" or "chart_easy.json" or "chart_medium.json" or
                "chart_hard.json" or "song.mp3")
            return true;
        if (parts.Length is 4 or 5 && parts[0] == "animations" &&
            !string.IsNullOrEmpty(NormalizePortableProfileId(parts[1])) &&
            SanitizeIdentifier(parts[2], 48) == parts[2])
            return parts.Length == 4
                ? parts[3] == "skin.json"
                : IsKnownAnimationState(parts[3]) &&
                  parts[4].EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                  SanitizeIdentifier(Path.GetFileNameWithoutExtension(parts[4]), 32) ==
                  Path.GetFileNameWithoutExtension(parts[4]);
        return false;
    }

    private static string HashFileSha256(string path)
    {
        using SHA256 sha = SHA256.Create();
        using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ToLowerHex(sha.ComputeHash(input));
    }

    private static bool ContainsForbiddenImportField(string json)
    {
        string source = json ?? string.Empty;
        foreach (string field in new[]
                 {
                     "deviceId", "uploaderDeviceId", "ownerDeviceId", "likedByDeviceIds",
                     "password", "adminPassword", "sessionId", "joinToken", "qrToken",
                     "adminToken", "uploadJobId", "jobId", "localPath", "audioFilePath",
                     "analyzerPath", "stagingPath", "machineName", "ipAddress", "secret"
                 })
            if (source.IndexOf("\"" + field + "\"", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }

    private static string CreateDataImportToken()
    {
        byte[] bytes = new byte[24];
        using RandomNumberGenerator random = RandomNumberGenerator.Create();
        random.GetBytes(bytes);
        return ToLowerHex(bytes);
    }

    private void CleanupExpiredDataImports()
    {
        List<StagedDataImport> expired;
        lock (dataImportLock)
        {
            expired = stagedDataImports.Values.Where(x => x.expiresUtc <= DateTime.UtcNow).ToList();
            foreach (StagedDataImport item in expired) stagedDataImports.Remove(item.token);
        }
        foreach (StagedDataImport item in expired) SafeDeleteImportStaging(item.stagingRoot);
        try
        {
            foreach (string directory in Directory.GetDirectories(dataImportStagingRoot))
                if (Directory.GetLastWriteTimeUtc(directory) < DateTime.UtcNow.Subtract(DataImportPreviewLifetime))
                    SafeDeleteImportStaging(directory);
        }
        catch { }
    }

    private void SafeDeleteImportStaging(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            string target = Path.GetFullPath(path);
            if (IsInsideRoot(target, dataImportStagingRoot) && Directory.Exists(target))
                Directory.Delete(target, true);
        }
        catch { }
    }

    private static void SafeDeleteNewImportPath(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch { }
    }

    private void TryWriteImportLog(DataImportReport report)
    {
        try
        {
            Directory.CreateDirectory(dataImportLogRoot);
            string id = "Import_" + DateTime.UtcNow.ToString("yyyy-MM-dd_HH-mm-ss",
                CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..8];
            report.importLogId = id;
            File.WriteAllText(Path.Combine(dataImportLogRoot, id + ".json"), JsonUtility.ToJson(report, true));
        }
        catch { }
    }

    [Serializable] private sealed class DataImportConfirmRequest
    {
        public string deviceId = string.Empty;
        public string username = string.Empty;
        public string previewToken = string.Empty;
        public DataImportOptions options = new();
    }

    [Serializable] private sealed class DataImportOptions
    {
        public bool mergeProfiles = true;
        public bool importAvatars = true;
        public bool importLeaderboards = true;
        public bool importRunAttempts = true;
        public bool importTrackStats = true;
        public bool importTitlesAchievements = true;
        public bool importWeeklyChallenges = true;
        public bool replaceActiveWeekly = false;
        public bool importUploadedTracks = false;
        public bool importUploadedAudio = false;
        public bool importCustomAnimations = false;
        public bool importNotifications = false;
    }

    [Serializable] private sealed class DataImportPreviewResponse
    {
        public bool success;
        public string previewToken = string.Empty;
        public string expiresAtUtc = string.Empty;
        public string schemaVersion = string.Empty;
        public string exportedAtUtc = string.Empty;
        public List<string> includedSections = new();
        public DataImportCounts counts = new();
        public int additions;
        public int duplicatesSkipped;
        public int conflicts;
        public int unsupportedRecords;
        public long estimatedImportBytes;
        public bool includesUploadedAudio;
        public List<string> warnings = new();
    }

    [Serializable] private sealed class DataImportCounts
    {
        public int profiles, avatars, scores, runAttempts, trackStats, weeklyChallenges;
        public int uploadedTracks, uploadedAudio, customAnimations, notifications;
    }

    [Serializable] private sealed class DataImportReport
    {
        public bool success;
        public int profilesAdded, profilesMerged, profileConflictsSkipped;
        public int avatarsImported, avatarsSkippedLocalExists;
        public int scoresAdded, duplicateScoresSkipped;
        public int runAttemptsAdded, duplicateRunAttemptsSkipped;
        public int trackStatsMerged;
        public int weeklyChallengesImported, weeklyChallengesSkipped;
        public int uploadedTracksImported, uploadedTracksSkipped;
        public int audioFilesImported, audioFilesSkipped;
        public int customAnimationsImported, customAnimationsSkipped;
        public int notificationsImported, notificationsSkipped;
        public int unsupportedRecords;
        public string backupId = string.Empty;
        public string importLogId = string.Empty;
        public List<string> warnings = new();
        public List<string> errors = new();
    }

    private sealed class StagedDataImport
    {
        public string token = string.Empty;
        public string deviceId = string.Empty;
        public string username = string.Empty;
        public string stagingRoot = string.Empty;
        public DateTime expiresUtc;
        public ValidatedImportPackage package;
    }

    private sealed class ValidatedImportPackage
    {
        public string stagingRoot = string.Empty;
        public DataExportManifest manifest;
        public PortableProfilesDatabase profiles;
        public PortableLeaderboardDatabase leaderboards;
        public PortableRunAttemptDatabase runAttempts;
        public PortableTrackStatsDatabase trackStats;
        public PortableWeeklyChallengeDatabase weekly;
        public PortableNotificationDatabase notifications;
        public List<string> relativeFiles = new();
        public long expandedBytes;
    }

    private sealed class ImportFileRollback
    {
        public string path = string.Empty;
        public bool existed;
        public byte[] bytes = Array.Empty<byte>();
    }

    [Serializable] private sealed class CompanionLeaderboardBackup
    {
        public List<CompanionAllTimeLeaderboardSnapshot> leaderboards = new();
    }

    [Serializable] private sealed class ImportBackupManifest
    {
        public string backupId = string.Empty;
        public string createdAtUtc = string.Empty;
        public List<string> affectedStores = new();
        public List<string> incomingProfileIds = new();
        public List<string> incomingUploadIds = new();
    }
}
