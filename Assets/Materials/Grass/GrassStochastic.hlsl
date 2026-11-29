#ifndef UNLIMITED_STOCHASTIC_GRASS_INCLUDED
#define UNLIMITED_STOCHASTIC_GRASS_INCLUDED
float UGHashLite(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yxz + 33.33);
    return frac((q.x + q.y) * q.z);
}
float UGNoiseLite(float2 p)
{
    float2 i=floor(p), f=frac(p);
    f=f*f*(3.0-2.0*f);
    return lerp(lerp(UGHashLite(i),UGHashLite(i+float2(1,0)),f.x),
                lerp(UGHashLite(i+float2(0,1)),UGHashLite(i+float2(1,1)),f.x),f.y);
}
float3 UnlimitedGrass(float3 p, float footprint)
{
    float2 w=p.xz;
    float broad=UGNoiseLite(w*0.18+float2(13.7,29.1))-0.5;
    float fine=0.0;
    float weight=(1.0-smoothstep(100.0,300.0,length(GetCameraPositionWS()-p))) *
                 (1.0-smoothstep(0.35,1.0,footprint*12.0));
    UNITY_BRANCH
    if(weight>0.001) fine=(UGNoiseLite(w*12.0+float2(7.3,19.4))-0.5)*weight;
    float3 c=float3(0.0950,0.1702,0.04938)*(1.0+0.04*broad+0.06*fine);
    #if defined(UNITY_COLORSPACE_GAMMA)
        c=LinearToSRGB(c);
    #endif
    return c;
}
#endif
