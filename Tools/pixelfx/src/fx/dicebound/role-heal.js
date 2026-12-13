// DICE BOUND 戦闘ダイス役 8: 〈癒し・対〉(画面全体に翠の回復パーティクル＆十字粒) / 〈癒し・揃〉(画面全域の聖域回復波・光羽・多層十字カスケード)
// Full-screen first-person rejuvenation! Plus signs & fluttering feathers adapted from pixelfx holy/_lib.js (MIT License, Hugo Duprez).
import { Particles, Lights, P, Rng, fit, clamp, ease, TAU, WHITE } from "../../core/index.js";
import { plus, Feathers } from "../holy/_lib.js";
import { glint } from "../pickups/_lib.js";

export const meta = {
  name: "Role 8 Full-Screen Sanctuary Heal (DICE BOUND)",
  desc: "Pair: soothing emerald-mint healing wave, floating pixel '+' crosses, and sparkling dew motes rising across the entire 480x270 viewport. Triple: lush full-screen sanctuary rejuvenation with ascending edge light curtains, rich '+' cross cascade, fluttering emerald light feathers, and rising healing waves.",
  tags: ["dicebound", "role", "holy", "heal", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.45,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#0c2618", "#1f683c", "#46b86c", "#9cf0a6", "#e6ffdf", "#ffffff"],
    triple: false,
    seed: 88,
  },
};

export function create(o) {
  const C = fit(o.palette, 6), R = new Rng(o.seed), TR = !!o.triple, floor = () => 66;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[4], C[3], C[2]] });
  const lights = new Lights();
  const feathers = new Feathers(R, 66);

  // Floating pixel '+' healing crosses spread across the ENTIRE 480x270 screen!
  const nPlus = TR ? 30 : 14;
  const pluses = Array.from({ length: nPlus }, (_, i) => ({
    x: R.range(-224, 224),
    y0: R.range(-60, 62),
    vy: -R.range(TR ? 56 : 38, TR ? 112 : 74),
    t0: 0.04 + (i / nPlus) * (TR ? 0.68 : 0.56),
    life: R.range(0.58, 0.94),
    sz: i % 4 === 0 ? (TR ? 6 : 5) : (i % 2 === 0 ? 4 : 3),
    th: i % 3 === 0 ? 2 : 1,
    wob: R.range(0, TAU),
  }));

  // Soft vertical dew-light streamers rising across the viewport
  const streamers = Array.from({ length: TR ? 28 : 12 }, (_, i) => ({
    x: R.range(-232, 232),
    y0: R.range(36, 84),
    vy: -R.range(TR ? 140 : 95, TR ? 240 : 165),
    len: R.range(TR ? 18 : 10, TR ? 34 : 18),
    t0: (i / (TR ? 28 : 12)) * 0.64,
    life: R.range(0.45, 0.78),
  }));

  // Twinkling emerald glints across full viewport
  const glints = Array.from({ length: TR ? 22 : 10 }, (_, i) => ({
    x: R.range(-226, 226),
    y: R.range(-192, 50),
    t0: 0.10 + (i / (TR ? 22 : 10)) * 0.78,
    life: R.range(0.32, 0.52),
    sz: TR ? (i % 3 === 0 ? 5 : 3) : 3,
  }));

  let t = 0, spawned = false;

  return {
    update(dt) {
      t += dt;
      if (!spawned && t >= 0.06) {
        spawned = true;
        // Full-screen rising emerald stars/dew motes
        for (let i = 0; i < (TR ? 54 : 22); i++) {
          ps.spawn(
            P.STAR,
            R.range(-230, 230),
            R.range(-110, 62),
            R.range(-16, 16),
            -R.range(32, TR ? 118 : 74),
            R.range(0.52, 1.05),
            R.pick([WHITE, C[4], C[3]]),
            R.range(1.1, TR ? 2.4 : 1.8)
          );
        }
        // Triple: fluttering sanctuary light feathers drifting gently across the whole screen!
        if (TR) {
          for (let i = 0; i < 16; i++) {
            feathers.add({
              x: R.range(-216, 216),
              y: R.range(-180, -40),
              vx: R.range(-24, 24),
              vy: R.range(-28, 12),
              a: R.range(-0.6, 0.6),
              len: R.range(8, 13),
              wid: R.range(2.2, 3.4),
              life: R.range(0.95, 1.35),
              delay: R.range(0.0, 0.28),
            });
          }
        }
      }
      feathers.update(dt); ps.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;
      const env = clamp(t / 0.16) * (t < 0.98 ? 1 : clamp(1 - (t - 0.98) / 0.47));

      // 1) Airy dithered emerald sanctuary mist along screen edges (clamped to prevent NaN edge line!)
      if (env > 0.04) {
        const edgeW = TR ? 52 : 28;
        const botH = TR ? 56 : 30;
        for (const side of [-1, 1]) {
          const x0 = side < 0 ? -240 : 240 - edgeW;
          const x1 = side < 0 ? -240 + edgeW : 240;
          p.shade(x0, -204, x1, 66, (x, y, out) => {
            const distEdge = clamp(side < 0 ? (x + 240) / edgeW : (240 - x) / edgeW);
            const wave = 0.65 + 0.35 * Math.sin(y * 0.06 - t * 8 + side);
            const a = Math.pow(1 - distEdge, 1.85) * (TR ? 0.28 : 0.16) * env * wave;
            if (a < 0.05) return;
            out.c = distEdge < 0.28 ? C[4] : C[3];
            out.a = a;
          });
        }
        p.shade(-240, 66 - botH, 240, 66, (x, y, out) => {
          const dBot = clamp((66 - y) / botH);
          const wave = 0.70 + 0.30 * Math.sin(x * 0.04 + t * 7);
          const a = Math.pow(1 - dBot, 1.75) * (TR ? 0.30 : 0.16) * env * wave;
          if (a < 0.05) return;
          out.c = dBot < 0.28 ? C[4] : C[3];
          out.a = a;
        });
      }

      // 2) Rising luminous dew-light vertical ribbons across viewport
      for (const s of streamers) {
        const age = t - s.t0;
        if (age <= 0 || age >= s.life) continue;
        const u = age / s.life;
        const y = s.y0 + s.vy * age;
        const a = Math.sin(u * Math.PI);
        p.line(s.x, y + s.len, s.x, y, C[3], a * 0.72);
        p.line(s.x, y + s.len * 0.35, s.x, y, C[4], a * 0.92);
        p.dot(s.x, y, WHITE, a);
      }

      // 4) Fluttering light feathers on Triple
      if (TR) feathers.draw(p, C);

      // 5) Floating Pixel '+' Healing Crosses scattered across the ENTIRE screen!
      for (const pl of pluses) {
        const age = t - pl.t0;
        if (age <= 0 || age >= pl.life) continue;
        const u = age / pl.life;
        const x = pl.x + Math.sin(age * 5.2 + pl.wob) * 4.2;
        const y = pl.y0 + pl.vy * age;
        const a = Math.sin(u * Math.PI);
        plus(p, x, y, pl.sz, pl.th, C, a, u < 0.35);
      }

      // 6) Twinkling emerald glints
      for (const g of glints) {
        const age = t - g.t0;
        if (age <= 0 || age >= g.life) continue;
        const u = age / g.life;
        glint(p, g.x, g.y, Math.max(1, Math.round(g.sz * Math.sin(u * Math.PI))), u < 0.45 ? WHITE : C[4], 0.32 * Math.sin(u * Math.PI));
      }

      ps.draw(p); lights.draw(p);
    },
  };
}
