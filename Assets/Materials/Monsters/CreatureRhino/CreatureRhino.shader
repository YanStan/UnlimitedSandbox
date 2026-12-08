Shader "Unlimited/CreatureRhino"
{
    Properties
    {
        _BaseMap("Base map (compatibility)", 2D)="white"{}
        _BaseColor("Stone tint", Color)=(1,1,1,1)
        _CellScale("Voronoi cell density", Range(5,60))=24
        _CrackWidth("Magma channel width", Range(.03,.25))=.115
        _Glow("Magma HDR emission", Range(0,6))=.65
        _Detail("Stone microdetail", Range(0,1))=.93
        _Relief("Stone relief", Range(0,.012))=.004
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _CellScale, _CrackWidth, _Glow, _Detail, _Relief;
            CBUFFER_END
            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; };
            struct V { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float2 uv:TEXCOORD2; half fog:TEXCOORD3; };
            V vert(A a)
            {
                V o;
                o.world=TransformObjectToWorld(a.positionOS.xyz);
                o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(a.normalOS);
                o.uv=a.uv;
                o.fog=ComputeFogFactor(o.pos.z);
                return o;
            }
            float hash(float2 p)
            {
                float3 q=frac(float3(p.x,p.y,p.x)*.1031);
                q+=dot(q,q.yzx+33.33);
                return frac((q.x+q.y)*q.z);
            }
            float2 hash2(float2 p){return float2(hash(p+float2(17.3,5.1)),hash(p+float2(81.7,42.3)));}
            float noise(float2 p)
            {
                float2 i=floor(p), f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),
                            lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);
            }
            // Distance to Voronoi edges (difference of nearest two seed distances).
            // Seed jitter and domain warp produce irregular fractured stone plates.
            float2 voronoi(float2 p)
            {
                float2 baseCell=floor(p), fracCell=frac(p);
                float d1=10, d2=10, id=0;
                [unroll] for(int y=-1;y<=1;y++)
                [unroll] for(int x=-1;x<=1;x++)
                {
                    float2 g=float2(x,y);
                    float2 cell=baseCell+g;
                    float2 d=g+lerp(.12,.88,hash2(cell))-fracCell;
                    float ds=dot(d,d);
                    if(ds<d1){d2=d1;d1=ds;id=hash(cell+57.13);}
                    else d2=min(d2,ds);
                }
                return float2(max(0,sqrt(d2)-sqrt(d1)),id);
            }
            // Fade procedural grains that are smaller than the pixel footprint.
            float grain(float2 uv,float freq,float seed)
            {
                float2 p=uv*freq;
                float footprint=max(length(ddx(p)),length(ddy(p)));
                return lerp(noise(p+seed),.5,smoothstep(.25,1.1,footprint));
            }
            float3 reliefNormal(float3 n,float3 world,float h)
            {
                float3 dx=ddx(world),dy=ddy(world);
                float3 a=cross(dy,n),b=cross(n,dx);
                float det=dot(dx,a);
                if(abs(det)<1e-10)return n;
                float3 grad=(a*ddx(h)+b*ddy(h))*sign(det)/abs(det);
                grad*=min(1.0,1.6/max(length(grad),.0001));
                return normalize(n-grad);
            }
            half4 frag(V i):SV_Target
            {
                float2 u=i.uv;
                float2 q=u*_CellScale;
                float2 warp=float2(grain(u,_CellScale*2.4,9.1),grain(u,_CellScale*2.4,35.7))-.5;
                float2 fineWarp=float2(grain(u,_CellScale*7.5,51.2),grain(u,_CellScale*7.5,11.8))-.5;
                q+=warp*.43+fineWarp*.09;

                float2 v=voronoi(q);
                float edge=v.x;
                float aa=clamp(fwidth(edge)*.55,.002,.12);
                float width=_CrackWidth*(.78+.42*grain(u,_CellScale*3,63.5));
                // A deep red core with darker crimson molten walls.
                float fissure=1-smoothstep(width-aa,width+aa,edge);
                float core=1-smoothstep(width*.33-aa,width*.69+aa,edge);
                float warmRim=1-smoothstep(width,width*2.3+aa,edge);

                float n0=grain(u,62,17);
                float n1=grain(u,146,81);
                float n2=grain(u,310,14);
                float n3=grain(u,660,52);
                float n4=grain(u,1180,21);
                float pits=smoothstep(.69,.88,n2*.65+n3*.35);
                float stoneField=saturate(v.y*.28+n0*.26+n1*.18+n2*.14+n3*.09+n4*.05);
                float3 slate=lerp(float3(.014,.006,.007),float3(.088,.031,.027),stoneField)*_BaseColor.rgb;
                slate*=1+_Detail*((n1-.5)*.55+(n3-.5)*.38+(n4-.5)*.20-pits*.45);
                float bevel=smoothstep(width,width*2.6+aa,edge);
                slate*=lerp(.50,1,bevel);
                slate=lerp(slate,float3(.085,.009,.004),warmRim*.35*(1-fissure));

                float height=(bevel*.68+(n0*.12+n1*.12+n2*.13+n3*.08-pits*.20)*_Detail)*_Relief;
                float3 n=reliefNormal(normalize(i.normal),i.world,height);
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.world));
                float daylight=saturate(dot(n,sun.direction));
                float3 light=SampleSH(n)*.85+sun.color*daylight*sun.shadowAttenuation;
                float3 rock=slate*max(light,.22);

                float heat=lerp(.84,1.15,grain(u,95,13.2));
                float3 magma=lerp(float3(.30,.004,.002),float3(.78,.036,.009),core);
                float3 hot=magma*(.55+_Glow*heat);
                float3 col=lerp(rock,hot,fissure)+float3(.075,.007,.002)*warmRim*(1-fissure);
                return half4(MixFog(col,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
