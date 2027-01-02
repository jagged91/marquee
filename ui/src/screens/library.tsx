import { say } from "../words";
import { signal } from "@preact/signals";
import type { ComponentChildren } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { focus, using } from "../nav";
import { ago, Ask, Bulbs, Count, Cover, Empty, Field, From, Glyph, Grid, Item, Pick, Sheet, sourceName, Toggle, usePad, Write } from "../components";
import { APP, editionsOf, games, here, installed, onConsole, want, art, asleep, byId, byName, chooseEmulator, fail, launch, library, page, playable, press, quick, scan, screen, setEntry, settingsAt, settings, setSettings, shown, sysById, systems, toast, type Entry, type Kind, type PerGame, type Win } from "../state";
import { ConsoleSheet, GameTuning } from "./consoles";
import { sfx } from "../sfx";
import { Box, Deck, Fi, lastAt, Plate, sized, type Spot } from "../deck";
import { appSpot, AppSquare, glyphSpot, low, story } from "./home";
import { arrange, busy, matches, type Filter } from "../filter";
import { FilterSheet, label, listed, PickOne, setView, sortedBy, SortSheet, useSelect, viewOf } from "./browse";
import { PlatformIcon } from "../icons";
import { flipSite, mediaOf, SITES, siteSpot } from "./media";
import { Care, Gone } from "./recomps";
import { Match } from "./match";
import { searchStore } from "./store";
import { Advanced, Artwork, Edit, Lists, More, statusPick } from "./game";
import { Editions, inOrder, Join } from "./editions";

export const options = signal<Entry | null>(null);
export const openOptions = (e: Entry) => { sfx.select(); options.value = e; };
export const focusedEntry = () => { const id = (document.activeElement as HTMLElement | null)?.dataset?.id; return id ? byId.value.get(id) : undefined; };

export async function showWindow(w: Win) { asleep.value = true; await call("win.show", { hwnd: w.hwnd }).catch(fail); }
export const BUILTIN = [
  { id: "browser", name: "Browser", about: "For the web and anything to watch", glyph: "\uE774", go: () => { asleep.value = true; call("browser", {}).catch(fail); } },
  { id: "files", name: "Files", about: "Folders and drives on this PC", glyph: "\uE8B7", go: () => { screen.value = { name: "files" }; } },
  { id: "stats", name: "Statistics", about: "What you play, and how much", glyph: "\uE9D2", go: () => { screen.value = { name: "stats" }; } },
  { id: "captures", name: "Captures", about: "Pictures and clips from games", glyph: "\uE722", go: () => { screen.value = { name: "captures" }; } },
  { id: "trophies", name: "Achievements", about: "What you've unlocked, and what's close", glyph: "\uE734", go: () => { screen.value = { name: "trophies" }; } },
];
/** A console on a row: its icon, and how many games there are for it. */
export function systemSpot({ id, count }: { id: string; count: number }): Spot {
  const s = sysById.value.get(id)!, n = say(count === 1 ? "{0} game" : "{0} games").replace("{0}", count.toLocaleString());
  const last = () => { const l = shown.value.filter((e) => e.kind === "rom" && e.system === id && e.last).sort((a, b) => b.last!.localeCompare(a.last!))[0]; return l ? low(say(ago(l.last))) : ""; };
  return { id: "sys:" + id, name: s.name, look: () => { lookingAt.value = id; }, act: () => { screen.value = { name: "system", id }; }, face: <Plate name={s.name} color={s.color} own><PlatformIcon id={id} /></Plate>, get meta() { return [n, last()].filter(Boolean).join(", "); } };
}
export function systemCounts() { const m = new Map<string, number>(); const met = new Set<string>(); for (const e of shown.value) if (e.kind === "rom") { const k = e.system + "|" + (e.game ?? e.id); if (met.has(k)) continue; met.add(k); m.set(e.system!, (m.get(e.system!) ?? 0) + 1); } return systems.value.filter((s) => m.has(s.id)).map((s) => ({ id: s.id, count: m.get(s.id)! })); }

export function NothingYet() {
  return scan.value.running ? <Empty title="Looking for your games" body="They'll appear here as they're found. Big or slow drives take a few minutes."><Bulbs /></Empty>
    : <Empty title="No games found yet" body="Summa can search every drive for games, ROMs, emulators and launchers. It only reads; nothing is moved or changed."><div class="pair" data-row><button class="big" data-f data-auto onClick={() => call("scan", { full: true })}>Search this PC</button><button class="big ghost" data-f onClick={() => { screen.value = { name: "store" }; }}>Open the store</button><button class="big ghost" data-f onClick={() => { settingsAt.value = "stores"; screen.value = { name: "settings" }; }}>Install Steam, GOG or another</button></div></Empty>;
}

/** The tabs are the quick ways in. Everything finer is behind Filter. */
export function Games() {
  const [sheet, setSheet] = useState<Finer>(""), v = viewOf("games"), sel = useSelect(), f = v.filter;
  const items = useMemo(() => listed("games"), [here.value, library.value, v]), all = installed(shown.value, f).filter((e) => e.kind === "game" || e.kind === "port");
  usePad((b) => { if (b !== "view") return false; sfx.select(); setSheet("filter"); return true; }, []); useOwned();
  if (!shown.value.some((e) => e.kind === "game" || e.kind === "port")) return <NothingYet />;
  // The stores first, then everything that was found on the drives, then PC versions of console games.
  const after = (k: string) => (k === "port" ? 2 : k === "pc" || k === "github" ? 1 : 0), sources = [...new Set(all.map((e) => (e.kind === "port" ? "port" : e.source === "startmenu" ? "pc" : e.source)))].sort((a, b) => after(a) - after(b)), only = f.pick.source?.length === 1 && busy(f) === 1 ? f.pick.source[0] : null, preset = settings.value.presets.find((p) => JSON.stringify(p.filter) === JSON.stringify(f) && busy(f) > 0), one = busy(f) === 1;
  const go = (filter: Filter) => setView("games", { ...v, filter });
  const tab = (k: string, t: string, on: boolean, act: () => void) => <button key={k} class={on ? "on" : ""} data-f onClick={act}>{t}</button>;
  return <>{sel.bar ?? <div class="tabs"><div data-row data-scroll="x">
      {tab("all", "All", busy(f) === 0, () => go({ pick: {} }))}{all.some((e) => e.fav) && tab("fav", "Favorites", one && !!f.fav, () => go({ pick: {}, fav: true }))}{settings.value.presets.map((p) => tab("p" + p.name, p.name, preset === p, () => setView("games", { filter: p.filter, sort: p.sort, flip: p.flip })))}{sources.length > 1 && sources.map((k) => tab(k, label("source", k), only === k, () => go({ pick: { source: [k] } })))}</div><Keys n={busy(f)} open={() => setSheet("filter")} owned /></div>}
    {items.length ? <Grid items={items} onOptions={openOptions} marked={sel.on ?? undefined} onPlay={sel.on ? sel.flip : undefined} /> : <NoMatch k="games" />}
    <Finer k="games" sheet={sheet} set={setSheet} items={items} onSelect={sel.start} />{sel.sheet}</>;
}
/** Nothing fits. Often that's only because none of them are installed. */
function NoMatch({ k, base }: { k: string; base?: Entry[] }) {
  const v = viewOf(k), away = settings.value.installedOnly && !v.filter.own && (base ?? games.value).some((e) => !e.installed && playable(e) && matches(e, v.filter));
  return away ? <Empty title="None of these are installed" body="You own some that fit. Turn on games that aren't installed to see them."><button class="big" data-f data-auto onClick={flipOwned}>Show games that aren't installed</button></Empty>
    : <Empty title="No games match" body="Take something out of the filter to see more."><button class="big" data-f data-auto onClick={() => setView(k, { ...v, filter: { pick: {} } })}>Clear the filter</button></Empty>;
}
/** Installed only is a switch of its own. It stays the way it is whichever tab or filter is on. */
const flipOwned = () => { sfx.select(); setSettings({ installedOnly: !settings.value.installedOnly }); };
const useOwned = (on = true) => usePad((b) => { if (b !== "l3" || !on || !settings.value.showUninstalled) return false; flipOwned(); return true; }, []);
type Finer = "" | "filter" | "sort" | "pick" | "find" | "console";
const Keys = ({ n, open, owned }: { n: number; open: () => void; owned?: boolean }) => <span class="keys-r">{owned && settings.value.showUninstalled && <button tabIndex={-1} role="switch" aria-checked={settings.value.installedOnly} onClick={flipOwned}><Glyph b="l3" />Installed only<i class={`switch slim ${settings.value.installedOnly ? "on" : ""}`} /></button>}<button tabIndex={-1} onClick={open}><Glyph b="view" />{n ? `Filter (${n})` : "Filter"}</button><span><Glyph b="rt" />Jump</span></span>;
/** Filter, sort and pick, the same for every list of games. */
function Finer({ k, base, sheet, set, items, onSelect, children }: { k: string; base?: Entry[]; sheet: Finer; set: (s: Finer) => void; items: Entry[]; onSelect: () => void; children?: ComponentChildren }) {
  return <>{sheet === "filter" && <FilterSheet k={k} base={base} onClose={() => set("")} onSelect={onSelect}><Item title="Sort" value={sortedBy(viewOf(k))} onClick={() => set("sort")} /><Item title="Pick for me" note="One game from this list, by chance" onClick={() => set("pick")} />{children}</FilterSheet>}{sheet === "sort" && <SortSheet k={k} onClose={() => set("filter")} />}{sheet === "pick" && <PickOne items={items} onClose={() => set("")} />}</>;
}
export const Title = ({ text, note }: { text: string; note?: string }) => <header class="title"><h1>{text}</h1>{note && <span>{note}</span>}</header>;

export const lookingAt = signal<string | null>(null);
/** A few boxes of the console you're on, dealt out at the top. */
function Fan({ id }: { id: string }) {
  const all = shown.value.filter((e) => e.kind === "rom" && e.system === id), boxes = useMemo(() => [...all].sort((a, b) => Number(!!b.cover) - Number(!!a.cover) || Number(b.fav) - Number(a.fav) || (b.last ?? "").localeCompare(a.last ?? "") || b.played - a.played).slice(0, 3), [id, all.filter((e) => e.cover).length]);
  useEffect(() => { const t = setTimeout(() => boxes.forEach((e) => { if (!e.cover) want(e); }), 250); return () => clearTimeout(t); }, [id]);
  return <div class="fan" key={id} aria-hidden="true">{boxes.filter((e) => e.cover).map((e, i, l) => <img key={e.id} src={art(e.cover)} alt="" style={{ "--i": i - (l.length - 1) / 2, animationDelay: i * 0.05 + "s" }} />)}</div>;
}
export function Systems() {
  const list = systemCounts(), sys = (id: string) => sysById.value.get(id)!;
  if (!list.length) return scan.value.running ? <NothingYet /> : <Empty title="No ROMs found yet" body="Put them in a folder named after the system, like Games\ROMs\snes, and search again. Nearly every folder layout works, including EmuDeck and RetroArch."><button class="big" data-f data-auto onClick={() => call("scan", { full: true })}>Search this PC</button></Empty>;
  const makers = [...new Set(list.map((s) => sys(s.id).maker))].sort((a, b) => list.filter((s) => sys(s.id).maker === b).length - list.filter((s) => sys(s.id).maker === a).length), at = list.find((s) => s.id === lookingAt.value)?.id ?? list[0].id;
  if (lookingAt.value) lastAt.set("systems", "sys:" + lookingAt.value);
  return <><Fan id={at} /><Deck keep="systems" shelves={makers.map((m) => ({ title: m, spots: list.filter((s) => sys(s.id).maker === m).sort((a, b) => sys(a.id).year - sys(b.id).year).map(systemSpot) }))} /></>;
}
/** The shape most of a system's boxes have. */
const WIDE = new Set(["nintendo_64", "nintendo_super_nes"]), SQUARE = new Set(["sony_playstation", "nintendo_gameboy", "nintendo_gameboycolor", "nintendo_gameboyadvance", "sega_dreamcast", "nintendo_ds", "nintendo_3ds", "nintendo_virtualboy", "snk_neogeopocket", "snk_neogeopocket_color", "nec_turbografx_16", "nec_turbografx_cd", "snk_neogeo_cd"]);
export function System({ id }: { id: string }) {
  const s = sysById.value.get(id)!, k = "sys:" + id, v = viewOf(k), sel = useSelect(); const [emus, setEmus] = useState<Copy[] | null>(null), [q, setQ] = useState(""), [sheet, setSheet] = useState<Finer>("");
  useEffect(() => { call("system.emulators", { system: id }).then(setEmus).catch(fail); }, [id, shown.value]);
  usePad((b) => { if (b !== "view") return false; sfx.select(); setSheet("filter"); return true; }, []);
  const every = useMemo(() => onConsole(id), [shown.value, id]), pool = installed(every, v.filter), away = every.some((e) => !e.installed); useOwned(away);
  const items = useMemo(() => arrange(pool.filter((e) => matches(e, { ...v.filter, text: q })), v, settings.value.statuses), [every, settings.value.installedOnly, v, q]);
  const chosen = settings.value.systemEmulator[id] ?? emus?.[0]?.key;
  const with_ = emus?.find((e) => e.key === chosen) ?? emus?.[0];
  return <><header class="title system"><PlatformIcon id={id} /><div><h1 translate={false}>{s.name}</h1>{sel.bar ? null : <p>{say(items.length === 1 ? "{0} game" : "{0} games").replace("{0}", items.length.toLocaleString())}{with_ && ", " + say("played with {0}").replace("{0}", with_.name)}{q && `, "${q}"`}</p>}</div>{emus && !emus.length && <button class="go" data-f onClick={() => { screen.value = { name: "store" }; }}>No emulator installed. Get one from the store</button>}<div class="tabs"><Keys n={busy(v.filter)} open={() => setSheet("filter")} owned={away} /></div></header>{sel.bar}
    {items.length ? <Grid items={items} onOptions={openOptions} marked={sel.on ?? undefined} onPlay={sel.on ? sel.flip : undefined} kind={WIDE.has(id) ? "wide" : SQUARE.has(id) ? "square" : "poster"} /> : q ? <Empty title="No games match" body="Take something out of the filter to see more."><button class="big" data-f data-auto onClick={() => { setQ(""); setView(k, { ...v, filter: { pick: {} } }); }}>Clear the filter</button></Empty> : <NoMatch k={k} base={every} />}
    <Finer k={k} base={every} sheet={sheet} set={setSheet} items={items} onSelect={sel.start}><Item title="Find by name" value={q || undefined} onClick={() => setSheet("find")} />{emus && emus.length > 0 && <EmuItem emus={emus} chosen={chosen} set={(k) => { setSettings({ systemEmulator: { ...settings.value.systemEmulator, [id]: k } }); }} />}<Item title="Console settings" note="Picture, speed and what this console can do" onClick={() => setSheet("console")} /></Finer>{sheet === "console" && <ConsoleSheet id={id} onClose={() => setSheet("filter")} />}{sheet === "find" && <Write title={`Find in ${s.short}`} value={q} placeholder="Part of a name" onSave={setQ} onClose={() => setSheet("")} />}{sel.sheet}</>;
}
export function EmuItem({ emus, chosen, set }: { emus: Copy[]; chosen?: string; set: (k: string) => void }) {
  const [open, setOpen] = useState(false); const now = emus.find((e) => e.key === chosen) ?? emus[0];
  return <><Item title="Plays with" value={now.name} onClick={() => setOpen(true)} />{open && <Copies title="Play these games with" list={emus} chosen={now.key} onClose={() => setOpen(false)} set={(k) => { set(k!); setOpen(false); }} />}</>;
}

/** Everything that isn't a game. Streaming sites open in Summa's own browser, where the controller works. */
export function Apps() {
  const [pick, setPick] = useState(false), [tools, setTools] = useState(false), have = settings.value.sites, cloud = SITES.filter((s) => s[4] === "cloud");
  const of = (k: Kind) => shown.value.filter((e) => e.kind === k && !mediaOf(e)).sort(byName), extra = of("tool");
  return <><Deck keep="apps" onOptions={openOptions} shelves={[
    { title: "Built in", spots: BUILTIN.map((b) => glyphSpot(b.id, b.name, b.glyph, b.about, b.go)) },
    { title: "Launchers and stores", spots: of("launcher").map(appSpot) }, { title: "Apps", spots: of("app").map(appSpot) }, { title: "Emulators", spots: of("emulator").filter((e) => e.source !== "github").map(appSpot) },
    { title: "Cloud gaming", spots: [...cloud.filter(([id]) => have.includes(id)).map(siteSpot), glyphSpot("add-site", "Add a service", "\uE710", "Xbox Cloud Gaming, GeForce NOW and Luna", () => setPick(true))] },
    { title: "Everything else", spots: !extra.length ? [] : tools ? extra.map(appSpot) : [glyphSpot("tools", "Show them", "\uE712", `${extra.length.toLocaleString()} other programs found on this PC`, () => setTools(true))] },
  ]} />{pick && <Sheet label="Cloud gaming" side onClose={() => setPick(false)} hints={[["a", "On or off"], ["b", "Done"]]}><h1>Cloud gaming</h1><p class="lead">These open in Summa's browser. Sign in once and it remembers you.</p>{cloud.map(([id, name]) => <Toggle key={id} title={name} on={have.includes(id)} set={() => flipSite(id)} />)}</Sheet>}</>;
}

const when = (at: string) => new Date(at).toLocaleString(undefined, { weekday: "short", hour: "numeric", minute: "2-digit", month: "short", day: "numeric" });
interface GameInfo { hwnd?: string; can: string[]; states: { slot: number; at: string; shot?: string }[] }

// ---------- options for one entry ----------
export interface Copy { key: string; name: string; folder: string; managed: boolean }
interface Details extends PerGame { path: string; dir?: string; emulators?: Copy[]; chosen?: string; uses?: string; command?: string; canResume: boolean; canTune: boolean; canPads: boolean; steam: boolean; github?: string; direct?: boolean }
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

type Sub = "" | "editions" | "join" | "states" | "args" | "uninstall" | "emulator" | "settings" | "advanced" | "more" | "edit" | "art" | "lists" | "gone" | "retro" | "recomp" | "match";
/** The short menu for one game. Six things you'd reach for, and the rest behind Game settings and More. */
export function Options({ e: seed, at = "", onClose }: { e: Entry; at?: Sub; onClose?: () => void }) {
  const [id, setId] = useState(seed.id), e = byId.value.get(id) ?? seed, eds = inOrder(editionsOf(e)), several = eds.length > 1, which = several ? sourceName(e) : undefined; const close = onClose ?? (() => { options.value = null; }); const [d, setD] = useState<Details | null>(null); const [sub, setSub] = useState<Sub>(at); const [changed, setChanged] = useState(false); const [game, setGame] = useState<GameInfo | null>(null); const [text, setText] = useState("");
  const load = () => call<Details>("entry.details", { id: e.id }).then(setD).catch(fail);
  useEffect(() => { load(); }, [e.id]);
  useEffect(() => { if (playable(e)) call<GameInfo>("game.menu", { id: e.id }).then(setGame).catch(() => {}); }, [e.id]);
  useEffect(() => { setD(null); setGame(null); setChanged(false); }, [e.id]);
  const change = (p: Partial<PerGame>) => setEntry(e.id, p).then(load);
  const gone = () => { close(); if (page.value && (several ? eds.some((x) => x.id === page.value) : page.value === e.id)) page.value = null; };
  if (sub === "editions") return <Editions e={e} eds={eds} onPick={(x) => { setId(x.id); setSub(""); }} onSplit={() => { call("entry.split", { id: e.id }).then(() => toast("It has its own place in the library now")).catch(fail); setSub(""); }} onJoin={() => setSub("join")} onClose={() => setSub("")} />;
  if (sub === "join") return <Join e={e} onClose={() => setSub(several ? "editions" : "more")} onDone={() => setSub("editions")} />;
  if (sub === "states") return <Sheet key="states" label="Save states" side onClose={() => setSub("")}><h1>Save states</h1>{game!.states.map((s, i) => <button class="moment" key={s.slot} data-f data-auto={i === 0 ? "" : undefined} onClick={() => { close(); launch(e, -1, s.slot); }}>{s.shot && <img src={art(s.shot)} alt="" />}<span><b>{s.slot < 0 ? "Where you left off" : "Your save"}</b><small>{when(s.at)}</small></span></button>)}</Sheet>;
  if (sub === "args") { const save = () => { change({ args: text }); setSub("advanced"); }; return <Sheet key="edit" label="Edit" onClose={() => setSub("advanced")}><h1>Launch options</h1><p class="lead">Added to the end when it starts.{d?.command && <> To replace the whole line instead, include {"{ImagePath}"}. Right now it is <code>{d.command}</code></>}</p><Field auto value={text} set={setText} placeholder="For example -windowed" onEnter={save} /><Item title="Save" onClick={save} />{d?.args && <Item title="Clear" onClick={() => { change({ args: "" }); setSub("advanced"); }} />}</Sheet>; }
  if (sub === "uninstall" && e.recomp) return <Gone id={e.recomp} name={e.name} theirs={false} onClose={() => { setSub("more"); }} />;
  if (sub === "uninstall") return d?.github || d?.direct ? <Ask title={`Uninstall ${e.name}?`} body="Its folder goes to the Recycle Bin, including any saves kept inside it." yes="Uninstall" danger onClose={() => setSub("more")} onYes={() => { gone(); (d!.direct ? call("entry.uninstall", { id: e.id }) : call("store.uninstall", { repo: d!.github })).then(() => toast(`${e.name} was moved to the Recycle Bin`)).catch(fail); }} />
    : <Ask title={`Uninstall ${e.name}?`} body="Its own uninstaller or store opens and asks you to confirm. Your play time and notes stay here." yes="Uninstall" danger onClose={() => setSub("more")} onYes={() => { gone(); call("entry.uninstall", { id: e.id }).catch(fail); }} />;
  if (sub === "gone") return <Ask title={`Remove ${e.name}?`} more={several ? say("Only this edition: {0}").replace("{0}", say(which!)) : undefined} body="It leaves your library and scans won't bring it back. Nothing is deleted from the disk. Undo it in Settings, under Library." yes="Remove" danger onClose={() => setSub("more")} onYes={() => { gone(); call("entry.banish", { ids: [e.id] }).then(() => toast(`Removed ${e.name}`)).catch(fail); }} />;
  if (sub === "recomp") return <Care id={e.recomp} e={e} game={e.tile} onClose={() => setSub("")} onExit={close} />;
  if (sub === "emulator") return <Copies key="emulator" title="Play this game with" list={d!.emulators!} chosen={d!.chosen} none={`Same as other ${sysById.value.get(e.system!)?.short ?? ""} games`} onClose={() => setSub("settings")} set={(k) => { change({ emulator: k }); setSub("settings"); }} />;
  if (sub === "match") return <Match e={e} onClose={() => setSub("more")} onDone={() => { toast("Looking it up"); close(); }} />;
  if (sub === "edit") return <Edit e={e} onClose={() => setSub("more")} />;
  if (sub === "art") return <Artwork e={e} onClose={() => setSub("more")} />;
  if (sub === "lists") return <Lists e={e} onClose={() => setSub("more")} />;
  if (sub === "advanced") return <Advanced e={e} args={d?.args} onArgs={() => { setText(d?.args ?? ""); setSub("args"); }} onClose={() => setSub("settings")} />;
  if (sub === "more") return <More e={e} which={which} path={d?.path && /^[a-z]:/i.test(d.path) ? d.path : d?.dir} github={d?.github} direct={d?.direct} onExit={close} onClose={() => setSub("")} onSub={setSub} onFiles={() => { close(); page.value = null; jumpTo.value = d!.path && /^[a-z]:/i.test(d!.path) ? d!.path.replace(/\\[^\\]+$/, "") : d!.dir!; screen.value = { name: "files" }; }} />;
  if (sub === "retro") return <GameTuning e={e} value={d?.retro ?? {}} now={!!game?.hwnd && changed && !!d?.canResume} later={!!game?.hwnd && !d?.canResume} onNow={() => { close(); quick.value = null; call("game.rejoin", { id: e.id }).catch(fail); }} set={(retro) => { setChanged(true); change({ retro: Object.keys(retro).length ? retro : null }); }} onClose={() => setSub("settings")} />;
  if (sub === "settings") return <Sheet key="settings" label="Game settings" side onClose={() => (at === "settings" ? close() : setSub(""))}><h1>Settings for {e.name}</h1>{several && <p class="lead">{say("Only this edition: {0}").replace("{0}", say(which!))}</p>}
    {d?.emulators && d.emulators.length > 0 && <Item auto title="Emulator" value={d.uses} note={d.chosen ? "Only for this game" : undefined} onClick={() => setSub("emulator")} />}
    {e.versions && <Pick title="Version" value={String(Math.max(0, d?.version ?? 0))} options={e.versions.map((v, i) => [String(i), v] as [string, string])} set={(v) => change({ version: Number(v) })} />}
    <Pick title="Controller does" value={e.input} options={[["auto", "Automatic"], ["pad", "Play the game directly"], ["mouse", "Move a pointer"]]} set={(input) => setEntry(e.id, { input })} />
    {d?.canPads && e.system === "nintendo_wii" && (d.setUpPads ?? settings.value.setUpPads) && <Pick title="Play with" note="What the game thinks you're holding" value={d.wii ?? "auto"} options={[["auto", "Automatic"], ["nunchuk", "Wii Remote and Nunchuk"], ["sideways", "Wii Remote on its side"], ["classic", "Classic Controller"], ["gamecube", "GameCube controller"]]} set={(v) => change({ wii: v === "auto" ? null : v })} />}
    {d?.canPads && <Tri title="Set controllers up" note="Matches players to controllers when it starts" value={d.setUpPads} all={settings.value.setUpPads} set={(setUpPads) => change({ setUpPads })} />}
    {d?.steam && playable(e) && <Tri title="Steam Input" value={d.steamInput} all={settings.value.steamBridge} set={(steamInput) => change({ steamInput })} />}
    {e.source === "steam" && playable(e) && <Item title="Button layout" note="Opens Steam's controller settings for this game" onClick={() => { close(); call("steam.layout", { id: e.id }).catch(fail); }} />}
    {d?.canResume && <Tri title="Pick up where you left off" value={d.resume} all={settings.value.resumeGames} set={(resume) => change({ resume })} />}
    {d?.canTune && <Item title="Emulator settings" note={d.canResume ? "Picture, speed and what this console can do" : "What this console can do"} value={d.retro ? "Changed" : undefined} onClick={() => setSub("retro")} />}
    {playable(e) && <Toggle title="Stretch to full screen" note="Turn off if the game looks wrong or won't start" on={e.borderless ?? settings.value.borderlessGames} set={(v) => setEntry(e.id, { borderless: v })} />}
    <Item title="Advanced" note="Launch options, other ways to start, scripts" onClick={() => setSub("advanced")} />
  </Sheet>;
  return <Sheet key="main" label={e.name} side onClose={close}>
    <div class="about-it">{playable(e) ? <Box e={e} /> : <AppSquare e={e} />}<span class="src"><From e={e} /></span><h1 translate={false} data-long={sized(e.name)}>{e.name}</h1><p>{story(e)}</p></div>
    {!e.none && <Item auto title={!e.installed ? "Install" : playable(e) ? "Play" : "Open"} onClick={() => { close(); page.value = null; launch(e); }} />}
    {several && <Item title="Edition" note={say("{0} of {1}").replace("{0}", String(eds.indexOf(e) + 1)).replace("{1}", String(eds.length))} value={which} onClick={() => setSub("editions")} />}
    {game?.hwnd && !APP && <Item title="Quick menu" note="Press the home button to open it any time" onClick={() => { close(); quick.value = { hwnd: game.hwnd, id: e.id, from: false }; }} />}
    {game && !game.hwnd && game.states.length > 0 && <Item title="Save states" value={game.states.length} onClick={() => setSub("states")} />}
    {playable(e) && page.value !== e.id && <Item title="About this game" onClick={() => { close(); page.value = e.id; }} />}
    <Item title={e.fav ? "Remove from favorites" : "Add to favorites"} onClick={() => setEntry(e.id, { fav: !e.fav })} />
    {playable(e) && statusPick(e)}
    {e.kind === "port" && e.installed && <Item title="Recomp" note="Its settings, updates and launcher" onClick={() => setSub("recomp")} />}
    <Item title={playable(e) ? "Game settings" : "Settings"} note={playable(e) ? [d?.uses, e.versions && `${e.versions.length} versions`, d?.args && "launch options"].filter(Boolean).join(", ") || undefined : undefined} onClick={() => setSub("settings")} />
    <Item title="More" note={playable(e) ? "Edit, artwork, lists, hide, uninstall" : "Artwork, shelf, hide"} onClick={() => setSub("more")} />
  </Sheet>;
}
export const jumpTo = signal<string | null>(null);

export function Search({ onClose, start = "" }: { onClose: () => void; start?: string }) {
  const toResults = () => { const r = document.querySelector<HTMLElement>(".result"); if (r) focus(r); };
  const [q, setQ] = useState(start); const norm = (s: string) => s.normalize("NFD").replace(/[^\p{L}\p{N} ]/gu, "").toLowerCase();
  const hits = useMemo(() => { const w = norm(q).split(" ").filter(Boolean); if (!w.length) return []; return games.value.map((e) => { const n = norm(e.name); if (!w.every((x) => n.includes(x))) return null; return { e, s: (n.startsWith(w[0]) ? 0 : 10) + (e.kind === "tool" ? 20 : e.kind === "rom" ? 2 : 0) + (e.installed ? 0 : 3) + n.length / 40 }; }).filter((x) => x !== null).sort((a, b) => a.s - b.s).slice(0, 40).map((x) => x.e); }, [q, shown.value]);
  useEffect(() => { if (using.peek() === "keys") { const f = document.querySelector<HTMLInputElement>(".seek-for .field"); f?.setSelectionRange(f.value.length, f.value.length); return; } call("keyboard", { open: true }).catch(() => {}); const off = on("keyboard", (open: boolean) => { if (!open) toResults(); }); return () => { off(); call("keyboard", { open: false }).catch(() => {}); }; }, []);
  usePad((b) => { if (b === "x") { const e = focusedEntry(); if (e) openOptions(e); return true; } return false; });
  return <Sheet label="Search" onClose={onClose} hints={[["a", "Play"], ["x", "Options"], ["b", "Close"]]}><div class="seek-for"><Fi g={"\uE721"} /><Field auto value={q} set={setQ} placeholder="Search games, systems and apps" onEnter={toResults} /></div>{hits.length > 0 && <p class="count">{say("{0} of {1}").replace("{0}", hits.length === 40 ? "40+" : String(hits.length)).replace("{1}", games.value.length.toLocaleString())}</p>}<div class="results">{hits.map((e) => <button class="result" key={e.id} data-f data-id={e.id} onClick={() => { onClose(); playable(e) ? press(e) : launch(e); }}><span class="thumb"><Cover e={e} /></span><span><b translate={false}>{e.name}</b></span><small class="where"><From e={e} /><Count e={e} />{!e.installed && <span>{say("Not installed")}</span>}</small></button>)}{q.trim().length > 1 && <button class="result" data-f onClick={() => { onClose(); searchStore(q.trim()); }}><span class="thumb shop"><Fi g={"\uE719"} /></span><span><b>Search the store</b></span><small class="where"><span translate={false}>{`"${q.trim()}"`}</span></small></button>}</div></Sheet>;
}
