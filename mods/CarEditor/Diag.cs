using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CarEditor
{
    /// Unattended check of a build (test copies only): TheLongDrive.exe -cediag <sp|load|mphost|mpjoin> [-ceseed N]
    ///  sp:     new game; the start car: engine and car numbers, a stock wheel moved, a POWERED AXLE ADDED, a rim and tyre
    ///          (the car's own kind) bolted onto each new hub the game's way (Craft), pushed: the new wheels roll on the
    ///          ground; screenshots; autosave; what the car is now goes to the state file.
    ///  load:   continues the last save: the car is as the state file says (added axle rebuilt, rims and tyres back in its
    ///          slots, engine and car numbers, final drive).
    ///  mphost / mpjoin: two games through files in a shared folder (TLD_MP_SHARED, else "mp-shared" beside the game):
    ///          (1) the joiner gets the car with its added axle, rims, engine and numbers, and may not edit it;
    ///          (2) the host adds a dead axle and doubles the torque, live: the joiner sees both;
    ///          (3) the host gets out, the joiner takes the wheel, takes a rim off an added hub and removes the dead axle:
    ///              the host sees both; the host autosaves and writes the state file for a following load run.
    /// Results: BepInEx/CarEditor-diag.txt and BepInEx/CarEditor-*.png.
    internal static partial class Diag
    {
        private static string _mode;
        private static int _seed = 12345;
        private static int _state, _step, _wait;
        private static float _at;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        private static string Out => Path.Combine(Paths.BepInExRootPath, "CarEditor-diag.txt");
        private static string StateFile => Path.Combine(Paths.BepInExRootPath, "CarEditor-diag-state.txt");
        private static readonly string Shared = Environment.GetEnvironmentVariable("TLD_MP_SHARED") is string s && s.Length > 0
            ? s : Path.Combine(Path.GetDirectoryName(Paths.GameRootPath), "mp-shared");
        private static int _pass, _fail;
        private static carscript _car;
        private static Vector3 _look;
        internal static bool _drawFault;

        static Diag()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-cediag") _mode = args[i + 1].ToLowerInvariant();
                if (args[i] == "-ceseed") int.TryParse(args[i + 1], out _seed);
            }
        }

        private static void Write(string s)
        {
            Plugin.Log.LogInfo("[diag] " + s);
            File.AppendAllText(Out, DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine);
        }

        private static void Check(bool ok, string what)
        {
            if (ok) _pass++; else _fail++;
            Write((ok ? "PASS " : "FAIL ") + what);
        }

        internal static void Tick()
        {
            if (_mode == null) return;
            Panel.TestIgnorePause = true;
            if (Screen.fullScreenMode != FullScreenMode.Windowed || Screen.width > 1280) Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            try { Step(); }
            catch (Exception e) { Write("ERROR " + e); Finish(); }
        }

        private static void Finish()
        {
            Write("result: " + _pass + " passed, " + _fail + " failed; data written " + Data.Written + ", received " + Data.ReceivedCount + "; quitting");
            _mode = null;
            Application.Quit();
        }

        private static fpscontroller Pl => mainscript.s != null ? mainscript.s.player : null;
        private static bool Joins => _mode == "mpjoin";

        private static void Step()
        {
            float now = Time.realtimeSinceStartup;
            var d = DataFromMenuScript.s;
            switch (_state)
            {
                case 0:
                    if (d == null || !d.mainmenu || !menuhandler.isStarted()) return;
                    _state = 1; _at = now + 6f;
                    Write("---- run " + _mode + " seed " + _seed + ", Car Editor " + Plugin.Version + ", RevaMP API " + Revamp.Api);
                    return;
                case 1:
                    if (now < _at) return;
                    if (Joins)
                    {
                        if (FindEvent("host", "hosting") == null) return;
                        Write("joining 127.0.0.1:27070: " + Mp("Join", "127.0.0.1:27070", ""));
                    }
                    else if (_mode == "sp" || _mode == "dyno") { d.seed = _seed; Write("new game"); menuhandler.s.PressedStart(); }
                    else { Write("continuing the last save: " + mainscript.GetLastSavePath()); menuhandler.s.AutoContinue(); }
                    _state = 2; _at = now + 600f;
                    return;
                case 2:
                    if (d != null && !d.mainmenu && Pl != null && menuhandler.s != null && menuhandler.s.currentMainMap != null && (!Joins || MpStatus().Contains("\"ready\":true")))
                    {
                        Write("world loaded, player at " + mainscript.GlobalFromUnityPos(Pl.transform.position));
                        _state = 3; _at = now + 35f;
                    }
                    else if (now > _at) { Write("the world never loaded"); Finish(); }
                    return;
                case 3:
                    if (now < _at) return;
                    _state = 4; _step = 0; _at = now;
                    return;
                case 4:
                    if (now < _at) return;
                    float wait = _mode == "sp" ? SpStep() : _mode == "load" ? LoadStep() : _mode == "mphost" ? HostStep() : _mode == "mpjoin" ? JoinStep() : _mode == "dyno" ? DynoStep() : -1f;
                    if (wait < 0f) { Finish(); return; }
                    _at = now + wait;
                    return;
            }
        }

        // ------------------------------------------------------------------ single player

        private static float _stockNm, _stockRpm, _stockBrake, _stockDiff;

        private static Vector3 _lookFwd, _camFromCar;
        private static Camera LookCam() { var p = mainscript.s != null ? mainscript.s.player : null; return p == null ? null : (p.mainCam != null && p.mainCam.isActiveAndEnabled ? p.mainCam : p.Cam); }

        private static float SpStep()
        {
            var pl = Pl;
            switch (_step)
            {
                case 0:
                {
                    _car = UnityEngine.Object.FindObjectsOfType<carscript>().Where(c => CarWheels.RealWheels(c).Count >= 4 && c.Engine != null)
                           .OrderBy(c => (c.transform.position - pl.transform.position).sqrMagnitude).FirstOrDefault();
                    if (_car == null) { Write("no car with 4 wheels and an engine here"); return -1f; }
                    var cw = CarWheels.Of(_car);
                    Write("car " + Panel.Name(_car) + ": " + cw.Wheels.Count + " wheels, axles " + string.Join("/", cw.AxleNames) + ", slots " + Axles.Ts(_car).partslotscripts.Count +
                          ", engine " + _car.Engine.name + "; roles " + string.Join(", ", cw.Wheels.Select(w => w.W.name + "=" + Axles.RolesText(Axles.RolesOf(_car, w.W)))));
                    Check(Revamp.HasObjectData, "RevaMP has object data (API " + Revamp.Api + ")");
                    MoveToOpenGround();
                    _step = 100; return 4f;
                }
                case 100:
                {
                    _look = _car.RB != null ? _car.RB.worldCenterOfMass : _car.transform.position;
                    LookFromSide();
                    _step = 1; return 2.5f;
                }
                case 1:
                    Shot("stock"); _step = 2; _wait = 0; return 1f;
                case 2:
                    if (!Sit(_car)) { if (++_wait > 20) { Check(false, "sat in the driver's seat"); return -1f; } return 1f; }
                    Check(true, "sat in the driver's seat");
                    _step = 3; return 2f;
                case 3:
                {
                    Panel.Open(Panel.FindTarget());
                    Check(Panel.Opened && Panel.Target == _car, "the panel opens for the car the player sits in");
                    Check(GameUi.Shown, "the panel is in the game's look (the game's menu pieces were found)");
                    foreach (Panel.Tab t in Enum.GetValues(typeof(Panel.Tab))) { Panel.Current = t; }
                    Panel.Current = Panel.Tab.Axles;
                    var eng = _car.Engine;
                    var fNm = EngineTune.Of(EngineTune.Kind.Torque); var fRpm = EngineTune.Of(EngineTune.Kind.MaxRpm); var fHot = EngineTune.Fields.First(f => f.Name == "noOverHeat");
                    _stockNm = EngineTune.Stock(eng, fNm); _stockRpm = EngineTune.Stock(eng, fRpm);
                    float peak = EngineTune.PeakNm(eng), atRpm = eng.torqueCurve.Evaluate(_stockRpm * 0.6f);
                    EngineTune.Set(eng, fNm, _stockNm * 1.5f); EngineTune.Set(eng, fRpm, _stockRpm * 1.25f); EngineTune.Set(eng, fHot, 1f);
                    // the stretched curve gives at 1.25x the RPM what the stock one gave at the stock RPM
                    float moved = eng.torqueCurve.Evaluate(_stockRpm * 0.6f * 1.25f);
                    Check(Mathf.Abs(eng.modifier - _stockNm * 1.5f) < 0.001f && Mathf.Abs(eng.maxRpm - _stockRpm * 1.25f) < 0.5f && Mathf.Abs(moved - atRpm) < 0.5f && eng.noOverHeat,
                          "engine: torque x1.5 (peak " + peak.ToString("0", Ic) + " -> " + (peak * eng.modifier).ToString("0", Ic) + " Nm), max RPM " + _stockRpm.ToString("0", Ic) + " -> " + eng.maxRpm.ToString("0", Ic) + " with the curve stretched, never overheats");
                    _stockBrake = CarStats.Stock(_car, CarStats.Stat.Brake);
                    CarStats.Set(_car, CarStats.Stat.Steer, 40f); CarStats.Set(_car, CarStats.Stat.Brake, _stockBrake * 2f);
                    Check(Mathf.Abs(_car.steerAngle - 40f) < 0.01f && Mathf.Abs(_car.brakePower - _stockBrake * 2f) < 0.01f, "car: steering 40 deg, brakes x2 (" + _car.brakePower.ToString("0", Ic) + ")");
                    _stockDiff = _car.differentialRatio; _car.differentialRatio = Round3(_stockDiff * 1.2f);
                    CarWheels.Of(_car).SetAxle(0, CarWheels.Value.Width, 0.06f);
                    int slots = Axles.Ts(_car).partslotscripts.Count, wh = _car.allWH.Count, cols = _car.cols.Count;
                    var spec = Data.Car(_car);
                    Panel.AddAxle(_car, spec, Roles.Driven | Roles.Brake, CarWheels.Of(_car).AxleNames.Length - 1);
                    var built = Axles.Of(_car);
                    Check(built.Count == 1 && built[0].Wheels.Count == 2 && built[0].Wheels.All(w => w.W != null && w.Hub != null),
                          "a powered axle was added: " + string.Join(", ", built.SelectMany(a => a.Wheels).Select(w => w.W.name + " hub " + (w.Hub != null ? w.Hub.name : "none"))));
                    var hubs = built.SelectMany(a => a.Wheels).SelectMany(w => w.Slots).ToList();
                    var ps = Axles.Ts(_car).partslotscripts;
                    Check(ps.Count == slots + hubs.Count && hubs.All(h => ps.IndexOf(h) >= slots && h.id == ps.IndexOf(h)),
                          "its slots are the car's last ones, numbered as the game numbers them: " + string.Join(", ", hubs.Select(h => h.name + "#" + h.id + "@" + ps.IndexOf(h))));
                    Check(_car.allWH.Count == wh + 2 && _car.allWG.Count == _car.allWH.Count && _car.whColliders.Count == _car.allWH.Count,
                          "the game's three wheel lists stay parallel: " + _car.allWH.Count + "/" + _car.allWG.Count + "/" + _car.whColliders.Count);
                    Check(built[0].Wheels.All(w => _car.WHDriven.Contains(w.W) && _car.WHBrakeOnly.Contains(w.W) && _car.DrivenWheelSlots.Contains(w.Hub)),
                          "the new wheels are driven and brake; their hubs count for the torque split");
                    Check(_car.cols.Count > cols && _car.cols.Skip(cols).All(c => built[0].Wheels.Any(w => c.transform.IsChildOf(w.Col.transform) || c.transform.IsChildOf(w.Gfx.transform))),
                          "the car's collider list grew at its end only (" + cols + " -> " + _car.cols.Count + ")");
                    _step = 4; return 1.5f;
                }
                case 4:
                {
                    Check(Revamp.GetData(_car.gameObject) != null && Revamp.GetData(Data.EngineOf(_car).GetComponentInParent<tosaveitemscript>().gameObject) != null,
                          "the car's and the engine's data are with RevaMP");
                    // a rim and a tyre of the car's own kind on each new hub, the game's way
                    var tmplHub = CarWheels.Of(_car).OnAxle(CarWheels.Of(_car).AxleNames.Length - 1).Select(w => w.W.GetComponent<wheelgraphicsscript>().slot).FirstOrDefault(sl => sl != null && sl.hasPart());
                    if (tmplHub == null) { Check(false, "a stock hub with a rim to copy"); _step = 6; return 1f; }
                    var rim = tmplHub.part().tosave; var tyreSlot = rim.GetComponentInChildren<wheelscript>()?.gumi;
                    _rimId = rim.id; _tyreId = tyreSlot != null && tyreSlot.hasPart() ? tyreSlot.part().tosave.id : -1;
                    _rimName = Norm(rim.name); _tyreName = _tyreId >= 0 ? Norm(tyreSlot.part().name) : null;
                    Write("mounting " + _rimName + " + " + (_tyreName ?? "no tyre") + " on the new hubs");
                    foreach (var w in Axles.Of(_car)[0].Wheels)
                    {
                        var r = Spawn(_rimId, w.Gfx.transform.position + Vector3.up * 1.5f);
                        if (r == null) continue;
                        if (!w.Hub.CanCraft(r.attachable)) Write("the hub " + w.Hub.name + " says it can't take " + r.name);
                        w.Hub.Craft(r.attachable);
                        if (_tyreName != null)
                        {
                            var t = Spawn(_tyreId, w.Gfx.transform.position + Vector3.up * 2.5f);
                            var g = r.GetComponentInChildren<wheelscript>()?.gumi;
                            if (t != null && g != null) g.Craft(t.attachable);
                        }
                    }
                    _step = 5; return 3f;
                }
                case 5:
                {
                    var ws = Axles.Of(_car)[0].Wheels;
                    Check(ws.All(w => w.Hub.hasPart() && w.Hub.part().tosave.id == _rimId && (_tyreId < 0 || HubTyreId(w) == _tyreId.ToString(Ic))),
                          "the new hubs hold a rim and tyre: " + string.Join(", ", ws.Select(w => w.W.name + "=" + HubText(w))));
                    Check(ws.All(w => Mathf.Abs(w.W.radius - Axles.Of(_car)[0].Wheels[0].W.radius) < 0.01f && w.W.radius > 0.2f), "the game sized the new wheels from their tyres: radius " + ws[0].W.radius.ToString("0.000", Ic));
                    _step = 6; return 2f;   // standing still: the new wheels carry their share of the car
                }
                case 6:
                {
                    var ws = Axles.Of(_car)[0].Wheels;
                    // a light car rests mostly on its own four: an added axle at their height touches the ground and takes a
                    // share, one of its wheels can hang a little
                    Check(ws.All(w => w.W.isGrounded) && ws.Sum(w => Load(w.W)) > 5f, "the new wheels stand on the ground and carry the car (" + string.Join(", ", ws.Select(w => w.W.name + " " + Load(w.W).ToString("0", Ic) + " N")) + ")");
                    _step = 7; return 1f;
                }
                case 7:
                    Calm("standing on the added axle");
                    Pl.GetOut(_car.transform.position + _car.transform.right * -3f + Vector3.up * 0.5f, forced: true);
                    _step = 8; return 2f;
                case 8:
                    _look = _car.RB != null ? _car.RB.worldCenterOfMass : _car.transform.position;
                    LookFromSide();
                    _step = 81; return 2f;
                case 81:
                    Panel.Close(); Shot("added-axle");   // the car with its new axle, the panel closed
                    Panel.Open(Panel.FindTarget()); Panel.Current = Panel.Tab.Axles;
                    _step = 9; return 2f;
                case 9:
                    Shot("edited");
                    Check(!_drawFault, "the panel drew every tab without errors");
                    Panel.Current = Panel.Tab.Engine; _step = 10; return 0.7f;
                case 10: Shot("tab-engine"); Panel.Current = Panel.Tab.Car; _step = 11; return 0.7f;
                case 11: Shot("tab-car"); Panel.Current = Panel.Tab.Wheels; _step = 111; return 0.7f;
                case 111: Shot("tab-wheels"); Check(GameUi.TypeInto("Track width", "12.5"), "the Track width row has a field to type in"); _step = 112; return 0.5f;
                case 112:
                {
                    float w = CarWheels.Of(_car).GetAxle(0, CarWheels.Value.Width);
                    Check(Mathf.Abs(w - 0.125f) < 0.002f, "typed 12.5 into Track width: the front track is " + (w * 100f).ToString("0.0", Ic) + " cm wider");
                    _step = 113; return 0.5f;
                }
                case 113:   // looking around with the panel open: the right mouse button held, the mouse moved
                case 115:
                {
                    var fps = mainscript.s.player;
                    if (!Sit(_car)) { if (++_wait > 20) { Check(false, "sat in the car again for the camera checks"); _step = 12; } return 1f; }   // (a step above got the player out)
                    _wait = 0;
                    if (!Panel.Opened) Panel.Open(_car);
                    if (_step == 115) fps.SwitchToOutsideView();
                    Panel.TestLook = true; Panel.TestLookX = 2f;
                    _lookFwd = LookCam() != null ? LookCam().transform.forward : Vector3.zero;
                    _step++; return 0.8f;
                }
                case 114:
                case 116:
                {
                    var fps = mainscript.s.player;
                    string view = _step == 114 ? "cockpit" : fps.camView ? "outside" : "outside (NOT switched)";
                    float turned = LookCam() != null ? Vector3.Angle(_lookFwd, LookCam().transform.forward) : 0f;
                    Check(Panel.Opened && mainscript.s.crsrLocked && Cursor.lockState == CursorLockMode.Locked && turned > 5f,
                          view + " view: with the right button held the camera turns with the mouse (" + turned.ToString("0", Ic) + " deg), the panel stays open");
                    Panel.TestLook = false; Panel.TestLookX = 0f;
                    _step = _step == 114 ? 1141 : 1161; return 0.3f;
                }
                case 1141:
                case 1161:
                    _lookFwd = LookCam() != null ? LookCam().transform.forward : Vector3.zero;
                    _step = _step == 1141 ? 1142 : 1162; return 0.5f;
                case 1142:
                case 1162:
                {
                    float still = LookCam() != null ? Vector3.Angle(_lookFwd, LookCam().transform.forward) : 99f;
                    Check(Panel.Opened && !mainscript.s.crsrLocked && Cursor.visible && Cursor.lockState == CursorLockMode.None && still < 1f,
                          "right button let go: the mouse is the panel's again and the camera stays (" + still.ToString("0.0", Ic) + " deg)");
                    if (_step == 1142) { _step = 115; return 0.2f; }
                    // the outside view follows the car with the panel open: the car moved 6 m, the camera with it
                    var cam = LookCam();
                    _camFromCar = cam != null ? cam.transform.position - _car.transform.position : Vector3.zero;
                    _car.RB.isKinematic = true;
                    _car.transform.position += _car.transform.forward * 6f; _car.RB.position = _car.transform.position;
                    _step = 1163; return 0.8f;
                }
                case 1163:
                {
                    var cam = LookCam();
                    float off = cam != null ? Vector3.Distance(cam.transform.position - _car.transform.position, _camFromCar) : 99f;
                    Check(Panel.Opened && mainscript.s.player.camView && off < 1.5f, "outside view with the panel open: the camera follows the car (moved 6 m, the camera stayed " + off.ToString("0.0", Ic) + " m off its place behind it)");
                    _car.RB.isKinematic = false;
                    mainscript.s.player.SwitchToCockpitView(false);
                    _step = 12; return 0.5f;
                }
                case 12:
                    Check(!_drawFault, "the Engine, Car and Wheels tabs drew without errors");
                    AxleEdits();
                    Panel.Close();
                    Data.Flush();
                    WriteState();
                    savedatascript.s.saveScreen.AutoSave();
                    Write("autosaved");
                    _step = 13; return 6f;
                default: return -1f;
            }
        }

        /// Axles added, one in the middle removed (its slots kept: every later slot keeps its number, the powered axle's rims
        /// stay in their hubs), the same kind added again (back in that place), 26 wheels, trimmed again. Ends with: the
        /// powered axle (rims), a removed one (hidden), a turning one.
        private static void AxleEdits()
        {
            var spec = Data.Car(_car); var ts = Axles.Ts(_car);
            int rear = CarWheels.Of(_car).AxleNames.Length - 1;
            Panel.AddAxle(_car, spec, Roles.Brake, rear);              // A1 dead
            Panel.AddAxle(_car, spec, Roles.Steer | Roles.Brake, 0);   // A2 turning
            var built = Axles.Of(_car);
            var a0hubs = built[0].Wheels.Select(w => w.Hub).ToList(); var a2slots = built[2].Wheels.SelectMany(w => w.Slots).ToList();
            var ids = a2slots.Select(x => ts.partslotscripts.IndexOf(x)).ToList(); int slots = ts.partslotscripts.Count;
            Panel.RemoveAxle(_car, spec, 1);
            Check(spec.Axles.Count == 3 && (spec.Axles[1].Roles & Roles.Removed) != 0 && built[1].Removed && built[1].Wheels.All(w => !w.Col.activeSelf && !w.Gfx.activeSelf),
                  "a middle axle removed: hidden, its place kept (" + spec.Axles.Count + " entries)");
            Check(ts.partslotscripts.Count == slots && a2slots.Select(x => ts.partslotscripts.IndexOf(x)).SequenceEqual(ids) && a2slots.All(x => x.id == ts.partslotscripts.IndexOf(x)),
                  "every slot after it keeps its number (" + string.Join(",", ids) + ")");
            Check(a0hubs.All(h => h.hasPart()), "the powered axle's rims stay in their hubs");
            Check(built[1].Wheels.All(w => !_car.allWH.Contains(w.W)) && _car.allWH.Count == _car.allWG.Count && _car.allWG.Count == _car.whColliders.Count,
                  "the removed axle left the game's wheel lists, which stay parallel (" + _car.allWH.Count + ")");
            Panel.AddAxle(_car, spec, Roles.Brake, rear);
            Check(spec.Axles.Count == 3 && (spec.Axles[1].Roles & Roles.Removed) == 0 && !built[1].Removed && built[1].Wheels.All(w => w.Col.activeSelf && _car.allWH.Contains(w.W)),
                  "a dead axle added again takes the removed one's place");
            for (int k = 0; k < 8; k++) Panel.AddAxle(_car, spec, Roles.Brake, rear);
            int wheels = CarWheels.CollidersOf(_car).Count(w => w.gameObject.activeInHierarchy);
            Check(spec.Axles.Count == 11 && built.Count == 11 && wheels > 16 && _car.allWH.Count == _car.allWG.Count && _car.allWG.Count == _car.whColliders.Count,
                  "11 added axles: " + wheels + " wheels, the game's lists parallel");
            for (int k = 0; k < 8; k++) Panel.RemoveAxle(_car, spec, spec.Axles.Count - 1);
            Check(spec.Axles.Count == 3 && built.Count == 3 && ts.partslotscripts.Count == slots, "the last ones removed for good: back to 3 (" + ts.partslotscripts.Count + " slots)");
            Panel.RemoveAxle(_car, spec, 1);
            Check(spec.Axles.Count == 3 && built[1].Removed && a0hubs.All(h => h.hasPart()), "the middle one removed again: powered (rims), removed, turning");
            Data.Flush();
        }

        /// The start car stands in the garage: out onto open ground (sky above, nothing around) for the pictures and pushes.
        private static void MoveToOpenGround()
        {
            var c = _car.transform; var start = c.position;
            foreach (float dist in new[] { 18f, 25f, 32f })
                foreach (var dir in new[] { -c.forward, c.forward, c.right, -c.right })
                {
                    var d = dir; d.y = 0f; d.Normalize();
                    var at = start + d * dist;
                    if (!Physics.Raycast(at + Vector3.up * 30f, Vector3.down, out var hit, 60f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (hit.collider.GetComponentInParent<tosaveitemscript>() != null || Vector3.Dot(hit.normal, Vector3.up) < 0.95f) continue;   // on an item, or a slope
                    var spot = hit.point;
                    if (Physics.Raycast(spot + Vector3.up * 0.5f, Vector3.up, 30f, ~0, QueryTriggerInteraction.Ignore)) continue;   // under a roof
                    bool blocked = false;
                    for (int k = 0; k < 8 && !blocked; k++)
                    {
                        var dir2 = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                        foreach (var h in Physics.RaycastAll(spot + Vector3.up * 1.2f, dir2, 4f, ~0, QueryTriggerInteraction.Ignore))
                            if (h.collider.GetComponentInParent<carscript>() != _car && !h.collider.transform.IsChildOf(Pl.transform)) { blocked = true; break; }
                    }
                    if (blocked) continue;
                    var rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(c.forward, Vector3.up), Vector3.up);
                    var rb = _car.RB;
                    if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.position = spot + Vector3.up * 1.2f; rb.rotation = rot; }
                    c.SetPositionAndRotation(spot + Vector3.up * 1.2f, rot);
                    Write("car moved " + dist.ToString("0", Ic) + " m out onto open ground");
                    return;
                }
            Write("no open ground found near the car: it stays where it is");
        }

        private static string _rimName, _tyreName;
        private static int _rimId, _tyreId;
        /// The force the wheel's suspension holds the car up with (0 in the air).
        private static float Load(WheelCollider w) => w.GetGroundHit(out var hit) ? hit.force : 0f;
        private static float Round3(float v) => Mathf.Round(v * 1000f) / 1000f;

        private static string HubTyre(Axles.BuiltWheel w)
        {
            var g = w.Hub.hasPart() ? w.Hub.part().GetComponentInChildren<wheelscript>()?.gumi : null;
            return g != null && g.hasPart() ? Norm(g.part().name) : "-";
        }
        private static string HubText(Axles.BuiltWheel w) => (w.Hub.hasPart() ? w.Hub.part().tosave.id.ToString(Ic) : "-") + "/" + HubTyreId(w);
        private static string HubTyreId(Axles.BuiltWheel w)
        {
            var g = w.Hub.hasPart() ? w.Hub.part().GetComponentInChildren<wheelscript>()?.gumi : null;
            return g != null && g.hasPart() ? g.part().tosave.id.ToString(Ic) : "-";
        }

        /// One of the game's items by its id (two prefabs can share a name), the dev menu's way.
        private static tosaveitemscript Spawn(int id, Vector3 at)
        {
            var g = itemdatabase.s.Item(id);
            string prefab = g != null ? g.name : "item " + id;
            var go = g != null ? mainscript.s.Spawn(g) : null;
            var ts = go != null ? go.GetComponent<tosaveitemscript>() : null;
            if (ts == null) { Write("could not spawn " + prefab); return null; }
            var rb = ts.GetComponent<Rigidbody>();
            if (rb != null) { rb.velocity = Vector3.zero; rb.position = at; }
            ts.transform.position = at;
            return ts;
        }

        private static void Calm(string when)
        {
            var rb = _car.RB;
            float v = rb != null ? rb.velocity.magnitude : 0f, w = rb != null ? rb.angularVelocity.magnitude : 0f;
            float up = Vector3.Dot(_car.transform.up, Vector3.up);
            Check(v < 2f && w < 1f && up > 0.9f, when + ": the car is calm (" + v.ToString("F2", Ic) + " m/s, " + w.ToString("F2", Ic) + " rad/s, up " + up.ToString("F3", Ic) + ")");
        }

        // ------------------------------------------------------------------ what a car is, comparable between machines and runs

        /// Lines "key value...": the added wheels' places and hub parts, the engine's and car's numbers, the final drive.
        private static List<string> View(carscript car)
        {
            var l = new List<string> { "axles " + Axles.Of(car).Count };
            int ai = 0;
            foreach (var a in Axles.Of(car)) l.Add("axle " + (ai++) + " " + (a.Removed ? "removed" : "on"));
            foreach (var w in Axles.Of(car).SelectMany(a => a.Wheels))
            {
                var p = w.W.transform.localPosition;
                l.Add("wheel " + w.W.name + " " + V3(p) + " " + w.W.suspensionDistance.ToString("F4", Ic) + " " + Axles.RolesOf(car, w.W));
                l.Add("hub " + w.W.name + " " + HubText(w));
            }
            var eng = Data.EngineOf(car);
            if (eng != null) foreach (var f in EngineTune.Fields.Where(f => f.FI != null)) l.Add("engine " + f.Name + " " + EngineTune.Get(eng, f).ToString("R", Ic));
            foreach (CarStats.Stat s in Enum.GetValues(typeof(CarStats.Stat))) l.Add("stat " + s + " " + CarStats.Get(car, s).ToString("R", Ic));
            l.Add("diff " + car.differentialRatio.ToString("R", Ic));
            return l;
        }

        /// null when the same, else the first lines that differ (numbers within 2 mm / 0.1 %).
        private static string Compare(List<string> mine, List<string> want)
        {
            var diffs = new List<string>();
            var m = mine.ToDictionary(Key, x => x); var w = want.ToDictionary(Key, x => x);
            foreach (var kv in w)
            {
                if (!m.TryGetValue(kv.Key, out var have)) { diffs.Add("missing " + kv.Value); continue; }
                if (!SameLine(have, kv.Value)) diffs.Add(have + " vs " + kv.Value);
            }
            foreach (var kv in m) if (!w.ContainsKey(kv.Key)) diffs.Add("extra " + kv.Value);
            return diffs.Count == 0 ? null : string.Join("; ", diffs.Take(6));
        }

        private static string Key(string line) { var f = line.Split(' '); return f[0] == "axles" || f[0] == "diff" ? f[0] : f[0] + " " + f[1]; }

        private static bool SameLine(string a, string b)
        {
            var x = a.Split(' '); var y = b.Split(' ');
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++)
            {
                if (x[i] == y[i]) continue;
                if (!float.TryParse(x[i], NumberStyles.Float, Ic, out var fx) || !float.TryParse(y[i], NumberStyles.Float, Ic, out var fy)) return false;
                if (Math.Abs(fx - fy) > Math.Max(0.002f, Math.Abs(fy) * 0.001f)) return false;
            }
            return true;
        }

        private static void WriteState()
        {
            var lines = new List<string> { "car " + Axles.Ts(_car).idInSave.ToString(Ic) };
            lines.AddRange(View(_car));
            File.WriteAllLines(StateFile, lines.ToArray());
            Write("state written: " + string.Join("; ", lines));
        }

        private static bool ReadState(out uint id, out List<string> view)
        {
            id = 0; view = null;
            if (!File.Exists(StateFile)) return false;
            var l = File.ReadAllLines(StateFile);
            if (l.Length < 2 || !l[0].StartsWith("car ")) return false;
            id = uint.Parse(l[0].Substring(4), Ic);
            view = l.Skip(1).Where(x => x.Length > 0).ToList();
            return true;
        }

        // ------------------------------------------------------------------ load

        private static List<string> _expect;
        private static readonly Dictionary<WheelCollider, float> _avg = new Dictionary<WheelCollider, float>();

        private static float LoadStep()
        {
            switch (_step)
            {
                case 0:
                {
                    if (!ReadState(out uint id, out _expect)) { Write("no state file from an earlier run"); return -1f; }
                    if (!savedatascript.s.items.TryGetValue(id, out var ts) || ts == null || ts.car == null) { Write("the car " + id + " is not loaded"); return -1f; }
                    _car = ts.car; _step = 1; _wait = 0;
                    return 1f;
                }
                case 1:
                {
                    var diff = Compare(View(_car), _expect);
                    if (diff != null && ++_wait < 15) return 1f;
                    Check(diff == null, "after loading, the car is as saved: added axles, rims and tyres in their hubs, engine, numbers" + (diff != null ? ": " + diff : " (" + _wait + " s)"));
                    var hubs = Axles.Of(_car).SelectMany(a => a.Wheels).Where(w => w.Hub.hasPart()).ToList();
                    Check(hubs.All(w => w.Hub.part().slot == w.Hub), "the rims are bolted into the added hubs, not glued on (" + hubs.Count + ")");
                    Check(_car.allWH.Count == _car.allWG.Count && _car.allWG.Count == _car.whColliders.Count && Axles.Of(_car).Where(a => !a.Removed).SelectMany(a => a.Wheels).All(w => _car.allWH.Contains(w.W)),
                          "the game listed the added wheels itself (" + _car.allWH.Count + " wheels)");
                    _step = 2; _wait = 0; return 1f;
                }
                case 2:
                    // a loaded car is held still until a player is near: sit in it, as a player would
                    if (!Sit(_car)) { if (++_wait > 20) { Check(false, "sat in the loaded car"); return -1f; } return 1f; }
                    float clear = Physics.Raycast(_car.transform.position + Vector3.up * 2f, Vector3.down, out var gh, 20f, ~0, QueryTriggerInteraction.Ignore) ? _car.transform.position.y - gh.point.y : -1f;
                    Write("loaded car seated: time scale " + Time.timeScale.ToString("0.##", Ic) + ", pause menu " + mainscript.s.pauseMenuOpen + ", car origin " + clear.ToString("0.00", Ic) + " m over " + (gh.collider != null ? gh.collider.name : "nothing"));
                    // the test window has no focus, so its pause menu is up and a single-player game runs no physics: it is
                    // stepped here, as the game would step it: 4 s to settle (a loaded car rocks on its springs), then each
                    // wheel's ground force averaged over 1 s
                    _avg.Clear();
                    if (Time.timeScale < 0.5f)
                    {
                        var mode = Physics.simulationMode;
                        Physics.simulationMode = SimulationMode.Script;
                        try
                        {
                            for (int k = 0; k < 200; k++) Physics.Simulate(0.02f);
                            for (int k = 0; k < 50; k++)
                            {
                                Physics.Simulate(0.02f);
                                foreach (var w in _car.allWH) { _avg.TryGetValue(w, out float f); _avg[w] = f + Load(w) / 50f; }
                            }
                        }
                        finally { Physics.simulationMode = mode; }
                        Write("stepped 5 s of physics (the paused test game runs none); average ground force: " + string.Join(", ", _avg.Select(kv => kv.Key.name + " " + kv.Value.ToString("0", Ic) + " N")));
                    }
                    _step = 3; return 4f;
                case 3:
                {
                    var ws = Axles.Of(_car).SelectMany(a => a.Wheels).Where(w => w.Hub.hasPart()).ToList();
                    var rb = _car.RB;
                    Write("loaded car: kinematic " + (rb != null && rb.isKinematic) + ", sleeping " + (rb != null && rb.IsSleeping()) + ", constraints " + (rb != null ? rb.constraints.ToString() : "-") +
                          ", whlocked " + _car.whlocked + "; wheels: " + string.Join("; ", _car.allWH.Select(w => w.name + " active " + w.gameObject.activeInHierarchy + " enabled " + w.enabled +
                          " grounded " + w.isGrounded + " " + Load(w).ToString("0", Ic) + " N radius " + w.radius.ToString("0.00", Ic) + " pos " + V3(w.transform.localPosition))));
                    float Avg(WheelCollider w) => _avg.TryGetValue(w, out var f) ? f : Load(w);
                    bool full = Axles.Of(_car).SelectMany(a => a.Wheels).All(w => w.Hub.hasPart());
                    if (full) Check(ws.Count > 0 && ws.All(w => w.W.isGrounded) && ws.Sum(w => Avg(w.W)) > 5f, "loaded: the added wheels with tyres stand on the ground and carry the car (" + string.Join(", ", ws.Select(w => w.W.name + " " + Avg(w.W).ToString("0", Ic) + " N")) + ")");
                    // a hub without its wheel (taken off in the two-game run): the car leans on that corner and the other side
                    // may hang; the wheels left still touch the ground
                    else Check(ws.All(w => w.W.isGrounded), "loaded, one added hub empty: the added wheels with tyres touch the ground (" + string.Join(", ", ws.Select(w => w.W.name + " " + Avg(w.W).ToString("0", Ic) + " N")) + ")");
                    if (_car.RB != null) _car.RB.velocity = Vector3.zero;
                    _step = 4; return 3f;
                }
                case 4:
                    Calm("loaded");
                    return -1f;
                default: return -1f;
            }
        }

        // ------------------------------------------------------------------ two games

        private static float HostStep()
        {
            var pl = Pl;
            switch (_step)
            {
                case 0:
                    if (Directory.Exists(Shared)) foreach (var f in Directory.GetFiles(Shared)) File.Delete(f);
                    Directory.CreateDirectory(Shared);
                    Write("hosting: " + Mp("Host", 27070, ""));
                    Event("host", "hosting");
                    _step = 1; _wait = 0;
                    return 1f;
                case 1:
                {
                    var s = MpStatus();
                    if (!s.Contains("\"remotePlayers\":0") && s.Contains("\"remotePlayers\":")) { Write("a player joined"); _step = 2; return 45f; }
                    if (++_wait > 300) { Write("nobody joined in 5 minutes"); return -1f; }
                    return 1f;
                }
                case 2:
                {
                    if (!ReadState(out uint id, out _expect) || !savedatascript.s.items.TryGetValue(id, out var ts) || ts == null || ts.car == null) { Write("the saved car is not here"); return -1f; }
                    _car = ts.car;
                    var diff = Compare(View(_car), _expect);
                    if (diff != null && ++_wait < 15) return 1f;
                    Check(diff == null, "host: the loaded car is as saved" + (diff != null ? ": " + diff : ""));
                    uint net = WorldObjectId(_car.gameObject);
                    if (net == 0) { if (++_wait > 330) { Write("the car never got a session id"); return -1f; } ShareWorldObject(_car.gameObject); return 1f; }
                    File.WriteAllLines(SharedFile("host-view-1.txt"), View(_car).ToArray());
                    Event("host", "view1 " + net);
                    _step = 3; _wait = 0;
                    return 1f;
                }
                case 3:
                    if (FindEvent("join", "view1-checked") == null) return Waiting("the joiner's first check");
                    _step = 4; _wait = 0; return 0.5f;
                case 4:
                {
                    if (!Sit(_car)) { if (++_wait > 20) { Check(false, "host: sat in the driver's seat"); return -1f; } return 1f; }
                    Check(Revamp.WhyNot(_car) == null, "host: may edit the car as its driver");
                    var spec = Data.Car(_car);
                    for (int k = 0; k < 8; k++) Panel.AddAxle(_car, spec, Roles.Brake, CarWheels.Of(_car).AxleNames.Length - 1);
                    var f = EngineTune.Of(EngineTune.Kind.Torque);
                    EngineTune.Set(Data.EngineOf(_car), f, EngineTune.Stock(Data.EngineOf(_car), f) * 2f);
                    int wheels = CarWheels.CollidersOf(_car).Count(w => w.gameObject.activeInHierarchy);
                    Check(Axles.Of(_car).Count == 10 && !Axles.Of(_car)[1].Removed && wheels > 16, "host: 8 dead axles added live, the removed one put back first (" + Axles.Of(_car).Count + " added, " + wheels + " wheels)");
                    Data.Flush();
                    _step = 5; return 3f;
                }
                case 5:
                    File.WriteAllLines(SharedFile("host-view-2.txt"), View(_car).ToArray());
                    Event("host", "edit2");
                    _step = 6; _wait = 0; return 1f;
                case 6:
                    if (FindEvent("join", "edit2-checked") == null) return Waiting("the joiner's second check");
                    pl.GetOut(_car.transform.position + _car.transform.right * -4f + Vector3.up * 0.5f, forced: true);
                    _step = 7; return 2f;
                case 7:
                    pl.Teleport(_car.transform.position + _car.transform.right * -8f + Vector3.up * 0.5f);
                    Event("host", "left");
                    _step = 8; _wait = 0; return 1f;
                case 8:
                {
                    if (FindEvent("join", "edit3") == null) return Waiting("the joiner's edit");
                    var expect = File.ReadAllLines(SharedFile("join-view-3.txt")).ToList();
                    var diff = Compare(View(_car), expect);
                    if (diff != null && ++_wait < 12) return 1f;
                    Check(diff == null, "host: sees the joiner take a rim off an added hub and remove the dead axle" + (diff != null ? ": " + diff : " (" + _wait + " s)"));
                    Check(Revamp.WhyNot(_car) != null, "host: may not edit the car the joiner drives: " + Revamp.WhyNot(_car));
                    _step = 9; return 2f;
                }
                case 9:
                    WriteState();
                    savedatascript.s.saveScreen.AutoSave();
                    Write("autosaved with the joiner's changes");
                    Event("host", "done");
                    _step = 10; _wait = 0; return 3f;
                case 10:
                    if (FindEvent("join", "done") == null && ++_wait < 60) return 1f;
                    return -1f;
                default: return -1f;
            }
        }

        private static float JoinStep()
        {
            switch (_step)
            {
                case 0:
                {
                    var ev = FindEvent("host", "view1");
                    if (ev == null) return Waiting("the host's car");
                    uint net = uint.Parse(ev.Split(' ')[1], Ic);
                    var go = FindWorldObject(net);
                    _car = go != null ? go.GetComponentInChildren<carscript>() : null;
                    if (_car == null) { if (++_wait > 60) { Write("the host's car " + net + " is not here"); return -1f; } return 1f; }
                    _expect = File.ReadAllLines(SharedFile("host-view-1.txt")).ToList();
                    _step = 1; _wait = 0; return 1f;
                }
                case 1:
                {
                    var diff = Compare(View(_car), _expect);
                    if (diff != null && ++_wait < 15) return 1f;
                    Check(diff == null, "joiner: the car came with its added axle, rims and tyres, engine and numbers" + (diff != null ? ": " + diff : " (" + _wait + " s)"));
                    Check(Revamp.WhyNot(_car) != null, "joiner: may not edit a car it doesn't own: " + Revamp.WhyNot(_car));
                    Check(Axles.Ts(_car).partslotscripts.Count >= Axles.Of(_car).SelectMany(a => a.Wheels).Count(), "joiner: the copy has the added hub slots (" + Axles.Ts(_car).partslotscripts.Count + " slots)");
                    Event("join", "view1-checked");
                    _step = 2; _wait = 0; return 1f;
                }
                case 2:
                    if (FindEvent("host", "edit2") == null) return Waiting("the host's edit");
                    _expect = File.ReadAllLines(SharedFile("host-view-2.txt")).ToList();
                    _step = 3; _wait = 0; return 0.5f;
                case 3:
                {
                    var diff = Compare(View(_car), _expect);
                    if (diff != null && ++_wait < 20) return 0.5f;
                    Check(diff == null, "joiner: sees the host's live axles (past 16 wheels) and doubled torque" + (diff != null ? ": " + diff : " (" + (_wait * 0.5f).ToString("F1", Ic) + " s)"));
                    // RevaMP draws a copy's wheels from the owner's stream: every added hub next to its collider (past 16 too)
                    Panel.RedrawWheels(_car);
                    var far = Axles.Of(_car).Where(a => !a.Removed).SelectMany(a => a.Wheels).Where(x => (x.G.T.position - x.W.transform.position).magnitude > 1f).Select(x => x.W.name).ToList();
                    Check(far.Count == 0, "joiner: the copy draws every added wheel where it is" + (far.Count > 0 ? " (not: " + string.Join(", ", far) + ")" : ""));
                    Event("join", "edit2-checked");
                    _step = 4; _wait = 0; return 1f;
                }
                case 4:
                    if (FindEvent("host", "left") == null) return Waiting("the host to get out");
                    _step = 5; _wait = 0; return 1f;
                case 5:
                    if (!Sit(_car) || Revamp.WhyNot(_car) != null) { if (++_wait > 30) { Check(false, "joiner: took the wheel (" + Revamp.WhyNot(_car) + ")"); return -1f; } return 1f; }
                    Check(true, "joiner: took the wheel and may edit (" + _wait + " s)");
                    _step = 6; return 1f;
                case 6:
                {
                    // a rim off the powered axle's left hub, the game's way (it falls off), then the empty dead axle off
                    var w = Axles.Of(_car)[0].Wheels[0];
                    bool off = w.Hub.hasPart() && w.Hub.UnCraft(true);
                    Check(off && !w.Hub.hasPart(), "joiner: took the rim off " + w.Hub.name);
                    var spec = Data.Car(_car);
                    Panel.RemoveAxle(_car, spec, 1);
                    Data.Flush();
                    Check(Axles.Of(_car)[1].Removed && Axles.Of(_car).Count == 10, "joiner: removed a middle axle (its place kept)");
                    _step = 7; return 3f;
                }
                case 7:
                    File.WriteAllLines(SharedFile("join-view-3.txt"), View(_car).ToArray());
                    Event("join", "edit3");
                    _step = 8; _wait = 0; return 1f;
                case 8:
                    if (FindEvent("host", "done") == null) return Waiting("the host to finish");
                    Event("join", "done");
                    return -1f;
                default: return -1f;
            }
        }

        private static float Waiting(string what)
        {
            if (++_wait > 300) { Write("waited 5 minutes for " + what); return -1f; }
            return 1f;
        }

        // ------------------------------------------------------------------ helpers

        private static string Norm(string n) => n.Replace("(Clone)", "").Trim();
        private static string V3(Vector3 v) => v.x.ToString("F4", Ic) + " " + v.y.ToString("F4", Ic) + " " + v.z.ToString("F4", Ic);

        /// Into the car's driver seat: stepped beside it first when farther than 3 m (the game's GetIn sweeps the body
        /// from where it stands). True once seated.
        private static bool Sit(carscript car)
        {
            var pl = Pl;
            if (pl.seat != null && pl.seat.Car == car && pl.seat.driverSeat0) { _sitSteps = 0; return true; }
            var seat = car.GetComponentsInChildren<seatscript>(true).FirstOrDefault(x => x.driverSeat0);
            if (seat == null) { SitWhy("no driver seat"); return false; }
            if (!seat.FreeCanSit()) { SitWhy("driver seat taken (inUse " + seat.inUse + ", inUseMulti " + seat.inUseMulti + ")"); return false; }
            var flat = pl.transform.position - seat.transform.position; flat.y = 0f;
            if (flat.magnitude > 3f && _sitSteps < 2)
            {
                var away = seat.transform.position - car.transform.position; away.y = 0f;
                if (away.sqrMagnitude < 0.01f) away = car.transform.right;
                pl.Teleport(seat.transform.position + away.normalized * 2.2f + Vector3.up * 0.5f);
                _sitSteps++;
                SitWhy("stepped beside the seat from " + flat.magnitude.ToString("F1", Ic) + " m");
                return false;
            }
            pl.GetIn(seat);
            if (pl.seat == seat) { _sitSteps = 0; return true; }
            SitWhy("GetIn from " + flat.magnitude.ToString("F1", Ic) + " m left the player " + (pl.seat != null ? "in " + pl.seat.name : "standing"));
            return false;
        }

        private static int _sitSteps;
        private static string _sitWhy = "";
        private static void SitWhy(string why) { if (why != _sitWhy) Write("sit: " + why); _sitWhy = why; }

        /// The player 5 m off a side of the car with a clear view, a little above, looking at it; screenshots from there.
        private static void LookFromSide()
        {
            var pl = Pl;
            var cam = pl.Cam.transform;
            var camOff = cam.position - pl.transform.position;
            var r = _car.transform.right; var f = _car.transform.forward;
            Vector3 camPos = Vector3.zero; string from = "";
            foreach (var (dir, name) in new[] { (-r, "left"), (r, "right"), (-r + f, "front left"), (r + f, "front right"), (-r - f, "rear left"), (r - f, "rear right") })
            {
                var d = dir; d.y = 0f;
                camPos = _look + d.normalized * 6f + Vector3.up * 1.0f; from = name;
                bool clear = !Physics.Raycast(camPos, Vector3.up, 15f, ~0, QueryTriggerInteraction.Ignore);
                if (clear) foreach (var h in Physics.RaycastAll(camPos, _look - camPos, (_look - camPos).magnitude, ~0, QueryTriggerInteraction.Ignore))
                    if (h.collider.GetComponentInParent<carscript>() != _car && !h.collider.transform.IsChildOf(pl.transform)) { clear = false; break; }
                if (clear) break;
            }
            _shotPos = camPos; Write("camera from the car's " + from);
            if (Physics.Raycast(camPos + Vector3.up * 20f, Vector3.down, out var hit, 40f, ~0, QueryTriggerInteraction.Ignore))
                camPos.y = Mathf.Max(camPos.y, hit.point.y + camOff.y);
            pl.Teleport(camPos - camOff);
            var dv = _look - camPos; var flat = new Vector3(dv.x, 0f, dv.z);
            if (flat.sqrMagnitude > 1e-4f) pl.BodyRot.rotation = Quaternion.LookRotation(flat);
            pl.FyRot = -Mathf.Atan2(dv.y, flat.magnitude) * Mathf.Rad2Deg;
            if (!mainscript.IsVR()) pl.Th.localEulerAngles = new Vector3(pl.FyRot, 0f, 0f);
        }

        /// A camera of our own rendered into a texture (a screen capture is black in a test game's own window station).
        private static Vector3 _shotPos;
        private static void Shot(string name)
        {
            Panel.RedrawWheels(_car);
            var go = new GameObject("CarEditorShot");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(Pl.Cam); cam.fieldOfView = 55f;
            go.transform.SetPositionAndRotation(_shotPos, Quaternion.LookRotation(_look - _shotPos));
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            GameUi.RenderWith(cam, () => cam.Render());   // the open panel in the picture too
            cam.targetTexture = null;
            UnityEngine.Object.Destroy(go);
            var was = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
            RenderTexture.active = was;
            File.WriteAllBytes(Path.Combine(Paths.BepInExRootPath, "CarEditor-" + name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex); rt.Release(); UnityEngine.Object.Destroy(rt);
            Write("screenshot " + name);
        }

        // RevaMP, by reflection
        private static object Call(string type, string method, params object[] args)
        {
            var t = AccessTools.TypeByName(type);
            var m = t != null ? AccessTools.Method(t, method) : null;
            if (m == null) return null;
            var ps = m.GetParameters();
            var call = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++) call[i] = i < args.Length ? Convert.ChangeType(args[i], ps[i].ParameterType, Ic) : ps[i].DefaultValue;
            return m.Invoke(null, call);
        }
        private static string Mp(string method, params object[] args) => Call("TLDRevamp.Net.Mp", method, args) as string ?? "(no RevaMP " + method + ")";
        private static string MpStatus() { try { return Mp("Status"); } catch { return ""; } }
        private static uint WorldObjectId(GameObject go) => Call("TLDRevamp.Multiplayer.MpApi", "WorldObjectId", go) is uint u ? u : 0;
        private static void ShareWorldObject(GameObject go) => Call("TLDRevamp.Multiplayer.MpApi", "ShareWorldObject", go);
        private static GameObject FindWorldObject(uint id) => Call("TLDRevamp.Multiplayer.MpApi", "FindWorldObject", id) as GameObject;

        private static string SharedFile(string name) => Path.Combine(Shared, name);
        private static void Event(string who, string line)
        {
            Directory.CreateDirectory(Shared);
            File.AppendAllText(SharedFile(who + "-events.txt"), line + Environment.NewLine);
            Write("event " + line);
        }
        private static string FindEvent(string who, string prefix)
        {
            var f = SharedFile(who + "-events.txt");
            if (!File.Exists(f)) return null;
            return File.ReadAllLines(f).FirstOrDefault(l => l.StartsWith(prefix));
        }
    }
}
