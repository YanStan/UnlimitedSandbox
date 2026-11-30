using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace Unlimited.Caves {
public static class CaveDensityRotationAudit {
 static readonly Vector3Int[] D={Vector3Int.right,Vector3Int.left,Vector3Int.up,Vector3Int.down,new Vector3Int(0,0,1),new Vector3Int(0,0,-1)};
 const int N=51, Count=N*N*N;
 static short Read(byte[] b,int i)=>unchecked((short)(b[2*i]|(b[2*i+1]<<8)));
 static Vector3 Point(int i)=>new Vector3(i%N,(i/N)%N,i/(N*N));
 [MenuItem("Unlimited/Caves/Audit density rotations")]
 static void Run(){
 var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
 if(!world||world.meshes==null){Debug.LogError("[CaveDensity] No Underground Cave World or meshes");return;}
 var load=typeof(UndergroundCaveWorld).GetMethod("LoadBakedDensity",BindingFlags.Instance|BindingFlags.NonPublic);
 if(load==null){Debug.LogError("[CaveDensity] LoadBakedDensity missing; incompatible world version");return;}
 load.Invoke(world,null);
 var probe=new GameObject("Temporary density rotation audit");probe.hideFlags=HideFlags.HideAndDontSave;
 int passed=0,failed=0,skipped=0,checks=0,ownership=0;
 try {
 for(int s=0;s<world.meshes.Length;s++){
 var mesh=world.meshes[s];var asset=world.bakedDensity!=null&&s<world.bakedDensity.Length?world.bakedDensity[s]:null;var b=asset?asset.bytes:null;
 if(!mesh||b==null||b.Length!=Count*2){skipped++;Debug.LogWarning($"[CaveDensity] rotation slot={s} SKIP missing mesh or data");continue;}
 int air=-1,rock=-1,inner=-1;
 for(int i=0;i<Count;i++){short v=Read(b,i);if(v<0){if(air<0)air=i;var p=Point(i);if(inner<0&&p.x>0&&p.x<50&&p.y>0&&p.y<50&&p.z>0&&p.z<50)inner=i;}else if(v>0&&rock<0)rock=i;}
 if(air<0||rock<0){failed++;Debug.LogError($"[CaveDensity] rotation slot={s} FAIL missing air or rock");continue;}
 int errors=0,rotations=0,boundary=0;
 foreach(var f in D)foreach(var u in D){if(Vector3.Dot(f,u)!=0)continue;rotations++;var q=Quaternion.LookRotation(f,u);
 foreach(var cell in new[]{new Vector3Int(5,-1,8),new Vector3Int(-6,-3,-9)}){
 probe.transform.SetPositionAndRotation((Vector3)cell*50+Vector3.one*25-q*(Vector3.one*25),q);
 foreach(int i in new[]{air,rock,inner}){if(i<0)continue;checks++;var local=Point(i);var p=probe.transform.TransformPoint(local);var back=probe.transform.InverseTransformPoint(p);float expected=Read(b,i)/256f;
 if(!world.TryBakedDensity(mesh,back,out float actual)||Mathf.Abs(actual-expected)>0.00001f){errors++;if(errors<=3)Debug.LogError($"[CaveDensity] slot={s} rotation={rotations} local={local} back={back} expected={expected} actual={actual}");}
 UndergroundCaveWorld.CandidateAxis(p.x,out int x0,out int x1);
 UndergroundCaveWorld.CandidateAxis(p.y,out int y0,out int y1);
 UndergroundCaveWorld.CandidateAxis(p.z,out int z0,out int z1);
 if(cell.x<x0||cell.x>x1||cell.y<y0||cell.y>y1||cell.z<z0||cell.z>z1){boundary++;ownership++;errors++;}
 }
 }}
 if(errors==0&&rotations==24)passed++;else failed++;
 Debug.Log($"[CaveDensity] rotation slot={s} {(errors==0&&rotations==24?"PASS":"FAIL")}; rotations={rotations}; errors={errors}; cellOwnershipMismatch={boundary}; firstAir={Point(air)}; interiorAir={(inner>=0?Point(inner).ToString():"none")}");
 }
 }finally{UnityEngine.Object.DestroyImmediate(probe);}
 Debug.Log($"[CaveDensity] rotation SUMMARY passed={passed}; failed={failed}; skipped={skipped}; samples={checks}; cellOwnershipMismatch={ownership}");
 }
}
}
