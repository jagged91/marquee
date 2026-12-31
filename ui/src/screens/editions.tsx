import { useMemo, useState } from "preact/hooks";
import { call } from "../bridge";
import { ago, Cover, Field, From, Item, Sheet, sourceName } from "../components";
import { best, byName, fail, games, launch, page, playable, sysById, toast, type Entry } from "../state";
import { say } from "../words";

const ORDER = { game: 0, port: 1, rom: 2 } as Record<string, number>;
/** The same order every time, so the choice is always where it was: PC first, then consoles from new to old, and what isn't installed last. */
export const inOrder = (l: Entry[]) => [...l].sort((a, b) => Number(b.installed) - Number(a.installed) || ORDER[a.kind] - ORDER[b.kind] || (sysById.value.get(b.system!)?.year ?? 0) - (sysById.value.get(a.system!)?.year ?? 0) || sourceName(a).localeCompare(sourceName(b)) || byName(a, b));
/** What tells this edition from another one like it: the name it came with, when that's not the game's. */
const known = (e: Entry, l: Entry[], title: string) => { const n = e.real ?? e.name; return n !== title || l.some((x) => x !== e && sourceName(x) === sourceName(e)) ? n : ""; };

function Row({ e, l, title, auto, mark, onClick }: { e: Entry; l: Entry[]; title: string; auto?: boolean; mark?: boolean; onClick: () => void }) {
  const name = known(e, l, title), when = e.installed ? ago(e.last) : "";
  return <button class={`result edition ${e.installed ? "" : "away"}`} data-f data-id={e.id} data-auto={auto ? "" : undefined} onClick={onClick}><span class="thumb"><Cover e={e} /></span><span><b><From e={e} /></b>{name && <small translate={false}>{name}</small>}</span><small class="where">{!e.installed ? <span>{say("Not installed")}</span> : when && <span>{when}</span>}{mark && <span>✓</span>}</small></button>;
}
/** Which edition to play. The one chosen last is already selected, so pressing A twice carries on as before. */
export function Choose({ g, onClose }: { g: Entry; onClose: () => void }) {
  const l = inOrder(g.eds!), first = best(l);
  return <Sheet label="Which edition?" onClose={onClose} hints={[["a", "Play"], ["b", "Back"]]}><h1 translate={false}>{g.name}</h1><p class="lead">Which edition?</p><div class="results">{l.map((e) => <Row key={e.id} e={e} l={l} title={g.name} auto={e === first} onClick={() => { onClose(); page.value = null; launch(e); }} />)}</div></Sheet>;
}
/** In a game's options: which edition they're about, and putting it right when two aren't the same game. */
export function Editions({ e, eds, onPick, onSplit, onJoin, onClose }: { e: Entry; eds: Entry[]; onPick: (e: Entry) => void; onSplit: () => void; onJoin: () => void; onClose: () => void }) {
  return <Sheet key="editions" label="Editions" side onClose={onClose}><h1>Editions</h1><p class="lead">Each has its own settings and saves. Pick the one to change.</p><div class="results">{eds.map((x) => <Row key={x.id} e={x} l={eds} title={e.name} auto={x.id === e.id} mark={x.id === e.id} onClick={() => onPick(x)} />)}</div>
    <h2>Not right?</h2>{eds.length > 1 && <Item title="This is a different game" note="Gives this edition its own place in the library" onClick={onSplit} />}<Item title="Add an edition" note="When another entry is the same game" onClick={onJoin} /></Sheet>;
}
/** Two entries that are one game. The likely ones are there before anything is typed. */
export function Join({ e, onClose, onDone }: { e: Entry; onClose: () => void; onDone: () => void }) {
  const [q, setQ] = useState(""), plain = (s: string) => s.normalize("NFD").replace(/[^\p{L}\p{N} ]/gu, "").toLowerCase();
  const l = useMemo(() => { const want = plain(q || e.name).split(" ").filter((w) => w.length > (q ? 0 : 2)); if (!want.length) return []; return games.value.filter((x) => playable(x) && !(x.eds ?? [x]).some((y) => y.id === e.id || (e.game && y.game === e.game))).map((x) => { const n = plain(x.name), hit = want.filter((w) => n.includes(w)).length; return { x, hit, far: Math.abs(n.length - plain(e.name).length) }; }).filter((x) => (q ? x.hit === want.length : x.hit >= Math.max(1, Math.ceil(want.length / 2)))).sort((a, b) => b.hit - a.hit || a.far - b.far).slice(0, 30).map((x) => x.x); }, [q, games.value]);
  return <Sheet key="join" label="Add an edition" side onClose={onClose}><h1>Add an edition</h1><p class="lead">{say("Pick the entry that's also {0}. They become one in the library.").replace("{0}", e.name)}</p><Field value={q} set={setQ} placeholder="Part of a name" />
    <div class="results">{l.map((x, i) => <button key={x.id} class="result edition" data-f data-auto={i === 0 ? "" : undefined} onClick={() => { call("entry.join", { id: e.id, with: x.id }).then(() => { toast("They're one game now"); onDone(); }).catch(fail); }}><span class="thumb"><Cover e={x} /></span><span><b translate={false}>{x.name}</b><small><From e={x} /></small></span></button>)}</div>{!l.length && <p class="lead">Nothing here by that name.</p>}</Sheet>;
}
