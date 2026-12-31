import { signal } from "@preact/signals";
import type { ComponentChildren } from "preact";
import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import { move } from "./nav";
import { PlatformIcon } from "./icons";
import { deepOf, type Deep } from "./deep";
import { art, hero, settings, want, type Entry } from "./state";
import { Cover, tint } from "./components";
import { useColor } from "./themes";

/** One thing on a row. Every tile on a row is the same size, whether you're on it or not; what's known about it is written above the row. */
export interface Spot {
  id: string; name: string; face: ComponentChildren; act: () => void;
  from?: ComponentChildren; meta?: ComponentChildren; icon?: string; go?: string; entry?: Entry; hwnd?: string; away?: boolean;
  /** Written under the tile, for pictures that don't say what they're of. */
  caption?: string; look?: () => void; options?: () => void;
}
export interface Shelf { title: string; id?: string; spots: Spot[]; /** Wide pictures instead of box shapes. */ wide?: boolean }
export const Fi = ({ g }: { g: string }) => <i class="fi" aria-hidden="true">{g}</i>;

/** How wide each cover is for its height, once it has been seen. */
const shapes = new Map<string, number>(), seen = signal(0);
const noteShape = (src: string, i: HTMLImageElement) => { const r = i.naturalWidth / i.naturalHeight; if (r && shapes.get(src) !== r) { shapes.set(src, r); seen.value++; } };
export const ratioOf = (src?: string) => { seen.value; return src ? shapes.get(src) : undefined; };

/** Changes when the window does, so sizes are worked out again. */
const resized = signal(0); addEventListener("resize", () => { resized.value++; });
export const remPx = () => parseFloat(getComputedStyle(document.documentElement).fontSize);
/** Shares a width out between columns. Fewer than asked for when they'd get too narrow for a name. */
export function columns(width: number, many: number, least: number) {
  const gap = 0.25, cols = Math.max(2, Math.min(many, Math.floor((width / least + gap) / (1 + gap)))), w = width / (cols + gap * (cols - 1)); return { cols, w, gap: w * gap };
}
/** Tiles on a row are as wide as the ones in the grids, unless the screen isn't high enough for that. */
function measure() {
  resized.value; const s = settings.value, rem = remPx(), big = s.textSize > 1.44, huge = s.textSize > 1.81, high = innerHeight / rem, across = innerWidth / rem - (big ? 7.2 : 12), head = huge ? 6.4 : 9, foot = huge ? 6 : 9;
  const c = columns(across, s.perRow, 9), tall = Math.max(10, Math.min(c.w * POSTER, high * 0.3, high - head - foot - (huge ? 15.5 : 18.5))), w = tall / POSTER, gap = Math.max(2.4, w * 0.22);
  const peek = huge ? 0.8 : Math.max(1, Math.min(11.5, high - head - foot - 17.5 - tall)); return { w, tall, gap, across, top: high - foot - peek - tall };
}
export const POSTER = 1.4333;

/** A cover in its own shape, or a plain card in the color of its system. */
export function Box({ e }: { e: Entry }) {
  useEffect(() => want(e), [e.id]); const [bad, setBad] = useState(false), src = art(e.cover);
  if (src && !bad) return <img class="box" src={src} alt="" loading="lazy" onLoad={(ev) => noteShape(src, ev.currentTarget)} onError={() => setBad(true)} />;
  return <span class="bare" style={{ "--tint": tint(e) }}>{e.icon ? <img class="icon" src={art(e.icon)} alt="" /> : <PlatformIcon id={e.system ?? e.origin ?? "pc"} />}<b translate={false}>{e.name}</b></span>;
}
/** A game on a tile: its cover, whatever shape that is, or its name when there's none. */
export const Poster = ({ e }: { e: Entry }) => (e.cover ? <Cover e={e} /> : <Bare e={e} />);
function Bare({ e }: { e: Entry }) { useEffect(() => want(e), [e.id]); return <Plate name={e.name} color={tint(e)} own>{e.icon ? <img src={art(e.icon)} alt="" /> : <PlatformIcon id={e.system ?? e.origin ?? "pc"} />}</Plate>; }
/** Anything that's known by an icon, on a tile the size of a game's. */
export const Plate = ({ name, color, children, own }: { name: string; color?: string; children: ComponentChildren; own?: boolean }) => <span class="bare plate" style={{ "--tint": color ?? "#4b5575" }}><span>{children}</span><b translate={own ? false : undefined}>{name}</b></span>;
export function AppPlate({ e }: { e: Entry }) {
  useEffect(() => want(e), [e.id]); const c = useColor(art(e.icon) ?? undefined);
  return <Plate name={e.name} color={c ?? undefined} own>{e.icon ? <img src={art(e.icon)} alt="" /> : <i class="initial">{e.name[0]}</i>}</Plate>;
}
/** Long names get smaller type instead of being cut. */
export const sized = (name: string) => (name.length <= 15 ? undefined : name.length <= 24 ? "2" : name.length <= 42 ? "3" : "4");

/** The game's picture behind its page. A big one fills the screen; a small one hangs in a frame over its own colors. */
export function Behind({ src, own = true, dots }: { src?: string; own?: boolean; dots?: boolean }) {
  const [d, setD] = useState<Deep | undefined>(); useEffect(() => { setD(undefined); if (!src) return; let on = true; const i = new Image(); i.crossOrigin = "anonymous"; i.onload = () => { if (on) setD(deepOf(i, src)); }; i.src = src; return () => { on = false; }; }, [src]);
  if (!src || !d) return null; const whole = own && !d.small;
  return <><div class={`behind ${whole ? "" : "soft"}`} style={{ backgroundImage: `url(${whole ? src : d.soft ?? src})` }} />{!whole && <img class={`hung ${dots && own ? "dots" : ""}`} src={src} alt="" />}</>;
}
const key = (s: Shelf) => s.id ?? s.title;
/** Where the player last was on each page of rows. */
export const lastAt = new Map<string, string>();
/** How far down the rows the player is. */
export const depth = signal(0);
/** Rows that move under a fixed place. The one you're on always sits at the same height, with the words about it above. */
export function Deck({ shelves, onOptions, keep }: { shelves: Shelf[]; onOptions?: (e: Entry) => void; /** Comes back to the same tile when the page is opened again. */ keep?: string }) {
  const rows = shelves.filter((s) => s.spots.length), wheel = useRef(0), m = measure();
  const [at, setAt] = useState(() => { const id = keep && lastAt.get(keep); for (const [r, s] of rows.entries()) { const i = id ? s.spots.findIndex((x) => x.id === id) : -1; if (i >= 0) return { row: r, col: { [key(s)]: i } as Record<string, number> }; } return { row: 0, col: {} as Record<string, number> }; }), begin = useRef(at);
  const row = Math.min(at.row, rows.length - 1);
  useLayoutEffect(() => { depth.value = row; return () => { depth.value = 0; }; }, [row]);
  const on = (r: number, i: number, s: Spot) => { hero.value = s.entry ?? null; s.look?.(); if (keep) lastAt.set(keep, s.id); setAt((o) => (o.row === r && o.col[key(rows[r])] === i ? o : { row: r, col: { ...o.col, [key(rows[r])]: i } })); };
  // The browser must never scroll these by itself.
  const still = (ev: Event) => { const t = ev.currentTarget as HTMLElement; t.scrollTop = 0; t.scrollLeft = 0; };
  const colOf = (r: Shelf) => Math.min(at.col[key(r)] ?? 0, r.spots.length - 1), size = (r: Shelf) => { const w = r.wide ? m.w * 1.7 : m.w; return { w, h: r.wide ? w * 0.5636 : m.tall, all: (r.wide ? w * 0.5636 + 4 : m.tall) + 7.6 }; };
  const now = rows[row], it = now?.spots[colOf(now)]; const ys: number[] = []; rows.forEach((r, n) => { ys[n] = n ? ys[n - 1] + size(rows[n - 1]).all : 0; });
  return <div class="deck" onScroll={still} onWheel={(ev) => { const n = performance.now(); if (n - wheel.current < 160) return; wheel.current = n; const d = Math.abs(ev.deltaX) > Math.abs(ev.deltaY) || ev.shiftKey ? (ev.deltaX + ev.deltaY > 0 ? "right" : "left") : ev.deltaY > 0 ? "down" : "up"; move(d); }}>
    {it && <div class="words-shade" style={{ bottom: `calc(100vh - ${m.top - 6.4}rem)` }} />}{it && <div class="tell words" key={key(now) + it.id} style={{ bottom: `calc(100vh - ${m.top - 6.4}rem)` }}>{it.from && <span class="src">{it.from}</span>}<strong translate={it.entry || it.caption ? false : undefined} data-long={sized(it.name)}>{it.name}</strong>{it.meta && <span class="sub">{it.meta}</span>}</div>}
    {rows.map((r, n) => { const d = n - row, col = colOf(r), z = size(r), fit = Math.max(1, Math.floor((m.across + m.gap) / (z.w + m.gap))), x = Math.min(col, Math.max(0, r.spots.length - fit)) * (z.w + m.gap);
      return <section key={key(r)} class={`shelf-row ${d === 0 ? "on" : d < 0 ? "past" : "next"} ${Math.abs(d) > 1 ? "far" : ""} ${r.wide ? "broad" : ""}`} data-row style={{ transform: `translate3d(0, ${m.top + ys[n] - ys[row]}rem, 0)`, "--tw": z.w + "rem", "--th": z.h + "rem" }}>
        <h2>{r.title}</h2>
        <div class="reel-row" style={{ transform: `translate3d(${-x}rem, 0, 0)`, gap: m.gap + "rem" }}>{r.spots.map((s, i) => { const lit = d === 0 && i === col;
          return <button key={s.id} class={`spot ${lit ? "lit" : ""} ${s.away ? "away" : ""}`} data-f data-id={s.entry?.id} data-hwnd={s.hwnd} data-auto={n === begin.current.row && i === (begin.current.col[key(r)] ?? 0) ? "" : undefined} aria-label={s.name} onFocus={() => on(n, i, s)} onClick={() => s.act()} onContextMenu={(ev) => { ev.preventDefault(); if (s.entry) onOptions?.(s.entry); else s.options?.(); }}>
            {Math.abs(d) <= 2 && Math.abs(i - col) < 20 && <><span class="face">{s.face}{s.away && <i class="badge"><Fi g={"\uE896"} /></i>}</span>{s.caption && <span class="cap" translate={false}>{s.caption}</span>}</>}
          </button>; })}</div></section>; })}
  </div>;
}
