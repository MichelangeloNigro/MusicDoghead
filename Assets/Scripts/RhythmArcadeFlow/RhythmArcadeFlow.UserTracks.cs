using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;

public partial class RhythmArcadeFlow
{
    [Serializable]
    private class UserTrackMetadata
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public string artist = string.Empty;
        public string user = string.Empty;
        public string uploadedBy = string.Empty;
        public string uploaderDeviceId = string.Empty;
        public string uploaderUsername = string.Empty;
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
        public string generationStatus = string.Empty;
        public string generationError = string.Empty;
        public bool allowCompanionDownload = true;
        public bool overrideCompanionDownload;
        public float previewStartSeconds = -1f;
        public float previewStartNormalized = -1f;
        public float previewDurationSeconds = -1f;
    }

    private class UserTrackRecord
    {
        public string folderPath;
        public string audioPath;
        public UserTrackMetadata metadata;
        public readonly List<RhythmChartLibraryEntry> difficulties = new();

        public string Title => !string.IsNullOrWhiteSpace(metadata?.title)
            ? metadata.title.Trim()
            : Path.GetFileName(folderPath);

        public string DisplayName => string.IsNullOrWhiteSpace(metadata?.artist)
            ? Title
            : Title + " — " + metadata.artist.Trim();

        public string LeaderboardName
        {
            get
            {
                string id = !string.IsNullOrWhiteSpace(metadata?.id) ? metadata.id.Trim() : folderPath;
                return "USER_TRACK:" + id;
            }
        }
    }

    private readonly List<UserTrackRecord> userTracks = new();
    private readonly Dictionary<RhythmChartLibraryEntry, UserTrackRecord> userTrackByDifficulty = new();
    private UserTrackRecord activeUserTrack;
    private AudioClip runtimeUserTrackAudio;
    private TextAsset runtimeUserTrackChart;
    private Coroutine userTrackLoadRoutine;

    private string UserTracksRoot => Path.Combine(Application.persistentDataPath, "UserTracks");

    private void RefreshUserTracks()
    {
        ReleaseUserTrackChartAssets();
        userTracks.Clear();
        userTrackByDifficulty.Clear();

        try
        {
            Directory.CreateDirectory(UserTracksRoot);
            foreach (string folder in Directory.GetDirectories(UserTracksRoot))
            {
                UserTrackRecord track = TryReadUserTrack(folder);
                if (track != null)
                    userTracks.Add(track);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Could not scan User Tracks at '" + UserTracksRoot + "': " + ex.Message, this);
        }

        userTracks.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    private UserTrackRecord TryReadUserTrack(string folder)
    {
        string audioPath = FindFileIgnoreCase(folder, "song.mp3");
        if (string.IsNullOrEmpty(audioPath))
            return null;

        UserTrackMetadata metadata = ReadUserTrackMetadata(folder);
        UserTrackRecord track = new()
        {
            folderPath = folder,
            audioPath = audioPath,
            metadata = metadata
        };

        foreach (string difficulty in new[] { "easy", "medium", "hard" })
        {
            string chartPath = FindFileIgnoreCase(folder, "chart_" + difficulty + ".json");
            if (string.IsNullOrEmpty(chartPath))
                continue;

            try
            {
                string json = File.ReadAllText(chartPath);
                RhythmChart parsed = JsonUtility.FromJson<RhythmChart>(json);
                if (parsed == null || parsed.events == null)
                {
                    Debug.LogWarning("Ignoring invalid User Track chart: " + chartPath, this);
                    continue;
                }

                TextAsset chartAsset = new(json) { name = Path.GetFileNameWithoutExtension(chartPath) };
                RhythmChartLibraryEntry entry = new()
                {
                    songName = track.DisplayName,
                    difficulty = difficulty,
                    difficultyRating = DefaultUserDifficultyRating(difficulty),
                    chart = chartAsset
                };
                track.difficulties.Add(entry);
                userTrackByDifficulty[entry] = track;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Ignoring unreadable User Track chart '" + chartPath + "': " + ex.Message, this);
            }
        }

        return track.difficulties.Count > 0 ? track : null;
    }

    private UserTrackMetadata ReadUserTrackMetadata(string folder)
    {
        string path = FindFileIgnoreCase(folder, "metadata.json");
        if (string.IsNullOrEmpty(path))
            return new UserTrackMetadata();

        try
        {
            string json = File.ReadAllText(path);
            UserTrackMetadata metadata = JsonUtility.FromJson<UserTrackMetadata>(json) ?? new UserTrackMetadata();
            if (json.IndexOf("\"previewStartSeconds\"", StringComparison.OrdinalIgnoreCase) < 0)
                metadata.previewStartSeconds = -1f;
            if (json.IndexOf("\"previewStartNormalized\"", StringComparison.OrdinalIgnoreCase) < 0)
                metadata.previewStartNormalized = -1f;
            if (json.IndexOf("\"previewDurationSeconds\"", StringComparison.OrdinalIgnoreCase) < 0)
                metadata.previewDurationSeconds = -1f;
            if (json.IndexOf("\"allowCompanionDownload\"", StringComparison.OrdinalIgnoreCase) >= 0 &&
                json.IndexOf("\"overrideCompanionDownload\"", StringComparison.OrdinalIgnoreCase) < 0)
                metadata.overrideCompanionDownload = true;
            return metadata;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Could not read User Track metadata '" + path + "': " + ex.Message, this);
            return new UserTrackMetadata();
        }
    }

    private static string FindFileIgnoreCase(string folder, string fileName)
    {
        try
        {
            return Directory.GetFiles(folder)
                .FirstOrDefault(path => string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private static int DefaultUserDifficultyRating(string difficulty)
    {
        return difficulty switch
        {
            "easy" => 3,
            "medium" => 6,
            "hard" => 9,
            _ => 1
        };
    }

    private void StartSelectedUserTrack(RhythmChartLibraryEntry difficultyEntry)
    {
        StopSongPreviewImmediate();
        if (difficultyEntry == null || !userTrackByDifficulty.TryGetValue(difficultyEntry, out UserTrackRecord track))
        {
            Invalid(SelectionElement("wheel-active"));
            return;
        }

        if (userTrackLoadRoutine != null)
            StopCoroutine(userTrackLoadRoutine);
        userTrackLoadRoutine = StartCoroutine(LoadAndStartUserTrack(track, difficultyEntry));
    }

    private IEnumerator LoadAndStartUserTrack(UserTrackRecord track, RhythmChartLibraryEntry difficultyEntry)
    {
        if (track == null || difficultyEntry?.chart == null || !File.Exists(track.audioPath))
        {
            HandleUserTrackLoadFailure("The selected User Track is missing its audio or chart file.");
            yield break;
        }

        string audioUri;
        try { audioUri = new Uri(track.audioPath).AbsoluteUri; }
        catch (Exception ex)
        {
            HandleUserTrackLoadFailure("Invalid User Track audio path: " + ex.Message);
            yield break;
        }

        using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(audioUri, AudioType.MPEG);
        DownloadHandlerAudioClip download = request.downloadHandler as DownloadHandlerAudioClip;
        if (download != null)
            download.streamAudio = false;

        yield return request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success)
        {
            HandleUserTrackLoadFailure("Could not load User Track MP3: " + request.error);
            yield break;
        }

        AudioClip loadedClip = DownloadHandlerAudioClip.GetContent(request);
        if (loadedClip == null)
        {
            HandleUserTrackLoadFailure("The User Track MP3 did not produce a valid AudioClip.");
            yield break;
        }

        ReleaseRuntimeUserAudio();
        ReleaseRuntimeUserChart();
        runtimeUserTrackAudio = loadedClip;
        runtimeUserTrackAudio.name = track.Title;
        difficultyEntry.song = runtimeUserTrackAudio;
        runtimeUserTrackChart = difficultyEntry.chart;
        activeUserTrack = track;
        activeTrackIsUser = true;
        userTrackLoadRoutine = null;

        CancelPlaylistSession();
        if (!StartChartEntry(difficultyEntry, true))
        {
            activeTrackIsUser = false;
            HandleUserTrackLoadFailure("The User Track could not be prepared for gameplay.");
        }
    }

    private void HandleUserTrackLoadFailure(string message)
    {
        userTrackLoadRoutine = null;
        activeUserTrack = null;
        ReleaseRuntimeUserAudio();
        ReleaseRuntimeUserChart();
        Debug.LogWarning(message, this);
        ShowUserTrackSelection();
        SetText("user-prompt", message.ToUpperInvariant() + "    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
        Invalid("user-wheel-active");
    }

    private void ReleaseRuntimeUserAudio()
    {
        if (runtimeUserTrackAudio == null)
            return;
        if (gameController?.audioSource != null && gameController.audioSource.clip == runtimeUserTrackAudio)
            gameController.audioSource.clip = null;
        Destroy(runtimeUserTrackAudio);
        runtimeUserTrackAudio = null;
    }

    private void ReleaseRuntimeUserChart()
    {
        if (runtimeUserTrackChart == null)
            return;
        if (gameController != null && gameController.chartJson == runtimeUserTrackChart)
            gameController.chartJson = null;
        Destroy(runtimeUserTrackChart);
        runtimeUserTrackChart = null;
    }

    private void ReleaseUserTrackChartAssets()
    {
        foreach (UserTrackRecord track in userTracks)
            foreach (RhythmChartLibraryEntry entry in track.difficulties)
                if (entry?.chart != null && entry.chart != runtimeUserTrackChart)
                    Destroy(entry.chart);
    }

    private static string UserTrackUploader(UserTrackRecord track)
    {
        if (!string.IsNullOrWhiteSpace(track?.metadata?.uploaderUsername))
            return track.metadata.uploaderUsername.Trim();
        if (!string.IsNullOrWhiteSpace(track?.metadata?.user))
            return track.metadata.user.Trim();
        if (!string.IsNullOrWhiteSpace(track?.metadata?.uploadedBy))
            return track.metadata.uploadedBy.Trim();
        return "LOCAL USER";
    }
}
