Shader "Unlimited/Mobs/ProceduralFoxFur"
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
            // Continuous UV-anchored fur. Five hair scales remain visible as
            // the finer layers filter out, rather than degenerating into noise.
            float FurStrands(float2 q, float seed, float width)
            {
                // Filter across the hair, independently of its length.
                float aa=max(abs(ddx(q.x)),abs(ddy(q.x)));
                float along=max(abs(ddx(q.y)),abs(ddy(q.y)));
                float fade=(1-smoothstep(.25,.90,aa))*(1-smoothstep(.28,1.0,along));
                float col=floor(q.x);
                float shift=MobHash(float2(col,seed))*.34-.17;
                float dist=abs(frac(q.x)-.5-shift);
                float taper=lerp(.65,1.25,Noise(float2(col+seed,q.y)));
                float halfWidth=width*taper;
                float blur=max(.012,aa*.5);
                float ridge=1-smoothstep(max(0,halfWidth-blur),halfWidth+blur,dist);
                ridge*=saturate(halfWidth/max(halfWidth,blur));
                float variation=lerp(.38,1.0,Noise(float2(col+seed*3.1,q.y*.83)));
                return (ridge*variation-.23)*fade;
            }
            void Fur(float2 uv,out float3 c,out float h)
            {
                float broad=Noise(uv*7+11);
                // Irregular curved tufts: warp all scales together, with
                // independent seeds so long hairs do not form a rigid comb.
                float2 flow=uv;
                flow.x+=.017*(Noise(uv*float2(13,20)+7)-.5);
                flow.x+=.0035*(Noise(uv*float2(53,29)+18)-.5);
                flow.y+=.006*(Noise(uv*9+31)-.5);
                // Bridge broad color patches and individual hairs with smooth,
                // non-granular groups of interleaved fur. Independent wavelengths
                // and mild domain warping keep these from reading as a grid.
                float2 middleUV=flow+float2(0.006,-0.004)*(Noise(flow*19+23.7)-.5);
                float2 midA=middleUV*float2(23,15)+float2(14.1,3.7);
                float2 midB=middleUV*float2(43,28)+float2(5.4,21.9);
                float2 midC=middleUV*float2(76,46)+float2(31.6,8.1);
                float midCloud=(Noise(midA)-.5)*DetailFade(midA);
                float midTufts=(Noise(midB)-.5)*DetailFade(midB);
                float midFlow=(Noise(midC)-.5)*DetailFade(midC);
                float middle=midCloud*.52+midTufts*.36+midFlow*.24;
                float2 tuftUV=flow*float2(95,17);
                float tuft=(Noise(tuftUV+8)-.5)*DetailFade(tuftUV);
                float guard=FurStrands(flow*float2(235,32)+float2(1.7,13),19.4,.16);
                float fine=FurStrands(flow*float2(480,61)+float2(4.3,7),43.1,.115);
                float down=FurStrands(flow*float2(920,112)+float2(9.2,17),71.8,.11);
                float2 microFlow=flow;
                microFlow.x+=.0012*(Noise(uv*float2(81,47)+5.2)-.5);
                float micro=FurStrands(microFlow*float2(1450,173)+float2(3.5,29),89.2,.105);
                float fuzz=FurStrands(microFlow*float2(2180,240)+float2(17,49),127.7,.095);
                c=lerp(float3(.24,.075,.025),float3(.87,.37,.09),smoothstep(.12,.85,broad));
                c=lerp(c,float3(.95,.79,.58),smoothstep(.72,.93,broad));
                // Mid-scale tonal contrast shows through the existing fine fur.
                // The macro palette and all five hair layers stay unchanged.
                c*=1+middle*.72;
                c+=float3(.11,.065,.025)*max(0,middle);
                // Dark roots, individual warm guard hairs and pale fine tips.
                c*=1+tuft*.25+guard*.40+fine*.44+down*.34+micro*.27+fuzz*.19;
                c+=float3(.12,.075,.035)*(max(0,guard)*.42+max(0,fine)*.32);
                c+=float3(.14,.105,.065)*(max(0,down)*.28+max(0,micro)*.20+max(0,fuzz)*.12);
                h=middle*.12+tuft*.10+guard*.22+fine*.16+down*.085+micro*.043+fuzz*.022;
            }
            half4 Frag(V i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC):SV_Target {
                float2 p=i.uv*_PatternScale; float3 color; float height;
                Fur(p,color,height);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color=SRGBToLinear(saturate(color));
                #endif
                float3 n=normalize(i.n)*IS_FRONT_VFACE(face,1.0,-1.0), dx=ddx(i.ws), dy=ddy(i.ws);
                float3 r1=cross(dy,n), r2=cross(n,dx); float det=dot(dx,r1);
                float3 grad=(r1*ddx(height)+r2*ddy(height))/max(abs(det),1e-10)*sign(det);
                float3 bump=grad*_BumpDepth; n=normalize(n-bump/max(1,length(bump)*1.8));
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    Light mainLight=GetMainLight(i.screenShadow);
                #else
                    Light mainLight=GetMainLight(TransformWorldToShadowCoord(i.ws));
                #endif
                float3 view=SafeNormalize(GetWorldSpaceViewDir(i.ws)), halfDir=SafeNormalize(view+mainLight.direction);
                float ndl=saturate(dot(n,mainLight.direction));
                float3 ambient=max(SampleSH(n),float3(.15,.15,.15));
                float fresnel=pow(1-saturate(dot(n,view)),5);
                float spec=pow(saturate(dot(n,halfDir)),lerp(12,180,_Smoothness))*2.2;
                float3 light=mainLight.color*(mainLight.distanceAttenuation*mainLight.shadowAttenuation);
                float3 finalColor=color*(ambient+light*ndl)*.85+light*spec*.035+color*fresnel*.16;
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
