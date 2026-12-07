"""Fire Emblem: The Sacred Stones (FE聖魔の光石) GBA DirectSound Pack: `combat` (18 clips).

Generates grounded, punchy GBA MP2K DirectSound 8-bit PCM combat SFX & tactical
stingers into `Captures/sfx_fe_seima_retakes/take_<N>/combat/` plus an audition reel.
"""

from __future__ import annotations

import argparse
import os
import sys
from pathlib import Path

import numpy as np

REPO_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(Path(__file__).resolve().parent))

from sfx_fe_seima_dsp import (
    SR,
    audio_check,
    bp_filter,
    build_audition_reel,
    dry_tighten,
    env_ad,
    fe_arp,
    fe_bell,
    fe_brass,
    fe_chord,
    fe_directsound_bus,
    fe_harp,
    fe_noise_band,
    fe_timpani,
    load_orig,
    lp_filter,
    mix,
    mix_at,
    note_hz,
    save_wav,
)

CLIP_NAMES: list[str] = [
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


def _norm_peak(x: np.ndarray, target: float = 1.0) -> np.ndarray:
    pk = float(np.max(np.abs(x))) if len(x) else 0.0
    if pk > 1e-9:
        return (x / pk * target).astype(np.float32)
    return x.astype(np.float32)


def _orig_conditioned(
    name: str,
    max_dur: float,
    trim_db: float = -46.0,
    gate_tail_db: float | None = -30.0,
    fade_out: float = 0.025,
) -> np.ndarray:
    raw = load_orig(name)
    tight = dry_tighten(
        raw,
        max_dur=max_dur,
        trim_db=trim_db,
        fade_out=fade_out,
        gate_tail_db=gate_tail_db,
    )
    return _norm_peak(tight, 1.0)


def _swell_env(n: int, atk_frac: float = 0.35, rel_frac: float = 0.25) -> np.ndarray:
    t = np.linspace(0.0, 1.0, max(1, n), dtype=np.float64)
    env = np.ones_like(t)
    if atk_frac > 0.0:
        m = t < atk_frac
        env[m] = 0.5 * (1.0 - np.cos(np.pi * t[m] / atk_frac))
    if rel_frac > 0.0:
        m = t > (1.0 - rel_frac)
        env[m] *= 0.5 * (1.0 + np.cos(np.pi * (t[m] - (1.0 - rel_frac)) / rel_frac))
    return env.astype(np.float32)


def _decay_shape(x: np.ndarray, hold_sec: float = 0.035, tau_sec: float = 0.08, fade_out_sec: float = 0.045) -> np.ndarray:
    """Apply smooth post-transient exponential decay and cosine tail taper."""
    n = len(x)
    if n < 8:
        return x.astype(np.float32)
    t = np.arange(n, dtype=np.float64) / float(SR)
    env = np.ones(n, dtype=np.float64)
    m_dec = t > hold_sec
    if np.any(m_dec):
        env[m_dec] = np.exp(-(t[m_dec] - hold_sec) / max(1e-4, tau_sec))
    fade_n = min(n // 2, max(4, int(round(fade_out_sec * SR))))
    if fade_n > 0:
        ft = np.linspace(0.0, np.pi, fade_n, dtype=np.float64)
        env[-fade_n:] *= 0.5 * (1.0 + np.cos(ft))
    return (x.astype(np.float64) * env).astype(np.float32)


def _punch_comp(x: np.ndarray, drive: float = 2.0) -> np.ndarray:
    """Gentle GBA-style soft peak saturation so transient spikes don't starve body RMS."""
    arr = np.asarray(x, dtype=np.float64)
    pk = float(np.max(np.abs(arr))) if len(arr) else 0.0
    if pk < 1e-9 or drive <= 0.1:
        return x.astype(np.float32)
    norm = arr / pk
    sat = np.tanh(norm * float(drive)) / np.tanh(float(drive))
    return (sat * pk).astype(np.float32)


# ---------------------------------------------------------------------------
# Impact / Weapon / Block / Hurt Clips
# ---------------------------------------------------------------------------

def gen_slash_swing() -> np.ndarray:
    orig = _orig_conditioned("slash_swing", max_dur=0.26, gate_tail_db=-26.0, fade_out=0.024)
    orig = _decay_shape(orig, hold_sec=0.045, tau_sec=0.075, fade_out_sec=0.035)
    # Crisp 40ms blade-whip attack
    whip_env = env_ad(0.060, atk=0.002, tau=0.018)
    whip_air = fe_noise_band(0.060, 1300.0, 3800.0, env_arr=whip_env, rng=np.random.default_rng(101))
    whip_snap = fe_timpani(460.0, 210.0, 0.045, vel=0.22)
    whoosh_body = fe_noise_band(
        0.18,
        750.0,
        2800.0,
        env_arr=env_ad(0.18, atk=0.008, tau=0.055),
        rng=np.random.default_rng(111),
    )
    buf = np.zeros(max(len(orig), int(0.25 * SR)), dtype=np.float32)
    mix_at(buf, orig, 0.0, gain=0.85)
    mix_at(buf, whip_air, 0.0, gain=0.62)
    mix_at(buf, whip_snap, 0.0, gain=1.0)
    mix_at(buf, whoosh_body, 0.01, gain=0.45)
    buf = _punch_comp(buf, drive=2.1)
    return fe_directsound_bus(buf, peak_db=-5.5, ds_rate=16384, lp_hz=5500.0)


def gen_hit_slash() -> np.ndarray:
    # Kept intact from Take 1 (9/10)
    orig = _orig_conditioned("hit_slash", max_dur=0.28, gate_tail_db=-32.0, fade_out=0.016)
    punch = fe_timpani(185.0, 78.0, 0.09, vel=0.32)
    bite = fe_noise_band(
        0.055,
        1600.0,
        4200.0,
        env_arr=env_ad(0.055, atk=0.001, tau=0.014),
        rng=np.random.default_rng(102),
    )
    sig = mix(orig * 0.90, punch, bite * 0.18)
    return fe_directsound_bus(sig, peak_db=-5.5, ds_rate=16384)


def gen_hit_axe() -> np.ndarray:
    orig = _orig_conditioned("hit_axe", max_dur=0.34, gate_tail_db=-24.0, fade_out=0.035)
    orig = _decay_shape(orig, hold_sec=0.055, tau_sec=0.105, fade_out_sec=0.040)
    thump = fe_timpani(175.0, 72.0, 0.16, vel=0.34)
    body = fe_timpani(310.0, 145.0, 0.11, vel=0.22)
    sig = _punch_comp(mix(orig * 1.05, thump, body), drive=2.4)
    return fe_directsound_bus(sig, peak_db=-5.2, ds_rate=18157, hp_hz=150.0, lp_hz=9000.0)


def gen_hit_shield() -> np.ndarray:
    # Kept intact from Take 1 (9/10)
    orig = _orig_conditioned("hit_shield", max_dur=0.34, gate_tail_db=-32.0, fade_out=0.020)
    thud = fe_timpani(205.0, 95.0, 0.08, vel=0.18)
    sig = mix(orig * 1.00, thud)
    return fe_directsound_bus(sig, peak_db=-5.5, ds_rate=18157, lp_hz=9200.0)


def gen_hit_enemy() -> np.ndarray:
    orig = _orig_conditioned("hit_enemy", max_dur=0.26, gate_tail_db=-26.0, fade_out=0.040)
    # Punchy 0-35ms impact transient followed by smooth exponential decay to silence
    orig = _decay_shape(orig, hold_sec=0.038, tau_sec=0.068, fade_out_sec=0.040)
    thump = fe_timpani(205.0, 80.0, 0.13, vel=0.28)
    snap = fe_timpani(380.0, 160.0, 0.06, vel=0.18)
    sig = _punch_comp(mix(orig * 1.05, thump, snap), drive=1.8)
    return fe_directsound_bus(sig, peak_db=-5.5, ds_rate=18157, lp_hz=9000.0)


def gen_block() -> np.ndarray:
    # Crisp metallic FE shield parry preserving the original steel ring without low-end mud
    orig = _orig_conditioned("block", max_dur=0.24, gate_tail_db=-26.0, fade_out=0.035)
    orig = _decay_shape(orig, hold_sec=0.035, tau_sec=0.075, fade_out_sec=0.035)
    # Light crisp shield body (do NOT drown steel under heavy timpani!)
    shield_body = fe_timpani(420.0, 195.0, 0.10, vel=0.24)
    # Crisp bright steel "kink!" accent
    kink_a = fe_bell(note_hz("G5"), 0.110, vel=0.36)
    kink_b = fe_bell(note_hz("D6"), 0.090, vel=0.28)
    kink_spark = fe_noise_band(
        0.040,
        2400.0,
        7800.0,
        env_arr=env_ad(0.040, atk=0.001, tau=0.011),
        rng=np.random.default_rng(103),
    )
    buf = np.zeros(int(0.24 * SR), dtype=np.float32)
    mix_at(buf, orig, 0.0, gain=1.05)
    mix_at(buf, shield_body, 0.0, gain=1.0)
    mix_at(buf, kink_a, 0.0, gain=1.0)
    mix_at(buf, kink_b, 0.004, gain=1.0)
    mix_at(buf, kink_spark, 0.0, gain=0.35)
    buf = _punch_comp(buf, drive=2.0)
    return fe_directsound_bus(buf, peak_db=-5.0, ds_rate=18157, hp_hz=220.0, lp_hz=9400.0)


def gen_hurt() -> np.ndarray:
    # Crisp dry FE damage thud with clear punchy impact transient
    body_mid = fe_timpani(340.0, 205.0, 0.12, vel=0.55)
    body_low = fe_timpani(235.0, 108.0, 0.14, vel=0.48)
    crunch = fe_noise_band(
        0.065,
        800.0,
        5200.0,
        env_arr=env_ad(0.065, atk=0.001, tau=0.018),
        rng=np.random.default_rng(104),
    )
    sig = mix(body_mid, body_low, crunch * 0.65)
    return fe_directsound_bus(sig, peak_db=-5.2, ds_rate=18157, hp_hz=160.0, lp_hz=9000.0)


# ---------------------------------------------------------------------------
# Critical Hits
# ---------------------------------------------------------------------------

def gen_hit_crit() -> np.ndarray:
    orig = _orig_conditioned("hit_crit", max_dur=0.50, gate_tail_db=-28.0, fade_out=0.045)
    orig = _decay_shape(orig, hold_sec=0.06, tau_sec=0.14, fade_out_sec=0.045)
    # Keep full original crisp FE crit cut (NO 4200Hz muffle filter!)
    body_punch = fe_timpani(440.0, 190.0, 0.13, vel=0.28)
    low_punch = fe_timpani(185.0, 72.0, 0.16, vel=0.30)
    body_horn = fe_brass(note_hz("G4"), 0.18, vel=0.20, bright=0.65)
    # Bright consonant FE crit flash accent
    flash_harp = fe_harp(note_hz("G5"), 0.22, vel=0.26)
    flash_bell = fe_bell(note_hz("C6"), 0.20, vel=0.28)
    buf = np.zeros(max(len(orig), int(0.48 * SR)), dtype=np.float32)
    mix_at(buf, orig, 0.0, gain=1.08)
    mix_at(buf, body_punch, 0.0, gain=1.0)
    mix_at(buf, low_punch, 0.0, gain=1.0)
    mix_at(buf, body_horn, 0.0, gain=1.0)
    mix_at(buf, flash_harp, 0.0, gain=1.0)
    mix_at(buf, flash_bell, 0.010, gain=1.0)
    buf = _punch_comp(buf, drive=2.0)
    return fe_directsound_bus(buf, peak_db=-4.8, ds_rate=18157, hp_hz=150.0, lp_hz=9400.0)


def gen_crit_axe() -> np.ndarray:
    orig = _orig_conditioned("crit_axe", max_dur=0.62, gate_tail_db=-30.0, fade_out=0.050)
    # Preserve crisp FE axe cleave bite without muffling down to 2600Hz
    orig_body = _decay_shape(lp_filter(orig, 8200.0, order=2), hold_sec=0.06, tau_sec=0.17, fade_out_sec=0.05)
    orig_bite = _decay_shape(orig, hold_sec=0.025, tau_sec=0.065, fade_out_sec=0.03)
    heavy = fe_timpani(165.0, 62.0, 0.22, vel=0.34)
    stab = fe_brass(note_hz("C4"), 0.24, vel=0.18, bright=0.62)
    flash = fe_bell(note_hz("G5"), 0.20, vel=0.24)
    buf = np.zeros(max(len(orig_body), int(0.60 * SR)), dtype=np.float32)
    mix_at(buf, orig_body, 0.0, gain=0.92)
    mix_at(buf, orig_bite, 0.0, gain=0.55)
    mix_at(buf, heavy, 0.0, gain=1.0)
    mix_at(buf, stab, 0.0, gain=1.0)
    mix_at(buf, flash, 0.008, gain=1.0)
    buf = _punch_comp(buf, drive=2.2)
    return fe_directsound_bus(buf, peak_db=-4.9, ds_rate=18157, hp_hz=145.0, lp_hz=9200.0)


def gen_crit_shield() -> np.ndarray:
    orig = _orig_conditioned("crit_shield", max_dur=0.50, gate_tail_db=-32.0, fade_out=0.055)
    orig = _decay_shape(orig, hold_sec=0.06, tau_sec=0.14, fade_out_sec=0.055)
    bash = fe_timpani(195.0, 76.0, 0.17, vel=0.46)
    # Clean heroic perfect fifth shimmer with smooth ~55ms tail taper
    ring_lo = fe_bell(note_hz("G5"), 0.34, vel=0.24)
    ring_hi = fe_bell(note_hz("D6"), 0.30, vel=0.18)
    buf = np.zeros(int(0.50 * SR), dtype=np.float32)
    mix_at(buf, orig, 0.0, gain=0.88)
    mix_at(buf, bash, 0.0, gain=1.0)
    mix_at(buf, ring_lo, 0.0, gain=1.0)
    mix_at(buf, ring_hi, 0.012, gain=1.0)
    buf = _punch_comp(buf, drive=1.9)
    fade_n = int(0.055 * SR)
    buf[-fade_n:] *= np.cos(np.linspace(0.0, np.pi * 0.5, fade_n, dtype=np.float32)) ** 2
    return fe_directsound_bus(buf, peak_db=-4.9, ds_rate=16384, hp_hz=125.0)


# ---------------------------------------------------------------------------
# Shield / Skill Charge Swells (Pure FE GBA Breath + Consonant Harmony, ZERO Motor Buzz)
# ---------------------------------------------------------------------------

def gen_charge_shield() -> np.ndarray:
    dur = 0.52
    n = int(round(dur * SR))
    swell = _swell_env(n, atk_frac=0.38, rel_frac=0.32)
    air_lo = fe_noise_band(dur, 320.0, 1200.0, env_arr=swell, rng=np.random.default_rng(106))
    air_hi = fe_noise_band(dur, 900.0, 2600.0, env_arr=swell, rng=np.random.default_rng(107))

    # Smooth consonant fifth/octave harmonic swell
    pad_c4 = fe_brass(note_hz("C4"), 0.44, vel=0.38, bright=0.35) * _swell_env(int(0.44 * SR), 0.35, 0.35)
    pad_g4 = fe_brass(note_hz("G4"), 0.44, vel=0.34, bright=0.40) * _swell_env(int(0.44 * SR), 0.35, 0.35)
    arp = fe_arp(fe_harp, ["C5", "G5", "C6"], step_sec=0.075, note_dur=0.30, vel=0.46)
    shimmer = fe_bell(note_hz("C6"), 0.28, vel=0.28)

    buf = np.zeros(n, dtype=np.float32)
    mix_at(buf, air_lo, 0.0, gain=0.48)
    mix_at(buf, air_hi, 0.0, gain=0.38)
    mix_at(buf, pad_c4, 0.04, gain=1.0)
    mix_at(buf, pad_g4, 0.04, gain=1.0)
    mix_at(buf, arp, 0.02, gain=1.0)
    mix_at(buf, shimmer, 0.17, gain=1.0)
    buf = _punch_comp(buf, drive=1.5)
    return fe_directsound_bus(buf, peak_db=-5.5, ds_rate=16384, lp_hz=5200.0)


def gen_charge_shield_crit() -> np.ndarray:
    dur = 0.80
    n = int(round(dur * SR))
    # Unified rising air/shimmer sweep blooming seamlessly into fifth/octave flash chime
    air_early = fe_noise_band(
        0.52,
        360.0,
        1500.0,
        env_arr=_swell_env(int(0.52 * SR), atk_frac=0.45, rel_frac=0.35),
        rng=np.random.default_rng(108),
    )
    air_sweep = fe_noise_band(
        0.58,
        900.0,
        3300.0,
        env_arr=_swell_env(int(0.58 * SR), atk_frac=0.55, rel_frac=0.32),
        rng=np.random.default_rng(109),
    )

    shimmer = fe_arp(fe_harp, ["C5", "E5", "G5", "C6", "E6"], step_sec=0.068, note_dur=0.42, vel=0.46)
    swell_c4 = fe_brass(note_hz("C4"), 0.56, vel=0.48, bright=0.42) * _swell_env(int(0.56 * SR), 0.35, 0.32)
    swell_g4 = fe_brass(note_hz("G4"), 0.56, vel=0.44, bright=0.48) * _swell_env(int(0.56 * SR), 0.35, 0.32)

    # Seamless integrated fifth/octave flash chime peaking inside the bloom
    flash_g5 = fe_bell(note_hz("G5"), 0.42, vel=0.32)
    flash_c6 = fe_bell(note_hz("C6"), 0.44, vel=0.38)
    flash_harp = fe_chord(fe_harp, ["C5", "G5", "C6"], dur=0.42, strum=0.012, vel=0.42)

    buf = np.zeros(n, dtype=np.float32)
    mix_at(buf, air_early, 0.00, gain=0.50)
    mix_at(buf, air_sweep, 0.08, gain=0.44)
    mix_at(buf, shimmer, 0.02, gain=1.0)
    mix_at(buf, swell_c4, 0.12, gain=1.0)
    mix_at(buf, swell_g4, 0.14, gain=1.0)
    mix_at(buf, flash_g5, 0.28, gain=1.0)
    mix_at(buf, flash_c6, 0.32, gain=1.0)
    mix_at(buf, flash_harp, 0.30, gain=1.0)
    buf = _punch_comp(buf, drive=1.7)
    return fe_directsound_bus(buf, peak_db=-5.0, ds_rate=16384, lp_hz=5400.0)


# ---------------------------------------------------------------------------
# Musical / Tactical Stingers
# ---------------------------------------------------------------------------

def gen_battle_start() -> np.ndarray:
    # Kept intact from Take 1 (9/10)
    buf = np.zeros(int(0.76 * SR), dtype=np.float32)
    whoosh = fe_noise_band(
        0.16,
        900.0,
        3600.0,
        env_arr=env_ad(0.16, atk=0.015, tau=0.042),
        rng=np.random.default_rng(201),
    )
    draw_shimmer = fe_bell(note_hz("C6"), 0.11, vel=0.14)
    mix_at(buf, whoosh, 0.0, gain=0.40)
    mix_at(buf, draw_shimmer, 0.005, gain=1.0)

    drum = fe_timpani(165.0, 74.0, 0.24, vel=0.82)
    horn_root = fe_brass(note_hz("C4"), 0.36, vel=0.52, bright=0.58)
    horn_fifth = fe_brass(note_hz("G4"), 0.38, vel=0.50, bright=0.62)
    mix_at(buf, drum, 0.055, gain=1.0)
    mix_at(buf, horn_root, 0.055, gain=1.0)
    mix_at(buf, horn_fifth, 0.055, gain=1.0)

    horn_top = fe_brass(note_hz("C5"), 0.48, vel=0.64, bright=0.70)
    harp_lift = fe_harp(note_hz("C5"), 0.36, vel=0.34)
    bell_top = fe_bell(note_hz("G5"), 0.32, vel=0.22)
    mix_at(buf, horn_top, 0.16, gain=1.0)
    mix_at(buf, harp_lift, 0.16, gain=1.0)
    mix_at(buf, bell_top, 0.16, gain=1.0)

    return fe_directsound_bus(buf, peak_db=-5.5, ds_rate=16384, lp_hz=5600.0)


def gen_enemy_appear() -> np.ndarray:
    buf = np.zeros(int(0.92 * SR), dtype=np.float32)
    # Tighter timpani triple-beat (less sub-100Hz mud, crisper authority)
    mix_at(buf, fe_timpani(145.0, 78.0, 0.18, vel=0.52), 0.00, gain=1.0)
    mix_at(buf, fe_timpani(155.0, 82.0, 0.20, vel=0.64), 0.13, gain=1.0)
    mix_at(buf, fe_timpani(175.0, 80.0, 0.36, vel=0.84), 0.27, gain=1.0)

    # Brighter warm GBA brass harmonics in 400-900Hz cutting with FE phase-banner authority
    pad_d3 = fe_brass(note_hz("D3"), 0.62, vel=0.48, bright=0.58)
    pad_a3 = fe_brass(note_hz("A3"), 0.60, vel=0.52, bright=0.62)
    pad_d4 = fe_brass(note_hz("D4"), 0.54, vel=0.54, bright=0.66)
    pad_a4 = fe_brass(note_hz("A4"), 0.48, vel=0.34, bright=0.58)
    pad_d3 *= _swell_env(len(pad_d3), atk_frac=0.22, rel_frac=0.28)
    pad_a3 *= _swell_env(len(pad_a3), atk_frac=0.22, rel_frac=0.28)
    pad_d4 *= _swell_env(len(pad_d4), atk_frac=0.24, rel_frac=0.30)
    pad_a4 *= _swell_env(len(pad_a4), atk_frac=0.24, rel_frac=0.30)

    mix_at(buf, pad_d3, 0.11, gain=1.0)
    mix_at(buf, pad_a3, 0.14, gain=1.0)
    mix_at(buf, pad_d4, 0.26, gain=1.0)
    mix_at(buf, pad_a4, 0.27, gain=1.0)
    mix_at(buf, fe_harp(note_hz("D4"), 0.42, vel=0.28), 0.27, gain=1.0)

    wind = fe_noise_band(
        0.50,
        360.0,
        1400.0,
        env_arr=_swell_env(int(0.50 * SR), atk_frac=0.32, rel_frac=0.35),
        rng=np.random.default_rng(202),
    )
    mix_at(buf, wind, 0.12, gain=0.18)

    return fe_directsound_bus(buf, peak_db=-5.6, ds_rate=15800, hp_hz=145.0, lp_hz=5200.0)


def gen_victory() -> np.ndarray:
    # Kept intact from Take 1 (9/10)
    buf = np.zeros(int(1.02 * SR), dtype=np.float32)
    pickup_notes = [("C5", 0.00), ("E5", 0.11), ("G5", 0.22)]
    for nt, t0 in pickup_notes:
        hz = note_hz(nt)
        mix_at(buf, fe_brass(hz, 0.14, vel=0.56, bright=0.65), t0, gain=1.0)
        mix_at(buf, fe_harp(hz, 0.22, vel=0.38), t0, gain=1.0)
    mix_at(buf, fe_timpani(150.0, 76.0, 0.14, vel=0.45), 0.00, gain=1.0)

    t_res = 0.34
    mix_at(buf, fe_timpani(168.0, 78.0, 0.28, vel=0.65), t_res, gain=1.0)
    mix_at(buf, fe_brass(note_hz("C4"), 0.62, vel=0.44, bright=0.52), t_res, gain=1.0)
    mix_at(buf, fe_brass(note_hz("G4"), 0.62, vel=0.44, bright=0.58), t_res, gain=1.0)
    mix_at(buf, fe_brass(note_hz("E5"), 0.62, vel=0.46, bright=0.62), t_res, gain=1.0)
    mix_at(buf, fe_brass(note_hz("C6"), 0.64, vel=0.72, bright=0.76), t_res, gain=1.0)
    mix_at(buf, fe_chord(fe_harp, ["C5", "E5", "G5", "C6"], dur=0.58, strum=0.016, vel=0.48), t_res, gain=1.0)
    mix_at(buf, fe_bell(note_hz("C6"), 0.56, vel=0.28), t_res, gain=1.0)

    return fe_directsound_bus(buf, peak_db=-6.0, ds_rate=16384, lp_hz=5600.0)


def gen_defeat() -> np.ndarray:
    buf = np.zeros(int(1.18 * SR), dtype=np.float32)
    # Solemn minor cadence (G4 -> Eb4 -> C4 -> G3) with clearer GBA harp/string upper warmth
    steps = [
        ("G4", "G5", 0.00, 0.24, 0.52, 0.56),
        ("Eb4", "Eb5", 0.21, 0.24, 0.50, 0.54),
        ("C4", "C5", 0.42, 0.24, 0.48, 0.52),
    ]
    mix_at(buf, fe_timpani(140.0, 72.0, 0.18, vel=0.38), 0.00, gain=1.0)
    for nt, nt_hi, t0, dur, b_vel, h_vel in steps:
        mix_at(buf, fe_brass(note_hz(nt), dur, vel=b_vel, bright=0.46), t0, gain=1.0)
        mix_at(buf, fe_harp(note_hz(nt), dur + 0.10, vel=h_vel), t0, gain=1.0)
        mix_at(buf, fe_harp(note_hz(nt_hi), dur + 0.12, vel=h_vel * 0.42), t0, gain=1.0)

    # Final G3 with soft timpani accent + warm GBA harp/string upper presence
    t_end = 0.63
    mix_at(buf, fe_timpani(145.0, 68.0, 0.34, vel=0.64), t_end, gain=1.0)
    mix_at(buf, fe_brass(note_hz("G3"), 0.52, vel=0.68, bright=0.38), t_end, gain=1.0)
    mix_at(buf, fe_brass(note_hz("D4"), 0.50, vel=0.34, bright=0.36), t_end, gain=1.0)
    mix_at(buf, fe_chord(fe_harp, ["G3", "D4", "G4"], dur=0.50, strum=0.014, vel=0.52), t_end, gain=1.0)

    return fe_directsound_bus(buf, peak_db=-6.0, ds_rate=15800, hp_hz=110.0, lp_hz=5200.0)


def gen_flare_launch() -> np.ndarray:
    orig = _orig_conditioned("flare_launch", max_dur=0.62, gate_tail_db=-30.0, fade_out=0.035)
    orig_clean = bp_filter(orig, 320.0, 7400.0, order=2)
    orig_clean = _norm_peak(orig_clean, 1.0)

    dur = 0.58
    flame_low = fe_noise_band(
        dur,
        360.0,
        1600.0,
        env_arr=env_ad(dur, atk=0.020, tau=0.20),
        rng=np.random.default_rng(203),
    )
    flame_mid = fe_noise_band(
        dur,
        1400.0,
        6200.0,
        env_arr=env_ad(dur, atk=0.025, tau=0.17),
        rng=np.random.default_rng(205),
    )
    pop = fe_timpani(240.0, 110.0, 0.12, vel=0.35)

    n = int(round(dur * SR))
    t = np.arange(n, dtype=np.float64) / float(SR)
    f_curve = 520.0 + 780.0 * ((t / dur) ** 1.25)
    phase = 2.0 * np.pi * np.cumsum(f_curve) / float(SR)
    chime_lift = np.sin(phase) * env_ad(dur, atk=0.04, tau=0.18)

    buf = np.zeros(max(len(orig_clean), n), dtype=np.float32)
    mix_at(buf, orig_clean, 0.0, gain=0.72)
    mix_at(buf, pop, 0.0, gain=1.0)
    mix_at(buf, flame_low, 0.0, gain=0.45)
    mix_at(buf, flame_mid, 0.01, gain=0.42)
    mix_at(buf, chime_lift.astype(np.float32), 0.02, gain=0.12)
    return fe_directsound_bus(buf, peak_db=-5.8, ds_rate=18157, lp_hz=9000.0)


def gen_flare_burst() -> np.ndarray:
    orig = _orig_conditioned("flare_burst", max_dur=0.46, gate_tail_db=-26.0, fade_out=0.045)
    orig_crisp = _decay_shape(lp_filter(orig, 7800.0, order=2), hold_sec=0.05, tau_sec=0.13, fade_out_sec=0.045)

    boom_low = fe_timpani(240.0, 92.0, 0.28, vel=0.58)
    fire_ball = fe_noise_band(
        0.44,
        320.0,
        2400.0,
        env_arr=env_ad(0.44, atk=0.003, tau=0.15),
        rng=np.random.default_rng(204),
    )
    flame_crackle = fe_noise_band(
        0.38,
        1600.0,
        7400.0,
        env_arr=env_ad(0.38, atk=0.004, tau=0.12),
        rng=np.random.default_rng(206),
    )

    buf = np.zeros(int(0.46 * SR), dtype=np.float32)
    mix_at(buf, boom_low, 0.0, gain=1.0)
    mix_at(buf, fire_ball, 0.002, gain=0.85)
    mix_at(buf, flame_crackle, 0.008, gain=0.82)
    mix_at(buf, orig_crisp, 0.0, gain=0.82)
    buf = _punch_comp(buf, drive=2.2)
    return fe_directsound_bus(buf, peak_db=-4.8, ds_rate=18157, hp_hz=150.0, lp_hz=9200.0)


GENERATORS = {
    "battle_start": gen_battle_start,
    "block": gen_block,
    "charge_shield": gen_charge_shield,
    "charge_shield_crit": gen_charge_shield_crit,
    "crit_axe": gen_crit_axe,
    "crit_shield": gen_crit_shield,
    "defeat": gen_defeat,
    "enemy_appear": gen_enemy_appear,
    "hit_axe": gen_hit_axe,
    "hit_crit": gen_hit_crit,
    "hit_enemy": gen_hit_enemy,
    "hit_shield": gen_hit_shield,
    "hit_slash": gen_hit_slash,
    "hurt": gen_hurt,
    "slash_swing": gen_slash_swing,
    "victory": gen_victory,
    "flare_burst": gen_flare_burst,
    "flare_launch": gen_flare_launch,
}


def generate_pack(take: int = 2) -> dict:
    base_dir = str(REPO_ROOT / "Captures" / "sfx_fe_seima_retakes" / f"take_{take}")
    clip_dir = os.path.join(base_dir, "combat")
    os.makedirs(clip_dir, exist_ok=True)

    checks: dict[str, dict] = {}
    for name in CLIP_NAMES:
        y = GENERATORS[name]()
        chk = audio_check(y, sr=SR)
        if not chk.get("ok"):
            raise RuntimeError(f"audio_check failed for {name}: {chk}")
        checks[name] = chk
        save_wav(os.path.join(clip_dir, f"{name}.wav"), y, sr=SR)

    reel_wav = os.path.join(base_dir, "combat_reel.wav")
    reel_txt = os.path.join(base_dir, "combat_reel.txt")
    reel_info = build_audition_reel(clip_dir, CLIP_NAMES, reel_wav, reel_txt, gap_sec=0.35, sr=SR)
    return {
        "take": take,
        "clip_dir": clip_dir,
        "reel_wav": reel_wav,
        "reel_txt": reel_txt,
        "clips_generated": len(CLIP_NAMES),
        "checks": checks,
        "reel_info": reel_info,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description="Generate FE Seima combat SFX pack.")
    parser.add_argument("--take", type=int, default=2, help="Take number (default: 2)")
    args = parser.parse_args()

    res = generate_pack(take=args.take)
    print(f"Generated {res['clips_generated']} clips -> {res['clip_dir']}")
    print(f"Audition reel: {res['reel_wav']} (total_dur={res['reel_info']['total_dur']}s)")
    print(f"Manifest: {res['reel_txt']}")


if __name__ == "__main__":
    main()
