import { say } from "../words";
import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { focus } from "../nav";
import { ago, AppFace, Ask, Bulbs, Card, Cover, Empty, Field, From, Glyph, Grid, GameName, Item, Pick, playedFor, Row, Sheet, Toggle, usePad } from "../components";
import { want, art, asleep, byId, byName, chooseEmulator, fail, hero, vista, launch, library, page, playable, press, quick, scan, screen, setEntry, settings, setSettings, shown, sysById, systems, toast, windows, type Entry, type Kind, type PerGame, type Win } from "../state";
import { sfx } from "../sfx";
import { arrange, busy, matches, run, type Filter } from "../filter";
import { FilterSheet, label, listed, PickOne, setView, sortedBy, SortSheet, useSelect, viewOf } from "./browse";
import { PlatformIcon, Rebuilt } from "../icons";
import { Case } from "../components";
import { SITES } from "./captures";
import { Gone } from "./recomps";
import { Advanced, Artwork, Edit, Lists, More, statusPick } from "./game";

export const options = signal<Entry | null>(null);
export const openOptions = (e: Entry) => { sfx.select(); options.value = e; };
export const focusedEntry = () => { const id = (document.activeElement as HTMLElement | null)?.dataset?.id; return id ? byId.value.get(id) : undefined; };

export async function showWindow(w: Win) { asleep.value = true; await call("win.show", { hwnd: w.hwnd }).catch(fail); }
function WinCard({ w }: { w: Win }) {
  const e = w.entry ? byId.value.get(w.entry) : undefined;
  return <button class="card window" data-f data-hwnd={w.hwnd} onFocus={() => { if (e) hero.value = e; }} onClick={() => showWindow(w)}><span class="art">{w.shot ? <img src={art(w.shot)} alt="" /> : e?.hero && e.kind !== "rom" ? <img src={art(e.hero)} alt="" /> : e ? <Cover e={e} /> : <span class="initial">{(w.exe || w.title)[0]?.toUpperCase()}</span>}<i class="live">Open</i></span><span class="name">{e?.name ?? w.title}</span></button>;
}
export const BUILTIN = [
  { id: "browser", name: "Browser", glyph: "\uE774", go: () => { asleep.value = true; call("browser", {}).catch(fail); } },
  { id: "files", name: "Files", glyph: "\uE8B7", go: () => { screen.value = { name: "files" }; } },
  { id: "stats", name: "Statistics", glyph: "\uE9D2", go: () => { screen.value = { name: "stats" }; } },
  { id: "captures", name: "Captures", glyph: "\uE722", go: () => { screen.value = { name: "captures" }; } },
  { id: "trophies", name: "Achievements", glyph: "\uE734", go: () => { screen.value = { name: "trophies" }; } },
];
export const Builtins = () => <>{BUILTIN.map((b) => <button key={b.id} class="card tile" data-f onFocus={() => { hero.value = null; }} onClick={b.go}><span class="art"><Case kind="Built in"><span class="initial glyphface">{b.glyph}</span></Case></span><span class="name">{b.name}</span></button>)}</>;

export function SysTile({ id, count }: { id: string; count: number }) {
  const s = sysById.value.get(id)!;
  return <button class="card system" data-f style={{ "--tint": s.color }} data-sys={id} onFocus={() => { hero.value = null; lookingAt.value = id; }} onClick={() => { screen.value = { name: "system", id }; }}><span class="art"><PlatformIcon id={id} /><strong data-long={s.short.length > 8 ? "" : undefined}>{s.short}</strong><small>{s.maker} {s.year}</small></span><span class="name">{count.toLocaleString()} {count === 1 ? "game" : "games"}</span></button>;
}
export function systemCounts() { const m = new Map<string, number>(); for (const e of shown.value) if (e.kind === "rom") m.set(e.system!, (m.get(e.system!) ?? 0) + 1); return systems.value.filter((s) => m.has(s.id)).map((s) => ({ id: s.id, count: m.get(s.id)! })); }

export function Home() {
  const all = shown.value, games = all.filter((e) => playable(e) && e.installed), rows = settings.value.presets.filter((p) => p.home);
  const recent = useMemo(() => all.filter((e) => e.last && e.kind !== "tool").sort((a, b) => b.last!.localeCompare(a.last!)).slice(0, 16), [all]);
  const favs = useMemo(() => all.filter((e) => e.fav).sort(byName), [all]);
  // With nothing played yet, lead with PC games that have art rather than an alphabetical wall.
  const suggest = useMemo(() => { const pc = games.filter((e) => e.kind !== "rom"); const seed = new Date().getDate(); return [...pc].sort((a, b) => ((a.id.charCodeAt(seed % 16) * 7 + a.id.charCodeAt(3)) % 97) - ((b.id.charCodeAt(seed % 16) * 7 + b.id.charCodeAt(3)) % 97)).slice(0, 18); }, [games.length]);
  const fresh = useMemo(() => [...games].sort((a, b) => b.added.localeCompare(a.added)).slice(0, 16), [games.length]);
  const open = windows.value.filter((w) => w.title !== "Universal"), sys = systemCounts(), launchers = all.filter((e) => e.kind === "launcher").sort(byName);
  if (!all.length) return <NothingYet />;
  const lead = recent;
  return <>
    <Front list={lead.length ? lead : suggest} />
    {lead.length > 0 && games.length > lead.length && lead.length < 8 && <Row title="Maybe tonight">{suggest.filter((e) => !lead.includes(e)).map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>}
    {open.length > 0 && <Row title="Open now">{open.map((w) => <WinCard key={w.hwnd} w={w} />)}</Row>}
    {favs.length > 0 && <Row title="Favorites">{favs.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>}
    {rows.map((p) => { const l = run(all, p, settings.value.statuses).slice(0, 24); return l.length > 0 && <Row key={p.name} title={p.name}>{l.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>; })}
    {sys.length > 0 && <Row title="Systems">{sys.map((s) => <SysTile key={s.id} {...s} />)}</Row>}
    <Row title="Apps and launchers"><Builtins />{launchers.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>
    {recent.length > 0 && <Row title="Recently added">{fresh.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>}
  </>;
}
/** The first thing on screen: what you played last along the top, and the one you're on filling the rest. */
function Front({ list }: { list: Entry[] }) {
  const e = hero.value, v = vista.value, box = e && playable(e) && e.cover && (!e.hero || !settings.value.backgrounds || (!!v && v.src === art(e.hero) && !v.clear));
  return <section class="front" data-block data-top><div class="strip" data-row data-scroll="x" data-pin>{list.map((g, i) => <button key={g.id} class={`face ${g.installed ? "" : "away"} ${e?.id === g.id ? "at" : ""}`} data-f data-id={g.id} data-auto={i === 0 ? "" : undefined} aria-label={g.name} onFocus={() => { hero.value = g; }} onClick={() => (playable(g) ? press : launch)(g)} onContextMenu={(ev) => { ev.preventDefault(); openOptions(g); }}><span class="art">{playable(g) ? <Cover e={g} /> : <AppFace e={g} />}{g.kind === "port" && <Rebuilt system={g.origin} />}</span></button>)}<span class="end" /></div>
    {box && <div class="boxart" key={e.id} aria-hidden="true"><img src={art(e.cover)} alt="" onLoad={(ev) => { const i = ev.currentTarget, r = i.naturalWidth / i.naturalHeight; i.parentElement!.style.width = r > 1.15 ? "31rem" : r > 0.85 ? "25rem" : "21rem"; }} /><img class="mirror" src={art(e.cover)} alt="" /></div>}{e && !box && !e.hero && !e.cover && e.icon && <div class="boxart relic" key={e.id} aria-hidden="true"><img class="haze" src={art(e.icon)} alt="" /><img src={art(e.icon)} alt="" onLoad={(ev) => { const i = ev.currentTarget; if (i.naturalWidth <= 64) i.style.imageRendering = "pixelated"; }} /></div>}<HeroTitle /></section>;
}
function HeroTitle() {
  const e = hero.value;
  if (!e) return <header class="billing"><p>&nbsp;</p><h1 class="quiet">{new Date().getHours() < 5 ? "Still up?" : new Date().getHours() < 12 ? "Good morning" : new Date().getHours() < 18 ? "Good afternoon" : "Good evening"}</h1><p class="meta">&nbsp;</p></header>;
  const win = windows.value.find((w) => w.entry === e.id);
  return <header class="billing" key={e.id}><p class="eyebrow"><From e={e} /></p><GameName e={e} /><p class="meta">{[ago(e.last), playedFor(e.played)].filter(Boolean).map(say).join(", ") || (playable(e) ? "Not played yet" : "\u00a0")}</p><div class="gos" data-row><button class="go main" data-f onClick={() => (win ? showWindow(win) : launch(e))}><i class="fi">{win ? "\uE72B" : e.installed ? "\uE768" : "\uE896"}</i>{win ? "Go back to it" : !e.installed ? "Install" : playable(e) ? "Play" : "Open"}</button>{playable(e) && <button class="go" data-f onClick={() => { sfx.select(); page.value = e.id; }}>About this game</button>}<button class="go round" data-f aria-label="Options" onClick={() => openOptions(e)}><i class="fi">{"\uE712"}</i></button></div></header>;
}
export function NothingYet() {
  return scan.value.running ? <Empty title="Looking for your games" body="They'll appear here as they're found. Big or slow drives take a few minutes."><Bulbs /></Empty>
    : <Empty title="No games found yet" body="Universal can search every drive for games, ROMs, emulators and launchers. It only reads; nothing is moved or changed."><button class="big" data-f data-auto onClick={() => call("scan", { full: true })}>Search this PC</button><button class="big ghost" data-f onClick={() => { screen.value = { name: "store" }; }}>Open the store</button></Empty>;
}

/** Two buttons narrow and order the list; the chips beside them are the quick ways in. */
export function Games() {
  const [sheet, setSheet] = useState<"" | "filter" | "sort" | "pick">(""), v = viewOf("games"), sel = useSelect(), f = v.filter;
  const items = useMemo(() => listed("games"), [shown.value, library.value, v]), all = shown.value.filter((e) => e.kind === "game" || e.kind === "port");
  usePad((b) => { if (b !== "view") return false; sfx.select(); setSheet("filter"); return true; }, []);
  if (!all.length) return <NothingYet />;
  const sources = [...new Set(all.map((e) => (e.kind === "port" ? "port" : e.source === "startmenu" ? "pc" : e.source)))], only = f.pick.source?.length === 1 && busy(f) === 1 ? f.pick.source[0] : null, away = all.some((e) => !e.installed), preset = settings.value.presets.find((p) => JSON.stringify(p.filter) === JSON.stringify(f) && busy(f) > 0), one = busy(f) === 1;
  const go = (filter: Filter) => setView("games", { ...v, filter });
  const chip = (k: string, t: string, on: boolean, act: () => void) => <button key={k} class={`chip ${on ? "on" : ""}`} data-f onClick={act}>{t}</button>;
  return <><Title text="Games" note={items.length.toLocaleString()} />{sel.bar ?? <div class="chips" data-row><button class={`chip tool ${busy(f) ? "on" : ""}`} data-f aria-label="Filter" onClick={() => setSheet("filter")}><Glyph b="view" />{busy(f) ? `Filter (${busy(f)})` : "Filter"}</button><button class="chip tool" data-f onClick={() => setSheet("sort")}>Sorted by {sortedBy(v).toLowerCase()}</button><button class="chip tool" data-f onClick={() => setSheet("pick")}>Pick for me</button>
      {chip("all", "All", busy(f) === 0, () => go({ pick: {} }))}{away && chip("here", "Installed", one && f.own === "here", () => go({ pick: {}, own: "here" }))}{all.some((e) => e.fav) && chip("fav", "Favorites", one && !!f.fav, () => go({ pick: {}, fav: true }))}{settings.value.presets.map((p) => chip("p" + p.name, p.name, preset === p, () => setView("games", { filter: p.filter, sort: p.sort, flip: p.flip })))}{sources.length > 1 && sources.map((k) => chip(k, label("source", k), only === k, () => go({ pick: { source: [k] } })))}</div>}
    {items.length ? <Grid items={items} onOptions={openOptions} marked={sel.on ?? undefined} onPlay={sel.on ? sel.flip : undefined} /> : <Empty title="No games match" body="Take something out of the filter to see more."><button class="big" data-f data-auto onClick={() => go({ pick: {} })}>Clear the filter</button></Empty>}
    {sheet === "filter" && <FilterSheet k="games" onClose={() => setSheet("")} onSelect={sel.start} />}{sheet === "sort" && <SortSheet k="games" onClose={() => setSheet("")} />}{sheet === "pick" && <PickOne items={items} onClose={() => setSheet("")} />}{sel.sheet}</>;
}
export const Title = ({ text, note }: { text: string; note?: string }) => <header class="title"><h1>{text}</h1>{note && <span>{note}</span>}</header>;

export const lookingAt = signal<string | null>(null);
/** The console itself, what you have for it, and a few of its boxes. Older machines than a PC deserve a stand of their own. */
function Showcase({ id }: { id: string }) {
  const s = sysById.value.get(id)!, all = shown.value.filter((e) => e.kind === "rom" && e.system === id), boxes = useMemo(() => [...all].sort((a, b) => Number(!!b.cover) - Number(!!a.cover) || Number(b.fav) - Number(a.fav) || (b.last ?? "").localeCompare(a.last ?? "") || b.played - a.played).slice(0, 5), [id, all.filter((e) => e.cover).length]);
  const time = playedFor(all.reduce((n, e) => n + e.played, 0)), last = all.filter((e) => e.last).sort((a, b) => b.last!.localeCompare(a.last!))[0]; useEffect(() => { const t = setTimeout(() => boxes.forEach((e) => { if (!e.cover) want(e); }), 250); return () => clearTimeout(t); }, [id]);
  return <section class="showcase" style={{ "--tint": s.color }}><span class="floor" /><PlatformIcon id={id} class="stood" /><div class="plaque"><p>{s.maker} {s.year}</p><h1 translate={false} data-long={s.name.length > 18 ? "" : undefined}>{s.name}</h1><p class="lead">{all.length.toLocaleString()} {all.length === 1 ? "game" : "games"}{time && <>, {time}</>}</p>{last && <p class="lead">{ago(last.last)}: <span translate={false}>{last.name}</span></p>}</div>
    <div class="fan">{boxes.filter((e) => e.cover).map((e, i, l) => <img key={e.id} src={art(e.cover)} alt="" style={{ "--i": i - (l.length - 1) / 2, animationDelay: i * 0.05 + "s" }} />)}</div></section>;
}
export function Systems() {
  const list = systemCounts();
  if (!list.length) return scan.value.running ? <NothingYet /> : <Empty title="No ROMs found yet" body="Put them in a folder named after the system, like Games\ROMs\snes, and search again. Nearly every folder layout works, including EmuDeck and RetroArch."><button class="big" data-f data-auto onClick={() => call("scan", { full: true })}>Search this PC</button></Empty>;
  const makers = [...new Set(list.map((s) => sysById.value.get(s.id)!.maker))].sort((a, b) => list.filter((s) => sysById.value.get(s.id)!.maker === b).length - list.filter((s) => sysById.value.get(s.id)!.maker === a).length);
  const at = list.find((s) => s.id === lookingAt.value)?.id ?? list[0].id;
  return <div class="museum"><Showcase key={at} id={at} /><div class="halls" data-scroll="y">{makers.map((m) => <section class="row" key={m} data-block><h2>{m}</h2><div class="track" data-row data-scroll="x">{list.filter((s) => sysById.value.get(s.id)!.maker === m).sort((a, b) => sysById.value.get(a.id)!.year - sysById.value.get(b.id)!.year).map((s) => <SysTile key={s.id} {...s} />)}<span class="end" /></div></section>)}</div></div>;
}
/** The shape most of a system's boxes have. */
const WIDE = new Set(["nintendo_64", "nintendo_super_nes"]), SQUARE = new Set(["sony_playstation", "nintendo_gameboy", "nintendo_gameboycolor", "nintendo_gameboyadvance", "sega_dreamcast", "nintendo_ds", "nintendo_3ds", "nintendo_virtualboy", "snk_neogeopocket", "snk_neogeopocket_color", "nec_turbografx_16", "nec_turbografx_cd", "snk_neogeo_cd"]);
export function System({ id }: { id: string }) {
  const s = sysById.value.get(id)!, k = "sys:" + id, v = viewOf(k), sel = useSelect(); const [emus, setEmus] = useState<Copy[] | null>(null), [q, setQ] = useState(""), [sheet, setSheet] = useState<"" | "filter" | "sort" | "pick">("");
  useEffect(() => { call("system.emulators", { system: id }).then(setEmus).catch(fail); }, [id, shown.value]);
  usePad((b) => { if (b !== "view") return false; sfx.select(); setSheet("filter"); return true; }, []);
  const pool = useMemo(() => shown.value.filter((e) => e.kind === "rom" && e.system === id), [shown.value, id]);
  const items = useMemo(() => arrange(pool.filter((e) => matches(e, { ...v.filter, text: q })), v, settings.value.statuses), [pool, v, q]);
  const chosen = settings.value.systemEmulator[id] ?? emus?.[0]?.key;
  return <><header class="title system" style={{ "--tint": s.color }}><PlatformIcon id={id} /><h1>{s.name}</h1><span>{items.length.toLocaleString()}</span></header>
    {sel.bar ?? <div class="chips" data-row><button class={`chip tool ${busy(v.filter) ? "on" : ""}`} data-f aria-label="Filter" onClick={() => setSheet("filter")}><Glyph b="view" />{busy(v.filter) ? `Filter (${busy(v.filter)})` : "Filter"}</button><button class="chip tool" data-f onClick={() => setSheet("sort")}>Sorted by {sortedBy(v).toLowerCase()}</button><button class="chip tool" data-f onClick={() => setSheet("pick")}>Pick for me</button>{emus && (emus.length ? <EmuChip emus={emus} chosen={chosen} set={(k) => { setSettings({ systemEmulator: { ...settings.value.systemEmulator, [id]: k } }); }} /> : <button class="chip warn" data-f onClick={() => { screen.value = { name: "store" }; }}>No emulator installed. Get one from the store</button>)}<Field value={q} set={setQ} placeholder={`Find in ${s.short}`} /></div>}
    <Grid items={items} onOptions={openOptions} marked={sel.on ?? undefined} onPlay={sel.on ? sel.flip : undefined} kind={WIDE.has(id) ? "wide" : SQUARE.has(id) ? "square" : "poster"} />
    {sheet === "filter" && <FilterSheet k={k} base={pool} onClose={() => setSheet("")} onSelect={sel.start} />}{sheet === "sort" && <SortSheet k={k} onClose={() => setSheet("")} />}{sheet === "pick" && <PickOne items={items} onClose={() => setSheet("")} />}{sel.sheet}</>;
}
function EmuChip({ emus, chosen, set }: { emus: Copy[]; chosen?: string; set: (k: string) => void }) {
  const [open, setOpen] = useState(false); const now = emus.find((e) => e.key === chosen) ?? emus[0];
  return <><button class="chip" data-f onClick={() => setOpen(true)}>Plays with {now.name}</button>{open && <Copies title="Play these games with" list={emus} chosen={now.key} onClose={() => setOpen(false)} set={(k) => { set(k!); setOpen(false); }} />}</>;
}

/** Streaming sites open in Universal's own browser, where the controller works. The player picks which ones to see. */
function Sites() {
  const [pick, setPick] = useState(false), have = settings.value.sites, flip = (id: string) => setSettings({ sites: have.includes(id) ? have.filter((x) => x !== id) : [...have, id] });
  return <section class="shelf"><h2>Watch and listen</h2><div class="tiles small">{SITES.filter(([id]) => have.includes(id)).map(([id, name, url, color]) => <button key={id} class="card tile site" data-f onFocus={() => { hero.value = null; }} onClick={() => { asleep.value = true; call("browser", { url }).catch(fail); }}><span class="art"><Case kind="Watch" tint={color}><strong translate={false}>{name}</strong></Case></span><span class="name" translate={false}>{name}</span></button>)}<button class="card tile" data-f onClick={() => setPick(true)}><span class="art"><Case kind="Watch"><span class="initial glyphface">{"\uE710"}</span></Case></span><span class="name">Add or remove</span></button></div>
    {pick && <Sheet label="Watch and listen" side onClose={() => setPick(false)} hints={[["a", "On or off"], ["b", "Done"]]}><h1>Watch and listen</h1><p class="lead">These open in Universal's browser. You sign in there once.</p>{SITES.map(([id, name]) => <Item key={id} title={<span translate={false}>{name}</span>} value={have.includes(id) ? "✓" : undefined} onClick={() => flip(id)} />)}</Sheet>}</section>;
}
export function Apps() {
  const [tools, setTools] = useState(false); const of = (k: Kind) => shown.value.filter((e) => e.kind === k).sort(byName);
  const Shelf = ({ t, l }: { t: string; l: Entry[] }) => l.length ? <section class="shelf"><h2>{t}</h2><div class="tiles small">{l.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</div></section> : null;
  const extra = of("tool");
  return <><Title text="Apps" /><section class="shelf"><h2>Built in</h2><div class="tiles small"><Builtins /></div></section><Sites /><Shelf t="Launchers and stores" l={of("launcher")} /><Shelf t="Apps" l={of("app")} /><Shelf t="Emulators" l={of("emulator").filter((e) => e.source !== "github")} />{extra.length > 0 && (tools ? <Shelf t="Everything else" l={extra} /> : <button class="big ghost" data-f onClick={() => setTools(true)}>Show {extra.length} other programs found on this PC</button>)}</>;
}

const when = (at: string) => new Date(at).toLocaleString(undefined, { weekday: "short", hour: "numeric", minute: "2-digit", month: "short", day: "numeric" });
interface GameInfo { hwnd?: string; can: string[]; states: { slot: number; at: string; shot?: string }[] }

// ---------- options for one entry ----------
export interface Copy { key: string; name: string; folder: string; managed: boolean }
interface Details extends PerGame { path: string; dir?: string; emulators?: Copy[]; chosen?: string; uses?: string; command?: string; canResume: boolean; canPads: boolean; steam: boolean; github?: string }
const tri = (v?: boolean | null) => (v === undefined || v === null ? "" : v ? "on" : "off");
/** Follows the setting for all games, or overrides it for this one. */
const Tri = ({ title, note, value, all, set }: { title: string; note?: string; value?: boolean | null; all: boolean; set: (v: boolean | null) => void }) => <Pick title={title} note={note} value={tri(value)} options={[["", `Same as other games (${all ? "on" : "off"})`], ["on", "On"], ["off", "Off"]]} set={(v) => set(v === "" ? null : v === "on")} />;

/** Lists copies with their folder, because two installs of one emulator look the same otherwise. */
export function Copies({ title, lead, list, chosen, none, set, onClose }: { title: string; lead?: string; list: Copy[]; chosen?: string | null; none?: string; set: (k: string | null) => void; onClose: () => void }) {
  const twice = (c: Copy) => list.some((o) => o !== c && o.name === c.name);
  return <Sheet label={title} onClose={onClose}><h1>{title}</h1>{lead && <p class="lead">{lead}</p>}{none && <Item title={none} auto={!chosen} value={!chosen ? "✓" : undefined} onClick={() => set(null)} />}{list.map((c) => <Item key={c.key} title={c.name} note={twice(c) || !c.managed ? c.folder : undefined} auto={c.key === chosen} value={c.key === chosen ? "✓" : undefined} onClick={() => set(c.key)} />)}</Sheet>;
}
export function ChooseEmulator() {
  const c = chooseEmulator.value, [list, setList] = useState<Copy[] | null>(null); const close = () => { chooseEmulator.value = null; setList(null); };
  useEffect(() => { if (c) call<Copy[]>("system.emulators", { system: c.system }).then(setList).catch(fail); }, [c]);
  if (!c || !list) return null;
  return <Copies title="Which emulator?" lead={`Found ${list.length} for ${sysById.value.get(c.system)!.name}. Your pick is used for all its games. You can change one game in its options.`} list={list} onClose={close} set={async (k) => { close(); await setSettings({ systemEmulator: { ...settings.value.systemEmulator, [c.system]: k! } }); launch(c.entry); }} />;
}

type Sub = "" | "states" | "args" | "uninstall" | "emulator" | "settings" | "advanced" | "more" | "edit" | "art" | "lists" | "gone";
/** The short menu for one game. Six things you'd reach for, and the rest behind Game settings and More. */
export function Options({ e: seed }: { e: Entry }) {
  const e = byId.value.get(seed.id) ?? seed; const close = () => { options.value = null; }; const [d, setD] = useState<Details | null>(null); const [sub, setSub] = useState<Sub>(""); const [game, setGame] = useState<GameInfo | null>(null); const [text, setText] = useState("");
  const load = () => call<Details>("entry.details", { id: e.id }).then(setD).catch(fail);
  useEffect(() => { load(); }, [e.id]);
  useEffect(() => { if (playable(e)) call<GameInfo>("game.menu", { id: e.id }).then(setGame).catch(() => {}); }, [e.id]);
  const change = (p: Partial<PerGame>) => setEntry(e.id, p).then(load);
  const gone = () => { close(); if (page.value === e.id) page.value = null; };
  if (sub === "states") return <Sheet key="states" label="Saved moments" side onClose={() => setSub("")}><h1>Saved moments</h1>{game!.states.map((s, i) => <button class="moment" key={s.slot} data-f data-auto={i === 0 ? "" : undefined} onClick={() => { close(); launch(e, -1, s.slot); }}>{s.shot && <img src={art(s.shot)} alt="" />}<span><b>{s.slot < 0 ? "Where you left off" : "Your save"}</b><small>{when(s.at)}</small></span></button>)}</Sheet>;
  if (sub === "args") { const save = () => { change({ args: text }); setSub("advanced"); }; return <Sheet key="edit" label="Edit" onClose={() => setSub("advanced")}><h1>Launch options</h1><p class="lead">Added to the end when it starts.{d?.command && <> To replace the whole line instead, include {"{ImagePath}"}. Right now it is <code>{d.command}</code></>}</p><Field auto value={text} set={setText} placeholder="For example -windowed" onEnter={save} /><Item title="Save" onClick={save} />{d?.args && <Item title="Clear" onClick={() => { change({ args: "" }); setSub("advanced"); }} />}</Sheet>; }
  if (sub === "uninstall" && e.recomp) return <Gone id={e.recomp} name={e.name} theirs={false} onClose={() => { setSub("more"); }} />;
  if (sub === "uninstall") return d?.github ? <Ask title={`Uninstall ${e.name}?`} body="Its folder goes to the Recycle Bin, including any saves kept inside it." yes="Uninstall" danger onClose={() => setSub("more")} onYes={() => { gone(); call("store.uninstall", { repo: d!.github }).then(() => toast(`${e.name} was moved to the Recycle Bin`)).catch(fail); }} />
    : <Ask title={`Uninstall ${e.name}?`} body="Its own uninstaller or store opens and asks you to confirm. Your play time and notes stay here." yes="Uninstall" danger onClose={() => setSub("more")} onYes={() => { gone(); call("entry.uninstall", { id: e.id }).catch(fail); }} />;
  if (sub === "gone") return <Ask title={`Remove ${e.name}?`} body="It leaves your library and scans won't bring it back. Nothing is deleted from the disk. Undo it in Settings, under Library." yes="Remove" danger onClose={() => setSub("more")} onYes={() => { gone(); call("entry.banish", { ids: [e.id] }).then(() => toast(`Removed ${e.name}`)).catch(fail); }} />;
  if (sub === "emulator") return <Copies key="emulator" title="Play this game with" list={d!.emulators!} chosen={d!.chosen} none={`Same as other ${sysById.value.get(e.system!)?.short ?? ""} games`} onClose={() => setSub("settings")} set={(k) => { change({ emulator: k }); setSub("settings"); }} />;
  if (sub === "edit") return <Edit e={e} onClose={() => setSub("more")} />;
  if (sub === "art") return <Artwork e={e} onClose={() => setSub("more")} />;
  if (sub === "lists") return <Lists e={e} onClose={() => setSub("more")} />;
  if (sub === "advanced") return <Advanced e={e} args={d?.args} onArgs={() => { setText(d?.args ?? ""); setSub("args"); }} onClose={() => setSub("settings")} />;
  if (sub === "more") return <More e={e} path={d?.path && /^[a-z]:/i.test(d.path) ? d.path : d?.dir} github={d?.github} onExit={close} onClose={() => setSub("")} onSub={setSub} onFiles={() => { close(); page.value = null; jumpTo.value = d!.path && /^[a-z]:/i.test(d!.path) ? d!.path.replace(/\\[^\\]+$/, "") : d!.dir!; screen.value = { name: "files" }; }} />;
  if (sub === "settings") return <Sheet key="settings" label="Game settings" side onClose={() => setSub("")}><h1>Settings for {e.name}</h1>
    {d?.emulators && d.emulators.length > 0 && <Item auto title="Emulator" value={d.uses} note={d.chosen ? "Only for this game" : undefined} onClick={() => setSub("emulator")} />}
    {e.versions && <Pick title="Version" value={String(Math.max(0, d?.version ?? 0))} options={e.versions.map((v, i) => [String(i), v] as [string, string])} set={(v) => change({ version: Number(v) })} />}
    <Pick title="Controller does" value={e.input} options={[["auto", "Automatic"], ["pad", "Play the game directly"], ["mouse", "Move a pointer"]]} set={(input) => setEntry(e.id, { input })} />
    {d?.canPads && <Tri title="Set controllers up" note="Matches players to controllers when it starts" value={d.setUpPads} all={settings.value.setUpPads} set={(setUpPads) => change({ setUpPads })} />}
    {d?.steam && playable(e) && <Tri title="Steam Input" value={d.steamInput} all={settings.value.steamBridge} set={(steamInput) => change({ steamInput })} />}
    {e.source === "steam" && playable(e) && <Item title="Button layout" note="Opens Steam's controller settings for this game" onClick={() => { close(); call("steam.layout", { id: e.id }).catch(fail); }} />}
    {d?.canResume && <Tri title="Pick up where you left off" value={d.resume} all={settings.value.resumeGames} set={(resume) => change({ resume })} />}
    {playable(e) && <Toggle title="Stretch to full screen" note="Turn off if the game looks wrong or won't start" on={e.borderless ?? settings.value.borderlessGames} set={(v) => setEntry(e.id, { borderless: v })} />}
    <Item title="Advanced" note="Launch options, other ways to start, scripts" onClick={() => setSub("advanced")} />
  </Sheet>;
  return <Sheet key="main" label={e.name} side onClose={close}>
    <div class="who"><div class="card poster"><span class="art"><Cover e={e} /></span></div><div><p class="eyebrow"><From e={e} /></p><h1 translate={false}>{e.name}</h1><p>{[ago(e.last), playedFor(e.played)].filter(Boolean).map(say).join(", ")}</p></div></div>
    {!e.none && <Item auto title={!e.installed ? "Install" : playable(e) ? "Play" : "Open"} onClick={() => { close(); page.value = null; launch(e); }} />}
    {game?.hwnd && <Item title="Quick menu" note="Press the home button to open it any time" onClick={() => { close(); quick.value = { hwnd: game.hwnd, id: e.id, from: false }; }} />}
    {game && !game.hwnd && game.states.length > 0 && <Item title="Saved moments" value={game.states.length} onClick={() => setSub("states")} />}
    {playable(e) && page.value !== e.id && <Item title="About this game" onClick={() => { close(); page.value = e.id; }} />}
    <Item title={e.fav ? "Remove from favorites" : "Add to favorites"} onClick={() => setEntry(e.id, { fav: !e.fav })} />
    {playable(e) && statusPick(e)}
    <Item title={playable(e) ? "Game settings" : "Settings"} note={playable(e) ? [d?.uses, e.versions && `${e.versions.length} versions`, d?.args && "launch options"].filter(Boolean).join(", ") || undefined : undefined} onClick={() => setSub("settings")} />
    <Item title="More" note={playable(e) ? "Edit, artwork, lists, hide, uninstall" : "Artwork, shelf, hide"} onClick={() => setSub("more")} />
  </Sheet>;
}
export const jumpTo = signal<string | null>(null);

export function Search({ onClose }: { onClose: () => void }) {
  const toResults = () => { const r = document.querySelector<HTMLElement>(".result"); if (r) focus(r); };
  const [q, setQ] = useState(""); const norm = (s: string) => s.normalize("NFD").replace(/[^\p{L}\p{N} ]/gu, "").toLowerCase();
  const hits = useMemo(() => { const w = norm(q).split(" ").filter(Boolean); if (!w.length) return []; return shown.value.map((e) => { const n = norm(e.name); if (!w.every((x) => n.includes(x))) return null; return { e, s: (n.startsWith(w[0]) ? 0 : 10) + (e.kind === "tool" ? 20 : e.kind === "rom" ? 2 : 0) + (e.installed ? 0 : 3) + n.length / 40 }; }).filter((x) => x !== null).sort((a, b) => a.s - b.s).slice(0, 40).map((x) => x.e); }, [q, shown.value]);
  useEffect(() => { call("keyboard", { open: true }).catch(() => {}); const off = on("keyboard", (open: boolean) => { if (!open) toResults(); }); return () => { off(); call("keyboard", { open: false }).catch(() => {}); }; }, []);
  usePad((b) => { if (b === "x") { const e = focusedEntry(); if (e) openOptions(e); return true; } return false; });
  return <Sheet label="Search" onClose={onClose} hints={[["a", "Play"], ["x", "Options"], ["b", "Close"]]}><Field auto value={q} set={setQ} placeholder="Search games, systems and apps" onEnter={toResults} /><div class="results">{hits.map((e) => <button class="result" key={e.id} data-f data-id={e.id} onClick={() => { onClose(); playable(e) ? press(e) : launch(e); }}><span class="thumb"><Cover e={e} /></span><span><b translate={false}>{e.name}</b><small><From e={e} />{!e.installed && ", not installed"}</small></span></button>)}{q && !hits.length && <p class="lead">Nothing called "{q}" here. <Glyph b="b" /> goes back, or try the store.</p>}</div></Sheet>;
}
