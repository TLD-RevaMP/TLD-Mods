namespace RoadSigns.Core
{
    /// Which wear a sign gets, from what it says: the same for every player and every start (string.GetHashCode isn't).
    public static class Wear
    {
        public static int Seed(string text)
        {
            uint h = 2166136261;
            foreach (char c in text) { h ^= c; h *= 16777619; }
            return (int)(h & 0x7FFFFFFF);
        }
    }
}
