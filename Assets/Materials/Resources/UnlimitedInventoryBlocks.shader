Shader "Unlimited/Inventory Building Blocks"
{
    Properties {
        _Tint ("Tint", Color) = (0.6,0.6,0.6,1)
        _Kind ("Kind", Float)=1
        _FurnaceLit ("Furnace lit", Float)=0
        _BuildColor ("Build color", 2D)="white" {}
        _BuildNormal ("Build surface normal", 2D)="white" {}
        _BuildUVScale ("World UV scale", Vector)=(1,1,0,0)
        _UseBuildTexture ("Use material texture", Float)=0
        _ObjectProjection ("Object-local item projection", Float)=0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../BrushPreview.hlsl"
            TEXTURE2D(_BuildColor); SAMPLER(sampler_BuildColor);
            TEXTURE2D(_BuildNormal); SAMPLER(sampler_BuildNormal);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float _Kind;
                float _FurnaceLit;
                float _UseBuildTexture;
                float _ObjectProjection;
                float4 _BuildUVScale;
            CBUFFER_END
            struct Attributes {float4 positionOS:POSITION;float3 normalOS:NORMAL;};
            struct Varyings {float4 positionCS:SV_POSITION;float3 normalWS:TEXCOORD0;float3 worldPos:TEXCOORD1;float4 shadow:TEXCOORD2;half fog:TEXCOORD3;float3 localPos:TEXCOORD4;float3 localNormal:TEXCOORD5;};
            Varyings Vert(Attributes i){
                Varyings o;VertexPositionInputs p=GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS=p.positionCS;o.normalWS=TransformObjectToWorldNormal(i.normalOS);o.worldPos=p.positionWS;o.localPos=i.positionOS.xyz;o.localNormal=i.normalOS;
                o.shadow=GetShadowCoord(p);o.fog=ComputeFogFactor(p.positionCS.z);return o;
            }
            float BuildValueHash(float3 p) {
                p=frac(p*.3183099+float3(.1,.2,.3));p*=17;
                return frac(p.x*p.y*p.z*(p.x+p.y+p.z));
            }
            float BuildValueNoise(float3 p) {
                float3 c=floor(p),f=frac(p);f=f*f*(3-2*f);
                float a=lerp(BuildValueHash(c),BuildValueHash(c+float3(1,0,0)),f.x);
                float b=lerp(BuildValueHash(c+float3(0,1,0)),BuildValueHash(c+float3(1,1,0)),f.x);
                float e=lerp(BuildValueHash(c+float3(0,0,1)),BuildValueHash(c+float3(1,0,1)),f.x);
                float g=lerp(BuildValueHash(c+float3(0,1,1)),BuildValueHash(c+float3(1,1,1)),f.x);
                return lerp(lerp(a,b,f.y),lerp(e,g,f.y),f.z);
            }
            half4 Frag(Varyings i):SV_Target {
                float3 n=normalize(i.normalWS);
                bool objectProjection=_ObjectProjection>.5;
                float3 p=objectProjection?i.localPos:i.worldPos;
                float3 projectionNormal=objectProjection?normalize(i.localNormal):n;
                float3 axes=abs(projectionNormal);
                float2 uv;
                float3 uAxis,vAxis;
                if(axes.y>=max(axes.x,axes.z)) {
                    uv=p.xz;uAxis=float3(1,0,0);vAxis=float3(0,0,1);
                } else if(axes.x>=axes.z) {
                    uv=p.zy;uAxis=float3(0,0,1);vAxis=float3(0,1,0);
                } else {
                    uv=p.xy;uAxis=float3(1,0,0);vAxis=float3(0,1,0);
                }
                if(objectProjection) {
                    uAxis=TransformObjectToWorldDir(uAxis);
                    vAxis=TransformObjectToWorldDir(vAxis);
                }
                float3 color=_Tint.rgb;
                float3 emission=0;
                float seed=BuildValueNoise(p*23);
                if(_UseBuildTexture>.5) {
                    float2 texUV=uv*_BuildUVScale.xy;
                    color=SAMPLE_TEXTURE2D(_BuildColor,sampler_BuildColor,texUV).rgb;
                    float3 normalTex=SAMPLE_TEXTURE2D(_BuildNormal,sampler_BuildNormal,texUV).rgb*2-1;
                    // World-aligned normal map (same projection for all mesh types).
                    float3 t=normalize(uAxis-n*dot(n,uAxis));
                    float3 bt=normalize(vAxis-n*dot(n,vAxis));
                    n=normalize(n*max(.15,normalTex.z)+t*normalTex.x+bt*normalTex.y);
                    if(_Kind==11) {
                        float2 lattice=abs(frac(uv*4)-.5);
                        color*=lerp(.26,1,1-smoothstep(.12,.19,min(lattice.x,lattice.y)));
                    }
                } else if(_Kind==21 || _Kind==82) {
                    // Stone furnace with a dark opening on its +Z face.
                    float2 faceUV=frac(uv+.5);
                    float course=floor(faceUV.y);
                    float2 stoneCell=frac(float2(faceUV.x+frac(course*.5),faceUV.y));
                    float joint=min(min(stoneCell.x,1-stoneCell.x),min(stoneCell.y,1-stoneCell.y));
                    color=lerp(float3(.15,.16,.17),float3(.46,.46,.44)*(.76+.48*seed),smoothstep(.025,.075,joint));

                    if(_Kind==82) { float seam=1-smoothstep(.008,.024,min(min(faceUV.x,1-faceUV.x),min(faceUV.y,1-faceUV.y))); color=lerp(float3(.46,.49,.53)*(.84+.32*seed),float3(.17,.19,.21),seam); }
                } else if(_Kind==1) {
                    float broad=BuildValueNoise(p*3),grain=BuildValueNoise(p*37);
                    color=lerp(float3(.10,.055,.027),float3(.35,.21,.11),broad)*(.7+.6*grain);
                } else if(_Kind==10 || _Kind==8) {
                    float row=floor(uv.y*4);
                    float2 brickCell=frac(float2(uv.x*3+frac(row*.5),uv.y*4));
                    float edge=min(min(brickCell.x,1-brickCell.x),min(brickCell.y,1-brickCell.y));
                    float brick=smoothstep(.02,.05,edge);
                    color=lerp(color*.27,color*(.78+.4*BuildValueNoise(p*10)),brick);
                    if(_Kind==10) color=lerp(color,float3(.18,.21,.23),1-smoothstep(.04,.07,abs(frac(uv.y*2)-.5)));
                } else if(_Kind==9) {
                    float pebbles=DamageCells(p*19);
                    color*=lerp(.48,1.22,smoothstep(.025,.16,pebbles))*(.84+.32*seed);
                } else color*=.82+.36*seed;
                // Keep the furnace opening over both baked and procedural masonry.
                if((_Kind==21 || _Kind==82) && projectionNormal.z>.5) {
                    float2 faceUV=frac(uv+.5);
                        float2 door=abs(faceUV-float2(.5,.40));
                        float rim=1-smoothstep(.01,.025,max(door.x-.34,door.y-.26));
                        float opening=1-smoothstep(.008,.018,max(door.x-.27,door.y-.20));
                        color=lerp(color,float3(.25,.26,.26),rim);
                        color=lerp(color,float3(.035,.032,.03),opening);
                        if(_FurnaceLit>.5) {
                            float2 f=(faceUV-float2(.23,.20))/float2(.54,.40);
                            float t=_Time.y;
                            float heat=BuildValueNoise(float3(f.x*5,f.y*4-t*2,2));
                            float tongues=.30+.48*BuildValueNoise(float3(f.x*5,t*2,4));
                            float flame=(1-smoothstep(tongues-.12,tongues+.10,f.y))*opening;
                            float core=(1-smoothstep(.10,.48,f.y))*flame;
                            emission+=flame*lerp(float3(1.0,.12,.012),float3(1.5,.85,.12),core)*(.75+.4*heat);
                            emission+=opening*(1-smoothstep(.05,.22,f.y))*float3(.6,.07,.008);
                            // Small animated sparks rising across the front face.
                            [unroll] for(int k=0;k<6;k++) {
                                float phase=frac(t*(.38+.035*k)+k*.173);
                                float x=.28+.44*frac(k*.618)+.025*sin(t*3+k*5);
                                float y=.26+.63*phase;
                                float spark=(1-smoothstep(.007,.019,length(faceUV-float2(x,y))))*(1-phase);
                                emission+=spark*float3(1.7,.65,.08);
                            }
                            emission+=rim*float3(.12,.025,.003)*(.8+.2*sin(t*7));
                        }
                }
                if(_Kind==7) {
                    if(projectionNormal.y>.5) {
                        // Brown leather crafting mat, centered on the top face
                        // of a one-meter workbench. Two interior lines each
                        // direction, and an outer border: exactly nine cells.
                        float2 face=frac(uv+.5);
                        float edge=min(min(face.x,1-face.x),min(face.y,1-face.y));
                        float2 cell=abs(frac(face*3+.5)-.5)/3;
                        float grid=min(cell.x,cell.y);
                        float fine=BuildValueNoise(float3(uv*165,4));
                        float coarse=BuildValueNoise(float3(uv*14,7));
                        float3 leather=lerp(float3(.23,.085,.035),float3(.55,.27,.115),
                            saturate(.30+.50*coarse+.20*fine));
                        float mark=1-smoothstep(.006,.012,grid);
                        float border=1-smoothstep(.016,.026,edge);
                        color=lerp(leather,float3(.085,.036,.018),max(mark,border)*.91)*.4;
                        // The top is leather, not the wooden normal map.
                        n=normalize(i.normalWS);
                    } else {
                        // Retain the former wood finish on the sides and base.
                        float row=floor(uv.y*4);
                        float2 c=frac(float2(uv.x*1.5+row*.5,uv.y*4));
                        float seam=smoothstep(.015,.045,min(min(c.x,1-c.x),min(c.y,1-c.y)));
                        float grain=BuildValueNoise(float3(uv.x*5,uv.y*85,2));
                        float bands=BuildValueNoise(float3(uv.x*2,uv.y*23,5));
                        color=lerp(float3(.22,.085,.025),float3(.78,.43,.16),
                            saturate(.2+.48*grain+.32*bands))*lerp(.38,1,seam)*(.85+.3*color);
                    }
                }
                // Only ordinary planks (ItemId.Planks=5). Leave workbench,
                // wood lattice, logs, normals and every other block unchanged.
                if(_Kind==5)color*=3.0;
                Light mainLight=GetMainLight(i.shadow);
                float diffuse=.44+.56*max(dot(n,mainLight.direction),0)*mainLight.shadowAttenuation;
                float3 result=MixFog(color*diffuse+emission,i.fog);
                if(!objectProjection)result=UnlimitedBrushHighlight(result,i.worldPos);
                return half4(result,1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            Cull Back ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct Attributes{float4 positionOS:POSITION;float3 normalOS:NORMAL;};
            float4 Vert(Attributes i):SV_POSITION{
                float3 p=TransformObjectToWorld(i.positionOS.xyz),n=TransformObjectToWorldNormal(i.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 l=normalize(_LightPosition-p);
                #else
                float3 l=_LightDirection;
                #endif
                float4 clip=TransformWorldToHClip(ApplyShadowBias(p,n,l));
                #if UNITY_REVERSED_Z
                clip.z=min(clip.z,clip.w*UNITY_NEAR_CLIP_VALUE);
                #else
                clip.z=max(clip.z,clip.w*UNITY_NEAR_CLIP_VALUE);
                #endif
                return clip;
            }
            half4 Frag():SV_Target{return 0;}
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
