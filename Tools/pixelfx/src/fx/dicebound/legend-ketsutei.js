// DICE BOUND Tier-4 LEGENDARY Axe 「血帝廻天」 (Blood Emperor's Heaven-Turning Revolution) — Rework Take 10
// Heavy, brutal, clutter-free anime finisher impact (`太く・重く・2コマ衝撃波で叩き潰す洗練インパクト`):
//   - Normal (`crit: false`, climax f1 = 0.0271s): 『廻天・血輪斬』
//     f0: Fast 125° lower-left upward ignition sweep + crisp tip glint.
//     f1: Thick 282° Imperial Blood-Wheel (`W = 28`, bold dark-iron bevel + rich crimson + blazing `#e4def9` rim)
//         + wide bold ground-cleave pressure wave (`±155px` at FEET) + tall heavy upward blood-fang crescent
//         with dark-iron shadow groove + 8 dynamic sculptural triangular shards launching cleanly behind the flash.
//     f2: Visceral recoil weight — bold crimson-white floor shockwave ellipse (`thick = 4.4`) + hollow
//         crimson-rimmed vertical tear scar + flying sculptural shards -> f3..f9 clean fade into `landing-dust.js`.
//   - Crit (`crit: true`, climax f6 = 0.1625s): 『血帝廻天・極 — 紅月反転・天地両断』
//     f0..f5: Crisp twin spinning blood-moon scythe convergence (`廻天輪`) + inward spiral ribbons -> f5 lock glint.
//     f6: Monumental Twin Imperial X-Wheels (`W = 25 / 19`, deep `#1a1821` grooves + bold crimson curtains)
//         + colossal 『天地両断』 guillotine diagonal cleave (`halfW = 13.5`) with stark `#1a1821` center void-crack
//         fused with huge 4-point Imperial Diamond Cross-Flash + wide ground-splitting shock-flare (`±185px`)
//         + 12 dynamic sculptural breakaway shards (zero tiny lightning zigzags, zero urchin spikes).
//     f7: Heavy recoil / spatial rupture (`空間断層`: wide `#1a1821` void trench framed by razor `#e4def9`/`#af1d2d`
//         severed edges + perpendicular pressure-ticks) + thick (`5.4px`) crimson-white concentric shock-ring
//         + flying sculptural shards -> f8..f15 echo rings & `点間引き` scars into `slam-impact.js`.
import { Rng, clamp, smooth, ease, noise2, rand, hex, TAU, WHITE } from "../../core/index.js";
import { makeCracks } from "../impacts/_lib.js";

export const meta = {
  name: "Ketsutei Kaiten (DICE BOUND Legendary Axe)",
  desc: "Blood Emperor's Heaven-Turning Revolution: heavy bold blood-wheel + wide ground cleave & sculptural shards on normal, and twin-crescent windup into monumental X-wheels, void-split diagonal guillotine cleave, 4-point cross-flash, and heavy spatial-rupture recoil on crit.",
  tags: ["dicebound", "player", "legend", "axe", "wheel", "one-shot"],
  size: [240, 180],
  origin: [120, 140],
  duration: 1.15,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#1a1821", "#43404f", "#690612", "#8d0e1c", "#af1d2d", "#c4b7f0", "#e4def9"],
    sparks: ["#e4def9", "#c4b7f0", "#af1d2d", "#8d0e1c"],
    crit: false,
    flow: 2.5,
    seed: 19,
  },
};

// Luminance-calibrated ink colors mapping 1-to-1 onto lcd_frames.mjs 6-step `ketsutei` RAMP:
// RAMP = ["#1a1821", "#690612", "#8d0e1c", "#af1d2d", "#c4b7f0", "#e4def9"]
const K0 = hex("#120c14"); // lum ~0.058 -> step 0 (#1a1821 dark iron)
const K1 = hex("#7a101c"); // lum ~0.192 -> step 1 (#690612 dark blood)
const K2 = hex("#d02e3a"); // lum ~0.376 -> step 2 (#8d0e1c deep blood)
const K3 = hex("#ff5a64"); // lum ~0.551 -> step 3 (#af1d2d vivid crimson)
const K4 = hex("#c8bdf4"); // lum ~0.779 -> step 4 (#c4b7f0 pale violet-silver)
const K5 = WHITE;          // lum  1.000 -> step 5 (#e4def9 bright violet-white)

function onEllipse(s, r, a) {
  const sy = s.ry / s.rx;
  const lx = Math.cos(a) * r;
  const ly = Math.sin(a) * r * sy;
  const c = Math.cos(s.rot), sn = Math.sin(s.rot);
  return [s.cx + lx * c - ly * sn, s.cy + lx * sn + ly * c];
}

// 4x4 Bayer dithered crimson dusk air-wash confined safely around Tofu
function duskAirWash(p, cx, cy, rx, ry, k, peakA = 0.28) {
  if (k <= 0.02) return;
  for (let y = Math.floor(cy - ry); y <= Math.ceil(cy + ry); y += 2) {
    const vy = 1 - Math.abs((y - cy) / ry);
    if (vy <= 0) continue;
    for (let x = Math.floor(cx - rx) + (y & 2 ? 1 : 0); x <= Math.ceil(cx + rx); x += 2) {
      const vx = 1 - Math.abs((x - cx) / rx);
      if (vx <= 0) continue;
      const d = Math.hypot(1 - vx, 1 - vy);
      const a = k * Math.pow(vx * vy, 0.72) * peakA;
      if (a > 0.05) p.dot(x, y, d < 0.45 ? K2 : K1, a);
    }
  }
}

// Heavy Imperial tilted elliptical blood-wheel crescent + subtle Bayer mist wake + dot-thinning trace
function drawBloodWheel(p, s, t, flow = 2.5, opts = {}) {
  const u = t - s.t0;
  if (u < 0) return;
  const life = s.sweep + s.hold + s.trail;
  const head = ease.outExpo(clamp(u / s.sweep));
  const tail = smooth(s.sweep + s.hold, life, u);
  const age = clamp(u / life);
  const thick = u < s.sweep + s.hold;
  const snapF = clamp((u - s.sweep - s.hold) / (s.snapDur ?? 0.022), 0, 1);
  const endTaper = 1 - smooth(0.42, 1, tail) * 0.76;
  const wNow = thick ? s.W : s.W * (1 - snapF * (s.snapCut ?? 0.78)) * endTaper;

  const span = s.span;
  const dir = s.dir;
  const ta = s.a0 + dir * span * tail;
  const absL = span * (head - tail);
  const sy = s.ry / s.rx;
  const c = Math.cos(s.rot), sn = Math.sin(s.rot);
  const bx = Math.hypot(s.rx * c, s.ry * sn) + 4;
  const by = Math.hypot(s.rx * sn, s.ry * c) + 4;
  const mistPad = thick ? (opts.mist ?? 6) : (opts.mist ?? 6) * 0.30 * (1 - age);

  if (tail < 1 && absL > 0.02 && wNow >= 0.35) {
    p.shade(s.cx - bx - mistPad, s.cy - by - mistPad, s.cx + bx + mistPad, s.cy + by + mistPad, (x, y, out) => {
      const dx = x - s.cx, dy = y - s.cy;
      const lx = dx * c + dy * sn;
      const ly = (-dx * sn + dy * c) / sy;
      const r = Math.hypot(lx, ly);
      const rOut = s.rx;
      if (r > rOut + mistPad || r < rOut - wNow - 1.5) return;

      let uu = (dir * (Math.atan2(ly, lx) - ta)) % TAU;
      if (uu < 0) uu += TAU;
      if (uu > absL) return;

      const v = uu / absL;
      const w = wNow * Math.pow(Math.sin(Math.PI * Math.pow(v, 1.30)), 0.52);
      if (w < 0.35) return;

      // Subtle 4x4 Bayer crimson mist wake along outer rim
      if (r > rOut + 0.35) {
        if (mistPad <= 0.5 || v < 0.08 || v > 0.90) return;
        const dm = (r - rOut) / mistPad;
        const mTurb = noise2(uu * s.rx * 0.055 * flow - age * 10, r * 0.42 * flow, s.seed ?? 31);
        if (mTurb < -0.18 + dm * 0.68) return;
        const ma = (1 - dm) * Math.sin(Math.PI * v) * (thick ? 0.60 : 0.24 * (1 - age));
        if (ma < 0.08) return;
        out.c = dm < 0.34 && mTurb > 0.22 ? K3 : dm < 0.68 ? K2 : K1;
        out.a = ma;
        return;
      }

      const q = (rOut - r) / w;
      if (q < 0 || q > 1) return;

      const strand = noise2(uu * s.rx * 0.042 * flow - age * 11, r * 0.36 * flow, s.seed ?? 31);
      if (thick) {
        // Bold 6-tone halberd cross-section: blazing `#e4def9` rim -> `#c4b7f0` bevel -> rich `#af1d2d`/`#8d0e1c` curtain -> deep `#1a1821` dark-iron inner spine
        if (q < 0.14) {
          out.c = K5;
          out.l = K5;
          out.k = 0.62;
        } else if (q < 0.27) {
          out.c = strand < -0.56 ? K3 : K4;
          out.l = K4;
          out.k = 0.28;
        } else if (q < 0.58) {
          out.c = strand > 0.58 ? K4 : strand < -0.46 ? K2 : K3;
        } else if (q < 0.78) {
          out.c = strand > 0.52 ? K3 : strand < -0.50 ? K1 : K2;
        } else {
          const iq = (q - 0.78) / 0.22;
          out.c = iq > 0.28 ? K0 : K1;
        }
        out.a = Math.min(1, v / 0.11);
      } else {
        // Weighty crimson-and-iron recoil band before thinning into orbital trace
        if (q < 0.25) {
          out.c = age < 0.36 ? K5 : K4;
          out.l = K4;
          out.k = age < 0.36 ? 0.32 : 0.12;
        } else if (q < 0.72) {
          out.c = age < 0.44 ? K3 : K2;
        } else {
          out.c = age < 0.35 ? K0 : K1;
        }
        out.a = Math.min(1, v / 0.16) * (1 - smooth(0.60, 1, age) * 0.68);
      }
    });

    const rimSteps = Math.max(8, Math.ceil(absL * 14));
    for (let i = 0; i < rimSteps; i++) {
      const f0 = i / rimSteps, f1 = (i + 1) / rimSteps;
      const [x0, y0] = onEllipse(s, s.rx - 0.6, ta + dir * absL * f0);
      const [x1, y1] = onEllipse(s, s.rx - 0.6, ta + dir * absL * f1);
      const lead = Math.min(1, f1 * 2.1) * (thick ? 1 : 0.38 * (1 - age));
      if (lead > 0.06) p.glowLine(x0, y0, x1, y1, thick ? 2.4 : 1.4, K4, 0.28 * lead);
    }
  }

  // Dot-thinning (`点間引き`) orbital trace along swept arc
  const f = clamp((u - s.sweep - s.hold) / (s.trail + (s.traceFade ?? 0.13)));
  if (tail > 0.02 && f < 0.96) {
    const baseStep = 1.45 / Math.max(8, s.rx);
    const uStart = span * tail * smooth(0.18, 0.95, f) * 0.78;
    for (let idx = 0; ; idx++) {
      const uu = idx * baseStep;
      if (uu > span * tail) break;
      if (uu < uStart) continue;
      const h = (((idx * 2654435761 + (s.seed ?? 19) * 97) >>> 0) % 1000) / 1000;
      const pos = uu / span;
      const keep = 0.22 + 0.78 * pos;
      if (h < Math.pow(f, 0.84) / keep) continue;
      const [x, y] = onEllipse(s, s.rx - 0.5, s.a0 + dir * uu);
      const col = f < 0.38 ? K5 : f < 0.66 ? K4 : f < 0.85 ? K3 : K2;
      p.dot(x, y, col, Math.max(0.28, (1 - f * 0.62) * (0.48 + 0.52 * pos)));
    }
  }
}

// Sharp tapered diamond cross-glint for windup/tip accents
function drawImperialCrossGlint(p, cx, cy, rx, ry, rot, k) {
  if (k <= 0.02 || rx < 2) return;
  const c = Math.cos(rot), sn = Math.sin(rot);
  const b = Math.max(rx, ry) * 1.45 + 2;
  p.shade(cx - b, cy - b, cx + b, cy + b, (x, y, out) => {
    const dx = x - cx, dy = y - cy;
    const lx = (dx * c + dy * sn) / rx;
    const ly = (-dx * sn + dy * c) / ry;
    const q1 = Math.pow(Math.abs(lx), 0.50) + Math.pow(Math.abs(ly), 0.50);
    const q2 = Math.pow(Math.abs(ly * 1.35), 0.50) + Math.pow(Math.abs(lx * 1.35), 0.50);
    const q = Math.min(q1, q2);
    if (q > 1) return;
    out.c = q < 0.34 ? K5 : q < 0.60 ? K4 : q < 0.84 ? K3 : K2;
    out.a = k * (q < 0.74 ? 1 : (1 - q) / 0.26);
  });
  const arm = rx * 1.35;
  p.line(cx - c * arm, cy - sn * arm, cx + c * arm, cy + sn * arm, K5, 0.94 * k);
  p.line(cx + sn * arm * 0.72, cy - c * arm * 0.72, cx - sn * arm * 0.72, cy + c * arm * 0.72, K4, 0.86 * k);
}

// Bold, wide horizontal ground-cleave pressure wave at FEET=(0,0) (`±155px` norm / `±185px` crit)
function drawFloorCleaveFlare(p, cx, cy, rx, ry, k) {
  if (k <= 0.02 || rx < 3) return;
  const padX = rx * 1.15 + 2;
  const padY = ry + 3;
  p.shade(cx - padX, cy - padY, cx + padX, cy + padY, (x, y, out) => {
    const dx = x - cx, dy = y - cy;
    const q = Math.pow(Math.abs(dx / rx), 0.45) + Math.pow(Math.abs(dy / ry), 0.68);
    if (q > 1) return;
    if (q < 0.45) {
      out.c = K5;
      out.l = K5;
      out.k = 0.88 * k;
    } else if (q < 0.66) {
      out.c = K4;
      out.l = K4;
      out.k = 0.36 * k;
    } else if (q < 0.89) {
      out.c = q < 0.81 ? K3 : K2;
    } else {
      out.c = K0;
    }
    out.a = k * (q < 0.90 ? 1 : (1 - q) / 0.10);
  });
  p.line(cx - rx * 1.13, cy, cx + rx * 1.13, cy, K5, k);
}

// Heavy upward-ripping blood-fang crescent from FEET with crisp dark-iron shadow groove (Norm f1)
function drawUpwardCrescentLance(p, x0, y0, x1, y1, bend, halfW, k) {
  if (k <= 0.02 || halfW < 0.4) return;
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy) || 1;
  const ux = dx / L, uy = dy / L, nx = -uy, ny = ux;
  const pad = halfW + Math.abs(bend) + 4;
  p.shade(
    Math.min(x0, x1) - pad, Math.min(y0, y1) - pad,
    Math.max(x0, x1) + pad, Math.max(y0, y1) + pad,
    (x, y, out) => {
      const px = x - x0, py = y - y0;
      const along = px * ux + py * uy;
      if (along < 0 || along > L) return;
      const t = along / L;
      const arch = Math.sin(Math.PI * t) * bend;
      const side = (px * nx + py * ny) - arch;
      const w = halfW * Math.pow(Math.sin(Math.PI * Math.pow(t, 0.66)), 0.58);
      if (w < 0.35) return;
      const q = side / w;
      if (q < -1.08 || q > 0.86) return;
      if (q > 0.14) {
        out.c = K5;
        out.l = K5;
        out.k = 0.82 * k;
      } else if (q > -0.18) {
        out.c = K4;
        out.l = K4;
        out.k = 0.32 * k;
      } else if (q > -0.58) {
        out.c = K3;
      } else if (q > -0.74) {
        out.c = K2;
      } else {
        out.c = K0;
      }
      out.a = k * Math.min(1, t / 0.05) * Math.min(1, (1 - t) / 0.09);
    }
  );
}

// Hollow crimson-rimmed vertical tear scar for Norm f2 recoil
function drawHollowTearScar(p, x0, y0, x1, y1, bend, halfW, k) {
  if (k <= 0.02 || halfW < 0.5) return;
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy) || 1;
  const ux = dx / L, uy = dy / L, nx = -uy, ny = ux;
  const pad = halfW + Math.abs(bend) + 3;
  p.shade(
    Math.min(x0, x1) - pad, Math.min(y0, y1) - pad,
    Math.max(x0, x1) + pad, Math.max(y0, y1) + pad,
    (x, y, out) => {
      const px = x - x0, py = y - y0;
      const along = px * ux + py * uy;
      if (along < 0 || along > L) return;
      const t = along / L;
      const arch = Math.sin(Math.PI * t) * bend;
      const side = (px * nx + py * ny) - arch;
      const w = halfW * Math.pow(Math.sin(Math.PI * t), 0.62);
      if (w < 0.35) return;
      const ad = Math.abs(side) / w;
      if (ad > 1) return;
      if (ad < 0.42) {
        out.c = K0;
      } else if (ad < 0.64) {
        out.c = K5;
        out.l = K4;
        out.k = 0.52 * k;
      } else if (ad < 0.86) {
        out.c = K3;
      } else {
        out.c = K2;
      }
      out.a = k * Math.min(1, t / 0.08) * Math.min(1, (1 - t) / 0.10);
    }
  );
}

// Unified Crit f6 Climax Silhouette:
//   - Colossal 『天地両断』 diagonal guillotine cleave (`halfW = 13.5`) with stark `#1a1821` center void-crack
//   - Monumental 4-Point Imperial Diamond Cross-Flash (`十字星芒`, wide blazing heart + long crisp arms)
function drawEclipseCleaveAndCrossFlash(p, x0, y0, x1, y1, halfW, sx, sy, rx, ry, k) {
  if (k <= 0.02) return;
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy) || 1;
  const ux = dx / L, uy = dy / L, nx = -uy, ny = ux;
  const pad = halfW + 4;
  const minX = Math.min(x0 - pad, x1 - pad, sx - rx * 1.06 - 3);
  const maxX = Math.max(x0 + pad, x1 + pad, sx + rx * 1.06 + 3);
  const minY = Math.min(y0 - pad, y1 - pad, sy - ry * 1.06 - 3);
  const maxY = Math.max(y0 + pad, y1 + pad, sy + ry * 1.06 + 3);

  p.shade(minX, minY, maxX, maxY, (x, y, out) => {
    let qBeam = 99, voidSplit = false;
    const px = x - x0, py = y - y0;
    const along = px * ux + py * uy;
    if (along >= 0 && along <= L) {
      const t = along / L;
      const endFade = Math.min(1, t / 0.045) * Math.min(1, (1 - t) / 0.045);
      const w = halfW * Math.pow(Math.sin(Math.PI * t), 0.54);
      if (w >= 0.30 && endFade > 0.05) {
        const ad = Math.abs(px * nx + py * ny) / w;
        if (ad <= 1) {
          qBeam = ad / Math.max(0.25, endFade);
          // Stark `#1a1821` dark-iron inner void-crack tearing down the diagonal centerline
          const crackW = t > 0.06 && t < 0.94 ? 0.16 * Math.pow(Math.sin(Math.PI * t), 0.72) : 0;
          if (ad < crackW) voidSplit = true;
        }
      }
    }

    const ax = Math.abs(x - sx), ay = Math.abs(y - sy);
    let qStar = 99;
    if (ax <= rx * 1.04 && ay <= ry * 1.04) {
      // Wide, clean 4-point Imperial Diamond Cross-Flash arms that punch out cleanly beyond the diagonal cleave
      const qH = Math.pow(ax / rx, 0.48) + Math.pow(ay / (ry * 0.28), 0.62);
      const qV = Math.pow(ay / ry, 0.48) + Math.pow(ax / (rx * 0.18), 0.62);
      const qC = ax / (rx * 0.34) + ay / (ry * 0.44);
      qStar = Math.min(qH, qV, qC);
    }

    const q = Math.min(qBeam, qStar);
    if (q > 1) return;

    if (voidSplit) {
      out.c = K0;
    } else if (q < 0.44) {
      out.c = K5;
      out.l = K5;
      out.k = 0.92 * k;
    } else if (q < 0.67) {
      out.c = K4;
      out.l = K4;
      out.k = 0.38 * k;
    } else if (q < 0.89) {
      out.c = q < 0.80 ? K3 : K2;
    } else {
      out.c = K0;
    }
    out.a = k;
  });

  // Clean horizontal & vertical tip highlights stopping outside the diagonal void-crack
  p.line(sx - rx * 1.02, sy, sx - 10, sy, K5, k);
  p.line(sx + 10, sy, sx + rx * 1.02, sy, K5, k);
  p.line(sx, sy - ry * 1.01, sx, sy - 9, K5, k);
  p.line(sx, sy + 9, sx, sy + ry * 1.01, K5, k);
}

// Crit f7 Heavy Spatial Rupture (`空間断層`): wide `#1a1821` void trench framed by razor `#e4def9`/`#af1d2d` severed walls + crisp perpendicular pressure-ticks
function drawSpatialRupture(p, x0, y0, x1, y1, halfW, k) {
  if (k <= 0.02 || halfW < 0.5) return;
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy) || 1;
  const ux = dx / L, uy = dy / L, nx = -uy, ny = ux;
  const pad = halfW + 8;
  p.shade(
    Math.min(x0, x1) - pad, Math.min(y0, y1) - pad,
    Math.max(x0, x1) + pad, Math.max(y0, y1) + pad,
    (x, y, out) => {
      const px = x - x0, py = y - y0;
      const along = px * ux + py * uy;
      if (along < 0 || along > L) return;
      const t = along / L;
      const w = halfW * Math.pow(Math.sin(Math.PI * t), 0.58);
      if (w < 0.35) return;
      const ad = Math.abs(px * nx + py * ny) / w;
      if (ad > 1) return;
      if (ad < 0.46) {
        out.c = K0;
      } else if (ad < 0.65) {
        out.c = K5;
        out.l = K5;
        out.k = 0.72 * k;
      } else if (ad < 0.80) {
        out.c = K4;
      } else {
        out.c = ad < 0.92 ? K3 : K2;
      }
      out.a = k * Math.min(1, t / 0.05) * Math.min(1, (1 - t) / 0.05);
    }
  );

  // Crisp perpendicular pressure-ticks spaced rhythmically along the severed spatial walls
  const ticks = 9;
  for (let i = 0; i < ticks; i++) {
    const t = 0.14 + (i / (ticks - 1)) * 0.72;
    const env = Math.sin(Math.PI * t);
    const w = halfW * Math.pow(env, 0.58);
    const bx = x0 + dx * t, by = y0 + dy * t;
    const tickLen = (3.4 + 3.2 * env) * k;
    for (const sgn of [-1, 1]) {
      const sx = bx + nx * sgn * w * 0.64;
      const sy = by + ny * sgn * w * 0.64;
      const ex = bx + nx * sgn * (w * 0.88 + tickLen);
      const ey = by + ny * sgn * (w * 0.88 + tickLen);
      p.line(sx, sy, ex, ey, i % 2 === 0 ? K5 : K4, 0.92 * k);
    }
  }
}

// Thick, bold crimson-white concentric shock-ring (`衝撃の血輪`) for visceral f2 / f7 recoil
function drawThickShockRing(p, cx, cy, rx, ry, rot, thick, dotFade, k, seed = 89) {
  if (k <= 0.02 || thick < 0.4) return;
  const sy = ry / rx;
  const c = Math.cos(rot), sn = Math.sin(rot);
  const bx = Math.hypot(rx * c, ry * sn) + thick + 3;
  const by = Math.hypot(rx * sn, ry * c) + thick + 3;
  p.shade(cx - bx, cy - by, cx + bx, cy + by, (x, y, out) => {
    const dx = x - cx, dy = y - cy;
    const lx = dx * c + dy * sn;
    const ly = (-dx * sn + dy * c) / sy;
    const r = Math.hypot(lx, ly);
    const ang = Math.atan2(ly, lx);
    const tMod = thick * (0.72 + 0.28 * Math.abs(Math.cos(ang)));
    const dist = r - rx;
    if (dist < -tMod * 0.52 || dist > tMod * 0.52) return;

    if (dotFade > 0) {
      const h = rand(Math.round(x * 2) + seed, Math.round(y * 2), 97);
      if (h < dotFade * 0.78) return;
    }

    const q = dist / (tMod * 0.52);
    if (q < -0.58) {
      out.c = K0;
    } else if (q < -0.22) {
      out.c = K3;
    } else if (q < 0.24) {
      out.c = K5;
      out.l = K5;
      out.k = 0.74 * k;
    } else if (q < 0.56) {
      out.c = K4;
    } else {
      out.c = q < 0.82 ? K3 : K2;
    }
    out.a = k;
  });
}

// Smooth thin echo ring (`1-2px`) with dot-thinning fade (f8+ decay)
function drawCleanEchoRing(p, cx, cy, rx, ry, rot, thick, dotFade, k, seed = 89) {
  if (k <= 0.02) return;
  const sy = ry / rx;
  const c = Math.cos(rot), sn = Math.sin(rot);
  const bx = Math.hypot(rx * c, ry * sn) + thick + 2;
  const by = Math.hypot(rx * sn, ry * c) + thick + 2;
  p.shade(cx - bx, cy - by, cx + bx, cy + by, (x, y, out) => {
    const dx = x - cx, dy = y - cy;
    const lx = dx * c + dy * sn;
    const ly = (-dx * sn + dy * c) / sy;
    const r = Math.hypot(lx, ly);
    const dist = r - rx;
    if (dist < -thick * 0.65 || dist > thick * 0.55) return;

    if (dotFade > 0) {
      const h = rand(Math.round(x * 2) + seed, Math.round(y * 2), 97);
      if (h < dotFade * 0.80) return;
    }

    if (Math.abs(dist) < thick * 0.26) {
      out.c = K5;
      out.l = K5;
      out.k = 0.62 * k;
    } else if (dist > 0) {
      out.c = K3;
    } else {
      out.c = K4;
    }
    out.a = k;
  });
}

// Clean tapering `点間引き` diagonal rupture scar (`f8..f15`)
function drawDissipatingEnergyScar(p, x0, y0, x1, y1, uFade) {
  if (uFade >= 1) return;
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy) || 1;
  const ux = dx / L, uy = dy / L, nx = -uy, ny = ux;
  const steps = Math.ceil(L * 1.25);
  const fadePow = uFade < 0.35 ? 0.62 : 0.84;
  const df = clamp(uFade);
  for (let i = 0; i <= steps; i++) {
    const t = i / steps;
    const env = Math.sin(Math.PI * t);
    const keep = 0.18 + 0.82 * env;
    const h = (((i * 2654435761 + 419) >>> 0) % 1000) / 1000;
    if (h < Math.pow(df, fadePow) / keep) continue;
    const x = x0 + dx * t, y = y0 + dy * t;
    const col = env > 0.58 && df < 0.45 ? K5 : env > 0.32 ? K4 : K3;
    const a = Math.max(0.32, (1 - df * 0.55) * (0.45 + 0.55 * env));
    p.dot(x, y, col, a);
    if (df < 0.30 && env > 0.48) {
      p.dot(x + nx * 1.1, y + ny * 1.1, K3, a * 0.82);
    }
  }
}

// Dynamic sculptural crimson/violet triangular shard (varied silhouette, zero uniform bead necklace)
function drawSculpturalShard(p, s, u) {
  const l = Math.hypot(s.vx, s.vy) || 1;
  const dx = s.vx / l, dy = s.vy / l;
  const nx = -dy, ny = dx;
  const scale = 1 - u * 0.52;
  const len = (s.len ?? 11) * scale;
  const hw = (s.hw ?? 2.2) * scale;
  if (len < 1.8 || hw < 0.35) return;
  const a = clamp((1 - u) / 0.28, 0, 1);

  const tx = s.x + dx * len * 0.68, ty = s.y + dy * len * 0.68;
  const bx = s.x - dx * len * 0.42, by = s.y - dy * len * 0.42;
  const wx0 = s.x - dx * len * 0.12 + nx * hw, wy0 = s.y - dy * len * 0.12 + ny * hw;
  const wx1 = s.x - dx * len * 0.12 - nx * hw, wy1 = s.y - dy * len * 0.12 - ny * hw;

  p.poly([[tx + nx * 0.4, ty + ny * 0.4], [wx0 + nx * 0.4, wy0 + ny * 0.4], [bx, by], [wx1 - nx * 0.35, wy1 - ny * 0.35]], K0, 0.90 * a);
  p.poly([[tx, ty], [wx0, wy0], [bx + dx * 0.7, by + dy * 0.7], [wx1, wy1]], u < 0.42 ? K3 : K2, a);
  p.tri(tx, ty, s.x + nx * hw * 0.48, s.y + ny * hw * 0.48, s.x - dx * len * 0.16, s.y - dy * len * 0.16, u < 0.30 ? K5 : K4, a);
}

// Rotating sleek twin blood-moon scythe blades (`双紅月・廻天輪`) for Crit windup (f0..f5)
function drawSpinningMoonBlades(p, cx, cy, rx, ry, baseAngle, width, u) {
  const sy = ry / rx;
  const pad = width + 3;
  p.shade(cx - rx - pad, cy - ry - pad, cx + rx + pad, cy + ry + pad, (x, y, out) => {
    const lx = x - cx, ly = (y - cy) / sy;
    const r = Math.hypot(lx, ly);
    if (r > rx + 1 || r < rx - width - 1) return;
    const a = Math.atan2(ly, lx);
    let bestQ = 2, bestV = 0, bladeIdx = 0;
    const span = 1.85;
    for (let b = 0; b < 2; b++) {
      let da = (a - (baseAngle + b * Math.PI)) % TAU;
      if (da < 0) da += TAU;
      if (da <= span) {
        const v = da / span;
        const w = width * Math.pow(Math.sin(Math.PI * Math.pow(v, 1.45)), 0.56);
        if (w >= 0.38) {
          const q = (rx - r) / w;
          if (q >= 0 && q <= 1 && q < bestQ) {
            bestQ = q;
            bestV = v;
            bladeIdx = b;
          }
        }
      }
    }
    if (bestQ > 1) return;
    if (bestQ < 0.22) {
      out.c = u > 0.45 || bestV > 0.72 ? K5 : K4;
      out.l = K5;
      out.k = 0.35 + 0.35 * u;
    } else if (bestQ < 0.48) {
      out.c = bladeIdx === 0 ? K4 : K3;
    } else if (bestQ < 0.80) {
      out.c = bladeIdx === 0 ? K3 : K2;
    } else {
      out.c = K0;
    }
    out.a = Math.min(1, bestV / 0.14) * (0.72 + 0.28 * u);
  });
}

// Crisp crimson-violet ground scorch veins with dot-thinning fade
function drawScorchedGround(p, cracks, t, t0, dur) {
  const u = (t - t0) / dur;
  if (u < 0 || u >= 1) return;
  const grow = ease.outCubic(clamp(u / 0.14));
  const heat = clamp(1 - u / 0.50);
  const df = clamp((u - 0.42) / 0.58);

  if (df < 0.70) {
    const sa = (1 - df / 0.70) * (0.30 + 0.26 * heat);
    const rx = 62 * grow, ry = 11 * grow;
    for (let y = Math.floor(-ry); y <= Math.ceil(ry); y += 2) {
      const ny = y / Math.max(1, ry);
      for (let x = Math.floor(-rx) + (y & 2 ? 1 : 0); x <= Math.ceil(rx); x += 2) {
        const nx = x / Math.max(1, rx), d = Math.hypot(nx, ny);
        if (d > 1) continue;
        const k = (1 - d * d) * sa;
        if (k > 0.07) p.dot(x - 6, y, d < 0.28 && heat > 0.45 ? K4 : d < 0.62 ? K3 : K2, k);
      }
    }
  }

  for (let ci = 0; ci < cracks.length; ci++) {
    const c = cracks[ci], G = c.len * grow;
    for (const path of [c.pts, ...c.kids]) {
      for (let i = 1; i < path.length; i++) {
        const [x0, y0, d0] = path[i - 1], [x1, y1, d1] = path[i];
        if (d0 >= G) break;
        const frac = d1 > G ? (G - d0) / (d1 - d0) : 1;
        const ex = x0 + (x1 - x0) * frac, ey = y0 + (y1 - y0) * frac;
        if (df > 0) {
          const steps = Math.max(1, Math.ceil(Math.hypot(ex - x0, ey - y0) * 1.1));
          for (let s = 0; s <= steps; s++) {
            const k = s / steps, x = x0 + (ex - x0) * k, y = y0 + (ey - y0) * k;
            const d = d0 + (d1 - d0) * frac * k;
            const keep = 0.25 + 0.75 * clamp(1 - d / Math.max(6, c.len));
            if (rand(Math.round(x * 3) + ci * 19, Math.round(y * 3) + i * 11, 29) < Math.pow(df, 0.85) / keep) continue;
            p.dot(x - 6, y, df < 0.45 ? K3 : K1, Math.max(0.30, 1 - df * 0.65));
          }
        } else {
          const col = heat > 0.65 ? K4 : heat > 0.35 ? K3 : K2;
          p.line(x0 - 6, y0, ex - 6, ey, col, 0.94);
        }
      }
    }
  }
}

export function create(o) {
  const Rg = new Rng(o.seed);
  const crit = !!o.crit;
  const flow = o.flow ?? (crit ? 2.7 : 2.5);

  const FX = crit ? -6 : -8;
  const CY = crit ? -25 : -24;

  // Climax sync at 24fps (speed=0.65 -> 1 frame = 0.027083s):
  //   Normal: windup f0..f3 -> climax f4 = 0.1083s -> aftermath f5..f17 (18f total)
  //   Crit  : windup f0..f9 -> climax f10 = 0.2708s -> aftermath f11..f29 (30f total)
  const T_CLIMAX = crit ? 0.2708 : 0.1083;
  const T_START = crit ? 0.247 : 0.0845;

  // Normal: Thickened 282° Imperial Blood-Wheel (`廻天・血輪斬`), W = 28, weighty f5..f6 recoil
  const normWheel = !crit ? {
    cx: FX, cy: CY, rx: 56, ry: 40, rot: 0.26,
    a0: 2.15, span: 4.92, dir: 1, W: 28,
    t0: T_START, sweep: 0.022, hold: 0.012, trail: 0.22, traceFade: 0.19,
    snapDur: 0.022, snapCut: 0.74, seed: 31,
  } : null;

  // Crit: Heavy Monumental Twin Imperial X-Wheels (`双廻天・大紅輪`), W = 25 / 19
  const critOuterWheel = crit ? {
    cx: FX, cy: CY, rx: 71, ry: 39, rot: 0.24,
    a0: 2.15, span: 4.95, dir: 1, W: 25,
    t0: T_START, sweep: 0.022, hold: 0.012, trail: 0.28, traceFade: 0.24,
    snapDur: 0.022, snapCut: 0.80, seed: 41,
  } : null;

  const critInnerWheel = crit ? {
    cx: FX, cy: CY + 1, rx: 62, ry: 32, rot: -0.34,
    a0: 0.85, span: 4.18, dir: -1, W: 19,
    t0: T_START + 0.003, sweep: 0.022, hold: 0.011, trail: 0.25, traceFade: 0.21,
    snapDur: 0.022, snapCut: 0.80, seed: 53,
  } : null;

  const windupRibbons = crit ? Array.from({ length: 8 }, (_, i) => ({
    a0: (i / 8) * TAU + Rg.range(-0.08, 0.08),
    r0: Rg.range(38, 53),
    spin: Rg.range(1.75, 2.35),
  })) : [];

  const cracks = crit ? makeCracks(Rg, 6, { len: [24, 50], dive: 0.36, maxY: 12, forks: 0.38, x0: [4, 9] }) : null;

  const streaks = [];
  const spawnWheelStreaks = (wheel, count, speedMul = 1) => {
    for (let i = 0; i < count; i++) {
      const fr = 0.14 + (i / Math.max(1, count - 1)) * 0.78;
      const a = wheel.a0 + wheel.dir * wheel.span * fr;
      const [px, py] = onEllipse(wheel, wheel.rx - Rg.range(1, 3), a);
      const [px2, py2] = onEllipse(wheel, wheel.rx - 2, a + wheel.dir * 0.05);
      const tx = px2 - px, ty = py2 - py, tl = Math.hypot(tx, ty) || 1;
      const rx = px - wheel.cx, ry = py - wheel.cy, rl = Math.hypot(rx, ry) || 1;
      const spd = Rg.range(115, 185) * speedMul;
      const vx = (tx / tl * 0.80 + rx / rl * 0.36) * spd;
      const vy = (ty / tl * 0.80 + ry / rl * 0.36) * spd;
      streaks.push({
        x: px, y: py, vx, vy,
        life: Rg.range(crit ? 0.15 : 0.12, crit ? 0.28 : 0.21), age: 0,
        pts: [[px, py]],
        shard: false,
        id: streaks.length + 1,
      });
    }
  };

  // Dynamic asymmetric sculptural breakaway triangular shards (varied size/radius/velocity, fast decay)
  const spawnSculpturalShards = (ox, oy, count, angMin, angMax, rSpawn, spdRange, lifeRange) => {
    for (let i = 0; i < count; i++) {
      const frac = count > 1 ? (i + Rg.range(0.15, 0.85)) / count : 0.5;
      const a = angMin + (angMax - angMin) * frac;
      const isBig = (i % 2 === 0);
      const spd = Rg.range(spdRange[0], spdRange[1]) * (isBig ? 0.88 : 1.18);
      const r0 = Rg.range(rSpawn[0], rSpawn[1]) * (isBig ? 0.82 : 1.15);
      const px = ox + Math.cos(a) * r0;
      const py = oy + Math.sin(a) * r0 * 0.68;
      streaks.push({
        x: px, y: py,
        vx: Math.cos(a) * spd,
        vy: Math.sin(a) * spd * 0.68,
        life: Rg.range(lifeRange[0], lifeRange[1]),
        age: 0,
        pts: [[px, py]],
        shard: true,
        len: isBig ? Rg.range(11.5, 15.0) : Rg.range(8.0, 11.5),
        hw: isBig ? Rg.range(2.4, 3.3) : Rg.range(1.3, 1.9),
        id: streaks.length + 1,
      });
    }
  };

  let t = 0, burstDone = false;
  return {
    update(dt) {
      t += dt;
      if (!burstDone && t >= T_CLIMAX) {
        burstDone = true;
        if (!crit) {
          spawnWheelStreaks(normWheel, 8, 0.94);
          // 8 bold sculptural shards erupting asymmetrically from FEET
          spawnSculpturalShards(FX + 2, -1, 8, -Math.PI * 0.91, -0.09, [15, 30], [125, 225], [0.11, 0.19]);
        } else {
          spawnWheelStreaks(critOuterWheel, 8, 1.00);
          spawnWheelStreaks(critInnerWheel, 6, 0.92);
          // 12 dynamic sculptural breakaway shards shooting along cleave cones & floor
          spawnSculpturalShards(FX, CY, 4, -0.56, 0.52, [34, 52], [140, 225], [0.13, 0.24]);
          spawnSculpturalShards(FX, CY, 4, Math.PI - 0.52, Math.PI + 0.56, [34, 52], [140, 225], [0.13, 0.24]);
          spawnSculpturalShards(FX + 2, -1, 4, -Math.PI * 0.86, -0.14, [20, 36], [130, 210], [0.12, 0.22]);
        }
      }
      for (let i = streaks.length - 1; i >= 0; i--) {
        const s = streaks[i];
        s.age += dt;
        if (s.age >= s.life) { streaks.splice(i, 1); continue; }
        s.vx -= s.vx * 3.6 * dt;
        s.vy -= s.vy * 3.6 * dt;
        s.x += s.vx * dt;
        s.y += s.vy * dt;
        const limX = crit ? 80 : 88, minY = crit ? -66 : -70, maxY = 20;
        if (s.x < FX - limX || s.x > FX + limX || s.y < minY || s.y > maxY) {
          streaks.splice(i, 1);
          continue;
        }
        s.pts.push([s.x, s.y]);
        if (s.pts.length > 7) s.pts.shift();
      }
    },

    draw(p) {
      // ---- NORMAL f0..f3 (t < T_CLIMAX - 0.008): Crisp 4-Frame Lower-Left Upward Blood-Ignition Sweep + Rising Tip Glint ----
      if (!crit && t < T_CLIMAX - 0.008) {
        const wu = clamp(t / (T_CLIMAX - 0.012));
        duskAirWash(p, FX, CY, 54, 32, 0.20 + 0.38 * ease.inQuad(wu), 0.20);
        const spanNow = 0.72 + 1.72 * ease.outCubic(wu);
        const ign = {
          cx: FX, cy: CY, rx: 54, ry: 38, rot: 0.26,
          a0: 2.15, span: spanNow, dir: 1, W: 9 + 7 * wu,
          t0: -0.012, sweep: 0.014, hold: 0.20, trail: 0.06, traceFade: 0.04,
          snapDur: 0.01, snapCut: 0.7, seed: 29,
        };
        drawBloodWheel(p, ign, t, flow, { mist: 4 });
        const [ix, iy] = onEllipse(ign, ign.rx - 1, ign.a0 + spanNow);
        const gl = 6.0 + 7.5 * ease.inQuad(wu);
        drawImperialCrossGlint(p, ix, iy, gl, gl * 0.46, -0.35 + wu * 0.22, 0.72 + 0.28 * wu);
      }

      // ---- CRIT f0..f5: 『廻天輪』 Spinning Twin Blood-Moon Scythes + Swirling Inward Ribbons ----
      if (crit && t < T_CLIMAX - 0.004) {
        const u = clamp(t / (T_CLIMAX - 0.008));
        duskAirWash(p, FX, CY, 62, 36, 0.25 + 0.45 * ease.inQuad(u), 0.24);

        for (const rb of windupRibbons) {
          const rHead = rb.r0 * (1 - 0.76 * ease.inQuad(u)) + 6;
          const rTail = rHead + 13 * (1 - 0.35 * u);
          const aHead = rb.a0 + rb.spin * u;
          const segs = 5;
          for (let k = 0; k < segs; k++) {
            const f0 = k / segs, f1 = (k + 1) / segs;
            const rk0 = rTail + (rHead - rTail) * f0;
            const rk1 = rTail + (rHead - rTail) * f1;
            const ak0 = aHead - (1 - f0) * 0.58;
            const ak1 = aHead - (1 - f1) * 0.58;
            const col = f1 > 0.72 && u > 0.45 ? K5 : f1 > 0.48 ? K4 : f1 > 0.22 ? K3 : K2;
            p.line(
              FX + Math.cos(ak0) * rk0, CY + Math.sin(ak0) * rk0 * 0.60,
              FX + Math.cos(ak1) * rk1, CY + Math.sin(ak1) * rk1 * 0.60,
              col, 0.58 + 0.42 * u
            );
          }
        }

        const bladeRx = 43 - 19 * ease.inQuad(u);
        const bladeRy = bladeRx * 0.62;
        const bladeW = 6.2 + 2.8 * Math.sin(Math.PI * u);
        drawSpinningMoonBlades(p, FX, CY, bladeRx, bladeRy, -0.6 + u * 4.8, bladeW, u);

        if (u > 0.18) {
          const gu = clamp((u - 0.18) / 0.82);
          const gr = 54 * (1 - 0.52 * ease.inQuad(gu));
          for (let q = 0; q < 4; q++) {
            const qa = q * (Math.PI / 2) + gu * 1.45;
            const [x0, y0] = [FX + Math.cos(qa) * gr, Math.sin(qa) * gr * 0.19];
            const [x1, y1] = [FX + Math.cos(qa + 0.62) * gr, Math.sin(qa + 0.62) * gr * 0.19];
            p.line(x0, y0, x1, y1, gu > 0.52 ? K5 : K4, 0.72 + 0.28 * gu);
          }
        }

        if (u > 0.58) {
          const gk = clamp((u - 0.58) / 0.42);
          drawImperialCrossGlint(p, FX, CY, 19 * gk, 7.5 * gk, -0.52, 0.98 * gk);
          if (u > 0.78) {
            const lk = (u - 0.78) / 0.22;
            p.line(FX - 28 * lk, CY - 13 * lk, FX + 28 * lk, CY + 13 * lk, K5, 0.65 * lk);
          }
        }
      }

      // ---- Post-Climax Air Wash (Bayer dithered, crisp framing) ----
      const washK = crit
        ? (t >= T_CLIMAX && t < T_CLIMAX + 0.26 ? Math.sin(clamp((t - T_CLIMAX) / 0.26) * Math.PI) * 0.90 : 0)
        : (t >= T_CLIMAX && t < T_CLIMAX + 0.20 ? Math.sin(clamp((t - T_CLIMAX) / 0.20) * Math.PI) * 0.78 : 0);
      if (washK > 0) duskAirWash(p, FX, CY, crit ? 72 : 60, crit ? 38 : 34, washK, crit ? 0.32 : 0.25);

      // ---- Crit Post-Climax Ground Scorch (f11..f29) ----
      if (cracks && t >= T_CLIMAX + 0.014) {
        drawScorchedGround(p, cracks, t, T_CLIMAX + 0.014, 0.54);
      }

      // Helper to draw sculptural shards & tangential streaks
      const drawStreaksLayer = () => {
        for (const s of streaks) {
          const u = s.age / s.life;
          if (u > 0.94) continue;
          if (s.shard) {
            drawSculpturalShard(p, s, u);
            continue;
          }
          const df = clamp((u - 0.42) / 0.52);
          for (let i = 1; i < s.pts.length; i++) {
            const f = i / s.pts.length;
            if (df > 0 && rand(i * 17 + s.id * 11, 9, 31) < Math.pow(df, 0.85) / (0.24 + 0.76 * f)) continue;
            const col = f > 0.72 && u < 0.55 ? K5 : f > 0.45 ? K4 : f > 0.22 ? K3 : K2;
            if (df > 0.28) {
              p.dot(s.pts[i][0], s.pts[i][1], col, Math.max(0.32, (1 - df * 0.62) * f));
            } else {
              const a = (1 - u * 0.35) * (0.45 + 0.55 * f);
              p.line(s.pts[i - 1][0], s.pts[i - 1][1], s.pts[i][0], s.pts[i][1], col, a);
            }
          }
        }
      };

      // ---- Main Wheels & Heavy Clean Finisher Silhouettes ----
      if (!crit) {
        const ck = t - T_CLIMAX;
        const onClimax = ck >= -0.010 && ck < 0.016;

        // Bold 282° Imperial Blood-Wheel (`廻天・血輪斬`, W = 28)
        drawBloodWheel(p, normWheel, t, flow, { mist: 7 });

        // On climax f1, keep shards behind the blazing ground-cleave flare so dark facets never stamp over white core
        if (onClimax) drawStreaksLayer();

        if (onClimax) {
          // f1 Climax: Wide horizontal ground-cleave (`±155px`) + tall heavy upward blood-fang crescent
          drawUpwardCrescentLance(p, FX - 2, 2, FX + 18, -42, -10.5, 8.0, 1.0);
          drawFloorCleaveFlare(p, FX + 2, 0, 55, 9.5, 1.0);
        } else if (ck >= 0.016 && ck < 0.062) {
          // f5..f6 Heavy Recoil: Bold thick crimson-white floor shockwave ellipse + hollow crimson-rimmed vertical tear scar
          const fk = 1 - (ck - 0.016) / 0.046;
          drawThickShockRing(p, FX + 2, 0, 44 - 8 * fk, 10.5, 0.0, 4.4, 0, 0.98, 41);
          drawHollowTearScar(p, FX, 1, FX + 16, -38, -9.0, 4.0 * fk + 1.8, 0.95 * fk);
        } else if (ck >= 0.062 && ck < 0.245) {
          // f7..f13 Clean Decay: Expanding thin echo ring blending into `landing-dust.js`
          const hu = (ck - 0.062) / 0.183;
          drawCleanEchoRing(p, FX + 2, 0, 46 + 24 * ease.outCubic(hu), 11 + 3.5 * hu, 0.0, 1.6 * (1 - hu * 0.5), 0.35 + hu * 0.65, 0.72 * (1 - hu), 51);
        }

        if (!onClimax) drawStreaksLayer();
      } else {
        const ck = t - T_CLIMAX;
        const onClimax = ck >= -0.008 && ck < 0.018;

        // Monumental Twin Imperial X-Wheels (`双廻天・大紅輪`, W = 25 / 19)
        drawBloodWheel(p, critInnerWheel, t, flow, { mist: 4 });
        drawBloodWheel(p, critOuterWheel, t, flow, { mist: 6 });

        // On climax f6, draw shards behind the blinding diagonal cleave & 4-point cross-flash
        if (onClimax) drawStreaksLayer();

        if (onClimax) {
          // ---- CRIT f6 CLIMAX: COLOSSAL, HEAVY, ZERO-CLUTTER FINISHER ----
          // Wide horizontal ground-splitting shock-flare (`±185px`) at FEET
          drawFloorCleaveFlare(p, FX + 2, 0, 61, 10.5, 1.0);
          // Colossal 『天地両断』 diagonal cleave (`halfW = 13.5`, stark `#1a1821` void split) + huge 4-point cross-flash
          drawEclipseCleaveAndCrossFlash(p, FX - 78, CY - 39, FX + 70, 12, 13.5, FX, CY, 84, 46, 1.0);
        } else if (ck >= 0.018 && ck < 0.072) {
          // ---- CRIT f11..f12 HEAVY RECOIL / SPATIAL RUPTURE (`空間断層` + `衝撃の血輪`) ----
          const ak = 1 - (ck - 0.018) / 0.054;
          // ONE monumental bold crimson-white concentric shock-ring blasting across Tofu
          drawThickShockRing(p, FX, CY, 62 - 8 * ak, 34 - 4 * ak, -0.15, 5.4, 0, 0.98, 97);
          // Crisp floor shock-ring synced cleanly with `slam-impact.js`
          drawCleanEchoRing(p, FX + 2, 0, 58 - 8 * ak, 12.0, 0.0, 2.4, 0.12, 0.90, 103);
          // Hollow dark-iron & crimson spatial rupture (`空間断層`) + perpendicular pressure-ticks
          drawSpatialRupture(p, FX - 76, CY - 38, FX + 68, 11, 8.4, 0.98);
        } else if (ck >= 0.072 && ck < 0.365) {
          // ---- CRIT f13..f24: Crisp Thin Echo Rings + `点間引き` Rupture Scar ----
          const hu = (ck - 0.072) / 0.293;
          drawDissipatingEnergyScar(p, FX - 74, CY - 37, FX + 66, 10, 0.22 + hu * 0.78);
          if (hu < 0.56) {
            const ek = hu / 0.56;
            drawCleanEchoRing(p, FX, CY, 66 + 14 * ek, 36 + 7 * ek, -0.15, 1.8, 0.42 + ek * 0.58, 0.72 * (1 - ek), 113);
            drawCleanEchoRing(p, FX + 2, 0, 64 + 18 * ek, 13.5 + 3 * ek, 0.0, 1.6, 0.42 + ek * 0.58, 0.68 * (1 - ek), 127);
          }
        }

        if (!onClimax) drawStreaksLayer();
      }
    },
  };
}
