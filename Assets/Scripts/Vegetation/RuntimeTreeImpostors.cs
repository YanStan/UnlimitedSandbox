using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Vegetation
{
    // No atlas asset is distributed. One generated atlas per shared tree material per play session.
    public sealed class RuntimeTreeImpostors : MonoBehaviour
    {
        const int Tile = 256;
        sealed class Entry { public TreeDistanceLod source; public Texture2D atlas; }
        static readonly Dictionary<Material, Entry> entries = new Dictionary<Material, Entry>();
        static RuntimeTreeImpostors instance;
        readonly Queue<Entry> pending = new Queue<Entry>();
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { entries.Clear(); instance = null; }

        internal static bool TryGet(TreeDistanceLod lod, out Texture2D atlas)
        {
            atlas = null;
            if (!lod || !lod.impostor || !lod.impostor.sharedMaterial) return false;
            Material key = lod.impostor.sharedMaterial;
            if (!entries.TryGetValue(key, out var entry))
            {
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return false;
                if (!instance)
                {
                    var go = new GameObject("Unlimited Runtime Tree Atlas Cache");
                    DontDestroyOnLoad(go); instance = go.AddComponent<RuntimeTreeImpostors>();
                }
                entry = new Entry { source = lod }; entries.Add(key, entry); instance.pending.Enqueue(entry);
            }
            else if (!entry.source && !entry.atlas) entry.source = lod;
            atlas = entry.atlas;
            return atlas != null;
        }

        IEnumerator Start()
        {
            // Allow the forest and camera to initialize first; one view rendered per frame.
            yield return null;
            while (true)
            {
                if (pending.Count == 0) { yield return null; continue; }
                Entry e = pending.Dequeue();
                if (!e.source) continue;
                var job = Bake(e);
                // Catch failed render requests without breaking future species or player input.
                while (true)
                {
                    bool more = false; object current = null;
                    try { more = job.MoveNext(); if (more) current = job.Current; }
                    catch (Exception ex) { Debug.LogWarning("[TreeAtlas] Runtime bake failed, retaining mesh LOD: " + ex.Message); }
                    if (!more) break;
                    yield return current;
                }
                (job as IDisposable)?.Dispose();
                yield return null;
            }
        }

        IEnumerator Bake(Entry entry)
        {
            var source = entry.source;
            var stage = new GameObject("Tree atlas temporary stage");
            stage.hideFlags = HideFlags.HideAndDontSave;
            stage.transform.SetParent(transform,false);
            stage.transform.position = new Vector3(0,10000,0);
            var materials = new List<Material>();
            Texture2D atlas = null; RenderTexture rt = null;
            try
            {
                Bounds bounds = default; bool first = true;
                foreach (var part in source.parts ?? Array.Empty<TreeDistanceLod.Part>())
                {
                    if (part == null || !part.filter || part.meshes == null || part.meshes.Length == 0 || !part.meshes[0]) continue;
                    var old = part.filter.GetComponent<MeshRenderer>(); if (!old) continue;
                    var go = new GameObject("Tree atlas part"); go.layer = 31; go.transform.SetParent(stage.transform,false);
                    go.transform.localPosition = source.transform.InverseTransformPoint(part.filter.transform.position);
                    go.transform.localRotation = Quaternion.Inverse(source.transform.rotation)*part.filter.transform.rotation;
                    var s=part.filter.transform.lossyScale; var rs=source.transform.lossyScale;
                    go.transform.localScale=new Vector3(s.x/Mathf.Max(.00001f,rs.x),s.y/Mathf.Max(.00001f,rs.y),s.z/Mathf.Max(.00001f,rs.z));
                    go.AddComponent<MeshFilter>().sharedMesh=part.meshes[0];
                    var renderer=go.AddComponent<MeshRenderer>(); var mats=old.sharedMaterials;
                    for(int j=0;j<mats.Length;j++) if(mats[j]) {
                        var m=new Material(mats[j]); if(m.HasProperty("_Wind")) m.SetFloat("_Wind",0);
                        materials.Add(m); mats[j]=m;
                    }
                    renderer.sharedMaterials=mats; renderer.shadowCastingMode=ShadowCastingMode.Off;
                    if(first){bounds=renderer.bounds; first=false;}else bounds.Encapsulate(renderer.bounds);
                }
                if(first) throw new InvalidOperationException("Tree has no renderable LOD0 parts");
                var mf=source.impostor.GetComponent<MeshFilter>();
                float extent=mf&&mf.sharedMesh?mf.sharedMesh.bounds.extents.x:Mathf.Max(bounds.extents.y,new Vector2(bounds.extents.x,bounds.extents.z).magnitude)*1.08f;
                if(extent<=0) throw new InvalidOperationException("Invalid atlas extent");
                Vector3 center=stage.transform.position+source.transform.InverseTransformPoint(source.impostor.transform.position);
                var cg=new GameObject("Tree atlas camera"); cg.transform.SetParent(stage.transform,false);
                var cam=cg.AddComponent<Camera>(); cam.enabled=false; cam.orthographic=true; cam.orthographicSize=extent; cam.aspect=1;
                cam.clearFlags=CameraClearFlags.SolidColor; cam.backgroundColor=Color.clear; cam.cullingMask=1<<31;
                cam.allowHDR=false; cam.allowMSAA=false; cam.nearClipPlane=.01f; cam.farClipPlane=extent*8+10;
                rt=new RenderTexture(Tile,Tile,24,RenderTextureFormat.ARGB32); rt.Create(); cam.targetTexture=rt;
                atlas=new Texture2D(Tile*4,Tile*2,TextureFormat.RGBA32,true,false) {name="Runtime tree atlas",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
                for(int i=0;i<8;i++)
                {
                    var dir=Quaternion.Euler(0,i*45,0)*Vector3.forward;
                    cam.transform.position=center+dir*(extent*3+1); cam.transform.rotation=Quaternion.LookRotation(-dir,Vector3.up);
                    var previous=RenderTexture.active;
                    try
                    {
                        // Render a disabled camera outside the rendering callback (works with URP render requests).
                        var request=new RenderPipeline.StandardRequest { destination=rt };
                        if(RenderPipeline.SupportsRenderRequest(cam,request)) RenderPipeline.SubmitRenderRequest(cam,request);
                        else cam.Render();
                        RenderTexture.active=rt; atlas.ReadPixels(new Rect(0,0,Tile,Tile),(i%4)*Tile,(i/4)*Tile,false);
                    }
                    finally { RenderTexture.active=previous; }
                    yield return null;
                }
                // Do not publish a completely transparent or completely opaque failed render.
                var px=atlas.GetPixels32(); int clear=0,solid=0;
                foreach(var p in px) {if(p.a<20)clear++; if(p.a>180)solid++;}
                if(clear==0||solid==0) throw new InvalidOperationException("Atlas has no valid silhouette/alpha");
                atlas.Apply(true,true); entry.atlas=atlas; atlas=null;
                Debug.Log("[TreeAtlas] Runtime 8-view atlas ready: "+source.name);
            }
            finally
            {
                if(atlas) Destroy(atlas); if(rt){rt.Release();Destroy(rt);} foreach(var m in materials)if(m)Destroy(m);
                if(stage)Destroy(stage);
            }
        }
        void OnDestroy()
        {
            foreach(var e in entries.Values)if(e.atlas)Destroy(e.atlas);
            entries.Clear(); if(instance==this)instance=null;
        }
    }
}
