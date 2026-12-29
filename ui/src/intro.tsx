import { signal } from "@preact/signals";
import { createPortal } from "preact/compat";
import { useEffect, useRef, useState } from "preact/hooks";
import { call } from "./bridge";
import { Item, PickPath, Sheet, Toggle, usePad } from "./components";
import { fail, settings, setSettings, toast } from "./state";
import { focus } from "./nav";
import { sound } from "./sfx";

export interface Video { id: string; name: string; url: string; from: string; own: boolean }
/** The launch video that's playing, as the app opens or from Settings. */
export const intro = signal<string | null>(null);

/** Any button moves on. A video that can't play is skipped without a word. */
export function Intro({ src, onDone }: { src: string; onDone: () => void }) {
  const v = useRef<HTMLVideoElement>(null), [going, setGoing] = useState(false), over = useRef(false);
  const end = () => { if (over.current) return; over.current = true; setGoing(true); const el = v.current; if (el) { let n = el.volume; const t = setInterval(() => { n -= 0.08; el.volume = Math.max(0, n); if (n <= 0) clearInterval(t); }, 30); } setTimeout(onDone, 420); };
  useEffect(() => { const el = v.current!; el.volume = sound.on ? Math.min(1, sound.volume) : 0; el.play().catch(end); const late = setTimeout(() => { if (el.currentTime === 0) end(); }, 4000); return () => clearTimeout(late); }, []);
  usePad(() => { end(); return true; });
  return createPortal(<div class={`intro ${going ? "going" : ""}`} data-layer onClick={end}><video ref={v} src={src} playsInline onEnded={end} onError={end} /><button class="sr" data-f>Skip</button></div>, document.getElementById("layers")!);
}

export function LaunchVideo({ onClose }: { onClose: () => void }) {
  const s = settings.value, [l, setL] = useState<Video[]>([]), [add, setAdd] = useState(false), [mix, setMix] = useState(false); const load = () => call<Video[]>("intro.list").then(setL).catch(fail); useEffect(() => { load(); }, []);
  // The list arrives after the sheet opens, so the chosen one takes the focus then.
  const first = useRef(true); useEffect(() => { if (!l.length || !first.current) return; first.current = false; const el = document.querySelector<HTMLElement>(".videos .on"); if (el) focus(el, true); }, [l]);
  const use = (id: string) => { setSettings({ launchVideo: id }); }, groups = [...new Set(l.map((x) => x.from))];
  if (add) return <PickPath title="Choose a video" ext={/\.(webm|mp4)$/i} onClose={() => setAdd(false)} onPick={(path) => call<string>("intro.add", { path }).then((id) => { use(id); load(); }).catch(fail)} />;
  if (mix) return <Sheet key="mix" label="Which ones" side onClose={() => setMix(false)}><h1>Surprise me with</h1>{l.map((x) => <Toggle key={x.id} title={x.name} on={!s.launchVideoSkip.includes(x.id)} set={(on) => setSettings({ launchVideoSkip: on ? s.launchVideoSkip.filter((y) => y !== x.id) : [...s.launchVideoSkip, x.id] })} />)}</Sheet>;
  const own = l.find((x) => x.id === s.launchVideo && x.own);
  return <Sheet key="videos" label="Launch video" onClose={onClose} hints={[["a", "Use and play"], ["b", "Back"]]}><h1>Launch video</h1><p class="lead">Plays when Universal starts. Any button skips it.</p>
    <Item auto={s.launchVideo === "random"} title="A different one each time" value={s.launchVideo === "random" ? "✓" : undefined} onClick={() => use("random")} />{s.launchVideo === "random" && <Item title="Which ones" value={l.length - s.launchVideoSkip.filter((x) => l.some((y) => y.id === x)).length} onClick={() => setMix(true)} />}<Item auto={s.launchVideo === "off"} title="None" value={s.launchVideo === "off" ? "✓" : undefined} onClick={() => use("off")} />
    {groups.map((g) => <><h2 key={g}>{g}</h2><div class="videos">{l.filter((x) => x.from === g).map((x) => <button key={x.id} data-f data-auto={x.id === s.launchVideo ? "" : undefined} class={x.id === s.launchVideo ? "on" : ""} aria-label={x.name} onClick={() => { use(x.id); intro.value = x.url; }}><video src={x.url + (x.id === "default" ? "#t=2.9" : "#t=1.4")} preload="metadata" muted /><b>{x.name}</b></button>)}</div></>)}
    <Item title="Add one from this PC" note="A .webm or .mp4 file. It's copied into Universal's folder." onClick={() => setAdd(true)} />{own && <Item danger title={`Remove ${own.name}`} onClick={() => { call("intro.remove", { id: own.id }).then(() => { use("default"); load(); toast("Moved to the Recycle Bin"); }).catch(fail); }} />}</Sheet>;
}
