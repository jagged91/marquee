import { signal } from "@preact/signals";

import { useEffect, useRef, useState } from "preact/hooks";
import { call } from "../bridge";
import { say } from "../words";
import { Ask, Bulbs, Doing, Empty, Facts, Item, Pick, PickPath, Sheet, size, Stepper, Toggle, usePad, Write } from "../components";
import { Behind, Deck, Plate, sized, type Spot } from "../deck";
import { PlatformIcon } from "../icons";
import { glyphSpot } from "./home";
import { focusFirst } from "../nav";
import { sfx } from "../sfx";
import { scene, useAside, art, byId, fail, forget, jobs, launch, page, recompArt, recompAt, recompSetup, screen, sysById, toast, wantRecomp, type Entry, type Job } from "../state";
import { jumpTo } from "./library";

/** Console games somebody rebuilt as Windows programs: finding them, setting them up and looking after them. */
export interface Brief { id: string; name: string; game: string; system?: string; origin?: string; blurb?: string; downloads?: number; released?: string; easy?: boolean; keys?: boolean; genre?: string; size?: string; author?: string; owned?: string; installed: boolean; repo: string; color?: string }
interface Front { count: number; installed: Brief[]; updates: { id: string; name: string; from: string; to: string; repo: string }[]; owned: Brief[]; popular: Brief[]; easy: Brief[]; fresh: Brief[]; consoles: { id: string; name: string; count: number }[]; genres: string[]; theirs: number }
interface Input { id: string; label: string; help?: string; role: string; optional: boolean; folder: boolean; either: boolean; ext: string[]; path?: string; gone: boolean; good: boolean; checkable: boolean; other?: boolean; found: { path: string; name: string; other?: boolean }[] }
interface State { id: string; system?: string; name: string; tag: string; theirs: boolean; own: boolean; missing: "" | "input" | "prepare"; copy?: string; inputs?: Input[]; editions?: { id: string; name: string; system?: string; console?: string; on: boolean }[]; lead?: string; prepare?: { label?: string; options: { id: string; label: string; note?: string; on: boolean }[] }; saves: boolean; settings: number; actions?: { id: string; label: string; help?: string; clear: boolean }[] }
interface Detail { item: Brief; console?: string; description?: string; features: string[]; about?: string; by?: string; first?: string; repo: string; tag?: string; version?: string; needs?: string; scan?: string; reviewed?: boolean; status?: string; note?: string; minimum?: string; games?: string[]; keys: boolean; others: Brief[]; state?: State; entry?: string }
interface Opt { id: string; label: string; help?: string; group?: string; advanced: boolean; on: boolean; min?: number; max?: number; step?: number; value?: number; text?: string; choices?: string[]; pick?: number; raw?: string }

const STAGES: Record<string, string> = { queued: "Waiting", finding: "Finding it", unpacking: "Unpacking", installing: "Setting up", checking: "Checking your copy", copying: "Unpacking your disc", preparing: "Building" };
export const recompStage = (j: Job) => (j.stage === "downloading" ? (j.total ? `Downloading, ${Math.floor((j.done / j.total) * 100)}%` : `Downloading, ${size(j.done)}`) : (STAGES[j.stage] ?? j.stage) + (j.total && ["checking", "copying", "preparing"].includes(j.stage) ? `, ${Math.floor((j.done / j.total) * 100)}%` : ""));
const active = (j?: Job) => !!j && !j.error && j.stage !== "done";
const file = (p?: string) => p?.split("\\").pop();
export const consoleName = (id?: string) => (id ? sysById.value.get(id)?.name ?? front.value?.consoles.find((c) => c.id === id)?.name ?? "" : "");
const part = (j: Job) => (j.total ? j.done / j.total : null);
const Now = ({ j, onClick }: { j: Job; onClick?: () => void }) => <Doing text={recompStage(j).replace(/, \d+%$/, "")} part={part(j)} onClick={onClick} />;
const cameFrom = (r: Brief) => { const n = consoleName(r.system ?? r.origin); return n ? say("{0}, rebuilt for PC").replace("{0}", n) : say("Rebuilt for PC"); };
/** Its picture, found the first time it comes into view. */
function Face({ r }: { r: Brief }) {
  useEffect(() => wantRecomp(r.id), [r.id]); const j = jobs.value[r.repo], pic = recompArt.value[r.id];
  return <span class="wideface">{pic ? <img src={art(pic)} alt="" loading="lazy" /> : <span class="stand-in" style={{ "--tint": r.color ?? sysById.value.get(r.system ?? r.origin ?? "")?.color ?? "#4b5575" }}><PlatformIcon id={r.system ?? r.origin ?? "pc"} /></span>}{active(j) && <i class="meter over"><u style={{ width: (part(j) ?? 0.1) * 100 + "%" }} /></i>}</span>;
}
/** A recomp to stand on a row. Its picture fills the screen while it's the one you're on. */
export const recompSpot = (r: Brief): Spot => { const j = jobs.value[r.repo]; return { id: r.id, name: r.game, caption: r.game, face: <Face r={r} />, icon: r.installed ? "\uF5B0" : "\uE896", go: "Open", from: <><PlatformIcon id={r.system ?? r.origin ?? "pc"} />{cameFrom(r)}</>, meta: active(j) ? recompStage(j) : r.installed ? "Installed" : r.owned ? "You have the game. Ready to set up" : r.name !== r.game ? r.name : r.author, look: () => { looking.value = r.id; }, act: () => { sfx.select(); recompAt.value = r.id; } }; };
const looking = signal<string | null>(null);

export function RecompTile({ r, auto, i }: { r: Brief; auto?: boolean; i?: number }) {
  const j = jobs.value[r.repo];
  return <button class="card window" data-f data-i={i} data-auto={auto ? "" : undefined} onClick={() => { sfx.select(); recompAt.value = r.id; }} aria-label={r.game}><Face r={r} /><span class="name" translate={false}>{r.game}</span><small>{active(j) ? recompStage(j) : r.installed ? "Installed" : r.owned ? "You own it" : r.name !== r.game ? r.name : r.author}</small></button>;
}

type Look = { system?: string; genre?: string; q?: string; sort: string; easy?: boolean; title: string };
export const look = signal<Look | null>(null); const front = signal<Front | null>(null);
export function Recomps() { return look.value ? <Browse key="browse" /> : <Shelves />; }
function Shelves() {
  const [err, setErr] = useState(""), [find, setFind] = useState(false), [adopt, setAdopt] = useState(false), f = front.value; const done = Object.values(jobs.value).filter((j) => j.repo.startsWith("recomp:") && j.stage === "done").length;
  const load = () => call<Front>("recomp.front").then((x) => { front.value = x; }).catch((e) => setErr(e.message)); useEffect(() => { load(); }, [done]);
  const has = !!f; useEffect(() => { if (has) focusFirst(undefined, "[data-auto]"); }, [has]);
  const on = looking.value, pic = on ? recompArt.value[on] : undefined; useEffect(() => { scene.value = art(pic) ?? null; }, [pic]); useEffect(() => () => { scene.value = null; looking.value = null; }, []);
  useAside(f ? say("{0} projects").replace("{0}", f.count.toLocaleString()) : "");
  if (!f) return err ? <Empty title="The list didn't load" body={err}><button class="big" data-f data-auto onClick={() => { setErr(""); load(); }}>Try again</button></Empty> : <div class="finding"><Bulbs /></div>;
  const go = (l: Look) => { sfx.select(); look.value = l; }, all = (l: Brief[]) => l.map(recompSpot);
  return <><Deck shelves={[
    { title: "Updates ready", wide: true, spots: f.updates.map((u) => ({ id: u.id, name: u.name, caption: u.name, face: <Face r={{ id: u.id, name: u.name, game: u.name, installed: true, repo: u.repo }} />, icon: "\uE896", from: say("Update"), meta: active(jobs.value[u.repo]) ? recompStage(jobs.value[u.repo]) : say("{0} to {1}").replace("{0}", u.from).replace("{1}", u.to), look: () => { looking.value = u.id; }, act: () => { recompAt.value = u.id; } })) },
    { title: "On this PC", wide: true, spots: all(f.installed) }, { title: "Games you own, rebuilt", wide: true, spots: all(f.owned) }, { title: "Played the most", wide: true, spots: all(f.popular) },
    { title: "Find more", spots: [glyphSpot("find", "Search", "\uE721", "Every project, by name", () => setFind(true)), glyphSpot("all", "Browse all", "\uE80A", "The best ones first", () => go({ sort: "best", title: "All recomps" })), glyphSpot("newest", "Newest", "\uE823", "Just released", () => go({ sort: "new", title: "New recomps" })), ...(f.theirs > 0 ? [glyphSpot("adopt", "Bring yours in", "\uE8B5", "From RecompLauncher", () => setAdopt(true))] : [])] },
    { title: "Set up from the couch", wide: true, spots: all(f.easy) }, { title: "New", wide: true, spots: all(f.fresh) },
    { title: "By console", spots: f.consoles.map((c) => ({ id: "c:" + c.id, name: c.name, look: () => {}, act: () => go({ system: c.id, sort: "best", title: c.name }), meta: c.count === 1 ? "1 game" : say("{0} games").replace("{0}", c.count.toLocaleString()), face: <Plate name={c.name} color={sysById.value.get(c.id)?.color} own><PlatformIcon id={c.id} /></Plate> })) },
    { title: "By genre", spots: f.genres.map((g) => glyphSpot("g:" + g, g, "\uE8EC", "Every recomp of this kind", () => go({ genre: g, sort: "best", title: g }))) },
  ]} />
    {find && <Write title="Search recomps" yes="Search" value="" placeholder={`Search ${f.count.toLocaleString()} projects`} onClose={() => setFind(false)} onSave={(q) => q && go({ q, sort: "best", title: q })} />}
    {adopt && <Ask title={`Bring in ${f.theirs} ${f.theirs === 1 ? "game" : "games"}?`} body="They join your library where they are. RecompLauncher keeps looking after them, and nothing in its folders is changed or moved." yes="Bring them in" onClose={() => setAdopt(false)} onYes={() => { call<number>("recomp.adopt").then((n) => { toast(n === 1 ? "1 game added" : `${n} games added`); load(); }).catch(fail); }} />}</>;
}
function Browse() {
  const l = look.value!, [items, setItems] = useState<Brief[] | null>(null), [many, setMany] = useState(60); const leave = () => { sfx.back(); look.value = null; };
  useEffect(() => { setItems(null); setMany(60); call<Brief[]>("recomp.browse", l).then((x) => { setItems(x); requestAnimationFrame(() => focusFirst(undefined, ".card[data-auto]")); }).catch(fail); }, [l]);
  usePad((b) => { if (b !== "b") return false; leave(); return true; });
  const set = (p: Partial<Look>) => { look.value = { ...l, ...p }; }, from = l.system && <PlatformIcon id={l.system} />;
  useAside(items ? items.length === 1 ? say("1 project") : say("{0} projects").replace("{0}", items.length.toLocaleString()) : "");
  return <><header class="title system">{from}<h1>{l.title}</h1><div class="tabs">{([["best", "Best first"], ["new", "Newest"], ["updated", "Recently updated"], ["name", "By name"]] as const).map(([k, t]) => <button key={k} class={l.sort === k ? "on" : ""} aria-pressed={l.sort === k} data-f onClick={() => set({ sort: k })}>{t}</button>)}<button class={l.easy ? "on" : ""} aria-pressed={!!l.easy} data-f onClick={() => set({ easy: !l.easy })}>Set up from the couch</button></div></header>
    {!items ? <Bulbs /> : items.length ? <div class="shots four" data-more onFocusCapture={(e) => { const i = Number((e.target as HTMLElement).dataset?.i ?? 0); if (i > many - 20 && many < items.length) setMany(many + 60); }}>{items.slice(0, many).map((r, i) => <RecompTile key={r.id} r={r} i={i} auto={i === 0} />)}</div> : <p class="lead">Nothing like that yet.</p>}</>;
}

export function RecompDetail() { const id = recompAt.value; return id ? <Detail key={id} id={id} /> : null; }
function Detail({ id }: { id: string }) {
  const [d, setD] = useState<Detail | null>(null), [err, setErr] = useState(""), [sub, setSub] = useState<"" | "older" | "gone" | "care" | "trust">(""); const j = jobs.value["recomp:" + id], close = () => { recompAt.value = null; }, was = useRef(false);
  const load = () => call<Detail>("recomp.details", { id }).then(setD).catch((e) => setErr(e.message)); useEffect(() => { load(); wantRecomp(id); }, [id, j?.stage === "done", sub === ""]);
  // Straight on to setup once the download the player asked for here is in.
  useEffect(() => { if (active(j)) was.current = true; else if (was.current && j?.stage === "done") { was.current = false; call<State>("recomp.state", { id }).then((s) => { if (s.missing) { close(); recompSetup.value = { id }; } }).catch(() => {}); } }, [j?.stage]);
  const r = d?.item, entry = d?.entry ? byId.value.get(d.entry) : undefined, install = (tag?: string) => { setSub(""); call("recomp.install", { id, tag }).catch(fail); }, update = d?.state && !d.state.theirs && d.tag && d.tag !== d.state.tag, own = r?.owned ? byId.value.get(r.owned) : undefined;
  if (sub === "older") return <Older id={id} now={d?.state?.tag} onPick={install} onClose={() => setSub("")} />;
  if (sub === "gone") return <Gone id={id} name={d!.item.name} theirs={!!d!.state?.theirs} onClose={() => setSub("")} />;
  if (sub === "care" && d?.state) return <Care id={id} s={d.state} onClose={() => setSub("")} />;
  if (sub === "trust") return <Ask title={`Install ${r!.name}?`} body={`It's published by ${d!.repo.split("/")[0]} on GitHub, and the automatic scan of this release ${d!.scan === "pending" ? "hasn't finished" : "found something worth a second look"}. Like any Windows program, it can do anything on this PC. Only go on if you trust it.`} yes="I trust it, install" onClose={() => setSub("")} onYes={() => install()} />;
  const pic = recompArt.value[id], web = () => { close(); call("browser", { url: "https://github.com/" + d!.repo }).catch(fail); }, refused = !!d?.keys && !d.state;
  return <Sheet label={r?.name ?? "Recomp"} page onClose={close} left={active(j) ? say("You can leave. It finishes on its own.") : undefined} behind={<Behind src={art(pic)} />}>{err ? <p class="lead">{err}</p> : !d || !r ? <Bulbs /> : <>
    <header><span class="src"><PlatformIcon id={r.system ?? r.origin ?? "pc"} />{cameFrom(r)}</span><h1 translate={false} data-long={sized(r.game)}>{r.game}</h1>{(r.name !== r.game || r.author) && <p class="meta"><span>{[r.name !== r.game ? r.name : null, r.author && say("by {0}").replace("{0}", r.author)].filter(Boolean).join(", ")}</span></p>}
      {(r.blurb || d.description || d.about) && <p class="lead">{brief(r.blurb ?? d.description ?? d.about!)}</p>}{d.status && d.status !== "active" && <p class="needs bad">{d.note ?? "This project is no longer being worked on."}</p>}{!active(j) && j?.error && j.error !== "Cancelled" && <p class="needs bad">{j.error}</p>}{refused && <p class="needs">{r.system?.startsWith("nintendo_switch") ? "Universal doesn't install anything for Switch games." : "This one needs keys from a console, which Universal doesn't handle."}</p>}
      <div class="gos" data-row key={active(j) ? "busy" : "ready"}>{active(j) ? <><Now j={j} /><button class="go" data-f onClick={() => call("recomp.cancel", { id })}>Cancel</button></>
        : d.state ? <><button class="go main" data-f data-auto onClick={() => { close(); if (d.state!.missing) recompSetup.value = { id }; else if (entry) launch(entry); }}><i class="fi">{d.state.missing ? "\uE713" : "\uF5B0"}</i>{d.state.missing ? "Finish setting it up" : "Play"}</button>{update && <button class="go" data-f onClick={() => install()}>{`Update to ${d.version ?? d.tag}`}</button>}<button class="go" data-f onClick={() => setSub("care")}>Settings and saves</button></>
          : !refused && <button class="go main" data-f data-auto onClick={() => (d.scan === "green" || d.reviewed ? install() : setSub("trust"))}><i class="fi">{"\uE896"}</i>Install</button>}{d.repo && <button class="go" data-f data-auto={refused ? "" : undefined} onClick={web}>Project page</button>}</div></header>
    {!d.state && <section class="need" data-block><h2>You'll need</h2><p><i class="fi">{own ? "\uE73E" : "\uE946"}</i><span>{own ? <>{say("Your own copy of the game. It's here:")} <span translate={false}>{own.name}</span></> : <>{d.needs ?? say("Your own copy of {0}").replace("{0}", r.game)}. <span>Universal doesn't provide it.</span></>}</span></p>{r.size && <p><i class="fi">{"\uEDA2"}</i><span>{say("{0} of space").replace("{0}", r.size)}</span></p>}{!refused && <p><i class="fi">{"\uE713"}</i><span>{r.easy ? "Universal sets it up with your copy" : "It may ask for your copy of the game when it starts"}</span></p>}</section>}
    <Facts of={[["Version", (d.version ?? d.tag)?.replace(/^version\s*/i, "")], ["Released", r.released && new Date(r.released).toLocaleDateString(undefined, { year: "numeric", month: "long", day: "numeric" })], ["Downloads", r.downloads ? r.downloads.toLocaleString() : ""], ["Runs on", d.minimum]]} />
    {(d.description || d.about) && <button class="say" data-f>{d.description ?? d.about}{d.features.length > 0 && <small>{d.features.slice(0, 8).join(", ")}</small>}</button>}
    <div class="under">{entry && !active(j) && <Item title="About this game" onClick={() => { close(); page.value = entry.id; }} />}{own && <Item title="Your own copy" note={<span translate={false}>{own.name}</span>} onClick={() => { close(); page.value = own.id; }} />}
      {d.others.length > 0 && <><h2>Other versions of this game</h2>{d.others.map((o) => <Item key={o.id} title={<span translate={false}>{o.name}</span>} note={o.blurb} value={o.installed ? "Installed" : undefined} onClick={() => { recompAt.value = o.id; }} />)}</>}
      {!active(j) && !d.keys && !d.state?.theirs && <Item title={d.state ? "Go back to an older version" : "Get an older version"} onClick={() => setSub("older")} />}{d.state && <Item danger title={d.state.theirs ? "Remove from library" : "Uninstall"} onClick={() => setSub("gone")} />}{d.state?.theirs && <p class="lead">RecompLauncher installed this one and keeps it up to date.</p>}<p class="lead">Listed by RecompLauncher's open catalog</p></div></>}
  </Sheet>;
}
/** The first sentence or two. The whole text is further down. */
export const brief = (t: string) => { const s = t.replace(/\s+/g, " ").trim(); if (s.length <= 170) return s; const cut = s.slice(0, 170), end = cut.lastIndexOf(". "); return end > 60 ? cut.slice(0, end + 1) : cut.slice(0, cut.lastIndexOf(" ")).replace(/[,;:]$/, "") + "…"; };
function Older({ id, now, onPick, onClose }: { id: string; now?: string; onPick: (t: string) => void; onClose: () => void }) {
  const [l, setL] = useState<{ tag: string; name: string; date: string; prerelease: boolean }[] | null>(null), [err, setErr] = useState(""); useEffect(() => { call("recomp.versions", { id }).then(setL).catch((e) => setErr(e.message)); }, []);
  return <Sheet key="older" label="Versions" side onClose={onClose}><h1>Versions</h1>{err && <p class="lead">{err}</p>}{!l ? !err && <Bulbs /> : l.length ? l.map((r, i) => <Item key={r.tag} auto={i === 0} title={r.name || r.tag} note={new Date(r.date).toLocaleDateString()} value={r.tag === now ? "✓" : r.prerelease ? "Test version" : undefined} onClick={() => onPick(r.tag)} />) : <p class="lead">No other version has a Windows download.</p>}</Sheet>;
}
export const Gone = ({ id, name, theirs, onClose }: { id: string; name: string; theirs: boolean; onClose: () => void }) => <Ask title={theirs ? `Remove ${name}?` : `Uninstall ${name}?`} body={theirs ? "It leaves this library. RecompLauncher keeps the game itself." : "Its folder goes to the Recycle Bin. A copy of your saves is kept, and your own copy of the game isn't touched."} yes={theirs ? "Remove" : "Uninstall"} danger pic={art(recompArt.value[id])} onClose={onClose} onYes={() => { call("recomp.uninstall", { id }).then(() => { recompAt.value = null; page.value = null; toast(theirs ? `Removed ${name}` : `${name} was moved to the Recycle Bin`); }).catch(fail); }} />;

interface Tools { dir?: string; programs: { path: string; name: string; main: boolean }[]; version?: string; latest?: string; update: boolean; by: "universal" | "launcher" | "store" | "none"; launcher?: string; store?: string }
/** Settings, saves, updates, folders and setup for one recomp. One Universal didn't install may have no id, and then only its folder is known. */
export function Care({ id, e, game, s: seed, onClose, onExit }: { id?: string; e?: Entry; game?: string; s?: State; onClose: () => void; onExit?: () => void }) {
  const [t, setT] = useState<Tools | null>(null), key = e?.id ?? [...byId.value.values()].find((x) => x.recomp === id && (!game || x.tile === game))?.id; useEffect(() => { if (key) call<Tools>("recomp.tools", { id: key }).then(setT).catch(() => {}); else setT({ programs: [], update: false, by: "none" }); }, [key]);
  const [s, setS] = useState<State | null>(seed ?? null), [sub, setSub] = useState<"" | "settings" | "saves">(""), [sure, setSure] = useState<{ id: string; label: string } | null>(null);
  useEffect(() => { if (id) call<State>("recomp.state", { id, game }).then(setS).catch(fail); }, []);
  const out = () => { (onExit ?? onClose)(); recompAt.value = null; }, run = (path: string) => { out(); call("recomp.run", { id: key, path }).catch(fail); };
  if (sub === "settings") return <Tune id={id!} onClose={() => setSub("")} />; if (sub === "saves") return <Saves id={id!} game={game} onClose={() => setSub("")} />;
  const act = (a: string) => call<string | null>("recomp.act", { id, action: a }).then((p) => { if (p) { out(); page.value = null; jumpTo.value = p; screen.value = { name: "files" }; } else toast("Cleared"); }).catch(fail);
  if (sure) return <Ask title={`${sure.label}?`} body="What's in that folder goes to the Recycle Bin." yes={sure.label} danger onClose={() => setSure(null)} onYes={() => act(sure.id)} />;
  return <Sheet key="care" label="Recomp" side onClose={onClose}><h1 translate={false}>{s?.name ?? e?.name ?? "Recomp"}</h1>{id && !s || !t ? <Bulbs /> : <>{s && <>
    {s.settings > 0 && <Item auto title="Settings" note="Picture, sound and controls" onClick={() => setSub("settings")} />}
    {!s.own && <Item title="Setup" note={s.missing ? "Not finished" : "Your copy of the game and how it's built"} onClick={() => { out(); recompSetup.value = { id: id!, game }; }} />}
    {s.saves && <Item title="Saves" note="Copied each time you stop playing" onClick={() => setSub("saves")} />}</>}
    {t.by !== "none" && <Item auto={!s || !s.settings} title={t.update ? say("Update to {0}").replace("{0}", t.latest!) : "Updates"} value={t.update ? undefined : t.latest ? "Up to date" : undefined} note={<Upkeep t={t} />} disabled={!t.update && t.by === "universal"} onClick={() => { if (t.by === "universal") { onClose(); recompAt.value = id!; call("recomp.install", { id }).catch(fail); } else if (t.by === "launcher" && t.launcher) run(t.launcher); else if (t.store) { out(); page.value = null; recompAt.value = t.store; } }} />}
    {t.programs.length > 0 && <h2>Its own programs</h2>}{t.programs.map((p, i) => <Item key={p.path} auto={!s && t.by === "none" && i === 0} title={<span translate={false}>{p.name}</span>} note={p.main ? "The game's program by itself. Many have a launcher or a settings menu." : "Came with the game"} onClick={() => run(p.path)} />)}
    <h2>Folders</h2>{t.dir && <Item title="Install folder" onClick={() => { out(); page.value = null; jumpTo.value = t.dir!; screen.value = { name: "files" }; }} />}{s?.actions?.map((a) => <Item key={a.id} title={a.label} note={a.help} onClick={() => (a.clear ? setSure(a) : act(a.id))} />)}
    {s?.own && <p class="lead">This one has its own menus for settings and setup. They open when it starts.</p>}</>}</Sheet>;
}
const Upkeep = ({ t }: { t: Tools }) => <>{t.version && <span translate={false}>{t.version}. </span>}{t.by === "launcher" ? t.launcher ? "RecompLauncher keeps this one up to date. Opens it." : "RecompLauncher keeps this one up to date." : t.by === "store" ? "Opens its page in the store" : t.update ? "Your saves and settings stay" : "Checked once a day"}</>;
function Tune({ id, onClose }: { id: string; onClose: () => void }) {
  const [l, setL] = useState<Opt[] | null>(null), [group, setGroup] = useState<string | null>(null), later = useRef(0); useEffect(() => { call<Opt[]>("recomp.settings", { id }).then(setL).catch(fail); }, []);
  const set = (setting: string, p: { choice?: number; value?: number }) => call<Opt[]>("recomp.set", { id, setting, ...p }).then(setL).catch(fail);
  const slide = (o: Opt, value: number) => { setL(l!.map((x) => (x.id === o.id ? { ...x, value, text: String(value) } : x))); clearTimeout(later.current); later.current = window.setTimeout(() => set(o.id, { value }), 350); };
  const row = (o: Opt) => o.choices ? (o.choices.length === 2 && /^(on|off|yes|no|enabled|disabled)$/i.test(o.choices[0]) && o.pick! >= 0 ? <Toggle key={o.id} title={o.label} note={o.help} on={/^(on|yes|enabled)$/i.test(o.choices[o.pick!])} set={(v) => set(o.id, { choice: o.choices!.findIndex((c) => /^(on|yes|enabled)$/i.test(c) === v) })} /> : <Pick key={o.id} title={o.label} note={o.help} value={String(o.pick)} options={[...(o.pick! < 0 ? [["-1", o.raw ? `Its own: ${o.raw}` : "Its own"] as [string, string]] : []), ...o.choices.map((c, i) => [String(i), c] as [string, string])]} set={(v) => { if (Number(v) >= 0) set(o.id, { choice: Number(v) }); }} />)
    : <Stepper key={o.id} title={o.label} note={o.help} value={o.value!} min={o.min!} max={o.max!} step={o.step || 1} text={o.text!} set={(v) => slide(o, v)} />;
  const on = l?.filter((o) => o.on) ?? [], groups = [...new Set(on.map((o) => o.group ?? ""))], split = groups.length > 1 && on.length > 9;
  if (l && split && group !== null) return <Sheet key={"g" + group} label={group || "Settings"} side onClose={() => setGroup(null)}><h1>{group || "General"}</h1>{on.filter((o) => (o.group ?? "") === group).map(row)}</Sheet>;
  return <Sheet key="tune" label="Settings" side onClose={onClose}><h1>Settings</h1><p class="lead">Changes count from the next time it starts.</p>{!l ? <Bulbs /> : split ? groups.map((g) => <Item key={g} title={g || "General"} value={on.filter((o) => (o.group ?? "") === g).length} onClick={() => setGroup(g)} />) : on.map(row)}</Sheet>;
}
function Saves({ id, game, onClose }: { id: string; game?: string; onClose: () => void }) {
  const [l, setL] = useState<{ name: string; at: string; size: number }[] | null>(null), [pick, setPick] = useState<{ name: string; at: string } | null>(null); useEffect(() => { call("recomp.saves", { id, game }).then(setL).catch(fail); }, []);
  const at = (s: string) => new Date(s).toLocaleString(undefined, { weekday: "short", month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });
  if (pick) return <Ask title="Go back to these saves?" body={`From ${at(pick.at)}. The ones you have now are copied first, so you can undo this.`} yes="Go back" onClose={() => setPick(null)} onYes={() => { call("recomp.restore", { id, game, name: pick.name }).then(() => toast("Saves restored")).catch(fail); }} />;
  return <Sheet key="saves" label="Saves" side onClose={onClose}><h1>Saves</h1><p class="lead">The last ten copies are kept.</p>{!l ? <Bulbs /> : l.length ? l.map((s) => <Item key={s.name} title={at(s.at)} value={size(s.size)} onClick={() => setPick(s)} />) : <p class="lead">Nothing yet. Play it once and come back.</p>}</Sheet>;
}

/** The guided setup: which copy, which options, then build it and play. */
export function RecompSetup() { const x = recompSetup.value; return x ? <Setup key={x.id + (x.game ?? "")} {...x} /> : null; }
function Setup({ id, game, then }: { id: string; game?: string; then?: Entry }) {
  const [s, setS] = useState<State | null>(null), [pick, setPick] = useState<string | null>(null), [err, setErr] = useState(""), j = jobs.value["recomp:" + id], going = active(j), close = () => { recompSetup.value = null; }, built = useRef(false);
  const load = () => call<State>("recomp.state", { id, game }).then(setS).catch((e) => setErr(e.message)); useEffect(() => { load(); }, [id, j?.stage === "done", j?.error]);
  const play = () => { const e = then ?? [...byId.value.values()].find((x) => x.recomp === id && (!game || x.tile === game)); close(); if (e) launch(e); };
  useEffect(() => { if (built.current && j?.stage === "done") { built.current = false; sfx.done(); } }, [j?.stage]);
  const send = (input: string, path: string | null) => { setErr(""); call<State>("recomp.pick", { id, input, path, game }).then((x) => { setS(x); setPick(null); }).catch((e) => { setErr(e.message); setPick(null); sfx.bad(); }); };
  const build = () => { setErr(""); built.current = true; forget("recomp:" + id); call("recomp.build", { id, game }).catch((e) => setErr(e.message)); };
  if (pick && s) return <Choose key={pick} i={s.inputs!.find((x) => x.id === pick)!} start={s.copy} onPick={(p) => send(pick, p)} onClose={() => setPick(null)} />;
  const need = s?.inputs?.filter((i) => !i.optional && (!i.path || i.gone)) ?? [], bad = !going && (err || (j?.error && j.error !== "Cancelled" ? j.error : ""));
  const pic = art(recompArt.value[id]); useEffect(() => wantRecomp(id), [id]);
  return <Sheet key="setup" label="Set up" page onClose={close} hints={[["a", "Select"], ["b", going ? "Keep going in the background" : s?.missing === "" ? "Back" : "Later"]]}>{pic && <img class="hung" src={pic} alt="" />}
    <header class="short"><span class="src"><PlatformIcon id={s?.editions?.find((e) => e.on)?.system ?? s?.system ?? "pc"} />Rebuilt for PC</span><h1 translate={false} data-long={sized(s?.name ?? "")}>{s?.name ?? say("Setting up")}</h1></header>{!s ? <Bulbs /> : going ? <><p class="lead">You can go back and play something else while this runs.</p><Steps j={j} build={!!s.prepare} /><div class="gos" data-row><button class="go main" data-f data-auto onClick={close}>Keep going in the background</button><button class="go" data-f onClick={() => call("recomp.cancel", { id })}>Cancel</button></div></>
      : s.missing === "" && !bad ? <><p class="lead">It's ready.</p><Item auto title="Play" onClick={play} />{s.inputs?.map((i) => <InputRow key={i.id} i={i} onClick={() => setPick(i.id)} />)}{s.prepare?.options.map((o) => <Toggle key={o.id} title={o.label} note={o.note} on={o.on} set={(on) => call("recomp.option", { id, option: o.id, on }).then(load).catch(fail)} />)}{s.prepare && <Item title="Build it again" onClick={build} />}</>
        : <><p class="lead">{need.length ? "It's built from your own copy of the game, which stays where it is. Universal never supplies one." : "Everything it needs is here."}</p>{bad && <p class="needs bad">{bad}</p>}
          {s.editions && <Pick title="Version" value={s.editions.find((e) => e.on)?.id ?? ""} options={s.editions.map((e) => [e.id, e.console && s.editions!.some((x) => x.console !== e.console) ? `${e.name} (${e.console})` : e.name] as [string, string])} set={(edition) => call<State>("recomp.edition", { id, lead: s.lead, edition, game }).then(setS).catch(fail)} />}
          {s.inputs?.map((i, n) => <InputRow key={i.id} i={i} auto={need.length > 0 && need[0].id === i.id && n >= 0} onClick={() => setPick(i.id)} />)}
          {s.prepare?.options.map((o) => <Toggle key={o.id} title={o.label} note={o.note} on={o.on} set={(on) => call("recomp.option", { id, option: o.id, on }).then(load).catch(fail)} />)}
          <Item key="go" auto={!need.length} disabled={need.length > 0} title={s.prepare?.label ?? (s.missing === "prepare" ? "Build it" : "Finish")} note={need.length ? "Pick your copy first" : undefined} onClick={build} />
          <Item title="Start it without this" note="Uses the game's own setup screens" onClick={() => call("recomp.skip", { id }).then(play).catch(fail)} /></>}</Sheet>;
}
/** What's done, what's going on and what's left. */
function Steps({ j, build }: { j: Job; build: boolean }) {
  const all = ["queued", "finding", "downloading", "unpacking", "installing", "checking", "copying", "preparing"], [met, setMet] = useState<string[]>([]); useEffect(() => setMet((m) => (m.includes(j.stage) ? m : [...m, j.stage])), [j.stage]);
  const at = all.indexOf(j.stage), show = all.filter((x) => x === j.stage || met.includes(x) && x !== "queued" || x === "checking" || x === "preparing" && build), p = part(j);
  return <ol class="steps">{show.map((x) => { const i = all.indexOf(x), now = x === j.stage; return <li key={x} class={now ? "now" : i < at ? "did" : ""} aria-current={now ? "step" : undefined}><i /><b>{x === "downloading" ? "Downloading" : STAGES[x] ?? x}</b>{now && p !== null && <><span class="meter"><u style={{ width: p * 100 + "%" }} /></span><em>{Math.floor(p * 100)}%</em></>}{now && j.note && <small>{j.note}</small>}</li>; })}<li><i /><b>Ready to play</b></li></ol>;
}
const InputRow = ({ i, auto, onClick }: { i: Input; auto?: boolean; onClick: () => void }) => <Item auto={auto} title={i.label} note={i.path ? <>{file(i.path)}{i.gone ? ", which is gone now" : i.good ? ", a known good copy" : i.other ? <>. <span>Its name says it's a different version</span></> : ""}</> : i.help ?? undefined} value={i.path && !i.gone ? "✓" : i.optional ? "Optional" : "Choose"} onClick={onClick} />;
function Choose({ i, start, onPick, onClose }: { i: Input; start?: string; onPick: (p: string | null) => void; onClose: () => void }) {
  const [at, setAt] = useState<"" | "file" | "folder">(""), dir = (i.path ?? i.found[0]?.path ?? start)?.replace(/\\[^\\]+$/, "");
  if (at) return <PickPath title={i.label} folder={at === "folder"} start={dir} ext={i.ext.length ? new RegExp(`\\.(${[...i.ext, "zip", "7z", "rar"].join("|")})$`, "i") : undefined} onPick={onPick} onClose={() => setAt("")} />;
  return <Sheet key="choose" label={i.label} side onClose={onClose}><h1>{i.label}</h1>{i.help && <p class="lead">{i.help}</p>}{i.found.length > 0 && <h2>Found on this PC</h2>}{i.found.map((f, n) => <Item key={f.path} auto={n === 0} title={<span translate={false}>{f.name}</span>} note={f.other ? "Its name says it's a different version" : f.path.replace(/\\[^\\]+$/, "")} value={f.path === i.path ? "✓" : undefined} onClick={() => onPick(f.path)} />)}
    <h2>Somewhere else</h2>{!i.folder && <Item title="Choose a file" note={i.ext.length ? i.ext.map((x) => "." + x).join(", ") : undefined} onClick={() => setAt("file")} />}{(i.folder || i.either) && <Item title="Choose a folder" onClick={() => setAt("folder")} />}{i.path && <Item title="Don't use one" onClick={() => onPick(null)} />}</Sheet>;
}

/** On a game's page: its other life, on the console or on the PC. */
export function OtherLife({ e }: { e: Entry }) {
  const [l, setL] = useState<Brief[]>([]), [care, setCare] = useState(false); useEffect(() => { if (e.kind === "rom") call<Brief[]>("recomp.for", { id: e.id }).then(setL).catch(() => {}); }, [e.id]);
  const rom = e.kind === "port" && e.origin ? [...byId.value.values()].find((x) => x.kind === "rom" && x.system === e.origin && same(x.name, e.name) && !(e.game && x.game === e.game)) : undefined;
  const more = l.filter((r) => !(e.eds && r.installed)); if (e.kind === "rom") return more.length ? <section class="row" data-block><h2>Also rebuilt for PC</h2><div class="track" data-row data-scroll="x">{more.map((r) => <RecompTile key={r.id} r={r} />)}<span class="end" /></div></section> : null;
  if (e.kind !== "port") return null;
  return <section data-block><div class="chips" data-row>{e.installed && <button class="chip" data-f onClick={() => setCare(true)}>Recomp settings</button>}{e.recomp && <button class="chip" data-f onClick={() => { recompAt.value = e.recomp!; }}>About this recomp</button>}{rom && <button class="chip" data-f onClick={() => { page.value = rom.id; }}>The original on {sysById.value.get(rom.system!)?.name}</button>}</div>{care && <Care id={e.recomp} e={e} game={e.tile} onClose={() => setCare(false)} />}</section>;
}
const words = (s: string) => s.toLowerCase().replace(/\b(recomp(iled|ilation)?|pc port|port|the)\b/g, "").replace(/[^a-z0-9]/g, "");
const same = (a: string, b: string) => { const x = words(a), y = words(b); return x === y || (x.length > 6 && y.startsWith(x)) || (y.length > 6 && x.startsWith(y)); };
