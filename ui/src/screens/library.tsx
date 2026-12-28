import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { focus } from "../nav";
import { ago, Ask, Bulbs, Card, Cover, Empty, Field, Glyph, Grid, Item, Pick, playedFor, Row, Sheet, sourceName, Toggle, usePad } from "../components";
import { art, asleep, byId, byName, fail, gameMenu, hero, launch, playable, scan, screen, setEntry, settings, setSettings, shown, sysById, systems, toast, windows, type Entry, type Kind, type Win } from "../state";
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
  const s = sysById.value.get(id)!; const [emus, setEmus] = useState<{ key: string; name: string }[] | null>(null); const [fav, setFav] = useState(false); const [q, setQ] = useState("");
  useEffect(() => { call("system.emulators", { system: id }).then(setEmus).catch(fail); }, [id]);
  const pool = useMemo(() => shown.value.filter((e) => e.kind === "rom" && e.system === id).sort(byName), [shown.value, id]);
  const items = pool.filter((e) => (!fav || e.fav) && (!q || e.name.toLowerCase().includes(q.toLowerCase())));
  const chosen = settings.value.systemEmulator[id] ?? emus?.[0]?.key;
  return <><header class="title system" style={{ "--tint": s.color }}><h1>{s.name}</h1><span>{items.length.toLocaleString()}</span></header>
    <div class="chips" data-row>{emus && (emus.length ? <EmuChip emus={emus} chosen={chosen} set={(k) => { setSettings({ systemEmulator: { ...settings.value.systemEmulator, [id]: k } }); }} /> : <button class="chip warn" data-f onClick={() => { screen.value = { name: "store" }; }}>No emulator installed. Get one from the store</button>)}{pool.some((e) => e.fav) && <button class={`chip ${fav ? "on" : ""}`} data-f onClick={() => setFav(!fav)}>Favorites</button>}<Field value={q} set={setQ} placeholder={`Filter ${s.short}`} /><button class="chip" data-f onClick={() => { if (items.length) launch(items[Math.floor(Math.random() * items.length)]); }}>Surprise me</button></div>
    <Grid items={items} onOptions={openOptions} kind={["nintendo_64", "nintendo_super_nes", "sony_playstation", "nintendo_gameboy", "nintendo_gameboycolor", "nintendo_gameboyadvance", "sega_dreamcast", "nintendo_ds", "nintendo_3ds"].includes(id) ? "square" : "poster"} /></>;
}
function EmuChip({ emus, chosen, set }: { emus: { key: string; name: string }[]; chosen?: string; set: (k: string) => void }) {
  const [open, setOpen] = useState(false);
  return <><button class="chip" data-f onClick={() => setOpen(true)}>Plays with {emus.find((e) => e.key === chosen)?.name ?? emus[0].name}</button>{open && <Sheet label="Emulator" onClose={() => setOpen(false)}><h1>Play these games with</h1>{emus.map((e) => <Item key={e.key} title={e.name} auto={e.key === chosen} value={e.key === chosen ? "✓" : undefined} onClick={() => { set(e.key); setOpen(false); }} />)}</Sheet>}</>;
}

export function Apps() {
  const [tools, setTools] = useState(false); const of = (k: Kind) => shown.value.filter((e) => e.kind === k).sort(byName);
  const Shelf = ({ t, l, first }: { t: string; l: Entry[]; first?: boolean }) => l.length || first ? <section class="shelf"><h2>{t}</h2><div class="tiles small">{first && <Builtins />}{l.map((e) => <Card key={e.id} e={e} onOptions={openOptions} />)}</div></section> : null;
  const extra = of("tool");
  return <><Title text="Apps" /><Shelf t="Launchers and stores" l={of("launcher")} first /><Shelf t="Apps" l={of("app")} /><Shelf t="Emulators" l={of("emulator")} />{extra.length > 0 && (tools ? <Shelf t="Everything else" l={extra} /> : <button class="big ghost" data-f onClick={() => setTools(true)}>Show {extra.length} other programs found on this PC</button>)}</>;
}

// ---------- the game that's running ----------
interface GameInfo { hwnd?: string; can: string[]; states: { slot: number; at: string; shot?: string }[] }
const when = (at: string) => new Date(at).toLocaleString(undefined, { weekday: "short", hour: "numeric", minute: "2-digit", month: "short", day: "numeric" });
const DO: [string, string, string?][] = [["save", "Save here", "A snapshot of this exact moment"], ["load", "Load last save"], ["fast", "Fast forward", "Choose it again to go back to normal speed"], ["reset", "Restart the game", "Like pressing reset on the console"], ["menu", "Emulator settings"]];
/** Home + Menu: everything you'd want mid-game, without knowing which emulator is running it. */
export function GameMenu({ id }: { id: string }) {
  const e = byId.value.get(id), [g, setG] = useState<GameInfo | null>(null), [sure, setSure] = useState(false); const close = () => { gameMenu.value = null; };
  useEffect(() => { call<GameInfo>("game.menu", { id }).then(setG).catch(fail); }, [id]);
  if (!e) return null;
  const run = (what: string) => { close(); call("game.do", { id, what }).catch(fail); };
  if (sure) return <Ask title={`Restart ${e.name}?`} body="Anything you haven't saved is lost." yes="Restart" danger onClose={() => setSure(false)} onYes={() => run("reset")} />;
  return <Sheet label={e.name} side onClose={close}><div class="who"><div class="card poster"><span class="art"><Cover e={e} /></span></div><div><p class="eyebrow">{sourceName(e)}</p><h1>{e.name}</h1></div></div>
    {!g ? <Bulbs /> : <>{g.hwnd && <Item auto title="Keep playing" onClick={() => { close(); call("win.show", { hwnd: g.hwnd }).catch(fail); }} />}
      {DO.filter(([k]) => g.can.includes(k)).map(([k, t, note]) => <Item key={k} title={t} note={note} onClick={() => (k === "reset" ? setSure(true) : run(k))} />)}
      {g.hwnd && <Item title="Close the game" onClick={() => { close(); call("win.close", { hwnd: g.hwnd }).catch(fail); }} />}</>}
  </Sheet>;
}

// ---------- options for one entry ----------
interface Details { path: string; dir?: string; args?: string; emulators?: { key: string; name: string }[]; chosen?: string; github?: string }
export function Options({ e: seed }: { e: Entry }) {
  const e = byId.value.get(seed.id) ?? seed; const close = () => { options.value = null; }; const [d, setD] = useState<Details | null>(null); const [sub, setSub] = useState<"" | "versions" | "states" | "rename" | "args" | "uninstall">(""); const [game, setGame] = useState<GameInfo | null>(null); const [text, setText] = useState("");
  useEffect(() => { call<Details>("entry.details", { id: e.id }).then(setD).catch(fail); }, [e.id]);
  useEffect(() => { if (playable(e)) call<GameInfo>("game.menu", { id: e.id }).then(setGame).catch(() => {}); }, [e.id]);
  if (sub === "states") return <Sheet label="Saved moments" side onClose={() => setSub("")}><h1>Saved moments</h1>{game!.states.map((s, i) => <button class="moment" key={s.slot} data-f data-auto={i === 0 ? "" : undefined} onClick={() => { close(); launch(e, 0, s.slot); }}>{s.shot && <img src={art(s.shot)} alt="" />}<span><b>{s.slot < 0 ? "Where you left off" : "Your save"}</b><small>{when(s.at)}</small></span></button>)}</Sheet>;
  if (sub === "versions") return <Sheet label="Versions" onClose={() => setSub("")}><h1>Which version?</h1>{e.versions!.map((v, i) => <Item key={i} title={v} onClick={() => { close(); launch(e, i); }} />)}</Sheet>;
  if (sub === "rename" || sub === "args") { const save = () => { sub === "rename" ? setEntry(e.id, { name: text.trim() || e.name }) : setEntry(e.id, { args: text }); setSub(""); }; return <Sheet label="Edit" onClose={() => setSub("")}><h1>{sub === "rename" ? "Rename" : "Launch options"}</h1>{sub === "args" && <p class="lead">Extra text passed to the program when it starts.</p>}<Field auto value={text} set={setText} placeholder={sub === "rename" ? "Name" : "For example -windowed"} onEnter={save} /><Item title="Save" onClick={save} /></Sheet>; }
  if (sub === "uninstall") return <Ask title={`Uninstall ${e.name}?`} body="Its folder goes to the Recycle Bin, including any saves kept inside it." yes="Uninstall" danger onClose={() => setSub("")} onYes={() => { close(); call("store.uninstall", { repo: d!.github }).then(() => toast(`${e.name} was moved to the Recycle Bin`)).catch(fail); }} />;
  return <Sheet label={e.name} side onClose={close}>
    <div class="who"><div class="card poster"><span class="art"><Cover e={e} /></span></div><div><p class="eyebrow">{sourceName(e)}</p><h1>{e.name}</h1><p>{[ago(e.last), playedFor(e.played)].filter(Boolean).join(", ")}</p></div></div>
    <Item auto title={playable(e) ? "Play" : "Open"} onClick={() => { close(); launch(e); }} />
    {game?.hwnd && <Item title="Game menu" note="Also opens with Home and Menu together, any time" onClick={() => { close(); gameMenu.value = e.id; }} />}
    {game && !game.hwnd && game.states.length > 0 && <Item title="Saved moments" value={game.states.length} onClick={() => setSub("states")} />}
    {e.versions && <Item title="Choose a version" value={e.versions.length} onClick={() => setSub("versions")} />}
    <Item title={e.fav ? "Remove from favorites" : "Add to favorites"} onClick={() => setEntry(e.id, { fav: !e.fav })} />
    {d?.emulators && d.emulators.length > 0 && <Pick title="Emulator" value={d.chosen ?? ""} options={d.emulators.map((x) => [x.key, x.name] as [string, string])} set={(k) => { setD({ ...d, chosen: k }); setEntry(e.id, { emulator: k }); }} />}
    <Pick title="Controller does" value={e.input} options={[["auto", "Automatic"], ["pad", "Play the game directly"], ["mouse", "Move a pointer"]]} set={(input) => setEntry(e.id, { input })} />
    {playable(e) && <Toggle title="Stretch to full screen" note="Turn off if the game looks wrong or won't start" on={e.borderless ?? settings.value.borderlessGames} set={(v) => setEntry(e.id, { borderless: v })} />}
    <Pick title="Shelf" value={e.kind} options={[["game", "Games"], ["port", "PC ports"], ["launcher", "Launchers"], ["emulator", "Emulators"], ["app", "Apps"], ["tool", "Everything else"], ...(e.kind === "rom" ? [["rom", "ROMs"] as [Kind, string]] : [])]} set={(kind) => setEntry(e.id, { kind })} />
    <Item title="Rename" onClick={() => { setText(e.name); setSub("rename"); }} /><Item title="Launch options" value={d?.args} onClick={() => { setText(d?.args ?? ""); setSub("args"); }} />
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
