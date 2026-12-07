"""GBA Sound Designer Pack: `ui` (UI, Menus, Dice, Wire, GUI Drawers & Coins - 24 clips).

Take 2: Sharper silhouette separation, dynamic organic coin pours, stepped 4-bit
GUI drawer slides, and cohesive pack-wide RMS/spectral balance via `sfx_gba_hw.py`.
"""

from __future__ import annotations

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
    lfsr_noise,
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

TAKE_DIR = str(REPO_ROOT / "Captures" / "sfx_gba_retakes" / "take_2" / "ui")
REEL_WAV = str(REPO_ROOT / "Captures" / "sfx_gba_retakes" / "take_2" / "ui_reel.wav")
REEL_TXT = str(REPO_ROOT / "Captures" / "sfx_gba_retakes" / "take_2" / "ui_reel.txt")

CLIP_NAMES = [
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
]


def _fade_tail(x: np.ndarray, ms: float = 3.0) -> np.ndarray:
    """Apply a tiny linear tail de-click ramp."""
    y = np.asarray(x, dtype=np.float32).copy()
    n = min(len(y), max(4, int(round(ms / 1000.0 * SR))))
    if n > 0:
        y[-n:] *= np.linspace(1.0, 0.0, n, dtype=np.float32)
    return y


def _spectral_centroid(x: np.ndarray, sr: int = SR) -> float:
    arr = np.asarray(x, dtype=np.float64)
    if len(arr) < 16:
        return 0.0
    mag = np.abs(np.fft.rfft(arr))
    freqs = np.fft.rfftfreq(len(arr), 1.0 / sr)
    denom = float(np.sum(mag))
    if denom < 1e-12:
        return 0.0
    return float(np.sum(freqs * mag) / denom)


def _gba_coin_chime(
    n1: str = "B5",
    n2: str = "E6",
    dur1: float = 0.028,
    dur2: float = 0.105,
    duty: float = 0.25,
    shimmer: float = 0.20,
    bell_body: float = 0.28,
    grace_note: str | None = None,
    clink_ms: float = 0.0035,
    decay_steps: list[int] | None = None,
) -> np.ndarray:
    """Classic GBA RPG coin chime with optional 5ms 12.5% grace transient & 4-bit stepped decay."""
    f1 = note_to_hz(n1)
    f2 = note_to_hz(n2)
    grace_dur = 0.005 if grace_note else 0.0
    total = grace_dur + dur1 + dur2
    buf = np.zeros(int(round(total * SR)) + 64, dtype=np.float32)

    if grace_note:
        fg = note_to_hz(grace_note)
        eg = step_env([14, 10], tick_hz=400.0)
        pg = _fade_tail(pulse(fg, grace_dur, duty=0.125, env=eg), 1.0)
        at(buf, pg, 0.0, 0.90)

    e1 = step_env([15, 13, 11], tick_hz=3.0 / max(0.01, dur1))
    p1 = _fade_tail(pulse(f1, dur1, duty=duty, env=e1), 2.0)

    if decay_steps is not None:
        e2 = step_env(decay_steps, tick_hz=len(decay_steps) / max(0.02, dur2))
    else:
        e2 = exp_env(dur2, atk=0.001, tau=dur2 * 0.36, steps=16)
    p2 = _fade_tail(pulse(f2, dur2, duty=duty, env=e2), 3.5)

    # Warm Wave-channel bell harmonic an octave below note 2
    w2 = _fade_tail(wave4(f2 * 0.5, dur2, shape="bell", env=e2 * bell_body), 3.5)

    # Crisp 3ms 7-bit metallic LFSR clink transient
    sh_dur = max(0.003, clink_ms)
    e_sh = exp_env(sh_dur, atk=0.0004, tau=max(0.0015, sh_dur * 0.45), steps=16)
    sh = lfsr_noise(sweep(15500.0, 9000.0, sh_dur), sh_dur, width7=True, env=e_sh)
    sh = bp_filter(sh, 1900.0, 5600.0, order=2) * shimmer

    at(buf, sh, 0.0, 1.0)
    at(buf, p1, grace_dur, 0.88)
    at(buf, p2, grace_dur + dur1, 1.0)
    at(buf, w2, grace_dur + dur1, 1.0)
    return buf


# ---------------------------------------------------------------------------
# Coin Clips
# ---------------------------------------------------------------------------

def gen_coin_few_1() -> np.ndarray:
    # Brisk 3-coin cascade with 5ms 12.5% pulse grace-note transients & 4-bit stepped decay
    buf = np.zeros(int(round(0.36 * SR)), dtype=np.float32)
    steps_4bit = [15, 13, 10, 8, 6, 4, 2, 1, 0]
    chimes = [
        (0.000, "F#5", "B5", "E6", 0.90),
        (0.062, "F#5", "B5", "E6", 0.94),
        (0.124, "G#5", "C#6", "F#6", 1.00),
    ]
    for t0, ng, n1, n2, g in chimes:
        ch = _gba_coin_chime(
            n1,
            n2,
            dur1=0.025,
            dur2=0.105,
            duty=0.25,
            shimmer=0.22,
            bell_body=0.30,
            grace_note=ng,
            clink_ms=0.005,
            decay_steps=steps_4bit,
        )
        at(buf, ch, t0, g)
    return gba_master(buf, peak_db=-5.0, zoh_sr=16384, bits=8)


def gen_coin_few_2() -> np.ndarray:
    # Distinct 3-note rising coin triad with tight 4-bit stepped decay + peak shimmer on 3rd note
    buf = np.zeros(int(round(0.36 * SR)), dtype=np.float32)
    steps_tight = [15, 12, 9, 6, 4, 2, 0]
    triad = [
        (0.000, "A5", "E6", 0.86, 0.085, False),
        (0.064, "B5", "F#6", 0.92, 0.085, False),
        (0.128, "D6", "A6", 1.00, 0.130, True),
    ]
    for t0, n1, n2, g, d2, is_peak in triad:
        ch = _gba_coin_chime(
            n1,
            n2,
            dur1=0.024,
            dur2=d2,
            duty=0.25,
            shimmer=0.24 if is_peak else 0.16,
            bell_body=0.28,
            clink_ms=0.004,
            decay_steps=steps_tight,
        )
        at(buf, ch, t0, g)
        if is_peak:
            # Crisp peak shimmer step on the third note (12.5% octave sparkle + 7-bit ping)
            e_pk = step_env([15, 11, 7, 4, 2, 0], tick_hz=60.0)
            p_pk = _fade_tail(pulse(note_to_hz("D7") * 0.5, len(e_pk) / float(SR), duty=0.125, env=e_pk), 3.0)
            sh_pk = bp_filter(
                lfsr_noise(sweep(16000.0, 10000.0, 0.020), 0.020, width7=True, env=exp_env(0.020, atk=0.0005, tau=0.006)),
                2400.0,
                5800.0,
            )
            at(buf, p_pk, t0 + 0.024, 0.52)
            at(buf, sh_pk, t0 + 0.024, 0.34)
    return gba_master(buf, peak_db=-5.0, zoh_sr=16384, bits=8)


def _emit_coin_stream(
    buf: np.ndarray,
    t_start: float,
    t_end: float,
    dt_start: float,
    dt_end: float,
    pitch_pool: list[tuple[str, str]],
    vel_base: float,
    vel_span: float,
    rng: np.random.Generator,
    step_offset: int = 0,
) -> int:
    """Emit an organic, jittered GBA coin burst with alternating duty & 3ms 7-bit LFSR clinks."""
    t = t_start
    idx = step_offset
    prev_p = -1
    span = max(0.05, t_end - t_start)
    steps_4bit = [15, 12, 8, 5, 2, 0]

    while t < t_end:
        prog = min(1.0, (t - t_start) / span)
        # Choose varied pentatonic/quartal coin pitch without rigid repetition
        hi_bias = int(prog * max(0, len(pitch_pool) - 3))
        cand = [i for i in range(hi_bias, min(len(pitch_pool), hi_bias + 4)) if i != prev_p]
        if not cand:
            cand = [0]
        p_idx = int(rng.choice(cand))
        prev_p = p_idx
        n1, n2 = pitch_pool[p_idx]

        # Alternating 12.5% / 25% pulse duty + stepped velocity accents
        duty = 0.125 if (idx % 2 == 1) else 0.25
        accent = 1.15 if (idx % 3 == 0 or (idx % 5 == 0 and prog > 0.4)) else 0.90
        gain = (vel_base + vel_span * prog) * accent * float(rng.uniform(0.92, 1.06))

        ch = _gba_coin_chime(
            n1,
            n2,
            dur1=0.018,
            dur2=0.052,
            duty=duty,
            shimmer=0.22,
            bell_body=0.22,
            clink_ms=0.003,
            decay_steps=steps_4bit,
        )
        at(buf, ch, t, gain)

        # Crisp extra 3ms 7-bit LFSR metallic clink edge per hit
        clink = bp_filter(
            lfsr_noise(float(rng.uniform(11000.0, 17000.0)), 0.0035, width7=True, env=exp_env(0.0035, atk=0.0003, tau=0.0014)),
            2000.0,
            5800.0,
        )
        at(buf, clink, t, 0.24 * accent)

        dt_mean = dt_start + (dt_end - dt_start) * prog
        dt = float(np.clip(dt_mean + rng.uniform(-0.008, 0.008), 0.036, 0.078))
        t += dt
        idx += 1
    return idx


def gen_coin_pour_1() -> np.ndarray:
    # ~1.0s accelerating burst with 42-68ms jittered spacing, quartal/pentatonic pitches, 3ms LFSR clinks
    rng = np.random.default_rng(101)
    buf = np.zeros(int(round(1.15 * SR)), dtype=np.float32)
    pool = [("G5", "D6"), ("A5", "D6"), ("A5", "E6"), ("B5", "E6"), ("C6", "G6"), ("D6", "G6")]
    _emit_coin_stream(buf, 0.0, 0.77, 0.066, 0.043, pool, vel_base=0.72, vel_span=0.20, rng=rng)

    steps_fin = [15, 14, 12, 10, 8, 6, 4, 3, 2, 1, 0]
    fin1 = _gba_coin_chime("B5", "E6", dur1=0.030, dur2=0.175, duty=0.25, shimmer=0.26, bell_body=0.36, grace_note="F#5", clink_ms=0.005, decay_steps=steps_fin)
    fin2 = _gba_coin_chime("E6", "B6", dur1=0.030, dur2=0.175, duty=0.125, shimmer=0.20, bell_body=0.20, clink_ms=0.004, decay_steps=steps_fin)
    at(buf, fin1, 0.805, 1.12)
    at(buf, fin2, 0.822, 0.65)
    return gba_master(buf, peak_db=-4.8, zoh_sr=16384, bits=8)


def gen_coin_pour_2() -> np.ndarray:
    # ~2.0s: 3 dynamic escalating cascade phrases with pitch/timing micro-variation & LFSR clinks
    rng = np.random.default_rng(202)
    buf = np.zeros(int(round(2.15 * SR)), dtype=np.float32)
    p1 = [("G5", "C6"), ("G5", "D6"), ("A5", "D6"), ("A5", "E6")]
    p2 = [("A5", "E6"), ("B5", "E6"), ("B5", "F#6"), ("C6", "G6")]
    p3 = [("B5", "E6"), ("C6", "G6"), ("D6", "G6"), ("D6", "A6"), ("E6", "B6")]

    idx = _emit_coin_stream(buf, 0.00, 0.52, 0.068, 0.052, p1, vel_base=0.64, vel_span=0.12, rng=rng, step_offset=0)
    idx = _emit_coin_stream(buf, 0.56, 1.14, 0.056, 0.044, p2, vel_base=0.74, vel_span=0.14, rng=rng, step_offset=idx)
    _emit_coin_stream(buf, 1.18, 1.75, 0.048, 0.040, p3, vel_base=0.82, vel_span=0.18, rng=rng, step_offset=idx)

    steps_fin = [15, 14, 12, 10, 8, 6, 4, 3, 2, 1, 0]
    fin1 = _gba_coin_chime("C6", "G6", dur1=0.032, dur2=0.195, duty=0.25, shimmer=0.28, bell_body=0.40, grace_note="G5", clink_ms=0.005, decay_steps=steps_fin)
    fin2 = _gba_coin_chime("E6", "B6", dur1=0.032, dur2=0.195, duty=0.125, shimmer=0.22, bell_body=0.24, clink_ms=0.004, decay_steps=steps_fin)
    at(buf, fin1, 1.795, 1.15)
    at(buf, fin2, 1.815, 0.70)
    return gba_master(buf, peak_db=-4.8, zoh_sr=16384, bits=8)


def gen_coin_pour_3() -> np.ndarray:
    # ~3.0s: 3-stage dynamic arc (accelerating trickle -> dense shower -> brief settle -> rich dual-pulse + Wave octave chime)
    rng = np.random.default_rng(303)
    buf = np.zeros(int(round(3.15 * SR)), dtype=np.float32)

    p_trickle = [("F#5", "B5"), ("G5", "D6"), ("A5", "D6"), ("A5", "E6")]
    p_shower = [("A5", "E6"), ("B5", "E6"), ("B5", "F#6"), ("C6", "G6"), ("D6", "G6"), ("D6", "A6")]
    p_settle = [("B5", "E6"), ("C6", "G6"), ("D6", "A6")]

    # Stage 1: accelerating trickle (0.00 - 0.85s)
    idx = _emit_coin_stream(buf, 0.00, 0.85, 0.072, 0.050, p_trickle, vel_base=0.60, vel_span=0.18, rng=rng, step_offset=0)
    # Stage 2: dense sparkling shower (0.89 - 2.46s)
    idx = _emit_coin_stream(buf, 0.89, 2.46, 0.048, 0.039, p_shower, vel_base=0.78, vel_span=0.20, rng=rng, step_offset=idx)
    # Stage 3: brief decelerating settle (2.50 - 2.71s)
    _emit_coin_stream(buf, 2.50, 2.70, 0.056, 0.072, p_settle, vel_base=0.80, vel_span=-0.06, rng=rng, step_offset=idx)

    # Richer dual-pulse + Wave octave final chime
    steps_fin = [15, 14, 12, 10, 9, 7, 5, 4, 3, 2, 1, 0]
    fin_main = _gba_coin_chime("C6", "G6", dur1=0.034, dur2=0.22, duty=0.25, shimmer=0.28, bell_body=0.45, grace_note="G5", clink_ms=0.005, decay_steps=steps_fin)
    fin_oct = _gba_coin_chime("E6", "B6", dur1=0.034, dur2=0.22, duty=0.125, shimmer=0.22, bell_body=0.28, clink_ms=0.004, decay_steps=steps_fin)
    e_w = step_env(steps_fin, tick_hz=len(steps_fin) / 0.22)
    w_oct = _fade_tail(wave4(note_to_hz("C5"), 0.22, shape="bell", env=e_w * 0.42), 5.0)
    at(buf, fin_main, 2.755, 1.15)
    at(buf, fin_oct, 2.775, 0.72)
    at(buf, w_oct, 2.790, 1.00)

    return gba_master(buf, peak_db=-4.8, zoh_sr=16384, bits=8)


# ---------------------------------------------------------------------------
# Dice Clips
# ---------------------------------------------------------------------------

def gen_dice_1() -> np.ndarray:
    # Chunky Wave+LFSR woody knock + crisp 3ms 7-bit LFSR edge + tight double-tap bounce (0ms, 28ms)
    buf = np.zeros(int(round(0.11 * SR)), dtype=np.float32)

    d1 = 0.048
    w1 = _fade_tail(wave4(sweep(530.0, 205.0, d1), d1, shape="pluck", env=exp_env(d1, atk=0.001, tau=0.016, steps=16)), 3.0)
    n15 = bp_filter(lfsr_noise(sweep(10500.0, 6200.0, 0.014), 0.014, width7=False, env=exp_env(0.014, atk=0.0005, tau=0.004)), 850.0, 4200.0)
    n7 = bp_filter(lfsr_noise(15000.0, 0.0035, width7=True, env=exp_env(0.0035, atk=0.0003, tau=0.0015)), 1600.0, 5200.0)

    at(buf, w1, 0.0, 0.98)
    at(buf, n15, 0.0, 0.58)
    at(buf, n7, 0.0, 0.55)

    # Tight double-tap bounce at 28ms
    d2 = 0.036
    w2 = _fade_tail(wave4(sweep(640.0, 260.0, d2), d2, shape="pluck", env=exp_env(d2, atk=0.001, tau=0.012, steps=16)), 3.0)
    n2 = bp_filter(lfsr_noise(12000.0, 0.010, width7=False, env=exp_env(0.010, atk=0.0005, tau=0.003)), 1100.0, 4600.0)
    at(buf, w2, 0.028, 0.60)
    at(buf, n2, 0.028, 0.42)

    return gba_master(buf, peak_db=-5.0, zoh_sr=13379, bits=8)


def gen_dice_2() -> np.ndarray:
    # Shifted Wave fundamental + distinct triple-bounce rattle (0ms, 38ms, 68ms) with 4-bit stepped decay
    buf = np.zeros(int(round(0.120 * SR)), dtype=np.float32)
    bounces = [
        (0.000, 670.0, 265.0, 0.040, 0.95, 12500.0),
        (0.038, 760.0, 310.0, 0.032, 0.70, 13800.0),
        (0.068, 860.0, 360.0, 0.028, 0.52, 15000.0),
    ]
    e_step = step_env([15, 11, 7, 4, 2, 0], tick_hz=160.0)
    for t0, f0, f1, dur, gain, clk in bounces:
        w = _fade_tail(wave4(sweep(f0, f1, dur), dur, shape="hollow", env=exp_env(dur, atk=0.001, hold=0.008, tau=dur * 0.40, steps=16)), 2.5)
        n = bp_filter(lfsr_noise(clk, 0.010, width7=False, env=e_step[: int(0.010 * SR)]), 1000.0, 4600.0)
        at(buf, w, t0, gain)
        at(buf, n, t0, gain * 0.45)

    return gba_master(buf, peak_db=-5.4, zoh_sr=13379, bits=8)


def gen_dice_3() -> np.ndarray:
    # Boosted ~-20dB RMS, brighter Wave upper harmonics + 7-bit LFSR onset clack, heavier primary knock + fast micro-skip
    buf = np.zeros(int(round(0.095 * SR)), dtype=np.float32)

    # Heavier primary knock with brighter upper-harmonic Wave ("brass" + "pluck")
    d1 = 0.052
    e1 = exp_env(d1, atk=0.001, hold=0.020, tau=0.020, steps=16)
    w1_body = _fade_tail(wave4(sweep(450.0, 175.0, d1), d1, shape="brass", env=e1), 3.0)
    w1_hi = _fade_tail(wave4(sweep(900.0, 380.0, 0.034), 0.034, shape="pluck", env=exp_env(0.034, atk=0.001, hold=0.010, tau=0.014, steps=16)), 2.5)
    n7 = bp_filter(lfsr_noise(sweep(16000.0, 8000.0, 0.010), 0.010, width7=True, env=exp_env(0.010, atk=0.0004, tau=0.0035)), 1200.0, 5200.0)

    at(buf, w1_body, 0.0, 0.98)
    at(buf, w1_hi, 0.0, 0.50)
    at(buf, n7, 0.0, 0.42)

    # Fast trailing micro-skip at 44ms
    d2 = 0.034
    w2 = _fade_tail(wave4(sweep(610.0, 270.0, d2), d2, shape="brass", env=exp_env(d2, atk=0.001, hold=0.010, tau=0.012, steps=16)), 2.5)
    n2 = bp_filter(lfsr_noise(13500.0, 0.008, width7=True, env=exp_env(0.008, atk=0.0004, tau=0.0025)), 1400.0, 5000.0)
    at(buf, w2, 0.044, 0.72)
    at(buf, n2, 0.044, 0.38)

    # Soft-clip initial transient spike so body RMS sits right around -20 dB
    buf = np.tanh(buf * 1.35).astype(np.float32)
    return gba_master(buf, peak_db=-5.6, zoh_sr=13379, bits=8)


# ---------------------------------------------------------------------------
# UI / Menu / Mechanical / Signature Clips
# ---------------------------------------------------------------------------

def gen_count_tick() -> np.ndarray:
    # 18ms high-mid 12.5% pulse tally pip with rapid +2 semitone micro-chirp in first 4ms
    dur = 0.018
    n_tot = max(1, int(round(dur * SR)))
    n_chirp = max(1, int(round(0.004 * SR)))
    f0 = note_to_hz("C6")
    f1 = note_to_hz("D6")  # +2 semitones
    freqs = np.empty(n_tot, dtype=np.float64)
    freqs[:n_chirp] = np.geomspace(f0, f1, n_chirp)
    freqs[n_chirp:] = f1

    e = step_env([15, 12, 8, 4, 1], tick_hz=5.0 / dur)
    p = _fade_tail(pulse(freqs, dur, duty=0.125, env=e[:n_tot]), 2.0)
    return gba_master(p, peak_db=-7.5, zoh_sr=16384, bits=8)


def gen_decide() -> np.ndarray:
    # KEPT INTACT (scored >= 9/10 in Take 1): Confident heroic 3-note GBA Battle-Execute chord/confirm!
    buf = np.zeros(int(round(0.38 * SR)), dtype=np.float32)

    n_hit = bp_filter(
        lfsr_noise(15000.0, 0.020, width7=True, env=exp_env(0.020, atk=0.0005, tau=0.006)),
        1100.0,
        5400.0,
    )
    at(buf, n_hit, 0.0, 0.50)

    e_a = exp_env(0.048, atk=0.001, tau=0.028, steps=16)
    e_b = exp_env(0.048, atk=0.001, tau=0.028, steps=16)
    e_c = exp_env(0.240, atk=0.0015, hold=0.045, tau=0.075, steps=16)

    at(buf, _fade_tail(pulse(note_to_hz("D5"), 0.048, duty=0.25, env=e_a), 2.5), 0.000, 0.85)
    at(buf, _fade_tail(pulse(note_to_hz("G5"), 0.048, duty=0.25, env=e_b), 2.5), 0.046, 0.90)
    at(buf, _fade_tail(pulse(note_to_hz("B5"), 0.240, duty=0.25, env=e_c), 8.0), 0.092, 0.95)

    at(buf, _fade_tail(pulse(note_to_hz("G4"), 0.048, duty=0.125, env=e_a), 2.5), 0.000, 0.55)
    at(buf, _fade_tail(pulse(note_to_hz("D5"), 0.048, duty=0.125, env=e_b), 2.5), 0.046, 0.60)
    at(buf, _fade_tail(pulse(note_to_hz("G5"), 0.240, duty=0.125, env=e_c), 8.0), 0.092, 0.65)

    at(buf, _fade_tail(wave4(note_to_hz("G3"), 0.048, shape="brass", env=e_a), 2.5), 0.000, 0.55)
    at(buf, _fade_tail(wave4(note_to_hz("B3"), 0.048, shape="brass", env=e_b), 2.5), 0.046, 0.60)
    at(buf, _fade_tail(wave4(note_to_hz("G4"), 0.240, shape="brass", env=e_c), 8.0), 0.092, 0.65)

    return gba_master(buf, peak_db=-4.5, zoh_sr=16384, bits=8)


def gen_gui_in() -> np.ndarray:
    # Crisp ~0.25s drawer deploy: stepped 4-bit Wave glide + light 7-bit LFSR slide + crisp 8ms latch pip
    buf = np.zeros(int(round(0.28 * SR)), dtype=np.float32)

    # 6-step quantized Wave glide (0.20s at 30 Hz step rate)
    w_dur = 0.20
    w_freqs = pitch_table(["G3", "A3", "C4", "D4", "E4", "G4"], tick_hz=30.0, slide=False)
    e_w = exp_env(w_dur, atk=0.006, hold=0.14, tau=0.04, steps=16)
    w_slide = _fade_tail(wave4(w_freqs, w_dur, shape="hollow", env=e_w), 3.0)

    # Light 7-bit LFSR stepped slide texture
    n_clks = pitch_table(np.geomspace(3800.0, 9600.0, 6), tick_hz=30.0, slide=False)
    n_slide = bp_filter(lfsr_noise(n_clks, w_dur, width7=True, env=e_w), 700.0, 4200.0) * 0.42

    at(buf, w_slide, 0.0, 0.88)
    at(buf, n_slide, 0.0, 1.0)

    # Crisp 8ms latch pip + micro lock thump at 0.205s
    p_latch = _fade_tail(pulse(note_to_hz("E6"), 0.010, duty=0.25, env=step_env([15, 11, 5, 0], tick_hz=400.0)), 1.5)
    n_latch = bp_filter(lfsr_noise(14000.0, 0.008, width7=True, env=exp_env(0.008, atk=0.0004, tau=0.003)), 1400.0, 5200.0)
    w_latch = _fade_tail(wave4(sweep(note_to_hz("E4"), note_to_hz("B3"), 0.026), 0.026, shape="tri", env=exp_env(0.026, atk=0.001, tau=0.008)), 2.5)
    at(buf, p_latch, 0.205, 0.95)
    at(buf, n_latch, 0.205, 0.55)
    at(buf, w_latch, 0.205, 0.65)

    return gba_master(buf, peak_db=-6.6, zoh_sr=13379, bits=8)


def gen_gui_out() -> np.ndarray:
    # Crisp ~0.19s drawer retract: stepped downward Wave glide + muted LFSR snap-shut thump
    buf = np.zeros(int(round(0.22 * SR)), dtype=np.float32)

    w_dur = 0.145
    w_freqs = pitch_table(["G4", "E4", "C4", "A3", "G3"], tick_hz=34.5, slide=False)
    e_w = exp_env(w_dur, atk=0.004, hold=0.09, tau=0.04, steps=16)
    w_slide = _fade_tail(wave4(w_freqs, w_dur, shape="hollow", env=e_w), 3.0)

    n_clks = pitch_table(np.geomspace(9200.0, 3200.0, 5), tick_hz=34.5, slide=False)
    n_slide = bp_filter(lfsr_noise(n_clks, w_dur, width7=True, env=e_w), 600.0, 3800.0) * 0.38

    at(buf, w_slide, 0.0, 0.85)
    at(buf, n_slide, 0.0, 1.0)

    # Muted LFSR snap-shut thump at 0.148s
    w_thump = _fade_tail(wave4(sweep(note_to_hz("D3"), note_to_hz("G2"), 0.042), 0.042, shape="tri", env=exp_env(0.042, atk=0.001, tau=0.013, steps=16)), 3.0)
    n_thump = bp_filter(lfsr_noise(4800.0, 0.018, width7=False, env=exp_env(0.018, atk=0.0005, tau=0.005)), 350.0, 2100.0)
    at(buf, w_thump, 0.148, 0.95)
    at(buf, n_thump, 0.148, 0.72)

    return gba_master(buf, peak_db=-6.6, zoh_sr=13379, bits=8)


def gen_nav_press() -> np.ndarray:
    # Gentler, tactile 25ms Wave-channel thumb-tick around 1200-1500Hz centroid
    dur = 0.025
    e = exp_env(dur, atk=0.0015, tau=0.0085, steps=16)
    w = _fade_tail(wave4(sweep(540.0, 360.0, dur), dur, shape="tri", env=e), 2.5)
    return gba_master(w, peak_db=-9.5, zoh_sr=16384, bits=8)


def gen_pot_close() -> np.ndarray:
    # Boosted ~-18.5dB RMS: tight descending step + crisp Wave lid-seat thump + 4ms 7-bit LFSR seal click
    buf = np.zeros(int(round(0.22 * SR)), dtype=np.float32)

    p_close = pulse_seq(["D6", "G5"], step_sec=0.030, duty=0.25, decay=1.15)
    w_glide = _fade_tail(wave4(pitch_table(["D5", "G4"], tick_hz=33.3), 0.060, shape="hollow", env=exp_env(0.060, atk=0.002, hold=0.035, tau=0.02, steps=16)), 2.5)

    # Crisp Wave lid-seat thump + 4ms 7-bit LFSR seal click at 0.065s
    shut_w = _fade_tail(wave4(sweep(note_to_hz("D4"), note_to_hz("G3"), 0.068), 0.068, shape="pluck", env=exp_env(0.068, atk=0.001, hold=0.024, tau=0.022, steps=16)), 4.0)
    shut_n = bp_filter(lfsr_noise(11500.0, 0.0045, width7=True, env=exp_env(0.0045, atk=0.0004, tau=0.0018)), 1000.0, 4800.0)

    at(buf, p_close, 0.0, 0.85)
    at(buf, w_glide, 0.0, 0.65)
    at(buf, shut_w, 0.065, 1.00)
    at(buf, shut_n, 0.065, 0.65)

    return gba_master(buf, peak_db=-5.5, zoh_sr=13379, bits=8)


def gen_pot_open() -> np.ndarray:
    # Tamed RMS ~-19.0dB: sharper cork/lid pop into cleaner 2-step upward shimmer
    buf = np.zeros(int(round(0.22 * SR)), dtype=np.float32)

    n_pop = bp_filter(lfsr_noise(sweep(13000.0, 7000.0, 0.012), 0.012, width7=True, env=exp_env(0.012, atk=0.0004, tau=0.004)), 1100.0, 5000.0)
    w_pop = _fade_tail(wave4(sweep(note_to_hz("C4"), note_to_hz("G4"), 0.026), 0.026, shape="pluck", env=exp_env(0.026, atk=0.001, tau=0.009, steps=16)), 2.0)
    at(buf, n_pop, 0.0, 0.62)
    at(buf, w_pop, 0.0, 0.72)

    # Cleaner 2-step upward shimmer
    p_open = pulse_seq(["G5", "D6"], step_sec=0.044, duty=0.25, decay=0.90)
    p_shim = pulse_seq(["B5", "G6"], step_sec=0.044, duty=0.125, decay=0.85) * 0.45
    at(buf, p_open, 0.024, 0.92)
    at(buf, p_shim, 0.028, 1.0)

    return gba_master(buf, peak_db=-5.6, zoh_sr=13379, bits=8)


def gen_ui_cancel() -> np.ndarray:
    # Decisive, gruffer 25% pulse downward minor-third + minor-second edge with quick 6ms damped tail
    buf = np.zeros(int(round(0.18 * SR)), dtype=np.float32)
    e1 = exp_env(0.046, atk=0.0015, hold=0.020, tau=0.018, steps=16)
    e2 = exp_env(0.095, atk=0.0015, hold=0.042, tau=0.025, steps=16)

    # F4 -> D4 (25% pulse) + subtle E4 minor-second gruff edge on first note
    p1 = _fade_tail(pulse(note_to_hz("F4"), 0.046, duty=0.25, env=e1), 3.0)
    p1_edge = _fade_tail(pulse(note_to_hz("E4"), 0.022, duty=0.125, env=exp_env(0.022, atk=0.001, tau=0.008)), 2.0) * 0.35
    p2 = _fade_tail(pulse(note_to_hz("D4"), 0.095, duty=0.25, env=e2), 6.0)

    w1 = _fade_tail(wave4(note_to_hz("F3"), 0.046, shape="saw", env=e1 * 0.52), 3.0)
    w2 = _fade_tail(wave4(note_to_hz("D3"), 0.095, shape="saw", env=e2 * 0.58), 6.0)

    at(buf, p1, 0.0, 0.92)
    at(buf, p1_edge, 0.0, 1.0)
    at(buf, w1, 0.0, 1.0)
    at(buf, p2, 0.042, 0.98)
    at(buf, w2, 0.042, 1.0)
    return gba_master(buf, peak_db=-5.2, zoh_sr=16384, bits=8)


def gen_ui_click() -> np.ndarray:
    # Crisp 12.5% pulse + 3ms 7-bit LFSR micro-click transient around 2.8kHz centroid
    buf = np.zeros(int(round(0.040 * SR)), dtype=np.float32)
    n_clk = bp_filter(
        lfsr_noise(16500.0, 0.0035, width7=True, env=exp_env(0.0035, atk=0.0003, tau=0.0014)),
        2200.0,
        4200.0,
    )
    p = pulse_seq(["G5", "D6"], step_sec=0.014, duty=0.125, decay=0.72, slide=False)
    at(buf, n_clk, 0.0, 0.72)
    at(buf, p, 0.002, 0.95)
    return gba_master(buf, peak_db=-6.2, zoh_sr=16384, bits=8)


def gen_ui_close() -> np.ndarray:
    # ~-19.5dB RMS: snappy 2-note descending menu-close + subtle 4ms Wave end-thump for closure weight
    buf = np.zeros(int(round(0.16 * SR)), dtype=np.float32)
    p = pulse_seq(["D6", "A5", "D5"], step_sec=0.034, duty=0.25, decay=0.80, slide=False)
    n_dur = 0.105
    n = bp_filter(
        lfsr_noise(sweep(13000.0, 3500.0, n_dur), n_dur, width7=False, env=exp_env(n_dur, atk=0.004, tau=0.036)),
        850.0,
        4400.0,
    ) * 0.30
    w_end = _fade_tail(wave4(sweep(note_to_hz("D4"), note_to_hz("G3"), 0.018), 0.018, shape="tri", env=exp_env(0.018, atk=0.001, tau=0.006, steps=16)), 2.0)

    at(buf, p, 0.0, 0.95)
    at(buf, n, 0.0, 1.0)
    at(buf, w_end, 0.098, 0.70)
    return gba_master(buf, peak_db=-6.4, zoh_sr=16384, bits=8)


def gen_ui_confirm() -> np.ndarray:
    # Authoritative confirm weight (~-19.5dB RMS): 50%-duty sub-octave + Wave reinforcement on 2nd note
    buf = np.zeros(int(round(0.27 * SR)), dtype=np.float32)
    e1 = exp_env(0.060, atk=0.0015, hold=0.018, tau=0.030, steps=16)
    e2 = exp_env(0.175, atk=0.0015, hold=0.042, tau=0.068, steps=16)

    p1_a = _fade_tail(pulse(note_to_hz("E5"), 0.060, duty=0.25, env=e1), 3.0)
    p1_b = _fade_tail(pulse(note_to_hz("E6"), 0.175, duty=0.25, env=e2), 6.0)

    p2_a = _fade_tail(pulse(note_to_hz("B4"), 0.060, duty=0.125, env=e1 * 0.45), 3.0)
    p2_b = _fade_tail(pulse(note_to_hz("B5"), 0.175, duty=0.125, env=e2 * 0.45), 6.0)

    # 50%-duty sub-octave + Wave organ/bell reinforcement on second note
    p_sub = _fade_tail(pulse(note_to_hz("E5"), 0.175, duty=0.50, env=e2 * 0.65), 6.0)
    w_b = _fade_tail(wave4(note_to_hz("E5"), 0.175, shape="organ", env=e2 * 0.55), 6.0)

    at(buf, p1_a, 0.0, 0.88)
    at(buf, p2_a, 0.0, 1.0)
    at(buf, p1_b, 0.054, 0.92)
    at(buf, p2_b, 0.054, 1.0)
    at(buf, p_sub, 0.054, 1.0)
    at(buf, w_b, 0.054, 1.0)
    return gba_master(buf, peak_db=-4.2, zoh_sr=16384, bits=8)


def gen_ui_error() -> np.ndarray:
    # Iconic GBA denied punch: 2nd pulse dropped 2 semitones, tighter gap (~10ms tighter), brief 7-bit LFSR rasp on onset
    buf = np.zeros(int(round(0.25 * SR)), dtype=np.float32)

    def _buzz(root_note: str, edge_note: str, dur: float) -> np.ndarray:
        e = exp_env(dur, atk=0.0015, hold=dur * 0.58, tau=0.022, steps=16)
        p1 = pulse(note_to_hz(root_note), dur, duty=0.125, env=e)
        p2 = pulse(note_to_hz(edge_note), dur, duty=0.25, env=e * 0.72)
        w = wave4(note_to_hz(root_note), dur, shape="saw", env=e * 0.58)
        n_rasp = bp_filter(lfsr_noise(3600.0, 0.020, width7=True, env=exp_env(0.020, atk=0.0005, tau=0.007)), 400.0, 3400.0) * 0.52
        out = mix(p1, p2, w)
        at(out, n_rasp, 0.0, 1.0)
        return _fade_tail(out, 4.0)

    at(buf, _buzz("Bb2", "B2", 0.084), 0.000, 0.95)
    at(buf, _buzz("Ab2", "A2", 0.108), 0.104, 1.00)  # 20ms gap (down from 32ms) and -2 semitones
    return gba_master(buf, peak_db=-5.0, zoh_sr=13379, bits=8)


def gen_ui_hover() -> np.ndarray:
    # ~25ms ultra-light 4-bit Wave/Triangle air-pip + soft 15-bit LFSR brush tick with 2ms softened onset
    dur = 0.025
    e = exp_env(dur, atk=0.0025, tau=0.0085, steps=16)
    w = _fade_tail(wave4(sweep(note_to_hz("C6"), note_to_hz("D6"), dur), dur, shape="tri", env=e), 3.0)
    n_air = bp_filter(lfsr_noise(9500.0, dur, width7=False, env=e), 1400.0, 4200.0) * 0.30
    return gba_master(mix(w, n_air), peak_db=-10.8, zoh_sr=16384, bits=8)


def gen_ui_open() -> np.ndarray:
    # ~-19.0dB RMS: bright rising menu-open + polished 1st-note 12.5% pulse shimmer
    buf = np.zeros(int(round(0.17 * SR)), dtype=np.float32)
    p = pulse_seq(["D5", "A5", "D6"], step_sec=0.038, duty=0.25, decay=0.82, slide=False)
    p_shim1 = _fade_tail(pulse(note_to_hz("A5"), 0.038, duty=0.125, env=exp_env(0.038, atk=0.001, tau=0.020, steps=16)), 2.5) * 0.55
    n_dur = 0.115
    n = bp_filter(
        lfsr_noise(sweep(4500.0, 14500.0, n_dur), n_dur, width7=False, env=exp_env(n_dur, atk=0.008, tau=0.038)),
        950.0,
        4600.0,
    ) * 0.30
    at(buf, p, 0.0, 0.95)
    at(buf, p_shim1, 0.0, 1.0)
    at(buf, n, 0.0, 1.0)
    return gba_master(buf, peak_db=-4.6, zoh_sr=16384, bits=8)


def gen_ui_tab() -> np.ndarray:
    # Short 8ms 15-bit LFSR page/card-flick transient prepended before rising pip
    buf = np.zeros(int(round(0.105 * SR)), dtype=np.float32)
    n_flick = bp_filter(
        lfsr_noise(sweep(9500.0, 16500.0, 0.010), 0.010, width7=False, env=exp_env(0.010, atk=0.0005, tau=0.0035)),
        1500.0,
        5200.0,
    )
    p = pulse_seq(["F5", "C6"], step_sec=0.028, duty=0.125, decay=0.88, slide=False)
    w = wave4(note_to_hz("F4"), 0.056, shape="tri", env=exp_env(0.056, atk=0.001, tau=0.018)) * 0.40
    at(buf, n_flick, 0.0, 0.88)
    at(buf, p, 0.009, 0.92)
    at(buf, w, 0.009, 1.0)
    return gba_master(buf, peak_db=-5.8, zoh_sr=16384, bits=8)


def gen_wire() -> np.ndarray:
    # Electric-arcade plug-in snap + fast 12ms Wave pluck thump (220Hz->440Hz) for wire-tether weight
    buf = np.zeros(int(round(0.19 * SR)), dtype=np.float32)

    # Tactile 14ms Wave-channel pluck thump (220Hz -> 440Hz)
    w_thump = _fade_tail(wave4(sweep(220.0, 440.0, 0.016), 0.016, shape="pluck", env=exp_env(0.016, atk=0.0008, tau=0.006, steps=16)), 2.0)

    n_dur = 0.030
    n = bp_filter(
        lfsr_noise(sweep(18500.0, 7200.0, n_dur), n_dur, width7=True, env=exp_env(n_dur, atk=0.0005, tau=0.008)),
        1200.0,
        5800.0,
    )
    p_chirp = pulse_seq(["A5", "C#6", "E6"], step_sec=0.024, duty=0.125, decay=1.05, slide=False)
    p_sub = pulse_seq(["A4", "E5", "A5"], step_sec=0.024, duty=0.25, decay=0.95, slide=False) * 0.55

    e_lock = exp_env(0.068, atk=0.001, tau=0.022, steps=16)
    p_lock = _fade_tail(pulse(note_to_hz("A6"), 0.068, duty=0.25, env=e_lock), 4.0) * 0.62

    at(buf, w_thump, 0.0, 0.95)
    at(buf, n, 0.0, 0.68)
    at(buf, p_chirp, 0.015, 0.92)
    at(buf, p_sub, 0.015, 1.0)
    at(buf, p_lock, 0.086, 1.0)
    return gba_master(buf, peak_db=-4.5, zoh_sr=13379, bits=8)


GENERATORS = {
    "coin_few_1": gen_coin_few_1,
    "coin_few_2": gen_coin_few_2,
    "coin_pour_1": gen_coin_pour_1,
    "coin_pour_2": gen_coin_pour_2,
    "coin_pour_3": gen_coin_pour_3,
    "count_tick": gen_count_tick,
    "decide": gen_decide,
    "dice_1": gen_dice_1,
    "dice_2": gen_dice_2,
    "dice_3": gen_dice_3,
    "gui_in": gen_gui_in,
    "gui_out": gen_gui_out,
    "nav_press": gen_nav_press,
    "pot_close": gen_pot_close,
    "pot_open": gen_pot_open,
    "ui_cancel": gen_ui_cancel,
    "ui_click": gen_ui_click,
    "ui_close": gen_ui_close,
    "ui_confirm": gen_ui_confirm,
    "ui_error": gen_ui_error,
    "ui_hover": gen_ui_hover,
    "ui_open": gen_ui_open,
    "ui_tab": gen_ui_tab,
    "wire": gen_wire,
}


def main() -> None:
    os.makedirs(TAKE_DIR, exist_ok=True)
    for name in CLIP_NAMES:
        audio = GENERATORS[name]()
        chk = audio_check(audio, sr=SR)
        if not chk.get("ok"):
            raise RuntimeError(f"audio_check failed for {name}: {chk}")
        out_path = os.path.join(TAKE_DIR, f"{name}.wav")
        save_wav(out_path, audio, sr=SR)
        cent = _spectral_centroid(audio, sr=SR)
        print(
            f"  {name:14s} dur={chk['dur']:6.3f}s  peak={chk['peak_db']:6.2f} dB  "
            f"rms={chk['rms_db']:6.2f} dB  cent={cent:6.0f} Hz"
        )

    reel = build_audition_reel(
        clip_dir=TAKE_DIR,
        clip_names=CLIP_NAMES,
        out_reel_wav=REEL_WAV,
        out_manifest_txt=REEL_TXT,
        gap_sec=0.35,
        sr=SR,
    )
    print(f"\nGenerated {reel['clip_count']} clips; reel={reel['reel_wav']} ({reel['total_dur']}s)")
    print(f"Manifest={reel['manifest_txt']}")


if __name__ == "__main__":
    main()
