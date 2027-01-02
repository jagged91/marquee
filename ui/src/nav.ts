import { call, on } from "./bridge";
import { signal } from "@preact/signals";
import { sfx } from "./sfx";

/**
 * Focus engine. Everything selectable has data-f. The topmost [data-layer] owns input.
 * Inside a [data-row], left/right stay in the row, and coming back to a row lands where you left it.
 */
export type Button = "up" | "down" | "left" | "right" | "a" | "b" | "x" | "y" | "lb" | "rb" | "lt" | "rt" | "view" | "menu" | "l3" | "r3";
type Handler = (b: Button, repeat: boolean) => boolean | void;
const handlers: { id: number; h: Handler }[] = []; let nextId = 1;
/** An open sheet keeps the controller to itself: handlers from before it opened don't hear anything until it closes. */
const floors: number[] = [];
export function pushFloor() { const id = nextId++; floors.push(id); return () => { const i = floors.indexOf(id); if (i >= 0) floors.splice(i, 1); }; }
const rowMemory = new WeakMap<Element, HTMLElement>();
const layerMemory = new WeakMap<Element, HTMLElement>();

export function pushHandler(h: Handler) { const me = { id: nextId++, h }; handlers.push(me); return () => { const i = handlers.indexOf(me); if (i >= 0) handlers.splice(i, 1); }; }

export const layer = (): HTMLElement => { const l = document.querySelectorAll<HTMLElement>("[data-layer]"); return l[l.length - 1] ?? document.body; };
const visible = (e: HTMLElement) => e.offsetParent !== null && !e.hasAttribute("disabled");
export const all = (root: Element) => [...root.querySelectorAll<HTMLElement>("[data-f]")].filter(visible);
export const current = (): HTMLElement | null => { const a = document.activeElement as HTMLElement | null; return a?.hasAttribute?.("data-f") && layer().contains(a) ? a : null; };

export function focus(el: HTMLElement | null | undefined, instant = false) {
  if (!el) return false;
  el.focus({ preventScroll: true }); strayed = false;
  const row = el.closest("[data-row]"); if (row) rowMemory.set(row, el);
  const l = el.closest("[data-layer]"); if (l) layerMemory.set(l, el);
  reveal(el, instant);
  return true;
}

/**
 * A held direction moves faster than the browser's own smooth scrolling, which starts over at every step and falls behind. So while it's
 * held the page is moved here: smoothly, but never further behind than keeps the focused item on screen.
 */
let held = false, letGo = 0; const chases = new Map<HTMLElement, { to: number; at: number; then: number }>();
function chase(p: HTMLElement, to: number) {
  const on = chases.get(p); to = Math.max(0, Math.min(p.scrollHeight - p.clientHeight, to)); if (on) { on.to = to; return; } chases.set(p, { to, at: p.scrollTop, then: performance.now() }); p.scrollTo({ top: p.scrollTop, behavior: "instant" });
  const step = (now: number) => {
    const c = chases.get(p); if (!c) return; const dt = Math.min(50, Math.max(1, now - c.then)), behind = p.clientHeight * 0.1; c.then = now; let left = (c.to - c.at) * Math.exp(-dt / 55); if (Math.abs(left) > behind) left = Math.sign(left) * behind; if (Math.abs(left) < 0.5) left = 0;
    c.at = c.to - left; p.scrollTo({ top: c.at, behavior: "instant" }); if (left) requestAnimationFrame(step); else chases.delete(p);
  };
  requestAnimationFrame(step);
}

/** Keeps the focused item comfortably inside its scrollers instead of glued to the edge. */
function reveal(el: HTMLElement, instant: boolean) {
  for (let p = el.parentElement; p; p = p.parentElement) {
    const axis = p.dataset.scroll; if (!axis) continue;
    const c = p.getBoundingClientRect(), r = el.getBoundingClientRect(), behavior = instant ? "instant" : "smooth";
    if (axis === "x" && p.dataset.pin !== undefined) {
      // The front row slides under the focus, which stays put on the left. Cards behind it are back to their small size by then.
      const kids = [...p.querySelectorAll<HTMLElement>("[data-f]")], i = kids.indexOf(el), gap = parseFloat(getComputedStyle(p).columnGap) || 0;
      p.scrollTo({ left: Math.max(0, i - 1) * ((parseFloat(getComputedStyle(p).getPropertyValue("--w")) * parseFloat(getComputedStyle(document.documentElement).fontSize)) + gap), behavior });
    } else if (axis === "x") {
      const pad = c.width * 0.18; let d = 0;
      if (r.left < c.left + pad) d = r.left - c.left - pad; else if (r.right > c.right - pad) d = r.right - c.right + pad;
      if (d) p.scrollTo({ left: p.scrollLeft + d, behavior });
    } else {
      if (el.closest("[data-top]")) { if (held && !instant) chase(p, 0); else { chases.delete(p); p.scrollTo({ top: 0, behavior }); } continue; }
      const block = el.closest<HTMLElement>("[data-block]") ?? el, q = block.getBoundingClientRect(), pad = c.height * 0.2; let d = 0;
      // Where it will be once the page has caught up.
      const ahead = (chases.get(p)?.to ?? p.scrollTop) - p.scrollTop, b = { top: q.top - ahead, bottom: q.bottom - ahead, height: q.height };
      if (el.closest(".grid")) { const rem = parseFloat(getComputedStyle(document.documentElement).fontSize), huge = document.documentElement.dataset.big === "2", up = c.top + rem * (huge ? 7.4 : 12.4), low = c.bottom - rem * (huge ? 9 : 12); if (b.top < up) d = b.top - up; else if (b.bottom > low) d = b.bottom - low; }
      else if (b.height > c.height - pad) d = r.top - ahead - c.top - pad;
      else if (b.top < c.top + pad * 0.6) d = b.top - c.top - pad * 0.6; else if (b.bottom > c.bottom - pad * 0.7) d = b.bottom - c.bottom + pad * 0.7;
      if (!d) continue; const to = p.scrollTop + ahead + d; if (held && !instant) chase(p, to); else { chases.delete(p); p.scrollTo({ top: to, behavior }); }
    }
  }
}

export function focusFirst(root: Element = layer(), prefer?: string) {
  const mem = layerMemory.get(root);
  const pick = (prefer && root.querySelector<HTMLElement>(prefer)) || (mem?.isConnected && visible(mem) ? mem : null) || root.querySelector<HTMLElement>("[data-f][data-auto]") || all(root)[0];
  return focus(pick, true);
}

/** After a layer closes. If another one took its place, that one keeps the focus it has. */
export function restore(was: HTMLElement | null) { if (was?.isConnected && layer().contains(was)) focus(was, true); else if (!current()) focusFirst(); }

export function move(dir: "up" | "down" | "left" | "right"): boolean {
  const from = current(); if (!from) return focusFirst();
  const row = from.closest<HTMLElement>("[data-row]"), a = from.getBoundingClientRect();
  const horizontal = dir === "left" || dir === "right";
  // Up and down stay in the part they're in: a settings page never runs on into the list next to it.
  const zone = horizontal ? null : from.closest<HTMLElement>("[data-zone]"), box = horizontal ? null : scroller(from);
  if (box && strayed) { strayed = false; if (!inView(from, box)) { const seen = all(zone ?? box).filter((e) => inView(e, box)), to = dir === "down" ? seen[0] : seen[seen.length - 1]; if (to) return focus(to); return slide(box, dir); } }
  // A row that's too long goes on underneath. Left and right follow it from one line to the next; up and down cross between its lines.
  const apart = (e: HTMLElement) => { const b = e.getBoundingClientRect(); return Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) < Math.min(a.height, b.height) * 0.3; };
  const pool = all(horizontal && row ? row : zone ?? layer()).filter((e) => e !== from && (horizontal ? !row || !apart(e) : !row || !row.contains(e) || apart(e)));
  let best: HTMLElement | null = null, score = Infinity;
  for (const e of pool) {
    const b = e.getBoundingClientRect(); let main: number, off: number;
    if (horizontal) {
      main = dir === "right" ? b.left + b.width / 2 - (a.left + a.width / 2) : a.left + a.width / 2 - (b.left + b.width / 2);
      off = Math.max(0, Math.max(a.top, b.top) - Math.min(a.bottom, b.bottom));
      if (main < 4 || (off > 0 && !row)) continue;
    } else {
      main = dir === "down" ? b.top - a.bottom : a.top - b.bottom;
      if (main < -Math.min(a.height, b.height) * 0.5) continue;
      main = Math.max(0, main);
      off = Math.max(0, Math.max(a.left, b.left) - Math.min(a.right, b.right)) + Math.abs(b.left + b.width / 2 - a.left - a.width / 2) * 0.12;
    }
    const s = main + off * (horizontal ? 3 : 0.9);
    if (s < score) { score = s; best = e; }
  }
  if (!best && horizontal && row) { const line = all(row), to = line[line.indexOf(from) + (dir === "right" ? 1 : -1)]; if (to && apart(to)) best = to; }
  if (!best) return !!box && slide(box, dir);
  if (!horizontal) { const r = best.closest<HTMLElement>("[data-row]"), m = r && r !== row ? rowMemory.get(r) : null; if (m?.isConnected && visible(m)) best = m; }
  return focus(best);
}

// ---------- scrolling without moving the focus ----------
/** The right stick can leave the focus off screen. The next press picks up from what's in view. */
let strayed = false;
const scrolls = (e: HTMLElement) => e.scrollHeight > e.clientHeight + 4 && /auto|scroll/.test(getComputedStyle(e).overflowY);
const inView = (e: HTMLElement, box: HTMLElement) => { const c = box.getBoundingClientRect(), r = e.getBoundingClientRect(), pad = c.height * 0.08; return r.bottom > c.top + pad && r.top < c.bottom - pad; };
/** What the right stick and leftover presses scroll: the page the focus is on, or the one beside a list. */
function scroller(from: HTMLElement | null): HTMLElement | null {
  for (let p = from?.parentElement; p; p = p.parentElement) if (p.dataset.scroll === "y" && !p.classList.contains("cats") && scrolls(p)) return p;
  return [...layer().querySelectorAll<HTMLElement>('[data-scroll="y"]')].find((e) => !e.classList.contains("cats") && scrolls(e)) ?? null;
}
/** Nothing left to select this way, but there may be more to read. */
function slide(box: HTMLElement, dir: string) {
  const room = dir === "down" ? box.scrollHeight - box.clientHeight - box.scrollTop : box.scrollTop; if (room < 2) return false;
  box.scrollBy({ top: (dir === "down" ? 1 : -1) * Math.min(room, box.clientHeight * 0.4), behavior: "smooth" }); return true;
}
let stick = 0, heard = 0, rolling = false, left = 0;
on("stick", (d: { y: number }) => {
  stick = d.y; heard = performance.now(); if (rolling || !stick) return; rolling = true; let was = heard; using.value = "pad"; document.body.classList.remove("mouse");
  const step = (now: number) => {
    if (!stick || now - heard > 600) { rolling = false; stick = 0; left = 0; return; } // a held stick is repeated, so silence means it's gone
    const box = scroller(current()); if (box) { left += stick * Math.abs(stick) * box.clientHeight * 2.2 * Math.min(0.05, Math.max(0, now - was) / 1000); const whole = Math.trunc(left); if (whole) { left -= whole; box.scrollBy({ top: whole, behavior: "instant" }); strayed = true; } }
    was = now; requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
});

const isText = (e: Element | null): e is HTMLInputElement => e instanceof HTMLInputElement && e.type === "text";

export function press(b: Button, repeat = false) {
  held = repeat; document.documentElement.toggleAttribute("data-held", repeat); clearTimeout(letGo); if (repeat) letGo = window.setTimeout(() => document.documentElement.removeAttribute("data-held"), 250);
  const floor = Math.max(0, ...floors); for (let i = handlers.length - 1; i >= 0; i--) if (handlers[i].id > floor && handlers[i].h(b, repeat)) return;
  switch (b) {
    case "up": case "down": case "left": case "right": move(b) ? sfx.move() : !repeat && sfx.edge(); break;
    case "a": { const c = current(); if (!c) { focusFirst(); break; } if (isText(c)) call("keyboard", { open: true }); else { sfx.select(); c.click(); } break; }
  }
}

// Steam's desktop layout also turns a Steam Controller into a keyboard, so one press can arrive twice: once from the
// pad and once as a key. Whichever comes second is an echo.
const seen = { pad: new Map<Button, number>(), key: new Map<Button, number>() };
function echo(from: "pad" | "key", b: Button, repeat: boolean) {
  const now = performance.now(), other = seen[from === "pad" ? "key" : "pad"].get(b) ?? -1e9;
  if (now - other < (from === "key" && repeat ? 600 : 220)) return true;
  seen[from].set(b, now); return false;
}

on("pad", (d: { b: Button; rep: boolean }) => { if (echo("pad", d.b, d.rep)) return; using.value = "pad"; document.body.classList.remove("mouse"); press(d.b, d.rep); });

// A keyboard works too: same buttons, same handlers, plus the shortcuts people expect.
const keys: Record<string, Button> = { ArrowUp: "up", ArrowDown: "down", ArrowLeft: "left", ArrowRight: "right", Enter: "a", " ": "a", Escape: "b", Backspace: "b", BrowserBack: "b", PageUp: "lt", PageDown: "rt", F1: "menu", F2: "x", ContextMenu: "x", F3: "y", "/": "y", F4: "view", F6: "l3", F8: "r3" };
/** What was used last, so the buttons shown are ones the player has under their fingers. */
export const using = signal<"pad" | "keys">("pad");
/** What was typed on a page without a text field. Search starts with it. */
export const typed = { text: "" };
/** Number keys and typing go to the page around everything, when nothing is open on top of it. */
let shell: { tab: (n: number) => void; help: () => void } | null = null;
export const onKeys = (s: typeof shell) => { shell = s; return () => { shell = null; }; };
function edge(last: boolean) {
  const from = current(), row = from?.closest<HTMLElement>("[data-row]"), pool = all(row ?? layer()); if (focus(last ? pool[pool.length - 1] : pool[0])) sfx.move();
}
window.addEventListener("keydown", (e) => {
  const el = document.activeElement, text = isText(el), alone = !floors.length && layer().classList.contains("stage"), key = e.key;
  if (["Shift", "Control", "Alt", "Meta", "AltGraph"].includes(key)) return;
  const wake = () => { e.preventDefault(); using.value = "keys"; document.body.classList.remove("mouse"); };
  if (e.ctrlKey && !e.altKey && !e.metaKey) { const k = key.toLowerCase(); if (k === "f" || k === "k") { wake(); press("y"); } else if (key === "Tab") { wake(); press(e.shiftKey ? "lb" : "rb"); } return; }
  if (e.altKey || e.metaKey) { if (e.altKey && key === "ArrowLeft") { wake(); press("b"); } return; }
  if (key === "Tab") { wake(); if (text) move(e.shiftKey ? "up" : "down"); else press(e.shiftKey ? "lb" : "rb", e.repeat); return; }
  if (key === "F10" && e.shiftKey) { wake(); press("x"); return; }
  if (!text && (key === "Home" || key === "End")) { wake(); edge(key === "End"); return; }
  if (!text && key === "?") { wake(); shell?.help(); return; }
  if (!text && alone && shell && /^[1-9]$/.test(key)) { wake(); shell.tab(Number(key) - 1); return; }
  const b = keys[key];
  if (text ? key === " " || key === "/" : false) return;
  if (!b) { if (!text && alone && shell && key.length === 1 && /[\p{L}\p{N}]/u.test(key)) { wake(); typed.text = key; press("y"); typed.text = ""; } return; }
  if (!text && echo("key", b, e.repeat)) { e.preventDefault(); return; }
  if (text && key === "Enter" && performance.now() - (seen.pad.get("a") ?? -1e9) < 90) { e.preventDefault(); return; }
  if (text && (key === "Backspace" || key === "ArrowLeft" || key === "ArrowRight")) return;
  if (text && key === "Enter") return; // the field's own submit
  if (b === "a" && e.repeat) { e.preventDefault(); return; }
  wake(); press(b, e.repeat);
});
window.addEventListener("mousemove", (e) => { if (e.movementX || e.movementY) document.body.classList.add("mouse"); });
// Re-rendering can drop the focused element; put focus somewhere sensible rather than losing the player.
new MutationObserver(() => { if (!current() && !document.body.classList.contains("mouse")) requestAnimationFrame(() => { if (!current()) focusFirst(); }); }).observe(document.body, { childList: true, subtree: true });
