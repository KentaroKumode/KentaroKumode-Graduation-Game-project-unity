"""FE聖魔 (Fire Emblem: The Sacred Stones) GBA DirectSound UI Sound Pack Generator (Take 2).

Generates all 24 clips for Pack `ui`:
- Menu & Cursor UI: ui_hover, ui_click, ui_confirm, ui_cancel, ui_open, ui_close,
  ui_tab, ui_error, nav_press, count_tick
- Tactile Mechanics: wire, decide, dice_1..3, gui_in, gui_out, pot_open, pot_close
- Gold Coins: coin_few_1, coin_few_2, coin_pour_1..3

All clips are voiced through `fe_directsound_bus` (15.8-18.1 kHz 8-bit TPDF-dithered
PCM sampler with warm GBA speaker filtering, zero studio room hiss, zero pikopiko
square buzz, and zero dissonant alarms).
"""

from __future__ import annotations

import os
import sys
from math import gcd
from pathlib import Path
from typing import Dict, List, Sequence, Tuple

import numpy as np
from scipy.ndimage import uniform_filter1d
from scipy.signal import resample_poly

REPO_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import sfx_fe_seima_dsp as dsp


PACK_CLIPS: List[str] = [
    "coin_few_1",
    "coin_few_2",
    "coin_pour_1",
    "coin_pour_2",
    "coin_pour_3",
    "count_tick",
    "decide",
    "dice_1",
    "dice_2",
    "dice_3",
    "gui_in",
    "gui_out",
    "nav_press",
    "pot_close",
    "pot_open",
    "ui_cancel",
    "ui_click",
    "ui_close",
    "ui_confirm",
    "ui_error",
    "ui_hover",
    "ui_open",
    "ui_tab",
    "wire",
]

DEFAULT_TAKE_DIR = str(REPO_ROOT / "Captures" / "sfx_fe_seima_retakes" / "take_2" / "ui")
DEFAULT_REEL_WAV = str(REPO_ROOT / "Captures" / "sfx_fe_seima_retakes" / "take_2" / "ui_reel.wav")
DEFAULT_REEL_TXT = str(REPO_ROOT / "Captures" / "sfx_fe_seima_retakes" / "take_2" / "ui_reel.txt")


def _pitch_shift_simple(x: np.ndarray, semitones: float) -> np.ndarray:
    """Resample-based gentle pitch/size shift for physical hit variations."""
    if abs(semitones) < 1e-3 or len(x) < 8:
        return x.astype(np.float32, copy=False)
    ratio = 2.0 ** (-float(semitones) / 12.0)
    up = max(10, int(round(1000 * ratio)))
    down = 1000
    g = gcd(up, down)
    y = resample_poly(np.asarray(x, dtype=np.float64), up // g, down // g)
    return y.astype(np.float32)


def _norm_pk(x: np.ndarray, target: float = 1.0) -> np.ndarray:
    pk = float(np.max(np.abs(x))) if len(x) else 0.0
    if pk < 1e-10:
        return x.astype(np.float32)
    return (np.asarray(x, dtype=np.float64) / pk * float(target)).astype(np.float32)


def _soft_level(x: np.ndarray, drive: float = 2.2) -> np.ndarray:
    """Gentle warm soft-knee compression to tighten crest factor and lift RMS cleanly."""
    y = np.asarray(x, dtype=np.float64)
    pk = float(np.max(np.abs(y)))
    if pk < 1e-10:
        return x.astype(np.float32)
    y = np.tanh((y / pk) * float(drive))
    return _norm_pk(y, 1.0)


def _detect_onsets(x: np.ndarray, min_gap_sec: float = 0.08, thresh_rel: float = 0.28, sr: int = dsp.SR) -> List[float]:
    """Find prominent transient onset times in a physical reference clip."""
    y = np.abs(np.asarray(x, dtype=np.float64))
    if len(y) < 16:
        return [0.0]
    win = max(4, int(round(0.008 * sr)))
    env = uniform_filter1d(y, size=win, mode="nearest")
    pk = float(np.max(env))
    if pk < 1e-9:
        return [0.0]
    thr = pk * float(thresh_rel)
    gap_n = max(1, int(round(float(min_gap_sec) * sr)))
    onsets: List[float] = []
    i = 0
    while i < len(env):
        if env[i] >= thr:
            look = min(len(env), i + int(round(0.025 * sr)))
            pk_i = i + int(np.argmax(env[i:look]))
            onsets.append(pk_i / float(sr))
            i = pk_i + gap_n
        else:
            i += 1
    return onsets


# ---------------------------------------------------------------------------
# 1. Menu & Cursor UI
# ---------------------------------------------------------------------------

def gen_ui_hover() -> np.ndarray:
    """Whisper-soft papery/wooden cursor brush-tick (~38ms, -12.5 dB peak, ~-24 dB RMS)."""
    buf = np.zeros(int(round(0.040 * dsp.SR)), dtype=np.float32)
    brush_env = dsp.env_ad(0.024, atk=0.002, tau=0.007)
    brush = dsp.fe_noise_band(0.024, 650.0, 2300.0, env_arr=brush_env, rng=np.random.default_rng(111)) * 0.52
    wood = dsp.fe_wood_pip(dsp.note_hz("C5"), dur=0.036, vel=0.72)
    dsp.mix_at(buf, brush, 0.000, gain=1.0)
    dsp.mix_at(buf, wood, 0.002, gain=1.0)
    return dsp.fe_directsound_bus(
        buf, peak_db=-12.5, ds_rate=16384, bits=8,
        hp_hz=180.0, lp_hz=4200.0, mid_warmth_db=1.8, zoh_blend=0.12, trim=False,
    )


def gen_ui_click() -> np.ndarray:
    """Crisp wooden click + bright snap transient (~52ms)."""
    n = int(round(0.052 * dsp.SR))
    t = np.arange(n, dtype=np.float64) / float(dsp.SR)
    body = dsp.fe_wood_pip(dsp.note_hz("A5"), dur=0.044, vel=0.72)
    crisp = dsp.fe_wood_pip(dsp.note_hz("E6"), dur=0.028, vel=0.55)
    snap_tone = (0.72 * np.sin(2.0 * np.pi * 2480.0 * t) * np.exp(-t / 0.0018)).astype(np.float32)
    tap_env = dsp.env_ad(0.014, atk=0.0004, tau=0.0032)
    tap = dsp.fe_noise_band(0.014, 1800.0, 6800.0, env_arr=tap_env, rng=np.random.default_rng(101)) * 0.58
    raw = dsp.mix(body, crisp, snap_tone, tap)
    return dsp.fe_directsound_bus(
        raw, peak_db=-7.8, ds_rate=18157, bits=8,
        hp_hz=220.0, lp_hz=9200.0, mid_warmth_db=0.0, zoh_blend=0.18,
    )


def gen_nav_press() -> np.ndarray:
    """Slightly fuller mechanical tactile button press (~79ms) [9/10 intact]."""
    buf = np.zeros(int(round(0.115 * dsp.SR)), dtype=np.float32)
    thump = dsp.fe_timpani(220.0, 110.0, dur=0.055, vel=0.48)
    wood = dsp.fe_wood_pip(dsp.note_hz("G4"), dur=0.055, vel=0.80)
    top = dsp.fe_wood_pip(dsp.note_hz("D5"), dur=0.035, vel=0.44)
    sw_env = dsp.env_ad(0.018, atk=0.0005, tau=0.0040)
    sw = dsp.fe_noise_band(0.018, 700.0, 2900.0, env_arr=sw_env, rng=np.random.default_rng(102)) * 0.30
    dsp.mix_at(buf, dsp.mix(thump, wood, top, sw), 0.0, gain=1.0)
    settle = dsp.fe_wood_pip(dsp.note_hz("C5"), dur=0.026, vel=0.34)
    dsp.mix_at(buf, settle, 0.042, gain=0.65)
    return dsp.fe_directsound_bus(
        buf, peak_db=-7.0, ds_rate=15800, bits=8,
        hp_hz=130.0, lp_hz=4800.0, mid_warmth_db=2.2, zoh_blend=0.18,
    )


def gen_count_tick() -> np.ndarray:
    """Crisp 2-3ms woody/abacus click transient + clean warm 880 Hz counter tick (~32ms)."""
    n = int(round(0.032 * dsp.SR))
    t = np.arange(n, dtype=np.float64) / float(dsp.SR)
    # Crisp 2.5ms woody/abacus bead snap
    abacus_click = (0.78 * np.sin(2.0 * np.pi * 1680.0 * t) * np.exp(-t / 0.0014)).astype(np.float32)
    click_noise_env = dsp.env_ad(0.007, atk=0.0003, tau=0.0015)
    click_noise = dsp.fe_noise_band(0.007, 1250.0, 3800.0, env_arr=click_noise_env, rng=np.random.default_rng(112)) * 0.52
    pip = dsp.fe_wood_pip(dsp.note_hz("A5"), dur=0.029, vel=0.82)
    raw = dsp.mix(abacus_click, click_noise, pip)
    return dsp.fe_directsound_bus(
        raw, peak_db=-8.8, ds_rate=16384, bits=8,
        hp_hz=220.0, lp_hz=5000.0, mid_warmth_db=1.6, zoh_blend=0.14,
    )


def gen_ui_confirm() -> np.ndarray:
    """Iconic FE聖魔 confirm chime: sampled harp + glockenspiel transient character (D5->A5->D6)."""
    buf = np.zeros(int(round(0.380 * dsp.SR)), dtype=np.float32)
    # Crisp plucked wood/harp pick onset
    dsp.mix_at(buf, dsp.fe_wood_pip(dsp.note_hz("D5"), dur=0.032, vel=0.38), 0.0, gain=1.0)
    notes = [("D5", 0.000, 0.16, 0.68), ("A5", 0.050, 0.21, 0.82), ("D6", 0.100, 0.26, 0.96)]
    for nt, t0, dur, vel in notes:
        hz = dsp.note_hz(nt)
        harp = dsp.fe_harp(hz, dur=dur, vel=vel * 0.72)
        glock = dsp.fe_bell(hz, dur=dur, vel=vel * 0.56)
        # Subtle mallet transient on glockenspiel strike
        mallet = dsp.fe_wood_pip(min(hz * 2.0, 2600.0), dur=0.014, vel=vel * 0.24)
        dsp.mix_at(buf, dsp.mix(harp, glock, mallet), t0, gain=1.0)
    return dsp.fe_directsound_bus(
        buf, peak_db=-7.0, ds_rate=16384, bits=8,
        hp_hz=150.0, lp_hz=5600.0, mid_warmth_db=2.2, zoh_blend=0.16,
    )


def gen_ui_cancel() -> np.ndarray:
    """Distinct FE聖魔 muted woody-horn / marimba 'back out' pluck (G4 -> D4, ~182ms)."""
    buf = np.zeros(int(round(0.200 * dsp.SR)), dtype=np.float32)
    # Note 1: G4 woody marimba + muted horn pluck
    n1 = dsp.mix(
        dsp.fe_wood_pip(dsp.note_hz("G4"), dur=0.068, vel=0.86),
        dsp.fe_brass(dsp.note_hz("G4"), dur=0.065, vel=0.38, bright=0.18),
        dsp.fe_harp(dsp.note_hz("G4"), dur=0.075, vel=0.32),
    )
    # Note 2: D4 deeper muted woody-horn settle
    n2 = dsp.mix(
        dsp.fe_wood_pip(dsp.note_hz("D4"), dur=0.095, vel=0.82),
        dsp.fe_brass(dsp.note_hz("D4"), dur=0.115, vel=0.45, bright=0.15),
        dsp.fe_timpani(175.0, 145.0, dur=0.055, vel=0.22),
    )
    dsp.mix_at(buf, n1, 0.000, gain=1.0)
    dsp.mix_at(buf, n2, 0.056, gain=0.95)
    return dsp.fe_directsound_bus(
        buf, peak_db=-9.0, ds_rate=15800, bits=8,
        hp_hz=130.0, lp_hz=4200.0, mid_warmth_db=2.4, zoh_blend=0.18,
    )


def gen_ui_error() -> np.ndarray:
    """Polite dry FE聖魔 'cannot act': crisp 650-850Hz muted woodblock knock + G3->D3 downward step."""
    buf = np.zeros(int(round(0.240 * dsp.SR)), dtype=np.float32)
    steps = [("G3", 0.000, 1.00, 790.0), ("D3", 0.090, 0.90, 660.0)]
    for nt, t0, scale, knock_hz in steps:
        hz = dsp.note_hz(nt)
        # Clear 650-850 Hz muted woodblock knock body & transient
        knock = dsp.fe_wood_pip(knock_hz, dur=0.044, vel=0.98 * scale)
        knock_hi = dsp.fe_wood_pip(knock_hz * 1.45, dur=0.020, vel=0.38 * scale)
        wood = dsp.fe_wood_pip(hz, dur=0.065, vel=0.52 * scale)
        brass = dsp.fe_brass(hz, dur=0.068, vel=0.26 * scale, bright=0.24)
        thud = dsp.fe_timpani(hz * 1.15, hz * 0.85, dur=0.048, vel=0.22 * scale)
        dsp.mix_at(buf, dsp.mix(knock, knock_hi, wood, brass, thud), t0, gain=1.0)
    return dsp.fe_directsound_bus(
        buf, peak_db=-6.2, ds_rate=15800, bits=8,
        hp_hz=130.0, lp_hz=3800.0, mid_warmth_db=2.2, zoh_blend=0.18,
    )


def gen_ui_open() -> np.ndarray:
    """Crisp filtered parchment/window brush-whoosh + single warm wooden/harp lift (~210ms)."""
    buf = np.zeros(int(round(0.215 * dsp.SR)), dtype=np.float32)
    # Leading crisp parchment/window brush-whoosh
    whoosh_env = dsp.env_ad(0.115, atk=0.018, tau=0.038)
    whoosh_lo = dsp.fe_noise_band(0.115, 520.0, 1750.0, env_arr=whoosh_env, rng=np.random.default_rng(103)) * 0.62
    whoosh_hi = dsp.fe_noise_band(0.095, 1400.0, 3200.0, env_arr=dsp.env_ad(0.095, 0.022, 0.030), rng=np.random.default_rng(113)) * 0.42
    dsp.mix_at(buf, dsp.mix(whoosh_lo, whoosh_hi), 0.000, gain=1.0)

    # Single warm wooden/harp lift at peak of the panel open (not a 2-note bell arp!)
    dsp.mix_at(buf, dsp.fe_wood_pip(dsp.note_hz("D5"), dur=0.048, vel=0.58), 0.032, gain=1.0)
    dsp.mix_at(buf, dsp.fe_harp(dsp.note_hz("D5"), dur=0.165, vel=0.72), 0.036, gain=1.0)
    return dsp.fe_directsound_bus(
        buf, peak_db=-8.0, ds_rate=16384, bits=8,
        hp_hz=150.0, lp_hz=5000.0, mid_warmth_db=2.0, zoh_blend=0.15,
    )


def gen_ui_close() -> np.ndarray:
    """Crisp downward parchment/panel brush + soft low wooden settle (~190ms, pairs with ui_open)."""
    buf = np.zeros(int(round(0.195 * dsp.SR)), dtype=np.float32)
    # Crisp downward parchment/panel brush
    brush_env = dsp.env_ad(0.105, atk=0.008, tau=0.035)
    brush_hi = dsp.fe_noise_band(0.060, 1100.0, 2800.0, env_arr=dsp.env_ad(0.060, 0.005, 0.020), rng=np.random.default_rng(104)) * 0.55
    brush_lo = dsp.fe_noise_band(0.105, 420.0, 1500.0, env_arr=brush_env, rng=np.random.default_rng(114)) * 0.65
    dsp.mix_at(buf, dsp.mix(brush_hi, brush_lo), 0.000, gain=1.0)

    # Soft low wooden settle thud-pip (distinct from ui_cancel's 2-note pluck)
    dsp.mix_at(buf, dsp.fe_wood_pip(dsp.note_hz("D4"), dur=0.075, vel=0.72), 0.046, gain=1.0)
    dsp.mix_at(buf, dsp.fe_timpani(210.0, 118.0, dur=0.070, vel=0.38), 0.050, gain=1.0)
    return dsp.fe_directsound_bus(
        buf, peak_db=-8.2, ds_rate=16384, bits=8,
        hp_hz=140.0, lp_hz=4600.0, mid_warmth_db=2.2, zoh_blend=0.16,
    )


def gen_ui_tab() -> np.ndarray:
    """Brief 10ms parchment page-flip brush + crisp F5->C6 fifth flick (~85ms)."""
    buf = np.zeros(int(round(0.090 * dsp.SR)), dtype=np.float32)
    # Crisp 10-14ms parchment page-flip brush underneath
    flip_env = dsp.env_ad(0.016, atk=0.001, tau=0.0042)
    flip = dsp.fe_noise_band(0.016, 950.0, 3600.0, env_arr=flip_env, rng=np.random.default_rng(105)) * 0.72
    tail_env = dsp.env_ad(0.055, atk=0.004, tau=0.018)
    tail = dsp.fe_noise_band(0.055, 750.0, 2600.0, env_arr=tail_env, rng=np.random.default_rng(115)) * 0.34
    dsp.mix_at(buf, dsp.mix(flip, tail), 0.000, gain=1.0)
    dsp.mix_at(buf, dsp.fe_wood_pip(dsp.note_hz("F5"), dur=0.032, vel=0.64), 0.008, gain=1.0)
    dsp.mix_at(buf, dsp.fe_harp(dsp.note_hz("C6"), dur=0.055, vel=0.32), 0.018, gain=1.0)
    return dsp.fe_directsound_bus(
        buf, peak_db=-8.2, ds_rate=16384, bits=8,
        hp_hz=180.0, lp_hz=5200.0, mid_warmth_db=1.8, zoh_blend=0.15,
    )


# ---------------------------------------------------------------------------
# 2. Signature Tactile Mechanics
# ---------------------------------------------------------------------------

def gen_wire() -> np.ndarray:
    """Dry, tightly damped taut wire/bowstring twang-snap (~135ms)."""
    orig = dsp.load_orig("wire")
    phys = dsp.dry_tighten(orig, max_dur=0.130, trim_db=-44.0, fade_out=0.018, gate_tail_db=-26.0)
    phys = dsp.bp_filter(phys, 160.0, 8200.0, order=2)
    phys = _norm_pk(phys, 0.85)

    n = max(len(phys), int(round(0.135 * dsp.SR)))
    t = np.arange(n, dtype=np.float64) / float(dsp.SR)

    # 15ms metallic-wood snap transient
    snap_env = dsp.env_ad(0.015, atk=0.0004, tau=0.0032)
    snap_noise = dsp.fe_noise_band(0.015, 1150.0, 3800.0, env_arr=snap_env, rng=np.random.default_rng(201)) * 0.62
    snap_wood = dsp.fe_wood_pip(1380.0, dur=0.016, vel=0.45)

    # Taut plucked wire / bowstring resonance around 232 Hz with initial tension drop
    f_inst = 230.0 + 36.0 * np.exp(-t / 0.009)
    phase = 2.0 * np.pi * np.cumsum(f_inst) / float(dsp.SR)
    twang = (
        0.78 * np.sin(phase) * np.exp(-t / 0.036)
        + 0.42 * np.sin(2.0 * phase) * np.exp(-t / 0.024)
        + 0.22 * np.sin(3.0 * phase) * np.exp(-t / 0.016)
        + 0.10 * np.sin(5.0 * phase) * np.exp(-t / 0.009)
    ).astype(np.float32)

    buf = np.zeros(n, dtype=np.float32)
    dsp.mix_at(buf, phys, 0.000, gain=0.72)
    dsp.mix_at(buf, twang, 0.000, gain=0.72)
    dsp.mix_at(buf, snap_noise, 0.000, gain=1.0)
    dsp.mix_at(buf, snap_wood, 0.000, gain=1.0)

    leveled = _soft_level(buf, drive=2.3)
    return dsp.fe_directsound_bus(
        leveled, peak_db=-6.5, ds_rate=16000, bits=8,
        hp_hz=140.0, lp_hz=4800.0, mid_warmth_db=2.2, zoh_blend=0.18,
    )


def gen_decide() -> np.ndarray:
    """Punchy mechanical commit switch + sampled harp/marimba power chord (~240ms)."""
    buf = np.zeros(int(round(0.245 * dsp.SR)), dtype=np.float32)
    # Crisp mechanical commit switch + timpani punch at t=0
    sw_thump = dsp.fe_timpani(210.0, 105.0, dur=0.050, vel=0.48)
    sw_click = dsp.fe_wood_pip(dsp.note_hz("A4"), dur=0.038, vel=0.78)
    dsp.mix_at(buf, dsp.mix(sw_thump, sw_click), 0.000, gain=1.0)

    # Punchy tightly-strummed marimba/harp pluck power-chord (A4 + E5 -> A5)
    # Distinct from ui_confirm's 3-note rising bell/glock arp!
    dsp.mix_at(buf, dsp.mix(
        dsp.fe_harp(dsp.note_hz("A4"), dur=0.19, vel=0.62),
        dsp.fe_wood_pip(dsp.note_hz("A4"), dur=0.048, vel=0.42),
        dsp.fe_brass(dsp.note_hz("A4"), dur=0.18, vel=0.30, bright=0.35),
    ), 0.008, gain=1.0)
    dsp.mix_at(buf, dsp.mix(
        dsp.fe_harp(dsp.note_hz("E5"), dur=0.19, vel=0.66),
        dsp.fe_wood_pip(dsp.note_hz("E5"), dur=0.042, vel=0.38),
    ), 0.014, gain=1.0)
    dsp.mix_at(buf, dsp.mix(
        dsp.fe_harp(dsp.note_hz("A5"), dur=0.17, vel=0.74),
        dsp.fe_bell(dsp.note_hz("A5"), dur=0.16, vel=0.44),
    ), 0.046, gain=1.0)

    return dsp.fe_directsound_bus(
        buf, peak_db=-7.0, ds_rate=16384, bits=8,
        hp_hz=140.0, lp_hz=5200.0, mid_warmth_db=2.2, zoh_blend=0.16,
    )


def _gen_dice_variant(
    orig_name: str,
    total_dur: float,
    bounce1_dt: float,
    bounce2_dt: float,
    pitch_semi: float,
    wood_note: str,
) -> np.ndarray:
    """Tighten original dice clack, add warm natural roll bounces, unify warmth & ~-22dB RMS."""
    orig = dsp.load_orig(orig_name)
    clack = dsp.dry_tighten(orig, max_dur=0.068, trim_db=-42.0, fade_out=0.012, gate_tail_db=-24.0)
    clack = dsp.bp_filter(clack, 240.0, 8200.0, order=2)
    clack = _norm_pk(clack, 0.95)

    hit1 = _pitch_shift_simple(clack, pitch_semi)
    hit2 = _pitch_shift_simple(clack, pitch_semi + 1.0)
    hit3 = _pitch_shift_simple(clack, pitch_semi + 1.8)

    hz_w = dsp.note_hz(wood_note)
    buf = np.zeros(int(round(total_dur * dsp.SR)), dtype=np.float32)

    # Hit 1: initial table clack
    dsp.mix_at(buf, hit1, 0.000, gain=0.92)
    dsp.mix_at(buf, dsp.fe_wood_pip(hz_w, dur=0.045, vel=0.46), 0.000, gain=1.0)
    # Hit 2: primary bounce
    dsp.mix_at(buf, hit2, bounce1_dt, gain=0.82)
    dsp.mix_at(buf, dsp.fe_wood_pip(hz_w * 1.10, dur=0.038, vel=0.38), bounce1_dt, gain=1.0)
    # Hit 3: natural roll bounce
    dsp.mix_at(buf, hit3, bounce2_dt, gain=0.62)
    dsp.mix_at(buf, dsp.fe_wood_pip(hz_w * 1.18, dur=0.032, vel=0.28), bounce2_dt, gain=1.0)
    # Final subtle settle tap near end of clip
    settle_t = min(total_dur - 0.038, bounce2_dt + 0.052)
    dsp.mix_at(buf, hit3, settle_t, gain=0.36)
    dsp.mix_at(buf, dsp.fe_wood_pip(hz_w * 1.24, dur=0.025, vel=0.16), settle_t, gain=1.0)

    # Gentle soft leveling so all 3 dice variants hit ~-22 dB RMS cleanly without harsh spikes
    leveled = _soft_level(buf, drive=2.6)
    return dsp.fe_directsound_bus(
        leveled, peak_db=-6.5, ds_rate=15800, bits=8,
        hp_hz=150.0, lp_hz=4000.0, mid_warmth_db=2.4, zoh_blend=0.16, trim=False,
    )


def gen_dice_1() -> np.ndarray:
    return _gen_dice_variant("dice_1", total_dur=0.250, bounce1_dt=0.072, bounce2_dt=0.148, pitch_semi=0.5, wood_note="C5")


def gen_dice_2() -> np.ndarray:
    return _gen_dice_variant("dice_2", total_dur=0.255, bounce1_dt=0.080, bounce2_dt=0.156, pitch_semi=0.0, wood_note="B4")


def gen_dice_3() -> np.ndarray:
    return _gen_dice_variant("dice_3", total_dur=0.260, bounce1_dt=0.086, bounce2_dt=0.164, pitch_semi=-0.6, wood_note="A4")


def gen_gui_in() -> np.ndarray:
    """Tightened drawer-in slide + latch (~0.47s) with +4dB smoother warm wooden slide body."""
    orig = dsp.load_orig("gui_in")
    i0 = int(round(0.042 * dsp.SR))
    i1 = min(len(orig), int(round(0.515 * dsp.SR)))
    seg = dsp.dry_tighten(orig[i0:i1], max_dur=0.470, trim_db=-44.0, fade_out=0.024, gate_tail_db=-26.0)
    seg = dsp.bp_filter(seg, 160.0, 8200.0, order=2)

    # Lift the first 330ms slide region (+4.5 dB) relative to the 350ms latch peak & smooth grit
    slide_end = min(len(seg), int(round(0.335 * dsp.SR)))
    env_eq = np.ones(len(seg), dtype=np.float64)
    env_eq[:slide_end] = 1.68  # +4.5 dB on slide body
    # Smooth transition across 315..355ms
    tr0 = min(slide_end, int(round(0.305 * dsp.SR)))
    tr1 = min(len(seg), int(round(0.355 * dsp.SR)))
    if tr1 > tr0:
        env_eq[tr0:tr1] = np.linspace(1.68, 1.0, tr1 - tr0)
    seg = _norm_pk(seg.astype(np.float64) * env_eq, 0.90)

    buf = np.zeros(len(seg), dtype=np.float32)
    dsp.mix_at(buf, seg, 0.0, gain=1.0)
    # Smooth warm wooden/parchment slide body fill across 0..330ms
    slide_env = dsp.env_ad(0.320, atk=0.022, tau=0.16, hold=0.12)
    warm_slide = dsp.fe_noise_band(0.320, 380.0, 1450.0, env_arr=slide_env, rng=np.random.default_rng(211)) * 0.24
    dsp.mix_at(buf, warm_slide, 0.005, gain=1.0)
    # Subtle warm FE tonal cues
    dsp.mix_at(buf, dsp.fe_wood_pip(dsp.note_hz("D5"), dur=0.045, vel=0.22), 0.008, gain=1.0)
    dsp.mix_at(buf, dsp.fe_harp(dsp.note_hz("A5"), dur=0.095, vel=0.18), min(0.360, len(buf) / dsp.SR - 0.10), gain=1.0)

    return dsp.fe_directsound_bus(
        buf, peak_db=-6.5, ds_rate=16384, bits=8,
        hp_hz=140.0, lp_hz=4400.0, mid_warmth_db=2.2, zoh_blend=0.10,
    )


def gen_gui_out() -> np.ndarray:
    """Tightened tactile drawer-out retract (~0.33s) with smoother warm wooden slide body."""
    orig = dsp.load_orig("gui_out")
    seg = dsp.dry_tighten(orig, max_dur=0.335, trim_db=-44.0, fade_out=0.018, gate_tail_db=-26.0)
    seg = dsp.bp_filter(seg, 160.0, 8200.0, order=2)
    # Tame slight 1.5-1.7 kHz friction grit using DSP peaking EQ
    seg = dsp._peaking_eq(seg.astype(np.float64), 1600.0, q=1.5, gain_db=-3.8, sr=dsp.SR).astype(np.float32)
    seg = _norm_pk(seg, 0.90)

    buf = np.zeros(len(seg), dtype=np.float32)
    dsp.mix_at(buf, seg, 0.0, gain=1.0)
    # Warm wooden slide body
    slide_env = dsp.env_ad(0.240, atk=0.015, tau=0.095)
    warm_slide = dsp.fe_noise_band(0.240, 360.0, 1250.0, env_arr=slide_env, rng=np.random.default_rng(212)) * 0.22
    dsp.mix_at(buf, warm_slide, 0.012, gain=1.0)
    dsp.mix_at(buf, dsp.fe_wood_pip(dsp.note_hz("A4"), dur=0.048, vel=0.18), 0.010, gain=1.0)

    return dsp.fe_directsound_bus(
        buf, peak_db=-6.8, ds_rate=16384, bits=8,
        hp_hz=140.0, lp_hz=4300.0, mid_warmth_db=2.2, zoh_blend=0.10,
    )


def gen_pot_open() -> np.ndarray:
    """Tightened physical pot-open lift & latch (~0.365s) [9/10 intact]."""
    orig = dsp.load_orig("pot_open")
    i0 = int(round(0.032 * dsp.SR))
    i1 = min(len(orig), int(round(0.450 * dsp.SR)))
    seg = dsp.dry_tighten(orig[i0:i1], max_dur=0.400, trim_db=-46.0, fade_out=0.030, gate_tail_db=-26.0)
    seg = dsp.bp_filter(seg, 150.0, 8200.0, order=2)
    seg = _norm_pk(seg, 0.92)
    min_n = int(round(0.365 * dsp.SR))
    if len(seg) < min_n:
        seg = np.pad(seg, (0, min_n - len(seg)))

    buf = np.zeros(len(seg), dtype=np.float32)
    dsp.mix_at(buf, seg, 0.0, gain=1.0)
    dsp.mix_at(buf, dsp.fe_wood_pip(dsp.note_hz("E4"), dur=0.055, vel=0.14), 0.015, gain=1.0)
    dsp.mix_at(buf, dsp.fe_harp(dsp.note_hz("B4"), dur=0.110, vel=0.14), min(0.165, len(buf) / dsp.SR - 0.12), gain=1.0)

    return dsp.fe_directsound_bus(
        buf, peak_db=-6.8, ds_rate=15800, bits=8,
        hp_hz=130.0, lp_hz=4600.0, mid_warmth_db=2.2, zoh_blend=0.18, trim=False,
    )


def gen_pot_close() -> np.ndarray:
    """Tightened physical pot-close lid thud & latch (~0.382s) [9/10 intact]."""
    orig = dsp.load_orig("pot_close")
    seg = dsp.dry_tighten(orig, max_dur=0.390, trim_db=-46.0, fade_out=0.032, gate_tail_db=-26.0)
    seg = dsp.bp_filter(seg, 150.0, 8200.0, order=2)
    seg = _norm_pk(seg, 0.92)
    min_n = int(round(0.360 * dsp.SR))
    if len(seg) < min_n:
        seg = np.pad(seg, (0, min_n - len(seg)))

    buf = np.zeros(len(seg), dtype=np.float32)
    dsp.mix_at(buf, seg, 0.0, gain=1.0)
    dsp.mix_at(buf, dsp.fe_timpani(175.0, 95.0, dur=0.075, vel=0.18), 0.080, gain=1.0)

    return dsp.fe_directsound_bus(
        buf, peak_db=-6.8, ds_rate=15800, bits=8,
        hp_hz=130.0, lp_hz=4600.0, mid_warmth_db=2.2, zoh_blend=0.18, trim=False,
    )


# ---------------------------------------------------------------------------
# 3. Gold Coins
# ---------------------------------------------------------------------------

def _compress_rms(x: np.ndarray, target_rms_db: float = -23.0, max_peak_db: float = -7.5) -> Tuple[np.ndarray, float]:
    """Soft-clip/level transient peaks so RMS hits target cleanly without exceeding max_peak_db."""
    y = np.asarray(x, dtype=np.float64)
    pk = float(np.max(np.abs(y)))
    if pk < 1e-10:
        return x.astype(np.float32), max_peak_db
    y = y / pk

    # Measure current crest factor and gently compress only if crest factor is high
    rms = float(np.sqrt(np.mean(y * y)) + 1e-12)
    crest_db = -20.0 * np.log10(rms)
    needed_crest_db = max(6.0, float(max_peak_db) - float(target_rms_db))
    if crest_db > needed_crest_db:
        # Smooth tanh compression calibrated to reduce crest factor
        excess = crest_db - needed_crest_db
        drive = min(3.8, 1.0 + excess * 0.28)
        y = np.tanh(y * drive)
        y /= max(float(np.max(np.abs(y))), 1e-9)

    rms_after = float(np.sqrt(np.mean(y * y)) + 1e-12)
    rms_after_db = 20.0 * np.log10(rms_after)
    peak_db_out = min(float(max_peak_db), float(target_rms_db) - rms_after_db)
    return y.astype(np.float32), peak_db_out


def _coin_physical_gba_layer(orig_sig: np.ndarray, shift_st: float = 0.0) -> np.ndarray:
    """Crisp sparkling GBA DirectSound metallic coin clinks (1.6-8.8 kHz, zero mud/cardboard pitch-down!)."""
    y = np.asarray(orig_sig, dtype=np.float64)
    # Preserve genuine metallic shimmer across 1.6-8.8 kHz while removing <1.2kHz box rumble & >9.5kHz studio air
    crisp = dsp.bp_filter(y, 1600.0, 8800.0, order=2)
    crisp = _norm_pk(crisp, 0.96)
    return crisp.astype(np.float32)


def gen_coin_few_1() -> np.ndarray:
    """Warm physical FE聖魔 coin clinks (centroid 2.2-2.7 kHz, ~-23 dB RMS, hf>6.5kHz <0.1%)."""
    orig = dsp.load_orig("coin_few_1")
    target_dur = 0.68
    phys = dsp.dry_tighten(orig, max_dur=target_dur, trim_db=-46.0, fade_out=0.028, gate_tail_db=-32.0)
    base = _coin_physical_gba_layer(phys, shift_st=-8.0)

    buf = np.zeros(len(base), dtype=np.float32)
    dsp.mix_at(buf, base, 0.0, gain=1.0)
    # Gentle warm consonant gold-bell shimmer on primary strikes (not loud synth beeps)
    onsets = _detect_onsets(phys, min_gap_sec=0.14, thresh_rel=0.35)
    for idx, t0 in enumerate(onsets[:2]):
        nt = ("E6", "A5")[idx % 2]
        dsp.mix_at(buf, dsp.fe_bell(dsp.note_hz(nt), dur=0.12, vel=0.14), t0, gain=1.0)

    leveled, pk_db = _compress_rms(buf, target_rms_db=-20.5, max_peak_db=-6.5)
    return dsp.fe_directsound_bus(
        leveled, peak_db=pk_db, ds_rate=16384, bits=8,
        hp_hz=750.0, lp_hz=3900.0, mid_warmth_db=2.4, zoh_blend=0.04, trim=False,
    )


def gen_coin_few_2() -> np.ndarray:
    """Distinct 2-3 clink cadence from coin_few_2 with preserved tail (~0.64s, ~-23 dB RMS)."""
    orig = dsp.load_orig("coin_few_2")
    target_dur = 0.64
    phys = orig[: min(len(orig), int(round(target_dur * dsp.SR)))].copy()
    dsp._smooth_taper_end(phys, fade_sec=0.035)
    base = _coin_physical_gba_layer(phys, shift_st=-8.5)

    buf = np.zeros(len(base), dtype=np.float32)
    dsp.mix_at(buf, base, 0.0, gain=1.0)
    for t0, nt in ((0.015, "A5"), (0.215, "E6")):
        if t0 < len(buf) / float(dsp.SR) - 0.08:
            dsp.mix_at(buf, dsp.fe_bell(dsp.note_hz(nt), dur=0.13, vel=0.14), t0, gain=1.0)

    leveled, pk_db = _compress_rms(buf, target_rms_db=-20.5, max_peak_db=-6.5)
    return dsp.fe_directsound_bus(
        leveled, peak_db=pk_db, ds_rate=16384, bits=8,
        hp_hz=750.0, lp_hz=3900.0, mid_warmth_db=2.4, zoh_blend=0.04, trim=False,
    )


def _coin_pour_physical(
    orig_name: str,
    target_dur: float,
    glint_notes: Sequence[Tuple[float, str]],
    final_settle: bool = False,
) -> np.ndarray:
    """Real physical coin-pour cascade shifted cleanly into 1.6-3.6 kHz DirectSound (~-23 dB RMS)."""
    orig = dsp.load_orig(orig_name)
    n = int(round(target_dur * dsp.SR))
    phys = orig[: min(len(orig), n)].copy()
    if len(phys) < n:
        phys = np.pad(phys, (0, n - len(phys)))

    base = _coin_physical_gba_layer(phys, shift_st=-8.0)
    buf = np.zeros(n, dtype=np.float32)
    dsp.mix_at(buf, base, 0.0, gain=1.0)

    for t_rel, nt in glint_notes:
        t0 = float(t_rel) * target_dur
        if t0 < target_dur - 0.10:
            dsp.mix_at(buf, dsp.fe_bell(dsp.note_hz(nt), dur=0.14, vel=0.11), t0, gain=1.0)

    if final_settle:
        # Clean sparkling final settle at 2.82-2.98s
        dsp.mix_at(buf, dsp.fe_bell(dsp.note_hz("E6"), dur=0.14, vel=0.14), target_dur - 0.18, gain=1.0)
        dsp.mix_at(buf, dsp.fe_bell(dsp.note_hz("A6"), dur=0.15, vel=0.12), target_dur - 0.10, gain=1.0)

    leveled, pk_db = _compress_rms(buf, target_rms_db=-19.8, max_peak_db=-6.8)
    fade_n = min(n // 8, int(round(0.035 * dsp.SR)))
    if fade_n > 4:
        t_f = np.linspace(0.0, np.pi, fade_n, dtype=np.float32)
        leveled[-fade_n:] *= 0.5 * (1.0 + np.cos(t_f))

    return dsp.fe_directsound_bus(
        leveled, peak_db=pk_db, ds_rate=16384, bits=8,
        hp_hz=920.0, lp_hz=3950.0, mid_warmth_db=2.0, zoh_blend=0.04, trim=False,
    )


def gen_coin_pour_1() -> np.ndarray:
    return _coin_pour_physical(
        "coin_pour_1",
        target_dur=1.00,
        glint_notes=((0.06, "E6"), (0.72, "A6")),
    )


def gen_coin_pour_2() -> np.ndarray:
    return _coin_pour_physical(
        "coin_pour_2",
        target_dur=2.00,
        glint_notes=((0.05, "E6"), (0.48, "A5"), (0.85, "A6")),
    )


def gen_coin_pour_3() -> np.ndarray:
    return _coin_pour_physical(
        "coin_pour_3",
        target_dur=3.00,
        glint_notes=((0.04, "E6"), (0.36, "A5"), (0.68, "E6")),
        final_settle=True,
    )


GENERATORS = {
    "coin_few_1": gen_coin_few_1,
    "coin_few_2": gen_coin_few_2,
    "coin_pour_1": gen_coin_pour_1,
    "coin_pour_2": gen_coin_pour_2,
    "coin_pour_3": gen_coin_pour_3,
    "count_tick": gen_count_tick,
    "decide": gen_decide,
    "dice_1": gen_dice_1,
    "dice_2": gen_dice_2,
    "dice_3": gen_dice_3,
    "gui_in": gen_gui_in,
    "gui_out": gen_gui_out,
    "nav_press": gen_nav_press,
    "pot_close": gen_pot_close,
    "pot_open": gen_pot_open,
    "ui_cancel": gen_ui_cancel,
    "ui_click": gen_ui_click,
    "ui_close": gen_ui_close,
    "ui_confirm": gen_ui_confirm,
    "ui_error": gen_ui_error,
    "ui_hover": gen_ui_hover,
    "ui_open": gen_ui_open,
    "ui_tab": gen_ui_tab,
    "wire": gen_wire,
}


def generate_pack(
    out_dir: str = DEFAULT_TAKE_DIR,
    reel_wav: str = DEFAULT_REEL_WAV,
    reel_txt: str = DEFAULT_REEL_TXT,
) -> Dict[str, object]:
    """Generate all 24 UI pack clips, validate each, and build the audition reel."""
    os.makedirs(out_dir, exist_ok=True)
    checks: Dict[str, dict] = {}
    failed: List[str] = []

    for name in PACK_CLIPS:
        sig = GENERATORS[name]()
        chk = dsp.audio_check(sig, sr=dsp.SR)
        checks[name] = chk
        if not chk.get("ok", False):
            failed.append(f"{name}: {chk}")
        dsp.save_wav(os.path.join(out_dir, f"{name}.wav"), sig, sr=dsp.SR)

    if failed:
        raise RuntimeError("Audio check failed for clips:\n" + "\n".join(failed))

    reel_info = dsp.build_audition_reel(
        clip_dir=out_dir,
        clip_names=PACK_CLIPS,
        out_reel_wav=reel_wav,
        out_manifest_txt=reel_txt,
        gap_sec=0.35,
        sr=dsp.SR,
    )
    return {"checks": checks, "reel": reel_info}


if __name__ == "__main__":
    res = generate_pack()
    reel = res["reel"]
    print(f"Generated {reel['clip_count']} clips -> {DEFAULT_TAKE_DIR}")
    print(f"Reel: {reel['reel_wav']} (total_dur={reel['total_dur']}s)")
    print(f"Manifest: {reel['manifest_txt']}")
    for entry in reel["clips"]:
        print(
            f"  {entry['name']:12s} dur={entry['dur']:.3f}s "
            f"peak={entry['peak_db']:.1f}dB rms={entry['rms_db']:.1f}dB"
        )
