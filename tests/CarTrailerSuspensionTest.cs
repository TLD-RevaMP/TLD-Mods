#pragma warning disable CS8981
using System;
using CarTrailer;

// The Car Trailer's suspension sums (SuspensionMath): springs that follow the load, dampers with them, and wheel mounts
// whose top stays under the bed's floor. Numbers from the 2026-12-20 test save: Car 11 (1467 kg) tied on the trailer.
static class CarTrailerSuspensionTest
{
    static int checks;
    static void Check(bool ok, string why) { checks++; if (!ok) throw new Exception("FAIL: " + why); }
    const float Spring = 40000f, Damper = 3500f, Max = 250000f, Sag = 0.06f, Floor = 0.79f, Under = 0.06f;

    static int Main()
    {
        // an empty trailer (about 550 kg, some of it on the hitch): the springs it always had
        Check(SuspensionMath.SpringFor(4700f, 4, Sag, Spring, Max) == Spring, "empty trailer keeps its spring");
        Check(SuspensionMath.SpringFor(0f, 4, Sag, Spring, Max) == Spring, "lifted (no load) keeps its spring");
        Check(SuspensionMath.SpringFor(1000f, 0, Sag, Spring, Max) == Spring, "no wheels: the trailer's spring");
        // Car 11 on it, on a flat road: 17.8 kN on the wheels -> about 74 kN/m, the sag 6 cm
        float k = SuspensionMath.SpringFor(17800f, 4, Sag, Spring, Max);
        Check(Math.Abs(k - 74167f) < 100f, "loaded spring " + k);
        Check(Math.Abs(17800f / 4 / k - Sag) < 0.001f, "loaded sag stays at SagM");
        Check(SuspensionMath.SpringFor(1e7f, 4, Sag, Spring, Max) == Max, "capped");
        // dampers scale with the springs (the same damping ratio for a body as much heavier as the spring is stiffer)
        Check(SuspensionMath.DamperFor(Spring, Spring, Damper) == Damper, "base damper");
        Check(Math.Abs(SuspensionMath.DamperFor(2f * Spring, Spring, Damper) - 2f * Damper) < 0.01f, "damper doubles with the spring");
        // the wheel's top at full compression stays under the floor for the trailer's own tyre and a bigger one
        foreach (float r in new[] { 0.3f, 0.34f, 0.38f })
        {
            float m = SuspensionMath.MountY(Floor, Under, r);
            Check(m + r <= Floor - Under + 1e-5f, "top under the floor for radius " + r);
        }
        // the game trailer's mount put the top 2 cm above the floor (0.509 + 0.3 = 0.809): what blinded the wheel
        Check(0.509f + 0.3f > Floor, "the old top was above the floor");
        // the travel keeps the lowest point; never below its minimum
        float mount = SuspensionMath.MountY(Floor, Under, 0.3f);
        Check(Math.Abs(SuspensionMath.Travel(mount, 0.099f, 0.1f) - (mount - 0.099f)) < 1e-5f, "travel keeps the lowest point");
        Check(SuspensionMath.Travel(0.2f, 0.15f, 0.1f) == 0.1f, "travel has a minimum");
        // car tie-down: freeze only after ~1 s in the bed area, not driven, slower than 0.3 m/s relative to it
        Check(TieDownMath.CanFreeze(0.25f, false, 1.0f), "slow, not driven, 1 s in the area freezes");
        Check(!TieDownMath.CanFreeze(0.25f, false, 0.9f), "less than 1 s does not freeze yet");
        Check(!TieDownMath.CanFreeze(0.35f, false, 2f), "faster than 0.3 m/s relative does not freeze");
        Check(!TieDownMath.CanFreeze(0.1f, true, 5f), "a driven car does not freeze");
        Check(TieDownMath.InBox(0f, 0f, 0f, 0.85f, 0.36f, 2.48f), "bed area centre is inside");
        Check(!TieDownMath.InBox(1.2f, 0f, 0f, 0.85f, 0.36f, 2.48f), "1.2 m out is outside");
        // the frozen car's mass and centre of mass join the trailer's: 550 kg at y 0.49 + 1467 kg at y 1.4
        Check(Math.Abs(TieDownMath.CombinedMass(550f, 1467f) - 2017f) < 1e-3f, "combined mass");
        float cy = TieDownMath.CombinedCenter(550f, 0.49f, 1467f, 1.4f);
        Check(Math.Abs(cy - 1.1518f) < 0.002f, "combined com y " + cy);
        Check(TieDownMath.CombinedCenter(0f, 0.49f, 0f, 1.4f) == 0.49f, "no mass keeps the base com");
        // sway damper: full below 12 deg roll, half at 16, off from 20
        Check(SwayMath.RollScale(0f) == 1f && SwayMath.RollScale(-12f) == 1f, "full sway damping upright or 12 deg");
        Check(Math.Abs(SwayMath.RollScale(16f) - 0.5f) < 1e-4f, "half at 16 deg");
        Check(SwayMath.RollScale(20f) == 0f && SwayMath.RollScale(35f) == 0f, "off from 20 deg");
        // ramp: a longer ramp at a gentler angle keeps a rise
        Check(Math.Abs(RampMath.Rise(1f, 30f) - 0.5f) < 1e-4f, "rise of a 1 m ramp at 30 deg");
        Check(Math.Abs(RampMath.LengthForRise(0.5f, 30f) - 1f) < 1e-4f, "length for a 0.5 m rise at 30 deg");
        Check(Math.Abs(RampMath.AngleForLength(0.4f, 1.2f) - 19.47f) < 0.05f, "angle for 0.4 m rise over 1.2 m");
        Check(Math.Abs(RampMath.AngleDegrees(0.4f, 1.1f) - 19.98f) < 0.05f, "angle from rise and run");
        // ramp travel: the 2.25 m ramp with its hinge 0.6 m up reaches flat ground at ~105.5 deg; a slope behind the
        // tail needs much more travel (the old 105.5 deg stop failed on a tilted trailer / uneven ground)
        float flat = RampMath.OpenAngleForGround(0.6f, 2.25f, 0f);
        Check(Math.Abs(flat - 105.47f) < 0.1f, "flat ground open angle " + flat);
        float down20 = RampMath.OpenAngleForGround(0.6f, 2.25f, 20f);
        Check(Math.Abs(down20 - 124.52f) < 0.1f, "20 deg downhill open angle " + down20);
        Check(down20 > 105.5f && down20 < 160f, "20 deg slope needs more than the old 105.5 deg limit");
        float down30 = RampMath.OpenAngleForGround(0.6f, 2.25f, 30f);
        Check(Math.Abs(down30 - 133.35f) < 0.1f, "30 deg downhill open angle " + down30);
        Check(RampMath.OpenAngleForGround(0.6f, 2.25f, 35f) < 160f, "35 deg slope still inside the 160 deg travel");
        // the ground stop ends a pull, and never lifts a ramp that is down already: the tail dips (limit 105.5 -> 101),
        // comes back, and the ramp is still where it was put
        Check(RampMath.MaxOpen(105.5f, 0f, 160f) == 105.5f, "a closed ramp opens to the ground");
        Check(RampMath.MaxOpen(101f, 105.5f, 160f) == 105.5f, "a dip of the tail does not lift an open ramp");
        Check(RampMath.MaxOpen(101f, 95f, 160f) == 101f, "a raised ramp goes down to the ground as it is now");
        Check(RampMath.MaxOpen(160f, 105.5f, 160f) == 160f, "no ground behind: the full travel");
        Check(RampMath.MaxOpen(105.5f, 200f, 160f) == 160f, "never past the travel");
        // a 0.1.x save (open to 120 deg) is under the ground with the longer ramp; a settled trailer is not
        Check(RampMath.IsBuried(2.25f, 120f, 105.5f), "an old save's open ramp is buried");
        Check(!RampMath.IsBuried(2.25f, 105.5f, 104f), "a settled trailer's ramp is not");
        Check(!RampMath.IsBuried(2.25f, 95f, 105.5f), "a ramp above the ground is not");
        Console.WriteLine("Car Trailer suspension: " + checks + " checks passed");
        return 0;
    }
}
