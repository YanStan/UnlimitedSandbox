using System;
using UnityEngine;

namespace Unlimited.Items
{
    // Stable IDs: append new entries rather than renumbering existing saves.
    public enum ItemId { None=0, Soil=1, Stone=2, Gravel=3, Log=4, Planks=5, Stick=6, Workbench=7, StoneBrick=8, Aggregate=9, ReinforcedStone=10, WoodLattice=11, Flint=12, FlintPickaxe=13, FlintAxe=14, FlintShovel=15, FlintHoe=16, FlintSword=17, MiststoneOre=18, MistIngot=19, DryLeaves=20, Furnace=21, MistPickaxe=22, MistAxe=23, MistShovel=24, MistHoe=25, MistSword=26, MistHelmet=27, MistChest=28, MistLeggings=29, MistBoots=30, BloodstoneDustPile=31, BloodstoneDust=32, BloodstoneIngot=33, BloodstonePickaxe=34, BloodstoneAxe=35, BloodstoneShovel=36, BloodstoneHoe=37, BloodstoneSword=38, BloodstoneHelmet=39, BloodstoneChest=40, BloodstoneLeggings=41, BloodstoneBoots=42, CrabClaw=43, CrabPickaxe=44, CrabAxe=45, CrabShovel=46, CrabHoe=47, CrabSword=48, CrabHelmet=49, CrabChest=50, CrabLeggings=51, CrabBoots=52, BeetleShell=53, BeetleHelmet=54, BeetleChest=55, BeetleLeggings=56, BeetleBoots=57, JellySlice=58, HealSlice=59, OphanimEssence=60, OphanimStone=61, OphanimStaff=62 }

    public static class ItemCatalog
    {
        public static bool Valid(ItemId id) => (int)id>=(int)ItemId.Soil && (int)id<=(int)ItemId.OphanimStaff;
        public static bool IsBloodstoneArmor(ItemId id)=>id>=ItemId.BloodstoneHelmet && id<=ItemId.BloodstoneBoots;
        public static bool IsCrabArmor(ItemId id)=>id>=ItemId.CrabHelmet && id<=ItemId.CrabBoots;
        public static bool IsBeetleArmor(ItemId id)=>id>=ItemId.BeetleHelmet && id<=ItemId.BeetleBoots;
        public static bool IsStaff(ItemId id)=>id==ItemId.OphanimStaff;
        public static bool IsArmor(ItemId id)=>IsBeetleArmor(id)||(id>=ItemId.MistHelmet && id<=ItemId.MistBoots)||IsBloodstoneArmor(id)||IsCrabArmor(id);
        public static int ArmorSlot(ItemId id)=>IsBeetleArmor(id)?(int)id-(int)ItemId.BeetleHelmet:IsCrabArmor(id)?(int)id-(int)ItemId.CrabHelmet:IsBloodstoneArmor(id)?(int)id-(int)ItemId.BloodstoneHelmet:IsArmor(id)?(int)id-(int)ItemId.MistHelmet:-1;
        public static int ArmorProtection(ItemId id)
        {
            int slot=ArmorSlot(id);
            if(slot<0)return 0;
            // Individually assigned percentage points, not an unbounded grade multiplier.
            if(IsBeetleArmor(id))return slot==0?18:slot==1?35:slot==2?23:14;
            if(IsBloodstoneArmor(id)||IsCrabArmor(id))return slot==0?17:slot==1?34:slot==2?22:13;
            return slot==0?16:slot==1?32:slot==2?20:12;
        }
        public static bool Placeable(ItemId id) => id==ItemId.Furnace || (int)id>=(int)ItemId.Soil && (int)id<=(int)ItemId.WoodLattice && id!=ItemId.Stick;
        public static bool IsMistTool(ItemId id) => (int)id>=(int)ItemId.MistPickaxe && (int)id<=(int)ItemId.MistSword;
        public static bool IsBloodstoneTool(ItemId id)=>id>=ItemId.BloodstonePickaxe && id<=ItemId.BloodstoneSword;
        public static bool IsCrabTool(ItemId id)=>id>=ItemId.CrabPickaxe && id<=ItemId.CrabSword;
        public static bool IsBloodstoneGradeTool(ItemId id)=>IsBloodstoneTool(id)||IsCrabTool(id);
        public const float CrabCombatMultiplier=1.5f;
        public const float BloodstoneCombatMultiplier=CrabCombatMultiplier*1.5f;
        public static float ToolCombatMultiplier(ItemId id)=>IsBloodstoneTool(id)?BloodstoneCombatMultiplier:IsCrabTool(id)?CrabCombatMultiplier:1f;
        public static bool IsAlloyTool(ItemId id)=>IsMistTool(id)||IsBloodstoneGradeTool(id);
        public static bool IsTool(ItemId id) => IsStaff(id) || IsAlloyTool(id) || ((int)id>=(int)ItemId.FlintPickaxe && (int)id<=(int)ItemId.FlintSword);
        public static ItemId ToolShape(ItemId id) => IsCrabTool(id)?(ItemId)((int)id-(int)ItemId.CrabPickaxe+(int)ItemId.FlintPickaxe):IsBloodstoneTool(id)?(ItemId)((int)id-(int)ItemId.BloodstonePickaxe+(int)ItemId.FlintPickaxe):IsMistTool(id)?(ItemId)((int)id-(int)ItemId.MistPickaxe+(int)ItemId.FlintPickaxe):id;
        public static int MaxDurability(ItemId id) => (IsBeetleArmor(id)||IsStaff(id))?1000:(IsCrabTool(id)||IsCrabArmor(id))?750:(IsAlloyTool(id)||IsArmor(id))?150:IsTool(id)?15:0;
        public static int StackLimit(ItemId id) => (IsTool(id)||IsArmor(id))?1:InventoryModel.MaxStack;
        public static int PickaxeTier(ItemId id) => (id==ItemId.BloodstonePickaxe||id==ItemId.CrabPickaxe)?3:id==ItemId.MistPickaxe?2:id==ItemId.FlintPickaxe?1:0;
        public static bool CanMine(ItemId material,ItemId equipped) => !IsStaff(equipped) && (material!=ItemId.MiststoneOre || PickaxeTier(equipped)>=1);
        public static ItemId PreferredTool(ItemId material)
        {
            switch(material) {
                case ItemId.Soil: return ItemId.FlintShovel;
                case ItemId.Log: case ItemId.Planks: case ItemId.Workbench: case ItemId.WoodLattice: return ItemId.FlintAxe;
                case ItemId.MiststoneOre: case ItemId.Furnace: case ItemId.Gravel: case ItemId.Stone: case ItemId.StoneBrick: case ItemId.Aggregate: case ItemId.ReinforcedStone: return ItemId.FlintPickaxe;
                default:return ItemId.None;
            }
        }
        public static float MiningSeconds(ItemId material,ItemId equipped) {
            // All log harvesting (including bare hands) takes half the previous time.
            float timeScale=material==ItemId.Log?.5f:1f;
            if(IsBloodstoneTool(equipped) && CanMine(material,equipped))return (2f/1.5f)*timeScale;
            if(IsCrabTool(equipped) && CanMine(material,equipped))return 2f*timeScale;
            if(IsMistTool(equipped) && CanMine(material,equipped))return 3f*timeScale;
            ItemId preferred=PreferredTool(material);
            if((preferred!=ItemId.None && equipped==preferred) ||
               (material==ItemId.Gravel && equipped==ItemId.FlintShovel))return 4f*timeScale;
            return (material==ItemId.Soil||material==ItemId.Gravel?10f:20f)*timeScale;
        }
        public static Color Tint(ItemId id)
        {
            switch(id) {
                case ItemId.BeetleShell:case ItemId.BeetleHelmet:case ItemId.BeetleChest:case ItemId.BeetleLeggings:case ItemId.BeetleBoots:return new Color(.55f,.30f,.70f);
                case ItemId.JellySlice:return new Color(.30f,.72f,.92f);
                case ItemId.HealSlice:return new Color(.36f,.90f,.43f);
                case ItemId.OphanimEssence:return new Color(.95f,.22f,.17f);
                case ItemId.OphanimStone:case ItemId.OphanimStaff:return new Color(.86f,.12f,.08f);
                case ItemId.CrabClaw: case ItemId.CrabPickaxe: case ItemId.CrabAxe: case ItemId.CrabShovel: case ItemId.CrabHoe: case ItemId.CrabSword:
                case ItemId.CrabHelmet: case ItemId.CrabChest: case ItemId.CrabLeggings: case ItemId.CrabBoots: return new Color(.25f,.68f,.58f);
                case ItemId.BloodstoneDustPile: case ItemId.BloodstoneDust: return new Color(.68f,.12f,.10f);
                case ItemId.BloodstoneIngot: case ItemId.BloodstonePickaxe: case ItemId.BloodstoneAxe: case ItemId.BloodstoneShovel: case ItemId.BloodstoneHoe: case ItemId.BloodstoneSword:
                case ItemId.BloodstoneHelmet: case ItemId.BloodstoneChest: case ItemId.BloodstoneLeggings: case ItemId.BloodstoneBoots: return new Color(.63f,.20f,.19f);
                case ItemId.Soil: return new Color(.50f,.30f,.17f);
                case ItemId.Stone: return new Color(.53f,.56f,.59f);
                case ItemId.Gravel: return new Color(.38f,.40f,.43f);
                case ItemId.Log: return new Color(.48f,.28f,.13f);
                case ItemId.Planks: return new Color(.78f,.57f,.31f);
                case ItemId.Stick: return new Color(.66f,.45f,.24f);
                case ItemId.Workbench: return new Color(.72f,.43f,.23f);
                case ItemId.StoneBrick: return new Color(.62f,.69f,.72f);
                case ItemId.Aggregate: return new Color(.40f,.65f,.64f);
                case ItemId.ReinforcedStone: return new Color(.27f,.38f,.48f);
                case ItemId.WoodLattice: return new Color(.90f,.69f,.36f);
                case ItemId.MiststoneOre: return new Color(.35f,.47f,.58f);
                case ItemId.MistHelmet: case ItemId.MistChest: case ItemId.MistLeggings: case ItemId.MistBoots:
                case ItemId.MistIngot: return new Color(.52f,.67f,.79f);
                case ItemId.DryLeaves: return new Color(.68f,.43f,.19f);
                case ItemId.Furnace: return new Color(.46f,.46f,.45f);
                case ItemId.Flint: return new Color(.36f,.41f,.45f);
                case ItemId.MistPickaxe: case ItemId.MistAxe: case ItemId.MistShovel: case ItemId.MistHoe: case ItemId.MistSword: return new Color(.47f,.67f,.82f);
                case ItemId.FlintPickaxe: case ItemId.FlintAxe: case ItemId.FlintShovel:
                case ItemId.FlintHoe: case ItemId.FlintSword: return new Color(.43f,.49f,.53f);
                default: return Color.white;
            }
        }
        public static string Name(ItemId id)
        {
            switch(id) {
                case ItemId.BeetleShell:return "Beetle shell";
                case ItemId.BeetleHelmet:return "Beetle helmet";
                case ItemId.BeetleChest:return "Beetle chest";
                case ItemId.BeetleLeggings:return "Beetle legs";
                case ItemId.BeetleBoots:return "Beetle boots";
                case ItemId.JellySlice:return "Jelly slice";
                case ItemId.HealSlice:return "Heal slice";
                case ItemId.OphanimEssence:return "Ophanim essence";
                case ItemId.OphanimStone:return "Ophanim stone";
                case ItemId.OphanimStaff:return "Ophanim staff";
                case ItemId.CrabClaw:return "Crab claw";
                case ItemId.CrabPickaxe:return "Crab pickaxe";
                case ItemId.CrabAxe:return "Crab axe";
                case ItemId.CrabShovel:return "Crab shovel";
                case ItemId.CrabHoe:return "Crab hoe";
                case ItemId.CrabSword:return "Crab sword";
                case ItemId.CrabHelmet:return "Crab helmet";
                case ItemId.CrabChest:return "Crab chest";
                case ItemId.CrabLeggings:return "Crab legs";
                case ItemId.CrabBoots:return "Crab boots";
                case ItemId.BloodstoneDustPile:return "Bloodstone dust pile";
                case ItemId.BloodstoneDust:return "Bloodstone dust";
                case ItemId.BloodstoneIngot:return "Bloodstone ingot";
                case ItemId.BloodstonePickaxe:return "Bloodstone pickaxe";
                case ItemId.BloodstoneAxe:return "Bloodstone axe";
                case ItemId.BloodstoneShovel:return "Bloodstone shovel";
                case ItemId.BloodstoneHoe:return "Bloodstone hoe";
                case ItemId.BloodstoneSword:return "Bloodstone sword";
                case ItemId.BloodstoneHelmet:return "Bloodstone helmet";
                case ItemId.BloodstoneChest:return "Bloodstone chest";
                case ItemId.BloodstoneLeggings:return "Bloodstone legs";
                case ItemId.BloodstoneBoots:return "Bloodstone boots";
                case ItemId.Soil: return "Soil";
                case ItemId.Stone: return "Stone";
                case ItemId.Gravel: return "Gravel";
                case ItemId.Log: return "Log";
                case ItemId.Planks: return "Planks";
                case ItemId.Stick: return "Stick";
                case ItemId.Workbench: return "Workbench";
                case ItemId.StoneBrick: return "Stone brick";
                case ItemId.Aggregate: return "Aggregate";
                case ItemId.ReinforcedStone: return "Reinforced stone";
                case ItemId.WoodLattice: return "Wood lattice";
                case ItemId.Flint: return "Flint";
                case ItemId.MiststoneOre: return "Miststone ore";
                case ItemId.MistIngot: return "Mist ingot";
                case ItemId.DryLeaves: return "Dry leaves";
                case ItemId.Furnace: return "Furnace";
                case ItemId.FlintPickaxe: return "Flint pickaxe";
                case ItemId.FlintAxe: return "Flint axe";
                case ItemId.FlintShovel: return "Flint shovel";
                case ItemId.FlintHoe: return "Flint hoe";
                case ItemId.FlintSword: return "Flint sword";
                case ItemId.MistPickaxe: return "Mist pickaxe";
                case ItemId.MistAxe: return "Mist axe";
                case ItemId.MistShovel: return "Mist shovel";
                case ItemId.MistHoe: return "Mist hoe";
                case ItemId.MistSword: return "Mist sword";
                case ItemId.MistHelmet:return "Mist helmet"; case ItemId.MistChest:return "Mist chest"; case ItemId.MistLeggings:return "Mist legs"; case ItemId.MistBoots:return "Mist boots";
                default: return "Empty";
            }
        }
        public static string ShortName(ItemId id)
        {
            if(IsStaff(id))return "O. staff";
            if(IsTool(id)) {
                var shape=ToolShape(id);
                return (IsCrabTool(id)?"C. ":IsBloodstoneTool(id)?"B. ":IsMistTool(id)?"M. ":"")+(shape==ItemId.FlintPickaxe?"Pickaxe":shape==ItemId.FlintAxe?"Axe":shape==ItemId.FlintShovel?"Shovel":shape==ItemId.FlintHoe?"Hoe":"Sword");
            }
            if(IsArmor(id))return (IsBeetleArmor(id)?"Be. ":IsCrabArmor(id)?"C. ":IsBloodstoneArmor(id)?"B. ":"M. ")+new[]{"Helm","Chest","Legs","Boots"}[ArmorSlot(id)];
            if(id==ItemId.OphanimEssence)return "O. essence";
            if(id==ItemId.OphanimStone)return "O. stone";
            if(id==ItemId.BloodstoneDustPile)return "B. pile";
            if(id==ItemId.BloodstoneDust)return "B. dust";
            if(id==ItemId.BloodstoneIngot)return "B. ingot";
            return id==ItemId.MiststoneOre?"Mist ore":id==ItemId.DryLeaves?"Leaves":id==ItemId.StoneBrick?"Brick":id==ItemId.ReinforcedStone?"Reinf.":
                id==ItemId.Workbench?"Bench":id==ItemId.WoodLattice?"Lattice":Name(id);
        }
    }

    [Serializable]
    public struct ItemStack
    {
        public ItemId item;
        public int amount;
        // Zero is reserved for migration from pre-durability saves. Broken tools
        // are deleted (amount=0), never written as a zero-wear live tool.
        public int durability;
        public int Durability => Empty?0:ItemCatalog.MaxDurability(item)>0?(durability>0?Mathf.Min(durability,ItemCatalog.MaxDurability(item)):ItemCatalog.MaxDurability(item)):0;
        public bool Empty => !ItemCatalog.Valid(item)||amount<=0;
        public ItemStack(ItemId id,int count) { item=id; amount=count; durability=ItemCatalog.MaxDurability(id); }
        public void Normalize() {
            if(Empty) { item=ItemId.None; amount=0; durability=0; }
            else { amount=Mathf.Clamp(amount,1,ItemCatalog.StackLimit(item)); durability=Durability; }
        }
    }

    public sealed class InventoryModel
    {
        public const int MaxStack=64, SlotCount=36, HotbarCount=9;
        public ItemStack[] slots = new ItemStack[SlotCount];
        // Fixed 3-column stride; player crafting uses the upper-left 2x2.
        public ItemStack[] craft = new ItemStack[9];
        public ItemStack[] armor=new ItemStack[4];
        public ItemStack held;
        public int selected;
        public int Add(ItemId item,int amount,int from=0,int to=SlotCount)
        {
            if(!ItemCatalog.Valid(item)||amount<=0) return Mathf.Max(0,amount);
            for(int pass=0;pass<2 && amount>0;pass++)
                for(int i=from;i<to && amount>0;i++)
                {
                    var slot=slots[i];
                    if(pass==0 && (slot.Empty||slot.item!=item))continue;
                    if(pass==1 && !slot.Empty)continue;
                    if(slot.Empty) slot=new ItemStack(item,0);
                    int count=Mathf.Min(amount,Mathf.Max(0,ItemCatalog.StackLimit(item)-slot.amount));
                    slot.amount+=count; amount-=count; slots[i]=slot;
                }
            return amount;
        }
        // Stack transfer preserves the remaining life of a non-stackable tool.
        public int AddStack(ItemStack stack,int from=0,int to=SlotCount)
        {
            if(stack.Empty)return 0;
            if(ItemCatalog.MaxDurability(stack.item)==0)return Add(stack.item,stack.amount,from,to);
            stack.Normalize();
            for(int i=from;i<to;i++)if(slots[i].Empty){slots[i]=stack;return 0;}
            return stack.amount;
        }
        public bool WearSelected(out bool broken)
        {
            broken=false;
            var s=slots[selected];
            if(s.Empty||!ItemCatalog.IsTool(s.item))return false;
            s.durability=s.Durability-1;
            if(s.durability<=0){s=default;broken=true;}
            slots[selected]=s;
            return true;
        }
        // The HUD and damage resolver both read the actual equipped slots,
        // never the visual armor meshes or the items in the backpack.
        public int EquippedArmorProtection
        {
            get
            {
                int percent=0;
                for(int i=0;i<armor.Length && i<4;i++)
                {
                    var stack=armor[i];
                    if(stack.Empty || ItemCatalog.ArmorSlot(stack.item)!=i)continue;
                    percent+=ItemCatalog.ArmorProtection(stack.item);
                }
                return Mathf.Clamp(percent,0,100);
            }
        }
        public bool WearArmor()
        {
            bool changed=false;
            for(int i=0;i<armor.Length;i++)
            {
                var s=armor[i];
                if(s.Empty||ItemCatalog.ArmorSlot(s.item)!=i)continue;
                s.durability=s.Durability-1;
                armor[i]=s.durability<=0?default:s;
                changed=true;
            }
            return changed;
        }
        public int Capacity(ItemId id)
        {
            int count=0;
            foreach(var slot in slots) if(slot.Empty)count+=ItemCatalog.StackLimit(id); else if(slot.item==id)count+=Mathf.Max(0,ItemCatalog.StackLimit(id)-slot.amount);
            return count;
        }
        public bool CanSpendSelected(ItemId id,int count)
        {
            if(count<0 || !ItemCatalog.Placeable(id) || slots[selected].Empty || slots[selected].item!=id)return false;
            foreach(var slot in slots)if(!slot.Empty && slot.item==id)count-=slot.amount;
            return count<=0;
        }
        public bool SpendSelected(ItemId id,int count)
        {
            if(!CanSpendSelected(id,count))return false;
            int remaining=count;
            for(int j=-1;j<slots.Length && remaining>0;j++) {
                int i=j<0?selected:j;
                if(j>=0 && i==selected)continue;
                var stack=slots[i];
                if(stack.Empty||stack.item!=id)continue;
                int take=Mathf.Min(remaining,stack.amount);
                remaining-=take;stack.amount-=take;stack.Normalize();slots[i]=stack;
            }
            return remaining==0;
        }
        public bool ConsumeSelected(ItemId id)
        {
            var s=slots[selected];
            if(s.Empty||s.item!=id)return false;
            s.amount--;s.Normalize();slots[selected]=s;return true;
        }
        public bool Click(bool crafting,int index,bool split,bool quick,int craftWidth)
        {
            var a=crafting?craft:slots;
            if(index<0||index>=a.Length)return false;
            var slot=a[index];
            bool locked=crafting&&(index/3>=craftWidth||index%3>=craftWidth);
            // Locked extra workbench cells may always be emptied, never refilled.
            if(quick)
            {
                if(slot.Empty)return false;
                int remainder=crafting?AddStack(slot):
                    index<HotbarCount?AddStack(slot,HotbarCount,SlotCount):
                    AddStack(slot,0,HotbarCount);
                if(remainder==slot.amount)return false;
                slot.amount=remainder;slot.Normalize();a[index]=slot;return true;
            }
            if(held.Empty)
            {
                if(slot.Empty)return false;
                int count=split?(slot.amount+1)/2:slot.amount;
                held=slot;held.amount=count;
                slot.amount-=count;slot.Normalize();a[index]=slot;return true;
            }
            if(locked)return false;
            if(slot.Empty || slot.item==held.item)
            {
                int count=Mathf.Min(split?1:held.amount,ItemCatalog.StackLimit(held.item)-(slot.Empty?0:slot.amount));
                if(count<=0)return false;
                if(slot.Empty){slot=held;slot.amount=0;}
                slot.amount+=count;held.amount-=count;held.Normalize();a[index]=slot;return true;
            }
            if(split)return false;
            a[index]=held;held=slot;return true;
        }
        public void ReturnInputs()
        {
            for(int i=0;i<craft.Length;i++) {
                var s=craft[i];if(s.Empty)continue;
                s.amount=AddStack(s);s.Normalize();craft[i]=s;
            }
            if(!held.Empty) { held.amount=AddStack(held);held.Normalize(); }
        }
        public bool CraftOne(int width,bool toInventory)
        {
            var recipe=RecipeBook.Match(craft,width);
            if(recipe==null)return false;
            if(toInventory) {
                if(Capacity(recipe.output.item)<recipe.output.amount)return false;
                Add(recipe.output.item,recipe.output.amount);
            } else {
                if(!held.Empty && held.item!=recipe.output.item)return false;
                if((held.Empty?0:held.amount)+recipe.output.amount>ItemCatalog.StackLimit(recipe.output.item))return false;
                held=new ItemStack(recipe.output.item,(held.Empty?0:held.amount)+recipe.output.amount);
            }
            // Match verifies all nonempty cells, so consume exactly one of each.
            for(int i=0;i<craft.Length;i++) if(!craft[i].Empty) {
                var s=craft[i];s.amount--;s.Normalize();craft[i]=s;
            }
            return true;
        }
    }

    public sealed class CraftRecipe
    {
        public readonly int width,height;
        public readonly ItemId[] inputs;
        public readonly ItemStack output;
        public CraftRecipe(int w,int h,ItemId[] pattern,ItemId id,int amount) {
            width=w;height=h;inputs=pattern;output=new ItemStack(id,amount);
        }
    }
    public static class RecipeBook
    {
        static ItemId P=ItemId.Planks, S=ItemId.Stone, G=ItemId.Gravel, N=ItemId.None, T=ItemId.Stick, F=ItemId.Flint, M=ItemId.MistIngot, B=ItemId.BloodstoneIngot, D=ItemId.BloodstoneDustPile, C=ItemId.CrabClaw, H=ItemId.BeetleShell, E=ItemId.OphanimEssence, O=ItemId.OphanimStone;
        public static readonly CraftRecipe[] All={
            new CraftRecipe(1,1,new[]{ItemId.Log},ItemId.Planks,4),
            new CraftRecipe(1,2,new[]{P,P},ItemId.Stick,4),
            new CraftRecipe(2,2,new[]{P,P,P,P},ItemId.Workbench,1),
            new CraftRecipe(3,3,new[]{S,S,S,S,N,S,S,S,S},ItemId.Furnace,1),
            new CraftRecipe(2,2,new[]{S,S,S,S},ItemId.StoneBrick,4),
            new CraftRecipe(2,2,new[]{G,G,G,G},ItemId.Aggregate,4),
            new CraftRecipe(3,3,new[]{S,S,S,P,N,P,S,S,S},ItemId.ReinforcedStone,6),
            new CraftRecipe(3,2,new[]{P,T,P,P,T,P},ItemId.WoodLattice,4),
            new CraftRecipe(3,3,new[]{F,F,F,N,T,N,N,T,N},ItemId.FlintPickaxe,1),
            new CraftRecipe(2,3,new[]{F,F,F,T,N,T},ItemId.FlintAxe,1),
            new CraftRecipe(2,3,new[]{F,F,T,F,T,N},ItemId.FlintAxe,1),
            new CraftRecipe(1,3,new[]{F,T,T},ItemId.FlintShovel,1),
            new CraftRecipe(2,3,new[]{F,F,N,T,N,T},ItemId.FlintHoe,1),
            new CraftRecipe(2,3,new[]{F,F,T,N,T,N},ItemId.FlintHoe,1),
            new CraftRecipe(1,3,new[]{F,F,T},ItemId.FlintSword,1),
            new CraftRecipe(3,3,new[]{M,M,M,N,T,N,N,T,N},ItemId.MistPickaxe,1),
            new CraftRecipe(2,3,new[]{M,M,M,T,N,T},ItemId.MistAxe,1),
            new CraftRecipe(2,3,new[]{M,M,T,M,T,N},ItemId.MistAxe,1),
            new CraftRecipe(1,3,new[]{M,T,T},ItemId.MistShovel,1),
            new CraftRecipe(2,3,new[]{M,M,N,T,N,T},ItemId.MistHoe,1),
            new CraftRecipe(2,3,new[]{M,M,T,N,T,N},ItemId.MistHoe,1),
            new CraftRecipe(1,3,new[]{M,M,T},ItemId.MistSword,1),
            new CraftRecipe(3,2,new[]{M,M,M,M,N,M},ItemId.MistHelmet,1),
            new CraftRecipe(3,3,new[]{M,N,M,M,M,M,M,M,M},ItemId.MistChest,1),
            new CraftRecipe(3,3,new[]{M,M,M,M,N,M,M,N,M},ItemId.MistLeggings,1),
            new CraftRecipe(3,2,new[]{M,N,M,M,N,M},ItemId.MistBoots,1),
            new CraftRecipe(3,3,new[]{B,B,B,N,T,N,N,T,N},ItemId.BloodstonePickaxe,1),
            new CraftRecipe(2,3,new[]{B,B,B,T,N,T},ItemId.BloodstoneAxe,1),
            new CraftRecipe(2,3,new[]{B,B,T,B,T,N},ItemId.BloodstoneAxe,1),
            new CraftRecipe(1,3,new[]{B,T,T},ItemId.BloodstoneShovel,1),
            new CraftRecipe(2,3,new[]{B,B,N,T,N,T},ItemId.BloodstoneHoe,1),
            new CraftRecipe(2,3,new[]{B,B,T,N,T,N},ItemId.BloodstoneHoe,1),
            new CraftRecipe(1,3,new[]{B,B,T},ItemId.BloodstoneSword,1),
            new CraftRecipe(3,2,new[]{B,B,B,B,N,B},ItemId.BloodstoneHelmet,1),
            new CraftRecipe(3,3,new[]{B,N,B,B,B,B,B,B,B},ItemId.BloodstoneChest,1),
            new CraftRecipe(3,3,new[]{B,B,B,B,N,B,B,N,B},ItemId.BloodstoneLeggings,1),
            new CraftRecipe(3,2,new[]{B,N,B,B,N,B},ItemId.BloodstoneBoots,1),
            new CraftRecipe(3,3,new[]{C,C,C,N,T,N,N,T,N},ItemId.CrabPickaxe,1),
            new CraftRecipe(2,3,new[]{C,C,C,T,N,T},ItemId.CrabAxe,1),
            new CraftRecipe(2,3,new[]{C,C,T,C,T,N},ItemId.CrabAxe,1),
            new CraftRecipe(1,3,new[]{C,T,T},ItemId.CrabShovel,1),
            new CraftRecipe(2,3,new[]{C,C,N,T,N,T},ItemId.CrabHoe,1),
            new CraftRecipe(2,3,new[]{C,C,T,N,T,N},ItemId.CrabHoe,1),
            new CraftRecipe(1,3,new[]{C,C,T},ItemId.CrabSword,1),
            new CraftRecipe(3,2,new[]{C,C,C,C,N,C},ItemId.CrabHelmet,1),
            new CraftRecipe(3,3,new[]{C,N,C,C,C,C,C,C,C},ItemId.CrabChest,1),
            new CraftRecipe(3,3,new[]{C,C,C,C,N,C,C,N,C},ItemId.CrabLeggings,1),
            new CraftRecipe(3,2,new[]{C,N,C,C,N,C},ItemId.CrabBoots,1),
            new CraftRecipe(3,3,new[]{D,D,D,D,D,D,D,D,D},ItemId.BloodstoneDust,1),
            new CraftRecipe(3,2,new[]{H,H,H,H,N,H},ItemId.BeetleHelmet,1),
            new CraftRecipe(3,3,new[]{H,N,H,H,H,H,H,H,H},ItemId.BeetleChest,1),
            new CraftRecipe(3,3,new[]{H,H,H,H,N,H,H,N,H},ItemId.BeetleLeggings,1),
            new CraftRecipe(3,2,new[]{H,N,H,H,N,H},ItemId.BeetleBoots,1),
            new CraftRecipe(3,3,new[]{E,E,E,E,E,E,E,E,E},ItemId.OphanimStone,1),
            new CraftRecipe(1,3,new[]{O,T,T},ItemId.OphanimStaff,1)
        };
        static readonly CraftRecipe HealRecipe=new CraftRecipe(2,1,new[]{ItemId.JellySlice,ItemId.DryLeaves},ItemId.HealSlice,1);
        public static CraftRecipe Match(ItemStack[] grid,int width)
        {
            if(grid==null||grid.Length!=9)return null;
            width=Mathf.Clamp(width,2,3);
            int jelly=0,leaves=0;bool other=false;
            for(int i=0;i<9;i++) {
                if(grid[i].Empty)continue;
                if(i/3>=width||i%3>=width){other=true;break;}
                if(grid[i].item==ItemId.JellySlice)jelly++;
                else if(grid[i].item==ItemId.DryLeaves)leaves++;
                else {other=true;break;}
            }
            if(!other && jelly==1 && leaves==1)return HealRecipe;
            foreach(var recipe in All)
                for(int oy=0;oy<=width-recipe.height;oy++)
                    for(int ox=0;ox<=width-recipe.width;ox++)
                    {
                        bool match=true;
                        for(int y=0;y<3&&match;y++)for(int x=0;x<3;x++) {
                            int px=x-ox,py=y-oy;
                            ItemId required=px>=0&&py>=0&&px<recipe.width&&py<recipe.height?
                                recipe.inputs[px+py*recipe.width]:ItemId.None;
                            var s=grid[x+y*3];
                            if(required==ItemId.None ? !s.Empty : s.Empty||s.item!=required) {match=false;break;}
                        }
                        if(match)return recipe;
                    }
            return null;
        }
    }
}
