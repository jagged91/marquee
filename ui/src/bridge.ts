/** Calls into the native host. Everything the UI can do to the PC goes through here. */
type Msg = { id?: number; r?: unknown; e?: string; system?: string; choose?: boolean; setup?: string; needs?: unknown[]; ev?: string; d?: any };
const host = (window as any).chrome?.webview;
let next = 1;
const waiting = new Map<number, { ok: (v: any) => void; no: (e: Error) => void }>();
const subs = new Map<string, Set<(d: any) => void>>();

export class HostError extends Error { constructor(m: string, public system?: string, public choose?: boolean, public setup?: string, public needs?: unknown[]) { super(m); } }

host?.addEventListener("message", (e: MessageEvent<Msg>) => {
  const m = e.data;
  if (m.ev) { subs.get(m.ev)?.forEach((f) => f(m.d)); return; }
  const w = waiting.get(m.id!); if (!w) return;
  waiting.delete(m.id!);
  m.e !== undefined ? w.no(new HostError(m.e, m.system, m.choose, m.setup, m.needs)) : w.ok(m.r);
});

export function call<T = any>(m: string, p?: object): Promise<T> {
  if (!host) return Promise.reject(new HostError("Universal's native side isn't running."));
  const id = next++;
  return new Promise<T>((ok, no) => { waiting.set(id, { ok, no }); host.postMessage({ id, m, p }); });
}
/** The host keeps a log; this is the only way to find out later what went wrong in here. */
export const report = (e: unknown) => { call("ui.error", { text: String((e as Error)?.stack ?? e).slice(0, 4000) }).catch(() => {}); };
window.addEventListener("error", (e) => report(e.error ?? e.message)); window.addEventListener("unhandledrejection", (e) => report(e.reason));
export function on(ev: string, f: (d: any) => void) {
  if (!subs.has(ev)) subs.set(ev, new Set());
  subs.get(ev)!.add(f);
  return () => { subs.get(ev)!.delete(f); };
}
