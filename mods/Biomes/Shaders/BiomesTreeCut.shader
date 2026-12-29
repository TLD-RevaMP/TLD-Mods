// Biomes' leaves and far-tree cards: the game's Standard look for Biomes' matte trees (smoothness 0, no specular
// highlights, no glossy reflections), alpha-cut, drawn from both sides from one copy of the triangles (Biomes used to
// duplicate every leaf and card triangle for its back), GPU instancing, and an alpha-cut shadow caster.
Shader "Biomes/TreeCut"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0,1.01)) = 0.45
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        LOD 300
        Cull Off
        CGPROGRAM
        #pragma multi_compile _SPECULARHIGHLIGHTS_OFF
        #pragma multi_compile _GLOSSYREFLECTIONS_OFF
        #pragma surface surf Standard fullforwardshadows addshadow alphatest:_Cutoff
        #pragma multi_compile_instancing
        #pragma target 3.0
        sampler2D _MainTex;
        fixed4 _Color;
        struct Input { float2 uv_MainTex; };
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Metallic = 0;
            o.Smoothness = 0;
            o.Alpha = c.a;
        }
        ENDCG
    }
    FallBack "Legacy Shaders/Transparent/Cutout/VertexLit"
}
