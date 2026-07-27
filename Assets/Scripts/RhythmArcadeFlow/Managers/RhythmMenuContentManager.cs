using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public enum RhythmMenuContentInputAction
{
    None,
    BackToMainMenu,
    BackFeedback,
    CycleFeedback,
    DetailFeedback
}

[DisallowMultipleComponent]
public sealed class RhythmMenuContentManager : MonoBehaviour
{
    [Header("Dog Tips")]
    [Tooltip("Tips shown on the main menu. Stable IDs make future content tracking safer.")]
    [SerializeField] private List<DogTip> dogTips = new()
    {
        new DogTip { id = "perfect-hits", text = "Perfect hits build score faster.", category = "SCORING", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "scan-profile", text = "Scan the QR to save scores to your profile.", category = "COMPANION", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "uploaded-tracks", text = "Uploaded Tracks are generated from the companion app.", category = "TRACKS", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "weekly-challenge", text = "Weekly Challenge scores live on your phone.", category = "CHALLENGE", weight = 1f, minSecondsBetweenRepeats = 20f },
        new DogTip { id = "disconnect-player", text = "Press Back on the main menu to disconnect the player.", category = "PLAYER", weight = 1f, minSecondsBetweenRepeats = 20f }
    };
    [SerializeField] private bool enableDogTips = true;
    [Tooltip("Seconds each tip remains selected, including its fades.")]
    [SerializeField, Min(1f)] private float dogTipChangeSeconds = 7f;
    [Tooltip("Fade-in and fade-out duration for each tip.")]
    [SerializeField, Min(0f)] private float dogTipFadeSeconds = 0.4f;
    [Tooltip("Use weighted random selection instead of Inspector order.")]
    [SerializeField] private bool dogTipRandomize = true;

    [Header("Attract Mode")]
    [SerializeField] private bool enableAttractCycle = true;
    [Tooltip("Seconds the complete title card remains visible before fading to the gameplay demo.")]
    [SerializeField, Min(2f)] private float attractCycleSeconds = 8f;
    [Tooltip("Run a scoreless obstacle simulation over the gameplay scene while the title is open.")]
    [SerializeField] private bool enableTitleGameplayBackdrop = true;
    [SerializeField, Min(1f)] private float titleGameplayDurationSeconds = 10f;
    [SerializeField, Min(0.1f)] private float titleGameplayFadeSeconds = 1.25f;
    [SerializeField, Min(0.25f)] private float titleGameplaySpawnInterval = 0.8f;
    [SerializeField, Min(0.5f)] private float titleGameplayTravelSeconds = 2.8f;

    [Header("Idle Return")]
    [Tooltip("Return unattended menu and selection screens to the configured target.")]
    [SerializeField] private bool enableMenuIdleReturn = true;
    [SerializeField, Min(5f)] private float menuIdleReturnSeconds = 60f;
    [SerializeField] private MenuIdleReturnTarget idleReturnTarget = MenuIdleReturnTarget.StartingMenu;

    [Header("How To Play")]
    [Tooltip("Instruction topics shown in the left index. Lower Sort Order values appear first.")]
    [SerializeField] private List<HowToPlaySection> howToPlaySections = new();
    [Tooltip("Controller scroll increment for long help articles.")]
    [SerializeField, Min(24f)] private float informationPageScrollStep = 84f;

    [Header("About / Changelog")]
    [Tooltip("Update notes shown on the About page. Lower Sort Order values appear first.")]
    [SerializeField] private List<ChangelogEntry> aboutChangelogEntries = new();
    [Tooltip("Show Application.version above the changelog.")]
    [SerializeField] private bool showApplicationVersionOnAbout = true;

    private VisualElement root;
    private VisualElement howToIndexList;
    private ScrollView howToIndexScroll;
    private ScrollView howToBodyScroll;
    private Label howToBodyTitle;
    private Label howToBodyText;
    private ScrollView aboutChangelogScroll;
    private VisualElement aboutChangelogList;
    private Label aboutVersionLabel;
    private readonly List<HowToPlaySection> sortedHowToPlaySections = new();
    private readonly Dictionary<int, float> dogTipLastShownAt = new();
    private int selectedHowToPlaySection;
    private bool howToBodyFocused;
    private int currentDogTipIndex = -1;
    private int sequentialDogTipCursor = -1;
    private float currentDogTipShownAt;
    private float nextDogTipChangeAt;
    private string confirmName = "A";
    private string backName = "B";
    private string upName = "UP";
    private string downName = "DOWN";

    public bool EnableMenuIdleReturn => enableMenuIdleReturn;
    public float MenuIdleReturnSeconds => menuIdleReturnSeconds;
    public MenuIdleReturnTarget IdleReturnTarget => idleReturnTarget;
    public bool EnableAttractCycle => enableAttractCycle;
    public float AttractCycleSeconds => attractCycleSeconds;
    public bool EnableTitleGameplayBackdrop => enableTitleGameplayBackdrop;
    public float TitleGameplayDurationSeconds => titleGameplayDurationSeconds;
    public float TitleGameplayFadeSeconds => titleGameplayFadeSeconds;
    public float TitleGameplaySpawnInterval => titleGameplaySpawnInterval;
    public float TitleGameplayTravelSeconds => titleGameplayTravelSeconds;

    public void BindRoot(VisualElement documentRoot)
    {
        root = documentRoot;
        howToIndexList = root?.Q<VisualElement>("howto-index-list");
        howToIndexScroll = root?.Q<ScrollView>("howto-index-scroll");
        howToBodyScroll = root?.Q<ScrollView>("howto-body-scroll");
        howToBodyTitle = root?.Q<Label>("howto-body-title");
        howToBodyText = root?.Q<Label>("howto-body-text");
        aboutChangelogScroll = root?.Q<ScrollView>("about-changelog-scroll");
        aboutChangelogList = root?.Q<VisualElement>("about-changelog-list");
        aboutVersionLabel = root?.Q<Label>("about-version");
    }

    public void SetControlNames(string confirm, string back, string up, string down)
    {
        confirmName = confirm;
        backName = back;
        upName = up;
        downName = down;
    }

    public void OnMainMenuEntered()
    {
        SelectNextDogTip();
    }

    public void UpdateDogTips(bool isMainMenu)
    {
        if (!HasConfiguredDogTips())
        {
            currentDogTipIndex = -1;
            ApplyCurrentDogTip(isMainMenu);
            return;
        }

        EnsureDogTipSelected();
        if (Time.unscaledTime >= nextDogTipChangeAt)
        {
            SelectNextDogTip();
            ApplyCurrentDogTip(isMainMenu);
        }

        VisualElement panel = root?.Q<VisualElement>("main-dog-tip-panel");
        if (panel != null)
            panel.style.opacity = Mathf.Clamp01(GetDogTipOpacity());
    }

    public void ApplyCurrentDogTip(bool isMainMenu)
    {
        bool visible = HasConfiguredDogTips() &&
                       currentDogTipIndex >= 0 &&
                       currentDogTipIndex < dogTips.Count;
        DogTip tip = visible ? dogTips[currentDogTipIndex] : null;
        string category = tip == null || string.IsNullOrWhiteSpace(tip.category)
            ? "DOG TIP"
            : "DOG TIP  •  " + tip.category.Trim().ToUpperInvariant();
        SetVisible(root?.Q<VisualElement>("main-dog-tip-panel"), visible && isMainMenu);
        SetText("main-dog-tip-category", category);
        SetText("main-dog-tip-text", tip?.text?.Trim() ?? string.Empty);
    }

    public void BeginHowToPlay()
    {
        selectedHowToPlaySection = 0;
        howToBodyFocused = false;
        DrawHowToPlay(true);
    }

    public RhythmMenuContentInputAction HandleHowToPlayInput(
        bool up, bool down, bool left, bool right, bool confirm, bool back)
    {
        if (howToBodyFocused)
        {
            if (left || back)
            {
                howToBodyFocused = false;
                DrawHowToPlay(false);
                return RhythmMenuContentInputAction.BackFeedback;
            }
            if (up || down)
                ScrollVertically(howToBodyScroll,
                    down ? informationPageScrollStep : -informationPageScrollStep);
            return RhythmMenuContentInputAction.None;
        }

        if (back)
            return RhythmMenuContentInputAction.BackToMainMenu;
        if ((up || down) && sortedHowToPlaySections.Count > 0)
        {
            selectedHowToPlaySection = Mod(
                selectedHowToPlaySection + (down ? 1 : -1),
                sortedHowToPlaySections.Count);
            DrawHowToPlay(true);
            return RhythmMenuContentInputAction.CycleFeedback;
        }
        if ((right || confirm) && sortedHowToPlaySections.Count > 0)
        {
            howToBodyFocused = true;
            ResetScrollToTop(howToBodyScroll);
            DrawHowToPlay(false);
            return RhythmMenuContentInputAction.DetailFeedback;
        }
        return RhythmMenuContentInputAction.None;
    }

    public void DrawHowToPlay(bool resetScroll = false)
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

        selectedHowToPlaySection = Mathf.Clamp(
            selectedHowToPlaySection, 0,
            Mathf.Max(0, sortedHowToPlaySections.Count - 1));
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
                    VisualElement row = CreateHowToIndexItem(
                        sortedHowToPlaySections[i], i == selectedHowToPlaySection);
                    howToIndexList.Add(row);
                    if (i == selectedHowToPlaySection) selectedRow = row;
                }
                if (selectedRow != null && howToIndexScroll != null)
                {
                    VisualElement rowToReveal = selectedRow;
                    howToIndexScroll.schedule.Execute(
                        () => howToIndexScroll.ScrollTo(rowToReveal));
                }
            }
        }

        if (sortedHowToPlaySections.Count == 0)
        {
            if (howToBodyTitle != null) howToBodyTitle.text = "HOW TO PLAY";
            if (howToBodyText != null)
                howToBodyText.text = "No How To Play sections yet.";
        }
        else
        {
            HowToPlaySection section =
                sortedHowToPlaySections[selectedHowToPlaySection];
            if (howToBodyTitle != null)
                howToBodyTitle.text = string.IsNullOrWhiteSpace(section.title)
                    ? "UNTITLED"
                    : section.title;
            if (howToBodyText != null)
                howToBodyText.text = FormatInformationText(section.bodyText);
        }

        root?.Q<VisualElement>("howto-index-panel")
            ?.EnableInClassList("pane-focused", !howToBodyFocused);
        root?.Q<VisualElement>("howto-body-panel")
            ?.EnableInClassList("pane-focused", howToBodyFocused);
        SetText("howto-focus-label", howToBodyFocused ? "ARTICLE" : "INDEX");
        SetText("howto-prompt", howToBodyFocused
            ? "UP / DOWN: SCROLL    LEFT / " + backName + ": INDEX"
            : "UP / DOWN: TOPIC    RIGHT / " + confirmName +
              ": READ    " + backName + ": BACK");

        if (resetScroll)
            ResetScrollToTop(howToBodyScroll);
    }

    public void BeginAbout()
    {
        DrawAbout(true);
    }

    public RhythmMenuContentInputAction HandleAboutInput(
        bool up, bool down, bool back)
    {
        if (back)
            return RhythmMenuContentInputAction.BackToMainMenu;
        if (up || down)
            ScrollVertically(aboutChangelogScroll,
                down ? informationPageScrollStep : -informationPageScrollStep);
        return RhythmMenuContentInputAction.None;
    }

    public void DrawAbout(bool resetScroll = false)
    {
        if (aboutVersionLabel != null)
        {
            aboutVersionLabel.style.display = showApplicationVersionOnAbout
                ? DisplayStyle.Flex
                : DisplayStyle.None;
            aboutVersionLabel.text =
                "CURRENT GAME VERSION  " + Application.version;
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

        SetText("about-prompt",
            "UP / DOWN: SCROLL    " + backName + ": BACK");
        if (resetScroll)
            ResetScrollToTop(aboutChangelogScroll);
    }

    private void EnsureDogTipSelected()
    {
        if (currentDogTipIndex < 0 || dogTips == null ||
            currentDogTipIndex >= dogTips.Count ||
            dogTips[currentDogTipIndex] == null ||
            string.IsNullOrWhiteSpace(dogTips[currentDogTipIndex].text))
            SelectNextDogTip();
    }

    private bool HasConfiguredDogTips()
    {
        return enableDogTips && dogTips != null &&
               dogTips.Any(tip => tip != null &&
                                  !string.IsNullOrWhiteSpace(tip.text));
    }

    private void SelectNextDogTip()
    {
        if (!HasConfiguredDogTips())
        {
            currentDogTipIndex = -1;
            return;
        }

        List<int> valid = Enumerable.Range(0, dogTips.Count)
            .Where(i => dogTips[i] != null &&
                        !string.IsNullOrWhiteSpace(dogTips[i].text))
            .ToList();
        float now = Time.unscaledTime;
        List<int> candidates = valid.Where(i =>
            (valid.Count == 1 || i != currentDogTipIndex) &&
            (!dogTipLastShownAt.TryGetValue(i, out float lastShown) ||
             now - lastShown >=
             Mathf.Max(0f, dogTips[i].minSecondsBetweenRepeats))).ToList();
        if (candidates.Count == 0)
            candidates = valid.Where(i => valid.Count == 1 ||
                                           i != currentDogTipIndex).ToList();
        if (candidates.Count == 0)
            candidates = valid;

        int selected;
        if (dogTipRandomize)
        {
            float totalWeight =
                candidates.Sum(i => Mathf.Max(0f, dogTips[i].weight));
            if (totalWeight <= 0f)
                selected = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            else
            {
                float choice = UnityEngine.Random.value * totalWeight;
                selected = candidates[^1];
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
                .OrderBy(i => Mod(
                    i - sequentialDogTipCursor - 1, dogTips.Count))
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
        float tipDuration = Mathf.Max(1f, dogTipChangeSeconds);
        float fade = Mathf.Min(
            Mathf.Max(0f, dogTipFadeSeconds), tipDuration * 0.45f);
        if (fade <= 0f)
            return 1f;
        float elapsed = Time.unscaledTime - currentDogTipShownAt;
        return Mathf.Min(
            Mathf.Clamp01(elapsed / fade),
            Mathf.Clamp01((tipDuration - elapsed) / fade));
    }

    private string FormatInformationText(string text)
    {
        return (text ?? string.Empty)
            .Replace("{CONFIRM}", confirmName)
            .Replace("{BACK}", backName)
            .Replace("{UP}", upName)
            .Replace("{DOWN}", downName);
    }

    private static VisualElement CreateHowToIndexItem(
        HowToPlaySection section, bool selected)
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
        Label title = new(string.IsNullOrWhiteSpace(section.title)
            ? "UNTITLED"
            : section.title);
        title.AddToClassList("howto-index-title");
        row.Add(title);
        return row;
    }

    private static VisualElement CreateChangelogEntryElement(
        ChangelogEntry entry)
    {
        VisualElement container = new();
        container.AddToClassList("changelog-entry");
        Label heading = new() { enableRichText = true };
        string version = string.IsNullOrWhiteSpace(entry.versionLabel)
            ? "UPDATE"
            : entry.versionLabel;
        string date = string.IsNullOrWhiteSpace(entry.dateText)
            ? string.Empty
            : "  <color=#A8A8A8>" + entry.dateText + "</color>";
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

    private static void ScrollVertically(ScrollView scrollView, float delta)
    {
        if (scrollView != null)
            scrollView.verticalScroller.value += delta;
    }

    private static void ResetScrollToTop(ScrollView scrollView)
    {
        if (scrollView == null) return;
        scrollView.scrollOffset = Vector2.zero;
        scrollView.schedule.Execute(
            () => scrollView.scrollOffset = Vector2.zero);
    }

    private static int Mod(int value, int count)
    {
        return count <= 0 ? 0 : (value % count + count) % count;
    }
}
