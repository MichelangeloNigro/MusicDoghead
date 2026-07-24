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
    private static readonly string[] TitleGameplayObstacleTypes = { "A", "B", "UP", "DOWN", "A_B", "A_UP", "B_DOWN" };

    private void HandleMenuLoopScreenChanged(ScreenState oldState, ScreenState newState)
    {
        if (IsMenuIdleReturnState(newState))
            lastMenuInputAt = Time.unscaledTime;

        if (newState == ScreenState.Title)
        {
            attractModeActive = true;
            ResetTitleAttractSequence();
        }
        else if (oldState == ScreenState.Title)
        {
            attractModeActive = false;
            StopTitleGameplayBackdrop();
        }

        if (newState == ScreenState.MainMenu)
            SelectNextDogTip();
    }

    private void UpdateMenuLoopPresentation()
    {
        if (state != ScreenState.Title && state != ScreenState.MainMenu)
            return;

        UpdateDogTips();
        if (state != ScreenState.Title)
            return;

        UpdateTitleAttractSequence();
        UpdateTitleGameplayBackdrop();
        UpdateTitleAttractAnimation();
    }

    private bool HasMenuInputThisFrame()
    {
        return Input.anyKeyDown ||
               Input.GetMouseButtonDown(0) ||
               Input.GetMouseButtonDown(1) ||
               Input.GetMouseButtonDown(2);
    }

    private bool IsMenuIdleReturnState(ScreenState screenState)
    {
        return screenState is ScreenState.MainMenu or
            ScreenState.Options or
            ScreenState.About or
            ScreenState.HowToPlay or
            ScreenState.SingleSelection or
            ScreenState.PlaylistSelection or
            ScreenState.UserTrackSelection;
    }

    private bool TryHandleMenuIdleReturn()
    {
        if (!enableMenuIdleReturn || !IsMenuIdleReturnState(state))
            return false;
        if (Time.unscaledTime - lastMenuInputAt < Mathf.Max(5f, menuIdleReturnSeconds))
            return false;
        if (userTrackLoadRoutine != null || startChartDelayRoutine != null || playlistTransition != null)
        {
            lastMenuInputAt = Time.unscaledTime;
            return false;
        }
        if (companionServer != null && companionServer.HasActiveUploadOrGeneration)
        {
            lastMenuInputAt = Time.unscaledTime;
            return false;
        }
        if (idleReturnTarget == MenuIdleReturnTarget.MainMenu && state == ScreenState.MainMenu)
            return false;

        StopSongPreviewImmediate();
        if (idleReturnTarget == MenuIdleReturnTarget.MainMenu)
            ShowMainMenu();
        else
            ShowTitleScreen();
        return true;
    }

    private void DrawTitleScreen()
    {
        ApplyTitleAttractPresentation();
    }

    private void ExitAttractModeImmediately()
    {
        attractModeActive = false;
        StopTitleGameplayBackdrop();
        titleAttractPhase = TitleAttractPhase.TitleHold;
        titleAttractPhaseStartedAt = Time.unscaledTime;
        SetTitlePresentationOpacity(1f);
    }

    private void ResetTitleAttractSequence()
    {
        StopTitleGameplayBackdrop();
        titleAttractPhase = TitleAttractPhase.TitleHold;
        titleAttractPhaseStartedAt = Time.unscaledTime;
        SetTitlePresentationOpacity(1f);
    }

    private void UpdateTitleAttractSequence()
    {
        if (!enableAttractCycle || !enableTitleGameplayBackdrop || !attractModeActive)
        {
            if (titleAttractPhase != TitleAttractPhase.TitleHold || titleGameplayBackdropActive)
                ResetTitleAttractSequence();
            return;
        }

        float elapsed = Time.unscaledTime - titleAttractPhaseStartedAt;
        float fadeSeconds = Mathf.Max(0.1f, titleGameplayFadeSeconds);
        switch (titleAttractPhase)
        {
            case TitleAttractPhase.TitleHold:
                SetTitlePresentationOpacity(1f);
                if (elapsed >= Mathf.Max(2f, attractCycleSeconds))
                    BeginTitleAttractPhase(TitleAttractPhase.FadeToGameplay);
                break;

            case TitleAttractPhase.FadeToGameplay:
            {
                float t = Mathf.Clamp01(elapsed / fadeSeconds);
                SetTitlePresentationOpacity(1f - t);
                SetTitleGameplayMusicVolume(titleGameplayTargetVolume * t);
                if (t >= 1f)
                    BeginTitleAttractPhase(TitleAttractPhase.GameplayHold);
                break;
            }

            case TitleAttractPhase.GameplayHold:
                SetTitlePresentationOpacity(0f);
                SetTitleGameplayMusicVolume(titleGameplayTargetVolume);
                if (elapsed >= Mathf.Max(1f, titleGameplayDurationSeconds))
                    BeginTitleAttractPhase(TitleAttractPhase.FadeToTitle);
                break;

            case TitleAttractPhase.FadeToTitle:
            {
                float t = Mathf.Clamp01(elapsed / fadeSeconds);
                SetTitlePresentationOpacity(t);
                SetTitleGameplayMusicVolume(titleGameplayTargetVolume * (1f - t));
                if (t >= 1f)
                    BeginTitleAttractPhase(TitleAttractPhase.TitleHold);
                break;
            }
        }
    }

    private void BeginTitleAttractPhase(TitleAttractPhase phase)
    {
        titleAttractPhase = phase;
        titleAttractPhaseStartedAt = Time.unscaledTime;

        switch (phase)
        {
            case TitleAttractPhase.TitleHold:
                StopTitleGameplayBackdrop();
                SetTitlePresentationOpacity(1f);
                return;
            case TitleAttractPhase.FadeToGameplay:
                StartTitleGameplayBackdrop();
                SetTitlePresentationOpacity(1f);
                SetTitleGameplayMusicVolume(0f);
                return;
            case TitleAttractPhase.GameplayHold:
                SetTitlePresentationOpacity(0f);
                SetTitleGameplayMusicVolume(titleGameplayTargetVolume);
                return;
            case TitleAttractPhase.FadeToTitle:
                SetTitlePresentationOpacity(0f);
                return;
        }
    }

    private void ApplyTitleAttractPresentation()
    {
        float fadeSeconds = Mathf.Max(0.1f, titleGameplayFadeSeconds);
        float elapsed = Time.unscaledTime - titleAttractPhaseStartedAt;
        float opacity = titleAttractPhase switch
        {
            TitleAttractPhase.FadeToGameplay => 1f - Mathf.Clamp01(elapsed / fadeSeconds),
            TitleAttractPhase.GameplayHold => 0f,
            TitleAttractPhase.FadeToTitle => Mathf.Clamp01(elapsed / fadeSeconds),
            _ => 1f
        };
        SetTitlePresentationOpacity(opacity);
    }

    private void SetTitlePresentationOpacity(float opacity)
    {
        VisualElement presentation = root?.Q<VisualElement>("title-presentation");
        if (presentation != null)
            presentation.style.opacity = Mathf.Clamp01(opacity);
    }

    private void SetTitleGameplayMusicVolume(float volume)
    {
        if (titleGameplayBackdropActive && previewAudioSource != null)
            previewAudioSource.volume = Mathf.Clamp01(volume);
    }

    private void UpdateTitleAttractAnimation()
    {
        if (root == null || state != ScreenState.Title)
            return;

        float pulse = 0.72f + 0.28f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3.25f));
        VisualElement prompt = root.Q<VisualElement>("title-prompt");
        if (prompt != null)
            prompt.style.opacity = pulse;

    }

    private void UpdateDogTips()
    {
        if (!HasConfiguredDogTips())
        {
            currentDogTipIndex = -1;
            ApplyCurrentDogTip();
            return;
        }

        EnsureDogTipSelected();
        if (Time.unscaledTime >= nextDogTipChangeAt)
        {
            SelectNextDogTip();
            ApplyCurrentDogTip();
        }

        float opacity = GetDogTipOpacity();
        SetOpacity(root != null ? root.Q<VisualElement>("main-dog-tip-panel") : null, opacity);
    }

    private void StartTitleGameplayBackdrop()
    {
        if (!enableTitleGameplayBackdrop || titleGameplayBackdropActive)
            return;

        titleGameplayBackdropActive = true;
        nextTitleGameplaySpawnAt = Time.unscaledTime + 0.1f;
        PlayRandomTitleGameplaySong();
    }

    private void UpdateTitleGameplayBackdrop()
    {
        if (!enableTitleGameplayBackdrop || !titleGameplayBackdropActive || gameController == null)
            return;

        float now = Time.unscaledTime;
        if (now >= nextTitleGameplaySpawnAt)
        {
            SpawnTitleGameplayObstacle(now);
            nextTitleGameplaySpawnAt = now +
                Mathf.Max(0.25f, titleGameplaySpawnInterval * UnityEngine.Random.Range(0.7f, 1.25f));
        }

        for (int i = titleGameplayObstacles.Count - 1; i >= 0; i--)
        {
            TitleGameplayObstacle item = titleGameplayObstacles[i];
            if (item?.obstacle == null)
            {
                titleGameplayObstacles.RemoveAt(i);
                continue;
            }

            float elapsed = now - item.spawnedAt;
            item.obstacle.UpdatePosition(elapsed);
            if (elapsed < item.travelSeconds + 0.12f)
                continue;

            Destroy(item.obstacle.gameObject);
            titleGameplayObstacles.RemoveAt(i);
        }
    }

    private void PlayRandomTitleGameplaySong()
    {
        if (chartLibrary?.entries == null)
            return;

        List<RhythmChartLibraryEntry> candidates = chartLibrary.entries
            .Where(entry => entry?.song != null)
            .GroupBy(entry => entry.song)
            .Select(group => group.First())
            .ToList();
        if (candidates.Count == 0)
            return;

        RhythmChartLibraryEntry selected = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        AudioClip clip = selected.song;
        if (clip == null || clip.length <= 0.05f)
            return;

        EnsurePreviewAudioSource();
        RhythmTrackMetadata metadata = selected.metadata;
        float normalized = metadata != null && metadata.previewStartNormalized >= 0f && metadata.previewStartNormalized <= 1f
            ? metadata.previewStartNormalized
            : Mathf.Clamp01(previewStartNormalized);
        float start = metadata != null && metadata.previewStartSeconds >= 0f
            ? metadata.previewStartSeconds
            : clip.length * normalized;
        float demoDuration = Mathf.Max(1f, titleGameplayDurationSeconds) +
            Mathf.Max(0.1f, titleGameplayFadeSeconds) * 2f;
        if (clip.length - start < demoDuration)
            start = Mathf.Max(0f, clip.length - demoDuration - 0.05f);

        titleGameplayTargetVolume = Mathf.Clamp01(previewVolume);
        previewAudioSource.Stop();
        previewAudioSource.clip = clip;
        previewAudioSource.time = Mathf.Clamp(start, 0f, Mathf.Max(0f, clip.length - 0.05f));
        previewAudioSource.volume = 0f;
        previewAudioSource.loop = false;
        previewAudioSource.Play();
    }

    private void SpawnTitleGameplayObstacle(float now)
    {
        if (gameController.prefabSet == null || gameController.spawnPoint == null || gameController.hitPoint == null)
            return;

        string type = TitleGameplayObstacleTypes[UnityEngine.Random.Range(0, TitleGameplayObstacleTypes.Length)];
        GameObject prefab = gameController.prefabSet.GetPrefab(type);
        if (prefab == null)
            return;

        float travel = Mathf.Max(0.5f, titleGameplayTravelSeconds);
        Vector3 spawn = gameController.spawnPoint.position;
        Vector3 hit = gameController.hitPoint.position;
        GameObject instance = Instantiate(prefab, spawn, Quaternion.identity, gameController.obstacleParent);
        RhythmObstacle obstacle = instance.GetComponent<RhythmObstacle>() ?? instance.AddComponent<RhythmObstacle>();
        obstacle.Initialize(new RhythmEvent
        {
            time = travel,
            type = type,
            intensity = 1f,
            travelTime = travel,
            rotateOnApproach = UnityEngine.Random.value > 0.65f,
            spawnRotationDegrees = UnityEngine.Random.Range(-35f, 35f)
        }, spawn, hit, travel);
        obstacle.SetRuntimeDebugLabelVisible(false);
        titleGameplayObstacles.Add(new TitleGameplayObstacle
        {
            obstacle = obstacle,
            spawnedAt = now,
            travelSeconds = travel
        });
    }

    private void StopTitleGameplayBackdrop()
    {
        if (titleGameplayBackdropActive && previewAudioSource != null)
        {
            previewAudioSource.Stop();
            previewAudioSource.volume = 0f;
            previewAudioSource.clip = null;
        }
        titleGameplayBackdropActive = false;
        titleGameplayTargetVolume = 0f;

        for (int i = titleGameplayObstacles.Count - 1; i >= 0; i--)
        {
            RhythmObstacle obstacle = titleGameplayObstacles[i]?.obstacle;
            if (obstacle != null)
            {
                obstacle.gameObject.SetActive(false);
                Destroy(obstacle.gameObject);
            }
        }
        titleGameplayObstacles.Clear();
    }

    private void EnsureDogTipSelected()
    {
        if (currentDogTipIndex < 0 || dogTips == null || currentDogTipIndex >= dogTips.Count ||
            dogTips[currentDogTipIndex] == null || string.IsNullOrWhiteSpace(dogTips[currentDogTipIndex].text))
        {
            SelectNextDogTip();
        }
    }

    private bool HasConfiguredDogTips()
    {
        return enableDogTips && dogTips != null && dogTips.Any(tip => tip != null && !string.IsNullOrWhiteSpace(tip.text));
    }

    private void SelectNextDogTip()
    {
        if (!HasConfiguredDogTips())
        {
            currentDogTipIndex = -1;
            return;
        }

        List<int> valid = Enumerable.Range(0, dogTips.Count)
            .Where(i => dogTips[i] != null && !string.IsNullOrWhiteSpace(dogTips[i].text))
            .ToList();
        float now = Time.unscaledTime;
        List<int> candidates = valid.Where(i =>
            (valid.Count == 1 || i != currentDogTipIndex) &&
            (!dogTipLastShownAt.TryGetValue(i, out float lastShown) ||
             now - lastShown >= Mathf.Max(0f, dogTips[i].minSecondsBetweenRepeats))).ToList();

        if (candidates.Count == 0)
            candidates = valid.Where(i => valid.Count == 1 || i != currentDogTipIndex).ToList();
        if (candidates.Count == 0)
            candidates = valid;

        int selected;
        if (dogTipRandomize)
        {
            float totalWeight = candidates.Sum(i => Mathf.Max(0f, dogTips[i].weight));
            if (totalWeight <= 0f)
            {
                selected = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            }
            else
            {
                float choice = UnityEngine.Random.value * totalWeight;
                selected = candidates[candidates.Count - 1];
                foreach (int candidate in candidates)
                {
                    choice -= Mathf.Max(0f, dogTips[candidate].weight);
                    if (choice <= 0f)
                    {
                        selected = candidate;
                        break;
                    }
                }
            }
        }
        else
        {
            selected = candidates
                .OrderBy(i => Mod(i - sequentialDogTipCursor - 1, dogTips.Count))
                .First();
            sequentialDogTipCursor = selected;
        }

        currentDogTipIndex = selected;
        currentDogTipShownAt = now;
        nextDogTipChangeAt = now + Mathf.Max(1f, dogTipChangeSeconds);
        dogTipLastShownAt[selected] = now;
    }

    private float GetDogTipOpacity()
    {
        if (currentDogTipIndex < 0)
            return 0f;
        float duration = Mathf.Max(1f, dogTipChangeSeconds);
        float fade = Mathf.Min(Mathf.Max(0f, dogTipFadeSeconds), duration * 0.45f);
        if (fade <= 0f)
            return 1f;
        float elapsed = Time.unscaledTime - currentDogTipShownAt;
        float fadeIn = Mathf.Clamp01(elapsed / fade);
        float fadeOut = Mathf.Clamp01((duration - elapsed) / fade);
        return Mathf.Min(fadeIn, fadeOut);
    }

    private void ApplyCurrentDogTip()
    {
        bool visible = HasConfiguredDogTips() && currentDogTipIndex >= 0 && currentDogTipIndex < dogTips.Count;
        DogTip tip = visible ? dogTips[currentDogTipIndex] : null;
        string category = tip == null || string.IsNullOrWhiteSpace(tip.category)
            ? "DOG TIP"
            : "DOG TIP  •  " + tip.category.Trim().ToUpperInvariant();
        string text = tip?.text?.Trim() ?? string.Empty;

        SetVisible(root != null ? root.Q<VisualElement>("main-dog-tip-panel") : null, visible && state == ScreenState.MainMenu);
        SetText("main-dog-tip-category", category);
        SetText("main-dog-tip-text", text);
    }

    private static void SetOpacity(VisualElement element, float opacity)
    {
        if (element != null)
            element.style.opacity = Mathf.Clamp01(opacity);
    }

    private void ShowSelection(bool playlistMode, bool userMode = false)
    {
        RefreshSongCatalog();
        if (userMode)
            RefreshUserTracks();
        playlistTab = playlistMode;
        userTracksTab = userMode;
        selectedSong = Mathf.Clamp(selectedSong, 0, Mathf.Max(0, songNames.Count - 1));
        selectedPlaylist = Mathf.Clamp(selectedPlaylist, 0, Mathf.Max(0, GetPlaylists().Count - 1));
        selectedUserTrack = Mathf.Clamp(selectedUserTrack, 0, Mathf.Max(0, userTracks.Count - 1));
        RefreshDifficultyEntriesForCurrentSelection(GetSelectedDifficultyName());
        ShowOnly(playlistMode ? ScreenState.PlaylistSelection : userMode ? ScreenState.UserTrackSelection : ScreenState.SingleSelection);
        DrawSongSelection();
        RequestSelectedSongPreview();
    }

    private void HandleMainMenu(bool up, bool down, bool confirm, bool back)
    {
        if (back && companionServer != null && companionServer.HasActivePlayer)
        {
            companionServer.LogoutActivePlayer("Back from main menu");
            DrawCompanionJoinPanel();
            return;
        }
        if (back) return;
        if (up || down) { selectedMainItem = Mod(selectedMainItem + (down ? 1 : -1), mainMenuItems.Length); DrawMainMenu(); Cycle("main-wheel-active"); }
        if (!confirm) return;

        ScreenState targetState = ScreenState.Hidden;
        switch (selectedMainItem)
        {
            case 0: targetState = ScreenState.SingleSelection; break;
            case 1: targetState = ScreenState.PlaylistSelection; break;
            case 2: targetState = ScreenState.UserTrackSelection; break;
            case 3: targetState = ScreenState.Options; break;
            case 4: targetState = ScreenState.About; break;
            case 5: targetState = ScreenState.HowToPlay; break;
            case 6: targetState = ScreenState.Hidden; break;
        }

        NavigateWithSubmit("main-wheel-active", targetState, () =>
        {
            switch (selectedMainItem)
            {
                case 0: ShowSingleTrackSelection(); break;
                case 1: ShowPlaylistSelection(); break;
                case 2: ShowUserTrackSelection(); break;
                case 3: ShowOptionsMenu(); break;
                case 4: ShowAbout(); break;
                case 5: ShowHowToPlay(); break;
                case 6: ExitGame(); break;
            }
        });
    }

    private void DrawMainMenu()
    {
        DrawWheel("main-wheel", mainMenuItems, selectedMainItem, null);
        for (int i = 0; i < mainMenuItems.Length; i++)
            SetVisible(root != null ? root.Q<VisualElement>("main-menu-description-" + (i + 1)) : null, i == selectedMainItem);
        SetText("main-menu-description", mainMenuDescriptions[Mathf.Clamp(selectedMainItem, 0, mainMenuDescriptions.Length - 1)]);
        SetText("main-menu-prompt", "UP / DOWN: CHOOSE    " + GetKeyDisplayName(GetConfirmKey()) + ": ENTER");
        DrawCompanionJoinPanel();
        EnsureDogTipSelected();
        ApplyCurrentDogTip();
    }

    private void DrawCompanionJoinPanel()
    {
        if (root == null) return;
        VisualElement qr = root.Q<VisualElement>("companion-qr-image");
        string url = companionServer != null ? companionServer.CompanionUrl : string.Empty;
        Texture2D texture = companionServer != null ? companionServer.GetJoinQrTexture() : null;
        if (texture != null && !ReferenceEquals(lastCompanionQrTexture, null) && !ReferenceEquals(texture, lastCompanionQrTexture))
            companionQrRefreshedNoticeUntil = Time.unscaledTime + 6f;
        lastCompanionQrTexture = texture;
        if (qr != null)
        {
            qr.style.backgroundImage = texture != null ? new StyleBackground(texture) : StyleKeyword.None;
            qr.style.display = texture != null ? DisplayStyle.Flex : DisplayStyle.None;
        }
        string activeUsername = companionServer != null ? companionServer.GetActivePlayerUsername() : string.Empty;
        bool hasActivePlayer = !string.IsNullOrEmpty(activeUsername);
        VisualElement joinPanel = root.Q<VisualElement>("companion-join-panel");
        VisualElement joinTitle = root.Q<VisualElement>("companion-join-title");
        VisualElement qrStatus = root.Q<VisualElement>("companion-qr-status");
        VisualElement joinUrl = root.Q<VisualElement>("companion-join-url");
        joinPanel?.EnableInClassList("has-active-player", hasActivePlayer);
        SetVisible(joinTitle, !hasActivePlayer);
        SetVisible(qr, !hasActivePlayer && texture != null);
        SetVisible(qrStatus, !hasActivePlayer);
        SetVisible(joinUrl, !hasActivePlayer);
        VisualElement playerCard = root.Q<VisualElement>("companion-player-card");
        VisualElement playerAvatar = root.Q<VisualElement>("companion-player-avatar");
        Label avatarFallback = root.Q<Label>("companion-player-avatar-fallback");
        VisualElement featuredAchievement = root.Q<VisualElement>("companion-player-featured-achievement");
        if (companionMenuAvatarTexture != null)
        {
            Destroy(companionMenuAvatarTexture);
            companionMenuAvatarTexture = null;
        }
        bool avatarShown = false;
        if (playerAvatar != null && !string.IsNullOrEmpty(activeUsername) && companionServer != null &&
            companionServer.TryGetActivePlayerAvatarPng(out byte[] avatarBytes) && avatarBytes.Length > 0)
        {
            Texture2D avatarTexture = new(2, 2, TextureFormat.RGBA32, false) { name = "Companion Menu Avatar" };
            if (avatarTexture.LoadImage(avatarBytes, true))
            {
                companionMenuAvatarTexture = avatarTexture;
                playerAvatar.style.backgroundImage = new StyleBackground(avatarTexture);
                avatarShown = true;
            }
            else Destroy(avatarTexture);
        }
        if (playerAvatar != null && !avatarShown)
            playerAvatar.style.backgroundImage = StyleKeyword.None;
        SetVisible(avatarFallback, hasActivePlayer && !avatarShown);
        if (avatarFallback != null)
            avatarFallback.text = hasActivePlayer ? activeUsername.Substring(0, 1).ToUpperInvariant() : "?";

        if (companionMenuFeaturedAchievementTexture != null)
        {
            Destroy(companionMenuFeaturedAchievementTexture);
            companionMenuFeaturedAchievementTexture = null;
        }
        string selectedTitle = string.Empty;
        byte[] featuredIconBytes = Array.Empty<byte>();
        if (hasActivePlayer && companionServer != null)
            companionServer.TryGetActivePlayerProfilePresentation(out selectedTitle, out featuredIconBytes);
        bool featuredShown = false;
        if (featuredAchievement != null && featuredIconBytes.Length > 0)
        {
            Texture2D featuredTexture = new(2, 2, TextureFormat.RGBA32, false) { name = "Companion Menu Featured Achievement" };
            if (featuredTexture.LoadImage(featuredIconBytes, true))
            {
                companionMenuFeaturedAchievementTexture = featuredTexture;
                featuredAchievement.style.backgroundImage = new StyleBackground(featuredTexture);
                featuredShown = true;
            }
            else Destroy(featuredTexture);
        }
        if (featuredAchievement != null && !featuredShown)
            featuredAchievement.style.backgroundImage = StyleKeyword.None;
        SetVisible(featuredAchievement, featuredShown);
        SetVisible(playerCard, hasActivePlayer);
        SetText("companion-player-status", hasActivePlayer ? activeUsername : string.Empty);
        SetText("companion-player-title", selectedTitle);
        SetVisible(root.Q<Label>("companion-player-title"), !string.IsNullOrWhiteSpace(selectedTitle));
        SetText("companion-join-title", "SCAN TO CHANGE PLAYER");
        SetText("companion-change-player-note", hasActivePlayer ? "PRESS BACK TO DISCONNECT" : string.Empty);
        SetText("companion-qr-status", texture == null
            ? "QR UNAVAILABLE"
            : Time.unscaledTime < companionQrRefreshedNoticeUntil
                ? "QR REFRESHED"
                : string.Empty);
        SetText("companion-join-url", string.IsNullOrWhiteSpace(url) ? "PHONE COMPANION OFFLINE" : "SAME WI-FI NETWORK REQUIRED");
    }

    private void ShowOptionsMenu() { selectedOptionsItem = Mathf.Clamp(selectedOptionsItem, 0, optionsItems.Length - 1); ShowOnly(ScreenState.Options); SetText("options-status", string.Empty); DrawOptionsMenu(); }

    private void HandleOptionsMenu(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (back) { NavigateWithBack("options-wheel-back", ScreenState.MainMenu, ShowMainMenu); return; }
        if (up || down) { selectedOptionsItem = Mod(selectedOptionsItem + (down ? 1 : -1), optionsItems.Length); SetText("options-status", string.Empty); DrawOptionsMenu(); Cycle("options-wheel-active"); }
        if (selectedOptionsItem == 0 && (left || right)) { SetMasterVolume(AudioListener.volume + (right ? 0.05f : -0.05f)); DrawOptionsMenu(); Cycle("options-volume-dial"); }
        if (!confirm) return;
        Submit("options-wheel-active");
        if (selectedOptionsItem == 1) RestoreLeaderboards();
    }

    private void DrawOptionsMenu()
    {
        DrawWheel("options-wheel", optionsItems, selectedOptionsItem, "BACK");
        int percent = Mathf.RoundToInt(AudioListener.volume * 100f);
        SetText("options-volume-percent", percent + "%");
        if (optionsVolumeFill != null) optionsVolumeFill.style.height = Length.Percent(Mathf.Max(5f, percent));
        SetText("options-prompt", "UP / DOWN: CHOOSE    LEFT / RIGHT: VOLUME    " + GetKeyDisplayName(GetConfirmKey()) + ": APPLY    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
    }

    private void DrawWheel(string prefix, IReadOnlyList<string> items, int active, string backText)
    {
        if (items == null || items.Count == 0) { SetText(prefix + "-active", "NO ITEMS"); SetText(prefix + "-previous", string.Empty); SetText(prefix + "-next", string.Empty); }
        else
        {
            int safe = Mod(active, items.Count);
            SetText(prefix + "-active", items[safe]);
            SetText(prefix + "-previous", items[Mod(safe - 1, items.Count)]);
            SetText(prefix + "-next", items[Mod(safe + 1, items.Count)]);
        }
        bool hasBack = !string.IsNullOrWhiteSpace(backText);
        SetVisible(root != null ? root.Q<VisualElement>(prefix + "-back") : null, hasBack);
        SetVisible(root != null ? root.Q<VisualElement>(prefix.Replace("-wheel", "") + "-connector-back") : null, hasBack);
        if (hasBack) SetText(prefix + "-back", backText);
        uiAnimator?.PulseElementByName(prefix + "-active");
    }

    private string SelectionPrefix { get { return playlistTab ? "playlist" : userTracksTab ? "user" : "single"; } }
    private string SelectionElement(string suffix) { return SelectionPrefix + "-" + suffix; }
}
