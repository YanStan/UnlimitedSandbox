using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Unlimited.Caves {
    public sealed partial class UndergroundCaveWorld {
        // Inspect only existing streaming/cut records. In particular, never
        // call ResolveDensityCell (it can populate the procedural graph).
        internal void AppendHoleState(StringBuilder b,HashSet<Vector3Int> keys,Vector3 focus,Ray ray) {
            b.AppendLine($"=== CAVE WORLD {name} MODULE REGISTRY (50m) ===");
            b.AppendLine($"active={active.Count} wanted={wanted.Count} rejected={rejected.Count} retry={retry.Count} cachedPlacement={densityPlacement.Count} outside={densityOutside.Count} revision={GeometryRevision} status={StreamingStatus} spawnEntranceReady={spawnEntranceReady} clipDirty={clipTopologyDirty} pendingClips={pendingClips63.Count} dirtyModules={dirtyModules.Count} seamPending={seams.HasPending} maxLoadsPerFrame={maxLoadsPerFrame} loadRadius={loadRadius} unloadRadius={unloadRadius}");
            b.AppendLine($"sourceBakeRunning={sourceBakeRunning1193} bakingMesh={(sourceBaking1193?sourceBaking1193.name:"none")} bakedSources={readySourceColliders1193.Count} waitingCells={waitingSourceColliders1193.Count}");
            var ordered=new List<Vector3Int>(keys);
            ordered.Sort((a,c)=>(Vector3.Distance((Vector3)a*50+Vector3.one*25,focus)).CompareTo(Vector3.Distance((Vector3)c*50+Vector3.one*25,focus)));
            foreach(var key in ordered){
                bool registered=active.TryGetValue(key,out var go);
                bool known=densityPlacement.TryGetValue(key,out var v);
                bool requested=wanted.Contains(key);
                b.AppendLine($"MODULE {key} min={key*50} registered={registered} alive={(bool)go} requested={requested} queueIndex={wanted.IndexOf(key)} rejected={rejected.Contains(key)} cachedPlacement={known} cachedOutside={densityOutside.Contains(key)} retry={retry.TryGetValue(key,out float retryAt)} retryAt={retryAt:F3} waitingSourceBake={waitingSourceColliders1193.Contains(key)} dirty={dirtyModules.Contains(key)} pendingClip={pendingClips63.Contains(key)}");
                if(known)b.AppendLine($"  expectedMesh={(v.mesh?v.mesh.name:"none")} mask={v.mask} rotation={v.rotation.eulerAngles} sourceBaked={(v.mesh&&readySourceColliders1193.Contains(v.mesh))}");
                if(known&&!go&&!densityOutside.Contains(key))b.AppendLine("  CHECK: planned module not instantiated; see wanted/retry/rejected/bake flags and distance.");
                if(cutsByModule.TryGetValue(key,out var cuts))AppendBoxes(b,"requestedCut",cuts,focus);
                if(ownershipByModule.TryGetValue(key,out var boxes))AppendBoxes(b,"densityOwnership",boxes,focus);
                if(!go)continue;
                var f=go.GetComponent<MeshFilter>();var c=go.GetComponent<MeshCollider>();var r=go.GetComponent<MeshRenderer>();var clip=go.GetComponent<CaveReplacementClip>();
                b.AppendLine($"  activeInHierarchy={go.activeInHierarchy} pos={go.transform.position} mesh={(f&&f.sharedMesh?f.sharedMesh.name:"none")} collider={(c&&c.enabled&&c.sharedMesh)} renderer={(r&&r.enabled)} colliderMatches={(f&&c&&f.sharedMesh==c.sharedMesh)}");
                if(clip)clip.AppendHoleClipState(b,focus);
            }
            seams.AppendHolePorts(b,keys,focus);
            b.AppendLine("=== CACHED ORIGINAL MODULE DENSITY AT AIM (negative=AIR, positive=ROCK) ===");
            for(int off=-8;off<=8;off++){
                var p=focus+ray.direction*(off*.5f);
                var key=Vector3Int.FloorToInt(p/50f);
                if(!densityPlacement.TryGetValue(key,out var variant)||!variant.mesh||!densityCache.TryGetValue(variant.mesh,out var bytes)){
                    b.AppendLine($"  {p.ToString("F3")} module={key} cachedDensity=UNKNOWN");continue;
                }
                var local=Quaternion.Inverse(variant.rotation)*(p-((Vector3)key*50+Vector3.one*25))+Vector3.one*25;
                int x=Mathf.RoundToInt(local.x),y=Mathf.RoundToInt(local.y),z=Mathf.RoundToInt(local.z);
                if(x<0||x>50||y<0||y>50||z<0||z>50)continue;
                int i=2*(x+51*(y+51*z));
                if(i+1>=bytes.Length)continue;
                float value=unchecked((short)(bytes[i]|(bytes[i+1]<<8)))/256f;
                b.AppendLine($"  {p.ToString("F3")} module={key} local={local.ToString("F3")} bakedDensity={value:F4} {(value<0?"AIR":"ROCK")}");
            }
        }
        static void AppendBoxes(StringBuilder b,string label,List<Bounds> boxes,Vector3 focus){
            b.AppendLine($"  {label} count={boxes.Count}");
            int shown=0;
            foreach(var box in boxes)if(box.SqrDistance(focus)<=32*32){
                if(shown++>=30){b.AppendLine("    ... cut list truncated");break;}
                b.AppendLine($"    {label} min={box.min.ToString("F2")} max={box.max.ToString("F2")} containsAim={box.Contains(focus)}");
            }
        }
    }
}
