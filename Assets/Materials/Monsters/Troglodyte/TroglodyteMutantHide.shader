Shader "Unlimited/Mobs/TroglodyteMutantHide"
{
 Properties
 {
    _BaseMap("Original 64x64 albedo", 2D) = "white" {}
    _Surface("Material type", Float) = 0
    _BumpDepth("Procedural relief (meters)",Range(0,.05)) = .008
 }
 SubShader
 {
    Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
    Cull Off
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    CBUFFER_START(UnityPerMaterial)
    float _Surface, _BumpDepth;
    CBUFFER_END
    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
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
      struct A { float4 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; float4 rest:TEXCOORD2; };
      struct V { float4 pos:SV_POSITION; float3 ws:TEXCOORD0; float3 rest:TEXCOORD1; half3 n:TEXCOORD2; half fog:TEXCOORD3; float4 shadow:TEXCOORD4; float2 uv:TEXCOORD5; };
      V Vert(A a) {
        V o; VertexPositionInputs p=GetVertexPositionInputs(a.pos.xyz); o.pos=p.positionCS;o.ws=p.positionWS;
        o.uv=a.uv; o.rest=a.rest.w>.5?a.rest.xyz:a.pos.xyz;
        o.n=TransformObjectToWorldNormal(a.normal);o.fog=ComputeFogFactor(p.positionCS.z);o.shadow=ComputeScreenPos(p.positionCS);return o;
      }
      float Hash3(float3 p) {p=frac(p*.1031);p+=dot(p,p.yzx+33.33);return frac((p.x+p.y)*p.z);}
      float Noise3(float3 p) {
        float3 g=floor(p),f=frac(p);f=f*f*(3-2*f);
        float a=lerp(Hash3(g),Hash3(g+float3(1,0,0)),f.x);
        float b=lerp(Hash3(g+float3(0,1,0)),Hash3(g+float3(1,1,0)),f.x);
        float c=lerp(Hash3(g+float3(0,0,1)),Hash3(g+float3(1,0,1)),f.x);
        float d=lerp(Hash3(g+float3(0,1,1)),Hash3(g+float3(1,1,1)),f.x);
        return lerp(lerp(a,b,f.y),lerp(c,d,f.y),f.z);
      }
      float Filter(float3 p) {return 1-smoothstep(.18,.72,max(length(ddx(p)),length(ddy(p))));}
      float SN(float3 p) {return lerp(.5,Noise3(p),Filter(p));}
      float Band(float x,float a,float b,float e) {return smoothstep(a-e,a+e,x)*(1-smoothstep(b-e,b+e,x));}
      half4 Frag(V i, FRONT_FACE_TYPE face:FRONT_FACE_SEMANTIC):SV_Target {
        // Continuous 3D bind-space coordinate, generated from the mesh on the device.
        // Adjacent UV islands have the same coordinates, and the pattern follows the rig.
        float3 p=i.rest;
        float3 n=normalize(i.n)*IS_FRONT_VFACE(face,1.0,-1.0);
        float3 dx=ddx(i.ws),dy=ddy(i.ws);
        float3 color,specColor;float rough,h;
        float macro=SN(p*6+3.4);
        float broad=SN(p*23+11.7);
        float medium=SN(p*58+19.2);
        float fine=SN(p*156+42.6);
        float micro=SN(p*425+69.2);
        float3 q=p+float3(SN(p*12+7),SN(p*12+19),SN(p*12+33))*.035;
        // Short, softly rounded interconnected leather folds, not painted stripes.
        float ridge=SN(q*float3(78,32,82)+31.4);
        float crease=(1-smoothstep(.018,.095,abs(ridge-.5)))*smoothstep(.30,.74,broad)*Filter(q*78);
        float pore=smoothstep(.66,.9,SN(q*242+88.1))*Filter(q*242);
        // Preserve the source pigmentation, UVs, eyes and teeth. Only
        // continuous, antialiased procedural detail is added on the GPU.
        float3 nativeColor=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb;
        if(_Surface<.5)
        {
          float variation=lerp(.89,1.16,broad)*lerp(.88,1.14,medium);
          variation*=lerp(.94,1.08,fine)*lerp(.98,1.02,micro);
          variation*=1-.10*crease-.045*pore;
          color=nativeColor*clamp(1+5*(variation-1),.25,2.25);
          h=.14*macro+.24*broad+.30*medium+.22*fine+.08*micro-.19*crease-.09*pore;
          rough=saturate(.70-.20*medium+.15*crease);
          specColor=float3(.065,.058,.050);
        } else {
          color=nativeColor*lerp(.97,1.03,fine);
          h=.07*medium+.06*fine+.025*micro;
          rough=.48+.12*medium;specColor=float3(.10,.09,.075);
        }
        // Surface-gradient bump in world metres. Preserve the 5x relief scale
        // without adding image maps or geometry.
        float3 r1=cross(dy,n),r2=cross(n,dx);float det=dot(dx,r1);
        float3 grad=(r1*ddx(h)+r2*ddy(h))/max(abs(det),1e-10)*sign(det);
        float3 slope=-grad*_BumpDepth*(_Surface<.5?5.0:1.0);
        n=normalize(n+slope/max(1,length(slope)*.35));
        #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
          Light light=GetMainLight(i.shadow);
        #else
          Light light=GetMainLight(TransformWorldToShadowCoord(i.ws));
        #endif
        float3 view=SafeNormalize(GetWorldSpaceViewDir(i.ws)),halfDir=SafeNormalize(view+light.direction);
        float ndl=saturate(dot(n,light.direction)),smoothness=1-rough;
        float3 direct=light.color*(light.distanceAttenuation*light.shadowAttenuation);
        float3 ambient=max(SampleSH(n),float3(.22,.22,.22));
        float spec=pow(saturate(dot(n,halfDir)),lerp(8,100,smoothness))*lerp(.40,1.7,smoothness);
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
