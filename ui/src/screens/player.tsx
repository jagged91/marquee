import { signal } from "@preact/signals";
import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Fi } from "../deck";
import { Glyph, Sheet, type HintSpec } from "../components";
import { sfx } from "../sfx";
import { art, asleep, fail, media, screen, status } from "../state";
import { say } from "../words";

/** The media panel: what's playing in the background, how loud, and where. */
export const player = signal(false);
interface Out { id: string; name: string; current: boolean }
/** Brings the program that plays to the front. */
export const toPlayer = () => { asleep.value = true; call("media.show").catch((e) => { asleep.value = false; fail(e); }); };
export const goTo = (app: string) => say("Go to {0}").replace("{0}", app);
const picture = (p: string) => (/^(data|https?):/.test(p) ? p : art(p));

/** In the bar while something plays, and the way in for a mouse. */
export const OnAir = () => media.value?.plays ? <button class="onair" tabIndex={-1} aria-label="Media" title="Media" onClick={() => { sfx.select(); player.value = true; }}><i class="fi">{"\uE8D6"}</i><b translate={false}>{media.value.title}</b>{!/^(games|system)$/.test(screen.value.name) && <Glyph b="l3" />}</button> : null;

export function Player() {
  const m = media.value, st = status.value, [outs, setOuts] = useState<Out[]>([]), [at, setAt] = useState<string | null>(null), close = () => { player.value = false; };
  useEffect(() => { call<Out[]>("audio").then(setOuts).catch(() => {}); call("status").then((x) => { status.value = x; }).catch(() => {}); }, []);
  const act = (what: string) => () => { call("media.do", { what }).catch(fail); };
  const mute = (on: boolean) => { status.value = { ...status.value, muted: on }; call("mute", { on }).catch(fail); };
  const level = (by: number) => { const s = status.value, n = Math.min(100, Math.max(0, s.volume + by)); if (s.volume < 0) return; sfx.move(); status.value = { ...s, volume: n, muted: false }; if (s.muted) call("mute", { on: false }).catch(fail); call("volume", { level: n }).catch(fail); };
  const pad = (b: string) => {
    if (b === "l3") { sfx.back(); close(); return true; }
    if (b === "lt" || b === "rt" || document.activeElement?.getAttribute("data-k") === "volume" && (b === "left" || b === "right")) { level(b === "rt" || b === "right" ? 5 : -5); return true; }
    return false;
  };
  const hints: HintSpec = [["a", at === "volume" ? st.muted ? "Sound on" : "Mute" : "Select"], ...(st.volume >= 0 ? [["lt+rt", "Volume"] as [string, string]] : []), ["b", "Close"]];
  const buttons = m ? ([["prev", "\uE892", "Previous", m.prev], ["toggle", m.plays ? "\uE769" : "\uE768", m.plays ? "Pause" : "Play", m.toggle], ["next", "\uE893", "Next", m.next]] as const).filter(([, , , can]) => can) : [];
  return <Sheet label="Media" drawer="left" onClose={close} hints={hints} pad={pad}><h1>Media</h1>
    <div class="news player" onFocusCapture={(e) => setAt((e.target as HTMLElement).dataset.k ?? null)}>
      {m ? <><div class="tune">{m.pic ? <img src={picture(m.pic)} alt="" /> : <span class="sleeve"><Fi g={"\uE8D6"} /></span>}<div translate={false}><b>{m.title}</b><small>{[m.artist, m.app].filter(Boolean).join(" · ")}</small></div></div>
        {buttons.length > 0 && <div class="transport" data-row>{buttons.map(([what, icon, name]) => <button key={what} class={what} data-f data-auto={what === "toggle" ? "" : undefined} aria-label={name} title={name} onClick={act(what)}><i class="fi">{icon}</i></button>)}</div>}
        <button class="item" data-f data-k="app" onClick={() => { close(); toPlayer(); }}><i class="fi">{"\uE8A7"}</i><span><b>{goTo(m.app)}</b></span></button></>
        : <p class="lead">Nothing is playing. Start music or a video in any app, and control it from here.</p>}
      {st.volume >= 0 && <><h2>Volume</h2><button class="item" data-f data-k="volume" role="slider" aria-label="Volume" aria-valuemin={0} aria-valuemax={100} aria-valuenow={st.muted ? 0 : st.volume} onClick={() => mute(!st.muted)}><i class="fi">{st.muted ? "\uE74F" : "\uE767"}</i><span><i class="meter"><u style={{ width: (st.muted ? 0 : st.volume) + "%" }} /></i></span><span class="value">{st.muted ? "Muted" : st.volume}</span></button></>}
      {outs.length > 0 && <><h2>Speaker</h2>{outs.map((o) => <button class="item" data-f data-k={"o" + o.id} key={o.id} aria-pressed={o.current} onClick={() => { if (!o.current) call<Out[]>("audio.set", { id: o.id }).then(setOuts).catch(fail); }}><i class="fi">{o.current ? "\uE73E" : "\uE7F5"}</i><span><b translate={false}>{o.name}</b>{o.current && <small>Playing here</small>}</span></button>)}</>}
    </div></Sheet>;
}
