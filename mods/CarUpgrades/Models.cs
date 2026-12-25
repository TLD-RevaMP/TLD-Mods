using System.Collections.Generic;
using UnityEngine;

namespace CarUpgrades
{
    /// The mod's own models: simple, closed meshes in plain colours, kept close to the game's own level of detail.
    /// Loose(): the item as it lies, is held or sits in its slot. TurboKit(): the plumbing a fitted turbo adds to its
    /// engine (charge pipe with couplers and clamps, hot side, downpipe, inlet filter, the hat on the carb).
    internal static class Models
    {
        static Material _discGrey, _alu, _iron, _rust, _rubber, _steel, _gold, _red, _blue, _dark, _black, _chrome, _lampOff;
        /// Every material is a tinted clone of a real material from the game's own cars/engines (GameMaterials.cs): its
        /// albedo, normal, metallic/gloss and occlusion maps stay on. The procedural meshes carry UVs for them.
        static void Mats(GameObject like)
        {
            if (_alu != null) return;
            GameMaterials.SetFallback(like);
            _alu = GameMaterials.Aluminium;
            _discGrey = GameMaterials.Disc;
            _iron = GameMaterials.CastIron;
            _rust = GameMaterials.RustyIron;
            _rubber = GameMaterials.Rubber;
            _steel = GameMaterials.Steel;
            _gold = GameMaterials.Gold;
            _red = GameMaterials.PaintRed;
            _blue = GameMaterials.PaintBlue;
            _dark = GameMaterials.Plastic;
            _black = GameMaterials.Black;
            _chrome = GameMaterials.Chrome;
            _lampOff = GameMaterials.LampOff;
        }

        static readonly Quaternion AlongZ = Quaternion.FromToRotation(Vector3.up, Vector3.forward), AlongX = Quaternion.FromToRotation(Vector3.up, Vector3.right), AlongMinusZ = Quaternion.FromToRotation(Vector3.up, Vector3.back);   // a lathe's +Y turned to +Z / +X / -Z
        /// The diff lock switch's lever: out of the face (+z) and up when on, down when off.
        internal static Quaternion Lever(bool on) => Quaternion.FromToRotation(Vector3.up, new Vector3(0f, on ? 0.5f : -0.5f, 0.87f));

        static GameObject P(Transform t, Mesh m, Material mat, Vector3 at, Quaternion? r = null, string n = "part") => Meshes.Part(t, m, mat, at, r ?? Quaternion.identity, n);

        internal static GameObject Loose(PartDef d, GameObject like)
        {
            Mats(like);
            var root = new GameObject("CupModel_" + d.Key); var t = root.transform;
            switch (d.Kind)
            {
                case Kind.RaceCarb: case Kind.Turbo: case Kind.Blower: Shapes(t, Intakes.Of(d.Id).Loose); break;
                case Kind.Coilover: Coilover(t); break;
                case Kind.Lsd: Diff(t, _alu, false); break;
                case Kind.Locker: Diff(t, _red, false); break;
                case Kind.SwitchLocker: Diff(t, _blue, true); break;
                case Kind.DiffSwitch: Switch(t); break;
                case Kind.BrakeSport: case Kind.BrakeRace:
                    // the kit as it lies: its two discs and two calipers side by side, clear of each other and of the ground
                    for (int i = 0; i < 2; i++) { var c = new GameObject("corner").transform; c.SetParent(t, false); c.localPosition = new Vector3(i == 0 ? -0.19f : 0.19f, 0.065f, 0f); BrakeCorner(c, d.Kind == Kind.BrakeRace); }
                    break;
            }
            return root;
        }

        /// A twin-choke downdraft race carburettor on a short spacer, with two velocity stacks side by side and clear of
        /// each other, both seated on the top plate. Origin: the manifold flange.
        static void RaceCarb(Transform t)
        {
            P(t, Meshes.Box(new Vector3(0.122f, 0.012f, 0.095f)), _dark, new Vector3(0, 0.006f, 0));                  // spacer
            P(t, Meshes.Box(new Vector3(0.118f, 0.055f, 0.085f)), _alu, new Vector3(0, 0.04f, 0));                     // body
            P(t, Meshes.Box(new Vector3(0.034f, 0.03f, 0.05f)), _alu, new Vector3(0.071f, 0.035f, 0.005f));            // float bowl
            P(t, Meshes.Cylinder(0.008f, 0.03f), _steel, new Vector3(-0.058f, 0.03f, 0.03f), AlongX);                 // throttle shaft end
            P(t, Meshes.Box(new Vector3(0.140f, 0.008f, 0.09f)), _alu, new Vector3(0, 0.071f, 0));                     // top plate
            foreach (var x in new[] { -0.034f, 0.034f }) Stack(t, new Vector3(x, 0.075f, 0));
        }

        /// A velocity stack: an open tube with a rolled, flared lip (outside up, inside back down), bore open.
        static void Stack(Transform t, Vector3 at) => StackAt(t, at, Quaternion.identity, 1f, _alu);

        static void StackAt(Transform host, Vector3 at, Quaternion turn, float scale, Material _alu)
        {
            var t = new GameObject("stack").transform; t.SetParent(host, false); t.localPosition = at; t.localRotation = turn; t.localScale = Vector3.one * scale; at = Vector3.zero;
            P(t, Meshes.Pipe(new List<Vector3> { Vector3.zero, new Vector3(0, 0.05f, 0) }, 0.018f, 0.0025f), _alu, at, null, "stack");
            P(t, Meshes.Lathe(new[] { new Vector2(0.018f, 0.05f), new Vector2(0.022f, 0.060f), new Vector2(0.026f, 0.069f), new Vector2(0.027f, 0.074f),
                new Vector2(0.024f, 0.075f), new Vector2(0.021f, 0.067f), new Vector2(0.016f, 0.052f) }, 24, caps: false), _alu, at, null, "stack lip");
        }

        /// The turbocharger unit; origin at its centre, shaft along +z (turbine at +z, compressor at -z).
        static void Turbo(Transform t)
        {
            var snailC = Meshes.Lathe(new[] { new Vector2(0.03f, -0.024f), new Vector2(0.058f, -0.026f), new Vector2(0.068f, -0.012f), new Vector2(0.068f, 0.012f), new Vector2(0.058f, 0.026f), new Vector2(0.034f, 0.028f) });
            var snailT = Meshes.Lathe(new[] { new Vector2(0.028f, -0.024f), new Vector2(0.054f, -0.026f), new Vector2(0.062f, -0.012f), new Vector2(0.062f, 0.012f), new Vector2(0.054f, 0.026f), new Vector2(0.03f, 0.028f) });
            P(t, snailC, _alu, new Vector3(0, 0, -0.045f), AlongZ, "compressor");
            P(t, snailT, _rust, new Vector3(0, 0, 0.045f), AlongZ, "turbine");
            P(t, Meshes.Cylinder(0.034f, 0.05f), _iron, new Vector3(0, 0, -0.025f), AlongZ, "bearing housing");
            // compressor outlet: tangential at the top, pointing up; turbine inlet flange underneath
            P(t, Meshes.Pipe(new List<Vector3> { new Vector3(0.045f, 0.03f, -0.045f), new Vector3(0.045f, 0.055f, -0.045f) }, 0.024f, closed: true), _alu, Vector3.zero, null, "outlet");
            P(t, Meshes.Box(new Vector3(0.06f, 0.01f, 0.05f)), _rust, new Vector3(0, -0.06f, 0.045f), null, "turbine flange");
            P(t, Meshes.Lathe(new[] { new Vector2(0.03f, 0f), new Vector2(0.032f, 0.03f), new Vector2(0.036f, 0.035f) }), _alu, new Vector3(0, 0, -0.072f), AlongMinusZ, "inlet");
        }

        /// What a fitted intake adds to its engine beside the item itself (pipes, manifold, belt), in the engine's space.
        internal static GameObject Kit(GameObject engine, Intake i)
        {
            Mats(engine);
            if (i.Kit.Count == 1 && i.Kit[0][0] == "ladaturbo") return TurboKit(engine);
            var root = new GameObject("CupTurboKit"); root.transform.SetParent(engine.transform, false);
            Shapes(root.transform, i.Kit); return root;
        }

        static Material Named(string n)
        {
            switch (n)
            {
                case "alu": return _alu; case "iron": return _iron; case "rust": return _rust; case "rubber": return _rubber; case "steel": return _steel;
                case "gold": return _gold; case "red": return _red; case "blue": return _blue; case "plastic": return _dark; case "black": return _black; case "chrome": return _chrome;
            }
            throw new System.FormatException("no material " + n);
        }

        static Quaternion Axis(string a)
        {
            switch (a)
            {
                case "x": return AlongX; case "z": return AlongZ; case "-z": return AlongMinusZ; case "y": return Quaternion.identity;
                case "-x": return Quaternion.FromToRotation(Vector3.up, Vector3.left); case "-y": return Quaternion.Euler(180f, 0f, 0f);
            }
            return a.Split(',').Length == 3 ? Quaternion.FromToRotation(Vector3.up, Intakes.V(a).normalized) : throw new System.FormatException("no axis " + a);
        }

        /// The shapes of intakes.txt.
        static void Shapes(Transform t, List<string[]> rows)
        {
            foreach (var a in rows)
            {
                float N(int i) => Intakes.F(a[i]); Vector3 V3(int i) => Intakes.V(a, i);
                switch (a[0])
                {
                    case "box": P(t, Meshes.Box(V3(5)), Named(a[1]), V3(2), a.Length > 8 ? Quaternion.Euler(V3(8)) : (Quaternion?)null, "box"); break;
                    case "wedge": P(t, Meshes.Wedge(N(5), N(6), N(7), N(8), N(9)), Named(a[1]), V3(2), a.Length > 10 ? Quaternion.Euler(V3(10)) : (Quaternion?)null, "wedge"); break;
                    case "cyl": P(t, Meshes.Cylinder(N(6), N(7), a.Length > 8 ? int.Parse(a[8]) : 20), Named(a[1]), V3(2), Axis(a[5]), "cyl"); break;
                    case "lathe": P(t, Meshes.Lathe(System.Array.ConvertAll(Tail(a, 6), s => { var p = s.Split(','); return new Vector2(Intakes.F(p[0]), Intakes.F(p[1])); })), Named(a[1]), V3(2), Axis(a[5]), "lathe"); break;
                    case "pipe": case "tube":
                        P(t, Meshes.Pipe(Meshes.Route(System.Array.ConvertAll(Tail(a, 4), Intakes.V), N(3)), N(2), Mathf.Min(0.004f, N(2) * 0.3f), 14, a[0] == "pipe"), Named(a[1]), Vector3.zero, null, a[0]); break;
                    case "coupler": Coupler(t, V3(1), Intakes.V(a[4]), N(5)); break;
                    case "clamp": P(t, Meshes.Ring(N(5), 0.008f), _steel, V3(1), Axis(a[4]), "clamp"); break;
                    case "ribs":   // ribs mat  centre xyz  size xyz of one rib  axis  count  spacing
                        for (int i = 0; i < int.Parse(a[9]); i++) { var d = a[8] == "x" ? Vector3.right : a[8] == "y" ? Vector3.up : Vector3.forward; P(t, Meshes.Box(V3(5)), Named(a[1]), V3(2) + d * ((i - (int.Parse(a[9]) - 1) * 0.5f) * N(10)), null, "rib"); }
                        break;
                    case "belt": P(t, Meshes.Belt(N(5), N(6), N(7), N(8), N(9), N(10), N(11)), Named(a[1]), V3(2), null, "belt"); break;   // belt mat xyz  x1 y1 r1  x2 y2 r2  width
                    case "stack": StackAt(t, V3(1), Axis(a[4]), a.Length > 5 ? N(5) : 1f, a.Length > 6 ? Named(a[6]) : _alu); break;
                    case "racecarb": At(t, V3(1), a.Length > 4 ? V3(4) : Vector3.zero, a.Length > 7 ? N(7) : 1f, RaceCarb); break;
                    case "turbo": At(t, V3(1), a.Length > 4 ? V3(4) : Vector3.zero, a.Length > 7 ? N(7) : 1f, Turbo); break;
                    default: throw new System.FormatException("no shape " + a[0]);
                }
            }
        }

        static string[] Tail(string[] a, int from) { var o = new string[a.Length - from]; System.Array.Copy(a, from, o, 0, o.Length); return o; }
        static void At(Transform t, Vector3 at, Vector3 turn, float scale, System.Action<Transform> build)
        {
            var g = new GameObject("unit").transform; g.SetParent(t, false); g.localPosition = at; g.localRotation = Quaternion.Euler(turn); g.localScale = Vector3.one * scale; build(g);
        }

        /// The plumbing a fitted turbo adds, in the engine's space (Geometry: the routes clear the car and the engine).
        internal static GameObject TurboKit(GameObject engine)
        {
            Mats(engine);
            var root = new GameObject("CupTurboKit"); var t = root.transform; t.SetParent(engine.transform, false);
            // charge pipe: aluminium, 48 mm, bends of 6 cm radius, silicone couplers with clamps at the joints
            var charge = Meshes.Route(Geometry.Charge, 0.06f);
            int cut = charge.Count / 2;
            P(t, Meshes.Pipe(charge.GetRange(0, cut + 1), 0.024f, closed: true), _alu, Vector3.zero, null, "charge pipe A");
            P(t, Meshes.Pipe(charge.GetRange(cut, charge.Count - cut), 0.024f, closed: true), _alu, Vector3.zero, null, "charge pipe B");
            Coupler(t, charge[0], charge[1] - charge[0], 0.024f);
            Coupler(t, charge[cut], charge[cut + 1] - charge[cut - 1], 0.024f);
            Coupler(t, charge[charge.Count - 1], charge[charge.Count - 1] - charge[charge.Count - 2], 0.024f);
            // the blow-through hat on the stock carb (where the air cleaner was) with its inlet facing forward
            P(t, Meshes.Cylinder(0.075f, 0.05f), _alu, Geometry.HatAt, null, "carb hat");
            P(t, Meshes.Cylinder(0.079f, 0.008f), _alu, Geometry.HatAt + new Vector3(0, 0.002f, 0), null, "hat flange");
            P(t, Meshes.Cylinder(0.012f, 0.012f), _steel, Geometry.HatAt + new Vector3(0, 0.05f, 0), null, "hat nut");
            // hot side: cast iron from the manifold to the turbine, and the downpipe under the car
            P(t, Meshes.Pipe(Meshes.Route(Geometry.Hot, 0.04f), 0.02f, 0.004f, 12, closed: true), _rust, Vector3.zero, null, "hot pipe");
            P(t, Meshes.Box(new Vector3(0.012f, 0.07f, 0.07f)), _rust, Geometry.Hot[0], null, "manifold flange");
            P(t, Meshes.Pipe(Meshes.Route(Geometry.Down, 0.06f), 0.024f, closed: true), _rust, Vector3.zero, null, "downpipe");
            // the air filter on the compressor inlet: a small drum, not a cone
            P(t, Meshes.Pipe(new List<Vector3> { Geometry.Comp + new Vector3(0, 0, -0.04f), Geometry.FilterAt + new Vector3(0, 0, 0.03f) }, 0.031f, 0.004f, 14, closed: true), _rubber, Vector3.zero, null, "filter neck");
            P(t, Meshes.Cylinder(0.045f, 0.055f), _black, Geometry.FilterAt + new Vector3(0, 0, 0.0275f), AlongMinusZ, "filter");
            P(t, Meshes.Cylinder(0.047f, 0.006f), _chrome, Geometry.FilterAt + new Vector3(0, 0, -0.024f), AlongMinusZ, "filter cap");
            return root;
        }

        /// A silicone coupler (black sleeve) with a steel clamp at each end, round a pipe of radius r at p along dir.
        static void Coupler(Transform t, Vector3 p, Vector3 dir, float r)
        {
            var q = Quaternion.FromToRotation(Vector3.up, dir.normalized);
            P(t, Meshes.Cylinder(r + 0.004f, 0.05f), _rubber, p - q * Vector3.up * 0.025f, q, "coupler");
            P(t, Meshes.Ring(r + 0.007f, 0.008f), _steel, p - q * Vector3.up * 0.015f, q, "clamp");
            P(t, Meshes.Ring(r + 0.007f, 0.008f), _steel, p + q * Vector3.up * 0.015f, q, "clamp");
        }

        /// A coilover, upright; origin at its middle (lower eye at -0.17, top mount at +0.17).
        static void Coilover(Transform t)
        {
            P(t, Meshes.Cylinder(0.022f, 0.21f), _gold, new Vector3(0, -0.17f, 0), null, "damper body");
            P(t, Meshes.Cylinder(0.009f, 0.13f), _chrome, new Vector3(0, 0.04f, 0), null, "shaft");
            P(t, Meshes.Helix(0.042f, 0.0065f, -0.07f, 0.15f, 6), _red, Vector3.zero, null, "spring");
            P(t, Meshes.Cylinder(0.047f, 0.016f), _black, new Vector3(0, -0.085f, 0), null, "adjuster ring");
            P(t, Meshes.Cylinder(0.05f, 0.012f), _black, new Vector3(0, 0.152f, 0), null, "top mount");
            P(t, Meshes.Cylinder(0.016f, 0.04f), _gold, new Vector3(-0.02f, -0.17f, 0), AlongX, "lower eye");
        }

        /// A coilover's top mount at the strut top in the engine bay: a gold plate with the black adjuster on it.
        /// A single big electric radiator fan for the race core: a shroud ring, a hub and five blades on a child named
        /// "blades" (turned while the engine runs). Axis +y, origin at the fan's back.
        internal static GameObject ElectricFan(GameObject like, float r)
        {
            Mats(like);
            var root = new GameObject("CupFanE"); var t = root.transform;
            P(t, Meshes.Ring(r, 0.035f), _dark, new Vector3(0, 0.0175f, 0), null, "shroud");
            var blades = new GameObject("blades").transform; blades.SetParent(t, false); blades.localPosition = new Vector3(0, 0.02f, 0);
            P(blades, Meshes.Cylinder(r * 0.22f, 0.03f), _dark, new Vector3(0, -0.012f, 0), null, "hub");
            for (int i = 0; i < 5; i++)
                P(blades, Meshes.Box(new Vector3(r * 0.24f, 0.004f, r * 0.62f)), _dark, Quaternion.Euler(0, i * 72f, 0) * new Vector3(0, 0, r * 0.5f), Quaternion.Euler(0, i * 72f, 0) * Quaternion.Euler(0, 0, 28f), "blade");
            for (int i = 0; i < 3; i++)   // three struts holding the motor in the shroud
                P(t, Meshes.Box(new Vector3(0.008f, 0.008f, r * 0.85f)), _dark, Quaternion.Euler(0, 30f + i * 120f, 0) * new Vector3(0, 0.004f, r * 0.55f), Quaternion.Euler(0, 30f + i * 120f, 0), "strut");
            return root;
        }

        /// Rally tyre lugs: two staggered rows of rubber blocks round a tyre whose mesh has bounds `lb` (the axle is the
        /// thinnest axis). Origin at the mesh centre.
        internal static GameObject Lugs(GameObject like, Bounds lb)
        {
            Mats(like);
            Vector3 s = lb.size; int ax = s.x < s.y && s.x < s.z ? 0 : s.y < s.z ? 1 : 2;
            float width = s[ax], radius = Mathf.Max(s[(ax + 1) % 3], s[(ax + 2) % 3]) * 0.5f;
            var block = Meshes.Box(new Vector3(width * 0.42f, 0.026f, 0.05f));
            var root = new GameObject("CupLugs"); var t = root.transform;
            var axis = ax == 0 ? Vector3.right : ax == 1 ? Vector3.up : Vector3.forward;
            var perp = ax == 1 ? Vector3.right : Vector3.up;
            int count = 22;
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < count; i++)
                {
                    var dir = Quaternion.AngleAxis((i + row * 0.5f) * 360f / count, axis) * perp;
                    P(t, block, _rubber, dir * (radius - 0.004f) + axis * (row == 0 ? -1 : 1) * width * 0.22f, Quaternion.LookRotation(Vector3.Cross(axis, dir), dir), "lug");
                }
            return root;
        }

        /// One corner of a brake kit, axis +y = the axle (outboard): a vented disc (the race one cross-drilled), and a
        /// thick arc caliper wrapping the disc's edge (blue for Sport, red for Race, decision 3) with its two halves, bridge,
        /// piston bosses and bolts. Returns (disc, caliper).
        internal static (Transform Disc, Transform Caliper) BrakeCorner(Transform t, bool race)
        {
            var disc = new GameObject("disc").transform; disc.SetParent(t, false);
            P(disc, Meshes.Cylinder(0.15f, 0.022f), _discGrey, new Vector3(0, -0.011f, 0), null, "rotor");   // larger than the game's hubs, light and matte: it sits in the arch's shade
            P(disc, Meshes.Cylinder(0.06f, 0.04f), _dark, new Vector3(0, -0.01f, 0), null, "hat");
            if (race)
                for (int ring = 0; ring < 2; ring++)
                    for (int i = 0; i < 12; i++)
                        P(disc, Meshes.Cylinder(0.007f, 0.024f), _black, Quaternion.Euler(0, i * 30f + ring * 15f, 0) * new Vector3(0, -0.012f, 0.095f + ring * 0.03f), null, "hole");
            var cal = new GameObject("caliper").transform; cal.SetParent(t, false);
            cal.localRotation = Quaternion.Euler(0, 40f, 0);   // over the front-top of the disc (in view from the front quarter)
            var col = race ? _red : _blue;
            // two caliper halves straddling the disc edge, wrapping a 70 degree arc, joined by a bridge over the rim
            P(cal, Meshes.Arc(0.088f, 0.172f, 0.013f, 0.040f, -35f, 35f, 18), col, Vector3.zero, null, "body out");
            P(cal, Meshes.Arc(0.088f, 0.172f, -0.040f, -0.013f, -35f, 35f, 18), col, Vector3.zero, null, "body in");
            P(cal, Meshes.Arc(0.145f, 0.178f, -0.034f, 0.034f, -23f, 23f, 14), col, Vector3.zero, null, "bridge");
            // two piston housings on the outboard face, with their steel caps
            foreach (var ang in new[] { -15f, 15f })
            {
                var d = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad), 0f, Mathf.Cos(ang * Mathf.Deg2Rad));
                P(cal, Meshes.Cylinder(0.023f, 0.014f), col, d * 0.128f + Vector3.up * 0.040f, null, "piston boss");
                P(cal, Meshes.Cylinder(0.013f, 0.005f), _steel, d * 0.128f + Vector3.up * 0.054f, null, "piston");
            }
            // four caliper bolts on the outboard face
            foreach (var ang in new[] { -31f, 31f })
                foreach (var r in new[] { 0.118f, 0.156f })
                {
                    var d = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad), 0f, Mathf.Cos(ang * Mathf.Deg2Rad));
                    P(cal, Meshes.Cylinder(0.0075f, 0.009f), _steel, d * r + Vector3.up * 0.040f, null, "bolt");
                }
            return (disc, cal);
        }

        internal static GameObject TopMount(GameObject like)
        {
            Mats(like);
            var root = new GameObject("CupTopMount"); var t = root.transform;
            P(t, Meshes.Cylinder(0.05f, 0.025f), _rubber, new Vector3(0, -0.024f, 0), null, "seat");   // rubber seat: fills the body's curve under the plate
            P(t, Meshes.Cylinder(0.052f, 0.01f), _gold, Vector3.zero, null, "plate");
            P(t, Meshes.Cylinder(0.026f, 0.028f), _black, new Vector3(0, 0.01f, 0), null, "adjuster");
            for (int i = 0; i < 3; i++) P(t, Meshes.Cylinder(0.005f, 0.008f), _steel, Quaternion.Euler(0, i * 120f, 0) * new Vector3(0.04f, 0.01f, 0), null, "bolt");
            return root;
        }

        /// A rear axle differential: the housing with its axle tube stubs, the cover in the kind's colour; the switchable
        /// one with its air actuator in front, beside the pinion (nothing on top: the car's floor is there). Origin at the housing's centre, axle along x, pinion toward +z.
        static void Diff(Transform root, Material cover, bool actuator)
        {
            var t = new GameObject("housing").transform; t.SetParent(root, false); t.localScale = Vector3.one * Geometry.DiffScale;
            // profile runs bottom to top so the lathe's outward normals are right (the old reversed profile was inside out)
            P(t, Meshes.Lathe(new[] { new Vector2(0.0f, -0.075f), new Vector2(0.09f, -0.07f), new Vector2(0.105f, -0.04f), new Vector2(0.10f, 0.0f), new Vector2(0.05f, 0.06f), new Vector2(0.03f, 0.10f) }), _iron, Vector3.zero, AlongZ, "housing");
            P(t, Meshes.Cylinder(0.034f, 0.2f), _iron, new Vector3(0.09f, 0, 0), AlongX, "axle tube R");
            P(t, Meshes.Cylinder(0.034f, 0.2f), _iron, new Vector3(-0.29f, 0, 0), AlongX, "axle tube L");
            P(t, Meshes.Cylinder(0.025f, 0.05f), _iron, new Vector3(0, 0, 0.07f), AlongZ, "pinion neck");
            P(t, Meshes.Cylinder(0.098f, 0.012f), cover, new Vector3(0, 0, -0.1f), AlongZ, "cover");
            for (int i = -2; i <= 2; i++) P(t, Meshes.Box(new Vector3(0.012f, 0.14f - Mathf.Abs(i) * 0.03f, 0.012f)), cover, new Vector3(i * 0.03f, 0, -0.098f), null, "fin");
            if (actuator)
            {
                P(t, Meshes.Box(new Vector3(0.05f, 0.04f, 0.04f)), _black, new Vector3(0.055f, 0.045f, 0.065f), null, "actuator");
                P(t, Meshes.Pipe(new List<Vector3> { new Vector3(0.075f, 0.045f, 0.07f), new Vector3(0.115f, 0.06f, 0.095f) }, 0.004f, 0f, 6, closed: true), _rubber, Vector3.zero, null, "air line");
            }
        }

        // ---- what joins the parts to the car (Links.cs). Everything 1 m long along +y where it gets stretched.
        static Mesh _mShaft, _mBoot, _mArm, _mProp, _mCase;
        static Transform Piece(Transform t, string n) { var p = new GameObject(n).transform; p.SetParent(t, false); return p; }

        /// A drive shaft: [0] the bar (stretched), [1] and [2] the ribbed rubber boots at the differential and at the hub.
        internal static GameObject DriveShaft(GameObject car, out Transform[] s)
        {
            Mats(car); var root = Piece(car.transform, "CupLinkShaft"); s = new Transform[3];
            if (_mShaft == null) _mShaft = Meshes.Cylinder(0.0135f, 1f, 12);
            if (_mBoot == null) _mBoot = Meshes.Lathe(new[] { new Vector2(0f, -0.02f), new Vector2(0.036f, -0.02f), new Vector2(0.036f, 0.018f), new Vector2(0.030f, 0.022f), new Vector2(0.033f, 0.030f), new Vector2(0.025f, 0.036f), new Vector2(0.028f, 0.044f), new Vector2(0.020f, 0.050f), new Vector2(0.022f, 0.057f), new Vector2(0.016f, 0.064f), new Vector2(0f, 0.066f) }, 16);
            s[0] = P(root, _mShaft, _steel, Vector3.zero, null, "CupLink bar").transform;
            for (int i = 1; i < 3; i++) { s[i] = Piece(root, "CupLink joint"); P(s[i], _mBoot, _rubber, Vector3.zero, null, "CupLink boot"); P(s[i], Meshes.Cylinder(0.018f, 0.007f, 12), _steel, new Vector3(0f, 0.058f, 0f), null, "CupLink clamp"); }
            return root.gameObject;
        }

        /// A wheel's arm: [0] the knuckle at the hub, [1] hub to spring, [2] spring to body (both stretched), [3] the spring's
        /// fork (or a plain bolt where no drive shaft passes); the bracket under the floor stands still.
        internal static GameObject Arm(GameObject car, Vector3 pivot, float floor, bool fork, out Transform[] a)
        {
            Mats(car); var root = Piece(car.transform, "CupLinkArm"); a = new Transform[4];
            if (_mArm == null) _mArm = Meshes.Cylinder(0.015f, 1f, 12);
            a[0] = Piece(root, "CupLink knuckle"); P(a[0], Meshes.Box(new Vector3(0.026f, 0.085f, 0.05f)), _iron, new Vector3(0f, -0.022f, 0f), null, "CupLink knuckle");
            a[1] = P(root, _mArm, _black, Vector3.zero, null, "CupLink arm").transform; a[2] = P(root, _mArm, _black, Vector3.zero, null, "CupLink arm").transform;
            a[3] = Piece(root, "CupLink fork"); P(a[3], Meshes.Cylinder(0.022f, 0.036f, 14), _black, new Vector3(0f, -0.018f, 0f), null, "CupLink bush");
            if (fork)
            {
                float h = CupLinks.ArmDrop + CupLinks.ForkRise;
                foreach (float z in new[] { -0.029f, 0.029f }) P(a[3], Meshes.Box(new Vector3(0.022f, h + 0.012f, 0.009f)), _black, new Vector3(0f, h * 0.5f, z), null, "CupLink fork leg");
                P(a[3], Meshes.Cylinder(0.007f, 0.074f, 10), _steel, new Vector3(0f, h, -0.037f), AlongZ, "CupLink fork bolt"); P(a[3], Meshes.Box(new Vector3(0.022f, 0.009f, 0.067f)), _black, new Vector3(0f, 0.002f, 0f), null, "CupLink fork foot");
            }
            else P(a[3], Meshes.Box(new Vector3(0.022f, CupLinks.ArmDrop + 0.01f, 0.03f)), _black, new Vector3(0f, CupLinks.ArmDrop * 0.5f, 0f), null, "CupLink bolt");
            float up = Mathf.Max(0.02f, floor - pivot.y);
            P(root, Meshes.Cylinder(0.021f, 0.05f, 14), _rubber, pivot - Vector3.right * 0.025f, AlongX, "CupLink bush");
            foreach (float x in new[] { -0.03f, 0.03f }) P(root, Meshes.Box(new Vector3(0.006f, up + 0.022f, 0.05f)), _black, pivot + new Vector3(x, (up - 0.022f) * 0.5f, 0f), null, "CupLink bracket");
            P(root, Meshes.Box(new Vector3(0.11f, 0.006f, 0.08f)), _black, pivot + new Vector3(0f, up - 0.003f, 0f), null, "CupLink plate");
            return root.gameObject;
        }

        /// The differential's mount: a strap round each axle tube, up to a plate under the floor.
        internal static GameObject DiffMount(GameObject car, Vector3 at, float floorL, float floorR)
        {
            Mats(car); var root = Piece(car.transform, "CupLinkMount");
            foreach (float x in new[] { -0.17f, 0.17f })
            {
                float f = x < 0f ? floorL : floorR; if (float.IsInfinity(f)) continue;
                float up = f - at.y; var c = at + new Vector3(x, 0f, 0f);
                P(root, Meshes.Cylinder(0.034f, 0.03f, 16), _black, c - Vector3.right * 0.015f, AlongX, "CupLink strap");
                P(root, Meshes.Box(new Vector3(0.028f, up, 0.04f)), _black, c + Vector3.up * (up * 0.5f), null, "CupLink hanger");
                P(root, Meshes.Box(new Vector3(0.07f, 0.006f, 0.11f)), _black, c + Vector3.up * (up - 0.003f), null, "CupLink plate");
                foreach (float z in new[] { -0.042f, 0.042f }) P(root, Meshes.Cylinder(0.008f, 0.007f, 6), _steel, c + new Vector3(0f, up - 0.012f, z), null, "CupLink bolt");
            }
            return root.gameObject;
        }

        /// From the differential to the engine: a casing (engine next to it), or a shaft to a bearing under the floor and on.
        internal static GameObject Prop(GameObject car, bool casing, bool shaft, bool toEngine, Vector3 mid, float floor, out Transform cas, out Transform p1, out Transform p2)
        {
            Mats(car); var root = Piece(car.transform, "CupLinkProp"); cas = p1 = p2 = null;
            if (casing)
            {
                if (_mCase == null) _mCase = Meshes.Lathe(new[] { new Vector2(0f, 0f), new Vector2(0.050f, 0f), new Vector2(0.054f, 0.25f), new Vector2(0.066f, 0.55f), new Vector2(0.074f, 1f), new Vector2(0f, 1f) }, 20);
                cas = P(root, _mCase, _iron, Vector3.zero, null, "CupLink casing").transform;
            }
            if (!shaft) return root.gameObject;
            if (_mProp == null) _mProp = Meshes.Cylinder(0.024f, 1f, 16);
            p1 = P(root, _mProp, _iron, Vector3.zero, null, "CupLink prop").transform; if (toEngine) p2 = P(root, _mProp, _iron, Vector3.zero, null, "CupLink prop").transform;
            float up = Mathf.Max(0.03f, floor - mid.y);
            P(root, Meshes.Cylinder(0.038f, 0.034f, 18), _rubber, mid - Vector3.forward * 0.017f, AlongZ, "CupLink bearing");
            foreach (float x in new[] { -0.043f, 0.043f }) P(root, Meshes.Box(new Vector3(0.008f, up + 0.02f, 0.03f)), _black, mid + new Vector3(x, (up - 0.02f) * 0.5f, 0f), null, "CupLink bracket");
            P(root, Meshes.Box(new Vector3(0.094f, 0.008f, 0.03f)), _black, mid + new Vector3(0f, -0.036f, 0f), null, "CupLink bracket"); P(root, Meshes.Box(new Vector3(0.15f, 0.006f, 0.05f)), _black, mid + new Vector3(0f, up - 0.003f, 0f), null, "CupLink plate");
            return root.gameObject;
        }

        /// A diff lock switch: a small dark panel with a toggle and a lamp. Origin at the back of the panel.
        static void Switch(Transform t)
        {
            P(t, Meshes.Box(new Vector3(0.075f, 0.045f, 0.014f)), _dark, new Vector3(0, 0, 0.007f), null, "panel");
            P(t, Meshes.Box(new Vector3(0.06f, 0.008f, 0.002f)), _steel, new Vector3(0, -0.015f, 0.0145f), null, "label strip");
            P(t, Meshes.Box(new Vector3(0.016f, 0.016f, 0.004f)), _chrome, new Vector3(-0.015f, 0.004f, 0.016f), null, "sw plate");
            var lever = P(t, Meshes.Cylinder(0.0045f, 0.028f), _chrome, new Vector3(-0.015f, 0.004f, 0.017f), Lever(false), "toggle");
            lever.AddComponent<CupToggleLever>();
            P(t, Meshes.Box(new Vector3(0.02f, 0.02f, 0.004f)), _chrome, new Vector3(0.018f, 0.004f, 0.016f), null, "sw lens ring");
            P(t, Meshes.Box(new Vector3(0.014f, 0.014f, 0.006f)), _lampOff, new Vector3(0.018f, 0.004f, 0.019f), null, "sw lens");
        }
    }

    /// Marks the switch's lever (it is turned to show on/off).
    public sealed class CupToggleLever : MonoBehaviour { }
}
