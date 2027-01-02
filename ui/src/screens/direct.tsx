import { signal } from "@preact/signals";
import { useEffect, useRef, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { Ask, Bulbs, Item, PickPath, Sheet, size, sourceName, storeName, Toggle, Working } from "../components";
import { sfx } from "../sfx";
import { fail, jobs, setSettings, settings, toast, type Entry, type Job } from "../state";
import { qr } from "../qr";
import { say } from "../words";
import { loadClients, type Client } from "./clients";
import { stageText } from "./store";

/** Downloads that are followed here. Steam's are too once there's an account, but anything in Steam itself can start those. */
export const isDirect = (j: Job) => /^(direct|xbox):/.test(j.repo);
export const directStage = (j: Job) => (j.stage === "looking" ? "Asking the store" : stageText(j));
/** The download that's being looked at. */
export const getting = signal<string | null>(null);
interface Can { covers: boolean; on: boolean; can: boolean; app: boolean; to: string; by?: string; repo?: string; quiet?: boolean }
const named = (t: string, x: string) => say(t).replace("{0}", x);

/** "Install this?", with as much as is known about how that will go. */
export function GetGame({ e, onClose }: { e: Entry; onClose: () => void }) {
  const [c, setC] = useState<Can | null>(null), [n, setN] = useState<{ down: number; disk: number; free: number } | null>(null), [bad, setBad] = useState(""), [to, setTo] = useState(""), [pick, setPick] = useState(false), [sign, setSign] = useState(false);
  const store = storeName(e.source), look = () => call<Can>("direct.can", { id: e.id }).then((x) => { setC(x); setTo((t) => t || x.to); }).catch((x) => { fail(x); onClose(); });
  useEffect(() => { look(); }, []);
  const here = !!c?.on && c.can, turn = useRef(0);
  useEffect(() => { if (!here || !to || c!.quiet) return; const mine = ++turn.current; setBad(""); setN(null); call("direct.size", { id: e.id, to }).then((x) => { if (turn.current === mine) setN(x); }).catch((x) => { if (turn.current === mine) setBad(x.message); }); }, [here, to]);
  const there = () => { onClose(); call("entry.install", { id: e.id }).catch(fail); }, go = () => { onClose(); call("direct.get", { id: e.id, to }).then(() => toast("Downloading. Follow it in Notifications.")).catch(fail); };
  if (pick) return <PickPath title="Choose a folder" folder onPick={(p) => { setTo(p); setPick(false); }} onClose={() => setPick(false)} />;
  if (sign) return <SignInStore store={e.source} by={c?.by} onDone={() => { setSign(false); look(); }} onClose={() => setSign(false)} />;
  if (!c) return <Sheet key="wait" label="Install" onClose={onClose}><h1>Install {e.name}?</h1><Bulbs /></Sheet>;
  const job = c.repo ? jobs.value[c.repo] : undefined;
  if (job && !job.error && job.stage !== "done") return <Sheet key="busy" label="Install" onClose={onClose}><h1 translate={false}>{e.name}</h1><p class="lead">{directStage(job)}</p><Item auto title="Show the download" onClick={() => { onClose(); getting.value = job.repo; }} /><Item title="Close" onClick={onClose} /></Sheet>;
  if (!here) return <Sheet key="there" label="Install" onClose={onClose}><h1>Install {e.name}?</h1>
    {c.app ? <p class="lead">{sourceName(e)} opens and takes it from there. It joins your installed games by itself when it's done.</p> : <p class="lead">{named("{0}'s own app isn't on this PC. Sign in here and Summa installs its games without it.", store)}</p>}
    {c.app && <Item auto title="Install" onClick={there} />}{c.covers && !c.on && <Item auto={!c.app} title={c.app ? "Install it right here instead" : "Sign in"} note={c.app ? "Sign in once, and no other window opens again" : undefined} onClick={() => setSign(true)} />}<Item title="Not now" onClick={onClose} /></Sheet>;
  if (c.quiet) return <Sheet key="quiet" label="Install" onClose={onClose}><h1>Install {e.name}?</h1><p class="lead">Steam downloads it in the background, to its usual folder.</p><Item auto title="Install" onClick={go} /><Item title={<span translate={false}>{named("Use {0}'s own app instead", store)}</span>} onClick={there} /><Item title="Not now" onClick={onClose} /></Sheet>;
  const tight = !!n && n.free < n.disk;
  return <Sheet key="here" label="Install" onClose={onClose}><h1>Install {e.name}?</h1>
    {bad ? <p class="needs bad">{bad}</p> : <p class="lead" aria-live="polite">{n ? say("{0} to download, {1} once installed. {2} free.").replace("{0}", size(n.down)).replace("{1}", size(n.disk)).replace("{2}", size(n.free)) : say("Finding out how big it is")}</p>}{tight && <p class="needs bad">There isn't enough free space for it there.</p>}
    {!bad && !tight && <Item auto title="Install" onClick={go} />}<Item auto={tight} title="Install to" value={<span translate={false}>{to}</span>} onClick={() => setPick(true)} />{c.app && <Item auto={!!bad} title={<span translate={false}>{named("Use {0}'s own app instead", store)}</span>} onClick={there} />}<Item title="Not now" onClick={onClose} /></Sheet>;
}

/** A code for the phone's camera. */
export function Scan({ of }: { of: string }) {
  const m = qr(of), n = m.length + 8; return <svg viewBox={`0 0 ${n} ${n}`} role="img" aria-label={say("A code to scan with your phone")} shape-rendering="crispEdges"><rect width={n} height={n} fill="#fff" /><path fill="#000" d={m.flatMap((r, y) => r.map((on, x) => (on ? `M${x + 4} ${y + 4}h1v1h-1z` : ""))).join("")} /></svg>;
}
/** Steam and Amazon let a phone approve the sign-in. */
const phones = (store: string) => store === "steam" || store === "amazon";
interface Phone { show: string; code?: string; at?: string }

/** What it means, then the store's own page, then the wait for it. */
export function SignInStore({ store, by, onDone, onClose }: { store: string; by?: string; onDone: () => void; onClose: () => void }) {
  const [at, setAt] = useState<"" | "opening" | "waiting" | "games">(phones(store) ? "opening" : ""), [phone, setPhone] = useState<Phone | null>(null), [bad, setBad] = useState(""), name = storeName(store);
  useEffect(() => { const off = on("direct", (d: { store: string; ok?: boolean; busy?: boolean; show?: string; why?: string }) => { if (d.store !== store) return; if (d.show) return setPhone((p) => p && { ...p, show: d.show! }); if (d.busy) return setAt("games"); if (!d.ok) { setPhone(null); setAt(""); setBad(d.why ?? ""); return; } if (d.why) toast(d.why, true); else { sfx.done(); toast(named("Signed in to {0}", name)); } loadClients(); onDone(); }); if (phones(store)) go(); return off; }, []);
  const leave = () => { if (at !== "games") call("direct.stop").catch(() => {}); onClose(); };
  const go = (page = false) => { setBad(""); setPhone(null); setAt("opening"); call<Phone | null>("direct.signin", { store, page }).then((p) => { if (p) setPhone(p); setAt((a) => (a === "opening" ? "waiting" : a)); }).catch((e) => { setAt(""); setBad(e.message); }); };
  const about = store === "steam" ? say("Summa never sees your password, and the sign-in stays on this PC. Steam itself still downloads the games, in the background. Valve doesn't offer this officially, so Steam's own window takes over if it ever stops working.") : named("Summa never sees your password, and the sign-in stays on this PC. It works through {0}, an open-source helper the store doesn't support. Cloud saves don't sync this way.", by ?? "");
  if (at === "waiting" && phone) return <Sheet key="scan" label={name} onClose={leave}><h1 translate={false}>{named("Sign in to {0}", name)}</h1><p class="lead">{store === "steam" ? "Scan this with the Steam app on your phone: open Steam Guard there, then Scan a QR code." : "Scan this with your phone's camera and approve it on Amazon's page."} Summa carries on by itself.</p><div class="phonecode"><Scan of={phone.show} /><div>{phone.code && <p translate={false}>{say("Or type {0} at {1}.").replace("{0}", phone.code).replace("{1}", phone.at ?? "")}</p>}<p translate={false}>{about}</p></div></div>
    <Item auto title="Cancel" onClick={leave} /><Item title="Sign in on this PC instead" onClick={() => go(true)} /></Sheet>;
  if (at) return <Sheet key="wait" label={name} onClose={leave}><h1 translate={false}>{named("Sign in to {0}", name)}</h1><p class="lead">{at === "opening" ? phones(store) ? "Asking the store" : "Opening its sign-in page" : at === "games" ? "Getting your games" : "Sign in on the page that opened. Summa carries on by itself."}</p><Bulbs /><Item auto title={at === "games" ? "Keep going in the background" : "Cancel"} onClick={leave} /></Sheet>;
  return <Sheet key="start" label={name} onClose={leave}><h1 translate={false}>{named("Sign in to {0}", name)}</h1>{bad && <p class="needs bad">{bad}</p>}<p class="lead">You sign in once on the store's own page. After that its games download right here, and no other window opens.</p>
    <p class="lead" translate={false}>{about}</p><Item auto title={bad ? "Try again" : "Open the sign-in page"} onClick={() => go()} /><Item title="Not now" onClick={leave} /></Sheet>;
}

/** A game from Microsoft's store. Windows installs it, so there's nothing to sign in to. */
export function GetXbox({ id, name, big, how, onStore, onClose }: { id: string; name: string; big?: number; how: "pass" | "free" | "mine"; onStore: () => void; onClose: () => void }) {
  const [bad, setBad] = useState(""), [busy, setBusy] = useState(false), go = () => { setBad(""); setBusy(true); call("direct.xbox", { id }).then(() => { toast("Downloading. Follow it in Notifications."); onClose(); }).catch((e) => { setBad(e.message); setBusy(false); }); };
  if (busy) return <Sheet key="busy" label="Install" onClose={onClose}><h1>Install {name}?</h1><p class="lead">Asking the store</p><Bulbs /><Item auto title="Keep going in the background" onClick={onClose} /></Sheet>;
  return <Sheet key={bad ? "bad" : "ask"} label="Install" onClose={onClose}><h1>Install {name}?</h1>{bad ? <p class="needs bad">{bad}</p> : <p class="lead">{how === "pass" ? "It's part of PC Game Pass." : how === "free" ? "It's free, and joins the games on your account." : "This works once you've bought it. Nothing is ever bought from here."} Windows installs it with the account the Microsoft Store uses.</p>}{!bad && !!big && <p class="lead" translate={false}>{say("{0} to download.").replace("{0}", size(big))}</p>}
    {!bad && <Item auto title="Install" onClick={go} />}<Item auto={!!bad} title="Open the Microsoft Store" onClick={onStore} />{bad && <Item title="Try again" onClick={go} />}<Item title="Not now" onClick={onClose} /></Sheet>;
}

/** One download, for pausing it or calling it off. */
export function Getting() {
  const repo = getting.value, j = repo ? jobs.value[repo] : undefined, over = !j || !!j.error || j.stage === "done", [sure, setSure] = useState(false), [holds, setHolds] = useState<{ cancel: boolean } | null>(null), close = () => { getting.value = null; setSure(false); }; useEffect(() => { setHolds(null); if (repo) call("direct.holds", { repo }).then(setHolds).catch(() => {}); }, [repo]);
  useEffect(() => { if (repo && over) close(); }, [repo, over]); if (!repo || over) return null;
  const part = j!.total ? Math.min(1, j!.done / j!.total) : 0, still = j!.stage === "paused", act = (m: string) => call(m, { repo }).catch(fail);
  if (sure) return <Ask no="Keep downloading" title={`Cancel ${j!.name}?`} body="What has been downloaded of a new game is deleted. A game that's being updated stays as it is." yes="Cancel the download" danger onClose={() => setSure(false)} onYes={() => { act("direct.cancel"); close(); }} />;
  return <Sheet label={j!.name} onClose={close}><h1 translate={false}>{j!.name}</h1><div class="progress"><b>{directStage(j!)}</b><Working part={j!.total ? part : null} /></div>{j!.total > 0 && <p class="lead" translate={false}>{size(j!.done)} / {size(j!.total)}</p>}
    {(repo.startsWith("direct:") || j!.stage !== "looking") && <Item auto title={still ? "Resume" : "Pause"} note={still || !repo.startsWith("direct:") ? undefined : "It also pauses by itself while you play"} onClick={() => act(still ? "direct.resume" : "direct.pause")} />}{holds?.cancel && <Item title="Cancel the download" onClick={() => setSure(true)} />}<Item title="Close" onClick={close} /></Sheet>;
}

/** A store's sheet in Settings: signing in and out. */
export function DirectRow({ c }: { c: Client }) {
  const [sign, setSign] = useState(false), [off, setOff] = useState(false); if (!c.direct) return null;
  return <><Item title="Install its games right here" note={c.direct.on ? c.id === "steam" ? "Signed in. Steam works in the background." : "Signed in. Its own app isn't needed." : "Sign in once, and no other window opens again"} value={c.direct.on ? "Sign out" : "Sign in"} onClick={() => (c.direct!.on ? setOff(true) : setSign(true))} />
    {sign && <SignInStore store={c.id} by={c.direct.by} onDone={() => setSign(false)} onClose={() => setSign(false)} />}
    {off && <Ask title={named("Sign out of {0}?", storeName(c.id))} body={c.id === "steam" ? "Installed games stay. New ones install through Steam's own window." : "Installed games stay, but some may not start until you sign in again. New ones install through the store's own app."} yes="Sign out" onClose={() => setOff(false)} onYes={() => call("direct.signout", { store: c.id }).then(loadClients).catch(fail)} />}</>;
}
/** Where they go and whether they stay current, once there's an account. */
export function DirectSettings({ l }: { l: Client[] }) {
  const [to, setTo] = useState(""), [pick, setPick] = useState(false), any = l.some((c) => c.direct?.on && c.id !== "steam"); useEffect(() => { if (any) call<string>("direct.folder", {}).then(setTo).catch(fail); }, [any]); if (!any) return null;
  return <><h2>Games Summa installs</h2><p class="lead">From the stores you signed in to here. Other stores choose their own folder.</p><Item title="Install to" value={<span translate={false}>{to}</span>} onClick={() => setPick(true)} /><Toggle title="Keep them up to date" note="Looks once a day, never while you play" on={settings.value.directUpdates} set={(directUpdates) => setSettings({ directUpdates })} />
    {pick && <PickPath title="Choose a folder" folder onPick={(p) => { setPick(false); call<string>("direct.folder", { to: p }).then(setTo).catch(fail); }} onClose={() => setPick(false)} />}</>;
}
