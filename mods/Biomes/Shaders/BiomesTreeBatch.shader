// Trees drawn in batches (GPU trees), leaves and bark: the game's Standard shader, matte, with instancing in the pass
// for further lights too. The game's sun carries a cloud picture (its cloud shadows), and Unity draws a light with a
// picture in the additive pass. Standard and surface shaders leave instancing out of that pass, and a batch skips a
// pass without it: batched trees stood without the sun (and without headlights), about three times too dark (2026-12-24).
Shader "Biomes/TreeBatch"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0,1.01)) = 0.45
        [HideInInspector] _Glossiness ("Smoothness", Float) = 0
        [HideInInspector] _Metallic ("Metallic", Float) = 0
        _Cull ("Cull", Float) = 2
    }
    CGINCLUDE
        #define UNITY_SETUP_BRDF_INPUT MetallicSetup
        #define _GLOSSYREFLECTIONS_OFF 1
        #define _SPECULARHIGHLIGHTS_OFF 1
    ENDCG
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "PerformanceChecks"="False" }
        LOD 300
        Cull [_Cull]
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma target 3.0
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap noshadowmask
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityStandardCoreForward.cginc"
            #include "BiomesFade.cginc"
            struct v2f { VertexOutputForwardBase b; float4 screen : TEXCOORD10; float picture : TEXCOORD11; };
            v2f vert (VertexInput v)
            {
                v2f o; o.b = vertForwardBase(v); UNITY_SETUP_INSTANCE_ID(v);
                o.screen = ComputeScreenPos(o.b.pos); o.picture = _BiomesNear.y > 0 ? BiomesPicture(unity_ObjectToWorld._m03_m13_m23) : 0;
                return o;
            }
            half4 frag (v2f i) : SV_Target { clip(BiomesNoise(i.screen) - i.picture); return fragForwardBaseInternal(i.b); }
            ENDCG
        }
        Pass
        {
            Name "FORWARD_DELTA"
            Tags { "LightMode"="ForwardAdd" }
            Blend One One
            Fog { Color (0,0,0,0) }
            ZWrite Off
            ZTest LEqual
            CGPROGRAM
            #pragma target 3.0
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_fwdadd_fullshadows
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityStandardCoreForward.cginc"
            #include "BiomesFade.cginc"
            struct v2f { VertexOutputForwardAdd b; float4 screen : TEXCOORD10; float picture : TEXCOORD11; };
            v2f vert (VertexInput v)
            {
                v2f o; o.b = vertForwardAdd(v); UNITY_SETUP_INSTANCE_ID(v);
                o.screen = ComputeScreenPos(o.b.pos); o.picture = _BiomesNear.y > 0 ? BiomesPicture(unity_ObjectToWorld._m03_m13_m23) : 0;
                return o;
            }
            half4 frag (v2f i) : SV_Target { clip(BiomesNoise(i.screen) - i.picture); return fragForwardAddInternal(i.b); }
            ENDCG
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual
            CGPROGRAM
            #pragma target 3.0
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "BiomesFade.cginc"
            sampler2D _MainTex; float4 _MainTex_ST; fixed4 _Color; float _Cutoff;
            struct v2f { V2F_SHADOW_CASTER; float2 uv : TEXCOORD1; float4 screen : TEXCOORD2; float picture : TEXCOORD3; };
            v2f vert (appdata_base v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v);
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex); o.screen = ComputeScreenPos(o.pos);
                // this pass also draws the camera's depth (a perspective view): there as much of the tree as is seen; in a
                // shadow map (the sun's: orthographic) all of it
                o.picture = _BiomesNear.y > 0 && UNITY_MATRIX_P._m33 == 0 ? BiomesPicture(unity_ObjectToWorld._m03_m13_m23) : 0;
                return o;
            }
            float4 frag (v2f i) : SV_Target
            {
                clip(BiomesNoise(i.screen) - i.picture);
                #ifdef _ALPHATEST_ON
                clip(tex2D(_MainTex, i.uv).a * _Color.a - _Cutoff);
                #endif
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }
}
