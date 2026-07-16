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
    public class ElementAnimation
    {
        [Tooltip("UXML element name, for example main-wheel-active or single-difficulty-cycler.")]
        public string elementName;

        [Header("Motion")]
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
        public Sprite[] pageFrames;
        public float framesPerSecond = 8f;
        public float eventFramesPerSecond = 12f;
        public bool loopIdleFrames = true;
        public ScaleMode scaleMode = ScaleMode.ScaleToFit;

        [Header("Fallback")]
        public bool hideSketchFallbackWhenSpriteAssigned = true;
        public bool hideTextWhenSpriteAssigned = false;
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
