using UnityEngine;

namespace LamborghiniFixes
{
    /// Measured numbers, all in the car's own space (metres; +z forward, +y up, +x right). They come from Car 11's
    /// body as the game draws it, measured in game (a height map of its meshes against its colliders), not from any
    /// file of the game.
    internal static class Data
    {
        internal struct Box { public Vector3 Center, Size; public Box(float cx, float cy, float cz, float sx, float sy, float sz) { Center = new Vector3(cx, cy, cz); Size = new Vector3(sx, sy, sz); } }

        internal struct MountBox
        {
            public string Mount; public Vector3 Center, Euler, Size;
            public MountBox(string mount, Vector3 center, Vector3 euler, Vector3 size) { Mount = mount; Center = center; Euler = euler; Size = size; }
        }

        // The body's top surface where Car11full has no collider under it: measured with RevaMP's dev probe (a height
        // map of the body's meshes by sliced orthographic renders, against the car's own Default/Glass colliders by rays,
        // 2.5 cm cells), merged on a 5 cm grid into runs whose tops differ by at most 3 cm. The nose and the rear quarters
        // are filled down to the colliders under them (at most 45 cm); the cabin and the wing get a 4 cm skin; the
        // middle of the louvred engine cover (|x| <= 0.52, z -0.95..-0.35) is left open so the engine stays reachable,
        // and the engine bay storage sits there. 0.2.0 took out the 0.1.0 boxes that followed the doors (their glass
        // and inner trim: the doors carry their own colliders now, DoorGlass) and the console (the tunnel replaces it).
        // The rear deck was measured again without the rear wing (the wing has its own boxes, WingBoxes): it slopes
        // down to the tail, so a flat box over it stood up to 16 cm proud on a car without the wing.
        internal static readonly Box[] BodyBoxes =
        {
            new Box(-1.000f, 0.270f, 1.151f, 0.100f, 0.140f, 0.050f),
            new Box(-0.925f, -0.020f, -1.300f, 0.050f, 0.060f, 0.050f),
            new Box(-0.925f, 0.055f, -1.250f, 0.050f, 0.150f, 0.050f),
            new Box(-0.925f, -0.125f, -0.975f, 0.050f, 0.690f, 0.501f),
            new Box(-0.925f, -0.015f, -0.475f, 0.050f, 0.470f, 0.200f),
            new Box(-0.925f, -0.035f, -0.299f, 0.050f, 0.450f, 0.050f),
            new Box(-0.925f, -0.060f, -0.100f, 0.050f, 0.480f, 0.250f),
            new Box(-0.925f, 0.234f, 1.151f, 0.050f, 0.132f, 0.050f),
            new Box(-0.925f, -0.010f, 1.375f, 0.050f, 0.120f, 0.200f),
            new Box(-0.925f, 0.000f, 1.526f, 0.050f, 0.040f, 0.100f),
            new Box(-0.900f, 0.060f, -0.649f, 0.100f, 0.380f, 0.150f),
            new Box(-0.851f, -0.020f, -0.350f, 0.200f, 0.500f, 0.050f),
            new Box(-0.826f, -0.045f, -0.249f, 0.250f, 0.530f, 0.050f),
            new Box(-0.875f, 0.010f, -1.575f, 0.050f, 0.400f, 0.300f),
            new Box(-0.875f, 0.155f, -1.151f, 0.050f, 0.190f, 0.050f),
            new Box(-0.875f, 0.125f, -0.775f, 0.050f, 0.270f, 0.100f),
            new Box(-0.875f, -0.005f, -0.299f, 0.050f, 0.470f, 0.050f),
            new Box(-0.875f, -0.015f, -0.175f, 0.050f, 0.470f, 0.100f),
            new Box(-0.875f, 0.204f, 1.151f, 0.050f, 0.072f, 0.050f),
            new Box(-0.875f, -0.230f, 2.026f, 0.050f, 0.200f, 0.100f),
            new Box(-0.850f, 0.170f, -1.075f, 0.100f, 0.200f, 0.100f),
            new Box(-0.850f, 0.160f, -0.849f, 0.100f, 0.260f, 0.050f),
            new Box(-0.850f, 0.055f, -0.475f, 0.100f, 0.610f, 0.200f),
            new Box(-0.850f, -0.050f, -0.050f, 0.100f, 0.560f, 0.150f),
            new Box(-0.826f, 0.015f, -1.300f, 0.150f, 0.490f, 0.250f),
            new Box(-0.826f, 0.160f, -0.950f, 0.150f, 0.240f, 0.150f),
            new Box(-0.826f, 0.060f, 1.375f, 0.150f, 0.180f, 0.200f),
            new Box(-0.826f, 0.065f, 1.575f, 0.150f, 0.090f, 0.200f),
            new Box(-0.826f, 0.025f, 1.725f, 0.150f, 0.090f, 0.100f),
            new Box(-0.826f, -0.045f, 1.825f, 0.150f, 0.170f, 0.100f),
            new Box(-0.654f, -0.210f, 1.925f, 0.492f, 0.440f, 0.100f),
            new Box(0.654f, -0.210f, 1.925f, 0.492f, 0.440f, 0.100f),
            new Box(-0.825f, -0.225f, 2.200f, 0.050f, 0.170f, 0.050f),
            new Box(-0.800f, 0.195f, -1.151f, 0.100f, 0.170f, 0.050f),
            new Box(-0.800f, 0.190f, -0.800f, 0.100f, 0.280f, 0.050f),
            new Box(-0.800f, 0.165f, -0.599f, 0.100f, 0.390f, 0.050f),
            new Box(-0.800f, -0.045f, -0.299f, 0.100f, 0.490f, 0.050f),
            new Box(-0.800f, -0.090f, -0.200f, 0.100f, 0.480f, 0.050f),
            new Box(-0.800f, 0.010f, 0.051f, 0.100f, 0.480f, 0.050f),
            new Box(-0.775f, 0.185f, -0.700f, 0.150f, 0.370f, 0.150f),
            new Box(-0.775f, -0.080f, -0.150f, 0.150f, 0.520f, 0.050f),
            new Box(-0.775f, 0.055f, 1.250f, 0.150f, 0.210f, 0.050f),
            new Box(-0.632f, -0.225f, 2.000f, 0.435f, 0.370f, 0.050f),
            new Box(-0.639f, -0.245f, 2.101f, 0.422f, 0.330f, 0.050f),
            new Box(-0.642f, -0.265f, 2.151f, 0.415f, 0.310f, 0.050f),
            new Box(-0.636f, -0.235f, 2.050f, 0.429f, 0.350f, 0.050f),
            new Box(0.636f, -0.235f, 2.050f, 0.429f, 0.350f, 0.050f),
            new Box(-0.776f, 0.215f, -1.075f, 0.050f, 0.130f, 0.100f),
            new Box(-0.751f, 0.215f, -0.849f, 0.100f, 0.210f, 0.050f),
            new Box(-0.751f, 0.190f, -0.550f, 0.100f, 0.380f, 0.050f),
            new Box(-0.751f, 0.125f, -0.100f, 0.100f, 0.070f, 0.050f),
            new Box(-0.751f, 0.255f, -0.025f, 0.100f, 0.070f, 0.100f),
            new Box(-0.726f, 0.085f, -0.449f, 0.150f, 0.650f, 0.150f),
            new Box(-0.651f, -0.305f, 2.200f, 0.300f, 0.230f, 0.050f),
            new Box(-0.628f, -0.290f, 2.276f, 0.346f, 0.260f, 0.100f),
            new Box(0.628f, -0.290f, 2.276f, 0.346f, 0.260f, 0.100f),
            new Box(-0.634f, -0.300f, 2.376f, 0.332f, 0.200f, 0.100f),
            new Box(0.634f, -0.300f, 2.376f, 0.332f, 0.200f, 0.100f),
            new Box(-0.726f, 0.160f, -0.200f, 0.050f, 0.040f, 0.050f),
            new Box(-0.726f, 0.270f, 0.051f, 0.050f, 0.040f, 0.050f),
            new Box(-0.726f, 0.140f, 1.300f, 0.050f, 0.040f, 0.050f),
            new Box(-0.701f, 0.005f, -0.325f, 0.100f, 0.510f, 0.100f),
            new Box(-0.675f, 0.240f, -0.800f, 0.150f, 0.260f, 0.050f),
            new Box(-0.675f, 0.220f, -0.599f, 0.150f, 0.380f, 0.050f),
            new Box(-0.675f, 0.047f, -1.401f, 0.050f, 0.426f, 0.050f),
            new Box(-0.675f, 0.230f, -0.249f, 0.050f, 0.040f, 0.050f),
            new Box(-0.650f, 0.245f, -1.101f, 0.100f, 0.150f, 0.050f),
            new Box(-0.650f, 0.230f, -0.725f, 0.100f, 0.320f, 0.100f),
            new Box(-0.650f, 0.205f, -0.150f, 0.100f, 0.090f, 0.150f),
            new Box(-0.650f, 0.325f, -0.050f, 0.100f, 0.070f, 0.050f),
            new Box(-0.625f, 0.225f, -1.225f, 0.150f, 0.170f, 0.100f),
            new Box(-0.625f, 0.245f, -1.050f, 0.150f, 0.170f, 0.050f),
            new Box(-0.625f, 0.030f, 1.750f, 0.150f, 0.040f, 0.050f),
            new Box(-0.601f, 0.195f, -1.351f, 0.200f, 0.210f, 0.050f),
            new Box(-0.601f, 0.245f, -0.925f, 0.200f, 0.250f, 0.201f),
            new Box(-0.601f, 0.235f, -0.649f, 0.200f, 0.350f, 0.050f),
            new Box(-0.601f, 0.220f, -0.550f, 0.200f, 0.420f, 0.050f),
            new Box(-0.550f, 0.215f, -1.300f, 0.300f, 0.190f, 0.050f),
            new Box(-0.550f, 0.240f, -1.151f, 0.300f, 0.180f, 0.050f),
            new Box(-0.548f, -0.195f, 1.825f, 0.306f, 0.470f, 0.100f),
            new Box(0.548f, -0.195f, 1.825f, 0.306f, 0.470f, 0.100f),
            new Box(-0.625f, 0.340f, 0.026f, 0.050f, 0.040f, 0.100f),
            new Box(-0.600f, 0.130f, -0.424f, 0.100f, 0.620f, 0.100f),
            new Box(-0.600f, 0.060f, -0.300f, 0.100f, 0.500f, 0.150f),
            new Box(-0.576f, 0.215f, -0.499f, 0.150f, 0.450f, 0.050f),
            new Box(-0.450f, 0.140f, 1.151f, 0.400f, 0.040f, 0.150f),
            new Box(-0.575f, 0.255f, -0.175f, 0.050f, 0.050f, 0.100f),
            new Box(-0.575f, 0.220f, -0.100f, 0.050f, 0.040f, 0.050f),
            new Box(-0.575f, -0.095f, 0.226f, 0.050f, 0.070f, 0.200f),
            new Box(-0.550f, 0.240f, -0.750f, 0.100f, 0.340f, 0.150f),
            new Box(-0.550f, 0.225f, -0.599f, 0.100f, 0.390f, 0.050f),
            new Box(-0.550f, 0.385f, 0.001f, 0.100f, 0.070f, 0.150f),
            new Box(-0.500f, 0.255f, -1.101f, 0.200f, 0.170f, 0.050f),
            new Box(-0.425f, 0.140f, 1.050f, 0.350f, 0.040f, 0.050f),
            new Box(-0.526f, 0.130f, -0.424f, 0.050f, 0.520f, 0.100f),
            new Box(-0.501f, 0.410f, -0.125f, 0.100f, 0.060f, 0.100f),
            new Box(-0.476f, 0.235f, -1.225f, 0.150f, 0.190f, 0.100f),
            new Box(-0.476f, 0.255f, -1.050f, 0.150f, 0.190f, 0.050f),
            new Box(-0.476f, 0.145f, -0.299f, 0.150f, 0.570f, 0.050f),
            new Box(-0.451f, 0.145f, -0.350f, 0.200f, 0.570f, 0.050f),
            new Box(-0.451f, 0.210f, -0.249f, 0.200f, 0.460f, 0.050f),
            new Box(-0.426f, 0.405f, -0.200f, 0.250f, 0.070f, 0.050f),
            new Box(0.000f, 0.395f, 0.651f, 1.101f, 0.070f, 0.050f),
            new Box(-0.476f, 0.420f, 0.001f, 0.050f, 0.040f, 0.150f),
            new Box(-0.451f, 0.260f, -0.975f, 0.100f, 0.200f, 0.100f),
            new Box(-0.471f, -0.275f, 2.200f, 0.059f, 0.270f, 0.050f),
            new Box(0.471f, -0.275f, 2.200f, 0.059f, 0.270f, 0.050f),
            new Box(-0.376f, 0.057f, -1.101f, 0.050f, 0.427f, 0.050f),
            new Box(-0.376f, 0.210f, -0.299f, 0.050f, 0.460f, 0.050f),
            new Box(-0.351f, 0.026f, -1.300f, 0.100f, 0.367f, 0.050f),
            new Box(-0.351f, 0.041f, -1.000f, 0.100f, 0.397f, 0.151f),
            new Box(-0.326f, 0.080f, 1.250f, 0.150f, 0.040f, 0.050f),
            new Box(-0.326f, 0.040f, 1.300f, 0.150f, 0.040f, 0.050f),
            new Box(-0.251f, 0.032f, -1.250f, 0.300f, 0.377f, 0.050f),
            new Box(0.000f, 0.046f, -1.175f, 0.801f, 0.407f, 0.100f),
            new Box(0.000f, -0.130f, 1.450f, 0.801f, 0.480f, 0.250f),
            new Box(0.000f, -0.180f, 1.619f, 0.801f, 0.500f, 0.087f),
            new Box(-0.388f, -0.180f, 1.695f, 0.026f, 0.500f, 0.063f),
            new Box(0.388f, -0.180f, 1.695f, 0.026f, 0.500f, 0.063f),
            new Box(0.483f, -0.235f, 2.000f, 0.136f, 0.370f, 0.050f),
            new Box(0.000f, 0.037f, -1.101f, 0.701f, 0.387f, 0.050f),
            new Box(-0.275f, 0.045f, -0.325f, 0.050f, 0.450f, 0.100f),
            new Box(0.000f, 0.260f, -0.200f, 0.601f, 0.040f, 0.050f),
            new Box(0.000f, 0.065f, -1.700f, 0.401f, 0.210f, 0.050f),
            new Box(0.251f, 0.032f, -1.250f, 0.300f, 0.377f, 0.050f),
            new Box(0.275f, 0.045f, -0.325f, 0.050f, 0.450f, 0.100f),
            new Box(0.326f, 0.040f, 1.276f, 0.150f, 0.040f, 0.100f),
            new Box(0.425f, 0.040f, 1.050f, 0.350f, 0.040f, 0.050f),
            new Box(0.450f, 0.040f, 1.151f, 0.400f, 0.040f, 0.150f),
            new Box(0.639f, -0.245f, 2.101f, 0.422f, 0.330f, 0.050f),
            new Box(0.326f, 0.390f, -0.200f, 0.050f, 0.040f, 0.050f),
            new Box(0.351f, 0.026f, -1.300f, 0.100f, 0.367f, 0.050f),
            new Box(0.351f, 0.041f, -1.000f, 0.100f, 0.397f, 0.151f),
            new Box(0.376f, 0.057f, -1.101f, 0.050f, 0.427f, 0.050f),
            new Box(0.425f, 0.205f, -0.299f, 0.150f, 0.470f, 0.050f),
            new Box(0.451f, 0.145f, -0.350f, 0.200f, 0.570f, 0.050f),
            new Box(0.451f, 0.210f, -0.225f, 0.200f, 0.460f, 0.100f),
            new Box(0.500f, 0.235f, -1.225f, 0.200f, 0.190f, 0.100f),
            new Box(0.525f, 0.255f, -1.025f, 0.250f, 0.210f, 0.201f),
            new Box(0.550f, 0.215f, -1.300f, 0.300f, 0.190f, 0.050f),
            new Box(0.550f, 0.250f, -1.151f, 0.300f, 0.160f, 0.050f),
            new Box(0.650f, -0.265f, 2.151f, 0.400f, 0.310f, 0.050f),
            new Box(0.526f, 0.135f, -0.449f, 0.050f, 0.530f, 0.150f),
            new Box(0.526f, 0.135f, -0.299f, 0.050f, 0.550f, 0.050f),
            new Box(0.576f, 0.235f, -0.750f, 0.150f, 0.330f, 0.150f),
            new Box(0.601f, 0.195f, -1.351f, 0.200f, 0.210f, 0.050f),
            new Box(0.601f, 0.245f, -0.874f, 0.200f, 0.250f, 0.100f),
            new Box(0.601f, 0.235f, -0.649f, 0.200f, 0.350f, 0.050f),
            new Box(0.626f, 0.220f, -0.575f, 0.250f, 0.420f, 0.100f),
            new Box(0.651f, -0.305f, 2.200f, 0.300f, 0.230f, 0.050f),
            new Box(0.575f, 0.255f, -0.175f, 0.050f, 0.050f, 0.100f),
            new Box(0.575f, 0.370f, 0.001f, 0.050f, 0.040f, 0.150f),
            new Box(0.575f, -0.095f, 0.226f, 0.050f, 0.070f, 0.200f),
            new Box(0.600f, 0.130f, -0.449f, 0.100f, 0.620f, 0.150f),
            new Box(0.600f, 0.060f, -0.300f, 0.100f, 0.500f, 0.150f),
            new Box(0.600f, 0.210f, -0.100f, 0.100f, 0.060f, 0.050f),
            new Box(0.625f, 0.030f, 1.750f, 0.150f, 0.040f, 0.050f),
            new Box(0.700f, -0.220f, 2.000f, 0.300f, 0.360f, 0.050f),
            new Box(0.625f, 0.340f, 0.026f, 0.050f, 0.040f, 0.100f),
            new Box(0.650f, 0.220f, -1.225f, 0.100f, 0.160f, 0.100f),
            new Box(0.650f, 0.210f, -0.175f, 0.100f, 0.080f, 0.100f),
            new Box(0.650f, 0.325f, -0.050f, 0.100f, 0.070f, 0.050f),
            new Box(0.675f, 0.047f, -1.401f, 0.050f, 0.426f, 0.050f),
            new Box(0.675f, 0.235f, -1.025f, 0.050f, 0.170f, 0.201f),
            new Box(0.675f, 0.180f, -0.100f, 0.050f, 0.040f, 0.050f),
            new Box(0.701f, 0.230f, -0.750f, 0.100f, 0.280f, 0.050f),
            new Box(0.701f, 0.005f, -0.300f, 0.100f, 0.510f, 0.150f),
            new Box(0.726f, 0.230f, -0.800f, 0.150f, 0.260f, 0.050f),
            new Box(0.726f, 0.215f, -0.700f, 0.150f, 0.310f, 0.050f),
            new Box(0.726f, 0.085f, -0.449f, 0.150f, 0.650f, 0.150f),
            new Box(0.726f, 0.160f, -0.150f, 0.050f, 0.040f, 0.050f),
            new Box(0.726f, 0.270f, 0.051f, 0.050f, 0.040f, 0.050f),
            new Box(0.751f, 0.215f, -0.849f, 0.100f, 0.210f, 0.050f),
            new Box(0.751f, 0.145f, -0.200f, 0.100f, 0.070f, 0.050f),
            new Box(0.751f, 0.255f, -0.025f, 0.100f, 0.070f, 0.100f),
            new Box(0.775f, 0.185f, -0.649f, 0.150f, 0.370f, 0.050f),
            new Box(0.775f, -0.070f, -0.100f, 0.150f, 0.520f, 0.050f),
            new Box(0.775f, 0.102f, 1.276f, 0.150f, 0.137f, 0.100f),
            new Box(0.800f, 0.195f, -1.101f, 0.100f, 0.170f, 0.150f),
            new Box(0.800f, 0.185f, -0.750f, 0.100f, 0.290f, 0.050f),
            new Box(0.800f, 0.130f, -0.575f, 0.100f, 0.480f, 0.100f),
            new Box(0.800f, -0.090f, -0.150f, 0.100f, 0.500f, 0.050f),
            new Box(0.800f, 0.010f, 0.051f, 0.100f, 0.480f, 0.050f),
            new Box(0.826f, 0.015f, -1.300f, 0.150f, 0.490f, 0.250f),
            new Box(0.826f, 0.160f, -0.950f, 0.150f, 0.240f, 0.150f),
            new Box(0.826f, 0.065f, 1.450f, 0.150f, 0.130f, 0.250f),
            new Box(0.826f, 0.035f, 1.675f, 0.150f, 0.110f, 0.200f),
            new Box(0.826f, -0.045f, 1.825f, 0.150f, 0.170f, 0.100f),
            new Box(0.851f, -0.040f, -0.300f, 0.200f, 0.540f, 0.150f),
            new Box(0.825f, 0.180f, -0.800f, 0.050f, 0.260f, 0.050f),
            new Box(0.825f, 0.175f, -0.700f, 0.050f, 0.310f, 0.050f),
            new Box(0.825f, -0.100f, -0.200f, 0.050f, 0.460f, 0.050f),
            new Box(0.825f, -0.225f, 2.200f, 0.050f, 0.170f, 0.050f),
            new Box(0.850f, 0.160f, -0.849f, 0.100f, 0.260f, 0.050f),
            new Box(0.850f, 0.055f, -0.449f, 0.100f, 0.610f, 0.150f),
            new Box(0.850f, -0.040f, -0.025f, 0.100f, 0.540f, 0.100f),
            new Box(0.875f, 0.010f, -1.575f, 0.050f, 0.400f, 0.300f),
            new Box(0.875f, 0.155f, -1.101f, 0.050f, 0.190f, 0.150f),
            new Box(0.875f, 0.115f, -0.750f, 0.050f, 0.290f, 0.150f),
            new Box(0.875f, 0.105f, -0.550f, 0.050f, 0.450f, 0.050f),
            new Box(0.875f, -0.015f, -0.200f, 0.050f, 0.470f, 0.050f),
            new Box(0.875f, -0.025f, -0.100f, 0.050f, 0.470f, 0.050f),
            new Box(0.875f, 0.203f, 1.151f, 0.050f, 0.075f, 0.050f),
            new Box(0.875f, 0.045f, 1.300f, 0.050f, 0.150f, 0.050f),
            new Box(0.875f, -0.230f, 2.026f, 0.050f, 0.200f, 0.100f),
            new Box(0.900f, 0.060f, -0.624f, 0.100f, 0.380f, 0.100f),
            new Box(0.900f, -0.035f, -0.150f, 0.100f, 0.490f, 0.050f),
            new Box(0.925f, -0.020f, -1.300f, 0.050f, 0.060f, 0.050f),
            new Box(0.925f, 0.075f, -0.975f, 0.050f, 0.290f, 0.601f),
            new Box(0.925f, -0.015f, -0.475f, 0.050f, 0.470f, 0.200f),
            new Box(0.925f, -0.045f, -0.200f, 0.050f, 0.450f, 0.050f),
            new Box(0.925f, -0.065f, -0.050f, 0.050f, 0.470f, 0.150f),
            new Box(0.925f, 0.232f, 1.151f, 0.050f, 0.135f, 0.050f),
            new Box(0.925f, -0.010f, 1.375f, 0.050f, 0.120f, 0.200f),
            new Box(0.925f, 0.000f, 1.526f, 0.050f, 0.040f, 0.100f),
            new Box(1.000f, 0.270f, 1.151f, 0.100f, 0.140f, 0.050f),
            new Box(-0.675f, 0.290f, 0.018f, 0.050f, 0.060f, 0.084f),
            new Box(0.501f, 0.400f, -0.057f, 0.100f, 0.080f, 0.234f),
            new Box(0.675f, 0.290f, 0.018f, 0.050f, 0.060f, 0.084f),
            new Box(-0.800f, 0.065f, -1.700f, 0.100f, 0.230f, 0.050f),
            new Box(-0.800f, 0.060f, -1.550f, 0.100f, 0.340f, 0.250f),
            new Box(-0.650f, 0.065f, -1.651f, 0.100f, 0.310f, 0.050f),
            new Box(-0.650f, 0.095f, -1.500f, 0.100f, 0.330f, 0.150f),
            new Box(-0.625f, 0.080f, -1.601f, 0.150f, 0.320f, 0.050f),
            new Box(-0.601f, 0.065f, -1.700f, 0.200f, 0.310f, 0.050f),
            new Box(-0.525f, 0.100f, -1.401f, 0.250f, 0.380f, 0.050f),
            new Box(-0.525f, 0.080f, -1.651f, 0.150f, 0.320f, 0.050f),
            new Box(-0.525f, 0.100f, -1.550f, 0.150f, 0.320f, 0.050f),
            new Box(-0.500f, 0.085f, -1.475f, 0.200f, 0.390f, 0.100f),
            new Box(-0.501f, 0.095f, -1.601f, 0.100f, 0.310f, 0.050f),
            new Box(-0.476f, 0.080f, -1.700f, 0.050f, 0.300f, 0.050f),
            new Box(-0.451f, 0.115f, -1.351f, 0.100f, 0.370f, 0.050f),
            new Box(-0.425f, 0.045f, -1.601f, 0.050f, 0.330f, 0.050f),
            new Box(-0.425f, 0.055f, -1.550f, 0.050f, 0.350f, 0.050f),
            new Box(-0.326f, 0.060f, -1.700f, 0.250f, 0.240f, 0.050f),
            new Box(0.000f, 0.030f, -1.651f, 0.901f, 0.320f, 0.050f),
            new Box(0.000f, 0.045f, -1.476f, 0.801f, 0.330f, 0.300f),
            new Box(0.000f, 0.195f, -1.300f, 0.601f, 0.030f, 0.050f),
            new Box(-0.001f, 0.200f, -1.250f, 0.200f, 0.040f, 0.050f),
            new Box(0.326f, 0.055f, -1.700f, 0.250f, 0.230f, 0.050f),
            new Box(0.425f, 0.045f, -1.601f, 0.050f, 0.330f, 0.050f),
            new Box(0.425f, 0.065f, -1.526f, 0.050f, 0.370f, 0.100f),
            new Box(0.451f, 0.115f, -1.351f, 0.100f, 0.370f, 0.050f),
            new Box(0.525f, 0.090f, -1.425f, 0.250f, 0.400f, 0.100f),
            new Box(0.525f, 0.070f, -1.700f, 0.150f, 0.320f, 0.050f),
            new Box(0.525f, 0.105f, -1.500f, 0.150f, 0.330f, 0.050f),
            new Box(0.550f, 0.085f, -1.601f, 0.200f, 0.350f, 0.150f),
            new Box(0.650f, 0.060f, -1.700f, 0.100f, 0.300f, 0.050f),
            new Box(0.650f, 0.090f, -1.500f, 0.100f, 0.320f, 0.050f),
            new Box(0.675f, 0.075f, -1.601f, 0.050f, 0.330f, 0.150f),
            new Box(0.675f, 0.095f, -1.450f, 0.050f, 0.310f, 0.050f),
            new Box(0.800f, 0.065f, -1.700f, 0.100f, 0.230f, 0.050f),
            new Box(0.800f, 0.060f, -1.550f, 0.100f, 0.340f, 0.250f),
            new Box(-0.150f, -0.175f, -0.299f, 0.100f, 0.470f, 0.050f),
            new Box(-0.075f, -0.090f, -0.299f, 0.050f, 0.460f, 0.050f),
            new Box(-0.001f, 0.215f, -1.000f, 0.200f, 0.150f, 0.050f),
            new Box(-0.026f, -0.025f, -0.299f, 0.050f, 0.450f, 0.050f),
            new Box(0.075f, -0.135f, -0.299f, 0.151f, 0.550f, 0.050f),
            new Box(0.175f, -0.203f, -0.299f, 0.050f, 0.427f, 0.050f),
        };

        // The wide body (the game's other random choice, with flared rear arches: car11/wide body) has its flares
        // behind the rear wheels; their colliders hang under the wide body's object.
        internal static readonly Box[] WideBodyBoxes =
        {
            new Box(-0.976f, -0.145f, -1.351f, 0.050f, 0.030f, 0.050f),
            new Box(-0.976f, -0.105f, -1.300f, 0.050f, 0.110f, 0.050f),
            new Box(-0.976f, -0.015f, -1.200f, 0.050f, 0.110f, 0.150f),
            new Box(-0.925f, -0.165f, -1.401f, 0.050f, 0.110f, 0.050f),
            new Box(-0.925f, -0.135f, -1.351f, 0.050f, 0.210f, 0.050f),
            new Box(0.925f, -0.165f, -1.401f, 0.050f, 0.110f, 0.050f),
            new Box(0.925f, -0.135f, -1.351f, 0.050f, 0.210f, 0.050f),
            new Box(0.976f, -0.145f, -1.351f, 0.050f, 0.030f, 0.050f),
            new Box(0.976f, -0.105f, -1.300f, 0.050f, 0.110f, 0.050f),
            new Box(0.976f, -0.015f, -1.200f, 0.050f, 0.110f, 0.150f),
        };

        // Car11's rear wing is a random choice of the game (the "SpoilerRandom" selector shows or hides car11/spoiler):
        // its colliders hang under the wing object, so a car without the wing has none.
        internal static readonly Box[] WingBoxes =
        {
            new Box(-0.825f, 0.510f, -1.600f, 0.050f, 0.040f, 0.250f),
            new Box(-0.700f, 0.505f, -1.750f, 0.300f, 0.050f, 0.050f),
            new Box(0.000f, 0.455f, -1.450f, 1.701f, 0.050f, 0.050f),
            new Box(-0.701f, 0.475f, -1.700f, 0.200f, 0.050f, 0.050f),
            new Box(-0.526f, 0.465f, -1.651f, 0.550f, 0.070f, 0.050f),
            new Box(0.000f, 0.455f, -1.550f, 1.601f, 0.050f, 0.150f),
            new Box(0.000f, 0.455f, -1.401f, 1.301f, 0.050f, 0.050f),
            new Box(-0.400f, 0.490f, -1.700f, 0.400f, 0.060f, 0.050f),
            new Box(0.000f, 0.440f, -1.351f, 1.001f, 0.060f, 0.050f),
            new Box(0.050f, 0.480f, -1.651f, 0.601f, 0.060f, 0.050f),
            new Box(0.501f, 0.485f, -1.700f, 0.600f, 0.070f, 0.050f),
            new Box(0.576f, 0.455f, -1.651f, 0.450f, 0.050f, 0.050f),
            new Box(0.700f, 0.505f, -1.750f, 0.300f, 0.050f, 0.050f),
            new Box(0.825f, 0.510f, -1.600f, 0.050f, 0.040f, 0.250f),
                    new Box(0.000f, 0.325f, -1.300f, 0.601f, 0.290f, 0.050f),
            new Box(-0.001f, 0.330f, -1.250f, 0.200f, 0.280f, 0.050f),
        };

        // The centre tunnel (the console between the seats, from the floor at -0.42 to its top), solid: it has no lid,
        // so nothing is stored in it. Measured from the console mesh: its sides (side scan) and top (height map), in
        // 10 cm steps; it stops at z 1.0, where the dashboard's own colliders and the radio take over.
        internal static readonly Box[] TunnelBoxes =
        {
            new Box(0.000f, -0.225f, 0.045f, 0.240f, 0.390f, 0.110f),
            new Box(0.000f, -0.245f, 0.150f, 0.220f, 0.350f, 0.100f),
            new Box(0.000f, -0.255f, 0.250f, 0.200f, 0.330f, 0.100f),
            new Box(0.000f, -0.265f, 0.350f, 0.180f, 0.310f, 0.100f),
            new Box(0.000f, -0.275f, 0.450f, 0.180f, 0.290f, 0.100f),
            new Box(0.000f, -0.280f, 0.550f, 0.180f, 0.280f, 0.100f),
            new Box(0.000f, -0.290f, 0.650f, 0.180f, 0.260f, 0.100f),
            new Box(0.000f, -0.290f, 0.750f, 0.160f, 0.260f, 0.100f),
            new Box(0.000f, -0.285f, 0.850f, 0.160f, 0.270f, 0.100f),
            new Box(0.000f, -0.265f, 0.950f, 0.160f, 0.310f, 0.100f),
        };

        // The windscreen: the game's own windscreen collider is Car 10's (up to 12 cm above Car 11's glass, sticking out
        // over the roof's front edge, and only 0.4-0.5 m wide: its sides let items through onto the dashboard). It is
        // switched off and replaced by 2 cm slabs whose top face lies on the glass (glass y = 0.684 - 0.390 z, fitted to
        // a height map of the glass, rms 3 mm), in steps along z as wide as the glass. All tilted by WindscreenTilt about
        // x; the first one closes the gap between the roof's front edge (z 0.65) and the glass.
        internal const float WindscreenTilt = 21.30f;
        internal static float WindscreenY(float z) => 0.684f - 0.390f * z;
        internal static readonly Box[] WindscreenBoxes =
        {
            new Box(0.000f, 0.393f, 0.720f, 1.051f, 0.020f, 0.172f),
            new Box(0.000f, 0.334f, 0.870f, 1.201f, 0.020f, 0.150f),
            new Box(0.000f, 0.276f, 1.020f, 1.301f, 0.020f, 0.172f),
            new Box(0.000f, 0.221f, 1.160f, 1.451f, 0.020f, 0.129f),
            new Box(0.000f, 0.169f, 1.295f, 1.551f, 0.020f, 0.161f),
            new Box(0.000f, 0.131f, 1.390f, 1.501f, 0.020f, 0.043f),
            new Box(0.000f, 0.116f, 1.430f, 1.301f, 0.020f, 0.043f),
            new Box(0.000f, 0.098f, 1.475f, 1.201f, 0.020f, 0.054f),
        };

        // The upright rear window between the cabin and the engine bay (glass y 0.30..0.41, |x| <= 0.31, z -0.04) had no
        // collider: items passed between the cabin and the engine bay above the seats.
        internal static readonly Box RearWindow = new Box(0.000f, 0.365f, -0.043f, 0.680f, 0.170f, 0.035f);

        // The small rear quarter windows behind the doors (right one; the left one is its mirror): one 2 cm slab on the
        // glass plane y = 0.774 - 0.662 |x| + 0.453 z, fitted to the glass's height map. Size in the slab's own frame
        // (width across, thickness, length along); its frame from QuarterUp (normal) and QuarterForward.
        internal static readonly Box RearQuarter = new Box(0.683f, 0.260f, -0.108f, 0.396f, 0.020f, 0.192f);
        internal static readonly Vector3 QuarterUp = new Vector3(0.516f, 0.780f, -0.354f), QuarterForward = new Vector3(0.195f, 0.295f, 0.935f);

        // The doors' side glass (left door; the right one is its mirror), steeply tilted inwards (x = -1.090 + 1.317 y +
        // 0.092 z, fitted to a side scan of the glass, rms 1 cm). The game gave the doors Car 10's upright window frame
        // collider instead (a bar 20 cm outside the glass at the roof's height). Six 2 cm strips, each as long as the
        // glass at its height (its front edge follows the windscreen pillar, z = 1.19 - 2.5 (y - 0.21)); centres in the
        // car's space with the door shut, sizes in the strips' own frame (thickness, height, length), which is
        // LookRotation(GlassForward, GlassUp). They are the door's own colliders, so they go with the door.
        internal static readonly Box[] DoorGlass =
        {
            new Box(-0.770f, 0.185f, 0.646f, 0.020f, 0.076f, 1.175f),
            new Box(-0.715f, 0.231f, 0.589f, 0.020f, 0.076f, 1.060f),
            new Box(-0.660f, 0.277f, 0.531f, 0.020f, 0.076f, 0.945f),
            new Box(-0.605f, 0.322f, 0.474f, 0.020f, 0.076f, 0.830f),
            new Box(-0.550f, 0.368f, 0.417f, 0.020f, 0.076f, 0.715f),
            new Box(-0.495f, 0.414f, 0.359f, 0.020f, 0.076f, 0.601f),
        };
        internal static readonly Vector3 GlassForward = new Vector3(0.034f, -0.044f, 0.998f), GlassUp = new Vector3(0.796f, 0.605f, 0.000f);

        // The front lid ("hood.001", its own mesh: a single sheet, y = 0.690 - 0.381 z, |x| <= 0.363 at its rear edge to
        // 0.463 at the nose, z 1.663..2.438; the hood part covers it).
        internal const float LidTilt = 20.86f;
        internal static readonly Vector3 LidHinge = new Vector3(0f, 0.057f, 1.663f);
        internal static float LidY(float z) => 0.6902f - 0.3810f * z;
        internal static float LidHalfWidth(float z) => 0.363f + 0.1333f * (z - 1.675f);
        // The frunk under the lid (the body's own floor at y -0.38, rising to -0.26 at the nose): its floor in steps, its
        // side walls just outside the opening, the wall under the hinge and the lip at the nose. The 0.1.0 boxes that
        // filled the nose under the lid are gone (those that reached in from the sides are cut back to the opening), and
        // the game's colliders inside the frunk are switched off.
        internal static readonly Box[] FrunkBoxes =
        {
            new Box(0.000f, -0.400f, 1.915f, 0.960f, 0.040f, 0.590f),
            new Box(0.000f, -0.370f, 2.235f, 0.960f, 0.040f, 0.050f),
            new Box(0.000f, -0.330f, 2.285f, 0.960f, 0.040f, 0.050f),
            new Box(0.000f, -0.290f, 2.335f, 0.960f, 0.040f, 0.050f),
            new Box(0.000f, -0.280f, 2.415f, 0.960f, 0.040f, 0.110f),
            new Box(0.412f, -0.172f, 1.760f, 0.040f, 0.457f, 0.194f),
            new Box(-0.412f, -0.172f, 1.760f, 0.040f, 0.457f, 0.194f),
            new Box(0.438f, -0.209f, 1.954f, 0.040f, 0.383f, 0.194f),
            new Box(-0.438f, -0.209f, 1.954f, 0.040f, 0.383f, 0.194f),
            new Box(0.464f, -0.246f, 2.147f, 0.040f, 0.309f, 0.194f),
            new Box(-0.464f, -0.246f, 2.147f, 0.040f, 0.309f, 0.194f),
            new Box(0.490f, -0.282f, 2.341f, 0.040f, 0.235f, 0.194f),
            new Box(-0.490f, -0.282f, 2.341f, 0.040f, 0.235f, 0.194f),
            new Box(0.000f, -0.179f, 1.643f, 0.800f, 0.442f, 0.040f),
            new Box(0.000f, -0.265f, 2.453f, 0.940f, 0.070f, 0.030f),
        };

        // The frunk's storage box (the trunk mount): tilted like the lid, 2 cm under it, from the floor up; it holds
        // items only while the front lid is fitted and shut, like other cars' trunks. Centre in the car's space, size in
        // the lid's frame.
        // The model has no floor between the seat backs and the cabin's back wall (z -0.21 to 0): a can put there fell
        // through to the road. A floor at the carpet's height (y -0.415), under the seats' backs.
        internal static readonly Box FloorBehindSeats = new Box(0f, -0.43f, -0.095f, 1.44f, 0.03f, 0.23f);

        internal static readonly Box FrunkZone = new Box(0.000f, -0.192f, 1.964f, 0.700f, 0.210f, 0.600f);

        // Storage (the game's physics lock: a loose item inside a box is held by the car). Every space a player can put
        // something in: the cabin (each side from the floor to the door's top, behind the seats to the dashboard; the
        // space above the seats under the roof; the dashboard under the windscreen, parallel to the glass; the console
        // between the seats), the frunk, the open engine bay and the driver's sun visor. The tunnel is solid, so nothing
        // is in it.
        // The boxes stay inside the glass and under the roof, so nothing outside the car is caught. Boxes in the car's
        // space (centre, Euler, size). The mounts keep their names, order and storage types.
        internal static readonly MountBox[] Mounts =
        {
            new MountBox("PassengerMount", new Vector3(0.43f, -0.125f, 0.56f), Vector3.zero, new Vector3(0.62f, 0.59f, 1.32f)),   // passenger side, floor to door top
            new MountBox("PassengerMount (2)", new Vector3(-0.43f, -0.125f, 0.56f), Vector3.zero, new Vector3(0.62f, 0.59f, 1.32f)), // driver side
            new MountBox("PassengerMount (1)", new Vector3(0f, 0.265f, 0.39f), Vector3.zero, new Vector3(1.10f, 0.19f, 0.82f)),      // above the seats, under the roof and the windscreen
            new MountBox("PassengerMount (3)", new Vector3(0f, 0.115f, 1.105f), new Vector3(WindscreenTilt, 0f, 0f), new Vector3(1.16f, 0.22f, 0.56f)), // the dashboard, under the windscreen
            new MountBox("TrunkMount", new Vector3(0.000f, -0.192f, 1.964f), new Vector3(LidTilt, 0f, 0f), new Vector3(0.700f, 0.210f, 0.600f)), // the frunk (Frunk ties it to the front lid part)
            new MountBox("EngineMount", new Vector3(0f, 0.00f, -0.66f), Vector3.zero, new Vector3(1.00f, 0.50f, 0.56f)),            // open engine bay
            new MountBox("Hidemount", new Vector3(-0.33f, 0.37f, 0.72f), Vector3.zero, new Vector3(0.30f, 0.05f, 0.20f)),          // driver's sun visor
        };

        // The glovebox mount (Car 11 has no glovebox): its storage box is the console between the seats, on top of the
        // tunnel. Its own collider (Car 10's glovebox tray) is switched off; the storage box is a box of its own.
        internal static readonly Box GloveZone = new Box(0f, -0.015f, 0.50f, 0.26f, 0.37f, 1.10f);
        internal static readonly Vector3 GloveOrigin = new Vector3(0f, -0.04f, 0.47f);   // the mount's own place (stored items are saved relative to it)

        // Car 11's tail (body, lights and bumper slot end at z = -1.72): the body colliders copied from Car 10 reach
        // to -1.97 and are cut back to here.
        internal const float TailZ = -1.74f;

        // Car 10's foot rests relative to its pedals (LLPos = clutch + (-0.019, 0.078, 0.093), RLPos = gas + (-0.007,
        // 0.002, 0.110)), put on Car 11's clutch (-0.354, -0.282, 1.067) and gas (-0.153, -0.345, 1.156).
        internal static readonly Vector3 LeftFoot = new Vector3(-0.373f, -0.204f, 1.160f);
        internal static readonly Vector3 RightFoot = new Vector3(-0.160f, -0.343f, 1.266f);
    }
}
