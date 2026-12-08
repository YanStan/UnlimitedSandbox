Shader "Unlimited/Mobs/CosmicBear" {
 Properties { _Intensity("Star and nebula brightness", Range(0,4)) = 1.5 }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
 Pass { Name "CosmicForward" Tags { "LightMode"="UniversalForward" }
 HLSLPROGRAM
 #pragma target 3.5
 #pragma vertex Vert
 #pragma fragment Frag
 #pragma multi_compile_fog
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 CBUFFER_START(UnityPerMaterial)
 float _Intensity;
 CBUFFER_END
 struct A { float4 pos:POSITION; float3 normal:NORMAL; float4 rest:TEXCOORD2; };
 struct V { float4 pos:SV_POSITION; float3 p:TEXCOORD0; float3 n:TEXCOORD1; float3 ws:TEXCOORD2; half fog:TEXCOORD3; };
 V Vert(A a) { V o; o.pos=TransformObjectToHClip(a.pos.xyz); o.ws=TransformObjectToWorld(a.pos.xyz); o.n=TransformObjectToWorldNormal(a.normal); o.p=a.rest.w>.5?a.rest.xyz:a.pos.xyz; o.fog=ComputeFogFactor(o.pos.z); return o; }
 float Hash(float3 p) { p=frac(p*.1031); p+=dot(p,p.yzx+33.33); return frac((p.x+p.y)*p.z); }
 float Noise(float3 p) { float3 i=floor(p), f=frac(p); f=f*f*(3-2*f); return lerp(lerp(lerp(Hash(i),Hash(i+float3(1,0,0)),f.x),lerp(Hash(i+float3(0,1,0)),Hash(i+float3(1,1,0)),f.x),f.y),lerp(lerp(Hash(i+float3(0,0,1)),Hash(i+float3(1,0,1)),f.x),lerp(Hash(i+float3(0,1,1)),Hash(i+1),f.x),f.y),f.z); }
 float Fbm(float3 p) { return .53*Noise(p)+.27*Noise(p*2.03+17)+.13*Noise(p*4.11+31)+.07*Noise(p*8.21+7); }
 float Stars(float3 p,float scale,float density,float radius) { float3 q=p*scale; float3 cell=floor(q); float3 offset=.25+.5*float3(Hash(cell+11),Hash(cell+37),Hash(cell+73)); float d=length(frac(q)-offset); float aa=max(.008,length(fwidth(q))*.65); float star=1-smoothstep(radius,radius+aa,d); return star*step(1-density,Hash(cell+91))*saturate(radius/max(radius,aa)); }
 half4 Frag(V i):SV_Target { float3 p=i.p; float3 warp=float3(Fbm(p*3+4),Fbm(p*3+21),Fbm(p*3+53)); float cloud=Fbm(p*5+warp*3.5); float fil=Fbm(p*11+warp*4); float hue=Fbm(p*2.8+15); float3 col=float3(.008,.012,.065); float3 neb=lerp(float3(.48,.025,.88),float3(.025,.32,1.05),smoothstep(.32,.67,hue)); col+=neb*smoothstep(.29,.75,cloud)*(.7+.7*fil); col+=float3(.24,.42,.95)*pow(saturate(fil),4)*smoothstep(.4,.7,cloud); float stars=Stars(p,38,.20,.055)+.7*Stars(p+7,75,.12,.045); col+=float3(.78,.88,1.0)*stars*3.2; float rim=pow(1-saturate(dot(normalize(i.n),normalize(GetWorldSpaceViewDir(i.ws)))),3); col+=float3(.13,.18,.55)*rim*.45; return half4(MixFog(col*_Intensity,i.fog),1); }
 ENDHLSL
 }
 }
}