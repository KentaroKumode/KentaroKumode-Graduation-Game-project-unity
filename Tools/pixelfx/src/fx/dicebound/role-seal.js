// DICE BOUND 戦闘ダイス役 2: 〈封じ・対〉(天与式の中空楕円リング鎖 3 本・空＆地面から拘束) / 〈封じ・揃〉(上下魔法陣＋天与式鎖 6 本で複数箇所を拘束)
// Hollow oval alternating chain links faithfully adapted from dicebound/moves.js (tenyo-ring) + arcane/magic-circle-cast (MIT License, Hugo Duprez).
import { Particles, Bits, Lights, P, B, Rng, fit, sparkle, clamp, ease, TAU, WHITE } from "../../core/index.js";
import { floorRing, glyph, sigil } from "../arcane/_lib.js";

export const meta = {
  name: "Role 2 Seal Tenyo Chains (DICE BOUND)",
  desc: "Pair: 3 tenyo-ring-style hollow interlocking chains shoot from sky and ground to pin multiple anchor points on the enemy. Triple: floor & sky magic circles erupt with 6 heavy hollow chains pulling shoulders, torso, and flanks taut + arcane seal lock.",
  tags: ["dicebound", "role", "arcane", "seal", "chains", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.45,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#05040a", "#3a2c5c", "#7c5cc4", "#c8b4f2", "#ffffff"],
    triple: false,
    seed: 22,
  },
};

const CY = -36; // Enemy torso center (240, 168)

// Crisp 1px hollow oval ring along chain axis `ang` (moves.js tenyo-ring grammar — interior hole stays 100% OPEN!)
function drawHollowLink(p, C, cx, cy, rx, ry, ang, colTop, colBot) {
  const ca = Math.cos(ang), sa = Math.sin(ang);
  const steps = Math.max(18, Math.ceil((rx + ry) * 5.5));
  // Subtle 1px drop-shadow strictly on lower-outer rim so the interior hole is NEVER plugged
  for (let i = 0; i < steps; i++) {
    const g = (i / steps) * TAU;
    const lx = Math.cos(g) * rx, ly = Math.sin(g) * ry;
    const px = cx + lx * ca - ly * sa, py = cy + lx * sa + ly * ca;
    p.px(px, py + 1, C[0]);
  }
  for (let i = 0; i < steps; i++) {
    const g = (i / steps) * TAU;
    const lx = Math.cos(g) * rx, ly = Math.sin(g) * ry;
    const px = cx + lx * ca - ly * sa, py = cy + lx * sa + ly * ca;
    p.px(px, py, Math.sin(g) < 0 ? colTop : colBot);
  }
}

// Slim edge-on interlocking link (elongated ALONG chain axis `ang`, thin across width — zero sideways spikes!)
function drawEdgeLink(p, C, cx, cy, halfLen, ang, colCore, colEdge) {
  const ca = Math.cos(ang), sa = Math.sin(ang);
  const nx = -sa, ny = ca;
  const x0 = cx - ca * halfLen, y0 = cy - sa * halfLen;
  const x1 = cx + ca * halfLen, y1 = cy + sa * halfLen;
  // Dark underside shadow + slim 2px metallic bar along the chain axis
  p.line(x0, y0 + 1, x1, y1 + 1, C[0], 0.95);
  p.line(x0 + nx * 0.7, y0 + ny * 0.7, x1 + nx * 0.7, y1 + ny * 0.7, colEdge, 1);
  p.line(x0, y0, x1, y1, colCore, 1);
}

// Tenyo-ring style chain curving slightly while flying out, then snapping dead-taut onto the enemy!
function drawTenyoChain(p, C, x0, y0, x1, y1, u, slackBow, step = 7.6, flash = false) {
  if (u <= 0.01) return;
  const cu = clamp(u);
  const dx = x1 - x0, dy = y1 - y0;
  const totalL = Math.hypot(dx, dy) || 1;
  const curL = totalL * cu;
  const nx = -dy / totalL, ny = dx / totalL;
  const n = Math.max(1, Math.floor(curL / step));

  const ptAt = (f) => {
    const sag = Math.sin(f * Math.PI) * slackBow;
    return [x0 + dx * cu * f + nx * sag, y0 + dy * cu * f + ny * sag];
  };

  // Pass 1: face-on hollow oval links (even indices) sized cleanly for 2x2 Sharp SSAA open centers
  for (let s = 0; s <= n; s += 2) {
    const f = s / Math.max(1, n);
    const [lx, ly] = ptAt(f);
    const [px, py] = ptAt(Math.min(1, f + 0.02));
    const ang = Math.atan2(py - ly, px - lx) || Math.atan2(dy, dx);
    drawHollowLink(p, C, lx, ly, 5.6, 3.6, ang, flash ? WHITE : C[4], flash ? C[3] : C[2]);
  }
  // Pass 2: edge-on connecting links (odd indices) hooking cleanly through the open center of adjacent ovals!
  for (let s = 1; s <= n; s += 2) {
    const f = s / Math.max(1, n);
    const [lx, ly] = ptAt(f);
    const [px, py] = ptAt(Math.min(1, f + 0.02));
    const ang = Math.atan2(py - ly, px - lx) || Math.atan2(dy, dx);
    drawEdgeLink(p, C, lx, ly, 4.4, ang, flash ? WHITE : C[3], flash ? C[3] : C[1]);
  }

  // Crisp glowing shackle cuff at enemy anchor once locked!
  if (cu >= 0.96) {
    p.ring(x1, y1, 3.5, 1, flash ? WHITE : C[3], 0.92);
    p.dot(x1, y1, WHITE, 0.95);
  }
}

export function create(o) {
  const C = fit(o.palette, 5), R = new Rng(o.seed), TR = !!o.triple, floor = () => 0;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[3], C[2], C[1]] });
  const bits = new Bits({ ground: floor }), lights = new Lights();

  // Multi-point binding layout: chains pull DISTINCT points on the enemy (shoulders, torso, flanks, hips)
  // toward separate anchors in the SKY and on the GROUND — NOT a single center X-cross!
  const chains = TR
    ? [
        // 2 chains erupting up from ground magic circle hooking enemy's left/right shoulders & upper chest
        { p0: [-74, 16],    p1: [-22, -56], t0: 0.16, dur: 0.14, bow: -14 },
        { p0: [76, 16],     p1: [20, -52],  t0: 0.19, dur: 0.14, bow:  14 },
        // 2 heavy chains descending from high sky pinning enemy's lower flanks & hips downward
        { p0: [-126, -198], p1: [-28, -16], t0: 0.24, dur: 0.15, bow:  12 },
        { p0: [128, -196],  p1: [28, -14],  t0: 0.27, dur: 0.15, bow: -12 },
        // 2 steep overhead/ground chains locking enemy's neck & waist tightly
        { p0: [-34, -200],  p1: [16, -42],  t0: 0.32, dur: 0.14, bow: -10 },
        { p0: [38, 22],     p1: [-14, -28], t0: 0.35, dur: 0.14, bow:  10 },
      ]
    : [
        // Pair: 3 distinct-anchor chains (2 from upper sky + 1 up from ground) pinning shoulders & flank cleanly!
        { p0: [-118, -196], p1: [-20, -52], t0: 0.04, dur: 0.15, bow:  12 },
        { p0: [122, -194],  p1: [24, -24],  t0: 0.10, dur: 0.15, bow: -12 },
        { p0: [-78, 22],    p1: [14, -18],  t0: 0.16, dur: 0.14, bow:  10 },
      ];

  const anchored = new Array(chains.length).fill(false);
  let t = 0, slammed = false;
  const tSlam = TR ? 0.52 : 0.32;

  return {
    update(dt) {
      t += dt;
      chains.forEach((ch, idx) => {
        if (!anchored[idx] && t >= ch.t0 + ch.dur) {
          anchored[idx] = true;
          const [ax, ay] = ch.p1;
          for (let i = 0; i < (TR ? 8 : 6); i++) {
            const a = R.range(0, TAU), sp = R.range(46, 128);
            ps.spawn(P.SPARK, ax, ay, Math.cos(a) * sp, Math.sin(a) * sp - 18, R.range(0.18, 0.42));
          }
          ps.spawn(P.VAPOUR, ax, ay, R.range(-10, 10), -R.range(8, 20), R.range(0.28, 0.48), C[2], R.range(2.0, 3.2));
        }
      });
      if (!slammed && t >= tSlam) {
        slammed = true;
        lights.add(0, CY, TR ? 30 : 18, WHITE, TR ? 0.36 : 0.24, 0.14);
        lights.add(0, CY, TR ? 46 : 26, C[2], TR ? 0.28 : 0.18, 0.28);
        for (let i = 0; i < (TR ? 28 : 12); i++) {
          const a = (i / (TR ? 28 : 12)) * TAU + R.range(-0.15, 0.15), sp = R.range(55, TR ? 165 : 100);
          ps.spawn(P.SPARK, 0, CY, Math.cos(a) * sp, Math.sin(a) * sp * 0.78, R.range(0.24, 0.54));
        }
        if (TR) {
          for (let i = 0; i < 12; i++) {
            const a = R.range(0, TAU), sp = R.range(45, 120);
            bits.add({
              kind: B.SHARD, x: R.range(-18, 18), y: CY + R.range(-16, 16),
              vx: Math.cos(a) * sp, vy: Math.sin(a) * sp - 32,
              g: 0.78, drag: 0.45, bounce: 0.35,
              life: R.range(0.45, 0.85), a: R.range(0, TAU), va: R.range(-14, 14),
              s: R.range(1.4, 2.4), c: R.pick([C[3], C[2], C[1]]),
            });
          }
        }
      }
      ps.update(dt); bits.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;
      const fade = t < 1.06 ? 1 : clamp(1 - (t - 1.06) / 0.39);

      // TRIPLE ONLY: Perspective Ground Magic Circle + Overhead Sky Magic Circle!
      if (TR) {
        const mcIn = clamp(t / 0.22);
        const mcA = mcIn * fade;
        const R1 = 78 * ease.outBack(mcIn, 1.15), R2 = 66 * mcIn, RI = 44 * mcIn;
        const SY = 0.28, rot = t * 1.35;
        floorRing(p, 0, 12, R1, SY, C[3], mcA);
        floorRing(p, 0, 12, R2, SY, C[2], mcA * 0.9);
        floorRing(p, 0, 12, RI, SY, C[3], mcA * 0.85);
        for (const a0 of [rot, rot + Math.PI / 3]) {
          for (let k = 0; k < 3; k++) {
            const g0 = a0 + (k * TAU) / 3, g1 = a0 + ((k + 1) * TAU) / 3;
            p.line(Math.cos(g0) * RI, 12 + Math.sin(g0) * RI * SY, Math.cos(g1) * RI, 12 + Math.sin(g1) * RI * SY, C[3], mcA * 0.88);
          }
        }
        for (let k = 0; k < 8; k++) {
          const g = rot * 0.6 + (k * TAU) / 8;
          const rx = Math.cos(g) * ((R2 + RI) * 0.5), ry = 12 + Math.sin(g) * ((R2 + RI) * 0.5) * SY;
          glyph(p, k, rx, ry - 2, t > 0.14 + k * 0.02 ? WHITE : C[3], mcA);
        }
        const skyY = -172, skyR = 92 * ease.outCubic(mcIn);
        floorRing(p, 0, skyY, skyR, 0.18, C[3], mcA * 0.80);
        floorRing(p, 0, skyY, skyR * 0.78, 0.18, C[2], mcA * 0.68);
      }

      // True Tenyo-Ring Hollow Interlocking Chains: slack whip -> snappy pull-taut vibration -> rigid hold!
      if (fade > 0.05) {
        p.fade = fade;
        const slamFlash = t >= tSlam && t < tSlam + 0.05;
        for (let idx = 0; idx < chains.length; idx++) {
          const ch = chains[idx];
          const age = t - ch.t0;
          if (age <= 0) continue;
          const u = clamp(age / ch.dur);
          const afterLock = Math.max(0, age - ch.dur);
          let bow;
          if (u < 1) {
            bow = ch.bow * (1 - u * 0.55); // slight whip arc while extending
          } else if (afterLock < 0.18) {
            // Pulls taut with crisp damped guitar-string twang!
            bow = Math.sin(afterLock * 72 + idx) * (1 - afterLock / 0.18) * 3.2;
          } else {
            bow = ch.bow * 0.08; // slight natural catenary tension while locked
          }
          const linkFlash = slamFlash || (afterLock >= 0 && afterLock < 0.045);
          drawTenyoChain(p, C, ch.p0[0], ch.p0[1], ch.p1[0], ch.p1[1], u, bow, 8.8, linkFlash);
        }
        p.fade = 1;
      }

      // TRIPLE ONLY: Crisp hollow arcane seal crest locking onto the bound target
      if (TR && t >= tSlam - 0.08) {
        const su = clamp((t - (tSlam - 0.08)) / 0.10);
        const sc = 1.60 - 0.60 * Math.pow(su, 1.8);
        const flash = t >= tSlam && t < tSlam + 0.05;
        const rad = 16 * sc;
        p.fade = fade;
        p.ring(0, CY, rad + 1.5, 1.5, C[0], 0.92);
        p.ring(0, CY, rad, 2, flash ? WHITE : C[3], 1);
        p.ring(0, CY, rad - 4, 1, C[2], 0.88);
        sigil(p, 0, 0, CY, flash ? WHITE : C[4], 1);
        p.fade = 1;
      }

      if (t >= tSlam && t < tSlam + 0.38) {
        const ru = (t - tSlam) / 0.38;
        p.ring(0, CY, 14 + (TR ? 72 : 36) * ease.outCubic(ru), Math.max(1, (TR ? 2.5 : 1.5) * (1 - ru)), ru < 0.28 ? WHITE : C[3], 1 - ru);
        if (ru < 0.30) sparkle(p, 0, CY, (TR ? 18 : 10) * (1 - ru / 0.30), WHITE, C[3], 0.30);
      }

      bits.draw(p); ps.draw(p); lights.draw(p);
    },
  };
}
