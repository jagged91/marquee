# Emulators in Universal

## Universal's own emulators

Universal runs every console in its own copy of an emulator. Each one is downloaded the first time a game needs it and kept in Universal's data folder.
Emulators you installed yourself, or that came with something like EmuDeck, aren't used and aren't changed. That way a setting somewhere else can't break a game here.
Settings, Emulation shows them all, and can get everything your games need in one go.

- **Your saves come along.** The first time Universal runs a console, it copies saves from the emulator you used before. The originals stay where they are, and the two don't stay in step afterwards.
- **Saving, loading, fast forward and reset from the quick menu** work in RetroArch and PCSX2 (PCSX2 has no reset).
- **Some consoles need a file from you.** PlayStation, PlayStation 2, Xbox, PlayStation 3, Saturn, Sega CD and a few others start with software that's inside the console. Universal can't include it. The first time you start such a game it says which file is missing, lets you pick it or a folder to look in, checks that it's the right one, and starts the game. You can do the same beforehand in a console's settings, under System files. For PlayStation 3 it's PS3UPDAT.PUP, which Sony offers on playstation.com.
- **Consoles Universal has no emulator for** can use one you add yourself. Sega Model 2 is one of them.
- **Nintendo Switch** is the exception, see below.

Saves are in Universal's data folder, so uninstalling an emulator doesn't remove them.

## Editions

A game you have more than once is one entry in the library. Its editions can come from different stores, different consoles, or be a recomp or decomp.

- **Playing it** asks which edition when two or more are installed. The one you chose last is selected, so pressing A twice carries on as before. With only one installed, that one starts.
- **From a console's page** only that console's edition counts, together with PC versions made from it. Usually that's one, and it starts at once.
- **Shared:** favorite, status, lists, score, notes and name. **Separate:** settings, saves, artwork and play time.
- **Which are the same game** is worked out from the name, the release year, and for PC versions the recomp list. The same name more than eight years
  apart counts as another game, so DOOM from 2016 stays apart from DOOM on Super Nintendo. That also separates some late conversions.
- **To correct it,** open Options, Edition: "This is a different game" takes one out, and "Add an edition" brings one in. For a game with one edition it's under Options, More.

## Settings for consoles and games

Settings, Emulation, Consoles has them all, in three steps. The last one that says something wins:

1. **Defaults:** aspect ratio, screen and scaling filters, integer scaling, run-ahead, fast forward speed and the frame rate counter, for everything RetroArch plays.
2. **Per console:** its own version of those, and what only that console can do, such as internal resolution and widescreen on Nintendo 64, the screen layout on Nintendo DS or CPU overclock on Super Nintendo.
3. **One game:** Options, Game settings, Emulator settings. Also from the quick menu while it runs.

They work in the emulators Universal runs, RetroArch and PCSX2, from the next start. In RetroArch, **Use these now** saves, restarts and carries on
from the same moment. Anything you never touched stays as the emulator has it, and a choice you take back leaves no trace.
Consoles whose emulator has nothing to offer here show only the first step's settings.

RetroArch's own menu is switched off in the copy Universal runs, because it answers to the same buttons as the quick menu.

## Achievements

Sign in to RetroAchievements once, under Settings, Gameplay, Achievements. RetroArch and PCSX2 are signed in from the next start, in the copies Universal runs.

- **Your password isn't kept.** It goes to RetroAchievements once and comes back as a token. Universal stores the token encrypted for your Windows account. The two emulators need it in their own settings files, where it isn't encrypted. Signing out removes it from both.
- **Casual** is how it starts: saves and picking up where you left off keep working. **Hardcore** turns off loading saves, and games start from the beginning. Choosing a save to start from leaves Hardcore off for that session.
- **The message on screen** comes from Universal, which follows the emulator's log. If you turn it off, the emulator shows its own.
- **Which game is which** is decided by the emulator from the contents of the file. Until you've played a game, Universal goes by its name, so a renamed or modified ROM can be missing from the page.
- RetroAchievements doesn't tell when something was unlocked, so the page has dates only for what you unlocked through Universal.

Steam's achievements are read from Steam's files. Xbox's are read from what the Xbox app remembers, so they're as recent as the last time you opened the game's page there.

## Controllers

Right before a game starts, Universal looks at the controllers the way the emulator will see them and points each player at
the right one. The order is the one in the quick menu, under Controllers.

Works with **RetroArch, PCSX2, DuckStation, Dolphin, Cemu, xemu and RPCS3**.

- **Every player gets the same buttons.** The layout you choose, with A and B like Nintendo or like Xbox, counts for all players.
- **You can turn it off**, for everything in the quick menu or Settings, or per game.

### Joining while a game runs

| | When a controller joins |
| --- | --- |
| **GameCube in Dolphin, PCSX2, DuckStation** | It plays right away. |
| **RetroArch** | Universal seats everyone again within a few seconds. You'll see it leave and return to full screen. |
| **Wii in Dolphin, Cemu, others** | The emulator only looks for controllers when it starts. Press Home and pick **Use these now** to restart the game. |

Limits:

- Windows supports four Xbox controllers at a time.
- PlayStation 1 and 2 games get two players, because Universal doesn't set up a multitap.
- RPCS3 is only set up for Xbox-style controllers.
- Two identical Xbox controllers can't be told apart, so they may swap if both drop out together.
- Emulators for one player, and Xenia, use whatever controller they find.

## Downloads

Nothing is bundled. RetroArch and its cores come from libretro's own server, and each core has to match the checksum
published there. PCSX2 comes from its GitHub releases, the latest finished version. Each project has its own licence, and some RetroArch cores
(Snes9x, Genesis Plus GX, FBNeo) don't allow commercial use.

## Updates

Settings, This PC, Updates lists what Universal installed and checks GitHub for newer releases (libretro's server for cores). Nothing
updates until you say so. For each update, Universal:

1. downloads the same kind of file you have now, and compares it with the checksum GitHub publishes, when there is one;
2. unpacks it into a separate folder, and checks the files inside against the archive;
3. makes sure the program is there, is whole, is made for this kind of PC, and sits where the old one did;
4. stops if the old version is running;
5. moves the old files aside, puts the new ones in, and leaves alone every setting or save that was changed;
6. deletes the archive, the unpacked copy and the old files.

If a step fails, the old version goes back. If the PC goes down in the middle, that happens on the next start. A finished
version is never replaced by a test version. Save states belong to the version that made them, so save inside the game first.

Emulators you installed yourself, and Vibepollo or Sunshine's own setup, are not handled this way: the first are left alone, and
the second opens its own setup window.

## BIOS files

Universal doesn't include, download or link to BIOS files or games. When a RetroArch core needs a BIOS, Universal looks for the
file names listed in that core's info file, inside folders called `bios` near your ROMs and emulators. If the core
publishes a checksum, the file has to match. It then copies the file to its own folder.

## Nintendo Switch

Universal has no Switch backend. In 2024 Nintendo sued the makers of yuzu over getting around copy protection, and they
settled. In 2026 it had several other Switch emulators, Eden among them, taken down from GitHub.

So Universal:

- recognises Switch games and starts a Switch emulator that is already installed, with an ordinary "open this file" command
  line. With more than one installed, it asks which to use
- doesn't download, link to, recommend, update or configure one
- doesn't look for, read, copy or mention where to get console keys or firmware, and skips Switch folders when it searches for
  other systems' BIOS files
- leaves Switch emulators and key tools out of the store, and refuses to install them

Please don't open pull requests that change this. This is a cautious project policy, not legal advice.
