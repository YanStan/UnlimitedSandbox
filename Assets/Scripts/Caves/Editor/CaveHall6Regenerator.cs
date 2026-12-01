using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Caves.Editor {
public sealed partial class CaveModuleEditor {
    const string Hall6Path = "Assets/UnlimitedGeneratedCaves/hall6.asset";
    const int Hall6NewMask = 55; // +X, -X, +Y, +Z, -Z; no -Y.
    const int Hall6SampleCount = 51*51*51;

    // Use the exact editable SDF recipe used by CaveModuleEditor and CaveDensityBaker.
    void Hall6Recipe(int mask) {
        mainHall=true; meshOnly=false; center=new Vector3(25,22,25);
        radii=new Vector3(15.5f,11.5f,15.5f); noise=.57f; detail=.09f;
        halls=new List<Volume>(); rocks=new List<Volume>(); tunnels=new List<Tunnel>();
        // A broad, open main chamber; no columns or obstructions in the middle.
        for(int f=0;f<6;f++) {
            if((mask&(1<<f))==0)continue;
            var d=directions[f]; var port=Port(f);
            List<Vector3> p; List<float> r;
            if(f==2) {
                p=new List<Vector3>{new Vector3(25,27,25),new Vector3(31,33,19),new Vector3(32,39,23),new Vector3(27,43,25)};
                r=new List<float>{5.2f,4.8f,3.9f,3.1f};
            } else if(f==3) {
                // Only used for a legacy topology if that mask actually had a lower port.
                p=new List<Vector3>{new Vector3(25,17,25),new Vector3(19,13,30),new Vector3(20,8,27),new Vector3(24,7,25)};
                r=new List<float>{5.2f,4.6f,3.8f,3.1f};
            } else {
                var side=Vector3.Cross(Vector3.up,d);
                float sign=(f==0||f==5)?1f:-1f;
                p=new List<Vector3>{center+d*8,center+d*13+side*(sign*7)+Vector3.up*2,
                    port-d*8+side*(sign*5)+Vector3.up*(f==1?2f:-2f),port-d*6+side*(sign*1.7f)};
                r=new List<float>{5.2f,4.8f,3.9f,3.05f};
            }
            tunnels.Add(new Tunnel{face=f,a=p[0],b=p[p.Count-1],points=p,widths=r,radius=r[0]});
        }
    }

    // Same marching-tetrahedra grid as the module editor, but use lattice edge IDs,
    // not rounded world positions, for shared vertices. This avoids cracks caused
    // by two cells rounding the same interpolated crossing differently.
    Mesh Hall6Mesh() {
        var seg=new List<Segment>();
        foreach(var t in tunnels) {
            Nodes(t,out var p,out var r);
            for(int k=0;k<p.Count-1;k++) {
                var prev=p[k];float radius=r[k];
                for(int i=1;i<=12;i++) {
                    float u=i/12f;var next=Curve(p,k,u);float nr=Mathf.Lerp(r[k],r[k+1],u);
                    seg.Add(new Segment{a=prev,b=next,ra=radius,rb=nr});prev=next;radius=nr;
                }
            }
            seg.Add(new Segment{a=p[p.Count-1],b=Port(t.face)+directions[t.face]*2,ra=PortRadius,rb=PortRadius});
        }
        const int n=64,m=65;const float step=50f/n;
        var field=new float[m*m*m];
        int Id(int x,int y,int z)=>x+m*(y+m*z);
        Vector3 Pos(int id)=>new Vector3(id%m,(id/m)%m,id/(m*m))*step;
        for(int z=0;z<m;z++) {
            if(EditorUtility.DisplayCancelableProgressBar("Regenerate hall6","Sampling authored cave field",.45f*z/m))throw new OperationCanceledException();
            for(int y=0;y<m;y++)for(int x=0;x<m;x++) {
                int id=Id(x,y,z);float v=Field(Pos(id),seg);
                if(float.IsNaN(v)||float.IsInfinity(v))throw new InvalidOperationException("Invalid hall density");
                field[id]=v==0f?1e-7f:v;
            }
        }
        var verts=new List<Vector3>();var tris=new List<int>();var edges=new Dictionary<ulong,int>();
        int EdgeVertex(int a,int b) {
            if(a>b){int tmp=a;a=b;b=tmp;}
            ulong key=((ulong)(uint)a<<32)|(uint)b;
            if(edges.TryGetValue(key,out int id))return id;
            // Avoid coincident lattice corner crossings after float rounding.
            float t=Mathf.Clamp(field[a]/(field[a]-field[b]),.0001f,.9999f);
            id=verts.Count;verts.Add(Vector3.LerpUnclamped(Pos(a),Pos(b),t));edges.Add(key,id);return id;
        }
        void Tri(int a,int b,int c,Vector3 inward) {
            if(a==b||a==c||b==c)throw new InvalidOperationException("Collapsed hall triangle");
            var normal=Vector3.Cross(verts[b]-verts[a],verts[c]-verts[a]);
            if(normal.sqrMagnitude==0)throw new InvalidOperationException("Zero-area hall triangle");
            if(Vector3.Dot(normal,inward)<0){int tmp=b;b=c;c=tmp;}
            tris.Add(a);tris.Add(b);tris.Add(c);
        }
        var ids=new int[8];var inside=new int[4];var outside=new int[4];
        for(int z=0;z<n;z++) {
            if(EditorUtility.DisplayCancelableProgressBar("Regenerate hall6","Building shared-edge mesh",.45f+.35f*z/n))throw new OperationCanceledException();
            for(int y=0;y<n;y++)for(int x=0;x<n;x++) {
                int count=0;
                for(int j=0;j<8;j++){var c=corners[j];ids[j]=Id(x+c.x,y+c.y,z+c.z);if(field[ids[j]]<0)count++;}
                if(count==0||count==8)continue;
                for(int t=0;t<6;t++) {
                    int ni=0,no=0;Vector3 vi=Vector3.zero,vo=Vector3.zero;
                    for(int j=0;j<4;j++){int k=ids[tetra[t,j]];if(field[k]<0){inside[ni++]=k;vi+=Pos(k);}else{outside[no++]=k;vo+=Pos(k);}}
                    if(ni==0||no==0)continue;
                    var dir=vi/ni-vo/no;
                    if(ni==1)Tri(EdgeVertex(inside[0],outside[0]),EdgeVertex(inside[0],outside[1]),EdgeVertex(inside[0],outside[2]),dir);
                    else if(no==1)Tri(EdgeVertex(outside[0],inside[0]),EdgeVertex(outside[0],inside[1]),EdgeVertex(outside[0],inside[2]),dir);
                    else {int a=EdgeVertex(inside[0],outside[0]),b=EdgeVertex(inside[0],outside[1]),c=EdgeVertex(inside[1],outside[0]),d=EdgeVertex(inside[1],outside[1]);Tri(a,b,c,dir);Tri(b,d,c,dir);}
                }
            }
        }
        var mesh=new Mesh{name="Cave Mesh",indexFormat=IndexFormat.UInt32};
        mesh.SetVertices(verts);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }

    static void Hall6CheckMesh(Mesh mesh,int mask) {
        var v=mesh.vertices;var t=mesh.triangles;
        var edges=new Dictionary<ulong,int>();var rims=new Dictionary<int,int>();
        void Add(int a,int b){if(a>b){int tmp=a;a=b;b=tmp;}ulong key=((ulong)(uint)a<<32)|(uint)b;edges.TryGetValue(key,out int n);edges[key]=n+1;}
        for(int i=0;i<t.Length;i+=3){Add(t[i],t[i+1]);Add(t[i+1],t[i+2]);Add(t[i+2],t[i]);}
        int detected=0,open=0;var rimGraph=new Dictionary<int,List<int>>();
        void Rim(int a,int b){rims.TryGetValue(a,out int n);rims[a]=n+1;if(!rimGraph.TryGetValue(a,out var list))rimGraph[a]=list=new List<int>();list.Add(b);}
        foreach(var e in edges) {
            if(e.Value==2)continue;
            if(e.Value!=1)throw new InvalidOperationException("Non-manifold hall mesh");
            int a=(int)(e.Key>>32),b=(int)(e.Key&0xffffffffUL),face=-1;
            for(int f=0;f<6;f++) {
                var d=directions[f];var p=Port(f);
                if(Mathf.Abs(Vector3.Dot(v[a]-p,d))<.0001f && Mathf.Abs(Vector3.Dot(v[b]-p,d))<.0001f){face=f;break;}
            }
            if(face<0)throw new InvalidOperationException("Unexpected open edge away from hall ports");
            if(Mathf.Abs((v[a]-Port(face)).magnitude-PortRadius)>.25f || Mathf.Abs((v[b]-Port(face)).magnitude-PortRadius)>.25f)
                throw new InvalidOperationException("Hall opening does not match the standard 6m port");
            detected|=1<<face;open++;Rim(a,b);Rim(b,a);
        }
        foreach(var p in rims)if(p.Value!=2)throw new InvalidOperationException("Broken hall port rim");
        int loops=0;var seen=new HashSet<int>();var queue=new Queue<int>();
        foreach(var p in rims){if(!seen.Add(p.Key))continue;loops++;queue.Enqueue(p.Key);while(queue.Count>0){foreach(int b in rimGraph[queue.Dequeue()])if(seen.Add(b))queue.Enqueue(b);}}
        int expectedLoops=0;for(int f=0;f<6;f++)if((mask&(1<<f))!=0)expectedLoops++;
        if(v.Length==0||t.Length==0||detected!=mask||loops!=expectedLoops)throw new InvalidOperationException($"Wrong hall ports: mask={detected}, loops={loops}, expected mask={mask}, loops={expectedLoops}");
        Debug.Log($"[Hall6] MESH PASS: vertices={v.Length}, triangles={t.Length/3}, ports={detected}, rims={loops}, rimEdges={open}");
    }

    static void Hall6CheckDensity(byte[] bytes,int mask,int air) {
        if(bytes==null||bytes.Length!=Hall6SampleCount*2||air<=0||air>=Hall6SampleCount)throw new InvalidOperationException("Invalid hall density payload");
        int Id(int x,int y,int z)=>x+51*(y+51*z);
        bool Air(int id)=>unchecked((short)(bytes[2*id]|(bytes[2*id+1]<<8)))<0;
        var start=Id(25,22,25);if(!Air(start))throw new InvalidOperationException("Hall center is not air");
        var seen=new bool[Hall6SampleCount];var q=new Queue<int>();q.Enqueue(start);seen[start]=true;int reached=0;
        while(q.Count>0){int id=q.Dequeue();reached++;int x=id%51,y=(id/51)%51,z=id/2601;
            for(int f=0;f<6;f++){var d=directions[f];int nx=x+(int)d.x,ny=y+(int)d.y,nz=z+(int)d.z;if(nx<0||ny<0||nz<0||nx>50||ny>50||nz>50)continue;int j=Id(nx,ny,nz);if(!seen[j]&&Air(j)){seen[j]=true;q.Enqueue(j);}}
        }
        if(reached!=air)throw new InvalidOperationException($"Disconnected hall air: {reached}/{air}");
        for(int f=0;f<6;f++){
            var p=Port(f);int id=Id((int)p.x,(int)p.y,(int)p.z);
            if(Air(id)!=((mask&(1<<f))!=0))throw new InvalidOperationException("Density port mask mismatch at face "+f);
        }
        // Every boundary sample must agree with the standard circular port SDF.
        for(int f=0;f<6;f++)for(int u=0;u<=50;u++)for(int w=0;w<=50;w++){
            int axis=f/2;var p=Port(f);p[(axis+1)%3]=u;p[(axis+2)%3]=w;
            bool expected=(mask&(1<<f))!=0&&(p-Port(f)).sqrMagnitude<PortRadius*PortRadius;
            if(Air(Id((int)p.x,(int)p.y,(int)p.z))!=expected)throw new InvalidOperationException("Density rim mismatch at "+p);
        }
        Debug.Log($"[Hall6] DENSITY PASS: {Hall6SampleCount} samples, {air} connected air samples, mask={mask}");
    }

    sealed class Hall6Product {public Mesh mesh;public string json;public byte[] bytes;public int mask;}
    Hall6Product BuildHall6(int mask) {
        Hall6Recipe(mask);var mesh=Hall6Mesh();
        try {
            Hall6CheckMesh(mesh,mask);var json=Snapshot();
            if(EditorUtility.DisplayCancelableProgressBar("Regenerate hall6","Baking matching editable density",.8f))throw new OperationCanceledException();
            var bytes=new CaveDensityBaker().Bake(json,out int air);Hall6CheckDensity(bytes,mask,air);
            return new Hall6Product{mesh=mesh,json=json,bytes=bytes,mask=mask};
        } catch {DestroyImmediate(mesh);throw;}
    }

    static HashSet<int> Hall6RotatedMasks(int mask) {
        var result=new HashSet<int>();
        foreach(var f in directions)foreach(var u in directions){if(Vector3.Dot(f,u)!=0)continue;var rot=Quaternion.LookRotation(f,u);int m=0;
            for(int i=0;i<6;i++)if((mask&(1<<i))!=0){var v=rot*directions[i];int best=0;for(int j=1;j<6;j++)if(Vector3.Dot(v,directions[j])>Vector3.Dot(v,directions[best]))best=j;m|=1<<best;}result.Add(m);}
        return result;
    }
    static TextAsset Hall6SaveBake(byte[] bytes,string path) {
        File.WriteAllBytes(path,bytes);AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
        var asset=AssetDatabase.LoadAssetAtPath<TextAsset>(path);if(!asset)throw new IOException("Cannot import "+path);
        var read=asset.bytes;if(read.Length!=bytes.Length)throw new IOException("Wrong bake size "+path);
        for(int i=0;i<read.Length;i++)if(read[i]!=bytes[i])throw new IOException("Bake mismatch "+path);
        return asset;
    }

    [MenuItem("Unlimited/Caves/Regenerate hall6 (five curved entrances)")]
    static void RegenerateHall6() {
        if(EditorApplication.isPlayingOrWillChangePlaymode){Debug.LogError("[Hall6] Exit Play Mode first");return;}
        var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
        if(!world||world.meshes==null||world.masks==null||world.masks.Length!=world.meshes.Length){Debug.LogError("[Hall6] Open the game scene with a valid Underground Cave World first");return;}
        var slots=new List<int>();Mesh old=null;int oldMask=-1;
        for(int i=0;i<world.meshes.Length;i++){
            var mesh=world.meshes[i];if(!mesh||!string.Equals(AssetDatabase.GetAssetPath(mesh),Hall6Path,StringComparison.OrdinalIgnoreCase))continue;
            if(old&&(old!=mesh||oldMask!=world.masks[i])){Debug.LogError("[Hall6] Multiple different hall6 meshes or masks; no changes made");return;}
            old=mesh;oldMask=world.masks[i];slots.Add(i);
        }
        if(!old){Debug.LogError("[Hall6] Could not find "+Hall6Path+" in Underground Cave World.meshes; no changes made");return;}
        if(oldMask<=0||oldMask>63){Debug.LogError("[Hall6] Invalid old port mask "+oldMask);return;}
        CaveModuleAsset module=null;
        foreach(var obj in AssetDatabase.LoadAllAssetsAtPath(Hall6Path))if(obj is CaveModuleAsset a&&a.mesh==old){module=a;break;}
        // Preserve the original topology coverage if hall6 was the last variant of that class.
        var remaining=Hall6RotatedMasks(Hall6NewMask);
        for(int i=0;i<world.meshes.Length;i++)if(world.meshes[i]&&!slots.Contains(i))remaining.UnionWith(Hall6RotatedMasks(world.masks[i]));
        bool legacy=!remaining.IsSupersetOf(Hall6RotatedMasks(oldMask));
        if(!EditorUtility.DisplayDialog("Replace hall6", "Replace the original hall6 mesh in place with a new 50m module and five curved entrances (no lower entrance). Bake density from the same editable recipe. Existing world edits are not migrated; original asset is backed up."+(legacy?"\nA regenerated legacy-port module will also be added to preserve network topology.":""),"Regenerate","Cancel"))return;
        var worker=CreateInstance<CaveModuleEditor>();worker.libraryBakeOnly=true;
        Hall6Product main=null,compat=null;Mesh oldCopy=null;CaveModuleAsset addedModule=null;
        string oldJson=module?module.editorData:null;int oldAssetMask=module?module.portMask:0;
        var oldMeshes=world.meshes;var oldMasks=world.masks;var oldBakes=world.bakedDensity;
        string backup=null,bakeFolder=null,compatPath=null;bool changed=false,success=false;
        try {
            main=worker.BuildHall6(Hall6NewMask);if(legacy)compat=worker.BuildHall6(oldMask);
            string root=Directory.GetParent(Application.dataPath).FullName;
            backup=Path.Combine(root,"UnlimitedCaveBackups","hall6_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));Directory.CreateDirectory(backup);
            File.Copy(Path.Combine(root,Hall6Path),Path.Combine(backup,"hall6.asset"));
            File.Copy(Path.Combine(root,Hall6Path+".meta"),Path.Combine(backup,"hall6.asset.meta"));
            string parent="Assets/UnlimitedCaveDensity";if(!AssetDatabase.IsValidFolder(parent))AssetDatabase.CreateFolder("Assets","UnlimitedCaveDensity");
            bakeFolder=parent+"/Hall6_"+Guid.NewGuid().ToString("N");AssetDatabase.CreateFolder(parent,Path.GetFileName(bakeFolder));
            var bakedMain=Hall6SaveBake(main.bytes,bakeFolder+"/hall6.bytes");TextAsset bakedCompat=null;
            if(compat!=null)bakedCompat=Hall6SaveBake(compat.bytes,bakeFolder+"/legacy_ports.bytes");
            var meshes=(Mesh[])oldMeshes.Clone();var masks=(int[])oldMasks.Clone();var bakes=new TextAsset[meshes.Length];
            if(oldBakes!=null)Array.Copy(oldBakes,bakes,Math.Min(oldBakes.Length,bakes.Length));
            foreach(int i in slots){masks[i]=Hall6NewMask;bakes[i]=bakedMain;}
            if(compat!=null){
                compatPath=AssetDatabase.GenerateUniqueAssetPath("Assets/UnlimitedGeneratedCaves/hall6_legacy_ports.asset");
                var a=CreateInstance<CaveModuleAsset>();a.editorData=compat.json;a.portMask=oldMask;AssetDatabase.CreateAsset(a,compatPath);
                a.mesh=compat.mesh;AssetDatabase.AddObjectToAsset(a.mesh,a);EditorUtility.SetDirty(a);compat.mesh=null;
                int i=meshes.Length;Array.Resize(ref meshes,i+1);Array.Resize(ref masks,i+1);Array.Resize(ref bakes,i+1);meshes[i]=a.mesh;masks[i]=oldMask;bakes[i]=bakedCompat;
            }
            oldCopy=Instantiate(old);changed=true;
            Undo.RegisterCompleteObjectUndo(old,"Regenerate hall6 mesh");Undo.RecordObject(world,"Replace hall6 library entry");
            if(module)Undo.RecordObject(module,"Replace hall6 authored data");
            EditorUtility.CopySerialized(main.mesh,old);old.name="Cave Mesh";
            if(!module){addedModule=CreateInstance<CaveModuleAsset>();addedModule.name="hall6 authored source";AssetDatabase.AddObjectToAsset(addedModule,Hall6Path);module=addedModule;}
            module.mesh=old;module.editorData=main.json;module.portMask=Hall6NewMask;
            world.meshes=meshes;world.masks=masks;world.bakedDensity=bakes;
            EditorUtility.SetDirty(old);EditorUtility.SetDirty(module);EditorUtility.SetDirty(world);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            success=true;
            int missing=0;for(int i=0;i<meshes.Length;i++)if(meshes[i]&&(!bakes[i]||bakes[i].bytes.Length!=Hall6SampleCount*2))missing++;
            Debug.Log($"[Hall6] REGENERATE PASS: replaced {slots.Count} slot(s); mask={Hall6NewMask}; legacy fallback={legacy}; backup={backup}; other missing density slots={missing}. Save scene (Ctrl+S).");
        } catch(Exception e) {
            if(changed){
                if(oldCopy){EditorUtility.CopySerialized(oldCopy,old);EditorUtility.SetDirty(old);}
                if(addedModule){DestroyImmediate(addedModule,true);}
                else if(module){module.editorData=oldJson;module.portMask=oldAssetMask;EditorUtility.SetDirty(module);}
                world.meshes=oldMeshes;world.masks=oldMasks;world.bakedDensity=oldBakes;EditorUtility.SetDirty(world);AssetDatabase.SaveAssets();
            }
            if(!success){if(!string.IsNullOrEmpty(compatPath))AssetDatabase.DeleteAsset(compatPath);if(!string.IsNullOrEmpty(bakeFolder))AssetDatabase.DeleteAsset(bakeFolder);}
            Debug.LogError("[Hall6] REGENERATE FAILED: "+e+"; backup="+backup);
        } finally {
            EditorUtility.ClearProgressBar();if(main!=null&&main.mesh)DestroyImmediate(main.mesh);if(compat!=null&&compat.mesh)DestroyImmediate(compat.mesh);if(oldCopy)DestroyImmediate(oldCopy);DestroyImmediate(worker);
        }
    }
}
}
