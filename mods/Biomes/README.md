# Biomes

Many distinct landscapes for The Long Drive (BETA branch), as a terrain for new games: forest hills, dunes, mesas,
salt flats, canyon land, mountains with passes, the Extreme Peaks' alpine valleys, prairie, badlands, taiga, winter
forest, swamps, and the game's own hills, with rivers and lakes you can swim in.
Each biome is a region of about 20-45 km along the road, with its own land, ground, trees and rocks.

**Needs TLD RevaMP with its Terrain API** (add-on landscapes): Biomes is a landscape that RevaMP builds the world from.
Without it Biomes does nothing.

## Installing

Unzip the release into the game folder (the one with `TheLongDrive.exe`): it puts `BepInEx/plugins/Biomes/` there with
`Biomes.dll` (with the trees, logs, rocks and Biomes' own shaders inside) and `CREDITS.md`. Remove the folder to uninstall; Biomes
worlds then load as the game's own terrain.

## Playing it

- **Pick it:** New game, then the **Terrain** row of the new-game screen: **Biomes**. The gear next to it opens Biomes'
  settings. Pick Biomes again for each new game (it is not remembered after a restart). A Biomes save always loads as Biomes: its landscape is written in a small file beside it (`.biomes`), so copy that file along with the save.
- **With TerrainChoice installed** the Terrain row is TerrainChoice's; it lists Biomes too from TerrainChoice 0.5.1 on.
- **Side roads:** pick **Biomes (crossroads)** instead for the game's crossroads layout: side roads every way, the
  land shaped around all of them (mountains are lower there: every road gets its pass).
- **Finding the biomes:** drive the main road. Where each biome lies depends on the world's seed.
- **Settings** (Mods, Biomes, Settings; they apply at once unless said):
  - **World** (for NEW games; a save keeps the ones it was made with):
    - **Roads:** how the land and the main road go up and down in forests and plains. **Crests** (default): a short rise
      and dip every few hundred metres; **Rolling**: longer, gentler hills; **Hilly**: bigger hills, the road winding
      round some; **Flat**: the flatter roads of worlds made before December 15th 2026.
    - **Canyon roads:** **Rim** (default): the road stays up on the plateau, crossing canyons square on bridges and
      keeping its distance from a canyon running beside it; **Ramp**: it goes down into the canyons it crosses, made
      shallower and wider there; **Floor**: down to the canyon floors (older worlds).
  - **Graphics:** Preset (Low, Medium, High, Ultra, Custom).
    - **GPU trees** (on by default): near trees drawn by the graphics card in batches, much less work for the processor. Full
      models then stand to about a third of the full model distance (120 m at most); beyond, each tree is a picture
      of the side you are on, taken from eight sides as the world starts.
  - **Trees:** Density (Sparse to Very dense), Draw distance, Full model distance (the one that matters most on a slow
    processor), Fade, Far pictures, Shadows, Forest grass (the game's own grass under leafy forests).
    - With GPU trees, **Shadow distance** limits how far they cast shadows; **Picture shadows** (off by default): trees
      past 30 m cast their shadow from a flat picture, a few % faster on slow graphics cards, shadows under far trees
      slightly lighter.
    - **Far billboards:** far trees as one picture each that turns to face you.
    - **Biomes shaders:** leaves and far trees in Biomes' own shader (after a restart).
  - **Water:** Draw distance (lower it on a weak PC), **Far distance** (rivers and lakes still shown, coarser, out to
    11 km from a height; 0 turns it off), Waves.
  - **Weather:** Swamp mist.

  Graphics, Trees, Water and Weather are each player's own: a sparser forest keeps a part of the same trees, so in
  multiplayer trees stand in the same places for everyone.
- **Weather:** the game's own weather follows the biomes: sandstorms and the desert sky over the dry ones, snow over
  the snowy ones; swamps have a pale mist, thickest at dawn and at night.
- **Multiplayer:** a joiner gets the host's Biomes world before it loads, made with the host's rivers, roads and canyon
  roads whatever their own settings say; every player needs Biomes.
- **Water:** long rivers wind through the green land and the badlands and cross the road under bridges, and from a hill
  you can follow them into the distance (worlds made before keep their shorter rivers); lakes lie away from the road;
  swamps have many shallow pools. Rivers run down with the land, with small waves, ripples that drift downstream and white water
  where it is steep. In the snowy landscapes they are frozen: you can walk and drive on the ice, and there is water
  under it. Swim with the movement keys (jump: up, crouch: down); under water a breath bar
  runs down, and out of breath you drown.
- **Floating:** cars float for a while, fill and sink (a flooded engine stalls and will not start under water); light
  items float, heavy ones sink; rivers carry floating things downstream. Rings spread from whatever moves in the water. Creeks cross the road at fords you drive
  through: the water holds the car back, more the faster you take it, and the wheels throw spray.

## How it works

- `Core/`: the world as pure maths (no Unity): the biome map (`RegionMap`), each biome's landform (`Landforms`),
  the combined height, the road's height and the ground beside the road (embankments and cuttings, `World`). The
  same numbers on every machine.
- `RoadLine.cs`: the main road's exact path before the game builds it (a hidden copy of the game's road generator:
  its dots, its links, its sideways noise, its heights), so the land shapes itself around the road; distances and the
  road's height from cached grids.
- `Landscape.cs`: the TerrainApi source (ground, road layer, road blend, ground colour, the game's biome number).
- `WorldChoice.cs`: which worlds are Biomes worlds (new game, save, the host's), and the file beside each save.
- `Scenery.cs`: the game's scenery spawner with Biomes' biomes; tree, log and rock categories.
- `PackTrees.cs`, `Art.cs`: the trees, logs and rocks, from OBJ models and textures packed in `Biomes.art`, inside the DLL
  (built by `Tools/packart.py`; see `CREDITS.md`).
- `FarForest.cs`, `Impostors.cs`: trees beyond the full model distance as patches of picture cards (frame rate).
- `Core/Water.cs`: rivers, lakes and swamp pools: where water stands, its level, how the land is carved for it.
- `WaterSurfaces.cs`: the water's surface (its look: `Shaders/BiomesRiver.shader`); `WaterRings.cs`: the rings on it; `Swimming.cs`: swimming, breath, the view
  under water.
- `Bridges.cs`: pillar bridges where the road crosses a canyon or a river.
- `RoadRoute.cs`, `Core/Router.cs`: the planned main road (links routed over the land, grade-held profiles).
- `FarWater.cs`, `FarRoad.cs`, `FarSkyline.cs`: water, road and land far beyond the detailed land.
- `Settings.cs`: the settings above.
- `Probe.cs`: test probes for RevaMP's debug bridge (`call Biomes.Probe.<name>`).

## Building and testing

    dotnet build -c Release -p:GameDir=<game folder> -p:MpApi=<RevaMP's TLDRevamp.Multiplayer.dll>
    python3 -I Tools/packart.py <TreePacks folder> Biomes.art
    dotnet run --project ../../tests/BiomesCoreTest.csproj -c Release   # determinism, regions, road, bridges, roadside, water
    dotnet run -c Release --project Tools/BiomeMap -- <seed> <outdir>   # maps of a seed, off-game

`Biomes.art`, `Biomes.shaders` and the model packs are not in git. The game's own files never are.

Release zip (no release is made by it): `tools/package-biomes.sh --art <Biomes.art> --shaders <Biomes.shaders>
[--game DIR] [--mp-api TLDRevamp.Multiplayer.dll]` from the repository's root writes `dist/Biomes-<version>.zip` and
prints the hashes.
