using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace CarUpgrades
{
    /// M0 research probe, run only in test copies through TLD Revamp's dev bridge (TLDRevamp.Dev.dll), command `cup`:
    ///   cup dump                          the game's own values (engines, radiators, tyres, wheels, cars, spawners) to
    ///                                     BepInEx/tldrevamp-evidence/cup-dump.json
    ///   cup clear                         removes everything staged
    ///   cup car &lt;itemId&gt; [dx dz yaw]     spawns a car on the ground ahead of the player (dynamic, settles)
    ///   cup freeze                        makes every staged body kinematic
    ///   cup strip hood|trunk|wheels       removes those parts from the staged car
    ///   cup row &lt;ids...&gt;                 spawns items side by side ahead of the player, kinematic
    ///   cup tint &lt;n&gt; r g b [met gloss notex]  recolours staged item n (0 = car, 1.. = row)
    ///   cup add &lt;n&gt; &lt;kind&gt; lx ly lz [yaw scale]  a mock part (stacks, blower, turbo, filter, coil) on staged item n,
    ///                                     in its engine's local space when n is a car, else the item's
    ///   cup coils [r g b]                 coilover mocks at every wheel of the staged car
    ///   cup lift &lt;m&gt;                      raises the staged car's wheel colliders' rest position (ride height)
    ///   cup shot &lt;name&gt; &lt;n&gt; ox oy oz tx ty tz fov   a picture, camera and target in item n's local space
    ///   cup frame &lt;name&gt; &lt;n&gt; ax ay az [fov]     a picture of item n's bounds from direction a (its local space)
    ///   cup info                          staged items with their bounds
    public static class Probe
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        private static readonly List<GameObject> Staged = new List<GameObject>();   // [0] = car (or null), then row items

        public static bool TryRegister()
        {
            var t = Type.GetType("TLDRevamp.DebugBridge, TLDRevamp.Dev");
            if (t == null) return false;
            var m = t.GetMethod("Register", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            if (m == null) { Plugin.Log.LogWarning("probe: DebugBridge.Register not found"); return true; }
            m.Invoke(null, new object[] { "cup", (Func<string, string>)Handle });
            Plugin.Log.LogInfo("probe: bridge command `cup` registered");
            return true;
        }

        private static string Handle(string arg)
        {
            try
            {
                var a = (arg ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (a.Length == 0) return Err("cup dump|clear|car|freeze|strip|row|tint|add|coils|lift|shot|frame|info");
                switch (a[0])
                {
                    case "dump": return Dump();
                    case "clear": Clear(); return "{\"ok\":true}";
                    case "clean": return CleanParts();
                    case "car": return StageCar(int.Parse(a[1]), a.Length > 2 ? F(a[2]) : 0f, a.Length > 3 ? F(a[3]) : 9f, a.Length > 4 ? F(a[4]) : 90f, a.Length > 7 ? new Color(F(a[5]), F(a[6]), F(a[7])) : (Color?)null);
                    case "freeze": foreach (var g in Staged) if (g) foreach (var rb in g.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true; return "{\"ok\":true}";
                    case "fill":   // oil for the staged car's engine (a spawned engine comes empty)
                    {
                        var fe = Item(0).GetComponent<carscript>().Engine; if (fe == null || fe.T == null) return Err("no oil tank");
                        fe.T.F.fluids.Clear(); fe.T.F.fluids.Add(new mainscript.fluid(fe.Oilfluid, fe.T.F.maxC)); return "{\"oil\":" + N(fe.T.F.maxC) + "}";
                    }
                    case "getout": { var gp = mainscript.s.player; if (gp.seat != null) gp.GetOut(gp.transform.position + Vector3.up * 2f, true); return "{\"seated\":" + (gp.seat != null ? "true" : "false") + "}"; }
                    case "coilfit":
                    {
                        // cup coilfit: per wheel of the staged car: hub height, the length chosen, the roof over the plate, and the fitted part's real scale
                        var fc = Item(0); var rows = new List<string>();
                        foreach (var fw in fc.GetComponentsInChildren<WheelCollider>(true))
                        {
                            var fs = fc.GetComponentsInChildren<partslotscript>(true).FirstOrDefault(x => x.name == Items.SlotCoil + fw.name); if (fs == null) continue;
                            var fl = fc.transform.InverseTransformPoint(fw.transform.position); float fh = Geometry.CoilSlot(fl, fw).y - Geometry.CoilBelowSlot; float fs1 = Geometry.FitCoil(fc, fl, fh, out float inb);
                            var pt = fs.hasPart() ? fs.part().transform : null; float dx = Mathf.Sign(fl.x) * inb;
                            var rf = Geometry.BodyAbove(fc, new[] { new Vector2(fl.x - dx, fl.z), new Vector2(fl.x - dx + 0.055f, fl.z), new Vector2(fl.x - dx - 0.055f, fl.z) }, fh + 0.06f, 0.6f);
                            fw.GetWorldPose(out var fp, out _); rows.Add(fw.name + ": real hub " + fc.transform.InverseTransformPoint(fp).y.ToString("0.000") + " center " + fw.center.y.ToString("0.000") + " travel " + fw.suspensionDistance.ToString("0.000") + " target " + fw.suspensionSpring.targetPosition.ToString("0.00") + " wheel " + fl.ToString("0.000") + " hub " + fh.ToString("0.000") + " now s " + fs1.ToString("0.00") + " in " + inb.ToString("0.00") + " roof " + string.Join("/", rf.Select(q => q.ToString("0.000"))) + " | slot " + fs.transform.localPosition.ToString("0.000") + " length " + (fs.GetComponent<CupCoilSlot>()?.Length ?? -1f).ToString("0.00") + " part " + (pt != null ? fc.transform.InverseTransformPoint(pt.position).ToString("0.000") + " scale " + pt.lossyScale.y.ToString("0.00") : "-"));
                        }
                        return "{\"fit\":[" + string.Join(",", rows.Select(Js)) + "]}";
                    }
                    case "level":
                    {
                        // cup level [height]: the staged item upright, still, in the air above the player: nothing else in the picture
                        var lt = Item(0).transform; foreach (var rb in lt.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
                        lt.SetPositionAndRotation(mainscript.s.player.transform.position + Vector3.up * (a.Length > 1 ? F(a[1]) : 12f), Quaternion.identity); return "{\"ok\":true}";
                    }
                    case "strip": return Strip(a[1]);
                    case "row": return Row(a.Skip(1).Select(int.Parse).ToArray());
                    case "tint": return Tint(int.Parse(a[1]), new Color(F(a[2]), F(a[3]), F(a[4])), a.Length > 5 ? F(a[5]) : -1f, a.Length > 6 ? F(a[6]) : -1f, a.Length > 7 && a[7] == "notex");
                    case "add": return Add(int.Parse(a[1]), a[2], new Vector3(F(a[3]), F(a[4]), F(a[5])), a.Length > 6 ? F(a[6]) : 0f, a.Length > 7 ? F(a[7]) : 1f);
                    case "coils": return Coils(a.Length > 3 ? new Color(F(a[1]), F(a[2]), F(a[3])) : new Color(0.75f, 0.1f, 0.08f));
                    case "lift": return Lift(F(a[1]));
                    case "raise": Item(0).transform.position += Vector3.up * F(a[1]); return "{\"ok\":true}";
                    case "shot": return Shot(a[1], Item(int.Parse(a[2])), new Vector3(F(a[3]), F(a[4]), F(a[5])), new Vector3(F(a[6]), F(a[7]), F(a[8])), a.Length > 9 ? F(a[9]) : 50f);
                    case "frame": return Frame(a[1], int.Parse(a[2]), new Vector3(F(a[3]), F(a[4]), F(a[5])), a.Length > 6 ? F(a[6]) : 35f);
                    case "info": return Info();
                    case "parts": return PartsOf(int.Parse(a[1]));
                    case "test": return DriveTests.Start(Item(0).GetComponent<carscript>(), a.Skip(1).ToArray());
                    case "result": return DriveTests.Last;
                    case "drive": return Drive();
                    case "course": Bench.CourseStart = new Vector3(F(a[1]), F(a[2]), F(a[3])); Bench.CourseDir = new Vector3(F(a[4]), 0f, F(a[5])).normalized; Bench.HasCourse = true; return "{\"ok\":true}";
                    case "findroad": return a.Length > 3 ? Bench.FindRoad(int.Parse(a[1]), F(a[2]), int.Parse(a[3])) : Bench.FindRoad();
                    case "place": return Bench.Place(Item(0).GetComponent<carscript>());
                    case "seat": return Bench.Seat(Item(0).GetComponent<carscript>());
                    case "brakeset": Bench.BrakeF = F(a[1]); Bench.BrakeR = F(a[2]); Bench.BrakeGrip = a.Length > 3 ? F(a[3]) : 1f; return "{\"ok\":true}";
                    case "diffset": Bench.Diff = a[1]; Bench.Ice = a.Length > 2 ? a[2] : "none"; return "{\"ok\":true}";
                    case "heatset": Bench.HeatK = F(a[1]); return "{\"ok\":true}";
                    case "bench": return Bench.Start(Item(0).GetComponent<carscript>(), a.Skip(1).ToArray());
                    case "bresult": return Bench.Last;
                    case "release": Bench.Control = false; Bench.Crank = false; return "{\"ok\":true}";
                    case "surface": return Bench.Surface(Item(0).GetComponent<carscript>());
                    case "engparts": return EngParts();
                    case "comps": return Comps(int.Parse(a[1]));
                    case "aim": return Aim(a.Length > 1 ? a[1] : "");
                    case "mount": return Mounting.Status();
                    case "ce": return CarEd(a);
                    case "press": Press = a[1] == "up" ? 1 : 2; return "{\"ok\":true}";
                    case "stand": if (!_stand.TryGetValue(a[1], out var sp)) return Err("nowhere to stand for " + a[1]); mainscript.s.player.Teleport(sp[(a.Length > 2 ? int.Parse(a[2]) * 5 : 0) % sp.Count] + Vector3.up * 0.1f); return "{\"ok\":true}";
                    case "look": var ls1 = SlotOn(a[1]); LookAt(mainscript.s.player, ls1.hasPart() ? (ls1.part().GetComponent<enginescript>() is enginescript le ? Mounting.EngineMiddle(le) : Mounting.Middle(ls1.part())) + (a.Length > 2 ? Vector3.down * F(a[2]) : Vector3.zero) : ls1.transform.position); return "{\"ok\":true}";
                    case "hands": { var hp = mainscript.s.player; var hs2 = a.Length > 1 ? SlotOn(a[1]) : null; return "{\"held\":" + (hp.pickedUp != null ? Js(hp.pickedUp.name) : "null") + ",\"mount\":" + (hp.BcanMount ? "true" : "false") + ",\"text\":" + Js(hp.StringMountDismount ?? "") + ",\"full\":" + (hs2 != null && hs2.hasPart() ? "true" : "false") + ",\"at\":" + V(Item(0).transform.InverseTransformPoint(hp.Cam.transform.position)) + ",\"eye\":" + (hs2 != null ? N((hp.Cam.transform.position - hs2.transform.position).magnitude) : "-1") + "}"; }
                    case "hold": return Hold(a[1], int.Parse(a[2]));
                    case "fit": return Fit(int.Parse(a[1]), a[2]);
                    case "intakes": { int n = Items.Reread(Intakes.Read(File.ReadAllText(string.Join(" ", a.Skip(1))))); CupEngine.Reread(); return "{\"intakes\":" + n + "}"; }
                    case "kitdump":
                    {
                        // cup kitdump <name>: the fitted intake's shapes in engine space, for the clearance check against the car
                        var ke = Item(0).GetComponentInChildren<enginescript>(); var kc = CupEngine.Get(ke); var kinv = ke.transform.worldToLocalMatrix; var rows = new List<string>();
                        foreach (var mf in ke.GetComponentsInChildren<MeshFilter>(true))
                        {
                            bool item = mf.GetComponentInParent<CupPart>() != null, kit = mf.transform.root != null && mf.GetComponentsInParent<Transform>(true).Any(x => x.name.StartsWith("CupTurboKit")); if (!item && !kit) continue;
                            var km = kinv * mf.transform.localToWorldMatrix; rows.Add("{\"name\":" + Js((kit ? "kit " : "part ") + mf.name) + ",\"v\":[" + string.Join(",", mf.sharedMesh.vertices.Select(v => km.MultiplyPoint3x4(v)).Select(v => N((float)Math.Round(v.x, 4)) + "," + N((float)Math.Round(v.y, 4)) + "," + N((float)Math.Round(v.z, 4)))) + "]}");
                        }
                        File.WriteAllText(Evidence("cup-kit-" + a[1] + ".json"), "[" + string.Join(",\n", rows) + "]"); return "{\"shapes\":" + rows.Count + ",\"intake\":" + Js(kc != null && kc.Fitted != null ? kc.Fitted.Key : null) + "}";
                    }
                    case "light": _fill = F(a[1]); return "{\"light\":" + N(_fill) + "}";
                    case "engine": return SwapEngine(int.Parse(a[1]));
                    case "eshot":
                    {
                        // cup eshot <name> <camera xyz> <target xyz> [fov]: in the staged car's (or staged item's) engine space
                        var eg = Item(0).GetComponentInChildren<enginescript>(); if (eg == null) return Err("no engine");
                        Vector3 cp = eg.transform.TransformPoint(new Vector3(F(a[2]), F(a[3]), F(a[4]))), tp = eg.transform.TransformPoint(new Vector3(F(a[5]), F(a[6]), F(a[7])));
                        return Render(a[1], cp, Quaternion.LookRotation(tp - cp, Vector3.up), a.Length > 8 ? F(a[8]) : 45f);
                    }
                    case "unfit": return Unfit(a[1]);
                    case "nose":
                    {
                        // the ground beside the front axle's brake slot, 1.3 m out to the left of the car (global x, z)
                        var sl = SlotOn(Items.SlotBrake + "F"); if (sl == null) return Err("no front brake slot");
                        var gp = mainscript.GlobalFromUnityPos(sl.transform.position - Item(0).transform.right * 1.3f); var ci = System.Globalization.CultureInfo.InvariantCulture;
                        return "{\"x\":" + gp.x.ToString("0.00", ci) + ",\"z\":" + gp.z.ToString("0.00", ci) + "}";
                    }
                    case "step": case "take": case "grab": case "drop": case "fitheld": return Hand(a[0], a.Length > 1 ? a[1] : "");
                    case "knob": return KnobSet(a[1], a[2], F(a[3]));
                    case "glueswitch": return GlueSwitch(a.Length > 1 && a[1] == "on");
                    case "partsinfo": return PartsInfo();
                    case "dashglue": return DashGlue();
                    case "glueray":
                    {
                        // the game's own glue path: a switch stuck where a ray from the driver's eye meets the dashboard (attachablescript.Attach(RaycastHit))
                        var car = Item(0);
                        var eye = car.transform.TransformPoint(new Vector3(-0.33f, 0.75f, -0.05f)); var aim = car.transform.TransformPoint(new Vector3(F(a[1]), F(a[2]), F(a[3])));
                        var hits = Physics.RaycastAll(eye, (aim - eye).normalized, 3f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).Where(h => h.collider.GetComponentInParent<carscript>() == car.GetComponent<carscript>()).ToList();
                        if (hits.Count == 0) return Err("the ray hit nothing of the car");
                        var g = UnityEngine.Object.Instantiate(itemdatabase.s.items[9506], hits[0].point, Quaternion.identity);
                        g.GetComponent<tosaveitemscript>()?.FStart();
                        var cam = mainscript.s.player.Cam.transform; var keep = cam.position; cam.position = eye;   // the prefix faces the switch to the player's camera
                        try { g.GetComponent<attachablescript>().Attach(hits[0]); } finally { cam.position = keep; }
                        return "{\"on\":" + Js(hits[0].collider.name) + ",\"at\":" + V(car.transform.InverseTransformPoint(hits[0].point)) + ",\"faces\":" + V(car.transform.InverseTransformDirection(g.transform.forward)) + "}";
                    }
                    case "where":
                    {
                        // where <name part>: every transform under the staged car with that in its name: car-local position, active, renderers on
                        var car = Item(0);
                        var hits = car.GetComponentsInChildren<Transform>(true).Where(t => t.name.IndexOf(a[1], StringComparison.OrdinalIgnoreCase) >= 0).Take(12)
                            .Select(t => "[" + Js(t.name) + "," + V(car.transform.InverseTransformPoint(t.position)) + "," + (t.gameObject.activeInHierarchy ? "true" : "false") + "," + t.GetComponentsInChildren<Renderer>().Count(r => r.enabled) + "]");
                        return "{\"hits\":[" + string.Join(",", hits) + "]}";
                    }
                    case "save": return SaveWorld(a[1]);
                    case "world": return WorldCount();
                    case "fitall":
                    {
                        // cup fitall <id> <slot name prefix>: one of item <id> into every slot of the staged car whose name starts so
                        var names = Item(0).GetComponentsInChildren<partslotscript>(true).Where(x => x.name.StartsWith(a[2])).Select(x => x.name).ToList();
                        return "[" + string.Join(",", names.Select(n => Fit(int.Parse(a[1]), n))) + "]";
                    }
                    case "family":
                    {
                        var id = Item(0).GetComponent<tosaveitemscript>()?.id ?? -1; var f = Families.Of(id);
                        return f == null ? "{\"family\":null}" : "{\"family\":" + Js(f.Key) + ",\"diffBase\":" + Families.DiffBaseId + ",\"front\":" + (f.FrontDriven ? "true" : "false") + ",\"slots\":[" + string.Join(",", Item(0).GetComponentsInChildren<partslotscript>(true).Where(x => x.name.StartsWith("CupSlot")).Select(x => Js(x.name))) + "],\"coilScale\":{" + string.Join(",", Item(0).GetComponentsInChildren<CupCoilSlot>(true).Select(k => Js(k.name) + ":" + N(k.Length))) + "}}";
                    }
                    case "cshot":
                    {
                        // cup cshot <name> wheelFL|wheelFR|wheelRL|wheelRR|bay|diff|player [fov]: a camera placed from the staged
                        // car's own geometry (every car is a different size); diff: from below the ground (terrain is one-sided)
                        var car = Item(0); var cs = car.GetComponent<carscript>(); var t = car.transform; string what = a[2];
                        float fov = a.Length > 3 ? F(a[3]) : 40f; Vector3 cam, tgt;
                        var b = Items.Bounds(car, t);
                        bool cal = what.StartsWith("caliper");
                        string ws = cal ? "wheel" + what.Substring("caliper".Length) : what;
                        if (ws.StartsWith("wheel"))
                        {
                            var w2s = car.GetComponentsInChildren<wheelgraphicsscript>().Select(g => g.W2).Where(x => x != null).ToList();
                            var w = car.GetComponentsInChildren<WheelCollider>().Where(x => !w2s.Contains(x)).OrderBy(x =>
                            {
                                var p = t.InverseTransformPoint(x.transform.position);
                                return (ws[5] == 'F' ? -p.z : p.z) * 10f + (ws[6] == 'L' ? p.x : -p.x);
                            }).FirstOrDefault();
                            if (w == null) return Err("no wheel");
                            w.GetWorldPose(out var wp, out _); var lp = t.InverseTransformPoint(wp); float side = Mathf.Sign(lp.x);
                            if (cal)
                            {
                                tgt = t.TransformPoint(lp + new Vector3(-side * 0.05f, 0.06f, ws[5] == 'F' ? 0.04f : -0.04f));
                                cam = t.TransformPoint(lp + new Vector3(side * 0.56f, 0.16f, ws[5] == 'F' ? 0.34f : -0.34f));
                                fov = a.Length > 3 ? fov : 32f;
                            }
                            else
                            {
                                tgt = t.TransformPoint(lp + new Vector3(-side * 0.08f, 0f, 0f));
                                cam = t.TransformPoint(lp + new Vector3(side * 0.95f, 0.12f, (ws[5] == 'F' ? 0.45f : -0.45f)));
                            }
                        }
                        else if (what == "radiator")
                        {
                            var rad = car.GetComponentInChildren<coolantTankscript>(true); if (rad == null) return Err("no radiator");
                            var rp = rad.transform.position;
                            // the fan faces the engine: put the camera on the engine side of the radiator
                            var engT = cs != null && cs.EngineSlot != null ? (cs.EngineSlot.hasPart() ? cs.EngineSlot.part().transform : cs.EngineSlot.transform) : null;
                            var dir = (engT != null ? engT.position : t.position) - rp; dir.y = 0f;
                            if (dir.sqrMagnitude < 0.01f) { dir = -t.forward; }
                            dir.Normalize();
                            tgt = rp + t.up * 0.04f; cam = rp + dir * 0.45f + t.up * 0.60f + t.right * 0.22f; fov = a.Length > 3 ? fov : 42f;
                        }
                        else if (what == "dash")
                        {
                            var sw = FindDeep(t, "SteeringWheelRot") ?? FindDeep(t, "SteeringWheel");
                            if (sw == null) return Err("no steering wheel");
                            tgt = _hasDash ? _dashPoint : sw.position + t.up * 0.04f + t.right * 0.06f;
                            cam = sw.position - t.forward * 0.52f + t.up * 0.34f; fov = a.Length > 3 ? fov : 58f;
                        }
                        else if (what == "bay")
                        {
                            var eng = cs != null && cs.EngineSlot != null && cs.EngineSlot.hasPart() ? cs.EngineSlot.part().transform.position : t.TransformPoint(b.center);
                            var el = t.InverseTransformPoint(eng); float fwd = Mathf.Sign(el.z == 0f ? 1f : el.z);
                            tgt = eng; cam = t.TransformPoint(el + new Vector3(0.65f, 0.85f, fwd * 0.6f));
                        }
                        else if (what == "diff")
                        {
                            var d = t.Find(Items.SlotDiff); if (d == null) return Err("no diff slot");
                            var dl = t.InverseTransformPoint(d.position);
                            if (dl.z < 0f)
                            {
                                tgt = d.position + t.up * 0.06f;
                                cam = t.TransformPoint(dl + new Vector3(0.60f, -0.26f, -0.85f));
                            }
                            else
                            {
                                tgt = d.position;
                                cam = t.TransformPoint(dl + new Vector3(0.45f, -0.75f, -0.55f));
                            }
                            fov = a.Length > 3 ? fov : 40f;
                        }
                        else
                        {
                            float len = b.size.z, hgt = b.size.y;
                            tgt = t.TransformPoint(b.center + new Vector3(0f, 0f, len * 0.15f));
                            cam = t.TransformPoint(b.center + new Vector3(-b.size.x * 1.1f, hgt * 0.9f, len * 0.75f));
                            fov = a.Length > 3 ? fov : 50f;
                        }
                        return Render(a[1], cam, Quaternion.LookRotation(tgt - cam, Vector3.up), fov);
                    }
                    case "links": { var lk = Item(0).GetComponent<CupLinks>(); return lk != null ? lk.Status() : Err("no links"); }
                    case "dyno":   // the game's own torque curve of every car engine: rpm step 100, Nm
                    {
                        var dy = new List<string>();
                        foreach (int id in new[] { 11, 25, 37, 132, 155, 240, 241, 255, 295, 345, 415 })
                        {
                            var de = itemdatabase.s.items[id].GetComponent<enginescript>(); if (de == null) { dy.Add("{\"id\":" + id + ",\"error\":\"no engine\"}"); continue; }
                            var cv = new List<string>(); for (float r = 0; r <= de.maxRpm + 0.5f; r += 100f) cv.Add(N(de.torqueCurve.Evaluate(r)));
                            dy.Add("{\"id\":" + id + ",\"name\":" + Js(de.name) + ",\"max\":" + N(de.maxRpm) + ",\"modifier\":" + N(de.modifier) + ",\"air\":" + (de.noOverHeat ? "true" : "false") + ",\"heat\":[" + N(de.engineHeatGainMin) + "," + N(de.engineHeatGainMax) + "],\"nm\":[" + string.Join(",", cv) + "]}");
                        }
                        return "[" + string.Join(",", dy) + "]";
                    }
                    case "brakes": return CupBrakes.StatusOf(Item(0).GetComponent<carscript>());
                    case "tyre":
                    {
                        // cup tyre <0|1|2> [n]: every tyre of the staged car (or staged item n) becomes stock, road or rally
                        var root = a.Length > 2 ? Item(int.Parse(a[2])) : Staged.Count > 0 && Staged[0] != null ? Staged[0] : Bench.Car != null ? Bench.Car.gameObject : Item(0);
                        int k = 0; foreach (var gu in root.GetComponentsInChildren<gumiscript>()) { Variants.Set(gu.gameObject, VKind.Tyre, byte.Parse(a[1])); k++; }
                        return "{\"tyres\":" + k + "}";
                    }
                    case "rowtyre":
                    {
                        var gu = Item(0).GetComponentInChildren<gumiscript>(); if (gu == null) return Err("no tyre");
                        return Row(new[] { gu.GetComponent<tosaveitemscript>().id });
                    }
                    case "grip":
                    {
                        // per wheel of the staged car: tyre type, on road, factor applied, friction stiffness now
                        // the staged car, else the bench's (cup place hands the car to the bench)
                        var carGo = Staged.Count > 0 && Staged[0] != null ? Staged[0] : Bench.Car != null ? Bench.Car.gameObject : null;
                        if (carGo == null) return Err("no car");
                        var rows = carGo.GetComponentsInChildren<wheelgraphicsscript>().Select(wg =>
                        {
                            Variants.Wheels.TryGetValue(wg, out var wi);
                            return "[" + (wi != null && wi.Tyre != null ? wi.Tyre.Tyre : 0) + "," + (wi != null && wi.LastRoad ? "true" : "false") + "," + N(wi != null ? wi.LastK : 1f) + "," + (wg.W != null ? N(wg.W.forwardFriction.stiffness) + "," + N(wg.W.sidewaysFriction.stiffness) : "null,null") + "]";
                        });
                        return "{\"wheels\":[" + string.Join(",", rows) + "]}";
                    }
                    case "rate": Spawning.Rate = F(a[1]); return "{\"rate\":" + N(Spawning.Rate) + "}";   // census only: our spawn chances × rate
                    case "spawnstats":
                    {
                        // census: the game's spawn calls seen by our hook, our parts and variants in the world, each with the
                        // distance to the nearest spawn spot (newRandomStuffSpawnScript) and to the player
                        var me = mainscript.s.player.transform.position;
                        var spots = UnityEngine.Object.FindObjectsOfType<newRandomStuffSpawnScript>(true);   // they switch themselves off at Start
                        var pois = UnityEngine.Object.FindObjectsOfType<poiScript>().OrderBy(x => (x.transform.position - me).sqrMagnitude).Take(6)
                            .Select(x => "[" + Js(x.name) + "," + N((x.transform.position - me).magnitude) + "," + x.GetComponentsInChildren<newRandomStuffSpawnScript>(true).Length + "," + V(x.transform.position) + "]");
                        float Near(Vector3 p) { float best = 1e9f; foreach (var sp in spots) best = Mathf.Min(best, (sp.transform.position - p).magnitude); return best; }
                        var rows = new List<string>();
                        foreach (var t in UnityEngine.Object.FindObjectsOfType<tosaveitemscript>())
                        {
                            byte blk = Variants.Get(t.gameObject, VKind.Block), core = Variants.Get(t.gameObject, VKind.Core), tyr = Variants.Get(t.gameObject, VKind.Tyre);
                            if (!Items.IsOurs(t.id) && blk == 0 && core == 0 && tyr == 0) continue;
                            var at = t.transform.position;
                            rows.Add("[" + Js(Items.IsOurs(t.id) ? Items.Def(t.id)?.Key ?? t.id.ToString() : blk != 0 ? "block" + blk + ":" + t.name : core != 0 ? "core" + core + ":" + t.name : "tyre" + tyr + ":" + t.name) + "," + N(Near(at)) + "," + N((at - me).magnitude) + "," + (t.GetComponentInParent<carscript>() != null ? "true" : "false") + "]");
                        }
                        return "{\"calls\":" + Spawning.Calls + ",\"ourSpawned\":" + Spawning.Spawned + ",\"variantsApplied\":" + Variants.Applied + ",\"spots\":" + spots.Length + ",\"pois\":[" + string.Join(",", pois) + "],\"cats\":{" + string.Join(",", Spawning.Cats.Select(kv => Js(kv.Key) + ":" + kv.Value)) + "},\"found\":[" + string.Join(",", rows) + "]}";
                    }
                    case "shotnear":
                    {
                        // cup shotnear <name> [ours|variant]: the nearest one to the player, as it lies, from 1.3 m off and 0.9 m up
                        var me = mainscript.s.player.transform.position; bool wantOurs = a.Length < 3 || a[2] == "ours";
                        tosaveitemscript best = null; float bd = 1e9f;
                        foreach (var t in UnityEngine.Object.FindObjectsOfType<tosaveitemscript>())
                        {
                            bool ours = Items.IsOurs(t.id), variant = Variants.Get(t.gameObject, VKind.Block) != 0 || Variants.Get(t.gameObject, VKind.Core) != 0 || Variants.Get(t.gameObject, VKind.Tyre) != 0;
                            if (wantOurs ? !ours : !variant) continue;
                            if (t.GetComponentInParent<carscript>() != null) continue;
                            float d = (t.transform.position - me).magnitude; if (d < bd) { bd = d; best = t; }
                        }
                        if (best == null) return Err("none loaded");
                        // from the far side of the item (the player's own body stood in the way of a camera on the near side)
                        var c = best.transform.position; var off = c - me; off.y = 0f; off = off.sqrMagnitude > 0.01f ? off.normalized : Vector3.forward;
                        var pos = c + off * 1.2f + Vector3.up * 1.0f;
                        var res = Render(a[1], pos, Quaternion.LookRotation(c - pos, Vector3.up), 45f);
                        return "{\"item\":" + Js(best.name) + ",\"at\":" + V(c) + ",\"dist\":" + N(bd) + ",\"shot\":" + res + "}";
                    }
                    case "patches":
                    {
                        // which Harmony patches sit on the methods the variants use
                        string Of(System.Reflection.MethodBase m)
                        {
                            var info = m != null ? HarmonyLib.Harmony.GetPatchInfo(m) : null;
                            if (info == null) return "[]";
                            return "[" + string.Join(",", info.Prefixes.Concat(info.Postfixes).Select(x => Js(x.owner + ":" + x.PatchMethod.DeclaringType.Name + "." + x.PatchMethod.Name))) + "]";
                        }
                        return "{\"engineUpdate\":" + Of(HarmonyLib.AccessTools.Method(typeof(enginescript), "Update")) + ",\"conditionRefresh\":" + Of(HarmonyLib.AccessTools.Method(typeof(coolantTankscript), "ConditionRefresh")) + ",\"engines\":" + Variants.Engines.Count + ",\"classes\":" + Plugin.PatchClasses + ",\"failed\":" + Plugin.PatchFailed + "}";
                    }
                    case "core":
                    {
                        // cup core <0|1|2> [n]: the staged car's radiator (or staged item n) becomes stock, aluminium or race
                        var rad = a.Length > 2 ? Item(int.Parse(a[2])) : Item(0).GetComponentInChildren<coolantTankscript>()?.gameObject;
                        if (rad == null) return Err("no radiator");
                        Variants.Set(rad, VKind.Core, byte.Parse(a[1]));
                        var ct = rad.GetComponent<coolantTankscript>();
                        if (ct != null) ct.ConditionRefresh();
                        int fanCount = rad.GetComponentsInChildren<Transform>(true).Count(t => t.name.StartsWith("CupFan"));
                        bool stockFan = ct != null && ct.Fan != null;
                        int stockVisible = stockFan ? ct.Fan.GetComponentsInChildren<Renderer>(true).Count(r => r.enabled) : 0;
                        return "{\"radiator\":" + Js(rad.name) + ",\"core\":" + Variants.Get(rad, VKind.Core) + ",\"value\":" + (ct != null ? N(ct.selectedValue) : "null") + ",\"fan\":" + (ct != null ? N(ct.selectedFanValue) : "null") + ",\"fans\":" + fanCount + ",\"stockFan\":" + (stockFan ? "true" : "false") + ",\"stockFanVisible\":" + stockVisible + "}";
                    }
                    case "rowradiator":
                    {
                        // a loose radiator of the same kind as the staged car's, into the row
                        var rad = Item(0).GetComponentInChildren<coolantTankscript>();
                        if (rad == null) return Err("no radiator");
                        return Row(new[] { rad.GetComponent<tosaveitemscript>().id });
                    }
                    case "block":
                    {
                        // cup block <0|1|2>: the staged car's engine becomes a stock, Sport or Race block (object data, as spawning does)
                        // cup block <0|1|2> [n]: staged item n (a loose engine in the row) instead
                        var car = a.Length > 2 ? null : Item(0).GetComponent<carscript>();
                        var eng = a.Length > 2 ? Item(int.Parse(a[2])) : car != null && car.EngineSlot != null && car.EngineSlot.hasPart() ? car.EngineSlot.part().gameObject : Item(0);
                        Variants.Set(eng, VKind.Block, byte.Parse(a[1]));
                        return "{\"engine\":" + Js(eng.name) + ",\"block\":" + Variants.Get(eng, VKind.Block) + ",\"data\":" + Js(BitConverter.ToString(Revamp.GetData(eng) ?? new byte[0])) + "}";
                    }
                    case "rinfo":
                    {
                        // rinfo <name part>: every mesh renderer in the scene with that in its name, and why it might not draw
                        var rows = UnityEngine.Object.FindObjectsOfType<MeshRenderer>().Where(r => r.name.IndexOf(a[1], StringComparison.OrdinalIgnoreCase) >= 0).Take(12).Select(r =>
                        {
                            var mf = r.GetComponent<MeshFilter>(); var m = mf != null ? mf.sharedMesh : null; var mat = r.sharedMaterial;
                            string path = r.name; for (var t = r.transform.parent; t != null && path.Length < 160; t = t.parent) path = t.name + "/" + path;
                            return "{\"path\":" + Js(path) + ",\"en\":" + (r.enabled ? 1 : 0) + ",\"act\":" + (r.gameObject.activeInHierarchy ? 1 : 0) + ",\"vis\":" + (r.isVisible ? 1 : 0) +
                                   ",\"off\":" + (r.forceRenderingOff ? 1 : 0) + ",\"layer\":" + r.gameObject.layer + ",\"verts\":" + (m != null ? m.vertexCount : -1) + ",\"tris\":" + (m != null ? m.triangles.Length / 3 : -1) +
                                   ",\"mbounds\":" + (m != null ? Js(m.bounds.ToString("F4")) : "null") + ",\"wbounds\":" + Js(r.bounds.ToString("F4")) + ",\"scale\":" + Js(r.transform.lossyScale.ToString("F3")) +
                                   ",\"mat\":" + Js(mat != null ? mat.name + " | " + mat.shader.name + " | q" + mat.renderQueue + (mat.HasProperty("_Color") ? " | " + mat.color : "") : "null") + ",\"mats\":" + r.sharedMaterials.Length + "}";
                        });
                        return "[" + string.Join(",", rows) + "]";
                    }
                    case "adopt":
                    {
                        // adopt: on a machine that did not stage it (a joiner), the car with most of our parts (else the nearest with our slots) becomes staged item 0
                        var me = mainscript.s.player.transform.position;
                        var c = UnityEngine.Object.FindObjectsOfType<carscript>().Where(x => x.transform.Find(Items.SlotDiff) != null)
                            .OrderByDescending(x => x.GetComponentsInChildren<partslotscript>(true).Count(sl => sl.name.StartsWith("CupSlot") && sl.hasPart())).ThenBy(x => (x.transform.position - me).sqrMagnitude).FirstOrDefault();
                        if (c == null) return "{\"adopted\":null}";
                        Staged.Clear(); Staged.Add(c.gameObject);
                        return "{\"adopted\":" + Js(c.name) + ",\"dist\":" + N((c.transform.position - me).magnitude) + "}";
                    }
                    case "spawnnear": { var g = mainscript.s.Spawn(itemdatabase.s.items[int.Parse(a[1])]); g.transform.position = Ahead(F(a[2]), F(a[3])) + Vector3.up * 0.4f; var gb = g.GetComponent<Rigidbody>(); if (gb != null) gb.position = g.transform.position; return "{\"spawned\":" + Js(g.name) + "}"; }
                    case "tunable": return "[" + string.Join(",", UnityEngine.Object.FindObjectsOfType<tosaveitemscript>().Where(t => (t.GetComponent<enginescript>() || t.GetComponent<coolantTankscript>()) && (t.transform.position - mainscript.s.player.transform.position).magnitude < 300f).Select(t => "[" + t.id + "," + Js(t.name) + "," + System.Math.Round(mainscript.GlobalFromUnityPos(t.transform.position).x) + "," + (Revamp.GetData(t.gameObject) is byte[] td ? "\"" + System.BitConverter.ToString(td) + "\"" : "null") + "," + (Revamp.Simulated(t.gameObject) ? "\"mine\"" : "\"copy\"") + "," + Js(t.attachable != null && t.attachable.attached ? "attached" : "loose") + "," + t.idInSave + "]")) + "]";
                    case "difffit":   // the staged car's floor over the differential's place, in car space
                    {
                        var dc = Item(0); var dt = dc.transform; var ds = dt.Find(Items.SlotDiff); if (ds == null) return Err("no diff slot"); var dp = dt.InverseTransformPoint(ds.position);
                        var dw = dc.GetComponentsInChildren<WheelCollider>(true).Where(w => w.radius >= 0.15f).Select(w => new { p = dt.InverseTransformPoint(w.transform.position), w }).Where(w => (w.p.z > 0f) == (dp.z > 0f)).ToList();
                        float dh = dw.Average(w => Geometry.HubY(w.p, w.w)); var dr = new List<string>();
                        foreach (float dz in new[] { -0.24f, -0.12f, 0f, 0.12f, 0.24f })
                        {
                            var xs = new[] { -0.28f, -0.1f, -0.05f, 0f, 0.05f, 0.1f, 0.28f };
                            var up = Geometry.BodyAbove(dc.gameObject, xs.Select(x => new Vector2(x, dp.z + dz)).ToArray(), dh - 0.35f, 1.2f);
                            dr.Add("\"" + dz.ToString("0.00") + ": " + string.Join(" ", up.Select(y => float.IsInfinity(y) ? "open" : y.ToString("0.000"))) + "\"");
                        }
                        return "{\"slotX\":" + N(dp.x) + ",\"slotY\":" + N(dp.y) + ",\"slotZ\":" + N(dp.z) + ",\"hub\":" + N(dh) + ",\"radius\":" + N(dw.Average(w => w.w.radius)) + ",\"floor\":[" + string.Join(",", dr) + "]}";
                    }
                    case "found": return "{\"spawned\":" + Spawning.Spawned + ",\"calls\":" + Spawning.Calls + ",\"here\":[" + string.Join(",", UnityEngine.Object.FindObjectsOfType<tosaveitemscript>().Where(t => Items.IsOurs(t.id) && (t.attachable == null || !t.attachable.attached)).Select(t => new { t.id, g = mainscript.GlobalFromUnityPos(t.transform.position) }).OrderBy(x => x.id).ThenBy(x => x.g.x).Select(x => "[" + x.id + "," + System.Math.Round(x.g.x) + "," + System.Math.Round(x.g.z) + "]")) + "],\"blocks\":[" + string.Join(",", UnityEngine.Object.FindObjectsOfType<tosaveitemscript>().Where(t => Variants.Get(t.gameObject, VKind.Block) != 0 || Variants.Get(t.gameObject, VKind.Core) != 0).Select(t => new { t.id, b = Variants.Get(t.gameObject, VKind.Block), c = Variants.Get(t.gameObject, VKind.Core), g = mainscript.GlobalFromUnityPos(t.transform.position), d = Revamp.GetData(t.gameObject), sim = Revamp.Simulated(t.gameObject) }).OrderBy(x => x.id).ThenBy(x => x.g.x).Select(x => "[" + x.id + "," + x.b + "," + x.c + "," + System.Math.Round(x.g.x) + "," + (x.d == null ? "\"no data\"" : "\"" + System.BitConverter.ToString(x.d) + "\"") + "," + (x.sim ? "\"mine\"" : "\"copy\"") + "]")) + "]}";
                    case "fields":
                    {
                        // fields <itemId> <ComponentType> [childName]: the public fields of that component on the prefab
                        var g = itemdatabase.s.items[int.Parse(a[1])]; var ty = typeof(mainscript).Assembly.GetType(a[2]);
                        var all = g.GetComponentsInChildren(ty, true).Where(c => a.Length < 4 || c.name == a[3]).Take(3);
                        return "[" + string.Join(",", all.Select(c => "{\"on\":" + Js(c.name) + ",\"f\":" + Fields(c) + "}")) + "]";
                    }
                    case "flip": Meshes.Flip = a[1] == "1"; return "{\"flip\":" + (Meshes.Flip ? "true" : "false") + "}";
                    case "meshtest": return MeshTest();
                    case "meshdump": return MeshDump(itemdatabase.s.items[int.Parse(a[1])], a[1], false);
                    case "baydump": return MeshDump(Item(0), a[1], true);   // the staged car as it stands, with every item on it (named "ITEM:...", ours "OURS:...")
                    case "ortho": return Ortho(a[1], Item(int.Parse(a[2])), new Vector3(F(a[3]), F(a[4]), F(a[5])), new Vector3(F(a[6]), F(a[7]), F(a[8])), F(a[9]));
                    case "cut": return Cut(int.Parse(a[1]), new Vector3(F(a[2]), F(a[3]), F(a[4])), new Vector3(F(a[5]), F(a[6]), F(a[7])), a.Length > 8 ? a[8] : "");
                    case "carb": return Carb(int.Parse(a[1]), new Vector3(F(a[2]), F(a[3]), F(a[4])), int.Parse(a[5]), a.Length > 6 ? F(a[6]) : 0f, a.Length > 7 ? F(a[7]) : 1f);
                    case "turbokit": return TurboKit(int.Parse(a[1]), new Vector3(F(a[2]), F(a[3]), F(a[4])), new Vector3(F(a[5]), F(a[6]), F(a[7])), new Vector3(F(a[8]), F(a[9]), F(a[10])), a.Length > 11 ? F(a[11]) : 0f);
                    case "hide": return Hide(int.Parse(a[1]), string.Join(" ", a.Skip(2)));
                    case "unmock": foreach (var g in Staged) if (g) foreach (var t in g.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("CarUpgradesMock")).ToList()) UnityEngine.Object.Destroy(t.gameObject); return "{\"ok\":true}";
                    case "tyres": return Tyres(a[1], a.Length > 2 ? F(a[2]) : 0.12f);
                    case "lugs": return Lugs(Item(int.Parse(a[1])));
                    case "mats": return MatsReport();
                }
                return Err("unknown cup command " + a[0]);
            }
            catch (Exception e) { return Err(e.ToString()); }
        }

        private static float F(string s) => float.Parse(s, Ic);
        private static string Err(string s) => "{\"error\":" + Js(s) + "}";
        private static string Js(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";
        private static string N(float f) => float.IsNaN(f) || float.IsInfinity(f) ? "null" : f.ToString("R", Ic);
        private static string V(Vector3 v) => "[" + N(v.x) + "," + N(v.y) + "," + N(v.z) + "]";
        private static string Evidence(string file)
        {
            var dir = Path.Combine(BepInEx.Paths.BepInExRootPath, "tldrevamp-evidence");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, file);
        }

        // ------------------------------------------------------------------ dump

        /// Public fields of a game script that are numbers, flags, text, enums, vectors, curves or text arrays;
        /// object references as their name.
        private static string Fields(object o)
        {
            if (o == null) return "null";
            var parts = new List<string>();
            foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object v;
                try { v = f.GetValue(o); } catch { continue; }
                string s = Value(v, f.FieldType);
                if (s != null) parts.Add(Js(f.Name) + ":" + s);
            }
            return "{" + string.Join(",", parts) + "}";
        }

        private static string Value(object v, Type t)
        {
            if (v == null) return typeof(UnityEngine.Object).IsAssignableFrom(t) ? "null" : null;
            switch (v)
            {
                case float f: return N(f);
                case int i: return i.ToString(Ic);
                case uint u: return u.ToString(Ic);
                case bool b: return b ? "true" : "false";
                case string s: return Js(s);
                case Enum e: return Js(e.ToString());
                case Vector3 v3: return V(v3);
                case string[] sa: return "[" + string.Join(",", sa.Select(Js)) + "]";
                case float[] fa: return "[" + string.Join(",", fa.Select(N)) + "]";
                case AnimationCurve c: return "[" + string.Join(",", c.keys.Select(k => "[" + N(k.time) + "," + N(k.value) + "]")) + "]";
                case UnityEngine.Object uo: return uo ? Js(uo.name) : "null";
            }
            return null;
        }

        private static string Tank(tankscript t)
        {
            if (t == null || t.F == null) return "null";
            return "{\"maxC\":" + N(t.F.maxC) + ",\"fluids\":[" + string.Join(",", (t.F.fluids ?? new List<mainscript.fluid>()).Select(f => "[" + Js(f.type.ToString()) + "," + N(f.amount) + "]")) + "]}";
        }

        private static string Slots(GameObject g)
        {
            return "[" + string.Join(",", g.GetComponentsInChildren<partslotscript>(true).Select(s =>
                "{\"go\":" + Js(s.name) + ",\"tipus\":" + Value(s.tipus ?? new string[0], typeof(string[])) + ",\"maintipus\":" + Value(s.maintipus ?? new string[0], typeof(string[])) +
                ",\"part\":" + Js(s.parts != null && s.parts.Count > 0 && s.parts[0] ? s.parts[0].name : "") + ",\"local\":" + V(g.transform.InverseTransformPoint(s.transform.position)) + "}")) + "]";
        }

        private static string Bounds(GameObject g)
        {
            var rs = g.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return "null";
            // local-space bounds from each renderer's mesh bounds (works on prefabs, which are not placed)
            var inv = g.transform.worldToLocalMatrix;
            bool any = false; Bounds b = default;
            foreach (var r in rs)
            {
                Bounds lb; Matrix4x4 m;
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) { lb = mf.sharedMesh.bounds; m = inv * r.transform.localToWorldMatrix; }
                else if (r is SkinnedMeshRenderer sk && sk.sharedMesh != null) { lb = sk.sharedMesh.bounds; m = inv * r.transform.localToWorldMatrix; }
                else continue;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            if (!any) return "null";
            var shaders = rs.SelectMany(r => r.sharedMaterials).Where(x => x).Select(x => x.shader ? x.shader.name : "?").Distinct();
            return "{\"center\":" + V(b.center) + ",\"size\":" + V(b.size) + ",\"renderers\":" + rs.Length + ",\"shaders\":[" + string.Join(",", shaders.Select(Js)) + "]}";
        }

        private static string Wheels(GameObject g)
        {
            return "[" + string.Join(",", g.GetComponentsInChildren<WheelCollider>(true).Select(w =>
            {
                var s = w.suspensionSpring; var ff = w.forwardFriction; var sf = w.sidewaysFriction;
                return "{\"go\":" + Js(w.name) + ",\"local\":" + V(g.transform.InverseTransformPoint(w.transform.position)) + ",\"radius\":" + N(w.radius) + ",\"mass\":" + N(w.mass) +
                       ",\"susDist\":" + N(w.suspensionDistance) + ",\"spring\":" + N(s.spring) + ",\"damper\":" + N(s.damper) + ",\"target\":" + N(s.targetPosition) +
                       ",\"forceApp\":" + N(w.forceAppPointDistance) + ",\"center\":" + V(w.center) + ",\"damping\":" + N(w.wheelDampingRate) +
                       ",\"fwd\":[" + N(ff.extremumSlip) + "," + N(ff.extremumValue) + "," + N(ff.asymptoteSlip) + "," + N(ff.asymptoteValue) + "," + N(ff.stiffness) + "]" +
                       ",\"side\":[" + N(sf.extremumSlip) + "," + N(sf.extremumValue) + "," + N(sf.asymptoteSlip) + "," + N(sf.asymptoteValue) + "," + N(sf.stiffness) + "]}";
            })) + "]";
        }

        private static string Dump()
        {
            var db = itemdatabase.s; var ms = mainscript.s;
            if (db == null || ms == null) return Err("not in a world");
            var sb = new StringBuilder();
            sb.Append("{\"items\":[");
            bool first = true;
            for (int id = 0; id < db.items.Length; id++)
            {
                var g = db.items[id];
                if (g == null) continue;
                var e = g.GetComponentInChildren<enginescript>(true);
                var c = g.GetComponentInChildren<coolantTankscript>(true);
                var gu = g.GetComponentInChildren<gumiscript>(true);
                var wh = g.GetComponentInChildren<wheelscript>(true);
                var car = g.GetComponent<carscript>() ?? g.GetComponentInChildren<carscript>(true);
                var att = g.GetComponent<attachablescript>();
                var mass = g.GetComponent<massScript>();
                var pc = g.GetComponent<partconditionscript>();
                if (!first) sb.Append(",\n"); first = false;
                sb.Append("{\"id\":" + id + ",\"name\":" + Js(g.name));
                if (att != null) sb.Append(",\"tipus\":" + Value(att.tipus ?? new string[0], typeof(string[])) + ",\"maintipus\":" + Value(att.maintipus ?? new string[0], typeof(string[])));
                if (mass != null) { float om = 0; try { om = mass.OwnMass(); } catch { } sb.Append(",\"ownMass\":" + N(om)); }
                if (pc != null) sb.Append(",\"cond\":" + Js(pc.state.ToString()));
                if (e != null)
                    sb.Append(",\"engine\":" + Fields(e) + ",\"oilTank\":" + Tank(e.T) + ",\"fuelUse\":[" + string.Join(",", (e.FuelConsumption?.fluids ?? new List<mainscript.fluid>()).Select(f => "[" + Js(f.type.ToString()) + "," + N(f.amount) + "]")) + "]" +
                              ",\"bounds\":" + Bounds(g) + ",\"slots\":" + Slots(g));
                if (c != null) sb.Append(",\"radiator\":" + Fields(c) + ",\"coolantTank\":" + Tank(c.coolant) + ",\"bounds\":" + Bounds(g));
                if (gu != null) sb.Append(",\"tyre\":" + Fields(gu) + ",\"bounds\":" + Bounds(g));
                if (wh != null) sb.Append(",\"wheel\":" + Fields(wh));
                if (car != null)
                    sb.Append(",\"car\":{\"kerekagy\":" + Js(car.kerekagyType.ToString()) + ",\"diff\":" + N(car.differentialRatio) + ",\"steer\":" + N(car.steerAngle) +
                              ",\"gears\":[" + string.Join(",", (car.gears ?? new carscript.gearc[0]).Select(x => N(x.ratio))) + "]" +
                              ",\"engineSlot\":" + (car.EngineSlot ? "{\"tipus\":" + Value(car.EngineSlot.tipus ?? new string[0], typeof(string[])) + ",\"local\":" + V(g.transform.InverseTransformPoint(car.EngineSlot.transform.position)) + "}" : "null") +
                              ",\"coolantSlot\":" + (car.coolantSlot ? Value(car.coolantSlot.tipus ?? new string[0], typeof(string[])) : "null") +
                              ",\"wheels\":" + Wheels(g) + ",\"bounds\":" + Bounds(g) + "}");
                sb.Append("}");
            }
            sb.Append("],\n\"categories\":[");
            for (int k = 0; k < db.categories.Length; k++)
            {
                var cat = db.categories[k];
                if (k > 0) sb.Append(",");
                sb.Append(cat == null ? "null" : "{\"k\":" + Js(((itemdatabase.k)k).ToString()) + ",\"items\":" + Ints(cat.items) + ",\"chances\":" + Ints(cat.itemchances) +
                                                 ",\"cats\":" + Ints(cat.categories) + ",\"catChances\":" + Ints(cat.categorychances) + ",\"dependOnCar\":" + (cat.dependOnCar ? "true" : "false") + "}");
            }
            sb.Append("],\n\"carTypeToCarID\":" + Ints(db.carTypeToCarID));
            sb.Append(",\n\"main\":{");
            var mf = typeof(mainscript).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.FieldType == typeof(float) && System.Text.RegularExpressions.Regex.IsMatch(f.Name, "Temp|Cool|Slip|Consumption|Velocity|Steam|Evaporate|rpmChange|Thermo|Heat", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            sb.Append(string.Join(",", mf.Select(f => Js(f.Name) + ":" + N((float)f.GetValue(ms)))));
            sb.Append(",\"kerekagy\":[" + string.Join(",", (ms.kerekagyProperties ?? new mainscript.kerekagyProperty[0]).Select((p, i) => "{\"i\":" + i + ",\"type\":" + Js(((mainscript.kerekagyTypes)i).ToString()) + ",\"radius\":" + N(p.radius) + ",\"mass\":" + N(p.mass) + ",\"slip1\":" + N(p.slip1) + ",\"slip2\":" + N(p.slip2) + "}")) + "]");
            sb.Append(",\"rpmChange\":" + N(mainscript.rpmChange) + "}");
            var nap = napszakvaltakozas.s;
            if (nap != null) sb.Append(",\n\"weather\":" + Fields(nap));
            sb.Append(",\n\"spawners\":" + Spawners());
            sb.Append(",\n\"liveCars\":[" + string.Join(",", UnityEngine.Object.FindObjectsOfType<carscript>().Select(c => "{\"name\":" + Js(c.name) + ",\"rbMass\":" + N(c.GetComponent<Rigidbody>() ? c.GetComponent<Rigidbody>().mass : -1) + ",\"wheels\":" + Wheels(c.gameObject) + "}")) + "]");
            sb.Append("}");
            File.WriteAllText(Evidence("cup-dump.json"), sb.ToString());
            return "{\"ok\":true,\"bytes\":" + sb.Length + "}";
        }

        /// Every car prefab's drivetrain and brake setup: which wheels are driven, steer, brake, take the handbrake.
        private static string Drive()
        {
            var db = itemdatabase.s; var rows = new List<string>();
            for (int id = 0; id < db.items.Length; id++)
            {
                var g = db.items[id]; if (g == null) continue;
                var c = g.GetComponent<carscript>(); if (c == null) continue;
                string L(List<WheelCollider> l) => "[" + string.Join(",", (l ?? new List<WheelCollider>()).Where(w => w).Select(w => Js(w.name))) + "]";
                var rb = g.GetComponent<Rigidbody>();
                rows.Add("{\"id\":" + id + ",\"name\":" + Js(g.name) + ",\"brakePower\":" + N(c.brakePower) + ",\"maxHandBrake\":" + N(c.maxHandBrake) +
                         ",\"diff\":" + N(c.differentialRatio) + ",\"drivenSlots\":" + (c.DrivenWheelSlots != null ? c.DrivenWheelSlots.Count : -1) +
                         ",\"driven\":" + L(c.WHDriven) + ",\"steer\":" + L(c.WHSteer) + ",\"invSteer\":" + L(c.WHInvSteer) + ",\"brake\":" + L(c.WHBrakeOnly) + ",\"hand\":" + L(c.WHHandBrake) +
                         ",\"rbMass\":" + N(rb ? rb.mass : -1) + "}");
            }
            File.WriteAllText(Evidence("cup-drive.json"), "[" + string.Join(",\n", rows) + "]");
            return "{\"cars\":" + rows.Count + "}";
        }

        /// Every engine prefab's renderers (for designing intakes per engine): name, mesh, readable, local centre/size.
        private static string EngParts()
        {
            var db = itemdatabase.s; var rows = new List<string>();
            for (int id = 0; id < db.items.Length; id++)
            {
                var g = db.items[id]; if (g == null || g.GetComponent<enginescript>() == null) continue;
                var inv = g.transform.worldToLocalMatrix;
                var rs = g.GetComponentsInChildren<MeshRenderer>(true).Select(r =>
                {
                    var mf = r.GetComponent<MeshFilter>(); var m = mf ? mf.sharedMesh : null;
                    if (m == null) return null;
                    var mm = inv * r.transform.localToWorldMatrix; var c = mm.MultiplyPoint3x4(m.bounds.center); var sz = Vector3.Scale(m.bounds.size, r.transform.lossyScale);
                    return "[" + Js(r.name) + "," + Js(m.name) + "," + (m.isReadable ? "true" : "false") + "," + m.vertexCount + "," + V(c) + "," + V(sz) + "," + Js(string.Join("+", r.sharedMaterials.Where(x => x).Select(x => x.name))) + "]";
                }).Where(x => x != null);
                rows.Add("{\"id\":" + id + ",\"name\":" + Js(g.name) + ",\"renderers\":[" + string.Join(",", rs) + "]}");
            }
            File.WriteAllText(Evidence("cup-engparts.json"), "[" + string.Join(",\n", rows) + "]");
            return "{\"engines\":" + rows.Count + "}";
        }

        /// A turbo with its plumbing on staged item n's engine (local space of the engine): the turbo at p, a charge pipe from
        /// the compressor outlet to the intake point i (ending in a flange), the hot side from the exhaust point x into
        /// the turbine; an air inlet horn on the compressor. yaw turns the turbo about Y.
        private static string TurboKit(int n, Vector3 p, Vector3 intake, Vector3 exhaust, float yaw)
        {
            var g = Item(n); var car = g.GetComponent<carscript>();
            var host = n == 0 && car && car.EngineSlot && car.EngineSlot.hasPart() ? car.EngineSlot.part().gameObject : g;
            var turbo = Build("turbo", host);
            turbo.transform.SetParent(host.transform, false); turbo.transform.localPosition = p; turbo.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            var alu = Mat(host, new Color(0.8f, 0.8f, 0.82f), 0.25f, 0.45f);
            var iron = Mat(host, new Color(0.3f, 0.28f, 0.26f), 0.2f, 0.25f);
            var hose = Mat(host, new Color(0.1f, 0.1f, 0.1f), 0.05f, 0.2f);
            var root = new GameObject("CarUpgradesMock_turbopipes").transform; root.SetParent(host.transform, false);
            Vector3 comp = p + Quaternion.Euler(0, yaw, 0) * new Vector3(0.15f, 0.13f, 0.05f);     // the outlet pipe's end on the turbo model
            Vector3 turb = p + Quaternion.Euler(0, yaw, 0) * new Vector3(0f, -0.06f, -0.06f);
            List<Vector3> Curve(Vector3 a0, Vector3 a1, Vector3 b1, Vector3 b0) { var l = new List<Vector3>(); for (int i = 0; i <= 20; i++) { float t = i / 20f, u = 1 - t; l.Add(u * u * u * a0 + 3 * u * u * t * a1 + 3 * u * t * t * b1 + t * t * t * b0); } return l; }
            float up = Mathf.Max(comp.y, intake.y) + 0.12f;
            Part(root, Sweep(Curve(comp, new Vector3(comp.x, up, comp.z), new Vector3(intake.x, up, intake.z), intake), 0.026f, 12), alu, Vector3.zero, Quaternion.identity);
            Part(root, Box(new Vector3(0.36f, 0.06f, 0.07f)), alu, intake + Vector3.down * 0.03f, Quaternion.identity);   // intake plenum along the head
            Part(root, Cyl(0.034f, 0.025f), hose, intake, Quaternion.identity);                                           // the hose joint on the plenum
            Part(root, Sweep(Curve(exhaust, exhaust + (turb - exhaust) * 0.3f + Vector3.down * 0.05f, turb + Vector3.down * 0.05f, turb), 0.022f, 10), iron, Vector3.zero, Quaternion.identity);
            return "{\"on\":" + Js(host.name) + "}";
        }

        /// Cuts a box out of the engine's own meshes (engine-local centre c, size sz): each renderer's mesh (all readable in
        /// this game) is copied without the triangles whose centre falls in the box. Only renderers whose name contains
        /// `only` when given. This is how a fitted intake replaces the stock air cleaner in place.
        private static string Cut(int n, Vector3 c, Vector3 sz, string only)
        {
            var host = EngineOr(n); var box = new Bounds(c, sz); var inv = host.transform.worldToLocalMatrix; int cut = 0, kept = 0;
            foreach (var mf in host.GetComponentsInChildren<MeshFilter>())
            {
                if (only != "" && mf.name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (mf.name.StartsWith("mock") || mf.GetComponentInParent<Transform>().name.StartsWith("CarUpgradesMock")) continue;
                var m = mf.sharedMesh; if (m == null || !m.isReadable) continue;
                var mm = inv * mf.transform.localToWorldMatrix; var v = m.vertices; var copy = UnityEngine.Object.Instantiate(m); bool any = false;
                for (int sub = 0; sub < m.subMeshCount; sub++)
                {
                    var tri = m.GetTriangles(sub); var keep = new List<int>(tri.Length);
                    for (int i = 0; i < tri.Length; i += 3)
                    {
                        var ctr = mm.MultiplyPoint3x4((v[tri[i]] + v[tri[i + 1]] + v[tri[i + 2]]) / 3f);
                        if (box.Contains(ctr)) { cut++; any = true; continue; }
                        keep.Add(tri[i]); keep.Add(tri[i + 1]); keep.Add(tri[i + 2]); kept++;
                    }
                    copy.SetTriangles(keep, sub);
                }
                if (any) mf.sharedMesh = copy; else UnityEngine.Object.Destroy(copy);
            }
            return "{\"cut\":" + cut + ",\"kept\":" + kept + "}";
        }

        /// A race carburettor in place: one or two twin-choke bodies on a short manifold, each with two velocity stacks.
        private static string Carb(int n, Vector3 at, int bodies, float yaw, float scale)
        {
            var host = EngineOr(n);
            var alu = Mat(host, new Color(0.78f, 0.78f, 0.8f), 0.25f, 0.45f);
            var dark = Mat(host, new Color(0.25f, 0.25f, 0.26f), 0.2f, 0.3f);
            var root = new GameObject("CarUpgradesMock_carb").transform;
            root.SetParent(host.transform, false); root.localPosition = at; root.localRotation = Quaternion.Euler(0, yaw, 0); root.localScale = Vector3.one * scale;
            var stack = Lathe(new[] { new Vector2(0.019f, 0), new Vector2(0.019f, 0.045f), new Vector2(0.023f, 0.065f), new Vector2(0.03f, 0.078f), new Vector2(0.028f, 0.08f) });
            float w = 0.095f;
            for (int b = 0; b < bodies; b++)
            {
                float x = (b - (bodies - 1) * 0.5f) * w * 1.15f;
                Part(root, Box(new Vector3(w * 0.9f, 0.035f, 0.075f)), dark, new Vector3(x, -0.02f, 0), Quaternion.identity);   // manifold runner
                Part(root, Box(new Vector3(w, 0.06f, 0.07f)), alu, new Vector3(x, 0.025f, 0), Quaternion.identity);             // the carb body
                Part(root, Cyl(0.012f, 0.03f), alu, new Vector3(x + w * 0.5f, 0.02f, 0.02f), Quaternion.Euler(0, 0, 90));        // linkage boss
                for (int k = 0; k < 2; k++) Part(root, stack, alu, new Vector3(x + (k - 0.5f) * 0.045f, 0.055f, 0), Quaternion.identity);
            }
            return "{\"on\":" + Js(host.name) + "}";
        }

        /// The components on an item prefab and its children (for picking a base prefab to clone new items from).
        private static string Comps(int id)
        {
            var g = itemdatabase.s.items[id]; if (g == null) return Err("no item");
            var rows = g.GetComponentsInChildren<Transform>(true).Select(t => "[" + Js(t.name) + ",[" + string.Join(",", t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => Js(c.GetType().Name))) + "]]");
            return "{\"name\":" + Js(g.name) + ",\"tree\":[" + string.Join(",", rows) + "]}";
        }

        /// Every mesh of an item prefab in the item's local space: vertices and triangles, to cup-mesh-<id>.json.
        private static string MeshDump(GameObject g, string id, bool live)
        {
            if (g == null) return Err("no item");
            var inv = g.transform.worldToLocalMatrix; var parts = new List<string>();
            foreach (var mf in g.GetComponentsInChildren<MeshFilter>(!live))
            {
                var m = mf.sharedMesh; if (m == null || !m.isReadable) continue;
                if (live && (!(mf.GetComponent<Renderer>()?.enabled ?? false))) continue;
                string pre = !live ? "" : mf.GetComponentInParent<CupPart>() != null ? "OURS:" : mf.GetComponentInParent<tosaveitemscript>()?.gameObject != g ? "ITEM:" : "";
                for (var up = mf.transform; live && up != null; up = up.parent) if (up.name == "CupTopMount") pre = "MOUNT:";
                var mm = inv * mf.transform.localToWorldMatrix;
                var vs = m.vertices.Select(v => mm.MultiplyPoint3x4(v)).Select(v => N((float)Math.Round(v.x, 4)) + "," + N((float)Math.Round(v.y, 4)) + "," + N((float)Math.Round(v.z, 4)));
                parts.Add("{\"name\":" + Js(pre + mf.name) + ",\"v\":[" + string.Join(",", vs) + "],\"t\":[" + string.Join(",", m.triangles) + "]}");
            }
            File.WriteAllText(Evidence("cup-mesh-" + id + ".json"), "[" + string.Join(",\n", parts) + "]");
            return "{\"meshes\":" + parts.Count + "}";
        }

        /// An orthographic picture: camera at c, looking at t (item n's local space), `size` = half the view height in m.
        private static string Ortho(string name, GameObject g, Vector3 c, Vector3 t, float size)
        {
            var pos = g.transform.TransformPoint(c); var tgt = g.transform.TransformPoint(t);
            _orthoSize = size;
            try { return Render(name, pos, Quaternion.LookRotation(tgt - pos, Mathf.Abs(Vector3.Dot((tgt - pos).normalized, Vector3.up)) > 0.95f ? g.transform.forward : Vector3.up), 30f); }
            finally { _orthoSize = 0f; }
        }
        private static float _orthoSize;

        /// A bent pipe, a lathe and a box 3 m ahead of the player (to check the mesh library's winding in the game).
        private static string MeshTest()
        {
            if (Staged.Count == 0) Staged.Add(null);
            var root = new GameObject("CarUpgradesMeshTest"); root.transform.position = Ahead(0f, 3f) + Vector3.up * 0.6f; root.transform.rotation = Facing(0f);
            var any = itemdatabase.s.items[155];
            var m = Meshes.Mat(any, new Color(0.8f, 0.8f, 0.82f), 0.25f, 0.45f);
            var path = Meshes.Route(new[] { new Vector3(-0.6f, 0, 0), new Vector3(-0.1f, 0, 0), new Vector3(-0.1f, 0.4f, 0), new Vector3(0.4f, 0.4f, 0.3f) }, 0.12f);
            Meshes.Part(root.transform, Meshes.Pipe(path, 0.03f), m, Vector3.zero, Quaternion.identity);
            Meshes.Part(root.transform, Meshes.Lathe(new[] { new Vector2(0, 0), new Vector2(0.1f, 0), new Vector2(0.1f, 0.15f), new Vector2(0.06f, 0.2f), new Vector2(0, 0.2f) }), m, new Vector3(0.5f, -0.3f, 0), Quaternion.identity);
            Meshes.Part(root.transform, Meshes.Box(new Vector3(0.2f, 0.1f, 0.3f)), m, new Vector3(-0.5f, -0.3f, 0), Quaternion.identity);
            Meshes.Part(root.transform, Meshes.Helix(0.05f, 0.007f, 0f, 0.3f, 6), m, new Vector3(0f, -0.4f, 0.2f), Quaternion.identity);
            Staged.Add(root);
            return "{\"staged\":" + (Staged.Count - 1) + "}";
        }

        // ------------------------------------------------------------------ M1: fitting parts on the staged car

        private static partslotscript SlotOn(string name)
        {
            var car = Item(0);
            foreach (var sl in car.GetComponentsInChildren<partslotscript>()) if (sl.name == name) return sl;   // active ones: a Golf holds both its engines, one hidden
            return null;
        }

        /// A new part of ours, spawned and fitted into the staged car's slot (the game's own Craft).
        private static string Fit(int id, string slotName)
        {
            var slot = SlotOn(slotName); if (slot == null) return Err("no slot " + slotName);
            var g = UnityEngine.Object.Instantiate(itemdatabase.s.items[id], slot.transform.position + Vector3.up, Quaternion.identity);
            g.GetComponent<tosaveitemscript>()?.FStart();
            var att = g.GetComponent<attachablescript>();
            bool can = slot.CanCraft(att);
            if (!can) { UnityEngine.Object.Destroy(g); return "{\"fitted\":false,\"why\":\"CanCraft false\"}"; }
            slot.Craft(att);
            return "{\"fitted\":" + (slot.hasPart() && slot.part() == att ? "true" : "false") + ",\"slot\":" + Js(slot.name) + "}";
        }

        /// A player's own steps (fpscontroller): take <slot>: off the car into the hand; grab <name>: the nearest loose one into
        /// the hand; drop; fitheld <slot>: what is in the hand goes into the slot.
        private static string Hand(string what, string arg)
        {
            var pl = mainscript.s.player;
            // `cup step <part name | slot>`: stand an arm's length from it, as a player who wants it would
            void Step(Vector3 to) { var f = pl.transform.position - to; f.y = 0f; if (f.sqrMagnitude < 0.01f) f = Vector3.forward; pl.Teleport(to + f.normalized * 0.8f + Vector3.up * 0.5f); }
            if (what == "step")
            {
                var me = pl.transform.position; var there = SlotOn(arg) is partslotscript st ? st.transform : UnityEngine.Object.FindObjectsOfType<attachablescript>().Where(x => x.name.Contains(arg) && !x.attached).OrderBy(x => (x.transform.position - me).sqrMagnitude).FirstOrDefault()?.transform;
                if (there == null) return Err("nothing called " + arg); Step(there.position); return "{\"was\":" + N((me - there.position).magnitude) + "}";
            }
            if (what == "drop") { pl.Drop(); return "{\"held\":" + (pl.pickedUp != null ? "true" : "false") + "}"; }
            if (what == "grab")
            {
                var at = pl.transform.position;
                var p = UnityEngine.Object.FindObjectsOfType<attachablescript>().Where(x => x.name.Contains(arg) && !x.attached)
                    .OrderBy(x => (x.transform.position - at).sqrMagnitude).FirstOrDefault();
                if (p == null) return Err("no loose " + arg);
                float d = (p.transform.position - at).magnitude; var rb = p.GetComponent<Rigidbody>(); float v = rb != null ? rb.velocity.magnitude : 0f;
                LookAt(pl, p.transform.position);
                pl.Pickup(p.tosave.P, p.transform.position); return "{\"held\":" + Js(p.name) + ",\"wasAway\":" + d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ",\"speed\":" + v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "}";
            }
            var slot = SlotOn(arg); if (slot == null) return Err("no slot " + arg);
            if (what == "take")
            {
                if (!slot.hasPart()) return Err("nothing in " + arg);
                var p = slot.part(); LookAt(pl, p.transform.position); if (!slot.UnCraft()) return Err("does not come off");
                pl.Pickup(p.tosave.P, p.transform.position); return "{\"held\":" + Js(p.name) + "}";
            }
            var held = pl.pickedUp; if (held == null) return Err("nothing in the hand");
            if (!slot.CanCraft(held.tosave.attachable)) return Err("CanCraft false");
            pl.Drop(); slot.Craft(held.tosave.attachable);
            return "{\"fitted\":" + (slot.hasPart() && slot.part() == held.tosave.attachable ? "true" : "false") + "}";
        }

        /// The hand pulls what it holds to where the player looks, and lets go of what is over 1.25 m from there.
        private static void LookAt(fpscontroller pl, Vector3 at)
        {
            var look = Quaternion.LookRotation(at - pl.Th.position).eulerAngles; float pitch = look.x > 180f ? look.x - 360f : look.x;
            pl.BodyRot.eulerAngles = new Vector3(0f, look.y, 0f); pl.FxRot = 0f; pl.FyRot = pitch; pl.Th.localEulerAngles = new Vector3(pitch, 0f, 0f);
        }

        /// `cup aim [name]`: from how many places around the staged car a player can aim at each mounting box (the game's own
        /// ray: the first thing on useLayer within FrayRange must be the box), standing and crouched, and the same for the
        /// car's own slots, knobs and caps with our boxes there and away: a box of ours must not hide them.
        private static string Aim(string only)
        {
            var car = Item(0); var pl = mainscript.s.player; Physics.SyncTransforms();
            var ours = car.GetComponentsInChildren<partslotscript>().Where(x => x.name.StartsWith("CupSlot_")).ToList();
            var all = new List<(string N, Collider C, bool Ours)>();
            foreach (var x in ours) all.Add((x.name, x.GetComponent<Collider>(), true));
            foreach (var x in car.GetComponentsInChildren<partslotscript>()) if (!x.name.StartsWith("CupSlot_") && x.GetComponent<Collider>() != null) all.Add(((x.hasPart() ? "slot(full) " : "slot ") + x.name, x.GetComponent<Collider>(), false));
            foreach (var x in car.GetComponentsInChildren<usablescript>()) if (x.GetComponent<Collider>() != null) all.Add(("use " + x.name, x.GetComponent<Collider>(), false));
            foreach (var x in car.GetComponentsInChildren<tankcapscript>()) if (x.GetComponent<Collider>() != null) all.Add(("cap " + x.name, x.GetComponent<Collider>(), false));
            foreach (var x in car.GetComponentsInChildren<attachablescript>()) if (x.slot != null) { var c = x.GetComponentsInChildren<Collider>().FirstOrDefault(y => y.enabled && ((1 << y.gameObject.layer) & pl.useLayer) != 0 && y.GetComponent<partslotscript>() == null); if (c != null) all.Add(("part " + x.name, c, false)); }
            float ground = Physics.Raycast(car.transform.position + Vector3.up * 0.3f + car.transform.right * 2.2f, Vector3.down, out var gh, 5f, ~0, QueryTriggerInteraction.Ignore) ? gh.point.y : car.transform.position.y;
            var eyes = new List<(Vector3 P, bool Low)>();
            for (float ex = -3.2f; ex <= 3.2f; ex += 0.4f) for (float ez = -4.4f; ez <= 4.4f; ez += 0.4f) foreach (var h in new[] { 1.65f, 0.85f })
            {
                var p = car.transform.TransformPoint(new Vector3(ex, 0f, ez)); p.y = ground + h;
                var foot = new Vector3(p.x, ground + 0.35f, p.z);
                if (Physics.CheckCapsule(foot, p, 0.22f, ~0, QueryTriggerInteraction.Ignore)) continue;   // the player can't stand there
                eyes.Add((p, h < 1f));
            }
            int Count(Collider c, out int low)
            {
                int hi = 0; low = 0; var b = c.bounds;
                foreach (var e in eyes)
                {
                    if ((b.ClosestPoint(e.P) - e.P).sqrMagnitude > pl.FrayRange * pl.FrayRange) continue;
                    bool ok = false;
                    for (int i = -1; i <= 1 && !ok; i++) for (int j = -1; j <= 1 && !ok; j++) for (int k = -1; k <= 1 && !ok; k++)
                    {
                        var to = b.center + new Vector3(i * b.extents.x, j * b.extents.y, k * b.extents.z) * 0.6f;
                        if (Physics.Raycast(e.P, to - e.P, out var hit, pl.FrayRange, pl.useLayer) && hit.collider == c) ok = true;
                    }
                    if (ok) { if (e.Low) low++; else hi++; }
                }
                return hi;
            }
            var with = all.Select(x => { int l; int h = x.C.gameObject.activeInHierarchy ? Count(x.C, out l) : (l = 0); return (h, l); }).ToList();
            var rows = new List<string>();
            for (int i = 0; i < all.Count; i++)
            {
                if (only.Length > 0 && !all[i].N.Contains(only)) continue;
                if (all[i].Ours)
                {
                    // with the mounting help (Mounting.cs): places to stand from where aiming at it is enough
                    var at = all[i].C.transform.position; int hs = 0, hl = 0; string way = null; var spots = new List<(float S, Vector3 P)>();
                    foreach (var e in eyes)
                    {
                        float dd = (at - e.P).magnitude; if (dd > (all[i].N == Items.SlotDiff ? 2.7f : 2.3f)) continue; float score = Mathf.Abs(dd - 1.5f) + (Physics.CheckCapsule(new Vector3(e.P.x, ground + 0.5f, e.P.z), e.P, 0.38f, ~0, QueryTriggerInteraction.Ignore) ? 5f : 0f); var wy = Mounting.InTheWay(e.P, all[i].C.GetComponent<partslotscript>());
                        if (wy != null) { way = wy; continue; }
                        if (e.Low) hl++; else hs++; if (!e.Low) spots.Add((score, e.P));
                    }
                    if (hs > 0) _stand[all[i].N] = spots.OrderBy(x => x.S).Select(x => x.P - Vector3.up * (x.P.y - ground)).ToList();
                    rows.Add(all[i].N + " ray " + (with[i].h + with[i].l) + " | help stand " + hs + " crouch " + hl + (way != null ? " (" + way + " in the way from elsewhere)" : "")); continue;
                }
                int h = Count(all[i].C, out int l); int was = h + l, now = with[i].h + with[i].l;
                if (now < was * 0.8f || only.Length > 0) rows.Add("STOCK " + all[i].N + " " + was + " -> " + now);
            }
            return "{\"eyes\":" + eyes.Count + ",\"reach\":" + N(pl.FrayRange) + ",\"scan\":" + N(mainscript.s.defScanRadius) + ",\"targets\":" + all.Count + ",\"rows\":[" + string.Join(",", rows.Select(Js)) + "]}";
        }

        /// `cup ce wheels <forward> <width>` | `engine <k>` | `axle` | `awd` | `status`: the Car Editor mod's own functions on the
        /// staged car (its panel calls the same), to see both mods on one car.
        private static string CarEd(string[] a)
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "CarEditor"); if (asm == null && a[1] != "status") return Err("no Car Editor");
            const System.Reflection.BindingFlags F1 = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var car = Item(0).GetComponent<carscript>();
            Type T(string n) => asm.GetType("CarEditor." + n, true); object Call(Type t, string m, object on, params object[] x) => t.GetMethod(m, F1).Invoke(on, x);
            if (a[1] == "wheels")
            {
                var cw = Call(T("CarWheels"), "Of", null, car); var v = T("CarWheels").GetNestedType("Value", F1);
                Call(T("CarWheels"), "SetAxle", cw, 1, Enum.Parse(v, "Forward"), F(a[2])); Call(T("CarWheels"), "SetAxle", cw, 1, Enum.Parse(v, "Width"), F(a[3]));
            }
            else if (a[1] == "engine") { var k = T("EngineTune").GetNestedType("Kind", F1); Call(T("EngineTune"), "Set", null, car.Engine, Call(T("EngineTune"), "Of", null, Enum.Parse(k, "Torque")), (float?)F(a[2])); }
            else if (a[1] == "axle")
            {
                var spec = Call(T("Data"), "Car", null, car); var l = (System.Collections.IList)T("CarSpec").GetField("Axles", F1).GetValue(spec);
                l.Add(Call(T("Axles"), "NewSpec", null, car, (byte)9, 1)); Call(T("Axles"), "Apply", null, car, spec, false); Call(T("Data"), "CarChanged", null, car);
            }
            else if (a[1] == "awd") foreach (var w in car.GetComponentsInChildren<WheelCollider>()) if (w.radius > 0.15f) T("Axles").GetMethods(F1).First(x => x.Name == "SetRoles" && x.GetParameters()[1].ParameterType == typeof(WheelCollider)).Invoke(null, new object[] { car, w, (byte)((byte)Call(T("Axles"), "RolesOf", null, car, w) | 1) });
            var rows = new List<string>(); var wh = car.GetComponentsInChildren<WheelCollider>().Where(w => w.radius > 0.15f).ToList();
            foreach (var s in car.GetComponentsInChildren<partslotscript>().Where(Mounting.IsPlace))
            {
                var p = car.transform.InverseTransformPoint(s.transform.position); var near = wh.OrderBy(w => { var q = car.transform.InverseTransformPoint(w.transform.position) - p; q.y = 0f; return q.sqrMagnitude; }).First();
                var o = p - car.transform.InverseTransformPoint(near.transform.position); rows.Add(s.name + (s.hasPart() ? "*" : "") + " " + near.name + " " + o.x.ToString("0.00") + " " + o.z.ToString("0.00"));
            }
            return "{\"wheels\":" + wh.Count + ",\"driven\":" + car.WHDriven.Count(w => w != null && w.radius > 0.15f) + ",\"own\":" + car.WHDriven.Count(w => w != null && w.radius > 0.15f && CupLinkGeo.Own(car, w)) + ",\"brakes\":" + CupBrakes.StatusOf(car) + ",\"places\":[" + string.Join(",", rows.Select(Js)) + "]}";
        }

        static readonly Dictionary<string, List<Vector3>> _stand = new Dictionary<string, List<Vector3>>();
        internal static int Press;   // 1 = the mount key let go, 2 = pressed: for one frame, as the player's own hand would
        [HarmonyLib.HarmonyPatch(typeof(inputscript), "Update")]
        internal static class PressKey { static void Postfix(inputscript __instance) { if (Press == 0) return; if (Press == 1) __instance.mountUp = true; else __instance.mountDown = true; Press = 0; } }

        /// `cup hold <slot> <item>`: a new part in the player's hand, the player beside the slot looking at it (a second
        /// call with the item 0 reads what the game offers now).
        private static string Hold(string slotName, int id)
        {
            var pl = mainscript.s.player; var slot = SlotOn(slotName); if (slot == null) return Err("no slot " + slotName);
            if (id > 0)
            {
                if (pl.pickedUp != null) pl.Drop();
                var p = pl.transform.position + pl.Th.forward * 0.7f;
                var g = UnityEngine.Object.Instantiate(itemdatabase.s.items[id], p, Quaternion.identity); g.GetComponent<tosaveitemscript>()?.FStart();
                pl.Pickup(g.GetComponent<pickupable>(), g.transform.position); return "{\"held\":" + (pl.pickedUp != null ? "true" : "false") + "}";
            }
            LookAt(pl, slot.transform.position); var h = pl.pickedUp; var sc = h != null ? h.tosave.attachable.Scan() : null;
            return "{\"held\":" + (h != null ? Js(h.name) : "null") + ",\"mount\":" + (pl.BcanMount ? "true" : "false") + ",\"scan\":" + (sc != null ? Js(sc.name) : "null") + ",\"away\":" + (h != null ? N((h.transform.position - slot.transform.position).magnitude) : "-1") + "}";
        }

        private static string Unfit(string slotName)
        {
            var slot = SlotOn(slotName); if (slot == null || !slot.hasPart()) return Err("nothing in " + slotName);
            var p = slot.part(); p.Detach();
            return "{\"detached\":" + Js(p.name) + ",\"slotHasPart\":" + (slot.hasPart() ? "true" : "false") + "}";
        }

        /// A knob on every fitted part of that kind in the staged car (height|stiff|switch), set as the game's Tuned/Turn does.
        private static string KnobSet(string kind, string which, float value)
        {
            int n = 0;
            foreach (var p in Item(0).GetComponentsInChildren<CupPart>(true))
            {
                var t = p.transform.Find(which == "height" ? Knobs.Height : which == "stiff" ? Knobs.Stiffness : Knobs.Switch);
                var u = t != null ? t.GetComponent<usablescript>() : null; if (u == null) continue;
                if (which == "switch") { if (u.currentTurnState != (int)value) u.Turn(); }
                else u.Tuned((value - u.tunedFloat) / (u.tuneSpeed == 0f ? 1f : u.tuneSpeed), syncinmulti: true);
                n++;
            }
            return "{\"knobs\":" + n + "}";
        }

        /// A diff lock switch stuck on the staged car's dashboard area (the game's attach to a point), on or off.
        private static string GlueSwitch(bool on)
        {
            var car = Item(0);
            var g = UnityEngine.Object.Instantiate(itemdatabase.s.items[9506], car.transform.TransformPoint(new Vector3(-0.1f, 0.35f, 0.55f)), car.transform.rotation * Quaternion.Euler(-20f, 180f, 0f));   // face toward the driver
            g.GetComponent<tosaveitemscript>()?.FStart();
            var point = new GameObject("CupTestDashPoint").transform; point.SetParent(car.transform, false); point.localPosition = new Vector3(-0.1f, 0.35f, 0.55f); point.localRotation = Quaternion.Euler(-20f, 180f, 0f);   // its face to the driver
            g.GetComponent<attachablescript>().Attach(point);
            var u = g.transform.Find(Knobs.Switch)?.GetComponent<usablescript>();
            if (u != null && on && u.currentTurnState == 0) u.Turn();
            return "{\"switch\":" + (u != null ? u.currentTurnState.ToString() : "null") + ",\"inCar\":" + (g.GetComponentInParent<carscript>() == car.GetComponent<carscript>() ? "true" : "false") + "}";
        }

        private static string PartsInfo()
        {
            var car = Item(0); var cs = car.GetComponent<carscript>();
            var rows = car.GetComponentsInChildren<partslotscript>(true).Where(sl => sl.name.StartsWith("CupSlot")).Select(sl =>
                "[" + Js(sl.name) + "," + Js(sl.hasPart() ? sl.part().name : "") + "]");
            var ws = car.GetComponentsInChildren<WheelCollider>(true).Where(w => w.radius > 0.15f).Select(w => "[" + Js(w.name) + "," + N(w.suspensionSpring.spring) + "," + N(w.suspensionSpring.damper) + "," + N(w.suspensionSpring.targetPosition) + "]");
            var e = cs != null ? cs.Engine : null; var ce = e != null ? CupEngine.Get(e) : null;
            return "{\"engineId\":" + (e != null ? e.GetComponent<tosaveitemscript>()?.id ?? -1 : -1) + ",\"slots\":[" + string.Join(",", rows) + "],\"springs\":[" + string.Join(",", ws) + "],\"diff\":" + Js(cs != null ? Diffs.ModeOf(cs).ToString() : "") +
                   ",\"intake\":" + Js(ce != null && ce.Fitted != null ? ce.Fitted.Key : "none") + ",\"boost\":" + N(ce != null ? ce.Boost : 0f) + ",\"bodyY\":" + N(car.transform.position.y) + ",\"rideHeight\":" + N(RideHeight(car)) + ",\"bump\":" + CupSuspension.BumpPushes +
                   ",\"factor\":" + N(ce != null ? ce.LastFactor : 1f) + ",\"events\":" + CupEngine.Events + ",\"scaled\":" + CupEngine.Scaled + "}";
        }

        /// The car root's height over the ground under it (a ray down past the car's own colliders).
        private static float RideHeight(GameObject car)
        {
            foreach (var h in Physics.RaycastAll(car.transform.position + Vector3.up * 2f, Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                if (h.collider.attachedRigidbody == null) return car.transform.position.y - h.point.y;
            return float.NaN;
        }

        /// The game's own save of the world under that name (the save screen's Save, not async), as a player saving does.
        private static string SaveWorld(string name)
        {
            var screen = savedatascript.s != null ? savedatascript.s.saveScreen : null;
            if (screen == null) screen = UnityEngine.Object.FindObjectOfType<newSaveScreenScript>(true);
            if (screen == null) return Err("no save screen");
            screen.Save(new savedata(savedatascript.s.data), mainscript.s.menuBackGroundSaveSprite, name, false);
            var path = pathscript.SaveDataName(name);
            return "{\"saved\":" + Js(path) + ",\"side\":" + (File.Exists(path + ".carupgrades") ? "true" : "false") + ",\"written\":" + Saving.Written + ",\"out\":" + Saving.ItemsOut + "}";
        }

        /// What the world holds now: our items (and where), error placeholders, Lada engines and whether they carry our slots.
        private static string WorldCount()
        {
            var all = UnityEngine.Object.FindObjectsOfType<tosaveitemscript>();
            var err = itemdatabase.s.gerror != null ? itemdatabase.s.gerror.name : "error";
            string Knob(tosaveitemscript t, string n) { var u = t.transform.Find(n)?.GetComponent<usablescript>(); return u == null ? "null" : n == Knobs.Switch ? u.currentTurnState.ToString() : N(u.tunedFloat); }
            var ours = all.Where(t => Items.IsOurs(t.id)).Select(t => { var a = t.GetComponent<attachablescript>(); return "[" + t.id + "," + Js(a != null && a.attached && a.slot != null ? a.slot.name : a != null && a.attached ? "stuck" : "loose") +
                "," + Knob(t, Knobs.Height) + "," + Knob(t, Knobs.Stiffness) + "," + Knob(t, Knobs.Switch) + "]"; });
            var cars = UnityEngine.Object.FindObjectsOfType<carscript>().Where(c => c.transform.Find(Items.SlotDiff) != null).Select(c =>
            {
                var e = c.Engine; var ce = e != null ? CupEngine.Get(e) : null;
                var w = c.GetComponentsInChildren<WheelCollider>().FirstOrDefault(x => x.radius > 0.15f);
                return "{\"diff\":" + Js(Diffs.ModeOf(c).ToString()) + ",\"intake\":" + Js(ce != null && ce.Fitted != null ? ce.Fitted.Key : "none") +
                       ",\"kit\":" + (e != null && e.transform.Find("CupTurboKit") != null ? "true" : "false") + ",\"spring\":" + (w != null ? "[" + N(w.suspensionSpring.spring) + "," + N(w.suspensionSpring.targetPosition) + "]" : "null") + "}";
            });
            int errors = all.Count(t => t.name.StartsWith(err) || t.id == 0);
            var blocks = all.Where(t => Variants.Get(t.gameObject, VKind.Block) != 0 || Variants.Get(t.gameObject, VKind.Core) != 0).Select(t => "[" + t.id + "," + Variants.Get(t.gameObject, VKind.Block) + "," + Variants.Get(t.gameObject, VKind.Core) + "]");
            var ladaEngines = all.Where(t => t.id == Items.LadaEngine).Select(t => t.transform.Find(Items.SlotCarb) != null ? "slots" : "noslots");
            return "{\"ours\":[" + string.Join(",", ours) + "],\"cars\":[" + string.Join(",", cars) + "],\"errorObjects\":" + errors + ",\"errName\":" + Js(err) + ",\"ladaEngines\":[" + string.Join(",", ladaEngines.Select(Js)) + "],\"read\":" + Saving.Read + ",\"in\":" + Saving.ItemsIn + ",\"blocks\":[" + string.Join(",", blocks) + "]}";
        }

        private static string Ints(int[] a) => a == null ? "null" : "[" + string.Join(",", a.Select(x => x.ToString(Ic))) + "]";

        /// Every random-stuff spawner the game has loaded (prefabs of buildings included): for each category or item it
        /// can spawn, the share of its spawns (its weight / the spawner's total, times the spawner's chanceToSpawn),
        /// summed per root prefab.
        private static string Spawners()
        {
            var all = Resources.FindObjectsOfTypeAll<newRandomStuffSpawnScript>();
            var sums = new Dictionary<string, Dictionary<string, float>>();
            var counts = new Dictionary<string, int>();
            foreach (var s in all)
            {
                if (s.items == null || s.items.Length == 0) continue;
                // chances become running totals once a spawner has spawned: undo that for the census
                var w = new float[s.items.Length]; float prev = 0, tot = 0;
                for (int i = 0; i < s.items.Length; i++)
                {
                    float c = s.items[i].chance;
                    float wi = s.spawned ? c - prev : (c == 0 ? 1 : c);
                    if (s.spawned) prev = c;
                    w[i] = Mathf.Max(0, wi); tot += w[i];
                }
                if (tot <= 0) continue;
                string root = s.transform.root.name.Replace("(Clone)", "");
                if (!sums.TryGetValue(root, out var d)) { sums[root] = d = new Dictionary<string, float>(); counts[root] = 0; }
                counts[root]++;
                for (int i = 0; i < s.items.Length; i++)
                {
                    string key = (s.items[i].isitem ? "i:" : "k:") + (s.items[i].G != null ? "G:" + s.items[i].G.name : s.items[i].prefab);
                    d.TryGetValue(key, out var v);
                    d[key] = v + w[i] / tot * Mathf.Clamp01(s.chanceToSpawn);
                }
            }
            return "[" + string.Join(",\n", sums.Select(kv => "{\"root\":" + Js(kv.Key) + ",\"spawners\":" + counts[kv.Key] + ",\"expect\":{" +
                string.Join(",", kv.Value.OrderByDescending(x => x.Value).Select(x => Js(x.Key) + ":" + N((float)Math.Round(x.Value, 3)))) + "}}")) + "]";
        }

        // ------------------------------------------------------------------ staging

        private static void Clear()
        {
            foreach (var g in Staged) if (g) UnityEngine.Object.Destroy(g);
            Staged.Clear(); _hasDash = false;
        }

        /// Remove our loose/detached parts (not child of a staged item): after `cup unfit` a detached diff stays in the
        /// world and would sit under the next staged car and block later screenshots.
        private static string CleanParts()
        {
            int n = 0;
            foreach (var s in UnityEngine.Object.FindObjectsOfType<tosaveitemscript>())
            {
                if (s == null || s.id < Items.FirstId || s.id > Items.LastId) continue;
                bool keep = false;
                foreach (var g in Staged) if (g && (s.transform == g.transform || s.transform.IsChildOf(g.transform))) { keep = true; break; }
                if (keep) continue;
                UnityEngine.Object.Destroy(s.gameObject); n++;
            }
            return "{\"cleaned\":" + n + "}";
        }

        private static bool _hasDash; private static Vector3 _dashPoint;

        private static GameObject Item(int n)
        {
            if (n == 0 && (Staged.Count == 0 || Staged[0] == null) && Bench.Car != null) return Bench.Car.gameObject;   // placed by the bench
            if (n < 0 || n >= Staged.Count || Staged[n] == null) throw new ArgumentException("no staged item " + n);
            return Staged[n];
        }

        private static Transform FindDeep(Transform t, string part)
        {
            if (t == null) return null;
            foreach (var c in t.GetComponentsInChildren<Transform>(true))
                if (c.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return c;
            return null;
        }

        /// Glue a diff-lock switch to the staged car's dashboard near its steering wheel (the game's own glue path).
        private static string DashGlue()
        {
            var car = Item(0); var cs = car.GetComponent<carscript>();
            if (cs == null) return Err("not a car");
            var t = car.transform;
            var sw = FindDeep(t, "SteeringWheelRot") ?? FindDeep(t, "SteeringWheel");
            if (sw == null) return Err("no steering wheel");
            var eye = sw.position - t.forward * 0.52f + t.up * 0.34f;
            var aims = new[] {
                sw.position + t.right * 0.33f - t.up * 0.07f + t.forward * 0.20f,
                sw.position + t.right * 0.26f - t.up * 0.06f + t.forward * 0.16f,
                sw.position + t.right * 0.38f - t.up * 0.10f + t.forward * 0.10f,
                sw.position + t.up * 0.10f - t.right * 0.12f
            };
            foreach (var aim in aims)
            {
                var hits = Physics.RaycastAll(eye, (aim - eye).normalized, 2.5f, ~0, QueryTriggerInteraction.Ignore)
                    .OrderBy(h => h.distance)
                    .Where(h => h.collider.GetComponentInParent<carscript>() == cs && !h.collider.name.ToLowerInvariant().Contains("steering")).ToList();
                if (hits.Count == 0) continue;
                var g = UnityEngine.Object.Instantiate(itemdatabase.s.items[9506], hits[0].point, Quaternion.identity);
                g.GetComponent<tosaveitemscript>()?.FStart();
                var cam = mainscript.s.player.Cam.transform; var keep = cam.position; cam.position = eye;
                try { g.GetComponent<attachablescript>().Attach(hits[0]); } finally { cam.position = keep; }
                g.transform.position += g.transform.forward * 0.025f;   // bring the panel face out of thick dashboard colliders
                _hasDash = true; _dashPoint = g.transform.position + g.transform.forward * 0.012f;
                return "{\"on\":" + Js(hits[0].collider.name) + ",\"at\":" + V(t.InverseTransformPoint(g.transform.position)) + ",\"faces\":" + V(t.InverseTransformDirection(g.transform.forward)) + "}";
            }
            return Err("the dashboard ray hit nothing");
        }

        private static Vector3 Ahead(float right, float fwd)
        {
            var p = mainscript.s.player.transform;
            var f = Vector3.ProjectOnPlane(p.forward, Vector3.up).normalized; var r = Vector3.Cross(Vector3.up, f);
            var x = p.position + f * fwd + r * right;
            var hits = Physics.RaycastAll(new Vector3(x.x, x.y + 60f, x.z), Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore)
                .Where(h => h.collider.attachedRigidbody == null && !h.collider.transform.IsChildOf(p)).OrderBy(h => h.distance);
            foreach (var h in hits) return h.point;
            return x;
        }

        private static Quaternion Facing(float yaw)
        {
            var p = mainscript.s.player.transform;
            return Quaternion.LookRotation(Vector3.ProjectOnPlane(p.forward, Vector3.up).normalized) * Quaternion.Euler(0, yaw, 0);
        }

        private static GameObject Spawn(int id, Vector3 pos, Quaternion rot)
        {
            var g = UnityEngine.Object.Instantiate(itemdatabase.s.items[id], pos, rot);
            var ts = g.GetComponent<tosaveitemscript>();
            if (ts != null) ts.FStart();
            return g;
        }

        private static string StageCar(int id, float right, float fwd, float yaw, Color? paint)
        {
            if (Staged.Count == 0) Staged.Add(null);
            if (Staged[0]) UnityEngine.Object.Destroy(Staged[0]);
            GameObject g;
            if (paint.HasValue)
            {
                // the game's own spawn with a paint colour and condition 1 (used), then moved to the staging spot
                g = mainscript.s.Spawn(itemdatabase.s.items[id], paint.Value, 1, -1, true);
                g.transform.SetPositionAndRotation(Ahead(right, fwd) + Vector3.up * 1.2f, Facing(yaw));
                var rb = g.GetComponent<Rigidbody>(); if (rb) { rb.position = g.transform.position; rb.rotation = g.transform.rotation; rb.velocity = Vector3.zero; }
            }
            else g = Spawn(id, Ahead(right, fwd) + Vector3.up * 1.2f, Facing(yaw));
            Staged[0] = g;
            return "{\"car\":" + Js(g.name) + ",\"pos\":" + V(g.transform.position) + "}";
        }

        private static string Strip(string what)
        {
            var car = Item(0); var removed = new List<string>();
            foreach (var s in car.GetComponentsInChildren<partslotscript>())
            {
                if (!s.hasPart()) continue;
                var p = s.part(); string n = p.name.ToLowerInvariant();
                bool hit = what == "wheels" ? p.GetComponentInChildren<wheelscript>() != null || p.GetComponentInChildren<gumiscript>() != null
                         : what == "hood" ? n.Contains("hood") || n.Contains("motorhaz") || n.Contains("fedlap")
                         : n.Contains(what);
                if (!hit) continue;
                removed.Add(p.name); UnityEngine.Object.Destroy(p.gameObject);
            }
            return "{\"removed\":[" + string.Join(",", removed.Select(Js)) + "]}";
        }

        private static string Row(int[] ids)
        {
            if (Staged.Count == 0) Staged.Add(null);
            var res = new List<string>();
            float x = -(ids.Length - 1) * 0.7f;
            foreach (var id in ids)
            {
                var g = Spawn(id, Ahead(x, 4f) + Vector3.up * 0.6f, Facing(180f));
                foreach (var rb in g.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
                Staged.Add(g); res.Add("[" + (Staged.Count - 1) + "," + Js(g.name) + "]");
                x += 1.4f;
            }
            return "{\"staged\":[" + string.Join(",", res) + "]}";
        }

        private static string Tint(int n, Color c, float metal, float gloss, bool noTex)
        {
            var g = Item(n); int k = 0;
            // on a car, n = 0 tints the engine only
            var root = n == 0 && g.GetComponent<carscript>() && g.GetComponent<carscript>().EngineSlot && g.GetComponent<carscript>().EngineSlot.hasPart()
                ? g.GetComponent<carscript>().EngineSlot.part().gameObject : g;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                var mats = r.materials;
                foreach (var m in mats)
                {
                    if (m.HasProperty("_Color")) m.color = c;
                    if (metal >= 0 && m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
                    if (gloss >= 0 && m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                    if (noTex && m.HasProperty("_MainTex")) m.mainTexture = null;
                    k++;
                }
                r.materials = mats;
            }
            return "{\"materials\":" + k + "}";
        }

        private static string Info()
        {
            return "{\"staged\":[" + string.Join(",", Staged.Select((g, i) =>
            {
                if (!g) return "null";
                var car = g.GetComponent<carscript>();
                string eng = car && car.EngineSlot && car.EngineSlot.hasPart() ? ",\"engine\":" + Js(car.EngineSlot.part().name) + ",\"engineLocal\":" + V(g.transform.InverseTransformPoint(car.EngineSlot.part().transform.position)) + ",\"engineBounds\":" + Bounds(car.EngineSlot.part().gameObject) : "";
                return "{\"i\":" + i + ",\"name\":" + Js(g.name) + ",\"pos\":" + V(g.transform.position) + ",\"bounds\":" + Bounds(g) + eng + "}";
            })) + "]}";
        }

        private static GameObject EngineOr(int n)
        {
            var g = Item(n); var car = g.GetComponent<carscript>();
            return n == 0 && car && car.EngineSlot && car.EngineSlot.hasPart() ? car.EngineSlot.part().gameObject : g;
        }

        /// The renderers of staged item n (the engine when n is the car): name, local bounds centre and size.
        private static string PartsOf(int n)
        {
            var g = EngineOr(n);
            return "{\"on\":" + Js(g.name) + ",\"renderers\":[" + string.Join(",", g.GetComponentsInChildren<Renderer>().Select(r =>
            {
                var b = r.bounds;
                return "[" + Js(r.name) + "," + Js(r.GetType().Name) + "," + V(g.transform.InverseTransformPoint(b.center)) + "," + V(b.size) + "]";
            })) + "]}";
        }

        private static string Hide(int n, string sub)
        {
            int k = 0;
            foreach (var r in EngineOr(n).GetComponentsInChildren<Renderer>())
                if (r.name.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0) { r.enabled = false; k++; }
            return "{\"hidden\":" + k + "}";
        }

        /// The staged car's tyres: slick (smooth: no tread texture, dark) or offroad (blocky lugs round the tread).
        private static string Tyres(string style, float grey)
        {
            int k = 0;
            foreach (var gu in Item(0).GetComponentsInChildren<gumiscript>())
            {
                if (style == "slick")
                    foreach (var r in gu.GetComponentsInChildren<Renderer>())
                    {
                        var mats = r.materials;
                        foreach (var m in mats) { if (m.HasProperty("_MainTex")) m.mainTexture = null; if (m.HasProperty("_Color")) m.color = new Color(grey, grey, grey); if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.35f); }
                        r.materials = mats;
                    }
                else Lugs(gu.gameObject);
                k++;
            }
            return "{\"tyres\":" + k + "}";
        }

        /// Off-road look: two staggered rows of rubber blocks round a tyre (the tyre's axle is its widest-thin axis).
        private static string Lugs(GameObject tyre)
        {
            var r0 = tyre.GetComponentInChildren<Renderer>();
            var mf = r0 ? r0.GetComponent<MeshFilter>() : null;
            var lb = mf && mf.sharedMesh ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, new Vector3(0.17f, 0.6f, 0.6f));
            var host = mf ? mf.transform : tyre.transform;
            Vector3 s = lb.size; int ax = s.x < s.y && s.x < s.z ? 0 : s.y < s.z ? 1 : 2;
            float width = s[ax], radius = Mathf.Max(s[(ax + 1) % 3], s[(ax + 2) % 3]) * 0.5f;
            var rubber = Mat(tyre, new Color(0.07f, 0.07f, 0.07f), 0f, 0.15f);
            var block = Box(new Vector3(width * 0.42f, 0.026f, 0.05f));
            var root = new GameObject("CarUpgradesMock_lugs").transform;
            root.SetParent(host, false); root.localPosition = lb.center;
            var axis = ax == 0 ? Vector3.right : ax == 1 ? Vector3.up : Vector3.forward;
            var perp = ax == 1 ? Vector3.right : Vector3.up;
            int count = 22;
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < count; i++)
                {
                    float ang = (i + row * 0.5f) * 360f / count;
                    var q = Quaternion.AngleAxis(ang, axis);
                    var dir = q * perp;
                    Part(root, block, rubber, dir * (radius - 0.004f) + axis * (row == 0 ? -1 : 1) * width * 0.22f, Quaternion.LookRotation(Vector3.Cross(axis, dir), dir));
                }
            return "{\"lugs\":" + count * 2 + ",\"radius\":" + N(radius) + ",\"width\":" + N(width) + "}";
        }

        // ------------------------------------------------------------------ pictures

        private static Camera _cam;

        private static string Shot(string name, GameObject g, Vector3 camLocal, Vector3 targetLocal, float fov)
        {
            var pos = g.transform.TransformPoint(camLocal); var tgt = g.transform.TransformPoint(targetLocal);
            return Render(name, pos, Quaternion.LookRotation(tgt - pos, Vector3.up), fov);
        }

        private static string Frame(string name, int n, Vector3 dirLocal, float fov)
        {
            var g = Item(n);
            var rs = g.GetComponentsInChildren<MeshRenderer>();   // not the particle systems: those can be anywhere
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            var dir = g.transform.TransformDirection(dirLocal.normalized);
            float dist = b.extents.magnitude / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * 1.05f;
            var pos = b.center + dir * dist;
            return Render(name, pos, Quaternion.LookRotation(b.center - pos, Vector3.up), fov);
        }

        private static float _fill; private static Light _light;
        /// Another engine in the staged car (a Golf comes with the diesel).
        private static string SwapEngine(int id)
        {
            var car = Item(0).GetComponent<carscript>(); if (car == null || car.EngineSlot == null) return Err("no engine slot");
            if (car.EngineSlot.hasPart()) UnityEngine.Object.DestroyImmediate(car.EngineSlot.part().gameObject);
            car.EngineSlot.parts.RemoveAll(p => p == null);
            var g = Spawn(id, car.EngineSlot.transform.position, car.EngineSlot.transform.rotation); var at = g.GetComponent<attachablescript>();
            car.EngineSlot.Craft(at); return "{\"engine\":" + Js(car.EngineSlot.hasPart() ? car.EngineSlot.part().name : null) + "}";
        }

        private static string Render(string name, Vector3 pos, Quaternion rot, float fov)
        {
            var src = mainscript.s.player.Cam;
            if (_cam == null)
            {
                var go = new GameObject("CarUpgradesProbeCam") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(go);
                _cam = go.AddComponent<Camera>();
                _cam.enabled = false;
            }
            _cam.CopyFrom(src);
            _cam.transform.SetPositionAndRotation(pos, rot);
            _cam.clearFlags = CameraClearFlags.SolidColor; _cam.backgroundColor = new Color(0.60f, 0.68f, 0.76f);   // the game draws its sky with another camera
            _cam.fieldOfView = fov; _cam.nearClipPlane = 0.03f; _cam.farClipPlane = 3000f;
            _cam.orthographic = _orthoSize > 0f; if (_orthoSize > 0f) _cam.orthographicSize = _orthoSize;
            var rt = new RenderTexture(1920, 1080, 24) { antiAliasing = 4 };
            _cam.targetTexture = rt;
            if (_light == null) { var lg = new GameObject("CarUpgradesProbeLight") { hideFlags = HideFlags.HideAndDontSave }; UnityEngine.Object.DontDestroyOnLoad(lg); _light = lg.AddComponent<Light>(); _light.type = LightType.Directional; _light.shadows = LightShadows.None; }
            _light.transform.rotation = rot * Quaternion.Euler(18f, -22f, 0f); _light.intensity = _fill; _light.enabled = _fill > 0f;
            _cam.Render(); _light.enabled = false;
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
            RenderTexture.active = prev; _cam.targetTexture = null;
            string clean = new string(name.Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_').Take(40).ToArray());
            string path = Evidence("cup-" + clean + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex); rt.Release(); UnityEngine.Object.Destroy(rt);
            return "{\"path\":" + Js(path) + "}";
        }

        // ------------------------------------------------------------------ look mock-ups (simple meshes, test only)

        private static Material Mat(GameObject like, Color c, float metal, float gloss) => Meshes.Mat(like, c, metal, gloss);

        /// Evidence for the materials pass: every role's source game material and maps, plus every loaded Standard material.
        private static string MatsReport()
        {
            var roles = GameMaterials.Report(out int found, out int missing);
            var sb = new StringBuilder();
            sb.Append("{\"materials\":[");
            bool first = true;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null || !m.shader.name.StartsWith("Standard", StringComparison.Ordinal)) continue;
                if (!first) sb.Append(","); first = false;
                sb.Append("{\"name\":\"" + GameMaterials.Esc(m.name) + "\",\"shader\":\"" + GameMaterials.Esc(m.shader.name) + "\"");
                sb.Append(",\"color\":" + (m.HasProperty("_Color") ? "[" + m.color.r.ToString("R", Ic) + "," + m.color.g.ToString("R", Ic) + "," + m.color.b.ToString("R", Ic) + "]" : "null"));
                sb.Append(",\"metallic\":" + (m.HasProperty("_Metallic") ? m.GetFloat("_Metallic").ToString("R", Ic) : "null"));
                sb.Append(",\"gloss\":" + (m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness").ToString("R", Ic) : "null"));
                sb.Append(",\"maps\":{\"_MainTex\":\"" + GameMaterials.Esc(GameMaterials.TexName(m, "_MainTex") ?? "") + "\",\"_BumpMap\":\"" + GameMaterials.Esc(GameMaterials.TexName(m, "_BumpMap") ?? "") +
                          "\",\"_MetallicGlossMap\":\"" + GameMaterials.Esc(GameMaterials.TexName(m, "_MetallicGlossMap") ?? "") + "\",\"_OcclusionMap\":\"" + GameMaterials.Esc(GameMaterials.TexName(m, "_OcclusionMap") ?? "") + "\"}");
                sb.Append(",\"keywords\":\"" + GameMaterials.Esc(string.Join(" ", m.shaderKeywords ?? new string[0])) + "\"}");
            }
            sb.Append("]}");
            File.WriteAllText(Evidence("cup-materials.json"), sb.ToString());
            return "{\"found\":" + found + ",\"missing\":" + missing + ",\"roles\":" + roles + "}";
        }

        private static GameObject Part(Transform parent, Mesh mesh, Material m, Vector3 lp, Quaternion lr)
        {
            var go = new GameObject("mock");
            go.transform.SetParent(parent, false); go.transform.localPosition = lp; go.transform.localRotation = lr;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            return go;
        }

        /// A surface of revolution about local Y: profile points (radius, height).
        private static Mesh Lathe(Vector2[] prof, int seg = 24)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int side = 0; side < 2; side++)   // two vertex sets: outside and inside, so each keeps its own normals
                for (int i = 0; i < prof.Length; i++)
                    for (int s = 0; s <= seg; s++) { float a = s * Mathf.PI * 2 / seg; v.Add(new Vector3(Mathf.Cos(a) * prof[i].x, prof[i].y, Mathf.Sin(a) * prof[i].x)); }
            int half = prof.Length * (seg + 1);
            for (int i = 0; i < prof.Length - 1; i++)
                for (int s = 0; s < seg; s++)
                {
                    int a = i * (seg + 1) + s, b = a + seg + 1;
                    t.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                    t.AddRange(new[] { half + a, half + a + 1, half + b, half + a + 1, half + b + 1, half + b });
                }
            var m = new Mesh(); m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh Cyl(float r, float h, int seg = 20) => Lathe(new[] { new Vector2(0, 0), new Vector2(r, 0), new Vector2(r, h), new Vector2(0, h) }, seg);

        /// A tube along a path, round section radius r.
        private static Mesh Sweep(List<Vector3> path, float r, int seg = 8)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < path.Count; i++)
            {
                var fwd = (path[Mathf.Min(i + 1, path.Count - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                var side = Vector3.Cross(fwd, Mathf.Abs(fwd.y) < 0.9f ? Vector3.up : Vector3.right).normalized; var up = Vector3.Cross(side, fwd);
                for (int s = 0; s <= seg; s++) { float a = s * Mathf.PI * 2 / seg; v.Add(path[i] + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * r); }
            }
            for (int i = 0; i < path.Count - 1; i++)
                for (int s = 0; s < seg; s++) { int a = i * (seg + 1) + s, b = a + seg + 1; t.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b }); }
            var m = new Mesh(); m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private static Mesh Box(Vector3 size)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var src = g.GetComponent<MeshFilter>().sharedMesh;
            var m = UnityEngine.Object.Instantiate(src);
            UnityEngine.Object.Destroy(g);
            var vs = m.vertices; for (int i = 0; i < vs.Length; i++) vs[i] = Vector3.Scale(vs[i], size); m.vertices = vs; m.RecalculateBounds();
            return m;
        }

        private static GameObject Build(string kind, GameObject like)
        {
            var root = new GameObject("CarUpgradesMock_" + kind);
            var t = root.transform;
            var alu = Mat(like, new Color(0.8f, 0.8f, 0.82f), 0.25f, 0.45f);
            var iron = Mat(like, new Color(0.3f, 0.28f, 0.26f), 0.2f, 0.25f);
            var black = Mat(like, new Color(0.08f, 0.08f, 0.08f), 0.2f, 0.35f);
            switch (kind)
            {
                case "stacks":   // race carburettor: two twin-choke bodies with four flared velocity stacks
                {
                    Part(t, Box(new Vector3(0.22f, 0.05f, 0.09f)), alu, new Vector3(0, 0.025f, 0), Quaternion.identity);
                    var stack = Lathe(new[] { new Vector2(0.021f, 0), new Vector2(0.021f, 0.05f), new Vector2(0.025f, 0.075f), new Vector2(0.033f, 0.088f), new Vector2(0.03f, 0.09f) });
                    for (int i = 0; i < 4; i++) Part(t, stack, alu, new Vector3(-0.08f + i * 0.0533f, 0.05f, 0), Quaternion.identity);
                    break;
                }
                case "filter":   // race carburettor with a cone filter (alternative look)
                {
                    Part(t, Cyl(0.04f, 0.06f), alu, Vector3.zero, Quaternion.identity);
                    Part(t, Lathe(new[] { new Vector2(0.045f, 0), new Vector2(0.075f, 0.11f), new Vector2(0.06f, 0.13f), new Vector2(0, 0.13f) }), Mat(like, new Color(0.7f, 0.08f, 0.06f), 0.1f, 0.3f), new Vector3(0, 0.06f, 0), Quaternion.identity);
                    Part(t, Cyl(0.062f, 0.012f), alu, new Vector3(0, 0.188f, 0), Quaternion.identity);
                    break;
                }
                case "blower":   // roots supercharger: ribbed case, pulley at the front, two stacks on top
                {
                    Part(t, Box(new Vector3(0.2f, 0.11f, 0.42f)), alu, new Vector3(0, 0.055f, 0), Quaternion.identity);
                    for (int i = 0; i < 9; i++) Part(t, Box(new Vector3(0.21f, 0.09f, 0.008f)), alu, new Vector3(0, 0.05f, -0.18f + i * 0.045f), Quaternion.identity);
                    Part(t, Cyl(0.06f, 0.025f), black, new Vector3(0, 0.06f, 0.21f), Quaternion.Euler(90, 0, 0));
                    var stack = Lathe(new[] { new Vector2(0.03f, 0), new Vector2(0.03f, 0.04f), new Vector2(0.045f, 0.07f), new Vector2(0.042f, 0.072f) });
                    Part(t, stack, alu, new Vector3(0, 0.11f, -0.08f), Quaternion.identity);
                    Part(t, stack, alu, new Vector3(0, 0.11f, 0.08f), Quaternion.identity);
                    break;
                }
                case "turbo":    // turbocharger: aluminium compressor snail + inlet, cast-iron turbine snail, outlet pipe
                {
                    var snail = Lathe(new[] { new Vector2(0.02f, -0.03f), new Vector2(0.065f, -0.035f), new Vector2(0.08f, -0.015f), new Vector2(0.082f, 0.01f), new Vector2(0.065f, 0.03f), new Vector2(0.03f, 0.035f) });
                    Part(t, snail, alu, new Vector3(0, 0, 0.05f), Quaternion.Euler(90, 0, 0));
                    Part(t, Lathe(new[] { new Vector2(0.035f, 0), new Vector2(0.035f, 0.06f), new Vector2(0.04f, 0.065f) }), alu, new Vector3(0, 0, 0.085f), Quaternion.Euler(90, 0, 0));
                    Part(t, Cyl(0.03f, 0.05f), iron, new Vector3(0, 0, -0.01f), Quaternion.Euler(90, 0, 0));
                    Part(t, snail, iron, new Vector3(0, 0, -0.04f), Quaternion.Euler(-90, 0, 0));
                    var pipe = new List<Vector3>(); for (int i = 0; i <= 12; i++) { float a = i / 12f * Mathf.PI * 0.5f; pipe.Add(new Vector3(0.07f, 0.05f, 0.05f) + new Vector3(Mathf.Sin(a) * 0.08f, (1 - Mathf.Cos(a)) * 0.08f, 0)); }
                    Part(t, Sweep(pipe, 0.025f, 12), alu, Vector3.zero, Quaternion.identity);
                    break;
                }
            }
            return root;
        }

        private static string Add(int n, string kind, Vector3 local, float yaw, float scale)
        {
            var g = Item(n);
            var car = g.GetComponent<carscript>();
            var host = n == 0 && car && car.EngineSlot && car.EngineSlot.hasPart() ? car.EngineSlot.part().gameObject : g;
            var mock = Build(kind, host);
            mock.transform.SetParent(host.transform, false);
            mock.transform.localPosition = local; mock.transform.localRotation = Quaternion.Euler(0, yaw, 0); mock.transform.localScale = Vector3.one * scale;
            return "{\"on\":" + Js(host.name) + "}";
        }

        /// A coilover mock at each wheel: from the hub's inner side up to the body, damper body, spring, adjuster ring.
        private static string Coils(Color spring)
        {
            var car = Item(0); int k = 0;
            var alu = Mat(car, new Color(0.85f, 0.68f, 0.3f), 0.25f, 0.45f);    // gold anodised body
            var sm = Mat(car, spring, 0.3f, 0.5f);
            var black = Mat(car, new Color(0.08f, 0.08f, 0.08f), 0.2f, 0.35f);
            foreach (var w in car.GetComponentsInChildren<WheelCollider>())
            {
                w.GetWorldPose(out var hub, out _);
                var inward = (car.transform.position - hub); inward = Vector3.ProjectOnPlane(inward, car.transform.up); inward = Vector3.Project(inward, car.transform.right).normalized;
                var bottom = hub + inward * (w.radius * 0.55f + 0.05f) - car.transform.up * 0.02f;
                var top = bottom + car.transform.up * 0.42f + inward * 0.06f;
                var root = new GameObject("CarUpgradesMock_coil").transform;
                root.SetParent(car.transform, true); root.position = bottom; root.rotation = Quaternion.LookRotation(car.transform.forward, (top - bottom).normalized);
                float len = (top - bottom).magnitude;
                Part(root, Cyl(0.022f, len * 0.6f), alu, Vector3.zero, Quaternion.identity);
                Part(root, Cyl(0.011f, len), Mat(car, new Color(0.85f, 0.85f, 0.87f), 0.3f, 0.6f), Vector3.zero, Quaternion.identity);
                Part(root, Cyl(0.048f, 0.014f), alu, new Vector3(0, len * 0.28f, 0), Quaternion.identity);
                Part(root, Cyl(0.05f, 0.012f), black, new Vector3(0, len - 0.012f, 0), Quaternion.identity);
                var helix = new List<Vector3>(); int turns = 6; float h0 = len * 0.3f, h1 = len - 0.02f;
                for (int i = 0; i <= turns * 16; i++) { float a = i / 16f * Mathf.PI * 2; helix.Add(new Vector3(Mathf.Cos(a) * 0.042f, Mathf.Lerp(h0, h1, i / (turns * 16f)), Mathf.Sin(a) * 0.042f)); }
                Part(root, Sweep(helix, 0.0065f, 6), sm, Vector3.zero, Quaternion.identity);
                k++;
            }
            return "{\"coils\":" + k + "}";
        }

        private static string Lift(float m)
        {
            var car = Item(0); int k = 0;
            foreach (var w in car.GetComponentsInChildren<WheelCollider>()) { w.transform.localPosition += Vector3.down * m; k++; }
            return "{\"wheels\":" + k + "}";
        }
    }
}
