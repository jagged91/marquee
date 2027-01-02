# Summa

![Summa. Play Everything.](docs/summa.jpg)

**Play Everything.** Summa is a full games console running on your PC: it finds every game, ROM, emulator and launcher on the machine, puts them in one full-screen library, and lets you run the whole PC from a controller.

![Home, with the games played last](docs/home.jpg)

| | |
| --- | --- |
| ![Every PC game in one library](docs/games.jpg)<br>**Every PC game in one library** | ![A page for each game](docs/game.jpg)<br>**A page for each game** |
| ![Consoles, with their own look](docs/systems.jpg)<br>**Consoles, with their own look** | ![Console games rebuilt for PC](docs/recomps.jpg)<br>**Console games rebuilt for PC** |
| ![A store for all of it](docs/store.jpg)<br>**A store for all of it** | ![Themes](docs/themes.jpg)<br>**Themes, or colors that follow the game** |

> **Early release.** Summa has been used on one PC, with simulated controllers. See [what hasn't been tested](#not-tested-yet). It was called Universal until 0.10, and Marquee before that; updating keeps your library, settings and shortcuts.

## What it does

- **Finds your games.** Steam, Epic, GOG, EA, Ubisoft, Battle.net, Xbox and more, plus other PC games, ports and ROMs for 82 systems. It only reads; nothing is moved or renamed.
- **One entry for each game.** Copies from several stores, consoles and PC ports are editions of one game, and you pick which to play. [Details](docs/EMULATORS.md#editions).
- **Runs the whole PC from a controller.** Press Home anywhere for the quick menu. Windows that weren't built for a controller get a pointer and an on-screen keyboard.
- **Emulators that set themselves up.** Each one arrives the first time a game needs it, with controls, graphics and folders taken care of. [How emulators work here](docs/EMULATORS.md).
- **Recomps and decomps.** Browse about 3,000 projects and let Summa build them from your own copy. [More](#recomps-and-decomps).
- **A store for all of it.** What's popular, on sale and free on Steam, GOG, PC Game Pass, itch.io and Legacy Games, with homebrew, open source games and TV apps to install. You choose which stores are listed, and always buy in the store itself.
- **Installs without the store's window.** Optional, for Steam, Epic, GOG, Amazon and PC Game Pass. [How it works](#good-to-know).
- **Achievements, notifications and updates**, each in one place.
- **Remote play** through Moonlight, to a phone, TV or Steam Deck.
- **Yours to change.** Themes, fonts, text size, launch videos and settings for each game, in nine languages. Coming from Playnite? [Bring your library along](docs/PLAYNITE.md#moving-over).

There's also a media tab, a browser, a file manager and an FTP server.

Summa doesn't include or download games you need to own. Ports that need original game files say so.

## Install

Download `Summa-Setup.exe` from Releases and run it. It installs Summa for your Windows account only, asks for no administrator rights, and adds it to the Start menu and to Windows' list of apps, where you can remove it again. Removing keeps your library, settings and saves unless you tick the box that deletes them. To put it somewhere yourself, take the zip instead, unpack it anywhere, and run `Summa.exe`.

The first start is a short set-up: pick the stores you use, and sign in to them while Summa searches the PC for games. Accounts can wait until later, and it carries on where it was if you close it halfway.

![Picking your stores the first time](docs/setup.jpg)

You need 64-bit Windows 10 (2004) or 11. The [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) is already part of Windows 11 and most copies of Windows 10.

The program isn't code-signed, so Windows may warn you the first time. Your library, settings and store installs live in `%LOCALAPPDATA%\Summa`. If you had it under an older name, they stay in that folder.

## Controls

| Button | In Summa | When the pointer is showing |
| --- | --- | --- |
| Left stick / D-pad | Move | Move pointer / arrow keys |
| Right stick | | Scroll |
| A | Play, open | Left click |
| B | Back | Esc (browser: back) |
| X | Options | Right click |
| Y | Search | Keyboard |
| LB / RB | Change tab | Shift+Tab / Tab (browser: change tab) |
| LT / RT | Jump by letter | LT: slow, precise pointer |
| Menu | Quick menu, at Power | Enter |
| **Home** | Quick menu | Quick menu |

Press **Home** again to go back. Hold it and press LB/RB to switch windows, X to turn the pointer on or off, Y for the keyboard, or B to close what's open. If Windows can't see your controller's home button, hold View and Menu together. While a game has the screen, the home button is the only one Summa listens to.

Everything works with a keyboard too. Press **?** for the list of shortcuts; **Ctrl+Alt+Home** is the home button.

## Recomps and decomps

They're in the store, under Recomps. The list comes from [RecompLauncher](https://recomplauncher.com)'s open catalog, and Summa follows the setup steps written there. If you use RecompLauncher already, the games it installed join your library by themselves, next to the originals. Their files stay where they are.

- Most projects need your own copy of the original game. Summa looks for it among your ROMs and never supplies one.
- These are programs by many different people. Summa shows who made each one before installing, and you decide.
- Projects that need keys from a console, and PC versions of Switch games, aren't offered.

## Good to know

- **Games can still see your controller** while Summa is on screen. Most ignore it in the background; a few don't.
- **Programs running as administrator** ignore input from normal programs. Settings has an option to restart Summa as administrator.
- **Other programs and the home button.** Steam and the Xbox Game Bar can react to it too. Summa checks their settings when it starts and tells you what to turn off. It doesn't change Steam's settings itself. Holding the button for long can open Windows' own app switcher, so just press it.
- **Steam Controllers** are read directly, so they work here while Steam is open. If buttons register twice, turn that off in Settings, or disable Steam's desktop layout for the controller.
- **Store installs run with your permissions.** Free games, homebrew and apps were chosen by hand. Downloads are checked against the checksum GitHub publishes, when there is one, and homebrew against the exact file that was reviewed.
- **What goes online:** names of non-Steam PC games go to Steam's search to find artwork, and ROM box art comes from the libretro thumbnail server. Descriptions and scores come from Steam, GOG, Wikipedia and Wikidata, which see the names of your games. Settings can turn this off. Summa asks GitHub for a new version each time it starts, unless you turn that off. The store talks to GitHub, and shows prices and pictures from Steam, GOG, Epic, Microsoft, itch.io and Legacy Games. Steam, GOG, Microsoft and Legacy Games see what you search for there. Stores you turn off in Settings, under Stores, aren't asked. RetroArch and its cores come from libretro's server. The recomp list and its pictures come from RecompLauncher's site; the list is fetched when you open Recomps, or after a search that finds PC ports. SteamGridDB is asked only if you add your own key, and then before the others. The same goes for IGDB, which sees the name or Steam number of a game when you open its page. HowLongToBeat opens in the browser only when you press its button. Downloads you start in the browser connect to wherever they come from, and the browser says so first when other people can see your IP address. Discord status is off until you turn it on; hidden games are never shown, and it goes through the Discord app on your PC. There's no telemetry.
- **The FTP server** is off until you turn it on, and runs only while Summa is open. It answers private network addresses only, asks for a password, and starts out sharing one folder made for it. It can encrypt with explicit TLS, using its own certificate, so your FTP app will ask you to trust it the first time. Plain FTP sends the password unencrypted. Your FTP app has to use passive mode.
- **Installing a store** ends in that store's own window, and Windows usually asks for permission first. Have a mouse or keyboard nearby, since that question can't be answered with a controller.
- **Installing without a store's app** uses [legendary](https://github.com/legendary-gl/legendary) for Epic, [gogdl](https://github.com/Heroic-Games-Launcher/heroic-gogdl) for GOG and [nile](https://github.com/imLinguin/nile) for Amazon. The stores don't support them and could stop them from working. Summa downloads one exact version of each from GitHub when you sign in, and checks it. The sign-in is kept in Summa's own data folder on this PC, where programs running under your Windows account can read it. Cloud saves don't sync for games installed this way. EA, Ubisoft and Battle.net offer no way to do this, so their own windows still open.
- **Steam in the background** uses what Steam's website and phone app use to install games remotely. Valve doesn't document it, so it could stop working, and Steam's own window then takes over. Steam has to be on this PC and signed in to the same account, and it picks the folder. The sign-in is kept encrypted for your Windows account.
- **Microsoft Store and Game Pass installs** use a part of Windows that Microsoft calls retired. The library lists the Xbox games that are installed, not everything you own, because Windows doesn't share that list. When Windows turns an install down, the Microsoft Store is one press away.
- **Remote play** is off until you turn it on in Settings, and runs only while Summa is open. It needs Sunshine or Vibepollo on this PC. With Vibepollo and its SudoVDA display driver (choose it in Vibepollo's setup; Windows will trust its maker's certificate), each device gets a screen of exactly its own size. With Sunshine, your real screen changes size while you stream.
- **Nintendo Switch.** Summa can start a Switch emulator you already have. If you have more than one, it asks which to use. It doesn't install, link to, configure or recommend one, and doesn't touch keys or firmware. [Why](docs/EMULATORS.md#nintendo-switch).

### Not tested yet

- Remote play from a separate device. On one PC, the real Moonlight app found Summa by itself, paired, and streamed Summa and a game from a virtual 1280x800 screen at 90 Hz with Vibepollo 2.18.9 and SudoVDA. An actual Steam Deck, phone or TV, a controller through Moonlight, and HDR haven't been tried.
- Physical controllers, including the Steam Controller, and pressing a real home button. Tests use virtual Xbox 360 and PS4 controllers.
- Controller setup in a running game with DuckStation, xemu and RPCS3. Their settings files have been changed and restored correctly, but nobody has played with the result. RetroArch, PCSX2, Dolphin and Cemu have been started with it.
- Controller setup together with Steam Input.
- Built-in RetroArch on every system. NES, SNES, N64, GameCube, Game Boy Advance, DS and Genesis games have been started with it.
- Multiple monitors, HDR switching, Windows 10.
- Games from Amazon, itch.io, Humble, Rockstar, Riot and Legacy Games. These were written against sample files, not real accounts.
- Discord status with the real Discord app. It has been checked against a stand-in, and needs a [Discord application ID](https://discord.com/developers/applications) for now.
- Installing the newest store items: homebrew, and the PC games added after 0.7.0. Their downloads were checked, but not installed.
- Steam, Epic, GOG and Amazon sign-ins and installs with a real account. They were tested from start to finish against stand-ins.
- A real install from the Microsoft Store. Only reading Windows' list of installs was tried.
- Installing a store app all the way through. The downloads' signatures were checked, but no setup program has been run.
- The FTP server with a phone or console app. It has been tested on one PC, with and without encryption.
- Getting a SteamGridDB key or an IGDB secret through the setup steps with a real account.
- Finding a game after a real setup program has installed it.
- The bigger pointer in place of Windows' own, and quitting store games that ignore being closed (tested with a stand-in program).
- The Xbox and PlayStation 3 steps of the system files wizard.
- Controllers joining a running game, with several real controllers.
- Setting up most recomps. The steps have been tested from start to finish with a small made-up project; the catalog has thousands.
- Updating Vibepollo or Sunshine from Summa, and updates of recomps from a real new release. Summa itself, mGBA, PCSX2 and RetroArch cores have been updated for real.
- Media controls with Spotify itself. They were tested with a small player that uses the same Windows feature.
- Translations. No native speaker has checked them.

## Build

Needs the .NET 10 SDK and Node 22 or later.

```powershell
cd ui; npm ci; npm run build; cd ..
dotnet run --project src/Summa -c Release
dotnet test tests/Summa.Tests
```

If the build complains about missing files, move the checkout to a shorter path.

- `src/Summa`: the Windows side in C#. Window manager, controller input, library scanner, launching, store, browser.
- `ui`: the interface in TypeScript and Preact, shown in WebView2.
- `ui/src/words.txt`: translations. Every phrase is one row, in nine languages separated by `|`. To add a language, add a column and its code in `ui/src/words.ts`. A phrase without a row stays in English.
- `data`: systems, emulators and known programs. `catalog.json` holds the emulators Summa can install.
- `data/store.json`: what the store offers, one item per line. Summa checks the copy on `main` once a day, so changes reach everyone without a new version. Add homebrew with `python tools/add_homebrew.py`, other items by hand, then run `python tools/check_catalog.py`.

`Summa.exe --scan-report report.json` writes what the scanner found, which helps in bug reports. Look it over before sharing: it contains file paths.

## License

GPL-3.0. See [LICENSE](LICENSE) and [THIRD_PARTY.md](THIRD_PARTY.md).
