import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { focus } from "../nav";
import { ago, Ask, Bulbs, Card, Cover, Empty, Field, Glyph, Grid, Item, Pick, playedFor, Row, Sheet, sourceName, Toggle, usePad } from "../components";
import { art, asleep, byId, byName, chooseEmulator, fail, hero, launch, playable, quick, scan, screen, setEntry, settings, setSettings, shown, sysById, systems, toast, windows, type Entry, type Kind, type PerGame, type Win } from "../state";
import { sfx } from "../sfx";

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
  { id: "store", name: "Store", glyph: "\uE719", go: () => { screen.value = { name: "store" }; } },
];
export const Builtins = () => <>{BUILTIN.map((b) => <button key={b.id} class="card tile" data-f onFocus={() => { hero.value = null; }} onClick={b.go}><span class="art"><span class="initial glyphface">{b.glyph}</span></span><span class="name">{b.name}</span></button>)}</>;

export function SysTile({ id, count }: { id: string; count: number }) {
  const s = sysById.value.get(id)!;
  return <button class="card system" data-f style={{ "--tint": s.color }} onFocus={() => { hero.value = null; }} onClick={() => { screen.value = { name: "system", id }; }}><span class="art"><strong data-long={s.short.length > 8 ? "" : undefined}>{s.short}</strong><small>{s.maker} {s.year}</small></span><span class="name">{count.toLocaleString()} {count === 1 ? "game" : "games"}</span></button>;
}
export function systemCounts() { const m = new Map<string, number>(); for (const e of shown.value) if (e.kind === "rom") m.set(e.system!, (m.get(e.system!) ?? 0) + 1); return systems.value.filter((s) => m.has(s.id)).map((s) => ({ id: s.id, count: m.get(s.id)! })); }

export function Home() {
  const all = shown.value, games = all.filter(playable);
  const recent = useMemo(() => all.filter((e) => e.last && e.kind !== "tool").sort((a, b) => b.last!.localeCompare(a.last!)).slice(0, 16), [all]);
  const favs = useMemo(() => all.filter((e) => e.fav).sort(byName), [all]);
  // With nothing played yet, lead with PC games that have art rather than an alphabetical wall.
  const suggest = useMemo(() => { const pc = games.filter((e) => e.kind !== "rom"); const seed = new Date().getDate(); return [...pc].sort((a, b) => ((a.id.charCodeAt(seed % 16) * 7 + a.id.charCodeAt(3)) % 97) - ((b.id.charCodeAt(seed % 16) * 7 + b.id.charCodeAt(3)) % 97)).slice(0, 18); }, [games.length]);
  const fresh = useMemo(() => [...games].sort((a, b) => b.added.localeCompare(a.added)).filter((e) => e.source === "github" || games.length < 40 || Date.now() - new Date(e.added).getTime() > 0).slice(0, 16), [games.length]);
  const open = windows.value.filter((w) => w.title !== "Marquee"), sys = systemCounts(), launchers = all.filter((e) => e.kind === "launcher").sort(byName);
  if (!all.length) return <NothingYet />;
  const lead = recent;
  return <>
    <HeroTitle />
    {lead.length > 0 && <Row title="Jump back in">{lead.map((e, i) => <Card key={e.id} e={e} auto={i === 0} onOptions={openOptions} />)}</Row>}
    {games.length > lead.length && lead.length < 8 && <Row title={lead.length ? "Maybe tonight" : "Pick something"}>{suggest.filter((e) => !lead.includes(e)).map((e, i) => <Card key={e.id} e={e} auto={!lead.length && i === 0} onOptions={openOptions} />)}</Row>}
    {open.length > 0 && <Row title="Open now">{open.map((w) => <WinCard key={w.hwnd} w={w} />)}</Row>}
    {favs.length > 0 && <Row title="Favorites">{favs.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>}
    {sys.length > 0 && <Row title="Systems">{sys.map((s) => <SysTile key={s.id} {...s} />)}</Row>}
    <Row title="Apps and launchers"><Builtins />{launchers.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>
    {recent.length > 0 && <Row title="Recently added">{fresh.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</Row>}
  </>;
}
function HeroTitle() {
  const e = hero.value;
  if (!e) return <header class="marquee"><p>&nbsp;</p><h1 class="quiet">{new Date().getHours() < 5 ? "Still up?" : new Date().getHours() < 12 ? "Good morning" : new Date().getHours() < 18 ? "Good afternoon" : "Good evening"}</h1><p class="meta">&nbsp;</p></header>;
  return <header class="marquee" key={e.id}><p class="eyebrow">{sourceName(e)}</p><h1 data-long={e.name.length > 26 ? "" : undefined}>{e.name}</h1><p class="meta">{[ago(e.last), playedFor(e.played)].filter(Boolean).join(", ") || (playable(e) ? "Not played yet" : "\u00a0")}</p></header>;
}
export function NothingYet() {
  return scan.value.running ? <Empty title="Looking for your games" body="They'll appear here as they're found. Big or slow drives take a few minutes."><Bulbs /></Empty>
    : <Empty title="No games found yet" body="Marquee can search every drive for games, ROMs, emulators and launchers. It only reads; nothing is moved or changed."><button class="big" data-f data-auto onClick={() => call("scan", { full: true })}>Search this PC</button><button class="big ghost" data-f onClick={() => { screen.value = { name: "store" }; }}>Open the store</button></Empty>;
}

type Filter = "all" | "port" | "fav" | string;
export function Games() {
  const [f, setF] = useState<Filter>("all"); const [sort, setSort] = useState<"name" | "recent" | "played">("name");
  const pool = shown.value.filter((e) => e.kind === "game" || e.kind === "port");
  const sources = [...new Set(pool.filter((e) => e.kind === "game").map((e) => (e.source === "startmenu" ? "pc" : e.source)))];
  const items = useMemo(() => pool.filter((e) => f === "all" || (f === "fav" ? e.fav : f === "port" ? e.kind === "port" : e.kind === "game" && (e.source === "startmenu" ? "pc" : e.source) === f)).sort((a, b) => sort === "recent" ? (b.last ?? "").localeCompare(a.last ?? "") || byName(a, b) : sort === "played" ? b.played - a.played || byName(a, b) : byName(a, b)), [shown.value, f, sort]);
  if (!pool.length) return <NothingYet />;
  const names: Record<string, string> = { all: "All", fav: "Favorites", port: "PC ports", steam: "Steam", epic: "Epic", gog: "GOG", ea: "EA", ubisoft: "Ubisoft", battlenet: "Battle.net", xbox: "Xbox", github: "Store", pc: "Other" };
  return <><Title text="Games" note={items.length.toLocaleString()} /><div class="chips" data-row>{["all", ...(pool.some((e) => e.fav) ? ["fav"] : []), ...sources, ...(pool.some((e) => e.kind === "port") ? ["port"] : [])].map((k) => <button key={k} class={`chip ${f === k ? "on" : ""}`} data-f onClick={() => setF(k)}>{names[k] ?? k}</button>)}<button class="chip sort" data-f onClick={() => setSort(sort === "name" ? "recent" : sort === "recent" ? "played" : "name")}>Sorted by {sort === "name" ? "name" : sort === "recent" ? "last played" : "time played"}</button></div><Grid items={items} onOptions={openOptions} /></>;
}
export const Title = ({ text, note }: { text: string; note?: string }) => <header class="title"><h1>{text}</h1>{note && <span>{note}</span>}</header>;

export function Systems() {
  const list = systemCounts();
  if (!list.length) return scan.value.running ? <NothingYet /> : <Empty title="No ROMs found yet" body="Put them in a folder named after the system, like Games\ROMs\snes, and search again. Nearly every folder layout works, including EmuDeck and RetroArch."><button class="big" data-f data-auto onClick={() => call("scan", { full: true })}>Search this PC</button></Empty>;
  const makers = [...new Set(list.map((s) => sysById.value.get(s.id)!.maker))].sort((a, b) => list.filter((s) => sysById.value.get(s.id)!.maker === b).length - list.filter((s) => sysById.value.get(s.id)!.maker === a).length);
  return <><Title text="Systems" note={`${list.reduce((n, s) => n + s.count, 0).toLocaleString()} games`} />{makers.map((m) => <section class="shelf" key={m} data-block><h2>{m}</h2><div class="tiles">{list.filter((s) => sysById.value.get(s.id)!.maker === m).sort((a, b) => sysById.value.get(a.id)!.year - sysById.value.get(b.id)!.year).map((s) => <SysTile key={s.id} {...s} />)}</div></section>)}</>;
}
export function System({ id }: { id: string }) {
  const s = sysById.value.get(id)!; const [emus, setEmus] = useState<Copy[] | null>(null); const [fav, setFav] = useState(false); const [q, setQ] = useState("");
  useEffect(() => { call("system.emulators", { system: id }).then(setEmus).catch(fail); }, [id, shown.value]);
  const pool = useMemo(() => shown.value.filter((e) => e.kind === "rom" && e.system === id).sort(byName), [shown.value, id]);
  const items = pool.filter((e) => (!fav || e.fav) && (!q || e.name.toLowerCase().includes(q.toLowerCase())));
  const chosen = settings.value.systemEmulator[id] ?? emus?.[0]?.key;
  return <><header class="title system" style={{ "--tint": s.color }}><h1>{s.name}</h1><span>{items.length.toLocaleString()}</span></header>
    <div class="chips" data-row>{emus && (emus.length ? <EmuChip emus={emus} chosen={chosen} set={(k) => { setSettings({ systemEmulator: { ...settings.value.systemEmulator, [id]: k } }); }} /> : <button class="chip warn" data-f onClick={() => { screen.value = { name: "store" }; }}>No emulator installed. Get one from the store</button>)}{pool.some((e) => e.fav) && <button class={`chip ${fav ? "on" : ""}`} data-f onClick={() => setFav(!fav)}>Favorites</button>}<Field value={q} set={setQ} placeholder={`Filter ${s.short}`} /><button class="chip" data-f onClick={() => { if (items.length) launch(items[Math.floor(Math.random() * items.length)]); }}>Surprise me</button></div>
    <Grid items={items} onOptions={openOptions} kind={["nintendo_64", "nintendo_super_nes", "sony_playstation", "nintendo_gameboy", "nintendo_gameboycolor", "nintendo_gameboyadvance", "sega_dreamcast", "nintendo_ds", "nintendo_3ds"].includes(id) ? "square" : "poster"} /></>;
}
function EmuChip({ emus, chosen, set }: { emus: Copy[]; chosen?: string; set: (k: string) => void }) {
  const [open, setOpen] = useState(false); const now = emus.find((e) => e.key === chosen) ?? emus[0];
  return <><button class="chip" data-f onClick={() => setOpen(true)}>Plays with {now.name}</button>{open && <Copies title="Play these games with" list={emus} chosen={now.key} onClose={() => setOpen(false)} set={(k) => { set(k!); setOpen(false); }} />}</>;
}

export function Apps() {
  const [tools, setTools] = useState(false); const of = (k: Kind) => shown.value.filter((e) => e.kind === k).sort(byName);
  const Shelf = ({ t, l, first }: { t: string; l: Entry[]; first?: boolean }) => l.length || first ? <section class="shelf"><h2>{t}</h2><div class="tiles small">{first && <Builtins />}{l.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</div></section> : null;
  const extra = of("tool");
  return <><Title text="Apps" /><Shelf t="Launchers and stores" l={of("launcher")} first /><Shelf t="Apps" l={of("app")} /><Shelf t="Emulators" l={of("emulator")} />{extra.length > 0 && (tools ? <Shelf t="Everything else" l={extra} /> : <button class="big ghost" data-f onClick={() => setTools(true)}>Show {extra.length} other programs found on this PC</button>)}</>;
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

export function Options({ e: seed }: { e: Entry }) {
  const e = byId.value.get(seed.id) ?? seed; const close = () => { options.value = null; }; const [d, setD] = useState<Details | null>(null); const [sub, setSub] = useState<"" | "states" | "rename" | "args" | "uninstall" | "emulator" | "settings">(""); const [game, setGame] = useState<GameInfo | null>(null); const [text, setText] = useState("");
  const load = () => call<Details>("entry.details", { id: e.id }).then(setD).catch(fail);
  useEffect(() => { load(); }, [e.id]);
  useEffect(() => { if (playable(e)) call<GameInfo>("game.menu", { id: e.id }).then(setGame).catch(() => {}); }, [e.id]);
  const change = (p: Partial<PerGame>) => setEntry(e.id, p).then(load);
  if (sub === "states") return <Sheet key="states" label="Saved moments" side onClose={() => setSub("")}><h1>Saved moments</h1>{game!.states.map((s, i) => <button class="moment" key={s.slot} data-f data-auto={i === 0 ? "" : undefined} onClick={() => { close(); launch(e, -1, s.slot); }}>{s.shot && <img src={art(s.shot)} alt="" />}<span><b>{s.slot < 0 ? "Where you left off" : "Your save"}</b><small>{when(s.at)}</small></span></button>)}</Sheet>;
  if (sub === "rename" || sub === "args") { const save = () => { sub === "rename" ? setEntry(e.id, { name: text.trim() || e.name }) : change({ args: text }); setSub(sub === "args" ? "settings" : ""); }; return <Sheet key="edit" label="Edit" onClose={() => setSub(sub === "args" ? "settings" : "")}><h1>{sub === "rename" ? "Rename" : "Launch options"}</h1>{sub === "args" && <p class="lead">Added to the end when it starts.{d?.command && <> To replace the whole line instead, include {"{ImagePath}"}. Right now it is <code>{d.command}</code></>}</p>}<Field auto value={text} set={setText} placeholder={sub === "rename" ? "Name" : "For example -windowed"} onEnter={save} /><Item title="Save" onClick={save} />{sub === "args" && d?.args && <Item title="Clear" onClick={() => { change({ args: "" }); setSub("settings"); }} />}</Sheet>; }
  if (sub === "uninstall") return <Ask title={`Uninstall ${e.name}?`} body="Its folder goes to the Recycle Bin, including any saves kept inside it." yes="Uninstall" danger onClose={() => setSub("")} onYes={() => { close(); call("store.uninstall", { repo: d!.github }).then(() => toast(`${e.name} was moved to the Recycle Bin`)).catch(fail); }} />;
  if (sub === "emulator") return <Copies key="emulator" title="Play this game with" list={d!.emulators!} chosen={d!.chosen} none={`Same as other ${sysById.value.get(e.system!)?.short ?? ""} games`} onClose={() => setSub("settings")} set={(k) => { change({ emulator: k }); setSub("settings"); }} />;
  if (sub === "settings") return <Sheet key="settings" label="Game settings" side onClose={() => setSub("")}><h1>Settings for {e.name}</h1>
    {d?.emulators && d.emulators.length > 0 && <Item auto title="Emulator" value={d.uses} note={d.chosen ? "Only for this game" : undefined} onClick={() => setSub("emulator")} />}
    {e.versions && <Pick title="Version" value={String(Math.max(0, d?.version ?? 0))} options={e.versions.map((v, i) => [String(i), v] as [string, string])} set={(v) => change({ version: Number(v) })} />}
    <Item title="Launch options" note={d?.args || "None"} onClick={() => { setText(d?.args ?? ""); setSub("args"); }} />
    <Pick title="Controller does" value={e.input} options={[["auto", "Automatic"], ["pad", "Play the game directly"], ["mouse", "Move a pointer"]]} set={(input) => setEntry(e.id, { input })} />
    {d?.canPads && <Tri title="Set controllers up" note="Matches players to controllers when it starts" value={d.setUpPads} all={settings.value.setUpPads} set={(setUpPads) => change({ setUpPads })} />}
    {d?.steam && playable(e) && <Tri title="Steam Input" value={d.steamInput} all={settings.value.steamBridge} set={(steamInput) => change({ steamInput })} />}
    {d?.canResume && <Tri title="Pick up where you left off" value={d.resume} all={settings.value.resumeGames} set={(resume) => change({ resume })} />}
    {playable(e) && <Toggle title="Stretch to full screen" note="Turn off if the game looks wrong or won't start" on={e.borderless ?? settings.value.borderlessGames} set={(v) => setEntry(e.id, { borderless: v })} />}
  </Sheet>;
  return <Sheet key="main" label={e.name} side onClose={close}>
    <div class="who"><div class="card poster"><span class="art"><Cover e={e} /></span></div><div><p class="eyebrow">{sourceName(e)}</p><h1>{e.name}</h1><p>{[ago(e.last), playedFor(e.played)].filter(Boolean).join(", ")}</p></div></div>
    <Item auto title={playable(e) ? "Play" : "Open"} onClick={() => { close(); launch(e); }} />
    {game?.hwnd && <Item title="Quick menu" note="Hold the home button to open it any time" onClick={() => { close(); quick.value = { hwnd: game.hwnd, id: e.id, from: false }; }} />}
    {game && !game.hwnd && game.states.length > 0 && <Item title="Saved moments" value={game.states.length} onClick={() => setSub("states")} />}
    <Item title={playable(e) ? "Game settings" : "Settings"} note={playable(e) ? [d?.uses, e.versions && `${e.versions.length} versions`, d?.args && "launch options"].filter(Boolean).join(", ") || undefined : undefined} onClick={() => setSub("settings")} />
    <Item title={e.fav ? "Remove from favorites" : "Add to favorites"} onClick={() => setEntry(e.id, { fav: !e.fav })} />
    <Pick title="Shelf" value={e.kind} options={[["game", "Games"], ["port", "PC ports"], ["launcher", "Launchers"], ["emulator", "Emulators"], ["app", "Apps"], ["tool", "Everything else"], ...(e.kind === "rom" ? [["rom", "ROMs"] as [Kind, string]] : [])]} set={(kind) => setEntry(e.id, { kind })} />
    <Item title="Rename" onClick={() => { setText(e.name); setSub("rename"); }} />
    {d?.path && /^[a-z]:/i.test(d.path) && <Item title="Show in Files" note={d.path} onClick={() => { close(); jumpTo.value = d.path.replace(/\\[^\\]+$/, ""); screen.value = { name: "files" }; }} />}
    <Item title={e.hidden ? "Show in library" : "Hide from library"} onClick={() => { setEntry(e.id, { hidden: !e.hidden }); close(); }} />
    {d?.github && <Item danger title="Uninstall" onClick={() => setSub("uninstall")} />}
  </Sheet>;
}
export const jumpTo = signal<string | null>(null);

export function Search({ onClose }: { onClose: () => void }) {
  const toResults = () => { const r = document.querySelector<HTMLElement>(".result"); if (r) focus(r); };
  const [q, setQ] = useState(""); const norm = (s: string) => s.normalize("NFD").replace(/[^\p{L}\p{N} ]/gu, "").toLowerCase();
  const hits = useMemo(() => { const w = norm(q).split(" ").filter(Boolean); if (!w.length) return []; return shown.value.map((e) => { const n = norm(e.name); if (!w.every((x) => n.includes(x))) return null; return { e, s: (n.startsWith(w[0]) ? 0 : 10) + (e.kind === "tool" ? 20 : e.kind === "rom" ? 2 : 0) + n.length / 40 }; }).filter((x) => x !== null).sort((a, b) => a.s - b.s).slice(0, 40).map((x) => x.e); }, [q, shown.value]);
  useEffect(() => { call("keyboard", { open: true }).catch(() => {}); const off = on("keyboard", (open: boolean) => { if (!open) toResults(); }); return () => { off(); call("keyboard", { open: false }).catch(() => {}); }; }, []);
  usePad((b) => { if (b === "x") { const e = focusedEntry(); if (e) openOptions(e); return true; } return false; });
  return <Sheet label="Search" onClose={onClose} hints={[["a", "Play"], ["x", "Options"], ["b", "Close"]]}><Field auto value={q} set={setQ} placeholder="Search games, systems and apps" onEnter={toResults} /><div class="results">{hits.map((e) => <button class="result" key={e.id} data-f data-id={e.id} onClick={() => { onClose(); launch(e); }}><span class="thumb"><Cover e={e} /></span><span><b>{e.name}</b><small>{sourceName(e)}</small></span></button>)}{q && !hits.length && <p class="lead">Nothing called "{q}" here. <Glyph b="b" /> goes back, or try the store.</p>}</div></Sheet>;
}
