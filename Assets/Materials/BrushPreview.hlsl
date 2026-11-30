#ifndef UNLIMITED_BRUSH_PREVIEW_INCLUDED
#define UNLIMITED_BRUSH_PREVIEW_INCLUDED
float4 _UnlimitedBrushCenter;
float4 _UnlimitedBrushParams;
float3 UnlimitedBrushHighlight(float3 color, float3 worldPos) {
    if (_UnlimitedBrushCenter.w < 0.5) return color;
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
