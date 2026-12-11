using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using Unlimited.HybridWorld;

namespace Unlimited.Items
{
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class InventoryRuntime : MonoBehaviour
    {
        static InventoryRuntime instance;
        public static bool IsOpen => instance && instance.open;
        public static bool BlocksWorldInput => instance && (instance.open || Time.frameCount<=instance.blockUntilFrame ||
            instance.view!=null && instance.view.PointerOverHud());
        public static bool BrushModifier => Keyboard.current!=null &&
            (Keyboard.current.leftAltKey.isPressed||Keyboard.current.rightAltKey.isPressed);
        internal readonly InventoryModel Model=new InventoryModel();
        internal int CraftWidth { get; private set; }=2;
        internal bool Opened => open;
        bool open, dirty, saveBlocked;
        bool mistStoneNext;
        bool flintNext;
        internal FurnaceState ActiveFurnace {get;private set;}
        float nextFurnaceUi;
        readonly List<BlockRecord> furnaces=new List<BlockRecord>();
        int blockUntilFrame=-1;
        CursorLockMode previousLock;
        bool previousCursor;
        string savePath;
        float nextSave,nextScan;
        InventoryView view;
        InventoryDropGeometry dropGeometry;
        global::PlayerController player;
        readonly RaycastHit[] dropHits=new RaycastHit[64];
        const float DropRadius=.11f;
        const float PickupRadius=1.85f;
        const float DeathLootSeconds=600f;
        GameObject worldRoot;
        readonly Dictionary<ItemId,Material> heldMats=new Dictionary<ItemId,Material>();
        readonly Dictionary<ItemId,Material> mats=new Dictionary<ItemId,Material>();
        readonly HashSet<Material> ownedMats=new HashSet<Material>();
        [Serializable] sealed class BlockRecord { public Vector3Int cell; public ItemId item; public FurnaceState furnace; }
        [Serializable] sealed class DropRecord {
            public Vector3 position; public ItemId item; public int amount, durability;
            // 0 = ordinary permanent dropped item; death loot uses an
            // absolute UTC deadline that survives unload and game restart.
            public long expiresUtcTicks;
            [NonSerialized] public Vector3 velocity, visualOffset;
            [NonSerialized] public float pickupAfter;
            [NonSerialized] public bool resting;
            public ItemStack Stack => new ItemStack(item,amount){durability=this.durability};
            public bool Expired(long now)=>expiresUtcTicks>0 && now>=expiresUtcTicks;
        }
        [Serializable] sealed class SaveData {
            public int version=1;
            public ItemStack[] slots,craft,armor;
            public ItemStack held;
            public int selected;
            public bool mistStoneNext;
            public bool flintNext; // false in existing v1 saves
            public List<BlockRecord> blocks=new List<BlockRecord>();
            public List<DropRecord> drops=new List<DropRecord>();
        }
        readonly Dictionary<Vector3Int,BlockRecord> blocks=new Dictionary<Vector3Int,BlockRecord>();
        readonly Dictionary<Vector3Int,InventoryPlacedBlock> liveBlocks=new Dictionary<Vector3Int,InventoryPlacedBlock>();
        readonly List<DropRecord> drops=new List<DropRecord>();
        readonly Dictionary<DropRecord,GameObject> liveDrops=new Dictionary<DropRecord,GameObject>();
        readonly List<Vector3Int> queue=new List<Vector3Int>(), removeBlocks=new List<Vector3Int>();
        int queueIndex;
        bool jumpPlacementPending;
        Vector3 pendingJumpCell;
        ItemId pendingJumpItem;
        Camera pendingJumpCamera;

        public static void Attach(global::PlayerController player)
        {
            if(!player||player.GetComponent<InventoryRuntime>())return;
            player.gameObject.AddComponent<InventoryRuntime>();
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatic() {instance=null;}
        void Awake()
        {
            if(instance && instance!=this) { enabled=false; return; }
            instance=this;
            string scene=gameObject.scene.name;
            foreach(char c in Path.GetInvalidFileNameChars())scene=scene.Replace(c,'_');
            savePath=Path.Combine(Application.persistentDataPath,"HybridWorld",scene+"_Inventory_v1.json");
            worldRoot=new GameObject("Unlimited Inventory World");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(worldRoot,gameObject.scene);
            Load();
            view=new InventoryView(this);
            player=GetComponent<global::PlayerController>();
            dropGeometry=new InventoryDropGeometry(view);
            RefreshWorld();
        }
        void Update()
        {
            if(instance!=this)return;
            view.CheckOrientation();
            var k=Keyboard.current;
            if(k!=null) {
                if(k.eKey.wasPressedThisFrame) Toggle();
                else if(open&&k.escapeKey.wasPressedThisFrame) Close();
                if(k.qKey.wasPressedThisFrame && !Unlimited.RuntimePerformance.IsOpen) {
                    bool all=k.leftCtrlKey.isPressed||k.rightCtrlKey.isPressed;
                    if(open) {
                        var slot=view.HoveredInventorySlot();
                        if(!Model.held.Empty)DropHeld(all);
                        else if(slot!=null)DropSlot(slot.Kind,slot.Index,all);
                    } else DropSlot(0,Model.selected,all);
                }
                if(!open&&!BrushModifier&&!Unlimited.RuntimePerformance.IsOpen) {
                    int select=-1;
                    if(k.digit1Key.wasPressedThisFrame)select=0;else if(k.digit2Key.wasPressedThisFrame)select=1;
                    else if(k.digit3Key.wasPressedThisFrame)select=2;else if(k.digit4Key.wasPressedThisFrame)select=3;
                    else if(k.digit5Key.wasPressedThisFrame)select=4;else if(k.digit6Key.wasPressedThisFrame)select=5;
                    else if(k.digit7Key.wasPressedThisFrame)select=6;else if(k.digit8Key.wasPressedThisFrame)select=7;
                    else if(k.digit9Key.wasPressedThisFrame)select=8;
                    if(select>=0)Select(select);
                    if(Mouse.current!=null && Cursor.lockState==CursorLockMode.Locked) {
                        float scroll=Mouse.current.scroll.ReadValue().y;
                        if(Mathf.Abs(scroll)>.1f)Select((Model.selected+(scroll>0?8:1))%9);
                    }
                }
            }
            if(Time.unscaledTime>=nextScan) {nextScan=Time.unscaledTime+.4f;RefreshWorld();}
            int budget=16;
            while(queueIndex<queue.Count&&budget-->0)
            {
                var key=queue[queueIndex++];
                if(blocks.TryGetValue(key,out var rec)&&!liveBlocks.ContainsKey(key)) SpawnBlock(rec);
            }
            Shader.SetGlobalFloat("_UnlimitedFireClock",Time.unscaledTime);
            bool furnaceChanged=false;
            foreach(var rec in furnaces)
                if(liveBlocks.TryGetValue(rec.cell,out var furnaceBlock) && furnaceBlock) {
                    if(rec.furnace.Tick(open ? Time.unscaledDeltaTime : Time.deltaTime))furnaceChanged=true;
                    UpdateFurnaceVisual(furnaceBlock,rec.furnace.Lit);
                }
            if(furnaceChanged) {
                if(!dirty)nextSave=Time.unscaledTime+2f;
                dirty=true;
            }
            if(open && ActiveFurnace!=null && Time.unscaledTime>=nextFurnaceUi) {
                nextFurnaceUi=Time.unscaledTime+.10f;view.Refresh();
            }
        }
        void LateUpdate()
        {
            if(instance!=this)return;
            TickJumpPlacement();
            // Keep world drops independent of furnace rendering and the
            // other Update callbacks, even if one of them throws.
            TickDrops();
            if(dirty&&Time.unscaledTime>=nextSave)Save();
            // UI input remains independent of world simulation; read after
            // EventSystem and other Update callbacks have finished.
            if(view!=null)view.Tick();
        }
        void OnGUI()
        {
            if(instance==this && open && view!=null)view.DrawDesktopHeld();
        }
        internal void DropButton() {
            if(!open)return;
            if(!Model.held.Empty)DropHeld(!view.SplitMode);
            else if(!Model.slots[Model.selected].Empty)DropSlot(0,Model.selected,!view.SplitMode);
        }
        internal void DropHeld(bool all) {
            if(!open)return;
            var stack=Model.held;
            if(TryThrow(ref stack,all)){Model.held=stack;Changed();BlockTap();}
        }
        internal void DropSlot(int kind,int index,bool all) {
            ItemStack[] array=kind==0?Model.slots:kind==1?Model.craft:kind==4?Model.armor:null;
            if(array==null || index<0 || index>=array.Length)return;
            var stack=array[index];
            if(TryThrow(ref stack,all)){array[index]=stack;Changed();BlockTap();}
        }
        bool TryThrow(ref ItemStack source,bool all) {
            if(source.Empty || (player && player.IsWaitingForWorld))return false;
            var stack=source;stack.amount=all?source.amount:1;stack.Normalize();
            Vector3 pos=transform.position+Vector3.up*.95f;
            Vector3 dir=transform.forward;
            var cam=GetComponentInChildren<Camera>();
            if(cam)dir=cam.transform.forward;
            dir.y=Mathf.Clamp(dir.y,-.35f,.65f);dir.Normalize();
            var drop=new DropRecord{item=stack.item,amount=stack.amount,durability=stack.Durability,
                position=pos,velocity=dir*4.3f+Vector3.up*1.7f,pickupAfter=Time.unscaledTime+1.25f};
            // Record owns the item; a missing model is never a reason to
            // prevent picking it up. The visual can retry during streaming.
            drops.Add(drop);
            source.amount-=stack.amount;source.Normalize();
            TrySpawnDropVisual(drop);
            view.Message("Dropped "+stack.amount+" "+ItemCatalog.Name(stack.item));
            return true;
        }
        public const int MaxArmorProtection=100;
        public static int ArmorProtection => instance?instance.Model.EquippedArmorProtection:0;
        public static void WearEquippedArmor()
        {
            if(instance && instance.Model.WearArmor())instance.Changed();
        }
        public static void DropGolemLoot(Vector3 feet)=>DropMobLoot(ItemId.BloodstoneDustPile,feet);
        public static void DropCrabLoot(Vector3 feet)=>DropMobLoot(ItemId.CrabClaw,feet);
        internal static void DropMobLoot(ItemId item,Vector3 feet)
        {
            if(!instance)return;
            var inv=instance;
            var drop=new DropRecord{item=item,amount=1,
                position=feet+Vector3.up*.35f,velocity=Vector3.up*1.2f,
                pickupAfter=Time.unscaledTime+1.1f};
            if(inv.FindDropFloor(feet+Vector3.up*.5f,.5f,3f,out var floor))
            {
                drop.position=floor.point+Vector3.up*(DropRadius+.025f);
                drop.velocity=Vector3.zero;drop.resting=true;
            }
            inv.drops.Add(drop);inv.MarkDropDirty();inv.TrySpawnDropVisual(drop);
        }
        // Called at the death position BEFORE TeleportHome. All carried
        // slots, crafting inputs, worn armor and cursor stack are transferred
        // into the same persistent drop ledger in one save transaction.
        // Temporary testing rule. Set false to restore the existing 10-minute
        // death-drop mechanic without changing any save format.
        public static bool KeepInventoryOnDeath { get; set; } = true;
        public static void DropAllOnDeath(Vector3 deathFeet)
        {
            if(!instance)return;
            if(KeepInventoryOnDeath)
            {
                if(instance.open)instance.Close();
                instance.Save();
                return;
            }
            instance.DropAllCarried(deathFeet);
        }
        void DropAllCarried(Vector3 feet)
        {
            long expiry=DateTime.UtcNow.AddSeconds(DeathLootSeconds).Ticks;
            var created=new List<DropRecord>();
            foreach(var stack in Model.slots)StageDeathStack(stack,feet,expiry,created);
            foreach(var stack in Model.craft)StageDeathStack(stack,feet,expiry,created);
            foreach(var stack in Model.armor)StageDeathStack(stack,feet,expiry,created);
            StageDeathStack(Model.held,feet,expiry,created);

            drops.AddRange(created);
            Array.Clear(Model.slots,0,Model.slots.Length);
            Array.Clear(Model.craft,0,Model.craft.Length);
            Array.Clear(Model.armor,0,Model.armor.Length);
            Model.held=default;
            Changed();
            if(open)Close(); // arrays already empty: no crafting contents returned
            Save(); // save cleared inventory and death drops together, before respawn
            foreach(var drop in created)TrySpawnDropVisual(drop);
            view?.Message("You died. Your items remain for 10 minutes.");
        }
        void StageDeathStack(ItemStack stack,Vector3 feet,long expiry,List<DropRecord> created)
        {
            if(stack.Empty)return;
            stack.Normalize();
            // Scatter within the same accessible floor, even if the player
            // respawns far away and this chunk immediately unloads.
            Vector3 center=feet+Vector3.up*.7f;
            Vector3 pos=center;
            bool settled=false;
            for(int attempt=0;attempt<8;attempt++)
            {
                Vector2 radial=UnityEngine.Random.insideUnitCircle*2.2f;
                Vector3 candidate=center+new Vector3(radial.x,0,radial.y);
                if(!DropLineClear(center,candidate))continue;
                if(!FindDropFloor(candidate,.20f,2.8f,out var floor))continue;
                Vector3 onFloor=floor.point+Vector3.up*(DropRadius+.025f);
                if(!DropLineClear(center,onFloor+Vector3.up*.16f))continue;
                pos=onFloor;settled=true;break;
            }
            if(!settled && FindDropFloor(center,.2f,2.8f,out var fallback))
            {pos=fallback.point+Vector3.up*(DropRadius+.025f);settled=true;}
            created.Add(new DropRecord{item=stack.item,amount=stack.amount,durability=stack.Durability,
                position=pos,resting=settled,velocity=Vector3.zero,expiresUtcTicks=expiry,
                pickupAfter=Time.unscaledTime+1.1f});
        }
        internal void BlockTap() => blockUntilFrame=Time.frameCount+1;
        internal void Select(int index)
        {
            index=Mathf.Clamp(index,0,8);
            if(Model.selected!=index){Model.selected=index;Changed();}
        }
        internal void Toggle()
        {
            BlockTap();
            if(open)Close();
            else if(!Unlimited.RuntimePerformance.IsOpen)Open(NearWorkbench());
        }
        bool NearWorkbench()
        {
            Vector3 p=transform.position+Vector3.up*.85f;
            foreach(var entry in liveBlocks)
                if(entry.Value&&entry.Value.Item==ItemId.Workbench&&((Vector3)entry.Key-p).sqrMagnitude<25f)return true;
            return false;
        }
        void Open(bool workbench)
        {
            if(open)return;
            open=true;CraftWidth=workbench?3:2;
            previousLock=Cursor.lockState;previousCursor=Cursor.visible;
            Cursor.lockState=CursorLockMode.None;Cursor.visible=true;
            BlockTap();view.SetOpen(true);
        }
        internal void Close()
        {
            if(!open)return;
            Model.ReturnInputs();open=false;ActiveFurnace=null;BlockTap();
            Cursor.lockState=previousLock;Cursor.visible=previousCursor;
            view.SetOpen(false);Changed();Save();
        }
        internal void ClickSlot(bool craft,int index,bool split,bool quick)
        {
            BlockTap();
            if(!open) {if(!craft&&index<9)Select(index);return;}
            if(Model.Click(craft,index,split,quick,CraftWidth))Changed();
        }
        public static ItemId EquippedArmor(int i)=>instance && i>=0 && i<4 &&
            !instance.Model.armor[i].Empty && ItemCatalog.ArmorSlot(instance.Model.armor[i].item)==i?instance.Model.armor[i].item:ItemId.None;
        public static bool HasArmor(int i)=>EquippedArmor(i)!=ItemId.None;
        internal void ClickArmor(int i,bool quick) {
            if(!open || i<0 || i>=4)return; BlockTap();
            var slot=Model.armor[i];
            if(quick && Model.held.Empty && !slot.Empty) { if(Model.AddStack(slot)!=0)return; Model.armor[i]=default; }
            else { if(!Model.held.Empty && ItemCatalog.ArmorSlot(Model.held.item)!=i)return; Model.armor[i]=Model.held; Model.held=slot; }
            Changed();
        }
        internal void ClickFurnaceSlot(int index,bool split,bool quick)
        {
            BlockTap();
            if(open && ActiveFurnace!=null && ActiveFurnace.Click(Model,index,split,quick))Changed();
        }
        internal void IgniteFurnace()
        {
            if(!open || ActiveFurnace==null || ActiveFurnace.Lit)return;
            if(ActiveFurnace.TryIgnite()) { Changed(); foreach(var rec in furnaces) if(rec.furnace==ActiveFurnace && liveBlocks.TryGetValue(rec.cell,out var block) && block) UpdateFurnaceVisual(block,true); }
            else view.Message("Need a log, one stick and dry leaves");
        }
        internal void Craft(bool all)
        {
            if(!open||ActiveFurnace!=null)return;
            BlockTap();bool changed=false;
            if(all) {for(int i=0;i<64;i++){if(!Model.CraftOne(CraftWidth,true))break;changed=true;}}
            else changed=Model.CraftOne(CraftWidth,false);
            if(changed)Changed();
            else view.Message("No matching recipe or no room");
        }
        internal void ReturnInputs() {if(open){Model.ReturnInputs();Changed();}}
        void Changed()
        {
            if(!dirty)nextSave=Time.unscaledTime+2f;
            dirty=true;view?.Refresh();
        }
        public static ItemId ResourceFromHit(RaycastHit hit,Material surface)
        {
            if(hit.collider) {
                var painted=hit.collider.GetComponent<DensityMaterialSurface>();
                if(painted){var item=painted.ItemAt(hit.triangleIndex);if(item!=ItemId.None)return item;}
            }
            if(hit.collider) {var rock=hit.collider.GetComponentInParent<SurfaceDensityRock>();if(rock)return rock.Resource;}
            string shader=surface&&surface.shader?surface.shader.name:"";
            if(shader.IndexOf("Miststone",StringComparison.OrdinalIgnoreCase)>=0)return ItemId.MiststoneOre;
            if(shader.IndexOf("Gravel",StringComparison.OrdinalIgnoreCase)>=0)return ItemId.Gravel;
            if(shader.IndexOf("Rock V",StringComparison.OrdinalIgnoreCase)>=0)return ItemId.Stone;
            if(hit.collider&&(hit.collider.GetComponentInParent<Unlimited.Caves.CaveReplacementClip>()||
                hit.collider.GetComponentInParent<Unlimited.Caves.UndergroundCaveWorld>()))return ItemId.Stone;
            return hit.normal.y>=.58f?ItemId.Soil:ItemId.Stone;
        }
        public static void Collect(ItemId item,int count,Vector3 point)
        {
            if(!instance||!ItemCatalog.Valid(item)||count<=0)return;
            var inv=instance;
            int rest=inv.Model.Add(item,count);
            // Overflow becomes a real recoverable world pickup close to the
            // player; it is not destroyed, nor stored as an unbounded hidden stack.
            if(rest>0){
                Vector3 p=inv.transform.position+Vector3.up*.35f;
                while(rest>0) {
                    int amount=Mathf.Min(ItemCatalog.StackLimit(item),rest);rest-=amount;
                    inv.drops.Add(new DropRecord{item=item,amount=amount,position=p,pickupAfter=Time.unscaledTime+1f});
                }
                inv.view.Message("Inventory full - items dropped nearby");
            } else inv.view.Message("+"+count+" "+ItemCatalog.Name(item));
            inv.Changed();
        }
        // Exactly every second successful natural gravel excavation, independent
        // of how many units a large brush harvested. The parity survives saves.
        // Placed gravel never advances this counter.
        public static void CollectMinedMiststone(int count,Vector3 point)
        {
            if(!instance || count<=0)return;
            var inv=instance;
            bool bonus=inv.mistStoneNext;
            inv.mistStoneNext=!bonus;
            Collect(ItemId.MiststoneOre,count,point);
            if(bonus)Collect(ItemId.Stone,1,point);
            inv.Changed();
        }
        public static void CollectMinedGravel(int count,Vector3 point)
        {
            if(!instance || count<=0)return;
            var inv=instance;
            int flint=inv.flintNext?1:0;
            inv.flintNext=!inv.flintNext;
            if(count>flint)Collect(ItemId.Gravel,count-flint,point);
            if(flint>0)Collect(ItemId.Flint,flint,point);
            inv.Changed();
        }
        public static ItemId SelectedItem => instance && !instance.Model.slots[instance.Model.selected].Empty
            ? instance.Model.slots[instance.Model.selected].item : ItemId.None;
        // The hand view reuses the exact mesh/material cache of world drops.
        // It is a visual only: no inventory transfer, wear or physics.
        internal static bool TryCreateHeldVisual(ItemId id,Transform parent)
        {
            if(!instance || instance.dropGeometry==null || !parent || !ItemCatalog.Valid(id))return false;
            try
            {
                instance.dropGeometry.Create(id,parent,ItemCatalog.Placeable(id)?instance.HeldMaterialFor(id):null);
                return parent.childCount>0;
            }
            catch(Exception e)
            {
                Debug.LogWarning("[Inventory] Held item visual: "+e.Message);
                return false;
            }
        }
        public static void CombatWarning(string message) { if(instance)instance.view?.CombatWarning(message); }
        public static bool TryEatHealSlice()
        {
            if(!instance || BlocksWorldInput || SelectedItem!=ItemId.HealSlice || Unlimited.RuntimePerformance.IsOpen)return false;
            var combat=instance.GetComponent<Unlimited.Mobs.PlayerCombat>();
            if(!combat || !combat.CanConsumeHealing || !instance.Model.ConsumeSelected(ItemId.HealSlice))return false;
            combat.Heal(200);
            instance.Changed();return true;
        }
        public static void WearSelectedTool()
        {
            if(!instance)return;
            var id=SelectedItem;
            if(instance.Model.WearSelected(out bool broken)){
                instance.Changed();
                if(broken)instance.view.Message(ItemCatalog.Name(id)+" broke");
            }
        }
        public static void BuildMessage(string message) { if(instance)instance.view?.Message(message); }
        internal static bool CanSpend(ItemId id,int count) => instance && instance.Model.CanSpendSelected(id,count);
        internal static bool Spend(ItemId id,int count) {
            if(!instance || !instance.Model.SpendSelected(id,count))return false;
            if(count>0)instance.Changed();
            return true;
        }
        internal static Material SharedMaterial(ItemId id) => instance ? instance.MaterialFor(id) : null;
        public static bool HasSelectedBlock => instance && ItemCatalog.Placeable(instance.Model.slots[instance.Model.selected].item)
            && !instance.Model.slots[instance.Model.selected].Empty;
        public static bool TryPlaceSelected(Vector3 center,Camera cam)
        {
            if(!instance||!HasSelectedBlock){BuildMessage("Select a building material");return false;}
            // A new explicit click supersedes any older deferred request.
            instance.jumpPlacementPending=false;
            return instance.PlaceSelectedNow(center,cam,true);
        }
        void TickJumpPlacement()
        {
            if(!jumpPlacementPending)return;
            if(!player || !player.IsJumping || player.IsFlying || player.IsWaitingForWorld ||
                BlocksWorldInput || Unlimited.RuntimePerformance.IsOpen || !HasSelectedBlock ||
                SelectedItem!=pendingJumpItem ||
                !GridBrush.IsUnderfoot(GetComponent<CharacterController>(),pendingJumpCell))
            {jumpPlacementPending=false;return;}
            // Wait for the current jump, not a held mouse button or a second click.
            if(GridBrush.OverlapsPlayer(pendingJumpCell,pendingJumpCamera))return;
            jumpPlacementPending=false;
            PlaceSelectedNow(pendingJumpCell,pendingJumpCamera,false);
        }
        // Only smooth terrain beneath a jump-placement may be partly inside
        // the lower portion of a one-metre cell. Never ignore another block,
        // rock, tree, mob, or a surface reaching the top of the new block.
        static bool TerrainBelowBlock(Collider collider,Vector3 center)
        {
            if(collider.GetComponentInParent<SurfaceDensityRock>() ||
                collider.GetComponentInParent<InventoryPlacedBlock>() ||
                collider.GetComponentInParent<Unlimited.Vegetation.TreeDamagePreview>() ||
                collider.GetComponentInParent<Unlimited.Mobs.TestMonster>())return false;
            float top=center.y+.5f;
            var terrain=collider as TerrainCollider;
            if(!terrain && !collider.GetComponentInParent<HybridDensityPatchProbe>())return false;
            bool sampled=false;
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++)
            {
                Vector3 point=center+new Vector3(x*.43f,0,z*.43f);
                if(terrain)
                {
                    var data=terrain.terrainData;
                    if(!data)return false;
                    Vector3 o=terrain.transform.position;
                    float u=(point.x-o.x)/data.size.x,v=(point.z-o.z)/data.size.z;
                    if(u<0||u>1||v<0||v>1)continue;
                    sampled=true;
                    if(o.y+data.GetInterpolatedHeight(u,v)>=top-.035f)return false;
                }
                else
                {
                    if(!collider.Raycast(new Ray(new Vector3(point.x,top+3f,point.z),Vector3.down),out var floor,4f))continue;
                    sampled=true;
                    if(floor.point.y>=top-.035f)return false;
                }
            }
            return sampled;
        }
        bool PlaceSelectedNow(Vector3 center,Camera cam,bool deferIfBlocked)
        {
            if(!HasSelectedBlock)return false;
            var inv=this;var key=Vector3Int.RoundToInt(center);center=key;
            var id=inv.Model.slots[inv.Model.selected].item;
            if(inv.blocks.ContainsKey(key)||!HybridDensityPatchProbe.StartupAreaReady(center,.5f))return false;
            var capsule=GetComponent<CharacterController>();
            bool underfoot=player && player.IsJumping && !player.IsFlying && GridBrush.IsUnderfoot(capsule,center);
            if(GridBrush.OverlapsPlayer(center,cam))
            {
                if(underfoot && deferIfBlocked)
                {
                    jumpPlacementPending=true;pendingJumpCell=center;
                    pendingJumpItem=id;pendingJumpCamera=cam;
                }
                return false;
            }
            Physics.SyncTransforms();
            foreach(var hit in Physics.OverlapBox(center,Vector3.one*.45f,Quaternion.identity,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                if(!hit || !hit.enabled)continue;
                // The precise capsule check above is authoritative for self.
                if(hit.transform==transform || hit.transform.IsChildOf(transform))continue;
                if(underfoot && TerrainBelowBlock(hit,center))continue;
                return false;
            }
            var rec=new BlockRecord{cell=key,item=id,furnace=id==ItemId.Furnace?new FurnaceState():null};
            inv.blocks.Add(key,rec);
            try {
                inv.SpawnBlock(rec);
                if(!inv.Model.ConsumeSelected(id))throw new InvalidOperationException("Selected stack changed");
            } catch(Exception e){
                inv.blocks.Remove(key);inv.RemoveLiveBlock(key);Debug.LogWarning("[Inventory] Place: "+e.Message);return false;
            }
            if(rec.furnace!=null)inv.furnaces.Add(rec);
            inv.Changed();
            return true;
        }
        public static bool BreakBlock(InventoryPlacedBlock block)
        {
            if(!instance||!block)return false;
            var inv=instance;
            if(!inv.blocks.TryGetValue(block.Cell,out var rec))return false;
            inv.blocks.Remove(block.Cell);
            if(rec.furnace!=null) {
                if(inv.ActiveFurnace==rec.furnace)inv.Close();
                inv.furnaces.Remove(rec);
                foreach(var stack in rec.furnace.slots)
                    if(!stack.Empty)Collect(stack.item,stack.amount,block.transform.position);
            }
            ItemId id=block.Item;Vector3 point=block.transform.position;
            inv.RemoveLiveBlock(block.Cell);
            Collect(id,1,point);inv.Changed();return true;
        }
        public static bool OpenWorkbench(InventoryPlacedBlock block)
        {
            if(!instance||!block||block.Item!=ItemId.Workbench)return false;
            if((block.transform.position-(instance.transform.position+Vector3.up*.85f)).sqrMagnitude>25f)
            {instance.view.Message("Move closer to the workbench");return true;}
            instance.Open(true);return true;
        }
        public static bool OpenFurnace(InventoryPlacedBlock block)
        {
            if(!instance||!block||block.Item!=ItemId.Furnace)return false;
            var inv=instance;
            if((block.transform.position-(inv.transform.position+Vector3.up*.85f)).sqrMagnitude>25f)
            {inv.view.Message("Move closer to the furnace");return true;}
            if(!inv.open && inv.blocks.TryGetValue(block.Cell,out var rec) && rec.furnace!=null) {
                inv.ActiveFurnace=rec.furnace;inv.Open(false);
            }
            return true;
        }
        Material HeldMaterialFor(ItemId id)
        {
            if(heldMats.TryGetValue(id,out var mat)&&mat)return mat;
            var source=MaterialFor(id);
            var shader=Resources.Load<Shader>("UnlimitedInventoryBlocks");
            if(shader && shader.isSupported)
            {
                // Only moving items use object-space mapping; never modify
                // a shared terrain or placed block material.
                if(source.shader==shader)mat=new Material(source);
                else
                {
                    mat=new Material(shader);
                    mat.SetColor("_Tint",ItemCatalog.Tint(id));
                    mat.SetFloat("_Kind",(float)id);
                    BindBuildTexture(mat,id);
                }
                mat.SetFloat("_ObjectProjection",1f);
            }
            else
            {
                var lit=Shader.Find("Universal Render Pipeline/Lit");
                if(!lit)throw new InvalidOperationException("Held item shader missing");
                mat=new Material(lit);
                mat.SetColor("_BaseColor",ItemCatalog.Tint(id));BindBuildTexture(mat,id);
            }
            mat.name="Local held "+ItemCatalog.Name(id);
            heldMats[id]=mat;ownedMats.Add(mat);return mat;
        }
        Material MaterialFor(ItemId id)
        {
            if(mats.TryGetValue(id,out var mat)&&mat)return mat;
            if(id==ItemId.Gravel) mat=Resources.Load<Material>("UnlimitedSurfaceGravel");
            else if(id==ItemId.Stone)mat=Resources.Load<Material>("UnlimitedCaveRock");
            if(mat && (!mat.shader || !mat.shader.isSupported))mat=null;
            if(!mat) {
                var shader=Resources.Load<Shader>(id==ItemId.MiststoneOre?"UnlimitedSurfaceMiststone":"UnlimitedInventoryBlocks");
                if(!shader || !shader.isSupported)shader=Shader.Find("Universal Render Pipeline/Lit");
                if(!shader)throw new InvalidOperationException("Inventory block shader missing");
                mat=new Material(shader){name="Inventory "+ItemCatalog.Name(id)};
                if(mat.HasProperty("_Tint"))mat.SetColor("_Tint",ItemCatalog.Tint(id));
                if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",ItemCatalog.Tint(id));
                if(mat.HasProperty("_Kind"))mat.SetFloat("_Kind",(float)id);
                BindBuildTexture(mat,id);
                ownedMats.Add(mat);
            }
            mats[id]=mat;return mat;
        }
        // These maps are baked from the original procedural material equations.
        // No dependency on a heavy GLSL-to-HLSL port or external textures.
        static void BindBuildTexture(Material mat,ItemId id)
        {
            string name;
            Vector2 scale;
            switch(id) {
                case ItemId.Soil: name="Soil";scale=Vector2.one;break;
                case ItemId.Log: name="Bark";scale=Vector2.one;break;
                case ItemId.Planks:
                case ItemId.Workbench:
                case ItemId.WoodLattice: name="Planks";scale=new Vector2(1f/2.571429f,.5f);break;
                case ItemId.Furnace: name="StoneBrick";scale=new Vector2(1f/4.8f,1f/2.4f);break;
                case ItemId.StoneBrick: name="StoneBrick";scale=new Vector2(1f/1.6f,1f/.8f);break;
                default:return;
            }
            var albedo=Resources.Load<Texture2D>("UnlimitedBuildTextures/"+name);
            var normalMap=Resources.Load<Texture2D>("UnlimitedBuildTextures/"+name+"Normal");
            if(!albedo || !normalMap) {
                Debug.LogWarning("[Inventory] Build texture missing: "+name);
                return;
            }
            if(mat.HasProperty("_BuildColor") && mat.HasProperty("_BuildNormal")) {
                mat.SetTexture("_BuildColor",albedo);
                mat.SetTexture("_BuildNormal",normalMap);
                mat.SetVector("_BuildUVScale",new Vector4(scale.x,scale.y,0,0));
                mat.SetFloat("_UseBuildTexture",1);
            } else if(mat.HasProperty("_BaseMap")) {
                // Supported URP/Lit fallback: sample the RGB map, never a pink
                // unsupported shader. Its projection follows the mesh UVs.
                mat.SetTexture("_BaseMap",albedo);
                mat.SetColor("_BaseColor",id==ItemId.Planks?new Color(3f,3f,3f,1):id==ItemId.Workbench?new Color(1.25f,.95f,.65f,1):Color.white);
                mat.SetTextureScale("_BaseMap",scale);
            }
        }
        void SpawnBlock(BlockRecord rec)
        {
            if(liveBlocks.ContainsKey(rec.cell))return;
            var mat=MaterialFor(rec.item);
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name=ItemCatalog.Name(rec.item)+" "+rec.cell;go.transform.SetParent(worldRoot.transform,false);
            go.transform.position=rec.cell;
            go.GetComponent<MeshRenderer>().sharedMaterial=mat;
            var marker=go.AddComponent<InventoryPlacedBlock>();marker.Cell=rec.cell;marker.Item=rec.item;
            liveBlocks.Add(rec.cell,marker);
            if(rec.furnace!=null)UpdateFurnaceVisual(marker,rec.furnace.Lit);
        }
        readonly Dictionary<InventoryPlacedBlock,bool> furnaceVisualStates=new Dictionary<InventoryPlacedBlock,bool>();
        MaterialPropertyBlock furnaceVisualProperties;
        static readonly int FurnaceLitId=Shader.PropertyToID("_FurnaceLit");
        Material fireMaterial;
        void EnsureFireOverlay(InventoryPlacedBlock block,bool lit)
        {
            var child=block.transform.Find("Furnace fire overlay");
            if(!child && lit) {
                if(!fireMaterial) {
                    var shader=Resources.Load<Shader>("UnlimitedFurnaceFire");
                    if(!shader || !shader.isSupported)return;
                    fireMaterial=new Material(shader);ownedMats.Add(fireMaterial);
                }
                var go=GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name="Furnace fire overlay";go.transform.SetParent(block.transform,false);
                go.transform.localPosition=new Vector3(0,0,.503f);
                go.transform.localRotation=Quaternion.identity;
                go.transform.localScale=Vector3.one;
                var collider=go.GetComponent<Collider>();if(collider){collider.enabled=false;Destroy(collider);}
                var r=go.GetComponent<MeshRenderer>();r.sharedMaterial=fireMaterial;
                r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;r.receiveShadows=false;
                child=go.transform;
            }
            if(child)child.gameObject.SetActive(lit);
        }
        void UpdateFurnaceVisual(InventoryPlacedBlock block,bool lit)
        {
            if(furnaceVisualStates.TryGetValue(block,out bool previous)&&previous==lit)return;
            var renderer=block.GetComponent<MeshRenderer>();
            if(!renderer)return;
            // Unity native objects must be created on the main thread, not
            // in a MonoBehaviour field initializer.
            if(furnaceVisualProperties==null)furnaceVisualProperties=new MaterialPropertyBlock();
            renderer.GetPropertyBlock(furnaceVisualProperties);
            furnaceVisualProperties.SetFloat(FurnaceLitId,lit?1f:0f);
            renderer.SetPropertyBlock(furnaceVisualProperties);
            EnsureFireOverlay(block,lit);
            furnaceVisualStates[block]=lit;
        }
        void RemoveLiveBlock(Vector3Int key)
        {
            if(liveBlocks.TryGetValue(key,out var live)){
                if(live){furnaceVisualStates.Remove(live);live.gameObject.SetActive(false);Destroy(live.gameObject);}
                liveBlocks.Remove(key);
            }
        }
        void RefreshWorld()
        {
            Vector3 p=transform.position;
            const float radius=160f, unload=172f;
            removeBlocks.Clear();
            foreach(var item in liveBlocks)if(!item.Value||((Vector3)item.Key-p).sqrMagnitude>unload*unload)removeBlocks.Add(item.Key);
            foreach(var key in removeBlocks)RemoveLiveBlock(key);
            queue.Clear();queueIndex=0;
            foreach(var entry in blocks)if(!liveBlocks.ContainsKey(entry.Key)&&((Vector3)entry.Key-p).sqrMagnitude<=radius*radius)queue.Add(entry.Key);
            queue.Sort((a,b)=>((Vector3)a-p).sqrMagnitude.CompareTo(((Vector3)b-p).sqrMagnitude));
            long now=DateTime.UtcNow.Ticks;
            for(int i=drops.Count-1;i>=0;i--){
                var drop=drops[i];
                if(drop.Expired(now)){RemoveDropAt(i);continue;}
                float distance=(drop.position-p).sqrMagnitude;
                if(distance>unload*unload)RemoveDropVisual(drop);
                else if(distance<radius*radius && (!liveDrops.TryGetValue(drop,out var existing) || !existing))
                    TrySpawnDropVisual(drop);
                if(distance<24f*24f && drop.resting &&
                   !FindDropFloor(drop.position,.04f,DropRadius+.10f,out _))drop.resting=false;
            }
        }
        void TrySpawnDropVisual(DropRecord drop)
        {
            try{SpawnDropVisual(drop);}
            catch(Exception e){Debug.LogWarning("[Inventory] Drop visual: "+e.Message);}
        }
        void SpawnDropVisual(DropRecord drop) {
            if(liveDrops.TryGetValue(drop,out var current) && current)return;
            liveDrops.Remove(drop);
            var go=new GameObject("Pickup "+ItemCatalog.Name(drop.item));
            go.layer=2;go.transform.SetParent(worldRoot.transform,false);go.transform.position=drop.position;
            try {
                dropGeometry.Create(drop.item,go.transform,ItemCatalog.Placeable(drop.item)?MaterialFor(drop.item):null);
                if(go.transform.childCount==0)throw new InvalidOperationException("No pickup visual");
                drop.visualOffset=go.transform.GetChild(0).localPosition;
                liveDrops.Add(drop,go);
            } catch { Destroy(go);throw; }
        }
        bool IgnoreDropCollider(Collider c)
        {
            return !c || !c.enabled || c.transform.IsChildOf(transform) ||
                (worldRoot && c.transform.IsChildOf(worldRoot.transform) && !c.GetComponentInParent<InventoryPlacedBlock>()) ||
                c.GetComponentInParent<Unlimited.Mobs.TestMonster>();
        }
        bool CastDrop(Vector3 origin,Vector3 direction,float distance,out RaycastHit best)
        {
            best=default;
            int n=Physics.SphereCastNonAlloc(origin,DropRadius,direction,dropHits,distance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            RaycastHit[] hits=dropHits;
            if(n==dropHits.Length){hits=Physics.SphereCastAll(origin,DropRadius,direction,distance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);n=hits.Length;}
            float closest=float.PositiveInfinity;
            for(int i=0;i<n;i++)
            {
                var hit=hits[i];
                if(IgnoreDropCollider(hit.collider) || hit.distance>=closest)continue;
                closest=hit.distance;best=hit;
            }
            return best.collider;
        }
        bool FindDropFloor(Vector3 p,float above,float below,out RaycastHit best)
        {
            best=default;
            Vector3 origin=p+Vector3.up*above;
            float length=above+below;
            int n=Physics.RaycastNonAlloc(origin,Vector3.down,dropHits,length,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            RaycastHit[] hits=dropHits;
            if(n==dropHits.Length){hits=Physics.RaycastAll(origin,Vector3.down,length,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);n=hits.Length;}
            float closest=float.PositiveInfinity;
            for(int i=0;i<n;i++)
            {
                var h=hits[i];
                if(IgnoreDropCollider(h.collider)||h.normal.y<.45f||h.distance>=closest)continue;
                closest=h.distance;best=h;
            }
            return best.collider;
        }
        bool DropLineClear(Vector3 from,Vector3 to)
        {
            Vector3 delta=to-from;float len=delta.magnitude;
            if(len<.02f)return true;
            // Don't treat a contact with the tiny endpoint as a wall,
            // and do not let mobs or pickup representations block collection.
            float distance=Mathf.Max(0f,len-.065f);
            int n=Physics.RaycastNonAlloc(from,delta/len,dropHits,distance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            RaycastHit[] hits=dropHits;
            if(n==dropHits.Length){hits=Physics.RaycastAll(from,delta/len,distance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);n=hits.Length;}
            for(int i=0;i<n;i++)if(!IgnoreDropCollider(hits[i].collider))return false;
            return true;
        }
        void MarkDropDirty()
        {
            if(!dirty)nextSave=Time.unscaledTime+2f;
            dirty=true;
        }
        void TickDrops()
        {
            if(player && player.IsWaitingForWorld)return;
            float dt=Mathf.Min(Time.deltaTime,.05f);
            Vector3 feet=transform.position,center=feet+Vector3.up*.75f;
            long now=DateTime.UtcNow.Ticks;
            bool pickedAny=false;
            for(int i=drops.Count-1;i>=0;i--)
            {
                var drop=drops[i];
                if(drop.Expired(now)){RemoveDropAt(i);continue;}
                // The pickup is a data record, not its renderer. A visual
                // may be unloaded, destroyed or awaiting an import retry.
                float dist=(drop.position-center).sqrMagnitude;
                if(dist>24f*24f)continue;
                if(HybridDensityPatchProbe.StartupAreaReady(drop.position,.25f))
                {
                    // Recover drops touching or slightly embedded in terrain.
                    // A spherecast starting inside a collider cannot find
                    // that collider; the separate downward probe can.
                    if(!drop.resting && drop.velocity.y<=0f && FindDropFloor(drop.position,.42f,.30f,out var support) &&
                        drop.position.y<=support.point.y+DropRadius+.025f)
                    {
                        Vector3 placed=support.point+Vector3.up*(DropRadius+.025f);
                        if((placed-drop.position).sqrMagnitude>.000001f || !drop.resting)
                        {drop.position=placed;drop.velocity=Vector3.zero;drop.resting=true;MarkDropDirty();}
                    }
                    if(!drop.resting && dt>0f)
                    {
                        // Don't fall into unloaded world geometry. Preserve
                        // the last known position until floor data arrives.
                        if(FindDropFloor(drop.position,.45f,32f,out _))
                        {
                            drop.velocity+=Vector3.down*(18f*dt);
                            Vector3 step=drop.velocity*dt;
                            if(step.sqrMagnitude>.0000001f && CastDrop(drop.position,step.normalized,step.magnitude,out var hit))
                            {
                                if(hit.normal.y>.45f && drop.velocity.y<=0f)
                                {drop.position=hit.point+Vector3.up*(DropRadius+.025f);drop.resting=true;drop.velocity=Vector3.zero;}
                                else
                                {drop.position+=step.normalized*Mathf.Max(0,hit.distance-.015f);drop.velocity=Vector3.ProjectOnPlane(drop.velocity,hit.normal)*.35f;}
                            }
                            else drop.position+=step;
                            MarkDropDirty();
                        }
                        else drop.velocity=Vector3.zero;
                    }
                }
                Vector3 pickup=drop.position+Vector3.up*.20f;
                // Recompute after physics; use a raised pickup point rather
                // than a cast terminating on the ground at the old position.
                float dx=pickup.x-feet.x,dz=pickup.z-feet.z;
                bool near=dx*dx+dz*dz<=PickupRadius*PickupRadius &&
                    pickup.y>=feet.y-.45f && pickup.y<=feet.y+2f;
                if(near && Time.unscaledTime>=drop.pickupAfter && Model.Capacity(drop.item)>0 &&
                    (DropLineClear(center,pickup) || DropLineClear(feet+Vector3.up*.35f,pickup)))
                {
                    int left=Model.AddStack(drop.Stack);
                    int picked=drop.amount-left;
                    if(picked>0)
                    {
                        drop.amount=left;pickedAny=true;MarkDropDirty();
                        view?.Message("+"+picked+" "+ItemCatalog.Name(drop.item));
                    }
                    if(left==0){RemoveDropAt(i);continue;}
                }
                if(!liveDrops.TryGetValue(drop,out var go)||!go || go.transform.childCount==0)continue;
                go.transform.position=drop.position;
                var child=go.transform.GetChild(0);
                float phase=Time.time*2.5f+drop.position.x;
                var spin=Quaternion.Euler(0,Time.time*55f+drop.position.z*17f,0);
                child.localRotation=spin;
                child.localPosition=spin*drop.visualOffset+Vector3.up*(drop.resting?.13f+Mathf.Sin(phase)*.035f:0f);
            }
            if(pickedAny)Changed();
        }
        void RemoveDropAt(int index)
        {
            RemoveDropVisual(drops[index]);drops.RemoveAt(index);MarkDropDirty();
        }
        void RemoveDropVisual(DropRecord drop)
        {
            if(liveDrops.TryGetValue(drop,out var go)){if(go){go.SetActive(false);Destroy(go);}liveDrops.Remove(drop);}
        }
        void Load()
        {
            try {
                if(!File.Exists(savePath))return;
                var s=JsonUtility.FromJson<SaveData>(File.ReadAllText(savePath));
                if(s==null||s.version!=1||s.slots==null||s.slots.Length!=36||s.craft==null||s.craft.Length!=9)
                    throw new IOException("Invalid inventory save");
                if(s.armor!=null && s.armor.Length==4) { Model.armor=s.armor; for(int i=0;i<4;i++)Model.armor[i].Normalize(); }
                Model.slots=s.slots;Model.craft=s.craft;Model.held=s.held;Model.held.Normalize();
                Model.selected=Mathf.Clamp(s.selected,0,8);
                flintNext=s.flintNext;mistStoneNext=s.mistStoneNext;
                for(int i=0;i<Model.slots.Length;i++)Model.slots[i].Normalize();
                for(int i=0;i<Model.craft.Length;i++)Model.craft[i].Normalize();
                if(s.blocks!=null)foreach(var b in s.blocks)if(b!=null&&ItemCatalog.Placeable(b.item)) {
                    if(b.item==ItemId.Furnace) {
                        if(b.furnace==null)b.furnace=new FurnaceState();
                        b.furnace.Normalize();
                    } else b.furnace=null;
                    blocks[b.cell]=b;
                }
                foreach(var b in blocks.Values)if(b.furnace!=null)furnaces.Add(b);
                if(s.drops!=null)foreach(var d in s.drops)if(d!=null&&ItemCatalog.Valid(d.item)&&d.amount>0&&d.amount<=ItemCatalog.StackLimit(d.item))
                {
                    if(d.Expired(DateTime.UtcNow.Ticks)){MarkDropDirty();continue;}
                    d.pickupAfter=Time.unscaledTime+.35f;drops.Add(d);
                }
            }catch(Exception e){saveBlocked=true;Debug.LogError("[Inventory] Original save protected: "+e.Message);}
        }
        void Save()
        {
            if(!dirty||saveBlocked||string.IsNullOrEmpty(savePath))return;
            nextSave=Time.unscaledTime+5;
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(savePath));
                var s=new SaveData{slots=Model.slots,craft=Model.craft,armor=Model.armor,held=Model.held,selected=Model.selected,
                    blocks=new List<BlockRecord>(blocks.Values),drops=drops,flintNext=flintNext,mistStoneNext=mistStoneNext};
                string temp=savePath+".tmp";
                File.WriteAllText(temp,JsonUtility.ToJson(s));
                if(File.Exists(savePath))File.Replace(temp,savePath,savePath+".bak");else File.Move(temp,savePath);
                dirty=false;
            }catch(Exception e){Debug.LogWarning("[Inventory] Save: "+e.Message);}
        }
        void OnApplicationPause(bool pause){if(pause)Save();}
        void OnApplicationQuit(){Save();}
        void OnDestroy(){
            if(instance!=this)return;
            Save();
            if(open){Cursor.lockState=previousLock;Cursor.visible=previousCursor;}
            dropGeometry?.Dispose();view?.Dispose();if(worldRoot)Destroy(worldRoot);
            foreach(var m in ownedMats)if(m)Destroy(m);
            instance=null;
        }
    }
}
