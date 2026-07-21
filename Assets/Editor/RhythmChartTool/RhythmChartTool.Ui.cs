#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public partial class RhythmChartTool
{
    private void DrawGeneratorHeader()
    {
        Rect rect = GUILayoutUtility.GetRect(10f, 58f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(rect, new Color(0.08f, 0.09f, 0.12f));
        GUI.Label(new Rect(rect.x + 14f, rect.y + 9f, 360f, 22f), "Rhythm Chart Generator", RhythmChartToolUi.TitleStyle);
        GUI.Label(new Rect(rect.x + 15f, rect.y + 32f, 680f, 18f), "Audio-designer workflow: pick song, choose difficulty feel, optionally tune readability, then generate JSON.", RhythmChartToolUi.SubtitleStyle);
    }

    private void DrawSongStep()
    {
        RhythmChartToolUi.BeginCard("1. Song and target");
        mp3File = (AudioClip)EditorGUILayout.ObjectField(Tip("Song AudioClip", "Song Unity asset to analyze. Keep it in Assets/Music."), mp3File, typeof(AudioClip), false);
        sourceUrl = EditorGUILayout.TextField(Tip("Source / YouTube URL", "Optional http/https source saved into matching RhythmChartLibrary metadata."), sourceUrl);
        targetController = (RhythmGameController)EditorGUILayout.ObjectField(Tip("Target Controller", "Optional. Used for default travel time and automatic assignment after generation."), targetController, typeof(RhythmGameController), true);
        pythonPath = EditorGUILayout.TextField(Tip("Python Path", "Python executable used to run Tools/analyze_song.py."), pythonPath);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Find Controller"))
            {
                targetController = null;
                FindGameController();
            }

            if (GUILayout.Button("Use Selected Audio") && Selection.activeObject is AudioClip selectedClip)
                mp3File = selectedClip;
        }
        RhythmChartToolUi.EndCard();
    }

    private void DrawDifficultyStep()
    {
        RhythmChartToolUi.BeginCard("2. Difficulty feel");
        EditorGUI.BeginChangeCheck();
        difficultyIndex = GUILayout.Toolbar(difficultyIndex, new[] { "Easy", "Medium", "Hard" }, GUILayout.Height(34f));
        if (EditorGUI.EndChangeCheck())
            ApplyDifficultyDefaults(false);

        seed = EditorGUILayout.IntField(Tip("Seed", "Repeatable randomness. Same song + settings + seed produce the same chart."), seed);

        EditorGUILayout.HelpBox(GetDifficultyDescription(), MessageType.None);

        if (GUILayout.Button("Reset this difficulty to defaults", GUILayout.Height(28f)))
            ApplyDifficultyDefaults(true);

        RhythmChartToolUi.EndCard();
    }

    private void DrawDesignerControlsStep()
    {
        RhythmChartToolUi.BeginCard("3. Designer controls");
        useCustomObstaclePool = EditorGUILayout.Toggle(Tip("Customize Obstacles", "Off means the difficulty preset controls the obstacle pool."), useCustomObstaclePool);

        using (new EditorGUI.DisabledScope(!useCustomObstaclePool))
        {
            DrawObstacleRow("Basic", ref allowA, "A", ref allowB, "B");
            allowAB = EditorGUILayout.ToggleLeft(Tip("A_B   A + B combo", GetObstacleTooltip("A_B")), allowAB);
            DrawObstacleRow("Directions", ref allowUp, "UP", ref allowDown, "DOWN");
            DrawObstacleRow("A Combos", ref allowAUp, "A_UP", ref allowADown, "A_DOWN");
            DrawObstacleRow("B Combos", ref allowBUp, "B_UP", ref allowBDown, "B_DOWN");
        }

        GUILayout.Space(6f);
        EditorGUILayout.LabelField("Readability", EditorStyles.boldLabel);
        DrawOptionalFloat("Density", "How many pattern notes each section is allowed to use.", ref overrideDensity, ref density, 0f, 1f);
        DrawOptionalFloat("Minimum Spacing", "Minimum seconds between notes. New defaults allow quarter notes on medium and short bursts on hard.", ref overrideMinSpacing, ref minSpacing, 0.05f, 2f);
        DrawOptionalInt("Max Repeats", "Maximum same input repeated in a row.", ref overrideMaxRepeats, ref maxRepeats, 1, 8);

        GUILayout.Space(6f);
        EditorGUILayout.LabelField("Beat sync", EditorStyles.boldLabel);
        useHighQualityBeatAnalysis = EditorGUILayout.Toggle(
            Tip("High Quality Beat Analysis", "Uses percussive separation before beat tracking. Better for dense mixes, but can take much longer. Leave off for fast generation."),
            useHighQualityBeatAnalysis
        );
        useAccurateTempoSearch = EditorGUILayout.Toggle(
            Tip("Accurate Tempo Search", "Slow but more precise. Scans many BPM and beat-start candidates instead of trusting the first automatic tempo. Use this when notes feel off-tempo."),
            useAccurateTempoSearch
        );
        useStudioAccuracyMode = EditorGUILayout.Toggle(
            Tip("Studio Accuracy Mode", "Slowest and most precise. Uses HPSS, mel-band rhythm features, PLP pulse tracking, autocorrelation, and a finer BPM/phase search."),
            useStudioAccuracyMode
        );
        if (useStudioAccuracyMode)
            EditorGUILayout.HelpBox("Studio Accuracy Mode is now a slower smart-chart pass: it uses multi-band accents and a refined BPM/phase search before composing rhythm-game patterns. If it still picks the wrong pulse, enable Force BPM.", MessageType.None);
        else if (useAccurateTempoSearch)
            EditorGUILayout.HelpBox("Accurate Tempo Search is slower and improves BPM/phase. For best generated charts, use Studio Accuracy Mode.", MessageType.None);

        GUILayout.Space(6f);
        EditorGUILayout.LabelField("Stem separation", EditorStyles.boldLabel);
        useDemucsVocalSeparation = EditorGUILayout.Toggle(
            Tip("Use Demucs Vocal Separation", "Runs Demucs first, then generates playable notes mostly from the vocal stem, with drums/bass used as timing support."),
            useDemucsVocalSeparation
        );
        using (new EditorGUI.DisabledScope(!useDemucsVocalSeparation))
        {
            demucsModel = EditorGUILayout.TextField(Tip("Demucs Model", "Use htdemucs unless you know you need another Demucs model."), demucsModel);
            demucsDevice = EditorGUILayout.TextField(Tip("Demucs Device", "Optional. Leave empty for Demucs default. Examples: cuda, cpu."), demucsDevice);
            forceDemucsRefresh = EditorGUILayout.Toggle(Tip("Rebuild Stem Cache", "Forces Demucs to re-separate this song instead of reusing cached stems."), forceDemucsRefresh);
        }
        if (useDemucsVocalSeparation)
            EditorGUILayout.HelpBox("First run can be slow because Demucs separates stems. Later runs reuse Library/RhythmChartDemucsCache unless Rebuild Stem Cache is enabled. Install Demucs in the same Python used above: python -m pip install -U demucs", MessageType.Info);

        overrideBeatAlignment = EditorGUILayout.Toggle(Tip("Override Beat Alignment", "Expose beat-grid snapping controls. Leave off for difficulty defaults."), overrideBeatAlignment);
        using (new EditorGUI.DisabledScope(!overrideBeatAlignment))
        {
            beatAlignment = EditorGUILayout.Slider(Tip("Beat Alignment", "0 keeps raw transient timing; 1 snaps near-grid hits fully onto the beat grid."), beatAlignment, 0f, 1f);
            beatSnapTolerance = EditorGUILayout.Slider(Tip("Snap Tolerance", "Maximum seconds away from the beat grid that can still be pulled into sync."), beatSnapTolerance, 0.02f, 0.25f);
            gridSubdivision = EditorGUILayout.IntSlider(Tip("Grid Subdivision", "1 = beats only, 2 = eighth notes. Use 4 only for testing; it can become unreadable fast."), gridSubdivision, 1, 4);
        }
        DrawOptionalFloat("Timing Offset", "Adds seconds to every chart note. Negative makes notes earlier, positive makes notes later.", ref overrideTimingOffset, ref timingOffset, -0.35f, 0.35f);
        DrawOptionalFloat("Force BPM", "Use this if the detected tempo is wrong. Example: set 120 for a 120 BPM song.", ref overrideForceTempo, ref forceTempo, 60f, 220f);
        DrawOptionalFloat("First Beat Time", "Use with Force BPM if the BPM is right but the beat grid starts too early or late.", ref overrideFirstBeat, ref firstBeatTime, 0f, 5f);

        RhythmChartToolUi.EndCard();
    }

    private void DrawAdvancedStep()
    {
        RhythmChartToolUi.BeginCard("4. Advanced variation");
        showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Show advanced generation controls", true);
        if (showAdvanced)
        {
            overrideTravelTimeVariation = EditorGUILayout.Toggle(Tip("Override Travel Variation", "Custom chance for per-note travelTime overrides."), overrideTravelTimeVariation);
            using (new EditorGUI.DisabledScope(!overrideTravelTimeVariation))
            {
                travelTimeChance = EditorGUILayout.Slider("Travel Chance", travelTimeChance, 0f, 1f);
                travelTimeMin = EditorGUILayout.FloatField("Travel Min", Mathf.Max(0.05f, travelTimeMin));
                travelTimeMax = EditorGUILayout.FloatField("Travel Max", Mathf.Max(travelTimeMin, travelTimeMax));
            }

            GUILayout.Space(5f);
            overrideRotationVariation = EditorGUILayout.Toggle(Tip("Override Rotation", "Custom chance for notes that spawn rotated/upside-down."), overrideRotationVariation);
            using (new EditorGUI.DisabledScope(!overrideRotationVariation))
            {
                rotationChance = EditorGUILayout.Slider("Rotation Chance", rotationChance, 0f, 1f);
                rotationMinDegrees = EditorGUILayout.Slider("Rotation Min", rotationMinDegrees, 0f, 180f);
                rotationMaxDegrees = EditorGUILayout.Slider("Rotation Max", Mathf.Max(rotationMinDegrees, rotationMaxDegrees), rotationMinDegrees, 180f);
            }
        }
        else
        {
            EditorGUILayout.HelpBox("Leave this closed for normal chart generation. Open it only when you want custom travel-time or upside-down note behavior.", MessageType.None);
        }

        RhythmChartToolUi.EndCard();
    }

    private void DrawOutputStep()
    {
        RhythmChartToolUi.BeginCard("5. After generation");
        autoAssignGeneratedChart = EditorGUILayout.Toggle(Tip("Assign Chart To Controller", "Assign generated JSON TextAsset to targetController.chartJson."), autoAssignGeneratedChart);
        autoAssignSongOnController = EditorGUILayout.Toggle(Tip("Assign Song To AudioSource", "Assign selected song to the controller AudioSource."), autoAssignSongOnController);
        RhythmChartToolUi.EndCard();
    }

    private void DrawGenerateFooter()
    {
        using (new EditorGUILayout.VerticalScope(RhythmChartToolUi.CardStyle))
        {
            if (isGenerating || generationLogLines.Count > 0)
                DrawGenerationProgress();

            bool canGenerate = !isGenerating && mp3File != null && (!useCustomObstaclePool || !string.IsNullOrEmpty(BuildAllowedTypes()));
            using (new EditorGUI.DisabledScope(!canGenerate))
            {
                string buttonLabel = isGenerating ? "GENERATING CHART..." : "GENERATE CHART";
                if (GUILayout.Button(buttonLabel, RhythmChartToolUi.PrimaryButtonStyle, GUILayout.Height(42f)))
                    GenerateChart();
            }

            if (!isGenerating && !canGenerate)
                EditorGUILayout.HelpBox(mp3File == null ? "Select a song AudioClip first." : "Enable at least one obstacle type.", MessageType.Warning);
        }
    }

    private void DrawGenerationProgress()
    {
        Rect progressRect = GUILayoutUtility.GetRect(18f, 22f, GUILayout.ExpandWidth(true));
        string progressLabel = Mathf.RoundToInt(generationProgress * 100f) + "% - " + generationStatus;
        EditorGUI.ProgressBar(progressRect, generationProgress, progressLabel);

        using (new EditorGUILayout.HorizontalScope())
        {
            double elapsed = Mathf.Max(0f, (float)(EditorApplication.timeSinceStartup - generationStartTime));
            EditorGUILayout.LabelField("Elapsed: " + elapsed.ToString("0.0") + "s", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();

            if (isGenerating)
            {
                if (GUILayout.Button("Cancel", GUILayout.Width(90f)))
                    CancelGeneration();
            }
            else if (GUILayout.Button("Clear Log", GUILayout.Width(90f)))
            {
                generationLogLines.Clear();
                generationStatus = "Idle";
                generationProgress = 0f;
            }
        }

        showGenerationLog = EditorGUILayout.Foldout(showGenerationLog, "Generation log", true);
        if (showGenerationLog)
        {
            generationLogScroll = EditorGUILayout.BeginScrollView(generationLogScroll, GUILayout.Height(130f));
            foreach (string line in generationLogLines)
                EditorGUILayout.LabelField(line, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndScrollView();
        }

        GUILayout.Space(6f);
    }

    private void DrawObstacleRow(string label, ref bool leftValue, string leftLabel, ref bool rightValue, string rightLabel)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.PrefixLabel(Tip(label, "Allowed obstacle input types."));
            leftValue = EditorGUILayout.ToggleLeft(Tip(leftLabel, GetObstacleTooltip(leftLabel)), leftValue, GUILayout.Width(90f));
            rightValue = EditorGUILayout.ToggleLeft(Tip(rightLabel, GetObstacleTooltip(rightLabel)), rightValue, GUILayout.Width(90f));
        }
    }

    private void DrawOptionalFloat(string label, string tooltip, ref bool enabled, ref float value, float min, float max)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            enabled = EditorGUILayout.Toggle(Tip("", enabled ? "Override enabled." : "Override disabled."), enabled, GUILayout.Width(18f));
            using (new EditorGUI.DisabledScope(!enabled))
                value = EditorGUILayout.Slider(Tip(label, tooltip), value, min, max);
        }
    }

    private void DrawOptionalInt(string label, string tooltip, ref bool enabled, ref int value, int min, int max)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            enabled = EditorGUILayout.Toggle(Tip("", enabled ? "Override enabled." : "Override disabled."), enabled, GUILayout.Width(18f));
            using (new EditorGUI.DisabledScope(!enabled))
                value = EditorGUILayout.IntSlider(Tip(label, tooltip), value, min, max);
        }
    }

    private static GUIContent Tip(string label, string tooltip)
    {
        return new GUIContent(label, tooltip);
    }
}
#endif
