import { say } from "../words";
import { useEffect, useState } from "preact/hooks";
import { Achievements, type Goals } from "./trophies";
import { createPortal } from "preact/compat";
import { call } from "../bridge";
import { ago, Bulbs, Count, Field, From, GameName, Hints, Item, Pick, PickPath, playedFor, Sheet, size, sourceName, Stepper, Toggle, usePad, Write } from "../components";
import { about, art, asking, gameOf, fail, launch, library, page, playable, setEntry, settings, toast, type Entry, type Hooks } from "../state";
import { focusFirst } from "../nav";
import { OtherLife } from "./recomps";
import { Choose, inOrder } from "./editions";
import { sfx } from "../sfx";
import { Behind } from "../deck";
import { story } from "./home";

interface Link { name: string; url: string }
export interface Action { name: string; type: "file" | "url" | "emulator" | "script"; target: string; args?: string | null; cwd?: string | null }
export interface Page { about?: string; from?: string; links?: Link[]; notes?: string; sortName?: string; edited: string[]; actions?: Action[]; hooks?: Hooks; skipSharedHooks: boolean; hdr?: boolean | null; watch?: string; dir?: string; count: number; recent: { at: string; seconds: number }[]; manual?: string; canUninstall: boolean; igdb: boolean; facts: Entry["facts"] }
export const loadPage = (id: string) => call<Page>("entry.page", { id });
const date = (s?: string) => (!s ? "" : s.length < 7 ? s : new Date(s.length === 7 ? s + "-02" : s + "T12:00").toLocaleDateString(undefined, { year: "numeric", month: "long", day: s.length > 7 ? "numeric" : undefined }));
export const statusPick = (e: Entry) => <Pick title="Status" value={e.status ?? ""} options={[["", "Not sorted"], ...settings.value.statuses.map((s) => [s, s] as [string, string])]} set={(status) => setEntry(e.id, { status })} />;

const hours = (s?: number) => (!s ? "" : s < 5400 ? say("{0} minutes").replace("{0}", String(Math.max(5, Math.round(s / 300) * 5))) : say("{0} hours").replace("{0}", (Math.round((s / 3600) * 2) / 2).toLocaleString()));
/** Everything about one game, readable from the sofa. */
export function GamePage({ onOptions }: { onOptions: (e: Entry) => void }) {
  const id = page.value!, e = gameOf(id); const [p, setP] = useState<Page | null>(null), [shots, setShots] = useState<string[] | null>(null), [big, setBig] = useState<number | null>(null), [status, setStatus] = useState(false), [goals, setGoals] = useState<Goals | null>(null), [all, setAll] = useState(false);
  useEffect(() => { let on = true; call<Goals | null>("entry.trophies", { id }).then((x) => on && setGoals(x)).catch(() => {}); return () => { on = false; }; }, [id]);
  const close = () => { page.value = null; };
  useEffect(() => { let on = true; loadPage(id).then((x) => on && setP(x)).catch(fail); return () => { on = false; }; }, [id, e?.modified]);
  useEffect(() => { let on = true; call<string[]>("entry.shots", { id }).then((x) => on && setShots(x)).catch(() => on && setShots([])); return () => { on = false; }; }, [id]);
  usePad((b) => {
    if (big !== null) { if (b === "b" || b === "a") { sfx.back(); setBig(null); } else if (b === "left" || b === "right") { const n = big + (b === "left" ? -1 : 1); if (shots![n]) { sfx.move(); setBig(n); } else sfx.edge(); } return true; }
    if (b === "b") { sfx.back(); close(); return true; } if (b === "x" && e) { sfx.select(); onOptions(e); return true; } return !["up", "down", "left", "right", "a"].includes(b);
  });
  useEffect(() => { focusFirst(undefined, "[data-auto]"); const was = document.activeElement; return () => { void was; setTimeout(() => focusFirst(), 0); }; }, []);
  if (!e) return null;
  const f = e.facts, facts: [string, string | undefined][] = [["Released", f.released?.startsWith("1970") ? "" : date(f.released)], ["Developer", f.developers?.join(", ")], ["Publisher", f.publishers?.join(", ")], ["Genre", f.genres?.join(", ")], ["Series", f.series?.join(", ")], ["Features", f.features?.join(", ")], ["Tags", f.tags?.join(", ")], ["Region", f.regions?.join(", ")], ["Rated", f.age], ["Size on disk", e.installed && e.size ? size(e.size) : ""], ["Time played", playedFor(e.played).replace(" played", "")], ["Started", e.count ? `${e.count} ${e.count === 1 ? "time" : "times"}` : ""], ["Lists", e.lists?.join(", ")], ["Your score", typeof e.score === "number" ? String(e.score) : ""]];
  const bg = e.hero ?? shots?.[0], word = story(e), first = [f.released?.startsWith("1970") ? "" : f.released?.slice(0, 4), f.developers?.[0]].filter(Boolean).join(", "), liked = [f.community !== undefined && say("{0}% of players like it").replace("{0}", String(f.community)), f.critic !== undefined && say("{0} from critics").replace("{0}", String(f.critic))].filter(Boolean).join(", ");
  const long: [string, string][] = ([["Main story", hours(p?.facts.story)], ["With extras", hours(p?.facts.extras)], ["Everything", hours(p?.facts.full)]] as [string, string][]).filter((x) => x[1]);
  return createPortal(<div class="gamepage" data-layer role="dialog" translate={false} aria-label={e.name}>
    <Behind src={settings.value.backgrounds ? art(bg ?? e.cover) : undefined} own={!!bg} dots={e.kind === "rom"} />
    <div class="scroll" data-scroll="y" onScroll={(ev) => { const d = ev.currentTarget; d.toggleAttribute("data-down", d.scrollTop > innerHeight * 0.1); }}>
      <header data-block data-top><span class="src"><From e={e} /><Count e={e} />{first && <span>{first}</span>}{!e.installed && <span>{say("Not installed")}</span>}</span><GameName e={e} />
        <p class="meta">{[liked, f.genres?.slice(0, 2).join(", "), goals ? say("{0} of {1} achievements").replace("{0}", String(goals.got)).replace("{1}", String(goals.total)) : "", word].filter(Boolean).map((x) => <span key={x}>{x}</span>)}</p>
        <div class="gos" data-row><button class="go main" data-f data-auto onClick={() => { if (e.none) onOptions(e); else { if (!e.eds) close(); launch(e); } }}><i class="fi">{e.none ? "\uE713" : e.installed ? "\uF5B0" : "\uE896"}</i>{e.none ? "Set it up" : e.installed ? "Play" : "Install"}</button><button class="go" data-f aria-pressed={!!e.fav} onClick={() => setEntry(e.id, { fav: !e.fav })}><i class="fi">{e.fav ? "\uEB52" : "\uEB51"}</i>Favorite</button><button class="go" data-f onClick={() => setStatus(true)}>{e.status ?? "Set status"}</button><button class="go" data-f onClick={() => onOptions(e)}>Options</button></div></header>
      {!p ? <Bulbs /> : <>
        {(p.about || p.notes) && <section class="reading" data-block>{p.about && <button class="say" data-f aria-label="Description" onClick={() => {}}>{p.about}{p.from && <small>From {p.from}</small>}</button>}{p.notes && <button class="say own" data-f onClick={() => onOptions(e)}><b>Your notes</b>{"\n" + p.notes}</button>}</section>}
        {shots && shots.length > 0 && <section class="row" data-block><h2>Pictures</h2><div class="track" data-row data-scroll="x">{shots.map((s, i) => <button key={s} class="card window" data-f onClick={() => setBig(i)}><span class="art"><img src={art(s)} alt="" /></span></button>)}<span class="end" /></div></section>}
        {goals && <section class="row" data-block><h2>Achievements<small>{say("{0} of {1}").replace("{0}", String(goals.got)).replace("{1}", String(goals.total))}</small></h2><div class="track" data-row data-scroll="x">{goals.list.slice(0, 10).map((g, i) => <button key={i} class={`trophy ${g.got ? "" : "todo"}`} data-f onClick={() => setAll(true)}>{g.pic ? <img src={art(g.pic)} alt="" /> : <span class="nopic"><i class="fi">{"\uE734"}</i></span>}<span><b>{g.secret ? say("Secret achievement") : g.name}</b><small>{g.secret ? say("Keep playing to find out") : g.about}</small></span></button>)}<span class="end" /></div></section>}
        {long.length > 0 && <section data-block><h2>{say("How long it takes")}</h2><div class="factlist" data-f tabIndex={-1}>{long.map(([t, v]) => <span key={t}><small>{say(t)}</small>{v}</span>)}</div></section>}
        {e.eds && <section class="eds-of" data-block><h2>Editions</h2><div class="chips" data-row>{inOrder(e.eds).map((x) => <button key={x.id} class="chip ed" data-f onClick={() => { close(); launch(x); }}><From e={x} /><small>{!x.installed ? say("Not installed") : ago(x.last) || say("Not played yet")}</small></button>)}</div></section>}
        <OtherLife e={e} />
        <section class="factlist" data-block data-f tabIndex={-1}>{facts.filter((x) => x[1]).map(([t, v]) => <span key={t}><small>{t}</small>{v}</span>)}</section>
        {<section data-block><div class="chips" data-row>{p.manual && <button class="chip" data-f onClick={() => call("entry.manual", { id }).catch(fail)}>Read the manual</button>}{p.links?.filter((l) => l.url !== p.manual).map((l) => <button key={l.url} class="chip" data-f onClick={() => { close(); call("browser", { url: l.url }).catch(fail); }}>{l.name}</button>)}{e.kind !== "app" && e.kind !== "tool" && <button class="chip" data-f onClick={() => { close(); call("browser", { url: "https://howlongtobeat.com/?q=" + encodeURIComponent(e.name) }).catch(fail); }}>HowLongToBeat</button>}</div></section>}
      </>}
    </div>
    <Hints items={big !== null ? [["b", "Close"]] : [["a", "Select"], ["x", "Options"], ["b", "Back"]]} />
    {big !== null && <div class="bigshot"><img src={art(shots![big])} alt="" /></div>}
    {all && goals && <Achievements g={goals} onClose={() => setAll(false)} />}{status && <Sheet label="Status" onClose={() => setStatus(false)}><h1>Status</h1>{["", ...settings.value.statuses].map((s) => <Item key={s} auto={(e.status ?? "") === s} title={s || "Not sorted"} value={(e.status ?? "") === s ? "✓" : undefined} onClick={() => { setEntry(e.id, { status: s }); setStatus(false); }} />)}</Sheet>}
  </div>, document.getElementById("layers")!);
}

/** "This isn't installed" and "which way?", from wherever a game was started. */
export function Asking() {
  const a = asking.value; if (!a) return null; const e = a.entry, close = () => { asking.value = null; };
  if (a.about === "edition") return <Choose key="edition" g={e} onClose={close} />;
  if (a.about === "install") return <Sheet key="install" label="Install" onClose={close}><h1>Install {e.name}?</h1><p class="lead">{sourceName(e)} opens and takes it from there. It joins your installed games by itself when it's done.</p><Item auto title="Install" onClick={() => { close(); call("entry.install", { id: e.id }).catch(fail); }} /><Item title="Not now" onClick={close} /></Sheet>;
  const go = (way: number, always: boolean) => { close(); if (always) setEntry(e.id, { way }); launch(e, -1, undefined, way); };
  return <Ways key="way" e={e} go={go} onClose={close} />;
}
function Ways({ e, go, onClose }: { e: Entry; go: (w: number, always: boolean) => void; onClose: () => void }) {
  const [always, setAlways] = useState(false);
  return <Sheet label={e.name} onClose={onClose}><h1 translate={false}>{e.name}</h1>{!e.only && <Item auto title="Play" onClick={() => go(-1, always)} />}{e.ways!.map((w, i) => <Item key={i} auto={!!e.only && i === 0} title={w} onClick={() => go(i, always)} />)}<Toggle title="Remember my choice" on={always} set={setAlways} /></Sheet>;
}

type Part = "" | "title" | "sort" | "about" | "released" | "age" | "notes" | "links" | "manual" | "list:genres" | "list:developers" | "list:publishers" | "list:series" | "list:tags" | "list:features" | "list:regions";
export function Edit({ e, onClose }: { e: Entry; onClose: () => void }) {
  const [p, setP] = useState<Page | null>(null), [part, setPart] = useState<Part>(""), load = () => loadPage(e.id).then(setP).catch(fail); useEffect(() => { load(); }, []);
  const send = (patch: object) => call("entry.set", { id: e.id, ...patch }).then(load).catch(fail), f = e.facts; if (!p) return <Sheet label="Edit" side onClose={onClose}><Bulbs /></Sheet>;
  const back = () => setPart(""), was = (k: string) => p.edited.includes(k), undo = (k: string) => was(k) ? <Item title="Go back to what was found" onClick={() => { send({ unedit: k }); back(); }} /> : null;
  const text = (title: string, value: string, placeholder: string, save: (t: string) => void, lead?: string) => <Write title={title} lead={lead} value={value} placeholder={placeholder} onClose={back} onSave={save} />;
  if (part === "title") return text("Name", e.name, "Name", (t) => setEntry(e.id, { name: t || e.name }).then(load));
  if (part === "sort") return text("Sort as", p.sortName ?? "", "For example Zelda 03", (t) => send({ sort: t }), "Where it goes in lists sorted by name.");
  if (part === "about") return text("Description", p.about ?? "", "Description", (t) => (t ? send({ edits: { about: t, from: "you" } }) : send({ unedit: "about" })));
  if (part === "released") return text("Released", f.released ?? "", "1998, 1998-11 or 1998-11-21", (t) => { if (!t) send({ unedit: "released" }); else if (/^\d{4}(-\d\d(-\d\d)?)?$/.test(t)) send({ edits: { released: t } }); else toast("Write it like 1998 or 1998-11-21", true); });
  if (part === "age") return text("Age rating", f.age ?? "", "For example ESRB E or PEGI 12", (t) => send(t ? { edits: { age: t } } : { unedit: "age" }));
  if (part === "notes") return text("Your notes", p.notes ?? "", "Anything you want to remember", (t) => send({ notes: t }));
  if (part === "manual") return text("Manual", p.links?.find((l) => l.name === "Manual")?.url ?? "", "Web address or a file on this PC", (t) => { const rest = (p.links ?? []).filter((l) => l.name !== "Manual"); send({ edits: { links: t ? [...rest, { name: "Manual", url: t }] : rest } }); });
  if (part === "links") return text("Add a link", "", "Web address", (t) => { if (!t) return; const url = /^https?:/.test(t) ? t : "https://" + t; let name = url; try { name = new URL(url).hostname.replace(/^www\./, ""); } catch { toast("That isn't a web address", true); return; } send({ edits: { links: [...(p.links ?? []), { name, url }] } }); });
  if (part.startsWith("list:")) { const k = part.slice(5) as "genres"; return <ManyOf key={k} title={NAMES[k]} value={f[k] ?? []} known={[...new Set(library.value.flatMap((x) => x.facts[k] ?? []))].sort()} undo={undo(k)} onClose={back} onSave={(l) => send({ edits: { [k]: l } })} />; }
  const row = (t: string, v: string | undefined, to: Part) => <Item title={t} note={v || undefined} value={v ? undefined : "Add"} onClick={() => setPart(to)} />;
  return <Sheet key="edit" label="Edit" side onClose={onClose}><h1>Edit details</h1>{row("Name", e.name, "title")}{row("Sort as", p.sortName, "sort")}{row("Description", p.about && p.about.slice(0, 90) + (p.about.length > 90 ? "…" : ""), "about")}{row("Your notes", p.notes, "notes")}
    <Stepper title="Your score" value={e.score ?? 0} min={0} max={100} step={5} text={e.score ? String(e.score) : "None"} set={(score) => setEntry(e.id, { score: score || null })} />
    {(Object.keys(NAMES) as (keyof typeof NAMES)[]).map((k) => <Item key={k} title={NAMES[k]} note={f[k as "genres"]?.join(", ") || undefined} value={f[k as "genres"]?.length ? undefined : "Add"} onClick={() => setPart(("list:" + k) as Part)} />)}
    {row("Released", date(f.released), "released")}{row("Age rating", f.age, "age")}{row("Manual", p.links?.find((l) => l.name === "Manual")?.url, "manual")}<Item title="Add a link" onClick={() => setPart("links")} />{p.links?.filter((l) => l.name !== "Manual").map((l) => <Item key={l.url} title={l.name} note={l.url} value="Remove" onClick={() => send({ edits: { links: p.links!.filter((x) => x.url !== l.url) } })} />)}
    {p.edited.length > 0 && <Item title="Undo all my changes" note="Names, notes and your score stay" onClick={() => send({ edits: null })} />}</Sheet>;
}
const NAMES = { genres: "Genres", developers: "Developers", publishers: "Publishers", series: "Series", tags: "Tags", features: "Features", regions: "Regions" };
/** Pick from what the library already uses, or type a new one. */
export function ManyOf({ title, value, known, undo, onSave, onClose }: { title: string; value: string[]; known: string[]; undo?: any; onSave: (l: string[]) => void; onClose: () => void }) {
  const [l, setL] = useState(value), [t, setT] = useState(""); const done = () => { if (l.join("|") !== value.join("|")) onSave(l); onClose(); }, flip = (x: string) => setL(l.includes(x) ? l.filter((y) => y !== x) : [...l, x]);
  const add = () => { const x = t.trim(); if (x && !l.includes(x)) setL([...l, x]); setT(""); }, show = [...new Set([...value, ...l, ...known])].filter((x) => !t || x.toLowerCase().includes(t.toLowerCase())).slice(0, 80);
  return <Sheet label={title} side onClose={done} hints={[["a", "On or off"], ["b", "Done"]]}><h1>{title}</h1><Field value={t} set={setT} placeholder="Find or add" onEnter={add} />{t.trim() && !show.some((x) => x.toLowerCase() === t.trim().toLowerCase()) && <Item title={`Add "${t.trim()}"`} onClick={add} />}{undo}{show.map((x) => <Item key={x} title={x} value={l.includes(x) ? "✓" : undefined} onClick={() => flip(x)} />)}{!show.length && !t && <p class="lead">Nothing here yet. Type one above.</p>}</Sheet>;
}

export function Artwork({ e, onClose }: { e: Entry; onClose: () => void }) {
  const [what, setWhat] = useState<"cover" | "hero" | "logo" | null>(null), [l, setL] = useState<{ url: string; thumb: string }[] | null>(null), [file, setFile] = useState(false);
  useEffect(() => { if (what) { setL(null); call("art.options", { id: e.id, what }).then(setL).catch((x) => { fail(x); setL([]); }); } }, [what]);
  const use = (from: string) => { onClose(); call("art.use", { id: e.id, what, from }).then(() => toast("New picture saved")).catch(fail); };
  if (file) return <PickPath title="Choose a picture" ext={/\.(png|jpe?g|webp|bmp)$/i} onPick={use} onClose={() => setFile(false)} />;
  if (!what) return <Sheet key="which" label="Artwork" side onClose={onClose}><h1>Artwork</h1><Item title="Cover" note="The picture in lists" onClick={() => setWhat("cover")} /><Item title="Background" note="Behind the game on Home and its page" onClick={() => setWhat("hero")} /><Item title="Logo" note="The name as artwork" onClick={() => setWhat("logo")} /><Item title="Find them again" note="Goes back to the ones Universal picks" onClick={() => { onClose(); call("art.reset", { id: e.id }).catch(fail); }} /></Sheet>;
  return <Sheet key="grid" label="Choose artwork" onClose={() => setWhat(null)}><h1>{what === "cover" ? "Choose a cover" : what === "logo" ? "Choose a logo" : "Choose a background"}</h1><Item title="Use a picture from this PC" onClick={() => setFile(true)} />{!l ? <Bulbs /> : l.length ? <div class={`choices ${what}`}>{l.map((x, i) => <button key={x.url} data-f data-auto={i === 0 ? "" : undefined} onClick={() => use(x.url)}><img src={art(x.thumb)} alt="" /></button>)}</div> : <p class="lead">Nothing else was found for this name.</p>}</Sheet>;
}

/** Commands to run around a game. Used for one game, one emulator, or all of them. */
export function Scripts({ title, lead, hooks, set, onClose, children }: { title: string; lead?: string; hooks: Hooks; set: (h: Hooks) => void; onClose: () => void; children?: any }) {
  const [k, setK] = useState<keyof Hooks | null>(null), [file, setFile] = useState(false); const T: Record<keyof Hooks, string> = { before: "Before the game starts", started: "Once it's running", after: "After it closes" };
  if (k && file) return <PickPath title="Choose a program or script" ext={/\.(exe|bat|cmd|ps1)$/i} onPick={(p) => { set({ ...hooks, [k]: `"${p}"` }); setK(null); }} onClose={() => setFile(false)} />;
  if (k) return <ScriptEdit key={k} title={T[k]} value={hooks[k] ?? ""} onFile={() => setFile(true)} onSave={(t) => { set({ ...hooks, [k]: t || null }); setK(null); }} onClose={() => setK(null)} />;
  return <Sheet key="scripts" label={title} side onClose={onClose}><h1>{title}</h1>{lead && <p class="lead">{lead}</p>}{(Object.keys(T) as (keyof Hooks)[]).map((x) => <Item key={x} title={T[x]} note={hooks[x] ?? undefined} value={hooks[x] ? undefined : "Nothing"} onClick={() => setK(x)} />)}{children}</Sheet>;
}
export function ScriptEdit({ title, value, onFile, onSave, onClose }: { title: string; value: string; onFile: () => void; onSave: (t: string) => void; onClose: () => void }) {
  const [t, setT] = useState(value);
  return <Sheet label={title} onClose={onClose}><h1>{title}</h1><p class="lead">A program, a script file, or a line of PowerShell. The game's details are in <code>$Game</code>.</p><Item title="Choose a file" onClick={onFile} /><Field value={t} set={setT} placeholder="Or type a command" onEnter={() => onSave(t.trim())} /><Item title="Save" onClick={() => onSave(t.trim())} />{value && <Item title="Remove it" onClick={() => onSave("")} />}</Sheet>;
}

export function Actions({ e, onClose }: { e: Entry; onClose: () => void }) {
  const [l, setL] = useState<Action[] | null>(null), [at, setAt] = useState<number | null>(null), [draft, setDraft] = useState<Action | null>(null), [emus, setEmus] = useState<{ key: string; name: string }[]>([]), [step, setStep] = useState<"" | "file" | "target" | "name" | "args">("");
  useEffect(() => { loadPage(e.id).then((p) => setL(p.actions ?? [])).catch(fail); if (e.system) call("system.emulators", { system: e.system }).then(setEmus).catch(() => {}); }, []);
  const save = (n: Action[]) => { setL(n); call("entry.set", { id: e.id, actions: n }).catch(fail); };
  if (!l) return <Sheet label="Ways to start" side onClose={onClose}><Bulbs /></Sheet>;
  if (draft) {
    const d = draft, set = (p: Partial<Action>) => setDraft({ ...d, ...p }), stop = () => { setDraft(null); setAt(null); };
    if (step === "file") return <PickPath title="Choose a program" ext={/\.(exe|bat|cmd|lnk)$/i} onPick={(p) => set({ target: p, name: d.name || p.split("\\").pop()!.replace(/\.\w+$/, "") })} onClose={() => setStep("")} />;
    if (step) return <Write title={{ target: d.type === "url" ? "Web address" : "Command", name: "Name", args: "Launch options" }[step]} value={(step === "target" ? d.target : step === "name" ? d.name : d.args) ?? ""} placeholder={step === "target" ? (d.type === "url" ? "https://" : "PowerShell") : step === "name" ? "For example Level editor" : "For example -windowed"} onClose={() => setStep("")} onSave={(t) => set({ [step]: t })} />;
    const ok = !!d.target;
    return <Sheet key="draft" label="Way to start" side onClose={stop}><h1>{at === null ? "New way to start" : d.name}</h1><Pick title="Opens" value={d.type} options={[["file", "A program"], ["url", "A web page or link"], ["script", "A script"], ...(emus.length ? [["emulator", "Another emulator"] as ["emulator", string]] : [])]} set={(type) => set({ type, target: "" })} />
      {d.type === "emulator" ? <Pick title="Emulator" value={d.target} options={emus.map((x) => [x.key, x.name])} set={(target) => set({ target, name: d.name || emus.find((x) => x.key === target)!.name })} /> : <Item title={d.type === "file" ? "Program" : d.type === "url" ? "Address" : "Command"} note={d.target || undefined} value={d.target ? undefined : "Choose"} onClick={() => setStep(d.type === "file" ? "file" : "target")} />}
      <Item title="Name" value={d.name || "Choose"} onClick={() => setStep("name")} />{(d.type === "file" || d.type === "emulator") && <Item title="Launch options" note={d.args || undefined} value={d.args ? undefined : "None"} onClick={() => setStep("args")} />}
      <Item title="Save" disabled={!ok} onClick={() => { const a = { ...d, name: d.name || "Another way" }; save(at === null ? [...l, a] : l.map((x, i) => (i === at ? a : x))); stop(); }} />{at !== null && <Item danger title="Remove" onClick={() => { save(l.filter((_, i) => i !== at)); stop(); }} />}</Sheet>;
  }
  return <Sheet key="list" label="Ways to start" side onClose={onClose}><h1>Ways to start</h1><p class="lead">With more than one, Universal asks when you press play.</p>{l.map((a, i) => <Item key={i} title={a.name} note={a.target} onClick={() => { setAt(i); setDraft(a); }} />)}<Item title="Add another way" onClick={() => { setAt(null); setDraft({ name: "", type: "file", target: "" }); }} />
    {l.length > 0 && <Pick title="When I press play" value={String(e.way ?? "ask")} options={[["ask", "Ask me"], ...(e.only ? [] : [["-1", "Start it normally"] as [string, string]]), ...l.map((a, i) => [String(i), a.name] as [string, string])]} set={(w) => setEntry(e.id, { way: w === "ask" ? null : Number(w) })} />}</Sheet>;
}

/** The parts of a game's settings few people need, one press deeper. */
export function Advanced({ e, onArgs, args, onClose }: { e: Entry; onArgs: () => void; args?: string; onClose: () => void }) {
  const [p, setP] = useState<Page | null>(null), [sub, setSub] = useState<"" | "ways" | "scripts" | "watch" | "watchdir">(""), load = () => loadPage(e.id).then(setP).catch(fail); useEffect(() => { load(); }, []);
  const send = (x: object) => call("entry.set", { id: e.id, ...x }).then(load).catch(fail);
  if (sub === "ways") return <Actions e={e} onClose={() => { setSub(""); load(); }} />;
  if (sub === "scripts" && p) return <Scripts title="Scripts" lead="For this game only." hooks={p.hooks ?? {}} set={(hooks) => { setP({ ...p, hooks }); send({ hooks }); }} onClose={() => setSub("")}><Toggle title="Run the shared scripts too" note="The ones in Settings for all games and emulators" on={!p.skipSharedHooks} set={(v) => send({ skipSharedHooks: !v })} /></Scripts>;
  if (sub === "watchdir") return <PickPath title="Where the game runs from" folder start={p?.dir} onPick={(watch) => send({ watch })} onClose={() => setSub("")} />;
  if (sub === "watch") return <Sheet key="watch" label="Play time" side onClose={() => setSub("")}><h1>What counts as playing</h1><p class="lead">Universal follows the game's own program. If play time stops early or never stops, point it at the right place.</p><Item title="Work it out" value={!p?.watch ? "✓" : undefined} onClick={() => { send({ watch: "" }); setSub(""); }} /><Item title="Anything running from a folder" note={p?.watch?.includes("\\") ? p.watch : undefined} value={p?.watch?.includes("\\") ? "✓" : undefined} onClick={() => setSub("watchdir")} /><Name value={p?.watch?.includes("\\") ? "" : p?.watch ?? ""} onSave={(watch) => { send({ watch }); setSub(""); }} /></Sheet>;
  const has = Object.values(p?.hooks ?? {}).filter(Boolean).length;
  return <Sheet key="adv" label="Advanced" side onClose={onClose}><h1>Advanced</h1><Item auto title="Launch options" note={args || undefined} value={args ? undefined : "None"} onClick={onArgs} /><Item title="Ways to start" value={p?.actions?.length ?? "None"} onClick={() => setSub("ways")} /><Item title="Scripts" value={has || "None"} onClick={() => setSub("scripts")} />
    {about.value.hdr !== null && <Toggle title="Turn on HDR" note="Switches Windows to HDR for this game and back afterwards" on={!!p?.hdr} set={(v) => send({ hdr: v || null })} />}<Item title="What counts as playing" note={p?.watch} value={p?.watch ? undefined : "Automatic"} onClick={() => setSub("watch")} /></Sheet>;
}
function Name({ value, onSave }: { value: string; onSave: (t: string) => void }) { const [t, setT] = useState(value); return <><Field value={t} set={setT} placeholder="Or a program, like game.exe" onEnter={() => onSave(t.trim())} />{t.trim() && t !== value && <Item title={`Follow ${t.trim()}`} onClick={() => onSave(t.trim())} />}</>; }

export function Lists({ e, onClose }: { e: Entry; onClose: () => void }) {
  return <ManyOf title="Your lists" value={e.lists ?? []} known={[...new Set(library.value.flatMap((x) => x.lists ?? []))].sort()} onSave={(lists) => setEntry(e.id, { lists })} onClose={onClose} />;
}

/** Everything that isn't needed every day. */
export function More({ e, which, path, github, onFiles, onClose, onExit, onSub }: { e: Entry; which?: string; path?: string; github?: string; onFiles: () => void; onClose: () => void; onExit: () => void; onSub: (s: "match" | "edit" | "art" | "lists" | "gone" | "uninstall" | "join") => void }) {
  const [p, setP] = useState<Page | null>(null); useEffect(() => { loadPage(e.id).then(setP).catch(() => {}); }, []);
  return <Sheet key="more" label="More" side onClose={onClose}><h1>More</h1>{playable(e) && <Item title="Edit details" note="Name, description, genres, your notes and score" onClick={() => onSub("edit")} />}<Item title="Artwork" onClick={() => onSub("art")} />{playable(e) && <Item title="Your lists" note={e.lists?.join(", ") || undefined} value={e.lists?.length ? undefined : "None"} onClick={() => onSub("lists")} />}
    {!playable(e) && <EditName e={e} />}
    <Pick title="Shelf" value={e.kind} options={[["game", "Games"], ["port", "PC ports"], ["launcher", "Launchers"], ["emulator", "Emulators"], ["app", "Apps"], ["tool", "Everything else"], ...(e.kind === "rom" ? [["rom", "ROMs"] as ["rom", string]] : [])]} set={(kind) => setEntry(e.id, { kind })} />
    {playable(e) && !which && <Item title="Add an edition" note="When another entry is the same game" onClick={() => onSub("join")} />}
    {p?.manual && <Item title="Read the manual" onClick={() => call("entry.manual", { id: e.id }).catch(fail)} />}{path && <Item title="Show in Files" note={path} onClick={onFiles} />}
    {!e.none && e.installed && <Item title="Put a shortcut on the desktop" note="Starts it with Universal" onClick={() => call("entry.shortcut", { id: e.id }).then(() => toast("It's on your desktop")).catch(fail)} />}{playable(e) && e.kind !== "rom" && <Item title="Wrong game?" note="When the picture and description belong to another one" onClick={() => onSub("match")} />}{playable(e) && <Item title="Look up details again" onClick={() => { onExit(); call("entry.refresh", { id: e.id }).then(() => toast("Looking it up")).catch(fail); }} />}
    {which && !e.hidden && <Item title="Hide this edition" note={which} onClick={() => { setEntry(e.id, { hidden: true }, true); onExit(); }} />}<Item title={e.hidden ? "Show in library" : "Hide from library"} onClick={() => { setEntry(e.id, { hidden: !e.hidden }); onExit(); }} /><Item danger title="Remove from library" note={which} onClick={() => onSub("gone")} />{(github || e.recomp || p?.canUninstall) && <Item danger title="Uninstall" note={which} onClick={() => onSub("uninstall")} />}</Sheet>;
}
function EditName({ e }: { e: Entry }) { const [on, setOn] = useState(false); return <><Item title="Rename" onClick={() => setOn(true)} />{on && <Write title="Rename" value={e.name} placeholder="Name" onClose={() => setOn(false)} onSave={(t) => setEntry(e.id, { name: t || e.name })} />}</>; }
