using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Small static helpers shared by the partial class files.

public partial class UiToolkitPageTransitionAnimator
{
    private static void AddClassToElements(List<VisualElement> elements, string className)
    {
        if (string.IsNullOrWhiteSpace(className) || elements == null)
            return;
        for (int i = 0; i < elements.Count; i++)
            elements[i]?.AddToClassList(className);
    }

    private static void RemoveClassFromElements(List<VisualElement> elements, string className)
    {
        if (string.IsNullOrWhiteSpace(className) || elements == null)
            return;
        for (int i = 0; i < elements.Count; i++)
            elements[i]?.RemoveFromClassList(className);
    }

    private static Sprite[] CombineFrames(Sprite[] first, Sprite[] second)
    {
        bool hasFirst = HasFrames(first);
        bool hasSecond = HasFrames(second);
        if (!hasFirst && !hasSecond)
            return null;
        if (!hasFirst)
            return second;
        if (!hasSecond)
            return first;

        Sprite[] combined = new Sprite[first.Length + second.Length];
        Array.Copy(first, 0, combined, 0, first.Length);
        Array.Copy(second, 0, combined, first.Length, second.Length);
        return combined;
    }

    private static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    private static bool HasFrames(Sprite[] frames)
    {
        return frames != null && frames.Length > 0;
    }

}
