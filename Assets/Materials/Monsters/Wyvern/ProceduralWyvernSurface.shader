Shader "Unlimited/Mobs/ProceduralWyvernSurface"
{
    Properties
    {
        _UnlimitedHueVariant ("Species palette", Float) = 0
        [NoScaleOffset] _BaseMap ("Original colors (64x64)", 2D) = "white" {}
        [NoScaleOffset] _OriginalNormal ("Original surface normal (64x64 RGB)", 2D) = "bump" {}
        [NoScaleOffset] _OriginalRoughMetal ("Original roughness / metal (64x64)", 2D) = "white" {}
        _BaseTint ("Original material color", Color) = (1,1,1,1)
        [NoScaleOffset] _EmissionMap ("Original emission (64x64)", 2D) = "black" {}
        _EmissionStrength ("Original emission strength", Float) = 0
        _UseNormalMap ("Original normal present", Float) = 1
        _UseRoughMetalMap ("Original rough/metal present", Float) = 1
        _RoughnessFactor ("Original roughness factor", Range(0,1)) = 1
        _MetallicFactor ("Original metallic factor", Range(0,1)) = 1
        _OriginalNormalStrength ("Original relief strength", Range(0,2)) = 1
        _NormalYSign ("Original normal Y sign", Float) = -1
        _PatternScale ("Pattern scale", Range(0.25,4)) = 1
        _BumpDepth ("Relief depth (meters)", Range(0,0.3)) = 0.06
        _LargeCrackWidth ("Fracture width", Range(0.1,2)) = 0.5
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _UnlimitedHueVariant;
        float _PatternScale, _BumpDepth, _LargeCrackWidth;
        float _OriginalNormalStrength, _NormalYSign;
        float4 _BaseTint;
        float _EmissionStrength;
        float _UseNormalMap, _UseRoughMetalMap, _RoughnessFactor, _MetallicFactor;
        CBUFFER_END
        TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_OriginalNormal); SAMPLER(sampler_OriginalNormal);
        TEXTURE2D(_OriginalRoughMetal); SAMPLER(sampler_OriginalRoughMetal);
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
            // Closest two seeds, random cell color and an angular surface slope within the cell.
            float3 Cells(float2 p, float seed, out float2 local) {
                float2 g=floor(p), f=frac(p); float a=100,b=100,id=0; local=0;
                [unroll] for(int y=-1;y<=1;y++) { [unroll] for(int x=-1;x<=1;x++) {
                    float2 k=float2(x,y), c=g+k+seed;
                    float2 r=k+0.18+0.64*float2(MobHash(c),MobHash(c+float2(19.3,7.1)))-f;
                    float d=dot(r,r); if(d<a){b=a;a=d;local=r;id=MobHash(c+37.1);}else b=min(b,d);
                }}
                return float3(sqrt(a),max(0,sqrt(b)-sqrt(a)),id);
            }
            float DetailFade(float2 p) { return 1-smoothstep(.14,.65,max(length(ddx(p)),length(ddy(p)))); }
            float Crack(float d,float lo,float hi,float aa) { return 1-smoothstep(lo,hi+min(aa,hi),d); }
            // Procedural surface detail is height only; original albedo owns every RGB value.
            float CrystalHeight(float2 p) {
                float2 l1,l2,l3; float3 a=Cells(p*14,17,l1);
                float3 b=Cells(p*47+3.4,95,l2), d=Cells(p*92+7.1,117,l3);
                float detail=DetailFade(p*47), micro=DetailFade(p*92);
                float fracture=Crack(a.y,.025*_LargeCrackWidth,.065*_LargeCrackWidth,fwidth(a.y))*DetailFade(p*14);
                float fine=Crack(b.y,.02,.07,fwidth(b.y))*detail;
                float facet=dot(l2,float2(cos(b.z*6.283),sin(b.z*6.283)))*detail;
                float fineFacet=dot(l3,float2(cos(d.z*6.283),sin(d.z*6.283)))*micro;
                float grain=Noise(p*115+8.2)*micro;
                return .15*facet+.06*fineFacet+.035*grain-.28*fracture-.07*fine;
            }
            half4 Frag(V i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC):SV_Target {
                // Unity automatically performs the sRGB-to-linear conversion on the albedo map.
                float3 color=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb * _BaseTint.rgb;
                float hi=max(color.r,max(color.g,color.b));
                float lo=min(color.r,min(color.g,color.b));
                float chroma=(hi-lo)/max(hi,0.0001);
                float lum=dot(color,float3(.2126,.7152,.0722));
                if (_UnlimitedHueVariant > .5 && _UnlimitedHueVariant < 1.5)
                {
                    float mask=smoothstep(.025,.14,hi);
                    color=lerp(color,lum*float3(1.65,.94,.19),mask);
                }
                else if (_UnlimitedHueVariant > 1.5 && _UnlimitedHueVariant < 2.5)
                {
                    float mask=smoothstep(.12,.38,chroma)*smoothstep(.025,.12,hi);
                    color=lerp(color,hi*float3(.10,.40,1.0),mask);
                }
                else if (_UnlimitedHueVariant > 2.5)
                {
                    float mask=smoothstep(.12,.40,chroma)*smoothstep(.02,.25,(color.r-max(color.g,color.b))/max(hi,.0001));
                    color=lerp(color,hi*float3(.16,.85,.045),mask);
                }

                float3 rm=SAMPLE_TEXTURE2D(_OriginalRoughMetal,sampler_OriginalRoughMetal,i.uv).rgb;
                float smoothness=saturate(1-lerp(1,rm.g,_UseRoughMetalMap)*_RoughnessFactor), metallic=saturate(lerp(1,rm.b,_UseRoughMetalMap)*_MetallicFactor);
                float height=CrystalHeight(i.uv*_PatternScale);
                float3 n=normalize(i.n)*IS_FRONT_VFACE(face,1.0,-1.0), dx=ddx(i.ws), dy=ddy(i.ws);
                float2 du=ddx(i.uv), dv=ddy(i.uv);
                float3 originalTS=SAMPLE_TEXTURE2D(_OriginalNormal,sampler_OriginalNormal,i.uv).rgb*2-1;
                originalTS.y*=_NormalYSign;
                originalTS.xy*=_OriginalNormalStrength*_UseNormalMap;
                float3 originalSlope=0;
                float uvDet=du.x*dv.y-du.y*dv.x;
                // Reconstruct a tangent frame from UV derivatives. No imported tangents required.
                // Use the derivative of V to preserve mirrored UV island handedness.
                if(abs(uvDet)>1e-10) {
                    float3 tangentRaw=(dx*dv.y-dy*du.y)*sign(uvDet);
                    float3 bitangentRaw=(dy*du.x-dx*dv.x)*sign(uvDet);
                    float3 tangent=SafeNormalize(tangentRaw-n*dot(n,tangentRaw));
                    float3 bitangent=SafeNormalize(cross(n,tangent));
                    bitangent*=dot(bitangent,bitangentRaw)<0 ? -1 : 1;
                    originalSlope=(tangent*originalTS.x+bitangent*originalTS.y)/max(.20,originalTS.z);
                }
                // Add slopes in the same world-space tangent plane: original normal detail
                // and multi-scale procedural cracks/facets both affect the final normal.
                float3 r1=cross(dy,n), r2=cross(n,dx); float det=dot(dx,r1);
                float3 grad=(r1*ddx(height)+r2*ddy(height))/max(abs(det),1e-10)*sign(det);
                float3 slope=originalSlope-grad*_BumpDepth;
                n=normalize(n+slope/max(1,length(slope)*.60));
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    Light mainLight=GetMainLight(i.screenShadow);
                #else
                    Light mainLight=GetMainLight(TransformWorldToShadowCoord(i.ws));
                #endif
                float3 view=SafeNormalize(GetWorldSpaceViewDir(i.ws)), halfDir=SafeNormalize(view+mainLight.direction);
                float ndl=saturate(dot(n,mainLight.direction));
                float3 ambient=max(SampleSH(n),float3(.15,.15,.15));
                float spec=pow(saturate(dot(n,halfDir)),lerp(8,100,smoothness))*lerp(.08,.55,smoothness);
                float3 light=mainLight.color*(mainLight.distanceAttenuation*mainLight.shadowAttenuation);
                float3 specColor=lerp(float3(.04,.04,.04),color,metallic);
                float3 finalColor=color*(ambient+light*ndl)*(1-metallic*.55)+light*spec*specColor;
                finalColor+=SAMPLE_TEXTURE2D(_EmissionMap,sampler_EmissionMap,i.uv).rgb*_EmissionStrength;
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
