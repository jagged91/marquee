import { useEffect, useLayoutEffect, useRef, useState } from "preact/hooks";
import { call } from "../bridge";
import { Bulbs, Glyph, Hints, Item, Pick, Stepper, Toggle, usePad } from "../components";
import { Mark } from "../icons";
import { focusFirst, layer } from "../nav";
import { sfx } from "../sfx";
import { asleep, fail, library, pads, playable, scan, settings, setSettings } from "../state";
import { themeName, Themes } from "../themes";
import { LANGUAGES, say } from "../words";
import { busy, clients, jobOf, loadClients, setting, stage, useClients, type Client } from "./clients";
import { SignInStore } from "./direct";

const STEPS = ["Welcome", "Stores", "Accounts", "Comfort"] as const, LAST = STEPS.length - 1;
const fill = (t: string, ...a: string[]) => a.reduce((s, x, i) => s.replace(`{${i}}`, x), say(t));

/** The first set-up. It can't be skipped as a whole, only single accounts can wait, and it carries on where it was after a restart. */
export function Setup() {
  const s = settings.value, at = Math.min(LAST, Math.max(0, s.setupAt ?? 0)), l = useClients(), box = useRef<HTMLDivElement>(null), [back, setBack] = useState(false);
  const [picks, setPicks] = useState<string[] | null>(s.setupPicks ?? null), [sign, setSign] = useState<{ id: string; walk: boolean } | null>(null);
  // What's on this PC already is picked to begin with.
  useEffect(() => { if (l && !picks) setPicks(l.filter((c) => c.here).map((c) => c.id)); }, [!!l]);
  const first = () => requestAnimationFrame(() => { box.current!.querySelector(".setup-list")!.scrollTop = 0; if (layer() === box.current) focusFirst(box.current!); });
  useLayoutEffect(() => { first(); }, [at]); useEffect(() => { if (l && picks && (at === 1 || at === 2)) requestAnimationFrame(() => { if (layer() === box.current) focusFirst(box.current!, ".setup-main [data-auto]"); }); }, [!!l && !!picks]);
  const go = (to: number) => { setBack(to < at); setSettings({ setupAt: to }); };

  const chosen = picks ?? [], stores = (l ?? []).filter((c) => chosen.includes(c.id));
  const ready = (c: Client) => (c.direct ? c.direct.on : c.here && c.games > 0);
  // Signing in happens here for these. The rest have an app of their own for it.
  const todo = stores.filter((c) => c.direct && !ready(c)).map((c) => c.id);
  const signed = () => { const was = sign!; loadClients(); const next = was.walk ? todo.filter((id) => id !== was.id)[0] : undefined; setSign(next ? { id: next, walk: true } : null); };

  const onward = () => {
    if (at === 0) return go(1);
    if (at === 1) { if (!picks) return; setSettings({ setupPicks: picks }); call<Client[]>("clients.use", { ids: picks }).then((x) => { clients.value = x; if (!scan.value.running && !s.lastFullScan) return call("scan", { full: true }); }).catch(fail); return go(picks.length ? 2 : 3); }
    if (at === 2) return go(3);
    sfx.done(); setSettings({ welcomeDone: true, setupAt: 0, setupPicks: null }); requestAnimationFrame(() => focusFirst());
  };
  const prev = () => { if (at) { sfx.back(); go(at === 3 && !chosen.length ? 1 : at - 1); } };
  // Signing in is the main way on while there's an account left to sign in to. Waiting with the rest is the other one.
  const offer = at === 2 && todo.length > 0, main = () => (offer ? setSign({ id: todo[0], walk: true }) : onward());
  usePad((b) => { if (b === "menu") { sfx.select(); main(); return true; } if (b === "b") { prev(); return true; } return !["up", "down", "left", "right", "a"].includes(b); });

  const next = at === 0 ? "Get started" : offer ? (todo.length > 1 ? "Sign in one after another" : "Sign in") : at === LAST ? "Start playing" : "Continue";
  const [title, lead] = [
    ["Play everything", "A full games console, running on your PC."],
    ["Which stores do you use?", "Only these show up in your library. The ones on this PC are picked already. Summa starts looking for your games when you continue."],
    ["Connect your accounts", stores.some((c) => c.direct) ? "Installed games show up either way. Signing in adds the rest of your games. Summa never sees your store passwords." : "These stores have an app of their own, and you sign in there. It can also wait until later."],
    ["Make it comfortable", "Everything here can be changed later in Settings."]][at];
  const found = library.value.filter((e) => playable(e) && !e.hidden).length, looking = scan.value.running;
  return <div class="setup" data-layer ref={box} data-step={at}>
    <div class="setup-side"><Wordmark /><ol class="setup-steps" aria-label="Progress">{STEPS.map((x, i) => <li key={x} class={i === at ? "on" : i < at ? "past" : ""} aria-current={i === at ? "step" : undefined}><i>{i < at ? "\uE73E" : i + 1}</i><span>{x}</span></li>)}</ol>
      {(looking || at > 1 && found > 0) && <p class="setup-scan" aria-live="off">{looking && <i class="seek"><i /></i>}<b>{fill("{0} found so far", found.toLocaleString())}</b>{looking && <small>{scan.value.stage === "disks" ? `Searching, ${(scan.value.folders ?? 0).toLocaleString()} folders` : scan.value.stage === "sorting" ? "Sorting what was found" : "Asking the store"}</small>}</p>}</div>
    <div class={`setup-main ${back ? "back" : ""}`} key={at}><header>{title && <h1>{title}</h1>}<p class="lead">{lead}</p></header>
      <div class="setup-list" data-scroll="y">{at === 0 ? <Hello /> : at === 1 ? <Stores l={l} picks={chosen} set={setPicks} /> : at === 2 ? <Accounts stores={stores} ready={ready} auto={!offer} sign={(id) => setSign({ id, walk: false })} /> : <Comfort />}</div>
      <div class="setup-next" data-row><button class="go main" data-f data-auto={at === 0 || offer ? "" : undefined} disabled={at === 1 && !picks} onClick={main}>{next}</button>{offer && <button class="go" data-f onClick={onward}>Connect the rest later</button>}{at > 0 && <button class="go" data-f onClick={prev}>Back</button>}</div></div>
    <Hints items={at ? [["a", "Select"], ["b", "Back"], ["menu", next]] : [["a", "Select"]]} />
    {sign && <SignInStore key={sign.id} store={sign.id} by={stores.find((c) => c.id === sign.id)?.direct?.by} onDone={signed} onClose={() => setSign((x) => (x?.id === sign.id ? null : x))} />}</div>;
}
export const Wordmark = () => <h1 class="wordmark" aria-label="Summa"><Mark /><span translate={false}>SUMMA</span></h1>;

/** The language comes first, since everything after it is read in it. */
function Hello() {
  const s = settings.value;
  return <><div class="keys"><span><Glyph b="a" />Play</span><span><Glyph b="x" />Options</span><span><Glyph b="y" />Search</span><span><b class="homebtn" />Quick menu, from anywhere</span></div><p class="small">When an app needs a mouse, a pointer appears. Left stick moves it, <Glyph b="a" /> clicks, <Glyph b="y" /> opens a keyboard.</p>
    <Pick title="Language" value={s.language} options={[["auto", "Same as Windows"], ...LANGUAGES]} set={(language) => { setSettings({ language }).then(() => location.reload()); }} />
    <Item title="Controllers" value={pads.value.length ? undefined : "None connected"} note={pads.value.map((p) => p.name).join(", ") || "Turn one on, or pair it over Bluetooth"} onClick={() => { asleep.value = true; call("winsettings", { page: "bluetooth" }).catch(fail); }} /></>;
}

function Stores({ l, picks, set }: { l: Client[] | null; picks: string[]; set: (p: string[]) => void }) {
  if (!l) return <Bulbs />; const flip = (id: string) => set(picks.includes(id) ? picks.filter((x) => x !== id) : [...picks, id]);
  const tile = (id: string, name: string, note: string | undefined, i: number) => <button key={id} class={`storepick ${picks.includes(id) ? "on" : ""}`} role="checkbox" aria-checked={picks.includes(id)} data-f data-auto={i === 0 ? "" : undefined} onClick={() => flip(id)}><i>{picks.includes(id) ? "\uE73E" : ""}</i><span><b translate={false}>{name}</b>{note && <small>{note}</small>}</span></button>;
  return <div class="picks">{[...l].sort((a, b) => Number(b.here) - Number(a.here)).map((c, i) => tile(c.id, c.name, c.here ? "On this PC" : c.direct ? "Its app isn't needed" : "Not installed", i))}</div>;
}

function Accounts({ stores, ready, auto, sign }: { stores: Client[]; ready: (c: Client) => boolean; auto?: boolean; sign: (id: string) => void }) {
  const done = <span class="ok">Connected</span>;
  const row = (c: Client, i: number) => { const j = jobOf(c), ok = ready(c);
    if (c.direct) return <Item key={c.id} auto={auto && i === 0} title={<span translate={false}>{c.name}</span>} note={c.id === "steam" && !c.here ? "Its app is still needed to play" : ok ? undefined : c.id === "steam" || c.id === "amazon" ? "With a code for your phone" : "On the store's own page"} value={ok ? c.id === "steam" && !c.here ? "Install the app" : done : "Sign in"} onClick={() => (ok ? (setting.value = c.id) : sign(c.id))} />;
    return <Item key={c.id} auto={auto && i === 0} title={<span translate={false}>{c.name}</span>} note={busy(j) ? stage(j!) : ok ? undefined : c.here ? "You sign in inside its own app" : "Needs its own app. You sign in there."} value={busy(j) ? <Bulbs /> : ok ? done : c.here ? "Open" : "Install"} onClick={() => { setting.value = c.id; }} />; };
  return <>{stores.map(row)}</>;
}

function Comfort() {
  const s = settings.value, [auto, setAuto] = useState(false), [themes, setThemes] = useState(false); useEffect(() => { call("autostart").then(setAuto).catch(() => {}); }, []);
  return <><Stepper title="Text and button size" note="Left and right change it. Sit where you'll play." value={s.textSize} min={0.5} max={2.2} step={0.05} text={Math.round(s.textSize * 100) + "%"} set={(textSize) => setSettings({ textSize })} /><Item title="Theme" value={themeName(s.theme)} onClick={() => setThemes(true)} />{themes && <Themes onClose={() => setThemes(false)} />}
    {pads.value.some((p) => p.family === "nintendo") && <Toggle title="Swap A and B" note="Matches the button order on Nintendo controllers" on={s.swapAB} set={(swapAB) => setSettings({ swapAB })} />}<Toggle title="Start Summa when Windows starts" on={auto} set={(on) => { setAuto(on); call("autostart", { on }).catch(fail); }} /></>;
}
