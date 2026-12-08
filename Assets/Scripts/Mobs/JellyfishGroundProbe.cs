using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Exact world-space skin contact for rigs with an authored source probe.
    // Evaluate the skinned surface from the original vertex weights, not bind-pose
    // mesh bounds. Bone matrices already contain every imported node and visual scale.
    internal sealed class JellyfishGroundProbe
    {
        struct Influence { public int bone; public float weight; public Vector3 weightedLocal; }
        readonly Transform[] bones;
        readonly Matrix4x4[] matrices;
        readonly int[] ends;
        readonly Influence[] influences;
        public JellyfishGroundProbe(Transform visual, string resource="Unlimited/JellyfishGround")
        {
            var data=Resources.Load<TextAsset>(resource);
            if(!data)throw new InvalidDataException("Missing "+resource+".bytes");
            var map=new Dictionary<string,Transform>(StringComparer.Ordinal);
            foreach(var renderer in visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach(var bone in renderer.bones)
                    if(bone && !map.ContainsKey(bone.name))map.Add(bone.name,bone);
            using(var reader=new BinaryReader(new MemoryStream(data.bytes,false)))
            {
                if(reader.ReadUInt32()!=0x3150474Au)throw new InvalidDataException("Invalid jellyfish ground probe");
                int count=reader.ReadInt32();
                if(count<1 || count>256)throw new InvalidDataException("Invalid bone count");
                bones=new Transform[count];matrices=new Matrix4x4[count];
                for(int i=0;i<count;i++)
                {
                    string name=reader.ReadString();
                    if(!map.TryGetValue(name,out bones[i]))
                    {
                        // Importers can replace spaces in joint names. Resolve
                        // only an unambiguous normalized name.
                        string normalized=NormalizeName(name);
                        Transform found=null;
                        foreach(var pair in map)
                        {
                            if(NormalizeName(pair.Key)!=normalized)continue;
                            if(found && found!=pair.Value)throw new InvalidDataException("Ambiguous ground probe bone: "+name);
                            found=pair.Value;
                        }
                        if(!found)throw new InvalidDataException("Missing ground probe bone: "+name);
                        bones[i]=found;
                    }
                }
                int vertices=reader.ReadInt32();
                if(vertices<1 || vertices>100000)throw new InvalidDataException("Invalid vertex count");
                ends=new int[vertices];var list=new List<Influence>(vertices*4);
                for(int i=0;i<vertices;i++)
                {
                    int n=reader.ReadByte();
                    if(n<1 || n>4)throw new InvalidDataException("Invalid skin weight count");
                    for(int k=0;k<n;k++)
                    {
                        int bone=reader.ReadByte();float weight=reader.ReadSingle();
                        var local=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                        if(bone>=count)throw new InvalidDataException("Invalid bone index");
                        list.Add(new Influence{bone=bone,weight=weight,weightedLocal=local*weight});
                    }
                    ends[i]=list.Count;
                }
                influences=list.ToArray();
            }
        }
        static string NormalizeName(string name)
        {
            var result=new System.Text.StringBuilder(name.Length);
            foreach(char c in name)if(char.IsLetterOrDigit(c))result.Append(char.ToLowerInvariant(c));
            return result.ToString();
        }
        public float LowestWorldY()
        {
            for(int i=0;i<bones.Length;i++)
            {
                if(!bones[i])return float.NaN;
                matrices[i]=bones[i].localToWorldMatrix;
            }
            float lowest=float.PositiveInfinity;int start=0;
            foreach(int end in ends)
            {
                float y=0;
                for(int j=start;j<end;j++)
                {
                    var inf=influences[j];var m=matrices[inf.bone];var p=inf.weightedLocal;
                    y+=m.m10*p.x+m.m11*p.y+m.m12*p.z+m.m13*inf.weight;
                }
                lowest=Mathf.Min(lowest,y);start=end;
            }
            return lowest;
        }

        // Sample only an actual, non-hole MapMagic Terrain surface. If the player
        // is underground, defer to the existing collision-floor path instead.
        internal static bool TrySurface(Vector3 point,Vector3 reference,out float height)
        {
            height=0;
            return TryTerrain(reference,out float playerTerrain) && reference.y>=playerTerrain-2f
                && TryTerrain(point,out height);
        }
        internal static bool TryTerrain(Vector3 point,out float height)
        {
            height=0;Terrain best=null;float u=0,v=0;
            foreach(var t in Terrain.activeTerrains)
            {
                if(!t || !t.terrainData || !t.drawHeightmap)continue;
                var td=t.terrainData;var p=t.GetPosition();var size=td.size;
                if(size.x<=0 || size.z<=0)continue;
                float x=(point.x-p.x)/size.x,z=(point.z-p.z)/size.z;
                if(x<0 || x>1 || z<0 || z>1)continue;
                int res=td.holesResolution;
                if(res>0 && td.IsHole(Mathf.Clamp(Mathf.FloorToInt(x*res),0,res-1),Mathf.Clamp(Mathf.FloorToInt(z*res),0,res-1)))continue;
                if(!best || td.heightmapResolution>best.terrainData.heightmapResolution){best=t;u=x;v=z;}
            }
            if(!best)return false;
            height=best.GetPosition().y+best.terrainData.GetInterpolatedHeight(u,v);
            return true;
        }
    }
}
