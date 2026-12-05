"""DICE BOUND 統一 GBA 風マスタリングバス (2026-12-04)。

ElevenLabs で生成した生の実物フォーリー素材 (Tools/sfx_real/gen_20261204/) を、
ゲーム全体の統一感ある「GBA 時代 RPG × 携帯機筐体」の 2 層音空間に整える。

  * Layer A (液晶の中: 戦闘・マップ・状態異常・天候):
    - 120Hz ハイパスで携帯機スピーカーの不要な低域濁りを除去
    - 800Hz–3.2kHz の中域プレゼンス強調 (+2.5〜3.5 dB) で FE / 黄金の太陽的な輪郭
    - 6.2kHz ローパス (天候ループ wx_* は 8kHz / 8bit / 3.6kHz ローパス + 0.5s ループフェード)
    - 22.05kHz サンプルレート + 8〜9bit PCM 量子化のわずかな粒子感 (過度のクリップなし)
    - 必要に応じ短い GBA 風矩形波 / 金属トランジェントを重ね、UI 信号音と打撃音を同居させる
  * Layer B (液晶の外・携帯機筐体: UI スイッチ・カセット蓋・ダイス・コイン):
    - 44.1kHz の生々しい近接マイク質感を保ちつつ、8.5kHz 以上をなだらかに丸めて液晶音と馴染ませる
    - 75Hz ハイパス + 軽微なソフトサチュレーション + sfx_tail による自然な残響統一
"""
import os
import numpy as np
import soundfile as sf
from scipy.signal import butter, sosfilt, resample_poly
from math import gcd
from sfx_tail import add_tail


def _resample(x, sr_in, sr_out):
    if sr_in == sr_out:
        return x.astype(np.float64)
    g = gcd(int(sr_in), int(sr_out))
    up, down = int(sr_out) // g, int(sr_in) // g
    return resample_poly(x.astype(np.float64), up, down)


def _butter_hp(x, sr, hz, order=2):
    if hz <= 0 or hz >= sr * 0.45:
        return x
    sos = butter(order, hz, btype='high', fs=sr, output='sos')
    return sosfilt(sos, x)


def _butter_lp(x, sr, hz, order=2):
    if hz <= 0 or hz >= sr * 0.48:
        return x
    sos = butter(order, hz, btype='low', fs=sr, output='sos')
    return sosfilt(sos, x)


def _peaking_eq(x, sr, f0, q, gain_db):
    """2次ピーキング EQ (RBJ Audio EQ Cookbook)。"""
    if abs(gain_db) < 1e-3 or f0 >= sr * 0.45:
        return x
    A = 10 ** (gain_db / 40.0)
    w0 = 2.0 * np.pi * f0 / sr
    alpha = np.sin(w0) / (2.0 * q)
    b0 = 1.0 + alpha * A
    b1 = -2.0 * np.cos(w0)
    b2 = 1.0 - alpha * A
    a0 = 1.0 + alpha / A
    a1 = -2.0 * np.cos(w0)
    a2 = 1.0 - alpha / A
    sos = np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]])
    return sosfilt(sos, x)


def trim_tight(x, sr, head_db=-34.0, head_ms=3.0, tail_db=-48.0, tail_ms=35.0):
    """立ち上がり前の無音を詰め、末尾の無音を自然に切る。"""
    a = np.abs(x)
    pk = float(np.max(a))
    if pk < 1e-8:
        return x
    on = np.where(a > pk * 10 ** (head_db / 20.0))[0]
    end = np.where(a > pk * 10 ** (tail_db / 20.0))[0]
    s0 = max(0, int(on[0]) - int(head_ms / 1000.0 * sr)) if len(on) else 0
    s1 = min(len(x), int(end[-1]) + int(tail_ms / 1000.0 * sr)) if len(end) else len(x)
    if s1 <= s0:
        return x
    return x[s0:s1]


def gba_transient_layer(sr, dur, f0=1800.0, f1=650.0, duty=0.25, gain=0.14):
    """GBA 音源的な短い矩形波トランジェント層 (打撃・UI 信号との統一感用)。"""
    n = max(16, int(dur * sr))
    t = np.arange(n) / sr
    f = f0 * (f1 / f0) ** np.linspace(0.0, 1.0, n)
    ph = np.cumsum(f / sr) % 1.0
    sq = np.where(ph < duty, 1.0, -1.0)
    env = np.minimum(1.0, t / 0.0015) * np.exp(-t / max(0.008, dur * 0.32))
    return _butter_lp(_butter_hp(sq * env, sr, 240.0), sr, 6000.0) * gain


def master_lcd(
    x,
    sr_in,
    peak_db=-6.0,
    sr_out=22050,
    hp_hz=120.0,
    lp_hz=6400.0,
    mid_hz=1850.0,
    mid_db=3.0,
    bits=8,
    tail_wet=0.12,
    drive=1.35,
    fade_out_ms=14.0,
    transient_f=None,
    transient_gain=0.12,
    trim=True,
):
    """Layer A (液晶の中): GBA PCM マスタリングバス。"""
    y = x[:, 0] if x.ndim > 1 else x.copy()
    y = y.astype(np.float64)
    if trim:
        y = trim_tight(y, sr_in)
    y = _resample(y, sr_in, sr_out)
    y = _butter_hp(y, sr_out, hp_hz, order=2)
    y = _peaking_eq(y, sr_out, mid_hz, 0.9, mid_db)
    y = _butter_lp(y, sr_out, lp_hz, order=2)

    # 任意の GBA 矩形波トランジェント (クリティカル / 信号音)
    if transient_f is not None:
        f0, f1 = transient_f
        pk_y = float(np.max(np.abs(y))) + 1e-9
        tr = gba_transient_layer(sr_out, min(0.09, len(y) / sr_out), f0=f0, f1=f1, gain=transient_gain * pk_y)
        m = min(len(y), len(tr))
        y[:m] += tr[:m]

    # ソフトドライブで GBA 風の密度を付与
    pk = float(np.max(np.abs(y))) + 1e-9
    y = np.tanh((y / pk) * drive) / np.tanh(drive)

    if tail_wet and tail_wet > 0:
        y = add_tail(y, sr_out, wet=tail_wet, min_tail=0.06, max_tail=0.16)

    # ターゲットピークへ正規化 → ビット深度量子化
    y = y / (np.max(np.abs(y)) + 1e-9) * (10 ** (peak_db / 20.0))
    if bits is not None and bits < 16:
        levels = float(2 ** (bits - 1))
        y = np.round(y * levels) / levels

    n_in = min(len(y), max(8, int(0.002 * sr_out)))
    y[:n_in] *= np.linspace(0.0, 1.0, n_in)
    n_out = min(len(y), max(16, int(fade_out_ms / 1000.0 * sr_out)))
    y[-n_out:] *= np.linspace(1.0, 0.0, n_out)
    y = np.clip(y, -0.99, 0.99)
    return y.astype(np.float32), sr_out


def master_weather(x, sr_in, peak_db=-20.0, target_dur=3.0):
    """天候ループ (wx_*): 8kHz・8bit (256 段階)・3.6kHz LPF・シームレスループ用フェード。"""
    y = x[:, 0] if x.ndim > 1 else x.copy()
    y = y.astype(np.float64)
    y = _resample(y, sr_in, 8000)
    sr = 8000
    y = _butter_hp(y, sr, 130.0, order=2)
    y = _butter_lp(y, sr, 3600.0, order=3)

    # シームレスループ化: 端同士を 0.5s 等パワークロスフェードして target_dur に整える
    n_xf = int(0.5 * sr)
    n_tgt = int(target_dur * sr)
    if len(y) > n_tgt + n_xf:
        head = y[:n_tgt].copy()
        tail = y[n_tgt:n_tgt + n_xf]
        t = np.linspace(0.0, np.pi / 2.0, n_xf)
        head[:n_xf] = head[:n_xf] * np.sin(t) + tail * np.cos(t)
        y = head
    else:
        n_f = min(len(y) // 4, n_xf)
        t = np.linspace(0.0, np.pi / 2.0, n_f)
        y[:n_f] *= np.sin(t) ** 2
        y[-n_f:] *= np.cos(t) ** 2

    y = y / (np.max(np.abs(y)) + 1e-9) * (10 ** (peak_db / 20.0))
    y = np.round(y * 127.0) / 127.0
    y = np.clip(y, -0.99, 0.99)
    return y.astype(np.float32), sr


def master_chassis(
    x,
    sr_in,
    peak_db=-9.0,
    sr_out=44100,
    hp_hz=75.0,
    lp_hz=8500.0,
    warm_hz=1200.0,
    warm_db=1.5,
    tail_wet=0.14,
    fade_out_ms=15.0,
    trim=True,
):
    """Layer B (液晶の外・携帯機筐体): 近接マイクの温かい実物感 + 高域丸めで GBA 画面と調和。"""
    y = x[:, 0] if x.ndim > 1 else x.copy()
    y = y.astype(np.float64)
    if trim:
        y = trim_tight(y, sr_in, head_db=-36.0, head_ms=3.0, tail_db=-48.0, tail_ms=35.0)
    y = _resample(y, sr_in, sr_out)
    y = _butter_hp(y, sr_out, hp_hz, order=2)
    y = _peaking_eq(y, sr_out, warm_hz, 0.8, warm_db)
    y = _butter_lp(y, sr_out, lp_hz, order=2)

    if tail_wet and tail_wet > 0:
        y = add_tail(y, sr_out, wet=tail_wet, min_tail=0.05, max_tail=0.14)

    y = y / (np.max(np.abs(y)) + 1e-9) * (10 ** (peak_db / 20.0))
    n_in = min(len(y), max(8, int(0.0015 * sr_out)))
    y[:n_in] *= np.linspace(0.0, 1.0, n_in)
    n_out = min(len(y), max(16, int(fade_out_ms / 1000.0 * sr_out)))
    y[-n_out:] *= np.linspace(1.0, 0.0, n_out)
    y = np.clip(y, -0.99, 0.99)
    return y.astype(np.float32), sr_out


def audio_metrics(x, sr):
    """高速な音響品質チェック (NaN/無音/ピーク/RMS/立ち上がり/重心/持続ハム検出)。"""
    x = np.asarray(x, dtype=np.float64)
    if len(x) == 0 or not np.all(np.isfinite(x)):
        return {'ok': False, 'reason': 'empty_or_nan'}
    pk = float(np.max(np.abs(x)))
    if pk < 1e-4:
        return {'ok': False, 'reason': 'silent'}
    rms = float(np.sqrt(np.mean(x ** 2)))
    peak_db = 20.0 * np.log10(pk + 1e-12)
    rms_db = 20.0 * np.log10(rms + 1e-12)
    # 立ち上がり (10% → 90% ピークまでの時間 ms)
    p10 = np.argmax(np.abs(x) >= pk * 0.1)
    p90 = np.argmax(np.abs(x) >= pk * 0.9)
    attack_ms = max(0.0, (p90 - p10) / sr * 1000.0)
    # スペクトル重心 & トナル性 (FFT ピーク対平均比 = 持続ハムやトランペット的縞の検出)
    w = x * np.hanning(len(x))
    spec = np.abs(np.fft.rfft(w)) + 1e-12
    freqs = np.fft.rfftfreq(len(x), 1.0 / sr)
    centroid = float(np.sum(freqs * spec) / np.sum(spec))
    flatness = float(np.exp(np.mean(np.log(spec))) / np.mean(spec))
    return {
        'ok': True,
        'dur': round(len(x) / sr, 3),
        'peak_db': round(peak_db, 2),
        'rms_db': round(rms_db, 2),
        'attack_ms': round(attack_ms, 1),
        'centroid_hz': round(centroid, 1),
        'flatness': round(flatness, 4),
    }


def save_wav(path, y, sr):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    sf.write(path, y, sr, subtype='PCM_16')
