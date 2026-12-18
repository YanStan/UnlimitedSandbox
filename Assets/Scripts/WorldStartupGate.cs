using UnityEngine;
using UnityEngine.UI;
using Unlimited.Caves;
using Unlimited.HybridWorld;

namespace Unlimited
{
    // Critical startup only. MapMagic, cave routes, texture streaming and
    // noncritical saved columns continue after the player is released.
    [DisallowMultipleComponent]
    public sealed class WorldStartupGate : MonoBehaviour
    {
        public static bool Loading { get; private set; }
        GameObject screen;
        Text label;
        float began, nextLog;
        bool terrainSeen, started, targetReported75;
        string lastReason;
        string diagnosticDetail;
        internal const float CriticalRadius75=2f;
        internal const float TargetSeconds75=20f;
        float Elapsed75=>StartupDiagnostics.ElapsedSeconds75;
        internal bool DeadlineReached75=>Elapsed75>=TargetSeconds75;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState(){Loading=false;}

        internal void Begin()
        {
            started=true;Loading=true;began=Time.unscaledTime;nextLog=began;
            targetReported75=false;
            StartupDiagnostics.Mark("WorldStartupGate.Begin STEP75 criticalRadius=2m target=20s; no unsafe timeout");
            screen=new GameObject("Unlimited - world loading",typeof(RectTransform),
                typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            var canvas=screen.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=32767;
            var scaler=screen.GetComponent<CanvasScaler>();
            scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1920,1080);
            scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight=.5f;
            var background=new GameObject("Opaque loading screen",typeof(RectTransform),typeof(Image));
            background.transform.SetParent(screen.transform,false);
            var rect=background.GetComponent<RectTransform>();
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            background.GetComponent<Image>().color=new Color(.035f,.055f,.075f,1f);
            MakeText(background.transform,"UNLIMITED",52,new Vector2(0,85),new Color(.88f,.94f,1f),true);
            label=MakeText(background.transform,"Loading world...",26,new Vector2(0,-5),Color.white,false);
            MakeText(background.transform,"Preparing a safe starting point...",21,new Vector2(0,-66),
                new Color(.65f,.74f,.82f),false);
            Debug.Log("[WorldStartup] Waiting only for a safe starting point; other content streams later.",this);
        }
        Text MakeText(Transform parent,string value,int size,Vector2 center,Color color,bool bold)
        {
            var go=new GameObject(value,typeof(RectTransform),typeof(Text));
            go.transform.SetParent(parent,false);
            var rect=go.GetComponent<RectTransform>();
            rect.anchorMin=rect.anchorMax=new Vector2(.5f,.5f);rect.sizeDelta=new Vector2(1100,70);
            rect.anchoredPosition=center;
            var text=go.GetComponent<Text>();text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.text=value;text.fontSize=size;text.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            text.alignment=TextAnchor.MiddleCenter;text.color=color;text.raycastTarget=false;
            return text;
        }

        bool Wait(string reason)
        {
            Report(reason);
            return false;
        }
        void Report(string reason)
        {
            StartupDiagnostics.Reason(reason,diagnosticDetail);
            float elapsed=Elapsed75;
            if(elapsed>=TargetSeconds75 && !targetReported75)
            {
                targetReported75=true;
                StartupDiagnostics.Mark("STEP75 TARGET MISSED; still waiting for safety: "+reason);
            }
            if(label)label.text=reason+"  ·  "+Mathf.FloorToInt(elapsed)+" s"+
                (DeadlineReached75 && !Application.isMobilePlatform ? "\nF6: return to home spawn (optional)" : "");
            if(reason!=lastReason || Time.unscaledTime>=nextLog)
            {
                Debug.Log("[WorldStartup] "+reason,this);lastReason=reason;nextLog=Time.unscaledTime+5f;
            }
        }

        // Only the actual terrain footprint under the spawn can block
        // entry. A nearby draft or distant missing tile is not a blocker.
        // Prefer a valid full tile when MapMagic has overlapping draft/main.
        bool TerrainReady(Vector3 p,out string reason)
        {
            reason=null;
            var tiles=Terrain.activeTerrains;
            if(tiles.Length>0)terrainSeen=true;
            var cave=FindFirstObjectByType<UndergroundCaveWorld>();
            bool needTerrain=terrainSeen || (cave && cave.isActiveAndEnabled);
            string blocked=null;
            foreach(var tile in tiles)
            {
                if(!tile || !tile.isActiveAndEnabled || !tile.drawHeightmap || !tile.terrainData)continue;
                var d=tile.terrainData;
                var o=tile.GetPosition();var size=d.size;
                if(p.x<o.x || p.x>o.x+size.x || p.z<o.z || p.z>o.z+size.z)continue;
                if(Mathf.Approximately(size.x,1024f) && Mathf.Approximately(size.z,1024f) &&
                    d.heightmapResolution<1025)
                {
                    blocked="Generating terrain beneath player";
                    diagnosticDetail=$"tile={tile.name} height={d.heightmapResolution} required=1025";
                    continue;
                }
                var c=tile.GetComponent<TerrainCollider>();
                if(!c || !c.enabled || c.terrainData!=d){blocked="Preparing starting terrain collision";continue;}
                if(tile.materialTemplate && (!tile.materialTemplate.shader || !tile.materialTemplate.shader.isSupported))
                {blocked="Waiting for starting terrain shader";continue;}
                diagnosticDetail=null;
                return true;
            }
            if(!needTerrain)return true;
            reason=blocked??"Loading terrain beneath player";return false;
        }

        internal bool Ready(Vector3 p)
        {
            using var diagnostic=StartupDiagnostics.Measure("WorldStartupGate.Ready",false);
            StartupDiagnostics.Snapshot(p);diagnosticDetail=null;
            if(!Materials.RuntimeSurfaceCache.Initialized)return Wait("Preparing essential surface textures");
            if(!TerrainReady(p,out string reason))return Wait(reason);
            if(!HybridDensityPatchProbe.CriticalStartupReady75(p,out reason))return Wait(reason);
            foreach(var cave in FindObjectsByType<UndergroundCaveWorld>(FindObjectsSortMode.None))
                if(cave && cave.isActiveAndEnabled && !cave.CriticalSpawnReady75(p,out reason))return Wait(reason);
            // No global texture count, shader warmup, distant terrain check or
            // complete cave/route queue check here. PlayerController still
            // verifies a real, stable floor and a clear capsule before release.
            Report("Checking safe starting point");
            return true;
        }

        internal void Recenter(){diagnosticDetail=null;}
        internal void WaitingForFloor(){Report("Waiting for a stable player floor");}

        internal void Complete()
        {
            if(!started)return;
            started=false;Loading=false;
            if(screen){screen.SetActive(false);Destroy(screen);}
            Debug.Log("[WorldStartup] Ready after "+Elapsed75.ToString("F1")+" seconds.",this);
            StartupDiagnostics.Mark("STEP75 critical startup completed elapsed="+Elapsed75.ToString("F1")+"s target="+TargetSeconds75+"s");
            StartupDiagnostics.Complete();
            Destroy(this);
        }
        void OnDestroy()
        {
            if(started){Loading=false;if(screen)Destroy(screen);}
        }
    }
}
