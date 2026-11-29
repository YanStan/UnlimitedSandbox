#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
// Shared world-space palette; texture contains only neutral microdetail.
float GrassHash(float2 p)
{
    float3 q = frac(float3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}
float GrassNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f*f*(3.0-2.0*f);
    return lerp(lerp(GrassHash(i), GrassHash(i+float2(1,0)), f.x),
                lerp(GrassHash(i+float2(0,1)), GrassHash(i+1.0), f.x), f.y);
}
float3 GrassColor(float3 P)
{
    float2 uv = P.xz;
    float tone = 0.75*GrassNoise(uv*0.035) + 0.25*GrassNoise(uv*0.09+17.3);
    float3 dark = float3(0.22,0.34,0.17);
    float3 light = float3(0.30,0.42,0.23);
    #ifndef UNITY_COLORSPACE_GAMMA
    dark = SRGBToLinear(dark);
    light = SRGBToLinear(light);
    #endif
    float detail = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, uv/max(_GrassTileMeters,0.01)).r;
    return lerp(dark,light,tone) * (1.0 + (detail-0.5)*0.65);
}
