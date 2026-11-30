using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Unlimited.HybridWorld;
namespace Unlimited.Caves {
public sealed class UndergroundCaveWorld : MonoBehaviour {
 public Transform player; public Material material; public Mesh[] meshes; public int[] masks; public int seed=12345; public float roofClearance=10, loadRadius=150, unloadRadius=200; public int maxLoadsPerFrame=4; public bool debugForce; public float debugDepth=100;
 static readonly Vector3Int[] D={Vector3Int.right,Vector3Int.left,Vector3Int.up,Vector3Int.down,new Vector3Int(0,0,1),new Vector3Int(0,0,-1)};
 struct Variant {public Mesh mesh; public Quaternion rotation; public int mask;}
 readonly List<Variant>[] variants=new List<Variant>[64]; readonly Dictionary<Vector3Int,GameObject> active=new Dictionary<Vector3Int,GameObject>(); readonly List<Vector3Int> wanted=new List<Vector3Int>(); readonly List<Vector3Int> remove=new List<Vector3Int>(); float next, report; Material owned; readonly HashSet<Vector3Int> rejected=new HashSet<Vector3Int>(); readonly List<Vector3Int> forget=new List<Vector3Int>(); readonly Dictionary<Vector3Int,float> retry=new Dictionary<Vector3Int,float>(); bool lastDebug; float lastDepth;
 public int ActiveModules => active.Count;
 public int PendingModules => wanted.Count;
 public int ActiveColliders { get { int count=0; foreach(var go in active.Values) { if(!go || !go.activeInHierarchy) continue; var col=go.GetComponent<MeshCollider>(); if(col && col.enabled && col.sharedMesh) count++; } return count; } }
 public string StreamingStatus { get; private set; } = "Waiting for Play Mode";
 static int Face(Vector3 v){int best=0;for(int i=1;i<6;i++)if(Vector3.Dot(v,D[i])>Vector3.Dot(v,D[best]))best=i;return best;}
 void Awake(){LoadBakedDensity();for(int i=0;i<64;i++)variants[i]=new List<Variant>();if(meshes==null||masks==null)return;for(int i=0;i<Mathf.Min(meshes.Length,masks.Length);i++){if(!meshes[i])continue;foreach(var f in D)foreach(var u in D){if(Vector3.Dot(f,u)!=0)continue;var q=Quaternion.LookRotation(f,u);int m=0;for(int k=0;k<6;k++)if((masks[i]&(1<<k))!=0)m|=1<<Face(q*D[k]);variants[m].Add(new Variant{mesh=meshes[i],rotation=q,mask=m});}}if(!material){var s=Shader.Find("Unlimited/Cave Preview Double Sided");if(s)material=owned=new Material(s);}}
 uint Hash(Vector3Int c,int salt){unchecked{uint h=(uint)seed;h=(h^(uint)c.x)*16777619u;h=(h^(uint)c.y)*16777619u;h=(h^(uint)c.z)*16777619u;h=(h^(uint)salt)*16777619u;h^=h>>16;h*=0x7feb352du;h^=h>>15;return h;}}
 public float digPrewarmSeconds=8f;
 public float digPrewarmRadius=75f;
 float prewarmUntil=-1f;
 Vector3 prewarmPosition;
 public bool debugDensityProbe;
 public bool experimentalImportCaveDensity;
 public TextAsset[] bakedDensity;
 readonly Dictionary<Mesh,byte[]> densityCache=new Dictionary<Mesh,byte[]>();
 void LoadBakedDensity(){densityCache.Clear();if(meshes==null||bakedDensity==null)return;for(int i=0;i<Mathf.Min(meshes.Length,bakedDensity.Length);i++){if(!meshes[i]||!bakedDensity[i])continue;var b=bakedDensity[i].bytes;if(b.Length==51*51*51*2)densityCache[meshes[i]]=b;}}
 public bool TryBakedDensity(Mesh mesh,Vector3 p,out float density){density=0;if(!mesh||!densityCache.TryGetValue(mesh,out var b))return false;int x=Mathf.RoundToInt(p.x),y=Mathf.RoundToInt(p.y),z=Mathf.RoundToInt(p.z);if(x<0||x>50||y<0||y>50||z<0||z>50)return false;int i=2*(x+51*(y+51*z));density=unchecked((short)(b[i]|(b[i+1]<<8)))/256f;return true;}

 // Closed cells share their boundary samples. Snap only near a grid plane.
 public static void CandidateAxis(float p,out int lo,out int hi){
 float q=p/50f; int nearest=Mathf.RoundToInt(q);
 if(Mathf.Abs(p-nearest*50f)<=0.001f){lo=nearest-1;hi=nearest;}
 else lo=hi=Mathf.FloorToInt(q);
 }
 public enum DensityStatus { Known, Outside, Unloaded, Unbaked }
 public DensityStatus SampleWorldDensity(Vector3 p,out float density){
 density=float.PositiveInfinity; bool found=false,missing=false,unbaked=false;
 CandidateAxis(p.x,out int x0,out int x1); CandidateAxis(p.y,out int y0,out int y1); CandidateAxis(p.z,out int z0,out int z1);
 for(int z=z0;z<=z1;z++)for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
 var c=new Vector3Int(x,y,z);
 var state=ResolveDensityCell(c,out Variant v);
 if(state==DensityStatus.Unloaded){missing=true;continue;}
 if(state==DensityStatus.Outside)continue;
 Vector3 local=Quaternion.Inverse(v.rotation)*(p-((Vector3)c*50+Vector3.one*25))+Vector3.one*25;
 if(!TryBakedDensity(v.mesh,local,out float d)){unbaked=true;continue;}
 found=true; density=Mathf.Min(density,d);
 }
 if(found&&density<0)return DensityStatus.Known;
 if(unbaked)return DensityStatus.Unbaked;
 if(missing)return DensityStatus.Unloaded;
 return found?DensityStatus.Known:DensityStatus.Outside;
 }
 // Logical placement survives renderer eviction. Unknown terrain is never cached.
 readonly Dictionary<Vector3Int,Variant> densityPlacement=new Dictionary<Vector3Int,Variant>();
 readonly HashSet<Vector3Int> densityOutside=new HashSet<Vector3Int>();
 int densitySeed; float densityRoof; bool densityConfigReady;
 void CheckDensityConfig(){if(!densityConfigReady||densitySeed!=seed||densityRoof!=roofClearance){densityPlacement.Clear();densityOutside.Clear();densitySeed=seed;densityRoof=roofClearance;densityConfigReady=true;}}
 public int CachedDensityCells=>densityPlacement.Count;
 DensityStatus ResolveDensityCell(Vector3Int c,out Variant v){
 CheckDensityConfig();
 if(densityPlacement.TryGetValue(c,out v))return DensityStatus.Known;
 if(densityOutside.Contains(c))return DensityStatus.Outside;
 if(variants[0]==null)return DensityStatus.Unloaded;
 bool previous=terrainMissing; terrainMissing=false; int m=Mask(c); bool missing=terrainMissing; terrainMissing=previous;
 if(missing)return DensityStatus.Unloaded;
 if(m==0||variants[m].Count==0){if(densityOutside.Count>=32768)densityOutside.Clear();densityOutside.Add(c);return DensityStatus.Outside;}
 v=variants[m][(int)(Hash(c,9)%(uint)variants[m].Count)];
 if(densityPlacement.Count>=32768)densityPlacement.Clear();densityPlacement[c]=v;return DensityStatus.Known;
 }
 [ContextMenu("Audit cave column conversion")]
 void AuditCaveColumns(){
 if(!Application.isPlaying){Debug.LogWarning("[CaveDensity] Enter Play Mode first");return;}
 int modules=0,air=0,rock=0,failed=0,skipped=0,columns=0;
 var visited=new HashSet<Mesh>();
 foreach(var go in active.Values){
 if(!go)continue;var f=go.GetComponent<MeshFilter>();if(!f||!f.sharedMesh||!visited.Add(f.sharedMesh))continue;
 if(!densityCache.ContainsKey(f.sharedMesh)){skipped++;continue;}modules++;
 for(int z=0;z<=50;z+=2)for(int x=0;x<=50;x+=2){
 var values=new float[51];bool valid=true;
 for(int y=0;y<=50;y++){var p=go.transform.TransformPoint(new Vector3(x,y,z));var state=SampleWorldDensity(p,out float d);if(state!=DensityStatus.Known){valid=false;break;}values[y]=d;}
 if(!valid){skipped++;continue;}
 var col=CaveDensityColumnAudit.Convert(values,x,z);columns++;
 for(int y=1;y<50;y++){if(Mathf.Abs(values[y])<0.00001f)continue;bool expected=values[y]>=0;if(expected)rock++;else air++;if(CaveDensityColumnAudit.SolidAt(col,y)!=expected)failed++;}
 }
 }
 Debug.Log($"[CaveDensity] column audit modules={modules}; columns={columns}; air={air}; rock={rock}; failed={failed}; skipped={skipped}");
 }
 [ContextMenu("Audit density without active meshes")]
 void AuditIndependentDensity(){
 if(!Application.isPlaying){Debug.LogWarning("[CaveDensity] Enter Play Mode first");return;}
 int tested=0,failed=0; foreach(var pair in active){var c=pair.Key;var go=pair.Value;if(!go)continue;var f=go.GetComponent<MeshFilter>();if(!f)continue;
 for(int z=5;z<50;z+=10)for(int y=5;y<50;y+=10)for(int x=5;x<50;x+=10){var local=new Vector3(x,y,z);if(!TryBakedDensity((go.TryGetComponent<CaveReplacementClip>(out var clip)?clip.Source:f.sharedMesh),local,out float expected))continue;var p=go.transform.TransformPoint(local);var status=SampleWorldDensity(p,out float actual);tested++;if(status!=DensityStatus.Known||Mathf.Abs(expected-actual)>0.004f)failed++;}}
 Debug.Log($"[CaveDensity] independent audit tested={tested}; failed={failed}; cached={CachedDensityCells}; active={active.Count}");
 }
 public void NotifyDig(Vector3 position) { if(debugDensityProbe) ProbeDensity(position); prewarmPosition=position; prewarmUntil=Time.unscaledTime+Mathf.Max(0,digPrewarmSeconds); }
 void ProbeDensity(Vector3 position) {
 var origin=Vector3Int.FloorToInt(position/16f)*16;
 int air=0, rock=0, unknown=0, outside=0, unloaded=0, unreadable=0;
 int unbaked=0;
 for(int z=0;z<=16;z++) for(int y=0;y<=16;y++) for(int x=0;x<=16;x++) {
 var p=(Vector3)origin+new Vector3(x,y,z);
 var status=SampleWorldDensity(p,out float density);
 switch(status){case DensityStatus.Known: if(density<0)air++;else rock++;break;
 case DensityStatus.Outside:outside++;break;case DensityStatus.Unloaded:unloaded++;break;case DensityStatus.Unbaked:unbaked++;break;}

 }
 Debug.Log($"[CaveDensity] origin={origin}; air={air}; rock={rock}; unknown={unknown}; outside={outside}; unloaded={unloaded}; unreadable={unreadable}; unbaked={unbaked}; total={air+rock+unknown+outside+unloaded+unreadable+unbaked}");
 }
 bool terrainMissing;
 bool Safe(Vector3Int c){Vector3 p=(Vector3)c*50;for(int x=0;x<=2;x++)for(int z=0;z<=2;z++){if(!TerrainHeightSource.TrySample(new double3(p.x+x*25,0,p.z+z*25),double3.zero,out float h)){terrainMissing=true;return false;}if(h<p.y+50+roofClearance)return false;}return true;}
 bool Edge(Vector3Int c,int f){var n=c+D[f];var a=(f%2==0)?c:n;return Hash(a,f/2)%100<(f/2==1?12u:32u)&&Safe(n);}
 int Mask(Vector3Int c){if(!Safe(c))return 0;int m=0;for(int f=0;f<6;f++)if(Edge(c,f))m|=1<<f;return m;}
 void Update(){if(!player){var p=FindFirstObjectByType<global::PlayerController>();if(p)player=p.transform;}if(!player||!material){StreamingStatus=!player?"Waiting for player":"Missing material";return;}Vector3 pos=player.position;bool below=TerrainHeightSource.TrySample(new double3(pos.x,0,pos.z),double3.zero,out float h)&&pos.y<h-2; if(lastDebug!=debugForce||lastDepth!=debugDepth){Clear();lastDebug=debugForce;lastDepth=debugDepth;}if(debugForce)pos.y-=debugDepth;
 bool prewarm=!below&&!debugForce&&Time.unscaledTime<prewarmUntil; if(prewarm)pos=prewarmPosition; float radius=prewarm?Mathf.Min(loadRadius,Mathf.Max(0,digPrewarmRadius)):loadRadius; if(!below&&!debugForce&&!prewarm){Clear();StreamingStatus="Inactive (above ground or terrain unavailable)";return;}StreamingStatus=debugForce?"Debug Force":prewarm?"Dig prewarm":"Underground";if(Time.unscaledTime>=next){next=Time.unscaledTime+.1f;wanted.Clear();remove.Clear();forget.Clear();foreach(var pair in retry)if(pair.Value<=Time.unscaledTime||Vector3.Distance((Vector3)pair.Key*50+Vector3.one*25,pos)>unloadRadius)forget.Add(pair.Key);foreach(var c in forget)retry.Remove(c);forget.Clear();foreach(var c in rejected)if(Vector3.Distance((Vector3)c*50+Vector3.one*25,pos)>unloadRadius)forget.Add(c);foreach(var c in forget)rejected.Remove(c);foreach(var pair in active)if(Vector3.Distance((Vector3)pair.Key*50+Vector3.one*25,pos)>unloadRadius)remove.Add(pair.Key);foreach(var c in remove){Destroy(active[c]);active.Remove(c); clipTopologyDirty=true;}var center=Vector3Int.FloorToInt(pos/50);int r=Mathf.CeilToInt(radius/50)+1;for(int x=-r;x<=r;x++)for(int y=-r;y<=r;y++)for(int z=-r;z<=r;z++){var c=center+new Vector3Int(x,y,z);if(!active.ContainsKey(c)&&!rejected.Contains(c)&&!retry.ContainsKey(c)&&Vector3.Distance((Vector3)c*50+Vector3.one*25,pos)<=radius)wanted.Add(c);}wanted.Sort((a,b)=>((Vector3)a*50+Vector3.one*25-pos).sqrMagnitude.CompareTo(((Vector3)b*50+Vector3.one*25-pos).sqrMagnitude));}
 for(int i=0;i<Mathf.Max(1,maxLoadsPerFrame)&&wanted.Count>0;i++){var c=wanted[0];wanted.RemoveAt(0);var state=ResolveDensityCell(c,out Variant v);if(state==DensityStatus.Unloaded){retry[c]=Time.unscaledTime+5f;continue;}if(state==DensityStatus.Outside){rejected.Add(c);continue;}if(active.ContainsKey(c))continue;var go=new GameObject("Underground "+c);go.transform.SetParent(transform,false);go.transform.SetPositionAndRotation((Vector3)c*50+Vector3.one*25-v.rotation*(Vector3.one*25),v.rotation);go.AddComponent<MeshFilter>().sharedMesh=v.mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;go.AddComponent<MeshCollider>().sharedMesh=v.mesh;active.Add(c,go); clipTopologyDirty=true;go.AddComponent<CaveReplacementClip>().Initialize(v.mesh);}if(Time.unscaledTime>=report){report=Time.unscaledTime+5;Debug.Log($"[UndergroundCaves] active={active.Count}; pending={wanted.Count}; debug={debugForce}");}}
 float nextClip;
 readonly CavePortSeams seams = new CavePortSeams();
 public bool repairModuleSeams = true;
 readonly List<Bounds> replacementBounds=new List<Bounds>();
 readonly HashSet<Bounds> lastReplacementBounds=new HashSet<Bounds>();
 bool clipTopologyDirty=true;
 bool lastRepair;
 Material lastClipMaterial;
 void LateUpdate(){
 if(Time.unscaledTime<nextClip)return; nextClip=Time.unscaledTime+0.2f;
 using var timing = Unlimited.DigTiming.Measure("caveLate");
 replacementBounds.Clear();
 if(experimentalImportCaveDensity) foreach(var p in FindObjectsByType<HybridDensityPatchProbe>(FindObjectsSortMode.None)) p.CollectCaveReplacementBounds(replacementBounds);
 if(!clipTopologyDirty && lastRepair==repairModuleSeams && lastClipMaterial==material && lastReplacementBounds.SetEquals(replacementBounds)) return;
 foreach(var go in active.Values) if(go && go.TryGetComponent<CaveReplacementClip>(out var clip)) clip.Refresh(replacementBounds);
 if(repairModuleSeams) seams.Refresh(active, replacementBounds, material, transform); else seams.Clear();
 lastReplacementBounds.Clear(); lastReplacementBounds.UnionWith(replacementBounds);
 clipTopologyDirty=false; lastRepair=repairModuleSeams; lastClipMaterial=material;
 }
 void Clear(){clipTopologyDirty=true; lastReplacementBounds.Clear(); seams.Clear();foreach(var go in active.Values)if(go)Destroy(go);active.Clear();wanted.Clear();rejected.Clear();retry.Clear();next=0;}void OnDisable(){Clear();StreamingStatus="Disabled";}void OnDestroy(){if(owned)Destroy(owned);}
}
}
