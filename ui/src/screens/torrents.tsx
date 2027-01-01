import { signal } from "@preact/signals";
import { useEffect, useRef, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { Ask, Bulbs, Item, Pick, PickPath, Sheet, size, Toggle, Write } from "../components";
import { sfx } from "../sfx";
import { fail, forget, jobs, screen, setSettings, settings, toast } from "../state";
import { say } from "../words";
import { jumpTo } from "./library";

interface Account { id: string; name: string; kind: string }
interface Offer { id: string; name: string; size: number; to: string; via: string; accounts: Account[] }
export interface Got { id: string; name: string; when: string; size: number; locked: boolean; trouble?: string; set: boolean; packed: boolean; at: string; busy: boolean }
const SERVICES: [string, string][] = [["torbox", "TorBox"], ["realdebrid", "Real-Debrid"], ["premiumize", "Premiumize"], ["alldebrid", "AllDebrid"]];
const day = (s: string) => new Date(s).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" });
/** A torrent the browser came across, and the download that's being set up. */
export const offered = signal<Offer | null>(null), settingUp = signal<{ id: string; go: boolean } | null>(null);
/** What's been downloaded. Read again whenever a download ends. */
export const gotten = signal<Got[]>([]);
const load = () => call<Got[]>("got").then((l) => { gotten.value = l; }).catch(fail);
export function useGotten() { const ended = Object.values(jobs.value).filter((j) => j.repo.startsWith("torrent:")).map((j) => j.stage + (j.error ?? "")).join(); useEffect(() => { load(); }, [ended]); return gotten.value; }
/** Something else came up. The question is gone, and the browser stays where it is. */
export const dismissTorrents = () => { if (offered.value) { offered.value = null; call("torrent.leave", { back: false }).catch(() => {}); } settingUp.value = null; };
const DIRECT: [string, string, string] = ["", "This PC", "Straight from the people who share it. They can see your IP address, and you share what you have while it downloads."];
const ways = (l: Account[]): [string, string, string?][] => [DIRECT, ...l.map((a) => [a.id, a.name, "The service fetches it, and this PC downloads it from there."] as [string, string, string])];

/** Asked every time, because only the player can know whether they may have it. */
function Offered({ o }: { o: Offer }) {
  const [via, setVia] = useState(o.via), [to, setTo] = useState(o.to), [pick, setPick] = useState(false), [busy, setBusy] = useState(false);
  const leave = () => { offered.value = null; call("torrent.leave", { back: true }).catch(fail); };
  const go = () => { if (busy) return; setBusy(true); call("torrent.get", { id: o.id, drive: via, to }).then(() => { offered.value = null; toast("Downloading. Follow it in Notifications."); }).catch((e) => { setBusy(false); fail(e); }); };
  if (pick) return <PickPath title="Choose a folder" folder onPick={(p) => { setTo(p); setPick(false); }} onClose={() => setPick(false)} />;
  return <Sheet label="Download this torrent?" onClose={leave}><h1>Download this torrent?</h1><p class="lead"><span translate={false}>{[o.name, o.size > 0 ? size(o.size) : ""].filter(Boolean).join(", ")}</span></p>
    <p class="needs">Only download content you have a legal right to access, such as free software or backups of games you own. Downloading or sharing copyrighted content without permission is against the law in most countries. Universal can't check this for you.</p>
    <Item auto title="I have the right to it, download" onClick={go} /><Pick title="Download with" value={via} options={ways(o.accounts)} set={setVia} /><Item title="Save to" value={<span translate={false}>{to}</span>} onClick={() => setPick(true)} /><Item title="Cancel" onClick={leave} /></Sheet>;
}
/** One press does what there is to do: unpack it, then run its setup, or show its files when it has none. */
function SetUp({ id, go }: { id: string; go: boolean }) {
  const [g, setG] = useState<Got | null>(null), [ask, setAsk] = useState<"" | "password" | "setup" | "delete">(""), [first, setFirst] = useState<{ path: string; name: string; by: string | null } | null>(null), auto = useRef(go), gone = useRef(false);
  const close = () => { gone.current = true; settingUp.value = null; load(); }, j = jobs.value["torrent:unpack:" + id], busy = !!j && j.stage !== "done" && !j.error;
  const show = (x: Got) => { call("got.set", { id }).catch(fail); close(); jumpTo.value = x.at; screen.value = { name: "files" }; };
  const unpack = (password?: string) => { forget("torrent:unpack:" + id); setAsk(""); call("got.unpack", { id, password }).catch((e) => { auto.current = false; fail(e); }); };
  const run = (path: string) => call("got.setup", { id, name: g!.name, path }).then(() => { toast("The library looks for it once the setup is done."); close(); }).catch(fail);
  const next = async () => {
    const x = await call<Got>("got.one", { id }); if (gone.current) return; setG(x); if (!auto.current || x.busy) return;
    if (x.locked) return setAsk("password"); if (x.trouble) { auto.current = false; return; } if (x.packed) return unpack(); auto.current = false;
    const l = await call<{ path: string; name: string }[]>("got.setups", { id }); if (gone.current) return; if (!l.length) return show(x);
    if (/setup|install/i.test(l[0].name.split("\\").pop()!)) { const { by } = await call<{ by: string | null }>("got.setup.by", { id, path: l[0].path }); if (!gone.current) setFirst({ ...l[0], by }); }
  };
  useEffect(() => { next().catch((e) => { fail(e); close(); }); }, [busy]);
  if (!g) return null;
  if (ask === "setup") return <Setups key="setup" g={g} run={run} onClose={() => setAsk("")} />;
  return <><Sheet key={g.id + busy + g.packed} label={g.name} side onClose={close}><h1 translate={false}>{g.name}</h1><p class="lead"><span translate={false}>{[day(g.when), size(g.size)].join(", ")}</span></p>{g.trouble && !busy && <p class="needs bad">{g.trouble}</p>}
      {busy ? <><p class="lead">{j!.total ? `Unpacking, ${Math.floor((j!.done / j!.total) * 100)}%` : "Unpacking"}</p><Item auto title="Cancel" onClick={() => { auto.current = false; call("torrent.cancel", { repo: j!.repo }).catch(fail); }} /></> : <>
        {g.packed ? <Item auto title={g.locked ? "Enter the password" : "Unpack"} onClick={() => { auto.current = true; if (g.locked) setAsk("password"); else unpack(); }} /> : <Item auto title="Run a setup" note="Choose the program that installs the game" onClick={() => setAsk("setup")} />}
        <Item title="Show in Files" note="To install it yourself" onClick={() => show(g)} />
        <Item danger title="Delete the files" note="They go to the Recycle Bin" onClick={() => setAsk("delete")} />
        <Item title="Remove from this list" note="The files stay where they are" onClick={() => call("got.drop", { id }).then(close).catch(fail)} /></>}</Sheet>
    {ask === "password" && <Write title="Password for the archive" lead={g.trouble} value="" placeholder="Password" yes="Unpack" onClose={() => setAsk((a) => (a === "password" ? "" : a))} onSave={(p) => { if (p) { auto.current = true; unpack(p); } }} />}
    {first && <RunIt pick={first} run={run} onClose={() => setFirst(null)} />}
    {ask === "delete" && <Ask title={`Delete ${g.name}?`} body="Everything that was downloaded and unpacked goes to the Recycle Bin. If you installed a game from it, that stays." yes="Delete" danger onClose={() => setAsk("")} onYes={() => call("got.recycle", { id }).then(close).catch(fail)} />}</>;
}
export function Torrents() {
  useEffect(() => on("torrent", (o: Offer) => { settingUp.value = null; offered.value = o; }), []);
  return <>{offered.value && <Offered key={offered.value.id} o={offered.value} />}{settingUp.value && <SetUp key={settingUp.value.id} {...settingUp.value} />}</>;
}
/** Who made it is shown before anything runs. */
function RunIt({ pick, run, onClose }: { pick: { path: string; name: string; by?: string | null }; run: (path: string) => void; onClose: () => void }) {
  return <Ask title={`Run ${pick.name.split("\\").pop()}?`} body={pick.by ? `Signed by ${pick.by}` : "It isn't signed, so Windows can't tell who made it. Only run it if you trust where it came from."} more="Windows may ask for your permission. That question needs a mouse or keyboard." yes="Run it" danger={!pick.by} onClose={onClose} onYes={() => run(pick.path)} />;
}
/** The player picks the program and sees who made it before it runs. */
function Setups({ g, run, onClose }: { g: Got; run: (path: string) => void; onClose: () => void }) {
  const [l, setL] = useState<{ path: string; name: string; size: number }[] | null>(null), [pick, setPick] = useState<{ path: string; name: string; by?: string | null } | null>(null); useEffect(() => { call<{ path: string; name: string; size: number }[]>("got.setups", { id: g.id }).then(setL).catch((e) => { fail(e); onClose(); }); }, []);
  const look = (x: { path: string; name: string }) => call<{ by: string | null }>("got.setup.by", { id: g.id, path: x.path }).then((r) => setPick({ ...x, by: r.by })).catch(fail);
  return <><Sheet label="Run a setup" side onClose={onClose}><h1>Run a setup</h1>{!l ? <Bulbs /> : l.length ? <><p class="lead">The likeliest one is first. A game that needs no setup can be added from Files.</p>{l.map((x, i) => <Item key={x.path} auto={i === 0} title={<span translate={false}>{x.name}</span>} value={<span translate={false}>{size(x.size)}</span>} onClick={() => look(x)} />)}</> : <p class="lead">There are no Windows programs in this download.</p>}</Sheet>
    {pick && <RunIt pick={pick} run={run} onClose={() => setPick(null)} />}</>;
}
/** Part of the Stores settings. */
export function TorrentSettings() {
  const [s, setS] = useState<{ to: string; via: string; accounts: Account[] } | null>(null), [add, setAdd] = useState(false), [off, setOff] = useState<Account | null>(null), [pick, setPick] = useState(false), [all, setAll] = useState(false), l = useGotten(), read = () => call<{ to: string; via: string; accounts: Account[] }>("torrents").then(setS).catch(fail); useEffect(() => { read(); }, []);
  return <><h2>Torrent downloads</h2><p class="lead">Magnet links and torrent files you open in Universal's browser download here, by themselves or through a debrid account. Only download content you have a legal right to access.</p>
    {s && <><Pick title="Download with" value={s.via} options={ways(s.accounts)} set={(via) => { setS({ ...s, via }); call("torrents.via", { id: via }).catch(fail); }} /><Item title="Save to" value={<span translate={false}>{s.to}</span>} onClick={() => setPick(true)} />
      {s.accounts.map((a) => <Item key={a.id} title={<span translate={false}>{a.name}</span>} note="Connected" value="Disconnect" onClick={() => setOff(a)} />)}<Item title="Connect an account" note="TorBox, Real-Debrid, Premiumize or AllDebrid" onClick={() => setAdd(true)} /></>}
    <Toggle title="Delete archives once they're unpacked" on={settings.value.tidyArchives} set={(tidyArchives) => setSettings({ tidyArchives })} />
    {l.length > 0 && <Item title="Downloaded" note="Set them up or delete them" value={String(l.length)} onClick={() => setAll(true)} />}
    {add && <Choose have={s?.accounts ?? []} onDone={read} onClose={() => setAdd(false)} />}{pick && <PickPath title="Choose a folder" folder onPick={(path) => { setPick(false); call("torrents.to", { path }).then(read).catch(fail); }} onClose={() => setPick(false)} />}
    {off && <Ask title={`Disconnect ${off.name}?`} body="Downloads that are still on their way through it stop. Your account keeps what it has." yes="Disconnect" onClose={() => setOff(null)} onYes={() => call("accounts.remove", { id: off.id }).then(read).catch(fail)} />}
    {all && !settingUp.value && <Sheet label="Downloaded" side onClose={() => setAll(false)}><h1>Downloaded</h1>{l.map((x) => <Item key={x.id} title={<span translate={false}>{x.name}</span>} note={x.locked ? "Needs a password" : x.trouble ? "Didn't unpack" : x.set ? <span translate={false}>{day(x.when)}</span> : "Ready to set up"} value={<span translate={false}>{size(x.size)}</span>} onClick={() => { settingUp.value = { id: x.id, go: !x.set }; }} />)}</Sheet>}</>;
}
function Choose({ have, onDone, onClose }: { have: Account[]; onDone: () => void; onClose: () => void }) {
  const [kind, setKind] = useState("");
  if (kind === "premiumize") return <Write key="key" title="Premiumize key" value="" placeholder="API key" yes="Connect" onClose={() => setKind((k) => (k === "premiumize" ? "" : k))} onSave={(key) => { if (key) call("accounts.key", { kind, key }).then(() => { toast("Connected"); onDone(); onClose(); }).catch(fail); }} />;
  if (kind) return <SignIn key={kind} kind={kind} name={SERVICES.find((x) => x[0] === kind)![1]} onDone={onDone} onClose={onClose} />;
  return <Sheet key="which" label="Connect an account" onClose={onClose}><h1>Connect an account</h1>{SERVICES.map(([k, n], i) => <Item key={k} auto={i === 0} title={<span translate={false}>{n}</span>} note={k === "premiumize" ? "With the API key from your account page" : "With a code you approve on its website"} value={have.some((d) => d.kind === k) ? "Connected" : undefined} onClick={() => setKind(k)} />)}</Sheet>;
}
/** The service's own page asks for the code. Universal never sees the password. */
function SignIn({ kind, name, onDone, onClose }: { kind: string; name: string; onDone: () => void; onClose: () => void }) {
  const [c, setC] = useState<{ code: string; page: string; at: string } | null>(null), [late, setLate] = useState(false), start = () => { setC(null); setLate(false); call<{ code: string; page: string; at: string }>("accounts.signin", { kind }).then(setC).catch((e) => { fail(e); onClose(); }); };
  useEffect(() => { start(); const off = on("account", (ok: boolean) => { if (!ok) return setLate(true); sfx.done(); toast("Connected"); onDone(); onClose(); }); return () => { off(); call("accounts.signin.stop").catch(() => {}); }; }, []);
  if (late) return <Sheet key="late" label={name} onClose={onClose}><h1>That code ran out</h1><Item auto title="Get a new code" onClick={start} /><Item title="Cancel" onClick={onClose} /></Sheet>;
  return <Sheet key={c ? "code" : "wait"} label={name} onClose={onClose}><h1>{say("Sign in to {0}").replace("{0}", name)}</h1>{!c ? <Bulbs /> : <><p class="lead">{say("Open this page on your phone or here, and approve the code. Universal carries on by itself.")}</p><p class="signcode" translate={false}><b>{c.code}</b><small>{c.at.replace("https://", "").replace(/\/$/, "")}</small></p><Item auto title="Open the page here" onClick={() => call("accounts.signin.page", { url: c.page }).catch(fail)} /><Item title="Cancel" onClick={onClose} /></>}</Sheet>;
}
/** By name, through what's in the connected accounts and nowhere else. */
