Shader "Unlimited/BrushVolume" {
 SubShader { Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
 Pass { Blend SrcAlpha OneMinusSrcAlpha ZWrite Off ZTest LEqual Cull Back
 HLSLPROGRAM
 #pragma vertex Vert
 #pragma fragment Frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 float4 Vert(float3 p:POSITION):SV_POSITION { return TransformObjectToHClip(p); }
 half4 Frag():SV_Target { return half4(1,1,1,0.12); }
 ENDHLSL
 } }
}
