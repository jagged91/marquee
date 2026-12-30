import { useEffect, useRef, useState } from "preact/hooks";
import { createPortal } from "preact/compat";
import { call, on } from "../bridge";
import { Box, sized } from "../deck";
import { say } from "../words";
import { low } from "./home";
import { ago, Ask, Bulbs, Empty, Hints, Item, Sheet, size, usePad } from "../components";
import { music, sfx } from "../sfx";
import { art, byId, fail, library, page, playable, screen, toast, useAside, want } from "../state";
import { Title } from "./library";

interface Shot { file: string; game: string; at: string; video: boolean; size: number }
const url = (f: string) => "https://captures.universal/" + encodeURIComponent(f);
const when = (at: string) => new Date(at).toLocaleString(undefined, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });

const ofAll = (got: number, total: number) => say("{0} of {1}").replace("{0}", String(got)).replace("{1}", String(total));
function Win({ x, first, open }: { x: Row0; first: boolean; open: () => void }) {
  const e = byId.value.get(x.id); useEffect(() => { if (e && !e.cover) want(e); }, [x.id]); if (!e) return null;
  return <button class="win" data-f data-id={e.id} data-auto={first ? "" : undefined} onClick={open}><Box e={e} /><span><b translate={false} data-long={sized(e.name)}>{e.name}</b><i class="meter"><u style={{ width: (x.got / x.total) * 100 + "%" }} /></i><small>{ofAll(x.got, x.total)}{x.last && <>, <span>{low(say(ago(x.last)))}</span></>}</small></span></button>;
}
function Small({ s }: { s: Shot }) {
  const [pic, set] = useState<string | null>(null), ref = useRef<HTMLSpanElement>(null);
  useEffect(() => { if (s.video) return; const o = new IntersectionObserver((x) => { if (x[0].isIntersecting) { o.disconnect(); call<string | null>("captures.small", { file: s.file }).then(set).catch(() => {}); } }, { rootMargin: "400px" }); o.observe(ref.current!); return () => o.disconnect(); }, [s.file]);
  return <span class="art" ref={ref}>{s.video ? <><video src={url(s.file) + "#t=1"} preload="metadata" muted /><i class="live">Clip</i></> : pic && <img src={art(pic)} alt="" />}</span>;
}

export function Captures() {
  const [l, setL] = useState<Shot[] | null>(null), [big, setBig] = useState<number | null>(null), [menu, setMenu] = useState<Shot | null>(null), [sure, setSure] = useState<Shot | null>(null), film = useRef<HTMLVideoElement>(null);
  const load = () => call<Shot[]>("captures").then(setL).catch(fail); useEffect(() => { load(); return on("captured", load); }, []);
  useEffect(() => { if (big !== null && l?.[big]?.video) { music.pause(); return () => music.play(); } }, [big]);
  const at = () => l?.find((s) => s.file === (document.activeElement as HTMLElement | null)?.dataset?.file);
  usePad((b) => {
    if (menu || sure) return false;
    if (big !== null) {
      if (b === "b") { sfx.back(); setBig(null); } else if (b === "left" || b === "right") { const n = big + (b === "left" ? -1 : 1); if (l![n]) { sfx.move(); setBig(n); } else sfx.edge(); }
      else if (b === "a") { const v = film.current; if (v) v.paused ? v.play() : v.pause(); else { sfx.back(); setBig(null); } } else if (b === "x") { sfx.select(); setMenu(l![big]); } return true;
    }
    if (b === "x") { const s = at(); if (s) { sfx.select(); setMenu(s); } return true; }
    if (b === "b") { sfx.back(); screen.value = { name: "apps" }; return true; } return false;
  }, [big, l, menu, sure]);
  const clips = l?.filter((s) => s.video).length ?? 0, stills = (l?.length ?? 0) - clips; useAside(l?.length ? [stills && say(stills === 1 ? "1 picture" : "{0} pictures").replace("{0}", stills.toLocaleString()), clips && say(clips === 1 ? "1 clip" : "{0} clips").replace("{0}", clips.toLocaleString())].filter(Boolean).join(", ") : "");
  if (!l) return <Bulbs />;
  if (!l.length) return <><Title text="Captures" /><Empty title="No captures yet" body="While you play, hold the home button and press View. Or press home and choose Take a screenshot." /></>;
  const game = menu && library.value.find((e) => playable(e) && e.name === menu.game);
  return <><Title text="Captures" /><div class="shots four lead-one">{l.map((s, i) => <button key={s.file} class="card window" data-f data-auto={i === 0 ? "" : undefined} data-file={s.file} onClick={() => setBig(i)}><Small s={s} /><span class="name" translate={false}>{s.game || s.file}</span><small>{when(s.at)}</small></button>)}</div>
    {big !== null && l[big] && createPortal(<div class="bigshot whole" data-layer tabIndex={-1}>{l[big].video ? <video ref={film} key={l[big].file} src={url(l[big].file)} autoplay controls={false} /> : <img key={l[big].file} src={url(l[big].file)} alt="" />}<Hints items={[["a", l[big].video ? "Pause" : "Close"], ["x", "Options"], ["b", "Back"]]} /></div>, document.getElementById("layers")!)}
    {menu && <Sheet label="Capture" side onClose={() => setMenu(null)}><h1 translate={false}>{menu.game || menu.file}</h1><p class="lead">{[when(menu.at), size(menu.size)].join(", ")}</p>
      {game && !menu.video && <Item title="Use as this game's background" onClick={() => call("captures.use", { id: game.id, file: menu.file }).then(() => { toast("It's behind the game on Home now"); setMenu(null); }).catch(fail)} />}{game && <Item title="About this game" onClick={() => { setMenu(null); setBig(null); page.value = game.id; }} />}
      <Item title="Delete" danger onClick={() => { setSure(menu); setMenu(null); }} /></Sheet>}
    {sure && <Ask title="Delete this capture?" body="It goes to the Recycle Bin." yes="Delete" danger onYes={() => call("captures.delete", { file: sure.file }).then(() => { setBig(null); load(); }).catch(fail)} onClose={() => setSure(null)} />}</>;
}

// ---------- achievements ----------
export interface Goal { name: string; about?: string; got: boolean; at?: string; share: number; done: number; goal: number; pic?: string }
export interface Goals { total: number; got: number; list: Goal[] }
const share = (n: number) => (n >= 10 ? Math.round(n) : n.toFixed(1)) + "%";
export function Achievements({ g, onClose }: { g: Goals; onClose: () => void }) {
  return <Sheet label="Achievements" side onClose={onClose}><h1>Achievements</h1><p class="lead">{ofAll(g.got, g.total)}</p>{g.list.map((x, i) => <div key={i} class={`goal ${x.got ? "" : "todo"}`} data-f data-auto={i === 0 ? "" : undefined} tabIndex={-1}>{x.pic ? <img src={art(x.pic)} alt="" /> : <span class="nopic"><i class="fi">{"\uE734"}</i></span>}<span translate={false}><b>{x.name}</b>{x.about && <small>{x.about}</small>}</span><em>{x.got && x.at ? new Date(x.at).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : x.goal > 0 ? `${x.done} / ${x.goal}` : x.share ? share(x.share) : ""}</em></div>)}{g.total > g.list.length && <p class="lead">Steam shows the rest on its own page.</p>}</Sheet>;
}
interface Row0 { id: string; total: number; got: number; last?: string; rarest?: number }
export function Trophies() {
  const [l, setL] = useState<Row0[] | null>(null), [open, setOpen] = useState<Goals | null>(null); useEffect(() => { call<Row0[]>("trophies").then(setL).catch(fail); }, []);
  usePad((b) => { if (b !== "b" || open) return false; sfx.back(); screen.value = { name: "apps" }; return true; }, [open]);
  if (!l) return <Bulbs />; if (!l.length) return <><Title text="Achievements" /><Empty title="No achievements yet" body="Ones you unlock in Steam games on this PC appear here." /></>;
  const got = l.reduce((n, x) => n + x.got, 0), full = l.filter((x) => x.got === x.total).length;
  return <><header class="title"><div><h1>Achievements</h1><p>{say(l.length === 1 ? "{0} unlocked in 1 game" : "{0} unlocked in {1} games").replace("{0}", got.toLocaleString()).replace("{1}", l.length.toLocaleString())}{full > 0 && <>, <span>{say("{0} finished completely").replace("{0}", full.toLocaleString())}</span></>}</p></div></header>
    <div class="wins">{l.map((x, i) => <Win key={x.id} x={x} first={i === 0} open={() => call<Goals | null>("entry.trophies", { id: x.id }).then(setOpen).catch(fail)} />)}</div>{open && <Achievements g={open} onClose={() => setOpen(null)} />}</>;
}

// ---------- streaming sites ----------
export const SITES: [string, string, string, string][] = [["youtube", "YouTube", "https://www.youtube.com/", "#c4302b"], ["netflix", "Netflix", "https://www.netflix.com/browse", "#a5121a"], ["prime", "Prime Video", "https://www.primevideo.com/", "#12679b"], ["disney", "Disney+", "https://www.disneyplus.com/", "#1b3f8f"], ["max", "HBO Max", "https://www.hbomax.com/", "#5a2d9c"], ["hulu", "Hulu", "https://www.hulu.com/", "#157a50"], ["crunchyroll", "Crunchyroll", "https://www.crunchyroll.com/", "#b85a14"], ["twitch", "Twitch", "https://www.twitch.tv/", "#6a3fc0"], ["plex", "Plex", "https://app.plex.tv/", "#8a6410"], ["spotify", "Spotify", "https://open.spotify.com/", "#147a3a"], ["ytmusic", "YouTube Music", "https://music.youtube.com/", "#94231f"], ["xcloud", "Xbox Cloud Gaming", "https://www.xbox.com/play", "#1a6b1a"], ["gfn", "GeForce NOW", "https://play.geforcenow.com/", "#4f7a08"], ["luna", "Amazon Luna", "https://luna.amazon.com/", "#6b35b5"]];
