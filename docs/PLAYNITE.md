# Universal and Playnite

[Playnite](https://playnite.link) is a desktop library manager with a full-screen mode. Universal only has the couch side, so this page compares what you can do, not how it looks. It was written from Playnite's public source in December 2026. Universal's helper for Playnite extensions uses Playnite's public SDK.

## Where each feature is

| In Playnite | In Universal |
| --- | --- |
| Steam, Epic, GOG, EA, Ubisoft, Battle.net, Xbox, Amazon, itch.io, Humble, Rockstar | Found automatically, no plugins. |
| Games you own but haven't installed | Dimmed in the library for Steam, Epic, GOG, Ubisoft, Amazon, itch.io and Humble. Press A to install. Not for EA, Battle.net, Rockstar or Xbox. |
| Play time from stores | Steam, GOG and itch.io. Settings, Library. |
| Add games by hand, scan folders | Settings, Library: pick a program, scan extra folders, or add just a name. |
| Exclusion list | Remove a game from its Options. Bring it back in Settings, Library. |
| Descriptions, genres, scores, links and the rest | Looked up on Steam, GOG, Wikipedia and Wikidata, or with a Playnite extension such as IGDB. Press X on a game, then About this game. |
| Edit any field | Options, Edit details. Your changes always win over what was found, and can be undone. |
| Covers, backgrounds, icons | Options, Artwork: pick from what was found, or use your own picture. |
| Completion status, favorites, hidden, notes, user score | On the game's page and in Options. You can rename the statuses. |
| Categories | Called lists. |
| Filters, "match all" | View button in Games. 21 things to filter by. |
| Filter presets | Save this filter. It becomes a button in Games and, if you like, a row on Home. |
| Sorting | 13 orders, either way round. |
| Random game | Pick for me. It respects the filter. |
| Edit many games at once | Filter, Select several games. |
| Statistics | Apps, Statistics. |
| Merging duplicates | By itself: stores, consoles and recomps of a game are [editions](EMULATORS.md#editions) of one entry. |
| Several play actions, links, emulators, scripts | Options, Ways to start. Universal asks which, or remembers. |
| How play time is tracked | Options, What counts as playing. |
| Variables such as `{InstallDir}` | The same names work. |
| Scripts before, during and after | For one game, one emulator or every game. |
| Built-in and custom emulators | [Set up for you](EMULATORS.md), or add your own in Settings, Emulators. |
| HDR per game | Options, Turn on HDR. |
| Close store apps after a game | Settings, Starting games. |
| Themes and extensions | [Add-ons](ADDONS.md), including [many Playnite extensions](ADDONS.md#playnite-extensions). |
| `playnite://` links and command line | `universal://start/<id>`, `universal://show/<id>` and `--start <id>`. Links are off until you turn them on. |
| Desktop shortcuts | Options, Put a shortcut on the desktop. |
| Backups, updates, safe mode, diagnostics | Settings, Backups and Settings, Updates. |
| Portable copy | Start with `--data <folder>`. |
| Languages | English, Spanish, German, French, Brazilian Portuguese, Italian, Polish, Russian, Simplified Chinese. |
| Full-screen settings | Settings, Look and sound: theme, text size, games in a row, names, clock, battery, backgrounds, music and volumes. |

## Different on purpose

- **No desktop mode, tray icon or window layouts.** Everything works from a controller.
- **No free grouping of the grid.** Filters, saved filters and rows on Home do that job.
- **No icons, custom sort names per field or HTML descriptions.** They don't help from three metres away.
- **Library lookups need no accounts or keys.** The exception is the full Steam list, where you sign in once on Steam's own page.

## Moving over

Settings, Library, **Bring in your Playnite library** copies play time, favorites, hidden games, notes, lists, statuses, descriptions and covers. It shows what it found first, makes a backup, and only fills gaps: anything you've set in Universal stays. Playnite isn't changed, and you can run it again later.

## What Playnite still does better

- **Extensions.** Many run in Universal, but not all: themes, side panels and anything that changes Playnite's own screens can't. Only a few have been tried here.
- **Languages.** Playnite has many more, checked by people who speak them.
- **Years of use.** Universal is new. The [README](../README.md#not-tested-yet) lists what hasn't been tested.
