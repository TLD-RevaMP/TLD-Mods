# Roadkill

Run something over and it leaves blood: a burst of blood where the car hits it, blood splats on the car exactly where
it hit (the same splatter the game draws inside the car after a crash), blood on the body, and a stain on the road.
Rabbits, the mansion's workers and players all count.

- **Splats** land on the panel that was hit (grille, bumper, hood; more of them, and higher up, the faster the car
  was; a person leaves more than a rabbit). Each one sits on its part: a door or bumper with blood on it keeps the blood
  when it comes off. Tyres stay clean.
- **The body** gets blood where the car hit it, and darkens toward blood red (a player's corpse keeps its clothes'
  colours and gets the blood marks only).
- **The road** gets a stain under the hit, and after a hard hit a smear where the body comes to rest. Stains stay for
  good; only the ones near you are drawn.
- **Cleaning:** the sponge and the cleaning spray wash splats off the car, stroke by stroke, like the windscreen blood.
  In TLD RevaMP's Hardcore mode its cleaning rules apply: blood on a part that isn't bodywork (a headlight) stays until
  the part is swapped.
- **Looks only:** the game's own windscreen blood, which kills the driver on the next crash, is never set by this mod.
- **Saved:** with [TLD RevaMP](https://github.com/TLD-RevaMP/TLD-RevaMP) (object data, API 7) splats and body blood are
  saved with the world. Road stains are saved next to the save (`<save>.roadkill`), with or without RevaMP.
- **Multiplayer** (TLD RevaMP): tried with two players on two Steam accounts. Every player needs the mod. The burst,
  the splats on the car, the road stain, washing (a wash on the other player's copy cleans the car for both), the
  joiner's own hits reaching the host, and a player being run over all work, and a player who joins later gets the
  stains. Two gaps: the blood on the *body* that was hit (seen with a rabbit; a worker and a run-over player's corpse the same) shows only
  on the machine that ran the car over it, because these bodies are not shared items that a mod can attach data to;
  the burst, the splats and the stain of that hit still reach everyone.

## Needs

The Long Drive's beta branch with BepInEx 5, and [TLD RevaMP](https://github.com/TLD-RevaMP/TLD-RevaMP) 0.69.5 or
newer. Splats and body blood are kept with the world through RevaMP (Mod API 7, in 0.69.5). RevaMP's fix for cars that
stop dead on a fleeing rabbit (a game bug) is not in 0.69.5 yet: until it is released, such a rabbit can stop the car
dead and leave no blood. Without RevaMP the mod still draws blood, but splats and body blood are gone after a reload and
there is no multiplayer.

A kill counts when a car hits at 25 km/h or faster and the creature dies right away; a player counts when a car that
fast is right at them when the game kills them. Shots and falls leave no blood.

## Settings

`BepInEx/config/tldrevamp.roadkill.cfg`:

| Setting | Default | What it does |
| --- | --- | --- |
| `Gore.Enabled` | true | Off: no blood from roadkill (blood already there stays until washed) |
| `Gore.MinKmh` | 25 | The slowest hit that counts |
| `Gore.MaxSplatsPerPart` | 24 | Splats kept on one body or part; the oldest goes first |
| `Gore.SplatDarkness` | 2 | How dark blood is: the game's blood laid this many times over (1 is pale in daylight); drawn once either way |
| `Gore.BodyBlood` | true | Blood on the body of what was run over |
| `Gore.BodyTint` | 0.5 | How far a run-over body darkens toward blood red (0: blood marks only) |
| `Gore.CorpseTint` | 0.45 | How far a run-over player's corpse darkens at most (the game draws no blood marks on a player) |
| `Gore.CorpsePool` | false | A pool of blood under a run-over player's corpse, where it comes to rest |
| `Gore.StainSize` | 1 | How big new road stains are |
| `Gore.RoadStains` | true | Stains on the road; off hides them (they stay saved) |
| `Gore.StainRangeM` | 80 | Stains are drawn this near (the 48 nearest at most) |
| `Debug.Verbose` | false | Logs every splat |

The game's own "reduced gibs" setting halves the blood: fewer drops and splats, no smears, a lighter body.

## Building

    dotnet build mods/Roadkill/Roadkill.csproj -c Release -p:GameDir="<the game folder>"

It references RevaMP's `TLDRevamp.Multiplayer.dll` from that game folder (`-p:MpApi=<path>` for another one) and loads
without RevaMP as well.

GPL-3.0, like TLD RevaMP.
