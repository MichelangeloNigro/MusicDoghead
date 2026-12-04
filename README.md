# MusicDoghead

MusicDoghead is a Unity rhythm-game prototype. Match incoming obstacles to the beat with single keys or two-key combinations. The project includes the tools I built to turn a song into a first-pass chart, edit it on a timeline, and playtest it in the same scene.

## Try it in Unity

There is no standalone build on [GitHub Releases](https://github.com/MichelangeloNigro/MusicDoghead/releases) yet. To play from source:

1. Install **Unity 6000.5.3f1** through Unity Hub, and install Git LFS.
2. Clone the repository and fetch the binary assets. The audio and other binary files are tracked with Git LFS; a ZIP may contain pointer files instead of the assets.

   ```bash
   git lfs install
   git clone https://github.com/MichelangeloNigro/MusicDoghead.git
   cd MusicDoghead
   git lfs pull
   ```

3. Add the cloned folder in Unity Hub. Open [SampleScene](Assets/Scenes/SampleScene.unity), press **Play**, and focus the **Game** view. The scene starts automatically and is set up to use the included [easy chart](Assets/Charts/qm_easy.json). Python is not needed for this step.

| Obstacle | Key |
| --- | --- |
| A / B | `Z` / `X` |
| UP / DOWN | `↑` / `↓` |
| A or B + a direction | Hold one of the two keys and press the other |

The included easy chart uses A and B. The chart generator adds directions on medium and two-key combinations on hard.

## Make and playtest a chart

1. Install Python 3 and run `python -m pip install librosa numpy` in the Python environment you want Unity to use.
2. Import an MP3 into Unity. Open **Tools → Rhythm Game → Chart Generator**, select the clip, set **Python Path** to the interpreter with those packages, and choose a difficulty and seed. **Generate Chart** writes `Assets/Charts/<song>_<difficulty>.json`.
3. Open **Tools → Rhythm Game → Track Visualizer** and load the JSON. Edit obstacle types, hit times, intensity, travel times, and song sections on the timeline, then click **Save Chart**.
4. To playtest a new chart, assign its JSON to **Chart Json** on the scene's **RhythmGameController**, and assign the matching clip to the controller's linked **Audio Source**. In Play Mode, the visualizer can link to the running controller to follow and scrub the song.

## Code highlights

- **[RhythmGameController](Assets/Scripts/Runtime/RhythmGameController.cs):** Uses the audio playback position as the song clock. It spawns obstacles early enough to reach the hit point at their chart timestamps, then judges inputs against configurable timing windows.
- **[RhythmScoreSystem](Assets/Scripts/Runtime/RhythmScoreSystem.cs):** Keeps scoring separate from obstacle movement and input. Timing, streaks, and song sections feed into scoring.
- **[Track Visualizer](Assets/Editor/RhytmTrackVisualizer.cs) and [Python analyzer](Tools/analyze_song.py):** The analyzer uses tempo and onset analysis to propose obstacle events and song sections. The visualizer lets me tune that output by hand. Both the editor and the game use the same JSON chart format.

## Assets

*Vib-Ribbon* was an inspiration. The project contains prototype audio assets, including a folder labeled `Vib-Ribbon`; their inclusion does not grant redistribution rights. Use only audio you have permission to distribute in any public build.
