import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Bulbs, Item, PickPath, Sheet } from "../components";
import { sfx } from "../sfx";
import { fail, launch, needing, sysById, type Entry, type Need } from "../state";
import { say } from "../words";

export interface Needs { list: Need[]; enough: boolean; one: boolean }
/** Files from the player's own console, picked one by one or found in a folder. The game starts once there's enough. */
export function NeedFiles({ entry: e, start, onClose }: { entry: Entry; start: boolean; onClose: () => void }) {
  const [n, setN] = useState<Needs | null>(null), [pick, setPick] = useState<Need | "folder" | null>(null), [ask, setAsk] = useState<Need | null>(null), [busy, setBusy] = useState(false), [bad, setBad] = useState(""), sys = sysById.value.get(e.system!);
  useEffect(() => { call<Needs>("needs", { id: e.id }).then(setN).catch((x) => { fail(x); onClose(); }); }, []);
  const work = <T,>(p: Promise<T>, then: (r: T) => void) => { setBusy(true); setBad(""); p.then((r) => { sfx.done(); then(r); }).catch((x) => { sfx.bad(); setBad(x.message); }).finally(() => setBusy(false)); };
  if (pick) return <PickPath key="pick" title={pick === "folder" ? "Choose a folder to look in" : say("Choose {0}").replace("{0}", say(pick.name))} folder={pick === "folder"} onClose={() => setPick(null)}
    onPick={(path) => (pick === "folder" ? work(call<{ found: number; now: Needs }>("needs.look", { id: e.id, path }), (r) => { setN(r.now); if (!r.found) setBad(say("None of these files are in that folder.")); }) : work(call<Needs>("needs.give", { id: e.id, need: pick.id, path }), setN))} />;
  const give = (need: string, path: string) => call<Needs>("needs.give", { id: e.id, need, path });
  if (ask) return <Sheet key="ask" label={ask.name} onClose={() => setAsk(null)}><h1>{say("Choose {0}").replace("{0}", say(ask.name))}</h1><h2>Found on this PC</h2>{ask.found!.map((p, i) => <Item key={p} auto={i === 0} title={<span translate={false}>{p.split("\\").pop()}</span>} note={<span translate={false}>{p.replace(/\\[^\\]+$/, "")}</span>} onClick={() => { setAsk(null); work(give(ask.id, p), setN); }} />)}<h2>Somewhere else</h2><Item title="Choose a file" onClick={() => { setAsk(null); setPick(ask); }} /></Sheet>;
  // One press takes everything that turned up. Where one file is enough, it takes one.
  const spare = n && !n.enough ? n.list.filter((x) => !x.have && x.found?.length) : [], takes = n?.one ? spare.slice(0, 1) : spare;
  const all = async () => { let r = n!, bad: unknown; for (const x of takes) for (const p of x.found!) try { r = await give(x.id, p); bad = undefined; break; } catch (y) { bad = y; } if (bad && r === n) throw bad; return r; };
  const go = () => { onClose(); launch(e); }, at = n?.list.findIndex((x) => !x.have) ?? -1;
  return <Sheet key={busy ? "busy" : "files"} label="System files" onClose={onClose}><h1>{n?.enough ? "Ready" : n?.list.length === 1 ? "This game needs a system file" : "This game needs system files"}</h1>
    <p class="lead">{n?.enough ? "Everything it needs is here." : say(n?.list.length === 1 ? "{0} games need a file from the console itself. Summa can't include it, so choose the one you copied from yours." : n?.one ? "{0} games need a file from the console itself. Summa can't include it, so choose the one you copied from yours. One for your region is enough." : "{0} games need files from the console itself. Summa can't include them, so choose the ones you copied from yours.").replace("{0}", sys?.name ?? "")}</p>
    {bad && <p class="needs bad">{bad}</p>}{!n || busy ? <><Bulbs />{busy && <p class="lead">Checking the file</p>}</> : <>
      {n.enough && start && <Item auto title="Start the game" onClick={go} />}
      {takes.length > 0 && <Item auto title={takes.length === 1 ? "Use the file found on this PC" : "Use the files found on this PC"} note={<span translate={false}>{takes.map((x) => x.found![0]).join("\n")}</span>} onClick={() => work(all(), setN)} />}
      {n.list.map((x, i) => <Item key={x.id} auto={!takes.length && !(n.enough && start) && i === Math.max(0, at)} title={x.name} note={x.about || undefined} value={x.have ? "✓" : x.found?.length ? say("{0} found").replace("{0}", String(x.found.length)) : "Choose"} onClick={() => (x.found?.length ? setAsk(x) : setPick(x))} />)}
      {!n.enough && <Item title="Look in a folder" note="Summa checks what's in it" onClick={() => setPick("folder")} />}<Item title={n.enough ? "Done" : "Not now"} onClick={onClose} /></>}</Sheet>;
}
/** A game stopped because of these files. */
export function Needing() { const e = needing.value; return e ? <NeedFiles key={e.id} entry={e} start onClose={() => { needing.value = null; }} /> : null; }
/** For a console's settings: shows what it has, whether or not anything is missing. */
export function SystemFiles({ e }: { e: Entry }) {
  const [n, setN] = useState<Needs | null>(null), [open, setOpen] = useState(false), load = () => call<Needs>("needs", { id: e.id }).then(setN).catch(() => {}); useEffect(() => { load(); }, [e.id]); if (!n?.list.length) return null;
  return <><Item title="System files" note="From your own console" value={n.enough ? "Ready" : "Missing"} onClick={() => setOpen(true)} />{open && <NeedFiles entry={e} start={false} onClose={() => { setOpen(false); load(); }} />}</>;
}
