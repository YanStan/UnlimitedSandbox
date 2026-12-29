Shader "Unlimited/VariantSurface"
{
 Properties { _BaseMap("Source detail",2D)="white" {} _BaseColor("Tint",Color)=(1,0.68,0.12,1) }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
  Pass
  {
   Name "ForwardLit"
   Tags { "LightMode"="UniversalForwardOnly" }
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
   #pragma multi_compile_fog
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
   TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
   CBUFFER_START(UnityPerMaterial)
   float4 _BaseMap_ST;
   half4 _BaseColor;
   CBUFFER_END
   struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
   struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; half3 normalWS:TEXCOORD1; float2 uv:TEXCOORD2; half fog:TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };
   Varyings vert(Attributes v) { Varyings o=(Varyings)0; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.positionWS=TransformObjectToWorld(v.positionOS.xyz); o.positionCS=TransformWorldToHClip(o.positionWS); o.normalWS=TransformObjectToWorldNormal(v.normalOS); o.uv=TRANSFORM_TEX(v.uv,_BaseMap); o.fog=ComputeFogFactor(o.positionCS.z); return o; }
   half4 frag(Varyings i):SV_Target { half3 n=normalize(i.normalWS); half3 tex=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb; half detail=dot(tex,half3(.299,.587,.114)); half3 baseCol=_BaseColor.rgb*lerp(.38,1.0,detail); Light l=GetMainLight(TransformWorldToShadowCoord(i.positionWS)); half ndl=saturate(dot(n,l.direction)); half3 viewDir=SafeNormalize(GetWorldSpaceViewDir(i.positionWS)); half spec=pow(saturate(dot(n,SafeNormalize(l.direction+viewDir))),24)*.25; half3 c=baseCol*(max(SampleSH(n),half3(.22,.22,.22))+l.color*ndl*l.shadowAttenuation)+l.color*spec*l.shadowAttenuation; return half4(MixFog(c,i.fog),1); }
   ENDHLSL
  }
  UsePass "Universal Render Pipeline/Lit/ShadowCaster"
  UsePass "Universal Render Pipeline/Lit/DepthOnly"
 }
}
