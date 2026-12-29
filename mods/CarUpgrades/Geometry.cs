using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CarUpgrades
{
    /// Where things go on the Lada 2105, measured from the game's own meshes (M1, `cup meshdump 155/154` and the
    /// clearance check in the plan's notes: every pipe clears the car's and the engine's triangles). All engine
    /// positions are in the engine's own space: +y up, +z toward the radiator, +x the intake side (the carb), −x the
    /// exhaust manifold.
    internal static class Geometry
    {
        // the stock air cleaner (a round pan on the carb, y 0.14–0.21) and the stock carb body below it
        internal static readonly Bounds PanCut = new Bounds(new Vector3(0.155f, 0.178f, 0.047f), new Vector3(0.36f, 0.075f, 0.36f));
        internal static readonly Bounds CarbCut = new Bounds(new Vector3(0.155f, 0.085f, 0.047f), new Vector3(0.15f, 0.10f, 0.16f));

        internal static readonly Vector3 CarbSlot = new Vector3(0.155f, 0.035f, 0.047f);     // the manifold flange
        internal static readonly Vector3 TurboSlot = new Vector3(-0.28f, 0f, 0f);            // beside the exhaust manifold
        internal static readonly Vector3 HatAt = new Vector3(0.155f, 0.135f, 0.047f);        // blow-through hat on the stock carb

        // turbo kit, engine space: compressor at -z of the turbo centre, turbine at +z
        internal static Vector3 Comp => TurboSlot + new Vector3(0f, 0f, -0.045f);
        internal static Vector3 Turb => TurboSlot + new Vector3(0f, 0f, 0.045f);
        internal static List<Vector3> Charge => new List<Vector3> {
            Comp + new Vector3(0.045f, 0.055f, 0f), Comp + new Vector3(0.045f, 0.11f, 0f), new Vector3(-0.235f, 0.11f, 0.26f),
            new Vector3(-0.235f, 0.17f, 0.26f), new Vector3(0.155f, 0.17f, 0.26f), new Vector3(0.155f, 0.17f, 0.137f) };
        internal static List<Vector3> Hot => new List<Vector3> { new Vector3(-0.195f, -0.04f, 0.06f), new Vector3(-0.245f, -0.07f, 0.05f), Turb + new Vector3(0f, -0.055f, 0f) };
        internal static List<Vector3> Down => new List<Vector3> { Turb + new Vector3(0f, 0f, 0.035f), Turb + new Vector3(0f, 0f, 0.10f), new Vector3(-0.28f, -0.12f, 0.16f), new Vector3(-0.28f, -0.24f, 0.16f) };
        internal static readonly Vector3 FilterAt = new Vector3(-0.255f, 0f, -0.13f);

        // car space: the inner wing tops above the front wheels (body mesh, y 0.13–0.16 at x ±0.467); the fallback for a
        // car without a measured spot below
        internal const float StrutTopX = 0.435f, StrutTopY = 0.158f;

        /// Where the coilover's top mount sits on this car's strut tower (car space) and the body surface's normal there,
        /// measured on the body mesh (cup meshdump; tools/m1/crown.py): the crown of the inner-wing tub, flush (the plate's
        /// rim within 2 mm of the surface on the right). Lada 2105: the right tower is free; on the left the game's own
        /// black box sits on the crown, so the mount sits on the crown just behind it (23° slope; its rubber seat closes
        /// the 1.6 cm gap under the plate). Car05 and Car05Full share the body.
        /// The cars whose bay takes a full-length coilover (its top at the measured crown).
        internal static bool FullCoils(int carId) => carId == 153 || carId == 154;
        internal static bool StrutTop(int carId, bool right, out Vector3 pos, out Vector3 normal)
        {
            switch (carId)
            {
                case 153: case 154:
                    pos = right ? new Vector3(0.55f, 0.1574f, 1.48f) : new Vector3(-0.53f, 0.1312f, 1.63f);
                    normal = right ? new Vector3(-0.042f, 0.997f, -0.057f) : new Vector3(0.042f, 0.921f, 0.388f);
                    return true;
                case 1: case 2:                          // Škoda 100: the inner wings of the front boot
                    pos = new Vector3(right ? 0.42f : -0.42f, 0.1126f, 0.94f); normal = new Vector3(right ? 0.112f : -0.112f, 0.994f, 0f); return true;
                case 15: case 16: case 98: case 99:      // Lada 2101 and 2102
                    pos = right ? new Vector3(0.545f, 0.1653f, 1.38f) : new Vector3(-0.579f, 0.1787f, 1.514f);
                    normal = right ? new Vector3(-0.02f, 0.961f, -0.276f) : new Vector3(0.017f, 0.995f, 0.097f); return true;
                case 29: case 30: case 94: case 95:      // Trabant
                    pos = right ? new Vector3(0.52f, 0.1658f, 1.01f) : new Vector3(-0.50f, 0.1651f, 1.01f); normal = new Vector3(0f, 0.999f, -0.054f); return true;
                case 122: case 123:                      // Dacia 1300: low on the inner wings, between its bottles and pipes
                    pos = right ? new Vector3(0.45f, -0.1202f, 1.36f) : new Vector3(-0.585f, -0.059f, 1.42f);
                    normal = right ? new Vector3(-0.467f, 0.883f, 0.046f) : Vector3.up; return true;
                case 222: case 223: case 243: case 244:  // Golf and Caddy: on the stock strut caps
                    pos = right ? new Vector3(0.555f, 0.213f, 1.516f) : new Vector3(-0.557f, 0.199f, 1.509f);
                    normal = right ? new Vector3(-0.48f, 0.88f, 0.05f) : new Vector3(0.36f, 0.93f, 0.01f); return true;
                case 257: case 272:                      // Fury: the inner wing's shelf; on the left just ahead of the washer bottle
                    pos = right ? new Vector3(0.56f, 0.1456f, 1.69f) : new Vector3(-0.56f, 0.124f, 1.54f);
                    normal = right ? Vector3.up : new Vector3(0f, 0.925f, -0.38f); return true;
                case 337: case 338: case 356: case 357:  // Wartburg: on the stock strut cones
                    pos = new Vector3(right ? 0.493f : -0.493f, 0.226f, 1.571f); normal = Vector3.up; return true;
                // Beetle (torsion bars) and Barkas (the axle is under the cab floor): no strut top a player could reach
            }
            pos = Vector3.zero; normal = Vector3.up; return false;
        }
        internal const float CoilInboard = 0.17f;   // from the wheel collider toward the car's middle
        /// Where the hub rests, in car space. A wheel collider has an offset of its own (`center`): nothing on the Lada 2105,
        /// Golf or Fury, but 10 cm down on the Lada 2101, 20-25 cm down on the Wartburg and Barkas, 20 cm up on the Beetle.
        internal static float HubY(Vector3 wheelLocal, WheelCollider w) => wheelLocal.y + w.center.y - w.suspensionDistance * w.suspensionSpring.targetPosition;
        internal static Vector3 CoilSlot(Vector3 wheelLocal, WheelCollider w)
        {
            float hubY = HubY(wheelLocal, w);
            return new Vector3(wheelLocal.x - Mathf.Sign(wheelLocal.x) * CoilInboard, hubY + 0.17f, wheelLocal.z);
        }
        /// A brake kit's slot: behind the hub (inboard of the disc), at hub height.
        internal static Vector3 BrakeSlot(Vector3 wheelLocal, WheelCollider w)
        {
            float hubY = HubY(wheelLocal, w);
            return new Vector3(wheelLocal.x - Mathf.Sign(wheelLocal.x) * 0.14f, hubY, wheelLocal.z);
        }
        internal const float CoilLength = 0.334f, CoilBelowSlot = 0.17f;   // the coilover model: lower eye at the hub, top mount 0.334 m up

        /// The first of the car body's own triangles straight above `from` (car space), searched up to `maxUp`; +inf if none.
        /// Every readable mesh of the car prefab, in car space (M0: the game's meshes are readable).
        /// The lowest body surface above each point (same height, car space), at most maxUp up; infinity where it is open.
        internal static float[] BodyAbove(GameObject car, Vector2[] xz, float fromY, float maxUp)
        {
            var best = new float[xz.Length]; Vector2 lo = xz[0], hi = xz[0];
            for (int k = 0; k < xz.Length; k++) { best[k] = float.PositiveInfinity; lo = Vector2.Min(lo, xz[k]); hi = Vector2.Max(hi, xz[k]); }
            var toCar = car.transform.worldToLocalMatrix; var own = car.GetComponent<tosaveitemscript>();
            foreach (var mf in car.GetComponentsInChildren<MeshFilter>(true))
            {
                // the car's own body only: not its wheels, seats and lids (items of their own), and nothing that isn't drawn
                // (cars carry an invisible helper box over their middle)
                var m = mf.sharedMesh; if (m == null || !m.isReadable) continue;
                var rend = mf.GetComponent<Renderer>(); if (rend == null || !rend.enabled || mf.name == "Cube" || mf.GetComponentInParent<tosaveitemscript>(true) != own) continue;
                var mtx = toCar * mf.transform.localToWorldMatrix;
                var v = m.vertices; var tri = m.triangles; var p = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) p[i] = mtx.MultiplyPoint3x4(v[i]);
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    Vector3 a = p[tri[i]], b = p[tri[i + 1]], c = p[tri[i + 2]];
                    if (Mathf.Max(a.x, Mathf.Max(b.x, c.x)) < lo.x || Mathf.Min(a.x, Mathf.Min(b.x, c.x)) > hi.x || Mathf.Max(a.z, Mathf.Max(b.z, c.z)) < lo.y || Mathf.Min(a.z, Mathf.Min(b.z, c.z)) > hi.y) continue;
                    // a vertical ray at each point: barycentric in the xz plane, then the height there
                    float d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z); if (Mathf.Abs(d) < 1e-9f) continue;
                    for (int k = 0; k < xz.Length; k++)
                    {
                        float l1 = ((b.z - c.z) * (xz[k].x - c.x) + (c.x - b.x) * (xz[k].y - c.z)) / d;
                        float l2 = ((c.z - a.z) * (xz[k].x - c.x) + (a.x - c.x) * (xz[k].y - c.z)) / d;
                        float l3 = 1f - l1 - l2; if (l1 < 0f || l2 < 0f || l3 < 0f) continue;
                        float y = l1 * a.y + l2 * b.y + l3 * c.y;
                        if (y > fromY && y < fromY + maxUp && y < best[k]) best[k] = y;
                    }
                }
            }
            return best;
        }

        /// How long a coilover can be at this wheel, and how far inboard it stands best: its whole top plate (not only its
        /// middle) has to stay under the inner wing, so it doesn't stick out into the bay or the boot.
        internal static float FitCoil(GameObject car, Vector3 wheelLocal, float hub, out float inboard)
        {
            var offsets = new[] { CoilInboard, 0.15f, 0.13f, 0.11f, 0.095f, 0.075f };   // the last two reach into the wheel's room: only where the floor leaves next to nothing (Wartburg and Barkas, rear)
            const int ring = 9; const float plate = 0.055f;
            var pts = new Vector2[offsets.Length * ring];
            for (int o = 0; o < offsets.Length; o++)
                for (int k = 0; k < ring; k++)
                {
                    float g = k * Mathf.PI / 4f, r = k == ring - 1 ? 0f : plate;
                    pts[o * ring + k] = new Vector2(wheelLocal.x - Mathf.Sign(wheelLocal.x) * offsets[o] + r * Mathf.Cos(g), wheelLocal.z + r * Mathf.Sin(g));
                }
            var roof = BodyAbove(car, pts, hub + 0.06f, 0.6f);
            float best = float.NegativeInfinity, length = 1f; inboard = CoilInboard;
            for (int o = 0; o < offsets.Length; o++)
            {
                float low = float.PositiveInfinity; int open = 0;
                for (int k = 0; k < ring; k++) { float y = roof[o * ring + k]; if (float.IsInfinity(y)) open++; else low = Mathf.Min(low, y); }
                float s = open == ring ? 1f : Mathf.Clamp((low - 0.012f - hub) / CoilLength, 0.35f, 1f);
                float score = s - (open == ring ? 0f : 0.08f * open) - (o < 4 ? 0.01f * o : 0.2f + 0.05f * (o - 4));
                if (score > best) { best = score; length = s; inboard = offsets[o]; }
            }
            return length;
        }

        internal const float DiffScale = 0.8f, DiffRadius = 0.105f * DiffScale, DiffEnd = 0.285f * DiffScale, PinionEnd = 0.115f * DiffScale;   // the housing (Models.Diff)

        /// The differential between the driven wheels: at hub height, and on a rear axle under the car's floor. The rear-driven
        /// cars' floors are flat and right at hub height, so there it hangs just below: at hub height half of it stood in the boot.
        internal static Vector3 DiffSlot(GameObject car, List<(Vector3 P, WheelCollider W)> driven, bool front)
        {
            float y = driven.Average(w => HubY(w.P, w.W)), z = driven.Average(w => w.P.z) + 0.02f;
            if (front)
            {
                // in the gearbox, in the open bay: as near the middle as the exhaust leaves room (Golf and Barkas: a little to the side)
                var sides = new[] { 0f, 0.06f, -0.06f, 0.1f, -0.1f, 0.14f, -0.14f, 0.18f, -0.18f }; var d = new[] { -0.1f, -0.075f, -0.05f, -0.025f, 0f, 0.025f, 0.05f, 0.075f, 0.1f };
                var grid = new List<Vector2>(); foreach (float s in sides) foreach (float gx in d) foreach (float gz in d) grid.Add(new Vector2(s + gx, z + gz));
                var hit = BodyAbove(car, grid.ToArray(), y - DiffRadius - 0.01f, 2f * DiffRadius + 0.02f);
                int each = d.Length * d.Length, best = 0, least = int.MaxValue;
                for (int s = 0; s < sides.Length; s++)
                {
                    int n = 0; for (int k = 0; k < each; k++) if (!float.IsInfinity(hit[s * each + k])) n++;
                    if (n < least) { least = n; best = s; }
                }
                return new Vector3(sides[best], y, z);
            }
            var pts = new List<Vector2>();
            foreach (float dz in new[] { -0.08f, 0f, 0.06f }) foreach (float dx in new[] { -0.08f, -0.04f, 0f, 0.04f, 0.08f }) pts.Add(new Vector2(dx, z + dz));
            var floor = BodyAbove(car, pts.ToArray(), y - 0.35f, 0.6f);
            for (int k = 0; k < pts.Count; k++)
                if (!float.IsInfinity(floor[k])) y = Mathf.Min(y, floor[k] - 0.008f - Mathf.Sqrt(Mathf.Max(0f, DiffRadius * DiffRadius - pts[k].x * pts[k].x)));
            return new Vector3(0f, y, z);
        }
    }
}
