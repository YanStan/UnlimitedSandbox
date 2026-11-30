using UnityEditor;
using UnityEngine;
namespace Unlimited.Caves {
public sealed class CaveDensityAudit : EditorWindow {
 UndergroundCaveWorld world; int selected; bool show; byte[] data; Mesh mesh; int air,rock,zero; Vector3 first; Vector2 scroll;
 const int N=51, Count=N*N*N;
 [MenuItem("Unlimited/Caves/Audit density library")]
 static void Open(){GetWindow<CaveDensityAudit>("Cave Density Audit");}
 void OnEnable(){SceneView.duringSceneGui+=Draw;}
 void OnDisable(){SceneView.duringSceneGui-=Draw;}
 static short Read(byte[] b,int i){return unchecked((short)(b[2*i]|(b[2*i+1]<<8)));}
 void OnGUI(){world=(UndergroundCaveWorld)EditorGUILayout.ObjectField("World",world,typeof(UndergroundCaveWorld),true);if(!world&&GUILayout.Button("Find world"))world=FindFirstObjectByType<UndergroundCaveWorld>();if(!world||world.meshes==null||world.meshes.Length==0)return;
 if(GUILayout.Button("Audit all modules")){int ok=0;for(int i=0;i<world.meshes.Length;i++)if(Audit(i,false))ok++;Debug.Log($"[CaveDensity] audit valid={ok}/{world.meshes.Length}");}
 string[] names=new string[world.meshes.Length];for(int i=0;i<names.Length;i++)names[i]=world.meshes[i]?world.meshes[i].name:"Missing mesh";selected=EditorGUILayout.Popup("Module",Mathf.Clamp(selected,0,names.Length-1),names);if(GUILayout.Button("Inspect selected")){Audit(selected,true);show=true;SceneView.RepaintAll();}show=EditorGUILayout.Toggle("Show local preview",show);EditorGUILayout.LabelField("Air / rock / zero",$"{air} / {rock} / {zero}");EditorGUILayout.LabelField("First air sample",first.ToString());EditorGUILayout.HelpBox("Preview is at world origin, in Scene View only. Cyan points = negative density; gray wire = original mesh. No scene objects are created.",MessageType.Info);if(mesh&&GUILayout.Button("Frame preview")){var sv=SceneView.lastActiveSceneView;if(sv)sv.Frame(new Bounds(Vector3.one*25,Vector3.one*55),false);} }
 bool Audit(int i,bool preview){var m=world.meshes[i];var a=world.bakedDensity;var t=a!=null&&i<a.Length?a[i]:null;var b=t?t.bytes:null;if(!m||b==null||b.Length!=Count*2){Debug.LogWarning($"[CaveDensity] audit slot={i}: missing mesh or invalid baked data");if(preview){mesh=null;data=null;air=rock=zero=0;}return false;}int na=0,nr=0,nz=0;Vector3 f=Vector3.zero;for(int j=0;j<Count;j++){short v=Read(b,j);if(v<0){if(na==0)f=new Vector3(j%N,(j/N)%N,j/(N*N));na++;}else if(v>0)nr++;else nz++;}Debug.Log($"[CaveDensity] audit slot={i}; mesh={m.name}; air={na}; rock={nr}; zero={nz}; firstAir={f}; bounds={m.bounds}; asset={AssetDatabase.GetAssetPath(t)}");if(preview){mesh=m;data=b;air=na;rock=nr;zero=nz;first=f;}return na>0&&nr>0;}
 void Draw(SceneView view){if(!show||!mesh||data==null)return;var old=Handles.color;Handles.color=Color.gray;if(mesh.isReadable){var v=mesh.vertices;var tris=mesh.triangles;for(int i=0;i+2<tris.Length;i+=3){Handles.DrawLine(v[tris[i]],v[tris[i+1]]);Handles.DrawLine(v[tris[i+1]],v[tris[i+2]]);Handles.DrawLine(v[tris[i+2]],v[tris[i]]);}}Handles.color=Color.cyan;for(int z=0;z<N;z+=2)for(int y=0;y<N;y+=2)for(int x=0;x<N;x+=2)if(Read(data,x+N*(y+N*z))<0)Handles.DotHandleCap(0,new Vector3(x,y,z),Quaternion.identity,.22f,EventType.Repaint);Handles.color=old;}
}
}
