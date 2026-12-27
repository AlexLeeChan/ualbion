# UAlbion: Albion, playable from start to end

A new program for the 1995 RPG **Albion**, for today's Windows and without DOSBox.

**This is the most advanced and most complete public version of UAlbion** (December 2026).

- **The whole story can be played**, from the first map to the closing scene and the credits.
- **The rules are those of the original:** fights, magic, trade, training, rest, time, people with daily plans, all 176 maps.
- **No known fault stops you from playing or finishing the game.** What is still open is small and listed [below](#known-gaps).
- **Better than the original where it was broken:** its known faults are repaired, saving is safe even if the program is interrupted.
- **Comfort of today:** full screen, sizes of map and figures, quick save, walking by click, a small map in 3D, support for HD graphics.

Prerequisites:
* [.NET 9](https://docs.microsoft.com/en-us/dotnet/core/install/)
* Game data from an install of the original game ([full version](https://www.gog.com/game/albion) or [demo](https://archive.org/details/Albidemo))

## About this fork

This is a fork of [csinkers/ualbion](https://github.com/csinkers/ualbion) by Cam Sinclair, built on the work of
[leloch/ualbion](https://github.com/leloch/ualbion). It contains everything of both and goes on from there.

**You need your own copy of the game.** There are no game data, no HD graphics and no translations of the game in this repository.

What is different from leloch's version:
- **Scripts:** the event types and actions that the game data use have handlers; people join and leave, scenes with a moving camera, game over
- **Fights:** orders that stay, monsters that decide at the start of a round, breaking weapons and armour, messages, loot, all spells that can be learned
- **Towns:** prices, training, healing, inns and merchants as in the original
- **Walking:** collision in 2D and 3D, people with daily plans, doors, the full-screen map of dungeons with its symbols
- **Time and light:** the clock, nights, torches, rest, tiredness, illness
- **Sound and films:** ambient songs, sounds of places and people, and a player for the intro and the credits (Smacker)
- **Saved games:** written beside the old file before they replace it, with date and time in the list. The original can still load them
- **Languages:** English, German and French if you have those editions, Czech letters, and a tool for translators (`src/Tools/Translation`)
- **Display:** full screen, sizes of the map and of the figures, larger replacement pictures in mods (F11 switches them if there are any)

Known faults of the original are repaired where they were found.

### Known gaps

- The story was played to its end by an AI with keys and mouse, in parts and with some extra items for the last fights. Many optional side ways haven't been tried.
- Being repaired right now: after the last lockpick is used up its picture stays on the pointer, and a broken item looks whole while it is on the pointer. Nothing is lost by either.
- Only Windows has been tested, nearly always with Vulkan. Nobody has tried this version on Linux or macOS.
- Losing the graphics device (an update of the driver, perhaps sleep) isn't handled and hasn't been tried; the program probably ends. Several screens haven't been tried either.
- The program once ended with an error while quitting. The cause is unknown.
- Texts are not justified as they are in the original.
- `mods/Czech` and `mods/English` are only frames for a translation and for corrections. They don't contain any texts and are switched off.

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

## Current Status

Implemented (most mechanics reverse-engineered from MAIN.EXE for 1:1 behaviour — see
docs/re/RE_COMBAT.md / docs/re/RE_NOTES.md for the decoded formulas):
- Rendering of 2D and 3D environments (Veldrid: D3D11 / Vulkan / OpenGL)
- Player movement and collision in 2D and 3D (sub-tile margins, wall sliding)
- Environment interaction: examine / manipulate / take / talk, chests, doors, locks
- GUI system for menus, dialogs, inventory etc
- Inventory management, merchants, item use, charges, broken/cursed gear
- Conversations (topics, word/item queries, party joins/leaves)
- Combat: the original's strike pipeline (to-hit, instant-kill crits, equipment wear),
  byte-exact damage math, monster AI, animated battle view, post-combat loot
- Magic: all four playable spell schools with RE'd magnitudes/durations, out-of-combat
  casting, spell learning, active-spell shields
- NPC services: healers, taverns, trainers, spell teachers, repair/identify/recharge
- Resting/camping with the original's gating, rations and fatigue/exhaustion systems
- The 3D automap (facing-cone discovery, connection-mask wall glyphs, floor minis,
  goto-point markers) and the Map View / Teleporter spells
- Sound effects (RE'd combat SFX tables) and music; day/night cycle
- Loading/saving original-format saved games (byte-exact round trip)
- Video playback, NPC movement/schedules, map event scripting
- Exporting assets; mod layer system (e.g. an HD asset override mod)

What doesn't work or hasn't been tried is listed under "Known gaps" above.

Planned improvements / changes from the original gameplay:
- Add hotkeys to streamline the interface, reduce the amount of right clicking required etc (largely done: quicksave/quickload, window scaling, conversation number keys + Escape)
- Add some pathfinding logic to make mouse-based movement easier (done: A* click-to-walk on 2D maps)
- Add a take-all button when looting chests / fallen foes (done)
- Graphical improvements in 3D environments (done, opt-in via the Extras menu: texture filtering, distance fog, minimap, gamma, interactable highlighting, bump mapping)
- Fix bugs in original game
- Modding support (asset override layers work; see `mods/`)
- A built-in editor for modifying and adding assets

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
The licence is MIT, see [LICENSE](LICENSE). Albion is a game by Blue Byte, its rights belong to their owners. This project has no connection to them.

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

