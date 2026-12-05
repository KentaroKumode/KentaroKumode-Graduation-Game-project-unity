"""Pure Organic/Fantasy Lumina SFX Generator for Pack `ui` (24 clips, Plan B).

Aesthetic: Tactile dark-fantasy tabletop RPG (*DICE BOUND*) — walnut wood,
carved stone runes, porcelain/ivory dice, leather-bound grimoire pages,
parchment scrolls, wooden treasure chests, gold coins in a leather pouch,
and subtle crystal chimes.

Built 100% from pure organic/fantasy `Captures/sfx_trial/lumina-sfx/` recipes
enforced via `sfx_lumina_organic.py` hard blocklist (ZERO mechanical, gun,
steel-drawer, keyboard, or coin-counter machine recipes; ZERO synths; ZERO
ElevenLabs). Mastered at 44,100 Hz mono PCM_16.
"""

from __future__ import annotations

import argparse
import os
import sys
from typing import Callable

import numpy as np
from scipy.signal import butter, sosfilt

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_ROOT = os.path.dirname(TOOLS_DIR)
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from sfx_lumina_organic import (  # noqa: E402
    SR,
    audio_check,
    build_audition_reel,
    lumina_master_bus,
    mix_layers,
    pitch_shift_resample,
    render_organic,
    save_wav,
    sub_impact,
    sub_riser,
    trim_dry,
)

DEFAULT_TAKE = 2
TMP_DIR = os.path.join(PROJECT_ROOT, "Captures", "sfx_lumina_organic_retakes", "tmp_ui")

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
    """Render and optionally trim a dry organic Lumina catalog recipe (cached)."""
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

    sig = render_organic(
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
        sig = trim_dry(sig, max_dur=max_dur, trim_db=-44.0, fade_out=0.015, sr=SR)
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
    """Extract a tight transient-aligned slice starting `pre_sec` before peak."""
    arr = np.asarray(x, dtype=np.float32)
    if len(arr) < 16:
        return arr
    pk_idx = int(np.argmax(np.abs(arr)))
    start = max(0, pk_idx - int(round(pre_sec * SR)))
    out = arr[start:].copy()
    if dur_sec is not None:
        n = max(8, int(round(dur_sec * SR)))
        out = out[:n]
    return trim_dry(out, max_dur=dur_sec, trim_db=-46.0, fade_out=fade_out, sr=SR)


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


def _lp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or hz <= 0.0 or hz >= SR * 0.48:
        return y.astype(np.float32)
    sos = butter(int(order), min(float(hz), SR * 0.48), btype="lowpass", fs=SR, output="sos")
    return sosfilt(sos, y).astype(np.float32)


def _hp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or hz <= 0.0:
        return y.astype(np.float32)
    sos = butter(int(order), min(float(hz), SR * 0.45), btype="highpass", fs=SR, output="sos")
    return sosfilt(sos, y).astype(np.float32)


def _rbj_peaking(x: np.ndarray, fc: float, q: float, gain_db: float) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= SR * 0.48:
        return y.astype(np.float32)
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(SR)
    cos_w0 = np.cos(w0)
    alpha = np.sin(w0) / (2.0 * max(0.1, float(q)))
    b0 = 1.0 + alpha * a
    b1 = -2.0 * cos_w0
    b2 = 1.0 - alpha * a
    a0 = 1.0 + alpha / a
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha / a
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, y).astype(np.float32)


def _rbj_high_shelf(x: np.ndarray, fc: float, gain_db: float, slope: float = 0.85) -> np.ndarray:
    y = np.asarray(x, dtype=np.float64)
    if len(y) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= SR * 0.48:
        return y.astype(np.float32)
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(SR)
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
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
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
    """Pre-mastering EQ: tame boxy mud and open natural wood/stone/parchment air."""
    y = np.asarray(x, dtype=np.float32)
    if abs(lom_cut_db) > 1e-4:
        y = _rbj_peaking(y, lom_cut_fc, q=lom_cut_q, gain_db=lom_cut_db)
    if abs(him_cut_db) > 1e-4:
        y = _rbj_peaking(y, him_cut_fc, q=0.90, gain_db=him_cut_db)
    if abs(shelf_db) > 1e-4:
        y = _rbj_high_shelf(y, shelf_fc, shelf_db, slope=0.85)
    if abs(air_db) > 1e-4:
        y = _rbj_high_shelf(y, air_fc, air_db, slope=0.90)
    return y


# ---------------------------------------------------------------------------
# Individual Clip Builders (All 24 Pure Organic/Fantasy UI Pack Clips)
# ---------------------------------------------------------------------------

def build_ui_hover() -> np.ndarray:
    """Feather-light felt/wood/parchment brush tick (~0.055s, gentle -11.5 dB peak)."""
    felt = _norm_peak(_lumina("settings-focus-felt-tick", punch=0.78, size=0.62, pitch_shift=-1.0, max_dur=0.050))
    pin = _norm_peak(_lumina("map-table-pin-hover", punch=0.76, size=0.60, pitch_shift=0.5, max_dur=0.052))
    vellum = _norm_peak(_slice_around_peak(_lumina("a-page-corner-unfolded", punch=0.72, size=0.55, trim=False), pre_sec=0.008, dur_sec=0.045))
    soft_touch = sub_impact(dur=0.035, f0=118.0, f1=88.0, gain=0.10, tau=0.011, sr=SR)
    raw = mix_layers((felt, 0.0, 0.95), (pin, 0.0, 0.72), (vellum, 0.001, 0.35), (soft_touch, 0.0, 1.0))
    raw = _rbj_peaking(raw, 420.0, q=0.90, gain_db=2.2)
    raw = _sculpt_eq(raw, lom_cut_fc=360.0, lom_cut_db=-0.5, shelf_fc=4200.0, shelf_db=1.6, air_fc=7800.0, air_db=1.8)
    return lumina_master_bus(
        raw,
        peak_db=-11.5,
        hp_hz=60.0,
        sub_boost_db=2.0,
        sub_fc=120.0,
        body_db=2.2,
        presence_db=1.5,
        lp_hz=16000.0,
        drive=1.22,
        max_dur=0.055,
        fade_out=0.014,
    )


def build_ui_click() -> np.ndarray:
    """Crisp, warm, carved walnut & porcelain tap (~0.095s, distinct from nav_press)."""
    rune = _norm_peak(_slice_around_peak(_lumina("wooden-rune-select", punch=0.94, size=0.74, pitch_shift=0.5, trim=False), pre_sec=0.005, dur_sec=0.088))
    walnut = _norm_peak(_lumina("settings-tab-walnut-detent", punch=0.94, size=0.74, pitch_shift=-0.5, max_dur=0.085))
    cork_wood = _norm_peak(_slice_around_peak(_lumina("ceramic-mug-on-cork-set-down", punch=0.88, size=0.72, pitch_shift=-1.0, trim=False), pre_sec=0.005, dur_sec=0.080))
    porc = _norm_peak(_lumina("settings-subtab-porcelain-tip", punch=0.92, size=0.62, pitch_shift=1.0, max_dur=0.068))
    sub = sub_impact(dur=0.075, f0=120.0, f1=52.0, gain=0.28, tau=0.023, sr=SR)
    raw = mix_layers(
        (walnut, 0.0, 1.00),
        (rune, 0.0, 1.02),
        (porc, 0.0, 0.85),
        (cork_wood, 0.001, 0.30),
        (sub, 0.0, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-4.2, him_cut_fc=1150.0, him_cut_db=-1.2, shelf_fc=3500.0, shelf_db=3.8, air_fc=7500.0, air_db=2.2)
    return lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=42.0,
        sub_boost_db=2.8,
        sub_fc=118.0,
        body_db=1.2,
        presence_db=3.4,
        lp_hz=16500.0,
        drive=1.42,
        max_dur=0.095,
        fade_out=0.018,
    )


def build_ui_confirm() -> np.ndarray:
    """Dark-fantasy RPG confirm: carved rune stamp + crisp crystal/gold chime (~0.28s, ZERO cheesy mid-honk)."""
    rune = _norm_peak(_slice_around_peak(_lumina("wooden-rune-select", punch=0.95, size=0.76, trim=False), pre_sec=0.006, dur_sec=0.13))
    plant = _norm_peak(_lumina("map-table-marker-plant", punch=0.96, size=0.78, pitch_shift=-1.0, max_dur=0.15))
    crystal = _norm_peak(_hp(_lumina("crystal-pickup-tick", punch=0.95, size=0.66, pitch_shift=2.5, max_dur=0.22), 2200.0))
    coin_chime = _norm_peak(_hp(_slice_around_peak(_lumina("coin-pickup-chime", punch=0.92, size=0.68, pitch_shift=3.0, trim=False), pre_sec=0.008, dur_sec=0.22), 2200.0))
    sub1 = sub_impact(dur=0.085, f0=118.0, f1=52.0, gain=0.26, tau=0.026, sr=SR)
    sub2 = sub_impact(dur=0.175, f0=122.0, f1=44.0, gain=0.42, tau=0.052, sr=SR)
    raw = mix_layers(
        (rune, 0.0, 1.00),
        (sub1, 0.0, 1.0),
        (plant, 0.046, 1.05),
        (crystal, 0.048, 1.05),
        (coin_chime, 0.054, 0.95),
        (sub2, 0.046, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-3.8, him_cut_fc=1100.0, him_cut_db=-1.5, shelf_fc=4000.0, shelf_db=5.0, air_fc=7500.0, air_db=3.6)
    return lumina_master_bus(
        raw,
        peak_db=-2.4,
        hp_hz=36.0,
        sub_boost_db=3.8,
        sub_fc=118.0,
        body_db=1.2,
        presence_db=4.0,
        lp_hz=17000.0,
        drive=1.45,
        max_dur=0.280,
        fade_out=0.036,
    )


def build_ui_cancel() -> np.ndarray:
    """Gentle grounded wooden/cork back-out tap + soft latch unseat (~0.195s)."""
    cork = _norm_peak(_lumina("settings-toggle-off-cork", punch=0.88, size=0.76, pitch_shift=-1.5, max_dur=0.11))
    walnut = _norm_peak(_lumina("settings-tab-walnut-detent", punch=0.88, size=0.76, pitch_shift=-3.5, max_dur=0.11))
    unseat = _norm_peak(_slice_around_peak(_lumina("wooden-chest-latch-release", punch=0.84, size=0.70, pitch_shift=-2.0, trim=False), pre_sec=0.010, dur_sec=0.11))
    page_back = _norm_peak(_slice_around_peak(_lumina("field-journal-page-corner-turn", punch=0.82, size=0.66, pitch_shift=-2.5, trim=False), pre_sec=0.008, dur_sec=0.095))
    shut = _norm_peak(_slice_around_peak(_lumina("book-cover-shut", punch=0.84, size=0.72, pitch_shift=-1.0, trim=False), pre_sec=0.014, dur_sec=0.14))
    sub = sub_impact(dur=0.11, f0=112.0, f1=60.0, gain=0.24, tau=0.034, sr=SR)
    raw = mix_layers(
        (cork, 0.0, 0.96),
        (page_back, 0.012, 0.55),
        (walnut, 0.048, 0.90),
        (unseat, 0.050, 0.62),
        (shut, 0.052, 0.58),
        (sub, 0.048, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-3.2, shelf_fc=3400.0, shelf_db=2.2, air_fc=6500.0, air_db=2.2)
    return lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=42.0,
        sub_boost_db=2.8,
        sub_fc=115.0,
        body_db=1.4,
        presence_db=2.2,
        lp_hz=16000.0,
        drive=1.38,
        max_dur=0.195,
        fade_out=0.024,
    )


def build_ui_error() -> np.ndarray:
    """Heavy blunt hollow-timber/stone rejection double-knock (~0.26s, crisp wood crack + ~35% sub)."""
    shift = _norm_peak(_slice_around_peak(_lumina("ceramic-mug-on-cork-small-base-shift", punch=0.92, size=0.74, pitch_shift=-2.0, trim=False), pre_sec=0.006, dur_sec=0.10))
    rune_lo = _norm_peak(_slice_around_peak(_lumina("wooden-rune-select", punch=0.94, size=0.76, pitch_shift=-4.0, trim=False), pre_sec=0.005, dur_sec=0.095))
    chip_lo = _norm_peak(_lumina("armor-chip-confirms-contact", punch=0.92, size=0.74, pitch_shift=-2.5, max_dur=0.095))
    bench = _norm_peak(_hp(_slice_around_peak(_lumina("body-weight-set-on-a-wooden-bench", punch=0.92, size=0.78, pitch_shift=-1.5, trim=False), pre_sec=0.014, dur_sec=0.14), 160.0))
    crate_crack = _norm_peak(_slice_around_peak(_lumina("wooden-crate-smash", punch=0.94, size=0.74, pitch_shift=-2.5, trim=False), pre_sec=0.006, dur_sec=0.075, fade_out=0.022))
    sub1 = sub_impact(dur=0.082, f0=104.0, f1=52.0, gain=0.26, tau=0.025, sr=SR)
    sub2 = sub_impact(dur=0.125, f0=90.0, f1=44.0, gain=0.36, tau=0.038, sr=SR)
    raw = mix_layers(
        (rune_lo, 0.0, 0.96),
        (shift, 0.0, 0.85),
        (sub1, 0.0, 1.0),
        (crate_crack, 0.090, 0.98),
        (chip_lo, 0.090, 0.88),
        (bench, 0.092, 0.72),
        (sub2, 0.090, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=320.0, lom_cut_db=-4.2, him_cut_fc=1300.0, him_cut_db=0.5, shelf_fc=2800.0, shelf_db=4.4, air_fc=6500.0, air_db=2.6)
    return lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=40.0,
        sub_boost_db=2.8,
        sub_fc=112.0,
        body_db=1.2,
        presence_db=3.8,
        lp_hz=15000.0,
        drive=1.45,
        max_dur=0.260,
        fade_out=0.028,
    )


def build_ui_open() -> np.ndarray:
    """Grimoire / leather-parchment folio opening with shimmering page edge (~0.24s)."""
    latch = _norm_peak(_slice_around_peak(_lumina("wooden-chest-latch-release", punch=0.90, size=0.72, pitch_shift=2.0, trim=False), pre_sec=0.012, dur_sec=0.12))
    corner = _norm_peak(_slice_around_peak(_lumina("a-page-corner-unfolded", punch=0.90, size=0.72, trim=False), pre_sec=0.018, dur_sec=0.20))
    page = _norm_peak(_slice_around_peak(_lumina("book-page-turn", punch=0.88, size=0.74, pitch_shift=1.5, trim=False), pre_sec=0.020, dur_sec=0.22))
    ledger = _norm_peak(_slice_around_peak(_lumina("ledger-opened-across-a-desk", punch=0.86, size=0.74, trim=False), pre_sec=0.018, dur_sec=0.20))
    sub = sub_impact(dur=0.12, f0=106.0, f1=50.0, gain=0.26, tau=0.036, sr=SR)
    raw = mix_layers(
        (latch, 0.0, 0.92),
        (corner, 0.006, 1.00),
        (page, 0.014, 0.94),
        (ledger, 0.020, 0.68),
        (sub, 0.006, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=300.0, lom_cut_db=-3.8, shelf_fc=3500.0, shelf_db=4.6, air_fc=7800.0, air_db=3.6)
    return lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=40.0,
        sub_boost_db=2.8,
        sub_fc=115.0,
        body_db=1.4,
        presence_db=3.4,
        lp_hz=16500.0,
        drive=1.42,
        max_dur=0.240,
        fade_out=0.030,
    )


def build_ui_close() -> np.ndarray:
    """Crisp leather-bound grimoire / folio shut (~0.20s, decisive leather & clasp snap)."""
    cloth = _norm_peak(_hp(_slice_around_peak(_lumina("canopy-cloth-gathered-on-ground", punch=0.88, size=0.70, pitch_shift=2.5, trim=False), pre_sec=0.020, dur_sec=0.11), 850.0))
    cover = _norm_peak(_hp(_slice_around_peak(_lumina("book-cover-shut", punch=0.95, size=0.74, pitch_shift=1.0, trim=False), pre_sec=0.014, dur_sec=0.15), 220.0))
    shelve = _norm_peak(_hp(_slice_around_peak(_lumina("ledger-snapped-shut-and-shelved", punch=0.94, size=0.72, pitch_shift=2.0, trim=False), pre_sec=0.012, dur_sec=0.14), 350.0))
    latch = _norm_peak(_hp(_slice_around_peak(_lumina("wooden-chest-latch-release", punch=0.94, size=0.70, pitch_shift=0.5, trim=False), pre_sec=0.008, dur_sec=0.10), 1200.0))
    sub = sub_impact(dur=0.130, f0=114.0, f1=48.0, gain=0.26, tau=0.038, sr=SR)
    raw = mix_layers(
        (cloth, 0.0, 0.82),
        (cover, 0.038, 0.92),
        (shelve, 0.040, 1.05),
        (latch, 0.042, 1.00),
        (sub, 0.040, 1.0),
    )
    raw = _rbj_peaking(raw, 480.0, q=0.75, gain_db=-4.5)
    raw = _sculpt_eq(raw, lom_cut_fc=260.0, lom_cut_db=-3.0, him_cut_fc=1150.0, him_cut_db=-2.5, shelf_fc=2900.0, shelf_db=5.2, air_fc=7200.0, air_db=3.6)
    return lumina_master_bus(
        raw,
        peak_db=-2.5,
        hp_hz=40.0,
        sub_boost_db=2.6,
        sub_fc=115.0,
        body_db=1.2,
        presence_db=4.4,
        lp_hz=17000.0,
        drive=1.45,
        max_dur=0.200,
        fade_out=0.024,
    )


def build_ui_tab() -> np.ndarray:
    """Crisp parchment page flip / card flick with warm wood-counter body (~0.110s)."""
    tip = _norm_peak(_lumina("settings-subtab-porcelain-tip", punch=0.92, size=0.62, pitch_shift=1.0, max_dur=0.085))
    card = _norm_peak(_slice_around_peak(_lumina("cards-dealt-onto-a-wooden-counter", punch=0.92, size=0.68, pitch_shift=1.5, trim=False), pre_sec=0.010, dur_sec=0.095))
    page = _norm_peak(_slice_around_peak(_lumina("book-page-turn", punch=0.88, size=0.64, pitch_shift=3.5, trim=False), pre_sec=0.010, dur_sec=0.090))
    jrn = _norm_peak(_slice_around_peak(_lumina("field-journal-page-corner-turn", punch=0.90, size=0.62, trim=False), pre_sec=0.008, dur_sec=0.085))
    sub = sub_impact(dur=0.068, f0=126.0, f1=68.0, gain=0.24, tau=0.020, sr=SR)
    raw = mix_layers(
        (tip, 0.0, 0.90),
        (card, 0.0, 0.92),
        (jrn, 0.002, 0.65),
        (page, 0.006, 0.65),
        (sub, 0.0, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=320.0, lom_cut_db=1.5, him_cut_fc=1200.0, him_cut_db=-1.0, shelf_fc=3600.0, shelf_db=2.0, air_fc=7800.0, air_db=0.8)
    return lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=44.0,
        sub_boost_db=2.6,
        sub_fc=120.0,
        body_db=2.2,
        presence_db=2.2,
        lp_hz=16000.0,
        drive=1.35,
        max_dur=0.110,
        fade_out=0.016,
    )


def build_wire() -> np.ndarray:
    """DICE BOUND signature: ivory die snapping onto heavy rune board + shimmering crystal tail (~0.180s)."""
    skit = _norm_peak(_slice_window(_lumina("porcelain-lid-skitter", punch=0.94, size=0.68, trim=False), 0.028, 0.055, fade_in=0.001, fade_out=0.016))
    rune = _norm_peak(_slice_around_peak(_lumina("wooden-rune-select", punch=0.95, size=0.78, pitch_shift=-0.5, trim=False), pre_sec=0.006, dur_sec=0.12))
    plant = _norm_peak(_lumina("map-table-marker-plant", punch=0.96, size=0.78, pitch_shift=-1.0, max_dur=0.14))
    crystal = _norm_peak(_hp(_lumina("crystal-pickup-tick", punch=0.95, size=0.66, pitch_shift=4.0, max_dur=0.17), 2500.0))
    sub = sub_impact(dur=0.125, f0=132.0, f1=44.0, gain=0.42, tau=0.036, sr=SR)
    raw = mix_layers(
        (skit, 0.0, 1.00),
        (rune, 0.0, 1.05),
        (plant, 0.003, 1.05),
        (crystal, 0.008, 1.05),
        (sub, 0.002, 1.0),
    )
    raw = _rbj_peaking(raw, 130.0, q=0.90, gain_db=2.2)
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-3.0, shelf_fc=3600.0, shelf_db=3.6, air_fc=7500.0, air_db=3.0)
    return lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=36.0,
        sub_boost_db=4.2,
        sub_fc=120.0,
        body_db=2.0,
        presence_db=3.8,
        lp_hz=17000.0,
        drive=1.48,
        max_dur=0.180,
        fade_out=0.024,
    )


def build_decide() -> np.ndarray:
    """Battle GO! Heavy oak/stone slam + forged-steel parry edge + crystal flare (~0.260s)."""
    plant = _norm_peak(_lumina("map-table-marker-plant", punch=0.96, size=0.80, pitch_shift=-1.5, max_dur=0.17))
    cover = _norm_peak(_slice_around_peak(_lumina("book-cover-shut", punch=0.94, size=0.80, pitch_shift=-2.0, trim=False), pre_sec=0.014, dur_sec=0.18))
    parry = _norm_peak(_lumina("parry-confirmed-by-a-sharp-stop", punch=0.95, size=0.72, pitch_shift=1.0, max_dur=0.18))
    steel_rel = _norm_peak(_hp(_slice_around_peak(_lumina("steel-parry-and-release", punch=0.94, size=0.70, trim=False), pre_sec=0.008, dur_sec=0.20), 1600.0))
    chip = _norm_peak(_hp(_lumina("armor-chip-confirms-contact", punch=0.95, size=0.70, max_dur=0.14), 1600.0))
    crystal = _norm_peak(_hp(_lumina("crystal-pickup-tick", punch=0.92, size=0.68, pitch_shift=2.0, max_dur=0.20), 2200.0))
    sub = sub_impact(dur=0.185, f0=124.0, f1=42.0, gain=0.44, tau=0.056, sr=SR)
    raw = mix_layers(
        (plant, 0.0, 1.05),
        (cover, 0.002, 0.90),
        (parry, 0.004, 0.88),
        (steel_rel, 0.004, 0.92),
        (chip, 0.006, 0.92),
        (crystal, 0.010, 0.65),
        (sub, 0.004, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=350.0, lom_cut_db=-4.0, him_cut_fc=1150.0, him_cut_db=1.2, shelf_fc=3200.0, shelf_db=3.2, air_fc=7500.0, air_db=2.2)
    return lumina_master_bus(
        raw,
        peak_db=-2.2,
        hp_hz=36.0,
        sub_boost_db=3.6,
        sub_fc=115.0,
        body_db=1.5,
        presence_db=3.0,
        lp_hz=17000.0,
        drive=1.52,
        max_dur=0.260,
        fade_out=0.026,
    )


def _build_dice_variant(variant: int) -> np.ndarray:
    """Authentic ivory/porcelain/wood dice tumbling & bouncing on a walnut board (3 variants)."""
    porcelain_skit = _lumina("porcelain-lid-skitter", punch=0.92, size=0.70, trim=False)
    hit_a = _norm_peak(_slice_window(porcelain_skit, 0.028, 0.055, fade_in=0.001, fade_out=0.014))
    hit_b = _norm_peak(_slice_window(porcelain_skit, 0.095, 0.055, fade_in=0.001, fade_out=0.014))
    hit_c = _norm_peak(_slice_window(porcelain_skit, 0.165, 0.055, fade_in=0.001, fade_out=0.014))
    porc_tip = _norm_peak(_lumina("settings-subtab-porcelain-tip", punch=0.92, size=0.66, max_dur=0.065))
    walnut = _norm_peak(_lumina("settings-tab-walnut-detent", punch=0.92, size=0.74, max_dur=0.080))
    rune = _norm_peak(_slice_around_peak(_lumina("wooden-rune-select", punch=0.90, size=0.72, trim=False), pre_sec=0.005, dur_sec=0.075))
    # Short trimmed hardwood bounce body (organic wood table resonance, no plastic ping)
    hw_body = _norm_peak(_slice_window(_lumina("basketball-hardwood-single-dribble", punch=0.90, size=0.70, pitch_shift=3.0, trim=False), 0.0, 0.070, fade_in=0.001, fade_out=0.022))

    if variant == 1:
        # Dice 1: Crisp double-facet ivory strike + warm walnut body + 2-bounce settle (0.225s)
        c1 = pitch_shift_resample(hit_a, -1.5, sr=SR)
        c2 = pitch_shift_resample(porc_tip, 1.0, sr=SR)
        c3 = pitch_shift_resample(hit_b, 0.5, sr=SR)
        w1 = pitch_shift_resample(walnut, -1.0, sr=SR)
        sub1 = sub_impact(dur=0.078, f0=112.0, f1=58.0, gain=0.34, tau=0.024, sr=SR)
        sub2 = sub_impact(dur=0.052, f0=122.0, f1=68.0, gain=0.16, tau=0.016, sr=SR)
        raw = mix_layers(
            (c1, 0.0, 0.96),
            (w1, 0.0, 0.96),
            (hw_body, 0.0, 0.55),
            (rune, 0.004, 0.58),
            (c2, 0.074, 0.76),
            (hit_c, 0.135, 0.54),
            (c3, 0.175, 0.34),
            (sub1, 0.0, 1.0),
            (sub2, 0.074, 1.0),
        )
        raw = _sculpt_eq(raw, lom_cut_fc=420.0, lom_cut_db=-1.2, him_cut_fc=900.0, him_cut_db=1.8, shelf_fc=3600.0, shelf_db=1.6, air_fc=7500.0, air_db=1.2)
        dur, pk_db, drv = 0.225, -2.8, 1.44
    elif variant == 2:
        # Dice 2: Lively triple-tumble + bright porcelain clatter + quick walnut settle (0.240s)
        c1 = pitch_shift_resample(porc_tip, 2.0, sr=SR)
        c2 = pitch_shift_resample(hit_a, 1.0, sr=SR)
        c3 = pitch_shift_resample(hit_b, 2.5, sr=SR)
        w1 = pitch_shift_resample(walnut, 1.0, sr=SR)
        hw2 = pitch_shift_resample(hw_body, 1.5, sr=SR)
        sub1 = sub_impact(dur=0.082, f0=110.0, f1=56.0, gain=0.34, tau=0.026, sr=SR)
        sub2 = sub_impact(dur=0.052, f0=124.0, f1=66.0, gain=0.18, tau=0.016, sr=SR)
        raw = mix_layers(
            (c1, 0.0, 0.95),
            (w1, 0.002, 0.98),
            (hw2, 0.002, 0.25),
            (c2, 0.052, 0.88),
            (rune, 0.054, 0.65),
            (c3, 0.118, 0.66),
            (hit_c, 0.172, 0.42),
            (sub1, 0.0, 1.0),
            (sub2, 0.052, 1.0),
        )
        raw = _sculpt_eq(raw, lom_cut_fc=500.0, lom_cut_db=-3.0, him_cut_fc=950.0, him_cut_db=1.5, shelf_fc=4200.0, shelf_db=1.4, air_fc=7200.0, air_db=1.4)
        dur, pk_db, drv = 0.240, -2.4, 1.50
    else:
        # Dice 3: Pre-roll tap + deep hardwood tray drop + warm 120-200 Hz oak resonance (0.275s)
        c1 = pitch_shift_resample(hit_a, -3.5, sr=SR)
        c2 = pitch_shift_resample(porc_tip, -1.5, sr=SR)
        c3 = pitch_shift_resample(hit_b, -2.0, sr=SR)
        w1 = pitch_shift_resample(walnut, -2.5, sr=SR)
        hw3 = pitch_shift_resample(hw_body, -2.0, sr=SR)
        sub1 = sub_impact(dur=0.105, f0=108.0, f1=52.0, gain=0.46, tau=0.034, sr=SR)
        sub2 = sub_impact(dur=0.062, f0=118.0, f1=62.0, gain=0.22, tau=0.020, sr=SR)
        raw = mix_layers(
            (c2, 0.0, 0.62),
            (c1, 0.018, 0.96),
            (w1, 0.018, 0.96),
            (hw3, 0.020, 0.62),
            (rune, 0.022, 0.56),
            (c2, 0.092, 0.78),
            (c3, 0.158, 0.58),
            (hit_c, 0.205, 0.38),
            (sub1, 0.018, 1.0),
            (sub2, 0.092, 1.0),
        )
        raw = _rbj_peaking(raw, 160.0, q=0.90, gain_db=2.4)
        raw = _sculpt_eq(raw, lom_cut_fc=450.0, lom_cut_db=1.8, him_cut_fc=900.0, him_cut_db=1.5, shelf_fc=3400.0, shelf_db=1.6, air_fc=7500.0, air_db=1.4)
        dur, pk_db, drv = 0.275, -2.8, 1.44

    return lumina_master_bus(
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
        fade_out=0.032 if variant == 3 else 0.022,
    )


def build_dice_1() -> np.ndarray:
    return _build_dice_variant(1)


def build_dice_2() -> np.ndarray:
    return _build_dice_variant(2)


def build_dice_3() -> np.ndarray:
    return _build_dice_variant(3)


def build_gui_in() -> np.ndarray:
    """Heavy leather-and-parchment tactical board/scroll unrolling & settling (~0.460s, ZERO steel drawers)."""
    flap = _norm_peak(_hp(_slice_around_peak(_lumina("canvas-pack-flap-search", punch=0.88, size=0.74, trim=False), pre_sec=0.045, dur_sec=0.32), 650.0))
    ledger = _norm_peak(_slice_around_peak(_lumina("ledger-opened-across-a-desk", punch=0.90, size=0.76, trim=False), pre_sec=0.025, dur_sec=0.30))
    corner = _norm_peak(_slice_around_peak(_lumina("a-page-corner-unfolded", punch=0.90, size=0.74, trim=False), pre_sec=0.020, dur_sec=0.22))
    latch = _norm_peak(_slice_around_peak(_lumina("wooden-chest-latch-release", punch=0.92, size=0.74, trim=False), pre_sec=0.012, dur_sec=0.14))
    plant = _norm_peak(_lumina("map-table-marker-plant", punch=0.95, size=0.78, pitch_shift=-1.0, max_dur=0.16))
    cover = _norm_peak(_slice_around_peak(_lumina("book-cover-shut", punch=0.95, size=0.78, pitch_shift=-0.5, trim=False), pre_sec=0.014, dur_sec=0.17))
    shelve = _norm_peak(_slice_around_peak(_lumina("ledger-snapped-shut-and-shelved", punch=0.92, size=0.76, trim=False), pre_sec=0.012, dur_sec=0.15))
    riser = sub_riser(dur=0.25, f0=48.0, f1=114.0, gain=0.16, sr=SR)
    hit = sub_impact(dur=0.165, f0=118.0, f1=42.0, gain=0.30, tau=0.046, sr=SR)
    raw = mix_layers(
        (latch, 0.0, 0.88),
        (corner, 0.006, 0.96),
        (ledger, 0.014, 0.96),
        (flap, 0.018, 0.78),
        (riser, 0.0, 1.0),
        (plant, 0.258, 1.02),
        (cover, 0.262, 0.92),
        (shelve, 0.264, 0.82),
        (hit, 0.262, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=260.0, lom_cut_db=-4.5, shelf_fc=3200.0, shelf_db=5.0, air_fc=7500.0, air_db=4.0)
    return lumina_master_bus(
        raw,
        peak_db=-2.5,
        hp_hz=38.0,
        sub_boost_db=2.6,
        sub_fc=115.0,
        body_db=1.4,
        presence_db=4.2,
        lp_hz=17000.0,
        drive=1.45,
        max_dur=0.460,
        fade_out=0.032,
    )


def build_gui_out() -> np.ndarray:
    """Heavy leather-and-parchment scroll folding & tucking shut (~0.390s, ZERO steel drawers)."""
    jrn = _norm_peak(_slice_around_peak(_lumina("field-journal-page-corner-turn", punch=0.92, size=0.72, trim=False), pre_sec=0.008, dur_sec=0.12))
    page = _norm_peak(_slice_around_peak(_lumina("book-page-turn", punch=0.90, size=0.72, pitch_shift=2.0, trim=False), pre_sec=0.018, dur_sec=0.20))
    flap = _norm_peak(_hp(_slice_around_peak(_lumina("canvas-pack-flap-search", punch=0.88, size=0.72, pitch_shift=1.5, trim=False), pre_sec=0.040, dur_sec=0.26), 800.0))
    shelve = _norm_peak(_slice_around_peak(_lumina("ledger-snapped-shut-and-shelved", punch=0.94, size=0.76, pitch_shift=0.5, trim=False), pre_sec=0.012, dur_sec=0.16))
    cover = _norm_peak(_slice_around_peak(_lumina("book-cover-shut", punch=0.92, size=0.76, trim=False), pre_sec=0.014, dur_sec=0.16))
    hit = sub_impact(dur=0.145, f0=114.0, f1=44.0, gain=0.36, tau=0.044, sr=SR)
    raw = mix_layers(
        (jrn, 0.0, 0.96),
        (page, 0.010, 0.96),
        (flap, 0.025, 0.78),
        (shelve, 0.184, 1.05),
        (cover, 0.188, 0.92),
        (hit, 0.188, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=290.0, lom_cut_db=-4.2, shelf_fc=3500.0, shelf_db=4.4, air_fc=7500.0, air_db=3.4)
    return lumina_master_bus(
        raw,
        peak_db=-3.4,
        hp_hz=38.0,
        sub_boost_db=3.2,
        sub_fc=115.0,
        body_db=1.4,
        presence_db=3.8,
        lp_hz=17000.0,
        drive=1.42,
        max_dur=0.390,
        fade_out=0.065,
    )


def _coin_pool() -> dict[str, np.ndarray]:
    """100% pure gold-pouch Lumina coin building blocks (ZERO coin-counter machines)."""
    pile_raw = _lumina("coin-pile-drop", punch=0.90, size=0.72, trim=False)
    purse_raw = _lumina("coins-swept-into-a-purse", punch=0.88, size=0.72, trim=False)
    pouch_close_raw = _lumina("leather-pouch-closes-over-coins", punch=0.90, size=0.74, trim=False)
    chime_raw = _lumina("coin-pickup-chime", punch=0.88, size=0.68, trim=False)
    shake_raw = _lumina("empty-coin-pouch-shakes-flat", punch=0.86, size=0.72, trim=False)

    # Extract crisp isolated gold coin hits & bright rings from organic recordings
    clink_a = _norm_peak(_slice_around_peak(chime_raw, pre_sec=0.010, dur_sec=0.14, fade_out=0.040))
    clink_b = _norm_peak(_slice_window(pile_raw, 0.305, 0.12, fade_in=0.002, fade_out=0.035))
    clink_c = _norm_peak(_slice_window(purse_raw, 0.310, 0.13, fade_in=0.002, fade_out=0.035))
    settle = _norm_peak(_slice_around_peak(pouch_close_raw, pre_sec=0.025, dur_sec=0.22, fade_out=0.045))
    pouch_rustle = _norm_peak(_slice_around_peak(shake_raw, pre_sec=0.030, dur_sec=0.24, fade_out=0.045))
    clasp = _norm_peak(_slice_around_peak(_lumina("leather-pouch-clasp-opened", punch=0.88, size=0.72, trim=False), pre_sec=0.015, dur_sec=0.15, fade_out=0.030))
    spoon_ping = _norm_peak(_hp(_slice_window(_lumina("ceramic-cup-catches-a-spoon", punch=0.86, size=0.62, trim=False), 0.0, 0.16, fade_in=0.001, fade_out=0.045), 1400.0))

    return {
        "clink_a": clink_a,
        "clink_b": clink_b,
        "clink_c": clink_c,
        "settle": settle,
        "rustle": pouch_rustle,
        "clasp": clasp,
        "ping": spoon_ping,
        "pile": _norm_peak(_slice_window(pile_raw, 0.12, 0.85, fade_in=0.015, fade_out=0.055)),
        "purse": _norm_peak(_slice_window(purse_raw, 0.08, 0.70, fade_in=0.015, fade_out=0.055)),
    }


def build_coin_few_1() -> np.ndarray:
    """2-3 dense gold coin clinks + leather-pouch weight + golden ring (~0.400s)."""
    c = _coin_pool()
    c_hi1 = pitch_shift_resample(c["clink_b"], 2.5, sr=SR)
    c_hi2 = pitch_shift_resample(c["clink_a"], 4.5, sr=SR)
    ping1 = pitch_shift_resample(c["ping"], 1.5, sr=SR)
    ping2 = pitch_shift_resample(c["ping"], 3.5, sr=SR)
    thump = sub_impact(dur=0.095, f0=128.0, f1=62.0, gain=0.28, tau=0.028, sr=SR)
    raw = mix_layers(
        (c["clink_b"], 0.0, 1.02),
        (ping1, 0.002, 0.55),
        (c_hi1, 0.068, 0.96),
        (ping2, 0.072, 0.55),
        (c_hi2, 0.175, 0.80),
        (c["settle"], 0.165, 0.72),
        (thump, 0.0, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=340.0, lom_cut_db=-1.5, him_cut_fc=1650.0, him_cut_db=2.5, shelf_fc=3600.0, shelf_db=1.6, air_fc=7500.0, air_db=1.2)
    n_target = int(round(0.400 * SR))
    if len(raw) < n_target:
        raw = np.pad(raw, (0, n_target - len(raw)))
    return lumina_master_bus(
        raw,
        peak_db=-2.4,
        hp_hz=40.0,
        sub_boost_db=2.8,
        sub_fc=122.0,
        body_db=1.8,
        presence_db=2.4,
        lp_hz=15500.0,
        drive=1.48,
        trim=False,
        max_dur=0.400,
        fade_out=0.075,
    )


def build_coin_few_2() -> np.ndarray:
    """Heavier 2-3 gold coins swept from leather pouch + golden shimmer decay (~0.460s)."""
    c = _coin_pool()
    clasp_tight = _norm_peak(_slice_around_peak(c["clasp"], pre_sec=0.008, dur_sec=0.085, fade_out=0.020))
    c_lo = pitch_shift_resample(c["clink_c"], -1.5, sr=SR)
    c_hi = pitch_shift_resample(c["clink_a"], 3.0, sr=SR)
    ping_gold = pitch_shift_resample(c["ping"], 2.5, sr=SR)
    sub = sub_impact(dur=0.11, f0=118.0, f1=48.0, gain=0.26, tau=0.032, sr=SR)
    raw = mix_layers(
        (clasp_tight, 0.0, 0.82),
        (c["clink_c"], 0.032, 0.96),
        (c_lo, 0.098, 0.92),
        (ping_gold, 0.102, 0.52),
        (c_hi, 0.142, 0.78),
        (c["rustle"], 0.130, 0.58),
        (c["settle"], 0.170, 0.70),
        (sub, 0.0, 1.0),
    )
    raw = _rbj_peaking(raw, 220.0, q=0.85, gain_db=2.5)
    raw = _sculpt_eq(raw, him_cut_fc=1200.0, him_cut_db=-1.5, shelf_fc=3600.0, shelf_db=2.0, air_fc=6800.0, air_db=1.0)
    return lumina_master_bus(
        raw,
        peak_db=-3.2,
        hp_hz=40.0,
        sub_boost_db=2.8,
        sub_fc=120.0,
        body_db=1.8,
        presence_db=2.4,
        lp_hz=17000.0,
        drive=1.35,
        max_dur=0.460,
        fade_out=0.065,
    )


def build_coin_pour_1() -> np.ndarray:
    """1.00s accelerating gold coin pouch pour -> heavy leather settle at 0.74s -> 2 thick gold clinks."""
    c = _coin_pool()
    pile_lo = pitch_shift_resample(c["pile"], -2.0, sr=SR)
    purse_hi = pitch_shift_resample(c["purse"], 2.0, sr=SR)
    clink_a = pitch_shift_resample(c["clink_a"], 3.0, sr=SR)
    clink_b = pitch_shift_resample(c["clink_b"], 3.5, sr=SR)
    clink_b2 = pitch_shift_resample(c["clink_b"], 5.5, sr=SR)
    clink_c2 = pitch_shift_resample(c["clink_c"], 4.0, sr=SR)

    raw = mix_layers(
        (c["clasp"], 0.0, 0.82),
        (c["purse"], 0.02, 0.78),
        (c["pile"], 0.12, 0.86),
        (pile_lo, 0.24, 0.80),
        (purse_hi, 0.34, 0.82),
        (c["clink_c"], 0.45, 0.78),
        (clink_a, 0.56, 0.76),
        (c["rustle"], 0.62, 0.70),
        # Heavy leather pouch settle thump at 0.735s
        (c["settle"], 0.72, 1.00),
        (sub_impact(dur=0.16, f0=124.0, f1=64.0, gain=0.34, tau=0.048, sr=SR), 0.735, 1.0),
        # 2 isolated thick gold coin clinks at 0.84s and 0.905s (from coin-pile-drop, no porcelain spoon ping)
        (clink_b, 0.840, 0.88),
        (clink_c2, 0.842, 0.46),
        (clink_b2, 0.905, 0.76),
        (clink_a, 0.907, 0.40),
    )
    raw = _sculpt_eq(raw, him_cut_fc=1300.0, him_cut_db=-1.5, shelf_fc=4200.0, shelf_db=0.3, air_fc=7500.0, air_db=0.8)
    n_target = int(round(1.00 * SR))
    if len(raw) < n_target:
        raw = np.pad(raw, (0, n_target - len(raw)))
    return lumina_master_bus(
        raw,
        peak_db=-3.0,
        hp_hz=38.0,
        sub_boost_db=2.6,
        sub_fc=120.0,
        body_db=1.8,
        presence_db=1.8,
        lp_hz=17000.0,
        drive=1.35,
        trim=False,
        max_dur=1.00,
        fade_out=0.040,
    )


def _build_long_coin_pour(target_dur: float, seed: int) -> np.ndarray:
    """Organic 3-stage heavy gold coin pouch & chest torrent (non-periodic sub-slices + late bounces)."""
    c = _coin_pool()
    rng = np.random.default_rng(seed)

    pile_variants = [pitch_shift_resample(c["pile"], st, sr=SR) for st in (-4.0, -1.5, 1.0, 3.5)]
    purse_variants = [pitch_shift_resample(c["purse"], st, sr=SR) for st in (-3.0, 0.0, 2.5)]
    clink_variants = [pitch_shift_resample(c["clink_b"], st, sr=SR) for st in (-2.5, 0.5, 3.0, 5.0, 6.5)]
    chime_variants = [pitch_shift_resample(c["clink_a"], st, sr=SR) for st in (-1.0, 2.0, 4.0, 6.0)]
    ping_variants = [pitch_shift_resample(c["ping"], st, sr=SR) for st in (-1.0, 1.5, 3.5, 5.5)]
    chest_dump = _norm_peak(_slice_around_peak(_lumina("wooden-chest-open", punch=0.86, size=0.82, trim=False), pre_sec=0.030, dur_sec=0.30))
    chest_clank = _norm_peak(_lumina("wooden-chest-shut", punch=0.88, size=0.80, max_dur=0.14))

    layers: list[tuple[np.ndarray, float, float]] = [
        (chest_dump, 0.0, 0.58),
        (c["clasp"], 0.0, 0.92),
        (sub_impact(dur=0.18, f0=125.0, f1=64.0, gain=0.36, tau=0.055, sr=SR), 0.0, 1.0),
    ]

    torrent_end = target_dur - 0.52
    t_body = 0.03
    while t_body < torrent_end - 0.18:
        if target_dur > 2.5 and (0.94 <= t_body <= 1.16 or 1.78 <= t_body <= 1.98):
            # Dynamic ebb-and-flow breathing room in 3.0s pour
            t_body += float(rng.uniform(0.18, 0.28))
            continue
        pv_full = pile_variants[int(rng.integers(0, len(pile_variants)))]
        sl_start = float(rng.uniform(0.0, 0.30))
        sl_dur = float(rng.uniform(0.28, 0.52))
        pv = _slice_window(pv_full, sl_start, sl_dur, fade_in=0.025, fade_out=0.055)
        if target_dur > 2.5:
            swell = 0.62 + 0.52 * float(np.sin(np.pi * (t_body / max(0.5, torrent_end)) * 2.5) ** 2)
        else:
            swell = 0.85 + 0.35 * float(np.sin(np.pi * (t_body / max(0.5, torrent_end)) * 2.2))
        layers.append((pv, t_body, float(rng.uniform(0.56, 0.84)) * swell))
        if t_body + 0.14 < torrent_end:
            pu_full = purse_variants[int(rng.integers(0, len(purse_variants)))]
            pu = _slice_window(pu_full, float(rng.uniform(0.0, 0.22)), float(rng.uniform(0.24, 0.44)), fade_in=0.020, fade_out=0.050)
            layers.append((pu, t_body + float(rng.uniform(0.07, 0.19)), float(rng.uniform(0.46, 0.74)) * swell))
        layers.append((
            sub_impact(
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

    t_clink = 0.05
    while t_clink < torrent_end:
        if target_dur > 2.5 and (0.98 <= t_clink <= 1.14 or 1.82 <= t_clink <= 1.96):
            t_clink += float(rng.uniform(0.09, 0.15))
            continue
        burst_n = int(rng.choice([1, 2, 3], p=[0.42, 0.36, 0.22]))
        for b in range(burst_n):
            bt = t_clink + b * float(rng.uniform(0.018, 0.052))
            if bt >= torrent_end:
                break
            iv = clink_variants[int(rng.integers(0, len(clink_variants)))]
            cv = chime_variants[int(rng.integers(0, len(chime_variants)))]
            pk = ping_variants[int(rng.integers(0, len(ping_variants)))]
            amp = float(rng.uniform(0.46, 0.84))
            layers.append((iv, bt, amp))
            layers.append((cv, bt + 0.002, amp * 0.55))
            layers.append((pk, bt + 0.002, amp * 0.45))
        if rng.random() < 0.42:
            layers.append((c["rustle"], t_clink + 0.015, float(rng.uniform(0.42, 0.66))))
        t_clink += float(rng.uniform(0.055, 0.235))

    if target_dur <= 2.2:
        for pt, st_idx in ((0.47, 3), (0.88, 4), (1.26, 2), (1.49, 4)):
            layers.append((clink_variants[st_idx], pt, 0.86))
            layers.append((chime_variants[min(3, st_idx - 1)], pt + 0.002, 0.72))
    else:
        for ct in (1.38, 2.18):
            layers.append((c["settle"], ct, 0.78))
            layers.append((c["rustle"], ct + 0.015, 0.68))
            layers.append((sub_impact(dur=0.14, f0=114.0, f1=62.0, gain=0.18, tau=0.044, sr=SR), ct, 1.0))
        for pt, st_idx in ((0.52, 3), (1.06, 4), (1.62, 2), (2.02, 4)):
            layers.append((clink_variants[st_idx], pt, 0.84))
            layers.append((chime_variants[min(3, st_idx - 1)], pt + 0.002, 0.70))

    settle_t = target_dur - 0.50
    layers.append((c["settle"], settle_t, 0.96))
    layers.append((sub_impact(dur=0.18, f0=118.0, f1=62.0, gain=0.24, tau=0.056, sr=SR), settle_t, 1.0))

    late_offsets = [0.12, 0.26, 0.40] if target_dur > 2.5 else [0.14, 0.29, 0.41]
    for j, off in enumerate(late_offsets):
        lt = settle_t + off
        if lt < target_dur - 0.06:
            amp = 0.82 - j * 0.14
            layers.append((clink_variants[(j + 2) % len(clink_variants)], lt, amp))
            layers.append((chime_variants[(j + 1) % len(chime_variants)], lt + 0.002, amp * 0.72))

    raw = mix_layers(*layers, sr=SR)
    raw = _sculpt_eq(raw, him_cut_fc=1350.0, him_cut_db=0.5, shelf_fc=3800.0, shelf_db=2.0, air_fc=8000.0, air_db=2.2)
    n_target = int(round(target_dur * SR))
    if len(raw) < n_target:
        raw = np.pad(raw, (0, n_target - len(raw)))
    return lumina_master_bus(
        raw,
        peak_db=-2.2,
        hp_hz=38.0,
        sub_boost_db=2.4,
        sub_fc=125.0,
        body_db=1.6,
        presence_db=2.6,
        lp_hz=17500.0,
        drive=1.46,
        trim=False,
        max_dur=target_dur,
        fade_out=0.045,
    )


def build_coin_pour_2() -> np.ndarray:
    return _build_long_coin_pour(2.00, seed=202602)


def build_coin_pour_3() -> np.ndarray:
    return _build_long_coin_pour(3.00, seed=202603)


def build_count_tick() -> np.ndarray:
    """Wooden abacus / porcelain pip count tick with warm low-mid wood body (~0.090s)."""
    tip = _norm_peak(_lumina("settings-subtab-porcelain-tip", punch=0.92, size=0.66, pitch_shift=1.5, max_dur=0.080))
    walnut = _norm_peak(_lumina("settings-tab-walnut-detent", punch=0.92, size=0.68, pitch_shift=2.0, max_dur=0.082))
    rune = _norm_peak(_slice_around_peak(_lumina("wooden-rune-select", punch=0.90, size=0.68, pitch_shift=2.5, trim=False), pre_sec=0.004, dur_sec=0.080))
    sub = sub_impact(dur=0.068, f0=132.0, f1=54.0, gain=0.24, tau=0.019, sr=SR)
    raw = mix_layers((tip, 0.0, 1.00), (walnut, 0.0, 0.90), (rune, 0.001, 0.65), (sub, 0.0, 1.0))
    raw = _rbj_peaking(raw, 280.0, q=0.85, gain_db=2.2)
    raw = _sculpt_eq(raw, shelf_fc=4000.0, shelf_db=1.0, air_fc=7500.0, air_db=1.2)
    return lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=42.0,
        sub_boost_db=2.8,
        sub_fc=122.0,
        body_db=2.2,
        presence_db=2.0,
        lp_hz=16500.0,
        drive=1.42,
        max_dur=0.090,
        fade_out=0.016,
    )


def build_nav_press() -> np.ndarray:
    """Crisp carved-stone / porcelain navigation snap (~0.110s, distinct from ui_click)."""
    plant = _norm_peak(_lumina("map-table-marker-plant", punch=0.96, size=0.74, pitch_shift=1.0, max_dur=0.10))
    tip = _norm_peak(_lumina("settings-subtab-porcelain-tip", punch=0.94, size=0.66, pitch_shift=0.5, max_dur=0.09))
    crystal = _norm_peak(_hp(_lumina("crystal-pickup-tick", punch=0.90, size=0.64, pitch_shift=2.0, max_dur=0.09), 1800.0))
    sub = sub_impact(dur=0.085, f0=128.0, f1=48.0, gain=0.28, tau=0.025, sr=SR)
    raw = mix_layers((plant, 0.0, 1.04), (tip, 0.0, 0.96), (crystal, 0.002, 0.62), (sub, 0.0, 1.0))
    raw = _sculpt_eq(raw, lom_cut_fc=370.0, lom_cut_db=-4.2, shelf_fc=3200.0, shelf_db=4.2, air_fc=7500.0, air_db=2.8)
    return lumina_master_bus(
        raw,
        peak_db=-2.6,
        hp_hz=40.0,
        sub_boost_db=3.0,
        sub_fc=118.0,
        body_db=1.2,
        presence_db=3.6,
        lp_hz=16500.0,
        drive=1.46,
        max_dur=0.110,
        fade_out=0.018,
    )


def build_pot_open() -> np.ndarray:
    """Wooden chest / burlap satchel / timber lid open with crisp unseal pop (~0.380s)."""
    cork = _norm_peak(_hp(_slice_around_peak(_lumina("bottle-cork-pull", punch=0.92, size=0.72, pitch_shift=1.5, trim=False), pre_sec=0.010, dur_sec=0.14), 400.0))
    latch = _norm_peak(_slice_around_peak(_lumina("wooden-chest-latch-release", punch=0.94, size=0.74, pitch_shift=1.0, trim=False), pre_sec=0.010, dur_sec=0.15))
    sack = _norm_peak(_hp(_slice_around_peak(_lumina("burlap-feed-sack-open", punch=0.90, size=0.72, trim=False), pre_sec=0.018, dur_sec=0.22), 450.0))
    creak = _norm_peak(_hp(_slice_around_peak(_lumina("barn-timber-creak", punch=0.86, size=0.74, pitch_shift=2.0, trim=False), pre_sec=0.018, dur_sec=0.20), 450.0))
    chest = _norm_peak(_slice_around_peak(_lumina("wooden-chest-open", punch=0.90, size=0.78, trim=False), pre_sec=0.022, dur_sec=0.28))
    sub = sub_impact(dur=0.135, f0=112.0, f1=50.0, gain=0.25, tau=0.038, sr=SR)
    raw = mix_layers(
        (cork, 0.0, 0.92),
        (latch, 0.004, 1.00),
        (sack, 0.012, 0.85),
        (creak, 0.022, 0.45),
        (chest, 0.020, 0.95),
        (sub, 0.016, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=290.0, lom_cut_db=-4.6, shelf_fc=3500.0, shelf_db=4.2, air_fc=7500.0, air_db=3.2)
    return lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=40.0,
        sub_boost_db=2.4,
        sub_fc=115.0,
        body_db=1.4,
        presence_db=3.8,
        lp_hz=17000.0,
        drive=1.42,
        max_dur=0.380,
        fade_out=0.032,
    )


def build_pot_close() -> np.ndarray:
    """Wooden chest / ceramic lid shut + crisp rim clack & latch catch (~0.260s)."""
    porc = _norm_peak(_slice_window(_lumina("porcelain-lid-skitter", punch=0.94, size=0.72, trim=False), 0.025, 0.12, fade_in=0.001, fade_out=0.025))
    chest_shut = _norm_peak(_slice_around_peak(_lumina("wooden-chest-shut", punch=0.94, size=0.78, trim=False), pre_sec=0.012, dur_sec=0.20))
    cover = _norm_peak(_slice_around_peak(_lumina("book-cover-shut", punch=0.90, size=0.76, pitch_shift=-1.0, trim=False), pre_sec=0.015, dur_sec=0.17))
    latch = _norm_peak(_slice_around_peak(_lumina("wooden-chest-latch-release", punch=0.92, size=0.74, pitch_shift=-1.5, trim=False), pre_sec=0.010, dur_sec=0.12))
    sub = sub_impact(dur=0.145, f0=116.0, f1=48.0, gain=0.26, tau=0.040, sr=SR)
    raw = mix_layers(
        (porc, 0.0, 1.05),
        (chest_shut, 0.010, 1.00),
        (cover, 0.016, 0.65),
        (latch, 0.022, 1.00),
        (sub, 0.012, 1.0),
    )
    raw = _sculpt_eq(raw, lom_cut_fc=330.0, lom_cut_db=-3.8, him_cut_fc=1150.0, him_cut_db=1.6, shelf_fc=2800.0, shelf_db=3.2, air_fc=7500.0, air_db=2.2)
    return lumina_master_bus(
        raw,
        peak_db=-2.8,
        hp_hz=38.0,
        sub_boost_db=2.4,
        sub_fc=115.0,
        body_db=1.4,
        presence_db=3.0,
        lp_hz=16500.0,
        drive=1.45,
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
    """Render all 24 pure-organic `ui` clips, validate each WAV, and build audition reel."""
    assert tuple(sorted(BUILDERS.keys())) == CLIP_NAMES, "CLIP_NAMES mismatch!"
    os.makedirs(TMP_DIR, exist_ok=True)
    take_root = os.path.join(PROJECT_ROOT, "Captures", "sfx_lumina_organic_retakes", f"take_{take}")
    clip_dir = os.path.join(take_root, "ui")
    os.makedirs(clip_dir, exist_ok=True)

    checks: dict[str, dict[str, object]] = {}
    for name in CLIP_NAMES:
        audio = BUILDERS[name]()
        chk = audio_check(audio, sr=SR)
        if not chk.get("ok"):
            raise RuntimeError(f"audio_check failed for {name}: {chk}")
        out_path = os.path.join(clip_dir, f"{name}.wav")
        save_wav(out_path, audio, sr=SR)
        checks[name] = chk
        print(
            f"  [{name:12s}] dur={chk['dur']:.3f}s | pk={chk['peak_db']:6.2f} dB | "
            f"rms={chk['rms_db']:6.2f} dB | sub={chk['sub_pct']:5.1f}% | pres={chk['presence_pct']:5.1f}%"
        )

    reel_wav = os.path.join(take_root, "ui_reel.wav")
    reel_txt = os.path.join(take_root, "ui_reel.txt")
    reel_info = build_audition_reel(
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
    parser = argparse.ArgumentParser(description="Generate Pure Organic Lumina SFX pack `ui` (24 clips).")
    parser.add_argument("--take", type=int, default=DEFAULT_TAKE, help="Take number (default: 1)")
    args = parser.parse_args()
    generate_pack(take=args.take)


if __name__ == "__main__":
    main()
