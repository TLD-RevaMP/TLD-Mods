# Car Editor

Change a car and its engine from one panel, in single player and in TLD Revamp multiplayer: move the wheels, add
axles with real hubs for rims and tyres, and tune the engine, gearing, steering and brakes.

Sit in a car, or look at one, and press **F7**. The panel has four tabs. Hold the right mouse button to look around
(in the cockpit or outside view) while it is open.

## Wheels

For each stock axle: **Track width**, **Ride height** (up lifts the car on that axle), **Forward** (a longer or shorter
wheelbase) and **Suspension** travel. **Each wheel** opens the same for every wheel on its own. **Stock** puts an axle
back, **All stock** the whole car. `-` and `+` move 1 cm, the slider 0.5 cm steps.

## Axles

- **Stock axles**: what each one does: **Steers**, **Steers opposite** (rear steering), **Powered**, **Brakes**,
  **Handbrake**. Make a car four-wheel drive, rear-wheel steering, and so on.
- **Added axles**: **+ Turning**, **+ Dead** and **+ Powered** add an axle behind the last one, with hubs copied from
  the car's own (front hubs for a turning axle, rear ones otherwise). Its hubs are empty: put rims and tyres on them
  as on the stock axles; they wear, come off and are saved like the stock ones. Each added axle has the same role
  buttons, and **Position**, **Height**, **Track width** and **Suspension**. **Remove** takes any added axle off
  (rims and tyres on it drop to the ground). Up to 30 added axles.

## Engine

Max torque (the torque curve's peak, in Nm), max RPM (the torque curve stretches with it), idle RPM, rev speed,
engine braking, fuel use, oil use, heat gain, cooling, start chance and **Never overheats**. Every value can be typed
in; **Stock** appears beside a changed one. The tune stays with the engine: take it out and put it into another car and
it keeps its tune.

How the game uses some of them: engine braking acts only with the manual gearbox (the automatic one opens the
clutch off the throttle); oil use acts only on engines with their own oil tank; brakes stronger than stock mostly lock
the wheels (the game has no ABS).

## Car

Final drive and every gear ratio, steering angle, brake power and handbrake strength.

## Multiplayer and saving

Everything is kept with the world save and every player sees it, also players who join later:

- wheels, final drive, gears and what each axle does are the car's own values, which TLD Revamp's car tuning syncs
  and saves;
- added axles, the engine tune, steering and brakes are this mod's data on the car or engine, which TLD Revamp's
  object data keeps (API 7). A joining player's game builds the car with its added axles before the rims and tyres
  are put on.

In a session only the car's owner can change it: sit in its driver's seat to take it over. The mod registers with
TLD Revamp, so the join check makes every player have the same version.

Needs a TLD Revamp with object data (API 7) for added axles and to keep engine, steering and brake changes. With an
older one the panel still moves wheels and changes gearing and axle roles; the rest lasts until the car is loaded again.

**Removing the mod** from a save with added axles: the rims and tyres on added hubs stay glued to the car where they
were, no longer bolted. Take them off before removing it.

## Settings

`BepInEx/config/anonymoustld.careditor.cfg`

| Setting | Default | |
| --- | --- | --- |
| `Keys.OpenPanel` | F7 | opens and closes the panel |
| `Panel.Scale` | 1 | the panel's size (1.25 = a quarter bigger) |

## Build

```
dotnet build mods/CarEditor/CarEditor.csproj -c Release -p:GameDir=<the beta game folder> -p:MpApi=<TLDRevamp.Multiplayer.dll with API 7>
```

The test harness runs in test copies only: `TheLongDrive.exe -cediag sp|load|mphost|mpjoin` (see `Diag.cs`), and
`-cediag dyno` drives a car on a straight to measure what every value changes (see `DiagDyno.cs`).
