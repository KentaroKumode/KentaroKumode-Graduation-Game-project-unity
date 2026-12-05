"""Game Boy Advance (AGB-001) Hardware Sound Synthesis & DirectSound Crunch Library.

Authentic GBA cartridge audio synthesis at 22050 Hz mono float32 (PCM_16 on save),
modeling the AGB-001's dual sound architecture:

1. Legacy Game Boy PSG 4-Channel Primitives (60Hz/120Hz stepped envelopes & pitch tables):
   - Pulse Channels 1 & 2 (`pulse`, `pulse_seq`) with 12.5%, 25%, 50%, 75% duty cycles
     and PolyBLEP + oversampled bandlimiting for crisp square harmonics without harsh
     aliasing screech.
   - Wave Channel 3 (`wave4`) with authentic 4-bit (16-level) 32-sample wavetables
     ("tri", "saw", "organ", "bell", "bass", "brass", "hollow", "pluck").
   - Noise Channel 4 (`lfsr_noise`) with true 7-bit (127-step metallic rasp) and
     15-bit (32767-step gritty noise) linear-feedback shift registers.
   - 4-bit stepped hardware envelopes (`step_env`, `exp_env`).

2. DirectSound PWM/PCM Crunch (`gba_zoh_crush`, `load_crushed_transient`):
   - Nearest-neighbor zero-order-hold (ZOH) decimation to classic GBA mixer rates
     (8000, 10512, 13379, 16384 Hz) + 7/8-bit signed PCM quantization.

3. Unified GBA Cartridge Master Bus (`gba_master`) & Audition Reel (`build_audition_reel`):
   - Tight AGB-001 speaker voicing (150 Hz HPF, warm 1.85 kHz midrange presence,
     6.2 kHz DAC ceiling), DC removal, zero NaNs/clipping, optional seamless loop
     crossfade, and timestamped audition reel builder.
"""

from __future__ import annotations

import os
from typing import Iterable, Optional, Sequence, Union

import numpy as np
import soundfile as sf
from scipy.signal import butter, resample_poly, sosfilt
from math import gcd

SR: int = 22050

_THIS_DIR = os.path.dirname(os.path.abspath(__file__))
_GEN_DIR = os.path.join(_THIS_DIR, "sfx_real", "gen_20261204")


# ---------------------------------------------------------------------------
# Authentic 4-bit (0..15), 32-sample GBA Wave Channel Wavetables
# ---------------------------------------------------------------------------

def _quantize_wave4(samples: np.ndarray) -> np.ndarray:
    """Quantize a 32-sample cycle to 4-bit unsigned (0..15) then bipolar [-1, 1] zero-mean."""
    arr = np.asarray(samples, dtype=np.float64)
    lo, hi = float(np.min(arr)), float(np.max(arr))
    if hi - lo < 1e-12:
        return np.zeros(len(arr), dtype=np.float64)
    norm = (arr - lo) / (hi - lo)
    q4 = np.round(norm * 15.0)
    bipolar = (q4 / 7.5) - 1.0
    return bipolar - float(np.mean(bipolar))


def _build_wavetables() -> dict[str, np.ndarray]:
    ph = np.arange(32, dtype=np.float64) / 32.0
    ang = 2.0 * np.pi * ph

    tri_raw = np.concatenate([np.arange(16), np.arange(15, -1, -1)]).astype(np.float64)
    saw_raw = np.floor(ph * 16.0)
    organ_raw = (
        1.00 * np.sin(ang)
        + 0.65 * np.sin(2.0 * ang)
        + 0.45 * np.sin(3.0 * ang)
        + 0.25 * np.sin(4.0 * ang)
        + 0.15 * np.sin(6.0 * ang)
    )
    bell_raw = (
        1.00 * np.sin(ang)
        + 0.55 * np.sin(3.0 * ang)
        + 0.40 * np.sin(5.0 * ang)
        + 0.30 * np.sin(7.0 * ang)
        + 0.20 * np.sin(9.0 * ang)
    )
    bass_raw = (
        1.00 * np.sin(ang)
        + 0.60 * np.sin(2.0 * ang)
        + 0.30 * np.sin(3.0 * ang)
        + 0.15 * np.sin(4.0 * ang)
        - 0.10 * np.cos(2.0 * ang)
    )
    brass_raw = (
        1.00 * np.sin(ang)
        + 0.75 * np.sin(2.0 * ang)
        + 0.55 * np.sin(3.0 * ang)
        + 0.35 * np.sin(4.0 * ang)
        + 0.25 * np.sin(5.0 * ang)
        + 0.15 * np.sin(6.0 * ang)
    )
    hollow_raw = (
        1.00 * np.sin(ang)
        + 0.45 * np.sin(3.0 * ang)
        + 0.22 * np.sin(5.0 * ang)
        + 0.10 * np.sin(7.0 * ang)
    )
    pluck_raw = (
        1.00 * np.sin(ang)
        + 0.72 * np.sin(2.0 * ang)
        + 0.48 * np.sin(3.0 * ang)
        + 0.32 * np.sin(4.0 * ang)
        + 0.22 * np.sin(5.0 * ang)
        + 0.18 * np.sin(7.0 * ang)
    )

    return {
        "tri": _quantize_wave4(tri_raw),
        "saw": _quantize_wave4(saw_raw),
        "organ": _quantize_wave4(organ_raw),
        "bell": _quantize_wave4(bell_raw),
        "bass": _quantize_wave4(bass_raw),
        "brass": _quantize_wave4(brass_raw),
        "hollow": _quantize_wave4(hollow_raw),
        "pluck": _quantize_wave4(pluck_raw),
    }


WAVETABLES: dict[str, np.ndarray] = _build_wavetables()


# ---------------------------------------------------------------------------
# True GB/GBA LFSR Bitstreams (7-bit = 127 steps, 15-bit = 32767 steps)
# ---------------------------------------------------------------------------

def _build_lfsr(width7: bool) -> np.ndarray:
    period = 127 if width7 else 32767
    reg = 0x7FFF
    out = np.empty(period, dtype=np.float64)
    for i in range(period):
        out[i] = 1.0 if (reg & 1) == 0 else -1.0
        xor_bit = (reg & 1) ^ ((reg >> 1) & 1)
        reg = (reg >> 1) | (xor_bit << 14)
        if width7:
            reg = (reg & ~(1 << 6)) | (xor_bit << 6)
    return out


_LFSR_7: np.ndarray = _build_lfsr(width7=True)
_LFSR_15: np.ndarray = _build_lfsr(width7=False)


# ---------------------------------------------------------------------------
# Pitch, Array, and Mixing Helpers
# ---------------------------------------------------------------------------

def midi_to_hz(midi: Union[int, float]) -> float:
    """Convert MIDI note number (A4=69 -> 440 Hz) to frequency in Hz."""
    return 440.0 * (2.0 ** ((float(midi) - 69.0) / 12.0))


def note_to_hz(note: Union[str, int, float, None]) -> float:
    """Convert a note name ('C5', 'F#4', 'Bb3'), MIDI number, or Hz to Hz.

    Returns 0.0 for None or <= 0. Numeric values in [12, 127] are treated as MIDI
    note numbers; values > 127 are treated as Hz.
    """
    if note is None:
        return 0.0
    if isinstance(note, str):
        s = note.strip()
        if not s:
            return 0.0
        base_map = {"C": 0, "D": 2, "E": 4, "F": 5, "G": 7, "A": 9, "B": 11}
        letter = s[0].upper()
        if letter not in base_map:
            raise ValueError(f"Invalid note name: {note!r}")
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
        return midi_to_hz(midi)
    val = float(note)
    if val <= 0.0:
        return 0.0
    if 12.0 <= val <= 127.0:
        return midi_to_hz(val)
    return val


def sweep(f0: float, f1: float, dur: float, exp: bool = True, sr: int = SR) -> np.ndarray:
    """Generate a frequency or noise-clock sweep array over `dur` seconds."""
    n = max(1, int(round(dur * sr)))
    if n == 1:
        return np.array([float(f0)], dtype=np.float64)
    t = np.linspace(0.0, 1.0, n, dtype=np.float64)
    if exp and f0 > 0.0 and f1 > 0.0:
        return f0 * ((f1 / f0) ** t)
    return f0 + (f1 - f0) * t


def pitch_table(
    values: Sequence[Union[float, int, str, None]],
    tick_hz: float = 60.0,
    slide: bool = False,
    sr: int = SR,
) -> np.ndarray:
    """Expand a 60Hz/120Hz frame-rate pitch table into a per-sample frequency array."""
    hz_vals = np.array([note_to_hz(v) if isinstance(v, str) else (0.0 if v is None else float(v)) for v in values], dtype=np.float64)
    if len(hz_vals) == 0:
        return np.zeros(0, dtype=np.float64)
    dur = len(hz_vals) / float(tick_hz)
    n = max(1, int(round(dur * sr)))
    if slide and len(hz_vals) > 1 and np.all(hz_vals > 0.0):
        pos = np.linspace(0.0, len(hz_vals) - 1, n)
        return np.exp(np.interp(pos, np.arange(len(hz_vals)), np.log(hz_vals)))
    idx = np.minimum((np.arange(n) * float(tick_hz) / float(sr)).astype(int), len(hz_vals) - 1)
    return hz_vals[idx]


def _resolve_control(val: Union[float, int, Iterable[float]], n: int, log_interp: bool = False) -> np.ndarray:
    """Broadcast or map a scalar or frame/sample array to exact length `n`."""
    if n <= 0:
        return np.zeros(0, dtype=np.float64)
    if np.isscalar(val):
        return np.full(n, float(val), dtype=np.float64)
    arr = np.asarray(list(val) if not isinstance(val, np.ndarray) else val, dtype=np.float64).ravel()
    if len(arr) == 0:
        return np.zeros(n, dtype=np.float64)
    if len(arr) == n:
        return arr
    if len(arr) == 1:
        return np.full(n, float(arr[0]), dtype=np.float64)
    if np.any(arr <= 0.0) and log_interp:
        idx = np.minimum((np.arange(n) * len(arr) / float(n)).astype(int), len(arr) - 1)
        return arr[idx]
    x_src = np.arange(len(arr), dtype=np.float64)
    x_dst = np.linspace(0.0, len(arr) - 1, n, dtype=np.float64)
    if log_interp:
        return np.exp(np.interp(x_dst, x_src, np.log(arr)))
    return np.interp(x_dst, x_src, arr)


def _apply_env(x: np.ndarray, env: Optional[Union[float, Iterable[float]]]) -> np.ndarray:
    if env is None or len(x) == 0:
        return x
    e = _resolve_control(env, len(x), log_interp=False)
    return x * e


def _poly_blep(phase: np.ndarray, dt: np.ndarray) -> np.ndarray:
    """PolyBLEP residual for a unit +1 step transition at phase == 0."""
    corr = np.zeros_like(phase)
    valid = dt > 1e-7
    m1 = valid & (phase < dt)
    if np.any(m1):
        u = phase[m1] / dt[m1]
        corr[m1] = u - 0.5 * u * u - 0.5
    m2 = valid & (phase > (1.0 - dt))
    if np.any(m2):
        u = (phase[m2] - 1.0) / dt[m2]
        corr[m2] = 0.5 * (u + 1.0) ** 2
    return corr


# ---------------------------------------------------------------------------
# GB PSG 4-Channel Primitives & Stepped Envelopes
# ---------------------------------------------------------------------------

def step_env(levels_4bit: Sequence[Union[int, float]], tick_hz: float = 60.0, sr: int = SR) -> np.ndarray:
    """4-bit stepped GBA hardware volume envelope at `tick_hz` (e.g. 60 Hz or 120 Hz).

    `levels_4bit`: sequence of 4-bit volume steps in 0..15.
    """
    lv = np.asarray(list(levels_4bit), dtype=np.float64)
    if len(lv) == 0:
        return np.zeros(0, dtype=np.float32)
    lv = np.clip(np.round(lv), 0.0, 15.0) / 15.0
    n = max(1, int(round((len(lv) / float(tick_hz)) * sr)))
    idx = np.minimum((np.arange(n) * float(tick_hz) / float(sr)).astype(int), len(lv) - 1)
    return lv[idx].astype(np.float32)


def exp_env(
    dur: float,
    atk: float = 0.002,
    tau: float = 0.06,
    hold: float = 0.0,
    steps: Optional[int] = 16,
    sr: int = SR,
) -> np.ndarray:
    """Attack-hold-exponential-decay envelope quantized to `steps` (default 16 = 4-bit)."""
    n = max(0, int(round(dur * sr)))
    if n == 0:
        return np.zeros(0, dtype=np.float32)
    t = np.arange(n, dtype=np.float64) / float(sr)
    if atk > 0.0:
        e_atk = np.minimum(1.0, t / float(atk))
    else:
        e_atk = np.ones(n, dtype=np.float64)
    t_rel = np.maximum(0.0, t - max(0.0, float(atk)) - max(0.0, float(hold)))
    tau_safe = max(1e-5, float(tau))
    e_dec = np.where(t < float(atk) + float(hold), 1.0, np.exp(-t_rel / tau_safe))
    e = np.clip(e_atk * e_dec, 0.0, 1.0)
    if steps is not None and steps > 1:
        denom = float(steps - 1)
        e = np.round(e * denom) / denom
    return e.astype(np.float32)


def pulse(
    freqs: Union[float, Iterable[float]],
    dur: float,
    duty: Union[float, Iterable[float]] = 0.25,
    env: Optional[Union[float, Iterable[float]]] = None,
    sr: int = SR,
) -> np.ndarray:
    """GB PSG Pulse Channel (Ch1/Ch2) with duty in {0.125, 0.25, 0.5, 0.75}.

    Uses 4x oversampled PolyBLEP + Kaiser FIR decimation to preserve crisp square-wave
    harmonics without harsh Nyquist foldover screech, and removes asymmetric duty DC
    offset so short gated notes never click or thump.
    """
    n = max(0, int(round(dur * sr)))
    if n == 0:
        return np.zeros(0, dtype=np.float32)

    os_fac = 4
    sr_os = sr * os_fac
    n_os = n * os_fac

    f_ctrl = _resolve_control(freqs, n, log_interp=True)
    if os_fac > 1:
        f_os = np.interp(
            np.linspace(0.0, max(0, n - 1), n_os),
            np.arange(n, dtype=np.float64),
            f_ctrl,
        )
    else:
        f_os = f_ctrl

    d_ctrl = _resolve_control(duty, n, log_interp=False)
    d_os = np.interp(
        np.linspace(0.0, max(0, n - 1), n_os),
        np.arange(n, dtype=np.float64),
        d_ctrl,
    )
    d_os = np.clip(d_os, 0.02, 0.98)

    active = f_os > 0.0
    dt = np.where(active, np.clip(f_os / float(sr_os), 0.0, 0.45), 0.0)
    ph = np.cumsum(dt) % 1.0

    # Zero-mean asymmetric pulse scaled to peak 1.0 while keeping exact harmonic ratios
    hi = 1.0 - d_os
    lo = -d_os
    scale = 1.0 / np.maximum(d_os, 1.0 - d_os)
    y_os = np.where(ph < d_os, hi, lo) * scale
    y_os += scale * _poly_blep(ph, dt)
    y_os -= scale * _poly_blep((ph - d_os) % 1.0, dt)
    y_os = np.where(active, y_os, 0.0)

    y = resample_poly(y_os, 1, os_fac)[:n]
    pk = float(np.max(np.abs(y))) if len(y) else 0.0
    if pk > 0.98:
        y = y * (0.98 / pk)
    y = _apply_env(y, env)
    return y.astype(np.float32)


def pulse_seq(
    notes: Sequence[Union[int, float, str, None]],
    step_sec: float,
    duty: float = 0.25,
    decay: float = 0.85,
    slide: bool = False,
    env: Optional[Union[float, Iterable[float]]] = None,
    unit: str = "auto",
    sr: int = SR,
) -> np.ndarray:
    """Play a sequence of notes (MIDI numbers, Hz, note names, or None for rest) on Pulse.

    When `slide=False`, each non-rest step triggers a crisp 4-bit stepped pluck/chime.
    When `slide=True`, phase runs continuously with quick GBA portamento glides between
    consecutive notes and a shared sustained envelope.
    """
    seq = list(notes)
    if len(seq) == 0 or step_sec <= 0.0:
        return np.zeros(0, dtype=np.float32)

    # Determine whether plain numeric inputs are MIDI or Hz consistently across sequence
    if unit == "auto":
        nums = [float(v) for v in seq if v is not None and not isinstance(v, str) and float(v) > 0.0]
        use_midi = bool(nums) and all(12.0 <= v <= 127.0 for v in nums)
    elif unit == "midi":
        use_midi = True
    else:
        use_midi = False

    def _to_hz(v: Union[int, float, str, None]) -> float:
        if v is None:
            return 0.0
        if isinstance(v, str):
            return note_to_hz(v)
        fv = float(v)
        if fv <= 0.0:
            return 0.0
        return midi_to_hz(fv) if use_midi else fv

    hz_list = [_to_hz(v) for v in seq]
    step_n = max(1, int(round(step_sec * sr)))
    total_n = step_n * len(hz_list)

    if not slide:
        out = np.zeros(total_n, dtype=np.float64)
        tau = max(0.004, float(step_sec) * max(0.05, float(decay)))
        note_env = exp_env(step_n / float(sr), atk=0.0015, tau=tau, hold=0.0, steps=16, sr=sr)
        # Tiny 2ms release ramp at step end to prevent abrupt cutoff click
        rel_n = min(len(note_env), max(4, int(0.002 * sr)))
        note_env[-rel_n:] *= np.linspace(1.0, 0.0, rel_n, dtype=np.float32)
        for i, f_hz in enumerate(hz_list):
            if f_hz <= 0.0:
                continue
            seg = pulse(f_hz, step_n / float(sr), duty=duty, env=note_env, sr=sr)
            s0 = i * step_n
            m = min(step_n, len(seg), total_n - s0)
            out[s0 : s0 + m] += seg[:m]
        out = _apply_env(out, env)
        return out.astype(np.float32)

    # slide=True: continuous phase + portamento between adjacent pitched notes
    freqs = np.zeros(total_n, dtype=np.float64)
    gate = np.zeros(total_n, dtype=np.float64)
    glide_n = max(1, int(round(step_n * 0.25)))
    prev_f = 0.0
    for i, f_hz in enumerate(hz_list):
        s0 = i * step_n
        s1 = s0 + step_n
        if f_hz <= 0.0:
            prev_f = 0.0
            continue
        if prev_f > 0.0 and prev_f != f_hz:
            gn = min(glide_n, step_n)
            freqs[s0 : s0 + gn] = np.exp(np.linspace(np.log(prev_f), np.log(f_hz), gn))
            freqs[s0 + gn : s1] = f_hz
        else:
            freqs[s0:s1] = f_hz
        gate[s0:s1] = 1.0
        prev_f = f_hz

    # Smooth gate edges + overall 4-bit stepped decay over active duration
    if np.any(gate > 0.0):
        # Gentle release on rests and tail
        tau_tot = max(0.01, total_n / float(sr) * max(0.15, float(decay)))
        overall_env = exp_env(total_n / float(sr), atk=0.002, tau=tau_tot, steps=16, sr=sr)
        # De-click gate transitions (1.5 ms)
        k_len = max(3, int(round(0.0015 * sr)))
        gate_smooth = np.convolve(gate, np.ones(k_len) / k_len, mode="same")
        comb_env = gate_smooth * overall_env
    else:
        comb_env = gate

    out = pulse(freqs, total_n / float(sr), duty=duty, env=comb_env, sr=sr).astype(np.float64)
    out = _apply_env(out, env)
    return out.astype(np.float32)


def wave4(
    freqs: Union[float, Iterable[float]],
    dur: float,
    shape: Union[str, Sequence[float]] = "tri",
    env: Optional[Union[float, Iterable[float]]] = None,
    sr: int = SR,
) -> np.ndarray:
    """GB/GBA Wave Channel (Ch3): 4-bit (16-level) 32-sample programmable wavetable."""
    n = max(0, int(round(dur * sr)))
    if n == 0:
        return np.zeros(0, dtype=np.float32)

    if isinstance(shape, str):
        key = shape.lower()
        if key not in WAVETABLES:
            raise ValueError(f"Unknown wave4 shape {shape!r}; choose from {list(WAVETABLES)}")
        table = WAVETABLES[key]
    else:
        table = _quantize_wave4(np.asarray(list(shape), dtype=np.float64))

    t_len = len(table)
    os_fac = 4
    sr_os = sr * os_fac
    n_os = n * os_fac

    f_ctrl = _resolve_control(freqs, n, log_interp=True)
    f_os = np.interp(
        np.linspace(0.0, max(0, n - 1), n_os),
        np.arange(n, dtype=np.float64),
        f_ctrl,
    )
    active = f_os > 0.0
    dt = np.where(active, np.clip(f_os / float(sr_os), 0.0, 0.45), 0.0)
    ph = np.cumsum(dt) % 1.0
    idx = (ph * float(t_len)).astype(np.int64) % t_len
    y_os = np.where(active, table[idx], 0.0)

    y = resample_poly(y_os, 1, os_fac)[:n]
    pk = float(np.max(np.abs(y))) if len(y) else 0.0
    if pk > 0.98:
        y = y * (0.98 / pk)
    y = _apply_env(y, env)
    return y.astype(np.float32)


def lfsr_noise(
    clock_hz: Union[float, Iterable[float]],
    dur: float,
    width7: bool = False,
    env: Optional[Union[float, Iterable[float]]] = None,
    phase: int = 0,
    sr: int = SR,
) -> np.ndarray:
    """GB/GBA Noise Channel (Ch4) using true 7-bit (127-step) or 15-bit (32767-step) LFSR.

    `width7=True`: 7-bit periodic metallic rasp (sword clangs, shields, electric shimmer).
    `width7=False`: 15-bit gritty pseudo-random noise (slashes, blasts, footsteps, weather).
    `clock_hz`: scalar or swept/per-frame array in Hz.
    """
    n = max(0, int(round(dur * sr)))
    if n == 0:
        return np.zeros(0, dtype=np.float32)

    clk_ctrl = _resolve_control(clock_hz, n, log_interp=True)
    max_clk = float(np.max(clk_ctrl)) if len(clk_ctrl) else 0.0

    if max_clk <= 44100.0:
        os_fac = 4
    elif max_clk <= 120000.0 or n > sr * 2:
        os_fac = 8
    else:
        os_fac = 16

    sr_os = sr * os_fac
    n_os = n * os_fac
    clk_os = np.interp(
        np.linspace(0.0, max(0, n - 1), n_os),
        np.arange(n, dtype=np.float64),
        clk_ctrl,
    )
    clk_os = np.maximum(0.0, clk_os)

    table = _LFSR_7 if width7 else _LFSR_15
    period = len(table)

    pos = np.cumsum(clk_os / float(sr_os)) + float(phase)
    idx = (pos.astype(np.int64)) % period
    y_os = np.where(clk_os > 0.0, table[idx], 0.0)

    y = resample_poly(y_os, 1, os_fac)[:n]
    pk = float(np.max(np.abs(y))) if len(y) else 0.0
    if pk > 0.98:
        y = y * (0.98 / pk)
    y = _apply_env(y, env)
    return y.astype(np.float32)


# ---------------------------------------------------------------------------
# DirectSound Zero-Order-Hold Sample Cruncher & Transient Extractor
# ---------------------------------------------------------------------------

def gba_zoh_crush(
    x: np.ndarray,
    target_sr: int = 13379,
    bits: int = 8,
    sr: int = SR,
) -> np.ndarray:
    """Decimate via nearest-neighbor zero-order-hold staircase and quantize to `bits` PCM.

    Produces authentic GBA DirectSound PWM staircase sparkle at classic mixer rates
    such as 8000, 10512, 13379, or 16384 Hz and 7- or 8-bit signed PCM depth.
    """
    arr = np.asarray(x, dtype=np.float64)
    if arr.ndim > 1:
        arr = np.mean(arr, axis=1)
    n = len(arr)
    if n == 0:
        return np.zeros(0, dtype=np.float32)

    if target_sr is not None and 0 < target_sr < sr:
        # Hold each sample selected on the target_sr grid across the sr timeline
        step_idx = np.floor(np.arange(n, dtype=np.float64) * (float(target_sr) / float(sr)))
        src_idx = np.round(step_idx * (float(sr) / float(target_sr))).astype(np.int64)
        src_idx = np.clip(src_idx, 0, n - 1)
        y = arr[src_idx]
    else:
        y = arr.copy()

    if bits is not None and 2 <= int(bits) < 16:
        levels = float(2 ** (int(bits) - 1))
        y = np.clip(np.round(y * levels), -levels, levels - 1.0) / levels

    return y.astype(np.float32)


def _butter_hp(x: np.ndarray, hz: float, order: int = 2, sr: int = SR) -> np.ndarray:
    if hz <= 0.0 or hz >= sr * 0.45 or len(x) < 12:
        return x
    sos = butter(order, hz, btype="high", fs=sr, output="sos")
    return sosfilt(sos, x)


def _butter_lp(x: np.ndarray, hz: float, order: int = 2, sr: int = SR) -> np.ndarray:
    if hz <= 0.0 or hz >= sr * 0.48 or len(x) < 12:
        return x
    sos = butter(order, hz, btype="low", fs=sr, output="sos")
    return sosfilt(sos, x)


def _peaking_eq(x: np.ndarray, f0: float, q: float, gain_db: float, sr: int = SR) -> np.ndarray:
    if abs(gain_db) < 1e-3 or f0 <= 0.0 or f0 >= sr * 0.45 or len(x) < 12:
        return x
    A = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * np.pi * f0 / float(sr)
    alpha = np.sin(w0) / (2.0 * q)
    b0 = 1.0 + alpha * A
    b1 = -2.0 * np.cos(w0)
    b2 = 1.0 - alpha * A
    a0 = 1.0 + alpha / A
    a1 = -2.0 * np.cos(w0)
    a2 = 1.0 - alpha / A
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)
    return sosfilt(sos, x)


def _resample_audio(x: np.ndarray, sr_in: int, sr_out: int) -> np.ndarray:
    if sr_in == sr_out or len(x) == 0:
        return x.astype(np.float64)
    g = gcd(int(sr_in), int(sr_out))
    return resample_poly(x.astype(np.float64), int(sr_out) // g, int(sr_in) // g)


def load_crushed_transient(
    rel_path_in_gen: str,
    dur: float = 0.12,
    target_sr: int = 11025,
    bits: int = 7,
    hp_hz: float = 350.0,
    lp_hz: float = 4200.0,
    sr: int = SR,
) -> np.ndarray:
    """Extract a short, heavily crushed GBA DirectSound transient from `Tools/sfx_real/gen_20261204/`.

    Trims leading silence, slices `dur` seconds from the onset, band-limits to
    `[hp_hz, lp_hz]`, and applies `gba_zoh_crush` so it blends strictly as lo-fi
    GBA cartridge PCM grit rather than realistic audio.
    """
    path = rel_path_in_gen if os.path.isabs(rel_path_in_gen) else os.path.join(_GEN_DIR, rel_path_in_gen)
    data, file_sr = sf.read(path, dtype="float64", always_2d=False)
    if data.ndim > 1:
        data = np.mean(data, axis=1)
    if len(data) == 0:
        return np.zeros(max(1, int(round(dur * sr))), dtype=np.float32)

    data = np.nan_to_num(data, nan=0.0, posinf=0.0, neginf=0.0)
    data = data - float(np.mean(data))

    # Locate transient onset (-30 dB of peak with 2ms pre-roll)
    pk = float(np.max(np.abs(data)))
    if pk > 1e-8:
        on_idx = np.where(np.abs(data) >= pk * (10.0 ** (-30.0 / 20.0)))[0]
        start = max(0, int(on_idx[0]) - int(0.002 * file_sr)) if len(on_idx) else 0
        data = data[start:]

    y = _resample_audio(data, int(file_sr), sr)
    n_tgt = max(1, int(round(dur * sr)))
    if len(y) > n_tgt:
        y = y[:n_tgt]
    elif len(y) < n_tgt:
        y = np.pad(y, (0, n_tgt - len(y)))

    y = _butter_hp(y, hp_hz, order=2, sr=sr)
    y = _butter_lp(y, lp_hz, order=2, sr=sr)

    pk2 = float(np.max(np.abs(y)))
    if pk2 > 1e-8:
        y = y / pk2 * 0.95

    y = gba_zoh_crush(y, target_sr=target_sr, bits=bits, sr=sr).astype(np.float64)

    # Fast transient shaping (1ms attack, exponential decay + 6ms tail fade)
    t = np.arange(n_tgt, dtype=np.float64) / float(sr)
    atk = np.minimum(1.0, t / 0.001)
    dec = np.exp(-t / max(0.015, dur * 0.45))
    y *= atk * dec
    fade_n = min(n_tgt, max(8, int(0.006 * sr)))
    y[-fade_n:] *= np.linspace(1.0, 0.0, fade_n)
    return y.astype(np.float32)


# ---------------------------------------------------------------------------
# Unified GBA Cartridge Master Bus
# ---------------------------------------------------------------------------

def _trim_silence(
    x: np.ndarray,
    sr: int,
    head_db: float = -42.0,
    head_ms: float = 2.0,
    tail_db: float = -54.0,
    tail_ms: float = 25.0,
) -> np.ndarray:
    a = np.abs(x)
    pk = float(np.max(a))
    if pk < 1e-8:
        return x
    on = np.where(a >= pk * (10.0 ** (head_db / 20.0)))[0]
    end = np.where(a >= pk * (10.0 ** (tail_db / 20.0)))[0]
    s0 = max(0, int(on[0]) - int(round(head_ms / 1000.0 * sr))) if len(on) else 0
    s1 = min(len(x), int(end[-1]) + 1 + int(round(tail_ms / 1000.0 * sr))) if len(end) else len(x)
    if s1 <= s0:
        return x
    return x[s0:s1]


def gba_master(
    x: np.ndarray,
    peak_db: float = -6.0,
    zoh_sr: Optional[int] = 16384,
    bits: Optional[int] = 8,
    hp_hz: float = 150.0,
    lp_hz: float = 6200.0,
    trim: bool = True,
    loop_fade: float = 0.0,
    sr: int = SR,
) -> np.ndarray:
    """Unified AGB-001 GBA Cartridge Master Bus.

    Applies DC removal, optional tight silence trim, DirectSound ZOH & bit-depth
    quantization at full scale (preserving dynamic resolution for quiet SFX/loops),
    AGB-001 handheld speaker voicing (HPF, +2.5 dB midrange presence around 1.85 kHz,
    DAC LPF ceiling), peak normalization to `peak_db`, and clean fade-out or
    equal-power seamless `loop_fade`.
    """
    y = np.asarray(x, dtype=np.float64)
    if y.ndim > 1:
        y = np.mean(y, axis=1)
    if len(y) == 0:
        return np.zeros(1, dtype=np.float32)

    y = np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0)
    y = y - float(np.mean(y))

    pk = float(np.max(np.abs(y)))
    if pk < 1e-10:
        return np.zeros(len(y), dtype=np.float32)

    if trim and loop_fade <= 0.0:
        y = _trim_silence(y, sr)
        y = y - float(np.mean(y))

    # Quantize at near full scale so quiet SFX/loops still get full 7/8-bit resolution
    pk = float(np.max(np.abs(y)))
    if pk > 1e-10 and ((zoh_sr is not None and zoh_sr > 0) or (bits is not None and bits < 16)):
        y_norm = y / pk * 0.95
        y = gba_zoh_crush(
            y_norm,
            target_sr=zoh_sr if zoh_sr else sr,
            bits=bits if bits else 16,
            sr=sr,
        ).astype(np.float64)

    # AGB-001 handheld speaker & DAC voicing
    y = _butter_hp(y, hp_hz, order=2, sr=sr)
    y = _peaking_eq(y, 1850.0, 0.85, 2.5, sr=sr)
    y = _butter_lp(y, lp_hz, order=2, sr=sr)
    y = y - float(np.mean(y))

    # Seamless circular equal-power loop crossfade or clean one-shot end fade
    if loop_fade > 0.0 and len(y) >= 48:
        fade_n = min(len(y) // 3, max(16, int(round(loop_fade * sr))))
        t = np.linspace(0.0, np.pi / 2.0, fade_n, dtype=np.float64)
        head = y[:fade_n] * np.sin(t) + y[-fade_n:] * np.cos(t)
        y = np.concatenate([head, y[fade_n:-fade_n]])
    else:
        in_n = min(len(y), max(4, int(round(0.0005 * sr))))
        y[:in_n] *= np.linspace(0.0, 1.0, in_n, dtype=np.float64)
        out_n = min(len(y), max(16, int(round(0.008 * sr))))
        y[-out_n:] *= np.linspace(1.0, 0.0, out_n, dtype=np.float64)

    pk_out = float(np.max(np.abs(y)))
    if pk_out > 1e-10:
        target_amp = 10.0 ** (float(peak_db) / 20.0)
        y = y / pk_out * target_amp

    y = np.clip(y, -0.999, 0.999)
    y = np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0)
    return y.astype(np.float32)


# ---------------------------------------------------------------------------
# Layering, Filtering, Saving & Quality Helpers
# ---------------------------------------------------------------------------

def bp_filter(x: np.ndarray, lo_hz: float, hi_hz: float, order: int = 2, sr: int = SR) -> np.ndarray:
    """Band-pass filter helper at `sr`."""
    y = np.asarray(x, dtype=np.float64)
    hi_safe = min(float(hi_hz), sr * 0.46)
    lo_safe = max(10.0, min(float(lo_hz), hi_safe * 0.9))
    sos = butter(order, [lo_safe, hi_safe], btype="band", fs=sr, output="sos")
    return sosfilt(sos, y).astype(np.float32)


def hp_filter(x: np.ndarray, hz: float, order: int = 2, sr: int = SR) -> np.ndarray:
    """High-pass filter helper at `sr`."""
    return _butter_hp(np.asarray(x, dtype=np.float64), hz, order=order, sr=sr).astype(np.float32)


def lp_filter(x: np.ndarray, hz: float, order: int = 2, sr: int = SR) -> np.ndarray:
    """Low-pass filter helper at `sr`."""
    return _butter_lp(np.asarray(x, dtype=np.float64), hz, order=order, sr=sr).astype(np.float32)


def mix(*layers: np.ndarray) -> np.ndarray:
    """Sum multiple mono layers of varying lengths into one float32 buffer."""
    valid = [np.asarray(l, dtype=np.float64).ravel() for l in layers if l is not None and len(l) > 0]
    if not valid:
        return np.zeros(0, dtype=np.float32)
    n = max(len(l) for l in valid)
    out = np.zeros(n, dtype=np.float64)
    for l in valid:
        out[: len(l)] += l
    return out.astype(np.float32)


def at(buf: np.ndarray, x: np.ndarray, t_sec: float, gain: float = 1.0, sr: int = SR) -> np.ndarray:
    """Add `x * gain` into `buf` starting at `t_sec` seconds (extending if needed if returned)."""
    i0 = max(0, int(round(t_sec * sr)))
    src = np.asarray(x, dtype=buf.dtype).ravel() * gain
    m = min(len(src), len(buf) - i0)
    if m > 0:
        buf[i0 : i0 + m] += src[:m]
    return buf


def save_wav(path: str, x: np.ndarray, sr: int = SR) -> str:
    """Save mono float32 audio as 16-bit PCM WAV (`PCM_16`), creating parent dirs."""
    parent = os.path.dirname(os.path.abspath(path))
    if parent:
        os.makedirs(parent, exist_ok=True)
    y = np.asarray(x, dtype=np.float32)
    if y.ndim > 1:
        y = np.mean(y, axis=1).astype(np.float32)
    y = np.clip(np.nan_to_num(y, nan=0.0, posinf=0.0, neginf=0.0), -1.0, 1.0)
    sf.write(path, y, sr, subtype="PCM_16")
    return path


def audio_check(x: np.ndarray, sr: int = SR) -> dict:
    """Validate audio buffer for NaNs, DC offset, clipping, duration, and levels."""
    arr = np.asarray(x, dtype=np.float64)
    if len(arr) == 0 or not np.all(np.isfinite(arr)):
        return {"ok": False, "reason": "empty_or_nonfinite"}
    pk = float(np.max(np.abs(arr)))
    rms = float(np.sqrt(np.mean(arr ** 2)))
    dc = float(np.mean(arr))
    peak_db = 20.0 * np.log10(pk + 1e-12)
    rms_db = 20.0 * np.log10(rms + 1e-12)
    return {
        "ok": bool(pk > 1e-6 and pk <= 1.0 and abs(dc) < 0.05),
        "dur": round(float(len(arr) / float(sr)), 4),
        "peak_db": round(float(peak_db), 2),
        "rms_db": round(float(rms_db), 2),
        "dc_offset": round(float(dc), 6),
        "clipped": bool(pk > 1.0),
    }


# ---------------------------------------------------------------------------
# Audition Reel Builder
# ---------------------------------------------------------------------------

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
    """Concatenate clips in `clip_names` into one WAV with `gap_sec` silence between them.

    Writes `[MM:SS.ss - MM:SS.ss] clip_name (dur, peak_db)` timestamps into
    `out_manifest_txt` so the full pack can be auditioned sequentially.
    """
    gap_n = max(0, int(round(gap_sec * sr)))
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

        data, file_sr = sf.read(clip_path, dtype="float32", always_2d=False)
        if data.ndim > 1:
            data = np.mean(data, axis=1).astype(np.float32)
        if int(file_sr) != sr:
            data = _resample_audio(data, int(file_sr), sr).astype(np.float32)
        data = np.clip(np.nan_to_num(data, nan=0.0, posinf=0.0, neginf=0.0), -0.999, 0.999)

        dur = len(data) / float(sr)
        pk = float(np.max(np.abs(data))) if len(data) else 0.0
        peak_db = 20.0 * np.log10(pk + 1e-12)

        t0 = cursor_samples / float(sr)
        t1 = (cursor_samples + len(data)) / float(sr)
        line = f"[{_fmt_ts(t0)} - {_fmt_ts(t1)}] {clip_label} ({dur:.3f}s, {peak_db:.1f} dB)"
        manifest_lines.append(line)
        clip_entries.append({
            "name": clip_label,
            "start_sec": round(t0, 4),
            "end_sec": round(t1, 4),
            "dur": round(dur, 4),
            "peak_db": round(peak_db, 2),
        })

        chunks.append(data)
        cursor_samples += len(data)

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
    "WAVETABLES",
    "midi_to_hz",
    "note_to_hz",
    "sweep",
    "pitch_table",
    "step_env",
    "exp_env",
    "pulse",
    "pulse_seq",
    "wave4",
    "lfsr_noise",
    "gba_zoh_crush",
    "load_crushed_transient",
    "gba_master",
    "bp_filter",
    "hp_filter",
    "lp_filter",
    "mix",
    "at",
    "save_wav",
    "audio_check",
    "build_audition_reel",
]
