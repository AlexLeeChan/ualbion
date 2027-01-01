# UAlbion: Albion, playable from start to end

A new program for the 1995 RPG **Albion**, for today's Windows and without DOSBox.

**This is the most advanced and most complete public version of UAlbion** (December 2026).

- **The whole story can be played**, from the first map to the closing scene and the credits.
- **The rules are those of the original:** fights, magic, trade, training, rest, time, people with daily plans, all 176 maps.
- **No known fault stops you from playing or finishing the game.** What is still open is small and listed [below](#known-gaps).
- **Better than the original where it was broken:** its known faults are repaired, saving is safe even if the program is interrupted.
- **HD graphics:** HD mods can replace nearly every picture in the game, and **F11 switches between HD and the original during the game**, usually without any wait.
- **Comfort of today:** full screen, sizes of map and figures, quick save, walking by click, a small map in 3D.

Prerequisites:
* [.NET 9](https://docs.microsoft.com/en-us/dotnet/core/install/)
* Game data from an install of the original game ([full version](https://www.gog.com/game/albion) or [demo](https://archive.org/details/Albidemo))

## New in version 23 (1 January 2027)

- **The first visit to a map is much quicker with HD mods:** their pictures are read beside the game, from the start of the program on. A first visit to one of 24 maps took 0.1 seconds on average instead of 0.9, the longest 0.3 instead of 2.7
  (one PC, files not in the cache of Windows, two minutes of play between the maps). A game that is loaded as soon as the program answers still takes 0.5 to 0.9 seconds.
- **Joe's door:** on the Toronto the party could be locked in for good in the sickbay. Joe opens the door now, and saved games of this program in which it has happened are helped when they are loaded (some older ones only the second time).
- **People with a daily plan** no longer skip squares of it when a picture takes long, and those who arrive while a talk begins are noticed.
- **Memory:** with all our HD pictures read the program takes about 4.7 GB, before it was 2.7. The limit is a quarter of the memory of the PC, 1 to 6 GB (`User.Gameplay.HdMemory`). Without HD mods nothing is read ahead.

## About this fork

This is a fork of [csinkers/ualbion](https://github.com/csinkers/ualbion) by Cam Sinclair, built on the work of
[leloch/ualbion](https://github.com/leloch/ualbion). It contains everything of both and goes on from there.

**You need your own copy of the game.** There are no game data and no HD graphics in this repository. Of the texts of the game there are
only a Czech translation and the changed words of the corrected English edition.

What is different from leloch's version:
- **Scripts:** the event types and actions that the game data use have handlers; people join and leave, scenes with a moving camera, game over
- **Fights:** orders that stay, monsters that decide at the start of a round, breaking weapons and armour, messages, loot, all spells that can be learned
- **Towns:** prices, training, healing, inns and merchants as in the original
- **Walking:** collision in 2D and 3D, people with daily plans, doors, the full-screen map of dungeons with its symbols
- **Time and light:** the clock, nights, torches, rest, tiredness, illness
- **Sound and films:** ambient songs, sounds of places and people, and a player for the intro and the credits (Smacker)
- **Saved games:** written beside the old file before they replace it, with date and time in the list. A copy that is left behind loses only to a readable saved game that is more than a minute newer. The original can still load them
- **Languages:** **Czech** (an unofficial translation by fans, [mods/Czech](mods/Czech)), **English with about 1,270 corrected texts** ([mods/English](mods/English)),
  German and French if you have those editions. The button for the language in the options changes it at once, during the game. Translators find a tool in `src/Tools/Translation`
- **HD graphics:** larger pictures from mods for land, dungeons, people, fights, items and windows, switched by F11 (see [HD graphics](#hd-graphics))
- **Display:** full screen, sizes of the map and of the figures

Known faults of the original are repaired where they were found.

**For authors of other versions:** this branch has every commit on its own. They are sorted by topic in [CHANGES.md](CHANGES.md), with the ten that are easiest to
take first. Take what you like, single commits or all of it. The branch [`master`](https://github.com/AlexLeeChan/ualbion/commits/master) holds the same program in a few large
pieces. The licence of the program is MIT; it doesn't cover the texts in `mods/Czech/Texts` and `mods/English/Texts`.

### Known gaps

- The story was played to its end by an AI with keys and mouse, in parts and with some extra items for the last fights. Many optional side ways haven't been tried.
- Only Windows has been tested, nearly always with Vulkan. For Linux it builds, but nobody has started it there. macOS hasn't been tried at all.
- Many hours of play with all HD pictures read haven't been measured, the longest run was about an hour and a half.
- Losing the graphics device (an update of the driver, perhaps sleep) isn't handled and hasn't been tried; the program probably ends. Several screens haven't been tried either.
- The program once ended with an error while quitting. The cause is unknown.
- Texts are not justified as they are in the original.
- In Czech the word EXIT on a button and the last picture stay English, as they are pictures of the game.

### How the rules were found

By watching the original in DOSBox, from the notes in `docs/re`, and by reading a reconstruction of the original program that others have
published; the rules were programmed anew, and the program contains no code of that reconstruction. Names of routines of the original in
comments only say where a rule comes from. Much of this fork was written with the help of an AI (Claude Code).

## Screenshots
<details>
  <summary>Click to expand</summary>

  ![Example Screenshot 1](/.github/screenshots/1_FirstLevel.png?raw=true)
  ![Example Screenshot 2](/.github/screenshots/2_3DWorld.png?raw=true)
  ![Example Screenshot 3](/.github/screenshots/3_Outdoors.png?raw=true)
  ![Example Screenshot 4](/.github/screenshots/4_Inventory.png?raw=true)
  ![Example Screenshot 5](/.github/screenshots/5_MainMenu.png?raw=true)
</details>

## What works

| | |
|---|---|
| **World** | All 176 maps in 2D and 3D, collision with sliding along walls, doors, locks, chests, traps, people with daily plans, scenes, day and night, light |
| **Talking** | Topics, questions about words and things, joining and leaving of party members, unknown words |
| **Fights** | Orders, hits, criticals, breaking equipment, decisions of monsters, animated battle view, messages, experience and loot |
| **Magic** | The spells of all four schools that the party can learn, in and out of fights, scrolls, learning, shields |
| **Services** | Healers, inns, trainers, teachers of spells, repair, identifying, recharging, merchants |
| **Rest and time** | Camping and inns, rations, tiredness, illness, the clock |
| **Maps of dungeons** | Discovery while walking, notes, points to travel to, the spells for the map and the teleport |
| **Sound and films** | Music, ambient songs, sound effects with positions, intro and credits |
| **Saved games** | The format of the original: its saved games load here, and those of this version load there. Automatic and quick saving |
| **Picture** | Vulkan (default and best tested), Direct3D 11 (`-d3d`), OpenGL (`-gl`); full screen or window, sizes of map and figures, fog, small map, gamma, HD pictures as a mod |
| **Mods** | Layers of mods for pictures and texts, see `mods/`; a tool for translators; export of the game's data |

Not from the original, and there for comfort: walking by click, quick save and load, "take all" for chests and loot, keys for the answers in talks.

Ideas that aren't done: a built-in editor for the game's data (there are only beginnings of it), justified text.

Much of this list was built by Cam Sinclair and leloch; their notes on the rules of the original are in [`docs/re`](docs/re).

## HD graphics

The game supports HD mods: mods with larger pictures in place of the original ones, in true colour or with the palette of the game.

- **Nearly everything can be replaced:** tiles of the 2D maps, walls, floors, objects and skies of the 3D maps, people, monsters, battle views, portraits, items, full-screen pictures and the windows themselves.
- **F11 switches between HD and original during the game.** Both sets are kept ready in memory, so you see the same moment in the other graphics; only in the first seconds on a new map it may take up to a second. The same switch is in the options as "HD graphics".
- **The size is up to the mod:** four times as wide and high works well. The rules, the sizes on the screen and the saved games stay the same.
- **Changes of colour still work:** a mod can let its pictures follow the night, poison and other colour changes of the original.
- **A mod needn't be complete.** What it doesn't have is shown as in the original.

No HD pictures are in this repository, as they are made from the pictures of the game. How to make a mod from your own copy is described in [`mods/HD`](mods/HD/README.md).

## Getting started

### Game data

You need to have the original Albion game files. These days, Albion can be bought cheaply on [GOG](https://www.gog.com/game/albion).

If you have the GOG version of the game, extract the required game files as follows:

#### Linux:
1. Ensure `wine` and `dosbox` are installed
1. Download the [Albion installer for Windows from GOG](https://www.gog.com/game/albion)
1. Run the installer using wine (`wine setup_albion_1.38_\(28043\).exe`). Note that the installer may show some errors, but if the game can be launched in the end, it's okay.
1. Run `dosbox`
1. Run the following commands in dosbox to extract the data files. Replace `~/ualbion` with wherever you cloned the ualbion repository. Replace `~/.wine/drive_c/GOG Games/Albion/` with wherever you installed your GOG version of Albion. Note the double quotes (`"`), they are necessary if your path contains spaces.
    1. `mount C "~/ualbion"`
    1. `mount D "~/.wine/drive_c/GOG Games/Albion/"`
    1. `C:\src\Tools\GOG_EXTR.BAT`

#### Windows:
1. Download the [Albion installer from GOG](https://www.gog.com/game/albion)
1. Run installer
1. Open the Albion install directory in file explorer (e.g. `C:\GOG Games\Albion`)
1. Go into the `DOSBOX` directory and run `DOSBOX.exe`
1. Run the following commands in dosbox to extract the data files. Replace `C:\Git\ualbion` with wherever you cloned the ualbion repository. Replace `C:\GOG Games\Albion` with wherever you installed your GOG version of Albion. Note the double quotes (`"`), they are necessary if your path contains spaces.
    1. `mount C "C:\Git\ualbion"`
    1. `mount D "C:\GOG Games\Albion"`
    1. `C:\src\Tools\GOG_EXTR.BAT`

The script doesn't copy the two films. For the intro and the credits put `INTRO.SMK` and `CREDITS.SMK` from the folder `ALBION\VIDEO` of the CD image into `ALBION/CD/VIDEO`. The game works without them.

Saved games go into `ALBION/SAVES`. Use a copy of the game and not your only installation: older versions of UAlbion may read the saved games of this one wrongly.

If you're not using the GOG version or want to select your game files manually, you can either copy the files into an "ALBION" subdirectory manually or configure `data/config.json` to set the paths for the files. The files can also be manually extracted from the GOG version by mounting the `game.gog` file using CDemu (it's just a raw binary dump of the CD contents) and then copy the ALBION directory into your UAlbion folder.

### Compile and run

To compile and run the project the easiest way is to use the run script (i.e. `run.bat` on Windows and `run.sh` on Linux).
- To start with default options, use `run` without parameters
- To show available options: `run -h` or `run --help`
- To run with Vulkan: `run -vk`
- To run with OpenGL: `run -gl`
- To run with Direct3D: `run -d3d`
- To extract all game resources into modern formats under the mods/Unpacked dir: `run -b Albion Unpacked`
- To repack the (possibly modified) assets in mods/Unpacked back into the original binary formats: `run -b Unpacked Repacked` (outputs to mods/Repacked)

For developers, any C# IDE should work (e.g. VS Code, Visual Studio, Rider etc). The available solutions are:
- `src/ualbion.sln`: The main solution, with dependencies from NuGet. `UAlbion.Base.Tests` needs the original assets.
- `src/ualbion.ci.sln`: The same without the tests that can't run without the original assets, also used for continuous integration. Its other tests skip whatever needs them: `dotnet test src/ualbion.ci.sln`

## Attributions
UAlbion is by Cam Sinclair and its contributors. Most of the groundwork of this fork for combat, magic and 3D is by [leloch](https://github.com/leloch/ualbion).
The licence is MIT, see [LICENSE](LICENSE). It doesn't cover the texts in `mods/Czech/Texts` and `mods/English/Texts`, which are derived from those of the game.
Albion is a game by Blue Byte, its rights belong to their owners. This project has no connection to them.

Many thanks to Florian Ziesche and the other contributers to the [freealbion wiki](https://github.com/freealbion/freealbion/wiki) for their efforts in discovering and documenting the Albion file formats.

Thanks to IllidanS4 for the ILBM loading code in [AlbLib](https://github.com/IllidanS4/AlbLib) (MIT License) which my InterlacedBitmap implementation was based on.

Thanks also to the authors of and contributers to the dependencies of this project:
- [Veldrid](https://github.com/mellinoe/veldrid) graphics API abstraction by Eric Mellino et al
- [ImGui](https://github.com/ocornut/imgui/) immediate mode graphics library by Omar Cornut et al
- [OpenAL](https://www.openal.org/) audio abstraction API from Loki Entertainment / Creative Technology
- [OpenAL Soft](https://openal-soft.org/), the implementation that comes with the packages, by Chris Robinson et al
- [OpenAL-CS](https://github.com/flibitijibibo/OpenAL-CS) C# wrapper for OpenAL (using the NuGet package of the [OpenRA](https://github.com/OpenRA/OpenAL-CS) fork)
- [AdlMidi](https://github.com/Wohlstand/libADLMIDI) OPL-3 synthesiser library by Vitaly Novichkov, Joel Yliluoma et al
- [Superpower](https://github.com/datalust/superpower) C# parsing library by Nicholas Blumhardt et al

