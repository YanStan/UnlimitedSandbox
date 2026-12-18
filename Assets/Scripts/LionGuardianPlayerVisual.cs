using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.InputSystem;
using Unlimited.Items;

// Visual only: CharacterController remains the sole owner of movement and collision.
[DefaultExecutionOrder(10000)]
public sealed class LionGuardianPlayerVisual : MonoBehaviour
{
    private Animator animator;
    private Renderer[] renderers;
    private readonly System.Collections.Generic.List<Renderer> armorRenderers=new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Material> armorMaterials=new System.Collections.Generic.List<Material>();
    private static int ArmorIndex(string n) { switch(n){case "Helm1":return 0;case "Armor":case "ArmorArms":case "Shoulders":return 1;case "Pants2":case "Toga2":return 2;case "Bots1":return 3;default:return -1;} }
    private MaterialPropertyBlock armorProperties;
    private readonly System.Collections.Generic.Dictionary<Renderer,ItemId> armorAppearance=new System.Collections.Generic.Dictionary<Renderer,ItemId>();
    private void UpdateArmorAppearance(Renderer renderer,ItemId item)
    {
        if(!renderer || !ItemCatalog.IsArmor(item))return;
        if(armorAppearance.TryGetValue(renderer,out var old) && old==item)return;
        if(armorProperties==null)armorProperties=new MaterialPropertyBlock();
        renderer.GetPropertyBlock(armorProperties);
        bool blood=ItemCatalog.IsBloodstoneArmor(item);
        bool crab=ItemCatalog.IsCrabArmor(item);
        bool beetle=ItemCatalog.IsBeetleArmor(item);
        bool bronze=ItemCatalog.IsBronzeArmor(item),iron=ItemCatalog.IsIronArmor(item);
        armorProperties.SetFloat("_Iron",iron?1f:0f);
        armorProperties.SetFloat("_Bronze",bronze?1f:0f);
        armorProperties.SetFloat("_Bloodstone",blood?1f:0f);
        armorProperties.SetFloat("_CrabShell",crab?1f:0f);
        armorProperties.SetFloat("_BeetleShell",beetle?1f:0f);
        armorProperties.SetColor("_BaseColor",(bronze||iron)?ItemCatalog.Tint(item):beetle?ItemCatalog.Tint(item):crab?new Color(.25f,.68f,.58f):blood?new Color(.75f,.24f,.22f):new Color(.55f,.75f,.95f));
        renderer.SetPropertyBlock(armorProperties);
        armorAppearance[renderer]=item;
    }
    private void SetupArmor(GameObject model)
    {
        var shader=Resources.Load<Shader>("UnlimitedMistArmor");
        foreach(var r in model.GetComponentsInChildren<Renderer>(true))
        {
            int k=ArmorIndex(r.name);
            if(k<0)continue;
            // "Armor" is both a mesh and its parent container. Never switch
            // off the container, because it contains every armor slot.
            for(var t=r.transform;t && t!=model.transform;t=t.parent)
                t.gameObject.SetActive(true);
            r.enabled=false;
            r.forceRenderingOff=false;
            if(r is SkinnedMeshRenderer skin)skin.updateWhenOffscreen=true;
            armorRenderers.Add(r);
            var mats=r.sharedMaterials;
            for(int i=0;i<mats.Length;i++)
            {
                if(!mats[i])continue;
                var src=mats[i];
                var m=new Material(src);
                if(shader && shader.isSupported)
                {
                    var tex=src.HasProperty("_BaseMap")?src.GetTexture("_BaseMap"):src.mainTexture;
                    m.shader=shader;
                    if(tex)m.SetTexture("_BaseMap",tex);
                }
                else
                {
                    if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",new Color(.55f,.75f,.95f));
                    if(m.HasProperty("_Metallic"))m.SetFloat("_Metallic",.85f);
                }
                mats[i]=m;
                armorMaterials.Add(m);
            }
            r.sharedMaterials=mats;
        }
    }
    private void OnDestroy(){foreach(var m in armorMaterials)if(m)Destroy(m);}

    private Camera view;
    private float originalNearClip;
    private Vector3 eyeLocal;
    public enum ViewMode { ThirdPerson, FirstPerson, Orbit }
    private ViewMode cameraMode=ViewMode.ThirdPerson;
    public bool IsOrbit => cameraMode==ViewMode.Orbit;
    private bool BodyVisible => cameraMode!=ViewMode.FirstPerson;
    private float orbitYaw,orbitPitch;
    private const float MinOrbitDistance=1.5f;
    private const float MaxOrbitDistance=20f;
    private const float OrbitZoomStep=1.2f;
    private float orbitDistance=3.5f;
    private void UpdateOrbitZoom()
    {
        if(!IsOrbit || Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen)return;
        var keyboard=Keyboard.current;
        if(keyboard==null || (!keyboard.leftCtrlKey.isPressed && !keyboard.rightCtrlKey.isPressed))return;
        // Support the main-row +/= and - keys as well as the numeric keypad.
        bool closer=keyboard.equalsKey.wasPressedThisFrame || keyboard.numpadPlusKey.wasPressedThisFrame;
        bool farther=keyboard.minusKey.wasPressedThisFrame || keyboard.numpadMinusKey.wasPressedThisFrame;
        if(closer==farther)return;
        orbitDistance=Mathf.Clamp(closer ? orbitDistance/OrbitZoomStep : orbitDistance*OrbitZoomStep,
            MinOrbitDistance,MaxOrbitDistance);
    }
    private Transform motionRoot;
    private Vector3 motionRootRest;
    private Transform pelvis;
    private Vector3 avatarRestPosition, pelvisAnchor;
    private bool pelvisAnchorReady;
    private static readonly int RunHash=Animator.StringToHash("Base Layer.Run");
    private const float AttackPlaybackSpeed=2f;
    // Impact point of the existing attack clips, as a fraction of their duration.
    private const float ImpactPhase=.45f;
    private const string ActionPath="Unlimited/LionGuardianActionsV4/";
    private static readonly string[] CombatClips={
        "Combat01_OriginalAttack1","Combat02_OriginalAttack2","Combat03_OriginalAttack3",
        "Combat04_OriginalAttack4","Combat05_OriginalAttack5","Combat06_OriginalAttack6",
        "Combat07_UpwardThrust","Combat08_Horizontal","Combat09_Combo","Combat10_OutwardSlash"};
    private static readonly string[] WorkClips={"Work01_Downward"};
    private AnimationClip activeAction;
    private float activeActionTime;
    private float SwingImpactPhase(AnimationClip clip)
    {
        if(clip.name=="Combat07_UpwardThrust")return .32f;
        if(clip.name=="Combat08_Horizontal")return .39f;
        if(clip.name=="Combat09_Combo")return .25f;
        return ImpactPhase;
    }
    private float jumpProgress;
    private int currentState;
    private readonly System.Collections.Generic.List<AnimationClip> attackBag = new System.Collections.Generic.List<AnimationClip>();
    private AnimationClip lastAttack,lastWork;
    private readonly System.Collections.Generic.List<AnimationClip> workBag=new System.Collections.Generic.List<AnimationClip>();
    private bool swingIsWork,swingIsStaff;
    private int staffCastInputFrame=-1;
    private Unlimited.Mobs.TestMonster swingMob, queuedPressMob, heldMob;
    private int heldMobFrame=-1;
    private bool strikeSent;
    private Unlimited.Mobs.PlayerCombat combat;
    private bool jumping;
    public void BeginJump(float duration) {
        jumping=true; jumpProgress=0f;
        // Jump takes precedence over an in-flight swing, without applying delayed damage.
        ClearSwing();attackInputFrame=workInputFrame=-1;currentState=0;
    }
    public void SetJumpProgress(float progress) { jumpProgress=Mathf.Clamp(progress,0f,.999f); }
    public void EndJump() {
        if(!jumping)return;
        jumping=false;currentState=0;
        if(animator)animator.speed=1f;
    }
    public void CancelActions() { EndJump(); ClearSwing(); attackInputFrame=workInputFrame=pendingMotionFrame=-1; currentState=0; }
    private void ClearSwing()
    {
        attackPlaying=false;strikeSent=false;swingIsWork=false;swingIsStaff=false;staffCastInputFrame=-1;activeAction=null;activeActionTime=0f;
        swingMob=null;queuedPressMob=null;heldMob=null;heldMobFrame=-1;
        if(animator){animator.enabled=true;animator.speed=1f;}
    }
    public void CycleCamera() {
        cameraMode=(ViewMode)(((int)cameraMode+1)%3);
        if(IsOrbit)orbitYaw=transform.eulerAngles.y;
        SetVisible(BodyVisible);
    }
    public void ResetCameraHeading() { orbitYaw=transform.eulerAngles.y;orbitPitch=0f; }
    public void ApplyLook(float yawDelta,float pitch) {
        if(IsOrbit){orbitYaw=Mathf.Repeat(orbitYaw+yawDelta,360f);orbitPitch=pitch;}
        else transform.Rotate(Vector3.up*yawDelta);
        if(view && view.transform!=transform)
            view.transform.rotation=Quaternion.Euler(pitch,IsOrbit?orbitYaw:transform.eulerAngles.y,0f);
    }
    public Vector3 MovementDirection(Vector2 move) {
        if(!IsOrbit)return Vector3.ClampMagnitude(transform.right*move.x+transform.forward*move.y,1f);
        var yaw=Quaternion.Euler(0f,orbitYaw,0f);
        Vector3 dir=Vector3.ClampMagnitude(yaw*new Vector3(move.x,0,move.y),1f);
        if(dir.sqrMagnitude>.001f)transform.rotation=Quaternion.LookRotation(dir,Vector3.up);
        return dir;
    }
    public void QueueMobAttack(Unlimited.Mobs.TestMonster mob,bool pressed=true) {
        if(ItemCatalog.IsStaff(InventoryRuntime.SelectedItem) || jumping || !mob || mob.Health<=0)return;
        if(!combat)combat=GetComponent<Unlimited.Mobs.PlayerCombat>();
        // A legacy virtual brush hit is not authority to queue a different
        // mob. Accept only the target resolved by this frame's screen ray.
        if(!combat || !combat.CanQueueAttackTarget(mob))return;
        RequestAttack("mob "+mob.name);
        if(!Unlimited.Mobs.PlayerCombat.RequireWeapon())return;
        heldMob=mob;heldMobFrame=Time.frameCount;
        // An already-started swing owns its captured target, even when it
        // was an air attack. Moving the cursor cannot redirect its impact.
        // A fresh click queues the next swing; held LMB repeats using the
        // resolved combat target when each new swing begins.
        if(pressed)queuedPressMob=mob;
    }
    public void ClearQueuedMobClick()
    {
        // A fresh click on empty space must not revive a previous pending
        // target. Do not interfere with a swing already in progress.
        queuedPressMob=null;
    }
    private void DeliverSwingAtImpact()
    {
        if(!attackPlaying || swingIsWork || swingIsStaff || strikeSent || !activeAction)return;
        if(activeActionTime < activeAction.length*SwingImpactPhase(activeAction))return;
        strikeSent=true;
        if(!combat)combat=GetComponent<Unlimited.Mobs.PlayerCombat>();
        if(combat && swingMob && !InventoryRuntime.BlocksPlayerMovement &&
            !Unlimited.RuntimePerformance.IsOpen)combat.Strike(swingMob);
        swingMob=null;
    }
    private AnimationClip NextAttack(bool work)
    {
        var bag=work?workBag:attackBag;
        var last=work?lastWork:lastAttack;
        if(bag.Count==0)
        {
            foreach(string name in work?WorkClips:CombatClips)
            {
                var clip=Resources.Load<AnimationClip>(ActionPath+name);
                if(!clip || clip.name!=name){Debug.LogError("[LionGuardian] Missing exact action asset: "+name);bag.Clear();return null;}
                bag.Add(clip);
            }
            for(int i=bag.Count-1;i>0;i--){int j=Random.Range(0,i+1);var temp=bag[i];bag[i]=bag[j];bag[j]=temp;}
            if(bag.Count>1&&bag[bag.Count-1]==last){var temp=bag[0];bag[0]=last;bag[bag.Count-1]=temp;}
        }
        int index=bag.Count-1;
        var result=bag[index];bag.RemoveAt(index);
        if(work)lastWork=result;else lastAttack=result;
        return result;
    }
    private AnimationClip NextStaffAttack()
    {
        var clip=NextAttack(false);
        if(clip)return clip;
        // Keep casting functional if one clip in the ten-clip bank is
        // unavailable. Prefer another authored combat clip, never mining.
        foreach(string name in CombatClips)
        {
            clip=Resources.Load<AnimationClip>(ActionPath+name);
            if(clip && clip.name==name)return clip;
        }
        if(animator && animator.runtimeAnimatorController)
            foreach(var fallback in animator.runtimeAnimatorController.animationClips)
                if(fallback && fallback.name.IndexOf("attack",System.StringComparison.OrdinalIgnoreCase)>=0 &&
                    fallback.name.IndexOf("work",System.StringComparison.OrdinalIgnoreCase)<0 &&
                    fallback.name.IndexOf("mining",System.StringComparison.OrdinalIgnoreCase)<0 &&
                    fallback.name.IndexOf("mine",System.StringComparison.OrdinalIgnoreCase)<0)return fallback;
        Debug.LogWarning("[OphanimStaff] No combat animation clip available",this);
        return null;
    }
    private string lastActionClip="",attackReason="",workReason="";
    private readonly System.Collections.Generic.Queue<string> actionHistory=new System.Collections.Generic.Queue<string>();
    private void RecordAction(AnimationClip clip,bool work)
    {
        string target=swingMob?swingMob.name:"none";
        string line=Time.frameCount+" "+(work?"WORK":"COMBAT")+" item="+InventoryRuntime.SelectedItem+
            " source="+(work?workReason:attackReason)+" clip="+clip.name+" target="+target;
        actionHistory.Enqueue(line);
        while(actionHistory.Count>24)actionHistory.Dequeue();
    }
    private void SampleAction()
    {
        if(!activeAction || !animator)return;
        activeActionTime=Mathf.Min(activeAction.length,Mathf.Max(0f,(Time.time-attackStarted)*AttackPlaybackSpeed));
        // Sample the exact asset. Neither a controller's AnyState transition
        // nor an override controller can redirect this path to a work clip.
        activeAction.SampleAnimation(animator.gameObject,activeActionTime);
        DeliverSwingAtImpact();
    }
    private bool attackPlaying;
    private float attackStarted;
    private int attackInputFrame=-1,workInputFrame=-1;
    public void RequestAttack(string reason="attack")
    {
        // Legacy dig/attack callers must not start a melee swing with a
        // staff. Only a confirmed projectile launch requests a cast pose.
        if(ItemCatalog.IsStaff(InventoryRuntime.SelectedItem) && staffCastInputFrame!=Time.frameCount)return;
        attackInputFrame=Time.frameCount;attackReason=reason;
    }
    public void RequestStaffCast()
    {
        staffCastInputFrame=attackInputFrame=Time.frameCount;
        attackReason="Ophanim staff cast";
        // A melee target queued before the weapon switch must not survive
        // this accepted cast, even if a combat animation asset is missing.
        queuedPressMob=null;heldMob=null;heldMobFrame=-1;swingMob=null;
        if(!animator || !avatar || !view)Debug.LogWarning("[OphanimStaff] Player visual/animator missing",this);
    }
    public void RequestWork(string reason="resource")
    {
        // Defense in depth: even a stale caller cannot route a sword into
        // the gathering clip bank.
        if(PlayerActionRouting.IsSword(InventoryRuntime.SelectedItem)||ItemCatalog.IsStaff(InventoryRuntime.SelectedItem))
        {RequestAttack("sword (work rejected)");return;}
        workInputFrame=Time.frameCount;workReason=reason;
    }
    private Vector2 pendingMove;
    private bool pendingAirborne;
    private int pendingMotionFrame=-1;

    // Independent of camera boom position, but collinear with the centre crosshair.
    public Ray WorldAimRay(Camera camera, Vector2? screenPosition)
    {
        if (screenPosition.HasValue) return camera.ScreenPointToRay(screenPosition.Value);
        Vector3 origin = avatar && camera == view && BodyVisible
            ? transform.TransformPoint(new Vector3(0f, IsOrbit?.85f:1.725f, 0f))
            : camera.transform.position;
        return new Ray(origin, camera.transform.forward);
    }
    private Transform avatar;
    private Transform armsRoot;
    private Transform rightHand;
    private Transform worldRightHand,worldGrip,firstPersonGrip;
    private GameObject worldHeld,firstPersonHeld;
    private ItemId displayedItem=ItemId.None;
    private static Transform Finger(Transform hand,string name)
    {
        if(!hand)return null;
        foreach(var bone in hand.GetComponentsInChildren<Transform>(true))
            if(bone.name.Equals(name,System.StringComparison.OrdinalIgnoreCase))return bone;
        return null;
    }

    // Compute a local grip from actual finger bones. This works with the
    // original animated rig and the cloned first-person skeleton.
    private void InitializeHeldGrips()
    {
        if(!worldRightHand)return;
        var hand=worldRightHand;
        var middle=Finger(hand,"middle_01_r");
        var index=Finger(hand,"index_01_r");
        var little=Finger(hand,"pinky_01_r");
        if(!little)little=Finger(hand,"little_01_r");
        Vector3 wrist=hand.position;
        Vector3 along=middle?middle.position-wrist:hand.forward*.07f;
        if(along.sqrMagnitude<.000001f)along=hand.forward*.07f;
        Vector3 across=index && little?index.position-little.position:hand.up*.06f;
        across=Vector3.ProjectOnPlane(across,along.normalized);
        if(across.sqrMagnitude<.000001f)across=Vector3.Cross(hand.right,along);
        if(across.sqrMagnitude<.000001f)across=Vector3.Cross(hand.up,along);
        Vector3 palmNormal=Vector3.Cross(along,across).normalized;
        if(palmNormal.sqrMagnitude<.000001f)palmNormal=hand.right;
        // The direction of a bent middle-finger joint disambiguates which
        // side of the hand is the palm (not the back of the glove).
        var next=Finger(hand,"middle_02_r");
        if(middle && next)
        {
            Vector3 bend=Vector3.ProjectOnPlane(next.position-middle.position,along.normalized);
            float facing=Vector3.Dot(bend,palmNormal);
            if(Mathf.Abs(facing)>.003f && facing<0f)palmNormal=-palmNormal;
        }
        Vector3 center=wrist+along*.67f+palmNormal*.016f;
        Quaternion rotation=Quaternion.LookRotation(palmNormal,across.normalized);
        Vector3 localCenter=hand.InverseTransformPoint(center);
        Quaternion localRotation=Quaternion.Inverse(hand.rotation)*rotation;
        worldGrip=MakeGrip(hand,localCenter,localRotation,1f);
        if(rightHand)firstPersonGrip=MakeGrip(rightHand,localCenter,localRotation,FirstPersonArmScale);
    }
    private static Transform MakeGrip(Transform hand,Vector3 center,Quaternion rotation,float size)
    {
        var grip=new GameObject("SelectedItemGrip").transform;
        grip.SetParent(hand,false);
        grip.localPosition=center;
        grip.localRotation=rotation;
        // The FBX bones are not necessarily in meter units. Cancel their
        // inherited scale; the mesh dimensions below are real-world meters.
        Vector3 scale=hand.lossyScale;
        grip.localScale=new Vector3(size/Mathf.Max(.00001f,Mathf.Abs(scale.x)),
            size/Mathf.Max(.00001f,Mathf.Abs(scale.y)),size/Mathf.Max(.00001f,Mathf.Abs(scale.z)));
        return grip;
    }
    private GameObject CreateHeldItem(ItemId id,Transform grip,bool firstPerson)
    {
        if(!grip)return null;
        var root=new GameObject("Held "+ItemCatalog.Name(id));
        root.transform.SetParent(grip,false);
        if(!InventoryRuntime.TryCreateHeldVisual(id,root.transform))
        {
            root.SetActive(false);Destroy(root);return null;
        }
        var mesh=root.transform.GetChild(0);
        // Real tool geometry is built in meters, with its origin in the grip
        // and its shaft already pointing along local +Y. Undo pickup scaling.
        if(ItemCatalog.IsTool(id) || id==ItemId.Stick)
        {
            mesh.localScale=Vector3.one*(firstPerson ? .72f : 1f);
            mesh.localRotation=Quaternion.identity;
            mesh.localPosition=Vector3.zero;
        }
        else if(ItemCatalog.Placeable(id))
        {
            mesh.localScale=Vector3.one*.15f;
            mesh.localPosition=Vector3.forward*.078f;
        }
        else
        {
            mesh.localScale=Vector3.one*.65f;
            mesh.localPosition=Vector3.forward*.022f;
        }
        int layer=0;
        if(renderers!=null)
            foreach(var r in renderers)if(r){layer=r.gameObject.layer;break;}
        foreach(var r in root.GetComponentsInChildren<Renderer>(true))
        {
            r.gameObject.layer=layer;
            r.shadowCastingMode=ShadowCastingMode.Off;
            r.receiveShadows=!firstPerson;
        }
        return root;
    }
    private void RefreshHeldItem()
    {
        ItemId selected=InventoryRuntime.SelectedItem;
        if(selected==displayedItem)return;
        displayedItem=selected;
        if(worldHeld){worldHeld.SetActive(false);Destroy(worldHeld);worldHeld=null;}
        if(firstPersonHeld){firstPersonHeld.SetActive(false);Destroy(firstPersonHeld);firstPersonHeld=null;}
        if(!ItemCatalog.Valid(selected))return;
        worldHeld=CreateHeldItem(selected,worldGrip,false);
        firstPersonHeld=CreateHeldItem(selected,firstPersonGrip,true);
    }
    private const float FirstPersonArmScale=2f;
    private const float ShoulderHalfWidth=1.215f, ShoulderBehind=.82f, ShoulderDrop=.18f;
    private sealed class ArmRig
    {
        public Transform root,shoulder,hand;
        public SkinnedMeshRenderer armor;
        public readonly System.Collections.Generic.List<Transform> sources=new System.Collections.Generic.List<Transform>();
        public readonly System.Collections.Generic.List<Transform> copies=new System.Collections.Generic.List<Transform>();
        public readonly System.Collections.Generic.Dictionary<Transform,Transform> map=new System.Collections.Generic.Dictionary<Transform,Transform>();
        public void Pose()
        {
            for(int i=0;i<copies.Count;i++)
            {
                var dst=copies[i];var src=sources[i];if(!dst||!src)continue;
                dst.localPosition=src.localPosition;
                dst.localRotation=src.localRotation;
                dst.localScale=src.localScale;
            }
        }
    }
    private ArmRig leftRig,rightRig;
    private Transform CopyArmHierarchy(ArmRig rig,Transform source,Transform parent)
    {
        var clone=new GameObject(source.name).transform;
        clone.SetParent(parent,false);clone.localPosition=source.localPosition;
        clone.localRotation=source.localRotation;clone.localScale=source.localScale;
        rig.sources.Add(source);rig.copies.Add(clone);rig.map.Add(source,clone);
        foreach(Transform child in source)CopyArmHierarchy(rig,child,clone);
        return clone;
    }
    private SkinnedMeshRenderer CopySkin(ArmRig rig,SkinnedMeshRenderer source,Mesh mesh)
    {
        var output=rig.map[source.transform].gameObject.AddComponent<SkinnedMeshRenderer>();
        output.gameObject.layer=source.gameObject.layer;output.sharedMesh=mesh;output.sharedMaterials=source.sharedMaterials;
        var bones=source.bones;var copy=new Transform[bones.Length];
        for(int i=0;i<bones.Length;i++)if(bones[i]&&rig.map.TryGetValue(bones[i],out var mapped))copy[i]=mapped;
        output.bones=copy;
        if(source.rootBone&&rig.map.TryGetValue(source.rootBone,out var root))output.rootBone=root;
        output.localBounds=source.localBounds;output.updateWhenOffscreen=true;output.quality=source.quality;
        output.shadowCastingMode=ShadowCastingMode.Off;output.receiveShadows=false;
        view.cullingMask|=1<<output.gameObject.layer;return output;
    }
    private ArmRig CreateArmRig(GameObject instance,SkinnedMeshRenderer body,SkinnedMeshRenderer armor,bool left)
    {
        string side=left?"Left":"Right",suffix=left?"_l":"_r";
        var mesh=Resources.Load<Mesh>("LionGuardianFirstPerson"+side+"Arm");
        var armorMesh=Resources.Load<Mesh>("LionGuardianFirstPerson"+side+"Armor");
        if(!mesh||!armorMesh){Debug.LogError("[LionGuardian] Missing separated arm assets. Install first-person arms.");return null;}
        var rig=new ArmRig{root=new GameObject(side+" arm rig").transform};
        rig.root.SetParent(armsRoot,false);rig.root.localScale=avatar.localScale*FirstPersonArmScale;
        CopyArmHierarchy(rig,instance.transform,rig.root);
        CopySkin(rig,body,mesh);
        if(armor){rig.armor=CopySkin(rig,armor,armorMesh);rig.armor.enabled=false;}
        foreach(var pair in rig.map)
        {
            if(pair.Key.name=="upperarm"+suffix)rig.shoulder=pair.Value;
            else if(pair.Key.name=="hand"+suffix)rig.hand=pair.Value;
        }
        if(!rig.shoulder||!rig.hand)return null;
        // Shift the FULL skeleton once, not one joint on a weighted mesh.
        // Every vertex retains exactly the pose it had in third person.
        float sign=left?-1f:1f;
        rig.root.position+=view.transform.TransformPoint(new Vector3(sign*ShoulderHalfWidth,-ShoulderDrop,-ShoulderBehind))-rig.shoulder.position;
        return rig;
    }
    private void CreateFirstPersonArms(GameObject instance)
    {
        SkinnedMeshRenderer body=null,armor=null;
        foreach(var skin in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if(skin.name=="Body2"&&skin.sharedMesh)body=skin;
            if(skin.name=="ArmorArms"&&skin.sharedMesh)armor=skin;
        }
        if(!body)return;
        armsRoot=new GameObject("FirstPersonArms").transform;armsRoot.SetParent(transform,false);
        armsRoot.position=view.transform.position;armsRoot.rotation=view.transform.rotation*Quaternion.Euler(-18f,0f,0f);
        leftRig=CreateArmRig(instance,body,armor,true);rightRig=CreateArmRig(instance,body,armor,false);
        if(rightRig!=null)rightHand=rightRig.hand;
        armsRoot.gameObject.SetActive(false);
    }
    private void UpdateArmRig(ArmRig rig)
    {
        if(rig==null)return;
        rig.Pose();
        if(rig.armor)
        {
            var item=InventoryRuntime.EquippedArmor(1);
            rig.armor.enabled=ItemCatalog.IsArmor(item);
            if(rig.armor.enabled)UpdateArmorAppearance(rig.armor,item);
        }
    }
    private void UpdateFirstPersonArms()
    {
        if(!armsRoot||!armsRoot.gameObject.activeSelf||BodyVisible)return;
        armsRoot.position=view.transform.position;
        armsRoot.rotation=view.transform.rotation*Quaternion.Euler(-18f,0f,0f);
        // Mirror every evaluated source pose (idle, running, jumping, combat
        // and gathering), with no equipment-dependent freeze or joint clamp.
        UpdateArmRig(leftRig);UpdateArmRig(rightRig);
    }
    private readonly RaycastHit[] cameraHits = new RaycastHit[32];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        foreach (var player in Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
        {
            if (!player.GetComponent<LionGuardianPlayerVisual>())
                player.gameObject.AddComponent<LionGuardianPlayerVisual>();
        }
    }

    private void Start()
    {
        if (enabled && !avatar) Initialize(GetComponentInChildren<Camera>() ?? Camera.main);
    }

    private float nextReport;
    private void Report()
    {
        if (!Debug.isDebugBuild && !Application.isEditor) return;
        try
        {
            var b = new System.Text.StringBuilder();
            b.AppendLine("LionGuardian V5 / explicit combat routing");
            b.AppendLine("Selected item: "+InventoryRuntime.SelectedItem);
            b.AppendLine("Recent actual action clips (newest last):");
            foreach(var record in actionHistory)b.AppendLine(record);
            b.AppendLine("Requested action="+(attackPlaying?(swingIsWork?"WORK":"COMBAT"):"NONE")+
                " clip="+(activeAction?activeAction.name:"none")+" last played clip="+lastActionClip);
            if(animator && animator.enabled)
            {
                foreach(var clipInfo in animator.GetCurrentAnimatorClipInfo(0))
                    if(clipInfo.clip)b.AppendLine("Active clip: "+clipInfo.clip.name+" weight="+clipInfo.weight);
            }
            b.AppendLine("Player: " + transform.position + " scale=" + transform.lossyScale);
            b.AppendLine("Avatar: " + (avatar ? avatar.position + " scale=" + avatar.lossyScale : "MISSING"));
            b.AppendLine("Camera: " + (view ? view.name + " pos=" + view.transform.position + " mask=" + view.cullingMask : "MISSING"));
            if (renderers != null)
                foreach (var r in renderers)
                {
                    if (!r) continue;
                    b.AppendLine(r.name + " active=" + r.gameObject.activeInHierarchy + " enabled=" + r.enabled + " visible=" + r.isVisible + " bounds=" + r.bounds + " viewport=" + (view ? view.WorldToViewportPoint(r.bounds.center).ToString() : "-"));
                    foreach (var mat in r.sharedMaterials)
                        b.AppendLine("  material=" + (mat ? mat.name + " shader=" + mat.shader.name : "NULL"));
                }
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.isEditor ? System.IO.Path.GetDirectoryName(Application.dataPath) : Application.persistentDataPath, "LionGuardianDiagnostics.txt"), b.ToString());
        }
        catch (System.Exception e) { Debug.LogError("[LionGuardian] Report: " + e.Message); }
    }

    public void Initialize(Camera camera)
    {
        using var startupDiagnostic=Unlimited.StartupDiagnostics.Measure("LionGuardianPlayerVisual.Initialize");
        if (avatar || !camera) return;
        foreach (var other in GetComponents<LionGuardianPlayerVisual>())
            if (other != this && other.avatar) { enabled = false; return; }

        view = camera;
        originalNearClip=view.nearClipPlane;
        eyeLocal = new Vector3(0f,1.60f,0.075f);
        var prefab = Resources.Load<GameObject>("LionGuardian");
        if (!prefab) { Debug.LogError("[LionGuardian] Player prefab missing: Assets/lionGuardian/Resources/LionGuardian.prefab"); return; }
        // Separate the sizing transform from the model's animated root.
        var holder = new GameObject("LionGuardianVisual");
        holder.transform.SetParent(transform, false);
        avatar = holder.transform;
        var instance = Instantiate(prefab, avatar, false);
        instance.name = "LionGuardianModel";
        instance.SetActive(true);
        avatar.localPosition = Vector3.zero;
        avatar.localRotation = Quaternion.identity;
        avatar.localScale = Vector3.one;
        // The modular prefab has a full body (Body2) and an alternate body
        // for armor (BodyCute). Use only the full body plus facial meshes.
        foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
        {
            switch (t.name)
            {
                case "Body2": t.gameObject.SetActive(true); break;
                case "BodyCute": t.gameObject.SetActive(false); break;
                case "Armor":
                    // There are two Armor objects; leave the grouping node active.
                    if(t.GetComponent<Renderer>())t.gameObject.SetActive(false);
                    else t.gameObject.SetActive(true);
                    break;
                case "ArmorArms":
                case "Bots1":
                case "Pants2":
                case "Toga2":
                case "Helm1":
                case "Shoulders":
                case "Halbert":
                case "Weapon1":
                    t.gameObject.SetActive(false); break;
            }
        }
        foreach (var collider in instance.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        animator = instance.GetComponentInChildren<Animator>();
        foreach(var t in instance.GetComponentsInChildren<Transform>(true))
        {
            if(!motionRoot && t.name.Equals("root",System.StringComparison.OrdinalIgnoreCase))
            { motionRoot=t;motionRootRest=t.localPosition; }
            if(!pelvis && t.name.Equals("pelvis",System.StringComparison.OrdinalIgnoreCase))
                pelvis=t;
        }
        worldRightHand=Finger(instance.transform,"hand_r");
        if(!worldRightHand && animator && animator.isHuman)
            worldRightHand=animator.GetBoneTransform(HumanBodyBones.RightHand);
        SetupArmor(instance);
        var bodyRenderers=new System.Collections.Generic.List<Renderer>();
        foreach(var r in instance.GetComponentsInChildren<Renderer>(false))
            if(ArmorIndex(r.name)<0)bodyRenderers.Add(r);
        renderers=bodyRenderers.ToArray();
        int validMeshes = 0;
        foreach (var skin in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!skin.sharedMesh) continue;
            validMeshes++;
            skin.enabled = ArmorIndex(skin.name)<0;
            skin.forceRenderingOff = false;
            skin.updateWhenOffscreen = true;
            if ((view.cullingMask & (1 << skin.gameObject.layer)) == 0)
            {
                for (int layer = 0; layer < 32; layer++)
                    if ((view.cullingMask & (1 << layer)) != 0)
                    { skin.gameObject.layer = layer; break; }
            }
        }
        if (validMeshes == 0)
        {
            Debug.LogError("[LionGuardian] Prefab has no imported skinned meshes. Check FBX import.");
            Destroy(holder);
            avatar = null;
            return;
        }
        // Hide only the original primitive body; preserve all colliders and tools.
        foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r.transform.IsChildOf(avatar)) continue;
            var filter = r.GetComponent<MeshFilter>();
            if (r.transform == transform || (filter && filter.sharedMesh &&
                filter.sharedMesh.name.Equals("Capsule", System.StringComparison.OrdinalIgnoreCase)))
                r.enabled = false;
        }
        if (animator)
        {
            animator.applyRootMotion = false;
            animator.speed = 1f;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (animator.runtimeAnimatorController) animator.Update(0f);
        }
        // Measure actual posed vertices in player-local space, not oversized skinning AABBs.
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        var mesh = new Mesh();
        foreach (var skin in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!skin.sharedMesh) continue;
            if (skin.name != "BodyCute" && skin.name != "Body2") continue;
            skin.BakeMesh(mesh, false);
            foreach (var vertex in mesh.vertices)
            {
                float y = avatar.InverseTransformPoint(skin.transform.TransformPoint(vertex)).y;
                min = Mathf.Min(min, y); max = Mathf.Max(max, y);
            }
        }
        Destroy(mesh);
        if (max - min > .001f && !float.IsInfinity(max - min))
        {
            float scale = 1.7f / (max - min);
            avatar.localScale = Vector3.one * scale;
            avatar.localPosition = Vector3.down * (min * scale);
        }
        if (animator)
        {
            animator.applyRootMotion = false;
            animator.speed = 1f;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        avatarRestPosition=avatar.localPosition;
        if(pelvis)
        {
            pelvisAnchor=transform.InverseTransformPoint(pelvis.position);
            pelvisAnchorReady=true;
        }
        CreateFirstPersonArms(instance);
        InitializeHeldGrips();
        RefreshHeldItem();
        Report();
        SetVisible(BodyVisible);
        SetMotion(Vector2.zero, false, true);
    }

    public void SetMotion(Vector2 move,bool running,bool airborne)
    {
        pendingMove=move;pendingAirborne=airborne;pendingMotionFrame=Time.frameCount;
    }
    private void ApplyMotion(Vector2 move,bool airborne)
    {
        bool wantsStaff=staffCastInputFrame==Time.frameCount;
        if(!animator || (!animator.runtimeAnimatorController && !wantsStaff && !(attackPlaying && swingIsStaff)))return;
        if(jumping && animator.runtimeAnimatorController && !wantsStaff && !(attackPlaying && swingIsStaff))
        {
            int jumpHash=Animator.StringToHash("Base Layer.Jump");
            if(animator.HasState(0,jumpHash))
            {
                currentState=jumpHash;
                // Physics owns position. Sample the matching authored pose for
                // wind-up and flight rather than running a second independent clock.
                animator.speed=0f;
                animator.Play(jumpHash,0,jumpProgress);
                animator.Update(0f);
                return; // a non-looping clip holds its last pose until landing
            }
        }
        bool blocked=InventoryRuntime.BlocksPlayerMovement || Unlimited.RuntimePerformance.IsOpen;
        bool sword=PlayerActionRouting.IsSword(InventoryRuntime.SelectedItem)||ItemCatalog.IsStaff(InventoryRuntime.SelectedItem);
        bool wantsAttack=wantsStaff || (!ItemCatalog.IsStaff(InventoryRuntime.SelectedItem) &&
            (attackInputFrame==Time.frameCount || (sword&&workInputFrame==Time.frameCount)));
        bool wantsWork=!sword&&workInputFrame==Time.frameCount&&!wantsAttack;
        if(blocked)
        {
            if(attackPlaying)currentState=0;
            ClearSwing();attackInputFrame=workInputFrame=-1;
        }
        if(!blocked && attackPlaying && (wantsStaff || (swingIsWork && wantsAttack)))
        {
            // A new accepted cast restarts the cast animation even when
            // the previous clip lasts longer than the projectile cooldown.
            // Work is still interrupted by combat, never the reverse.
            attackPlaying=false;activeAction=null;strikeSent=false;swingMob=null;swingIsStaff=false;currentState=0;
        }
        if(attackPlaying)
        {
            SampleAction();
            if(activeAction && activeActionTime<activeAction.length)return;
            attackPlaying=false;activeAction=null;strikeSent=false;swingMob=null;swingIsStaff=false;currentState=0;
        }
        if(!blocked && (wantsAttack||wantsWork||(!ItemCatalog.IsStaff(InventoryRuntime.SelectedItem)&&queuedPressMob&&queuedPressMob.Health>0)))
        {
            bool work=wantsWork&&!wantsAttack&&!(queuedPressMob&&queuedPressMob.Health>0);
            var clip=wantsStaff?NextStaffAttack():NextAttack(work);
            if(clip)
            {
                activeAction=clip;attackPlaying=true;swingIsWork=work;swingIsStaff=wantsStaff;strikeSent=false;attackStarted=Time.time;
                swingMob=(work||wantsStaff)?null:(queuedPressMob&&queuedPressMob.Health>0?queuedPressMob:
                    (heldMobFrame==Time.frameCount?heldMob:null));
                queuedPressMob=null;lastActionClip=clip.name;currentState=0;
                RecordAction(clip,work);
                animator.enabled=false;
                SampleAction();
                return;
            }
        }
        if(!animator.enabled)
        {
            animator.enabled=true;
            currentState=0;
        }
        animator.speed=1f;
        if(!animator.runtimeAnimatorController)return;
        string name = "Idle1";
        // One running animation for all horizontal locomotion. The controller
        // passes airborne only for rising jumps or explicit non-walking modes.
        if (!jumping && !airborne && move.sqrMagnitude > .01f)
            name = "Run";
        int hash = Animator.StringToHash("Base Layer." + name);
        if (!animator.HasState(0, hash)) return;
        if (hash != currentState)
        {
            currentState = hash;
            animator.CrossFadeInFixedTime(hash, .12f, 0, 0f);
        }
        else if (!animator.IsInTransition(0))
        {
            var state = animator.GetCurrentAnimatorStateInfo(0);
            if (state.fullPathHash == hash && !state.loop && state.normalizedTime >= 1f)
                animator.Play(hash, 0, state.normalizedTime % 1f);
        }
    }

    private void SetVisible(bool visible)
    {
        if(view && originalNearClip>0f) view.nearClipPlane=visible?originalNearClip:Mathf.Min(originalNearClip,.03f);
        // Hide first-person hands and held items during both walking and running.
        bool moving=pendingMotionFrame==Time.frameCount &&
            !pendingAirborne && !jumping && pendingMove.sqrMagnitude>.01f;
        bool casting=attackPlaying && swingIsStaff;
        bool showArms = !visible && view && (casting || (view.transform.forward.y >= -0.65f && !moving));
        if(worldHeld && worldHeld.activeSelf!=visible)worldHeld.SetActive(visible);
        if(firstPersonHeld && firstPersonHeld.activeSelf!=showArms)firstPersonHeld.SetActive(showArms);
        if(armsRoot && armsRoot.gameObject.activeSelf!=showArms)armsRoot.gameObject.SetActive(showArms);
        foreach(var r in armorRenderers)if(r)
        {
            var item=InventoryRuntime.EquippedArmor(ArmorIndex(r.name));
            bool equipped=ItemCatalog.IsArmor(item);
            r.enabled=equipped;
            if(equipped)UpdateArmorAppearance(r,item);
            r.forceRenderingOff=false;
            r.shadowCastingMode=visible?ShadowCastingMode.On:ShadowCastingMode.ShadowsOnly;
        }
        if (renderers == null) return;
        foreach (var renderer in renderers)
            if (renderer)
            {
                renderer.enabled = true;
                renderer.forceRenderingOff = false;
                renderer.shadowCastingMode = visible ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
            }
    }

    private void LateUpdate()
    {
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("LionGuardianPlayerVisual.LateUpdate",false):default;

        if (Time.unscaledTime >= nextReport)
        {
            nextReport = Time.unscaledTime + 2f;
            Report();
        }
        if (!avatar || !view) return;
        // Resolve after ALL Update callbacks, including the world raycast,
        // even if project Script Execution Order overrides class attributes.
        if(pendingMotionFrame==Time.frameCount || attackPlaying || attackInputFrame==Time.frameCount || workInputFrame==Time.frameCount)
            ApplyMotion(pendingMotionFrame==Time.frameCount?pendingMove:Vector2.zero,pendingMotionFrame==Time.frameCount&&pendingAirborne);
        RefreshHeldItem();
        // The clip's root rotates and its pivot is offset from the pelvis.
        // Pinning root X/Z alone actually introduces lateral displacement.
        // Stabilize the evaluated pelvis in player space, after the Animator,
        // by moving only the visual holder, not the controller/colliders.
        avatar.localPosition=avatarRestPosition;
        Vector3 correction=Vector3.zero;
        if(animator && animator.enabled)
        {
            float runWeight=animator.GetCurrentAnimatorStateInfo(0).fullPathHash==RunHash?1f:0f;
            if(animator.IsInTransition(0))
            {
                float nextWeight=animator.GetNextAnimatorStateInfo(0).fullPathHash==RunHash?1f:0f;
                float blend=Mathf.Clamp01(animator.GetAnimatorTransitionInfo(0).normalizedTime);
                runWeight=Mathf.Lerp(runWeight,nextWeight,blend);
            }
            if(jumping && motionRoot)
            {
                var p=motionRoot.localPosition;
                p.x=motionRootRest.x;p.z=motionRootRest.z;
                p.y=Mathf.Min(p.y,motionRootRest.y);
                motionRoot.localPosition=p;
            }
            else if(pelvisAnchorReady && pelvis && runWeight>0f)
            {
                correction=pelvisAnchor-transform.InverseTransformPoint(pelvis.position);
                correction.y=0f;correction*=runWeight;
                avatar.localPosition=avatarRestPosition+correction;
            }
            DeliverSwingAtImpact();
        }
        if (view.transform == transform) return;
        if(IsOrbit)
        {
            UpdateOrbitZoom();
            view.transform.rotation=Quaternion.Euler(orbitPitch,orbitYaw,0f);
        }
        if(!BodyVisible) {
            view.transform.position=transform.TransformPoint(eyeLocal);
            SetVisible(false);
            UpdateFirstPersonArms();
            return;
        }
        Vector3 eye=transform.TransformPoint(new Vector3(0f, IsOrbit?.85f:1.725f,0f));
        Vector3 back=-view.transform.forward;
        float distance=IsOrbit?orbitDistance:3.5f/2.25f;
        int count=Physics.SphereCastNonAlloc(eye,.15f,back,cameraHits,distance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
        for(int i=0;i<count;i++) {
            var hit=cameraHits[i];
            if(!hit.collider || hit.collider.transform==transform || hit.collider.transform.IsChildOf(transform))continue;
            distance=Mathf.Min(distance,Mathf.Max(0f,hit.distance-.1f));
        }
        view.transform.position=eye+back*distance;
        if(renderers!=null)foreach(var r in renderers)if(r)view.cullingMask|=1<<r.gameObject.layer;
        foreach(var r in armorRenderers)if(r)view.cullingMask|=1<<r.gameObject.layer;
        SetVisible(true);
    }
}
