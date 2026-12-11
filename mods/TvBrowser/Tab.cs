using System;
using System.Collections.Generic;
using UnityEngine;

namespace TvBrowser
{
    /// One TV's page in the browser (a target of its own, attached in flat mode): where it is, what it looks like (the
    /// pictures tvbrowser-host paints into shared memory, as a texture), and what goes into it (keys, the wheel,
    /// addresses). Main thread only.
    internal sealed class Tab
    {
        /// The page's size in CSS pixels. Fixed, the same on every machine, so a page lays out the same everywhere and
        /// the same keys and scroll positions land on the same things.
        public const int Width = Command.ScreenWidth, Height = Command.ScreenHeight;

        public readonly TvScreen Screen;
        public string TargetId, Session;
        /// tvbrowser-host's name for the page.
        public string Key;
        public bool Ready => Session != null;
        public bool Closed;

        public Texture2D Texture;
        public int Frames;                 // pictures shown so far
        public float FrameAt = -1f;        // when the last one was shown (realtime)
        public string Url = "";            // the main frame's address ("about:blank" on the start page)
        public bool Home = true;           // the TV's own start page is showing
        public bool Loading;
        public float NavigatedAt = -100f;  // when this machine last sent the page somewhere
        public float InputAt = -100f;      // when a key or the wheel last went in
        public float ScrollX, ScrollY;     // the last read of the page's position
        public float ScrollReadAt = -100f;
        public int Hints;                  // links labelled (the F2 hints) at the last read; -1 if off
        public readonly Pointer Pointer = new Pointer();   // the page's mouse pointer (every machine moves its own alike)
        public float PointerAt = -100f;    // when the mouse last did something here
        public int Zoom = 100;             // percent (Zooms.Levels)
        public string Selection;           // the page's selected text at the last Copy (null: none asked)

        private Pictures _pictures;             // the page's picture memory
        private byte[] _page, _shown;           // the last picture, and it with the pointer on it
        private int _rate;                      // the picture rate the browser was last told
        private string _homeHtml;
        private readonly List<string> _pendingScript = new List<string>();

        public Tab(TvScreen screen) { Screen = screen; }

        /// The page is made (Browser, once it runs): the blocked addresses, the hints script.
        internal void Create()
        {
            var cdp = Browser.Connection;
            if (cdp == null || Closed || TargetId != null) return;
            TargetId = "";   // asked for: attached when it's made (Made)
            Key = Browser.NewPage(this);
        }

        /// tvbrowser-host made the page: its DevTools target.
        internal void Made(string targetId)
        {
            TargetId = targetId;
            if (Closed) { Browser.ClosePage(this); return; }
            if (Browser.Connection != null) Attach(Browser.Connection);
        }

        private void Attach(Cdp cdp)
        {
            cdp.Send("Target.attachToTarget", Json.O("targetId", TargetId, "flatten", true), null, a =>
            {
                if (Closed) { Browser.ClosePage(this); return; }
                Session = Json.Str(a.Result, "sessionId");
                if (Session == null) { Browser.Fail("the browser didn't attach to the page: " + Error(a)); return; }
                Setup();
            });
        }

        private void Setup()
        {
            Send("Page.enable");
            Send("Network.enable");
            Send("Network.setBlockedURLs", Address.BlockArgs());
            Send("Fetch.enable", Address.FetchArgs());
            if (Zoom != 100) Browser.SetZoom(this, Zoom);
            Send("Page.addScriptToEvaluateOnNewDocument", Json.O("source", HintsScript.Source));
            Send("Runtime.evaluate", Json.O("expression", HintsScript.Source));
            Screen.TabReady(this);
        }

        internal int Send(string method, Dictionary<string, object> args = null, Action<Cdp.Message> reply = null) =>
            Session == null || Browser.Connection == null ? 0 : Browser.Connection.Send(method, args, Session, reply);

        internal static string Error(Cdp.Message m) => m.Error != null ? Json.Str(m.Error, "message") ?? "error" : "no answer";

        // ------------------------------------------------------------------ events

        internal void OnEvent(Cdp.Message m)
        {
            switch (m.Method)
            {
                case "Page.frameNavigated":
                {
                    var f = Json.Obj(m.Params, "frame");
                    if (f == null || Json.Str(f, "parentId") != null) break;
                    Url = Json.Str(f, "url") ?? "";
                    if (Url != "about:blank") Home = false;
                    Hints = -1;
                    break;
                }
                case "Page.navigatedWithinDocument":
                    Url = Json.Str(m.Params, "url") ?? Url;
                    break;
                case "Page.frameStartedLoading": Loading = true; break;
                case "Page.frameStoppedLoading": Loading = false; break;
                case "Page.loadEventFired": Loading = false; break;
                case "Fetch.requestPaused":
                    // only requests to local and private hosts are held (Address.FetchArgs): none of them goes on
                    Send("Fetch.failRequest", Json.O("requestId", Json.Str(m.Params, "requestId"), "errorReason", "BlockedByClient"));
                    break;
                case "Page.javascriptDialogOpening":
                    // an alert or a confirm would stop the page on every machine: dismissed at once, the same everywhere
                    Send("Page.handleJavaScriptDialog", Json.O("accept", false));
                    break;
            }
        }

        /// tvbrowser-host made the page, with its picture memory.
        internal void Pictured(Pictures pictures, int rate)
        {
            if (Closed) { pictures.Dispose(); return; }
            _pictures?.Dispose();
            _pictures = pictures; _rate = rate;
        }

        /// The browser's newest picture onto the texture, with the pointer. The browser paints at most Plugin.Fps times a
        /// second, and only when the page changes: a still page costs nothing.
        /// Pictures the browser has painted for this page so far (shown or not; for tests).
        public int Painted => _pictures?.Count ?? 0;

        internal void Tick()
        {
            if (_pictures == null) return;
            if (Plugin.Fps.Value != _rate) { _rate = Plugin.Fps.Value; Browser.SetRate(this, _rate); }
            if (_page == null) { _page = new byte[Width * Height * 4]; _shown = new byte[_page.Length]; }
            bool fresh = _pictures.Read(_page);
            if (fresh) { Frames++; FrameAt = Time.realtimeSinceStartup; }
            // no new picture, but the pointer moved (or went): drawn again on the last one
            else if (Texture == null || !CursorChanged()) return;
            if (Texture == null) Texture = new Texture2D(Width, Height, TextureFormat.BGRA32, false) { name = "TvBrowserPage", wrapMode = TextureWrapMode.Clamp };
            Texture.LoadRawTextureData(WithCursor());
            Texture.Apply(false);
        }

        // ------------------------------------------------------------------ the pointer on the picture

        /// How long the pointer stays on the picture after the mouse last did something (it hides over a still page).
        public static readonly float PointerShowSeconds = 4f;

        // an arrow, 1 its outline and 2 its inside, drawn at Scale picture pixels a dot
        private static readonly string[] Arrow =
        {
            "1", "11", "121", "1221", "12221", "122221", "1222221", "12222221", "122222221", "1222222221", "12222211111",
            "1221221", "121 1221", "11  1221", "1    1221", "     1221", "      11",
        };
        private const int Scale = 2, ArrowW = 11 * Scale, ArrowH = 17 * Scale;
        private bool _cursorOn;
        private int _cursorX = -1, _cursorY = -1;

        private bool CursorWanted => Time.realtimeSinceStartup - PointerAt < PointerShowSeconds || Pointer.Held != 0;

        private bool CursorChanged() => CursorWanted != _cursorOn || _cursorOn && (_cursorX != Pointer.X || _cursorY != Pointer.Y);

        /// The picture with the pointer drawn into it (the browser's pictures have none), so every machine shows where
        /// the player at the keyboard points.
        private byte[] WithCursor()
        {
            _cursorOn = CursorWanted;
            if (!_cursorOn) return _page;
            _cursorX = Pointer.X; _cursorY = Pointer.Y;
            Buffer.BlockCopy(_page, 0, _shown, 0, _page.Length);
            int px = Pointer.X * Width / Command.ScreenWidth, py = Pointer.Y * Height / Command.ScreenHeight;
            for (int dy = 0; dy < ArrowH; dy++)
                for (int dx = 0; dx < ArrowW; dx++)
                {
                    int row = dy / Scale, col = dx / Scale;
                    char dot = row < Arrow.Length && col < Arrow[row].Length ? Arrow[row][col] : ' ';
                    // the rows run bottom up: the page's top is the picture's last row
                    int x = px + dx, y = Height - 1 - py - dy;
                    if (dot != '1' && dot != '2' || x < 0 || x >= Width || y < 0 || y >= Height) continue;
                    int at = (y * Width + x) * 4;
                    _shown[at] = _shown[at + 1] = _shown[at + 2] = dot == '1' ? (byte)0 : (byte)255;
                    _shown[at + 3] = 255;
                }
            return _shown;
        }

        // ------------------------------------------------------------------ going places

        public void Navigate(string url)
        {
            if (url == null) return;
            if (url.Length == 0) { ShowHome(); return; }
            Home = false; Loading = true; NavigatedAt = Time.realtimeSinceStartup; Hints = -1;
            Send("Page.navigate", Json.O("url", url, "transitionType", "typed"));
        }

        /// The TV's own start page: what it is and how to use it (no address: it never leaves this machine).
        public void ShowHome()
        {
            Home = true; Loading = false; NavigatedAt = Time.realtimeSinceStartup; Hints = -1;
            _homeHtml = _homeHtml ?? HomePage.Html(Plugin.FocusKey.Value.ToString());
            Send("Page.navigate", Json.O("url", "about:blank"), r =>
            {
                Send("Page.getFrameTree", null, t =>
                {
                    var frame = Json.Obj(Json.Obj(t.Result, "frameTree"), "frame");
                    string id = Json.Str(frame, "id");
                    if (id != null && Home) Send("Page.setDocumentContent", Json.O("frameId", id, "html", _homeHtml));
                });
            });
        }

        public void Reload() { if (Home) ShowHome(); else { Loading = true; NavigatedAt = Time.realtimeSinceStartup; Send("Page.reload"); } }

        public void ScrollTo(float x, float y)
        {
            Send("Runtime.evaluate", Json.O("expression", "window.scrollTo(" + Num(x) + "," + Num(y) + ")"));
            ScrollX = x; ScrollY = y;
        }

        /// Reads where the page is scrolled to (and whether link hints show); the answer lands in ScrollX / ScrollY.
        public void ReadScroll()
        {
            ScrollReadAt = Time.realtimeSinceStartup;
            Send("Runtime.evaluate", Json.O("expression", "[window.scrollX, window.scrollY, window.__tvh ? window.__tvh.count() : -1]", "returnByValue", true), r =>
            {
                var v = Json.Obj(r.Result, "result");
                if (v != null && v.TryGetValue("value", out var o) && o is List<object> a && a.Count == 3 && a[0] is double x && a[1] is double y && a[2] is double h)
                { ScrollX = (float)x; ScrollY = (float)y; Hints = (int)h; }
            });
        }

        /// A small picture of what the page shows now (for replays): half size, low quality, taken by the browser.
        public void Snapshot(Action<byte[]> got)
        {
            float z = Zoom / 100f;
            Send("Page.captureScreenshot", Json.O("format", "jpeg", "quality", 40, "fromSurface", true,
                "clip", Json.O("x", ScrollX, "y", ScrollY, "width", Math.Round(Width / z), "height", Math.Round(Height / z), "scale", 0.5)), r =>
            {
                string data = Json.Str(r.Result, "data");
                byte[] b = null;
                try { if (data != null) b = Convert.FromBase64String(data); } catch (FormatException) { }
                got(b);
            });
        }

        // ------------------------------------------------------------------ input

        /// One command from the keyboard (this player's, or another's at the same TV).
        public void Input(Command c)
        {
            InputAt = Time.realtimeSinceStartup;
            if (c.Kind == CmdKind.Mouse) PointerAt = InputAt;
            foreach (var (method, args) in PageInput.Events(c, Pointer, Zoom / 100f)) Send(method, args);
        }

        /// The page at a zoom: it lays out in fewer (or more) CSS pixels and is painted larger (or smaller), so the
        /// picture stays Width x Height. As Chrome's zoom; every machine at the same zoom lays the page out alike.
        public void SetZoom(int percent)
        {
            if (!Zooms.Valid(percent) || percent == Zoom) return;
            Zoom = percent;
            Browser.SetZoom(this, percent);
        }

        /// The page's selected text, for the clipboard (this machine only): `got` gets it, or "" when nothing is selected.
        public void Copy(Action<string> got)
        {
            Send("Runtime.evaluate", Json.O("expression", "(function(){var a=document.activeElement;if(a&&(a.tagName==='INPUT'||a.tagName==='TEXTAREA')&&a.selectionEnd>a.selectionStart)return a.value.substring(a.selectionStart,a.selectionEnd);return String(getSelection()||'')})()", "returnByValue", true), r =>
            {
                var v = Json.Obj(r.Result, "result");
                string text = v != null && v.TryGetValue("value", out var o) && o is string str ? str : "";
                Selection = text;
                got(text);
            });
        }

        private static string Num(float v) => float.IsNaN(v) || float.IsInfinity(v) ? "0" : v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        internal void Dispose()
        {
            Closed = true;
            Browser.ClosePage(this);
            if (Texture != null) UnityEngine.Object.Destroy(Texture);
            _pictures?.Dispose();
            Texture = null; Session = null; _pictures = null; _page = _shown = null;
        }
    }
}
