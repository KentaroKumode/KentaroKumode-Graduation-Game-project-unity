// DICE BOUND 戦闘ダイス役 9: 〈富・対〉(GOLD の雨・軽め) / 〈富・揃〉(画面全体へ降り注ぐ GOLD の豪雨＋黄金閃光)
// Embossed spinning 3D coin renderer directly adapted from pixelfx spawn/coin-drop.js (MIT License, Hugo Duprez).
import { Particles, Lights, P, Rng, fit, sparkle, clamp, ease, TAU, WHITE } from "../../core/index.js";
import { glint } from "../pickups/_lib.js";

export const meta = {
  name: "Role 9 Gold Rain (DICE BOUND)",
  desc: "Pair: gleaming embossed pixel gold coins rain across the arena and bounce with sparkles. Triple: torrential full-screen shower of 42 spinning gold coins, bouncing with metallic sparks, twinkles and radiant overhead gold shafts.",
  tags: ["dicebound", "role", "gold", "coins", "wealth", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.55,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#2c1606", "#7a440c", "#c88618", "#f4c236", "#fff0a6", "#ffffff"],
    triple: false,
    seed: 99,
  },
};

const COIN = [
  "...ooooo...",
  ".oohhhlloo.",
  ".ohlmmmmdo.",
  "ohlmdhhmmdo",
  "ohmdhllmmdo",
  "olmdhllmmdo",
  "olmdhmmmmdo",
  "olmmmmmdddo",
  ".olmmddddo.",
  ".oodddddoo.",
  "...ooooo...",
];

export function create(o) {
  const C = fit(o.palette, 6), R = new Rng(o.seed), TR = !!o.triple, floor = () => 14;
  const PAL = { o: C[0], h: WHITE, l: C[4], m: C[3], d: C[2] };
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[4], C[3], C[2]] });
  const lights = new Lights();

  const nCoins = TR ? 58 : 22;
  const coins = Array.from({ length: nCoins }, (_, i) => ({
    x: R.range(TR ? -220 : -130, TR ? 220 : 130),
    y: -210 - R.range(0, TR ? 125 : 70),
    vx: R.range(-26, 26),
    vy: R.range(TR ? 185 : 165, TR ? 305 : 240),
    ph: R.range(0, TAU),
    w: R.range(9, 17) * R.sign(),
    born: (i / nCoins) * (TR ? 0.54 : 0.36),
    hits: 0,
    done: false,
    floorY: R.range(-10, 22),
  }));

  function drawCoin(p, x, y, ph, flash = false) {
    const c = Math.cos(ph), sx = Math.abs(c);
    if (sx < 0.26) {
      for (let dy = -5; dy <= 5; dy++) {
        const col = flash ? WHITE : (Math.abs(dy) === 5 ? C[0] : dy < -1 ? C[4] : dy < 2 ? C[3] : C[2]);
        p.px(x, y + dy, col);
        if (Math.abs(dy) < 5) p.px(x + 1, y + dy, flash ? WHITE : C[0]);
      }
      return;
    }
    const half = 5.5 * sx;
    for (let px = Math.floor(x - half); px < Math.ceil(x + half); px++) {
      let col = Math.floor((px + 0.5 - x) / sx + 5.5);
      if (col < 0 || col > 10) continue;
      if (c < 0) col = 10 - col;
      for (let row = 0; row < 11; row++) {
        const ch = COIN[row][col];
        if (ch !== ".") p.px(px, Math.round(y - 5.5 + row), flash ? WHITE : PAL[ch]);
      }
    }
  }

  let t = 0;

  return {
    update(dt) {
      t += dt;
      for (const c of coins) {
        if (t < c.born || c.done) continue;
        c.vy += 420 * dt;
        c.x += c.vx * dt;
        c.y += c.vy * dt;
        c.ph += c.w * dt;
        if (c.y >= c.floorY) {
          c.y = c.floorY;
          c.hits++;
          // Metallic glint & sparks on every coin bounce!
          for (let i = 0; i < (TR ? 3 : 2); i++) {
            const a = -Math.PI * R.range(0.15, 0.85), sp = R.range(42, 115);
            ps.spawn(P.SPARK, c.x, c.y, Math.cos(a) * sp, Math.sin(a) * sp, R.range(0.16, 0.34));
          }
          if (c.hits >= 2 || t > 1.25) {
            c.done = true;
            ps.spawn(P.STAR, c.x, c.y - 2, 0, -18, 0.28, WHITE, 1.5);
          } else {
            c.vy = -c.vy * R.range(0.38, 0.52);
            c.vx += R.range(-26, 26);
          }
        }
      }
      ps.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;
      const fade = t < 1.15 ? 1 : clamp(1 - (t - 1.15) / 0.40);

      // TRIPLE: Diagonal shimmering gold stardust rain streaks (clean, zero boxy shafts!)
      if (TR && t < 1.25) {
        const sk = Math.sin(clamp(t / 1.25) * Math.PI);
        for (let i = 0; i < 16; i++) {
          const ph = ((t * 1.65 + i * 0.137) % 1.0);
          const sx = -210 + ((i * 67) % 420) - ph * 18;
          const sy = -200 + ph * 220;
          const len = 10 + (i % 3) * 5;
          p.line(sx + 2, sy - len, sx, sy, i % 2 === 0 ? C[4] : C[3], 0.72 * sk * Math.sin(ph * Math.PI));
          p.dot(sx, sy, WHITE, 0.85 * sk * Math.sin(ph * Math.PI));
        }
      }

      // Falling & bouncing 3D spinning gold coins!
      p.fade = fade;
      for (const c of coins) {
        if (t < c.born || c.done) continue;
        if (c.y < -204) continue;
        // Faint vertical speed shimmer trail above fast-falling coin
        if (c.vy > 140) p.line(c.x, c.y - 4, c.x - c.vx * 0.03, c.y - 12, C[4], 0.45);
        const flash = Math.abs(Math.sin(c.ph * 2)) > 0.92;
        drawCoin(p, c.x, c.y, c.ph, flash);
        if (flash) glint(p, c.x, c.y - 1, TR ? 3 : 2, WHITE, 0.45);
      }
      p.fade = 1;
      ps.draw(p); lights.draw(p);
    },
  };
}
