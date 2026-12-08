Shader "Unlimited/Monsters/ProceduralRedFire" {
Properties { _BaseMap("Original emission 64",2D)="white" {} _Intensity("Fire intensity",Range(0,5))=2 _Overlay("Procedural overlay",Range(0,1))=0.75 }
SubShader { Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" } Cull Off
Pass { Tags { "LightMode"="UniversalForward" } HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST; float _Intensity; float _Overlay;
CBUFFER_END
struct A { float4 positionOS:POSITION; float2 uv:TEXCOORD0; }; struct V { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; };
V vert(A a){ V o; o.positionCS=TransformObjectToHClip(a.positionOS.xyz); o.uv=TRANSFORM_TEX(a.uv,_BaseMap); return o; }
float hash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
float noise(float2 p){float2 i=floor(p),f=frac(p); f=f*f*(3-2*f);return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);}
half4 frag(V i):SV_Target
{
    float3 original = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb;
    float t = _Time.y;
    float2 p = i.uv * float2(32,12) - float2(0,t*3.2);
    p.x += 3.0 * (noise(p*0.31)-0.5);
    p.y += 0.9 * noise(p*0.63);
    float broad = noise(p);
    float medium = noise(p*2.07 + float2(13.1,-t*0.7));
    float fine = noise(p*4.13 + float2(7.2,-t*1.3));
    float micro = noise(p*8.21);
    float f = saturate(broad*.43 + medium*.29 + fine*.19 + micro*.09);
    float ridges = pow(saturate(1.0-abs(2.0*medium-1.0)), 5.0);
    float filaments = smoothstep(.48,.76,f + ridges*.12);
    float embers = smoothstep(.72,.9,fine*.7+micro*.3) * smoothstep(.42,.7,broad);
    float3 fire = lerp(float3(.12,.001,.0005),float3(2.4,.025,.001),smoothstep(.18,.68,f));
    fire += float3(1.7,.075,.008)*filaments;
    fire += float3(2.0,.22,.025)*embers;
    float mask = saturate(max(original.r,max(original.g,original.b)));
    return half4(lerp(original*float3(1,.35,.22),fire*(.25+.75*mask),_Overlay)*_Intensity,1);
}
ENDHLSL } } }
