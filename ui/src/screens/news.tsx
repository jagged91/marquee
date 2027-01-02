import { computed, signal } from "@preact/signals";
import { useEffect, useRef, useState } from "preact/hooks";
import { call } from "../bridge";
import { Glyph, Sheet, type HintSpec } from "../components";
import { all, focus } from "../nav";
import { sfx } from "../sfx";
import { say } from "../words";
import { art, byId, fail, jobs, notes, page, screen, settingsAt, type Job, type Note } from "../state";
import { setView, viewOf } from "./browse";
import { stage as clientStage } from "./clients";
import { directStage, getting, isDirect } from "./direct";
import { recompStage } from "./recomps";
import { stageText } from "./store";
import { settingUp, useGotten } from "./torrents";

/** Paused ones go last: nothing is happening to them. */
const still = (j: Job) => j.stage === "paused";
/** The notifications panel: what's on its way, then what happened. */
export const news = signal(false);
export const loading = computed(() => Object.values(jobs.value).filter((j) => !j.error && j.stage !== "done" && !j.quiet).sort((a, b) => +still(a) - +still(b)));
export const unread = computed(() => notes.value.filter((n) => !n.read).length);
export const seen = () => { if (unread.value) call("notes", { read: true }).catch(() => {}); };

const SHOPS: Record<string, string> = { steam: "Steam", gog: "GOG GALAXY", epic: "Epic Games Launcher", xbox: "Microsoft Store" };
const shopOf = (j: Job) => SHOPS[j.repo.split(":")[0]];
const part = (j: Job) => (j.total ? j.done / j.total : null);
export const doing = (j: Job) => (j.repo.startsWith("recomp:") ? recompStage(j) : j.repo.startsWith("client:") ? clientStage(j) : j.repo.startsWith("torrent:") ? torrentStage(j) : isDirect(j) || j.repo.startsWith("steam:") ? directStage(j) : stageText(j));
/** Where a torrent is. The account's name travels along as the note. */
function torrentStage(j: Job) {
  const at = j.total ? Math.floor((j.done / j.total) * 100) : 0;
  return j.stage === "looking" ? "Looking for people who share it" : j.stage === "checking" ? "Checking what's there" : j.stage === "remote" ? (at ? `${j.note} is getting it, ${at}%` : `${j.note} is getting it`) : stageText(j);
}
/** Summa only stops what it started itself. A store's own download is the store's to stop. */
const stops = (j: Job) => !shopOf(j) && !isDirect(j) && j.stage !== "installing" && j.stage !== "setup";
const stop = (j: Job) => { const [k, ...id] = j.repo.split(":"); (k === "recomp" ? call("recomp.cancel", { id: id.join(":") }) : k === "client" ? call("clients.cancel", { id: id.join(":") }) : k === "torrent" ? call("torrent.cancel", { repo: j.repo }) : call("store.cancel", { repo: j.repo })).catch(fail); };
export const openJob = (j: Job) => { if (isDirect(j)) getting.value = j.repo; else if (shopOf(j)) call("direct.holds", { repo: j.repo }).then((h) => { if (h) getting.value = j.repo; else return call("downloads.open", { repo: j.repo }); }).catch(fail); else if (j.repo.startsWith("torrent:")) { settingsAt.value = "stores"; screen.value = { name: "settings" }; } else screen.value = { name: j.repo.startsWith("recomp:") ? "recomps" : "store" }; };
export const opens = (n: Note) => n.do === "update" || n.do === "games" || n.do === "trophies" || n.do === "setup" || !!n.id && byId.value.has(n.id);
export const openNote = (n: Note) => {
  if (n.do === "update") { settingsAt.value = "updates"; screen.value = { name: "settings" }; }
  else if (n.do === "setup") settingUp.value = { id: n.id!, go: true };
  else if (n.do === "games") { setView("games", { ...viewOf("games"), filter: { pick: {} }, sort: "added", flip: false }); screen.value = { name: "games" }; }
  else if (n.id && byId.value.has(n.id)) page.value = n.id;
  else if (n.do === "trophies") screen.value = { name: "trophies" };
};
export const face = (n: Note) => (n.do === "update" ? "\uE895" : /didn't (install|download)$/.test(n.title) ? "\uE783" : n.do === "trophies" ? "\uE734" : n.do === "setup" ? "\uE896" : n.do === "games" || n.id ? "\uE7FC" : "\uE946");
const when = (at: string) => { const d = new Date(at); return d.toDateString() === new Date().toDateString() ? d.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" }) : d.toLocaleDateString(undefined, { month: "short", day: "numeric" }); };

/** Top right on every page. The ring fills as downloads go, and the number is what hasn't been read. */
export function Bell() {
  const l = loading.value, n = unread.value, moving = l.filter((j) => !still(j)), sized = moving.filter((j) => j.total), at = sized.length ? sized.reduce((s, j) => s + j.done, 0) / sized.reduce((s, j) => s + j.total, 0) : null;
  const what = [say("Notifications"), l.length ? say(l.length === 1 ? "1 download" : `${l.length} downloads`) : "", n ? say(`${n} unread`) : ""].filter(Boolean).join(", ");
  return <button class="bell" tabIndex={-1} translate={false} aria-label={what} title={what} onClick={() => { sfx.select(); news.value = true; }}>
    {moving.length > 0 ? <span class={`ring ${at === null ? "turns" : ""}`}><svg viewBox="0 0 36 36" aria-hidden="true"><circle cx="18" cy="18" r="16" /><circle class="at" cx="18" cy="18" r="16" pathLength={100} stroke-dasharray={`${at === null ? 25 : Math.max(3, at * 100)} 100`} /></svg><i class="fi">{"\uE896"}</i></span> : <i class="fi">{l.length ? "\uE769" : "\uEA8F"}</i>}
    {at !== null && <span class="sum">{Math.floor(at * 100)}%</span>}{n > 0 && <b class="unread">{n > 9 ? "9+" : n}</b>}<Glyph b="r3" /></button>;
}

export function News() {
  const close = () => { news.value = false; }, box = useRef<HTMLDivElement>(null), [at, setAt] = useState<string | null>(null);
  // What was new when the panel opened keeps its mark until it closes, or there'd be no telling.
  const fresh = useRef(new Set<string>()); for (const n of notes.value) if (!n.read) fresh.current.add(n.at + n.title);
  useEffect(seen, [notes.value]);
  const ready = useGotten().filter((g) => !g.set), l = loading.value, job = l.find((j) => "j" + j.repo === at), note = notes.value.find((n) => "n" + n.title === at);
  const onward = () => { const p = all(box.current!), i = p.indexOf(document.activeElement as HTMLElement), to = p[i + 1] ?? p[i - 1]; if (to) focus(to); };
  const drop = (n: Note) => { onward(); call("notes", { drop: n.title }).catch(fail); };
  const x = () => { if (job && stops(job)) { sfx.back(); stop(job); } else if (note) { sfx.back(); drop(note); } };
  const hints: HintSpec = [...(job || note && opens(note) || at === "clear" || at?.startsWith("g") ? [["a", at?.startsWith("g") ? "Set up" : job ? "Open" : at === "clear" ? "Select" : "Open"] as [string, string]] : []), ...(job && stops(job) ? [["x", "Cancel"] as [string, string]] : note ? [["x", "Remove"] as [string, string]] : []), ["b", "Close"]];
  const go = (f: () => void) => { close(); f(); };
  return <Sheet label="Notifications" drawer onClose={close} hints={hints} pad={(b) => { if (b === "x") { x(); return true; } if (b === "r3") { sfx.back(); close(); return true; } return false; }}><h1>Notifications</h1>
    <div class="news" ref={box} onFocusCapture={(e) => setAt((e.target as HTMLElement).dataset.k ?? null)}>
      {l.length > 0 && <><h2>Downloads</h2>{l.map((j) => <button class="item load" data-f data-k={"j" + j.repo} key={"j" + j.repo} onClick={() => go(() => openJob(j))}><i class="fi">{j.stage === "paused" ? "\uE769" : "\uE896"}</i><span><b translate={false}>{j.name}</b><small>{doing(j)}</small>{part(j) !== null && <i class="meter"><u style={{ width: part(j)! * 100 + "%" }} /></i>}</span>{shopOf(j) && <span class="value" translate={false}>{shopOf(j)}</span>}</button>)}</>}
      {ready.length > 0 && <><h2>Ready to set up</h2>{ready.map((g) => <button class="item" data-f data-k={"g" + g.id} key={"g" + g.id} onClick={() => go(() => { settingUp.value = { id: g.id, go: true }; })}><i class="fi">{"\uE7B8"}</i><span><b translate={false}>{g.name}</b><small>{g.locked ? "Needs a password" : g.trouble ? "Didn't unpack" : g.packed ? "Unpacks it and starts its setup" : "Starts its setup or shows its files"}</small></span><span class="value">Set up</span></button>)}</>}
      {notes.value.length > 0 && <><h2>Messages</h2>{notes.value.map((n) => { const e = n.id ? byId.value.get(n.id) : undefined, pic = art(e?.cover); return <button class={`item note ${fresh.current.has(n.at + n.title) ? "new" : ""}`} data-f data-k={"n" + n.title} key={"n" + n.title} aria-disabled={!opens(n)} onClick={() => opens(n) && go(() => openNote(n))}>{pic ? <img src={pic} alt="" /> : <i class="fi">{face(n)}</i>}<span><b>{n.title}</b>{n.body && <small>{n.body}</small>}</span><span class="value">{fresh.current.has(n.at + n.title) && <em>New</em>}<time translate={false}>{when(n.at)}</time></span></button>; })}
        <button class="item" data-f data-k="clear" key="clear" onClick={() => call("notes", { clear: true }).catch(fail)}><i class="fi">{"\uE74D"}</i><span><b>Clear all messages</b></span></button></>}
      {!l.length && !ready.length && !notes.value.length && <p class="lead" tabIndex={-1} data-f>Nothing new. Downloads, new games and updates show up here.</p>}
    </div></Sheet>;
}
