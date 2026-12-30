import { useEffect, useRef, useState } from "preact/hooks";
import { Sheet } from "./components";
import { focus } from "./nav";
import { addons, art, settings, setSettings, sysById, type Entry } from "./state";

const THEMES: [string, string][] = [["game", "Follows the game"], ["midnight", "Midnight"], ["black", "Black, for OLED"], ["slate", "Slate"], ["forest", "Forest"], ["wine", "Wine"], ["abyss", "Deep sea"], ["sunset", "Sunset"], ["neon", "Neon grid"], ["phosphor", "Green screen"], ["plum", "Plum"]];
export const LIGHTS: [string, string][] = [["theme", "Match the theme"], ["amber", "Amber"], ["coral", "Coral"], ["rose", "Rose"], ["violet", "Violet"], ["ice", "Ice"], ["mint", "Mint"]];
export const themeName = (id: string) => THEMES.find((t) => t[0] === id)?.[1] ?? addons.value.find((a) => "addon:" + a.id === id)?.name ?? "Follows the game";

/** Every theme as a small picture of itself. Moving over one tries it on. */
export function Themes({ onClose }: { onClose: () => void }) {
  const was = useRef({ theme: settings.value.theme, accent: settings.value.accent }), root = document.documentElement, extra = addons.value.filter((a) => a.on && a.theme);
  const tryOn = (theme: string, accent: string) => { root.dataset.theme = theme; root.dataset.accent = accent; };
  useEffect(() => { const el = document.querySelector<HTMLElement>(".looks .on"); if (el) focus(el, true); return () => tryOn(settings.value.theme.startsWith("addon:") ? "midnight" : settings.value.theme, settings.value.accent); }, []);
  // Each theme brings its own lights, unless the player has chosen some.
  const lights = was.current.accent, use = (theme: string) => { setSettings({ theme, accent: lights }); onClose(); };
  return <Sheet label="Theme" onClose={onClose} hints={[["a", "Use"], ["b", "Back"]]}><h1>Theme</h1><div class="looks">
    {THEMES.map(([id, name]) => <button key={id} data-f data-auto={id === settings.value.theme ? "" : undefined} class={id === settings.value.theme ? "on" : ""} onFocus={() => tryOn(id, lights)} onClick={() => use(id)}><span class="look" data-theme={id} data-accent={lights} aria-hidden="true"><span class="room" /><i /><i /><i /><u /></span><b>{name}</b></button>)}
    {extra.map((a) => <button key={a.id} data-f class={"addon:" + a.id === settings.value.theme ? "on" : ""} onClick={() => use("addon:" + a.id)}><span class="look" data-theme="midnight" data-accent="amber" aria-hidden="true"><span class="room" /><i /><i /><i /><u /></span><b>{a.name}</b></button>)}
  </div></Sheet>;
}

export const FONTS: [string, string, string][] = [["universal", "Universal", "Light and open"], ["marquee", "Marquee", "Tall and bright, like a cinema sign"], ["clean", "Clean", "Simple and modern"], ["round", "Rounded", "Soft and friendly"], ["grotesque", "Poster", "A bit of character"], ["story", "Storybook", "Classic, with serifs"], ["speed", "Speed", "Sporty and technical"], ["space", "Space", "Wide and futuristic"], ["arcade", "Arcade", "Pixels"], ["read", "Easy to read", "Extra clear letters"], ["windows", "Windows", "The same as your PC"]];
export const fontName = (id: string) => FONTS.find((f) => f[0] === id)?.[1] ?? "Universal";
/** Moving over one tries it on everything. */
export function Fonts({ onClose }: { onClose: () => void }) {
  const root = document.documentElement; useEffect(() => () => { root.dataset.font = settings.value.font; }, []);
  return <Sheet label="Font" side onClose={onClose} hints={[["a", "Use"], ["b", "Back"]]}><h1>Font</h1>{FONTS.map(([id, name, note]) => <button key={id} class="item fontpick" data-f data-font={id} data-auto={id === settings.value.font ? "" : undefined} onFocus={() => { root.dataset.font = id; }} onClick={() => { setSettings({ font: id }); onClose(); }}><span><b>{name}</b><small>{note}</small></span>{id === settings.value.font && <span class="value">✓</span>}</button>)}</Sheet>;
}

const seen = new Map<string, string | undefined>();
/** The strongest color in a cover, kept dark enough for cream text to sit on. */
async function colorOf(src: string) {
  if (seen.has(src)) return seen.get(src);
  const i = new Image(); i.crossOrigin = "anonymous"; i.src = src + "?c"; let out: string | undefined;
  try {
    await i.decode(); const c = document.createElement("canvas"); c.width = c.height = 24; const g = c.getContext("2d", { willReadFrequently: true })!; g.drawImage(i, 0, 0, 24, 24); const d = g.getImageData(0, 0, 24, 24).data, bins = Array.from({ length: 12 }, () => [0, 0, 0, 0]);
    for (let k = 0; k < d.length; k += 4) { const [r, gr, b] = [d[k], d[k + 1], d[k + 2]], hi = Math.max(r, gr, b), lo = Math.min(r, gr, b), sat = hi ? (hi - lo) / hi : 0; if (hi < 40 || sat < 0.25) continue; const h = hi === r ? ((gr - b) / (hi - lo) + 6) % 6 : hi === gr ? (b - r) / (hi - lo) + 2 : (r - gr) / (hi - lo) + 4, w = sat * hi, x = bins[Math.floor(h * 2) % 12]; x[0] += r * w; x[1] += gr * w; x[2] += b * w; x[3] += w; }
    const top = bins.reduce((a, b) => (b[3] > a[3] ? b : a)); if (top[3] > 3000) out = `oklch(from rgb(${top.slice(0, 3).map((v) => Math.round(v / top[3])).join(" ")}) .36 min(c, .11) h)`;
  } catch { /* no picture, no color */ }
  if (seen.size > 400) seen.clear(); seen.set(src, out); return out;
}
/** The strongest color in an icon, for the case its app comes in. */
export function useColor(src?: string) { const [c, set] = useState<string | undefined>(src ? seen.get(src) : undefined); useEffect(() => { let on = true; if (src) colorOf(src).then((x) => on && set(x)); return () => { on = false; }; }, [src]); return c; }
/** What the room should be lit with: the focused game on Home, the console on its own page. */
export function useTint(e: Entry | null, system?: string) {
  const [tint, set] = useState<string | undefined>(), on = settings.value.gameColors && settings.value.theme !== "black", cover = art(e?.cover ?? e?.icon), sys = sysById.value.get(system ?? "")?.color;
  useEffect(() => { let live = true; const t = setTimeout(async () => { const c = !on ? undefined : sys ? `oklch(from ${sys} .36 min(c, .11) h)` : cover ? await colorOf(cover) : undefined; if (live) set(c); }, 160); return () => { live = false; clearTimeout(t); }; }, [on, cover, sys]);
  return tint;
}
