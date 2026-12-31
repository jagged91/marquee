import { useEffect, useRef, useState } from "preact/hooks";
import { createPortal } from "preact/compat";
import { call, on } from "../bridge";
import { say } from "../words";
import { Ask, Bulbs, Empty, Hints, Item, Sheet, size, usePad } from "../components";
import { music, sfx } from "../sfx";
import { art, fail, library, page, playable, screen, toast, useAside } from "../state";
import { Title } from "./library";

interface Shot { file: string; game: string; at: string; video: boolean; size: number }
const url = (f: string) => "https://captures.universal/" + encodeURIComponent(f);
const when = (at: string) => new Date(at).toLocaleString(undefined, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });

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
