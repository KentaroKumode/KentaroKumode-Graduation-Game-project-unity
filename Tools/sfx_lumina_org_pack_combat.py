"""Pure Organic/Fantasy Lumina Combat SFX Pack Generator (Plan B — Take 3).

Generates 18 dark-fantasy tabletop RPG combat SFX clips (44100 Hz mono PCM_16)
using 100% pure non-mechanical/organic Lumina SFX recipes (enforced by
`sfx_lumina_organic` hard blocklist) plus physical felt sub-bass (<155 Hz).
"""
from __future__ import annotations

import os
import sys
import time
import numpy as np

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from sfx_lumina_organic import (
    SR,
    audio_check,
    build_audition_reel,
    lumina_master_bus,
    mix_layers,
    pitch_shift_resample,
    render_organic,
    render_organic_spec,
    save_wav,
    search_organic,
    sub_impact,
    sub_riser,
    trim_dry,
)

PROJECT_ROOT = os.path.dirname(TOOLS_DIR)
TAKE_DIR = os.path.join(PROJECT_ROOT, "Captures", "sfx_lumina_organic_retakes", "take_3")
OUT_DIR = os.path.join(TAKE_DIR, "combat")
TMP_DIR = os.path.join(PROJECT_ROOT, "Captures", "sfx_lumina_organic_retakes", "tmp_combat")
REEL_WAV = os.path.join(TAKE_DIR, "combat_reel.wav")
REEL_TXT = os.path.join(TAKE_DIR, "combat_reel.txt")

CLIP_NAMES = [
    "battle_start",
    "block",
    "charge_shield",
    "charge_shield_crit",
    "crit_axe",
    "crit_shield",
    "defeat",
    "enemy_appear",
    "hit_axe",
    "hit_crit",
    "hit_enemy",
    "hit_shield",
    "hit_slash",
    "hurt",
    "slash_swing",
    "victory",
    "flare_burst",
    "flare_launch",
]

_CACHE: dict[tuple, np.ndarray] = {}


def _rms_bal(x: np.ndarray, target_rms: float = 0.22, max_peak: float = 1.0) -> np.ndarray:
    """Balance organic layer loudness by RMS (clamped by peak) so transients don't starve body/air."""
    arr = np.asarray(x, dtype=np.float64)
    if len(arr) == 0:
        return arr.astype(np.float32)
    pk = float(np.max(np.abs(arr)))
    if pk < 1e-9:
        return arr.astype(np.float32)
    rms = float(np.sqrt(np.mean(arr * arr)))
    gain = target_rms / max(rms, 1e-5)
    gain = min(gain, max_peak / pk)
    return (arr * gain).astype(np.float32)


def _fetch(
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
    trim_lead: bool = True,
) -> np.ndarray:
    """Render and cache a pure organic Lumina recipe at 44100 Hz."""
    key = (recipe_id, punch, size, grit, speed, pitch_shift, fit_sec, space, wetness, trim_lead)
    if key not in _CACHE:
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
        if trim_lead:
            sig = trim_dry(sig, trim_db=-48.0, fade_out=0.015)
        pk = float(np.max(np.abs(sig))) if len(sig) else 0.0
        if pk > 1e-9:
            sig = (sig / pk).astype(np.float32)
        _CACHE[key] = sig
    return _CACHE[key].copy()


def _shape(
    x: np.ndarray,
    *,
    start_sec: float = 0.0,
    dur_sec: float | None = None,
    fade_in: float = 0.002,
    fade_out: float = 0.025,
    curve: float = 1.0,
    reverse: bool = False,
    semi: float = 0.0,
    rms_target: float = 0.22,
    hp_hz: float | None = None,
    lp_hz: float | None = None,
    presence_db: float = 0.0,
    body_db: float = 0.0,
) -> np.ndarray:
    """Slice, optionally pitch-shift/reverse/EQ-tilt, apply smooth fades, and RMS-balance."""
    y = np.asarray(x, dtype=np.float64)
    if abs(semi) > 1e-4:
        y = pitch_shift_resample(y.astype(np.float32), semi).astype(np.float64)
    i0 = max(0, int(round(start_sec * SR)))
    y = y[i0:]
    if dur_sec is not None:
        n_keep = max(16, int(round(dur_sec * SR)))
        y = y[:n_keep]
    if reverse:
        y = y[::-1].copy()
    if hp_hz is not None or lp_hz is not None or abs(presence_db) > 1e-3 or abs(body_db) > 1e-3:
        y = lumina_master_bus(
            y.astype(np.float32),
            peak_db=-2.0,
            hp_hz=float(hp_hz) if hp_hz is not None else 32.0,
            lp_hz=float(lp_hz) if lp_hz is not None else 14500.0,
            sub_boost_db=0.0,
            body_db=body_db,
            presence_db=presence_db,
            drive=1.05,
            trim=False,
            fade_out=0.0,
        ).astype(np.float64)
    n = len(y)
    if n < 8:
        return y.astype(np.float32)
    if abs(curve - 1.0) > 1e-4:
        u = np.linspace(0.0, 1.0, n, dtype=np.float64)
        y *= u ** curve
    if fade_in > 0.0:
        ni = min(n // 2, max(4, int(round(fade_in * SR))))
        y[:ni] *= 0.5 * (1.0 - np.cos(np.pi * np.arange(ni) / float(ni)))
    if fade_out > 0.0:
        no = min(n // 2, max(4, int(round(fade_out * SR))))
        y[-no:] *= 0.5 * (1.0 + np.cos(np.pi * np.arange(no) / float(no)))
    return _rms_bal(y.astype(np.float32), target_rms=rms_target, max_peak=1.0)


def build_battle_start() -> np.ndarray:
    # Forged-steel blade draw + blade scrape (+3 dB 3-7 kHz) over war-drum boom + dark wind/ember swell
    draw = _shape(
        _fetch("sharpen-garden-blade", punch=0.85, size=0.7, grit=0.25),
        start_sec=0.04, dur_sec=0.55, semi=1.5, fade_in=0.015, fade_out=0.14,
        hp_hz=1100.0, presence_db=3.5, rms_target=0.26,
    )
    glint = _shape(
        _fetch("glass-edge-whip-cut", punch=0.85, size=0.6),
        fade_in=0.004, fade_out=0.03, rms_target=0.24,
    )
    parry_ring = _shape(
        _fetch("steel-parry-and-release", punch=0.9, size=0.8, grit=0.3, space="hallway", wetness=0.20),
        start_sec=0.025, fade_in=0.012, fade_out=0.18, semi=1.0,
        hp_hz=900.0, presence_db=3.0, rms_target=0.25,
    )
    war_drum = _shape(
        _fetch("steel-drum-burst", punch=0.95, size=0.9, grit=0.25),
        semi=-4.5, fade_in=0.005, fade_out=0.16, rms_target=0.26,
    )
    boom = _shape(
        _fetch("cinematic-chapter-card-thump", punch=0.95, size=0.9, grit=0.3),
        dur_sec=0.95, fade_in=0.004, fade_out=0.20, rms_target=0.25,
    )
    ember_wind = _shape(
        _fetch("fire-breathing-up-a-stone-chimney-flames-catching", grit=0.35),
        start_sec=0.15, dur_sec=0.95, fade_in=0.10, fade_out=0.30,
        hp_hz=260.0, presence_db=2.0, rms_target=0.20,
    )
    sub = sub_impact(dur=0.46, f0=92.0, f1=44.0, gain=0.64, tau=0.15)
    raw = mix_layers(
        (ember_wind, 0.00, 0.45),
        (draw, 0.00, 0.85),
        (glint, 0.12, 0.65),
        (war_drum, 0.14, 0.78),
        (boom, 0.14, 0.72),
        (parry_ring, 0.15, 0.82),
        (sub, 0.14, 0.72),
    )
    return lumina_master_bus(
        raw, peak_db=-3.5, sub_boost_db=4.2, sub_fc=105.0, body_db=-1.0,
        presence_db=3.5, drive=1.45, max_dur=1.45, fade_out=0.08,
    )


def build_block() -> np.ndarray:
    # Dense iron-bound wood thud (+3 dB 70-120 Hz) + forged-steel edge clash with extended ring decay
    oak_thud = _shape(
        _fetch("body-weight-set-on-a-wooden-bench", punch=0.95, size=0.85, grit=0.35),
        semi=-2.5, fade_out=0.08, rms_target=0.26,
    )
    wood_knock = _shape(
        _fetch("wet-rope-coil-dropped-onto-boards", punch=0.9, size=0.8, grit=0.35),
        semi=-3.0, fade_out=0.08, rms_target=0.24,
    )
    steel_ring = _shape(
        _fetch("blacksmith-anvil-strike", punch=0.9, size=0.85, grit=0.25, space="hallway", wetness=0.24),
        semi=1.5, fade_in=0.004, fade_out=0.22, rms_target=0.26,
    )
    parry = _shape(
        _fetch("steel-parry-and-release", punch=0.95, size=0.8, grit=0.3, space="small_room", wetness=0.20),
        start_sec=0.015, fade_in=0.005, fade_out=0.18, rms_target=0.24,
    )
    sparks = _shape(
        _fetch("spark-shower-across-steel-grating", punch=0.8, size=0.65, grit=0.4),
        dur_sec=0.42, fade_out=0.12, hp_hz=1200.0, rms_target=0.18,
    )
    sub = sub_impact(dur=0.28, f0=114.0, f1=54.0, gain=0.72, tau=0.10)
    raw = mix_layers(
        (oak_thud, 0.00, 0.85),
        (wood_knock, 0.002, 0.65),
        (steel_ring, 0.005, 0.88),
        (parry, 0.012, 0.72),
        (sparks, 0.020, 0.42),
        (sub, 0.002, 0.78),
    )
    return lumina_master_bus(
        raw, peak_db=-3.5, sub_boost_db=4.8, sub_fc=120.0, body_db=1.0,
        presence_db=3.0, drive=1.45, max_dur=0.82, fade_out=0.08,
    )


def build_charge_shield() -> np.ndarray:
    # 100% organic: leather strap cinch + oak groan under rising wind/earth sub_riser -> iron-shield plant thud
    leather_cinch = _shape(
        _fetch("pulling-waxed-thread-through-leather", punch=0.8, size=0.7, grit=0.3),
        semi=-2.0, dur_sec=0.62, fade_in=0.02, fade_out=0.10, hp_hz=300.0, rms_target=0.22,
    )
    leather_flex = _shape(
        _fetch("leather-glove-flex-before-gripping", punch=0.8, size=0.75, grit=0.3),
        semi=-2.5, dur_sec=0.65, fade_in=0.03, fade_out=0.12, rms_target=0.22,
    )
    oak_groan = _shape(
        _fetch("green-branch-bent-until-it-splits", punch=0.75, size=0.8, grit=0.3),
        start_sec=0.02, dur_sec=0.52, semi=-3.5, fade_in=0.05, fade_out=0.12, rms_target=0.22,
    )
    wind_swell = _shape(
        _fetch("gust-under-a-balcony", grit=0.3),
        start_sec=0.15, dur_sec=0.76, fade_in=0.22, fade_out=0.08, curve=1.3,
        hp_hz=220.0, rms_target=0.20,
    )
    plant_oak = _shape(
        _fetch("body-weight-set-on-a-wooden-bench", punch=0.95, size=0.85, grit=0.35),
        semi=-2.5, fade_out=0.08, rms_target=0.26,
    )
    plant_thud = _shape(
        _fetch("two-foot-landing", punch=0.95, size=0.85, grit=0.35),
        semi=-3.0, fade_out=0.08, rms_target=0.24,
    )
    riser = sub_riser(dur=0.72, f0=45.0, f1=120.0, gain=0.58)
    sub_plant = sub_impact(dur=0.28, f0=108.0, f1=44.0, gain=0.66, tau=0.09)
    raw = mix_layers(
        (leather_cinch, 0.00, 0.65),
        (leather_flex, 0.06, 0.68),
        (oak_groan, 0.14, 0.62),
        (wind_swell, 0.04, 0.58),
        (riser, 0.00, 0.62),
        (plant_oak, 0.70, 0.88),
        (plant_thud, 0.70, 0.72),
        (sub_plant, 0.70, 0.72),
    )
    return lumina_master_bus(
        raw, peak_db=-3.6, sub_boost_db=4.0, sub_fc=115.0, presence_db=2.8,
        drive=1.40, max_dur=1.10, fade_out=0.06,
    )


def build_charge_shield_crit() -> np.ndarray:
    # Forge-bellows fire swell + earth tremor sub_riser + forged-iron/crystal shimmer -> heavy iron-oak lock
    bellows = _shape(
        _fetch("fire-breathing-up-a-stone-chimney-flames-catching", grit=0.4),
        start_sec=0.10, dur_sec=0.82, fade_in=0.18, fade_out=0.10, curve=1.35,
        hp_hz=200.0, presence_db=3.5, rms_target=0.24,
    )
    brazier = _shape(
        _fetch("fire-in-a-sheltered-outdoor-brazier-flames-catching", grit=0.45),
        start_sec=0.20, dur_sec=0.82, fade_in=0.18, fade_out=0.14, curve=1.25,
        hp_hz=260.0, presence_db=3.0, rms_target=0.22,
    )
    leather_cinch = _shape(
        _fetch("leather-glove-flex-before-gripping", punch=0.8, size=0.75, grit=0.3),
        semi=-2.0, dur_sec=0.60, fade_in=0.03, fade_out=0.10, rms_target=0.20,
    )
    ward_shimmer = _shape(
        _fetch("bright-energy-impact-on-armor", punch=0.9, size=0.85, grit=0.3, space="hallway", wetness=0.18),
        fade_in=0.015, fade_out=0.18, hp_hz=1400.0, presence_db=3.5, rms_target=0.26,
    )
    steel_shimmer = _shape(
        _fetch("steel-parry-and-release", punch=0.9, size=0.8, grit=0.25, space="small_room", wetness=0.18),
        start_sec=0.02, semi=2.0, fade_in=0.015, fade_out=0.16, hp_hz=1600.0, rms_target=0.24,
    )
    sparks = _shape(
        _fetch("spark-shower-across-steel-grating", punch=0.85, size=0.7, grit=0.4),
        dur_sec=0.50, fade_out=0.14, hp_hz=1200.0, rms_target=0.22,
    )
    oak_lock = _shape(
        _fetch("body-weight-set-on-a-wooden-bench", punch=0.95, size=0.9, grit=0.35),
        semi=-3.5, fade_out=0.10, rms_target=0.26,
    )
    thump_lock = _shape(
        _fetch("cinematic-chapter-card-thump", punch=0.95, size=0.9, grit=0.3),
        dur_sec=0.55, fade_in=0.008, fade_out=0.15, rms_target=0.24,
    )
    riser = sub_riser(dur=0.76, f0=40.0, f1=140.0, gain=0.65)
    sub_lock = sub_impact(dur=0.38, f0=118.0, f1=38.0, gain=0.72, tau=0.12)
    raw = mix_layers(
        (leather_cinch, 0.00, 0.56),
        (bellows, 0.00, 0.80),
        (brazier, 0.08, 0.72),
        (riser, 0.00, 0.54),
        (oak_lock, 0.73, 0.85),
        (thump_lock, 0.73, 0.58),
        (ward_shimmer, 0.74, 0.96),
        (steel_shimmer, 0.74, 0.84),
        (sparks, 0.75, 0.76),
        (sub_lock, 0.73, 0.62),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=3.8, sub_fc=115.0, presence_db=4.2,
        drive=1.45, max_dur=1.28, fade_out=0.07,
    )


def build_crit_axe() -> np.ndarray:
    # 160 ms wide-arc blade whoosh -> razor forged-steel cleave + timber/bone split (NO compact-blast!)
    whoosh_body = _shape(
        _fetch("melee-swing", punch=0.9, size=0.85, grit=0.3),
        dur_sec=0.22, semi=-4.5, fade_in=0.015, fade_out=0.04, rms_target=0.24,
    )
    whoosh_air = _shape(
        _fetch("staff-sweep", punch=0.85, size=0.8, grit=0.25),
        dur_sec=0.20, semi=-2.5, fade_in=0.01, fade_out=0.04, rms_target=0.22,
    )
    sleeve = _shape(
        _fetch("knife-pass-by-the-sleeve", punch=0.85, size=0.7),
        dur_sec=0.16, fade_out=0.03, rms_target=0.22,
    )
    cleave_bite = _shape(
        _fetch("blade-checks-on-timber", punch=1.0, size=0.9, grit=0.5),
        semi=-2.5, fade_out=0.06, presence_db=3.0, rms_target=0.28,
    )
    metal_cleave = _shape(
        _fetch("steel-parry-and-release", punch=0.95, size=0.8, grit=0.4, space="small_room", wetness=0.15),
        start_sec=0.015, semi=-1.5, fade_in=0.005, fade_out=0.14, hp_hz=900.0, presence_db=4.0, rms_target=0.26,
    )
    split_crack = _shape(
        _fetch("birch-kindling-splitting", punch=1.0, size=0.85, grit=0.55),
        presence_db=3.0, rms_target=0.28,
    )
    heavy_split = _shape(
        _fetch("green-branch-bent-until-it-splits", punch=0.95, size=0.85, grit=0.5),
        start_sec=0.45, dur_sec=0.55, fade_in=0.005, fade_out=0.10, rms_target=0.26,
    )
    crate = _shape(
        _fetch("wooden-crate-smash", punch=0.95, size=0.85, grit=0.45),
        semi=-2.0, fade_out=0.08, rms_target=0.25,
    )
    bone = _shape(
        _fetch("bone-crunch", punch=0.95, size=0.85, grit=0.5),
        rms_target=0.25,
    )
    gate_tail = _shape(
        _fetch("wooden-gate-collapse", punch=0.95, size=0.9, grit=0.45),
        dur_sec=0.95, fade_out=0.18, hp_hz=300.0, presence_db=3.5, rms_target=0.24,
    )
    sub = sub_impact(dur=0.46, f0=92.0, f1=48.0, gain=0.76, tau=0.14)
    raw = mix_layers(
        (whoosh_body, 0.00, 0.74),
        (whoosh_air, 0.01, 0.62),
        (sleeve, 0.04, 0.56),
        (cleave_bite, 0.155, 0.94),
        (metal_cleave, 0.158, 0.78),
        (split_crack, 0.162, 0.90),
        (heavy_split, 0.165, 0.76),
        (bone, 0.165, 0.72),
        (crate, 0.168, 0.76),
        (gate_tail, 0.180, 0.74),
        (sub, 0.155, 0.80),
    )
    return lumina_master_bus(
        raw, peak_db=-3.2, sub_boost_db=4.5, sub_fc=95.0, body_db=-3.0,
        presence_db=4.2, drive=1.55, max_dur=1.28, fade_out=0.08,
    )


def build_crit_shield() -> np.ndarray:
    # Heavy leather/cloth air rush -> massive oak-and-iron boss impact + stone-dust debris scatter tail
    cloth_rush = _shape(
        _fetch("soft-air-whip-cut", punch=0.85, size=0.7),
        fade_out=0.03, rms_target=0.24,
    )
    banner_rush = _shape(
        _fetch("linen-whip-cut", punch=0.85, size=0.75),
        semi=-3.0, fade_out=0.03, rms_target=0.22,
    )
    swing = _shape(
        _fetch("melee-swing", punch=0.9, size=0.8, grit=0.3),
        dur_sec=0.14, semi=-3.5, fade_out=0.03, rms_target=0.24,
    )
    oak_slam = _shape(
        _fetch("body-weight-set-on-a-wooden-bench", punch=1.0, size=0.9, grit=0.45),
        semi=-3.5, fade_out=0.08, rms_target=0.28,
    )
    crate = _shape(
        _fetch("wooden-crate-smash", punch=0.95, size=0.9, grit=0.45),
        semi=-3.0, fade_out=0.10, rms_target=0.26,
    )
    dull_anvil = _shape(
        _fetch("blacksmith-anvil-strike", punch=0.9, size=0.9, grit=0.35, space="hallway", wetness=0.18),
        semi=-6.0, fade_in=0.006, fade_out=0.16, rms_target=0.24,
    )
    thump = _shape(
        _fetch("cinematic-chapter-card-thump", punch=0.95, size=0.9, grit=0.35),
        dur_sec=0.65, fade_out=0.15, rms_target=0.24,
    )
    dust_blast = _shape(
        _fetch("masonry-dust-blast", punch=0.9, size=0.85, grit=0.4),
        dur_sec=0.85, fade_out=0.18, hp_hz=320.0, presence_db=3.5, rms_target=0.24,
    )
    pebbles = _shape(
        _fetch("clay-brick-corner-fragments-skipping-across", punch=0.85, size=0.75, grit=0.4),
        dur_sec=0.78, fade_out=0.18, hp_hz=600.0, presence_db=3.0, rms_target=0.22,
    )
    sub = sub_impact(dur=0.50, f0=102.0, f1=44.0, gain=0.78, tau=0.15)
    raw = mix_layers(
        (cloth_rush, 0.00, 0.68),
        (banner_rush, 0.01, 0.58),
        (swing, 0.00, 0.62),
        (oak_slam, 0.095, 0.90),
        (crate, 0.100, 0.82),
        (dull_anvil, 0.105, 0.78),
        (thump, 0.095, 0.56),
        (dust_blast, 0.115, 0.88),
        (pebbles, 0.155, 0.74),
        (sub, 0.095, 0.68),
    )
    return lumina_master_bus(
        raw, peak_db=-3.2, sub_boost_db=4.0, sub_fc=105.0, body_db=-1.5,
        presence_db=4.2, drive=1.52, max_dur=1.25, fade_out=0.08,
    )


def build_defeat() -> np.ndarray:
    # Deep 45-80 Hz collapse (+3 dB) + clear fallen-blade clatter on stone + brief decaying wind sigh (no static hiss!)
    earth_collapse = _shape(
        _fetch("soft-earth-explosion-heavy-dirt-fall", punch=0.95, size=0.9, grit=0.35),
        dur_sec=0.78, fade_in=0.006, fade_out=0.22, lp_hz=1200.0, rms_target=0.25,
    )
    body_fall = _shape(
        _fetch("body-weight-set-on-a-wooden-bench", punch=0.95, size=0.85, grit=0.35),
        semi=-2.5, fade_out=0.10, lp_hz=2800.0, rms_target=0.25,
    )
    sword_clatter = _shape(
        _fetch("swinging-chain-gate-fragments-skipping-across", punch=0.9, size=0.8, grit=0.35),
        dur_sec=0.88, fade_in=0.004, fade_out=0.20, hp_hz=550.0, lp_hz=6800.0, presence_db=4.2, rms_target=0.26,
    )
    sword_clang = _shape(
        _fetch("steel-parry-and-release", punch=0.9, size=0.75, grit=0.3, space="hallway", wetness=0.22),
        start_sec=0.02, dur_sec=0.42, semi=2.0, fade_in=0.005, fade_out=0.14,
        hp_hz=1200.0, lp_hz=7200.0, presence_db=3.8, rms_target=0.24,
    )
    cavern_sigh = _shape(
        _fetch("wind-pushing-through-a-narrow-rock-slot-gust-front-arriving", grit=0.25),
        start_sec=0.20, dur_sec=1.10, fade_in=0.14, fade_out=0.45, lp_hz=780.0, rms_target=0.20,
    )
    exhale = _shape(
        _fetch("gust-under-a-balcony", grit=0.25),
        start_sec=0.15, dur_sec=0.95, fade_in=0.12, fade_out=0.42, hp_hz=200.0, lp_hz=900.0, rms_target=0.16,
    )
    sub = sub_impact(dur=0.58, f0=82.0, f1=42.0, gain=0.92, tau=0.20)
    raw = mix_layers(
        (earth_collapse, 0.03, 0.78),
        (body_fall, 0.05, 0.80),
        (sword_clatter, 0.11, 0.94),
        (sword_clang, 0.11, 0.84),
        (cavern_sigh, 0.16, 0.42),
        (exhale, 0.18, 0.30),
        (sub, 0.04, 0.86),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=4.5, sub_fc=95.0, presence_db=3.4,
        drive=1.42, max_dur=1.55, fade_out=0.12,
    )


def build_enemy_appear() -> np.ndarray:
    # Heavier 50-85 Hz boss-stomp sub_impact (+2.5 dB), darker cavern wind (less hiss), tight 3-5 kHz steel/chain
    cavern_wind = _shape(
        _fetch("gust-under-a-balcony", grit=0.3),
        start_sec=0.10, dur_sec=1.12, fade_in=0.14, fade_out=0.35, hp_hz=180.0, lp_hz=1800.0, rms_target=0.20,
    )
    rock_wind = _shape(
        _fetch("wind-pushing-through-a-narrow-rock-slot-gust-front-arriving", grit=0.3),
        start_sec=0.10, dur_sec=1.10, fade_in=0.14, fade_out=0.32, lp_hz=1400.0, rms_target=0.20,
    )
    stone_step = _shape(
        _fetch("brick-rubble-drop-landing-and-recovery", punch=0.95, size=0.85, grit=0.4),
        semi=-2.5, fade_out=0.08, lp_hz=5500.0, rms_target=0.26,
    )
    stomp = _shape(
        _fetch("two-foot-landing", punch=0.95, size=0.9, grit=0.4),
        semi=-3.5, fade_out=0.08, rms_target=0.26,
    )
    dust = _shape(
        _fetch("masonry-dust-blast", punch=0.85, size=0.8, grit=0.35),
        dur_sec=0.52, fade_out=0.18, lp_hz=2600.0, rms_target=0.20,
    )
    slow_chain = _shape(
        _fetch("chain-pulled-slowly-through-a-ring", punch=0.8, size=0.75, grit=0.3),
        start_sec=0.08, dur_sec=0.84, fade_in=0.06, fade_out=0.18,
        hp_hz=1200.0, lp_hz=6200.0, presence_db=3.8, rms_target=0.24,
    )
    blade_scrape = _shape(
        _fetch("sharpen-garden-blade", punch=0.85, size=0.75, grit=0.3),
        start_sec=0.05, dur_sec=0.72, semi=-1.5, fade_in=0.05, fade_out=0.18,
        hp_hz=1600.0, lp_hz=6000.0, presence_db=4.2, rms_target=0.25,
    )
    sub = sub_impact(dur=0.52, f0=86.0, f1=44.0, gain=0.92, tau=0.16)
    raw = mix_layers(
        (cavern_wind, 0.00, 0.44),
        (rock_wind, 0.00, 0.44),
        (stone_step, 0.08, 0.88),
        (stomp, 0.08, 0.82),
        (dust, 0.09, 0.46),
        (slow_chain, 0.22, 0.64),
        (blade_scrape, 0.26, 0.78),
        (sub, 0.08, 0.94),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=5.0, sub_fc=100.0, presence_db=3.4,
        drive=1.48, max_dur=1.48, fade_out=0.09,
    )


def build_hit_axe() -> np.ndarray:
    # Cold forged-steel bite (2.5-5 kHz) onto timber/bone crack + 65-100 Hz sub_impact + brief armor ring tail
    swing = _shape(
        _fetch("melee-swing", punch=0.85, size=0.75, grit=0.3),
        dur_sec=0.14, semi=-3.5, fade_out=0.03, rms_target=0.22,
    )
    cleave = _shape(
        _fetch("blade-checks-on-timber", punch=0.95, size=0.85, grit=0.45),
        semi=-2.0, fade_out=0.05, presence_db=3.0, rms_target=0.26,
    )
    steel_bite = _shape(
        _fetch("steel-parry-and-release", punch=0.9, size=0.7, grit=0.35),
        start_sec=0.015, dur_sec=0.36, semi=-1.0, fade_in=0.004, fade_out=0.10,
        hp_hz=1200.0, presence_db=3.5, rms_target=0.24,
    )
    armor_ring = _shape(
        _fetch("blacksmith-anvil-strike", punch=0.85, size=0.75, grit=0.3, space="small_room", wetness=0.14),
        dur_sec=0.46, semi=-3.0, fade_in=0.006, fade_out=0.14, hp_hz=800.0, rms_target=0.20,
    )
    split = _shape(_fetch("birch-kindling-splitting", punch=0.95, size=0.8, grit=0.5), rms_target=0.26)
    smash = _shape(_fetch("wooden-crate-smash", punch=0.95, size=0.85, grit=0.45), semi=-2.0, fade_out=0.06, rms_target=0.24)
    bone = _shape(_fetch("bone-crunch", punch=0.95, size=0.8, grit=0.45), rms_target=0.24)
    sub = sub_impact(dur=0.34, f0=102.0, f1=55.0, gain=0.74, tau=0.11)
    raw = mix_layers(
        (swing, 0.00, 0.56),
        (cleave, 0.030, 0.88),
        (steel_bite, 0.032, 0.72),
        (split, 0.035, 0.80),
        (bone, 0.035, 0.68),
        (smash, 0.040, 0.72),
        (armor_ring, 0.035, 0.48),
        (sub, 0.030, 0.78),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=4.8, sub_fc=110.0, presence_db=3.4,
        drive=1.55, max_dur=0.80, fade_out=0.05,
    )


def build_hit_crit() -> np.ndarray:
    # 90 ms pre-transient steel glint whoosh -> armor/bone shatter + +3 dB sub_impact (45-85 Hz) + 300 ms ember/debris decay
    glint_whip = _shape(_fetch("glass-edge-whip-cut", punch=0.9, size=0.65), rms_target=0.26)
    glint_scrape = _shape(
        _fetch("sharpen-garden-blade", punch=0.85, size=0.65, grit=0.25),
        start_sec=0.04, dur_sec=0.12, semi=3.0, fade_in=0.008, fade_out=0.02,
        hp_hz=1800.0, presence_db=3.5, rms_target=0.24,
    )
    whistle = _shape(_fetch("duel-air-whistle", punch=0.9, size=0.6, grit=0.25), dur_sec=0.12, fade_out=0.02, rms_target=0.22)
    anvil = _shape(
        _fetch("blacksmith-anvil-strike", punch=0.95, size=0.8, grit=0.35, space="hallway", wetness=0.20),
        semi=2.0, fade_in=0.004, fade_out=0.14, rms_target=0.26,
    )
    armor_crack = _shape(_fetch("armor-break-dry-crack-and-scrape", punch=0.95, size=0.8, grit=0.5), rms_target=0.26)
    bone = _shape(_fetch("bone-crunch", punch=0.95, size=0.85, grit=0.5), rms_target=0.26)
    stone_splinter = _shape(
        _fetch("clay-brick-corner-fragments-skipping-across", punch=0.9, size=0.75, grit=0.45),
        dur_sec=0.52, fade_out=0.14, hp_hz=700.0, presence_db=3.0, rms_target=0.22,
    )
    shatter = _shape(
        _fetch("jar-shatter-on-tile", punch=0.9, size=0.75, grit=0.45),
        dur_sec=0.50, fade_out=0.12, hp_hz=900.0, rms_target=0.22,
    )
    sparks = _shape(
        _fetch("spark-shower-across-steel-grating", punch=0.9, size=0.75, grit=0.5),
        dur_sec=0.68, fade_out=0.18, hp_hz=1100.0, rms_target=0.24,
    )
    embers = _shape(
        _fetch("campfire-crackle-loop", grit=0.45),
        start_sec=0.15, dur_sec=0.62, fade_in=0.02, fade_out=0.20, hp_hz=550.0, rms_target=0.20,
    )
    sub = sub_impact(dur=0.48, f0=88.0, f1=42.0, gain=0.80, tau=0.15)
    raw = mix_layers(
        (glint_whip, 0.00, 0.72),
        (glint_scrape, 0.00, 0.65),
        (whistle, 0.01, 0.56),
        (anvil, 0.088, 0.88),
        (armor_crack, 0.090, 0.84),
        (bone, 0.092, 0.82),
        (shatter, 0.098, 0.58),
        (stone_splinter, 0.105, 0.62),
        (sparks, 0.105, 0.68),
        (embers, 0.125, 0.46),
        (sub, 0.088, 0.86),
    )
    return lumina_master_bus(
        raw, peak_db=-3.2, sub_boost_db=5.0, sub_fc=100.0, presence_db=3.8,
        drive=1.55, max_dur=1.20, fade_out=0.08,
    )


def build_hit_enemy() -> np.ndarray:
    # +2 dB leather/flesh strike snap (2.5-4.5 kHz) + ~60 ms natural impact decay + tight 60-110 Hz sub_impact
    slap = _shape(
        _fetch("close-palm-slap-with-wet-tail", punch=0.95, size=0.75, grit=0.4),
        presence_db=5.0, lp_hz=6500.0, rms_target=0.26,
    )
    punch_snap = _shape(
        _fetch("table-tennis-paddle-compact-strike", punch=0.95, size=0.65, grit=0.35),
        dur_sec=0.20, semi=-1.5, fade_out=0.05, hp_hz=900.0, lp_hz=6000.0, presence_db=5.5, rms_target=0.26,
    )
    flesh = _shape(_fetch("flesh-impact", punch=0.95, size=0.8, grit=0.45), rms_target=0.26)
    body_blow = _shape(_fetch("raincoat-sleeve-takes-a-body-blow", punch=0.9, size=0.8, grit=0.4), rms_target=0.24)
    torso = _shape(
        _fetch("dull-torso-hit-followed-by-cloth", punch=0.9, size=0.8, grit=0.4),
        fade_out=0.14, rms_target=0.24,
    )
    cloth_tail = _shape(
        _fetch("light-scout-armor-plate-rustle", punch=0.8, size=0.7, grit=0.3),
        dur_sec=0.34, fade_in=0.02, fade_out=0.14, hp_hz=700.0, lp_hz=5500.0, rms_target=0.18,
    )
    bone = _shape(_fetch("bone-crunch", punch=0.95, size=0.75, grit=0.45), dur_sec=0.38, fade_out=0.08, rms_target=0.24)
    sub = sub_impact(dur=0.30, f0=110.0, f1=55.0, gain=0.72, tau=0.10)
    raw = mix_layers(
        (punch_snap, 0.00, 0.94),
        (slap, 0.002, 0.94),
        (flesh, 0.004, 0.85),
        (body_blow, 0.006, 0.68),
        (bone, 0.012, 0.78),
        (torso, 0.030, 0.80),
        (cloth_tail, 0.070, 0.48),
        (sub, 0.002, 0.72),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=4.4, sub_fc=115.0, presence_db=5.8,
        drive=1.50, trim=False, max_dur=0.46, fade_out=0.09,
    )


def build_hit_shield() -> np.ndarray:
    # Cut -3 dB 250-400 Hz boxiness, boost +4 dB 2.5-5.5 kHz with iron_rim_knock + oak_plank_impact
    iron_rim = _shape(
        _fetch("blacksmith-anvil-strike", punch=0.95, size=0.8, grit=0.35, space="small_room", wetness=0.10),
        dur_sec=0.42, semi=-2.5, fade_in=0.003, fade_out=0.10, presence_db=3.5, rms_target=0.25,
    )
    oak_knock = _shape(
        _fetch("basketball-hardwood-single-dribble", punch=0.95, size=0.8, grit=0.35),
        semi=-3.5, fade_out=0.06, rms_target=0.26,
    )
    oak_mass = _shape(
        _fetch("body-weight-set-on-a-wooden-bench", punch=0.95, size=0.85, grit=0.35),
        semi=-2.0, fade_out=0.07, rms_target=0.24,
    )
    impact_bite = _shape(
        _fetch("blade-checks-on-timber", punch=0.95, size=0.75, grit=0.4),
        semi=-1.0, presence_db=3.5, rms_target=0.24,
    )
    sub = sub_impact(dur=0.32, f0=108.0, f1=46.0, gain=0.74, tau=0.10)
    raw = mix_layers(
        (oak_knock, 0.00, 0.85),
        (iron_rim, 0.002, 0.82),
        (impact_bite, 0.005, 0.70),
        (oak_mass, 0.006, 0.72),
        (sub, 0.002, 0.78),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=4.5, sub_fc=110.0, body_db=-3.2,
        presence_db=4.2, drive=1.50, max_dur=0.68, fade_out=0.045,
    )


def build_hit_slash() -> np.ndarray:
    # Tight 65-110 Hz sub_impact + warm leather/flesh body (150-300 Hz) + longer 3-7 kHz steel-tear ring
    swish = _shape(_fetch("light-blade-swish", punch=0.85, size=0.55, grit=0.2), dur_sec=0.14, fade_out=0.03, rms_target=0.24)
    steel_tear = _shape(
        _fetch("steel-parry-and-release", punch=0.95, size=0.65, grit=0.35, space="small_room", wetness=0.16),
        start_sec=0.015, semi=2.0, fade_in=0.004, fade_out=0.14, hp_hz=900.0, presence_db=3.0, rms_target=0.25,
    )
    blade_edge = _shape(
        _fetch("sharpen-garden-blade", punch=0.85, size=0.6, grit=0.3),
        start_sec=0.04, dur_sec=0.36, semi=1.0, fade_in=0.005, fade_out=0.10, hp_hz=1600.0, rms_target=0.22,
    )
    timber = _shape(_fetch("blade-checks-on-timber", punch=0.9, size=0.65, grit=0.35), rms_target=0.24)
    melon = _shape(_fetch("knife-prop-sinks-into-a-melon", punch=0.95, size=0.75, grit=0.4), rms_target=0.26)
    flesh = _shape(_fetch("flesh-impact", punch=0.95, size=0.8, grit=0.4), semi=-2.0, fade_out=0.05, rms_target=0.25)
    body_blow = _shape(_fetch("raincoat-sleeve-takes-a-body-blow", punch=0.9, size=0.8, grit=0.35), rms_target=0.24)
    sub = sub_impact(dur=0.30, f0=112.0, f1=58.0, gain=0.72, tau=0.10)
    raw = mix_layers(
        (swish, 0.00, 0.56),
        (steel_tear, 0.015, 0.88),
        (blade_edge, 0.018, 0.68),
        (timber, 0.018, 0.70),
        (melon, 0.020, 0.86),
        (flesh, 0.020, 0.80),
        (body_blow, 0.020, 0.65),
        (sub, 0.015, 0.70),
    )
    return lumina_master_bus(
        raw, peak_db=-3.5, sub_boost_db=4.4, sub_fc=115.0, body_db=2.0,
        presence_db=3.8, drive=1.48, trim=False, max_dur=0.62, fade_out=0.07,
    )


def build_hurt() -> np.ndarray:
    # Tight 55-95 Hz gut-punch sub_impact + +3.5 dB 2.5-5 kHz leather-armor buckle jolt + ~120 ms cloth recoil tail
    crack = _shape(_fetch("armor-break-dry-crack-and-scrape", punch=0.95, size=0.75, grit=0.5), presence_db=3.5, rms_target=0.26)
    snap = _shape(_fetch("brittle-double-bone-snap", punch=0.95, size=0.75, grit=0.45), presence_db=3.0, rms_target=0.26)
    flesh = _shape(_fetch("flesh-impact", punch=0.95, size=0.8, grit=0.45), semi=-1.5, fade_out=0.05, rms_target=0.24)
    torso = _shape(_fetch("dull-torso-hit-followed-by-cloth", punch=0.9, size=0.8, grit=0.4), semi=-2.0, fade_out=0.10, rms_target=0.24)
    buckle_zip = _shape(
        _fetch("pulling-waxed-thread-through-leather", punch=0.9, size=0.75, grit=0.4),
        dur_sec=0.30, fade_in=0.005, fade_out=0.08, hp_hz=1200.0, lp_hz=6500.0, presence_db=4.8, rms_target=0.26,
    )
    leather_jolt = _shape(
        _fetch("leather-glove-flex-before-gripping", punch=0.85, size=0.75, grit=0.35),
        dur_sec=0.48, fade_in=0.01, fade_out=0.14, hp_hz=900.0, presence_db=4.0, rms_target=0.24,
    )
    cloth_recoil = _shape(
        _fetch("light-scout-armor-plate-rustle", punch=0.85, size=0.75, grit=0.35),
        dur_sec=0.54, fade_in=0.03, fade_out=0.18, hp_hz=800.0, presence_db=3.5, rms_target=0.24,
    )
    breath_recoil = _shape(
        _fetch("linen-swipe-left", punch=0.8, size=0.75),
        semi=-3.0, fade_in=0.02, fade_out=0.10, lp_hz=3500.0, rms_target=0.18,
    )
    sub = sub_impact(dur=0.30, f0=96.0, f1=48.0, gain=0.74, tau=0.10)
    raw = mix_layers(
        (crack, 0.00, 0.90),
        (flesh, 0.004, 0.74),
        (buckle_zip, 0.010, 0.88),
        (snap, 0.014, 0.84),
        (torso, 0.015, 0.76),
        (leather_jolt, 0.045, 0.78),
        (cloth_recoil, 0.130, 0.72),
        (breath_recoil, 0.190, 0.45),
        (sub, 0.002, 0.74),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=4.5, sub_fc=105.0, presence_db=4.8,
        drive=1.52, trim=False, max_dur=0.72, fade_out=0.09,
    )


def build_slash_swing() -> np.ndarray:
    # Pitch-swept blade air whistle + 180-350 Hz forged-steel blade body mass
    swing = _shape(_fetch("melee-swing", punch=0.85, size=0.75, grit=0.25), semi=-3.0, fade_out=0.04, rms_target=0.26)
    staff = _shape(_fetch("staff-sweep", punch=0.8, size=0.75, grit=0.2), semi=-4.0, fade_out=0.04, rms_target=0.24)
    sleeve = _shape(_fetch("knife-pass-by-the-sleeve", punch=0.85, size=0.7), fade_out=0.04, body_db=2.5, rms_target=0.24)
    swish = _shape(_fetch("light-blade-swish", punch=0.85, size=0.6, grit=0.2), semi=-1.0, fade_out=0.04, rms_target=0.24)
    whistle = _shape(_fetch("duel-air-whistle", punch=0.85, size=0.6, grit=0.2), semi=-2.0, fade_out=0.04, rms_target=0.24)
    edge = _shape(_fetch("glass-edge-whip-cut", punch=0.85, size=0.6), fade_out=0.03, rms_target=0.20)
    sub = sub_impact(dur=0.16, f0=115.0, f1=55.0, gain=0.34, tau=0.045)
    raw = mix_layers(
        (swing, 0.00, 0.86),
        (staff, 0.00, 0.64),
        (sleeve, 0.008, 0.68),
        (swish, 0.020, 0.82),
        (whistle, 0.025, 0.72),
        (edge, 0.035, 0.50),
        (sub, 0.020, 0.42),
    )
    return lumina_master_bus(
        raw, peak_db=-3.8, sub_boost_db=3.2, sub_fc=120.0, body_db=2.8,
        presence_db=2.8, drive=1.42, max_dur=0.50, fade_out=0.03,
    )


def build_victory() -> np.ndarray:
    # Two-beat tactile cadence (RMS ~ -17 dB, ZERO synth/music):
    # Beat 1 (0.00s): proud forged-blade sheath + steel shimmer (3-7 kHz) + lead drum punch
    # Beat 2 (0.22s): resonant war-drum settle + heroic steel halo + banner snap & gold-pouch settle
    sheath_slide = _shape(
        _fetch("sharpen-garden-blade", punch=0.85, size=0.75, grit=0.2),
        start_sec=0.04, dur_sec=0.45, semi=1.0, fade_in=0.015, fade_out=0.12,
        hp_hz=1100.0, lp_hz=7500.0, presence_db=4.0, rms_target=0.26,
    )
    lead_ring = _shape(
        _fetch("steel-parry-and-release", punch=0.9, size=0.8, grit=0.2, space="hallway", wetness=0.24),
        start_sec=0.02, semi=1.5, fade_in=0.012, fade_out=0.24,
        hp_hz=900.0, lp_hz=7800.0, presence_db=3.5, rms_target=0.26,
    )
    lead_drum = _shape(
        _fetch("two-foot-landing", punch=0.9, size=0.85, grit=0.25),
        semi=-2.5, fade_out=0.10, rms_target=0.24,
    )
    sub_beat1 = sub_impact(dur=0.22, f0=96.0, f1=48.0, gain=0.52, tau=0.08)

    banner_snap = _shape(
        _fetch("linen-whip-cut", punch=0.85, size=0.75),
        semi=-1.5, fade_out=0.04, rms_target=0.24,
    )
    war_drum = _shape(
        _fetch("steel-drum-burst", punch=0.95, size=0.9, grit=0.2),
        semi=-4.5, fade_in=0.010, fade_out=0.35, rms_target=0.28,
    )
    boom = _shape(
        _fetch("cinematic-chapter-card-thump", punch=0.95, size=0.9, grit=0.25),
        dur_sec=1.00, fade_in=0.010, fade_out=0.35, rms_target=0.26,
    )
    steel_shimmer = _shape(
        _fetch("blacksmith-anvil-strike", punch=0.85, size=0.85, grit=0.15, space="hallway", wetness=0.28),
        semi=2.5, fade_in=0.014, fade_out=0.32, hp_hz=1400.0, lp_hz=8000.0, presence_db=4.2, rms_target=0.26,
    )
    gold_pouch = _shape(
        _fetch("leather-pouch-closes-over-coins", punch=0.85, size=0.75, grit=0.2),
        fade_in=0.015, fade_out=0.15, hp_hz=800.0, presence_db=3.0, rms_target=0.24,
    )
    coins_settle = _shape(
        _fetch("coins-swept-into-a-purse", punch=0.8, size=0.7, grit=0.15),
        dur_sec=0.55, fade_in=0.03, fade_out=0.18, hp_hz=1100.0, presence_db=2.5, rms_target=0.20,
    )
    sub_beat2 = sub_impact(dur=0.62, f0=90.0, f1=42.0, gain=0.74, tau=0.24)
    raw = mix_layers(
        (sheath_slide, 0.00, 0.88),
        (lead_ring, 0.03, 0.86),
        (lead_drum, 0.03, 0.62),
        (sub_beat1, 0.03, 0.56),
        (banner_snap, 0.21, 0.64),
        (war_drum, 0.23, 0.88),
        (boom, 0.23, 0.78),
        (steel_shimmer, 0.24, 0.84),
        (gold_pouch, 0.44, 0.72),
        (coins_settle, 0.50, 0.52),
        (sub_beat2, 0.23, 0.76),
    )
    return lumina_master_bus(
        raw, peak_db=-3.2, sub_boost_db=3.8, sub_fc=105.0, presence_db=4.4,
        drive=1.68, trim=False, max_dur=1.35, fade_out=0.15,
    )


def build_flare_burst() -> np.ndarray:
    # Softened onset (no dry firework pop) + scorching 250-1200 Hz flame-bloom whoosh + rich 4-8 kHz ember sparkle
    bloom_chimney = _shape(
        _fetch("fire-breathing-up-a-stone-chimney-flames-catching", grit=0.45),
        start_sec=0.12, dur_sec=1.10, fade_in=0.025, fade_out=0.20, hp_hz=220.0, body_db=2.0, rms_target=0.26,
    )
    bloom_brazier = _shape(
        _fetch("fire-in-a-sheltered-outdoor-brazier-flames-catching", grit=0.45),
        start_sec=0.12, dur_sec=1.12, fade_in=0.020, fade_out=0.22, hp_hz=260.0, presence_db=3.0, rms_target=0.26,
    )
    flare_cinders = _shape(
        _fetch("cinematic-petrol-flare-and-falling-cinders", punch=0.9, size=0.85, grit=0.45),
        start_sec=0.06, dur_sec=1.18, fade_in=0.018, fade_out=0.20, hp_hz=240.0, presence_db=4.0, rms_target=0.26,
    )
    soft_blast = _shape(
        _fetch("compact-blast", punch=0.9, size=0.85, grit=0.4),
        dur_sec=0.90, fade_in=0.018, fade_out=0.18, rms_target=0.20,
    )
    sparks = _shape(
        _fetch("spark-shower-across-steel-grating", punch=0.9, size=0.75, grit=0.5),
        dur_sec=0.85, fade_in=0.010, fade_out=0.18, hp_hz=1200.0, presence_db=4.0, rms_target=0.26,
    )
    crackle = _shape(
        _fetch("campfire-crackle-loop", grit=0.5),
        start_sec=0.20, dur_sec=1.12, fade_in=0.025, fade_out=0.24, hp_hz=550.0, presence_db=4.5, rms_target=0.26,
    )
    sub = sub_impact(dur=0.46, f0=116.0, f1=34.0, gain=0.64, tau=0.14)
    raw = mix_layers(
        (soft_blast, 0.00, 0.44),
        (bloom_chimney, 0.00, 0.85),
        (bloom_brazier, 0.005, 0.82),
        (flare_cinders, 0.010, 0.88),
        (sparks, 0.025, 0.82),
        (crackle, 0.040, 0.84),
        (sub, 0.008, 0.72),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=3.8, sub_fc=115.0, presence_db=4.0,
        drive=1.45, max_dur=1.30, fade_out=0.07,
    )


def build_flare_launch() -> np.ndarray:
    # Sharp spark-ignite + leather snap (+3.5 dB 2.5-6 kHz) -> bright rising fire-streak + tighter 60-100 Hz punch
    spark_ignite = _shape(
        _fetch("spark-shower-across-steel-grating", punch=0.9, size=0.7, grit=0.45),
        dur_sec=0.35, fade_out=0.10, hp_hz=1500.0, lp_hz=8500.0, presence_db=4.8, rms_target=0.26,
    )
    leather_snap = _shape(
        _fetch("pulling-waxed-thread-through-leather", punch=0.9, size=0.7, grit=0.35),
        dur_sec=0.16, fade_out=0.04, hp_hz=1100.0, presence_db=4.2, rms_target=0.25,
    )
    sling_whip = _shape(
        _fetch("linen-whip-cut", punch=0.85, size=0.7),
        fade_out=0.03, hp_hz=800.0, presence_db=3.5, rms_target=0.24,
    )
    fire_jet = _shape(
        _fetch("fire-in-a-sheltered-outdoor-brazier-flames-catching", grit=0.45),
        start_sec=0.14, dur_sec=0.76, fade_in=0.018, fade_out=0.16, curve=0.8,
        hp_hz=360.0, presence_db=4.5, rms_target=0.26,
    )
    flare_rush = _shape(
        _fetch("cinematic-petrol-flare-and-falling-cinders", punch=0.9, size=0.75, grit=0.45),
        start_sec=0.12, dur_sec=0.76, fade_in=0.018, fade_out=0.16,
        hp_hz=420.0, presence_db=5.0, rms_target=0.26,
    )
    crackle = _shape(
        _fetch("campfire-crackle-loop", grit=0.5),
        start_sec=0.15, dur_sec=0.72, fade_in=0.015, fade_out=0.14,
        hp_hz=900.0, presence_db=5.0, rms_target=0.26,
    )
    sub = sub_impact(dur=0.25, f0=100.0, f1=55.0, gain=0.78, tau=0.08)
    raw = mix_layers(
        (spark_ignite, 0.00, 0.82),
        (leather_snap, 0.00, 0.76),
        (sling_whip, 0.002, 0.72),
        (fire_jet, 0.015, 0.88),
        (flare_rush, 0.025, 0.88),
        (crackle, 0.025, 0.86),
        (sub, 0.005, 0.82),
    )
    return lumina_master_bus(
        raw, peak_db=-3.4, sub_boost_db=4.4, sub_fc=108.0, presence_db=4.8,
        drive=1.46, max_dur=0.86, fade_out=0.05,
    )


BUILDERS = {
    "battle_start": build_battle_start,
    "block": build_block,
    "charge_shield": build_charge_shield,
    "charge_shield_crit": build_charge_shield_crit,
    "crit_axe": build_crit_axe,
    "crit_shield": build_crit_shield,
    "defeat": build_defeat,
    "enemy_appear": build_enemy_appear,
    "hit_axe": build_hit_axe,
    "hit_crit": build_hit_crit,
    "hit_enemy": build_hit_enemy,
    "hit_shield": build_hit_shield,
    "hit_slash": build_hit_slash,
    "hurt": build_hurt,
    "slash_swing": build_slash_swing,
    "victory": build_victory,
    "flare_burst": build_flare_burst,
    "flare_launch": build_flare_launch,
}


def main() -> None:
    t0 = time.time()
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(TMP_DIR, exist_ok=True)

    _ = (render_organic_spec, search_organic)

    print(f"Generating {len(CLIP_NAMES)} pure organic combat clips -> {OUT_DIR}")
    for name in CLIP_NAMES:
        y = BUILDERS[name]()
        out_path = os.path.join(OUT_DIR, f"{name}.wav")
        save_wav(out_path, y, sr=SR)
        chk = audio_check(y, sr=SR)
        status = "OK" if chk["ok"] else f"FAIL({chk})"
        print(
            f"  {name:20s} | {status} | dur={chk['dur']:.3f}s | "
            f"pk={chk['peak_db']:.1f}dB | rms={chk['rms_db']:.1f}dB | "
            f"sub={chk['sub_pct']:.1f}% | pres={chk['presence_pct']:.1f}%"
        )
        if not chk["ok"]:
            raise RuntimeError(f"Audio check failed for {name}: {chk}")

    reel_info = build_audition_reel(OUT_DIR, CLIP_NAMES, REEL_WAV, REEL_TXT, gap_sec=0.35, sr=SR)
    elapsed = time.time() - t0
    print(f"\nBuilt reel: {REEL_WAV} ({reel_info['total_dur']:.2f}s, {reel_info['clip_count']} clips) in {elapsed:.1f}s")
    print(f"Manifest:   {REEL_TXT}")
    print(f"Unique Lumina organic renders used: {len({k[0] for k in _CACHE})}")


if __name__ == "__main__":
    main()
