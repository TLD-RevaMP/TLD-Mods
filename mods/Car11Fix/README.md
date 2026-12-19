# Car 11 Fix

The beta has an unfinished car in its files: Car11, the wedge-shaped mid-engine supercar (items 402 and 403, parts
408 to 416). It never turns up in the world, and when spawned from the F1 menu half of it does not work. This mod
finishes it, using the game's own models.

The mod was started by Yujiro (YujiroX2), who made the first version: the spawning in the world and the fixes to the
fuel cap, engine, front lid, mirrors, wheels, door glass, radiator and gauges. The body's collision, the storage and frunk, the driver's feet, the
handbrake, the multiplayer registration and the clearance clip are added on top of that.

BETA branch only (the branch TLD Revamp runs on).

## Spawns in the world

Car11, Car11full and every one of their parts are added to the game's own spawn lists, next to the other cars, so they
turn up in the world like any car: the car as a wreck or complete, its doors, rims, tyres, headlight, engine, radiator,
front lid and gauges as loot.

## Fixes

- **Fuel cap**: the filler had no cap you could see. A screw cap now sits on it, and is set down beside it when opened.
- **Engine**: the air cleaners stood out through the engine lid. The engine sits 8 cm lower.
- **Front lid**: the frunk lid was part of the body. It is now a part of its own that opens on its hinge and comes off.
- **Side mirrors**: they stayed on the body when the doors opened, and one was bent out of shape. Each door now
  carries its own mirror.
- **Wheels**: taking a wheel could take only its tyre (on the car's rear wheels, and on a loose wheel lying on its
  back). Aiming at the rim now takes the wheel.
- **Windows**: you could get in through a closed door window, and the doors kept another car's window frame: an
  invisible rail a hand's width outside the glass. The door glass now has its own collision, lying on the glass, and
  the rail is gone. The windscreen, rear window and rear side windows are solid where they are drawn.
- **Body**: the collision was another car's: things fell through the windscreen and the nose, and bumped into
  invisible walls beside and behind the car. It is now made from the car's own drawn shape when the game starts:
  the body, glass, doors and front lid get collision that lies on what you see (about 80 % of the surface within
  3 cm, measured from all sides; the game's own Car10: 76 %), for both body shapes, with or without the rear wing, and on the pop-up headlights. The
  engine lid's slatted middle stays open so the engine can still be reached. Nothing of the game's is shipped: the
  shape is read from the game while it runs.
- **Storage**: items put anywhere in the cabin stay where they are while driving: the seats, footwells, behind the
  seats, on the dashboard and on the console. Nothing outside the car (the roof, the windscreen, the rear deck) is
  caught any more.
- **Ground clearance**: Car 11 is a low car: its drawn floor is only about 18 cm above the bottoms of the wheels (other
  cars: 27 to 34 cm). The body's collision is cut off 24 cm above the wheels' bottoms, about where the game's own Car 11
  boxes were, so that bumps do not scrape the nose, the tail and the floor. The few centimetres of body below that
  have no collision of their own.
- **Frunk**: the space under the front lid has a floor and walls, and holds what is put in it while the front lid is
  on and shut. Open the lid, or take it off, and the frunk lets go.
- **Driver**: the feet rest on the pedals, and the handbrake works on the rear wheels.
- **Radiator**: it sat 9 cm off to one side of the engine bay. It is centred.
- **Gauges**: they were painted into the dashboard. The speedometer, rev counter and five small gauges (fuel, coolant
  temperature, oil temperature, oil pressure, battery) are now parts of their own, each in its own slot. They come off,
  go back, and work in any car; other cars' gauges fit Car11's two big slots. The game has no oil temperature, oil
  pressure or battery voltage: those needles are worked out from the engine's temperature, revs, oil level and
  whether it runs.

## Needs

The Long Drive's beta branch with BepInEx 5. [TLD RevaMP](https://github.com/TLD-RevaMP/TLD-RevaMP) 0.69.5 or newer is
needed for multiplayer: the mod registers itself with RevaMP's multiplayer API, and every player in a session must have
the same version of it. Without RevaMP it works in single player.

## What is not tried

- Getting in and out and opening the doors from the inside (a seated player aims at the door) has not been tried by
  hand yet.
- The underside clip was tried in a simulated drive over a ridge 2.4 m long across the road at 5 m/s, not by hand on a
  real road. The car's lowest body piece is 24.7 cm above the wheels' bottoms. Over ridges 14 and 18 cm high it lost
  less speed than the game's own Car 11 does, and a 22 cm ridge, which stops the game's own, it got over. The seat
  boxes under the cabin still touch first, as in the game's own car.
- The collision is not as exact as the car is: about 80 % of the surface lies within 3 cm of the collider, the game's
  own Car10 76 %. Where the body is cut for clearance (see Ground clearance) it is looser.

## Notes

- New parts use item ids 109200 (front lid) and 109210-109216 (gauges). A world with those parts in it needs the mod.
- Every player in a multiplayer session needs the mod (RevaMP's session checks it).
- 0.3.0 is the first release of the mod: it merges in the work on Car 11's collision, storage and frunk, and has the
  mod's new name. A Car 11 saved with an earlier test version comes back without the front lid and gauges: fit them
  like any part.
