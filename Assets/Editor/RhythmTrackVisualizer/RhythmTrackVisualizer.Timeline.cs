#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public partial class RhythmTrackVisualizer
{
    private void DrawTimeline(Rect viewportRect)
    {
        if (!HasValidChart())
            return;

        viewportRect.height = Mathf.Max(180f, viewportRect.height - 8f);
        float previousTimelineHeight = timelineHeight;
        timelineHeight = viewportRect.height;
        float duration = Mathf.Max(ChartDuration, 1f);
        float contentWidth = duration * pixelsPerSecond + 240f;
        Rect contentRect = new Rect(0f, 0f, contentWidth, viewportRect.height);

        // Do not auto-scroll from ordinary repaint/mouse-move events.
        // Playhead focus is driven by playback/runtime updates and explicit scrubbing only.
        if (isPlaying && autoScroll && draggedEventIndex == -1)
            AutoScrollToPlayhead(viewportRect, contentRect);

        timelineScrollPosition = GUI.BeginScrollView(viewportRect, timelineScrollPosition, contentRect);

        DrawTimelineBackground(contentRect);
        DrawSections(contentRect);
        DrawTimeGrid(contentRect, duration);
        DrawTrackLine(contentRect);
        DrawTravelTimeBars(contentRect);
        DrawEvents(contentRect);
        DrawPlayhead(contentRect);
        HandleTimelineInput(contentRect);

        GUI.EndScrollView();
        timelineHeight = previousTimelineHeight;
    }

    private void HandleTimelineInput(Rect contentRect)
    {
        Event e = Event.current;
        if (e == null)
            return;

        if (e.type != EventType.MouseMove && e.type != EventType.MouseDown && e.type != EventType.MouseDrag && e.type != EventType.MouseUp)
            return;

        Vector2 mousePosition = e.mousePosition;
        UpdateHoveredEvent(mousePosition);

        if (hoveredEventIndex >= 0 && hoveredEventIndex < chart.events.Count)
            EditorGUIUtility.AddCursorRect(GetEventRect(chart.events[hoveredEventIndex]), MouseCursor.MoveArrow);

        if (e.type == EventType.MouseDown && e.button == 0)
        {
            if (hoveredEventIndex >= 0)
            {
                selectedEventIndex = hoveredEventIndex;
                selectedSectionIndex = -1;
                draggedEventIndex = hoveredEventIndex;
                dragOffsetTime = chart.events[draggedEventIndex].time - MouseXToTime(mousePosition.x);
                e.Use();
            }
            else if (contentRect.Contains(mousePosition))
            {
                int sectionIndex = FindSectionAtPosition(mousePosition);
                if (sectionIndex >= 0 && e.shift)
                {
                    selectedSectionIndex = sectionIndex;
                    selectedEventIndex = -1;
                    e.Use();
                }
                else
                {
                    AddEventAtPosition(mousePosition);
                    e.Use();
                }
            }
        }

        if (e.type == EventType.MouseDrag && e.button == 0 && draggedEventIndex >= 0)
        {
            float newTime = MouseXToTime(mousePosition.x) + dragOffsetTime;
            newTime = Mathf.Clamp(newTime, 0f, Mathf.Max(chart.duration, GetLastEventTime() + 1f));
            chart.events[draggedEventIndex].time = RoundTime(newTime);
            e.Use();
            Repaint();
        }

        if (e.type == EventType.MouseUp && e.button == 0 && draggedEventIndex >= 0)
        {
            draggedEventIndex = -1;
            SortEvents();
            e.Use();
            Repaint();
        }

        if (e.type == EventType.MouseDown && e.button == 1 && hoveredEventIndex >= 0)
        {
            RemoveEvent(hoveredEventIndex);
            e.Use();
        }
    }

    private void UpdateHoveredEvent(Vector2 mousePosition)
    {
        Event e = Event.current;
        if (e.type == EventType.MouseDown || e.type == EventType.MouseDrag || e.type == EventType.MouseUp)
        {
            hoveredEventIndex = FindEventAtPosition(mousePosition);
            lastHoverMousePosition = mousePosition;
            lastHoverCheckTime = EditorApplication.timeSinceStartup;
            return;
        }

        if (e.type != EventType.MouseMove)
            return;

        double now = EditorApplication.timeSinceStartup;
        bool mouseMovedEnough = Vector2.Distance(mousePosition, lastHoverMousePosition) > 4f;
        bool enoughTimePassed = now - lastHoverCheckTime >= HoverCheckInterval;
        if (!mouseMovedEnough && !enoughTimePassed)
            return;

        lastHoverMousePosition = mousePosition;
        lastHoverCheckTime = now;
        hoveredEventIndex = FindEventAtPosition(mousePosition);
    }

    private void AddEventAtPosition(Vector2 mousePosition)
    {
        AddEventAtTime(MouseXToTime(mousePosition.x));
    }

    private void AddEventAtTime(float time)
    {
        if (chart == null)
            return;

        if (chart.events == null)
            chart.events = new System.Collections.Generic.List<RhythmEvent>();

        time = RoundTime(Mathf.Clamp(time, 0f, Mathf.Max(ChartDuration, 0.001f)));
        RhythmEvent newEvent = new RhythmEvent
        {
            time = time,
            type = selectedObstacleType,
            intensity = 1f,
            travelTime = defaultNewEventTravelTime,
            rotateOnApproach = false,
            spawnRotationDegrees = 180f
        };

        chart.events.Add(newEvent);
        SortEvents();
        selectedEventIndex = chart.events.IndexOf(newEvent);
        selectedSectionIndex = -1;
        JumpToTime(time);
        Repaint();
    }

    private void DuplicateSelectedEvent()
    {
        if (selectedEventIndex < 0 || chart == null || chart.events == null || selectedEventIndex >= chart.events.Count)
            return;

        RhythmEvent source = chart.events[selectedEventIndex];
        RhythmEvent copy = new RhythmEvent
        {
            time = RoundTime(source.time + 0.250f),
            type = source.type,
            intensity = source.intensity,
            travelTime = source.travelTime,
            rotateOnApproach = source.rotateOnApproach,
            spawnRotationDegrees = source.spawnRotationDegrees
        };

        chart.events.Add(copy);
        SortEvents();
        selectedEventIndex = chart.events.IndexOf(copy);
        selectedSectionIndex = -1;
        Repaint();
    }

    private void RemoveEvent(int index)
    {
        if (chart == null || chart.events == null || index < 0 || index >= chart.events.Count)
            return;

        chart.events.RemoveAt(index);
        draggedEventIndex = -1;
        hoveredEventIndex = -1;
        selectedEventIndex = -1;
        Repaint();
    }

    private int FindEventAtPosition(Vector2 mousePosition)
    {
        if (!HasValidChart())
            return -1;

        float mouseTime = MouseXToTime(mousePosition.x);
        float searchWindow = Mathf.Max(0.08f, 22f / pixelsPerSecond);

        for (int i = chart.events.Count - 1; i >= 0; i--)
        {
            RhythmEvent rhythmEvent = chart.events[i];
            float timeDiff = rhythmEvent.time - mouseTime;
            if (timeDiff < -searchWindow)
                break;
            if (timeDiff > searchWindow)
                continue;

            Rect rect = GetEventRect(rhythmEvent);
            Rect expanded = new Rect(rect.x - 6f, rect.y - 6f, rect.width + 12f, rect.height + 12f);
            if (expanded.Contains(mousePosition))
                return i;
        }

        return -1;
    }

    private int FindSectionAtPosition(Vector2 mousePosition)
    {
        if (chart == null || chart.sections == null)
            return -1;

        float time = MouseXToTime(mousePosition.x);
        for (int i = 0; i < chart.sections.Count; i++)
        {
            RhythmSection section = chart.sections[i];
            if (time >= section.start && time <= section.end)
                return i;
        }

        return -1;
    }

    private void AddSectionAtTime(float time)
    {
        if (chart.sections == null)
            chart.sections = new System.Collections.Generic.List<RhythmSection>();

        RhythmSection section = new RhythmSection
        {
            start = Mathf.Max(0f, time),
            end = Mathf.Min(Mathf.Max(0.1f, ChartDuration), time + 8f),
            type = "normal",
            energy = 0.5f
        };

        chart.sections.Add(section);
        selectedSectionIndex = chart.sections.Count - 1;
        selectedEventIndex = -1;
        Repaint();
    }

    private Rect GetEventRect(RhythmEvent rhythmEvent)
    {
        float centerY = timelineHeight * 0.5f;
        float x = rhythmEvent.time * pixelsPerSecond;
        float y = GetYForType(rhythmEvent.type, centerY);
        float size = markerSize + (showIntensity ? rhythmEvent.intensity * 10f : 0f);
        return new Rect(x - size * 0.5f, y - size * 0.5f, size, size);
    }

    private float MouseXToTime(float mouseX)
    {
        return mouseX / pixelsPerSecond;
    }

    private float RoundTime(float time)
    {
        return Mathf.Round(time * 1000f) / 1000f;
    }

    private void SortEvents()
    {
        if (chart == null || chart.events == null)
            return;

        chart.events.Sort((a, b) => a.time.CompareTo(b.time));
    }

    private void SortSections()
    {
        if (chart == null || chart.sections == null)
            return;

        chart.sections.Sort((a, b) => a.start.CompareTo(b.start));
    }

    private void AutoScrollToPlayhead(Rect viewportRect, Rect contentRect)
    {
        float playheadX = currentTime * pixelsPerSecond;
        float minVisible = timelineScrollPosition.x + viewportRect.width * 0.12f;
        float maxVisible = timelineScrollPosition.x + viewportRect.width * 0.88f;

        if (playheadX >= minVisible && playheadX <= maxVisible)
            return;

        float targetX = playheadX - viewportRect.width * 0.35f;
        targetX = Mathf.Clamp(targetX, 0f, Mathf.Max(0f, contentRect.width - viewportRect.width));
        timelineScrollPosition.x = Mathf.Lerp(timelineScrollPosition.x, targetX, 0.25f);
    }

    private void FocusPlayheadInTimeline(bool instant, bool force)
    {
        if (!force && !autoScroll)
            return;

        float viewportWidth = Mathf.Max(260f, position.width - 24f);
        float contentWidth = Mathf.Max(viewportWidth, ChartDuration * pixelsPerSecond + 240f);
        float playheadX = currentTime * pixelsPerSecond;

        float minVisible = timelineScrollPosition.x + viewportWidth * 0.12f;
        float maxVisible = timelineScrollPosition.x + viewportWidth * 0.88f;
        if (!force && playheadX >= minVisible && playheadX <= maxVisible)
            return;

        float targetX = Mathf.Clamp(
            playheadX - viewportWidth * 0.35f,
            0f,
            Mathf.Max(0f, contentWidth - viewportWidth));

        timelineScrollPosition.x = instant
            ? targetX
            : Mathf.Lerp(timelineScrollPosition.x, targetX, 0.25f);
    }
}
#endif
