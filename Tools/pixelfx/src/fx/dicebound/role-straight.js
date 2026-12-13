// DICE BOUND 戦闘ダイス役 連番: 〈連なり〉(全カード効果 ×2・昇順連鎖ハーモニー波＋全5札共鳴点灯)
// Adapted using pixelfx core + arcane/mana-burst & holy/blessing recipes (MIT License, Hugo Duprez).
import { Particles, Lights, P, Rng, fit, sparkle, flare, clamp, ease, TAU, WHITE } from "../../core/index.js";
import { floorRing } from "../arcane/_lib.js";
import { glint } from "../pickups/_lib.js";

export const meta = {
  name: "Role Straight Harmonic Cascade (DICE BOUND)",
  desc: "Three sequential harmonic nodes ignite left-to-right across the dice, sweeping a radiant wave across all 5 hand cards in domino order with double harmonic shockwave rings and ascending star glints.",
  tags: ["dicebound", "role", "straight", "harmonic", "cascade", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.45,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#0c2618", "#1f683c", "#46b86c", "#9cf0a6", "#e6ffdf", "#ffffff"],
    triple: true,
    seed: 101,
  },
};

// 5 hand card centers relative to origin (240, 204): cards sit at x=128, 194, 260, 326, 392, y=233 (+29)
const CARD_XS = [-112, -46, 20, 86, 152];
const CARD_Y = 30;
const DICE_XS = [-54, 0, 54];
const DICE_Y = -69; // Unified band dice y=135 -> -69

export function create(o) {
  const C = fit(o.palette, 6), R = new Rng(o.seed), floor = () => 34;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[4], C[3], C[2]] });
  const lights = new Lights();

  const cardFired = new Array(5).fill(false);
  let t = 0, waveDone = false;

  return {
    update(dt) {
      t += dt;
      // Domino harmonic ignition left-to-right across all 5 hand cards!
      CARD_XS.forEach((cx, idx) => {
        const tc = 0.24 + idx * 0.065;
        if (!cardFired[idx] && t >= tc) {
          cardFired[idx] = true;
          lights.add(cx, CARD_Y - 10, 22, C[4], 0.32, 0.24);
          for (let i = 0; i < 8; i++) {
            ps.spawn(P.STAR, cx + R.range(-22, 22), CARD_Y - 4, R.range(-18, 18), -R.range(34, 96), R.range(0.45, 0.88), R.pick([WHITE, C[4], C[3]]), R.range(1.2, 2.4));
          }
          for (let i = 0; i < 6; i++) {
            const a = -Math.PI * R.range(0.15, 0.85), sp = R.range(45, 115);
            ps.spawn(P.SPARK, cx, CARD_Y - 6, Math.cos(a) * sp, Math.sin(a) * sp, R.range(0.22, 0.48));
          }
        }
      });
      if (!waveDone && t >= 0.54) {
        waveDone = true;
        lights.add(0, -18, 42, WHITE, 0.36, 0.20);
        lights.add(0, -18, 62, C[3], 0.28, 0.34);
      }
      ps.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;

      // 1) Sequential harmonic chime-link sweeping across the 3 dice left -> center -> right (0.00..0.32s)
      for (let i = 0; i < 3; i++) {
        const dtD = t - i * 0.065;
        if (dtD <= 0 || dtD >= 0.36) continue;
        const u = dtD / 0.36;
        glint(p, DICE_XS[i], DICE_Y, Math.max(1, Math.round(9 * Math.sin(u * Math.PI))), WHITE, 0.65);
        p.ring(DICE_XS[i], DICE_Y, 8 + 20 * ease.outCubic(u), 1.5, u < 0.35 ? WHITE : C[4], 1 - u);
        if (i > 0 && dtD < 0.24) {
          const lu = clamp(dtD / 0.08);
          p.line(DICE_XS[i - 1], DICE_Y, DICE_XS[i - 1] + (DICE_XS[i] - DICE_XS[i - 1]) * lu, DICE_Y, WHITE, 1 - dtD / 0.24);
          p.glowLine(DICE_XS[i - 1], DICE_Y, DICE_XS[i], DICE_Y, 4, C[3], (1 - dtD / 0.24) * 0.6);
        }
      }

      // 2) Sweeping harmonic ribbon beam cascading left-to-right across all 5 hand cards!
      if (t >= 0.20 && t < 0.78) {
        const wu = (t - 0.20) / 0.58;
        const xHead = -140 + 320 * Math.min(1, wu * 1.45);
        const xTail = -140 + 320 * Math.max(0, (wu - 0.25) * 1.35);
        if (xHead > xTail) {
          p.line(xTail, CARD_Y - 6, xHead, CARD_Y - 6, WHITE, 1);
          p.line(xTail, CARD_Y - 5, xHead, CARD_Y - 5, C[4], 0.92);
          p.glowLine(xTail, CARD_Y - 6, xHead, CARD_Y - 6, 6, C[3], 0.55);
        }
      }

      // 3) Individual rising radiant card pillars & glints as each card ignites!
      CARD_XS.forEach((cx, idx) => {
        const dtC = t - (0.24 + idx * 0.065);
        if (dtC <= 0 || dtC >= 0.62) return;
        const u = dtC / 0.62;
        const a = Math.sin(u * Math.PI);
        const hCol = 38 * ease.outCubic(Math.min(1, u * 2.2));
        p.shade(cx - 26, CARD_Y - hCol, cx + 26, CARD_Y, (x, y, out) => {
          const qx = Math.abs(x - cx) / 26;
          const qy = (CARD_Y - y) / Math.max(1, hCol);
          const al = (1 - qx * qx) * (1 - qy) * 0.52 * a;
          if (al < 0.06) return;
          out.c = qx < 0.3 && qy < 0.4 ? WHITE : qy < 0.5 ? C[4] : C[3];
          out.a = al;
        });
        if (u < 0.42) sparkle(p, cx, CARD_Y - 8, 12 * (1 - u / 0.42), WHITE, C[3]);
      });

      // 4) Dual concentric harmonic resonance shockwaves expanding across the full stage!
      if (t >= 0.50 && t < 1.15) {
        const ru = (t - 0.50) / 0.65;
        floorRing(p, 0, 8, 28 + 185 * ease.outCubic(ru), 0.34, ru < 0.28 ? WHITE : C[4], 1 - ru);
        if (ru > 0.12) {
          const ru2 = (ru - 0.12) / 0.88;
          floorRing(p, 0, 8, 20 + 150 * ease.outCubic(ru2), 0.34, C[3], (1 - ru2) * 0.85);
        }
        if (ru < 0.35) flare(p, 0, -24, 38 * (1 - ru / 0.35), 0.85, C);
      }

      ps.draw(p); lights.draw(p);
    },
  };
}
