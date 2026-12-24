// Biomes' rivers and lakes. The mesh says everything the look needs, per vertex, so nothing depends on a camera's depth
// picture (mirrors, reflections and far water look the same): uv = the place (m / 16, in whole 64 m of the world: every pattern here repeats in that), uv2 = the flow (m/s, east and
// north), the depth of the water (m) and how steep its surface is (0..1: rapids). The ripples run downstream: two copies
// of the same picture drift with the flow, each set back while the other is seen. On top of them run real waves (each
// with the speed its length has on water), and rings from whatever moves in the water (WaterRings.cs).
Shader "Biomes/River"
{
    Properties
    {
        _Color ("Deep water", Color) = (0.035, 0.19, 0.24, 1)
        _Shallow ("Shallow water", Color) = (0.07, 0.27, 0.31, 1)
        _Ripples ("Ripples: slope in rg, height in a", 2D) = "gray" {}
        _Waves ("Ripples' strength", Float) = 1
        _Gloss ("Smoothness", Range(0,1)) = 0.9
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }
        CGPROGRAM
        #pragma surface surf Standard vertex:vert alpha:fade nolightmap nometa
        #pragma target 3.5
        sampler2D _Ripples; fixed4 _Color, _Shallow; float _Waves, _Gloss;
        struct Input { float2 place; float4 water; float3 viewDir; float3 sky; float3 worldPos; };
        float4 _BiomesRings[16]; float _BiomesRingCount;   // x, z, how far it has run (m), strength
        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            v.normal = float3(0, 1, 0); v.tangent = float4(1, 0, 0, -1);
            o.sky = max(0, ShadeSH9(float4(0, 1, 0, 1)));
            o.place = v.texcoord.xy * 16; o.water = v.texcoord1;
        }
        float4 Drift (float2 p, float2 flow, float size, float period)
        {
            float a = frac(_Time.y / period), b = frac(_Time.y / period + 0.5);
            // (one step coarser than it would pick: the picture's finest waves, two or three dots wide on the screen, showed as a grid)
            float4 A = tex2Dbias(_Ripples, float4((p - flow * (a - 0.5) * period) / size, 0, 1)), B = tex2Dbias(_Ripples, float4((p - flow * (b - 0.5) * period) / size + 0.37, 0, 1));
            return lerp(A, B, abs(1 - 2 * a));
        }
        // One wave: a and b whole ones across 64 m east and north. Sharp crests, wide troughs; gone before it is finer than some six dots of the screen (a grid showed).
        #define WAVE(a, b, amp) { float2 n = float2(a, b); float k = length(n) * 0.0981748; float ph = 6.2831853 * frac(dot(q / 64, n)) - _Time.y * sqrt(9.81 * k); \
            float see = saturate(2.0 - foot * k * 1.9) * amp; float e = exp(1.6 * (sin(ph) - 1)); high += (e - 0.353) * see; push += normalize(n) * (e * cos(ph) * see); }
        void Waves (float2 q, float foot, out float2 slope, out float height)
        {
            float2 push = 0; float high = 0;
            WAVE(9, 3, 0.75)
            WAVE(0, -11, 0.9)
            WAVE(-13, 5, 0.95)
            WAVE(11, 12, 0.9)
            WAVE(8, -18, 0.8)
            WAVE(-25, -2, 0.7)
            WAVE(9, 30, 0.55)
            WAVE(31, -25, 0.42)
            slope = -push * 0.16; height = high / 5.97;   // 0 on average, near and far
        }
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float2 flow = IN.water.xy * 1.5; float speed = length(flow), depth = max(0, IN.water.z), steep = saturate(IN.water.w);
            flow *= 1 + steep * 1.5;
            float2 still = float2(0.10, 0.06);
            float4 big = Drift(IN.place, flow + still, 8, 5), small = Drift(IN.place.yx, flow.yx - still.yx, 2, 2.6);
            float2 slope = (big.rg * 2 - 1) * 0.30 + (small.gr * 2 - 1) * 0.22;
            slope *= _Waves * (0.35 + 0.5 * saturate(speed) + 0.9 * steep) * saturate(depth * 4 + 0.25);
            // the waves: bent a little by the drifting picture, so no pattern shows; lower where it is shallow, stronger in patches
            float2 fw = fwidth(IN.place); float foot = max(fw.x, fw.y); float2 wave; float height;
            float4 wide = Drift(IN.place + 31, flow * 0.5 + still, 32, 11); float patchy = wide.a;
            Waves(IN.place + (big.rg * 2 - 1) * 0.9 + (wide.rg * 2 - 1) * 5, foot, wave, height);
            float swell = _Waves * saturate(depth * 1.6 + 0.12) * lerp(0.45, 1.25, patchy);
            slope += wave * swell; float light = height * swell;
            for (int i = 0; i < 16; i++)
            {
                if (i >= _BiomesRingCount) break;
                float4 ring = _BiomesRings[i]; float2 away = IN.worldPos.xz - ring.xy; float d = length(away), off = d - ring.z;
                float s = ring.w * exp(-off * off * 1.1) * saturate(2.0 - foot * 4.0);
                slope += away / max(d, 0.05) * (sin(off * 6.0) * s * 0.55); light += cos(off * 6.0) * s * 0.42;
            }
            o.Normal = normalize(float3(slope, 1));
            // (water swallows red first: the sunlit reddish bed must be gone within half a metre, or a river looks like tarmac and a creek like a path)
            float murk = 1 - exp(-depth * 5.5);
            // rapids: fine white crests, more of them the steeper it is, none in a gently falling river
            float foam = 0;
            if (steep > 0.02)
            {
                float fine = Drift(IN.place.yx + 3.7, flow.yx, 0.8, 1.4).a, mid = small.a;
                foam = smoothstep(0.58, 0.86, fine * 0.45 + mid * 0.35 + big.a * 0.20 + 0.10 * steep) * steep * 0.55;
            }
            o.Albedo = lerp(lerp(_Shallow.rgb, _Color.rgb, 1 - exp(-depth * 1.6)), float3(0.80, 0.85, 0.85), foam);
            o.Albedo *= max(0.35, 1 + 1.5 * light);   // crests let the light through, troughs are darker: seen from any side
            o.Metallic = 0; o.Smoothness = lerp(_Gloss, 0.35, foam); o.Occlusion = 1;
            o.Alpha = max(lerp(0.04, 0.985, murk), foam);
            // the sky in it, more the flatter one looks along it (the game's own reflection picture is grey)
            float along = pow(1 - saturate(dot(normalize(IN.viewDir), o.Normal)), 4);
            o.Emission = IN.sky * float3(0.55, 0.85, 1.15) * (0.03 + 0.42 * along) * (1 - foam) + IN.sky * float3(0.10, 0.22, 0.26) * max(0, light) * murk;
        }
        ENDCG
    }
}
