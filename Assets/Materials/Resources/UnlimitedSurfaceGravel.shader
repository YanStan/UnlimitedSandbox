Shader "Unlimited/Surface Gravel Grav3"
{
    Properties
    {
        _WorldScale ("Gravel pattern scale", Float) = 1
        _Brightness ("Brightness", Range(0.1,3)) = 1
        _BumpStrength ("Gravel relief", Range(0,2)) = 1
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
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "../BrushPreview.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _WorldScale, _Brightness, _BumpStrength;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
                float4 shadowCoord : TEXCOORD3;
            };
            Varyings Vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p=GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS=p.positionCS; o.positionWS=p.positionWS;
                o.normalWS=TransformObjectToWorldNormal(v.normalOS);
                o.fogFactor=ComputeFogFactor(p.positionCS.z);
                o.shadowCoord=GetShadowCoord(p);
                return o;
            }
            // Original Grav3.html value noise, 3D gravel cells, grayscale palette and relief.
float GravelHash(float3 p){

    p=frac(p*.3183099+float3(.1,.2,.3));
    p*=17.0;

    return frac(p.x*p.y*p.z*(p.x+p.y+p.z));
}

float GravelNoise(float3 p){

    float3 i=floor(p);
    float3 f=frac(p);

    f=f*f*(3.0-2.0*f);

    float n000=GravelHash(i);
    float n100=GravelHash(i+float3(1,0,0));
    float n010=GravelHash(i+float3(0,1,0));
    float n110=GravelHash(i+float3(1,1,0));

    float n001=GravelHash(i+float3(0,0,1));
    float n101=GravelHash(i+float3(1,0,1));
    float n011=GravelHash(i+float3(0,1,1));
    float n111=GravelHash(i+float3(1,1,1));

    float x00=lerp(n000,n100,f.x);
    float x10=lerp(n010,n110,f.x);
    float x01=lerp(n001,n101,f.x);
    float x11=lerp(n011,n111,f.x);

    return lerp(
        lerp(x00,x10,f.y),
        lerp(x01,x11,f.y),
        f.z
    );
}

// --------------------------------------------------
// GRAVEL PARTICLE FIELD
// --------------------------------------------------

float3 cellField(float3 p,float scale){

    float3 q=p*scale;

    float3 baseCell=floor(q);
    float3 f=frac(q);

    float3 start=baseCell-step(f,float3(.5,.5,.5));

    float d1=10.0;
    float d2=10.0;
    float cellValue=0.0;

    for(int x=0;x<2;x++){
        for(int y=0;y<2;y++){
            for(int z=0;z<2;z++){

                float3 offset=float3(
                    float(x),
                    float(y),
                    float(z)
                );

                float3 id=start+offset;

                float rnd=GravelHash(id);

                float3 jitter=float3(
                    GravelHash(id+float3(1.7,3.1,5.2)),
                    GravelHash(id+float3(4.3,2.2,7.1)),
                    GravelHash(id+float3(8.1,6.4,1.3))
                );

                jitter=.20+jitter*.60;

                float3 feature=offset+jitter;

                float3 delta=(f-(start-baseCell))-feature;

                float dist=dot(delta,delta);

                if(dist<d1){
                    d2=d1;
                    d1=dist;
                    cellValue=rnd;
                }else if(dist<d2){
                    d2=dist;
                }
            }
        }
    }

    return float3(
        cellValue,
        sqrt(d1),
        sqrt(d2)-sqrt(d1)
    );
}

// --------------------------------------------------
// GRAVEL RELIEF
// --------------------------------------------------

float gravelHeight(
    float3 P,
    float3 pebbles,
    float grain
){

    float pebbleTop=
        1.0-smoothstep(
            .12,.43,
            pebbles.y
        );

    float rough=GravelNoise(
        P*18.0+float3(4.2,7.1,2.6)
    );

    float fine=GravelNoise(
        P*34.0+float3(8.1,2.4,5.3)
    );

    return
        pebbleTop*.014+
        (rough-.5)*.006+
        (fine-.5)*.003+
        (grain-.5)*.002;
}

// --------------------------------------------------
// NORMALS
// --------------------------------------------------

float3 gravelNormal(
    float3 P,
    float3 N,
    float height
){

    float3 dpdx=ddx(P);
    float3 dpdy=ddy(P);

    float3 r1=cross(dpdy,N);
    float3 r2=cross(N,dpdx);

    float determinant=dot(dpdx,r1);
    float signDet=sign(determinant);
    float safeDet=max(abs(determinant),.00001);

    float3 gradient=
        ddx(height)*r1+
        ddy(height)*r2;

    float3 perturbed=
        safeDet*N-
        signDet*gradient*1.35*_BumpStrength;

    return normalize(perturbed);
}


            half4 Frag(Varyings i):SV_Target {


    float3 P=i.positionWS*4.0*_WorldScale;

    float3 baseNormal=normalize(i.normalWS);

    // --------------------------------------------------
    // 1. PARTICLES
    // --------------------------------------------------

    float3 pebbles=cellField(
        P+float3(2.4,7.1,4.8),
        5.4
    );

    float grain=GravelNoise(
        P*25.0+float3(5.2,1.8,9.4)
    );

    float height=gravelHeight(
        P,
        pebbles,
        grain
    );

    float3 N=gravelNormal(
        P,
        baseNormal,
        height
    );

    // --------------------------------------------------
    // 2. COLOR VARIATION
    // --------------------------------------------------

    float broad=GravelNoise(
        P*.9+float3(4.1,8.2,1.7)
    );

    float medium=GravelNoise(
        P*3.0+float3(9.3,2.4,7.1)
    );

    float fine=GravelNoise(
        P*16.0+float3(5.4,1.8,9.2)
    );

    float pores=GravelNoise(
        P*30.0+float3(8.2,3.4,6.1)
    );

    // --------------------------------------------------
    // 3. GRAYSCALE PALETTE
    // --------------------------------------------------

    float3 darkBase=float3(
        .018,.018,.018
    );

    float3 darkBurgundy=float3(
        .045,.045,.045
    );

    float3 redStone=float3(
        .085,.085,.085
    );

    float3 rustyStone=float3(
        .14,.14,.14
    );

    float3 grayStone=float3(
        .20,.20,.20
    );

    float3 dustyStone=float3(
        .27,.27,.27
    );

    // Подложка между камешками.
    float3 ground=lerp(
        darkBase,
        darkBurgundy,
        smoothstep(.2,.8,broad)
    );

    // --------------------------------------------------
    // 4. INDIVIDUAL GRAVEL COLORS
    // --------------------------------------------------

    float stoneType=pebbles.x;

    float3 stoneColor=lerp(
        darkBurgundy,
        redStone,
        smoothstep(.05,.45,stoneType)
    );

    stoneColor=lerp(
        stoneColor,
        rustyStone,
        smoothstep(.42,.72,stoneType)*.65
    );

    stoneColor=lerp(
        stoneColor,
        grayStone,
        smoothstep(.68,.88,stoneType)*.75
    );

    stoneColor=lerp(
        stoneColor,
        dustyStone,
        smoothstep(.88,.99,stoneType)*.65
    );

    // Небольшие природные цветовые отклонения.
    stoneColor=lerp(
        stoneColor,
        darkBurgundy,
        (1.0-medium)*.16
    );

    // --------------------------------------------------
    // 5. STONE SHAPES AND DARK GAPS
    // --------------------------------------------------

    float pebbleInterior=smoothstep(
        .018,.105,
        pebbles.z
    );

    float pebbleEdges=1.0-smoothstep(
        .012,.075,
        pebbles.z
    );

    float3 color=lerp(
        ground,
        stoneColor,
        pebbleInterior*.96
    );

    color=lerp(
        color,
        darkBase,
        pebbleEdges*.72
    );

    // --------------------------------------------------
    // 6. ROUGH STONE SURFACE
    // --------------------------------------------------

    float stoneGrain=smoothstep(
        .18,.82,
        fine
    );

    color=lerp(
        color,
        dustyStone,
        stoneGrain*pebbleInterior*.12
    );

    color=lerp(
        color,
        darkBurgundy,
        (1.0-stoneGrain)*pebbleInterior*.13
    );

    float dust=smoothstep(
        .72,.94,
        pores
    );

    color=lerp(
        color,
        dustyStone,
        dust*pebbleInterior*.12
    );

    float tinyPores=smoothstep(
        .72,.91,
        grain
    );

    color=lerp(
        color,
        darkBase,
        tinyPores*pebbleInterior*.30
    );

    color*=.89+fine*.20;

    
    Light light=GetMainLight(i.shadowCoord);
    float3 L=normalize(light.direction);
    float3 V=SafeNormalize(GetWorldSpaceViewDir(i.positionWS));
    float3 H=SafeNormalize(L+V);
    float reliefDetail=1.0-smoothstep(.375,1.8,max(length(ddx(P*5.4)),length(ddy(P*5.4))));
    N=normalize(lerp(baseNormal,N,reliefDetail));
    float NdotL=max(dot(N,L),0.0);
    float NdotV=max(dot(N,V),0.0);
    float NdotH=max(dot(N,H),0.0);
    float diffuse=.50+.50*NdotL*light.shadowAttenuation;
    float softSpecular=pow(NdotH,38.0)*.018*light.shadowAttenuation;
    float rim=pow(1.0-NdotV,3.0);
    color=lerp(float3(.085,.085,.085),color,reliefDetail);
    // Brighten the actual grayscale palette before lighting, independent of
    // the serialized material brightness. Keep all original spatial noise,
    // dark-gap shapes, fine grain, and derivative relief intact.
    color=saturate(color*1.85+float3(.14,.14,.14));
    float3 finalColor=color*diffuse+float3(.16,.16,.16)*softSpecular+float3(.065,.065,.065)*rim*.10;
    finalColor*= _Brightness;
    // The source ShaderMaterial directly outputs display RGB. Preserve that palette in linear projects.
    #ifndef UNITY_COLORSPACE_GAMMA
    finalColor=SRGBToLinear(saturate(finalColor));
    #endif
    finalColor=MixFog(finalColor,i.fogFactor);
    return half4(UnlimitedBrushHighlight(finalColor,i.positionWS),1);
}
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual Cull Back ColorMask 0
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            float4 ShadowVert(Attributes v):SV_POSITION
            {
                float3 p=TransformObjectToWorld(v.positionOS.xyz);
                float3 n=TransformObjectToWorldNormal(v.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDir=normalize(_LightPosition-p);
                #else
                float3 lightDir=_LightDirection;
                #endif
                float4 clip=TransformWorldToHClip(ApplyShadowBias(p,n,lightDir));
                #if UNITY_REVERSED_Z
                clip.z=min(clip.z,clip.w*UNITY_NEAR_CLIP_VALUE);
                #else
                clip.z=max(clip.z,clip.w*UNITY_NEAR_CLIP_VALUE);
                #endif
                return clip;
            }
            half4 ShadowFrag():SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On Cull Back ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 DepthVert(float4 positionOS:POSITION):SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            half4 DepthFrag(float4 positionCS:SV_POSITION):SV_Target { return positionCS.z; }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
