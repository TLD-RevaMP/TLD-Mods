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
- **Windows**: you could get in through a closed door window. The door glass now stops you, as on other cars.
- **Radiator**: it sat 9 cm off to one side of the engine bay. It is centred.
- **Gauges**: they were painted into the dashboard. The speedometer, rev counter and five small gauges (fuel, coolant
  temperature, oil temperature, oil pressure, battery) are now parts of their own, each in its own slot. They come off,
  go back, and work in any car; other cars' gauges fit Car11's two big slots. The game has no oil temperature, oil
  pressure or battery voltage: those needles are worked out from the engine's temperature, revs, oil level and
  whether it runs.

## Notes

- New parts use item ids 109200 (front lid) and 109210-109216 (gauges).
- In multiplayer every player needs the mod.
