// Far trees as pictures taken from eight sides (Impostors.Views), one card a tree, turned to the camera around the tree's
// axis (as Biomes/CardBillboard, which has one picture for all sides and stays as the fallback). The card shows the side the
// camera is on, the two nearest sides blended while it passes from one to the next, so a tree keeps its shape while one
// drives by and its picture can stand in from ~50 m.
// Mesh: position = the foot, uv = the corner in the picture (0..1), uv2 = the corner in metres, uv3 = the picture's slice
// and the tree's yaw (radians). _BiomesShade as in CardBillboard. _Cutoff only fades a patch in (1.01 none, 0.4 all).
Shader "Biomes/TreeViews"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _Views ("Pictures", 2DArray) = "" {}
        _ViewNormals ("Normals and crown shade", 2DArray) = "" {}
        _Cutoff ("Patch fade", Range(0,1.01)) = 0.4
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" "DisableBatching"="True" }
        Cull Off
        CGPROGRAM
        #pragma multi_compile _SPECULARHIGHLIGHTS_OFF
        #pragma multi_compile _GLOSSYREFLECTIONS_OFF
        #pragma surface surf Standard vertex:vert noshadow
        #pragma target 3.5
        #include "BiomesFade.cginc"
        UNITY_DECLARE_TEX2DARRAY(_Views);
        UNITY_DECLARE_TEX2DARRAY(_ViewNormals);
        fixed4 _Color; float _Cutoff; float4 _BiomesShade;
        struct Input { float4 at; float3 side; float4 screenPos; };   // at: uv, slice, how much picture; side: the two views and the blend
        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 foot = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
            float3 toCam = _WorldSpaceCameraPos - foot; toCam.y = 0;
            toCam = length(toCam) > 0.001 ? normalize(toCam) : float3(0, 0, 1);
            float3 right = cross(toCam, float3(0, 1, 0));
            float picture = _BiomesNear.y > 0 ? BiomesPicture(foot) : 1;
            float3 posW = foot + right * v.texcoord1.x + float3(0, v.texcoord1.y, 0);
            if (picture <= 0) posW = foot;   // (wholly its model: nothing to draw)
            v.vertex.xyz = mul(unity_WorldToObject, float4(posW, 1)).xyz;
            v.normal = normalize(mul((float3x3)unity_WorldToObject, toCam));
            v.tangent = float4(normalize(mul((float3x3)unity_WorldToObject, right)), -1);
            float f = frac((atan2(toCam.x, toCam.z) - v.texcoord2.y) / 6.28318531) * 8;
            float k = floor(f);
            o.at = float4(v.texcoord.xy, v.texcoord2.x, picture);
            o.side = float3(fmod(k, 8), fmod(k + 1, 8), saturate((f - k - 0.5) * 3 + 0.5));
        }
        float2 Sheet (float2 uv, float view) { view = round(view); return (clamp(uv, 0.004, 0.996) + float2(fmod(view, 4), floor(view / 4))) / float2(4, 2); }
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float shown = min(IN.at.w, saturate((1.01 - _Cutoff) / 0.61));
            clip(shown - BiomesNoise(IN.screenPos));
            float slice = round(IN.at.z), t = IN.side.z;
            float2 a = Sheet(IN.at.xy, IN.side.x), b = Sheet(IN.at.xy, IN.side.y);
            // (the size of the picture on the screen, not of the jump between two views' places)
            fixed4 ca = UNITY_SAMPLE_TEX2DARRAY(_Views, float3(a, slice)), cb = UNITY_SAMPLE_TEX2DARRAY(_Views, float3(b, slice));
            fixed4 c = lerp(ca, cb, t);
            clip(c.a - 0.5);
            c.rgb = lerp(ca.rgb * ca.a, cb.rgb * cb.a, t) / max(c.a, 0.01) * _Color.rgb;
            float3 plain = float3(0, 0.8, 0.6);
            o.Albedo = c.rgb; o.Metallic = 0; o.Smoothness = 0; o.Occlusion = 1; o.Alpha = 1; o.Normal = plain;
            if (_BiomesShade.w > 0.5)
            {
                float4 n = lerp(UNITY_SAMPLE_TEX2DARRAY(_ViewNormals, float3(a, slice)), UNITY_SAMPLE_TEX2DARRAY(_ViewNormals, float3(b, slice)), t);
                float open = lerp(1, n.a, _BiomesShade.y);
                o.Albedo = saturate(c.rgb * _BiomesShade.x * open);
                o.Normal = normalize(lerp(plain, n.xyz * 2 - 1, _BiomesShade.z));
            }
        }
        ENDCG
    }
}
