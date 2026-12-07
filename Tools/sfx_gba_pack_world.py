"""GBA Cartridge Sound Designer — Pack `world` (21 clips).

Exploration, Stealth/Chase, Radar, Map & Weather Loops in authentic AGB-001
cartridge style (Golden Sun, Metroid Fusion, Mother 3, Fire Emblem map).

Generates 21 mono 22050 Hz PCM_16 WAVs + timestamped audition reel & manifest.
"""

from __future__ import annotations

import argparse
import os
import sys
from pathlib import Path

import numpy as np

REPO_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(Path(__file__).resolve().parent))

from sfx_gba_hw import (
    SR,
    at,
    audio_check,
    bp_filter,
    build_audition_reel,
    exp_env,
    gba_master,
    gba_zoh_crush,
    hp_filter,
    lfsr_noise,
    lp_filter,
    mix,
    note_to_hz,
    pitch_table,
    pulse,
    pulse_seq,
    save_wav,
    step_env,
    sweep,
    wave4,
)

CLIP_NAMES: list[str] = [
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


def _stepped_lfo(dur: float, hz: float, lo: float, hi: float, tick_hz: float = 15.0, phase: float = 0.0) -> np.ndarray:
    """Quantized GBA-style stepped modulation curve at `tick_hz`."""
    n_ticks = max(2, int(round(dur * tick_hz)))
    t_ticks = np.arange(n_ticks, dtype=np.float64) / float(tick_hz)
    cycles = max(1.0, round(dur * hz))
    vals = 0.5 - 0.5 * np.cos(2.0 * np.pi * (cycles * (t_ticks / dur) + phase))
    scaled = lo + (hi - lo) * vals
    q = np.round((scaled - lo) / max(1e-9, hi - lo) * 15.0) / 15.0
    mapped = lo + (hi - lo) * q
    n = max(1, int(round(dur * SR)))
    idx = np.minimum((np.arange(n) * float(n_ticks) / float(n)).astype(int), n_ticks - 1)
    return mapped[idx]


def _zero_loop_edges(y: np.ndarray, ramp_n: int = 32) -> np.ndarray:
    """Taper the loop boundary softly to exact 0.0 so PCM_16 loop edge == 0.0000."""
    out = np.asarray(y, dtype=np.float64).copy()
    n = len(out)
    m = min(ramp_n, n // 4)
    if m >= 2:
        t_in = np.linspace(0.0, np.pi * 0.5, m, dtype=np.float64)
        out[:m] *= np.sin(t_in) ** 2
        out[-m:] *= np.sin(t_in[::-1]) ** 2
    out[0] = 0.0
    out[-1] = 0.0
    return out.astype(np.float32)


# ---------------------------------------------------------------------------
# 1. Exploration & Map Ticks
# ---------------------------------------------------------------------------

def gen_step() -> np.ndarray:
    """Snappy 44ms GBA handheld footstep (<1.5ms attack): 7-bit LFSR tick + 185->90Hz pulse tap."""
    dur = 0.044
    tick_dur = 0.014
    # Instant peak at frame 0 (step_env starts at 15)
    tick_env = step_env([15, 11, 5, 0], tick_hz=240.0)
    tick = lfsr_noise(9600.0, tick_dur, width7=True, env=tick_env, phase=13)
    tick = bp_filter(tick, 650.0, 4200.0, order=2)

    tap_env = step_env([15, 11, 7, 3, 1, 0], tick_hz=120.0)
    tap = pulse(sweep(185.0, 90.0, dur, exp=True), dur, duty=0.25, env=tap_env)
    body = wave4(sweep(195.0, 88.0, dur, exp=True), dur, shape="tri", env=tap_env) * 0.45

    raw = mix(tick * 0.90, tap * 0.65, body)
    # trim=False preserves the exact sample-0 fast attack (<1.5ms)
    return gba_master(raw, peak_db=-7.5, zoh_sr=13379, bits=8, hp_hz=180.0, lp_hz=5400.0, trim=False)


def gen_node_hover() -> np.ndarray:
    """Tiny delicate high Pulse blip (kept from Take 1 >=9)."""
    dur = 0.052
    pt = pitch_table(["G5", "D6", "D6", "D6", "D6"], tick_hz=120.0)
    env = step_env([13, 10, 5, 2, 1, 0], tick_hz=120.0)
    p = pulse(pt, dur, duty=0.25, env=env)
    sub = wave4(pt * 0.5, dur, shape="tri", env=env) * 0.35
    return gba_master(mix(p * 0.75, sub), peak_db=-10.0, zoh_sr=16384, bits=8, hp_hz=220.0, lp_hz=5600.0)


def gen_floor_up() -> np.ndarray:
    """Ascending GBA stairs/warp arpeggio (kept from Take 1 >=9)."""
    notes = ["D5", "F#5", "A5", "D6", "F#6", "A6"]
    step_sec = 0.068
    p_hi = pulse_seq(notes, step_sec=step_sec, duty=0.25, decay=0.95, slide=False)
    w_lo = pulse_seq(["D4", "F#4", "A4", "D5", "F#5", "A5"], step_sec=step_sec, duty=0.50, decay=1.05, slide=False)
    dur = len(p_hi) / float(SR)
    bell_freqs = pitch_table(["D5", "F#5", "A5", "D6", "F#6", "A6"], tick_hz=1.0 / step_sec)
    bell_env = exp_env(dur, atk=0.002, tau=0.22, hold=0.14, steps=16)
    bell = wave4(bell_freqs, dur, shape="bell", env=bell_env) * 0.45
    shimmer = lfsr_noise(
        sweep(5500.0, 17500.0, dur, exp=True),
        dur,
        width7=True,
        env=exp_env(dur, atk=0.04, tau=0.18, hold=0.08, steps=16),
    )
    shimmer = bp_filter(shimmer, 1800.0, 5400.0) * 0.14
    return gba_master(mix(p_hi * 0.72, w_lo * 0.38, bell, shimmer), peak_db=-6.5, zoh_sr=16384, bits=8)


def gen_recon() -> np.ndarray:
    """Tactical GBA scanner double-ping (kept from Take 1 >=9)."""
    total_dur = 0.36
    buf = np.zeros(int(round(total_dur * SR)), dtype=np.float32)

    p1_dur = 0.095
    pt1 = pitch_table(["F#5", "B5", "B5", "B5", "B5", "B5"], tick_hz=120.0)
    e1 = exp_env(p1_dur, atk=0.001, tau=0.036, steps=16)
    ping1 = mix(
        pulse(pt1, p1_dur, duty=0.125, env=e1) * 0.78,
        wave4(pt1 * 0.5, p1_dur, shape="hollow", env=e1) * 0.42,
        lfsr_noise(16000.0, 0.012, width7=True, env=exp_env(0.012, atk=0.0005, tau=0.004)) * 0.25,
    )
    at(buf, ping1, 0.0, gain=0.95)

    p2_dur = 0.21
    pt2 = pitch_table(["B5", "F#6", "F#6", "F#6", "F#6", "F#6", "F#6", "F#6"], tick_hz=120.0)
    e2 = exp_env(p2_dur, atk=0.001, tau=0.075, steps=16)
    ping2 = mix(
        pulse(pt2, p2_dur, duty=0.25, env=e2) * 0.72,
        wave4(note_to_hz("F#5"), p2_dur, shape="bell", env=e2) * 0.40,
    )
    at(buf, ping2, 0.125, gain=1.0)

    return gba_master(buf, peak_db=-6.5, zoh_sr=16384, bits=8, hp_hz=180.0, lp_hz=6200.0)


def gen_familiar() -> np.ndarray:
    """Warm mysterious GBA chime triad (kept from Take 1 >=9)."""
    dur = 0.68
    buf = np.zeros(int(round(dur * SR)), dtype=np.float32)
    voices = [
        ("F5", 0.000, 0.56, 0.20),
        ("A5", 0.075, 0.52, 0.19),
        ("C6", 0.150, 0.48, 0.18),
        ("E6", 0.225, 0.44, 0.17),
    ]
    for note, t0, ndur, tau in voices:
        hz = note_to_hz(note)
        env = exp_env(ndur, atk=0.004, tau=tau, hold=0.03, steps=16)
        w = wave4(hz, ndur, shape="bell", env=env) * 0.58
        h = wave4(hz * 0.5, ndur, shape="hollow", env=env) * 0.32
        p = pulse(hz, ndur, duty=0.50, env=exp_env(ndur, atk=0.003, tau=tau * 0.65, steps=16)) * 0.28
        at(buf, mix(w, h, p), t0, gain=0.85)
    return gba_master(buf, peak_db=-6.5, zoh_sr=16384, bits=8, hp_hz=160.0, lp_hz=5800.0)


# ---------------------------------------------------------------------------
# 2. Stealth, Alert & Chase Cues
# ---------------------------------------------------------------------------

def gen_alert() -> np.ndarray:
    """Sharp two-tone GBA '!' Pulse alarm (kept from Take 1 >=9)."""
    dur = 0.29
    pt = pitch_table(
        ["F#5", "B5", "B5", "B5", "E6", "E6", "E6", "E6", "E6", "E6", "E6", "E6", "E6", "E6", "E6", "E6", "E6"],
        tick_hz=60.0,
    )
    env = step_env([15, 15, 14, 12, 15, 15, 14, 12, 10, 8, 6, 4, 3, 2, 1, 0], tick_hz=60.0)
    p1 = pulse(pt, dur, duty=0.125, env=env) * 0.72
    p2 = pulse(pt * 0.5, dur, duty=0.25, env=env) * 0.45
    brass = wave4(pt * 0.5, dur, shape="brass", env=env) * 0.35
    bite = lfsr_noise(14000.0, 0.022, width7=True, env=exp_env(0.022, atk=0.0005, tau=0.007)) * 0.40
    return gba_master(mix(p1, p2, brass, bite), peak_db=-5.0, zoh_sr=16384, bits=8, hp_hz=180.0, lp_hz=6200.0)


def gen_caught() -> np.ndarray:
    """Sharp dissonant GBA pulse stinger + crisp 7-bit LFSR snap (no low-mid boom)."""
    dur = 0.42
    buf = np.zeros(int(round(dur * SR)), dtype=np.float32)

    # Crisp 7-bit LFSR snap at t=0
    snap = lfsr_noise(18500.0, 0.024, width7=True, env=exp_env(0.024, atk=0.0003, tau=0.007, steps=16), phase=5)
    snap = hp_filter(snap, 850.0)
    at(buf, snap, 0.0, gain=0.80)

    # Descending tritone + minor-2nd 12.5% / 25% pulse stab (2-hit stinger silhouette)
    pt1 = pitch_table(
        ["C#6", "C#6", "C#6", "G5", "G5", "F#5", "F5", "F#5", "F5", "E5", "Eb5", "D5"],
        tick_hz=36.0,
    )
    pt2 = pitch_table(
        ["G5", "G5", "G5", "C#5", "C#5", "C5", "B4", "C5", "B4", "Bb4", "A4", "Ab4"],
        tick_hz=36.0,
    )
    d_stinger = len(pt1) / float(SR)
    env = step_env([15, 14, 11, 15, 14, 13, 11, 9, 7, 5, 3, 1, 0], tick_hz=36.0)
    p_hi = pulse(pt1, d_stinger, duty=0.125, env=env) * 0.76
    p_lo = pulse(pt2, d_stinger, duty=0.25, env=env) * 0.62
    rasp = lfsr_noise(
        pitch_table([16000, 12000, 9000, 14000, 10000, 7500, 6200, 5000], tick_hz=24.0),
        0.33,
        width7=True,
        env=exp_env(0.33, atk=0.0005, tau=0.095, steps=16),
    )
    rasp = bp_filter(rasp, 900.0, 5200.0) * 0.42
    at(buf, mix(p_hi, p_lo, rasp), 0.0, gain=1.0)

    return gba_master(buf, peak_db=-5.0, zoh_sr=16384, bits=8, hp_hz=320.0, lp_hz=6400.0, trim=False)


def gen_chase_hit() -> np.ndarray:
    """Razor-sharp <1.5ms 12.5% pulse downward pitch-sweep (600->90Hz) + crunchy 7-bit LFSR burst."""
    dur = 0.24
    sweep_dur = 0.068
    p_hit = pulse(
        sweep(620.0, 88.0, sweep_dur, exp=True),
        sweep_dur,
        duty=0.125,
        env=exp_env(sweep_dur, atk=0.0002, tau=0.024, hold=0.004, steps=16),
    ) * 0.92
    p_bite = pulse(
        sweep(1120.0, 145.0, 0.036, exp=True),
        0.036,
        duty=0.25,
        env=exp_env(0.036, atk=0.0002, tau=0.012, steps=16),
    ) * 0.62

    # Instant <1.5ms 7-bit LFSR attack crack + crunchy short-period 7-bit LFSR burst
    crack = lfsr_noise(20000.0, 0.014, width7=True, env=exp_env(0.014, atk=0.0001, tau=0.004, steps=16), phase=3)
    crack = hp_filter(crack, 700.0) * 0.65

    burst7 = lfsr_noise(
        pitch_table([18000, 12000, 7500, 4800, 3200], tick_hz=45.0),
        0.13,
        width7=True,
        env=exp_env(0.13, atk=0.0003, tau=0.038, steps=16),
    )
    burst7 = bp_filter(burst7, 380.0, 4600.0) * 0.68

    crunch15 = lfsr_noise(
        sweep(14000.0, 3600.0, dur, exp=True),
        dur,
        width7=False,
        env=exp_env(dur, atk=0.0004, tau=0.055, steps=16),
        phase=31,
    )
    crunch15 = bp_filter(crunch15, 320.0, 3600.0) * 0.55

    raw = mix(p_hit, p_bite, crack, burst7, crunch15)
    return gba_master(raw, peak_db=-4.5, zoh_sr=11025, bits=7, hp_hz=240.0, lp_hz=6000.0, trim=False)


def gen_chase_riser() -> np.ndarray:
    """Hardware-frame-quantized rising 25% pulse arpeggio + stepped 7-bit LFSR clock-divider stepping."""
    # 48 frames at 60 Hz = 0.80s crisp escalating PSG riser
    arp_notes = [
        "C4", "Db4", "G4", "C4", "Db4", "G4",
        "D4", "Eb4", "A4", "D4", "Eb4", "A4",
        "E4", "F4", "B4", "E4", "F4", "B4",
        "F#4", "G4", "C#5", "F#4", "G4", "C#5",
        "A4", "Bb4", "E5", "A4", "Bb4", "E5",
        "C5", "Db5", "G5", "C5", "Db5", "G5",
        "Eb5", "E5", "Bb5", "Eb5", "E5", "Bb5",
        "G5", "Ab5", "D6", "G5", "B5", "E6",
    ]
    step_sec = 1.0 / 60.0  # 60 Hz frame-quantized!
    dur = len(arp_notes) * step_sec

    pt = pitch_table(arp_notes, tick_hz=60.0, slide=False)
    n = len(pt)
    t_norm = np.arange(n, dtype=np.float64) / float(n)
    # Stepped 4-bit rising envelope with 30Hz frame gating
    frame_idx = (np.arange(n) * 60.0 / float(SR)).astype(int)
    gate = np.where((frame_idx % 2) == 0, 1.0, 0.55)
    rise = np.round((0.35 + 0.65 * (t_norm ** 0.85)) * 15.0) / 15.0
    env = (rise * gate).astype(np.float32)

    p = pulse(pt, dur, duty=0.25, env=env) * 0.78
    w = wave4(pt * 0.5, dur, shape="saw", env=rise.astype(np.float32)) * 0.36

    # Stepped 7-bit LFSR clock-divider stepping (discrete register steps every 4 frames)
    clk_steps = [3400, 4200, 5200, 6400, 7800, 9400, 11200, 13400, 16000, 19000, 22400, 26000]
    clk_arr = pitch_table(clk_steps, tick_hz=len(clk_steps) / dur, slide=False)
    lfsr7 = lfsr_noise(clk_arr, dur, width7=True, env=(rise * gate * 0.45).astype(np.float32))
    lfsr7 = bp_filter(lfsr7, 600.0, 5200.0)

    return gba_master(mix(p, w, lfsr7), peak_db=-5.5, zoh_sr=13379, bits=8, hp_hz=220.0, lp_hz=6000.0, trim=False)


def gen_lost() -> np.ndarray:
    """Descending sighing Pulse/Wave retreat cadence (kept from Take 1 >=9)."""
    notes = ["E5", "D5", "B4", "G4", "E4"]
    step_sec = 0.105
    p = pulse_seq(notes, step_sec=step_sec, duty=0.50, decay=1.1, slide=True)
    dur = len(p) / float(SR)
    pt_w = pitch_table(notes, tick_hz=1.0 / step_sec, slide=True)
    w_env = exp_env(dur, atk=0.01, tau=0.26, hold=0.05, steps=16)
    w = wave4(pt_w * 0.5, dur, shape="hollow", env=w_env) * 0.52
    return gba_master(mix(p * 0.68, w), peak_db=-7.5, zoh_sr=16384, bits=8, hp_hz=150.0, lp_hz=5200.0)


# ---------------------------------------------------------------------------
# 3. Lure & Radar Pings
# ---------------------------------------------------------------------------

def gen_lure_set() -> np.ndarray:
    """Quick 18ms low-pulse 'place/drop' thump + rising confirm pip."""
    buf = np.zeros(int(round(0.24 * SR)), dtype=np.float32)

    # Physical 18ms 'place/drop' thump at t=0
    drop_dur = 0.022
    drop_env = exp_env(drop_dur, atk=0.0004, tau=0.008, steps=16)
    drop_p = pulse(sweep(250.0, 110.0, drop_dur, exp=True), drop_dur, duty=0.50, env=drop_env) * 0.78
    drop_w = wave4(sweep(240.0, 105.0, drop_dur, exp=True), drop_dur, shape="bass", env=drop_env) * 0.65
    drop_tick = lfsr_noise(8500.0, 0.010, width7=False, env=exp_env(0.010, atk=0.0003, tau=0.003)) * 0.38
    at(buf, mix(drop_p, drop_w, drop_tick), 0.0, gain=0.95)

    # Crisp rising confirm pip G5 -> D6
    chirp = pulse_seq(["G5", "D6"], step_sec=0.055, duty=0.25, decay=0.88)
    bell = wave4(note_to_hz("D6"), 0.13, shape="tri", env=exp_env(0.13, atk=0.002, tau=0.050, steps=16)) * 0.40
    at(buf, chirp, 0.042, gain=0.82)
    at(buf, bell, 0.097, gain=0.80)

    return gba_master(buf, peak_db=-6.5, zoh_sr=16384, bits=8, hp_hz=160.0, lp_hz=6000.0, trim=False)


def gen_lure_hit() -> np.ndarray:
    """Snappy <1.5ms latch/hook transient + distinct triggered-bait dual-pulse ping."""
    buf = np.zeros(int(round(0.30 * SR)), dtype=np.float32)

    # Snappy <1.5ms latch/hook snap (short 7-bit LFSR + 12.5% pulse snap)
    snap_dur = 0.018
    snap_l = lfsr_noise(21000.0, snap_dur, width7=True, env=exp_env(snap_dur, atk=0.0001, tau=0.005, steps=16))
    snap_l = hp_filter(snap_l, 1100.0) * 0.85
    snap_p = pulse(sweep(1380.0, 420.0, snap_dur, exp=True), snap_dur, duty=0.125, env=exp_env(snap_dur, atk=0.0001, tau=0.006, steps=16)) * 0.95
    at(buf, mix(snap_l, snap_p), 0.0, gain=1.05)

    # Distinct triggered-bait dual-pulse ping (quirky minor-6th drop + bounce: D5 -> Bb5 -> G5)
    p_a = pulse(note_to_hz("Bb5"), 0.068, duty=0.125, env=exp_env(0.068, atk=0.001, tau=0.025, steps=16)) * 0.58
    p_b = pulse(note_to_hz("D5"), 0.068, duty=0.50, env=exp_env(0.068, atk=0.001, tau=0.025, steps=16)) * 0.40
    at(buf, mix(p_a, p_b), 0.046, gain=0.82)

    p_c = pulse(note_to_hz("G5"), 0.14, duty=0.25, env=exp_env(0.14, atk=0.001, tau=0.052, steps=16)) * 0.58
    w_c = wave4(note_to_hz("G6"), 0.14, shape="bell", env=exp_env(0.14, atk=0.002, tau=0.048, steps=16)) * 0.36
    at(buf, mix(p_c, w_c), 0.118, gain=0.80)

    return gba_master(buf, peak_db=-6.0, zoh_sr=16384, bits=8, hp_hz=220.0, lp_hz=6200.0, trim=False)


def _gen_radar(base_note: str, second_hit: bool, urgent: bool) -> np.ndarray:
    """Classic GBA sonar ping with stepped harmonic tail (kept from Take 1 >=9)."""
    f0 = note_to_hz(base_note)
    buf = np.zeros(int(round(0.28 * SR)), dtype=np.float32)

    def _one_ping(freq: float, dur: float, tau: float) -> np.ndarray:
        e_p = exp_env(dur, atk=0.001, tau=tau, steps=16)
        e_w = exp_env(dur, atk=0.002, tau=tau * 1.45, steps=16)
        p = pulse(freq, dur, duty=0.125, env=e_p) * 0.72
        w_bell = wave4(freq, dur, shape="bell", env=e_w) * 0.52
        w_harm = wave4(freq * 1.5, dur, shape="tri", env=exp_env(dur, atk=0.004, tau=tau * 0.9, steps=16)) * 0.24
        return mix(p, w_bell, w_harm)

    if not second_hit:
        at(buf, _one_ping(f0, 0.25, 0.085), 0.0, gain=1.0)
    elif not urgent:
        at(buf, _one_ping(f0, 0.14, 0.045), 0.0, gain=0.88)
        at(buf, _one_ping(f0 * 1.25, 0.17, 0.065), 0.09, gain=0.95)
    else:
        at(buf, _one_ping(f0, 0.10, 0.032), 0.0, gain=0.90)
        at(buf, _one_ping(f0 * 1.189, 0.11, 0.036), 0.065, gain=0.95)
        at(buf, _one_ping(f0 * 1.498, 0.14, 0.052), 0.130, gain=1.0)

    return gba_master(buf, peak_db=-6.5, zoh_sr=16384, bits=8, hp_hz=200.0, lp_hz=6000.0)


def gen_radar_1() -> np.ndarray:
    return _gen_radar("F5", second_hit=False, urgent=False)


def gen_radar_2() -> np.ndarray:
    return _gen_radar("A5", second_hit=True, urgent=False)


def gen_radar_3() -> np.ndarray:
    return _gen_radar("D6", second_hit=True, urgent=True)


# ---------------------------------------------------------------------------
# 4. Environmental Hazards
# ---------------------------------------------------------------------------

def gen_crumble() -> np.ndarray:
    """4 staggered 25-38ms ZOH-crunched GBA LFSR burst clusters + descending 4-bit Wave/Pulse clatter drops (no sub-250Hz mud)."""
    dur = 0.44
    buf = np.zeros(int(round(dur * SR)), dtype=np.float32)

    clusters = [
        (0.000, 0.034, 14500.0, 4800.0, 560.0, 210.0, 1.00),
        (0.072, 0.036, 11800.0, 3800.0, 470.0, 175.0, 0.90),
        (0.165, 0.032, 9600.0, 3200.0, 390.0, 150.0, 0.80),
        (0.275, 0.038, 7800.0, 2600.0, 320.0, 125.0, 0.68),
    ]
    for t0, cdur, clk0, clk1, f0, f1, g in clusters:
        burst = lfsr_noise(
            sweep(clk0, clk1, cdur, exp=True),
            cdur,
            width7=False,
            env=exp_env(cdur, atk=0.0005, tau=cdur * 0.42, steps=16),
            phase=int(t0 * 1000) + 7,
        )
        burst = bp_filter(burst, 350.0, 4800.0)
        burst = gba_zoh_crush(burst, target_sr=8000, bits=7)

        w_drop = wave4(
            sweep(f0, f1, cdur, exp=True),
            cdur,
            shape="pluck",
            env=exp_env(cdur, atk=0.0005, tau=cdur * 0.38, steps=16),
        ) * 0.65
        p_drop = pulse(
            sweep(f0 * 1.15, f1 * 0.95, cdur, exp=True),
            cdur,
            duty=0.25,
            env=exp_env(cdur, atk=0.0005, tau=cdur * 0.32, steps=16),
        ) * 0.50

        at(buf, mix(burst * 0.85, w_drop, p_drop), t0, gain=g)

    return gba_master(buf, peak_db=-5.5, zoh_sr=10512, bits=7, hp_hz=260.0, lp_hz=5600.0, trim=False)


def gen_sink() -> np.ndarray:
    """Stepped 4-bit Wave/50% Pulse downward slide (280->70Hz) + 3 descending bubbling pulse-blips + ZOH LFSR fizz."""
    dur = 0.52
    buf = np.zeros(int(round(dur * SR)), dtype=np.float32)

    # Stepped 60Hz downward slide 280 -> 70 Hz with rich harmonic Wave ("saw") + 50% Pulse
    n_frames = 30
    slide_hz = 280.0 * ((70.0 / 280.0) ** np.linspace(0.0, 1.0, n_frames))
    pt_slide = pitch_table(slide_hz, tick_hz=60.0, slide=False)
    s_dur = len(pt_slide) / float(SR)
    s_env = exp_env(s_dur, atk=0.002, tau=0.22, hold=0.04, steps=16)

    w_slide = wave4(pt_slide, s_dur, shape="saw", env=s_env) * 0.52
    p_slide = pulse(pt_slide, s_dur, duty=0.50, env=s_env) * 0.44
    at(buf, mix(w_slide, p_slide), 0.0, gain=0.90)

    # 3 descending bubbling pulse-blips
    bubbles = [
        (0.025, 680.0, 980.0, 480.0, 0.105, 0.90),
        (0.155, 520.0, 760.0, 360.0, 0.110, 0.92),
        (0.295, 390.0, 570.0, 260.0, 0.125, 0.88),
    ]
    for t0, f_a, f_pk, f_b, bdur, g in bubbles:
        half = bdur * 0.42
        f_arr = np.concatenate([sweep(f_a, f_pk, half, exp=True), sweep(f_pk, f_b, bdur - half, exp=True)])
        b_env = exp_env(bdur, atk=0.002, tau=bdur * 0.42, hold=bdur * 0.10, steps=16)
        bp_blip = pulse(f_arr, bdur, duty=0.25, env=b_env) * 0.72
        bw_blip = wave4(f_arr, bdur, shape="tri", env=b_env) * 0.42
        at(buf, mix(bp_blip, bw_blip), t0, gain=g)

    # Light ZOH-crunched LFSR fizz strictly above 250Hz
    fizz = lfsr_noise(
        sweep(5200.0, 2200.0, dur, exp=True),
        dur,
        width7=False,
        env=exp_env(dur, atk=0.015, tau=0.20, steps=16),
    )
    fizz = bp_filter(fizz, 450.0, 3600.0)
    fizz = gba_zoh_crush(fizz, target_sr=8000, bits=7) * 0.34
    at(buf, fizz, 0.0, gain=1.0)

    return gba_master(buf, peak_db=-6.0, zoh_sr=13379, bits=8, hp_hz=240.0, lp_hz=5600.0, trim=False)


# ---------------------------------------------------------------------------
# 5. Seamless GBA Weather Loops (~3.0s, -18 dB, exact edge=0.0000)
# ---------------------------------------------------------------------------

def gen_wx_fog() -> np.ndarray:
    """~3.0s seamless GBA fog loop: 4-bit Wave eerie harmonic mist swells over coarse ZOH LFSR air current."""
    loop_fade = 0.35
    raw_dur = 3.0 + loop_fade
    lfo1 = _stepped_lfo(raw_dur, hz=0.60, lo=0.38, hi=1.00, tick_hz=12.0, phase=0.0)
    lfo2 = _stepped_lfo(raw_dur, hz=0.30, lo=0.30, hi=1.00, tick_hz=10.0, phase=0.25)

    # Coarse ZOH-reduced (~8kHz, 7-bit) LFSR air current
    mist = lfsr_noise(4800.0, raw_dur, width7=False, env=lfo1 * 0.72, phase=11)
    mist = bp_filter(mist, 320.0, 1450.0, order=2)
    mist = gba_zoh_crush(mist, target_sr=8000, bits=7)

    # Prominent eerie 4-bit Wave harmonic mist swells (D4/A4 <-> Eb4/Bb4 ghostly fifths)
    p_root = _stepped_lfo(raw_dur, hz=0.30, lo=note_to_hz("D4"), hi=note_to_hz("Eb4"), tick_hz=8.0, phase=0.0)
    p_fifth = _stepped_lfo(raw_dur, hz=0.30, lo=note_to_hz("A4"), hi=note_to_hz("Bb4"), tick_hz=8.0, phase=0.0)
    swell_a = wave4(p_root, raw_dur, shape="hollow", env=lfo2 * 0.42)
    swell_b = wave4(p_fifth, raw_dur, shape="organ", env=lfo1 * 0.24)
    swells = lp_filter(mix(swell_a, swell_b), 1400.0)

    out = gba_master(
        mix(mist * 0.78, swells),
        peak_db=-18.0,
        zoh_sr=10512,
        bits=8,
        hp_hz=220.0,
        lp_hz=3200.0,
        trim=False,
        loop_fade=loop_fade,
    )
    return _zero_loop_edges(out)


def gen_wx_sand() -> np.ndarray:
    """~3.0s seamless GBA sandstorm loop: 7-bit periodic LFSR buzz + coarse 6.5kHz ZOH S&H grain (RSE style)."""
    loop_fade = 0.35
    raw_dur = 3.0 + loop_fade
    gust_env = _stepped_lfo(raw_dur, hz=0.90, lo=0.35, hi=1.00, tick_hz=15.0, phase=0.1)
    # Discrete stepped clock dividers for 7-bit periodic LFSR
    clk_step = _stepped_lfo(raw_dur, hz=0.60, lo=3200.0, hi=7400.0, tick_hz=10.0, phase=0.0)

    buzz7 = lfsr_noise(clk_step, raw_dur, width7=True, env=gust_env * 0.75, phase=19)
    grit15 = lfsr_noise(clk_step * 1.4, raw_dur, width7=False, env=gust_env * 0.55, phase=29)
    combined_noise = bp_filter(mix(buzz7, grit15), 450.0, 2900.0, order=2)
    # Coarse 6.5 kHz 7-bit ZOH sample-and-hold gating (classic RSE sandstorm grain)
    sand_grain = gba_zoh_crush(combined_noise, target_sr=6500, bits=7)

    # Subtle stepped Wave4 saw desert howl
    wind_hz = _stepped_lfo(raw_dur, hz=0.60, lo=note_to_hz("A3"), hi=note_to_hz("D4"), tick_hz=8.0, phase=0.2)
    howl = wave4(wind_hz, raw_dur, shape="saw", env=gust_env * 0.24)
    howl = bp_filter(howl, 360.0, 1500.0, order=2)

    out = gba_master(
        mix(sand_grain, howl),
        peak_db=-18.0,
        zoh_sr=8000,
        bits=8,
        hp_hz=260.0,
        lp_hz=4000.0,
        trim=False,
        loop_fade=loop_fade,
    )
    return _zero_loop_edges(out)


def gen_wx_snow() -> np.ndarray:
    """~3.0s seamless GBA snowfall loop: ZOH-quantized 8-bit/11kHz LFSR grain + pure 12.5% pulse/Wave crystal pips."""
    loop_fade = 0.35
    raw_dur = 3.0 + loop_fade
    breeze_env = _stepped_lfo(raw_dur, hz=0.60, lo=0.40, hi=0.92, tick_hz=10.0, phase=0.0)

    # Explicitly ZOH-quantized LFSR grain bed (not smooth/hi-fi)
    air = lfsr_noise(9200.0, raw_dur, width7=False, env=breeze_env * 0.45, phase=53)
    air = bp_filter(air, 900.0, 3800.0, order=2)
    air = gba_zoh_crush(air, target_sr=9600, bits=7)

    # Pure 12.5% Pulse + Wave4 bell crystal pips
    buf = np.zeros(int(round(raw_dur * SR)), dtype=np.float32)
    rng = np.random.default_rng(107)
    notes = ["E6", "B5", "F#6", "A6", "D6"]
    t_cur = 0.10
    while t_cur < raw_dur - 0.14:
        hz = note_to_hz(str(rng.choice(notes)))
        pdur = 0.055
        env_p = exp_env(pdur, atk=0.001, tau=0.018, steps=16)
        pip_p = pulse(hz, pdur, duty=0.125, env=env_p) * 0.48
        pip_w = wave4(hz, pdur * 1.3, shape="bell", env=exp_env(pdur * 1.3, atk=0.002, tau=0.024, steps=16)) * 0.44
        at(buf, mix(pip_p, pip_w), t_cur, gain=float(rng.uniform(0.55, 0.88)))
        t_cur += float(rng.uniform(0.18, 0.34))

    out = gba_master(
        mix(air * 0.65, buf),
        peak_db=-18.0,
        zoh_sr=11025,
        bits=8,
        hp_hz=320.0,
        lp_hz=4800.0,
        trim=False,
        loop_fade=loop_fade,
    )
    return _zero_loop_edges(out)


def gen_wx_hail() -> np.ndarray:
    """~3.0s seamless GBA hail loop: sparse chiptune 12.5%/25% pulse ice-pings + 7-bit LFSR snaps over ZOH 8-bit bed."""
    loop_fade = 0.35
    raw_dur = 3.0 + loop_fade
    wind_env = _stepped_lfo(raw_dur, hz=0.90, lo=0.45, hi=1.00, tick_hz=12.0, phase=0.25)

    # ZOH-crushed 8-bit cold wind bed
    wind = lfsr_noise(8400.0, raw_dur, width7=False, env=wind_env * 0.36, phase=79)
    wind = bp_filter(wind, 550.0, 3200.0, order=2)
    wind = gba_zoh_crush(wind, target_sr=8000, bits=7)

    # Sparse, unmistakably chiptune 12.5%/25% pulse ice-pings (1400-2600Hz, 12-18ms staccato) + 7-bit LFSR snaps
    buf = np.zeros(int(round(raw_dur * SR)), dtype=np.float32)
    rng = np.random.default_rng(209)
    ice_freqs = [1480.0, 1661.0, 1865.0, 2093.0, 2349.0, 2550.0]
    t_cur = 0.06
    idx = 0
    while t_cur < raw_dur - 0.08:
        pdur = float(rng.uniform(0.012, 0.018))
        f_ice = float(rng.choice(ice_freqs))
        duty = 0.125 if (idx % 2 == 0) else 0.25
        ping = pulse(
            f_ice,
            pdur,
            duty=duty,
            env=exp_env(pdur, atk=0.0004, tau=pdur * 0.35, steps=16),
        ) * 0.72
        snap = lfsr_noise(
            float(rng.uniform(14000.0, 22000.0)),
            0.010,
            width7=True,
            env=exp_env(0.010, atk=0.0003, tau=0.003, steps=16),
        )
        snap = bp_filter(snap, 1300.0, 4200.0) * 0.42
        at(buf, mix(ping, snap), t_cur, gain=float(rng.uniform(0.58, 0.92)))
        idx += 1
        t_cur += float(rng.uniform(0.095, 0.200))

    out = gba_master(
        mix(wind * 0.72, buf),
        peak_db=-18.0,
        zoh_sr=8000,
        bits=8,
        hp_hz=280.0,
        lp_hz=4800.0,
        trim=False,
        loop_fade=loop_fade,
    )
    return _zero_loop_edges(out)


GENERATORS = {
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


def _quick_metrics(x: np.ndarray, sr: int = SR) -> tuple[float, float, float]:
    """Return (attack_ms, spectral_centroid_hz, loop_edge_max)."""
    arr = np.asarray(x, dtype=np.float64)
    pk = float(np.max(np.abs(arr))) + 1e-12
    idx_90 = np.where(np.abs(arr) >= 0.9 * pk)[0]
    att_ms = (float(idx_90[0]) / float(sr)) * 1000.0 if len(idx_90) else 0.0
    spec = np.abs(np.fft.rfft(arr))
    freqs = np.fft.rfftfreq(len(arr), d=1.0 / float(sr))
    cent = float(np.sum(freqs * spec) / (np.sum(spec) + 1e-12))
    edge = max(abs(float(arr[0])), abs(float(arr[-1])), abs(float(arr[0] - arr[-1])))
    return att_ms, cent, edge


def main() -> None:
    parser = argparse.ArgumentParser(description="Generate GBA world SFX pack.")
    parser.add_argument("--take", type=int, default=2, help="Retake number (default: 2)")
    args = parser.parse_args()

    base_dir = str(REPO_ROOT / "Captures" / "sfx_gba_retakes" / f"take_{args.take}")
    clip_dir = os.path.join(base_dir, "world")
    reel_wav = os.path.join(base_dir, "world_reel.wav")
    reel_txt = os.path.join(base_dir, "world_reel.txt")

    os.makedirs(clip_dir, exist_ok=True)

    failed = []
    for name in CLIP_NAMES:
        wav = GENERATORS[name]()
        chk = audio_check(wav, sr=SR)
        att_ms, cent, edge = _quick_metrics(wav, sr=SR)
        out_path = os.path.join(clip_dir, f"{name}.wav")
        save_wav(out_path, wav, sr=SR)
        status = "OK" if chk.get("ok") else f"FAIL({chk})"
        print(
            f"{name:14s} | dur={chk.get('dur', 0):.3f}s | pk={chk.get('peak_db', 0):6.2f}dB "
            f"| att={att_ms:5.2f}ms | cent={cent:6.1f}Hz | edge={edge:.4f} | {status}"
        )
        if not chk.get("ok"):
            failed.append((name, chk))

    reel_info = build_audition_reel(
        clip_dir=clip_dir,
        clip_names=CLIP_NAMES,
        out_reel_wav=reel_wav,
        out_manifest_txt=reel_txt,
        gap_sec=0.35,
        sr=SR,
    )
    print(f"\nBuilt audition reel: {reel_info['reel_wav']} ({reel_info['total_dur']}s, {reel_info['clip_count']} clips)")
    print(f"Manifest: {reel_info['manifest_txt']}")

    if failed:
        raise RuntimeError(f"Audio check failed for: {failed}")


if __name__ == "__main__":
    main()
