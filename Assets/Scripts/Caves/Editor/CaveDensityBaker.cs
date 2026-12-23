using System; using System.Collections.Generic; using System.IO; using UnityEditor; using UnityEngine;
namespace Unlimited.Caves {
internal sealed class CaveDensityBaker {
[System.Serializable] class Tunnel { public bool expanded; public int face = -1; public Vector3 a, b; public float radius = 4; public bool openStart, openEnd; public bool safeRampPort; public List<Vector3> points = new List<Vector3>(); public List<float> widths = new List<float>(); }
[System.Serializable] class Volume { public bool expanded; public Vector3 center = new Vector3(25,25,25); public Vector3 radii = new Vector3(5,5,5); }
static readonly Vector3[] directions = {Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back};
const float PortRadius = 3f;
static Vector3 Port(int f)=>Vector3.one*25+directions[f]*25;
static Vector3 Clamp(Vector3 v,float lo,float hi)=>new Vector3(Mathf.Clamp(v.x,lo,hi),Mathf.Clamp(v.y,lo,hi),Mathf.Clamp(v.z,lo,hi));
void Ensure(Tunnel t){if(t.points==null)t.points=new List<Vector3>();if(t.widths==null)t.widths=new List<float>();if(t.points.Count==0){t.points.Add(t.a);t.points.Add(t.b);}while(t.widths.Count<t.points.Count)t.widths.Add(t.radius);}
static bool RampPort(Tunnel t)=>t.safeRampPort&&(t.face==2||t.face==3);
static Vector3 RampAxis(Tunnel t)=>new Vector3(2,1,0)*(t.face==2?1:-1);
static float RampBoundary(Vector3 p,Tunnel t){var delta=p-Port(t.face);var axis=RampAxis(t).normalized;return (delta-axis*Vector3.Dot(delta,axis)).magnitude-PortRadius;}
void Nodes(Tunnel t,out List<Vector3> p,out List<float> r){Ensure(t);p=new List<Vector3>(t.points);r=new List<float>(t.widths);if(t.face>=0){p.Add(RampPort(t)?Port(t.face)-RampAxis(t)*4:Port(t.face)-directions[t.face]*4);r.Add(PortRadius);}}
static Vector3 Curve(List<Vector3> p,int i,float u){var a=p[Mathf.Max(0,i-1)];var b=p[i];var c=p[i+1];var d=p[Mathf.Min(p.Count-1,i+2)];return Clamp(0.5f*((2*b)+(-a+c)*u+(2*a-5*b+4*c-d)*u*u+(-a+3*b-3*c+d)*u*u*u),4,46);}
static float Ellipsoid(Vector3 p,Vector3 c,Vector3 r){var q=p-c;return (new Vector3(q.x/r.x,q.y/r.y,q.z/r.z).magnitude-1)*Mathf.Min(r.x,Mathf.Min(r.y,r.z));}
struct Segment {public Vector3 a,b; public float ra,rb; public float Distance(Vector3 p){var d=b-a;float u=Mathf.Clamp01(Vector3.Dot(p-a,d)/Mathf.Max(d.sqrMagnitude,0.00001f));return Vector3.Distance(p,a+d*u)-Mathf.Lerp(ra,rb,u);} }
float Field(Vector3 p,List<Segment> segments){ var original=p; if(walkableFloor){
            float e=Mathf.Min(Mathf.Min(p.x,50-p.x),Mathf.Min(p.z,50-p.z));
            float w=Mathf.SmoothStep(0,1,Mathf.Clamp01((e-5f)/7f));
            float h=Mathf.SmoothStep(0,1,Mathf.Clamp01((original.y-22f)/4f));
            float ridge=1f-2f*Mathf.Abs(Mathf.Sin(original.y*.39f+original.x*.16f-original.z*.12f));
            p.x+=w*(2.4f*Mathf.Sin(original.z*.21f+original.y*.28f)+h*1.35f*ridge);
            p.z+=w*(2.2f*Mathf.Sin(original.x*.24f-original.y*.31f)+h*1.2f*(1f-2f*Mathf.Abs(Mathf.Sin(original.y*.47f-original.x*.19f))));
            p.y+=w*h*(2.3f*Mathf.Sin(original.x*.24f+original.z*.21f)+1.1f*Mathf.Sin(original.z*.53f-original.x*.36f));
        } float d=mainHall?Ellipsoid(p,center,radii):100f; foreach(var h in halls)d=Mathf.Min(d,Ellipsoid(p,h.center,h.radii)); foreach(var s in segments)d=Mathf.Min(d,s.Distance(p)); foreach(var rock in rocks)d=Mathf.Max(d,-Ellipsoid(p,rock.center,rock.radii)); p=original; float edge=Mathf.Min(Mathf.Min(p.x,50-p.x),Mathf.Min(Mathf.Min(p.y,50-p.y),Mathf.Min(p.z,50-p.z))); float n=(Mathf.Sin(p.x*.72f+Mathf.Sin(p.z*.43f))*Mathf.Sin(p.y*.61f)+.35f*Mathf.Sin(p.z*1.7f+p.x*.9f)); d+=noise*n+detail*Mathf.Sin(p.x*3.1f+p.z)*Mathf.Sin(p.y*2.7f)*Mathf.Sin(p.z*3.3f); if(walkableFloor){float wave=.32f*Mathf.Sin(p.x*.19f)*Mathf.Sin(p.z*.17f); float blend=Mathf.SmoothStep(0,1,Mathf.Clamp01((edge-4f)/7f)); d=Mathf.Max(d,22f+wave*blend-p.y);} float boundary=10; foreach(var t in tunnels){if(t.face<0)continue;var axis=directions[t.face];var delta=p-Port(t.face);float axial=Vector3.Dot(delta,axis);if(axial>=-5)boundary=Mathf.Min(boundary,RampPort(t)?RampBoundary(p,t):(delta-axis*axial).magnitude-PortRadius);} return Mathf.Lerp(boundary,d,Mathf.SmoothStep(0,1,Mathf.Clamp01(edge/4))); }
[Serializable] class ModuleData { public bool walkableFloor; public bool mainHall; public Vector3 center,radii; public float noise,detail; public List<Tunnel> tunnels; public List<Volume> halls,rocks; }
bool walkableFloor; bool mainHall; Vector3 center,radii; float noise,detail; List<Tunnel> tunnels; List<Volume> halls,rocks;
internal byte[] Bake(string json,out int air) {
var d=JsonUtility.FromJson<ModuleData>(json); walkableFloor=d.walkableFloor;mainHall=d.mainHall;center=d.center;radii=d.radii;noise=d.noise;detail=d.detail;tunnels=d.tunnels;halls=d.halls;rocks=d.rocks;
var seg=new List<Segment>();
foreach(var t in tunnels){Nodes(t,out var p,out var r);for(int k=0;k<p.Count-1;k++){var prev=p[k];float radius=r[k];for(int i=1;i<=12;i++){float u=i/12f;var next=Curve(p,k,u);float nr=Mathf.Lerp(r[k],r[k+1],u);seg.Add(new Segment{a=prev,b=next,ra=radius,rb=nr});prev=next;radius=nr;}}if(t.face>=0)seg.Add(new Segment{a=p[p.Count-1],b=Port(t.face)+(RampPort(t)?RampAxis(t):directions[t.face])*2,ra=PortRadius,rb=PortRadius});}
var bytes=new byte[51*51*51*2]; int j=0;air=0;for(int z=0;z<=50;z++)for(int y=0;y<=50;y++)for(int x=0;x<=50;x++){float f=Field(new Vector3(x,y,z),seg);if(float.IsNaN(f)||float.IsInfinity(f))throw new Exception("Invalid field");int v=Mathf.Clamp(Mathf.RoundToInt(f*256),-32767,32767);if(v<0)air++;bytes[j++]=(byte)(v&255);bytes[j++]=(byte)((v>>8)&255);}return bytes;
}
[MenuItem("Unlimited/Caves/Bake density library")]
[MenuItem("Unlimited/Caves/Repair density library (safe)")]
static void Run(){
 if(EditorApplication.isPlayingOrWillChangePlaymode)return;
 var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
 if(!world||world.meshes==null||world.meshes.Length==0){Debug.LogError("[CaveDensity] Missing Underground Cave World or empty mesh library");return;}
 // Build all data from the exact authored asset before touching the scene or any old bake.
 var result=new TextAsset[world.meshes.Length];
 var payloads=new Dictionary<string,byte[]>();var keys=new string[result.Length];
 int count=0;
 string folder="Assets/UnlimitedCaveDensity/Repair_"+Guid.NewGuid().ToString("N");
 try{
  for(int i=0;i<result.Length;i++){
   var mesh=world.meshes[i];if(!mesh)continue;
   string path=AssetDatabase.GetAssetPath(mesh);
   CaveModuleAsset asset=null;
   foreach(var obj in AssetDatabase.LoadAllAssetsAtPath(path)){
    if(obj is CaveModuleAsset candidate&&candidate.mesh==mesh){asset=candidate;break;}
   }
   if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh,out string meshGuid,out long localId)||string.IsNullOrEmpty(meshGuid))
    throw new Exception($"Mesh is not a persistent asset: slot={i}; mesh={mesh.name}; path={path}");
   string key=meshGuid+"_"+localId.ToString(System.Globalization.CultureInfo.InvariantCulture);keys[i]=key;
   if(!payloads.ContainsKey(key)){
    EditorUtility.DisplayProgressBar("Repair cave density",$"Bake {mesh.name} ({i+1}/{result.Length})",(float)i/result.Length);
    int air;byte[] bytes;
    if(asset&&!string.IsNullOrWhiteSpace(asset.editorData)) {
     bytes=new CaveDensityBaker().Bake(asset.editorData,out air);
    } else {
     int mask=world.masks!=null&&i<world.masks.Length?world.masks[i]:-1;
     Debug.Log($"[CaveDensity] Mesh-only fallback: slot={i}; path={path}; mask={mask}; source={(asset?"empty editorData":"no matching CaveModuleAsset")}");
     try { bytes=CaveMeshDensityBaker.Bake(mesh,mask,out air); }
     catch(Exception e) { throw new Exception($"Mesh-only bake failed: slot={i}; path={path}; {e.Message}",e); }
    }
    if(bytes.Length!=51*51*51*2||air<=0||air>=51*51*51)throw new Exception($"Invalid bake: slot={i}; mesh={mesh.name}; air={air}");
    payloads.Add(key,bytes);
   }
   count++;
  }
  if(count==0)throw new Exception("No modules to bake");
  Directory.CreateDirectory(folder);
  var imported=new Dictionary<string,TextAsset>();
  foreach(var pair in payloads){
   string dest=folder+"/"+pair.Key+".bytes";
   File.WriteAllBytes(dest,pair.Value);
   AssetDatabase.ImportAsset(dest,ImportAssetOptions.ForceSynchronousImport);
   var baked=AssetDatabase.LoadAssetAtPath<TextAsset>(dest);
   if(!baked)throw new Exception("Cannot import "+dest);
   var read=baked.bytes;
   if(read.Length!=pair.Value.Length)throw new Exception("Wrong byte count: "+dest);
   for(int j=0;j<read.Length;j++)if(read[j]!=pair.Value[j])throw new Exception("Byte verification failed: "+dest);
   imported.Add(pair.Key,baked);
  }
  for(int i=0;i<keys.Length;i++)if(keys[i]!=null)result[i]=imported[keys[i]];
  Undo.RecordObject(world,"Repair cave density library");
  world.bakedDensity=result;EditorUtility.SetDirty(world);
  UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
  Debug.Log($"[CaveDensity] REPAIR PASS: {count} mesh slots, {payloads.Count} unique bakes. Old bake assets untouched. Save scene (Ctrl+S).");
 }catch(Exception e){Debug.LogError("[CaveDensity] REPAIR FAILED: "+e+". Previous scene assignments and bake assets were kept.");}
 finally{EditorUtility.ClearProgressBar();}
}
}}
