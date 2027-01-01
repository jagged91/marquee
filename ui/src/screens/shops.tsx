import { setting } from "./clients";
import { signal } from "@preact/signals";
import { useEffect, useState } from "preact/hooks";
import { call } from "../bridge";
import { Bulbs, Facts, Item, Sheet } from "../components";
import { Behind, sized, type Shelf, type Spot } from "../deck";
import { PlatformIcon } from "../icons";
import { focusFirst } from "../nav";
import { say } from "../words";
import { art, asleep, byId, fail, launch, page, playable, scene } from "../state";

/** Games the big stores sell. They're bought in the store itself, which opens at the right page. */
export interface Offer { shop: string; ref: string; price?: string; was?: string; off: number; free: boolean; owned: boolean }
export interface Sold { id: string; name: string; about?: string; pic?: string; hero?: string; shot?: string; pad: boolean; couch: boolean; by?: string; released?: string; offers: Offer[]; entry?: string }
interface Place { shop: string; price?: string; was?: string; off: number; free: boolean; owned: boolean; here: boolean; search: boolean }
export interface ShopFront { top: Sold[]; fresh: Sold[]; sale: Sold[]; couch: Sold[]; gog: Sold[]; free: Sold[]; freeCouch: Sold[]; gifts: Sold[]; freeGog: Sold[] }
export const shopFront = signal<ShopFront | null | undefined>(undefined); const pics = signal<Record<string, string>>({}), seeing = signal<Sold | null>(null); const asked = new Set<string>();
export const SHOP: Record<string, string> = { steam: "Steam", gog: "GOG", epic: "Epic Games", xbox: "Microsoft Store" };

let line: string[] = [], timer = 0;
/** Fetches pictures a handful at a time, and each only once. */
function need(u?: string) {
  if (!u || asked.has(u)) return; asked.add(u); line.push(u); if (timer) return;
  timer = window.setTimeout(() => { timer = 0; const l = line; line = []; for (let i = 0; i < l.length; i += 8) call<Record<string, string>>("shop.pics", { urls: l.slice(i, i + 8) }).then((p) => { pics.value = { ...pics.value, ...p }; }).catch(() => {}); }, 60);
}
const best = (s: Sold) => s.offers.find((o) => o.price) ?? s.offers[0];
export const cost = (o?: { price?: string; was?: string; off: number; free: boolean }) => (!o ? "" : o.free ? say("Free") : !o.price ? "" : o.off ? say("{0}, down from {1}").replace("{0}", o.price).replace("{1}", o.was ?? "") : o.price);
function Face({ s }: { s: Sold }) {
  useEffect(() => need(s.pic), [s.pic]); const p = s.pic && pics.value[s.pic], o = best(s);
  return <span class="wideface">{p ? <img src={art(p)} alt="" /> : <span class="stand-in"><PlatformIcon id="pc" /></span>}{s.entry ? <i class="tag">{say("In your library")}</i> : o?.off ? <i class="tag sale">−{o.off}%</i> : null}</span>;
}
const looking = signal<Sold | null>(null);
export const soldSpot = (s: Sold): Spot => ({ id: s.id, name: s.name, caption: s.name, face: <Face s={s} />, from: <>{s.offers.map((o) => SHOP[o.shop]).join(", ")}</>, meta: [s.entry ? say("In your library") : cost(best(s)), s.couch ? say("Plays with friends on one screen") : ""].filter(Boolean).join(". "), look: () => { looking.value = s; }, act: () => { seeing.value = s; } });
export function useShops() {
  useEffect(() => { call<ShopFront | null>("shop.front").then((f) => { shopFront.value = f; }).catch(() => { shopFront.value = null; }); return () => { looking.value = null; }; }, []);
  const s = looking.value, h = s?.hero ?? s?.shot; useEffect(() => { const t = setTimeout(() => need(h), 200); return () => clearTimeout(t); }, [h]); const got = h ? pics.value[h] : undefined; useEffect(() => { if (s) scene.value = art(got) ?? null; }, [s, got]);
}
export const leaveShops = () => { looking.value = null; };
const row = (title: string, l?: Sold[]): Shelf => ({ title, wide: true, spots: (l ?? []).map(soldSpot) });
export const shopShelves = (f: ShopFront): Shelf[] => [row("Popular right now", f.top), row("On sale", f.sale), row("New and popular", f.fresh), row("Play together on the couch", f.couch), row("Popular on GOG", f.gog)];
export const freeShelves = (f: ShopFront): Shelf[] => [row("Free to play", f.free), row("Free this week on Epic Games", f.gifts), row("Play together on the couch", f.freeCouch), row("Free on GOG", f.freeGog)];

export function ShopDetail() { const s = seeing.value; return s ? <Detail key={s.id} s={s} /> : null; }
function Detail({ s }: { s: Sold }) {
  const [d, setD] = useState<{ item: Sold; places: Place[] } | null>(null), [more, setMore] = useState(false), close = () => { seeing.value = null; }; useEffect(() => { need(s.hero ?? s.shot); call<{ item: Sold; places: Place[] }>("shop.details", { id: s.id }).then(setD).catch(fail); }, [s.id]); useEffect(() => { if (d) requestAnimationFrame(() => focusFirst(undefined, ".page-of [data-auto]")); }, [!!d]);
  const e = byId.value.get(d?.item.entry ?? s.entry ?? ""), h = s.hero ?? s.shot, open = (p: Place) => { close(); if (p.here) asleep.value = true; call("shop.open", { id: s.id, shop: p.shop }).catch((x) => { asleep.value = false; fail(x); }); };
  const text = (p: Place) => say(p.search ? "Search {0}" : p.here ? "Open in {0}" : "{0} website").replace("{0}", SHOP[p.shop]), main = d?.places.filter((p) => !p.search) ?? [], rest = d?.places.filter((p) => p.search) ?? [];
  return <Sheet label={s.name} page onClose={close} behind={<Behind src={art(h && pics.value[h])} />}><header><span class="src">{s.offers.map((o) => SHOP[o.shop]).join(", ")}</span><h1 translate={false} data-long={sized(s.name)}>{s.name}</h1>{s.about && <p class="lead" translate={false}>{s.about}</p>}
    {!d ? <Bulbs /> : <div class="gos" data-row>{e && <button class="go main" data-f data-auto onClick={() => { close(); if (e.installed && playable(e)) launch(e); else page.value = e.id; }}><i class="fi">{"\uF5B0"}</i>{e.installed ? "Play" : "In your library"}</button>}
      {main.map((p, i) => <button key={p.shop} class={`go ${!e && !i ? "main" : ""}`} data-f data-auto={!e && !i ? "" : undefined} onClick={() => open(p)}><span translate={false}>{text(p)}</span>{!p.owned && cost(p) && <small translate={false}>{p.free ? say("Free") : p.price}{p.off ? ` −${p.off}%` : ""}</small>}</button>)}
      {main.filter((p) => !p.here).map((p) => <button key={"get" + p.shop} class="go" data-f onClick={() => { setting.value = p.shop; }}><span translate={false}>{say("Install {0}").replace("{0}", SHOP[p.shop])}</span></button>)}
      {rest.length > 0 && <button class="go" data-f onClick={() => setMore(true)}>Other stores</button>}</div>}</header>
    <Facts of={[["Developer", s.by], ["Released", s.released && new Date(s.released).toLocaleDateString(undefined, { year: "numeric", month: "long", day: "numeric" })], ["Controller", s.pad ? say("Full support") : say("Not confirmed")], ["Players", s.couch ? say("Shared screen") : ""], ...(d ? d.places.filter((p) => p.price && !p.free).map((p) => [SHOP[p.shop], cost(p)] as [string, string]) : [])]} />
    {more && <Sheet label="Other stores" side onClose={() => setMore(false)}><h1>Other stores</h1><p class="lead">These stores don't share their prices, so Universal opens them and searches for the game.</p>{rest.map((p, i) => <Item key={p.shop} auto={!i} title={SHOP[p.shop]} value={p.owned ? "In your library" : undefined} onClick={() => open(p)} />)}</Sheet>}
  </Sheet>;
}
