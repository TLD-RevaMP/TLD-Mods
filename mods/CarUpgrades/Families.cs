using System.Collections.Generic;
using System.Linq;

namespace CarUpgrades
{
    /// The car families the chassis parts fit (plan §3.6; decision 11: no bikes, no buses; the IFA and the Countach later).
    /// Coilovers and brake kits fit any car here (their spring and brake force scale from the car's own stock values);
    /// differentials too. A family says which axle its cars drive.
    internal sealed class Family
    {
        public string Key, Name; public int[] Cars; public bool FrontDriven;
    }

    internal static class Families
    {
        // item ids from the game's database (cup dump, 12-19): shell and Full variants of each car
        internal static readonly Family[] All =
        {
            new Family { Key = "lada", Name = "Lada 2101/2102/2105, Škoda 100", Cars = new[] { 153, 154, 15, 16, 98, 99, 1, 2 }, FrontDriven = false },
            new Family { Key = "fury", Name = "Fury", Cars = new[] { 257, 272 }, FrontDriven = false },
            new Family { Key = "beetle", Name = "Beetle", Cars = new[] { 275, 276, 309, 314 }, FrontDriven = false },
            new Family { Key = "golf", Name = "Golf/Caddy, Dacia 1300", Cars = new[] { 222, 223, 243, 244, 122, 123 }, FrontDriven = true },
            new Family { Key = "twostroke", Name = "Wartburg, Barkas, Trabant", Cars = new[] { 337, 338, 356, 357, 29, 30, 94, 95, 371, 372, 388 }, FrontDriven = true },
        };

        internal static Family Of(int carId) => All.FirstOrDefault(f => f.Cars.Contains(carId));
        internal static IEnumerable<int> AllCars => All.SelectMany(f => f.Cars);

        /// The three differentials. Each fits any supported car, at its driven axle (with one kind per car
        /// group most that turned up were for some other car).
        internal const int DiffBaseId = 9503; internal const string DiffTag = "cup.diff";
        internal static IEnumerable<PartDef> DiffDefs()
        {
            const string fits = "any supported car, its driven axle";
            yield return new PartDef { Id = DiffBaseId, Key = "lsd", Name = "Limited-slip differential", Kind = Kind.Lsd, Mass = 14f, Fits = fits };
            yield return new PartDef { Id = DiffBaseId + 1, Key = "locker", Name = "Locking differential", Kind = Kind.Locker, Mass = 15f, Fits = fits };
            yield return new PartDef { Id = DiffBaseId + 2, Key = "switchlocker", Name = "Switchable locking differential", Kind = Kind.SwitchLocker, Mass = 16f, Fits = fits + " (with a diff lock switch)" };
        }
    }
}
