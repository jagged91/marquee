import { best, byName, playable, whole, type Entry } from "./state";

/** What the list shows. Empty means everything; several picks in one group mean any of them. */
export interface Filter { own?: "here" | "away"; fav?: boolean; hidden?: boolean; roms?: boolean; every?: boolean; text?: string; pick: Partial<Record<Group, string[]>> }
export type Group = "source" | "system" | "status" | "lists" | "genres" | "tags" | "features" | "series" | "developers" | "publishers" | "regions" | "age" | "decade" | "year" | "played" | "last" | "added" | "size" | "critic" | "community" | "score";
export type Sort = "name" | "last" | "played" | "count" | "added" | "modified" | "released" | "critic" | "community" | "score" | "size" | "status" | "source";
export interface View { filter: Filter; sort: Sort; flip: boolean }
export interface Preset extends View { name: string; home?: boolean }
export const plain = (): View => ({ filter: { pick: {} }, sort: "name", flip: false });

const days = (iso?: string) => (iso ? (Date.now() - new Date(iso).getTime()) / 86400000 : Infinity);
const since = (iso?: string) => { const d = days(iso); return d === Infinity ? ["Never"] : [d < 7 && "This week", d < 31 && "This month", d < 366 && "This year", d >= 366 && "Over a year ago"].filter(Boolean) as string[]; };
const outOf = (n?: number | null) => (typeof n === "number" ? [n >= 90 && "90 and up", n >= 80 && "80 and up", n >= 70 && "70 and up", n < 70 && "Under 70"].filter(Boolean) as string[] : ["No score"]);
export const year = (e: Entry) => e.facts.released?.slice(0, 4);
const source = (e: Entry) => (e.kind === "port" ? "port" : e.kind === "rom" ? "rom" : e.source === "startmenu" ? "pc" : e.source);

/** Every value an entry has in a group. */
export const VALUES: Record<Group, (e: Entry) => string[]> = {
  source: (e) => [...new Set((e.eds ?? [e]).map(source))], system: (e) => [...new Set((e.eds ?? [e]).flatMap((x) => x.system ?? []))], status: (e) => [e.status ?? "Not sorted"], lists: (e) => e.lists ?? [],
  genres: (e) => e.facts.genres ?? [], tags: (e) => e.facts.tags ?? [], features: (e) => e.facts.features ?? [], series: (e) => e.facts.series ?? [], developers: (e) => e.facts.developers ?? [], publishers: (e) => e.facts.publishers ?? [], regions: (e) => e.facts.regions ?? [], age: (e) => (e.facts.age ? [e.facts.age] : []),
  decade: (e) => { const y = year(e); return y ? [y.slice(0, 3) + "0s"] : []; }, year: (e) => { const y = year(e); return y ? [y] : []; },
  played: (e) => [e.played < 60 ? "Not played" : e.played < 3600 ? "Under an hour" : e.played < 36000 ? "1 to 10 hours" : e.played < 180000 ? "10 to 50 hours" : "Over 50 hours"], last: (e) => since(e.last), added: (e) => since(e.added),
  size: (e) => (e.size ? [e.size < 1e9 ? "Under 1 GB" : e.size < 1e10 ? "1 to 10 GB" : e.size < 5e10 ? "10 to 50 GB" : "Over 50 GB"] : []), critic: (e) => outOf(e.facts.critic), community: (e) => outOf(e.facts.community), score: (e) => outOf(e.score),
};
export const GROUPS: [Group, string][] = [["genres", "Genre"], ["status", "Status"], ["lists", "Your lists"], ["source", "Where it's from"], ["system", "System"], ["features", "Features"], ["played", "Time played"], ["last", "Last played"], ["decade", "Decade"], ["year", "Year"], ["series", "Series"], ["developers", "Developer"], ["publishers", "Publisher"], ["tags", "Tags"], ["critic", "Critic score"], ["community", "Player reviews"], ["score", "Your score"], ["added", "Added"], ["size", "Size on disk"], ["regions", "Region"], ["age", "Age rating"]];
/** These read better in their own order than by how many games they have. */
export const FIXED: Partial<Record<Group, string[]>> = {
  played: ["Not played", "Under an hour", "1 to 10 hours", "10 to 50 hours", "Over 50 hours"], last: ["This week", "This month", "This year", "Over a year ago", "Never"], added: ["This week", "This month", "This year", "Over a year ago"], size: ["Under 1 GB", "1 to 10 GB", "10 to 50 GB", "Over 50 GB"],
  critic: ["90 and up", "80 and up", "70 and up", "Under 70", "No score"], community: ["90 and up", "80 and up", "70 and up", "Under 70", "No score"], score: ["90 and up", "80 and up", "70 and up", "Under 70", "No score"],
};
export const SORTS: [Sort, string, string, string][] = [["name", "Name", "A to Z", "Z to A"], ["last", "Last played", "newest first", "oldest first"], ["played", "Time played", "most first", "least first"], ["count", "Times started", "most first", "least first"], ["added", "Added", "newest first", "oldest first"], ["released", "Release date", "newest first", "oldest first"], ["critic", "Critic score", "best first", "worst first"], ["community", "Player reviews", "best first", "worst first"], ["score", "Your score", "best first", "worst first"], ["size", "Size on disk", "biggest first", "smallest first"], ["status", "Status", "in order", "reversed"], ["source", "Where it's from", "A to Z", "Z to A"], ["modified", "Changed", "newest first", "oldest first"]];

const norm = (s: string) => s.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase();
export function matches(e: Entry, f: Filter, skip?: Group) {
  if (f.own === "here" && !e.installed) return false; if (f.own === "away" && e.installed) return false;
  if (f.fav && !e.fav) return false; if (f.text && !norm(e.name).includes(norm(f.text))) return false;
  for (const g in f.pick) { const want = f.pick[g as Group]; if (g === skip || !want?.length) continue; const has = VALUES[g as Group](e); if (!(f.every ? want.every((w) => has.includes(w)) : want.some((w) => has.includes(w)))) return false; }
  return true;
}
/** The games a filter chooses from, before it chooses. Hidden ones only when it asks for them. */
export const pool = (all: Entry[], f: Filter) => all.filter((e) => playable(e) && (f.hidden ? e.hidden : !e.hidden) && ((e.eds ?? [e]).some((x) => x.kind !== "rom") || f.roms || !!f.pick.system?.length));
/** Looking for Steam games shows the Steam edition of each. */
const facing = (e: Entry, f: Filter) => { if (!e.eds || !(f.pick.source?.length || f.pick.system?.length)) return e; const fit = e.eds.filter((x) => (!f.pick.source?.length || f.pick.source.includes(source(x))) && (!f.pick.system?.length || f.pick.system.includes(x.system ?? ""))); return fit.length ? whole(e.eds, best(fit)) : e; };

const num = (n?: number | null) => n ?? -1;
export function arrange(items: Entry[], v: View, statuses: string[]) {
  const c: Record<Sort, (a: Entry, b: Entry) => number> = {
    name: byName, last: (a, b) => (b.last ?? "").localeCompare(a.last ?? ""), played: (a, b) => b.played - a.played, count: (a, b) => b.count - a.count, added: (a, b) => b.added.localeCompare(a.added), modified: (a, b) => (b.modified ?? "").localeCompare(a.modified ?? ""),
    released: (a, b) => (b.facts.released ?? "").localeCompare(a.facts.released ?? ""), critic: (a, b) => num(b.facts.critic) - num(a.facts.critic), community: (a, b) => num(b.facts.community) - num(a.facts.community), score: (a, b) => num(b.score) - num(a.score), size: (a, b) => b.size - a.size,
    status: (a, b) => (statuses.indexOf(a.status ?? "") + 99) % 99 - (statuses.indexOf(b.status ?? "") + 99) % 99, source: (a, b) => source(a).localeCompare(source(b)),
  };
  // Games without the thing being sorted by go last either way round.
  const blank: Partial<Record<Sort, (e: Entry) => boolean>> = { last: (e) => !e.last, released: (e) => !e.facts.released, critic: (e) => e.facts.critic === undefined, community: (e) => e.facts.community === undefined, score: (e) => typeof e.score !== "number", size: (e) => !e.size, status: (e) => !e.status, modified: (e) => !e.modified, played: (e) => !e.played, count: (e) => !e.count };
  const by = c[v.sort], none = blank[v.sort]; return [...items].sort((a, b) => (none ? Number(none(a)) - Number(none(b)) : 0) || (v.flip ? -by(a, b) : by(a, b)) || byName(a, b));
}
export const run = (all: Entry[], v: View, statuses: string[]) => arrange(pool(all, v.filter).filter((e) => matches(e, v.filter)).map((e) => facing(e, v.filter)), v, statuses);
export const busy = (f: Filter) => Object.values(f.pick).filter((x) => x?.length).length + (f.own ? 1 : 0) + (f.fav ? 1 : 0) + (f.hidden ? 1 : 0) + (f.roms ? 1 : 0);
