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

            float FilteredGrassNoise(float3 p, float frequency, float footprint, float average)
            {
                float weight = 1.0 - smoothstep(0.35, 0.85, footprint * frequency);
                UNITY_BRANCH
                if (weight <= 0.0) return average;
                return lerp(average, noise3(p), weight);
            }

            float3 GrassColor(float3 P, float footprint)
            {
                float macro = noise3(P * 2.8 + float3(4.1,1.7,8.2));
                float mid = FilteredGrassNoise(P * 13.0 + float3(7.3,2.1,5.8), 13.0, footprint, 0.5);
                float fine = FilteredGrassNoise(P * 65.0 + float3(2.7,9.1,3.4), 65.0, footprint, 0.5);
                float micro = FilteredGrassNoise(P * 150.0 + float3(8.2,4.3,1.6), 150.0, footprint, 0.5);
                // Original Babylon colors.
                float3 darkGreen = float3(0.105, 0.155, 0.045);
                float3 baseGreen = float3(0.245, 0.335, 0.095);
                float3 lightGreen = float3(0.39, 0.46, 0.15);
                float3 yellowGreen = float3(0.48, 0.49, 0.19);

                float broad = clamp(
                    (macro - 0.28) * 1.35,
                    0.0,
                    1.0
                );

                float variation =
                    (macro - 0.5) * 0.34 +
                    (mid - 0.5) * 0.23 +
                    (fine - 0.5) * 0.17;

                float3 color = lerp(
                    darkGreen,
                    baseGreen,
                    0.58 + broad * 0.25
                );

                color = lerp(
                    color,
                    lightGreen,
                    clamp((mid - 0.60) * 0.65, 0.0, 0.35)
                );

                color = lerp(
                    color,
                    yellowGreen,
                    clamp((macro - 0.76) * 0.55, 0.0, 0.16)
                );

                color *= 0.88 + variation;
                color *= 0.91 + micro * 0.18;

                // Fine irregular grass-like flecks.
                float darkWeight = 1.0 - smoothstep(0.35, 0.85, footprint * 105.0);
                float brightWeight = 1.0 - smoothstep(0.35, 0.85, footprint * 210.0);
                float dark = 0.100351;
                float bright = 0.057733;
                UNITY_BRANCH
                if (darkWeight > 0.0) {
                    float fleck = noise3(P * 105.0 + float3(17.2, 3.8, 11.4));
                    dark = lerp(dark, 1.0 - smoothstep(0.16, 0.34, fleck), darkWeight);
                }
                UNITY_BRANCH
                if (brightWeight > 0.0) {
                    float fleck2 = noise3(P * 210.0 + float3(3.2, 14.8, 6.1));
                    bright = lerp(bright, smoothstep(0.72, 0.88, fleck2), brightWeight);
                }

                color = lerp(
                    color,
                    color * float3(0.48, 0.53, 0.30),
                    dark * 0.28
                );

                color = lerp(
                    color,
                    float3(0.53, 0.57, 0.25),
                    bright * 0.17
                );


                return color;
            }
            // Two world-aligned lookups decorrelate the repeating 2 m tile.
            // Add only a subtle second pattern: retain primary micro-detail
            // instead of averaging it away. Both use explicit pre-branch gradients.
            float2 GrassRotate77(float2 q)
            {
                return float2(0.8*q.x+0.6*q.y,-0.6*q.x+0.8*q.y)*0.873;
            }
            float3 GrassBaked77(float2 worldXZ, float2 dx, float2 dy)
            {
                float2 uv=worldXZ*0.5;
                float3 primary=SAMPLE_TEXTURE2D_GRAD(_UnlimitedGrassBaked77,sampler_UnlimitedGrassBaked77,uv,dx,dy).rgb;
                float3 secondary=SAMPLE_TEXTURE2D_GRAD(_UnlimitedGrassBaked77,sampler_UnlimitedGrassBaked77,
                    GrassRotate77(uv)+float2(0.371,0.719),GrassRotate77(dx),GrassRotate77(dy)).rgb;
                return saturate(primary+(secondary-float3(0.1776980,0.2438300,0.0700521))*0.25);
            }
            half4 Frag(Varyings input) : SV_Target
            {
                float3 P = input.worldPos;
                float3 oreDx=ddx(P)*0.5,oreDy=ddy(P)*0.5;
                float footprint = max(length(ddx(P)), length(ddy(P)));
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
                // Original procedural grass at full detail in the foreground.
                // Start filtering only beyond the original 120 m detail radius.
                // Clamp older material values so stale settings cannot blur nearby grass.
                float detailStart = max(120.0, _FarStart);
                float detailEnd = max(detailStart + 60.0, _FarEnd);
                float detailFade = smoothstep(detailStart, detailEnd, length(delta));
                float grassFootprint = footprint * detailFade;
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
                    float3 grassColor;
                    // Entire draw call uses the baked path when the imported
                    // resource was bound. Old procedural grass is a safety fallback.
                    UNITY_BRANCH
                    if (_UnlimitedGrassBaked77Ready > 0.5)
                        grassColor = GrassBaked77(P.xz,oreDx.xz,oreDy.xz);
                    else
                        grassColor = GrassColor(P,grassFootprint);
                    grassLit = grassColor * ((0.22+0.18*saturate(N.y)).xxx + ml.color*(diffuse*1.15)) + (pow(nh,48.0)*0.035).xxx;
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
