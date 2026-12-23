Shader "Unlimited/Grass Rock Slope Blend"
{
    Properties
    {
        [HideInInspector] _HybridHoleEnabled ("Hybrid holes", Float) = 0
        [HideInInspector] _HybridHoleRect ("Hybrid rect", Vector) = (0,0,1,1)
        [HideInInspector] _HybridHoleResolution ("Hybrid resolution", Float) = 1
        [HideInInspector] _HybridHoleTexture ("Hybrid holes texture", 2D) = "white" {}
        [HideInInspector] _DensityRockEnabled ("Density deep rock", Float) = 0
        [HideInInspector] _DensityRockDepth ("Density rock depth (m)", Float) = 10
        [HideInInspector] _DensityRockScale ("Density rock scale", Float) = 1
        [HideInInspector] _DensityRockBrightness ("Density rock brightness", Float) = 1
        [HideInInspector] _ExcavatedBlend ("Excavated blend", Float)=0
        [HideInInspector] _ExcavatedSoil ("Soil", 2D)="white" {}
        _RockStart ("Rock Starts At Slope Degrees", Range(0,89)) = 30
        _RockEnd ("Full Rock At Slope Degrees", Range(1,90)) = 55
        _TransitionNoise ("Boundary Irregularity Degrees", Range(0,20)) = 4
        _TransitionScale ("Boundary Noise Scale", Range(0.001,1)) = 0.035
        _WorldScale ("Rock World Pattern Scale", Float) = 1
        _GrassExposure ("Grass brightness", Range(0.5,2)) = 1.30
        _RockBrightness ("Rock Brightness", Range(0.1,3)) = 1
        _FarStart ("Full Detail Until (meters)", Range(10,1000)) = 120
        _FarEnd ("Simplified Beyond (meters)", Range(20,2000)) = 180
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #include "../BrushPreview.hlsl"
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_local _ UNLIMITED_DENSITY_DEEP_ROCK
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_HybridHoleTexture);
            // STEP77: global linear albedo, shared by all terrain/density materials.
            TEXTURE2D(_UnlimitedGrassBaked77); SAMPLER(sampler_UnlimitedGrassBaked77);
            float _UnlimitedGrassBaked77Ready;
            TEXTURE2D(_ExcavatedSoil); SAMPLER(sampler_ExcavatedSoil);
            CBUFFER_START(UnityPerMaterial)
                float _ExcavatedBlend;
                float _HybridHoleEnabled;
                float4 _HybridHoleRect;
                float _HybridHoleResolution;
                float _DensityRockEnabled;
                float _DensityRockDepth;
                float _DensityRockScale;
                float _DensityRockBrightness;
                float _RockStart;
                float _RockEnd;
                float _TransitionNoise;
                float _TransitionScale;
                float _WorldScale;
                float _GrassExposure;
                float _RockBrightness;
                float _FarStart;
                float _FarEnd;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 excavation : TEXCOORD2;
            #if defined(UNLIMITED_DENSITY_DEEP_ROCK)
                float2 densityDepth : TEXCOORD1;
            #endif
            };
            struct Varyings { float4 positionCS : SV_POSITION; float3 worldPos : TEXCOORD0; float3 worldNormal : TEXCOORD1; half fogFactor : TEXCOORD2; float2 excavation : TEXCOORD4;
            #if defined(UNLIMITED_DENSITY_DEEP_ROCK)
                float2 densityDepth : TEXCOORD3;
            #endif
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS);
                o.positionCS = p.positionCS;
                o.worldPos = p.positionWS;
                o.worldNormal = TransformObjectToWorldNormal(v.normalOS);
                o.excavation=v.excavation;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                #if defined(UNLIMITED_DENSITY_DEEP_ROCK)
                o.densityDepth = v.densityDepth;
                #endif
                return o;
            }
            float hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yxz + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float noise3(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);

                f = f * f * (3.0 - 2.0 * f);

                float n000 = hash31(i + float3(0,0,0));
                float n100 = hash31(i + float3(1,0,0));
                float n010 = hash31(i + float3(0,1,0));
                float n110 = hash31(i + float3(1,1,0));
                float n001 = hash31(i + float3(0,0,1));
                float n101 = hash31(i + float3(1,0,1));
                float n011 = hash31(i + float3(0,1,1));
                float n111 = hash31(i + float3(1,1,1));

                float x00 = lerp(n000, n100, f.x);
                float x10 = lerp(n010, n110, f.x);
                float x01 = lerp(n001, n101, f.x);
                float x11 = lerp(n011, n111, f.x);

                return lerp(
                    lerp(x00, x10, f.y),
                    lerp(x01, x11, f.y),
                    f.z
                );
            }


            #include "../DensityDeepRock.hlsl"

            // World-space variation independent of the repeating blade texture.
            float MeadowNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f*f*(3.0-2.0*f);
                // Hash the corners without a short period along the world axes.
                float4 a = frac((i.x + float4(0,1,0,1))*0.1031);
                float4 b = frac((i.y + float4(0,0,1,1))*0.11369);
                float4 t = (a+19.19)*(b+7.13);
                float4 h = frac((a+t)*(b+t));
                return lerp(lerp(h.x,h.y,f.x),lerp(h.z,h.w,f.x),f.y);
            }

            float3 GrassBaked77(float2 worldXZ, float2 dx, float2 dy)
            {
                // dx and dy are half the world derivatives. Preserve blade edges.
                float g = SAMPLE_TEXTURE2D_GRAD(_UnlimitedGrassBaked77,sampler_UnlimitedGrassBaked77,
                    worldXZ*0.25,dx*0.36,dy*0.36).g;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    g = SRGBToLinear(float3(g,g,g)).g;
                #endif
                float blade = clamp((g-0.245)*3.2,-0.85,1.0);
                float2 q = float2(0.8*worldXZ.x+0.6*worldXZ.y,0.8*worldXZ.y-0.6*worldXZ.x);
                float broad = MeadowNoise(q*0.14+float2(7.2,3.8));
                float patchiness = MeadowNoise(worldXZ*0.72+float2(2.7,9.1));
                float tuft = MeadowNoise(q*2.8+float2(4.1,8.2));
                float dry = smoothstep(0.28,0.76,0.55*broad+0.30*patchiness+0.15*tuft);
                // Compress clump and patch contrast around their midpoint, leaving the blade mask intact.
                tuft = lerp(0.5,tuft,0.45);
                patchiness = lerp(0.5,patchiness,0.45);
                float dryWeight = lerp(0.30,dry*dry,0.45);
                float variation = (tuft-0.5)*0.36 + (patchiness-0.5)*0.18 + blade*0.34;

                // Original procedural GrassColor palette, in linear space.
                float3 darkGreen = float3(0.105,0.155,0.045);
                float3 baseGreen = float3(0.245,0.335,0.095);
                float3 lightGreen = float3(0.39,0.46,0.15);
                float3 yellowGreen = float3(0.48,0.49,0.19);
                float3 col = lerp(darkGreen,baseGreen,saturate(0.58+0.25*tuft+0.23*blade));
                col = lerp(col,lightGreen,0.18*saturate((tuft-0.50)*2.5+blade));
                col = lerp(col,yellowGreen,0.32*dryWeight+0.12*saturate(blade));
                col *= max(0.35,0.79+variation);
                col = lerp(col,float3(0.53,0.57,0.25),0.17*smoothstep(0.55,0.95,blade));
                // Linear luminance contrast around the meadow midtone, then +50% exposure.
                // Scale RGB together to preserve hue. Protect the darkest blades.
                float grassY = dot(col,float3(0.2126,0.7152,0.0722));
                float contrastY = 0.23 + (grassY - 0.23) * 1.5;
                col *= 1.5 * max(0.70, contrastY / max(grassY,0.0001));
                #if defined(UNITY_COLORSPACE_GAMMA)
                    col = LinearToSRGB(col);
                #endif
                return col;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                float3 P = input.worldPos;
                float3 oreDx=ddx(P)*0.5,oreDy=ddy(P)*0.5;
                if (_HybridHoleEnabled > 0.5) {
                    float2 uv = (P.xz - _HybridHoleRect.xy) / _HybridHoleRect.zw;
                    int2 pixel = (int2)clamp(floor(uv * _HybridHoleResolution), 0, _HybridHoleResolution - 1);
                    clip(LOAD_TEXTURE2D(_HybridHoleTexture, pixel).r - 0.5);
                }
                float3 N = normalize(input.worldNormal);
                float deepWeight=0;
                #if defined(UNLIMITED_DENSITY_DEEP_ROCK)
                if (_DensityRockEnabled > 0.5 && input.densityDepth.y > 0.5) {
                    deepWeight=smoothstep(_DensityRockDepth-1.0,_DensityRockDepth+1.0,input.densityDepth.x);
                    if(deepWeight>=1.0) {
                        float3 deepRock=UnlimitedDensityRockLit(P,N,_DensityRockScale,_DensityRockBrightness,0,oreDx,oreDy);
                        return half4(UnlimitedBrushHighlight(MixFog(deepRock,input.fogFactor),P),1);
                    }
                }
                #endif
                float3 delta = GetCameraPositionWS() - P;
                float startAngle = min(_RockStart, _RockEnd - 0.1);
                float endAngle = max(startAngle + 0.1, _RockEnd);
                float w = 1.0 - smoothstep(cos(radians(endAngle)), cos(radians(startAngle)), N.y);
                Light ml = GetMainLight();
                float3 L = normalize(ml.direction);
                float diffuse = saturate(dot(N,L));
                float margin = max(0.0,_TransitionNoise);
                UNITY_BRANCH
                if (N.y >= cos(radians(max(0.0,startAngle-margin)))) w=0.0;
                else if (N.y <= cos(radians(min(90.0,endAngle+margin)))) w=1.0;
                else {
                    float slope = degrees(acos(clamp(N.y,-1.0,1.0)));
                    float irregularity = (noise3(P*_TransitionScale+float3(11.3,2.7,7.1))-0.5)*2.0*margin;
                    w=smoothstep(startAngle,endAngle,slope+irregularity);
                }
                float soil=saturate(input.excavation.x)*_ExcavatedBlend;
                if (_ExcavatedBlend > .5 && input.excavation.y > .001) w=lerp(w,1.0-saturate(input.excavation.x/max(input.excavation.y,.001)),saturate(input.excavation.y));
                float3 H = SafeNormalize(L + SafeNormalize(delta));
                float nh = saturate(dot(N,H));
                float3 grassLit = 0;
                float3 rockLit = 0;
                UNITY_BRANCH
                if (w < 1.0) {
                    float3 grassColor = 1.5 * float3(0.177698,0.243830,0.070052);
                    UNITY_BRANCH
                    if (_UnlimitedGrassBaked77Ready > 0.5)
                        grassColor = GrassBaked77(P.xz,oreDx.xz,oreDy.xz);
                    float3 grassLight = min(ml.color, float3(1.0,1.0,1.0));
                    grassLit = grassColor * (_GrassExposure * (0.39 + 0.61 * diffuse * grassLight));
                }
                UNITY_BRANCH
                if (w > 0.0) {
                    // Use exactly the same procedural stone as the original V13.
                    float3 rockColor = RockColor(P,_WorldScale);
                    rockLit = rockColor*_RockBrightness*(0.32+0.68*diffuse)*(0.32+0.68*saturate(N.y)) + (pow(nh,75.0)*0.009).xxx;
                }
                float3 surface=lerp(grassLit,rockLit,w);
                if(soil>0.001) {
                    float3 axes=abs(N); axes*=axes; axes/=max(dot(axes,float3(1,1,1)),.0001);
                    float3 dirt=SAMPLE_TEXTURE2D(_ExcavatedSoil,sampler_ExcavatedSoil,P.zy).rgb*axes.x + SAMPLE_TEXTURE2D(_ExcavatedSoil,sampler_ExcavatedSoil,P.xz).rgb*axes.y + SAMPLE_TEXTURE2D(_ExcavatedSoil,sampler_ExcavatedSoil,P.xy).rgb*axes.z;
                    // Keep the texture luminance detail and shift orange soil toward roasted coffee.
                    #if defined(UNITY_COLORSPACE_GAMMA)
                        dirt = SRGBToLinear(dirt);
                    #endif
                    float soilLuma = dot(dirt,float3(0.2126,0.7152,0.0722));
                    dirt = soilLuma * float3(0.94,0.52,0.335);
                    #if defined(UNITY_COLORSPACE_GAMMA)
                        dirt = LinearToSRGB(dirt);
                    #endif
                    soil=smoothstep(0,1,soil);
                    surface=lerp(surface,dirt*((.22+.18*saturate(N.y)).xxx+ml.color*(diffuse*1.15)),soil);
                }
                #if defined(UNLIMITED_DENSITY_DEEP_ROCK)
                if(deepWeight>0.0) surface=lerp(surface,UnlimitedDensityRockLit(P,N,_DensityRockScale,_DensityRockBrightness,input.densityDepth.x>=_DensityRockDepth?0:-1,oreDx,oreDy),deepWeight);
                #endif
                return half4(UnlimitedBrushHighlight(MixFog(surface,input.fogFactor),input.worldPos),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
