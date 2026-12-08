using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Calculate the real world-space position of skinned foot vertices.
    // No BakeMesh, renderer bounds, or extra multiplication by visualScale.
    internal sealed class TreantSoleProbe
    {
        struct Influence
        {
            public int bone;
            public Vector3 local;
            public float weight;
        }
        sealed class Point
        {
            public Influence[] influences;
        }
        readonly Transform[] bones;
        readonly Matrix4x4[] matrices;
        readonly Point[] points;
        TreantSoleProbe(Transform[] bones, Point[] points)
        {
            this.bones=bones; this.points=points;
            matrices=new Matrix4x4[bones.Length];
        }
        void UpdateMatrices()
        {
            for(int i=0;i<bones.Length;i++) matrices[i]=bones[i].localToWorldMatrix;
        }
        float WorldY(Point p)
        {
            float y=0f;
            foreach(var inf in p.influences)
                y+=matrices[inf.bone].MultiplyPoint3x4(inf.local).y*inf.weight;
            return y;
        }
        public bool TryGetLowest(out float lowest)
        {
            lowest=float.PositiveInfinity;
            if(points.Length==0) return false;
            foreach(var bone in bones) if(!bone) return false;
            UpdateMatrices();
            foreach(var p in points) lowest=Mathf.Min(lowest,WorldY(p));
            return !float.IsInfinity(lowest) && !float.IsNaN(lowest);
        }
        public bool TryGetGroundShift(Transform player, Transform owner, out float shift)
        {
            shift=float.NegativeInfinity;
            foreach(var bone in bones) if(!bone) return false;
            UpdateMatrices();
            float min=float.PositiveInfinity;
            foreach(var p in points) min=Mathf.Min(min,WorldY(p));
            foreach(var p in points)
            {
                Vector3 world=Vector3.zero;
                foreach(var inf in p.influences)
                    world+=matrices[inf.bone].MultiplyPoint3x4(inf.local)*inf.weight;
                if(world.y>min+0.35f) continue;
                if(TestMonster.TryFloor(world, 4f, 5f, player, owner, out var hit))
                    shift=Mathf.Max(shift,hit.point.y-world.y);
            }
            return !float.IsInfinity(shift)&&!float.IsNaN(shift);
        }
        static void AddInfluence(List<Influence> items, int index, float weight, Vector3 v, Matrix4x4[] binds, Transform[] bones)
        {
            if(weight<=0) return;
            if(index<0||index>=binds.Length||index>=bones.Length||!bones[index])
                throw new InvalidDataException("Invalid Treant bone index");
            items.Add(new Influence{bone=index,local=binds[index].MultiplyPoint3x4(v),weight=weight});
        }
        static TreantSoleProbe FromImportedMesh(SkinnedMeshRenderer skin, float margin)
        {
            var mesh=skin.sharedMesh;
            if(!mesh || !mesh.isReadable) return null;
            var bones=skin.bones;
            var binds=mesh.bindposes;
            var verts=mesh.vertices;
            var weights=mesh.boneWeights;
            if(verts.Length==0||verts.Length!=weights.Length||binds.Length!=bones.Length) return null;
            foreach(var bone in bones) if(!bone) return null;
            var temporary=new List<Point>(verts.Length);
            var inf=new List<Influence>(4);
            for(int i=0;i<verts.Length;i++)
            {
                inf.Clear();var w=weights[i];Vector3 v=verts[i];
                AddInfluence(inf,w.boneIndex0,w.weight0,v,binds,bones);
                AddInfluence(inf,w.boneIndex1,w.weight1,v,binds,bones);
                AddInfluence(inf,w.boneIndex2,w.weight2,v,binds,bones);
                AddInfluence(inf,w.boneIndex3,w.weight3,v,binds,bones);
                if(inf.Count>0) temporary.Add(new Point{influences=inf.ToArray()});
            }
            var all=new TreantSoleProbe(bones,temporary.ToArray());
            if(!all.TryGetLowest(out float min)) return null;
            // Retain only sole/ankle points for repeated standing-pose checks.
            temporary.RemoveAll(p=>all.WorldY(p)>min+margin);
            return new TreantSoleProbe(bones,temporary.ToArray());
        }
        static TreantSoleProbe FromSource(Transform visual, TextAsset data)
        {
            if(!data) return null;
            var map=new Dictionary<string,Transform>(StringComparer.Ordinal);
            foreach(var skin in visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach(var bone in skin.bones) if(bone&&!map.ContainsKey(bone.name)) map.Add(bone.name,bone);
            foreach(var bone in visual.GetComponentsInChildren<Transform>(true))
                if(!map.ContainsKey(bone.name)) map.Add(bone.name,bone);
            using(var stream=new MemoryStream(data.bytes,false))
            using(var r=new BinaryReader(stream))
            {
                if(r.ReadUInt32()!=0x31505354u) throw new InvalidDataException("Invalid Treant sole data");
                int count=r.ReadInt32(); if(count<1||count>64) throw new InvalidDataException("Invalid sole bone count");
                var bones=new Transform[count];
                for(int i=0;i<count;i++)
                {
                    string name=r.ReadString();
                    if(!map.TryGetValue(name,out bones[i])||!bones[i])
                        throw new InvalidDataException("Missing sole bone "+name);
                }
                int n=r.ReadInt32(); if(n<1||n>10000) throw new InvalidDataException("Invalid sole vertex count");
                var points=new Point[n];
                for(int i=0;i<n;i++)
                {
                    int k=r.ReadByte(); if(k<1||k>4) throw new InvalidDataException("Invalid sole influence count");
                    var inf=new Influence[k];
                    for(int u=0;u<k;u++)
                    {
                        int bone=r.ReadByte(); if(bone>=count) throw new InvalidDataException("Invalid sole bone ID");
                        inf[u]=new Influence{bone=bone,local=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()),weight=r.ReadSingle()};
                    }
                    points[i]=new Point{influences=inf};
                }
                if(stream.Position!=stream.Length) throw new InvalidDataException("Unexpected sole data");
                return new TreantSoleProbe(bones,points);
            }
        }
        public static TreantSoleProbe Create(Transform visual, TextAsset source, float margin)
        {
            // Unity's own bind matrices take precedence if the imported mesh is readable.
            try
            {
                foreach(var skin in visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var probe=FromImportedMesh(skin,margin);
                    if(probe!=null) return probe;
                }
            }
            catch(Exception e) { Debug.LogWarning("[Treant] Native skin data unavailable: "+e.Message,visual); }
            // glTFast can discard CPU mesh data in player builds. Use the exact
            // original glTF skin's foot points, converted to Unity handedness.
            try {return FromSource(visual,source);}
            catch(Exception e) { Debug.LogWarning("[Treant] Source sole data unavailable: "+e.Message,visual); return null; }
        }
    }
}
