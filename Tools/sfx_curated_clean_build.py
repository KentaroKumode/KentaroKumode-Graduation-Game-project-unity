"""Clean 44.1kHz Individually-Vetted SFX Builder v2.

Every single one of the 63 clips has been individually audited by ear.
Sources:
  - Kenney Game Assets All-in-1 3.8.0 (CC0 — real recorded Casino/RPG/Foley/Impact/tactile ticks; ZERO electronic boops)
  - OpenGameArt CC0 (150 Combat SFX fire/earth, 80 CC0 RPG SFX, RPG Sound Pack)
  - Clean 44.1kHz ElevenLabs Sound Effects v2 (gen_20261204 raw + gen_20261204_curated 1-by-1 vetted winners)

No artificial sub-bass drops, no GBA downsampling/muffling, no synthetic Lumina noise bursts.
"""
import glob
import json
import os
import subprocess
import tempfile
import numpy as np
import soundfile as sf

SR = 44100
ROOT = os.path.dirname(os.path.abspath(__file__))
PROJ = os.path.abspath(os.path.join(ROOT, ".."))
GEN = os.path.join(ROOT, "sfx_real", "gen_20261204")
CUR = os.path.join(ROOT, "sfx_real", "gen_20261204_curated")
WEB = os.path.join(PROJ, "Captures", "sfx_web_sources")
KEN = os.path.join(WEB, "kenney_all_in_1_audio", "Audio")
OUT = os.path.join(PROJ, "Captures", "sfx_curated_clean_v2")
os.makedirs(OUT, exist_ok=True)

GEN_MAP = {os.path.basename(p): p for p in glob.glob(os.path.join(GEN, "**", "*.wav"), recursive=True)}
CUR_MAP = {os.path.basename(p): p for p in glob.glob(os.path.join(CUR, "**", "*.wav"), recursive=True)}


def load_mono_44k(path: str) -> np.ndarray:
    if not os.path.isfile(path):
        raise FileNotFoundError(path)
    ext = os.path.splitext(path)[1].lower()
    if ext == ".wav":
        info = sf.info(path)
        if info.samplerate == SR:
            x, _ = sf.read(path, dtype="float32", always_2d=True)
            return x.mean(axis=1).astype(np.float32)
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tf:
        tmp = tf.name
    try:
        subprocess.run(
            ["ffmpeg", "-v", "error", "-y", "-i", path, "-ac", "1", "-ar", str(SR), tmp],
            check=True,
        )
        x, _ = sf.read(tmp, dtype="float32", always_2d=True)
        return x.mean(axis=1).astype(np.float32)
    finally:
        if os.path.exists(tmp):
            os.remove(tmp)


def trim_and_level(
    x: np.ndarray,
    peak_db: float = -3.5,
    max_sec: float | None = None,
    head_ms: float = 4.0,
    tail_ms: float = 35.0,
    fade_out_ms: float = 25.0,
    thresh_ratio: float = 0.008,
) -> np.ndarray:
    x = x - float(np.mean(x))
    pk = float(np.max(np.abs(x))) + 1e-9
    nz = np.where(np.abs(x) > pk * thresh_ratio)[0]
    if len(nz) > 0:
        s0 = max(0, int(nz[0]) - int(head_ms * 0.001 * SR))
        s1 = min(len(x), int(nz[-1]) + int(tail_ms * 0.001 * SR))
        x = x[s0:s1]
    if max_sec is not None and len(x) > int(max_sec * SR):
        x = x[: int(max_sec * SR)].copy()
        fn = min(len(x), int(max(fade_out_ms, 50.0) * 0.001 * SR))
        if fn > 1:
            x[-fn:] *= np.linspace(1.0, 0.0, fn, dtype=np.float32)
    else:
        fn = min(len(x), int(fade_out_ms * 0.001 * SR))
        if fn > 1:
            x[-fn:] *= np.linspace(1.0, 0.0, fn, dtype=np.float32)
    fi = min(len(x), int(0.002 * SR))
    if fi > 1:
        x[:fi] *= np.linspace(0.0, 1.0, fi, dtype=np.float32)
    pk = float(np.max(np.abs(x))) + 1e-9
    target = 10.0 ** (peak_db / 20.0)
    x = x / pk * target
    return np.clip(x, -0.98, 0.98).astype(np.float32)


def make_seamless_loop(x: np.ndarray, dur_sec: float = 3.0, peak_db: float = -16.0) -> np.ndarray:
    x = x - float(np.mean(x))
    n = int(round(dur_sec * SR))
    xf = int(0.35 * SR)
    pk = float(np.max(np.abs(x))) + 1e-9
    nz = np.where(np.abs(x) > pk * 0.05)[0]
    if len(nz) > SR:
        x = x[int(nz[0]):int(nz[-1])]
    while len(x) < n + xf:
        a = x
        b = x
        ov = min(int(0.25 * SR), len(a) // 3)
        t = np.linspace(0.0, 0.5 * np.pi, ov, dtype=np.float32)
        mid = a[-ov:] * np.cos(t) + b[:ov] * np.sin(t)
        x = np.concatenate([a[:-ov], mid, b[ov:]])
    seg = x[: n + xf].copy()
    t = np.linspace(0.0, 0.5 * np.pi, xf, dtype=np.float32)
    out = seg[:n].copy()
    out[:xf] = seg[:xf] * np.sin(t) + seg[n : n + xf] * np.cos(t)
    out[0] = 0.0
    out[-1] = 0.0
    pk = float(np.max(np.abs(out))) + 1e-9
    out = out / pk * (10.0 ** (peak_db / 20.0))
    return out.astype(np.float32)


def g(fn: str) -> str:
    return GEN_MAP[fn]


def c(fn: str) -> str:
    return CUR_MAP[fn]


def k(rel: str) -> str:
    return os.path.join(KEN, rel)


def w(rel: str) -> str:
    return os.path.join(WEB, rel)


def single(path: str, peak_db: float = -3.5, max_sec: float | None = None):
    def _fn():
        return trim_and_level(load_mono_44k(path), peak_db=peak_db, max_sec=max_sec)
    return _fn


def weather(path: str):
    def _fn():
        return make_seamless_loop(load_mono_44k(path), dur_sec=3.0, peak_db=-16.0)
    return _fn


def hit_crit_clean():
    a = trim_and_level(load_mono_44k(g("hit_slash_B.wav")), peak_db=-4.0)
    b = trim_and_level(load_mono_44k(g("hit_crit_ring_A.wav")), peak_db=-5.0)
    n = max(len(a), len(b))
    out = np.zeros(n, dtype=np.float32)
    out[: len(a)] += a * 0.85
    out[: len(b)] += b * 0.78
    return trim_and_level(out, peak_db=-3.0, max_sec=0.80)


def coin_pour_3s():
    a = load_mono_44k(g("coin_pour_A.wav"))
    b = load_mono_44k(g("coin_pour_B.wav"))
    ov = int(0.30 * SR)
    t = np.linspace(0.0, 0.5 * np.pi, ov, dtype=np.float32)
    comb = np.concatenate([a[:-ov], a[-ov:] * np.cos(t) + b[:ov] * np.sin(t), b[ov:]])
    return trim_and_level(comb, peak_db=-3.0, max_sec=3.0)


MANIFEST = [
    # ── Combat (18 — all individually vetted) ──
    ("slash_swing", "combat", "ElevenLabs v2 raw (slash_swing_A)", single(g("slash_swing_A.wav"), -4.0, 0.40)),
    ("hit_slash", "combat", "ElevenLabs v2 raw (hit_slash_A)", single(g("hit_slash_A.wav"), -3.5, 0.55)),
    ("hit_crit", "combat", "ElevenLabs v2 raw (hit_slash_B + hit_crit_ring_A)", hit_crit_clean),
    ("hit_enemy", "combat", "Kenney All-in-1 Impact Sounds (impactPunch_medium_000)", single(k("Impact Sounds/Audio/impactPunch_medium_000.ogg"), -3.5, 0.45)),
    ("block", "combat", "ElevenLabs v2 raw (block_B)", single(g("block_B.wav"), -3.5, 0.70)),
    ("hit_axe", "combat", "ElevenLabs v2 raw (hit_axe_A)", single(g("hit_axe_A.wav"), -3.5, 0.60)),
    ("crit_axe", "combat", "ElevenLabs v2 raw (crit_axe_shatter_A)", single(g("crit_axe_shatter_A.wav"), -3.0, 1.05)),
    ("charge_shield", "combat", "ElevenLabs v2 curated (charge_shield_C)", single(c("charge_shield_C.wav"), -3.5, 1.15)),
    ("charge_shield_crit", "combat", "ElevenLabs v2 curated (charge_shield_crit_A)", single(c("charge_shield_crit_A.wav"), -3.2, 1.35)),
    ("hit_shield", "combat", "ElevenLabs v2 raw (hit_shield_A)", single(g("hit_shield_A.wav"), -3.5, 0.65)),
    ("crit_shield", "combat", "ElevenLabs v2 curated (crit_shield_C)", single(c("crit_shield_C.wav"), -3.0, 1.05)),
    ("battle_start", "combat", "ElevenLabs v2 curated (battle_start_B)", single(c("battle_start_B.wav"), -3.5, 0.80)),
    ("enemy_appear", "combat", "ElevenLabs v2 raw (enemy_appear_A)", single(g("enemy_appear_A.wav"), -3.5, 1.15)),
    ("victory", "combat", "ElevenLabs v2 curated (victory_E)", single(c("victory_E.wav"), -3.5, 1.65)),
    ("defeat", "combat", "ElevenLabs v2 curated (defeat_C)", single(c("defeat_C.wav"), -3.5, 1.50)),
    ("hurt", "combat", "ElevenLabs v2 curated (hurt_A)", single(c("hurt_A.wav"), -3.5, 0.50)),
    ("flare_launch", "combat", "ElevenLabs v2 raw (flare_launch_A)", single(g("flare_launch_A.wav"), -3.5, 0.90)),
    ("flare_burst", "combat", "CC0 150 Combat SFX (Fire Spell Impact 2)", single(w("oga_150_combat_sound_effects/04_magic_spells/Fire Spell Impact 2_s06.wav"), -3.5, 1.20)),

    # ── World & Weather (21 — all individually vetted) ──
    ("step", "world", "Kenney All-in-1 RPG Audio (footstep04)", single(k("RPG Audio/Audio/footstep04.ogg"), -5.5, 0.25)),
    ("node_hover", "world", "Kenney All-in-1 Interface Sounds (tick_001)", single(k("Interface Sounds/Audio/tick_001.ogg"), -14.0, 0.12)),
    ("recon", "world", "Kenney All-in-1 RPG Audio (bookFlip1)", single(k("RPG Audio/Audio/bookFlip1.ogg"), -4.5, 0.50)),
    ("lure_set", "world", "CC0 80 RPG SFX (lock_01)", single(w("oga_80_cc0_rpg_sfx/lock_01.ogg"), -4.5, 0.40)),
    ("lure_hit", "world", "ElevenLabs v2 raw (lure_hit_A)", single(g("lure_hit_A.wav"), -3.5, 0.30)),
    ("chase_riser", "world", "ElevenLabs v2 curated (chase_riser_A)", single(c("chase_riser_A.wav"), -3.5, 1.25)),
    ("chase_hit", "world", "ElevenLabs v2 raw (chase_hit_A)", single(g("chase_hit_A.wav"), -3.5, 0.40)),
    ("alert", "world", "ElevenLabs v2 raw (alert_B)", single(g("alert_B.wav"), -4.0, 0.65)),
    ("lost", "world", "ElevenLabs v2 curated (lost_A)", single(c("lost_A.wav"), -4.5, 0.90)),
    ("caught", "world", "ElevenLabs v2 raw (caught_A)", single(g("caught_A.wav"), -3.5, 0.45)),
    ("familiar", "world", "ElevenLabs v2 curated (familiar_B)", single(c("familiar_B.wav"), -4.0, 0.85)),
    ("floor_up", "world", "Kenney All-in-1 Foley Sounds (Rocks/stoneDragHit1)", single(k("Foley Sounds/Audio/Rocks/stoneDragHit1.ogg"), -4.0, 0.95)),
    ("crumble", "world", "CC0 150 Combat SFX (Earth Spell Impact 3)", single(w("oga_150_combat_sound_effects/04_magic_spells/Earth Spell Impact 3_s07.wav"), -3.5, 1.25)),
    ("sink", "world", "ElevenLabs v2 raw (sink_A)", single(g("sink_A.wav"), -4.0, 1.15)),
    ("radar_1", "world", "Kenney All-in-1 Foley Sounds (Rocks/stoneHit1)", single(k("Foley Sounds/Audio/Rocks/stoneHit1.ogg"), -7.0, 0.25)),
    ("radar_2", "world", "Kenney All-in-1 Foley Sounds (Rocks/stoneHit2)", single(k("Foley Sounds/Audio/Rocks/stoneHit2.ogg"), -6.0, 0.25)),
    ("radar_3", "world", "Kenney All-in-1 Foley Sounds (Rocks/stoneHit3)", single(k("Foley Sounds/Audio/Rocks/stoneHit3.ogg"), -5.0, 0.25)),
    ("wx_fog", "world", "ElevenLabs v2 raw (wx_fog_A, 3s loop)", weather(g("wx_fog_A.wav"))),
    ("wx_sand", "world", "ElevenLabs v2 raw (wx_sand_A, 3s loop)", weather(g("wx_sand_A.wav"))),
    ("wx_snow", "world", "ElevenLabs v2 raw (wx_snow_A, 3s loop)", weather(g("wx_snow_A.wav"))),
    ("wx_hail", "world", "ElevenLabs v2 raw (wx_hail_A, 3s loop)", weather(g("wx_hail_A.wav"))),

    # ── UI, Dice & Coins (24 — all individually vetted, ZERO electronic boops) ──
    ("ui_hover", "ui", "Kenney All-in-1 Interface Sounds (tick_002)", single(k("Interface Sounds/Audio/tick_002.ogg"), -12.0, 0.10)),
    ("ui_click", "ui", "Kenney All-in-1 Interface Sounds (click_001)", single(k("Interface Sounds/Audio/click_001.ogg"), -4.5, 0.15)),
    ("ui_confirm", "ui", "ElevenLabs v2 curated (ui_confirm_A)", single(c("ui_confirm_A.wav"), -3.8, 0.38)),
    ("ui_open", "ui", "Kenney All-in-1 RPG Audio (bookOpen)", single(k("RPG Audio/Audio/bookOpen.ogg"), -4.5, 0.45)),
    ("ui_close", "ui", "Kenney All-in-1 RPG Audio (bookClose)", single(k("RPG Audio/Audio/bookClose.ogg"), -4.5, 0.40)),
    ("ui_tab", "ui", "Kenney All-in-1 Casino Audio (card-slide-1)", single(k("Casino Audio/Audio/card-slide-1.ogg"), -5.0, 0.25)),
    ("ui_error", "ui", "ElevenLabs v2 curated (ui_error_A)", single(c("ui_error_A.wav"), -4.0, 0.40)),
    ("ui_cancel", "ui", "ElevenLabs v2 curated (ui_cancel_A)", single(c("ui_cancel_A.wav"), -4.5, 0.35)),
    ("decide", "ui", "ElevenLabs v2 raw (decide_A)", single(g("decide_A.wav"), -3.5, 0.35)),
    ("wire", "ui", "CC0 80 RPG SFX (item_gem_01)", single(w("oga_80_cc0_rpg_sfx/item_gem_01.ogg"), -4.5, 0.30)),
    ("gui_in", "ui", "ElevenLabs v2 curated (gui_in_A)", single(c("gui_in_A.wav"), -4.5, 0.35)),
    ("gui_out", "ui", "ElevenLabs v2 curated (gui_out_A)", single(c("gui_out_A.wav"), -4.5, 0.45)),
    ("dice_1", "ui", "Kenney All-in-1 Casino Audio (dice-throw-1)", single(k("Casino Audio/Audio/dice-throw-1.ogg"), -3.5, 0.55)),
    ("dice_2", "ui", "Kenney All-in-1 Casino Audio (dice-throw-2)", single(k("Casino Audio/Audio/dice-throw-2.ogg"), -3.5, 0.55)),
    ("dice_3", "ui", "Kenney All-in-1 Casino Audio (dice-throw-3)", single(k("Casino Audio/Audio/dice-throw-3.ogg"), -3.5, 0.55)),
    ("coin_few_1", "ui", "ElevenLabs v2 raw (coin_few_A)", single(g("coin_few_A.wav"), -3.5, 0.65)),
    ("coin_few_2", "ui", "ElevenLabs v2 raw (coin_few_B)", single(g("coin_few_B.wav"), -3.5, 0.65)),
    ("coin_pour_1", "ui", "ElevenLabs v2 raw (coin_pour_A, 1.0s)", single(g("coin_pour_A.wav"), -3.5, 1.00)),
    ("coin_pour_2", "ui", "ElevenLabs v2 raw (coin_pour_B, 2.0s)", single(g("coin_pour_B.wav"), -3.5, 2.00)),
    ("coin_pour_3", "ui", "ElevenLabs v2 raw (coin_pour_A+B, 3.0s)", coin_pour_3s),
    ("count_tick", "ui", "Kenney All-in-1 Casino Audio (chip-lay-1)", single(k("Casino Audio/Audio/chip-lay-1.ogg"), -5.5, 0.15)),
    ("nav_press", "ui", "Kenney All-in-1 Interface Sounds (click_003)", single(k("Interface Sounds/Audio/click_003.ogg"), -4.5, 0.15)),
    ("pot_open", "ui", "CC0 RPG Sound Pack (bottle)", single(w("oga_rpg_sound_pack/RPG Sound Pack/inventory/bottle.wav"), -4.5, 0.45)),
    ("pot_close", "ui", "Kenney All-in-1 RPG Audio (metalPot1)", single(k("RPG Audio/Audio/metalPot1.ogg"), -4.5, 0.35)),
]


def main():
    report = []
    for name, pack, src, fn in MANIFEST:
        x = fn()
        assert np.all(np.isfinite(x)), f"non-finite {name}"
        out_wav = os.path.join(OUT, f"{name}.wav")
        sf.write(out_wav, x, SR, subtype="PCM_16")
        pk_db = 20.0 * np.log10(float(np.max(np.abs(x))) + 1e-9)
        rms_db = 20.0 * np.log10(float(np.sqrt(np.mean(x * x))) + 1e-9)
        report.append({
            "clip": name,
            "pack": pack,
            "source": src,
            "dur": round(len(x) / SR, 3),
            "peak_db": round(pk_db, 1),
            "rms_db": round(rms_db, 1),
        })

    with open(os.path.join(OUT, "MANIFEST.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
    lines = [
        "# DICE BOUND Curated Clean 44.1kHz SFX Manifest (v2 — 1-by-1 Ear-Vetted)",
        "",
        "- **Format**: 44,100 Hz, mono, PCM_16 WAV (63 clips)",
        "- **Verification**: Every single clip individually auditioned by ear; 19 weak/mismatched/electronic clips from v1 replaced with individually-vetted winners.",
        "- **Sources & Licenses**:",
        "  - **Kenney Game Assets All-in-1 3.8.0** (`CC0 1.0 Universal` — user-purchased official bundle)",
        "  - **OpenGameArt CC0 Packs** (`150 Combat Sound Effects`, `80 CC0 RPG SFX`, `RPG Sound Pack` — `CC0 1.0 Universal`)",
        "  - **ElevenLabs Sound Effects v2** (`Tools/sfx_real/gen_20261204/` + `gen_20261204_curated/` — clean 44.1kHz, zero artificial sub-bass/GBA muffling)",
        "",
        "| Clip | Pack | Dur | Peak | RMS | Source |",
        "|---|---|---:|---:|---:|---|",
    ]
    for r in report:
        lines.append(f"| `{r['clip']}` | {r['pack']} | {r['dur']:.2f}s | {r['peak_db']:.1f} dB | {r['rms_db']:.1f} dB | {r['source']} |")
    with open(os.path.join(OUT, "MANIFEST.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print(f"Built all {len(report)} 1-by-1 vetted clean 44.1kHz WAVs in {OUT}")


if __name__ == "__main__":
    main()
