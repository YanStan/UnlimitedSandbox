Shader "Unlimited/Cave Preview Double Sided" {
 SubShader {
 Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
 Pass {
 Tags { "LightMode"="SRPDefaultUnlit" }
 Cull Off
 ZWrite On
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
 struct V { float4 positionCS:SV_POSITION; float3 normalWS:TEXCOORD0; float3 positionWS:TEXCOORD1; };
 V vert(A a) { V o; o.positionWS=TransformObjectToWorld(a.positionOS.xyz); o.positionCS=TransformWorldToHClip(o.positionWS); o.normalWS=TransformObjectToWorldNormal(a.normalOS); return o; }
 half4 frag(V i):SV_Target { float3 n=normalize(i.normalWS); float l=0.3+0.7*abs(dot(n,normalize(float3(.4,.8,.3)))); float g=.93+.07*sin(i.positionWS.x*3)*sin(i.positionWS.z*3); return half4(float3(.62,.55,.46)*l*g,1); }
 ENDHLSL
 }
 }
}
