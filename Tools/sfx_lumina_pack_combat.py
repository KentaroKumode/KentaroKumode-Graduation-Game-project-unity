"""Lumina SFX Studio Pack: `combat` (18 Heavy Theatrical Weapons, Crits, Shield Charges & Encounters).

Builds all 18 `combat` WAV clips (44,100 Hz mono PCM_16) from Lumina SFX studio
recipes (`Captures/sfx_trial/lumina-sfx`), sculpted with high-passed mid/high
impact/metal/fire/crunch layers (>=180 Hz) balanced cleanly against controlled
chest-weight sub-bass (`sub_impact` / `sub_riser`), plus grounded acoustic
orchestral stems for `victory` and `defeat`.

Usage:
    python Tools/sfx_lumina_pack_combat.py [--take 2]
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys
from typing import Callable

import numpy as np
from scipy.signal import butter, sosfilt

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_ROOT = os.path.dirname(TOOLS_DIR)
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from sfx_lumina_master import (  # noqa: E402
    SR,
    audio_check,
    build_audition_reel,
    load_wav,
    lumina_master_bus,
    mix_layers,
    render_lumina,
    save_wav,
    spectral_bands,
    sub_impact,
    sub_riser,
    trim_dry,
)

CLIPS: list[str] = [
    "battle_start",
    "block",
    "charge_shield",
    "charge_shield_crit",
    "crit_axe",
    "crit_shield",
    "defeat",
    "enemy_appear",
    "hit_axe",
    "hit_crit",
    "hit_enemy",
    "hit_shield",
    "hit_slash",
    "hurt",
    "slash_swing",
    "victory",
    "flare_burst",
    "flare_launch",
]

REAL_V2_DIR = os.path.join(PROJECT_ROOT, "Captures", "sfx_backup_realistic_v2_20261204", "approved")
RETAKES_ROOT = os.path.join(PROJECT_ROOT, "Captures", "sfx_lumina_retakes")
TMP_COMBAT_DIR = os.path.join(RETAKES_ROOT, "tmp_combat")
EL_DEFEAT_WAV = os.path.join(TMP_COMBAT_DIR, "el_defeat", "defeat_A.wav")


# ---------------------------------------------------------------------------
# Surgical Spectral, Dynamics & Balance Helpers
# ---------------------------------------------------------------------------

def _norm_peak(x: np.ndarray, target: float = 0.90) -> np.ndarray:
    pk = float(np.max(np.abs(x))) if len(x) else 0.0
    if pk < 1e-9:
        return x.astype(np.float32, copy=False)
    return (x.astype(np.float64) * (target / pk)).astype(np.float32)


def _hp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    if len(x) < 16 or hz <= 0.0:
        return x.astype(np.float32, copy=False)
    sos = butter(int(order), min(float(hz), SR * 0.45), btype="highpass", fs=SR, output="sos")
    return sosfilt(sos, x.astype(np.float64)).astype(np.float32)


def _lp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    if len(x) < 16 or hz <= 0.0 or hz >= SR * 0.48:
        return x.astype(np.float32, copy=False)
    sos = butter(int(order), min(float(hz), SR * 0.48), btype="lowpass", fs=SR, output="sos")
    return sosfilt(sos, x.astype(np.float64)).astype(np.float32)


def _peaking(x: np.ndarray, fc: float, q: float, gain_db: float) -> np.ndarray:
    if len(x) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= SR * 0.48:
        return x.astype(np.float32, copy=False)
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(SR)
    alpha = np.sin(w0) / (2.0 * max(0.1, float(q)))
    cos_w0 = np.cos(w0)
    b0, b1, b2 = 1.0 + alpha * a, -2.0 * cos_w0, 1.0 - alpha * a
    a0, a1, a2 = 1.0 + alpha / a, -2.0 * cos_w0, 1.0 - alpha / a
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, x.astype(np.float64)).astype(np.float32)


def _high_shelf(x: np.ndarray, fc: float, gain_db: float, slope: float = 0.85) -> np.ndarray:
    if len(x) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= SR * 0.48:
        return x.astype(np.float32, copy=False)
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(SR)
    cos_w0, sin_w0 = np.cos(w0), np.sin(w0)
    s_safe = max(0.2, min(1.5, float(slope)))
    inner = max(1e-6, (a + 1.0 / a) * (1.0 / s_safe - 1.0) + 2.0)
    alpha = 0.5 * sin_w0 * np.sqrt(inner)
    two_sqrt_a_alpha = 2.0 * np.sqrt(a) * alpha
    b0 = a * ((a + 1.0) + (a - 1.0) * cos_w0 + two_sqrt_a_alpha)
    b1 = -2.0 * a * ((a - 1.0) + (a + 1.0) * cos_w0)
    b2 = a * ((a + 1.0) + (a - 1.0) * cos_w0 - two_sqrt_a_alpha)
    a0 = (a + 1.0) - (a - 1.0) * cos_w0 + two_sqrt_a_alpha
    a1 = 2.0 * ((a - 1.0) - (a + 1.0) * cos_w0)
    a2 = (a + 1.0) - (a - 1.0) * cos_w0 - two_sqrt_a_alpha
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, x.astype(np.float64)).astype(np.float32)


def _shape_top(
    x: np.ndarray,
    *,
    hp_hz: float = 185.0,
    mid_fc: float = 950.0,
    mid_q: float = 0.8,
    mid_db: float = 2.0,
    pres_fc: float = 4400.0,
    pres_db: float = 4.2,
    compress_drive: float = 1.8,
) -> np.ndarray:
    """High-pass mid/metal/fire/crunch layers above sub band and lift clarity + RMS."""
    y = _hp(x, hp_hz, order=2)
    if abs(mid_db) > 0.05:
        y = _peaking(y, mid_fc, mid_q, mid_db)
    if abs(pres_db) > 0.05:
        y = _high_shelf(y, pres_fc, pres_db)
    if compress_drive > 1.05:
        yf = y.astype(np.float64)
        pk = float(np.max(np.abs(yf)))
        if pk > 1e-9:
            yf = (np.tanh((yf / pk) * compress_drive) / np.tanh(compress_drive)) * pk
            # Second gentle peak-shave stage for dense theatrical RMS without losing snap
            pk2 = float(np.max(np.abs(yf)))
            if pk2 > 1e-9:
                yf = (np.tanh((yf / pk2) * 1.45) / np.tanh(1.45)) * pk2
            y = yf.astype(np.float32)
    return _norm_peak(y, 0.90)


def _add_room_tail(x: np.ndarray, wet: float = 0.16, decay_sec: float = 0.28) -> np.ndarray:
    """Lightweight deterministic acoustic room tail (no synthetic metallic comb ringing)."""
    y = x.astype(np.float64)
    n_ir = max(64, int(round(decay_sec * 3.0 * SR)))
    rng = np.random.default_rng(4242)
    t = np.arange(n_ir, dtype=np.float64) / float(SR)
    ir = rng.standard_normal(n_ir) * np.exp(-t / max(0.03, decay_sec))
    ir = _lp(ir.astype(np.float32), 6200.0, order=2).astype(np.float64)
    ir = _hp(ir.astype(np.float32), 180.0, order=2).astype(np.float64)
    ir[0] = 0.0
    norm = float(np.sqrt(np.sum(ir * ir))) + 1e-12
    ir /= norm
    conv = np.convolve(y, ir, mode="full")[: len(y) + int(round(decay_sec * 1.4 * SR))]
    out = np.zeros_like(conv)
    out[: len(y)] = y
    out += conv * float(wet)
    return out.astype(np.float32)


def _balance_sub_ratio(
    top_sig: np.ndarray,
    sub_sig: np.ndarray,
    *,
    target_sub_pct: float = 48.0,
) -> np.ndarray:
    """Mix high-passed top bus and <155 Hz sub bus so 35-180 Hz energy hits `target_sub_pct`."""
    n = max(len(top_sig), len(sub_sig))
    top = np.zeros(n, dtype=np.float64)
    sub = np.zeros(n, dtype=np.float64)
    top[: len(top_sig)] = top_sig.astype(np.float64)
    sub[: len(sub_sig)] = sub_sig.astype(np.float64)

    e_top = float(np.sum(top * top)) + 1e-18
    e_sub = float(np.sum(sub * sub)) + 1e-18
    top_bands = spectral_bands(top, sr=SR)
    sub_bands = spectral_bands(sub, sr=SR)

    f_t = top_bands["sub_pct"] / 100.0
    f_s = max(0.50, sub_bands["sub_pct"] / 100.0)
    r_target = max(0.15, min(0.62, target_sub_pct / 100.0))

    # Solve (e_top * f_t + alpha^2 * e_sub * f_s) / (e_top + alpha^2 * e_sub) = r_target
    num = e_top * max(0.0, r_target - f_t)
    den = e_sub * max(0.05, f_s - r_target)
    alpha = np.sqrt(max(0.0, num / den))
    return (top + alpha * sub).astype(np.float32)


def _level_sustain(x: np.ndarray, *, target_rms_frac: float = 0.28, max_gain: float = 4.2, smooth_sec: float = 0.085) -> np.ndarray:
    """Gentle RMS envelope leveling so decaying acoustic sustains hold rich presence."""
    from scipy.ndimage import uniform_filter1d

    y = x.astype(np.float64)
    win = max(16, int(round(smooth_sec * SR)))
    env = np.sqrt(uniform_filter1d(y * y, size=win, mode="nearest") + 1e-12)
    pk_env = float(np.max(env))
    if pk_env < 1e-9:
        return x.astype(np.float32, copy=False)
    ref = pk_env * float(target_rms_frac)
    gain = np.minimum(float(max_gain), np.maximum(1.0, (ref / (env + 1e-9)) ** 0.72))
    gain = uniform_filter1d(gain, size=max(16, win // 2), mode="nearest")
    return _norm_peak((y * gain).astype(np.float32), 0.90)


def _exp_tail_taper(x: np.ndarray, start_sec: float, end_sec: float, end_gain: float = 0.04) -> np.ndarray:
    """Smooth monotonic exponential decay from `start_sec` to `end_sec` to eliminate late source bumps."""
    y = x.astype(np.float64, copy=True)
    i0 = max(0, min(len(y), int(round(start_sec * SR))))
    i1 = max(i0 + 4, min(len(y), int(round(end_sec * SR))))
    n = i1 - i0
    tau = -float(n) / np.log(max(1e-4, float(end_gain)))
    curve = np.exp(-np.arange(n, dtype=np.float64) / max(1.0, tau))
    y[i0:i1] *= curve
    if i1 < len(y):
        y[i1:] *= float(end_gain)
    return y.astype(np.float32)


def _upward_fire_sweep(x: np.ndarray, f_lo: float = 1100.0, f_hi: float = 5400.0) -> np.ndarray:
    """Crossfade real fire/air noise across rising frequency bands (100% non-synth upward streak)."""
    y = x.astype(np.float64)
    n = len(y)
    if n < 32:
        return x.astype(np.float32, copy=False)
    u = np.linspace(0.0, 1.0, n, dtype=np.float64)
    b1 = _lp(_hp(y.astype(np.float32), f_lo * 0.7), f_lo * 1.9).astype(np.float64)
    b2 = _lp(_hp(y.astype(np.float32), f_lo * 1.5), f_hi * 0.75).astype(np.float64)
    b3 = _hp(y.astype(np.float32), f_hi * 0.58).astype(np.float64)
    w1 = np.cos(0.5 * np.pi * np.clip(u * 1.35, 0.0, 1.0)) ** 2
    w2 = np.sin(np.pi * np.clip(u, 0.0, 1.0)) ** 2
    w3 = np.sin(0.5 * np.pi * np.clip((u - 0.18) / 0.82, 0.0, 1.0)) ** 2
    out = b1 * w1 + b2 * w2 + b3 * (w3 * 1.35)
    return _norm_peak(out.astype(np.float32), 0.90)


def _crop_fade(x: np.ndarray, max_sec: float, fade_sec: float = 0.045) -> np.ndarray:
    n_max = max(16, int(round(max_sec * SR)))
    y = x[:n_max].astype(np.float64, copy=True)
    n_fade = min(len(y) // 2, max(8, int(round(fade_sec * SR))))
    if n_fade > 4:
        t = np.linspace(0.0, np.pi, n_fade, dtype=np.float64)
        y[-n_fade:] *= 0.5 * (1.0 + np.cos(t))
    return y.astype(np.float32)


def _reverse(x: np.ndarray) -> np.ndarray:
    return x[::-1].copy()


def _lum(
    recipe_id: str,
    *,
    punch: float = 0.90,
    size: float = 0.85,
    grit: float = 0.25,
    speed: float | None = None,
    pitch_shift: float | None = None,
    fit_sec: float | None = None,
    space: str = "dry",
    wetness: float = 0.0,
    params: dict[str, float] | None = None,
    trim: bool = True,
    max_dur: float | None = None,
) -> np.ndarray:
    """Render one Lumina recipe (cached in tmp_combat), trim dry lead-in, and peak-normalize."""
    key_obj = {
        "recipe_id": recipe_id,
        "punch": punch,
        "size": size,
        "grit": grit,
        "speed": speed,
        "pitch_shift": pitch_shift,
        "fit_sec": fit_sec,
        "space": space,
        "wetness": wetness,
        "params": params,
    }
    key_hash = hashlib.sha1(json.dumps(key_obj, sort_keys=True).encode("utf-8")).hexdigest()[:12]
    os.makedirs(TMP_COMBAT_DIR, exist_ok=True)
    cache_wav = os.path.join(TMP_COMBAT_DIR, f"{recipe_id}_{key_hash}.wav")
    if os.path.isfile(cache_wav):
        y = load_wav(cache_wav, sr=SR)
    else:
        y = render_lumina(
            recipe_id,
            out_wav=cache_wav,
            punch=punch,
            size=size,
            grit=grit,
            speed=speed,
            pitch_shift=pitch_shift,
            fit_sec=fit_sec,
            space=space,
            wetness=wetness,
            params=params,
        )
    if trim:
        y = trim_dry(y, max_dur=max_dur, trim_db=-42.0, fade_out=0.025)
    elif max_dur is not None:
        y = _crop_fade(y, max_dur, fade_sec=0.035)
    return _norm_peak(y, 0.90)


# ---------------------------------------------------------------------------
# Individual Clip Builders (18 combat cues)
# ---------------------------------------------------------------------------

def build_battle_start() -> np.ndarray:
    """Dramatic RPG combat-engage (~0.98s): razor unsheathe + blade ring + colossal taiko/iron slam (ZERO song)."""
    draw = _lum("magnetic-sheath-heavy-blade-draw", punch=0.95, size=0.80, grit=0.28, fit_sec=0.45, params={"intensity": 0.95})
    sharp = _lum("sharpen-garden-blade", punch=0.92, size=0.72, grit=0.22, speed=2.6, params={"force": 0.95}, max_dur=0.26)
    whip = _lum("duel-air-whistle", punch=0.96, size=0.75, grit=0.25, pitch_shift=-0.5, params={"force": 0.95})
    ring = _lum("steel-parry-and-release", punch=0.96, size=0.78, grit=0.24, params={"force": 0.95}, max_dur=0.60)
    anvil = _lum("blacksmith-anvil-strike", punch=0.96, size=0.82, grit=0.28, pitch_shift=-2.0, params={"pace": 0.65})
    slam = _lum("heavy-metal-door-slam", punch=0.98, size=0.95, grit=0.35, pitch_shift=-2.5, fit_sec=0.58, params={"pace": 0.72})
    wave = _lum("close-concussion-wave", punch=0.96, size=0.95, grit=0.32, params={"weight": 0.98})

    top_raw = mix_layers(
        (draw, 0.00, 0.95),
        (sharp, 0.03, 0.55),
        (whip, 0.09, 0.85),
        (ring, 0.14, 0.88),
        (anvil, 0.16, 0.72),
        (slam, 0.16, 0.92),
        (wave, 0.16, 0.72),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=880.0, mid_db=3.2, pres_fc=4200.0, pres_db=4.4, compress_drive=2.6)
    top = _add_room_tail(top, wet=0.24, decay_sec=0.34)

    sub = mix_layers(
        (sub_impact(dur=0.52, f0=118.0, f1=34.0, gain=0.95, tau=0.18), 0.16, 1.00),
        (sub_impact(dur=0.14, f0=130.0, f1=55.0, gain=0.40, tau=0.045), 0.04, 0.65),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=46.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=115.0, body_db=1.6, presence_db=2.2,
        drive=1.65, max_dur=1.02, fade_out=0.065,
    )


def build_block() -> np.ndarray:
    """Crisp heroic anvil/steel parry + midrange bloom + metallic spark ring tail (~0.44s)."""
    chip = _lum("armor-chip-confirms-contact", punch=0.96, size=0.72, grit=0.22, params={"pressure": 0.94})
    anvil = _lum("blacksmith-anvil-strike", punch=0.96, size=0.80, grit=0.25, pitch_shift=-0.5, params={"pace": 0.70})
    ring = _lum("steel-parry-and-release", punch=0.95, size=0.76, grit=0.20, params={"force": 0.90}, max_dur=0.44)
    parry = _lum("parry-confirmed-by-a-sharp-stop", punch=0.94, size=0.78, grit=0.20, params={"pressure": 0.92})
    plate = _lum("armor-plate-dropped-on-a-padded-mat", punch=0.92, size=0.92, grit=0.28, pitch_shift=-2.0, params={"intensity": 0.90}, max_dur=0.40)
    sparks = _lum("spark-shower-across-steel-grating", punch=0.90, size=0.70, grit=0.25, params={"intensity": 0.85}, max_dur=0.38)

    top_raw = mix_layers(
        (chip, 0.00, 0.82),
        (anvil, 0.005, 0.95),
        (parry, 0.01, 0.65),
        (plate, 0.01, 0.60),
        (ring, 0.015, 0.78),
        (sparks, 0.025, 0.45),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=1020.0, mid_q=0.85, mid_db=3.4, pres_fc=4500.0, pres_db=2.2, compress_drive=2.4)
    top = _add_room_tail(top, wet=0.16, decay_sec=0.16)

    sub = sub_impact(dur=0.22, f0=122.0, f1=42.0, gain=0.85, tau=0.075)
    mix = _balance_sub_ratio(top, sub, target_sub_pct=46.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=118.0, body_db=2.0, presence_db=1.5,
        drive=1.58, max_dur=0.45, fade_out=0.045,
    )


def build_charge_shield() -> np.ndarray:
    """Tight mechanical shield ratchet (0.00-0.62s) -> decisive iron latch slam + steel shimmer peak at ~0.64s."""
    latch = _lum("armored-hatch-latch-dogs-engage", punch=0.94, size=0.90, grit=0.30, fit_sec=0.50, params={"intensity": 0.88})
    brace = _lum("heavy-guard-armor-plates-crouch-and-rise", punch=0.88, size=0.90, grit=0.28, fit_sec=0.58, params={"intensity": 0.85})
    rise = _lum("brushed-metal-title-rise", punch=0.90, size=0.88, grit=0.28, fit_sec=0.60, params={"detail": 0.82})
    lock_slam = _lum("heavy-metal-door-slam", punch=0.98, size=0.92, grit=0.32, speed=2.2, params={"pace": 0.78}, max_dur=0.26)
    lock_stop = _lum("parry-confirmed-by-a-sharp-stop", punch=0.96, size=0.82, grit=0.25, params={"pressure": 0.95})
    shimmer = _lum("steel-parry-and-release", punch=0.94, size=0.72, grit=0.20, pitch_shift=2.0, params={"force": 0.90}, max_dur=0.28)

    top_raw = mix_layers(
        (latch, 0.00, 0.82),
        (brace, 0.03, 0.68),
        (rise, 0.04, 0.60),
        (lock_slam, 0.62, 1.00),
        (lock_stop, 0.63, 0.92),
        (shimmer, 0.63, 0.85),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=900.0, mid_db=3.2, pres_fc=4800.0, pres_db=1.5, compress_drive=1.9)

    sub = mix_layers(
        (sub_riser(dur=0.60, f0=44.0, f1=126.0, gain=0.65), 0.02, 0.78),
        (sub_impact(dur=0.24, f0=115.0, f1=38.0, gain=1.00, tau=0.075), 0.63, 1.00),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=46.0)
    return lumina_master_bus(
        mix, peak_db=-3.5, sub_boost_db=1.2, sub_fc=115.0, body_db=1.8, presence_db=1.2,
        drive=1.50, max_dur=0.88, fade_out=0.045,
    )


def build_charge_shield_crit() -> np.ndarray:
    """Distinct heavy overdrive charge: rapid clockwork/grind + 2-step sub_riser -> 2-stage crit lock (0.72s & 0.85s)."""
    clock = _lum("clockwork-prop-wind-and-unlatch", punch=0.94, size=0.84, grit=0.32, fit_sec=0.62, params={"intensity": 0.95})
    grind = _lum("sharpen-garden-blade", punch=0.92, size=0.82, grit=0.35, pitch_shift=-2.0, fit_sec=0.66, params={"force": 0.95})
    beats = _lum("three-beat-reveal-build", punch=0.94, size=0.92, grit=0.32, fit_sec=0.68, params={"intensity": 0.95})
    rise = _lum("brushed-metal-title-rise", punch=0.94, size=0.92, grit=0.35, fit_sec=0.66, params={"detail": 0.92})
    lock1 = _lum("armored-hatch-latch-dogs-engage", punch=0.98, size=0.92, grit=0.38, speed=2.2, params={"intensity": 0.98}, max_dur=0.22)
    discharge = _lum("arcade-cannon-reservoir-discharge", punch=0.98, size=0.95, grit=0.40, pitch_shift=-1.5, params={"intensity": 0.95}, max_dur=0.38)
    anvil = _lum("blacksmith-anvil-strike", punch=0.98, size=0.85, grit=0.30, pitch_shift=0.5, params={"pace": 0.72})
    sparks = _lum("spark-shower-across-steel-grating", punch=0.94, size=0.70, grit=0.28, params={"intensity": 0.95}, max_dur=0.40)

    top_raw = mix_layers(
        (clock, 0.00, 0.82),
        (grind, 0.04, 0.65),
        (beats, 0.06, 0.85),
        (rise, 0.08, 0.62),
        (lock1, 0.71, 0.92),
        (anvil, 0.84, 0.92),
        (discharge, 0.84, 0.92),
        (sparks, 0.85, 0.72),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=920.0, mid_db=3.4, pres_fc=4800.0, pres_db=2.2, compress_drive=2.1)

    sub = mix_layers(
        (sub_riser(dur=0.32, f0=38.0, f1=96.0, gain=0.65), 0.10, 0.68),
        (sub_riser(dur=0.32, f0=52.0, f1=142.0, gain=0.88), 0.41, 0.85),
        (sub_impact(dur=0.16, f0=110.0, f1=42.0, gain=0.72, tau=0.055), 0.72, 0.75),
        (sub_impact(dur=0.34, f0=120.0, f1=30.0, gain=1.00, tau=0.115), 0.85, 1.00),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-3.5, sub_boost_db=1.4, sub_fc=115.0, body_db=1.8, presence_db=1.6,
        drive=1.60, max_dur=1.22, fade_out=0.055,
    )


def build_crit_axe() -> np.ndarray:
    """Earth-shattering colossal axe finisher: 45ms hit-stop double-impact + violent wood/bone/steel cleave."""
    flash = _lum("brushed-metal-whip-cut", punch=0.98, size=0.70, grit=0.32, params={"detail": 0.92})
    snap_chop = _lum("hatchet-greenwood", punch=1.00, size=0.90, grit=0.40, pitch_shift=-1.0, params={"distance": 0.0})
    deep_chop = _lum("hatchet-greenwood", punch=1.00, size=0.98, grit=0.45, pitch_shift=-3.5, params={"distance": 0.0})
    split = _lum("birch-kindling-splitting", punch=0.98, size=0.86, grit=0.40, pitch_shift=-1.0, params={"intensity": 0.98}, max_dur=0.50)
    gate = _lum("wooden-gate-collapse", punch=0.98, size=0.96, grit=0.42, pitch_shift=-2.0, params={"weight": 0.98}, max_dur=0.78)
    crunch = _lum("heavy-crunch-under-falling-weight", punch=0.98, size=0.95, grit=0.45, pitch_shift=-2.5, params={"force": 0.98})
    ring = _lum("steel-parry-and-release", punch=0.96, size=0.78, grit=0.28, pitch_shift=-1.0, params={"force": 0.95}, max_dur=0.65)
    blast = _lum("compact-blast", punch=0.98, size=0.95, grit=0.45, pitch_shift=-2.5, params={"weight": 0.98}, max_dur=0.78)

    top_raw = mix_layers(
        (flash, 0.00, 0.85),
        (snap_chop, 0.00, 0.95),
        (deep_chop, 0.045, 0.92),
        (split, 0.048, 0.92),
        (crunch, 0.050, 0.90),
        (gate, 0.052, 0.88),
        (ring, 0.052, 0.65),
        (blast, 0.060, 0.72),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=620.0, mid_q=0.75, mid_db=3.5, pres_fc=4200.0, pres_db=5.2, compress_drive=2.2)
    top = _add_room_tail(top, wet=0.18, decay_sec=0.24)

    sub = mix_layers(
        (sub_impact(dur=0.06, f0=132.0, f1=58.0, gain=0.55, tau=0.025), 0.00, 0.55),
        (sub_impact(dur=0.42, f0=114.0, f1=29.0, gain=1.00, tau=0.145), 0.048, 1.00),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-3.8, sub_boost_db=1.4, sub_fc=115.0, body_db=2.0, presence_db=2.4,
        drive=1.75, max_dur=0.88, fade_out=0.055,
    )


def build_crit_shield() -> np.ndarray:
    """Earth-shattering critical shield bash: 40ms hit-stop slam + iron/bronze gong shockwave ring out to ~0.85s."""
    edge = _lum("armor-chip-confirms-contact", punch=0.98, size=0.75, grit=0.25, params={"pressure": 0.96})
    stop = _lum("parry-confirmed-by-a-sharp-stop", punch=0.98, size=0.80, grit=0.25, params={"pressure": 0.96})
    slam = _lum("heavy-metal-door-slam", punch=1.00, size=0.98, grit=0.40, pitch_shift=-2.5, fit_sec=0.58, params={"pace": 0.72})
    hull = _lum("armored-arcade-cannon-low-report-and-hull-ring", punch=1.00, size=0.98, grit=0.40, pitch_shift=-1.5, params={"intensity": 0.98}, max_dur=0.82)
    anvil = _lum("blacksmith-anvil-strike", punch=0.98, size=0.88, grit=0.32, pitch_shift=-1.5, params={"pace": 0.68})
    ring = _lum("steel-parry-and-release", punch=0.98, size=0.82, grit=0.28, pitch_shift=-2.5, params={"force": 0.96}, max_dur=0.75)
    crack = _lum("armor-break-dry-crack-and-scrape", punch=0.96, size=0.84, grit=0.38, params={"intensity": 0.95})
    sparks = _lum("spark-shower-across-steel-grating", punch=0.94, size=0.70, grit=0.28, params={"intensity": 0.95}, max_dur=0.68)

    top_raw = mix_layers(
        (edge, 0.00, 0.88),
        (stop, 0.005, 0.78),
        (slam, 0.04, 0.95),
        (crack, 0.042, 0.85),
        (anvil, 0.045, 0.92),
        (ring, 0.045, 0.85),
        (hull, 0.050, 0.82),
        (sparks, 0.055, 0.68),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=1150.0, mid_q=0.70, mid_db=3.6, pres_fc=4500.0, pres_db=4.8, compress_drive=2.2)
    top = _add_room_tail(top, wet=0.22, decay_sec=0.28)

    sub = mix_layers(
        (sub_impact(dur=0.06, f0=130.0, f1=55.0, gain=0.52, tau=0.025), 0.00, 0.55),
        (sub_impact(dur=0.44, f0=116.0, f1=30.0, gain=1.00, tau=0.155), 0.042, 1.00),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=50.0)
    return lumina_master_bus(
        mix, peak_db=-3.8, sub_boost_db=1.4, sub_fc=115.0, body_db=1.8, presence_db=2.2,
        drive=1.72, max_dur=0.88, fade_out=0.055,
    )


def build_defeat() -> np.ndarray:
    """Serious tragic defeat: clear un-muffled minor orchestral sustain + crisp metallic weapon/armor clatter + kettle thud."""
    orch = _norm_peak(load_wav(EL_DEFEAT_WAV, sr=SR), 0.92)
    orch_leveled = _level_sustain(_crop_fade(orch, 1.62, fade_sec=0.22), target_rms_frac=0.46, max_gain=5.8, smooth_sec=0.09)
    orch_clean = _hp(orch_leveled, 155.0, order=2)
    orch_clean = _peaking(orch_clean, 320.0, 0.85, -5.5)  # Notch boxy 220-450 Hz mud
    orch_clean = _high_shelf(orch_clean, 2500.0, 4.8)     # Target pres_2k5_10k ~14.5-16%
    orch_clean = _norm_peak(orch_clean, 0.88)

    slam = _lum("heavy-metal-door-slam", punch=0.92, size=0.88, grit=0.26, pitch_shift=-3.0, fit_sec=0.45, params={"pace": 0.65})
    steel = _lum("steel-parry-and-release", punch=0.92, size=0.76, grit=0.20, pitch_shift=-1.5, params={"force": 0.85}, max_dur=0.50)
    plate = _lum("armor-plate-dropped-on-a-padded-mat", punch=0.92, size=0.86, grit=0.24, pitch_shift=-1.5, params={"intensity": 0.90}, max_dur=0.58)
    chain = _lum("chain-rattle-short", punch=0.88, size=0.78, grit=0.20, pitch_shift=-1.5, params={"pace": 0.68}, max_dur=0.55)

    clatter = _shape_top(
        mix_layers((slam, 0.00, 0.58), (steel, 0.05, 0.72), (plate, 0.06, 0.80), (chain, 0.14, 0.42)),
        hp_hz=210.0, mid_fc=1150.0, mid_db=1.8, pres_fc=3400.0, pres_db=2.0, compress_drive=2.4,
    )
    top = _norm_peak(mix_layers((orch_clean, 0.00, 1.00), (clatter, 0.00, 0.52)), 0.90)
    top = _exp_tail_taper(top, start_sec=1.28, end_sec=1.62, end_gain=0.06)

    sub = sub_impact(dur=0.42, f0=98.0, f1=32.0, gain=0.90, tau=0.14)
    mix = _balance_sub_ratio(top, sub, target_sub_pct=40.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=0.8, sub_fc=112.0, body_db=0.8, presence_db=1.8,
        drive=1.78, trim=False, max_dur=1.62, fade_out=0.22,
    )


def build_enemy_appear() -> np.ndarray:
    """Menacing RPG enemy reveal: 0.22s inward tension snap -> heavy drop + ominous metallic sting at 0.25s."""
    whoosh_rev = _reverse(_lum("short-zoom-out-whoosh", punch=0.90, size=0.85, grit=0.30, speed=2.4, params={"intensity": 0.92}, max_dur=0.24))
    snap = _lum("brushed-metal-whip-cut", punch=0.96, size=0.72, grit=0.32, params={"detail": 0.92})
    crack = _lum("armor-break-dry-crack-and-scrape", punch=0.95, size=0.82, grit=0.35, params={"intensity": 0.92})
    slam = _lum("heavy-metal-door-slam", punch=0.98, size=0.95, grit=0.40, pitch_shift=-4.0, fit_sec=0.55, params={"pace": 0.68})
    stomp = _lum("two-foot-landing", punch=0.96, size=0.95, grit=0.35, pitch_shift=-5.0, params={"pace": 0.72})
    sting = _lum("blacksmith-anvil-strike", punch=0.95, size=0.86, grit=0.30, pitch_shift=-4.5, params={"pace": 0.62})
    chain = _lum("chain-rattle-short", punch=0.90, size=0.80, grit=0.25, pitch_shift=-2.5, params={"pace": 0.65}, max_dur=0.52)

    top_raw = mix_layers(
        (whoosh_rev, 0.00, 0.85),
        (snap, 0.18, 0.72),
        (crack, 0.24, 0.82),
        (slam, 0.25, 0.95),
        (stomp, 0.25, 0.75),
        (sting, 0.255, 0.86),
        (chain, 0.27, 0.58),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=950.0, mid_db=2.8, pres_fc=4000.0, pres_db=5.0, compress_drive=2.0)
    top = _add_room_tail(top, wet=0.20, decay_sec=0.26)

    sub = mix_layers(
        (sub_riser(dur=0.22, f0=42.0, f1=110.0, gain=0.65), 0.00, 0.70),
        (sub_impact(dur=0.42, f0=102.0, f1=31.0, gain=1.00, tau=0.145), 0.25, 1.00),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=115.0, body_db=1.6, presence_db=2.4,
        drive=1.48, max_dur=0.88, fade_out=0.055,
    )


def build_hit_axe() -> np.ndarray:
    """Brutal iron axe wedge-cleave: sharp 2.5-6 kHz axe-edge bite at 0.00s -> timber/armor crunch + +15ms thud."""
    bite = _lum("blade-checks-on-timber", punch=0.98, size=0.82, grit=0.35, pitch_shift=-0.5, params={"force": 0.96})
    chop = _lum("hatchet-greenwood", punch=0.98, size=0.92, grit=0.38, pitch_shift=-2.5, params={"distance": 0.0})
    split = _lum("birch-kindling-splitting", punch=0.98, size=0.85, grit=0.36, pitch_shift=-1.0, params={"intensity": 0.96}, max_dur=0.38)
    smash = _lum("wooden-crate-smash", punch=0.96, size=0.92, grit=0.38, pitch_shift=-2.0, params={"pace": 0.72}, max_dur=0.42)
    crunch = _lum("heavy-crunch-under-falling-weight", punch=0.96, size=0.95, grit=0.40, pitch_shift=-2.0, params={"force": 0.95})

    top_raw = mix_layers(
        (bite, 0.00, 0.85),
        (chop, 0.00, 0.95),
        (split, 0.005, 0.86),
        (crunch, 0.015, 0.82),
        (smash, 0.018, 0.76),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=680.0, mid_q=0.75, mid_db=3.6, pres_fc=4000.0, pres_db=4.8, compress_drive=2.1)

    sub = sub_impact(dur=0.28, f0=114.0, f1=33.0, gain=0.95, tau=0.095)
    sub_delayed = mix_layers((sub, 0.015, 1.00))
    mix = _balance_sub_ratio(top, sub_delayed, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=115.0, body_db=1.8, presence_db=2.4,
        drive=1.50, max_dur=0.48, fade_out=0.040,
    )


def build_hit_crit() -> np.ndarray:
    """Universal critical hit: punchy RMS (~-14.5 dB), 35ms hit-stop double-punch + shimmering steel tail."""
    flash = _lum("brushed-metal-whip-cut", punch=0.98, size=0.70, grit=0.32, params={"detail": 0.92})
    chip = _lum("armor-chip-confirms-contact", punch=0.98, size=0.75, grit=0.26, params={"pressure": 0.96})
    steel = _lum("steel-parry-and-release", punch=0.98, size=0.78, grit=0.28, params={"force": 0.96}, max_dur=0.60)
    ring = _lum("blacksmith-anvil-strike", punch=0.98, size=0.86, grit=0.34, pitch_shift=-0.5, params={"pace": 0.74})
    crunch = _lum("bone-crunch", punch=0.98, size=0.95, grit=0.44, pitch_shift=-1.5, params={"splinter": 0.95})
    wave = _lum("close-concussion-wave", punch=1.00, size=0.95, grit=0.42, params={"weight": 1.00})
    blast = _lum("compact-blast", punch=0.98, size=0.95, grit=0.45, pitch_shift=-1.5, params={"weight": 0.98}, max_dur=0.72)
    shatter = _lum("window-glass-shatter", punch=0.95, size=0.65, grit=0.30, params={"pace": 0.85}, max_dur=0.60)
    sparks = _lum("spark-shower-across-steel-grating", punch=0.94, size=0.70, grit=0.28, params={"intensity": 0.95}, max_dur=0.68)

    top_raw = mix_layers(
        (flash, 0.00, 0.85),
        (chip, 0.00, 0.82),
        (steel, 0.032, 0.82),
        (ring, 0.035, 0.92),
        (crunch, 0.036, 0.90),
        (wave, 0.038, 0.85),
        (blast, 0.042, 0.80),
        (shatter, 0.045, 0.65),
        (sparks, 0.055, 0.72),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=980.0, mid_db=3.4, pres_fc=4500.0, pres_db=4.0, compress_drive=3.0)
    top = _add_room_tail(top, wet=0.22, decay_sec=0.26)

    sub = mix_layers(
        (sub_impact(dur=0.05, f0=134.0, f1=58.0, gain=0.52, tau=0.022), 0.00, 0.55),
        (sub_impact(dur=0.40, f0=122.0, f1=31.0, gain=1.00, tau=0.135), 0.035, 1.00),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-3.8, sub_boost_db=1.2, sub_fc=115.0, body_db=2.0, presence_db=2.2,
        drive=1.85, max_dur=0.84, fade_out=0.055,
    )


def build_hit_enemy() -> np.ndarray:
    """Decisive visceral body impact: snappy 1.5-6 kHz slap/crack at 0.00s ahead of tight chest thump + room slap."""
    chip = _lum("armor-chip-confirms-contact", punch=0.98, size=0.72, grit=0.26, params={"pressure": 0.95})
    slap = _lum("close-palm-slap-with-wet-tail", punch=0.98, size=0.85, grit=0.30, params={"force": 0.96})
    snap = _lum("brittle-double-bone-snap", punch=0.96, size=0.78, grit=0.32, params={"force": 0.95})
    blow = _lum("raincoat-sleeve-takes-a-body-blow", punch=0.96, size=0.88, grit=0.28, params={"force": 0.95})
    flesh = _lum("flesh-impact", punch=0.98, size=0.92, grit=0.34, pitch_shift=-0.5, params={"wetness": 0.58})
    torso = _lum("dull-torso-hit-followed-by-cloth", punch=0.96, size=0.92, grit=0.30, pitch_shift=-1.5, params={"force": 0.95})

    top_raw = mix_layers(
        (chip, 0.00, 0.72),
        (slap, 0.00, 0.95),
        (snap, 0.00, 0.92),
        (blow, 0.005, 0.80),
        (flesh, 0.010, 0.90),
        (torso, 0.015, 0.72),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=1300.0, mid_db=2.8, pres_fc=3400.0, pres_db=8.5, compress_drive=2.4)
    top = _add_room_tail(top, wet=0.16, decay_sec=0.15)

    sub = mix_layers((sub_impact(dur=0.22, f0=118.0, f1=36.0, gain=0.95, tau=0.075), 0.010, 1.00))
    mix = _balance_sub_ratio(top, sub, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=115.0, body_db=1.6, presence_db=3.4,
        drive=1.62, max_dur=0.38, fade_out=0.035,
    )


def build_hit_shield() -> np.ndarray:
    """Heavy shield bash: unmistakable iron-boss clank + wood/metal resonance (darker/heavier than `block`)."""
    chip = _lum("armor-chip-confirms-contact", punch=0.96, size=0.72, grit=0.24, params={"pressure": 0.94})
    slam = _lum("heavy-metal-door-slam", punch=0.98, size=0.95, grit=0.35, pitch_shift=-2.0, fit_sec=0.42, params={"pace": 0.75})
    anvil = _lum("blacksmith-anvil-strike", punch=0.96, size=0.86, grit=0.28, pitch_shift=-4.0, params={"pace": 0.65})
    plate = _lum("armor-plate-dropped-on-a-padded-mat", punch=0.95, size=0.90, grit=0.30, pitch_shift=-2.5, params={"intensity": 0.95}, max_dur=0.42)
    wood = _lum("wooden-crate-smash", punch=0.92, size=0.85, grit=0.30, pitch_shift=-2.5, params={"pace": 0.70}, max_dur=0.36)

    top_raw = mix_layers(
        (chip, 0.00, 0.85),
        (anvil, 0.005, 0.88),
        (slam, 0.005, 0.95),
        (plate, 0.010, 0.82),
        (wood, 0.012, 0.48),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=900.0, mid_q=0.75, mid_db=3.2, pres_fc=3900.0, pres_db=4.8, compress_drive=2.1)
    top = _add_room_tail(top, wet=0.14, decay_sec=0.14)
    # Remove detached late bounce artifact at 0.36-0.44s cleanly
    top = _exp_tail_taper(_crop_fade(top, 0.34, fade_sec=0.09), start_sec=0.20, end_sec=0.34, end_gain=0.03)

    sub = sub_impact(dur=0.24, f0=108.0, f1=34.0, gain=0.95, tau=0.082)
    mix = _balance_sub_ratio(top, sub, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=115.0, body_db=1.8, presence_db=2.4,
        drive=1.52, max_dur=0.35, fade_out=0.095,
    )


def build_hit_slash() -> np.ndarray:
    """Ferocious fused slash cleave: crisp sword-bite + rich 220-800 Hz blade-rip body + chesty sub."""
    steel = _lum("steel-parry-and-release", punch=0.96, size=0.72, grit=0.25, params={"force": 0.94}, max_dur=0.26)
    blade_hit = _lum("blade-checks-on-timber", punch=0.96, size=0.82, grit=0.30, params={"force": 0.92})
    cleave = _lum("knife-prop-sinks-into-a-melon", punch=0.96, size=0.88, grit=0.35, pitch_shift=-1.0, params={"force": 0.95})
    flesh = _lum("flesh-impact", punch=0.96, size=0.92, grit=0.32, pitch_shift=-1.5, params={"wetness": 0.62})
    crunch = _lum("heavy-crunch-under-falling-weight", punch=0.94, size=0.90, grit=0.35, pitch_shift=-1.0, params={"force": 0.90})

    top_raw = mix_layers(
        (steel, 0.00, 0.78),
        (blade_hit, 0.00, 0.72),
        (cleave, 0.008, 0.92),
        (flesh, 0.012, 0.88),
        (crunch, 0.015, 0.72),
    )
    # Fill in 220-800 Hz blade-rip body (+4.5 dB) so top click & sub fuse seamlessly
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=440.0, mid_q=0.72, mid_db=4.5, pres_fc=4200.0, pres_db=3.8, compress_drive=2.1)

    sub = mix_layers((sub_impact(dur=0.22, f0=120.0, f1=36.0, gain=0.92, tau=0.075), 0.008, 1.00))
    mix = _balance_sub_ratio(top, sub, target_sub_pct=50.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=118.0, body_db=2.0, presence_db=2.0,
        drive=1.48, max_dur=0.44, fade_out=0.035,
    )


def build_hurt() -> np.ndarray:
    """Urgent player-damage stagger: rich 180-450 Hz armor/bone jolt + sharp 2-7 kHz sting + punchy RMS."""
    crack = _lum("armor-break-dry-crack-and-scrape", punch=0.98, size=0.80, grit=0.36, params={"intensity": 0.95})
    chip = _lum("armor-chip-confirms-contact", punch=0.98, size=0.75, grit=0.28, params={"pressure": 0.95})
    snap = _lum("brittle-double-bone-snap", punch=0.96, size=0.75, grit=0.32, params={"force": 0.92})
    jamb = _lum("shoulder-checks-a-wooden-jamb", punch=0.98, size=0.92, grit=0.38, pitch_shift=-1.5, params={"force": 0.96})
    crunch = _lum("heavy-crunch-under-falling-weight", punch=0.95, size=0.92, grit=0.38, pitch_shift=-1.0, params={"force": 0.92})

    top_raw = mix_layers(
        (chip, 0.00, 0.78),
        (crack, 0.00, 0.95),
        (snap, 0.008, 0.80),
        (jamb, 0.010, 0.90),
        (crunch, 0.015, 0.85),
    )
    top = _shape_top(
        top_raw, hp_hz=180.0, mid_fc=320.0, mid_q=0.78, mid_db=4.2, pres_fc=3600.0, pres_db=4.8, compress_drive=2.8,
    )
    top = _add_room_tail(top, wet=0.18, decay_sec=0.16)

    sub = sub_impact(dur=0.25, f0=108.0, f1=34.0, gain=0.95, tau=0.090)
    mix = _balance_sub_ratio(top, sub, target_sub_pct=47.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=115.0, body_db=2.4, presence_db=2.4,
        drive=1.82, max_dur=0.39, fade_out=0.055,
    )


def build_slash_swing() -> np.ndarray:
    """Muscular 0.32s sweeping blade arc: 110-240 Hz air displacement + shimmering 3-8 kHz edge slice to tail."""
    melee = _lum("melee-swing", punch=0.92, size=0.88, grit=0.26, fit_sec=0.32, params={"speed": 0.72})
    sweep = _lum("staff-sweep", punch=0.90, size=0.88, grit=0.24, fit_sec=0.33, params={"pace": 0.68})
    swish = _lum("light-blade-swish", punch=0.94, size=0.80, grit=0.24, fit_sec=0.30, params={"pace": 0.75})
    whistle = _lum("duel-air-whistle", punch=0.94, size=0.72, grit=0.22, fit_sec=0.30, params={"force": 0.92})

    top_raw = mix_layers(
        (melee, 0.00, 0.88),
        (sweep, 0.015, 0.72),
        (swish, 0.035, 0.92),
        (whistle, 0.050, 0.90),
    )
    top = _shape_top(top_raw, hp_hz=175.0, mid_fc=850.0, mid_db=2.0, pres_fc=4200.0, pres_db=3.6, compress_drive=2.8)
    # 110-240 Hz muscular air displacement sweep
    air_low = _hp(sub_riser(dur=0.24, f0=95.0, f1=145.0, gain=0.65), 85.0, order=2)
    air_thump = _hp(sub_impact(dur=0.22, f0=145.0, f1=90.0, gain=0.75, tau=0.085), 75.0, order=2)
    sub = mix_layers((air_low, 0.00, 0.75), (air_thump, 0.10, 0.95))

    mix = _balance_sub_ratio(top, sub, target_sub_pct=36.0)
    return lumina_master_bus(
        mix, peak_db=-4.2, sub_boost_db=1.4, sub_fc=130.0, body_db=2.2, presence_db=2.2,
        drive=1.62, max_dur=0.35, fade_out=0.045,
    )


def build_victory() -> np.ndarray:
    """Heroic grounded acoustic brass fanfare + authoritative timpani/taiko octave weight + warm hall tail."""
    brass = _norm_peak(load_wav(os.path.join(REAL_V2_DIR, "victory.wav"), sr=SR), 0.92)
    brass_hall = _add_room_tail(brass, wet=0.18, decay_sec=0.30)
    steel = _lum("steel-parry-and-release", punch=0.90, size=0.75, grit=0.15, params={"force": 0.80}, max_dur=0.45)
    chime = _lum("quest-completed-chime", punch=0.84, size=0.65, grit=0.08, params={"pressure": 0.74})
    timp0 = _lum("close-concussion-wave", punch=0.92, size=0.95, grit=0.22, pitch_shift=-3.5, params={"weight": 0.90}, max_dur=0.42)
    timp1 = _lum("close-concussion-wave", punch=0.92, size=0.95, grit=0.22, pitch_shift=-2.5, params={"weight": 0.90}, max_dur=0.45)

    dur_brass = len(brass) / float(SR)
    peak_t = max(0.28, dur_brass * 0.43)
    top = mix_layers(
        (brass_hall, 0.00, 1.00),
        (_hp(steel, 220.0), 0.00, 0.24),
        (_hp(timp0, 160.0), 0.00, 0.28),
        (_hp(chime, 240.0), peak_t, 0.24),
        (_hp(timp1, 160.0), peak_t, 0.26),
    )
    sub = mix_layers(
        (sub_impact(dur=0.32, f0=112.0, f1=42.0, gain=0.95, tau=0.115), 0.00, 0.92),
        (sub_impact(dur=0.36, f0=118.0, f1=38.0, gain=0.90, tau=0.135), peak_t, 0.85),
    )
    mix = _balance_sub_ratio(top, sub, target_sub_pct=35.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=115.0, body_db=1.5, presence_db=2.0,
        drive=1.26, max_dur=None, fade_out=0.075,
    )


def build_flare_burst() -> np.ndarray:
    """Blazing flare explosion: bright flash-bang crack + roaring mid combustion + sizzling 3-9 kHz embers."""
    pop = _lum("arcade-cracker-pop", punch=0.98, size=0.85, grit=0.35, params={"weight": 0.95})
    flash = _lum("brushed-metal-whip-cut", punch=0.98, size=0.70, grit=0.32, params={"detail": 0.92})
    blast = _lum("factory-loading-shutter-single-concussive-blast", punch=0.98, size=0.95, grit=0.42, params={"force": 0.98}, max_dur=1.10)
    shatter = _lum("window-glass-shatter", punch=0.95, size=0.68, grit=0.30, params={"pace": 0.85}, max_dur=0.65)
    sparks = _lum("spark-shower-across-steel-grating", punch=0.94, size=0.72, grit=0.28, params={"intensity": 0.95}, max_dur=1.05)
    cinders = _lum("cinematic-petrol-flare-and-falling-cinders", punch=0.90, size=0.85, grit=0.30, params={"intensity": 0.95}, max_dur=1.12)

    top_raw = mix_layers(
        (pop, 0.00, 0.92),
        (flash, 0.00, 0.78),
        (blast, 0.00, 0.95),
        (shatter, 0.015, 0.55),
        (sparks, 0.03, 0.95),
        (cinders, 0.04, 0.88),
    )
    top = _shape_top(top_raw, hp_hz=185.0, mid_fc=950.0, mid_db=3.2, pres_fc=4400.0, pres_db=5.5, compress_drive=2.2)
    # Smooth exponential ember decay across 0.60-1.12s so dying embers taper naturally
    top = _exp_tail_taper(top, start_sec=0.58, end_sec=1.12, end_gain=0.025)

    sub = sub_impact(dur=0.42, f0=120.0, f1=31.0, gain=1.00, tau=0.145)
    mix = _balance_sub_ratio(top, sub, target_sub_pct=48.0)
    return lumina_master_bus(
        mix, peak_db=-3.8, sub_boost_db=1.2, sub_fc=115.0, body_db=1.8, presence_db=2.4,
        drive=1.75, trim=False, max_dur=1.14, fade_out=0.24,
    )


def build_flare_launch() -> np.ndarray:
    """Crisp ascending flare launch: sharp pyrotechnic ignition pop + rising fiery propellant jet-whoosh (1-8 kHz)."""
    pop = _lum("arcade-cracker-pop", punch=0.98, size=0.82, grit=0.32, params={"weight": 0.90})
    ignite = _lum("arcade-missile-compact-ignition-snap", punch=0.96, size=0.86, grit=0.35, params={"intensity": 0.95})
    whoosh = _lum("rocket-launch-whoosh", punch=0.92, size=0.85, grit=0.30, speed=2.4, params={"intensity": 0.92}, max_dur=0.50)
    cinders = _lum("cinematic-petrol-flare-and-falling-cinders", punch=0.90, size=0.80, grit=0.28, params={"intensity": 0.90}, max_dur=0.50)

    # Ascending upward fire-streak bandpass sweep (pure fire/air hiss, zero synth)
    jet_band = _upward_fire_sweep(
        mix_layers((whoosh, 0.00, 0.80), (_hp(cinders, 700.0), 0.00, 0.65)),
        f_lo=1100.0, f_hi=5400.0,
    )

    top_raw = mix_layers(
        (pop, 0.00, 0.88),
        (ignite, 0.00, 0.92),
        (whoosh, 0.02, 0.72),
        (jet_band, 0.03, 0.88),
        (_hp(cinders, 900.0), 0.04, 0.55),
    )
    top = _shape_top(top_raw, hp_hz=190.0, mid_fc=1400.0, mid_db=2.5, pres_fc=4200.0, pres_db=5.2, compress_drive=2.0)
    top = _exp_tail_taper(top, start_sec=0.26, end_sec=0.51, end_gain=0.03)

    sub = sub_impact(dur=0.20, f0=126.0, f1=44.0, gain=0.90, tau=0.062)
    mix = _balance_sub_ratio(top, sub, target_sub_pct=46.0)
    return lumina_master_bus(
        mix, peak_db=-4.0, sub_boost_db=1.2, sub_fc=120.0, body_db=1.4, presence_db=2.4,
        drive=1.48, trim=False, max_dur=0.52, fade_out=0.14,
    )


BUILDERS: dict[str, Callable[[], np.ndarray]] = {
    "battle_start": build_battle_start,
    "block": build_block,
    "charge_shield": build_charge_shield,
    "charge_shield_crit": build_charge_shield_crit,
    "crit_axe": build_crit_axe,
    "crit_shield": build_crit_shield,
    "defeat": build_defeat,
    "enemy_appear": build_enemy_appear,
    "hit_axe": build_hit_axe,
    "hit_crit": build_hit_crit,
    "hit_enemy": build_hit_enemy,
    "hit_shield": build_hit_shield,
    "hit_slash": build_hit_slash,
    "hurt": build_hurt,
    "slash_swing": build_slash_swing,
    "victory": build_victory,
    "flare_burst": build_flare_burst,
    "flare_launch": build_flare_launch,
}


def main() -> int:
    parser = argparse.ArgumentParser(description="Build Lumina SFX `combat` pack (18 clips) + audition reel.")
    parser.add_argument("--take", type=int, default=3, help="Take index under Captures/sfx_lumina_retakes/take_<N>")
    args = parser.parse_args()

    os.makedirs(TMP_COMBAT_DIR, exist_ok=True)
    take_dir = os.path.join(RETAKES_ROOT, f"take_{args.take}", "combat")
    os.makedirs(take_dir, exist_ok=True)

    reel_wav = os.path.join(RETAKES_ROOT, f"take_{args.take}", "combat_reel.wav")
    reel_txt = os.path.join(RETAKES_ROOT, f"take_{args.take}", "combat_reel.txt")

    print(f"Building Lumina `combat` pack (Take {args.take}) -> {take_dir}")
    all_ok = True
    for name in CLIPS:
        builder = BUILDERS[name]
        audio = builder()
        out_path = os.path.join(take_dir, f"{name}.wav")
        save_wav(out_path, audio, sr=SR)
        chk = audio_check(audio, sr=SR)
        if not chk.get("ok"):
            all_ok = False
        print(
            f"  [{name:18s}] ok={chk.get('ok')} dur={chk.get('dur', 0):.3f}s "
            f"peak={chk.get('peak_db')}dB rms={chk.get('rms_db')}dB "
            f"sub={chk.get('sub_pct')}% pres={chk.get('presence_pct')}%"
        )

    reel_info = build_audition_reel(take_dir, CLIPS, reel_wav, reel_txt, gap_sec=0.35, sr=SR)
    print(f"\nReel written: {reel_info['reel_wav']} ({reel_info['total_dur']}s, {reel_info['clip_count']} clips)")
    print(f"Manifest written: {reel_info['manifest_txt']}")
    return 0 if all_ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
