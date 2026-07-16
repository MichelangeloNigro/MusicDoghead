"""Generate a MusicDoghead rhythm chart from an audio file.

The generator deliberately separates three jobs:
1. find musically useful note candidates,
2. choose a readable subset for the requested difficulty,
3. describe song-energy sections for camera/scoring changes.

Run ``python Tools/analyze_song.py --help`` to see every designer control.
"""

import argparse
import json
import sys


def progress(value, message):
    """Emit a machine-readable progress line for the Unity editor."""
    print(f"MDH_PROGRESS:{float(value):.3f}:{message}", flush=True)


if "--help" not in sys.argv and "-h" not in sys.argv:
    progress(0.010, "Starting Python and importing audio libraries")

import librosa
import numpy as np


HOP_LENGTH = 512
ALL_OBSTACLE_TYPES = ["A", "B", "A_B", "UP", "DOWN", "A_UP", "A_DOWN", "B_UP", "B_DOWN"]


def difficulty_settings(difficulty):
    """Return sensible defaults; command-line options can override these."""
    presets = {
        "easy": {
            "min_spacing": 0.85,
            "allowed": ["A", "B", "A_B"],
            "density": 0.40,
            # Easy should land on the main pulse as much as possible.
            "beat_alignment": 1.00,
            "beat_snap_tolerance": 0.140,
            "grid_subdivision": 1,
            # Easy never squeezes extra notes into a smaller-than-advertised gap.
            "spacing_relaxation": 1.0,
            "travel_time_chance": 0.0,
            "travel_time_min": 0.0,
            "travel_time_max": 0.0,
            "rotation_chance": 0.0,
            "rotation_min_degrees": 180.0,
            "rotation_max_degrees": 180.0,
            "max_repeats": 3,
        },
        "medium": {
            "min_spacing": 0.44,
            "allowed": ["A", "B", "A_B", "UP", "DOWN"],
            "density": 0.68,
            # Medium can use off-beats, but should still snap most notes to the grid.
            "beat_alignment": 0.94,
            "beat_snap_tolerance": 0.125,
            "grid_subdivision": 2,
            "spacing_relaxation": 0.88,
            "travel_time_chance": 0.16,
            "travel_time_min": 1.65,
            "travel_time_max": 2.45,
            "rotation_chance": 0.12,
            "rotation_min_degrees": 90.0,
            "rotation_max_degrees": 180.0,
            "max_repeats": 2,
        },
        "hard": {
            "min_spacing": 0.25,
            "allowed": ALL_OBSTACLE_TYPES.copy(),
            "density": 1.0,
            # Hard keeps more syncopation while still pulling near-grid hits into place.
            "beat_alignment": 0.84,
            "beat_snap_tolerance": 0.110,
            "grid_subdivision": 4,
            "spacing_relaxation": 0.78,
            "travel_time_chance": 0.34,
            "travel_time_min": 1.25,
            "travel_time_max": 2.85,
            "rotation_chance": 0.38,
            "rotation_min_degrees": 120.0,
            "rotation_max_degrees": 180.0,
            "max_repeats": 2,
        },
    }
    return presets[difficulty].copy()


def normalize(values):
    """Scale values to 0..1 without producing NaN for a flat signal."""
    values = np.asarray(values, dtype=float)
    if values.size == 0:
        return values
    span = values.max() - values.min()
    return np.zeros_like(values) if span < 0.00001 else (values - values.min()) / span


def local_feature(feature, frame, radius=3):
    """Average a few neighboring frames so one noisy sample cannot dominate."""
    start = max(0, frame - radius)
    end = min(len(feature), frame + radius + 1)
    return float(np.mean(feature[start:end])) if end > start else 0.0


def scalar(value, default=0.0):
    """Return a plain float from librosa/numpy values that may be arrays."""
    try:
        array = np.asarray(value, dtype=float).flatten()
        return float(array[0]) if array.size else float(default)
    except Exception:
        return float(default)


def frames_to_times(frames, sr):
    frames = np.asarray(frames, dtype=int)
    if frames.size == 0:
        return np.asarray([], dtype=float)
    return np.asarray(librosa.frames_to_time(frames, sr=sr, hop_length=HOP_LENGTH), dtype=float)


def time_to_frame(time_value, sr, frame_count):
    if frame_count <= 0:
        return 0
    frame = int(round(float(time_value) * sr / HOP_LENGTH))
    return int(np.clip(frame, 0, frame_count - 1))


def estimate_beat_period(tempo, beat_times):
    beat_times = np.asarray(beat_times, dtype=float)
    if beat_times.size >= 2:
        deltas = np.diff(beat_times)
        deltas = deltas[deltas > 0.001]
        if deltas.size > 0:
            return float(np.clip(np.median(deltas), 0.20, 2.50))

    tempo_value = scalar(tempo, 0.0)
    if tempo_value > 0.0:
        return float(np.clip(60.0 / tempo_value, 0.20, 2.50))

    # 120 BPM fallback; only used if beat tracking returns nothing useful.
    return 0.50


def build_beat_grid(beat_frames, tempo, sr, duration, subdivision):
    """Build a musical grid from detected beats and their subdivisions.

    Using the detected beat-to-beat intervals keeps small tempo drift from being
    flattened into a rigid metronome. The fixed period is used only before the
    first detected beat and after the last detected beat.
    """
    subdivision = max(1, int(subdivision))
    beat_times = frames_to_times(beat_frames, sr)
    beat_times = beat_times[(beat_times >= 0.0) & (beat_times <= duration)]
    beat_times = np.unique(np.round(beat_times, 6))
    period = estimate_beat_period(tempo, beat_times)
    step = period / subdivision

    if beat_times.size == 0:
        return np.arange(0.0, duration + 0.0001, step, dtype=float)

    grid = []

    pre_time = float(beat_times[0] - step)
    while pre_time >= 0.0:
        grid.append(pre_time)
        pre_time -= step

    if beat_times.size >= 2:
        for index in range(beat_times.size - 1):
            start = float(beat_times[index])
            end = float(beat_times[index + 1])
            interval = end - start
            if interval <= 0.0:
                continue
            for sub_index in range(subdivision):
                grid_time = start + interval * (sub_index / subdivision)
                if 0.0 <= grid_time <= duration:
                    grid.append(grid_time)
        grid.append(float(beat_times[-1]))
    else:
        grid.append(float(beat_times[0]))

    post_time = float(beat_times[-1] + step)
    while post_time <= duration:
        grid.append(post_time)
        post_time += step

    return np.asarray(sorted(set(round(value, 6) for value in grid)), dtype=float)


def nearest_grid_time(time_value, grid_times):
    """Return the nearest beat-grid time and absolute distance in seconds."""
    if grid_times is None or len(grid_times) == 0:
        return float(time_value), float("inf")

    index = int(np.searchsorted(grid_times, time_value))
    choices = []
    if index < len(grid_times):
        choices.append(float(grid_times[index]))
    if index > 0:
        choices.append(float(grid_times[index - 1]))

    closest = min(choices, key=lambda value: abs(value - time_value))
    return closest, abs(closest - float(time_value))


def beat_grid_score(distance, tolerance):
    if not np.isfinite(distance) or tolerance <= 0.0:
        return 0.0
    return float(np.clip(1.0 - (distance / tolerance), 0.0, 1.0))


def extract_beat_signal(y, mode):
    """Return the signal used for beat tracking.

    Fast mode skips HPSS because that step can take a long time on full songs.
    Full mode separates the percussive layer and can improve beat detection on
    dense mixes, but it is intentionally opt-in from the Unity tool.
    """
    if mode == "fast":
        return y

    try:
        _, percussive = librosa.effects.hpss(y)
        if np.max(np.abs(percussive)) > 0.00001:
            return percussive
    except Exception as error:
        print(f"Beat analysis fallback: percussive extraction failed: {error}", flush=True)

    return y


def run_beat_tracker(onset_env, sr, args):
    """Run librosa beat tracking while tolerating older/newer librosa signatures."""
    kwargs = {
        "onset_envelope": onset_env,
        "sr": sr,
        "hop_length": HOP_LENGTH,
        "units": "frames",
        "tightness": args.beat_tightness,
        "trim": False,
    }
    if args.force_tempo is not None:
        kwargs["bpm"] = args.force_tempo

    try:
        return librosa.beat.beat_track(**kwargs)
    except TypeError:
        # Older librosa versions may not support bpm/trim/tightness together.
        kwargs.pop("bpm", None)
        kwargs.pop("trim", None)
        try:
            return librosa.beat.beat_track(**kwargs)
        except TypeError:
            kwargs.pop("tightness", None)
            return librosa.beat.beat_track(**kwargs)


def summarize_event_grid_alignment(events, beat_grid_times, timing_offset, tolerance):
    if not events or beat_grid_times is None or len(beat_grid_times) == 0:
        return None

    distances = []
    for event in events:
        song_time = float(event["time"]) - float(timing_offset)
        _, distance = nearest_grid_time(song_time, beat_grid_times)
        if np.isfinite(distance):
            distances.append(distance)

    if not distances:
        return None

    distances = np.asarray(distances, dtype=float)
    return {
        "within_tolerance": int(np.count_nonzero(distances <= tolerance)),
        "total": int(len(distances)),
        "mean_ms": float(np.mean(distances) * 1000.0),
        "max_ms": float(np.max(distances) * 1000.0),
    }


def parse_allowed_types(value):
    if value is None or value.strip() == "":
        return None

    allowed = []
    for raw_type in value.split(","):
        obstacle_type = raw_type.strip().upper()
        if not obstacle_type:
            continue
        if obstacle_type not in ALL_OBSTACLE_TYPES:
            raise ValueError(
                f"Unknown obstacle type '{obstacle_type}'. Valid values: {', '.join(ALL_OBSTACLE_TYPES)}"
            )
        if obstacle_type not in allowed:
            allowed.append(obstacle_type)

    return allowed


def build_candidates(onset_env, rms, beat_frames, onset_frames, beat_grid_times, sr, settings):
    """Combine beats and transients, then score how close each point is to the beat grid.

    The previous version only gave beats a small fixed bonus. That meant a loud
    transient slightly between beats could outrank the real pulse. This version
    makes grid alignment a first-class score and gently snaps near-grid points to
    the nearest beat/subdivision.
    """
    beat_set = {int(frame) for frame in beat_frames}
    onset_set = {int(frame) for frame in onset_frames}
    frames = sorted(beat_set | onset_set)
    onset_norm = normalize(onset_env)
    rms_norm = normalize(rms)
    candidates = []
    snap_tolerance = float(settings["beat_snap_tolerance"])
    snap_strength = float(settings["beat_alignment"])

    for frame in frames:
        onset = local_feature(onset_norm, frame)
        energy = local_feature(rms_norm, frame)
        is_beat = frame in beat_set
        is_onset = frame in onset_set
        source_time = float(librosa.frames_to_time(frame, sr=sr, hop_length=HOP_LENGTH))
        closest_grid_time, grid_distance = nearest_grid_time(source_time, beat_grid_times)
        grid_score = beat_grid_score(grid_distance, snap_tolerance)
        if is_beat:
            grid_score = max(grid_score, 1.0)

        should_snap = grid_distance <= snap_tolerance and snap_strength > 0.0
        aligned_time = source_time
        if should_snap:
            aligned_time = source_time + (closest_grid_time - source_time) * snap_strength

        # Weighting is intentionally more rhythmic than before: attacks still
        # matter, but the chosen note should explain the song pulse to the player.
        importance = (0.35 * onset) + (0.20 * energy) + (0.35 * grid_score) + (0.10 if is_beat else 0.0)
        if is_beat and is_onset:
            importance += 0.12
        elif is_onset and grid_score >= 0.75:
            importance += 0.05

        # A huge crash/fill that is nowhere near the grid can still appear, but
        # it no longer wins too often over the beat.
        if grid_score <= 0.0 and not is_beat:
            importance *= 0.55

        candidates.append({
            "time": float(aligned_time),
            "sourceTime": float(source_time),
            "intensity": float(np.clip((onset * 0.70) + (energy * 0.30), 0.0, 1.0)),
            "importance": float(np.clip(importance, 0.0, 1.0)),
            "gridScore": float(np.clip(grid_score, 0.0, 1.0)),
            "gridDistance": float(grid_distance) if np.isfinite(grid_distance) else 999.0,
            "snappedToGrid": bool(should_snap and abs(aligned_time - source_time) > 0.0005),
            "isBeat": bool(is_beat),
            "isOnset": bool(is_onset),
        })

    return candidates


def pick_obstacle(allowed, intensity, rng):
    """Reserve combination inputs for strong moments instead of using them evenly."""
    combo_options = [value for value in allowed if "_" in value]
    simple_options = [value for value in allowed if "_" not in value]

    if combo_options and intensity > 0.70 and rng.random() < intensity:
        return str(rng.choice(combo_options))

    if simple_options:
        return str(rng.choice(simple_options))

    return str(rng.choice(allowed))


def get_event_travel_time(settings, default_travel_time, intensity, rng):
    chance = settings["travel_time_chance"]
    if chance <= 0.0 or rng.random() > chance:
        return 0.0

    minimum = settings["travel_time_min"]
    maximum = settings["travel_time_max"]
    if maximum <= 0.0 or maximum < minimum:
        return 0.0

    # Stronger moments are allowed to be more surprising, but still readable.
    random_time = float(rng.uniform(minimum, maximum))
    biased_time = float(np.interp(intensity, [0.0, 1.0], [default_travel_time, random_time]))
    if abs(biased_time - default_travel_time) < 0.05:
        return 0.0

    return round(biased_time, 3)


def get_event_rotation(settings, intensity, rng):
    chance = settings["rotation_chance"]
    if chance <= 0.0 or rng.random() > chance * max(0.35, intensity):
        return False, 0.0

    minimum = settings["rotation_min_degrees"]
    maximum = settings["rotation_max_degrees"]
    degrees = float(rng.uniform(minimum, maximum))

    # Mostly upside-down, with occasional tilted variants when the designer allows a range.
    if maximum >= 180.0 and rng.random() < 0.65:
        degrees = 180.0

    if rng.random() < 0.5:
        degrees *= -1.0

    return True, round(degrees, 3)


def make_event(candidate, obstacle_type, settings, args, rng, duration):
    rotate_on_approach, spawn_rotation_degrees = get_event_rotation(
        settings,
        candidate["intensity"],
        rng,
    )

    event_time = float(np.clip(candidate["time"] + args.timing_offset, 0.0, duration))

    return {
        "time": round(event_time, 3),
        "type": obstacle_type,
        "intensity": round(candidate["intensity"], 3),
        "travelTime": get_event_travel_time(settings, args.default_travel_time, candidate["intensity"], rng),
        "rotateOnApproach": rotate_on_approach,
        "spawnRotationDegrees": spawn_rotation_degrees,
    }


def assign_obstacle_types(selected_candidates, settings, rng):
    typed_candidates = []
    previous_type = None
    repeat_count = 0

    for candidate in selected_candidates:
        obstacle_type = pick_obstacle(settings["allowed"], candidate["intensity"], rng)
        if obstacle_type == previous_type:
            repeat_count += 1
            if repeat_count >= settings["max_repeats"]:
                alternatives = [value for value in settings["allowed"] if value != obstacle_type]
                if alternatives:
                    obstacle_type = str(rng.choice(alternatives))
                repeat_count = 0
        else:
            repeat_count = 0

        typed_candidates.append((candidate, obstacle_type))
        previous_type = obstacle_type

    return typed_candidates



def estimate_spacing_capacity(candidates, min_spacing):
    """Return how many candidates can fit if spacing is enforced in time order.

    This is used only for honest debug output and for capping the target count.
    It prevents logs like "target 408" when the actual detected candidate
    timestamps only allow around 281 readable notes.
    """
    if not candidates:
        return 0

    count = 0
    last_time = -999.0
    for candidate in sorted(candidates, key=lambda value: value["time"]):
        if candidate["time"] - last_time >= min_spacing:
            count += 1
            last_time = candidate["time"]
    return count

def create_events(candidates, settings, duration, args, rng):
    """Select a readable target amount instead of hoping random thresholds keep enough notes.

    The old version used a per-candidate threshold. On quieter MP3s, every easy
    candidate could fall below that threshold, producing a valid but empty chart.
    This version first computes roughly how many notes the difficulty should have,
    then picks the strongest readable candidates with spacing enforced.
    """
    playable_end = max(args.lead_in, duration - args.lead_out)
    playable_duration = max(0.0, playable_end - args.lead_in)
    playable_candidates = [
        candidate for candidate in candidates
        if args.lead_in <= candidate["time"] <= playable_end
    ]

    if not playable_candidates:
        return []

    maximum_by_duration = max(1, int(playable_duration / settings["min_spacing"]))
    strict_candidate_capacity = estimate_spacing_capacity(playable_candidates, settings["min_spacing"])
    relaxed_spacing = settings["min_spacing"] * settings["spacing_relaxation"]
    relaxed_candidate_capacity = estimate_spacing_capacity(playable_candidates, relaxed_spacing)
    desired_count = int(round(maximum_by_duration * settings["density"]))
    target_count = int(np.clip(
        desired_count,
        1,
        max(1, min(maximum_by_duration, len(playable_candidates), relaxed_candidate_capacity))
    ))

    # Rank by musical usefulness, with a small seeded variation so repeated runs
    # with different seeds do not feel identical.
    ranked_candidates = []
    for candidate in playable_candidates:
        score = (
            candidate["importance"] * args.importance_weight
            + candidate["intensity"] * 0.12
            + rng.random() * (1.0 - args.importance_weight)
        )
        ranked_candidates.append((score, candidate))

    ranked_candidates.sort(key=lambda item: item[0], reverse=True)

    selected = []
    for _, candidate in ranked_candidates:
        if all(abs(candidate["time"] - chosen["time"]) >= settings["min_spacing"] for chosen in selected):
            selected.append(candidate)
            if len(selected) >= target_count:
                break

    # If the strict pass could not reach the target, relax spacing a little.
    # This prevents 0-note charts while still keeping easy charts readable.
    if len(selected) < target_count:
        for _, candidate in ranked_candidates:
            if candidate in selected:
                continue
            if all(abs(candidate["time"] - chosen["time"]) >= relaxed_spacing for chosen in selected):
                selected.append(candidate)
                if len(selected) >= target_count:
                    break

    selected.sort(key=lambda candidate: candidate["time"])
    typed_candidates = assign_obstacle_types(selected, settings, rng)
    return [make_event(candidate, obstacle_type, settings, args, rng, duration) for candidate, obstacle_type in typed_candidates]

def make_section_windows(duration, section_window):
    windows = []
    start = 0.0
    while start < duration:
        end = min(start + section_window, duration)
        windows.append((start, end))
        start = end
    return windows


def frame_time_mask(frame_count, sr, start, end):
    frame_times = librosa.frames_to_time(
        np.arange(frame_count),
        sr=sr,
        hop_length=HOP_LENGTH,
    )
    return (frame_times >= start) & (frame_times < end)


def mean_in_window(values, sr, start, end):
    mask = frame_time_mask(len(values), sr, start, end)
    return float(np.mean(values[mask])) if np.any(mask) else 0.0


def peak_in_window(values, sr, start, end):
    mask = frame_time_mask(len(values), sr, start, end)
    return float(np.max(values[mask])) if np.any(mask) else 0.0


def build_audio_section_scores(onset_env, rms, sr, duration, args):
    """Score sections from the song itself, not from how many notes were generated.

    This avoids the previous problem where hard charts made almost everything
    become chorus just because many notes were selected. RMS measures sustained
    loudness, onset measures attacks/drums, and peak onset catches big hits.
    """
    onset_norm = normalize(onset_env)
    rms_norm = normalize(rms)
    windows = make_section_windows(duration, args.section_window)
    raw_scores = []

    for start, end in windows:
        rms_mean = mean_in_window(rms_norm, sr, start, end)
        onset_mean = mean_in_window(onset_norm, sr, start, end)
        onset_peak = peak_in_window(onset_norm, sr, start, end)

        # Loudness is the main driver. Attacks and peaks help identify drops,
        # fills, and strong transitions without letting note density dominate.
        score = (rms_mean * 0.58) + (onset_mean * 0.27) + (onset_peak * 0.15)
        raw_scores.append(score)

    scores = normalize(np.asarray(raw_scores, dtype=float))
    return windows, scores


def label_audio_sections(windows, scores):
    if len(windows) == 0:
        return []

    # If the song is almost flat, do not invent fake calm/chaotic sections.
    if float(np.max(scores) - np.min(scores)) < 0.08:
        return [
            {"start": round(start, 3), "end": round(end, 3), "type": "normal", "energy": round(float(score), 3)}
            for (start, end), score in zip(windows, scores)
        ]

    calm_cut = float(np.quantile(scores, 0.24))
    chorus_cut = float(np.quantile(scores, 0.62))
    chaotic_cut = float(np.quantile(scores, 0.88))

    sections = []
    for (start, end), score in zip(windows, scores):
        if score <= calm_cut:
            section_type = "calm"
        elif score <= chorus_cut:
            section_type = "normal"
        elif score <= chaotic_cut:
            section_type = "chorus"
        else:
            section_type = "chaotic"

        sections.append({
            "start": round(start, 3),
            "end": round(end, 3),
            "type": section_type,
            "energy": round(float(np.clip(score, 0.0, 1.0)), 3),
        })

    return sections


def detect_sections(onset_env, rms, sr, duration, args):
    """Cover the song with audio-energy sections and merge equal neighbors."""
    windows, scores = build_audio_section_scores(onset_env, rms, sr, duration, args)
    return merge_sections(label_audio_sections(windows, scores))


def merge_sections(sections):
    """Combine neighboring labels while weighting energy by their durations."""
    if not sections:
        return []
    merged = [sections[0].copy()]
    for section in sections[1:]:
        previous = merged[-1]
        if section["type"] != previous["type"]:
            merged.append(section.copy())
            continue

        previous_duration = previous["end"] - previous["start"]
        section_duration = section["end"] - section["start"]
        total_duration = previous_duration + section_duration
        previous["energy"] = round(
            ((previous["energy"] * previous_duration) + (section["energy"] * section_duration))
            / max(0.001, total_duration),
            3,
        )
        previous["end"] = section["end"]
    return merged


def apply_overrides(settings, args):
    if args.allowed_types is not None:
        settings["allowed"] = parse_allowed_types(args.allowed_types)
    if not settings["allowed"]:
        raise ValueError("At least one obstacle type must be allowed.")

    numeric_overrides = {
        "min_spacing": args.min_spacing,
        "density": args.density,
        "travel_time_chance": args.travel_time_chance,
        "travel_time_min": args.travel_time_min,
        "travel_time_max": args.travel_time_max,
        "rotation_chance": args.rotation_chance,
        "rotation_min_degrees": args.rotation_min_degrees,
        "rotation_max_degrees": args.rotation_max_degrees,
        "max_repeats": args.max_repeats,
        "beat_alignment": args.beat_alignment,
        "beat_snap_tolerance": args.beat_snap_tolerance,
        "grid_subdivision": args.grid_subdivision,
    }

    for name, value in numeric_overrides.items():
        if value is not None:
            settings[name] = value


def analyze(args):
    progress(0.030, "Preparing chart settings")
    settings = difficulty_settings(args.difficulty)
    apply_overrides(settings, args)

    rng = np.random.default_rng(args.seed)

    progress(0.060, "Loading audio file")
    y, sr = librosa.load(args.input, sr=None, mono=True)
    duration = float(librosa.get_duration(y=y, sr=sr))
    progress(0.150, f"Loaded audio: {duration:.1f}s at {sr} Hz")

    if args.beat_analysis_mode == "full":
        progress(0.200, "Extracting percussive layer for high-quality beat tracking")
    else:
        progress(0.200, "Using fast beat analysis")
    beat_signal = extract_beat_signal(y, args.beat_analysis_mode)

    progress(0.360, "Measuring onset strength and song energy")
    onset_env = librosa.onset.onset_strength(y=beat_signal, sr=sr, hop_length=HOP_LENGTH)
    rms = librosa.feature.rms(y=y, hop_length=HOP_LENGTH)[0]

    progress(0.480, "Tracking tempo and beats")
    tempo, beat_frames = run_beat_tracker(onset_env, sr, args)

    progress(0.580, "Detecting musical attacks and building beat grid")
    onset_frames = librosa.onset.onset_detect(
        onset_envelope=onset_env,
        sr=sr,
        hop_length=HOP_LENGTH,
        backtrack=True,
        units="frames",
    )
    beat_grid_times = build_beat_grid(
        beat_frames,
        tempo,
        sr,
        duration,
        settings["grid_subdivision"],
    )

    progress(0.680, "Scoring beat-aligned note candidates")
    candidates = build_candidates(onset_env, rms, beat_frames, onset_frames, beat_grid_times, sr, settings)

    progress(0.760, "Selecting readable notes for difficulty")
    events = create_events(candidates, settings, duration, args, rng)

    progress(0.840, "Detecting song energy sections")
    sections = detect_sections(onset_env, rms, sr, duration, args)
    data = {
        "source": args.input,
        "difficulty": args.difficulty,
        "tempo": scalar(tempo),
        "duration": duration,
        "events": events,
        "sections": sections,
    }

    progress(0.930, "Writing chart JSON")
    with open(args.output, "w", encoding="utf-8") as output_file:
        json.dump(data, output_file, indent=2)

    progress(0.970, "Building generation summary")
    section_summary = ", ".join(
        f"{section['type']} {section['start']:.1f}-{section['end']:.1f}s"
        for section in sections
    )
    custom_events = sum(event["travelTime"] > 0.0 or event["rotateOnApproach"] for event in events)
    alignment_summary = summarize_event_grid_alignment(
        events,
        beat_grid_times,
        args.timing_offset,
        settings["beat_snap_tolerance"],
    )
    playable_end = max(args.lead_in, duration - args.lead_out)
    playable_candidates = [
        candidate for candidate in candidates
        if args.lead_in <= candidate["time"] <= playable_end
    ]
    playable_duration = max(0.0, playable_end - args.lead_in)
    maximum_by_duration = max(1, int(playable_duration / settings["min_spacing"])) if playable_duration > 0 else 0
    desired_events = int(round(maximum_by_duration * settings["density"])) if playable_candidates else 0
    strict_capacity = estimate_spacing_capacity(playable_candidates, settings["min_spacing"])
    relaxed_spacing = settings["min_spacing"] * settings["spacing_relaxation"]
    relaxed_capacity = estimate_spacing_capacity(playable_candidates, relaxed_spacing)
    capped_target = min(desired_events, maximum_by_duration, len(playable_candidates), relaxed_capacity) if playable_candidates else 0
    print(f"Generated final chart events: {len(events)}")
    print(f"Raw musical points found in the song: {len(candidates)}")
    print(f"Musical points kept after quiet windows: {len(playable_candidates)}")
    print(
        f"Desired event count: {desired_events} "
        f"= playable duration {playable_duration:.2f}s / spacing {settings['min_spacing']:.2f}s * density {settings['density']:.2f}"
    )
    print(
        f"Readable musical-point limit: {strict_capacity} with strict spacing, "
        f"{relaxed_capacity} with the difficulty's minimum fallback spacing of {relaxed_spacing:.2f}s"
    )
    print(f"Final target after available-point/readability limits: {capped_target}")
    print(f"Difficulty preset: {args.difficulty}")
    print(f"Allowed obstacles: {', '.join(settings['allowed'])}")
    print(f"Minimum spacing between selected events: {settings['min_spacing']:.2f}s")
    print(f"Density multiplier: {settings['density']:.2f}")
    print(
        f"Beat grid: {len(beat_frames)} detected beats, {len(beat_grid_times)} grid points, "
        f"subdivision {settings['grid_subdivision']}"
    )
    print(
        f"Beat alignment: strength {settings['beat_alignment']:.2f}, "
        f"snap tolerance {settings['beat_snap_tolerance'] * 1000.0:.0f}ms, "
        f"chart timing offset {args.timing_offset * 1000.0:.0f}ms"
    )
    if alignment_summary is not None:
        print(
            f"Final event grid alignment: {alignment_summary['within_tolerance']}/{alignment_summary['total']} "
            f"within tolerance, average error {alignment_summary['mean_ms']:.1f}ms, "
            f"max error {alignment_summary['max_ms']:.1f}ms"
        )
    print(f"Events with special travel time or rotation: {custom_events}")
    print(f"Quiet windows with no notes: first {args.lead_in:.2f}s, last {args.lead_out:.2f}s")
    print(f"Generated {len(sections)} sections: {section_summary}")
    print(f"Tempo: {data['tempo']:.2f}")
    print(f"Output: {args.output}")
    progress(1.000, "Done")


def build_parser():
    parser = argparse.ArgumentParser(
        description="Analyze a song and generate a customizable MusicDoghead JSON chart."
    )
    parser.add_argument("--input", required=True, help="Source audio file.")
    parser.add_argument("--output", required=True, help="Destination JSON chart.")
    parser.add_argument("--difficulty", choices=["easy", "medium", "hard"], default="easy")
    parser.add_argument("--seed", type=int, default=1234, help="Repeatable obstacle variation.")

    selection = parser.add_argument_group("note selection")
    selection.add_argument("--lead-in", type=float, default=2.0, help="Seconds without notes at song start.")
    selection.add_argument("--lead-out", type=float, default=1.5, help="Seconds without notes at song end.")
    selection.add_argument("--min-spacing", type=float, default=None, help="Override difficulty spacing in seconds.")
    selection.add_argument("--density", type=float, default=None, help="Override note density from 0 to 1.")
    selection.add_argument("--importance-weight", type=float, default=0.82, help="How strongly musical cues beat randomness (0..1).")
    selection.add_argument("--max-repeats", type=int, default=None, help="Maximum repeated obstacle type before forcing variety.")
    selection.add_argument(
        "--allowed-types",
        default=None,
        help="Comma-separated obstacle list. Valid: A,B,A_B,UP,DOWN,A_UP,A_DOWN,B_UP,B_DOWN.",
    )

    timing = parser.add_argument_group("beat and timing alignment")
    timing.add_argument(
        "--beat-alignment",
        type=float,
        default=None,
        help="How strongly near-grid candidates are snapped to the beat grid (0 keeps raw onset time, 1 fully snaps).",
    )
    timing.add_argument(
        "--beat-snap-tolerance",
        type=float,
        default=None,
        help="Maximum seconds from the beat grid for snap/scoring. Typical: 0.09-0.15.",
    )
    timing.add_argument(
        "--grid-subdivision",
        type=int,
        default=None,
        help="Beat grid slots per beat. 1 = beats only, 2 = eighth notes, 4 = sixteenth notes.",
    )
    timing.add_argument(
        "--timing-offset",
        type=float,
        default=0.0,
        help="Seconds added to every final event. Negative moves the chart earlier; positive moves it later.",
    )
    timing.add_argument("--beat-tightness", type=float, default=100.0, help="How strictly beat tracking follows a steady tempo.")
    timing.add_argument("--force-tempo", type=float, default=None, help="Optional BPM override if automatic tempo picks the wrong pulse.")
    timing.add_argument(
        "--beat-analysis-mode",
        choices=["fast", "full"],
        default="fast",
        help="fast skips slow percussive separation; full can improve beat tracking on dense mixes but takes longer.",
    )

    presentation = parser.add_argument_group("visual/timing diversity")
    presentation.add_argument("--default-travel-time", type=float, default=2.8, help="Unity default travel time used when events keep travelTime at 0.")
    presentation.add_argument("--travel-time-chance", type=float, default=None, help="Chance that an event gets a custom non-default travelTime.")
    presentation.add_argument("--travel-time-min", type=float, default=None, help="Minimum custom travelTime.")
    presentation.add_argument("--travel-time-max", type=float, default=None, help="Maximum custom travelTime.")
    presentation.add_argument("--rotation-chance", type=float, default=None, help="Chance that an event spawns rotated/upside-down.")
    presentation.add_argument("--rotation-min-degrees", type=float, default=None, help="Minimum absolute spawn rotation.")
    presentation.add_argument("--rotation-max-degrees", type=float, default=None, help="Maximum absolute spawn rotation.")

    sections = parser.add_argument_group("song sections")
    sections.add_argument("--section-window", type=float, default=4.0, help="Seconds examined per audio-energy window. Sections are based on song loudness/onsets, not note count.")
    return parser


def validate_args(parser, args):
    for name in ("lead_in", "lead_out", "section_window"):
        if getattr(args, name) < 0.0:
            parser.error(f"--{name.replace('_', '-')} cannot be negative")
    if args.section_window <= 0.0:
        parser.error("--section-window must be greater than zero")
    for name in ("density", "importance_weight", "travel_time_chance", "rotation_chance", "beat_alignment"):
        value = getattr(args, name)
        if value is not None and not 0.0 <= value <= 1.0:
            parser.error(f"--{name.replace('_', '-')} must be between 0 and 1")
    if args.min_spacing is not None and args.min_spacing <= 0.0:
        parser.error("--min-spacing must be greater than zero")
    if args.beat_snap_tolerance is not None and args.beat_snap_tolerance <= 0.0:
        parser.error("--beat-snap-tolerance must be greater than zero")
    if args.grid_subdivision is not None and not 1 <= args.grid_subdivision <= 8:
        parser.error("--grid-subdivision must be between 1 and 8")
    if args.beat_tightness <= 0.0:
        parser.error("--beat-tightness must be greater than zero")
    if args.force_tempo is not None and args.force_tempo <= 0.0:
        parser.error("--force-tempo must be greater than zero")
    if args.max_repeats is not None and args.max_repeats < 1:
        parser.error("--max-repeats must be at least 1")
    if args.default_travel_time <= 0.0:
        parser.error("--default-travel-time must be greater than zero")
    travel_min = args.travel_time_min
    travel_max = args.travel_time_max
    if travel_min is not None and travel_min <= 0.0:
        parser.error("--travel-time-min must be greater than zero")
    if travel_max is not None and travel_max <= 0.0:
        parser.error("--travel-time-max must be greater than zero")
    if travel_min is not None and travel_max is not None and travel_max < travel_min:
        parser.error("--travel-time-max must be greater than or equal to --travel-time-min")
    if args.rotation_min_degrees is not None and args.rotation_min_degrees < 0.0:
        parser.error("--rotation-min-degrees cannot be negative")
    if args.rotation_max_degrees is not None and args.rotation_max_degrees < 0.0:
        parser.error("--rotation-max-degrees cannot be negative")
    if (
        args.rotation_min_degrees is not None
        and args.rotation_max_degrees is not None
        and args.rotation_max_degrees < args.rotation_min_degrees
    ):
        parser.error("--rotation-max-degrees must be greater than or equal to --rotation-min-degrees")
    try:
        parse_allowed_types(args.allowed_types)
    except ValueError as error:
        parser.error(str(error))


if __name__ == "__main__":
    argument_parser = build_parser()
    parsed_args = argument_parser.parse_args()
    validate_args(argument_parser, parsed_args)
    analyze(parsed_args)
