using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Measure the lowest skinned sole after each sampled animation frame.
    // The stable outer pivot is never targeted by the imported animation.
    // Only sole vertices are weighted every frame; the rest of the model
    // is not CPU-baked except for a limited fallback on unreadable rigs.
    internal sealed class CaveMobPoseGrounding : IDisposable
    {
        readonly Transform pivot;
        readonly SkinnedMeshRenderer skin;
        readonly MeshRenderer[] staticMeshes;
        readonly Transform[] bones;
        readonly Matrix4x4[] binds, matrices;
        readonly Vector3[] points;
        readonly BoneWeight[] weights;
        readonly int[] soleIndices, usedBones;
        readonly List<Vector3> bakedVertices=new List<Vector3>();
        Mesh baked;
        float nextBake, fallbackLocalSole;
        bool fallbackValid;

        internal CaveMobPoseGrounding(Transform visual)
        {
            pivot=visual;
            staticMeshes=pivot.GetComponentsInChildren<MeshRenderer>(true);
            foreach(var candidate in pivot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(candidate && candidate.enabled && candidate.sharedMesh && !HeldWeapon(candidate.transform) &&
                    (!skin || candidate.sharedMesh.vertexCount>skin.sharedMesh.vertexCount))skin=candidate;
            if(!skin || !skin.sharedMesh.isReadable)return;
            try
            {
                bones=skin.bones;binds=skin.sharedMesh.bindposes;
                points=skin.sharedMesh.vertices;weights=skin.sharedMesh.boneWeights;
                if(bones.Length==0 || bones.Length!=binds.Length || weights.Length!=points.Length)return;
                var footBones=new bool[bones.Length];
                for(int i=0;i<bones.Length;i++)
                {
                    // Existing troll uses Bip01_L_Foot / Bip01_R_Foot.
                    // Also accept conventional foot/ankle/toe joints.
                    for(var t=bones[i];t && t!=pivot;t=t.parent)
                    {
                        string n=t.name.ToLowerInvariant();
                        if(n.Contains("foot")||n.Contains("ankle")||n.Contains("toe"))
                        {footBones[i]=true;break;}
                    }
                }
                var ids=new List<int>();
                for(int i=0;i<weights.Length;i++)
                {
                    var w=weights[i];
                    float sum=(footBones[w.boneIndex0]?w.weight0:0f)+(footBones[w.boneIndex1]?w.weight1:0f)+
                        (footBones[w.boneIndex2]?w.weight2:0f)+(footBones[w.boneIndex3]?w.weight3:0f);
                    if(sum>=.40f)ids.Add(i);
                }
                // Unrecognized skeleton: identify a small lowest subset in the
                // actual posed mesh, rather than guessing local model axes.
                if(ids.Count==0)
                {
                    if(!baked)baked=new Mesh();
                    skin.BakeMesh(baked,false);baked.GetVertices(bakedVertices);
                    if(bakedVertices.Count!=points.Length)return;
                    float lo=float.PositiveInfinity;
                    foreach(var p in bakedVertices)lo=Mathf.Min(lo,skin.transform.TransformPoint(p).y);
                    for(int i=0;i<bakedVertices.Count;i++)
                        if(skin.transform.TransformPoint(bakedVertices[i]).y<=lo+.25f)ids.Add(i);
                }
                if(ids.Count==0)return;
                // Keep the real vertex set; only the foot-influencing bone
                // matrices need updating, and all vertices are allocation-free.
                var used=new HashSet<int>();
                foreach(int id in ids)
                {
                    var w=weights[id];
                    if(w.weight0>0)used.Add(w.boneIndex0);
                    if(w.weight1>0)used.Add(w.boneIndex1);
                    if(w.weight2>0)used.Add(w.boneIndex2);
                    if(w.weight3>0)used.Add(w.boneIndex3);
                }
                foreach(int b in used)if(b<0 || b>=bones.Length || !bones[b])return;
                matrices=new Matrix4x4[bones.Length];
                usedBones=new int[used.Count];used.CopyTo(usedBones);
                soleIndices=ids.ToArray();
            }
            catch(Exception)
            {
                soleIndices=null;
            }
        }

        static bool HeldWeapon(Transform t)
        {
            for(;t;t=t.parent)
                if(t.name.IndexOf("weapon",StringComparison.OrdinalIgnoreCase)>=0 ||
                   t.name.IndexOf("sword",StringComparison.OrdinalIgnoreCase)>=0)return true;
            return false;
        }

        float SoleY()
        {
            if(skin && soleIndices!=null && soleIndices.Length>0)
            {
                // World matrices include the external visual offset. Relative
                // evaluation avoids cumulative movement across animation loops.
                foreach(int b in usedBones)
                    matrices[b]=bones[b].localToWorldMatrix*binds[b];
                float y=float.PositiveInfinity;
                foreach(int i in soleIndices)
                {
                    var w=weights[i];Vector3 p=points[i];
                    float total=w.weight0+w.weight1+w.weight2+w.weight3;
                    if(total<=.00001f)continue;
                    float yy=0;
                    if(w.weight0>0)yy+=matrices[w.boneIndex0].MultiplyPoint3x4(p).y*w.weight0;
                    if(w.weight1>0)yy+=matrices[w.boneIndex1].MultiplyPoint3x4(p).y*w.weight1;
                    if(w.weight2>0)yy+=matrices[w.boneIndex2].MultiplyPoint3x4(p).y*w.weight2;
                    if(w.weight3>0)yy+=matrices[w.boneIndex3].MultiplyPoint3x4(p).y*w.weight3;
                    y=Mathf.Min(y,yy/total);
                }
                if(!float.IsInfinity(y) && !float.IsNaN(y))return y;
            }
            if(fallbackValid && Time.unscaledTime<nextBake)return pivot.position.y+fallbackLocalSole;
            nextBake=Time.unscaledTime+.12f;
            float lowest=float.PositiveInfinity;
            if(skin && skin.enabled)
            {
                try
                {
                    if(!baked)baked=new Mesh();
                    baked.Clear();skin.BakeMesh(baked,false);baked.GetVertices(bakedVertices);
                    foreach(var p in bakedVertices)lowest=Mathf.Min(lowest,skin.transform.TransformPoint(p).y);
                }
                catch(Exception){lowest=skin.bounds.min.y;}
            }
            else foreach(var r in staticMeshes)
                if(r && r.enabled && !HeldWeapon(r.transform))lowest=Mathf.Min(lowest,r.bounds.min.y);
            if(!float.IsInfinity(lowest) && !float.IsNaN(lowest))
            {fallbackLocalSole=lowest-pivot.position.y;fallbackValid=true;}
            return lowest;
        }

        internal void Align(float feetY)
        {
            if(!pivot)return;
            float sole=SoleY();
            float delta=feetY+.005f-sole;
            if(float.IsNaN(delta)||float.IsInfinity(delta))return;
            // Absolute contact correction, never move the controller or
            // replace the colliding ground level with an animation root.
            pivot.position+=Vector3.up*delta;
        }

        public void Dispose(){if(baked)UnityEngine.Object.Destroy(baked);}
    }
}
