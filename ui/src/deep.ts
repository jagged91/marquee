import { signal } from "@preact/signals";
import { settings } from "./state";

/** Dark words on a light picture right now. */
export const bright = signal(false);

/** What a picture asks of the text on it. */
export interface Deep { ink: string; paper: string; light: boolean; topLight: boolean; small: boolean; soft?: string }
const known = new Map<string, Deep>();
const lum = (c: number[]) => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
/** The hue where the text sits, very dark or very light, so what's on top always reads. */
function shade([r, g, b]: number[], light: boolean) {
  const hi = Math.max(r, g, b) / 255, lo = Math.min(r, g, b) / 255, d = hi - lo, l = (hi + lo) / 2, s = d ? d / (1 - Math.abs(2 * l - 1)) : 0, [x, y, z] = [r / 255, g / 255, b / 255];
  const h = !d ? 0 : 60 * (hi === x ? ((y - z) / d + 6) % 6 : hi === y ? (z - x) / d + 2 : (x - y) / d + 4); return `hsl(${Math.round(h)} ${Math.round(Math.min(s, 0.45) * 100)}% ${light ? 91 : 11}%)`;
}
export function deepOf(i: HTMLImageElement, key: string): Deep | undefined {
  const had = known.get(key); if (had) return had;
  try {
    const c = document.createElement("canvas"), g = c.getContext("2d", { willReadFrequently: true })!; c.width = 32; c.height = 18; g.drawImage(i, 0, 0, 32, 18);
    const mean = (x: number, y: number, w: number, h: number) => { const p = g.getImageData(x, y, w, h).data, o = [0, 0, 0]; for (let k = 0; k < p.length; k += 4) for (let j = 0; j < 3; j++) o[j] += p[k + j]; return o.map((v) => v / (p.length / 4)); };
    const at = mean(0, 9, 16, 9), top = mean(0, 0, 32, 3), small = i.naturalWidth < 900, light = !small && lum(at) > 140;
    // Blurred once at a small size: a live blur over the whole screen costs frames on every move.
    const s = document.createElement("canvas"), w = (s.width = 160), h = (s.height = 90), q = s.getContext("2d")!, k = Math.max(w / i.naturalWidth, h / i.naturalHeight) * 1.35, iw = i.naturalWidth * k, ih = i.naturalHeight * k;
    q.filter = "blur(11px) saturate(1.3)"; q.drawImage(i, (w - iw) / 2, (h - ih) * 0.3, iw, ih);
    const out: Deep = { ink: shade(at, false), paper: shade(at, true), light, topLight: !small && lum(top) > 140, small, soft: s.toDataURL("image/jpeg", 0.92) };
    if (known.size > 200) known.clear(); known.set(key, out); return out;
  } catch { return undefined; }
}
/** The same darkness when there's only a color to go by. */
export const roomInk = (tint: string) => `oklch(from ${tint} .21 min(c, .05) h)`;
/** Colors everything after a picture. Themes with their own colors keep them. The change itself is slow: see --deep in styles.css. */
export function wear(d: Deep | undefined, home: boolean, tint?: string) {
  const root = document.documentElement, own = settings.value.theme === "game" && !settings.value.contrast;
  if (!own) root.style.removeProperty("--deep"); else if (d) { root.style.setProperty("--deep", d.ink); root.style.setProperty("--paper", d.paper); } else if (tint) root.style.setProperty("--deep", roomInk(tint));
  bright.value = own && home && !!d?.light; root.toggleAttribute("data-bright", bright.value); root.toggleAttribute("data-bright-top", own && home && !!d?.topLight);
}
