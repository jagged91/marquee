import type { ComponentChildren } from "preact";
import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { call } from "../bridge";
import { busy, FIXED, GROUPS, matches, plain, pool, run, SORTS, VALUES, type Group, type View } from "../filter";
import { Ask, From, Glyph, Item, playedFor, Pick, Sheet, storeName, Toggle, usePad, Write } from "../components";
import { art, gameOf, games, gather, installed, marking, fail, launch, library, page, screen, setSettings, settings, sysById, toast, type Entry } from "../state";
import { sfx } from "../sfx";
import { say } from "../words";
import { Box, sized } from "../deck";

/** One view per list, so going back to Games finds it the way you left it. */
export const views = signal<Record<string, View>>({});
export const viewOf = (k: string): View => views.value[k] ?? plain();
export const setView = (k: string, v: View) => { views.value = { ...views.value, [k]: v }; };
export const label = (g: Group, v: string) => (g === "source" ? (v === "port" ? "PC ports" : v === "rom" ? "Console games" : v === "pc" ? "Other PC games" : storeName(v)) : g === "system" ? sysById.value.get(v)?.name ?? v : v);

/** Everything about narrowing a list down, in one place. */
export function FilterSheet({ k, base, onClose, onSelect, children }: { children?: ComponentChildren; k: string; base?: Entry[]; onClose: () => void; onSelect?: () => void }) {
  const v = viewOf(k), f = v.filter; const [group, setGroup] = useState<Group | null>(null), [saving, setSaving] = useState(false), [managing, setManaging] = useState(false);
  const set = (p: Partial<View["filter"]>) => setView(k, { ...v, filter: { ...f, ...p } });
  const all = base ?? pool(f.hidden ? gather(library.value.filter((e) => e.hidden)) : games.value, f), from = installed(all, f), n = from.filter((e) => matches(e, f)).length;
  const counts = (g: Group) => { const m = new Map<string, number>(); for (const e of from) if (matches(e, f, f.every ? undefined : g)) for (const x of VALUES[g](e)) m.set(x, (m.get(x) ?? 0) + 1); return m; };
  const pickIn = (g: Group, x: string) => { const now = f.pick[g] ?? []; set({ pick: { ...f.pick, [g]: now.includes(x) ? now.filter((y) => y !== x) : [...now, x] } }); };
  if (group) {
    const m = counts(group), order = FIXED[group] ?? (group === "status" ? [...settings.value.statuses, "Not sorted"] : null), on = f.pick[group] ?? [];
    const list = order ? order.filter((x) => m.has(x) || on.includes(x)) : [...new Set([...m.keys(), ...on])].sort((a, b) => (group === "year" || group === "decade" ? b.localeCompare(a) : (m.get(b) ?? 0) - (m.get(a) ?? 0) || a.localeCompare(b))).slice(0, 150);
    return <Sheet key={group} label="Filter" side onClose={() => setGroup(null)} hints={[["a", "On or off"], ["b", "Done"]]}><h1>{GROUPS.find((g) => g[0] === group)![1]}</h1>{list.map((x) => <Item key={x} title={label(group, x)} note={`${(m.get(x) ?? 0).toLocaleString()} ${m.get(x) === 1 ? "game" : "games"}`} value={on.includes(x) ? "✓" : undefined} onClick={() => pickIn(group, x)} />)}{!list.length && <Item title="Nothing to choose from yet" note="Details are still being looked up" onClick={() => setGroup(null)} />}</Sheet>;
  }
  if (saving) return <Write title="Save this filter" lead="It appears next to All and Favorites in Games." value="" placeholder="For example Short RPGs" onClose={() => setSaving(false)} onSave={(name) => { if (!name) return; setSettings({ presets: [...settings.value.presets.filter((p) => p.name !== name), { ...v, name }] }); toast(`Saved as ${name}`); onClose(); }} />;
  if (managing) return <Presets onClose={() => setManaging(false)} />;
  const have = GROUPS.filter(([g]) => (g !== "system" || !base) && (f.pick[g]?.length || new Set(from.flatMap((e) => VALUES[g](e))).size > 1)), full = busy(f) > 0;
  return <Sheet key="main" label="Filter" side onClose={onClose}><h1>Filter</h1><p class="lead">{n.toLocaleString()} {n === 1 ? "game" : "games"}</p>
    {settings.value.showUninstalled && all.some((e) => !e.installed) && <Toggle title="Installed only" note="Stays this way on every tab, until you change it" on={settings.value.installedOnly} set={(installedOnly) => setSettings({ installedOnly })} />}<Item auto title={n === 1 ? "Show it" : `Show these ${n.toLocaleString()}`} onClick={onClose} />{full && <Item title="Clear everything" onClick={() => { setView(k, { ...v, filter: { pick: {} } }); }} />}{children}
    <Toggle title="Favorites only" on={!!f.fav} set={(fav) => set({ fav })} />{!base && <Toggle title="Include console games" on={!!f.roms} set={(roms) => set({ roms })} />}
    <h2>Narrow it down</h2>{have.map(([g, t]) => <Item key={g} title={t} value={f.pick[g]?.map((x) => label(g, x)).join(", ") || "Any"} onClick={() => setGroup(g)} />)}
    <h2>More</h2><Toggle title="Must match every pick" note="Off means any of the picks in a group will do" on={!!f.every} set={(every) => set({ every })} />{!base && <Toggle title="Hidden games" note="Shows only the ones you've hidden" on={!!f.hidden} set={(hidden) => set({ hidden })} />}
    {!base && full && <Item title="Save this filter" onClick={() => setSaving(true)} />}{settings.value.presets.length > 0 && <Item title="Saved filters" value={settings.value.presets.length} onClick={() => setManaging(true)} />}{onSelect && <Item title="Select several games" note="To change them all at once" onClick={() => { onClose(); onSelect(); }} />}
  </Sheet>;
}
function Presets({ onClose }: { onClose: () => void }) {
  const [at, setAt] = useState<string | null>(null), l = settings.value.presets, p = l.find((x) => x.name === at);
  if (p) return <Sheet key={p.name} label={p.name} onClose={() => setAt(null)}><h1 translate={false}>{p.name}</h1><Toggle title="Show as a row on Home" on={!!p.home} set={(home) => setSettings({ presets: l.map((x) => (x.name === p.name ? { ...x, home } : x)) })} /><Item danger title="Delete this filter" note="The games stay" onClick={() => { setAt(null); setSettings({ presets: l.filter((x) => x.name !== p.name) }); if (l.length === 1) onClose(); }} /></Sheet>;
  return <Sheet key="list" label="Saved filters" onClose={onClose}><h1>Saved filters</h1>{l.map((x) => <Item key={x.name} title={x.name} value={x.home ? "On Home" : undefined} onClick={() => setAt(x.name)} />)}</Sheet>;
}
export function SortSheet({ k, onClose }: { k: string; onClose: () => void }) {
  const v = viewOf(k); return <Sheet label="Sort" side onClose={onClose} hints={[["a", "Choose, again to reverse"], ["b", "Done"]]}><h1>Sort by</h1>{SORTS.map(([s, t, up, down]) => <Item key={s} auto={v.sort === s} title={t} value={v.sort === s ? (v.flip ? down : up) : undefined} onClick={() => setView(k, { ...v, sort: s, flip: v.sort === s ? !v.flip : false })} />)}</Sheet>;
}
export const sortedBy = (v: View) => { const s = SORTS.find((x) => x[0] === v.sort)!; return v.flip ? `${s[1]}, ${s[3]}` : s[1]; };

/** Can't decide? One game at a time from whatever is listed. */
export function PickOne({ items, onClose }: { items: Entry[]; onClose: () => void }) {
  const from = useMemo(() => items.filter((e) => e.installed), []); const roll = (not?: Entry) => { const l = from.filter((e) => e !== not); return l[Math.floor(Math.random() * l.length)] ?? from[0]; };
  const [e, setE] = useState<Entry | undefined>(() => roll()); if (!e) return <Ask no="" title="Nothing to pick from" body="None of the listed games are installed." yes="Close" onClose={onClose} onYes={onClose} />;
  const m = [e.facts.genres?.[0], e.facts.released?.slice(0, 4)].filter(Boolean).join(", ");
  return <Sheet label="Pick for me" onClose={onClose}><div class="pickone"><div class="picture" key={e.id} style={e.hero ? { backgroundImage: `url(${art(e.hero)})` } : undefined} aria-hidden="true">{!e.hero && <Box e={e} />}</div><p class="how">How about this one?</p><h1 translate={false} data-long={sized(e.name)}>{e.name}</h1><span class="src"><From e={e} />{(m || e.played > 0) && <span>{[m, playedFor(e.played)].filter(Boolean).map(say).join(", ")}</span>}</span><div class="gos" data-row><button class="go main" data-f data-auto onClick={() => { onClose(); launch(e); }}><i class="fi">{"\uF5B0"}</i>Play this</button><button class="go" data-f onClick={() => { sfx.tab(); setE(roll(e)); }}>Another one</button><button class="go" data-f onClick={() => { onClose(); page.value = e.id; }}>Tell me more</button></div></div></Sheet>;
}

/** Changing many games in one go. */
export function Bulk({ ids, onClose, onDone }: { ids: string[]; onClose: () => void; onDone: () => void }) {
  const [sub, setSub] = useState<"" | "new" | "remove">(""); const only = screen.value.name === "system", all = (set: object, said: string) => { call("entry.setmany", { ids, set, only }).then(() => toast(said)).catch(fail); onDone(); };
  const lists = [...new Set(library.value.flatMap((e) => e.lists ?? []))].sort(), n = `${ids.length} ${ids.length === 1 ? "game" : "games"}`;
  if (sub === "new") return <Write title="New list" value="" placeholder="For example Kids" onClose={() => setSub("")} onSave={(t) => { if (t) all({ addList: t }, `Added ${n} to ${t}`); }} />;
  if (sub === "remove") return <Ask title={`Remove ${n}?`} body="They leave your library and scans won't bring them back. Nothing is deleted from the disk. Undo it in Settings, under Library." yes="Remove" danger onClose={() => setSub("")} onYes={() => { call("entry.banish", { ids: only ? ids : [...new Set(ids.flatMap((i) => gameOf(i)?.eds?.map((e) => e.id) ?? [i]))] }).then(() => toast(`Removed ${n}`)).catch(fail); onDone(); }} />;
  return <Sheet label={n} side onClose={onClose}><h1>{n}</h1><Item title="Add to favorites" onClick={() => all({ fav: true }, `Added ${n} to favorites`)} /><Item title="Remove from favorites" onClick={() => all({ fav: false }, `Removed ${n} from favorites`)} />
    <Pick title="Set status" value={"?" as string} options={[["", "No status"], ...settings.value.statuses.map((s) => [s, s] as [string, string])]} set={(status) => all({ status }, `Changed ${n}`)} />
    <h2>Lists</h2>{lists.map((l) => <Item key={l} title={`Add to ${l}`} onClick={() => all({ addList: l }, `Added ${n} to ${l}`)} />)}{lists.filter((l) => ids.some((i) => library.value.find((e) => e.id === i)?.lists?.includes(l))).map((l) => <Item key={"-" + l} title={`Take out of ${l}`} onClick={() => all({ dropList: l }, `Took ${n} out of ${l}`)} />)}<Item title="Add to a new list" onClick={() => setSub("new")} />
    <h2>Library</h2><Item title="Hide" onClick={() => all({ hidden: true }, `Hid ${n}`)} /><Item title="Show again" onClick={() => all({ hidden: false }, `Showing ${n}`)} /><Item danger title="Remove from library" onClick={() => setSub("remove")} /></Sheet>;
}
/** Marking games in a grid. Returns null when not selecting. */
export function useSelect() {
  const [on, setOn] = useState<Set<string> | null>(null), [bulk, setBulk] = useState(false);
  usePad((b) => { if (!on || bulk) return false; if (b === "b") { sfx.back(); setOn(null); return true; } if (b === "x") { if (on.size) { sfx.select(); setBulk(true); } else toast("Mark a game with A first"); return true; } return false; }, []);
  const flip = (e: Entry) => { const s = new Set(on!); if (!s.delete(e.id)) s.add(e.id); setOn(s); };
  useEffect(() => { marking.value = !!on; return () => { marking.value = false; }; }, [!!on]);
  return { on, start: () => setOn(new Set()), flip, bar: on && <div class="selecting"><b>{on.size} selected</b><span><Glyph b="a" /> marks, <Glyph b="x" /> changes them, <Glyph b="b" /> stops</span></div>, sheet: bulk && on ? <Bulk ids={[...on]} onClose={() => setBulk(false)} onDone={() => { setBulk(false); setOn(null); }} /> : null };
}
export const listed = (k: string) => { const v = viewOf(k); return run(installed(v.filter.hidden ? gather(library.value.filter((e) => e.hidden)) : games.value, v.filter), v, settings.value.statuses); };
