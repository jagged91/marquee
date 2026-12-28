// Lists every piece of text the interface can show, as the keys src/words.ts looks up. Run: node tools/words.mjs
import { parseSync } from "vite"; import { readdirSync, readFileSync } from "node:fs";
const found = new Map(), attrs = new Set(["title", "label", "sub", "placeholder", "aria-label", "value", "body", "hint", "empty", "note", "ask", "text"]);
const add = (s, f) => { s = s.replace(/\s+/g, " ").trim(); if (/[A-Za-z]{2}/.test(s)) found.set(s, f); };
// "3 games" is {n} and " games" in the source: neighbours are one key with numbered gaps.
const parts = (n) => n.type === "TemplateLiteral" ? n.quasis.flatMap((q, i) => i ? [null, q.value.cooked] : [q.value.cooked]) : n.type === "Literal" && typeof n.value === "string" ? [n.value] : null;
const key = (l) => { let i = 0; return l.map((x) => x ?? `{${i++}}`).join(""); };
const looksLikeText = (s) => /^[A-Z][a-z']+$/.test(s) || /[A-Za-z'’]+[ ,.]+[A-Za-z{]/.test(s) && !/^(https?|js:|[a-z-]+ [a-z-]+( [a-z-]+)*$)|[;{}]\s*[a-z-]+:|=>/.test(s);
function walk(n, f, inJsx) {
  if (!n || typeof n !== "object") return; if (Array.isArray(n)) { n.forEach((x) => walk(x, f)); return; }
  if (n.type === "ImportDeclaration" || n.type?.startsWith("TS") && n.type !== "TSAsExpression" && n.type !== "TSNonNullExpression") return;
  if (n.type === "JSXElement" || n.type === "JSXFragment") {
    let run = []; const flush = () => { if (run.some((x) => x && /[A-Za-z]{2}/.test(x))) add(key(run), f); run = []; };
    for (const c of n.children) if (c.type === "JSXText") { const t = c.value.replace(/\s*\n\s*/g, ""); if (t) run.push(t); } else if (c.type === "JSXExpressionContainer" && !/^(LogicalExpression|ConditionalExpression|JSX|ArrowFunction)/.test(c.expression.type) && !(c.expression.type === "CallExpression" && c.expression.callee.property?.name === "map")) { const p = parts(c.expression); run.push(...(p ?? [null])); } else flush();
    flush();
  }
  if (n.type === "JSXAttribute") { if (/^(class|key|data-|on|style|src|type|d|id|viewBox|b|kind|name)$|^(data-|on[A-Z])/.test(n.name.name)) { if (/^on/.test(n.name.name)) walk(n.value, f); return; } if (n.value?.type === "Literal") { if (attrs.has(n.name.name)) add(n.value.value, f); return; } }
  const p = parts(n); if (p) { const k = key(p); if (looksLikeText(k)) add(k, f); }
  for (const k in n) if (k !== "type" && k !== "parent") walk(n[k], f);
}
const src = new URL("../src/", import.meta.url);
for (const f of readdirSync(src, { recursive: true }).filter((f) => /\.tsx?$/.test(f) && !/words|lang/.test(f))) walk(parseSync(f, readFileSync(new URL(f.replaceAll("\\", "/"), src), "utf8")).program, f);
export const keys = [...found.keys()].sort(); if (process.argv[1]?.endsWith("words.mjs")) console.log(keys.join("\n"));
