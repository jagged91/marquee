import { Fragment, options } from "preact";
import table from "./words.txt?raw";

/** One row per phrase: English, then the languages in this order. A phrase that isn't in the table stays in English. */
const CODES = ["es", "de", "fr", "pt", "it", "pl", "ru", "zh"];
export const LANGUAGES: [string, string][] = [["en", "English"], ["es", "Español"], ["de", "Deutsch"], ["fr", "Français"], ["pt", "Português (Brasil)"], ["it", "Italiano"], ["pl", "Polski"], ["ru", "Русский"], ["zh", "简体中文"]];

let exact: Map<string, string> | null = null; let shapes: { re: RegExp; to: string }[] = []; const seen = new Map<string, string>();
// Short shapes that start with a gap would also match the names of games, so there the gap has to be a number.
const NUMBERS = /^\{0\} (games|times|hours|to \{1\}|selected|more open|hours played|min played|hours of use|min of use|folders checked|free of \{1\}|installed|projects|pictures|clips|things here|from critics|of space|of \{1\}|of \{1\} achievements|unlocked in 1 game|unlocked in \{1\} games|finished completely|found so far|updates are ready|downloads|unread|new games in your library|achievements unlocked in \{1\}|of \{1\} have newer builds)$/;

/** Dates, times and numbers follow the chosen language too, or Windows when it's the same one. */
let tongue: string | undefined;
for (const [on, names] of [[Date.prototype, ["toLocaleString", "toLocaleDateString", "toLocaleTimeString"]], [Number.prototype, ["toLocaleString"]]] as [any, string[]][]) for (const n of names) { const was = on[n]; on[n] = function (this: unknown, l?: string, o?: object) { return was.call(this, l ?? tongue, o); }; }

export function speak(language: string) {
  const code = (language === "auto" ? navigator.language : language).slice(0, 2); tongue = navigator.language.startsWith(code) ? undefined : code === "pt" ? "pt-BR" : code; const at = CODES.indexOf(code) + 1; seen.clear(); shapes = []; exact = null; document.documentElement.lang = at ? code : "en"; if (!at) return;
  exact = new Map();
  for (const row of table.split(/\r?\n/)) {
    const c = row.split("|"); if (c.length !== CODES.length + 1) continue;
    if (!/\{\d\}/.test(c[0])) { exact.set(c[0], c[at]); continue; }
    const gap = NUMBERS.test(c[0]) ? "(\\{\\d\\}|[\\d.,+\\s]+(?: [KMGT]?B)?)" : "(.+?)"; shapes.push({ re: new RegExp("^" + c[0].split(/\{\d\}/).map((x) => x.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")).join(gap) + "$"), to: c[at] });
  }
  shapes.sort((a, b) => b.re.source.length - a.re.source.length);
}
export function say(s: string): string {
  if (!exact || !/[A-Za-z]{2}/.test(s)) return s; const known = seen.get(s); if (known !== undefined) return known;
  const core = s.trim(); let to = exact.get(core);
  if (to === undefined && core.length < 400) for (const x of shapes) { const m = x.re.exec(core); if (m) { to = x.to.replace(/\{(\d)\}/g, (_, i) => exact!.get(m[+i + 1]) ?? m[+i + 1]); break; } }
  const out = to === undefined ? s : s.replace(core, () => to!); if (seen.size > 5000) seen.clear(); seen.set(s, out); return out;
}

const plain = (x: unknown): x is string | number => typeof x === "string" || typeof x === "number";
/** "Player ", 2 and ", press A" sit next to each other as three children; they are looked up as one phrase. */
function children(c: any): any {
  if (typeof c === "string") return say(c); if (!Array.isArray(c) || !c.some((x) => typeof x === "string")) return c;
  const out: any[] = []; let run: (string | number)[] = [];
  const flush = () => { if (!run.length) return; const all = run.join(""), to = say(all); if (to !== all) out.push(to, ...Array(run.length - 1).fill(null)); else out.push(...run); run = []; };
  for (const x of c) if (plain(x)) run.push(x); else { flush(); out.push(x); }
  flush(); return out;
}
const before = options.vnode;
options.vnode = (v) => {
  if (exact && v.props && (typeof v.type === "string" || v.type === Fragment)) {
    const p = v.props as any;
    if (p && p.translate !== false) { if (p.children !== undefined) p.children = children(p.children); for (const a of ["aria-label", "placeholder", "title"]) if (typeof p[a] === "string") p[a] = say(p[a]); }
  }
  before?.(v);
};
