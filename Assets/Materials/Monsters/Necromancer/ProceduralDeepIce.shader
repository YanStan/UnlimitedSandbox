Shader "Unlimited/Mobs/ProceduralDeepIce"
{
    Properties
    {
        _PatternScale ("Pattern scale", Range(0.25,4)) = 1
        _BumpDepth ("Relief depth (meters)", Range(0,0.06)) = 0.012
        _LargeCrackWidth ("Large ice crack width", Range(0.1,2)) = 0.5
        _Smoothness ("Smoothness", Range(0,1)) = 0.2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _PatternScale, _BumpDepth, _LargeCrackWidth, _Smoothness;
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
            float DetailFade(float2 p) { return 1-smoothstep(.06,.30,max(length(ddx(p)),length(ddy(p)))); }
            float Crack(float d,float lo,float hi,float aa) { return 1-smoothstep(lo,hi+max(aa,.001),d); }
            void Ice(float2 p,out float3 c,out float h) {
                // Layered, elongated frost crystals rather than polygonal ice plates.
                float2 q=float2(p.x+p.y*.38,p.y-p.x*.21);
                float warp=Noise(q*31)*.035;
                float2 crystal=float2((q.x+warp)*145,q.y*24);
                float2 local;
                float3 cell=Cells(crystal,27.3,local);
                float fade=DetailFade(crystal);
                float ridge=pow(saturate(1-abs(local.x)*2.5),3)*fade;
                float frost= smoothstep(.38,.76,Noise(q*float2(23,47)));
                float needles= ridge*frost;
                float2 fine=q*float2(310,105);
                float grain=(Noise(fine)-.5)*DetailFade(fine);
                float strata=Noise(q*float2(65,9));
                float vein=pow(saturate(1-abs(Noise(q*float2(48,17))-.5)*7),4)*DetailFade(q*48);
                c=lerp(float3(.075,.23,.39),float3(.30,.57,.75),strata);
                c=lerp(c,float3(.68,.85,.94),frost*.28+needles*.42);
                float2 micro=q*float2(115,155);
                float2 warped=micro+float2(Noise(q*42),Noise(q*42+19.7))*2.8;
                float cloud=(Noise(warped)-.5)*DetailFade(micro);
                float wisps=(Noise(warped*1.85+7.3)-.5)*DetailFade(micro*1.85);
                c+=float3(.10,.19,.24)*vein*.35+grain*.025;
                c+=float3(.22,.34,.42)*(cloud*.85+wisps*.38);
                h=needles*.22+grain*.015+vein*.035+cloud*.025;

            }
            half4 Frag(V i):SV_Target {
                float2 p=i.uv*_PatternScale; float3 color; float height;
                Ice(p,color,height);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color=SRGBToLinear(saturate(color));
                #endif
                float3 n=normalize(i.n), dx=ddx(i.ws), dy=ddy(i.ws);
                float3 r1=cross(dy,n), r2=cross(n,dx); float det=dot(dx,r1);
                float3 grad=(r1*ddx(height)+r2*ddy(height))/max(abs(det),1e-10)*sign(det);
                float3 bump=grad*_BumpDepth*.75*DetailFade(p*19); n=normalize(n-bump/max(1,length(bump)*.60));
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    Light mainLight=GetMainLight(i.screenShadow);
                #else
                    Light mainLight=GetMainLight(TransformWorldToShadowCoord(i.ws));
                #endif
                float3 view=SafeNormalize(GetWorldSpaceViewDir(i.ws)), halfDir=SafeNormalize(view+mainLight.direction);
                float ndl=saturate(dot(n,mainLight.direction));
                float3 ambient=max(SampleSH(n),float3(.22,.22,.22));
                float spec=pow(saturate(dot(n,halfDir)),lerp(24,110,_Smoothness))*lerp(.05,.32,_Smoothness);
                float3 light=mainLight.color*(mainLight.distanceAttenuation*mainLight.shadowAttenuation);
                float3 finalColor=color*(ambient+light*ndl)+light*spec;
                finalColor+=float3(.035,.13,.22)*pow(1-saturate(dot(view,n)),2);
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
