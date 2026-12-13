using UnityEngine;
using Unity.Mathematics;
using Unlimited.Caves;
using Unlimited.HybridWorld;
using Unlimited.Items;

namespace Unlimited.Mobs
{
    // Actual visible, committed solid geometry, not the original terrain
    // height (which may now be an open entrance or a dug vertical shaft).
    internal static class CaveMobEnvironment
    {
        internal enum Exposure { Unknown, Sheltered, OpenSky }
        static readonly RaycastHit[] roofHits=new RaycastHit[48];

        internal static bool IsVisibleWorldSolid(Collider collider)
        {
            if(!collider || !collider.enabled || !collider.gameObject.activeInHierarchy || collider.isTrigger)return false;
            if(collider is TerrainCollider tc)
            {
                var tile=tc.GetComponent<Terrain>();
                return tile && tile.isActiveAndEnabled && tile.drawHeightmap && tile.terrainData==tc.terrainData;
            }
            // Placed solid blocks are valid shelters too.
            if(collider.GetComponentInParent<InventoryPlacedBlock>())return true;
            if(!(collider is MeshCollider mc) || !mc.sharedMesh)return false;
            if(!collider.GetComponentInParent<UndergroundCaveWorld>() &&
               !collider.GetComponentInParent<HybridDensityPatchProbe>() &&
               !collider.GetComponentInParent<SurfaceDensityRock>())return false;
            var filter=collider.GetComponent<MeshFilter>();
            var renderer=collider.GetComponent<MeshRenderer>();
            return filter && renderer && renderer.enabled && !renderer.forceRenderingOff && filter.sharedMesh==mc.sharedMesh && mc.sharedMesh.vertexCount>0;
        }

        internal static bool IsCaveFloor(Collider collider)
        {
            return collider is MeshCollider && IsVisibleWorldSolid(collider) &&
                (collider.GetComponentInParent<UndergroundCaveWorld>() ||
                 collider.GetComponentInParent<HybridDensityPatchProbe>());
        }

        static bool RoofAbove(Vector3 origin)
        {
            // Trees, mobs and their equipment cannot masquerade as rock
            // ceilings. Look past them for the real rendered world geometry.
            int count=Physics.RaycastNonAlloc(origin,Vector3.up,roofHits,512f,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            if(count==roofHits.Length)
            {
                foreach(var hit in Physics.RaycastAll(origin,Vector3.up,512f,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    if(IsVisibleWorldSolid(hit.collider))return true;
                return false;
            }
            for(int i=0;i<count;i++)if(IsVisibleWorldSolid(roofHits[i].collider))return true;
            return false;
        }

        internal static Exposure At(Vector3 feet,float height)
        {
            // Don't ignite a mob merely because a streamed/saved column is
            // temporarily absent. A cooked ceiling is authoritative.
            if(!HybridDensityPatchProbe.RuntimeAreaReady(feet,.45f,out _))return Exposure.Unknown;
            Vector3 head=feet+Vector3.up*Mathf.Max(.35f,height-.08f);
            if(RoofAbove(head))return Exposure.Sheltered;
            if(!TerrainHeightSource.TrySample(new double3(feet.x,0,feet.z),double3.zero,out _))
                return Exposure.Unknown;
            return Exposure.OpenSky;
        }
    }
}
