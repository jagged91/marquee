import { signal } from "@preact/signals";
import { useEffect } from "preact/hooks";
import { call, on } from "../bridge";
import { Bulbs, Item, Sheet, Toggle, Working } from "../components";
import { glyphSpot } from "./home";
import type { Spot } from "../deck";
import { say } from "../words";
import { asleep, fail, forget, jobs, setSettings, settings, toast, type Job } from "../state";
import { SHOP, shopFront } from "./shops";
import { DirectRow, DirectSettings } from "./direct";
import { stageText } from "./store";
import { TorrentSettings } from "./torrents";

/** The stores' own apps: which are here, how many games each has brought, and getting one that isn't. */
export interface Client { id: string; name: string; admin: boolean; quiet: boolean; here: boolean; off: boolean; games: number; installed: number; waiting: boolean; direct?: { on: boolean; by: string } | null; job?: Job | null }
export const clients = signal<Client[] | null>(null), setting = signal<string | null>(null);
export const loadClients = () => call<Client[]>("clients").then((l) => { clients.value = l; }).catch(() => {});
export function useClients() { const done = Object.values(jobs.value).filter((j) => j.repo.startsWith("client:") && (j.stage === "done" || j.error)).length; useEffect(() => { loadClients(); return on("clients", loadClients); }, [done]); return clients.value; }
export const jobOf = (c: Client) => jobs.value["client:" + c.id] ?? c.job ?? undefined; export const busy = (j?: Job) => !!j && !j.error && j.stage !== "done";
const count = (c: Client) => (c.games === 0 ? say("No games found yet") : c.games === 1 ? say("1 game") : say("{0} games, {1} installed").replace("{0}", c.games.toLocaleString()).replace("{1}", c.installed.toLocaleString()));
export const stage = (j: Job) => (j.stage === "finding" ? "Finding its setup" : j.stage === "verifying" ? "Checking who made it" : stageText(j));
const line = (c: Client) => { const j = jobOf(c); return busy(j) ? say(stage(j!)) : c.off ? say("Not in your library") : c.here ? count(c) : say("Not installed"); };

export function StoreApps() {
  const l = useClients(); if (!l) return <Bulbs />; const here = l.filter((c) => c.here), rest = l.filter((c) => !c.here);
  const row = (c: Client) => { const j = jobOf(c); return <Item key={c.id} title={<span translate={false}>{c.name}</span>} note={c.off ? "Not in your library" : c.here ? count(c) : undefined} value={busy(j) ? stage(j!) : c.here ? undefined : "Install"} onClick={() => { setting.value = c.id; }} />; };
  return <>{here.length > 0 && <><h2>On this PC</h2><p class="lead">Summa keeps an eye on these. Games you buy, install or remove show up here by themselves.</p>{here.map(row)}</>}
    {rest.length > 0 && <><h2>Get another store</h2><p class="lead">Summa downloads the store's own setup, checks who signed it and brings in your games once you've signed in.</p>{rest.map(row)}</>}<Listed /><DirectSettings l={l} /><TorrentSettings /></>;
}
/** Whose games the Store tab lists. */
function Listed() {
  const off = settings.value.shopsOff, set = (id: string, on: boolean) => { shopFront.value = undefined; setSettings({ shopsOff: on ? off.filter((x) => x !== id) : [...off, id] }); };
  return <><h2>In the Store tab</h2><p class="lead">Turn off the stores you don't buy from. Summa leaves out their games and doesn't ask them for listings.</p>{Object.entries(SHOP).map(([id, n]) => <Toggle key={id} title={n} note={id === "xbox" ? "With PC Game Pass" : id === "epic" ? "Its free games each week. The rest opens in Epic's own store." : undefined} on={!off.includes(id)} set={(on) => set(id, on)} />)}</>;
}
export const clientSpots = (l: Client[] | null): Spot[] => (l ?? []).filter((c) => !settings.value.shopsOff.includes(c.id)).sort((a, b) => Number(b.here) - Number(a.here)).map((c) => glyphSpot("client:" + c.id, c.name, c.here ? "\uE719" : "\uE896", line(c), () => { setting.value = c.id; }));

/** One store, from nothing to its games being in the library. */
export function StoreApp() { const id = setting.value; useClients(); const c = clients.value?.find((x) => x.id === id); return c ? <One key={c.id} c={c} /> : null; }
function One({ c }: { c: Client }) {
  const j = jobOf(c), close = () => { setting.value = null; }, name = (t: string) => say(t).replace("{0}", c.name);
  const open = () => { close(); asleep.value = true; call("clients.open", { id: c.id }).catch((e) => { asleep.value = false; fail(e); }); };
  const get = () => { forget("client:" + c.id); call("clients.install", { id: c.id }).then(loadClients).catch(fail); };
  const look = () => call<Client[]>("clients.look", { id: c.id }).then((l) => { clients.value = l; toast(line(l.find((x) => x.id === c.id)!)); }).catch(fail);
  if (busy(j)) return <Sheet key="busy" label={c.name} onClose={close}><h1 translate={false}>{name("Getting {0}")}</h1><p class="lead">You can leave. It finishes on its own.</p><div class="progress"><b>{stage(j!)}</b><Working part={j!.stage === "downloading" && j!.total ? j!.done / j!.total : null} /></div><Item auto title="Keep going in the background" onClick={close} />{["finding", "downloading"].includes(j!.stage) && <Item title="Cancel" onClick={() => { call("clients.cancel", { id: c.id }).catch(fail); }} />}</Sheet>;
  if (!c.here) return <Sheet key="get" label={c.name} onClose={close}><h1 translate={false}>{name("Install {0}?")}</h1>{j?.error && j.error !== "Cancelled" && <p class="needs bad">{j.error}</p>}
    {c.id === "xbox" ? <p class="lead">It comes from the Microsoft Store, which opens at the right page.</p> : <><ol class="steps"><li>{c.quiet ? "Summa downloads its setup and runs it for you." : "Summa downloads its setup and opens it. Follow its window."}</li><li>Sign in when the app opens. Summa never sees your password.</li><li>Your games show up here, usually within a minute.</li></ol>{c.admin && <p class="lead">Windows asks for permission along the way. That needs a mouse or keyboard, not a controller.</p>}</>}
    <Item auto title={j?.error ? "Try again" : c.id === "xbox" ? "Open the Microsoft Store" : "Install"} onClick={() => { if (c.id === "xbox") { close(); asleep.value = true; } get(); }} /><DirectRow c={c} />{c.direct?.on && <Item title="Look for new games now" onClick={look} />}<Item title="Not now" onClick={close} /></Sheet>;
  return <Sheet key="here" label={c.name} onClose={close}><h1 translate={false}>{c.name}</h1><p class="lead" translate={false}>{c.games ? count(c) : say("Sign in to it and your games turn up here by themselves.")}</p><Item auto title={c.games ? "Open" : "Open and sign in"} onClick={open} /><Item title="Look for new games now" onClick={look} /><DirectRow c={c} /><Toggle title="Show its games in your library" on={!c.off} set={(on) => call<Client[]>("clients.use", { id: c.id, on }).then((l) => { clients.value = l; }).catch(fail)} /></Sheet>;
}
