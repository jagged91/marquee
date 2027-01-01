import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Item, Sheet } from "../components";
import { asleep, clashes, fail, setSettings, settings, toast, windows, type Clash } from "../state";

/** At startup only what's new; from Settings everything, dealt with or not. */
export const lookForClashes = (all = false) => call<Clash[]>("conflicts", { all }).then((l) => { if (l.length) clashes.value = l; else if (all) toast("Nothing else is using the home button"); }).catch(all ? fail : () => {});

/** Steam and Windows can answer the home button too. Says which settings do that and how to turn them off. */
export function Clashes() {
  const l = clashes.value, [off, setOff] = useState<string[]>([]);
  // Coming back from Steam or Windows settings: see what's left.
  useEffect(() => { if (l && !asleep.value) call<Clash[]>("conflicts", { all: true }).then((now) => { if (clashes.value) setOff(l.filter((c) => !now.some((n) => n.id === c.id)).map((c) => c.id)); }).catch(() => {}); }, [asleep.value, l]);
  const big = windows.value.some((w) => /^steam/i.test(w.exe) && w.title.includes("Big Picture")); useEffect(() => { if (l && !big && l.every((c) => c.id === "steam-bigpicture")) clashes.value = null; }, [big, l]);
  if (!l) return null;
  const close = () => { clashes.value = null; setOff([]); };
  const fix = (c: Clash) => {
    if (c.fix === "gamebar") { call("gamebar", { on: false }).then(() => setOff([...off, c.id])).catch(fail); return; }
    call(c.fix === "gaming" ? "winsettings" : "steam.settings", { page: c.fix === "gaming" ? "gaming-gamebar" : c.fix === "steam" ? "controller" : "interface" }).then(() => { asleep.value = true; }).catch(fail);
  };
  return <Sheet label="Other programs want the home button" onClose={close}><h1>Other programs want the home button</h1><p class="lead">Universal opens its quick menu with it. These settings make something else open too, so turn them off.</p>
    {l.map((c, i) => <Item key={c.id} auto={i === 0} title={c.title} note={c.body} value={off.includes(c.id) ? "✓" : c.fix === "gamebar" ? "Turn off" : c.fix === "gaming" ? "Open settings" : "Open Steam"} onClick={() => { if (!off.includes(c.id)) fix(c); }} />)}
    <Item title="Done, don't show these again" note="They stay in Settings, under Controllers" onClick={() => { setSettings({ settled: [...new Set([...settings.value.settled, ...l.map((c) => c.id)])] }); close(); }} />
    <Item title="Remind me next time" onClick={close} /></Sheet>;
}
