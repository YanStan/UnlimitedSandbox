#ifndef UNLIMITED_WORLD_ORE_INCLUDED
#define UNLIMITED_WORLD_ORE_INCLUDED
// Paired with WorldOre.cs. Coordinates/seed are independent of chunk meshes.
float _UnlimitedOreReady;
float4 _UnlimitedOreSeed;
TEXTURE2D_ARRAY(_UnlimitedOreGround); SAMPLER(sampler_UnlimitedOreGround);
float4 _UnlimitedOreGroundBounds[9];
float _UnlimitedOreGroundCount;
float _UnlimitedDeepOreCeiling;
bool UnlimitedOreAtDepth(float3 cell,float minimumDepth) {
    [loop] for(int i=0;i<(int)_UnlimitedOreGroundCount;i++) {
        float4 b=_UnlimitedOreGroundBounds[i];
        float2 uv=(float2(cell.x,cell.z)-b.xy)/b.zw;
        if(all(uv>=0.0)&&all(uv<=1.0)) {
            float ground=SAMPLE_TEXTURE2D_ARRAY_LOD(_UnlimitedOreGround,sampler_UnlimitedOreGround,(uv*128.0+0.5)/129.0,i,0).r;
            return ground-cell.y>=minimumDepth;
        }
    }
    return false;
}
uint UnlimitedOreHash(int3 p,uint seed)
{
    uint h=seed^0x35A17C91u;
    h=(h^(uint)p.x)*16777619u; h=(h^(uint)p.y)*16777619u; h=(h^(uint)p.z)*16777619u;
    h^=h>>16; h*=0x7feb352du; h^=h>>15; h*=0x846ca68bu; h^=h>>16;
    return h;
}
int UnlimitedOreFloorDiv(int a)
{
    return a>=0?a/14:-(-(a+1)/14)-1;
}
int UnlimitedExistingOreKind(float3 pos, out float weight)
{
    weight=0.0;
    int3 region=(int3)floor(pos/14.0);
    uint seed=(uint)_UnlimitedOreSeed.x|((uint)_UnlimitedOreSeed.y<<16);
    uint h=UnlimitedOreHash(region,seed);
    uint roll=h&255u;
    if(roll>=240u)return 0;
    int kind=roll<96u?1:roll<168u?2:3;
    int axis=(int)((h>>8)%3u);
    float3 center=float3(axis==0?7:6+(int)((h>>10)%3u),axis==1?7:6+(int)((h>>14)%3u),axis==2?7:6+(int)((h>>18)%3u));
    float3 v=pos-region*14-center;
    float3 a=float3(axis==0?1:3,axis==1?1:3,axis==2?1:3);
    float d=sqrt(dot(v*v,a));
    float radius=sqrt(kind==1?24.0:kind==2?16.0:12.0);
    float rough=0.35*sin(v.x*2.3+v.y*1.7)*sin(v.z*2.1-v.y*1.3);
    float edge=radius+rough-d;
    if(edge<=0.0)return 0;
    if(kind==2 && !UnlimitedOreAtDepth((int3)floor(pos+0.5),50.0))return 0;
    weight=smoothstep(0.0,0.25,edge);
    return kind;
}
// Paired with DeepWarp/MagmaRegion/ObsidianRegion in WorldOre.cs.
float3 UnlimitedDeepWarp(float3 p)
{
    return p+1.6*float3(sin(p.y*.31+p.z*.23),sin(p.x*.27-p.z*.35),sin(p.x*.29+p.y*.21));
}
int UnlimitedDeepOreKind(float3 pos,out float weight)
{
    weight=0;
    if(pos.y>_UnlimitedDeepOreCeiling || !UnlimitedOreAtDepth(pos,160.0))return 0;
    float3 p=UnlimitedDeepWarp(pos);
    uint seed=(uint)_UnlimitedOreSeed.x|((uint)_UnlimitedOreSeed.y<<16);
    uint magma=UnlimitedOreHash((int3)floor(p/6.0),seed^0xA6DB7E29u);
    if((magma&1023u)<341u){weight=1.0;return 6;}
    float3 scaled=pos/1.25;
    p=scaled+4.2*float3(sin(scaled.y*.16+scaled.z*.19),
        sin(scaled.x*.19+scaled.z*.13),sin(scaled.x*.14-scaled.y*.18));
    int3 region=(int3)floor(p/14.0);
    uint h=UnlimitedOreHash(region,seed^0xB917C645u);
    if((h&255u)>=160u)return 0;
    int axis=(int)((h>>8)%3u);
    float3 center=float3(axis==0?7:6+(int)((h>>10)%3u),axis==1?7:6+(int)((h>>14)%3u),axis==2?7:6+(int)((h>>18)%3u));
    float3 v=p-region*14.0-center;
    float3 a=float3(axis==0?1:3,axis==1?1:3,axis==2?1:3);
    float d=sqrt(dot(v*v,a));
    float rough=.35*sin(v.x*2.3+v.y*1.7)*sin(v.z*2.1-v.y*1.3);
    float edge=5.5+rough-d;
    if(edge<=0.0)return 0;
    weight=smoothstep(0.0,.22,edge);
    return 5;
}
int UnlimitedOreKind(float3 pos,out float weight)
{
    int deep=UnlimitedDeepOreKind(pos,weight);
    if(deep!=0)return deep;
    int kind=UnlimitedExistingOreKind(pos,weight);
    if(kind!=0)return kind;
    // Continuous iron-only warp, matching WorldOre.IronRegion. Keep the
    // original position for the real 110m depth test below.
    // WorldOre.IronPatchScale: 21m regions with 1.5x larger iron patches.
    float3 scaled=pos/1.5;
    float3 ironPos=scaled+3.2*float3(sin(scaled.y*.16+scaled.z*.19),
        sin(scaled.x*.19+scaled.z*.13),sin(scaled.x*.14-scaled.y*.18));
    int3 region=(int3)floor(ironPos/14.0);
    uint seed=((uint)_UnlimitedOreSeed.x|((uint)_UnlimitedOreSeed.y<<16))^0x6F2C91B5u;
    uint h=UnlimitedOreHash(region,seed);
    if((h&255u)>=128u)return 0; // WorldOre.IronRegionChance
    int axis=(int)((h>>8)%3u);
    float3 center=float3(axis==0?7:6+(int)((h>>10)%3u),axis==1?7:6+(int)((h>>14)%3u),axis==2?7:6+(int)((h>>18)%3u));
    float3 v=ironPos-region*14-center;
    float3 a=float3(axis==0?1:3,axis==1?1:3,axis==2?1:3);
    float d=sqrt(dot(v*v,a));
    float rough=0.35*sin(v.x*2.3+v.y*1.7)*sin(v.z*2.1-v.y*1.3);
    float edge=5.5+rough-d; // WorldOre.IronRadius
    if(edge<=0.0 || !UnlimitedOreAtDepth(pos,110.0))return 0;
    // Keep the original narrow border in world metres, not scaled metres.
    weight=smoothstep(0.0,0.25,edge*1.5);
    return 4;
}
float UnlimitedOreNoiseHash(float3 p) {
    p=frac(p*0.3183099+float3(0.1,0.2,0.3));
    p*=17.0;

    return frac(
        p.x*p.y*p.z*
        (p.x+p.y+p.z)
    );
}


// ========================================
// VALUE NOISE
// ========================================

float UnlimitedOreNoise(float3 x) {

    float3 i=floor(x);
    float3 f=frac(x);

    f=f*f*(3.0-2.0*f);

    float a=UnlimitedOreNoiseHash(i);
    float b=UnlimitedOreNoiseHash(i+float3(1,0,0));
    float c=UnlimitedOreNoiseHash(i+float3(0,1,0));
    float d=UnlimitedOreNoiseHash(i+float3(1,1,0));

    float e=UnlimitedOreNoiseHash(i+float3(0,0,1));
    float f1=UnlimitedOreNoiseHash(i+float3(1,0,1));
    float g=UnlimitedOreNoiseHash(i+float3(0,1,1));
    float h=UnlimitedOreNoiseHash(i+float3(1,1,1));

    return lerp(
        lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y),
        lerp(lerp(e,f1,f.x),lerp(g,h,f.x),f.y),
        f.z
    );
}


// ========================================
// ANGULAR GRID FOLDS
// ========================================

float UnlimitedOreGridLines(float3 p,float frequency,float width) {

    float3 scaled=p*frequency;

    float3 cell=floor(scaled);
    float3 f=frac(scaled);

    float3 d=abs(f-0.5);

    float hX=UnlimitedOreNoiseHash(float3(cell.y,cell.z,11.7));
    float hY=UnlimitedOreNoiseHash(float3(cell.x,cell.z,23.4));
    float hZ=UnlimitedOreNoiseHash(float3(cell.x,cell.y,37.2));

    float segmentX=step(0.666,hX);
    float segmentY=step(0.666,hY);
    float segmentZ=step(0.666,hZ);

    float lx=(1.0-smoothstep(0.0,width,d.x))*segmentX;
    float ly=(1.0-smoothstep(0.0,width,d.y))*segmentY;
    float lz=(1.0-smoothstep(0.0,width,d.z))*segmentZ;

    return max(max(lx,ly),lz);
}


// ========================================
// MAIN
// ========================================


float4 UnlimitedCoalReference(float3 vPos) {
float3 p=vPos;


    // ====================================
    // 1. IRREGULAR COAL DEPOSITS
    // ====================================

    // Пятна вдвое меньше исходных.
    // Увеличена доля угля на поверхности.

    float3 patchWarp=float3(
        UnlimitedOreNoise(p*6.4+float3(2.1,7.3,1.4)),
        UnlimitedOreNoise(p*6.4+float3(8.2,1.6,4.7)),
        UnlimitedOreNoise(p*6.4+float3(3.5,5.1,9.2))
    );

    float3 patchP=p*7.6+(patchWarp-0.5)*1.25;

    float patchNoise=UnlimitedOreNoise(
        patchP+float3(4.2,8.1,2.7)
    );

    float patchDetail=UnlimitedOreNoise(
        p*16.0+float3(7.1,2.6,5.3)
    );

    float patchShape=
        patchNoise*0.83+
        patchDetail*0.17;

    float coalMask=smoothstep(
        0.39,
        0.55,
        patchShape
    );

    // Дополнительная детализация края.

    float edgeNoise=UnlimitedOreNoise(
        p*34.0+float3(3.7,9.2,5.1)
    );

    coalMask*=smoothstep(
        0.22,
        0.48,
        edgeNoise*0.35+patchShape*0.65
    );


    p *= 6.0; // restore original fine fold and grain scale independently of deposits
    float3 largeP=p*7.0;

    float largeGrid=UnlimitedOreGridLines(
        largeP,
        1.0,
        0.045
    );

    float largeGridWide=UnlimitedOreGridLines(
        largeP,
        1.0,
        0.12
    );

    float3 mediumP=p*15.0;

    float mediumGrid=UnlimitedOreGridLines(
        mediumP,
        1.0,
        0.035
    );

    float mediumGridWide=UnlimitedOreGridLines(
        mediumP,
        1.0,
        0.085
    );

    float3 smallP=p*31.0;

    float smallGrid=UnlimitedOreGridLines(
        smallP,
        1.0,
        0.025
    );

    float foldShadow=max(
        largeGrid,
        mediumGrid*0.75
    );

    float foldShoulder=max(
        largeGridWide*0.65,
        mediumGridWide*0.45
    );

    float foldFine=smallGrid;

    float cellNoise=UnlimitedOreNoise(
        floor(p*7.0)+float3(3.2,8.1,4.7)
    );

    float cellNoise2=UnlimitedOreNoise(
        floor(p*15.0)+float3(8.4,2.1,6.3)
    );

    float foldVariation=0.72+cellNoise*0.55;
    float mediumVariation=0.65+cellNoise2*0.65;

    foldShadow*=foldVariation;
    foldShoulder*=foldVariation;
    foldFine*=mediumVariation;


    // ====================================
    // 5. COAL BASE COLOR
    // ====================================

    float3 black=float3(0.009,0.010,0.012);
    float3 darkBlack=float3(0.019,0.020,0.023);
    float3 graphite=float3(0.045,0.047,0.052);
    float3 mediumGraphite=float3(0.085,0.088,0.095);
    float3 lightGraphite=float3(0.145,0.15,0.16);

    float broadNoise=UnlimitedOreNoise(
        p*3.0+float3(2.1,7.4,4.3)
    );

    float coalNoiseMedium=UnlimitedOreNoise(
        p*12.0+float3(8.2,3.5,6.1)
    );

    float coalNoiseFine=UnlimitedOreNoise(
        p*27.0+float3(4.1,9.3,2.7)
    );

    float3 coalColor=lerp(
        black,
        darkBlack,
        broadNoise*0.8
    );

    coalColor=lerp(
        coalColor,
        graphite,
        broadNoise*0.18
    );


    // ====================================
    // 6. COAL FOLDS
    // ====================================

    coalColor=lerp(
        coalColor,
        float3(0.002,0.002,0.003),
        foldShadow*0.88
    );

    coalColor=lerp(
        coalColor,
        graphite,
        foldShoulder*0.48
    );

    coalColor=lerp(
        coalColor,
        float3(0.004,0.004,0.005),
        mediumGrid*0.62
    );

    coalColor=lerp(
        coalColor,
        mediumGraphite,
        mediumGridWide*0.34
    );

    coalColor=lerp(
        coalColor,
        lightGraphite,
        foldFine*0.20
    );


    // ====================================
    // 7. COAL GRAIN
    // ====================================

    float noiseLarge=UnlimitedOreNoise(
        p*5.0+float3(7.1,3.2,9.4)
    );

    float noiseMedium=UnlimitedOreNoise(
        p*19.0+float3(2.8,8.3,5.1)
    );

    float noiseFine=UnlimitedOreNoise(
        p*48.0+float3(9.2,4.1,2.6)
    );

    float noiseMicro=UnlimitedOreNoise(
        p*95.0+float3(3.7,6.2,8.1)
    );

    float layeredNoise=
        (noiseLarge-0.5)*0.045+
        (noiseMedium-0.5)*0.040+
        (noiseFine-0.5)*0.032+
        (noiseMicro-0.5)*0.022;

    coalColor+=((float3)(layeredNoise));

    float darkGrain=1.0-smoothstep(
        0.15,0.39,noiseFine
    );

    coalColor=lerp(
        coalColor,
        float3(0.003,0.003,0.004),
        darkGrain*0.30
    );

    float brightGrain=smoothstep(
        0.69,0.88,noiseMicro
    );

    coalColor=lerp(
        coalColor,
        float3(0.105,0.11,0.12),
        brightGrain*0.32
    );


    // ====================================
    // 8. PAPER FIBERS
    // ====================================

    float fiberA=UnlimitedOreNoise(
        p*115.0+float3(4.3,8.2,1.7)
    );

    float fiberB=UnlimitedOreNoise(
        p*145.0+float3(9.1,2.5,6.3)
    );

    float fibers=
        (fiberA-0.5)*0.025+
        (fiberB-0.5)*0.020;

    coalColor+=((float3)(fibers));


    
return float4(coalColor,coalMask);
}
float4 UnlimitedCopperReference(float3 vPos) {
float3 p = vPos * 4.0;


    // ====================================
    // 1. SHARED DOMAIN WARPING
    // ====================================

    float warpA = UnlimitedOreNoise(
        p * 0.65 + float3(2.1,7.3,1.4)
    );

    float warpB = UnlimitedOreNoise(
        p * 0.65 + float3(8.2,1.6,4.7)
    );

    float3 q = p + float3(
        warpA - 0.5,
        warpB - 0.5,
        (warpA + warpB) * 0.5 - 0.5
    ) * 0.85;


    // ====================================
    // 2. GOLD TEXTURE
    // ====================================

    float large = UnlimitedOreNoise(q * 3.8);
    float medium = UnlimitedOreNoise(q * 9.0);
    float fine = UnlimitedOreNoise(q * 24.0);
    float micro = UnlimitedOreNoise(q * 65.0);

    float3 darkGold = float3(
        0.105, 0.052, 0.012
    );

    float3 bronzeGold = float3(
        0.29, 0.145, 0.025
    );

    float3 richGold = float3(
        0.54, 0.30, 0.055
    );

    float3 amberGold = float3(
        0.76, 0.46, 0.105
    );

    float3 brightGold = float3(
        0.95, 0.68, 0.25
    );

    float3 goldColor = lerp(
        darkGold,
        bronzeGold,
        large
    );

    goldColor = lerp(
        goldColor,
        richGold,
        medium * 0.48
    );

    goldColor = lerp(
        goldColor,
        amberGold,
        fine * 0.20
    );


    // ====================================
    // GOLD GRAIN
    // ====================================

    float goldGrainLarge = smoothstep(
        0.20, 0.82, large
    );

    float goldGrainMedium = smoothstep(
        0.24, 0.80, medium
    );

    float goldGrainFine = smoothstep(
        0.18, 0.84, fine
    );

    float goldGrainMicro = smoothstep(
        0.16, 0.88, micro
    );

    float goldGrainTone =
        (large - 0.5) * 0.20 +
        (medium - 0.5) * 0.24 +
        (fine - 0.5) * 0.22 +
        (micro - 0.5) * 0.16;

    goldColor += float3(
        goldGrainTone * 1.25,
        goldGrainTone * 0.82,
        goldGrainTone * 0.34
    );

    goldColor = lerp(
        goldColor,
        float3(0.12,0.055,0.009),
        goldGrainLarge * 0.16
    );

    goldColor = lerp(
        goldColor,
        float3(0.67,0.36,0.045),
        goldGrainMedium * 0.17
    );

    goldColor = lerp(
        goldColor,
        float3(0.96,0.66,0.18),
        goldGrainFine * 0.15
    );

    goldColor = lerp(
        goldColor,
        float3(1.0,0.78,0.34),
        goldGrainMicro * 0.10
    );


    // Золотые минеральные слои.

    float goldMacro = UnlimitedOreNoise(
        vPos * 3.3 + float3(3.7,8.2,1.4)
    );

    float goldMacroDetail = UnlimitedOreNoise(
        vPos * 7.0 + float3(8.1,2.6,5.3)
    );

    float goldMacroTone =
        (goldMacro - 0.5) * 0.19 +
        (goldMacroDetail - 0.5) * 0.085;

    goldColor += float3(
        goldMacroTone,
        goldMacroTone * 0.79,
        goldMacroTone * 0.43
    );


    // ====================================
    // 3. GOLD VEINS
    // ПЯТЬ СЕТЕЙ
    // ====================================

    float veinA = UnlimitedOreNoise(
        q * 12.0 + float3(4.1,8.3,2.7)
    );

    float veinB = UnlimitedOreNoise(
        q * 12.0 + float3(17.4,3.2,11.8)
    );

    float veinC = UnlimitedOreNoise(
        q * 12.0 + float3(8.6,19.3,5.1)
    );

    float veinD = UnlimitedOreNoise(
        q * 12.0 + float3(13.7,6.4,21.2)
    );

    float veinE = UnlimitedOreNoise(
        q * 12.0 + float3(25.1,14.8,2.9)
    );

    float ridgeA = 1.0 - abs(veinA * 2.0 - 1.0);
    float ridgeB = 1.0 - abs(veinB * 2.0 - 1.0);
    float ridgeC = 1.0 - abs(veinC * 2.0 - 1.0);
    float ridgeD = 1.0 - abs(veinD * 2.0 - 1.0);
    float ridgeE = 1.0 - abs(veinE * 2.0 - 1.0);

    float mainVeins = max(
        max(
            smoothstep(0.86,0.965,ridgeA),
            smoothstep(0.86,0.965,ridgeB)
        ),
        max(
            max(
                smoothstep(0.86,0.965,ridgeC),
                smoothstep(0.86,0.965,ridgeD)
            ),
            smoothstep(0.86,0.965,ridgeE)
        )
    );

    float veinDetail = UnlimitedOreNoise(
        q * 25.0 + float3(9.2,3.4,6.1)
    );

    float veinMicro = UnlimitedOreNoise(
        q * 43.0 + float3(2.3,7.1,5.8)
    );

    float ridgeDetail = 1.0 - abs(
        veinDetail * 2.0 - 1.0
    );

    float ridgeMicro = 1.0 - abs(
        veinMicro * 2.0 - 1.0
    );

    float mediumVeins = smoothstep(
        0.92, 0.99, ridgeDetail
    );

    float tinyVeins = smoothstep(
        0.955, 0.995, ridgeMicro
    );

    float breakup = UnlimitedOreNoise(
        q * 21.0 + float3(6.2,3.8,9.1)
    );

    float veinMask = smoothstep(
        0.25, 0.70, breakup
    );

    mainVeins *= veinMask;
    mediumVeins *= veinMask;
    tinyVeins *= veinMask;

    float veins = clamp(
        mainVeins * 0.95 +
        mediumVeins * 0.60 +
        tinyVeins * 0.35,
        0.0,
        1.0
    );

    float goldVariation = UnlimitedOreNoise(
        q * 32.0 + float3(7.3,4.1,2.8)
    );

    float3 veinColor = lerp(
        bronzeGold,
        brightGold,
        goldVariation
    );

    veinColor = lerp(
        veinColor,
        float3(1.0,0.79,0.40),
        smoothstep(0.72,0.95,goldVariation) * 0.55
    );

    float borderA = smoothstep(0.72,0.86,ridgeA);
    float borderB = smoothstep(0.72,0.86,ridgeB);
    float borderC = smoothstep(0.72,0.86,ridgeC);
    float borderD = smoothstep(0.72,0.86,ridgeD);
    float borderE = smoothstep(0.72,0.86,ridgeE);

    float veinBorder = max(
        max(borderA,borderB),
        max(
            max(borderC,borderD),
            borderE
        )
    );

    goldColor = lerp(
        goldColor,
        float3(0.10,0.045,0.008),
        veinBorder * veinMask * 0.35
    );

    goldColor = lerp(
        goldColor,
        veinColor,
        veins * 0.90
    );


    // Металлическая зернистость.

    float grainDark = 1.0 - smoothstep(
        0.12, 0.34, micro
    );

    float grainBright = smoothstep(
        0.74, 0.92, micro
    );

    goldColor *= 0.88 + micro * 0.25;

    goldColor = lerp(
        goldColor,
        float3(0.065,0.032,0.006),
        grainDark * 0.16
    );

    goldColor = lerp(
        goldColor,
        float3(0.92,0.63,0.20),
        grainBright * 0.18
    );


    float3 patchP = vPos * 15.0;

    // Упрощённое поле пятен:
    // два шума вместо пяти.

    float patchLarge = UnlimitedOreNoise(
        patchP + float3(7.2,3.1,5.8)
    );

    float patchMedium = UnlimitedOreNoise(
        patchP * 2.1 + float3(2.4,8.7,1.3)
    );

    float patchField =
        patchLarge * 0.80 +
        patchMedium * 0.20;

    float goldPatchMask = smoothstep(
        0.39,
        0.48,
        patchField
    );

    
float3 copper=float3(goldColor.r, goldColor.g*0.69, goldColor.b*0.70+goldColor.r*0.16);
return float4(copper,goldPatchMask);
}
float4 UnlimitedTinReference(float3 vPos) {
float3 oreP = vPos * 4.0;

    float3 oreWarp = float3(
        UnlimitedOreNoise(oreP * 0.65 + float3(12.4, 3.1, 7.2)),
        UnlimitedOreNoise(oreP * 0.65 + float3(2.7, 14.2, 5.8)),
        UnlimitedOreNoise(oreP * 0.65 + float3(8.3, 6.4, 17.1))
    );

    float3 oreQ = oreP + (oreWarp - 0.5) * 0.65;

    float depositLarge = UnlimitedOreNoise(oreQ * 2.4);

    float depositMedium = UnlimitedOreNoise(
        oreQ * 4.8 + float3(4.3, 8.1, 2.6)
    );

    float depositShape =
        depositLarge * 0.72 +
        depositMedium * 0.28;

    float boundaryNoise = UnlimitedOreNoise(
        oreQ * 13.0 + float3(5.2, 9.1, 3.7)
    );

    float boundaryField =
        depositShape + (boundaryNoise - 0.5) * 0.075;

    float depositMask = smoothstep(
        0.34,
        0.48,
        boundaryField
    );


    // ==============================================
    // IRON ORE INTERNAL STRUCTURE
    // ==============================================

    float oreLarge = UnlimitedOreNoise(oreQ * 8.0);

    float oreMedium = UnlimitedOreNoise(
        oreQ * 19.0 + float3(3.1, 8.7, 2.4)
    );

    float oreGrain = UnlimitedOreNoise(
        oreQ * 39.0 + float3(7.2, 3.5, 11.4)
    );

    float oreMicro = UnlimitedOreNoise(
        oreQ * 78.0 + float3(4.7, 12.5, 1.9)
    );

    float oreFine = UnlimitedOreNoise(
        oreQ * 125.0 + float3(9.1, 2.3, 6.8)
    );


    // ==============================================
    // HEMATITE COLOR PALETTE — V23
    // Стально-серый, бордовый и красно-бурый.
    // Убраны медные и ярко-оранжевые оттенки.
    // ==============================================

    float3 hematiteDark = float3(
        0.075, 0.065, 0.062
    );

    float3 hematite = float3(
        0.145, 0.075, 0.070
    );

    float3 deepIronRed = float3(
        0.225, 0.085, 0.078
    );

    float3 ironRed = float3(
        0.315, 0.115, 0.105
    );

    float3 oxideBrown = float3(
        0.365, 0.175, 0.150
    );

    float3 mutedMineral = float3(
        0.435, 0.265, 0.235
    );

    float3 steelGray = float3(
        0.285, 0.275, 0.260
    );

    float oreVariation =
        oreLarge * 0.42 +
        oreMedium * 0.36 +
        oreGrain * 0.22;

    float3 oreColor = lerp(
        hematiteDark,
        hematite,
        smoothstep(0.12, 0.62, oreVariation)
    );

    oreColor = lerp(
        oreColor,
        deepIronRed,
        smoothstep(0.36, 0.70, oreVariation)
    );

    oreColor = lerp(
        oreColor,
        ironRed,
        smoothstep(0.55, 0.82, oreMedium) * 0.58
    );

    oreColor = lerp(
        oreColor,
        oxideBrown,
        smoothstep(0.66, 0.88, oreGrain) * 0.32
    );

    oreColor = lerp(
        oreColor,
        mutedMineral,
        smoothstep(0.79, 0.94, oreMicro) * 0.15
    );

    // Стальные серые минеральные включения.
    float steelPatches = smoothstep(
        0.68,
        0.86,
        UnlimitedOreNoise(oreQ * 12.0 + float3(11.7, 3.2, 8.4))
    );

    oreColor = lerp(
        oreColor,
        steelGray,
        steelPatches * 0.30
    );


    // ==============================================
    // COARSE MINERAL GRAINS — V22 STRUCTURE
    // ==============================================

    float darkGrains = 1.0 - smoothstep(
        0.23, 0.43, oreGrain
    );

    float brightGrains = smoothstep(
        0.63, 0.83, oreMicro
    );

    float fineGrains = smoothstep(
        0.69, 0.89, oreFine
    );

    oreColor *= 0.79 + oreGrain * 0.38;
    oreColor *= 0.86 + oreMicro * 0.26;
    oreColor *= 0.93 + oreFine * 0.14;

    oreColor = lerp(
        oreColor,
        float3(0.045, 0.025, 0.024),
        darkGrains * 0.34
    );

    oreColor = lerp(
        oreColor,
        float3(0.49, 0.235, 0.205),
        brightGrains * 0.22
    );

    oreColor = lerp(
        oreColor,
        float3(0.54, 0.31, 0.275),
        fineGrains * 0.11
    );


    // ==============================================
    // DARK MINERAL VEINS
    // ==============================================

    float veinA = UnlimitedOreNoise(
        oreQ * 9.0 + float3(7.2, 3.5, 11.4)
    );

    float veinB = UnlimitedOreNoise(
        oreQ * 17.0 + float3(2.8, 11.4, 5.3)
    );

    float veinField =
        veinA * 0.68 +
        veinB * 0.32;

    float darkVeins = 1.0 - smoothstep(
        0.28,
        0.40,
        veinField
    );

    oreColor = lerp(
        oreColor,
        float3(0.045, 0.020, 0.020),
        darkVeins * 0.42
    );


    // ==============================================
    // SMALL IRON OXIDE INCLUSIONS
    // ==============================================

    float oxideSpots = smoothstep(
        0.76,
        0.91,
        UnlimitedOreNoise(oreQ * 91.0 + float3(13.2, 4.1, 8.7))
    );

    oreColor = lerp(
        oreColor,
        float3(0.49, 0.19, 0.16),
        oxideSpots * 0.20
    );


    
float gray=dot(oreColor,float3(0.299,0.587,0.114));
float3 silver=saturate(gray*2.1+0.055)*float3(0.95,0.99,1.06);
return float4(silver,depositMask);
}

// IRON — direct HLSL port of Ironore2.html (Unlimited Iron Ore V23).
// Like tin/copper/coal, the actual cave rock is the base; this function
// returns only the mineral color and the original procedural deposit mask.
// The mask has a narrow transition and reaches 1 in the deposit interior.
float4 UnlimitedIronReference(float3 vPos) {
    float3 oreP = vPos * 4.0;

    float3 oreWarp = float3(
        UnlimitedOreNoise(oreP * 0.65 + float3(12.4, 3.1, 7.2)),
        UnlimitedOreNoise(oreP * 0.65 + float3(2.7, 14.2, 5.8)),
        UnlimitedOreNoise(oreP * 0.65 + float3(8.3, 6.4, 17.1))
    );

    float3 oreQ = oreP + (oreWarp - 0.5) * 0.65;

    float depositLarge = UnlimitedOreNoise(oreQ * 2.4);

    float depositMedium = UnlimitedOreNoise(
        oreQ * 4.8 + float3(4.3, 8.1, 2.6)
    );

    float depositShape =
        depositLarge * 0.72 +
        depositMedium * 0.28;

    float boundaryNoise = UnlimitedOreNoise(
        oreQ * 13.0 + float3(5.2, 9.1, 3.7)
    );

    float boundaryField =
        depositShape + (boundaryNoise - 0.5) * 0.075;

    float depositMask = smoothstep(
        0.3925,
        0.4275,
        boundaryField
    );


    // ==============================================
    // IRON ORE INTERNAL STRUCTURE
    // ==============================================

    float oreLarge = UnlimitedOreNoise(oreQ * 8.0);

    float oreMedium = UnlimitedOreNoise(
        oreQ * 19.0 + float3(3.1, 8.7, 2.4)
    );

    float oreGrain = UnlimitedOreNoise(
        oreQ * 39.0 + float3(7.2, 3.5, 11.4)
    );

    float oreMicro = UnlimitedOreNoise(
        oreQ * 78.0 + float3(4.7, 12.5, 1.9)
    );

    float oreFine = UnlimitedOreNoise(
        oreQ * 125.0 + float3(9.1, 2.3, 6.8)
    );


    // ==============================================
    // HEMATITE COLOR PALETTE — V23
    // Стально-серый, бордовый и красно-бурый.
    // Убраны медные и ярко-оранжевые оттенки.
    // ==============================================

    float3 hematiteDark = float3(
        0.075, 0.065, 0.062
    );

    float3 hematite = float3(
        0.145, 0.075, 0.070
    );

    float3 deepIronRed = float3(
        0.225, 0.085, 0.078
    );

    float3 ironRed = float3(
        0.315, 0.115, 0.105
    );

    float3 oxideBrown = float3(
        0.365, 0.175, 0.150
    );

    float3 mutedMineral = float3(
        0.435, 0.265, 0.235
    );

    float3 steelGray = float3(
        0.285, 0.275, 0.260
    );

    float oreVariation =
        oreLarge * 0.42 +
        oreMedium * 0.36 +
        oreGrain * 0.22;

    float3 oreColor = lerp(
        hematiteDark,
        hematite,
        smoothstep(0.12, 0.62, oreVariation)
    );

    oreColor = lerp(
        oreColor,
        deepIronRed,
        smoothstep(0.36, 0.70, oreVariation)
    );

    oreColor = lerp(
        oreColor,
        ironRed,
        smoothstep(0.55, 0.82, oreMedium) * 0.58
    );

    oreColor = lerp(
        oreColor,
        oxideBrown,
        smoothstep(0.66, 0.88, oreGrain) * 0.32
    );

    oreColor = lerp(
        oreColor,
        mutedMineral,
        smoothstep(0.79, 0.94, oreMicro) * 0.15
    );

    // Стальные серые минеральные включения.
    float steelPatches = smoothstep(
        0.68,
        0.86,
        UnlimitedOreNoise(oreQ * 12.0 + float3(11.7, 3.2, 8.4))
    );

    oreColor = lerp(
        oreColor,
        steelGray,
        steelPatches * 0.30
    );


    // ==============================================
    // COARSE MINERAL GRAINS — V22 STRUCTURE
    // ==============================================

    float darkGrains = 1.0 - smoothstep(
        0.23, 0.43, oreGrain
    );

    float brightGrains = smoothstep(
        0.63, 0.83, oreMicro
    );

    float fineGrains = smoothstep(
        0.69, 0.89, oreFine
    );

    oreColor *= 0.79 + oreGrain * 0.38;
    oreColor *= 0.86 + oreMicro * 0.26;
    oreColor *= 0.93 + oreFine * 0.14;

    oreColor = lerp(
        oreColor,
        float3(0.045, 0.025, 0.024),
        darkGrains * 0.34
    );

    oreColor = lerp(
        oreColor,
        float3(0.49, 0.235, 0.205),
        brightGrains * 0.22
    );

    oreColor = lerp(
        oreColor,
        float3(0.54, 0.31, 0.275),
        fineGrains * 0.11
    );


    // ==============================================
    // DARK MINERAL VEINS
    // ==============================================

    float veinA = UnlimitedOreNoise(
        oreQ * 4.5 + float3(7.2, 3.5, 11.4)
    );

    float veinB = UnlimitedOreNoise(
        oreQ * 8.5 + float3(2.8, 11.4, 5.3)
    );

    float veinField =
        veinA * 0.68 +
        veinB * 0.32;

    float darkVeins = 1.0 - smoothstep(
        0.28,
        0.40,
        veinField
    );

    oreColor = lerp(
        oreColor,
        float3(0.045, 0.020, 0.020),
        darkVeins * 0.42
    );


    // ==============================================
    // SMALL IRON OXIDE INCLUSIONS
    // ==============================================

    float oxideSpots = smoothstep(
        0.76,
        0.91,
        UnlimitedOreNoise(oreQ * 91.0 + float3(13.2, 4.1, 8.7))
    );

    oreColor = lerp(
        oreColor,
        float3(0.49, 0.19, 0.16),
        oxideSpots * 0.20
    );
    return float4(oreColor,depositMask);
}

// Obsidian9.html: the user's original two-frequency 3D cellular glass
// palette, chip borders and highlights, ported from GLSL to URP HLSL.
// Jittered nearest-cell directions approximate the reference relief without
// derivatives inside a divergent ore-region branch.
float3 UnlimitedObsidianCell(float3 P,float scale,out float3 nearestDelta)
{
    float3 q=P*scale;
    float3 cellBase=floor(q), f=frac(q);
    float3 start=cellBase-step(f,float3(.5,.5,.5));
    float d1=10.0,d2=10.0,cellValue=0.0;
    nearestDelta=0.0;
    [unroll] for(int x=0;x<2;x++)
    [unroll] for(int y=0;y<2;y++)
    [unroll] for(int z=0;z<2;z++)
    {
        float3 offset=float3(x,y,z);
        float3 id=start+offset;
        float rnd=UnlimitedOreNoiseHash(id);
        float3 jitter=float3(
            UnlimitedOreNoiseHash(id+float3(1.7,3.1,5.2)),
            UnlimitedOreNoiseHash(id+float3(4.3,2.2,7.1)),
            UnlimitedOreNoiseHash(id+float3(8.1,6.4,1.3)));
        jitter=.22+jitter*.56;
        float3 delta=(f-(start-cellBase))-(offset+jitter);
        float d=dot(delta,delta);
        if(d<d1){d2=d1;d1=d;cellValue=rnd;nearestDelta=delta;}
        else if(d<d2)d2=d;
    }
    return float3(cellValue,sqrt(d1),sqrt(d2)-sqrt(d1));
}
float3 UnlimitedObsidianReference(float3 worldP,float3 N,out float3 reflection)
{
    float3 largeDelta,smallDelta;
    float3 P=worldP*4.0;
    float3 big=UnlimitedObsidianCell(P,3.6,largeDelta);
    float3 small=UnlimitedObsidianCell(P+float3(3.7,8.2,2.4),7.2,smallDelta);
    float bigInterior=smoothstep(.025,.16,big.z);
    float smallInterior=smoothstep(.015,.095,small.z);
    float borders=max((1.0-smoothstep(.006,.045,big.z))*.85,
                      (1.0-smoothstep(.004,.027,small.z))*.48);
    float3 blackGlass=float3(.003,.002,.008);
    float3 darkPurple=float3(.012,.004,.026);
    float3 purpleGlass=float3(.032,.009,.068);
    float3 violetGlass=float3(.075,.020,.135);
    float3 brightPurple=float3(.125,.045,.205);
    float3 bigColor=lerp(darkPurple,purpleGlass,smoothstep(.12,.88,big.x));
    bigColor=lerp(bigColor,violetGlass,smoothstep(.72,.98,big.x)*.48);
    float3 smallColor=lerp(blackGlass,violetGlass,smoothstep(.08,.94,small.x));
    smallColor=lerp(smallColor,brightPurple,smoothstep(.78,.99,small.x)*.35);
    float3 color=lerp(bigColor,smallColor,.34);
    color*=.62+bigInterior*.38;
    color=lerp(color,blackGlass,borders*.88);
    color+=float3(.022,.008,.045)*(bigInterior*.20+smallInterior*.12);
    color+=float3(.045,.018,.085)*smoothstep(.82,.98,big.x)*bigInterior;
    color+=float3(.022,.009,.045)*smoothstep(.88,.99,small.x)*smallInterior;
    float3 facet=(largeDelta*(big.x-.5)*bigInterior+smallDelta*(small.x-.5)*smallInterior*.5);
    facet-=N*dot(facet,N);
    float3 n=normalize(N+facet*.85);
    Light light=GetMainLight();
    float3 L=SafeNormalize(light.direction),V=SafeNormalize(GetWorldSpaceViewDir(worldP)),H=SafeNormalize(L+V);
    float ndh=saturate(dot(n,H)),ndv=saturate(dot(n,V));
    reflection=float3(.38,.30,.53)*pow(ndh,25.0)*.38+
        float3(.68,.57,.88)*pow(ndh,115.0)*.78+
        float3(.095,.025,.18)*pow(1.0-ndv,4.0)*.8+
        float3(.08,.025,.15)*(bigInterior*.18+smallInterior*.10)+
        float3(.045,.014,.085)*borders*.12;
    return color;
}

// Original procedural molten rock: thick cracked cooling crust over glowing
// orange/yellow lava. Only the radiance shimmers; the hazardous mask is static.
float3 UnlimitedMagmaReference(float3 P,out float3 glow)
{
    float3 q=P*1.8;
    float3 warp=float3(UnlimitedOreNoise(q*.75+float3(7,1,3)),
        UnlimitedOreNoise(q*.75+float3(2,8,1)),UnlimitedOreNoise(q*.75+float3(3,4,9)));
    q+=(warp-.5)*.65;
    float n=UnlimitedOreNoise(q*1.65);
    float detailed=UnlimitedOreNoise(q*5.6+float3(3.1,8.5,1.9));
    float channels=1.0-smoothstep(.035,.16,abs(n-.52)+(detailed-.5)*.065);
    float cracked=1.0-smoothstep(.015,.065,abs(UnlimitedOreNoise(q*3.8)-.5));
    float molten=saturate(max(channels,cracked*.42));
    float grain=UnlimitedOreNoise(q*27.0);
    float3 basalt=lerp(float3(.028,.012,.009),float3(.15,.045,.019),grain);
    float3 red=lerp(float3(.31,.026,.005),float3(1.0,.21,.015),smoothstep(.20,.76,molten));
    float3 hot=lerp(red,float3(1.0,.72,.14),smoothstep(.75,.99,molten));
    float pulse=.9+.1*sin(_Time.y*2.2+P.x*.7+P.z*.53+detailed*3.0);
    glow=hot*(.12+molten*molten*1.45)*pulse;
    return lerp(basalt,hot,molten);
}

float3 UnlimitedOreOverlay(float3 baseColor,float3 P,float3 N,float mode,float3 dx,float3 dy,out float3 emission)
{
    emission=0;
    UNITY_BRANCH if (_UnlimitedOreReady<0.5 || mode<-.5) return baseColor;
    float4 weights=0;
    int kind=0;
    float weight=1.0;
    if(mode>.5)kind=(int)mode;
    else{
        float3 sampleP=P-normalize(N)*0.01;
        kind=UnlimitedOreKind(sampleP,weight);
        if(kind==0)return baseColor;
    }
    UNITY_BRANCH if(kind==5){
        float3 reflection;
        float3 glass=UnlimitedObsidianReference(P,N,reflection);
        emission=reflection*weight;
        return lerp(baseColor,glass,weight);
    }
    UNITY_BRANCH if(kind==6){
        float3 glow;float3 lava=UnlimitedMagmaReference(P,glow);
        emission=glow*weight;
        return lerp(baseColor,lava,weight);
    }
    if(kind==1)weights.x=weight;
    else if(kind==2)weights.y=weight;
    else if(kind==3)weights.z=weight;
    else if(kind==4)weights.w=weight;
    // Mineral texture doubled relative to previous scale; geology unchanged.
    float3 q=P/9.0;
    float3 result=baseColor;
    UNITY_BRANCH if(weights.x>0.0001) {float4 t=UnlimitedCoalReference(q); result+=(t.rgb-baseColor)*t.a*weights.x;}
    UNITY_BRANCH if(weights.y>0.0001) {float4 t=UnlimitedCopperReference(q); result+=(t.rgb-baseColor)*t.a*weights.y;}
    UNITY_BRANCH if(weights.z>0.0001) {float4 t=UnlimitedTinReference(q); result+=(t.rgb-baseColor)*t.a*weights.z;}
    UNITY_BRANCH if(weights.w>0.0001) {float4 t=UnlimitedIronReference(q); result+=(t.rgb-baseColor)*t.a*weights.w;}
    return result;
}
#endif
