import { computed, effect, signal } from "@preact/signals";
import { useEffect, useRef } from "preact/hooks";
import { asleep, now as running, settings, starting } from "./state";

export type Level = "full" | "balanced" | "light";
export const LEVELS: [string, string][] = [["auto", "Automatic"], ["full", "Everything"], ["balanced", "Balanced"], ["light", "Light"]];

/** What this PC's graphics can carry, before anything is measured. */
function guess(): Level {
  try {
    if (matchMedia("(prefers-reduced-motion: reduce)").matches) return "light";
    const gl = document.createElement("canvas").getContext("webgl"); if (!gl) return "light"; const info = gl.getExtension("WEBGL_debug_renderer_info"), name = String(info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER)); gl.getExtension("WEBGL_lose_context")?.loseContext();
    if (/swiftshader|basic render|llvmpipe|software/i.test(name)) return "light";
    // Older built-in graphics on a big screen. Newer ones manage fine, and everything is measured below anyway.
    if (/\bu?hd graphics|radeon(\(tm\))?\s*(r[2-7]|vega\s*[2-8])\s*graphics/i.test(name) && screen.width * devicePixelRatio > 2000) return "balanced";
    return "full";
  } catch { return "light"; }
}
const KEY = "fx"; const from = (): Level => { try { const [v, l] = (localStorage.getItem(KEY) ?? "").split(":"); if (v === "1" && ["full", "balanced", "light"].includes(l)) return l as Level; } catch { /* start over */ } return guess(); };
/** What automatic has settled on. */
export const auto = signal<Level>(from());
export const level = computed<Level>(() => { const s = settings.value?.effects; return !s || s === "auto" ? auto.value : (s as Level); });
effect(() => { document.documentElement.dataset.fx = level.value; });

/** Nothing at all runs while a game has the screen. */
function whenAwake(go: () => void) { let off = () => {}, done = false; off = asleep.subscribe((v) => { if (v || done) return; done = true; setTimeout(() => off(), 0); go(); }); return () => { done = true; off(); }; }

/** Watches how smoothly things move while automatic is on, and steps down if this PC can't keep up. Never while a game has the screen. */
export function keepSmooth() {
  let last = 0, slow = 0, n = 0, best = 50, warm = 0;
  const tick = (t: number) => {
    if (asleep.value) { whenAwake(() => requestAnimationFrame(tick)); return; } requestAnimationFrame(tick); const d = t - last; last = t;
    if (asleep.value || (starting.value || running.value) || document.hidden || settings.value.effects !== "auto" || auto.value === "light") { warm = n = slow = 0; return; }
    if (++warm < 240 || d > 400) return; // things settle first, and a long gap is the PC sleeping
    if (d > 4) best = Math.min(best, Math.max(d, 6)); n++; if (d > Math.max(best * 1.7, 21)) slow++;
    if (n < 360) return;
    if (slow / n > 0.25) { auto.value = auto.value === "full" ? "balanced" : "light"; warm = 0; best = 50; try { localStorage.setItem(KEY, "1:" + auto.value); } catch { /* it will find out again */ } }
    n = slow = 0;
  };
  requestAnimationFrame(tick);
}

const VERT = "attribute vec2 p;void main(){gl_Position=vec4(p,0.,1.);}";
// Slow curtains of light in the room's color, with a little grain so they don't band on a big screen.
const FRAG = `precision highp float;uniform vec2 r;uniform float t;uniform vec3 c,d;uniform float k;
float h(vec2 p){p=fract(p*vec2(123.34,456.21));p+=dot(p,p+45.32);return fract(p.x*p.y);}
float n(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.-2.*f);return mix(mix(h(i),h(i+vec2(1,0)),f.x),mix(h(i+vec2(0,1)),h(i+vec2(1,1)),f.x),f.y);}
float f(vec2 p){float a=0.,w=.5;for(int i=0;i<4;i++){a+=w*n(p);p=p*2.03+7.1;w*=.5;}return a;}
void main(){vec2 u=gl_FragCoord.xy/r,q=vec2(u.x*r.x/r.y,u.y);
float w=f(q*1.1+vec2(t*.021,-t*.013)),v=f(q*1.7+w*1.6+vec2(-t*.017,t*.011));
float band=smoothstep(.34,.86,v)*smoothstep(-.1,.75,u.y);
float beam=pow(max(0.,1.-abs(u.x-.74+.16*sin(t*.05)+(u.y-1.)*.42)*2.3),2.4)*smoothstep(.05,1.,u.y);
vec3 o=c*(band*.62+beam*.5)+d*smoothstep(.5,.95,w)*.16*u.y;
o+=(h(gl_FragCoord.xy+t)-.5)/255.*1.6;gl_FragColor=vec4(max(o*k,0.),0.);}`;
const DOTV = `attribute vec4 s;uniform float t,z;uniform vec2 r;varying float a;void main(){float y=fract(s.y+t*s.z*.006),x=fract(s.x+t*.0016*(s.w-.5)+.012*sin(t*.12*s.w+s.x*40.));gl_Position=vec4(x*2.-1.,y*2.-1.,0.,1.);gl_PointSize=(1.2+s.w*s.w*5.)*z;a=(.1+.38*s.w)*smoothstep(0.,.16,y)*smoothstep(1.,.62,y)*(.55+.45*sin(t*(.2+s.z*.5)+s.x*50.));}`;
const DOTF = "precision mediump float;uniform vec3 d;varying float a;void main(){float e=length(gl_PointCoord-.5)*2.;gl_FragColor=vec4(d*a*smoothstep(1.,0.,e),0.);}";

/** The air in the room. Only with everything on: light that drifts, and dust in it. */
export function Air({ strength }: { strength: number }) {
  const ref = useRef<HTMLCanvasElement>(null), k = useRef(strength); k.current = strength;
  useEffect(() => {
    const cv = ref.current!, gl = cv.getContext("webgl", { alpha: true, premultipliedAlpha: true, antialias: false, powerPreference: "low-power" }); if (!gl) return;
    const make = (v: string, f: string) => { const p = gl.createProgram()!; for (const [t, s] of [[gl.VERTEX_SHADER, v], [gl.FRAGMENT_SHADER, f]] as const) { const x = gl.createShader(t)!; gl.shaderSource(x, s); gl.compileShader(x); gl.attachShader(p, x); } gl.linkProgram(p); return p; };
    const wash = make(VERT, FRAG), dots = make(DOTV, DOTF); if (!gl.getProgramParameter(wash, gl.LINK_STATUS) || !gl.getProgramParameter(dots, gl.LINK_STATUS)) return;
    const quad = gl.createBuffer(), dust = gl.createBuffer(), N = 70; gl.bindBuffer(gl.ARRAY_BUFFER, quad); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW); gl.bindBuffer(gl.ARRAY_BUFFER, dust); gl.bufferData(gl.ARRAY_BUFFER, Float32Array.from({ length: N * 4 }, () => Math.random()), gl.STATIC_DRAW);
    const u = (p: WebGLProgram, n: string) => gl.getUniformLocation(p, n), W = { r: u(wash, "r"), t: u(wash, "t"), c: u(wash, "c"), d: u(wash, "d"), k: u(wash, "k") }, D = { t: u(dots, "t"), z: u(dots, "z"), d: u(dots, "d") };
    const probe = document.createElement("canvas").getContext("2d", { willReadFrequently: true })!; const rgb = (css: string): number[] => { probe.canvas.width = probe.canvas.height = 1; probe.fillStyle = css; probe.fillRect(0, 0, 1, 1); return [...probe.getImageData(0, 0, 1, 1).data].slice(0, 3).map((v) => v / 255); };
    let stop = () => {}, raf = 0, last = 0, seen = "", room = [0, 0, 0], lamp = [0, 0, 0], at = [0, 0, 0], power = 0; const t0 = performance.now() - Math.random() * 1e5;
    const size = () => { const s = 0.5; cv.width = Math.round(innerWidth * devicePixelRatio * s); cv.height = Math.round(innerHeight * devicePixelRatio * s); gl.viewport(0, 0, cv.width, cv.height); }; size(); addEventListener("resize", size); gl.enable(gl.BLEND);
    const draw = (now: number) => {
      if (asleep.value) { stop = whenAwake(() => { raf = requestAnimationFrame(draw); }); return; } raf = requestAnimationFrame(draw); if ((starting.value || running.value) || now - last < 30) return; last = now; const t = (now - t0) / 1000;
      const cs = getComputedStyle(cv), a = cs.color + cs.borderTopColor; if (a !== seen) { seen = a; room = rgb(cs.color); lamp = rgb(cs.borderTopColor); }
      at = at.map((v, i) => v + (room[i] - v) * 0.04); power += (k.current - power) * 0.05; gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); gl.blendFunc(gl.ONE, gl.ONE);
      gl.useProgram(wash); gl.bindBuffer(gl.ARRAY_BUFFER, quad); gl.enableVertexAttribArray(0); gl.bindAttribLocation(wash, 0, "p"); gl.vertexAttribPointer(gl.getAttribLocation(wash, "p"), 2, gl.FLOAT, false, 0, 0); gl.uniform2f(W.r, cv.width, cv.height); gl.uniform1f(W.t, t); gl.uniform3fv(W.c, at); gl.uniform3fv(W.d, lamp); gl.uniform1f(W.k, power); gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.useProgram(dots); gl.bindBuffer(gl.ARRAY_BUFFER, dust); gl.vertexAttribPointer(gl.getAttribLocation(dots, "s"), 4, gl.FLOAT, false, 0, 0); gl.uniform1f(D.t, t); gl.uniform1f(D.z, cv.height / 540); gl.uniform3fv(D.d, lamp.map((v) => v * 0.55 + 0.35)); gl.drawArrays(gl.POINTS, 0, N);
    };
    raf = requestAnimationFrame(draw); return () => { stop(); cancelAnimationFrame(raf); removeEventListener("resize", size); gl.getExtension("WEBGL_lose_context")?.loseContext(); };
  }, []);
  return <canvas ref={ref} class="air" />;
}
