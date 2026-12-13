// DICE BOUND 戦闘ダイス役 1: 〈特別・対〉(小さいキラキラ・ラッキー感＋光の斬撃) / 〈極・揃〉(極太斜め一閃・処刑衝撃)
// Adapted using pixelfx core + pickups/collect-burst & dicebound/blade-slash recipes (MIT License, Hugo Duprez).
import { Particles, Bits, Lights, P, B, Rng, fit, sparkle, flare, clamp, smooth, ease, noise2, TAU, WHITE } from "../../core/index.js";
import { glint } from "../pickups/_lib.js";

export const meta = {
  name: "Role 1 Special / Extreme (DICE BOUND)",
  desc: "Pair: lucky curling twinkles and a crisp diagonal beam-slash. Triple: full-stage platinum-gold execution cleave with starburst, shockwaves, tumbling shards and sparks.",
  tags: ["dicebound", "role", "holy", "slash", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.35,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#2a2622", "#6a5c48", "#b8923e", "#f0d68a", "#fffbe8", "#ffffff"],
    triple: false,
    seed: 11,
  },
};

const CY = -36; // Goblin chest at (240, 168)

function drawDiagonalSlash(p, C, x0, y0, x1, y1, uHead, uTail, maxW, age) {
  if (uHead <= uTail + 0.01) return;
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy) || 1;
  const ux = dx / L, uy = dy / L, nx = -uy, ny = ux;
  const pad = maxW * 2.2 + 6;
  const bx0 = Math.min(x0, x1) - pad, bx1 = Math.max(x0, x1) + pad;
  const by0 = Math.min(y0, y1) - pad, by1 = Math.max(y0, y1) + pad;
  p.shade(bx0, by0, bx1, by1, (x, y, out) => {
    const rx = x - x0, ry = y - y0;
    const al = (rx * ux + ry * uy) / L;
    if (al < uTail || al > uHead) return;
    const v = (al - uTail) / Math.max(0.01, uHead - uTail);
    const taper = Math.pow(Math.sin(Math.PI * v), 0.65) * (0.45 + 0.65 * v);
    const w = maxW * taper;
    if (w < 0.35) return;
    const d = Math.abs(rx * nx + ry * ny);
    if (d > w * 1.9) return;
    const q = d / w;
    const st = noise2(al * 18 - age * 14, d * 0.4, 17);
    if (q <= 1.0) {
      if (q < 0.30) { out.c = WHITE; out.l = WHITE; out.k = 0.8; out.a = 1; }
      else if (q < 0.64) { out.c = st > 0.35 ? WHITE : C[4]; out.a = 0.96; }
      else { out.c = st > 0.4 ? C[4] : C[3]; out.a = 0.88; }
    } else {
      const wq = (q - 1.0) / 0.9;
      const a = 0.56 * Math.pow(1 - wq, 1.5);
      if (a < 0.08) return;
      out.c = wq < 0.45 ? C[3] : C[2];
      out.a = a;
    }
  });
}

export function create(o) {
  const C = fit(o.palette, 6), R = new Rng(o.seed), TR = !!o.triple, floor = () => 0;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[4], C[3], C[2]] });
  const bits = new Bits({ ground: floor }), lights = new Lights();

  // Pair: lucky curling twinkles (collect-burst recipe)
  const stars = Array.from({ length: TR ? 24 : 22 }, (_, i) => {
    const a = (i / (TR ? 24 : 22)) * TAU + R.range(-0.22, 0.22);
    const sp = R.range(TR ? 135 : 95, TR ? 245 : 185);
    return {
      x: R.range(-10, 10), y: CY + R.range(-8, 8), a, sp,
      turn: (i % 2 ? 1 : -1) * R.range(2.2, 4.6),
      life: R.range(0.55, 0.98), age: 0,
      size: i % 3 === 0 ? (TR ? 5 : 4) : R.range(2.2, 3.6),
      tr: [], c: i % 3 === 0 ? WHITE : C[4], ph: R.range(0, TAU),
      delay: TR ? 0.14 : 0.02 + R.range(0, 0.12),
    };
  });

  let t = 0, hitDone = false;

  return {
    update(dt) {
      t += dt;
      const tHit = TR ? 0.12 : 0.20;
      if (!hitDone && t >= tHit) {
        hitDone = true;
        lights.add(0, CY, TR ? 40 : 22, WHITE, TR ? 0.45 : 0.32, TR ? 0.18 : 0.14);
        lights.add(0, CY, TR ? 58 : 32, C[3], TR ? 0.36 : 0.25, TR ? 0.32 : 0.22);
        const nSp = TR ? 54 : 22;
        for (let i = 0; i < nSp; i++) {
          const u = R.range(-0.9, 0.9);
          const bx = TR ? u * 155 : u * 62;
          const by = CY - (TR ? u * 105 : u * 44);
          const ang = Math.atan2(-0.68, 1) + R.range(-0.85, 0.85);
          const sp = R.range(TR ? 90 : 60, TR ? 240 : 145);
          ps.spawn(P.SPARK, bx, by, Math.cos(ang) * sp, Math.sin(ang) * sp - 24, R.range(0.24, 0.62));
        }
        if (TR) {
          for (let i = 0; i < 34; i++) {
            const sx = R.range(-36, 36), sy = CY + R.range(-44, 32);
            const above = (sy - CY) < -0.68 * sx;
            bits.add({
              kind: B.SHARD, x: sx, y: sy,
              vx: (above ? 1 : -1) * R.range(38, 140) + R.range(-28, 28),
              vy: above ? -R.range(48, 125) : -R.range(16, 62),
              g: 0.75, drag: 0.45, bounce: 0.42,
              life: R.range(0.55, 1.05), a: R.range(0, TAU), va: R.range(-16, 16),
              s: R.range(1.6, 3.0), c: R.pick([WHITE, C[4], C[3], C[2]]),
            });
          }
          for (let i = 0; i < 10; i++) {
            ps.spawn(P.SMOKE, R.range(-28, 28), CY + R.range(-28, 24), R.range(-22, 22), -R.range(18, 42), R.range(0.45, 0.80), C[3], R.range(3.5, 6.0));
          }
        }
      }
      for (const s of stars) {
        if (t < s.delay || s.age > s.life) continue;
        s.age += dt;
        s.tr.unshift([s.x, s.y]);
        if (s.tr.length > 4) s.tr.pop();
        s.a += s.turn * dt * Math.max(0, 1 - s.age * 1.4);
        s.sp -= s.sp * 4.0 * dt;
        s.x += Math.cos(s.a) * s.sp * dt;
        s.y += Math.sin(s.a) * s.sp * dt + 8 * s.age * dt;
        if (s.y > -2) { s.y = -2; s.a = -Math.abs(s.a); s.sp *= 0.45; }
      }
      ps.update(dt); bits.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;
      if (!TR) {
        // Pair: lucky sparkling pop + razor diagonal light slash!
        if (t < 0.24) {
          const u = t / 0.24;
          p.ring(0, CY, 6 + 30 * ease.outExpo(u), 1.4, u < 0.35 ? WHITE : C[4], 1 - u);
          sparkle(p, 0, CY, 11 * Math.sin(u * Math.PI), WHITE, C[3]);
        }
        const st = t - 0.16;
        if (st > 0 && st < 0.44) {
          const cu = st / 0.44;
          drawDiagonalSlash(p, C, -86, CY + 62, 90, CY - 60, Math.min(1, cu * 3.6), Math.max(0, (cu - 0.22) * 1.32), 5.6 * (1 - cu * 0.52), st);
          if (cu < 0.38) flare(p, 0, CY, 30 * (1 - cu / 0.38), 0.72, C);
        }
      } else {
        // Triple (極・揃): dramatic execution charge flash -> full-screen razor cleave -> starburst & shockwaves!
        if (t < 0.14) {
          const u = t / 0.14;
          sparkle(p, 0, CY, 16 * u, WHITE, C[3], 0.35);
          p.ring(0, CY, 38 * (1 - u) + 6, 1.5, C[4], u);
        }
        const st = t - 0.12;
        if (st > 0 && st < 0.56) {
          const cu = st / 0.56;
          drawDiagonalSlash(p, C, -230, CY + 148, 234, CY - 146, Math.min(1, cu * 4.8), Math.max(0, (cu - 0.24) * 1.32), 11.5 * (1 - cu * 0.54), st);
          if (cu < 0.42) {
            const k = 1 - cu / 0.42;
            flare(p, 0, CY, 62 * k, 0.85, C);
            // Horizontal execution slit flare
            p.line(-190 * k, CY, 190 * k, CY, WHITE, 0.96 * k);
            p.line(-150 * k, CY - 1, 150 * k, CY - 1, C[4], 0.75 * k);
            p.line(-150 * k, CY + 1, 150 * k, CY + 1, C[3], 0.75 * k);
            p.glowLine(-160 * k, CY, 160 * k, CY, 3, C[3], 0.38 * k);
          }
          p.ring(0, CY, 16 + 118 * ease.outCubic(cu), Math.max(1, 3.2 * (1 - cu)), cu < 0.3 ? WHITE : C[4], 1 - cu);
          if (cu > 0.08) {
            const cu2 = (cu - 0.08) / 0.92;
            p.ring(0, CY, 10 + 82 * ease.outCubic(cu2), 1.5, C[3], (1 - cu2) * 0.85);
          }
        }
      }
      // Curving lucky star glints
      for (const s of stars) {
        if (t < s.delay || s.age > s.life) continue;
        const k = 1 - s.age / s.life, tw = 0.65 + 0.35 * Math.sin(s.age * 24 + s.ph);
        s.tr.forEach(([x, y], idx) => idx > 0 && p.dot(x, y, idx < 2 ? C[4] : C[3], (1 - idx / 4) * k));
        if (k < 0.25 && Math.sin(s.age * 38 + s.ph) < 0) continue;
        glint(p, s.x, s.y, Math.max(1, Math.round(s.size * tw * Math.min(1, k * 2.4))), s.c, 0.5 * k);
      }
      bits.draw(p); ps.draw(p); lights.draw(p);
    },
  };
}
