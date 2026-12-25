# Car Upgrades

Performance parts you find in the world and fit to your own car: engine blocks, intakes, radiators, coilovers, tyres,
differentials and brakes. They turn up where the game already puts engines, wheels and car parts, about as rarely as
its V8, and the better ones more rarely.

A separate mod for TLD RevaMP, which it needs. Everyone in a multiplayer session must have the same version.

Look at a part and a line under the crosshair says what it is, what it does and which cars it fits.

## Fitting a part

- Hold a part near a car or an engine: a ring marks each place it goes, and a line says whether it fits what you look at.
- Aim at the ring and press the game's mount key. Close is enough, also for places behind a wheel arch or under the floor.
- An orange ring means something is in the way: take the wheel off for springs and brakes, open the bonnet or the boot
  lid for engine parts.
- Take a part off the same way: with empty hands, aim at it and press the same key.

## What fits what

- **Any car:** Sport and Race blocks, radiators and tyres are the game's own parts with
  an upgrade on them, so they fit wherever the plain part fits.
- **Every supported car:** coilovers, brake kits, differentials and the diff lock switch.
- **One engine each:** race carburettors, turbochargers and the supercharger. They stay on the engine, so an engine
  moved to another car takes its intake along.

It works together with the Car Editor mod: its engine tune multiplies with these parts, and the springs, brakes and
differential follow a wheel it moves.

## The parts

| Part | Fits | What it does |
| --- | --- | --- |
| Sport engine block (blue) | every car engine | +15 % torque, runs hotter, uses more oil and fuel |
| Race engine block (bright red) | every car engine | +35 % torque, runs much hotter, uses more oil and fuel |
| Race carburettor, turbocharger or supercharger | one engine each, see below | more torque; also more heat and fuel |
| Aluminium radiator | any car with a radiator | cools 1.5 times as well |
| Race radiator | any car with a radiator | cools twice as well, with one big electric fan |
| Adjustable coilover | one per wheel | bolts to the car's own strut towers; set the ride height (-4 to +8 cm) and the stiffness (1 to 10) on its knobs |
| Road tyre | a variant of the game's tyres | more grip on the road, less off it |
| Rally tyre | a variant of the game's tyres | more grip off the road, slightly less on it |
| Limited-slip differential | any supported car | sends torque to the wheel that grips |
| Locking differential | any supported car | both driven wheels always turn together |
| Switchable locking differential | any supported car | locks while a diff lock switch in the car is on |
| Diff lock switch | any dashboard | stick it on, and click it to lock or unlock |
| Sport brake kit (blue) | one per axle | stops about 14 % shorter (measured: Lada 2105, from 50 km/h, both axles) |
| Race brake kit (red) | one per axle | stops about 22 % shorter (the same test) |

### Intakes

Each is made for one engine and takes the place of its own air cleaner and carburettor. An engine takes one at a time.

| Engine | Race carburettor | Turbo or supercharger |
| --- | --- | --- |
| Lada 2105 | twin-choke, up to +35 % torque | turbocharger, up to +70 % |
| Lada 2101 and 2102 | twin-choke, +45 % | |
| Škoda 100 | twin-choke, +50 % | |
| Dacia 1300 | twin side-draughts, +45 % | |
| Golf and Caddy, petrol | twin side-draughts, +25 % | turbocharger, up to +45 % |
| Golf and Caddy, diesel | (diesels have none) | turbocharger, up to +70 % |
| Fury V8 | twin four-barrels, +20 % | Roots supercharger, +40 % at any revs |
| Countach, only with the Car 11 Fix mod | six twin-chokes, +20 % | |
| Beetle | twin-choke, +55 % | |
| Trabant | single-choke, +60 % | |
| Wartburg and Barkas | single-choke, +50 % | |

A Fury already spins its rear wheels at full throttle, so give it road tyres before the supercharger.

A tuned engine makes more heat, so a hot day or a worn radiator is where the better radiators pay off.

### How they work

- **Race carburettor:** nothing extra below 25 % of the engine's highest revs, all of it from 50 %. Always burns 15 % more
  fuel. The smaller the engine, the more it gains.
- **Turbocharger:** boost builds while you are on the throttle, from 30 % of the highest revs (full at 50 %), and takes
  about 1.2 seconds to come in. The diesel's comes in earlier, from 20 % (full at 35 %). Off boost the engine is stock.
- **Supercharger:** driven by the engine, so its torque is there at any revs. Burns 25 % more fuel.
- **Heat:** water-cooled engines lose power above 105 °C and stop near 135 °C. A stock engine never gets there with a
  healthy radiator; a race block with a turbo makes about 2.4 times the heat, so it needs a good one in the desert.
- **Blocks and intakes add up.** Engines keep their sound and their rev limit; the turbo and
  supercharger add no sound of their own.
- **A fitted differential** brings its drive shafts, mount and shaft to the engine; a coilover brings the arm it stands on.

Horsepower (torque), worked out from the game's own torque curves:

| Engine | Stock | Race block | Best intake | Both |
| --- | --- | --- | --- | --- |
| Lada 2105 | 69 hp (94 Nm) | 93 (127) | turbo: 117 (160) | 158 (216) |
| Lada 2101 and 2102 | 62 (87) | 84 (117) | 90 (126) | 121 (170) |
| Škoda 100 | 42 (71) | 56 (96) | 63 (106) | 84 (143) |
| Dacia 1300 | 55 (88) | 74 (119) | 79 (128) | 107 (173) |
| Golf and Caddy, petrol | 89 (145) | 120 (196) | turbo: 129 (210) | 175 (284) |
| Golf and Caddy, diesel | 53 (100) | 72 (135) | turbo: 91 (170) | 123 (230) |
| Fury V8 | 292 (444) | 394 (600) | supercharger: 409 (622) | 552 (840) |
| Countach | 328 (361) | 442 (488) | 393 (434) | 531 (586) |
| Beetle | 43 (87) | 58 (117) | 66 (135) | 90 (182) |
| Trabant | 23 (52) | 31 (70) | 37 (83) | 50 (112) |
| Wartburg and Barkas | 51 (98) | 68 (132) | 76 (147) | 102 (198) |

## Cars

Coilovers, differentials and brakes fit the Lada 2101, 2102 and 2105, Škoda 100, Fury, Beetle, Golf, Caddy, Dacia 1300,
Wartburg, Barkas van and Trabant.

## Saves and multiplayer

- The mod's own parts are kept beside the save in `<save>.carupgrades`. The game's save never contains them, so without
  the mod the world loads clean, with plain cars. Put the mod back and the parts return.
- Blocks, radiators and tyres are the game's own parts with an upgrade on them. Without the mod they are plain parts.
- In places a world has already generated, no new parts appear. In an old world, look in places you haven't been to yet.
- You can play and save a world without the mod in between: the parts still return when it is back.
- Parts, their settings and the diff lock are shared with everyone in a session, also with players who join later.

## Not in it

Bikes and buses get no upgrades. The Countach gets engine blocks, radiators and its carburettors, but no suspension,
brakes or differentials.

## Building

```sh
dotnet build mods/CarUpgrades/CarUpgrades.csproj -c Release
```
