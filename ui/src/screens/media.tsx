import { useState } from "preact/hooks";
import { call } from "../bridge";
import { Sheet, Toggle } from "../components";
import { Deck, Fi, Plate, type Spot } from "../deck";
import { art, asleep, fail, media, screen, setSettings, settings, shown, type Entry } from "../state";
import { appSpot, glyphSpot } from "./home";
import { jumpTo, openOptions } from "./library";
import { part } from "./store";

type Of = "tv" | "music";
/** Streaming sites: id, name, address, color, and what they're for. They open in Universal's browser. */
export const SITES: [string, string, string, string, Of | "cloud"][] = [
  ["youtube", "YouTube", "https://www.youtube.com/", "#c4302b", "tv"], ["netflix", "Netflix", "https://www.netflix.com/browse", "#a5121a", "tv"], ["prime", "Prime Video", "https://www.primevideo.com/", "#12679b", "tv"], ["disney", "Disney+", "https://www.disneyplus.com/", "#1b3f8f", "tv"], ["max", "HBO Max", "https://www.hbomax.com/", "#5a2d9c", "tv"], ["appletv", "Apple TV", "https://tv.apple.com/", "#3d4350", "tv"], ["hulu", "Hulu", "https://www.hulu.com/", "#157a50", "tv"], ["paramount", "Paramount+", "https://www.paramountplus.com/", "#1450b8", "tv"], ["peacock", "Peacock", "https://www.peacocktv.com/", "#6b5710", "tv"], ["crunchyroll", "Crunchyroll", "https://www.crunchyroll.com/", "#b85a14", "tv"], ["twitch", "Twitch", "https://www.twitch.tv/", "#6a3fc0", "tv"], ["plex", "Plex", "https://app.plex.tv/", "#8a6410", "tv"], ["tubi", "Tubi", "https://tubitv.com/", "#5c2a9d", "tv"], ["pluto", "Pluto TV", "https://pluto.tv/", "#4a4d12", "tv"],
  ["spotify", "Spotify", "https://open.spotify.com/", "#147a3a", "music"], ["ytmusic", "YouTube Music", "https://music.youtube.com/", "#94231f", "music"], ["applemusic", "Apple Music", "https://music.apple.com/", "#a3283f", "music"], ["tidal", "Tidal", "https://listen.tidal.com/", "#33424d", "music"], ["soundcloud", "SoundCloud", "https://soundcloud.com/", "#ad4a10", "music"],
  ["xcloud", "Xbox Cloud Gaming", "https://www.xbox.com/play", "#1a6b1a", "cloud"], ["gfn", "GeForce NOW", "https://play.geforcenow.com/", "#4f7a08", "cloud"], ["luna", "Amazon Luna", "https://luna.amazon.com/", "#6b35b5", "cloud"]];

const TV = /^(netflix|disney\+?|(amazon )?prime video|hulu|(hbo )?max|apple tv|paramount\+?|peacock|crunchyroll|plex( (htpc|desktop|for windows))?|kodi|jellyfin( (media player|desktop))?|emby( theater)?|stremio|vacuumtube|freetube|youtube( tv)?|twitch|bbc iplayer|itvx|channel 4|now tv|dazn|espn|mubi|tubi|pluto tv|viki|roku|iptv\b.*|smart iptv|mediaportal|vlc( media player)?|potplayer.*|mpc-(hc|be).*|media player classic.*|mpv(\.net)?|smplayer|kmplayer.*|gom player.*|media player|films & tv|movies & tv|infuse|cyberlink powerdvd.*|powerdvd.*)$/i;
const MUSIC = /^(spotify|apple music|amazon music|tidal|deezer|qobuz.*|soundcloud|youtube music|foobar2000.*|musicbee|itunes|winamp|aimp|roon|plexamp|dopamine.*|vibe)$/i;
/** Whether something on this PC is for watching or listening. The player's own answer comes first. */
export function mediaOf(e: Entry): Of | null {
  if (e.kind === "game" || e.kind === "rom" || e.kind === "port") return null; const say = settings.value.mediaApps?.[e.id], n = e.name.replace(/\s*\(?(64|32)[ -]?bit\)?|\s*\(x(64|86)\)/gi, "").trim(), guess = MUSIC.test(n) ? "music" : TV.test(n) ? "tv" : null;
  return say === false ? null : guess ?? (say ? "tv" : null);
}
export const siteSpot = ([id, name, url, color]: (typeof SITES)[number]): Spot => ({ id: "site:" + id, name, look: () => {}, act: () => { asleep.value = true; call("browser", { url }).catch(fail); }, meta: "Opens in Universal's browser", face: <Plate name={name} color={color} own><i class="initial">{name[0]}</i></Plate> });
export const flipSite = (id: string) => { const have = settings.value.sites; return setSettings({ sites: have.includes(id) ? have.filter((x) => x !== id) : [...have, id] }); };

const folder = (label: string) => () => { call<{ places: { label: string; path: string }[] }>("files.places").then((p) => { jumpTo.value = p.places.find((x) => x.label === label)?.path ?? null; screen.value = { name: "files" }; }).catch(fail); };
export function MediaTab() {
  const [pick, setPick] = useState<Of | "apps" | null>(null), m = media.value, have = settings.value.sites;
  // One kind of thing twice is noise: the app wins over the site with the same name.
  const last = (e: Entry) => (e.last ? Date.parse(e.last) : 0), apps = shown.value.filter((e) => e.installed && mediaOf(e)).sort((a, b) => last(b) - last(a) || a.name.localeCompare(b.name)), names = new Set(apps.map((e) => e.name.toLowerCase()));
  const row = (k: Of): Spot[] => [...apps.filter((e) => mediaOf(e) === k).map(appSpot), ...SITES.filter(([id, n, , , of]) => of === k && have.includes(id) && !names.has(n.toLowerCase())).map(siteSpot)];
  const act = (what: string) => () => { call("media.do", { what }).catch(fail); };
  const now: Spot[] = m ? [{ id: "now", name: m.title, from: m.artist || undefined, meta: m.plays ? "Playing now" : "Paused", look: () => {}, act: act("toggle"), face: m.pic ? <img src={/^(data|https?):/.test(m.pic) ? m.pic : art(m.pic)} alt="" /> : <Plate name={m.title} own><Fi g={m.plays ? "\uE769" : "\uE768"} /></Plate> }, ...(m.next ? [glyphSpot("next", "Next", "\uE893", "Skip to the next one", act("next"))] : [])] : [];
  const site = pick === "tv" || pick === "music";
  return <><Deck keep="media" onOptions={openOptions} shelves={[
    { title: "Playing now", spots: now },
    { title: "Movies and TV", spots: [...row("tv"), glyphSpot("add-tv", "Add a service", "\uE710", "Netflix, Disney+, YouTube and more", () => setPick("tv"))] },
    { title: "Music", spots: [...row("music"), glyphSpot("add-music", "Add a service", "\uE710", "Spotify, Apple Music and more", () => setPick("music"))] },
    { title: "Your files", spots: [glyphSpot("videos", "Videos", "\uE8B2", "Your Videos folder", folder("Videos")), glyphSpot("songs", "Music", "\uE8D6", "Your Music folder", folder("Music")), glyphSpot("photos", "Pictures", "\uE91B", "Your Pictures folder", folder("Pictures"))] },
    { title: "More", spots: [glyphSpot("mine", "Choose apps", "\uE71D", "Pick which apps on this PC show up here", () => setPick("apps")), glyphSpot("more", "Get more apps", "\uE719", "Free apps made for the TV", () => { part.value = "apps"; screen.value = { name: "store" }; })] },
  ]} />
    {site && <Sheet label="Services" side onClose={() => setPick(null)} hints={[["a", "On or off"], ["b", "Done"]]}><h1>{pick === "tv" ? "Movies and TV" : "Music"}</h1><p class="lead">These open in Universal's browser. Sign in once and it remembers you.</p>{SITES.filter((s) => s[4] === pick).map(([id, name]) => <Toggle key={id} title={name} on={have.includes(id)} set={() => flipSite(id)} />)}</Sheet>}
    {pick === "apps" && <Sheet label="Choose apps" side onClose={() => setPick(null)} hints={[["a", "On or off"], ["b", "Done"]]}><h1>Media apps</h1><p class="lead">Media apps are found automatically. Turn on any others you'd like here.</p>{shown.value.filter((e) => e.installed && (e.kind === "app" || mediaOf(e))).sort((a, b) => Number(!!mediaOf(b)) - Number(!!mediaOf(a)) || a.name.localeCompare(b.name)).map((e) => <Toggle key={e.id} title={e.name} on={!!mediaOf(e)} set={(v) => setSettings({ mediaApps: { ...settings.value.mediaApps, [e.id]: v } })} />)}</Sheet>}</>;
}
