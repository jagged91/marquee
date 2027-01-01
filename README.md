# Universal

The one place to play. Universal is a console mode for Windows PCs: it finds every game, ROM, emulator and launcher on the machine, puts them in one full-screen library, and lets you run the whole PC from a controller.

![Universal](docs/welcome.jpg)

![The store](docs/store.jpg)

> **Early release (0.7).** Universal was called Marquee until 0.5.4. Updating keeps your library, settings and shortcuts. It has been used on one PC, with simulated controllers. See [what hasn't been tested](#not-tested-yet).

## What it does

- **Finds everything by itself.** Reads your Steam, Epic, GOG, EA, Ubisoft, Battle.net and Xbox libraries, then searches every fixed drive for other games, PC ports, emulators and ROMs. Programs it can't place are listed in Settings, Library, where you can match them to a game. It only reads; nothing is moved or renamed.
- **Sorts ROMs by system.** 82 systems, with regions, revisions and discs grouped under one title. It gets the right emulator the first time you play, and starts the game.
- **One entry for each game.** Copies from several stores, several consoles and PC versions rebuilt from them are editions of one game. Universal asks which to play, with your last choice ready. On a console's page you get that console's edition, and any rebuilt from it. [Details](docs/EMULATORS.md#editions).
- **One thing on screen at a time.** Universal maximizes every window, hides the taskbar and switches between them. When you leave, everything goes back where it was, even if Universal crashes.
- **One button for everything.** Press Home anywhere for the quick menu, and again to go back. Save, load, close the game, switch windows, go to the library, change the sound output, reorder controllers, put the PC to sleep.
- **A screen for the game you're in.** It's there while a game starts, waits behind it with Resume and Quit, and stays until the game is really gone. A game that ignores being closed is ended after a few seconds.
- **Controllers that sort themselves out.** Universal matches players to controllers in seven emulators and gives every player the same layout. A second controller can join GameCube, PlayStation 1 and 2 games and everything in RetroArch without a restart. [Details](docs/EMULATORS.md#controllers).
- **Settings per game.** Pick the emulator, version, launch options, Steam Input and controller setup for a single game.
- **Downloads and news in one place.** An indicator at the top right shows how far downloads are and what you haven't read yet. Press the right stick for the panel: installs from Universal, Steam, GOG and Epic, new games, and updates that are ready. Epic doesn't say how far it is, and other stores don't show their downloads.
- **A pointer when you need one.** Windows that weren't built for a controller get a pointer, scrolling and an on-screen keyboard. Turn it on or off for a program in the quick menu and Universal remembers. It starts in the middle of the screen, and its size is in Settings, Look and sound.
- **Steam Input for every game.** Steam games already have it. One hidden Steam shortcut extends it to emulators and everything else (optional, in Settings). With a Steam Controller connected, games go through it by themselves, and a game's button layout opens from the quick menu.
- **A and B where you want them.** Nintendo games can keep Nintendo's layout or follow Xbox's, across emulators and recomps, on every controller.
- **One graphics preset for every console.** Low, Medium, High or Ultra sets resolution, filtering and accuracy in the emulators Universal installs. Universal picks the one that suits your PC and screen, and you can use another for a console or a single game. On a PC with two graphics cards, its emulators run on the faster one.
- **Achievements in one place.** Steam, Xbox and RetroAchievements on one page, and a message at the bottom of the screen when you unlock one. Steam and Xbox need no setup. Older games need a free RetroAchievements account, and the emulators are signed in for you.
- **Emulators that set themselves up.** Universal has its own copy of each one, which arrives the first time a game needs it, and handles cores, BIOS placement, folders and controls. Emulators you installed yourself aren't used or changed; your saves are copied over. Save, load, fast forward or restart from the quick menu, and pick up where you left off next time. [How emulators work here](docs/EMULATORS.md).
- **Recomps and decomps, set up from the couch.** Browse about 3,000 console games rebuilt for PC, see which ones match games you own, and let Universal build them from your own copy. Settings, saves and updates work from the controller too. A ribbon shows which console each one came from, so it never looks like a second copy of the ROM. [More](#recomps-and-decomps).
- **Every game starts in style.** Cartridges drop in, discs spin up, tapes load and handhelds switch on, with the game's own cover on them. Before that, a launch video: Universal's own, yours, or the ones from your Steam library, picked at random if you like.
- **Updates in one place.** Settings, This PC, Updates checks GitHub for new versions of Universal and everything it installed: emulators, cores, recomps, and store games. A download has to pass its checks before it replaces anything, your settings and saves stay, and a failed update puts the old version back. [Details](docs/EMULATORS.md#updates).
- **Remote play.** Universal shows up in Moonlight as its own computer, with your games beside it. It's off until you turn it on in Settings, and runs only while Universal is open. With Vibepollo and its SudoVDA display driver (choose it in Vibepollo's setup, since the default one can't be used by Universal; Windows will trust its maker's certificate), each device gets a screen of exactly its own size, so a Steam Deck plays at 1280x800 with no monitor needed. With Sunshine, your real screen changes size while you stream.
- **Music and Discord.** Pause or skip Spotify and anything else that shows up in Windows' media controls from anywhere on the main screens: press the left stick for the media panel, with volume and speaker. Universal can also show friends on Discord what you're playing.
- **A store for all of it.** See what's popular and on sale on Steam and GOG, search both at once, and open a game's page in the store you choose. Epic and the Microsoft Store open at a search. When a store's app is installed, its page opens there; otherwise you get the website. You always buy in the store itself. Free games has free-to-play games from Steam and GOG, and what Epic gives away this week. Next to that are homebrew for classic consoles, open source PC games, recomps and TV apps, picked by hand and installed with one press.
- **Stores, set up from the couch.** Settings, Stores installs Steam, GOG GALAXY, Epic, Xbox, EA, Ubisoft Connect, Battle.net, Amazon Games, itch, Rockstar and Legacy Games. Riot and Humble show up once they're on the PC. Universal downloads the store's own setup program, checks who signed it and opens it. You sign in to the store yourself, and your games show up here soon after. Games you buy, install or remove in a store later update by themselves.
- **Media in one place.** Streaming, video and music apps on this PC get their own tab, with web services and your own files.
- **A library you can shape.** Descriptions, scores, statuses, lists, notes, saved filters, statistics, and a random pick when you can't decide. Games you own but haven't installed show up too. Coming from Playnite? [Bring your library along](docs/PLAYNITE.md#moving-over).
- **Yours to change.** Ten themes, backgrounds that take on the color of the game, ten fonts, text size, games in a row, scripts around games, several ways to start one, and daily backups. In nine languages.
- **A browser and a file manager**, both built for the couch.
- **Torrent downloads from the browser.** Open a magnet link or a .torrent file in Universal's browser and it asks before downloading, with a reminder to only download what you have a legal right to. The download goes straight to this PC or through your own TorBox, Real-Debrid, Premiumize or AllDebrid account, and goes on where it stopped after a restart. Progress is in Notifications. When it's done, one press unpacks it (ZIP, 7z and RAR, several parts and passwords too) and offers its setup after showing who signed it, or shows the files. The library then looks for what was installed. Universal has no search for torrents, lists no sites and can't check what you have the right to. Direct downloads show your IP address to the people sharing, and share what you have until the download is done. No port is opened for it.
- **File transfer, if you want it.** An FTP server you can turn on in Settings, Network, to send games from a phone, a console or another computer. ROMs that land in a console's folder join the library by themselves.

Universal doesn't include or download games you need to own. Ports that need original game files say so.

## Install

Download the zip from Releases, unpack it anywhere, and run `Universal.exe`. You need 64-bit Windows 10 (2004) or 11. The [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/) is already part of Windows 11 and most copies of Windows 10.

The program isn't code-signed, so Windows may warn you the first time. Your library, settings and store installs live in `%LOCALAPPDATA%\Universal`.

## Controls

| Button | In Universal | When the pointer is showing |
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

Press **Home** again to go back. Hold it and press LB/RB to switch windows, X to turn the pointer on or off, Y for the keyboard, or B to close what's open. If Windows can't see your controller's home button, hold View and Menu together. While a game has the screen, the home button is the only one Universal listens to.

Everything works with a keyboard too. Press **?** for the list of shortcuts; **Ctrl+Alt+Home** is the home button.

## Recomps and decomps

They're in the store, under Recomps. The list comes from [RecompLauncher](https://recomplauncher.com)'s open catalog, and Universal follows the setup steps written there. If you use RecompLauncher already, one button brings in what it installed. Its files stay where they are.

- Most projects need your own copy of the original game. Universal looks for it among your ROMs and never supplies one.
- These are programs by many different people. Universal shows who made each one before installing, and you decide.
- Projects that need keys from a console, and PC versions of Switch games, aren't offered.

## Good to know

- **Games can still see your controller** while Universal is on screen. Most ignore it in the background; a few don't.
- **Programs running as administrator** ignore input from normal programs. Settings has an option to restart Universal as administrator.
- **Other programs and the home button.** Steam and the Xbox Game Bar can react to it too. Universal checks their settings when it starts and tells you what to turn off. It doesn't change Steam's settings itself. Holding the button for long can open Windows' own app switcher, so just press it.
- **Steam Controllers** are read directly, so they work here while Steam is open. If buttons register twice, turn that off in Settings, or disable Steam's desktop layout for the controller.
- **Store installs run with your permissions.** Free games, homebrew and apps were chosen by hand. Downloads are checked against the checksum GitHub publishes, when there is one, and homebrew against the exact file that was reviewed.
- **What goes online:** names of non-Steam PC games go to Steam's search to find artwork, and ROM box art comes from the libretro thumbnail server. Descriptions and scores come from Steam, GOG, Wikipedia and Wikidata, which see the names of your games. Settings can turn this off. Universal asks GitHub for a new version each time it starts, unless you turn that off. The store talks to GitHub, and shows prices and pictures from Steam, GOG and Epic. Steam and GOG see what you search for there. RetroArch and its cores come from libretro's server. The recomp list and its pictures come from RecompLauncher's site. SteamGridDB is asked only if you add your own key, and then before the others. The same goes for IGDB, which sees the name or Steam number of a game when you open its page. HowLongToBeat opens in the browser only when you press its button. A debrid account you connect is only contacted at the service itself, and at whichever server it sends a download on to. Direct torrent downloads also talk to the trackers in the link, the public peer directory (DHT) and the people sharing it. Discord status is off until you turn it on; hidden games are never shown, and it goes through the Discord app on your PC. There's no telemetry.
- **The FTP server** is off until you turn it on, and runs only while Universal is open. It answers private network addresses only, asks for a password, and starts out sharing one folder made for it. It can encrypt with explicit TLS, using its own certificate, so your FTP app will ask you to trust it the first time. Plain FTP sends the password unencrypted. Your FTP app has to use passive mode.
- **Installing a store** ends in that store's own window, and Windows usually asks for permission first. Have a mouse or keyboard nearby, since that question can't be answered with a controller.
- **Nintendo Switch.** Universal can start a Switch emulator you already have. If you have more than one, it asks which to use. It doesn't install, link to, configure or recommend one, and doesn't touch keys or firmware. [Why](docs/EMULATORS.md#nintendo-switch).

### Not tested yet

- Remote play from a separate device. On one PC, the real Moonlight app found Universal by itself, paired, and streamed Universal and a game from a virtual 1280x800 screen at 90 Hz with Vibepollo 2.18.9 and SudoVDA. An actual Steam Deck, phone or TV, a controller through Moonlight, and HDR haven't been tried.
- Physical controllers, including the Steam Controller, and pressing a real home button. Tests use virtual Xbox 360 and PS4 controllers.
- Controller setup in a running game with DuckStation, xemu and RPCS3. Their settings files have been changed and restored correctly, but nobody has played with the result. RetroArch, PCSX2, Dolphin and Cemu have been started with it.
- Controller setup together with Steam Input.
- Built-in RetroArch on every system. NES, SNES, N64, GameCube, Game Boy Advance, DS and Genesis games have been started with it.
- Multiple monitors, HDR switching, Windows 10.
- Signing in for the full Steam list, and games from Amazon, itch.io, Humble, Rockstar, Riot and Legacy Games. These were written against sample files, not real accounts.
- Discord status with the real Discord app. It has been checked against a stand-in, and needs a [Discord application ID](https://discord.com/developers/applications) for now.
- Installing the newest store items: homebrew, and the PC games added after 0.7.0. Their downloads were checked, but not installed.
- Installing a store app all the way through. The downloads' signatures were checked, but no setup program has been run.
- The FTP server with a phone or console app. It has been tested on one PC, with and without encryption.
- Getting a SteamGridDB key or an IGDB secret through the setup steps with a real account.
- Torrents from real people sharing them, and a real TorBox, Real-Debrid, Premiumize or AllDebrid account. Transfers between two copies on one PC and a test server stood in for them.
- Finding a game after a real setup program has installed it.
- The bigger pointer in place of Windows' own, and quitting store games that ignore being closed (tested with a stand-in program).
- The Xbox and PlayStation 3 steps of the system files wizard.
- Controllers joining a running game, with several real controllers.
- Setting up most recomps. The steps have been tested from start to finish with a small made-up project; the catalog has thousands.
- Updating Vibepollo or Sunshine from Universal, and updates of recomps from a real new release. Universal itself, mGBA, PCSX2 and RetroArch cores have been updated for real.
- Media controls with Spotify itself. They were tested with a small player that uses the same Windows feature.
- Translations. No native speaker has checked them.

## Build

Needs the .NET 10 SDK and Node 22 or later.

```powershell
cd ui; npm ci; npm run build; cd ..
dotnet run --project src/Universal -c Release
dotnet test tests/Universal.Tests
```

If the build complains about missing files, move the checkout to a shorter path.

- `src/Universal`: the Windows side in C#. Window manager, controller input, library scanner, launching, store, browser.
- `ui`: the interface in TypeScript and Preact, shown in WebView2.
- `ui/src/words.txt`: translations. Every phrase is one row, in nine languages separated by `|`. To add a language, add a column and its code in `ui/src/words.ts`. A phrase without a row stays in English.
- `data`: systems, emulators and known programs. `catalog.json` holds the emulators Universal can install.
- `data/store.json`: what the store offers, one item per line. Universal checks the copy on `main` once a day, so changes reach everyone without a new version. Add homebrew with `python tools/add_homebrew.py`, other items by hand, then run `python tools/check_catalog.py`.

`Universal.exe --scan-report report.json` writes what the scanner found, which helps in bug reports. Look it over before sharing: it contains file paths.

## License

GPL-3.0. See [LICENSE](LICENSE) and [THIRD_PARTY.md](THIRD_PARTY.md).
