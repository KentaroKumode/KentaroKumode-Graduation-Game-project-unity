"""Heavy Physical-PCM GBA DirectSound SFX Builder (Take 4 — Zero Cheesy Synths, Full Sub-Bass Weight).

Built strictly from real/physical & acoustic PCM sources (`Captures/sfx_backup_20261204/Game2DSfx` and
`Captures/sfx_backup_realistic_v2_20261204/Game2DSfx`), tightened dry, weighted with genuine 40-160 Hz
sub-bass punch, and unified through a single crisp 16.4-18.1 kHz 8-bit GBA DirectSound sampler bus.
"""
from __future__ import annotations

import os
import sys
from math import gcd
from pathlib import Path
import numpy as np
import soundfile as sf
from scipy.ndimage import uniform_filter1d
from scipy.signal import butter, resample_poly, sosfilt

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sfx_fe_seima_dsp import build_audition_reel, save_wav

SR = 22050
ROOT = str(Path(__file__).resolve().parents[1])
ORIG_DIR = os.path.join(ROOT, r"Captures\sfx_backup_20261204\Game2DSfx")
REAL_DIR = os.path.join(ROOT, r"Captures\sfx_backup_realistic_v2_20261204\Game2DSfx")
OUT_BASE = os.path.join(ROOT, r"Captures\sfx_fe_seima_retakes\take_4")

PACKS = {
    "combat": [
        "battle_start", "block", "charge_shield", "charge_shield_crit",
        "crit_axe", "crit_shield", "defeat", "enemy_appear",
        "hit_axe", "hit_crit", "hit_enemy", "hit_shield",
        "hit_slash", "hurt", "slash_swing", "victory",
        "flare_burst", "flare_launch",
    ],
    "world": [
        "alert", "caught", "chase_hit", "chase_riser",
        "crumble", "familiar", "floor_up", "lost",
        "lure_hit", "lure_set", "node_hover", "radar_1",
        "radar_2", "radar_3", "recon", "sink",
        "step", "wx_fog", "wx_hail", "wx_sand", "wx_snow",
    ],
    "ui": [
        "coin_few_1", "coin_few_2", "coin_pour_1", "coin_pour_2", "coin_pour_3",
        "count_tick", "decide", "dice_1", "dice_2", "dice_3",
        "gui_in", "gui_out", "nav_press", "pot_close", "pot_open",
        "ui_cancel", "ui_click", "ui_close", "ui_confirm", "ui_error",
        "ui_hover", "ui_open", "ui_tab", "wire",
    ],
}


def _mono64(x: np.ndarray) -> np.ndarray:
    a = np.asarray(x, dtype=np.float64)
    if a.ndim > 1:
        a = a.mean(axis=1)
    return np.nan_to_num(a.ravel(), nan=0.0, posinf=0.0, neginf=0.0)


def _resample(x: np.ndarray, src_sr: int, dst_sr: int) -> np.ndarray:
    if src_sr == dst_sr or len(x) == 0:
        return x.astype(np.float64, copy=False)
    g = gcd(int(src_sr), int(dst_sr))
    return resample_poly(x, int(dst_sr) // g, int(src_sr) // g).astype(np.float64)


def load_src(which: str, name: str) -> np.ndarray:
    d = ORIG_DIR if which == "orig" else REAL_DIR
    p = os.path.join(d, f"{name}.wav")
    x, fs = sf.read(p, dtype="float64", always_2d=False)
    y = _mono64(x)
    y -= float(np.mean(y))
    if int(fs) != SR:
        y = _resample(y, int(fs), SR)
        y -= float(np.mean(y))
    pk = float(np.max(np.abs(y)))
    if pk > 1e-9:
        y = y / pk
    return y


def _hp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    if len(x) < 16 or hz <= 0:
        return x
    sos = butter(order, min(hz, SR * 0.45), btype="highpass", fs=SR, output="sos")
    return sosfilt(sos, x)


def _lp(x: np.ndarray, hz: float, order: int = 2) -> np.ndarray:
    if len(x) < 16 or hz <= 0 or hz >= SR * 0.48:
        return x
    sos = butter(order, min(hz, SR * 0.48), btype="lowpass", fs=SR, output="sos")
    return sosfilt(sos, x)


def _peq(x: np.ndarray, fc: float, q: float, gain_db: float) -> np.ndarray:
    if len(x) < 16 or abs(gain_db) < 1e-4 or fc <= 0 or fc >= SR * 0.48:
        return x
    a = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * np.pi * fc / SR
    alpha = np.sin(w0) / (2.0 * max(0.1, q))
    b0, b1, b2 = 1 + alpha * a, -2 * np.cos(w0), 1 - alpha * a
    a0, a1, a2 = 1 + alpha / a, -2 * np.cos(w0), 1 - alpha / a
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, x)


def _low_shelf(x: np.ndarray, fc: float, gain_db: float, q: float = 0.707) -> np.ndarray:
    if len(x) < 16 or abs(gain_db) < 1e-4:
        return x
    a = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * np.pi * fc / SR
    cw = np.cos(w0)
    sw = np.sin(w0)
    alpha = sw / (2.0 * q)
    sqa = 2.0 * np.sqrt(a) * alpha
    b0 = a * ((a + 1) - (a - 1) * cw + sqa)
    b1 = 2 * a * ((a - 1) - (a + 1) * cw)
    b2 = a * ((a + 1) - (a - 1) * cw - sqa)
    a0 = (a + 1) + (a - 1) * cw + sqa
    a1 = -2 * ((a - 1) + (a + 1) * cw)
    a2 = (a + 1) + (a - 1) * cw - sqa
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, x)


def _taper_end(x: np.ndarray, fade_sec: float) -> np.ndarray:
    n = min(len(x) // 2, max(4, int(round(fade_sec * SR))))
    if n > 0:
        x[-n:] *= 0.5 * (1.0 + np.cos(np.linspace(0.0, np.pi, n)))
    return x


def _taper_start(x: np.ndarray, fade_sec: float = 0.0005) -> np.ndarray:
    n = min(len(x) // 4, max(2, int(round(fade_sec * SR))))
    if n > 0:
        x[:n] *= 0.5 * (1.0 - np.cos(np.linspace(0.0, np.pi, n)))
    return x


def dry_trim(
    x: np.ndarray,
    max_dur: float | None = None,
    trim_db: float = -42.0,
    gate_db: float | None = -26.0,
    fade_out: float = 0.020,
    start_sec: float = 0.0,
) -> np.ndarray:
    """Remove dead silence and realistic room reverb tails while keeping crisp impact attack."""
    y = _mono64(x)
    if start_sec > 0.0:
        i0 = min(len(y) - 1, int(round(start_sec * SR)))
        y = y[i0:].copy()
    pk = float(np.max(np.abs(y)))
    if pk < 1e-10:
        return y
    thr = pk * (10.0 ** (trim_db / 20.0))
    hits = np.where(np.abs(y) >= thr)[0]
    if len(hits) > 0:
        s0 = max(0, int(hits[0]) - int(0.0012 * SR))
        y = y[s0:].copy()
        if s0 > 0:
            _taper_start(y, 0.0005)

    # Downward room-tail expander after main transient
    if gate_db is not None and len(y) > 48:
        win = max(8, int(0.012 * SR))
        rms = np.sqrt(uniform_filter1d(y * y, size=win, mode="nearest") + 1e-18)
        pk_i = int(np.argmax(np.abs(y)))
        g_thr = pk * (10.0 ** (gate_db / 20.0))
        post = rms[pk_i:]
        ratio = np.clip(post / max(g_thr, 1e-12), 0.0, 1.0)
        gain = np.ones(len(y), dtype=np.float64)
        gain[pk_i:] = uniform_filter1d(np.where(post < g_thr, ratio ** 2.0, 1.0), size=max(8, int(0.016 * SR)), mode="nearest")
        gain[pk_i] = 1.0
        y *= gain

    if max_dur is not None:
        mn = max(16, int(round(max_dur * SR)))
        if len(y) > mn:
            y = y[:mn].copy()

    # Trim trailing dead air
    hits2 = np.where(np.abs(y) >= pk * (10.0 ** ((trim_db - 4) / 20.0)))[0]
    if len(hits2) > 0:
        end_i = min(len(y), int(hits2[-1]) + int(round(max(fade_out, 0.015) * SR)))
        y = y[:end_i].copy()

    _taper_end(y, min(fade_out, len(y) / SR * 0.45))
    return y


def sub_punch(dur: float = 0.14, f0: float = 105.0, f1: float = 38.0, gain: float = 0.45, tau: float = 0.055) -> np.ndarray:
    """Pure felt sub-bass chest thump (no audible synth pitch, purely physical impact weight)."""
    n = max(16, int(round(dur * SR)))
    t = np.arange(n, dtype=np.float64) / SR
    f = f1 + (f0 - f1) * np.exp(-t / 0.022)
    ph = 2.0 * np.pi * np.cumsum(f) / SR
    y = np.sin(ph) * np.exp(-t / tau)
    y = _lp(y, 170.0, order=2)
    _taper_start(y, 0.0012)
    _taper_end(y, min(0.020, dur * 0.35))
    pk = float(np.max(np.abs(y)))
    if pk > 1e-9:
        y = y / pk * gain
    return y


def sub_swell(dur: float, f0: float = 52.0, f1: float = 118.0, gain: float = 0.38) -> np.ndarray:
    """Pure felt low-end physical charge swell (sub-140 Hz body weight, zero synth melody)."""
    n = max(16, int(round(dur * SR)))
    t = np.arange(n, dtype=np.float64) / SR
    u = t / max(dur, 1e-4)
    f = f0 + (f1 - f0) * (u ** 1.6)
    ph = 2.0 * np.pi * np.cumsum(f) / SR
    env = (u ** 1.3) * np.exp(-np.maximum(0.0, u - 0.85) / 0.08)
    y = np.sin(ph) * env
    y = _lp(y, 165.0, order=2)
    _taper_start(y, 0.015)
    _taper_end(y, 0.030)
    pk = float(np.max(np.abs(y)))
    if pk > 1e-9:
        y = y / pk * gain
    return y


def mix_layers(*items) -> np.ndarray:
    """Mix list of (sig, t_sec, gain) tuples cleanly."""
    parsed = []
    max_len = 1
    for sig, t0, g in items:
        s = _mono64(sig) * float(g)
        i0 = max(0, int(round(float(t0) * SR)))
        parsed.append((s, i0))
        max_len = max(max_len, i0 + len(s))
    out = np.zeros(max_len, dtype=np.float64)
    for s, i0 in parsed:
        out[i0 : i0 + len(s)] += s
    return out


def gba_heavy_pcm_bus(
    x: np.ndarray,
    peak_db: float = -5.5,
    ds_rate: int = 16384,
    bits: int = 8,
    hp_hz: float = 38.0,
    lp_hz: float = 8600.0,
    sub_boost_db: float = 3.0,
    presence_db: float = 1.0,
    zoh_blend: float = 0.22,
    drive: float = 1.35,
    loop_sec: float = 0.0,
) -> np.ndarray:
    """Unified Heavy Punchy GBA DirectSound 8-bit PCM Sampler Bus.

    - Preserves full 40-160 Hz sub-bass weight (`hp_hz=38 Hz`) + warm chest low-shelf (`sub_boost_db`).
    - Keeps crisp open 2.5-8 kHz clarity (`lp_hz=8600 Hz` gentle 2nd-order) while stripping >10 kHz studio air.
    - Bakes every sound into the same authentic GBA DirectSound 16.4-18.1 kHz 8-bit PCM texture (`zoh_blend`).
    """
    y = _mono64(x)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)
    y -= float(np.mean(y))
    if float(np.max(np.abs(y))) < 1e-10:
        return np.zeros(len(y), dtype=np.float32)

    # 1. Sub-bass preservation + chest weight + open presence + gentle GBA DAC ceiling
    y = _hp(y, hp_hz, order=2)
    if abs(sub_boost_db) > 0.05:
        y = _low_shelf(y, 135.0, sub_boost_db, q=0.72)
    if abs(presence_db) > 0.05:
        y = _peq(y, 3200.0, q=0.75, gain_db=presence_db)
    y = _lp(y, lp_hz, order=2)
    y -= float(np.mean(y))

    # 2. Gentle warm saturation for solid GBA punch (keeps impacts dense, never flimsy)
    pk0 = float(np.max(np.abs(y)))
    if pk0 > 1e-10 and drive > 1.01:
        y = np.tanh((y / pk0) * drive) / np.tanh(drive) * pk0

    # 3. Authentic GBA DirectSound 8-bit PCM sampler stage
    orig_len = len(y)
    pk_pre = float(np.max(np.abs(y)))
    if pk_pre > 1e-10:
        y_n = y / pk_pre * 0.94
        y_ds = _resample(y_n, SR, ds_rate) if ds_rate != SR else y_n.copy()
        scale = float((1 << (bits - 1)) - 1)  # 127 for 8-bit signed PCM
        rng = np.random.default_rng(20041007)
        dither = (rng.uniform(-0.5, 0.5, len(y_ds)) + rng.uniform(-0.5, 0.5, len(y_ds))) / scale
        y_ds = np.clip(np.round((y_ds + dither) * scale) / scale, -1.0, 1.0)
        if ds_rate != SR:
            y_sm = _resample(y_ds, ds_rate, SR)
            y_sm = y_sm[:orig_len] if len(y_sm) >= orig_len else np.pad(y_sm, (0, orig_len - len(y_sm)))
            idx = np.minimum((np.arange(orig_len, dtype=np.float64) * ds_rate / SR).astype(int), len(y_ds) - 1)
            y_zoh = y_ds[idx]
            y = (1.0 - zoh_blend) * y_sm + zoh_blend * y_zoh
            # Gentle anti-harsh ceiling after ZOH blend
            y = _lp(y, min(lp_hz + 600.0, 9600.0), order=2)
        else:
            y = y_ds

    # 4. Exact seamless loop crossfade OR clean one-shot edge fades
    if loop_sec > 0.0:
        target_n = int(round(loop_sec * SR))
        fade_n = int(round(0.35 * SR))
        need = target_n + fade_n
        if len(y) < need:
            # Mirror-tile smoothly if shorter than needed
            reps = (need // len(y)) + 2
            y = np.tile(np.concatenate([y, y[::-1]]), reps)[:need]
        else:
            y = y[:need]
        t = np.linspace(0.0, np.pi * 0.5, fade_n)
        head = y[:fade_n] * np.sin(t) + y[target_n : target_n + fade_n] * np.cos(t)
        y = np.concatenate([head, y[fade_n:target_n]])
        # Exact zero boundary discontinuity
        k = 16
        mid = 0.5 * (y[0] + y[-1])
        w = 0.5 * (1.0 + np.cos(np.pi * np.arange(k) / k))
        y[:k] += (mid - y[0]) * w
        y[-k:] += (mid - y[-1]) * w[::-1]
    else:
        _taper_start(y, 0.0005)
        _taper_end(y, min(0.012, len(y) / SR * 0.25))

    y -= float(np.mean(y))
    if loop_sec <= 0.0:
        _taper_end(y, min(0.005, len(y) / SR * 0.15))

    pk_out = float(np.max(np.abs(y)))
    if pk_out > 1e-10:
        y = y / pk_out * (10.0 ** (peak_db / 20.0))
    return np.clip(y, -0.998, 0.998).astype(np.float32)


def make_all_63() -> dict[str, np.ndarray]:
    out: dict[str, np.ndarray] = {}

    # =========================================================================
    # COMBAT (18 clips) — ZERO synth notes on hits/crits/charges/battle_start!
    # =========================================================================

    # battle_start: Razor physical steel draw + dramatic encounter rush -> heavy sub-bass slam (ZERO music!)
    bs_orig = dry_trim(load_src("orig", "battle_start"), max_dur=0.66, gate_db=-32.0, fade_out=0.025)
    bs_steel = dry_trim(load_src("real", "battle_start"), max_dur=0.52, gate_db=-26.0, fade_out=0.030)
    out["battle_start"] = gba_heavy_pcm_bus(
        mix_layers((bs_steel, 0.00, 0.72), (bs_orig, 0.04, 0.80), (sub_punch(0.22, 115, 38, 0.75, 0.085), 0.02, 1.0), (sub_punch(0.18, 95, 36, 0.65, 0.07), 0.48, 1.0)),
        peak_db=-4.5, ds_rate=16384, sub_boost_db=4.5, presence_db=1.2, drive=1.55,
    )

    # enemy_appear: Heavy ominous dark physical presence slam (ZERO organ synth!)
    ea_real = dry_trim(load_src("real", "enemy_appear"), max_dur=0.82, gate_db=-30.0, fade_out=0.045)
    ea_orig = dry_trim(load_src("orig", "enemy_appear"), max_dur=0.78, gate_db=-32.0, fade_out=0.045)
    out["enemy_appear"] = gba_heavy_pcm_bus(
        mix_layers((ea_real, 0.0, 0.92), (ea_orig, 0.0, 0.30), (sub_punch(0.28, 92, 34, 0.65, 0.11), 0.02, 1.0)),
        peak_db=-4.8, ds_rate=16384, sub_boost_db=5.0, presence_db=0.5, drive=1.45,
    )

    # slash_swing: Crisp heavy blade air whip (pure physical PCM)
    sw_orig = dry_trim(load_src("orig", "slash_swing"), max_dur=0.34, gate_db=-30.0, fade_out=0.025)
    sw_real = dry_trim(load_src("real", "slash_swing"), max_dur=0.32, gate_db=-28.0, fade_out=0.025)
    out["slash_swing"] = gba_heavy_pcm_bus(
        mix_layers((sw_orig, 0.0, 0.85), (sw_real, 0.0, 0.45), (sub_punch(0.12, 120, 52, 0.28, 0.045), 0.02, 1.0)),
        peak_db=-5.2, ds_rate=16384, sub_boost_db=3.5, presence_db=1.0, drive=1.40,
    )

    # hit_slash: Heavy FE blade cut + punchy chest weight
    hs_orig = dry_trim(load_src("orig", "hit_slash"), max_dur=0.28, gate_db=-30.0, fade_out=0.018)
    hs_real = dry_trim(load_src("real", "hit_slash"), max_dur=0.22, gate_db=-26.0, fade_out=0.020)
    out["hit_slash"] = gba_heavy_pcm_bus(
        mix_layers((hs_orig, 0.0, 0.95), (hs_real, 0.0, 0.25), (sub_punch(0.14, 115, 42, 0.55, 0.05), 0.0, 1.0)),
        peak_db=-4.5, ds_rate=16384, sub_boost_db=4.2, presence_db=1.0, drive=1.55,
    )

    # hit_axe: Deep heavy cleaving chop
    ha_orig = dry_trim(load_src("orig", "hit_axe"), max_dur=0.46, gate_db=-28.0, fade_out=0.030)
    ha_real = dry_trim(load_src("real", "hit_axe"), max_dur=0.42, gate_db=-28.0, fade_out=0.030)
    out["hit_axe"] = gba_heavy_pcm_bus(
        mix_layers((ha_orig, 0.0, 0.88), (ha_real, 0.0, 0.52), (sub_punch(0.20, 100, 36, 0.72, 0.075), 0.0, 1.0)),
        peak_db=-4.2, ds_rate=16384, sub_boost_db=5.0, presence_db=0.8, drive=1.65,
    )

    # hit_shield: Massive heavy shield bash
    hsh_orig = dry_trim(load_src("orig", "hit_shield"), max_dur=0.35, gate_db=-30.0, fade_out=0.022)
    hsh_real = dry_trim(load_src("real", "hit_shield"), max_dur=0.36, gate_db=-28.0, fade_out=0.025)
    out["hit_shield"] = gba_heavy_pcm_bus(
        mix_layers((hsh_orig, 0.0, 0.82), (hsh_real, 0.0, 0.58), (sub_punch(0.18, 105, 38, 0.65, 0.065), 0.0, 1.0)),
        peak_db=-4.4, ds_rate=16384, sub_boost_db=4.8, presence_db=0.8, drive=1.55,
    )

    # hit_enemy: Heavy meaty enemy impact
    he_orig = dry_trim(load_src("orig", "hit_enemy"), max_dur=0.36, gate_db=-28.0, fade_out=0.028)
    he_real = dry_trim(load_src("real", "hit_enemy"), max_dur=0.32, gate_db=-28.0, fade_out=0.025)
    out["hit_enemy"] = gba_heavy_pcm_bus(
        mix_layers((he_orig, 0.0, 0.82), (he_real, 0.0, 0.55), (sub_punch(0.18, 102, 38, 0.65, 0.068), 0.0, 1.0)),
        peak_db=-4.5, ds_rate=16384, sub_boost_db=4.8, presence_db=0.6, drive=1.55,
    )

    # block: Heavy ringing steel parry (crisp metallic ring + solid shield impact weight)
    bl_orig = dry_trim(load_src("orig", "block"), max_dur=0.34, gate_db=-28.0, fade_out=0.028)
    bl_real = dry_trim(load_src("real", "block"), max_dur=0.34, gate_db=-26.0, fade_out=0.030)
    out["block"] = gba_heavy_pcm_bus(
        mix_layers((bl_orig, 0.0, 0.88), (bl_real, 0.0, 0.42), (sub_punch(0.14, 130, 48, 0.48, 0.048), 0.0, 1.0)),
        peak_db=-4.6, ds_rate=16384, sub_boost_db=3.8, presence_db=1.2, drive=1.45,
    )

    # hurt: Heavy punchy damage thud
    hu_orig = dry_trim(load_src("orig", "hurt"), max_dur=0.22, gate_db=-30.0, fade_out=0.018)
    hu_real = dry_trim(load_src("real", "hurt"), max_dur=0.24, gate_db=-28.0, fade_out=0.020)
    out["hurt"] = gba_heavy_pcm_bus(
        mix_layers((hu_orig, 0.0, 0.62), (hu_real, 0.0, 0.68), (sub_punch(0.16, 110, 40, 0.68, 0.06), 0.0, 1.0)),
        peak_db=-4.5, ds_rate=16384, sub_boost_db=4.8, presence_db=0.6, drive=1.60,
    )

    # hit_crit: Pure devastating FE critical cleave + felt sub-bass shockwave (ZERO SYNTH NOTES!)
    hc_orig = dry_trim(load_src("orig", "hit_crit"), max_dur=0.56, gate_db=-30.0, fade_out=0.035)
    hc_steel = dry_trim(load_src("real", "hit_crit"), max_dur=0.22, gate_db=-24.0, fade_out=0.035)
    out["hit_crit"] = gba_heavy_pcm_bus(
        mix_layers((hc_orig, 0.0, 1.0), (hc_steel, 0.0, 0.34), (sub_punch(0.26, 118, 36, 0.88, 0.095), 0.0, 1.0)),
        peak_db=-3.8, ds_rate=16384, sub_boost_db=5.5, presence_db=1.2, drive=1.75,
    )

    # crit_axe: Earth-shattering critical axe slam + massive sub-bass boom (ZERO SYNTH NOTES!)
    ca_orig = dry_trim(load_src("orig", "crit_axe"), max_dur=0.72, gate_db=-30.0, fade_out=0.045)
    ca_real = dry_trim(load_src("real", "crit_axe"), max_dur=0.66, gate_db=-28.0, fade_out=0.045)
    out["crit_axe"] = gba_heavy_pcm_bus(
        mix_layers((ca_orig, 0.0, 0.90), (ca_real, 0.0, 0.55), (sub_punch(0.32, 102, 32, 0.95, 0.12), 0.0, 1.0)),
        peak_db=-3.6, ds_rate=16384, sub_boost_db=6.0, presence_db=1.0, drive=1.80,
    )

    # crit_shield: Seismic critical shield impact + sub shockwave (ZERO SYNTH NOTES!)
    cs_orig = dry_trim(load_src("orig", "crit_shield"), max_dur=0.58, gate_db=-30.0, fade_out=0.040)
    cs_real = dry_trim(load_src("real", "crit_shield"), max_dur=0.56, gate_db=-28.0, fade_out=0.040)
    out["crit_shield"] = gba_heavy_pcm_bus(
        mix_layers((cs_orig, 0.0, 0.85), (cs_real, 0.0, 0.60), (sub_punch(0.28, 108, 35, 0.90, 0.105), 0.0, 1.0)),
        peak_db=-3.8, ds_rate=16384, sub_boost_db=5.5, presence_db=1.0, drive=1.75,
    )

    # charge_shield: Pure visceral physical shield power-charge + deep sub swell (ZERO SYNTH CHORDS!)
    chs_orig = dry_trim(load_src("orig", "charge_shield"), max_dur=0.58, gate_db=-32.0, fade_out=0.030)
    chs_real = dry_trim(load_src("real", "charge_shield"), max_dur=0.58, gate_db=-30.0, fade_out=0.035)
    out["charge_shield"] = gba_heavy_pcm_bus(
        mix_layers((chs_orig, 0.0, 0.85), (chs_real, 0.0, 0.42), (sub_swell(0.55, 52, 118, 0.60), 0.0, 1.0)),
        peak_db=-4.8, ds_rate=16384, sub_boost_db=4.8, presence_db=0.8, drive=1.45,
    )

    # charge_shield_crit: Huge heavy critical shield charge + deep booming swell (ZERO SYNTH CHORDS!)
    chc_orig = dry_trim(load_src("orig", "charge_shield_crit"), max_dur=0.92, gate_db=-32.0, fade_out=0.045)
    chc_real = dry_trim(load_src("real", "charge_shield_crit"), max_dur=0.90, gate_db=-30.0, fade_out=0.045)
    out["charge_shield_crit"] = gba_heavy_pcm_bus(
        mix_layers((chc_orig, 0.0, 0.85), (chc_real, 0.0, 0.48), (sub_swell(0.88, 46, 132, 0.72), 0.0, 1.0)),
        peak_db=-4.4, ds_rate=16384, sub_boost_db=5.2, presence_db=1.0, drive=1.55,
    )

    # flare_launch & flare_burst: Pure physical rocket ignition & heavy firework boom
    fl_orig = dry_trim(load_src("orig", "flare_launch"), max_dur=0.62, gate_db=-30.0, fade_out=0.030)
    fl_real = dry_trim(load_src("real", "flare_launch"), max_dur=0.62, gate_db=-28.0, fade_out=0.030)
    out["flare_launch"] = gba_heavy_pcm_bus(
        mix_layers((fl_orig, 0.0, 0.55), (fl_real, 0.0, 0.75), (sub_punch(0.16, 110, 44, 0.45, 0.06), 0.0, 1.0)),
        peak_db=-5.0, ds_rate=16384, sub_boost_db=4.0, presence_db=0.8, drive=1.45,
    )

    fb_real = dry_trim(load_src("real", "flare_burst"), max_dur=0.68, gate_db=-28.0, fade_out=0.045)
    fb_orig = dry_trim(load_src("orig", "flare_burst"), max_dur=0.62, gate_db=-28.0, fade_out=0.045)
    out["flare_burst"] = gba_heavy_pcm_bus(
        mix_layers((fb_real, 0.0, 0.85), (fb_orig, 0.0, 0.35), (sub_punch(0.28, 105, 34, 0.82, 0.105), 0.0, 1.0)),
        peak_db=-4.2, ds_rate=16384, sub_boost_db=5.5, presence_db=0.8, drive=1.65,
    )

    # victory & defeat: Authentic sampled acoustic orchestral brass/strings from REAL baked into GBA DirectSound!
    vic_real = dry_trim(load_src("real", "victory"), max_dur=0.98, gate_db=-34.0, fade_out=0.045)
    out["victory"] = gba_heavy_pcm_bus(
        vic_real, peak_db=-5.2, ds_rate=16384, sub_boost_db=3.2, presence_db=1.0, zoh_blend=0.22, drive=1.25,
    )

    def_real = dry_trim(load_src("real", "defeat"), max_dur=1.18, gate_db=-34.0, fade_out=0.060)
    def_orig = dry_trim(load_src("orig", "defeat"), max_dur=1.15, gate_db=-34.0, fade_out=0.060)
    out["defeat"] = gba_heavy_pcm_bus(
        mix_layers((def_real, 0.0, 0.90), (def_orig, 0.0, 0.22)),
        peak_db=-5.2, ds_rate=16384, sub_boost_db=3.5, presence_db=0.8, zoh_blend=0.22, drive=1.25,
    )

    # =========================================================================
    # WORLD (21 clips) — 100% physical/acoustic PCM samples through GBA DirectSound!
    # =========================================================================
    out["step"] = gba_heavy_pcm_bus(
        mix_layers((dry_trim(load_src("real", "step"), max_dur=0.14, gate_db=-26.0, fade_out=0.015), 0.0, 0.92), (sub_punch(0.08, 115, 48, 0.38, 0.03), 0.0, 1.0)),
        peak_db=-7.5, ds_rate=16384, sub_boost_db=4.0, presence_db=0.8, drive=1.35,
    )
    out["node_hover"] = gba_heavy_pcm_bus(
        dry_trim(load_src("real", "node_hover"), max_dur=0.065, gate_db=-24.0, fade_out=0.010),
        peak_db=-13.5, ds_rate=16384, hp_hz=90.0, sub_boost_db=2.0, presence_db=0.6, drive=1.15,
    )
    out["crumble"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "crumble"), max_dur=1.05, gate_db=-30.0, fade_out=0.055), 0.0, 0.72),
            (dry_trim(load_src("real", "crumble"), max_dur=1.05, gate_db=-28.0, fade_out=0.055), 0.0, 0.78),
            (sub_punch(0.32, 95, 34, 0.72, 0.13), 0.02, 1.0),
        ),
        peak_db=-4.8, ds_rate=16384, sub_boost_db=5.5, presence_db=0.6, drive=1.55,
    )
    out["sink"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("real", "sink"), max_dur=0.95, gate_db=-30.0, fade_out=0.050), 0.0, 0.90),
            (dry_trim(load_src("orig", "sink"), max_dur=0.90, gate_db=-32.0, fade_out=0.050), 0.0, 0.25),
        ),
        peak_db=-5.5, ds_rate=16384, sub_boost_db=4.5, presence_db=0.4, drive=1.35,
    )
    out["caught"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("real", "caught"), max_dur=0.38, gate_db=-26.0, fade_out=0.025), 0.0, 0.92),
            (sub_punch(0.22, 112, 36, 0.78, 0.08), 0.0, 1.0),
        ),
        peak_db=-4.5, ds_rate=16384, sub_boost_db=5.0, presence_db=1.0, drive=1.60,
    )
    out["chase_hit"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("real", "chase_hit"), max_dur=0.42, gate_db=-28.0, fade_out=0.030), 0.0, 0.92),
            (dry_trim(load_src("orig", "chase_hit"), max_dur=0.38, gate_db=-28.0, fade_out=0.028), 0.0, 0.30),
            (sub_punch(0.24, 108, 36, 0.80, 0.085), 0.0, 1.0),
        ),
        peak_db=-4.4, ds_rate=16384, sub_boost_db=5.2, presence_db=0.8, drive=1.65,
    )
    out["chase_riser"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("real", "chase_riser"), max_dur=0.76, gate_db=-30.0, fade_out=0.035), 0.0, 0.90),
            (sub_swell(0.72, 50, 115, 0.45), 0.0, 1.0),
        ),
        peak_db=-5.5, ds_rate=16384, sub_boost_db=4.2, presence_db=0.8, drive=1.40,
    )
    out["alert"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("real", "alert"), max_dur=0.32, gate_db=-26.0, fade_out=0.022), 0.0, 0.72),
            (dry_trim(load_src("orig", "alert"), max_dur=0.30, gate_db=-28.0, fade_out=0.022), 0.0, 0.48),
            (sub_punch(0.10, 130, 55, 0.30, 0.035), 0.0, 1.0),
        ),
        peak_db=-5.5, ds_rate=16384, sub_boost_db=3.0, presence_db=0.6, drive=1.35,
    )
    out["lost"] = gba_heavy_pcm_bus(
        dry_trim(load_src("real", "lost"), max_dur=0.58, gate_db=-30.0, fade_out=0.045),
        peak_db=-6.5, ds_rate=16384, sub_boost_db=3.5, presence_db=0.4, drive=1.25,
    )
    out["lure_set"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("real", "lure_set"), max_dur=0.25, gate_db=-26.0, fade_out=0.018), 0.0, 0.92),
            (sub_punch(0.09, 130, 54, 0.35, 0.032), 0.0, 1.0),
        ),
        peak_db=-6.0, ds_rate=16384, sub_boost_db=3.5, presence_db=0.8, drive=1.35,
    )
    out["lure_hit"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("real", "lure_hit"), max_dur=0.26, gate_db=-26.0, fade_out=0.020), 0.0, 0.85),
            (dry_trim(load_src("orig", "lure_hit"), max_dur=0.24, gate_db=-26.0, fade_out=0.018), 0.0, 0.35),
            (sub_punch(0.12, 125, 48, 0.45, 0.04), 0.0, 1.0),
        ),
        peak_db=-5.5, ds_rate=16384, sub_boost_db=4.0, presence_db=0.8, drive=1.45,
    )
    out["familiar"] = gba_heavy_pcm_bus(
        dry_trim(load_src("real", "familiar"), max_dur=0.38, gate_db=-30.0, fade_out=0.035),
        peak_db=-7.0, ds_rate=16384, sub_boost_db=2.8, presence_db=0.8, drive=1.20,
    )
    out["floor_up"] = gba_heavy_pcm_bus(
        dry_trim(load_src("real", "floor_up"), max_dur=0.56, gate_db=-32.0, fade_out=0.040),
        peak_db=-6.2, ds_rate=16384, sub_boost_db=2.8, presence_db=0.8, drive=1.20,
    )
    out["recon"] = gba_heavy_pcm_bus(
        dry_trim(load_src("real", "recon"), max_dur=0.56, gate_db=-28.0, fade_out=0.030),
        peak_db=-6.8, ds_rate=16384, sub_boost_db=2.5, presence_db=0.6, drive=1.25,
    )
    for rname, maxd in (("radar_1", 1.85), ("radar_2", 1.35), ("radar_3", 0.92)):
        out[rname] = gba_heavy_pcm_bus(
            dry_trim(load_src("real", rname), max_dur=maxd, gate_db=-34.0, fade_out=0.035),
            peak_db=-6.5, ds_rate=16384, sub_boost_db=2.5, presence_db=0.6, drive=1.20,
        )

    # Weather seamless 3.0s loops from physical PCM beds (warm sub-bass weight + dry GBA DirectSound!)
    out["wx_fog"] = gba_heavy_pcm_bus(
        mix_layers((load_src("orig", "wx_fog"), 0.0, 0.72), (load_src("real", "wx_fog"), 0.0, 0.45)),
        peak_db=-14.5, ds_rate=16384, hp_hz=42.0, lp_hz=6800.0, sub_boost_db=3.5, presence_db=0.0, zoh_blend=0.18, drive=1.15, loop_sec=3.0,
    )
    out["wx_sand"] = gba_heavy_pcm_bus(
        mix_layers((load_src("orig", "wx_sand"), 0.0, 0.55), (load_src("real", "wx_sand"), 0.0, 0.65)),
        peak_db=-15.5, ds_rate=16384, hp_hz=50.0, lp_hz=7600.0, sub_boost_db=3.0, presence_db=0.4, zoh_blend=0.20, drive=1.15, loop_sec=3.0,
    )
    out["wx_snow"] = gba_heavy_pcm_bus(
        mix_layers((load_src("real", "wx_snow"), 0.0, 0.78), (load_src("orig", "wx_snow"), 0.0, 0.35)),
        peak_db=-16.0, ds_rate=16384, hp_hz=55.0, lp_hz=8000.0, sub_boost_db=2.5, presence_db=0.4, zoh_blend=0.20, drive=1.15, loop_sec=3.0,
    )
    out["wx_hail"] = gba_heavy_pcm_bus(
        mix_layers((load_src("real", "wx_hail"), 0.0, 0.85), (load_src("orig", "wx_hail"), 0.0, 0.25)),
        peak_db=-15.0, ds_rate=16384, hp_hz=60.0, lp_hz=8200.0, sub_boost_db=2.5, presence_db=0.6, zoh_blend=0.22, drive=1.15, loop_sec=3.0,
    )

    # =========================================================================
    # UI (24 clips) — 100% tactile physical PCM baked through GBA DirectSound!
    # =========================================================================
    out["ui_hover"] = gba_heavy_pcm_bus(
        dry_trim(load_src("real", "ui_hover"), max_dur=0.075, gate_db=-24.0, fade_out=0.012),
        peak_db=-12.5, ds_rate=16384, hp_hz=70.0, sub_boost_db=2.0, presence_db=0.6, drive=1.15,
    )
    out["ui_click"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "ui_click"), max_dur=0.11, gate_db=-24.0, fade_out=0.014), 0.0, 0.65),
            (dry_trim(load_src("real", "ui_click"), max_dur=0.11, gate_db=-24.0, fade_out=0.014), 0.0, 0.58),
        ),
        peak_db=-7.0, ds_rate=16384, hp_hz=55.0, sub_boost_db=3.5, presence_db=0.8, drive=1.35,
    )
    out["count_tick"] = gba_heavy_pcm_bus(
        dry_trim(load_src("orig", "count_tick"), max_dur=0.055, gate_db=-24.0, fade_out=0.008),
        peak_db=-8.5, ds_rate=16384, hp_hz=80.0, sub_boost_db=2.0, presence_db=0.8, drive=1.25,
    )
    out["nav_press"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "nav_press"), max_dur=0.22, gate_db=-26.0, fade_out=0.018), 0.0, 0.72),
            (dry_trim(load_src("real", "nav_press"), max_dur=0.22, gate_db=-26.0, fade_out=0.018), 0.0, 0.45),
            (sub_punch(0.08, 125, 52, 0.30, 0.028), 0.0, 1.0),
        ),
        peak_db=-6.2, ds_rate=16384, hp_hz=45.0, sub_boost_db=3.8, presence_db=0.8, drive=1.40,
    )
    out["decide"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "decide"), max_dur=0.22, gate_db=-26.0, fade_out=0.020), 0.0, 0.72),
            (dry_trim(load_src("real", "decide"), max_dur=0.24, gate_db=-26.0, fade_out=0.022), 0.0, 0.55),
            (sub_punch(0.11, 120, 48, 0.42, 0.038), 0.0, 1.0),
        ),
        peak_db=-5.8, ds_rate=16384, hp_hz=45.0, sub_boost_db=4.2, presence_db=1.0, drive=1.45,
    )
    out["wire"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "wire"), max_dur=0.14, gate_db=-24.0, fade_out=0.015), 0.0, 0.75),
            (dry_trim(load_src("real", "wire"), max_dur=0.14, gate_db=-24.0, fade_out=0.015), 0.0, 0.52),
        ),
        peak_db=-6.5, ds_rate=16384, hp_hz=55.0, sub_boost_db=3.2, presence_db=1.0, drive=1.35,
    )
    out["ui_confirm"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "ui_confirm"), max_dur=0.30, gate_db=-28.0, fade_out=0.025), 0.0, 0.75),
            (dry_trim(load_src("real", "ui_confirm"), max_dur=0.30, gate_db=-28.0, fade_out=0.025), 0.0, 0.45),
        ),
        peak_db=-6.5, ds_rate=16384, hp_hz=50.0, sub_boost_db=3.2, presence_db=0.8, drive=1.30,
    )
    out["ui_cancel"] = gba_heavy_pcm_bus(
        dry_trim(load_src("real", "ui_cancel"), max_dur=0.24, gate_db=-26.0, fade_out=0.022),
        peak_db=-6.8, ds_rate=16384, hp_hz=48.0, sub_boost_db=3.8, presence_db=0.6, drive=1.35,
    )
    out["ui_error"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "ui_error"), max_dur=0.28, gate_db=-28.0, fade_out=0.025), 0.0, 0.80),
            (dry_trim(load_src("real", "ui_error"), max_dur=0.26, gate_db=-26.0, fade_out=0.022), 0.0, 0.42),
        ),
        peak_db=-6.0, ds_rate=16384, hp_hz=42.0, sub_boost_db=4.5, presence_db=0.5, drive=1.40,
    )
    out["ui_open"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "ui_open"), max_dur=0.24, gate_db=-26.0, fade_out=0.022), 0.0, 0.70),
            (dry_trim(load_src("real", "ui_open"), max_dur=0.26, gate_db=-26.0, fade_out=0.022), 0.0, 0.50),
        ),
        peak_db=-6.8, ds_rate=16384, hp_hz=50.0, sub_boost_db=3.2, presence_db=0.8, drive=1.30,
    )
    out["ui_close"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "ui_close"), max_dur=0.22, gate_db=-26.0, fade_out=0.022), 0.0, 0.70),
            (dry_trim(load_src("real", "ui_close"), max_dur=0.22, gate_db=-26.0, fade_out=0.022), 0.0, 0.50),
        ),
        peak_db=-6.8, ds_rate=16384, hp_hz=50.0, sub_boost_db=3.5, presence_db=0.8, drive=1.30,
    )
    out["ui_tab"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "ui_tab"), max_dur=0.14, gate_db=-24.0, fade_out=0.016), 0.0, 0.65),
            (dry_trim(load_src("real", "ui_tab"), max_dur=0.15, gate_db=-24.0, fade_out=0.016), 0.0, 0.55),
        ),
        peak_db=-7.2, ds_rate=16384, hp_hz=60.0, sub_boost_db=2.8, presence_db=0.8, drive=1.30,
    )

    # Dice 1..3: Pure tactile wood/ivory clacks with solid table weight (ZERO synth pips!)
    for dname in ("dice_1", "dice_2", "dice_3"):
        d_orig = dry_trim(load_src("orig", dname), max_dur=0.27, gate_db=-26.0, fade_out=0.020)
        d_real = dry_trim(load_src("real", dname), max_dur=0.28, gate_db=-26.0, fade_out=0.020)
        out[dname] = gba_heavy_pcm_bus(
            mix_layers((d_orig, 0.0, 0.80), (d_real, 0.0, 0.45), (sub_punch(0.07, 130, 56, 0.25, 0.024), 0.0, 1.0)),
            peak_db=-6.2, ds_rate=16384, hp_hz=50.0, sub_boost_db=3.5, presence_db=0.8, drive=1.35,
        )

    # GUI drawers & pot latches: Pure tactile tightened physical latches with deep body weight (ZERO synth!)
    out["gui_in"] = gba_heavy_pcm_bus(
        dry_trim(load_src("orig", "gui_in"), max_dur=0.52, gate_db=-26.0, fade_out=0.025, start_sec=0.035),
        peak_db=-5.8, ds_rate=16384, hp_hz=45.0, sub_boost_db=4.2, presence_db=0.8, drive=1.40,
    )
    out["gui_out"] = gba_heavy_pcm_bus(
        dry_trim(load_src("orig", "gui_out"), max_dur=0.35, gate_db=-26.0, fade_out=0.020),
        peak_db=-6.0, ds_rate=16384, hp_hz=45.0, sub_boost_db=4.0, presence_db=0.8, drive=1.40,
    )
    out["pot_open"] = gba_heavy_pcm_bus(
        dry_trim(load_src("orig", "pot_open"), max_dur=0.44, gate_db=-28.0, fade_out=0.028, start_sec=0.025),
        peak_db=-5.8, ds_rate=16384, hp_hz=42.0, sub_boost_db=4.5, presence_db=0.8, drive=1.40,
    )
    out["pot_close"] = gba_heavy_pcm_bus(
        mix_layers(
            (dry_trim(load_src("orig", "pot_close"), max_dur=0.42, gate_db=-28.0, fade_out=0.028), 0.0, 0.92),
            (sub_punch(0.11, 118, 46, 0.35, 0.04), 0.07, 1.0),
        ),
        peak_db=-5.8, ds_rate=16384, hp_hz=42.0, sub_boost_db=4.5, presence_db=0.8, drive=1.40,
    )

    # Coins: Pure sparkling physical metallic coins tightened & GBA DirectSound baked (ZERO synth bells!)
    for cname, dur in (
        ("coin_few_1", 0.68), ("coin_few_2", 0.66),
        ("coin_pour_1", 1.00), ("coin_pour_2", 2.00), ("coin_pour_3", 3.00),
    ):
        c_orig = load_src("orig", cname)
        c_real = load_src("real", cname)
        n_t = int(round(dur * SR))
        c_o = c_orig[:n_t] if len(c_orig) >= n_t else np.pad(c_orig, (0, n_t - len(c_orig)))
        c_r = c_real[:n_t] if len(c_real) >= n_t else np.pad(c_real, (0, n_t - len(c_real)))
        comb = _taper_end(mix_layers((c_o, 0.0, 0.62), (c_r, 0.0, 0.55)), 0.035)
        out[cname] = gba_heavy_pcm_bus(
            comb, peak_db=-6.2, ds_rate=16384, hp_hz=260.0, lp_hz=8800.0, sub_boost_db=1.5, presence_db=0.6, zoh_blend=0.22, drive=1.25,
        )

    return out


def main():
    os.makedirs(OUT_BASE, exist_ok=True)
    clips = make_all_63()
    for pk, names in PACKS.items():
        pdir = os.path.join(OUT_BASE, pk)
        os.makedirs(pdir, exist_ok=True)
        for nm in names:
            save_wav(os.path.join(pdir, f"{nm}.wav"), clips[nm], SR)
        build_audition_reel(
            pdir, names,
            os.path.join(OUT_BASE, f"{pk}_reel.wav"),
            os.path.join(OUT_BASE, f"{pk}_reel.txt"),
            gap_sec=0.30,
        )
    print(f"Generated all {len(clips)} Heavy Physical-PCM GBA DirectSound clips -> {OUT_BASE}")


if __name__ == "__main__":
    main()
