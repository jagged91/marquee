import { useEffect, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { Ask, Bulbs, Empty, Field, Item, Pick, Sheet, Toggle, usePad } from "../components";
import { Box, sized } from "../deck";
import { sfx } from "../sfx";
import { art, byId, fail, screen, setSettings, settings, settingsAt, want } from "../state";
import { say } from "../words";
import { Title } from "./library";

export interface Goal { name?: string; about?: string; got: boolean; at?: string; share: number; done: number; goal: number; worth: number; secret: boolean; pic?: string }
export interface Goals { key: string; source: Source; name?: string; total: number; got: number; list: Goal[] }
type Source = "steam" | "xbox" | "ra";
interface Line { key: string; id?: string; source: Source; name?: string; pic?: string; total: number; got: number; last?: string; rarest?: number }
interface Account { user?: string | null; lapsed: boolean; steam: boolean; xbox: boolean }
const SOURCES: [Source, string][] = [["steam", "Steam"], ["xbox", "Xbox"], ["ra", "RetroAchievements"]], from = (s: Source) => SOURCES.find((x) => x[0] === s)![1];
const ofAll = (got: number, total: number) => say("{0} of {1}").replace("{0}", String(got)).replace("{1}", String(total)), share = (n: number) => (n >= 10 ? Math.round(n) : n.toFixed(1)) + "%";
const day = (at: string) => new Date(at).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" });

/** Everything there is to get in one game. */
export function Achievements({ g, onClose }: { g: Goals; onClose: () => void }) {
  return <Sheet label="Achievements" side onClose={onClose}><h1 translate={g.name ? false : undefined}>{g.name ?? "Achievements"}</h1><p class="lead" translate={false}>{ofAll(g.got, g.total)}, {from(g.source)}</p>
    {g.list.map((x, i) => <div key={i} class={`goal ${x.got ? "" : "todo"} ${x.got && x.share > 0 && x.share < 10 ? "rare" : ""}`} data-f data-auto={i === 0 ? "" : undefined} tabIndex={-1}>{x.pic ? <img src={art(x.pic)} alt="" /> : <span class="nopic"><i class="fi">{x.secret ? "\uE72E" : "\uE734"}</i></span>}
      <span translate={false}><b>{x.secret ? say("Secret achievement") : x.name}</b>{x.secret ? <small>{say("Keep playing to find out")}</small> : x.about && <small>{x.about}</small>}</span>
      <em translate={false}>{x.got ? x.at ? day(x.at) : say("Unlocked") : x.goal > 0 ? `${x.done.toLocaleString()} / ${x.goal.toLocaleString()}` : x.share ? share(x.share) : ""}{x.got && x.share > 0 && x.share < 10 && <small>{share(x.share)}</small>}</em></div>)}
    {g.total > g.list.length && <p class="lead">Steam shows the rest on its own page.</p>}</Sheet>;
}

function Win({ x, pic, first, mixed, open }: { x: Line; pic?: string | null; first: boolean; mixed: boolean; open: () => void }) {
  const e = x.id ? byId.value.get(x.id) : undefined; useEffect(() => { if (e && !e.cover) want(e); }, [x.id]); const name = e?.name ?? x.name; if (!name) return null;
  return <button class="win" data-f data-id={e?.id} data-key={x.key} data-auto={first ? "" : undefined} onClick={open}>{e ? <Box e={e} /> : pic ? <img class="box" src={art(pic)} alt="" /> : <span class="nopic box"><i class="fi">{"\uE734"}</i></span>}
    <span><b translate={false} data-long={sized(name)}>{name}</b><i class="meter"><u style={{ width: (x.got / x.total) * 100 + "%" }} /></i><small>{ofAll(x.got, x.total)}{x.last && `, ${day(x.last)}`}</small>{mixed && <small class="from" translate={false}>{from(x.source)}</small>}</span></button>;
}

/** Achievements from everywhere, most recent first. */
export function Trophies() {
  const [l, setL] = useState<Line[] | null>(null), [open, setOpen] = useState<Goals | null>(null), [only, setOnly] = useState<Source | "">(""), [acc, setAcc] = useState<Account | null>(null), [pics, setPics] = useState<Record<string, string | null>>({});
  useEffect(() => { const load = () => { call<Line[]>("trophies").then(setL).catch(fail); call<Account>("trophies.account").then(setAcc).catch(() => {}); }; load(); return on("trophies", load); }, []);
  useEffect(() => { const urls = [...new Set((l ?? []).filter((x) => x.pic && !(x.pic in pics)).map((x) => x.pic!))]; if (urls.length) call<(string | null)[]>("trophies.pics", { urls }).then((p) => setPics((was) => ({ ...was, ...Object.fromEntries(urls.map((u, i) => [u, p[i] ?? null])) }))).catch(() => {}); }, [l]);
  usePad((b) => { if (b !== "b" || open) return false; sfx.back(); screen.value = { name: "apps" }; return true; }, [open]);
  const connect = () => { settingsAt.value = "achievements"; screen.value = { name: "settings" }; };
  if (!l) return <Bulbs />; if (!l.length) return <><Title text="Achievements" /><Empty title="No achievements yet" body="Ones you unlock in Steam, Xbox and older games appear here. Older games need a free RetroAchievements account."><div class="gos" data-row>{!acc?.user && <button class="go main" data-f data-auto onClick={connect}>Connect RetroAchievements</button>}</div></Empty></>;
  const there = SOURCES.filter(([s]) => l.some((x) => x.source === s)), show = only ? l.filter((x) => x.source === only) : l, got = show.reduce((n, x) => n + x.got, 0), full = show.filter((x) => x.got === x.total).length;
  return <><header class="title"><div><h1>Achievements</h1><p>{say(show.length === 1 ? "{0} unlocked in 1 game" : "{0} unlocked in {1} games").replace("{0}", got.toLocaleString()).replace("{1}", show.length.toLocaleString())}{full > 0 && <>, <span>{say("{0} finished completely").replace("{0}", full.toLocaleString())}</span></>}</p></div></header>
    {(there.length > 1 || acc && (!acc.user || acc.lapsed)) && <div class="chips sources" data-row>{there.length > 1 && [["", "All"] as ["", string], ...there].map(([s, t]) => <button key={s} class={`chip ${only === s ? "on" : ""}`} data-f aria-pressed={only === s} translate={s ? false : undefined} onClick={() => { sfx.select(); setOnly(s); }}>{t}</button>)}{acc && (!acc.user || acc.lapsed) && <button class="chip" data-f onClick={connect}>{acc.lapsed ? "Sign in to RetroAchievements again" : "Connect RetroAchievements"}</button>}</div>}
    <div class="wins">{show.map((x, i) => <Win key={x.key} x={x} pic={x.pic && pics[x.pic]} first={i === 0} mixed={there.length > 1 && !only} open={() => call<Goals | null>("trophies.of", { key: x.key }).then((g) => g && setOpen({ ...g, name: (x.id && byId.value.get(x.id)?.name) || g.name || x.name })).catch(fail)} />)}</div>{open && <Achievements g={open} onClose={() => setOpen(null)} />}</>;
}

// ---------- settings ----------
export function SignIn({ onDone, onClose }: { onDone: (a: Account) => void; onClose: () => void }) {
  const [user, setUser] = useState(settings.value.raUser ?? ""), [password, setPassword] = useState(""), [busy, setBusy] = useState(false), [wrong, setWrong] = useState("");
  const go = () => { if (busy) return; setBusy(true); setWrong(""); call<Account>("trophies.in", { user, password }).then((a) => { onDone(a); onClose(); }).catch((e) => { setWrong(String(e?.message ?? e)); setBusy(false); }); };
  return <Sheet label="Sign in to RetroAchievements" onClose={onClose}><h1>Sign in to RetroAchievements</h1><p class="lead">Your password goes to RetroAchievements once and isn't kept. The emulators sign in with a token instead.</p>
    <Field auto value={user} set={setUser} placeholder="User name" onEnter={go} /><Field secret value={password} set={setPassword} placeholder="Password" onEnter={go} />{wrong && <p class="needs bad">{wrong}</p>}<Item title={busy ? "Signing in" : "Sign in"} onClick={go} /></Sheet>;
}
export function AchievementSettings() {
  const s = settings.value, [a, setA] = useState<Account | null>(null), [sign, setSign] = useState(false), [out, setOut] = useState(false);
  useEffect(() => { const load = () => { call<Account>("trophies.account").then(setA).catch(fail); }; load(); return on("trophies", load); }, []); if (!a) return <Bulbs />;
  return <><h2>While you play</h2><Toggle title="Show new achievements" note="At the bottom of the screen, on top of the game" on={s.trophyPopups} set={(trophyPopups) => setSettings({ trophyPopups })} />
    {s.trophyPopups && <><Toggle title="Play a sound" on={s.trophySound} set={(trophySound) => setSettings({ trophySound })} /><Item title="Show an example" onClick={() => call("trophies.try").catch(fail)} /></>}
    <p class="lead">Steam and Xbox Game Bar can show their own as well. You can turn those off in Steam and in Game Bar.</p>
    <h2>Steam and Xbox</h2><dl class="login" translate={false}><dt>Steam</dt><dd>{say(a.steam ? "Found on this PC" : "Not found on this PC")}</dd><dt>Xbox</dt><dd>{say(a.xbox ? "Found on this PC" : "Not found on this PC")}</dd></dl><p class="lead">Nothing to set up. Xbox achievements are as recent as the last time you opened the game's page in the Xbox app.</p>
    <h2 translate={false}>RetroAchievements</h2><p class="lead">Achievements for older games, made by players. They work in RetroArch and PCSX2 when Summa set them up, from the next time a game starts.</p>
    {a.user && a.lapsed && <p class="needs bad">RetroAchievements doesn't accept the last sign-in anymore. Nothing new is unlocked until you sign in again.</p>}
    {(!a.user || a.lapsed) && <Item title={a.lapsed ? "Sign in again" : "Sign in"} onClick={() => setSign(true)} />}
    {a.user ? <><Pick title="Mode" note="How strict RetroAchievements is" value={s.raHardcore ? "hard" : "casual"} options={[["casual", "Casual", "Saves work everywhere, and games pick up where you left off"], ["hard", "Hardcore", "No loading saves while playing, and games start from the beginning. Counts for more on RetroAchievements."]]} set={(m) => { setSettings({ raHardcore: m === "hard" }); }} />
      <Item title="Sign out" value={<span translate={false}>{a.user}</span>} onClick={() => setOut(true)} /></> : <Item title="Create a free account" note="On retroachievements.org" onClick={() => call("browser", { url: "https://retroachievements.org/createaccount.php" }).catch(fail)} />}
    {sign && <SignIn onDone={setA} onClose={() => setSign(false)} />}{out && <Ask title="Sign out of RetroAchievements?" body="Your achievements stay on your account. Games you play won't unlock new ones until you sign in again." yes="Sign out" onYes={() => call<Account>("trophies.out").then(setA).catch(fail)} onClose={() => setOut(false)} />}</>;
}
