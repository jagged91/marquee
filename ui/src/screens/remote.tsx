import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Ask, Bulbs, Item, Sheet, Toggle, usePad, Write } from "../components";
import { sfx } from "../sfx";
import { fail, jobs, remote, settings, toast } from "../state";
import { stageText } from "./store";

interface Status { on: boolean; state: string; error?: string | null; host?: { name: string; headless: boolean; canHeadless: boolean; own: boolean } | null; name: string; port: number; devices: { id: string; name: string }[] }
const BEST = "Nonary/Vibepollo", PLAIN = "LizardByte/Sunshine";

export function RemotePlay() {
  const s = settings.value, r = remote.value, [at, setAt] = useState<Status | null>(null), [sheet, setSheet] = useState<"" | "pair" | "name" | "best" | "plain">(""), [gone, setGone] = useState<{ id: string; name: string } | null>(null);
  const job = [jobs.value[BEST], jobs.value[PLAIN]].find((j) => j && !j.error && j.stage !== "done");
  useEffect(() => { call<Status>("remote").then(setAt).catch(fail); }, [r.state, r.connected]);
  const set = (p: Record<string, unknown>) => { settings.value = { ...settings.value, ...p }; call<Status>("remote.set", p).then(setAt).catch(fail); };
  if (!at) return <Bulbs />;
  const host = at.host, say = r.connected ? "A device is connected" : r.state === "ready" ? "Ready" : r.state === "starting" ? "Starting" : r.state === "failed" ? "It didn't start" : "Off";
  const get = (repo: string) => call("store.install", { repo }).catch(fail);
  return <><h2>Remote play</h2>
    <p class="lead">Play from a Steam Deck, phone, tablet, TV or another PC with the free Moonlight app. This PC shows up there as its own computer called <b translate={false}>{at.name}</b>.</p>
    {host ? <Toggle title="Turn on when Universal starts" note="Turns off again when you close Universal" on={s.remotePlay} set={(remotePlay) => set({ remotePlay })} />
      : job ? <Item title={job.name} value={stageText(job)} onClick={() => {}} />
      : <><Item title="Get Vibepollo" note="Recommended. Free and open source. Each device gets a screen made for its own size, so your TV can stay off." onClick={() => setSheet("best")} /><Item title="Get Sunshine" note="Free and open source. Your screen changes to the device's size while you play." onClick={() => setSheet("plain")} /></>}
    {host && s.remotePlay && <><Item title="Status" note={r.state === "failed" ? at.error ?? undefined : r.streaming ? <span translate={false}>{[r.streaming.name, `${r.streaming.width} × ${r.streaming.height}`, `${r.streaming.fps} Hz`].filter(Boolean).join(", ")}</span> : undefined} value={say} onClick={() => { if (r.state === "failed") call("remote.set", { remotePlay: true, retry: true }).then(setAt).catch(fail); }} />
      <h2>Devices</h2><Item title="Add a device" note="Open Moonlight on it and choose this PC. It shows a PIN to type here." disabled={r.state !== "ready"} onClick={() => setSheet("pair")} />
      {at.devices.map((d) => <Item key={d.id} title={<span translate={false}>{d.name || "Device"}</span>} value="Remove" onClick={() => setGone(d)} />)}
      <h2>Options</h2><Toggle title="List games in Moonlight too" note="Your favorites and recent games, each one press away. Without it there's only Universal." on={s.remoteGames} set={(remoteGames) => set({ remoteGames })} />
      {host.headless && <Toggle title="Turn off this PC's screens while streaming" note="The device has a screen of its own, so nobody here sees what you play" on={s.remoteAlone} set={(remoteAlone) => set({ remoteAlone })} />}
      <Item title="Name in Moonlight" value={<span translate={false}>{at.name}</span>} onClick={() => setSheet("name")} /></>}
    {host && <><h2>Picture</h2><Item title={host.headless ? "Each device gets its own screen" : "Your screen changes to the device's size"} note={host.headless ? "Universal and your games run at exactly the size of the device, such as 1280 × 800 on a Steam Deck" : "It goes back when you stop. If your screen can't show that size, the picture is scaled."} value={<span translate={false}>{host.name}</span>} onClick={() => {}} />
      {!host.headless && (job ? <Item title={job.name} value={stageText(job)} onClick={() => {}} /> : !host.canHeadless && <Item title="Get a screen for each device" note="Needs Vibepollo in place of Sunshine" onClick={() => setSheet("best")} />)}
      {!host.headless && host.canHeadless && <Item title="No screen driver for devices yet" note="Run Vibepollo's setup again and choose SudoVDA. Then each device gets its own screen." onClick={() => {}} />}</>}
    {sheet === "best" && <Ask title="Install Vibepollo?" body={host ? "Its setup takes the place of Sunshine on this PC, so devices you paired with Sunshine have to be paired again. It also adds a screen driver and a Windows service. Windows will ask for permission." : "Its setup adds a screen driver and a Windows service. Windows will ask for permission."} more="In its setup, choose SudoVDA as the display driver, since Universal can only use that one. Windows will trust the certificate of whoever made that driver." yes="Download and open the setup" onYes={() => get(BEST)} onClose={() => setSheet("")} />}
    {sheet === "plain" && <Ask title="Install Sunshine?" body="Its setup adds a Windows service. Windows will ask for permission." yes="Download and open the setup" onYes={() => get(PLAIN)} onClose={() => setSheet("")} />}
    {sheet === "pair" && <Pin onClose={() => setSheet("")} onPaired={setAt} />}
    {sheet === "name" && <Write title="Name in Moonlight" value={at.name} placeholder="Name" onSave={(t) => set({ remoteName: t.replace(/[^\p{L}\p{N} ._-]/gu, "").slice(0, 40) || "Universal" })} onClose={() => setSheet("")} />}
    {gone && <Ask title="Remove this device?" body="It can't connect again until you add it." yes="Remove" danger onYes={() => call<Status>("remote.forget", { id: gone.id }).then(setAt).catch(fail)} onClose={() => setGone(null)} />}</>;
}

/** Four digits, set with the d-pad: up and down turn a digit, right goes to the next. Number keys work too. */
function Pin({ onClose, onPaired }: { onClose: () => void; onPaired: (s: Status) => void }) {
  const [d, setD] = useState([0, 0, 0, 0]), [at, setAt] = useState(0), [busy, setBusy] = useState(false), [err, setErr] = useState("");
  const turn = (i: number, by: number) => { sfx.move(); setD((x) => x.map((v, k) => (k === i ? (v + by + 10) % 10 : v))); };
  const send = () => { if (busy) return; setBusy(true); setErr(""); call<Status>("remote.pair", { pin: d.join("") }).then((s) => { onPaired(s); sfx.done(); toast("Device added"); onClose(); }).catch((e) => { setErr(e.message); setBusy(false); setAt(0); }); };
  usePad((b) => {
    if (at < 4) {
      if (b === "up") { turn(at, 1); return true; } if (b === "down") { turn(at, -1); return true; }
      if (b === "right" || b === "a") { sfx.move(); setAt(at + 1); return true; } if (b === "left") { if (at) { sfx.move(); setAt(at - 1); } return true; }
    } else { if (b === "left" || b === "up") { sfx.move(); setAt(3); return true; } if (b === "a") { send(); return true; } if (b === "right" || b === "down") return true; }
    return false;
  }, [at, d, busy]);
  useEffect(() => { const k = (e: KeyboardEvent) => { if (/^[0-9]$/.test(e.key) && at < 4) { e.preventDefault(); setD((x) => x.map((v, i) => (i === at ? +e.key : v))); setAt(at + 1); } }; addEventListener("keydown", k); return () => removeEventListener("keydown", k); }, [at]);
  return <Sheet label="Add a device" onClose={onClose} hints={[["a", at < 4 ? "Next" : "Add"], ["b", "Cancel"]]}><h1>Type the PIN from Moonlight</h1><p class="lead">In Moonlight, choose this PC. The PIN is on that screen.</p>
    <div class="pin" translate={false}>{d.map((v, i) => <button key={i} class={i === at ? "on" : ""} onClick={() => { setAt(i); turn(i, 1); }}><i class="fi">{"\uE70E"}</i><b key={v}>{v}</b><i class="fi">{"\uE70D"}</i></button>)}</div>{err && <p class="needs bad">{err}</p>}
    <button class={`item pin-go ${at === 4 ? "on" : ""}`} data-f data-auto="" onClick={send}><span><b>{busy ? "Adding" : "Add"}</b></span></button></Sheet>;
}
