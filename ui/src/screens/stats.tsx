import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Bulbs, Cover, Empty, playedFor, size } from "../components";
import { byId, fail, page, screen } from "../state";
import { setView } from "./browse";
import { plain, type Group } from "../filter";

interface Sum { name: string; seconds: number; count: number }
interface Stats { games: number; installed: number; played: number; seconds: number; size: number; average: number; year: number; top: { id: string; seconds: number }[]; biggest: { id: string; size: number }[]; statuses: { name: string; count: number }[]; unsorted: number; genres: Sum[]; weeks: { from: string; seconds: number }[] }
const time = (s: number) => playedFor(s).replace(" played", "") || "None yet";
const go = (g: Group, v: string) => { setView("games", { ...plain(), filter: { pick: { [g]: [v] }, roms: true } }); screen.value = { name: "games" }; };

/** One measure per chart, so one colour and a plain number at the end of each bar. */
export function Stats() {
  const [s, set] = useState<Stats | null>(null); useEffect(() => { call<Stats>("stats").then(set).catch(fail); }, []);
  if (!s) return <Bulbs />; if (!s.games) return <Empty title="Nothing to count yet" body="Come back once your games are in." />;
  const most = Math.max(1, ...s.top.map((x) => x.seconds)), wide = Math.max(1, ...s.biggest.map((x) => x.size)), g = Math.max(1, ...s.genres.map((x) => x.seconds)), w = Math.max(1, ...s.weeks.map((x) => x.seconds)), st = Math.max(1, ...s.statuses.map((x) => x.count), s.unsorted), peak = s.weeks.reduce((a, b) => (b.seconds > a.seconds ? b : a));
  const day = (d: string) => new Date(d).toLocaleDateString(undefined, { month: "short", day: "numeric" });
  return <div class="stats"><header class="title"><h1>Your library</h1></header>
    <div class="tally" data-f data-auto tabIndex={-1}>{[[s.games.toLocaleString(), "games"], [s.installed.toLocaleString(), "installed"], [Math.round((s.played / s.games) * 100) + "%", "played at least once"], [time(s.seconds), "played in total"], [time(s.average), "on average per played game"], [size(s.size), "on disk"]].map(([n, t]) => <span key={t}><b>{n}</b>{t}</span>)}</div>
    <section data-block data-f tabIndex={-1} class="weeks"><h2>Time played each week</h2>{s.weeks.some((x) => x.seconds) ? <><div role="img" aria-label="Time played each week">{s.weeks.map((x) => <i key={x.from} class={x === s.weeks[s.weeks.length - 1] ? "now" : ""} style={{ height: Math.max(x.seconds ? 3 : 0.6, (x.seconds / w) * 100) + "%" }} title={`${day(x.from)}: ${time(x.seconds)}`}>{x === peak && <em>{time(x.seconds)}</em>}</i>)}</div><p><span>{day(s.weeks[0].from)}</span><span>This week</span></p></> : <p class="lead">Universal counts from now on. Play something and it shows up here.</p>}</section>
    <div class="halves">
      {s.top.length > 0 && <section data-block><h2>Most played</h2>{s.top.map((x) => { const e = byId.value.get(x.id); return e && <button key={x.id} class="bar-row faced" data-f onClick={() => { page.value = x.id; }}><span class="thumb"><Cover e={e} /></span><b translate={false}>{e.name}</b><i><u style={{ width: (x.seconds / most) * 100 + "%" }} /></i><small>{time(x.seconds)}</small></button>; })}</section>}
      <section data-block><h2>Status</h2>{[...s.statuses, { name: "Not sorted", count: s.unsorted }].map((x) => <button key={x.name} class="bar-row" data-f onClick={() => go("status", x.name)}><b>{x.name}</b><i><u style={{ width: (x.count / st) * 100 + "%" }} /></i><small>{x.count.toLocaleString()}</small></button>)}
        {s.genres.some((x) => x.seconds) && <><h2>Genres you play</h2>{s.genres.filter((x) => x.seconds).map((x) => <button key={x.name} class="bar-row" data-f onClick={() => go("genres", x.name)}><b>{x.name}</b><i><u style={{ width: (x.seconds / g) * 100 + "%" }} /></i><small>{time(x.seconds)}</small></button>)}</>}</section>
      {s.biggest.length > 0 && <section data-block><h2>Biggest on disk</h2>{s.biggest.map((x) => { const e = byId.value.get(x.id); return e && <button key={x.id} class="bar-row faced" data-f onClick={() => { page.value = x.id; }}><span class="thumb"><Cover e={e} /></span><b translate={false}>{e.name}</b><i><u style={{ width: (x.size / wide) * 100 + "%" }} /></i><small>{size(x.size)}</small></button>; })}</section>}
    </div></div>;
}
