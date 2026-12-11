#ifndef UNLIMITED_BRUSH_PREVIEW_INCLUDED
#define UNLIMITED_BRUSH_PREVIEW_INCLUDED
float4 _UnlimitedBrushCenter;
float4 _UnlimitedBrushParams;
float4 _UnlimitedDamageCenter; // xyz brush center, w active
float4 _UnlimitedDamageParams; // radius, rounding, box, progress
float4 _UnlimitedDamageOrigin;
float DamageHash(float3 p) {
    p=frac(p*.1031); p+=dot(p,p.yzx+33.33);
    return frac((p.x+p.y)*p.z);
}
float DamageCells(float3 p) {
    float3 cell=floor(p), f=frac(p);
    float d1=100,d2=100;
    [loop] for(int x=-1;x<=1;x++)
    [loop] for(int y=-1;y<=1;y++)
    [loop] for(int z=-1;z<=1;z++) {
        float3 o=float3(x,y,z),id=cell+o;
        float3 jitter=float3(DamageHash(id+11),DamageHash(id+37),DamageHash(id+73));
        float3 v=o+.18+.64*jitter-f;
        float d=dot(v,v);
        if(d<d1){d2=d1;d1=d;}else d2=min(d2,d);
    }
    return sqrt(d2)-sqrt(d1);
}
// Signed distance for exactly the same mining volume at every scale.
float DamageBrushDistance(float3 p,float r,float rounding,bool box) {
    if(!box)return length(p)-r;
    float3 q=abs(p)-(r-rounding);
    return length(max(q,0))+min(max(q.x,max(q.y,q.z)),0)-rounding;
}
float3 UnlimitedDamageCracks(float3 color,float3 worldPos) {
    [branch] if(_UnlimitedDamageCenter.w<.5)return color;
    float r=max(.05,_UnlimitedDamageParams.x);
    bool box=_UnlimitedDamageParams.z>.5;
    float rounding=box?clamp(_UnlimitedDamageParams.y,0,r):0;
    float3 center=_UnlimitedDamageCenter.xyz;
    float3 p=worldPos-center;
    // The real brush always clips the cracks, including adjacent grid cells.
    [branch] if(DamageBrushDistance(p,r,rounding,box)>.0005)return color;
    float t=saturate(_UnlimitedDamageParams.w);
    [branch] if(t<=0)return color;

    // Expand a copy of the brush from the initial impact to its real size.
    // Unlike a fixed distance cutoff, this reaches the entire sphere or box
    // at the end, without painting the neighboring material outside it.
    float3 impact=_UnlimitedDamageOrigin.xyz;
    float3 anchor=impact-center;
    // Keep the start inside the convex brush even if the aim drifts slightly.
    if(box) {
        float coreExtent=r-rounding;
        float3 core=clamp(anchor,-coreExtent,coreExtent);
        float3 outside=anchor-core;
        anchor=core+outside*min(1,rounding/max(length(outside),.00001));
    }else{
        anchor*=min(1,r/max(length(anchor),.00001));
    }
    float3 growthP=p-anchor*(1-t);
    float front=DamageBrushDistance(growthP,r*t,rounding*t,box);
    // Only the moving tip has a tiny antialias transition; the exposed lines
    // never fade, thicken or get more detailed as time passes.
    float frontAA=max(.0001,r*.0075);
    float reveal=t>=1?1:1-smoothstep(0,frontAA,front);

    // A stationary coarse crack network, anchored to the initial impact.
    // The offset places an existing crack close to the impact, so there is
    // no need to wait for the growth front to discover its first fracture.
    float3 q=(worldPos-impact)*(3.9/r)+float3(18.91,47.7,8.7);
    q+=.15*sin(q.yzx*5.7)+.09*sin(q.zxy*11.2);
    float edge=DamageCells(q);
    const float width=.065;
    float aa=max(.005,fwidth(edge)*.65);
    float primary=1-smoothstep(width,width+aa,edge);
    return lerp(color,color*.09,primary*reveal*.94);
}
float3 UnlimitedBrushHighlight(float3 color, float3 worldPos) {
    color=UnlimitedDamageCracks(color,worldPos);
    if (_UnlimitedBrushCenter.w < 0.5 || _UnlimitedDamageCenter.w>.5) return color;
    float3 p = worldPos - _UnlimitedBrushCenter.xyz;
    float r = _UnlimitedBrushParams.x;
    float d = length(p) - r;
    if (_UnlimitedBrushParams.z > 0.5) {
        float roundness = _UnlimitedBrushParams.y;
        float3 q = abs(p) - (r-roundness);
        d = length(max(q,0.0)) + min(max(q.x,max(q.y,q.z)),0.0) - roundness;
    }
    float aa = max(fwidth(d),0.001);
    float inside = 1.0-smoothstep(-aa,aa,d);
    float edge = 1.0-smoothstep(0.025,0.025+aa,abs(d));
    return lerp(lerp(color,float3(1,1,1),inside*0.22),float3(1,1,1),edge*0.95);
}
#endif
