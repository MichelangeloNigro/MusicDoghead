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
