using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HomebrewRadio.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace HomebrewRadio
{
    /// The station browser (decision 5): a window to search the public radio-browser.info directory and add a station
    /// (a station folder with a .pls is made; it gets a free frequency like any other). Opened from the settings card
    /// ("Find stations") or its key. Only a search sends anything to the directory, and only the words typed.
    internal sealed class Browser : MonoBehaviour
    {
        internal static Browser Instance;
        internal static bool Open => Instance != null && Instance._open;

        private bool _open, _searching, _cursorWasLocked;
        private string _words = "", _status = "Type a name, a genre or a city and press Search.";
        private bool _mp3Only = true;
        private List<RadioDirectory.Result> _results = new List<RadioDirectory.Result>();
        private readonly HashSet<string> _added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Vector2 _scroll;
        private Rect _rect;
        private string _server;
        private GUIStyle _title, _line, _small, _addBtn, _toggle;
        private Texture2D _bg;

        internal static void Toggle(bool open)
        {
            if (Instance == null)
            {
                var go = new GameObject("HomebrewRadioBrowser") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(go);
                Instance = go.AddComponent<Browser>();
            }
            Instance.SetOpen(open);
        }

        private void SetOpen(bool open)
        {
            if (open == _open) return;
            _open = open;
            var m = mainscript.s;
            if (m != null)
            {
                if (open) { _cursorWasLocked = m.crsrLocked; m.crsrLocked = false; m.SetCursorVisible(true); }
                else { m.crsrLocked = _cursorWasLocked; m.SetCursorVisible(!_cursorWasLocked); }
            }
            if (open && !_mp3Only && !Ffmpeg.Available) _mp3Only = true;
        }

        private void Update()
        {
            if (_open && Input.GetKeyDown(KeyCode.Escape)) SetOpen(false);
            if (!_open && Plugin.BrowserKey.Value != KeyCode.None && Input.GetKeyDown(Plugin.BrowserKey.Value)) SetOpen(true);
            if (_open && mainscript.s != null && mainscript.s.crsrLocked) { mainscript.s.crsrLocked = false; mainscript.s.SetCursorVisible(true); }
        }

        private void Styles()
        {
            if (_title != null) return;
            _bg = new Texture2D(1, 1); _bg.SetPixel(0, 0, new Color(0.08f, 0.08f, 0.07f, 0.96f)); _bg.Apply();
            _title = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            _title.normal.textColor = new Color(1f, 0.85f, 0.45f);
            _line = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = false, clipping = TextClipping.Clip };
            _toggle = new GUIStyle(GUI.skin.toggle) { fontSize = 14 };
            _toggle.normal.textColor = new Color(0.85f, 0.85f, 0.8f);
            _small = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true };
            _small.normal.textColor = new Color(0.8f, 0.8f, 0.75f);
            _addBtn = new GUIStyle(GUI.skin.button) { fontSize = 15 };
        }

        private void OnGUI()
        {
            if (!_open) return;
            Styles();
            float w = Mathf.Min(900f, Screen.width - 80f), h = Mathf.Min(640f, Screen.height - 80f);
            _rect = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
            GUI.DrawTexture(_rect, _bg);
            GUILayout.BeginArea(new Rect(_rect.x + 18, _rect.y + 14, _rect.width - 36, _rect.height - 28));
            GUILayout.BeginHorizontal();
            GUILayout.Label("Homebrew Radio: find stations", _title);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", _addBtn, GUILayout.Width(90), GUILayout.Height(30))) SetOpen(false);
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUI.SetNextControlName("hbr-search");
            _words = GUILayout.TextField(_words, 80, GUILayout.Height(30), GUILayout.ExpandWidth(true));
            bool enter = Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return && GUI.GetNameOfFocusedControl() == "hbr-search";
            GUI.enabled = !_searching && _words.Trim().Length > 0;
            if (GUILayout.Button(_searching ? "Searching..." : "Search", _addBtn, GUILayout.Width(120), GUILayout.Height(30)) || (enter && GUI.enabled)) StartCoroutine(Search());
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = Ffmpeg.Available;
            _mp3Only = GUILayout.Toggle(_mp3Only || !Ffmpeg.Available, Ffmpeg.Available ? "  MP3 stations only" : "  MP3 stations only (others need the converter: Settings, Formats)", _toggle);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label(_status, _small);
            GUILayout.Space(4);
            // no sideways scrolling: long names are cut, the Add button always shows
            _scroll = GUILayout.BeginScrollView(_scroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            float textW = Mathf.Max(200f, _rect.width - 36f - 30f - 170f);
            foreach (var r in _results)
            {
                GUILayout.BeginHorizontal(GUI.skin.box);
                GUILayout.BeginVertical(GUILayout.Width(textW));
                GUILayout.Label(r.Line(), _line, GUILayout.Width(textW));
                if (!string.IsNullOrEmpty(r.Tags)) GUILayout.Label(Short(r.Tags, 90), _small, GUILayout.Width(textW));
                GUILayout.EndVertical();
                GUILayout.FlexibleSpace();
                bool added = _added.Contains(r.Url);
                bool playable = r.Mp3 || Ffmpeg.Available;
                GUI.enabled = !added && playable;
                if (GUILayout.Button(added ? "Added" : playable ? "Add" : "Needs converter", _addBtn, GUILayout.Width(150), GUILayout.Height(34))) Add(r);
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.Label("Stations come from radio-browser.info, a public directory run by volunteers. A search sends only the words you type. " +
                            "Added stations go to your Homebrew Radio folder and get a free frequency.", _small);
            GUILayout.EndArea();
        }

        private void Add(RadioDirectory.Result r)
        {
            try
            {
                var folder = RadioDirectory.AddStation(Plugin.Root, r);
                _added.Add(r.Url);
                _status = "Added \"" + r.Name + "\" (folder " + Path.GetFileName(folder) + "). It is on the dial in a moment: see its frequency in the settings.";
                Plugin.Rescan.Value = true;
                AddedCount++;
            }
            catch (Exception e) { _status = "Couldn't add it: " + e.Message; }
        }

        internal static int Searches, AddedCount;
        internal static string LastStatus => Instance != null ? Instance._status : "";
        internal static int ResultCount => Instance != null ? Instance._results.Count : 0;

        /// For the probe: search as if typed and Search pressed.
        internal static void SearchFor(string words, bool mp3Only)
        {
            Toggle(true);
            Instance._words = words; Instance._mp3Only = mp3Only || !Ffmpeg.Available;
            Instance.StartCoroutine(Instance.Search());
        }

        /// For the probe: press Add on result i.
        internal static string AddResult(int i)
        {
            if (Instance == null || i < 0 || i >= Instance._results.Count) return "no result " + i;
            Instance.Add(Instance._results[i]);
            return Instance._status;
        }

        private IEnumerator Search()
        {
            if (_searching) yield break;
            _searching = true; Searches++;
            _status = "Searching radio-browser.info...";
            try
            {
                if (_server == null)
                {
                    using (var req = UnityWebRequest.Get("https://all.api.radio-browser.info/json/servers"))
                    {
                        req.SetRequestHeader("User-Agent", RadioDirectory.UserAgent); req.timeout = 10;
                        yield return req.SendWebRequest();
                        var list = req.result == UnityWebRequest.Result.Success ? RadioDirectory.Servers(req.downloadHandler.text) : new List<string>();
                        if (list.Count == 0) list.AddRange(RadioDirectory.FallbackServers);
                        _server = list[UnityEngine.Random.Range(0, list.Count)];
                    }
                }
                using (var req = UnityWebRequest.Get(RadioDirectory.SearchUrl(_server, _words, _mp3Only || !Ffmpeg.Available)))
                {
                    req.SetRequestHeader("User-Agent", RadioDirectory.UserAgent); req.timeout = 15;
                    yield return req.SendWebRequest();
                    if (req.result != UnityWebRequest.Result.Success) { _status = "The directory didn't answer (" + req.error + "). Try again."; _server = null; yield break; }
                    _results = RadioDirectory.Results(req.downloadHandler.text);
                    _scroll = Vector2.zero;
                    _status = _results.Count == 0 ? "Nothing found for \"" + _words.Trim() + "\"." : _results.Count + " stations, the most played first.";
                }
            }
            finally { _searching = false; }
        }

        private static string Short(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 3) + "...";
    }
}
