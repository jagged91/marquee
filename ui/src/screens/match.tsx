import { signal } from "@preact/signals";
import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Bulbs, Field, Item, Sheet } from "../components";
import { say } from "../words";
import { art, byId, fail, page, toast, type Entry } from "../state";
import { AppSquare } from "./home";

interface Hit { name: string; from: string; steam?: string; year?: string; by?: string; pic?: string }
/** A game that was just added from somewhere without a sheet of its own. */
export const match = signal<Entry | null>(null);
export function MatchNew() { const e = match.value; return e ? <Match key={e.id} e={e} onClose={() => { match.value = null; }} onDone={() => { match.value = null; page.value = e.id; }} /> : null; }

/** "Which game is this?" Its name, picture and description come from the one that's picked. */
export function Match({ e, onClose, onDone }: { e: Entry; onClose: () => void; onDone: () => void }) {
  const [t, setT] = useState(e.name), [l, setL] = useState<Hit[] | null>(null), [busy, setBusy] = useState(false);
  const find = (name: string) => { if (!name.trim()) return; setL(null); call<Hit[]>("match.search", { name }).then(setL).catch((x) => { fail(x); setL([]); }); }; useEffect(() => { find(e.name); }, []);
  const take = (h?: Hit) => { setBusy(true); call("entry.match", { id: e.id, name: h?.name ?? t, steam: h?.steam ?? null, bare: !h }).then(() => { toast(say("{0} is in Games").replace("{0}", h?.name ?? t)); onDone(); }).catch((x) => { fail(x); setBusy(false); }); };
  return <Sheet label="Which game is this?" side onClose={onClose}><h1>Which game is this?</h1><p class="lead">{say("Its name, picture and description will come from the one you pick.")}</p><Field value={t} set={setT} placeholder="Name" onEnter={() => find(t)} /><Item title="Search" onClick={() => find(t)} />
    {!l || busy ? <Bulbs /> : <>{l.length > 0 ? <h2>Found</h2> : <p class="lead">Nothing found by that name.</p>}
      {l.map((h, i) => <button class="moment pick-game" key={h.from + h.name} data-f data-auto={i === 0 ? "" : undefined} onClick={() => take(h)}><span class="boxed">{h.pic && <img src={art(h.pic)} alt="" />}</span><span><b translate={false}>{h.name}</b><small translate={false}>{[h.year, h.by, h.from].filter(Boolean).join(", ")}</small></span></button>)}
      <Item auto={!l.length} title="None of these" note="Keep the name typed above, without a picture" onClick={() => take()} /></>}</Sheet>;
}

/** Everything that was found and not recognized, one press away from being a game. */
export function Unknown({ onClose }: { onClose: () => void }) {
  const [l, setL] = useState<{ id: string; path: string; likely: boolean }[] | null>(null), [at, setAt] = useState<string | null>(null), [how, setHow] = useState<"" | "match">(""), [all, setAll] = useState(false);
  useEffect(() => { call("games.unknown").then(setL).catch((x) => { fail(x); onClose(); }); }, []);
  const drop = (id: string) => { setL((x) => x!.filter((y) => y.id !== id)); setAt(null); setHow(""); }, e = at ? byId.value.get(at) : undefined, path = l?.find((x) => x.id === at)?.path;
  if (e && how === "match") return <Match e={e} onClose={() => setHow("")} onDone={() => drop(e.id)} />;
  if (e) return <Sheet key="one" label={e.name} side onClose={() => setAt(null)}><h1 translate={false}>{e.name}</h1><p class="lead" translate={false}>{path}</p>
    <Item auto title="This is a game" note="Next, find its name and picture" onClick={() => setHow("match")} /><Item title="Open it to see" onClick={() => call("launch", { id: e.id }).catch(fail)} />
    <Item title="Not a game" note="It won't be suggested again" onClick={() => { call("entry.notgame", { ids: [e.id] }).catch(fail); drop(e.id); }} /></Sheet>;
  const row = (x: { id: string; path: string }, i: number) => { const g = byId.value.get(x.id); return g && <button class="moment pick-game" key={x.id} data-f data-auto={i === 0 ? "" : undefined} onClick={() => setAt(x.id)}><span class="boxed sq"><AppSquare e={g} /></span><span><b translate={false}>{g.name}</b><small translate={false}>{x.path}</small></span></button>; };
  const some = l?.filter((x) => x.likely) ?? [], rest = l?.filter((x) => !x.likely) ?? [];
  return <Sheet key="list" label="Programs that might be games" side onClose={onClose}><h1>Programs that might be games</h1>{!l ? <Bulbs /> : <>
    <p class="lead">{some.length ? "These look like games but aren't in any store or list Universal knows." : "Nothing left looks like a game."}</p>{some.map(row)}
    {rest.length > 0 && (all ? <><h2>Other programs</h2>{rest.map((x, i) => row(x, some.length + i))}</> : <Item auto={!some.length} title="Show other programs too" value={rest.length} onClick={() => setAll(true)} />)}
    {some.length > 1 && <Item title="None of the first ones are games" note="Stops suggesting them" onClick={() => { call("entry.notgame", { ids: some.map((x) => x.id) }).catch(fail); setL(rest); }} />}</>}</Sheet>;
}
