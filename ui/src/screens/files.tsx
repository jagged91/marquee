import { signal } from "@preact/signals";
import { useEffect, useRef, useState } from "preact/hooks";
import { call } from "../bridge";
import { Ask, Field, Glyph, Item, Sheet, size, usePad } from "../components";
import { fail, toast } from "../state";
import { focusFirst } from "../nav";
import { sfx } from "../sfx";
import { jumpTo, Title } from "./library";

interface F { name: string; path: string; dir: boolean; size: number; modified: string }
interface Places { drives: { path: string; label: string; total: number; free: number; type: string }[]; places: { label: string; path: string }[] }
const clip = signal<{ paths: string[]; cut: boolean } | null>(null);
const here = signal<string | null>(null);
const ICON: Record<string, string> = { exe: "\uE756", msi: "\uE756", zip: "\uE7B8", "7z": "\uE7B8", rar: "\uE7B8", png: "\uE91B", jpg: "\uE91B", jpeg: "\uE91B", gif: "\uE91B", webp: "\uE91B", mp4: "\uE8B2", mkv: "\uE8B2", avi: "\uE8B2", mp3: "\uE8D6", flac: "\uE8D6", wav: "\uE8D6", txt: "\uE8A5", pdf: "\uEA90" };
const face = (f: F) => (f.dir ? "\uE8B7" : ICON[f.name.split(".").pop()!.toLowerCase()] ?? "\uE7C3");

export function Files() {
  const [places, setPlaces] = useState<Places | null>(null); const [list, setList] = useState<{ path: string; parent?: string; items: F[] } | null>(null); const [act, setAct] = useState<F | "folder" | null>(null); const [sub, setSub] = useState<"" | "rename" | "mkdir" | "delete">(""); const [text, setText] = useState(""); const [busy, setBusy] = useState(false); const came = useRef<string | null>(null);
  const open = async (p: string | null, from?: string) => {
    came.current = from ?? null; if (!p) { here.value = null; setList(null); return; }
    try { setList(await call("files.list", { path: p })); here.value = p; } catch (e) { fail(e); }
  };
  useEffect(() => { call("files.places").then(setPlaces).catch(fail); const j = jumpTo.value; jumpTo.value = null; if (j ?? here.value) open(j ?? here.value); }, []);
  useEffect(() => { requestAnimationFrame(() => focusFirst(undefined, came.current ? `[data-path="${CSS.escape(came.current)}"]` : "[data-path]")); }, [list?.path]);
  const up = () => { if (!list) return false; sfx.back(); open(list.parent ?? null, list.path); return true; };
  const chosen = () => { const p = (document.activeElement as HTMLElement)?.dataset.path; return list?.items.find((f) => f.path === p); };
  usePad((b) => { if (b === "b") return up(); if (b === "x" && list) { sfx.select(); setAct(chosen() ?? "folder"); return true; } return false; });
  const run = async (m: string, p: object, done: string) => { setBusy(true); try { await call(m, p); toast(done); } catch (e) { fail(e); } setBusy(false); open(here.value); };
  const enter = (f: F) => { if (f.dir) open(f.path); else call("files.open", { path: f.path }).catch(fail); };
  const f = act && act !== "folder" ? act : null, stop = () => { setAct(null); setSub(""); };
  return <><Title text="Files" note={list?.path ?? "This PC"} />{clip.value && list && <div class="chips" data-row><button class="chip on" data-f onClick={() => { const c = clip.value!; clip.value = null; run(c.cut ? "files.move" : "files.copy", { from: c.paths, to: list.path }, c.cut ? "Moved" : "Copied"); }}>{clip.value.cut ? "Move" : "Copy"} "{clip.value.paths[0].split("\\").pop()}" here</button><button class="chip" data-f onClick={() => { clip.value = null; }}>Cancel</button></div>}{busy && <p class="lead">Working on it. Big files take a while.</p>}
    {!list ? <div class="places">{places?.drives.map((d) => <button class="drive" key={d.path} data-f data-path={d.path} onClick={() => open(d.path)}><b>{d.label} ({d.path.replace("\\", "")})</b><i class="meter"><u style={{ width: (1 - d.free / d.total) * 100 + "%" }} /></i><small>{size(d.free)} free of {size(d.total)}</small></button>)}{places?.places.map((p) => <button class="drive" key={p.path} data-f onClick={() => open(p.path)}><b>{p.label}</b><small>{p.path}</small></button>)}</div>
      : list.items.length ? <div class="files">{list.items.map((x) => <button class="file" key={x.path} data-f data-path={x.path} onClick={() => enter(x)}><i>{face(x)}</i><b translate={false}>{x.name}</b><small>{x.dir ? "" : size(x.size)}</small><small>{new Date(x.modified).toLocaleDateString()}</small></button>)}</div> : <p class="lead">This folder is empty. <Glyph b="x" /> to add a folder, <Glyph b="b" /> to go back.</p>}
    {act && !sub && <Sheet label="File options" side onClose={stop}><h1>{f?.name ?? "This folder"}</h1>
      {f && <><Item title="Open" onClick={() => { stop(); enter(f); }} />{/\.(exe|lnk|bat)$/i.test(f.name) && <><Item title="Add to Games" onClick={() => { stop(); call("files.addgame", { path: f.path, kind: "game" }).then(() => toast(`${f.name} is in Games`)).catch(fail); }} /><Item title="Add to Apps" onClick={() => { stop(); call("files.addgame", { path: f.path, kind: "app" }).then(() => toast(`${f.name} is in Apps`)).catch(fail); }} /></>}
        <Item title="Copy" onClick={() => { clip.value = { paths: [f.path], cut: false }; stop(); toast("Go to a folder to paste it"); }} /><Item title="Move" onClick={() => { clip.value = { paths: [f.path], cut: true }; stop(); toast("Go to a folder to move it there"); }} /><Item title="Rename" onClick={() => { setText(f.name); setSub("rename"); }} /></>}
      <Item title="New folder here" onClick={() => { setText("New folder"); setSub("mkdir"); }} />{f && <Item danger title="Move to Recycle Bin" onClick={() => setSub("delete")} />}</Sheet>}
    {(sub === "rename" || sub === "mkdir") && (() => { const save = () => { const t = text.trim(); stop(); if (t) sub === "rename" ? run("files.rename", { path: f!.path, name: t }, "Renamed") : run("files.mkdir", { parent: list!.path, name: t }, "Folder made"); }; return <Sheet label="Name" onClose={() => setSub("")}><h1>{sub === "rename" ? "Rename" : "New folder"}</h1><Field auto value={text} set={setText} placeholder="Name" onEnter={save} /><Item title="Save" onClick={save} /></Sheet>; })()}
    {sub === "delete" && f && <Ask title={`Recycle ${f.name}?`} body="You can get it back from the Recycle Bin until that's emptied." yes="Move to Recycle Bin" danger onClose={stop} onYes={() => run("files.recycle", { paths: [f.path] }, "Moved to the Recycle Bin")} />}</>;
}
