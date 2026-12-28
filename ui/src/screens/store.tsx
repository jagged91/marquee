import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call } from "../bridge";
import { focusFirst } from "../nav";
import { Ask, Bulbs, Field, Item, Row, Sheet, size } from "../components";
import { byId, fail, jobs, launch, noEmulator, sysById, toast, type Job } from "../state";
import { Title } from "./library";

interface Item0 { id: string; repo: string; name: string; kind: string; about: string; systems?: string[]; needs?: string; featured?: boolean }
interface Found { repo: string; name: string; about?: string; stars: number; avatar?: string; license?: string; pushed?: string; language?: string }
interface Inst { repo: string; tag: string; entryId?: string; name: string }
interface Detail { info: Found; item?: Item0; release?: { tag: string; name: string; date: string; notes: string }; asset?: { name: string; size: number; digest?: string }; choices?: { name: string; size: number }[] }
const catalog = signal<Item0[]>([]), installed = signal<Inst[]>([]), viewing = signal<string | null>(null), updates = signal<{ repo: string; name: string; from: string; to: string }[]>([]);
export async function loadCatalog() { const c = await call("store.catalog"); catalog.value = c.items; installed.value = c.installed; jobs.value = { ...jobs.value, ...Object.fromEntries(c.jobs.map((j: Job) => [j.repo, j])) }; }

const STAGE: Record<string, string> = { queued: "Waiting", finding: "Finding the latest version", unpacking: "Unpacking", installing: "Setting up", setup: "Follow the setup window" };
export const stageText = (j: Job) => (j.stage === "downloading" ? (j.total ? `Downloading, ${Math.floor((j.done / j.total) * 100)}%` : `Downloading, ${size(j.done)}`) : STAGE[j.stage] ?? j.stage);
const active = (j?: Job) => !!j && !j.error && j.stage !== "done";
const hue = (s: string) => { let h = 7; for (const c of s) h = (h * 33 + c.charCodeAt(0)) >>> 0; return h % 360; };

function Tile({ repo, name, about, tag, stars, color, big, auto }: { auto?: boolean; repo: string; name: string; about?: string; tag?: string; stars?: number; color?: string; big?: boolean }) {
  const j = jobs.value[repo], got = installed.value.some((i) => i.repo === repo);
  return <button class={`pack ${big ? "big-pack" : ""}`} data-f data-auto={auto ? "" : undefined} style={{ "--tint": color ?? `hsl(${hue(name)} 32% 34%)` }} onClick={() => { viewing.value = repo; }}><strong data-long={name.length > 14 ? "" : undefined}>{name}</strong><p>{about ?? "No description"}</p><small>{active(j) ? stageText(j) : got ? "Installed" : stars !== undefined ? `${stars.toLocaleString()} stars` : tag}</small>{active(j) && <i class="meter"><u style={{ width: (j.stage === "downloading" && j.total ? (j.done / j.total) * 100 : j.stage === "queued" ? 0 : 100) + "%" }} /></i>}</button>;
}
const SHELVES: [string, string][] = [["recomp", "Recompiled games on GitHub"], ["decomp", "Decompilation projects"], ["opengames", "Open source games"], ["engines", "Classic games, new engines"], ["emulators", "More emulators"]];

function Shelf({ id, title }: { id: string; title: string }) {
  const [l, setL] = useState<Found[] | null>(null); const [err, setErr] = useState("");
  useEffect(() => { call("store.shelf", { id }).then(setL).catch((e) => setErr(e.message)); }, [id]);
  if (l && !l.length) return null;
  return <Row title={title} note={err || undefined}>{l?.map((r) => <Tile key={r.repo} repo={r.repo} name={r.name} about={r.about} stars={r.stars} />) ?? (!err && <Bulbs />)}</Row>;
}

export function Store() {
  const [q, setQ] = useState(""); const [hits, setHits] = useState<Found[] | null>(null); const [busy, setBusy] = useState(false); const [more, setMore] = useState(false);
  useEffect(() => { loadCatalog().catch(fail); if (installed.value.length) call("store.updates").then((u) => { updates.value = u; }).catch(() => {}); }, []);
  // The catalog arrives a moment after the page: start on a tile, not in the search box.
  const loaded = catalog.value.length > 0; useEffect(() => { if (loaded && !q) focusFirst(undefined, ".pack[data-auto]"); }, [loaded]);
  const done = Object.values(jobs.value).filter((j) => j.stage === "done").length; useEffect(() => { loadCatalog().catch(() => {}); }, [done]);
  const go = async () => { if (!q.trim()) { setHits(null); return; } setBusy(true); try { setHits(await call("store.search", { q: q.trim() })); } catch (e) { fail(e); } setBusy(false); };
  const by = (k: string) => catalog.value.filter((c) => c.kind === k); const sys = (c: Item0) => c.systems?.map((s) => sysById.value.get(s)?.short).filter(Boolean).slice(0, 3).join(", ");
  const color = (c: Item0) => (c.systems?.length ? sysById.value.get(c.systems[0])?.color : undefined);
  const local = q ? catalog.value.filter((c) => (c.name + " " + c.about).toLowerCase().includes(q.toLowerCase())) : [];
  return <><Title text="Store" note="Free software, straight from the people who make it" />
    <div class="chips" data-row><Field value={q} set={(v) => { setQ(v); if (!v) setHits(null); }} placeholder="Search GitHub, or enter owner/project" onEnter={go} /><button class="chip" data-f onClick={go}>Search</button>{hits && <button class="chip" data-f onClick={() => { setQ(""); setHits(null); }}>Clear</button>}</div>
    {busy && <Bulbs />}
    {(hits || local.length > 0) ? <section class="shelf"><h2>Results</h2><div class="packs">{local.map((c) => <Tile key={c.repo} repo={c.repo} name={c.name} about={c.about} tag={sys(c)} color={color(c)} />)}{hits?.filter((h) => !local.some((c) => c.repo.toLowerCase() === h.repo.toLowerCase())).map((r) => <Tile key={r.repo} repo={r.repo} name={r.name} about={r.about} stars={r.stars} />)}</div>{hits && !hits.length && !local.length && <p class="lead">GitHub has nothing matching that.</p>}</section> : <>
      {updates.value.length > 0 && <Row title="Updates ready">{updates.value.map((u) => <Tile key={u.repo} repo={u.repo} name={u.name} about={`${u.from} to ${u.to}`} tag="Update" />)}</Row>}
      <Row title="Good places to start">{catalog.value.filter((c) => c.featured).map((c, i) => <Tile big auto={i === 0} key={c.id} repo={c.repo} name={c.name} about={c.about} tag={sys(c) || c.needs} color={color(c)} />)}</Row>
      <Row title="Console games, rebuilt for PC">{by("port").map((c) => <Tile key={c.id} repo={c.repo} name={c.name} about={c.about} tag={c.needs} />)}</Row>
      <Row title="Emulators">{by("emulator").map((c) => <Tile key={c.id} repo={c.repo} name={c.name} about={c.about} tag={sys(c)} color={color(c)} />)}</Row>
      <Row title="Open source games">{by("game").map((c) => <Tile key={c.id} repo={c.repo} name={c.name} about={c.about} tag={c.needs ?? "Free"} />)}</Row>
      <Row title="Launchers and streaming">{[...by("launcher"), ...by("app")].map((c) => <Tile key={c.id} repo={c.repo} name={c.name} about={c.about} />)}</Row>
      {more ? SHELVES.map(([id, t]) => <Shelf key={id} id={id} title={t} />) : <button class="big ghost" data-f onClick={() => setMore(true)}>Browse more on GitHub</button>}
    </>}</>;
}

const plain = (md: string) => md.replace(/```[\s\S]*?```/g, "").replace(/!\[[^\]]*\]\([^)]*\)/g, "").replace(/\[([^\]]+)\]\([^)]*\)/g, "$1").replace(/<[^>]+>/g, "").replace(/[*_`#>]+/g, "").replace(/https?:\/\/\S+/g, "").replace(/\n{3,}/g, "\n\n").trim();
export function StoreDetail() {
  const repo = viewing.value; return repo ? <Detail key={repo} repo={repo} /> : null;
}
function Detail({ repo }: { repo: string }) {
  const [d, setD] = useState<Detail | null>(null); const [err, setErr] = useState(""); const [pick, setPick] = useState(false); const [sure, setSure] = useState<string | true | null>(null); const [gone, setGone] = useState(false);
  useEffect(() => { call<Detail>("store.details", { repo }).then(setD).catch((e) => setErr(e.message)); }, [repo]);
  const j = jobs.value[repo], got = installed.value.find((i) => i.repo === repo), entry = byId.value.get(j?.entryId ?? got?.entryId ?? ""); const close = () => { viewing.value = null; };
  const install = (asset?: string) => { setPick(false); setSure(null); call("store.install", { repo, asset }).catch(fail); };
  const ask = (asset?: string) => (d?.item ? install(asset) : setSure(asset ?? true)); const notes = useMemo(() => plain(d?.release?.notes ?? "").slice(0, 1400), [d]);
  if (pick) return <Sheet label="Downloads" onClose={() => setPick(false)}><h1>Choose a download</h1>{d!.choices!.map((c) => <Item key={c.name} title={c.name} value={size(c.size)} auto={c.name === d!.asset?.name} onClick={() => ask(c.name)} />)}</Sheet>;
  if (sure) return <Ask title={`Install ${d!.info.name}?`} body={`This project isn't in Marquee's reviewed list. It's published by ${repo.split("/")[0]} on GitHub and will be able to do anything a normal Windows program can. Only continue if you trust it.`} yes="I trust it, install" onClose={() => setSure(null)} onYes={() => install(sure === true ? undefined : sure)} />;
  if (gone) return <Ask title={`Uninstall ${d?.item?.name ?? got?.name}?`} body="Its folder goes to the Recycle Bin, including any saves kept inside it." yes="Uninstall" danger onClose={() => setGone(false)} onYes={() => { call("store.uninstall", { repo }).then(loadCatalog).then(() => toast("Moved to the Recycle Bin")).catch(fail); }} />;
  const update = got && d?.release && got.tag !== d.release.tag;
  return <Sheet label={repo} side onClose={close}><p class="eyebrow">{repo}</p><h1>{d?.item?.name ?? d?.info.name ?? repo.split("/")[1]}</h1>
    {err ? <p class="lead">{err}</p> : !d ? <Bulbs /> : <><p class="lead">{d.item?.about ?? d.info.about}</p>
      {d.item?.needs && <p class="needs"><b>You'll need</b> {d.item.needs}. Marquee doesn't provide it.</p>}
      {active(j) ? <><div class="progress"><b>{stageText(j)}</b><i class="meter"><u style={{ width: (j.stage === "downloading" && j.total ? (j.done / j.total) * 100 : 100) + "%" }} /></i></div>{j.stage !== "installing" && <Item key="cancel" auto title="Cancel" onClick={() => call("store.cancel", { repo })} />}</> : <>
        {j?.error && j.error !== "Cancelled" && <p class="needs bad">{j.error}</p>}
        {entry && <Item key="open" auto title={entry.kind === "app" || entry.kind === "launcher" || entry.kind === "emulator" ? "Open" : "Play"} onClick={() => { close(); launch(entry); }} />}
        {d.release && d.asset ? (!got || update) && <Item auto={!entry} title={got ? `Update to ${d.release.tag}` : "Install"} note={`${d.asset.name}${d.asset.digest ? ", checksum verified on download" : ""}`} value={d.asset.size ? size(d.asset.size) : undefined} onClick={() => ask()} /> : <p class="needs">{d.release ? "The latest release has no Windows download." : "This project hasn't published any releases."}</p>}
        {(d.choices?.length ?? 0) > 1 && <Item title="Other downloads" value={d.choices!.length} onClick={() => setPick(true)} />}
        {got && <Item title="Uninstall" danger onClick={() => setGone(true)} />}</>}
      <Item key="page" title="Project page" note={`github.com/${repo}`} onClick={() => { close(); call("browser", { url: "https://github.com/" + repo }).catch(fail); }} />
      <p class="facts">{[`${d.info.stars.toLocaleString()} stars`, d.info.license && d.info.license !== "NOASSERTION" ? d.info.license + " license" : null, d.release ? `Released ${new Date(d.release.date).toLocaleDateString()}` : null].filter(Boolean).join("   ")}</p>
      {notes && <button class="notes" data-f><b>What's new in {d.release!.tag}</b>{"\n"}{notes}</button>}</>}
  </Sheet>;
}

export function NoEmulator() {
  const n = noEmulator.value; useEffect(() => { if (n && !catalog.value.length) loadCatalog().catch(fail); }, [n]); if (!n) return null;
  if (n.system === "nintendo_switch") return <Sheet label="Emulator needed" onClose={() => { noEmulator.value = null; }}><h1>Marquee doesn't set up Switch emulators</h1><p class="lead">If one is already on this PC, search again from Settings and Marquee will start games with it.</p><Item auto title="OK" onClick={() => { noEmulator.value = null; }} /></Sheet>;
  const s = sysById.value.get(n.system)!, opts = catalog.value.filter((c) => c.systems?.includes(n.system)); const ra = catalog.value.find((c) => c.id === "retroarch"); if (ra && s.classic && !opts.includes(ra)) opts.unshift(ra);
  const close = () => { noEmulator.value = null; };
  return <Sheet label="Emulator needed" onClose={close}><h1>{s.name} games need an emulator</h1><p class="lead">Install one and {n.entry.name} will be ready to play.</p>{opts.map((o, i) => <Item key={o.id} auto={i === 0} title={o.name} note={o.about + (o.needs ? ` You'll need: ${o.needs}.` : "")} value="Install" onClick={() => { close(); call("store.install", { repo: o.repo }).then(() => toast(`Installing ${o.name}`)).catch(fail); }} />)}</Sheet>;
}
