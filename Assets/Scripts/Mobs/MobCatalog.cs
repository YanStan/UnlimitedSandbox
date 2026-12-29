using System;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Only serialized asset references and configuration. No copied meshes or clips.
    public sealed class MobCatalog : ScriptableObject
    {
        [Serializable] public sealed class Entry
        {
            public string name;
            public bool humanoid, simpleAnimations, staticPreview;
            public GameObject model;
            public Material material;
            public Material[] surfaceMaterials;
            public Avatar avatar;
            public RuntimeAnimatorController controller;
            public AnimationClip[] clips;
            public TextAsset crabMotion, morphMotion;
            public AnimationClip attack, walk;
            public string animationRoot = "";
            // Some glTF importers collapse the scene wrapper when the GLB has no clips.
            public bool animationRootOnPivot, directSampling;
            public string animationModelName = "Visual";
            public float hoverHeight;
            public bool sourceGrounding;
            public float sourceGroundSole;
            public TextAsset sourceSoleProbe;
            public float[] hoverSoleCurve;
            public float hoverClipLength;
            public string hoverIdleClip = "idle";
            public float height = 3.6f, radius = .68f, visualScale = 2f, attackRange = 3.8f;
            public Vector3 visualOffset;
        }
        public bool spawnLegacyMobs = true;
        public bool inspectionLineup = true; // Stand in a row without combat.
        [HideInInspector] public int spawnSettingsRevision;
        public Entry[] entries;

        public const bool UseCrabProceduralMaterial = true;

        // Centralized definitions shared by the editor catalog and Play Mode fallback.
        public const float WyvernHoverHeight = 8f;
        public const string ObsidianGolemName = "Obsidian golem";
        public static readonly string[] CreatureIds = { "CrystalCrab", "ShellBeetle", "BladeMantis", "ArmoredRhino", "Jellyfish", "Ophanim", "Wyvern", "Treant", "Velociraptor", "Sandworm", "FoxFurZombie", "Troglodyte", "Troll2", "UrsaMajor", "UrsaCub", "FireVortex", "Magnetar", "UndeadCat", "MoonWolf", "UndeadHorse" };
        public static bool IsNativeFbx(string id) => id=="Troll2";
        public static bool IsRetiredPreview(string name) => name=="Tuskmore Pose A" || name=="Tuskmore Pose B" || name=="SCAR-M16" || name=="TuskmorePoseA" || name=="TuskmorePoseB" || name=="ScarM16";
        public static bool IsCosmicBear(string id) => id=="UrsaMajor" || id=="UrsaCub";
        public static string CreatureModelPath(string id) => "Assets/Models/Monsters/"+(IsCosmicBear(id)?"UrsaMajor":id)+(IsNativeFbx(id)?".fbx":".glb");
        public static string CreatureName(string id)
        {
            switch(id) {
                case "UndeadHorse": return "Undead Horse";
                case "MoonWolf": return "Moon Wolf";
                case "UndeadCat": return "Undead Cat";
                case "FireVortex": return "Fire Vortex";
                case "UrsaMajor": return "Ursa Major";
                case "UrsaCub": return "Ursa Cub";
                case "Troglodyte": return "Troglodyte";
                case "Troll2": return "Troll";
                case "CrystalCrab": return "Crystal Crab";
                case "ShellBeetle": return "Shell Beetle";
                case "BladeMantis": return "Blade Mantis";
                case "ArmoredRhino": return "Armored Rhino";
                default: return id;
            }
        }
        public static Entry CreateCreatureEntry(string id, GameObject model, Material material, TextAsset motion)
        {
            if(id=="UndeadHorse") return new Entry {name="Undead Horse",model=model,material=material,height=2.3f,radius=.75f,visualScale=1f,directSampling=true};
            if(id=="MoonWolf") return new Entry {name="Moon Wolf",model=model,material=material,height=3f,radius=1f,visualScale=1f,directSampling=true,attackRange=4f};
            if(id=="UndeadCat") return new Entry {name="Undead Cat",model=model,material=material,height=1.37592f,radius=.465696f,visualScale=1f,directSampling=true};
            if(id=="Magnetar") return new Entry {name="Magnetar",model=model,material=material,height=5f,radius=1.6f,visualScale=1f,hoverHeight=1f,directSampling=true};
            if(id=="FireVortex") return new Entry {name=CreatureName(id),model=model,material=material,height=2.5f,radius=.8f,visualScale=1f,attackRange=2.5f,directSampling=true};
            if(IsCosmicBear(id)) { float factor=id=="UrsaCub"?1f/3f:1f; return new Entry {name=CreatureName(id),model=model,material=material,height=3f*factor,radius=1.35f*factor,visualScale=1.773964f*factor,attackRange=3.5f*factor,directSampling=true}; }
            if(id=="Troglodyte")return new Entry {name="Troglodyte",model=model,material=material,height=3.25f,radius=1.25f,visualScale=1.69236f,attackRange=3.0f,crabMotion=motion,simpleAnimations=true,directSampling=true};
            if(id=="Troll2")return new Entry {name="Troll",model=model,material=material,height=3.2f,radius=.95f,visualScale=2f,attackRange=3.2f,directSampling=true};
            if(id=="FoxFurZombie") return new Entry {name=id,model=model,material=material,height=2.88f,radius=.56f,visualScale=.416f,directSampling=true};
            if(id=="CrystalCrab") return CreateCrabEntry(model,material,motion);
            var e=new Entry {name=CreatureName(id), simpleAnimations=true, model=model,material=material,crabMotion=motion,
                height=1.9323f,radius=.8952f,attackRange=1.9f,visualScale=3f};
            if(id=="BladeMantis"){e.height=2.9377f;e.radius=.6139f;}
            if(id=="ArmoredRhino"){e.height=2.0507f;e.radius=.8977f;}
            if(id=="Jellyfish"){e.height=1.65f*1.3f;e.radius=.76f*1.3f;e.visualScale=6f*1.3f;e.hoverHeight=0f;}
            if(id=="Ophanim"){e.height=3.02f;e.radius=1.05f;e.visualScale=.65f;e.hoverHeight=1f;
                e.hoverSoleCurve=OphanimSoleCurve;e.hoverClipLength=9.458333f;}
            if(id=="Wyvern"){e.height=2.05f*4f;e.radius=.88f*4f;e.visualScale=.1f*4f;e.hoverHeight=WyvernHoverHeight;
                ConfigureWyvernHover(e);
                e.visualOffset=new Vector3(0,0,.4f*4f);}
            if(id=="Treant"){float h=3.6f/2.5f*1.5f*.9f*.8f*.8f; e.height=h;e.radius=2.25f*h/8.7f;e.visualScale=2.1f*h/8.7f;e.attackRange=1f;
                e.sourceGrounding=true;e.sourceGroundSole=-.06975f;}
            if(id=="Velociraptor"){e.height=4.1f;e.radius=1.1f;e.visualScale=2f;e.attackRange=4.6f;}
            if(id=="Sandworm"){e.height=2.7f;e.radius=1.1f;e.visualScale=1f;}
            return e;
        }

        internal static void ConfigureWyvernHover(Entry entry)
        {
            entry.hoverHeight=WyvernHoverHeight;
            entry.hoverSoleCurve=WyvernSoleCurve;
            entry.hoverClipLength=2.4166667f;
            entry.hoverIdleClip="metarigflaping";
        }

        internal static Entry CreateObsidianGolem(Entry source)
        {
            const float scale=2f;
            return new Entry {
                name=ObsidianGolemName, humanoid=source.humanoid, simpleAnimations=source.simpleAnimations,
                staticPreview=source.staticPreview, model=source.model, material=source.material,
                surfaceMaterials=source.surfaceMaterials, avatar=source.avatar, controller=source.controller,
                clips=source.clips, crabMotion=source.crabMotion, morphMotion=source.morphMotion,
                attack=source.attack, walk=source.walk, animationRoot=source.animationRoot,
                animationRootOnPivot=source.animationRootOnPivot, directSampling=source.directSampling,
                animationModelName=source.animationModelName, hoverHeight=source.hoverHeight,
                sourceGrounding=source.sourceGrounding, sourceGroundSole=source.sourceGroundSole,
                sourceSoleProbe=source.sourceSoleProbe, hoverSoleCurve=source.hoverSoleCurve,
                hoverClipLength=source.hoverClipLength, hoverIdleClip=source.hoverIdleClip,
                height=source.height*scale, radius=source.radius*scale, visualScale=source.visualScale*scale,
                visualOffset=source.visualOffset*scale, attackRange=Mathf.Clamp(source.attackRange,0f,.55f)
            };
        }

        // Use the imported geometry, including child transforms but excluding the
        // prefab root transform that the spawner resets. No assumed FBX unit factor.
        static float NativeBodyScale(GameObject model,float targetHeight)
        {
            if(!model)return 1f;
            SkinnedMeshRenderer body=null;
            foreach(var s in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(s.sharedMesh && (!body || s.sharedMesh.vertexCount>body.sharedMesh.vertexCount))body=s;
            if(!body)return 1f;
            var mesh=body.sharedMesh;
            var matrix=model.transform.worldToLocalMatrix*body.transform.localToWorldMatrix;
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            if(mesh.isReadable)
            {
                foreach(var p in mesh.vertices)
                {
                    float y=matrix.MultiplyPoint3x4(p).y;min=Mathf.Min(min,y);max=Mathf.Max(max,y);
                }
            }
            else
            {
                var b=mesh.bounds;
                for(int i=0;i<8;i++)
                {
                    var p=b.center+new Vector3((i&1)==0?-b.extents.x:b.extents.x,(i&2)==0?-b.extents.y:b.extents.y,(i&4)==0?-b.extents.z:b.extents.z);
                    float y=matrix.MultiplyPoint3x4(p).y;min=Mathf.Min(min,y);max=Mathf.Max(max,y);
                }
            }
            float h=max-min;
            return h>.000001f&&!float.IsInfinity(h)&&!float.IsNaN(h)?targetHeight/h:1f;
        }

        // Hovering loop: source-space lowest vertex for each of 74 samples.
        static readonly float[] WyvernSoleCurve =
        {
            -3.8637269f, -3.8827268f, -3.9267617f, -3.9926514f, -4.0771650f, -4.1779446f, -4.2928594f, -4.4137187f,
            -4.5375134f, -4.6613309f, -4.8856802f, -6.7020856f, -8.2819540f, -9.4693742f, -10.8321819f, -12.5458040f,
            -14.4960776f, -16.0058443f, -16.6270310f, -16.7474991f, -16.9701549f, -15.7757881f, -13.8775463f, -12.1140239f,
            -11.1004643f, -10.4565783f, -10.0370633f, -9.2664198f, -7.8855221f, -5.9756319f, -4.1301420f, -4.0478521f,
            -3.9776037f, -3.9214608f, -3.8815265f, -3.8672001f, -3.8781180f, -3.9139877f, -3.9732971f, -4.0531606f,
            -4.1535769f, -4.2650536f, -4.3839862f, -4.5073249f, -4.6319578f, -4.7527673f, -5.2923857f, -6.9871765f,
            -8.4404325f, -9.6719865f, -11.3066255f, -13.1379485f, -14.7490725f, -15.7789158f, -15.8636261f, -16.8233977f,
            -17.1331239f, -16.2473118f, -14.6371272f, -13.1593779f, -12.4286763f, -12.0625503f, -11.5082410f, -10.3536636f,
            -8.5894836f, -6.4499679f, -4.8607921f, -4.2173475f, -4.0591798f, -3.9948696f, -3.9419797f, -3.9015552f,
            -3.8750162f, -3.8637269f
        };

        // Lowest animated point of the original rigid rings and three skinned meshes.
        static readonly float[] OphanimSoleCurve =
        {
            -2.2985239f, -2.2987755f, -2.2990907f, -2.2996898f, -2.3008186f, -2.3027526f, -2.3059820f, -2.3097790f,
            -2.3138922f, -2.3198845f, -2.3301549f, -2.3409906f, -2.3517445f, -2.3621239f, -2.3718096f, -2.3804637f,
            -2.3899537f, -2.3980050f, -2.4038820f, -2.4071289f, -2.4078155f, -2.4178141f, -2.4337534f, -2.4498014f,
            -2.4615712f, -2.4685947f, -2.4739146f, -2.4824743f, -2.4863474f, -2.4929887f, -2.5134749f, -2.5318554f,
            -2.5432937f, -2.5481788f, -2.5483365f, -2.5405090f, -2.5249897f, -2.5017531f, -2.4944288f, -2.4795023f,
            -2.4558349f, -2.4243996f, -2.3854130f, -2.3411488f, -2.2907948f, -2.2347185f, -2.1744534f, -2.1795997f,
            -2.1864047f, -2.1903497f, -2.1913583f, -2.1896214f, -2.1869223f, -2.1813195f, -2.1728400f, -2.1614757f,
            -2.1472083f, -2.1421791f, -2.1402652f, -2.1353786f, -2.1275037f, -2.1166673f, -2.1029709f, -2.0880234f,
            -2.0706342f, -2.0504200f, -2.0275877f, -2.0021211f, -1.9740696f, -1.9481631f, -1.9286111f, -1.9062753f,
            -1.8811538f, -1.8533132f, -1.8228387f, -1.7898862f, -1.7548289f, -1.7185795f, -1.6803345f, -1.6400369f,
            -1.6005068f, -1.5926694f, -1.5843927f, -1.5764613f, -1.5675770f, -1.5577659f, -1.5473720f, -1.5421595f,
            -1.5367425f, -1.5346674f, -1.5360036f, -1.5365635f, -1.5695731f, -1.6168598f, -1.6654758f, -1.7132391f,
            -1.7603799f, -1.8063573f, -1.8508297f, -1.8936031f, -1.9346686f, -1.9741058f, -2.0112804f, -2.0474427f,
            -2.0812717f, -2.1126255f, -2.1415368f, -2.1675493f, -2.1905745f, -2.2105544f, -2.2337801f, -2.2650290f,
            -2.2936039f, -2.3194481f, -2.3425324f, -2.3628937f, -2.3805502f, -2.3974249f, -2.4118081f, -2.4233937f,
            -2.4322222f, -2.4383152f, -2.4416658f, -2.4595337f, -2.4785767f, -2.4951046f, -2.5091017f, -2.5205904f,
            -2.5295951f, -2.5386393f, -2.5453164f, -2.5494832f, -2.5512302f, -2.5519131f, -2.5598552f, -2.5668118f,
            -2.5775291f, -2.5880486f, -2.5961232f, -2.6017458f, -2.6050164f, -2.6079400f, -2.6083331f, -2.6061752f,
            -2.6014156f, -2.6032249f, -2.6027090f, -2.6010944f, -2.5990631f, -2.6016245f, -2.6013863f, -2.5988522f,
            -2.5943341f, -2.5893856f, -2.5818668f, -2.5716302f, -2.5592337f, -2.5530828f, -2.5453282f, -2.5411757f,
            -2.5405260f, -2.5371158f, -2.5309357f, -2.5227986f, -2.5137878f, -2.5017679f, -2.4867109f, -2.4685876f,
            -2.4492874f, -2.4483509f, -2.4439964f, -2.4361666f, -2.4247649f, -2.4097281f, -2.3930291f, -2.3733703f,
            -2.3501755f, -2.3233556f, -2.2929319f, -2.2589638f, -2.2402254f, -2.2176734f, -2.1911614f, -2.1607848f,
            -2.1266857f, -2.0893732f, -2.0496583f, -2.0080602f, -1.9635711f, -1.9295645f, -1.9255370f, -1.9205349f,
            -1.9147659f, -1.9156845f, -1.9160328f, -1.9170955f, -1.9255084f, -1.9325514f, -1.9381370f, -1.9425001f,
            -1.9474258f, -1.9506424f, -1.9520428f, -1.9515533f, -1.9491016f, -1.9625074f, -1.9755029f, -1.9861380f,
            -1.9943205f, -1.9999621f, -2.0043315f, -2.0070621f, -2.0070592f, -2.0042723f, -1.9986702f, -1.9903735f,
            -1.9918035f, -1.9932878f, -1.9913645f, -1.9860311f, -1.9773508f, -1.9654421f, -1.9503998f, -1.9365750f,
            -1.9444853f, -1.9522437f, -1.9578861f, -1.9613710f, -1.9626075f, -1.9646886f, -1.9691398f, -1.9794187f,
            -1.9870320f, -1.9918385f, -1.9936906f, -1.9934052f, -1.9907042f, -2.0151750f, -2.0825928f, -2.1462088f,
            -2.2057621f, -2.2603897f, -2.3091885f, -2.3522970f, -2.3899227f, -2.4204169f, -2.4432066f, -2.4578081f,
            -2.4664022f, -2.4897929f, -2.5061552f, -2.5153780f, -2.5174443f, -2.5149604f, -2.5071357f, -2.4931077f,
            -2.4733823f, -2.4638560f, -2.4641472f, -2.4599933f, -2.4517518f, -2.4429175f, -2.4366223f, -2.4263816f,
            -2.4127290f, -2.4013159f, -2.3932652f, -2.3862286f, -2.3848267f, -2.3812546f, -2.3759738f, -2.3693592f,
            -2.3617209f, -2.3542570f, -2.3470518f, -2.3397419f, -2.3323992f, -2.3252920f, -2.3185955f, -2.3124168f,
            -2.3073672f, -2.3032878f, -2.3001208f, -2.2979905f, -2.2972088f
        };

        public static Entry CreateCrabEntry(GameObject model, Material material, TextAsset motion)
        {
            return new Entry {
                name = "Crystal Crab", simpleAnimations = true, model = model,
                material = UseCrabProceduralMaterial ? material : null, crabMotion = motion, height = 1.65f * 1.5f,
                radius = .60f * 1.5f, attackRange = 1.9f, visualScale = 2f * 1.5f
            };
        }
    }
}
