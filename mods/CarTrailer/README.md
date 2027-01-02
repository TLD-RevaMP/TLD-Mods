# Car Trailer

A trailer for carrying a car, built from the game's own parts: the Brakas transporter's bed (meshes, colliders and
hinged ramp) low between four wheels, on the game's trailer (hitching, brake, lights, saving). A car driven up the
ramp is held on the bed as a rigid part of the trailer while it is parked there, and is a normal car again when you get
in it or it leaves the bed. It is rare loot, at the places the game's trailers and vehicles spawn.

## Requirements

Use it with **TLD RevaMP 0.70.0 or newer**: the first with RevaMP's ball hitch (`Fixes/GameBugs/BallHitch.cs`).
The game couples a trailer through a 10 kg drawbar between two joints; with a car on this trailer (about 2 t behind the
towing car) that chain stretched up to half a metre on bumps and hard braking. RevaMP's ball hitch joins the trailer
straight to the car's tow ball, so a loaded trailer stays on the ball. Without it the mod still loads and tows, but a
loaded trailer hangs loose on the drawbar. Hitching at all needs RevaMP in this game version (its TrailerGrip fix).

## What it shows

This is the example of a mod that needs **no multiplayer code**. It never references `TLDRevamp.Multiplayer`. It
adds a game item, so the game saves and loads it, and TLD RevaMP shares it like the game's own trailer, including a
car carried on it (a carried car follows whichever machine simulates its carrier).

What it can't get without the API: the join only checks mods that register with the API, so every player has to
install it by hand, and any state it kept outside the game's save records would stay on one machine. Compare with
[Head Unit](../HeadUnit/README.md), which registers.

## Loaded car: frozen as a rider of the trailer (`CarTieDown.cs`)

The game's storage area (`mountStuff`, `noPhysicsLock = true`) lists a car in `storedcars`, and its car lock is only a
wheel swap that times out after 2 s (and needs the handbrake). A loaded car stayed an actively simulated body: it
could roll into its own deck, phase through it, or throw the rig on a bump (playtest 2026-12-21).

Now a car that sits in the bed area for about 1 s (two scans), moves slower than 0.3 m/s relative to the trailer and has
nobody in a driver seat is frozen:
- its pose is recorded relative to the trailer; its `Rigidbody` goes kinematic (interpolation off), its wheel colliders
  and the game lock's wheel boxes are disabled, and its game wheel lock is let go. Any RevaMP `FixedJoint` tie-down on
  it is removed;
- every pair of car collider × trailer collider is ignored (`Physics.IgnoreCollision`, remembered);
- the car's mass is added to the trailer's through `massScript` and the trailer's centre of mass becomes the combined
  one (the base mass/centre of mass are remembered);
- every physics step (`WaitForFixedUpdate`) its physics pose is put on the trailer's physics pose + recorded offset, and
  every `LateUpdate` its drawn pose on the trailer's drawn pose + offset, so it stays glued to the bed through
  RevaMP's ball-hitch snap-back (and when RevaMP's `BallHitch.Correct` moves the trailer).

It releases cleanly when someone enters a driver seat (`seatscript.GetIn`, also polled), the car leaves the bed or is
picked up/destroyed, the trailer is destroyed/unloaded/frozen far away, and before a save (`savedatascript.SaveToData`:
the save writes the car as itself and it freezes again after the save; on load it comes back normal and re-locks after
about two scans). On release the collision pairs, wheel colliders, child bodies, trailer mass and centre of mass are put
back; if the car is still on the bed it is lifted 2 cm (or the computed penetration depth) so it does not pop, and it
gets the trailer's point velocity at its centre of mass.

**Multiplayer:** only the machine that simulates the trailer and the car freezes it (RevaMP's proxy state is read without
a reference; a Harmony prefix on RevaMP's `Entities.SetProxy` lets a frozen car go before RevaMP turns it into a copy,
and in a session without that hook the mod does not freeze at all). Two-player behaviour has **not** been tested.

## Suspension, sway, ramp and traction

- `LoadSprings.cs` still keeps every wheel's top under the bed floor (a car standing over a wheel blinded it), but the
  adaptive spring stiffness now only follows the load when the trailer is near rest (`MaxAdaptSpeed = 1 m/s`) and at
  least one wheel has ground force; driving, bumps and time in the air no longer change `k` and lean the rig.
- `SwayDamper.cs` damps only yaw around the tow car's up axis (not the trailer's tilted up) and fades out as the
  trailer's roll relative to the car goes from 12° to 20°.
- `RampBuilder.cs` lengthens the Brakas tailgate ramp from 0.96 m to 3.0 m and makes the visible door match the
  driven collider exactly: the Brakas door meshes were baked in the ramp's own frame (the original mesh sits at a 22°
  tilt, and the old local-scale stretch only lengthened part of the diagonal, so the visible door was short of the
  collider end and rose up while the collider went down). The main collider is exactly 3.0 m from the hinge, full bed
  width (1.70 m, the duplicate narrow strip off) and 3 cm thick, and the baked door meshes span that same box in closed
  and open states; the tail lamps/indicators stay children of the hinge and are snapped flush on the door's rear/tail
  face. `RampGroundStop.cs` allows 160° of downward travel (ground stop): flat ground still stops the ramp at the
  terrain (about 16° down with the hinge ~0.8 m up), while a tilted trailer or a slope lets it rotate farther
  down until the tip meets the ground. The stop only ends the player's pull: a ramp that was let go is never moved (up
  to 0.2.0 it was lifted whenever the trailer's tail dipped and stayed up). The one exception is a 0.1.x save whose
  ramp, now longer, would load deep under the ground. The ramp is still the game's rotatable use script, save record
  and hinge.
- `BrakasBed.LevelTail` makes the bed's sloping tail shallower. On the Brakas it drops 19° from the crest to the ramp's
  hinge, and a low, long car hung on that crest by its middle (Car 11: 2.56 m between the axles, about 15 cm under it;
  the crest needed 21 cm). The tail now drops 8.5° and the ramp, hinged higher, does the rest (about 16° on flat
  ground), so the way up is two gentle bends instead of one sharp one and needs about 11 cm. Meshes and colliders are
  changed together.
- `Plugin.Build` gives the bed and ramp driving surfaces a high-friction `PhysicMaterial` (`CarTrailerGrip`, friction
  1.5, combine Maximum) and `RampTraction.cs` temporarily raises the forward/sideways friction stiffness (2.5×) of car
  wheels whose ground contact is a collider of this trailer, restoring them when the wheel leaves or stops touching it.

## Files

| File | What it does |
| --- | --- |
| `Plugin.cs` | Registers the item, builds the trailer from the game's trailer, loot weights, the bed's dimensions, materials |
| `BrakasBed.cs` | Copies the Brakas's bed, colliders and ramp onto the trailer |
| `RampBuilder.cs` | Lengthens and widens the ramp (re-baked door meshes matching the collider, colliders, lamps, open limit) |
| `RampGroundStop.cs` | Ends the player's pull on the ramp at the terrain, never moves a ramp let go (160° maximum travel; more than 101.5° on slopes/tilted trailers) |
| `ExtraWheels.cs` | Removes the extra wheels older saves stacked on the trailer |
| `CarTieDown.cs` | Freezes a loaded car as a kinematic rider of the trailer, restores it on unload/drive/save/destroy |
| `SwayDamper.cs` | Damps the trailer swinging behind the car (yaw only, roll fade-out) |
| `LoadSprings.cs`, `SuspensionMath.cs`, `CarTrailerMath.cs` | Springs that follow the load (static only), wheel mounts whose top stays under the bed's floor, and the pure sums the unit tests check |
| `RampTraction.cs` | Wheel grip boost while a wheel is on the bed or ramp |
| `HitchProbe.cs` | Test hooks for the hitch under load, any trailer (`call CarTrailer.HitchProbe.Info`, `Start`/`Stats`, `PlaceCar`, `Bump`, `Launch`, `HitchAny`, `PlayerHitch`/`PlayerUnhitch`, `Receivers`, `LookCoupling`, `Iter`) |
| `Probe.cs`, `ContactLog.cs` | Test hooks for the debug bridge (`call CarTrailer.Probe.Wheels`, `Ride`, `Physics`, `Tune`, `Kick`, `TieDown`, `Ramp`, `CarHere`, `CarsNear`, `TrailerPos`, `NearLoaded`, `Drive`, `TrailerBrake`; reach on the bed: `Load`, `Aim`, `Sees`, `Grab`, `Drop`, `Area`, `Hitch`) |

Tested by `tests/CarTrailerSuspensionTest` (springs/mounts, tie-down conditions and mass/centre of mass sums, sway roll
cut-off, ramp length/angle and ground-stop travel) and in-game single-player bench runs (`tools/cartrailer.py`, plus `tools/trailerload.py`,
`tools/cartrailersave.py`). The 0.2.0 hitch and load runs (bench, single player) are in TLD-RevaMP's BallHitch commit
message.
