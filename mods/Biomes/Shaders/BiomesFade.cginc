// Real tree <-> its picture, tree by tree. _BiomesNear: x..y the distance (m, level) over which a tree turns from its
// model into its picture; y 0: off. Both draw a screen-door pattern from the same screen place, each the pixels the
// other leaves out, so a tree is always drawn exactly once.
#ifndef BIOMES_FADE
#define BIOMES_FADE
float4 _BiomesNear;
float BiomesPicture (float3 foot)   // 0: the model, 1: the picture
{
    float2 d = _WorldSpaceCameraPos.xz - foot.xz;
    return saturate((length(d) - _BiomesNear.x) / max(_BiomesNear.y - _BiomesNear.x, 0.01));
}
float BiomesNoise (float4 screenPos)
{
    float2 p = floor(screenPos.xy / max(screenPos.w, 1e-5) * _ScreenParams.xy);
    return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715)))) * 0.998 + 0.001;
}
#endif
