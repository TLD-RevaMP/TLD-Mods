// Biomes' rivers and lakes. The mesh says everything the look needs, per vertex, so nothing depends on a camera's depth
// picture (mirrors, reflections and far water look the same): uv = the place (m / 16), uv2 = the flow (m/s, east and
// north), the depth of the water (m) and how steep its surface is (0..1: rapids). The ripples run downstream: two copies
// of the same picture drift with the flow, each set back while the other is seen.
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
        #pragma target 3.0
        sampler2D _Ripples; fixed4 _Color, _Shallow; float _Waves, _Gloss;
        struct Input { float2 place; float4 water; float3 viewDir; float3 sky; };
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
            float4 A = tex2D(_Ripples, (p - flow * (a - 0.5) * period) / size), B = tex2D(_Ripples, (p - flow * (b - 0.5) * period) / size + 0.37);
            return lerp(A, B, abs(1 - 2 * a));
        }
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float2 flow = IN.water.xy * 1.5; float speed = length(flow), depth = max(0, IN.water.z), steep = saturate(IN.water.w);
            flow *= 1 + steep * 1.5;
            float2 still = float2(0.10, 0.06);
            float4 big = Drift(IN.place, flow + still, 9, 5), small = Drift(IN.place.yx, flow.yx - still.yx, 2.7, 2.6);
            float2 slope = (big.rg * 2 - 1) * 0.30 + (small.gr * 2 - 1) * 0.22;
            slope *= _Waves * (0.35 + 0.5 * saturate(speed) + 0.9 * steep) * saturate(depth * 4 + 0.25);
            o.Normal = normalize(float3(slope, 1));
            // (water swallows red first: the sunlit reddish bed must be gone within half a metre, or a river looks like tarmac and a creek like a path)
            float murk = 1 - exp(-depth * 5.5);
            // rapids: fine white crests, more of them the steeper it is, none in a gently falling river
            float foam = 0;
            if (steep > 0.02)
            {
                float fine = Drift(IN.place.yx + 3.7, flow.yx, 0.85, 1.4).a, mid = small.a;
                foam = smoothstep(0.60, 0.86, fine * 0.45 + mid * 0.35 + big.a * 0.20 + 0.10 * steep) * steep * 0.55;
            }
            o.Albedo = lerp(lerp(_Shallow.rgb, _Color.rgb, 1 - exp(-depth * 1.6)), float3(0.80, 0.85, 0.85), foam);
            o.Metallic = 0; o.Smoothness = lerp(_Gloss, 0.35, foam); o.Occlusion = 1;
            o.Alpha = max(lerp(0.25, 0.985, murk), foam);
            // the sky in it, more the flatter one looks along it (the game's own reflection picture is grey)
            float along = pow(1 - saturate(dot(normalize(IN.viewDir), o.Normal)), 4);
            o.Emission = IN.sky * float3(0.55, 0.85, 1.15) * (0.03 + 0.42 * along) * (1 - foam);
        }
        ENDCG
    }
}
