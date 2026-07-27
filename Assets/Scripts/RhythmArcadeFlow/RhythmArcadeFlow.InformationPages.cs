using System;
using UnityEngine;

[Serializable]
public sealed class HowToPlaySection
{
    [Tooltip("Stable internal name for this topic (for example: basics).")]
    public string id;
    public string title;
    [TextArea(5, 16)] public string bodyText;
    [Tooltip("Optional icon shown beside the topic title.")]
    public Sprite icon;
    [Tooltip("Lower values appear first. Entries with the same value keep their Inspector order.")]
    public int sortOrder;
}

[Serializable]
public sealed class ChangelogEntry
{
    public string versionLabel;
    public string dateText;
    public string title;
    [TextArea(5, 16)] public string bodyText;
    [Tooltip("Lower values appear first. Use 0 for the newest entry, then 10, 20, and so on.")]
    public int sortOrder;
}

public partial class RhythmArcadeFlow
{
    private void CacheInformationPageElements()
    {
        if (menuContent == null)
            return;
        menuContent.BindRoot(root);
        menuContent.SetControlNames(
            GetKeyDisplayName(GetConfirmKey()),
            GetKeyDisplayName(GetBackKey()),
            GetKeyDisplayName(GetUpKey()),
            GetKeyDisplayName(GetDownKey()));
    }

    private void ShowHowToPlay()
    {
        ShowOnly(ScreenState.HowToPlay);
        menuContent?.BeginHowToPlay();
    }

    private void HandleHowToPlayInput(
        bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (menuContent == null)
        {
            if (back)
                NavigateWithBack("howto-index-panel", ScreenState.MainMenu, ShowMainMenu);
            return;
        }

        RhythmMenuContentInputAction action = menuContent.HandleHowToPlayInput(
            up, down, left, right, confirm, back);
        switch (action)
        {
            case RhythmMenuContentInputAction.BackToMainMenu:
                NavigateWithBack("howto-index-panel", ScreenState.MainMenu, ShowMainMenu);
                break;
            case RhythmMenuContentInputAction.BackFeedback:
                Back("howto-body-panel");
                break;
            case RhythmMenuContentInputAction.CycleFeedback:
                Cycle("howto-index-panel");
                break;
            case RhythmMenuContentInputAction.DetailFeedback:
                Detail("howto-body-panel");
                break;
        }
    }

    private void DrawHowToPlay(bool resetScroll = false)
    {
        menuContent?.DrawHowToPlay(resetScroll);
    }

    private void ShowAbout()
    {
        ShowOnly(ScreenState.About);
        menuContent?.BeginAbout();
    }

    private void HandleAboutInput(bool up, bool down, bool back)
    {
        if (menuContent == null)
        {
            if (back)
                NavigateWithBack("about-changelog-panel", ScreenState.MainMenu, ShowMainMenu);
            return;
        }

        if (menuContent.HandleAboutInput(up, down, back) ==
            RhythmMenuContentInputAction.BackToMainMenu)
            NavigateWithBack("about-changelog-panel", ScreenState.MainMenu, ShowMainMenu);
    }

    private void DrawAboutChangelog(bool resetScroll = false)
    {
        menuContent?.DrawAbout(resetScroll);
    }
}
