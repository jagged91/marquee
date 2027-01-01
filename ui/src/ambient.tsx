import { signal } from "@preact/signals";
import { useEffect, useMemo, useState } from "preact/hooks";
import { Clock, From } from "./components";
import { on } from "./bridge";
import { pushHandler } from "./nav";
import { level } from "./fx";
import { art, asleep, opening, now, quick, settings, shown, starting, type Entry } from "./state";

/** Nobody has touched anything for a while: the room goes dark and the games take turns on the wall. Any button ends it. */
export const resting = signal(false);
let touched = Date.now(); export const touch = () => { touched = Date.now(); };
export function useRest() {
  useEffect(() => {
    const wake = () => { touch(); if (resting.value) resting.value = false; }, moved = (e: MouseEvent) => { if (e.movementX || e.movementY) wake(); };
    addEventListener("keydown", wake, true); addEventListener("mousemove", moved); addEventListener("mousedown", wake, true); const off = on("pad", wake);
    const t = setInterval(() => { const n = settings.value.ambient; if (asleep.value || starting.value || now.value || opening.value || quick.value || !settings.value.welcomeDone || document.querySelector("video:not([muted])")) { touch(); return; } if (n > 0 && !resting.value && Date.now() - touched > n * 60000) resting.value = true; }, 2000);
    return () => { off(); clearInterval(t); removeEventListener("keydown", wake, true); removeEventListener("mousemove", moved); removeEventListener("mousedown", wake, true); };
  }, []);
}

export function Rest() {
  const deck = useMemo(() => { const l = shown.value.filter((e) => e.hero && e.kind !== "rom"); const mix = (l.length > 3 ? l : shown.value.filter((e) => e.hero)).map((e) => [Math.random() - (e.last ? 0.35 : 0), e] as [number, Entry]).sort((a, b) => a[0] - b[0]); return mix.slice(0, 40).map((x) => x[1]); }, []);
  const [i, setI] = useState(0); useEffect(() => { const t = setInterval(() => setI((x) => x + 1), 14000); return () => clearInterval(t); }, []);
  // It wakes on the press and swallows it, so nobody starts a game by picking up the controller.
  useEffect(() => pushHandler(() => { touch(); resting.value = false; return true; }), []);
  const e = deck[i % Math.max(1, deck.length)], before = i > 0 ? deck[(i - 1) % deck.length] : null;
  // The words wander a little, for the sake of screens that remember.
  return <div class={`rest ${level.value === "light" ? "still" : ""}`} data-layer>{before && <div class="old" key={"o" + (i - 1)} style={{ backgroundImage: `url(${art(before.hero)})` }} />}{e && <div key={i} style={{ backgroundImage: `url(${art(e.hero)})` }} />}<section style={{ transform: `translate(${(i * 37) % 60}px, ${-((i * 23) % 44)}px)` }}><Clock /><p>{new Date().toLocaleDateString(undefined, { weekday: "long", month: "long", day: "numeric" })}</p></section>{e && <p class="whose" key={"n" + i}><From e={e} /><span translate={false}>{e.name}</span></p>}</div>;
}
