using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;
using UnityEngine.Video;

public partial class RhythmArcadeFlow
{
    private readonly List<TextMeshPro> activeJudgementCallouts = new();

    private void SubscribeJudgementCallouts()
    {
        if (scoreSystem != null)
            scoreSystem.OnJudgementResolved += HandleJudgementCallout;
    }

    private void UnsubscribeJudgementCallouts()
    {
        if (scoreSystem != null)
            scoreSystem.OnJudgementResolved -= HandleJudgementCallout;
        for (int i = activeJudgementCallouts.Count - 1; i >= 0; i--)
            if (activeJudgementCallouts[i] != null)
                Destroy(activeJudgementCallouts[i].gameObject);
        activeJudgementCallouts.Clear();
    }

    private void HandleJudgementCallout(RhythmJudgement judgement, string _)
    {
        if (!enableJudgementCallouts || !isActiveAndEnabled)
            return;

        while (activeJudgementCallouts.Count >= Mathf.Max(1, judgementCalloutMaxActive))
        {
            TextMeshPro oldest = activeJudgementCallouts[0];
            activeJudgementCallouts.RemoveAt(0);
            if (oldest != null) Destroy(oldest.gameObject);
        }

        ResolveJudgementCalloutPath(out Vector3 origin, out Vector3 mainDirection);
        float halfCone = Mathf.Max(0f, judgementCalloutConeAngle) * 0.5f;
        float randomAngle = UnityEngine.Random.Range(-halfCone, halfCone);
        Vector3 direction = Quaternion.AngleAxis(randomAngle, Vector3.forward) * mainDirection;

        GameObject calloutObject = new($"Judgement {judgement}");
        calloutObject.transform.position = origin;
        calloutObject.transform.rotation = Quaternion.FromToRotation(Vector3.up, direction);
        TextMeshPro label = calloutObject.AddComponent<TextMeshPro>();
        label.text = judgement.ToString().ToUpperInvariant();
        label.fontSize = Mathf.Max(1f, judgementCalloutFontSize);
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Bottom;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        label.color = JudgementCalloutColor(judgement);
        label.sortingOrder = 100;
        activeJudgementCallouts.Add(label);
        StartCoroutine(AnimateJudgementCallout(label, origin, direction));
    }

    private IEnumerator AnimateJudgementCallout(TextMeshPro label, Vector3 origin, Vector3 direction)
    {
        float duration = Mathf.Max(0.1f, judgementCalloutDuration);
        Color startColor = label.color;
        Vector3 baseScale = label.transform.localScale;
        for (float elapsed = 0f; elapsed < duration && label != null; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - (1f - t) * (1f - t);
            label.transform.position = origin + direction * (judgementCalloutDistance * eased);
            label.transform.localScale = baseScale * Mathf.Lerp(judgementCalloutScalePunch, 1f, eased);
            label.color = new Color(startColor.r, startColor.g, startColor.b, 1f - t);
            yield return null;
        }
        if (label != null)
        {
            activeJudgementCallouts.Remove(label);
            Destroy(label.gameObject);
        }
    }

    private void ResolveJudgementCalloutPath(out Vector3 origin, out Vector3 direction)
    {
        Transform reference = judgementCalloutAnchor;
        if (reference == null && characterRenderer != null)
            reference = characterRenderer.transform.parent != null
                ? characterRenderer.transform.parent
                : characterRenderer.transform;
        if (reference == null && characterPresentation != null)
            reference = characterPresentation.transform;

        if (reference != null)
        {
            origin = reference.TransformPoint(judgementCalloutLocalOffset);
            direction = reference.TransformDirection(judgementCalloutConeDirection);
        }
        else
        {
            // Preserve the previous safe origin only when no character transform is available.
            origin = gameController != null && gameController.hitPoint != null
                ? gameController.hitPoint.position
                : transform.position;
            origin += judgementCalloutLocalOffset;
            direction = judgementCalloutConeDirection;
        }

        if (direction.sqrMagnitude < 0.0001f)
            direction = Vector3.up;
        else
            direction.Normalize();
    }

    private void OnDrawGizmos()
    {
#if UNITY_EDITOR
        if (!judgementCalloutDebugGizmos)
            return;

        ResolveJudgementCalloutPath(out Vector3 origin, out Vector3 direction);
        float distance = Mathf.Max(0.1f, judgementCalloutDistance);
        float halfCone = Mathf.Max(0f, judgementCalloutConeAngle) * 0.5f;
        Vector3 leftBoundary = Quaternion.AngleAxis(-halfCone, Vector3.forward) * direction;
        Vector3 rightBoundary = Quaternion.AngleAxis(halfCone, Vector3.forward) * direction;
        Vector3 tip = origin + direction * distance;

        Gizmos.color = new Color(1f, 0.8f, 0.1f, 1f);
        Gizmos.DrawSphere(origin, 0.075f);
        Gizmos.DrawLine(origin, tip);
        DrawJudgementCalloutArrowHead(tip, direction, distance);

        Gizmos.color = new Color(0.2f, 0.85f, 1f, 0.8f);
        Gizmos.DrawLine(origin, origin + leftBoundary * distance);
        Gizmos.DrawLine(origin, origin + rightBoundary * distance);
#endif
    }

    private static void DrawJudgementCalloutArrowHead(Vector3 tip, Vector3 direction, float distance)
    {
        float headLength = Mathf.Min(0.2f, distance * 0.25f);
        Vector3 back = -direction * headLength;
        Gizmos.DrawLine(tip, tip + Quaternion.AngleAxis(28f, Vector3.forward) * back);
        Gizmos.DrawLine(tip, tip + Quaternion.AngleAxis(-28f, Vector3.forward) * back);
    }

    private static Color JudgementCalloutColor(RhythmJudgement judgement)
    {
        return judgement switch
        {
            RhythmJudgement.Perfect => new Color(1f, 0.9f, 0.2f),
            RhythmJudgement.Good => new Color(0.25f, 1f, 0.55f),
            RhythmJudgement.Bad => new Color(1f, 0.55f, 0.2f),
            _ => new Color(1f, 0.25f, 0.3f)
        };
    }

    private void SubscribeEvents()
    {
        if (subscribed) return;
        if (evolutionSystem != null)
        {
            evolutionSystem.GameOver += HandleGameOver;
            evolutionSystem.EndBonusApplied += HandleClear;
        }
        if (gameController != null) gameController.SongEnded += HandlePlaylistTrackEnded;
        SubscribeJudgementCallouts();
        subscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (!subscribed) return;
        if (evolutionSystem != null)
        {
            evolutionSystem.GameOver -= HandleGameOver;
            evolutionSystem.EndBonusApplied -= HandleClear;
        }
        if (gameController != null) gameController.SongEnded -= HandlePlaylistTrackEnded;
        UnsubscribeJudgementCallouts();
        subscribed = false;
    }

    private void HandleClear(int appliedFormBonus)
    {
        // End-of-song events are not allowed to replace a completed playlist result
        // with a second clear interpreted as a normal single track.
        if (resultIsPlaylist && !awaitingPlaylistResult) return;

        CompleteRunHistory(RunEndReason.Cleared);
        ResetHighScoreResultState();
        resultWasGameOver = false;
        resultPlaylistWasStopped = false;
        resultFinalForm = evolutionSystem != null ? evolutionSystem.CurrentForm : RhythmFinalForm.Rabbit;
        formBonus = Mathf.Max(0, appliedFormBonus);
        if (awaitingPlaylistResult)
        {
            baseScore = playlistTrackScores.Sum(x => x.score);
            finalScore = baseScore;
            resultSongName = activePlaylistName;
            resultLeaderboardName = "playlist:" + activePlaylistName;
            resultLegacyLeaderboardName = "PLAYLIST:" + activePlaylistName;
            resultDifficulty = playlistTrackScores.FirstOrDefault()?.difficulty ?? companionActiveEntry?.difficulty ?? "easy";
            resultIsPlaylist = true;
            resultIsUserTrack = false;
            awaitingPlaylistResult = false;
            CapturePlaylistResultStats();
        }
        else
        {
            finalScore = scoreSystem != null ? scoreSystem.hiddenScore : formBonus;
            baseScore = Mathf.Max(0, finalScore - formBonus);
            string builtInSongName = GetCurrentSongName();
            resultSongName = activeTrackIsUser && activeUserTrack != null ? activeUserTrack.DisplayName : builtInSongName;
            resultLeaderboardName = activeTrackIsUser && activeUserTrack != null
                ? CompanionUserTrackId(activeUserTrack)
                : CompanionBuiltInTrackId(builtInSongName, companionActiveEntry);
            resultLegacyLeaderboardName = activeTrackIsUser && activeUserTrack != null ? activeUserTrack.LeaderboardName : builtInSongName;
            resultDifficulty = companionActiveEntry?.difficulty ?? "easy";
            resultIsPlaylist = false;
            resultIsUserTrack = activeTrackIsUser;
            playlistTrackScores.Clear();
            CaptureCurrentResultStats();
        }
        playlistQueue.Clear();
        playlistTrackIndex = -1;
        ShowOnly(ScreenState.Clear);
        ConfigureResult(false, baseScore, formBonus, finalScore);
    }

    private void HandleGameOver()
    {
        bool failedPlaylist = playlistTrackIndex >= 0 && playlistQueue.Count > 0 && !string.IsNullOrWhiteSpace(activePlaylistName);
        string failedPlaylistName = activePlaylistName;
        int failedPlaylistTotalSongs = playlistQueue.Count;
        string failedSong = failedPlaylist
            ? GetEntrySongName(playlistQueue[Mathf.Clamp(playlistTrackIndex, 0, playlistQueue.Count - 1)])
            : string.Empty;
        CompleteRunHistory(RunEndReason.Failed);
        ResetHighScoreResultState();
        resultWasGameOver = true;
        resultPlaylistWasStopped = false;
        resultFinalForm = evolutionSystem != null ? evolutionSystem.CurrentForm : RhythmFinalForm.Worm;
        int currentTrackScore = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        if (failedPlaylist)
        {
            resultIsPlaylist = true;
            resultPlaylistSongsCleared = playlistTrackScores.Count;
            resultPlaylistTotalSongs = failedPlaylistTotalSongs;
            resultPlaylistStoppedSong = failedSong;
            resultMaxCombo = Mathf.Max(
                playlistTrackScores.Select(x => x.maxCombo).DefaultIfEmpty(0).Max(),
                scoreSystem != null ? scoreSystem.highestStreak : 0);
            resultPerfectCount = playlistTrackScores.Sum(x => x.perfectCount) + (scoreSystem != null ? scoreSystem.runPerfectCount : 0);
            resultGoodCount = playlistTrackScores.Sum(x => x.goodCount) + (scoreSystem != null ? scoreSystem.runGoodCount : 0);
            resultBadCount = playlistTrackScores.Sum(x => x.badCount) + (scoreSystem != null ? scoreSystem.runBadCount : 0);
            resultMissCount = playlistTrackScores.Sum(x => x.missCount) + (scoreSystem != null ? scoreSystem.runMissCount : 0);
            finalScore = baseScore = playlistTrackScores.Sum(x => x.score) + currentTrackScore;
        }
        else
        {
            resultIsPlaylist = false;
            finalScore = baseScore = currentTrackScore;
            CaptureCurrentResultStats();
        }
        formBonus = 0;
        string builtInSongName = GetCurrentSongName();
        resultSongName = failedPlaylist ? failedPlaylistName : activeTrackIsUser && activeUserTrack != null ? activeUserTrack.DisplayName : builtInSongName;
        resultLeaderboardName = failedPlaylist ? "playlist:" + failedPlaylistName : activeTrackIsUser && activeUserTrack != null
            ? CompanionUserTrackId(activeUserTrack)
            : CompanionBuiltInTrackId(builtInSongName, companionActiveEntry);
        resultLegacyLeaderboardName = failedPlaylist ? "PLAYLIST:" + failedPlaylistName : activeTrackIsUser && activeUserTrack != null ? activeUserTrack.LeaderboardName : builtInSongName;
        resultDifficulty = companionActiveEntry?.difficulty ?? "easy";
        resultIsUserTrack = activeTrackIsUser;
        CancelPlaylistSession(!failedPlaylist);
        StopGameplayForGameOver();
        ShowOnly(ScreenState.GameOver);
        ConfigureResult(true, baseScore, formBonus, finalScore);
    }

    private void HandleStoppedPlaylist()
    {
        if (playlistTrackIndex < 0 || playlistQueue.Count == 0)
            return;

        string playlistName = activePlaylistName;
        int playlistTotalSongs = playlistQueue.Count;
        string stoppedSong = GetEntrySongName(playlistQueue[Mathf.Clamp(playlistTrackIndex, 0, playlistQueue.Count - 1)]);
        CompleteRunHistory(RunEndReason.Quit);
        ResetHighScoreResultState();
        resultWasGameOver = true;
        resultPlaylistWasStopped = true;
        resultFinalForm = evolutionSystem != null ? evolutionSystem.CurrentForm : RhythmFinalForm.Worm;
        int currentTrackScore = scoreSystem != null ? scoreSystem.hiddenScore : 0;
        resultIsPlaylist = true;
        resultIsUserTrack = false;
        resultPlaylistSongsCleared = playlistTrackScores.Count;
        resultPlaylistTotalSongs = playlistTotalSongs;
        resultPlaylistStoppedSong = stoppedSong;
        resultMaxCombo = Mathf.Max(
            playlistTrackScores.Select(x => x.maxCombo).DefaultIfEmpty(0).Max(),
            scoreSystem != null ? scoreSystem.highestStreak : 0);
        resultPerfectCount = playlistTrackScores.Sum(x => x.perfectCount) + (scoreSystem != null ? scoreSystem.runPerfectCount : 0);
        resultGoodCount = playlistTrackScores.Sum(x => x.goodCount) + (scoreSystem != null ? scoreSystem.runGoodCount : 0);
        resultBadCount = playlistTrackScores.Sum(x => x.badCount) + (scoreSystem != null ? scoreSystem.runBadCount : 0);
        resultMissCount = playlistTrackScores.Sum(x => x.missCount) + (scoreSystem != null ? scoreSystem.runMissCount : 0);
        finalScore = baseScore = playlistTrackScores.Sum(x => x.score) + currentTrackScore;
        formBonus = 0;
        resultSongName = playlistName;
        resultLeaderboardName = "playlist:" + playlistName;
        resultLegacyLeaderboardName = "PLAYLIST:" + playlistName;
        resultDifficulty = companionActiveEntry?.difficulty ?? "easy";
        if (gameController != null) gameController.EditorStop();
        CancelPlaylistSession(false);
        ShowOnly(ScreenState.GameOver);
        ConfigureResult(true, baseScore, 0, finalScore);
    }

    private void ResetHighScoreResultState()
    {
        StopHighScoreProfileVisual();
        resultPlayerName = "AAAAA";
        resultGlobalBest = 0;
        resultGlobalBestName = "-----";
        resultPersonalBest = 0;
        resultPersonalRank = -1;
        resultCurrentRank = -1;
        resultIsGlobalBest = false;
        resultIsPersonalBest = false;
        resultHasRegisteredPlayer = false;
        highScoreCelebrationActive = false;
    }

    private void ConfigureResult(bool gameOver, int basePoints, int bonus, int total)
    {
        if (resultScreen == null) return;
        resultScreen.EnableInClassList("game-over-layout", gameOver);
        bool playlistResult = resultIsPlaylist;
        SetText("result-title", gameOver ? playlistResult ? resultPlaylistWasStopped ? "PLAYLIST STOPPED" : "PLAYLIST FAILED" : "GAME OVER!" : playlistResult ? "PLAYLIST CLEAR!" : "CLEAR!");
        string scoreText = playlistResult
            ? string.Format(gameOver ? "SCORE SO FAR  {0:N0}" : "PLAYLIST SCORE  {0:N0}", basePoints)
            : string.Format(gameOver ? "POINTS  {0:N0}" : "BASE POINTS  {0:N0}", basePoints);
        SetText("base-score", scoreText);
        SetText("bonus-score", gameOver || playlistResult ? string.Empty : string.Format("+ FORM BONUS  {0:N0}", bonus));
        SetText("final-score", gameOver ? string.Empty : string.Format(playlistResult ? "PLAYLIST TOTAL  {0:N0}" : "TOTAL  {0:N0}", total));
        SetText("result-recap", BuildResultRecap(gameOver));
        SetText("result-song-breakdown", playlistResult ? BuildPlaylistBreakdown() : string.Empty);
        SetText("result-dialogue", FormatResultText(gameOver ? gameOverDialogue : clearDialogue, basePoints, bonus, total));
        string effectiveGameOverPrompt = string.IsNullOrWhiteSpace(gameOverPrompt) || gameOverPrompt.IndexOf("MUSIC SELECT", StringComparison.OrdinalIgnoreCase) >= 0
            ? "A: CONTINUE"
            : gameOverPrompt;
        string prompt = gameOver
            ? FormatControlPrompt(effectiveGameOverPrompt)
            : FormatControlPrompt(clearPrompt);
        if (gameOver && companionServer != null && companionServer.HasActivePlayer)
            prompt += "    " + GetKeyDisplayName(GetBackKey()) + ": LOG OUT";
        SetText("result-prompt", prompt);
        ApplyCharacterSprite(gameOver);
    }

    private void CaptureCurrentResultStats()
    {
        resultMaxCombo = scoreSystem != null ? scoreSystem.highestStreak : 0;
        resultPerfectCount = scoreSystem != null ? scoreSystem.runPerfectCount : 0;
        resultGoodCount = scoreSystem != null ? scoreSystem.runGoodCount : 0;
        resultBadCount = scoreSystem != null ? scoreSystem.runBadCount : 0;
        resultMissCount = scoreSystem != null ? scoreSystem.runMissCount : 0;
        resultPlaylistSongsCleared = 0;
        resultPlaylistTotalSongs = 0;
        resultPlaylistStoppedSong = string.Empty;
        resultPlaylistWasStopped = false;
    }

    private void CapturePlaylistResultStats()
    {
        resultMaxCombo = playlistTrackScores.Select(x => x.maxCombo).DefaultIfEmpty(0).Max();
        resultPerfectCount = playlistTrackScores.Sum(x => x.perfectCount);
        resultGoodCount = playlistTrackScores.Sum(x => x.goodCount);
        resultBadCount = playlistTrackScores.Sum(x => x.badCount);
        resultMissCount = playlistTrackScores.Sum(x => x.missCount);
        resultPlaylistSongsCleared = playlistTrackScores.Count;
        resultPlaylistTotalSongs = Mathf.Max(resultPlaylistTotalSongs, playlistTrackScores.Count);
        resultPlaylistStoppedSong = string.Empty;
        resultPlaylistWasStopped = false;
    }

    private string BuildResultRecap(bool gameOver)
    {
        string judgements = string.Format(
            resultIsPlaylist
                ? "PERFECT: {1}\nGOOD: {2}\nBAD: {3}\nMISS: {4}\nBEST COMBO: {0}"
                : "PERFECT: {1}\nGOOD: {2}\nBAD: {3}\nMISS: {4}\nMAX COMBO: {0}",
            resultMaxCombo, resultPerfectCount, resultGoodCount, resultBadCount, resultMissCount);
        if (!resultIsPlaylist)
            return judgements;

        string recap = $"{judgements}\nSONGS CLEARED {resultPlaylistSongsCleared} / {Mathf.Max(resultPlaylistSongsCleared, resultPlaylistTotalSongs)}";
        if (gameOver && !string.IsNullOrWhiteSpace(resultPlaylistStoppedSong))
            recap += resultPlaylistWasStopped ? "\nSTOPPED ON: " + resultPlaylistStoppedSong : "\nFAILED ON: " + resultPlaylistStoppedSong;
        return recap;
    }

    private string BuildPlaylistBreakdown()
    {
        const int maxRows = 3;
        List<string> rows = playlistTrackScores.Take(maxRows)
            .Select(x => $"{x.songName} — {x.score:N0} · COMBO {x.maxCombo} · PERFECT {x.perfectCount} · GOOD {x.goodCount} · BAD {x.badCount} · MISS {x.missCount}")
            .ToList();
        if (playlistTrackScores.Count > maxRows)
            rows.Add($"+ {playlistTrackScores.Count - maxRows} MORE");
        return string.Join("\n", rows);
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
        string activeUsername = companionServer != null ? companionServer.GetActivePlayerUsername() : string.Empty;
        string alphabet = GetNameAlphabet();
        if (activeUsername.Length == count)
            for (int i = 0; i < count; i++)
            {
                int index = alphabet.IndexOf(activeUsername[i]);
                nameCharacterIndices[i] = Mathf.Max(0, index);
            }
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

        bool registeredPlayerBeforeSave = companionServer != null && companionServer.HasActivePlayer;
        NavigateWithSubmit(slotElement, registeredPlayerBeforeSave ? ScreenState.HighScoreCinematic : ScreenState.Leaderboard, () =>
        {
            selectedNameSlot++;
            string playerName = new string(nameCharacterIndices.Select(i => alphabet[i]).ToArray());
            resultHasRegisteredPlayer = registeredPlayerBeforeSave;
            ScoreSaveResult saved = default;
            if (!resultWasGameOver)
            {
                PrepareWeeklyScoreNotification();
                foreach (PlaylistTrackScore track in playlistTrackScores)
                    SaveScore(track.trackId, track.difficulty, playerName, track.score, track.legacyLeaderboardName, resultHasRegisteredPlayer);
                saved = SaveScore(resultLeaderboardName, resultDifficulty, playerName, finalScore, resultLegacyLeaderboardName, resultHasRegisteredPlayer);
                if (saved.wasSaved)
                    MarkLastRunAsLeaderboardScore();
            }
            resultPlayerName = playerName;
            resultIsGlobalBest = saved.isGlobalBest;
            resultIsPersonalBest = resultHasRegisteredPlayer && saved.isPersonalBest;
            resultGlobalBest = saved.globalBest;
            resultGlobalBestName = saved.globalBestName;
            resultPersonalBest = saved.personalBest;
            resultPersonalRank = saved.personalRank;
            resultCurrentRank = saved.currentRank;
            if (resultHasRegisteredPlayer && !resultWasGameOver) StartHighScoreCelebration();
            else ShowLeaderboard();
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
        string keep = GetKeyDisplayName(GetConfirmKey()) + (resultIsPlaylist ? ": PLAYLIST SELECT" : resultIsUserTrack ? ": USER TRACKS" : ": MUSIC SELECT");
        SetText("leaderboard-prompt", companionServer != null && companionServer.HasActivePlayer
            ? keep + "    " + GetKeyDisplayName(GetBackKey()) + ": LOG OUT"
            : keep);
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
                row.EnableInClassList("new-score-row", !resultWasGameOver && string.Equals(entry.name, GetSubmittedName(), StringComparison.OrdinalIgnoreCase) && entry.score == finalScore);
        }
    }

    private void StartHighScoreCelebration()
    {
        highScoreCelebrationActive = false;
        if (resultIsGlobalBest && highScoreCelebrationMode == HighScoreCelebrationMode.Video)
        {
            if (highScoreVideoPlayer == null || highScoreVideo == null)
                Debug.LogWarning("High-score video mode is missing a VideoPlayer or VideoClip. The High Score screen will still be shown.", this);
            else
            {
                highScoreVideoPlayer.clip = highScoreVideo;
                highScoreVideoPlayer.isLooping = false;
                highScoreVideoPlayer.Play();
                highScoreCelebrationActive = true;
            }
        }
        else if (resultIsGlobalBest && highScoreCelebrationMode == HighScoreCelebrationMode.InEngineEvent)
            highScoreCelebrationActive = true;
        if (highScoreCelebrationActive)
            onHighScoreCelebrationStarted?.Invoke();
        ShowOnly(ScreenState.HighScoreCinematic);
        DrawHighScoreContents();
    }

    private void DrawHighScoreContents()
    {
        SetText("highscore-title", resultIsGlobalBest ? "NEW GLOBAL HIGH SCORE" : "HIGH SCORE");
        SetText("highscore-track", resultSongName);
        SetText("highscore-difficulty", RhythmChartGenerationDefaults.NormalizeDifficulty(resultDifficulty).ToUpperInvariant());
        SetText("highscore-global-score", resultGlobalBest.ToString("N0"));
        SetText("highscore-global-name", resultGlobalBestName);
        SetText("highscore-current-score", finalScore.ToString("N0"));
        SetText("highscore-profile-name", resultPlayerName);
        SetText("highscore-current-rank", resultCurrentRank > 0 ? "RUN RANK  #" + resultCurrentRank : string.Empty);

        VisualElement personalPanel = root?.Q<VisualElement>("highscore-personal-panel");
        SetVisible(personalPanel, resultHasRegisteredPlayer);
        if (resultHasRegisteredPlayer)
        {
            SetText("highscore-personal-message", resultIsPersonalBest ? "NEW PERSONAL BEST" : "PERSONAL BEST");
            SetText("highscore-personal-best", resultPersonalBest.ToString("N0"));
            SetText("highscore-personal-rank", resultPersonalRank > 0 ? "PERSONAL RANK  #" + resultPersonalRank : "NO PERSONAL RANK");
        }

        SetText("highscore-prompt", GetKeyDisplayName(GetConfirmKey()) + ": CONTINUE" +
            (resultHasRegisteredPlayer ? "    " + GetKeyDisplayName(GetBackKey()) + ": LOG OUT" : string.Empty));
        RefreshHighScoreAvatar();
    }

    private void RefreshHighScoreAvatar()
    {
        VisualElement avatar = root?.Q<VisualElement>("highscore-profile-avatar");
        Label placeholder = root?.Q<Label>("highscore-profile-avatar-placeholder");
        VisualElement featuredAchievement = root?.Q<VisualElement>("highscore-profile-featured-achievement");
        Label selectedTitle = root?.Q<Label>("highscore-profile-title");
        VisualElement presentation = root?.Q<VisualElement>("highscore-presentation-animation");
        StopHighScoreProfileVisual();

        string titleText = string.Empty;
        byte[] featuredIconPng = Array.Empty<byte>();
        if (resultHasRegisteredPlayer && companionServer != null)
            companionServer.TryGetActivePlayerProfilePresentation(out titleText, out featuredIconPng);
        if (selectedTitle != null)
        {
            selectedTitle.text = titleText ?? string.Empty;
            SetVisible(selectedTitle, !string.IsNullOrWhiteSpace(titleText));
        }

        bool featuredShown = false;
        if (featuredAchievement != null && featuredIconPng?.Length > 0)
        {
            Texture2D texture = new(2, 2, TextureFormat.RGBA32, false) { name = "Companion Featured Achievement" };
            if (texture.LoadImage(featuredIconPng, true))
            {
                resultFeaturedAchievementTexture = texture;
                featuredAchievement.style.backgroundImage = new StyleBackground(texture);
                SetVisible(featuredAchievement, true);
                featuredShown = true;
            }
            else Destroy(texture);
        }
        if (featuredAchievement != null && !featuredShown)
        {
            featuredAchievement.style.backgroundImage = StyleKeyword.None;
            SetVisible(featuredAchievement, false);
        }

        if (avatar != null)
        {
            byte[] png = null;
            bool loaded = resultHasRegisteredPlayer && companionServer != null && companionServer.TryGetActivePlayerAvatarPng(out png) && png?.Length > 0;
            if (loaded)
            {
                Texture2D texture = new(2, 2, TextureFormat.RGBA32, false) { name = "Companion High Score Avatar" };
                if (texture.LoadImage(png, true))
                {
                    resultAvatarTexture = texture;
                    avatar.style.backgroundImage = new StyleBackground(texture);
                    SetVisible(placeholder, false);
                }
                else
                {
                    Destroy(texture);
                    loaded = false;
                }
            }

            if (!loaded)
            {
                avatar.style.backgroundImage = StyleKeyword.None;
                if (placeholder != null)
                {
                    placeholder.text = string.IsNullOrEmpty(resultPlayerName) ? "?" : resultPlayerName.Substring(0, 1);
                    SetVisible(placeholder, true);
                }
            }
        }

        if (!resultHasRegisteredPlayer || companionServer == null || presentation == null)
        {
            SetVisible(presentation, false);
            return;
        }

        string[] preferredStates = resultIsGlobalBest
            ? new[] { "global_record", "highscore" }
            : resultIsPersonalBest
                ? new[] { "personal_best", "highscore" }
                : new[] { "highscore" };
        if (!companionServer.TryGetActivePlayerPresentationAnimation(preferredStates, out byte[][] frames, out int fps))
        {
            SetVisible(presentation, false);
            return;
        }

        foreach (byte[] frame in frames)
        {
            Texture2D texture = new(2, 2, TextureFormat.RGBA32, false) { name = "Companion High Score Animation" };
            if (texture.LoadImage(frame, true)) resultPresentationTextures.Add(texture);
            else Destroy(texture);
        }

        if (resultPresentationTextures.Count == 0)
        {
            SetVisible(presentation, false);
            return;
        }

        presentation.style.backgroundImage = new StyleBackground(resultPresentationTextures[0]);
        SetVisible(presentation, true);
        resultPresentationAnimation = StartCoroutine(AnimateHighScoreProfile(presentation, Mathf.Clamp(fps, 1, 60)));
    }

    private IEnumerator AnimateHighScoreProfile(VisualElement avatar, int fps)
    {
        int frame = 0;
        WaitForSecondsRealtime wait = new(1f / Mathf.Max(1, fps));
        while (avatar != null && resultPresentationTextures.Count > 0 && state == ScreenState.HighScoreCinematic)
        {
            avatar.style.backgroundImage = new StyleBackground(resultPresentationTextures[frame]);
            frame = (frame + 1) % resultPresentationTextures.Count;
            yield return wait;
        }
        resultPresentationAnimation = null;
    }

    private void StopHighScoreProfileVisual()
    {
        if (resultPresentationAnimation != null)
        {
            StopCoroutine(resultPresentationAnimation);
            resultPresentationAnimation = null;
        }
        foreach (Texture2D texture in resultPresentationTextures)
            if (texture != null) Destroy(texture);
        resultPresentationTextures.Clear();
        VisualElement presentation = root?.Q<VisualElement>("highscore-presentation-animation");
        if (presentation != null)
        {
            presentation.style.backgroundImage = StyleKeyword.None;
            SetVisible(presentation, false);
        }
        if (resultAvatarTexture != null)
        {
            Destroy(resultAvatarTexture);
            resultAvatarTexture = null;
        }
        if (resultFeaturedAchievementTexture != null)
        {
            Destroy(resultFeaturedAchievementTexture);
            resultFeaturedAchievementTexture = null;
        }
    }

    private void UpdateHighScoreCelebration(bool confirm, bool back)
    {
        if (back && resultHasRegisteredPlayer)
        {
            StopHighScoreCelebration();
            StopHighScoreProfileVisual();
            companionServer?.LogoutActivePlayer("Back from High Score screen");
            ReturnToResultSelection();
            return;
        }
        float elapsed = Time.unscaledTime - stateEnteredAt;
        bool videoFinished = highScoreCelebrationActive && highScoreCelebrationMode == HighScoreCelebrationMode.Video &&
                             elapsed > 0.25f && highScoreVideoPlayer != null && highScoreVideoPlayer.frame > 0 && !highScoreVideoPlayer.isPlaying;
        if (highScoreCelebrationActive && (elapsed >= Mathf.Max(0.1f, highScoreCelebrationDuration) || videoFinished))
            StopHighScoreCelebration();
        if (confirm && (!highScoreCelebrationActive || allowSkippingHighScoreCelebration))
            FinishHighScoreCelebration();
    }

    private void FinishHighScoreCelebration()
    {
        StopHighScoreCelebration();
        StopHighScoreProfileVisual();
        ShowLeaderboard();
    }

    private void StopHighScoreCelebration()
    {
        if (highScoreVideoPlayer != null && highScoreVideoPlayer.isPlaying) highScoreVideoPlayer.Stop();
        if (highScoreCelebrationActive)
            onHighScoreCelebrationFinished?.Invoke();
        highScoreCelebrationActive = false;
    }

    public void ShowSongSelection() { if (playlistTab) ShowPlaylistSelection(); else if (userTracksTab) ShowUserTrackSelection(); else ShowSingleTrackSelection(); }
    public void ShowSingleTrackSelection() { ShowSelection(false); }
    public void ShowPlaylistSelection() { ShowSelection(true); }
    public void ShowUserTrackSelection() { ShowSelection(false, true); }
    private void ShowTitleScreen()
    {
        if (state == ScreenState.MainMenu && companionServer != null && companionServer.HasActivePlayer)
            companionServer.LogoutActivePlayer("Returning from main menu to starting menu");
        ShowOnly(ScreenState.Title);
    }
    public void ShowMainMenu() { selectedMainItem = Mathf.Clamp(selectedMainItem, 0, mainMenuItems.Length - 1); ShowOnly(ScreenState.MainMenu); DrawMainMenu(); }

    private void ReturnToResultSelection()
    {
        if (resultIsPlaylist) ShowPlaylistSelection();
        else if (resultIsUserTrack) ShowUserTrackSelection();
        else ShowSingleTrackSelection();
    }
}
