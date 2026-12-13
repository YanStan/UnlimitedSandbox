Shader "Unlimited/Cave Mob Fire"
{
    Properties { _Phase("Flame phase", Float)=0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "Flames"
            Tags {"LightMode"="UniversalForward"}
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Phase;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float2 uv:TEXCOORD0; };
            struct Varyings { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; };
            Varyings Vert(Attributes input) {
                Varyings o; o.positionCS=TransformObjectToHClip(input.positionOS.xyz);o.uv=input.uv;return o;
            }
            half4 Frag(Varyings i):SV_Target {
                float2 p=i.uv;
                float time=_Time.y+_Phase;
                float flame=0,core=0;
                // Distinct tapered tongues, animated horizontally and upwards.
                [unroll] for(int n=0;n<5;n++){
                    float phase=n*2.73;
                    float baseX=.12+n*.19;
                    float h=.61+.19*sin(time*5.1+phase)+.14*sin(time*8.7-phase);
                    float y=p.y/max(.22,h);
                    float sway=.07*sin(time*4.6+phase+p.y*9)*p.y;
                    float width=.11*(1-saturate(y)*.87);
                    float dx=abs(p.x-baseX-sway);
                    float f=(1-smoothstep(width*.68,width,dx))*(1-smoothstep(.87,1.0,y));
                    flame=max(flame,f);
                    core=max(core,f*(1-smoothstep(.18,.68,y))*(1-smoothstep(width*.35,width*.75,dx)));
                }
                float spark=0;
                [unroll] for(int k=0;k<5;k++){
                    float a=frac(time*(.44+.038*k)+k*.287);
                    float2 q=float2(.16+.68*frac(k*.618+.23)+.035*sin(time*4+k),.13+.85*a);
                    spark=max(spark,(1-smoothstep(.012,.027,length((p-q)*float2(1,.86))))*(1-a));
                }
                float alpha=saturate(max(flame*.88,spark));
                float3 col=lerp(float3(1,.10,.005),float3(1,.91,.25),saturate(max(core,spark)));
                return half4(col,alpha);
            }
            ENDHLSL
        }
    }
}
