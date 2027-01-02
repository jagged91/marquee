# Third-party work

Summa's emulator and system definitions (`data/emulators.json`, `data/systems.json`) are derived from [Playnite](https://github.com/JosefNemec/Playnite). They are used under the MIT license:

```
MIT License

Copyright (c) 2020 Josef Nemec

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

Libraries and fonts:

| Project | License |
| --- | --- |
| [SDL 3](https://libsdl.org) through [ppy.SDL3-CS](https://github.com/ppy/SDL3-CS) | zlib, MIT |
| [SharpCompress](https://github.com/adamhathcock/sharpcompress) | MIT |
| [MonoTorrent](https://github.com/alanmcgovern/monotorrent), with [Mono.Nat](https://github.com/alanmcgovern/Mono.Nat) and [ReusableTasks](https://github.com/alanmcgovern/ReusableTasks) | MIT |
| [Microsoft WebView2 SDK](https://developer.microsoft.com/microsoft-edge/webview2/) | BSD-style |
| [Preact](https://preactjs.com) and Signals | MIT |
| [LiteDB](https://github.com/mbdavid/LiteDB) | MIT |
| [Big Shoulders](https://github.com/xotypeco/big_shoulders), [Instrument Sans](https://github.com/Instrument/instrument-sans), and Bricolage Grotesque, Exo 2, Figtree, Fraunces, Geologica, Lexend, Nunito, Orbitron, Outfit, Pixelify Sans and Space Grotesk through [Fontsource](https://fontsource.org) | SIL OFL 1.1 |

Downloaded from their own release pages when you sign in to a store for direct installs, and run as separate programs:

| Project | License |
| --- | --- |
| [legendary](https://github.com/legendary-gl/legendary) 0.21.1 | GPL-3.0 |
| [gogdl](https://github.com/Heroic-Games-Launcher/heroic-gogdl) 1.4.1 | GPL-3.0 |
| [nile](https://github.com/imLinguin/nile) 1.2.0 | GPL-3.0 |

Box art is fetched at runtime from the [libretro thumbnail server](https://thumbnails.libretro.com) and Steam, from the pictures linked in [RecompLauncher's catalog](https://recomplauncher.com), and from [SteamGridDB](https://www.steamgriddb.com) if you add your own key. None is included here. Store pictures come from each project's own repository; one, `data/store-freedoom.jpg`, is a screenshot of [Freedoom](https://freedoom.github.io) (Copyright © 2001-2027 Contributors to the Freedoom project, [BSD license](https://github.com/freedoom/freedoom/blob/master/COPYING.md)). Game details are fetched from Steam, GOG, Wikipedia (CC BY-SA) and [Wikidata](https://www.wikidata.org) (CC0), and from [IGDB](https://www.igdb.com) if you add your own Twitch application. The time a game takes comes from IGDB too; nothing is read from HowLongToBeat.

Steam Big Picture, Playnite, GameConsoleMode, CouchMode, RecompLauncher and AmericasLauncher were looked at for ideas. No code from them is included. The recomp list and its setup files are published by RecompLauncher for any launcher to use.

The platform icons, start animations and launch video were made for Summa.

Signing in to debrid accounts and downloading through them follows the idea of [Debrid Manager for PS5](https://gitlab.com/johninnld/debrid-manager-ps5) (MIT, Copyright (c) 2026 JohninNL and the Debrid Manager contributors). Summa's version is written from scratch against the services' own APIs; no code is copied.
