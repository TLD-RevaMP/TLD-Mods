using System;
using System.Collections.Generic;
using System.Globalization;
using RoadSigns.Core;
using UnityEngine;

namespace RoadSigns
{
    /// What one sign says: one side road, followed as it is driven.
    public sealed class SignModel
    {
        public object Clone() => MemberwiseClone();
        public string Route = "?";
        public RouteEnd End;
        /// km: to the main road again (or as far as it was followed), to its next junction (NaN: none), saved (negative:
        /// longer); EndsAt: the road it stops at.
        public double Length, NextJunction = double.NaN, Saving = double.NaN;
        public string EndsAt;
        public int Fuel, Shops, Workshops, Houses, Water;
        /// This face's readers would come back onto the main road behind them (the route rejoins it the other way):
        /// a loop, a detour, not a shortcut (asked for 2026-12-20: mark it).
        public bool Loop;
        /// A side-road intersection sign (a board facing the approach): Turn is from that reader's approach to the
        /// outgoing arm toward Route 1 (-1 left, 0 straight, +1 right), Length is the km back to Route 1.
        public bool Junction;
        public int Turn;
        /// An intersection sign's arrow points this way (degrees, + right, to the nearest 15): with five roads meeting,
        /// "right" alone was two of them (a player's picture, 2026-12-24).
        public int Deg;
        /// The big sign on the main road before an intersection: its side roads (each with its Turn, and Loop when it comes
        /// back behind the reader), the best shortcut among them (index, -1 none), and how far ahead they are.
        public SignModel[] Roads;
        public int Best = -1, AheadM;
        /// A corner sign: a yellow diamond with the corner's shape, the speed on a plate under it.
        public Core.Corner Corner;

        public static SignModel JunctionFrom(double backM, double turnDeg)
        {
            int turn = turnDeg > 15.0 ? 1 : turnDeg < -15.0 ? -1 : 0;
            return new SignModel { Junction = true, Route = "1", End = RouteEnd.Rejoins, Length = backM / 1000.0, Turn = turn, Deg = Mathf.Clamp((int)Math.Round(turnDeg / 15.0) * 15, -150, 150) };
        }

        public static SignModel From(Walk w, string route, string endsAt)
        {
            return new SignModel
            {
                Route = route, End = w.End, Length = w.Length / 1000.0, NextJunction = w.NextJunction / 1000.0,
                Saving = w.Saving / 1000.0, EndsAt = endsAt, Fuel = w.Fuel, Shops = w.Shops, Workshops = w.Workshops, Houses = w.Houses, Water = w.Water
            };
        }
    }

    /// The looks offered (asked for 2026-12-20: symbols, a bit realistic). Each is a plate colour, its symbols' colour, the
    /// route shield's colours.
    public enum SignLook { White, Green, Blue }

    /// A sign plate's picture: drawn once per plate by an orthographic camera that sees only it (shapes as vertex-coloured
    /// meshes in the font's own shader, numbers in the game's built-in font), into a render texture, copied into an
    /// ordinary texture for a lit material. The plate is a fingerpost: an arrow whose tip points into the side road;
    /// TipRight says which end of the picture the tip is (each face of the plate has its own picture, never mirrored).
    public static class SignArt
    {
        /// The picture's size: the plate's body only (the arrow's tip is a part of its own, SignPost), so one picture
        /// serves both faces; 648 x 288 (a 1024 wide one cost more to draw for no difference a driver can see).
        public const int Wpx = 648, Hpx = 288;
        /// The plate's outline in picture units (height 1, centred): its length and its tip's length (as SignPost's mesh).
        public const float Aspect = Wpx / (float)Hpx, Tip = 0.42f;   // Tip: the arrow tip's length (plate heights)
        /// The big sign's picture (SignPost.BigL by BigH).
        public const int BigWpx = 960, BigHpx = 600;
        /// The corner sign's (SignPost.CornerW by CornerH): the diamond fills its width, the speed plate stands under it.
        public const int CornerWpx = 320, CornerHpx = 448;
        public const float CornerHalf = CornerWpx / (float)CornerHpx / 2f, CornerY = 0.5f - CornerHalf, SpeedW = 0.19f, SpeedTop = -0.24f, SpeedBottom = -0.49f;
        const int Layer = 31;
        static Font _font;
        static Material _shapeMat;

        struct Colors { public Color Plate, Border, Ink, ShieldBg, ShieldInk, Good, Bad; }
        static Colors Palette(SignLook look)
        {
            switch (look)
            {
                case SignLook.White: return new Colors { Plate = new Color(0.76f, 0.73f, 0.65f), Border = new Color(0.10f, 0.09f, 0.08f), Ink = new Color(0.09f, 0.08f, 0.07f),
                    ShieldBg = new Color(0.82f, 0.64f, 0.16f), ShieldInk = new Color(0.08f, 0.08f, 0.08f), Good = new Color(0.10f, 0.55f, 0.20f), Bad = new Color(0.80f, 0.12f, 0.10f) };
                case SignLook.Blue: return new Colors { Plate = new Color(0.10f, 0.23f, 0.42f), Border = new Color(0.80f, 0.78f, 0.71f), Ink = new Color(0.86f, 0.84f, 0.77f),
                    ShieldBg = new Color(0.97f, 0.97f, 0.97f), ShieldInk = new Color(0.05f, 0.25f, 0.62f), Good = new Color(0.45f, 0.95f, 0.45f), Bad = new Color(1.0f, 0.55f, 0.45f) };
                default: return new Colors { Plate = new Color(0.07f, 0.26f, 0.16f), Border = new Color(0.80f, 0.78f, 0.71f), Ink = new Color(0.86f, 0.84f, 0.77f),
                    ShieldBg = new Color(0.82f, 0.64f, 0.16f), ShieldInk = new Color(0.08f, 0.08f, 0.08f), Good = new Color(0.55f, 1.0f, 0.55f), Bad = new Color(1.0f, 0.55f, 0.45f) };
            }
        }

        /// The plate's border colour in this look (its arrow tip's).
        public static Color BorderOf(SignLook look) => Palette(look).Border;
        /// The plate colour in this look (its arrow tip's inside).
        public static Color PlateOf(SignLook look) => Palette(look).Plate;
        /// The border's width (plate heights).
        public const float BorderW = 0.035f;

        static string Km(double km) => km >= 10 ? km.ToString("0", CultureInfo.InvariantCulture) : km.ToString("0.0", CultureInfo.InvariantCulture);

        /// The picture, kept on the GPU (a render texture with mipmaps): no read-back, so no stall on the frame.
        /// Everything a plate needs drawn once in the menu (the font's big glyphs, the shaders' variants), so a sign's first
        /// picture in a world doesn't stall that frame (the first cost 87 ms, 2026-12-20).
        public static void Warm()
        {
            // every character a plate can say, in the font's texture now: a new one in a world rebuilt the whole font
            // texture inside a picture step (43 ms, 2026-12-20)
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var chars = new System.Text.StringBuilder("—−·+-=.,:/ ");
            for (char ch = '0'; ch <= '9'; ch++) chars.Append(ch);
            for (char ch = 'A'; ch <= 'Z'; ch++) chars.Append(ch);
            for (char ch = 'a'; ch <= 'z'; ch++) chars.Append(ch);
            _font.RequestCharactersInTexture(chars.ToString(), 128, FontStyle.Bold);
            // plates of each kind once (loop badge, water, dead end, no return, ends at a road, the same as Route 1)
            var kinds = new[]
            {
                new SignModel { Route = "1234567890", End = Core.RouteEnd.Rejoins, Length = 12.3, NextJunction = 4.5, Saving = 6.7, Fuel = 1, Shops = 1, Workshops = 1, Houses = 1 },
                new SignModel { Route = "6", End = Core.RouteEnd.Rejoins, Length = 2.1, NextJunction = double.NaN, Saving = -7.8, Water = 1, Loop = true },
                new SignModel { Route = "27", End = Core.RouteEnd.NoReturn, Length = 41, NextJunction = 1.3, Saving = double.NaN },
                new SignModel { Route = "3", End = Core.RouteEnd.EndsAtRoad, EndsAt = "2", Length = 11.5, NextJunction = 2.9, Saving = double.NaN, Fuel = 3, Workshops = 1 },
                new SignModel { Route = "9", End = Core.RouteEnd.DeadEnd, Length = 0.8, NextJunction = double.NaN, Saving = double.NaN },
                new SignModel { Route = "4", End = Core.RouteEnd.Rejoins, Length = 5.0, NextJunction = double.NaN, Saving = 0.0 },
                new SignModel { AheadM = 250, Best = 0, Roads = new[] {
                    new SignModel { Route = "12", End = Core.RouteEnd.Rejoins, Length = 12.3, Saving = 6.7, Turn = 1, Fuel = 1, Shops = 1, Workshops = 1, Houses = 1, Water = 1 },
                    new SignModel { Route = "27", End = Core.RouteEnd.NoReturn, Length = 41, Turn = -1 } } },
                SignModel.JunctionFrom(2600, -90), SignModel.JunctionFrom(2600, 0), SignModel.JunctionFrom(2600, 90),
            };
            foreach (Core.CornerKind ck in Enum.GetValues(typeof(Core.CornerKind))) Release(Render(new SignModel { Corner = new Core.Corner { Kind = ck, Side = 1, Kmh = 50 } }, SignLook.White));
            foreach (var k in kinds) foreach (SignLook look in Enum.GetValues(typeof(SignLook))) Release(Render(k, look));
            var m = kinds[0];
            var mj = kinds[kinds.Length - 1];
            foreach (SignLook look in Enum.GetValues(typeof(SignLook)))
            {
                var rt = Render(m, look);
                var rtj = Render(mj, look);
                var post = SignPost.Build(new Vector3(0, -30000, 0), Vector3.forward, rt, rt, look);
                var board = SignPost.BuildBoard(new Vector3(4, -30000, 0), Vector3.back, rtj);
                var big = SignPost.BuildBig(new Vector3(0, -30000, 3), Vector3.back, Render(kinds[6], look));
                var cam = new GameObject("RoadSignsWarm").AddComponent<Camera>();
                var small = new RenderTexture(64, 64, 16);
                try
                {
                    cam.enabled = false; cam.targetTexture = small;
                    cam.transform.position = new Vector3(2, -30000 + 2.3f, -7);
                    cam.transform.LookAt(new Vector3(2, -30000 + 2.3f, 0));
                    cam.Render();
                }
                finally
                {
                    cam.targetTexture = null;
                    UnityEngine.Object.DestroyImmediate(cam.gameObject);
                    UnityEngine.Object.DestroyImmediate(post);
                    UnityEngine.Object.DestroyImmediate(board);
                    UnityEngine.Object.DestroyImmediate(big);
                    small.Release(); UnityEngine.Object.Destroy(small);
                }
            }
        }

        // ------------------------------------------------------------------ the pictures, cached by what they say

        sealed class Cached { public RenderTexture Rt; public int Users; public long Used; }
        static readonly Dictionary<string, Cached> Cache = new Dictionary<string, Cached>();
        static readonly Dictionary<RenderTexture, string> KeyOf = new Dictionary<RenderTexture, string>();
        static long _clock;
        /// Pictures kept when no sign shows them (a sign seen again, or the same plate elsewhere, isn't drawn again).
        public static int Keep = 48;
        public static long Drawn, Reused;

        static string Key(SignModel m, SignLook look) => m.Corner != null ? "corner|" + m.Corner.Kind + "|" + m.Corner.Side + "|" + m.Corner.Kmh : m.Roads != null
            ? "big|" + m.AheadM + "|" + m.Best + "|" + string.Join("/", Array.ConvertAll(m.Roads, r => Key(r, look)))
            : string.Join("|", look, m.Junction, m.Turn, m.Deg, m.Route, m.End,
            m.Length.ToString("F1"), m.NextJunction.ToString("F1"), m.Saving.ToString("F1"), m.EndsAt, m.Fuel, m.Shops, m.Workshops, m.Houses, m.Water, m.Loop);

        /// The picture for this plate face, drawn now or the one already drawn for the same content. Give it back with
        /// Release when its sign goes.
        public static RenderTexture Render(SignModel m, SignLook look)
        {
            string key = Key(m, look);
            if (Cache.TryGetValue(key, out var c) && c.Rt != null && c.Rt.IsCreated()) { c.Users++; c.Used = ++_clock; Reused++; return c.Rt; }
            var rt = DrawPicture(m, look);
            Cache[key] = new Cached { Rt = rt, Users = 1, Used = ++_clock };
            KeyOf[rt] = key;
            Drawn++;
            Trim();
            return rt;
        }

        /// A sign no longer shows this picture.
        public static void Release(RenderTexture rt)
        {
            if (rt == null) return;
            if (KeyOf.TryGetValue(rt, out var key) && Cache.TryGetValue(key, out var c)) { c.Users = Math.Max(0, c.Users - 1); Trim(); return; }
            rt.Release(); UnityEngine.Object.Destroy(rt);
        }

        /// Over Keep pictures nobody shows: the longest unused go.
        static void Trim()
        {
            int idle = 0;
            foreach (var c in Cache.Values) if (c.Users == 0) idle++;
            while (idle > Keep)
            {
                string oldest = null; long t = long.MaxValue;
                foreach (var kv in Cache) if (kv.Value.Users == 0 && kv.Value.Used < t) { t = kv.Value.Used; oldest = kv.Key; }
                if (oldest == null) break;
                var rt = Cache[oldest].Rt;
                Cache.Remove(oldest);
                if (rt != null) { KeyOf.Remove(rt); SignPost.Forget(rt); rt.Release(); UnityEngine.Object.Destroy(rt); }
                idle--;
            }
        }

        // ------------------------------------------------------------------ the drawing rig (kept: making and destroying
        // a camera and ~20 objects for each picture cost ~1-1.5 ms, 2026-12-20)

        static GameObject _rig;
        static Camera _cam;
        static Mesh _shapes;
        static readonly List<TextMesh> _texts = new List<TextMesh>();

        static void Rig()
        {
            if (_rig != null) return;
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_shapeMat == null) _shapeMat = new Material(_font.material) { mainTexture = Texture2D.whiteTexture };
            _rig = new GameObject("RoadSignArt") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_rig);
            _rig.transform.position = new Vector3(0f, -21000f, 0f);
            _cam = new GameObject("Camera").AddComponent<Camera>();
            _cam.transform.SetParent(_rig.transform, false);
            _cam.enabled = false; _cam.orthographic = true; _cam.orthographicSize = 0.5f; _cam.aspect = Aspect;
            _cam.nearClipPlane = 0.01f; _cam.farClipPlane = 10f;
            _cam.clearFlags = CameraClearFlags.SolidColor; _cam.cullingMask = 1 << Layer;
            var sh = new GameObject("shapes") { layer = Layer };
            sh.transform.SetParent(_rig.transform, false);
            _shapes = new Mesh { name = "RoadSignShapes" };
            _shapes.MarkDynamic();
            sh.AddComponent<MeshFilter>().sharedMesh = _shapes;
            sh.AddComponent<MeshRenderer>().sharedMaterial = _shapeMat;
            Weather.Install(_rig.transform, Layer, _font.material);
        }

        static TextMesh Text(int i)
        {
            while (_texts.Count <= i)
            {
                var go = new GameObject("t") { layer = Layer };
                go.transform.SetParent(_rig.transform, false);
                var tm = go.AddComponent<TextMesh>();
                tm.font = _font; tm.fontSize = 128; tm.fontStyle = FontStyle.Bold;
                go.GetComponent<MeshRenderer>().sharedMaterial = _font.material;
                _texts.Add(tm);
            }
            return _texts[i];
        }

        /// The picture, drawn on the GPU into a render texture with mipmaps: no read-back, so no stall on the frame.
        static RenderTexture DrawPicture(SignModel m, SignLook look)
        {
            Rig();
            // what shows the way along or back to Route 1 is green, as the main road's signs are; a side road's own is white
            var col = Palette(m.Junction || m.Roads != null ? SignLook.Green : look);
            int pw = m.Corner != null ? CornerWpx : m.Roads != null ? BigWpx : Wpx, ph = m.Corner != null ? CornerHpx : m.Roads != null ? BigHpx : Hpx;
            _cam.aspect = pw / (float)ph;
            Weather.Lay(_cam.aspect, Core.Wear.Seed(Key(m, look)));
            var rt = new RenderTexture(pw, ph, 16, RenderTextureFormat.ARGB32) { name = "RoadSign", useMipMap = true, autoGenerateMips = true, antiAliasing = 2,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 8, filterMode = FilterMode.Trilinear };
            rt.Create();
            var d = new Draw { Hole = col.Plate };
            if (m.Roads != null) { Big(d, m, col, rt); return rt; }
            if (m.Corner != null) { CornerFace(d, m.Corner, rt); return rt; }
            float hx = Aspect / 2f;
            // the plate's body: a border colour frame, the plate colour inset (its arrow tip, the plate colour inside a
            // border, is SignPost's); the content reads left to right on both faces, as a real fingerpost's
            d.Rect(-hx, -0.5f, hx, 0.5f, col.Border);
            d.Rect(-hx + BorderW, -0.5f + BorderW, hx - BorderW, 0.5f - BorderW, col.Plate);
            float x0 = -hx + 0.13f;
            var texts = new List<(string s, float x, float y, float h, Color c, TextAnchor a)>();

            if (m.Junction)
            {
                // intersection board: green [1] shield, a turn arrow matching the outgoing branch, and the km to Route 1
                float jy = 0.18f;
                float jw = Shield(d, x0, jy, "1", col, texts, 1.25f);
                float jx = x0 + jw + 0.14f;
                d.WayArrow(jx + 0.16f, jy, 0.32f, col.Ink, m.Deg);
                jx += 0.44f;
                texts.Add((Km(m.Length) + " km", jx, jy, 0.26f, col.Ink, TextAnchor.MiddleLeft));
                texts.Add(("ROUTE 1", x0 + 0.06f, -0.20f, 0.20f, col.Ink, TextAnchor.MiddleLeft));
                // optionally the side route number: drawn small on the right, beside a junction pictogram
                if (!string.IsNullOrEmpty(m.Route) && m.Route != "1")
                    Shield(d, hx - 0.45f, -0.20f, m.Route, col, texts, 0.72f);
                d.Fill(_shapes);
                Emit(texts);
                _cam.backgroundColor = col.Border;
                _cam.targetTexture = rt;
                _cam.Render();
                _cam.targetTexture = null;
                return rt;
            }

            // row 1: the route's shield; the way back to the main road and how far
            float y1 = 0.25f;
            float sw = Shield(d, x0, y1, m.Route, col, texts);
            float x = x0 + sw + 0.12f;
            if (m.End == RouteEnd.Rejoins)
            {
                d.Rejoin(x + 0.11f, y1, 0.2f, col.Ink);
                float sw1 = Shield(d, x + 0.26f, y1, "1", col, texts, 0.7f);
                texts.Add((Km(m.Length), x + 0.26f + sw1 + 0.06f, y1, 0.2f, col.Ink, TextAnchor.MiddleLeft));
            }
            else if (m.End == RouteEnd.EndsAtRoad)
            {
                d.Tee(x + 0.11f, y1, 0.2f, col.Ink);
                float sw1 = Shield(d, x + 0.26f, y1, m.EndsAt ?? "?", col, texts, 0.7f);
                texts.Add((Km(m.Length), x + 0.26f + sw1 + 0.06f, y1, 0.2f, col.Ink, TextAnchor.MiddleLeft));
            }
            else
            {
                d.NoThrough(x + 0.11f, y1, 0.22f, col);
                texts.Add((Km(m.Length) + (m.End == RouteEnd.NoReturn ? "+" : ""), x + 0.3f, y1, 0.2f, col.Ink, TextAnchor.MiddleLeft));
            }

            // row 2: what it saves (or costs) against the main road
            float y2 = -0.02f;
            // a badge's own letters: cleaner than the plate's faded paint, or it couldn't be read on it
            var badge = col.Plate.grayscale > 0.5f ? new Color(0.95f, 0.93f, 0.86f) : col.Plate;
            if (m.End == RouteEnd.Rejoins && m.Loop)
            {
                // a loop: back onto the main road behind you
                var lc = new Color(0.80f, 0.52f, 0.13f);
                d.RoundRect(x0, y2 - 0.11f, x0 + 1.05f, y2 + 0.11f, 0.03f, lc);
                d.UTurn(x0 + 0.13f, y2, 0.17f, col.ShieldInk);
                texts.Add(("LOOP", x0 + 0.6f, y2, 0.17f, col.ShieldInk, TextAnchor.MiddleCenter));
            }
            else if (m.End == RouteEnd.Rejoins && !double.IsNaN(m.Saving))
            {
                bool same = Math.Abs(m.Saving) < 0.05, good = m.Saving > 0;
                // saved: "-2.1 km" (shorter than the main road); lost: "+3.0 km"
                string s = same ? "= R1" : (good ? "-" : "+") + Km(Math.Abs(m.Saving)) + " km";
                var c = same ? col.Ink : good ? col.Good : col.Bad;
                d.RoundRect(x0, y2 - 0.11f, x0 + 1.05f, y2 + 0.11f, 0.03f, c);
                texts.Add((s, x0 + 0.525f, y2, 0.17f, badge, TextAnchor.MiddleCenter));
            }

            // row 3: places along it; its next junction
            float y3 = -0.28f, px = x0 + 0.08f, ic = 0.17f;
            void Place(int n, Action<float, float, float, Color> icon)
            {
                if (n <= 0) return;
                icon(px, y3, ic, col.Ink);
                texts.Add((n.ToString(CultureInfo.InvariantCulture), px + ic * 0.62f, y3 - 0.01f, 0.15f, col.Ink, TextAnchor.MiddleLeft));
                px += ic + 0.17f;
            }
            Place(m.Fuel, d.Pump); Place(m.Shops, d.Bag); Place(m.Workshops, d.Wrench); Place(m.Houses, d.House); Place(m.Water, d.Drop);
            if (m.Fuel + m.Shops + m.Workshops + m.Houses + m.Water == 0) texts.Add(("—", px, y3, 0.15f, col.Ink, TextAnchor.MiddleLeft));
            if (!double.IsNaN(m.NextJunction))
            {
                float jx = hx - 0.6f;
                d.Junction(jx, y3, 0.18f, col.Ink);
                texts.Add((Km(m.NextJunction), jx + 0.13f, y3, 0.15f, col.Ink, TextAnchor.MiddleLeft));
            }

            d.Fill(_shapes);
            Emit(texts);
            _cam.backgroundColor = col.Border;
            _cam.targetTexture = rt;
            _cam.Render();
            _cam.targetTexture = null;
            return rt;
        }

        /// The big sign: straight on along Route 1 and how far ahead the intersection is, then each side road there: its
        /// turn, number, where it goes and how far, whether it's a shortcut, a detour or a loop, and its places. The
        /// shortcut that saves the most is on yellow.
        static void Big(Draw d, SignModel m, Colors col, RenderTexture rt)
        {
            float hx = BigWpx / (float)BigHpx / 2f, x0 = -hx + 0.09f;
            const float bw = 0.016f;
            var texts = new List<(string s, float x, float y, float h, Color c, TextAnchor a)>();
            d.Rect(-hx, -0.5f, hx, 0.5f, col.Border);
            d.Rect(-hx + bw, -0.5f + bw, hx - bw, 0.5f - bw, col.Plate);
            float y0 = 0.35f;
            d.TurnArrow(x0 + 0.09f, y0, 0.2f, col.Ink, 0);
            float w0 = Shield(d, x0 + 0.25f, y0, "1", col, texts, 0.75f);
            texts.Add(("ROUTE 1", x0 + 0.25f + w0 + 0.05f, y0, 0.1f, col.Ink, TextAnchor.MiddleLeft));
            if (m.AheadM > 0) texts.Add((m.AheadM + " m", hx - 0.09f, y0, 0.075f, col.Ink, TextAnchor.MiddleRight));
            const float top = 0.21f, bottom = -0.47f;
            d.Rect(-hx + bw, top - 0.006f, hx - bw, top + 0.006f, col.Border);
            float row = (top - bottom) / m.Roads.Length, k = Mathf.Min(1f, row / 0.62f);
            var yellow = new Color(0.82f, 0.64f, 0.16f); var dark = new Color(0.08f, 0.08f, 0.08f);
            for (int i = 0; i < m.Roads.Length; i++)
            {
                var r = m.Roads[i];
                float cy = top - row * (i + 0.5f);
                if (i > 0) d.Rect(-hx + 0.08f, cy + row / 2f - 0.003f, hx - 0.08f, cy + row / 2f + 0.003f, col.Border);
                bool places = r.Fuel + r.Shops + r.Workshops + r.Houses + r.Water > 0;
                float y1 = cy + (places ? 0.2f : 0.13f) * k, y2 = cy + (places ? 0f : -0.13f) * k, y3 = cy - 0.2f * k;
                d.TurnArrow(x0 + 0.13f, (y1 + y2) / 2f, 0.24f * k, col.Ink, r.Turn);
                float px = x0 + 0.3f, x = px, right = hx - 0.09f;
                x += Shield(d, x, y1, r.Route, col, texts, 0.75f * k) + 0.07f * k;
                if (r.End == RouteEnd.Rejoins) { d.Rejoin(x + 0.08f * k, y1, 0.15f * k, col.Ink); x += 0.19f * k; x += Shield(d, x, y1, "1", col, texts, 0.55f * k) + 0.05f * k; }
                else if (r.End == RouteEnd.EndsAtRoad) { d.Tee(x + 0.08f * k, y1, 0.15f * k, col.Ink); x += 0.19f * k; x += Shield(d, x, y1, r.EndsAt ?? "?", col, texts, 0.55f * k) + 0.05f * k; }
                else { d.NoThrough(x + 0.08f * k, y1, 0.16f * k, col); x += 0.21f * k; }
                texts.Add((Km(r.Length) + (r.End == RouteEnd.NoReturn ? "+" : "") + " km", x, y1, Fit(6, 0.13f * k, right - x), col.Ink, TextAnchor.MiddleLeft));

                bool shortcut = r.End == RouteEnd.Rejoins && !r.Loop && r.Saving >= 0.05;
                string s = r.End == RouteEnd.Rejoins
                    ? r.Loop ? "LOOP" : shortcut ? "SHORTCUT -" + Km(r.Saving) + " km" : double.IsNaN(r.Saving) || r.Saving > -0.05 ? "SAME AS ROUTE 1" : "DETOUR +" + Km(-r.Saving) + " km"
                    : r.End == RouteEnd.EndsAtRoad ? "ENDS AT ROAD " + (r.EndsAt ?? "?") : r.End == RouteEnd.DeadEnd ? "DEAD END" : "NO WAY BACK";
                if (i == m.Best)
                {
                    d.RoundRect(px, y2 - 0.09f * k, right, y2 + 0.09f * k, 0.025f * k, yellow);
                    texts.Add((s, (px + right) / 2f, y2, Fit(s.Length, 0.115f * k, right - px - 0.06f), dark, TextAnchor.MiddleCenter));
                }
                else texts.Add((s, px, y2, Fit(s.Length, 0.105f * k, right - px), col.Ink, TextAnchor.MiddleLeft));

                float ix = px + 0.07f * k, ic = 0.13f * k;
                void Place(int n, Action<float, float, float, Color> icon)
                {
                    if (n <= 0) return;
                    icon(ix, y3, ic, col.Ink);
                    texts.Add((n.ToString(CultureInfo.InvariantCulture), ix + ic * 0.65f, y3, 0.1f * k, col.Ink, TextAnchor.MiddleLeft));
                    ix += ic + 0.11f * k;
                }
                Place(r.Fuel, d.Pump); Place(r.Shops, d.Bag); Place(r.Workshops, d.Wrench); Place(r.Houses, d.House); Place(r.Water, d.Drop);
            }
            d.Fill(_shapes);
            Emit(texts);
            _cam.backgroundColor = col.Border;
            _cam.targetTexture = rt;
            _cam.Render();
            _cam.targetTexture = null;
        }

        /// The corner sign: the yellow diamond with a black edge line and the corner's arrow, the speed on its own plate.
        static void CornerFace(Draw d, Core.Corner c, RenderTexture rt)
        {
            var yellow = new Color(0.80f, 0.60f, 0.13f); var ink = new Color(0.08f, 0.075f, 0.07f);
            float r = CornerHalf, y = CornerY;
            d.Rect(-r, -0.5f, r, 0.5f, yellow);
            void Diamond(float k, Color col) => d.Poly(col, new Vector2(0, y - k), new Vector2(k, y), new Vector2(0, y + k), new Vector2(-k, y));
            Diamond(r * 0.95f, ink); Diamond(r * 0.89f, yellow);
            // the arrow as the driver goes: up from the foot, its shape drawn for a right-hander, mirrored for a left one
            Vector2[] way;
            Vector2[] Arc(float cx, float cy, float rad, float from, float to, int n)
            {
                var a = new Vector2[n + 1];
                for (int i = 0; i <= n; i++) { float t = Mathf.Deg2Rad * Mathf.Lerp(from, to, i / (float)n); a[i] = new Vector2(cx + Mathf.Cos(t) * rad, cy + Mathf.Sin(t) * rad); }
                return a;
            }
            var l = new List<Vector2>();
            switch (c.Kind)
            {
                case Core.CornerKind.Sharp: l.Add(new Vector2(-0.35f, -0.52f)); l.Add(new Vector2(-0.35f, 0.02f)); l.AddRange(Arc(-0.23f, 0.02f, 0.12f, 180, 90, 5)); l.Add(new Vector2(0.2f, 0.14f)); break;
                case Core.CornerKind.Hairpin: l.Add(new Vector2(-0.24f, -0.52f)); l.AddRange(Arc(0f, 0.18f, 0.24f, 180, 0, 12)); l.Add(new Vector2(0.24f, -0.04f)); break;
                case Core.CornerKind.Reverse: l.Add(new Vector2(-0.2f, -0.55f)); l.AddRange(Arc(0f, -0.28f, 0.2f, 180, 90, 5)); l.AddRange(Arc(0f, 0.12f, 0.2f, 270, 360, 5)); l.Add(new Vector2(0.2f, 0.24f)); break;
                case Core.CornerKind.Winding:
                    for (int i = 0; i <= 24; i++) { float t = i / 24f; l.Add(new Vector2(-Mathf.Cos(t * Mathf.PI * 3f) * 0.17f, Mathf.Lerp(-0.55f, 0.3f, t))); }
                    break;
                default: l.Add(new Vector2(-0.2f, -0.52f)); l.Add(new Vector2(-0.2f, -0.2f)); l.AddRange(Arc(0.3f, -0.2f, 0.5f, 180, 128, 7)); break;
            }
            way = l.ToArray();
            float s = c.Side < 0 ? -1 : 1, w = 0.15f * r;
            for (int i = 0; i < way.Length; i++) way[i] = new Vector2(way[i].x * s * r, y + way[i].y * r);
            for (int i = 1; i < way.Length; i++) { d.Line(way[i - 1], way[i], w, ink); if (i + 1 < way.Length) d.Disc(way[i].x, way[i].y, w / 2, ink, 10); }
            var tip = way[way.Length - 1]; var dir = (tip - way[way.Length - 2]).normalized; var side = new Vector2(-dir.y, dir.x);
            d.Poly(ink, tip - side * w * 1.35f, tip + dir * w * 2f, tip + side * w * 1.35f);
            d.Rect(-SpeedW, SpeedBottom, SpeedW, SpeedTop, ink);
            const float e = 0.012f;
            d.Rect(-SpeedW + e, SpeedBottom + e, SpeedW - e, SpeedTop - e, yellow);
            d.Fill(_shapes);
            Emit(new List<(string s, float x, float y, float h, Color c, TextAnchor a)> { (c.Kmh.ToString(CultureInfo.InvariantCulture), 0, (SpeedTop + SpeedBottom) / 2, 0.15f, ink, TextAnchor.MiddleCenter) });
            _cam.backgroundColor = yellow; _cam.targetTexture = rt; _cam.Render(); _cam.targetTexture = null;
        }

        /// A text height of at most h whose `chars` characters fit in `width` (the bold font is about 0.8 of its height wide).
        static float Fit(int chars, float h, float width) => Mathf.Min(h, width / (chars * 0.8f));

        static void Emit(List<(string s, float x, float y, float h, Color c, TextAnchor a)> texts)
        {
            int n = 0;
            foreach (var t in texts)
            {
                var tm = Text(n++);
                tm.gameObject.SetActive(true);
                tm.transform.localPosition = new Vector3(t.x, t.y, 0.95f);
                tm.text = t.s; tm.color = t.c; tm.anchor = t.a;
                tm.characterSize = t.h * 10f / 128f / 0.75f;      // h: the capitals' height
            }
            for (int i = n; i < _texts.Count; i++) _texts[i].gameObject.SetActive(false);
        }

        /// The main road's colours (asked for 2026-12-20: "main road can be green, and then the side roads can be white
        /// signs", as primary routes and local roads are signed in real life): its shield green with a yellow number;
        /// a side road's white with a black border and number.
        static readonly Color MainBg = new Color(0.07f, 0.26f, 0.16f), MainInk = new Color(0.82f, 0.64f, 0.16f),
            SideBg = new Color(0.80f, 0.77f, 0.69f), SideInk = new Color(0.09f, 0.08f, 0.07f);

        /// A route shield (rounded box, the number in it) whose left edge is x: its width.
        static float Shield(Draw d, float x, float y, string route, Colors col, List<(string, float, float, float, Color, TextAnchor)> texts, float scale = 1f)
        {
            bool main = route == "1";
            Color bg = main ? MainBg : SideBg, ink = main ? MainInk : SideInk;
            float h = 0.25f * scale, w = Mathf.Max(h * 1.1f, (0.08f + 0.135f * route.Length) * scale), edge = 0.014f * Mathf.Min(1f, scale * 1.2f);
            d.RoundRect(x, y - h / 2, x + w, y + h / 2, 0.03f * scale, main ? MainInk : SideInk);
            d.RoundRect(x + edge, y - h / 2 + edge, x + w - edge, y + h / 2 - edge, 0.025f * scale, bg);
            texts.Add((route, x + w / 2, y, 0.19f * scale, ink, TextAnchor.MiddleCenter));
            return w;
        }

        /// Shapes in picture units, drawn in order (later on top).
        sealed class Draw
        {
            readonly List<Vector3> _v = new List<Vector3>();
            readonly List<Color> _c = new List<Color>();
            readonly List<int> _t = new List<int>();
            public float X(float x, TextAnchor a) => x;
            public TextAnchor Anchor(TextAnchor a) => a;

            void Tri(Vector2 a, Vector2 b, Vector2 c, Color col)
            {
                int n = _v.Count;
                foreach (var p in new[] { a, b, c }) { _v.Add(new Vector3(p.x, p.y, 1f)); _c.Add(col); }
                _t.Add(n); _t.Add(n + 1); _t.Add(n + 2);
            }
            public void Poly(Color col, params Vector2[] p) { for (int i = 1; i + 1 < p.Length; i++) Tri(p[0], p[i], p[i + 1], col); }
            public void Rect(float x0, float y0, float x1, float y1, Color c) => Poly(c, new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1));
            public void Disc(float cx, float cy, float r, Color c, int n = 20)
            {
                var p = new Vector2[n];
                for (int i = 0; i < n; i++) { float a = i * Mathf.PI * 2f / n; p[i] = new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r); }
                Poly(c, p);
            }
            public void RoundRect(float x0, float y0, float x1, float y1, float r, Color c)
            {
                Rect(x0 + r, y0, x1 - r, y1, c); Rect(x0, y0 + r, x1, y1 - r, c);
                Disc(x0 + r, y0 + r, r, c, 8); Disc(x1 - r, y0 + r, r, c, 8); Disc(x0 + r, y1 - r, r, c, 8); Disc(x1 - r, y1 - r, r, c, 8);
            }
            public void Line(Vector2 a, Vector2 b, float w, Color c)
            {
                var d = (b - a).normalized; var n = new Vector2(-d.y, d.x) * (w / 2);
                Poly(c, a - n, b - n, b + n, a + n);
            }
            /// The plate's outline: a box ending in a point at +x.
            public void Arrow(float hx, float hy, float tip, Color c) =>
                Poly(c, new Vector2(-hx, -hy), new Vector2(hx - tip, -hy), new Vector2(hx, 0f), new Vector2(hx - tip, hy), new Vector2(-hx, hy));

            // ---- pictograms, each in a box of size s around (x, y)
            public void Pump(float x, float y, float s, Color c)
            {
                Rect(x - s * 0.35f, y - s * 0.5f, x + s * 0.15f, y + s * 0.45f, c);            // the body
                Rect(x - s * 0.25f, y + s * 0.1f, x + s * 0.05f, y + s * 0.35f, Hole);          // its window
                Rect(x - s * 0.45f, y - s * 0.55f, x + s * 0.25f, y - s * 0.45f, c);            // its foot
                Line(new Vector2(x + s * 0.15f, y + s * 0.3f), new Vector2(x + s * 0.4f, y + s * 0.15f), s * 0.08f, c);   // the hose
                Line(new Vector2(x + s * 0.4f, y + s * 0.15f), new Vector2(x + s * 0.4f, y - s * 0.3f), s * 0.08f, c);
            }
            public void Bag(float x, float y, float s, Color c)
            {
                Poly(c, new Vector2(x - s * 0.4f, y - s * 0.5f), new Vector2(x + s * 0.4f, y - s * 0.5f), new Vector2(x + s * 0.33f, y + s * 0.2f), new Vector2(x - s * 0.33f, y + s * 0.2f));
                Line(new Vector2(x - s * 0.18f, y + s * 0.2f), new Vector2(x - s * 0.12f, y + s * 0.48f), s * 0.07f, c);
                Line(new Vector2(x - s * 0.12f, y + s * 0.48f), new Vector2(x + s * 0.12f, y + s * 0.48f), s * 0.07f, c);
                Line(new Vector2(x + s * 0.12f, y + s * 0.48f), new Vector2(x + s * 0.18f, y + s * 0.2f), s * 0.07f, c);
            }
            public void Wrench(float x, float y, float s, Color c)
            {
                Line(new Vector2(x - s * 0.4f, y - s * 0.4f), new Vector2(x + s * 0.15f, y + s * 0.15f), s * 0.16f, c);
                Disc(x + s * 0.22f, y + s * 0.22f, s * 0.24f, c, 16);
                Disc(x + s * 0.3f, y + s * 0.3f, s * 0.11f, Hole, 12);
                Line(new Vector2(x + s * 0.3f, y + s * 0.3f), new Vector2(x + s * 0.55f, y + s * 0.55f), s * 0.2f, Hole);
            }
            /// A water drop (the waterworks).
            public void Drop(float x, float y, float s, Color c)
            {
                Disc(x, y - s * 0.15f, s * 0.32f, c, 20);
                Poly(c, new Vector2(x - s * 0.29f, y - s * 0.03f), new Vector2(x + s * 0.29f, y - s * 0.03f), new Vector2(x, y + s * 0.55f));
            }
            /// A U-turn arrow (a loop: back the way you came).
            public void UTurn(float x, float y, float s, Color c)
            {
                var pts = new List<Vector2>();
                for (int i = 0; i <= 10; i++)
                {
                    float a = Mathf.PI * i / 10f;
                    pts.Add(new Vector2(x + Mathf.Cos(a) * s * 0.3f, y + s * 0.1f + Mathf.Sin(a) * s * 0.3f));
                }
                Line(new Vector2(x + s * 0.3f, y - s * 0.45f), new Vector2(x + s * 0.3f, y + s * 0.1f), s * 0.14f, c);
                for (int i = 1; i < pts.Count; i++) Line(pts[i - 1], pts[i], s * 0.14f, c);
                var e = new Vector2(x - s * 0.3f, y + s * 0.1f);
                Poly(c, new Vector2(e.x - s * 0.2f, e.y), new Vector2(e.x + s * 0.2f, e.y), new Vector2(e.x, e.y - s * 0.32f));
            }
            public void House(float x, float y, float s, Color c)
            {
                Rect(x - s * 0.38f, y - s * 0.5f, x + s * 0.38f, y + s * 0.1f, c);
                Poly(c, new Vector2(x - s * 0.52f, y + s * 0.06f), new Vector2(x + s * 0.52f, y + s * 0.06f), new Vector2(x, y + s * 0.52f));
                Rect(x - s * 0.1f, y - s * 0.5f, x + s * 0.1f, y - s * 0.15f, Hole);
            }
            /// A road with a road leaving it to the right: the next junction.
            public void Junction(float x, float y, float s, Color c)
            {
                Line(new Vector2(x - s * 0.15f, y - s * 0.55f), new Vector2(x - s * 0.15f, y + s * 0.55f), s * 0.2f, c);
                Line(new Vector2(x - s * 0.15f, y + s * 0.05f), new Vector2(x + s * 0.45f, y + s * 0.05f), s * 0.2f, c);
            }
            /// A road ending at a road across it.
            public void Tee(float x, float y, float s, Color c)
            {
                Line(new Vector2(x, y - s * 0.5f), new Vector2(x, y + s * 0.3f), s * 0.2f, c);
                Line(new Vector2(x - s * 0.5f, y + s * 0.35f), new Vector2(x + s * 0.5f, y + s * 0.35f), s * 0.2f, c);
            }
            /// A road curving back: it meets the main road again.
            public void Rejoin(float x, float y, float s, Color c)
            {
                var pts = new List<Vector2>();
                for (int i = 0; i <= 10; i++)
                {
                    float a = Mathf.PI * (1f - i / 10f);
                    pts.Add(new Vector2(x + Mathf.Cos(a) * s * 0.35f, y - s * 0.2f + Mathf.Sin(a) * s * 0.55f));
                }
                for (int i = 1; i < pts.Count; i++) Line(pts[i - 1], pts[i], s * 0.16f, c);
                var e = pts[pts.Count - 1];
                Poly(c, new Vector2(e.x - s * 0.2f, e.y), new Vector2(e.x + s * 0.2f, e.y), new Vector2(e.x, e.y - s * 0.3f));
            }
            /// A turn arrow: straight up or bending to the outgoing arm (turn sign: -1 left, 0 straight, +1 right).
            public void TurnArrow(float x, float y, float s, Color c, int turn)
            {
                if (turn == 0)
                {
                    Line(new Vector2(x, y - s * 0.5f), new Vector2(x, y + s * 0.22f), s * 0.20f, c);
                    Poly(c, new Vector2(x - s * 0.32f, y + s * 0.16f), new Vector2(x + s * 0.32f, y + s * 0.16f), new Vector2(x, y + s * 0.60f));
                    return;
                }
                float dir = turn > 0 ? 1f : -1f;
                Line(new Vector2(x, y - s * 0.5f), new Vector2(x, y + s * 0.08f), s * 0.20f, c);
                var pts = new List<Vector2>();
                for (int i = 0; i <= 8; i++)
                {
                    float a = (Mathf.PI * 0.5f) * i / 8f;
                    pts.Add(new Vector2(x + dir * Mathf.Sin(a) * s * 0.33f, y + s * 0.08f + (1f - Mathf.Cos(a)) * s * 0.24f));
                }
                for (int i = 1; i < pts.Count; i++) Line(pts[i - 1], pts[i], s * 0.20f, c);
                var e = pts[pts.Count - 1];
                Poly(c, new Vector2(e.x - dir * s * 0.05f, e.y + s * 0.31f), new Vector2(e.x - dir * s * 0.05f, e.y - s * 0.31f), new Vector2(e.x + dir * s * 0.38f, e.y));
            }
            /// The road one comes in on, from below to the middle, and an arrow out of it `deg` degrees right of straight on.
            public void WayArrow(float x, float y, float s, Color c, int deg)
            {
                float a = deg * Mathf.Deg2Rad, w = s * 0.2f;
                var mid = new Vector2(x - Mathf.Sin(a) * s * 0.18f, y - s * 0.06f);
                var dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a)); var side = new Vector2(dir.y, -dir.x);
                // (a sharp turn back: its arrow is clear of the road in)
                Line(new Vector2(mid.x, y - s * 0.55f), mid, w, c);
                var neck = mid + dir * s * 0.3f;
                Line(mid - dir * w * 0.3f, neck + dir * s * 0.02f, w, c);
                Poly(c, neck - side * s * 0.29f, neck + dir * s * 0.36f, neck + side * s * 0.29f);
            }

            /// The "no through road" sign: a white square, a road ending at a red bar.
            public void NoThrough(float x, float y, float s, Colors col)
            {
                Rect(x - s * 0.5f, y - s * 0.5f, x + s * 0.5f, y + s * 0.5f, new Color(0.97f, 0.97f, 0.97f));
                Rect(x - s * 0.44f, y - s * 0.44f, x + s * 0.44f, y + s * 0.44f, new Color(0.10f, 0.30f, 0.70f));
                Rect(x - s * 0.1f, y - s * 0.4f, x + s * 0.1f, y + s * 0.15f, new Color(0.97f, 0.97f, 0.97f));
                Rect(x - s * 0.32f, y + s * 0.15f, x + s * 0.32f, y + s * 0.32f, new Color(0.85f, 0.10f, 0.10f));
            }
            /// What a pictogram's holes show: the plate under it (set before drawing pictograms).
            public Color Hole = Color.black;

            public void Fill(Mesh mesh)
            {
                mesh.Clear();
                mesh.SetVertices(_v); mesh.SetColors(_c); mesh.SetTriangles(_t, 0);
                mesh.RecalculateBounds();
            }
        }
    }
}
