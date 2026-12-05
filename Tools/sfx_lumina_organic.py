"""Hard-Blocklisted Pure Organic/Fantasy Lumina SFX Wrapper (Plan B).

Wraps `sfx_lumina_master.py` and raises ValueError immediately if ANY banned mechanical,
industrial, gun, sci-fi, airlock, ratchet, steel-drawer, keyboard, or vending-machine recipe
is requested. Ensures 100% dark-fantasy / tabletop-organic sound design.
"""
from __future__ import annotations

import json
import os
import sys
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sfx_lumina_master as _m

SR = _m.SR
LUMINA_DIR = _m.LUMINA_DIR
load_wav = _m.load_wav
save_wav = _m.save_wav
mix_layers = _m.mix_layers
trim_dry = _m.trim_dry
pitch_shift_resample = _m.pitch_shift_resample
spectral_bands = _m.spectral_bands
audio_check = _m.audio_check
build_audition_reel = _m.build_audition_reel
lumina_master_bus = _m.lumina_master_bus
sub_impact = _m.sub_impact
sub_riser = _m.sub_riser

BANNED_TOKENS = [
    "airlock",
    "habitat",
    "revolver",
    "cylinder",
    "gun",
    "rifle",
    "cannon",
    "missile",
    "launcher",
    "ratchet",
    "clamp",
    "workbench",
    "clockwork",
    "hatch",
    "steel-drawer",
    "drawer",
    "keyboard",
    "mouse",
    "trackpad",
    "shutter",
    "camera",
    "capacitor",
    "engine",
    "diesel",
    "car-",
    "truck",
    "aircraft",
    "turboprop",
    "helicopter",
    "turbine",
    "motor",
    "elevator",
    "tractor",
    "garage",
    "telephone",
    "printer",
    "binder",
    "arcade-",
    "magnetic",
    "bolt-retract",
    "overcentre",
    "deadbolt",
    "key-turn",
    "door-chain",
    "industrial",
    "factory",
    "hydraulic",
    "servo",
    "pneumatic",
    "radar-console",
    "checkpoint-gate",
    "spent-brass",
    "panel-latch",
    "panel-reveal",
    "pull-away",
    "brushed-metal",
    "celluloid",
    "coin-counter",
    "product-reveal",
    "title-rise",
    "match-cut",
    "page-wipe",
    "zoom-out",
    "short-zoom",
    "stylus",
    "tablet",
    "phone",
    "zip-",
    "mechanical-ui",
    "microswitch",
    "keypad",
    "energy-blade",
    "energy-shield",
    "beam-cutter",
    "sedan",
    "hatchback",
    "crawler",
    "sprocket",
    "tailgate",
    "cockpit",
    "airframe",
    "commuter",
    "propulsion",
    "rocket",
    "console",
    "toggle-engage",
    "accordion-panel",
    "loading-shutter",
    "heavy-metal-door",
    "small-door-latch",
    "alarm",
    "siren",
    "air-pulse-prop",
    "scanner",
    "telemetry",
    "relay",
    "solenoid",
    "actuator",
    "machinery",
    "gearbox",
    "crank",
    "winch"
]

# Explicit fantasy/organic allowlist override for clean recipes whose category label happens to be Sci-Fi & UI
EXPLICIT_ORGANIC_ALLOW = {
    "wooden-rune-select",
    "map-table-pin-hover",
    "map-table-marker-plant",
    "crystal-pickup-tick",
    "blink-teleport",
    "quest-accepted-chime",
    "quest-completed-chime",
    "settings-tab-walnut-detent",
    "settings-subtab-porcelain-tip",
    "settings-toggle-off-cork",
    "settings-focus-felt-tick",
    "wooden-chest-latch-release",
    "bright-energy-impact-on-armor",
    "steel-parry-and-release",
    "parry-confirmed-by-a-sharp-stop",
    "armor-chip-confirms-contact",
    "blacksmith-anvil-strike",
    "close-concussion-wave",
    "compact-blast",
    "spark-shower-across-steel-grating",
    "cinematic-petrol-flare-and-falling-cinders",
    "low-sweep-into-black",
    "ceramic-cup-catches-a-spoon",
    "porcelain-lid-skitter",
    "coin-pickup-chime",
    "coin-pile-drop",
    "coins-swept-into-a-purse",
    "leather-pouch-closes-over-coins",
    "empty-coin-pouch-shakes-flat",
}

_CATALOG_MAP = None


def _get_catalog():
    global _CATALOG_MAP
    if _CATALOG_MAP is None:
        cat = json.load(open(os.path.join(LUMINA_DIR, "catalog.json"), encoding="utf-8"))
        _CATALOG_MAP = {s["id"]: s for s in cat["sounds"]}
    return _CATALOG_MAP


def is_allowed_organic(recipe_id: str) -> tuple[bool, str]:
    rid = str(recipe_id).strip().lower()
    if rid in EXPLICIT_ORGANIC_ALLOW:
        return True, ""
    cat = _get_catalog()
    entry = cat.get(recipe_id) or cat.get(rid)
    if entry is None:
        return False, f"Unknown Lumina recipe id: {recipe_id}"
    blob = " ".join([
        entry.get("id", ""),
        entry.get("name", ""),
        entry.get("collection", ""),
        " ".join(entry.get("tags", [])),
    ]).lower()
    for tok in BANNED_TOKENS:
        if tok in blob:
            return False, f"BANNED mechanical/sci-fi token {tok!r} in recipe {recipe_id!r}"
    if entry.get("category", "") in ("Vehicles & Engines", "Aircraft", "Missiles"):
        return False, f"BANNED category {entry.get('category')!r} on recipe {recipe_id!r}"
    return True, ""


def validate_organic_id(recipe_id: str) -> None:
    ok, reason = is_allowed_organic(recipe_id)
    if not ok:
        raise ValueError(reason)


def search_organic(words, limit: int = 20) -> list[dict]:
    if isinstance(words, str):
        words = words.lower().split()
    else:
        words = [w.lower() for w in words]
    out = []
    for rid, s in _get_catalog().items():
        ok, _ = is_allowed_organic(rid)
        if not ok:
            continue
        blob = (rid + " " + s.get("name", "") + " " + " ".join(s.get("tags", []))).lower()
        score = sum(1 for w in words if w in blob)
        if score > 0:
            out.append((score, s))
    out.sort(key=lambda x: (-x[0], x[1]["id"]))
    return [s for _, s in out[:limit]]


def render_organic(recipe_id: str, *args, **kwargs) -> np.ndarray:
    validate_organic_id(recipe_id)
    return _m.render_lumina(recipe_id, *args, **kwargs)


def render_organic_spec(spec_dict: dict, tmp_dir: str) -> np.ndarray:
    for layer in spec_dict.get("layers", []):
        if "id" in layer:
            validate_organic_id(layer["id"])
    return _m.render_lumina_spec(spec_dict, tmp_dir)
