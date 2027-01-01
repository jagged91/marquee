import { SystemFiles } from "./needs";
import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Bulbs, Item, Pick, Sheet } from "../components";
import { byId, fail, launch, library, setSettings, settings, sysById, type Entry } from "../state";
import { say } from "../words";
import { EmuItem, systemCounts, type Copy } from "./library";

type Values = Record<string, string>;
interface Tweak { id: string; title: string; note?: string; usual: string; choices: [string, string][] }
/** What a console's emulator lets Universal change. */
interface Can { uses?: string; managed: boolean; shared: boolean; app?: string; emulators: Copy[]; options?: Tweak[]; levels?: Record<string, Values> | null }
/** What a graphics preset comes to on this PC. */
interface Fit { auto: string; card?: string; processor: string; lines: number; aims: Record<string, number> }

/** What people change most in RetroArch, for every console it plays. The first choice is the usual one. */
const T = (id: string, title: string, note: string | undefined, choices: [string, string][]): Tweak => ({ id, title, note, usual: choices[0][0], choices });
const SHARED: Tweak[] = [
  T("shape", "Aspect ratio", undefined, [["game", "Original"], ["full", "Stretch to full screen"], ["wide", "16:9"], ["tv", "4:3"], ["pixels", "Square pixels"]]),
  T("look", "Screen filter", "Recreates the look of older screens", [["plain", "None"], ["tv", "CRT"], ["handheld", "LCD grid"]]),
  T("edges", "Scaling filter", undefined, [["sharp", "Nearest"], ["soft", "Bilinear"]]),
  T("whole", "Integer scaling", "Every pixel the same size, with a border around the game", [["off", "Off"], ["on", "On"]]),
  T("delay", "Run-ahead", "Lowers input lag. Needs a faster PC. Turn it off if a game stutters.", [["normal", "Off"], ["less", "1 frame"], ["least", "2 frames"]]),
  T("speed", "Fast forward speed", undefined, [["most", "Unlimited"], ["2", "2×"], ["3", "3×"], ["5", "5×"]]),
  T("fps", "Show frame rate", undefined, [["off", "Off"], ["on", "On"]]),
];
const LEVELS: Record<string, [string, string]> = { ultra: ["Ultra", "Renders at {0}p, with the strongest filtering"], high: ["High", "Renders at {0}p, with strong filtering"], medium: ["Medium", "Renders at {0}p, with light filtering"], low: ["Low", "The console's original resolution, for slow PCs"], off: ["Off", "Every emulator keeps its own settings"] };
const useFit = () => { const [fit, setFit] = useState<Fit | null>(null); useEffect(() => { call<Fit>("presets").then(setFit).catch(fail); }, [settings.value.screen]); return fit; };
/** The level behind a choice: what automatic stands for, too. */
const level = (fit: Fit | null, v?: string) => (!v || v === "auto" ? fit?.auto ?? "off" : v);
/** One choice for how good games look. With same, it can also follow the level one step up. */
function Preset({ fit, value, up, same, mine, set }: { fit: Fit; value?: string; up?: string; same?: string; mine?: string; set: (v: string) => void }) {
  const auto = say("Automatic ({0})").replace("{0}", say(LEVELS[fit.auto][0])), name = (v?: string) => (!v || v === "auto" ? auto : say(LEVELS[v][0])), sort = say("Picked for {0}").replace("{0}", [fit.card, fit.processor].filter(Boolean).join(", "));
  const list = Object.entries(LEVELS).map(([id, [t, n]]) => [id, t, say(n).replace("{0}", String(fit.aims[id] ?? ""))] as [string, string, string]);
  return <Pick title="Graphics preset" note={value && mine ? mine : !same && (!value || value === "auto") ? sort : "Resolution, filtering and accuracy of emulated games"} shown={value ? name(value) : name(up)} value={value ?? (same ? "" : "auto")} options={same ? [["", say(same).replace("{0}", name(up))], ...list] : [["auto", auto, sort], ...list]} set={set} />;
}
/** With same, a row can also follow what applies one step up. It shows what that is, and says so once it has its own. */
const Rows = ({ list, value, up = {}, same, mine, set }: { list: Tweak[]; value: Values; up?: Values; same?: string; mine?: string; set: (v: Values) => void }) => <>{list.map((t) => {
  const has = (v?: string) => t.choices.find((c) => c[0] === v), above = has(up[t.id]) ?? has(t.usual)!, own = has(value[t.id]), from = same ?? (has(up[t.id]) ? "Preset ({0})" : undefined);
  return <Pick key={t.id} title={t.title} note={own && mine ? mine : t.note} shown={own ? undefined : above[1]} value={own?.[0] ?? (from ? "" : above[0])} options={from ? [["", say(from).replace("{0}", say(above[1]))], ...t.choices] : t.choices} set={(v) => { const next = { ...value }; if (v) next[t.id] = v; else delete next[t.id]; set(next); }} />;
})}</>;

const useCan = (system: string, id?: string) => { const [can, setCan] = useState<Can | null>(null); useEffect(() => { call<Can>("console.options", { system, id }).then(setCan).catch(fail); }, [system, id, settings.value.systemEmulator[system]]); return can; };
const setConsole = (id: string, v: Values) => { const next = { ...settings.value.consoles }; if (Object.keys(v).length) next[id] = v; else delete next[id]; return setSettings({ consoles: next }); };

/** One console: what its emulator can do, and its own version of what all consoles share. */
export function ConsoleSheet({ id, onClose }: { id: string; onClose: () => void }) {
  const s = settings.value, can = useCan(id), fit = useFit(), mine = s.consoles[id] ?? {}, set = (v: Values) => { setConsole(id, v); }, app = can?.app ? byId.value.get(can.app) : undefined, one = library.value.find((e) => e.kind === "rom" && e.system === id);
  return <Sheet key="console" label={sysById.value.get(id)!.name} side onClose={onClose}><h1 translate={false}>{sysById.value.get(id)!.name}</h1>{!can ? <Bulbs /> : <>
    <p class="lead">{!can.uses ? "No emulator for this console is installed yet. Universal gets one the first time you start a game." : can.managed ? "Applies to every game on this console from the next launch. You can override it for a single game in its options." : "This emulator was here before Universal, so it keeps its own settings."}</p>
    {can.emulators.length > 0 && <EmuItem emus={can.emulators} chosen={s.systemEmulator[id]} set={(k) => { setSettings({ systemEmulator: { ...s.systemEmulator, [id]: k } }); }} />}
    {can.uses && !can.managed && app && <Item title={say("Open {0}").replace("{0}", app.name)} onClick={() => { onClose(); launch(app); }} />}
    {fit && can.levels && <Preset fit={fit} value={mine.preset} up={s.graphics} same="Default ({0})" mine="Only for this console" set={(v) => { const next = { ...mine }; if (v) next.preset = v; else delete next.preset; set(next); }} />}
    {can.options && can.options.length > 0 && <Rows list={can.options} value={mine} up={can.levels?.[level(fit, mine.preset ?? s.graphics)]} set={set} />}
    {one && <SystemFiles key={s.systemEmulator[id] ?? ""} e={one} />}
    {can.shared && <><h2>Picture and speed</h2><Rows list={SHARED} value={mine} up={s.retro} same="Default ({0})" mine="Only for this console" set={set} /></>}
    {can.managed && Object.keys(mine).length > 0 && <Item title="Reset to defaults" note="Clears your changes for this console" onClick={() => set({})} />}</>}</Sheet>;
}

/** The same questions for one game, each following its console until it's changed. */
export function GameTuning({ e, value, now, later, onNow, set, onClose }: { e: Entry; value: Values; now: boolean; later: boolean; onNow: () => void; set: (v: Values) => void; onClose: () => void }) {
  const s = settings.value, can = useCan(e.system!, e.id), fit = useFit(), mine = s.consoles[e.system!], up = { ...can?.levels?.[level(fit, value.preset ?? mine?.preset ?? s.graphics)], ...s.retro, ...mine };
  return <Sheet key="retro" label="Emulator settings" side onClose={onClose}><h1>Emulator settings</h1><p class="lead">These only apply to this game. Defaults are in Settings, under Emulation.</p>{later && <p class="lead">Used the next time it starts.</p>}{!can ? <Bulbs /> : <>
    {now && <Item title="Use these now" note="Restarts from here" onClick={onNow} />}
    {can.options && can.options.length > 0 && <><h2 translate={false}>{sysById.value.get(e.system!)!.name}</h2>{fit && can.levels && <Preset fit={fit} value={value.preset} up={mine?.preset ?? s.graphics} same="Console default ({0})" mine="Only for this game" set={(v) => { const next = { ...value }; if (v) next.preset = v; else delete next.preset; set(next); }} />}<Rows list={can.options} value={value} up={up} same="Console default ({0})" mine="Only for this game" set={set} /></>}
    {can.shared && <><h2>Picture and speed</h2><Rows list={SHARED} value={value} up={up} same="Console default ({0})" mine="Only for this game" set={set} /></>}
    {Object.keys(value).length > 0 && <Item title="Reset to console defaults" onClick={() => set({})} />}</>}</Sheet>;
}

/** The Consoles tab in Settings. */
export function Consoles() {
  const s = settings.value, fit = useFit(), [uses, setUses] = useState<Record<string, { name?: string; managed: boolean }> | null>(null), [open, setOpen] = useState<string | null>(null);
  useEffect(() => { call<Record<string, { name?: string; managed: boolean }>>("console.uses").then(setUses).catch(fail); }, [s.systemEmulator, library.value]);
  const list = systemCounts().filter((x) => uses?.[x.id]);
  return <><h2>Graphics</h2><p class="lead">Applies to emulators Universal installed, from the next launch. A console or a single game can use another preset.</p>{fit ? <Preset fit={fit} value={s.graphics} set={(graphics) => setSettings({ graphics })} /> : <Bulbs />}
    <h2>Defaults</h2><p class="lead">Defaults for every console that runs in RetroArch. A console or a single game can override them.</p><Rows list={SHARED} value={s.retro} set={(retro) => setSettings({ retro })} />
    <h2>Per console</h2>{!uses ? <Bulbs /> : list.map(({ id }) => <Item key={id} title={<span translate={false}>{sysById.value.get(id)!.name}</span>} note={uses[id].name ? <span translate={false}>{uses[id].name}</span> : "No emulator installed"} value={Object.keys(s.consoles[id] ?? {}).length ? "Customized" : undefined} onClick={() => setOpen(id)} />)}{uses && !list.length && <p class="lead">Consoles show up here once you have games for them.</p>}
    {open && <ConsoleSheet id={open} onClose={() => setOpen(null)} />}</>;
}
