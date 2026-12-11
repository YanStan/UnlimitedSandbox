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
                    float expected=ItemCatalog.IsBloodstoneTool(tool)?2f/1.5f:ItemCatalog.IsCrabTool(tool)?2f:ItemCatalog.IsMistTool(tool)?3f:(tool==preferred || (material==ItemId.Gravel && tool==ItemId.FlintShovel))?4f:(material==ItemId.Soil||material==ItemId.Gravel?10f:20f);
                    if(material==ItemId.Log)expected*=.5f;
                    Check(ItemCatalog.MiningSeconds(material,tool)==expected,"correct tool only: "+material+" / "+tool);
                }
            }
            Check(ItemCatalog.CanMine(ItemId.MiststoneOre,ItemId.FlintPickaxe),"miststone pickaxe");
            Check(ItemCatalog.MiningSeconds(ItemId.MiststoneOre,ItemId.FlintPickaxe)==4f,"miststone time");
            foreach(ItemId id in Enum.GetValues(typeof(ItemId)))
                if(id!=ItemId.FlintPickaxe && id!=ItemId.MistPickaxe && id!=ItemId.BloodstonePickaxe && id!=ItemId.CrabPickaxe)Check(!ItemCatalog.CanMine(ItemId.MiststoneOre,id),"miststone rejects "+id);
            Check(ItemCatalog.CanMine(ItemId.MiststoneOre,ItemId.MistPickaxe)&&ItemCatalog.MiningSeconds(ItemId.MiststoneOre,ItemId.MistPickaxe)==3f,"mist pickaxe ore");
            foreach(var r in RecipeBook.All)if(ItemCatalog.IsTool(r.output.item))
                Check(r.output.Durability==ItemCatalog.MaxDurability(r.output.item),"new recipe creates full durability");
            TestWear(ItemId.FlintPickaxe,15);
            TestWear(ItemId.MistPickaxe,150);
            TestWear(ItemId.BloodstonePickaxe,150);
            TestBloodstone();
            TestCrab();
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
            foreach(ItemId id in Enum.GetValues(typeof(ItemId)))if(ItemCatalog.IsTool(id))
                Check(ItemCatalog.MaxDurability(id)==(ItemCatalog.IsStaff(id)?1000:ItemCatalog.IsCrabTool(id)?750:ItemCatalog.IsAlloyTool(id)?150:15),"tool durability "+id);
            var legacy=JsonUtility.FromJson<ItemStack>("{\"item\":13,\"amount\":1}");
            legacy.Normalize();Check(legacy.Durability==15,"migrate old tool save");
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
        static void TestBeetleAndMagic()
        {
            var m=new InventoryModel();int protection=0;
            for(int i=0;i<4;i++){
                var id=(ItemId)((int)ItemId.BeetleHelmet+i);
                m.armor[i]=new ItemStack(id,1);protection+=ItemCatalog.ArmorProtection(id);
                Check(ItemCatalog.ArmorSlot(id)==i && m.armor[i].Durability==1000,"beetle armor slot");
            }
            Check(protection==90,"beetle set");
            for(int i=0;i<1000;i++)Check(m.WearArmor(),"beetle wear");
            foreach(var a in m.armor)Check(a.Empty,"beetle last hit");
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
            Check(ItemCatalog.IsStaff(ItemId.OphanimStaff)&&!ItemCatalog.CanMine(ItemId.Stone,ItemId.OphanimStaff),"staff not a mining tool");
            TestWear(ItemId.OphanimStaff,1000);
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
