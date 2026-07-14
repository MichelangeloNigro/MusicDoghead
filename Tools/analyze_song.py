import argparse
import json
import librosa
import numpy as np


def difficulty_settings(difficulty):
    if difficulty == "easy":
        return {
            "min_spacing": 0.65,
            "allowed": ["A", "B"],
            "density": 0.45
        }

    if difficulty == "medium":
        return {
            "min_spacing": 0.42,
            "allowed": ["A", "B", "UP", "DOWN"],
            "density": 0.70
        }

    return {
        "min_spacing": 0.25,
        "allowed": ["A", "B", "UP", "DOWN", "A_UP", "A_DOWN", "B_UP", "B_DOWN"],
        "density": 1.0
    }

def detect_sections(y, sr, duration):
    hop_length = 512

    onset_env = librosa.onset.onset_strength(
        y=y,
        sr=sr,
        hop_length=hop_length
    )

    rms = librosa.feature.rms(
        y=y,
        hop_length=hop_length
    )[0]

    min_len = min(len(onset_env), len(rms))

    onset_env = onset_env[:min_len]
    rms = rms[:min_len]

    frame_times = librosa.frames_to_time(
        np.arange(min_len),
        sr=sr,
        hop_length=hop_length
    )

    onset_norm = onset_env / (np.max(onset_env) + 1e-6)
    rms_norm = rms / (np.max(rms) + 1e-6)

    window_size = 4.0
    sections = []

    t = 0.0

    while t < duration:
        start = t
        end = min(t + window_size, duration)

        mask = (frame_times >= start) & (frame_times < end)

        if not np.any(mask):
            t += window_size
            continue

        avg_onset = float(np.mean(onset_norm[mask]))
        avg_rms = float(np.mean(rms_norm[mask]))
        variance = float(np.var(onset_norm[mask]))

        energy = (avg_onset * 0.55) + (avg_rms * 0.45)

        if energy < 0.18:
            section_type = "calm"
        elif energy > 0.50 and variance > 0.02:
            section_type = "chaotic"
        elif energy > 0.38:
            section_type = "chorus"
        else:
          section_type = "normal"
      
        sections.append({
            "start": round(start, 3),
            "end": round(end, 3),
            "type": section_type,
            "energy": round(energy, 3)
        })

        t += window_size

    return merge_sections(sections)
def merge_sections(sections):
    if not sections:
        return []

    merged = [sections[0]]

    for section in sections[1:]:
        last = merged[-1]

        if section["type"] == last["type"]:
            last["end"] = section["end"]
            last["energy"] = round((last["energy"] + section["energy"]) * 0.5, 3)
        else:
            merged.append(section)

    return merged
def pick_obstacle(allowed, intensity, rng):
    if intensity > 0.75:
        hard_options = [x for x in allowed if "_" in x]
        if hard_options:
            return rng.choice(hard_options)

    return rng.choice(allowed)


def normalize(values):
    values = np.array(values, dtype=float)
    if len(values) == 0:
        return values
    min_v = values.min()
    max_v = values.max()
    if max_v - min_v < 0.00001:
        return np.zeros_like(values)
    return (values - min_v) / (max_v - min_v)


def analyze(input_path, output_path, difficulty, seed):
    settings = difficulty_settings(difficulty)
    rng = np.random.default_rng(seed)

    y, sr = librosa.load(input_path, sr=None, mono=True)

    duration = float(librosa.get_duration(y=y, sr=sr))

    onset_env = librosa.onset.onset_strength(y=y, sr=sr, hop_length=512)

    tempo, beat_frames = librosa.beat.beat_track(
        onset_envelope=onset_env,
        sr=sr,
        hop_length=512,
        units="frames"
    )

    onset_frames = librosa.onset.onset_detect(
        onset_envelope=onset_env,
        sr=sr,
        hop_length=512,
        backtrack=True,
        units="frames"
    )

    all_frames = sorted(set(beat_frames.tolist() + onset_frames.tolist()))
    times = librosa.frames_to_time(all_frames, sr=sr, hop_length=512)

    intensities = []
    for frame in all_frames:
        if frame < len(onset_env):
            intensities.append(onset_env[frame])
        else:
            intensities.append(0)

    intensities = normalize(intensities)

    events = []
    last_time = -999
    previous_type = None
    repeat_count = 0

    for time, intensity in zip(times, intensities):
        if time - last_time < settings["min_spacing"]:
            continue

        if rng.random() > settings["density"]:
            continue

        obstacle_type = pick_obstacle(settings["allowed"], intensity, rng)

        if obstacle_type == previous_type:
            repeat_count += 1
            if repeat_count >= 3:
                alternatives = [x for x in settings["allowed"] if x != obstacle_type]
                if alternatives:
                    obstacle_type = rng.choice(alternatives)
                repeat_count = 0
        else:
            repeat_count = 0

        events.append({
            "time": round(float(time), 3),
            "type": obstacle_type,
            "intensity": round(float(intensity), 3),
            "travelTime": 0.0
        })

        previous_type = obstacle_type
        last_time = time

    sections = detect_sections(y, sr, duration)

    data = {
        "source": input_path,
        "difficulty": difficulty,
        "tempo": float(np.asarray(tempo).flatten()[0]),
        "duration": duration,
        "events": events,
        "sections": sections
    }

    with open(output_path, "w", encoding="utf-8") as f:
        json.dump(data, f, indent=2)

    print(f"Generated {len(events)} events")
    print(f"Generated {len(sections)} sections")
    print(f"Tempo: {data['tempo']:.2f}")
    print(f"Output: {output_path}")
if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--difficulty", choices=["easy", "medium", "hard"], default="easy")
    parser.add_argument("--seed", type=int, default=1234)

    args = parser.parse_args()

    analyze(args.input, args.output, args.difficulty, args.seed)