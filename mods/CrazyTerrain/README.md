# Crazy Terrain

By Register.

Far more dramatic terrain for new worlds: taller hills and deeper valleys, ridged mountain ranges, stepped mesas with
cliff walls, canyons with steep walls, and rougher ground. Buildings, trees and rocks stand on the new ground; roads
climb the hills and mountains and cut through the mesas and over the canyons.

Its settings are on its **Settings** card in TLD Revamp's mods list (Mods on the main menu), and the intensity is also
a row on the game's new-game screen, under the map row:

| Setting | Choices (default) | |
| --- | --- | --- |
| **Crazy terrain** | Off, 25% … 300% (100%) | the overall intensity: Off is the game's own terrain |
| **Canyons** | Off, Few, Some, Many (Some) | canyons with flat floors and steep walls |
| **Cliffs** | Off, Few, Some, Many (Some) | stepped mesas: flat tops, cliff walls |
| **Height** | x1 … x10 (x1.5) | how many times the game's own height differences |
| **Hill width** | x0.25 … x3 (x1) | the game's hills: below x1 narrower and steeper, above x1 broader |
| **Mountains** | Off, Few, Some, Many (Some) | ridged mountain ranges, up to about 350 m |
| **Roughness** | Off, Low, Medium, High, Extreme (Low) | ridges and bumps on top of everything |

Crazy terrain is the master: at 100% the others are as picked, at 50% halfway between the game's terrain and them,
at 200% twice as far from the game's. Few, Some and Many say how much of the world a landform covers. The settings
are for new worlds and stay picked for the next one. Without TLD Revamp they are in the config file (below) and the
new-game row.

## Each world keeps its terrain

The terrain is made when a world starts, and the cars, items and buildings in a save sit on that ground, so a world
keeps the terrain it was started with: loading a save brings it back, whatever the settings say now. A save of a
world started without the mod (or with Crazy terrain off) loads with the game's terrain.

The game's saves are not changed. Beside each save of a crazy world, `<save>.crazyterrain` (in
`Documents/TheLongDrive/Saves/`) holds the shape it was made with (`intensity height roughness width mountains cliffs
canyons`); it is written with every save, single player or the host's, and moves along with the autosaves. Deleting it
gives that save the game's terrain back (its cars and items may then be in the air or in the ground).

## Multiplayer

With TLD Revamp, the mod registers with RevaMP's mod check, so every player in a session needs it, and a joiner gets
the host's terrain: the host's shape rides in RevaMP's Welcome, before the joiner's world loads. With the game's own
multiplayer nothing carries it: a joiner only gets the host's terrain for a world it has in its own list.

## How it works

The game's ground on its built-in maps is a sum of noise layers (`terrainGenSettings.terrainNoises`), each with a
wavelength and a height in metres, under a mask (where the game puts hills at all) and a sideways warp. Before the
world generates (`terrainGenSettings.FStart`), the mod:

- multiplies every one of the game's layers' heights by the height scale and their wavelengths (and warp) by the
  hill width;
- adds one entry per landform (mountains, cliffs, canyons, roughness), each under a mask of its own so it covers part
  of the world. A prefix on the game's `Noises.Noise` computes these entries: ridged noise for the mountains, a
  terrace function for the mesas, a band along a noise contour for the canyons;
- multiplies the snow line by the height scale, so snow lies where the game has it.

The game's masks stay as they are, so the world keeps its layout of flat and hilly country, and its biomes. The
detailed terrain, the distant terrain, buildings, scenery and RevaMP's worker-thread terrain all read the same
settings, so they agree. The game's layers are put back as the map has them before the game seeds them, so its
biome layers get exactly the game's seeds.

**Roads.** A road point takes the ground's height. For roads (the game's `UpdDotChunk` and `PointOnRoad`, and
RevaMP's worker copy of `PointOnRoad`) the cliffs, canyons and bumps count as nothing and the mountains as broad
humps, and the game pulls the ground beside a road to the road as it always does. So roads climb the hills and
mountains, cut through mesas between rock walls and cross canyons on causeways, instead of running up cliff faces.

## Settings

`BepInEx/config/tldrevamp.crazyterrain.cfg`, the same as the card and the row (for new worlds only):

| Setting | Default | Choices |
| --- | --- | --- |
| `NewGame.CrazyTerrain` | 100% | Off, 25%, 50%, 100%, 150%, 200%, 300% |
| `Shape.Canyons` | Some | Off, Few, Some, Many |
| `Shape.Cliffs` | Some | Off, Few, Some, Many |
| `Shape.Height` | x1.5 | x1, x1.5, x2, x3, x4, x6, x8, x10 |
| `Shape.HillWidth` | x1 | x0.25, x0.4, x0.55, x0.7, x0.85, x1, x1.25, x1.5, x2, x3 |
| `Shape.Mountains` | Some | Off, Few, Some, Many |
| `Shape.Roughness` | Low | Off, Low, Medium, High, Extreme |

## Limits

- Only the game's own ground: image maps, the 2023 terrain (TerrainChoice's or RevaMP's) and landscapes from other mods
  (Biomes) make their own. With one of those picked on the **Terrain** row, the **Crazy terrain** row is greyed out and
  says so, and the world is not a crazy one.
- Roads follow the game's road layout: they climb hills and mountains straight on, with no switchbacks.
- The distant terrain is coarse (a vertex every 130 m or more): narrow canyons and cliffs show up as you get closer,
  and a building beside a road far away can look like it floats or sinks until the detailed ground around you
  reaches it. A building stands at the road's height; only the detailed ground is flattened under it.

## Building and testing

```sh
dotnet build mods/CrazyTerrain/CrazyTerrain.csproj -c Release     # -> bin/Release/netstandard2.1/CrazyTerrain.dll
```

Put the DLL in `BepInEx/plugins/CrazyTerrain/`. On a test copy of the game, `TheLongDrive.exe -ctdiag new -ctseed 12345
[-ctshape "100% x1.5 Low x1 Some Some Some"]` starts a new world with that shape (intensity, height, roughness, hill
width, mountains, cliffs, canyons), writes its terrain layers, height statistics against the game's own ground, each
landform's coverage and the roadside buildings' height against the raw ground to `BepInEx/CrazyTerrain-diag.txt`,
takes screenshots (`BepInEx/CrazyTerrain-*.png`: the ground, a roadside building, each landform, from above),
autosaves and quits; `-ctdiag off` does the same with Crazy terrain picked Off on the new-game row, `-ctdiag load`
continues the last save.

Licence: GPL-3.0 (this repository's `LICENSE`).
