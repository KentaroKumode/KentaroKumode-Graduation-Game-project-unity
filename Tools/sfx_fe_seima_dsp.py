"""Fire Emblem: The Sacred Stones (FE聖魔の光石) GBA MP2K DirectSound 8-bit PCM Sampler & Warm Soundfont Library.

Authentic GBA FE8 / MP2K (Sappy) audio synthesis at 22050 Hz mono float32 (PCM_16 on save):
- Warm, dry, punchy 8-bit PCM DirectSound sampler emulation (~13.4-18.1 kHz playback rates)
  with TPDF-dithered 8-bit signed PCM quantization and subtle sample-hold character.
- Smooth 4th-order Butterworth speaker/DAC voicing (warm 1.0-1.8 kHz presence, tamed 3.2-4.5 kHz
  harshness, clean sub-bass & hi-fi air roll-off) with zero nasal resonance.
- Consonant, orchestral/acoustic-derived FE聖魔 soundfont instruments:
  warm harp (`fe_harp`), crystalline celesta/bell (`fe_bell`), wooden marimba cursor pip
  (`fe_wood_pip`), warm sampled brass/horn (`fe_brass`), dry kettle-drum timpani (`fe_timpani`),
  musical chord/arpeggio helpers (`fe_chord`, `fe_arp`), and smooth band-limited noise
  (`fe_noise_band`).
- Reference WAV loader (`load_orig`), dry-gate room-tail conditioner (`dry_tighten`),
  and timestamped audition reel builder (`build_audition_reel`).
"""

from __future__ import annotations

import os
from math import gcd
from pathlib import Path
from typing import Callable, Iterable, Optional, Sequence, Union

import numpy as np
import soundfile as sf
from scipy.ndimage import uniform_filter1d
from scipy.signal import butter, resample_poly, sosfilt

REPO_ROOT = Path(__file__).resolve().parents[1]
SR: int = 22050
ORIG_DIR: str = str(REPO_ROOT / "Captures" / "sfx_backup_20261204" / "Game2DSfx")


# ---------------------------------------------------------------------------
# Internal Filtering, Resampling, and EQ Helpers
# ---------------------------------------------------------------------------

def _to_mono_f64(x: np.ndarray) -> np.ndarray:
    arr = np.asarray(x, dtype=np.float64)
    if arr.ndim > 1:
        arr = np.mean(arr, axis=1)
    return np.nan_to_num(arr.ravel(), nan=0.0, posinf=0.0, neginf=0.0)


def _resample_clean(x: np.ndarray, src_sr: int, dst_sr: int) -> np.ndarray:
    if src_sr == dst_sr or len(x) == 0:
        return x.astype(np.float64, copy=False)
    g = gcd(int(src_sr), int(dst_sr))
    up = int(dst_sr) // g
    down = int(src_sr) // g
    return resample_poly(x, up, down).astype(np.float64)


def _butter_hp(x: np.ndarray, hz: float, order: int = 4, sr: int = SR) -> np.ndarray:
    if len(x) < 16 or hz <= 0.0:
        return x
    wn = min(float(hz), sr * 0.45)
    sos = butter(order, wn, btype="highpass", fs=sr, output="sos")
    return sosfilt(sos, x)


def _butter_lp(x: np.ndarray, hz: float, order: int = 4, sr: int = SR) -> np.ndarray:
    if len(x) < 16 or hz <= 0.0 or hz >= sr * 0.48:
        return x
    wn = min(float(hz), sr * 0.48)
    sos = butter(order, wn, btype="lowpass", fs=sr, output="sos")
    return sosfilt(sos, x)


def _butter_bp(x: np.ndarray, lo_hz: float, hi_hz: float, order: int = 4, sr: int = SR) -> np.ndarray:
    if len(x) < 16:
        return x
    hi_safe = min(float(hi_hz), sr * 0.46)
    lo_safe = max(15.0, min(float(lo_hz), hi_safe * 0.90))
    sos = butter(order, [lo_safe, hi_safe], btype="bandpass", fs=sr, output="sos")
    return sosfilt(sos, x)


def _peaking_eq(x: np.ndarray, fc: float, q: float, gain_db: float, sr: int = SR) -> np.ndarray:
    """RBJ Audio EQ Cookbook peaking biquad filter."""
    if len(x) < 16 or abs(gain_db) < 1e-4 or fc <= 0.0 or fc >= sr * 0.48:
        return x
    a = 10.0 ** (float(gain_db) / 40.0)
    w0 = 2.0 * np.pi * float(fc) / float(sr)
    alpha = np.sin(w0) / (2.0 * max(0.1, float(q)))
    b0 = 1.0 + alpha * a
    b1 = -2.0 * np.cos(w0)
    b2 = 1.0 - alpha * a
    a0 = 1.0 + alpha / a
    a1 = -2.0 * np.cos(w0)
    a2 = 1.0 - alpha / a
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, x)


def _smooth_taper_end(x: np.ndarray, fade_sec: float = 0.004, sr: int = SR) -> np.ndarray:
    if len(x) < 4 or fade_sec <= 0.0:
        return x
    n = min(len(x) // 2, max(4, int(round(fade_sec * sr))))
    t = np.linspace(0.0, np.pi, n, dtype=np.float64)
    x[-n:] *= 0.5 * (1.0 + np.cos(t))
    return x


def _smooth_taper_start(x: np.ndarray, fade_sec: float = 0.0006, sr: int = SR) -> np.ndarray:
    if len(x) < 4 or fade_sec <= 0.0:
        return x
    n = min(len(x) // 4, max(3, int(round(fade_sec * sr))))
    t = np.linspace(0.0, np.pi, n, dtype=np.float64)
    x[:n] *= 0.5 * (1.0 - np.cos(t))
    return x


# ---------------------------------------------------------------------------
# Pitch, Envelope, Mixing & Filter Helpers
# ---------------------------------------------------------------------------

def midi_hz(m: Union[int, float]) -> float:
    """Convert MIDI note number (A4=69 -> 440.0 Hz) to frequency in Hz."""
    return 440.0 * (2.0 ** ((float(m) - 69.0) / 12.0))


def note_hz(name: Union[str, int, float, None]) -> float:
    """Convert note name ('C5', 'Eb4', 'F#5'), MIDI note, or Hz to frequency in Hz."""
    if name is None:
        return 0.0
    if isinstance(name, str):
        s = name.strip()
        if not s:
            return 0.0
        base_map = {"C": 0, "D": 2, "E": 4, "F": 5, "G": 7, "A": 9, "B": 11}
        letter = s[0].upper()
        if letter not in base_map:
            raise ValueError(f"Invalid note name: {name!r}")
        semi = base_map[letter]
        idx = 1
        if idx < len(s) and s[idx] == "#":
            semi += 1
            idx += 1
        elif idx < len(s) and s[idx] in ("b", "B"):
            semi -= 1
            idx += 1
        octave = int(s[idx:])
        midi = (octave + 1) * 12 + semi
        return midi_hz(midi)
    val = float(name)
    if val <= 0.0:
        return 0.0
    if 12.0 <= val <= 127.0:
        return midi_hz(val)
    return val


def env_ad(
    dur: float,
    atk: float = 0.003,
    tau: float = 0.06,
    hold: float = 0.0,
    sr: int = SR,
) -> np.ndarray:
    """Smooth attack-hold-exponential-decay envelope with click-free tail taper."""
    n = max(1, int(round(dur * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)
    env = np.ones(n, dtype=np.float64)

    atk_s = max(0.0, float(atk))
    hold_s = max(0.0, float(hold))
    tau_s = max(1e-4, float(tau))

    if atk_s > 0.0:
        m_atk = t < atk_s
        if np.any(m_atk):
            env[m_atk] = 0.5 * (1.0 - np.cos(np.pi * t[m_atk] / atk_s))

    dec_start = atk_s + hold_s
    m_dec = t > dec_start
    if np.any(m_dec):
        env[m_dec] *= np.exp(-(t[m_dec] - dec_start) / tau_s)

    _smooth_taper_end(env, fade_sec=min(0.004, dur * 0.15), sr=sr)
    return env.astype(np.float32)


def mix_at(
    buf: np.ndarray,
    sig: np.ndarray,
    t_sec: float,
    gain: float = 1.0,
    sr: int = SR,
) -> np.ndarray:
    """Mix `sig * gain` into `buf` starting at `t_sec` seconds (in-place, clipped to buffer)."""
    if len(buf) == 0 or sig is None or len(sig) == 0:
        return buf
    i0 = int(round(float(t_sec) * float(sr)))
    src = np.asarray(sig, dtype=buf.dtype).ravel() * float(gain)
    src_start = 0
    if i0 < 0:
        src_start = -i0
        i0 = 0
    if i0 >= len(buf) or src_start >= len(src):
        return buf
    m = min(len(src) - src_start, len(buf) - i0)
    if m > 0:
        buf[i0 : i0 + m] += src[src_start : src_start + m]
    return buf


def mix(*layers: np.ndarray) -> np.ndarray:
    """Sum multiple mono audio layers of varying lengths into one float32 buffer."""
    valid = [_to_mono_f64(l) for l in layers if l is not None and len(l) > 0]
    if not valid:
        return np.zeros(0, dtype=np.float32)
    n = max(len(l) for l in valid)
    out = np.zeros(n, dtype=np.float64)
    for l in valid:
        out[: len(l)] += l
    return out.astype(np.float32)


def hp_filter(x: np.ndarray, hz: float, order: int = 4, sr: int = SR) -> np.ndarray:
    """Smooth Butterworth high-pass filter."""
    return _butter_hp(_to_mono_f64(x), hz, order=order, sr=sr).astype(np.float32)


def lp_filter(x: np.ndarray, hz: float, order: int = 4, sr: int = SR) -> np.ndarray:
    """Smooth Butterworth low-pass filter."""
    return _butter_lp(_to_mono_f64(x), hz, order=order, sr=sr).astype(np.float32)


def bp_filter(x: np.ndarray, lo_hz: float, hi_hz: float, order: int = 4, sr: int = SR) -> np.ndarray:
    """Smooth Butterworth band-pass filter."""
    return _butter_bp(_to_mono_f64(x), lo_hz, hi_hz, order=order, sr=sr).astype(np.float32)


# ---------------------------------------------------------------------------
# Original Reference Loader & Dry-Gate Conditioner
# ---------------------------------------------------------------------------

def load_orig(name: str, target_sr: int = SR) -> np.ndarray:
    """Load reference WAV from `ORIG_DIR`, convert to mono, resample, and remove DC."""
    if os.path.isabs(name):
        path = name
    else:
        fname = name if name.lower().endswith(".wav") else f"{name}.wav"
        path = os.path.join(ORIG_DIR, fname)

    data, file_sr = sf.read(path, dtype="float64", always_2d=False)
    y = _to_mono_f64(data)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)

    y -= float(np.mean(y))
    if int(file_sr) != int(target_sr):
        y = _resample_clean(y, int(file_sr), int(target_sr))
        y -= float(np.mean(y))
    return y.astype(np.float32)


def dry_tighten(
    x: np.ndarray,
    max_dur: Optional[float] = None,
    trim_db: float = -48.0,
    fade_out: float = 0.015,
    gate_tail_db: Optional[float] = None,
    sr: int = SR,
) -> np.ndarray:
    """Strip studio room tails & dead air cleanly while preserving punchy transients."""
    y = _to_mono_f64(x)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)

    y -= float(np.mean(y))
    pk = float(np.max(np.abs(y)))
    if pk < 1e-10:
        n_out = len(y) if max_dur is None else max(1, min(len(y), int(round(max_dur * sr))))
        return np.zeros(n_out, dtype=np.float32)

    trim_lin = pk * (10.0 ** (float(trim_db) / 20.0))
    above = np.where(np.abs(y) >= trim_lin)[0]
    if len(above) == 0:
        return np.zeros(1, dtype=np.float32)

    pre_roll = int(round(0.0015 * sr))
    start = max(0, int(above[0]) - pre_roll)
    y = y[start:].copy()

    # Optional smooth downward room-tail gate after the main transient peak
    if gate_tail_db is not None and len(y) > 32:
        win = max(8, int(round(0.010 * sr)))
        rms_env = np.sqrt(uniform_filter1d(y * y, size=win, mode="nearest") + 1e-18)
        pk_idx = int(np.argmax(np.abs(y)))
        gate_thr = pk * (10.0 ** (float(gate_tail_db) / 20.0))

        gain = np.ones(len(y), dtype=np.float64)
        post = rms_env[pk_idx:]
        ratio = np.clip(post / max(gate_thr, 1e-12), 0.0, 1.0)
        # Soft downward expander knee below threshold (ratio^2.2)
        target_post = np.where(post < gate_thr, ratio ** 2.2, 1.0)
        # Smooth gain transitions (~14ms) to avoid chattering
        smooth_n = max(8, int(round(0.014 * sr)))
        gain[pk_idx:] = uniform_filter1d(target_post, size=smooth_n, mode="nearest")
        gain[pk_idx] = 1.0
        y *= gain

    # Tail trim using short-window peak/RMS after gating
    fade_n = max(8, int(round(max(0.002, float(fade_out)) * sr)))
    win_tail = max(4, int(round(0.004 * sr)))
    abs_smooth = uniform_filter1d(np.abs(y), size=win_tail, mode="nearest")
    end_hits = np.where((np.abs(y) >= trim_lin) | (abs_smooth >= trim_lin * 0.7))[0]
    if len(end_hits) > 0:
        stop = min(len(y), int(end_hits[-1]) + 1 + min(fade_n, int(round(0.025 * sr))))
        y = y[:stop]

    if max_dur is not None:
        max_n = max(1, int(round(float(max_dur) * sr)))
        if len(y) > max_n:
            y = y[:max_n]

    if start > 0:
        _smooth_taper_start(y, fade_sec=0.0006, sr=sr)
    _smooth_taper_end(y, fade_sec=min(float(fade_out), len(y) / float(sr) * 0.45), sr=sr)

    y -= float(np.mean(y))
    return np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


# ---------------------------------------------------------------------------
# FE聖魔 MP2K DirectSound 8-bit PCM Sampler Bus
# ---------------------------------------------------------------------------

def fe_directsound_bus(
    x: np.ndarray,
    peak_db: float = -6.5,
    ds_rate: int = 16384,
    bits: int = 8,
    hp_hz: float = 135.0,
    lp_hz: float = 5500.0,
    mid_warmth_db: float = 2.0,
    trim: bool = True,
    loop_fade: float = 0.0,
    zoh_blend: float = 0.18,
    sr: int = SR,
) -> np.ndarray:
    """Authentic Fire Emblem: The Sacred Stones MP2K DirectSound 8-bit PCM Sampler Bus.

    Signal chain:
    1. Clean mono float64 conversion & DC removal.
    2. Optional tight silence trim (skipped for seamless loops).
    3. Smooth 4th-order Butterworth HPF (`hp_hz`) + LPF (`lp_hz`, non-resonant),
       warm handheld midrange presence around 1.35 kHz (`mid_warmth_db`),
       and gentle harsh-spike taming around 3.8 kHz.
    4. MP2K DirectSound sampler stage: resample to `ds_rate`, apply TPDF-dithered
       `bits`-bit signed PCM quantization at full scale, resample back to `sr`,
       and blend subtle ZOH sample-hold texture (`zoh_blend=0.18`).
    5. Either exact seamless loop crossfade (`loop_fade > 0`, guaranteeing
       `|x[0] - x[-1]| < 1e-4`) or click-free micro fade-in/fade-out.
    6. DC removal & peak normalization to `peak_db`.
    """
    y = _to_mono_f64(x)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)

    y -= float(np.mean(y))
    pk = float(np.max(np.abs(y)))
    if pk < 1e-10:
        return np.zeros(len(y), dtype=np.float32)

    if trim and loop_fade <= 0.0:
        y = _to_mono_f64(dry_tighten(y, trim_db=-48.0, fade_out=0.012, sr=sr))
        if float(np.max(np.abs(y))) < 1e-10:
            return np.zeros(len(y), dtype=np.float32)

    orig_len = len(y)

    # Crisp open GBA SP / MP2K DirectSound voicing (tight lows, bright clear 2-8.5 kHz presence, clean rolloff above ~9 kHz)
    eff_hp = max(float(hp_hz), 150.0) if hp_hz > 0.0 else 0.0
    eff_lp = max(float(lp_hz), 8800.0) if lp_hz > 0.0 else 9200.0
    y = _butter_hp(y, eff_hp, order=2, sr=sr)
    # Remove any mud around 450 Hz and open up 3.4 kHz clarity + 6.4 kHz GBA sparkle
    y = _peaking_eq(y, 450.0, q=0.90, gain_db=-1.2, sr=sr)
    y = _peaking_eq(y, 3400.0, q=0.65, gain_db=2.6, sr=sr)
    y = _peaking_eq(y, 6400.0, q=0.75, gain_db=2.0, sr=sr)
    y = _butter_lp(y, eff_lp, order=2, sr=sr)
    y -= float(np.mean(y))

    # MP2K DirectSound sampler emulation at crisp GBA high rate (>=18157 Hz) for sparkling 8-bit PCM clarity
    pk_pre = float(np.max(np.abs(y)))
    if pk_pre > 1e-10 and ((ds_rate is not None and ds_rate > 0) or (bits is not None and bits < 16)):
        y_norm = y / pk_pre * 0.94
        eff_rate = max(int(ds_rate), 18157) if (ds_rate is not None and ds_rate > 0) else sr

        if eff_rate != sr:
            y_ds = _resample_clean(y_norm, sr, eff_rate)
        else:
            y_ds = y_norm.copy()

        # TPDF-dithered signed PCM quantization (smooth musical GBA sampler grit)
        if bits is not None and 2 <= int(bits) < 16:
            scale = float((1 << (int(bits) - 1)) - 1)  # 127 for 8-bit signed
            lsb = 1.0 / scale
            rng = np.random.default_rng(20041007)  # FE8 JP release date seed for reproducibility
            dither = (rng.uniform(-0.5, 0.5, len(y_ds)) + rng.uniform(-0.5, 0.5, len(y_ds))) * lsb
            y_ds = np.clip(np.round((y_ds + dither) * scale) / scale, -1.0, 1.0)

        if eff_rate != sr:
            y_smooth = _resample_clean(y_ds, eff_rate, sr)
            if len(y_smooth) >= orig_len:
                y_smooth = y_smooth[:orig_len]
            else:
                y_smooth = np.pad(y_smooth, (0, orig_len - len(y_smooth)))

            blend = float(np.clip(zoh_blend, 0.0, 1.0))
            if blend > 0.0 and len(y_ds) > 0:
                idx = np.minimum((np.arange(orig_len, dtype=np.float64) * float(eff_rate) / float(sr)).astype(int), len(y_ds) - 1)
                y_zoh = y_ds[idx]
                y = (1.0 - blend) * y_smooth + blend * y_zoh
            else:
                y = y_smooth
        else:
            y = y_ds

    y -= float(np.mean(y))

    # Seamless loop crossfade or clean one-shot edge fades
    if loop_fade > 0.0 and len(y) >= 48:
        fade_n = min(len(y) // 3, max(16, int(round(float(loop_fade) * sr))))
        t = np.linspace(0.0, np.pi / 2.0, fade_n, dtype=np.float64)
        head = y[:fade_n] * np.sin(t) + y[-fade_n:] * np.cos(t)
        y = np.concatenate([head, y[fade_n:-fade_n]])

        # Micro boundary continuity blend guaranteeing |y[0] - y[-1]| < 1e-4 without dip
        k = min(16, max(4, len(y) // 16))
        mid_val = 0.5 * (y[0] + y[-1])
        w = 0.5 * (1.0 + np.cos(np.pi * np.arange(k, dtype=np.float64) / float(k)))
        y[:k] += (mid_val - y[0]) * w
        y[-k:] += (mid_val - y[-1]) * w[::-1]
    else:
        _smooth_taper_start(y, fade_sec=0.0005, sr=sr)
        _smooth_taper_end(y, fade_sec=min(0.010, len(y) / float(sr) * 0.25), sr=sr)

    # Remove residual DC (constant shift preserves y[0] - y[-1] for loops)
    y -= float(np.mean(y))
    if loop_fade <= 0.0:
        # Ensure one-shot tail ends cleanly near zero after DC removal
        _smooth_taper_end(y, fade_sec=min(0.004, len(y) / float(sr) * 0.15), sr=sr)

    pk_out = float(np.max(np.abs(y)))
    if pk_out > 1e-10:
        target_amp = 10.0 ** (float(peak_db) / 20.0)
        y = y / pk_out * target_amp

    y = np.clip(np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0), -0.999, 0.999)
    return y.astype(np.float32)


# ---------------------------------------------------------------------------
# Warm Consonant FE聖魔 Soundfont Instrument Primitives
# ---------------------------------------------------------------------------

def fe_harp(freq: float, dur: float, vel: float = 1.0, sr: int = SR) -> np.ndarray:
    """Warm plucked GBA harp / lute timbre (FE聖魔 menu, heal, level-up harp)."""
    f = max(20.0, float(freq))
    n = max(1, int(round(float(dur) * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)

    # Bright consonant integer harmonics (FE聖魔 harp clarity)
    weights = [1.00, 0.68, 0.44, 0.28, 0.18, 0.11, 0.06]
    base_tau = max(0.030, float(dur) * 0.44)
    sig = np.zeros(n, dtype=np.float64)

    for k, w in enumerate(weights, start=1):
        hk = f * k
        if hk >= sr * 0.46:
            break
        tau_k = base_tau / (k ** 0.65)
        sig += w * np.sin(2.0 * np.pi * hk * t) * np.exp(-t / tau_k)

    # Crisp finger-pluck transient
    pluck_f = min(f * 3.0, 7400.0)
    sig += 0.20 * np.sin(2.0 * np.pi * pluck_f * t) * np.exp(-t / 0.0030)

    # Crisp 1.4 ms attack
    atk_n = min(n, max(3, int(round(0.0014 * sr))))
    sig[:atk_n] *= 0.5 * (1.0 - np.cos(np.pi * np.arange(atk_n) / float(atk_n)))
    _smooth_taper_end(sig, fade_sec=min(0.008, dur * 0.2), sr=sr)

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * float(vel)
    return sig.astype(np.float32)


def fe_bell(freq: float, dur: float, vel: float = 1.0, sr: int = SR) -> np.ndarray:
    """Warm crystalline FE聖魔 celesta / confirmation bell (strictly consonant)."""
    f = max(20.0, float(freq))
    n = max(1, int(round(float(dur) * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)

    # Strictly consonant integer harmonics 1, 2, 3, 4, 6, 8 + sparkling octave shimmer
    specs = [
        (1, 1.00, max(0.04, dur * 0.46)),
        (2, 0.58, max(0.04, dur * 0.48)),
        (3, 0.28, max(0.025, dur * 0.28)),
        (4, 0.26, max(0.03, dur * 0.36)),
        (6, 0.12, max(0.02, dur * 0.22)),
        (8, 0.09, max(0.015, dur * 0.18)),
    ]
    sig = np.zeros(n, dtype=np.float64)
    for k, w, tau_k in specs:
        hk = f * k
        if hk >= sr * 0.46:
            continue
        sig += w * np.sin(2.0 * np.pi * hk * t) * np.exp(-t / tau_k)

    # Crisp 1.2 ms celesta mallet strike
    mallet_f = min(f * 4.0, 7800.0)
    sig += 0.16 * np.sin(2.0 * np.pi * mallet_f * t) * np.exp(-t / 0.0022)

    atk_n = min(n, max(3, int(round(0.0015 * sr))))
    sig[:atk_n] *= np.linspace(0.0, 1.0, atk_n)
    _smooth_taper_end(sig, fade_sec=min(0.010, dur * 0.2), sr=sr)

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * float(vel)
    return sig.astype(np.float32)


def fe_wood_pip(freq: float, dur: float, vel: float = 1.0, sr: int = SR) -> np.ndarray:
    """Iconic FE聖魔 map/menu wooden-marimba cursor pip (warm, comforting, never piercing)."""
    f = max(40.0, float(freq))
    n = max(1, int(round(float(dur) * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)

    tau_fund = min(max(0.010, float(dur) * 0.36), 0.030)
    sig = np.sin(2.0 * np.pi * f * t) * np.exp(-t / tau_fund)

    if f * 2.0 < sr * 0.45:
        sig += 0.40 * np.sin(2.0 * np.pi * (2.0 * f) * t) * np.exp(-t / min(0.012, tau_fund * 0.55))
    if f * 3.0 < sr * 0.45:
        sig += 0.20 * np.sin(2.0 * np.pi * (3.0 * f) * t) * np.exp(-t / 0.008)
    if f * 4.0 < sr * 0.45:
        sig += 0.10 * np.sin(2.0 * np.pi * (4.0 * f) * t) * np.exp(-t / 0.005)

    # Crisp 2 ms hardwood knock transient
    knock_f = min(f * 3.0, 5200.0)
    sig += 0.28 * np.sin(2.0 * np.pi * knock_f * t) * np.exp(-t / 0.0018)

    atk_n = min(n, max(3, int(round(0.0012 * sr))))
    sig[:atk_n] *= np.linspace(0.0, 1.0, atk_n)
    _smooth_taper_end(sig, fade_sec=min(0.005, dur * 0.25), sr=sr)

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * float(vel)
    return sig.astype(np.float32)


def fe_brass(freq: float, dur: float, vel: float = 1.0, bright: float = 0.6, sr: int = SR) -> np.ndarray:
    """Warm GBA sampled French horn / trumpet fanfare layer (harmonics 1..8, 18ms swell)."""
    f = max(30.0, float(freq))
    n = max(1, int(round(float(dur) * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)
    br = float(np.clip(bright, 0.0, 1.0))

    # Bright heroic GBA brass harmonic spectrum (1..10)
    base_weights = [1.00, 0.85, 0.72, 0.58, 0.44, 0.32, 0.22, 0.14, 0.09, 0.05]
    sig = np.zeros(n, dtype=np.float64)

    for k, w in enumerate(base_weights, start=1):
        hk = f * k
        if hk >= sr * 0.46:
            break
        # Higher harmonics bloom cleanly with crisp brightness
        tilt = (0.55 + 0.45 * br) ** max(0, k - 2)
        bloom_tau = 0.004 + 0.002 * (k - 1)
        bloom = 1.0 - np.exp(-t / bloom_tau)
        sig += (w * tilt) * bloom * np.sin(2.0 * np.pi * hk * t)

    # Crisp 10ms brass swell attack, steady heroic sustain, smooth 20ms release
    atk_s = min(0.010, dur * 0.25)
    rel_s = min(0.022, dur * 0.30)
    env = np.ones(n, dtype=np.float64)
    atk_n = max(4, int(round(atk_s * sr)))
    if atk_n < n:
        env[:atk_n] = 0.5 * (1.0 - np.cos(np.pi * np.arange(atk_n) / float(atk_n)))
    # Subtle natural acoustic breath taper across sustained hold
    env *= (0.86 + 0.14 * np.exp(-t / max(0.08, dur * 0.65)))
    sig *= env
    _smooth_taper_end(sig, fade_sec=rel_s, sr=sr)

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * float(vel)
    return sig.astype(np.float32)


def fe_timpani(f0: float, f1: float, dur: float, vel: float = 1.0, sr: int = SR) -> np.ndarray:
    """Warm tactical GBA kettle-drum / impact thud (clean pitch drop + dry skin hit)."""
    n = max(1, int(round(float(dur) * sr)))
    t = np.arange(n, dtype=np.float64) / float(sr)

    f_start = max(25.0, float(f0))
    f_end = max(25.0, float(f1))
    drop_tau = min(0.028, max(0.008, float(dur) * 0.18))
    f_inst = f_end + (f_start - f_end) * np.exp(-t / drop_tau)
    phase = 2.0 * np.pi * np.cumsum(f_inst) / float(sr)

    body_tau = max(0.025, float(dur) * 0.38)
    body = np.sin(phase) * np.exp(-t / body_tau)
    body += 0.18 * np.sin(2.0 * phase) * np.exp(-t / (body_tau * 0.45))

    # Crisp dry drumhead stick impact burst
    rng = np.random.default_rng(7788)
    skin = _butter_bp(rng.standard_normal(n), 400.0, 3800.0, order=2, sr=sr)
    skin_pk = float(np.max(np.abs(skin)))
    if skin_pk > 1e-9:
        skin /= skin_pk
    skin *= 0.35 * np.exp(-t / 0.008)

    sig = body + skin
    atk_n = min(n, max(2, int(round(0.001 * sr))))
    sig[:atk_n] *= np.linspace(0.0, 1.0, atk_n)
    _smooth_taper_end(sig, fade_sec=min(0.010, dur * 0.2), sr=sr)

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * float(vel)
    return sig.astype(np.float32)


def fe_chord(
    inst_fn: Callable[..., np.ndarray],
    notes: Sequence[Union[str, int, float]],
    dur: float,
    strum: float = 0.015,
    vel: float = 1.0,
    sr: int = SR,
    **kwargs,
) -> np.ndarray:
    """Play a consonant chord using `inst_fn`, optionally strummed by `strum` sec/note."""
    note_list = list(notes)
    if not note_list:
        return np.zeros(max(1, int(round(dur * sr))), dtype=np.float32)

    total_dur = float(dur) + max(0, len(note_list) - 1) * max(0.0, float(strum))
    buf = np.zeros(max(1, int(round(total_dur * sr))), dtype=np.float32)
    voice_vel = float(vel) / (len(note_list) ** 0.45)

    for idx, nt in enumerate(note_list):
        hz = note_hz(nt)
        if hz <= 0.0:
            continue
        voice = inst_fn(hz, dur, vel=voice_vel, **kwargs)
        mix_at(buf, voice, idx * max(0.0, float(strum)), gain=1.0, sr=sr)

    return buf


def fe_arp(
    inst_fn: Callable[..., np.ndarray],
    notes: Sequence[Union[str, int, float]],
    step_sec: float,
    note_dur: float = 0.18,
    vel: float = 1.0,
    sr: int = SR,
    **kwargs,
) -> np.ndarray:
    """Play a clean musical arpeggio phrase using `inst_fn`."""
    note_list = list(notes)
    if not note_list:
        return np.zeros(max(1, int(round(note_dur * sr))), dtype=np.float32)

    total_dur = max(0, len(note_list) - 1) * max(0.0, float(step_sec)) + float(note_dur)
    buf = np.zeros(max(1, int(round(total_dur * sr))), dtype=np.float32)

    for idx, nt in enumerate(note_list):
        hz = note_hz(nt)
        if hz <= 0.0:
            continue
        voice = inst_fn(hz, note_dur, vel=vel, **kwargs)
        mix_at(buf, voice, idx * max(0.0, float(step_sec)), gain=1.0, sr=sr)

    return buf


def fe_noise_band(
    dur: float,
    lo: float,
    hi: float,
    env_arr: Optional[Iterable[float]] = None,
    rng: Optional[np.random.Generator] = None,
    sr: int = SR,
) -> np.ndarray:
    """Smooth warm band-limited noise (no LFSR harshness) for parchment, whooshes, weather."""
    n = max(1, int(round(float(dur) * sr)))
    gen = rng if rng is not None else np.random.default_rng(12345)
    raw = gen.standard_normal(n)
    sig = _butter_bp(raw, lo, hi, order=4, sr=sr)
    sig -= float(np.mean(sig))

    pk = float(np.max(np.abs(sig)))
    if pk > 1e-9:
        sig = sig / pk * 0.85

    if env_arr is not None:
        arr = np.asarray(list(env_arr) if not isinstance(env_arr, np.ndarray) else env_arr, dtype=np.float64).ravel()
        if len(arr) > 0:
            if len(arr) != n:
                x_src = np.linspace(0.0, 1.0, len(arr), dtype=np.float64)
                x_dst = np.linspace(0.0, 1.0, n, dtype=np.float64)
                arr = np.interp(x_dst, x_src, arr)
            sig *= arr

    return np.nan_to_num(sig, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32)


# ---------------------------------------------------------------------------
# Saving, Quality Validation & Audition Reel Builder
# ---------------------------------------------------------------------------

def save_wav(path: str, x: np.ndarray, sr: int = SR) -> str:
    """Save mono float32 audio as 16-bit PCM WAV (`PCM_16`), creating parent directories."""
    parent = os.path.dirname(os.path.abspath(path))
    if parent:
        os.makedirs(parent, exist_ok=True)
    y = _to_mono_f64(x)
    y = np.clip(y, -1.0, 1.0).astype(np.float32)
    sf.write(path, y, int(sr), subtype="PCM_16")
    return path


def audio_check(x: np.ndarray, sr: int = SR) -> dict:
    """Validate audio buffer for finiteness, DC offset, clipping, levels, and loop edge."""
    arr = np.asarray(x, dtype=np.float64)
    if arr.ndim > 1:
        arr = np.mean(arr, axis=1)
    if len(arr) == 0 or not np.all(np.isfinite(arr)):
        return {"ok": False, "reason": "empty_or_nonfinite"}
    pk = float(np.max(np.abs(arr)))
    rms = float(np.sqrt(np.mean(arr * arr)))
    dc = float(np.mean(arr))
    edge = float(abs(arr[0] - arr[-1]))
    peak_db = 20.0 * np.log10(pk + 1e-12)
    rms_db = 20.0 * np.log10(rms + 1e-12)
    return {
        "ok": bool(pk > 1e-6 and pk <= 1.0 and abs(dc) < 0.01),
        "dur": round(float(len(arr) / float(sr)), 4),
        "peak_db": round(float(peak_db), 2),
        "rms_db": round(float(rms_db), 2),
        "dc_offset": round(float(dc), 6),
        "edge_diff": round(float(edge), 6),
        "clipped": bool(pk > 1.0),
    }


def _fmt_ts(sec: float) -> str:
    mins = int(sec // 60)
    rem = sec - mins * 60
    return f"{mins:02d}:{rem:05.2f}"


def build_audition_reel(
    clip_dir: str,
    clip_names: Sequence[str],
    out_reel_wav: str,
    out_manifest_txt: str,
    gap_sec: float = 0.35,
    sr: int = SR,
) -> dict:
    """Concatenate clips with gaps and write timestamped manifest (dur, peak dB, RMS dB)."""
    gap_n = max(0, int(round(float(gap_sec) * sr)))
    silence = np.zeros(gap_n, dtype=np.float32)

    chunks: list[np.ndarray] = []
    manifest_lines: list[str] = []
    clip_entries: list[dict] = []
    cursor_samples = 0

    for idx, raw_name in enumerate(clip_names):
        if idx > 0 and gap_n > 0:
            chunks.append(silence)
            cursor_samples += gap_n

        fname = raw_name if raw_name.lower().endswith(".wav") else f"{raw_name}.wav"
        clip_label = raw_name[:-4] if raw_name.lower().endswith(".wav") else raw_name
        clip_path = os.path.join(clip_dir, fname)

        data, file_sr = sf.read(clip_path, dtype="float64", always_2d=False)
        y = _to_mono_f64(data)
        if int(file_sr) != int(sr):
            y = _resample_clean(y, int(file_sr), int(sr))
        y = np.clip(y, -0.999, 0.999).astype(np.float32)

        dur = len(y) / float(sr)
        pk = float(np.max(np.abs(y))) if len(y) else 0.0
        rms = float(np.sqrt(np.mean(y.astype(np.float64) ** 2))) if len(y) else 0.0
        peak_db = 20.0 * np.log10(pk + 1e-12)
        rms_db = 20.0 * np.log10(rms + 1e-12)

        t0 = cursor_samples / float(sr)
        t1 = (cursor_samples + len(y)) / float(sr)
        line = (
            f"[{_fmt_ts(t0)} - {_fmt_ts(t1)}] {clip_label} "
            f"(dur={dur:.3f}s, peak={peak_db:.1f} dB, rms={rms_db:.1f} dB)"
        )
        manifest_lines.append(line)
        clip_entries.append({
            "name": clip_label,
            "start_sec": round(t0, 4),
            "end_sec": round(t1, 4),
            "dur": round(dur, 4),
            "peak_db": round(peak_db, 2),
            "rms_db": round(rms_db, 2),
        })

        chunks.append(y)
        cursor_samples += len(y)

    reel = np.concatenate(chunks) if chunks else np.zeros(1, dtype=np.float32)
    save_wav(out_reel_wav, reel, sr=sr)

    man_parent = os.path.dirname(os.path.abspath(out_manifest_txt))
    if man_parent:
        os.makedirs(man_parent, exist_ok=True)
    with open(out_manifest_txt, "w", encoding="utf-8") as f:
        f.write("\n".join(manifest_lines) + ("\n" if manifest_lines else ""))

    return {
        "reel_wav": out_reel_wav,
        "manifest_txt": out_manifest_txt,
        "sr": sr,
        "total_dur": round(len(reel) / float(sr), 3),
        "clip_count": len(clip_entries),
        "clips": clip_entries,
    }


__all__ = [
    "SR",
    "ORIG_DIR",
    "midi_hz",
    "note_hz",
    "env_ad",
    "mix_at",
    "mix",
    "hp_filter",
    "lp_filter",
    "bp_filter",
    "load_orig",
    "dry_tighten",
    "fe_directsound_bus",
    "fe_harp",
    "fe_bell",
    "fe_wood_pip",
    "fe_brass",
    "fe_timpani",
    "fe_chord",
    "fe_arp",
    "fe_noise_band",
    "save_wav",
    "audio_check",
    "build_audition_reel",
]
