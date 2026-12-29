using System;
using UnityEngine;

namespace Unlimited.Items
{
    // Independent, serializable state for each placed furnace.
    [Serializable]
    public sealed class FurnaceState
    {
        public const int Fuel=0, IgnitionA=1, IgnitionB=2, Ore=3, Output=4;
        public const float FuelSeconds=20f, SmeltSeconds=5f;
        public const float CoalSeconds=FuelSeconds*8f, BronzeSmeltSeconds=SmeltSeconds*8f;
        public const float IronSmeltSeconds=BronzeSmeltSeconds*3f;
        public const float ObsidianSmeltSeconds=IronSmeltSeconds*8f;
        // ironFurnace is the existing iron-or-better heat gate. New higher
        // tiers can extend this property without changing saved item IDs.
        public bool SupportsLiquidObsidian=>ironFurnace;
        public bool ironFurnace; // Set by the placed block, persisted with the slots.
        public int facing; // Local +Z points toward 0:+Z, 1:+X, 2:-Z, 3:-X. Old saves default to 0.
        public float Speed=>ironFurnace?5f:1f;
        static float FuelDuration(ItemId id)=>id==ItemId.Coal?CoalSeconds:(id==ItemId.Log || id==ItemId.FoxPelt)?FuelSeconds:0f;
        static float SmeltDuration(ItemId input)=>input==ItemId.LiquidObsidian?ObsidianSmeltSeconds:input==ItemId.IronOre?IronSmeltSeconds:input==ItemId.BronzeDust?BronzeSmeltSeconds:SmeltSeconds;
        float RequiredTime=>SmeltDuration(slots[Ore].item);
        bool HasFuel=>!slots[Fuel].Empty && FuelDuration(slots[Fuel].item)>0f;
        void LoadFuel(){burnRemaining=FuelDuration(slots[Fuel].item);Consume(Fuel);}
        public ItemStack[] slots=new ItemStack[5];
        public double burnRemaining, smeltProgress;
        const double Epsilon=0.0000001;
        public bool Lit => burnRemaining>0f;
        bool Has(int index,ItemId id) => !slots[index].Empty && slots[index].item==id;
        static bool IsTinder(ItemId id)=>id==ItemId.DryLeaves||id==ItemId.FoxPelt;
        bool HasTinder(int index)=>!slots[index].Empty && IsTinder(slots[index].item);
        public bool CanIgnite => !Lit && HasFuel &&
            ((Has(IgnitionA,ItemId.Stick)&&HasTinder(IgnitionB)) ||
             (Has(IgnitionB,ItemId.Stick)&&HasTinder(IgnitionA)));
        static ItemId SmeltResult(ItemId input)=>input==ItemId.LiquidObsidian?ItemId.ObsidianIngot:input==ItemId.IronOre?ItemId.IronIngot:input==ItemId.MiststoneOre?ItemId.MistIngot:input==ItemId.BloodstoneDust?ItemId.BloodstoneIngot:input==ItemId.BronzeDust?ItemId.BronzeIngot:ItemId.None;
        bool AllowsOre(ItemId item)=>SmeltResult(item)!=ItemId.None &&
            (item!=ItemId.LiquidObsidian || SupportsLiquidObsidian);
        public bool CanSmelt => !slots[Ore].Empty && AllowsOre(slots[Ore].item) &&
            (slots[Output].Empty || Has(Output,SmeltResult(slots[Ore].item))&&slots[Output].amount<InventoryModel.MaxStack);
        public void Normalize()
        {
            facing=((facing%4)+4)%4;
            if(slots==null || slots.Length!=5) Array.Resize(ref slots,5);
            for(int i=0;i<5;i++)slots[i].Normalize();
            burnRemaining=double.IsNaN(burnRemaining)?0:Math.Max(0,Math.Min(burnRemaining,CoalSeconds));
            smeltProgress=double.IsNaN(smeltProgress)?0:Math.Max(0,Math.Min(smeltProgress,RequiredTime));
            if(slots[Ore].Empty || !AllowsOre(slots[Ore].item))smeltProgress=0;
        }
        void Consume(int i)
        {
            var s=slots[i];s.amount--;s.Normalize();slots[i]=s;
        }
        public bool TryIgnite()
        {
            if(!CanIgnite)return false;
            LoadFuel();Consume(IgnitionA);Consume(IgnitionB);
            return true;
        }
        public bool Tick(double seconds)
        {
            if(!Lit || seconds<=0)return false;
            // Work and fuel are measured in normal-furnace seconds. Scale BOTH.
            seconds*=Speed;
            while(seconds>0 && Lit)
            {
                double step=Math.Min(seconds,burnRemaining);
                if(CanSmelt)step=Math.Min(step,Math.Max(0,RequiredTime-smeltProgress));
                burnRemaining=Math.Max(0,burnRemaining-step);
                if(burnRemaining<Epsilon)burnRemaining=0;
                seconds-=step;
                if(CanSmelt)
                {
                    smeltProgress+=step;
                    if(smeltProgress>=RequiredTime-Epsilon)
                    {
                        var result=SmeltResult(slots[Ore].item);
                        Consume(Ore);
                        slots[Output]=new ItemStack(result,(slots[Output].Empty?0:slots[Output].amount)+1);
                        smeltProgress=0;
                    }
                }
                if(!Lit)
                {
                    if(CanSmelt && HasFuel)LoadFuel();
                    // Bronze needs two logs; keep partial progress if the fire goes out.
                    else if(slots[Ore].item!=ItemId.BronzeDust && slots[Ore].item!=ItemId.IronOre && slots[Ore].item!=ItemId.LiquidObsidian)smeltProgress=0;
                }
                // At a zero-length boundary a completed ore is processed above.
                if(step<=0 && !CanSmelt)break;
            }
            return true;
        }
        bool Accepts(int index,ItemId id)
        {
            return index==Fuel?FuelDuration(id)>0f:
                index==IgnitionA||index==IgnitionB?id==ItemId.Stick||IsTinder(id):
                index==Ore&&AllowsOre(id);
        }
        public bool Click(InventoryModel model,int i,bool split,bool quick)
        {
            if(i<0||i>=slots.Length)return false;
            var s=slots[i];var held=model.held;var previousItem=s.item;
            if(quick)
            {
                if(s.Empty)return false;
                int left=model.Add(s.item,s.amount);
                if(left==s.amount)return false;
                s.amount=left;
            }
            else if(held.Empty || i==Output)
            {
                if(s.Empty || !held.Empty && held.item!=s.item)return false;
                int count=Mathf.Min(split?(s.amount+1)/2:s.amount,
                    ItemCatalog.StackLimit(s.item)-(held.Empty?0:held.amount));
                if(count<=0)return false;
                model.held=new ItemStack(s.item,(held.Empty?0:held.amount)+count);
                s.amount-=count;
            }
            else
            {
                if(!Accepts(i,held.item))return false;
                if(s.Empty || s.item==held.item)
                {
                    int count=Mathf.Min(split?1:held.amount,ItemCatalog.StackLimit(held.item)-(s.Empty?0:s.amount));
                    if(count<=0)return false;
                    s=new ItemStack(held.item,(s.Empty?0:s.amount)+count);
                    held.amount-=count;held.Normalize();model.held=held;
                }
                else
                {
                    if(split)return false;
                    model.held=s;s=held;
                }
            }
            s.Normalize();slots[i]=s;
            if(i==Ore && (s.Empty||s.item!=previousItem))smeltProgress=0;
            return true;
        }
        public string Status => Lit ?
            "FIRE: "+(int)Math.Ceiling(burnRemaining/Speed)+" s   |   ORE: "+(int)Math.Floor(smeltProgress/RequiredTime*100)+"%" :
            "COLD — fuel + stick + (leaves / fox pelt)"+(smeltProgress>0?(" | ORE: "+(int)Math.Floor(smeltProgress/RequiredTime*100)+"%"):"");
    }
}
