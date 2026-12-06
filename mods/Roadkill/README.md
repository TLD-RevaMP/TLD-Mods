# Roadkill

Run over a rabbit and it leaves blood: a burst of blood where the car hits it, and blood splats on the car exactly
where it hit, with the same splatter the game draws inside the car after a crash.

- **Splats** land on the panel the rabbit hit (grille, bumper, hood; more of them, and higher up, the faster the car
  was). Each one sits on its part: a door or bumper with blood on it keeps the blood when it comes off.
- **Cleaning:** the sponge and the cleaning spray wash splats off, stroke by stroke, like the windscreen blood. In TLD
  RevaMP's Hardcore mode its cleaning rules apply.
- **Looks only:** the game's own windscreen blood, which kills the driver on the next crash, is never set by this mod.
- **Saved:** with [TLD RevaMP](https://github.com/TLD-RevaMP/TLD-RevaMP) (object data, API 7) splats are saved with the
  world. Without it they last until the car is loaded again.

A kill counts when a car hits the rabbit at 25 km/h or faster and it dies right away. Shots and falls leave no splats.

## Settings

`BepInEx/config/tldrevamp.roadkill.cfg`:

| Setting | Default | What it does |
| --- | --- | --- |
| `Gore.Enabled` | true | Off: no blood from roadkill (splats already on cars stay until washed) |
| `Gore.MinKmh` | 25 | The slowest hit that counts |
| `Gore.MaxSplatsPerPart` | 24 | Splats kept on one body or part; the oldest goes first |
| `Gore.SplatDarkness` | 2 | How many times the game's blood projector is drawn per splat (1 is pale in daylight) |
| `Debug.Verbose` | false | Logs every splat |

The game's own "reduced gibs" setting halves the blood.

## Building

    dotnet build mods/Roadkill/Roadkill.csproj -c Release -p:GameDir="<the game folder>"

It references RevaMP's `TLDRevamp.Multiplayer.dll` from that game folder (`-p:MpApi=<path>` for another one) and loads
without RevaMP as well.

GPL-3.0, like TLD RevaMP.
