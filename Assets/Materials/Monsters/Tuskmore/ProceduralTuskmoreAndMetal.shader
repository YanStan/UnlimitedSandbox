Shader "Unlimited/Mobs/ProceduralTuskmoreAndMetal"
{
 Properties
 {
    _BaseTint("Surface tint", Color) = (.25,.32,.18,1)
    _Weapon("Original texture mode", Float) = 0
    [NoScaleOffset] _BaseMap("Original albedo",2D) = "white" {}
    [NoScaleOffset] _NormalMap("Original RGB normal",2D) = "bump" {}
    [NoScaleOffset] _RoughMap("Original roughness",2D) = "white" {}
    [NoScaleOffset] _SpecMap("Original specular",2D) = "black" {}
    _BumpDepth("Procedural relief (meters)",Range(0,.02)) = .005
 }
 SubShader
 {
    Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
    Cull Off
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    CBUFFER_START(UnityPerMaterial)
    float4 _BaseTint;
    float _Weapon, _BumpDepth;
    CBUFFER_END
    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
    TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
    TEXTURE2D(_RoughMap); SAMPLER(sampler_RoughMap);
    TEXTURE2D(_SpecMap); SAMPLER(sampler_SpecMap);
    ENDHLSL
    Pass
    {
      Name "ForwardLit" Tags { "LightMode"="UniversalForward" }
      HLSLPROGRAM
      #pragma target 3.5
      #pragma vertex Vert
      #pragma fragment Frag
      #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
      #pragma multi_compile_fragment _ _SHADOWS_SOFT
      #pragma multi_compile_fog
      #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
      struct A { float4 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; };
      struct V { float4 pos:SV_POSITION; float3 ws:TEXCOORD0; float3 os:TEXCOORD1; half3 n:TEXCOORD2; float2 uv:TEXCOORD3; half fog:TEXCOORD4; float4 shadow:TEXCOORD5; };
      V Vert(A a) { V o; VertexPositionInputs p=GetVertexPositionInputs(a.pos.xyz); o.pos=p.positionCS; o.ws=p.positionWS; o.os=a.pos.xyz; o.n=TransformObjectToWorldNormal(a.normal); o.uv=a.uv; o.fog=ComputeFogFactor(p.positionCS.z); o.shadow=ComputeScreenPos(p.positionCS); return o; }
      float Hash3(float3 p) { p=frac(p*.1031); p+=dot(p,p.yzx+33.33); return frac((p.x+p.y)*p.z); }
      float Noise3(float3 p) {
        float3 g=floor(p), f=frac(p); f=f*f*(3-2*f);
        float a=lerp(Hash3(g),Hash3(g+float3(1,0,0)),f.x);
        float b=lerp(Hash3(g+float3(0,1,0)),Hash3(g+float3(1,1,0)),f.x);
        float c=lerp(Hash3(g+float3(0,0,1)),Hash3(g+float3(1,0,1)),f.x);
        float d=lerp(Hash3(g+float3(0,1,1)),Hash3(g+float3(1,1,1)),f.x);
        return lerp(lerp(a,b,f.y),lerp(c,d,f.y),f.z);
      }
      float Filter(float3 p) {return 1-smoothstep(.09,.55,max(length(ddx(p)),length(ddy(p))));}
      float SmoothNoise(float3 p) {return lerp(.5,Noise3(p),Filter(p));}
      // Smooth 3D cellular creases, with no UV seams or frame-dependent grain.
      float Crease(float3 p) {
        float3 g=floor(p),f=frac(p); float a=10,b=10;
        [loop] for(int z=-1;z<=1;z++) [loop] for(int y=-1;y<=1;y++) [loop] for(int x=-1;x<=1;x++) {
          float3 k=float3(x,y,z), c=g+k;
          float3 r=k+.18+.64*float3(Hash3(c),Hash3(c+19.71),Hash3(c+53.2))-f;
          float d=dot(r,r);if(d<a){b=a;a=d;}else b=min(b,d);
        }
        return lerp(.65,smoothstep(.025,.19,sqrt(b)-sqrt(a)),Filter(p));
      }
      half4 Frag(V i, FRONT_FACE_TYPE face:FRONT_FACE_SEMANTIC):SV_Target {
        float3 p=i.os;
        float3 n=normalize(i.n)*IS_FRONT_VFACE(face,1.0,-1.0);
        float3 dx=ddx(i.ws), dy=ddy(i.ws); float h; float3 color; float rough; float3 specColor;
        float3 originalSlope=0;
        if(_Weapon>.5) {
          color=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb*_BaseTint.rgb;
          rough=saturate(SAMPLE_TEXTURE2D(_RoughMap,sampler_RoughMap,i.uv).r);
          specColor=lerp(float3(.04,.04,.04),SAMPLE_TEXTURE2D(_SpecMap,sampler_SpecMap,i.uv).rgb,.75);
          float broad=SmoothNoise(p*24), mid=SmoothNoise(p*180), micro=SmoothNoise(p*850);
          h=.35*mid+.09*micro+.12*broad;
          color*=lerp(.91,1.07,mid)*lerp(.96,1.04,micro);
          rough=saturate(rough+(mid-.5)*.08);
          float2 du=ddx(i.uv), dv=ddy(i.uv);float detUV=du.x*dv.y-du.y*dv.x;
          float3 ts=SAMPLE_TEXTURE2D(_NormalMap,sampler_NormalMap,i.uv).rgb*2-1;
          if(abs(detUV)>1e-10) {
            float3 tr=(dx*dv.y-dy*du.y)*sign(detUV), br=(dy*du.x-dx*dv.x)*sign(detUV);
            float3 t=SafeNormalize(tr-n*dot(n,tr));float3 bt=SafeNormalize(cross(n,t));
            bt*=dot(bt,br)<0?-1:1;
            originalSlope=(t*ts.x+bt*ts.y)/max(.2,ts.z);
          }
        } else {
          float macro=SmoothNoise(p*2.4), mid=SmoothNoise(p*13+9.3), fine=SmoothNoise(p*49+17.3), micro=SmoothNoise(p*215+31.1);
          float scales=Crease(p*26+float3(mid,mid*.6,fine)*.37);
          h=.18*mid+.48*scales+.13*fine+.035*micro;
          float3 olive=_BaseTint.rgb;
          float3 charcoal=olive*float3(.48,.51,.38);
          float3 ochre=olive*float3(1.44,1.23,.75);
          color=lerp(charcoal,ochre,smoothstep(.19,.81,macro));
          color*=lerp(.74,1.23,mid)*lerp(.77,1.07,scales)*lerp(.89,1.14,fine)*lerp(.96,1.045,micro);
          rough=saturate(.79-.20*scales+(mid-.5)*.12);
          specColor=float3(.045,.045,.04);
        }
        float3 r1=cross(dy,n), r2=cross(n,dx);float det=dot(dx,r1);
        float3 grad=(r1*ddx(h)+r2*ddy(h))/max(abs(det),1e-10)*sign(det);
        float3 slope=originalSlope*.8-grad*_BumpDepth;
        n=normalize(n+slope/max(1,length(slope)*.65));
        #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
          Light light=GetMainLight(i.shadow);
        #else
          Light light=GetMainLight(TransformWorldToShadowCoord(i.ws));
        #endif
        float3 view=SafeNormalize(GetWorldSpaceViewDir(i.ws)), halfDir=SafeNormalize(view+light.direction);
        float ndl=saturate(dot(n,light.direction)), smoothness=1-rough;
        float3 direct=light.color*(light.distanceAttenuation*light.shadowAttenuation);
        float3 ambient=max(SampleSH(n),float3(.12,.12,.12));
        float spec=pow(saturate(dot(n,halfDir)),lerp(8,100,smoothness))*lerp(.32,1.4,smoothness);
        return half4(MixFog(color*(ambient+direct*ndl)+direct*spec*specColor*ndl,i.fog),1);
      }
      ENDHLSL
    }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment DepthFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection, _LightPosition;
            struct A {float4 pos:POSITION;float3 normal:NORMAL;};
            float4 ShadowVert(A a):SV_POSITION {
                float3 p=TransformObjectToWorld(a.pos.xyz), n=TransformObjectToWorldNormal(a.normal);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 l=normalize(_LightPosition-p);
                #else
                    float3 l=_LightDirection;
                #endif
                float4 clipPos=TransformWorldToHClip(ApplyShadowBias(p,n,l));
                #if UNITY_REVERSED_Z
                    clipPos.z=min(clipPos.z,clipPos.w*UNITY_NEAR_CLIP_VALUE);
                #else
                    clipPos.z=max(clipPos.z,clipPos.w*UNITY_NEAR_CLIP_VALUE);
                #endif
                return clipPos;
            }
            half4 DepthFrag():SV_Target {return 0;}
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            float4 DepthVert(float4 p:POSITION):SV_POSITION {return TransformObjectToHClip(p.xyz);}
            half4 DepthFrag():SV_Target {return 0;}
            ENDHLSL
        }
    }
    FallBack Off
}
