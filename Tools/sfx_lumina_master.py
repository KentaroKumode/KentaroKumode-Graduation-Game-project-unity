"""Lumina SFX Studio Runner & Heavy Full-Band Theatrical (ケレン味) Mastering Library.

Full-band 44,100 Hz mono float32 (PCM_16 on disk) SFX production toolkit wrapping
`Captures/sfx_trial/lumina-sfx` (`scripts/remix.mjs` & `catalog.json`) with a
heavy sub-bass and crisp theatrical mastering bus:

- Lumina CLI wrappers:
  - `render_lumina`: renders a single Lumina catalog recipe via `scripts/remix.mjs`
  - `render_lumina_spec`: renders a multi-layer JSON arrangement via `--spec`
  - `search_lumina`: fast catalog search (offline `catalog.json` or `--intent` ranking)
- Mastering & chest-weight helpers:
  - `lumina_master_bus`: 32 Hz infrasonic HPF, 115 Hz RBJ low-shelf sub weight,
    250 Hz body, 3.5 kHz presence clarity, 14.5 kHz wide-open ceiling, warm `tanh`
    drive, dry trimming, and optional exact seamless loop crossfade
  - `sub_impact` & `sub_riser`: pure physical chest-weight sub layers (<155 Hz)
- Mix, trim & audition reel utilities:
  - `load_wav`, `save_wav`, `mix_layers`, `trim_dry`, `pitch_shift_resample`,
    `spectral_bands`, `audio_check`, `build_audition_reel`
"""

from __future__ import annotations

from fractions import Fraction
import json
import os
import re
import subprocess
import tempfile
from math import gcd
from pathlib import Path
from typing import Any, Optional, Sequence, Union

import numpy as np
import soundfile as sf
from scipy.ndimage import uniform_filter1d
from scipy.signal import butter, resample_poly, sosfilt

REPO_ROOT = Path(__file__).resolve().parents[1]
SR: int = 44100
LUMINA_DIR: str = str(REPO_ROOT / "Captures" / "sfx_trial" / "lumina-sfx")

_VALID_SPACES = frozenset({
    "dry",
    "small_room",
    "hallway",
    "outdoor_open",
    "canyon_echo",
    "underwater",
    "outdoor",
    "cavern",
})

_CATALOG_CACHE: Optional[list[dict[str, Any]]] = None


# ---------------------------------------------------------------------------
# Internal DSP, Filtering & Validation Helpers
# ---------------------------------------------------------------------------

def _to_mono_f64(x: Any) -> np.ndarray:
    arr = np.asarray(x, dtype=np.float64)
    if arr.ndim > 1:
        arr = np.mean(arr, axis=1)
    return np.nan_to_num(arr.ravel(), nan=0.0, posinf=0.0, neginf=0.0)


def _resample_clean(x: np.ndarray, src_sr: int, dst_sr: int) -> np.ndarray:
    if src_sr == dst_sr or len(x) == 0:
        return x.astype(np.float64, copy=False)
    g = gcd(int(src_sr), int(dst_sr))
    up = int(dst_sr) // g
    down = int(src_sr) // g
    return resample_poly(x, up, down).astype(np.float64)


def _butter_hp(x: np.ndarray, hz: float, order: int = 2, sr: int = SR) -> np.ndarray:
    if len(x) < 16 or hz <= 0.0:
        return x
    wn = min(float(hz), sr * 0.45)
    sos = butter(int(order), wn, btype="highpass", fs=sr, output="sos")
    return sosfilt(sos, x)


def _butter_lp(x: np.ndarray, hz: float, order: int = 2, sr: int = SR) -> np.ndarray:
    if len(x) < 16 or hz <= 0.0 or hz >= sr * 0.48:
        return x
    wn = min(float(hz), sr * 0.48)
    sos = butter(int(order), wn, btype="lowpass", fs=sr, output="sos")
    return sosfilt(sos, x)


def _rbj_low_shelf(
    x: np.ndarray,
    fc: float,
    gain_db: float,
    slope: float = 0.9,
    sr: int = SR,
) -> np.ndarray:
    """RBJ Audio EQ Cookbook low-shelf biquad filter."""
    if len(x) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= sr * 0.48:
        return x
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(sr)
    cos_w0 = np.cos(w0)
    sin_w0 = np.sin(w0)
    s_safe = max(0.2, min(1.5, float(slope)))
    inner = max(1e-6, (a + 1.0 / a) * (1.0 / s_safe - 1.0) + 2.0)
    alpha = 0.5 * sin_w0 * np.sqrt(inner)
    two_sqrt_a_alpha = 2.0 * np.sqrt(a) * alpha

    b0 = a * ((a + 1.0) - (a - 1.0) * cos_w0 + two_sqrt_a_alpha)
    b1 = 2.0 * a * ((a - 1.0) - (a + 1.0) * cos_w0)
    b2 = a * ((a + 1.0) - (a - 1.0) * cos_w0 - two_sqrt_a_alpha)
    a0 = (a + 1.0) + (a - 1.0) * cos_w0 + two_sqrt_a_alpha
    a1 = -2.0 * ((a - 1.0) + (a + 1.0) * cos_w0)
    a2 = (a + 1.0) + (a - 1.0) * cos_w0 - two_sqrt_a_alpha

    sos = np.array(
        [[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]],
        dtype=np.float64,
    )
    return sosfilt(sos, x)


def _rbj_peaking(
    x: np.ndarray,
    fc: float,
    q: float,
    gain_db: float,
    sr: int = SR,
) -> np.ndarray:
    """RBJ Audio EQ Cookbook peaking biquad filter."""
    if len(x) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= sr * 0.48:
        return x
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(sr)
    cos_w0 = np.cos(w0)
    alpha = np.sin(w0) / (2.0 * max(0.1, float(q)))

    b0 = 1.0 + alpha * a
    b1 = -2.0 * cos_w0
    b2 = 1.0 - alpha * a
    a0 = 1.0 + alpha / a
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha / a

    sos = np.array(
        [[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]],
        dtype=np.float64,
    )
    return sosfilt(sos, x)


def _smooth_taper_start(x: np.ndarray, fade_sec: float = 0.0005, sr: int = SR) -> np.ndarray:
    if len(x) < 4 or fade_sec <= 0.0:
        return x
    n = min(len(x) // 4, max(3, int(round(fade_sec * sr))))
    t = np.linspace(0.0, np.pi, n, dtype=np.float64)
    x[:n] *= 0.5 * (1.0 - np.cos(t))
    return x


def _smooth_taper_end(x: np.ndarray, fade_sec: float = 0.020, sr: int = SR) -> np.ndarray:
    if len(x) < 4 or fade_sec <= 0.0:
        return x
    n = min(len(x) // 2, max(4, int(round(fade_sec * sr))))
    t = np.linspace(0.0, np.pi, n, dtype=np.float64)
    x[-n:] *= 0.5 * (1.0 + np.cos(t))
    return x


def _make_lumina_id(raw_stem: str, forbid_ids: Optional[set[str]] = None) -> str:
    """Convert any filename/stem into a valid Lumina hyphenated id distinct from sources."""
    s = re.sub(r"[^a-z0-9]+", "-", str(raw_stem).lower()).strip("-")
    if not s:
        s = "lumina-cue"
    forbidden = forbid_ids or set()
    if s in forbidden or not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", s):
        s = f"{s}-render"
    while s in forbidden:
        s = f"{s}-out"
    return s


def _collect_spec_ids(spec: dict[str, Any]) -> set[str]:
    """Collect all leaf recipe IDs referenced in a Lumina spec dict."""
    ids: set[str] = set()
    for layer in spec.get("layers", []) or []:
        if isinstance(layer, dict):
            if isinstance(layer.get("id"), str):
                ids.add(layer["id"])
            if isinstance(layer.get("design"), dict):
                ids.update(_collect_spec_ids(layer["design"]))
    return ids


def _run_node(args: list[str], lumina_dir: str = LUMINA_DIR) -> subprocess.CompletedProcess:
    proc = subprocess.run(
        ["node", *args],
        cwd=lumina_dir,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )
    if proc.returncode != 0:
        detail = "\n".join(p for p in (proc.stdout.strip(), proc.stderr.strip()) if p)
        raise RuntimeError(f"Lumina CLI failed (`node {' '.join(args)}`, code={proc.returncode}):\n{detail}")
    return proc


# ---------------------------------------------------------------------------
# Basic WAV I/O, Pitch, Trim & Mixing Utilities
# ---------------------------------------------------------------------------

def load_wav(path: str, sr: int = SR) -> np.ndarray:
    """Load WAV file as mono float32 resampled cleanly to `sr` Hz."""
    data, file_sr = sf.read(path, dtype="float64", always_2d=False)
    y = _to_mono_f64(data)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)
    if int(file_sr) != int(sr):
        y = _resample_clean(y, int(file_sr), int(sr))
    return np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


def save_wav(path: str, x: np.ndarray, sr: int = SR) -> str:
    """Save mono audio buffer as 16-bit PCM WAV (`PCM_16`) at `sr` Hz."""
    parent = os.path.dirname(os.path.abspath(path))
    if parent:
        os.makedirs(parent, exist_ok=True)
    y = _to_mono_f64(x)
    y = np.clip(y, -0.9999, 0.9999).astype(np.float32)
    sf.write(path, y, int(sr), subtype="PCM_16")
    return path


def mix_layers(*layers: tuple[Any, ...], sr: int = SR) -> np.ndarray:
    """Mix `(sig, t_sec, gain)` tuples into one mono float32 buffer.

    Also accepts 2-tuples `(sig, t_sec)` with implicit `gain=1.0`.
    """
    parsed: list[tuple[np.ndarray, int, float]] = []
    max_len = 0
    for item in layers:
        if item is None:
            continue
        if len(item) == 2:
            sig_raw, t_sec = item
            gain = 1.0
        elif len(item) == 3:
            sig_raw, t_sec, gain = item
        else:
            raise ValueError(f"Expected (sig, t_sec, gain) tuple, got length {len(item)}")

        if sig_raw is None:
            continue
        sig = _to_mono_f64(sig_raw)
        if len(sig) == 0 or abs(float(gain)) < 1e-12:
            continue
        i0 = int(round(float(t_sec) * float(sr)))
        if i0 < 0:
            trim_head = -i0
            if trim_head >= len(sig):
                continue
            sig = sig[trim_head:]
            i0 = 0
        parsed.append((sig, i0, float(gain)))
        max_len = max(max_len, i0 + len(sig))

    if max_len <= 0:
        return np.zeros(1, dtype=np.float32)

    out = np.zeros(max_len, dtype=np.float64)
    for sig, i0, gain in parsed:
        out[i0 : i0 + len(sig)] += sig * gain
    return np.nan_to_num(out, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


def trim_dry(
    x: np.ndarray,
    max_dur: Optional[float] = None,
    trim_db: float = -44.0,
    fade_out: float = 0.018,
    sr: int = SR,
) -> np.ndarray:
    """Trim leading/trailing silence below `trim_db` while preserving attack transients."""
    y = _to_mono_f64(x)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)

    y -= float(np.mean(y))
    pk = float(np.max(np.abs(y)))
    if pk < 1e-10:
        n_out = len(y) if max_dur is None else max(1, min(len(y), int(round(float(max_dur) * sr))))
        return np.zeros(n_out, dtype=np.float32)

    trim_lin = pk * (10.0 ** (float(trim_db) / 20.0))
    above = np.where(np.abs(y) >= trim_lin)[0]
    if len(above) == 0:
        return np.zeros(1, dtype=np.float32)

    pre_roll = int(round(0.0015 * sr))
    start = max(0, int(above[0]) - pre_roll)
    y = y[start:].copy()

    win_tail = max(4, int(round(0.004 * sr)))
    abs_smooth = uniform_filter1d(np.abs(y), size=win_tail, mode="nearest")
    end_hits = np.where((np.abs(y) >= trim_lin) | (abs_smooth >= trim_lin * 0.7))[0]
    fade_n = max(8, int(round(max(0.002, float(fade_out)) * sr)))
    if len(end_hits) > 0:
        stop = min(len(y), int(end_hits[-1]) + 1 + min(fade_n, int(round(0.025 * sr))))
        y = y[:stop]

    if max_dur is not None:
        max_n = max(1, int(round(float(max_dur) * sr)))
        if len(y) > max_n:
            y = y[:max_n]

    if start > 0:
        _smooth_taper_start(y, fade_sec=0.0004, sr=sr)
    _smooth_taper_end(y, fade_sec=min(float(fade_out), len(y) / float(sr) * 0.45), sr=sr)

    y -= float(np.mean(y))
    return np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


def pitch_shift_resample(x: np.ndarray, semitones: float, sr: int = SR) -> np.ndarray:
    """Anti-aliased varispeed pitch shift by `semitones` (positive = higher & shorter)."""
    y = _to_mono_f64(x)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)
    semi = float(semitones)
    if abs(semi) < 1e-6:
        return y.astype(np.float32)
    ratio = 2.0 ** (semi / 12.0)
    frac = Fraction(1.0 / ratio).limit_denominator(512)
    shifted = resample_poly(y, frac.numerator, frac.denominator).astype(np.float64)
    return np.nan_to_num(shifted, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


# ---------------------------------------------------------------------------
# Lumina SFX CLI & Catalog Wrappers
# ---------------------------------------------------------------------------

def _load_catalog(lumina_dir: str = LUMINA_DIR) -> list[dict[str, Any]]:
    global _CATALOG_CACHE
    if _CATALOG_CACHE is None or lumina_dir != LUMINA_DIR:
        cat_path = os.path.join(lumina_dir, "catalog.json")
        with open(cat_path, "r", encoding="utf-8") as f:
            data = json.load(f)
        sounds = list(data.get("sounds", []))
        if lumina_dir == LUMINA_DIR:
            _CATALOG_CACHE = sounds
        return sounds
    return _CATALOG_CACHE


def _sound_search_text(sound: dict[str, Any]) -> str:
    parts: list[str] = [
        str(sound.get("id", "")),
        str(sound.get("name", "")),
        str(sound.get("category", "")),
        str(sound.get("collection", "")),
        str(sound.get("perspective", "")),
    ]
    for key in ("tags", "fieldContents", "soloQueries", "contains", "components"):
        val = sound.get(key)
        if isinstance(val, list):
            parts.extend(str(item) for item in val)
    rec = sound.get("recording")
    if isinstance(rec, dict) and rec.get("title"):
        parts.append(str(rec["title"]))
    for extra in sound.get("additionalRecordings") or []:
        if isinstance(extra, dict) and extra.get("title"):
            parts.append(str(extra["title"]))
    markers = sound.get("markers")
    if isinstance(markers, dict):
        parts.extend(str(k) for k in markers.keys())
    return " ".join(parts).lower()


def search_lumina(
    query: Optional[str] = None,
    intent: Optional[str] = None,
    isolated: bool = True,
    limit: int = 15,
) -> list[dict[str, Any]]:
    """Search Lumina SFX catalog offline by keywords (`query`) or natural intent (`intent`)."""
    lim = max(1, int(limit))
    terms = [t.lower() for t in (query or "").split() if t.strip()]

    if intent is not None and str(intent).strip():
        args = ["scripts/search.mjs", "--intent", str(intent).strip(), "--json"]
        if isolated:
            args.append("--isolated")
        if not terms:
            args.extend(["--limit", str(lim)])
        try:
            proc = _run_node(args, lumina_dir=LUMINA_DIR)
            ranked = json.loads(proc.stdout)
            if isinstance(ranked, list):
                if terms:
                    ranked = [s for s in ranked if all(t in _sound_search_text(s) for t in terms)]
                return ranked[:lim]
        except Exception:
            if not terms:
                terms = [t.lower() for t in str(intent).split() if len(t) > 1]

    sounds = _load_catalog(LUMINA_DIR)
    matches: list[tuple[int, dict[str, Any]]] = []
    q_lower = (query or "").strip().lower()
    for sound in sounds:
        if isolated and sound.get("isolation") != "isolated":
            continue
        blob = _sound_search_text(sound)
        if terms and not all(t in blob for t in terms):
            continue
        # Rank exact/id/name matches ahead of tag/description matches
        score = 0
        sid = str(sound.get("id", "")).lower()
        sname = str(sound.get("name", "")).lower()
        if q_lower and sid == q_lower:
            score += 100
        elif q_lower and q_lower in sid:
            score += 40
        if q_lower and q_lower in sname:
            score += 30
        for t in terms:
            if t in sid:
                score += 10
            if t in sname:
                score += 6
        matches.append((score, sound))

    matches.sort(key=lambda pair: (-pair[0], str(pair[1].get("id", ""))))
    return [pair[1] for pair in matches[:lim]]


def render_lumina(
    recipe_id: str,
    out_wav: Optional[str] = None,
    punch: Optional[float] = None,
    size: Optional[float] = None,
    grit: Optional[float] = None,
    speed: Optional[float] = None,
    pitch_shift: Optional[float] = None,
    fit_sec: Optional[float] = None,
    space: Optional[str] = "dry",
    wetness: Optional[float] = 0.0,
    params: Optional[Union[dict[str, float], str]] = None,
    seed: Optional[int] = None,
) -> np.ndarray:
    """Render one Lumina catalog recipe via `scripts/remix.mjs` to mono float32 @ 44100 Hz.

    Note: `scripts/remix.mjs` renders deterministically via Lumina's QA seed and does not
    expose a `--seed` CLI option; `seed` is accepted for caller signature compatibility.
    """
    _ = seed  # Accepted for signature parity; remix.mjs rejects unknown `--seed` flag.
    if fit_sec is not None and speed is not None:
        raise ValueError("Cannot pass both `fit_sec` and `speed` to `scripts/remix.mjs`")
    if space is not None and space not in _VALID_SPACES:
        raise ValueError(f"Unsupported space {space!r}; expected one of {sorted(_VALID_SPACES)}")

    raw_stem = os.path.splitext(os.path.basename(out_wav))[0] if out_wav else f"{recipe_id}-cue"
    out_id = _make_lumina_id(raw_stem, forbid_ids={recipe_id})

    with tempfile.TemporaryDirectory(prefix="lumina_one_") as tmp_dir:
        cmd: list[str] = [
            "scripts/remix.mjs",
            recipe_id,
            "--id",
            out_id,
            "--format",
            "wav",
            "--dest",
            tmp_dir,
        ]
        if punch is not None:
            cmd.extend(["--punch", f"{float(punch):.6g}"])
        if size is not None:
            cmd.extend(["--size", f"{float(size):.6g}"])
        if grit is not None:
            cmd.extend(["--grit", f"{float(grit):.6g}"])
        if speed is not None:
            cmd.extend(["--speed", f"{float(speed):.6g}"])
        if pitch_shift is not None:
            cmd.append(f"--pitchShift={float(pitch_shift):.6g}")
        if fit_sec is not None:
            cmd.extend(["--fit-seconds", f"{float(fit_sec):.6g}"])
        if space is not None:
            cmd.extend(["--space", str(space)])
        if wetness is not None:
            cmd.extend(["--wetness", f"{float(wetness):.6g}"])
        if params is not None:
            p_str = json.dumps(params) if isinstance(params, dict) else str(params)
            cmd.extend(["--params", p_str])

        _run_node(cmd, lumina_dir=LUMINA_DIR)
        rendered_wav = os.path.join(tmp_dir, f"{out_id}.wav")
        if not os.path.isfile(rendered_wav):
            raise FileNotFoundError(f"Expected rendered Lumina WAV missing: {rendered_wav}")
        audio = load_wav(rendered_wav, sr=SR)

    if out_wav:
        save_wav(out_wav, audio, sr=SR)
    return audio


def render_lumina_spec(
    spec_dict: dict[str, Any],
    tmp_dir: Optional[str] = None,
) -> np.ndarray:
    """Render a multi-layer Lumina JSON arrangement (`--spec`) to mono float32 @ 44100 Hz."""
    if not isinstance(spec_dict, dict):
        raise TypeError("spec_dict must be a dict")

    spec = dict(spec_dict)
    leaf_ids = _collect_spec_ids(spec)
    raw_id = str(spec.get("id") or "lumina-spec-cue")
    spec["id"] = _make_lumina_id(raw_id, forbid_ids=leaf_ids)

    if tmp_dir:
        os.makedirs(tmp_dir, exist_ok=True)

    with tempfile.TemporaryDirectory(prefix="lumina_spec_", dir=tmp_dir) as work_dir:
        spec_path = os.path.join(work_dir, "design.json")
        dest_dir = os.path.join(work_dir, "out")
        os.makedirs(dest_dir, exist_ok=True)
        with open(spec_path, "w", encoding="utf-8") as f:
            json.dump(spec, f, indent=2)

        _run_node(
            [
                "scripts/remix.mjs",
                "--spec",
                spec_path,
                "--format",
                "wav",
                "--dest",
                dest_dir,
            ],
            lumina_dir=LUMINA_DIR,
        )
        rendered_wav = os.path.join(dest_dir, f"{spec['id']}.wav")
        if not os.path.isfile(rendered_wav):
            raise FileNotFoundError(f"Expected rendered Lumina spec WAV missing: {rendered_wav}")
        return load_wav(rendered_wav, sr=SR)


# ---------------------------------------------------------------------------
# Pure Physical Sub-Bass Chest Weight Helpers (< 155 Hz)
# ---------------------------------------------------------------------------

def sub_impact(
    dur: float = 0.22,
    f0: float = 115.0,
    f1: float = 34.0,
    gain: float = 0.65,
    tau: float = 0.085,
    sr: int = SR,
) -> np.ndarray:
    """Pure physical felt sub-bass shockwave (<155 Hz low-passed, zero synth note)."""
    n = max(16, int(round(float(dur) * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)

    tau_s = max(0.012, float(tau))
    sweep_tau = max(0.008, tau_s * 0.30)
    f_inst = float(f1) + (float(f0) - float(f1)) * np.exp(-t / sweep_tau)
    phase = 2.0 * np.pi * np.cumsum(f_inst) / float(sr)

    atk_s = min(0.003, dur * 0.08)
    env = np.exp(-t / tau_s)
    if atk_s > 0.0:
        m = t < atk_s
        if np.any(m):
            env[m] *= 0.5 * (1.0 - np.cos(np.pi * t[m] / atk_s))

    # Pure sine drop + subtle air-thump transient impulse, strictly <150 Hz
    rng = np.random.default_rng(7919)
    air = _butter_lp(rng.standard_normal(n), 110.0, order=4, sr=sr) * np.exp(-t / 0.028)
    air_pk = float(np.max(np.abs(air)))
    if air_pk > 1e-9:
        air /= air_pk

    sig = (np.sin(phase) + 0.14 * air) * env
    sig = _butter_lp(sig, 148.0, order=4, sr=sr)
    sig = _butter_hp(sig, 26.0, order=2, sr=sr)
    _smooth_taper_end(sig, fade_sec=min(0.018, dur * 0.25), sr=sr)
    sig -= float(np.mean(sig))

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-12:
        sig *= float(gain) / pk
    return np.nan_to_num(sig, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


def sub_riser(
    dur: float = 0.65,
    f0: float = 46.0,
    f1: float = 125.0,
    gain: float = 0.50,
    sr: int = SR,
) -> np.ndarray:
    """Pure physical felt sub-bass pressure swell (<155 Hz low-passed, zero synth note)."""
    n = max(16, int(round(float(dur) * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)
    u = np.linspace(0.0, 1.0, n, dtype=np.float64)

    f_lo = max(24.0, float(f0))
    f_hi = min(145.0, max(f_lo + 4.0, float(f1)))
    f_inst = f_lo * ((f_hi / f_lo) ** (u ** 1.35))
    phase = 2.0 * np.pi * np.cumsum(f_inst) / float(sr)

    env = (u ** 1.85)
    _smooth_taper_start(env, fade_sec=min(0.025, dur * 0.15), sr=sr)
    _smooth_taper_end(env, fade_sec=min(0.012, dur * 0.08), sr=sr)

    rng = np.random.default_rng(104729)
    rumble = _butter_lp(rng.standard_normal(n), 130.0, order=4, sr=sr)
    r_pk = float(np.max(np.abs(rumble)))
    if r_pk > 1e-9:
        rumble /= r_pk

    sig = (0.78 * np.sin(phase) + 0.35 * rumble) * env
    sig = _butter_lp(sig, 148.0, order=4, sr=sr)
    sig = _butter_hp(sig, 26.0, order=2, sr=sr)
    _smooth_taper_end(sig, fade_sec=min(0.010, dur * 0.08), sr=sr)
    sig -= float(np.mean(sig))

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-12:
        sig *= float(gain) / pk
    return np.nan_to_num(sig, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


# ---------------------------------------------------------------------------
# Heavy Full-Band Theatrical (ケレン味) Mastering Bus
# ---------------------------------------------------------------------------

def _apply_seamless_loop(y: np.ndarray, loop_sec: float, sr: int = SR) -> np.ndarray:
    """Force exact `loop_sec` duration and seamless wrap continuity (`|x[0] - x[-1]| < 1e-4`)."""
    n_loop = max(32, int(round(float(loop_sec) * sr)))
    if len(y) == 0:
        return np.zeros(n_loop, dtype=np.float64)

    if len(y) > n_loop:
        overlap = min(n_loop // 4, max(32, int(round(0.055 * sr))), len(y) - n_loop)
        out = y[:n_loop].copy()
        if overlap >= 4:
            tail = y[n_loop : n_loop + overlap]
            w = 0.5 * (1.0 - np.cos(np.pi * np.arange(overlap, dtype=np.float64) / float(overlap - 1)))
            out[:overlap] = tail * (1.0 - w) + out[:overlap] * w
    else:
        if len(y) < n_loop:
            # Tile with short crossfade if input is shorter than target loop_sec
            out = np.zeros(n_loop, dtype=np.float64)
            pos = 0
            xf = min(len(y) // 4, max(8, int(round(0.025 * sr))))
            while pos < n_loop:
                take = min(len(y), n_loop - pos)
                if pos == 0 or xf < 4:
                    out[pos : pos + take] = y[:take]
                else:
                    blend_n = min(xf, take, pos)
                    w = 0.5 * (1.0 - np.cos(np.pi * np.arange(blend_n, dtype=np.float64) / float(blend_n - 1)))
                    out[pos : pos + blend_n] = out[pos - blend_n : pos] * (1.0 - w) + y[:blend_n] * w
                    if take > blend_n:
                        out[pos + blend_n : pos + take] = y[blend_n:take]
                pos += max(1, take)
        else:
            out = y.copy()

    # Ultra-short zero-step boundary polish so |out[0] - out[-1]| < 1e-6 even for loud LF/HF content
    edge_n = min(n_loop // 16, max(12, int(round(0.0015 * sr))))
    mid = 0.5 * (out[0] + out[-1])
    d0 = mid - out[0]
    d1 = mid - out[-1]
    ramp = 0.5 * (1.0 + np.cos(np.pi * np.arange(edge_n, dtype=np.float64) / float(edge_n)))
    out[:edge_n] += d0 * ramp
    out[-edge_n:] += d1 * ramp[::-1]
    return out


def lumina_master_bus(
    x: np.ndarray,
    peak_db: float = -4.5,
    hp_hz: float = 32.0,
    sub_boost_db: float = 3.5,
    sub_fc: float = 115.0,
    body_db: float = 1.0,
    presence_db: float = 1.5,
    lp_hz: float = 14500.0,
    drive: float = 1.45,
    trim: bool = True,
    max_dur: Optional[float] = None,
    fade_out: float = 0.020,
    loop_sec: float = 0.0,
) -> np.ndarray:
    """Heavy full-band theatrical (ケレン味) mastering bus at 44100 Hz.

    Chain:
    1. DC strip & optional dry silence trim (non-loop cues)
    2. 2nd-order Butterworth HPF (`hp_hz=32 Hz`) — preserves 100% of 40–160 Hz sub-bass
    3. RBJ low-shelf (`sub_fc=115 Hz`, `sub_boost_db`) for chest weight
    4. RBJ body peak (`250 Hz`, `body_db`) + presence clarity (`3500 Hz`, `presence_db`)
    5. Smooth warm `tanh` punch saturation (`drive`)
    6. Gentle 2nd-order wide-open ceiling LPF (`lp_hz=14500 Hz`, zero muffle)
    7. Seamless loop crossfade (`loop_sec > 0`) OR `max_dur` crop + smooth `fade_out`
    8. Peak normalization to `peak_db` (clamped `< 0.998`), zero DC, zero NaNs
    """
    y = _to_mono_f64(x)
    if len(y) == 0:
        n_empty = max(1, int(round(float(loop_sec) * SR))) if loop_sec > 0.0 else 1
        return np.zeros(n_empty, dtype=np.float32)

    y -= float(np.mean(y))
    if float(np.max(np.abs(y))) < 1e-10:
        if loop_sec > 0.0:
            n_out = max(1, int(round(float(loop_sec) * SR)))
        elif max_dur is not None:
            n_out = max(1, min(len(y), int(round(float(max_dur) * SR))))
        else:
            n_out = len(y)
        return np.zeros(n_out, dtype=np.float32)

    is_loop = float(loop_sec) > 0.0
    if trim and not is_loop:
        # Leave small tail slack during trim so EQ filters ring naturally, then crop after
        pre_max = None if max_dur is None else float(max_dur) + 0.025
        y = trim_dry(y, max_dur=pre_max, trim_db=-44.0, fade_out=fade_out, sr=SR).astype(np.float64)

    # 1. Infrasonic DC/rumble protection only (32 Hz 2nd-order)
    if hp_hz is not None and float(hp_hz) > 0.0:
        y = _butter_hp(y, float(hp_hz), order=2, sr=SR)

    # 2. Heavy sub-bass low-shelf + warm body + crisp presence clarity
    if sub_boost_db is not None and abs(float(sub_boost_db)) > 1e-4:
        y = _rbj_low_shelf(y, float(sub_fc), float(sub_boost_db), slope=0.9, sr=SR)
    if body_db is not None and abs(float(body_db)) > 1e-4:
        y = _rbj_peaking(y, 250.0, q=0.85, gain_db=float(body_db), sr=SR)
    if presence_db is not None and abs(float(presence_db)) > 1e-4:
        y = _rbj_peaking(y, 3500.0, q=0.90, gain_db=float(presence_db), sr=SR)

    # 3. Warm punch saturation (preserves transient bite while thickening body/sub)
    drv = float(drive)
    if drv > 1.0:
        pk_pre = float(np.max(np.abs(y)))
        if pk_pre > 1e-12:
            y_unit = y / pk_pre
            y = (np.tanh(y_unit * drv) / np.tanh(drv)) * pk_pre

    # 4. Wide-open 2nd-order ceiling (tames saturation harmonics above 14.5 kHz, zero muffle)
    if lp_hz is not None and 0.0 < float(lp_hz) < SR * 0.48:
        y = _butter_lp(y, float(lp_hz), order=2, sr=SR)

    # 5. Seamless loop OR duration cap + clean fade-out
    if is_loop:
        y = _apply_seamless_loop(y, float(loop_sec), sr=SR)
    else:
        if max_dur is not None:
            max_n = max(1, int(round(float(max_dur) * SR)))
            if len(y) > max_n:
                y = y[:max_n]
        if fade_out > 0.0:
            _smooth_taper_end(y, fade_sec=min(float(fade_out), len(y) / float(SR) * 0.45), sr=SR)

    # 6. DC removal + safe peak normalization
    y -= float(np.mean(y))
    pk = float(np.max(np.abs(y)))
    target_lin = min(0.997, 10.0 ** (float(peak_db) / 20.0))
    if pk > 1e-12:
        y *= target_lin / pk
    y = np.clip(y, -0.9975, 0.9975)

    return np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


# ---------------------------------------------------------------------------
# Diagnostics & Timestamped Audition Reel Builder
# ---------------------------------------------------------------------------

def spectral_bands(x: np.ndarray, sr: int = SR) -> dict[str, float]:
    """Return sub-bass (35-180 Hz) % and presence (2.5-10 kHz) % of total signal energy."""
    y = _to_mono_f64(x)
    if len(y) < 8:
        return {"sub_pct": 0.0, "presence_pct": 0.0}
    spec = np.fft.rfft(y)
    power = (spec.real * spec.real) + (spec.imag * spec.imag)
    total = float(np.sum(power))
    if total <= 1e-24:
        return {"sub_pct": 0.0, "presence_pct": 0.0}
    freqs = np.fft.rfftfreq(len(y), d=1.0 / float(sr))
    sub_e = float(np.sum(power[(freqs >= 35.0) & (freqs <= 180.0)]))
    pres_e = float(np.sum(power[(freqs >= 2500.0) & (freqs <= 10000.0)]))
    return {
        "sub_pct": round(100.0 * sub_e / total, 2),
        "presence_pct": round(100.0 * pres_e / total, 2),
    }


def audio_check(x: np.ndarray, sr: int = SR) -> dict[str, Any]:
    """Validate finiteness, DC offset, peak/RMS dB, loop edge diff, and spectral bands."""
    arr = _to_mono_f64(x)
    if len(arr) == 0 or not np.all(np.isfinite(arr)):
        return {"ok": False, "reason": "empty_or_nonfinite"}
    pk = float(np.max(np.abs(arr)))
    rms = float(np.sqrt(np.mean(arr * arr)))
    dc = float(np.mean(arr))
    edge = float(abs(arr[0] - arr[-1]))
    peak_db = 20.0 * np.log10(pk + 1e-12)
    rms_db = 20.0 * np.log10(rms + 1e-12)
    bands = spectral_bands(arr, sr=sr)
    return {
        "ok": bool(pk > 1e-6 and pk < 0.998 and abs(dc) < 0.01),
        "dur": round(float(len(arr) / float(sr)), 4),
        "peak_db": round(float(peak_db), 2),
        "rms_db": round(float(rms_db), 2),
        "dc_offset": round(float(dc), 6),
        "edge_diff": round(float(edge), 6),
        "clipped": bool(pk >= 0.998),
        "sub_pct": bands["sub_pct"],
        "presence_pct": bands["presence_pct"],
    }


def _fmt_ts(sec: float) -> str:
    mins = int(sec // 60)
    rem = sec - mins * 60
    return f"{mins:02d}:{rem:05.2f}"


def build_audition_reel(
    clip_dir: str,
    clip_names: Sequence[str],
    out_reel_wav: str,
    out_manifest_txt: str,
    gap_sec: float = 0.32,
    sr: int = SR,
) -> dict[str, Any]:
    """Concatenate clips with gaps and write timestamped manifest with sub/presence metrics."""
    gap_n = max(0, int(round(float(gap_sec) * sr)))
    silence = np.zeros(gap_n, dtype=np.float32)

    chunks: list[np.ndarray] = []
    manifest_lines: list[str] = []
    clip_entries: list[dict[str, Any]] = []
    cursor_samples = 0

    for idx, raw_name in enumerate(clip_names):
        if idx > 0 and gap_n > 0:
            chunks.append(silence)
            cursor_samples += gap_n

        fname = raw_name if raw_name.lower().endswith(".wav") else f"{raw_name}.wav"
        clip_label = raw_name[:-4] if raw_name.lower().endswith(".wav") else raw_name
        clip_path = os.path.join(clip_dir, fname)

        y = load_wav(clip_path, sr=sr)
        y = np.clip(y, -0.998, 0.998).astype(np.float32)

        dur = len(y) / float(sr)
        pk = float(np.max(np.abs(y))) if len(y) else 0.0
        rms = float(np.sqrt(np.mean(y.astype(np.float64) ** 2))) if len(y) else 0.0
        peak_db = 20.0 * np.log10(pk + 1e-12)
        rms_db = 20.0 * np.log10(rms + 1e-12)
        bands = spectral_bands(y, sr=sr)

        t0 = cursor_samples / float(sr)
        t1 = (cursor_samples + len(y)) / float(sr)
        line = (
            f"[{_fmt_ts(t0)} - {_fmt_ts(t1)}] {clip_label} "
            f"(dur={dur:.3f}s, peak={peak_db:.1f} dB, rms={rms_db:.1f} dB, "
            f"sub_35_180={bands['sub_pct']:.1f}%, pres_2k5_10k={bands['presence_pct']:.1f}%)"
        )
        manifest_lines.append(line)
        clip_entries.append({
            "name": clip_label,
            "start_sec": round(t0, 4),
            "end_sec": round(t1, 4),
            "dur": round(dur, 4),
            "peak_db": round(peak_db, 2),
            "rms_db": round(rms_db, 2),
            "sub_pct": bands["sub_pct"],
            "presence_pct": bands["presence_pct"],
        })

        chunks.append(y)
        cursor_samples += len(y)

    reel = np.concatenate(chunks) if chunks else np.zeros(1, dtype=np.float32)
    save_wav(out_reel_wav, reel, sr=sr)

    man_parent = os.path.dirname(os.path.abspath(out_manifest_txt))
    if man_parent:
        os.makedirs(man_parent, exist_ok=True)
    with open(out_manifest_txt, "w", encoding="utf-8") as f:
        f.write("\n".join(manifest_lines) + ("\n" if manifest_lines else ""))

    return {
        "reel_wav": out_reel_wav,
        "manifest_txt": out_manifest_txt,
        "sr": sr,
        "total_dur": round(len(reel) / float(sr), 3),
        "clip_count": len(clip_entries),
        "clips": clip_entries,
    }


__all__ = [
    "SR",
    "LUMINA_DIR",
    "load_wav",
    "save_wav",
    "mix_layers",
    "trim_dry",
    "pitch_shift_resample",
    "search_lumina",
    "render_lumina",
    "render_lumina_spec",
    "sub_impact",
    "sub_riser",
    "lumina_master_bus",
    "spectral_bands",
    "audio_check",
    "build_audition_reel",
]
