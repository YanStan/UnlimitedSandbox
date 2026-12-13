using UnityEngine;
using UnityEngine.UI;
using Unlimited.Caves;
using Unlimited.HybridWorld;

namespace Unlimited
{
    // The camera stays active behind an opaque loading screen: Unity can
    // compile the real scene's shader variants and stream their textures.
    // Do not stop Time.timeScale, which could stop third-party generation.
    [DisallowMultipleComponent]
    public sealed class WorldStartupGate : MonoBehaviour
    {
        public static bool Loading { get; private set; }
        GameObject screen;
        Text label;
        float began, quietSince=-1f, nextLog;
        int lastTerrainSignature;
        bool terrainSeen, haveSignature, started;
        string lastReason;
        const float QuietSeconds=1.5f;
#if UNITY_EDITOR
        bool surfacePassesQueued;
        readonly System.Collections.Generic.HashSet<string> warmedPasses=new();
        void WarmMaterial(Material mat)
        {
            if(!mat || !mat.shader || !mat.shader.isSupported)return;
            // Compile the actual material keyword variants, including those
            // outside the first camera direction, before exposing gameplay.
            // Skip Meta (lightmap baking) and editor-only selection passes.
            string key=mat.shader.name+"|"+string.Join(",",mat.shaderKeywords);
            for(int i=0;i<mat.passCount;i++)
            {
                var pass=mat.GetPassName(i)??"";
                if(pass.IndexOf("Meta",System.StringComparison.OrdinalIgnoreCase)>=0 ||
                   pass.IndexOf("SceneSelection",System.StringComparison.OrdinalIgnoreCase)>=0 ||
                   pass.IndexOf("ScenePicking",System.StringComparison.OrdinalIgnoreCase)>=0)continue;
                if(!warmedPasses.Add(key+"|"+i))continue;
                try {
                    if(!UnityEditor.ShaderUtil.IsPassCompiled(mat,i))
                        UnityEditor.ShaderUtil.CompilePass(mat,i,false);
                }catch(System.Exception e){Debug.LogWarning("[WorldStartup] Shader prewarm "+mat.name+": "+e.Message,this);}
            }
        }
        void QueueSurfacePasses(Vector3 p)
        {
            foreach(var t in Terrain.activeTerrains)if(t && t.drawHeightmap)WarmMaterial(t.materialTemplate);
            foreach(var world in FindObjectsByType<UndergroundCaveWorld>(FindObjectsSortMode.None))
                if(world && world.isActiveAndEnabled)WarmMaterial(world.material);
            // Active renderers in the playable starting area. Use shared
            // materials so this never creates duplicate material instances.
            foreach(var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                if(r && r.enabled && r.bounds.SqrDistance(p)<200f*200f)
                    foreach(var mat in r.sharedMaterials)WarmMaterial(mat);
            surfacePassesQueued=true;
        }
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState(){Loading=false;}

        internal void Begin()
        {
            started=true;Loading=true;began=Time.unscaledTime;nextLog=began;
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
            MakeText(background.transform,"Preparing geometry and textures. Please wait.",21,new Vector2(0,-66),
                new Color(.65f,.74f,.82f),false);
            Debug.Log("[WorldStartup] Waiting for initial geometry and textures; gameplay locked.",this);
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
            quietSince=-1f;
#if UNITY_EDITOR
            if(reason!="Streaming textures" && reason!="Compiling scene shaders")surfacePassesQueued=false;
#endif
            Report(reason);
            return false;
        }
        void Report(string reason)
        {
            if(label)label.text=reason+"  ·  "+Mathf.FloorToInt(Time.unscaledTime-began)+" s";
            if(reason!=lastReason || Time.unscaledTime>=nextLog)
            {
                Debug.Log("[WorldStartup] "+reason,this);lastReason=reason;nextLog=Time.unscaledTime+5f;
            }
        }

        // Validate the initial set of active terrain tiles, including drafts
        // around the player rather than only the one directly below the feet.
        // A finite scene is not required to generate nonexistent neighbours.
        bool TerrainReady(Vector3 p,out int signature,out string reason)
        {
            signature=0;reason=null;
            var tiles=Terrain.activeTerrains;
            if(tiles.Length>0)terrainSeen=true;
            var cave=FindFirstObjectByType<UndergroundCaveWorld>();
            bool needTerrain=terrainSeen || (cave && cave.isActiveAndEnabled);
            bool underPlayer=false;
            foreach(var tile in tiles)
            {
                if(!tile || !tile.isActiveAndEnabled)continue;
                var d=tile.terrainData;
                if(!d){reason="Generating terrain data";return false;}
                var o=tile.GetPosition();var size=d.size;
                bool contains=p.x>=o.x && p.x<=o.x+size.x && p.z>=o.z && p.z<=o.z+size.z;
                float dx=Mathf.Max(0f,Mathf.Max(o.x-p.x,p.x-o.x-size.x));
                float dz=Mathf.Max(0f,Mathf.Max(o.z-p.z,p.z-o.z-size.z));
                // MapMagic deliberately uses distant draft terrain for LOD.
                // It must not make initial loading wait forever for a main
                // detail tile outside the nearby detail streaming range.
                if(dx*dx+dz*dz>200f*200f)continue;
                if(!tile.drawHeightmap)
                {
                    // Disabled tiles are sometimes kept as MapMagic's cache.
                    // They are not part of the initial rendered world.
                    continue;
                }
                if(Mathf.Approximately(size.x,1024f)&&Mathf.Approximately(size.z,1024f)&&d.heightmapResolution<1025)
                {reason="Generating full-resolution terrain";return false;}
                var collider=tile.GetComponent<TerrainCollider>();
                if(!collider || !collider.enabled || collider.terrainData!=d)
                {reason="Preparing terrain collision";return false;}
                if(tile.materialTemplate && (!tile.materialTemplate.shader || !tile.materialTemplate.shader.isSupported))
                {reason="Waiting for terrain shader";return false;}
                if(contains)underPlayer=true;
                // Commutative hash: terrain array order may change every frame.
                unchecked {
                    int h=tile.GetHashCode();h=h*31+d.GetHashCode();h=h*31+o.GetHashCode();
                    h=h*31+d.heightmapResolution;h=h*31+d.alphamapResolution;
                    h=h*31+(tile.materialTemplate?tile.materialTemplate.GetHashCode():0);
                    signature+=h;
                }
            }
            if(needTerrain && !underPlayer){reason="Loading terrain around player";return false;}
            return true;
        }

        internal bool Ready(Vector3 p)
        {
            if(!Materials.RuntimeSurfaceCache.Initialized)return Wait("Preparing surface textures");
            if(!TerrainReady(p,out int signature,out string reason))return Wait(reason);
            if(!haveSignature||lastTerrainSignature!=signature)
            {
                haveSignature=true;lastTerrainSignature=signature;quietSince=-1f;
#if UNITY_EDITOR
                surfacePassesQueued=false;
#endif
            }
            foreach(var cave in FindObjectsByType<UndergroundCaveWorld>(FindObjectsSortMode.None))
                if(cave && cave.isActiveAndEnabled && !cave.InitialSurfacesReady(out reason))return Wait(reason);
            if(!HybridDensityPatchProbe.InitialSurfacesReady(out reason))return Wait(reason);
            // Keep rendering behind the opaque screen until the renderer has
            // completed pending texture uploads and Editor shader compilation.
            if(Texture.streamingTexturePendingLoadCount>0 || Texture.streamingTextureLoadingCount>0)
                return Wait("Streaming textures");
#if UNITY_EDITOR
            if(!surfacePassesQueued)
            {
                Report("Precompiling surface shaders");
                QueueSurfacePasses(p);quietSince=-1f;
            }
            if(UnityEditor.ShaderUtil.anythingCompiling)return Wait("Compiling scene shaders");
#endif
            if(quietSince<0f)quietSince=Time.unscaledTime;
            Report("Finalizing world surfaces");
            return Time.unscaledTime-quietSince>=QuietSeconds;
        }

        internal void Recenter(){quietSince=-1f;haveSignature=false;
#if UNITY_EDITOR
            surfacePassesQueued=false;
#endif
        }
        internal void WaitingForFloor(){Report("Waiting for a stable player floor");}

        internal void Complete()
        {
            if(!started)return;
            started=false;Loading=false;
            if(screen){screen.SetActive(false);Destroy(screen);}
            Debug.Log("[WorldStartup] Ready after "+(Time.unscaledTime-began).ToString("F1")+" seconds.",this);
            Destroy(this);
        }
        void OnDestroy()
        {
            if(started){Loading=false;if(screen)Destroy(screen);}
        }
    }
}
