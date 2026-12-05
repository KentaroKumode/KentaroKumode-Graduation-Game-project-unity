// DICE BOUND 用: 短剣・通常 (dagger.js・steel 5 階調)
// 00_baseline の「えぐり取るような軌道」(小連撃 f1,2,4,6,8,9 + 重く深く掬い上げる f11 フィニッシュ) を 100% 保持し、
// 白ボケした glowAlong 塊を廃して、鋼 5 階調 (#020308 / #3c4a6a / #5a8ac0 / #b8d0ec / #ffffff) の鋭い食い込みエッジ＋4x4 Bayer 裂け残像＋接線火花へ洗練。
// !o.smear || o.clumsy 時は foes.js 等の互換のため 00_baseline の挙動を完全維持。
// The crescent, trace, glint and spark recipe is adapted from Sprite Fusion's open-source slash
// (https://www.spritefusion.com/pixel-art-vfx/slash), MIT License, Copyright (c) 2026 Hugo Duprez.
import { Particles, Lights, P, Rng, fit, hex, sparkle, clamp, smooth, ease, noise2, WHITE } from "../../core/index.js";
import { swing, slashEnd, shavings, sliver, glowAlong, travel, smear, onSwing } from "../melee/_lib.js";
import { glowSlash } from "./_blade.js";
import { ringSlash } from "./cross-slash.js";

const STEEL_5 = [hex("#080a12"), hex("#303c58"), hex("#5c82b8"), hex("#bfd4f0"), WHITE];
const HOLY_5  = [hex("#120e0b"), hex("#584a36"), hex("#9e7a34"), hex("#e6ca7e"), WHITE];

export const meta = {
  name: "Dagger (DICE BOUND)",
  desc: "A flurry of small quick gouging crescents at every angle, each with a tight flick of tangential sparks, finished by one heavy scooping cut.",
  tags: ["dicebound", "player", "melee", "dagger", "one-shot"],
  size: [148, 104],
  origin: [36, 86],
  duration: 1.3,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#1b1630", "#3a2f63", "#6150a3", "#9480d8", "#c7b8f5", "#efe9ff", "#ffffff"],
    sparks: ["#ffffff", "#efe9ff", "#c7b8f5", "#9480d8"],
    wide: false,
    flow: 2.5,
    bloom: 1,
    count: 6,
    every: 0.055,
    finish: true,
    gather: 1,
    clumsy: 0,
    smear: false,
    seed: 12,
  },
};

// 00_baseline と完全同一の 6 連撃位置・角度・回転方向
const CUTS = [
  [21, -27, -0.5, 1], [33, -16, 0.9, -1], [26, -38, 2.4, 1], [37, -30, -1.8, -1], [19, -17, 0.2, 1], [30, -24, 1.4, -1],
];

// 切り抜け接線方向に沿った鋭い極小剣閃 (縦長＋十字や丸ボケ glow を出さない)
function drawTangentGlint(p, x, y, len, ang, pal5, k) {
  if (len < 0.7 || k <= 0.04) return;
  const ca = Math.cos(ang), sa = Math.sin(ang);
  const nx = -sa, ny = ca;
  const mL = len, cL = len * 0.36;
  p.line(x - ca * mL, y - sa * mL, x + ca * mL, y + sa * mL, pal5[3], 0.92 * k);
  p.line(x - ca * mL * 0.45, y - sa * mL * 0.45, x + ca * mL * 0.45, y + sa * mL * 0.45, pal5[4], k);
  if (cL >= 0.7) {
    p.line(x - nx * cL, y - ny * cL, x + nx * cL, y + ny * cL, pal5[3], 0.75 * k);
  }
  p.px(x, y, pal5[4]);
}

// 00_baseline のえぐり軌道 (swing) の上に、鋼 5 階調の刃ベベル＋4x4 Bayer 裂けウェイクを彫刻
function gougeSlash(p, s, t, FLOW, pal5, isBig) {
  const u = t - s.t0;
  if (u < 0) return;
  const life = s.sweep + s.hold + s.trail;
  const head = ease.outExpo(clamp(u / s.sweep));
  const tail = smooth(s.sweep + s.hold, life, u);
  const age = clamp(u / life);
  const U = s.span * head, T = s.span * tail;
  const snapDur = s.snapDur ?? 0.006;
  const snapF = clamp((u - s.sweep - s.hold) / snapDur, 0, 1);
  const thick = u < s.sweep + s.hold + snapDur * 0.35;
  const endTaper = 1 - smooth(0.45, 1, tail) * 0.78;
  const W = s.W * (1 - snapF * (s.snapCut ?? 0.80)) * endTaper;
  const wakeMul = thick ? (isBig ? 1.66 : 1.56) : (isBig ? 1.46 : 1.32);

  if (tail < 1 && U - T > 0.01 && W >= 0.30) {
    smear(p, s, T, U, W * wakeMul, (uu, r, out) => {
      const v = (uu - T) / (U - T);
      // 00_baseline と同じ深い食い込み腹 (v~0.80 で最大幅) ＋鋭い牙先 (v->1)
      const w = W * Math.pow(Math.sin(Math.PI * Math.pow(v, 1.95)), 0.58);
      if (w < 0.28) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > wakeMul) return;

      const strand = noise2(uu * s.R * 0.055 * FLOW - age * 11, (s.R - r) * 0.44 * FLOW, s.noiseSeed ?? 31);
      if (q <= 1.0) {
        if (thick) {
          const whiteCut = isBig ? 0.22 : 0.24;
          const iceCut = isBig ? 0.50 : 0.52;
          const midCut = isBig ? 0.78 : 0.78;
          if (q < whiteCut || (v > 0.82 && q < 0.50)) {
            out.c = pal5[4];
            out.l = pal5[4];
            out.k = isBig ? 0.34 : 0.28;
          } else if (q < iceCut) {
            out.c = strand > 0.48 ? pal5[4] : strand < -0.44 ? pal5[2] : pal5[3];
          } else if (q < midCut) {
            out.c = strand > 0.44 ? pal5[3] : strand < -0.42 ? pal5[1] : pal5[2];
          } else {
            out.c = (q > 0.90 && strand < -0.10) ? pal5[0] : strand > 0.46 ? pal5[2] : pal5[1];
          }
          out.a = Math.min(1, v / 0.14);
        } else {
          if (q < 0.50) out.c = age < 0.38 ? pal5[4] : pal5[3];
          else if (q < 0.82) out.c = age < 0.56 ? pal5[2] : pal5[1];
          else out.c = pal5[1];
          // f12 スナップコマの 1px 芯が Bayer で虫食いにならないよう out.a = 1 を維持
          out.a = (snapF > 0.45 && age < 0.50) ? 1 : Math.min(1, v / 0.18) * (1 - smooth(0.75, 1, age) * 0.55);
        }
      } else {
        // 弧の内側 (q = 1.0..wakeMul) の 4x4 Bayer 網点ディザ裂け残像
        const wq = (q - 1.0) / (wakeMul - 1.0);
        const env = Math.sin(Math.PI * clamp(v, 0.08, 0.94));
        const fadeWake = thick ? 1.0 : Math.max(0, 1 - age / 0.48);
        const wAlpha = (0.64 * Math.pow(1 - wq, 1.45) + strand * 0.22) * env * fadeWake;
        if (wAlpha < 0.07) return;
        out.c = wq < 0.36 ? pal5[2] : wq < 0.78 ? pal5[1] : pal5[0];
        out.a = clamp(wAlpha, 0, thick ? 0.78 : 0.52);
      }
    });

    // 刃外縁のみに極細の弧沿い glowLine (端を避けてコーム防止、丸ボケ glowAlong ゼロ)
    const wr = clamp(W / s.W, 0.16, 1);
    const segs = 14;
    let prev = null;
    for (let i = 1; i < segs; i++) {
      const fU = i / segs;
      const uu = T + (U - T) * fU;
      const [rx, ry] = onSwing(s, s.R - 0.35, uu);
      if (prev) {
        const env = Math.pow(Math.sin(Math.PI * fU), 1.35);
        const gk = (thick ? (isBig ? 0.22 : 0.16) : 0.10) * wr * (1 - age * 0.80) * env;
        if (gk > 0.015) p.glowLine(prev[0], prev[1], rx, ry, thick ? (isBig ? 1.5 : 1.1) : 0.9, pal5[3], gk);
      }
      prev = [rx, ry];
    }
  }

  // 終盤の点間引き (f13..f17)
  const f = clamp((u - s.sweep - s.hold) / (s.trail + (s.traceFade ?? 0.4)));
  const th = 0.88 * (1 - f);
  if (tail > 0.02 && th > 0) {
    if (s.dotFade) {
      const baseStep = 1.05 / Math.max(4, s.R);
      const uStart = T * smooth(0.24, 0.96, f) * 0.68;
      for (let idx = 0; ; idx++) {
        const uu = idx * baseStep;
        if (uu > T) break;
        if (uu < uStart) continue;
        const h = (((idx * 2654435761) >>> 0) % 1000) / 1000;
        const pos = uu / s.span;
        const keep = 0.28 + 0.72 * pos;
        if (h < Math.pow(f, 0.92) / keep) continue;
        const [x, y] = onSwing(s, s.R - 0.5, uu);
        const col = f < 0.42 ? pal5[3] : f < 0.76 ? pal5[2] : pal5[1];
        p.dot(x, y, col, Math.max(0.32, (1 - f * 0.58) * (0.58 + 0.42 * pos)));
      }
    } else if (f < 0.65) {
      const baseStep = 1.15 / Math.max(4, s.R);
      for (let idx = 0; ; idx++) {
        const uu = idx * baseStep;
        if (uu > T) break;
        const h = (((idx * 2654435761) >>> 0) % 1000) / 1000;
        const pos = uu / s.span;
        if (h < Math.pow(f / 0.65, 0.85) / (0.3 + 0.7 * pos)) continue;
        const [x, y] = onSwing(s, s.R - 0.5, uu);
        p.dot(x, y, f < 0.35 ? pal5[2] : pal5[1], Math.max(0.25, 0.75 * (1 - f) * (0.45 + 0.55 * pos)));
      }
    }
  }
}

export function create(o) {
  const C = fit(o.palette, 7), Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, ground: () => 0, sparks: o.sparks }), lights = new Lights();
  const sm = !!o.smear && !o.clumsy;
  const pal5 = o.wide ? HOLY_5 : STEEL_5;
  const T_OFF = o.wide ? (sm ? 0.215 : 0.3) : 0;
  const ev = o.wide && sm ? 0.060 : o.every;

  const WIDE = o.wide ? swing({ cx: 26, cy: -27, R: 48, sy: 0.3, k: 0.2, rot: -0.1, a0: 0.15, dir: 1, span: 3.0, W: sm ? 19 : 15, t0: 0, sweep: sm ? 0.022 : 0.07, hold: sm ? 0.014 : 0.06, trail: sm ? 0.16 : 0.24, ramp: C, sharp: true, ...(sm ? { wideSnap: true, flareDur: 0.155 } : {}) }) : null;
  const small = CUTS.slice(0, o.count).map(([x, y, rot, dir], i) => swing({
    cx: 26 + (x - 26) * o.gather, cy: -27 + (y + 27) * o.gather,
    R: Rg.range(12, 15), sy: Rg.range(0.55, 0.75), rot, a0: Rg.range(-2.8, -2.2), dir, span: Rg.range(2.3, 2.8),
    W: Rg.range(5.2, 6.4) * (sm ? 1.45 : 1),
    t0: T_OFF + i * ev,
    sweep: sm ? 0.014 : 0.035, hold: sm ? (o.wide ? 0.017 : 0.0175) : 0.03, trail: sm ? 0.055 : 0.13, ramp: C,
    ...(sm ? { snap: true, snapDur: 0.006, snapCut: 0.80, glowScale: o.wide ? 1.0 : 0.85, traceFade: 0.02, noiseSeed: 31 + i * 19 } : {}),
  }));
  const big = swing({
    cx: 24, cy: -26, R: 30, sy: 0.36, k: 0.24, rot: 0.12, a0: 3.0, dir: -1, span: 2.85,
    W: sm ? 19 : 11,
    t0: T_OFF + small.length * ev + (sm ? 0 : 0.04),
    sweep: sm ? 0.013 : 0.055, hold: sm ? (o.wide ? 0.018 : 0.019) : 0.06, trail: sm ? 0.145 : 0.24, ramp: C,
    ...(sm ? { snap: true, snapDur: 0.006, snapCut: 0.80, glowScale: o.wide ? 1.1 : 0.95, traceFade: 0.155, dotFade: true, noiseSeed: 97 } : {}),
  });
  if (o.clumsy) small.forEach((q) => { q.t0 += Rg.range(0, o.every * 0.7) * o.clumsy; q.sweep *= 1 + 1.4 * o.clumsy; q.hold *= 1 + o.clumsy; q.span *= 1 - 0.3 * o.clumsy; q.W *= 1 + 0.35 * o.clumsy; });
  const all = o.finish ? [...small, big] : small, ends = all.map(slashEnd), done = all.map(() => false);
  const slivers = [-2.6, -1.5, -0.4, 0.7].map((a) => ({ a: a + Rg.range(-0.2, 0.2), r: Rg.range(4, 7), v: Rg.range(70, 110), arc: Rg.range(0.4, 0.7) }));
  const ripShards = [];
  let t = 0;

  return {
    update(dt) {
      t += dt;
      all.forEach((s, i) => {
        if (done[i] || t < s.t0 + s.sweep) return;
        done[i] = true;
        const e = ends[i], last = s === big;
        if (sm) {
          const baseAng = Math.atan2(e.dy, e.dx);
          const count = last ? 5 : 2;
          for (let k = 0; k < count; k++) {
            const a = baseAng + Rg.range(-0.22, 0.22), sp = Rg.range(115, last ? 260 : 185);
            ps.spawn(P.SPARK, e.x, e.y, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.045, last ? 0.105 : 0.07));
          }
          if (last) {
            // 掬い抜き接線軌道に沿って飛ぶ鋭い裂け火花片
            for (let k = 0; k < 5; k++) {
              const a = baseAng + Rg.range(-0.20, 0.20), sp = Rg.range(85, 165), life = Rg.range(0.065, 0.125);
              ripShards.push({ x: e.x - e.dx * k * 1.4, y: e.y - e.dy * k * 1.4, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, life, max: life, len: Rg.range(3.5, 6.2), hot: k < 2 });
            }
            const lives = [0.15, 0.19, 0.23, 0.265];
            const fracs = [0.55, 0.70, 0.84, 0.96];
            for (let k = 0; k < lives.length; k++) {
              const tr = travel(s, s.span * fracs[k]), sp = Rg.range(50, 90);
              ps.spawn(P.MOTE, tr.x, tr.y, tr.dx * sp, tr.dy * sp, lives[k], k & 1 ? pal5[4] : pal5[3], 0.6);
            }
          }
        } else {
          lights.add(e.x, e.y, last ? 56 : 26, C[3], last ? 0.6 : 0.4, last ? 0.4 : 0.14);
          if (last) lights.add(e.x, e.y, 16, WHITE, 0.7, 0.08);
          for (let k = 0; k < (last ? 12 : 3); k++) {
            const a = Math.atan2(e.dy, e.dx) + Rg.range(-0.5, 0.5), sp = Rg.range(100, last ? 340 : 220);
            ps.spawn(P.SPARK, e.x, e.y, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.1, last ? 0.35 : 0.22));
          }
          shavings(ps, Rg, s, last ? 14 : 4, [C[4], C[5]]);
          if (last) for (let k = 0; k < 5; k++) ps.spawn(P.STAR, s.cx + Rg.range(-22, 22), s.cy + Rg.range(-14, 14), 0, -4, Rg.range(0.2, 0.45), Rg.chance(0.5) ? C[5] : WHITE, Rg.range(1, 2.2), Rg.range(0.05, 0.25));
        }
      });
      ps.update(dt);
      if (sm) {
        for (const m of ps.list) if (m.k === P.MOTE) { m.vx -= m.vx * 6.5 * dt; m.vy -= m.vy * 6.5 * dt; }
        for (let i = ripShards.length - 1; i >= 0; i--) {
          const sh = ripShards[i];
          sh.life -= dt;
          if (sh.life <= 0) { ripShards.splice(i, 1); continue; }
          sh.vx -= sh.vx * 5.2 * dt;
          sh.vy -= sh.vy * 5.2 * dt;
          sh.x += sh.vx * dt;
          sh.y += sh.vy * dt;
        }
      }
      lights.update(dt);
    },
    draw(p) {
      if (WIDE) {
        const tF = sm ? 0.042 : WIDE.sweep + 0.02;
        ringSlash(p, WIDE, t, tF);
        const f = (t - tF) / (sm ? WIDE.flareDur : 0.3);
        if ((!sm || t > 0.01) && f > -0.3 && f < 1) glowAlong(p, WIDE, WIDE.R - 1, 0, WIDE.span, sm ? 5.5 : 7, C[6], (uu) => (sm ? 0.28 : 0.35) * (1 - Math.max(0, f)) * o.bloom * Math.pow(Math.sin(Math.PI * uu / WIDE.span), 1.6), 0, 0.12);
      }

      if (sm) {
        for (const s of all) gougeSlash(p, s, t, o.flow, pal5, s === big);
        all.forEach((s, i) => {
          const e = ends[i], g = t - s.t0 - s.sweep * 0.6, last = s === big, life = last ? 0.068 : 0.042;
          if (g > 0 && g < life) {
            const k = 1 - g / life;
            drawTangentGlint(p, e.x, e.y, (last ? 5.2 : 2.6) * ease.outBack(Math.min(1, g / 0.016)) * k, Math.atan2(e.dy, e.dx), pal5, k);
          }
        });
        for (const sh of ripShards) {
          const k = sh.life / sh.max, sp = Math.hypot(sh.vx, sh.vy) || 1, ux = sh.vx / sp, uy = sh.vy / sp;
          const L = sh.len * (0.35 + 0.65 * k);
          const x0 = sh.x - ux * L, y0 = sh.y - uy * L;
          if (k < 0.32) {
            p.dot(sh.x, sh.y, k > 0.16 ? pal5[3] : pal5[2], clamp(k / 0.32, 0.3, 1));
          } else {
            p.line(x0, y0, sh.x - ux * L * 0.4, sh.y - uy * L * 0.4, pal5[2], clamp(k * 1.15, 0.45, 1));
            p.line(sh.x - ux * L * 0.4, sh.y - uy * L * 0.4, sh.x, sh.y, sh.hot && k > 0.58 ? pal5[4] : pal5[3], 1);
          }
        }
        ps.draw(p);
        return;
      }

      // 互換フォールバック (!o.smear || o.clumsy)
      const bScale = o.wide && o.smear ? 1.1 : o.bloom;
      for (const s of all) glowSlash(p, s, t, o.flow, bScale);
      all.forEach((s, i) => {
        const e = ends[i], g = t - s.t0 - s.sweep * 0.6, last = s === big, life = last ? 0.24 : 0.12;
        if (g > 0 && g < life) sparkle(p, e.x, e.y, (last ? 10 : 4) * ease.outBack(Math.min(1, g / 0.04)) * (1 - g / life), C[5], C[3], last ? 0.6 : 0.35);
        const u = t - s.t0, lDur = s.sweep + 0.1;
        if (u > 0 && u < lDur) {
          const h = slashEnd({ ...s, span: s.span * ease.outExpo(clamp(u / s.sweep)) });
          p.glow(h.x, h.y, last ? 40 : 22, C[3], (last ? 0.5 : 0.35) * (1 - u / lDur));
        }
      });
      const q = o.finish ? t - big.t0 - big.sweep : -1;
      if (q > 0.02 && q < 0.14) {
        const k = (q - 0.02) / 0.12, e = ends[ends.length - 1];
        for (const s of slivers) sliver(p, e.x, e.y, s.a + Math.atan2(e.dy, e.dx), s.r + s.v * (q - 0.02), s.arc * (1 - 0.4 * k), k < 0.4 ? C[6] : k < 0.7 ? C[5] : C[4], 1 - k);
      }
      ps.draw(p);
      lights.draw(p);
    },
  };
}
