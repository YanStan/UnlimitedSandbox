Shader "Unlimited/Magnetar" {
Properties { _BaseMap("Original",2D)="white"{} _Intensity("Glow",Float)=2 _Overlay("Stone",Float)=.75 }
SubShader { Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" } Pass { HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST; float _Intensity; float _Overlay;
CBUFFER_END
struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; }; struct V { float4 pos:SV_POSITION; float3 p:TEXCOORD0; float3 n:TEXCOORD1; float2 uv:TEXCOORD2; };
V vert(A a){ V o; o.pos=TransformObjectToHClip(a.positionOS.xyz); o.p=a.positionOS.xyz; o.n=TransformObjectToWorldNormal(a.normalOS); o.uv=a.uv; return o; }
float hash(float3 p){return frac(sin(dot(p,float3(127.1,311.7,74.7)))*43758.5453);}
float noise(float3 p){float3 i=floor(p),f=frac(p);f=f*f*(3-2*f);return lerp(lerp(lerp(hash(i),hash(i+float3(1,0,0)),f.x),lerp(hash(i+float3(0,1,0)),hash(i+float3(1,1,0)),f.x),f.y),lerp(lerp(hash(i+float3(0,0,1)),hash(i+float3(1,0,1)),f.x),lerp(hash(i+float3(0,1,1)),hash(i+1),f.x),f.y),f.z);}
float runeStroke(float2 p,float2 a,float2 b){float2 d=b-a;return length(p-a-d*saturate(dot(p-a,d)/dot(d,d)));}
half4 frag(V i):SV_Target {float2 uv=i.uv; float original=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,uv).r;float3 p=float3(uv*18,0);float n=noise(p)+.35*noise(p*3.7)+.15*noise(p*12);float vein=1-smoothstep(.018,.075,abs(noise(p*1.8+noise(p)*2)-.5));float2 g=frac(uv*5)-.5;float rune=min(runeStroke(g,float2(0,-.32),float2(0,.32)),min(runeStroke(g,float2(0,.32),float2(.23,.1)),runeStroke(g,float2(0,-.05),float2(-.23,.15))));float glyph=(1-smoothstep(.018,.045,rune))*step(.48,hash(float3(floor(uv*5),2)));float pulse=.65+.35*sin(_Time.y*4+n*12);float light=.35+.65*saturate(dot(normalize(i.n),GetMainLight().direction));float stonePattern=saturate(.22+n*.45);float mixed=lerp(original,original*(.55+stonePattern*.65),saturate(_Overlay));float3 stone=(.035+mixed*.9)*light;float3 glow=float3(.48,.78,1)*(vein*pulse*.38+glyph*.32)*_Intensity;return half4(stone+glow,1);}
ENDHLSL } } }
