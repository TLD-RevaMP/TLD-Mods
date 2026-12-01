using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using V = CarEditor.CarWheels.Value;

namespace CarEditor
{
    /// What a tab shows, as rows: the game-style panel (GameUi) and the plain fallback (Panel's IMGUI) draw the same rows.
    /// Each row reads its value live (Get) and changes the car through the same calls (Set), so what another player
    /// changes shows as it arrives.
    internal abstract class Item { }

    /// A section title, with a Stock button when Stock is given.
    internal sealed class HeadItem : Item { public string Text; public Action Stock; public Func<bool> StockOn; public string StockLabel = "Stock"; }

    /// A line of text: a label, or a warning (orange) when the panel can't do something here.
    internal sealed class TextItem : Item { public Func<string> Text; public bool Warn; }

    /// label, -/+ (one Step), a slider (snapped to 1/Snap), the value as a number to type over, its unit, and Stock when
    /// Reset is given. The number shown (and typed) is the value times Shown (metres shown as cm: 100).
    internal sealed class SlideItem : Item
    {
        public string Label; public Func<float> Get; public float Min, Max, Step, Snap = 100f;
        public float Shown = 1f; public string Unit = ""; public int Decimals = 2;
        public Action<float> Set; public Action Reset; public Func<bool> Changed;

        public string Number(float v) => (v * Shown).ToString("F" + Decimals, CultureInfo.InvariantCulture);
        public string Text(float v) => Number(v) + (Unit.Length > 0 ? " " + Unit : "");

        /// A typed number (a comma counts as the decimal point; a unit typed after it is ignored), in the value's own units.
        public bool Parse(string s, out float v)
        {
            v = 0f;
            if (s == null) return false;
            s = s.Trim().Replace(',', '.');
            int end = 0;
            while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.' || s[end] == '-' || s[end] == '+')) end++;
            if (!float.TryParse(s.Substring(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out float shown) || float.IsNaN(shown) || float.IsInfinity(shown)) return false;
            v = shown / Shown;
            return true;
        }
    }

    /// Buttons that are on or off (an axle's roles, an on/off engine value).
    internal sealed class FlagsItem : Item { public string[] Labels; public Func<int, bool> Get; public Action<int, bool> Set; }

    /// A row of plain buttons.
    internal sealed class ButtonsItem : Item { public string[] Labels; public Action[] Do; public Func<int, bool> On; public bool Green; }

    internal static class Tabs
    {
        internal static readonly string[] Names = { "Wheels", "Axles", "Engine", "Car" };

        /// The rows of a tab for a car. Built again when the tab's shape changes (Signature).
        internal static List<Item> Build(Panel.Tab tab, carscript car)
        {
            var l = new List<Item>();
            switch (tab)
            {
                case Panel.Tab.Wheels: Wheels(l, car); break;
                case Panel.Tab.Axles: Axles_(l, car); break;
                case Panel.Tab.Engine: Engine(l, car); break;
                default: Car(l, car); break;
            }
            return l;
        }

        /// What decides a tab's rows: a change rebuilds them (an axle added, the engine taken out, Each wheel opened).
        internal static string Signature(Panel.Tab tab, carscript car)
        {
            var cw = CarWheels.Of(car);
            switch (tab)
            {
                case Panel.Tab.Wheels: return "w" + cw.Wheels.Count + Panel.EachWheel;
                case Panel.Tab.Axles:
                    if (!Revamp.HasObjectData) return "a" + cw.AxleNames.Length;
                    var axles = Data.Car(car).Axles;
                    var sb = new System.Text.StringBuilder("a" + cw.AxleNames.Length + "/");
                    foreach (var x in axles) sb.Append((x.Roles & Roles.Removed) != 0 ? '-' : '+');
                    return sb.ToString();
                case Panel.Tab.Engine: var e = Data.EngineOf(car); return "e" + (e != null ? e.GetInstanceID() : 0);
                default: return "c" + (car.gears != null ? car.gears.Length : 0);
            }
        }

        // ------------------------------------------------------------------ wheels

        private static SlideItem Cm(string label, Func<float> get, float min, float max, bool absolute, Action<float> set) => new SlideItem
        {
            Label = label, Get = get, Min = min, Max = max, Step = 0.01f, Snap = 200f, Shown = 100f, Unit = "cm", Decimals = 1,
            Set = x => set(absolute ? Mathf.Max(0f, x) : x)
        };

        private static float TravelMax(CarWheels cw) => Mathf.Max(0.8f, cw.Wheels.Count > 0 ? cw.Wheels.Max(w => w.StockSus) * 2.5f : 0f);

        private static void Wheels(List<Item> l, carscript car)
        {
            var cw = CarWheels.Of(car);
            for (int a = 0; a < cw.AxleNames.Length; a++)
            {
                int axle = a;
                l.Add(new HeadItem { Text = cw.AxleNames[a], Stock = () => cw.Reset(axle), StockOn = () => !cw.IsStock(axle) });
                if (cw.HasWidth(a)) l.Add(Cm("Track width", () => cw.GetAxle(axle, V.Width), -0.4f, 0.8f, false, v => cw.SetAxle(axle, V.Width, v)));
                l.Add(Cm("Ride height", () => cw.GetAxle(axle, V.Height), -0.3f, 0.3f, false, v => cw.SetAxle(axle, V.Height, v)));
                l.Add(Cm("Forward", () => cw.GetAxle(axle, V.Forward), -0.6f, 0.6f, false, v => cw.SetAxle(axle, V.Forward, v)));
                l.Add(Cm("Suspension", () => cw.GetAxle(axle, V.Travel), 0f, TravelMax(cw), true, v => cw.SetAxle(axle, V.Travel, v)));
            }
            l.Add(new ButtonsItem { Labels = new[] { Panel.EachWheel ? "Hide each wheel" : "Each wheel", "All stock" },
                                    Do = new Action[] { () => Panel.EachWheel = !Panel.EachWheel, () => cw.Reset() },
                                    On = i => i == 0 || !cw.IsStock() });
            if (Panel.EachWheel)
                foreach (var w in cw.Wheels)
                {
                    var wheel = w;
                    l.Add(new HeadItem { Text = char.ToUpperInvariant(w.Label[0]) + w.Label.Substring(1) });
                    if (w.Side != 0) l.Add(Cm("Out", () => cw.Get(wheel, V.Width), -0.2f, 0.4f, false, v => cw.Set(wheel, V.Width, v)));
                    l.Add(Cm("Ride height", () => cw.Get(wheel, V.Height), -0.3f, 0.3f, false, v => cw.Set(wheel, V.Height, v)));
                    l.Add(Cm("Forward", () => cw.Get(wheel, V.Forward), -0.6f, 0.6f, false, v => cw.Set(wheel, V.Forward, v)));
                    l.Add(Cm("Suspension", () => cw.Get(wheel, V.Travel), 0f, TravelMax(cw), true, v => cw.Set(wheel, V.Travel, v)));
                }
        }

        // ------------------------------------------------------------------ axles

        private static readonly string[] RoleLabels = { "Steers", "Steers opposite", "Powered", "Brakes", "Handbrake" };
        private static readonly byte[] RoleBits = { Roles.Steer, Roles.InvSteer, Roles.Driven, Roles.Brake, Roles.HandBrake };

        private static FlagsItem RoleFlags(Func<byte> get, Action<byte> set) => new FlagsItem
        {
            Labels = RoleLabels,
            Get = i => (get() & RoleBits[i]) != 0,
            Set = (i, on) => set((byte)(on ? get() | RoleBits[i] : get() & ~RoleBits[i]))
        };

        private static void Axles_(List<Item> l, carscript car)
        {
            var cw = CarWheels.Of(car);
            for (int a = 0; a < cw.AxleNames.Length; a++)
            {
                var ws = cw.OnAxle(a).ToList();
                if (ws.Count == 0) continue;
                l.Add(new HeadItem { Text = cw.AxleNames[a] });
                l.Add(RoleFlags(() => Axles.RolesOf(car, ws[0].W), nr =>
                {
                    foreach (var w in ws) Axles.SetRoles(car, w.W, nr);   // the car's own lists: RevaMP's car tuning syncs and saves them
                    Axles.SyncDrivenSlots(car);
                }));
            }
            if (!Revamp.HasObjectData)
            {
                l.Add(new TextItem { Warn = true, Text = () => Revamp.Found ? "Adding axles needs a newer TLD Revamp." : "Adding axles needs TLD Revamp." });
                return;
            }
            var spec = Data.Car(car);
            float minZ = cw.Wheels.Min(w => car.transform.InverseTransformPoint(w.W.transform.position).z);
            float maxZ = cw.Wheels.Max(w => car.transform.InverseTransformPoint(w.W.transform.position).z);
            int shown = 0;
            for (int i = 0; i < spec.Axles.Count; i++)
            {
                if ((spec.Axles[i].Roles & Roles.Removed) != 0) continue;   // a removed one keeps its place (its slots), unseen
                int idx = i;
                AxleSpec A() => idx < spec.Axles.Count ? spec.Axles[idx] : new AxleSpec();
                l.Add(new HeadItem { Text = "Added axle " + (++shown), Stock = () => Panel.RemoveAxle(car, spec, idx), StockLabel = "Remove" });
                l.Add(RoleFlags(() => A().Roles, nr => { A().Roles = nr; Changed(car, spec); }));
                l.Add(new SlideItem { Label = "Position", Get = () => A().Z, Min = minZ - 5f, Max = maxZ + 1f, Step = 0.01f, Unit = "m", Set = v => { A().Z = v; Changed(car, spec); } });
                l.Add(new SlideItem { Label = "Height", Get = () => A().Y, Min = -1.5f, Max = 1.5f, Step = 0.01f, Snap = 200f, Unit = "m", Set = v => { A().Y = v; Changed(car, spec); } });
                l.Add(new SlideItem { Label = "Track width", Get = () => A().Half * 2f, Min = 0f, Max = 3.5f, Step = 0.01f, Snap = 200f, Unit = "m", Set = v => { A().Half = Mathf.Max(0f, v / 2f); Changed(car, spec); } });
                l.Add(new SlideItem { Label = "Suspension", Get = () => A().Sus, Min = 0f, Max = 1f, Step = 0.01f, Snap = 200f, Shown = 100f, Unit = "cm", Decimals = 1, Set = v => { A().Sus = Mathf.Max(0f, v); Changed(car, spec); } });
            }
            int rear = cw.AxleNames.Length - 1;
            l.Add(new ButtonsItem
            {
                Labels = new[] { "+ Turning", "+ Dead", "+ Powered" }, Green = true,
                Do = new Action[] { () => Panel.AddAxle(car, spec, Roles.Steer | Roles.Brake, 0), () => Panel.AddAxle(car, spec, Roles.Brake, rear),
                                    () => Panel.AddAxle(car, spec, Roles.Driven | Roles.Brake, rear) },
                On = k => cw.AxleNames.Length > 0 && Panel.CanAdd(spec, k == 0 ? 0 : rear)
            });
            l.Add(new TextItem { Warn = true, Text = () => Panel.AxleWhy ?? "" });
        }

        private static void Changed(carscript car, CarSpec spec)
        {
            Axles.Apply(car, spec, false);
            Data.CarChanged(car);
            Panel.RedrawWheels(car);
        }

        // ------------------------------------------------------------------ engine

        private static int DecimalsFor(float stock) => stock >= 100f ? 0 : stock >= 10f ? 1 : 2;

        private static void Engine(List<Item> l, carscript car)
        {
            var eng = Data.EngineOf(car);
            if (eng == null) { l.Add(new TextItem { Text = () => "No engine in this car." }); return; }
            var ets = eng.GetComponentInParent<tosaveitemscript>();
            l.Add(new HeadItem { Text = (ets != null ? ets.name : eng.name).Replace("(Clone)", "").Trim(),
                                 Stock = () => { foreach (var f in EngineTune.Fields) if (EngineTune.Usable(f)) EngineTune.Set(eng, f, null); },
                                 StockOn = () => Data.Engine(eng).Values.Count > 0 });
            if (!Revamp.HasObjectData) l.Add(new TextItem { Warn = true, Text = () => "This TLD Revamp can't keep engine changes." });
            foreach (var f in EngineTune.Fields)
            {
                if (!EngineTune.Usable(f)) continue;
                var field = f;
                float stock = EngineTune.Stock(eng, f);
                if (f.Bool)
                {
                    l.Add(new FlagsItem { Labels = new[] { f.Label }, Get = _ => EngineTune.Get(eng, field) >= 0.5f, Set = (_, on) => EngineTune.Set(eng, field, on ? 1f : 0f) });
                    continue;
                }
                var row = new SlideItem
                {
                    Label = f.Label, Get = () => EngineTune.Get(eng, field), Min = 0f,
                    Set = x => EngineTune.Set(eng, field, Mathf.Max(0f, x)), Reset = () => EngineTune.Set(eng, field, null),
                    Changed = () => Math.Abs(EngineTune.Get(eng, field) - stock) > 1e-5f
                };
                switch (f.Kind)
                {
                    case EngineTune.Kind.Torque:     // the torque curve's multiplier, shown as its peak in Nm
                        row.Max = 4f; row.Step = 0.05f; row.Snap = 100f; row.Shown = EngineTune.PeakNm(eng); row.Unit = "Nm"; row.Decimals = 0;
                        break;
                    case EngineTune.Kind.FuelUse:
                        row.Max = 5f; row.Step = 0.05f; row.Snap = 100f; row.Unit = "×"; row.Decimals = 2;
                        break;
                    default:
                        row.Max = f.Rpm ? Mathf.Max(stock * 2f, stock + 3000f) : Mathf.Max(stock * 3f, stock + 1f);
                        row.Step = f.Rpm ? 50f : Mathf.Max(0.001f, Nice(stock * 0.05f)); row.Snap = 1f / row.Step;
                        row.Unit = f.Rpm ? "rpm" : ""; row.Decimals = f.Rpm ? 0 : DecimalsFor(stock);
                        break;
                }
                l.Add(row);
            }
        }

        // ------------------------------------------------------------------ car

        private static void Car(List<Item> l, carscript car)
        {
            var prefab = CarStats.Prefab(car);
            l.Add(new HeadItem { Text = "Gearing" });
            float diffStock = prefab != null ? prefab.differentialRatio : car.differentialRatio;
            l.Add(new SlideItem
            {
                Label = "Final drive", Get = () => car.differentialRatio, Min = 0.5f, Max = Mathf.Max(15f, diffStock * 2f), Step = 0.05f,
                Set = v => car.differentialRatio = Mathf.Max(0.05f, v), Reset = () => car.differentialRatio = diffStock,
                Changed = () => Math.Abs(car.differentialRatio - diffStock) > 1e-4f
            });
            if (car.gears != null)
            {
                int n = 0;
                for (int i = 0; i < car.gears.Length; i++)
                {
                    var g = car.gears[i];
                    if (g == null || Mathf.Abs(g.ratio) < 1e-4f) continue;   // neutral
                    int gi = i; bool reverse = g.ratio < 0f;
                    if (!reverse) n++;
                    float gs = prefab != null && prefab.gears != null && i < prefab.gears.Length && prefab.gears[i] != null ? prefab.gears[i].ratio : g.ratio;
                    l.Add(new SlideItem
                    {
                        Label = reverse ? "Reverse" : "Gear " + n, Get = () => car.gears[gi].ratio, Min = reverse ? -10f : 0.05f, Max = reverse ? -0.05f : Mathf.Max(8f, gs * 2f),
                        Step = 0.01f, Set = v => car.gears[gi].ratio = reverse ? Mathf.Min(-0.05f, v) : Mathf.Max(0.05f, v),
                        Reset = () => car.gears[gi].ratio = gs, Changed = () => Math.Abs(car.gears[gi].ratio - gs) > 1e-4f
                    });
                }
            }
            l.Add(new HeadItem { Text = "Handling" });
            if (!Revamp.HasObjectData) l.Add(new TextItem { Warn = true, Text = () => "This TLD Revamp can't keep these." });
            l.Add(Stat(car, CarStats.Stat.Steer, "Steering angle", 70f, 1f, "°", 0));
            l.Add(Stat(car, CarStats.Stat.Brake, "Brake power", 0f, 0f, "", -1));
            l.Add(Stat(car, CarStats.Stat.HandBrake, "Handbrake", 0f, 0f, "", -1));
        }

        private static SlideItem Stat(carscript car, CarStats.Stat s, string label, float fixedMax, float step, string unit, int decimals)
        {
            float stock = CarStats.Stock(car, s);
            float max = fixedMax > 0f ? fixedMax : Mathf.Max(stock * 3f, stock + 100f);
            if (step <= 0f) step = Mathf.Max(0.01f, Nice(stock * 0.05f));
            return new SlideItem
            {
                Label = label, Get = () => CarStats.Get(car, s), Min = 0f, Max = max, Step = step, Snap = 1f / step, Unit = unit,
                Decimals = decimals >= 0 ? decimals : DecimalsFor(stock),
                Set = x => CarStats.Set(car, s, Mathf.Max(0f, x)), Reset = () => CarStats.Set(car, s, null),
                Changed = () => Math.Abs(CarStats.Get(car, s) - stock) > 1e-4f
            };
        }

        internal static float Nice(float v) => v <= 0f ? 0.01f : Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(v)));
    }
}
