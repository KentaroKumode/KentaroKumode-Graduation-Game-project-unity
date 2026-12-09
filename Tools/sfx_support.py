"""援護軸 専用効果音 5 種を Tools/sfx_chip.py 流儀で生成する (純 NumPy / SR=32768 / 8bit 量子化)。

採用構成 (2026-12-10 確定 / 案1):
  - 光の矢・発射 / 着弾: 既存の slash_swing / hit_slash を流用 (本スクリプトでは上書きしない)
  - sup_reload_click  : 装填・バトン獲得 (極短スナップ「キチッ」 / 無音程 LFSR 2 打点 + 広帯域インパルス)
  - sup_cannon_launch : 重砲・打ち上げ (乾いた大砲「バゴンッ！」 / 硬い先頭破裂 + 低三角波 + 短い LFSR 上昇尾)
  - sup_cannon_boom   : 重砲・着弾爆発 (一撃大爆発「ボゴォォン！」 / crit_axe 直系の開放 4 声爆圧 + 瓦礫)
  - sup_ap_hit        : 徹甲弾・着弾 (鉄塊貫通「ガッ・ズン＋ザラッ」 / 1-2F 短周期穿孔 + 短衝撃 + 乾いた土煙)
  - sup_fire_pillar   : 焼夷・火柱 (猛火ナパーム「ボワッ→ゴォボボ＋バチバチ」 / 2 層乱流 LFSR 炎 + 広帯域クラックル)

使い方:
  python Tools/sfx_support.py
  python Tools/sfx_support.py --out "path/to/Assets/Resources/Game2D/Sfx"
  (sfx_gba.py → sfx_chip.py → sfx_analog.py → sfx_support.py → sfx_real_apply.py の順で実行)
"""

import argparse
import os
import wave
import numpy as np

SR = 32768
FR = 60.0
OS = 8
MULTIBIT = True
SMOOTH = True
NOISE_HZ = [
    447443, 223721, 111860, 55930, 27965, 18643, 13982, 11186,
    8860, 7046, 4710, 3523, 2348, 1761, 880, 440,
]


def _lfsr(short: bool) -> np.ndarray:
    r = 1
    out = np.empty(32767 if not short else 4096, dtype=np.int8)
    for i in range(len(out)):
        fb = (r & 1) ^ ((r >> (6 if short else 1)) & 1)
        r = (r >> 1) | (fb << 14)
        out[i] = 1 if (r & 1) == 0 else -1
    return out


LONG = _lfsr(False)
SHORT = np.tile(_lfsr(True)[100:193], 40)


def _make_decim_fir(os_factor: int = 8, taps: int = 129, beta: float = 5.5) -> np.ndarray:
    n = np.arange(taps, dtype=np.float64) - (taps - 1) / 2.0
    fc = 0.45 / os_factor
    h = 2.0 * fc * np.sinc(2.0 * fc * n)
    h *= np.kaiser(taps, beta)
    h /= np.sum(h)
    return h


_FIR8 = _make_decim_fir(OS)


def _decimate8(x: np.ndarray) -> np.ndarray:
    n = len(x)
    m = len(_FIR8)
    nfft = 1 << int(np.ceil(np.log2(n + m)))
    y = np.fft.irfft(np.fft.rfft(x, nfft) * np.fft.rfft(_FIR8, nfft), nfft)
    start = m // 2
    return y[start:start + n:OS]


_BUTTER_IR_CACHE = {}


def _biquad_impulse(b0, b1, b2, a1, a2, length=1536):
    h = np.zeros(length, dtype=np.float64)
    z1 = 0.0
    z2 = 0.0
    for i in range(length):
        xi = 1.0 if i == 0 else 0.0
        yi = b0 * xi + z1
        z1 = b1 * xi - a1 * yi + z2
        z2 = b2 * xi - a2 * yi
        h[i] = yi
    return h


def _butter_ir(order: int, fc: float, btype: str, sr: int = SR, length: int = 1536) -> np.ndarray:
    fc = float(np.clip(fc, 25.0, sr * 0.47))
    key = (order, round(fc, 1), btype, sr, length)
    if key in _BUTTER_IR_CACHE:
        return _BUTTER_IR_CACHE[key]
    assert order % 2 == 0
    K = np.tan(np.pi * fc / sr)
    K2 = K * K
    ir = np.zeros(length, dtype=np.float64)
    ir[0] = 1.0
    for k in range(order // 2):
        q_inv = 2.0 * np.sin(np.pi * (2 * k + 1) / (2.0 * order))
        norm = 1.0 / (1.0 + q_inv * K + K2)
        if btype == "low":
            b0 = K2 * norm
            b1 = 2.0 * b0
            b2 = b0
        elif btype == "high":
            b0 = norm
            b1 = -2.0 * norm
            b2 = norm
        else:
            raise ValueError(btype)
        a1 = 2.0 * (K2 - 1.0) * norm
        a2 = (1.0 - q_inv * K + K2) * norm
        sec_ir = _biquad_impulse(b0, b1, b2, a1, a2, length)
        nfft = 1 << int(np.ceil(np.log2(length * 2)))
        ir = np.fft.irfft(np.fft.rfft(ir, nfft) * np.fft.rfft(sec_ir, nfft), nfft)[:length]
    _BUTTER_IR_CACHE[key] = ir
    return ir


def butter_filter(x: np.ndarray, order: int, fc: float, btype: str, sr: int = SR) -> np.ndarray:
    n = len(x)
    if n == 0:
        return x
    ir = _butter_ir(order, fc, btype, sr)
    nfft = 1 << int(np.ceil(np.log2(n + len(ir))))
    y = np.fft.irfft(np.fft.rfft(x.astype(np.float64), nfft) * np.fft.rfft(ir, nfft), nfft)
    return y[:n]


def butter_band(x: np.ndarray, f_lo: float, f_hi: float, order: int = 2, sr: int = SR) -> np.ndarray:
    y = butter_filter(x, order, max(30.0, f_lo), "high", sr)
    if f_hi is not None and f_hi < sr * 0.46:
        y = butter_filter(y, order, f_hi, "low", sr)
    return y


def add_tail(x: np.ndarray, sr: int = SR, wet: float = 0.14, seed: int = 1,
             min_tail: float = 0.07, max_tail: float = 0.20, k: float = 0.20) -> np.ndarray:
    dur = len(x) / sr
    tail = float(np.clip(min_tail + k * dur, min_tail, max_tail))
    n_ir = max(32, int(tail * sr))
    t = np.arange(n_ir, dtype=np.float64) / sr
    rng = np.random.default_rng(seed)
    ir = rng.standard_normal(n_ir) * np.exp(-t / (tail / 4.6))
    ir = butter_filter(ir, 2, 5200.0, "low", sr)
    ir /= np.sqrt(np.sum(ir ** 2)) + 1e-9
    m = min(len(x), int(0.04 * sr))
    if m < 8:
        return x.copy()
    tail_pk = float(np.max(np.abs(x[-m:])))
    if tail_pk < 1e-5:
        return x.copy()
    src = x[-m:].astype(np.float64) * np.hanning(2 * m)[:m]
    n_conv = m + n_ir - 1
    nfft = 1 << int(np.ceil(np.log2(n_conv)))
    rev = np.fft.irfft(np.fft.rfft(src, nfft) * np.fft.rfft(ir, nfft), nfft)[:n_conv]
    rev_pk = float(np.max(np.abs(rev))) + 1e-9
    rev *= wet * tail_pk / rev_pk
    out = np.zeros(len(x) - m + len(rev), dtype=np.float64)
    out[:len(x)] += x
    out[len(x) - m:] += rev
    return out


def frames_to_samples(arr, step: bool = False, sr: int = None, fr: float = FR) -> np.ndarray:
    sr = sr or SR
    a = np.asarray(arr, dtype=np.float64)
    n = max(1, int(round(len(a) * sr / fr)))
    if SMOOTH and not step and len(a) > 1:
        return np.interp(np.arange(n) * fr / sr - 0.5, np.arange(len(a)), a)
    idx = np.minimum((np.arange(n) * fr / sr).astype(np.int64), len(a) - 1)
    return a[idx]


def noise(period_idx, vol, short=False, phase: int = 0, fr: float = FR) -> np.ndarray:
    n = max(len(period_idx), len(vol))
    pi = [int(np.clip(round(p), 0, 15)) for p in period_idx]
    pi = pi + [pi[-1]] * (n - len(pi))
    vv = list(vol) + [0.0] * (n - len(vol))
    if hasattr(short, "__len__"):
        sh_arr = [1 if s else 0 for s in short] + [0] * (n - len(short))
        sh_arr = sh_arr[:n]
    else:
        sh_arr = [1 if short else 0] * n
    sh_ = SR * OS
    rate = frames_to_samples([NOISE_HZ[i] for i in pi], step=True, sr=sh_, fr=fr)
    v = frames_to_samples(vv, sr=sh_, fr=fr) / 15.0
    sh = frames_to_samples(sh_arr, step=True, sr=sh_, fr=fr)
    pos = np.cumsum(rate / sh_) + phase
    il = pos.astype(np.int64) % len(LONG)
    is_ = pos.astype(np.int64) % len(SHORT)
    base = np.where(sh > 0.5, SHORT[is_], LONG[il]).astype(np.float64)
    if MULTIBIT:
        b2 = np.where(sh > 0.5, SHORT[(is_ + 31) % len(SHORT)], LONG[(il + 7919) % len(LONG)])
        b3 = np.where(sh > 0.5, SHORT[(is_ + 61) % len(SHORT)], LONG[(il + 16001) % len(LONG)])
        base = (base + 0.5 * b2 + 0.25 * b3) / 1.75
    return _decimate8(base * v)


def tri(freq, on, fr: float = FR) -> np.ndarray:
    n = max(len(freq), len(on))
    ff = list(freq) + [freq[-1]] * (n - len(freq))
    oo = list(on) + [0.0] * (n - len(on))
    f = frames_to_samples(ff, sr=SR, fr=fr)
    g = frames_to_samples(oo, sr=SR, fr=fr)
    ph = np.cumsum(f / SR) % 1.0
    step = np.floor(np.abs(ph * 2.0 - 1.0) * 16.0) / 15.0 * 2.0 - 1.0
    return step * g


def ramp(a: float, b: float, n: int) -> list:
    return list(np.linspace(a, b, n))


def ms_n(ms: float) -> int:
    return max(1, int(round(ms * SR / 1000.0)))


def mix(*chs) -> np.ndarray:
    chs = [c for c in chs if c is not None and len(c) > 0]
    if not chs:
        return np.zeros(ms_n(80.0), dtype=np.float64)
    n = max(len(c) for c in chs)
    out = np.zeros(n, dtype=np.float64)
    for c in chs:
        out[:len(c)] += c
    return out


def shift_ms(x: np.ndarray, delay_ms: float) -> np.ndarray:
    pad = max(0, int(round(delay_ms * SR / 1000.0)))
    if pad == 0:
        return x
    return np.concatenate([np.zeros(pad, dtype=np.float64), x])


def rubble_chip(frames: int = 24, count: int = 7, level: float = 1.0, seed: int = 3,
                start: int = 2, f_lo: float = 1000.0, f_hi: float = 4200.0,
                tau_lo: float = 0.006, tau_hi: float = 0.014, min_gap_f: int = 2) -> np.ndarray:
    rng = np.random.default_rng(seed)
    n = int((frames + 8) * SR / FR) + SR // 6
    out = np.zeros(n, dtype=np.float64)
    times = []
    tries = 0
    while len(times) < count and tries < 500:
        tries += 1
        t = start + int(frames * (rng.random() ** 1.55))
        if all(abs(t - u) >= min_gap_f for u in times):
            times.append(t)
    for t in times:
        lev = level * (1.0 - 0.62 * (t - start) / max(1, frames)) * float(rng.uniform(0.60, 1.0))
        L = int(0.042 * SR)
        tt = np.arange(L, dtype=np.float64) / SR
        fc = float(rng.uniform(f_lo, f_hi))
        w = butter_band(rng.standard_normal(L), fc * 0.68, min(SR * 0.45, fc * 1.48), order=2, sr=SR)
        tick = w * np.exp(-tt / float(rng.uniform(tau_lo, tau_hi)))
        tick /= float(np.max(np.abs(tick))) + 1e-9
        i = int(t * SR / FR)
        m = min(L, n - i)
        if m > 0:
            out[i:i + m] += tick[:m] * lev * 0.55
        if rng.random() < 0.25:
            j = i + int((2 + int(rng.integers(0, 2))) * SR / FR)
            m2 = min(L, n - j)
            if m2 > 0:
                out[j:j + m2] += tick[:m2] * lev * 0.28
    nz = np.where(np.abs(out) > 1e-4)[0]
    return out[:nz[-1] + ms_n(12.0)] if len(nz) else np.zeros(ms_n(40.0), dtype=np.float64)


def finish_chip(
    x: np.ndarray,
    peak_db: float = -5.5,
    hp: float = 110.0,
    lp: float = None,
    tail: float = 0.14,
    tail_seed: int = 1,
    min_tail: float = 0.07,
    max_tail: float = 0.18,
    max_trim_tail_ms: float = 8.0,
) -> np.ndarray:
    x = x.astype(np.float64)
    pk_raw = float(np.max(np.abs(x))) + 1e-12
    nz = np.where(np.abs(x) >= pk_raw * 0.004)[0]
    if len(nz):
        end_idx = min(len(x), int(nz[-1]) + ms_n(max_trim_tail_ms))
        x = x[:end_idx].copy()

    x = butter_filter(x, 2, hp, "high", SR)
    if lp is not None:
        x = butter_filter(x, 6, lp, "low", SR)

    na = min(len(x) // 8, ms_n(0.5))
    if na > 1:
        x[:na] *= np.linspace(0.4, 1.0, na)

    pk = float(np.max(np.abs(x))) + 1e-9
    x = x / pk * (10.0 ** (peak_db / 20.0))

    if tail and tail > 0.0:
        x = add_tail(x, SR, wet=tail, seed=tail_seed, min_tail=min_tail, max_tail=max_tail, k=0.18)

    a = np.abs(x)
    x = np.where(a > 0.7, np.sign(x) * (0.7 + 0.28 * np.tanh((a - 0.7) / 0.28)), x)

    nf = min(len(x) // 3, int(0.010 * SR))
    if nf > 2:
        x[-nf:] *= np.linspace(1.0, 0.0, nf)

    x = np.round(x * 127.0) / 127.0
    return x.astype(np.float32)


def _multi_lfsr(pi: list, vol: list, voices: int = 3, seed_ph: int = 0,
                low_voice: float = 0.0, short=False, fr: float = FR,
                pi_offsets=(0, 0, -1, 1)) -> np.ndarray:
    phases = [0, 977, 4001, 9001, 15217]
    gains = [1.0, 0.88, 0.78, 0.68, 0.58]
    chs = []
    for k in range(voices):
        d = pi_offsets[k % len(pi_offsets)]
        p_k = [int(np.clip(p + d, 1, 15)) for p in pi]
        v_k = [v * gains[k] for v in vol]
        sh_k = short if k == 0 else False
        chs.append(noise(p_k, v_k, short=sh_k, phase=phases[k % len(phases)] + seed_ph, fr=fr) * 0.62)
    if low_voice > 0.0:
        p_lo = [min(15, p + 2) for p in pi]
        chs.append(noise(p_lo, vol, phase=seed_ph + 12345, fr=fr) * low_voice)
    return mix(*chs)


def _chaotic_mod(n: int, cutoff_hz: float, seed: int, sharpness: float = 1.6, floor: float = 0.08) -> np.ndarray:
    rng = np.random.default_rng(seed)
    raw = rng.standard_normal(n)
    nfft = 1 << int(np.ceil(np.log2(max(64, n * 2))))
    X = np.fft.rfft(raw, n=nfft)
    f = np.fft.rfftfreq(nfft, 1.0 / SR)
    H = np.exp(-0.5 * (f / max(2.0, cutoff_hz)) ** 2)
    lf = np.fft.irfft(X * H, n=nfft)[:n]
    lf /= float(np.std(lf)) + 1e-9
    return np.clip(0.54 + 0.46 * np.tanh(lf * 1.05), floor, 1.0) ** sharpness


def _wideband_click_impulse(dur_ms: float, f_lo: float, f_hi: float, tau_ms: float, seed: int) -> np.ndarray:
    n = max(12, ms_n(dur_ms))
    t_ms = np.arange(n, dtype=np.float64) / SR * 1000.0
    rng = np.random.default_rng(seed)
    w = rng.standard_normal(n)
    w[0] += 1.9
    w[1] -= 1.4
    if n > 2:
        w[2] += 0.7
    w = butter_band(w, f_lo, f_hi, order=2, sr=SR)
    y = w * np.exp(-t_ms / max(0.45, tau_ms))
    y = np.tanh(y * 1.45)
    y /= float(np.max(np.abs(y))) + 1e-9
    return y


def _boom_mass(frames: int, start_pi=(3, 4), mid_pi=10, bright_peak=8, seed_ph: int = 0,
               voices: int = 4, low_voice: float = 0.95) -> np.ndarray:
    pi = list(start_pi)
    rem = max(1, frames - len(pi))
    for i in range(rem):
        u = i / max(1, rem - 1)
        if u < 0.45:
            p = int(round(mid_pi + (bright_peak - mid_pi) * (u / 0.45)))
        else:
            p = int(round(bright_peak + (14 - bright_peak) * ((u - 0.45) / 0.55)))
        pi.append(int(np.clip(p, 2, 15)))
    pi = pi[:frames]
    vol = [15.0, 14.5] + [13.8 * (1.0 - 0.68 * (i / max(1, rem - 1))) ** 1.15 for i in range(rem)]
    vol = vol[:frames]
    vol[-1] = 0.0
    if frames >= 3:
        vol[-2] *= 0.45
    return _multi_lfsr(pi, vol, voices=voices, seed_ph=seed_ph, low_voice=low_voice, pi_offsets=(0, 0, 1, -1))


def _fire_crackles_open(dur_ms: float, n_clusters: int, seed: int, start_ms: float = 16.0,
                        f_lo: float = 1800.0, f_hi: float = 11500.0, gain: float = 1.0) -> np.ndarray:
    n = ms_n(dur_ms)
    out = np.zeros(n, dtype=np.float64)
    rng = np.random.default_rng(seed)
    span = max(35.0, dur_ms - start_ms - 25.0)
    events = []
    for _ in range(n_clusters):
        t0 = start_ms + span * (rng.random() ** 1.15)
        k_burst = int(rng.integers(2, 5))
        t_cur = t0
        for _ in range(k_burst):
            if t_cur < dur_ms - 14.0:
                decay_pos = 1.0 - 0.52 * (t_cur - start_ms) / max(1.0, span)
                events.append((t_cur, float(rng.uniform(0.42, 1.0)) * decay_pos))
            t_cur += float(rng.uniform(4.5, 19.0))

    for idx, (t_ms, amp) in enumerate(events):
        lo = float(rng.uniform(f_lo, f_lo * 2.1))
        hi = min(SR * 0.45, float(rng.uniform(max(lo * 2.1, 5200.0), f_hi)))
        tau = float(rng.uniform(0.65, 2.1))
        pop = _wideband_click_impulse(max(5.0, tau * 5.0), lo, hi, tau_ms=tau, seed=seed * 97 + idx)
        if idx % 3 == 0:
            p_snap = int(rng.integers(2, 6))
            lf = noise([p_snap, p_snap + 3], [14, 0], phase=seed * 31 + idx * 17, fr=260.0)
            pop = mix(pop * 0.85, lf * 0.55)
            pop /= float(np.max(np.abs(pop))) + 1e-9
        i0 = ms_n(t_ms)
        m = min(len(pop), n - i0)
        if m > 0:
            out[i0:i0 + m] += pop[:m] * amp * gain
    return out


def _dry_mech_tick(pi: list, vol: list, short, fr: float, phase: int,
                   imp_f_lo: float, imp_f_hi: float, imp_tau_ms: float,
                   imp_gain: float = 0.72, lfsr_gain: float = 1.0, lf_hp: float = 420.0) -> np.ndarray:
    lf = noise(pi, vol, short=short, phase=phase, fr=fr)
    lf = butter_filter(lf, 2, lf_hp, "high", SR)
    imp = _wideband_click_impulse(max(6.0, imp_tau_ms * 5.0), imp_f_lo, imp_f_hi, tau_ms=imp_tau_ms, seed=phase + 77)
    return mix(lf * lfsr_gain, imp * imp_gain)


# =============================================================================
# 採用 5 音レシピ
# =============================================================================

def make_sup_reload_click() -> np.ndarray:
    """装填・バトン獲得 (v3 Take C): 41ms 超ドライ機械ラッチ「キチッ」"""
    c1 = _dry_mech_tick(
        pi=[6, 9, 11], vol=[13, 6, 0], short=[False, False, False], fr=250.0, phase=787,
        imp_f_lo=980.0, imp_f_hi=8600.0, imp_tau_ms=1.2, imp_gain=0.64, lfsr_gain=0.86, lf_hp=420.0,
    )
    c2 = _dry_mech_tick(
        pi=[4, 7, 10, 12], vol=[15, 11, 5, 0], short=[False, False, False, False], fr=230.0, phase=809,
        imp_f_lo=1150.0, imp_f_hi=9800.0, imp_tau_ms=1.35, imp_gain=0.84, lfsr_gain=1.14, lf_hp=450.0,
    )
    raw = mix(c1, shift_ms(c2, 24.0))
    return finish_chip(raw, peak_db=-6.5, hp=430.0, lp=None, tail=0.0, max_trim_tail_ms=10.0)


def make_sup_cannon_launch() -> np.ndarray:
    """重砲・打ち上げ (v3 Take B): 乾いた大砲「バゴンッ！」＋短い上昇尾"""
    crack = _multi_lfsr(
        pi=[3, 5, 8, 10, 12, 13, 14],
        vol=[15, 14, 11, 7, 4, 2, 0],
        voices=3, seed_ph=223, low_voice=0.95,
        short=[True, False, False, False, False, False, False],
    )
    thud = tri(ramp(160, 76, 4), [1.0, 1.0, 0.65, 0.0]) * 0.68
    tail_up = _multi_lfsr(
        pi=[13, 11, 9, 8, 8, 10, 12, 14],
        vol=[4, 9, 12, 11, 9, 5, 2, 0],
        voices=3, seed_ph=709, pi_offsets=(0, -1, 0),
    ) * 0.60
    raw = mix(crack, thud, shift_ms(tail_up, 34.0))
    return finish_chip(raw, peak_db=-5.5, hp=102.0, lp=None, tail=0.13, tail_seed=12)


def make_sup_cannon_boom() -> np.ndarray:
    """重砲・着弾爆発 (v3 Take B): 一撃大爆発「ボゴォォン！」＋派手な瓦礫飛散"""
    flash = noise([3, 4, 5, 6, 7, 9], [15, 13, 11, 8, 5, 0], phase=17) * 0.75
    m1 = _boom_mass(21, start_pi=(4, 5), mid_pi=11, bright_peak=8, seed_ph=73, voices=4, low_voice=1.10) * 1.22
    t1 = tri(ramp(145, 58, 6), [1.0, 1.0, 1.0, 0.8, 0.4, 0.0]) * 0.84
    deb = rubble_chip(frames=23, count=9, level=0.86, seed=42, start=2, f_lo=950.0, f_hi=4500.0)
    raw = mix(flash, m1, t1, deb)
    return finish_chip(raw, peak_db=-4.2, hp=86.0, lp=None, tail=0.15, tail_seed=22)


def make_sup_ap_hit() -> np.ndarray:
    """徹甲弾・着弾 (v3 Take A): 爆発無しの鉄塊貫通「ガッ・ズン＋ザラッ」＋乾いた土煙粒"""
    pierce = noise([2, 3, 5, 8, 11], [15, 13, 8, 4, 0], short=[True, True, False, False, False], phase=89, fr=120.0) * 0.95
    imp_click = _wideband_click_impulse(8.0, 1400.0, 11000.0, tau_ms=1.8, seed=501) * 0.75
    slam = _multi_lfsr(
        pi=[4, 6, 9, 11, 13, 14],
        vol=[15, 13, 9, 6, 3, 0],
        voices=3, seed_ph=163, low_voice=0.70,
    ) * 0.92
    thud = tri(ramp(162, 74, 5), [1.0, 1.0, 0.7, 0.3, 0.0]) * 0.76
    dust = butter_filter(
        _multi_lfsr([7, 8, 9, 10, 12, 14], [10, 11, 9, 6, 3, 0], voices=2, seed_ph=611),
        2, 680.0, "high", SR,
    ) * 0.78
    gravel = rubble_chip(frames=12, count=7, level=1.22, seed=51, start=3, f_lo=1300.0, f_hi=4800.0, tau_lo=0.004, tau_hi=0.010)
    raw = mix(pierce, imp_click, slam, thud, shift_ms(dust, 36.0), gravel)
    return finish_chip(raw, peak_db=-5.2, hp=105.0, lp=None, tail=0.10, tail_seed=31, max_tail=0.12)


def make_sup_fire_pillar() -> np.ndarray:
    """焼夷・火柱 (v3 Take A): 猛火ナパーム「ボワッ→ゴォボボ＋バチバチ」"""
    dur_ms = 350.0
    seed = 61
    n = ms_n(dur_ms)
    u = np.linspace(0.0, 1.0, n)
    rng = np.random.default_rng(seed)

    ig = _multi_lfsr(
        [14, 11, 7, 5, 6, 8, 10, 12],
        [7, 13, 15, 14, 11, 8, 4, 0],
        voices=3, seed_ph=seed * 73, low_voice=0.75,
    ) * 1.05

    peak_u = min(0.22, 62.0 / dur_ms)
    env = np.where(
        u < peak_u,
        np.clip(u / max(0.02, peak_u), 0.0, 1.0) ** 0.75,
        np.exp(-((np.clip((u - peak_u) / max(0.05, 1.0 - peak_u), 0.0, 1.0) / 0.58) ** 1.65)),
    )
    nf = min(n // 4, ms_n(28.0))
    env[-nf:] *= np.linspace(1.0, 0.0, nf)

    n_fr = max(10, int(round(dur_ms * FR / 1000.0)))
    pi_lo = [int(rng.choice([11, 12, 12, 13, 13, 14])) for _ in range(n_fr)]
    vol_lo = [14.0] * (n_fr - 1) + [0.0]
    roar_raw = _multi_lfsr(pi_lo, vol_lo, voices=3, seed_ph=seed * 131, low_voice=0.65)[:n]
    if len(roar_raw) < n:
        roar_raw = np.pad(roar_raw, (0, n - len(roar_raw)))
    mod_lo = _chaotic_mod(n, 24.0, seed + 101, sharpness=1.55, floor=0.10) * (
        0.52 + 0.48 * _chaotic_mod(n, 11.0, seed + 107, sharpness=1.25, floor=0.15)
    )
    roar = roar_raw * mod_lo * env
    roar /= float(np.max(np.abs(roar))) + 1e-9

    pi_hi = [int(rng.choice([5, 6, 7, 7, 8, 9])) for _ in range(n_fr)]
    vol_hi = [14.0] * (n_fr - 1) + [0.0]
    flame_raw = _multi_lfsr(pi_hi, vol_hi, voices=2, seed_ph=seed * 257)[:n]
    if len(flame_raw) < n:
        flame_raw = np.pad(flame_raw, (0, n - len(flame_raw)))
    flame_raw = butter_filter(flame_raw, 2, 580.0, "high", SR)
    mod_hi = _chaotic_mod(n, 42.0, seed + 211, sharpness=2.30, floor=0.05)
    flame = flame_raw * mod_hi * (env ** 1.15)
    flame /= float(np.max(np.abs(flame))) + 1e-9

    crackles = _fire_crackles_open(dur_ms, n_clusters=10, seed=seed + 409, start_ms=14.0, gain=1.08)
    c_pk = float(np.max(np.abs(crackles))) + 1e-9
    crackles = np.tanh(crackles / c_pk * 1.85) * 0.96 * min(1.15, 1.08)

    raw = mix(ig, shift_ms(roar * (0.92 * 1.18), 10.0), shift_ms(flame * (0.82 * 1.12), 16.0), crackles)
    return finish_chip(raw, peak_db=-5.2, hp=95.0, lp=None, tail=0.14, tail_seed=41)


SOUNDS = {
    "sup_reload_click": make_sup_reload_click,
    "sup_cannon_launch": make_sup_cannon_launch,
    "sup_cannon_boom": make_sup_cannon_boom,
    "sup_ap_hit": make_sup_ap_hit,
    "sup_fire_pillar": make_sup_fire_pillar,
}


def write_wav_16bit(path: str, x: np.ndarray, sr: int = SR):
    pcm = np.clip(np.round(x * 32767.0), -32768, 32767).astype("<i2")
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def main():
    default_out = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Resources", "Game2D", "Sfx"))
    ap = argparse.ArgumentParser(description="Generate the 5 approved Support Axis SFX WAVs.")
    ap.add_argument("--out", default=default_out, help="Destination directory for sup_*.wav")
    args = ap.parse_args()
    os.makedirs(args.out, exist_ok=True)
    for name, fn in SOUNDS.items():
        sig = fn()
        out_path = os.path.join(args.out, f"{name}.wav")
        write_wav_16bit(out_path, sig, SR)
        print(f"wrote {name:18s} {len(sig)/SR*1000:5.1f}ms pk={float(np.max(np.abs(sig))):.3f} -> {out_path}")


if __name__ == "__main__":
    main()
