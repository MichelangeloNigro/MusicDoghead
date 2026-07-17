"""Generate a MusicDoghead rhythm chart from an audio file.

Audio-anchor rebuild.

This version intentionally does NOT compose notes from bar templates. It first
finds real musical attacks/changes in the audio, then selects a playable subset
of those anchors. The beat grid is used only for context, sectioning, and small
readability bonuses; final note times come from detected audio moments.
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from dataclasses import dataclass
from typing import Dict, List, Optional, Sequence, Tuple


def progress(value: float, message: str) -> None:
    print(f"MDH_PROGRESS:{float(value):.3f}:{message}", flush=True)


if "--help" not in sys.argv and "-h" not in sys.argv:
    progress(0.010, "Starting Python and importing audio libraries")

import librosa
import numpy as np
from scipy.signal import find_peaks

HOP_LENGTH = 512
ALL_OBSTACLE_TYPES = ["A", "B", "A_B", "UP", "DOWN", "A_UP", "A_DOWN", "B_UP", "B_DOWN"]
BASIC_TYPES = ["A", "B", "UP", "DOWN"]


@dataclass
class FeaturePack:
    y: np.ndarray
    sr: int
    duration: float
    frame_times: np.ndarray
    novelty: np.ndarray
    onset: np.ndarray
    percussive: np.ndarray
    harmonic: np.ndarray
    low_flux: np.ndarray
    mid_flux: np.ndarray
    high_flux: np.ndarray
    mfcc_flux: np.ndarray
    rms: np.ndarray


@dataclass
class TempoResult:
    bpm: float
    detected_bpm: float
    beat_period: float
    beat_anchor: float
    bar_anchor: float
    confidence: float
    candidates: List[Tuple[float, float, float]]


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


def normalize(values: Sequence[float]) -> np.ndarray:
    values = np.asarray(values, dtype=float)
    if values.size == 0:
        return values
    values = np.nan_to_num(values, nan=0.0, posinf=0.0, neginf=0.0)
    lo = float(np.min(values))
    hi = float(np.max(values))
    if hi - lo < 1e-8:
        return np.zeros_like(values, dtype=float)
    return (values - lo) / (hi - lo)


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


def nearest_distance(sorted_times: np.ndarray, time_value: float) -> float:
    if sorted_times.size == 0:
        return 999.0
    idx = int(np.searchsorted(sorted_times, time_value))
    best = 999.0
    if idx < sorted_times.size:
        best = min(best, abs(float(sorted_times[idx]) - time_value))
    if idx > 0:
        best = min(best, abs(float(sorted_times[idx - 1]) - time_value))
    return best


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


# -----------------------------------------------------------------------------
# Difficulty
# -----------------------------------------------------------------------------


def difficulty_settings(difficulty: str) -> Dict[str, object]:
    presets = {
        "easy": {
            "min_spacing": 0.72,
            "allowed": ["A", "B"],
            "density": 0.52,
            "max_repeats": 3,
            "max_notes_per_bar": 2,
            "peak_threshold": 0.34,
            "combo_chance": 0.0,
            "travel_time_chance": 0.0,
            "travel_time_min": 0.0,
            "travel_time_max": 0.0,
            "rotation_chance": 0.0,
            "rotation_min_degrees": 180.0,
            "rotation_max_degrees": 180.0,
            "beat_alignment": 0.45,
            "beat_snap_tolerance": 0.08,
            "grid_subdivision": 2,
        },
        "medium": {
            "min_spacing": 0.38,
            "allowed": ["A", "B", "UP", "DOWN"],
            "density": 0.62,
            "max_repeats": 2,
            "max_notes_per_bar": 4,
            "peak_threshold": 0.26,
            "combo_chance": 0.0,
            "travel_time_chance": 0.0,
            "travel_time_min": 0.0,
            "travel_time_max": 0.0,
            "rotation_chance": 0.0,
            "rotation_min_degrees": 90.0,
            "rotation_max_degrees": 180.0,
            "beat_alignment": 0.40,
            "beat_snap_tolerance": 0.07,
            "grid_subdivision": 4,
        },
        "hard": {
            "min_spacing": 0.22,
            "allowed": ["A", "B", "A_B", "UP", "DOWN"],
            "density": 0.76,
            "max_repeats": 2,
            "max_notes_per_bar": 7,
            "peak_threshold": 0.20,
            "combo_chance": 0.06,
            "travel_time_chance": 0.0,
            "travel_time_min": 1.85,
            "travel_time_max": 2.55,
            "rotation_chance": 0.0,
            "rotation_min_degrees": 90.0,
            "rotation_max_degrees": 180.0,
            "beat_alignment": 0.35,
            "beat_snap_tolerance": 0.06,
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


# -----------------------------------------------------------------------------
# Audio features
# -----------------------------------------------------------------------------


def load_audio(path: str) -> Tuple[np.ndarray, int, float]:
    progress(0.060, "Loading audio file")
    y, sr = librosa.load(path, sr=22050, mono=True)
    duration = float(librosa.get_duration(y=y, sr=sr))
    return np.asarray(y, dtype=np.float32), int(sr), duration


def build_features(y: np.ndarray, sr: int, duration: float, args: argparse.Namespace) -> FeaturePack:
    progress(0.180, "Building audio-anchor features")
    frame_times = librosa.frames_to_time(np.arange(1 + len(y) // HOP_LENGTH), sr=sr, hop_length=HOP_LENGTH)

    onset = librosa.onset.onset_strength(y=y, sr=sr, hop_length=HOP_LENGTH, aggregate=np.median)
    rms = librosa.feature.rms(y=y, hop_length=HOP_LENGTH)[0]

    if args.beat_analysis_mode in ("full", "studio") or args.tempo_search_mode in ("accurate", "studio"):
        progress(0.260, "Separating percussive and harmonic rhythm layers")
        harmonic_y, percussive_y = librosa.effects.hpss(y)
        percussive = librosa.onset.onset_strength(y=percussive_y, sr=sr, hop_length=HOP_LENGTH, aggregate=np.median)
        harmonic = librosa.onset.onset_strength(y=harmonic_y, sr=sr, hop_length=HOP_LENGTH, aggregate=np.median)
    else:
        percussive = onset.copy()
        harmonic = np.zeros_like(onset)

    progress(0.340, "Measuring low, mid, high, and melodic changes")
    mel = librosa.feature.melspectrogram(y=y, sr=sr, hop_length=HOP_LENGTH, n_mels=72, fmin=30.0, fmax=min(10000.0, sr / 2.0))
    log_mel = librosa.power_to_db(mel, ref=np.max)
    low_flux = positive_flux(log_mel[:18, :])
    mid_flux = positive_flux(log_mel[18:48, :])
    high_flux = positive_flux(log_mel[48:, :])
    mfcc = librosa.feature.mfcc(S=log_mel, n_mfcc=13)
    mfcc_flux = positive_flux(mfcc[1:, :])

    # Normalize each evidence source independently so vocals/guitar/drums can all win.
    onset_n = robust_normalize(onset)
    perc_n = robust_normalize(percussive)
    harm_n = robust_normalize(harmonic)
    low_n = robust_normalize(low_flux)
    mid_n = robust_normalize(mid_flux)
    high_n = robust_normalize(high_flux)
    mfcc_n = robust_normalize(mfcc_flux)
    rms_n = robust_normalize(rms)
    rms_flux = robust_normalize(np.maximum(np.diff(rms_n, prepend=rms_n[:1]), 0.0))

    min_len = min(len(onset_n), len(perc_n), len(harm_n), len(low_n), len(mid_n), len(high_n), len(mfcc_n), len(rms_n), len(frame_times))
    onset_n = onset_n[:min_len]
    perc_n = perc_n[:min_len]
    harm_n = harm_n[:min_len]
    low_n = low_n[:min_len]
    mid_n = mid_n[:min_len]
    high_n = high_n[:min_len]
    mfcc_n = mfcc_n[:min_len]
    rms_n = rms_n[:min_len]
    rms_flux = rms_flux[:min_len]
    frame_times = frame_times[:min_len]

    novelty = (
        0.24 * onset_n
        + 0.22 * perc_n
        + 0.16 * harm_n
        + 0.12 * high_n
        + 0.10 * low_n
        + 0.07 * mid_n
        + 0.06 * mfcc_n
        + 0.03 * rms_flux
    )
    # Do not over-smooth: we want true note/syllable timing, not a synthetic grid.
    novelty = robust_normalize(smooth(novelty, radius=1), 3.0, 97.0)

    return FeaturePack(
        y=y,
        sr=sr,
        duration=duration,
        frame_times=frame_times,
        novelty=novelty,
        onset=onset_n,
        percussive=perc_n,
        harmonic=harm_n,
        low_flux=low_n,
        mid_flux=mid_n,
        high_flux=high_n,
        mfcc_flux=mfcc_n,
        rms=rms_n,
    )


# -----------------------------------------------------------------------------
# Tempo / bars as context only
# -----------------------------------------------------------------------------


def beat_times_for(bpm: float, anchor: float, duration: float) -> np.ndarray:
    period = 60.0 / max(1.0, float(bpm))
    start = float(anchor)
    while start > 0.0:
        start -= period
    while start + period < 0.0:
        start += period
    return np.arange(start, duration + period, period, dtype=float)


def phase_score(features: FeaturePack, bpm: float, phase: float, duration: float, subdivision: int = 1) -> float:
    period = 60.0 / max(1.0, bpm) / max(1, subdivision)
    times = beat_times_for(60.0 / period, phase, min(duration, 150.0))
    times = times[(times >= 2.0) & (times <= min(duration - 1.0, 150.0))]
    if times.size < 8:
        return 0.0
    vals = sample_feature(features.novelty, features.frame_times, times)
    # Reward repeated strong evidence without making every subdivision equal.
    return float(np.mean(vals) + 0.35 * np.percentile(vals, 85))


def estimate_tempo(features: FeaturePack, args: argparse.Namespace, settings: Dict[str, object]) -> TempoResult:
    progress(0.430, "Estimating tempo context")
    onset_env = features.novelty
    tempo_raw, beat_frames = librosa.beat.beat_track(
        onset_envelope=onset_env,
        sr=features.sr,
        hop_length=HOP_LENGTH,
        start_bpm=float(args.force_tempo) if args.force_tempo else 120.0,
        tightness=float(args.beat_tightness),
        trim=False,
        units="frames",
    )
    detected = scalar(tempo_raw, 120.0)
    bpm = float(args.force_tempo) if args.force_tempo and args.force_tempo > 0.0 else detected

    # Keep tempo in a playable octave. If librosa picks half-time under 95 BPM, also consider double.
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

    # Initial phase from beat tracker, then refined by novelty on beats.
    if args.first_beat is not None:
        initial_phase = float(args.first_beat)
    elif len(beat_frames) > 0:
        initial_phase = float(librosa.frames_to_time(int(beat_frames[0]), sr=features.sr, hop_length=HOP_LENGTH))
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
            step = max(0.001, float(args.phase_scan_step))
            phases = list(np.arange(0.0, period, step))
        else:
            phases = [initial_phase % period]
        for phase in phases:
            score = phase_score(features, candidate_bpm, phase, features.duration, 1)
            # Lightly prefer sane BPMs over half/double if scores tie.
            score -= 0.003 * abs(candidate_bpm - detected)
            if score > best[0]:
                best = (score, candidate_bpm, float(phase))

    # Confidence is only a warning signal.
    scored = []
    for candidate_bpm in sorted(seen):
        period = 60.0 / candidate_bpm
        phase = best[2] % period
        scored.append((phase_score(features, candidate_bpm, phase, features.duration, 1), candidate_bpm, phase))
    scored.sort(key=lambda item: item[0], reverse=True)
    confidence = 1.0
    if len(scored) > 1 and scored[0][0] > 1e-8:
        confidence = float(np.clip((scored[0][0] - scored[1][0]) / scored[0][0], 0.0, 1.0))

    _, bpm, anchor = best
    period = 60.0 / bpm
    # Estimate bar start as the strongest of four beat positions, but only for grouping.
    beat_times = beat_times_for(bpm, anchor, features.duration)
    beat_values = sample_feature(features.low_flux * 0.45 + features.novelty * 0.55, features.frame_times, beat_times)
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


# -----------------------------------------------------------------------------
# Audio candidate detection and selection
# -----------------------------------------------------------------------------


def detect_audio_anchors(features: FeaturePack, settings: Dict[str, object], args: argparse.Namespace) -> List[Dict[str, float]]:
    progress(0.560, "Detecting real audio anchors")
    frame_step = HOP_LENGTH / float(features.sr)
    min_peak_distance = {
        "easy": 0.22,
        "medium": 0.13,
        "hard": 0.08,
    }[args.difficulty]
    distance_frames = max(1, int(round(min_peak_distance / frame_step)))
    threshold = float(settings.get("peak_threshold", 0.25))
    # Adaptive threshold: keep more in loud sections, fewer in quiet sections.
    height = max(0.08, threshold * 0.70)
    prominence = max(0.035, threshold * 0.20)
    peaks, props = find_peaks(features.novelty, height=height, prominence=prominence, distance=distance_frames)

    anchors: List[Dict[str, float]] = []
    for frame in peaks:
        t = float(features.frame_times[frame])
        if t < args.lead_in or t > max(args.lead_in, features.duration - args.lead_out):
            continue
        strength = float(features.novelty[frame])
        # Local evidence type for later input choice and score.
        percussion = float(features.percussive[frame])
        harmonic = float(features.harmonic[frame])
        low = float(features.low_flux[frame])
        high = float(features.high_flux[frame])
        mid = float(features.mid_flux[frame])
        melodic = float(features.mfcc_flux[frame])
        rms = float(features.rms[frame])
        anchors.append({
            "time": t,
            "intensity": float(np.clip(0.78 * strength + 0.22 * rms, 0.0, 1.0)),
            "importance": float(strength),
            "percussion": percussion,
            "harmonic": harmonic,
            "low": low,
            "mid": mid,
            "high": high,
            "melodic": melodic,
            "rms": rms,
        })
    return anchors


def beat_context_score(time_value: float, tempo: TempoResult, settings: Dict[str, object]) -> Tuple[float, float, int]:
    subdivision = max(1, int(settings.get("grid_subdivision", 4)))
    sub_period = tempo.beat_period / float(subdivision)
    if sub_period <= 0:
        return 0.0, 999.0, 0
    slot_float = round((time_value - tempo.beat_anchor) / sub_period)
    nearest = tempo.beat_anchor + slot_float * sub_period
    dist = abs(nearest - time_value)
    # Full beat/eighth/sixteenth distinction.
    slot_index = int(slot_float % (4 * subdivision))
    tolerance = float(settings.get("beat_snap_tolerance", 0.07))
    closeness = max(0.0, 1.0 - dist / max(0.001, tolerance * 1.5))
    if slot_index % subdivision == 0:
        metric = 1.0
    elif slot_index % max(1, subdivision // 2) == 0:
        metric = 0.70
    else:
        metric = 0.35
    return closeness * metric, dist, slot_index


def group_key_for_bar(time_value: float, tempo: TempoResult) -> int:
    bar_period = tempo.beat_period * 4.0
    if bar_period <= 0:
        return int(time_value // 2.0)
    return int(math.floor((time_value - tempo.bar_anchor) / bar_period))


def desired_count_for_bar(bar_anchors: List[Dict[str, float]], bar_energy: float, difficulty: str, settings: Dict[str, object], rng: np.random.Generator) -> int:
    if not bar_anchors:
        return 0
    density = float(settings.get("density", 0.6))
    max_per_bar = int(settings.get("max_notes_per_bar", 4))
    strong = sum(1 for a in bar_anchors if a["selectionScore"] >= 0.55)
    available = len(bar_anchors)
    if difficulty == "easy":
        base = 0.25 + 1.10 * bar_energy + 0.15 * strong
        maximum = min(max_per_bar, 1 if bar_energy < 0.35 else 2)
    elif difficulty == "medium":
        base = 0.45 + 1.70 * bar_energy + 0.22 * strong
        maximum = min(max_per_bar, 2 if bar_energy < 0.35 else 3 if bar_energy < 0.70 else 4)
    else:
        base = 0.85 + 2.70 * bar_energy + 0.32 * strong
        maximum = min(max_per_bar, 3 if bar_energy < 0.35 else 5 if bar_energy < 0.70 else 7)
    target = int(round(base * (0.65 + 0.55 * density)))
    # Never fill a bar just because density says so; cap by actual strong candidates.
    cap_by_evidence = max(1, strong + (1 if bar_energy > 0.65 else 0))
    return int(np.clip(target, 0, min(maximum, available, cap_by_evidence)))


def select_audio_anchors(anchors: List[Dict[str, float]], features: FeaturePack, tempo: TempoResult, settings: Dict[str, object], args: argparse.Namespace, rng: np.random.Generator) -> List[Dict[str, float]]:
    progress(0.680, "Selecting playable music-driven notes")
    if not anchors:
        return []
    beat_weight = float(settings.get("beat_alignment", 0.4))
    for a in anchors:
        ctx, dist, slot = beat_context_score(float(a["time"]), tempo, settings)
        a["beatScore"] = ctx
        a["beatDistance"] = dist
        a["slot"] = float(slot)
        # Audio dominates. Beat context only breaks ties and avoids awkward near-misses.
        a["selectionScore"] = float(
            0.72 * a["importance"]
            + 0.12 * a["harmonic"]
            + 0.08 * a["percussion"]
            + 0.05 * a["low"]
            + 0.03 * ctx * beat_weight
        )
        a["barIndex"] = float(group_key_for_bar(float(a["time"]), tempo))

    # Group by bar and normalize bar energy from actual candidate evidence.
    grouped: Dict[int, List[Dict[str, float]]] = {}
    for a in anchors:
        grouped.setdefault(int(a["barIndex"]), []).append(a)
    bar_strengths = []
    for items in grouped.values():
        scores = [float(a["selectionScore"]) for a in items]
        bar_strengths.append(0.60 * float(np.mean(scores)) + 0.40 * float(np.max(scores)))
    bar_strengths_n = robust_normalize(bar_strengths, 5.0, 95.0) if bar_strengths else []
    bar_energy_by_key = {key: float(val) for key, val in zip(grouped.keys(), bar_strengths_n)}

    selected: List[Dict[str, float]] = []
    min_spacing = float(settings.get("min_spacing", 0.38))
    for key in sorted(grouped.keys()):
        items = grouped[key]
        bar_energy = bar_energy_by_key.get(key, 0.0)
        target = desired_count_for_bar(items, bar_energy, args.difficulty, settings, rng)
        if target <= 0:
            continue
        # Highest-scoring anchors win, but preserve actual time ordering later.
        ranked = sorted(items, key=lambda a: (a["selectionScore"], a["importance"]), reverse=True)
        chosen: List[Dict[str, float]] = []
        for a in ranked:
            if len(chosen) >= target:
                break
            if any(abs(float(a["time"]) - float(b["time"])) < min_spacing for b in chosen):
                continue
            # Medium should not include weak accidental noise. Hard can go lower.
            floor = 0.30 if args.difficulty == "easy" else 0.22 if args.difficulty == "medium" else 0.16
            if float(a["selectionScore"]) < floor and bar_energy < 0.55:
                continue
            chosen.append(a)
        selected.extend(chosen)

    selected.sort(key=lambda a: float(a["time"]))
    # Cross-bar global spacing, replacing weaker notes if two are too close.
    filtered: List[Dict[str, float]] = []
    for a in selected:
        t = float(a["time"])
        if not filtered or t - float(filtered[-1]["time"]) >= min_spacing:
            filtered.append(a)
        elif float(a["selectionScore"]) > float(filtered[-1]["selectionScore"]):
            filtered[-1] = a
    # Apply timing offset at the end, preserving the real audio anchor relation in diagnostics.
    for a in filtered:
        a["audioTime"] = float(a["time"])
        a["time"] = float(a["time"]) + float(args.timing_offset)
    return filtered


# -----------------------------------------------------------------------------
# Events
# -----------------------------------------------------------------------------


def pick_obstacle(allowed: List[str], candidate: Dict[str, float], previous_type: Optional[str], repeat_count: int, settings: Dict[str, object], rng: np.random.Generator) -> str:
    simple = [value for value in allowed if value in BASIC_TYPES]
    combos = [value for value in allowed if "_" in value]
    if not simple:
        simple = [value for value in allowed if "_" not in value] or allowed[:]
    intensity = float(candidate.get("intensity", 0.0))
    slot = int(round(candidate.get("slot", 0.0)))
    combo_chance = float(settings.get("combo_chance", 0.0))
    if combos and intensity > 0.75 and rng.random() < combo_chance:
        return str(rng.choice(combos))
    # Sound-character hint: low/percussive anchors feel good on A/B; melodic/offbeat moments can use directions.
    if candidate.get("harmonic", 0.0) > candidate.get("percussion", 0.0) + 0.10:
        preferred = [value for value in ["UP", "DOWN", "A", "B"] if value in simple]
    elif slot % 4 == 0:
        preferred = [value for value in ["A", "B"] if value in simple]
    else:
        preferred = [value for value in ["A", "B", "UP", "DOWN"] if value in simple]
    if not preferred:
        preferred = simple
    obstacle_type = str(rng.choice(preferred))
    max_repeats = int(settings.get("max_repeats", 2))
    if previous_type is not None and obstacle_type == previous_type and repeat_count >= max_repeats - 1:
        alternatives = [value for value in preferred if value != previous_type] or [value for value in simple if value != previous_type]
        if alternatives:
            obstacle_type = str(rng.choice(alternatives))
    return obstacle_type


def get_event_travel_time(settings: Dict[str, object], default_travel_time: float, intensity: float, rng: np.random.Generator) -> float:
    chance = float(settings.get("travel_time_chance", 0.0))
    if chance <= 0.0 or rng.random() > chance:
        return 0.0
    minimum = float(settings.get("travel_time_min", 0.0))
    maximum = float(settings.get("travel_time_max", 0.0))
    if maximum <= 0.0 or maximum < minimum:
        return 0.0
    random_time = float(rng.uniform(minimum, maximum))
    biased_time = float(np.interp(float(intensity), [0.0, 1.0], [default_travel_time, random_time]))
    if abs(biased_time - default_travel_time) < 0.05:
        return 0.0
    return round(biased_time, 3)


def get_event_rotation(settings: Dict[str, object], intensity: float, rng: np.random.Generator) -> Tuple[bool, float]:
    chance = float(settings.get("rotation_chance", 0.0))
    if chance <= 0.0 or rng.random() > chance * max(0.35, float(intensity)):
        return False, 0.0
    minimum = float(settings.get("rotation_min_degrees", 0.0))
    maximum = float(settings.get("rotation_max_degrees", 0.0))
    degrees = float(rng.uniform(minimum, maximum))
    if maximum >= 180.0 and rng.random() < 0.65:
        degrees = 180.0
    if rng.random() < 0.5:
        degrees *= -1.0
    return True, round(degrees, 3)


def make_events(candidates: List[Dict[str, float]], settings: Dict[str, object], args: argparse.Namespace, rng: np.random.Generator) -> List[Dict[str, object]]:
    progress(0.800, "Assigning playable inputs")
    allowed = list(settings.get("allowed", BASIC_TYPES))
    events: List[Dict[str, object]] = []
    previous_type: Optional[str] = None
    repeat_count = 0
    for candidate in candidates:
        obstacle_type = pick_obstacle(allowed, candidate, previous_type, repeat_count, settings, rng)
        repeat_count = repeat_count + 1 if obstacle_type == previous_type else 0
        previous_type = obstacle_type
        rotate, rotation_degrees = get_event_rotation(settings, float(candidate.get("intensity", 0.0)), rng)
        events.append({
            "time": round(float(candidate["time"]), 3),
            "type": obstacle_type,
            "intensity": round(float(np.clip(candidate.get("intensity", 0.0), 0.0, 1.0)), 3),
            "travelTime": get_event_travel_time(settings, float(args.default_travel_time), float(candidate.get("intensity", 0.0)), rng),
            "rotateOnApproach": rotate,
            "spawnRotationDegrees": rotation_degrees,
        })
    return events


# -----------------------------------------------------------------------------
# Sections / diagnostics
# -----------------------------------------------------------------------------


def make_section_windows(duration: float, section_window: float) -> List[Tuple[float, float]]:
    windows = []
    start = 0.0
    while start < duration:
        end = min(start + section_window, duration)
        windows.append((start, end))
        start = end
    return windows


def detect_sections(features: FeaturePack, args: argparse.Namespace) -> List[Dict[str, object]]:
    windows = make_section_windows(features.duration, float(args.section_window))
    raw_scores = []
    for start, end in windows:
        mask = (features.frame_times >= start) & (features.frame_times < end)
        if not np.any(mask):
            raw_scores.append(0.0)
            continue
        score = 0.55 * float(np.mean(features.rms[mask])) + 0.30 * float(np.mean(features.novelty[mask])) + 0.15 * float(np.max(features.novelty[mask]))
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
            pd = float(prev["end"]) - float(prev["start"])
            d = end - start
            prev["energy"] = round((float(prev["energy"]) * pd + float(score) * d) / max(0.001, pd + d), 3)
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


def audio_anchor_summary(candidates: List[Dict[str, float]]) -> str:
    if not candidates:
        return "no selected audio anchors"
    strengths = np.asarray([float(c.get("importance", 0.0)) for c in candidates], dtype=float)
    beat_dists = np.asarray([float(c.get("beatDistance", 0.0)) for c in candidates], dtype=float)
    return (
        f"selected {len(candidates)} real peaks, "
        f"median peak {np.median(strengths):.3f}, "
        f"weak notes {100*np.mean(strengths < 0.25):.1f}%, "
        f"median grid distance {1000*np.median(beat_dists):.1f}ms"
    )


# -----------------------------------------------------------------------------
# Analyze
# -----------------------------------------------------------------------------


def analyze(args: argparse.Namespace) -> None:
    settings = difficulty_settings(args.difficulty)
    apply_overrides(settings, args)
    rng = np.random.default_rng(args.seed)

    progress(0.030, "Preparing chart settings")
    y, sr, duration = load_audio(args.input)
    features = build_features(y, sr, duration, args)
    tempo = estimate_tempo(features, args, settings)
    anchors = detect_audio_anchors(features, settings, args)
    selected = select_audio_anchors(anchors, features, tempo, settings, args, rng)
    events = make_events(selected, settings, args, rng)
    sections = detect_sections(features, args)

    progress(0.900, "Writing chart JSON")
    data = {
        "source": args.input,
        "difficulty": args.difficulty,
        "tempo": round(float(tempo.bpm), 4),
        "detectedTempo": round(float(tempo.detected_bpm), 4),
        "tempoGrid": "audio-anchors",
        "tempoSearchMode": args.tempo_search_mode,
        "chartStyle": "audio_anchor",
        "beatAnchor": round(float(tempo.beat_anchor), 6),
        "barAnchor": round(float(tempo.bar_anchor), 6),
        "duration": float(duration),
        "events": events,
        "sections": sections,
    }
    with open(args.output, "w", encoding="utf-8") as output_file:
        json.dump(data, output_file, indent=2)

    progress(0.970, "Building generation summary")
    candidates_text = ", ".join(f"{bpm:.2f}@{phase:.3f}s" for _, bpm, phase in tempo.candidates[:5])
    section_summary = ", ".join(f"{s['type']} {float(s['start']):.1f}-{float(s['end']):.1f}s" for s in sections)
    custom_events = sum(float(event["travelTime"]) > 0.0 or bool(event["rotateOnApproach"]) for event in events)
    print("Chart style: audio-anchor / music-driven")
    print(f"Tempo candidates: {candidates_text}")
    print(f"Tempo result: {tempo.bpm:.2f} BPM, beat anchor {tempo.beat_anchor:.3f}s, confidence {tempo.confidence:.3f}")
    print(f"Raw audio anchors found: {len(anchors)}")
    print(f"Generated final chart events: {len(events)}")
    print(f"Audio-anchor diagnostics: {audio_anchor_summary(selected)}")
    print(f"Allowed obstacles: {', '.join(settings['allowed'])}")
    print(f"Minimum spacing: {float(settings['min_spacing']):.2f}s, density: {float(settings['density']):.2f}")
    print(f"Event gaps: {event_gap_summary(events)}")
    print(f"Events with special travel time or rotation: {custom_events}")
    print(f"Generated {len(sections)} sections: {section_summary}")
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
    selection.add_argument("--min-spacing", type=float, default=None, help="Override difficulty spacing in seconds.")
    selection.add_argument("--density", type=float, default=None, help="Override note density from 0 to 1.")
    selection.add_argument("--importance-weight", type=float, default=0.82, help="Compatibility option; audio-anchor mode uses peak scoring.")
    selection.add_argument("--rhythm-phrasing", choices=["smart", "arcade", "off", "audio"], default="audio", help="Compatibility option; audio-anchor mode ignores pattern templates.")
    selection.add_argument("--bar-beats", type=float, default=4.0, help="Beats per bar. Used for selection limits only.")
    selection.add_argument("--phrase-lock-strength", type=float, default=0.0, help="Compatibility option; audio-anchor mode does not phrase-lock.")
    selection.add_argument("--max-repeats", type=int, default=None, help="Maximum repeated obstacle type before forcing variety.")
    selection.add_argument("--allowed-types", default=None, help="Comma-separated obstacle list. Valid: A,B,A_B,UP,DOWN,A_UP,A_DOWN,B_UP,B_DOWN.")

    timing = parser.add_argument_group("beat and timing alignment")
    timing.add_argument("--beat-alignment", type=float, default=None, help="Beat-context weight. Audio anchors still dominate.")
    timing.add_argument("--beat-snap-tolerance", type=float, default=None, help="Grid diagnostics tolerance in seconds.")
    timing.add_argument("--grid-subdivision", type=int, default=None, help="Subdivisions per beat used for diagnostics and tie-breaking.")
    timing.add_argument("--timing-offset", type=float, default=0.0, help="Seconds added to every final event. Negative moves the chart earlier; positive moves it later.")
    timing.add_argument("--beat-tightness", type=float, default=100.0, help="How strictly librosa's initial beat tracker follows tempo.")
    timing.add_argument("--force-tempo", type=float, default=None, help="Optional BPM override if automatic tempo picks the wrong pulse.")
    timing.add_argument("--first-beat", type=float, default=None, help="Optional beat phase/first beat time in seconds.")
    timing.add_argument("--tempo-grid", choices=["steady", "detected", "bar-smart", "audio-anchors"], default="audio-anchors", help="Compatibility option. Audio-anchor mode uses real audio peaks.")
    timing.add_argument("--tempo-search-mode", choices=["fast", "accurate", "studio"], default="fast", help="fast trusts librosa BPM; accurate/studio scan BPM and phase.")
    timing.add_argument("--tempo-scan-min", type=float, default=70.0, help="Minimum BPM checked by accurate tempo search.")
    timing.add_argument("--tempo-scan-max", type=float, default=190.0, help="Maximum BPM checked by accurate tempo search.")
    timing.add_argument("--tempo-scan-step", type=float, default=0.25, help="BPM step used by accurate tempo search. Lower is slower and more precise.")
    timing.add_argument("--phase-scan-step", type=float, default=0.004, help="Seconds between phase candidates. Lower is slower and more precise.")
    timing.add_argument("--beat-analysis-mode", choices=["fast", "full", "studio"], default="fast", help="full/studio use HPSS and multi-band features.")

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
