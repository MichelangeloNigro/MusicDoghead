"""Generate a MusicDoghead rhythm chart from an audio file.

Hierarchical Demucs stem-lane charting.

Each input is still tied to a Demucs stem, but stems are no longer treated
as equal note generators. Vocals are the lead lane, accompaniment is used
mostly when vocals leave space, drums/bass are accents, calm sections are
thinned hard, and long same-input runs are broken by dropping weak filler.

Default semantic mapping when the lanes are available:

  A    -> vocals
  B    -> strongest non-vocal stem, usually other/guitar
  UP   -> next strongest non-vocal stem, usually drums
  DOWN -> remaining non-vocal stem, usually bass
"""

from __future__ import annotations

import argparse
import json
import math
import os
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, Iterable, List, Optional, Sequence, Tuple


def progress(value: float, message: str) -> None:
    print(f"MDH_PROGRESS:{float(value):.3f}:{message}", flush=True)


if "--help" not in sys.argv and "-h" not in sys.argv:
    progress(0.010, "Starting Python and importing audio libraries")

import librosa
import numpy as np
from scipy.signal import find_peaks

HOP_LENGTH = 512
LOAD_SR = 22050
ALL_OBSTACLE_TYPES = ["A", "B", "A_B", "UP", "DOWN", "A_UP", "A_DOWN", "B_UP", "B_DOWN"]
BASIC_TYPES = ["A", "B", "UP", "DOWN"]
COMBO_BY_PAIR = {
    frozenset(("A", "B")): "A_B",
    frozenset(("A", "UP")): "A_UP",
    frozenset(("A", "DOWN")): "A_DOWN",
    frozenset(("B", "UP")): "B_UP",
    frozenset(("B", "DOWN")): "B_DOWN",
}


@dataclass
class FeaturePack:
    y: np.ndarray
    sr: int
    duration: float
    frame_times: np.ndarray
    novelty: np.ndarray
    onset: np.ndarray
    low_flux: np.ndarray
    mid_flux: np.ndarray
    high_flux: np.ndarray
    mfcc_flux: np.ndarray
    rms: np.ndarray
    raw_rms: float


@dataclass
class TempoResult:
    bpm: float
    detected_bpm: float
    beat_period: float
    beat_anchor: float
    bar_anchor: float
    confidence: float
    candidates: List[Tuple[float, float, float]]


@dataclass
class Candidate:
    time: float
    lane: str
    stem: str
    score: float
    intensity: float
    beat_score: float
    beat_distance: float
    slot: int
    is_combo: bool = False
    combo_sources: str = ""


# -----------------------------------------------------------------------------
# Helpers
# -----------------------------------------------------------------------------


def scalar(value, default: float = 0.0) -> float:
    try:
        array = np.asarray(value, dtype=float).flatten()
        return float(array[0]) if array.size else float(default)
    except Exception:
        return float(default)


def robust_normalize(values: Sequence[float], low_q: float = 5.0, high_q: float = 95.0) -> np.ndarray:
    values = np.asarray(values, dtype=float)
    if values.size == 0:
        return values
    values = np.nan_to_num(values, nan=0.0, posinf=0.0, neginf=0.0)
    lo = float(np.percentile(values, low_q))
    hi = float(np.percentile(values, high_q))
    span = hi - lo
    if span < 1e-8:
        return np.zeros_like(values, dtype=float)
    return np.clip((values - lo) / span, 0.0, 1.0)


def smooth(values: Sequence[float], radius: int = 1) -> np.ndarray:
    values = np.asarray(values, dtype=float)
    if values.size == 0 or radius <= 0:
        return values
    kernel = np.ones(radius * 2 + 1, dtype=float)
    kernel /= np.sum(kernel)
    return np.convolve(values, kernel, mode="same")


def positive_flux(matrix: np.ndarray) -> np.ndarray:
    if matrix.size == 0:
        return np.zeros(0, dtype=float)
    diff = np.diff(matrix, axis=1, prepend=matrix[:, :1])
    return np.maximum(diff, 0.0).mean(axis=0)


def sample_feature(feature: Sequence[float], frame_times: np.ndarray, times: Sequence[float]) -> np.ndarray:
    feature = np.asarray(feature, dtype=float)
    times = np.asarray(times, dtype=float)
    if feature.size == 0 or times.size == 0:
        return np.zeros(times.shape, dtype=float)
    return np.interp(times, frame_times[: feature.size], feature, left=0.0, right=0.0)


def parse_allowed_types(value: Optional[str]) -> Optional[List[str]]:
    if value is None or value.strip() == "":
        return None
    allowed: List[str] = []
    for raw_type in value.split(","):
        obstacle_type = raw_type.strip().upper()
        if not obstacle_type:
            continue
        if obstacle_type not in ALL_OBSTACLE_TYPES:
            raise ValueError(f"Unknown obstacle type '{obstacle_type}'. Valid values: {', '.join(ALL_OBSTACLE_TYPES)}")
        if obstacle_type not in allowed:
            allowed.append(obstacle_type)
    return allowed


def quote_for_log(value: object) -> str:
    text = str(value)
    if not text:
        return '""'
    if any(ch.isspace() for ch in text) or any(ch in text for ch in ['"', "'"]):
        return '"' + text.replace('"', '\\"') + '"'
    return text


def clamp01(value: float) -> float:
    return float(np.clip(float(value), 0.0, 1.0))


def min_feature_length(features: Iterable[FeaturePack]) -> int:
    lengths = []
    for feature in features:
        lengths.extend([
            len(feature.frame_times),
            len(feature.novelty),
            len(feature.onset),
            len(feature.low_flux),
            len(feature.mid_flux),
            len(feature.high_flux),
            len(feature.mfcc_flux),
            len(feature.rms),
        ])
    return min(lengths) if lengths else 0


def trim_feature(feature: FeaturePack, length: int) -> FeaturePack:
    return FeaturePack(
        y=feature.y,
        sr=feature.sr,
        duration=feature.duration,
        frame_times=feature.frame_times[:length],
        novelty=feature.novelty[:length],
        onset=feature.onset[:length],
        low_flux=feature.low_flux[:length],
        mid_flux=feature.mid_flux[:length],
        high_flux=feature.high_flux[:length],
        mfcc_flux=feature.mfcc_flux[:length],
        rms=feature.rms[:length],
        raw_rms=feature.raw_rms,
    )


# -----------------------------------------------------------------------------
# Difficulty
# -----------------------------------------------------------------------------


def difficulty_settings(difficulty: str) -> Dict[str, object]:
    presets = {
        "easy": {
            "allowed": ["A", "B", "A_B"],
            "density": 0.44,
            "min_spacing": 0.70,
            "lane_spacing": 0.85,
            "global_spacing": 0.52,
            "max_repeats": 2,
            "combo_chance": 0.10,
            "beat_alignment": 0.18,
            "beat_snap_tolerance": 0.085,
            "grid_subdivision": 2,
        },
        "medium": {
            "allowed": ["A", "B", "A_B", "UP", "DOWN"],
            "density": 0.52,
            "min_spacing": 0.40,
            "lane_spacing": 0.62,
            "global_spacing": 0.32,
            "max_repeats": 2,
            "combo_chance": 0.14,
            "beat_alignment": 0.14,
            "beat_snap_tolerance": 0.075,
            "grid_subdivision": 2,
        },
        "hard": {
            "allowed": ["A", "B", "A_B", "UP", "DOWN", "A_UP", "A_DOWN", "B_UP", "B_DOWN"],
            "density": 0.64,
            "min_spacing": 0.26,
            "lane_spacing": 0.44,
            "global_spacing": 0.22,
            "max_repeats": 2,
            "combo_chance": 0.14,
            "beat_alignment": 0.12,
            "beat_snap_tolerance": 0.065,
            "grid_subdivision": 4,
        },
    }
    return presets[difficulty].copy()


def apply_overrides(settings: Dict[str, object], args: argparse.Namespace) -> None:
    allowed = parse_allowed_types(args.allowed_types)
    if allowed is not None:
        settings["allowed"] = allowed
    if not settings.get("allowed"):
        raise ValueError("At least one obstacle type must be allowed.")
    overrides = {
        "min_spacing": args.min_spacing,
        "density": args.density,
        "max_repeats": args.max_repeats,
        "beat_alignment": args.beat_alignment,
        "beat_snap_tolerance": args.beat_snap_tolerance,
        "grid_subdivision": args.grid_subdivision,
        "travel_time_chance": args.travel_time_chance,
        "travel_time_min": args.travel_time_min,
        "travel_time_max": args.travel_time_max,
        "rotation_chance": args.rotation_chance,
        "rotation_min_degrees": args.rotation_min_degrees,
        "rotation_max_degrees": args.rotation_max_degrees,
    }
    for name, value in overrides.items():
        if value is not None:
            settings[name] = value

    # Keep old --min-spacing useful by making it also tighten the global gate.
    if args.min_spacing is not None:
        settings["global_spacing"] = min(float(args.min_spacing), float(settings.get("global_spacing", args.min_spacing)))


# -----------------------------------------------------------------------------
# Loading / Demucs
# -----------------------------------------------------------------------------


def load_audio(path: str, sr: int = LOAD_SR) -> Tuple[np.ndarray, int, float]:
    progress(0.060, "Loading audio file")
    y, used_sr = librosa.load(path, sr=sr, mono=True)
    duration = float(librosa.get_duration(y=y, sr=used_sr))
    return np.asarray(y, dtype=np.float32), int(used_sr), duration


def load_audio_at_sr(path: str, sr: int, target_length: Optional[int] = None) -> np.ndarray:
    y, _ = librosa.load(path, sr=sr, mono=True)
    y = np.asarray(y, dtype=np.float32)
    if target_length is not None:
        if len(y) < target_length:
            y = np.pad(y, (0, target_length - len(y)))
        elif len(y) > target_length:
            y = y[:target_length]
    return y


def expected_demucs_dir(input_path: str, cache_dir: str, model: str) -> Path:
    return Path(cache_dir) / model / Path(input_path).stem


def locate_demucs_stems(input_path: str, cache_dir: str, model: str) -> Dict[str, str]:
    manual = {}
    return manual


def find_cached_demucs_stems(input_path: str, cache_dir: str, model: str) -> Dict[str, str]:
    root = Path(cache_dir) / model
    expected = expected_demucs_dir(input_path, cache_dir, model)
    candidates: List[Path] = []
    if expected.exists():
        candidates.append(expected)
    if root.exists():
        input_stem = Path(input_path).stem.lower()
        for candidate in root.iterdir():
            if candidate.is_dir() and candidate not in candidates:
                if candidate.name.lower() == input_stem or input_stem in candidate.name.lower() or candidate.name.lower() in input_stem:
                    candidates.append(candidate)
        for candidate in root.iterdir():
            if candidate.is_dir() and candidate not in candidates:
                candidates.append(candidate)

    names = ["vocals", "drums", "bass", "other", "no_vocals"]
    for candidate in candidates:
        paths = {name: str(candidate / f"{name}.wav") for name in names if (candidate / f"{name}.wav").exists()}
        if "vocals" in paths and ("drums" in paths or "other" in paths or "bass" in paths or "no_vocals" in paths):
            return paths
    return {}


def run_demucs_if_needed(input_path: str, args: argparse.Namespace) -> Dict[str, str]:
    manual_paths = {
        "vocals": args.stem_vocals,
        "drums": args.stem_drums,
        "bass": args.stem_bass,
        "other": args.stem_other,
    }
    manual_paths = {name: path for name, path in manual_paths.items() if path and Path(path).exists()}
    if manual_paths:
        if "vocals" not in manual_paths:
            raise RuntimeError("Manual stem paths were provided but --stem-vocals is missing or not found.")
        progress(0.110, "Using manual stem paths")
        return manual_paths

    cache_dir = args.demucs_cache_dir or str(Path(args.output).with_suffix("").parent / "_demucs_cache")
    model = args.demucs_model.strip() if args.demucs_model else "htdemucs"
    existing = find_cached_demucs_stems(input_path, cache_dir, model)
    if existing and not args.demucs_refresh:
        progress(0.110, "Using cached Demucs stems")
        return existing

    Path(cache_dir).mkdir(parents=True, exist_ok=True)
    progress(0.090, "Running Demucs source separation")
    command = [sys.executable, "-m", "demucs", "-n", model, "--out", cache_dir]
    if args.demucs_device:
        command.extend(["-d", args.demucs_device])
    if args.demucs_shifts is not None:
        command.extend(["--shifts", str(args.demucs_shifts)])
    command.append(input_path)
    print("Demucs command: " + " ".join(quote_for_log(part) for part in command), flush=True)

    try:
        process = subprocess.Popen(
            command,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            encoding="utf-8",
            errors="replace",
            bufsize=1,
        )
    except FileNotFoundError as error:
        raise RuntimeError("Could not start Python/Demucs. Check the Python path used by Unity.") from error

    assert process.stdout is not None
    for raw_line in process.stdout:
        line = raw_line.strip()
        if not line:
            continue
        if "%|" in line or "it/s" in line:
            continue
        print("Demucs: " + line, flush=True)

    return_code = process.wait()
    if return_code != 0:
        raise RuntimeError(
            "Demucs failed. Install it in this same Python environment with: "
            f"{quote_for_log(sys.executable)} -m pip install -U demucs"
        )

    stems = find_cached_demucs_stems(input_path, cache_dir, model)
    if not stems or "vocals" not in stems:
        raise RuntimeError(f"Demucs finished but vocal stems were not found under {cache_dir}")
    progress(0.160, "Demucs stems ready")
    return stems


# -----------------------------------------------------------------------------
# Features
# -----------------------------------------------------------------------------


def build_features(y: np.ndarray, sr: int, duration: float, label: str, progress_value: float) -> FeaturePack:
    progress(progress_value, f"Building {label} features")
    frame_times = librosa.frames_to_time(np.arange(1 + len(y) // HOP_LENGTH), sr=sr, hop_length=HOP_LENGTH)
    onset = librosa.onset.onset_strength(y=y, sr=sr, hop_length=HOP_LENGTH, aggregate=np.median)
    rms = librosa.feature.rms(y=y, hop_length=HOP_LENGTH)[0]

    mel = librosa.feature.melspectrogram(
        y=y,
        sr=sr,
        hop_length=HOP_LENGTH,
        n_mels=72,
        fmin=30.0,
        fmax=min(10000.0, sr / 2.0),
    )
    log_mel = librosa.power_to_db(mel, ref=np.max)
    low_flux = positive_flux(log_mel[:18, :])
    mid_flux = positive_flux(log_mel[18:48, :])
    high_flux = positive_flux(log_mel[48:, :])
    mfcc = librosa.feature.mfcc(S=log_mel, n_mfcc=13)
    mfcc_flux = positive_flux(mfcc[1:, :])

    onset_n = robust_normalize(onset)
    low_n = robust_normalize(low_flux)
    mid_n = robust_normalize(mid_flux)
    high_n = robust_normalize(high_flux)
    mfcc_n = robust_normalize(mfcc_flux)
    rms_n = robust_normalize(rms)
    rms_flux = robust_normalize(np.maximum(np.diff(rms_n, prepend=rms_n[:1]), 0.0))

    min_len = min(len(onset_n), len(low_n), len(mid_n), len(high_n), len(mfcc_n), len(rms_n), len(rms_flux), len(frame_times))
    onset_n = onset_n[:min_len]
    low_n = low_n[:min_len]
    mid_n = mid_n[:min_len]
    high_n = high_n[:min_len]
    mfcc_n = mfcc_n[:min_len]
    rms_n = rms_n[:min_len]
    rms_flux = rms_flux[:min_len]
    frame_times = frame_times[:min_len]

    novelty = robust_normalize(
        smooth(0.30 * onset_n + 0.18 * low_n + 0.18 * mid_n + 0.16 * high_n + 0.12 * mfcc_n + 0.06 * rms_flux, radius=1),
        3.0,
        97.0,
    )

    return FeaturePack(
        y=y,
        sr=sr,
        duration=duration,
        frame_times=frame_times,
        novelty=novelty,
        onset=onset_n,
        low_flux=low_n,
        mid_flux=mid_n,
        high_flux=high_n,
        mfcc_flux=mfcc_n,
        rms=rms_n,
        raw_rms=float(np.sqrt(np.mean(np.square(y)))) if len(y) else 0.0,
    )


def stem_lane_novelty(stem: str, feature: FeaturePack) -> np.ndarray:
    frame_step = HOP_LENGTH / float(feature.sr)
    env_radius = max(1, int(round(0.140 / frame_step)))
    attack_radius = max(1, int(round(0.055 / frame_step)))
    env = robust_normalize(smooth(feature.rms, radius=env_radius), 5.0, 95.0)
    attack = robust_normalize(np.maximum(np.diff(smooth(feature.rms, radius=attack_radius), prepend=feature.rms[:1]), 0.0), 3.0, 97.0)

    if stem == "vocals":
        novelty = (0.36 * attack + 0.26 * feature.mfcc_flux + 0.20 * feature.onset + 0.12 * feature.mid_flux + 0.06 * feature.high_flux)
        novelty *= (0.16 + 0.84 * env)
        return robust_normalize(smooth(novelty, radius=1), 3.0, 97.0)
    if stem == "drums":
        novelty = 0.46 * feature.onset + 0.24 * feature.high_flux + 0.18 * attack + 0.12 * feature.mid_flux
        return robust_normalize(smooth(novelty, radius=1), 3.0, 97.0)
    if stem == "bass":
        novelty = 0.50 * feature.low_flux + 0.25 * attack + 0.15 * feature.onset + 0.10 * feature.rms
        return robust_normalize(smooth(novelty, radius=1), 3.0, 97.0)
    # other: guitar/synth/accompaniment changes
    novelty = 0.32 * feature.onset + 0.25 * feature.mfcc_flux + 0.22 * feature.mid_flux + 0.13 * feature.high_flux + 0.08 * attack
    return robust_normalize(smooth(novelty, radius=1), 3.0, 97.0)


def build_stem_features(y: np.ndarray, sr: int, duration: float, args: argparse.Namespace) -> Tuple[FeaturePack, Dict[str, FeaturePack], Dict[str, str]]:
    mix = build_features(y, sr, duration, "full mix", 0.180)
    if not args.use_demucs:
        return mix, {}, {}

    stem_paths = run_demucs_if_needed(args.input, args)
    progress(0.200, "Loading Demucs stems")
    stem_features: Dict[str, FeaturePack] = {}
    progress_values = {"vocals": 0.225, "drums": 0.265, "bass": 0.305, "other": 0.345, "no_vocals": 0.365}
    for name in ["vocals", "drums", "bass", "other", "no_vocals"]:
        path = stem_paths.get(name)
        if not path:
            continue
        stem_y = load_audio_at_sr(path, sr, len(y))
        stem_features[name] = build_features(stem_y, sr, duration, f"Demucs {name}", progress_values.get(name, 0.350))

    if "vocals" not in stem_features:
        raise RuntimeError("Demucs stem-lane mode requires vocals.wav")
    return mix, stem_features, stem_paths


# -----------------------------------------------------------------------------
# Tempo
# -----------------------------------------------------------------------------


def beat_times_for(bpm: float, anchor: float, duration: float) -> np.ndarray:
    period = 60.0 / max(1.0, float(bpm))
    start = float(anchor)
    while start > 0.0:
        start -= period
    while start + period < 0.0:
        start += period
    return np.arange(start, duration + period, period, dtype=float)


def phase_score(feature: FeaturePack, bpm: float, phase: float, duration: float, subdivision: int = 1) -> float:
    period = 60.0 / max(1.0, bpm) / max(1, subdivision)
    times = beat_times_for(60.0 / period, phase, min(duration, 150.0))
    times = times[(times >= 2.0) & (times <= min(duration - 1.0, 150.0))]
    if times.size < 8:
        return 0.0
    vals = sample_feature(feature.novelty, feature.frame_times, times)
    return float(np.mean(vals) + 0.35 * np.percentile(vals, 85))


def make_tempo_feature(mix: FeaturePack, stems: Dict[str, FeaturePack]) -> FeaturePack:
    if not stems:
        return mix
    used = [mix] + [stems[name] for name in ("drums", "bass", "other") if name in stems]
    length = min_feature_length(used)
    mix = trim_feature(mix, length)
    drums = trim_feature(stems.get("drums", mix), length)
    bass = trim_feature(stems.get("bass", mix), length)
    other = trim_feature(stems.get("other", mix), length)
    novelty = robust_normalize(
        smooth(0.48 * drums.novelty + 0.25 * bass.low_flux + 0.15 * other.onset + 0.12 * mix.novelty, radius=2),
        3.0,
        97.0,
    )
    return FeaturePack(
        y=mix.y,
        sr=mix.sr,
        duration=mix.duration,
        frame_times=mix.frame_times,
        novelty=novelty,
        onset=robust_normalize(0.60 * drums.onset + 0.20 * bass.onset + 0.20 * mix.onset),
        low_flux=robust_normalize(0.65 * bass.low_flux + 0.35 * mix.low_flux),
        mid_flux=robust_normalize(0.40 * drums.mid_flux + 0.25 * other.mid_flux + 0.35 * mix.mid_flux),
        high_flux=robust_normalize(0.60 * drums.high_flux + 0.40 * mix.high_flux),
        mfcc_flux=mix.mfcc_flux,
        rms=robust_normalize(0.35 * drums.rms + 0.25 * bass.rms + 0.40 * mix.rms),
        raw_rms=mix.raw_rms,
    )


def estimate_tempo(feature: FeaturePack, args: argparse.Namespace, settings: Dict[str, object]) -> TempoResult:
    progress(0.430, "Estimating tempo context")
    tempo_raw, beat_frames = librosa.beat.beat_track(
        onset_envelope=feature.novelty,
        sr=feature.sr,
        hop_length=HOP_LENGTH,
        start_bpm=float(args.force_tempo) if args.force_tempo else 120.0,
        tightness=float(args.beat_tightness),
        trim=False,
        units="frames",
    )
    detected = scalar(tempo_raw, 120.0)
    bpm = float(args.force_tempo) if args.force_tempo and args.force_tempo > 0.0 else detected

    candidates_bpm = [bpm]
    if bpm < 95.0:
        candidates_bpm.append(bpm * 2.0)
    if bpm > 170.0:
        candidates_bpm.append(bpm / 2.0)
    if args.tempo_search_mode in ("accurate", "studio") and not args.force_tempo:
        base = bpm
        for mul in (0.5, 1.0, 2.0):
            center = base * mul
            if args.tempo_scan_min <= center <= args.tempo_scan_max:
                for delta in np.arange(-3.0, 3.0001, max(0.1, float(args.tempo_scan_step))):
                    val = center + delta
                    if args.tempo_scan_min <= val <= args.tempo_scan_max:
                        candidates_bpm.append(float(val))

    if args.first_beat is not None:
        initial_phase = float(args.first_beat)
    elif len(beat_frames) > 0:
        initial_phase = float(librosa.frames_to_time(int(beat_frames[0]), sr=feature.sr, hop_length=HOP_LENGTH))
    else:
        initial_phase = 0.0

    best: Tuple[float, float, float] = (-1.0, bpm, initial_phase)
    seen = set()
    for candidate_bpm in candidates_bpm:
        candidate_bpm = round(float(candidate_bpm), 4)
        if candidate_bpm in seen or candidate_bpm <= 0.0:
            continue
        seen.add(candidate_bpm)
        period = 60.0 / candidate_bpm
        if args.first_beat is not None:
            phases = [float(args.first_beat)]
        elif args.tempo_search_mode in ("accurate", "studio"):
            phases = list(np.arange(0.0, period, max(0.001, float(args.phase_scan_step))))
        else:
            phases = [initial_phase % period]
        for phase in phases:
            score = phase_score(feature, candidate_bpm, phase, feature.duration, 1)
            score -= 0.003 * abs(candidate_bpm - detected)
            if score > best[0]:
                best = (score, candidate_bpm, float(phase))

    scored = []
    for candidate_bpm in sorted(seen):
        period = 60.0 / candidate_bpm
        phase = best[2] % period
        scored.append((phase_score(feature, candidate_bpm, phase, feature.duration, 1), candidate_bpm, phase))
    scored.sort(key=lambda item: item[0], reverse=True)
    confidence = 1.0
    if len(scored) > 1 and scored[0][0] > 1e-8:
        confidence = float(np.clip((scored[0][0] - scored[1][0]) / scored[0][0], 0.0, 1.0))

    _, bpm, anchor = best
    period = 60.0 / bpm
    beat_times = beat_times_for(bpm, anchor, feature.duration)
    beat_values = sample_feature(feature.low_flux * 0.45 + feature.novelty * 0.55, feature.frame_times, beat_times)
    best_offset = 0
    best_offset_score = -1.0
    for offset in range(4):
        mask = (np.arange(beat_times.size) % 4) == offset
        if not np.any(mask):
            continue
        score = float(np.mean(beat_values[mask]) + 0.25 * np.percentile(beat_values[mask], 85))
        if score > best_offset_score:
            best_offset_score = score
            best_offset = offset
    bar_anchor = anchor + best_offset * period
    while bar_anchor > 0.0:
        bar_anchor -= 4.0 * period

    return TempoResult(
        bpm=float(bpm),
        detected_bpm=float(detected),
        beat_period=float(period),
        beat_anchor=float(anchor),
        bar_anchor=float(bar_anchor),
        confidence=float(confidence),
        candidates=scored[:6],
    )


def beat_context_score(time_value: float, tempo: TempoResult, settings: Dict[str, object]) -> Tuple[float, float, int]:
    subdivision = max(1, int(settings.get("grid_subdivision", 2)))
    sub_period = tempo.beat_period / float(subdivision)
    if sub_period <= 0:
        return 0.0, 999.0, 0
    slot_float = round((time_value - tempo.beat_anchor) / sub_period)
    nearest = tempo.beat_anchor + slot_float * sub_period
    dist = abs(nearest - time_value)
    slot_index = int(slot_float % (4 * subdivision))
    tolerance = float(settings.get("beat_snap_tolerance", 0.075))
    closeness = max(0.0, 1.0 - dist / max(0.001, tolerance * 1.5))
    if slot_index % subdivision == 0:
        metric = 1.0
    elif slot_index % max(1, subdivision // 2) == 0:
        metric = 0.70
    else:
        metric = 0.35
    return closeness * metric, dist, slot_index


# -----------------------------------------------------------------------------
# Stem lane detection / selection
# -----------------------------------------------------------------------------


def stem_presence(feature: FeaturePack) -> float:
    return float(0.60 * feature.raw_rms + 0.25 * np.mean(feature.rms) + 0.15 * np.percentile(feature.novelty, 90))


def build_lane_mapping(stems: Dict[str, FeaturePack], allowed: Sequence[str]) -> Tuple[Dict[str, str], List[str]]:
    allowed_basic = [value for value in ["A", "B", "UP", "DOWN"] if value in allowed]
    if not allowed_basic:
        allowed_basic = [value for value in allowed if "_" not in value] or list(allowed)

    non_vocal = [name for name in ["drums", "other", "bass"] if name in stems]
    non_vocal.sort(key=lambda name: stem_presence(stems[name]), reverse=True)
    ordered_stems = ["vocals"] + non_vocal

    mapping: Dict[str, str] = {}
    # Prefer the intended semantic lanes when possible.
    preferred = {"vocals": "A"}
    fallback_order = ["A", "B", "UP", "DOWN"]
    lane_order = [lane for lane in fallback_order if lane in allowed_basic]
    if not lane_order:
        lane_order = allowed_basic

    used_lanes = set()
    for stem in ordered_stems:
        lane = preferred.get(stem)
        if lane not in lane_order or lane in used_lanes:
            lane = next((candidate for candidate in lane_order if candidate not in used_lanes), None)
        if lane is None:
            # If there are more stems than basic lanes, skip the weakest stems.
            continue
        mapping[stem] = lane
        used_lanes.add(lane)
    return mapping, ordered_stems


def vocal_activity_mask(vocals: FeaturePack) -> np.ndarray:
    frame_step = HOP_LENGTH / float(vocals.sr)
    radius = max(1, int(round(0.180 / frame_step)))
    env = robust_normalize(smooth(vocals.rms, radius=radius), 5.0, 95.0)
    return env > 0.18


def density_gate(base: float, settings: Dict[str, object]) -> float:
    density = float(settings.get("density", 0.56))
    # Higher density lowers the gate a little; lower density makes it stricter.
    return float(np.clip(base + (0.58 - density) * 0.22, 0.05, 0.95))


def stem_thresholds(stem: str, difficulty: str, settings: Dict[str, object]) -> Tuple[float, float, float]:
    # returns height, prominence, min_peak_distance_seconds.
    # Non-vocal stems are deliberately stricter: they should add accents,
    # not become four independent metronomes.
    if difficulty == "easy":
        base = {
            "vocals": (0.46, 0.090, 0.58),
            "other": (0.78, 0.125, 1.05),
            "drums": (0.82, 0.130, 1.05),
            "bass": (0.86, 0.140, 1.35),
        }
    elif difficulty == "medium":
        base = {
            "vocals": (0.34, 0.070, 0.34),
            "other": (0.58, 0.085, 0.52),
            "drums": (0.60, 0.090, 0.42),
            "bass": (0.66, 0.100, 0.72),
        }
    else:
        base = {
            "vocals": (0.27, 0.055, 0.24),
            "other": (0.58, 0.085, 0.46),
            "drums": (0.60, 0.085, 0.40),
            "bass": (0.66, 0.095, 0.62),
        }
    height, prominence, distance = base.get(stem, (0.70, 0.110, 0.72))
    return density_gate(height, settings), prominence, distance


def detect_stem_candidates(
    stem: str,
    lane: str,
    feature: FeaturePack,
    novelty: np.ndarray,
    tempo: TempoResult,
    settings: Dict[str, object],
    args: argparse.Namespace,
    vocals_active: Optional[np.ndarray],
    vocal_anchor_times: Optional[np.ndarray],
) -> List[Candidate]:
    frame_step = HOP_LENGTH / float(feature.sr)
    height, prominence, min_peak_distance = stem_thresholds(stem, args.difficulty, settings)
    distance_frames = max(1, int(round(min_peak_distance / frame_step)))
    peaks, _ = find_peaks(novelty, height=height, prominence=prominence, distance=distance_frames)

    candidates: List[Candidate] = []
    for frame in peaks:
        if frame >= len(feature.frame_times):
            continue
        t = float(feature.frame_times[frame])
        if t < args.lead_in or t > max(args.lead_in, feature.duration - args.lead_out):
            continue

        score = float(novelty[frame])
        intensity = clamp01(0.78 * score + 0.22 * feature.rms[min(frame, len(feature.rms) - 1)])

        # In vocal passages, accompaniment notes should be strong accents, not a second metronome.
        if stem != "vocals" and vocals_active is not None and frame < len(vocals_active) and bool(vocals_active[frame]):
            close_to_vocal = False
            if vocal_anchor_times is not None and vocal_anchor_times.size:
                index = int(np.searchsorted(vocal_anchor_times, t))
                for j in (index - 1, index, index + 1):
                    if 0 <= j < vocal_anchor_times.size and abs(float(vocal_anchor_times[j]) - t) < 0.22:
                        close_to_vocal = True
                        break
            # Keep only very clear counter-accents during singing.
            gate = 0.84 if args.difficulty == "medium" else 0.78 if args.difficulty == "hard" else 0.90
            if score < gate and not close_to_vocal:
                continue
            # Avoid shadowing vocals with a separate nearby single note.
            # Medium/easy should feel like one clear lead line, not two lanes
            # firing on top of every sung syllable.
            if close_to_vocal and args.difficulty != "hard":
                continue
            if close_to_vocal and score < 0.92:
                continue

        ctx, dist, slot = beat_context_score(t, tempo, settings)
        beat_weight = float(settings.get("beat_alignment", 0.20))
        final_score = clamp01(0.88 * score + 0.12 * ctx * beat_weight)
        candidates.append(
            Candidate(
                time=t,
                lane=lane,
                stem=stem,
                score=final_score,
                intensity=intensity,
                beat_score=ctx,
                beat_distance=dist,
                slot=slot,
            )
        )
    return candidates


def enforce_lane_spacing(candidates: List[Candidate], settings: Dict[str, object]) -> List[Candidate]:
    lane_spacing = float(settings.get("lane_spacing", 0.48))
    by_lane: Dict[str, List[Candidate]] = {}
    for candidate in candidates:
        by_lane.setdefault(candidate.lane, []).append(candidate)

    kept: List[Candidate] = []
    for lane, items in by_lane.items():
        items.sort(key=lambda item: item.time)
        lane_kept: List[Candidate] = []
        for candidate in items:
            if not lane_kept or candidate.time - lane_kept[-1].time >= lane_spacing:
                lane_kept.append(candidate)
            elif candidate.score > lane_kept[-1].score:
                lane_kept[-1] = candidate
        kept.extend(lane_kept)
    kept.sort(key=lambda item: item.time)
    return kept


def maybe_make_combo(first: Candidate, second: Candidate, allowed: Sequence[str], rng: np.random.Generator, settings: Dict[str, object], difficulty: str) -> Optional[Candidate]:
    if first.lane == second.lane:
        return None
    combo_type = COMBO_BY_PAIR.get(frozenset((first.lane, second.lane)))
    if combo_type is None or combo_type not in allowed:
        return None
    chance = float(settings.get("combo_chance", 0.0))
    if difficulty != "hard":
        chance *= 0.35
    combined_score = max(first.score, second.score)
    if combined_score < 0.72:
        return None
    if rng.random() > chance:
        return None
    time_value = (first.time * first.score + second.time * second.score) / max(1e-6, first.score + second.score)
    return Candidate(
        time=float(time_value),
        lane=combo_type,
        stem=first.stem + "+" + second.stem,
        score=clamp01(max(first.score, second.score) * 1.04),
        intensity=clamp01(max(first.intensity, second.intensity) * 1.03),
        beat_score=max(first.beat_score, second.beat_score),
        beat_distance=min(first.beat_distance, second.beat_distance),
        slot=first.slot if first.score >= second.score else second.slot,
        is_combo=True,
        combo_sources=first.stem + "+" + second.stem,
    )


def merge_simultaneous_candidates(candidates: List[Candidate], allowed: Sequence[str], settings: Dict[str, object], args: argparse.Namespace, rng: np.random.Generator) -> List[Candidate]:
    if not candidates:
        return []
    candidates.sort(key=lambda item: item.time)
    combo_window = 0.070 if args.difficulty == "hard" else 0.055
    result: List[Candidate] = []
    i = 0
    while i < len(candidates):
        current = candidates[i]
        if i + 1 < len(candidates) and abs(candidates[i + 1].time - current.time) <= combo_window:
            combo = maybe_make_combo(current, candidates[i + 1], allowed, rng, settings, args.difficulty)
            if combo is not None:
                result.append(combo)
                i += 2
                continue
            # No combo allowed: keep the stronger musical event.
            result.append(current if current.score >= candidates[i + 1].score else candidates[i + 1])
            i += 2
            continue
        result.append(current)
        i += 1
    result.sort(key=lambda item: item.time)
    return result


def enforce_global_spacing(candidates: List[Candidate], settings: Dict[str, object], difficulty: str) -> List[Candidate]:
    if not candidates:
        return []
    global_spacing = float(settings.get("global_spacing", 0.24))
    candidates.sort(key=lambda item: item.time)
    kept: List[Candidate] = []
    for candidate in candidates:
        if not kept or candidate.time - kept[-1].time >= global_spacing:
            kept.append(candidate)
            continue
        # Keep very strong hard-mode off-lane bursts; otherwise avoid clutter.
        if difficulty == "hard" and candidate.lane != kept[-1].lane and candidate.score > 0.88 and kept[-1].score > 0.78:
            if candidate.time - kept[-1].time >= global_spacing * 0.55:
                kept.append(candidate)
                continue
        if candidate.score > kept[-1].score:
            kept[-1] = candidate
    return kept


def nearest_time_distance(sorted_times: Optional[np.ndarray], time_value: float) -> float:
    if sorted_times is None or sorted_times.size == 0:
        return 999.0
    index = int(np.searchsorted(sorted_times, time_value))
    best = 999.0
    if index < sorted_times.size:
        best = min(best, abs(float(sorted_times[index]) - time_value))
    if index > 0:
        best = min(best, abs(float(sorted_times[index - 1]) - time_value))
    return best


def song_energy_curve(mix: FeaturePack) -> np.ndarray:
    frame_step = HOP_LENGTH / float(mix.sr)
    radius = max(1, int(round(0.300 / frame_step)))
    raw = 0.54 * mix.rms + 0.28 * mix.novelty + 0.10 * mix.low_flux + 0.08 * mix.mid_flux
    return robust_normalize(smooth(raw, radius=radius), 5.0, 95.0)


def energy_at_time(mix: FeaturePack, energy_curve: np.ndarray, time_value: float) -> float:
    if energy_curve.size == 0:
        return 0.0
    return float(np.interp(time_value, mix.frame_times[: len(energy_curve)], energy_curve, left=0.0, right=0.0))


def energy_bucket(value: float) -> str:
    if value < 0.30:
        return "calm"
    if value < 0.62:
        return "normal"
    if value < 0.82:
        return "chorus"
    return "chaotic"


def stem_priority_bonus(stem: str) -> float:
    # This keeps vocals as the lead line when the total chart has to be thinned.
    return {"vocals": 0.08, "other": 0.05, "drums": 0.04, "bass": 0.00}.get(stem, 0.0)


def candidate_rank(candidate: Candidate, mix: FeaturePack, energy_curve: np.ndarray) -> float:
    energy = energy_at_time(mix, energy_curve, candidate.time)
    # Non-vocal notes in calm sections need to be exceptional to survive.
    calm_penalty = -0.08 if candidate.stem != "vocals" and energy < 0.30 else 0.0
    return float(candidate.score + stem_priority_bonus(candidate.stem) + 0.04 * energy + calm_penalty)


def section_score_floor(stem: str, difficulty: str, energy: float) -> float:
    bucket = energy_bucket(energy)
    medium = {
        "vocals": {"calm": 0.36, "normal": 0.31, "chorus": 0.28, "chaotic": 0.27},
        "other": {"calm": 0.84, "normal": 0.70, "chorus": 0.64, "chaotic": 0.62},
        "drums": {"calm": 0.86, "normal": 0.72, "chorus": 0.64, "chaotic": 0.62},
        "bass": {"calm": 0.88, "normal": 0.76, "chorus": 0.70, "chaotic": 0.68},
    }
    if difficulty == "easy":
        delta = 0.07
    elif difficulty == "hard":
        delta = -0.09
    else:
        delta = 0.0
    return float(np.clip(medium.get(stem, medium["other"])[bucket] + delta, 0.05, 0.98))


def variable_stem_spacing(stem: str, difficulty: str, energy: float, settings: Dict[str, object]) -> float:
    bucket = energy_bucket(energy)
    medium = {
        "vocals": {"calm": 0.52, "normal": 0.40, "chorus": 0.34, "chaotic": 0.32},
        "other": {"calm": 1.05, "normal": 0.74, "chorus": 0.62, "chaotic": 0.56},
        "drums": {"calm": 0.95, "normal": 0.62, "chorus": 0.50, "chaotic": 0.44},
        "bass": {"calm": 1.30, "normal": 0.98, "chorus": 0.76, "chaotic": 0.66},
    }
    value = medium.get(stem, medium["other"])[bucket]
    if difficulty == "easy":
        value *= 1.25
    elif difficulty == "hard":
        value *= 0.72
    # Respect a user override, but do not let it fully destroy stem-specific spacing.
    base_lane_spacing = float(settings.get("lane_spacing", value))
    return max(value * 0.80, min(value, base_lane_spacing * 1.35))


def filter_by_section_energy(candidates: List[Candidate], mix: FeaturePack, energy_curve: np.ndarray, difficulty: str) -> List[Candidate]:
    kept: List[Candidate] = []
    for candidate in candidates:
        energy = energy_at_time(mix, energy_curve, candidate.time)
        if candidate.score < section_score_floor(candidate.stem, difficulty, energy):
            continue
        # Calm intros/outros should breathe. Vocals may still pass; accompaniment must be rare.
        if energy < 0.24 and candidate.stem != "vocals" and candidate.score < 0.94:
            continue
        kept.append(candidate)
    return kept


def select_variable_spaced(candidates: List[Candidate], mix: FeaturePack, energy_curve: np.ndarray, difficulty: str, settings: Dict[str, object]) -> List[Candidate]:
    if not candidates:
        return []
    candidates = sorted(candidates, key=lambda item: item.time)
    kept: List[Candidate] = []
    for candidate in candidates:
        spacing = variable_stem_spacing(candidate.stem, difficulty, energy_at_time(mix, energy_curve, candidate.time), settings)
        if not kept or candidate.time - kept[-1].time >= spacing:
            kept.append(candidate)
            continue
        if candidate_rank(candidate, mix, energy_curve) > candidate_rank(kept[-1], mix, energy_curve):
            kept[-1] = candidate
    return kept


def suppress_vocal_shadowing(candidates: List[Candidate], selected_vocal_times: np.ndarray, difficulty: str) -> List[Candidate]:
    if selected_vocal_times.size == 0:
        return candidates
    kept: List[Candidate] = []
    for candidate in candidates:
        if candidate.stem == "vocals":
            kept.append(candidate)
            continue
        distance = nearest_time_distance(selected_vocal_times, candidate.time)
        # Medium/easy: the singer owns the moment. Non-vocal stems can answer in the gaps.
        if difficulty != "hard" and distance < 0.18:
            continue
        if distance < 0.34 and candidate.score < (0.88 if difficulty == "medium" else 0.84):
            continue
        kept.append(candidate)
    return kept


def max_notes_for_window(energy: float, difficulty: str) -> int:
    bucket = energy_bucket(energy)
    if difficulty == "easy":
        return {"calm": 1, "normal": 2, "chorus": 3, "chaotic": 3}[bucket]
    if difficulty == "medium":
        return {"calm": 2, "normal": 4, "chorus": 5, "chaotic": 6}[bucket]
    return {"calm": 3, "normal": 6, "chorus": 8, "chaotic": 9}[bucket]


def enforce_window_density(candidates: List[Candidate], mix: FeaturePack, energy_curve: np.ndarray, difficulty: str, window_seconds: float = 4.0) -> List[Candidate]:
    if not candidates:
        return []
    buckets: Dict[int, List[Candidate]] = {}
    for candidate in candidates:
        buckets.setdefault(int(candidate.time // window_seconds), []).append(candidate)
    kept: List[Candidate] = []
    for key, items in sorted(buckets.items()):
        start = key * window_seconds
        end = start + window_seconds
        mid = start + 0.5 * window_seconds
        energy = energy_at_time(mix, energy_curve, mid)
        cap = max_notes_for_window(energy, difficulty)
        if len(items) <= cap:
            kept.extend(items)
            continue
        ranked = sorted(items, key=lambda item: candidate_rank(item, mix, energy_curve), reverse=True)
        vocals = [item for item in ranked if item.stem == "vocals"]
        instruments = [item for item in ranked if item.stem != "vocals"]
        if instruments and vocals and cap >= 3:
            vocal_cap = max(1, int(cap * 0.55))
            selected = vocals[:vocal_cap]
            remaining = cap - len(selected)
            selected.extend(instruments[:remaining])
            if len(selected) < cap:
                already = set(id(item) for item in selected)
                selected.extend([item for item in ranked if id(item) not in already][: cap - len(selected)])
        else:
            selected = ranked[:cap]
        kept.extend(sorted(selected[:cap], key=lambda item: item.time))
    kept.sort(key=lambda item: item.time)
    return kept


def target_total_notes(duration: float, difficulty: str, settings: Dict[str, object]) -> int:
    base_npm = {"easy": 36.0, "medium": 60.0, "hard": 88.0}[difficulty]
    density = float(settings.get("density", 0.52))
    factor = 0.72 + 0.56 * density
    return max(8, int(round(duration / 60.0 * base_npm * factor)))


def limit_stem_distribution(candidates: List[Candidate], mix: FeaturePack, energy_curve: np.ndarray, difficulty: str, settings: Dict[str, object]) -> List[Candidate]:
    if not candidates:
        return []
    target = target_total_notes(mix.duration, difficulty, settings)
    # These are caps, not quotas. We never add notes just to hit them.
    if difficulty == "easy":
        caps = {"vocals": 0.72, "other": 0.32, "drums": 0.20, "bass": 0.12}
    elif difficulty == "medium":
        caps = {"vocals": 0.60, "other": 0.25, "drums": 0.25, "bass": 0.16}
    else:
        caps = {"vocals": 0.58, "other": 0.30, "drums": 0.30, "bass": 0.22}

    by_stem: Dict[str, List[Candidate]] = {}
    for candidate in candidates:
        by_stem.setdefault(candidate.stem, []).append(candidate)

    capped: List[Candidate] = []
    for stem, items in by_stem.items():
        cap = max(1, int(round(target * caps.get(stem, 0.20))))
        if len(items) > cap:
            items = sorted(items, key=lambda item: candidate_rank(item, mix, energy_curve), reverse=True)[:cap]
        capped.extend(items)

    if len(capped) > target:
        capped = sorted(capped, key=lambda item: candidate_rank(item, mix, energy_curve), reverse=True)[:target]
    capped.sort(key=lambda item: item.time)
    return capped


def trim_long_same_lane_runs(candidates: List[Candidate], settings: Dict[str, object], difficulty: str) -> List[Candidate]:
    if not candidates:
        return []
    max_repeats = int(settings.get("max_repeats", 2))
    cooldown = {"easy": 1.65, "medium": 1.20, "hard": 0.85}[difficulty]
    kept: List[Candidate] = []
    current_lane: Optional[str] = None
    run_count = 0
    last_kept_same_lane_time: Dict[str, float] = {}
    for candidate in sorted(candidates, key=lambda item: item.time):
        if candidate.lane == current_lane:
            run_count += 1
        else:
            current_lane = candidate.lane
            run_count = 1

        if run_count > max_repeats and candidate.stem != "vocals":
            last_time = last_kept_same_lane_time.get(candidate.lane, -999.0)
            if candidate.time - last_time < cooldown:
                continue
            # Allow a new run after a visible rest.
            run_count = 1

        kept.append(candidate)
        last_kept_same_lane_time[candidate.lane] = candidate.time
    return kept


def arrange_hierarchical_candidates(
    raw_candidates: List[Candidate],
    mix: FeaturePack,
    energy_curve: np.ndarray,
    tempo: TempoResult,
    settings: Dict[str, object],
    args: argparse.Namespace,
    rng: np.random.Generator,
) -> List[Candidate]:
    if not raw_candidates:
        return []

    filtered = filter_by_section_energy(raw_candidates, mix, energy_curve, args.difficulty)

    # 1. Vocals first: this is the lead gameplay line.
    vocals = [candidate for candidate in filtered if candidate.stem == "vocals"]
    vocals = select_variable_spaced(vocals, mix, energy_curve, args.difficulty, settings)
    selected_vocal_times = np.asarray([candidate.time for candidate in vocals], dtype=float)

    # 2. Accompaniment only where it has space or is a very strong counter-accent.
    accompaniment = [candidate for candidate in filtered if candidate.stem != "vocals"]
    accompaniment = suppress_vocal_shadowing(accompaniment, selected_vocal_times, args.difficulty)

    # 3. Treat each non-vocal stem as an accent lane, not as a separate chart.
    arranged_non_vocals: List[Candidate] = []
    for stem in ["other", "drums", "bass", "mix"]:
        stem_items = [candidate for candidate in accompaniment if candidate.stem == stem]
        arranged_non_vocals.extend(select_variable_spaced(stem_items, mix, energy_curve, args.difficulty, settings))

    combined = sorted(vocals + arranged_non_vocals, key=lambda item: item.time)

    # 4. Merge true simultaneous hits into combos where the difficulty/allowed pool permits it.
    allowed = list(settings.get("allowed", BASIC_TYPES))
    combined = merge_simultaneous_candidates(combined, allowed, settings, args, rng)

    # 5. Keep the chart readable by section, globally, and by long input runs.
    combined = enforce_window_density(combined, mix, energy_curve, args.difficulty)
    combined = enforce_global_spacing(combined, settings, args.difficulty)
    combined = limit_stem_distribution(combined, mix, energy_curve, args.difficulty, settings)
    combined = trim_long_same_lane_runs(combined, settings, args.difficulty)
    combined = enforce_global_spacing(combined, settings, args.difficulty)
    return sorted(combined, key=lambda item: item.time)


def select_stem_lane_candidates(
    mix: FeaturePack,
    stems: Dict[str, FeaturePack],
    tempo: TempoResult,
    settings: Dict[str, object],
    args: argparse.Namespace,
    rng: np.random.Generator,
) -> Tuple[List[Candidate], Dict[str, str], Dict[str, str]]:
    progress(0.620, "Detecting hierarchical stem-lane anchors")
    allowed = list(settings.get("allowed", BASIC_TYPES))

    if not stems:
        # Fallback: use full mix as one lead lane, but still no bar filling.
        lane = "A" if "A" in allowed else next((value for value in allowed if "_" not in value), allowed[0])
        stems = {"mix": mix}
        mapping = {"mix": lane}
        ordered_stems = ["mix"]
    else:
        # Trim stems to shared feature length so masks line up.
        wanted = {name: feature for name, feature in stems.items() if name in ["vocals", "drums", "bass", "other"]}
        length = min_feature_length([mix] + list(wanted.values()))
        mix = trim_feature(mix, length)
        stems = {name: trim_feature(feature, length) for name, feature in wanted.items()}
        mapping, ordered_stems = build_lane_mapping(stems, allowed)

    lane_to_stem = {lane: stem for stem, lane in mapping.items()}
    novelty_by_stem = {stem: stem_lane_novelty(stem, stems[stem]) for stem in mapping if stem in stems}
    energy_curve = song_energy_curve(mix)

    vocal_times: Optional[np.ndarray] = None
    vocals_active: Optional[np.ndarray] = None
    if "vocals" in stems and "vocals" in novelty_by_stem:
        vocals_active = vocal_activity_mask(stems["vocals"])
        h, p, d = stem_thresholds("vocals", args.difficulty, settings)
        distance_frames = max(1, int(round(d / (HOP_LENGTH / float(stems["vocals"].sr)))))
        vpeaks, _ = find_peaks(novelty_by_stem["vocals"], height=h, prominence=p, distance=distance_frames)
        vocal_times = stems["vocals"].frame_times[vpeaks]

    raw_candidates: List[Candidate] = []
    for stem in ordered_stems:
        if stem not in mapping or stem not in stems:
            continue
        lane = mapping[stem]
        stem_candidates = detect_stem_candidates(
            stem,
            lane,
            stems[stem],
            novelty_by_stem[stem],
            tempo,
            settings,
            args,
            vocals_active,
            vocal_times,
        )
        raw_candidates.extend(stem_candidates)

    progress(0.700, "Arranging vocals first, instruments as accents")
    arranged = arrange_hierarchical_candidates(raw_candidates, mix, energy_curve, tempo, settings, args, rng)

    for candidate in arranged:
        candidate.time += float(args.timing_offset)
    arranged = [candidate for candidate in arranged if 0 <= candidate.time <= mix.duration]
    return arranged, mapping, lane_to_stem


# -----------------------------------------------------------------------------
# Events / sections / diagnostics
# -----------------------------------------------------------------------------


def get_event_travel_time(settings: Dict[str, object], default_travel_time: float, intensity: float, rng: np.random.Generator) -> float:
    chance = float(settings.get("travel_time_chance", 0.0) or 0.0)
    if chance <= 0.0 or rng.random() > chance:
        return 0.0
    minimum = float(settings.get("travel_time_min", 0.0) or 0.0)
    maximum = float(settings.get("travel_time_max", 0.0) or 0.0)
    if maximum <= 0.0 or maximum < minimum:
        return 0.0
    random_time = float(rng.uniform(minimum, maximum))
    biased_time = float(np.interp(float(intensity), [0.0, 1.0], [default_travel_time, random_time]))
    if abs(biased_time - default_travel_time) < 0.05:
        return 0.0
    return round(biased_time, 3)


def get_event_rotation(settings: Dict[str, object], intensity: float, rng: np.random.Generator) -> Tuple[bool, float]:
    chance = float(settings.get("rotation_chance", 0.0) or 0.0)
    if chance <= 0.0 or rng.random() > chance * max(0.35, float(intensity)):
        return False, 0.0
    minimum = float(settings.get("rotation_min_degrees", 0.0) or 0.0)
    maximum = float(settings.get("rotation_max_degrees", 0.0) or 0.0)
    degrees = float(rng.uniform(minimum, maximum))
    if maximum >= 180.0 and rng.random() < 0.65:
        degrees = 180.0
    if rng.random() < 0.5:
        degrees *= -1.0
    return True, round(degrees, 3)


def make_events(candidates: List[Candidate], settings: Dict[str, object], args: argparse.Namespace, rng: np.random.Generator) -> List[Dict[str, object]]:
    progress(0.800, "Writing stem-lane events")
    events: List[Dict[str, object]] = []
    for candidate in candidates:
        rotate, rotation_degrees = get_event_rotation(settings, candidate.intensity, rng)
        event = {
            "time": round(float(candidate.time), 3),
            "type": candidate.lane,
            "intensity": round(clamp01(candidate.intensity), 3),
            "travelTime": get_event_travel_time(settings, float(args.default_travel_time), candidate.intensity, rng),
            "rotateOnApproach": rotate,
            "spawnRotationDegrees": rotation_degrees,
        }
        if args.debug_event_sources:
            event["sourceStem"] = candidate.stem
            event["laneScore"] = round(float(candidate.score), 3)
        events.append(event)
    return events


def make_section_windows(duration: float, section_window: float) -> List[Tuple[float, float]]:
    windows = []
    start = 0.0
    while start < duration:
        end = min(start + section_window, duration)
        windows.append((start, end))
        start = end
    return windows


def detect_sections(feature: FeaturePack, args: argparse.Namespace) -> List[Dict[str, object]]:
    windows = make_section_windows(feature.duration, float(args.section_window))
    raw_scores = []
    for start, end in windows:
        mask = (feature.frame_times >= start) & (feature.frame_times < end)
        if not np.any(mask):
            raw_scores.append(0.0)
            continue
        score = 0.55 * float(np.mean(feature.rms[mask])) + 0.30 * float(np.mean(feature.novelty[mask])) + 0.15 * float(np.max(feature.novelty[mask]))
        raw_scores.append(score)
    scores = robust_normalize(raw_scores, 5.0, 95.0)
    if len(scores) == 0:
        return []
    calm_cut = float(np.quantile(scores, 0.28))
    chorus_cut = float(np.quantile(scores, 0.65))
    chaotic_cut = float(np.quantile(scores, 0.90))
    sections = []
    for (start, end), score in zip(windows, scores):
        if score <= calm_cut:
            typ = "calm"
        elif score <= chorus_cut:
            typ = "normal"
        elif score <= chaotic_cut:
            typ = "chorus"
        else:
            typ = "chaotic"
        if sections and sections[-1]["type"] == typ:
            prev = sections[-1]
            previous_duration = float(prev["end"]) - float(prev["start"])
            duration = end - start
            prev["energy"] = round((float(prev["energy"]) * previous_duration + float(score) * duration) / max(0.001, previous_duration + duration), 3)
            prev["end"] = round(end, 3)
        else:
            sections.append({"start": round(start, 3), "end": round(end, 3), "type": typ, "energy": round(float(score), 3)})
    return sections


def event_gap_summary(events: List[Dict[str, object]]) -> str:
    if len(events) < 2:
        return "not enough events"
    times = np.asarray([float(e["time"]) for e in events], dtype=float)
    gaps = np.diff(times)
    return f"min {np.min(gaps):.3f}s, median {np.median(gaps):.3f}s, p90 {np.percentile(gaps, 90):.3f}s"


def candidate_source_summary(candidates: List[Candidate]) -> str:
    if not candidates:
        return "no selected candidates"
    counts: Dict[str, int] = {}
    lanes: Dict[str, int] = {}
    for candidate in candidates:
        counts[candidate.stem] = counts.get(candidate.stem, 0) + 1
        lanes[candidate.lane] = lanes.get(candidate.lane, 0) + 1
    source_text = ", ".join(f"{name}:{count}" for name, count in sorted(counts.items()))
    lane_text = ", ".join(f"{name}:{count}" for name, count in sorted(lanes.items()))
    return f"sources {source_text}; lanes {lane_text}"


# -----------------------------------------------------------------------------
# Analyze
# -----------------------------------------------------------------------------


def analyze(args: argparse.Namespace) -> None:
    settings = difficulty_settings(args.difficulty)
    apply_overrides(settings, args)
    rng = np.random.default_rng(args.seed)

    progress(0.030, "Preparing chart settings")
    y, sr, duration = load_audio(args.input)
    mix, stem_features, stem_paths = build_stem_features(y, sr, duration, args)
    tempo_feature = make_tempo_feature(mix, stem_features)
    tempo = estimate_tempo(tempo_feature, args, settings)
    candidates, lane_mapping, lane_to_stem = select_stem_lane_candidates(mix, stem_features, tempo, settings, args, rng)
    events = make_events(candidates, settings, args, rng)
    sections = detect_sections(mix, args)

    progress(0.900, "Writing chart JSON")
    data = {
        "source": args.input,
        "difficulty": args.difficulty,
        "tempo": round(float(tempo.bpm), 4),
        "detectedTempo": round(float(tempo.detected_bpm), 4),
        "tempoGrid": "stem-lanes",
        "tempoSearchMode": args.tempo_search_mode,
        "chartStyle": "demucs_hierarchical_stem_lanes" if args.use_demucs else "audio_anchor_lanes",
        "beatAnchor": round(float(tempo.beat_anchor), 6),
        "barAnchor": round(float(tempo.bar_anchor), 6),
        "duration": float(duration),
        "laneMapping": lane_mapping,
        "events": events,
        "sections": sections,
    }
    if args.use_demucs:
        data["demucs"] = {
            "enabled": True,
            "model": args.demucs_model,
            "stems": stem_paths,
        }

    with open(args.output, "w", encoding="utf-8") as output_file:
        json.dump(data, output_file, indent=2)

    progress(0.970, "Building generation summary")
    candidates_text = ", ".join(f"{bpm:.2f}@{phase:.3f}s" for _, bpm, phase in tempo.candidates[:5])
    print("Chart style: Demucs hierarchical stem-lanes / vocals lead" if args.use_demucs else "Chart style: full-mix lane fallback")
    print(f"Tempo candidates: {candidates_text}")
    print(f"Tempo result: {tempo.bpm:.2f} BPM, beat anchor {tempo.beat_anchor:.3f}s, confidence {tempo.confidence:.3f}")
    print(f"Lane mapping: {lane_mapping}")
    print(f"Generated final chart events: {len(events)}")
    print(f"Stem-lane diagnostics: {candidate_source_summary(candidates)}")
    print(f"Allowed obstacles: {', '.join(settings['allowed'])}")
    print(f"Minimum spacing: global {float(settings['global_spacing']):.2f}s, per-lane {float(settings['lane_spacing']):.2f}s, density {float(settings['density']):.2f}")
    print(f"Event gaps: {event_gap_summary(events)}")
    print(f"Output: {args.output}")
    progress(1.000, "Done")


# -----------------------------------------------------------------------------
# CLI
# -----------------------------------------------------------------------------


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Analyze a song and generate a MusicDoghead JSON chart.")
    parser.add_argument("--input", required=True, help="Source audio file.")
    parser.add_argument("--output", required=True, help="Destination JSON chart.")
    parser.add_argument("--difficulty", choices=["easy", "medium", "hard"], default="easy")
    parser.add_argument("--seed", type=int, default=1234, help="Repeatable obstacle variation.")

    selection = parser.add_argument_group("note selection")
    selection.add_argument("--lead-in", type=float, default=2.0, help="Seconds without notes at song start.")
    selection.add_argument("--lead-out", type=float, default=1.5, help="Seconds without notes at song end.")
    selection.add_argument("--min-spacing", type=float, default=None, help="Override difficulty global spacing in seconds.")
    selection.add_argument("--density", type=float, default=None, help="Override note density from 0 to 1.")
    selection.add_argument("--importance-weight", type=float, default=0.82, help="Compatibility option.")
    selection.add_argument("--rhythm-phrasing", choices=["smart", "arcade", "off", "audio"], default="audio", help="Compatibility option.")
    selection.add_argument("--bar-beats", type=float, default=4.0, help="Compatibility option.")
    selection.add_argument("--phrase-lock-strength", type=float, default=0.0, help="Compatibility option.")
    selection.add_argument("--max-repeats", type=int, default=None, help="Maximum repeated obstacle type before forcing variety.")
    selection.add_argument("--allowed-types", default=None, help="Comma-separated obstacle list. Valid: A,B,A_B,UP,DOWN,A_UP,A_DOWN,B_UP,B_DOWN.")

    timing = parser.add_argument_group("beat and timing alignment")
    timing.add_argument("--beat-alignment", type=float, default=None, help="Beat-context weight. Audio anchors still dominate.")
    timing.add_argument("--beat-snap-tolerance", type=float, default=None, help="Grid diagnostics tolerance in seconds.")
    timing.add_argument("--grid-subdivision", type=int, default=None, help="Subdivisions per beat used for diagnostics and tie-breaking.")
    timing.add_argument("--timing-offset", type=float, default=0.0, help="Seconds added to every final event.")
    timing.add_argument("--beat-tightness", type=float, default=100.0, help="How strictly librosa beat tracking follows tempo.")
    timing.add_argument("--force-tempo", type=float, default=None, help="Optional BPM override.")
    timing.add_argument("--first-beat", type=float, default=None, help="Optional beat phase/first beat time in seconds.")
    timing.add_argument("--tempo-grid", choices=["steady", "detected", "bar-smart", "audio-anchors", "stem-lanes"], default="stem-lanes", help="Compatibility option.")
    timing.add_argument("--tempo-search-mode", choices=["fast", "accurate", "studio"], default="fast", help="fast trusts librosa BPM; accurate/studio scan BPM and phase.")
    timing.add_argument("--tempo-scan-min", type=float, default=70.0, help="Minimum BPM checked by accurate tempo search.")
    timing.add_argument("--tempo-scan-max", type=float, default=190.0, help="Maximum BPM checked by accurate tempo search.")
    timing.add_argument("--tempo-scan-step", type=float, default=0.25, help="BPM step used by accurate tempo search.")
    timing.add_argument("--phase-scan-step", type=float, default=0.004, help="Seconds between phase candidates.")
    timing.add_argument("--beat-analysis-mode", choices=["fast", "full", "studio"], default="fast", help="Compatibility option.")

    demucs = parser.add_argument_group("Demucs stem separation")
    demucs.add_argument("--use-demucs", action="store_true", help="Separate stems with Demucs and map stems to input lanes.")
    demucs.add_argument("--demucs-model", default="htdemucs", help="Demucs model name.")
    demucs.add_argument("--demucs-cache-dir", default=None, help="Directory for cached Demucs stems.")
    demucs.add_argument("--demucs-device", default=None, help="Optional Demucs device, for example cuda or cpu.")
    demucs.add_argument("--demucs-shifts", type=int, default=None, help="Optional Demucs shifts value.")
    demucs.add_argument("--demucs-refresh", action="store_true", help="Force Demucs to rebuild stems.")
    demucs.add_argument("--stem-vocals", default=None, help="Manual vocals.wav path for testing.")
    demucs.add_argument("--stem-drums", default=None, help="Manual drums.wav path for testing.")
    demucs.add_argument("--stem-bass", default=None, help="Manual bass.wav path for testing.")
    demucs.add_argument("--stem-other", default=None, help="Manual other.wav path for testing.")
    demucs.add_argument("--debug-event-sources", action="store_true", help="Add sourceStem and laneScore to each event for debugging.")

    presentation = parser.add_argument_group("visual/timing diversity")
    presentation.add_argument("--default-travel-time", type=float, default=2.8, help="Unity default travel time used when events keep travelTime at 0.")
    presentation.add_argument("--travel-time-chance", type=float, default=None, help="Chance that an event gets a custom non-default travelTime.")
    presentation.add_argument("--travel-time-min", type=float, default=None, help="Minimum custom travelTime.")
    presentation.add_argument("--travel-time-max", type=float, default=None, help="Maximum custom travelTime.")
    presentation.add_argument("--rotation-chance", type=float, default=None, help="Chance that an event spawns rotated/upside-down.")
    presentation.add_argument("--rotation-min-degrees", type=float, default=None, help="Minimum absolute spawn rotation.")
    presentation.add_argument("--rotation-max-degrees", type=float, default=None, help="Maximum absolute spawn rotation.")

    sections = parser.add_argument_group("song sections")
    sections.add_argument("--section-window", type=float, default=4.0, help="Seconds examined per audio-energy window.")
    return parser


def validate_args(parser: argparse.ArgumentParser, args: argparse.Namespace) -> None:
    for name in ("lead_in", "lead_out", "section_window"):
        if getattr(args, name) < 0.0:
            parser.error(f"--{name.replace('_', '-')} cannot be negative")
    if args.section_window <= 0.0:
        parser.error("--section-window must be greater than zero")
    for name in ("density", "importance_weight", "travel_time_chance", "rotation_chance", "beat_alignment", "phrase_lock_strength"):
        value = getattr(args, name)
        if value is not None and not 0.0 <= value <= 1.0:
            parser.error(f"--{name.replace('_', '-')} must be between 0 and 1")
    if args.bar_beats <= 0.0:
        parser.error("--bar-beats must be greater than zero")
    if args.min_spacing is not None and args.min_spacing <= 0.0:
        parser.error("--min-spacing must be greater than zero")
    if args.beat_snap_tolerance is not None and args.beat_snap_tolerance <= 0.0:
        parser.error("--beat-snap-tolerance must be greater than zero")
    if args.grid_subdivision is not None and not 1 <= args.grid_subdivision <= 8:
        parser.error("--grid-subdivision must be between 1 and 8")
    if args.max_repeats is not None and args.max_repeats < 1:
        parser.error("--max-repeats must be at least 1")
    if args.default_travel_time <= 0.0:
        parser.error("--default-travel-time must be greater than zero")
    if args.tempo_scan_min <= 0.0 or args.tempo_scan_max <= 0.0:
        parser.error("tempo scan bounds must be greater than zero")
    if args.tempo_scan_max < args.tempo_scan_min:
        parser.error("--tempo-scan-max must be greater than or equal to --tempo-scan-min")
    if args.tempo_scan_step <= 0.0:
        parser.error("--tempo-scan-step must be greater than zero")
    if args.phase_scan_step <= 0.0:
        parser.error("--phase-scan-step must be greater than zero")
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
    try:
        parse_allowed_types(args.allowed_types)
    except ValueError as error:
        parser.error(str(error))


if __name__ == "__main__":
    argument_parser = build_parser()
    parsed_args = argument_parser.parse_args()
    validate_args(argument_parser, parsed_args)
    analyze(parsed_args)
