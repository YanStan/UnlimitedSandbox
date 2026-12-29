using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using Unlimited.Caves;
using Unlimited.HybridWorld;
using Unlimited.Items;

namespace Unlimited {
    // Only active on demand. Captures fixed world-space aim, so the same hole
    // is sampled even if camera/player moves. No mesh edits or repair requests.
    [DefaultExecutionOrder(31000)]
    public sealed class CaveAimProfiler : MonoBehaviour {
        const float MaxDistance=120f;
        const int TriangleBudget=650000, MeshBudget=40;
        static readonly float[] Times={0,1,3,7,15};
        static CaveAimProfiler instance;
        Camera cameraAtStart;
        Ray center;
        Vector3 right,up,focus;
        float started;
        int snapshot;
        string file,anchorReason;
        bool running;
        readonly Ray[] rays=new Ray[25];
        readonly HashSet<Vector3Int> sections=new(),modules=new();
        readonly List<float> rim=new();
        readonly Dictionary<Mesh,Geometry> geometry=new();
        int remainingTriangles,remainingMeshes,remainingTests;
        struct Geometry {public Vector3[] vertices;public int[] triangles;}
        struct Candidate {public MeshFilter filter;public float score;}
        struct CpuHit {
            public bool hit,front,frontHit,backHit;
            public float distance,frontDistance,backDistance;
            public int triangle;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset(){instance=null;}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install(){
            if(instance)return;
            var go=new GameObject("Unlimited Cave Aim Profiler F9");
            DontDestroyOnLoad(go);instance=go.AddComponent<CaveAimProfiler>();
        }
        void LateUpdate(){
            var kb=Keyboard.current;
            if(kb!=null&&kb.f9Key.wasPressedThisFrame&&!kb.leftCtrlKey.isPressed&&!kb.rightCtrlKey.isPressed){
                if(running)Finish("cancelled by F9");else Begin();
            }
            if(running&&snapshot<Times.Length&&Time.realtimeSinceStartup-started>=Times[snapshot]){
                Capture();
                if(snapshot>=Times.Length)Finish("completed");
            }
        }
        void OnDestroy(){if(running)Finish("scene/application ended");if(instance==this)instance=null;}
        static void Message(string msg){
            Debug.Log("[CaveAimF9] "+msg);
            InventoryRuntime.BuildMessage(msg);
        }
        void Begin(){
            cameraAtStart=HybridDensityPatchProbe.CaveDiagnosticCamera();
            if(!cameraAtStart){Message("Cave F9: no game camera");return;}
            center=cameraAtStart.ViewportPointToRay(new Vector3(.5f,.5f,0));
            right=cameraAtStart.transform.right;up=cameraAtStart.transform.up;
            // +/- 1.7 and 3.4 degrees, independent of screen resolution.
            for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++)
                rays[(y+2)*5+x+2]=new Ray(center.origin,(center.direction+right*(x*.03f)+up*(y*.03f)).normalized);
            try{
                string dir=Application.isEditor?Path.GetFullPath(Path.Combine(Application.dataPath,"..")):Application.persistentDataPath;
                Directory.CreateDirectory(dir);
                file=Path.Combine(dir,"Unlimited_CaveHole_F9_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".txt");
                SelectFocus();
                BuildKeys();
                var header=new StringBuilder();
                header.AppendLine("UNLIMITED CAVE HOLE PROFILER F9 / READ ONLY");
                header.AppendLine($"utc={DateTime.UtcNow:O} unity={Application.unityVersion} platform={Application.platform} device={SystemInfo.graphicsDeviceName} id={Application.identifier}");
                header.AppendLine($"fixedOrigin={center.origin.ToString("F4")} fixedDirection={center.direction.ToString("F6")} focus={focus.ToString("F4")} anchorReason={anchorReason}");
                header.AppendLine("Snapshots at 0,1,3,7,15 seconds. Camera aim stays fixed. Physics and CPU mesh queries are distinct; a CPU hit is not proof of a rendered pixel. Unreadable/budget-limited meshes are explicitly UNKNOWN. No hit alone is not proof of a hole.");
                File.WriteAllText(file,header.ToString(),Encoding.UTF8);
                started=Time.realtimeSinceStartup;snapshot=0;running=true;
                Message("Cave F9 recording: 15s. F9 stops. "+Path.GetFileName(file));
            }catch(Exception e){running=false;Message("Cave F9 error: "+e.Message);}
        }
        static bool WorldGeometry(Component c){
            if(!c)return false;
            return c is TerrainCollider || c.GetComponentInParent<UndergroundCaveWorld>(true)
                || c.GetComponentInParent<HybridDensityPatchProbe>(true)
                || c.GetComponentInParent<CaveReplacementClip>(true)
                || c.name.StartsWith("Density section",StringComparison.Ordinal)
                || c.name.StartsWith("Visual seam closure",StringComparison.Ordinal);
        }
        static RaycastHit[] Hits(Ray ray){
            var hits=Physics.RaycastAll(ray,MaxDistance,~0,QueryTriggerInteraction.Ignore);
            Array.Sort(hits,(a,b)=>a.distance.CompareTo(b.distance));return hits;
        }
        void SelectFocus(){
            rim.Clear();float central=float.PositiveInfinity;
            for(int i=0;i<rays.Length;i++)foreach(var hit in Hits(rays[i])){
                if(!WorldGeometry(hit.collider))continue;
                if(i==12)central=hit.distance;else rim.Add(hit.distance);
                break;
            }
            rim.Sort();
            if(rim.Count>0){
                // Near cluster (25th percentile) avoids choosing distant walls
                // through a hole. Center wins when it agrees with the rim.
                float near=rim[(rim.Count-1)/4];
                if(float.IsInfinity(central)||central>near+Mathf.Max(1.25f,near*.15f)){
                    focus=center.GetPoint(near);anchorReason="near-rim estimate; center absent/farther";return;
                }
            }
            if(!float.IsInfinity(central)){focus=center.GetPoint(central);anchorReason="center physics hit";return;}
            focus=center.GetPoint(16);anchorReason="no structural hits; approximate 16m; full 120m ray traversal included";
        }
        void BuildKeys(){
            sections.Clear();modules.Clear();
            // At least every metre of the fixed ray, including negative world
            // coordinates. This is not dependent on physics hitting a wall.
            for(float d=0;d<=MaxDistance;d+=.75f){
                var p=center.GetPoint(d);
                sections.Add(Vector3Int.FloorToInt(p/16f));modules.Add(Vector3Int.FloorToInt(p/50f));
            }
            var a=Vector3Int.FloorToInt(focus/16f);var b=Vector3Int.FloorToInt(focus/50f);
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++){
                var v=new Vector3Int(x,y,z);sections.Add(a+v);modules.Add(b+v);
            }
        }
        void Capture(){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            var b=new StringBuilder(32768);
            b.AppendLine($"\n===== SNAPSHOT {snapshot+1}/{Times.Length} elapsed={Time.realtimeSinceStartup-started:F3}s utc={DateTime.UtcNow:O} frame={Time.frameCount} frameMs={Time.unscaledDeltaTime*1000:F2} =====");
            b.AppendLine($"cameraNow={(cameraAtStart?cameraAtStart.transform.position.ToString("F3"):"destroyed")} fixedTarget={focus.ToString("F4")} startupLoading={WorldStartupGate.Loading} f8Recording={DigTiming.Recording} queriesHitBackfaces={Physics.queriesHitBackfaces} quality={QualitySettings.GetQualityLevel()}");
            var player=FindFirstObjectByType<global::PlayerController>();
            if(player)b.AppendLine("player="+player.transform.position.ToString("F4"));
            if(cameraAtStart)b.AppendLine($"cameraMask=0x{cameraAtStart.cullingMask:X8} near={cameraAtStart.nearClipPlane} far={cameraAtStart.farClipPlane} fov={cameraAtStart.fieldOfView}");
            try{AppendPhysics(b);}catch(Exception e){b.AppendLine("PHYSICS ERROR "+e);}
            // Full ray occupancy at first and final snapshot; keep the three
            // intermediate captures lightweight.
            if(snapshot==0||snapshot==Times.Length-1)
                try{HybridDensityPatchProbe.AppendCaveRayCoverage(b,center);}catch(Exception e){b.AppendLine("RAY DATA ERROR "+e);}
            try{HybridDensityPatchProbe.AppendCaveHoleState(b,sections,focus,center);}catch(Exception e){b.AppendLine("DENSITY ERROR "+e);}
            try{
                var worlds=FindObjectsByType<UndergroundCaveWorld>(FindObjectsInactive.Include,FindObjectsSortMode.None);
                b.AppendLine("caveWorlds="+worlds.Length);
                foreach(var world in worlds)world.AppendHoleState(b,modules,focus,center);
            }catch(Exception e){b.AppendLine("MODULE ERROR "+e);}
            try{AppendTerrain(b);}catch(Exception e){b.AppendLine("TERRAIN ERROR "+e);}
            try{AppendMeshes(b);}catch(Exception e){b.AppendLine("CPU MESH ERROR "+e);}
            geometry.Clear();
            b.AppendLine($"snapshotMainThreadCostMs={watch.Elapsed.TotalMilliseconds:F2}");
            try{File.AppendAllText(file,b.ToString(),Encoding.UTF8);}
            catch(Exception e){running=false;Message("Cave F9 write failed: "+e.Message);}
            snapshot++;
        }
        void Finish(string why){
            running=false;
            try{File.AppendAllText(file,"\nEND "+why+" "+DateTime.UtcNow.ToString("O")+"\n");}catch(Exception e){Message("Cave F9 final write error: "+e.Message);}
            Message("Cave F9 "+why+": "+file);
        }
        static string Hierarchy(Component c){
            if(!c)return "none";
            string path=c.name;
            for(var t=c.transform.parent;t;t=t.parent)path=t.name+"/"+path;
            return path;
        }
        void AppendPhysics(StringBuilder b){
            b.AppendLine("=== PHYSICS 5x5 RAYS / ALL LAYERS (triggers ignored) ===");
            for(int i=0;i<rays.Length;i++){
                var hits=Hits(rays[i]);int count=0;bool structural=Array.Exists(hits,h=>WorldGeometry(h.collider));
                b.AppendLine($"RAY ({i%5-2},{i/5-2}) dir={rays[i].direction.ToString("F5")} hits={hits.Length}");
                foreach(var h in hits){
                    bool world=WorldGeometry(h.collider);
                    if(count++>=12){b.AppendLine("  ... physics hit list capped at 12");break;}
                    b.AppendLine($"  d={h.distance:F4} p={h.point.ToString("F4")} n={h.normal.ToString("F3")} tri={h.triangleIndex} world={world} layer={h.collider.gameObject.layer} id={h.collider.GetEntityId()} collider={Hierarchy(h.collider)}");
                }
                if(!structural)b.AppendLine("  NO STRUCTURAL PHYSICS HIT");
            }
        }
        void AppendTerrain(StringBuilder b){
            b.AppendLine("=== MAPMAGIC / TERRAIN HOLE MASKS ===");
            var tiles=Terrain.activeTerrains;
            foreach(var t in tiles){
                if(!t||!t.terrainData)continue;
                var td=t.terrainData;var pos=t.GetPosition();var size=td.size;
                // Include tiles along the fixed ray AND the estimated rim.
                var bounds=new Bounds(pos+size*.5f,size);
                bool nearby=focus.x>=pos.x-16&&focus.x<=pos.x+size.x+16&&focus.z>=pos.z-16&&focus.z<=pos.z+size.z+16;
                bool crossed=false;
                for(float d=0;d<=MaxDistance;d+=4){
                    var p=center.GetPoint(d);
                    if(p.x>=pos.x&&p.x<=pos.x+size.x&&p.z>=pos.z&&p.z<=pos.z+size.z){crossed=true;break;}
                }
                if(!nearby&&!crossed&&!bounds.IntersectRay(center))continue;
                var tc=t.GetComponent<TerrainCollider>();
                b.AppendLine($"TERRAIN {Hierarchy(t)} origin={pos} size={size} holeRes={td.holesResolution} drawHeightmap={t.drawHeightmap} active={t.isActiveAndEnabled} collider={(tc&&tc.enabled)} dataMatches={(tc&&tc.terrainData==td)} shader={(t.materialTemplate&&t.materialTemplate.shader?t.materialTemplate.shader.name:"none")}");
                float u=(focus.x-pos.x)/size.x,v=(focus.z-pos.z)/size.z;
                if(u<0||u>1||v<0||v>1||td.holesResolution<=0)continue;
                int res=td.holesResolution,hx=Mathf.Clamp(Mathf.FloorToInt(u*res),0,res-1),hz=Mathf.Clamp(Mathf.FloorToInt(v*res),0,res-1);
                b.AppendLine($"  aimMaskCell=({hx},{hz}) surfaceY={pos.y+td.GetInterpolatedHeight(u,v):F3} deltaAimY={focus.y-pos.y-td.GetInterpolatedHeight(u,v):F3} (H=hole S=solid, +/-4 pixels)");
                for(int z=Mathf.Max(0,hz-4);z<=Mathf.Min(res-1,hz+4);z++){
                    b.Append("  z=").Append(z).Append(' ');
                    for(int x=Mathf.Max(0,hx-4);x<=Mathf.Min(res-1,hx+4);x++)b.Append(td.IsHole(x,z)?'H':'S');
                    b.AppendLine();
                }
            }
        }
        static Bounds WorldBounds(Mesh m,Transform t){
            var q=m.bounds;var e=q.extents;var a=t.localToWorldMatrix;
            Vector3 x=a.MultiplyVector(new Vector3(e.x,0,0)),y=a.MultiplyVector(new Vector3(0,e.y,0)),z=a.MultiplyVector(new Vector3(0,0,e.z));
            Vector3 abs(Vector3 v)=>new Vector3(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z));
            return new Bounds(a.MultiplyPoint3x4(q.center),2*(abs(x)+abs(y)+abs(z)));
        }
        static long IndexCount(Mesh m){
            long count=0;for(int i=0;i<m.subMeshCount;i++)if(m.GetTopology(i)==MeshTopology.Triangles)count+=m.GetIndexCount(i);return count;
        }
        void AppendMeshes(StringBuilder b){
            b.AppendLine("=== ACTUAL CPU TRIANGLES / RENDERER VS COLLIDER VS ORIGINAL CAVE ===");
            geometry.Clear();remainingTriangles=TriangleBudget;remainingMeshes=MeshBudget;remainingTests=2000000;
            var centerHits=Hits(center);
            var all=FindObjectsByType<MeshFilter>(FindObjectsInactive.Include,FindObjectsSortMode.None);
            var candidates=new List<Candidate>();
            var planes=cameraAtStart?GeometryUtility.CalculateFrustumPlanes(cameraAtStart):null;
            foreach(var f in all){
                if(!f||!WorldGeometry(f))continue;
                var clip=f.GetComponent<CaveReplacementClip>();
                var mc=f.GetComponent<MeshCollider>();
                Mesh m=f.sharedMesh?f.sharedMesh:clip&&clip.Source?clip.Source:mc?mc.sharedMesh:null;
                if(!m)continue;
                var bounds=WorldBounds(m,f.transform);
                // Clipped render mesh may no longer cover the source bounds.
                if(clip&&clip.Source)bounds.Encapsulate(WorldBounds(clip.Source,f.transform));
                float score=bounds.SqrDistance(focus);
                bool hit=false;
                foreach(int i in new[]{12,7,11,13,17})if(bounds.IntersectRay(rays[i],out float dst)&&dst<=MaxDistance){hit=true;break;}
                if(hit||score<=16*16)candidates.Add(new Candidate{filter=f,score=score});
            }
            candidates.Sort((a,c)=>a.score.CompareTo(c.score));
            b.AppendLine($"structural mesh filters near target/rays={candidates.Count}; cap={MeshBudget} unique meshes, triangle budget={TriangleBudget} unique triangle reads per snapshot");
            int shown=0;
            foreach(var candidate in candidates){
                if(shown++>=40){b.AppendLine("  CANDIDATE LIST TRUNCATED");break;}
                var f=candidate.filter;
                var m=f.sharedMesh;var r=f.GetComponent<Renderer>();var mc=f.GetComponent<MeshCollider>();var clip=f.GetComponent<CaveReplacementClip>();
                var bounds=m?WorldBounds(m,f.transform):new Bounds(f.transform.position,Vector3.zero);
                bool cameraLayer=cameraAtStart&&(cameraAtStart.cullingMask&(1<<f.gameObject.layer))!=0;
                b.AppendLine($"MESH {Hierarchy(f)} id={f.GetEntityId()} active={f.gameObject.activeInHierarchy} layer={f.gameObject.layer} cameraLayer={cameraLayer} renderer={(bool)r} rendererEnabled={(r&&r.enabled)} forceOff={(r&&r.forceRenderingOff)} isVisibleAnyCamera={(r&&r.isVisible)} inCurrentFrustum={(planes!=null&&GeometryUtility.TestPlanesAABB(planes,bounds))} worldBounds={bounds} collider={(bool)mc} colliderEnabled={(mc&&mc.enabled)} colliderMatches={(mc&&m&&mc.sharedMesh==m)}");
                if(r)foreach(var mat in r.sharedMaterials){
                    if(!mat){b.AppendLine("  material=NULL");continue;}
                    b.AppendLine($"  material={mat.name} shader={(mat.shader?mat.shader.name:"none")} supported={(mat.shader&&mat.shader.isSupported)} queue={mat.renderQueue} cull={(mat.HasProperty("_Cull")?mat.GetFloat("_Cull").ToString():"shader default")}");
                }
                var actual=DescribeTriangles(b,"RENDER",m,f.transform);
                var collisionGeometry=mc&&mc.sharedMesh!=m?DescribeTriangles(b,"COLLIDER",mc.sharedMesh,f.transform):actual;
                if(mc){
                    bool physicsHit=false;float physicsDistance=0;
                    foreach(var h in centerHits)if(h.collider==mc){physicsHit=true;physicsDistance=h.distance;break;}
                    b.AppendLine($"  CENTER COMPARISON physicsHit={physicsHit} physicsDistance={(physicsHit?physicsDistance.ToString("F4"):"none")} colliderCpuHit={(collisionGeometry.HasValue?collisionGeometry.Value.hit.ToString():"UNKNOWN")}");
                    if(collisionGeometry.HasValue&&collisionGeometry.Value.hit&&mc.enabled&&mc.gameObject.activeInHierarchy){
                        var cpu=collisionGeometry.Value;
                        bool expected=Physics.queriesHitBackfaces?cpu.hit:cpu.frontHit;
                        float distance=Physics.queriesHitBackfaces?cpu.distance:cpu.frontDistance;
                        if(!expected)b.AppendLine("  INFO: only back-facing triangles on ray; physics ignores them.");
                        else if(!physicsHit)b.AppendLine("  CHECK: expected front CPU triangle but no physics hit (ray starts inside, or stale/missing cooking).");
                        else if(Mathf.Abs(physicsDistance-distance)>.05f)b.AppendLine("  CHECK: CPU/physics intersection distances differ >5cm; inspect cooking.");
                    }
                }
                if(clip&&clip.Source&&clip.Source!=m){
                    var original=DescribeTriangles(b,"ORIGINAL",clip.Source,f.transform);
                    if(original.HasValue&&original.Value.hit&&(!m||(actual.HasValue&&!actual.Value.hit)))
                        b.AppendLine("  SUSPECT: original had a center-ray triangle and current mesh does not. A legitimate density replacement may have removed it; inspect ownership and nearby density mesh hits.");
                }
                if(actual.HasValue&&actual.Value.hit&&(!r||!r.enabled||r.forceRenderingOff||!f.gameObject.activeInHierarchy||!cameraLayer))
                    b.AppendLine("  SUSPECT: CPU render triangle exists but renderer/hierarchy/camera mask prevents display.");
            }
            b.AppendLine($"meshBudgetRemaining={remainingMeshes} triangleBudgetRemaining={remainingTriangles} rayTestBudgetRemaining={remainingTests}");
        }
        CpuHit? DescribeTriangles(StringBuilder b,string label,Mesh m,Transform t){
            if(!m){b.AppendLine($"  {label}: no mesh");return null;}
            long count=IndexCount(m)/3;
            b.AppendLine($"  {label} mesh={m.name} id={m.GetEntityId()} vertices={m.vertexCount} triangles={count} readable={m.isReadable} bounds={m.bounds}");
            if(!m.isReadable){b.AppendLine("    UNKNOWN: mesh not readable");return null;}
            if(!geometry.TryGetValue(m,out var g)){
                if(remainingMeshes<=0||count>remainingTriangles||m.vertexCount>1000000){b.AppendLine("    UNKNOWN: capture budget exceeded");return null;}
                remainingMeshes--;remainingTriangles-=(int)count;
                var indices=new List<int>((int)count*3);
                for(int i=0;i<m.subMeshCount;i++)if(m.GetTopology(i)==MeshTopology.Triangles)indices.AddRange(m.GetTriangles(i));
                g=new Geometry{vertices=m.vertices,triangles=indices.ToArray()};geometry.Add(m,g);
            }
            if(count*5>remainingTests){b.AppendLine("    UNKNOWN: triangle-ray test budget exceeded");return null;}
            remainingTests-=(int)(count*5);
            CpuHit central=default;
            foreach(int i in new[]{12,7,11,13,17}){
                var h=Intersect(g,t,rays[i]);
                if(i==12)central=h;
                b.AppendLine(h.hit?$"    CPU({i%5-2},{i/5-2}) d={h.distance:F4} p={rays[i].GetPoint(h.distance).ToString("F4")} triangle={h.triangle} front={h.front} nearestFront={(h.frontHit?h.frontDistance.ToString("F4"):"none")} nearestBack={(h.backHit?h.backDistance.ToString("F4"):"none")}":"    CPU("+ (i%5-2)+","+(i/5-2)+") NO TRIANGLE");
            }
            return central;
        }
        static CpuHit Intersect(Geometry g,Transform t,Ray ray){
            // Local-space direction intentionally NOT normalized: ray parameter
            // remains world metres even for scaled/rotated cave modules.
            var inverse=t.worldToLocalMatrix;
            var o=inverse.MultiplyPoint3x4(ray.origin);var d=inverse.MultiplyVector(ray.direction);
            float best=MaxDistance,bestFront=MaxDistance,bestBack=MaxDistance;int tri=-1;bool front=false;
            bool mirrored=t.localToWorldMatrix.determinant<0;
            for(int i=0;i+2<g.triangles.Length;i+=3){
                int a=g.triangles[i],bb=g.triangles[i+1],c=g.triangles[i+2];
                if((uint)a>=(uint)g.vertices.Length||(uint)bb>=(uint)g.vertices.Length||(uint)c>=(uint)g.vertices.Length)continue;
                var p=g.vertices[a];var e1=g.vertices[bb]-p;var e2=g.vertices[c]-p;
                var cross=Vector3.Cross(d,e2);float det=Vector3.Dot(e1,cross);
                if(Mathf.Abs(det)<1e-9f)continue;
                float inv=1/det;var s=o-p;float u=Vector3.Dot(s,cross)*inv;
                if(u<0||u>1)continue;
                var q=Vector3.Cross(s,e1);float v=Vector3.Dot(d,q)*inv;
                if(v<0||u+v>1)continue;
                float distance=Vector3.Dot(e2,q)*inv;
                if(distance<0||distance>=MaxDistance)continue;
                bool isFront=(det>0)!=mirrored;
                if(isFront)bestFront=Mathf.Min(bestFront,distance);else bestBack=Mathf.Min(bestBack,distance);
                if(distance>=best)continue;
                best=distance;tri=i/3;front=isFront;
            }
            return new CpuHit{hit=tri>=0,distance=best,triangle=tri,front=front,
                frontHit=bestFront<MaxDistance,backHit=bestBack<MaxDistance,frontDistance=bestFront,backDistance=bestBack};
        }
    }
}
