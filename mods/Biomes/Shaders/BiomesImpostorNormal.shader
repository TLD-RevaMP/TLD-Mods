// For the shot only (Impostors.Picture): a tree's own normals as its picture sees them (red: to the picture's right,
// green: up, blue: towards the camera), with its leaves' cut-out. The camera looks along +z, the tree is not turned.
Shader "Biomes/ImpostorNormal"
{
    Properties { _Color ("Color", Color) = (1,1,1,1) _MainTex ("Albedo", 2D) = "white" {} _Cutoff ("Alpha cutoff", Range(0,1.01)) = 0.45 }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex; float4 _MainTex_ST; fixed4 _Color; float _Cutoff;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = TRANSFORM_TEX(v.texcoord, _MainTex); o.n = UnityObjectToWorldNormal(v.normal); return o; }
            float4 frag (v2f i) : SV_Target
            {
                clip(tex2D(_MainTex, i.uv).a * _Color.a - _Cutoff);
                float3 n = normalize(i.n);
                return float4(n.x * 0.5 + 0.5, n.y * 0.5 + 0.5, 0.5 - n.z * 0.5, 1);
            }
            ENDCG
        }
    }
}
