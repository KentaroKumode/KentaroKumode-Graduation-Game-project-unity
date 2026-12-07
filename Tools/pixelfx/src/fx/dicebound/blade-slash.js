// DICE BOUND 用 (2026-11-14 / Take 2 Polish — Retake 1/5): 剣の通常の一太刀。
// smear: false は元のギャラリー版と 100% 同一。
// smear: true (DICE BOUND 実戦 24fps, climax=f1):
//   - 斬撃の腹が敵 Tofu (x=190..290, y=77..197, 中心 E=[240,136]) のど真ん中を左上→右下へ真っ二つに袈裟斬りするよう軌道刷新 (f1/f2 ともに ~50% が敵胴体に直撃！)。
//   - f0 の抜刀予備閃光を刃の進入位置 (x~158, y~76) へ寄せ、斬撃ベクトル方向へ角度合わせ。
//   - out.k の過剰加算を抑えて steel インク 5 段 (#020308 / #3c4a6a / #5a8ac0 / #b8d0ec / #ffffff) の階調分離を明確化し、凹側 (内縁) に 4x4 Bayer 網点ディザの透ける風切り残像フェザーを追加。
// The crescent, echo, trail, glint and spark recipe is adapted from Sprite Fusion's open-source slash
// (https://www.spritefusion.com/pixel-art-vfx/slash), MIT License, Copyright (c) 2026 Hugo Duprez.
import { Particles, P, Rng, fit, hex, sparkle, clamp, smooth, ease, noise2, TAU, WHITE } from "../../core/index.js";

const FLOW = 2.6;
const INK_SHADOW = hex("#080a12"); // lum ~0.035 -> steel step 0 (#020308)
const INK_DARK   = hex("#303c58"); // lum ~0.23  -> steel step 1 (#3c4a6a)
const INK_MID    = hex("#5c82b8"); // lum ~0.48  -> steel step 2 (#5a8ac0)
const INK_ICE    = hex("#bfd4f0"); // lum ~0.81  -> steel step 3 (#b8d0ec)

export const meta = {
  name: "Blade slash (DICE BOUND)",
  desc: "A tilted crescent whips round in two frames, cools from white to deep blue as it trails off, glints at the tip and throws sparks.",
  tags: ["melee", "slash", "sword", "combat", "directional", "one-shot"],
  size: [136, 104],
  origin: [44, 92],
  duration: 0.75,
  loop: false,
  fps: 30,
  bg: "ground",
  options: {
    palette: ["#212f6b", "#2c58aa", "#3a8bd8", "#62c8f4", "#b8c9e8", "#e8f1ff", "#ffffff"],
    sparks: ["#fff3a6", "#ffe26b", "#ff8a2a", "#f2561d"],
    radius: 42,
    smear: false,
    seed: 2,
  },
};

function onArc(s, r, a) {
  const lx = Math.cos(a) * r, ly = Math.sin(a) * r * s.sy, c = Math.cos(s.rot), n = Math.sin(s.rot);
  return [s.cx + lx * c - ly * n, s.cy + lx * n + ly * c];
}

// 斬撃ベクトル方向に伸びる鋭い抜刀・切っ先剣閃 (丸い radial p.glow 一切なし)
function drawBladeGlint(p, x, y, mainLen, crossLen, diagLen, rot, cMid, cTip, glowK) {
  if (mainLen < 0.8) return;
  const dirs = [
    [rot, mainLen],
    [rot + Math.PI * 0.5, crossLen],
    [rot + Math.PI * 0.25, diagLen],
    [rot - Math.PI * 0.25, diagLen],
  ];
  for (let i = 0; i < dirs.length; i++) {
    const [ang, L] = dirs[i];
    if (L < 0.7) continue;
    const ca = Math.cos(ang), sa = Math.sin(ang);
    p.line(x - ca * L, y - sa * L, x + ca * L, y + sa * L, i === 0 ? cTip : cMid, i < 2 ? 0.92 : 0.78);
    const cL = L * 0.48;
    p.line(x - ca * cL, y - sa * cL, x + ca * cL, y + sa * cL, WHITE, 1);
    if (i < 2 && glowK > 0.01) {
      p.glowLine(x - ca * L * 0.68, y - sa * L * 0.68, x + ca * L * 0.68, y + sa * L * 0.68, 1.4, cMid, glowK);
    }
  }
  p.px(x, y, WHITE);
}

function crescent(p, s, ta, L, W, age) {
  if (Math.abs(L) < 0.02 || W < 0.3) return;
  const R = s.ramp, n = R.length, dir = Math.sign(L), span = Math.abs(L), c = Math.cos(s.rot), sn = Math.sin(s.rot);

  if (s.snap) {
    const thick = age < 0.22;
    const wakeMul = s.wake ? (thick ? 1.62 : 1.85) : 1.05;
    const B = s.R + 4;
    p.shade(s.cx - B, s.cy - B, s.cx + B, s.cy + B, (x, y, out) => {
      const dx = x - s.cx, dy = y - s.cy, lx = dx * c + dy * sn, ly = (-dx * sn + dy * c) / s.sy, r = Math.hypot(lx, ly);
      if (r > s.R + 0.5 || r < s.R - W * wakeMul - 1.5) return;
      let u = (dir * (Math.atan2(ly, lx) - ta)) % TAU;
      if (u < 0) u += TAU;
      if (u > span) return;
      const v = u / span;
      // 始端も切っ先も鋭い針先へ絞る日本刀スミア断面
      const nosePinch = v > 0.80 ? Math.pow(clamp((1 - v) / 0.20), 0.62) : 1;
      const tailPinch = v < 0.20 ? Math.pow(clamp(v / 0.20), 0.72) : 1;
      const w = W * Math.pow(Math.sin(Math.PI * Math.pow(v, 1.32)), 0.68) * nosePinch * tailPinch;
      if (w < 0.32) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > wakeMul) return;

      const strand = noise2(u * s.R * 0.055 * FLOW - age * 11, (s.R - r) * 0.36 * FLOW, s.noiseSeed ?? 31);
      if (thick) {
        if (q <= 1.0) {
          // 刃本体: 白刃縁(18%) → 氷鋼(26%) → 青鋼(30%) → 暗鋼ベベル(26%) をくっきり分離 (過剰な out.k で白飛びさせない)
          if (q < 0.18) {
            out.c = WHITE;
            out.l = WHITE;
            out.k = 0.72;
          } else if (q < 0.44) {
            out.c = strand > 0.48 ? WHITE : strand < -0.42 ? INK_MID : INK_ICE;
          } else if (q < 0.74) {
            out.c = strand > 0.44 ? INK_ICE : strand < -0.44 ? INK_DARK : INK_MID;
          } else {
            out.c = (q > 0.91 && strand < -0.15) ? INK_SHADOW : strand > 0.46 ? INK_MID : INK_DARK;
          }
          out.a = Math.min(1, v / 0.18);
        } else if (s.wake) {
          // 凹側 (q = 1.0..1.62) の 4x4 Bayer 網点ディザ風切り残像フェザー！
          const wq = (q - 1.0) / (wakeMul - 1.0);
          const env = Math.sin(Math.PI * clamp(v, 0.06, 0.94));
          const wAlpha = (0.64 * Math.pow(1 - wq, 1.45) + strand * 0.16) * env;
          if (wAlpha < 0.06) return;
          out.c = wq < 0.38 ? INK_MID : wq < 0.82 ? INK_DARK : INK_SHADOW;
          out.a = clamp(wAlpha, 0, 0.78);
        }
      } else {
        if (q <= 1.0) {
          if (q < 0.34) {
            out.c = age < 0.34 ? WHITE : INK_ICE;
          } else if (q < 0.70) {
            out.c = age < 0.46 ? INK_MID : INK_DARK;
          } else {
            out.c = INK_DARK;
          }
          out.a = Math.min(1, v / 0.24) * (1 - smooth(0.76, 1, age) * 0.58);
        } else if (s.wake && age < 0.52) {
          // f2 の細弧の内側にも薄い 4x4 Bayer 余韻フェザーを残して急激な消失感を防ぐ
          const wq = (q - 1.0) / (wakeMul - 1.0);
          const env = Math.sin(Math.PI * clamp(v, 0.10, 0.92));
          const wAlpha = 0.46 * (1 - age / 0.52) * Math.pow(1 - wq, 1.5) * env;
          if (wAlpha < 0.06) return;
          out.c = wq < 0.45 ? INK_MID : INK_DARK;
          out.a = clamp(wAlpha, 0, 0.56);
        }
      }
    });

    // 両端 (i=0, segs) を避けて弧の中腹外縁にのみ極細 glowLine を添わせ、端の水平コームを完全に防ぐ
    const wr = clamp(W / s.W, 0.15, 1), gs = s.glowScale ?? 1;
    const segs = 14;
    let prev = null;
    for (let i = 1; i < segs; i++) {
      const fU = i / segs;
      const [rx, ry] = onArc(s, s.R - 0.3, ta + dir * span * fU);
      if (prev) {
        const env = Math.pow(Math.sin(Math.PI * fU), 1.35);
        const gk = (thick ? 0.28 : 0.16) * gs * wr * (1 - age * 0.82) * env;
        if (gk > 0.015) {
          p.glowLine(prev[0], prev[1], rx, ry, (thick ? 1.8 : 1.2) * gs, INK_ICE, gk);
        }
      }
      prev = [rx, ry];
    }
    return;
  }

  const B = s.R + 2;
  p.shade(s.cx - B, s.cy - B, s.cx + B, s.cy + B, (x, y, out) => {
    const dx = x - s.cx, dy = y - s.cy, lx = dx * c + dy * sn, ly = (-dx * sn + dy * c) / s.sy, r = Math.hypot(lx, ly);
    if (r > s.R + 0.5 || r < s.R - W - 1) return;
    let u = (dir * (Math.atan2(ly, lx) - ta)) % TAU;
    if (u < 0) u += TAU;
    if (u > span) return;
    const v = u / span, w = W * Math.pow(Math.sin(Math.PI * Math.pow(v, 2.2)), 0.6);
    if (w < 0.35) return;
    const q = (s.R - r) / w;
    if (q < 0 || q > 1) return;
    const strand = noise2(u * s.R * 0.04 * FLOW - age * 10, r * 0.5 * FLOW, 31);
    const ci = q < 0.22 && age < 0.5 ? 0 : Math.round(q * (n - 1) * 0.75 + age * 2.4 - v * 0.8 + 0.4 + (strand > 0.48 ? -1 : strand < -0.55 ? 0.9 : 0));
    out.c = R[n - 1 - clamp(ci, 0, n - 1)];
    out.a = Math.min(1, v / 0.4);
  });
  const gs = s.glowScale ?? 1;
  for (let u = 0; u <= span; u += 0.3) {
    const [x, y] = onArc(s, s.R - W * 0.4, ta + dir * u);
    p.glow(x, y, (5 + W) * gs, R[n - 3], 0.22 * gs * (1 - age) * (u / span));
  }
}

function drawSlash(p, s, t) {
  const u = t - s.t0;
  if (u < 0) return;
  const span = s.a1 - s.a0, head = ease.outExpo(clamp(u / s.sweep)), tail = smooth(s.sweep + s.hold, s.sweep + s.hold + s.trail, u);
  const age = clamp(u / (s.sweep + s.hold + s.trail));
  const endTaper = s.snap ? (1 - smooth(0.45, 1, tail) * 0.78) : 1;
  const wNow = s.snap
    ? s.W * (1 - clamp((u - s.sweep - s.hold) / (s.snapDur ?? 0.055), 0, 1) * (s.snapCut ?? 0.76)) * endTaper
    : s.W * (1 - tail * 0.55);
  if (tail < 1) crescent(p, s, s.a0 + span * tail, span * (head - tail), wNow, age);
  const f = clamp((u - s.sweep - s.hold) / (s.trail + (s.traceFade ?? 0.2)));
  const th = 0.7 * (1 - f);
  if (tail > 0.02 && th > 0 && (!s.dotFade || f < 0.76)) {
    if (s.dotFade) {
      const baseStep = 0.90 / (Math.abs(span) * s.R), kStart = tail * smooth(0.18, 0.95, f) * 0.65;
      for (let idx = 0; ; idx++) {
        const k = idx * baseStep;
        if (k > tail) break;
        if (k < kStart) continue;
        const h = (((idx * 2654435761) >>> 0) % 1000) / 1000;
        const keep = 0.24 + 0.76 * k;
        if (h < Math.pow(f, 0.85) / keep) continue;
        const [x, y] = onArc(s, s.R - 0.5, s.a0 + span * k);
        const col = f < 0.36 ? INK_ICE : f < 0.70 ? INK_MID : INK_DARK;
        p.dot(x, y, col, Math.max(0.32, (1 - f * 0.60) * (0.45 + 0.55 * k)));
      }
    } else {
      for (let k = 0; k <= tail; k += 0.6 / (Math.abs(span) * s.R)) {
        const [x, y] = onArc(s, s.R - 0.5, s.a0 + span * k);
        p.dot(x, y, s.ramp[1], th * (0.4 + 0.6 * k));
      }
    }
  }
}

function tipOf(s) {
  const rTip = s.snap ? s.R - s.W * 0.10 : s.R - s.W * 0.3;
  const [x, y] = onArc(s, rTip, s.a1), [x2, y2] = onArc(s, rTip, s.a1 + Math.sign(s.a1 - s.a0) * (s.snap ? 0.04 : 0.05));
  const l = Math.hypot(x2 - x, y2 - y) || 1;
  return { x, y, dx: (x2 - x) / l, dy: (y2 - y) / l };
}

export function create(o) {
  const C = fit(o.palette, 7), Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, ground: () => 0, sparks: o.sparks });
  const R0 = o.radius, sm = !!o.smear;
  // sm=true: local (10, -28) = 画面 E=[240, 136], K=2.6
  // 真の三日月条件 (sagitta = R*(1-cos(span/2)) > 1.45*W) を満たす R=50, span=2.24 rad の鋭い大三日月を、
  // 敵中心 (10, -28) の左下へオフセットして腹が Tofu (x=190..290, y=77..197) のど真ん中を左上→右下へ袈裟斬りする配置！
  const a0 = sm ? -1.94 : -2.55;
  const a1 = sm ? 0.14 : 0.95;
  const A = sm
    ? { cx: -11.5, cy: -15.5, R: 50, sy: 0.76, rot: 0.12, a0, a1, W: 19.0, t0: 0.088, sweep: 0.018, hold: 0.014, trail: 0.25, ramp: C, snap: true, snapDur: 0.018, snapCut: 0.76, glowScale: 0.90, traceFade: 0.20, dotFade: true, wake: true, noiseSeed: 31 }
    : { cx: 6, cy: -26, R: R0, sy: 0.6, rot: -0.38, a0, a1, W: 12, t0: 0, sweep: 0.06, hold: 0.06, trail: 0.24, ramp: C };
  const E = sm
    ? { ...A, R: 39.5, W: 4.6, a0: a0 + (a1 - a0) * 0.12, a1: a1 - (a1 - a0) * 0.08, t0: 0.092, sweep: 0.017, hold: 0.010, trail: 0.16, ramp: C.slice(0, 6), snap: true, snapDur: 0.016, snapCut: 0.80, glowScale: 0.60, traceFade: 0.12, dotFade: true, wake: false, noiseSeed: 57 }
    : { ...A, R: R0 * (33 / 42), W: R0 * (4.5 / 42), a0: a0 + (a1 - a0) * 0.1, a1: a1 - (a1 - a0) * (0.15 / 3.5), t0: 0.017, hold: 0.03, trail: 0.2, ramp: C.slice(0, 6) };
  // f0 抜刀閃光位置: 刃の進入点 (a0 からわずかに斬撃進行側 = 画面 x~163, y~77) + 接線角度 (~0.64 rad)
  const [sx0, sy0] = onArc(A, A.R - 1.5, a0 + 0.04);
  const [sx1, sy1] = onArc(A, A.R - 1.5, a0 + 0.09);
  const startAng = Math.atan2(sy1 - sy0, sx1 - sx0);
  const tip = tipOf(A);

  const slashStreaks = [];
  let t = 0, landed = false;
  return {
    update(dt) {
      t += dt;
      if (!landed && t >= A.t0 + A.sweep) {
        landed = true;
        if (sm) {
          for (let i = 0; i < 7; i++) {
            const a = Math.atan2(tip.dy, tip.dx) + Rg.range(-0.36, 0.32);
            const sp = Rg.range(80, 175);
            slashStreaks.push({
              x: tip.x, y: tip.y,
              vx: Math.cos(a) * sp, vy: Math.sin(a) * sp,
              life: Rg.range(0.14, 0.28), max: 0,
              len: Rg.range(4.2, 8.0), hot: i < 4,
            });
          }
          const fracs = [0.28, 0.46, 0.64, 0.80, 0.93];
          const lives = [0.18, 0.23, 0.28, 0.33, 0.365];
          for (let i = 0; i < fracs.length; i++) {
            const a = a0 + (a1 - a0) * fracs[i];
            const [x, y] = onArc(A, A.R - 1.0, a), [x2, y2] = onArc(A, A.R - 1.0, a + 0.04);
            const l = Math.hypot(x2 - x, y2 - y) || 1, sp = Rg.range(46, 84);
            slashStreaks.push({
              x, y,
              vx: ((x2 - x) / l) * sp, vy: ((y2 - y) / l) * sp,
              life: lives[i], max: 0,
              len: Rg.range(3.4, 6.0), hot: (i & 1) === 0,
            });
          }
          for (const st of slashStreaks) st.max = st.life;
        } else {
          for (let i = 0; i < 10; i++) {
            const a = Math.atan2(tip.dy, tip.dx) + Rg.range(-0.5, 0.5), sp = Rg.range(150, 400);
            ps.spawn(P.SPARK, tip.x, tip.y, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.12, 0.35));
          }
          for (let i = 0; i < 16; i++) {
            const a = a0 + (a1 - a0) * Rg.range(0.3, 1), [x, y] = onArc(A, A.R, a);
            const ox = x - A.cx, oy = y - A.cy, l = Math.hypot(ox, oy) || 1, sp = Rg.range(30, 100);
            ps.spawn(P.MOTE, x, y, (ox / l) * sp, (oy / l) * sp - 10, Rg.range(0.25, 0.55), C[4 + Rg.int(0, 1)], 0.6);
          }
        }
      }
      if (sm) {
        for (let i = slashStreaks.length - 1; i >= 0; i--) {
          const st = slashStreaks[i];
          st.life -= dt;
          if (st.life <= 0) { slashStreaks.splice(i, 1); continue; }
          st.vx -= st.vx * 5.8 * dt;
          st.vy = st.vy - st.vy * 5.8 * dt + 22 * dt;
          st.x += st.vx * dt;
          st.y += st.vy * dt;
        }
      } else {
        ps.update(dt);
      }
    },
    draw(p) {
      if (sm) {
        // f0..f2 (t < A.t0): 刃の進入点 (x~163, y~77) から斬撃ベクトル方向へ鋭く伸びる 3 コマ抜刀予備閃光！
        if (t < A.t0) {
          const wu = clamp(t / A.t0);
          const sc = 0.55 + 0.65 * ease.outCubic(wu);
          drawBladeGlint(p, sx0, sy0, 7.6 * sc, 3.6 * sc, 2.6 * sc, startAng, INK_MID, INK_ICE, 0.32 * sc);
          return;
        }
        drawSlash(p, E, t);
        drawSlash(p, A, t);
        const g = t - (A.t0 + A.sweep * 0.6), gLife = 0.11;
        if (g > 0 && g < gLife) {
          const gk = 1 - g / gLife;
          const tipAng = Math.atan2(tip.dy, tip.dx);
          drawBladeGlint(p, tip.x, tip.y, 6.0 * gk, 3.4 * gk, 2.5 * gk, tipAng, INK_MID, INK_ICE, 0.28 * gk);
        }
        for (const st of slashStreaks) {
          const k = st.life / st.max;
          const sp = Math.hypot(st.vx, st.vy) || 1, ux = st.vx / sp, uy = st.vy / sp;
          const L = st.len * (0.35 + 0.65 * k);
          if (st.y > -2 || st.x > 88) continue;
          if (k < 0.36) {
            p.dot(st.x, st.y, k > 0.18 ? INK_MID : INK_DARK, clamp(k / 0.36, 0.32, 1));
          } else {
            p.line(st.x - ux * L, st.y - uy * L, st.x - ux * L * 0.4, st.y - uy * L * 0.4, INK_MID, clamp(k * 1.2, 0.4, 1));
            p.line(st.x - ux * L * 0.4, st.y - uy * L * 0.4, st.x, st.y, st.hot && k > 0.68 ? WHITE : INK_ICE, 1);
          }
        }
        return;
      }

      drawSlash(p, E, t);
      drawSlash(p, A, t);
      const g = t - A.sweep * 0.6, gLife = 0.22;
      if (g > 0 && g < gLife) sparkle(p, tip.x, tip.y, 9 * ease.outBack(Math.min(1, g / 0.05)) * (1 - g / gLife), C[5], C[3], 0.6);
      const lDur = 0.3;
      if (t < lDur) {
        const [x, y] = onArc(A, A.R - 4, A.a0 + (A.a1 - A.a0) * ease.outExpo(clamp(t / A.sweep)));
        p.glow(x, y, 40, C[3], 0.5 * (1 - t / lDur));
      }
      ps.draw(p);
    },
  };
}
