#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Unlimited.Items
{
    internal static class InventoryAudit
    {
        [MenuItem("Unlimited/Inventory/Test inventory and recipes")]
        static void Run()
        {
            var m=new InventoryModel();
            Check(m.Add(ItemId.Log,70)==0 && m.slots[0].amount==64 && m.slots[1].amount==6,"stack limit");
            Check(m.Click(false,1,true,false,2) && m.held.amount==3 && m.slots[1].amount==3,"split");
            Check(m.Click(true,0,true,false,2) && m.craft[0].amount==1,"single placement");
            Check(m.CraftOne(2,true) && m.craft[0].Empty,"log recipe");
            Check(m.held.amount==2 && m.Capacity(ItemId.Planks)==34*64-4,"craft output");
            m.ReturnInputs();
            Check(m.held.Empty,"return held");
            foreach(var r in RecipeBook.All)
            {
                var test=new InventoryModel();
                for(int y=0;y<r.height;y++)for(int x=0;x<r.width;x++)
                {
                    var id=r.inputs[x+y*r.width];
                    if(id!=ItemId.None)test.craft[x+y*3]=new ItemStack(id,2);
                }
                if(r.width==3||r.height==3)Check(!test.CraftOne(2,true),"bench restriction");
                Check(test.CraftOne(3,true),"recipe "+r.output.item);
                foreach(var stack in test.craft)Check(stack.Empty||stack.amount==1,"exact consumption");
                Check(test.slots[0].item==r.output.item&&test.slots[0].amount==r.output.amount,"recipe amount");
            }
            var full=new InventoryModel();
            for(int i=0;i<36;i++)full.slots[i]=new ItemStack(ItemId.Stone,64);
            full.craft[0]=new ItemStack(ItemId.Log,1);
            Check(!full.CraftOne(2,true)&&full.craft[0].amount==1,"full inventory preserves inputs");
            Check(full.Add(ItemId.Stone,5)==5,"overflow");
            Check(full.ConsumeSelected(ItemId.Stone)&&full.slots[0].amount==63,"place consumes block");
            var builder=new InventoryModel();
            builder.slots[0]=new ItemStack(ItemId.Planks,3);
            builder.slots[7]=new ItemStack(ItemId.Planks,5);
            builder.slots[10]=new ItemStack(ItemId.Stone,20);
            Check(!builder.SpendSelected(ItemId.Planks,9)&&builder.slots[0].amount==3&&builder.slots[7].amount==5,"insufficient material must be atomic");
            Check(!builder.SpendSelected(ItemId.Stone,1)&&builder.slots[10].amount==20,"selected material only");
            Check(builder.SpendSelected(ItemId.Planks,4)&&builder.slots[0].Empty&&builder.slots[7].amount==4,"selected stack first, extra identical resource");
            Check(!builder.CanSpendSelected(ItemId.Planks,1),"empty hand cannot build");
            var tools=new InventoryModel();
            Check(tools.Add(ItemId.FlintPickaxe,2)==0&&tools.slots[0].amount==1&&tools.slots[1].amount==1,"nonstackable tools");
            Check(!ItemCatalog.Placeable(ItemId.FlintPickaxe)&&!ItemCatalog.Placeable(ItemId.Flint),"not building blocks");
            Check(ItemCatalog.MiningSeconds(ItemId.Soil,ItemId.None)==10f,"hand soil time");
            Check(ItemCatalog.MiningSeconds(ItemId.Log,ItemId.None)==10f,"hand wood time");
            Check(ItemCatalog.MiningSeconds(ItemId.Gravel,ItemId.FlintPickaxe)==4f,"pickaxe gravel time");
            Check(ItemCatalog.MiningSeconds(ItemId.Stone,ItemId.FlintPickaxe)==4f,"pickaxe stone time");
            Check(ItemCatalog.MiningSeconds(ItemId.Gravel,ItemId.None)==10f,"hand gravel time unchanged");
            Check(ItemCatalog.MiningSeconds(ItemId.Gravel,ItemId.FlintShovel)==4f,"shovel gravel time");
            foreach(ItemId material in Enum.GetValues(typeof(ItemId))) {
                if(!ItemCatalog.Placeable(material))continue;
                var preferred=ItemCatalog.PreferredTool(material);
                Check(preferred!=ItemId.None,"material tool mapping "+material);
                foreach(ItemId tool in Enum.GetValues(typeof(ItemId))) {
                    if(!ItemCatalog.IsTool(tool))continue;
                    float expected=ItemCatalog.IsMantisTool(tool)?2f/3.375f:ItemCatalog.IsIronTool(tool)?2f/2.25f:(ItemCatalog.IsBloodstoneTool(tool)||ItemCatalog.IsBronzeTool(tool))?2f/1.5f:ItemCatalog.IsCrabTool(tool)?2f:ItemCatalog.IsMistTool(tool)?3f:(tool==preferred || (material==ItemId.Gravel && tool==ItemId.FlintShovel))?4f:(material==ItemId.Soil||material==ItemId.Gravel?10f:20f);
                    if(material==ItemId.Log)expected*=.5f;
                    Check(ItemCatalog.MiningSeconds(material,tool)==expected,"correct tool only: "+material+" / "+tool);
                }
            }
            Check(ItemCatalog.CanMine(ItemId.MiststoneOre,ItemId.FlintPickaxe),"miststone pickaxe");
            Check(ItemCatalog.MiningSeconds(ItemId.MiststoneOre,ItemId.FlintPickaxe)==4f,"miststone time");
            foreach(ItemId id in Enum.GetValues(typeof(ItemId)))
                if(ItemCatalog.PickaxeTier(id)==0)Check(!ItemCatalog.CanMine(ItemId.MiststoneOre,id),"miststone rejects "+id);
            Check(ItemCatalog.CanMine(ItemId.MiststoneOre,ItemId.MistPickaxe)&&ItemCatalog.MiningSeconds(ItemId.MiststoneOre,ItemId.MistPickaxe)==3f,"mist pickaxe ore");
            foreach(var r in RecipeBook.All)if(ItemCatalog.IsTool(r.output.item))
                Check(r.output.Durability==ItemCatalog.MaxDurability(r.output.item),"new recipe creates full durability");
            TestWear(ItemId.FlintPickaxe,15);
            TestWear(ItemId.MistPickaxe,150);
            TestWear(ItemId.BloodstonePickaxe,150);
            TestBloodstone();
            TestCrab();
            TestBronzeAndOre();
            TestIron();
            TestFoxPelt();
            TestChests();
            Check(Mathf.Approximately(ItemCatalog.ToolCombatMultiplier(ItemId.BloodstoneSword),
                1.5f*ItemCatalog.ToolCombatMultiplier(ItemId.CrabSword)),"bloodstone sword relation");
            foreach(ItemId resource in Enum.GetValues(typeof(ItemId))) {
                if(!ItemCatalog.Placeable(resource) && resource!=ItemId.MiststoneOre)continue;
                for(int shape=0;shape<5;shape++){
                    var blood=(ItemId)((int)ItemId.BloodstonePickaxe+shape);
                    var crab=(ItemId)((int)ItemId.CrabPickaxe+shape);
                    if(!ItemCatalog.CanMine(resource,blood))continue;
                    Check(Mathf.Approximately(ItemCatalog.MiningSeconds(resource,blood)*1.5f,
                        ItemCatalog.MiningSeconds(resource,crab)),"bloodstone harvest relation "+resource+" "+blood);
                    Check(Mathf.Approximately(ItemCatalog.ToolCombatMultiplier(blood),
                        1.5f*ItemCatalog.ToolCombatMultiplier(crab)),"bloodstone combat relation "+blood);
                }
            }
            TestBeetleAndMagic();
            TestMantisAndEquipmentRecovery();
            foreach(ItemId id in Enum.GetValues(typeof(ItemId)))if(ItemCatalog.IsTool(id))
                Check(ItemCatalog.MaxDurability(id)==(ItemCatalog.IsStaff(id)?1000:(ItemCatalog.IsIronTool(id)||ItemCatalog.IsMantisTool(id))?300:ItemCatalog.IsBronzeTool(id)?200:ItemCatalog.IsCrabTool(id)?750:ItemCatalog.IsAlloyTool(id)?150:15),"tool durability "+id);
            var legacy=JsonUtility.FromJson<ItemStack>("{\"item\":13,\"amount\":1}");
            legacy.Normalize();Check(legacy.Durability==15,"migrate old tool save");
            TestFurnaceFacing();
            TestFurnace(false);
            TestFurnace(true);
            var frames=new FurnaceState();
            frames.slots[FurnaceState.Fuel]=new ItemStack(ItemId.Log,1);
            frames.slots[FurnaceState.IgnitionA]=new ItemStack(ItemId.Stick,1);
            frames.slots[FurnaceState.IgnitionB]=new ItemStack(ItemId.DryLeaves,1);
            frames.slots[FurnaceState.Ore]=new ItemStack(ItemId.MiststoneOre,4);
            Check(frames.TryIgnite(),"frame test ignite");
            for(int i=0;i<1201;i++)frames.Tick(1d/60d);
            Check(!frames.Lit&&frames.slots[FurnaceState.Output].amount==4,"one log smelts four ores at 60 FPS");
            Debug.Log("[Inventory] PASS: stacks, recipes, tools, mining, placement, miststone, furnace and save roundtrip");
        }
        static void TestChests()
        {
            Check((int)ItemId.WoodenChest==93 && ItemCatalog.Placeable(ItemId.WoodenChest) &&
                !ItemCatalog.IsArmor(ItemId.WoodenChest) && ItemCatalog.StackLimit(ItemId.WoodenChest)==64,
                "stable chest ID and stack rules");
            var craft=new InventoryModel();
            for(int i=0;i<9;i++)if(i!=4)craft.craft[i]=new ItemStack(ItemId.Planks,1);
            Check(!craft.CraftOne(2,true),"chest needs a workbench");
            craft.craft[4]=new ItemStack(ItemId.Planks,1);
            Check(!craft.CraftOne(3,true),"chest recipe centre must be empty");
            craft.craft[4]=default;
            Check(craft.CraftOne(3,true) && craft.slots[0].item==ItemId.WoodenChest &&
                craft.slots[0].amount==1,"eight planks craft one chest");
            foreach(var slot in craft.craft)Check(slot.Empty,"all eight planks consumed");
            for(int facing=0;facing<4;facing++){
                var states=new System.Collections.Generic.Dictionary<Vector3Int,ChestState>();
                var first=new Vector3Int(-17,21,-32);
                var side=ChestState.Side(facing);
                ChestState Get(Vector3Int cell)=>states.TryGetValue(cell,out var state)?state:null;
                Check(ChestState.TryPlacement(first,facing,Get,out int f0)&&f0==facing,"first chest facing");
                states[first]=new ChestState{facing=f0};
                Check(ChestState.Row(first,Get).Count==1,"one section");
                // Players can connect from a different camera angle.
                Check(ChestState.TryPlacement(first+side,(facing+1)%4,Get,out int f1)&&f1==facing,"side neighbour aligns");
                states[first+side]=new ChestState{facing=f1};
                Check(ChestState.Row(first,Get).Count==2,"two sections");
                Check(ChestState.TryPlacement(first+side*2,(facing+2)%4,Get,out int f2)&&f2==facing,"third section aligns");
                states[first+side*2]=new ChestState{facing=f2};
                for(int i=0;i<3;i++){
                    var row=ChestState.Row(first+side*i,Get);Check(row.Count==3,"open triple from any section");
                    for(int j=0;j<3;j++)Check(row[j]==first+side*j,"stable slot order");
                }
                Check(!ChestState.TryPlacement(first+side*3,facing,Get,out _),"fourth section rejected");
                Check(!ChestState.TryPlacement(first-side,facing,Get,out _),"fourth rejected at other end");
                var above=first+Vector3Int.up;states[above]=new ChestState{facing=facing};
                Check(ChestState.Row(above,Get).Count==1,"vertical chest separate");
                var front=first+new Vector3Int(side.z,0,-side.x);
                states[front]=new ChestState{facing=facing};
                Check(ChestState.Row(front,Get).Count==1,"front/back chest separate");
                // Each section is saved separately, including worn tools.
                states[first].slots[0]=new ItemStack(ItemId.Planks,60);
                states[first+side].slots[0]=new ItemStack(ItemId.IronSword,1){durability=75};
                states[first+side*2].slots[0]=new ItemStack(ItemId.Coal,11);
                for(int i=0;i<3;i++){
                    var key=first+side*i;
                    states[key]=JsonUtility.FromJson<ChestState>(JsonUtility.ToJson(states[key]));
                    states[key].Normalize();
                }
                var triple=new ChestRowInventory(new[]{states[first],states[first+side],states[first+side*2]});
                Check(triple.Count==81 && triple.SectionCount==3 && triple.Get(27).Durability==75 &&
                    triple.Get(54).amount==11,"81 slots and durability survive save");
                var player=new InventoryModel();
                player.slots[0]=new ItemStack(ItemId.Planks,10);
                Check(triple.TransferFromPlayer(player,0)&&player.slots[0].Empty &&
                    triple.Get(0).amount==64&&triple.Get(1).amount==6,"shift transfer fills partial stacks first");
                Check(triple.Click(player,1,true,false)&&player.held.amount==3&&triple.Get(1).amount==3,"take half");
                Check(triple.Click(player,2,true,false)&&player.held.amount==2&&triple.Get(2).amount==1,"deposit one");
                Check(triple.Click(player,2,false,false)&&player.held.Empty&&triple.Get(2).amount==3,"merge held");
                Check(triple.Click(player,27,false,true)&&triple.Get(27).Empty&&player.slots[0].Durability==75,"shift out exact worn sword");
                Check(triple.TransferFromPlayer(player,0)&&player.slots[0].Empty&&triple.Get(3).Durability==75,"shift worn sword back");
                player.held=new ItemStack(ItemId.Stone,2);
                Check(triple.Click(player,3,false,false)&&player.held.Durability==75&&triple.Get(3).item==ItemId.Stone,"swap preserves worn tool");
                Check(triple.Click(player,27,false,false)&&player.held.Empty&&triple.Get(27).Durability==75,"move worn tool into middle");
                // Removing a section must not modify either neighbour's array.
                var middle=states[first+side];states.Remove(first+side);
                Check(ChestState.Row(first,Get).Count==1&&ChestState.Row(first+side*2,Get).Count==1,"break middle splits row");
                Check(states[first].slots[0].amount==64&&states[first+side*2].slots[0].amount==11&&
                    middle.slots[0].Durability==75,"only removed section owns its dropped contents");
                Check(ChestState.TryPlacement(first+side,facing,Get,out _),"bridge two singles allowed");
                states[first+side]=new ChestState{facing=facing};
                Check(ChestState.Row(first,Get).Count==3,"bridge restores triple without moving stacks");
            }
            var one=new ChestState();var inventory=new InventoryModel();
            var rowOne=new ChestRowInventory(new[]{one});
            Check(rowOne.Count==27 && !rowOne.TrySlot(27,out _,out _),"single bounds");
            for(int i=0;i<27;i++)one.slots[i]=new ItemStack(ItemId.Stone,64);
            inventory.slots[0]=new ItemStack(ItemId.Stone,64);
            Check(!rowOne.TransferFromPlayer(inventory,0)&&inventory.slots[0].amount==64,"full chest rejects safely");
            one.slots[12]=new ItemStack(ItemId.Stone,60);
            Check(rowOne.TransferFromPlayer(inventory,0)&&inventory.slots[0].amount==60&&one.slots[12].amount==64,"partial transfer conserves stack");
            for(int i=0;i<inventory.slots.Length;i++)inventory.slots[i]=new ItemStack(ItemId.Stone,64);
            Check(!rowOne.Click(inventory,12,false,true)&&one.slots[12].amount==64,"full backpack leaves storage unchanged");
            var doubleChest=new ChestRowInventory(new[]{new ChestState(),new ChestState()});
            Check(doubleChest.Count==54 && !doubleChest.TrySlot(-1,out _,out _)&& !doubleChest.TrySlot(54,out _,out _),"double bounds");
            Debug.Log("[Inventory] PASS: chest recipes, 27/54/81 slots, all four orientations, transfers, split/bridge and save.");
        }
        static void TestBloodstone()
        {
            var m=new InventoryModel();
            int protection=0;
            for(int i=0;i<4;i++){
                var item=(ItemId)((int)ItemId.BloodstoneHelmet+i);
                m.armor[i]=new ItemStack(item,1);
                protection+=ItemCatalog.ArmorProtection(item);
            }
            Check(protection==86,"bloodstone full armor protection");
            int mistProtection=0;
            for(int i=0;i<4;i++)mistProtection+=ItemCatalog.ArmorProtection((ItemId)((int)ItemId.MistHelmet+i));
            Check(mistProtection==80,"mist full armor");
            var mixed=new InventoryModel();
            mixed.armor[0]=new ItemStack(ItemId.MistHelmet,1){durability=1};
            mixed.armor[1]=new ItemStack(ItemId.BloodstoneChest,1){durability=2};
            mixed.WearArmor();
            Check(mixed.armor[0].Empty&&mixed.armor[1].Durability==1,"mixed armor wears independently");
            mixed.WearArmor();
            Check(mixed.armor[1].Empty&&!mixed.WearArmor(),"broken mixed armor removed");
            for(int hit=0;hit<149;hit++)Check(m.WearArmor(),"all pieces wear");
            foreach(var armor in m.armor)Check(armor.Durability==1,"all armor has one use left");
            Check(m.WearArmor(),"last hit");
            foreach(var armor in m.armor)Check(armor.Empty,"all armor breaks on hit 150");
            var worn=new ItemStack(ItemId.MistChest,1){durability=37};
            Check(m.AddStack(worn)==0&&m.slots[0].Durability==37,"pickup preserves armor wear");
            var legacy=JsonUtility.FromJson<ItemStack>("{\"item\":28,\"amount\":1}");
            legacy.Normalize();Check(legacy.Durability==150,"old armor migrates to 150");
            for(int i=0;i<9;i++)m.craft[i]=new ItemStack(ItemId.BloodstoneDustPile,1);
            Check(!m.CraftOne(2,true)&&m.CraftOne(3,true)&&m.slots[1].item==ItemId.BloodstoneDust,"nine piles craft one dust");
            var f=new FurnaceState();
            f.slots[FurnaceState.Ore]=new ItemStack(ItemId.BloodstoneDust,2);
            f.slots[FurnaceState.Output]=new ItemStack(ItemId.MistIngot,1);
            f.burnRemaining=20;
            f.Tick(5);Check(f.slots[FurnaceState.Ore].amount==2,"mixed furnace output blocked");
            f.slots[FurnaceState.Output]=default;
            f.Tick(5);Check(f.slots[FurnaceState.Output].item==ItemId.BloodstoneIngot&&f.slots[FurnaceState.Ore].amount==1,"bloodstone smelt");
            Check(Mathf.Approximately(ItemCatalog.MiningSeconds(ItemId.MiststoneOre,ItemId.BloodstonePickaxe),2f/1.5f),"bloodstone mining");
        }
        static void TestCrab()
        {
            var m=new InventoryModel();
            int protection=0;
            for(int i=0;i<4;i++)
            {
                var id=(ItemId)((int)ItemId.CrabHelmet+i);
                m.armor[i]=new ItemStack(id,1);
                Check(ItemCatalog.ArmorSlot(id)==i && m.armor[i].Durability==750,"crab armor slot and durability");
                protection+=ItemCatalog.ArmorProtection(id);
            }
            Check(protection==86,"crab full armor protection");
            for(int i=0;i<749;i++)Check(m.WearArmor(),"crab armor wear");
            foreach(var a in m.armor)Check(a.Durability==1,"crab armor last use");
            Check(m.WearArmor(),"crab last hit");
            foreach(var a in m.armor)Check(a.Empty,"crab armor breaks on hit 750");
            Check(ItemCatalog.PickaxeTier(ItemId.CrabPickaxe)==3 &&
                ItemCatalog.MiningSeconds(ItemId.MiststoneOre,ItemId.CrabPickaxe)==2f,"crab mining");
            TestWear(ItemId.CrabPickaxe,750);
            foreach(var recipe in RecipeBook.All)
            {
                if(!ItemCatalog.IsCrabTool(recipe.output.item) && !ItemCatalog.IsCrabArmor(recipe.output.item))continue;
                var crafting=new InventoryModel();
                for(int y=0;y<recipe.height;y++)for(int x=0;x<recipe.width;x++)
                {
                    var id=recipe.inputs[x+y*recipe.width];
                    if(id!=ItemId.None)crafting.craft[x+y*3]=new ItemStack(id,1);
                }
                Check(crafting.CraftOne(3,true) && crafting.slots[0].item==recipe.output.item &&
                    crafting.slots[0].Durability==750,"crab recipe "+recipe.output.item);
            }
        }
        static void TestFoxPelt()
        {
            Check(ItemCatalog.Valid(ItemId.FoxPelt) && ItemCatalog.StackLimit(ItemId.FoxPelt)==64 &&
                !ItemCatalog.Placeable(ItemId.FoxPelt) && ItemCatalog.MaxDurability(ItemId.FoxPelt)==0,"fox pelt material");
            foreach(bool fast in new[]{false,true})
            foreach(bool reversed in new[]{false,true})
            {
                var m=new InventoryModel();
                var f=new FurnaceState{ironFurnace=fast};
                m.held=new ItemStack(ItemId.FoxPelt,2);
                Check(f.Click(m,FurnaceState.Fuel,false,false)&&m.held.Empty,"fox pelt accepted as fuel");
                m.held=new ItemStack(ItemId.FoxPelt,1);
                Check(f.Click(m,reversed?FurnaceState.IgnitionA:FurnaceState.IgnitionB,false,false),"fox pelt accepted as tinder");
                Check(!f.TryIgnite(),"still needs stick");
                m.held=new ItemStack(ItemId.Stick,1);
                Check(f.Click(m,reversed?FurnaceState.IgnitionB:FurnaceState.IgnitionA,false,false),"stick accepted");
                f.slots[FurnaceState.Ore]=new ItemStack(ItemId.MiststoneOre,8);
                Check(f.TryIgnite()&&f.burnRemaining==FurnaceState.FuelSeconds &&
                    f.slots[FurnaceState.Fuel].amount==1 && f.slots[FurnaceState.IgnitionA].Empty &&
                    f.slots[FurnaceState.IgnitionB].Empty,"consumes one pelt fuel, one pelt tinder and stick");
                f=JsonUtility.FromJson<FurnaceState>(JsonUtility.ToJson(f));f.Normalize();
                Check(f.slots[FurnaceState.Fuel].item==ItemId.FoxPelt && f.burnRemaining==20,"pelt fuel survives save");
                f.Tick(20.0/f.Speed);
                Check(f.slots[FurnaceState.Output].amount==4 && f.Lit && f.slots[FurnaceState.Fuel].Empty,"same heat and automatic reload as log");
                f.Tick(20.0/f.Speed);
                Check(f.slots[FurnaceState.Output].amount==8&&!f.Lit,"second pelt gives four more ingots");
            }
        }
        static void TestIron()
        {
            Check(ItemCatalog.OreDrop(ItemId.IronOre)==ItemId.IronOre && ItemCatalog.CanMine(ItemId.IronOre,ItemId.FlintPickaxe)
                && !ItemCatalog.CanMine(ItemId.IronOre,ItemId.None),"iron ore needs pickaxe and drops ore");
            for(int i=0;i<5;i++) {
                var iron=(ItemId)((int)ItemId.IronPickaxe+i);
                var bronze=(ItemId)((int)ItemId.BronzePickaxe+i);
                Check(ItemCatalog.MaxDurability(iron)==300 && ItemCatalog.ToolShape(iron)==ItemCatalog.ToolShape(bronze),"iron tools");
                Check(Mathf.Approximately(ItemCatalog.ToolCombatMultiplier(iron),1.5f*ItemCatalog.ToolCombatMultiplier(bronze)),"iron attack");
                Check(Mathf.Approximately(ItemCatalog.MiningSeconds(ItemId.Stone,iron)*1.5f,ItemCatalog.MiningSeconds(ItemId.Stone,bronze)),"iron mining");
            }
            // The troll's sword is worn to one quarter, and transfer/JSON
            // persistence must never silently restore it to the full 300.
            var wornSword=new ItemStack(ItemId.IronSword,1){
                durability=ItemCatalog.MaxDurability(ItemId.IronSword)/4};
            var loadedSword=JsonUtility.FromJson<ItemStack>(JsonUtility.ToJson(wornSword));
            var lootInventory=new InventoryModel();
            Check(loadedSword.Durability==75 && lootInventory.AddStack(loadedSword)==0 &&
                lootInventory.slots[0].Durability==75,"troll sword quarter durability on pickup");
            float protection=0,bronzeProtection=0;
            for(int i=0;i<4;i++) {
                var iron=(ItemId)((int)ItemId.IronHelmet+i);
                Check(ItemCatalog.ArmorSlot(iron)==i && ItemCatalog.MaxDurability(iron)==600,"iron armor");
                protection+=ItemCatalog.ArmorProtectionExact(iron);
                bronzeProtection+=ItemCatalog.ArmorProtectionExact((ItemId)((int)ItemId.BronzeHelmet+i));
            }
            Check(Mathf.Abs((100-protection)*2f-(100-bronzeProtection))<.0001f && protection<100,"iron effective armor");
            Check(Mathf.Abs(protection-96.5f)<.0001f && Mathf.Abs(bronzeProtection-93f)<.0001f,"exact full set protection");
            Check(Unlimited.Mobs.PlayerCombat.CalculateReceivedDamage(1000,protection)==35,"exact iron damage");
            foreach(bool fast in new[]{false,true}) {
                var f=new FurnaceState{ironFurnace=fast};
                f.slots[FurnaceState.Fuel]=new ItemStack(ItemId.Coal,1);
                f.slots[FurnaceState.IgnitionA]=new ItemStack(ItemId.Stick,1);
                f.slots[FurnaceState.IgnitionB]=new ItemStack(ItemId.DryLeaves,1);
                f.slots[FurnaceState.Ore]=new ItemStack(ItemId.IronOre,1);
                Check(f.TryIgnite(),"ignite iron test");
                double time=120.0/(fast?5.0:1.0);
                f.Tick(time-.25);Check(f.slots[FurnaceState.Output].Empty,"not early");
                f.Tick(.25);Check(f.slots[FurnaceState.Output].item==ItemId.IronIngot,"iron smelt");
                Check(Math.Abs(f.burnRemaining-40)<.001,"identical coal energy used");
                var saved=JsonUtility.FromJson<FurnaceState>(JsonUtility.ToJson(f));saved.Normalize();
                Check(saved.ironFurnace==fast && saved.slots[FurnaceState.Output].item==ItemId.IronIngot,"iron furnace save");
            }
            int found=0;
            for(int x=-28;x<28;x++)for(int z=-28;z<28;z++)for(int y=-28;y<28;y++) {
                var p=new Vector3(x,y,z);
                var shallow=Unlimited.HybridWorld.WorldOre.AtDepth(p,12345,109.99f);
                var deep=Unlimited.HybridWorld.WorldOre.AtDepth(p,12345,110f);
                Check(shallow!=ItemId.IronOre,"no iron above 110m");
                if(deep==ItemId.IronOre){Check(shallow==ItemId.None,"iron never overwrites existing ore");found++;}
            }
            Check(found>56*56*56*.02f && found<56*56*56*.08f,"deep iron is sufficiently visible but not dominant");
            Debug.Log($"[WorldOre] PASS: iron at 110m+ = {100f*found/(56*56*56):F2}% of sampled cells; above 110m = 0");
        }
        static void TestBronzeAndOre()
        {
            // Correct ratio at arbitrary positions, including the pocket 2x2.
            foreach(int width in new[]{2,3})
            {
                var cells=new System.Collections.Generic.List<int>();
                for(int y=0;y<width;y++)for(int x=0;x<width;x++)cells.Add(y*3+x);
                for(int a=0;a<cells.Count;a++)for(int b=a+1;b<cells.Count;b++)
                for(int c=b+1;c<cells.Count;c++)for(int d=c+1;d<cells.Count;d++)
                {
                    int[] four={cells[a],cells[b],cells[c],cells[d]};
                    for(int tin=0;tin<4;tin++)
                    {
                        var craft=new InventoryModel();
                        for(int i=0;i<4;i++)craft.craft[four[i]]=new ItemStack(i==tin?ItemId.TinDust:ItemId.CopperDust,2);
                        Check(craft.CraftOne(width,true),"bronze shapeless recipe");
                        Check(craft.slots[0].item==ItemId.BronzeDust&&craft.slots[0].amount==4,"bronze yield");
                        foreach(int i in four)Check(craft.craft[i].amount==1,"bronze exact consumption");
                    }
                }
            }
            var invalid=new InventoryModel();
            invalid.craft[0]=new ItemStack(ItemId.CopperDust,3);
            invalid.craft[1]=new ItemStack(ItemId.TinDust,1);
            Check(!invalid.CraftOne(2,true),"bronze needs three copper ingredient cells and one tin");
            invalid.craft[3]=new ItemStack(ItemId.CopperDust,1);
            invalid.craft[4]=new ItemStack(ItemId.TinDust,1);
            Check(!invalid.CraftOne(2,true),"wrong alloy ratio rejected");
            invalid.craft[4]=new ItemStack(ItemId.CopperDust,1);
            invalid.craft[8]=new ItemStack(ItemId.Stick,1);
            Check(!invalid.CraftOne(3,true)&&!invalid.CraftOne(2,true),"extra/locked ingredient rejected");
            for(int i=0;i<5;i++)
            {
                var bronze=(ItemId)((int)ItemId.BronzePickaxe+i);
                var crab=(ItemId)((int)ItemId.CrabPickaxe+i);
                Check(ItemCatalog.MaxDurability(bronze)==200,"bronze tool durability");
                Check(Mathf.Approximately(ItemCatalog.ToolCombatMultiplier(bronze),1.5f*ItemCatalog.ToolCombatMultiplier(crab)),"bronze combat multiplier");
                Check(Mathf.Approximately(ItemCatalog.MiningSeconds(ItemId.Stone,bronze)*1.5f,ItemCatalog.MiningSeconds(ItemId.Stone,crab)),"bronze mining multiplier");
            }
            TestWear(ItemId.BronzePickaxe,200);
            var armor=new InventoryModel();
            for(int i=0;i<4;i++)
            {
                var id=(ItemId)((int)ItemId.BronzeHelmet+i);
                armor.armor[i]=new ItemStack(id,1);
                Check(ItemCatalog.ArmorSlot(id)==i&&armor.armor[i].Durability==500,"bronze armor slot");
            }
            Check(Mathf.Abs((100f-armor.EquippedArmorProtectionExact)*2f-14f)<.0001f,"twice effective health vs crab");
            Check(armor.EquippedArmorProtection<100,"bronze does not grant immunity");
            Check(Unlimited.Mobs.PlayerCombat.CalculateReceivedDamage(3000,armor.EquippedArmorProtectionExact)==210,"exact bronze damage");
            for(int i=0;i<500;i++)Check(armor.WearArmor(),"bronze armor wears");
            Check(armor.EquippedArmorProtection==0,"bronze armor breaks on hit 500");
            Check(ItemCatalog.OreDrop(ItemId.CoalOre)==ItemId.Coal &&
                ItemCatalog.OreDrop(ItemId.CopperOre)==ItemId.CopperDust &&
                ItemCatalog.OreDrop(ItemId.TinOre)==ItemId.TinDust,"ore drops");
            foreach(var ore in new[]{ItemId.CoalOre,ItemId.CopperOre,ItemId.TinOre})
            foreach(ItemId tool in Enum.GetValues(typeof(ItemId)))
                Check(ItemCatalog.CanMine(ore,tool)==(ItemCatalog.PickaxeTier(tool)>0),"only pickaxes mine "+ore);
            var f=new FurnaceState();
            var inv=new InventoryModel();
            inv.held=new ItemStack(ItemId.Coal,1);
            Check(f.Click(inv,FurnaceState.Fuel,false,false),"coal accepted in fuel slot");
            f.slots[FurnaceState.IgnitionA]=new ItemStack(ItemId.Stick,1);
            f.slots[FurnaceState.IgnitionB]=new ItemStack(ItemId.DryLeaves,1);
            f.slots[FurnaceState.Ore]=new ItemStack(ItemId.BronzeDust,4);
            Check(f.TryIgnite()&&f.burnRemaining==160,"coal x8 fuel");
            f.Tick(20);
            Check(f.slots[FurnaceState.Output].Empty&&f.smeltProgress==20,"bronze is not ready at 20s");
            f=JsonUtility.FromJson<FurnaceState>(JsonUtility.ToJson(f));f.Normalize();
            Check(f.burnRemaining==140&&f.smeltProgress==20,"coal/bronze save roundtrip");
            f.Tick(20);
            Check(f.slots[FurnaceState.Output].item==ItemId.BronzeIngot&&f.slots[FurnaceState.Output].amount==1,"bronze x8 smelt cost");
            f.Tick(120);
            Check(!f.Lit&&f.slots[FurnaceState.Output].amount==4&&f.slots[FurnaceState.Ore].Empty,"one coal smelts four bronze dust");
            f=new FurnaceState();
            f.slots[FurnaceState.Fuel]=new ItemStack(ItemId.Log,1);
            f.slots[FurnaceState.IgnitionA]=new ItemStack(ItemId.Stick,1);
            f.slots[FurnaceState.IgnitionB]=new ItemStack(ItemId.DryLeaves,1);
            f.slots[FurnaceState.Ore]=new ItemStack(ItemId.BronzeDust,1);
            Check(f.TryIgnite(),"first bronze log");
            f.Tick(20);Check(!f.Lit&&f.smeltProgress==20&&f.slots[FurnaceState.Output].Empty,"partial bronze heat preserved");
            f.slots[FurnaceState.Fuel]=new ItemStack(ItemId.Log,1);
            f.slots[FurnaceState.IgnitionA]=new ItemStack(ItemId.DryLeaves,1);
            f.slots[FurnaceState.IgnitionB]=new ItemStack(ItemId.Stick,1);
            Check(f.TryIgnite(),"second bronze log");
            f.Tick(20);Check(f.slots[FurnaceState.Output].item==ItemId.BronzeIngot,"two logs smelt one bronze dust");
            // Deterministic, connected ore voxels across positive and negative
            // 16 m boundaries (not separate per-chunk random generators).
            var counts=new int[3];int seedChanged=0,crossing=0;
            for(int z=-28;z<28;z++)for(int y=-28;y<28;y++)for(int x=-28;x<28;x++)
            {
                var cell=new Vector3Int(x,y,z);
                var ore=Unlimited.HybridWorld.WorldOre.At(cell,12345);
                Check(ore==Unlimited.HybridWorld.WorldOre.At(cell,12345),"determinism");
                if(ore!=Unlimited.HybridWorld.WorldOre.At(cell,54321))seedChanged++;
                if(!ItemCatalog.IsNaturalOre(ore))continue;
                counts[(int)ore-(int)ItemId.CoalOre]++;
                if(x%16==0&&ore==Unlimited.HybridWorld.WorldOre.At(cell+Vector3Int.left,12345))crossing++;
            }
            Check(counts[0]>counts[1]&&counts[0]>counts[2]&&counts[1]>0&&counts[2]>0,"coal, copper and tin present in finite sample");
            Check(seedChanged>0&&crossing>0,"seed and cross-chunk veins");
            Debug.Log($"[WorldOre] PASS: coal={counts[0]}, copper={counts[1]}, tin={counts[2]}, cross-boundary ore={crossing}");
        }
        static void TestBeetleAndMagic()
        {
            var m=new InventoryModel();
            Check(!m.HasFullBeetleArmor,"empty armor not camouflage");
            for(int i=0;i<4;i++){
                var id=(ItemId)((int)ItemId.BeetleHelmet+i);
                m.armor[i]=new ItemStack(id,1);
                Check(ItemCatalog.ArmorSlot(id)==i && m.armor[i].Durability==1000,"beetle armor slot");
            }
            Check(m.HasFullBeetleArmor,"four equipped beetle pieces grant camouflage");
            Check(Mathf.Abs(m.EquippedArmorProtectionExact-ItemCatalog.BeetleFullProtection)<.0001f,"beetle set protection");
            Check(Mathf.Abs((100f-m.EquippedArmorProtectionExact)*.66f-3.5f)<.0001f,"beetle is 66 percent iron effective health");
            m.armor[2]=new ItemStack(ItemId.IronLeggings,1);
            Check(!m.HasFullBeetleArmor,"mixed set does not camouflage");
            m.armor[2]=new ItemStack(ItemId.BeetleLeggings,1);
            for(int i=0;i<1000;i++)Check(m.WearArmor(),"beetle wear");
            foreach(var a in m.armor)Check(a.Empty,"beetle last hit");
            Check(!m.HasFullBeetleArmor,"broken piece removes camouflage");
            Check(ItemCatalog.ArmorProtection(ItemId.MistHelmet)+ItemCatalog.ArmorProtection(ItemId.CrabChest)+
                ItemCatalog.ArmorProtection(ItemId.CrabLeggings)+ItemCatalog.ArmorProtection(ItemId.CrabBoots)==85,"mixed set");
            foreach(int width in new[]{2,3})
                for(int a=0;a<9;a++)for(int b=0;b<9;b++){
                    if(a==b||a/3>=width||a%3>=width||b/3>=width||b%3>=width)continue;
                    var c=new InventoryModel();c.craft[a]=new ItemStack(ItemId.JellySlice,2);c.craft[b]=new ItemStack(ItemId.DryLeaves,2);
                    Check(c.CraftOne(width,true)&&c.slots[0].item==ItemId.HealSlice&&c.craft[a].amount==1&&c.craft[b].amount==1,"shapeless heal slots");
                    c.craft[EnumerableFree(a,b,width)]=new ItemStack(ItemId.Stick,1);
                    Check(!c.CraftOne(width,true),"reject extra ingredient");
                }
            Check(ItemCatalog.HealingOintmentHp==300,"healing ointment restores 300 HP");
            var ointmentModel=new InventoryModel();
            ointmentModel.slots[0]=new ItemStack(ItemId.HealSlice,2);
            Check(ointmentModel.ConsumeSelected(ItemId.HealSlice) &&
                ointmentModel.slots[0].amount==1,"one ointment consumed");
            Check(ointmentModel.ConsumeSelected(ItemId.HealSlice) &&
                ointmentModel.slots[0].Empty,"last ointment consumed");
            Check(ItemCatalog.IsStaff(ItemId.OphanimStaff)&&!ItemCatalog.CanMine(ItemId.Stone,ItemId.OphanimStaff),"staff not a mining tool");
            TestWear(ItemId.OphanimStaff,1000);
        }
        static void TestMantisAndEquipmentRecovery()
        {
            Check(ItemCatalog.Valid(ItemId.MantisBlade) && ItemCatalog.Valid(ItemId.MantisSword),"new persistent IDs");
            Check(ItemCatalog.StackLimit(ItemId.MantisBlade)==64 && ItemCatalog.StackLimit(ItemId.MantisSword)==1,"blade and sword stack rules");
            Check(ItemCatalog.ToolShape(ItemId.MantisSword)==ItemId.FlintSword &&
                ItemCatalog.MaxDurability(ItemId.MantisSword)==300,"mantis sword shape and life");
            Check(Mathf.Approximately(ItemCatalog.ToolCombatMultiplier(ItemId.MantisSword),
                ItemCatalog.ToolCombatMultiplier(ItemId.IronSword)*1.5f),"mantis sword damage bonus");
            Check(!ItemCatalog.Placeable(ItemId.MantisBlade) && !ItemCatalog.Placeable(ItemId.MantisSword),"not building blocks");
            for(int i=0;i<4;i++){
                var mantis=(ItemId)((int)ItemId.MantisPickaxe+i);
                var iron=(ItemId)((int)ItemId.IronPickaxe+i);
                Check(ItemCatalog.Valid(mantis)&&ItemCatalog.IsTool(mantis)&&!ItemCatalog.Placeable(mantis),"mantis tool catalog");
                Check(ItemCatalog.ToolShape(mantis)==ItemCatalog.ToolShape(iron),"mantis tool shape");
                Check(ItemCatalog.MaxDurability(mantis)==ItemCatalog.MaxDurability(iron),"mantis tool durability");
                Check(Mathf.Approximately(ItemCatalog.ToolCombatMultiplier(mantis),ItemCatalog.ToolCombatMultiplier(iron)*1.5f),"mantis tool damage");
                Check(Mathf.Approximately(ItemCatalog.MiningSeconds(ItemId.Stone,mantis)*1.5f,ItemCatalog.MiningSeconds(ItemId.Stone,iron)),"mantis tool mining");
                Check(ItemCatalog.CanMine(ItemId.ObsidianOre,mantis)==(i==0),"mantis ore tool");
                TestWear(mantis,300);
            }
            var m=new InventoryModel();
            m.craft[0]=new ItemStack(ItemId.MantisBlade,1);
            m.craft[3]=new ItemStack(ItemId.Stick,1);
            Check(!m.CraftOne(2,true) && !m.CraftOne(3,true),"reject old one blade recipe");
            for(int col=0;col<3;col++){
                m=new InventoryModel();
                m.craft[col]=new ItemStack(ItemId.MantisBlade,1);
                m.craft[col+3]=new ItemStack(ItemId.MantisBlade,1);
                m.craft[col+6]=new ItemStack(ItemId.Stick,1);
                Check(!m.CraftOne(2,true),"mantis sword needs workbench");
                Check(m.CraftOne(3,true) && m.slots[0].item==ItemId.MantisSword && m.slots[0].Durability==300,"two blades and stick craft sword");
                Check(m.craft[col].Empty && m.craft[col+3].Empty && m.craft[col+6].Empty,"recipe consumes all three");
            }
            var worn=new ItemStack(ItemId.IronLeggings,1){durability=3};
            var loaded=JsonUtility.FromJson<ItemStack>(JsonUtility.ToJson(worn));
            Check(loaded.amount==1 && loaded.Durability==3,"three is wear, never quantity");
            m=new InventoryModel();m.armor[2]=new ItemStack(ItemId.IronLeggings,3){durability=3};
            Check(m.RepairEquipmentStacks().Count==0 && m.armor[2].amount==1,"repair armor bundle");
            Check(m.slots[0].amount==1 && m.slots[1].amount==1 &&
                m.slots[0].Durability==3 && m.slots[1].Durability==3,"two independent recovered pieces");
            m=new InventoryModel();
            for(int i=1;i<m.slots.Length;i++)m.slots[i]=new ItemStack(ItemId.Stone,64);
            Check(m.AddStack(new ItemStack(ItemId.IronLeggings,3){durability=3})==2 &&
                m.slots[0].amount==1 && m.slots[0].Durability==3,"partial pickup preserves exact remainder");
            m.held=new ItemStack(ItemId.IronLeggings,3){durability=3};
            var overflow=m.RepairEquipmentStacks();
            Check(overflow.Count==1 && overflow[0].amount==2 && overflow[0].Durability==3 && m.held.amount==1,"full backpack preserves overflow");
            Check(Unlimited.Mobs.TestMonster.RecognizesBeetleArmor("Shell Beetle") &&
                Unlimited.Mobs.TestMonster.RecognizesBeetleArmor("Blade Mantis") &&
                Unlimited.Mobs.TestMonster.RecognizesBeetleArmor("Armored Rhino"),"camouflage species");
            Check(!Unlimited.Mobs.TestMonster.RecognizesBeetleArmor("Jellyfish") &&
                !Unlimited.Mobs.TestMonster.RecognizesBeetleArmor("Crystal Crab") &&
                !Unlimited.Mobs.TestMonster.RecognizesBeetleArmor("Creature Rhinoceros"),"other species unaffected");
        }
        static int EnumerableFree(int a,int b,int width)
        {
            for(int i=0;i<9;i++)if(i!=a&&i!=b&&i/3<width&&i%3<width)return i;
            throw new Exception("No free cell");
        }
        static void TestWear(ItemId id,int full)
        {
            var m=new InventoryModel();
            m.Add(id,2);
            Check(m.slots[0].Durability==full&&m.slots[1].Durability==full,"new tools full");
            Check(m.WearSelected(out bool broken)&&!broken&&m.slots[0].Durability==full-1,"wear once");
            Check(m.slots[1].Durability==full,"independent durability");
            Check(m.Click(false,0,false,true,2)&&m.slots[0].Empty&&m.slots[9].Durability==full-1,"quick move preserves wear");
            Check(m.Click(false,9,false,false,2)&&m.held.Durability==full-1,"pick up worn tool");
            Check(m.Click(true,0,false,false,3)&&m.craft[0].Durability==full-1,"craft transfer preserves wear");
            m.ReturnInputs();
            Check(m.slots[0].Durability==full-1&&m.craft[0].Empty,"return preserves wear");
            var restored=JsonUtility.FromJson<ItemStack>(JsonUtility.ToJson(m.slots[0]));
            restored.Normalize();
            Check(restored.Durability==full-1,"save preserves wear");
            m.slots[0]=restored;
            for(int i=1;i<full;i++){
                Check(m.WearSelected(out broken)&&broken==(i==full-1),"wear exactly one "+i);
            }
            Check(m.slots[0].Empty&&m.slots[1].Durability==full&&!m.WearSelected(out _),"broken tool deleted");
        }
        static void TestFurnaceFacing()
        {
            var fronts=new[]{Vector3.forward,Vector3.right,Vector3.back,Vector3.left};
            for(int iron=0;iron<2;iron++)
            for(int direction=0;direction<4;direction++)
            {
                var toward=fronts[direction]*4f+fronts[(direction+1)%4]*2f+Vector3.up*3f;
                var f=new FurnaceState{ironFurnace=iron==1,facing=ChestState.Facing(toward),burnRemaining=11d};
                f.slots[FurnaceState.Ore]=new ItemStack(ItemId.MiststoneOre,2);
                Check(f.facing==direction,"furnace front faces player");
                f=JsonUtility.FromJson<FurnaceState>(JsonUtility.ToJson(f));f.Normalize();
                Check(f.facing==direction && f.ironFurnace==(iron==1) && f.burnRemaining==11d &&
                    f.slots[FurnaceState.Ore].amount==2,"furnace orientation and state survive reload");
                var front=Quaternion.Euler(0f,f.facing*90f,0f)*Vector3.forward;
                Check((front-fronts[direction]).sqrMagnitude<.000001f,"furnace local opening direction");
            }
            var legacy=JsonUtility.FromJson<FurnaceState>("{\"ironFurnace\":true}");
            legacy.Normalize();
            Check(legacy.facing==0 && legacy.ironFurnace,"old furnace save keeps old front");
            legacy.facing=-1;legacy.Normalize();
            Check(legacy.facing==3,"normalize invalid furnace rotation");
        }
        static void TestFurnace(bool reversed)
        {
            var f=new FurnaceState();
            var m=new InventoryModel();
            Check(!f.TryIgnite(),"cold empty furnace");
            m.held=new ItemStack(ItemId.Stone,1);
            Check(!f.Click(m,FurnaceState.Fuel,false,false),"reject stone fuel");
            m.held=new ItemStack(ItemId.Log,2);
            Check(f.Click(m,FurnaceState.Fuel,false,false)&&m.held.Empty,"add fuel");
            m.held=new ItemStack(ItemId.Stick,1);
            Check(f.Click(m,FurnaceState.IgnitionA,false,false),"add stick");
            Check(!f.TryIgnite(),"dry leaves required");
            m.held=new ItemStack(ItemId.Stick,1);
            Check(f.Click(m,FurnaceState.IgnitionB,false,false),"second stick");
            Check(!f.TryIgnite(),"two sticks cannot ignite");
            m.held=new ItemStack(ItemId.DryLeaves,1);
            Check(f.Click(m,reversed?FurnaceState.IgnitionA:FurnaceState.IgnitionB,false,false),"either ignition slot");
            m.held=new ItemStack(ItemId.MiststoneOre,6);
            Check(f.Click(m,FurnaceState.Ore,false,false),"add ore");
            Check(!f.Tick(20)&&f.slots[FurnaceState.Ore].amount==6,"no cold smelting");
            Check(f.TryIgnite()&&!f.TryIgnite(),"ignite once");
            Check(f.slots[FurnaceState.Fuel].amount==1 && f.slots[FurnaceState.IgnitionA].Empty &&
                f.slots[FurnaceState.IgnitionB].Empty,"consume one log stick leaf");
            Check(f.Tick(2)&&f.slots[FurnaceState.Output].Empty,"partial smelt");
            f=JsonUtility.FromJson<FurnaceState>(JsonUtility.ToJson(f));f.Normalize();
            Check(f.Lit && f.smeltProgress==2f,"saved live furnace");
            f.Tick(3);
            Check(f.slots[FurnaceState.Output].amount==1&&f.slots[FurnaceState.Ore].amount==5,"one output per ore");
            f.Tick(23);
            Check(f.slots[FurnaceState.Output].amount==5&&f.slots[FurnaceState.Fuel].Empty,"continuous fuel");
            f.Tick(12);
            Check(!f.Lit&&f.slots[FurnaceState.Output].amount==6,"burn completes");
            m.held=new ItemStack(ItemId.MistIngot,1);
            Check(f.Click(m,FurnaceState.Output,false,false)&&m.held.amount==7&&f.slots[FurnaceState.Output].Empty,"take output");
            Check(!f.Click(m,FurnaceState.Output,false,false),"output rejects insert");
            f.slots[FurnaceState.Fuel]=new ItemStack(ItemId.Log,1);
            f.slots[FurnaceState.Ore]=new ItemStack(ItemId.MiststoneOre,1);
            Check(!f.TryIgnite()&&!f.Tick(20),"cold restart requires fresh ignition");
            f.slots[FurnaceState.IgnitionA]=new ItemStack(ItemId.Stick,1);
            f.slots[FurnaceState.IgnitionB]=new ItemStack(ItemId.DryLeaves,1);
            f.slots[FurnaceState.Output]=new ItemStack(ItemId.MistIngot,64);
            Check(f.TryIgnite(),"ignite with full output");f.Tick(20);
            Check(f.slots[FurnaceState.Ore].amount==1 && f.slots[FurnaceState.Output].amount==64,"full output preserves ore");
        }
        static void Check(bool value,string name)
        {
            if(!value)throw new Exception("[Inventory] FAIL: "+name);
        }
    }
}
#endif
