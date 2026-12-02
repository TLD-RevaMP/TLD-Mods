using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CarEditor
{
    /// The Car Editor panel: the open key (F7) opens it for the car the player sits in, else the car they look at (or
    /// the nearest within 8 m). In the game's own look (GameUi); a plain panel (IMGUI, the same rows) if the game's
    /// menu pieces can't be found. While it is open the mouse is free and the camera stays still; Esc or the key closes it.
    internal static class Panel
    {
        internal enum Tab { Wheels, Axles, Engine, Car }
        internal static Tab Current = Tab.Wheels;
        internal static bool EachWheel;
        internal static string AxleWhy;

        internal static bool Opened { get; private set; }
        /// The test: its unfocused window has the pause menu up, which closes the panel for a player.
        internal static bool TestIgnorePause;
        internal static carscript Target { get; private set; }
        private static bool _game;   // shown in the game's look (else the plain panel)
        private static bool _cursorVisible;
        private static CursorLockMode _cursorLock;
        private static string _notice;
        private static float _noticeUntil;

        private static fpscontroller Pl => mainscript.s != null ? mainscript.s.player : null;

        internal static void Tick()
        {
            var pl = Pl;
            bool inWorld = pl != null && DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu;
            if (inWorld && Plugin.OpenKey.Value.IsDown() && !mainscript.s.SomeInputSelected() && !mainscript.s.pauseMenuOpen)
            {
                if (Opened) Close(); else Open(FindTarget());
            }
            if (Opened && (!inWorld || (mainscript.s.pauseMenuOpen && !TestIgnorePause) || Target == null || !Target.gameObject.activeInHierarchy ||
                (Target.transform.position - pl.transform.position).sqrMagnitude > 25f * 25f)) Close();
            GameUi.Tick(Target, Opened && _game);
            if (!Opened) return;
            FreeCursor();
            if (!Looking) RedrawWheels(Target);   // while looking the mouse is locked and the game draws them itself
        }

        /// The game draws a wheel (wheelgraphicsscript.Graphics) only while the mouse is locked: with the panel open the
        /// tyres would stay where they were until it closes. Drawn here instead, the game's way (on another player's
        /// car RevaMP draws them from the owner's suspension travel through the same call).
        internal static void RedrawWheels(carscript car)
        {
            var ms = mainscript.s;
            if (ms == null || car == null) return;
            bool keep = ms.crsrLocked;
            ms.crsrLocked = true;
            try
            {
                foreach (var g in car.GetComponentsInChildren<wheelgraphicsscript>())
                    if (g != null && g.W != null) g.Graphics();
            }
            finally { ms.crsrLocked = keep; }
        }

        internal static void Open(carscript car)
        {
            if (car == null) { Notice("Sit in a car or look at one, then press " + Plugin.OpenKey.Value + "."); return; }
            if (CarWheels.Of(car).Wheels.Count == 0) { Notice(Name(car) + " has no wheels to edit."); return; }
            if (!Opened) { _cursorVisible = Cursor.visible; _cursorLock = Cursor.lockState; }
            Target = car; Opened = true; _scroll = Vector2.zero; AxleWhy = null;
            _game = GameUi.Show(car);
        }

        internal static void Close()
        {
            if (!Opened) return;
            Opened = false; Target = null; Looking = false;
            GameUi.Hide();
            Cursor.lockState = _cursorLock; Cursor.visible = _cursorVisible;
        }

        private static void Notice(string s)
        {
            GameUi.Notice(s);
            _notice = s; _noticeUntil = Time.realtimeSinceStartup + 4f;
        }

        internal static void FreeCursor()
        {
            Looking = WantsLook();
            if (Looking)
            {
                // the right mouse button held: the mouse is the game's again (locked), so it turns the camera in either view
                if (mainscript.s != null) mainscript.s.crsrLocked = true;
                Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
                return;
            }
            if (mainscript.s != null) mainscript.s.crsrLocked = false;   // the game's look, clicks and keys on held items stop
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }

        /// Looking around with the panel open: the right mouse button held (not while typing a number).
        internal static bool Looking;
        /// Tests: as if the right mouse button were held.
        internal static bool TestLook; internal static float TestLookX;
        internal static bool WantsLook() => Opened && !GameUi.Typing && (TestLook || Input.GetMouseButton(1));

        /// What FindTarget last decided, for the test log.
        internal static string LastFind = "";

        /// The car the player sits in; else the one in the middle of the screen within 10 m; else the nearest within 8 m.
        internal static carscript FindTarget()
        {
            var pl = Pl;
            if (pl == null) return null;
            if (pl.Car != null) { LastFind = "sitting in it"; return pl.Car; }
            if (pl.seat != null && pl.seat.Car != null) { LastFind = "its seat"; return pl.seat.Car; }
            LastFind = "";
            if (pl.Cam != null)
            {
                var ray = new Ray(pl.Cam.transform.position, pl.Cam.transform.forward);
                var hits = Physics.RaycastAll(ray, 10f, ~0, QueryTriggerInteraction.Ignore);
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                foreach (var h in hits)
                {
                    if (h.collider == null || h.collider.transform.IsChildOf(pl.transform)) continue;
                    var c = h.collider.GetComponentInParent<carscript>();
                    if (c != null) { LastFind = "looked at (" + h.collider.name + ", " + h.distance.ToString("F1") + " m)"; return c; }
                    LastFind = "the look hit " + h.collider.name + " at " + h.distance.ToString("F1") + " m; ";
                    break;   // something else is in the way
                }
            }
            carscript best = null; float bestD = 8f * 8f;
            foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>())
            {
                // the nearest point of the car's body, not its origin (which sits between the axles, near the ground)
                var rb = c.RB;
                var at = rb != null ? rb.worldCenterOfMass : c.transform.position;
                float d = (at - pl.transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = c; }
            }
            LastFind += best != null ? "nearest within 8 m (" + Mathf.Sqrt(bestD).ToString("F1") + " m)" : "no car within 8 m";
            return best;
        }

        internal static string Name(carscript c) => c == null ? "" : c.name.Replace("(Clone)", "").Trim();

        /// Room for another added axle of this kind: a removed one with the same hubs to put back, or a place left.
        internal static bool CanAdd(CarSpec spec, int template) =>
            spec.Axles.Exists(a => (a.Roles & Roles.Removed) != 0 && a.Template == template) || spec.Axles.Count < Axles.MaxAdded;

        /// An added axle off: what is on its hubs falls off. The last one goes for good (with any removed ones before
        /// it); one in the middle keeps its hub slots, empty and hidden, so later axles' slots keep their numbers.
        internal static void RemoveAxle(carscript car, CarSpec spec, int index)
        {
            if (index < 0 || index >= spec.Axles.Count) return;
            spec.Axles[index].Roles |= Roles.Removed;
            Axles.Apply(car, spec, false);   // the middle ones hidden, their parts off
            while (spec.Axles.Count > 0 && (spec.Axles[spec.Axles.Count - 1].Roles & Roles.Removed) != 0) spec.Axles.RemoveAt(spec.Axles.Count - 1);
            Axles.Apply(car, spec, false);
            Data.CarChanged(car);
            RedrawWheels(car);
        }

        internal static void AddAxle(carscript car, CarSpec spec, byte roles, int template)
        {
            var fresh = Axles.NewSpec(car, roles, template);
            int hole = spec.Axles.FindIndex(a => (a.Roles & Roles.Removed) != 0 && a.Template == fresh.Template);
            if (hole >= 0) spec.Axles[hole] = fresh;              // a removed axle with the same hubs back in its place
            else if (spec.Axles.Count < Axles.MaxAdded) spec.Axles.Add(fresh);
            else { AxleWhy = "No room for another axle."; return; }
            Axles.Apply(car, spec, false);
            Data.CarChanged(car);
            RedrawWheels(car);
            AxleWhy = Axles.Of(car).Count == spec.Axles.Count ? null : "The axle could not be built.";
        }

        // ------------------------------------------------------------------ the plain panel (IMGUI), when the game's pieces are missing

        private static GUIStyle _box, _title, _label, _muted, _value, _button, _warn;
        private static Vector2 _scroll;
        private static List<Item> _items; private static string _itemsSig;
        private static float Scale => Mathf.Clamp(Screen.height / 1080f, 0.5f, 4f) * Plugin.UiScale.Value;

        private static Texture2D Tex(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c); t.Apply(); return t;
        }

        private static void Styles()
        {
            if (_box != null && _box.normal.background != null) return;
            var ink = new Color(0.16f, 0.16f, 0.16f); var faded = new Color(0.43f, 0.40f, 0.31f);
            _box = new GUIStyle(GUI.skin.box) { padding = new RectOffset(16, 16, 14, 14) };
            _box.normal.background = Tex(new Color(1f, 0.953f, 0.816f, 0.97f));
            _title = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, wordWrap = true }; _title.normal.textColor = ink;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleLeft }; _label.normal.textColor = ink;
            _muted = new GUIStyle(_label) { fontSize = 13, wordWrap = true }; _muted.normal.textColor = faded;
            _warn = new GUIStyle(_muted) { fontSize = 14, fontStyle = FontStyle.Bold }; _warn.normal.textColor = new Color(1f, 0.39f, 0f);
            _value = new GUIStyle(_label) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
            _button.normal.background = Tex(new Color(0.91f, 0.86f, 0.68f)); _button.normal.textColor = new Color(0.4f, 0.4f, 0.4f);
            _button.hover.background = Tex(new Color(0.85f, 0.80f, 0.60f)); _button.hover.textColor = ink;
            _button.active.background = Tex(new Color(0.79f, 0.74f, 0.53f)); _button.active.textColor = ink;
            _button.onNormal.background = Tex(new Color(0.79f, 0.74f, 0.53f)); _button.onNormal.textColor = new Color(0.31f, 0.72f, 0.12f);
        }

        internal static void Draw()
        {
            bool notice = !_game && _notice != null && Time.realtimeSinceStartup < _noticeUntil && !Opened;
            if ((!Opened || _game) && !notice) return;
            Styles();
            float s = Scale;
            var keep = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1f));
            float sw = Screen.width / s, sh = Screen.height / s;
            try
            {
                if (!Opened)
                {
                    GUILayout.BeginArea(new Rect(sw / 2f - 260f, sh * 0.7f, 520f, 80f), _box);
                    GUILayout.Label(_notice, _label);
                    GUILayout.EndArea();
                    return;
                }
                if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape) { Event.current.Use(); Close(); return; }
                const float width = 580f;
                GUILayout.BeginArea(new Rect(sw - width - 24f, 40f, width, sh - 80f));
                GUILayout.BeginVertical(_box);
                Body();
                GUILayout.EndVertical();
                GUILayout.EndArea();
            }
            finally { GUI.matrix = keep; }
        }

        private static void Body()
        {
            var car = Target;
            GUILayout.Label("Car Editor: " + Name(car), _title);
            string why = Revamp.WhyNot(car);
            if (why != null) GUILayout.Label(why, _warn);
            bool on = why == null;
            Current = (Tab)GUILayout.Toolbar((int)Current, Tabs.Names, _button, GUILayout.Height(28f));
            GUILayout.Space(6f);
            // the rows are built again only when the tab's shape changes (between events of one frame they must not)
            if (Event.current.type == EventType.Layout)
            {
                string sig = Current + "|" + car.GetInstanceID() + "|" + Tabs.Signature(Current, car);
                if (sig != _itemsSig || _items == null) { _items = Tabs.Build(Current, car); _itemsSig = sig; }
            }
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUILayout.MaxHeight(Screen.height / Scale - 260f));
            if (_items != null) foreach (var it in _items) DrawItem(it, on);
            GUILayout.EndScrollView();
            GUILayout.Space(10f);
            if (GUILayout.Button("Close (" + Plugin.OpenKey.Value + ")", _button, GUILayout.Width(150f))) Close();
        }

        private static void DrawItem(Item it, bool on)
        {
            switch (it)
            {
                case HeadItem h:
                    GUILayout.Space(8f);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(h.Text, _title);
                    GUILayout.FlexibleSpace();
                    if (h.Stock != null)
                    {
                        GUI.enabled = on && (h.StockOn?.Invoke() ?? true);
                        if (GUILayout.Button(h.StockLabel, _button, GUILayout.Width(90f))) h.Stock();
                        GUI.enabled = true;
                    }
                    GUILayout.EndHorizontal();
                    break;
                case TextItem t:
                    string s = t.Text();
                    if (s.Length > 0) GUILayout.Label(s, t.Warn ? _warn : _label);
                    break;
                case SlideItem sl:
                {
                    float v = sl.Get();
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(sl.Label, _label, GUILayout.Width(sl.Reset != null ? 140f : 120f));
                    GUI.enabled = on;
                    float nv = v;
                    if (GUILayout.Button("-", _button, GUILayout.Width(28f))) nv = v - sl.Step;
                    float slid = GUILayout.HorizontalSlider(v, Mathf.Min(sl.Min, v), Mathf.Max(sl.Max, v), GUILayout.Width(sl.Reset != null ? 120f : 170f), GUILayout.Height(22f));
                    if (Mathf.Abs(slid - v) > 1e-5f) nv = Mathf.Round(slid * sl.Snap) / sl.Snap;
                    if (GUILayout.Button("+", _button, GUILayout.Width(28f))) nv = v + sl.Step;
                    GUILayout.Label(sl.Text(v), _value, GUILayout.Width(sl.Reset != null ? 120f : 90f));
                    if (sl.Reset != null)
                    {
                        GUI.enabled = on && (sl.Changed?.Invoke() ?? true);
                        if (GUILayout.Button("Stock", _button, GUILayout.Width(60f))) { sl.Reset(); nv = v; }
                    }
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                    if (on && Mathf.Abs(nv - v) > Mathf.Max(1e-5f, sl.Step * 0.04f)) sl.Set(nv);
                    break;
                }
                case FlagsItem f:
                    GUILayout.BeginHorizontal();
                    GUI.enabled = on;
                    for (int i = 0; i < f.Labels.Length; i++)
                    {
                        if (i == 3) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                        bool was = f.Get(i);
                        bool now = GUILayout.Toggle(was, " " + f.Labels[i], _button, GUILayout.Width(170f));
                        if (now != was) f.Set(i, now);
                    }
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                    break;
                case ButtonsItem b:
                    GUILayout.BeginHorizontal();
                    for (int i = 0; i < b.Labels.Length; i++)
                    {
                        GUI.enabled = on && (b.On?.Invoke(i) ?? true);
                        if (GUILayout.Button(b.Labels[i], _button, GUILayout.Width(170f))) b.Do[i]();
                    }
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                    break;
            }
        }
    }

    /// While the panel is open the game keeps the mouse free: it locks it again every frame (mainscript.Update).
    [HarmonyPatch(typeof(mainscript), "Update")]
    internal static class KeepCursorFree
    {
        private static void Postfix() { if (Panel.Opened) Panel.FreeCursor(); }
    }

    /// Looking around with the panel open: the mouse buttons do nothing in the game meanwhile (no shot, no pick-up, no
    /// use of the held item), as with the panel's mouse free.
    [HarmonyPatch(typeof(inputscript), "Update")]
    internal static class LookOnly
    {
        private static void Postfix(inputscript __instance)
        {
            if (!Panel.WantsLook()) return;
            __instance.lmb = __instance.lmbDown = __instance.lmbUp = false;
            __instance.rmb = __instance.rmbDown = __instance.rmbUp = false;
            __instance.mmb = __instance.mmbDown = __instance.mmbUp = false;
            if (Panel.TestLook) __instance.lookX = Panel.TestLookX;   // tests: the mouse moved
        }
    }

    /// The outside view follows the car with the panel open. The game moves that camera with the car only while the
    /// mouse is locked (fpscontroller.Update), and the panel frees it: the camera stayed where it was and the car drove
    /// off. For the camera's own update the mouse counts as locked, with no mouse movement, wheel or buttons, so it
    /// follows the car and does not turn.
    [HarmonyPatch(typeof(fpscontroller), "Update")]
    internal static class OutsideViewFollows
    {
        private static readonly bool Off = System.Environment.GetEnvironmentVariable("CE_NOFOLLOW") == "1";   // tests: the old behaviour
        private static void Prefix(fpscontroller __instance, out bool __state)
        {
            __state = false;
            var ms = mainscript.s;
            if (Off || !Panel.Opened || Panel.Looking || ms == null || ms.crsrLocked || __instance != ms.player || !__instance.camView || __instance.seat == null) return;
            var i = __instance.input;
            if (i == null) return;
            i.lookX = 0f; i.lookY = 0f; i.scroll = 0f;
            i.lmb = i.lmbDown = i.lmbUp = false; i.rmb = i.rmbDown = i.rmbUp = false; i.mmb = i.mmbDown = i.mmbUp = false;
            ms.crsrLocked = true; __state = true;
        }

        private static void Finalizer(bool __state) { if (__state && mainscript.s != null) mainscript.s.crsrLocked = false; }
    }

    /// The camera key (C: cockpit / outside view) does nothing while the panel is open. The game switches the view on
    /// the key but moves the camera to it only while the mouse is locked (fpscontroller, crsrLocked), and the panel frees
    /// the mouse: a switch made then left the camera half in one view, half in the other.
    [HarmonyPatch(typeof(inputscript), nameof(inputscript.DriveStuff2))]
    internal static class NoViewSwitch
    {
        private static void Postfix(inputscript __instance)
        {
            if (!Panel.Opened) return;
            __instance.cam = false; __instance.camUp = false; __instance.camDown = false;
        }
    }

    /// Esc closes the panel instead of opening the pause menu.
    [HarmonyPatch(typeof(mainscript), nameof(mainscript.PressedEscape))]
    internal static class EscClosesPanel
    {
        private static bool Prefix()
        {
            if (!Panel.Opened) return true;
            Panel.Close();
            return false;
        }
    }
}
