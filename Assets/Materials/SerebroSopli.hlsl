#ifndef UNLIMITED_SEREBRO_SOPLI_INCLUDED
#define UNLIMITED_SEREBRO_SOPLI_INCLUDED
// Archived former iron mineral shader. Not used by WorldOre or generation.
// To sample at the original world scale: UnlimitedSerebroSopliReference(P/9.0).
float UnlimitedSerebroSopliNoiseHash(float3 p) {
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

float UnlimitedSerebroSopliNoise(float3 x) {

    float3 i=floor(x);
    float3 f=frac(x);

    f=f*f*(3.0-2.0*f);

    float a=UnlimitedSerebroSopliNoiseHash(i);
    float b=UnlimitedSerebroSopliNoiseHash(i+float3(1,0,0));
    float c=UnlimitedSerebroSopliNoiseHash(i+float3(0,1,0));
    float d=UnlimitedSerebroSopliNoiseHash(i+float3(1,1,0));

    float e=UnlimitedSerebroSopliNoiseHash(i+float3(0,0,1));
    float f1=UnlimitedSerebroSopliNoiseHash(i+float3(1,0,1));
    float g=UnlimitedSerebroSopliNoiseHash(i+float3(0,1,1));
    float h=UnlimitedSerebroSopliNoiseHash(i+float3(1,1,1));

    return lerp(
        lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y),
        lerp(lerp(e,f1,f.x),lerp(g,h,f.x),f.y),
        f.z
    );
}


// IRON — original 3D procedural mineral grain, revised hematite palette.
// The vein sheets are isosurfaces of smooth 3D noise rather than random
// colored spots. They join naturally across mesh and chunk boundaries.
float4 UnlimitedSerebroSopliReference(float3 vPos) {
    float3 oreP=vPos*4.0;
    float3 oreWarp=float3(
        UnlimitedSerebroSopliNoise(oreP*.65+float3(12.4,3.1,7.2)),
        UnlimitedSerebroSopliNoise(oreP*.65+float3(2.7,14.2,5.8)),
        UnlimitedSerebroSopliNoise(oreP*.65+float3(8.3,6.4,17.1)));
    float3 oreQ=oreP+(oreWarp-.5)*.65;

    // Dense, opaque bluish-grey hematite/magnetite, with a muted neutral
    // umber mineral phase. No red/bloodstone or orange/copper/gold palette.
    float mineralLarge=UnlimitedSerebroSopliNoise(oreQ*2.4);
    float mineralMedium=UnlimitedSerebroSopliNoise(oreQ*4.8+float3(4.3,8.1,2.6));
    float mineralMass=smoothstep(.24,.78,mineralLarge*.72+mineralMedium*.28);
    float grain=UnlimitedSerebroSopliNoise(oreQ*39.0+float3(7.2,3.5,11.4));
    float micro=UnlimitedSerebroSopliNoise(oreQ*78.0+float3(4.7,12.5,1.9));
    float mineralStreak=UnlimitedSerebroSopliNoise(oreQ*8.0);
    float3 oreColor=lerp(float3(.105,.125,.147),float3(.230,.257,.279),mineralMass);
    float mutedOxide=smoothstep(.40,.77,mineralStreak)*.50;
    oreColor=lerp(oreColor,float3(.280,.246,.218),mutedOxide);
    oreColor*=.82+.36*grain;
    oreColor*=.9+.20*micro;
    oreColor=lerp(oreColor,float3(.365,.372,.374),
        smoothstep(.74,.92,grain)*.34);

    // Copper reference uses 12 / 25 / 43 with the same q=P/9 base.
    // Here 6 / 12.5 / 21.5 gives twice the physical wavelength and
    // approximately twice the width. Multiple continuous ridges create
    // readable branching metallic veins, rather than dark cloudy blotches.
    float ridgeA=1.0-abs(2.0*UnlimitedSerebroSopliNoise(oreQ*6.0+float3(4.1,8.3,2.7))-1.0);
    float ridgeB=1.0-abs(2.0*UnlimitedSerebroSopliNoise(oreQ*6.0+float3(17.4,3.2,11.8))-1.0);
    float ridgeC=1.0-abs(2.0*UnlimitedSerebroSopliNoise(oreQ*6.0+float3(8.6,19.3,5.1))-1.0);
    // One continuous main network, with irregular subsidiary mineral
    // branches. Breakup modulates the veins themselves, not the rock blend.
    float branchB=smoothstep(.20,.64,mineralStreak);
    float branchC=smoothstep(.38,.75,mineralMedium);
    float mainVeins=max(smoothstep(.86,.965,ridgeA),
        max(smoothstep(.86,.965,ridgeB)*branchB,smoothstep(.86,.965,ridgeC)*branchC));
    float darkRim=max(smoothstep(.72,.86,ridgeA),
        max(smoothstep(.72,.86,ridgeB)*branchB,smoothstep(.72,.86,ridgeC)*branchC));
    float ridgeDetail=1.0-abs(2.0*UnlimitedSerebroSopliNoise(oreQ*12.5+float3(9.2,3.4,6.1))-1.0);
    float ridgeMicro=1.0-abs(2.0*UnlimitedSerebroSopliNoise(oreQ*21.5+float3(2.3,7.1,5.8))-1.0);
    float detailVeins=smoothstep(.92,.985,ridgeDetail);
    float microVeins=smoothstep(.955,.995,ridgeMicro);
    float3 veinColor=lerp(float3(.405,.445,.485),float3(.695,.732,.762),.20+.65*micro+.15*grain);
    veinColor*=.78+.36*grain;
    oreColor=lerp(oreColor,float3(.052,.063,.074),darkRim*.80);
    oreColor=lerp(oreColor,veinColor,mainVeins);
    oreColor=lerp(oreColor,float3(.420,.455,.484),detailVeins*.40+microVeins*.12);

    // Absolutely no base-rock mask inside the deposit. All tonal variance
    // belongs to iron itself. Only UnlimitedOreKind's border controls blend.
    return float4(saturate(oreColor),1.0);
}

#endif
