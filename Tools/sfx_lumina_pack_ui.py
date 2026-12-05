"""Lumina SFX Studio Generator for Pack `ui` (24 clips).

Lumina SFX UI — Weighty Tactile Mechanics, Dice, Wire, Drawers & Coins.
Built 100% from `Captures/sfx_trial/lumina-sfx/` recipes layered for crisp
theatrical game-feel (ケレン味) and tight sub-bass body (重低音), mastered
through `sfx_lumina_master.py` at 44,100 Hz mono PCM_16.
"""

from __future__ import annotations

import argparse
import os
import sys
from typing import Callable

import numpy as np
from scipy.signal import sosfilt

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_ROOT = os.path.dirname(TOOLS_DIR)
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

import sfx_lumina_master as m  # noqa: E402

SR = m.SR
DEFAULT_TAKE = 3
TMP_DIR = os.path.join(PROJECT_ROOT, "Captures", "sfx_lumina_retakes", "tmp_ui")

CLIP_NAMES: tuple[str, ...] = (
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
)

# Simple in-memory cache so shared base Lumina renders aren't invoked redundantly.
_RENDER_CACHE: dict[tuple[object, ...], np.ndarray] = {}


def _lumina(
    recipe_id: str,
    *,
    punch: float | None = None,
    size: float | None = None,
    grit: float | None = None,
    speed: float | None = None,
    pitch_shift: float | None = None,
    fit_sec: float | None = None,
    space: str = "dry",
    wetness: float = 0.0,
    trim: bool = True,
    max_dur: float | None = None,
) -> np.ndarray:
    """Render and optionally trim a dry Lumina catalog recipe (cached per take)."""
    key = (
        recipe_id,
        punch,
        size,
        grit,
        speed,
        pitch_shift,
        fit_sec,
        space,
        wetness,
        trim,
        max_dur,
    )
    if key in _RENDER_CACHE:
        return _RENDER_CACHE[key].copy()

    sig = m.render_lumina(
        recipe_id,
        punch=punch,
        size=size,
        grit=grit,
        speed=speed,
        pitch_shift=pitch_shift,
        fit_sec=fit_sec,
        space=space,
        wetness=wetness,
    )
    if trim:
        sig = m.trim_dry(sig, max_dur=max_dur, trim_db=-44.0, fade_out=0.015, sr=SR)
    elif max_dur is not None:
        max_n = max(1, int(round(max_dur * SR)))
        sig = sig[:max_n]
    _RENDER_CACHE[key] = sig
    return sig.copy()


def _slice_around_peak(
    x: np.ndarray,
    pre_sec: float = 0.018,
    dur_sec: float | None = None,
    fade_out: float = 0.018,
) -> np.ndarray:
    """Extract a tight transient-aligned slice centered just before the peak."""
    arr = np.asarray(x, dtype=np.float32)
    if len(arr) < 16:
        return arr
    pk_idx = int(np.argmax(np.abs(arr)))
    start = max(0, pk_idx - int(round(pre_sec * SR)))
    out = arr[start:].copy()
    if dur_sec is not None:
        n = max(8, int(round(dur_sec * SR)))
        out = out[:n]
    return m.trim_dry(out, max_dur=dur_sec, trim_db=-46.0, fade_out=fade_out, sr=SR)


def _slice_window(
    x: np.ndarray,
    start_sec: float,
    dur_sec: float,
    fade_in: float = 0.002,
    fade_out: float = 0.020,
) -> np.ndarray:
    """Slice a specific time window from a longer recording with clean tapers."""
    arr = np.asarray(x, dtype=np.float64)
    i0 = max(0, min(len(arr) - 8, int(round(start_sec * SR))))
    i1 = min(len(arr), i0 + max(8, int(round(dur_sec * SR))))
    out = arr[i0:i1].copy()
    n_in = min(len(out) // 4, max(2, int(round(fade_in * SR))))
    if n_in > 2:
        t = np.linspace(0.0, np.pi, n_in, dtype=np.float64)
        out[:n_in] *= 0.5 * (1.0 - np.cos(t))
    n_out = min(len(out) // 2, max(4, int(round(fade_out * SR))))
    if n_out > 2:
        t = np.linspace(0.0, np.pi, n_out, dtype=np.float64)
        out[-n_out:] *= 0.5 * (1.0 + np.cos(t))
    return out.astype(np.float32)


def _norm_peak(x: np.ndarray, target_peak: float = 0.85) -> np.ndarray:
    """Normalize a transient-heavy layer by peak before mixing."""
    arr = np.asarray(x, dtype=np.float64)
    pk = float(np.max(np.abs(arr))) if len(arr) else 0.0
    if pk < 1e-9:
        return arr.astype(np.float32)
    return (arr * (target_peak / pk)).astype(np.float32)


def _rbj_high_shelf(
    x: np.ndarray,
    fc: float,
    gain_db: float,
    slope: float = 0.85,
    sr: int = SR,
) -> np.ndarray:
    """RBJ Audio EQ Cookbook high-shelf biquad for crisp clarity and air."""
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= sr * 0.48:
        return y.astype(np.float32)
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(sr)
    cos_w0 = np.cos(w0)
    sin_w0 = np.sin(w0)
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

    sos = np.array(
        [[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]],
        dtype=np.float64,
    )
    return sosfilt(sos, y).astype(np.float32)


def _sculpt_eq(
    x: np.ndarray,
    *,
    lom_cut_fc: float = 340.0,
    lom_cut_q: float = 0.85,
    lom_cut_db: float = 0.0,
    him_cut_fc: float = 1200.0,
    him_cut_db: float = 0.0,
    shelf_fc: float = 4000.0,
    shelf_db: float = 0.0,
    air_fc: float = 7500.0,
    air_db: float = 0.0,
) -> np.ndarray:
    """Pre-mastering surgical EQ: scoop boxy LoM/HiM mud and open clarity/air."""
    y = np.asarray(x, dtype=np.float64)
    if abs(lom_cut_db) > 1e-4:
        y = m._rbj_peaking(y, lom_cut_fc, q=lom_cut_q, gain_db=lom_cut_db, sr=SR)
    if abs(him_cut_db) > 1e-4:
        y = m._rbj_peaking(y, him_cut_fc, q=0.90, gain_db=him_cut_db, sr=SR)
    if abs(shelf_db) > 1e-4:
        y = _rbj_high_shelf(y, shelf_fc, shelf_db, slope=0.85, sr=SR).astype(np.float64)
    if abs(air_db) > 1e-4:
        y = _rbj_high_shelf(y, air_fc, air_db, slope=0.90, sr=SR).astype(np.float64)
    return y.astype(np.float32)


# ---------------------------------------------------------------------------
# Individual Clip Builders (All 24 UI Pack Clips)
# ---------------------------------------------------------------------------

def build_ui_hover() -> np.ndarray:
    """Refined brushed-vellum/micro-jewel tactile tick (~0.055s, -8.0 dB peak)."""
    felt = _norm_peak(_lumina("settings-focus-felt-tick", punch=0.82, size=0.65, pitch_shift=-1.0, max_dur=0.050))
    jewel = _norm_peak(_lumina("stylus-tip-on-tablet-glass", punch=0.80, size=0.60, max_dur=0.052))
    shutter = _norm_peak(_lumina("camera-shutter-button-press", punch=0.75, size=0.60, pitch_shift=-2.5, max_dur=0.048))
    soft_touch = m.sub_impact(dur=0.036, f0=125.0, f1=92.0, gain=0.14, tau=0.012, sr=SR)
    raw = m.mix_layers((felt, 0.0, 0.90), (jewel, 0.0, 0.65), (shutter, 0.001, 0.35), (soft_touch, 0.0, 1.0))
    raw = _sculpt_eq(raw, lom_cut_fc=380.0, lom_cut_db=-2.0, shelf_fc=4200.0, shelf_db=2.0, air_fc=7500.0, air_db=2.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-8.0,
        hp_hz=65.0,
        sub_boost_db=2.2,
        sub_fc=125.0,
        body_db=2.2,
        presence_db=1.8,
        lp_hz=16500.0,
        drive=1.30,
        max_dur=0.055,
        fade_out=0.014,
    )


def build_ui_click() -> np.ndarray:
    """Razor-sharp tactile ivory/steel switch click + tight chest weight (~0.095s)."""
    mech = _norm_peak(_lumina("mechanical-ui-click", punch=0.92, size=0.75, grit=0.20, pitch_shift=-1.0, max_dur=0.088))
    alum = _norm_peak(_lumina("aluminum-plate-keyboard-key-down", punch=0.95, size=0.72, pitch_shift=1.5, max_dur=0.075))
    chip = _norm_peak(_lumina("armor-chip-confirms-contact", punch=0.94, size=0.72, max_dur=0.082))
    down = _norm_peak(_lumina("menu-selection-firm-downclick", punch=0.92, size=0.75, pitch_shift=-2.0, max_dur=0.082))
    sub = m.sub_impact(dur=0.075, f0=124.0, f1=54.0, gain=0.34, tau=0.025, sr=SR)
    raw = m.mix_layers(
        (alum, 0.0, 0.92),
        (chip, 0.0, 0.85),
        (mech, 0.0, 0.92),
        (down, 0.001, 0.78),
        (sub, 0.0, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-3.5, him_cut_fc=1150.0, him_cut_db=-1.5, shelf_fc=3400.0, shelf_db=2.0, air_fc=7500.0, air_db=1.2)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.5,
        hp_hz=45.0,
        sub_boost_db=3.2,
        sub_fc=118.0,
        body_db=1.2,
        presence_db=2.0,
        lp_hz=16500.0,
        drive=1.42,
        max_dur=0.095,
        fade_out=0.018,
    )


def build_ui_confirm() -> np.ndarray:
    """Two-stage mechanical steel/ivory latch double-click + full lock resonance (~0.255s)."""
    latch1 = _norm_peak(_lumina("settings-apply-overcentre-latch", punch=0.94, size=0.72, max_dur=0.14))
    chip = _norm_peak(_lumina("armor-chip-confirms-contact", punch=0.95, size=0.72, max_dur=0.11))
    latch2 = _norm_peak(_lumina("arcade-revolver-prop-cylinder-latches-shut", punch=0.95, size=0.74, pitch_shift=2.0, fit_sec=0.14))
    parry = _norm_peak(_lumina("parry-confirmed-by-a-sharp-stop", punch=0.95, size=0.70, pitch_shift=1.0, max_dur=0.17))
    brass_ping = _norm_peak(_slice_window(_lumina("spent-brass-prop-bounces-on-concrete", punch=0.85, pitch_shift=-2.0, trim=False), 0.0, 0.17))
    sub = m.sub_impact(dur=0.16, f0=120.0, f1=48.0, gain=0.38, tau=0.052, sr=SR)
    raw = m.mix_layers(
        (latch1, 0.0, 1.00),
        (chip, 0.0, 0.90),
        (latch2, 0.052, 1.00),
        (parry, 0.054, 0.82),
        (brass_ping, 0.062, 0.68),
        (sub, 0.050, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=320.0, lom_cut_db=-2.2, him_cut_fc=900.0, him_cut_db=3.0, shelf_fc=3400.0, shelf_db=2.2, air_fc=7500.0, air_db=1.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-2.2,
        hp_hz=40.0,
        sub_boost_db=3.0,
        sub_fc=115.0,
        body_db=1.5,
        presence_db=2.2,
        lp_hz=16500.0,
        drive=1.60,
        max_dur=0.255,
        fade_out=0.026,
    )


def build_ui_cancel() -> np.ndarray:
    """Grounded mechanical spring-return unlatch: crisp two-step detent + air snap (~0.19s)."""
    step1 = _norm_peak(_lumina("tactile-mechanical-keyboard-key-down", punch=0.90, size=0.75, pitch_shift=-2.5, max_dur=0.07))
    cork = _norm_peak(_lumina("settings-toggle-off-cork", punch=0.88, size=0.78, pitch_shift=-2.0, max_dur=0.12))
    step2 = _norm_peak(_lumina("settings-tab-walnut-detent", punch=0.90, size=0.78, pitch_shift=-4.0, max_dur=0.11))
    latch = _norm_peak(_lumina("small-door-latch-close", punch=0.88, size=0.78, pitch_shift=-3.5, max_dur=0.13))
    sub = m.sub_impact(dur=0.11, f0=116.0, f1=64.0, gain=0.25, tau=0.034, sr=SR)
    raw = m.mix_layers(
        (step1, 0.0, 1.00),
        (cork, 0.012, 0.90),
        (step2, 0.056, 1.00),
        (latch, 0.058, 0.72),
        (sub, 0.054, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-4.0, shelf_fc=3400.0, shelf_db=2.0, air_fc=6000.0, air_db=3.8)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=42.0,
        sub_boost_db=2.8,
        sub_fc=115.0,
        body_db=1.2,
        presence_db=2.2,
        lp_hz=17000.0,
        drive=1.42,
        max_dur=0.190,
        fade_out=0.022,
    )


def build_ui_error() -> np.ndarray:
    """Heavy mechanical lock-jam / dry metallic clank-rattle two-beat dissonant deadbolt stop (~0.25s)."""
    jam = _norm_peak(_lumina("latch-jammed-by-grit", punch=0.94, size=0.78, max_dur=0.18))
    chain_raw = _lumina("door-chain-latch-slide", punch=0.92, trim=False)
    chain = _norm_peak(m.pitch_shift_resample(_slice_window(chain_raw, 0.0, 0.16), -2.0, sr=SR))
    lock_scrape = _norm_peak(_slice_around_peak(_lumina("key-turn-in-lock", punch=0.92, size=0.78, trim=False), pre_sec=0.012, dur_sec=0.12))
    snap1 = _norm_peak(_lumina("binder-ring-mechanism-spring-snap-shut", punch=0.94, size=0.78, pitch_shift=-2.5, max_dur=0.10))
    snap2 = _norm_peak(_lumina("binder-ring-mechanism-spring-snap-shut", punch=0.94, size=0.80, pitch_shift=-4.5, max_dur=0.10))
    clamp = _norm_peak(_lumina("workbench-clamp-tightened", punch=0.94, size=0.80, pitch_shift=-3.5, max_dur=0.14))
    sub1 = m.sub_impact(dur=0.088, f0=102.0, f1=54.0, gain=0.22, tau=0.028, sr=SR)
    sub2 = m.sub_impact(dur=0.125, f0=88.0, f1=44.0, gain=0.30, tau=0.040, sr=SR)
    raw = m.mix_layers(
        (snap1, 0.0, 0.95),
        (chain, 0.002, 1.00),
        (jam, 0.012, 0.88),
        (lock_scrape, 0.088, 0.85),
        (snap2, 0.092, 0.95),
        (clamp, 0.095, 1.00),
        (sub1, 0.0, 1.0),
        (sub2, 0.092, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-4.2, him_cut_fc=1650.0, him_cut_db=3.8, shelf_fc=3200.0, shelf_db=2.0, air_fc=7500.0, air_db=1.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=42.0,
        sub_boost_db=2.4,
        sub_fc=112.0,
        body_db=1.2,
        presence_db=2.2,
        lp_hz=15500.0,
        drive=1.52,
        max_dur=0.250,
        fade_out=0.025,
    )


def build_ui_open() -> np.ndarray:
    """Crisp mechanical unlatch punch + brief airy panel glide tail (~0.23s)."""
    unfold = _norm_peak(_lumina("accordion-panel-unfolds", punch=0.88, size=0.75, fit_sec=0.20))
    metal = _norm_peak(_lumina("brushed-metal-panel-reveal", punch=0.85, size=0.74, fit_sec=0.22))
    glide_raw = _lumina("door-chain-latch-slide", punch=0.82, trim=False)
    glide = _norm_peak(m.pitch_shift_resample(_slice_window(glide_raw, 0.02, 0.16), 3.0, sr=SR))
    latch = _norm_peak(_slice_around_peak(_lumina("wooden-chest-latch-release", punch=0.88, pitch_shift=2.5, trim=False), pre_sec=0.014, dur_sec=0.12))
    sub = m.sub_impact(dur=0.12, f0=108.0, f1=52.0, gain=0.26, tau=0.038, sr=SR)
    raw = m.mix_layers(
        (latch, 0.0, 0.85),
        (unfold, 0.006, 1.08),
        (metal, 0.012, 0.90),
        (glide, 0.035, 0.50),
        (sub, 0.006, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=360.0, lom_cut_db=-3.5, shelf_fc=4000.0, shelf_db=2.2, air_fc=7500.0, air_db=1.8)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=38.0,
        sub_boost_db=3.0,
        sub_fc=115.0,
        body_db=1.5,
        presence_db=2.2,
        lp_hz=16500.0,
        drive=1.48,
        max_dur=0.230,
        fade_out=0.028,
    )


def build_ui_close() -> np.ndarray:
    """Crisp mechanical slide-shut + brass latch catch + panel body (~0.19s, ~-18.4 dB RMS)."""
    fold = _norm_peak(_lumina("accordion-panel-folds-away", punch=0.88, size=0.76, fit_sec=0.17))
    slide_raw = _lumina("door-chain-latch-slide", punch=0.86, trim=False)
    slide = _norm_peak(m.pitch_shift_resample(_slice_window(slide_raw, 0.0, 0.12), 1.0, sr=SR))
    latch = _norm_peak(_lumina("small-door-latch-close", punch=0.92, size=0.76, pitch_shift=-1.0, max_dur=0.14))
    brass = _norm_peak(_lumina("settings-toggle-engage-brass", punch=0.92, size=0.74, pitch_shift=1.0, max_dur=0.10))
    sub = m.sub_impact(dur=0.13, f0=114.0, f1=48.0, gain=0.33, tau=0.044, sr=SR)
    raw = m.mix_layers(
        (fold, 0.0, 1.05),
        (slide, 0.005, 0.65),
        (latch, 0.068, 1.05),
        (brass, 0.072, 0.90),
        (sub, 0.068, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=520.0, lom_cut_db=2.2, shelf_fc=3500.0, shelf_db=2.0, air_fc=7500.0, air_db=1.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-2.5,
        hp_hz=38.0,
        sub_boost_db=3.2,
        sub_fc=115.0,
        body_db=2.0,
        presence_db=2.0,
        lp_hz=16500.0,
        drive=1.65,
        max_dur=0.190,
        fade_out=0.022,
    )


def build_ui_tab() -> np.ndarray:
    """Crisp high-frequency cardstock/brass tab flick over tight 105 Hz detent tap (~0.105s)."""
    whip = _norm_peak(_lumina("tracing-paper-whip-cut", punch=0.90, size=0.62, pitch_shift=2.0, fit_sec=0.095))
    tip = _norm_peak(_lumina("settings-subtab-porcelain-tip", punch=0.92, size=0.60, pitch_shift=1.0, max_dur=0.085))
    walnut = _norm_peak(_lumina("settings-tab-walnut-detent", punch=0.92, size=0.68, pitch_shift=2.0, max_dur=0.095))
    page = _norm_peak(_slice_around_peak(_lumina("book-page-turn", punch=0.88, pitch_shift=4.0, trim=False), pre_sec=0.010, dur_sec=0.090))
    sub = m.sub_impact(dur=0.065, f0=128.0, f1=72.0, gain=0.25, tau=0.020, sr=SR)
    raw = m.mix_layers(
        (tip, 0.0, 0.95),
        (whip, 0.0, 0.82),
        (walnut, 0.0, 0.85),
        (page, 0.004, 0.68),
        (sub, 0.0, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=360.0, lom_cut_db=-5.5, him_cut_fc=1200.0, him_cut_db=-1.5, shelf_fc=3600.0, shelf_db=2.2, air_fc=7500.0, air_db=1.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.5,
        hp_hz=45.0,
        sub_boost_db=2.6,
        sub_fc=120.0,
        body_db=0.8,
        presence_db=2.2,
        lp_hz=16500.0,
        drive=1.35,
        max_dur=0.105,
        fade_out=0.016,
    )


def build_wire() -> np.ndarray:
    """DICE BOUND signature! Electromechanical plug-in click-snap (~0.135s). [Critic 9/10 preserved]"""
    cyl = _norm_peak(_lumina("arcade-revolver-prop-cylinder-latches-shut", punch=0.95, size=0.78, grit=0.35, fit_sec=0.13, pitch_shift=1.0))
    chip = _norm_peak(_lumina("armor-chip-confirms-contact", punch=0.95, size=0.75, grit=0.25, max_dur=0.12))
    mag = _norm_peak(_lumina("inventory-magnet-seat", punch=0.92, size=0.72, fit_sec=0.12))
    mech = _norm_peak(_lumina("mechanical-ui-click", punch=0.92, size=0.72, pitch_shift=2.5, max_dur=0.09))
    sub = m.sub_impact(dur=0.095, f0=142.0, f1=48.0, gain=0.28, tau=0.028, sr=SR)
    raw = m.mix_layers(
        (mech, 0.0, 0.85),
        (cyl, 0.0, 1.15),
        (chip, 0.002, 1.10),
        (mag, 0.008, 0.90),
        (sub, 0.004, 1.0),
    )
    return m.lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=36.0,
        sub_boost_db=3.6,
        sub_fc=122.0,
        body_db=2.4,
        presence_db=3.6,
        lp_hz=15500.0,
        drive=1.55,
        max_dur=0.135,
        fade_out=0.018,
    )


def build_decide() -> np.ndarray:
    """Heroic RPG bolt/latch commit + bridged 700-1800 Hz brass/stone body + chest punch (~0.245s)."""
    latch = _norm_peak(_lumina("armored-target-defeated-panel-latch", punch=0.95, size=0.80, grit=0.30, fit_sec=0.22))
    cyl = _norm_peak(_lumina("arcade-revolver-prop-cylinder-latches-shut", punch=0.95, size=0.76, grit=0.25, fit_sec=0.17))
    parry = _norm_peak(_lumina("parry-confirmed-by-a-sharp-stop", punch=0.95, size=0.70, pitch_shift=1.0, max_dur=0.18))
    clamp = _norm_peak(_lumina("workbench-clamp-tightened", punch=0.94, size=0.76, max_dur=0.16))
    brass_tail = _norm_peak(_slice_window(_lumina("spent-brass-prop-bounces-on-concrete", punch=0.85, pitch_shift=-3.0, trim=False), 0.0, 0.19))
    sub = m.sub_impact(dur=0.18, f0=124.0, f1=44.0, gain=0.36, tau=0.056, sr=SR)
    raw = m.mix_layers(
        (cyl, 0.0, 0.92),
        (latch, 0.0, 1.00),
        (parry, 0.006, 0.85),
        (clamp, 0.008, 0.85),
        (brass_tail, 0.015, 0.60),
        (sub, 0.006, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=320.0, lom_cut_db=-1.8, him_cut_fc=1150.0, him_cut_db=3.2, shelf_fc=3200.0, shelf_db=2.0, air_fc=7500.0, air_db=1.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-2.5,
        hp_hz=36.0,
        sub_boost_db=3.2,
        sub_fc=115.0,
        body_db=1.5,
        presence_db=2.0,
        lp_hz=16500.0,
        drive=1.55,
        max_dur=0.245,
        fade_out=0.025,
    )


def _build_dice_variant(variant: int) -> np.ndarray:
    """Crisp ivory/hardwood dice clacks & bounces with natural wood-ivory body (3 distinct variants)."""
    porcelain_skit = _lumina("porcelain-lid-skitter", punch=0.92, size=0.70, trim=False)
    hit_a = _norm_peak(_slice_window(porcelain_skit, 0.028, 0.055, fade_in=0.001, fade_out=0.014))
    hit_b = _norm_peak(_slice_window(porcelain_skit, 0.095, 0.055, fade_in=0.001, fade_out=0.014))
    porc_tip = _norm_peak(_lumina("settings-subtab-porcelain-tip", punch=0.92, size=0.65, max_dur=0.065))
    walnut = _norm_peak(_lumina("settings-tab-walnut-detent", punch=0.92, size=0.72, max_dur=0.080))
    chip = _norm_peak(_lumina("armor-chip-confirms-contact", punch=0.90, size=0.70, max_dur=0.065))
    bounce = _norm_peak(_lumina("table-tennis-ball-short-bounce-run", punch=0.90, size=0.72, pitch_shift=-6.5, max_dur=0.23))

    if variant == 1:
        # Dice 1: Crisp double-facet strike + warm wood-and-ivory body + 2-bounce settle (0.225s)
        c1 = m.pitch_shift_resample(hit_a, -1.5, sr=SR)
        c2 = m.pitch_shift_resample(porc_tip, 1.0, sr=SR)
        c3 = m.pitch_shift_resample(hit_b, 0.5, sr=SR)
        w1 = m.pitch_shift_resample(walnut, -1.0, sr=SR)
        sub1 = m.sub_impact(dur=0.078, f0=112.0, f1=58.0, gain=0.34, tau=0.024, sr=SR)
        sub2 = m.sub_impact(dur=0.052, f0=122.0, f1=68.0, gain=0.16, tau=0.016, sr=SR)
        raw = m.mix_layers(
            (c1, 0.0, 0.96),
            (w1, 0.0, 0.96),
            (chip, 0.002, 0.55),
            (bounce, 0.010, 0.54),
            (c2, 0.078, 0.72),
            (c3, 0.140, 0.52),
            (sub1, 0.0, 1.0),
            (sub2, 0.078, 1.0),
        )
        raw = _sculpt_eq(raw, lom_cut_fc=420.0, lom_cut_db=-1.2, him_cut_fc=900.0, him_cut_db=1.8, shelf_fc=3600.0, shelf_db=1.5, air_fc=7500.0, air_db=1.2)
        dur = 0.225
        pk_db, drv = -2.8, 1.44
    elif variant == 2:
        # Dice 2: Signature crisp triple-tumble + restored ivory body + +1.5 dB RMS (0.235s)
        c1 = m.pitch_shift_resample(porc_tip, 2.0, sr=SR)
        c2 = m.pitch_shift_resample(hit_a, 1.0, sr=SR)
        c3 = m.pitch_shift_resample(hit_b, 2.5, sr=SR)
        w1 = m.pitch_shift_resample(walnut, 1.0, sr=SR)
        b_hi = m.pitch_shift_resample(bounce, 1.5, sr=SR)
        sub1 = m.sub_impact(dur=0.082, f0=110.0, f1=56.0, gain=0.34, tau=0.026, sr=SR)
        sub2 = m.sub_impact(dur=0.052, f0=124.0, f1=66.0, gain=0.18, tau=0.016, sr=SR)
        raw = m.mix_layers(
            (c1, 0.0, 0.95),
            (w1, 0.002, 1.00),
            (b_hi, 0.005, 0.62),
            (c2, 0.056, 0.80),
            (c3, 0.128, 0.58),
            (c1, 0.175, 0.34),
            (sub1, 0.0, 1.0),
            (sub2, 0.056, 1.0),
        )
        raw = _sculpt_eq(raw, lom_cut_fc=480.0, lom_cut_db=2.5, him_cut_fc=950.0, him_cut_db=1.5, shelf_fc=4200.0, shelf_db=1.2, air_fc=7000.0, air_db=1.2)
        dur = 0.235
        pk_db, drv = -2.2, 1.55
    else:
        # Dice 3: Pre-roll tap + deep hardwood tray slam + warm 300-650 Hz resonance (0.250s)
        c1 = m.pitch_shift_resample(hit_a, -3.5, sr=SR)
        c2 = m.pitch_shift_resample(porc_tip, -1.5, sr=SR)
        c3 = m.pitch_shift_resample(hit_b, -2.0, sr=SR)
        w1 = m.pitch_shift_resample(walnut, -2.5, sr=SR)
        b_lo = m.pitch_shift_resample(bounce, -1.5, sr=SR)
        sub1 = m.sub_impact(dur=0.092, f0=108.0, f1=54.0, gain=0.36, tau=0.028, sr=SR)
        sub2 = m.sub_impact(dur=0.056, f0=118.0, f1=64.0, gain=0.17, tau=0.017, sr=SR)
        raw = m.mix_layers(
            (c2, 0.0, 0.65),
            (c1, 0.018, 0.96),
            (w1, 0.018, 0.96),
            (chip, 0.020, 0.60),
            (b_lo, 0.032, 0.55),
            (c2, 0.088, 0.78),
            (c3, 0.156, 0.56),
            (c2, 0.202, 0.32),
            (sub1, 0.018, 1.0),
            (sub2, 0.088, 1.0),
        )
        raw = _sculpt_eq(raw, lom_cut_fc=450.0, lom_cut_db=2.2, him_cut_fc=900.0, him_cut_db=1.5, shelf_fc=3400.0, shelf_db=1.6, air_fc=7500.0, air_db=1.5)
        dur = 0.250
        pk_db, drv = -2.8, 1.44

    return m.lumina_master_bus(
        raw,
        peak_db=pk_db,
        hp_hz=40.0,
        sub_boost_db=2.8,
        sub_fc=115.0,
        body_db=2.0,
        presence_db=1.8,
        lp_hz=16500.0,
        drive=drv,
        max_dur=dur,
        fade_out=0.022,
    )


def build_dice_1() -> np.ndarray:
    return _build_dice_variant(1)


def build_dice_2() -> np.ndarray:
    return _build_dice_variant(2)


def build_dice_3() -> np.ndarray:
    return _build_dice_variant(3)


def build_gui_in() -> np.ndarray:
    """Weighted mechanical HUD panel slide-in + authoritative 65-120 Hz lock-in chest slam (~0.46s)."""
    reveal = _norm_peak(_lumina("brushed-metal-panel-reveal", punch=0.84, size=0.76, fit_sec=0.38))
    drawer = _norm_peak(_lumina("steel-drawer-open", punch=0.82, size=0.80, fit_sec=0.40))
    lock_cyl = _norm_peak(_lumina("arcade-revolver-prop-cylinder-latches-shut", punch=0.95, size=0.76, fit_sec=0.17))
    lock_detent = _norm_peak(_lumina("small-door-latch-close", punch=0.95, size=0.72, max_dur=0.13))
    lock_sharp = _norm_peak(_lumina("parry-confirmed-by-a-sharp-stop", punch=0.94, size=0.70, max_dur=0.14))
    riser = m.sub_riser(dur=0.27, f0=48.0, f1=118.0, gain=0.24, sr=SR)
    hit = m.sub_impact(dur=0.17, f0=118.0, f1=40.0, gain=0.42, tau=0.052, sr=SR)
    raw = m.mix_layers(
        (reveal, 0.0, 1.12),
        (drawer, 0.010, 0.88),
        (riser, 0.0, 1.0),
        (lock_cyl, 0.262, 1.15),
        (lock_detent, 0.266, 0.95),
        (lock_sharp, 0.268, 0.85),
        (hit, 0.265, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=320.0, lom_cut_db=-2.5, shelf_fc=3600.0, shelf_db=3.0, air_fc=7500.0, air_db=2.0)
    return m.lumina_master_bus(
        raw,
        peak_db=-2.5,
        hp_hz=34.0,
        sub_boost_db=3.8,
        sub_fc=115.0,
        body_db=1.5,
        presence_db=3.2,
        lp_hz=16500.0,
        drive=1.48,
        max_dur=0.460,
        fade_out=0.032,
    )


def build_gui_out() -> np.ndarray:
    """Weighted mechanical HUD panel slide-out + tiny unhook click + smooth airy tail (~0.39s)."""
    unhook = _norm_peak(_lumina("tactile-mechanical-keyboard-key-down", punch=0.90, size=0.70, pitch_shift=2.0, max_dur=0.06))
    pull = _norm_peak(_lumina("brushed-metal-pull-away", punch=0.86, size=0.76, fit_sec=0.36))
    shut = _norm_peak(_lumina("steel-drawer-shut", punch=0.86, size=0.80, fit_sec=0.34))
    latch = _norm_peak(_lumina("small-door-latch-close", punch=0.90, size=0.76, pitch_shift=-1.0, max_dur=0.14))
    hit = m.sub_impact(dur=0.14, f0=112.0, f1=42.0, gain=0.24, tau=0.040, sr=SR)
    raw = m.mix_layers(
        (unhook, 0.008, 0.85),
        (pull, 0.0, 1.15),
        (shut, 0.015, 0.90),
        (latch, 0.190, 1.00),
        (hit, 0.190, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=320.0, lom_cut_db=-2.5, shelf_fc=3800.0, shelf_db=2.5, air_fc=7500.0, air_db=2.0)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.5,
        hp_hz=36.0,
        sub_boost_db=2.8,
        sub_fc=115.0,
        body_db=1.5,
        presence_db=3.0,
        lp_hz=16500.0,
        drive=1.42,
        max_dur=0.390,
        fade_out=0.068,
    )


def _coin_pool() -> dict[str, np.ndarray]:
    """Render and normalize 100% real recorded Lumina coin building blocks."""
    brass = _lumina("spent-brass-prop-bounces-on-concrete", punch=0.88, size=0.65, trim=False)
    brass_ping = _norm_peak(_slice_window(brass, 0.0, 0.14, fade_in=0.001, fade_out=0.040))
    brass_tail = _norm_peak(_slice_window(brass, 0.04, 0.22, fade_in=0.003, fade_out=0.055))
    jingle = _norm_peak(_slice_window(_lumina("key-ring-jingle", punch=0.82, size=0.60, trim=False), 0.04, 0.18, fade_in=0.004, fade_out=0.050))
    return {
        "index": _norm_peak(_lumina("coin-counter-coin-index", punch=0.90, size=0.65, max_dur=0.11)),
        "release": _norm_peak(_lumina("coin-counter-change-release", punch=0.90, size=0.72, max_dur=0.15)),
        "batch": _norm_peak(_lumina("coin-counter-count-batch", punch=0.88, size=0.68, max_dur=0.28)),
        "settle": _norm_peak(_lumina("coin-counter-payout-settle", punch=0.85, size=0.74, max_dur=0.23)),
        "pile": _norm_peak(_lumina("coin-pile-drop", punch=0.88, size=0.70, max_dur=1.05)),
        "purse": _norm_peak(_lumina("coins-swept-into-a-purse", punch=0.85, size=0.70, max_dur=0.80)),
        "keys_wood": _norm_peak(_lumina("keys-set-down-on-wood", punch=0.85, size=0.72, max_dur=0.25)),
        "brass_ping": brass_ping,
        "brass_tail": brass_tail,
        "jingle": jingle,
    }


def build_coin_few_1() -> np.ndarray:
    """2-3 dense gold coin clinks + leather-table thump + ringing gold body (~0.42s)."""
    c = _coin_pool()
    c_hi1 = m.pitch_shift_resample(c["index"], 3.0, sr=SR)
    c_hi2 = m.pitch_shift_resample(c["index"], 5.5, sr=SR)
    ping1 = m.pitch_shift_resample(c["brass_ping"], 2.0, sr=SR)
    ping2 = m.pitch_shift_resample(c["brass_tail"], 3.5, sr=SR)
    thump = m.sub_impact(dur=0.095, f0=132.0, f1=64.0, gain=0.28, tau=0.028, sr=SR)
    raw = m.mix_layers(
        (c["index"], 0.0, 1.05),
        (ping1, 0.002, 0.72),
        (c_hi1, 0.078, 1.00),
        (ping2, 0.082, 0.70),
        (c_hi2, 0.165, 0.72),
        (c["jingle"], 0.170, 0.16),
        (c["settle"], 0.155, 0.78),
        (thump, 0.0, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-1.5, him_cut_fc=1650.0, him_cut_db=3.5, shelf_fc=3500.0, shelf_db=1.2, air_fc=7500.0, air_db=-1.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-2.2,
        hp_hz=42.0,
        sub_boost_db=2.8,
        sub_fc=125.0,
        body_db=1.8,
        presence_db=2.2,
        lp_hz=12200.0,
        drive=1.52,
        max_dur=0.420,
        fade_out=0.045,
    )


def build_coin_few_2() -> np.ndarray:
    """Heavier 2-3 gold coin clinks with 120ms golden shimmer decay & air sparkle (~0.48s)."""
    c = _coin_pool()
    c_lo = m.pitch_shift_resample(c["index"], -1.5, sr=SR)
    ping_gold = m.pitch_shift_resample(c["brass_tail"], 3.5, sr=SR)
    jingle_hi = m.pitch_shift_resample(c["jingle"], 2.0, sr=SR)
    sub = m.sub_impact(dur=0.105, f0=120.0, f1=48.0, gain=0.22, tau=0.032, sr=SR)
    raw = m.mix_layers(
        (c["release"], 0.0, 1.00),
        (c["index"], 0.055, 0.95),
        (c_lo, 0.125, 0.95),
        (ping_gold, 0.128, 0.82),
        (jingle_hi, 0.145, 0.40),
        (c["batch"], 0.150, 0.72),
        (c["keys_wood"], 0.175, 0.45),
        (sub, 0.0, 1.0),
    )
    raw = _sculpt_eq(raw, him_cut_fc=1200.0, him_cut_db=-2.0, shelf_fc=3600.0, shelf_db=2.5, air_fc=6200.0, air_db=2.8)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.5,
        hp_hz=40.0,
        sub_boost_db=2.6,
        sub_fc=120.0,
        body_db=1.5,
        presence_db=3.0,
        lp_hz=17000.0,
        drive=1.35,
        max_dur=0.480,
        fade_out=0.060,
    )


def build_coin_pour_1() -> np.ndarray:
    """1.00s accelerating gold coin swell -> 80-130 Hz settle thump at 0.74s -> 2 bright clinks."""
    c = _coin_pool()
    pile_lo = m.pitch_shift_resample(c["pile"], -2.0, sr=SR)
    purse_hi = m.pitch_shift_resample(c["purse"], 2.0, sr=SR)
    clink_a = m.pitch_shift_resample(c["index"], 4.5, sr=SR)
    clink_b = m.pitch_shift_resample(c["index"], 6.5, sr=SR)
    ping_a = m.pitch_shift_resample(c["brass_ping"], 3.0, sr=SR)
    ping_b = m.pitch_shift_resample(c["brass_ping"], 5.5, sr=SR)

    raw = m.mix_layers(
        (c["release"], 0.0, 0.80),
        (c["purse"], 0.02, 0.65),
        (c["pile"], 0.14, 0.85),
        (pile_lo, 0.24, 0.78),
        (purse_hi, 0.34, 0.80),
        (c["batch"], 0.42, 0.75),
        (c["index"], 0.50, 0.68),
        (clink_a, 0.59, 0.72),
        (c["batch"], 0.64, 0.80),
        # Heavy pouch/chest settle thump at 0.74s
        (c["settle"], 0.72, 1.00),
        (m.sub_impact(dur=0.16, f0=126.0, f1=68.0, gain=0.34, tau=0.048, sr=SR), 0.735, 1.0),
        # 2 isolated bright high-register coin clinks at 0.84s and 0.91s
        (clink_a, 0.840, 0.82),
        (ping_a, 0.842, 0.58),
        (clink_b, 0.905, 0.72),
        (ping_b, 0.907, 0.52),
    )
    raw = _sculpt_eq(raw, him_cut_fc=1300.0, him_cut_db=-2.0, shelf_fc=3800.0, shelf_db=2.8, air_fc=7500.0, air_db=2.5)
    n_target = int(round(1.00 * SR))
    if len(raw) < n_target:
        raw = np.pad(raw, (0, n_target - len(raw)))
    return m.lumina_master_bus(
        raw,
        peak_db=-3.2,
        hp_hz=38.0,
        sub_boost_db=2.6,
        sub_fc=120.0,
        body_db=1.5,
        presence_db=3.0,
        lp_hz=17000.0,
        drive=1.35,
        trim=False,
        max_dur=1.00,
        fade_out=0.040,
    )


def _build_long_coin_pour(target_dur: float, seed: int) -> np.ndarray:
    """Organic 3-stage heavy gold coin torrent (non-periodic sub-slices + dynamic swells + late bounces)."""
    c = _coin_pool()
    rng = np.random.default_rng(seed)

    pile_variants = [m.pitch_shift_resample(c["pile"], st, sr=SR) for st in (-4.0, -1.5, 1.0, 3.5)]
    purse_variants = [m.pitch_shift_resample(c["purse"], st, sr=SR) for st in (-3.0, 0.0, 2.5)]
    idx_variants = [m.pitch_shift_resample(c["index"], st, sr=SR) for st in (-2.5, 0.5, 3.0, 5.5, 7.0)]
    ping_variants = [m.pitch_shift_resample(c["brass_ping"], st, sr=SR) for st in (-1.0, 2.0, 4.5, 6.5)]
    chest_dump = _norm_peak(_slice_around_peak(_lumina("wooden-chest-open", punch=0.85, size=0.82, trim=False), pre_sec=0.030, dur_sec=0.30))
    chest_clank = _norm_peak(_lumina("wooden-chest-shut", punch=0.88, size=0.80, max_dur=0.14))

    layers: list[tuple[np.ndarray, float, float]] = [
        # Stage 1: Heavy initial chest/pouch dump with 75-130 Hz weight
        (chest_dump, 0.0, 0.58),
        (c["release"], 0.0, 0.96),
        (m.sub_impact(dur=0.18, f0=125.0, f1=64.0, gain=0.36, tau=0.055, sr=SR), 0.0, 1.0),
    ]

    # Stage 2: Non-periodic overlapping sub-sliced torrent (breaks periodic pile-swell pulsing!)
    torrent_end = target_dur - 0.52
    t_body = 0.03
    while t_body < torrent_end - 0.18:
        pv_full = pile_variants[int(rng.integers(0, len(pile_variants)))]
        # Slice random offset/duration sub-windows so each cascade chunk has unique envelope shape
        sl_start = float(rng.uniform(0.0, 0.35))
        sl_dur = float(rng.uniform(0.28, 0.58))
        pv = _slice_window(pv_full, sl_start, sl_dur, fade_in=0.025, fade_out=0.055)
        swell = 0.85 + 0.35 * float(np.sin(np.pi * (t_body / max(0.5, torrent_end)) * 2.2))
        layers.append((pv, t_body, float(rng.uniform(0.55, 0.82)) * swell))
        if t_body + 0.14 < torrent_end:
            pu_full = purse_variants[int(rng.integers(0, len(purse_variants)))]
            pu = _slice_window(pu_full, float(rng.uniform(0.0, 0.25)), float(rng.uniform(0.24, 0.48)), fade_in=0.020, fade_out=0.050)
            layers.append((pu, t_body + float(rng.uniform(0.07, 0.19)), float(rng.uniform(0.45, 0.72)) * swell))
        layers.append((
            m.sub_impact(
                dur=0.14,
                f0=float(rng.uniform(106.0, 134.0)),
                f1=float(rng.uniform(64.0, 82.0)),
                gain=float(rng.uniform(0.11, 0.18)),
                tau=0.044,
                sr=SR,
            ),
            t_body + float(rng.uniform(0.01, 0.12)),
            1.0,
        ))
        t_body += float(rng.uniform(0.16, 0.36))

    # Irregular micro-clustered gold clinks & pings with wide inter-onset jitter
    t_clink = 0.05
    while t_clink < torrent_end:
        burst_n = int(rng.choice([1, 2, 3], p=[0.42, 0.36, 0.22]))
        for b in range(burst_n):
            bt = t_clink + b * float(rng.uniform(0.018, 0.052))
            if bt >= torrent_end:
                break
            iv = idx_variants[int(rng.integers(0, len(idx_variants)))]
            pk = ping_variants[int(rng.integers(0, len(ping_variants)))]
            amp = float(rng.uniform(0.45, 0.82))
            layers.append((iv, bt, amp))
            layers.append((pk, bt + 0.002, amp * 0.68))
        if rng.random() < 0.42:
            layers.append((c["batch"], t_clink + 0.015, float(rng.uniform(0.42, 0.68))))
        t_clink += float(rng.uniform(0.055, 0.235))

    # Distinct mid-stream gold coin ping accents & organic heavy chest-pile clanks
    if target_dur <= 2.2:
        for pt, st_idx in ((0.47, 3), (0.88, 4), (1.26, 2), (1.49, 4)):
            layers.append((idx_variants[st_idx], pt, 0.86))
            layers.append((ping_variants[min(3, st_idx - 1)], pt + 0.002, 0.72))
    else:
        # 3.0s dramatic mid-pour surge & chest-pile clanks around 1.38s and 2.18s
        for ct in (1.38, 2.18):
            layers.append((chest_clank, ct, 0.62))
            layers.append((c["settle"], ct + 0.01, 0.78))
            layers.append((c["keys_wood"], ct + 0.015, 0.55))
            layers.append((m.sub_impact(dur=0.16, f0=115.0, f1=58.0, gain=0.25, tau=0.050, sr=SR), ct, 1.0))
        for pt, st_idx in ((0.52, 3), (1.06, 4), (1.62, 2), (2.02, 4)):
            layers.append((idx_variants[st_idx], pt, 0.84))
            layers.append((ping_variants[min(3, st_idx - 1)], pt + 0.002, 0.70))

    # Stage 3: Settled thud + decelerating sparse late coin bounces
    settle_t = target_dur - 0.50
    layers.append((c["settle"], settle_t, 0.96))
    layers.append((m.sub_impact(dur=0.18, f0=118.0, f1=62.0, gain=0.23, tau=0.056, sr=SR), settle_t, 1.0))

    late_offsets = [0.12, 0.26, 0.40] if target_dur > 2.5 else [0.14, 0.29, 0.41]
    for j, off in enumerate(late_offsets):
        lt = settle_t + off
        if lt < target_dur - 0.06:
            amp = 0.82 - j * 0.14
            layers.append((idx_variants[(j + 2) % len(idx_variants)], lt, amp))
            layers.append((ping_variants[(j + 1) % len(ping_variants)], lt + 0.002, amp * 0.78))

    raw = m.mix_layers(*layers, sr=SR)
    raw = _sculpt_eq(raw, him_cut_fc=1350.0, him_cut_db=0.5, shelf_fc=3800.0, shelf_db=2.0, air_fc=8000.0, air_db=2.2)
    n_target = int(round(target_dur * SR))
    if len(raw) < n_target:
        raw = np.pad(raw, (0, n_target - len(raw)))
    return m.lumina_master_bus(
        raw,
        peak_db=-2.2,
        hp_hz=38.0,
        sub_boost_db=2.2,
        sub_fc=125.0,
        body_db=1.5,
        presence_db=2.6,
        lp_hz=17500.0,
        drive=1.48,
        trim=False,
        max_dur=target_dur,
        fade_out=0.045,
    )


def build_coin_pour_2() -> np.ndarray:
    return _build_long_coin_pour(2.00, seed=202602)


def build_coin_pour_3() -> np.ndarray:
    return _build_long_coin_pour(3.00, seed=202603)


def build_count_tick() -> np.ndarray:
    """Crisp surgical counter tick + 1.5-3 kHz brass escapement body (~0.090s, -2.5 dB peak)."""
    idx = _norm_peak(_lumina("coin-counter-coin-index", punch=0.92, size=0.68, max_dur=0.085))
    rat = _norm_peak(_lumina("counter-ratchet-increments-once", punch=0.92, size=0.68, pitch_shift=1.0, max_dur=0.080))
    brass = _norm_peak(_lumina("settings-toggle-engage-brass", punch=0.90, size=0.72, max_dur=0.085))
    sub = m.sub_impact(dur=0.068, f0=132.0, f1=54.0, gain=0.19, tau=0.018, sr=SR)
    raw = m.mix_layers((idx, 0.0, 1.05), (rat, 0.0, 0.88), (brass, 0.001, 0.55), (sub, 0.0, 1.0))
    raw = _sculpt_eq(raw, shelf_fc=4000.0, shelf_db=2.2, air_fc=7500.0, air_db=2.0)
    return m.lumina_master_bus(
        raw,
        peak_db=-2.5,
        hp_hz=42.0,
        sub_boost_db=2.5,
        sub_fc=122.0,
        body_db=1.8,
        presence_db=3.2,
        lp_hz=16500.0,
        drive=1.42,
        max_dur=0.090,
        fade_out=0.016,
    )


def build_nav_press() -> np.ndarray:
    """Snappy weighty navigation switch press + 4-7 kHz brass micro-detent snap (~0.110s)."""
    sw = _norm_peak(_lumina("physical-light-switch", punch=0.92, size=0.76, pitch_shift=-1.5, max_dur=0.105))
    brass = _norm_peak(_lumina("settings-toggle-engage-brass", punch=0.94, size=0.76, pitch_shift=0.5, max_dur=0.105))
    key = _norm_peak(_lumina("tactile-mechanical-keyboard-key-down", punch=0.94, size=0.70, pitch_shift=2.0, max_dur=0.075))
    down = _norm_peak(_lumina("menu-selection-firm-downclick", punch=0.90, size=0.76, pitch_shift=-2.0, max_dur=0.095))
    sub = m.sub_impact(dur=0.085, f0=125.0, f1=48.0, gain=0.26, tau=0.026, sr=SR)
    raw = m.mix_layers((sw, 0.0, 1.05), (brass, 0.0, 1.05), (key, 0.001, 0.72), (down, 0.002, 0.78), (sub, 0.0, 1.0))
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-2.5, shelf_fc=4200.0, shelf_db=3.0, air_fc=7500.0, air_db=2.0)
    return m.lumina_master_bus(
        raw,
        peak_db=-2.5,
        hp_hz=38.0,
        sub_boost_db=3.0,
        sub_fc=118.0,
        body_db=1.8,
        presence_db=3.4,
        lp_hz=16500.0,
        drive=1.52,
        max_dur=0.110,
        fade_out=0.018,
    )


def build_pot_open() -> np.ndarray:
    """Crisp ceramic/cork suction-pop + sliding rim scrape + tight 70-120 Hz unseal thump (~0.38s)."""
    seal = _norm_peak(_lumina("glass-jar-lid-breaks-seal", punch=0.92, size=0.72, max_dur=0.22))
    kettle = _norm_peak(_slice_around_peak(_lumina("kitchen-kettle-lid-lift-and-pivot", punch=0.92, size=0.74, trim=False), pre_sec=0.018, dur_sec=0.28))
    cork = _norm_peak(_slice_around_peak(_lumina("bottle-cork-pull", punch=0.90, size=0.74, trim=False), pre_sec=0.015, dur_sec=0.16))
    chest = _norm_peak(_slice_around_peak(_lumina("wooden-chest-open", punch=0.86, size=0.78, trim=False), pre_sec=0.030, dur_sec=0.30))
    sub = m.sub_impact(dur=0.15, f0=112.0, f1=50.0, gain=0.36, tau=0.046, sr=SR)
    raw = m.mix_layers(
        (seal, 0.0, 0.90),
        (cork, 0.010, 0.72),
        (kettle, 0.016, 1.00),
        (chest, 0.030, 0.78),
        (sub, 0.016, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=310.0, lom_cut_db=-3.8, shelf_fc=4000.0, shelf_db=2.8, air_fc=7500.0, air_db=2.2)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=36.0,
        sub_boost_db=3.2,
        sub_fc=115.0,
        body_db=1.2,
        presence_db=2.6,
        lp_hz=17000.0,
        drive=1.45,
        max_dur=0.380,
        fade_out=0.032,
    )


def build_pot_close() -> np.ndarray:
    """Crisp ceramic/stoneware lid-seat clack + cohesive 700-1800 Hz body + heavy seal thump (~0.26s)."""
    rim = _norm_peak(_slice_around_peak(_lumina("kitchen-kettle-lid-set-into-rim", punch=0.94, size=0.78, trim=False), pre_sec=0.015, dur_sec=0.20))
    porc = _norm_peak(_slice_window(_lumina("porcelain-lid-skitter", punch=0.92, size=0.72, trim=False), 0.025, 0.14, fade_in=0.001, fade_out=0.025))
    cab = _norm_peak(_slice_around_peak(_lumina("heavy-cabinet-closes-on-a-latch", punch=0.92, size=0.80, trim=False), pre_sec=0.020, dur_sec=0.22))
    latch = _norm_peak(_lumina("small-door-latch-close", punch=0.92, size=0.76, pitch_shift=-1.0, max_dur=0.14))
    sub = m.sub_impact(dur=0.16, f0=116.0, f1=46.0, gain=0.26, tau=0.048, sr=SR)
    raw = m.mix_layers(
        (rim, 0.0, 1.05),
        (porc, 0.004, 0.72),
        (cab, 0.014, 0.90),
        (latch, 0.020, 0.80),
        (sub, 0.012, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=300.0, lom_cut_db=-1.8, him_cut_fc=1150.0, him_cut_db=3.2, shelf_fc=2600.0, shelf_db=2.0, air_fc=7500.0, air_db=1.5)
    return m.lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=35.0,
        sub_boost_db=2.6,
        sub_fc=115.0,
        body_db=1.5,
        presence_db=2.2,
        lp_hz=16500.0,
        drive=1.48,
        max_dur=0.260,
        fade_out=0.026,
    )


BUILDERS: dict[str, Callable[[], np.ndarray]] = {
    "coin_few_1": build_coin_few_1,
    "coin_few_2": build_coin_few_2,
    "coin_pour_1": build_coin_pour_1,
    "coin_pour_2": build_coin_pour_2,
    "coin_pour_3": build_coin_pour_3,
    "count_tick": build_count_tick,
    "decide": build_decide,
    "dice_1": build_dice_1,
    "dice_2": build_dice_2,
    "dice_3": build_dice_3,
    "gui_in": build_gui_in,
    "gui_out": build_gui_out,
    "nav_press": build_nav_press,
    "pot_close": build_pot_close,
    "pot_open": build_pot_open,
    "ui_cancel": build_ui_cancel,
    "ui_click": build_ui_click,
    "ui_close": build_ui_close,
    "ui_confirm": build_ui_confirm,
    "ui_error": build_ui_error,
    "ui_hover": build_ui_hover,
    "ui_open": build_ui_open,
    "ui_tab": build_ui_tab,
    "wire": build_wire,
}


def generate_pack(take: int = DEFAULT_TAKE) -> dict[str, object]:
    """Render all 24 `ui` clips, validate each WAV, and build the audition reel."""
    assert tuple(sorted(BUILDERS.keys())) == CLIP_NAMES, "CLIP_NAMES mismatch!"
    os.makedirs(TMP_DIR, exist_ok=True)
    take_root = os.path.join(PROJECT_ROOT, "Captures", "sfx_lumina_retakes", f"take_{take}")
    clip_dir = os.path.join(take_root, "ui")
    os.makedirs(clip_dir, exist_ok=True)

    checks: dict[str, dict[str, object]] = {}
    for name in CLIP_NAMES:
        audio = BUILDERS[name]()
        chk = m.audio_check(audio, sr=SR)
        if not chk.get("ok"):
            raise RuntimeError(f"audio_check failed for {name}: {chk}")
        out_path = os.path.join(clip_dir, f"{name}.wav")
        m.save_wav(out_path, audio, sr=SR)
        checks[name] = chk
        print(
            f"  [{name:12s}] dur={chk['dur']:.3f}s | pk={chk['peak_db']:6.2f} dB | "
            f"rms={chk['rms_db']:6.2f} dB | sub={chk['sub_pct']:5.1f}% | pres={chk['presence_pct']:5.1f}%"
        )

    reel_wav = os.path.join(take_root, "ui_reel.wav")
    reel_txt = os.path.join(take_root, "ui_reel.txt")
    reel_info = m.build_audition_reel(
        clip_dir=clip_dir,
        clip_names=CLIP_NAMES,
        out_reel_wav=reel_wav,
        out_manifest_txt=reel_txt,
        gap_sec=0.32,
        sr=SR,
    )
    print(
        f"\nReel written: {reel_wav} ({reel_info['clip_count']} clips, total={reel_info['total_dur']}s)"
    )
    print(f"Manifest:     {reel_txt}")
    return {"take_dir": take_root, "clip_dir": clip_dir, "reel": reel_info, "checks": checks}


def main() -> None:
    parser = argparse.ArgumentParser(description="Generate Lumina SFX pack `ui` (24 clips).")
    parser.add_argument("--take", type=int, default=DEFAULT_TAKE, help="Take number (default: 2)")
    args = parser.parse_args()
    generate_pack(take=args.take)


if __name__ == "__main__":
    main()
