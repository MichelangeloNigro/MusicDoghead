using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[CreateAssetMenu(menuName = "Rhythm Arcade/UI Animation Profile", fileName = "RhythmArcadeUiAnimationProfile")]
public class ArcadeUiAnimationProfile : ScriptableObject
{
    public enum MotionPreset
    {
        None,
        Breathing,
        Bouncing,
        Scaling,
        Jiggle,
        Rotate,
        Floating,
        Wobble
    }

    [Serializable]
    public class PageRouteAnimation
    {
        [Tooltip("Start page root name, for example main-menu-screen. Empty or ANY means every start page.")]
        public string startPage = "ANY";
        [Tooltip("End page root name, for example single-selection-screen. Empty or ANY means every end page.")]
        public string endPage = "ANY";

        [Header("Character / Element Frames For This Route")]
        [Tooltip("Played on the current/start page before the page is swapped away.")]
        public Sprite[] pageExitFrames;
        [Tooltip("Played between start and end page. For the shared menu character this is the main route-specific transition.")]
        public Sprite[] transitionFrames;
        [Tooltip("Played on the newly loaded/end page after it appears.")]
        public Sprite[] pageEnterFrames;
        [Min(1f)] public float eventFramesPerSecond = 12f;

        [Header("AnimationClip Import Helper")]
        public AnimationClip pageExitClip;
        public AnimationClip transitionClip;
        public AnimationClip pageEnterClip;
    }

    [Serializable]
    public class ElementAnimation
    {
        [Tooltip("UXML element name. For page characters, use page-specific names such as main-menu-character-sprite, single-menu-character-sprite, playlist-menu-character-sprite, options-menu-character-sprite, about-menu-character-sprite, or howto-menu-character-sprite.")]
        public string elementName;

        [Header("Default Motion")]
        public MotionPreset motion = MotionPreset.None;
        public float amplitude = 4f;
        public float scaleAmount = 0.025f;
        public float rotationDegrees = 2f;
        public float speed = 1.2f;
        public bool playMotion = true;

        [Header("Sprite / PNG")]
        public Sprite stillSprite;
        public Sprite[] idleFrames;
        public Sprite[] cycleFrames;
        public Sprite[] submitFrames;
        public Sprite[] backFrames;
        public Sprite[] invalidFrames;
        public Sprite[] detailFrames;
        [Tooltip("Default frames played when a screen has just loaded / page enters. Route-specific Page Routes override this.")]
        public Sprite[] pageEnterFrames;
        [Tooltip("Default frames played on the current screen before the page is swapped away. Route-specific Page Routes override this.")]
        public Sprite[] pageExitFrames;
        [Tooltip("Default shared menu character transition. Route-specific Page Routes override this.")]
        public Sprite[] sharedTransitionFrames;
        [Tooltip("Legacy alias used by older profiles. Treated as Page Enter frames when pageEnterFrames is empty.")]
        public Sprite[] pageFrames;
        public float framesPerSecond = 8f;
        public float eventFramesPerSecond = 12f;
        public bool loopIdleFrames = true;
        public ScaleMode scaleMode = ScaleMode.ScaleToFit;

        [Header("Page Route Overrides")]
        [Tooltip("Optional route-specific animations. For example: startPage=main-menu-screen, endPage=single-selection-screen can play a different shared character animation than main-menu-screen -> options-screen.")]
        public List<PageRouteAnimation> pageRoutes = new List<PageRouteAnimation>();

        [Header("AnimationClip Import Helper")]
        [Tooltip("Optional Unity sprite AnimationClip. In the UI Designer, use Extract Sprite Frames From Clips to copy its sprites into Idle Frames.")]
        public AnimationClip idleClip;
        public AnimationClip cycleClip;
        public AnimationClip submitClip;
        public AnimationClip backClip;
        public AnimationClip invalidClip;
        public AnimationClip detailClip;
        public AnimationClip pageEnterClip;
        public AnimationClip pageExitClip;
        public AnimationClip sharedTransitionClip;

        [Header("Fallback")]
        public bool hideSketchFallbackWhenSpriteAssigned = true;
        public bool hideTextWhenSpriteAssigned = false;

        public PageRouteAnimation GetOrCreatePageRoute(string startPage, string endPage)
        {
            string safeStart = string.IsNullOrWhiteSpace(startPage) ? "ANY" : startPage.Trim();
            string safeEnd = string.IsNullOrWhiteSpace(endPage) ? "ANY" : endPage.Trim();

            if (pageRoutes == null)
                pageRoutes = new List<PageRouteAnimation>();

            for (int i = 0; i < pageRoutes.Count; i++)
            {
                PageRouteAnimation route = pageRoutes[i];
                if (route == null)
                    continue;
                if (string.Equals(route.startPage, safeStart, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(route.endPage, safeEnd, StringComparison.OrdinalIgnoreCase))
                    return route;
            }

            PageRouteAnimation created = new PageRouteAnimation
            {
                startPage = safeStart,
                endPage = safeEnd
            };
            pageRoutes.Add(created);
            return created;
        }
    }

    public List<ElementAnimation> elements = new List<ElementAnimation>();

    public ElementAnimation GetOrCreate(string elementName)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return null;

        ElementAnimation existing = elements.Find(x => x != null && string.Equals(x.elementName, elementName, StringComparison.Ordinal));
        if (existing != null)
            return existing;

        ElementAnimation created = new ElementAnimation { elementName = elementName };
        elements.Add(created);
        return created;
    }
}
