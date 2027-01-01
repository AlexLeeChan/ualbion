# HD mods for UAlbion

A mod with larger pictures in place of those of the game. This folder is an example without pictures.

## Switching: F11

F11 shows the original pictures or the HD ones during the game; the options have the same switch. It works for every mod that counts as an HD mod:

- its folder name begins with `HD_`, for example `mods/HD_Sprites`, or
- its `modinfo.json` has `"IsHd": true`, as this example folder.

Both sets are kept in memory, so that the switch is quick. The setting `User.Gameplay.HdMemory` (in MB) says how much the whole program may have for that. Unless you change it, it is a quarter of the memory of the PC, 1 to 6 GB. Of the graphics card's memory it takes at most half, and never more than 3 GB. The pictures of all maps are read beside the game as long as there is room; with 0 nothing is kept and nothing is read in advance.

## Making one

1. Export the pictures of your own copy in the form that the example below reads: `UAlbion.exe --convert Albion Unpacked`. They come into the folder of the mod `Unpacked`, whose `assets.json` shows the entries for all kinds of pictures.
2. Make them larger, for example four times as wide and high. Keep the names: the numbers in them say which picture it is.
3. Put them into a mod folder with a `modinfo.json` and an `assets.json`, which says for each kind of picture where it is and how large.
4. Add the name of the folder to the list of mods: start with `-mods "Albion HD_Sprites"`, or write it into the setting `User.Gameplay.ActiveMods` (names with commas between them).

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
- What a mod doesn't have falls through to the original, so it can grow bit by bit.

The pictures of the game belong to their owners: make HD pictures from your own copy, for yourself.
