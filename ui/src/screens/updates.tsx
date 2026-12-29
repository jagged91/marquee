import { signal } from "@preact/signals";
import { Fragment } from "preact";
import { useEffect, useRef, useState } from "preact/hooks";
import { call } from "../bridge";
import { Bulbs, Item, Sheet, size, Toggle } from "../components";
import { fail, jobs, settings, setSettings, type Job } from "../state";
import { recompStage } from "./recomps";
import { stageText } from "./store";

type Kind = "universal" | "emulator" | "core" | "host" | "recomp" | "game" | "app" | "addon";
interface Part { key: string; job: string; kind: Kind; name: string; from?: string; to?: string; date?: string; notes?: string; size: number; setup: boolean; failed: boolean }
/** Kept between visits, so the page opens with what it knew and refreshes behind that. */
const parts = signal<{ at?: string; parts: Part[] } | null>(null);
const KINDS: [string, Kind[]][] = [["Emulators", ["emulator", "core"]], ["Remote play", ["host"]], ["Games and apps", ["recomp", "game", "app"]], ["Add-ons", ["addon"]]];
const active = (j?: Job) => !!j && !j.error && j.stage !== "done";
const said = (p: Part, j: Job) => (p.kind === "recomp" ? recompStage(j) : stageText(j));
/** Release notes are written for a web page. This leaves the words. */
const plain = (s: string) => s.replace(/\r/g, "").replace(/<li[^>]*>\s*/gi, "\n- ").replace(/<\/?(?:p|br|ul|ol|h\d|div|tr)\b[^>]*>/gi, "\n").replace(/<[^>]*>|!\[[^\]]*\]\([^)]*\)/g, "").replace(/\[([^\]]*)\]\([^)]*\)/g, "$1").replace(/^[#> \t]+|[*_`]{1,3}/gm, "").replace(/https?:\/\/\S+/g, "").replace(/\n\s*\n/g, "\n").trim();

export function Updates() {
  const [busy, setBusy] = useState(false), [open, setOpen] = useState<string | null>(null), [own, setOwn] = useState(false), s = settings.value, d = parts.value;
  const look = (now: boolean) => { setBusy(true); return call("updates", { now }).then((r) => { parts.value = r; }).catch(fail).finally(() => setBusy(false)); };
  useEffect(() => { look(false); }, []);
  // An update that finishes changes the list. A failed one stays, so it can be tried again.
  const running = d?.parts.filter((p) => active(jobs.value[p.job])).map((p) => p.job).join() ?? "", was = useRef(running); useEffect(() => { if (was.current && !running) look(false); was.current = running; }, [running]);
  const go = (p: Part) => {
    if (active(jobs.value[p.job])) return;
    if (p.kind === "universal") { setOwn(true); call("update.go").catch((e) => { fail(e); setOwn(false); }); } else call("updates.go", { key: p.key }).catch(fail);
  };
  const ready = d?.parts.filter((p) => p.to) ?? [], quiet = ready.filter((p) => !p.setup && p.kind !== "universal"), missed = d?.parts.filter((p) => p.failed) ?? [], self = d?.parts.find((p) => p.kind === "universal"), at = ready.find((p) => p.key === open);
  const row = (p: Part) => {
    const j = jobs.value[p.job], version = p.kind === "core" ? (p.to ? `${p.to} of ${p.from} have newer builds` : `${p.from} installed`) : <span translate={false}>{p.to ? `${p.from} → ${p.to}` : p.from}</span>;
    return <Item key={p.key} title={p.kind === "core" ? p.name : <span translate={false}>{p.name}</span>} note={j?.error && j.error !== "Cancelled" && p.to ? j.error : version} value={active(j) ? said(p, j!) : p.to ? "Update" : p.failed ? "Couldn't check" : "Up to date"} onClick={() => { if (p.to && !active(j)) setOpen(p.key); }} />;
  };
  return <><h2>Updates</h2>{self && row(self)}
    <Item title="Check for updates" note={busy ? "Checking" : d?.at ? `Last checked ${new Date(d.at).toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })}` : undefined} value={busy ? <Bulbs /> : undefined} onClick={() => { if (!busy) look(true); }} />
    {quiet.length > 1 && <Item title="Update everything" note="Leaves out Universal, and anything that has its own setup window" value={quiet.length} onClick={() => quiet.forEach(go)} />}
    <Toggle title="Tell me about new versions" on={s.checkUpdates} set={(checkUpdates) => setSettings({ checkUpdates })} />
    {KINDS.map(([title, kinds]) => { const l = d?.parts.filter((p) => kinds.includes(p.kind)) ?? []; return l.length > 0 && <Fragment key={title}><h2>{title}</h2>{l.map(row)}</Fragment>; })}
    <p class="lead">{missed.length > 0 && <>Some couldn't be checked. GitHub may be busy, or this PC is offline. </>}Every download is checked before it replaces anything. If an update can't go in cleanly, the version you have stays. Emulators you installed yourself aren't touched.</p>
    {at && <Sheet label={at.name} side onClose={() => setOpen(null)}><h1 translate={false}>{at.name}</h1>
      {at.kind !== "core" && <p class="lead"><span translate={false}>{at.from} → {at.to}</span></p>}
      <Item auto title="Update" note={at.kind === "universal" ? "Universal restarts when it's ready" : at.setup ? "Its own setup opens, and Windows asks for permission" : undefined} value={at.size ? size(at.size) : undefined} disabled={own} onClick={() => { setOpen(null); go(at); }} />
      {(at.kind === "emulator" || at.kind === "core") && <p class="lead">Saves made inside games carry over. Save states sometimes don't load in a newer version, so save inside the game first.</p>}
      {at.notes && <><h2>{at.kind === "core" ? "Newer builds" : "What's new"}</h2><button class="notes" data-f translate={false}>{plain(at.notes)}</button></>}</Sheet>}</>;
}
