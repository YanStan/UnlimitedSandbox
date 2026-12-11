Shader "Unlimited/OphanimEnergy"
{
 Properties { [HDR] _BaseColor("Energy color",Color)=(3,0.025,0.035,1) }
 SubShader {
   Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
   Pass {
     Tags { "LightMode"="UniversalForward" }
     Cull Off
     HLSLPROGRAM
     #pragma vertex vert
     #pragma fragment frag
     #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
     CBUFFER_START(UnityPerMaterial)
     float4 _BaseColor;
     CBUFFER_END
     struct A {float4 positionOS:POSITION;};
     struct V {float4 positionCS:SV_POSITION;};
     V vert(A a){V o;o.positionCS=TransformObjectToHClip(a.positionOS.xyz);return o;}
     half4 frag(V i):SV_Target{return half4(_BaseColor.rgb,1);}
     ENDHLSL
   }
 }
}
