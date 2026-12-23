using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace Unlimited.Caves.Editor {
public sealed partial class CaveModuleEditor {
    void WalkRecipe115(int mask,int variant) {
        WalkRecipe113(mask,variant);
        noise=.38f+(variant%4)*.12f; detail=.09f;
        var rng=new System.Random(17011+variant*7919);
        foreach(var t in tunnels) {
            if(t.face<0) continue;
            var axis=directions[t.face]; var side=Vector3.Cross(Vector3.up,axis);
            for(int j=1;j<t.points.Count-1;j++) {
                var p=t.points[j]; float sign=(j+variant+t.face)%2==0?1f:-1f;
                p+=side*sign*(1.2f+(float)rng.NextDouble()*1.8f);
                p.y=25f+(float)rng.NextDouble()*1.4f;
                p.x=Mathf.Clamp(p.x,9f,41f);p.z=Mathf.Clamp(p.z,9f,41f);
                t.points[j]=p;
                t.widths[j]=Mathf.Max(4.3f,t.widths[j]);
                // Large lateral rock shoulders, rooted in the surrounding mass.
                var c=p+side*sign*(t.widths[j]+3.4f)+V(0,3.5f,0);
                if(c.x>7 && c.x<43 && c.z>7 && c.z<43)
                    rocks.Add(new Volume{center=c,radii=V(3.4f,6f+(float)rng.NextDouble()*3f,3.7f)});
                var roof=p-side*sign*2.4f+V(0,5.5f,0);
                LibraryHall(roof,V(4.8f,7.5f,4.2f));
            }
        }
    }
    [MenuItem("Unlimited/Caves/Step115 - Rebuild rocky horizontal modules")]
    static void InstallRocky115(){
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
        if(!world || world.meshes==null || world.masks==null || world.bakedDensity==null || world.meshes.Length!=world.masks.Length || world.meshes.Length!=world.bakedDensity.Length){Debug.LogError("[Cave115] Invalid existing library");return;}
        if(!EditorUtility.DisplayDialog("Replace horizontal caves","Keep all vertical modules unchanged. Bake new horizontal meshes and density in a new folder. Test in a fresh world; existing edits may not match.","Bake","Cancel"))return;
        var worker=CreateInstance<CaveModuleEditor>();worker.libraryBakeOnly=true;
        var meshes=(Mesh[])world.meshes.Clone();var density=(TextAsset[])world.bakedDensity.Clone();
        string folder=AssetDatabase.GenerateUniqueAssetPath("Assets/UnlimitedRockyCaves115");
        int done=0;
        try{
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            for(int i=0;i<meshes.Length;i++){
                int mask=world.masks[i];if((mask&12)!=0 || (mask&51)==0)continue;
                if(EditorUtility.DisplayCancelableProgressBar("Natural caves",$"Slot {i+1}/{meshes.Length}",i/(float)meshes.Length))return;
                worker.WalkRecipe115(mask,done);worker.Generate(false);
                if(!worker.baked || worker.baked.vertexCount==0)throw new Exception("Empty mesh at "+i);
                var asset=CreateInstance<CaveModuleAsset>();asset.portMask=mask;asset.editorData=worker.Snapshot();
                var bytes=new CaveDensityBaker().Bake(asset.editorData,out int air);
                if(bytes.Length!=51*51*51*2 || air<=0 || air>=51*51*51)throw new Exception("Invalid density at "+i);
                string stem=folder+"/Walk_"+i.ToString("00");
                AssetDatabase.CreateAsset(asset,stem+".asset");asset.mesh=worker.baked;asset.mesh.name=meshes[i].name;AssetDatabase.AddObjectToAsset(asset.mesh,asset);worker.baked=null;EditorUtility.SetDirty(asset);
                File.WriteAllBytes(stem+".bytes",bytes);AssetDatabase.ImportAsset(stem+".bytes",ImportAssetOptions.ForceSynchronousImport);
                density[i]=AssetDatabase.LoadAssetAtPath<TextAsset>(stem+".bytes");if(!density[i] || density[i].bytes.Length!=bytes.Length)throw new Exception("Density import failed");
                meshes[i]=asset.mesh;done++;
            }
            AssetDatabase.SaveAssets();Undo.RecordObject(world,"Replace horizontal caves 113");world.meshes=meshes;world.bakedDensity=density;EditorUtility.SetDirty(world);EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            Debug.Log($"[Cave115] PASS: {done} horizontal modules replaced. Vertical slots and all masks preserved. Save scene.");
        }catch(Exception e){Debug.LogException(e);}finally{EditorUtility.ClearProgressBar();if(worker.baked)DestroyImmediate(worker.baked);DestroyImmediate(worker);AssetDatabase.SaveAssets();}
    }
}}
