using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Separate visible surfaces, NOT skin weights. Every vertex keeps its
// original bind pose and weights. Each arm has a full copy of the skeleton.
[InitializeOnLoad]
public sealed class LionGuardianFirstPersonArmsSetup : IPreprocessBuildWithReport
{
    const string PrefabPath="Assets/lionGuardian/Resources/LionGuardian.prefab";
    const string Folder="Assets/lionGuardian/Resources/";
    static readonly string[] Names={"LionGuardianFirstPersonLeftArm","LionGuardianFirstPersonRightArm",
        "LionGuardianFirstPersonLeftArmor","LionGuardianFirstPersonRightArmor"};
    static bool busy;
    static LionGuardianFirstPersonArmsSetup()
    {
        EditorApplication.delayCall+=()=>Ensure(false);
        EditorApplication.playModeStateChanged+=state=>{
            if(state==PlayModeStateChange.ExitingEditMode&&!Ensure(false))EditorApplication.isPlaying=false;
        };
    }
    public int callbackOrder=>-310;
    public void OnPreprocessBuild(BuildReport report)
    {
        if(!Ensure(false))throw new BuildFailedException("LionGuardian first-person arm meshes could not be baked.");
    }
    [MenuItem("Unlimited/Player/Install first-person arms")]
    static void Install(){Ensure(true);}
    static SkinnedMeshRenderer Skin(string name)
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        return prefab?prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r=>r.name==name&&r.sharedMesh):null;
    }
    static bool OnSide(Transform bone,bool left)
    {
        string name=left?"upperarm_l":"upperarm_r";
        for(var t=bone;t;t=t.parent)if(t.name==name)return true;
        return false;
    }
    static float Weight(BoneWeight w,bool[] side)
    {
        return (side[w.boneIndex0]?w.weight0:0)+(side[w.boneIndex1]?w.weight1:0)+
            (side[w.boneIndex2]?w.weight2:0)+(side[w.boneIndex3]?w.weight3:0);
    }
    static T[] Compact<T>(T[] source,List<int> ids,int count)
    {
        if(source.Length!=count)return Array.Empty<T>();
        var output=new T[ids.Count];
        for(int i=0;i<ids.Count;i++)output[i]=source[ids[i]];
        return output;
    }
    static bool Ensure(bool force)
    {
        using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianFirstPersonArmsSetup.Ensure");
        if(busy)return false;
        if(!force&&Names.All(n=>AssetDatabase.LoadAssetAtPath<Mesh>(Folder+n+".asset")))return true;
        busy=true;
        var restore=new HashSet<string>();
        try
        {
            foreach(string name in new[]{"Body2","ArmorArms"})
            {
                var skin=Skin(name);
                if(!skin)throw new InvalidOperationException(name+" missing");
                string path=AssetDatabase.GetAssetPath(skin.sharedMesh);
                if(AssetImporter.GetAtPath(path) is ModelImporter importer&&!importer.isReadable)
                {restore.Add(path);importer.isReadable=true;importer.SaveAndReimport();}
            }
            for(int i=0;i<Names.Length;i++)
            {
                var skin=Skin(i<2?"Body2":"ArmorArms");
                var mesh=Extract(skin,i%2==0,Names[i]);
                string path=Folder+Names[i]+".asset";
                var existing=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(existing){EditorUtility.CopySerialized(mesh,existing);DestroyMesh(mesh);EditorUtility.SetDirty(existing);}
                else AssetDatabase.CreateAsset(mesh,path);
            }
            AssetDatabase.SaveAssets();
            return true;
        }
        catch(Exception e){Debug.LogError("[LionGuardian] Arms: "+e);return false;}
        finally
        {
            try{foreach(string path in restore)if(AssetImporter.GetAtPath(path) is ModelImporter importer)
                {importer.isReadable=false;importer.SaveAndReimport();}}
            finally{busy=false;}
        }
    }
    static void DestroyMesh(Mesh m){UnityEngine.Object.DestroyImmediate(m);}
    static Mesh Extract(SkinnedMeshRenderer skin,bool left,string name)
    {
        if(!skin || !skin.sharedMesh.isReadable)throw new InvalidOperationException("Unreadable "+name);
        var source=skin.sharedMesh;var bones=skin.bones;var weights=source.boneWeights;
        if(weights.Length!=source.vertexCount)throw new InvalidOperationException("Invalid skin weights "+name);
        bool[] side=bones.Select(b=>OnSide(b,left)).ToArray();
        var weight=weights.Select(w=>Weight(w,side)).ToArray();
        var ids=new List<int>();var remap=Enumerable.Repeat(-1,source.vertexCount).ToArray();
        var triangles=new List<int>[source.subMeshCount];int count=0;
        for(int sub=0;sub<triangles.Length;sub++)
        {
            var kept=triangles[sub]=new List<int>();var src=source.GetTriangles(sub);
            for(int i=0;i<src.Length;i+=3)
            {
                float a=weight[src[i]],b=weight[src[i+1]],c=weight[src[i+2]];
                if(Mathf.Min(a,Mathf.Min(b,c))<.2f||(a+b+c)/3f<.65f)continue;
                for(int j=0;j<3;j++){
                    int old=src[i+j];if(remap[old]<0){remap[old]=ids.Count;ids.Add(old);}
                    kept.Add(remap[old]);
                }
            }
            count+=kept.Count/3;
        }
        if(count<20)throw new InvalidOperationException("Too few arm triangles "+name);
        var m=new Mesh{name=name};
        if(ids.Count>65535)m.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        int n=source.vertexCount;
        m.vertices=Compact(source.vertices,ids,n);
        var normals=Compact(source.normals,ids,n);if(normals.Length>0)m.normals=normals;
        var tangents=Compact(source.tangents,ids,n);if(tangents.Length>0)m.tangents=tangents;
        var colors=Compact(source.colors32,ids,n);if(colors.Length>0)m.colors32=colors;
        for(int channel=0;channel<8;channel++)
        {
            var uv=new List<Vector4>();source.GetUVs(channel,uv);
            if(uv.Count==n)m.SetUVs(channel,ids.Select(i=>uv[i]).ToList());
        }
        m.bindposes=source.bindposes;m.boneWeights=Compact(weights,ids,n);
        m.subMeshCount=triangles.Length;
        for(int sub=0;sub<triangles.Length;sub++)m.SetTriangles(triangles[sub],sub,false);
        m.bounds=source.bounds;
        return m;
    }
}
