# HD mods for UAlbion

A mod with larger pictures in place of those of the game, and if you like with HD films. This folder is an example without any.

## Switching: F11

F11 shows the original pictures or the HD ones during the game; the options have the same switch. It works for every mod that counts as an HD mod:

- its folder name begins with `HD_`, for example `mods/HD_Sprites`, or
- its `modinfo.json` has `"IsHd": true`, as this example folder.

Both sets are kept in memory, so that the switch is quick. The setting `User.Gameplay.HdMemory` (in MB) says how much the whole program may have for that. Unless you change it, it is a quarter of the memory of the PC, 1 to 6 GB. Of the graphics card's memory it takes at most half, and never more than 3 GB. The pictures of all maps are read beside the game as long as there is room; with 0 nothing is kept and nothing is read in advance.

## Making one

1. Export the pictures of your own copy in the form that the example below reads: `UAlbion.exe --convert Albion Unpacked`. They come into the folder of the mod `Unpacked`, whose `assets.json` shows the entries for all kinds of pictures.
2. Make them larger, for example four times as wide and high. Keep the names: the numbers in them say which picture it is.
3. Put them into a mod folder with an `assets.json`, which says for each kind of picture where it is and how large, and with this `modinfo.json`: `{ "Name": "HD_Sprites", "Version": "0.1.0", "IsHd": true, "Dependencies": [ "Albion" ], "InheritTypeConfigFrom": "Base", "AssetConfig": "assets.json" }`
4. Add the name of the folder to the list of mods: start with `-mods "Albion English Czech HD_Sprites"`, or add the line `"User.Gameplay.ActiveMods": "Albion,English,Czech,HD_Sprites",` behind the first bracket of `settings.json`. The program writes that file when it ends, into `%LOCALAPPDATA%\ualbion` (Linux: `~/.config/ualbion`).

An `assets.json` for the large figures of the 2D maps, four times as large:

```json
{
  "npclarge.1-*": {
    "Files": { "Assets/NpcGraphicsLarge": {} },
    "Loader": "png8",
    "Container": "dir",
    "Pattern": "{id}_{frame}_p{pal}_{name}.png",
    "LogicalScale": 4
  }
}
```

- `LogicalScale` is how many pixels of the new picture stand for one of the original. It keeps the sizes on the screen and all layouts as they are.
- `"Loader": "png8"` brings the colours back to the palette of the game, so that night, poison and other changes of colour work by themselves.
- `"Loader": "png32"` takes true colours as they are. Such pictures only follow those changes with `"FollowPalette": true`.
- With `FollowPalette` a picture also fits 3D maps with another palette than it was painted with: it takes the colours of the original there and keeps its own light and dark. `User.Gameplay.HdMapColours` switches that off.
- What a mod doesn't have falls through to the original, so it can grow bit by bit.

## Films

An HD mod can bring pictures for the animations of the story (1 to 19), the intro (101) and the credits (102), one file `.hdv` for each:

```json
{
  "vid.101": { "Files": { "Assets/101_INTRO.hdv": {} } }
}
```

- Such a file holds one JPEG for every picture of the original, all a whole number of times as wide and high. It has no sound and no times: the original goes on running and gives those, and also says which points are empty.
- It carries the SHA-256 of the original it was made from (the whole `.SMK`, or the entry of the animation in `FLICS0.XLD`). With another edition of the game the original is shown.
- Several files for one film are possible, one for each edition.
- If a file is missing or damaged the original is shown, and the log says why.
- The format is described at the top of `src/Formats/Assets/HdVideo/HdVideoFile.cs`. There is no tool here that writes it.

The pictures and films of the game belong to their owners: make HD ones from your own copy, for yourself.
