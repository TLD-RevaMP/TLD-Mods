# Road Signs

Signposts where side roads leave the main road, and direction boards at side-road intersections showing the way back to
Route 1. A mouth sign says where that side road takes you if you keep following it: its route number, how long it is,
whether it comes back to the main road and how much shorter or longer that is than staying on the main road, how far its
next junction is, and the places worth stopping at along it. An intersection board says which outgoing branch leads
back to Route 1 and how far it is along that road.

A separate mod for TLD Revamp. It needs TLD Revamp with its road atlas (mod API 9), which works the world's roads out
from the seed, so a sign knows a road it has never seen loaded. With an older TLD Revamp it writes one line to the
log and stays off.

## Corner signs

Before every tight corner a yellow diamond stands on the right of the road, for both directions, on the main road and on
side roads: a curve, a sharp turn, a double bend or a winding stretch, with the speed it takes. The corners come from the
roads' own courses, so the sign is there before the corner is in sight, and every player sees the same ones.

## What a sign says

A fingerpost stands a few metres (11 m) into each side road, on its right as you turn in, with its arrow pointing along
it. Both faces read the same from either direction of the main road. Side roads have white plates; the main road is
Route 1, in a green shield.

- **The route and where it ends.** The route's number, then one of:
  - it comes back to the main road: how long it is, and the difference to staying on the main road between the
    same two points (`-7.8 km` is a shortcut, `+3.1 km` a detour);
  - it ends at another road (that road's number);
  - a dead end;
  - it goes on for more than 60 km, or more than 30 km away from the main road (`41+`).
- **LOOP.** If the route comes back to the main road behind the reader, the face that reader sees says so.
- **The next junction:** how far along it another road leaves it.
- **Places along it**, counted per kind: gas stations, the shop, workshops, houses with good loot, the waterworks.

A route is followed as it is driven: at a junction where more than two roads meet, it goes on along the straightest
one (within 50°). The route is the same from both of its ends.

## The big green sign

About 250 m before every intersection on the main road, on the right for each direction of travel, a large green sign
on two posts says where you can go: Route 1 straight on, then each side road there with its turn arrow, its number,
where it leads and how far, and the places along it. It says SHORTCUT, DETOUR, LOOP (it comes back behind you), ENDS AT
ROAD, DEAD END or NO WAY BACK, and the road that saves the most is on yellow with the distance it saves
(`SHORTCUT -7.8 km`). Where another intersection is close behind, the sign stands nearer. What leads along or back to
Route 1 is green; a side road's own signs are white.

## Intersection signs

At every side-road junction (a dot where at least three side roads meet along a route: a fork, a crossing, or a route
ending at another road) each approach gets a direction board a few metres before the junction, on the driver's right,
facing the approaching driver. The board says which outgoing arm leads back to Route 1 and how far:

- a green `[1]` shield, an arrow at the outgoing arm's own angle (to the nearest 15 degrees, so two arms on the right
  can be told apart), the distance actually driven back to Route 1 along the route, and `ROUTE 1` underneath;
- its back is bare metal: only the driver it is meant for can read it;
- one board per approach that has an outgoing arm back to Route 1: two at a T, three at a 4-way crossing. The arm that
  already points at Route 1 gets none (for a driver coming from that side, Route 1 is behind them);
- the way back is the shortest actual route distance among the junction's arms, following the same straightest-continuation
  rule as routes. If a route ends at another road, the crossing road's approaches are still shown the arm along that
  route toward its mouth on Route 1. Ties are broken by road-link keys, so every machine places the same boards.

Intersection boards never stand on a main-road mouth (the mouth's own fingerpost is there) and are kept clear of the mouth
signs and of each other.

## Route numbers

The main road is 1. Every other route gets the next number when its first sign is put up, so the numbers grow as you
explore. Each save keeps its own numbers, in a file next to it (`<save>.roadsigns`, moved along with the autosaves); a
new game starts again from 2. Without the file (a save made before the mod) the numbers start again too.

## At night

The signs have stood in the desert for a long time: faded, sandy, scratched and rusty from the edges in, each a little
differently (every player sees the same sign).

The plates are retroreflective, like real road signs: in the dark they light up in a car's headlights when you see
them from about where the light comes from, and stay dark otherwise. By day they look like normal painted sheeting.

## Multiplayer

It registers itself with TLD Revamp's multiplayer, so every player in a session needs it. The host decides the route
numbers and sends them to everyone (a player who joins gets the whole list); every machine works out the signs
itself from the same atlas, so everyone sees the same signs with the same numbers.

## Head Unit

The [Head Unit](../HeadUnit)'s map shows the same route numbers: 1 on the main road, each side road's number near
where it leaves, and at the far zooms on the roads that lead back to the main road.

## Cost

A sign is made over several frames, a small part each (its route followed a few links a frame, its plate drawn once
and shared by every sign that says the same): about a millisecond at most per frame. In the main menu the mod runs
once through everything it will do, so the first signs in a world don't stutter.

Mouth signs are planned for every side-road mouth within 3.5 km of the player, so the route walk and plate work is
done well before the junction comes into view; their posts are put down as soon as the ground there is loaded.
Intersection boards are planned within 700 m of the player.

## Limits

- Side roads only exist in crossroads worlds. A world with only the main road has no signs.
- TLD Revamp's old 2023 terrain and image maps have no road atlas: no signs there.
- Mouth signs are built for mouths within 3.5 km of the player (side roads can be 2-4 km apart on a sparse main road),
  and stand within 4.2 km before they are removed; intersection boards are built within 700 m and removed beyond
  1.1 km. A mouth sign appears once every road chunk along its route is worked out, which for a long route can take a
  few seconds.
- The places are the buildings with good loot; water towers and other small buildings are not counted.

## Files

| File | |
| --- | --- |
| `Plugin.cs` | Start-up, the TLD Revamp check, the per-frame work and the menu warm-up |
| `Core/` | The route maths without Unity: the road graph, routes followed over frames, place kinds (`tests/RoadSignsCoreTest`) |
| `AtlasGraph.cs` | The road graph filled from the road atlas, a chunk a frame |
| `Signs.cs` | Which signs stand where (mouth fingerposts and intersection direction boards), made over frames |
| `SignArt.cs`, `SignPost.cs` | The plate's picture (drawn once per content), the fingerpost and the intersection board |
| `Retro.cs` | The plates' light: a little daylight glow and headlight return |
| `Weather.cs` | The signs' age: faded paint, sand, rust and scratches over each picture, and the rusty metal |
| `RouteNumbers.cs` | Route numbers: the host's, shared, saved next to the save |
| `Probe.cs`, `CpuClock.cs` | Checks and measurements, called through TLD Revamp's debug bridge |
