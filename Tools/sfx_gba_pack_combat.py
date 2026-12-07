"""GBA Combat Pack Sound Designer (`combat`, 18 clips - Take 2).

Pure Game Boy Advance RPG combat synthesis (Fire Emblem / Golden Sun / Tactics Ogre
GBA / Mega Man Battle Network) built on `Tools/sfx_gba_hw.py`:
- GB PSG Pulse (Ch1/Ch2), 4-bit Wave (Ch3), and 7/15-bit LFSR Noise (Ch4)
- Optional tiny 8-10.5 kHz / 7-bit zero-order-hold crushed transient grit (<= 18% blend)
- Tight tail management + Unified AGB-001 GBA Cartridge Master Bus (`gba_master`)
"""

from __future__ import annotations

import os
import sys
from pathlib import Path
from typing import Sequence, Union

import numpy as np

REPO_ROOT = Path(__file__).resolve().parents[1]
TOOLS_DIR = str(Path(__file__).resolve().parent)
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from sfx_gba_hw import (
    SR,
    at,
    audio_check,
    build_audition_reel,
    exp_env,
    gba_master,
    gba_zoh_crush,
    hp_filter,
    lfsr_noise,
    load_crushed_transient,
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

DEFAULT_OUT_DIR = str(REPO_ROOT / "Captures" / "sfx_gba_retakes" / "take_2" / "combat")
DEFAULT_REEL_WAV = str(REPO_ROOT / "Captures" / "sfx_gba_retakes" / "take_2" / "combat_reel.wav")
DEFAULT_REEL_TXT = str(REPO_ROOT / "Captures" / "sfx_gba_retakes" / "take_2" / "combat_reel.txt")


def _buf(dur: float) -> np.ndarray:
    return np.zeros(max(1, int(round(dur * SR))), dtype=np.float32)


def _tight_master(
    x: np.ndarray,
    peak_db: float = -5.0,
    zoh_sr: int | None = 16384,
    bits: int | None = 8,
    tail_db: float = -42.0,
    tail_ms: float = 10.0,
    fade_out_ms: float = 14.0,
) -> np.ndarray:
    """Trim leading/trailing dead air tightly before `gba_master` and apply clean fade-out."""
    arr = np.asarray(x, dtype=np.float64).ravel()
    pk = float(np.max(np.abs(arr))) if len(arr) else 0.0
    if pk > 1e-8:
        on = np.where(np.abs(arr) >= pk * (10.0 ** (-44.0 / 20.0)))[0]
        end = np.where(np.abs(arr) >= pk * (10.0 ** (tail_db / 20.0)))[0]
        s0 = max(0, int(on[0]) - int(0.001 * SR)) if len(on) else 0
        s1 = min(len(arr), int(end[-1]) + 1 + int((tail_ms / 1000.0) * SR)) if len(end) else len(arr)
        if s1 > s0:
            arr = arr[s0:s1]

    out = gba_master(arr, peak_db=peak_db, zoh_sr=zoh_sr, bits=bits, trim=False)
    fade_n = min(len(out), max(16, int(round((fade_out_ms / 1000.0) * SR))))
    out[-fade_n:] *= np.linspace(1.0, 0.0, fade_n, dtype=np.float32)
    return out


def _safe_crushed_transient(
    rel_path: str,
    dur: float,
    gain: float,
    target_sr: int = 10512,
    bits: int = 7,
    hp_hz: float = 240.0,
    lp_hz: float = 4000.0,
) -> np.ndarray:
    """Load an optional crushed transient grit layer capped strictly below 20%."""
    try:
        tr = load_crushed_transient(
            rel_path,
            dur=dur,
            target_sr=target_sr,
            bits=bits,
            hp_hz=hp_hz,
            lp_hz=lp_hz,
        )
        return tr * min(0.18, float(gain))
    except Exception:
        return np.zeros(1, dtype=np.float32)


def _svf_bandpass_sweep(x: np.ndarray, f0: float, f1: float, q: float = 2.0) -> np.ndarray:
    """Time-varying Chamberlin SVF bandpass sweep for clean whoosh trajectories."""
    arr = np.asarray(x, dtype=np.float64)
    n = len(arr)
    if n == 0:
        return np.zeros(0, dtype=np.float32)
    fc_arr = sweep(f0, f1, n / float(SR), exp=True)
    y_bp = np.zeros(n, dtype=np.float64)
    low = 0.0
    band = 0.0
    inv_q = 1.0 / max(0.6, float(q))
    for i in range(n):
        f = 2.0 * np.sin(np.pi * min(fc_arr[i], SR * 0.42) / float(SR))
        # 2x oversampled SVF step for stability at higher center frequencies
        for _ in range(2):
            f2 = f * 0.5
            high = arr[i] - low - inv_q * band
            band += f2 * high
            low += f2 * band
        y_bp[i] = band
    pk = float(np.max(np.abs(y_bp)))
    if pk > 1e-8:
        y_bp /= pk
    return y_bp.astype(np.float32)


def _render_phrase_pulse(
    items: Sequence[tuple[Union[str, float, None], float]],
    duty: float = 0.25,
    decay_ratio: float = 0.95,
    vibrato_last: bool = False,
    sag_last_cents: float = 0.0,
) -> np.ndarray:
    """Render a variable-duration note sequence on a GB Pulse channel."""
    total_dur = sum(d for _, d in items)
    buf = _buf(total_dur + 0.02)
    t_cur = 0.0
    for idx, (note, dur) in enumerate(items):
        if note is not None:
            f0 = note_to_hz(note)
            if f0 > 0.0:
                is_last = idx == len(items) - 1
                tau = max(0.015, dur * decay_ratio)
                env = exp_env(
                    dur,
                    atk=0.001,
                    tau=tau,
                    hold=dur * 0.30 if is_last else dur * 0.14,
                    steps=16,
                )
                rel = min(len(env), max(8, int(0.006 * SR)))
                env[-rel:] *= np.linspace(1.0, 0.0, rel, dtype=np.float32)
                if is_last and dur >= 0.18 and (vibrato_last or abs(sag_last_cents) > 0.1):
                    n = len(env)
                    t = np.arange(n, dtype=np.float64) / float(SR)
                    vib_gate = np.clip((t - 0.045) / 0.055, 0.0, 1.0)
                    vib_semi = 0.26 * vib_gate * np.sin(2.0 * np.pi * 6.5 * t) if vibrato_last else 0.0
                    sag_semi = (sag_last_cents / 100.0) * np.clip((t - 0.08) / max(0.05, dur - 0.08), 0.0, 1.0)
                    f_arr = f0 * (2.0 ** ((vib_semi + sag_semi) / 12.0))
                    seg = pulse(f_arr, dur, duty=duty, env=env)
                else:
                    seg = pulse(f0, dur, duty=duty, env=env)
                at(buf, seg, t_cur)
        t_cur += dur
    return buf


def _render_phrase_wave(
    items: Sequence[tuple[Union[str, float, None], float]],
    shape: str = "bass",
    decay_ratio: float = 1.08,
    sag_last_cents: float = 0.0,
) -> np.ndarray:
    """Render a variable-duration note sequence on the 4-bit Wave channel."""
    total_dur = sum(d for _, d in items)
    buf = _buf(total_dur + 0.02)
    t_cur = 0.0
    for idx, (note, dur) in enumerate(items):
        if note is not None:
            f0 = note_to_hz(note)
            if f0 > 0.0:
                is_last = idx == len(items) - 1
                tau = max(0.02, dur * decay_ratio)
                env = exp_env(
                    dur,
                    atk=0.002,
                    tau=tau,
                    hold=dur * 0.35 if is_last else dur * 0.18,
                    steps=16,
                )
                rel = min(len(env), max(8, int(0.008 * SR)))
                env[-rel:] *= np.linspace(1.0, 0.0, rel, dtype=np.float32)
                if is_last and dur >= 0.18 and abs(sag_last_cents) > 0.1:
                    n = len(env)
                    t = np.arange(n, dtype=np.float64) / float(SR)
                    sag_semi = (sag_last_cents / 100.0) * np.clip((t - 0.08) / max(0.05, dur - 0.08), 0.0, 1.0)
                    f_arr = f0 * (2.0 ** (sag_semi / 12.0))
                    seg = wave4(f_arr, dur, shape=shape, env=env)
                else:
                    seg = wave4(f0, dur, shape=shape, env=env)
                at(buf, seg, t_cur)
        t_cur += dur
    return buf


# ---------------------------------------------------------------------------
# Combat Weapon Swings & Impacts
# ---------------------------------------------------------------------------

def gen_slash_swing() -> np.ndarray:
    # Sweeping downward LFSR bandpass whoosh (~2800 -> 700 Hz) + faint 12.5% Pulse blade whip
    dur = 0.165
    n_raw = lfsr_noise(sweep(26000.0, 7200.0, dur), dur, width7=False)
    whoosh_bp = _svf_bandpass_sweep(n_raw, 2800.0, 680.0, q=1.8)
    env = exp_env(dur, atk=0.008, hold=0.022, tau=0.048, steps=16)
    whoosh = whoosh_bp * env * 0.90

    blade_p = pulse(
        sweep(1750.0, 440.0, 0.115),
        0.115,
        duty=0.125,
        env=exp_env(0.115, atk=0.005, tau=0.032, steps=16),
    ) * 0.28
    air_7 = lp_filter(
        lfsr_noise(sweep(21000.0, 6500.0, 0.13), 0.13, width7=True, env=exp_env(0.13, atk=0.006, tau=0.034)),
        3800.0,
    ) * 0.26

    raw = mix(whoosh, blade_p, air_7)
    return _tight_master(raw, peak_db=-5.0, tail_db=-44.0, tail_ms=14.0, fade_out_ms=16.0)


def gen_hit_slash() -> np.ndarray:
    # Razor-fast 30ms downward Pulse 12.5% zip (~2450 -> 880 Hz) + crisp blade slice
    p_zip = pulse(
        sweep(2450.0, 880.0, 0.032),
        0.032,
        duty=0.125,
        env=exp_env(0.032, atk=0.0005, hold=0.006, tau=0.011, steps=16),
    ) * 0.78
    p_slice = pulse(
        sweep(1850.0, 310.0, 0.085),
        0.085,
        duty=0.125,
        env=exp_env(0.085, atk=0.0005, tau=0.024, steps=16),
    ) * 0.56
    w_snap = wave4(sweep(560.0, 165.0, 0.075), 0.075, shape="saw", env=exp_env(0.075, atk=0.001, tau=0.022)) * 0.44

    n_metal = hp_filter(
        lfsr_noise(sweep(24000.0, 8200.0, 0.12), 0.12, width7=True, env=exp_env(0.12, atk=0.0005, tau=0.030)),
        1200.0,
    ) * 0.54
    n_air = hp_filter(
        lfsr_noise(sweep(28000.0, 7600.0, 0.14), 0.14, width7=False, env=exp_env(0.14, atk=0.0005, tau=0.036)),
        850.0,
    ) * 0.48
    grit = _safe_crushed_transient("hit_slash/hit_slash_A.wav", dur=0.08, gain=0.14)

    raw = mix(p_zip, p_slice, w_snap, n_metal, n_air, grit)
    return _tight_master(raw, peak_db=-5.0, tail_db=-42.0, tail_ms=8.0, fade_out_ms=14.0)


def gen_hit_axe() -> np.ndarray:
    # Extended ~130 Hz Wave/Pulse crunch sustain + heavy split noise, trimmed tight
    buf = _buf(0.26)
    w_bass = wave4(
        sweep(290.0, 108.0, 0.19),
        0.19,
        shape="bass",
        env=exp_env(0.19, atk=0.001, hold=0.032, tau=0.068, steps=16),
    )
    w_sub = wave4(
        sweep(155.0, 82.0, 0.18),
        0.18,
        shape="tri",
        env=exp_env(0.18, atk=0.001, hold=0.028, tau=0.064, steps=16),
    )
    p_heft = pulse(
        sweep(360.0, 122.0, 0.14),
        0.14,
        duty=0.50,
        env=exp_env(0.14, atk=0.001, hold=0.026, tau=0.048, steps=16),
    )

    n_main = lp_filter(
        lfsr_noise(sweep(15000.0, 2600.0, 0.21), 0.21, width7=False, env=exp_env(0.21, atk=0.001, hold=0.018, tau=0.062)),
        4400.0,
    )
    n_cleave = lp_filter(
        lfsr_noise(sweep(11500.0, 2500.0, 0.14), 0.14, width7=False, env=exp_env(0.14, atk=0.002, tau=0.044)),
        3600.0,
    )
    grit = _safe_crushed_transient("hit_axe/hit_axe_A.wav", dur=0.11, gain=0.15, hp_hz=180.0, lp_hz=3400.0)

    at(buf, w_bass, 0.0, 0.90)
    at(buf, w_sub, 0.0, 0.50)
    at(buf, p_heft, 0.0, 0.52)
    at(buf, n_main, 0.0, 0.72)
    at(buf, n_cleave, 0.030, 0.42)
    at(buf, grit, 0.0, 1.0)
    return _tight_master(buf, peak_db=-4.5, tail_db=-42.0, tail_ms=8.0, fade_out_ms=14.0)


def gen_hit_shield() -> np.ndarray:
    # Two metallic inharmonic Pulse/Wave partials (~580 + ~980 Hz) + low armored thud
    p_lo = pulse(sweep(585.0, 540.0, 0.17), 0.17, duty=0.50, env=exp_env(0.17, atk=0.001, tau=0.058)) * 0.54
    w_hi = wave4(sweep(985.0, 910.0, 0.17), 0.17, shape="bell", env=exp_env(0.17, atk=0.001, tau=0.056)) * 0.58
    p_shimmer = pulse(sweep(1390.0, 1270.0, 0.13), 0.13, duty=0.25, env=exp_env(0.13, atk=0.001, tau=0.040)) * 0.30
    w_thud = wave4(sweep(220.0, 88.0, 0.095), 0.095, shape="bass", env=exp_env(0.095, atk=0.001, tau=0.028)) * 0.68

    n_met = lfsr_noise(sweep(18000.0, 6800.0, 0.17), 0.17, width7=True, env=exp_env(0.17, atk=0.001, tau=0.046)) * 0.52
    n_snap = lfsr_noise(sweep(20000.0, 5200.0, 0.06), 0.06, width7=False, env=exp_env(0.06, atk=0.001, tau=0.016)) * 0.34
    grit = _safe_crushed_transient("hit_shield/hit_shield_A.wav", dur=0.09, gain=0.13)

    raw = mix(p_lo, w_hi, p_shimmer, w_thud, n_met, n_snap, grit)
    return _tight_master(raw, peak_db=-5.0, tail_db=-42.0, tail_ms=8.0, fade_out_ms=14.0)


def gen_block() -> np.ndarray:
    # Fast 18ms two-step metallic Pulse interval ping (~1180 Hz -> ~1760 Hz) over 7-bit LFSR
    buf = _buf(0.17)
    n_spark = lfsr_noise(
        sweep(24000.0, 11500.0, 0.068),
        0.068,
        width7=True,
        env=exp_env(0.068, atk=0.0005, tau=0.018, steps=16),
    )
    ping_1 = pulse(1180.0, 0.020, duty=0.125, env=exp_env(0.020, atk=0.0005, hold=0.008, tau=0.008))
    w_1 = wave4(1180.0, 0.020, shape="bell", env=exp_env(0.020, atk=0.0005, tau=0.010))

    ping_2 = pulse(1760.0, 0.135, duty=0.25, env=exp_env(0.135, atk=0.0005, hold=0.008, tau=0.034))
    ping_2_harm = pulse(2350.0, 0.095, duty=0.125, env=exp_env(0.095, atk=0.001, tau=0.024))
    w_2 = wave4(1760.0, 0.12, shape="bell", env=exp_env(0.12, atk=0.001, tau=0.032))

    at(buf, n_spark, 0.0, 0.56)
    at(buf, ping_1, 0.0, 0.62)
    at(buf, w_1, 0.0, 0.34)
    at(buf, ping_2, 0.018, 0.62)
    at(buf, ping_2_harm, 0.018, 0.28)
    at(buf, w_2, 0.018, 0.36)
    return _tight_master(buf, peak_db=-5.5, tail_db=-42.0, tail_ms=8.0, fade_out_ms=12.0)


def gen_hit_enemy() -> np.ndarray:
    # Fast ~450 -> 130 Hz Pulse 25% body punch underneath 15-bit LFSR crunch
    p_punch = pulse(
        sweep(455.0, 128.0, 0.125),
        0.125,
        duty=0.25,
        env=exp_env(0.125, atk=0.0005, hold=0.014, tau=0.040, steps=16),
    ) * 0.85
    w_body = wave4(
        sweep(340.0, 112.0, 0.135),
        0.135,
        shape="bass",
        env=exp_env(0.135, atk=0.001, hold=0.012, tau=0.044, steps=16),
    ) * 0.65
    n_hit = lfsr_noise(sweep(20000.0, 4000.0, 0.14), 0.14, width7=False, env=exp_env(0.14, atk=0.0005, tau=0.042)) * 0.58
    n_tick = lfsr_noise(15500.0, 0.040, width7=True, env=exp_env(0.040, atk=0.0005, tau=0.012)) * 0.32
    grit = _safe_crushed_transient("hit_enemy/hit_enemy_A.wav", dur=0.09, gain=0.14)

    raw = mix(p_punch, w_body, n_hit, n_tick, grit)
    return _tight_master(raw, peak_db=-5.0, tail_db=-42.0, tail_ms=8.0, fade_out_ms=12.0)


def gen_hurt() -> np.ndarray:
    # Sharp 15ms crunch transient + deepened stepped Pulse 25% pitch drop (~520 -> 140 Hz)
    stagger_env = step_env([15, 7, 14, 5, 12, 4, 9, 3, 6, 2, 3, 1], tick_hz=60.0)
    d_p = len(stagger_env) / float(SR)
    p_drop = pulse(sweep(535.0, 138.0, d_p), d_p, duty=0.25, env=stagger_env) * 0.78
    p_sub = pulse(sweep(268.0, 105.0, 0.15), 0.15, duty=0.50, env=exp_env(0.15, atk=0.001, tau=0.048)) * 0.38
    w_saw = wave4(sweep(260.0, 92.0, 0.20), 0.20, shape="saw", env=exp_env(0.20, atk=0.001, tau=0.062)) * 0.60

    n_snap = lfsr_noise(sweep(22000.0, 7000.0, 0.020), 0.020, width7=True, env=exp_env(0.020, atk=0.0005, tau=0.008)) * 0.65
    n_grit = lp_filter(
        lfsr_noise(sweep(12500.0, 3000.0, 0.16), 0.16, width7=False, env=exp_env(0.16, atk=0.0005, tau=0.045)),
        4400.0,
    ) * 0.50

    raw = mix(p_drop, p_sub, w_saw, n_snap, n_grit)
    return _tight_master(raw, peak_db=-5.0, tail_db=-42.0, tail_ms=8.0, fade_out_ms=12.0)


# ---------------------------------------------------------------------------
# Critical Hits (Distinct Silhouettes per Weapon Type!)
# ---------------------------------------------------------------------------

def gen_hit_crit() -> np.ndarray:
    # Razor/Flash Critical Strike: snappy double-strike flash + high sweeping Pulse burst + shimmering 7-bit LFSR
    buf = _buf(0.38)
    # Strike 1 (t=0.000): instant razor flash hit
    zip1 = pulse(sweep(2350.0, 680.0, 0.048), 0.048, duty=0.125, env=exp_env(0.048, atk=0.0005, tau=0.016))
    spark1 = lfsr_noise(sweep(28000.0, 9500.0, 0.055), 0.055, width7=True, env=exp_env(0.055, atk=0.0005, tau=0.018))
    at(buf, zip1, 0.0, 0.70)
    at(buf, spark1, 0.0, 0.62)

    # Strike 2 (t=0.044s): rapid 2-step critical flash -> razor sweeping Pulse burst + shimmering 7-bit tail
    flash2 = pulse_seq(["D6", "A6"], step_sec=0.012, duty=0.125, decay=1.3)
    at(buf, flash2, 0.040, 0.54)

    t2 = 0.062
    p_sweep1 = pulse(sweep(1650.0, 340.0, 0.19), 0.19, duty=0.25, env=exp_env(0.19, atk=0.0005, hold=0.018, tau=0.058))
    p_sweep2 = pulse(sweep(2400.0, 520.0, 0.14), 0.14, duty=0.125, env=exp_env(0.14, atk=0.0005, tau=0.044))
    w_mid = wave4(sweep(520.0, 185.0, 0.18), 0.18, shape="saw", env=exp_env(0.18, atk=0.001, tau=0.054))
    n_shim7 = lfsr_noise(sweep(26000.0, 6200.0, 0.27), 0.27, width7=True, env=exp_env(0.27, atk=0.0005, hold=0.022, tau=0.082))
    n_15 = hp_filter(
        lfsr_noise(sweep(30000.0, 5500.0, 0.22), 0.22, width7=False, env=exp_env(0.22, atk=0.0005, hold=0.018, tau=0.066)),
        480.0,
    )
    grit = _safe_crushed_transient("hit_crit_ring/hit_crit_ring_A.wav", dur=0.11, gain=0.15)

    at(buf, p_sweep1, t2, 0.72)
    at(buf, p_sweep2, t2, 0.44)
    at(buf, w_mid, t2, 0.56)
    at(buf, n_shim7, t2, 0.74)
    at(buf, n_15, t2, 0.62)
    at(buf, grit, t2, 1.0)
    return _tight_master(buf, peak_db=-3.5, tail_db=-42.0, tail_ms=10.0, fade_out_ms=16.0)


def gen_crit_axe() -> np.ndarray:
    # Immediate <2ms massive downward axe-cleave slam + deep ~90-140 Hz Wave/Pulse sub-body + heavy ZOH bite
    buf = _buf(0.42)
    w_bass = wave4(
        sweep(240.0, 74.0, 0.31),
        0.31,
        shape="bass",
        env=exp_env(0.31, atk=0.001, hold=0.042, tau=0.095, steps=16),
    )
    w_sub = wave4(
        sweep(140.0, 58.0, 0.29),
        0.29,
        shape="saw",
        env=exp_env(0.29, atk=0.001, hold=0.036, tau=0.088, steps=16),
    )
    p_heft = pulse(
        sweep(340.0, 92.0, 0.20),
        0.20,
        duty=0.50,
        env=exp_env(0.20, atk=0.001, hold=0.024, tau=0.062, steps=16),
    )

    n_cleave = lp_filter(
        lfsr_noise(sweep(17000.0, 1900.0, 0.34), 0.34, width7=False, env=exp_env(0.34, atk=0.001, hold=0.032, tau=0.105)),
        4600.0,
    )
    n_zoh_bite = gba_zoh_crush(
        lfsr_noise(sweep(13000.0, 2800.0, 0.16), 0.16, width7=True, env=exp_env(0.16, atk=0.001, hold=0.014, tau=0.048)),
        target_sr=8000,
        bits=7,
    )
    n_shatter = lfsr_noise(sweep(14500.0, 2600.0, 0.22), 0.22, width7=True, env=exp_env(0.22, atk=0.002, tau=0.068))
    grit = _safe_crushed_transient(
        "crit_axe_shatter/crit_axe_shatter_A.wav",
        dur=0.13,
        gain=0.17,
        target_sr=8000,
        bits=7,
        hp_hz=150.0,
        lp_hz=3200.0,
    )

    at(buf, w_bass, 0.0, 0.95)
    at(buf, w_sub, 0.0, 0.56)
    at(buf, p_heft, 0.0, 0.62)
    at(buf, n_cleave, 0.0, 0.84)
    at(buf, n_zoh_bite, 0.0, 0.54)
    at(buf, n_shatter, 0.048, 0.52)
    at(buf, grit, 0.0, 1.0)
    return _tight_master(buf, peak_db=-3.5, tail_db=-42.0, tail_ms=10.0, fade_out_ms=16.0)


def gen_crit_shield() -> np.ndarray:
    # Immediate <2ms dual-partial armored clang (~740 + ~1110 Hz) + heavy ~130->70 Hz bash thud
    buf = _buf(0.38)
    ring_env = step_env([15, 13, 14, 11, 12, 9, 10, 7, 8, 5, 6, 4, 3, 2, 1], tick_hz=60.0)
    d_ring = len(ring_env) / float(SR)

    p_lo = pulse(sweep(745.0, 695.0, d_ring), d_ring, duty=0.50, env=ring_env)
    p_hi = pulse(sweep(1115.0, 1045.0, d_ring), d_ring, duty=0.25, env=ring_env)
    w_bell = wave4(sweep(745.0, 665.0, 0.25), 0.25, shape="bell", env=exp_env(0.25, atk=0.001, hold=0.018, tau=0.082))

    # Heavy bash thud (~130 -> 70 Hz)
    w_bash = wave4(sweep(155.0, 70.0, 0.20), 0.20, shape="bass", env=exp_env(0.20, atk=0.001, hold=0.022, tau=0.062))
    p_bash = pulse(sweep(140.0, 72.0, 0.14), 0.14, duty=0.50, env=exp_env(0.14, atk=0.001, tau=0.044))

    n_7 = lfsr_noise(sweep(21000.0, 5400.0, 0.24), 0.24, width7=True, env=exp_env(0.24, atk=0.001, hold=0.020, tau=0.072))
    n_15 = lfsr_noise(sweep(17000.0, 3400.0, 0.17), 0.17, width7=False, env=exp_env(0.17, atk=0.001, hold=0.015, tau=0.052))
    grit = _safe_crushed_transient("hit_shield/hit_shield_B.wav", dur=0.10, gain=0.14)

    at(buf, p_lo, 0.0, 0.62)
    at(buf, p_hi, 0.0, 0.54)
    at(buf, w_bell, 0.0, 0.56)
    at(buf, w_bash, 0.0, 0.85)
    at(buf, p_bash, 0.0, 0.45)
    at(buf, n_7, 0.0, 0.64)
    at(buf, n_15, 0.0, 0.52)
    at(buf, grit, 0.0, 1.0)
    return _tight_master(buf, peak_db=-3.5, tail_db=-42.0, tail_ms=10.0, fade_out_ms=16.0)


# ---------------------------------------------------------------------------
# Shield Charge Power-Ups (Distinct Grounded vs Supercharged Octave)
# ---------------------------------------------------------------------------

def gen_charge_shield() -> np.ndarray:
    # Warm low-mid brace body -> grounded fifth/octave lock-in (~523 / 784 Hz)
    buf = _buf(0.48)
    w_rise = wave4(
        sweep(185.0, 523.25, 0.40),
        0.40,
        shape="brass",
        env=exp_env(0.40, atk=0.020, hold=0.16, tau=0.12),
    )
    arp_warm = pulse_seq(["C4", "E4", "G4", "C5", "E5"], step_sec=0.052, duty=0.50, decay=1.2)

    lock_c5 = pulse(note_to_hz("C5"), 0.19, duty=0.50, env=exp_env(0.19, atk=0.002, hold=0.05, tau=0.068))
    lock_g5 = pulse(note_to_hz("G5"), 0.19, duty=0.25, env=exp_env(0.19, atk=0.002, hold=0.05, tau=0.064))
    lock_c4 = wave4(note_to_hz("C4"), 0.20, shape="organ", env=exp_env(0.20, atk=0.002, hold=0.06, tau=0.072))
    hum = lfsr_noise(sweep(4200.0, 11000.0, 0.36), 0.36, width7=True, env=exp_env(0.36, atk=0.04, hold=0.12, tau=0.10))

    at(buf, w_rise, 0.0, 0.68)
    at(buf, arp_warm, 0.0, 0.58)
    at(buf, lock_c5, 0.25, 0.58)
    at(buf, lock_g5, 0.25, 0.46)
    at(buf, lock_c4, 0.25, 0.52)
    at(buf, hum, 0.0, 0.18)
    return _tight_master(buf, peak_db=-5.5, tail_db=-42.0, tail_ms=10.0, fade_out_ms=18.0)


def gen_charge_shield_crit() -> np.ndarray:
    # Supercharged octave higher (~1046-1568 Hz) with duty stepping (50% -> 25% -> 12.5%) + 7-bit sparkle lock-in
    buf = _buf(0.60)
    w_climb = wave4(
        sweep(330.0, 1046.5, 0.48),
        0.48,
        shape="bell",
        env=exp_env(0.48, atk=0.02, hold=0.22, tau=0.14),
    )

    # Duty-cycle stepped ascending arpeggio: 50% -> 25% -> 12.5%
    s1 = pulse_seq(["C5", "E5", "G5"], step_sec=0.042, duty=0.50, decay=1.2)
    s2 = pulse_seq(["C6", "E6", "G6"], step_sec=0.042, duty=0.25, decay=1.3)
    s3 = pulse_seq(["C6", "G6", "C7"], step_sec=0.036, duty=0.125, decay=1.35)

    shimmer_env = step_env([15, 9, 15, 8, 14, 8, 12, 6, 10, 5, 7, 3, 4, 2, 1], tick_hz=60.0)
    d_shim = len(shimmer_env) / float(SR)
    lock_hi = pulse(note_to_hz("G6"), d_shim, duty=0.125, env=shimmer_env)
    lock_mid = pulse(note_to_hz("C6"), d_shim, duty=0.25, env=shimmer_env)
    lock_oct = pulse(note_to_hz("E6"), d_shim, duty=0.125, env=shimmer_env)

    sparkle = lfsr_noise(
        sweep(14000.0, 26000.0, 0.18),
        0.18,
        width7=True,
        env=exp_env(0.18, atk=0.001, hold=0.02, tau=0.058),
    )

    at(buf, w_climb, 0.0, 0.52)
    at(buf, s1, 0.0, 0.48)
    at(buf, s2, 0.126, 0.56)
    at(buf, s3, 0.252, 0.54)
    at(buf, lock_hi, 0.34, 0.52)
    at(buf, lock_mid, 0.34, 0.46)
    at(buf, lock_oct, 0.34, 0.34)
    at(buf, sparkle, 0.335, 0.42)
    return _tight_master(buf, peak_db=-4.5, tail_db=-42.0, tail_ms=10.0, fade_out_ms=18.0)


# ---------------------------------------------------------------------------
# Battle Stingers & Fanfares
# ---------------------------------------------------------------------------

def gen_battle_start() -> np.ndarray:
    # Crisp <2ms frame-0 attack + encounter arpeggio + 6-7Hz vibrato & fifth/octave shimmer on sustained chord
    buf = _buf(0.74)
    # Frame-0 snap (reaches >50% of clip peak within 2ms)
    snap_p = pulse(note_to_hz("E5"), 0.055, duty=0.25, env=exp_env(0.055, atk=0.0005, hold=0.015, tau=0.018))
    snap_n = lfsr_noise(sweep(22000.0, 9000.0, 0.06), 0.06, width7=True, env=exp_env(0.06, atk=0.0005, tau=0.018))
    whoosh = lfsr_noise(sweep(7500.0, 26000.0, 0.19), 0.19, width7=False, env=exp_env(0.19, atk=0.002, hold=0.06, tau=0.05))
    trill = pulse_seq(["E5", "G5", "B5", "E6"], step_sec=0.034, duty=0.125, decay=1.2)

    at(buf, snap_p, 0.0, 0.90)
    at(buf, snap_n, 0.0, 0.72)
    at(buf, whoosh, 0.008, 0.52)
    at(buf, trill, 0.028, 0.44)

    # Dual-Pulse + Wave stinger with vibrato & fifth/octave shimmer on final chord
    t_st = 0.16
    lead = _render_phrase_pulse(
        [("E5", 0.062), ("G5", 0.062), ("A5", 0.062), ("B5", 0.072), ("E6", 0.28)],
        duty=0.25,
        decay_ratio=1.18,
        vibrato_last=True,
    )
    harm = _render_phrase_pulse(
        [("B4", 0.062), ("E5", 0.062), ("F#5", 0.062), ("G5", 0.072), ("B5", 0.28)],
        duty=0.50,
        decay_ratio=1.15,
        vibrato_last=True,
    )
    bass = _render_phrase_wave(
        [("E3", 0.062), ("G3", 0.062), ("A3", 0.062), ("B3", 0.072), ("E4", 0.28)],
        shape="brass",
        decay_ratio=1.22,
    )
    oct_shimmer = wave4(
        note_to_hz("E5"),
        0.28,
        shape="bell",
        env=exp_env(0.28, atk=0.005, hold=0.09, tau=0.095),
    )
    crash = lfsr_noise(sweep(23000.0, 5600.0, 0.20), 0.20, width7=True, env=exp_env(0.20, atk=0.001, tau=0.060))

    at(buf, lead, t_st, 0.58)
    at(buf, harm, t_st, 0.44)
    at(buf, bass, t_st, 0.54)
    at(buf, oct_shimmer, t_st + 0.258, 0.34)
    at(buf, crash, t_st + 0.258, 0.34)
    return _tight_master(buf, peak_db=-4.5, tail_db=-42.0, tail_ms=12.0, fade_out_ms=24.0)


def gen_enemy_appear() -> np.ndarray:
    # Snap start with <3ms 7-bit LFSR flicker burst + rising sweep -> firm Pulse/Wave lock-in thump
    buf = _buf(0.35)
    flicker = lfsr_noise(
        sweep(20000.0, 8500.0, 0.045),
        0.045,
        width7=True,
        env=exp_env(0.045, atk=0.0005, hold=0.008, tau=0.015),
    )
    entry_p = pulse(sweep(320.0, 180.0, 0.040), 0.040, duty=0.25, env=exp_env(0.040, atk=0.0005, tau=0.014))

    w_hol = wave4(sweep(130.0, 520.0, 0.21), 0.21, shape="hollow", env=exp_env(0.21, atk=0.004, hold=0.07, tau=0.07))
    w_saw = wave4(sweep(195.0, 740.0, 0.19), 0.19, shape="saw", env=exp_env(0.19, atk=0.004, tau=0.065))
    n_mat = lfsr_noise(sweep(5200.0, 17000.0, 0.19), 0.19, width7=True, env=exp_env(0.19, atk=0.006, hold=0.05, tau=0.06))

    # Firm Pulse/Wave lock-in thump at t=0.185s
    t_lk = 0.185
    lock_w = wave4(sweep(340.0, 145.0, 0.13), 0.13, shape="bass", env=exp_env(0.13, atk=0.001, hold=0.025, tau=0.045))
    lock_p1 = pulse(note_to_hz("D5"), 0.042, duty=0.25, env=exp_env(0.042, atk=0.001, tau=0.018))
    lock_p2 = pulse(note_to_hz("A5"), 0.11, duty=0.25, env=exp_env(0.11, atk=0.001, hold=0.022, tau=0.040))
    lock_p3 = pulse(note_to_hz("A4"), 0.11, duty=0.50, env=exp_env(0.11, atk=0.001, hold=0.022, tau=0.040))

    at(buf, flicker, 0.0, 0.62)
    at(buf, entry_p, 0.0, 0.50)
    at(buf, w_hol, 0.012, 0.66)
    at(buf, w_saw, 0.012, 0.36)
    at(buf, n_mat, 0.010, 0.36)
    at(buf, lock_w, t_lk, 0.72)
    at(buf, lock_p1, t_lk, 0.52)
    at(buf, lock_p2, t_lk + 0.036, 0.54)
    at(buf, lock_p3, t_lk + 0.036, 0.42)
    return _tight_master(buf, peak_db=-5.0, tail_db=-42.0, tail_ms=10.0, fade_out_ms=14.0)


def gen_victory() -> np.ndarray:
    # Bright 5-note GBA fanfare with 6-7Hz vibrato, fifth/octave Wave shimmer, and smooth ~40ms release
    lead_notes = [("G4", 0.09), ("C5", 0.09), ("E5", 0.09), ("G5", 0.11), ("C6", 0.58)]
    harm_notes = [("E4", 0.09), ("G4", 0.09), ("C5", 0.09), ("E5", 0.11), ("G5", 0.58)]
    bass_notes = [("C3", 0.09), ("C3", 0.09), ("C3", 0.09), ("G3", 0.11), ("C4", 0.58)]

    ch1 = _render_phrase_pulse(lead_notes, duty=0.25, decay_ratio=1.20, vibrato_last=True)
    ch2 = _render_phrase_pulse(harm_notes, duty=0.50, decay_ratio=1.18, vibrato_last=True)
    ch3 = _render_phrase_wave(bass_notes, shape="bass", decay_ratio=1.30)

    n_len = max(len(ch1), len(ch2), len(ch3))
    buf = np.zeros(n_len + int(0.05 * SR), dtype=np.float32)
    at(buf, ch1, 0.0, 0.58)
    at(buf, ch2, 0.0, 0.44)
    at(buf, ch3, 0.0, 0.62)

    # Soft fifth/octave Wave shimmer on the final held C6 triumph chord (t=0.38s)
    shim_g5 = wave4(note_to_hz("G5"), 0.56, shape="bell", env=exp_env(0.56, atk=0.015, hold=0.20, tau=0.18))
    shim_c5 = wave4(note_to_hz("C5"), 0.56, shape="organ", env=exp_env(0.56, atk=0.012, hold=0.22, tau=0.18))
    snare_1 = lfsr_noise(16500.0, 0.042, width7=True, env=exp_env(0.042, atk=0.001, tau=0.012))
    snare_2 = lfsr_noise(sweep(21000.0, 8200.0, 0.14), 0.14, width7=True, env=exp_env(0.14, atk=0.001, tau=0.038))

    at(buf, shim_g5, 0.38, 0.34)
    at(buf, shim_c5, 0.38, 0.32)
    at(buf, snare_1, 0.0, 0.22)
    at(buf, snare_2, 0.38, 0.28)
    return _tight_master(buf, peak_db=-5.0, tail_db=-44.0, tail_ms=10.0, fade_out_ms=42.0)


def gen_defeat() -> np.ndarray:
    # Descending minor cadence with 6 Hz pitch vibrato, ~24 cents downward sag, and warm minor Wave triad decay
    lead_notes = [("E5", 0.15), ("D5", 0.15), ("C5", 0.15), ("B4", 0.17), ("A4", 0.46)]
    harm_notes = [("C5", 0.15), ("B4", 0.15), ("A4", 0.15), ("G#4", 0.17), ("E4", 0.46)]
    bass_notes = [("A3", 0.15), ("G3", 0.15), ("F3", 0.15), ("E3", 0.17), ("A2", 0.46)]

    ch1 = _render_phrase_pulse(lead_notes, duty=0.50, decay_ratio=1.08, vibrato_last=True, sag_last_cents=-24.0)
    ch2 = _render_phrase_pulse(harm_notes, duty=0.25, decay_ratio=1.00, vibrato_last=True, sag_last_cents=-22.0)
    ch3 = _render_phrase_wave(bass_notes, shape="hollow", decay_ratio=1.20, sag_last_cents=-20.0)

    n_len = max(len(ch1), len(ch2), len(ch3))
    buf = np.zeros(n_len + int(0.04 * SR), dtype=np.float32)
    at(buf, ch1, 0.0, 0.56)
    at(buf, ch2, 0.0, 0.38)
    at(buf, ch3, 0.0, 0.66)

    # Warm minor Wave triad decay on final sustained A4 chord (t=0.62s)
    tri_c4 = wave4(note_to_hz("C4"), 0.46, shape="organ", env=exp_env(0.46, atk=0.015, hold=0.14, tau=0.16))
    tri_e4 = wave4(note_to_hz("E4"), 0.46, shape="organ", env=exp_env(0.46, atk=0.015, hold=0.14, tau=0.16))
    at(buf, tri_c4, 0.62, 0.30)
    at(buf, tri_e4, 0.62, 0.26)
    return _tight_master(buf, peak_db=-5.5, tail_db=-44.0, tail_ms=10.0, fade_out_ms=36.0)


# ---------------------------------------------------------------------------
# Signal Flares (Soaring Upward Rocket Launch + Dynamic Stepped Fire Burst)
# ---------------------------------------------------------------------------

def gen_flare_launch() -> np.ndarray:
    # Inverted shape: snappy 5ms ignition pop -> accelerating upward climb (~450 -> 2000 Hz) peaking at top!
    buf = _buf(0.38)
    ign_pop = lfsr_noise(sweep(12000.0, 4200.0, 0.035), 0.035, width7=False, env=exp_env(0.035, atk=0.0005, tau=0.010))
    ign_w = wave4(sweep(240.0, 120.0, 0.035), 0.035, shape="bass", env=exp_env(0.035, atk=0.0005, tau=0.012))
    at(buf, ign_pop, 0.0, 0.38)
    at(buf, ign_w, 0.0, 0.34)

    # Accelerating climb over 0.33s starting at t=0.012s
    dur_c = 0.33
    n_c = int(round(dur_c * SR))
    t_norm = np.linspace(0.0, 1.0, n_c, dtype=np.float64)
    # Accelerating pitch curve (slow launch -> fast soar to top)
    f_climb = 440.0 * ((2020.0 / 440.0) ** (t_norm ** 1.45))
    f_climb *= 2.0 ** ((0.18 * np.sin(2.0 * np.pi * 22.0 * t_norm * dur_c)) / 12.0)

    # Rising swell envelope: builds smoothly to peak near 82% of climb, then clean snap-off
    swell_env = np.minimum(1.0, 0.24 + 0.76 * (t_norm ** 0.75))
    rel_n = max(12, int(0.032 * SR))
    swell_env[-rel_n:] *= np.linspace(1.0, 0.0, rel_n)

    p_25 = pulse(f_climb, dur_c, duty=0.25, env=swell_env)
    p_12 = pulse(f_climb * 1.5, dur_c, duty=0.125, env=swell_env * (t_norm ** 0.6))
    w_climb = wave4(f_climb * 0.5, dur_c, shape="hollow", env=swell_env)
    n_whistle = lfsr_noise(
        6000.0 * ((24000.0 / 6000.0) ** (t_norm ** 1.2)),
        dur_c,
        width7=True,
        env=swell_env,
    )

    at(buf, p_25, 0.012, 0.68)
    at(buf, p_12, 0.012, 0.36)
    at(buf, w_climb, 0.012, 0.44)
    at(buf, n_whistle, 0.012, 0.50)
    return _tight_master(buf, peak_db=-5.0, tail_db=-42.0, tail_ms=8.0, fade_out_ms=14.0)


def gen_flare_burst() -> np.ndarray:
    # Deep Wave pop (~180 -> 65 Hz) + rapid stepped LFSR frequency drops + sizzling Pulse 12.5% pops, tight tail
    buf = _buf(0.39)
    w_boom = wave4(sweep(185.0, 64.0, 0.17), 0.17, shape="bass", env=exp_env(0.17, atk=0.001, hold=0.016, tau=0.052))
    w_sub = wave4(sweep(115.0, 52.0, 0.14), 0.14, shape="tri", env=exp_env(0.14, atk=0.001, tau=0.044))
    p_pop = pulse(sweep(980.0, 175.0, 0.085), 0.085, duty=0.25, env=exp_env(0.085, atk=0.001, tau=0.025))

    # Rapid stepped LFSR clock drops (dynamic GBA magic fire eruption)
    stepped_clocks = pitch_table(
        [28000.0, 22000.0, 16500.0, 12000.0, 8800.0, 6200.0, 4400.0, 3100.0, 2200.0],
        tick_hz=30.0,
    )
    d_st = len(stepped_clocks) / float(SR)
    n_erupt = lfsr_noise(stepped_clocks, d_st, width7=False, env=exp_env(d_st, atk=0.001, hold=0.030, tau=0.092))

    at(buf, w_boom, 0.0, 0.82)
    at(buf, w_sub, 0.0, 0.48)
    at(buf, p_pop, 0.0, 0.50)
    at(buf, n_erupt, 0.0, 0.82)

    # Sizzling Pulse 12.5% pops + stepped 7-bit LFSR crackle sparks
    sparks = [
        (0.032, 21000.0, "G6", 0.42),
        (0.070, 16500.0, "D6", 0.36),
        (0.110, 13000.0, "B6", 0.34),
        (0.155, 9500.0, "E6", 0.28),
        (0.205, 7200.0, "A5", 0.24),
    ]
    for t_c, clk, note, g in sparks:
        cr = lfsr_noise(clk, 0.038, width7=True, env=exp_env(0.038, atk=0.0005, tau=0.012))
        pip = pulse(sweep(note_to_hz(note), note_to_hz(note) * 0.65, 0.034), 0.034, duty=0.125, env=exp_env(0.034, atk=0.0005, tau=0.010))
        at(buf, cr, t_c, g)
        at(buf, pip, t_c + 0.002, g * 0.85)

    return _tight_master(buf, peak_db=-4.5, tail_db=-42.0, tail_ms=8.0, fade_out_ms=14.0)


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


def generate_pack(
    out_dir: str = DEFAULT_OUT_DIR,
    reel_wav: str = DEFAULT_REEL_WAV,
    reel_txt: str = DEFAULT_REEL_TXT,
) -> dict:
    os.makedirs(out_dir, exist_ok=True)
    checks = {}
    for name in CLIPS:
        audio = GENERATORS[name]()
        chk = audio_check(audio, sr=SR)
        if not chk.get("ok", False):
            raise RuntimeError(f"Audio check failed for {name}: {chk}")
        wav_path = os.path.join(out_dir, f"{name}.wav")
        save_wav(wav_path, audio, sr=SR)
        checks[name] = chk

    reel_info = build_audition_reel(
        clip_dir=out_dir,
        clip_names=CLIPS,
        out_reel_wav=reel_wav,
        out_manifest_txt=reel_txt,
        gap_sec=0.35,
        sr=SR,
    )
    return {"checks": checks, "reel": reel_info}


if __name__ == "__main__":
    import json

    result = generate_pack()
    print(json.dumps(result["reel"], indent=2))
