# HD mods for UAlbion

A mod with larger pictures in place of those of the game. This folder is an example without pictures.

## Switching: F11

F11 shows the original pictures or the HD ones during the game; the options have the same switch. It works for every mod that counts as an HD mod:

- its folder name begins with `HD_`, for example `mods/HD_Sprites`, or
- its `modinfo.json` has `"IsHd": true`.

Both sets are kept in memory. How much of the graphics card's memory they may take is the setting `User.Gameplay.HdMemory` (in MB, 3072 unless you change it).

## Making one

1. Export the pictures of your own copy: `UAlbion.exe --dump --formats png` writes them to `data/exported`.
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
- `"Loader": "png32"` takes true colours as they are, `"png8"` brings them back to the palette of the game, so that everything that changes the palette works by itself.
- `"FollowPalette": true` lets true-colour pictures follow the palette too: night, poison and the like.
- What a mod doesn't have falls through to the original, so it can grow bit by bit.

The pictures of the game belong to their owners: make HD pictures from your own copy, for yourself.
