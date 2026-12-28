# Emulators in Marquee

## Three levels of support

| | Starts games | Sets it up | Game menu: save, load, fast forward, reset |
| --- | --- | --- | --- |
| **Run by Marquee:** RetroArch, PCSX2, when installed from Marquee's store | Yes | Yes | Yes (PCSX2 has no reset) |
| **Other emulators**, from the store or already on the PC | Yes | No | No |
| **Nintendo Switch emulators** already on the PC | Yes | No | No |

An emulator you installed yourself is never reconfigured. Marquee only passes it a game to open.

Emulators run by Marquee keep saves in Marquee's data folder, under `saves` and `states`, so uninstalling the emulator
doesn't remove them. They don't share saves with other copies of the same emulator.

## Downloads

Nothing is bundled. RetroArch and its cores come from libretro's own server, and each core has to match the checksum
published there. PCSX2 comes from its GitHub releases. Each project has its own licence, and some RetroArch cores
(Snes9x, Genesis Plus GX, FBNeo) don't allow commercial use.

## BIOS files

Marquee doesn't include, download or link to BIOS files or games. When a RetroArch core needs a BIOS, Marquee looks for the
file names listed in that core's info file, inside folders called `bios` near your ROMs and emulators. If the core
publishes a checksum, the file has to match. It then copies the file to its own folder.

## Nintendo Switch

Marquee has no Switch backend. In 2024 Nintendo sued the makers of yuzu over getting around copy protection, and they
settled. In 2026 it had several other Switch emulators, Eden among them, taken down from GitHub.

So Marquee:

- starts a Switch emulator that is already installed, with an ordinary "open this file" command line
- doesn't download, link to, recommend, update or configure one
- doesn't look for, read, copy or mention where to get console keys or firmware, and skips Switch folders when it searches for
  other systems' BIOS files
- leaves Switch emulators and key tools out of store search, and refuses to install them

Please don't open pull requests that change this. This is a cautious project policy, not legal advice.
