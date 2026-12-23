using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace Unlimited.Caves.Editor {
public sealed partial class CaveModuleEditor {
    // Face order matches the existing module editor.
    static readonly int[][] LibraryFaces = {
        new[]{0},new[]{1},new[]{4},new[]{5},
        new[]{0,1},new[]{0,4},new[]{1,5},new[]{4,5},
        new[]{0,5},new[]{0,1},new[]{1,4},new[]{4,5},
        new[]{0,1,4},new[]{0,1,5},new[]{0,4,5},new[]{1,4,5},
        new[]{0,1,4,5},new[]{0,1,4,5},new[]{0,1,4,5},
        new[]{0,1,4,5},new[]{0,1,4,5}};
    static readonly string[] LibraryNames = {"BlindGrotto","DeepGrotto","TwistedPocket","BlindRift","Serpentine","WideBend","NarrowRift","UndulatingPassage","CurvedPassage","LongGallery","WindingRift","BroadTraverse","TripleGallery","ForkJunction","ThreeChambers","InclinedFork","CrossGallery","DeepCross","TerracedCross","GrandGallery","Cathedral"};
    static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
    void LibraryHall(Vector3 c,Vector3 r){halls.Add(new Volume{center=c,radii=r});}
    void LibraryPath(int face,List<Vector3> pts,List<float> widths){tunnels.Add(new Tunnel{face=face,a=pts[0],b=pts[pts.Count-1],points=pts,widths=widths,radius=widths[0]});}
    void LibraryArm(int face,Vector3 hub,int variant,int arm){
        var d=directions[face];var end=Port(face)-d*8;var delta=end-hub;
        var axis=delta.normalized; if(axis.sqrMagnitude<.1f)axis=d;
        var u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.85f?Vector3.right:Vector3.up).normalized;
        var v=Vector3.Cross(axis,u).normalized;
        int count=9+(variant+arm*3)%9;float phase=variant*1.73f+arm*2.1f;
        float amplitude=variant>=8&&variant<=11?8f:3f+(variant%5)*1.2f;
        var pts=new List<Vector3>();var widths=new List<float>();
        for(int j=0;j<count;j++){
            float t=j/(float)(count-1), envelope=Mathf.Sin(Mathf.PI*t);
            float angle=t*Mathf.PI*(variant>=8&&variant<=11?3.5f:2f+(variant%3))+phase;
            var p=Vector3.Lerp(hub,end,t)+envelope*amplitude*(u*Mathf.Sin(angle)+v*Mathf.Cos(angle)*(.35f+.15f*(variant%4)));
            p=Clamp(p,8,42);pts.Add(p);
            float baseR=variant==6?2.2f:variant==5?6.5f:3f+(variant%5)*.65f;
            float r=baseR+Mathf.Sin(t*8f+phase)*1.3f+Mathf.Sin(t*17f+arm)*.65f;
            float margin=Mathf.Min(Mathf.Min(p.x,50-p.x),Mathf.Min(Mathf.Min(p.y,50-p.y),Mathf.Min(p.z,50-p.z)));
            widths.Add(j==count-1?3f:Mathf.Clamp(r,1.7f,Mathf.Min(9f,margin-4f)));
        }
        LibraryPath(face,pts,widths);
    }
    void LibraryRecipe(int i){
        walkableFloor=false; mainHall=false;meshOnly=false;tunnels=new List<Tunnel>();halls=new List<Volume>();rocks=new List<Volume>();
        center=V(25,25,25);radii=V(13,10,15);noise=.45f+(i%5)*.18f;detail=.08f+(i%4)*.045f;
        var hub=V(25+Mathf.Sin(i*2.1f)*5,25+Mathf.Cos(i*1.3f)*6,25+Mathf.Sin(i*.9f)*5);
        if(i>=16)hub=V(25,25,25);
        if(i<4){LibraryHall(hub,i==0?V(9,5,7):i==1?V(5,10,6):i==2?V(8,7,11):V(5,9,5));}
        if(i==5)LibraryHall(hub,V(9,6,8));
        if(i==12||i==14||i==15){LibraryHall(hub,V(10,7,8));var other=hub+V(8,3,-4);LibraryHall(other,V(7,5,6));}
        if(i>=16){LibraryHall(hub,i==20?V(20,18,19):i==19?V(18,10,15):i==17?V(10,19,11):V(15,9,13));
            if(i==18||i==19){LibraryHall(hub+V(5,9,3),V(9,8,10));}
            if(i>=19){rocks.Add(new Volume{center=hub+V(8,0,5),radii=V(2.3f,22,3)});rocks.Add(new Volume{center=hub+V(-7,10,-6),radii=V(2,8,2.5f)});rocks.Add(new Volume{center=hub+V(-4,-9,7),radii=V(2.8f,7,2)});}}
        for(int a=0;a<LibraryFaces[i].Length;a++)LibraryArm(LibraryFaces[i][a],hub,i,a);
    }
    void GenerateLibrary21(){
        if(this==null||EditorApplication.isPlayingOrWillChangePlaymode)return;
        if(!EditorUtility.DisplayDialog("Generate library","Bake 21 editable modules in a new folder. Existing assets will not be overwritten. This can take several minutes.","Generate","Cancel"))return;
        // Use an isolated editor instance and bake without touching the current draft or scene preview.
        var worker=CreateInstance<CaveModuleEditor>();worker.libraryBakeOnly=true;
        string folder=AssetDatabase.GenerateUniqueAssetPath("Assets/UnlimitedHorizontalCaves");
        folder=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets",System.IO.Path.GetFileName(folder)));
        int done=0;
        try{for(int i=0;i<21;i++){
            if(EditorUtility.DisplayCancelableProgressBar("Cave library",$"{i+1}/21 {LibraryNames[i]}",i/21f))break;
            worker.LibraryRecipe(i);worker.Generate(false);
            if(worker.baked==null||worker.baked.vertexCount==0)throw new InvalidOperationException("Empty mesh: "+LibraryNames[i]);
            var asset=CreateInstance<CaveModuleAsset>();asset.editorData=worker.Snapshot();foreach(int f in LibraryFaces[i])asset.portMask|=1<<f;
            if((asset.portMask & ((1<<2)|(1<<3)))!=0)throw new InvalidOperationException("Unexpected vertical port");
            var path=folder+"/Auto_"+(i+1).ToString("00")+"_"+LibraryNames[i]+".asset";
            AssetDatabase.CreateAsset(asset,path);asset.mesh=worker.baked;asset.mesh.name="Cave Mesh";AssetDatabase.AddObjectToAsset(asset.mesh,asset);worker.baked=null;EditorUtility.SetDirty(asset);AssetDatabase.SaveAssets();done++;
        }}catch(Exception e){Debug.LogException(e);}finally{EditorUtility.ClearProgressBar();if(worker.baked!=null)DestroyImmediate(worker.baked);DestroyImmediate(worker);AssetDatabase.SaveAssets();AssetDatabase.Refresh();Repaint();Debug.Log($"[CaveLibrary21] Saved {done}/21 in {folder}");}
    }
    bool libraryBakeOnly;
}}
