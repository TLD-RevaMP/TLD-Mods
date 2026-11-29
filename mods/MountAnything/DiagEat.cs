using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MountAnything
{
    /// Eating carried food (bug 2026-11-29: the mod's glue on a carried food made its last bite throw, so it was eaten
    /// forever). Test copies only. Every bite is a left click through the game's own code: inputscript.lmbDown for one
    /// call of fpscontroller.usePickedUpStuff, which runs survival.Eat(edible.Eat(...)).
    ///  -madiag eat:      new game; carries every bite-by-bite food that is used up at the end and eats it: each bite
    ///                    must not throw and must add food, and the food must be gone after its last bite. Then a bread
    ///                    that was mounted and taken off again (the game's Attach made its rbStore) the same way.
    ///  -madiag eathost / eatjoin (two games, RevaMP IP join 127.0.0.1:27070): the host eats a poop up, the joiner must
    ///                    see it and then see it gone; the joiner eats a bread up, the host must see it and see it gone.
    internal static partial class Diag
    {
        private static readonly List<string> _eatNames = new List<string>();
        private const string MountedFirst = "mounted:";
        private static tosaveitemscript _food;
        private static string _foodName;
        private static int _bites, _bitesMax, _baseA, _baseB;

        /// One left click on the carried item, the game's way. Null, or what it threw.
        private static string Bite()
        {
            var pl = Pl; var inp = inputscript.i;
            bool locked = mainscript.s.crsrLocked;
            mainscript.s.crsrLocked = true;
            inp.lmbDown = true;
            try { pl.usePickedUpStuff(pl.pickedUp, hand: false); return null; }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
            finally { inp.lmbDown = false; mainscript.s.crsrLocked = locked; }
        }

        private static void CheckCarried(tosaveitemscript food, string who)
        {
            var at = food != null ? food.attachable : null;   // ours (PrepareHeld), or the game's own (a sausage)
            Check(food != null && Pl.pickedUp == food.P, who + Norm(food != null ? food.name : "?") + ": carried");
            Check(at != null && !at.attached, who + Norm(food != null ? food.name : "?") + ": carried with glue (" + (at == null ? "none" : Mounting.Added.Contains(at) ? "ours" : "the game's") + ")");
        }

        private static void StartEat(tosaveitemscript food)
        {
            _food = food; _foodName = Norm(food.name); _bites = 0;
            var e = food.P.edible;
            _bitesMax = (e.moreParts ? e.moreFoodParts.Length : e.parts.Length) + 2;
        }

        /// One bite (the game destroys the food at the end of the frame of its last bite). Null while eating; when done,
        /// "gone" or why not.
        private static string EatTick(string who)
        {
            var pl = Pl;
            if (_food == null)
            {
                Check(pl.pickedUp == null, who + _foodName + " gone after " + _bites + " bites, hands empty");
                return "gone";
            }
            if (_bites >= _bitesMax)
            {
                Check(false, who + _foodName + ": still there after " + _bites + " bites (index " + _food.P.edible.index + " of " + (_bitesMax - 2) + ") - eaten forever");
                if (pl.pickedUp != null) pl.Drop();
                UnityEngine.Object.Destroy(_food.gameObject);
                return "forever";
            }
            if (pl.pickedUp == null || pl.pickedUp != _food.P) { Check(false, who + _foodName + ": not in the hands any more"); return "dropped"; }
            var s = pl.survival;
            s.food = 0f; s.toEat = 0f; s.shit = 0f; s.toShit = 0f;
            _bites++;
            var err = Bite();
            float after = s.food + s.toEat;
            Check(err == null && after > 0f, who + _foodName + " bite " + _bites + ": " + (err != null ? "threw " + err : "food 0 -> " + after.ToString("F3")));
            return null;
        }

        private static int CountNear(string prefab) => UnityEngine.Object.FindObjectsOfType<tosaveitemscript>().Count(t => t != null && Norm(t.name) == prefab);

        // ------------------------------------------------------------------ one game

        private static float EatStep()
        {
            var pl = Pl;
            switch (_step)
            {
                case 0:
                {
                    var all = itemdatabase.s.items.Where(x => x != null).Select(x => new { g = x, e = x.GetComponentInChildren<ediblescript>(true) })
                        .Where(x => x.e != null && !x.e.isSmoke && !x.e.continous && x.e.destroyOnEnd).ToList();
                    Write("bite-by-bite foods used up at the end: " + string.Join(", ", all.Select(x => x.g.name + "(" + (x.e.moreParts ? x.e.moreFoodParts.Length : x.e.parts.Length) + ")").ToArray()));
                    foreach (var x in all) _eatNames.Add(x.g.name);   // Turd (poop), Zsemle and Kiflike (bread), ...
                    _eatNames.Add(MountedFirst + "Zsemle");
                    Write("eating: " + string.Join(", ", _eatNames.ToArray()));
                    _step = 1; return 0.5f;
                }
                case 1:   // the next food: spawn, pick up
                {
                    if (_eatNames.Count == 0) return -1f;
                    var name = _eatNames[0]; _eatNames.RemoveAt(0);
                    bool mountFirst = name.StartsWith(MountedFirst);
                    if (pl.pickedUp != null) pl.Drop();
                    _food = Spawn(mountFirst ? name.Substring(MountedFirst.Length) : name);
                    if (_food == null) return 0.2f;
                    Hold(_food);
                    _step = mountFirst ? 10 : 2; return 1f;
                }
                case 2:
                    CheckCarried(_food, "");
                    StartEat(_food);
                    _step = 3; return 0.2f;
                case 3:
                    if (EatTick("") == null) return 0.3f;
                    _step = 1; return 0.5f;

                case 10:   // mounted first: carried with our glue, mounted on a point in the air where it is (the game's Attach)
                {
                    var at = _food.attachable;
                    Check(at != null && Mounting.Added.Contains(at), "mounted first: " + Norm(_food.name) + " carried with our glue");
                    if (at == null) { _step = 1; return 0.5f; }
                    var t = _food.transform;
                    pl.Drop();
                    at.Attach(at.NewPoint(null, t.position, t.rotation));
                    _step = 11; return 1.5f;
                }
                case 11:
                {
                    var at = _food.attachable;
                    Check(at != null && at.attached && at.rbStore != null, "mounted first: " + Norm(_food.name) + " mounted (attached " + (at != null && at.attached) + ", rbStore " + (at != null && at.rbStore != null) + ")");
                    Hold(_food);   // the game's pickup takes it off (pickupable.Pick: Detach)
                    _step = 12; return 1f;
                }
                case 12:
                    Check(_food.attachable != null && !_food.attachable.attached, "mounted first: taken off by picking it up");
                    CheckCarried(_food, "mounted first: ");
                    StartEat(_food);
                    _step = 13; return 0.2f;
                case 13:
                    if (EatTick("mounted first: ") == null) return 0.3f;
                    _step = 1; return 0.5f;
            }
            return -1f;
        }

        // ------------------------------------------------------------------ two games

        private static float Await(string who, string prefix, int seconds, string what, int next)
        {
            if (FindEvent(who, prefix) != null) { _step = next; _wait = 0; return 0.5f; }
            if (++_wait > seconds) { Check(false, what + ": waited " + seconds + " s"); return -1f; }
            return 1f;
        }

        /// Polls once a second until `prefab` near this player numbers `want` (true when done, passed or not).
        private static bool CountIs(string prefab, int want, int seconds, string what)
        {
            int n = CountNear(prefab);
            if (n == want) { Check(true, what + " (" + prefab + " here: " + n + ", after " + _wait + " s)"); _wait = 0; return true; }
            if (++_wait > seconds) { Check(false, what + " (" + prefab + " here: " + n + ", want " + want + ", waited " + seconds + " s)"); _wait = 0; return true; }
            return false;
        }

        private static float EatHostStep()
        {
            var pl = Pl;
            switch (_step)
            {
                case 0:
                    if (System.IO.Directory.Exists(Shared)) foreach (var f in System.IO.Directory.GetFiles(Shared)) System.IO.File.Delete(f);
                    System.IO.Directory.CreateDirectory(Shared);
                    Write("hosting: " + Mp("Host", 27070, ""));
                    Event("host", "hosting");
                    _step = 1; _wait = 0; return 1f;
                case 1:   // a player joins
                {
                    var s = MpStatus();
                    if (!s.Contains("\"remotePlayers\":0") && s.Contains("\"remotePlayers\":")) { Write("a player joined"); _step = 2; return 40f; }
                    if (++_wait > 300) { Check(false, "nobody joined in 5 minutes"); return -1f; }
                    return 1f;
                }
                case 2:
                    _baseA = CountNear("Turd"); _baseB = CountNear("Zsemle");
                    Write("host: Turd here " + _baseA + ", Zsemle " + _baseB);
                    Event("host", "base");
                    _step = 3; _wait = 0; return 1f;
                case 3:
                {
                    float w = Await("join", "base", 120, "the joiner's counts", 4);
                    if (_step != 4) return w;
                    if (pl.pickedUp != null) pl.Drop();
                    _food = Spawn("Turd");
                    if (_food == null) return -1f;
                    Hold(_food);
                    return 1.5f;
                }
                case 4:
                    CheckCarried(_food, "host: ");
                    Event("host", "spawned");
                    _step = 5; _wait = 0; return 1f;
                case 5:
                {
                    float w = Await("join", "seen", 90, "the joiner seeing the host's poop", 6);
                    if (_step != 6) return w;
                    StartEat(_food);
                    return 0.3f;
                }
                case 6:
                    if (EatTick("host: ") == null) return 0.3f;
                    Event("host", "eaten");
                    _step = 7; _wait = 0; return 1f;
                case 7: return Await("join", "checked", 60, "the joiner checking the poop is gone", 8);
                case 8: return Await("join", "spawned", 90, "the joiner's bread", 9);
                case 9:
                    if (!CountIs("Zsemle", _baseB + 1, 60, "host sees the joiner's carried bread")) return 1f;
                    Event("host", "seen2");
                    _step = 10; _wait = 0; return 1f;
                case 10: return Await("join", "eaten", 120, "the joiner eating the bread", 11);
                case 11:
                    if (!CountIs("Zsemle", _baseB, 30, "the joiner's eaten bread is gone on the host")) return 1f;
                    Event("host", "done");
                    _step = 12; return 5f;
            }
            return -1f;
        }

        private static float EatJoinStep()
        {
            var pl = Pl;
            switch (_step)
            {
                case 0:
                {
                    float w = Await("host", "base", 300, "the host's counts", 1);
                    if (_step != 1) return w;
                    _baseA = CountNear("Turd"); _baseB = CountNear("Zsemle");
                    Write("joiner: Turd here " + _baseA + ", Zsemle " + _baseB);
                    Event("join", "base");
                    return 1f;
                }
                case 1: return Await("host", "spawned", 120, "the host's poop", 2);
                case 2:
                    if (!CountIs("Turd", _baseA + 1, 60, "joiner sees the host's carried poop")) return 1f;
                    Event("join", "seen");
                    _step = 3; _wait = 0; return 1f;
                case 3: return Await("host", "eaten", 120, "the host eating the poop", 4);
                case 4:
                    if (!CountIs("Turd", _baseA, 30, "the host's eaten poop is gone on the joiner")) return 1f;
                    Event("join", "checked");
                    if (pl.pickedUp != null) pl.Drop();
                    _food = Spawn("Zsemle");
                    if (_food == null) return -1f;
                    Hold(_food);
                    _step = 5; return 1.5f;
                case 5:
                    CheckCarried(_food, "joiner: ");
                    Event("join", "spawned");
                    _step = 6; _wait = 0; return 1f;
                case 6:
                {
                    float w = Await("host", "seen2", 90, "the host seeing the joiner's bread", 7);
                    if (_step != 7) return w;
                    StartEat(_food);
                    return 0.3f;
                }
                case 7:
                    if (EatTick("joiner: ") == null) return 0.3f;
                    Event("join", "eaten");
                    _step = 8; _wait = 0; return 1f;
                case 8:
                {
                    float w = Await("host", "done", 60, "the host checking the bread is gone", 9);
                    return _step == 9 ? 3f : w;
                }
            }
            return -1f;
        }
    }
}
