import { useEffect, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { Ask, Bulbs, Field, Item, Pick, PickPath, Sheet, size, Toggle, usePad, Write } from "../components";
import { focusFirst } from "../nav";
import { sfx } from "../sfx";
import { fail, forget, jobs, screen, setSettings, settings, toast } from "../state";
import { say } from "../words";
import { jumpTo } from "./library";
import { doing } from "./news";

interface Drive { id: string; name: string; host?: string; kind?: string }
interface CloudFile { path: string; name: string; dir: boolean; size: number; when?: string; holds?: string }
interface Got { id: string; name: string; when: string; size: number; locked: boolean; trouble?: string; packed: boolean; at?: string; gone: boolean; busy: boolean }
type By = "name" | "size" | "new" | "old"; type Only = "" | "a" | "p" | "d";
const BY: [By, string][] = [["name", "Name"], ["size", "Largest first"], ["new", "Newest first"], ["old", "Oldest first"]], ONLY: [Only, string][] = [["", "Everything"], ["a", "Archives"], ["p", "Windows programs"], ["d", "Discs and cartridges"]];
const ARCHIVE = /\.(zip|7z|rar|r\d\d|(7z|zip|rar)\.\d{3})$/i, PROGRAM = /\.(exe|msi)$/i;
/** How the lists are shown, kept while Universal runs. */
let by: By = "name", only: Only = "";
const day = (s?: string) => (s ? new Date(s).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" }) : "");
interface Source { id: string; name: string; host: string }
interface Offer { id: string; name: string; from: string; size: number; seeders: number; when?: string }
interface Found { hits: { drive: string; from: string; file: CloudFile }[]; failed: string[]; all: boolean }
const SERVICES: [string, string][] = [["torbox", "TorBox"], ["realdebrid", "Real-Debrid"], ["premiumize", "Premiumize"], ["alldebrid", "AllDebrid"]];
/** The player's own storage and accounts, as part of the Stores settings. */
export function CloudDrives() {
  const [l, setL] = useState<Drive[]>([]), [add, setAdd] = useState(false), [find, setFind] = useState(false), [at, setAt] = useState<Drive | null>(null), load = () => call<Drive[]>("clouds").then(setL).catch(fail); useEffect(() => { load(); }, []);
  return <><h2>Your cloud storage</h2><p class="lead">Copy your own games from your cloud to this PC. Works with TorBox, Real-Debrid, Premiumize, AllDebrid, and anything with a WebDAV address, like Nextcloud or a NAS.</p>
    {l.length > 0 && <Item title="Search" note="By name, in your storage and your own search sources" onClick={() => setFind(true)} />}
    <Downloaded />
    <Sources have={l.some((d) => d.kind)} />
    {l.map((d) => <Item key={d.id} title={<span translate={false}>{d.name}</span>} note={d.host ? <span translate={false}>{d.host}</span> : "Connected"} onClick={() => setAt(d)} />)}<Item title="Connect storage" onClick={() => setAdd(true)} />
    {l.length > 0 && <><Toggle title="Unpack archives after downloading" note="ZIP, 7z and RAR, in one part or several. Arcade games stay packed." on={settings.value.cloudUnpack} set={(cloudUnpack) => setSettings({ cloudUnpack })} /><Toggle title="Delete archives once they're unpacked" on={settings.value.cloudTidy} set={(cloudTidy) => setSettings({ cloudTidy })} /></>}
    {add && <Choose have={l} onDone={load} onClose={() => setAdd(false)} />}{find && <Search drives={l} onClose={() => setFind(false)} />}{at && <Browse d={at} start="" onGone={load} onClose={() => setAt(null)} />}</>;
}
/** What came from the player's storage: unpack it, set it up, or clear it away. */
function Downloaded() {
  const [l, setL] = useState<Got[]>([]), [all, setAll] = useState(false), [one, setOne] = useState<string | null>(null), [ask, setAsk] = useState<"" | "password" | "setup" | "delete">(""), load = () => call<Got[]>("clouds.got").then(setL).catch(fail), done = Object.values(jobs.value).filter((j) => j.repo.startsWith("cloud:")).map((j) => j.stage + (j.error ?? "")).join();
  useEffect(() => { load(); }, [done]); if (!l.length) return null;
  const g = l.find((x) => x.id === one), j = g && jobs.value["cloud:unpack:" + g.id], busy = !!j && j.stage !== "done" && !j.error, what = (x: Got) => (x.gone ? "No longer on this PC" : x.locked ? "Needs a password" : x.trouble ? "Didn't unpack" : x.packed ? "Not unpacked" : undefined), leave = () => { setAsk(""); setOne(null); };
  const unpack = (password?: string) => { forget("cloud:unpack:" + g!.id); call("clouds.unpack", { id: g!.id, password }).then(load).catch(fail); };
  return <><Item title="Downloads from your storage" note="Unpack them, run a setup or delete them" value={String(l.length)} onClick={() => setAll(true)} />
    {all && !g && <Sheet key="all" label="Downloads from your storage" side onClose={() => setAll(false)}><h1>Downloads from your storage</h1>{l.map((x) => <Item key={x.id} title={<span translate={false}>{x.name}</span>} note={what(x) ?? <span translate={false}>{day(x.when)}</span>} value={<span translate={false}>{size(x.size)}</span>} onClick={() => setOne(x.id)} />)}</Sheet>}
    {all && g && ask === "setup" ? <Setups key="setup" g={g} onClose={() => setAsk("")} /> : all && g && <Sheet key={g.id + busy + g.packed} label={g.name} side onClose={leave}><h1 translate={false}>{g.name}</h1><p class="lead"><span translate={false}>{[day(g.when), size(g.size)].join(", ")}</span></p>{g.trouble && !busy && <p class="needs bad">{g.trouble}</p>}
      {busy ? <><p class="lead">{doing(j!)}</p><Item auto title="Cancel" onClick={() => call("clouds.cancel", { repo: j!.repo }).catch(fail)} /></> : <>
        {g.packed && <Item auto title={g.locked ? "Enter the password" : "Unpack"} onClick={() => (g.locked ? setAsk("password") : unpack())} />}
        {!g.gone && <Item title="Run a setup" note="Choose the program that installs the game" onClick={() => setAsk("setup")} />}
        {g.at && <Item title="Show in Files" onClick={() => { jumpTo.value = g.at!; screen.value = { name: "files" }; }} />}
        {!g.gone && <Item danger title="Delete the files" note="They go to the Recycle Bin. Your storage keeps its copy." onClick={() => setAsk("delete")} />}
        <Item title="Remove from this list" note="The files stay where they are" onClick={() => { const id = g.id; leave(); call("clouds.drop", { id }).then(load).catch(fail); }} /></>}</Sheet>}
    {g && ask === "password" && <Write title="Password for the archive" value="" placeholder="Password" yes="Unpack" onClose={() => setAsk("")} onSave={(p) => { if (p) unpack(p); }} />}
    {g && ask === "delete" && <Ask title={`Delete ${g.name}?`} body="Everything that was downloaded and unpacked goes to the Recycle Bin. If you installed a game from it, that stays." yes="Delete" danger onClose={() => setAsk("")} onYes={() => { const id = g.id; leave(); call("clouds.recycle", { id }).then(load).catch(fail); }} />}</>;
}
/** The player picks the program and sees who made it before it runs. */
function Setups({ g, onClose }: { g: Got; onClose: () => void }) {
  const [l, setL] = useState<{ path: string; name: string; size: number }[] | null>(null), [pick, setPick] = useState<{ path: string; name: string; by?: string | null } | null>(null); useEffect(() => { call<{ path: string; name: string; size: number }[]>("clouds.setups", { id: g.id }).then(setL).catch((e) => { fail(e); onClose(); }); }, []);
  const look = (x: { path: string; name: string }) => call<{ by: string | null }>("clouds.setup.by", { id: g.id, path: x.path }).then((r) => setPick({ ...x, by: r.by })).catch(fail);
  return <><Sheet label="Run a setup" side onClose={onClose}><h1>Run a setup</h1>{!l ? <Bulbs /> : l.length ? <><p class="lead">The likeliest one is first. A game that needs no setup can be added from Files.</p>{l.map((x, i) => <Item key={x.path} auto={i === 0} title={<span translate={false}>{x.name}</span>} value={<span translate={false}>{size(x.size)}</span>} onClick={() => look(x)} />)}</> : <p class="lead">There are no Windows programs in this download.</p>}</Sheet>
    {pick && <Ask title={`Run ${pick.name.split("\\").pop()}?`} body={pick.by ? `Signed by ${pick.by}` : "It isn't signed, so Windows can't tell who made it. Only run it if you trust where it came from."} more="Windows may ask for your permission. That question needs a mouse or keyboard." yes="Run it" danger={!pick.by} onClose={() => setPick(null)} onYes={() => call("clouds.setup", { id: g.id, path: pick.path }).then(onClose).catch(fail)} />}</>;
}
/** Searches the player brings along. Universal has none of its own. */
function Sources({ have }: { have: boolean }) {
  const [l, setL] = useState<Source[]>([]), [open, setOpen] = useState(false), [add, setAdd] = useState(false), [gone, setGone] = useState<Source | null>(null), load = () => call<Source[]>("sources").then(setL).catch(fail); useEffect(() => { load(); }, []);
  return <><Item title="Your search sources" note="Addresses you add yourself, from Prowlarr, Jackett or anything with Torznab" value={l.length ? String(l.length) : "None"} onClick={() => setOpen(true)} />
    {open && <Sheet label="Your search sources" side onClose={() => setOpen(false)}><h1>Your search sources</h1><p class="lead">Universal comes with none and doesn't check what they offer. Only get what you have the right to.</p>{!have && <p class="lead">What you find goes to your debrid account, so connect TorBox, Real-Debrid, Premiumize or AllDebrid as well.</p>}{l.map((s) => <Item key={s.id} title={<span translate={false}>{s.name}</span>} note={<span translate={false}>{s.host}</span>} value="Remove" onClick={() => setGone(s)} />)}<Item title="Add a source" onClick={() => setAdd(true)} /></Sheet>}
    {add && <AddSource onDone={load} onClose={() => setAdd(false)} />}{gone && <Ask title={`Remove ${gone.name}?`} body="You can add it again later." yes="Remove" onClose={() => setGone(null)} onYes={() => call("sources.remove", { id: gone.id }).then(load).catch(fail)} />}</>;
}
function AddSource({ onDone, onClose }: { onDone: () => void; onClose: () => void }) {
  const [url, setUrl] = useState(""), [key, setKey] = useState(""), [name, setName] = useState(""), [busy, setBusy] = useState(false), [wrong, setWrong] = useState("");
  const go = () => { if (busy) return; setBusy(true); setWrong(""); call("sources.add", { url, key, name }).then(() => { toast("Added"); onDone(); onClose(); }).catch((e) => { setWrong(e.message); setBusy(false); }); };
  return <Sheet label="Add a source" onClose={onClose}><h1>Add a source</h1><p class="lead">Copy the Torznab address and API key from your indexer manager. The key is kept encrypted on this PC.</p><Field auto value={url} set={setUrl} placeholder="Torznab address" onEnter={go} /><Field secret value={key} set={setKey} placeholder="API key" onEnter={go} /><Field value={name} set={setName} placeholder="Name to show (optional)" onEnter={go} />{wrong && <p class="needs bad">{wrong}</p>}<Item title={busy ? "Connecting" : "Add"} onClick={go} /></Sheet>;
}
/** Nothing goes to an account until the player says which. */
function Send({ o, drives, onClose }: { o: Offer; drives: Drive[]; onClose: () => void }) {
  const [busy, setBusy] = useState(false), to = drives.filter((d) => d.kind), go = (d: Drive) => { if (busy) return; setBusy(true); call("sources.get", { id: o.id, drive: d.id }).then(() => { sfx.done(); toast(`Added to ${d.name}. It's in your storage once it's ready there.`); onClose(); }).catch((e) => { setBusy(false); fail(e); }); };
  return <Sheet key={"send" + busy} label="Add to your account" onClose={onClose}><h1>Add to your account</h1><p class="lead"><span translate={false}>{[o.name, o.size > 0 ? size(o.size) : "", o.from].filter(Boolean).join(", ")}</span></p>{busy ? <Bulbs /> : to.length ? to.map((d, i) => <Item key={d.id} auto={i === 0} title={<span translate={false}>{d.name}</span>} onClick={() => go(d)} />) : <p class="lead">What you find goes to your debrid account, so connect TorBox, Real-Debrid, Premiumize or AllDebrid as well.</p>}<Item title="Cancel" onClick={onClose} /></Sheet>;
}
function Choose({ have, onDone, onClose }: { have: Drive[]; onDone: () => void; onClose: () => void }) {
  const [kind, setKind] = useState("");
  if (kind === "webdav") return <Connect key="webdav" onDone={onDone} onClose={onClose} />;
  if (kind === "premiumize") return <Write key="key" title="Premiumize key" value="" placeholder="API key" yes="Connect" onClose={() => setKind((k) => (k === "premiumize" ? "" : k))} onSave={(key) => { if (key) call("clouds.key", { kind, key }).then(() => { toast("Connected"); onDone(); onClose(); }).catch(fail); }} />;
  if (kind) return <SignIn key={kind} kind={kind} name={SERVICES.find((x) => x[0] === kind)![1]} onDone={onDone} onClose={onClose} />;
  return <Sheet key="which" label="Connect storage" onClose={onClose}><h1>Connect storage</h1>{SERVICES.map(([k, n], i) => <Item key={k} auto={i === 0} title={<span translate={false}>{n}</span>} note={k === "premiumize" ? "With the API key from your account page" : "With a code you approve on its website"} value={have.some((d) => d.kind === k) ? "Connected" : undefined} onClick={() => setKind(k)} />)}<Item title="WebDAV address" note="Nextcloud, Koofr, pCloud, a NAS and others" onClick={() => setKind("webdav")} /></Sheet>;
}
/** The service's own page asks for the code. Universal never sees the password. */
function SignIn({ kind, name, onDone, onClose }: { kind: string; name: string; onDone: () => void; onClose: () => void }) {
  const [c, setC] = useState<{ code: string; page: string; at: string } | null>(null), [late, setLate] = useState(false), start = () => { setC(null); setLate(false); call<{ code: string; page: string; at: string }>("clouds.signin", { kind }).then(setC).catch((e) => { fail(e); onClose(); }); };
  useEffect(() => { start(); const off = on("cloud", (ok: boolean) => { if (!ok) return setLate(true); sfx.done(); toast("Connected"); onDone(); onClose(); }); return () => { off(); call("clouds.signin.stop").catch(() => {}); }; }, []);
  if (late) return <Sheet key="late" label={name} onClose={onClose}><h1>That code ran out</h1><Item auto title="Get a new code" onClick={start} /><Item title="Cancel" onClick={onClose} /></Sheet>;
  return <Sheet key={c ? "code" : "wait"} label={name} onClose={onClose}><h1>{say("Sign in to {0}").replace("{0}", name)}</h1>{!c ? <Bulbs /> : <><p class="lead">{say("Open this page on your phone or here, and approve the code. Universal carries on by itself.")}</p><p class="signcode" translate={false}><b>{c.code}</b><small>{c.at.replace("https://", "").replace(/\/$/, "")}</small></p><Item auto title="Open the page here" onClick={() => call("clouds.signin.page", { url: c.page }).catch(fail)} /><Item title="Cancel" onClick={onClose} /></>}</Sheet>;
}
/** By name, through what's in the connected accounts and nowhere else. */
function Search({ drives, onClose }: { drives: Drive[]; onClose: () => void }) {
  const [q, setQ] = useState(""), [r, setR] = useState<Found | null>(null), [busy, setBusy] = useState(false), [open, setOpen] = useState<Found["hits"][0] | null>(null), d = open && drives.find((x) => x.id === open.drive);
  const [o, setO] = useState<{ offers: Offer[]; failed: string[] } | null>(null), [send, setSend] = useState<Offer | null>(null), [mine, setMine] = useState(0); useEffect(() => { call<Source[]>("sources").then((l) => setMine(l.length)).catch(fail); }, []);
  const go = () => { if (busy || !q.trim()) return; setBusy(true); setR(null); setO(null); const look = call<Found>("clouds.search", { q }).then((x) => { setR(x); if (x.hits.length) requestAnimationFrame(() => focusFirst(undefined, "[data-first]")); }).catch(fail), ask = mine ? call<{ offers: Offer[]; failed: string[] }>("sources.search", { q }).then(setO).catch(fail) : null; Promise.all([look, ask]).finally(() => setBusy(false)); };
  if (open && d) return open.file.dir ? <Browse key="in" d={d} start={open.file.path} onGone={onClose} onClose={() => setOpen(null)} /> : <Where key="where" d={d} f={open.file} onClose={() => setOpen(null)} />;
  return <><Sheet key="search" label="Search" side onClose={onClose}><h1>Search</h1><Field auto value={q} set={setQ} placeholder="Name of a game" onEnter={go} /><Item title="Search" onClick={go} />{r && <>{mine > 0 && <h2>In your storage</h2>}
    {r.failed.length > 0 && <p class="needs bad">{say("No answer from {0}.").replace("{0}", r.failed.join(", "))}</p>}{!r.hits.length && <p class="lead">Nothing in your storage has that name.</p>}{!r.all && <p class="lead">There was too much to look through, so some folders were left out.</p>}
    {r.hits.map((h, i) => <button class="item" key={h.drive + h.file.path} data-f data-first={i === 0 ? "" : undefined} onClick={() => setOpen(h)}><span><b translate={false}>{h.file.name}</b><small translate={false}>{h.from}</small></span><span class="value" translate={false}>{h.file.dir ? "›" : size(h.file.size)}</span></button>)}</>}
    {o && <><h2>From your sources</h2>{o.failed.length > 0 && <p class="needs bad">{say("No answer from {0}.").replace("{0}", o.failed.join(", "))}</p>}{!o.offers.length && <p class="lead">Your sources found nothing with that name.</p>}{o.offers.map((x) => <Item key={x.id} title={<span translate={false}>{x.name}</span>} note={<span translate={false}>{[x.from, day(x.when), `↑ ${x.seeders}`].filter(Boolean).join(" · ")}</span>} value={<span translate={false}>{x.size > 0 ? size(x.size) : ""}</span>} onClick={() => setSend(x)} />)}</>}{busy && <Bulbs />}</Sheet>
    {send && <Send o={send} drives={drives} onClose={() => setSend(null)} />}</>;
}
function Connect({ onDone, onClose }: { onDone: () => void; onClose: () => void }) {
  const [url, setUrl] = useState(""), [user, setUser] = useState(""), [password, setPassword] = useState(""), [name, setName] = useState(""), [busy, setBusy] = useState(false), [wrong, setWrong] = useState("");
  const go = () => { if (busy) return; setBusy(true); setWrong(""); call("clouds.add", { url, user, password, name }).then(() => { toast("Connected"); onDone(); onClose(); }).catch((e) => { setWrong(e.message); setBusy(false); }); };
  return <Sheet label="Connect storage" onClose={onClose}><h1>Connect storage</h1><p class="lead">The WebDAV address is in your service's settings. Many have you make a separate password for apps there. It's kept encrypted on this PC.</p>
    <Field auto value={url} set={setUrl} placeholder="WebDAV address" onEnter={go} /><Field value={user} set={setUser} placeholder="User name" onEnter={go} /><Field secret value={password} set={setPassword} placeholder="Password" onEnter={go} /><Field value={name} set={setName} placeholder="Name to show (optional)" onEnter={go} />{wrong && <p class="needs bad">{wrong}</p>}<Item title={busy ? "Connecting" : "Connect"} onClick={go} /></Sheet>;
}
function Browse({ d, start, onGone, onClose }: { d: Drive; start: string; onGone: () => void; onClose: () => void }) {
  const [path, setPath] = useState(start), [l, setL] = useState<CloudFile[] | null>(null), [err, setErr] = useState(""), [get, setGet] = useState<CloudFile | null>(null), [view, setView] = useState(false), [, again] = useState(0);
  const open = (p: string, fresh = false) => { setL(null); setErr(""); setPath(p); call<CloudFile[]>("clouds.list", { id: d.id, path: p, fresh }).then(setL).catch((e) => { setErr(e.message); setL([]); }); }; useEffect(() => { open(start); }, []);
  usePad((b) => { if (b === "x" && !get && !view && l) { sfx.select(); setView(true); return true; } if (b !== "b" || path === start || get || view) return false; sfx.back(); open(path.split("/").slice(0, -1).join("/")); return true; }, [path, get, view, l]);
  useEffect(() => { if (l) requestAnimationFrame(() => focusFirst(undefined, "[data-first]")); }, [l]);
  if (get) return <Where key="where" d={d} f={get} onClose={() => setGet(null)} />;
  // A folder nobody has looked into yet is shown, because it may have what's asked for.
  const seen = l?.filter((f) => !only || (f.dir ? f.holds === undefined || f.holds === null || f.holds.includes(only) : only === "a" ? ARCHIVE.test(f.name) : only === "p" ? PROGRAM.test(f.name) : f.holds === "d")), shownList = seen && (by === "name" ? seen : [...seen].sort((x, y) => (by === "size" ? y.size - x.size : !x.when || !y.when ? +!x.when - +!y.when : (by === "new" ? -1 : 1) * (Date.parse(x.when) - Date.parse(y.when)))));
  return <><Sheet key="files" label={d.name} side onClose={onClose} hints={[["a", "Open"], ["x", "Sort and filter"], ["b", path !== start ? "Up a folder" : "Close"]]}><h1 translate={false}>{path ? path.split("/").pop() : d.name}</h1>{err && <p class="needs bad">{err}</p>}{!l ? <Bulbs /> : <>
    {l.length > 0 && <Item title="Sort and filter" value={[BY, ONLY].map((o, i) => (i && !only ? "" : say(o.find((x) => x[0] === (i ? only : by))![1]))).filter(Boolean).join(", ")} onClick={() => setView(true)} />}
    {path && l.length > 0 && <Item title="Download this folder" note="With everything in it" onClick={() => setGet({ path, name: path.split("/").pop()!, dir: true, size: 0 })} />}
    {shownList!.map((f, i) => <button class="item" key={f.path} data-f data-first={i === 0 ? "" : undefined} onClick={() => (f.dir ? open(f.path) : setGet(f))}><span><b translate={false}>{f.name}</b>{f.when && <small translate={false}>{day(f.when)}</small>}</span><span class="value" translate={false}>{[f.size > 0 ? size(f.size) : "", f.dir ? "›" : ""].filter(Boolean).join("  ")}</span></button>)}{l.length > 0 && !shownList!.length && <p class="lead">Nothing here matches the filter.</p>}
    {!l.length && !err && <p class="lead">This folder is empty.</p>}{!path && <Item title="Disconnect" note="Games you've downloaded stay" onClick={() => call("clouds.remove", { id: d.id }).then(() => { onGone(); onClose(); }).catch(fail)} />}</>}</Sheet>
    {view && <Sheet key="view" label="Sort and filter" onClose={() => setView(false)}><h1>Sort and filter</h1><Pick title="Sort by" value={by} options={BY} set={(v) => { by = v; again((n) => n + 1); }} /><Pick title="Show" value={only} options={ONLY} set={(v) => { only = v; again((n) => n + 1); }} /><Item title="Load the list again" note="For something you've just added to your storage" onClick={() => { setView(false); open(path, true); }} /></Sheet>}</>;
}
/** Which console a file is for decides where it goes. Anything else can go in a folder of the player's choice. */
function Where({ d, f, onClose }: { d: Drive; f: CloudFile; onClose: () => void }) {
  const [l, setL] = useState<{ id: string; name: string }[] | null>(null), [pick, setPick] = useState(false), packed = f.dir || ARCHIVE.test(f.name), [unpack, setUnpack] = useState(settings.value.cloudUnpack); useEffect(() => { call("clouds.places").then(setL).catch(fail); }, []);
  const go = (to: object) => { forget(`cloud:${d.id}:${f.path}`); call<string>("clouds.get", { id: d.id, path: f.path, name: f.name, dir: f.dir, size: f.dir ? 0 : f.size, unpack: packed && unpack, ...to }).then(() => { toast("Downloading. Follow it in Notifications."); onClose(); }).catch(fail); };
  if (pick) return <PickPath title="Choose a folder" folder onPick={(to) => go({ to })} onClose={() => setPick(false)} />;
  return <Sheet label="Download to" side onClose={onClose}><h1>What is it for?</h1><p class="lead"><span translate={false}>{f.name}</span>{f.size > 0 && <span translate={false}>{`, ${size(f.size)}`}</span>}</p><p class="lead">{say("It goes in with your other games for that console.")}</p>{packed && <Toggle title="Unpack after downloading" on={unpack} set={setUnpack} />}<Item auto title="Choose a folder" note="For PC games and everything else" onClick={() => setPick(true)} />{!l ? <Bulbs /> : l.map((s) => <Item key={s.id} title={<span translate={false}>{s.name}</span>} onClick={() => go({ system: s.id })} />)}</Sheet>;
}
