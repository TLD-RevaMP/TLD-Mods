using System;
using System.Collections.Generic;
using HeadUnit;

/// The far map's ways back to the main road (MapLoops): which side roads are marked.
public static class HeadUnitMapLoopsTest
{
    static int checks, fails;
    static void Check(bool ok, string what) { checks++; if (!ok) fails++; Console.WriteLine((ok ? "PASS " : "FAIL ") + what); }

    static MapLoops.Link L(long a, long b, double len, bool main = false) => new MapLoops.Link { A = a, B = b, Length = len, Main = main };

    public static int Main()
    {
        // the main road 1-2-3-4 (5 km each); a shortcut 1-10-3; a dead end 2-20; a road away 4-30-31;
        // a long way 1-40-4 of 70 km; a loop back to the same dot 3-50-51-3
        var links = new List<MapLoops.Link>
        {
            L(1, 2, 5000, true), L(2, 3, 5000, true), L(3, 4, 5000, true),
            L(1, 10, 4000), L(10, 3, 4000),            // 3, 4: shortcut
            L(2, 20, 3000),                            // 5: dead end
            L(4, 30, 3000), L(30, 31, 3000),           // 6, 7: away
            L(1, 40, 35000), L(40, 4, 35000),          // 8, 9: too long
            L(3, 50, 2000), L(50, 51, 2000), L(51, 3, 2000), // 10-12: back to the same dot
            L(10, 60, 1000), L(60, 3, 1000),           // 13, 14: a second way from 10 to 3 (shorter)
        };
        var on = MapLoops.Mark(links, 60000);
        Check(!on[0] && !on[1] && !on[2], "main links are never marked (drawn as the main road)");
        Check(on[3], "the shortcut's first link is on a way back");
        Check(on[13] && on[14] && !on[4], "of two ways from the junction, the shorter one is marked");
        Check(!on[5], "a dead end isn't");
        Check(!on[6] && !on[7], "a road that only leads away isn't");
        Check(!on[8] && !on[9], "a way back longer than the limit isn't");
        Check(!on[10] && !on[11] && !on[12], "a round trip back to the same dot isn't");
        var on2 = MapLoops.Mark(links, 80000);
        Check(on2[8] && on2[9], "with a longer limit the long way is");
        Check(MapLoops.Mark(new List<MapLoops.Link>(), 1000).Length == 0, "no links: nothing");
        Console.WriteLine($"Head Unit map loops: {checks - fails} of {checks} checks passed");
        return fails == 0 ? 0 : 1;
    }
}
