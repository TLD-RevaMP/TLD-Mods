using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LamborghiniFixes
{
    // Car11's seven dials were drawn into the dashboard with nothing moving them, and the dashboard's two gauge slots
    // (Car10's, empty) sat beside them. Each dial is now a part of its own in a slot of its own.
    //
    // They follow the game's convention for gauges, so they go in any car and any car's gauges go in Car11: the part's
    // type is "kmh", its own frame looks the way the car does (dial toward -Z, the driver), the slot's frame is turned
    // round, and a mounted part is turned 180 degrees in it.
    //
    // Speed, revs and coolant temperature come from the game, which feeds them to every gauge slot of every car. Fuel is
    // shown as a share of whatever tank the car has. The game has no oil temperature, oil pressure or battery voltage:
    // those are worked out from what it does have (Feed).
    internal static class Gauges
    {
        private sealed class Dial
        {
            internal string Name, Slot, Face, Hand, Axle, Type; internal int Id; internal string[] Meshes;
            internal float VMin, VMax = 1, From = -125f, To = -55f; internal bool Small = true;
        }

        private const string Fuel = "c11fuel", OilTemp = "c11oiltemp", OilPressure = "c11oil", Battery = "c11battery", SmallSlot = "car11smallgauge";

        // From/To: where the scale starts and ends on the dial's picture, in degrees clockwise from 12 o'clock
        private static readonly Dial[] Dials = {
            new Dial { Name = "Car11Speedometer", Id = Catalogue.SpeedoId, Slot = "KMHSlotKmh", Face = "tacho plate", Hand = "tacho hand", Axle = "tacho axl", Type = "speed",
                       Meshes = new[] { "tacho body", "tacho plate", "tacho axl", "kmh plexi" }, VMax = 320, From = -135f, To = 135f, Small = false },
            new Dial { Name = "Car11RevCounter", Id = Catalogue.RevsId, Slot = "KMHSlotIndicators", Face = "rpm plate", Hand = "rpm hand", Axle = "rpm axl", Type = "rpm",
                       Meshes = new[] { "rpm body", "rpm plate", "rpm plexi", "rpm axl" }, VMax = 9000, From = -119.5f, To = 119.5f, Small = false },
            new Dial { Name = "Car11FuelGauge", Id = Catalogue.FuelId, Slot = "KMHSlotFuel", Face = "kis muszer plate fuel", Hand = "fuel hand", Type = Fuel, Meshes = new[] { "kis muszer plate fuel" } },
            new Dial { Name = "Car11TempGauge", Id = Catalogue.TempId, Slot = "KMHSlotTemp", Face = "kis muszer plate water temp", Hand = "water temp hand", Type = "temp",
                       Meshes = new[] { "kis muszer plate water temp" }, VMin = 40, VMax = 120 },
            new Dial { Name = "Car11OilTempGauge", Id = Catalogue.OilTempId, Slot = "KMHSlotOilTemp", Face = "kis muszer oiltemp", Hand = "oiltemp hand", Type = OilTemp, Meshes = new[] { "kis muszer oiltemp" } },
            new Dial { Name = "Car11OilGauge", Id = Catalogue.OilId, Slot = "KMHSlotOil", Face = "kis muszer oil bar", Hand = "oil bar hand", Type = OilPressure, Meshes = new[] { "kis muszer oil bar" } },
            new Dial { Name = "Car11BatteryGauge", Id = Catalogue.BatteryId, Slot = "KMHSlotBattery", Face = "kis muszer battery", Hand = "battery hand", Type = Battery, Meshes = new[] { "kis muszer battery" },
                       VMin = 9, VMax = 17, From = -123f, To = -55.4f },
        };

        internal static void Install(Harmony h) =>
            h.Patch(AccessTools.Method(typeof(carscript), "METERUPD2"), postfix: new HarmonyMethod(typeof(Gauges), nameof(Feed)));

        // after the game has fed a mounted gauge (any car): the values it doesn't know
        private static void Feed(carscript __instance, meterscript _meter)
        {
            if (!_meter || _meter.mutatok == null) return;
            foreach (var m in _meter.mutatok)
            {
                if (m.tipus == null || !m.tipus.StartsWith("c11")) continue;
                bool on = __instance.localIgnition;
                var e = __instance.Engine;
                bool runs = on && e && e.running;
                float revs = runs && e.maxRpm > 0 ? Mathf.Clamp01(e.rpm / e.maxRpm) : 0;
                switch (m.tipus)
                {
                    case Fuel:
                        var f = __instance.Tank != null ? __instance.Tank.F : null;
                        m.value = on && f != null && f.maxC > 0 ? Mathf.Clamp01(f.GetAmount() / f.maxC) : 0;
                        break;
                    case OilTemp:       // the engine's temperature, a little hotter when it works; the scale reads 50, 90 (middle), 150
                        float t = on && e ? e.temp + 10f * revs : 0;
                        m.value = t < 90 ? 0.5f * Mathf.InverseLerp(50, 90, t) : 0.5f + 0.5f * Mathf.InverseLerp(90, 150, t);
                        break;
                    case OilPressure:   // 1.5 bar idling to 7 flat out, falling away as the engine runs short of oil; of 10
                        m.value = runs ? Mathf.Lerp(1.5f, 7f, revs) * (1 - Mathf.Clamp01(e.OilWeak)) / 10f : 0;
                        break;
                    case Battery:       // volts: charging while the engine runs, resting with the ignition on
                        m.value = runs ? 14.1f : on ? 12.3f : 9f;
                        break;
                }
            }
        }

        private static Renderer R(Transform car, string n) => Fixes.R(car, "car11/" + n);

        internal static void BodyOff(Transform car)
        {
            // the glass over the small dials stays in the dashboard (one pane over all five)
            foreach (var d in Dials) foreach (var n in d.Meshes.Concat(new[] { d.Hand })) { var t = car.Find("car11/" + n); if (t) t.gameObject.SetActive(false); }
        }

        // The two old slots move onto the big dials and take any car's gauges; each small dial gets a slot of its own,
        // sized for it, for the small ones. New slots go at the END of the car's slot list (saves and multiplayer
        // address slots by their place in it).
        internal static void Slots(Transform car)
        {
            var proto = Fixes.Need(car, "Slots/KMHSlotKmh");
            var ts = car.GetComponent<tosaveitemscript>();
            var cs = car.GetComponent<carscript>();
            foreach (var d in Dials)
            {
                var t = car.Find("Slots/" + d.Slot);
                if (!t)
                {
                    t = Object.Instantiate(proto.gameObject, proto.parent, false).transform; t.name = d.Slot;
                    foreach (var a in t.GetComponentsInChildren<attachablescript>(true)) Object.DestroyImmediate(a.gameObject);
                    var ps = t.GetComponentInChildren<partslotscript>(true);
                    if (ts && ts.partslotscripts != null) ts.partslotscripts.Add(ps);
                    if (cs && cs.kmhmeters != null && cs.kmhmeters.Length > 0) cs.kmhmeters[0].slots = cs.kmhmeters[0].slots.Concat(new[] { ps }).ToArray();
                }
                var slot = t.GetComponentInChildren<partslotscript>(true);
                slot.tipus = d.Small ? new[] { SmallSlot } : new[] { "kmh", "roundheadlight" }; slot.maintipus = new string[0];
                var face = Fixes.BoxIn(new[] { R(car, d.Face) }, car);
                t.position = car.TransformPoint(face.center); t.rotation = car.rotation * Quaternion.Euler(0, 180, 0);
                var c = slot.transform; c.localPosition = new Vector3(0, 0, 0.01f); c.localRotation = Quaternion.identity; c.localScale = Vector3.one;
                var bc = slot.GetComponent<BoxCollider>(); bc.center = Vector3.zero; bc.size = new Vector3(face.size.x, face.size.y, 0.03f);
                var dt = t.Find("DT"); if (dt) { dt.localPosition = new Vector3(0, 0, 0.15f); dt.localRotation = Quaternion.identity; }
            }
        }

        // every dial, made in place in the Full car (from Car10's small gauge part)
        internal static List<GameObject> Make(Transform car, GameObject template)
        {
            Slots(car);
            var made = new List<GameObject>();
            foreach (var d in Dials)
            {
                var item = Object.Instantiate(template, Fixes.Need(car, "Slots/" + d.Slot), false); item.name = d.Name;
                item.GetComponent<tosaveitemscript>().id = d.Id;
                item.transform.localPosition = Vector3.zero; item.transform.localRotation = Quaternion.Euler(0, 180, 0);
                var att = item.GetComponent<attachablescript>();
                att.localRotationAfterMount = new Vector3(0, 180, 0); att.maintipus = new string[0];
                att.tipus = d.Small ? new[] { SmallSlot, "kmh", "roundheadlight" } : new[] { "kmh", "roundheadlight" };
                foreach (var n in new[] { "tank kijelzo", "tank kijelzo.001", "Plexi.001", "Doboz.001", "TempMutato" }) { var x = item.transform.Find(n); if (x) x.gameObject.SetActive(false); }
                foreach (var n in d.Meshes) Fixes.MeshCopy(R(car, n), item.transform);
                var face = item.transform.Find(d.Face).GetComponent<Renderer>();
                var box = Fixes.BoxIn(new[] { face }, item.transform);
                // the small dials are a face and nothing else: from behind or the side they were an empty ring
                float depth = d.Small ? 0.03f : 0.052f;
                if (d.Small) Can(item.transform, box, depth, R(car, "rpm body").sharedMaterial);
                var meter = item.GetComponent<meterscript>();
                meter.R = face; meter.OffM = face.sharedMaterial; meter.OnM = Lit(face.sharedMaterial);
                var needle = item.transform.Find("TankMutato").GetComponent<mutatoscript>();
                // the needle's axle: the big dials' hub; the small needles are modelled from theirs
                var axle = d.Axle != null ? car.TransformPoint(Fixes.BoxIn(new[] { R(car, d.Axle) }, car).center) : R(car, d.Hand).transform.position;
                Needle(car, needle, axle, R(car, d.Hand), d);
                needle.i = 0; needle.P = meter;
                meter.mutatok = new List<meterscript.meterstuff> { new meterscript.meterstuff { tipus = d.Type, mutato = needle, value = d.VMin } };
                meter.szamlapok = new List<meterscript.szamlap>();
                // the box it is grabbed by
                var c = item.transform.Find("Collider"); c.localRotation = Quaternion.identity; c.localScale = Vector3.one;
                c.localPosition = box.center + new Vector3(0, 0, depth / 2 - 0.004f);
                var bc = c.GetComponent<BoxCollider>(); bc.center = Vector3.zero; bc.size = new Vector3(box.size.x, box.size.y, depth + 0.008f);
                made.Add(item);
            }
            BodyOff(car);
            return made;
        }

        // a closed can behind a dial face: its wall and its back
        private static void Can(Transform item, Bounds face, float depth, Material metal)
        {
            const int n = 32;
            float r = Mathf.Min(face.extents.x, face.extents.y) * 0.98f;
            var v = new List<Vector3>(); var nm = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int i = 0; i <= n; i++)
            {
                float a = i * Mathf.PI * 2 / n; var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                v.Add(d * r); v.Add(d * r + Vector3.forward * depth); nm.Add(d); nm.Add(d);
                uv.Add(new Vector2(i / 8f, 0)); uv.Add(new Vector2(i / 8f, 0.5f));
            }
            for (int i = 0; i < n; i++) { int k = i * 2; tri.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 }); }
            int mid = v.Count; v.Add(Vector3.forward * depth); nm.Add(Vector3.forward); uv.Add(Vector2.one * 0.5f);
            for (int i = 0; i <= n; i++)
            {
                float a = i * Mathf.PI * 2 / n; var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                v.Add(d * r + Vector3.forward * depth); nm.Add(Vector3.forward); uv.Add(new Vector2(d.x, d.y) * 0.5f + Vector2.one * 0.5f);
            }
            for (int i = 0; i < n; i++) tri.AddRange(new[] { mid, mid + 1 + i, mid + 2 + i });
            // Unity draws a face whose corners run clockwise as seen: turn any that run the other way
            for (int i = 0; i < tri.Count; i += 3)
                if (Vector3.Dot(Vector3.Cross(v[tri[i + 1]] - v[tri[i]], v[tri[i + 2]] - v[tri[i]]), nm[tri[i + 1]]) < 0) (tri[i + 1], tri[i + 2]) = (tri[i + 2], tri[i + 1]);
            var mesh = new Mesh { name = "Car11 gauge can" };
            mesh.SetVertices(v); mesh.SetNormals(nm); mesh.SetUVs(0, uv); mesh.SetTriangles(tri, 0); mesh.RecalculateTangents();
            var go = new GameObject("can"); go.transform.SetParent(item, false); go.transform.localPosition = face.center;
            go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = metal;
        }

        // a lit copy of a dial face, for when the car's lights are on
        private static Material Lit(Material m)
        {
            var lit = new Material(m) { name = m.name + " lit" };
            lit.EnableKeyword("_EMISSION");
            if (lit.HasProperty("_EmissionColor")) lit.SetColor("_EmissionColor", new Color(0.45f, 0.45f, 0.45f));
            if (lit.HasProperty("_EmissionMap") && m.HasProperty("_MainTex")) lit.SetTexture("_EmissionMap", m.GetTexture("_MainTex"));
            lit.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return lit;
        }

        // the mutatoscript's object is the fixed frame at the axle, its "mutato" child is what the game turns, and the
        // car's own needle hangs under that as modelled (pointing at 9 o'clock). The game's positive angle turns
        // anticlockwise as the driver sees it.
        private static void Needle(Transform car, mutatoscript ms, Vector3 axle, Renderer hand, Dial d)
        {
            ms.transform.SetPositionAndRotation(axle, car.rotation); ms.transform.localScale = Vector3.one;
            var turn = ms.mutato;
            turn.SetParent(ms.transform, false);
            turn.localPosition = Vector3.zero; turn.localRotation = Quaternion.identity; turn.localScale = Vector3.one;
            var old = turn.GetComponent<MeshRenderer>(); if (old) old.enabled = false;
            ms.R = Fixes.MeshCopy(hand, turn).GetComponent<MeshRenderer>(); ms.OffM = ms.OnM = hand.sharedMaterial;
            ms.X = ms.Y = ms.inv = false; ms.Z = true;
            ms.minValue = d.VMin; ms.maxValue = d.VMax;
            ms.minAngle = -(d.From + 90f); ms.maxAngle = -(d.To + 90f);
            ms.value = d.VMin; ms.inputValueOffset = 0; ms.noValueLerp = false; ms.lerpAngle = false;
        }
    }
}
