// Biomes' far trees as one picture each, turned to the camera around the tree's own upright axis (instead of two
// crossed cards with a back side each: four quads a tree). The mesh carries per vertex: position = the tree's foot,
// uv = the picture, uv2 = the corner (x: sideways offset in m, y: height in m). Lit like the cards before: a normal
// up and towards the viewer. No shadows (the cards cast none either). _Cutoff fades a patch (dithered alpha).
// Shade: the picture is flat, its leaves all lit alike and its trunks pale under the crown, so far trees looked like
// other trees (playtest 2026-12-23). _BiomesNormals, a second picture, holds each pixel's own normal as the picture sees it
// and in alpha how much light the crown over it lets through (1: none over it). _BiomesShade: x how bright, y how much of
// the crown's shade, z how much of the own normals (0: one normal for the whole tree, as before), w 1: on.
Shader "Biomes/CardBillboard"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0,1.01)) = 0.4
        _BiomesNormals ("Normals and crown shade", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" "DisableBatching"="True" }
        Cull Off
        CGPROGRAM
        #pragma multi_compile _SPECULARHIGHLIGHTS_OFF
        #pragma multi_compile _GLOSSYREFLECTIONS_OFF
        #pragma surface surf Standard vertex:vert alphatest:_Cutoff noshadow
        #pragma target 3.0
        sampler2D _MainTex;
        fixed4 _Color;
        sampler2D _BiomesNormals;
        float4 _BiomesShade;
        struct Input { float2 uv_MainTex; };
        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 footW = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
            float3 toCam = _WorldSpaceCameraPos - footW; toCam.y = 0;
            toCam = length(toCam) > 0.001 ? normalize(toCam) : float3(0, 0, 1);
            float3 right = normalize(cross(float3(0, 1, 0), toCam));
            float3 posW = footW + right * v.texcoord1.x + float3(0, v.texcoord1.y, 0);
            v.vertex.xyz = mul(unity_WorldToObject, float4(posW, 1)).xyz;
            // the card's own frame: its normal towards the camera, its tangent to the picture's right (right here is the
            // picture's left as seen from the camera only when the card is mirrored: texcoord1.x grows with the picture's x)
            v.normal = normalize(mul((float3x3)unity_WorldToObject, toCam));
            v.tangent = float4(normalize(mul((float3x3)unity_WorldToObject, right)), 1);
        }
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            float3 plain = float3(0, 0.8, 0.6);
            o.Albedo = c.rgb; o.Metallic = 0; o.Smoothness = 0; o.Occlusion = 1; o.Alpha = c.a; o.Normal = plain;
            if (_BiomesShade.w > 0.5)
            {
                float4 n = tex2D(_BiomesNormals, IN.uv_MainTex);
                float open = lerp(1, n.a, _BiomesShade.y);
                o.Albedo = saturate(c.rgb * _BiomesShade.x * open);
                o.Normal = normalize(lerp(plain, n.xyz * 2 - 1, _BiomesShade.z));
            }
        }
        ENDCG
    }
}
