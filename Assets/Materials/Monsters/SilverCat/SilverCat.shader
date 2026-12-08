Shader "Unlimited/SilverCat"
{
    Properties
    {
        _BaseMap("Original 64x64", 2D)="white"{}
        _Metallic("Silver metallic", Range(0,1))=.52
        _Smoothness("Silver smoothness", Range(0,1))=.69
        _ScratchStrength("Scratch strength", Range(0,1))=.96
        _BaseColor("Base color", Color)=(1,1,1,1)
        _SilverExposure("Silver brightness", Range(1,2.4))=1.94
        _MicroRelief("Micro relief", Range(0,0.003))=.0009
        _CrystalStrength("Crystal stripe coverage", Range(0,1))=1
        _CrystalSpeed("Crystal sheen speed", Range(0,3))=.8
        _CrystalRelief("Crystal relief", Range(0,.02))=.006
        _Cutoff("Alpha cutoff", Range(0,1))=.5
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float _Metallic, _Smoothness, _ScratchStrength, _Cutoff;
                float _SilverExposure, _MicroRelief;
                float _CrystalStrength, _CrystalSpeed, _CrystalRelief;
            CBUFFER_END

            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; float4 rest:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float2 uv:TEXCOORD2; half fog:TEXCOORD3; float3 rest:TEXCOORD4; };
            Varyings vert(Attributes a)
            {
                Varyings o;
                o.positionCS=TransformObjectToHClip(a.positionOS.xyz);
                o.world=TransformObjectToWorld(a.positionOS.xyz);
                o.normal=TransformObjectToWorldNormal(a.normalOS);
                o.uv=TRANSFORM_TEX(a.uv,_BaseMap);
                o.fog=ComputeFogFactor(o.positionCS.z);
                // Original rest coordinates encoded in COLOR_0, in metres.
                o.rest=a.rest.rgb*float3(.52,1.15,2.42)-float3(.26,.03,1.24);
                return o;
            }
            float hash21(float2 p)
            {
                float3 h=frac(float3(p.x,p.y,p.x)*.1031);
                h+=dot(h,h.yzx+33.33);
                return frac((h.x+h.y)*h.z);
            }
            float noise21(float2 p)
            {
                float2 cell=floor(p), f=frac(p);
                f=f*f*(3.0-2.0*f);
                return lerp(lerp(hash21(cell),hash21(cell+float2(1,0)),f.x),
                            lerp(hash21(cell+float2(0,1)),hash21(cell+float2(1,1)),f.x),f.y);
            }
            // Band-limited detail: fade when a cell becomes subpixel.
            float filteredNoise(float2 uv,float frequency,float seed)
            {
                float2 q=uv*frequency;
                float footprint=max(length(ddx(q)),length(ddy(q)));
                return lerp(noise21(q+seed),.5,smoothstep(.28,1.0,footprint));
            }
            float pits(float2 uv)
            {
                float2 q=uv*154.0;
                float2 c=floor(q), p=frac(q)-.5;
                p-=float2(hash21(c+12)-.5,hash21(c+91)-.5)*.45;
                float footprint=max(length(ddx(q)),length(ddy(q)));
                float radius=lerp(.045,.18,hash21(c+29));
                float pit=1-smoothstep(radius,radius+max(.015,footprint*.5),length(p));
                return pit*step(.63,hash21(c+38))*(1-smoothstep(.18,.7,footprint));
            }
            // Derivative-based height perturbation works on the deformed skin
            // without additional maps, tangents, or modified mesh data.
            float3 reliefNormal(float3 n,float3 position,float height)
            {
                float3 dx=ddx(position), dy=ddy(position);
                float3 a=cross(dy,n), b=cross(n,dx);
                float det=dot(dx,a);
                float hx=ddx(height), hy=ddy(height);
                if(abs(det)<1e-12)return n;
                float3 gradient=(a*hx+b*hy)*sign(det)/abs(det);
                float mag=length(gradient);
                gradient*=min(1.0,.85/max(mag,1e-5));
                return normalize(n-gradient);
            }
            // Short, individually oriented grooves with soft ends. UV coordinates
            // remain fixed to the skin throughout skeletal animation.
            float2 scratches(float2 uv, float density, float seed)
            {
                float2 q=uv*density;
                float2 cell=floor(q);
                float2 p=frac(q)-.5;
                float r=hash21(cell+seed);
                float angle=r*6.2831853;
                float2 dir=float2(cos(angle),sin(angle));
                float2 perp=float2(-dir.y,dir.x);
                p-=float2(hash21(cell+seed+13.0)-.5,hash21(cell+seed+27.0)-.5)*.20;
                float along=dot(p,dir), across=dot(p,perp);
                float len=lerp(.11,.29,hash21(cell+seed+39.0));
                float w=lerp(.008,.022,hash21(cell+seed+51.0));
                float footprint=max(length(ddx(q)),length(ddy(q)));
                float aa=max(footprint*.55,.002);
                float taper=1-smoothstep(len*.70,len,abs(along));
                float cut=(1-smoothstep(w,w+aa,abs(across)))*taper;
                float lip=(1-smoothstep(w*.65,w*.65+aa,abs(across-w*2.1)))*taper;
                float visible=1-smoothstep(.15,.65,footprint);
                float enabled=step(.33,hash21(cell+seed+64.0));
                return float2(cut,lip)*visible*enabled;
            }
            // Irregular crystal bands cover the entire body. Rest-space
            // prevents texture swimming as the skin and skeleton move.
            float crystalStripes(float3 p)
            {
                float side=abs(p.x);
                float lower=lerp(.89,.61,smoothstep(.035,.22,side));
                // Preserve the previous dorsal stripe pattern. Outside that
                // region adapt the stripe direction and width to limbs/head/tail
                // instead of masking those areas out.
                float dorsal=smoothstep(lower-.045,lower+.035,p.y);
                dorsal*=smoothstep(-.86,-.74,p.z)*(1-smoothstep(.43,.57,p.z));
                float leg=1-smoothstep(.36,.63,p.y);
                float head=smoothstep(.43,.78,p.z);
                float2 q=float2(p.z,p.y+p.x*.32);
                float irregular=filteredNoise(q,14,63);
                float phase=p.z*33.0+1.25*sin(p.y*11+p.z*7)
                    +.78*sin(p.x*20-p.z*12)+(irregular-.5)*2.35;
                phase+= (1-dorsal)*(leg*(p.y-.35)*32.0+head*(p.y-.85)*14.0);
                float width=lerp(.12,.70,(1-smoothstep(.61,.92,p.y)));
                width=lerp(.33,width,dorsal);
                float wave=sin(phase);
                // fwidth softens the edges as they get farther from the camera.
                float aa=clamp(fwidth(wave)*.65,.025,.24);
                float stripe=smoothstep(width-aa,width+aa,wave);
                float branch=sin(phase*1.83+p.y*16);
                float spur=smoothstep(.78,.94,branch)*smoothstep(.43,.76,irregular)
                           *smoothstep(.08,.20,side);
                float breaks=smoothstep(.16,.42,irregular+.25*smoothstep(.80,1.02,p.y));
                breaks=lerp(max(.72,breaks),breaks,dorsal);
                return saturate(max(stripe,spur*.82)*breaks*_CrystalStrength);
            }
            // Two triangular facets per irregular sheared cell. Stable geometry
            // and a drifting highlight give cut-crystal rather than fur.
            float3 crystalFacets(float2 uv)
            {
                float2 q=uv*47;
                q+=float2(noise21(q*.24+12),noise21(q*.24+31))*.65;
                q.x+=q.y*.43;
                float2 tile=floor(q), f=frac(q);
                float diag=step(1.0,f.x+f.y);
                float seed=hash21(tile+diag*31.71);
                float edge=min(min(f.x,1-f.x),min(f.y,1-f.y));
                edge=min(edge,abs(f.x+f.y-1.0)*.707);
                float aa=clamp(length(fwidth(q))*.5,.018,.2);
                float bevel=smoothstep(0.0,.12+aa,edge);
                float detail=1-smoothstep(.40,1.15,max(length(ddx(q)),length(ddy(q))));
                return float3(lerp(.5,seed,detail),lerp(.65,bevel,detail),detail);
            }
            half4 frag(Varyings i, FRONT_FACE_TYPE face:FRONT_FACE_SEMANTIC):SV_Target
            {
                float2 uv=i.uv;
                float3 original=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,uv).rgb;
                float broad=filteredNoise(uv,17,4);
                float grain=filteredNoise(uv,96,13);
                float micro=filteredNoise(uv,235,29);
                float brushed=filteredNoise(uv*float2(1.0,4.0),76,53);
                float pit=pits(uv);
                float2 a=scratches(uv,25,5);
                float2 b=scratches(uv,64,29)*.82;
                float2 c=scratches(uv,142,83)*.65;
                float2 grooves=saturate(max(max(a,b),c)*_ScratchStrength);
                // Nearly white silver above a preserved 64x64 source map.
                // Three scales of wear keep broad highlights and fine detail.
                float value=.95+.09*(broad-.5)+.11*(grain-.5)+.09*(micro-.5)+.09*(brushed-.5);
                float3 silver=float3(.985,.995,1.0)*value;
                silver=lerp(silver,silver*.30,grooves.x*.80);
                silver=lerp(silver,silver*1.21,grooves.y*.70);
                silver*=1-.26*pit;
                float3 col=saturate(original*silver*_SilverExposure*_BaseColor.rgb);
                float height=(.17*(grain-.5)+.13*(micro-.5)+.10*(brushed-.5)
                              -.64*grooves.x+.24*grooves.y-.29*pit)*_MicroRelief;
                float3 p=i.rest;
                float stripe=crystalStripes(p);
                float2 crystalUV=float2(p.z,p.x*(1.0+4.0*saturate(1.06-p.y)));
                float3 facets=crystalFacets(crystalUV);
                // Silvery graphite facets with animated travelling bright edges.
                float phase=p.z*21+p.y*11+facets.x*4-_Time.y*_CrystalSpeed*4;
                float glint=pow(saturate(.5+.5*sin(phase)),5.0);
                float crystalValue=lerp(.16,.40,facets.x)*lerp(.60,1.0,facets.y);
                crystalValue+=.14*glint*(.35+.65*(1-facets.y))*facets.z;
                float3 crystal=crystalValue*float3(.98,1.0,1.025);
                col=lerp(col,crystal,stripe);
                height+=stripe*_CrystalRelief*(.38+.45*facets.y+.18*facets.x);
                SurfaceData surface=(SurfaceData)0;
                surface.albedo=col;
                surface.metallic=lerp(_Metallic,.38,stripe);
                float baseSmooth=saturate(_Smoothness+.09*(broad-.5)+.16*(grain-.5)+.14*(brushed-.5)-.43*grooves.x+.16*grooves.y-.22*pit);
                surface.smoothness=lerp(baseSmooth,lerp(.62,.94,facets.x),stripe);
                surface.normalTS=half3(0,0,1);
                surface.occlusion=lerp(1-.14*grooves.x-.12*pit,.83+.17*facets.y,stripe);
                // No coloured glow: a subtle moving monochrome glint.
                surface.emission=stripe*glint*facets.z*half3(.025,.025,.025);
                surface.alpha=1;

                InputData input=(InputData)0;
                input.positionWS=i.world;
                input.positionCS=i.positionCS;
                input.normalWS=reliefNormal(NormalizeNormalPerPixel(i.normal)*IS_FRONT_VFACE(face,1,-1),i.world,height);
                input.viewDirectionWS=GetWorldSpaceNormalizeViewDir(i.world);
                input.shadowCoord=TransformWorldToShadowCoord(i.world);
                input.bakedGI=max(SampleSH(input.normalWS),half3(.24,.24,.24));
                input.normalizedScreenSpaceUV=GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask=half4(1,1,1,1);
                input.fogCoord=i.fog;
                half4 color=UniversalFragmentPBR(input,surface);
                color.rgb=MixFog(color.rgb,i.fog);
                return color;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
    FallBack Off
}
