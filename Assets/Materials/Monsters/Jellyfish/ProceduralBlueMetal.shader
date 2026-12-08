Shader "Unlimited/Mobs/ProceduralBlueMetal"
{
    Properties
    {
        _PatternScale ("Pattern scale", Range(0.25,4)) = 1
        _BumpDepth ("Relief depth (meters)", Range(0,0.06)) = 0.0015
        _Smoothness ("Smoothness", Range(0,1)) = 0.78
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _PatternScale, _BumpDepth, _Smoothness;
        CBUFFER_END
        ENDHLSL
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct A { float4 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; };
            struct V { float4 pos:SV_POSITION; float3 ws:TEXCOORD0; half3 n:TEXCOORD1; float2 uv:TEXCOORD2; half fog:TEXCOORD3; float4 screenShadow:TEXCOORD4; };
            V Vert(A a) {
                V o; VertexPositionInputs p=GetVertexPositionInputs(a.pos.xyz);
                o.pos=p.positionCS; o.ws=p.positionWS; o.n=TransformObjectToWorldNormal(a.normal);
                o.uv=a.uv; o.fog=ComputeFogFactor(p.positionCS.z); o.screenShadow=ComputeScreenPos(p.positionCS); return o;
            }
            // UV coordinates are carried by skinned vertices: the pattern stays attached to the moving skin.
            float MobHash(float2 p) { float3 q=frac(float3(p.x,p.y,p.x)*float3(.1031,.1030,.0973)); q+=dot(q,q.yzx+33.33); return frac((q.x+q.y)*q.z); }
            float Noise(float2 p) { float2 g=floor(p), f=frac(p); f=f*f*(3-2*f); return lerp(lerp(MobHash(g),MobHash(g+float2(1,0)),f.x),lerp(MobHash(g+float2(0,1)),MobHash(g+1),f.x),f.y); }
            float DetailFade(float2 p) { return 1-smoothstep(.14,.65,max(length(ddx(p)),length(ddy(p)))); }
            void Metal(float2 uv,out float3 c,out float h) {
                float broad=Noise(uv*8+11);
                float2 brushedUV=uv*float2(180,26);
                float brush=(Noise(brushedUV+13)-.5)*DetailFade(brushedUV);
                float grain=(Noise(uv*245+7)-.5)*DetailFade(uv*245);
                c=lerp(float3(.035,.19,.43),float3(.10,.42,.81),broad);
                c*=1+brush*.16+grain*.065;
                h=brush*.23+grain*.045;
            }
            half4 Frag(V i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC):SV_Target {
                float2 p=i.uv*_PatternScale; float3 color; float height;
                Metal(p,color,height);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color=SRGBToLinear(saturate(color));
                #endif
                float3 n=normalize(i.n)*IS_FRONT_VFACE(face,1.0,-1.0), dx=ddx(i.ws), dy=ddy(i.ws);
                float3 r1=cross(dy,n), r2=cross(n,dx); float det=dot(dx,r1);
                float3 grad=(r1*ddx(height)+r2*ddy(height))/max(abs(det),1e-10)*sign(det);
                float3 bump=grad*_BumpDepth; n=normalize(n-bump/max(1,length(bump)*.60));
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    Light mainLight=GetMainLight(i.screenShadow);
                #else
                    Light mainLight=GetMainLight(TransformWorldToShadowCoord(i.ws));
                #endif
                float3 view=SafeNormalize(GetWorldSpaceViewDir(i.ws)), halfDir=SafeNormalize(view+mainLight.direction);
                float ndl=saturate(dot(n,mainLight.direction));
                float3 ambient=max(SampleSH(n),float3(.15,.15,.15));
                float fresnel=pow(1-saturate(dot(n,view)),5);
                float3 f0=lerp(color,float3(.72,.86,1),fresnel);
                float spec=pow(saturate(dot(n,halfDir)),lerp(12,180,_Smoothness))*2.2;
                float3 light=mainLight.color*(mainLight.distanceAttenuation*mainLight.shadowAttenuation);
                float3 reflected=reflect(-view,n);
                float3 env=max(SampleSH(reflected),float3(.12,.12,.12));
                float3 finalColor=color*(ambient+light*ndl)*.24+f0*(env*.90+light*spec);
                return half4(MixFog(finalColor,i.fog),1);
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
