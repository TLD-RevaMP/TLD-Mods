// Biomes' far trees as one picture each, turned to the camera around the tree's own upright axis (instead of two
// crossed cards with a back side each: four quads a tree). The mesh carries per vertex: position = the tree's foot,
// uv = the picture, uv2 = the corner (x: sideways offset in m, y: height in m). Lit like the cards before: a normal
// up and towards the viewer. No shadows (the cards cast none either). _Cutoff fades a patch (dithered alpha).
Shader "Biomes/CardBillboard"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0,1.01)) = 0.4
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
        struct Input { float2 uv_MainTex; };
        void vert (inout appdata_full v)
        {
            float3 footW = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
            float3 toCam = _WorldSpaceCameraPos - footW; toCam.y = 0;
            toCam = length(toCam) > 0.001 ? normalize(toCam) : float3(0, 0, 1);
            float3 right = normalize(cross(float3(0, 1, 0), toCam));
            float3 posW = footW + right * v.texcoord1.x + float3(0, v.texcoord1.y, 0);
            v.vertex.xyz = mul(unity_WorldToObject, float4(posW, 1)).xyz;
            v.normal = normalize(mul((float3x3)unity_WorldToObject, toCam * 0.6 + float3(0, 0.8, 0)));
        }
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb; o.Metallic = 0; o.Smoothness = 0; o.Alpha = c.a;
        }
        ENDCG
    }
}
