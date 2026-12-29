using System.Collections.Generic;
using UnityEngine;
using Unlimited.DensityTest;

namespace Unlimited.HybridWorld
{
    public sealed partial class HybridDensityPatchProbe
    {
        // Exact verification outcomes, not extra ownership or save data.
        // A missing scheduled band is NOT automatically a hole.
        enum MissingBandVerdict { Failed, NoIsoSurface, ClippedOut, Recovered, ExistingMeshReindexed }
        struct MissingBandCheck
        {
            public MissingBandVerdict verdict;
            public float checkedAt, retryAt;
        }
        readonly Dictionary<int,MissingBandCheck> missingBandChecks=new();
        GameObject missingBandCheckedRoot;
        DensitySurfaceField missingBandCheckedField;
        int missingBandCheckedMask;
        float nextMissingBandAudit;
        const float MissingBandRadius=32f, MissingBandInterval=.40f;

        bool MissingBandMemoCurrent()
        {
            return patch && missingBandCheckedRoot==patch && activeField!=null &&
                ReferenceEquals(missingBandCheckedField,activeField) &&
                missingBandCheckedMask==BoundaryMask(WorldCoordinates.DensityOrigin(activeKey));
        }
        void EnsureMissingBandMemo()
        {
            if(MissingBandMemoCurrent())return;
            missingBandChecks.Clear();
            missingBandCheckedRoot=patch;
            missingBandCheckedField=activeField;
            missingBandCheckedMask=BoundaryMask(WorldCoordinates.DensityOrigin(activeKey));
        }
        bool MissingBandVerifiedEmpty(int y)
        {
            return MissingBandMemoCurrent()&&missingBandChecks.TryGetValue(y,out var check)&&
                (check.verdict==MissingBandVerdict.NoIsoSurface||check.verdict==MissingBandVerdict.ClippedOut);
        }
        string DescribeMissingBandAudit(int y)
        {
            if(!meshBands.Contains(y))return "not scheduled";
            if(!MissingBandMemoCurrent()||!missingBandChecks.TryGetValue(y,out var check))
                return "not yet verified for this root/boundary";
            return $"{check.verdict} checkedAgo={Mathf.Max(0,Time.unscaledTime-check.checkedAt):F2}s"+
                (check.verdict==MissingBandVerdict.Failed?$" retryIn={Mathf.Max(0,check.retryAt-Time.unscaledTime):F2}s":"");
        }

        // Check the closest eligible absent band once per interval. Do not
        // iterate over unloaded saves, create new columns, alter saved density,
        // touch terrain masks or interrupt an entrance/restore transaction.
        bool AuditMissingDensityBand()
        {
            if(worker||shuttingDown||loadFailed||!startupIndexReady||Unlimited.WorldStartupGate.Loading||
                restoreWork70!=null||routeWork!=null||Time.unscaledTime<nextMissingBandAudit)return false;
            var cam=FindPlayerCamera();
            if(!cam)return false;
            var focus=WorldFocus(cam);
            HybridDensityPatchProbe selected=null;
            int selectedY=0;
            float best=MissingBandRadius*MissingBandRadius;
            foreach(var w in patches)
            {
                if(!w||w.owner!=this||!w.patch||!w.patch.activeInHierarchy||w.activeField==null||!w.ValidTileLease())continue;
                if(!columnOwners.TryGetValue(ColumnKey(w.activeKey),out var registered)||registered!=w)continue;
                var origin=WorldCoordinates.DensityOrigin(w.activeKey);
                float horizontal=RestoreColumnDistance79((int)origin.x,(int)origin.z,focus);
                if(horizontal>best)continue;
                w.EnsureMissingBandMemo();
                foreach(int y in w.meshBands)
                {
                    if(y<w.activeBaseY+16||y+16>w.activeTopY)continue;
                    float dy=Mathf.Max(0f,Mathf.Max(y-focus.y,focus.y-y-16f));
                    float distance=horizontal+dy*dy;
                    if(distance>=best)continue;
                    if(w.TryGetDensitySection(SectionKey(w.activeKey,y),out var c)&&c.sharedMesh&&c.sharedMesh.vertexCount>=3)continue;
                    if(w.missingBandChecks.TryGetValue(y,out var previous)){
                        if(previous.verdict==MissingBandVerdict.NoIsoSurface||previous.verdict==MissingBandVerdict.ClippedOut)continue;
                        // A repaired section disappearing again must become
                        // eligible, as must a transient failed repair.
                        if(Time.unscaledTime<previous.retryAt)continue;
                    }
                    selected=w;selectedY=y;best=distance;
                }
            }
            nextMissingBandAudit=Time.unscaledTime+MissingBandInterval;
            if(!selected)return false;
            var wSelected=selected;
            int worldY=selectedY;
            var key=SectionKey(wSelected.activeKey,worldY);
            var child=wSelected.patch.transform.Find("Density section "+(worldY-wSelected.activeBaseY));
            MissingBandVerdict verdict=MissingBandVerdict.Failed;
            using var timer=Unlimited.DigTiming.Measure("geometry.verifyUnpublishedBand");
            // A valid but unindexed mesh needs no rebuild or new collider.
            if(child&&child.gameObject.activeInHierarchy)
            {
                var f=child.GetComponent<MeshFilter>();
                var c=child.GetComponent<MeshCollider>();
                var r=child.GetComponent<MeshRenderer>();
                if(f&&f.sharedMesh&&f.sharedMesh.vertexCount>=3&&
                   c&&c.enabled&&c.sharedMesh==f.sharedMesh&&r&&r.enabled)
                {
                    wSelected.RefreshSectionIndex();
                    if(wSelected.TryGetDensitySection(key,out var indexed)&&indexed==c)
                        verdict=MissingBandVerdict.ExistingMeshReindexed;
                }
            }
            if(verdict!=MissingBandVerdict.ExistingMeshReindexed)
            {
                // Re-run exactly one 16m band from the existing density,
                // bypassing only its early uniform-section optimization.
                // An empty result is cached, not repaired repeatedly.
                wSelected.RepairSurfaceSection(worldY,child,true,out verdict);
                if((verdict==MissingBandVerdict.NoIsoSurface||verdict==MissingBandVerdict.ClippedOut)&&
                   !child&&wSelected.publishedGeometryBands.Contains(worldY))
                    wSelected.RefreshSectionIndex(); // discard stale ownership of a vanished object
            }
            if((verdict==MissingBandVerdict.Recovered||verdict==MissingBandVerdict.ExistingMeshReindexed)&&
               (!wSelected.TryGetDensitySection(key,out var live)||!live.sharedMesh||live.sharedMesh.vertexCount<3))
                verdict=MissingBandVerdict.Failed;
            wSelected.missingBandChecks[worldY]=new MissingBandCheck{
                verdict=verdict,checkedAt=Time.unscaledTime,
                retryAt=Time.unscaledTime+(verdict==MissingBandVerdict.Failed?3f:1f)};
            Unlimited.DigTiming.Count("geometry.missingBand."+verdict,1);
            if(verdict==MissingBandVerdict.Recovered||verdict==MissingBandVerdict.ExistingMeshReindexed)
                Debug.Log($"[CaveGeometry] Recovered previously missing density section ({key.X}, {key.Y}, {key.Z}) status={verdict}");
            return true;
        }
    }
}
