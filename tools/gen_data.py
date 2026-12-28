"""Builds data/emulators.json and data/systems.json.

Emulator launch definitions come from Playnite (MIT, (c) Josef Nemec):
    python tools/gen_data.py <path to a Playnite checkout>
The systems table below is maintained here.
"""
import json, pathlib, sys, yaml

OUT = pathlib.Path(__file__).resolve().parent.parent / "data"
DISC = "cue chd iso bin img mdf ccd m3u"
Z = "zip 7z rar"

# id | short | name | maker | year | extensions | folder aliases | libretro database | preferred emulators | preferred RetroArch cores | colour
S = f"""
nintendo_nes|NES|Nintendo Entertainment System|Nintendo|1983|nes unf unif {Z}|nes famicom fc|Nintendo - Nintendo Entertainment System|mesen retroarch|mesen nestopia fceumm|#c8322b
nintendo_famicom_disk|FDS|Famicom Disk System|Nintendo|1986|fds {Z}|fds famicomdisk|Nintendo - Family Computer Disk System|mesen retroarch|mesen nestopia|#d8a93a
nintendo_super_nes|SNES|Super Nintendo|Nintendo|1990|sfc smc fig swc bs {Z}|snes sfc superfamicom supernintendo snesna sneshd satellaview|Nintendo - Super Nintendo Entertainment System|snes9x retroarch bsnes ares|snes9x bsnes|#7a63b8
nintendo_64|N64|Nintendo 64|Nintendo|1996|z64 n64 v64 {Z}|n64 nintendo64|Nintendo - Nintendo 64|rosaliesmupengui retroarch project64 ares|mupen64plus_next parallel_n64|#2f8f4e
nintendo_gamecube|GameCube|Nintendo GameCube|Nintendo|2001|rvz iso gcm gcz ciso wia nkit.iso m3u|gc gamecube ngc|Nintendo - GameCube|dolphin retroarch|dolphin|#6a5acd
nintendo_wii|Wii|Nintendo Wii|Nintendo|2006|rvz wbfs iso wad gcz wia ciso|wii wiiware|Nintendo - Wii|dolphin retroarch|dolphin|#38a9d6
nintendo_wiiu|Wii U|Nintendo Wii U|Nintendo|2012|wua wud wux rpx|wiiu|Nintendo - Wii U|cemu||#1c9dc4
nintendo_switch|Switch|Nintendo Switch|Nintendo|2017|nsp xci nsz xcz nro|switch|Nintendo - Nintendo Switch|eden citron ryujinx sudachi suyu yuzu||#e4322e
nintendo_gameboy|Game Boy|Nintendo Game Boy|Nintendo|1989|gb {Z}|gb gameboy|Nintendo - Game Boy|mgba retroarch sameboy|gambatte mgba sameboy|#8a9a3b
nintendo_gameboycolor|GBC|Game Boy Color|Nintendo|1998|gbc gb {Z}|gbc gameboycolor|Nintendo - Game Boy Color|mgba retroarch sameboy|gambatte mgba sameboy|#8b3fa8
nintendo_gameboyadvance|GBA|Game Boy Advance|Nintendo|2001|gba {Z}|gba gameboyadvance|Nintendo - Game Boy Advance|mgba retroarch|mgba vbam|#4b4fc4
nintendo_ds|DS|Nintendo DS|Nintendo|2004|nds {Z}|nds ds nintendods|Nintendo - Nintendo DS|melonds retroarch desmume|melondsds melonds desmume|#8d97a5
nintendo_3ds|3DS|Nintendo 3DS|Nintendo|2011|3ds cci cxi cia 3dsx zcci {Z}|3ds n3ds nintendo3ds|Nintendo - Nintendo 3DS|azahar lime3ds citra retroarch|citra|#cf2b3d
nintendo_virtualboy|Virtual Boy|Virtual Boy|Nintendo|1995|vb vboy {Z}|virtualboy vb|Nintendo - Virtual Boy|retroarch mednafen|mednafen_vb|#b3131b
nintendo_gameandwatch|Game & Watch|Game & Watch|Nintendo|1980|mgw|gameandwatch gw|Handheld Electronic Game|retroarch|gw|#b9a86a
pokemon_mini|Pokemon Mini|Pokemon Mini|Nintendo|2001|min {Z}|pokemini pokemonmini|Nintendo - Pokemon Mini|retroarch|pokemini|#e2b93b
sony_playstation|PS1|PlayStation|Sony|1994|{DISC} pbp ecm {Z}|psx ps1 playstation psone|Sony - PlayStation|duckstation retroarch epsxe|swanstation mednafen_psx_hw mednafen_psx pcsx_rearmed|#5b6f9e
sony_playstation2|PS2|PlayStation 2|Sony|2000|iso chd cso bin gz mdf nrg img m3u|ps2 playstation2|Sony - PlayStation 2|pcsx2 retroarch|pcsx2|#2747b8
sony_playstation3|PS3|PlayStation 3|Sony|2006|iso|ps3 playstation3|Sony - PlayStation 3|rpcs3||#30343d
sony_playstation4|PS4|PlayStation 4|Sony|2013||ps4 playstation4|Sony - PlayStation 4|shadps4||#1f4fbf
sony_psp|PSP|PlayStation Portable|Sony|2004|iso cso chd pbp elf|psp|Sony - PlayStation Portable|ppsspp retroarch|ppsspp|#4a5563
sony_vita|PS Vita|PlayStation Vita|Sony|2011|vpk|psvita vita|Sony - PlayStation Vita|vita3k||#3370c9
xbox|Xbox|Microsoft Xbox|Microsoft|2001|iso xiso|xbox|Microsoft - Xbox|xemu cxbx-reloaded||#5fa626
xbox360|Xbox 360|Xbox 360|Microsoft|2005|iso xex zar|xbox360 x360|Microsoft - Xbox 360|xenia xenia_edge||#86b52c
sega_mastersystem|Master System|Sega Master System|Sega|1985|sms bin {Z}|mastersystem sms|Sega - Master System - Mark III|retroarch kegafusion|genesis_plus_gx picodrive|#c2343c
sega_genesis|Genesis|Sega Genesis / Mega Drive|Sega|1988|md gen smd bin 68k {Z}|genesis megadrive md gen megadrivejp genesiswide|Sega - Mega Drive - Genesis|blastem retroarch ares kegafusion|genesis_plus_gx picodrive blastem|#22262f
sega_cd|Sega CD|Sega CD / Mega CD|Sega|1991|{DISC}|segacd megacd megacdjp scd|Sega - Mega-CD - Sega CD|retroarch ares kegafusion|genesis_plus_gx picodrive|#3b4c75
sega_32x|32X|Sega 32X|Sega|1994|32x bin {Z}|32x sega32x sega32 sega32xjp sega32xna|Sega - 32X|retroarch ares kegafusion|picodrive|#b98a25
sega_saturn|Saturn|Sega Saturn|Sega|1994|{DISC} {Z}|saturn segasaturn saturnjp|Sega - Saturn|ymir mednafen retroarch yabuse|mednafen_saturn kronos yabasanshiro|#4d586b
sega_dreamcast|Dreamcast|Sega Dreamcast|Sega|1998|gdi cdi chd cue m3u|dreamcast dc|Sega - Dreamcast|flycast redream retroarch|flycast|#e8792b
sega_gamegear|Game Gear|Sega Game Gear|Sega|1990|gg {Z}|gamegear gg|Sega - Game Gear|retroarch kegafusion|genesis_plus_gx gearsystem|#3a78b5
sega_sg1000|SG-1000|Sega SG-1000|Sega|1983|sg {Z}|sg1000 sg-1000|Sega - SG-1000|retroarch|genesis_plus_gx gearsystem|#8a4a3b
sega_model2|Model 2|Sega Model 2|Sega|1993|zip|model2|MAME|model2emulator||#2b66c9
sega_model3|Model 3|Sega Model 3|Sega|1996|zip|model3|MAME|supermodel||#7533c9
sega_naomi|Naomi|Sega Naomi / Atomiswave|Sega|1998|zip chd lst dat|naomi naomi2 naomigd atomiswave|MAME|flycast retroarch|flycast|#d75a2f
arcade|Arcade|Arcade|Various|1978|zip 7z|arcade mame mame-libretro mame2003 mame2003plus mame2010 fbneo fba finalburn cps cps1 cps2 cps3|MAME|mame fbneo retroarch|fbneo mame mame2003_plus|#d8336f
snk_neogeo_aes|Neo Geo|SNK Neo Geo|SNK|1990|zip 7z|neogeo aes mvs|SNK - Neo Geo|fbneo retroarch mame|fbneo geolith|#c49a2a
snk_neogeo_cd|Neo Geo CD|SNK Neo Geo CD|SNK|1994|cue chd ccd|neogeocd neogeocdjp|SNK - Neo Geo CD|retroarch|neocd fbneo|#a6812b
snk_neogeopocket|NGP|Neo Geo Pocket|SNK|1998|ngp {Z}|ngp|SNK - Neo Geo Pocket|retroarch mednafen|mednafen_ngp race|#5d7f8c
snk_neogeopocket_color|NGPC|Neo Geo Pocket Color|SNK|1999|ngc ngp {Z}|ngpc|SNK - Neo Geo Pocket Color|retroarch mednafen|mednafen_ngp race|#3e95a8
nec_turbografx_16|TG-16|TurboGrafx-16 / PC Engine|NEC|1987|pce {Z}|tg16 pcengine pce turbografx16 turbografx-16|NEC - PC Engine - TurboGrafx 16|retroarch mednafen ares|mednafen_pce mednafen_pce_fast|#d9682b
nec_turbografx_cd|TG-CD|TurboGrafx-CD|NEC|1988|cue chd ccd|tg-cd pcenginecd tgcd pcecd turbografxcd|NEC - PC Engine CD - TurboGrafx-CD|retroarch mednafen ares|mednafen_pce mednafen_pce_fast|#b8562a
nec_supergrafx|SuperGrafx|PC Engine SuperGrafx|NEC|1989|pce sgx {Z}|supergrafx sgfx|NEC - PC Engine SuperGrafx|retroarch mednafen|mednafen_supergrafx mednafen_pce|#8f5230
nec_pcfx|PC-FX|NEC PC-FX|NEC|1994|cue chd ccd|pcfx|NEC - PC-FX|retroarch mednafen|mednafen_pcfx|#6d7787
nec_pc98|PC-98|NEC PC-98|NEC|1982|d88 hdi fdi hdm nfd {Z}|pc98|NEC - PC-98|retroarch|np2kai|#7c8f6b
nec_pc88|PC-88|NEC PC-88|NEC|1981|d88 t88 {Z}|pc88|NEC - PC-8001 - PC-8801|retroarch|quasi88|#6b8f86
atari_2600|2600|Atari 2600|Atari|1977|a26 bin {Z}|atari2600 a2600|Atari - 2600|stella retroarch|stella|#9b5a2c
atari_5200|5200|Atari 5200|Atari|1982|a52 bin {Z}|atari5200 a5200|Atari - 5200|altirra atari800 retroarch|a5200 atari800|#4d73a8
atari_7800|7800|Atari 7800|Atari|1986|a78 bin {Z}|atari7800 a7800|Atari - 7800|retroarch|prosystem|#a83b3b
atari_8bit|Atari 8-bit|Atari 8-bit Computers|Atari|1979|atr xex xfd atx cas {Z}|atari800 atarixe atari8bit|Atari - 8-bit|altirra atari800 retroarch|atari800|#8f7a55
atari_jaguar|Jaguar|Atari Jaguar|Atari|1993|j64 jag {Z}|atarijaguar jaguar|Atari - Jaguar|bigpemu retroarch virtualjaguar|virtualjaguar|#b52424
atari_lynx|Lynx|Atari Lynx|Atari|1989|lnx {Z}|atarilynx lynx|Atari - Lynx|retroarch mednafen|handy mednafen_lynx|#d0922b
atari_st|Atari ST|Atari ST|Atari|1985|st stx msa ipf {Z}|atarist|Atari - ST|retroarch|hatari|#5b8f7c
commodore_64|C64|Commodore 64|Commodore|1982|d64 t64 crt tap prg g64 {Z}|c64|Commodore - 64|winvice retroarch|vice_x64 vice_x64sc|#7566b0
commodore_vci20|VIC-20|Commodore VIC-20|Commodore|1980|20 a0 prg crt d64 {Z}|vic20|Commodore - VIC-20|winvice retroarch|vice_xvic|#b07c5a
commodore_amiga|Amiga|Commodore Amiga|Commodore|1985|adf adz dms ipf lha hdf {Z}|amiga amiga500 amiga1200 amiga600|Commodore - Amiga|fs-uae winuae retroarch|puae|#d5543b
commodore_amiga_cd32|CD32|Amiga CD32|Commodore|1993|cue chd iso ccd|amigacd32 cd32|Commodore - CD32|fs-uae winuae retroarch|puae|#9b4a5c
bandai_wonderswan|WonderSwan|Bandai WonderSwan|Bandai|1999|ws {Z}|wonderswan|Bandai - WonderSwan|retroarch mednafen|mednafen_wswan|#55808a
bandai_wonderswan_color|WS Color|WonderSwan Color|Bandai|2000|wsc ws {Z}|wonderswancolor|Bandai - WonderSwan Color|retroarch mednafen|mednafen_wswan|#4ba391
coleco_vision|ColecoVision|ColecoVision|Coleco|1982|col rom bin {Z}|colecovision coleco|Coleco - ColecoVision|retroarch|gearcoleco bluemsx|#3d5b8a
mattel_intellivision|Intellivision|Intellivision|Mattel|1979|int bin rom {Z}|intellivision|Mattel - Intellivision|retroarch|freeintv|#a66f2e
magnavox_odyssey_2|Odyssey 2|Magnavox Odyssey 2|Magnavox|1978|bin {Z}|odyssey2 videopac|Magnavox - Odyssey2|retroarch|o2em|#8d6d3b
vectrex|Vectrex|Vectrex|GCE|1982|vec gam bin {Z}|vectrex|GCE - Vectrex|retroarch|vecx|#4b78c4
fairchild_channelf|Channel F|Fairchild Channel F|Fairchild|1976|chf bin {Z}|channelf|Fairchild - Channel F|retroarch|freechaf|#b58b41
microsoft_msx|MSX|MSX|Microsoft|1983|rom mx1 dsk cas {Z}|msx msx1|Microsoft - MSX|bluemsx retroarch|bluemsx fmsx|#366fa8
microsoft_msx2|MSX2|MSX2|Microsoft|1985|rom mx2 dsk {Z}|msx2|Microsoft - MSX2|bluemsx retroarch|bluemsx fmsx|#2f8aa8
sinclair_zxspectrum|ZX Spectrum|ZX Spectrum|Sinclair|1982|tzx tap z80 sna szx trd scl {Z}|zxspectrum spectrum|Sinclair - ZX Spectrum|fuse retroarch|fuse|#c93f5b
sinclair_zx81|ZX81|ZX81|Sinclair|1981|p tzx {Z}|zx81|Sinclair - ZX 81|retroarch|81|#5a5f6b
amstrad_cpc|Amstrad CPC|Amstrad CPC|Amstrad|1984|dsk cdt voc cpr {Z}|amstradcpc cpc|Amstrad - CPC|retroarch|cap32 crocods|#3c9c5e
sharp_x68000|X68000|Sharp X68000|Sharp|1987|dim xdf hdf 2hd m3u {Z}|x68000|Sharp - X68000|retroarch|px68k|#59606e
sharp_x1|Sharp X1|Sharp X1|Sharp|1982|2d 2hd d88 dx1 tap {Z}|x1|Sharp - X1|retroarch|x1|#8c4657
3do|3DO|3DO Interactive Multiplayer|The 3DO Company|1993|iso chd cue bin|3do|The 3DO Company - 3DO|retroarch 4do|opera 4do|#b0852d
philips_cdi|CD-i|Philips CD-i|Philips|1990|chd cue iso|cdi cdimono1 philipscdi|Philips - CD-i|retroarch|same_cdi cdi2015|#4a7cb5
watara_supervision|Supervision|Watara Supervision|Watara|1992|sv bin {Z}|supervision|Watara - Supervision|retroarch|potator|#6f8a3e
megaduck|Mega Duck|Mega Duck|Welback|1993|bin {Z}|megaduck|Mega Duck|retroarch|sameduck|#8c9b34
arduboy|Arduboy|Arduboy|Arduboy|2015|hex arduboy|arduboy|Arduboy Inc - Arduboy|retroarch|ardens arduous|#4c4c57
uzebox|Uzebox|Uzebox|Belogic|2008|uze|uzebox|Uzebox|retroarch|uzem|#5a8f4a
tic_80|TIC-80|TIC-80|Nesbox|2017|tic|tic80 tic-80|TIC-80|retroarch|tic80|#3f6fb5
wasm4|WASM-4|WASM-4|Aduros|2021|wasm|wasm4|WASM-4|retroarch|wasm4|#6fa84a
scummvm|ScummVM|ScummVM|ScummVM|2001|scummvm svm|scummvm|ScummVM|scummvm retroarch|scummvm|#3d9142
pc_dos|DOS|MS-DOS|Microsoft|1981|dosz conf zip|dos pcdos msdos|DOS|dosbox_staging dosbox_x dosbox retroarch|dosbox_pure dosbox_core|#3b3f8f
thomson_mo5|Thomson MO/TO|Thomson MO/TO|Thomson|1984|fd sap k7 m5 m7 {Z}|moto thomson to8|Thomson - MOTO|retroarch|theodore|#4a6da8
"""

EXTRA = {  # definitions Playnite does not split out the way we need
    "supermodel": dict(platforms=["sega_model3"], args='-fullscreen "{ImagePath}"', exts=["zip"]),
    "model2emulator": dict(platforms=["sega_model2"], args="{ImageNameNoExt}", exts=["zip"]),
    "rpcs3": dict(platforms=["sony_playstation3"], args='--no-gui --fullscreen "{ImagePath}"', exts=["iso", "bin", "<none>"]),
    "shadps4": dict(platforms=["sony_playstation4"], args='"{ImagePath}"', exts=["bin"]),
    "scummvm": dict(platforms=["scummvm"], args='-f --path="{ImageDir}" {ImageText}', exts=["scummvm", "svm"]),
    "dolphin": dict(args='-b -e "{ImagePath}" -C Dolphin.Display.Fullscreen=True'),
}
LAUNCH_AS = {"model2emulator": r"^(emulator_multicpu|emulator)\.exe$", "duckstation": r"^duckstation-qt.*\.exe$"}

def main(playnite):
    emus = []
    for f in sorted((pathlib.Path(playnite) / "source/Playnite/Emulation/Emulators").glob("*/emulator.yaml")):
        y = yaml.safe_load(f.read_text("utf-8-sig"))
        eid = str(y["Id"]).lower().replace(" ", "")
        x = EXTRA.get(eid, {})
        profiles = []
        for p in y["Profiles"]:
            args = x.get("args") or p.get("StartupArguments") or '"{ImagePath}"'
            args = args.replace(" {ImagePath}", ' "{ImagePath}"') if '"{ImagePath}"' not in args else args
            core = next((c.replace("/", "\\").split("\\")[-1].removesuffix("_libretro.dll") for c in p.get("ProfileFiles") or [] if "_libretro.dll" in c), None)
            if core and "-f " not in args: args = "-f " + args
            plats = list(x.get("platforms") or p.get("Platforms") or [])
            if eid == "flycast" or core == "flycast": plats.append("sega_naomi")
            if core == "scummvm": plats = ["scummvm"]
            profiles.append(dict(name=p["Name"], exe=LAUNCH_AS.get(eid, p["StartupExecutable"]), args=args, systems=plats,
                                 exts=[str(e).lower() for e in x.get("exts") or p.get("ImageExtensions") or []],
                                 files=p.get("ProfileFiles") or [], core=core))
        seen, uniq = set(), []
        for p in profiles:
            k = json.dumps([p["exe"].lower(), p["args"], p["systems"], p["files"]])
            if k not in seen: seen.add(k); uniq.append(p)
        emus.append(dict(id=eid, name=y["Name"], website=y.get("Website"), profiles=uniq))
    ids = {e["id"] for e in emus}
    systems = []
    for line in S.strip().splitlines():
        i, short, name, maker, year, exts, aliases, db, pref, cores, color = line.split("|")
        unknown = [p for p in pref.split() if p not in ids]
        if unknown: print("unknown emulator id", i, unknown)

        systems.append(dict(id=i, short=short, name=name, maker=maker, year=int(year), exts=exts.split(), folders=aliases.split(),
                            db=db, emulators=pref.split(), cores=cores.split(), color=color))
    OUT.mkdir(exist_ok=True)
    (OUT / "emulators.json").write_text(json.dumps(emus, indent=1), "utf-8")
    (OUT / "systems.json").write_text(json.dumps(systems, indent=1), "utf-8")
    print(len(emus), "emulators,", len(systems), "systems")

if __name__ == "__main__":
    main(sys.argv[1])
