// DICE BOUND 戦闘ダイス役 4: 〈攻め・対〉(画面全体へ攻撃力強化フィルタ＆上昇エネルギー粒) / 〈攻め・揃〉(画面全域の紅蓮サージ＋放電・閃光＋会心確定)
// Screen-wide player-offense empowerment (NOT an orb on the enemy!). Uses durandal ramp & pixelfx core.
import { Particles, Lights, P, Rng, fit, sparkle, clamp, smooth, ease, TAU, WHITE } from "../../core/index.js";
import { arc } from "../arcane/_lib.js";
import { glint } from "../pickups/_lib.js";

export const meta = {
  name: "Role 4 Attack Surge Screen-Wide (DICE BOUND)",
  desc: "Pair: screen-wide rising crimson-sakura energy streaks, drifting embers, and peripheral combat-aura flashes empowering the player's entire turn. Triple: intense full-screen crimson-gold surge with ascending flame filaments, perimeter lightning arcs, and critical starburst glints across the viewport.",
  tags: ["dicebound", "role", "buff", "attack", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.35,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#1a1d32", "#515689", "#d93343", "#eb5f76", "#ffb9ab", "#ffffff"],
    triple: false,
    seed: 44,
  },
};

export function create(o) {
  const C = fit(o.palette, 6), R = new Rng(o.seed), TR = !!o.triple, floor = () => 66;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[4], C[3], C[2]] });
  const lights = new Lights();

  // Screen-wide ascending kinetic power streaks scattered across ALL 480px width!
  const nStreaks = TR ? 64 : 28;
  const streaks = Array.from({ length: nStreaks }, (_, i) => {
    // Keep center enemy face slightly lighter while flooding the whole viewport!
    let x = R.range(-232, 232);
    if (Math.abs(x) < 42 && i % 3 !== 0) x += (x < 0 ? -58 : 58);
    return {
      x,
      y0: R.range(48, 84),
      vy: -R.range(TR ? 220 : 145, TR ? 410 : 265),
      vx: R.range(-26, 26),
      len: R.range(TR ? 18 : 11, TR ? 38 : 22),
      t0: (i / nStreaks) * (TR ? 0.62 : 0.48),
      life: R.range(0.38, 0.68),
      col: i % 3 === 0 ? C[4] : C[3],
      bold: TR && (i % 4 === 0),
    };
  });

  // Scattered critical glint stars across the entire screen!
  const glints = Array.from({ length: TR ? 24 : 10 }, (_, i) => ({
    x: R.range(-224, 224),
    y: R.range(-186, 46),
    t0: 0.08 + (i / (TR ? 24 : 10)) * 0.72,
    life: R.range(0.28, 0.46),
    sz: TR ? (i % 3 === 0 ? 6 : 4) : (i % 3 === 0 ? 4 : 3),
  }));

  let t = 0, surged = false;

  return {
    update(dt) {
      t += dt;
      if (!surged && t >= 0.08) {
        surged = true;
        // Scatter sparks across full screen width from lower player/hand rim!
        const nSp = TR ? 58 : 24;
        for (let i = 0; i < nSp; i++) {
          const sx = R.range(-226, 226);
          const sy = R.range(-140, 56);
          ps.spawn(P.SPARK, sx, sy, R.range(-38, 38), -R.range(TR ? 85 : 55, TR ? 210 : 135), R.range(0.32, 0.78));
        }
        for (let i = 0; i < (TR ? 28 : 12); i++) {
          const sx = R.range(-226, 226);
          const sy = R.range(-80, 60);
          ps.spawn(P.STAR, sx, sy, R.range(-28, 28), -R.range(42, TR ? 128 : 82), R.range(0.45, 0.92), R.pick([WHITE, C[4], C[3]]), R.range(1.2, TR ? 2.5 : 1.9));
        }
      }
      ps.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;
      const env = clamp(t / 0.12) * (t < 0.92 ? 1 : clamp(1 - (t - 0.92) / 0.43));

      // 1) Organic dithered crimson-sakura rising aura mist along bottom & sides (clamped to prevent NaN edge line!)
      if (env > 0.04) {
        const edgeW = TR ? 48 : 26;
        const botH = TR ? 54 : 30;
        for (const side of [-1, 1]) {
          const x0 = side < 0 ? -240 : 240 - edgeW;
          const x1 = side < 0 ? -240 + edgeW : 240;
          p.shade(x0, -204, x1, 66, (x, y, out) => {
            const distEdge = clamp(side < 0 ? (x + 240) / edgeW : (240 - x) / edgeW);
            const wave = 0.65 + 0.35 * Math.sin(y * 0.07 + t * 13 + side);
            const a = Math.pow(1 - distEdge, 1.8) * (TR ? 0.30 : 0.18) * env * wave;
            if (a < 0.05) return;
            out.c = distEdge < 0.25 ? C[3] : C[2];
            out.a = a;
          });
        }
        p.shade(-240, 66 - botH, 240, 66, (x, y, out) => {
          const dBot = clamp((66 - y) / botH);
          const wave = 0.70 + 0.30 * Math.sin(x * 0.05 - t * 11);
          const a = Math.pow(1 - dBot, 1.7) * (TR ? 0.32 : 0.18) * env * wave;
          if (a < 0.05) return;
          out.c = dBot < 0.30 ? C[4] : C[3];
          out.a = a;
        });
      }

      // 2) Full-screen sweeping upward kinetic streaks!
      for (const s of streaks) {
        const age = t - s.t0;
        if (age <= 0 || age >= s.life) continue;
        const u = age / s.life;
        const x = s.x + s.vx * age;
        const y = s.y0 + s.vy * age;
        const a = Math.sin(u * Math.PI);
        const len = s.len * (0.7 + 0.5 * a);
        const dx = (s.vx / Math.abs(s.vy)) * len;
        p.line(x - dx, y + len, x, y, s.col, a * 0.88);
        p.line(x - dx * 0.35, y + len * 0.35, x, y, WHITE, a);
        if (s.bold) {
          p.line(x - dx + 1, y + len, x + 1, y, C[2], a * 0.72);
          p.dot(x, y - 1, WHITE, a);
        }
      }

      // 3) TRIPLE: Crackling crimson-white critical lightning filaments along screen borders + sweeping horizontal surge line!
      if (TR && t >= 0.08 && t < 0.96) {
        const rf = new Rng(o.seed + Math.floor(t * 16) * 19);
        const arcA = clamp((t - 0.08) / 0.14) * clamp((0.96 - t) / 0.24);
        p.fade = arcA;
        for (const side of [-1, 1]) {
          for (let k = 0; k < 2; k++) {
            const x0 = side * 238, y0 = rf.range(-160, 40);
            const x1 = side * rf.range(165, 212), y1 = y0 - rf.range(24, 62);
            const pts = arc(rf, x0, y0, x1, y1, { jag: 0.45, forks: 1 })[0].pts;
            p.polyline(pts, (u) => (u > 0.65 ? WHITE : u > 0.3 ? C[4] : C[3]));
          }
        }
        p.fade = 1;
      }

      // 4) Crisp 4-point glints popping across the screen
      for (const g of glints) {
        const age = t - g.t0;
        if (age <= 0 || age >= g.life) continue;
        const u = age / g.life;
        const arm = Math.max(1, Math.round(g.sz * Math.sin(u * Math.PI)));
        glint(p, g.x, g.y, arm, u < 0.45 ? WHITE : C[4], 0.35 * Math.sin(u * Math.PI));
      }

      ps.draw(p); lights.draw(p);
    },
  };
}
