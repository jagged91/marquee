import { say } from "../words";
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "preact/hooks";
import { AppPlate, Box, Deck, Fi, Plate, Poster, ratioOf, remPx, sized, type Shelf, type Spot } from "../deck";
import { ago, Count, From, GameName, opened, playedFor, sourceName, usedFor, usePad } from "../components";
import { useColor } from "../themes";
import { art, byId, here, hero, launch, library, playable, press, scan, settings, shown, sysById, want, windows, type Entry, type Win } from "../state";
import { byName } from "../state";
import { bright } from "../deep";
import { focus, layer } from "../nav";
import { Mark, PlatformIcon } from "../icons";
import { sfx } from "../sfx";
import { run } from "../filter";
import { BUILTIN, NothingYet, openOptions, showWindow, systemCounts, systemSpot } from "./library";

/** For the second half of a line. */
export const low = (s: string) => s.charAt(0).toLowerCase() + s.slice(1);
/** Where from, when last and for how long, in one line. */
export const story = (e: Entry) => (playable(e) ? [ago(e.last), playedFor(e.played)] : [opened(e.last), usedFor(e.played)]).filter(Boolean).map(say).join(", ") || say(playable(e) ? "Not played yet" : "");
export function AppSquare({ e }: { e: Entry }) {
  useEffect(() => want(e), [e.id]); const c = useColor(art(e.icon) ?? undefined);
  return <span class="square" style={c ? { "--tint": c } : undefined}>{e.icon ? <img src={art(e.icon)} alt="" /> : <b>{e.name[0]}</b>}</span>;
}
/** A game or app as something to stand on a row. */
export function spotOf(e: Entry): Spot {
  const app = !playable(e), win = windows.value.find((w) => w.entry && (e.eds ?? [e]).some((x) => x.id === w.entry)), opens = settings.value.openFirst || !!e.none;
  return { id: e.game ?? e.id, name: e.name, entry: e, away: !e.installed, face: app ? <AppPlate e={e} /> : <Poster e={e} />,
    from: <><From e={e} /><Count e={e} /></>, meta: story(e), icon: win ? "\uE72B" : !e.installed ? "\uE896" : app || opens ? "\uE76C" : "\uF5B0", go: win ? "Go back to it" : e.installed ? "Play" : "Install", act: () => (win ? showWindow(win) : app ? launch(e) : press(e)) };
}
export const appSpot = spotOf;
export const glyphSpot = (id: string, name: string, g: string, about: string, act: () => void, color?: string): Spot => ({ id, name, act, meta: about, look: () => {}, face: <Plate name={name} color={color}><Fi g={g} /></Plate> });
const winSpot = (w: Win): Spot => {
  const e = w.entry ? byId.value.get(w.entry) : undefined;
  return { id: w.hwnd, hwnd: w.hwnd, name: e?.name ?? w.title, entry: e, caption: undefined, face: e ? playable(e) ? <Poster e={e} /> : <AppPlate e={e} /> : <Plate name={w.title} own>{w.icon ? <img src={art(w.icon)} alt="" /> : <PlatformIcon id="pc" />}</Plate>, from: say("Open now"), meta: e ? story(e) : undefined, icon: "\uE72B", go: "Go back to it", act: () => showWindow(w) };
};

export function Home() {
  const every = shown.value, all = here.value, games = all.filter((e) => playable(e) && e.installed), rows = settings.value.presets.filter((p) => p.home);
  const recent = useMemo(() => all.filter((e) => e.last && e.kind !== "tool").sort((a, b) => b.last!.localeCompare(a.last!)).slice(0, 24), [all]);
  const favs = useMemo(() => all.filter((e) => e.fav).sort(byName), [all]);
  // With nothing played yet, lead with PC games that have art rather than an alphabetical wall.
  const suggest = useMemo(() => { const pc = games.filter((e) => e.kind !== "rom"), seed = new Date().getDate(), k = (e: Entry) => (e.id.charCodeAt(seed % 16) * 7 + e.id.charCodeAt(3)) % 97; return [...(pc.length ? pc : games)].sort((a, b) => k(a) - k(b)).slice(0, 18); }, [games.length]);
  const fresh = useMemo(() => [...games].sort((a, b) => b.added.localeCompare(a.added)).slice(0, 20), [games.length]);
  if (!every.length) return scan.value.running ? <Finding /> : <NothingYet />;
  const lead = recent.length ? recent : suggest, layout = settings.value.homeLayout;
  if (layout === "one" || (layout === "flow" && settings.value.textSize > 1.44)) return <One list={lead} />; if (layout === "flow") return <Flow list={lead} />; if (layout === "list") return <Names list={lead} />;
  const open = windows.value.filter((w) => w.title !== "Universal"), launchers = all.filter((e) => e.kind === "launcher").sort(byName);
  const shelves: Shelf[] = [
    { title: "Jump back in", spots: lead.map(spotOf) },
    { title: "Open now", spots: open.map(winSpot) },
    { title: "Favorites", spots: favs.map(spotOf) },
    ...rows.map((p) => ({ id: "preset:" + p.name, title: p.name, spots: run(all, p, settings.value.statuses).slice(0, 24).map(spotOf) })),
    { title: "Maybe tonight", spots: recent.length > 0 && recent.length < 8 ? suggest.filter((e) => !lead.includes(e)).map(spotOf) : [] },
    { title: "Systems", spots: systemCounts().map(systemSpot) },
    { title: "Apps and launchers", spots: [...BUILTIN.map((b) => glyphSpot(b.id, b.name, b.glyph, b.about, b.go)), ...launchers.map(appSpot)] },
    { title: "Recently added", spots: recent.length ? fresh.map(spotOf) : [] },
  ];
  return <Deck shelves={shelves} onOptions={openOptions} />;
}

/** The first search, with the boxes that have turned up so far. */
export function Finding() {
  const l = library.value.filter((e) => playable(e) && !e.hidden).slice(-9).reverse();
  return <div class="finding whole"><Mark /><h1>Looking for your games</h1><p>They appear here as they're found. Big or slow drives take a few minutes.</p><span class="seek"><i /></span><b>{`${library.value.length.toLocaleString()} found so far`}</b><div class="found" aria-hidden="true">{l.map((e) => <Box key={e.id} e={e} />)}</div><button class="sr" data-f data-auto>Looking for your games</button></div>;
}

/** One game at a time, whichever way it's drawn. Left and right turn; so do up and down where there's a list. */
function useTurn(list: Entry[], up = false) {
  const [id, setId] = useState(list[0]?.id), i = Math.max(0, list.findIndex((e) => e.id === id)), e = list[i];
  useEffect(() => { hero.value = e ?? null; }, [e]);
  // The one you're on is a new button every turn, and the controller follows it.
  useLayoutEffect(() => { const el = document.querySelector<HTMLElement>(".whole [data-f]"); if (el && el !== document.activeElement && layer().contains(el)) focus(el, true); }, [e?.id]);
  const to = (n: number) => { if (n < 0 || n >= list.length) return false; setId(list[n].id); sfx.move(); return true; };
  usePad((b, rep) => {
    if (b === "b" && i > 0) { sfx.back(); setId(list[0].id); return true; }
    const d = b === (up ? "up" : "left") ? -1 : b === (up ? "down" : "right") ? 1 : 0; if (!d) return ["up", "down", "left", "right"].includes(b); if (!to(i + d) && !rep) sfx.edge(); return true;
  }, []);
  const spun = useRef(0), wheel = (ev: WheelEvent) => { const n = performance.now(); if (n - spun.current < 160) return; spun.current = n; to(i + (ev.deltaY + ev.deltaX > 0 ? 1 : -1)); };
  return { i, e, to, wheel };
}
const place = (i: number, n: number) => say("{0} of {1}").replace("{0}", (i + 1).toLocaleString()).replace("{1}", n.toLocaleString());
const start = (e: Entry) => { const s = spotOf(e); s.act(); };
function One({ list }: { list: Entry[] }) {
  const { i, e, to, wheel } = useTurn(list); if (!e) return <NothingYet />; const s = spotOf(e), next = list[i + 1];
  return <div class="whole" onWheel={wheel}><div class={`hero-one ${e.hero ? "" : "narrow"}`} key={e.id}><span class="src"><From e={e} /><Count e={e} /></span><OneName e={e} /><p>{story(e)}</p></div>
    <div class="one-go"><button class="go main" data-f data-auto data-id={e.id} onClick={() => start(e)} onContextMenu={(ev) => { ev.preventDefault(); openOptions(e); }}><Fi g={s.icon!} />{playable(e) ? s.go : e.installed ? "Open" : "Install"}</button><button class="go" tabIndex={-1} onClick={() => openOptions(e)}>Options</button></div>
    <div class="turner"><button tabIndex={-1} aria-label="Previous" onClick={() => to(i - 1)}><Fi g={"\uE76B"} /></button><span>{place(i, list.length)}</span><button tabIndex={-1} aria-label="Next" onClick={() => to(i + 1)}><Fi g={"\uE76C"} /></button></div>{next && <p class="nextup"><span>{say("Next: {0}").replace("{0}", next.name)}</span></p>}</div>;
}
const OneName = ({ e }: { e: Entry }) => (e.logo && settings.value.logos ? <GameName e={e} bright={bright.value} /> : <h1 translate={false} data-long={sized(e.name)}>{e.name}</h1>);
function Flow({ list }: { list: Entry[] }) {
  const { i, e, to, wheel } = useTurn(list); if (!e) return <NothingYet />; const face = (g: Entry) => (playable(g) ? <Box e={g} /> : <AppSquare e={g} />);
  const fit = innerHeight / remPx() / 67.5; return <div class="whole" onWheel={wheel}><div class="flow" style={{ zoom: fit }}>{list.map((g, n) => { const d = n - i, a = Math.abs(d); if (a > 5) return null;
    return d === 0 ? <button key={g.id} class="mid" style={{ "--ratio": playable(g) ? ratioOf(art(g.cover)) ?? (g.cover ? 0.7 : 0.75) : 1 }} data-f data-auto data-id={g.id} aria-label={g.name} onClick={() => start(g)} onContextMenu={(ev) => { ev.preventDefault(); openOptions(g); }}>{face(g)}</button>
      : <button key={g.id} class="side" tabIndex={-1} aria-hidden="true" onClick={() => to(n)} style={{ zIndex: 10 - a, transform: `translateX(${Math.sign(d) * (22.125 + (a - 1) * 10.125)}rem) rotateY(${-Math.sign(d) * 52}deg)` }}><span>{face(g)}<u style={{ opacity: 0.1 + 0.1 * a }} /></span></button>; })}</div>
    <div class="flow-name" key={e.id} style={{ top: 46.4 * fit + "rem" }}><h1 translate={false} data-long={sized(e.name)}>{e.name}</h1><span class="src"><From e={e} /><Count e={e} />{story(e) && <span class="then">{story(e)}</span>}</span></div><p class="nextup"><span>{place(i, list.length)}</span></p></div>;
}
function Names({ list }: { list: Entry[] }) {
  const { i, e, to, wheel } = useTurn(list, true); if (!e) return <NothingYet />;
  // Every name has the same height, so the list moves by one step at a time.
  const step = 6.4, tall = innerHeight / remPx(), mid = tall / 2, low = tall - 11, top = 14.5, first = Math.floor((mid - top) / step);
  return <div class="whole names" onWheel={wheel}><h2 style={{ opacity: i > Math.max(0, first - 1) ? 0 : 1 }}>Jump back in</h2>{list.map((g, n) => { const d = n - i, y = mid + d * step, gone = y < top || y > low;
    return <button key={g.id} class={d === 0 ? "lit" : ""} data-f={d === 0 ? "" : undefined} data-auto={d === 0 ? "" : undefined} data-id={g.id} tabIndex={d === 0 ? 0 : -1} aria-label={g.name} style={{ transform: `translate3d(0, ${y}rem, 0)`, opacity: gone ? 0 : 1, pointerEvents: gone ? "none" : undefined }} onClick={() => (d ? to(n) : start(g))} onContextMenu={(ev) => { ev.preventDefault(); openOptions(g); }}>
      <b translate={false}>{g.name}</b><small>{g.kind === "rom" ? sysById.value.get(g.system!)?.name ?? "ROM" : sourceName(g)}</small></button>; })}</div>;
}
