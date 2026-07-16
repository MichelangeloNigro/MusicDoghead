using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Rhythm Arcade/UI Page Transition Profile", fileName = "RhythmArcadePageTransitionProfile")]
public class ArcadeUiPageTransitionProfile : ScriptableObject
{
    /// <summary>
    /// Configuration for character animations on specific pages
    /// </summary>
    [Serializable]
    public class PageCharacterAnimation
    {
        [Tooltip("Page that owns this character behavior, for example main-menu-screen.")]
        public string page = "main-menu-screen";

        // Character positioning on the page (in percentages)
        [Header("Character Positioning")]
        [Range(0f, 100f)] public float left = 65f;
        [Range(0f, 100f)] public float top = 45f;
        [Range(1f, 100f)] public float width = 32f;
        [Range(1f, 100f)] public float height = 50f;

        // Idle animation settings
        [Header("Idle Animation")]
        public Sprite stillSprite;
        public Sprite[] idleFrames;
        [Min(1f)] public float idleFramesPerSecond = 8f;
        public bool loopIdle = true;

        // Input reaction animations
        [Header("Input Reactions")]
        public Sprite[] cycleFrames;
        public Sprite[] submitFrames;
        public Sprite[] backFrames;
        public Sprite[] invalidFrames;
        public Sprite[] detailFrames;
        [Min(1f)] public float eventFramesPerSecond = 12f;

        // Page boundary animations
        [Header("Page Boundary Animations")]
        [Tooltip("Played after this page appears, before its idle.")]
        public Sprite[] pageEnterFrames;
        [Tooltip("Played before this page is replaced. Route-specific character frames follow these.")]
        public Sprite[] pageExitFrames;

        // Display settings
        [Header("Display Settings")]
        public ScaleMode scaleMode = ScaleMode.ScaleToFit;
        public bool visible = true;
    }

    /// <summary>
    /// Available transition animation presets
    /// </summary>
    public enum PageTransitionPreset
    {
        None,
        Fade,
        SwipeLeft,
        SwipeRight,
        SwipeUp,
        SwipeDown,
        PushLeft,
        PushRight,
        Zoom,
        Pop,
        Wobble,
        CustomClass
    }

    /// <summary>
    /// Configuration for page transition routes between pages
    /// </summary>
    [Serializable]
    public class PageTransitionRoute
    {
        // Route identification
        [Tooltip("Start page root name, for example main-menu-screen. Empty or ANY means every start page.")]
        public string fromPage = "ANY";
        [Tooltip("End page root name, for example single-selection-screen. Empty or ANY means every end page.")]
        public string toPage = "ANY";

        // Main transition settings
        [Header("Transition Settings")]
        public PageTransitionPreset exitPreset = PageTransitionPreset.None;
        public PageTransitionPreset enterPreset = PageTransitionPreset.None;
        [Min(0f)] public float exitSeconds = 0f;
        [Min(0f)] public float enterSeconds = 0f;
        public bool waitForExit = true;
        public bool waitForEnter = false;

        // Gameplay cover settings
        [Header("Gameplay Cover")]
        [Tooltip("When this route plays any page or character transition, draw an opaque layer behind the UI so the gameplay scene never shows through fades, swipes, or transparent PNG frames.")]
        public bool useTransitionBackground = true;
        [Tooltip("Name of a full-screen background VisualElement to reuse. If not found, the runtime creates one temporarily.")]
        public string transitionBackgroundElementName = "page-transition-background";
        public Color transitionBackgroundColor = Color.black;
        [Tooltip("Optional background image shown behind the transition. Leave empty for a flat color.")]
        public Sprite transitionBackgroundSprite;
        public ScaleMode transitionBackgroundScaleMode = ScaleMode.StretchToFill;
        [Tooltip("Keep the opaque gameplay cover visible after the old page exit finishes, until the new page enter transition starts. This prevents a one-frame flash of gameplay while PanelRenderer reloads the next UXML.")]
        public bool keepTransitionBackgroundBetweenExitAndEnter = true;
        [Tooltip("Extra time to keep the cover after the enter transition finishes. Usually leave this very small.")]
        [Min(0f)] public float transitionBackgroundHoldAfterEnter = 0.02f;
        [Tooltip("Safety timeout if the next page never enters after an exit transition.")]
        [Min(0.1f)] public float transitionBackgroundMaxWaitForEnter = 5f;

        // Page content scope
        [Header("Page Content Scope")]
        [Tooltip("If true, page motion presets animate the normal page elements but leave page characters outside the page transform/fade. Character animation is controlled by Character Transition below.")]
        public bool excludeCharacterFromPageMotion = true;
        [Tooltip("Optional name of a wrapper element to animate. If present in the UXML, it is animated instead of each non-character child. Leave as page-transition-content unless you create a custom wrapper.")]
        public string pageContentElementName = "page-transition-content";

        // Custom class settings
        [Header("Custom Classes")]
        [Tooltip("Used only when Exit Preset is CustomClass.")]
        public string customExitClass;
        [Tooltip("Used only when Enter Preset is CustomClass.")]
        public string customEnterClass;

        // Full-screen frame animations
        [Header("Full-screen Frame Animations")]
        [Tooltip("Optional transparent full-screen frames played over the old page before the swap.")]
        public Sprite[] exitFrames;
        [Tooltip("Optional transparent full-screen frames played over the new page after the swap.")]
        public Sprite[] enterFrames;
        [Min(1f)] public float framesPerSecond = 12f;
        [Tooltip("Name of an overlay VisualElement in the UXML. If missing, the runtime creates a temporary full-screen overlay.")]
        public string overlayElementName = "page-transition-overlay";
        public ScaleMode frameScaleMode = ScaleMode.ScaleToFit;

        // Character transition settings
        [Header("Character Transition")]
        [Tooltip("Optional character frames controlled by this page route. In-page character idles still live in Rhythm Arcade > UI Designer on each page-specific character element.")]
        public bool useCharacterTransition;
        [Tooltip("Old/current page character element. Leave empty or AUTO to use the first element with class page-menu-character-sprite/menu-character-sprite.")]
        public string exitCharacterElementName = "AUTO";
        [Tooltip("New/entering page character element. Leave empty or AUTO to use the first element with class page-menu-character-sprite/menu-character-sprite.")]
        public string enterCharacterElementName = "AUTO";
        [Tooltip("Overlay child created inside the character element while transition frames play.")]
        public string characterOverlayElementName = "page-transition-character-layer";
        [Tooltip("First part of the old page character animation. Played before Character Transition Frames, while the old page is still visible.")]
        public Sprite[] characterExitFrames;
        [Tooltip("Optional continuation appended directly after Character Exit Frames. It still plays on the old page because the new UXML does not exist yet. Leave empty unless the exit has two distinct animation clips.")]
        public Sprite[] characterTransitionFrames;
        [Tooltip("Frames played on the new page after its UXML loads, before that page's idle animation takes over.")]
        public Sprite[] characterEnterFrames;
        [Min(1f)] public float characterFramesPerSecond = 12f;
        public ScaleMode characterScaleMode = ScaleMode.ScaleToFit;
        public bool waitForCharacterExit = true;
        public bool waitForCharacterEnter = false;

        // Animation clip import helpers
        [Header("Animation Clip Import Helper")]
        public AnimationClip exitClip;
        public AnimationClip enterClip;
        public AnimationClip characterExitClip;
        public AnimationClip characterTransitionClip;
        public AnimationClip characterEnterClip;
    }

    // Default route used when no specific route matches
    [Tooltip("Used when no specific route matches. Defaults to no page transition, so pages do not fade unless you choose it here.")]
    public PageTransitionRoute defaultRoute = new PageTransitionRoute();

    // List of all defined transition routes
    public List<PageTransitionRoute> routes = new List<PageTransitionRoute>();

    // Persistent character behavior for each page
    [Tooltip("Persistent character behavior for each page. The character is rendered above the page PanelRenderer and survives UXML page swaps.")]
    public List<PageCharacterAnimation> pageCharacters = new List<PageCharacterAnimation>();

    /// <summary>
    /// Gets or creates a character animation configuration for a specific page
    /// </summary>
    public PageCharacterAnimation GetOrCreatePageCharacter(string page)
    {
        string safePage = string.IsNullOrWhiteSpace(page) ? "ANY" : page.Trim();
        
        // Find existing character animation
        PageCharacterAnimation existing = pageCharacters.Find(x => 
            x != null && 
            string.Equals(Normalize(x.page), Normalize(safePage), StringComparison.OrdinalIgnoreCase));
        
        if (existing != null)
            return existing;

        // Create new character animation configuration
        PageCharacterAnimation created = new PageCharacterAnimation { page = safePage };
        pageCharacters.Add(created);
        return created;
    }

    /// <summary>
    /// Finds a character animation configuration for a specific page
    /// </summary>
    public PageCharacterAnimation FindPageCharacter(string page)
    {
        if (pageCharacters == null)
            return null;
            
        // Try to find exact match first
        PageCharacterAnimation exact = pageCharacters.Find(x => 
            x != null && 
            string.Equals(Normalize(x.page), Normalize(page), StringComparison.OrdinalIgnoreCase));
        
        if (exact != null)
            return exact;
            
        // Return default ANY character configuration if found
        return pageCharacters.Find(x => 
            x != null && 
            (string.IsNullOrWhiteSpace(x.page) || x.page == "*" || string.Equals(x.page, "ANY", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Gets or creates a transition route between two pages
    /// </summary>
    public PageTransitionRoute GetOrCreateRoute(string fromPage, string toPage)
    {
        string safeFrom = string.IsNullOrWhiteSpace(fromPage) ? "ANY" : fromPage.Trim();
        string safeTo = string.IsNullOrWhiteSpace(toPage) ? "ANY" : toPage.Trim();

        // Find existing route
        for (int i = 0; i < routes.Count; i++)
        {
            PageTransitionRoute route = routes[i];
            if (route == null)
                continue;
                
            if (string.Equals(route.fromPage, safeFrom, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(route.toPage, safeTo, StringComparison.OrdinalIgnoreCase))
                return route;
        }

        // Create new route
        PageTransitionRoute created = new PageTransitionRoute
        {
            fromPage = safeFrom,
            toPage = safeTo
        };
        routes.Add(created);
        return created;
    }

    /// <summary>
    /// Finds the best matching transition route for a page transition
    /// </summary>
    public PageTransitionRoute FindBestRoute(string fromPage, string toPage)
    {
        PageTransitionRoute best = null;
        int bestScore = -1;
        
        if (routes != null)
        {
            for (int i = 0; i < routes.Count; i++)
            {
                PageTransitionRoute route = routes[i];
                if (route == null)
                    continue;

                int fromScore = MatchPage(route.fromPage, fromPage);
                int toScore = MatchPage(route.toPage, toPage);
                
                if (fromScore < 0 || toScore < 0)
                    continue;

                int score = fromScore + toScore;
                if (score > bestScore)
                {
                    best = route;
                    bestScore = score;
                }
            }
        }

        return best ?? defaultRoute;
    }

    /// <summary>
    /// Matches a page pattern against an actual page name
    /// </summary>
    private static int MatchPage(string pattern, string actual)
    {
        if (string.IsNullOrWhiteSpace(pattern) || 
            string.Equals(pattern, "ANY", StringComparison.OrdinalIgnoreCase) || 
            pattern == "*")
            return 0;
            
        if (string.IsNullOrWhiteSpace(actual))
            return -1;
            
        return string.Equals(Normalize(pattern), Normalize(actual), StringComparison.OrdinalIgnoreCase) ? 10 : -1;
    }

    /// <summary>
    /// Normalizes a page name for comparison
    /// </summary>
    private static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
            
        return value.Trim().Replace("_", "-").Replace(" ", "-").ToLowerInvariant();
    }
}
