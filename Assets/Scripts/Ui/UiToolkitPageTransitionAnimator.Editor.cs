#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class UiToolkitPageTransitionAnimator
{
    public static Sprite[] ExtractSpritesFromClip(AnimationClip clip)
    {
        if (clip == null)
            return null;

        List<Sprite> sprites = new List<Sprite>();
        EditorCurveBinding[] bindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
        foreach (EditorCurveBinding binding in bindings)
        {
            if (!binding.propertyName.Contains("Sprite") && binding.propertyName != "m_Sprite")
                continue;

            ObjectReferenceKeyframe[] frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            if (frames == null)
                continue;

            for (int i = 0; i < frames.Length; i++)
            {
                Sprite sprite = frames[i].value as Sprite;
                if (sprite != null)
                    sprites.Add(sprite);
            }
        }

        return sprites.Count == 0 ? null : sprites.ToArray();
    }
}
#endif
