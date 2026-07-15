"""Generate a MusicDoghead rhythm chart from an audio file.

The generator deliberately separates three jobs:
1. find musically useful note candidates,
2. choose a readable subset for the requested difficulty,
3. describe song-energy sections for camera/scoring changes.

Run ``python Tools/analyze_song.py --help`` to see every designer control.
"""

import argparse
import json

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


def build_candidates(onset_env, rms, beat_frames, onset_frames, sr):
    """Combine beats and transients, then assign each candidate musical importance.

    Onsets are good for drums and attacks. Beats keep charts playable when a song
    has smooth sounds with weak attacks. A candidate that is both gets a bonus.
    """
    beat_set = {int(frame) for frame in beat_frames}
    onset_set = {int(frame) for frame in onset_frames}
    frames = sorted(beat_set | onset_set)
    onset_norm = normalize(onset_env)
    rms_norm = normalize(rms)
    candidates = []

    for frame in frames:
        onset = local_feature(onset_norm, frame)
        energy = local_feature(rms_norm, frame)
        is_beat = frame in beat_set
        is_onset = frame in onset_set

        importance = (0.55 * onset) + (0.20 * energy) + (0.15 if is_beat else 0.0)
        if is_beat and is_onset:
            importance += 0.10

        candidates.append({
            "time": float(librosa.frames_to_time(frame, sr=sr, hop_length=HOP_LENGTH)),
            "intensity": float(np.clip((onset * 0.7) + (energy * 0.3), 0.0, 1.0)),
            "importance": float(np.clip(importance, 0.0, 1.0)),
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


def make_event(candidate, obstacle_type, settings, args, rng):
    rotate_on_approach, spawn_rotation_degrees = get_event_rotation(
        settings,
        candidate["intensity"],
        rng,
    )

    return {
        "time": round(candidate["time"], 3),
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
    return [make_event(candidate, obstacle_type, settings, args, rng) for candidate, obstacle_type in typed_candidates]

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
    }

    for name, value in numeric_overrides.items():
        if value is not None:
            settings[name] = value


def analyze(args):
    settings = difficulty_settings(args.difficulty)
    apply_overrides(settings, args)

    rng = np.random.default_rng(args.seed)
    y, sr = librosa.load(args.input, sr=None, mono=True)
    duration = float(librosa.get_duration(y=y, sr=sr))
    onset_env = librosa.onset.onset_strength(y=y, sr=sr, hop_length=HOP_LENGTH)
    rms = librosa.feature.rms(y=y, hop_length=HOP_LENGTH)[0]
    tempo, beat_frames = librosa.beat.beat_track(
        onset_envelope=onset_env, sr=sr, hop_length=HOP_LENGTH, units="frames"
    )
    onset_frames = librosa.onset.onset_detect(
        onset_envelope=onset_env,
        sr=sr,
        hop_length=HOP_LENGTH,
        backtrack=True,
        units="frames",
    )

    candidates = build_candidates(onset_env, rms, beat_frames, onset_frames, sr)
    events = create_events(candidates, settings, duration, args, rng)
    sections = detect_sections(onset_env, rms, sr, duration, args)
    data = {
        "source": args.input,
        "difficulty": args.difficulty,
        "tempo": float(np.asarray(tempo).flatten()[0]),
        "duration": duration,
        "events": events,
        "sections": sections,
    }

    with open(args.output, "w", encoding="utf-8") as output_file:
        json.dump(data, output_file, indent=2)

    section_summary = ", ".join(
        f"{section['type']} {section['start']:.1f}-{section['end']:.1f}s"
        for section in sections
    )
    custom_events = sum(event["travelTime"] > 0.0 or event["rotateOnApproach"] for event in events)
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
    print(f"Events with special travel time or rotation: {custom_events}")
    print(f"Quiet windows with no notes: first {args.lead_in:.2f}s, last {args.lead_out:.2f}s")
    print(f"Generated {len(sections)} sections: {section_summary}")
    print(f"Tempo: {data['tempo']:.2f}")
    print(f"Output: {args.output}")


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
    for name in ("density", "importance_weight", "travel_time_chance", "rotation_chance"):
        value = getattr(args, name)
        if value is not None and not 0.0 <= value <= 1.0:
            parser.error(f"--{name.replace('_', '-')} must be between 0 and 1")
    if args.min_spacing is not None and args.min_spacing <= 0.0:
        parser.error("--min-spacing must be greater than zero")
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
