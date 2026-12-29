#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using Unlimited.HybridWorld;

namespace Unlimited.Items
{
    internal static class ObsidianMagmaAudit
    {
        [MenuItem("Unlimited/Inventory/Test obsidian and magma")]
        static void Run()
        {
            Check((int)ItemId.MantisSword==95 && (int)ItemId.ObsidianOre==96 &&
                  (int)ItemId.LiquidObsidian==97 && (int)ItemId.ObsidianIngot==98,"append-only IDs");
            Check(ItemCatalog.Valid(ItemId.ObsidianIngot) && ItemCatalog.IsNaturalOre(ItemId.ObsidianOre) &&
                  ItemCatalog.OreDrop(ItemId.ObsidianOre)==ItemId.LiquidObsidian,"ore yields liquid obsidian");
            Check(ItemCatalog.CanMine(ItemId.ObsidianOre,ItemId.IronPickaxe) &&
                  !ItemCatalog.CanMine(ItemId.ObsidianOre,ItemId.None),"pickaxe requirement");
            var normal=new FurnaceState();
            var inventory=new InventoryModel{held=new ItemStack(ItemId.LiquidObsidian,1)};
            Check(!normal.Click(inventory,FurnaceState.Ore,false,false) && inventory.held.amount==1,
                "stone furnace rejects liquid obsidian without losing it");
            normal.slots[FurnaceState.Ore]=new ItemStack(ItemId.LiquidObsidian,1);
            Check(!normal.CanSmelt,"stone furnace cannot smelt even a loaded snapshot");
            var iron=new FurnaceState{ironFurnace=true};
            Check(iron.Click(inventory,FurnaceState.Ore,false,false) && inventory.held.Empty,"iron furnace accepts");
            iron.slots[FurnaceState.Fuel]=new ItemStack(ItemId.Coal,6);
            iron.slots[FurnaceState.IgnitionA]=new ItemStack(ItemId.Stick,1);
            iron.slots[FurnaceState.IgnitionB]=new ItemStack(ItemId.DryLeaves,1);
            Check(FurnaceState.ObsidianSmeltSeconds==8*FurnaceState.IronSmeltSeconds &&
                  Mathf.Approximately(FurnaceState.ObsidianSmeltSeconds,960),"8x iron work and energy");
            Check(iron.TryIgnite(),"ignite");
            double time=FurnaceState.ObsidianSmeltSeconds/iron.Speed;
            iron.Tick(time-.25);
            Check(iron.slots[FurnaceState.Output].Empty,"not early");
            // Exercise exact serialized state at a late, partial progress point.
            iron=JsonUtility.FromJson<FurnaceState>(JsonUtility.ToJson(iron));iron.Normalize();
            iron.Tick(.25);
            Check(iron.slots[FurnaceState.Output].item==ItemId.ObsidianIngot &&
                  iron.slots[FurnaceState.Output].amount==1 && iron.slots[FurnaceState.Ore].Empty &&
                  iron.slots[FurnaceState.Fuel].Empty && !iron.Lit,"one ingot after 192s and six coal");

            int magma=0,obsidian=0,count=0;
            // Three large representative wall/floor planes. This is a
            // distribution test, not an assertion of exact area per module.
            for(int plane=0;plane<3;plane++)
            for(int a=-128;a<128;a++)
            for(int b=-128;b<128;b++)
            {
                var p=plane==0?new Vector3(a,-180,b):plane==1?new Vector3(0,a-180,b):new Vector3(a,b-180,0);
                bool hot=WorldOre.MagmaAtDepth(p,12345,160f);
                Check(!WorldOre.MagmaAtDepth(p,12345,159.99f),"no magma above 160m");
                Check(WorldOre.AtDepth(p,12345,159.99f)!=ItemId.ObsidianOre,"no obsidian above 160m");
                var ore=WorldOre.AtDepth(p,12345,160f);
                if(hot){magma++;Check(ore==ItemId.None,"no invisible ore under magma");}
                if(ore==ItemId.ObsidianOre)obsidian++;
                count++;
            }
            double ratio=(double)magma/count;
            Check(ratio>.28 && ratio<.39 && obsidian>0,"approximately one third magma plus obsidian veins");
            Debug.Log($"[ObsidianMagmaAudit] PASS: magma {ratio:P1}; obsidian {obsidian}/{count}; 192s, 6 coal, stable IDs.");
        }
        static void Check(bool condition,string message)
        {
            if(!condition)throw new InvalidOperationException("[ObsidianMagmaAudit] "+message);
        }
    }
}
#endif
