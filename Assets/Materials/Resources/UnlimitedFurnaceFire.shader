Shader "Unlimited/Furnace Fire Overlay" {
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
 Pass {
 Tags { "LightMode"="UniversalForward" }
 Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 float _UnlimitedFireClock;
 struct A { float4 positionOS:POSITION; float2 uv:TEXCOORD0; };
 struct V { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; };
 V vert(A i){ V o;o.positionCS=TransformObjectToHClip(i.positionOS.xyz);o.uv=i.uv;return o; }
 half4 frag(V i):SV_Target {
 float2 p=i.uv; float t=_UnlimitedFireClock;
 float2 f=(p-float2(.23,.20))/float2(.54,.40);
 float mask=step(0,f.x)*step(f.x,1)*step(0,f.y)*step(f.y,1);
 float h=.52+.18*sin(f.x*24+t*7)+.13*sin(f.x*39-t*5);
 float flame=mask*(1-smoothstep(h-.10,h+.04,f.y))*smoothstep(0,.10,f.x)*smoothstep(0,.10,1-f.x);
 float core=flame*(1-smoothstep(.12,.5,f.y));
 float ember=mask*(1-smoothstep(.04,.19,f.y));
 float spark=0;
 [unroll] for(int k=0;k<6;k++){
 float a=frac(t*(.48+.04*k)+k*.173);
 float2 q=float2(.30+.40*frac(k*.618)+.025*sin(t*4+k),.30+.60*a);
 spark=max(spark,(1-smoothstep(.009,.024,length(p-q)))*(1-a));
 }
 float alpha=saturate(max(max(flame,ember),spark)+mask*.22);
 float3 color=lerp(float3(1,.17,.015),float3(1,.88,.23),saturate(max(core,spark)));
 return half4(color,alpha);
 }
 ENDHLSL
 }
 }
}
