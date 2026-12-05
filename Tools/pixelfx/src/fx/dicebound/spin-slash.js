// DICE BOUND 用 (2026-11-24 / Take 1 Polish): melee/spin-slash の写し。
// smear: false (既定) は元と 1 バイトも変わらない。
// smear: true (weapon-sword-crit 前半 f0..f5, cut=f3):
//   - f0 の u=0 単一丸 glow バグ、lights.add / sparkle / glowAlong の丸ボケ塊を全廃。
//   - holy インク全 5 段 (#2a2622 黒銅影 → #6a5c48 古銅 → #b8923e 黄金 → #f0d68a 明金 → #fffbe8 白金) を使った中空ベベル旋風リング。
//   - f3 (cut 1) で鋭く閉じた白金旋風輪を刻みつつ、f9 (climax 十字斬) が主役になるよう密度・太さを最適制御し、f4〜 点間引きで消す。
// The crescent shading, cooling ramp, dotted trace, glint and spark recipe is adapted from Sprite Fusion's
// open-source slash (https://www.spritefusion.com/pixel-art-vfx/slash), MIT License, Copyright (c) 2026 Hugo Duprez.
import { Particles, Lights, P, PF, Rng, fit, hex, sparkle, clamp, smooth, ease, noise2, rand, TAU, WHITE } from "../../core/index.js";
import { swing, onSwing, travel, smear, trace, glowAlong } from "../melee/_lib.js";

const HOLY_DARK   = hex("#120e0b"); // lum ~0.06 -> holy step 0 (#2a2622)
const HOLY_BRONZE = hex("#584a36"); // lum ~0.29 -> holy step 1 (#6a5c48)
const HOLY_GOLD   = hex("#9e7a34"); // lum ~0.49 -> holy step 2 (#b8923e)
const HOLY_BRIGHT = hex("#e6ca7e"); // lum ~0.78 -> holy step 3 (#f0d68a)

export const meta = {
  name: "Spin slash (DICE BOUND)",
  desc: "The blade whirls once round the waist on a tilted plane, behind the body and back in front; the closed ring flares white, dissolves into a dotted trace and throws sparks.",
  tags: ["dicebound", "melee", "slash", "spin", "sword", "one-shot"],
  size: [208, 104],
  origin: [104, 84],
  duration: 0.8,
  loop: false,
  fps: 30,
  bg: "ground",
  actor: 2,
  options: {
    palette: ["#16224a", "#1f4a86", "#2a7fc0", "#48b8ec", "#9fe2ff", "#e2f7ff", "#ffffff"],
    sparks: ["#fff3a6", "#ffe26b", "#ff8a2a", "#f2561d"],
    radius: 46,
    smear: false,
    seed: 3,
  },
};

function drawSpinGlint(p, x, y, mainLen, subLen, rot, glowK) {
  if (mainLen < 0.8) return;
  const dirs = [
    [rot, mainLen],
    [rot + Math.PI * 0.5, mainLen * 0.65],
    [rot + Math.PI * 0.25, subLen],
    [rot - Math.PI * 0.25, subLen],
  ];
  for (let i = 0; i < dirs.length; i++) {
    const [ang, L] = dirs[i];
    if (L < 0.8) continue;
    const ca = Math.cos(ang), sa = Math.sin(ang);
    p.line(x - ca * L, y - sa * L, x + ca * L, y + sa * L, i < 2 ? HOLY_BRIGHT : HOLY_GOLD, 0.88);
    p.line(x - ca * L * 0.5, y - sa * L * 0.5, x + ca * L * 0.5, y + sa * L * 0.5, WHITE, 1);
    if (i < 2 && glowK > 0.01) {
      p.glowLine(x - ca * L * 0.7, y - sa * L * 0.7, x + ca * L * 0.7, y + sa * L * 0.7, 1.4, HOLY_BRIGHT, glowK);
    }
  }
  p.px(x, y, WHITE);
}

function rimGlowSegments(p, s, r, u0, u1, rad, col, kFn, half) {
  if (u1 - u0 < 0.08) return;
  const step = 0.26;
  let prev = null, prevG = 0;
  for (let u = u0; u <= u1 + 1e-4; u += step) {
    const uu = Math.min(u, u1);
    const g = s.a0 + s.dir * uu;
    const ok = !half || (Math.sin(g) < 0 ? -1 : 1) === half;
    const pt = onSwing(s, r, uu);
    if (prev && ok && (!half || (Math.sin(prevG) < 0 ? -1 : 1) === half)) {
      const kk = typeof kFn === "function" ? kFn(uu) : kFn;
      if (kk > 0.012) p.glowLine(prev[0], prev[1], pt[0], pt[1], rad, col, kk);
    }
    prev = pt;
    prevG = g;
    if (uu >= u1) break;
  }
}

export function create(o) {
  const C = fit(o.palette, 7), n = C.length, Rg = new Rng(o.seed), R0 = o.radius, sm = !!o.smear;
  const SW = sm ? 0.072 : 0.17;
  const FLARE = sm ? 0.13 : 0.3;
  const turn = (tt) => 1 - Math.pow(1 - clamp(tt / SW), 1.6);
  const passedAt = (f) => SW * (1 - Math.pow(1 - clamp(f), 1 / 1.6));
  const ps = new Particles({ rng: Rg, ground: () => 0, sparks: o.sparks }), lights = new Lights();
  const A = swing({ cx: 0, cy: sm ? -20 : -17, R: sm ? 45 : R0, sy: sm ? 0.25 : 0.27, rot: -0.10, a0: 0.5, dir: -1, k: sm ? 0.13 : 0.15 });
  const E = { ...A, R: A.R * 0.80, k: sm ? 0.09 : 0.1 };
  const W = sm ? 6.8 : 16, WE = sm ? 2.2 : 5;
  const DIM = [C[0], C[0], C[1], C[2], C[3], C[4], C[5]];
  const spinStreaks = [];
  let t = 0, closed = false, lastU = 0;

  const body = (p, s, w0, lag, half, rim) => {
    const U = TAU * turn(t - lag), ramp = half < 0 ? DIM : C;
    if (U < 0.04 || t - lag > SW + (sm ? 0 : 0.02)) return;
    if (sm) {
      smear(p, s, 0, U, w0, (u, r, out) => {
        const age = Math.max(0, t - lag - passedAt(u / TAU)), lead = U - u;
        const nose = lead < 0.35 ? Math.pow(clamp(lead / 0.35), 0.65) : 1;
        const w = w0 * nose * (0.28 + 0.72 * Math.exp(-age / 0.032)) * Math.pow(clamp(u / 1.15), 0.72);
        if (w < 0.40) return;
        const q = (s.R - r) / w;
        if (q < 0 || q > 1) return;
        const st = noise2(u * 6.5 - t * 28, r * 0.6, rim ? 19 : 41);
        if (half < 0) {
          out.c = q < 0.30 ? HOLY_BRIGHT : q < 0.62 ? HOLY_GOLD : q < 0.85 ? HOLY_BRONZE : HOLY_DARK;
        } else if (rim) {
          out.c = q < 0.24 && age < 0.045 ? WHITE : q < 0.52 ? (st > 0.4 ? WHITE : HOLY_BRIGHT) : q < 0.78 ? HOLY_GOLD : q < 0.91 ? HOLY_BRONZE : HOLY_DARK;
        } else {
          out.c = q < 0.45 ? HOLY_GOLD : q < 0.80 ? HOLY_BRONZE : HOLY_DARK;
        }
        out.a = Math.min(1, u / 0.85 + 0.22);
      }, half);
      return;
    }
    smear(p, s, 0, U, w0, (u, r, out) => {
      const age = t - lag - passedAt(u / TAU), lead = U - u;
      const w = w0 * Math.pow(clamp(lead / 0.85), 0.5) * (0.3 + 0.7 * Math.exp(-age / 0.075)) * Math.pow(clamp(u / 1.3), 0.7);
      if (w < 0.45) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > 1) return;
      const ci = rim && q < 0.26 && age < 0.06 ? 0 : Math.round(q * (n - 1) * 0.7 + age * 13 + (rim ? 0.4 : 1.4));
      out.c = ramp[n - 1 - clamp(ci, 0, n - 1)];
      out.a = Math.min(1, u / 1.1 + 0.2);
    }, half);
  };

  const ring = (p, half) => {
    if (sm) {
      if (t <= 0.002) return;
      if (t < SW) {
        const U = TAU * turn(t);
        body(p, E, WE, 0.011, half, false);
        body(p, A, W, 0, half, true);
        rimGlowSegments(p, A, A.R - 0.6, 0, U, 1.5, HOLY_BRIGHT, (u) => (half < 0 ? 0.14 : 0.24) * Math.exp(-(t - passedAt(u / TAU)) / 0.042), half);
        return;
      }
      // f3 (cut 1): 中空 5 階調ベベルの鋭い白金旋風輪 → f4 で即細輪へ落として点間引きへ
      const f = (t - SW) / FLARE;
      if (f < 1) {
        const thick = f < 0.22;
        const R = A.R + 4.0 * ease.outCubic(f);
        const thBase = thick ? (half < 0 ? 4.8 : 8.6) : Math.max(0.80, (half < 0 ? 1.4 : 2.1) * Math.pow(1 - (f - 0.22) / 0.78, 1.35) + 0.30);
        const S = { ...A, R };
        smear(p, S, 0, TAU, thBase + 1.5, (u, r, out) => {
          const st = noise2(u * 7.2 - f * 8, r * 0.55, 23);
          const th = thBase * (0.82 + 0.22 * Math.sin(u * 1.0 + 0.9));
          const q = (R - r) / th;
          if (q < 0 || q > 1) return;
          if (thick) {
            if (half < 0) {
              out.c = q < 0.28 ? HOLY_BRIGHT : q < 0.60 ? HOLY_GOLD : q < 0.84 ? HOLY_BRONZE : HOLY_DARK;
            } else {
              out.c = q < 0.28 ? WHITE : q < 0.54 ? (st > 0.38 ? WHITE : HOLY_BRIGHT) : q < 0.78 ? (st < -0.45 ? HOLY_BRONZE : HOLY_GOLD) : q < 0.91 ? HOLY_BRONZE : HOLY_DARK;
              if (q < 0.26) { out.l = WHITE; out.k = 0.55; }
            }
            out.a = q > 0.86 ? 0.72 : 1;
          } else {
            out.c = f < 0.46 ? (q < 0.45 ? HOLY_BRIGHT : HOLY_GOLD) : f < 0.74 ? (q < 0.5 ? HOLY_GOLD : HOLY_BRONZE) : HOLY_BRONZE;
            out.a = f < 0.52 ? 1 : 1.52 - f;
          }
        }, half);
        rimGlowSegments(p, S, R - 0.5, 0, TAU, thick ? 2.0 : 1.2, HOLY_BRIGHT, (thick ? (half < 0 ? 0.18 : 0.32) : 0.16) * (1 - f * 0.82), half);
      }
      // 点間引きの輪残像 (純点線では発光なし)
      const df = clamp((t - SW - 0.042) / 0.155);
      if (t > SW + 0.042 && df < 1) {
        const baseStep = 1.25 / Math.max(4, A.R);
        for (let idx = 0; ; idx++) {
          const u = idx * baseStep;
          if (u > TAU) break;
          const g = A.a0 + A.dir * u;
          if (half && (Math.sin(g) < 0 ? -1 : 1) !== half) continue;
          if (rand(idx * 17 + 5, 11, 29) < Math.pow(df, 0.85)) continue;
          const [x, y] = onSwing(A, A.R + 2.2, u);
          const col = df < 0.42 ? HOLY_BRIGHT : df < 0.75 ? HOLY_GOLD : HOLY_BRONZE;
          p.dot(x, y, col, Math.max(0.28, 1 - df * 0.65));
        }
      }
      return;
    }

    body(p, E, WE, 0.025, half, false);
    body(p, A, W, 0, half, true);
    if (t < SW + 0.04) glowAlong(p, A, A.R - 5, 0, TAU * turn(t), 14, C[3], (u) => (half < 0 ? 0.2 : 0.3) * Math.exp(-(t - passedAt(u / TAU)) / 0.08), half);
    if (t < SW) return;
    const f = (t - SW) / FLARE, ramp = half < 0 ? DIM : C;
    if (f < 1) {
      const R = A.R + 6 * ease.outCubic(f), th = f < 0.13 ? 9 : Math.max(1, 6 * Math.pow(1 - f, 1.5) + 0.5), S = { ...A, R };
      const step = f < 0.13 ? 6 : f < 0.3 ? 5 : f < 0.55 ? 4 : 3;
      smear(p, S, 0, TAU, th, (u, r, out) => {
        const q = (R - r) / th;
        if (q < 0 || q > 1) return;
        out.c = f < 0.13 ? (q < 0.6 ? WHITE : ramp[5]) : q < 0.45 ? ramp[step] : ramp[step - 1];
        out.a = f < 0.4 ? 1 : 1.3 - f;
      }, half);
      glowAlong(p, S, R - 2, 0, TAU, 14, C[4], 0.32 * (1 - f) * (1 - f), half);
    }
    const k = 1 - clamp((t - SW - 0.06) / 0.4);
    if (k > 0) trace(p, A, A.R - 0.5, 0, TAU, ramp[4], (u) => clamp(k * 1.5 - rand(Math.floor(u * 30), 5) * 0.8) * 0.95, half);
  };

  return {
    update(dt) {
      t += dt;
      if (sm) {
        const U = TAU * turn(t);
        if (t < SW) {
          for (let u = lastU; u < U; u += 1.25) {
            const tr = travel(A, u), sp = Rg.range(42, 82);
            spinStreaks.push({
              x: tr.x, y: tr.y,
              vx: tr.dx * sp, vy: tr.dy * sp * 0.65 - Rg.range(3, 10),
              life: Rg.range(0.075, 0.13), max: 0,
              len: Rg.range(3.2, 5.2), back: Math.sin(tr.a) < 0, hot: false,
            });
            spinStreaks[spinStreaks.length - 1].max = spinStreaks[spinStreaks.length - 1].life;
          }
          lastU = U;
        }
        if (!closed && t >= SW) {
          closed = true;
          // 旋風輪の両端接線と正面から鋭い金火花線を飛ばす (丸い lights.add は使わない)
          for (const uSp of [0.15, 1.35, 2.85, 4.45, 5.95, 6.20]) {
            const tr = travel(A, uSp);
            const a = Math.atan2(tr.dy, tr.dx) + Rg.range(-0.26, 0.26), sp = Rg.range(78, 155);
            const life = Rg.range(0.065, 0.13);
            spinStreaks.push({
              x: tr.x, y: tr.y,
              vx: Math.cos(a) * sp, vy: Math.sin(a) * sp - Rg.range(4, 14),
              life, max: life,
              len: Rg.range(4.0, 7.2), back: Math.sin(tr.a) < 0, hot: true,
            });
          }
        }
        for (let i = spinStreaks.length - 1; i >= 0; i--) {
          const st = spinStreaks[i];
          st.life -= dt;
          if (st.life <= 0) { spinStreaks.splice(i, 1); continue; }
          st.vx -= st.vx * 5.8 * dt;
          st.vy -= st.vy * 5.8 * dt;
          st.x += st.vx * dt;
          st.y += st.vy * dt;
        }
        return;
      }

      const U = TAU * turn(t);
      if (t < SW) {
        for (let u = lastU; u < U; u += 0.3) {
          const tr = travel(A, u), ox = tr.x - A.cx, oy = tr.y - A.cy, l = Math.hypot(ox, oy) || 1, sp = Rg.range(40, 120);
          ps.spawn(P.MOTE, tr.x, tr.y, tr.dx * sp + (ox / l) * sp * 0.35, tr.dy * sp * 0.6 - Rg.range(4, 16), Rg.range(0.22, 0.45), C[4 + Rg.int(0, 1)], 0.55, 0, Math.sin(tr.a) < 0 ? PF.BACK : 0);
        }
        lastU = U;
      }
      if (!closed && t >= SW) {
        closed = true;
        lights.add(A.cx, A.cy + 4, 90, C[3], 0.4, 0.4);
        const end = travel(A, TAU);
        for (let i = 0; i < 9; i++) {
          const a = Math.atan2(end.dy, end.dx) + Rg.range(-0.45, 0.35), sp = Rg.range(160, 360);
          ps.spawn(P.SPARK, end.x, end.y, Math.cos(a) * sp, Math.sin(a) * sp - Rg.range(20, 70), Rg.range(0.14, 0.36));
        }
        for (let i = 0; i < 16; i++) {
          const u = Rg.range(0, TAU), tr = travel(A, u), sp = Rg.range(110, 260);
          ps.spawn(P.SPARK, tr.x, tr.y, tr.dx * sp, tr.dy * sp - Rg.range(20, 80), Rg.range(0.12, 0.32), 0, 1, 0, Math.sin(tr.a) < 0 ? PF.BACK : 0);
        }
        for (let i = 0; i < 6; i++) {
          const u = Rg.range(0, TAU), [x, y] = onSwing(A, A.R + Rg.range(-1, 3), u);
          ps.spawn(P.STAR, x, y, 0, -Rg.range(2, 8), Rg.range(0.25, 0.5), Rg.chance(0.5) ? C[5] : WHITE, Rg.range(1.2, 2.6), Rg.range(0.04, 0.16), Math.sin(A.a0 + A.dir * u) < 0 ? PF.BACK : 0);
        }
      }
      ps.update(dt);
      lights.update(dt);
    },
    drawBack(p) {
      ring(p, -1);
      if (sm) {
        for (const st of spinStreaks) {
          if (!st.back) continue;
          const k = st.life / st.max, sp = Math.hypot(st.vx, st.vy) || 1, ux = st.vx / sp, uy = st.vy / sp;
          const L = st.len * (0.35 + 0.65 * k);
          p.line(st.x - ux * L, st.y - uy * L, st.x, st.y, k > 0.5 ? HOLY_GOLD : HOLY_BRONZE, clamp(k * 1.2, 0.32, 1));
        }
        return;
      }
      ps.draw(p, "back");
    },
    draw(p) {
      if (sm) {
        if (t <= 0.002) {
          // f0: 右手元からの鋭い抜刀予備閃光 (丸ボケなし)
          const [sx, sy] = onSwing(A, A.R - 2, 0);
          drawSpinGlint(p, sx, sy, 4.8, 2.6, -0.25, 0.28);
          return;
        }
        ring(p, 1);
        const g = t - SW * 0.85, tip = onSwing(A, A.R - 1.5, TAU);
        if (g > 0 && g < 0.075) {
          const gk = 1 - g / 0.075;
          drawSpinGlint(p, tip[0], tip[1], 5.6 * gk, 3.0 * gk, 0.12, 0.30 * gk);
        }
        for (const st of spinStreaks) {
          if (st.back) continue;
          const k = st.life / st.max, sp = Math.hypot(st.vx, st.vy) || 1, ux = st.vx / sp, uy = st.vy / sp;
          const L = st.len * (0.35 + 0.65 * k);
          if (k < 0.34) {
            p.dot(st.x, st.y, HOLY_GOLD, clamp(k / 0.34, 0.32, 1));
          } else {
            p.line(st.x - ux * L, st.y - uy * L, st.x - ux * L * 0.4, st.y - uy * L * 0.4, HOLY_GOLD, clamp(k * 1.2, 0.4, 1));
            p.line(st.x - ux * L * 0.4, st.y - uy * L * 0.4, st.x, st.y, st.hot && k > 0.65 ? WHITE : HOLY_BRIGHT, 1);
          }
        }
        return;
      }

      ring(p, 1);
      if (t < 0.06) {
        const [x, y] = onSwing(A, A.R - 3, 0);
        sparkle(p, x, y, 7 * (1 - t / 0.06), C[5], C[3], 0.5);
      }
      const g = t - SW * 0.85, tip = onSwing(A, A.R - 3, TAU);
      if (g > 0 && g < 0.24) sparkle(p, tip[0], tip[1], 10 * ease.outBack(Math.min(1, g / 0.05)) * (1 - g / 0.24), C[5], C[3], 0.6);
      if (t < SW + 0.05) {
        const U = TAU * turn(t), [x, y] = onSwing(A, A.R - 5, U), far = Math.sin(A.a0 + A.dir * U) < 0;
        p.glow(x, y, far ? 26 : 38, C[3], (far ? 0.3 : 0.5) * (1 - smooth(SW - 0.04, SW + 0.05, t)));
      }
      ps.draw(p, "front");
      lights.draw(p);
    },
  };
}
