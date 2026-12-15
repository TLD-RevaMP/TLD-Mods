# Lamborghini fixes + Native spawn

The beta has an unfinished car in its files: Car11, the wedge-shaped mid-engine supercar (items 402 and 403, parts
408 to 416). It never turns up in the world, and when spawned from the F1 menu half of it does not work. This mod
finishes it, using the game's own models.

BETA branch only (the branch TLD Revamp runs on).

## Native spawn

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
- **Frunk**: the space under the front lid has a floor and walls, and holds what is put in it while the front lid is
  on and shut. Open the lid, or take it off, and the frunk lets go.
- **Driver**: the feet rest on the pedals, and the handbrake works on the rear wheels.
- **Radiator**: it sat 9 cm off to one side of the engine bay. It is centred.
- **Gauges**: they were painted into the dashboard. The speedometer, rev counter and five small gauges (fuel, coolant
  temperature, oil temperature, oil pressure, battery) are now parts of their own, each in its own slot. They come off,
  go back, and work in any car; other cars' gauges fit Car11's two big slots. The game has no oil temperature, oil
  pressure or battery voltage: those needles are worked out from the engine's temperature, revs, oil level and
  whether it runs.

## Notes

- New parts use item ids 109200 (front lid) and 109210-109216 (gauges).
- In multiplayer every player needs the mod (with TLD Revamp's multiplayer the session checks it).
- 0.2.0 merges in Car11Finisher (Car11's collision, storage and frunk), which was never released on its own. A Car11
  saved before this version comes back without the front lid and gauges, as it was: fit them like any part.
