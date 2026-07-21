#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public partial class RhythmChartTool
{
    private const string ProgressPrefix = "MDH_PROGRESS:";

    private void GenerateChart()
    {
        if (isGenerating)
        {
            UnityEngine.Debug.LogWarning("A rhythm chart is already being generated.");
            return;
        }

        FindGameController();

        if (mp3File == null)
        {
            UnityEngine.Debug.LogError("Select a song AudioClip first.");
            return;
        }

        if (useCustomObstaclePool && string.IsNullOrEmpty(BuildAllowedTypes()))
        {
            UnityEngine.Debug.LogError("Enable at least one obstacle type.");
            return;
        }

        if (useDemucsVocalSeparation && string.IsNullOrWhiteSpace(demucsModel))
        {
            UnityEngine.Debug.LogError("Demucs model cannot be empty. Use htdemucs unless you know you need another model.");
            return;
        }

        string difficulty = difficulties[Mathf.Clamp(difficultyIndex, 0, difficulties.Length - 1)];
        string assetPath = AssetDatabase.GetAssetPath(mp3File);
        string fullInputPath = Path.GetFullPath(assetPath);
        string songName = Path.GetFileNameWithoutExtension(assetPath);
        string outputFolder = Path.Combine(Application.dataPath, "Charts");
        Directory.CreateDirectory(outputFolder);

        string outputPath = Path.Combine(outputFolder, songName + "_" + difficulty + ".json");
        string scriptPath = Path.GetFullPath("Tools/analyze_song.py");

        if (!File.Exists(scriptPath))
        {
            UnityEngine.Debug.LogError("Python script not found: " + scriptPath);
            return;
        }

        StringBuilder arguments = BuildArguments(scriptPath, fullInputPath, outputPath, difficulty);
        generationCommandLine = pythonPath + " " + arguments;
        UnityEngine.Debug.Log("Rhythm chart command line:\n" + generationCommandLine);

        ProcessStartInfo startInfo = new ProcessStartInfo
        {
            FileName = pythonPath,
            Arguments = arguments.ToString(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

        StartGenerationProcess(startInfo, outputPath);
    }

    private void StartGenerationProcess(ProcessStartInfo startInfo, string outputPath)
    {
        generationOutputPath = outputPath;
        generationProgress = 0f;
        generationStatus = "Starting Python";
        generationWasCancelled = false;
        generationStartTime = EditorApplication.timeSinceStartup;

        lock (generationLock)
        {
            pendingGenerationOutput.Clear();
            pendingGenerationErrors.Clear();
        }

        generationLogLines.Clear();
        AddGenerationLog("Starting chart generation...");
        AddGenerationLog("Output: " + outputPath);

        generationProcess = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = false
        };

        generationProcess.OutputDataReceived += (_, e) => QueueGenerationLine(e.Data, false);
        generationProcess.ErrorDataReceived += (_, e) => QueueGenerationLine(e.Data, true);

        try
        {
            isGenerating = true;
            generationProcess.Start();
            generationProcess.BeginOutputReadLine();
            generationProcess.BeginErrorReadLine();

            EditorApplication.update -= UpdateGenerationProcess;
            EditorApplication.update += UpdateGenerationProcess;
            Repaint();
        }
        catch (Exception error)
        {
            isGenerating = false;
            generationStatus = "Failed to start Python";
            generationProgress = 0f;
            UnityEngine.Debug.LogError("Could not start Python chart generation: " + error.Message);
            AddGenerationLog("ERROR: " + error.Message);

            if (generationProcess != null)
            {
                generationProcess.Dispose();
                generationProcess = null;
            }
        }
    }

    private void QueueGenerationLine(string line, bool isError)
    {
        if (string.IsNullOrEmpty(line))
            return;

        lock (generationLock)
        {
            if (isError)
                pendingGenerationErrors.Add(line);
            else
                pendingGenerationOutput.Add(line);
        }
    }

    private void UpdateGenerationProcess()
    {
        DrainGenerationQueues();

        if (!isGenerating || generationProcess == null)
        {
            EditorApplication.update -= UpdateGenerationProcess;
            return;
        }

        if (generationProcess.HasExited)
        {
            FinishGenerationProcess();
            return;
        }

        if (generationProgress < 0.02f && EditorApplication.timeSinceStartup - generationStartTime > 0.25f)
            generationProgress = 0.02f;

        Repaint();
    }

    private void DrainGenerationQueues()
    {
        List<string> outputLines = null;
        List<string> errorLines = null;

        lock (generationLock)
        {
            if (pendingGenerationOutput.Count > 0)
            {
                outputLines = new List<string>(pendingGenerationOutput);
                pendingGenerationOutput.Clear();
            }

            if (pendingGenerationErrors.Count > 0)
            {
                errorLines = new List<string>(pendingGenerationErrors);
                pendingGenerationErrors.Clear();
            }
        }

        if (outputLines != null)
        {
            foreach (string line in outputLines)
                HandleGenerationOutputLine(line);
        }

        if (errorLines != null)
        {
            foreach (string line in errorLines)
                HandleGenerationErrorLine(line);
        }
    }

    private void HandleGenerationOutputLine(string line)
    {
        if (TryConsumeProgressLine(line))
            return;

        AddGenerationLog(line);
        UnityEngine.Debug.Log(line);
    }

    private void HandleGenerationErrorLine(string line)
    {
        AddGenerationLog("ERROR: " + line);
        UnityEngine.Debug.LogWarning(line);
    }

    private bool TryConsumeProgressLine(string line)
    {
        if (!line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
            return false;

        string payload = line.Substring(ProgressPrefix.Length);
        int separator = payload.IndexOf(':');
        if (separator <= 0)
            return true;

        string valueText = payload.Substring(0, separator);
        string message = payload.Substring(separator + 1);

        if (float.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            generationProgress = Mathf.Clamp01(value);

        if (!string.IsNullOrWhiteSpace(message))
            generationStatus = message;

        AddGenerationLog(Mathf.RoundToInt(generationProgress * 100f) + "% - " + generationStatus);
        return true;
    }

    private void FinishGenerationProcess()
    {
        EditorApplication.update -= UpdateGenerationProcess;

        int exitCode = -1;
        try
        {
            generationProcess.WaitForExit();
            DrainGenerationQueues();
            exitCode = generationProcess.ExitCode;
        }
        catch (Exception error)
        {
            AddGenerationLog("ERROR while finishing process: " + error.Message);
            UnityEngine.Debug.LogError("ERROR while finishing process: " + error.Message);
        }

        bool cancelled = generationWasCancelled;

        generationProcess.Dispose();
        generationProcess = null;
        isGenerating = false;

        if (cancelled)
        {
            generationStatus = "Cancelled";
            generationProgress = 0f;
            AddGenerationLog("Generation cancelled.");
            UnityEngine.Debug.LogWarning("Rhythm chart generation cancelled.");
            Repaint();
            return;
        }

        AssetDatabase.Refresh();

        if (exitCode == 0)
        {
            generationProgress = 1f;
            generationStatus = "Done";
            AddGenerationLog("Chart generated: " + generationOutputPath);
            UnityEngine.Debug.Log("Chart generated: " + generationOutputPath);
            AssignGeneratedAssets(generationOutputPath);
        }
        else
        {
            generationStatus = "Failed";
            AddGenerationLog("Python chart generation failed. Exit code: " + exitCode);
            UnityEngine.Debug.LogError("Python chart generation failed. Exit code: " + exitCode);
        }

        Repaint();
    }

    private void CancelGeneration()
    {
        if (!isGenerating || generationProcess == null)
            return;

        generationWasCancelled = true;
        generationStatus = "Cancelling";
        AddGenerationLog("Cancelling chart generation...");

        try
        {
            if (!generationProcess.HasExited)
                generationProcess.Kill();
        }
        catch (Exception error)
        {
            UnityEngine.Debug.LogWarning("Could not kill Python process: " + error.Message);
        }

        Repaint();
    }

    private void AddGenerationLog(string line)
    {
        if (string.IsNullOrEmpty(line))
            return;

        generationLogLines.Add(line);
        while (generationLogLines.Count > MaxGenerationLogLines)
            generationLogLines.RemoveAt(0);
    }

    private StringBuilder BuildArguments(string scriptPath, string fullInputPath, string outputPath, string difficulty)
    {
        RhythmChartGenerationDefaults.AnalyzerOptions analyzerDefaults = RhythmChartGenerationDefaults.GetDefaultAnalyzerOptions();
        StringBuilder arguments = new StringBuilder();
        arguments.Append("-u ");
        arguments.Append("\"").Append(scriptPath).Append("\"");
        arguments.Append(" --input \"").Append(fullInputPath).Append("\"");
        arguments.Append(" --output \"").Append(outputPath).Append("\"");
        arguments.Append(" --difficulty ").Append(difficulty);
        arguments.Append(" --seed ").Append(seed);
        string beatAnalysisMode = useStudioAccuracyMode ? "studio" : (useHighQualityBeatAnalysis ? "full" : "fast");
        string tempoSearchMode = useStudioAccuracyMode ? "studio" : (useAccurateTempoSearch ? "accurate" : "fast");
        arguments.Append(" --beat-analysis-mode ").Append(beatAnalysisMode);
        arguments.Append(" --tempo-search-mode ").Append(tempoSearchMode);
        if (useStudioAccuracyMode)
        {
            arguments.Append(" --beat-tightness ").Append(F(analyzerDefaults.beatTightness));
            arguments.Append(" --tempo-scan-step ").Append(F(analyzerDefaults.tempoScanStep));
            arguments.Append(" --phase-scan-step ").Append(F(analyzerDefaults.phaseScanStep));
        }

        if (useDemucsVocalSeparation)
        {
            string demucsCachePath = Path.GetFullPath(Path.Combine("Library", "RhythmChartDemucsCache"));
            arguments.Append(" --use-demucs");
            arguments.Append(" --demucs-model ").Append(demucsModel.Trim());
            arguments.Append(" --demucs-cache-dir \"").Append(demucsCachePath).Append("\"");
            if (!string.IsNullOrWhiteSpace(demucsDevice))
                arguments.Append(" --demucs-device ").Append(demucsDevice.Trim());
            if (forceDemucsRefresh)
                arguments.Append(" --demucs-refresh");
        }

        float controllerTravelTime = targetController != null ? targetController.travelTime : 2.8f;
        arguments.Append(" --default-travel-time ").Append(F(controllerTravelTime));

        string allowedTypes = useCustomObstaclePool
            ? BuildAllowedTypes()
            : RhythmChartGenerationDefaults.GetAllowedTypesCsv(difficulty);
        arguments.Append(" --allowed-types \"").Append(allowedTypes).Append("\"");
        if (overrideDensity)
            arguments.Append(" --density ").Append(F(density));
        if (overrideMinSpacing)
            arguments.Append(" --min-spacing ").Append(F(minSpacing));
        if (overrideMaxRepeats)
            arguments.Append(" --max-repeats ").Append(maxRepeats);
        if (overrideBeatAlignment)
        {
            arguments.Append(" --beat-alignment ").Append(F(beatAlignment));
            arguments.Append(" --beat-snap-tolerance ").Append(F(beatSnapTolerance));
            arguments.Append(" --grid-subdivision ").Append(gridSubdivision);
        }
        if (overrideTimingOffset)
            arguments.Append(" --timing-offset ").Append(F(timingOffset));
        if (overrideForceTempo)
            arguments.Append(" --force-tempo ").Append(F(forceTempo));
        if (overrideFirstBeat)
            arguments.Append(" --first-beat ").Append(F(firstBeatTime));
        if (overrideTravelTimeVariation)
        {
            arguments.Append(" --travel-time-chance ").Append(F(travelTimeChance));
            arguments.Append(" --travel-time-min ").Append(F(travelTimeMin));
            arguments.Append(" --travel-time-max ").Append(F(travelTimeMax));
        }
        if (overrideRotationVariation)
        {
            arguments.Append(" --rotation-chance ").Append(F(rotationChance));
            arguments.Append(" --rotation-min-degrees ").Append(F(rotationMinDegrees));
            arguments.Append(" --rotation-max-degrees ").Append(F(rotationMaxDegrees));
        }

        return arguments;
    }

    private void AssignGeneratedAssets(string outputPath)
    {
        PersistSourceMetadata();
        if (targetController == null)
            return;

        SerializedObject serializedController = new SerializedObject(targetController);

        if (autoAssignGeneratedChart)
        {
            string assetOutputPath = ToAssetPath(outputPath);
            TextAsset generatedChart = AssetDatabase.LoadAssetAtPath<TextAsset>(assetOutputPath);
            if (generatedChart != null)
                serializedController.FindProperty("chartJson").objectReferenceValue = generatedChart;
            else
                UnityEngine.Debug.LogWarning("Generated chart was not found as a Unity asset: " + assetOutputPath);
        }

        if (autoAssignSongOnController)
        {
            SerializedProperty audioSourceProperty = serializedController.FindProperty("audioSource");
            AudioSource source = audioSourceProperty.objectReferenceValue as AudioSource;
            if (source != null)
            {
                Undo.RecordObject(source, "Assign Rhythm Song");
                source.clip = mp3File;
                EditorUtility.SetDirty(source);
            }
        }

        serializedController.ApplyModifiedProperties();
        EditorUtility.SetDirty(targetController);
    }

    private void PersistSourceMetadata()
    {
        if (mp3File == null || string.IsNullOrWhiteSpace(sourceUrl)) return;
        if (!Uri.TryCreate(sourceUrl.Trim(), UriKind.Absolute, out Uri uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            UnityEngine.Debug.LogWarning("Source URL was not saved because it must use http or https.");
            return;
        }
        bool youtube = uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
                       uri.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                       uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase);
        int updated = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:RhythmChartLibrary"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            RhythmChartLibrary library = AssetDatabase.LoadAssetAtPath<RhythmChartLibrary>(path);
            if (library?.entries == null) continue;
            foreach (RhythmChartLibraryEntry entry in library.entries)
            {
                if (entry == null || entry.song != mp3File) continue;
                entry.metadata ??= new RhythmTrackMetadata();
                entry.metadata.sourceUrl = uri.AbsoluteUri;
                entry.metadata.sourcePlatform = youtube ? "youtube" : "manual";
                updated++;
            }
            if (updated > 0) EditorUtility.SetDirty(library);
        }
        if (updated > 0) AssetDatabase.SaveAssets();
        else UnityEngine.Debug.LogWarning("No RhythmChartLibrary entry using the selected AudioClip was found, so the source URL could not be attached yet.");
    }

    private static string ToAssetPath(string fullPath)
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string normalizedFullPath = Path.GetFullPath(fullPath);

        if (!normalizedFullPath.StartsWith(projectRoot))
            return fullPath;

        string relativePath = normalizedFullPath.Substring(projectRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return relativePath.Replace(Path.DirectorySeparatorChar, '/');
    }
}
#endif
