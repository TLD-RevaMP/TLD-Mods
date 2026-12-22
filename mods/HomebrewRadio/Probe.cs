using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using HarmonyLib;
using HomebrewRadio.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace HomebrewRadio
{
    /// Test hooks for TLD Revamp's debug bridge (`call HomebrewRadio.Probe.Dial` and so on), for milestone M0b on the
    /// bench: what the game's radio is made of, which formats this Unity build plays, where a streamed clip's reader
    /// runs, whether plain http:// is allowed, and what the game's own custom radio costs per frame.
    public static class Probe
    {
        static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        static string F(double v) => v.ToString("0.###", Ic);
        static string S(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";

        /// The game's stations (band, frequency, name, custom), capture widths, every radio's dial, and our stations.
        public static string Dial()
        {
            var sb = new StringBuilder("{");
            var m = mainscript.s;
            sb.Append("\"world\":").Append(m != null ? "true" : "false");
            if (m != null)
            {
                sb.Append(",\"frtFm\":").Append(F(m.FRTFM)).Append(",\"frtAm\":").Append(F(m.FRTAM));
                sb.Append(",\"game\":[");
                bool first = true;
                foreach (var (band, list) in new[] { ("FM", m.radioChs), ("AM", m.radioChsAM) })
                    if (list != null)
                        foreach (var c in list)
                        {
                            if (c == null) continue;
                            if (!first) sb.Append(','); first = false;
                            sb.Append("{\"band\":\"").Append(band).Append("\",\"fr\":").Append(F(c.FR)).Append(",\"name\":").Append(S(c.name))
                              .Append(",\"custom\":").Append(c.custom ? "true" : "false").Append(",\"music\":").Append(c.music?.Count ?? 0)
                              .Append(",\"talk\":").Append(c.talk?.Count ?? 0).Append('}');
                        }
                sb.Append("],\"customRadio\":{\"on\":").Append(settingsscript.s != null && settingsscript.s.S.BCustomRadio ? "true" : "false")
                  .Append(",\"path\":").Append(S(settingsscript.s != null ? settingsscript.s.S.SCustomRadioPath : "")).Append('}');
                sb.Append(",\"radios\":[");
                first = true;
                foreach (var r in UnityEngine.Object.FindObjectsOfType<radioscript>())
                {
                    if (!first) sb.Append(','); first = false;
                    var root = r.tosave != null ? r.tosave.gameObject.name : r.transform.root.name;
                    sb.Append("{\"on\":").Append(S(root)).Append(",\"fm\":[").Append(F(r.FMmin)).Append(',').Append(F(r.FMmax)).Append(',').Append(F(r.FMStep))
                      .Append("],\"am\":[").Append(F(r.AMmin)).Append(',').Append(F(r.AMmax)).Append(',').Append(F(r.AMStep))
                      .Append("],\"amfm\":").Append(r.amfm ? "true" : "false").Append(",\"fr\":").Append(F(r.FR)).Append(",\"ON\":").Append(r.ON ? "true" : "false")
                      .Append(",\"volume\":").Append(F(r.Bvolume != null ? r.Bvolume.tunedLerp : -1)).Append(",\"hasAmFmButton\":").Append(r.BChangeAMFM != null ? "true" : "false").Append('}');
                }
                sb.Append(']');
            }
            sb.Append(",\"ours\":[");
            for (int i = 0; i < Stations.All.Count; i++)
            {
                var l = Stations.All[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(S(l.Def.Id)).Append(",\"name\":").Append(S(l.Def.Name)).Append(",\"kind\":\"").Append(l.Def.Kind).Append('"')
                  .Append(",\"placed\":").Append(l.Placed ? "true" : "false").Append(",\"slot\":").Append(S(l.Placed ? Stations.Dial.Spec(l.Slot.Band).Format(l.Slot.Freq) : ""))
                  .Append(",\"tracks\":").Append(l.Def.Tracks.Count).Append(",\"status\":").Append(S(l.Status.Value)).Append('}');
            }
            sb.Append("],\"scans\":").Append(Stations.Scans).Append(",\"scanMs\":").Append(F(Stations.LastScanMs)).Append(",\"error\":").Append(S(Stations.LastError));
            return sb.Append('}').ToString();
        }

        // ---------------------------------------------------------------- formats

        sealed class LoadTest
        {
            public string Path, State = "loading", Error = "";
            public double Ms, Length, PlayedS = -1;
            public int Channels, Rate;
            public AudioClip Clip;
        }
        static readonly Dictionary<string, LoadTest> Loads = new Dictionary<string, LoadTest>();
        static ProbeRunner _runner;
        static ProbeRunner Runner
        {
            get
            {
                if (_runner == null)
                {
                    var go = new GameObject("HomebrewRadioProbe") { hideFlags = HideFlags.HideAndDontSave };
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _runner = go.AddComponent<ProbeRunner>();
                }
                return _runner;
            }
        }

        /// Loads a file the way the game's custom radio does (UnityWebRequest + DownloadHandlerAudioClip, AudioType
        /// UNKNOWN, streamed, compressed), then plays it for two seconds on a silent source. Read the result with
        /// LoadResult(path). `streamed` false: the whole file decoded at load instead.
        public static string Load(string path, bool streamed = true)
        {
            var t = new LoadTest { Path = path };
            Loads[path] = t;
            Runner.StartCoroutine(LoadIt(t, streamed));
            return "{\"started\":" + S(path) + "}";
        }

        static IEnumerator LoadIt(LoadTest t, bool streamed)
        {
            var sw = Stopwatch.StartNew();
            var dh = new DownloadHandlerAudioClip("file://" + t.Path, AudioType.UNKNOWN) { compressed = streamed, streamAudio = streamed };
            using (var wr = new UnityWebRequest("file://" + t.Path, "GET", dh, null))
            {
                yield return wr.SendWebRequest();
                t.Ms = sw.Elapsed.TotalMilliseconds;
                if (wr.result != UnityWebRequest.Result.Success) { t.State = "failed"; t.Error = wr.error; yield break; }
                AudioClip clip = null;
                try { clip = dh.audioClip; } catch (Exception e) { t.Error = e.Message; }
                if (clip == null) { t.State = "no clip"; yield break; }
                t.Clip = clip; t.Length = clip.length; t.Channels = clip.channels; t.Rate = clip.frequency;
                var src = Runner.gameObject.AddComponent<AudioSource>();
                src.volume = 0f; src.spatialBlend = 0f; src.clip = clip; src.Play();
                float start = Time.unscaledTime;
                while (Time.unscaledTime - start < 2f) yield return null;
                t.PlayedS = src.time;
                t.State = src.time > 1f ? "plays" : "silent";
                src.Stop();
                UnityEngine.Object.Destroy(src);
                UnityEngine.Object.Destroy(clip);
            }
        }

        public static string LoadResult(string path)
        {
            if (!Loads.TryGetValue(path, out var t)) return "{\"error\":\"not loaded\"}";
            return "{\"path\":" + S(t.Path) + ",\"state\":\"" + t.State + "\",\"error\":" + S(t.Error) + ",\"ms\":" + F(t.Ms) + ",\"length\":" + F(t.Length) +
                   ",\"channels\":" + t.Channels + ",\"rate\":" + t.Rate + ",\"playedS\":" + F(t.PlayedS) + ",\"tags\":" + Tags(path) + "}";
        }

        /// What Core.AudioInfo reads from the file's headers (to compare with Unity's own length).
        public static string Tags(string path)
        {
            var i = AudioInfo.Read(path);
            return "{\"title\":" + S(i.Title) + ",\"artist\":" + S(i.Artist) + ",\"seconds\":" + (i.Seconds.HasValue ? F(i.Seconds.Value) : "null") + "}";
        }

        // ---------------------------------------------------------------- a streamed clip's reader thread

        static int _mainThread, _readerThread, _reads;
        static string _readerResult = "not run";

        /// Plays a generated stream clip (AudioClip.Create(stream: true)) for a second and records which thread its
        /// reader callback runs on (the stream player's ring buffer must be safe for that thread).
        public static string StreamThread()
        {
            _mainThread = Thread.CurrentThread.ManagedThreadId; _readerThread = 0; _reads = 0; _readerResult = "running";
            Runner.StartCoroutine(StreamIt());
            return "{\"started\":true}";
        }

        static IEnumerator StreamIt()
        {
            int phase = 0;
            var clip = AudioClip.Create("hbr-probe", 44100 * 2, 2, 44100, true, data =>
            {
                Interlocked.Exchange(ref _readerThread, Thread.CurrentThread.ManagedThreadId);
                Interlocked.Increment(ref _reads);
                for (int i = 0; i < data.Length; i++) data[i] = (float)Math.Sin((phase++) * 0.05) * 0.01f;
            });
            int afterCreate = _reads;
            var src = Runner.gameObject.AddComponent<AudioSource>();
            src.volume = 0f; src.spatialBlend = 0f; src.loop = true; src.clip = clip; src.Play();
            float start = Time.unscaledTime;
            while (Time.unscaledTime - start < 1f) yield return null;
            src.Stop();
            UnityEngine.Object.Destroy(src); UnityEngine.Object.Destroy(clip);
            _readerResult = "{\"main\":" + _mainThread + ",\"reader\":" + _readerThread + ",\"onMain\":" + (_readerThread == _mainThread ? "true" : "false") +
                            ",\"readsAtCreate\":" + afterCreate + ",\"reads\":" + _reads + "}";
        }

        public static string StreamThreadResult() => _readerResult;

        // ---------------------------------------------------------------- http

        static string _httpResult = "not run";

        /// GETs a URL with UnityWebRequest (Unity may refuse plain http:// by a player setting) and with HttpWebRequest
        /// on a worker thread, and reports both.
        public static string Http(string url)
        {
            _httpResult = "running";
            Runner.StartCoroutine(HttpIt(url));
            return "{\"started\":" + S(url) + "}";
        }

        static IEnumerator HttpIt(string url)
        {
            string uwr;
            UnityWebRequest req = null;
            try { req = UnityWebRequest.Get(url); req.timeout = 8; }
            catch (Exception e) { uwr = "{\"threw\":" + S(e.GetType().Name + ": " + e.Message) + "}"; req = null; _httpResult = "{\"unity\":" + uwr + "}"; }
            if (req != null)
            {
                UnityWebRequestAsyncOperation op = null;
                string threw = null;
                try { op = req.SendWebRequest(); } catch (Exception e) { threw = e.GetType().Name + ": " + e.Message; }
                if (op != null) yield return op;
                uwr = threw != null ? "{\"threw\":" + S(threw) + "}" :
                      "{\"result\":\"" + req.result + "\",\"code\":" + req.responseCode + ",\"error\":" + S(req.error) + ",\"bytes\":" + (req.downloadHandler?.data?.Length ?? 0) + "}";
                req.Dispose();
                string net = "\"running\"";
                var done = false;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        var w = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                        w.Timeout = 8000; w.UserAgent = "HomebrewRadio-probe";
                        using (var resp = (System.Net.HttpWebResponse)w.GetResponse())
                            net = "{\"code\":" + (int)resp.StatusCode + ",\"type\":" + S(resp.ContentType) + ",\"icyMetaint\":" + S(resp.Headers["icy-metaint"]) + "}";
                    }
                    catch (Exception e) { net = "{\"threw\":" + S(e.GetType().Name + ": " + e.Message) + "}"; }
                    done = true;
                });
                float start = Time.unscaledTime;
                while (!done && Time.unscaledTime - start < 10f) yield return null;
                _httpResult = "{\"unity\":" + uwr + ",\"httpWebRequest\":" + net + "}";
            }
        }

        public static string HttpResult() => _httpResult;

        // ---------------------------------------------------------------- the game's custom radio cost

        internal static long CrCalls, CrFramesWithCalls, CrTicks, CrMaxTicks;
        internal static int CrLastFrame = -1;

        /// Calls of the game's custom radio LoadRandomSong (each is a folder scan and a new load) since the last reset:
        /// how many, on how many frames, total and worst ms.
        public static string CustomRadioCost(bool reset = false)
        {
            string r = "{\"calls\":" + CrCalls + ",\"frames\":" + CrFramesWithCalls + ",\"totalMs\":" + F(CrTicks * 1000.0 / Stopwatch.Frequency) +
                       ",\"worstMs\":" + F(CrMaxTicks * 1000.0 / Stopwatch.Frequency) + ",\"frame\":" + Time.frameCount + "}";
            if (reset) { CrCalls = CrFramesWithCalls = CrTicks = CrMaxTicks = 0; CrLastFrame = -1; }
            return r;
        }

        [HarmonyPatch(typeof(custommusicscript), nameof(custommusicscript.LoadRandomSong))]
        static class CountCustomRadio
        {
            [HarmonyPrefix] static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();
            [HarmonyPostfix]
            static void Postfix(long __state)
            {
                long d = Stopwatch.GetTimestamp() - __state;
                CrCalls++; CrTicks += d; if (d > CrMaxTicks) CrMaxTicks = d;
                if (Time.frameCount != CrLastFrame) { CrLastFrame = Time.frameCount; CrFramesWithCalls++; }
            }
        }

        // ---------------------------------------------------------------- M1: radios and our stations

        /// The game's radios, nearest the player first (the index the other calls take).
        static List<radioscript> RadiosByDistance()
        {
            var list = UnityEngine.Object.FindObjectsOfType<radioscript>().ToList();
            var cam = mainscript.s != null && mainscript.s.player != null && mainscript.s.player.Cam != null ? mainscript.s.player.Cam.transform.position : Vector3.zero;
            return list.OrderBy(r => (r.transform.position - cam).sqrMagnitude).ToList();
        }

        public static string Radios()
        {
            var sb = new StringBuilder("[");
            var cam = mainscript.s != null && mainscript.s.player != null && mainscript.s.player.Cam != null ? mainscript.s.player.Cam.transform.position : Vector3.zero;
            int i = 0;
            foreach (var r in RadiosByDistance())
            {
                if (i > 0) sb.Append(',');
                var st = Player.Tuned(r, out float d);
                sb.Append("{\"i\":").Append(i).Append(",\"on\":").Append(S(r.tosave != null ? r.tosave.gameObject.name : r.transform.root.name))
                  .Append(",\"m\":").Append(F((r.transform.position - cam).magnitude)).Append(",\"power\":").Append(F(r.electronics != null ? r.electronics.output : -1))
                  .Append(",\"ON\":").Append(r.ON ? "true" : "false").Append(",\"band\":\"").Append(r.amfm ? "AM" : "FM").Append("\",\"fr\":").Append(F(r.FR))
                  .Append(",\"ours\":").Append(S(st != null ? st.Name : "")).Append(",\"owner\":").Append(st != null && st.Owner == r ? "true" : "false")
                  .Append(",\"clip\":").Append(S(r.SC != null && r.SC.clip != null ? r.SC.clip.name : "")).Append(",\"playing\":").Append(r.SC != null && r.SC.isPlaying ? "true" : "false")
                  .Append(",\"t\":").Append(F(r.SC != null ? r.SC.time : -1)).Append(",\"vol\":").Append(F(r.SC != null ? r.SC.volume : -1)).Append(",\"static\":").Append(F(r.SS != null ? r.SS.volume : -1))
                  .Append(",\"knob\":").Append(S(r.Btune != null ? r.Btune.tuneValue : "")).Append('}');
                if (++i >= 8) break;
            }
            return sb.Append(']').ToString();
        }

        /// Turns radio i's dial (the knob itself, as a player would) to band/frequency and its volume knob to vol (0..1).
        public static string Tune(int i, string band, float freq, float vol)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            bool am = band.Equals("AM", StringComparison.OrdinalIgnoreCase);
            if (r.amfm != am)
            {
                if (r.BChangeAMFM == null) return "this radio has no AM/FM button";
                r.amfm = am; r.BChangeAMFM.currentTurnState = am ? 1 : 0;
            }
            float lerp = am ? Mathf.InverseLerp(r.AMmin, r.AMmax, freq) : Mathf.InverseLerp(r.FMmin, r.FMmax, freq);
            Turn(r.Btune, lerp); Turn(r.Bvolume, Mathf.Clamp01(vol));
            r.UpdValues();
            return "radio " + i + " " + (r.amfm ? "AM " : "FM ") + F(r.FR) + " volume " + F(r.Bvolume.tunedLerp);
        }

        static void Turn(usablescript u, float lerp, bool sync = false)
        {
            float target = Mathf.Lerp(u.tunedFloatMin, u.tunedFloatMax, lerp);
            float speed = u.tuneSpeed == 0f ? 1f : u.tuneSpeed;
            u.Tuned((target - u.tempTunedFloat) / speed, sync);
        }

        /// Tune as a player does in multiplayer: the knobs' turns go to the other players (the game's own sync), so a
        /// shared radio (another player's, or a car's) changes on every machine.
        public static string TuneSync(int i, string band, float freq, float vol)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            bool am = band.Equals("AM", StringComparison.OrdinalIgnoreCase);
            if (r.amfm != am && r.BChangeAMFM != null) r.BChangeAMFM.Turn();
            float lerp = am ? Mathf.InverseLerp(r.AMmin, r.AMmax, freq) : Mathf.InverseLerp(r.FMmin, r.FMmax, freq);
            Turn(r.Btune, lerp, true); Turn(r.Bvolume, Mathf.Clamp01(vol), true);
            r.UpdValues();
            return "radio " + i + " " + (r.amfm ? "AM " : "FM ") + F(r.FR) + " (synced)";
        }

        /// The mod's own time and allocations per frame: Cost true starts counting from zero, Cost false stops and reports.
        public static string Cost(bool on) { if (on) { HomebrewRadio.Cost.Reset(); HomebrewRadio.Cost.On = true; return "counting"; } HomebrewRadio.Cost.On = false; return HomebrewRadio.Cost.Report(); }

        /// Build the knob text only when it changes (true, the default), or every frame as before (false).
        public static string CacheText(bool on) { Player.CacheText = on; return "cache text " + on; }

        /// Bytes the knob text allocates per build: n builds on radio i (cached or every time), the managed heap before and
        /// after (no collection may run between; reported). The mod's own counter reads 0 under the game's Mono.
        public static string TextAlloc(int i, int n, bool cached)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            bool was = Player.CacheText; Player.CacheText = cached;
            try
            {
                Player.TextTimes(rs[i], 10);   // warm up
                int g0 = GC.CollectionCount(0); long m0 = GC.GetTotalMemory(false);
                if (!Player.TextTimes(rs[i], n)) return "radio " + i + " isn't on one of our stations";
                long m1 = GC.GetTotalMemory(false); int g1 = GC.CollectionCount(0);
                return "{\"builds\":" + n + ",\"cached\":" + (cached ? "true" : "false") + ",\"bytesPerBuild\":" + ((m1 - m0) / (double)n).ToString("0.0")
                     + ",\"collections\":" + (g1 - g0) + "}";
            }
            finally { Player.CacheText = was; }
        }

        public static string NetState() { try { return Revamp.Found ? NetStateNow() : "{\"revamp\":false}"; } catch (Exception e) { return "{\"error\":" + S(e.Message) + "}"; } }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static string NetStateNow() => Net.Describe();

        /// The player's look turned at radio i's tuning knob (or volume knob), from where the player stands.
        public static string Aim(int i, string knob)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            var u = knob == "volume" ? r.Bvolume : r.Btune;
            var col = u.GetComponentInChildren<Collider>();
            var target = col != null ? col.bounds.center : u.transform.position;
            var p = mainscript.s.player;
            var cam = p.Cam != null ? p.Cam.transform : p.transform;
            var d = target - cam.position;
            var flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude > 1e-4f) p.BodyRot.rotation = Quaternion.LookRotation(flat);
            p.FyRot = -Mathf.Atan2(d.y, flat.magnitude) * Mathf.Rad2Deg;
            p.Th.localEulerAngles = new Vector3(p.FyRot, 0f, 0f);
            return "eye " + F(d.magnitude) + " m from the knob; looked at: " + (p.lookedUsable != null ? p.lookedUsable.name : "nothing");
        }

        /// The player put next to radio i (`back` metres behind it along the radio's facing, at eye height).
        public static string GoTo(int i, float back)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            var p = mainscript.s.player;
            var t = r.Btune.transform;
            var pos = t.position - r.transform.forward * back;
            pos.y = t.position.y - 1.55f;   // the player's feet; the camera is ~1.6 m up
            p.transform.position = pos;
            var rb = p.GetComponent<Rigidbody>();
            if (rb != null) rb.velocity = Vector3.zero;
            return "player at " + F(pos.x) + "," + F(pos.y) + "," + F(pos.z);
        }

        /// Our stations' players: clock, track, clip, owner radio.
        public static string Players()
        {
            var sb = new StringBuilder("{\"streamsStarted\":" + Player.StreamsStarted + ",\"loads\":" + Player.Loads + ",\"loadFailures\":" + Player.LoadFailures + ",\"gameCustomRadio\":{\"calls\":" + GameCustomRadio.Calls +
                                       ",\"loads\":" + GameCustomRadio.LoadsStarted + ",\"scans\":" + GameCustomRadio.Scans + "},\"stations\":[");
            bool first = true;
            foreach (var st in Player.ById.Values)
            {
                if (!first) sb.Append(','); first = false;
                if (st.IsStream)
                {
                    var n = st.Net;
                    sb.Append("{\"name\":").Append(S(st.Name)).Append(",\"stream\":true,\"slot\":").Append(S(HomebrewRadio.Stations.Dial.Spec(st.Slot.Band).Format(st.Slot.Freq)))
                      .Append(",\"state\":").Append(S(n != null ? n.Status.ToString() : "off")).Append(",\"detail\":").Append(S(n?.Detail)).Append(",\"now\":").Append(S(Player.NowPlaying(st)))
                      .Append(",\"rate\":").Append(n?.SampleRate ?? 0).Append(",\"channels\":").Append(n?.Channels ?? 0).Append(",\"buffered\":").Append(F(n?.BufferedSeconds ?? 0))
                      .Append(",\"underruns\":").Append(n?.Underruns ?? 0).Append(",\"connects\":").Append(n?.Connects ?? 0).Append(",\"clip\":").Append(st.Clip != null ? "true" : "false")
                      .Append(",\"owner\":").Append(st.Owner != null ? "true" : "false").Append('}');
                    continue;
                }
                if (st.Clock == null)
                {
                    sb.Append("{\"name\":").Append(S(st.Name)).Append(",\"remote\":").Append(st.Player).Append(",\"silent\":").Append(S(st.Silent))
                      .Append(",\"slot\":").Append(S(HomebrewRadio.Stations.Dial.Spec(st.Slot.Band).Format(st.Slot.Freq))).Append('}');
                    continue;
                }
                int tr = st.Clock.Position(Player.Now, out double off);
                var kind = st.Clock.CurrentKind;
                sb.Append("{\"name\":").Append(S(st.Name)).Append(",\"remote\":").Append(st.Player).Append(",\"slot\":").Append(S(HomebrewRadio.Stations.Dial.Spec(st.Slot.Band).Format(st.Slot.Freq)))
                  .Append(",\"tracks\":").Append(st.Tracks.Count).Append(",\"kind\":\"").Append(kind).Append("\",\"track\":").Append(tr).Append(",\"offset\":").Append(F(off)).Append(",\"len\":").Append(F(st.Clock.Length(kind, tr)))
                  .Append(",\"now\":").Append(S(Player.NowPlaying(st))).Append(",\"clip\":").Append(S(st.Clip != null ? st.Clip.name : "")).Append(",\"clipTrack\":").Append(st.ClipTrack)
                  .Append(",\"loading\":").Append(st.Loading ? "true" : "false").Append(",\"owner\":").Append(st.Owner != null ? "true" : "false").Append(",\"failed\":").Append(S(st.Failed)).Append('}');
            }
            return sb.Append("]}").ToString();
        }

        /// Next song on the station radio i plays (what the skip key does).
        public static string Skip(int i)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var st = Player.Tuned(rs[i], out _);
            if (st == null) return "not on one of ours";
            if (st.IsStream) return "a stream has no songs to skip";
            if (st.Clock == null || st.Player >= 0) return "another player's station";
            st.Clock.Skip(Player.Now);
            return "skipped on " + st.Name;
        }

        /// For screenshots: radio i held still `dist` metres in front of the player's eyes, `down` metres lower, turned so
        /// its tuning knob faces the eye (whichever of two opposite turns brings it nearer), then the look put on the
        /// tuning knob (or volume knob). Reports what the look ray hits.
        public static string Present(int i, float dist, float down, string knob)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            var root = r.tosave != null ? r.tosave.transform : r.transform.root;
            var rb = root.GetComponent<Rigidbody>();
            if (rb != null) { rb.isKinematic = true; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            var p = mainscript.s.player;
            var cam = p.Cam.transform;
            var flatFwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            if (flatFwd.sqrMagnitude < 1e-4f) flatFwd = p.BodyRot.forward;
            var pos = cam.position + flatFwd * dist - Vector3.up * down;
            var u = knob == "volume" ? r.Bvolume : r.Btune;
            Vector3 KnobAt() { var c = u.GetComponentInChildren<Collider>(); return c != null ? c.bounds.center : u.transform.position; }
            float best = float.MaxValue; Quaternion bestRot = root.rotation;
            for (int k = 0; k < 4; k++)
            {
                root.SetPositionAndRotation(pos, Quaternion.LookRotation(flatFwd) * Quaternion.Euler(0f, k * 90f, 0f));
                float dd = (KnobAt() - cam.position).sqrMagnitude;
                if (dd < best) { best = dd; bestRot = root.rotation; }
            }
            root.SetPositionAndRotation(pos, bestRot);
            Physics.SyncTransforms();
            var target = KnobAt();
            var d = target - cam.position;
            var flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude > 1e-4f) p.BodyRot.rotation = Quaternion.LookRotation(flat);
            p.FyRot = -Mathf.Atan2(d.y, flat.magnitude) * Mathf.Rad2Deg;
            p.Th.localEulerAngles = new Vector3(p.FyRot, 0f, 0f);
            string hit = Physics.Raycast(cam.position, d.normalized, out var h, 3f) ? h.collider.name : "nothing";
            var tc = r.Btune.GetComponentInChildren<Collider>(); var vc = r.Bvolume.GetComponentInChildren<Collider>();
            return "knob " + F(d.magnitude) + " m; ray hits " + hit + "; tune collider " + (tc != null ? tc.name : "none") + ", volume collider " + (vc != null ? vc.name : "none");
        }

        /// For screenshots: the player moved out to open ground (nothing overhead, nothing within 2 m) near where they are.
        public static string Outside()
        {
            var p = mainscript.s.player;
            var from = p.transform.position;
            for (float d = 6f; d <= 30f; d += 3f)
                for (int k = 0; k < 16; k++)
                {
                    float a = k * 22.5f * Mathf.Deg2Rad;
                    var top = from + new Vector3(Mathf.Sin(a) * d, 30f, Mathf.Cos(a) * d);
                    if (!Physics.Raycast(top, Vector3.down, out var g, 60f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (g.collider.transform.IsChildOf(p.transform) || Vector3.Angle(g.normal, Vector3.up) > 12f) continue;
                    var feet = g.point;
                    if (Physics.Raycast(feet + Vector3.up * 0.3f, Vector3.up, 15f, ~0, QueryTriggerInteraction.Ignore)) continue;   // a roof
                    if (Physics.OverlapSphere(feet + Vector3.up * 1.0f, 2f, ~0, QueryTriggerInteraction.Ignore).Any(c => !c.transform.IsChildOf(p.transform))) continue;
                    p.Teleport(feet + Vector3.up * 0.1f);
                    return "outside at " + F(d) + " m, " + F(k * 22.5f) + " deg";
                }
            return "no open ground found";
        }

        /// For screenshots: radio i held still (kinematic) upright on the ground `dist` metres in front of the player,
        /// turned so its tuning knob faces the player.
        public static string PlaceRadio(int i, float dist)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            var rb = r.GetComponentInParent<Rigidbody>();
            var root = rb != null ? rb.transform : r.tosave != null ? r.tosave.transform : r.transform.root;
            if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.isKinematic = true; }
            var p = mainscript.s.player;
            var cam = p.Cam.transform;
            var fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up); if (fwd.sqrMagnitude < 1e-4f) fwd = p.BodyRot.forward; fwd.Normalize();
            var spot = p.transform.position + fwd * dist;
            if (!Physics.Raycast(spot + Vector3.up * 2f, Vector3.down, out var g, 5f, ~0, QueryTriggerInteraction.Ignore)) return "no ground in front";
            var col = r.Btune.GetComponentInChildren<Collider>();
            float best = float.MaxValue; Quaternion bestRot = Quaternion.identity;
            for (int k = 0; k < 4; k++)
            {
                var rot = Quaternion.LookRotation(fwd) * Quaternion.Euler(0f, k * 90f, 0f);
                root.SetPositionAndRotation(g.point + Vector3.up * 0.5f, rot);
                Physics.SyncTransforms();
                float dd = col != null ? (col.bounds.center - cam.position).sqrMagnitude : 0f;
                if (dd < best) { best = dd; bestRot = rot; }
            }
            root.SetPositionAndRotation(g.point + Vector3.up * 0.5f, bestRot);
            Physics.SyncTransforms();
            // its lowest point on the ground
            float low = float.MaxValue;
            foreach (var c in root.GetComponentsInChildren<Collider>()) if (!c.isTrigger) low = Mathf.Min(low, c.bounds.min.y);
            if (low < float.MaxValue) root.position += Vector3.up * (g.point.y - low + 0.005f);
            Physics.SyncTransforms();
            return "radio on the ground " + F(dist) + " m ahead, kinematic " + (rb != null);
        }

        /// For screenshots of the knob text: the player moved (not the radio) to a spot around radio i from where the
        /// look ray's first hit, the player's own colliders aside, is the wanted knob's collider, and the look put on it.
        public static string Stand(int i, string knob)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            var u = knob == "volume" ? r.Bvolume : r.Btune;
            var col = u.GetComponentInChildren<Collider>();
            if (col == null) return "the knob has no collider";
            var p = mainscript.s.player;
            var camOff = p.Cam.transform.position - p.transform.position;
            var target = col.bounds.center;
            var seen = new Dictionary<string, int>();
            foreach (float h in new[] { 0.55f, 0.7f, 0.85f, 0.45f, 0.35f, 1.0f, 1.2f })
                for (int k = 0; k < 16; k++)
                {
                    float a = k * 22.5f * Mathf.Deg2Rad;
                    // the ground under this spot (not the radio's height: it may stand on a table)
                    var top = new Vector3(target.x + Mathf.Sin(a) * h, target.y + 0.3f, target.z + Mathf.Cos(a) * h);
                    var downs = Physics.RaycastAll(top, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
                    Array.Sort(downs, (x, y) => x.distance.CompareTo(y.distance));
                    RaycastHit? ground = null;
                    foreach (var dh in downs) if (!dh.collider.transform.IsChildOf(p.transform) && !dh.collider.transform.IsChildOf(r.transform.root)) { ground = dh; break; }
                    if (ground == null) { Count(seen, "no ground"); continue; }
                    var feet = new Vector3(top.x, ground.Value.point.y + 0.02f, top.z);
                    var eye = feet + camOff;
                    var dir = target - eye;
                    // the game's own use ray: its layers, its reach (fpscontroller.RayStuff)
                    if (dir.magnitude > p.FrayRange - 0.05f) { Count(seen, "out of reach"); continue; }
                    if (!Physics.Raycast(eye, dir.normalized, out var hh, p.FrayRange, p.useLayer)) { Count(seen, "nothing"); continue; }
                    if (hh.collider != col) { Count(seen, hh.collider.name); continue; }
                    // nothing solid where the player would stand
                    if (Physics.CheckCapsule(feet + Vector3.up * 0.4f, feet + Vector3.up * 1.6f, 0.25f, ~0, QueryTriggerInteraction.Ignore)
                        && Physics.OverlapCapsule(feet + Vector3.up * 0.4f, feet + Vector3.up * 1.6f, 0.25f).Any(c => !c.transform.IsChildOf(p.transform) && !c.transform.IsChildOf(r.transform.root)))
                    { Count(seen, "blocked spot"); continue; }
                    p.transform.position = feet;
                    var rb = p.GetComponent<Rigidbody>(); if (rb != null) rb.velocity = Vector3.zero;
                    var flat = new Vector3(dir.x, 0f, dir.z);
                    if (flat.sqrMagnitude > 1e-4f) p.BodyRot.rotation = Quaternion.LookRotation(flat);
                    p.FyRot = -Mathf.Atan2(dir.y, flat.magnitude) * Mathf.Rad2Deg;
                    p.Th.localEulerAngles = new Vector3(p.FyRot, 0f, 0f);
                    return "standing " + F(h) + " m from the knob at " + F(k * 22.5f) + " deg, eye " + F(dir.magnitude) + " m away";
                }
            return "no clear spot around the radio (reach " + F(p.FrayRange) + " m; rays hit: " +
                   string.Join(", ", seen.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " x" + kv.Value)) + ")";
        }

        static void Count(Dictionary<string, int> d, string k) { d.TryGetValue(k, out int n); d[k] = n + 1; }

        /// Opens this mod's settings card in RevaMP's mods list, as its Settings button does (by reflection: RevaMP's
        /// screen is internal). Returns what it found.
        public static string OpenCard()
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TLDRevamp");
            if (asm == null) return "no TLDRevamp assembly";
            var screen = asm.GetType("TLDRevamp.Net.ModsScreen");
            var modT = asm.GetType("TLDRevamp.Net.ModCatalog+Mod");
            if (screen == null || modT == null) return "no ModsScreen/ModCatalog.Mod";
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var open = screen.GetMethod("OpenModSettings", all, null, new[] { modT }, null);
            if (open == null) return "no OpenModSettings";
            var m = Activator.CreateInstance(modT);
            modT.GetField("Id")?.SetValue(m, Plugin.Guid);
            modT.GetField("Name")?.SetValue(m, "Homebrew Radio");
            open.Invoke(null, new[] { m });
            var isOpen = screen.GetProperty("ModSettingsOpen", all)?.GetValue(null);
            return "opened; ModSettingsOpen=" + (isOpen ?? "?");
        }

        /// The settings card scrolled to `pos` (1 = top, 0 = bottom).
        public static string ScrollCard(float pos)
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TLDRevamp");
            var screen = asm?.GetType("TLDRevamp.Net.ModsScreen");
            var f = screen?.GetField("_modSettingsScroll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var sr = f?.GetValue(null);   // a UnityEngine.UI.ScrollRect (not referenced: the mod doesn't need UI)
            var prop = sr?.GetType().GetProperty("verticalNormalizedPosition");
            if (prop == null) return "no card scroll";
            prop.SetValue(sr, Mathf.Clamp01(pos));
            return "scrolled to " + F(pos);
        }

        /// The index (as Radios gives it) of the nearest radio fitted in a car, or -1.
        public static int CarRadio()
        {
            var rs = RadiosByDistance();
            for (int i = 0; i < rs.Count; i++) if (rs[i].GetComponentInParent<carscript>() != null) return i;
            return -1;
        }

        /// The player in the driver's seat of radio i's car (the game's own GetIn).
        public static string SitIn(int i)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var car = rs[i].GetComponentInParent<carscript>();
            if (car == null) return "not in a car";
            seatscript best = null;
            foreach (var st in car.GetComponentsInChildren<seatscript>()) { if (st.driverSeat0 || st.driverSeat1) { best = st; break; } if (best == null) best = st; }
            if (best == null) return "the car has no seat";
            mainscript.s.player.GetIn(best);
            return "sitting in " + car.name + " (" + best.name + ")";
        }

        /// The look on radio i's knob from where the player is (sitting), aimed at a few points of the knob's collider until
        /// the game's own use ray hits it. Reports what it hits.
        public static string AimKnob(int i, string knob)
        {
            var rs = RadiosByDistance();
            if (i < 0 || i >= rs.Count) return "no radio " + i;
            var r = rs[i];
            var u = knob == "volume" ? r.Bvolume : r.Btune;
            var col = u.GetComponentInChildren<Collider>();
            if (col == null) return "no knob collider";
            var p = mainscript.s.player;
            var cam = p.Cam.transform;
            var b = col.bounds;
            var seen = new Dictionary<string, int>();
            foreach (var f in new[] { Vector3.zero, new Vector3(0.3f, 0, 0), new Vector3(-0.3f, 0, 0), new Vector3(0, 0.3f, 0), new Vector3(0, -0.3f, 0), new Vector3(0, 0, 0.3f), new Vector3(0, 0, -0.3f) })
            {
                var target = b.center + Vector3.Scale(b.extents, f);
                var dir = target - cam.position;
                if (Physics.Raycast(cam.position, dir.normalized, out var hit, p.FrayRange, p.useLayer) && hit.collider == col)
                {
                    if (p.Bsitting && p.Th.parent != null)
                    {
                        // sitting, the game turns the head inside the seat: Th.localEulerAngles = (FyRot, FxRot, 0) (fpscontroller.Look)
                        var local = Quaternion.Inverse(p.Th.parent.rotation) * dir;
                        p.FxRot = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                        p.FyRot = -Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
                        p.Th.localEulerAngles = new Vector3(p.FyRot, p.FxRot, 0f);
                        return "aimed at the knob from the seat, " + F(dir.magnitude) + " m";
                    }
                    var flat = Vector3.ProjectOnPlane(dir, p.BodyRot.parent != null ? p.BodyRot.parent.up : Vector3.up);
                    p.BodyRot.rotation = Quaternion.LookRotation(flat, p.BodyRot.parent != null ? p.BodyRot.parent.up : Vector3.up);
                    var up = p.BodyRot.up;
                    p.FyRot = -Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir.normalized, up), -1f, 1f)) * Mathf.Rad2Deg;
                    p.Th.localEulerAngles = new Vector3(p.FyRot, 0f, 0f);
                    return "aimed at the knob, " + F(dir.magnitude) + " m";
                }
                Count(seen, Physics.Raycast(cam.position, dir.normalized, out var h2, p.FrayRange, p.useLayer) ? h2.collider.name : "nothing in reach");
            }
            return "can't see the knob from here: " + string.Join(", ", seen.Select(kv => kv.Key + " x" + kv.Value));
        }

        // ---------------------------------------------------------------- M3: browser, converter

        public static string BrowserOpen(bool open) { Browser.Toggle(open); return "browser " + (Browser.Open ? "open" : "closed"); }
        public static string BrowserSearch(string words, bool mp3Only) { Browser.SearchFor(words.Replace('+', ' '), mp3Only); return "searching " + words; }
        public static string BrowserState() => "{\"open\":" + (Browser.Open ? "true" : "false") + ",\"results\":" + Browser.ResultCount + ",\"searches\":" + Browser.Searches +
                                                ",\"added\":" + Browser.AddedCount + ",\"status\":" + S(Browser.LastStatus) + "}";
        public static string BrowserAdd(int i) => Browser.AddResult(i);
        public static string ConverterState() => "{\"on\":" + (Plugin.ConverterOn.Value ? "true" : "false") + ",\"ffmpeg\":" + S(Core.Ffmpeg.Path) +
                                                  ",\"available\":" + (Core.Ffmpeg.Available ? "true" : "false") + ",\"converted\":" + Converter.Converted +
                                                  ",\"failed\":" + Converter.ConvertFailures + ",\"status\":" + S(Converter.StatusEntry.Value) + "}";

        sealed class ProbeRunner : MonoBehaviour { }
    }
}
