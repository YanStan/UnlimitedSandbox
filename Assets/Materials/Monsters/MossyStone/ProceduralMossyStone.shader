Shader "Unlimited/Mobs/ProceduralMossyStone"
{
    Properties
    {
        _PatternScale ("Pattern scale", Range(0.25,4)) = 1
        _BumpDepth ("Relief depth (meters)", Range(0,0.06)) = 0.012
        _MossAmount ("Moss coverage", Range(0,1)) = 0.58
        _UnlimitedHueVariant ("Species palette", Float) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _PatternScale, _BumpDepth, _MossAmount, _Smoothness, _UnlimitedHueVariant;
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
            void Moss(float2 uv,out float3 c,out float h) {
                float2 p=uv*12.0;
                float2 q=p+(float2(Noise(p*1.8+11),Noise(p*1.8+29))-.5)*.19;
                float2 local; float3 v=Cells(q,81,local);
                float rock=smoothstep(.035,.22,v.y), gap=1-rock;
                float medium=Noise(uv*48+17), fine=Noise(uv*135+51), grain=Noise(uv*285+71);
                fine=lerp(.5,fine,DetailFade(uv*135)); grain=lerp(.5,grain,DetailFade(uv*285));
                float coverage=Noise(uv*23+3)*.50+Noise(uv*65+81)*.22+gap*.37;
                float moss=smoothstep(.77-_MossAmount*.48,.90-_MossAmount*.48,coverage);
                float3 stone=lerp(float3(.29,.30,.28),float3(.59,.60,.56),v.z*.62+medium*.38);
                stone*=.76+fine*.36+grain*.12; stone=lerp(float3(.09,.10,.085),stone,rock);
                // Secondary fractured stone structure: small chips inside the large cobbles.
                // Fade the fine features when they become sub-pixel rather than producing shimmer.
                float2 chipUV=uv*67.0+float2(13.5,7.1);
                float chipFade=DetailFade(chipUV);
                float2 chipLocal; float3 chip=Cells(chipUV,153,chipLocal);
                float aa=min(fwidth(chip.y),.045);
                float hairline=(1-smoothstep(.012,.041+aa,chip.y))*chipFade;
                float chipInterior=smoothstep(.015,.13,chip.y);
                float2 chipSlope=float2(cos(chip.z*6.2831853),sin(chip.z*6.2831853));
                float chipFacet=dot(chipLocal,chipSlope)*chipInterior*chipFade;
                float chipTint=(chip.z-.5)*chipInterior*chipFade;
                // Sparse mineral pits and tiny grains, independent of the major cracks.
                float poreFade=DetailFade(uv*210);
                float pores=smoothstep(.69,.87,Noise(uv*210+float2(61,19)))*poreFade;
                float stoneDetail=rock*(1-moss);
                stone*=1+stoneDetail*(chipTint*.24-hairline*.37-pores*.21+(grain-.5)*.22);

                // Red moss: irregular clustered tufts plus smaller fibrous surface relief.
                // The original coverage mask and red palette remain unchanged.
                float2 tuftUV=uv*float2(164,119)+float2(27,93);
                float tuftFade=DetailFade(tuftUV);
                float tuft=Noise(tuftUV);
                float tuftBody=smoothstep(.27,.76,tuft);
                float fibers=(tuftBody-.5)*tuftFade;
                float tiny=(grain-.5)*DetailFade(uv*285);
                float mossTone=saturate(medium*.45+fine*.30+grain*.10+.075+fibers*.29+tiny*.12);
                float3 redMoss=lerp(float3(.23,.025,.045),float3(.72,.16,.18),mossTone);
                // Only the original red moss palette changes, before lighting.
                // Original grey stone, coverage, microrelief and normals stay identical.
                if (_UnlimitedHueVariant > 3.5)
                    redMoss=lerp(float3(.16,.025,.29),float3(.58,.18,.90),mossTone);
                redMoss*=1+fibers*.18;
                c=lerp(stone,redMoss,moss);
                float baseHeight=rock*.55+(1-v.x)*.17+medium*.13+fine*.10+grain*.045+moss*(fine*.13-.09);
                float stoneHeight=stoneDetail*(chipFacet*.13-hairline*.085-pores*.055+(grain-.5)*.032);
                float mossHeight=moss*(fibers*.12+tiny*.045+(fine-.5)*.055);
                h=baseHeight+stoneHeight+mossHeight;
            }
            half4 Frag(V i):SV_Target {
                float2 p=i.uv*_PatternScale; float3 color; float height;
                Moss(p,color,height);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color=SRGBToLinear(saturate(color));
                #endif
                float3 n=normalize(i.n), dx=ddx(i.ws), dy=ddy(i.ws);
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
                float spec=pow(saturate(dot(n,halfDir)),lerp(8,100,_Smoothness))*lerp(.035,.38,_Smoothness);
                float3 light=mainLight.color*(mainLight.distanceAttenuation*mainLight.shadowAttenuation);
                float3 finalColor=color*(ambient+light*ndl)+light*spec;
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
