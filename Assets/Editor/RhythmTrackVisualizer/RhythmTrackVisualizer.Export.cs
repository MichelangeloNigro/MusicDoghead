#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private const int TimelineExportHeaderHeight = 28;
    private const int TimelineExportFooterHeight = 18;
    private const int TimelineExportLeftPadding = 48;
    private const int TimelineExportRightPadding = 28;
    private const int TimelineExportPreferredMaxWidth = 32768;

    private void ExportTimelinePng()
    {
        if (!HasValidChart())
        {
            Debug.LogError("No chart loaded to export.");
            return;
        }

        SortEvents();
        SortSections();

        string defaultDirectory = Application.dataPath;
        string defaultName = "timeline_preview.png";
        if (chartJson != null)
        {
            string assetPath = AssetDatabase.GetAssetPath(chartJson);
            if (!string.IsNullOrEmpty(assetPath))
            {
                string assetDirectory = Path.GetDirectoryName(assetPath);
                if (!string.IsNullOrEmpty(assetDirectory))
                    defaultDirectory = Path.GetFullPath(assetDirectory);

                defaultName = Path.GetFileNameWithoutExtension(assetPath) + "_timeline.png";
            }
        }

        string outputPath = EditorUtility.SaveFilePanel("Export Timeline PNG", defaultDirectory, defaultName, "png");
        if (string.IsNullOrEmpty(outputPath))
            return;

        try
        {
            TimelineExportInfo exportInfo;
            byte[] pngBytes = RenderTimelinePreviewPng(out exportInfo);
            File.WriteAllBytes(outputPath, pngBytes);

            string normalizedOutputPath = Path.GetFullPath(outputPath).Replace('\\', '/');
            string normalizedAssetsPath = Path.GetFullPath(Application.dataPath).Replace('\\', '/');
            if (normalizedOutputPath.StartsWith(normalizedAssetsPath, StringComparison.OrdinalIgnoreCase))
                AssetDatabase.Refresh();

            Debug.Log(string.Format(
                "Exported timeline PNG: {0} ({1}x{2}, {3:0.##} px/s)",
                outputPath,
                exportInfo.width,
                exportInfo.height,
                exportInfo.pixelsPerSecond));
        }
        catch (Exception ex)
        {
            Debug.LogError("Could not export timeline PNG: " + ex.Message);
        }
    }

    private byte[] RenderTimelinePreviewPng(out TimelineExportInfo exportInfo)
    {
        float duration = Mathf.Max(ChartDuration, 1f);
        int maxTextureWidth = Mathf.Clamp(SystemInfo.maxTextureSize, 4096, TimelineExportPreferredMaxWidth);
        int trackHeight = Mathf.RoundToInt(Mathf.Clamp(timelineHeight, 180f, 320f));
        int height = TimelineExportHeaderHeight + trackHeight + TimelineExportFooterHeight;

        float exportPixelsPerSecond = Mathf.Clamp(pixelsPerSecond, 4f, 180f);
        float availableTimelineWidth = Mathf.Max(256f, maxTextureWidth - TimelineExportLeftPadding - TimelineExportRightPadding);
        if (TimelineExportLeftPadding + duration * exportPixelsPerSecond + TimelineExportRightPadding > maxTextureWidth)
            exportPixelsPerSecond = Mathf.Max(0.25f, availableTimelineWidth / duration);

        int width = Mathf.Clamp(
            TimelineExportLeftPadding + Mathf.CeilToInt(duration * exportPixelsPerSecond) + TimelineExportRightPadding,
            512,
            maxTextureWidth);

        exportInfo = new TimelineExportInfo(width, height, exportPixelsPerSecond);

        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.hideFlags = HideFlags.HideAndDontSave;

        Color32[] pixels = new Color32[width * height];
        TimelineFill(pixels, new Color32(9, 9, 12, 255));

        int trackTop = TimelineExportHeaderHeight;
        int trackBottom = trackTop + trackHeight;

        TimelineDrawRect(pixels, width, height, 0, 0, width, TimelineExportHeaderHeight, new Color(0.055f, 0.058f, 0.075f, 1f));
        TimelineDrawRect(pixels, width, height, 0, trackBottom, width, TimelineExportFooterHeight, new Color(0.055f, 0.058f, 0.075f, 1f));
        TimelineDrawRect(pixels, width, height, TimelineExportLeftPadding, trackTop, width - TimelineExportLeftPadding - TimelineExportRightPadding, trackHeight, new Color(0.035f, 0.035f, 0.045f, 1f));

        DrawExportSections(pixels, width, height, trackTop, trackHeight, exportPixelsPerSecond);
        DrawExportGrid(pixels, width, height, trackTop, trackHeight, duration, exportPixelsPerSecond);
        DrawExportLaneGuides(pixels, width, height, trackTop, trackHeight);
        DrawExportTravelBars(pixels, width, height, trackTop, trackHeight, exportPixelsPerSecond);
        DrawExportEvents(pixels, width, height, trackTop, trackHeight, exportPixelsPerSecond);

        TimelineDrawVerticalLine(pixels, width, height, TimelineExportLeftPadding, trackTop, trackBottom, new Color(1f, 1f, 1f, 0.40f), 2);
        TimelineDrawVerticalLine(pixels, width, height, Mathf.RoundToInt(TimelineExportLeftPadding + duration * exportPixelsPerSecond), trackTop, trackBottom, new Color(1f, 1f, 1f, 0.28f), 2);

        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        byte[] pngBytes = texture.EncodeToPNG();
        UnityEngine.Object.DestroyImmediate(texture);
        return pngBytes;
    }

    private void DrawExportSections(Color32[] pixels, int width, int height, int trackTop, int trackHeight, float exportPixelsPerSecond)
    {
        if (!showSections || chart == null || chart.sections == null)
            return;

        foreach (RhythmSection section in chart.sections)
        {
            float sectionStart = Mathf.Max(0f, section.start);
            float sectionEnd = Mathf.Max(sectionStart, section.end);
            int x = Mathf.RoundToInt(TimelineExportLeftPadding + sectionStart * exportPixelsPerSecond);
            int endX = Mathf.RoundToInt(TimelineExportLeftPadding + sectionEnd * exportPixelsPerSecond);
            Color color = GetSectionColor(section.type);
            color.a = Mathf.Max(color.a, 0.22f);
            TimelineDrawRect(pixels, width, height, x, trackTop, Mathf.Max(1, endX - x), trackHeight, color);
        }
    }

    private void DrawExportGrid(Color32[] pixels, int width, int height, int trackTop, int trackHeight, float duration, float exportPixelsPerSecond)
    {
        int stepSeconds = GetExportGridStep(exportPixelsPerSecond);
        int endSecond = Mathf.CeilToInt(duration);
        int majorEvery = Mathf.Max(stepSeconds, stepSeconds * 5);

        for (int second = 0; second <= endSecond; second += stepSeconds)
        {
            int x = Mathf.RoundToInt(TimelineExportLeftPadding + second * exportPixelsPerSecond);
            bool major = second % majorEvery == 0;
            TimelineDrawVerticalLine(
                pixels,
                width,
                height,
                x,
                trackTop,
                trackTop + trackHeight,
                major ? new Color(1f, 1f, 1f, 0.22f) : new Color(1f, 1f, 1f, 0.08f),
                major ? 2 : 1);
        }
    }

    private int GetExportGridStep(float exportPixelsPerSecond)
    {
        if (exportPixelsPerSecond >= 60f)
            return 1;
        if (exportPixelsPerSecond >= 24f)
            return 5;
        if (exportPixelsPerSecond >= 10f)
            return 10;
        return 30;
    }

    private void DrawExportLaneGuides(Color32[] pixels, int width, int height, int trackTop, int trackHeight)
    {
        string[] lanes = { "A_UP", "UP", "A", "A_B", "B", "DOWN", "A_DOWN" };
        for (int i = 0; i < lanes.Length; i++)
        {
            float laneY = trackTop + GetYForType(lanes[i], trackHeight * 0.5f);
            bool centerLane = lanes[i] == "A_B";
            TimelineDrawHorizontalLine(
                pixels,
                width,
                height,
                TimelineExportLeftPadding,
                width - TimelineExportRightPadding,
                Mathf.RoundToInt(laneY),
                centerLane ? new Color(1f, 1f, 1f, 0.30f) : new Color(1f, 1f, 1f, 0.10f),
                centerLane ? 2 : 1);
        }
    }

    private void DrawExportTravelBars(Color32[] pixels, int width, int height, int trackTop, int trackHeight, float exportPixelsPerSecond)
    {
        if (!drawTravelTimeBars || chart == null || chart.events == null)
            return;

        foreach (RhythmEvent rhythmEvent in chart.events)
        {
            if (rhythmEvent.travelTime <= 0f)
                continue;

            int startX = Mathf.RoundToInt(TimelineExportLeftPadding + (rhythmEvent.time - rhythmEvent.travelTime) * exportPixelsPerSecond);
            int endX = Mathf.RoundToInt(TimelineExportLeftPadding + rhythmEvent.time * exportPixelsPerSecond);
            int y = Mathf.RoundToInt(trackTop + GetYForType(rhythmEvent.type, trackHeight * 0.5f));
            TimelineDrawHorizontalLine(pixels, width, height, startX, endX, y, new Color(0f, 1f, 1f, 0.30f), 2);
        }
    }

    private void DrawExportEvents(Color32[] pixels, int width, int height, int trackTop, int trackHeight, float exportPixelsPerSecond)
    {
        if (!HasValidChart())
            return;

        for (int i = 0; i < chart.events.Count; i++)
        {
            RhythmEvent rhythmEvent = chart.events[i];
            int x = Mathf.RoundToInt(TimelineExportLeftPadding + rhythmEvent.time * exportPixelsPerSecond);
            int y = Mathf.RoundToInt(trackTop + GetYForType(rhythmEvent.type, trackHeight * 0.5f));
            int size = Mathf.RoundToInt(markerSize + (showIntensity ? rhythmEvent.intensity * 10f : 0f));
            size = Mathf.Clamp(size, 5, 28);

            Color border = i == selectedEventIndex ? new Color(0f, 1f, 1f, 0.85f) : new Color(0f, 0f, 0f, 0.85f);
            TimelineDrawRect(pixels, width, height, x - size / 2 - 2, y - size / 2 - 2, size + 4, size + 4, border);
            TimelineDrawRect(pixels, width, height, x - size / 2, y - size / 2, size, size, GetColorForType(rhythmEvent.type));
        }
    }

    private static void TimelineFill(Color32[] pixels, Color32 color)
    {
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = color;
    }

    private static void TimelineDrawRect(Color32[] pixels, int width, int height, int x, int y, int rectWidth, int rectHeight, Color color)
    {
        if (rectWidth <= 0 || rectHeight <= 0)
            return;

        int minX = Mathf.Clamp(x, 0, width);
        int maxX = Mathf.Clamp(x + rectWidth, 0, width);
        int minY = Mathf.Clamp(y, 0, height);
        int maxY = Mathf.Clamp(y + rectHeight, 0, height);
        if (minX >= maxX || minY >= maxY)
            return;

        for (int py = minY; py < maxY; py++)
        {
            for (int px = minX; px < maxX; px++)
                TimelineBlendPixel(pixels, width, height, px, py, color);
        }
    }

    private static void TimelineDrawHorizontalLine(Color32[] pixels, int width, int height, int x0, int x1, int y, Color color, int thickness)
    {
        if (x1 < x0)
        {
            int temp = x0;
            x0 = x1;
            x1 = temp;
        }

        TimelineDrawRect(pixels, width, height, x0, y - thickness / 2, x1 - x0 + 1, Mathf.Max(1, thickness), color);
    }

    private static void TimelineDrawVerticalLine(Color32[] pixels, int width, int height, int x, int y0, int y1, Color color, int thickness)
    {
        if (y1 < y0)
        {
            int temp = y0;
            y0 = y1;
            y1 = temp;
        }

        TimelineDrawRect(pixels, width, height, x - thickness / 2, y0, Mathf.Max(1, thickness), y1 - y0 + 1, color);
    }

    private static void TimelineBlendPixel(Color32[] pixels, int width, int height, int x, int y, Color color)
    {
        if (x < 0 || x >= width || y < 0 || y >= height)
            return;

        float alpha = Mathf.Clamp01(color.a);
        int index = (height - 1 - y) * width + x;
        Color32 dst = pixels[index];

        byte srcR = (byte)Mathf.RoundToInt(Mathf.Clamp01(color.r) * 255f);
        byte srcG = (byte)Mathf.RoundToInt(Mathf.Clamp01(color.g) * 255f);
        byte srcB = (byte)Mathf.RoundToInt(Mathf.Clamp01(color.b) * 255f);

        byte r = (byte)Mathf.RoundToInt(srcR * alpha + dst.r * (1f - alpha));
        byte g = (byte)Mathf.RoundToInt(srcG * alpha + dst.g * (1f - alpha));
        byte b = (byte)Mathf.RoundToInt(srcB * alpha + dst.b * (1f - alpha));
        pixels[index] = new Color32(r, g, b, 255);
    }

    private struct TimelineExportInfo
    {
        public int width;
        public int height;
        public float pixelsPerSecond;

        public TimelineExportInfo(int width, int height, float pixelsPerSecond)
        {
            this.width = width;
            this.height = height;
            this.pixelsPerSecond = pixelsPerSecond;
        }
    }
}
#endif
