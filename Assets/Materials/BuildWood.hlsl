#ifndef UNLIMITED_BUILD_WOOD_INCLUDED
#define UNLIMITED_BUILD_WOOD_INCLUDED
// Port of the supplied Oak Plank Planet shader, projected onto building surfaces.
float OakHash(float3 p) {
    p=frac(p*0.3183099+(float3)0.1);
    p*=17.0;
    return frac(p.x*p.y*p.z*(p.x+p.y+p.z));
}

float OakHash2(float2 p) {
    return frac(
        sin(dot(p,float2(127.1,311.7)))*43758.5453
    );
}

// NOISE

float OakNoise(float3 x) {
    float3 i=floor(x);
    float3 f=frac(x);

    f=f*f*(3.0-2.0*f);

    return lerp(
        lerp(
            lerp(OakHash(i),OakHash(i+float3(1,0,0)),f.x),
            lerp(OakHash(i+float3(0,1,0)),OakHash(i+float3(1,1,0)),f.x),
            f.y
        ),
        lerp(
            lerp(OakHash(i+float3(0,0,1)),OakHash(i+float3(1,0,1)),f.x),
            lerp(OakHash(i+float3(0,1,1)),OakHash(i+float3(1,1,1)),f.x),
            f.y
        ),
        f.z
    );
}

// OAK GRAIN

float oakGrain(float2 uv,float seed) {

    float broad=OakNoise(float3(
        uv.x*3.0+seed,
        uv.y*1.5,
        seed+2.0
    ));

    float medium=OakNoise(float3(
        uv.x*12.0+broad*2.0,
        uv.y*5.0,
        seed+7.0
    ));

    float fine=OakNoise(float3(
        uv.x*40.0+medium*1.5,
        uv.y*14.0,
        seed+13.0
    ));

    float fibers=sin(
        uv.x*115.0+
        broad*8.0+
        medium*4.0
    );

    fibers=fibers*0.5+0.5;

    return
        broad*0.35+
        medium*0.29+
        fine*0.22+
        fibers*0.14;
}

// OAK KNOTS

float oakKnots(float2 uv,float seed) {

    float result=0.0;

    for(int i=0;i<2;i++) {

        float fi=float(i);

        float2 center=float2(
            0.18+OakHash2(float2(seed,fi+1.0))*0.64,
            0.15+OakHash2(float2(seed+5.0,fi+2.0))*0.70
        );

        float2 d=uv-center;
        d.x*=1.8;

        float dist=length(d);

        float core=exp(-dist*dist*240.0);
        float rings=sin(dist*105.0)*exp(-dist*8.0);

        result+=core*0.7+rings*0.18;
    }

    return result;
}

// CONCENTRIC WOOD SWIRLS

float oakSwirls(float2 uv,float seed) {

    float result=0.0;

    for(int i=0;i<2;i++) {

        float fi=float(i);

        float2 center=float2(
            0.18+OakHash2(float2(seed+31.0,fi+2.0))*0.64,
            0.16+OakHash2(float2(seed+47.0,fi+5.0))*0.68
        );

        float2 p=uv-center;

        float warp=OakNoise(float3(
            p*7.0,
            seed+fi*3.0
        ));

        p.x*=0.82;

        float dist=length(p);

        dist+=
            (warp-0.5)*0.055+
            sin(p.x*18.0+p.y*13.0)*0.008;

        float wave=sin(
            dist*105.0+
            warp*3.0
        );

        float ring=smoothstep(
            0.48,
            0.88,
            wave*0.5+0.5
        );

        float envelope=exp(-dist*4.2);

        result+=ring*envelope*0.16;
    }

    return result;
}

// CRACKS

float oakCracks(float2 uv,float seed) {

    float n=OakNoise(float3(
        uv.x*16.0+seed,
        uv.y*6.0,
        seed*3.0
    ));

    float line=sin(
        uv.x*100.0+
        OakNoise(float3(uv.x*9.0,uv.y*4.0,seed))*9.0
    );

    return
        smoothstep(0.92,0.99,n)*
        smoothstep(0.65,0.96,line);
}

// OAK COLOR

float3 oakColor(float2 uv,float seed) {

    uv*=2.0;

    float grain=oakGrain(uv,seed);
    float knots=oakKnots(uv,seed);
    float cracks=oakCracks(uv,seed);
    float swirls=oakSwirls(uv,seed);

    float variation=OakNoise(float3(
        uv.x*2.0+seed,
        uv.y*2.0,
        seed+21.0
    ));

    float3 darkOak=float3(0.105,0.078,0.057);
    float3 midOak=float3(0.235,0.180,0.125);
    float3 lightOak=float3(0.355,0.290,0.215);

    float3 color=lerp(
        darkOak,
        midOak,
        smoothstep(0.20,0.72,grain)
    );

    color=lerp(
        color,
        lightOak,
        smoothstep(0.69,0.91,grain)*0.42
    );

    color*=0.84+variation*0.28;

    color*=1.0-knots*0.48;
    color*=1.0-cracks*0.42;
    color*=1.0-swirls;

    float highlights=smoothstep(0.77,0.94,grain);

    color+=float3(0.027,0.021,0.014)*highlights;

    return color;
}

float3 nailMaterial(float2 p) {

    float d=length(p);

    float head=1.0-smoothstep(
        0.0633,
        0.0700,
        d
    );

    float rim=exp(
        -pow((d-0.0547)/0.008,2.0)
    );

    float center=exp(-d*d*337.5);

    float irregular=OakNoise(float3(p*45.0,7.0));

    float3 iron=float3(0.025,0.027,0.028);
    float3 ironLight=float3(0.15,0.145,0.13);

    float3 metal=lerp(
        iron,
        ironLight,
        rim*0.75
    );

    metal=lerp(
        metal,
        float3(0.012,0.013,0.014),
        center*0.45
    );

    metal+=(float3)0.025*irregular;

    float highlight=exp(
        -dot(
            p-float2(-0.0233,0.0233),
            p-float2(-0.0233,0.0233)
        )*2025.0
    );

    metal+=float3(0.10,0.095,0.085)*highlight;

    return lerp((float3)0.0,metal,head);
}


float3 UnlimitedPlank(float2 uv) {
    float rowCoord=uv.y*4.0;
    float row=floor(rowCoord), rowLocal=frac(rowCoord);
    float columnCoord=uv.x*(4.0/2.571429)+frac(row*.5);
    float column=floor(columnCoord), columnLocal=frac(columnCoord);
    float seed=OakHash(float3(row,column,17.0));
    float2 grainUV=float2(columnLocal*1.8+seed*8.0,rowLocal*1.4+seed*3.0);
    float3 color=oakColor(grainUV,seed*13.0);
    float rowEdge=min(rowLocal,1-rowLocal), columnEdge=min(columnLocal,1-columnLocal);
    float gap=max(1-smoothstep(.009,.015,rowEdge),1-smoothstep(.007,.013,columnEdge));
    color*=1-gap*.76;
    color*=1-exp(-rowEdge*rowEdge*6400)*.10;
    // Four round forged nails per board: nearest corner is sufficient.
    float2 nailPosition=float2(columnLocal<.5?.15:.85,rowLocal<.5?.17:.83);
    float2 p=(float2(columnLocal,rowLocal)-nailPosition)*float2(2.571429,1);
    float d=length(p), mask=1-smoothstep(.0633,.0700,d);
    float shadow=1-smoothstep(.072,.0833,d);
    color*=1-shadow*.22;
    return lerp(color,nailMaterial(p),mask);
}
 float barkHash3(float3 p){p=frac(p*.1031);p+=dot(p,p.yzx+33.33);return frac((p.x+p.y)*p.z);}
 float barkNoise3(float3 p){
 float3 q=floor(p),f=frac(p);f=f*f*(3-2*f);
 float a=lerp(barkHash3(q),barkHash3(q+float3(1,0,0)),f.x);
 float b=lerp(barkHash3(q+float3(0,1,0)),barkHash3(q+float3(1,1,0)),f.x);
 float c=lerp(barkHash3(q+float3(0,0,1)),barkHash3(q+float3(1,0,1)),f.x);
 float d=lerp(barkHash3(q+float3(0,1,1)),barkHash3(q+float3(1,1,1)),f.x);
 return lerp(lerp(a,b,f.y),lerp(c,d,f.y),f.z);
 }
 // Elongated cellular plates. Distances remain continuous across cell boundaries.
 float3 barkCells(float3 p){
 float3 baseCell=floor(p), f=frac(p);
 float d1=100, d2=100, tone=0;
 [loop] for(int z=-1;z<=1;z++){
 [loop] for(int y=-1;y<=1;y++){
 [loop] for(int x=-1;x<=1;x++){
 float3 offset=float3(x,y,z), id=baseCell+offset;
 float3 jitter=float3(barkHash3(id+11),barkHash3(id+37),barkHash3(id+73));
 float3 delta=offset+.2+.6*jitter-f;
 float d=dot(delta,delta);
 if(d<d1){d2=d1;d1=d;tone=barkHash3(id+97);}
 else {d2=min(d2,d);}
 }}}
 return float3(sqrt(d1),sqrt(d2)-sqrt(d1),tone);
 }

float3 UnlimitedLogBark(float3 worldPos, inout float3 n) {
 float distanceToCamera=distance(GetCameraPositionWS(),worldPos);
 float3 c;
 [branch] if(distanceToCamera < 10.0){
 // Continuous object-space bark; all detail bands are footprint filtered.
 float3 p=worldPos*float3(87,21,87);
 float footprint=max(length(ddx(p)),length(ddy(p)));
 float visible=1-smoothstep(.60,2.28,footprint);
 float3 warp=float3(barkNoise3(p*1.4+11),barkNoise3(p*1.4+29),barkNoise3(p*1.4+53));
 float3 warp2=float3(barkNoise3(p*3.1+13),barkNoise3(p*3.1+31),barkNoise3(p*3.1+57));
 float3 q=p+(warp-.5)*.65+(warp2-.5)*.19*(1-smoothstep(.72,2.10,footprint));
 float3 cells=barkCells(q);
 float aa=max(.009, footprint*.85);
 float broad=barkNoise3(p*.16+39);
 float medium=lerp(.5,barkNoise3(p*2.1+17),1-smoothstep(.48,1.68,footprint));
 float crackWidth=lerp(.022,.048,broad);
 float plate=smoothstep(max(0,crackWidth-aa),crackWidth+.045+aa,cells.y);
 float3 fp=p*float3(3.0,1.0,3.0);
 fp.xz+=(float2(barkNoise3(p*1.3+53),barkNoise3(p*1.3+71))-.5)*1.5;
 float ff=1-smoothstep(.96,3.90,max(length(ddx(fp)),length(ddy(fp))));
 float fibre=.5;
 [branch] if(ff>0) fibre=barkNoise3(fp+83);
 float3 gp=p*float3(2.0,1.5,2.0);
 float gf=1-smoothstep(1.08,4.2,max(length(ddx(gp)),length(ddy(gp))));
 float grain=.5;
 [branch] if(gf>0) grain=barkNoise3(gp+101);
 float3 sp=p*float3(5,2,5);
 float sf=1-smoothstep(.84,3.30,max(length(ddx(sp)),length(ddy(sp))));
 float splinter=.5;
 [branch] if(sf>0) splinter=barkNoise3(sp+121);
 float interior=smoothstep(.035,.15,cells.y)*plate;
 float wood=(fibre-.5)*.24*ff+(grain-.5)*.19*gf+(splinter-.5)*.065*sf;
 [branch] if(distanceToCamera < 3.0){
 float relief=lerp(.55,plate*(.53+.13*medium+.12*broad)+interior*wood,visible);
 float3 dx=ddx(worldPos),dy=ddy(worldPos);
 float3 r1=cross(dy,n),r2=cross(n,dx);
 float det=dot(dx,r1);
 float3 grad=(r1*ddx(relief)+r2*ddy(relief))*sign(det)/max(abs(det),1e-8);
 float3 bump=grad*.0055;
 bump*=min(1.0,.28/max(length(bump),.0001));
 n=normalize(n-bump*visible);
 }
 float3 baseColor=lerp(float3(.105,.083,.064),float3(.225,.185,.143),saturate(broad*.6+medium*.4));
 baseColor*=lerp(1,.92+.16*cells.z,plate*visible);
 float3 fissure=baseColor*lerp(.40,.64,medium);
 c=lerp(baseColor,lerp(fissure,baseColor,plate),visible);
 c*=1+interior*visible*((fibre-.5)*.21*ff+(grain-.5)*.16*gf+(splinter-.5)*.05*sf);
 // Two enhanced color-only noise bands; no additional bump or cracks.
 float3 tintCoarseP=p*.075+float3(19,47,83);
 float tintCoarse=barkNoise3(tintCoarseP);
 float tintCoarseFade=1-smoothstep(.45,1.2,max(length(ddx(tintCoarseP)),length(ddy(tintCoarseP))));
 float3 tintFineP=p*.65+float3(71,23,109);
 float tintFine=barkNoise3(tintFineP);
 float tintFineFade=1-smoothstep(.35,.95,max(length(ddx(tintFineP)),length(ddy(tintFineP))));
 c*=1+(tintCoarse-.5)*float3(.30,.475,.625)*tintCoarseFade;
 c*=1-tintFine*float3(.30,.40,.475)*tintFineFade;
 // Fine brown granular albedo, across plates and fissures alike.
 float3 brownGrainP=worldPos*float3(620,620,620)+float3(137,59,211);
 float brownGrainFootprint=max(length(ddx(brownGrainP)),length(ddy(brownGrainP)));
 float brownGrainFade=1-smoothstep(.25,.85,brownGrainFootprint);
 float brownGrain=.5;
 [branch] if(brownGrainFade>0) brownGrain=barkNoise3(brownGrainP);
 c*=1+(brownGrain-.5)*float3(.32,.43,.56)*brownGrainFade;
 }else{
 float3 p=worldPos*float3(87,21,87);
 float broad=barkNoise3(p*.16+39);
 c=lerp(float3(.105,.083,.064),float3(.225,.185,.143),broad*.6+.2);
 float tint=barkNoise3(p*.075+float3(19,47,83));
 c*=1+(tint-.5)*float3(.30,.475,.625);
 [branch] if(distanceToCamera < 32.0){
 float fine=barkNoise3(p*.65+float3(71,23,109));
 float3 f=p*.65;
 float fade=1-smoothstep(.35,.95,max(length(ddx(f)),length(ddy(f))));
 c*=1-fine*float3(.30,.40,.475)*fade;
 }
 }
 return c;
}
#endif
