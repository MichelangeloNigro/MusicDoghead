using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;
using UnityEngine.Video;

public partial class RhythmArcadeFlow
{
    private void SubscribeEvents()
    {
        if (subscribed || evolutionSystem == null) return;
        evolutionSystem.GameOver += HandleGameOver;
        evolutionSystem.EndBonusApplied += HandleClear;
        if (gameController != null) gameController.SongEnded += HandlePlaylistTrackEnded;
        subscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (!subscribed || evolutionSystem == null) return;
        evolutionSystem.GameOver -= HandleGameOver;
        evolutionSystem.EndBonusApplied -= HandleClear;
        if (gameController != null) gameController.SongEnded -= HandlePlaylistTrackEnded;
        subscribed = false;
    }

    private void HandleClear(int appliedFormBonus)
    {
        // End-of-song events are not allowed to replace a completed playlist result
        // with a second clear interpreted as a normal single track.
        if (resultIsPlaylist && !awaitingPlaylistResult) return;

        resultFinalForm = evolutionSystem != null ? evolutionSystem.CurrentForm : RhythmFinalForm.Rabbit;
        formBonus = Mathf.Max(0, appliedFormBonus);
        if (awaitingPlaylistResult)
        {
            baseScore = playlistTrackScores.Sum(x => x.score);
            finalScore = baseScore;
            resultSongName = activePlaylistName;
            resultLeaderboardName = "PLAYLIST:" + activePlaylistName;
            resultDifficulty = playlistTrackScores.FirstOrDefault()?.difficulty ?? companionActiveEntry?.difficulty ?? "easy";
            resultIsPlaylist = true;
            resultIsUserTrack = false;
            awaitingPlaylistResult = false;
        }
        else
        {
            finalScore = scoreSystem != null ? scoreSystem.hiddenScore : formBonus;
            baseScore = Mathf.Max(0, finalScore - formBonus);
            resultSongName = activeTrackIsUser && activeUserTrack != null ? activeUserTrack.DisplayName : GetCurrentSongName();
            resultLeaderboardName = activeTrackIsUser && activeUserTrack != null ? activeUserTrack.LeaderboardName : resultSongName;
            resultDifficulty = companionActiveEntry?.difficulty ?? "easy";
            resultIsPlaylist = false;
            resultIsUserTrack = activeTrackIsUser;
            playlistTrackScores.Clear();
        }
        playlistQueue.Clear();
        playlistTrackIndex = -1;
        ShowOnly(ScreenState.Clear);
        ConfigureResult(false, baseScore, formBonus, finalScore);
    }

    private void HandleGameOver()
    {
        resultFinalForm = evolutionSystem != null ? evolutionSystem.CurrentForm : RhythmFinalForm.Worm;
        CancelPlaylistSession();
        finalScore = baseScore = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        formBonus = 0;
        resultSongName = activeTrackIsUser && activeUserTrack != null ? activeUserTrack.DisplayName : GetCurrentSongName();
        resultLeaderboardName = activeTrackIsUser && activeUserTrack != null ? activeUserTrack.LeaderboardName : resultSongName;
        resultDifficulty = companionActiveEntry?.difficulty ?? "easy";
        resultIsUserTrack = activeTrackIsUser;
        StopGameplayForGameOver();
        ShowOnly(ScreenState.GameOver);
        ConfigureResult(true, baseScore, formBonus, finalScore);
    }

    private void ConfigureResult(bool gameOver, int basePoints, int bonus, int total)
    {
        if (resultScreen == null) return;
        resultScreen.EnableInClassList("game-over-layout", gameOver);
        bool playlistResult = !gameOver && resultIsPlaylist;
        SetText("result-title", gameOver ? "GAME OVER!" : playlistResult ? "PLAYLIST CLEAR!" : "CLEAR!");
        string scoreText = playlistTrackScores.Count > 0 ? string.Join("\n", playlistTrackScores.Select(x => string.Format("{0}  {1:N0}", x.songName, x.score))) : string.Format("BASE POINTS  {0:N0}", basePoints);
        SetText("base-score", gameOver ? string.Format("POINTS  {0:N0}", basePoints) : scoreText);
        SetText("bonus-score", gameOver || playlistResult ? string.Empty : string.Format("+ FORM BONUS  {0:N0}", bonus));
        SetText("final-score", gameOver ? string.Empty : string.Format(playlistResult ? "PLAYLIST TOTAL  {0:N0}" : "TOTAL  {0:N0}", total));
        SetText("result-dialogue", FormatResultText(gameOver ? gameOverDialogue : clearDialogue, basePoints, bonus, total));
        string prompt = gameOver && resultIsUserTrack
            ? GetKeyDisplayName(GetConfirmKey()) + ": USER TRACKS"
            : FormatControlPrompt(gameOver ? gameOverPrompt : clearPrompt);
        SetText("result-prompt", prompt);
        ApplyCharacterSprite(gameOver);
    }

    private string FormatResultText(string template, int basePoints, int bonus, int total)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        return template.Replace("{BASE}", basePoints.ToString("N0")).Replace("{BONUS}", bonus.ToString("N0")).Replace("{TOTAL}", total.ToString("N0")).Replace("{SONG}", resultSongName);
    }

    private void ApplyCharacterSprite(bool gameOver)
    {
        if (characterImage == null) return;
        characterImage.RemoveFromClassList(gameOver ? "character-left" : "character-right");
        characterImage.AddToClassList(gameOver ? "character-right" : "character-left");
        RefreshCharacterSprite();
    }

    private void ShowNameEntry()
    {
        int count = Mathf.Max(1, nameSlotCount);
        if (nameCharacterIndices == null || nameCharacterIndices.Length != count) nameCharacterIndices = new int[count];
        selectedNameSlot = 0;
        Array.Clear(nameCharacterIndices, 0, nameCharacterIndices.Length);
        ShowOnly(ScreenState.NameEntry);
        DrawNameSlots();
        string confirm = GetKeyDisplayName(GetConfirmKey());
        string back = GetKeyDisplayName(GetBackKey());
        SetText("name-prompt", allowBackButtonInNameEntry ? string.Format("UP / DOWN: LETTER    {0}: CONFIRM    {1}: BACK", confirm, back) : string.Format("UP / DOWN: LETTER    {0}: CONFIRM", confirm));
    }

    private void HandleNameInput(bool up, bool down, bool confirm, bool back)
    {
        if (nameCharacterIndices == null || nameCharacterIndices.Length == 0) return;
        string alphabet = GetNameAlphabet();
        if (up || down)
        {
            nameCharacterIndices[selectedNameSlot] = Mod(nameCharacterIndices[selectedNameSlot] + (up ? 1 : -1), alphabet.Length);
            DrawNameSlots();
            Cycle("name-slot-" + (selectedNameSlot + 1));
        }
        if (back && allowBackButtonInNameEntry)
        {
            selectedNameSlot = Mathf.Max(0, selectedNameSlot - 1);
            DrawNameSlots();
            Back("name-slots");
            Debounce();
            return;
        }
        if (!confirm) return;
        string slotElement = "name-slot-" + (selectedNameSlot + 1);
        if (selectedNameSlot + 1 < nameCharacterIndices.Length)
        {
            Submit(slotElement);
            selectedNameSlot++;
            DrawNameSlots();
            Debounce();
            return;
        }

        NavigateWithSubmit(slotElement, ScreenState.Leaderboard, () =>
        {
            selectedNameSlot++;
            string playerName = new string(nameCharacterIndices.Select(i => alphabet[i]).ToArray());
            foreach (PlaylistTrackScore track in playlistTrackScores) SaveScore(track.songName, track.difficulty, playerName, track.score);
            if (SaveScore(resultLeaderboardName, resultDifficulty, playerName, finalScore)) StartHighScoreCelebration(); else ShowLeaderboard();
        });
    }

    private void DrawNameSlots()
    {
        if (nameSlots == null) return;
        string alphabet = GetNameAlphabet();
        int count = nameCharacterIndices != null ? nameCharacterIndices.Length : 0;
        bool usedStaticSlots = false;
        for (int i = 0; i < 8; i++)
        {
            Label slot = root != null ? root.Q<Label>("name-slot-" + (i + 1)) : null;
            if (slot == null) continue;
            usedStaticSlots = true;
            bool active = i < count;
            SetVisible(slot, active);
            if (!active) continue;
            slot.text = alphabet[nameCharacterIndices[i]].ToString();
            slot.EnableInClassList("active", i == selectedNameSlot);
            slot.EnableInClassList("active-entry", i == selectedNameSlot);
        }
        if (usedStaticSlots) return;

        nameSlots.Clear();
        for (int i = 0; i < count; i++)
        {
            Label slot = new Label(alphabet[nameCharacterIndices[i]].ToString());
            slot.name = "name-slot-" + (i + 1);
            slot.AddToClassList("name-slot");
            slot.EnableInClassList("active", i == selectedNameSlot);
            slot.EnableInClassList("active-entry", i == selectedNameSlot);
            nameSlots.Add(slot);
        }
    }

    private void ShowLeaderboard()
    {
        ShowOnly(ScreenState.Leaderboard);
        DrawLeaderboardContents();
    }

    private void DrawLeaderboardContents()
    {
        RefreshCharacterSprite();
        SetText("leaderboard-song", resultSongName + "  •  " + RhythmChartGenerationDefaults.NormalizeDifficulty(resultDifficulty).ToUpperInvariant());
        SetText("leaderboard-prompt", GetKeyDisplayName(GetConfirmKey()) + (resultIsPlaylist ? ": PLAYLIST SELECT" : resultIsUserTrack ? ": USER TRACKS" : ": MUSIC SELECT"));
        if (leaderboardRows == null) return;

        List<ScoreEntry> scores = LoadScores(resultLeaderboardName, resultDifficulty);
        for (int i = 0; i < 5; i++)
        {
            ScoreEntry entry = i < scores.Count ? scores[i] : new ScoreEntry { name = "-----", score = 0 };
            Label rank = root != null ? root.Q<Label>("leaderboard-rank-" + (i + 1)) : null;
            Label name = root != null ? root.Q<Label>("leaderboard-name-" + (i + 1)) : null;
            Label score = root != null ? root.Q<Label>("leaderboard-score-" + (i + 1)) : null;
            if (rank != null) rank.text = (i + 1).ToString();
            if (name != null) name.text = entry.name;
            if (score != null) score.text = entry.score.ToString("N0");
            VisualElement row = root != null ? root.Q<VisualElement>("leaderboard-row-" + (i + 1)) : null;
            if (row != null)
                row.EnableInClassList("new-score-row", string.Equals(entry.name, GetSubmittedName(), StringComparison.OrdinalIgnoreCase) && entry.score == finalScore);
        }
    }

    private void StartHighScoreCelebration()
    {
        if (highScoreCelebrationMode == HighScoreCelebrationMode.None) { ShowLeaderboard(); return; }
        if (highScoreCelebrationMode == HighScoreCelebrationMode.Video)
        {
            if (highScoreVideoPlayer == null || highScoreVideo == null) { Debug.LogWarning("High-score video mode is missing a VideoPlayer or VideoClip.", this); ShowLeaderboard(); return; }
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
        bool videoFinished = highScoreCelebrationMode == HighScoreCelebrationMode.Video && elapsed > 0.25f && highScoreVideoPlayer != null && highScoreVideoPlayer.frame > 0 && !highScoreVideoPlayer.isPlaying;
        if ((allowSkippingHighScoreCelebration && confirm) || elapsed >= highScoreCelebrationDuration || videoFinished) FinishHighScoreCelebration();
    }

    private void FinishHighScoreCelebration()
    {
        if (highScoreVideoPlayer != null && highScoreVideoPlayer.isPlaying) highScoreVideoPlayer.Stop();
        onHighScoreCelebrationFinished?.Invoke();
        ShowLeaderboard();
    }

    public void ShowSongSelection() { if (playlistTab) ShowPlaylistSelection(); else if (userTracksTab) ShowUserTrackSelection(); else ShowSingleTrackSelection(); }
    public void ShowSingleTrackSelection() { ShowSelection(false); }
    public void ShowPlaylistSelection() { ShowSelection(true); }
    public void ShowUserTrackSelection() { ShowSelection(false, true); }
    private void ShowTitleScreen() { ShowOnly(ScreenState.Title); }
    public void ShowMainMenu() { selectedMainItem = Mathf.Clamp(selectedMainItem, 0, mainMenuItems.Length - 1); ShowOnly(ScreenState.MainMenu); DrawMainMenu(); }
}
