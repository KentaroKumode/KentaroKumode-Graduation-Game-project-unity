"""Pure Organic/Fantasy Lumina SFX Studio Pack: `world` (21 clips) — Take 3 (Plan B).

Pure Organic/Fantasy Lumina World — Stone, Leather, Wind, Nature & Medieval Dungeon.
100% built from pure organic/fantasy Lumina studio catalog recipes via `sfx_lumina_organic`
(hard-blocklisted against mechanical/sci-fi/gun/airlock/ratchet/console tokens) layered
with physical chest-weight sub-bass (`sub_impact` / `sub_riser` < 155 Hz) and mastered
through `lumina_master_bus` at 44,100 Hz mono PCM_16.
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

from sfx_lumina_organic import (
    SR,
    audio_check,
    build_audition_reel,
    lumina_master_bus,
    mix_layers,
    render_organic,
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

DEFAULT_TAKE_DIR = str(REPO_ROOT / "Captures" / "sfx_lumina_organic_retakes" / "take_3" / "world")
DEFAULT_REEL_WAV = str(REPO_ROOT / "Captures" / "sfx_lumina_organic_retakes" / "take_3" / "world_reel.wav")
DEFAULT_REEL_TXT = str(REPO_ROOT / "Captures" / "sfx_lumina_organic_retakes" / "take_3" / "world_reel.txt")
TMP_DIR = str(REPO_ROOT / "Captures" / "sfx_lumina_organic_retakes" / "tmp_world")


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


def _peak_eq(x: np.ndarray, fc: float, q: float = 1.0, gain_db: float = 0.0) -> np.ndarray:
    """RBJ peaking EQ helper for surgical body boost or boxy resonance cut."""
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or abs(gain_db) < 1e-4:
        return x
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(SR)
    alpha = np.sin(w0) / (2.0 * max(0.2, float(q)))
    b0, b1, b2 = 1.0 + alpha * a, -2.0 * np.cos(w0), 1.0 - alpha * a
    a0, a1, a2 = 1.0 + alpha / a, -2.0 * np.cos(w0), 1.0 - alpha / a
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, y).astype(np.float32)


def _scoop_boxy(x: np.ndarray, fc: float = 320.0, q: float = 1.0, cut_db: float = -4.5) -> np.ndarray:
    return _peak_eq(x, fc=fc, q=q, gain_db=cut_db)


def _trim_norm(
    x: np.ndarray,
    trim_db: float = -38.0,
    max_dur: float | None = None,
    fade_out: float = 0.018,
    gain: float = 1.0,
) -> np.ndarray:
    y = trim_dry(x, max_dur=max_dur, trim_db=trim_db, fade_out=fade_out, sr=SR)
    return _norm(y, gain=gain)


def _slice_window(
    x: np.ndarray,
    dur: float,
    start_frac: float = 0.0,
    start_ms: float = 6.0,
    end_ms: float = 40.0,
) -> np.ndarray:
    """Extract a clean duration window from a longer organic field/fire recording."""
    y = np.asarray(x, dtype=np.float64)
    n_target = max(16, int(round(float(dur) * SR)))
    if len(y) > n_target:
        i0 = min(len(y) - n_target, max(0, int(round(len(y) * float(start_frac)))))
        seg = y[i0 : i0 + n_target].copy()
    else:
        seg = y.copy()
    return _post_zero_edge(seg, start_ms=start_ms, end_ms=end_ms)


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


def _swirl_mod(sig: np.ndarray, cycles: float = 1.0, depth: float = 0.24) -> np.ndarray:
    """Apply smooth zero-seam periodic modulation across 3.0s for eerie wind/mist swirl."""
    y = np.asarray(sig, dtype=np.float64)
    n = len(y)
    t = np.arange(n, dtype=np.float64) / float(SR)
    mod = (1.0 - depth) + depth * (0.5 + 0.5 * np.sin(2.0 * np.pi * cycles * t / 3.0))
    return (y * mod).astype(np.float32)


def _wx_loop(
    layers: list[tuple[np.ndarray, float]],
    sub_boost_db: float,
    body_db: float,
    presence_db: float,
    peak_db: float = -16.0,
    hp_hz: float = 42.0,
    drive: float = 1.25,
) -> np.ndarray:
    """Build an exact 3.000s full-band seamless weather loop from pre-filtered organic Lumina beds."""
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


# ---------------------------------------------------------------------------
# Pure Organic/Fantasy World SFX Generators
# ---------------------------------------------------------------------------

def gen_step() -> np.ndarray:
    """Cohesive armored-leather dungeon stride on stone & gravel."""
    heel_stone = _norm(
        _lp(
            _trim_norm(render_organic("stride-concrete", size=0.84, punch=0.88), trim_db=-36.0, max_dur=0.14, fade_out=0.035),
            1650.0,
        ),
        0.80,
    )
    leather_loam = _norm(
        _bp(
            _trim_norm(render_organic("leather-boot-over-compacted-loam", size=0.82, punch=0.86), trim_db=-36.0, max_dur=0.13, fade_out=0.032),
            240.0,
            2800.0,
        ),
        0.68,
    )
    gravel_bite = _norm(
        _hp(
            _trim_norm(render_organic("gravel-footstep", size=0.84, punch=0.88, grit=0.68), trim_db=-36.0, max_dur=0.13, fade_out=0.032),
            1800.0,
        ),
        0.96,
    )
    weight_shift = _norm(
        _hp(
            _trim_norm(render_organic("brick-rubble-heel-to-toe-weight-shift", size=0.80, punch=0.84), trim_db=-36.0, max_dur=0.11, fade_out=0.028),
            1400.0,
        ),
        0.64,
    )
    heel_sub = sub_impact(dur=0.13, f0=106.0, f1=50.0, gain=0.62, tau=0.042)
    raw = mix_layers(
        (heel_stone, 0.000, 0.78),
        (heel_sub, 0.000, 0.65),
        (leather_loam, 0.002, 0.68),
        (gravel_bite, 0.004, 0.94),
        (weight_shift, 0.014, 0.64),
    )
    raw = _scoop_boxy(raw, fc=320.0, q=0.95, cut_db=-4.5)
    raw = _peak_eq(raw, fc=880.0, q=1.1, gain_db=-2.8)
    out = lumina_master_bus(
        raw,
        peak_db=-4.2,
        hp_hz=36.0,
        sub_boost_db=2.8,
        sub_fc=108.0,
        body_db=-1.2,
        presence_db=4.0,
        lp_hz=14500.0,
        drive=1.48,
        trim=True,
        max_dur=0.165,
        fade_out=0.032,
    )
    return _post_zero_edge(out)


def gen_node_hover() -> np.ndarray:
    """Delicate organic wood/felt/parchment war-table pin tick (-14 dB gentle UI hover)."""
    pin_click = _norm(
        _hp(_trim_norm(render_organic("map-table-pin-hover", punch=0.74, size=0.48), trim_db=-38.0, max_dur=0.065, fade_out=0.018), 1500.0),
        0.88,
    )
    felt_click = _norm(
        _hp(_trim_norm(render_organic("settings-focus-felt-tick", punch=0.68, size=0.44), trim_db=-38.0, max_dur=0.056, fade_out=0.016), 1900.0),
        0.58,
    )
    wood_body = _norm(
        _peak_eq(
            _bp(_trim_norm(render_organic("wooden-rune-select", punch=0.68, size=0.54), trim_db=-38.0, max_dur=0.065, fade_out=0.020), 140.0, 820.0),
            fc=350.0,
            q=1.1,
            gain_db=3.0,
        ),
        0.54,
    )
    parchment_graze = _norm(
        _hp(_trim_norm(render_organic("a-page-corner-unfolded", punch=0.70, size=0.45), trim_db=-38.0, max_dur=0.055, fade_out=0.016), 2800.0),
        0.26,
    )
    warm_thump = sub_impact(dur=0.058, f0=148.0, f1=96.0, gain=0.34, tau=0.018)
    raw = mix_layers(
        (pin_click, 0.000, 0.88),
        (felt_click, 0.002, 0.56),
        (wood_body, 0.000, 0.54),
        (parchment_graze, 0.004, 0.26),
        (warm_thump, 0.000, 0.36),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-14.0,
        hp_hz=45.0,
        sub_boost_db=1.6,
        sub_fc=135.0,
        body_db=1.8,
        presence_db=3.0,
        lp_hz=14000.0,
        drive=1.24,
        trim=True,
        max_dur=0.072,
        fade_out=0.018,
    )
    return _post_zero_edge(out)


def gen_floor_up() -> np.ndarray:
    """Dark-fantasy dungeon stair ascent: 3 crisp stone steps -> forged-iron gate & torch ignition (ZERO chimes)."""
    # Step 1 (t=0.00s)
    s1_body = _norm(
        _lp(_trim_norm(render_organic("stride-concrete", punch=0.88, size=0.84), trim_db=-36.0, max_dur=0.12, fade_out=0.028), 5200.0),
        0.74,
    )
    s1_toe = _norm(
        _hp(_trim_norm(render_organic("brick-rubble-careful-toe-placement", punch=0.86, size=0.80), trim_db=-36.0, max_dur=0.11, fade_out=0.026), 1600.0),
        0.72,
    )
    s1_grit = _norm(
        _hp(_trim_norm(render_organic("stride-gravel", punch=0.86, size=0.80), trim_db=-36.0, max_dur=0.11, fade_out=0.026), 1800.0),
        0.70,
    )
    sub_1 = sub_impact(dur=0.13, f0=98.0, f1=48.0, gain=0.46, tau=0.040)

    # Step 2 (t=0.135s, slightly brighter)
    s2_body = _norm(
        _lp(_trim_norm(render_organic("stride-concrete", punch=0.90, size=0.86, pitch_shift=1.5), trim_db=-36.0, max_dur=0.12, fade_out=0.028), 5600.0),
        0.82,
    )
    s2_grit = _norm(
        _hp(_trim_norm(render_organic("stride-gravel", punch=0.90, size=0.82, pitch_shift=1.5), trim_db=-36.0, max_dur=0.12, fade_out=0.028), 1800.0),
        0.82,
    )
    sub_2 = sub_impact(dur=0.14, f0=108.0, f1=52.0, gain=0.52, tau=0.044)

    # Step 3 (t=0.270s, commanding summit stride)
    s3_body = _norm(
        _lp(_trim_norm(render_organic("stride-concrete", punch=0.94, size=0.88, pitch_shift=3.0), trim_db=-36.0, max_dur=0.14, fade_out=0.032), 6000.0),
        0.88,
    )
    s3_toe = _norm(
        _hp(_trim_norm(render_organic("brick-rubble-careful-toe-placement", punch=0.94, size=0.84, pitch_shift=2.5), trim_db=-36.0, max_dur=0.13, fade_out=0.030), 1800.0),
        0.86,
    )
    sub_3 = sub_impact(dur=0.16, f0=118.0, f1=54.0, gain=0.58, tau=0.048)

    # Forged-iron gate latch + torch brazier ignition reveal (t=0.390s)
    iron_gate = _norm(
        _hp(_trim_norm(render_organic("closing-an-iron-stove-damper", punch=0.96, size=0.88), trim_db=-38.0, max_dur=0.26, fade_out=0.065), 650.0),
        0.92,
    )
    torch_flare = _norm(
        _hp(_slice_window(render_organic("fire-breathing-up-a-stone-chimney-flames-catching", punch=0.94, size=0.90), dur=0.34, start_frac=0.08, start_ms=10.0, end_ms=110.0), 1100.0),
        0.90,
    )
    apex_sub = sub_impact(dur=0.26, f0=106.0, f1=40.0, gain=0.64, tau=0.085)

    raw = mix_layers(
        (s1_body, 0.000, 0.72),
        (s1_toe, 0.002, 0.72),
        (s1_grit, 0.004, 0.70),
        (sub_1, 0.000, 0.46),
        (s2_body, 0.135, 0.80),
        (s2_grit, 0.137, 0.82),
        (sub_2, 0.135, 0.52),
        (s3_body, 0.270, 0.86),
        (s3_toe, 0.272, 0.86),
        (sub_3, 0.270, 0.58),
        (iron_gate, 0.390, 0.94),
        (torch_flare, 0.400, 0.92),
        (apex_sub, 0.390, 0.64),
    )
    raw = _scoop_boxy(raw, fc=340.0, q=0.95, cut_db=-3.5)
    out = lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=34.0,
        sub_boost_db=2.0,
        sub_fc=108.0,
        body_db=0.4,
        presence_db=5.2,
        lp_hz=14500.0,
        drive=1.48,
        trim=True,
        max_dur=0.74,
        fade_out=0.090,
    )
    return _post_zero_edge(out)


def gen_familiar() -> np.ndarray:
    """Mystical dark-fantasy spirit summon: airy staff/melee whoosh + shadow spell + glowing brazier ember shimmer."""
    whoosh = _trim_norm(
        render_organic("staff-sweep", punch=0.88, size=0.84),
        trim_db=-38.0,
        max_dur=0.26,
        fade_out=0.055,
        gain=0.78,
    )
    whoosh_air = _norm(
        _hp(_trim_norm(render_organic("staff-sweep", punch=0.90, size=0.82), trim_db=-38.0, max_dur=0.28, fade_out=0.065), 2200.0),
        0.56,
    )
    arc_swing = _norm(
        _hp(_trim_norm(render_organic("melee-swing", punch=0.86, size=0.82), trim_db=-38.0, max_dur=0.24, fade_out=0.055), 950.0),
        0.72,
    )
    shadow_cast = _trim_norm(
        render_organic("shadow-spell-cast", punch=0.88, size=0.84),
        trim_db=-40.0,
        max_dur=0.38,
        fade_out=0.095,
        gain=0.84,
    )
    ember_shimmer = _norm(
        _hp(_slice_window(render_organic("fire-in-a-sheltered-outdoor-brazier-flames-catching", punch=0.86, size=0.80), dur=0.36, start_frac=0.10, start_ms=12.0, end_ms=115.0), 2200.0),
        0.74,
    )
    rune_anchor = _norm(
        _bp(_trim_norm(render_organic("wooden-rune-select", punch=0.80, size=0.76), trim_db=-38.0, max_dur=0.14, fade_out=0.040), 220.0, 3200.0),
        0.62,
    )
    launch_sub = sub_impact(dur=0.22, f0=110.0, f1=45.0, gain=0.56, tau=0.072)
    raw = mix_layers(
        (whoosh, 0.000, 0.80),
        (whoosh_air, 0.000, 0.56),
        (arc_swing, 0.015, 0.72),
        (launch_sub, 0.000, 0.56),
        (shadow_cast, 0.042, 0.84),
        (rune_anchor, 0.115, 0.62),
        (ember_shimmer, 0.105, 0.74),
    )
    raw = _scoop_boxy(raw, fc=220.0, q=0.80, cut_db=-3.6)
    out = lumina_master_bus(
        raw,
        peak_db=-5.0,
        hp_hz=34.0,
        sub_boost_db=2.2,
        sub_fc=108.0,
        body_db=-0.6,
        presence_db=4.4,
        lp_hz=14500.0,
        drive=1.34,
        trim=True,
        max_dur=0.47,
        fade_out=0.095,
    )
    return _post_zero_edge(out)


def gen_recon() -> np.ndarray:
    """Commanding war-map reconnaissance: pouch clasp -> crisp 3-7 kHz parchment unfurl -> map marker & rune lock."""
    clasp_open = _norm(
        _hp(_trim_norm(render_organic("leather-pouch-clasp-opened", punch=0.90, size=0.76), trim_db=-38.0, max_dur=0.12, fade_out=0.028), 900.0),
        0.86,
    )
    launch_sub = sub_impact(dur=0.14, f0=102.0, f1=50.0, gain=0.52, tau=0.045)
    parchment_unfold = _norm(
        _peak_eq(
            _hp(_trim_norm(render_organic("a-page-corner-unfolded", fit_sec=0.32, punch=0.92, size=0.84), trim_db=-40.0, max_dur=0.32, fade_out=0.055), 950.0),
            fc=4200.0,
            q=0.70,
            gain_db=3.6,
        ),
        1.05,
    )
    page_turn = _norm(
        _peak_eq(
            _hp(_trim_norm(render_organic("book-page-turn", fit_sec=0.30, punch=0.90, size=0.82), trim_db=-40.0, max_dur=0.30, fade_out=0.050), 1100.0),
            fc=4600.0,
            q=0.70,
            gain_db=3.4,
        ),
        0.94,
    )
    marker_lock = _trim_norm(
        render_organic("map-table-marker-plant", punch=0.92, size=0.82),
        trim_db=-38.0,
        max_dur=0.15,
        fade_out=0.036,
        gain=0.90,
    )
    rune_lock = _trim_norm(
        render_organic("wooden-rune-select", punch=0.92, size=0.80),
        trim_db=-38.0,
        max_dur=0.14,
        fade_out=0.036,
        gain=0.86,
    )
    table_thud = sub_impact(dur=0.15, f0=100.0, f1=50.0, gain=0.60, tau=0.044)
    raw = mix_layers(
        (clasp_open, 0.000, 0.86),
        (launch_sub, 0.000, 0.52),
        (parchment_unfold, 0.022, 1.05),
        (page_turn, 0.048, 0.94),
        (marker_lock, 0.280, 0.90),
        (rune_lock, 0.292, 0.86),
        (table_thud, 0.280, 0.60),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.6,
        hp_hz=36.0,
        sub_boost_db=2.2,
        sub_fc=108.0,
        body_db=1.2,
        presence_db=5.8,
        lp_hz=14500.0,
        drive=1.70,
        trim=True,
        max_dur=0.49,
        fade_out=0.055,
    )
    return _post_zero_edge(out)


def gen_alert() -> np.ndarray:
    """Dark-fantasy ambush glint: steel parry + anvil strike + blade-on-timber + menacing wind/ember tail."""
    parry_shock = _trim_norm(
        render_organic("steel-parry-and-release", punch=0.98, size=0.84, grit=0.48),
        trim_db=-38.0,
        max_dur=0.25,
        fade_out=0.065,
        gain=0.94,
    )
    anvil_bite = _norm(
        _hp(_trim_norm(render_organic("blacksmith-anvil-strike", punch=0.96, size=0.82, pitch_shift=3.5), trim_db=-38.0, max_dur=0.22, fade_out=0.060), 1350.0),
        0.84,
    )
    blade_timber = _norm(
        _hp(_trim_norm(render_organic("blade-checks-on-timber", punch=0.96, size=0.80), trim_db=-38.0, max_dur=0.22, fade_out=0.055), 1100.0),
        0.82,
    )
    air_bite = _norm(
        _hp(_trim_norm(render_organic("duel-air-whistle", punch=0.92, size=0.78), trim_db=-38.0, max_dur=0.18, fade_out=0.055), 1600.0),
        0.64,
    )
    ember_tail = _norm(
        _hp(_slice_window(render_organic("fire-in-a-sheltered-outdoor-brazier-flames-catching", punch=0.88, size=0.76), dur=0.26, start_frac=0.08, start_ms=8.0, end_ms=90.0), 2200.0),
        0.68,
    )
    shock_sub = sub_impact(dur=0.18, f0=80.0, f1=42.0, gain=0.72, tau=0.052)
    raw = mix_layers(
        (parry_shock, 0.000, 0.92),
        (anvil_bite, 0.000, 0.84),
        (blade_timber, 0.006, 0.80),
        (air_bite, 0.012, 0.64),
        (ember_tail, 0.032, 0.70),
        (shock_sub, 0.000, 0.74),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.2,
        hp_hz=34.0,
        sub_boost_db=2.8,
        sub_fc=94.0,
        body_db=-0.2,
        presence_db=4.4,
        lp_hz=14500.0,
        drive=1.55,
        trim=True,
        max_dur=0.31,
        fade_out=0.070,
    )
    return _post_zero_edge(out)


def gen_chase_riser() -> np.ndarray:
    """Chest-building dark-fantasy tension: howling wind & sub pressure -> razor blade/chains/chimney embers."""
    dur = 0.68
    wind_swell = _shape_riser(
        _hp(_trim_norm(render_organic("howling-wind-loop", size=0.92, grit=0.48), trim_db=-44.0), 165.0),
        dur=dur,
        pow_curve=1.28,
    )
    whistle_draw = _shape_riser(
        _hp(_trim_norm(render_organic("duel-air-whistle", fit_sec=dur, punch=0.94, size=0.88), trim_db=-44.0), 1000.0),
        dur=dur,
        pow_curve=1.35,
    )
    blade_swish = _shape_riser(
        _hp(_trim_norm(render_organic("light-blade-swish", fit_sec=dur, punch=0.94, size=0.86), trim_db=-44.0), 1500.0),
        dur=dur,
        pow_curve=1.48,
    )
    chain_tension = _shape_riser(
        _hp(_trim_norm(render_organic("chain-rattle-short", fit_sec=dur, punch=0.94, size=0.84), trim_db=-42.0), 2000.0),
        dur=dur,
        pow_curve=1.58,
    )
    fire_surge = _shape_riser(
        _hp(_slice_window(render_organic("fire-breathing-up-a-stone-chimney-flames-catching", punch=0.92, size=0.88), dur=0.58, start_frac=0.06, start_ms=10.0, end_ms=30.0), 1800.0),
        dur=0.58,
        pow_curve=1.45,
    )
    pressure = sub_riser(dur=0.66, f0=38.0, f1=136.0, gain=0.62)
    raw = mix_layers(
        (wind_swell, 0.000, 0.74),
        (whistle_draw, 0.000, 0.96),
        (blade_swish, 0.025, 0.94),
        (chain_tension, 0.055, 0.92),
        (fire_surge, 0.090, 0.92),
        (pressure, 0.000, 0.64),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.6,
        hp_hz=32.0,
        sub_boost_db=2.2,
        sub_fc=95.0,
        body_db=0.4,
        presence_db=5.5,
        lp_hz=14500.0,
        drive=1.54,
        trim=False,
        max_dur=dur,
        fade_out=0.020,
    )
    return _post_zero_edge(out)


def gen_chase_hit() -> np.ndarray:
    """Colossal monster-lunge slam: concussion + rock impact + melee-swing body bridge + howling-wind lunge."""
    concussion = _trim_norm(
        render_organic("close-concussion-wave", punch=1.0, size=0.98, grit=0.55),
        trim_db=-40.0,
        max_dur=0.47,
        fade_out=0.070,
        gain=0.82,
    )
    rock_slam = _trim_norm(
        render_organic("rock-pile-impact", punch=1.0, size=0.96, grit=0.52),
        trim_db=-40.0,
        max_dur=0.47,
        fade_out=0.075,
        gain=0.78,
    )
    melee_bridge = _norm(
        _bp(_trim_norm(render_organic("melee-swing", punch=0.98, size=0.92), trim_db=-38.0, max_dur=0.28, fade_out=0.065), 220.0, 950.0),
        0.90,
    )
    claw_crack = _norm(
        _hp(_trim_norm(render_organic("armor-break-dry-crack-and-scrape", punch=1.0, size=0.92), trim_db=-38.0, max_dur=0.20, fade_out=0.045), 1700.0),
        0.96,
    )
    slash_bite = _norm(
        _hp(_trim_norm(render_organic("steel-parry-and-release", punch=1.0, size=0.92), trim_db=-38.0, max_dur=0.15, fade_out=0.035), 2000.0),
        0.95,
    )
    chain_whip = _norm(
        _hp(_trim_norm(render_organic("chain-rattle-short", punch=0.98, size=0.86), trim_db=-38.0, max_dur=0.15, fade_out=0.040), 2500.0),
        0.72,
    )
    wind_lunge = _norm(
        _hp(_slice_window(render_organic("howling-wind-loop", size=0.94, grit=0.55), dur=0.28, start_frac=0.15, start_ms=8.0, end_ms=110.0), 480.0),
        0.64,
    )
    chest_boom = sub_impact(dur=0.44, f0=116.0, f1=30.0, gain=0.60, tau=0.135)
    raw = mix_layers(
        (concussion, 0.000, 0.72),
        (rock_slam, 0.000, 0.66),
        (melee_bridge, 0.000, 0.88),
        (slash_bite, 0.000, 0.96),
        (claw_crack, 0.004, 1.00),
        (chain_whip, 0.008, 0.78),
        (wind_lunge, 0.020, 0.66),
        (chest_boom, 0.000, 0.62),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=30.0,
        sub_boost_db=2.6,
        sub_fc=95.0,
        body_db=1.4,
        presence_db=5.0,
        lp_hz=14500.0,
        drive=1.68,
        trim=True,
        max_dur=0.48,
        fade_out=0.065,
    )
    return _post_zero_edge(out)


def gen_caught() -> np.ndarray:
    """Predator ambush tackle/snare: flesh + bone-crunch + belt/harness tension + iron damper snap + chains."""
    flesh_hit = _trim_norm(
        render_organic("flesh-impact", punch=0.98, size=0.92),
        trim_db=-40.0,
        max_dur=0.35,
        fade_out=0.070,
        gain=0.84,
    )
    crunch = _trim_norm(
        render_organic("bone-crunch", punch=0.96, size=0.90, grit=0.62),
        trim_db=-38.0,
        max_dur=0.30,
        fade_out=0.055,
        gain=0.90,
    )
    scrape = _norm(
        _hp(_trim_norm(render_organic("armor-break-dry-crack-and-scrape", punch=0.98, size=0.90), trim_db=-38.0, max_dur=0.36, fade_out=0.070), 1700.0),
        0.96,
    )
    buckle_snap = _trim_norm(
        render_organic("belt-buckle-under-tension", punch=0.96, size=0.86),
        trim_db=-38.0,
        max_dur=0.26,
        fade_out=0.060,
        gain=0.86,
    )
    harness_pull = _norm(
        _hp(_trim_norm(render_organic("harness-strap-pulled-through-ring", punch=0.94, size=0.84), trim_db=-38.0, max_dur=0.32, fade_out=0.075), 1100.0),
        0.80,
    )
    iron_clamp = _norm(
        _hp(_trim_norm(render_organic("closing-an-iron-stove-damper", punch=0.96, size=0.88), trim_db=-38.0, max_dur=0.30, fade_out=0.070), 1600.0),
        0.84,
    )
    chain_snare = _norm(
        _hp(_trim_norm(render_organic("chain-rattle-short", punch=0.96, size=0.84), trim_db=-40.0, max_dur=0.36, fade_out=0.080), 2100.0),
        0.78,
    )
    ambush_sub = sub_impact(dur=0.52, f0=82.0, f1=34.0, gain=0.72, tau=0.175)
    raw = mix_layers(
        (flesh_hit, 0.000, 0.84),
        (crunch, 0.000, 0.88),
        (scrape, 0.004, 0.96),
        (buckle_snap, 0.008, 0.84),
        (harness_pull, 0.012, 0.78),
        (iron_clamp, 0.016, 0.84),
        (chain_snare, 0.020, 0.78),
        (ambush_sub, 0.000, 0.72),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=30.0,
        sub_boost_db=3.0,
        sub_fc=92.0,
        body_db=1.4,
        presence_db=4.8,
        lp_hz=14500.0,
        drive=1.65,
        trim=True,
        max_dur=0.56,
        fade_out=0.085,
    )
    return _post_zero_edge(out)


def gen_lost() -> np.ndarray:
    """Stealth vanish into dungeon shadows: extended 0.52s cloak & dying crosswind tail + staff sweep + chain."""
    cloak_billow = _norm(
        _hp(_trim_norm(render_organic("canopy-cloth-gathered-on-ground", fit_sec=0.52, size=0.82, punch=0.84), trim_db=-42.0, max_dur=0.52, fade_out=0.130), 1200.0),
        0.96,
    )
    burlap_rasp = _norm(
        _peak_eq(
            _hp(_trim_norm(render_organic("burlap-feed-sack-open", size=0.80, punch=0.82), trim_db=-42.0, max_dur=0.46, fade_out=0.115), 1500.0),
            fc=4200.0,
            q=0.75,
            gain_db=-1.2,
        ),
        0.82,
    )
    wind_recede = _norm(
        _bp(_slice_window(render_organic("crosswind-at-a-bridge-flagstaff-wind-dying-away", size=0.82, grit=0.34), dur=0.52, start_frac=0.36, start_ms=16.0, end_ms=140.0), 850.0, 4200.0),
        0.64,
    )
    receding_sweep = _norm(
        _lp(_trim_norm(render_organic("staff-sweep", size=0.80, punch=0.76), trim_db=-42.0, max_dur=0.40, fade_out=0.125), 4200.0),
        0.72,
    )
    chain_settle = _norm(
        _hp(_trim_norm(render_organic("chain-pulled-slowly-through-a-ring", size=0.76), trim_db=-40.0, max_dur=0.30, fade_out=0.080), 1900.0),
        0.58,
    )
    settle_sub = sub_impact(dur=0.38, f0=85.0, f1=36.0, gain=0.52, tau=0.125)
    raw = mix_layers(
        (receding_sweep, 0.000, 0.72),
        (cloak_billow, 0.015, 0.96),
        (wind_recede, 0.025, 0.64),
        (burlap_rasp, 0.028, 0.82),
        (chain_settle, 0.060, 0.58),
        (settle_sub, 0.000, 0.52),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-4.8,
        hp_hz=34.0,
        sub_boost_db=2.0,
        sub_fc=100.0,
        body_db=0.4,
        presence_db=4.8,
        lp_hz=14500.0,
        drive=1.42,
        trim=True,
        max_dur=0.56,
        fade_out=0.110,
    )
    return _post_zero_edge(out)


def gen_lure_set() -> np.ndarray:
    """Crisp organic leather-buckle & wooden snare placement (push pres_2k5_10k into 22-30%)."""
    halter_fasten = _norm(
        _hp(_trim_norm(render_organic("leather-halter-buckle-fasten", punch=0.94, size=0.78), trim_db=-38.0, max_dur=0.16, fade_out=0.036), 1400.0),
        0.96,
    )
    belt_tension = _norm(
        _hp(_trim_norm(render_organic("belt-buckle-under-tension", punch=0.94, size=0.78), trim_db=-38.0, max_dur=0.16, fade_out=0.036), 1600.0),
        0.92,
    )
    plant = _norm(
        _scoop_boxy(
            _hp(_trim_norm(render_organic("map-table-marker-plant", punch=0.90, size=0.76), trim_db=-38.0, max_dur=0.14, fade_out=0.032), 220.0),
            fc=340.0,
            q=0.85,
            cut_db=-5.0,
        ),
        0.74,
    )
    twig_click = _norm(
        _hp(_trim_norm(render_organic("dry-branch-snap", punch=0.94, size=0.72), trim_db=-38.0, max_dur=0.09, fade_out=0.024), 2400.0),
        0.88,
    )
    gravel_settle = _norm(
        _hp(_trim_norm(render_organic("loose-gravel-landing", punch=0.88, size=0.74), trim_db=-38.0, max_dur=0.14, fade_out=0.036), 1800.0),
        0.78,
    )
    lock_thump = sub_impact(dur=0.14, f0=110.0, f1=48.0, gain=0.56, tau=0.044)
    raw = mix_layers(
        (halter_fasten, 0.000, 0.92),
        (belt_tension, 0.022, 0.88),
        (plant, 0.068, 0.74),
        (lock_thump, 0.068, 0.56),
        (twig_click, 0.072, 0.84),
        (gravel_settle, 0.088, 0.74),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=36.0,
        sub_boost_db=2.0,
        sub_fc=110.0,
        body_db=-0.4,
        presence_db=4.8,
        lp_hz=14500.0,
        drive=1.55,
        trim=True,
        max_dur=0.25,
        fade_out=0.036,
    )
    return _post_zero_edge(out)


def gen_lure_hit() -> np.ndarray:
    """Full bait-snare impact: landing thud + trestle crack + leather flex + branch snap + 0.30s gravel scatter."""
    throw_thud = _norm(
        _lp(_trim_norm(render_organic("two-foot-landing", punch=0.94, size=0.82), trim_db=-36.0, max_dur=0.16, fade_out=0.038), 2400.0),
        0.82,
    )
    trestle_crack = _norm(
        _hp(_trim_norm(render_organic("charred-wood-trestle-first-piece-gives-way", punch=0.98, size=0.84), trim_db=-38.0, max_dur=0.24, fade_out=0.055), 900.0),
        0.92,
    )
    leather_snap = _norm(
        _hp(_trim_norm(render_organic("leather-strap-flex", punch=0.94, size=0.78), trim_db=-38.0, max_dur=0.18, fade_out=0.045), 1400.0),
        0.78,
    )
    twig_snap = _norm(
        _hp(_trim_norm(render_organic("dry-branch-snap", punch=0.98, size=0.82), trim_db=-38.0, max_dur=0.22, fade_out=0.045), 1400.0),
        0.98,
    )
    wood_split = _norm(
        _hp(_trim_norm(render_organic("birch-kindling-splitting", punch=0.98, size=0.82), trim_db=-38.0, max_dur=0.22, fade_out=0.045), 1800.0),
        0.94,
    )
    gravel_scatter = _norm(
        _hp(_trim_norm(render_organic("loose-gravel-landing", punch=0.90, size=0.82), trim_db=-40.0, max_dur=0.28, fade_out=0.065), 1800.0),
        0.84,
    )
    trap_sub = sub_impact(dur=0.22, f0=105.0, f1=46.0, gain=0.56, tau=0.064)
    raw = mix_layers(
        (throw_thud, 0.000, 0.80),
        (trap_sub, 0.000, 0.56),
        (trestle_crack, 0.002, 0.92),
        (leather_snap, 0.004, 0.78),
        (twig_snap, 0.002, 0.98),
        (wood_split, 0.008, 0.92),
        (gravel_scatter, 0.040, 0.84),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=34.0,
        sub_boost_db=2.2,
        sub_fc=110.0,
        body_db=1.6,
        presence_db=4.8,
        lp_hz=14500.0,
        drive=1.80,
        trim=True,
        max_dur=0.33,
        fade_out=0.048,
    )
    return _post_zero_edge(out)


def gen_crumble() -> np.ndarray:
    """Heavy boulder/masonry rubble collapse with crushing stone weight AND sharp fracture cracks."""
    stage1_rock = _trim_norm(
        render_organic("rock-pile-impact", punch=0.98, size=0.94, pitch_shift=1.5),
        trim_db=-38.0,
        max_dur=0.45,
        fade_out=0.070,
        gain=0.88,
    )
    brick_drop = _norm(
        _lp(_hp(_trim_norm(render_organic("brick-rubble-drop-landing-and-recovery", punch=0.96, size=0.90), trim_db=-38.0, max_dur=0.48, fade_out=0.080), 1200.0), 6800.0),
        0.84,
    )
    gravel_burst = _norm(
        _lp(_hp(_trim_norm(render_organic("loose-gravel-landing", punch=0.96, size=0.88), trim_db=-38.0, max_dur=0.42, fade_out=0.075), 1600.0), 6200.0),
        0.78,
    )
    trestle_crack = _norm(
        _hp(_trim_norm(render_organic("charred-wood-trestle-first-piece-gives-way", punch=0.96, size=0.88), trim_db=-38.0, max_dur=0.40, fade_out=0.070), 1200.0),
        0.80,
    )
    shards = _norm(
        _lp(_hp(_trim_norm(render_organic("masonry-rubble-settling", punch=0.98, size=0.90), trim_db=-38.0, max_dur=0.55, fade_out=0.085), 1400.0), 6500.0),
        0.82,
    )
    stage2_hit = _trim_norm(
        render_organic("rock-pile-impact", punch=1.00, size=0.98, pitch_shift=-2.0),
        trim_db=-38.0,
        max_dur=0.56,
        fade_out=0.090,
        gain=0.94,
    )
    rubble_slide = _norm(
        _hp(_trim_norm(render_organic("stone-rubble-slide-after-collapse", punch=0.94, size=0.95, fit_sec=0.85), trim_db=-40.0, max_dur=0.84, fade_out=0.095), 320.0),
        0.78,
    )
    sub_1 = sub_impact(dur=0.30, f0=94.0, f1=42.0, gain=0.60, tau=0.090)
    sub_2 = sub_impact(dur=0.36, f0=86.0, f1=34.0, gain=0.62, tau=0.115)
    raw = mix_layers(
        (stage1_rock, 0.000, 0.88),
        (sub_1, 0.000, 0.60),
        (brick_drop, 0.000, 0.84),
        (gravel_burst, 0.004, 0.78),
        (trestle_crack, 0.008, 0.80),
        (shards, 0.000, 0.82),
        (stage2_hit, 0.215, 0.94),
        (sub_2, 0.215, 0.62),
        (rubble_slide, 0.040, 0.78),
        (shards, 0.225, 0.82),
        (gravel_burst, 0.235, 0.76),
    )
    raw = _scoop_boxy(raw, fc=260.0, q=0.85, cut_db=-3.6)
    out = lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=32.0,
        sub_boost_db=3.5,
        sub_fc=95.0,
        body_db=-0.6,
        presence_db=3.6,
        lp_hz=14500.0,
        drive=1.56,
        trim=True,
        max_dur=0.88,
        fade_out=0.085,
    )
    return _post_zero_edge(out)


def gen_sink() -> np.ndarray:
    """Suffocating dungeon bog/mire plunge: deep mire pull + wet surface squelch & splatter in 2.5-6 kHz."""
    sludge_body = _norm(
        _peak_eq(
            _bp(_trim_norm(render_organic("stride-mud", punch=0.96, size=0.94), trim_db=-38.0, max_dur=0.58, fade_out=0.090), 150.0, 1200.0),
            fc=280.0,
            q=0.85,
            gain_db=3.4,
        ),
        0.90,
    )
    mud_squelch = _norm(
        _peak_eq(
            _bp(_trim_norm(render_organic("mud-squelch-footstep", punch=0.98, size=0.92), trim_db=-38.0, max_dur=0.52, fade_out=0.085), 180.0, 5800.0),
            fc=3200.0,
            q=0.75,
            gain_db=3.2,
        ),
        0.96,
    )
    mud_splatter_hi = _norm(
        _hp(_trim_norm(render_organic("mud-squelch-footstep", punch=0.98, size=0.90), trim_db=-38.0, max_dur=0.45, fade_out=0.080), 1800.0),
        0.96,
    )
    puddle_splat = _norm(
        _hp(_trim_norm(render_organic("shallow-puddles-drop-landing-and-recovery", punch=0.96, size=0.88), trim_db=-38.0, max_dur=0.50, fade_out=0.085), 1800.0),
        0.96,
    )
    burst = _norm(
        _lp(_trim_norm(render_organic("shallow-water-burst", punch=0.92, size=0.90, fit_sec=0.62), trim_db=-40.0, max_dur=0.62, fade_out=0.085), 5500.0),
        0.72,
    )
    dive = _norm(
        _lp(_trim_norm(render_organic("dive-breaks-the-surface", punch=0.94, size=0.92, fit_sec=0.80), trim_db=-40.0, max_dur=0.80, fade_out=0.095), 5200.0),
        0.74,
    )
    stone_slip = _norm(
        _bp(_trim_norm(render_organic("stone-rubble-slide-after-collapse", punch=0.88, size=0.86, fit_sec=0.66), trim_db=-38.0, max_dur=0.66, fade_out=0.095), 220.0, 1200.0),
        0.72,
    )
    mire_spray = _norm(
        _bp(_trim_norm(render_organic("shallow-water-burst", punch=0.94, size=0.86, fit_sec=0.48), trim_db=-38.0, max_dur=0.48, fade_out=0.080), 2000.0, 6200.0),
        0.92,
    )
    plunge_sub = sub_impact(dur=0.52, f0=96.0, f1=29.0, gain=0.58, tau=0.160)
    raw = mix_layers(
        (sludge_body, 0.000, 0.90),
        (mud_squelch, 0.004, 0.96),
        (mud_splatter_hi, 0.006, 0.96),
        (puddle_splat, 0.010, 0.96),
        (plunge_sub, 0.000, 0.58),
        (burst, 0.000, 0.72),
        (mire_spray, 0.014, 0.92),
        (stone_slip, 0.035, 0.72),
        (dive, 0.020, 0.74),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-3.2,
        hp_hz=32.0,
        sub_boost_db=2.0,
        sub_fc=102.0,
        body_db=2.6,
        presence_db=5.6,
        lp_hz=14000.0,
        drive=1.76,
        trim=True,
        max_dur=0.84,
        fade_out=0.090,
    )
    return _post_zero_edge(out)


def _gen_radar_n(level: int) -> np.ndarray:
    """Unified escalating predator-heartbeat / wooden-rune / ember / steel danger-sense family."""
    if level == 1:
        # Level 1: Warm chest heartbeat throb + crisp wooden rune + ember crackle (pres ~18-22%, rms ~-19 dB)
        throb_sub = sub_impact(dur=0.14, f0=86.0, f1=44.0, gain=0.54, tau=0.046)
        rune_tap = _trim_norm(
            render_organic("wooden-rune-select", punch=0.84, size=0.70),
            trim_db=-38.0,
            max_dur=0.11,
            fade_out=0.030,
            gain=0.76,
        )
        ember_crackle = _norm(
            _peak_eq(
                _hp(_slice_window(render_organic("ember-bed-under-damp-kindling-flames-catching", punch=0.90, size=0.74), dur=0.15, start_frac=0.08, start_ms=3.0, end_ms=42.0), 2200.0),
                fc=3600.0,
                q=0.75,
                gain_db=2.8,
            ),
            1.08,
        )
        raw = mix_layers(
            (throb_sub, 0.000, 0.54),
            (rune_tap, 0.000, 0.76),
            (ember_crackle, 0.004, 1.08),
        )
        out = lumina_master_bus(
            raw,
            peak_db=-6.0,
            hp_hz=36.0,
            sub_boost_db=1.2,
            sub_fc=102.0,
            body_db=0.4,
            presence_db=6.0,
            lp_hz=14500.0,
            drive=1.60,
            trim=True,
            max_dur=0.18,
            fade_out=0.042,
        )
        return _post_zero_edge(out)

    if level == 2:
        # Level 2: Tighter double-beat heartbeat + leather flex + ember + controlled steel micro-shiver
        sub_a = sub_impact(dur=0.12, f0=98.0, f1=50.0, gain=0.58, tau=0.040)
        sub_b = sub_impact(dur=0.11, f0=106.0, f1=54.0, gain=0.52, tau=0.034)
        rune_tap = _trim_norm(
            render_organic("wooden-rune-select", punch=0.88, size=0.72, pitch_shift=1.5),
            trim_db=-38.0,
            max_dur=0.10,
            fade_out=0.028,
            gain=0.72,
        )
        leather_snap = _norm(
            _hp(_trim_norm(render_organic("leather-strap-flex", punch=0.92, size=0.74), trim_db=-38.0, max_dur=0.11, fade_out=0.030), 1600.0),
            0.78,
        )
        steel_shiver = _norm(
            _bp(_trim_norm(render_organic("steel-parry-and-release", punch=0.92, size=0.72), trim_db=-38.0, max_dur=0.070, fade_out=0.022), 2500.0, 6800.0),
            0.46,
        )
        chain_shiver = _norm(
            _bp(_trim_norm(render_organic("chain-rattle-short", punch=0.92, size=0.72), trim_db=-38.0, max_dur=0.10, fade_out=0.028), 2200.0, 7000.0),
            0.66,
        )
        ember_bite = _norm(
            _hp(_slice_window(render_organic("ember-bed-under-damp-kindling-flames-catching", punch=0.90, size=0.74), dur=0.12, start_frac=0.18, start_ms=3.0, end_ms=38.0), 2200.0),
            0.96,
        )
        raw = mix_layers(
            (sub_a, 0.000, 0.58),
            (rune_tap, 0.000, 0.72),
            (leather_snap, 0.002, 0.78),
            (steel_shiver, 0.008, 0.46),
            (chain_shiver, 0.016, 0.66),
            (sub_b, 0.080, 0.52),
            (ember_bite, 0.082, 0.96),
        )
        out = lumina_master_bus(
            raw,
            peak_db=-5.0,
            hp_hz=36.0,
            sub_boost_db=1.8,
            sub_fc=108.0,
            body_db=0.4,
            presence_db=4.8,
            lp_hz=14500.0,
            drive=1.54,
            trim=True,
            max_dur=0.21,
            fade_out=0.042,
        )
        return _post_zero_edge(out)

    # Level 3: Urgent double-beat heartbeat + controlled steel glint (target pres ~28-32%) + ember + chain tension
    sub_a = sub_impact(dur=0.10, f0=114.0, f1=54.0, gain=0.58, tau=0.034)
    sub_b = sub_impact(dur=0.12, f0=118.0, f1=58.0, gain=0.62, tau=0.038)
    rune_tap = _trim_norm(
        render_organic("wooden-rune-select", punch=0.90, size=0.74, pitch_shift=3.0),
        trim_db=-38.0,
        max_dur=0.09,
        fade_out=0.024,
        gain=0.70,
    )
    steel_glint_1 = _norm(
        _bp(_trim_norm(render_organic("steel-parry-and-release", punch=0.94, size=0.76), trim_db=-38.0, max_dur=0.075, fade_out=0.022), 2400.0, 6200.0),
        0.58,
    )
    steel_glint_2 = _norm(
        _bp(_trim_norm(render_organic("steel-parry-and-release", punch=0.96, size=0.78, pitch_shift=1.5), trim_db=-38.0, max_dur=0.095, fade_out=0.030), 2400.0, 6200.0),
        0.62,
    )
    chain_bite = _norm(
        _bp(_trim_norm(render_organic("chain-rattle-short", punch=0.96, size=0.76), trim_db=-38.0, max_dur=0.11, fade_out=0.030), 2200.0, 6400.0),
        0.64,
    )
    ember_flare = _norm(
        _hp(_slice_window(render_organic("ember-bed-under-damp-kindling-flames-catching", punch=0.94, size=0.78), dur=0.13, start_frac=0.22, start_ms=3.0, end_ms=40.0), 2200.0),
        0.68,
    )
    gravel_scrape = _norm(
        _bp(_trim_norm(render_organic("stride-gravel", punch=0.92, size=0.76), trim_db=-38.0, max_dur=0.11, fade_out=0.030), 2200.0, 6000.0),
        0.52,
    )
    raw = mix_layers(
        (sub_a, 0.000, 0.58),
        (rune_tap, 0.000, 0.70),
        (steel_glint_1, 0.002, 0.58),
        (gravel_scrape, 0.004, 0.52),
        (sub_b, 0.068, 0.62),
        (steel_glint_2, 0.068, 0.62),
        (chain_bite, 0.070, 0.64),
        (ember_flare, 0.072, 0.68),
    )
    out = lumina_master_bus(
        raw,
        peak_db=-4.0,
        hp_hz=36.0,
        sub_boost_db=1.8,
        sub_fc=110.0,
        body_db=0.4,
        presence_db=2.8,
        lp_hz=14000.0,
        drive=1.48,
        trim=True,
        max_dur=0.24,
        fade_out=0.042,
    )
    return _post_zero_edge(out)


def gen_wx_fog() -> np.ndarray:
    """3.000s seamless loop: haunted dungeon tunnel wind + lifted cold swirling mist air (pres ~16-20%)."""
    tunnel = render_organic("wind-along-an-empty-tunnel-loop", size=0.84)
    howl = render_organic("howling-wind-loop", size=0.82)
    corridor_breath = _swirl_mod(
        _peak_eq(_bp(render_organic("empty-stable-in-a-light-wind-loop", size=0.78), 350.0, 6200.0), fc=3200.0, q=0.75, gain_db=3.2),
        cycles=1.0,
        depth=0.32,
    )
    mist_air = _swirl_mod(
        _peak_eq(_hp(render_organic("fine-drizzle-loop", size=0.74), 2100.0), fc=3800.0, q=0.75, gain_db=3.8),
        cycles=1.0,
        depth=0.30,
    )
    cavern_drip = _tile_crossfade(_hp(render_organic("water-drops-from-spout", size=0.72), 1600.0), min_sec=4.0, xf_sec=0.45)
    return _wx_loop(
        [
            (tunnel, 0.66),
            (howl, 0.34),
            (corridor_breath, 0.56),
            (mist_air, 0.66),
            (cavern_drip, 0.16),
        ],
        sub_boost_db=0.4,
        body_db=0.2,
        presence_db=4.8,
        peak_db=-16.0,
        hp_hz=42.0,
        drive=1.22,
    )


def gen_wx_sand() -> np.ndarray:
    """3.000s seamless loop: warm sandstone canyon gust + breathing desert dust saltation."""
    canyon = _peak_eq(render_organic("narrow-sandstone-canyon-after-dusk-loop", size=0.84), fc=360.0, q=0.85, gain_db=3.0)
    grass_sand = _lp(render_organic("dry-grass-wind-loop", size=0.78, grit=0.45), 6800.0)
    dust_whirl = _tile_crossfade(_lp(render_organic("dust-whirl-across-dry-soil", size=0.76, grit=0.40), 7500.0), min_sec=4.0, xf_sec=0.45)
    saltation = _swirl_mod(
        _tile_crossfade(_bp(render_organic("sand-gust-across-tile", size=0.75, grit=0.45), 2800.0, 6500.0), min_sec=4.0, xf_sec=0.42),
        cycles=1.0,
        depth=0.22,
    )
    return _wx_loop(
        [
            (canyon, 0.62),
            (grass_sand, 0.72),
            (dust_whirl, 0.54),
            (saltation, 0.40),
        ],
        sub_boost_db=1.4,
        body_db=1.6,
        presence_db=2.2,
        peak_db=-16.0,
        hp_hz=42.0,
        drive=1.24,
    )


def gen_wx_snow() -> np.ndarray:
    """3.000s seamless loop: biting alpine crest whistle (1.2-2.6 kHz) + crystalline powdery snow shimmer."""
    crest = _peak_eq(render_organic("high-mountain-crest-air-loop", size=0.82), fc=1800.0, q=1.1, gain_db=3.6)
    treeline = render_organic("alpine-treeline-after-dusk-loop", size=0.78)
    snow_drift = _tile_crossfade(_hp(render_organic("snow-sliding-off-a-roof", size=0.78), 1800.0), min_sec=4.0, xf_sec=0.42)
    icy_shimmer = _hp(render_organic("rain-in-leaves-loop", size=0.74), 3200.0)
    return _wx_loop(
        [
            (crest, 0.78),
            (treeline, 0.44),
            (snow_drift, 0.68),
            (icy_shimmer, 0.34),
        ],
        sub_boost_db=0.2,
        body_db=-0.4,
        presence_db=3.8,
        peak_db=-15.8,
        hp_hz=46.0,
        drive=1.24,
    )


def gen_wx_hail() -> np.ndarray:
    """3.000s seamless loop: stone-and-timber medieval hailstorm & freezing rain on bare branches."""
    hail_pave = _scoop_boxy(render_organic("hail-on-pavement-loop", size=0.82, punch=0.84), fc=460.0, q=0.75, cut_db=-4.8)
    gale_bed = _scoop_boxy(render_organic("coastal-gale-loop", size=0.82), fc=420.0, q=0.80, cut_db=-3.2)
    ice_snap_hi = _hp(render_organic("freezing-rain-on-bare-branches-loop", size=0.82, punch=0.84), 2200.0)
    canopy_pelting = _hp(render_organic("rain-in-leaves-loop", size=0.78, punch=0.82), 2400.0)
    return _wx_loop(
        [
            (hail_pave, 0.76),
            (gale_bed, 0.64),
            (ice_snap_hi, 0.66),
            (canopy_pelting, 0.48),
        ],
        sub_boost_db=1.8,
        body_db=-0.4,
        presence_db=3.8,
        peak_db=-16.0,
        hp_hz=40.0,
        drive=1.34,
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
