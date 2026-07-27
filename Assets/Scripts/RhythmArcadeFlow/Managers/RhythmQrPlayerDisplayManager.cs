using System;
using UnityEngine;
using UnityEngine.UIElements;

[DisallowMultipleComponent]
public sealed class RhythmQrPlayerDisplayManager : MonoBehaviour
{
    [Header("QR Display")]
    [Tooltip("Companion server that supplies the local join URL and QR texture. Flow supplies its server when this is empty.")]
    [SerializeField] private CompanionServerManager companionServer;
    [Tooltip("Heading shown above the QR/change-player area.")]
    [SerializeField] private string joinTitle = "SCAN TO CHANGE PLAYER";
    [Tooltip("Status shown when a QR texture is unavailable.")]
    [SerializeField] private string unavailableText = "QR UNAVAILABLE";

    [Header("Active Player Card")]
    [Tooltip("Instruction shown when a phone player is currently connected.")]
    [SerializeField] private string disconnectInstruction = "PRESS BACK TO DISCONNECT";
    [Tooltip("Status shown while the companion server is offline.")]
    [SerializeField] private string offlineText = "PHONE COMPANION OFFLINE";
    [Tooltip("Network instruction shown while the companion server is available.")]
    [SerializeField] private string networkInstruction = "SAME WI-FI NETWORK REQUIRED";

    [Header("Avatar / Title / Featured Achievement")]
    [Tooltip("Display the active player's uploaded avatar when one is available.")]
    [SerializeField] private bool showAvatar = true;
    [Tooltip("Display the active player's selected title.")]
    [SerializeField] private bool showSelectedTitle = true;
    [Tooltip("Display the active player's existing featured achievement icon. This does not create a badge system.")]
    [SerializeField] private bool showFeaturedAchievement = true;

    [Header("Toast / Confirmation")]
    [Tooltip("Seconds to show QR REFRESHED after the join token changes.")]
    [SerializeField, Min(0f)] private float refreshedNoticeSeconds = 6f;
    [SerializeField] private string refreshedText = "QR REFRESHED";

    [Header("Safety")]
    [Tooltip("Release runtime avatar and achievement textures when the bound page changes.")]
    [SerializeField] private bool releaseTexturesOnRebind = true;

    private VisualElement root;
    private Texture2D lastQrTexture;
    private float refreshedNoticeUntil;
    private Texture2D avatarTexture;
    private Texture2D featuredAchievementTexture;

    public void Bind(VisualElement documentRoot, CompanionServerManager server)
    {
        if (releaseTexturesOnRebind && root != null && root != documentRoot)
            ReleasePresentationTextures();
        root = documentRoot;
        if (companionServer == null)
            companionServer = server;
    }

    public void Refresh()
    {
        if (root == null)
            return;

        VisualElement qr = root.Q<VisualElement>("companion-qr-image");
        string url = companionServer != null ? companionServer.CompanionUrl : string.Empty;
        Texture2D texture = companionServer != null ? companionServer.GetJoinQrTexture() : null;
        if (texture != null && lastQrTexture != null && texture != lastQrTexture)
            refreshedNoticeUntil = Time.unscaledTime + Mathf.Max(0f, refreshedNoticeSeconds);
        lastQrTexture = texture;
        if (qr != null)
        {
            qr.style.backgroundImage = texture != null ? new StyleBackground(texture) : StyleKeyword.None;
            qr.style.display = texture != null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        string activeUsername = companionServer != null
            ? companionServer.GetActivePlayerUsername()
            : string.Empty;
        bool hasActivePlayer = !string.IsNullOrEmpty(activeUsername);
        VisualElement joinPanel = root.Q<VisualElement>("companion-join-panel");
        VisualElement titleElement = root.Q<VisualElement>("companion-join-title");
        VisualElement qrStatus = root.Q<VisualElement>("companion-qr-status");
        VisualElement joinUrl = root.Q<VisualElement>("companion-join-url");
        joinPanel?.EnableInClassList("has-active-player", hasActivePlayer);
        SetVisible(titleElement, !hasActivePlayer);
        SetVisible(qr, !hasActivePlayer && texture != null);
        SetVisible(qrStatus, !hasActivePlayer);
        SetVisible(joinUrl, !hasActivePlayer);

        VisualElement playerCard = root.Q<VisualElement>("companion-player-card");
        VisualElement playerAvatar = root.Q<VisualElement>("companion-player-avatar");
        Label avatarFallback = root.Q<Label>("companion-player-avatar-fallback");
        VisualElement featuredAchievement = root.Q<VisualElement>("companion-player-featured-achievement");

        ReleasePresentationTextures();
        bool avatarShown = false;
        if (showAvatar && playerAvatar != null && hasActivePlayer && companionServer != null &&
            companionServer.TryGetActivePlayerAvatarPng(out byte[] avatarBytes) && avatarBytes.Length > 0)
        {
            Texture2D textureAsset = new(2, 2, TextureFormat.RGBA32, false)
            {
                name = "Companion Menu Avatar"
            };
            if (textureAsset.LoadImage(avatarBytes, true))
            {
                avatarTexture = textureAsset;
                playerAvatar.style.backgroundImage = new StyleBackground(textureAsset);
                avatarShown = true;
            }
            else Destroy(textureAsset);
        }
        if (playerAvatar != null && !avatarShown)
            playerAvatar.style.backgroundImage = StyleKeyword.None;
        SetVisible(avatarFallback, hasActivePlayer && !avatarShown);
        if (avatarFallback != null)
            avatarFallback.text = hasActivePlayer
                ? activeUsername.Substring(0, 1).ToUpperInvariant()
                : "?";

        string selectedTitle = string.Empty;
        byte[] featuredIconBytes = Array.Empty<byte>();
        if (hasActivePlayer && companionServer != null)
            companionServer.TryGetActivePlayerProfilePresentation(
                out selectedTitle, out featuredIconBytes);

        bool featuredShown = false;
        if (showFeaturedAchievement && featuredAchievement != null && featuredIconBytes.Length > 0)
        {
            Texture2D textureAsset = new(2, 2, TextureFormat.RGBA32, false)
            {
                name = "Companion Menu Featured Achievement"
            };
            if (textureAsset.LoadImage(featuredIconBytes, true))
            {
                featuredAchievementTexture = textureAsset;
                featuredAchievement.style.backgroundImage = new StyleBackground(textureAsset);
                featuredShown = true;
            }
            else Destroy(textureAsset);
        }
        if (featuredAchievement != null && !featuredShown)
            featuredAchievement.style.backgroundImage = StyleKeyword.None;

        SetVisible(featuredAchievement, featuredShown);
        SetVisible(playerCard, hasActivePlayer);
        SetText("companion-player-status", hasActivePlayer ? activeUsername : string.Empty);
        SetText("companion-player-title", showSelectedTitle ? selectedTitle : string.Empty);
        SetVisible(root.Q<Label>("companion-player-title"),
            showSelectedTitle && !string.IsNullOrWhiteSpace(selectedTitle));
        SetText("companion-join-title", joinTitle);
        SetText("companion-change-player-note",
            hasActivePlayer ? disconnectInstruction : string.Empty);
        SetText("companion-qr-status", texture == null
            ? unavailableText
            : Time.unscaledTime < refreshedNoticeUntil ? refreshedText : string.Empty);
        SetText("companion-join-url",
            string.IsNullOrWhiteSpace(url) ? offlineText : networkInstruction);
    }

    private void OnDestroy()
    {
        ReleasePresentationTextures();
    }

    private void ReleasePresentationTextures()
    {
        if (avatarTexture != null)
        {
            Destroy(avatarTexture);
            avatarTexture = null;
        }
        if (featuredAchievementTexture != null)
        {
            Destroy(featuredAchievementTexture);
            featuredAchievementTexture = null;
        }
    }

    private void SetText(string name, string value)
    {
        Label label = root?.Q<Label>(name);
        if (label != null)
            label.text = value ?? string.Empty;
    }

    private static void SetVisible(VisualElement element, bool visible)
    {
        if (element != null)
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
