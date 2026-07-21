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
    }

    private void HandleMainMenu(bool up, bool down, bool confirm)
    {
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
        if (qr != null)
        {
            qr.style.backgroundImage = texture != null ? new StyleBackground(texture) : StyleKeyword.None;
            qr.style.display = texture != null ? DisplayStyle.Flex : DisplayStyle.None;
        }
        string activeUsername = companionServer != null ? companionServer.GetActivePlayerUsername() : string.Empty;
        VisualElement playerAvatar = root.Q<VisualElement>("companion-player-avatar");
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
                playerAvatar.style.display = DisplayStyle.Flex;
                avatarShown = true;
            }
            else Destroy(avatarTexture);
        }
        if (playerAvatar != null && !avatarShown)
        {
            playerAvatar.style.backgroundImage = StyleKeyword.None;
            playerAvatar.style.display = DisplayStyle.None;
        }
        SetText("companion-player-status", string.IsNullOrEmpty(activeUsername) ? "NO PHONE PLAYER" : "PLAYER: " + activeUsername);
        SetText("companion-join-title", string.IsNullOrEmpty(activeUsername) ? "SCAN TO JOIN" : "SCAN TO CHANGE PLAYER");
        SetText("companion-join-url", string.IsNullOrWhiteSpace(url) ? "PHONE COMPANION OFFLINE" : url);
    }

    private void ShowOptionsMenu() { selectedOptionsItem = Mathf.Clamp(selectedOptionsItem, 0, optionsItems.Length - 1); ShowOnly(ScreenState.Options); SetText("options-status", string.Empty); DrawOptionsMenu(); }

    private void HandleOptionsMenu(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (back) { NavigateWithBack("options-wheel-back", ScreenState.MainMenu, ShowMainMenu); return; }
        if (up || down) { selectedOptionsItem = Mod(selectedOptionsItem + (down ? 1 : -1), optionsItems.Length); SetText("options-status", string.Empty); DrawOptionsMenu(); Cycle("options-wheel-active"); }
        if (selectedOptionsItem == 0 && (left || right)) { SetMasterVolume(AudioListener.volume + (right ? 0.05f : -0.05f)); DrawOptionsMenu(); Cycle("options-volume-dial"); }
        if (!confirm) return;
        Submit("options-wheel-active");
        if (selectedOptionsItem == 1) { RestoreLeaderboards(); SetText("options-status", "LEADERBOARDS RESTORED"); }
    }

    private void DrawOptionsMenu()
    {
        DrawWheel("options-wheel", optionsItems, selectedOptionsItem, "BACK");
        int percent = Mathf.RoundToInt(AudioListener.volume * 100f);
        SetText("options-volume-percent", percent + "%");
        if (optionsVolumeFill != null) optionsVolumeFill.style.height = Length.Percent(Mathf.Max(5f, percent));
        SetText("options-prompt", "UP / DOWN: CHOOSE    LEFT / RIGHT: VOLUME    " + GetKeyDisplayName(GetConfirmKey()) + ": APPLY    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
    }

    private void ShowAbout()
    {
        ShowOnly(ScreenState.About);
        SetText("about-companion-url", string.IsNullOrWhiteSpace(GetCompanionUrl())
            ? "PHONE COMPANION: OFFLINE"
            : "PHONE COMPANION\n" + GetCompanionUrl());
        SetText("about-prompt", GetKeyDisplayName(GetConfirmKey()) + " / " + GetKeyDisplayName(GetBackKey()) + ": BACK");
    }
    private void ShowHowToPlay() { ShowOnly(ScreenState.HowToPlay); DrawHowToPlay(); }

    private void DrawHowToPlay()
    {
        if (howToObstacleList == null) return;
        string a = GetKeyDisplayName(GetConfirmKey()), b = GetKeyDisplayName(GetBackKey()), up = GetKeyDisplayName(GetUpKey()), down = GetKeyDisplayName(GetDownKey());
        string[] rows = { "OBSTACLE A                 " + a, "OBSTACLE B                 " + b, "OBSTACLE UP                " + up, "OBSTACLE DOWN              " + down, "OBSTACLE A + B             " + a + " + " + b, "OBSTACLE A + UP            " + a + " + " + up, "OBSTACLE A + DOWN          " + a + " + " + down, "OBSTACLE B + UP            " + b + " + " + up, "OBSTACLE B + DOWN          " + b + " + " + down };
        bool usedStaticRows = false;
        for (int i = 0; i < rows.Length; i++)
        {
            Label label = root != null ? root.Q<Label>("howto-row-" + (i + 1)) : null;
            if (label == null) continue;
            usedStaticRows = true;
            label.text = rows[i];
            SetVisible(label, true);
        }
        if (!usedStaticRows)
        {
            howToObstacleList.Clear();
            foreach (string row in rows) howToObstacleList.Add(LabelWithClass(row, "howto-row"));
        }
        SetText("howto-prompt", a + " / " + b + ": BACK");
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
