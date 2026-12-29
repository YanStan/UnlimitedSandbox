Shader "Unlimited/MistArmor" {
 Properties { _BaseMap("Original armor",2D)="white"{} _Bloodstone("Bloodstone alloy",Float)=0 _CrabShell("Crab shell",Float)=0 _BeetleShell("Beetle shell",Float)=0 _Bronze("Bronze alloy",Float)=0 _Iron("Iron",Float)=0 }
 SubShader { Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" } Pass { Tags { "LightMode"="UniversalForward" }
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
 TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
 CBUFFER_START(UnityPerMaterial)
 float _Bloodstone;
 float _CrabShell;
 float _Bronze;
 float _Iron;
 float _BeetleShell;
 CBUFFER_END
 struct A {float4 positionOS:POSITION;float3 normalOS:NORMAL;float2 uv:TEXCOORD0;};
 struct V {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 n:TEXCOORD1;float2 uv:TEXCOORD2;};
 V vert(A a){V o;o.world=TransformObjectToWorld(a.positionOS.xyz);o.pos=TransformWorldToHClip(o.world);o.n=TransformObjectToWorldNormal(a.normalOS);o.uv=a.uv;return o;}
 half4 frag(V i):SV_Target {float3 n=normalize(i.n);float3 v=SafeNormalize(GetWorldSpaceViewDir(i.world));Light l=GetMainLight();float grain=frac(sin(dot(floor(i.uv*512),float2(12.9898,78.233)))*43758.5453);float bands=.5+.5*sin(i.uv.x*90+sin(i.uv.y*43)*2);float3 mist=lerp(float3(.32,.48,.66),float3(.78,.91,1),bands*.65+grain*.35);mist=lerp(mist,lerp(float3(.31,.045,.038),float3(.94,.32,.25),bands*.65+grain*.35),saturate(_Bloodstone));mist=lerp(mist,lerp(float3(.10,.35,.28),float3(.52,.88,.72),bands*.65+grain*.35),saturate(_CrabShell));mist=lerp(mist,lerp(float3(.32,.19,.035),float3(.95,.73,.22),bands*.65+grain*.35),saturate(_BeetleShell));mist=lerp(mist,lerp(float3(.30,.13,.045),float3(.92,.60,.27),bands*.65+grain*.35),saturate(_Bronze));mist=lerp(mist,lerp(float3(.30,.31,.33),float3(.83,.85,.88),bands*.65+grain*.35),saturate(_Iron));float3 base=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb*mist;float spec=pow(saturate(dot(n,SafeNormalize(v+l.direction))),48);return half4(base*(.42+.58*saturate(dot(n,l.direction)))+spec*lerp(lerp(lerp(lerp(lerp(float3(.48,.67,.86),float3(.86,.35,.28),saturate(_Bloodstone)),float3(.38,.72,.59),saturate(_CrabShell)),float3(.95,.77,.35),saturate(_BeetleShell)),float3(.92,.62,.30),saturate(_Bronze)),float3(.82,.85,.89),saturate(_Iron)),1);}
 ENDHLSL
 } UsePass "Universal Render Pipeline/Lit/ShadowCaster" }
}
