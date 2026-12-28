# Marquee

Console mode for Windows PCs. Marquee finds every game, ROM, emulator and launcher on the machine, puts them in one full-screen library, and lets you run the whole PC from a controller.

![The store](docs/store.jpg)

> **Early release (0.1).** It has been used on one PC, with simulated controller input. See [what hasn't been tested](#not-tested-yet).

## What it does

- **Finds everything by itself.** Reads your Steam, Epic, GOG, EA, Ubisoft, Battle.net and Xbox libraries, then searches every fixed drive for other games, PC ports, emulators and ROMs. It only reads; nothing is moved or renamed.
- **Sorts ROMs by system.** 82 systems, with regions, revisions and discs grouped under one title. It picks an emulator you already have, and you can change it per system or per game.
- **One thing on screen at a time.** Marquee stretches windows to fill the screen, hides the taskbar and switches between them. When you leave, everything goes back where it was, even if Marquee crashes.
- **Home button from anywhere**, and back into the game with a second press.
- **A pointer when you need one.** Windows that weren't built for a controller get a large cursor, scrolling and an on-screen keyboard.
- **Steam Input for every game.** Steam games already have it. One hidden Steam shortcut extends it to emulators and everything else (optional, in Settings).
- **Emulators that set themselves up.** Install RetroArch or PCSX2 from the store and Marquee handles cores, BIOS placement, folders and controls. Press Home and Menu in a game to save, load, fast forward or restart, and pick up where you left off next time. [How emulators work here](docs/EMULATORS.md).
- **A store for open source.** Install recompiled console games, emulators and open source games straight from their GitHub releases, or search GitHub for more.
- **A browser and a file manager**, both built for the couch.

Marquee doesn't include or download games you need to own. Ports that need original game files say so.

## Install

Download the zip from Releases, unpack it anywhere, and run `Marquee.exe`. You need 64-bit Windows 10 (2004) or 11. The [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) is already part of Windows 11 and most copies of Windows 10.

The program isn't code-signed, so Windows may warn you the first time. Your library, settings and store installs live in `%LOCALAPPDATA%\Marquee`.

## Controls

| Button | In Marquee | When the pointer is showing |
| --- | --- | --- |
| Left stick / D-pad | Move | Move pointer / arrow keys |
| Right stick | | Scroll |
| A | Play, open | Left click |
| B | Back | Esc (browser: back) |
| X | Options | Right click |
| Y | Search | Keyboard |
| LB / RB | Change tab | Shift+Tab / Tab (browser: change tab) |
| LT / RT | Jump by letter | LT: slow, precise pointer |
| Menu | Volume, open windows, power | Enter |
| **Home** | Back to the last window | Go home |

Hold **Home** and press LB/RB to switch windows, X to turn the pointer on or off, Y for the keyboard, Menu for the game menu, or B to close what's open. If Windows can't see your controller's home button, hold View and Menu together.

## Good to know

- **Games can still see your controller** while Marquee is on screen. Most ignore it in the background; a few don't.
- **Programs running as administrator** ignore input from normal programs. Settings has an option to restart Marquee as administrator.
- **Steam's guide button.** If Steam is running, it may also react to the home button. Turn off "Guide button focuses Steam" in Steam's controller settings.
- **Steam Controllers** are read directly, so they work here while Steam is open. If buttons register twice, turn that off in Settings, or disable Steam's desktop layout for the controller.
- **Store installs run with your permissions.** Items in the built-in list were chosen by hand; anything else shows a warning first. Downloads are checked against the checksum GitHub publishes, when there is one.
- **What goes online:** names of non-Steam PC games go to Steam's search to find artwork, and ROM box art comes from the libretro thumbnail server. Settings can turn both off. The store talks to GitHub. RetroArch and its cores come from libretro's server. There's no telemetry.
- **Nintendo Switch.** Marquee can start a Switch emulator you already have. It doesn't install, link to, configure or recommend one, and doesn't touch keys or firmware. [Why](docs/EMULATORS.md#nintendo-switch).

### Not tested yet

- Physical controllers, including the Steam Controller. Tests use a virtual gamepad that goes through the same SDL code (connection, mapping, polling) as a real one.
- Built-in RetroArch on every system. NES, SNES, N64, GameCube, Game Boy Advance, DS and Genesis games have been started with it, and PlayStation 2 with PCSX2.
- Multiple monitors, HDR switching, Windows 10.

## Build

Needs the .NET 10 SDK and Node 22 or later.

```powershell
cd ui; npm ci; npm run build; cd ..
dotnet run --project src/Marquee -c Release
dotnet test tests/Marquee.Tests
```

If the build complains about missing files, move the checkout to a shorter path.

- `src/Marquee`: the Windows side in C#. Window manager, controller input, library scanner, launching, store, browser.
- `ui`: the interface in TypeScript and Preact, shown in WebView2.
- `data`: systems, emulators, known programs and the store catalog. To add a store item, edit `data/catalog.json` and run `python tools/check_catalog.py`.

`Marquee.exe --scan-report report.json` writes what the scanner found, which helps in bug reports. Look it over before sharing: it contains file paths.

## License

GPL-3.0. See [LICENSE](LICENSE) and [THIRD_PARTY.md](THIRD_PARTY.md).
