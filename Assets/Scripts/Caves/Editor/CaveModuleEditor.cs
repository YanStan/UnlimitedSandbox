using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Caves.Editor
{
    public sealed partial class CaveModuleEditor : EditorWindow
    {
        [System.Serializable] class Tunnel { public bool expanded; public int face = -1; public Vector3 a, b; public float radius = 4; public bool openStart, openEnd; public bool safeRampPort; public List<Vector3> points = new List<Vector3>(); public List<float> widths = new List<float>(); }
        [SerializeField] List<Tunnel> tunnels = new List<Tunnel>();
        [SerializeField] Vector3 center = new Vector3(25,25,25), radii = new Vector3(13,10,15);
        [System.Serializable] class Volume { public bool expanded; public Vector3 center = new Vector3(25,25,25); public Vector3 radii = new Vector3(5,5,5); }
        [SerializeField] List<Volume> halls = new List<Volume>(), rocks = new List<Volume>();
        [SerializeField] float noise = 0.7f, detail = 0.15f;
        Vector2 scroll;
        [SerializeField] bool centralExpanded, portsExpanded, surfaceExpanded;
        bool Fold(bool value,string label){bool changed=GUI.changed; bool next=EditorGUILayout.Foldout(value,label,true); GUI.changed=changed; return next;}
        void SetExpanded(bool value){centralExpanded=portsExpanded=surfaceExpanded=value;foreach(var t in tunnels)t.expanded=value;foreach(var v in halls)v.expanded=value;foreach(var v in rocks)v.expanded=value;Repaint();}
        [SerializeField] bool initialized, autoGenerate;
        [SerializeField] bool mainHall = true;
        [SerializeField] bool walkableFloor;
        [SerializeField] int selectedKind = -1, selectedIndex = -1;
        double rebuildAt = -1;
        void Dirty(){ if(autoGenerate) rebuildAt=EditorApplication.timeSinceStartup+.6; SceneView.RepaintAll(); }
        void Tick(){if(rebuildAt<0 || EditorApplication.timeSinceStartup<rebuildAt || GUIUtility.hotControl!=0 || EditorApplication.isPlayingOrWillChangePlaymode)return;rebuildAt=-1;Generate(false);}
        void ClearPreview(){foreach(var name in new[]{"Cave Module Preview","Cave Seam Test"}){var go=GameObject.Find(name);if(go!=null)Undo.DestroyObjectImmediate(go);}baked=null;}
        void ClearAll(){tunnels.Clear();halls.Clear();rocks.Clear();mainHall=false;selectedKind=-1;selectedIndex=-1;rebuildAt=-1;ClearPreview();SceneView.RepaintAll();}
        void DeleteSelected(){if(selectedKind==0 && selectedIndex>=0 && selectedIndex<tunnels.Count)tunnels.RemoveAt(selectedIndex);else if(selectedKind==1 && selectedIndex>=0 && selectedIndex<halls.Count)halls.RemoveAt(selectedIndex);else if(selectedKind==2 && selectedIndex>=0 && selectedIndex<rocks.Count)rocks.RemoveAt(selectedIndex);else if(selectedKind==3)mainHall=false;selectedKind=-1;selectedIndex=-1;Dirty();}
        void SelectElement(int kind,int index){selectedKind=kind;selectedIndex=index;SceneView.RepaintAll();}
        void AddFree(){var t=new Tunnel{expanded=true,face=-1,a=new Vector3(15,25,25),b=new Vector3(35,25,25)};Ensure(t);tunnels.Add(t);SelectElement(0,tunnels.Count-1);}

        const int FixedResolution = 64;
        [SerializeField] int resolution = 64;
        [SerializeField] Mesh baked;
        static readonly Vector3[] directions = {Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back};
        static readonly string[] names = {"+X","-X","+Y","-Y","+Z","-Z"};
        const float PortRadius = 3f;
        [MenuItem("Unlimited/Caves/Module Editor")] static void Open() => GetWindow<CaveModuleEditor>("Cave Module");
        void OnEnable(){ SceneView.duringSceneGui += DrawScene; EditorApplication.update += Tick; if(!initialized){initialized=true;ResetExample();} }
        void OnDisable(){ SceneView.duringSceneGui -= DrawScene; EditorApplication.update -= Tick; }
        void ResetExample(){ walkableFloor=false; mainHall=true; selectedKind=-1;selectedIndex=-1; tunnels.Clear(); halls.Clear(); rocks.Clear(); Add(0); Add(1); Add(4); Add(2); }
        void Add(int f){ if(tunnels.Exists(t=>t.face==f)) return; var d=directions[f]; tunnels.Add(new Tunnel{face=f,a=center+d*7,b=Port(f)-d*9}); }
        static Vector3 Port(int f)=>Vector3.one*25+directions[f]*25;
        void OnGUI(){
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("50 m module / fixed 6 m diameter ports",EditorStyles.boldLabel);
            DrawLibrary();
            if(GUILayout.Button("Generate 21 module library")){EditorApplication.delayCall+=GenerateLibrary21;GUIUtility.ExitGUI();}
            if(GUILayout.Button("Reset Scene View camera")) EnterScene();
            if(GUILayout.Button("Create / reset Game fly camera")) CreateCamera();
            if(meshOnly){EditorGUILayout.HelpBox("Imported mesh: original editable splines are unavailable. Save Module preserves this mesh. New Module starts an editable draft.",MessageType.Warning); EditorGUILayout.EndScrollView(); return;}
            if(GUILayout.Button("Clear All")){ClearAll();GUIUtility.ExitGUI();}
            autoGenerate=EditorGUILayout.Toggle("Auto Generate",autoGenerate);
            if(GUILayout.Button("Add Tunnel")){AddFree();Dirty();}
            if(GUILayout.Button("Add Hall")){halls.Add(new Volume{expanded=true});SelectElement(1,halls.Count-1);Dirty();}
            if(GUILayout.Button("Delete Selected")){DeleteSelected();GUIUtility.ExitGUI();}
            bool priorChanged=GUI.changed; EditorGUILayout.BeginHorizontal(); if(GUILayout.Button("Collapse All"))SetExpanded(false); if(GUILayout.Button("Expand All"))SetExpanded(true); EditorGUILayout.EndHorizontal(); GUI.changed=priorChanged;
            mainHall=EditorGUILayout.Toggle("Central hall",mainHall);
            if(mainHall)centralExpanded=Fold(centralExpanded,"Central hall settings");
            if(mainHall && centralExpanded){if(GUILayout.Toggle(selectedKind==3,"Select central hall","Button"))SelectElement(3,0);center=EditorGUILayout.Vector3Field("Hall center",center); radii=EditorGUILayout.Vector3Field("Hall radii",radii);}

            center=Clamp(center,5,45); radii=Clamp(radii,2,22);
            surfaceExpanded=Fold(surfaceExpanded,"Surface settings"); if(surfaceExpanded){noise=EditorGUILayout.Slider("Wall roughness",noise,0,2); detail=EditorGUILayout.Slider("Fine detail",detail,0,0.8f); resolution=FixedResolution; EditorGUILayout.LabelField("Fixed seam grid", "64 cells");}
            portsExpanded=Fold(portsExpanded,"Standard ports"); if(portsExpanded)for(int f=0;f<6;f++){ bool old=tunnels.Exists(t=>t.face==f); bool next=EditorGUILayout.Toggle("Add Port "+names[f],old); if(next&&!old)Add(f); if(!next&&old)tunnels.RemoveAll(t=>t.face==f); }
            foreach(var t in tunnels){
                Ensure(t); int ti=tunnels.IndexOf(t); t.expanded=Fold(t.expanded,"Tunnel "+ti+(t.face<0?" (free)":" "+names[t.face])+" / "+t.points.Count+" points"); if(!t.expanded)continue; EditorGUI.indentLevel++; if(GUILayout.Toggle(selectedKind==0 && selectedIndex==ti,"Select Tunnel "+ti+(t.face<0?" (free)":" "+names[t.face]),"Button"))SelectElement(0,ti);
                t.radius=EditorGUILayout.Slider("Start radius",t.radius,2,10);
                t.openStart=EditorGUILayout.Toggle("Open Start",t.openStart);
                if(t.face<0)t.openEnd=EditorGUILayout.Toggle("Open End",t.openEnd);else EditorGUILayout.LabelField("End", "Open (fixed port)");
                for(int i=0;i<t.points.Count;i++){ EditorGUILayout.BeginHorizontal(); t.points[i]=Clamp(EditorGUILayout.Vector3Field("Point "+i,t.points[i]),4,46); if(GUILayout.Button("-",GUILayout.Width(25)) && t.points.Count>2){t.points.RemoveAt(i);t.widths.RemoveAt(i);EditorGUILayout.EndHorizontal();break;} EditorGUILayout.EndHorizontal(); t.widths[i]=EditorGUILayout.Slider("Radius",t.widths[i],1,12); }
                if(GUILayout.Button("Add control point")){int i=t.points.Count-1; t.points.Add((t.face<0?Clamp(t.points[i]+(t.points[i]-t.points[Mathf.Max(0,i-1)]).normalized*5,4,46):Vector3.Lerp(t.points[i],Port(t.face)-directions[t.face]*5,0.5f)));t.widths.Add(t.widths[i]);}
                EditorGUI.indentLevel--;
            }
            DrawVolumes(halls,"Hall"); DrawVolumes(rocks,"Rock / column");
            if(GUILayout.Button("Add stalactite")) rocks.Add(new Volume{center=center+Vector3.up*(radii.y-2),radii=new Vector3(1.2f,4,1.2f)});
            if(GUILayout.Button("Add stalagmite")) rocks.Add(new Volume{center=center-Vector3.up*(radii.y-2),radii=new Vector3(1.5f,4,1.5f)});
            if(GUILayout.Button("Add column")) rocks.Add(new Volume{center=center+Vector3.right*5,radii=new Vector3(2,radii.y+2,2)});
            if(GUILayout.Button("Reset example"))ResetExample();
            if(GUILayout.Button("Generate preview mesh")) Generate();


            if(GUILayout.Button("Test adjacent module")) TestNeighbor();
            EditorGUILayout.EndScrollView();
            if(GUI.changed)Dirty();
        }
        [System.Serializable] class ModuleData {
            public bool walkableFloor; public bool mainHall; public Vector3 center,radii; public float noise,detail;
            public List<Tunnel> tunnels; public List<Volume> halls,rocks;
        }
        [SerializeField] bool meshOnly;
        [SerializeField] int importedPorts;
        [SerializeField] CaveModuleAsset currentModule;
        [SerializeField] CaveModuleAsset librarySelection;
        string Snapshot(){foreach(var t in tunnels)Ensure(t);return JsonUtility.ToJson(new ModuleData{walkableFloor=walkableFloor,mainHall=mainHall,center=center,radii=radii,noise=noise,detail=detail,tunnels=tunnels,halls=halls,rocks=rocks});}
        void Restore(CaveModuleAsset asset){
            var path=AssetDatabase.GetAssetPath(asset);
            try {
                if(string.IsNullOrEmpty(asset.editorData) && asset.mesh!=null){LoadMeshOnly(asset.mesh,asset,asset.portMask);return;}
                var d=string.IsNullOrEmpty(asset.editorData)?null:JsonUtility.FromJson<ModuleData>(asset.editorData);
                if(d==null || d.tunnels==null || d.halls==null || d.rocks==null || asset.mesh==null || asset.mesh.vertexCount==0)
                    throw new System.InvalidOperationException("Missing editable data or saved mesh: "+path);
                var mesh=Instantiate(asset.mesh); mesh.name="CaveModulePreview";
                Undo.RecordObject(this,"Load cave module");
                meshOnly=false; walkableFloor=d.walkableFloor; mainHall=d.mainHall;center=d.center;radii=d.radii;noise=d.noise;detail=d.detail;tunnels=d.tunnels;halls=d.halls;rocks=d.rocks;
                selectedKind=selectedIndex=-1;currentModule=librarySelection=asset;initialized=true;rebuildAt=-1;
                ClearPreview(); baked=mesh; ShowMesh(mesh);
                SetExpanded(true); EditorUtility.SetDirty(this); Repaint(); SceneView.RepaintAll();
                Debug.Log($"[CaveModule] LOAD OK: {path}; tunnels={tunnels.Count}, halls={halls.Count}, centralHall={mainHall}, vertices={mesh.vertexCount}, ports={asset.portMask}");
            } catch(System.Exception e){Debug.LogException(e);EditorUtility.DisplayDialog("Load failed",e.Message,"OK");}
        }
        void RequestLoad(){
            var path=EditorUtility.OpenFilePanel("Load cave module",Application.dataPath,"asset");
            if(string.IsNullOrEmpty(path))return;
            path=path.Replace('\\','/');var root=Application.dataPath.Replace('\\','/');
            if(!path.StartsWith(root+"/",System.StringComparison.OrdinalIgnoreCase)){EditorUtility.DisplayDialog("Load failed","Select an asset inside this project's Assets folder.","OK");return;}
            var relative="Assets"+path.Substring(root.Length);
            var target=AssetDatabase.LoadAssetAtPath<CaveModuleAsset>(relative);
            if(target==null){var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(relative);if(mesh==null){EditorUtility.DisplayDialog("Load failed","Not a cave module or mesh.","OK");return;}if(ConfirmReplace())LoadMeshOnly(mesh,null,DetectPorts(mesh));return;}
            if(target.mesh==null){EditorUtility.DisplayDialog("Load failed","The selected module has no mesh.","OK");return;}
            if(ConfirmReplace())Restore(target);else Debug.Log("[CaveModule] Load cancelled: "+relative);
        }
        int DetectPorts(Mesh mesh){int mask=0;foreach(var v in mesh.vertices)for(int f=0;f<6;f++){var delta=v-Port(f);float axial=Vector3.Dot(delta,directions[f]);if(Mathf.Abs(axial)<0.001f && Mathf.Abs((delta-directions[f]*axial).magnitude-PortRadius)<0.25f)mask|=1<<f;}return mask;}
        void LoadMeshOnly(Mesh source,CaveModuleAsset asset,int ports){var mesh=Instantiate(source);ClearAll();meshOnly=true;importedPorts=ports;currentModule=librarySelection=asset;baked=mesh;ShowMesh(mesh);Repaint();SceneView.RepaintAll();Debug.Log("[CaveModule] Imported mesh only; editable source unavailable. Ports: "+ports);}
        void ShowMesh(Mesh mesh){
            var go=new GameObject("Cave Module Preview");Undo.RegisterCreatedObjectUndo(go,"Load cave preview");
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();
            var shader=Shader.Find("Unlimited/Cave Preview Double Sided") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard");
            if(shader!=null){var mat=new Material(shader);if(mat.HasProperty("_Cull"))mat.SetFloat("_Cull",0);renderer.sharedMaterial=mat;}
            go.AddComponent<MeshCollider>().sharedMesh=mesh;
            SceneVisibilityManager.instance.Show(go,true);Selection.activeGameObject=go;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
        }
        bool HasGeometry()=>mainHall || halls.Count>0 || tunnels.Count>0 || rocks.Count>0;
        string Content(string json){if(string.IsNullOrEmpty(json))return "";var d=JsonUtility.FromJson<ModuleData>(json);if(d==null)return json;if(d.tunnels!=null)foreach(var t in d.tunnels)t.expanded=false;if(d.halls!=null)foreach(var v in d.halls)v.expanded=false;if(d.rocks!=null)foreach(var v in d.rocks)v.expanded=false;return JsonUtility.ToJson(d);}
        bool IsDirty()=>meshOnly?(currentModule==null || currentModule.portMask!=importedPorts):currentModule==null?HasGeometry():Content(Snapshot())!=Content(currentModule.editorData);
        bool ConfirmReplace(){if(!IsDirty())return true;int choice=EditorUtility.DisplayDialogComplex("Unsaved changes","Save changes before replacing this draft?","Save","Cancel","Discard");return choice==0?SaveModule(false):choice==2;}
        bool SaveModule(bool copy){
            if(!meshOnly && !HasGeometry()){EditorUtility.DisplayDialog("Empty module","Add geometry before saving.","OK");return false;}
            string path=null;
            if(copy || currentModule==null){path=EditorUtility.SaveFilePanelInProject("Save cave module","CaveModule","asset","Choose a location for the module.");if(string.IsNullOrEmpty(path))return false;if(AssetDatabase.LoadMainAssetAtPath(path)!=null){EditorUtility.DisplayDialog("File exists","Choose a new filename or load that module first.","OK");return false;}}
            if(!meshOnly)Generate(false);if(baked==null || baked.vertexCount==0){EditorUtility.DisplayDialog("Empty mesh","No geometry was generated.","OK");return false;}
            var asset=path!=null?ScriptableObject.CreateInstance<CaveModuleAsset>():currentModule;
            if(path!=null)AssetDatabase.CreateAsset(asset,path);
            if(asset.mesh==null){asset.mesh=new Mesh{name="Cave Mesh"};AssetDatabase.AddObjectToAsset(asset.mesh,asset);}
            string savedMeshName=asset.mesh.name;
            EditorUtility.CopySerialized(baked,asset.mesh);asset.mesh.name=savedMeshName.StartsWith("Expansion_",System.StringComparison.Ordinal)?savedMeshName:"Cave Mesh";
            asset.editorData=meshOnly?"":Snapshot();asset.portMask=meshOnly?importedPorts:0;if(!meshOnly)foreach(var t in tunnels)if(t.face>=0 && t.face<6)asset.portMask|=1<<t.face;
            EditorUtility.SetDirty(asset.mesh);EditorUtility.SetDirty(asset);AssetDatabase.SaveAssets();string savedPath=AssetDatabase.GetAssetPath(asset);AssetDatabase.ImportAsset(savedPath,ImportAssetOptions.ForceSynchronousImport);currentModule=librarySelection=AssetDatabase.LoadAssetAtPath<CaveModuleAsset>(savedPath);if(currentModule==null || currentModule.mesh==null || (!meshOnly && string.IsNullOrEmpty(currentModule.editorData))){Debug.LogError("[CaveModule] Cannot reload saved asset: "+savedPath);return false;}Debug.Log("[CaveModule] Saved "+savedPath);return true;
        }
        void DrawLibrary(){
            EditorGUILayout.LabelField("Module Library",EditorStyles.boldLabel);
            if(meshOnly)for(int f=0;f<6;f++){bool enabled=(importedPorts&(1<<f))!=0;if(EditorGUILayout.Toggle("Imported port "+names[f],enabled))importedPorts|=1<<f;else importedPorts&=~(1<<f);}
            EditorGUILayout.LabelField("Current",(currentModule!=null?currentModule.name:"New draft")+(IsDirty()?" *":""));
            var assets=new List<CaveModuleAsset>();var labels=new List<string>();
            foreach(var guid in AssetDatabase.FindAssets("t:CaveModuleAsset")){var a=AssetDatabase.LoadAssetAtPath<CaveModuleAsset>(AssetDatabase.GUIDToAssetPath(guid));if(a==null)continue;assets.Add(a);labels.Add(AssetDatabase.GetAssetPath(a));}
            if(assets.Count>0){int old=assets.IndexOf(librarySelection);labels.Insert(0,"Select module...");int next=EditorGUILayout.Popup("Saved modules",old+1,labels.ToArray());if(next!=old+1)librarySelection=next==0?null:assets[next-1];}else EditorGUILayout.HelpBox("No indexed modules. Use the asset field below to select a saved module directly.",MessageType.Info);
            librarySelection=(CaveModuleAsset)EditorGUILayout.ObjectField("Module asset",librarySelection,typeof(CaveModuleAsset),false);
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("Save Module")){SaveModule(false);GUIUtility.ExitGUI();}
            if(GUILayout.Button("Duplicate Module")){SaveModule(true);GUIUtility.ExitGUI();}
            EditorGUILayout.EndHorizontal();EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("Load Module")){EditorApplication.delayCall+=()=>{if(this!=null)RequestLoad();};GUIUtility.ExitGUI();}
            if(GUILayout.Button("Load Selected")){var target=librarySelection;EditorApplication.delayCall+=()=>{if(this!=null && target!=null && ConfirmReplace())Restore(target);};GUIUtility.ExitGUI();}
            if(GUILayout.Button("New Module")){if(ConfirmReplace()){Undo.RecordObject(this,"New cave module");ClearAll();meshOnly=false;currentModule=null;}GUIUtility.ExitGUI();}
            EditorGUILayout.EndHorizontal();
        }
        [MenuItem("Unlimited/Caves/Reset preview cameras")] static void ResetPreviewCameras(){var window=GetWindow<CaveModuleEditor>();window.CreateCamera();window.EnterScene();}
        void EnterScene(){
            var view=SceneView.lastActiveSceneView;
            if(view==null) view=EditorWindow.GetWindow<SceneView>();
            view.in2DMode=false; view.orthographic=false;
            var position=Unlimited.Caves.CaveFlyCamera.SpawnPosition;
            var rotation=Unlimited.Caves.CaveFlyCamera.SpawnRotation;
            view.LookAtDirect(Vector3.one*25f,rotation,70f);
            // Correct the pivot using the actual SceneView camera distance.
            view.pivot=position+rotation*Vector3.forward*view.cameraDistance;
            view.Repaint();
            view.cameraMode=SceneView.GetBuiltinCameraMode(DrawCameraMode.Textured);
            view.sceneLighting=false;
            var preview=GameObject.Find("Cave Module Preview");
            if(preview!=null) SceneVisibilityManager.instance.Show(preview,true);
            view.Focus(); view.Repaint();
        }
        void CreateCamera(){
            var go=GameObject.Find("Cave Fly Camera");
            if(go==null) foreach(var existing in Object.FindObjectsByType<Unlimited.Caves.CaveFlyCamera>(FindObjectsInactive.Include,FindObjectsSortMode.None)) if(existing.gameObject.name=="Cave Fly Camera"){go=existing.gameObject;break;}
            if(go==null){go=new GameObject("Cave Fly Camera"); Undo.RegisterCreatedObjectUndo(go,"Create cave camera");}
            Undo.RecordObject(go.transform,"Reset cave camera pose");
            go.transform.SetPositionAndRotation(Unlimited.Caves.CaveFlyCamera.SpawnPosition,Unlimited.Caves.CaveFlyCamera.SpawnRotation);
            var cam=go.GetComponent<Camera>(); if(cam==null)cam=go.AddComponent<Camera>();
            cam.nearClipPlane=.05f; cam.farClipPlane=200f; cam.depth=100; cam.enabled=true; go.SetActive(true);
            cam.targetDisplay=0; cam.targetTexture=null; cam.cullingMask=~0;
            foreach(var other in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) if(other!=cam && other.gameObject.scene==go.scene){Undo.RecordObject(other,"Disable competing preview camera");other.enabled=false;}
            var fly=go.GetComponent<Unlimited.Caves.CaveFlyCamera>(); if(fly==null)fly=go.AddComponent<Unlimited.Caves.CaveFlyCamera>(); fly.enabled=true; fly.ResetPose();
            EditorUtility.SetDirty(go.transform);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject=go;
        }
        static Vector3 Clamp(Vector3 v,float lo,float hi)=>new Vector3(Mathf.Clamp(v.x,lo,hi),Mathf.Clamp(v.y,lo,hi),Mathf.Clamp(v.z,lo,hi));
        void Ensure(Tunnel t){if(t.points==null)t.points=new List<Vector3>();if(t.widths==null)t.widths=new List<float>();if(t.points.Count==0){t.points.Add(t.a);t.points.Add(t.b);}while(t.widths.Count<t.points.Count)t.widths.Add(t.radius);}
        void DrawVolumes(List<Volume> list,string label){for(int i=0;i<list.Count;i++){var v=list[i];int kind=list==halls?1:2;v.expanded=Fold(v.expanded,label+" "+i);if(!v.expanded)continue;EditorGUI.indentLevel++;if(GUILayout.Toggle(selectedKind==kind && selectedIndex==i,"Select "+label+" "+i,"Button"))SelectElement(kind,i);v.center=Clamp(EditorGUILayout.Vector3Field(label+" center",v.center),4,46);v.radii=Clamp(EditorGUILayout.Vector3Field(label+" radii",v.radii),0.5f,24);if(GUILayout.Button("Remove "+label+" "+i)){list.RemoveAt(i);EditorGUI.indentLevel--;break;}EditorGUI.indentLevel--;}if(list!=halls && GUILayout.Button("Add "+label))list.Add(new Volume());}
        // Both vertical faces use the same world-local rising tangent.
        // Its Y component is one, so four metres of height require eight metres of run.
        static bool RampPort(Tunnel t)=>t.safeRampPort && (t.face==2 || t.face==3);
        static Vector3 RampAxis(Tunnel t)=>new Vector3(2,1,0)*(t.face==2?1:-1);
        static float RampBoundary(Vector3 p,Tunnel t){
            var delta=p-Port(t.face); var axis=RampAxis(t).normalized;
            return (delta-axis*Vector3.Dot(delta,axis)).magnitude-PortRadius;
        }
        void Nodes(Tunnel t,out List<Vector3> p,out List<float> r){Ensure(t);p=new List<Vector3>(t.points);r=new List<float>(t.widths);if(t.face>=0){p.Add(RampPort(t)?Port(t.face)-RampAxis(t)*4:Port(t.face)-directions[t.face]*4);r.Add(PortRadius);}}
        static Vector3 Curve(List<Vector3> p,int i,float u){var a=p[Mathf.Max(0,i-1)];var b=p[i];var c=p[i+1];var d=p[Mathf.Min(p.Count-1,i+2)];return Clamp(0.5f*((2*b)+(-a+c)*u+(2*a-5*b+4*c-d)*u*u+(-a+3*b-3*c+d)*u*u*u),4,46);}
        void DrawScene(SceneView view){if(meshOnly || Event.current.alt || Event.current.button==1 || Event.current.button==2 || Tools.viewToolActive)return;Handles.color=Color.gray;Handles.DrawWireCube(Vector3.one*25,Vector3.one*50);EditorGUI.BeginChangeCheck();if(mainHall && selectedKind==3)center=Clamp(Handles.PositionHandle(center,Quaternion.identity),5,45);foreach(var list in new[]{halls,rocks})foreach(var v in list){Handles.color=list==halls?Color.yellow:Color.magenta;if(selectedKind==(list==halls?1:2) && selectedIndex==list.IndexOf(v))v.center=Clamp(Handles.PositionHandle(v.center,Quaternion.identity),4,46);Handles.DrawWireDisc(v.center,Vector3.up,v.radii.x);}foreach(var t in tunnels){Ensure(t);Handles.color=Color.cyan;if(selectedKind==0 && selectedIndex==tunnels.IndexOf(t))for(int i=0;i<t.points.Count;i++)t.points[i]=Clamp(Handles.PositionHandle(t.points[i],Quaternion.identity),4,46);Nodes(t,out var p,out var r);for(int i=0;i<p.Count-1;i++){var prev=p[i];for(int j=1;j<=12;j++){var next=Curve(p,i,j/12f);Handles.DrawLine(prev,next);prev=next;}}if(t.face>=0){Handles.DrawLine(p[p.Count-1],Port(t.face));Handles.DrawWireDisc(Port(t.face),directions[t.face],PortRadius);}}if(EditorGUI.EndChangeCheck()){Repaint();Dirty();}}
        static float Ellipsoid(Vector3 p,Vector3 c,Vector3 r){var q=p-c;return (new Vector3(q.x/r.x,q.y/r.y,q.z/r.z).magnitude-1)*Mathf.Min(r.x,Mathf.Min(r.y,r.z));}
        void TestNeighbor(){if(baked==null){Debug.LogWarning("Generate preview first");return;}int f=tunnels.Exists(t=>t.face==0)?0:tunnels.Find(t=>t.face>=0)?.face??-1;if(f<0)return;var src=GameObject.Find("Cave Module Preview");if(src==null)return;var old=GameObject.Find("Cave Seam Test");if(old!=null)Undo.DestroyObjectImmediate(old);var go=Instantiate(src);go.name="Cave Seam Test";var axis=Mathf.Abs(directions[f].y)>0.5f?Vector3.right:Vector3.up;go.transform.rotation=Quaternion.AngleAxis(180,axis);go.transform.position=Port(f)-go.transform.rotation*Port(f);Undo.RegisterCreatedObjectUndo(go,"Cave seam test");Debug.Log("[CaveModule] Adjacent rotated copy created; inspect seam visually. Fixed sampling does not guarantee identical triangulation under rotation.");}
        struct Opening { public Vector3 center, outward; public float radius; }
        struct Segment {public Vector3 a,b; public float ra,rb; public float Distance(Vector3 p){var d=b-a;float u=Mathf.Clamp01(Vector3.Dot(p-a,d)/Mathf.Max(d.sqrMagnitude,0.00001f));return Vector3.Distance(p,a+d*u)-Mathf.Lerp(ra,rb,u);} }
        float Field(Vector3 p,List<Segment> segments){ var original=p; if(walkableFloor){
            float e=Mathf.Min(Mathf.Min(p.x,50-p.x),Mathf.Min(p.z,50-p.z));
            float w=Mathf.SmoothStep(0,1,Mathf.Clamp01((e-5f)/7f));
            float h=Mathf.SmoothStep(0,1,Mathf.Clamp01((original.y-22f)/4f));
            float ridge=1f-2f*Mathf.Abs(Mathf.Sin(original.y*.39f+original.x*.16f-original.z*.12f));
            p.x+=w*(2.4f*Mathf.Sin(original.z*.21f+original.y*.28f)+h*1.35f*ridge);
            p.z+=w*(2.2f*Mathf.Sin(original.x*.24f-original.y*.31f)+h*1.2f*(1f-2f*Mathf.Abs(Mathf.Sin(original.y*.47f-original.x*.19f))));
            p.y+=w*h*(2.3f*Mathf.Sin(original.x*.24f+original.z*.21f)+1.1f*Mathf.Sin(original.z*.53f-original.x*.36f));
        } float d=mainHall?Ellipsoid(p,center,radii):100f; foreach(var h in halls)d=Mathf.Min(d,Ellipsoid(p,h.center,h.radii)); foreach(var s in segments)d=Mathf.Min(d,s.Distance(p)); foreach(var rock in rocks)d=Mathf.Max(d,-Ellipsoid(p,rock.center,rock.radii)); p=original; float edge=Mathf.Min(Mathf.Min(p.x,50-p.x),Mathf.Min(Mathf.Min(p.y,50-p.y),Mathf.Min(p.z,50-p.z))); float n=(Mathf.Sin(p.x*.72f+Mathf.Sin(p.z*.43f))*Mathf.Sin(p.y*.61f)+.35f*Mathf.Sin(p.z*1.7f+p.x*.9f)); d+=noise*n+detail*Mathf.Sin(p.x*3.1f+p.z)*Mathf.Sin(p.y*2.7f)*Mathf.Sin(p.z*3.3f); if(walkableFloor){float wave=.32f*Mathf.Sin(p.x*.19f)*Mathf.Sin(p.z*.17f); float blend=Mathf.SmoothStep(0,1,Mathf.Clamp01((edge-4f)/7f)); d=Mathf.Max(d,22f+wave*blend-p.y);} float boundary=10; foreach(var t in tunnels){if(t.face<0)continue;var axis=directions[t.face];var delta=p-Port(t.face);float axial=Vector3.Dot(delta,axis);if(axial>=-5)boundary=Mathf.Min(boundary,RampPort(t)?RampBoundary(p,t):(delta-axis*axial).magnitude-PortRadius);} return Mathf.Lerp(boundary,d,Mathf.SmoothStep(0,1,Mathf.Clamp01(edge/4))); }
        static readonly int[,] tetra={{0,5,1,6},{0,1,2,6},{0,2,3,6},{0,3,7,6},{0,7,4,6},{0,4,5,6}};
        static readonly Vector3Int[] corners={new Vector3Int(0,0,0),new Vector3Int(1,0,0),new Vector3Int(1,1,0),new Vector3Int(0,1,0),new Vector3Int(0,0,1),new Vector3Int(1,0,1),new Vector3Int(1,1,1),new Vector3Int(0,1,1)};
        void Generate(bool focus=true){rebuildAt=-1;if(!mainHall && halls.Count==0 && tunnels.Count==0){ClearPreview();return;}var oldTest=libraryBakeOnly?null:GameObject.Find("Cave Seam Test");if(oldTest!=null)Undo.DestroyObjectImmediate(oldTest);resolution=FixedResolution;var seg=new List<Segment>(); var openings=new List<Opening>(); foreach(var t in tunnels){Nodes(t,out var p,out var r);
                if(t.openStart && (p[0]-p[1]).sqrMagnitude>0.0001f)openings.Add(new Opening{center=p[0],outward=(p[0]-p[1]).normalized,radius=r[0]});
                int last=p.Count-1;
                if(t.face<0 && t.openEnd && (p[last]-p[last-1]).sqrMagnitude>0.0001f)openings.Add(new Opening{center=p[last],outward=(p[last]-p[last-1]).normalized,radius=r[last]});
                for(int k=0;k<p.Count-1;k++){var prev=p[k];float radius=r[k];for(int i=1;i<=12;i++){float u=i/12f;var next=Curve(p,k,u);float nr=Mathf.Lerp(r[k],r[k+1],u);seg.Add(new Segment{a=prev,b=next,ra=radius,rb=nr});prev=next;radius=nr;}}if(t.face>=0)seg.Add(new Segment{a=p[p.Count-1],b=Port(t.face)+(RampPort(t)?RampAxis(t):directions[t.face])*2,ra=PortRadius,rb=PortRadius});}
            int n=resolution,m=n+1;float step=50f/n;var field=new float[m*m*m];int Id(int x,int y,int z)=>x+m*(y+m*z);var verts=new List<Vector3>();var tris=new List<int>();var lookup=new Dictionary<Vector3Int,int>();
            int Vertex(Vector3 p){var k=Vector3Int.RoundToInt(p*100000);if(!lookup.TryGetValue(k,out int i)){i=verts.Count;lookup.Add(k,i);verts.Add(p);}return i;}
            void Emit(Vector3 a,Vector3 b,Vector3 c,Vector3 inward){if(Vector3.Dot(Vector3.Cross(b-a,c-a),inward)<0){var tmp=b;b=c;c=tmp;}int ia=Vertex(a),ib=Vertex(b),ic=Vertex(c);if(ia==ib||ib==ic||ic==ia)return;tris.Add(ia);tris.Add(ib);tris.Add(ic);}
            void Tri(Vector3 a,Vector3 b,Vector3 c,Vector3 inward){
                if(openings.Count==0){Emit(a,b,c,inward);return;}
                var polygon=new List<Vector3>(3){a,b,c};
                foreach(var opening in openings){
                    float reach=opening.radius+noise*1.35f+detail+step*2;
                    // Limit the cut to the local endpoint neighborhood.
                    if((a-opening.center).sqrMagnitude>reach*reach && (b-opening.center).sqrMagnitude>reach*reach && (c-opening.center).sqrMagnitude>reach*reach)continue;
                    var clipped=new List<Vector3>(polygon.Count+1);
                    for(int i=0;i<polygon.Count;i++){
                        var u=polygon[i];var v=polygon[(i+1)%polygon.Count];
                        float du=Vector3.Dot(u-opening.center,opening.outward),dv=Vector3.Dot(v-opening.center,opening.outward);
                        if(du<=0)clipped.Add(u);
                        if((du<0 && dv>0)||(du>0 && dv<0))clipped.Add(Vector3.Lerp(u,v,du/(du-dv)));
                    }
                    polygon=clipped;if(polygon.Count<3)return;
                }
                for(int i=1;i+1<polygon.Count;i++)Emit(polygon[0],polygon[i],polygon[i+1],inward);
            }
            try{for(int z=0;z<m;z++){EditorUtility.DisplayProgressBar("Cave module","Sampling",.6f*z/m);for(int y=0;y<m;y++)for(int x=0;x<m;x++)field[Id(x,y,z)]=Field(new Vector3(x,y,z)*step,seg);}
            var pos=new Vector3[8];var val=new float[8];var inside=new int[4];var outside=new int[4];Vector3 Cross(int a,int b)=>Vector3.Lerp(pos[a],pos[b],val[a]/(val[a]-val[b]));
            for(int z=0;z<n;z++){EditorUtility.DisplayProgressBar("Cave module","Meshing",.6f+.4f*z/n);for(int y=0;y<n;y++)for(int x=0;x<n;x++){int count=0;for(int j=0;j<8;j++){var c=corners[j]+new Vector3Int(x,y,z);pos[j]=(Vector3)c*step;val[j]=field[Id(c.x,c.y,c.z)];if(val[j]<0)count++;}if(count==0||count==8)continue;for(int t=0;t<6;t++){int ni=0,no=0;Vector3 inward=Vector3.zero,outward=Vector3.zero;for(int j=0;j<4;j++){int k=tetra[t,j];if(val[k]<0){inside[ni++]=k;inward+=pos[k];}else{outside[no++]=k;outward+=pos[k];}}if(ni==0||no==0)continue;var dir=inward/ni-outward/no;if(ni==1)Tri(Cross(inside[0],outside[0]),Cross(inside[0],outside[1]),Cross(inside[0],outside[2]),dir);else if(no==1)Tri(Cross(outside[0],inside[0]),Cross(outside[0],inside[1]),Cross(outside[0],inside[2]),dir);else{var a=Cross(inside[0],outside[0]);var b=Cross(inside[0],outside[1]);var c=Cross(inside[1],outside[0]);var d=Cross(inside[1],outside[1]);Tri(a,b,c,dir);Tri(b,d,c,dir);}}}}}finally{EditorUtility.ClearProgressBar();}
            var mesh=new Mesh{name="CaveModulePreview",indexFormat=IndexFormat.UInt32};mesh.SetVertices(verts);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();baked=mesh;if(libraryBakeOnly)return;var old=GameObject.Find("Cave Module Preview");if(old!=null)Undo.DestroyObjectImmediate(old);var go=new GameObject("Cave Module Preview");Undo.RegisterCreatedObjectUndo(go,"Create cave preview");go.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=go.AddComponent<MeshRenderer>();var shader=Shader.Find("Unlimited/Cave Preview Double Sided") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard");if(shader!=null){var mat=new Material(shader);if(mat.HasProperty("_Cull"))mat.SetFloat("_Cull",0);renderer.sharedMaterial=mat;}go.AddComponent<MeshCollider>().sharedMesh=mesh;if(focus){Selection.activeGameObject=go;}Debug.Log($"[CaveModule] {verts.Count} vertices, {tris.Count/3} triangles"); }
    }
}
