Shader "Unlimited/Mobs/ProceduralTroglodyteTroll"
{
 Properties
 {
    _Surface("Material type", Float) = 0
    [NoScaleOffset] _BaseMap("Native 64x64 albedo", 2D) = "white" {}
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
        o.rest=a.rest.w>.5?a.rest.xyz:a.pos.xyz; o.uv=a.uv;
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
        float macro=SN(p*7+3.4);
        float broad=SN(p*32+11.7);
        float mid=SN(p*92+19.2);
        float fine=SN(p*228+42.6);
        float micro=SN(p*560+69.2);
        float3 q=p+float3(SN(p*18+7),SN(p*18+19),SN(p*18+33))*.022;
        float ridge=SN(q*float3(110,58,101)+31.4);
        float crease=(1-smoothstep(.025,.11,abs(ridge-.5)))*smoothstep(.24,.72,broad)*Filter(q*110);
        if(_Surface>1.5) {
          // Forged metal, entirely procedural. No albedo/normal/specular maps.
          color=lerp(float3(.085,.105,.125),float3(.34,.39,.44),broad)*lerp(.83,1.15,fine);
          h=.16*mid+.10*fine+.04*micro;rough=.31+.22*broad;
          specColor=float3(.30,.36,.42);
        } else {
          // Preserve the native UV-mapped 64x64 skin, armour and accessories.
          // Only the colour foundation is sampled; all additional surface
          // detail (including normals and roughness) is generated on-device.
          float3 nativeColor=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb;
          float gear=saturate((nativeColor.r-nativeColor.b)*5.0);
          color=nativeColor;
          color*=lerp(.78,1.23,macro)*lerp(.70,1.28,broad)*lerp(.77,1.23,mid)*lerp(.86,1.14,fine);
          color*=1-.25*crease;
          h=.12*broad+.36*mid+.23*fine+.10*micro-.20*crease;
          rough=saturate(.75-.22*mid+.10*crease);
          specColor=lerp(float3(.055,.06,.05),float3(.12,.10,.05),gear);
        }
        // Surface-gradient bump in world metres. Preserve the 5x relief scale
        // of the troll body without any baked procedural relief maps.
        float3 r1=cross(dy,n),r2=cross(n,dx);float det=dot(dx,r1);
        float3 grad=(r1*ddx(h)+r2*ddy(h))/max(abs(det),1e-10)*sign(det);
        float3 slope=-grad*_BumpDepth;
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
