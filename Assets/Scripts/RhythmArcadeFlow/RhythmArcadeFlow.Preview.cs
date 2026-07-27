using System;
using System.Linq;
using UnityEngine;

public partial class RhythmArcadeFlow
{
    private void EnsurePreviewAudioSource()
    {
        songPreview?.EnsureAudioSource(gameController?.audioSource);
    }

    private void RequestSelectedSongPreview()
    {
        if (songPreview == null ||
            !songPreview.EnableSongPreviews ||
            state is not (ScreenState.SingleSelection or
                ScreenState.PlaylistSelection or
                ScreenState.UserTrackSelection))
        {
            StopSongPreviewImmediate();
            return;
        }

        RhythmSongPreviewRequest request = ResolveSelectedPreviewTarget();
        if (request == null || string.IsNullOrWhiteSpace(request.key))
        {
            StopSongPreviewImmediate();
            return;
        }

        songPreview.RequestPreview(request, gameController?.audioSource);
    }

    private RhythmSongPreviewRequest ResolveSelectedPreviewTarget()
    {
        if (userTracksTab)
        {
            if (userTracks.Count == 0) return null;
            UserTrackRecord track =
                userTracks[Mathf.Clamp(selectedUserTrack, 0, userTracks.Count - 1)];
            return track == null ? null : new RhythmSongPreviewRequest
            {
                key = CompanionUserTrackId(track),
                audioPath = track.audioPath,
                startSeconds = track.metadata?.previewStartSeconds ?? -1f,
                startNormalized = track.metadata?.previewStartNormalized ?? -1f,
                durationSeconds = track.metadata?.previewDurationSeconds ?? -1f
            };
        }

        string songName;
        if (playlistTab)
        {
            var playlists = GetPlaylists();
            if (playlists.Count == 0) return null;
            RhythmPlaylist playlist =
                playlists[Mathf.Clamp(selectedPlaylist, 0, playlists.Count - 1)];
            songName = ResolvePlaylistPreviewSong(playlist);
        }
        else
        {
            songName = songNames.Count == 0
                ? string.Empty
                : songNames[Mathf.Clamp(selectedSong, 0, songNames.Count - 1)];
        }

        if (string.IsNullOrWhiteSpace(songName)) return null;
        var entries = GetEntriesForSong(songName);
        RhythmChartLibraryEntry entry = entries.FirstOrDefault(x =>
            x?.song != null &&
            string.Equals(x.difficulty, GetSelectedDifficultyName(),
                StringComparison.OrdinalIgnoreCase)) ??
            entries.FirstOrDefault(x => x?.song != null);
        if (entry?.song == null) return null;
        RhythmTrackMetadata metadata = GetBuiltInMetadata(songName, entry);
        return new RhythmSongPreviewRequest
        {
            key = CompanionBuiltInTrackId(songName, entry),
            clip = entry.song,
            startSeconds = metadata?.previewStartSeconds ?? -1f,
            startNormalized = metadata?.previewStartNormalized ?? -1f,
            durationSeconds = metadata?.previewDurationSeconds ?? -1f
        };
    }

    private string ResolvePlaylistPreviewSong(RhythmPlaylist playlist)
    {
        if (playlist?.songNames == null) return string.Empty;
        string configured = playlist.previewTrackId?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(configured))
        {
            foreach (string candidate in songNames)
            {
                RhythmChartLibraryEntry entry =
                    GetEntriesForSong(candidate).FirstOrDefault();
                RhythmTrackMetadata metadata =
                    GetBuiltInMetadata(candidate, entry);
                if (string.Equals(candidate, configured,
                        StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(metadata?.id, configured,
                        StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(CompanionBuiltInTrackId(candidate, entry),
                        configured, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
        }

        return playlist.songNames.FirstOrDefault(
            x => GetEntriesForSong(x).Any(entry => entry?.song != null)) ??
            string.Empty;
    }

    private void StopSongPreviewImmediate()
    {
        songPreview?.StopImmediate();
    }
}
