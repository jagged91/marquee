import { useEffect } from "preact/hooks";
import { speak } from "./words";
import { computed, signal } from "@preact/signals";
import { call, HostError, on } from "./bridge";
import { sfx, sound, music } from "./sfx";
import type { Preset } from "./filter";

export type Kind = "game" | "rom" | "port" | "emulator" | "launcher" | "app" | "tool";
export interface Entry { id: string; name: string; kind: Kind; system?: string; source: string; fav: boolean; hidden: boolean; last?: string; played: number; added: string; input: "auto" | "pad" | "mouse"; borderless?: boolean; emulator?: string | null; versions?: string[]; cover?: string; hero?: string; icon?: string; logo?: string; arted?: boolean; origin?: string; recomp?: string; tile?: string; installed: boolean; status?: string; score?: number | null; lists?: string[]; sort?: string; size: number; count: number; modified?: string; only?: boolean; ways?: string[]; way?: number | null; manual: boolean; none: boolean; facts: Facts;
  /** Shared by every edition of one game. `eds` is only there on an entry that stands for all of them. */
  game?: string; picked?: string; real?: string; eds?: Entry[] }
export interface Facts { genres?: string[]; tags?: string[]; features?: string[]; developers?: string[]; publishers?: string[]; series?: string[]; regions?: string[]; age?: string; released?: string; critic?: number; community?: number; story?: number; extras?: number; full?: number }
export interface Hooks { before?: string | null; started?: string | null; after?: string | null }
export interface CustomEmulator { exe: string; name: string; args: string; systems: string[] }
export interface Note { at: string; title: string; body?: string; do?: string; id?: string; read?: boolean }
export interface Sys { id: string; short: string; name: string; maker: string; year: number; color: string; classic?: boolean }
export interface Win { hwnd: string; title: string; exe: string; entry?: string; shot?: string; icon?: string; game: boolean; pointer: boolean }
export interface Clash { id: string; title: string; body: string; fix: "steam" | "steam-interface" | "gamebar" | "gaming" }
export interface Pad { key: string; name: string; family: "xbox" | "playstation" | "nintendo"; battery: number; wireless: boolean }
export interface Status { volume: number; muted: boolean; battery?: number; charging: boolean; network: "wifi" | "ethernet" | "offline" }
export interface Scan { running: boolean; full?: boolean; stage?: string; folders?: number; roms?: number; exes?: number; at?: string }
export interface Job { repo: string; name: string; stage: string; done: number; total: number; error?: string; entryId?: string; note?: string; input?: string; quiet?: boolean }
export interface Settings { artOnline: boolean; sounds: boolean; borderlessGames: boolean; fullscreenApps: boolean; returnHomeOnExit: boolean; holdMenuForHome: boolean; swapAB: boolean; steamController: boolean; cursorSpeed: number; cursorSize: number; tidyArchives: boolean; directUpdates: boolean; settled: string[]; accent: string; launchVideo: string; startShow: boolean; gameColors: boolean; nintendoButtons: string; font: string; ambient: number; sites: string[]; shopsOff: string[]; mediaApps: Record<string, boolean>; effects: "auto" | "full" | "balanced" | "light"; discordStatus: boolean; discordApp?: string | null; logos: boolean; launchVideoSkip: string[]; browserHome: string; remotePlay: boolean; remoteName: string; remoteGames: boolean; remoteAlone: boolean; extraFolders: string[]; excludedFolders: string[]; systemEmulator: Record<string, string>; steamBridge: boolean; resumeGames: boolean; retro: Record<string, string>; graphics: string; consoles: Record<string, Record<string, string>>; holdStoreGames: boolean; setUpPads: boolean; starterFirst: boolean; lastFullScan?: string; welcomeDone: boolean; setupAt: number; setupPicks?: string[] | null; trophyPopups: boolean; trophySound: boolean; raUser?: string | null; raHardcore: boolean;
  showUninstalled: boolean; installedOnly: boolean; perRow: number; importPlaytime: boolean; scanWhen: "start" | "daily" | "never"; removed: Record<string, string>; statuses: string[]; presets: Preset[]; customEmulators: CustomEmulator[]; hooks: Hooks; emulatorHooks: Record<string, Hooks>; onStart?: string | null; onExit?: string | null; closeLaunchers: boolean;
  homeLayout: "rows" | "one" | "flow" | "list"; contrast: boolean; airy: boolean; theme: string; textSize: number; showNames: boolean; showClock: boolean; showBattery: boolean; backgrounds: boolean; openFirst: boolean; prompts: "auto" | Pad["family"]; soundVolume: number; musicFolder?: string | null; musicVolume: number; language: string; screen?: string | null; backup: "daily" | "weekly" | "never"; backupFolder?: string | null; checkUpdates: boolean }
/** Null follows the setting for all games. */
export interface PerGame { args: string; version: number; emulator: string | null; resume: boolean | null; retro: Record<string, string> | null; steamInput: boolean | null; setUpPads: boolean | null; wii?: string | null }
export type Screen = { name: "home" | "games" | "systems" | "recomps" | "media" | "apps" | "store" | "files" | "settings" | "stats" | "captures" | "trophies" } | { name: "system"; id: string };

export const ready = signal(false);
/** The launch video for this start. */
export const opening = signal<string | null>(null);
export const library = signal<Entry[]>([]);
export const systems = signal<Sys[]>([]);
export const windows = signal<Win[]>([]);
export const pads = signal<Pad[]>([]);
export const status = signal<Status>({ volume: 50, muted: false, charging: false, network: "ethernet" });
export const scan = signal<Scan>({ running: false });
export const jobs = signal<Record<string, Job>>({});
/** Clears what a job last said, before starting it again. */
export const forget = (repo: string) => { const { [repo]: _, ...rest } = jobs.value; jobs.value = rest; };
export const settings = signal<Settings>(null!);
export const about = signal({ version: "", admin: false, hibernate: false, hdr: null as boolean | null });
export const notes = signal<Note[]>([]);
/** Several games are being marked, so the buttons do something else. */
export const marking = signal(false);
export const sleepAt = signal<string | null>(null);
export interface Remote { state: "off" | "starting" | "ready" | "missing" | "failed"; streaming?: { name: string; width: number; height: number; fps: number } | null; connected: boolean }
export const remote = signal<Remote>({ state: "off", connected: false });
export type Cat = "achievements" | "stores" | "extras" | "remote" | "library" | "look" | "pads" | "games" | "emulators" | "consoles" | "updates" | "upkeep" | "pc";
export const settingsAt = signal<Cat>("library");
export const screen = signal<Screen>({ name: "home" });
export const hero = signal<Entry | null>(null);
/** A picture to fill the screen with when it isn't about a game in the library. */
export const scene = signal<string | null>(null);
/** A few words at the bottom left about the page or what's selected on it. */
export const aside = signal("");
export const useAside = (t?: string) => useEffect(() => { aside.value = t ?? ""; return () => { aside.value = ""; }; }, [t]);
export const starting = signal<Entry | null>(null);
/** A game on its way out. "closed" is one that lost its window by itself. */
export interface Now { e: Entry; s: "quitting" | "closed"; out?: boolean }
export const now = signal<Now | null>(null);
/** The game the player was last in, until they choose the home screen. Nothing shows it: a running game only has the quick menu. */
let inGame: Entry | null = null;
export const leftGame = () => { inGame = null; now.value = null; };
let waning = 0;
/** What A does on a card already did its thing: this screen steps aside for the home screen. */
export const fadeNow = () => { const n = now.value; if (!n || n.out) return; clearTimeout(waning); now.value = { ...n, out: true }; page.value = null; screen.value = { name: "home" }; setTimeout(() => { if (now.value?.out) now.value = null; }, 600); };
/** It may take a while to save, but nobody is kept here for longer than this. */
const endSoon = (ms: number) => { clearTimeout(waning); waning = window.setTimeout(() => { if (now.value) fadeNow(); }, ms); };
export const quitGame = (e: Entry, hwnd?: string) => { sfx.select(); starting.value = null; now.value = { e, s: "quitting" }; endSoon(20_000); call("game.quit", { id: e.id, hwnd }).catch((x) => { now.value = null; fail(x); }); };
export const resumeGame = (e: Entry) => { sfx.select(); call("game.show", { id: e.id }).catch(fail); };
export const cancelStart = () => { const e = starting.value; if (!e) return; sfx.back(); starting.value = null; call("launch.leave", { id: e.id }).catch(fail); };
export const toasts = signal<{ id: number; text: string; bad?: boolean }[]>([]);
export const asleep = signal(false);

export const byId = computed(() => new Map(library.value.map((e) => [e.id, e])));
export const shown = computed(() => library.value.filter((e) => !e.hidden && (e.installed || settings.value.showUninstalled)));
/** Installed only is a switch of its own, next to whatever filter is on. A saved filter that asks for one or the other gets its way. */
export const installed = (l: Entry[], f?: { own?: string }) => (settings.value.installedOnly && !f?.own ? l.filter((e) => e.installed) : l);

/** The edition offered first: the one chosen last, or failing that the one that's played, then PC before console. */
const RANK: Partial<Record<Kind, number>> = { game: 0, port: 1, rom: 2 };
export const best = (l: Entry[]) => [...l].sort((a, b) => Number(b.installed) - Number(a.installed) || (b.picked ?? "").localeCompare(a.picked ?? "") || (b.last ?? "").localeCompare(a.last ?? "") || (RANK[a.kind] ?? 3) - (RANK[b.kind] ?? 3) || (sysById.value.get(b.system!)?.year ?? 0) - (sysById.value.get(a.system!)?.year ?? 0))[0];
const latest = (l: (string | undefined)[]) => l.reduce((a, b) => ((b ?? "") > (a ?? "") ? b : a), undefined);
/** One entry for a game with several editions. It looks like `face`, and borrows what that one doesn't have. */
export function whole(eds: Entry[], face = best(eds)): Entry {
  const has = (k: "cover" | "hero" | "logo") => face[k] ?? eds.find((e) => e[k])?.[k], facts = Object.assign({}, ...eds.filter((e) => e !== face).map((e) => e.facts), face.facts);
  return { ...face, eds, facts, cover: has("cover"), hero: has("hero"), logo: has("logo"), installed: eds.some((e) => e.installed), none: eds.every((e) => e.none), last: latest(eds.map((e) => e.last)), added: latest(eds.map((e) => e.added))!, modified: latest(eds.map((e) => e.modified)), played: eds.reduce((n, e) => n + e.played, 0), count: eds.reduce((n, e) => n + e.count, 0), size: eds.reduce((n, e) => n + (e.installed ? e.size : 0), 0) };
}
/** Puts the editions in a list together, where the first of them was. */
export function gather(l: Entry[], face?: (eds: Entry[]) => Entry): Entry[] {
  const m = new Map<string, Entry[]>(); for (const e of l) if (e.game) { const g = m.get(e.game); if (g) g.push(e); else m.set(e.game, [e]); }
  const out: Entry[] = []; for (const e of l) { const g = e.game ? m.get(e.game)! : null; if (!g || g.length < 2) out.push(e); else if (g[0] === e) out.push(whole(g, face?.(g))); } return out;
}
/** The library as the player sees it: one entry for each game. */
export const games = computed(() => gather(shown.value));
const gameById = computed(() => { const m = new Map<string, Entry>(); for (const g of games.value) for (const e of g.eds ?? [g]) m.set(e.id, g); return m; });
/** What a console has of its games: its own editions, and PC versions made from them. */
export const onConsole = (id: string) => gather(shown.value.filter((e) => (e.kind === "rom" ? e.system === id : e.kind === "port" && e.origin === id)), (g) => best(g.filter((e) => e.kind === "rom").length ? g.filter((e) => e.kind === "rom") : g)).filter((g) => g.kind === "rom");
/** The game an entry belongs to. On a console's page that's only what the console has of it. */
export function gameOf(id: string) { const s = screen.value; if (s.name === "system") { const g = onConsole(s.id).find((x) => (x.eds ?? [x]).some((e) => e.id === id)); if (g) return g; } return gameById.value.get(id) ?? byId.value.get(id); }
export const editionsOf = (e: Entry) => (e.game ? library.value.filter((x) => x.game === e.game && (x.id === e.id || (!x.hidden && (x.installed || settings.value.showUninstalled)))) : [e]);
export const here = computed(() => installed(games.value));
export const sysById = computed(() => new Map(systems.value.map((s) => [s.id, s])));
export const playable = (e: Entry) => e.kind === "game" || e.kind === "rom" || e.kind === "port";
export const family = computed(() => (settings.value && settings.value.prompts !== "auto" ? settings.value.prompts : pads.value[0]?.family ?? "xbox"));
const collator = new Intl.Collator(undefined, { numeric: true, sensitivity: "base" });
const strip = (s: string) => s.replace(/^(the|a|an) /i, "");
export const byName = (a: Entry, b: Entry) => collator.compare(strip(a.sort ?? a.name), strip(b.sort ?? b.name));
export const letter = (e: Entry) => { const c = strip(e.sort ?? e.name).normalize("NFD")[0]?.toUpperCase() ?? "#"; return c >= "A" && c <= "Z" ? c : "#"; };
export const art = (p?: string) => (p ? "https://art.summa/" + p : undefined);

let toastId = 0;
export function toast(text: string, bad = false) {
  const id = ++toastId; toasts.value = [...toasts.value.slice(-2), { id, text, bad }]; if (bad) sfx.bad();
  setTimeout(() => { toasts.value = toasts.value.filter((t) => t.id !== id); }, bad ? 6500 : 3800);
}
export const fail = (e: unknown) => toast(e instanceof Error ? e.message : String(e), true);

/** Set by the Store screen's module; avoids an import cycle. */
export interface Need { id: string; name: string; about: string; have: boolean; found?: string[] | null }
/** The game that can't start before some files from its console are here. */
export const needing = signal<Entry | null>(null);
export const noEmulator = signal<{ entry: Entry; system: string } | null>(null);

/** The quick menu: which window it's about, and whether closing it goes back there. */
export const quick = signal<{ hwnd?: string; id?: string; title?: string; from: boolean; tab?: "pads" | "power" } | null>(null);
/** Closes the quick menu, and goes back to the game if it was opened from one. */
/** The game as it looked when the menu opened. It stays up until the game itself is back, so Home never shows in between. */
export const veil = signal<string | null>(null); let lifting = 0;
export const liftVeil = (ms: number) => { clearTimeout(lifting); if (ms) lifting = window.setTimeout(() => { veil.value = null; }, ms); else veil.value = null; };
export const leaveQuick = () => { const q = quick.value; quick.value = null; if (q?.from && windows.value.some((w) => w.hwnd === q.hwnd)) call("win.show", { hwnd: q.hwnd }).catch(fail); };
/** Settings elsewhere that fight over the home button. Null while the player isn't being asked. */
export const clashes = signal<Clash[] | null>(null);
/** More than one copy of an emulator Summa doesn't choose between. */
export const chooseEmulator = signal<{ entry: Entry; system: string } | null>(null);
export interface Media { title: string; artist?: string; app: string; plays: boolean; next: boolean; prev: boolean; toggle: boolean; pic?: string }
/** Set when this page is one of the built-in apps in a window of its own. */
export const APP = new URLSearchParams(location.search).get("app");
export const media = signal<Media | null>(null);
const playing = (m: Media | null) => { media.value = m; music.yield(!!m?.plays); };
export const working = signal("");
let startSound = (_: Entry) => "pc"; export const setStartSound = (f: typeof startSound) => { startSound = f; };
/** The recomp being looked at, and the one being set up. */
export const recompAt = signal<string | null>(null);
export const recompSetup = signal<{ id: string; game?: string; then?: Entry } | null>(null);
/** Asks before sending someone to a store, and asks which way when a game has several. */
export const asking = signal<{ entry: Entry; about: "install" | "way" | "edition" } | null>(null);
export const page = signal<string | null>(null);
/** What A does on a card. */
export const press = (e: Entry) => { if (playable(e) && (settings.value.openFirst || e.none)) { sfx.select(); page.value = e.id; } else launch(e); };
export async function launch(e: Entry, version = -1, slot?: number, way?: number) {
  // Several editions: the one that's running, the only one that's installed, or the player's choice.
  if (e.eds) { const one = e.eds.find((x) => windows.value.some((w) => w.entry === x.id)), can = e.eds.filter((x) => x.installed && !x.none); if (one || can.length === 1) { page.value = null; launch(one ?? can[0], version, slot, way); return; } asking.value = { entry: e, about: "edition" }; return; }
  if (APP && e.installed) { call("app.start", { id: e.id }).catch(fail); return; }
  if (!e.installed) { asking.value = { entry: e, about: "install" }; return; }
  if (e.only && e.ways?.length === 1) way ??= 0;
  if (e.ways?.length && way === undefined && (e.way === undefined || e.way === null) && slot === undefined && version < 0) { asking.value = { entry: e, about: "way" }; return; }
  if (version < 0 && slot === undefined && windows.value.some((w) => w.game && w.entry === e.id)) { resumeGame(e); return; }
  working.value = ""; now.value = null;
  starting.value = e; const show = settings.value.startShow && !matchMedia("(prefers-reduced-motion: reduce)").matches; if (show) sfx.start(startSound(e)); else sfx.launch(); call("rumble");
  // The game's window covers this as soon as it opens, so the machine gets a moment to take the game first.
  if (show) { await new Promise((r) => setTimeout(r, 1150)); if (starting.value !== e) return; }
  try { await call("launch", { id: e.id, version, slot, way: way ?? null }); }
  catch (x) { starting.value = null; if (x instanceof HostError && x.needs) needing.value = e; else if (x instanceof HostError && x.setup) { recompSetup.value = { id: x.setup, game: e.tile, then: e }; } else if (x instanceof HostError && x.system) { (x.choose ? chooseEmulator : noEmulator).value = { entry: e, system: x.system }; } else fail(x); return; }
}
/** These belong to the game, so every edition gets them. */
const SHARED = ["fav", "status", "score", "lists", "name", "sort", "hidden"];
export async function setEntry(id: string, patch: Partial<Entry> & Partial<PerGame>, only = false) {
  const game = byId.value.get(id)?.game, all = Object.fromEntries(Object.entries(patch).filter(([k]) => SHARED.includes(k) && !(only && k === "hidden")));
  library.value = library.value.map((e) => (e.id === id ? { ...e, ...patch } : game && e.game === game ? { ...e, ...all } : e));
  await call("entry.set", { id, ...patch, only }).catch(fail);
}
export async function setSettings(p: Partial<Settings>) { settings.value = { ...settings.value, ...p }; apply(); await call("settings.set", p).catch(fail); }
/** Loads the page again and comes back to the same settings: for a language, or a folder the page can only see from the start. */
export function reopen() { sessionStorage.setItem("at", settingsAt.value); location.reload(); }
function apply() {
  const s = settings.value, root = document.documentElement; sound.on = s.sounds; sound.volume = s.soundVolume; music.set(s.musicFolder ?? null, s.musicVolume);
  root.dataset.accent = s.accent; root.dataset.font = s.font; const near = (n: number) => String(Math.min(2.2, Math.max(0.5, n || 1))); root.style.setProperty("--scale", near(s.textSize)); if (s.textSize > 1.44) root.dataset.big = s.textSize > 1.81 ? "2" : "1"; else delete root.dataset.big; root.dataset.names = s.showNames ? "" : "off";
  root.dataset.theme = s.theme; root.toggleAttribute("data-contrast", s.contrast); root.toggleAttribute("data-airy", s.airy);
}

// Artwork is requested for what's on screen, in small batches.
const wanted = new Set<string>(); let timer = 0;
export function want(e: Entry) {
  if (e.arted && (e.cover || !playable(e))) return;
  wanted.add(e.id); clearTimeout(timer); timer = window.setTimeout(() => { call("art", { ids: [...wanted] }).catch(() => {}); wanted.clear(); }, 90);
}
/** Covers for recomps that aren't installed, by catalog id. */
export const recompArt = signal<Record<string, string>>({});
const ask = (id: string) => { wanted.add(id); clearTimeout(timer); timer = window.setTimeout(() => { call("art", { ids: [...wanted] }).catch(() => {}); wanted.clear(); }, 90); };
export const wantRecomp = (id: string) => { if (!recompArt.value[id]) ask("recomp:" + id); };
const fresh = new Map<string, any>(); let flush = 0;
on("art", (a) => {
  if (a.id.startsWith("recomp:")) { if (a.cover) recompArt.value = { ...recompArt.value, [a.id.slice(7)]: a.cover }; return; }
  fresh.set(a.id, a);
  if (!flush) flush = window.setTimeout(() => { flush = 0; const f = new Map(fresh); fresh.clear(); library.value = library.value.map((e) => (f.has(e.id) ? { ...e, cover: f.get(e.id).cover, hero: f.get(e.id).hero, icon: f.get(e.id).icon, logo: f.get(e.id).logo, arted: true } : e)); }, 160);
});

let loading = false, again = false;
async function reload() {
  if (loading) { again = true; return; }
  loading = true;
  try { library.value = await call<Entry[]>("library"); } finally { loading = false; if (again) { again = false; setTimeout(reload, 250); } }
}

export async function boot() {
  const b = await call("boot"); let first = false; try { first = !sessionStorage.getItem("opened"); sessionStorage.setItem("opened", "1"); } catch { /* play nothing twice */ }
  speak(b.settings.language); settings.value = b.settings; systems.value = b.systems; pads.value = b.pads; status.value = b.status; windows.value = b.windows; scan.value = { running: b.scanning }; about.value = { version: b.version, admin: b.admin, hibernate: b.hibernate, hdr: b.hdr ?? null }; notes.value = b.notes; jobs.value = Object.fromEntries((b.loads as Job[]).map((j) => [j.repo, j]));
  remote.value = b.remote; playing(b.media ?? null); on("notes", (n) => { notes.value = n; }); on("start", (d) => { const e = byId.value.get(d.id); if (e) launch(e); }); on("show", (d) => { page.value = d.id; });
  apply(); if (first && b.intro && !APP) { opening.value = b.intro; } await reload(); const at = sessionStorage.getItem("at"); if (at) { sessionStorage.removeItem("at"); settingsAt.value = at as Cat; screen.value = { name: "settings" }; } ready.value = true;
  on("library", reload); on("scan", (s) => { const was = scan.value.running; scan.value = s; if (was && !s.running) reload(); }); on("windows", (w) => { windows.value = w; }); on("pads", (p) => { pads.value = p; });
  on("job", (j: Job) => { const old = jobs.value[j.repo]; jobs.value = { ...jobs.value, [j.repo]: j }; if (j.error && !old?.error) { if (j.error !== "Cancelled") toast(`${j.name}: ${j.error}`, true); } else if (j.stage === "done" && old?.stage !== "done") { if (!j.quiet && !/^torrent:(unpack|setup):/.test(j.repo)) { sfx.done(); toast(`${j.name} is ready`); } } });
  on("started", (d) => {
    music.pause(); const e = byId.value.get(d.id), up = () => { clearTimeout(waning); if (d.game && e && now.value?.s !== "quitting") { inGame = e; now.value = null; } if (starting.value?.id === d.id) starting.value = null; };
    if (starting.value?.id === d.id) setTimeout(() => { if (starting.value?.id === d.id) up(); }, 400); else up();
  });
  on("closing", (d) => { const n = now.value; if (d.gone && !n && inGame?.id === d.id) { now.value = { e: inGame!, s: "closed" }; endSoon(12_000); } else if (!d.gone && n?.e.id === d.id && n!.s === "closed" && !n!.out) { clearTimeout(waning); now.value = null; } });
  on("quitgame", (d) => { const e = byId.value.get(d.id); if (e) quitGame(e); });
  on("stuck", (d) => { const e = byId.value.get(d.id); if (!e) return; if (now.value?.e.id === d.id) { clearTimeout(waning); now.value = null; } toast(`${e.name} is still running. Windows didn't let Summa close it.`, true); });
  on("media", playing); on("timer", (t: string | null) => { sleepAt.value = t; }); on("remote", (r: Remote) => { const was = remote.value.connected; remote.value = r; if (r.connected && !was) music.pause(); });
  on("rehearse", (d) => { const e = byId.value.get(d.id) ?? d.entry ?? null; starting.value = d.state ? null : e; now.value = d.state && e ? { e, s: d.state } : null; });
  on("failed", (d) => { const e = byId.value.get(d.id); if (starting.value?.id === d.id) starting.value = null; if (e) toast(`${e.name} didn't open. Try it again, or check it still starts from the desktop.`, true); });
  on("ended", (d) => { if (inGame?.id === d.id) inGame = null; if (starting.value?.id === d.id) starting.value = null; if (now.value?.e.id === d.id) fadeNow(); if (quick.value?.id === d.id) quick.value = null; });
  on("working", (t: string) => { working.value = t; }); on("quick", async (d) => {
    if (!settings.value.welcomeDone) { call("quick.ready").catch(() => {}); return; } if (quick.value && !asleep.value) { sfx.back(); leaveQuick(); return; }
    document.body.classList.remove("mouse"); if (starting.value && !d.from) return; /* the launch screen has its own way out */ sfx.select(); clearTimeout(lifting); starting.value = null; if (!d.from) { asleep.value = false; veil.value = null; quick.value = d; return; }
    // Everything is drawn behind the game first. Only then does Summa come forward.
    veil.value = d.behind ? art(d.behind)! : "none"; quick.value = null; quick.value = d; if (d.behind) { const i = new Image(); i.src = art(d.behind)!; await i.decode().catch(() => {}); }
    requestAnimationFrame(() => requestAnimationFrame(() => { call("quick.ready").catch(() => {}); }));
  });
  // Windows can hand Summa the screen without anyone pressing home, for example when an app closes.
  on("front", (yes: boolean | "own") => { asleep.value = yes !== true; if (APP) return; if (yes === true && !starting.value && !now.value && !quick.value?.from) music.play(); else if (!yes) { music.pause(); if (veil.value && !quick.value) liftVeil(300); } });
  on("keyboard", (open: boolean) => { document.body.classList.toggle("typing", open); });
  on("home", (d) => { asleep.value = false; document.body.classList.remove("mouse"); // Nobody asked for this one: what the player has open stays open.
    if (d?.stay && quick.value) return; const keep = d?.stay && (now.value || starting.value); if (!keep) { music.play(); starting.value = null; inGame = null; if (now.value && !now.value.out) now.value = null; } quick.value = null; liftVeil(0); });
  on("leaving", () => { asleep.value = true; music.pause(); quick.value = null; if (veil.value) liftVeil(2500); });
  setInterval(async () => { if (!asleep.value) status.value = await call("status"); }, 15_000);
}
