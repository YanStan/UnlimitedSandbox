Shader "Unlimited/Mobs/ProceduralTreantSurface"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Original color 64x64", 2D) = "white" {}
        [NoScaleOffset] _OriginalNormal ("Original normal 64x64", 2D) = "bump" {}
        [NoScaleOffset] _MaskMap ("Original mask 64x64", 2D) = "white" {}
        _OriginalNormalStrength ("Original relief", Range(0,2)) = 0
        _NormalYSign ("Original normal Y sign", Float) = 1
        _PatternScale ("Pattern scale", Range(0.25,4)) = 1
        _BumpDepth ("Relief depth (meters)", Range(0,0.12)) = 0.065
        _Smoothness ("Smoothness", Range(0,1)) = 0.025
        _LeafCoverage ("Leaf cluster threshold (lower = more)", Range(0,1)) = 0.30
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _PatternScale, _BumpDepth, _Smoothness, _OriginalNormalStrength, _NormalYSign, _LeafCoverage;
        CBUFFER_END
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_OriginalNormal); SAMPLER(sampler_OriginalNormal);
        TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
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
            struct A { float4 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; float2 barkUV:TEXCOORD1; float2 barkUV2:TEXCOORD2; };
            struct V { float4 pos:SV_POSITION; float3 ws:TEXCOORD0; half3 n:TEXCOORD1; float2 uv:TEXCOORD2; half fog:TEXCOORD3; float4 screenShadow:TEXCOORD4; float3 bark:TEXCOORD5; };
            V Vert(A a) {
                V o; VertexPositionInputs p=GetVertexPositionInputs(a.pos.xyz);
                o.pos=p.positionCS; o.ws=p.positionWS; o.n=TransformObjectToWorldNormal(a.normal);
                o.uv=a.uv; o.bark=float3(a.barkUV.x*4-2,(1-a.barkUV.y)*4.6-.2,a.barkUV2.x*3-1.5); o.fog=ComputeFogFactor(p.positionCS.z); o.screenShadow=ComputeScreenPos(p.positionCS); return o;
            }
            // Three-dimensional bark coordinates are stored on skinned vertices.
            // No dependence on imported UV island orientation or moving world position.
            float Hash3(float3 p) { p=frac(p*.1031);p+=dot(p,p.yzx+33.33);return frac((p.x+p.y)*p.z); }
            float Noise3(float3 p) {
                float3 g=floor(p),f=frac(p); f=f*f*(3-2*f);
                float a=lerp(Hash3(g),Hash3(g+float3(1,0,0)),f.x);
                float b=lerp(Hash3(g+float3(0,1,0)),Hash3(g+float3(1,1,0)),f.x);
                float c=lerp(Hash3(g+float3(0,0,1)),Hash3(g+float3(1,0,1)),f.x);
                float d=lerp(Hash3(g+float3(0,1,1)),Hash3(g+1),f.x);
                return lerp(lerp(a,b,f.y),lerp(c,d,f.y),f.z);
            }
            float Footprint(float3 p) {return max(length(ddx(p)),length(ddy(p)));}
            // Fade before detail reaches the pixel Nyquist limit, not after it starts aliasing.
            float Fade(float3 p) {return 1-smoothstep(.12,.48,Footprint(p));}
            float3 BarkCells(float3 p) {
                float3 g=floor(p),f=frac(p);float a=100,b=100,tone=0;
                [loop] for(int z=-1;z<=1;z++) {
                [loop] for(int y=-1;y<=1;y++) {
                [loop] for(int x=-1;x<=1;x++) {
                    float3 k=float3(x,y,z),id=g+k;
                    float3 r=k+.18+.64*float3(Hash3(id+11),Hash3(id+37),Hash3(id+73))-f;
                    float d=dot(r,r);
                    if(d<a){b=a;a=d;tone=Hash3(id+97);}else b=min(b,d);
                }}}
                return float3(sqrt(a),sqrt(b)-sqrt(a),tone);
            }
            // Deterministic individually shaped leaves, with antialiased edges and veins.
            // Three rest-space projections prevent UV seam breaks; the pattern moves with the skin.
            float4 LeafPlane(float2 uv,float seed) {
                float2 tile=uv*17+seed;
                float2 cell=floor(tile), local=frac(tile)-.5;
                float angle=Hash3(float3(cell,seed))*6.2831853;
                float sn,cs; sincos(angle,sn,cs);
                float2 q=float2(local.x*cs+local.y*sn,-local.x*sn+local.y*cs)*1.22474487;
                float footprint=max(length(ddx(tile)),length(ddy(tile)));
                float aa=max(.015,footprint*.85);
                float y=q.y/.43;
                float width=.32*pow(saturate(1-y*y),.78);
                // Smooth pointed outline, no overlapping neighbouring tile edges.
                float coverage=smoothstep(-aa,aa,min(.43-abs(q.y),width-abs(q.x)));
                float nearFade=1-smoothstep(.10,.40,footprint);
                float middle=1-smoothstep(.008,.028+aa,abs(q.x));
                float branchDist=abs(sin((q.y-abs(q.x)*.72)*43))*.09;
                float sideVeins=(1-smoothstep(.008,.021+aa,branchDist))*.55;
                float vein=max(middle,sideVeins)*nearFade;
                float tone=Hash3(float3(cell,seed+43));
                float3 green=lerp(float3(.043,.125,.012),float3(.18,.34,.038),tone);
                green*=lerp(.83,1.16,saturate(1-abs(q.x)/max(width,.015)));
                green+=float3(.055,.070,.016)*vein;
                // At a distance maintain average coverage rather than flickering tiny leaves.
                coverage=lerp(.26,coverage,nearFade);
                green=lerp(float3(.105,.235,.024),green,nearFade);
                return float4(green*coverage,coverage);
            }
            float4 LeafField(float3 p) {
                float3 n=abs(cross(ddx(p),ddy(p)));
                n/=max(max(n.x,n.y),max(n.z,1e-12));
                n*=n;n*=n;
                float total=n.x+n.y+n.z;
                n=total>1e-5 ? n/total : float3(.333333,.333333,.333334);
                return LeafPlane(p.zy,11)*n.x+LeafPlane(p.xz,29)*n.y+LeafPlane(p.xy,47)*n.z;
            }
            void BarkSurface(float3 p,float3 source,out float3 color,out float2 relief,out float foliage) {
                float broad=Noise3(p*3.0+13);
                // Narrower, more jagged longitudinal plates, plus irregular small fissures.
                float3 q=p*float3(16,4.0,16);
                float3 warp=float3(Noise3(p*float3(8,3,8)+19),Noise3(p*5+37),Noise3(p*float3(8,3,8)+59));
                q+=(warp-.5)*.95;
                float3 cells=BarkCells(q);
                float detail=Fade(q),aa=max(.04,Footprint(q)*1.25);
                float width=lerp(.022,.055,broad);
                float plate=smoothstep(max(0,width-aa),width+.10+aa,cells.y);
                float rim=smoothstep(width,width+.10+aa,cells.y)*(1-smoothstep(width+.16,width+.34+aa,cells.y));
                float3 fibreP=p*float3(38,8,38)+warp*.65;
                float fibre=(Noise3(fibreP)-.5)*Fade(fibreP);
                float3 flakeP=p*float3(24,11,24);
                float flake=(Noise3(flakeP+53)-.5)*Fade(flakeP);
                float3 grainP=p*float3(65,26,65)+87;
                float grain=(Noise3(grainP)-.5)*Fade(grainP);
                float3 splinterP=p*float3(43,11,43)+warp*.55;
                float splinter=Noise3(splinterP+71);
                float smallCrack=(1-smoothstep(.025,.09+min(.12,Footprint(splinterP)*.5),abs(splinter-.5)))*Fade(splinterP);
                float tone=saturate(.28+.43*broad+.29*Noise3(p*8+31));
                float3 wood=lerp(float3(.125,.105,.083),float3(.43,.355,.265),tone);
                float luma=dot(source,float3(.2126,.7152,.0722));
                wood*=lerp(.82,1.15,saturate(luma*3.4));
                float3 fissure=wood*float3(.32,.34,.36);
                color=lerp(wood,lerp(fissure,wood,plate),detail);
                color+=float3(.032,.025,.017)*rim*detail;
                color*=1+(fibre*.65+flake*.55+grain*.28)*plate;
                color*=1-smallCrack*.27*plate;
                // Retain old green areas and grow new clusters; surface-area-tested
                // default gives approximately 5x the former green coverage.
                float signal=source.g-source.r*.88;
                float authored=smoothstep(-.13,-.005,signal);
                float mossField=Noise3(p*12+75);
                float oldCoverage=smoothstep(-.048,.014,signal);
                float oldMoss=smoothstep(.26,.68,oldCoverage*.76+mossField*.24)*oldCoverage*.88;
                float cluster=Noise3(p*3.6+float3(47,11,73))*.72+Noise3(p*10+15)*.28;
                float leafPatch=smoothstep(_LeafCoverage,_LeafCoverage+.14,cluster*.62+authored*.38);
                float under=saturate(oldMoss*.30+leafPatch*.06);
                float3 underColor=lerp(float3(.052,.105,.02),float3(.135,.235,.045),mossField);
                float4 leaf=LeafField(p);
                float leafAlpha=saturate(leafPatch*leaf.a*.95);
                float4 extraLeaf=LeafField(p*1.23+float3(3.7,8.1,2.4));
                float extraAlpha=saturate(leafPatch*extraLeaf.a*.85);
                float3 leafColor=leaf.rgb/max(leaf.a,.0001);
                color=lerp(lerp(color,underColor,under),leafColor,leafAlpha);
                color=lerp(color,extraLeaf.rgb/max(extraLeaf.a,.0001),extraAlpha);
                foliage=1-(1-under)*(1-leafAlpha)*(1-extraAlpha);
                // Two continuous relief bands. Never take derivatives of cell IDs,
                // sharp bark cracks, leaf edges, or screen-dependent detail fades.
                float macro=Noise3(p*float3(6,2,6)+91);
                float medium=Noise3(p*float3(15,4,15)+43);
                relief=float2(macro,medium);
            }
            half4 Frag(V i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC):SV_Target {
                float3 source=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb;
                float3 color; float2 height; float foliage;
                BarkSurface(i.bark*_PatternScale,source,color,height,foliage);
                float4 mask=SAMPLE_TEXTURE2D(_MaskMap,sampler_MaskMap,i.uv);
                float3 n=normalize(i.n)*IS_FRONT_VFACE(face,1.0,-1.0), dx=ddx(i.ws), dy=ddy(i.ws);
                float3 r1=cross(dy,n), r2=cross(n,dx); float det=dot(dx,r1);
                // Compute broad and medium gradients separately, then filter before lighting.
                float invDet=sign(det)/max(abs(det),1e-8);
                float3 macroGrad=(r1*ddx(height.x)+r2*ddy(height.x))*invDet;
                float3 midGrad=(r1*ddx(height.y)+r2*ddy(height.y))*invDet;
                float3 p=i.bark*_PatternScale;
                float3 bump=-(macroGrad*.80*Fade(p*float3(6,2,6))+
                               midGrad*.38*Fade(p*float3(15,4,15)))*_BumpDepth;
                bump*=min(1.0,.60/max(length(bump),1e-5))*(1-foliage*.75);
                n=normalize(n+bump);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    Light mainLight=GetMainLight(i.screenShadow);
                #else
                    Light mainLight=GetMainLight(TransformWorldToShadowCoord(i.ws));
                #endif
                float ndl=saturate((dot(n,mainLight.direction)+.19)/1.19);
                float3 ambient=max(SampleSH(n),float3(.24,.24,.24));
                float3 light=mainLight.color*(mainLight.distanceAttenuation*mainLight.shadowAttenuation);
                float3 finalColor=color*(ambient*lerp(.86,1,mask.g)+light*ndl);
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
