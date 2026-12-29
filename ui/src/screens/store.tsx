import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call } from "../bridge";
import { focusFirst } from "../nav";
import { Ask, Bulbs, Case, Item, Row, Sheet, size } from "../components";
import { useColor } from "../themes";
import { art, byId, fail, forget, jobs, launch, noEmulator, screen, sysById, toast, type Job } from "../state";
import { Title } from "./library";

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

/** In a case like everything else you can own, or wide with a picture of it running. */
function Tile({ c, big, auto, tag }: { c: Item0; big?: boolean; auto?: boolean; tag?: string }) {
  const j = jobs.value[c.repo], got = installed.value.some((i) => i.repo === c.repo), p = pics.value[c.id], tint = useColor(art(p?.icon ?? p?.shot) ?? undefined);
  const state = active(j) ? stageText(j) : tag ?? (got ? "Installed" : (c.players ?? 1) > 1 ? `Up to ${c.players} players` : c.kind === "app" ? "App" : "Free");
  return <button class={`card pack ${big ? "wide" : "poster"}`} data-f data-auto={auto ? "" : undefined} aria-label={c.name} style={{ "--tint": tint ?? "var(--ink-3)" }} onClick={() => { viewing.value = c.repo; }}><span class="art">{p?.shot && <img class="shot" src={art(p.shot)} alt="" />}{!big && <Case kind={c.kind === "app" ? "App" : "Game"} tint={tint}>{p?.icon ? <img class="icon" src={art(p.icon)} alt="" /> : <strong translate={false}>{c.name}</strong>}</Case>}{big && <em translate={false}>{c.name}</em>}{active(j) && <i class="meter"><u style={{ width: (j.stage === "downloading" && j.total ? (j.done / j.total) * 100 : j.stage === "queued" ? 0 : 100) + "%" }} /></i>}</span><span class="name"><span translate={false}>{c.name}</span><small>{state}</small></span></button>;
}

export function Store() {
  useEffect(() => { loadCatalog().then(() => { if (installed.value.length) call("store.updates").then((u) => { updates.value = u; }).catch(() => {}); }).catch(fail); if (!Object.keys(pics.value).length) call("store.art").then((a) => { if (a) pics.value = a; }).catch(() => {}); }, []);
  const l = catalog.value, loaded = l.length > 0; useEffect(() => { if (loaded) focusFirst(undefined, ".pack[data-auto]"); }, [loaded]);
  const done = Object.values(jobs.value).filter((j) => j.stage === "done").length; useEffect(() => { loadCatalog().catch(() => {}); }, [done]);
  const top = l.filter((c) => c.featured && c.kind !== "emulator"), games = l.filter((c) => c.kind === "game" && !c.featured), fresh = updates.value.map((u) => ({ u, c: l.find((c) => c.repo === u.repo) })).filter((x) => x.c && (x.c.kind === "game" || x.c.kind === "app"));
  if (!loaded) return <><Title text="Store" /><Bulbs /></>;
  return <><Title text="Store" note="All free, tested, and ready for a controller" />
    <Row title="Good places to start">{top.map((c, i) => <Tile big auto={i === 0} key={c.id} c={c} />)}</Row>
    {fresh.length > 0 && <Row title="Updates ready">{fresh.map(({ u, c }) => <Tile key={u.repo} c={c!} tag={`${u.from} to ${u.to}`} />)}</Row>}
    <Row title="Play together">{games.filter((c) => (c.players ?? 1) > 1).map((c) => <Tile key={c.id} c={c} />)}</Row>
    <Row title="Play alone">{games.filter((c) => (c.players ?? 1) < 2).map((c) => <Tile key={c.id} c={c} />)}</Row>
    <Row title="For your TV">{l.filter((c) => c.kind === "app" && !c.featured).map((c) => <Tile key={c.id} c={c} />)}</Row>
    <section class="shelf"><Item title="Looking for console games rebuilt for PC?" note="Recomps has thousands, and sets them up with your own copies" onClick={() => { screen.value = { name: "recomps" }; }} /></section></>;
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
  if (gone) return <Ask title={`Uninstall ${d?.item?.name ?? got?.name}?`} body="Its folder goes to the Recycle Bin, including any saves kept inside it." yes="Uninstall" danger onClose={() => setGone(false)} onYes={() => { call("store.uninstall", { repo }).then(loadCatalog).then(() => toast("Moved to the Recycle Bin")).catch(fail); }} />;
  const update = got && d?.release && got.tag !== d.release.tag && new Date(d.release.date) > new Date(got.releaseDate);
  return <Sheet label={repo} side onClose={close}>{shot && <img class="storeshot" src={art(shot)} alt="" />}<p class="eyebrow">{(d?.item?.players ?? 1) > 1 ? `Up to ${d!.item!.players} players` : repo}</p><h1>{d?.item?.name ?? d?.info.name ?? repo.split("/")[1]}</h1>
    {err ? <p class="lead">{err}</p> : !d ? <Bulbs /> : <><p class="lead">{d.item?.about ?? d.info.about}</p>
      {d.item?.needs && <p class="needs"><b>You'll need</b> {d.item.needs}. Universal doesn't provide it.</p>}
      {active(j) ? <><div class="progress"><b>{stageText(j)}</b><i class="meter"><u style={{ width: (j.stage === "downloading" && j.total ? (j.done / j.total) * 100 : 100) + "%" }} /></i></div>{j.stage !== "installing" && <Item key="cancel" auto title="Cancel" onClick={() => call("store.cancel", { repo })} />}</> : <>
        {j?.error && j.error !== "Cancelled" && <p class="needs bad">{j.error}</p>}
        {entry && <Item key="open" auto title={entry.kind === "app" || entry.kind === "launcher" || entry.kind === "emulator" ? "Open" : "Play"} onClick={() => { close(); launch(entry); }} />}
        {d.release && d.asset ? (!got || update) && <Item auto={!entry} title={got ? `Update to ${d.release.tag}` : "Install"} note={`${d.asset.name}${d.asset.digest ? ", checksum verified on download" : ""}`} value={d.asset.size ? size(d.asset.size) : undefined} onClick={install} /> : <p class="needs">{d.release ? "The latest release has no Windows download." : "This project hasn't published any releases."}</p>}
        {got && <Item title="Uninstall" danger onClick={() => setGone(true)} />}</>}
      <Item key="page" title="Project page" note={`github.com/${repo}`} onClick={() => { close(); call("browser", { url: "https://github.com/" + repo }).catch(fail); }} />
      <p class="facts">{[`${d.info.stars.toLocaleString()} stars`, d.info.license && d.info.license !== "NOASSERTION" ? d.info.license + " license" : null, d.release ? `Released ${new Date(d.release.date).toLocaleDateString()}` : null].filter(Boolean).join("   ")}</p>
      {notes && <button class="notes" data-f><b>What's new in {d.release!.tag}</b>{"\n"}{notes}</button>}</>}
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
