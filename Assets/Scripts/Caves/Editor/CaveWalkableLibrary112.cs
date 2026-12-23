using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace Unlimited.Caves.Editor {
public sealed partial class CaveModuleEditor {
    void WalkPath112(int face, float radius, params Vector3[] points) {
        var widths=new List<float>();
        for(int i=0;i<points.Length;i++) widths.Add(face>=0 && i==points.Length-1 ? 3f : radius);
        LibraryPath(face,new List<Vector3>(points),widths);
    }
    void WalkRecipe112(int mask,int variant) {
        mainHall=false;meshOnly=false;walkableFloor=true;
        tunnels=new List<Tunnel>();halls=new List<Volume>();rocks=new List<Volume>();
        center=V(25,25,25);radii=V(13,10,15);noise=.18f;detail=.025f;
        var faces=new List<int>();foreach(int f in new[]{0,1,4,5})if((mask&(1<<f))!=0)faces.Add(f);
        int style=variant%6; bool ring=style==3 && faces.Count>=2;
        var hub=V(25+Mathf.Sin(variant*1.7f)*4,25,25+Mathf.Cos(variant*1.3f)*4);
        float radius=style==1?4.8f:3.7f;
        foreach(int f in faces){
            var axis=directions[f];var side=Vector3.Cross(Vector3.up,axis);
            var end=Port(f)-axis*8;var start=ring?center+axis*10:hub;
            var mid=Vector3.Lerp(start,end,.5f)+side*(style==2?5f:Mathf.Sin(variant+f)*2.5f);
            WalkPath112(f,radius,start,mid,end);
            if(style==0) { // tall narrow fissure, overlapping vertical lobes
                for(int k=0;k<3;k++){var p=Vector3.Lerp(start,end,k*.35f);LibraryHall(p+V(0,5,0),V(3.4f,9,3.4f));}
            }
        }
        if(ring){
            var pts=new List<Vector3>();var widths=new List<float>();
            for(int k=0;k<=16;k++){float a=k*Mathf.PI/8;pts.Add(center+V(10*Mathf.Cos(a),0,10*Mathf.Sin(a)));widths.Add(3.8f);}
            LibraryPath(-1,pts,widths);
        } else if(style==4){
            LibraryHall(hub+V(0,3,0),V(13,8,11));
            // Pillars and tapered formations away from the central walking route.
            rocks.Add(new Volume{center=hub+V(6,3,5),radii=V(1.7f,13,2.1f)});
            rocks.Add(new Volume{center=hub+V(-6,3,-5),radii=V(2.2f,13,1.6f)});
            rocks.Add(new Volume{center=hub+V(-7,21-25,5),radii=V(1.6f,5,1.8f)});
            rocks.Add(new Volume{center=hub+V(5,11,-5),radii=V(1.8f,5,1.5f)});
        } else if(style==1){
            LibraryHall(hub+V(0,0,0),V(10,3.8f,8));
        } else if(style==5 || faces.Count==1){
            var pocket=hub+V(7,0,-6);
            WalkPath112(-1,3.5f,hub,hub+V(5,0,-2),pocket);
            LibraryHall(pocket,V(5,4,5));
        }
    }
    [MenuItem("Unlimited/Caves/Step112 - Replace horizontal modules only")]
    static void InstallWalkable112(){
        if(EditorApplication.isPlayingOrWillChangePlaymode)return;
        var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
        if(!world || world.meshes==null || world.masks==null || world.bakedDensity==null || world.meshes.Length!=world.masks.Length || world.meshes.Length!=world.bakedDensity.Length){Debug.LogError("[Cave112] Invalid existing library");return;}
        if(!EditorUtility.DisplayDialog("Replace horizontal caves","Keep all vertical modules unchanged. Bake new horizontal meshes and density in a new folder. Test in a fresh world; existing edits may not match.","Bake","Cancel"))return;
        var worker=CreateInstance<CaveModuleEditor>();worker.libraryBakeOnly=true;
        var meshes=(Mesh[])world.meshes.Clone();var density=(TextAsset[])world.bakedDensity.Clone();
        string folder=AssetDatabase.GenerateUniqueAssetPath("Assets/UnlimitedWalkableCaves112");
        int done=0;
        try{
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            for(int i=0;i<meshes.Length;i++){
                int mask=world.masks[i];if((mask&12)!=0 || (mask&51)==0)continue;
                if(EditorUtility.DisplayCancelableProgressBar("Walkable caves",$"Slot {i+1}/{meshes.Length}",i/(float)meshes.Length))return;
                worker.WalkRecipe112(mask,done);worker.Generate(false);
                if(!worker.baked || worker.baked.vertexCount==0)throw new Exception("Empty mesh at "+i);
                var asset=CreateInstance<CaveModuleAsset>();asset.portMask=mask;asset.editorData=worker.Snapshot();
                var bytes=new CaveDensityBaker().Bake(asset.editorData,out int air);
                if(bytes.Length!=51*51*51*2 || air<=0 || air>=51*51*51)throw new Exception("Invalid density at "+i);
                string stem=folder+"/Walk_"+i.ToString("00");
                AssetDatabase.CreateAsset(asset,stem+".asset");asset.mesh=worker.baked;asset.mesh.name="Walkable Cave "+i;AssetDatabase.AddObjectToAsset(asset.mesh,asset);worker.baked=null;EditorUtility.SetDirty(asset);
                File.WriteAllBytes(stem+".bytes",bytes);AssetDatabase.ImportAsset(stem+".bytes",ImportAssetOptions.ForceSynchronousImport);
                density[i]=AssetDatabase.LoadAssetAtPath<TextAsset>(stem+".bytes");if(!density[i] || density[i].bytes.Length!=bytes.Length)throw new Exception("Density import failed");
                meshes[i]=asset.mesh;done++;
            }
            AssetDatabase.SaveAssets();Undo.RecordObject(world,"Replace horizontal caves 112");world.meshes=meshes;world.bakedDensity=density;EditorUtility.SetDirty(world);EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            Debug.Log($"[Cave112] PASS: {done} horizontal modules replaced. Vertical slots and all masks preserved. Save scene.");
        }catch(Exception e){Debug.LogException(e);}finally{EditorUtility.ClearProgressBar();if(worker.baked)DestroyImmediate(worker.baked);DestroyImmediate(worker);AssetDatabase.SaveAssets();}
    }
}}
