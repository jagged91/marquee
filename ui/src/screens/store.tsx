import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call } from "../bridge";
import { focusFirst } from "../nav";
import { say } from "../words";
import { Ask, Bulbs, Doing, Facts, Item, Sheet, size } from "../components";
import { Behind, Deck, sized, type Spot } from "../deck";
import { PlatformIcon } from "../icons";
import { glyphSpot } from "./home";
import { brief } from "./recomps";
import { useColor } from "../themes";
import { playable, scene, useAside, art, byId, fail, forget, jobs, launch, noEmulator, screen, sysById, toast, type Job } from "../state";

interface Item0 { id: string; repo: string; name: string; kind: string; about: string; systems?: string[]; needs?: string; featured?: boolean; players?: number }
interface Found { repo: string; name: string; about?: string; stars: number; license?: string }
interface Inst { repo: string; tag: string; releaseDate: string; entryId?: string; name: string }
interface Detail { info: Found; item?: Item0; release?: { tag: string; name: string; date: string; notes: string }; asset?: { name: string; size: number; digest?: string } }
const catalog = signal<Item0[]>([]), installed = signal<Inst[]>([]), viewing = signal<string | null>(null), updates = signal<{ repo: string; name: string; from: string; to: string }[]>([]);
const pics = signal<Record<string, { icon?: string; shot?: string }>>({});
export async function loadCatalog() { const c = await call("store.catalog"); catalog.value = c.items; installed.value = c.installed; jobs.value = { ...jobs.value, ...Object.fromEntries(c.jobs.map((j: Job) => [j.repo, j])) }; }

const STAGE: Record<string, string> = { queued: "Waiting", finding: "Finding the latest version", unpacking: "Unpacking", installing: "Setting up", setup: "Follow the setup window" };
export const stageText = (j: Job) => (j.stage === "downloading" ? (j.total ? `Downloading, ${Math.floor((j.done / j.total) * 100)}%` : `Downloading, ${size(j.done)}`) : STAGE[j.stage] ?? j.stage);
const active = (j?: Job) => !!j && !j.error && j.stage !== "done";

const part = (j: Job) => (j.stage === "downloading" && j.total ? j.done / j.total : null);
/** A picture of it running, or its icon on its own color. */
function Face({ c }: { c: Item0 }) {
  const p = pics.value[c.id], j = jobs.value[c.repo], tint = useColor(art(p?.icon ?? p?.shot) ?? undefined);
  return <span class="wideface">{p?.shot ? <img src={art(p.shot)} alt="" /> : <span class="stand-in" style={{ "--tint": tint ?? "#4b5575" }}>{p?.icon ? <img class="icon" src={art(p.icon)} alt="" /> : <PlatformIcon id="pc" />}</span>}{active(j) && <i class="meter over"><u style={{ width: (part(j) ?? 0.1) * 100 + "%" }} /></i>}</span>;
}
const kindOf = (c?: Item0) => (c && (c.players ?? 1) > 1 ? say("Free, up to {0} players").replace("{0}", String(c.players)) : say(c?.kind === "app" ? "Free app" : "Free game"));
const itemSpot = (c: Item0, tag?: string): Spot => { const j = jobs.value[c.repo], got = installed.value.some((i) => i.repo === c.repo); return { id: c.id, name: c.name, caption: c.name, face: <Face c={c} />, icon: got && !tag ? "\uE76C" : "\uE896", go: "Open", from: <><PlatformIcon id="pc" />{kindOf(c)}</>, meta: active(j) ? stageText(j) : tag ?? (got ? "Installed" : brief(c.about)), look: () => { looking.value = c.id; }, act: () => { viewing.value = c.repo; } }; };
const looking = signal<string | null>(null);

export function Store() {
  useEffect(() => { loadCatalog().then(() => { if (installed.value.length) call("store.updates").then((u) => { updates.value = u; }).catch(() => {}); }).catch(fail); if (!Object.keys(pics.value).length) call("store.art").then((a) => { if (a) pics.value = a; }).catch(() => {}); }, []);
  const l = catalog.value, loaded = l.length > 0; useEffect(() => { if (loaded) focusFirst(undefined, "[data-auto]"); }, [loaded]);
  const done = Object.values(jobs.value).filter((j) => j.stage === "done").length; useEffect(() => { loadCatalog().catch(() => {}); }, [done]);
  const top = l.filter((c) => c.featured && c.kind !== "emulator"), games = l.filter((c) => c.kind === "game" && !c.featured), fresh = updates.value.map((u) => ({ u, c: l.find((c) => c.repo === u.repo) })).filter((x) => x.c && (x.c.kind === "game" || x.c.kind === "app"));
  const shot = looking.value ? pics.value[looking.value]?.shot : undefined; useEffect(() => { scene.value = art(shot) ?? null; }, [shot]); useEffect(() => () => { scene.value = null; looking.value = null; }, []);
  useAside(say("All free, tested and ready for a controller"));
  if (!loaded) return <div class="finding"><Bulbs /></div>;
  return <Deck shelves={[{ title: "Good places to start", wide: true, spots: top.map((c) => itemSpot(c)) }, { title: "Updates ready", wide: true, spots: fresh.map(({ u, c }) => itemSpot(c!, say("{0} to {1}").replace("{0}", u.from).replace("{1}", u.to))) },
    { title: "Play together", wide: true, spots: games.filter((c) => (c.players ?? 1) > 1).map((c) => itemSpot(c)) }, { title: "Play alone", wide: true, spots: games.filter((c) => (c.players ?? 1) < 2).map((c) => itemSpot(c)) }, { title: "For your TV", wide: true, spots: l.filter((c) => c.kind === "app" && !c.featured).map((c) => itemSpot(c)) },
    { title: "Console games, rebuilt for PC", spots: [glyphSpot("recomps", "Recomps", "\uE7FC", "Thousands, set up with your own copies", () => { screen.value = { name: "recomps" }; })] }]} />;
}

/** Emulators Universal brings along by itself. */
export function Engines() {
  const [l, setL] = useState<{ repo: string; name: string; needs?: string; systems: string[]; used: number; installed: boolean }[] | null>(null), [gone, setGone] = useState<string | null>(null);
  const load = () => { call("store.engines").then(setL).catch(fail); loadCatalog().then(() => call("store.updates")).then((u) => { updates.value = u; }).catch(() => {}); }; useEffect(load, []);
  const done = Object.values(jobs.value).filter((j) => j.stage === "done").length; useEffect(() => { if (done) load(); }, [done]); const get = (repo: string) => call("store.install", { repo }).catch(fail);
  if (!l) return null; const short = (s: string[]) => { const n = s.map((x) => sysById.value.get(x)?.short).filter(Boolean); return n.length > 6 ? `${n.slice(0, 5).join(", ")} and ${n.length - 5} more` : n.join(", "); }; const missing = l.filter((e) => e.used > 0 && !e.installed && !active(jobs.value[e.repo]));
  return <><h2>Built in</h2><p class="lead">Each one arrives the first time a game needs it, set up and ready.</p>{missing.length > 0 && <Item title="Get what your games need now" value={missing.length} onClick={() => missing.forEach((e) => get(e.repo))} />}
    {l.map((e) => { const j = jobs.value[e.repo], u = updates.value.find((x) => x.repo === e.repo); return <Item key={e.repo} title={e.name} note={short(e.systems) + (e.needs ? `. You need: ${e.needs}` : "")} value={active(j) ? stageText(j) : j?.error && !e.installed ? "Didn't install" : u ? "Update" : e.installed ? "Ready" : "When needed"} onClick={() => { if (active(j)) return; if (!e.installed || u) get(e.repo); else setGone(e.repo); }} />; })}
    {gone && <Ask title={`Remove ${l.find((e) => e.repo === gone)!.name}?`} body="It comes back when a game needs it. Saves are kept." yes="Remove" danger onClose={() => setGone(null)} onYes={() => call("store.uninstall", { repo: gone }).then(load).catch(fail)} />}</>;
}

const plain = (md: string) => md.replace(/```[\s\S]*?```/g, "").replace(/!\[[^\]]*\]\([^)]*\)/g, "").replace(/\[([^\]]+)\]\([^)]*\)/g, "$1").replace(/<[^>]+>/g, "").replace(/[*_`#>]+/g, "").replace(/https?:\/\/\S+/g, "").replace(/\n{3,}/g, "\n\n").trim();
export function StoreDetail() {
  const repo = viewing.value; return repo ? <Detail key={repo} repo={repo} /> : null;
}
function Detail({ repo }: { repo: string }) {
  const [d, setD] = useState<Detail | null>(null); const [err, setErr] = useState(""); const [gone, setGone] = useState(false);
  useEffect(() => { call<Detail>("store.details", { repo }).then(setD).catch((e) => setErr(e.message)); }, [repo]);
  const j = jobs.value[repo], got = installed.value.find((i) => i.repo === repo), entry = byId.value.get(j?.entryId ?? got?.entryId ?? ""); const close = () => { viewing.value = null; };
  const install = () => { call("store.install", { repo }).catch(fail); }; const notes = useMemo(() => plain(d?.release?.notes ?? "").slice(0, 1400), [d]), shot = d?.item && pics.value[d.item.id]?.shot;
  if (gone) return <Ask title={`Uninstall ${d?.item?.name ?? got?.name}?`} body="Its folder goes to the Recycle Bin, including any saves kept inside it." yes="Uninstall" danger pic={art(shot)} onClose={() => setGone(false)} onYes={() => { call("store.uninstall", { repo }).then(loadCatalog).then(() => toast("Moved to the Recycle Bin")).catch(fail); }} />;
  const update = got && d?.release && got.tag !== d.release.tag && new Date(d.release.date) > new Date(got.releaseDate);
  const name = d?.item?.name ?? d?.info.name ?? repo.split("/")[1];
  return <Sheet label={name} page onClose={close} left={active(j) ? say("You can leave. It finishes on its own.") : undefined} behind={<Behind src={art(shot)} />}>
    <header><span class="src"><PlatformIcon id="pc" />{kindOf(d?.item)}</span><h1 translate={false} data-long={sized(name)}>{name}</h1>{err ? <p class="lead">{err}</p> : !d ? <Bulbs /> : <><p class="lead">{d.item?.about ?? d.info.about}</p>
      {d.item?.needs && <p class="needs"><b>You'll need</b> {d.item.needs}. <span>Universal doesn't provide it.</span></p>}{!active(j) && j?.error && j.error !== "Cancelled" && <p class="needs bad">{j.error}</p>}{!active(j) && !(d.release && d.asset) && <p class="needs">{d.release ? "The latest release has no Windows download." : "This project hasn't published any releases."}</p>}
      <div class="gos" data-row key={active(j) ? "busy" : "ready"}>{active(j) ? <><Doing text={stageText(j).replace(/, \d+%$/, "")} part={part(j)} />{j.stage !== "installing" && <button class="go" data-f onClick={() => call("store.cancel", { repo })}>Cancel</button>}</> : <>
        {entry && <button class="go main" data-f data-auto onClick={() => { close(); launch(entry); }}><i class="fi">{playable(entry) ? "\uF5B0" : "\uE8A7"}</i>{playable(entry) ? "Play" : "Open"}</button>}
        {d.release && d.asset && (!got || update) && <button class={`go ${entry ? "" : "main"}`} data-f data-auto={entry ? undefined : ""} onClick={install}>{!entry && <i class="fi">{"\uE896"}</i>}{got ? `Update to ${d.release.tag}` : "Install"}</button>}{got && <button class="go" data-f onClick={() => setGone(true)}>Uninstall</button>}</>}
        <button class="go" data-f onClick={() => { close(); call("browser", { url: "https://github.com/" + repo }).catch(fail); }}>Project page</button></div></>}</header>
    {d && <><Facts of={[["Version", d.release?.tag], ["Released", d.release && new Date(d.release.date).toLocaleDateString(undefined, { year: "numeric", month: "long", day: "numeric" })], ["Size", d.asset?.size ? size(d.asset.size) : ""], ["License", d.info.license && d.info.license !== "NOASSERTION" ? d.info.license : ""], ["Stars on GitHub", d.info.stars.toLocaleString()], ["Download", d.asset?.digest ? "Checked against its checksum" : ""]]} />
      {notes && <button class="say" data-f translate={false}><b translate={undefined}>What's new</b>{"\n"}{notes}</button>}</>}
  </Sheet>;
}

/** A game had nothing to run on. Gets the right emulator and starts the game, or says why it can't. */
export function NoEmulator() {
  const n = noEmulator.value; const [best, setBest] = useState<Item0 | null | undefined>(undefined), [stage, setStage] = useState<"" | "going" | "failed">("");
  const j = best ? jobs.value[best.repo] : undefined; const close = () => { noEmulator.value = null; setBest(undefined); setStage(""); };
  const get = (it: Item0) => { setBest(it); setStage(""); forget(it.repo); call("store.install", { repo: it.repo }).then(() => setStage("going")).catch((e) => { fail(e); setStage("failed"); }); };
  useEffect(() => { if (!n) return; if (!catalog.value.length) loadCatalog().catch(fail); call<Item0 | null>("store.best", { system: n.system }).then((b) => (b ? get(b) : setBest(null))).catch((e) => { fail(e); setBest(null); }); }, [n]);
  useEffect(() => { if (!n || stage !== "going" || !j) return; if (j.stage === "done") { const e = n.entry; close(); launch(e); } else if (j.error) setStage("failed"); }, [j, stage]);
  if (!n || best === undefined) return null;
  const s = sysById.value.get(n.system)!;
  if (best === null) return <Sheet label="Emulator needed" onClose={close}><h1>No {s.short} emulator found</h1><p class="lead">{n.system === "nintendo_switch" ? "Universal doesn't install these. If one is on this PC in an unusual place, search every drive and it'll be picked up." : `There's no ${s.name} emulator in the store. If you have one on this PC, search every drive and it'll be picked up.`}</p><Item auto title="Search the whole PC" onClick={() => { close(); call("scan", { full: true }).then(() => toast("Searching. You can keep using Universal.")).catch(fail); }} /><Item title="Not now" onClick={close} /></Sheet>;
  const others = catalog.value.filter((c) => c.systems?.includes(n.system) && c.repo !== best.repo);
  if (stage === "failed") return <Sheet key="failed" label="Emulator needed" onClose={close}><h1 translate={false}>{best.name} didn't install</h1><p class="lead">{j?.error ?? "Something went wrong on the way."}</p><Item auto title="Try again" onClick={() => get(best)} />{others.map((o) => <Item key={o.id} title={`Use ${o.name} instead`} note={o.about} onClick={() => get(o)} />)}<Item title="Not now" onClick={close} /></Sheet>;
  return <Sheet key="going" label="Getting an emulator" onClose={close}><h1>Getting {best.name}</h1><p class="lead">{s.name} games need it. {n.entry.name} starts as soon as it's here.{best.needs ? ` You'll also need: ${best.needs}.` : ""}</p>
    <div class="progress"><b>{j ? stageText(j) : "Starting"}</b><i class="meter"><u style={{ width: (j?.stage === "downloading" && j.total ? (j.done / j.total) * 100 : j ? 100 : 0) + "%" }} /></i></div>
    <Item auto title="Keep going in the background" onClick={close} /><Item title="Cancel" onClick={() => { call("store.cancel", { repo: best.repo }).catch(fail); close(); }} /></Sheet>;
}
