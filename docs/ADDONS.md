# Add-ons

An add-on can change the look, add games, look up details, react to games starting and stopping, or add entries to a game's Options. You can write one in anything that runs from a command line.

**Add-ons run with your permissions.** Universal doesn't check them. Only install ones you trust.

## Install one

Settings, Add-ons, Find add-ons lists GitHub projects with the topic `universal-addon`. You can also type a project's address. A new add-on stays off until you turn it on. If one causes trouble, choose Restart without add-ons under Backups and updates, or start Universal with `--safe`.

## Playnite extensions

Many extensions made for [Playnite](https://playnite.link) run here too: ones that add games, look up details, react to games or add menu entries. Settings, Add-ons shows the ones in your Playnite, all off. Find add-ons, Made for Playnite lists the rest from Playnite's own add-on database.

- Turning one on starts it with a **copy** of its Playnite settings, sign-ins included. Universal never writes to Playnite's folder.
- They run in a separate 32-bit helper program, because that's what they're built for. If one crashes, Universal keeps going.
- Their settings windows are desktop windows. The pointer and the on-screen keyboard work in them.

What was tried, without anyone's account:

| Extension | |
| --- | --- |
| IGDB | Finds game details |
| DuplicateHider | Settings, menus and hiding work |
| Steam News and Players Viewer | The news page opens, and a game's Options show its news and player count. Some pictures are missing, because Steam's news lists addresses that don't exist |
| Steam Search | Searches the Steam store |
| Local Library, Nexus Mods checker, LaunchBox, SteamGridDB | Start and show their menus and settings. LaunchBox needs its download first, SteamGridDB a key |
| HowLongToBeat | Settings, search window and panel open, but searches fail in Playnite too ([reported](https://github.com/Lacro59/playnite-howlongtobeat-plugin/issues/413)) |
| Steam Reviews Viewer | Its panel opens, but Steam no longer answers at the address it asks (December 2026), so it finds no reviews |
| Install Button | Starts, but it only adds a button to Playnite's own page, so there's nothing to see |

What an extension draws on a game's page in Playnite opens from that game's Options here. Its searches and top bar buttons are in Settings, Add-ons.

Extension windows fill the screen and work with the controller: the D-pad moves, A selects, B goes back, X opens a context menu, LB and RB switch tabs, the right stick scrolls, and choosing a text field opens the keyboard. Web pages, such as a sign-in, use the pointer. If a window has something the D-pad can't reach, turn the pointer on in the quick menu.

These can't work: Playnite themes, and extensions that rework Playnite's own screens. Some extensions are also broken at their source; the IGN one no longer finds anything in Playnite either.

## Make one

Make a folder in `%LOCALAPPDATA%\Universal\addons` with an `addon.json`:

```json
{
  "name": "My add-on",
  "about": "One line about it",
  "author": "You",
  "version": "1.0",
  "theme": "theme.css",
  "library": "games.ps1",
  "details": "details.ps1",
  "events": { "gameStarted": "lights.bat on", "gameStopped": "lights.bat off" },
  "actions": [ { "title": "Open the wiki", "command": "wiki.ps1", "for": "game" } ]
}
```

Leave out what you don't need. A command is a file in the add-on's folder with optional arguments, or a command line. `{dir}` becomes the add-on's folder. Scripts, batch files and programs all work. Text is UTF-8 both ways.

To share it, put it on GitHub with the topic `universal-addon`.

### theme

A style sheet loaded after Universal's own. Most looks only need the variables:

```css
:root {
  --ink: #0b0d17;      /* background */
  --ink-2: #141829;    /* panels */
  --ink-3: #1f2540;    /* buttons */
  --glow: #2a3160;     /* light behind the page */
  --text: #f6f1e7;
  --dim: #b4b5c8;
  --lamp: #ffb84d;     /* highlight */
  --on-lamp: #241500;  /* text on the highlight */
}
```

Fonts and pictures can come from the add-on's folder. Nothing loads from the internet. Class names may change between versions.

### library

Runs on each scan. Print a JSON list within 90 seconds:

```json
[ { "id": "42", "name": "My Game", "target": "D:\\Games\\my.exe", "args": "-w", "folder": "D:\\Games",
    "installed": true, "install": "mystore://install/42", "uninstall": "mystore://remove/42",
    "played": 3600, "details": { "genres": ["Puzzle"] } } ]
```

`id` and `name` are required and `id` must stay the same between runs. `target` is a program or a link. `played` is in seconds.

### details

Gets one game on standard input, `{"id", "name", "system", "source"}`, and prints what it knows within 30 seconds. Every field is optional:

```json
{ "about": "…", "genres": [], "tags": [], "features": [], "developers": [], "publishers": [], "series": [],
  "regions": [], "age": "PEGI 12", "released": "1999-04-01", "critic": 85, "community": 90,
  "links": [ { "name": "Wiki", "url": "https://…" } ], "cover": "https://…", "hero": "https://…" }
```

Print nothing if you don't know the game.

### events and actions

Events: `appStarted`, `appStopped`, `libraryUpdated`, `gameStarting`, `gameStarted`, `gameStopped`. Universal doesn't wait for them. An action's `for` is `game` (in a game's Options) or `app` (in Settings, Add-ons).

These environment variables describe the game. Scripts you attach to games in Universal get the same ones, and PowerShell lines there also get `$Game`.

| Variable | |
| --- | --- |
| `UNIVERSAL_EVENT` | What happened |
| `UNIVERSAL_GAME_ID`, `UNIVERSAL_GAME_NAME` | |
| `UNIVERSAL_GAME_SOURCE` | `steam`, `epic`, … |
| `UNIVERSAL_GAME_SYSTEM` | For console games |
| `UNIVERSAL_GAME_DIR`, `UNIVERSAL_GAME_ROM` | |
| `UNIVERSAL_EMULATOR` | |
| `UNIVERSAL_SECONDS` | Length of the session, once it's over |
| `UNIVERSAL_DATA` | Universal's data folder (add-ons only) |

## Translations

These are part of Universal, not add-ons. Every phrase is one row in [`ui/src/words.txt`](../ui/src/words.txt): English, Spanish, German, French, Portuguese, Italian, Polish, Russian, Chinese, separated by `|`. To add a language, add a column and its code in `ui/src/words.ts`. `node tools/words.mjs` in `ui` lists every phrase the interface uses. A phrase without a row stays in English. Corrections are very welcome: no native speaker has checked the current ones.
