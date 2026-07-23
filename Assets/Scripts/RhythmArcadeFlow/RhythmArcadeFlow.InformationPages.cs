using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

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
    [Header("How To Play Booklet")]
    [Tooltip("Instruction topics shown in the left index. Lower Sort Order values appear first.")]
    [SerializeField] private List<HowToPlaySection> howToPlaySections = new();

    [Header("About Changelog")]
    [Tooltip("Update notes shown on the About page. Put the newest entry first or give it the lowest Sort Order.")]
    [SerializeField] private List<ChangelogEntry> aboutChangelogEntries = new();
    [SerializeField] private bool showApplicationVersionOnAbout = true;
    [SerializeField, Min(24f)] private float informationPageScrollStep = 84f;

    private VisualElement howToIndexList;
    private ScrollView howToIndexScroll;
    private ScrollView howToBodyScroll;
    private Label howToBodyTitle;
    private Label howToBodyText;
    private ScrollView aboutChangelogScroll;
    private VisualElement aboutChangelogList;
    private Label aboutVersionLabel;
    private readonly List<HowToPlaySection> sortedHowToPlaySections = new();
    private int selectedHowToPlaySection;
    private bool howToBodyFocused;

    private void CacheInformationPageElements()
    {
        howToIndexList = root?.Q<VisualElement>("howto-index-list");
        howToIndexScroll = root?.Q<ScrollView>("howto-index-scroll");
        howToBodyScroll = root?.Q<ScrollView>("howto-body-scroll");
        howToBodyTitle = root?.Q<Label>("howto-body-title");
        howToBodyText = root?.Q<Label>("howto-body-text");
        aboutChangelogScroll = root?.Q<ScrollView>("about-changelog-scroll");
        aboutChangelogList = root?.Q<VisualElement>("about-changelog-list");
        aboutVersionLabel = root?.Q<Label>("about-version");
    }

    private void ShowHowToPlay()
    {
        selectedHowToPlaySection = 0;
        howToBodyFocused = false;
        ShowOnly(ScreenState.HowToPlay);
        DrawHowToPlay(true);
    }

    private void HandleHowToPlayInput(bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (howToBodyFocused)
        {
            if (left || back)
            {
                howToBodyFocused = false;
                DrawHowToPlay(false);
                Back("howto-body-panel");
                return;
            }

            if (up || down)
                ScrollVertically(howToBodyScroll, down ? informationPageScrollStep : -informationPageScrollStep);
            return;
        }

        if (back)
        {
            NavigateWithBack("howto-index-panel", ScreenState.MainMenu, ShowMainMenu);
            return;
        }

        if ((up || down) && sortedHowToPlaySections.Count > 0)
        {
            selectedHowToPlaySection = Mod(selectedHowToPlaySection + (down ? 1 : -1), sortedHowToPlaySections.Count);
            DrawHowToPlay(true);
            Cycle("howto-index-panel");
        }

        if ((right || confirm) && sortedHowToPlaySections.Count > 0)
        {
            howToBodyFocused = true;
            ResetScrollToTop(howToBodyScroll);
            DrawHowToPlay(false);
            Detail("howto-body-panel");
        }
    }

    private void DrawHowToPlay(bool resetScroll = false)
    {
        sortedHowToPlaySections.Clear();
        if (howToPlaySections != null)
        {
            sortedHowToPlaySections.AddRange(howToPlaySections
                .Select((section, index) => new { section, index })
                .Where(item => item.section != null)
                .OrderBy(item => item.section.sortOrder)
                .ThenBy(item => item.index)
                .Select(item => item.section));
        }

        selectedHowToPlaySection = Mathf.Clamp(selectedHowToPlaySection, 0, Mathf.Max(0, sortedHowToPlaySections.Count - 1));
        if (howToIndexList != null)
        {
            howToIndexList.Clear();
            if (sortedHowToPlaySections.Count == 0)
            {
                Label empty = new("NO SECTIONS YET");
                empty.AddToClassList("howto-index-empty");
                howToIndexList.Add(empty);
            }
            else
            {
                VisualElement selectedRow = null;
                for (int i = 0; i < sortedHowToPlaySections.Count; i++)
                {
                    VisualElement row = CreateHowToIndexItem(sortedHowToPlaySections[i], i == selectedHowToPlaySection);
                    howToIndexList.Add(row);
                    if (i == selectedHowToPlaySection) selectedRow = row;
                }
                if (selectedRow != null && howToIndexScroll != null)
                {
                    VisualElement rowToReveal = selectedRow;
                    howToIndexScroll.schedule.Execute(() => howToIndexScroll.ScrollTo(rowToReveal));
                }
            }
        }

        if (sortedHowToPlaySections.Count == 0)
        {
            if (howToBodyTitle != null) howToBodyTitle.text = "HOW TO PLAY";
            if (howToBodyText != null) howToBodyText.text = "No How To Play sections yet.";
        }
        else
        {
            HowToPlaySection section = sortedHowToPlaySections[selectedHowToPlaySection];
            if (howToBodyTitle != null) howToBodyTitle.text = string.IsNullOrWhiteSpace(section.title) ? "UNTITLED" : section.title;
            if (howToBodyText != null) howToBodyText.text = FormatInformationText(section.bodyText);
        }

        root?.Q<VisualElement>("howto-index-panel")?.EnableInClassList("pane-focused", !howToBodyFocused);
        root?.Q<VisualElement>("howto-body-panel")?.EnableInClassList("pane-focused", howToBodyFocused);
        SetText("howto-focus-label", howToBodyFocused ? "ARTICLE" : "INDEX");
        string a = GetKeyDisplayName(GetConfirmKey());
        string b = GetKeyDisplayName(GetBackKey());
        SetText("howto-prompt", howToBodyFocused
            ? "UP / DOWN: SCROLL    LEFT / " + b + ": INDEX"
            : "UP / DOWN: TOPIC    RIGHT / " + a + ": READ    " + b + ": BACK");

        if (resetScroll)
            ResetScrollToTop(howToBodyScroll);
    }

    private static VisualElement CreateHowToIndexItem(HowToPlaySection section, bool selected)
    {
        VisualElement row = new();
        row.AddToClassList("howto-index-item");
        if (selected) row.AddToClassList("selected");
        if (section.icon != null)
        {
            VisualElement icon = new();
            icon.AddToClassList("howto-index-icon");
            icon.style.backgroundImage = new StyleBackground(section.icon);
            row.Add(icon);
        }
        Label title = new(string.IsNullOrWhiteSpace(section.title) ? "UNTITLED" : section.title);
        title.AddToClassList("howto-index-title");
        row.Add(title);
        return row;
    }

    private string FormatInformationText(string text)
    {
        return (text ?? string.Empty)
            .Replace("{CONFIRM}", GetKeyDisplayName(GetConfirmKey()))
            .Replace("{BACK}", GetKeyDisplayName(GetBackKey()))
            .Replace("{UP}", GetKeyDisplayName(GetUpKey()))
            .Replace("{DOWN}", GetKeyDisplayName(GetDownKey()));
    }

    private void ShowAbout()
    {
        ShowOnly(ScreenState.About);
        DrawAboutChangelog(true);
    }

    private void HandleAboutInput(bool up, bool down, bool back)
    {
        if (back)
        {
            NavigateWithBack("about-changelog-panel", ScreenState.MainMenu, ShowMainMenu);
            return;
        }
        if (up || down)
            ScrollVertically(aboutChangelogScroll, down ? informationPageScrollStep : -informationPageScrollStep);
    }

    private void DrawAboutChangelog(bool resetScroll = false)
    {
        if (aboutVersionLabel != null)
        {
            aboutVersionLabel.style.display = showApplicationVersionOnAbout ? DisplayStyle.Flex : DisplayStyle.None;
            aboutVersionLabel.text = "CURRENT GAME VERSION  " + Application.version;
        }

        if (aboutChangelogList != null)
        {
            aboutChangelogList.Clear();
            List<ChangelogEntry> entries = aboutChangelogEntries == null
                ? new List<ChangelogEntry>()
                : aboutChangelogEntries.Select((entry, index) => new { entry, index })
                    .Where(item => item.entry != null)
                    .OrderBy(item => item.entry.sortOrder)
                    .ThenBy(item => item.index)
                    .Select(item => item.entry)
                    .ToList();

            if (entries.Count == 0)
            {
                Label empty = new("No changelog entries yet.");
                empty.AddToClassList("about-empty");
                aboutChangelogList.Add(empty);
            }
            else
            {
                foreach (ChangelogEntry entry in entries)
                    aboutChangelogList.Add(CreateChangelogEntryElement(entry));
            }
        }

        SetText("about-prompt", "UP / DOWN: SCROLL    " + GetKeyDisplayName(GetBackKey()) + ": BACK");
        if (resetScroll) ResetScrollToTop(aboutChangelogScroll);
    }

    private static VisualElement CreateChangelogEntryElement(ChangelogEntry entry)
    {
        VisualElement container = new();
        container.AddToClassList("changelog-entry");

        Label heading = new();
        heading.enableRichText = true;
        string version = string.IsNullOrWhiteSpace(entry.versionLabel) ? "UPDATE" : entry.versionLabel;
        string date = string.IsNullOrWhiteSpace(entry.dateText) ? string.Empty : "  <color=#A8A8A8>" + entry.dateText + "</color>";
        heading.text = "<b>" + version + "</b>" + date;
        heading.AddToClassList("changelog-version");
        container.Add(heading);

        if (!string.IsNullOrWhiteSpace(entry.title))
        {
            Label title = new(entry.title);
            title.AddToClassList("changelog-title");
            container.Add(title);
        }

        Label body = new(entry.bodyText ?? string.Empty) { enableRichText = true };
        body.AddToClassList("changelog-body");
        container.Add(body);
        return container;
    }

    private static void ScrollVertically(ScrollView scrollView, float delta)
    {
        if (scrollView == null) return;
        scrollView.verticalScroller.value += delta;
    }

    private static void ResetScrollToTop(ScrollView scrollView)
    {
        if (scrollView == null) return;
        scrollView.scrollOffset = Vector2.zero;
        scrollView.schedule.Execute(() => scrollView.scrollOffset = Vector2.zero);
    }
}
