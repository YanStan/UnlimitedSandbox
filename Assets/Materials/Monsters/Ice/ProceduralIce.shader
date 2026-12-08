Shader "Unlimited/Mobs/ProceduralIce"
{
    Properties
    {
        _PatternScale ("Pattern scale", Range(0.25,4)) = 1
        _BumpDepth ("Relief depth (meters)", Range(0,0.06)) = 0.009
        _LargeCrackWidth ("Large ice crack width", Range(0.1,2)) = 0.5
        _Smoothness ("Smoothness", Range(0,1)) = 0.76
        _FractureDetail ("Fine fracture detail", Range(0,2)) = 1.0
        _IceDepth ("Blue ice depth", Range(0,1)) = 0.7
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _PatternScale, _BumpDepth, _LargeCrackWidth, _Smoothness;
        float _FractureDetail, _IceDepth;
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
            // True distance to the bisector of the two closest sites. Unlike F2-F1,
            // the crack width is not inflated where adjacent random sites are close.
            float3 Cells(float2 p, float seed, out float2 local) {
                float2 g=floor(p), f=frac(p);
                float a=100,b=100,id=0; float2 nearest=0,second=0;
                [unroll] for(int y=-1;y<=1;y++) { [unroll] for(int x=-1;x<=1;x++) {
                    float2 k=float2(x,y), c=g+k+seed;
                    float2 r=k+0.10+0.80*float2(MobHash(c),MobHash(c+float2(19.3,7.1)))-f;
                    float d=dot(r,r);
                    if(d<a) { b=a;second=nearest;a=d;nearest=r;id=MobHash(c+37.1); }
                    else if(d<b) { b=d;second=r; }
                }}
                local=nearest;
                float edge=max(0,(b-a)/(2*max(length(second-nearest),.001)));
                return float3(sqrt(a),edge,id);
            }
            float DetailFade(float2 p) {
                return 1-smoothstep(.12,.58,max(length(ddx(p)),length(ddy(p))));
            }
            // Subpixel cracks lose coverage instead of becoming oversized blue bands.
            float ThinLine(float d,float width) {
                float aa=max(fwidth(d),.0001);
                float coverage=min(1,2*width/aa);
                return (1-smoothstep(max(0,width-aa*.5),width+aa*.5,d))*coverage;
            }
            float Facet(float2 local,float id) {
                float angle=id*6.2831853;
                return dot(local,float2(cos(angle),sin(angle)));
            }
            void Ice(float2 p,out float3 c,out float h,out float frost,out float fissure) {
                // UV-based domain warping stays locked to the skinned surface.
                float2 warp=p+.026*float2(Noise(p*8.2+2.1)-.5,Noise(p*8.2+33.7)-.5);
                float2 majorUV=warp*7.2;
                float2 minorUV=float2(warp.x*.88+warp.y*.29,warp.y*1.12-warp.x*.21)*24;
                float2 facetUV=p*54+float2(6.1,2.7), microUV=p*112+float2(8.7,15.4);
                float2 l1,l2,l3,l4;
                float3 a=Cells(majorUV,17,l1), b=Cells(minorUV,53,l2);
                float3 d=Cells(facetUV,121,l3), e=Cells(microUV,197,l4);
                float ma=DetailFade(majorUV), mb=DetailFade(minorUV), md=DetailFade(facetUV), me=DetailFade(microUV);
                float widthNoise=Noise(p*34+41.7);
                float continuity=lerp(.24,1,smoothstep(.20,.62,Noise(p*11.8+12.4)));
                float w=.016*_LargeCrackWidth*lerp(.65,1.35,widthNoise);
                float big=ThinLine(a.y,w)*ma*continuity;
                float shoulder=max(0,ThinLine(a.y,w*2.8)-big)*ma*.44;
                float small=ThinLine(b.y,.0065*lerp(.7,1.35,widthNoise))*mb;
                float chip=ThinLine(d.y,.009)*md;
                float micro=ThinLine(e.y,.011)*me;
                // Two additional hairline layers inside the existing microfacets.
                // Reuse the same cellular evaluations, so no extra Voronoi loops.
                float hairA=ThinLine(d.y,.0055)*md;
                float hairB=ThinLine(e.y,.0038)*me;
                float hair=saturate((hairA*.88+hairB*.76)*(.60+.40*widthNoise)*_FractureDetail);
                float coarsePlane=Facet(l1,a.z)*ma;
                float facetA=Facet(l3,d.z)*md;
                float facetB=Facet(l4,e.z)*me;
                float cloud=Noise(p*5.6+19.3);
                float vapor=Noise(p*16.4+4.7);
                frost=smoothstep(.48,.82,cloud*.58+vapor*.42);
                float depth=saturate(.26+.57*cloud+.22*(1-a.z));
                float3 deepIce=lerp(float3(.28,.63,.80),float3(.095,.39,.66),_IceDepth);
                float3 clearIce=float3(.49,.80,.94);
                c=lerp(deepIce,clearIce,depth);
                c=lerp(c,float3(.83,.95,1),frost*.60);
                // Broken crystalline planes, not stone-like brown/white polygon tiles.
                c*=clamp(1+coarsePlane*.09+facetA*.24+facetB*.13,.78,1.20);
                c=lerp(c,float3(.14,.47,.71),small*.62);
                c=lerp(c,float3(.025,.19,.52),big*.92);
                c=lerp(c,float3(.68,.92,.99),shoulder);
                c=lerp(c,float3(.30,.63,.82),chip*.18*_FractureDetail);
                c=lerp(c,float3(.91,.98,1),micro*.17*_FractureDetail);
                c=lerp(c,float3(.018,.19,.60),hair*.94);
                // Large fractures are narrow grooves; dense angular microfractures
                // change normals strongly without making the albedo look like paving.
                h=.055*coarsePlane + _FractureDetail*(.27*facetA+.11*facetB-.065*chip-.035*micro)
                    -.14*big-.07*small+.047*shoulder-.022*hair;
                fissure=saturate(big+small*.40+hair*.22);
            }
            half4 Frag(V i):SV_Target {
                float2 p=i.uv*_PatternScale; float3 color; float height,frost,fissure;
                Ice(p,color,height,frost,fissure);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color=SRGBToLinear(saturate(color));
                #endif
                float3 geometricNormal=normalize(i.n);
                float3 n=geometricNormal, dx=ddx(i.ws), dy=ddy(i.ws);
                float3 r1=cross(dy,n), r2=cross(n,dx); float det=dot(dx,r1);
                float3 grad=(r1*ddx(height)+r2*ddy(height))/max(abs(det),1e-10)*sign(det);
                float3 bump=grad*_BumpDepth;
                n=normalize(n-bump/max(1,length(bump)*.65));
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    Light mainLight=GetMainLight(i.screenShadow);
                #else
                    Light mainLight=GetMainLight(TransformWorldToShadowCoord(i.ws));
                #endif
                float3 view=SafeNormalize(GetWorldSpaceViewDir(i.ws));
                float3 halfDir=SafeNormalize(view+mainLight.direction);
                float ndl=saturate(dot(n,mainLight.direction));
                float rawNdl=dot(geometricNormal,mainLight.direction);
                float3 ambient=max(SampleSH(n),float3(.13,.15,.18));
                float3 light=mainLight.color*(mainLight.distanceAttenuation*mainLight.shadowAttenuation);
                float ndh=saturate(dot(n,halfDir));
                float gloss=saturate(_Smoothness-frost*.31-fissure*.20);
                float sharpGlint=pow(ndh,lerp(38,185,gloss))*lerp(.12,.46,gloss);
                float softGlint=pow(ndh,17)*(.05+frost*.07);
                float3 finalColor=color*(ambient*.88+light*ndl*.88);
                finalColor+=light*(sharpGlint+softGlint)*lerp(.33,1,ndl);
                // Opaque approximation to internal blue light and glacial Fresnel.
                // No transparency sorting, refraction buffers, textures or baking.
                float rim=pow(1-saturate(dot(geometricNormal,view)),3.5);
                float back=saturate(-rawNdl)*saturate(1-dot(view,mainLight.direction));
                float scatter=(.022+back*.049)*(1-fissure*.72)*(1-frost*.42);
                finalColor+=float3(.10,.43,.75)*scatter*_IceDepth;
                finalColor+=float3(.022,.095,.17)*rim*(.42+.58*_IceDepth)*(1-fissure*.60);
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
