// Shared Sharp SSAA 1:1 (2x2 unified LCD pixel density) renderer for DICE BOUND.
// Keeps upstream Tools/pixelfx/src and Tools/pixelfx/tools untouched.
//
// Eliminates the 3 noise sources of naive 2x2 downsampling:
//   1. No double-Bayer: disables 480x270 Bayer inside Painter.put(), preserving continuous alpha
//      so 240x135 Bayer dithering runs strictly ONCE on genuine translucent pixels & additive light.
//   2. Solid silhouette preservation: opaque shapes (>= 0.90 alpha) resolve via >= 2/4 coverage
//      with majority ramp-step voting (no Bayer-chewed edges, no muddy midtone borders).
//   3. Native 1-dot lines & particles: Painter.line() rasterizes unbroken 1-dot Bresenham directly
//      on the 240x135 grid; Painter.px() / Painter.dot() preserve crisp 1-dot sparks without drops.

import { join } from "node:path";
import { pathToFileURL } from "node:url";

export const BAYER = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
export const LIGHT_GAIN = 1.6;

export const lum = (R, G, B) => (0.299 * R + 0.587 * G + 0.114 * B) / 255;

export function writeBlock2(buf, stridePx, fi, fw, fx0, fy0, fwMax, fhMax, bx, by, col) {
  const x0 = bx * 2, y0 = by * 2;
  for (let dy = 0; dy < 2; dy++) {
    const yy = y0 + dy;
    if (yy >= fhMax) continue;
    for (let dx = 0; dx < 2; dx++) {
      const xx = x0 + dx;
      if (xx >= fwMax) continue;
      const j = ((fy0 + yy) * stridePx + (fx0 + xx)) * 4;
      buf[j] = col[0];
      buf[j + 1] = col[1];
      buf[j + 2] = col[2];
      buf[j + 3] = 255;
    }
  }
}

/**
 * Render an effect's frames with continuous alpha + solidMask + thinMask tracking for Sharp SSAA 1:1.
 * Returns { w, h, fps, n, frames: [{ raw, light, solid, thin }] }.
 */
export async function renderSharpRawFrames(root, fx, { fps, options = {}, pfps = 0 } = {}) {
  const core = await import(pathToFileURL(join(root, "src", "core", "index.js")).href);
  const fxlib = await import(pathToFileURL(join(root, "tools", "lib", "fxlib.mjs")).href);
  const { Painter, createFrame, clearFrame, createFx } = core;

  const [W, H] = fx.meta.size;
  const [OX, OY] = fx.meta.origin;
  const fade = !fxlib.isScreen(fx.meta);

  function runPass(passFps, suppressParticles) {
    const n = Math.max(1, Math.round(fx.meta.duration * passFps) + (fx.meta.loop ? 0 : 1));
    const bare = createFrame(W, H, 0, 0);
    const solidMask = new Uint8Array(W * H);
    const thinMask = new Uint8Array(W * H);
    let inThinDot = false;

    const origPut = Painter.prototype.put;
    const origLine = Painter.prototype.line;
    const origPx = Painter.prototype.px;
    const origDot = Painter.prototype.dot;
    const origPd = core.Particles.prototype.draw;
    const origBd = core.Bits.prototype.draw;

    function writeCell2(p, bx, by, c, a) {
      const x0 = bx * 2, y0 = by * 2;
      for (let dy = 0; dy < 2; dy++) {
        const sy = y0 + dy;
        const y = sy - p.oy;
        if (y < 0 || y >= p.h) continue;
        for (let dx = 0; dx < 2; dx++) {
          const sx = x0 + dx;
          const x = sx - p.ox;
          if (x < 0 || x >= p.w) continue;
          if (p.inside && !p.inside(sx, sy)) continue;
          const i = y * p.w + x;
          if (a >= 0.90) {
            p.C[i] = (255 << 24) | (c & 0xffffff);
            if (p.frame === bare) {
              solidMask[i] = 1;
              thinMask[i] = 0;
            }
          } else {
            const d = p.C[i], da = (d >>> 24) / 255, oa = a + da * (1 - a), k = a / oa;
            const ch = (s) => ((((c >>> s) & 255) * k + ((d >>> s) & 255) * (1 - k)) & 255);
            p.C[i] = (((Math.round(oa * 255)) & 255) << 24) | (ch(16) << 16) | (ch(8) << 8) | ch(0);
          }
        }
      }
    }

    Painter.prototype.put = function (sx, sy, c, a = 1) {
      if (!c) return;
      const ea = Math.max(0, Math.min(1, a * this.fade));
      if (ea <= 0.004) return;
      const x = sx - this.ox, y = sy - this.oy;
      if (x < 0 || y < 0 || x >= this.w || y >= this.h) return;
      const i = y * this.w + x;
      if (ea >= 0.90) {
        this.C[i] = (255 << 24) | (c & 0xffffff);
        if (this.frame === bare) {
          solidMask[i] = 1;
          thinMask[i] = inThinDot ? 1 : 0;
        }
      } else {
        const d = this.C[i], da = (d >>> 24) / 255, oa = ea + da * (1 - ea), k = ea / oa;
        const ch = (s) => ((((c >>> s) & 255) * k + ((d >>> s) & 255) * (1 - k)) & 255);
        this.C[i] = (((Math.round(oa * 255)) & 255) << 24) | (ch(16) << 16) | (ch(8) << 8) | ch(0);
        if (this.frame === bare && inThinDot && !solidMask[i]) thinMask[i] = 1;
      }
    };

    Painter.prototype.line = function (x0, y0, x1, y1, c, a = 1) {
      let bx = Math.floor(this.cellX(x0, y0) * 0.5), by = Math.floor(this.cellY(x0, y0) * 0.5);
      const ex = Math.floor(this.cellX(x1, y1) * 0.5), ey = Math.floor(this.cellY(x1, y1) * 0.5);
      const dx = Math.abs(ex - bx), dy = -Math.abs(ey - by), stepx = bx < ex ? 1 : -1, stepy = by < ey ? 1 : -1;
      const steps = Math.max(dx, -dy) || 1, fc = typeof c === "function", fa = typeof a === "function";
      let err = dx + dy, i = 0;
      for (;;) {
        const u = i++ / steps;
        const col = fc ? c(u) : c;
        const al = (fa ? a(u) : a) * this.fade;
        if (col && al > 0.004) writeCell2(this, bx, by, col, Math.min(1, al));
        if (bx === ex && by === ey) break;
        const e2 = 2 * err;
        if (e2 >= dy) { err += dy; bx += stepx; }
        if (e2 <= dx) { err += dx; by += stepy; }
      }
    };

    Painter.prototype.px = function (x, y, c) {
      inThinDot = true;
      try { this.put(this.cellX(x, y), this.cellY(x, y), c, 1); } finally { inThinDot = false; }
    };

    Painter.prototype.dot = function (x, y, c, a = 1) {
      if (a <= 0) return;
      inThinDot = true;
      try { this.put(this.cellX(x, y), this.cellY(x, y), c, a); } finally { inThinDot = false; }
    };

    if (suppressParticles) {
      core.Particles.prototype.draw = function () {};
      core.Bits.prototype.draw = function () {};
    }

    const frames = [];
    try {
      const inst = createFx(fx.mod, { x: OX, y: OY, ...options });
      for (let fi = 0; fi < n; fi++) {
        if (fi > 0) inst.update(1 / passFps);
        clearFrame(bare);
        solidMask.fill(0);
        thinMask.fill(0);
        inst.draw(bare);
        if (fade) fxlib.edgeFade(bare);
        frames.push({
          raw: bare.color.slice(),
          light: bare.light.slice(),
          solid: solidMask.slice(),
          thin: thinMask.slice(),
        });
      }
    } finally {
      Painter.prototype.put = origPut;
      Painter.prototype.line = origLine;
      Painter.prototype.px = origPx;
      Painter.prototype.dot = origDot;
      core.Particles.prototype.draw = origPd;
      core.Bits.prototype.draw = origBd;
    }

    return { w: W, h: H, fps: passFps, n, frames };
  }

  if (pfps && pfps > 0) {
    const baseFps = fps ?? 8;
    const holdN = Math.max(1, Math.round(pfps / baseFps));
    const full = runPass(pfps, false);
    const bare = runPass(pfps, true);
    full.frames.forEach((f, fi) => {
      const b = bare.frames[fi], hold = bare.frames[fi - (fi % holdN)];
      const raw = new Uint32Array(hold.raw), light = new Uint32Array(hold.light);
      const solid = new Uint8Array(hold.solid), thin = new Uint8Array(hold.thin);
      for (let i = 0; i < raw.length; i++) {
        if (f.raw[i] !== b.raw[i] || f.light[i] !== b.light[i]) {
          raw[i] = f.raw[i];
          light[i] = f.light[i];
          solid[i] = f.solid[i];
          thin[i] = f.thin[i];
        }
      }
      f.raw = raw;
      f.light = light;
      f.solid = solid;
      f.thin = thin;
    });
    return full;
  }

  return runPass(fps ?? fx.meta.fps, false);
}

/**
 * Quantize a single Sharp SSAA frame into a 2x2-unified RGBA sheet at frame offset (fx0, fy0).
 */
export function quantizeSharpSsaaFrame(frame, W, H, RAMP, sheet, stridePx, fx0, fy0, lightGain = LIGHT_GAIN) {
  const step = (L) => Math.max(0, Math.min(RAMP.length - 1, Math.round(L * (RAMP.length - 1))));
  const bw = Math.ceil(W / 2), bh = Math.ceil(H / 2);
  const { raw, light, solid, thin } = frame;
  const stepVotes = new Int8Array(RAMP.length);

  for (let by = 0; by < bh; by++) {
    for (let bx = 0; bx < bw; bx++) {
      const th = (BAYER[(by & 3) * 4 + (bx & 3)] + 0.5) / 16;
      let solidCnt = 0, solidLumSum = 0;
      let thinSolidCnt = 0, thinSolidLumMax = 0;
      let thinAlphaMax = 0, thinAlphaLum = 0;
      let sumCa = 0, sumCLumW = 0, sumLi = 0, cnt = 0;
      let minSolidLum = 1, maxSolidLum = 0;
      stepVotes.fill(0);

      for (let dy = 0; dy < 2; dy++) {
        const y = by * 2 + dy;
        if (y >= H) continue;
        for (let dx = 0; dx < 2; dx++) {
          const x = bx * 2 + dx;
          if (x >= W) continue;
          cnt++;
          const i = y * W + x, c = raw[i], l = light[i] & 0xffffff;
          const ca = (c >>> 24) / 255;
          const cl = lum(c & 255, (c >>> 8) & 255, (c >>> 16) & 255);
          const li = Math.min(1, lum(l & 255, (l >>> 8) & 255, (l >>> 16) & 255) * lightGain);
          sumCa += ca;
          if (ca > 0) sumCLumW += cl * ca;
          sumLi += li;
          if (solid[i]) {
            solidCnt++;
            solidLumSum += cl;
            if (cl < minSolidLum) minSolidLum = cl;
            if (cl > maxSolidLum) maxSolidLum = cl;
            stepVotes[step(cl)]++;
            if (thin[i]) {
              thinSolidCnt++;
              if (cl > thinSolidLumMax) thinSolidLumMax = cl;
            }
          } else if (thin[i] && ca > thinAlphaMax) {
            thinAlphaMax = ca;
            thinAlphaLum = cl;
          }
        }
      }

      const avgCa = sumCa / cnt;
      const avgLi = sumLi / cnt;
      const avgCLum = sumCa > 1e-6 ? sumCLumW / sumCa : 0;

      let col = null;
      if (solidCnt >= 2) {
        let s;
        if (maxSolidLum - minSolidLum > 0.30) {
          let bestS = 0, bestV = -1;
          if (solidCnt < 4) {
            for (let k = 0; k < RAMP.length; k++) {
              if (stepVotes[k] > bestV) { bestV = stepVotes[k]; bestS = k; }
            }
          } else {
            for (let k = RAMP.length - 1; k >= 0; k--) {
              if (stepVotes[k] > bestV) { bestV = stepVotes[k]; bestS = k; }
            }
          }
          s = bestS;
        } else {
          s = step(solidLumSum / solidCnt);
        }
        if (avgLi > 0.5) s = Math.min(RAMP.length - 1, s + 1);
        col = RAMP[s];
      } else if (thinSolidCnt >= 1) {
        let s = step(thinSolidLumMax);
        if (avgLi > 0.5) s = Math.min(RAMP.length - 1, s + 1);
        col = RAMP[s];
      } else if (thinAlphaMax > 0 && thinAlphaMax >= th) {
        let s = step(thinAlphaLum);
        if (avgLi > 0.5) s = Math.min(RAMP.length - 1, s + 1);
        col = RAMP[s];
      } else if (solidCnt === 0 && avgCa > 0 && avgCa >= th) {
        let s = step(avgCLum);
        if (avgLi > 0.5) s = Math.min(RAMP.length - 1, s + 1);
        col = RAMP[s];
      } else if (avgLi > th) {
        col = RAMP[Math.max(1, step(avgLi * 0.85))];
      }

      if (col) writeBlock2(sheet, stridePx, 0, W, fx0, fy0, W, H, bx, by, col);
    }
  }
}
