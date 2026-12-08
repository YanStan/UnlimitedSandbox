Shader "Unlimited/MoonWolf" {
Properties { _BaseMap("Original",2D)="white"{} _Intensity("Glow",Float)=2 _Overlay("Stone",Float)=.75 }
SubShader { Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" } Pass { Cull Off HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST; float _Intensity; float _Overlay;
CBUFFER_END
struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; float4 rest:COLOR; }; struct V { float4 pos:SV_POSITION; float3 p:TEXCOORD0; float3 n:TEXCOORD1; float2 uv:TEXCOORD2; float3 localN:TEXCOORD3; };
V vert(A a){ V o; o.pos=TransformObjectToHClip(a.positionOS.xyz); o.p=a.rest.rgb*float3(.6,1.4,2.8)+float3(-.3,0,-1.4); o.n=TransformObjectToWorldNormal(a.normalOS); o.uv=TRANSFORM_TEX(a.uv,_BaseMap); o.localN=a.normalOS; return o; }
float hash(float3 p){return frac(sin(dot(p,float3(127.1,311.7,74.7)))*43758.5453);}
float noise(float3 p){float3 i=floor(p),f=frac(p);f=f*f*(3-2*f);return lerp(lerp(lerp(hash(i),hash(i+float3(1,0,0)),f.x),lerp(hash(i+float3(0,1,0)),hash(i+float3(1,1,0)),f.x),f.y),lerp(lerp(hash(i+float3(0,0,1)),hash(i+float3(1,0,1)),f.x),lerp(hash(i+float3(0,1,1)),hash(i+1),f.x),f.y),f.z);}
float grain(float3 p,float scale){float3 q=p*scale; float footprint=max(length(ddx(q)),length(ddy(q))); return lerp(noise(q),.5,smoothstep(.35,1.3,footprint));}
float moon(float2 p,float2 center,float radius,float angle){
 float2 q=(p-center)/radius; float c=cos(angle),t=sin(angle); q=float2(c*q.x-t*q.y,t*q.x+c*q.y);
 float aa=max(length(fwidth(p))/radius,.015);
 float outer=1-smoothstep(1-aa,1+aa,length(q));
 float inner=1-smoothstep(.86-aa,.86+aa,length(q-float2(.48,.18)));
 return outer*(1-inner);
}
half4 frag(V i):SV_Target {
 float3 original=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb;

 float3 p=i.p; float3 n=normalize(i.localN);
 // Two broad noise scales plus directional fur at three finer scales.
 float macroA=grain(p*float3(1.2,1.0,.8),3.5);
 float macroB=grain(p*float3(1.1,1.0,.8),11.0);
 float leg=1-smoothstep(.35,.65,p.y);
 float3 q=lerp(p,p.xzy,leg);
 float clumps=grain(q*float3(2.5,2.5,.55),24);
 float locks=grain(q*float3(3.5,3.5,.45),55);
 float hairs=grain(q*float3(4,4,.32),105);
 float micro=grain(q*float3(4,4,.65),185);
 float fur=clamp(1+.35*(clumps-.5)+.48*(locks-.5)+.75*(hairs-.5)+.55*(micro-.5),.45,1.6);
 // Source albedo is multiplied once, after all procedural markings.
 float3 tint=float3(.19,.045,.36);
 float broad=.65+.65*macroA+.45*macroB;
 float fine=grain(q*float3(7,7,.7),135);
 float3 col=tint*broad*fur*( .78+.44*fine );
 col+=float3(.035,.009,.065)*smoothstep(.4,.8,locks)*hairs;
 // Rest-pose coordinates, independent of skin deformation and Unity axis conversion.
 float backY=1.04+.18*smoothstep(.12,.65,p.z);
 // Extend the dorsal pattern down both flanks, fading above the belly and legs.
 float sideDepth=smoothstep(.055,.25,abs(p.x));
 float lowerEdge=lerp(backY-.12,.68,sideDepth);
 float dorsal=smoothstep(lowerEdge-.045,lowerEdge+.055,p.y);
 dorsal*=1-smoothstep(.30,.39,abs(p.x));
 dorsal*=smoothstep(-.53,-.40,p.z)*(1-smoothstep(.56,.72,p.z));
 float side=abs(p.x);
 float bend=.13*sin(side*15+p.z*8)+.065*sin(side*31-p.z*11);
 float phase=(p.z+.65*side+bend+.045*(macroB-.5))*39;
 float wave=sin(phase);
 float taper=lerp(.12,.85,smoothstep(.035,.32,side));
 float stripe=smoothstep(taper,taper+.13,wave)*dorsal;
 float split=sin(phase*1.85+side*21);
 stripe=max(stripe,.75*smoothstep(.83,.96,split)*dorsal*smoothstep(.07,.15,side)*smoothstep(.35,.75,macroB));
 col=lerp(col,float3(.27,.65,.98)*fur,stripe);
 float crescent=moon(float2(p.z,p.y),float2(.28,.85),.17,.15);
 float flank=smoothstep(.09,.15,abs(p.x));
 col=lerp(col,float3(.035,.23,.92)*fur,crescent*flank);
 // Preserve source facial contrast without whitening the head.
 float face=smoothstep(.70,.90,p.z);
 col=lerp(col,float3(.29,.12,.43)*broad*fur,face*.65);
 float3 wn=normalize(i.n); Light main=GetMainLight();
 float light=.46+.54*saturate(dot(wn,main.direction));
 return half4(col*original*light,1);
}
ENDHLSL } } }
