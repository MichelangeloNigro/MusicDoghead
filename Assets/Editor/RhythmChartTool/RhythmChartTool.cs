#if UNITY_EDITOR
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public partial class RhythmChartTool : EditorWindow
{
    private const string DefaultPythonPath = @"C:\Program Files\Python311\python.exe";

    private AudioClip mp3File;
    private string sourceUrl = string.Empty;
    private RhythmGameController targetController;
    private string pythonPath = DefaultPythonPath;
    private int difficultyIndex;
    private readonly string[] difficulties = { "easy", "medium", "hard" };
    private int seed = 1234;

    private bool showAdvanced;
    private bool useCustomObstaclePool;
    private bool allowA = true;
    private bool allowB = true;
    private bool allowAB = true;
    private bool allowUp;
    private bool allowDown;
    private bool allowAUp;
    private bool allowADown;
    private bool allowBUp;
    private bool allowBDown;

    private bool overrideDensity;
    private float density = 0.62f;
    private bool overrideMinSpacing;
    private float minSpacing = 0.36f;
    private bool overrideMaxRepeats;
    private int maxRepeats = 3;

    private bool overrideBeatAlignment;
    private float beatAlignment = 0.94f;
    private float beatSnapTolerance = 0.125f;
    private int gridSubdivision = 2;
    private bool overrideTimingOffset;
    private float timingOffset;
    private bool overrideForceTempo;
    private float forceTempo = 120f;
    private bool overrideFirstBeat;
    private float firstBeatTime;
    private bool useHighQualityBeatAnalysis;
    private bool useAccurateTempoSearch;
    private bool useStudioAccuracyMode = true;
    private bool useDemucsVocalSeparation = true;
    private string demucsModel = RhythmChartGenerationDefaults.DefaultDemucsModel;
    private string demucsDevice = string.Empty;
    private bool forceDemucsRefresh;

    private bool overrideTravelTimeVariation;
    private float travelTimeChance;
    private float travelTimeMin = 1.5f;
    private float travelTimeMax = 2.6f;

    private bool overrideRotationVariation;
    private float rotationChance;
    private float rotationMinDegrees = 120f;
    private float rotationMaxDegrees = 180f;

    private bool autoAssignGeneratedChart = true;
    private bool autoAssignSongOnController = true;
    private Vector2 scroll;

    private bool isGenerating;
    private Process generationProcess;
    private readonly object generationLock = new object();
    private readonly List<string> pendingGenerationOutput = new List<string>();
    private readonly List<string> pendingGenerationErrors = new List<string>();
    private readonly List<string> generationLogLines = new List<string>();
    private Vector2 generationLogScroll;
    private bool showGenerationLog = true;
    private float generationProgress;
    private double generationStartTime;
    private string generationStatus = "Idle";
    private string generationOutputPath;
    private string generationCommandLine;
    private bool generationWasCancelled;
    private const int MaxGenerationLogLines = 120;

    [MenuItem("Tools/Rhythm Game/Chart Generator")]
    public static void Open()
    {
        GetWindow<RhythmChartTool>("Chart Generator");
    }

    private void OnEnable()
    {
        if (string.IsNullOrWhiteSpace(pythonPath) || pythonPath == "python")
            pythonPath = DefaultPythonPath;

        FindGameController();
        ApplyDifficultyDefaults(false);
    }

    private void OnDisable()
    {
        EditorApplication.update -= UpdateGenerationProcess;

        if (isGenerating && generationProcess != null)
        {
            try
            {
                if (!generationProcess.HasExited)
                    generationProcess.Kill();
            }
            catch
            {
                // Ignore cleanup errors while Unity is closing or recompiling scripts.
            }

            generationProcess.Dispose();
            generationProcess = null;
            isGenerating = false;
        }
    }

    private void OnGUI()
    {
        RhythmChartToolUi.EnsureStyles();
        DrawGeneratorHeader();

        scroll = EditorGUILayout.BeginScrollView(scroll);
        DrawSongStep();
        DrawDifficultyStep();
        DrawDesignerControlsStep();
        DrawAdvancedStep();
        DrawOutputStep();
        DrawGenerateFooter();
        EditorGUILayout.EndScrollView();

        ApplyDifficultyDefaults(false);
    }

    private void FindGameController()
    {
        if (targetController != null)
            return;

        targetController = Object.FindAnyObjectByType<RhythmGameController>(FindObjectsInactive.Include);
    }
}
#endif
