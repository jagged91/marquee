import type { ComponentChildren } from "preact";
import { createPortal } from "preact/compat";
import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { Ask, Clock, From, Glyph, Hints, Item, Sheet, sourceName, usePad, type HintSpec } from "../components";
import { focus, restore } from "../nav";
import { sfx } from "../sfx";
import { sized } from "../deck";
import { about as hostAbout, notes, art, asleep, byId, fail, leaveQuick, liftVeil, veil, leftGame, media, quitGame, starting, pads, playable, quick, screen, settings, setSettings, sleepAt, status, windows, type Pad, type Win } from "../state";
import { doing, face, loading, openJob, openNote, opens, seen } from "./news";
import { Options } from "./library";
import { goTo, toPlayer } from "./player";

type Tab = "now" | "news" | "open" | "pads" | "sound" | "media" | "power";
interface Game { layout?: boolean; hwnd?: string; rejoin?: boolean; keeps?: boolean; can: string[]; states: unknown[] }
const FACE: Record<Tab, [string, string]> = { now: ["\uF5B0", "Playing"], open: ["\uE7C4", "Windows"], pads: ["\uE7FC", "Controllers"], sound: ["\uE767", "Sound"], media: ["\uE8D6", "Music"], news: ["\uEA8F", "Notifications"], power: ["\uE7E8", "Power"] };

const Act = ({ icon, title, note, onClick, auto, danger, children, disabled }: { icon?: string; title: string; note?: ComponentChildren; onClick: () => void; auto?: boolean; danger?: boolean; children?: ComponentChildren; disabled?: boolean }) =>
  <button class={`act ${danger ? "danger" : ""}`} data-f data-auto={auto ? "" : undefined} disabled={disabled} onClick={onClick}>{children ?? <i class="fi">{icon}</i>}<b>{title}</b>{note && <small>{note}</small>}</button>;

/** Press home, from anywhere. The game waits behind it; B goes straight back. */
export function QuickMenu() {
  const q = quick.value!; const root = useRef<HTMLDivElement>(null); const w = windows.value.find((x) => x.hwnd === q.hwnd), e = q.id ? byId.value.get(q.id) : undefined;
  const tabs: Tab[] = [...(w ? ["now" as Tab] : []), ...(windows.value.length > 0 ? ["open" as Tab] : []), "pads", "sound", ...(media.value ? ["media" as Tab] : []), ...(loading.value.length || notes.value.length ? ["news" as Tab] : []), "power"];
  const [picked, setTab] = useState<Tab>(q.tab ?? tabs[0]); const tab = tabs.includes(picked) ? picked : tabs[0];
  const [sure, setSure] = useState<"" | "restart" | "shutdown" | "signout" | "quit" | "reset" | "rejoin">(""), [win, setWin] = useState<Win | null>(null), [pad, setPad] = useState<Pad | null>(null), [asking, setAsking] = useState(false), [timer, setTimer] = useState(false);
  const [game, setGame] = useState<Game | null>(null), [tune, setTune] = useState(false), [outs, setOuts] = useState<{ id: string; name: string; current: boolean }[]>([]);
  const shut = () => { quick.value = null; liftVeil(900); }, stay = () => { liftVeil(0); starting.value = null; leftGame(); quick.value = null; }, back = () => { liftVeil(900); leaveQuick(); }, home = () => { stay(); screen.value = { name: "home" }; }, others = windows.value.filter((x) => x.hwnd !== q.hwnd);
  const show = (x: Win) => { shut(); asleep.value = true; call("win.show", { hwnd: x.hwnd }).catch(fail); };
  const go = (d: number) => { sfx.tab(); setTab(tabs[(tabs.indexOf(tab) + d + tabs.length) % tabs.length]); };

  useEffect(() => { call("audio").then(setOuts).catch(() => {}); call("status").then((x) => { status.value = x; }).catch(() => {}); if (e && w) call<Game>("game.menu", { id: e.id }).then(setGame).catch(() => {}); }, [q.id, q.hwnd]);
  useLayoutEffect(() => { const was = document.activeElement as HTMLElement | null; return () => { setTimeout(() => { restore(was); }, 0); }; }, []);
  // The panel's first button is ready to press as soon as the tab changes.
  useLayoutEffect(() => { const el = root.current?.querySelector<HTMLElement>(".panel [data-f]"); if (el && !el.closest(".scrim")) focus(el, true); }, [tab]);
  useEffect(() => { if (tab === "news") seen(); }, [tab, notes.value]);
  usePad((b) => {
    if (b === "b" || b === "menu") { sfx.back(); back(); return true; }
    if (b === "lb" || b === "rb") { go(b === "lb" ? -1 : 1); return true; }
    if (b === "x" && tab === "open") { const h = (document.activeElement as HTMLElement | null)?.dataset.hwnd, x = windows.value.find((v) => v.hwnd === h); if (x) { sfx.select(); setWin(x); } return true; }
    return !["up", "down", "left", "right", "a"].includes(b);
  });

  const rejoin = () => { shut(); call("game.rejoin", { id: e!.id }).catch(fail); }; // saves first when the emulator can
  const stale = !!q.id && q.tab === "pads"; // the host says the game still has the old controllers
  const run = (what: string) => { shut(); call("game.do", { id: e!.id, what }).catch(fail); };
  const power = (what: string) => call("power", { what }).catch(fail);
  const st = status.value, can = (c: string) => game?.can.includes(c);
  const level = (v: number) => { const n = Math.min(100, Math.max(0, v)); sfx.move(); status.value = { ...st, volume: n, muted: false }; if (st.muted) call("mute", { on: false }); call("volume", { level: n }).catch(fail); };
  const hints: HintSpec = [["a", "Select"], ...(tab === "open" ? [["x", "Close it"] as [string, string]] : []), ["b", q.from && w ? (w.game ? "Back to the game" : "Back") : "Close"]];

  const title = tab === "now" ? e?.name ?? w!.title : tab === "open" ? "Switch to" : tab === "pads" ? "Controllers" : tab === "sound" ? "Sound" : tab === "media" ? media.value!.title : tab === "news" ? "Notifications" : "Power";
  const about = tab === "now" ? (e ? sourceName(e) : "App") : tab === "pads" ? (pads.value.length ? "Left to right is player 1, 2, 3. Games pick up a new order the next time they start." : "Turn one on and it'll appear here") : tab === "media" ? [media.value!.artist, media.value!.app].filter(Boolean).join(" · ") : tab === "sound" ? outs.find((o) => o.current)?.name : undefined;

  return createPortal(<div class={`quick ${veil.value || w?.shot ? "" : "plain"} ${asleep.value ? "wait" : ""}`} data-layer ref={root} role="dialog" aria-label="Quick menu" onClick={(ev) => ev.target === ev.currentTarget && back()}>
    {veil.value && veil.value !== "none" ? <><img class="behind now" src={veil.value} alt="" /><img class="behind frost" src={veil.value} alt="" /></> : veil.value ? <div class="behind" /> : w?.shot && <img class="behind" src={art(w.shot)} alt="" />}
    <nav class="bar">{tabs.length > 1 && <Glyph b="lb" />}{tabs.map((t) => <button key={t} class={t === tab ? "on" : ""} tabIndex={-1} aria-pressed={t === tab} onClick={() => { sfx.tab(); setTab(t); }}><i class="fi">{FACE[t][0]}</i>{t === "now" && !(e && playable(e)) ? "Now" : FACE[t][1]}</button>)}{tabs.length > 1 && <Glyph b="rb" />}<div class="status">{pads.value[0]?.wireless && pads.value[0].battery >= 0 && <span><i class="fi">{"\uE7FC"}</i>{pads.value[0].battery}%</span>}<Clock /></div></nav>
    <section class="panel" data-tab={tab} key={tab}><header>{tab === "media" && media.value!.pic && <span class="mini square"><img src={art(media.value!.pic)} alt="" /></span>}<div>{tab === "now" && e ? <span class="src"><From e={e} /></span> : null}<h1 translate={tab === "now" || tab === "media" ? false : undefined} data-long={sized(title)}>{title}</h1>{about && !(tab === "now" && e) && <p>{about}</p>}</div></header>
      {tab === "sound" && st.volume >= 0 && <div class="loud"><i class="meter"><u style={{ width: (st.muted ? 0 : st.volume) + "%" }} /></i><span>{st.muted ? "Muted" : st.volume}</span></div>}
      <div class="acts" data-row data-scroll="x">
        {tab === "now" && <>
          <Act icon={"\uF5B0"} title={e && playable(e) ? "Keep playing" : "Go back to it"} onClick={() => { shut(); call("win.show", { hwnd: w!.hwnd }).catch(fail); }} />
          <Act icon={"\uE8BB"} title={e && playable(e) ? "Quit game" : "Close"} note={e && playable(e) ? "Save in it first" : undefined} onClick={() => { if (e && playable(e)) { quick.value = null; liftVeil(250); quitGame(e, w!.hwnd); } else { shut(); call("win.close", { hwnd: w!.hwnd }).catch(fail); } }} />
          <Act icon={"\uE80F"} title="Home" onClick={home} />
          {others.length > 0 && <Act icon={"\uE7C4"} title="Switch window" note={others.length === 1 ? (others[0].entry && byId.value.get(others[0].entry)?.name) || others[0].title : `${others.length} more open`} onClick={() => { sfx.tab(); setTab("open"); }} />}
          {can("save") && <Act icon={"\uE74E"} title="Save here" onClick={() => run("save")} />}
          {can("load") && <Act icon={"\uE7A7"} title="Load last save" onClick={() => run("load")} />}
          {can("fast") && <Act icon={"\uEB9D"} title="Fast forward" note="Again for normal speed" onClick={() => run("fast")} />}
          {can("reset") && <Act icon={"\uE72C"} title="Restart game" onClick={() => setSure("reset")} />}
          {q.from && <><Act icon={"\uE722"} title="Take a screenshot" note="Or hold home and press View" onClick={() => { shut(); asleep.value = true; call("capture", { hwnd: w!.hwnd }).catch(fail); }} /><Act icon={"\uE714"} title="Record" note="Starts and stops Xbox Game Bar" onClick={() => { shut(); asleep.value = true; call("capture.video", { hwnd: w!.hwnd }).catch(fail); }} /></>}
          {can("menu") && <Act icon={"\uE713"} title="Emulator settings" onClick={() => run("menu")} />}
          {e && playable(e) && <Act icon={"\uE713"} title="Game settings" onClick={() => setTune(true)} />}
          <Act icon={"\uE962"} title={w!.pointer ? "Turn the pointer off" : "Turn the pointer on"} note={w!.pointer ? "The controller goes straight to it" : "The left stick moves it"} onClick={() => { shut(); call("win.pointer", { hwnd: w!.hwnd, on: !w!.pointer }).catch(fail); }} />
        </>}
        {tab === "open" && [...others, ...(w ? [w] : [])].map((x) => <button key={x.hwnd} class="act window" data-f data-hwnd={x.hwnd} onClick={() => show(x)}>{x.shot ? <img src={art(x.shot)} alt="" /> : x.icon ? <span class="noshot"><img src={art(x.icon)} alt="" /></span> : <i class="fi">{"\uE737"}</i>}<b>{(x.entry && byId.value.get(x.entry)?.name) || x.title}</b>{x === w && q.from && <small>Where you were</small>}</button>)}{tab === "open" && <Act icon={"\uE80F"} title="Home" onClick={home} />}
        {tab === "pads" && <>
          {stale && <Act icon={"\uE72C"} title="Use these now" note={game?.keeps ? "Restarts from here" : "Restarts the game"} onClick={() => game?.keeps ? rejoin() : setSure("rejoin")} />}
          {pads.value.map((p, i) => <Act key={p.key} title={p.name} note={p.battery < 0 ? "Connected" : p.wireless ? `${p.battery}%` : "Plugged in"} onClick={() => setPad(p)}><span class="seat">{i + 1}</span></Act>)}
          {!stale && game?.rejoin && <Act icon={"\uE72C"} title="Use these now" note={game?.keeps ? "Restarts from here" : "Restarts the game"} onClick={() => game?.keeps ? rejoin() : setSure("rejoin")} />}
          {game?.layout && <Act icon={"\uE7FC"} title="Button layout" note="Buttons, trackpads and gyro in Steam" onClick={() => { shut(); call("steam.layout", { id: q.id! }).catch(fail); }} />}
          {pads.value.length > 1 && <Act icon={"\uE8CB"} title="Set the order" note="Each player presses A" onClick={() => setAsking(true)} />}
          <Act icon={"\uE702"} title="Add a controller" note="Bluetooth" onClick={() => { shut(); asleep.value = true; call("winsettings", { page: "bluetooth" }).catch(fail); }} />
          <Act icon={"\uE713"} title={settings.value.setUpPads ? "Emulators set up" : "Emulators left alone"} note={settings.value.setUpPads ? "Players are matched for you" : "They keep their own order"} onClick={() => setSettings({ setUpPads: !settings.value.setUpPads })} />
        </>}
        {tab === "sound" && <>
          {st.volume >= 0 && <><Act icon={"\uE738"} title="Quieter" onClick={() => level(st.volume - 5)} /><Act icon={"\uE710"} title="Louder" onClick={() => level(st.volume + 5)} /><Act icon={st.muted ? "\uE767" : "\uE74F"} title={st.muted ? "Sound on" : "Mute"} onClick={() => { status.value = { ...st, muted: !st.muted }; call("mute", { on: !st.muted }).catch(fail); }} /></>}
          {outs.length > 1 && outs.map((o) => <Act key={o.id} icon={o.current ? "\uE73E" : "\uE7F5"} title={o.name} note={o.current ? "Playing here" : undefined} onClick={() => call("audio.set", { id: o.id }).then(setOuts).catch(fail)} />)}
        </>}
        {tab === "media" && ([["toggle", media.value!.plays ? "\uE769" : "\uE768", media.value!.plays ? "Pause" : "Play", media.value!.toggle], ["next", "\uE893", "Next", media.value!.next], ["prev", "\uE892", "Previous", media.value!.prev]] as const).map(([what, icon, t, can]) => <Act key={what} icon={icon} title={t} disabled={!can} onClick={() => call("media.do", { what }).catch(fail)} />)}{tab === "media" && <Act icon={"\uE8A7"} title={goTo(media.value!.app)} onClick={() => { shut(); toPlayer(); }} />}
        {tab === "news" && <>{loading.value.map((j) => <Act key={j.repo} icon={j.stage === "paused" ? "\uE769" : "\uE896"} title={j.name} note={doing(j)} onClick={() => { stay(); openJob(j); }} />)}{notes.value.map((n) => <Act key={n.title} icon={face(n)} title={n.title} note={n.body} onClick={() => { if (!opens(n)) return; stay(); openNote(n); }} />)}{notes.value.length > 0 && <Act icon={"\uE74D"} title="Clear all messages" onClick={() => call("notes", { clear: true }).catch(fail)} />}</>}
        {tab === "power" && <>
          <Act icon={"\uE8BB"} title="Quit Summa" onClick={() => setSure("quit")} />{(q.from || screen.value.name !== "home") && <Act icon={"\uE80F"} title="Home" onClick={home} />}<Act icon={"\uE713"} title="Settings" onClick={() => { stay(); screen.value = { name: "settings" }; }} />
          <Act icon={"\uE7F4"} title="Desktop" note="Home brings you back" onClick={() => { shut(); call("desktop").catch(fail); }} />
          <Act icon={"\uE708"} title="Sleep" onClick={() => { shut(); power("sleep"); }} /><Act icon={"\uE916"} title="Sleep timer" note={sleepAt.value ? `Sleeps at ${new Date(sleepAt.value).toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })}` : "Off"} onClick={() => setTimer(true)} /><Act icon={"\uE777"} title="Restart" onClick={() => setSure("restart")} /><Act icon={"\uE7E8"} title="Shut down" onClick={() => setSure("shutdown")} />{hostAbout.value.hibernate && <Act icon={"\uE823"} title="Hibernate" onClick={() => { shut(); power("hibernate"); }} />}<Act icon={"\uE72E"} title="Lock" onClick={() => { shut(); power("lock"); }} /><Act icon={"\uF3B1"} title="Sign out" onClick={() => setSure("signout")} />
        </>}
      </div>
    </section>
    <Hints items={hints} />
    {timer && <Sheet label="Sleep timer" onClose={() => setTimer(false)}><h1>Sleep timer</h1>{[0, 15, 30, 60, 90, 120].map((m, i) => <Item key={m} auto={i === 0} title={m ? `In ${m} minutes` : "Off"} onClick={() => { call("timer", { minutes: m }).catch(fail); setTimer(false); }} />)}</Sheet>}
    {sure === "reset" && <Ask title={`Restart ${e!.name}?`} body="Anything you haven't saved is lost." yes="Restart" danger onClose={() => setSure("")} onYes={() => run("reset")} />}
    {sure === "rejoin" && <Ask title="Use these controllers now?" body="The game has to restart. Anything you haven't saved is lost." yes="Restart" danger onClose={() => setSure("")} onYes={rejoin} />}
    {tune && e && <Options key={e.id} e={e} at="settings" onClose={() => setTune(false)} />}{sure && sure !== "reset" && sure !== "rejoin" && <Ask title={{ restart: "Restart this PC?", shutdown: "Shut down this PC?", signout: "Sign out of Windows?", quit: "Quit Summa?" }[sure]} body={sure === "quit" ? "Windows goes back to how they were. Anything open stays open." : windows.value.length ? `${windows.value.length} ${windows.value.length === 1 ? "thing is" : "things are"} still open. Save your game first.` : "Nothing else is open."} yes={{ restart: "Restart", shutdown: "Shut down", signout: "Sign out", quit: "Quit" }[sure]} danger onClose={() => setSure("")} onYes={() => (sure === "quit" ? call("quit") : power(sure))} />}
    {win && <Sheet label={win.title} onClose={() => setWin(null)}><h1>{win.title}</h1><Item auto title="Go to it" onClick={() => { shut(); call("win.show", { hwnd: win.hwnd }).catch(fail); }} /><Item title="Close" onClick={() => { call("win.close", { hwnd: win.hwnd }).catch(fail); setWin(null); }} /><Item danger title="Force it to close" note="For when it's stuck. Unsaved progress is lost." onClick={() => { call("win.kill", { hwnd: win.hwnd }).catch(fail); setWin(null); }} /></Sheet>}
    {pad && <Sheet label={pad.name} onClose={() => setPad(null)}><h1 translate={false}>{pad.name}</h1><p class="lead">Player {pads.value.findIndex((p) => p.key === pad.key) + 1}</p>{pads.value.map((p, i) => p.key !== pad.key && <Item key={p.key} title={`Make this player ${i + 1}`} onClick={() => { call("pads.seat", { key: pad.key, player: i }).catch(fail); setPad(null); }} />)}<Item title="Which one is it?" note="Makes it vibrate" onClick={() => call("pads.identify", { key: pad.key }).catch(fail)} /></Sheet>}
    {asking && <Seats onClose={() => setAsking(false)} />}
  </div>, document.getElementById("layers")!);
}

/** Everyone presses A in turn. The first is player 1. */
export function Seats({ onClose }: { onClose: () => void }) {
  const [keys, setKeys] = useState<string[]>([]);
  useEffect(() => { call("pads.ask", { on: true }).catch(fail); const off = on("padask", (d) => { setKeys(d.keys); sfx.select(); if (d.done) setTimeout(onClose, 900); }); return () => { off(); call("pads.ask", { on: false }).catch(() => {}); }; }, []);
  return <Sheet label="Set the order" onClose={onClose} hints={[["a", "That's me"], ["b", "Done"]]}><h1>{keys.length < pads.value.length ? `Player ${keys.length + 1}, press A` : "All set"}</h1><p class="lead">Press it on the controller you're holding.</p>
    <div class="seats" data-f data-auto="" tabIndex={-1}>{pads.value.map((_, i) => { const p = pads.value.find((x) => x.key === keys[i]); return <span key={i} class={p ? "taken" : ""}><span class="seat">{i + 1}</span><b>{p?.name ?? "Waiting"}</b></span>; })}</div></Sheet>;
}
