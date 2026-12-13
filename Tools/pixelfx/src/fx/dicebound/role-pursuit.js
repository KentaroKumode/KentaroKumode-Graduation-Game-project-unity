// DICE BOUND 戦闘ダイス役 3: 〈追撃・対〉(追加ダメージの鋭い斬撃) / 〈追撃・揃〉(多段クロス追撃斬・確定ダメ派手ver)
// Crescent smear recipe adapted from pixelfx dicebound/blade-slash & melee/double-slash (MIT License, Hugo Duprez).
import { Particles, Bits, Lights, P, B, Rng, fit, sparkle, flare, clamp, ease, noise2, TAU, WHITE } from "../../core/index.js";

export const meta = {
  name: "Role 3 Pursuit Slash (DICE BOUND)",
  desc: "Pair: razor-fast amber afterimage crescent slash with spark shower. Triple: blazing 3-stroke escalating cross-slash flurry with critical starburst, shockwave rings and hot ember smoke.",
  tags: ["dicebound", "role", "melee", "slash", "pursuit", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.25,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#4a1c0c", "#a8461e", "#e0782c", "#ffb347", "#fff8e4", "#ffffff"],
    triple: false,
    seed: 33,
  },
};

const CY = -36;

function drawCrescentArc(p, C, cx, cy, R, sy, rot, ta, span, dir, maxW, age, seed) {
  if (span < 0.04 || maxW < 0.4) return;
  const c = Math.cos(rot), sn = Math.sin(rot);
  const thick = age < 0.16, wakeMul = thick ? 1.65 : 1.85;
  const BBox = R + maxW + 6;
  p.shade(cx - BBox, cy - BBox, cx + BBox, cy + BBox, (x, y, out) => {
    const dx = x - cx, dy = y - cy;
    const lx = dx * c + dy * sn, ly = (-dx * sn + dy * c) / sy;
    const r = Math.hypot(lx, ly);
    if (r > R + 1 || r < R - maxW * wakeMul - 2) return;
    let u = (dir * (Math.atan2(ly, lx) - ta)) % TAU;
    if (u < 0) u += TAU;
    if (u > span) return;
    const v = u / span;
    const pinch = (v > 0.80 ? Math.pow(clamp((1 - v) / 0.20), 0.65) : 1) * (v < 0.18 ? Math.pow(clamp(v / 0.18), 0.72) : 1);
    const w = maxW * Math.pow(Math.sin(Math.PI * Math.pow(v, 1.25)), 0.65) * pinch;
    if (w < 0.35) return;
    const q = (R - r) / w;
    if (q < 0 || q > wakeMul) return;
    const st = noise2(u * R * 0.06 - age * 14, (R - r) * 0.35, seed);
    if (q <= 1.0) {
      if (q < 0.22) { out.c = WHITE; out.l = WHITE; out.k = 0.75; }
      else if (q < 0.50) out.c = st > 0.42 ? WHITE : C[4];
      else if (q < 0.80) out.c = st > 0.42 ? C[4] : C[3];
      else out.c = st < -0.25 ? C[1] : C[2];
      out.a = clamp(Math.min(1, v / 0.16) * (1 - age * 1.45), 0, 1);
    } else {
      const wq = (q - 1.0) / (wakeMul - 1.0);
      const a = 0.60 * Math.pow(1 - wq, 1.45) * (1 - age * 1.5);
      if (a < 0.08) return;
      out.c = wq < 0.45 ? C[2] : C[1];
      out.a = clamp(a, 0, 0.75);
    }
  });
}

export function create(o) {
  const C = fit(o.palette, 6), R = new Rng(o.seed), TR = !!o.triple, floor = () => 0;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[4], C[3], C[2]] });
  const bits = new Bits({ ground: floor }), lights = new Lights();

  const strokes = TR
    ? [
        { t0: 0.04, cx: 4,  cy: CY + 4,  rad: 64, sy: 0.64, rot: -0.52, ta: -2.55, span: 2.45, dir: 1,  w: 14, s: 11 },
        { t0: 0.17, cx: -4, cy: CY - 2,  rad: 70, sy: 0.64, rot:  0.54, ta:  0.55, span: 2.55, dir: -1, w: 15, s: 23 },
        { t0: 0.32, cx: 0,  cy: CY,      rad: 86, sy: 0.54, rot: -0.16, ta: -2.65, span: 2.85, dir: 1,  w: 21, s: 37 },
      ]
    : [
        { t0: 0.06, cx: 2,  cy: CY + 2,  rad: 62, sy: 0.64, rot: -0.40, ta: -2.45, span: 2.35, dir: 1,  w: 13, s: 19 },
      ];

  const fired = new Array(strokes.length).fill(false);
  let t = 0;

  return {
    update(dt) {
      t += dt;
      strokes.forEach((sk, idx) => {
        if (!fired[idx] && t >= sk.t0 + 0.04) {
          fired[idx] = true;
          const big = TR && idx === strokes.length - 1;
          lights.add(0, CY, big ? 36 : 20, WHITE, big ? 0.42 : 0.30, 0.14);
          lights.add(0, CY, big ? 52 : 30, C[3], big ? 0.32 : 0.22, 0.26);
          const nSp = big ? 36 : 16;
          for (let i = 0; i < nSp; i++) {
            const ang = sk.rot + R.range(-1.1, 1.1), sp = R.range(70, big ? 230 : 155);
            ps.spawn(P.SPARK, R.range(-14, 14), CY + R.range(-14, 14), Math.cos(ang) * sp * sk.dir, Math.sin(ang) * sp - 28, R.range(0.22, 0.56));
          }
          for (let i = 0; i < (big ? 8 : 3); i++) {
            ps.spawn(P.SMOKE, R.range(-22, 22), CY + R.range(-18, 18), R.range(-25, 25), -R.range(16, 36), R.range(0.35, 0.68), C[2], R.range(2.6, 5.2));
          }
          if (big) {
            for (let i = 0; i < 16; i++) {
              const a = R.range(0, TAU), sp = R.range(60, 165);
              bits.add({
                kind: B.SHARD, x: R.range(-12, 12), y: CY + R.range(-12, 12),
                vx: Math.cos(a) * sp, vy: Math.sin(a) * sp - 42,
                g: 0.78, drag: 0.4, bounce: 0.38,
                life: R.range(0.4, 0.78), a: R.range(0, TAU), va: R.range(-16, 16),
                s: R.range(1.4, 2.5), c: R.pick([WHITE, C[4], C[3]]),
              });
            }
          }
        }
      });
      ps.update(dt); bits.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;
      for (let i = 0; i < strokes.length; i++) {
        const sk = strokes[i], age = t - sk.t0;
        if (age <= 0 || age >= 0.46) continue;
        const head = Math.min(1, age / 0.08);
        const tail = clamp((age - 0.10) / 0.32);
        const curSpan = sk.span * (head - tail * 0.75);
        const curTa = sk.ta + sk.dir * sk.span * tail * 0.75;
        drawCrescentArc(p, C, sk.cx, sk.cy, sk.rad, sk.sy, sk.rot, curTa, curSpan, sk.dir, sk.w * (1 - age * 0.9), age, sk.s);
        if (age < 0.22) {
          const k = 1 - age / 0.22;
          const big = TR && i === strokes.length - 1;
          flare(p, 0, CY, (big ? 44 : 22) * k, 0.85, C);
          p.ring(0, CY, 10 + (big ? 78 : 38) * ease.outCubic(age / 0.22), big ? 2.5 : 1.5, age < 0.08 ? WHITE : C[3], k);
        }
      }
      if (TR && t >= 0.36 && t < 0.82) {
        const ru = (t - 0.36) / 0.46;
        p.ring(0, CY, 18 + 94 * ease.outCubic(ru), Math.max(1, 2.5 * (1 - ru)), C[4], (1 - ru) * 0.85);
      }
      bits.draw(p); ps.draw(p); lights.draw(p);
    },
  };
}
