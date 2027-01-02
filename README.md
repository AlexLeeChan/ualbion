# UAlbion

A new program for the 1995 RPG **Albion**, for today's Windows and without DOSBox.

As of January 2027, this is the most advanced public version of UAlbion.

**You need your own copy of the game** ([GOG](https://www.gog.com/game/albion)). There are no game data, no HD pictures and no HD films in this repository.
Of the texts of the game there are only a Czech translation and the changed words of the corrected English edition.

This is a fork of [csinkers/ualbion](https://github.com/csinkers/ualbion) by Cam Sinclair, built on the work of
[leloch/ualbion](https://github.com/leloch/ualbion). It contains everything of both and goes on from there. What is different is listed in [CHANGES.md](CHANGES.md).

## What works

The main story has been played from start to finish.

The rules are those of the original:

| | |
|---|---|
| **World** | 2D and 3D maps, collision, doors, locks, chests, traps, people with daily plans, day and night, light |
| **Talking** | Topics, questions about words and things, people who join and leave the party |
| **Scenes** | The scripts of the game with their animations and the moving camera, the intro and the credits |
| **Fights** | Orders, decisions of the monsters, critical hits, weapons and armour that break, the animated battle view, experience and loot |
| **Magic** | All spells that the party can learn, in and out of fights, and scrolls |
| **Towns** | Healers, inns, trainers, teachers of spells, merchants, repair, identifying and recharging |
| **Rest and time** | Camping, rations, tiredness, illness, the clock |
| **Maps of dungeons** | Drawn while the party walks, with notes and the spells that belong to them |
| **Sound** | Music, ambient songs, sound effects that come from their place |
| **Saved games** | The format of the original: its saved games load here, and those of this program load there |

Different from the original:

- **Faults:** many known faults of the original are repaired, see [CHANGES.md](CHANGES.md).
- **Saving:** a saved game is written beside the old one before it replaces it. The list shows date and time. There is an automatic saved game, and one for quick saving (Ctrl+F5, Ctrl+F9).
- **Display:** full screen or a window of any size (Alt+Enter), sizes of the 2D maps and of the figures, gamma, and as options a small map, smooth textures and mist in 3D.
- **Controls:** walking by click on 2D maps, "take all" for chests and loot, number keys for the answers in talks, faster turning in 3D.
- **Languages:** English with about 1,270 corrected texts ([mods/English](mods/English)), Czech (an unofficial translation by fans, [mods/Czech](mods/Czech)), and German and French
  if you have those editions. A button in the options changes the language at once. Translators find a tool in `src/Tools/Translation`.

## HD pictures and films

Mods can replace the pictures of the game with larger ones, in true colour or with the palette of the game.

- **Pictures:** tiles of the 2D maps, walls, floors, objects and skies of the 3D maps, people, monsters, battle views, portraits, items, full-screen pictures and the windows themselves.
- **Films:** an HD mod may carry films as well: the intro, the credits and the animations of the story. The original film goes on running below and keeps its time, sound and colours.
- **F11 switches between HD and the original at any time**, also during a film. The same switch is in the options.
- **The size is up to the mod.** The rules, the sizes on the screen and the saved games stay the same. A mod needn't be complete: what it doesn't have is shown as in the original.

No HD pictures or films are included or offered here, as they are made from those of the game. How to make a mod with pictures from your own copy is described in [mods/HD](mods/HD/README.md), and so is the form of the files for films; there is no tool for those here.

## Known gaps

- Many optional side quests haven't been tried.
- Tested on Windows only, nearly always with Vulkan. The program also compiles for Linux, but has not been started there. macOS has not been tried.
- The loss of the graphics device (e.g. an update of the driver) isn't handled; the program probably ends. Using more than one monitor hasn't been tried.
- The program once ended with an error while quitting. The cause is unknown.
- With HD mods the program uses up to a quarter of the memory of the PC, from 1 to 6 GB (`User.Gameplay.HdMemory`). Many hours of play with all of it in use haven't been measured.
- Texts are not justified as they are in the original.
- In Czech the word EXIT on a button and the last picture stay English, as they are pictures of the game.

## Screenshots
<details>
  <summary>Click to expand</summary>

  ![Example Screenshot 1](/.github/screenshots/1_FirstLevel.png?raw=true)
  ![Example Screenshot 2](/.github/screenshots/2_3DWorld.png?raw=true)
  ![Example Screenshot 3](/.github/screenshots/3_Outdoors.png?raw=true)
  ![Example Screenshot 4](/.github/screenshots/4_Inventory.png?raw=true)
  ![Example Screenshot 5](/.github/screenshots/5_MainMenu.png?raw=true)
</details>

## Getting started

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) and the files of the original game.

### Game data

If you have the GOG version of the game, extract the required files as follows:

#### Windows:
1. Download the [Albion installer from GOG](https://www.gog.com/game/albion)
1. Run installer
1. Open the Albion install directory in file explorer (e.g. `C:\GOG Games\Albion`)
1. Go into the `DOSBOX` directory and run `DOSBOX.exe`
1. Run the following commands in dosbox to extract the data files. Replace `C:\Git\ualbion` with wherever you cloned the ualbion repository. Replace `C:\GOG Games\Albion` with wherever you installed your GOG version of Albion. Note the double quotes (`"`), they are necessary if your path contains spaces.
    1. `mount C "C:\Git\ualbion"`
    1. `mount D "C:\GOG Games\Albion"`
    1. `C:\src\Tools\GOG_EXTR.BAT`

#### Linux:
1. Ensure `wine` and `dosbox` are installed
1. Download the [Albion installer for Windows from GOG](https://www.gog.com/game/albion)
1. Run the installer using wine (`wine setup_albion_1.38_\(28043\).exe`). Note that the installer may show some errors, but if the game can be launched in the end, it's okay.
1. Run `dosbox`
1. Run the following commands in dosbox to extract the data files. Replace `~/ualbion` with wherever you cloned the ualbion repository. Replace `~/.wine/drive_c/GOG Games/Albion/` with wherever you installed your GOG version of Albion. Note the double quotes (`"`), they are necessary if your path contains spaces.
    1. `mount C "~/ualbion"`
    1. `mount D "~/.wine/drive_c/GOG Games/Albion/"`
    1. `C:\src\Tools\GOG_EXTR.BAT`

The script doesn't copy the two films. For the intro and the credits put `INTRO.SMK` and `CREDITS.SMK` from the folder `ALBION\VIDEO` of the CD image into `ALBION/CD/VIDEO`. The game works without them.

You can also copy the files into the folder `ALBION` by hand, or into another folder beside it: give its name with the line `"User.Path.ALBION": "...",` in `settings.json` (see [mods/HD](mods/HD/README.md)). The file `game.gog` of the GOG version is an image of the CD; whatever opens it (e.g. CDemu) shows the files in its directory `ALBION`.

Saved games go into `ALBION/SAVES`. Use a copy of the game and not your only installation: other versions of UAlbion may read the saved games of this one wrongly.

### Compile and run

The easiest way is the run script, `run.bat` on Windows and `run.sh` on Linux.
- To start with default options, use `run` without parameters
- To show available options: `run -h` or `run --help`
- To run with Vulkan (the default): `run -vk`
- To run with OpenGL: `run -gl`
- To run with Direct3D 11: `run -d3d`
- To extract all game resources into modern formats under the mods/Unpacked dir: `run -b Albion Unpacked`
- To repack the (possibly modified) assets in mods/Unpacked back into the original binary formats: `run -b Unpacked Repacked` (outputs to mods/Repacked)

For developers, any C# IDE should work (e.g. VS Code, Visual Studio, Rider etc). The available solutions are:
- `src/ualbion.sln`: The main solution, with dependencies from NuGet. `UAlbion.Base.Tests` needs the original assets.
- `src/ualbion.ci.sln`: The same without the tests that can't run without the original assets, also used for continuous integration. Its other tests skip whatever needs them: `dotnet test src/ualbion.ci.sln`

## For authors of other versions

Take what you like, single commits or all of it. This branch holds the program in a few large pieces. The branch [`all-commits`](https://github.com/AlexLeeChan/ualbion/commits/all-commits) has every
commit on its own; [CHANGES.md](CHANGES.md) sorts them by topic and names ten that are easy to take first.

## How the rules were found

By watching the original in DOSBox, from the notes in [`docs/re`](docs/re), and by reading a reconstruction of the original program that others have
published; the rules were programmed anew, and the program contains no code of that reconstruction. Names of routines of the original in
comments only say where a rule comes from. Much of this fork was written with the help of an AI (Claude Code).

## Attributions
UAlbion is by Cam Sinclair and its contributors. Most of the groundwork of this fork for combat, magic and 3D, and the notes in [`docs/re`](docs/re), are by [leloch](https://github.com/leloch/ualbion).
The licence is MIT, see [LICENSE](LICENSE). It doesn't cover the texts in `mods/Czech/Texts` and `mods/English/Texts`, which are derived from those of the game.
Albion is a game by Blue Byte, its rights belong to their owners. This project has no connection to them.

Many thanks to Florian Ziesche and the other contributers to the [freealbion wiki](https://github.com/freealbion/freealbion/wiki) for their efforts in discovering and documenting the Albion file formats.

Thanks to IllidanS4 for the ILBM loading code in [AlbLib](https://github.com/IllidanS4/AlbLib) (MIT License) which Cam Sinclair's InterlacedBitmap implementation was based on.

Thanks also to the authors of and contributers to the dependencies of this project:
- [Veldrid](https://github.com/mellinoe/veldrid) graphics API abstraction by Eric Mellino et al
- [ImGui](https://github.com/ocornut/imgui/) immediate mode graphics library by Omar Cornut et al
- [OpenAL](https://www.openal.org/) audio abstraction API from Loki Entertainment / Creative Technology
- [OpenAL Soft](https://openal-soft.org/), the implementation that comes with the packages, by Chris Robinson et al
- [Silk.NET](https://github.com/dotnet/Silk.NET) C# bindings for OpenAL
- [AdlMidi](https://github.com/Wohlstand/libADLMIDI) OPL-3 synthesiser library by Vitaly Novichkov, Joel Yliluoma et al
- [ImageSharp](https://github.com/SixLabors/ImageSharp) image library by Six Labors
- [Superpower](https://github.com/datalust/superpower) C# parsing library by Nicholas Blumhardt et al
