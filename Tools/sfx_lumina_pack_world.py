"""Lumina SFX Studio Pack: `world` (21 clips) — Take 2.

Lumina SFX World — Tactile Exploration, Stealth/Chase, Map & Atmospheric Weather.
100% built from real physical/foley/weapon/ambience Lumina studio catalog recipes
(`Captures/sfx_trial/lumina-sfx/`) layered with physical chest-weight sub-bass
(`sub_impact` / `sub_riser`) and mastered through `lumina_master_bus` at 44,100 Hz.
"""

from __future__ import annotations

import os
import sys
from pathlib import Path
from typing import Callable, Dict, List

import numpy as np
from scipy.signal import butter, sosfilt

REPO_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(Path(__file__).resolve().parent))

from sfx_lumina_master import (
    SR,
    audio_check,
    build_audition_reel,
    lumina_master_bus,
    mix_layers,
    render_lumina,
    save_wav,
    sub_impact,
    sub_riser,
    trim_dry,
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

DEFAULT_TAKE_DIR = str(REPO_ROOT / "Captures" / "sfx_lumina_retakes" / "take_3" / "world")
DEFAULT_REEL_WAV = str(REPO_ROOT / "Captures" / "sfx_lumina_retakes" / "take_3" / "world_reel.wav")
DEFAULT_REEL_TXT = str(REPO_ROOT / "Captures" / "sfx_lumina_retakes" / "take_3" / "world_reel.txt")
TMP_DIR = str(REPO_ROOT / "Captures" / "sfx_lumina_retakes" / "tmp_world")


def _norm(x: np.ndarray, gain: float = 1.0) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64)
    pk = float(np.max(np.abs(y))) if len(y) else 0.0
    if pk > 1e-10:
        y = y * (float(gain) / pk)
    return y.astype(np.float32)


def _hp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or hz <= 0.0:
        return x
    sos = butter(int(order), min(float(hz), SR * 0.45), btype="highpass", fs=SR, output="sos")
    return sosfilt(sos, y).astype(np.float32)


def _lp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or hz <= 0.0 or hz >= SR * 0.48:
        return x
    sos = butter(int(order), min(float(hz), SR * 0.48), btype="lowpass", fs=SR, output="sos")
    return sosfilt(sos, y).astype(np.float32)


def _bp(x: np.ndarray, lo_hz: float, hi_hz: float, order: int = 2) -> np.ndarray:
    return _lp(_hp(x, lo_hz, order=order), hi_hz, order=order)


def _scoop_boxy(x: np.ndarray, fc: float = 320.0, q: float = 1.0, cut_db: float = -4.5) -> np.ndarray:
    """Attenuate boxy mid resonance cleanly with an RBJ peaking EQ."""
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16:
        return x
    a = 10.0 ** (float(cut_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(SR)
    alpha = np.sin(w0) / (2.0 * max(0.2, float(q)))
    b0, b1, b2 = 1.0 + alpha * a, -2.0 * np.cos(w0), 1.0 - alpha * a
    a0, a1, a2 = 1.0 + alpha / a, -2.0 * np.cos(w0), 1.0 - alpha / a
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, y).astype(np.float32)


def _trim_norm(
    x: np.ndarray,
    trim_db: float = -38.0,
    max_dur: float | None = None,
    fade_out: float = 0.018,
    gain: float = 1.0,
) -> np.ndarray:
    y = trim_dry(x, max_dur=max_dur, trim_db=trim_db, fade_out=fade_out, sr=SR)
    return _norm(y, gain=gain)


def _post_zero_edge(x: np.ndarray, start_ms: float = 0.4, end_ms: float = 5.0) -> np.ndarray:
    """Guarantee exact zero endpoints (edge_diff < 1e-5) on one-shot cues after DC removal."""
    y = np.asarray(x, dtype=np.float64).copy()
    if len(y) < 16:
        return x
    n0 = min(len(y) // 8, max(3, int(round(start_ms * 0.001 * SR))))
    n1 = min(len(y) // 4, max(8, int(round(end_ms * 0.001 * SR))))
    y[:n0] *= 0.5 * (1.0 - np.cos(np.pi * np.arange(n0, dtype=np.float64) / float(max(1, n0 - 1))))
    y[-n1:] *= 0.5 * (1.0 + np.cos(np.pi * np.arange(n1, dtype=np.float64) / float(max(1, n1 - 1))))
    return y.astype(np.float32)


def _shape_riser(x: np.ndarray, dur: float, pow_curve: float = 1.75) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64).copy()
    n_target = max(16, int(round(float(dur) * SR)))
    if len(y) < n_target:
        y = np.pad(y, (n_target - len(y), 0))
    else:
        y = y[:n_target]
    u = np.linspace(0.0, 1.0, n_target, dtype=np.float64)
    env = u ** pow_curve
    tail_n = max(4, int(round(0.022 * SR)))
    if tail_n < n_target:
        env[-tail_n:] *= np.linspace(1.0, 0.0, tail_n, dtype=np.float64)
    y *= env
    return _norm(y, 1.0)


def _tile_crossfade(sig: np.ndarray, min_sec: float = 3.8, xf_sec: float = 0.35) -> np.ndarray:
    """Overlap-crossfade a shorter field recording smoothly so tiling has zero cyclic bump."""
    y = np.asarray(sig, dtype=np.float64)
    n_target = int(round(float(min_sec) * SR))
    if len(y) >= n_target or len(y) < 32:
        return sig
    xf = min(len(y) // 3, max(16, int(round(float(xf_sec) * SR))))
    step = max(1, len(y) - xf)
    out = np.zeros(n_target + len(y), dtype=np.float64)
    pos = 0
    while pos < n_target:
        end = pos + len(y)
        chunk = y.copy()
        if pos > 0:
            w = 0.5 * (1.0 - np.cos(np.pi * np.arange(xf, dtype=np.float64) / float(xf - 1)))
            chunk[:xf] *= w
            out[pos : pos + xf] *= 1.0 - w
        out[pos:end] += chunk
        pos += step
    return out[:n_target].astype(np.float32)


# ---------------------------------------------------------------------------
# World SFX Generators (100% Physical/Foley Lumina Recipes + Chest Sub)
# ---------------------------------------------------------------------------

def gen_step() -> np.ndarray:
    """Heavy grounded dungeon boot step: 55-110Hz heel thud + 3-7kHz gravel scuff + heel-toe articulation."""
    heel_stone = _norm(
        _lp(
            _trim_norm(render_lumina("stride-concrete", size=0.82, punch=0.85), trim_db=-36.0, max_dur=0.14, fade_out=0.035),
            1200.0,
        ),
        0.75,
    )
    gravel_bite_1 = _norm(
        _hp(
            _trim_norm(render_lumina("loose-gravel-braking-skid-to-a-stop", size=0.82, punch=0.88, grit=0.70), trim_db=-36.0, max_dur=0.13, fade_out=0.035),
            1800.0,
        ),
        0.95,
    )
    gravel_bite_2 = _norm(
        _hp(
            _trim_norm(render_lumina("stride-gravel", size=0.82, punch=0.85, grit=0.70), trim_db=-36.0, max_dur=0.12, fade_out=0.032),
            2100.0,
        ),
        0.78,
    )
    heel_sub = sub_impact(dur=0.13, f0=108.0, f1=54.0, gain=0.60, tau=0.042)
    toe_sub = sub_impact(dur=0.08, f0=94.0, f1=56.0, gain=0.28, tau=0.024)
    raw = mix_layers(
        (heel_stone, 0.000, 0.72),
        (heel_sub, 0.000, 0.64),
        (gravel_bite_1, 0.000, 0.96),
        (toe_sub, 0.048, 0.30),
        (gravel_bite_2, 0.045, 0.74),
    )
    raw = _scoop_boxy(raw, fc=330.0, q=0.95, cut_db=-5.0)
    out = lumina_master_bus(
        raw,
        peak_db=-4.2,
        hp_hz=36.0,
        sub_boost_db=3.0,
        sub_fc=108.0,
        body_db=-1.5,
        presence_db=3.8,
        lp_hz=14500.0,
        drive=1.48,
        trim=True,
        max_dur=0.175,
        fade_out=0.032,
    )
    return _post_zero_edge(out)


def gen_node_hover() -> np.ndarray:
    """Refined 72ms map-compass tick: warm 120-180Hz wooden/parchment body + crisp 3-5kHz click (-8 dB peak)."""
    pin_click = _norm(
        _hp(_trim_norm(render_lumina("map-table-pin-hover", punch=0.75, size=0.50), trim_db=-38.0, max_dur=0.068, fade_out=0.018), 1600.0),
        0.92,
    )
    felt_click = _norm(
        _hp(_trim_norm(render_lumina("settings-focus-felt-tick", punch=0.72, size=0.45), trim_db=-38.0, max_dur=0.058, fade_out=0.016), 2000.0),
        0.65,
    )
    wood_body = _norm(
        _bp(_trim_norm(render_lumina("wooden-rune-select", punch=0.70, size=0.55), trim_db=-38.0, max_dur=0.068, fade_out=0.020), 110.0, 650.0),
        0.48,
    )
    warm_thump = sub_impact(dur=0.060, f0=170.0, f1=122.0, gain=0.38, tau=0.018)
    raw = mix_layers(
        (pin_click, 0.000, 0.92),
        (felt_click, 0.002, 0.60),
        (wood_body, 0.000, 0.45),
        (warm_thump, 0.000, 0.40),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-8.0,
        hp_hz=45.0,
        sub_boost_db=1.8,
        sub_fc=145.0,
        body_db=1.5,
        presence_db=3.2,
        lp_hz=14500.0,
        drive=1.32,
        trim=True,
        max_dur=0.075,
        fade_out=0.018,
    )
    return _post_zero_edge(out)


def gen_alert() -> np.ndarray:
    """Sharp tactical metal/blade shock transient + tight 55-80Hz sub punch + crisp upward shimmer (ZERO synth bell)."""
    parry_shock = _trim_norm(
        render_lumina("steel-parry-and-release", punch=0.98, size=0.80, grit=0.45),
        trim_db=-38.0,
        max_dur=0.22,
        fade_out=0.055,
        gain=0.95,
    )
    ricochet_shimmer = _norm(
        _hp(
            _trim_norm(render_lumina("arcade-ricochet-on-hanging-steel-panel", punch=0.95, size=0.75, pitch_shift=3.0), trim_db=-40.0, max_dur=0.26, fade_out=0.075),
            1400.0,
        ),
        0.88,
    )
    anvil_bite = _norm(
        _hp(
            _trim_norm(render_lumina("blacksmith-anvil-strike", punch=0.96, size=0.78, pitch_shift=4.0), trim_db=-38.0, max_dur=0.18, fade_out=0.050),
            1600.0,
        ),
        0.78,
    )
    shock_sub = sub_impact(dur=0.14, f0=84.0, f1=52.0, gain=0.72, tau=0.044)
    raw = mix_layers(
        (parry_shock, 0.000, 0.92),
        (anvil_bite, 0.000, 0.78),
        (ricochet_shimmer, 0.012, 0.88),
        (shock_sub, 0.000, 0.76),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=36.0,
        sub_boost_db=3.2,
        sub_fc=95.0,
        body_db=-0.5,
        presence_db=4.0,
        lp_hz=14500.0,
        drive=1.55,
        trim=True,
        max_dur=0.27,
        fade_out=0.060,
    )
    return _post_zero_edge(out)


def gen_chase_riser() -> np.ndarray:
    """Dramatic rising tension swell + accelerating metallic scrape through 2-7kHz cresting @ ~0.65-0.70s."""
    dur = 0.68
    swell = _shape_riser(
        _trim_norm(render_lumina("wide-product-reveal-swell", fit_sec=dur, punch=0.88, size=0.92), trim_db=-44.0),
        dur=dur,
        pow_curve=1.45,
    )
    blade_scrape = _shape_riser(
        _hp(_trim_norm(render_lumina("magnetic-sheath-heavy-blade-draw", fit_sec=dur, punch=0.92, size=0.88, grit=0.70), trim_db=-44.0), 1200.0),
        dur=dur,
        pow_curve=1.75,
    )
    metal_edge = _shape_riser(
        _hp(_trim_norm(render_lumina("brushed-metal-title-rise", fit_sec=dur, punch=0.90, size=0.85), trim_db=-44.0), 1800.0),
        dur=dur,
        pow_curve=1.80,
    )
    chain_tension = _shape_riser(
        _hp(_trim_norm(render_lumina("chain-rattle-short", fit_sec=dur, punch=0.90, size=0.80), trim_db=-42.0), 2200.0),
        dur=dur,
        pow_curve=2.10,
    )
    pressure = sub_riser(dur=0.66, f0=40.0, f1=138.0, gain=0.68)
    raw = mix_layers(
        (swell, 0.000, 0.72),
        (blade_scrape, 0.000, 0.85),
        (metal_edge, 0.020, 0.82),
        (chain_tension, 0.080, 0.62),
        (pressure, 0.000, 0.72),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.8,
        hp_hz=32.0,
        sub_boost_db=3.0,
        sub_fc=112.0,
        body_db=0.5,
        presence_db=3.8,
        lp_hz=14500.0,
        drive=1.52,
        trim=False,
        max_dur=dur,
        fade_out=0.020,
    )
    return _post_zero_edge(out)


def gen_chase_hit() -> np.ndarray:
    """MASSIVE chest-rattling dramatic slam/boom + sharp 3-7kHz armor/claw slash transient across t=0..35ms."""
    concussion = _trim_norm(
        render_lumina("close-concussion-wave", punch=1.0, size=0.98, grit=0.55),
        trim_db=-40.0,
        max_dur=0.47,
        fade_out=0.070,
        gain=0.82,
    )
    door_slam = _trim_norm(
        render_lumina("heavy-metal-door-slam", punch=1.0, size=0.98, fit_sec=0.48),
        trim_db=-40.0,
        max_dur=0.47,
        fade_out=0.070,
        gain=0.72,
    )
    slash_parry = _norm(
        _hp(_trim_norm(render_lumina("steel-parry-and-release", punch=1.0, size=0.92), trim_db=-38.0, max_dur=0.14, fade_out=0.035), 2000.0),
        1.00,
    )
    claw_crack = _norm(
        _hp(_trim_norm(render_lumina("armor-break-dry-crack-and-scrape", punch=1.0, size=0.90), trim_db=-38.0, max_dur=0.18, fade_out=0.045), 1800.0),
        0.95,
    )
    chain_whip = _norm(
        _hp(_trim_norm(render_lumina("chain-rattle-short", punch=0.98, size=0.85), trim_db=-38.0, max_dur=0.12, fade_out=0.040), 2600.0),
        0.72,
    )
    chest_boom = sub_impact(dur=0.43, f0=120.0, f1=30.0, gain=0.56, tau=0.135)
    raw = mix_layers(
        (concussion, 0.000, 0.66),
        (door_slam, 0.000, 0.56),
        (slash_parry, 0.000, 1.00),
        (claw_crack, 0.004, 1.00),
        (chain_whip, 0.008, 0.80),
        (chest_boom, 0.000, 0.60),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=30.0,
        sub_boost_db=2.6,
        sub_fc=115.0,
        body_db=1.0,
        presence_db=5.2,
        lp_hz=14500.0,
        drive=1.70,
        trim=True,
        max_dur=0.48,
        fade_out=0.065,
    )
    return _post_zero_edge(out)


def gen_caught() -> np.ndarray:
    """Sudden visceral ambush snare/heavy impact slam with extended dread tail (~0.56s)."""
    slam = _trim_norm(
        render_lumina("room-door-slam", punch=0.98, size=0.94),
        trim_db=-42.0,
        max_dur=0.55,
        fade_out=0.095,
        gain=0.72,
    )
    crunch = _trim_norm(
        render_lumina("bone-crunch", punch=0.95, size=0.88, grit=0.60),
        trim_db=-38.0,
        max_dur=0.28,
        fade_out=0.050,
        gain=0.88,
    )
    scrape = _norm(
        _hp(_trim_norm(render_lumina("armor-break-dry-crack-and-scrape", punch=0.98, size=0.88), trim_db=-38.0, max_dur=0.34, fade_out=0.065), 1800.0),
        1.00,
    )
    grapple_snap = _norm(
        _hp(_trim_norm(render_lumina("steel-parry-and-release", punch=0.98, size=0.85), trim_db=-38.0, max_dur=0.22, fade_out=0.048), 2400.0),
        0.95,
    )
    clang_tail = _norm(
        _hp(_trim_norm(render_lumina("heavy-metal-door-slam", punch=0.92, size=0.92), trim_db=-42.0, max_dur=0.55, fade_out=0.105), 400.0),
        0.65,
    )
    ambush_sub = sub_impact(dur=0.50, f0=116.0, f1=31.0, gain=0.62, tau=0.165)
    raw = mix_layers(
        (slam, 0.000, 0.70),
        (crunch, 0.000, 0.86),
        (scrape, 0.004, 1.00),
        (grapple_snap, 0.000, 0.96),
        (clang_tail, 0.010, 0.62),
        (ambush_sub, 0.000, 0.64),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=32.0,
        sub_boost_db=2.6,
        sub_fc=115.0,
        body_db=1.4,
        presence_db=5.0,
        lp_hz=14500.0,
        drive=1.65,
        trim=True,
        max_dur=0.56,
        fade_out=0.085,
    )
    return _post_zero_edge(out)


def gen_lost() -> np.ndarray:
    """Dramatic tension release — stealth-vanish low suction + ghostly high-air shimmer tail (~0.58s)."""
    low_drop = _trim_norm(
        render_lumina("low-sweep-into-black", fit_sec=0.56, size=0.88, punch=0.78),
        trim_db=-42.0,
        max_dur=0.55,
        fade_out=0.090,
        gain=0.88,
    )
    exhale_vent = _trim_norm(
        render_lumina("air-pulse-prop-seal-vents-and-cools", fit_sec=0.56, size=0.82, grit=0.35),
        trim_db=-42.0,
        max_dur=0.55,
        fade_out=0.095,
        gain=0.72,
    )
    ghost_shimmer = _norm(
        _hp(_trim_norm(render_lumina("glass-edge-page-wipe", fit_sec=0.42, size=0.75), trim_db=-42.0, max_dur=0.42, fade_out=0.110), 2200.0),
        0.58,
    )
    mech_release = _trim_norm(
        render_lumina("radar-console-track-release", size=0.75),
        trim_db=-40.0,
        max_dur=0.18,
        fade_out=0.040,
        gain=0.42,
    )
    settle_sub = sub_impact(dur=0.42, f0=92.0, f1=34.0, gain=0.54, tau=0.145)
    raw = mix_layers(
        (low_drop, 0.000, 0.88),
        (exhale_vent, 0.015, 0.72),
        (ghost_shimmer, 0.140, 0.60),
        (mech_release, 0.000, 0.42),
        (settle_sub, 0.010, 0.56),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-5.0,
        hp_hz=32.0,
        sub_boost_db=3.6,
        sub_fc=110.0,
        body_db=1.2,
        presence_db=2.4,
        lp_hz=14500.0,
        drive=1.35,
        trim=True,
        max_dur=0.58,
        fade_out=0.085,
    )
    return _post_zero_edge(out)


def gen_lure_set() -> np.ndarray:
    """Crisp tactile trap-device deployment + micro spring-arming click (+3dB fuller body)."""
    slide = _trim_norm(
        render_lumina("door-chain-latch-slide", punch=0.90, size=0.75),
        trim_db=-38.0,
        max_dur=0.16,
        fade_out=0.032,
        gain=0.84,
    )
    latch = _trim_norm(
        render_lumina("settings-apply-overcentre-latch", punch=0.92, size=0.78),
        trim_db=-38.0,
        max_dur=0.15,
        fade_out=0.030,
        gain=0.96,
    )
    arm_click = _norm(
        _hp(_trim_norm(render_lumina("counter-ratchet-increments-once", punch=0.92, size=0.70), trim_db=-38.0, max_dur=0.09, fade_out=0.025), 1400.0),
        0.78,
    )
    plant = _trim_norm(
        render_lumina("map-table-marker-plant", punch=0.82, size=0.74),
        trim_db=-38.0,
        max_dur=0.14,
        fade_out=0.030,
        gain=0.58,
    )
    lock_thump = sub_impact(dur=0.16, f0=114.0, f1=44.0, gain=0.60, tau=0.048)
    raw = mix_layers(
        (slide, 0.000, 0.85),
        (latch, 0.074, 0.96),
        (plant, 0.078, 0.58),
        (lock_thump, 0.074, 0.66),
        (arm_click, 0.122, 0.80),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=34.0,
        sub_boost_db=3.4,
        sub_fc=115.0,
        body_db=2.0,
        presence_db=2.8,
        lp_hz=14500.0,
        drive=1.68,
        trim=True,
        max_dur=0.26,
        fade_out=0.034,
    )
    return _post_zero_edge(out)


def gen_lure_hit() -> np.ndarray:
    """Punchy spring-snap trigger + warm 60-120Hz throw-impact thud + secondary micro-bounce @ ~110ms (~-15dB RMS)."""
    spring_shut = _trim_norm(
        render_lumina("binder-ring-mechanism-spring-snap-shut", punch=0.96, size=0.80),
        trim_db=-38.0,
        max_dur=0.24,
        fade_out=0.045,
        gain=0.94,
    )
    twig_snap = _trim_norm(
        render_lumina("dry-branch-snap", punch=0.96, size=0.78),
        trim_db=-38.0,
        max_dur=0.20,
        fade_out=0.040,
        gain=0.88,
    )
    throw_thud = _norm(
        _lp(_trim_norm(render_lumina("two-foot-landing", punch=0.90, size=0.78), trim_db=-36.0, max_dur=0.14, fade_out=0.035), 900.0),
        0.74,
    )
    bounce_2 = _trim_norm(
        render_lumina("spent-brass-prop-bounces-on-concrete", punch=0.88, size=0.72),
        trim_db=-38.0,
        max_dur=0.18,
        fade_out=0.045,
        gain=0.78,
    )
    trap_sub = sub_impact(dur=0.19, f0=120.0, f1=54.0, gain=0.62, tau=0.060)
    raw = mix_layers(
        (throw_thud, 0.000, 0.80),
        (trap_sub, 0.000, 0.64),
        (spring_shut, 0.002, 1.00),
        (twig_snap, 0.005, 0.96),
        (bounce_2, 0.108, 0.90),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=34.0,
        sub_boost_db=2.8,
        sub_fc=115.0,
        body_db=2.4,
        presence_db=3.8,
        lp_hz=14500.0,
        drive=2.05,
        trim=True,
        max_dur=0.32,
        fade_out=0.042,
    )
    return _post_zero_edge(out)


def gen_recon() -> np.ndarray:
    """Map Survey: 55-100Hz launch thump @ t=0 + sleek 1.5-7kHz horizon-scan air whoosh + glass-shutter lock click (ZERO tone)."""
    launch_click = _trim_norm(
        render_lumina("settings-toggle-engage-brass", punch=0.88, size=0.70),
        trim_db=-38.0,
        max_dur=0.085,
        fade_out=0.022,
        gain=0.82,
    )
    launch_sub = sub_impact(dur=0.15, f0=98.0, f1=54.0, gain=0.72, tau=0.048)
    scan_whoosh = _norm(
        _hp(_trim_norm(render_lumina("glass-edge-page-wipe", fit_sec=0.34, punch=0.85, size=0.78), trim_db=-40.0, max_dur=0.34, fade_out=0.060), 1200.0),
        0.92,
    )
    air_sweep = _norm(
        _hp(_trim_norm(render_lumina("soft-air-title-rise", fit_sec=0.32, punch=0.80, size=0.76), trim_db=-40.0, max_dur=0.32, fade_out=0.055), 1100.0),
        0.68,
    )
    shutter_lock = _trim_norm(
        render_lumina("camera-shutter-button-double-click", punch=0.92, size=0.72),
        trim_db=-38.0,
        max_dur=0.16,
        fade_out=0.038,
        gain=0.92,
    )
    glass_lock = _trim_norm(
        render_lumina("glass-edge-match-cut", punch=0.88, size=0.70),
        trim_db=-38.0,
        max_dur=0.10,
        fade_out=0.028,
        gain=0.72,
    )
    raw = mix_layers(
        (launch_click, 0.000, 0.80),
        (launch_sub, 0.000, 0.78),
        (scan_whoosh, 0.035, 0.90),
        (air_sweep, 0.045, 0.65),
        (shutter_lock, 0.310, 0.92),
        (glass_lock, 0.340, 0.70),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-4.0,
        hp_hz=36.0,
        sub_boost_db=2.8,
        sub_fc=105.0,
        body_db=0.5,
        presence_db=3.6,
        lp_hz=14500.0,
        drive=1.42,
        trim=True,
        max_dur=0.49,
        fade_out=0.048,
    )
    return _post_zero_edge(out)


def gen_familiar() -> np.ndarray:
    """FamiliarLaunched: Theatrical physical whoosh + snap + subtle crystalline resonance tail (~0.45s)."""
    whoosh = _trim_norm(
        render_lumina("staff-sweep", punch=0.88, size=0.82),
        trim_db=-38.0,
        max_dur=0.25,
        fade_out=0.050,
        gain=0.86,
    )
    warp = _trim_norm(
        render_lumina("blink-teleport", punch=0.85, size=0.78),
        trim_db=-38.0,
        max_dur=0.25,
        fade_out=0.055,
        gain=0.70,
    )
    crystal = _trim_norm(
        render_lumina("crystal-pickup-tick", punch=0.80, size=0.76, pitch_shift=3.0),
        trim_db=-40.0,
        max_dur=0.30,
        fade_out=0.085,
        gain=0.82,
    )
    shimmer_tail = _norm(
        _hp(_trim_norm(render_lumina("ceramic-cup-catches-a-spoon", punch=0.75, size=0.70, pitch_shift=4.0), trim_db=-42.0, max_dur=0.32, fade_out=0.110), 1800.0),
        0.58,
    )
    launch_sub = sub_impact(dur=0.22, f0=115.0, f1=44.0, gain=0.55, tau=0.070)
    raw = mix_layers(
        (whoosh, 0.000, 0.86),
        (launch_sub, 0.000, 0.62),
        (warp, 0.045, 0.70),
        (crystal, 0.115, 0.82),
        (shimmer_tail, 0.145, 0.56),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-4.2,
        hp_hz=34.0,
        sub_boost_db=3.2,
        sub_fc=115.0,
        body_db=1.2,
        presence_db=2.8,
        lp_hz=14500.0,
        drive=1.35,
        trim=True,
        max_dur=0.45,
        fade_out=0.090,
    )
    return _post_zero_edge(out)


def gen_floor_up() -> np.ndarray:
    """OnFloorAdvanced: Heavy stone/hydraulic dungeon lift — 50-110Hz launch + gear-ratchet & air rush + stone-latch apex (ZERO synth)."""
    launch_bolt = _trim_norm(
        render_lumina("habitat-airlock-bolt-retracting", punch=0.92, size=0.88),
        trim_db=-38.0,
        max_dur=0.26,
        fade_out=0.045,
        gain=0.78,
    )
    launch_sub = sub_impact(dur=0.30, f0=110.0, f1=48.0, gain=0.56, tau=0.105)
    ratchet = _norm(
        _hp(_trim_norm(render_lumina("ratchet-at-workbench-short-tightening-stroke", fit_sec=0.38, punch=0.92, size=0.82), trim_db=-38.0, max_dur=0.38, fade_out=0.050), 1200.0),
        0.96,
    )
    air_rush = _norm(
        _hp(_trim_norm(render_lumina("habitat-airlock-pressure-equalize", fit_sec=0.42, punch=0.88, size=0.86), trim_db=-40.0, max_dur=0.42, fade_out=0.060), 1500.0),
        0.86,
    )
    apex_latch = _trim_norm(
        render_lumina("checkpoint-gate-stamped-shut", punch=0.96, size=0.90),
        trim_db=-38.0,
        max_dur=0.24,
        fade_out=0.060,
        gain=0.98,
    )
    apex_stone = _norm(
        _hp(_trim_norm(render_lumina("brick-stacked-into-a-wall", punch=0.94, size=0.88), trim_db=-38.0, max_dur=0.22, fade_out=0.055), 800.0),
        0.72,
    )
    apex_sub = sub_impact(dur=0.22, f0=96.0, f1=44.0, gain=0.52, tau=0.065)
    raw = mix_layers(
        (launch_bolt, 0.000, 0.78),
        (launch_sub, 0.000, 0.58),
        (ratchet, 0.060, 0.96),
        (air_rush, 0.075, 0.84),
        (apex_latch, 0.420, 0.98),
        (apex_stone, 0.425, 0.72),
        (apex_sub, 0.420, 0.54),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.6,
        hp_hz=32.0,
        sub_boost_db=2.2,
        sub_fc=110.0,
        body_db=0.8,
        presence_db=4.2,
        lp_hz=14500.0,
        drive=1.52,
        trim=True,
        max_dur=0.66,
        fade_out=0.065,
    )
    return _post_zero_edge(out)


def gen_crumble() -> np.ndarray:
    """Dramatic 2-stage stone collapse: sharp t=0 crack + 45-90Hz sub-drop + 3-8kHz rock-shard crackle."""
    crack_1 = _trim_norm(
        render_lumina("concrete-parking-curb-first-piece-gives-way", punch=0.96, size=0.94, grit=0.65),
        trim_db=-38.0,
        max_dur=0.45,
        fade_out=0.070,
        gain=0.82,
    )
    shards_1 = _norm(
        _hp(_trim_norm(render_lumina("masonry-rubble-settling", punch=0.96, size=0.88), trim_db=-38.0, max_dur=0.50, fade_out=0.075), 1800.0),
        0.96,
    )
    brick_snap = _norm(
        _hp(_trim_norm(render_lumina("brick-stacked-into-a-wall", punch=0.94, size=0.90), trim_db=-38.0, max_dur=0.40, fade_out=0.065), 1600.0),
        0.78,
    )
    stage2_hit = _trim_norm(
        render_lumina("rock-pile-impact", punch=0.96, size=0.94),
        trim_db=-38.0,
        max_dur=0.52,
        fade_out=0.085,
        gain=0.86,
    )
    rubble_slide = _trim_norm(
        render_lumina("stone-rubble-slide-after-collapse", punch=0.92, size=0.95, fit_sec=0.85),
        trim_db=-40.0,
        max_dur=0.84,
        fade_out=0.095,
        gain=0.72,
    )
    sub_1 = sub_impact(dur=0.30, f0=92.0, f1=44.0, gain=0.60, tau=0.085)
    sub_2 = sub_impact(dur=0.36, f0=86.0, f1=34.0, gain=0.58, tau=0.115)
    raw = mix_layers(
        (crack_1, 0.000, 0.76),
        (sub_1, 0.000, 0.62),
        (shards_1, 0.000, 1.00),
        (brick_snap, 0.015, 0.82),
        (stage2_hit, 0.220, 0.82),
        (sub_2, 0.220, 0.60),
        (rubble_slide, 0.040, 0.66),
        (shards_1, 0.240, 0.96),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=32.0,
        sub_boost_db=2.2,
        sub_fc=108.0,
        body_db=-0.5,
        presence_db=5.0,
        lp_hz=14500.0,
        drive=1.55,
        trim=True,
        max_dur=0.88,
        fade_out=0.085,
    )
    return _post_zero_edge(out)


def gen_sink() -> np.ndarray:
    """Descending sub-rumble + glued 220-900Hz wet sludge/stone-slip body + crisp 2.5-9kHz spray fizz."""
    burst = _trim_norm(
        render_lumina("shallow-water-burst", punch=0.92, size=0.90, fit_sec=0.65),
        trim_db=-40.0,
        max_dur=0.65,
        fade_out=0.085,
        gain=0.86,
    )
    dive = _trim_norm(
        render_lumina("dive-breaks-the-surface", punch=0.92, size=0.90, fit_sec=0.82),
        trim_db=-40.0,
        max_dur=0.82,
        fade_out=0.095,
        gain=0.92,
    )
    sludge_body = _norm(
        _bp(_trim_norm(render_lumina("stride-mud", punch=0.94, size=0.92), trim_db=-38.0, max_dur=0.52, fade_out=0.085), 220.0, 920.0),
        1.00,
    )
    stone_slip = _norm(
        _bp(_trim_norm(render_lumina("stone-rubble-slide-after-collapse", punch=0.90, size=0.88, fit_sec=0.68), trim_db=-38.0, max_dur=0.68, fade_out=0.095), 240.0, 950.0),
        0.92,
    )
    spray_fizz = _norm(
        _hp(_trim_norm(render_lumina("car-puddle-spray", punch=0.94, size=0.86, fit_sec=0.42), trim_db=-38.0, max_dur=0.42, fade_out=0.075), 1900.0),
        0.82,
    )
    grit_slide = _norm(
        _hp(_trim_norm(render_lumina("sand-gust-across-tile", punch=0.88, size=0.80), trim_db=-38.0, max_dur=0.38, fade_out=0.070), 2200.0),
        0.62,
    )
    plunge_sub = sub_impact(dur=0.42, f0=106.0, f1=34.0, gain=0.62, tau=0.130)
    raw = mix_layers(
        (burst, 0.000, 0.80),
        (plunge_sub, 0.000, 0.64),
        (sludge_body, 0.000, 1.00),
        (stone_slip, 0.035, 0.92),
        (spray_fizz, 0.000, 0.92),
        (grit_slide, 0.030, 0.64),
        (dive, 0.020, 0.88),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.2,
        hp_hz=34.0,
        sub_boost_db=2.2,
        sub_fc=110.0,
        body_db=4.2,
        presence_db=4.2,
        lp_hz=14500.0,
        drive=1.88,
        trim=True,
        max_dur=0.84,
        fade_out=0.085,
    )
    return _post_zero_edge(out)


def _gen_radar_n(level: int) -> np.ndarray:
    """Non-beepy sleek RPG sonar/compass pings (radar_1..radar_3): tight pulse thump + glassy harmonic transient."""
    semis = {1: -1.5, 2: 2.0, 3: 5.5}[level]
    glass_ping = _trim_norm(
        render_lumina("ceramic-cup-catches-a-spoon", punch=0.82 + 0.05 * level, size=0.70, pitch_shift=semis),
        trim_db=-40.0,
        max_dur=0.15 + 0.02 * level,
        fade_out=0.045,
        gain=0.92,
    )
    crystal_air = _norm(
        _hp(_trim_norm(render_lumina("crystal-pickup-tick", punch=0.78 + 0.05 * level, size=0.68, pitch_shift=semis), trim_db=-40.0, max_dur=0.15 + 0.02 * level, fade_out=0.050), 1600.0),
        0.74,
    )
    detent = _norm(
        _hp(_trim_norm(render_lumina("radar-console-contact-focus", punch=0.82 + 0.04 * level, size=0.65, pitch_shift=semis), trim_db=-38.0, max_dur=0.075, fade_out=0.020), 1500.0),
        0.65,
    )
    pulse_sub = sub_impact(dur=0.11, f0=95.0 + 8.0 * level, f1=62.0 + 4.0 * level, gain=0.42 + 0.04 * level, tau=0.036)

    if level == 1:
        raw = mix_layers(
            (pulse_sub, 0.000, 0.44),
            (detent, 0.000, 0.72),
            (glass_ping, 0.004, 0.96),
            (crystal_air, 0.008, 0.88),
        )
        peak_db, max_dur = -6.2, 0.17
        sub_boost, body_boost, pres_boost, drv = 1.6, -0.5, 3.6, 1.40
    elif level == 2:
        shimmer = _norm(
            _hp(_trim_norm(render_lumina("glass-edge-match-cut", punch=0.86, size=0.68, pitch_shift=2.0), trim_db=-38.0, max_dur=0.10, fade_out=0.030), 2000.0),
            0.70,
        )
        warm_body = _norm(
            _bp(_trim_norm(render_lumina("wooden-rune-select", punch=0.85, size=0.72, pitch_shift=2.0), trim_db=-38.0, max_dur=0.15, fade_out=0.040), 140.0, 900.0),
            0.68,
        )
        pulse_sub_2 = sub_impact(dur=0.13, f0=108.0, f1=64.0, gain=0.58, tau=0.050)
        raw = mix_layers(
            (pulse_sub_2, 0.000, 0.62),
            (warm_body, 0.002, 0.72),
            (detent, 0.000, 0.78),
            (glass_ping, 0.004, 1.00),
            (crystal_air, 0.008, 0.92),
            (shimmer, 0.012, 0.70),
        )
        peak_db, max_dur = -5.5, 0.20
        sub_boost, body_boost, pres_boost, drv = 2.2, 2.0, 3.2, 1.62
    else:
        # Sharp crystalline double-pulse tactical lock ping
        shimmer = _norm(
            _hp(_trim_norm(render_lumina("glass-edge-match-cut", punch=0.92, size=0.72, pitch_shift=4.0), trim_db=-38.0, max_dur=0.09, fade_out=0.025), 2200.0),
            0.78,
        )
        pulse_sub_2 = sub_impact(dur=0.10, f0=108.0, f1=68.0, gain=0.38, tau=0.032)
        raw = mix_layers(
            (pulse_sub, 0.000, 0.48),
            (detent, 0.000, 0.78),
            (glass_ping, 0.004, 0.96),
            (shimmer, 0.006, 0.74),
            # Second crisp lock pulse at +64ms
            (pulse_sub_2, 0.064, 0.42),
            (glass_ping, 0.066, 0.98),
            (crystal_air, 0.068, 0.96),
        )
        peak_db, max_dur = -4.2, 0.24
        sub_boost, body_boost, pres_boost, drv = 1.6, -0.5, 3.6, 1.40

    out = lumina_master_bus(
        raw,
        peak_db=peak_db,
        hp_hz=36.0,
        sub_boost_db=sub_boost,
        sub_fc=115.0,
        body_db=body_boost,
        presence_db=pres_boost,
        lp_hz=14500.0,
        drive=drv,
        trim=True,
        max_dur=max_dur,
        fade_out=0.042,
    )
    return _post_zero_edge(out)


def _wx_loop(
    layers: list[tuple[np.ndarray, float]],
    sub_boost_db: float,
    body_db: float,
    presence_db: float,
    peak_db: float = -16.0,
    hp_hz: float = 42.0,
    drive: float = 1.25,
) -> np.ndarray:
    """Build an exact 3.000s full-band seamless weather loop from pre-filtered Lumina beds."""
    mix_args = []
    for i, (sig, gain) in enumerate(layers):
        s = _norm(sig, 1.0)
        if len(s) < int(3.5 * SR):
            s = _tile_crossfade(s, min_sec=3.8, xf_sec=0.35)
        offset_n = int(round((i * 0.61) * SR))
        if len(s) > int(3.5 * SR) and offset_n + int(3.4 * SR) < len(s):
            s = s[offset_n:]
        mix_args.append((s, 0.0, gain))
    raw = mix_layers(*mix_args)
    return lumina_master_bus(
        raw,
        peak_db=peak_db,
        hp_hz=hp_hz,
        sub_boost_db=sub_boost_db,
        sub_fc=115.0,
        body_db=body_db,
        presence_db=presence_db,
        lp_hz=14500.0,
        drive=drive,
        trim=False,
        loop_sec=3.0,
    )


def _swirl_mod(sig: np.ndarray, cycles: float = 1.0, depth: float = 0.24) -> np.ndarray:
    """Apply smooth zero-seam periodic modulation across 3.0s for eerie wind/mist swirl."""
    y = np.asarray(sig, dtype=np.float64)
    n = len(y)
    t = np.arange(n, dtype=np.float64) / float(SR)
    mod = (1.0 - depth) + depth * (0.5 + 0.5 * np.sin(2.0 * np.pi * cycles * t / 3.0))
    return (y * mod).astype(np.float32)


def gen_wx_fog() -> np.ndarray:
    """3.000s seamless loop: balanced ominous low wind (45-55% sub) + eerie swirling cold-air mist hiss (10-18% pres)."""
    tunnel = render_lumina("wind-along-an-empty-tunnel-loop", size=0.84)
    howl = render_lumina("howling-wind-loop", size=0.82)
    mist_air = _swirl_mod(_hp(render_lumina("fine-drizzle-loop", size=0.72), 2100.0), cycles=1.0, depth=0.25)
    platform_mist = _swirl_mod(_hp(render_lumina("spray-on-a-viewing-platform-loop", size=0.75), 1800.0), cycles=2.0, depth=0.18)
    return _wx_loop(
        [
            (tunnel, 0.70),
            (howl, 0.40),
            (mist_air, 0.52),
            (platform_mist, 0.34),
        ],
        sub_boost_db=0.4,
        body_db=0.5,
        presence_db=3.2,
        peak_db=-16.0,
        hp_hz=44.0,
        drive=1.22,
    )


def gen_wx_sand() -> np.ndarray:
    """3.000s seamless loop: non-cyclic desert sand gale + fine-grain saltation sparkle."""
    canyon = render_lumina("narrow-sandstone-canyon-after-dusk-loop", size=0.80)
    grass_sand = render_lumina("dry-grass-wind-loop", size=0.78, grit=0.45)
    dust_whirl = _tile_crossfade(render_lumina("dust-whirl-across-dry-soil", size=0.76, grit=0.40), min_sec=4.0, xf_sec=0.45)
    saltation = _tile_crossfade(_hp(render_lumina("sand-gust-across-tile", size=0.75, grit=0.45), 3200.0), min_sec=4.0, xf_sec=0.42)
    return _wx_loop(
        [
            (canyon, 0.45),
            (grass_sand, 0.78),
            (dust_whirl, 0.54),
            (saltation, 0.46),
        ],
        sub_boost_db=1.2,
        body_db=1.2,
        presence_db=3.6,
        peak_db=-16.0,
        hp_hz=42.0,
        drive=1.24,
    )


def gen_wx_snow() -> np.ndarray:
    """3.000s seamless loop: brisk icy blizzard-wind whistle + powdery snow-drift shimmer (18-25% pres, ~38% sub)."""
    crest = render_lumina("high-mountain-crest-air-loop", size=0.80)
    treeline = render_lumina("alpine-treeline-after-dusk-loop", size=0.78)
    snow_drift = _tile_crossfade(_hp(render_lumina("snow-sliding-off-a-roof", size=0.76), 1900.0), min_sec=4.0, xf_sec=0.42)
    icy_shimmer = _hp(render_lumina("rain-in-leaves-loop", size=0.72), 3000.0)
    return _wx_loop(
        [
            (crest, 0.74),
            (treeline, 0.48),
            (snow_drift, 0.48),
            (icy_shimmer, 0.30),
        ],
        sub_boost_db=0.4,
        body_db=-0.2,
        presence_db=3.2,
        peak_db=-15.8,
        hp_hz=44.0,
        drive=1.24,
    )


def gen_wx_hail() -> np.ndarray:
    """3.000s seamless loop: -16.0dB storm bed with scooped 300-700Hz woodiness and crisp 16-22% icy crystal snaps."""
    hail_pave = _scoop_boxy(render_lumina("hail-on-pavement-loop", size=0.80, punch=0.82), fc=460.0, q=0.75, cut_db=-5.2)
    hail_glass = _hp(render_lumina("hail-hitting-a-glasshouse-loop", size=0.80, punch=0.85), 2500.0)
    sleet_visor = _swirl_mod(
        _scoop_boxy(render_lumina("sleet-hitting-a-roadside-visor-unbroken-rattle-loop", size=0.82), fc=480.0, q=0.75, cut_db=-4.5),
        cycles=2.0,
        depth=0.16,
    )
    gale_bed = _scoop_boxy(render_lumina("coastal-gale-loop", size=0.82), fc=420.0, q=0.80, cut_db=-3.0)
    ice_snap_hi = _hp(render_lumina("freezing-rain-on-bare-branches-loop", size=0.78), 2600.0)
    return _wx_loop(
        [
            (hail_pave, 0.56),
            (sleet_visor, 0.64),
            (gale_bed, 0.54),
            (hail_glass, 0.58),
            (ice_snap_hi, 0.44),
        ],
        sub_boost_db=1.8,
        body_db=-1.2,
        presence_db=4.8,
        peak_db=-16.0,
        hp_hz=40.0,
        drive=1.62,
    )


GENERATORS: Dict[str, Callable[[], np.ndarray]] = {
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
    "radar_1": lambda: _gen_radar_n(1),
    "radar_2": lambda: _gen_radar_n(2),
    "radar_3": lambda: _gen_radar_n(3),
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
    os.makedirs(TMP_DIR, exist_ok=True)
    checks: Dict[str, dict] = {}
    for name in CLIP_NAMES:
        y = GENERATORS[name]()
        wav_path = os.path.join(out_dir, f"{name}.wav")
        save_wav(wav_path, y, sr=SR)
        chk = audio_check(y, sr=SR)
        checks[name] = chk
        assert chk["ok"], f"audio_check failed for {name}: {chk}"
        if name.startswith("wx_"):
            assert abs(chk["dur"] - 3.0) < 1e-3, f"Loop duration != 3.0s for {name}: {chk['dur']}"
            assert chk["edge_diff"] < 1e-4, f"Loop edge_diff too large for {name}: {chk['edge_diff']}"
        else:
            assert chk["edge_diff"] < 1e-4, f"One-shot edge_diff too large for {name}: {chk['edge_diff']}"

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
            f"rms={c['rms_db']:6.2f}dB sub={c['sub_pct']:5.1f}% pres={c['presence_pct']:5.1f}% "
            f"dc={c['dc_offset']:.6f} edge={c['edge_diff']:.6f}"
        )
    print(
        f"Reel written: {res['reel']['reel_wav']} "
        f"({res['reel']['total_dur']:.3f}s, {res['reel']['clip_count']} clips)"
    )
