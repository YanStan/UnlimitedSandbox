Shader "Unlimited/UndeadHorse" {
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
float grain(float3 p,float scale){float3 q=p*scale; float footprint=max(length(ddx(q)),length(ddy(q))); return lerp(noise(q),.5,smoothstep(.35,1.3,footprint));}
half4 frag(V i):SV_Target {
float2 uv=i.uv; float3 p=float3(uv*7,2.3); float3 q=float3(uv,1.7);
float broad=noise(p), detail=noise(p*4), fine=grain(q,170), pores=grain(q,390), micro=grain(q,850);
float field=broad*.72+detail*.28+(fine-.5)*.08;
float wound=smoothstep(.40,.435,field), core=smoothstep(.46,.49,field);
float3 skin=lerp(float3(.018,.035,.012),float3(.19,.27,.075),detail*.5+fine*.3+pores*.2);
float3 flesh=lerp(float3(.035,.001,.003),float3(.48,.045,.025),detail*.45+fine*.35+pores*.2);
float3 fiberP=float3(uv.x*310,uv.y*19,4);
float bend=noise(float3(uv*24,8)); fiberP.x+=bend*5;
float fibers=grain(fiberP,1); float fiberFine=grain(fiberP*2.7,1);
float ridges=1-abs(fibers*2-1); flesh*=.40+.75*ridges+.40*fiberFine;
flesh+=float3(.16,.045,.025)*smoothstep(.68,.86,fiberFine);
float3 col=lerp(skin,float3(.075,.009,.004),wound); col=lerp(col,flesh,core);
float ribs=1-smoothstep(.07,.21,abs(frac(uv.x*13+uv.y*.42+detail*.12)-.5));
float flank=smoothstep(.28,.37,uv.x)*(1-smoothstep(.72,.82,uv.x))*smoothstep(.28,.40,uv.y)*(1-smoothstep(.76,.88,uv.y));
float bone=max(ribs*flank*smoothstep(.36,.49,field),smoothstep(.64,.73,field)*smoothstep(.35,.55,detail));
col=lerp(col,lerp(float3(.40,.30,.18),float3(.95,.87,.67),fine*.65+pores*.35),bone);
float fur=smoothstep(.51,.65,noise(p*.8+float3(12,5,2)))*(1-wound);
float3 hairP=float3(uv.x*540+noise(float3(uv*35,7))*7,uv.y*32,3);
float hairs=grain(hairP,1); float hairFine=grain(hairP*2.1,1);
float hairMask=smoothstep(.40,.74,hairs);
float3 furCol=lerp(float3(.018,.009,.006),float3(.48,.31,.18),hairMask);
furCol*=.65+.7*hairFine;
col=lerp(col,furCol,fur);
float pits=smoothstep(.65,.82,pores); col*= (.48+.65*fine+.35*micro)*(1-.48*pits); float light=.62+.38*saturate(dot(normalize(i.n),GetMainLight().direction));float3 original=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,uv).rgb; float lum=dot(original,float3(.2126,.7152,.0722)); col*=.28+.72*lum; col=lerp(col,col*original,.25); return half4(col*light,1);}
ENDHLSL } } }
