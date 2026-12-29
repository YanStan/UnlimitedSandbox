#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Mobs.Editor
{
    // Explicit editor command only. Endpoint QEM collapses retain original
    // vertex attributes, bone indices/weights and blendshape deltas exactly
    // at every surviving vertex. Boundary/material seams are locked.
    internal static class MobLodBake1198
    {
        const string Menu="Tools/Unlimited/Step119.8 - Bake mob LOD meshes";
        const string CheckMenu="Tools/Unlimited/Step119.8 - Check mob LOD catalog";
        const string Manifest="Assets/Resources/Unlimited/MobLodCatalog1198.asset";
        const string BaseFolder="Assets/UnlimitedGenerated/Step1198MobLod";

        [MenuItem(Menu,true)]
        static bool CanBake()=>!EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(CheckMenu,true)]
        static bool CanCheck()=>CanBake();

        [MenuItem(CheckMenu)]
        static void Check()
        {
            if(!CanCheck())return;
            var catalog=AssetDatabase.LoadAssetAtPath<MobLodCatalog1198>(Manifest);
            if(!catalog)
            {
                string missing="[MobLOD1198] Missing "+Manifest+". Run the Bake menu.";
                Debug.LogWarning(missing);
                EditorUtility.DisplayDialog("Mob LOD: catalog missing",missing,"OK");
                return;
            }
            int total=catalog.entries?.Length??0,valid=0,missingRefs=0,geometry=0,stale=0;
            var hashes=new Dictionary<string,string>();
            if(catalog.entries!=null)
                foreach(var e in catalog.entries)
                {
                    if(e==null || !e.source || !e.lod1 || !e.lod2 || !e.lod3){missingRefs++;continue;}
                    string path=AssetDatabase.GetAssetPath(e.source);
                    if(string.IsNullOrEmpty(path)){missingRefs++;continue;}
                    long triangles=0;
                    for(int i=0;i<e.source.subMeshCount;i++)triangles+=e.source.GetIndexCount(i)/3;
                    if(e.source.vertexCount!=e.sourceVertices || e.source.subMeshCount!=e.sourceSubmeshes || triangles!=e.sourceTriangles){geometry++;continue;}
                    if(!hashes.TryGetValue(path,out var hash))hashes[path]=hash=AssetDatabase.GetAssetDependencyHash(path).ToString();
                    if(e.dependencyHash!=hash){stale++;continue;}
                    valid++;
                }
            bool resourceMatches=Resources.Load<MobLodCatalog1198>("Unlimited/MobLodCatalog1198")==catalog;
            string message=$"Valid meshes: {valid}/{total}\nMissing references: {missingRefs}\nChanged geometry: {geometry}\nChanged dependencies: {stale}\nResources path: {(resourceMatches?"OK":"WRONG / NOT LOADED")}";
            if(valid>0 && resourceMatches)Debug.Log("[MobLOD1198] CHECK: "+message,catalog);
            else Debug.LogWarning("[MobLOD1198] CHECK: "+message,catalog);
            EditorUtility.DisplayDialog("Mob LOD: catalog check",message,"OK");
        }

        [MenuItem(Menu)]
        static void Bake()
        {
            if(!CanBake())return;
            var catalog=Resources.Load<MobCatalog>("Unlimited/MobCatalog");
            if(!catalog || catalog.entries==null){Debug.LogError("[MobLOD1198] MobCatalog missing; run the existing catalog sync first.");return;}
            var sources=new HashSet<Mesh>();
            foreach(var e in catalog.entries)
            {
                if(e==null || !e.model)continue;
                foreach(var r in e.model.GetComponentsInChildren<SkinnedMeshRenderer>(true))if(r.sharedMesh)sources.Add(r.sharedMesh);
                foreach(var r in e.model.GetComponentsInChildren<MeshFilter>(true))if(r.sharedMesh)sources.Add(r.sharedMesh);
            }
            if(sources.Count==0){Debug.LogError("[MobLOD1198] No source meshes.");return;}
            if(!EditorUtility.DisplayDialog("Bake mobile mob LOD","Generate new mesh assets from "+sources.Count+" unique imported meshes? Original models and existing LOD assets are not modified. This may take several minutes.","Bake","Cancel"))return;
            EnsureFolder("Assets/UnlimitedGenerated");
            string output=AssetDatabase.GenerateUniqueAssetPath(BaseFolder);
            string guid=AssetDatabase.CreateFolder("Assets/UnlimitedGenerated",System.IO.Path.GetFileName(output));
            if(string.IsNullOrEmpty(guid)){Debug.LogError("[MobLOD1198] Cannot create output folder.");return;}
            output=AssetDatabase.GUIDToAssetPath(guid);
            var entries=new List<MobLodCatalog1198.Entry>();
            var meshes=new List<Mesh>(sources);
            meshes.Sort((a,b)=>string.CompareOrdinal(AssetDatabase.GetAssetPath(a)+"/"+a.name,AssetDatabase.GetAssetPath(b)+"/"+b.name));
            long before=0,after1=0,after2=0,after3=0;
            int tooSmall=0,notAsset=0,notTriangles=0,unchanged=0,failed=0,readOff=0,readOffBaked=0;
            try
            {
                for(int index=0;index<meshes.Count;index++)
                {
                    var src=meshes[index];
                    string label=src.name+" ("+(index+1)+"/"+meshes.Count+")";
                    float Progress(float amount)=>(index+amount)/meshes.Count;
                    if(EditorUtility.DisplayCancelableProgressBar("Unlimited: mob LOD",label,Progress(0)))throw new OperationCanceledException();
                    // The Editor permits access to imported mesh data outside
                    // Play Mode even when Read/Write is disabled in the player.
                    // Do not change importer settings or increase player RAM.
                    bool playerReadOff=!src.isReadable;
                    if(playerReadOff)readOff++;
                    if(!AssetDatabase.Contains(src)){notAsset++;continue;}
                    if(src.vertexCount<120 || src.subMeshCount<1){tooSmall++;continue;}
                    try
                    {
                        bool trianglesOnly=true;
                        int original=0;
                        for(int sub=0;sub<src.subMeshCount;sub++)
                        {
                            if(src.GetTopology(sub)!=MeshTopology.Triangles){trianglesOnly=false;break;}
                            original+=checked((int)(src.GetIndexCount(sub)/3));
                        }
                        if(!trianglesOnly){notTriangles++;continue;}
                        if(original<160){tooSmall++;continue;}
                        var reducer=new Reducer(src);
                        var entry=new MobLodCatalog1198.Entry{source=src,sourceVertices=src.vertexCount,sourceSubmeshes=src.subMeshCount,sourceTriangles=original,
                            dependencyHash=AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(src)).ToString()};
                        Mesh previous=src;
                        int previousCount=original;
                        for(int level=1;level<=3;level++)
                        {
                            float ratio=level==1?.5f:level==2?.25f:.1f;
                            int goal=Mathf.Max(12,Mathf.CeilToInt(original*ratio));
                            reducer.Reduce(goal,()=>EditorUtility.DisplayCancelableProgressBar("Unlimited: mob LOD",label+" LOD"+level+" | "+reducer.Live+" triangles",Progress((level-1)/3f)));
                            Mesh generated=previous;
                            int count=previousCount;
                            // Stop rather than destroy topology to force a target.
                            // Tiny/no improvements simply share the preceding mesh.
                            if(reducer.Live<previousCount*.98f && reducer.Live>0)
                            {
                                generated=reducer.Build(src.name+"_LOD"+level);
                                count=reducer.Live;
                                string safe=System.Text.RegularExpressions.Regex.Replace(src.name,"[^a-zA-Z0-9_-]","_");
                                if(safe.Length>56)safe=safe.Substring(0,56);
                                string path=AssetDatabase.GenerateUniqueAssetPath(output+"/"+index+"_"+safe+"_LOD"+level+".asset");
                                AssetDatabase.CreateAsset(generated,path);
                            }
                            if(level==1){entry.lod1=generated;entry.triangles1=count;}
                            else if(level==2){entry.lod2=generated;entry.triangles2=count;}
                            else{entry.lod3=generated;entry.triangles3=count;}
                            previous=generated;previousCount=count;
                        }
                        if(entry.lod3==src){unchanged++;continue;}
                        entries.Add(entry);
                        if(playerReadOff)readOffBaked++;
                        before+=original;after1+=entry.triangles1;after2+=entry.triangles2;after3+=entry.triangles3;
                        Debug.Log($"[MobLOD1198] {src.name}: {original} → {entry.triangles1} → {entry.triangles2} → {entry.triangles3}",src);
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){failed++;Debug.LogWarning("[MobLOD1198] Original retained for "+src.name+" ("+AssetDatabase.GetAssetPath(src)+", Read/Write="+src.isReadable+"): "+ex.GetType().Name+": "+ex.Message,src);}
                }
                int unsupported=tooSmall+notAsset+notTriangles+unchanged+failed;
                string details=$"Skipped: {unsupported} (small={tooSmall}, non-asset={notAsset}, non-triangles={notTriangles}, no safe reduction={unchanged}, errors={failed}). Read/Write OFF: baked {readOffBaked}/{readOff}.";
                if(entries.Count==0)
                {
                    Debug.LogWarning("[MobLOD1198] No safe reductions. Existing catalog unchanged. "+details);
                    EditorUtility.DisplayDialog("Mob LOD: no meshes generated",details+"\nSee Console for individual errors.","OK");
                    return;
                }
                EnsureFolder("Assets/Resources/Unlimited");
                var manifest=AssetDatabase.LoadAssetAtPath<MobLodCatalog1198>(Manifest);
                if(!manifest)
                {
                    if(AssetDatabase.LoadMainAssetAtPath(Manifest))throw new InvalidOperationException("Manifest path occupied by a different asset");
                    manifest=ScriptableObject.CreateInstance<MobLodCatalog1198>();
                    AssetDatabase.CreateAsset(manifest,Manifest);
                }
                manifest.entries=entries.ToArray();EditorUtility.SetDirty(manifest);AssetDatabase.SaveAssets();
                bool resourceOk=Resources.Load<MobLodCatalog1198>("Unlimited/MobLodCatalog1198")==manifest;
                string summary=$"[MobLOD1198] DONE: {entries.Count}/{sources.Count} unique meshes; triangles={before} -> {after1} -> {after2} -> {after3}. {details} Resources path: {(resourceOk?"OK":"WRONG / NOT LOADED")}. Generated: {output}";
                if(resourceOk)Debug.Log(summary);
                else Debug.LogWarning(summary);
                EditorUtility.DisplayDialog("Unlimited mob LOD","Prepared "+entries.Count+" shared meshes.\nTriangles: "+before+" → "+after1+" → "+after2+" → "+after3+".\n"+details+"\nResources path: "+(resourceOk?"OK":"WRONG / NOT LOADED")+".\nOpen Console for details.","OK");
            }
            catch(OperationCanceledException){Debug.LogWarning("[MobLOD1198] Cancelled. Existing manifest unchanged; unreferenced new assets left in "+output);}
            catch(Exception ex){Debug.LogException(ex);}
            finally{EditorUtility.ClearProgressBar();AssetDatabase.SaveAssets();}
        }

        static void EnsureFolder(string path)
        {
            if(AssetDatabase.IsValidFolder(path))return;
            string parent=System.IO.Path.GetDirectoryName(path).Replace('\\','/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent,System.IO.Path.GetFileName(path));
        }

        struct Quadric
        {
            double xx,xy,xz,xw,yy,yz,yw,zz,zw,ww;
            public void Add(Vector3 n,double d,double w)
            {
                double x=n.x,y=n.y,z=n.z;
                xx+=w*x*x;xy+=w*x*y;xz+=w*x*z;xw+=w*x*d;yy+=w*y*y;yz+=w*y*z;yw+=w*y*d;zz+=w*z*z;zw+=w*z*d;ww+=w*d*d;
            }
            public static Quadric operator +(Quadric a,Quadric b)
            {
                a.xx+=b.xx;a.xy+=b.xy;a.xz+=b.xz;a.xw+=b.xw;a.yy+=b.yy;a.yz+=b.yz;a.yw+=b.yw;a.zz+=b.zz;a.zw+=b.zw;a.ww+=b.ww;return a;
            }
            public double Error(Vector3 p)
            {
                double x=p.x,y=p.y,z=p.z;
                return Math.Max(0,xx*x*x+2*xy*x*y+2*xz*x*z+2*xw*x+yy*y*y+2*yz*y*z+2*yw*y+zz*z*z+2*zw*z+ww);
            }
        }
        struct Face
        {
            public int a,b,c,sub;
            public bool alive;
            public Vector3 normal;
            public bool Contains(int v)=>a==v || b==v || c==v;
            public int Replace(int v,int old,int next)=>v==old?next:v;
        }
        struct Edge {public int count,sub;public bool mixed;}
        struct Candidate {public int keep,remove,kv,rv;public double cost;}
        sealed class Heap
        {
            readonly List<Candidate> data=new List<Candidate>();
            public int Count=>data.Count;
            public void Push(Candidate item)
            {
                int i=data.Count;data.Add(item);
                while(i>0){int p=(i-1)/2;if(data[p].cost<=item.cost)break;data[i]=data[p];i=p;}data[i]=item;
            }
            public Candidate Pop()
            {
                var first=data[0];int last=data.Count-1;var tail=data[last];data.RemoveAt(last);
                if(last==0)return first;
                int i=0;
                while(i*2+1<last){int l=i*2+1,r=l+1;if(r<last && data[r].cost<data[l].cost)l=r;if(data[l].cost>=tail.cost)break;data[i]=data[l];i=l;}
                data[i]=tail;return first;
            }
        }

        sealed class Reducer
        {
            readonly Mesh source;
            readonly Vector3[] positions,normalized,normals;
            readonly BoneWeight[] bones;
            readonly Vector2[] uv;
            readonly bool[] active,locked;
            readonly int[] version,subLive,subMinimum;
            readonly Quadric[] quadric;
            readonly List<int>[] incident;
            readonly List<Face> faces=new List<Face>();
            readonly Heap heap=new Heap();
            readonly HashSet<int> neighborsA=new HashSet<int>(),neighborsB=new HashSet<int>();
            readonly int[] deaths;
            public int Live{get;private set;}

            static long Key(int a,int b)=>((long)(uint)Math.Min(a,b)<<32)|(uint)Math.Max(a,b);
            static void EdgeAdd(Dictionary<long,Edge> edges,int a,int b,int sub)
            {
                long k=Key(a,b);
                if(!edges.TryGetValue(k,out var e))e.sub=sub;
                else if(e.sub!=sub)e.mixed=true;
                e.count++;edges[k]=e;
            }
            public Reducer(Mesh src)
            {
                source=src;positions=src.vertices;normals=src.normals;uv=src.uv;bones=src.bindposes.Length>0?src.boneWeights:Array.Empty<BoneWeight>();
                if(positions.Length!=src.vertexCount)throw new InvalidOperationException("Vertex data missing");
                int n=positions.Length;normalized=new Vector3[n];active=new bool[n];locked=new bool[n];version=new int[n];quadric=new Quadric[n];incident=new List<int>[n];
                float scale=Mathf.Max(src.bounds.size.magnitude,.000001f);Vector3 origin=src.bounds.center;
                for(int i=0;i<n;i++){normalized[i]=(positions[i]-origin)/scale;active[i]=true;incident[i]=new List<int>(6);}
                subLive=new int[src.subMeshCount];subMinimum=new int[src.subMeshCount];deaths=new int[src.subMeshCount];
                var edges=new Dictionary<long,Edge>();
                for(int sub=0;sub<src.subMeshCount;sub++)
                {
                    var ids=src.GetTriangles(sub,true);
                    for(int i=0;i+2<ids.Length;i+=3)
                    {
                        int a=ids[i],b=ids[i+1],c=ids[i+2];
                        if(a==b||b==c||c==a)continue;
                        Vector3 cross=Vector3.Cross(normalized[b]-normalized[a],normalized[c]-normalized[a]);float area=cross.magnitude;
                        if(area<=1e-15f)continue;
                        Vector3 normal=cross/area;double d=-Vector3.Dot(normal,normalized[a]);
                        quadric[a].Add(normal,d,area);quadric[b].Add(normal,d,area);quadric[c].Add(normal,d,area);
                        int f=faces.Count;faces.Add(new Face{a=a,b=b,c=c,sub=sub,alive=true,normal=normal});
                        incident[a].Add(f);incident[b].Add(f);incident[c].Add(f);subLive[sub]++;Live++;
                        EdgeAdd(edges,a,b,sub);EdgeAdd(edges,b,c,sub);EdgeAdd(edges,c,a,sub);
                    }
                    subMinimum[sub]=Mathf.Min(subLive[sub],Mathf.Max(1,Mathf.CeilToInt(subLive[sub]*.04f)));
                }
                // Lock split UV/hard-normal boundaries and material borders.
                foreach(var pair in edges)
                    if(pair.Value.count!=2 || pair.Value.mixed){locked[(int)(pair.Key>>32)]=true;locked[(int)(uint)pair.Key]=true;}
                foreach(var pair in edges)Queue((int)(pair.Key>>32),(int)(uint)pair.Key);
            }
            void Queue(int a,int b)
            {
                if(a==b || !active[a] || !active[b] || (locked[a]&&locked[b]))return;
                var q=quadric[a]+quadric[b];double ca=q.Error(normalized[a]),cb=q.Error(normalized[b]);
                int keep=locked[a]?a:locked[b]?b:ca<=cb?a:b;int remove=keep==a?b:a;
                if(locked[remove])return;
                float penalty=.015f;
                if(normals.Length==positions.Length)penalty+=.12f*(1f-Mathf.Clamp(Vector3.Dot(normals[a],normals[b]),-1f,1f));
                if(uv.Length==positions.Length)penalty+=.08f*Mathf.Min(4f,(uv[a]-uv[b]).sqrMagnitude);
                if(bones.Length==positions.Length)
                {
                    var x=bones[a];var y=bones[b];
                    penalty+=x.boneIndex0==y.boneIndex0?.1f*Mathf.Abs(x.weight0-y.weight0):.30f;
                }
                double cost=(keep==a?ca:cb)+(normalized[a]-normalized[b]).sqrMagnitude*penalty;
                if(double.IsNaN(cost)||double.IsInfinity(cost))return;
                heap.Push(new Candidate{keep=keep,remove=remove,kv=version[keep],rv=version[remove],cost=cost});
            }
            void Neighbors(int v,HashSet<int> set)
            {
                set.Clear();
                foreach(int id in incident[v])
                {
                    var f=faces[id];if(!f.alive || !f.Contains(v))continue;
                    if(f.a!=v)set.Add(f.a);if(f.b!=v)set.Add(f.b);if(f.c!=v)set.Add(f.c);
                }
            }
            bool CanCollapse(int keep,int remove)
            {
                Array.Clear(deaths,0,deaths.Length);
                Neighbors(keep,neighborsA);Neighbors(remove,neighborsB);
                if(!neighborsA.Contains(remove))return false;
                int common=0,edgeFaces=0;
                foreach(var n in neighborsB)if(neighborsA.Contains(n))common++;
                foreach(int id in incident[remove])
                {
                    var f=faces[id];if(!f.alive || !f.Contains(remove))continue;
                    if(f.Contains(keep)){edgeFaces++;deaths[f.sub]++;continue;}
                    int a=f.Replace(f.a,remove,keep),b=f.Replace(f.b,remove,keep),c=f.Replace(f.c,remove,keep);
                    Vector3 cross=Vector3.Cross(normalized[b]-normalized[a],normalized[c]-normalized[a]);float area=cross.magnitude;
                    if(area<=1e-15f || Vector3.Dot(cross/area,f.normal)<.20f)return false;
                }
                if(edgeFaces!=2 || common!=2)return false; // manifold link condition
                for(int sub=0;sub<deaths.Length;sub++)if(subLive[sub]-deaths[sub]<subMinimum[sub])return false;
                return true;
            }
            void Collapse(int keep,int remove)
            {
                foreach(int id in incident[remove])
                {
                    var f=faces[id];if(!f.alive || !f.Contains(remove))continue;
                    if(f.Contains(keep)){f.alive=false;subLive[f.sub]--;Live--;}
                    else
                    {
                        f.a=f.Replace(f.a,remove,keep);f.b=f.Replace(f.b,remove,keep);f.c=f.Replace(f.c,remove,keep);incident[keep].Add(id);
                    }
                    faces[id]=f;
                }
                active[remove]=false;version[remove]++;version[keep]++;quadric[keep]+=quadric[remove];
                incident[remove].Clear();
                var list=incident[keep];int write=0;
                for(int i=0;i<list.Count;i++){int id=list[i];if(faces[id].alive && faces[id].Contains(keep))list[write++]=id;}
                if(write<list.Count)list.RemoveRange(write,list.Count-write);
                Neighbors(keep,neighborsA);
                foreach(int v in neighborsA)Queue(keep,v);
            }
            public void Reduce(int target,Func<bool> cancelled)
            {
                int checkedCount=0;
                while(Live>target && heap.Count>0)
                {
                    if((checkedCount++ & 2047)==0 && cancelled())throw new OperationCanceledException();
                    var x=heap.Pop();if(!active[x.keep]||!active[x.remove]||version[x.keep]!=x.kv||version[x.remove]!=x.rv)continue;
                    if(CanCollapse(x.keep,x.remove))Collapse(x.keep,x.remove);
                }
            }

            static T[] Remap<T>(T[] data,List<int> selected)
            {
                var result=new T[selected.Count];for(int i=0;i<result.Length;i++)result[i]=data[selected[i]];return result;
            }
            public Mesh Build(string name)
            {
                var map=new int[positions.Length];for(int i=0;i<map.Length;i++)map[i]=-1;
                var selected=new List<int>();var parts=new List<int>[source.subMeshCount];
                for(int i=0;i<parts.Length;i++)parts[i]=new List<int>(subLive[i]*3);
                int Map(int old){if(map[old]<0){map[old]=selected.Count;selected.Add(old);}return map[old];}
                foreach(var f in faces)if(f.alive){parts[f.sub].Add(Map(f.a));parts[f.sub].Add(Map(f.b));parts[f.sub].Add(Map(f.c));}
                var mesh=new Mesh{name=name,indexFormat=selected.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                try
                {
                    mesh.vertices=Remap(positions,selected);
                    if(normals.Length==positions.Length)mesh.normals=Remap(normals,selected);
                    var tangents=source.tangents;if(tangents.Length==positions.Length)mesh.tangents=Remap(tangents,selected);
                    var colors=source.colors;if(colors.Length==positions.Length)mesh.colors=Remap(colors,selected);
                    var allUV=new List<Vector4>();
                    for(int ch=0;ch<8;ch++)
                    {
                        allUV.Clear();source.GetUVs(ch,allUV);if(allUV.Count!=positions.Length)continue;
                        var attr=(VertexAttribute)((int)VertexAttribute.TexCoord0+ch);
                        int dim=source.GetVertexAttributeDimension(attr);
                        if(dim==2){var list=new List<Vector2>(selected.Count);foreach(int old in selected){var u=allUV[old];list.Add(new Vector2(u.x,u.y));}mesh.SetUVs(ch,list);}
                        else if(dim==3){var list=new List<Vector3>(selected.Count);foreach(int old in selected){var u=allUV[old];list.Add(new Vector3(u.x,u.y,u.z));}mesh.SetUVs(ch,list);}
                        else{var list=new List<Vector4>(selected.Count);foreach(int old in selected)list.Add(allUV[old]);mesh.SetUVs(ch,list);}
                    }
                    // Copy ALL bone influences, not just the legacy top four.
                    var bindposes=source.bindposes;mesh.bindposes=bindposes;
                    if(bindposes.Length>0)
                    {
                        var counts=source.GetBonesPerVertex();var weights=source.GetAllBoneWeights();
                        if(counts.Length!=positions.Length || weights.Length==0)
                            throw new InvalidOperationException("Skin weights not available");
                        var offsets=new int[positions.Length+1];
                        for(int i=0;i<positions.Length;i++)offsets[i+1]=checked(offsets[i]+counts[i]);
                        if(offsets[positions.Length]!=weights.Length)throw new InvalidOperationException("Invalid skin weights");
                        int total=0;foreach(int old in selected)total=checked(total+counts[old]);
                        if(total==0)throw new InvalidOperationException("Empty reduced skin weights");
                        var dstCounts=new NativeArray<byte>(selected.Count,Allocator.TempJob);
                        NativeArray<BoneWeight1> dstWeights=default;
                        try
                        {
                            dstWeights=new NativeArray<BoneWeight1>(total,Allocator.TempJob);
                            int cursor=0;
                            for(int i=0;i<selected.Count;i++)
                            {
                                int old=selected[i];dstCounts[i]=counts[old];
                                for(int k=offsets[old];k<offsets[old+1];k++)dstWeights[cursor++]=weights[k];
                            }
                            mesh.SetBoneWeights(dstCounts,dstWeights);
                        }
                        finally
                        {
                            if(dstWeights.IsCreated)dstWeights.Dispose();
                            dstCounts.Dispose();
                        }
                    }
                    else if(bones.Length==positions.Length && bones.Length>0)
                        throw new InvalidOperationException("Weights without bindposes");
                    mesh.subMeshCount=parts.Length;
                    for(int sub=0;sub<parts.Length;sub++)mesh.SetTriangles(parts[sub],sub,false);
                    if(source.blendShapeCount>0)
                    {
                        var dv=new Vector3[positions.Length];var dn=new Vector3[positions.Length];var dt=new Vector3[positions.Length];
                        for(int shape=0;shape<source.blendShapeCount;shape++)
                            for(int frame=0;frame<source.GetBlendShapeFrameCount(shape);frame++)
                            {
                                source.GetBlendShapeFrameVertices(shape,frame,dv,dn,dt);
                                mesh.AddBlendShapeFrame(source.GetBlendShapeName(shape),source.GetBlendShapeFrameWeight(shape,frame),Remap(dv,selected),Remap(dn,selected),Remap(dt,selected));
                            }
                    }
                    mesh.bounds=source.bounds;
                    return mesh;
                }
                catch{UnityEngine.Object.DestroyImmediate(mesh);throw;}
            }
        }
    }
}
#endif
