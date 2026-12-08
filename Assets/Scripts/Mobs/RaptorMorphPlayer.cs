using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
namespace Unlimited.Mobs {
 internal sealed class RaptorMorphPlayer {
  sealed class Track { public SkinnedMeshRenderer skin; public float[] times, values; public int width; }
  readonly Dictionary<string,List<Track>> clips=new Dictionary<string,List<Track>>(StringComparer.OrdinalIgnoreCase);
  readonly SkinnedMeshRenderer[] skins;
  public RaptorMorphPlayer(TextAsset asset, Transform model) {
   skins=model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
   using(var r=new BinaryReader(new MemoryStream(asset.bytes))) {
    if(r.ReadUInt32()!=0x314D5052) throw new InvalidDataException("Raptor morph header");
    int count=r.ReadInt32(); for(int i=0;i<count;i++) {
     string name=r.ReadString(); int tracks=r.ReadInt32(); var list=new List<Track>(); clips.Add(name,list);
     for(int k=0;k<tracks;k++) {
      string node=r.ReadString(); int n=r.ReadInt32(),w=r.ReadInt32(); var t=new Track{width=w,times=new float[n],values=new float[n*w]};
      foreach(var skin in skins) if(skin.name==node) {t.skin=skin;break;}
      if(!t.skin) { int slot=node=="Object_143"?0:node=="Object_144"?1:-1; foreach(var skin in skins) foreach(var m in skin.sharedMaterials) if(m && m.name=="VelociraptorSlot"+slot) t.skin=skin; }
      for(int q=0;q<n;q++)t.times[q]=r.ReadSingle(); for(int q=0;q<n*w;q++)t.values[q]=r.ReadSingle(); list.Add(t);
     }
    }
   }
  }
  public void Sample(string name,float time,bool loop) {
   if(name==null || !clips.TryGetValue(name,out var list))return;
   foreach(var t in list) {
    if(!t.skin || !t.skin.sharedMesh || t.times.Length==0)continue;
    float end=t.times[t.times.Length-1]; float x=loop && end>0?Mathf.Repeat(time,end):Mathf.Clamp(time,0,end);
    int hi=Array.BinarySearch(t.times,x); if(hi<0)hi=~hi; hi=Mathf.Clamp(hi,0,t.times.Length-1); int lo=Mathf.Max(0,hi-1);
    float u=hi==lo?0:Mathf.InverseLerp(t.times[lo],t.times[hi],x);
    for(int j=0;j<Mathf.Min(t.width,t.skin.sharedMesh.blendShapeCount);j++)t.skin.SetBlendShapeWeight(j,100*Mathf.Lerp(t.values[lo*t.width+j],t.values[hi*t.width+j],u));
   }
  }
 }
}
