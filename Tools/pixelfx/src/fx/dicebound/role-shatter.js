// DICE BOUND 戦闘ダイス役 7 (B-2 新役): 〈破砕・対〉(防御貫通+8＋ボス混乱+1) / 〈破砕・揃〉(防御全無視＋ボス混乱+3)
// Directly follows dicebound/foe-crack.js grammar ("氷の塊の面と縁は描かない：敵シルエット上のひび → 白い閃光 → 装甲破片の飛散")!
// The enemy's own visual silhouette (rendered/tinted by the battle renderer) acts as the shattering base!
import { Particles, Bits, Lights, P, B, Rng, fit, flare, clamp, seg, ease, TAU, WHITE } from "../../core/index.js";
import { Panes, inPoly, splitPoly, fractures, drawFractures } from "../ice/_lib.js";

export const meta = {
  name: "Role 7 Enemy-Silhouette Armor Shatter (DICE BOUND)",
  desc: "foe-crack grammar: NO generic floating slab. Glowing fracture cracks race directly across the enemy's own visual silhouette, flash white-hot, and detonate its hardened armor shell into tumbling faceted chunks, splinters, and steel dust.",
  tags: ["dicebound", "role", "shatter", "break", "armor", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.45,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#020308", "#20283d", "#3c4a6a", "#5a8ac0", "#8fb4dc", "#b8d0ec", "#e6f0ff", "#ffffff"],
    triple: false,
    seed: 77,
  },
};

const CY = -36; // Enemy torso center (240, 168)

export function create(o) {
  const C = fit(o.palette, 8), R = new Rng(o.seed), TR = !!o.triple, floor = () => 0;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[6], C[5], C[3]], haze: C[4] });
  const bits = new Bits({ ground: floor }), lights = new Lights();

  // Enemy body contour envelope (ONLY used to clip cracks & seed flying armor chunks — NEVER drawn as a solid slab!)
  const hw = TR ? 40 : 32, hh = TR ? 44 : 36;
  const BODY_ENV = [
    [-hw * 0.58, CY - hh],
    [ hw * 0.52, CY - hh * 0.92],
    [ hw * 0.96, CY - hh * 0.15],
    [ hw * 0.78, CY + hh * 0.85],
    [-hw * 0.74, CY + hh * 0.88],
    [-hw * 0.94, CY - hh * 0.10],
  ];
  const inside = (x, y) => inPoly(BODY_ENV, x, y);
  const cracks1 = fractures(R, inside, -6, CY - 8, TR ? 4 : 3, { step: [2.6, 4.0], len: TR ? 16 : 12, a0: 0.2, spread: TAU, fork: 0.14 });
  const cracks2 = fractures(R, inside, 8, CY + 8, TR ? 4 : 2, { step: [2.6, 4.0], len: TR ? 16 : 12, a0: 1.0, spread: TAU, fork: 0.15 });

  const splinter = (x, y, vx, n) => {
    for (let i = 0; i < n; i++) {
      bits.add({
        kind: B.SHARD, x: x + R.range(-4, 4), y: y + R.range(-4, 4),
        vx: vx * 0.55 + R.range(-56, 56), vy: -R.range(36, 128),
        g: 0.85, drag: 0.45, bounce: 0.40,
        life: R.range(0.45, 0.85), a: R.range(0, TAU), va: R.range(-18, 18),
        s: R.range(1.6, 3.0), c: C[R.int(4, 7)],
      });
    }
  };

  const panes = new Panes({
    ground: floor,
    onLand: (q, x, y, v) => {
      if (v < 70) return;
      ps.spawn(P.VAPOUR, x, y - 1, q.vx * 0.25 + R.range(-14, 14), -R.range(4, 14), R.range(0.35, 0.62), C[5], R.range(2.0, 3.6));
      splinter(x, y, q.vx, 2);
    },
    onCrumble: (q) => {
      splinter(q.x, 0, q.vx, 2);
    },
  });

  const tHit = 0.08, tFlash = TR ? 0.40 : 0.32, tBurst = TR ? 0.46 : 0.38;
  let t = 0, struck = false, burst = false;

  return {
    update(dt) {
      t += dt;
      if (!struck && t >= tHit) {
        struck = true;
        lights.add(-4, CY - 4, TR ? 26 : 18, WHITE, 0.32, 0.12);
        for (let i = 0; i < (TR ? 18 : 10); i++) {
          const a = R.range(0, TAU), sp = R.range(55, 145);
          ps.spawn(P.SPARK, -4, CY - 4, Math.cos(a) * sp, Math.sin(a) * sp - 18, R.range(0.18, 0.38));
        }
      }
      if (!burst && t >= tBurst) {
        burst = true;
        lights.add(0, CY, TR ? 40 : 24, WHITE, TR ? 0.44 : 0.32, 0.16);
        lights.add(0, CY, TR ? 58 : 34, C[3], TR ? 0.32 : 0.22, 0.30);
        // Shatter the enemy's outer armor silhouette into tumbling steel-crystal panes!
        let pieces = [BODY_ENV];
        const cuts = TR ? 5 : 3;
        for (let c = 0; c < cuts; c++) {
          const next = [];
          for (const pl of pieces) {
            const ang = (c / cuts) * Math.PI + R.range(-0.35, 0.35);
            const ox = R.range(-hw * 0.35, hw * 0.35), oy = CY + R.range(-hh * 0.35, hh * 0.35);
            for (const sub of splitPoly(pl, ox, oy, ang)) next.push(sub);
          }
          pieces = next;
        }
        for (const pl of pieces) {
          let cx = 0, cy = 0;
          for (const [px, py] of pl) { cx += px; cy += py; }
          cx /= pl.length; cy /= pl.length;
          // Shrink each shard slightly so they read as jagged peeled armor flakes, not giant blocks!
          const localPts = pl.map(([px, py]) => [(px - cx) * 0.72, (py - cy) * 0.72]);
          const a = Math.atan2(cy - CY, cx) + R.range(-0.35, 0.35);
          const sp = R.range(TR ? 95 : 64, TR ? 215 : 140);
          panes.add({
            pts: localPts, x: cx, y: cy,
            vx: Math.cos(a) * sp, vy: Math.sin(a) * sp - R.range(42, 98),
            va: R.range(-14, 14), vf: R.range(-12, 12),
            g: 0.85, bounce: 0.38, life: R.range(0.62, 0.96),
            solid: true, tone: R.range(0.35, 0.78),
          });
        }
        splinter(0, CY, 0, TR ? 34 : 16);
        for (let i = 0; i < (TR ? 40 : 18); i++) {
          const a = R.range(0, TAU), sp = R.range(68, TR ? 245 : 160);
          ps.spawn(P.SPARK, R.range(-14, 14), CY + R.range(-14, 14), Math.cos(a) * sp, Math.sin(a) * sp - 26, R.range(0.22, 0.56));
        }
        for (let i = 0; i < (TR ? 12 : 6); i++) {
          ps.spawn(P.VAPOUR, R.range(-26, 26), CY + R.range(-22, 22), R.range(-36, 36), -R.range(14, 34), R.range(0.42, 0.74), C[5], R.range(2.8, 5.2));
        }
      }
      panes.update(dt); ps.update(dt); bits.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;

      // Before burst: PURE glowing fracture cracks carving directly across the enemy's body (NO ugly polygon box!)
      if (t < tBurst) {
        const jx = (t >= tHit && t < tHit + 0.08) ? (Math.floor(t * 50) % 2 ? 2 : -2) : (t >= tFlash - 0.08 ? (Math.floor(t * 48) % 2 ? 1 : -1) : 0);
        if (t >= tHit) {
          const maxReach = TR ? 78 : 54;
          const r1 = ease.outQuad(seg(t, tHit, tFlash)) * maxReach;
          drawFractures(p, cracks1, r1, C, { ox: jx, hot: true });
          if (t >= tHit + 0.07) {
            const r2 = ease.outQuad(seg(t, tHit + 0.07, tFlash)) * maxReach;
            drawFractures(p, cracks2, r2, C, { ox: jx, hot: true });
          }
          // Bold dark engraved shadow beneath main fracture lines so cracks pop even on bright armor!
          if (t >= tFlash) {
            flare(p, 0, CY, TR ? 38 : 22, 0.85, C);
          }
        }
        if (t >= tHit && t < tHit + 0.16) {
          flare(p, -4, CY - 4, (TR ? 26 : 16) * (1 - (t - tHit) / 0.16), 0.78, C);
        }
      } else {
        // Shatter Detonation Shockwaves & Starburst!
        const bu = (t - tBurst) / 0.44;
        if (bu < 1) {
          p.ring(0, CY, 14 + (TR ? 104 : 60) * ease.outCubic(bu), Math.max(1, (TR ? 3.2 : 2.0) * (1 - bu)), bu < 0.30 ? WHITE : C[5], 1 - bu);
          if (TR && bu > 0.06) {
            const bu2 = (bu - 0.06) / 0.94;
            p.ring(0, CY, 10 + 72 * ease.outCubic(bu2), 1.8 * (1 - bu2), C[4], 1 - bu2);
          }
          if (bu < 0.36) flare(p, 0, CY, (TR ? 46 : 26) * (1 - bu / 0.36), 0.88, C);
        }
      }

      panes.draw(p, C); bits.draw(p); ps.draw(p); lights.draw(p);
    },
  };
}
