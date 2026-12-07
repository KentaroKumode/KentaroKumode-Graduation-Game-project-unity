"""FE聖魔 (Fire Emblem: The Sacred Stones) GBA DirectSound SFX Pack: `world` (21 clips).

Take 2: Distinct GBA instrument voices, discrete sonar pings with matched RMS,
expressive pitch-glide swells for chase_riser/lost, heavier rock-rumble crumble,
earthy boot step, and balanced calm weather beds.
"""

from __future__ import annotations

import os
import sys
from pathlib import Path
from typing import Dict, List

import numpy as np

REPO_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(Path(__file__).resolve().parent))

from sfx_fe_seima_dsp import (
    SR,
    audio_check,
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
    fe_wood_pip,
    hp_filter,
    load_orig,
    lp_filter,
    mix,
    mix_at,
    note_hz,
    save_wav,
)

CLIP_NAMES: List[str] = [
    "alert",
    "caught",
    "chase_hit",
    "chase_riser",
    "crumble",
    "familiar",
    "floor_up",
    "lost",
    "lure_hit",
    "lure_set",
    "node_hover",
    "radar_1",
    "radar_2",
    "radar_3",
    "recon",
    "sink",
    "step",
    "wx_fog",
    "wx_hail",
    "wx_sand",
    "wx_snow",
]

DEFAULT_TAKE_DIR = str(REPO_ROOT / "Captures" / "sfx_fe_seima_retakes" / "take_2" / "world")
DEFAULT_REEL_WAV = str(REPO_ROOT / "Captures" / "sfx_fe_seima_retakes" / "take_2" / "world_reel.wav")
DEFAULT_REEL_TXT = str(REPO_ROOT / "Captures" / "sfx_fe_seima_retakes" / "take_2" / "world_reel.txt")


def _buf(dur: float) -> np.ndarray:
    return np.zeros(max(1, int(round(float(dur) * SR))), dtype=np.float32)


def _glide_voice(
    f0: float,
    f1: float,
    dur: float,
    harmonics: List[tuple],
    curve: float = 1.0,
    vib_hz: float = 0.0,
    vib_depth: float = 0.0,
    atk: float = 0.015,
    tau: float = 0.25,
    vel: float = 1.0,
) -> np.ndarray:
    """Smooth continuous pitch-glide voice with consonant integer harmonics."""
    n = max(1, int(round(float(dur) * SR)))
    t = np.arange(n, dtype=np.float64) / float(SR)
    u = np.clip(t / max(dur, 1e-4), 0.0, 1.0) ** float(curve)
    # Exponential frequency glide in log-pitch space for musical phrasing
    f_inst = float(f0) * ((float(f1) / max(float(f0), 1.0)) ** u)
    if vib_hz > 0.0 and vib_depth > 0.0:
        f_inst = f_inst * (1.0 + vib_depth * np.sin(2.0 * np.pi * vib_hz * t))
    phase = 2.0 * np.pi * np.cumsum(f_inst) / float(SR)

    sig = np.zeros(n, dtype=np.float64)
    for k, w in harmonics:
        if float(max(f0, f1)) * k < SR * 0.44:
            sig += float(w) * np.sin(float(k) * phase)

    env = env_ad(dur, atk=atk, tau=tau, sr=SR).astype(np.float64)
    sig *= env
    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * float(vel)
    return sig.astype(np.float32)


def _sonar_ping(freq: float, ping_dur: float, decay_tau: float, vel: float = 1.0) -> np.ndarray:
    """Crisp glassy GBA radar/sonar ping with sharp transient and clean decay gap."""
    n = max(1, int(round(float(ping_dur) * SR)))
    t = np.arange(n, dtype=np.float64) / float(SR)
    f = float(freq)

    # Pure glassy sine fundamental + quick octave sparkle + sharp 4ms sonar lock chirp
    body = np.sin(2.0 * np.pi * f * t) * np.exp(-t / float(decay_tau))
    if 2.0 * f < SR * 0.44:
        body += 0.32 * np.sin(2.0 * np.pi * (2.0 * f) * t) * np.exp(-t / (float(decay_tau) * 0.45))
    if 3.0 * f < SR * 0.44:
        body += 0.16 * np.sin(2.0 * np.pi * (3.0 * f) * t) * np.exp(-t / 0.010)
    # Sharp 2.5ms ping onset transient
    chirp_f = min(f * 2.5, 3600.0)
    body += 0.24 * np.sin(2.0 * np.pi * chirp_f * t) * np.exp(-t / 0.0028)

    env = env_ad(ping_dur, atk=0.001, tau=float(decay_tau) * 1.15, sr=SR).astype(np.float64)
    sig = body * env
    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * float(vel)
    return sig.astype(np.float32)


def gen_step() -> np.ndarray:
    """Earthy GBA map boot footstep (~115ms) with warm 300-900Hz boot/gravel crunch."""
    buf = _buf(0.118)
    thud = fe_timpani(175.0, 82.0, 0.082, vel=0.82)
    wood = fe_wood_pip(215.0, 0.048, vel=0.30)
    gravel_lo = fe_noise_band(
        0.095, 290.0, 960.0, env_ad(0.095, 0.004, 0.028), rng=np.random.default_rng(101)
    )
    gravel_hi = fe_noise_band(
        0.065, 720.0, 1850.0, env_ad(0.065, 0.003, 0.018), rng=np.random.default_rng(111)
    )
    mix_at(buf, thud, 0.0, gain=0.95)
    mix_at(buf, wood, 0.0, gain=0.70)
    mix_at(buf, gravel_lo, 0.003, gain=0.62)
    mix_at(buf, gravel_hi, 0.002, gain=0.28)
    return fe_directsound_bus(
        buf, peak_db=-10.0, ds_rate=15800, bits=8, hp_hz=110.0, lp_hz=3900.0, mid_warmth_db=2.0
    )


def gen_node_hover() -> np.ndarray:
    """Delicate feather-light FE map tile cursor wooden-marimba pip (-18dB). [9/10 intact]"""
    buf = _buf(0.068)
    pip = fe_wood_pip(note_hz("G5"), 0.055, vel=0.92)
    felt = fe_noise_band(
        0.012, 650.0, 1750.0, env_ad(0.012, 0.001, 0.003), rng=np.random.default_rng(102)
    )
    mix_at(buf, pip, 0.0, gain=1.0)
    mix_at(buf, felt, 0.0, gain=0.14)
    return fe_directsound_bus(
        buf, peak_db=-18.0, ds_rate=16384, bits=8, hp_hz=180.0, lp_hz=4600.0, mid_warmth_db=1.8
    )


def gen_floor_up() -> np.ndarray:
    """Sparkling 4-note celesta/bell arpeggio (C5-E5-G5-C6) distinct from brass/harp."""
    notes = ["C5", "E5", "G5", "C6"]
    buf = _buf(0.54)
    step = 0.062
    for idx, nt in enumerate(notes):
        hz = note_hz(nt)
        is_last = idx == len(notes) - 1
        ndur = 0.30 if is_last else 0.14
        bell = fe_bell(hz, ndur, vel=0.92 if is_last else 0.78)
        sparkle = fe_bell(hz * 2.0, ndur * 0.75, vel=0.22 if is_last else 0.14)
        mix_at(buf, bell, idx * step, gain=1.0)
        mix_at(buf, sparkle, idx * step, gain=1.0)
    return fe_directsound_bus(
        buf, peak_db=-8.0, ds_rate=16384, bits=8, hp_hz=150.0, lp_hz=6000.0, mid_warmth_db=1.4
    )


def gen_familiar() -> np.ndarray:
    """Warm, cozy plucked GBA harp/lute chord (G4-B4-D5-G5) + soft flute breath."""
    harp_chord = fe_chord(fe_harp, ["G4", "B4", "D5", "G5"], dur=0.36, strum=0.042, vel=0.92)
    # Soft warm sine-flute shimmer (no bright brass/bell partials)
    flute = _glide_voice(
        note_hz("D5"),
        note_hz("D5"),
        0.30,
        harmonics=[(1, 1.0), (2, 0.18)],
        vib_hz=5.2,
        vib_depth=0.004,
        atk=0.045,
        tau=0.14,
        vel=0.28,
    )
    buf = _buf(0.49)
    mix_at(buf, harp_chord, 0.0, gain=1.0)
    mix_at(buf, flute, 0.09, gain=1.0)
    return fe_directsound_bus(
        buf, peak_db=-9.5, ds_rate=16384, bits=8, hp_hz=140.0, lp_hz=3600.0, mid_warmth_db=2.4
    )


def gen_recon() -> np.ndarray:
    """Distinct up-down crystalline plucked tactical scouting contour (D5-A5-F#5-D5)."""
    notes = [("D5", 0.13, 0.78), ("A5", 0.13, 0.88), ("F#5", 0.13, 0.80), ("D5", 0.18, 0.72)]
    buf = _buf(0.39)
    step = 0.055
    for idx, (nt, ndur, vel) in enumerate(notes):
        hz = note_hz(nt)
        # Crisp harp-plucked scout ping + tiny wood tick
        mix_at(buf, fe_harp(hz, ndur, vel=vel), idx * step, gain=0.85)
        mix_at(buf, fe_wood_pip(hz, 0.032, vel=0.35 * vel), idx * step, gain=1.0)
    air = fe_noise_band(
        0.22, 520.0, 1750.0, env_ad(0.22, 0.015, 0.07), rng=np.random.default_rng(103)
    )
    mix_at(buf, air, 0.0, gain=0.14)
    return fe_directsound_bus(
        buf, peak_db=-9.5, ds_rate=16384, bits=8, hp_hz=150.0, lp_hz=5000.0, mid_warmth_db=1.8
    )


def gen_radar_1() -> np.ndarray:
    """Radar tier 1: 2 discrete glassy G4 sonar pings with clean silence gap & matched RMS."""
    buf = _buf(0.76)
    p = _sonar_ping(note_hz("G4"), ping_dur=0.22, decay_tau=0.062, vel=1.0)
    mix_at(buf, p, 0.0, gain=1.0)
    mix_at(buf, p, 0.50, gain=0.95)
    return fe_directsound_bus(
        buf, peak_db=-5.6, ds_rate=16384, bits=8, hp_hz=150.0, lp_hz=5200.0, mid_warmth_db=1.5
    )


def gen_radar_2() -> np.ndarray:
    """Radar tier 2: 3 discrete glassy C5 sonar pings with crisp silence gaps & matched RMS."""
    buf = _buf(0.80)
    p = _sonar_ping(note_hz("C5"), ping_dur=0.155, decay_tau=0.044, vel=1.0)
    for t_hit, g in [(0.0, 0.96), (0.31, 0.96), (0.62, 1.0)]:
        mix_at(buf, p, t_hit, gain=g)
    return fe_directsound_bus(
        buf, peak_db=-5.6, ds_rate=16384, bits=8, hp_hz=150.0, lp_hz=5400.0, mid_warmth_db=1.5
    )


def gen_radar_3() -> np.ndarray:
    """Radar tier 3: 4 discrete glassy E5 sonar pings with crisp separation & matched RMS."""
    buf = _buf(0.76)
    p = _sonar_ping(note_hz("E5"), ping_dur=0.112, decay_tau=0.032, vel=1.0)
    for t_hit, g in [(0.0, 0.94), (0.21, 0.94), (0.42, 0.96), (0.63, 1.0)]:
        mix_at(buf, p, t_hit, gain=g)
    return fe_directsound_bus(
        buf, peak_db=-5.8, ds_rate=16384, bits=8, hp_hz=155.0, lp_hz=5600.0, mid_warmth_db=1.5
    )


def gen_lure_set() -> np.ndarray:
    """Tactile wood/mechanical placement click + warm harp confirmation (~0.24s)."""
    buf = _buf(0.245)
    click = fe_wood_pip(note_hz("F#5"), 0.042, vel=0.78)
    latch = fe_timpani(320.0, 150.0, 0.052, vel=0.68)
    harp_lo = fe_harp(note_hz("A4"), 0.185, vel=0.78)
    harp_hi = fe_harp(note_hz("E5"), 0.165, vel=0.42)
    mix_at(buf, click, 0.0, gain=1.0)
    mix_at(buf, latch, 0.0, gain=0.85)
    mix_at(buf, harp_lo, 0.055, gain=1.0)
    mix_at(buf, harp_hi, 0.068, gain=1.0)
    return fe_directsound_bus(
        buf, peak_db=-8.5, ds_rate=16384, bits=8, hp_hz=135.0, lp_hz=4600.0, mid_warmth_db=2.2
    )


def gen_lure_hit() -> np.ndarray:
    """Unified ~0.24s chime-transient-into-warm-percussive-body lure trigger."""
    buf = _buf(0.245)
    body_drum = fe_timpani(420.0, 128.0, 0.175, vel=0.92)
    wood_snap = fe_wood_pip(note_hz("D5"), 0.095, vel=0.68)
    harp_ring = fe_harp(note_hz("G4"), 0.220, vel=0.58)
    pop_air = fe_noise_band(
        0.042, 520.0, 2100.0, env_ad(0.042, 0.001, 0.011), rng=np.random.default_rng(104)
    )
    mix_at(buf, body_drum, 0.0, gain=1.0)
    mix_at(buf, wood_snap, 0.0, gain=0.85)
    mix_at(buf, pop_air, 0.0, gain=0.42)
    mix_at(buf, harp_ring, 0.008, gain=0.95)
    return fe_directsound_bus(
        buf, peak_db=-7.5, ds_rate=16384, bits=8, hp_hz=135.0, lp_hz=4900.0, mid_warmth_db=2.0
    )


def gen_alert() -> np.ndarray:
    """Brisk, punchy staccato brass stinger with sharp double-attack '!' silhouette."""
    buf = _buf(0.285)
    # Sharp Attack 1 (staccato 60ms stab)
    b1 = fe_brass(note_hz("E5"), 0.064, vel=0.86, bright=0.85) * env_ad(0.064, 0.001, 0.024)
    t1 = fe_timpani(340.0, 175.0, 0.045, vel=0.45)
    mix_at(buf, b1, 0.0, gain=1.0)
    mix_at(buf, t1, 0.0, gain=0.65)
    # Sharp Attack 2 (punchier octave-fifth brass stab at 90ms)
    b2_root = fe_brass(note_hz("A5"), 0.185, vel=0.95, bright=0.88) * env_ad(0.185, 0.002, 0.065)
    b2_fifth = fe_brass(note_hz("E5"), 0.175, vel=0.58, bright=0.75) * env_ad(0.175, 0.002, 0.060)
    t2 = fe_timpani(390.0, 185.0, 0.055, vel=0.50)
    mix_at(buf, b2_root, 0.092, gain=1.0)
    mix_at(buf, b2_fifth, 0.092, gain=1.0)
    mix_at(buf, t2, 0.092, gain=0.65)
    return fe_directsound_bus(
        buf, peak_db=-6.5, ds_rate=16384, bits=8, hp_hz=150.0, lp_hz=5500.0, mid_warmth_db=2.0
    )


def gen_caught() -> np.ndarray:
    """Decisive two-stage articulation: sharp grab transient + punctuated brass fifth drop."""
    buf = _buf(0.355)
    # Stage 1: sharp grab snap at t=0.00
    grab_drum = fe_timpani(380.0, 145.0, 0.065, vel=0.76)
    grab_crack = fe_noise_band(
        0.042, 480.0, 2150.0, env_ad(0.042, 0.001, 0.011), rng=np.random.default_rng(112)
    )
    grab_horn = fe_brass(note_hz("A4"), 0.058, vel=0.64, bright=0.72) * env_ad(0.058, 0.002, 0.020)
    mix_at(buf, grab_drum, 0.0, gain=0.80)
    mix_at(buf, grab_crack, 0.0, gain=0.45)
    mix_at(buf, grab_horn, 0.0, gain=0.95)

    # Stage 2: tight punctuated low fifth brass lock-drop at t=0.085
    lock_drum = fe_timpani(150.0, 68.0, 0.22, vel=0.78)
    drop_root = _glide_voice(
        note_hz("D4"),
        note_hz("D3"),
        0.24,
        harmonics=[(1, 1.0), (2, 0.72), (3, 0.48), (4, 0.28), (5, 0.14)],
        curve=0.65,
        atk=0.005,
        tau=0.095,
        vel=0.95,
    )
    drop_fifth = _glide_voice(
        note_hz("A4"),
        note_hz("A3"),
        0.23,
        harmonics=[(1, 1.0), (2, 0.68), (3, 0.40), (4, 0.20)],
        curve=0.65,
        atk=0.005,
        tau=0.090,
        vel=0.68,
    )
    mix_at(buf, lock_drum, 0.085, gain=0.82)
    mix_at(buf, drop_root, 0.085, gain=1.0)
    mix_at(buf, drop_fifth, 0.085, gain=1.0)
    return fe_directsound_bus(
        buf, peak_db=-6.2, ds_rate=16384, bits=8, hp_hz=115.0, lp_hz=5000.0, mid_warmth_db=2.2
    )


def gen_chase_riser() -> np.ndarray:
    """Smooth continuous rising string-brass crescendo sweep (D4->D5), zero organ riff."""
    dur = 0.78
    buf = _buf(dur)
    # Smooth rising brass-string body D4 -> D5
    n = len(buf)
    t = np.arange(n, dtype=np.float64) / float(SR)
    cresc = (0.28 + 0.72 * (t / dur) ** 1.35) * np.exp(-np.maximum(0.0, t - 0.70) / 0.030)

    lead = _glide_voice(
        note_hz("D4"),
        note_hz("D5"),
        dur,
        harmonics=[(1, 1.0), (2, 0.68), (3, 0.42), (4, 0.24), (5, 0.12)],
        curve=1.25,
        atk=0.025,
        tau=1.2,
        vel=0.95,
    ) * cresc.astype(np.float32)

    fifth = _glide_voice(
        note_hz("A3"),
        note_hz("A4"),
        dur,
        harmonics=[(1, 1.0), (2, 0.55), (3, 0.28)],
        curve=1.25,
        atk=0.030,
        tau=1.2,
        vel=0.58,
    ) * cresc.astype(np.float32)

    # Subtle wind/bow crescendo rush + clean final crest accent
    rush_env = (0.15 + 0.85 * (t / dur) ** 1.6) * env_ad(dur, 0.02, 0.45).astype(np.float64)
    rush = fe_noise_band(
        dur, 380.0, 2100.0, env_arr=rush_env, rng=np.random.default_rng(113)
    )
    crest_tap = fe_timpani(240.0, 120.0, 0.08, vel=0.52)

    mix_at(buf, lead, 0.0, gain=1.0)
    mix_at(buf, fifth, 0.0, gain=0.90)
    mix_at(buf, rush, 0.0, gain=0.22)
    mix_at(buf, crest_tap, 0.69, gain=0.80)
    return fe_directsound_bus(
        buf, peak_db=-7.0, ds_rate=16384, bits=8, hp_hz=125.0, lp_hz=5200.0, mid_warmth_db=1.8
    )


def gen_chase_hit() -> np.ndarray:
    """Punchy dry GBA PCM slam. [9/10 intact]"""
    buf = _buf(0.36)
    drum = fe_timpani(190.0, 56.0, 0.25, vel=1.0)
    crack = fe_noise_band(
        0.085, 240.0, 1800.0, env_ad(0.085, 0.001, 0.020), rng=np.random.default_rng(105)
    )
    low_brass = fe_brass(note_hz("D3"), 0.22, vel=0.62, bright=0.45)
    thud = fe_wood_pip(145.0, 0.055, vel=0.45)
    mix_at(buf, drum, 0.0, gain=1.0)
    mix_at(buf, crack, 0.0, gain=0.64)
    mix_at(buf, thud, 0.0, gain=0.80)
    mix_at(buf, low_brass, 0.005, gain=0.85)
    return fe_directsound_bus(
        buf, peak_db=-6.5, ds_rate=15800, bits=8, hp_hz=110.0, lp_hz=4800.0, mid_warmth_db=2.4
    )


def gen_lost() -> np.ndarray:
    """Smooth downward pitch-glide sigh (G4->G3) with gentle warm flute-harp swell."""
    dur = 0.56
    buf = _buf(dur)
    sigh = _glide_voice(
        note_hz("G4"),
        note_hz("G3"),
        dur,
        harmonics=[(1, 1.0), (2, 0.34), (3, 0.12)],
        curve=0.90,
        vib_hz=4.5,
        vib_depth=0.005,
        atk=0.028,
        tau=0.20,
        vel=0.92,
    )
    harp_start = fe_harp(note_hz("G4"), 0.22, vel=0.48)
    harp_end = fe_harp(note_hz("D4"), 0.28, vel=0.42)
    mix_at(buf, sigh, 0.0, gain=1.0)
    mix_at(buf, harp_start, 0.0, gain=0.85)
    mix_at(buf, harp_end, 0.18, gain=0.75)
    return fe_directsound_bus(
        buf, peak_db=-9.5, ds_rate=16384, bits=8, hp_hz=130.0, lp_hz=4200.0, mid_warmth_db=2.2
    )


def gen_crumble() -> np.ndarray:
    """Heavy collapsing stone/earth rumble (80-180Hz rock thuds + gritty irregular debris)."""
    dur = 1.05
    buf = _buf(dur)
    rng = np.random.default_rng(114)

    # Irregular heavy 80-170Hz stone collapse impacts
    impacts = [
        (0.00, 155.0, 66.0, 0.28, 0.96),
        (0.11, 132.0, 58.0, 0.26, 0.84),
        (0.27, 168.0, 72.0, 0.24, 0.88),
        (0.41, 118.0, 54.0, 0.28, 0.78),
        (0.58, 140.0, 62.0, 0.24, 0.68),
        (0.74, 108.0, 50.0, 0.22, 0.54),
    ]
    for t_on, f0, f1, d_dur, vel in impacts:
        rock = fe_timpani(f0, f1, d_dur, vel=vel)
        # Gritty stone fracture noise burst per impact
        grit = fe_noise_band(
            0.16, 160.0, 1500.0, env_ad(0.16, 0.004, 0.055), rng=rng
        )
        mix_at(buf, rock, t_on, gain=0.88)
        mix_at(buf, grit, t_on, gain=0.72 * vel)

    # Continuous irregular earth-slide / rubble debris underbed to lift RMS cleanly
    n = len(buf)
    t = np.arange(n, dtype=np.float64) / float(SR)
    jagged = 0.55 + 0.45 * np.sin(2.0 * np.pi * 7.5 * t) * np.cos(2.0 * np.pi * 3.1 * t)
    rubble_env = jagged * env_ad(dur, 0.02, 0.46).astype(np.float64)
    low_rumble = fe_noise_band(dur, 100.0, 320.0, env_arr=rubble_env, rng=np.random.default_rng(115))
    mid_debris = fe_noise_band(dur, 480.0, 4800.0, env_arr=rubble_env, rng=np.random.default_rng(116))
    mix_at(buf, low_rumble, 0.0, gain=0.75)
    mix_at(buf, mid_debris, 0.0, gain=0.48)

    # Ground with conditioned original crumble texture (band-tamed to avoid 255Hz boxiness)
    orig = load_orig("crumble", target_sr=SR)
    tight = dry_tighten(orig, max_dur=0.98, trim_db=-44.0, fade_out=0.035, gate_tail_db=-24.0, sr=SR)
    pk = float(np.max(np.abs(tight)))
    if pk > 1e-8:
        tight = tight / pk * 0.48
    mix_at(buf, hp_filter(tight, 340.0, order=2, sr=SR), 0.0, gain=0.55)

    return fe_directsound_bus(
        buf, peak_db=-6.2, ds_rate=15800, bits=8, hp_hz=72.0, lp_hz=3600.0, mid_warmth_db=0.8
    )


def gen_sink() -> np.ndarray:
    """Gentle filtered water/sand submerge referencing original sink. [9/10 intact]"""
    orig = load_orig("sink", target_sr=SR)
    tight = dry_tighten(orig, max_dur=0.95, trim_db=-44.0, fade_out=0.045, gate_tail_db=-24.0, sr=SR)
    pk = float(np.max(np.abs(tight)))
    if pk > 1e-8:
        tight = tight / pk * 0.72
    settle_noise = fe_noise_band(
        0.72, 220.0, 1250.0, env_ad(0.72, 0.045, 0.22), rng=np.random.default_rng(106)
    )
    sub_drop = fe_timpani(125.0, 58.0, 0.34, vel=0.40)
    buf = _buf(max(len(tight) / float(SR), 0.90))
    mix_at(buf, tight, 0.0, gain=1.0)
    mix_at(buf, settle_noise, 0.02, gain=0.45)
    mix_at(buf, sub_drop, 0.0, gain=0.65)
    return fe_directsound_bus(
        buf, peak_db=-8.5, ds_rate=15800, bits=8, hp_hz=95.0, lp_hz=3600.0, mid_warmth_db=2.5
    )


def _wind_swell_env(dur: float, cycles: float = 2.0, depth: float = 0.14) -> np.ndarray:
    n = max(1, int(round(dur * SR)))
    t = np.arange(n, dtype=np.float64) / float(SR)
    return (1.0 - depth) + depth * (0.5 + 0.5 * np.sin(2.0 * np.pi * cycles * t / dur))


def gen_wx_fog() -> np.ndarray:
    """Calm 3.0s seamless loop: gentle warm low GBA map breeze. [9/10 intact]"""
    raw_dur = 3.35
    swell = _wind_swell_env(raw_dur, cycles=2.0, depth=0.14)
    low_breeze = fe_noise_band(raw_dur, 150.0, 680.0, env_arr=swell, rng=np.random.default_rng(201))
    mid_air = fe_noise_band(raw_dur, 420.0, 1150.0, env_arr=swell, rng=np.random.default_rng(202))
    raw = mix(low_breeze * 0.85, mid_air * 0.24)
    return fe_directsound_bus(
        raw,
        peak_db=-18.0,
        ds_rate=14200,
        bits=8,
        hp_hz=120.0,
        lp_hz=2600.0,
        mid_warmth_db=1.8,
        trim=False,
        loop_fade=0.35,
    )


def gen_wx_sand() -> np.ndarray:
    """Calm 3.0s seamless loop: soft steady mid-band desert wind. [9/10 intact]"""
    raw_dur = 3.35
    swell = _wind_swell_env(raw_dur, cycles=2.0, depth=0.16)
    mid_wind = fe_noise_band(raw_dur, 420.0, 2600.0, env_arr=swell, rng=np.random.default_rng(203))
    fine_sand = fe_noise_band(raw_dur, 2000.0, 6200.0, env_arr=swell, rng=np.random.default_rng(204))
    raw = mix(mid_wind * 0.84, fine_sand * 0.26)
    return fe_directsound_bus(
        raw,
        peak_db=-18.0,
        ds_rate=15000,
        bits=8,
        hp_hz=160.0,
        lp_hz=3600.0,
        mid_warmth_db=1.5,
        trim=False,
        loop_fade=0.35,
    )


def gen_wx_snow() -> np.ndarray:
    """Calm 3.0s seamless loop: calm, steady feathery winter hush (distinct from wx_sand)."""
    raw_dur = 3.35
    # Ultra-gentle steady modulation (depth=0.04) so it sounds like calm falling snow hush
    hush = _wind_swell_env(raw_dur, cycles=1.0, depth=0.04)
    soft_base = fe_noise_band(raw_dur, 240.0, 1100.0, env_arr=hush, rng=np.random.default_rng(205))
    feather_air = fe_noise_band(raw_dur, 2000.0, 6800.0, env_arr=hush, rng=np.random.default_rng(206))
    # Keep mid-band (750-1350Hz) recessed relative to wx_sand for an airy, hushed winter feel
    buf = mix(soft_base * 0.72, feather_air * 0.42)

    return fe_directsound_bus(
        buf,
        peak_db=-17.0,
        ds_rate=15800,
        bits=8,
        hp_hz=150.0,
        lp_hz=4100.0,
        mid_warmth_db=0.5,
        trim=False,
        loop_fade=0.35,
    )


def gen_wx_hail() -> np.ndarray:
    """Calm 3.0s seamless loop: cold wind underbed + dense crunchy icy sleet patters (~-30.5dB RMS)."""
    raw_dur = 3.35
    swell = _wind_swell_env(raw_dur, cycles=2.0, depth=0.10)
    cold_wind = fe_noise_band(raw_dur, 300.0, 1800.0, env_arr=swell, rng=np.random.default_rng(207))
    cold_air = fe_noise_band(raw_dur, 1800.0, 6400.0, env_arr=swell, rng=np.random.default_rng(217))
    buf = mix(cold_wind * 0.64, cold_air * 0.24)

    rng = np.random.default_rng(208)
    t_cur = 0.03
    while t_cur < raw_dur - 0.04:
        step = float(rng.uniform(0.032, 0.095))
        vel = float(rng.uniform(0.38, 0.78))
        f0 = float(rng.uniform(340.0, 620.0))
        pellet_thud = fe_timpani(f0, f0 * 0.50, 0.014, vel=0.30 * vel)
        ice_crunch = fe_noise_band(
            0.015,
            float(rng.uniform(900.0, 1500.0)),
            float(rng.uniform(2500.0, 3800.0)),
            env_ad(0.015, 0.001, 0.0040),
            rng=rng,
        )
        mix_at(buf, pellet_thud, t_cur, gain=0.55)
        mix_at(buf, ice_crunch, t_cur, gain=0.72 * vel)
        t_cur += step

    return fe_directsound_bus(
        buf,
        peak_db=-17.2,
        ds_rate=15800,
        bits=8,
        hp_hz=170.0,
        lp_hz=4400.0,
        mid_warmth_db=1.6,
        trim=False,
        loop_fade=0.35,
    )


GENERATORS: Dict[str, callable] = {
    "alert": gen_alert,
    "caught": gen_caught,
    "chase_hit": gen_chase_hit,
    "chase_riser": gen_chase_riser,
    "crumble": gen_crumble,
    "familiar": gen_familiar,
    "floor_up": gen_floor_up,
    "lost": gen_lost,
    "lure_hit": gen_lure_hit,
    "lure_set": gen_lure_set,
    "node_hover": gen_node_hover,
    "radar_1": gen_radar_1,
    "radar_2": gen_radar_2,
    "radar_3": gen_radar_3,
    "recon": gen_recon,
    "sink": gen_sink,
    "step": gen_step,
    "wx_fog": gen_wx_fog,
    "wx_hail": gen_wx_hail,
    "wx_sand": gen_wx_sand,
    "wx_snow": gen_wx_snow,
}


def generate_pack(
    out_dir: str = DEFAULT_TAKE_DIR,
    reel_wav: str = DEFAULT_REEL_WAV,
    reel_txt: str = DEFAULT_REEL_TXT,
) -> dict:
    os.makedirs(out_dir, exist_ok=True)
    checks: Dict[str, dict] = {}
    for name in CLIP_NAMES:
        y = GENERATORS[name]()
        wav_path = os.path.join(out_dir, f"{name}.wav")
        save_wav(wav_path, y, sr=SR)
        chk = audio_check(y, sr=SR)
        checks[name] = chk
        assert chk["ok"], f"audio_check failed for {name}: {chk}"
        if name.startswith("wx_"):
            assert chk["edge_diff"] < 1e-4, f"Loop edge_diff too large for {name}: {chk['edge_diff']}"

    reel_info = build_audition_reel(
        clip_dir=out_dir,
        clip_names=CLIP_NAMES,
        out_reel_wav=reel_wav,
        out_manifest_txt=reel_txt,
        gap_sec=0.35,
        sr=SR,
    )
    return {"checks": checks, "reel": reel_info}


if __name__ == "__main__":
    res = generate_pack()
    for name in CLIP_NAMES:
        c = res["checks"][name]
        print(
            f"{name:12s} dur={c['dur']:.3f}s peak={c['peak_db']:6.2f}dB "
            f"rms={c['rms_db']:6.2f}dB dc={c['dc_offset']:.6f} edge={c['edge_diff']:.6f}"
        )
    print(f"Reel written: {res['reel']['reel_wav']} ({res['reel']['total_dur']:.3f}s, {res['reel']['clip_count']} clips)")
