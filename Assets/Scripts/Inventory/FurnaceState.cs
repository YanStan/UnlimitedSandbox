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
        public ItemStack[] slots=new ItemStack[5];
        public double burnRemaining, smeltProgress;
        const double Epsilon=0.0000001;
        public bool Lit => burnRemaining>0f;
        bool Has(int index,ItemId id) => !slots[index].Empty && slots[index].item==id;
        public bool CanIgnite => !Lit && Has(Fuel,ItemId.Log) &&
            ((Has(IgnitionA,ItemId.Stick)&&Has(IgnitionB,ItemId.DryLeaves)) ||
             (Has(IgnitionB,ItemId.Stick)&&Has(IgnitionA,ItemId.DryLeaves)));
        static ItemId SmeltResult(ItemId input)=>input==ItemId.MiststoneOre?ItemId.MistIngot:input==ItemId.BloodstoneDust?ItemId.BloodstoneIngot:ItemId.None;
        public bool CanSmelt => !slots[Ore].Empty && SmeltResult(slots[Ore].item)!=ItemId.None &&
            (slots[Output].Empty || Has(Output,SmeltResult(slots[Ore].item))&&slots[Output].amount<InventoryModel.MaxStack);
        public void Normalize()
        {
            if(slots==null || slots.Length!=5) Array.Resize(ref slots,5);
            for(int i=0;i<5;i++)slots[i].Normalize();
            burnRemaining=double.IsNaN(burnRemaining)?0:Math.Max(0,Math.Min(burnRemaining,FuelSeconds));
            smeltProgress=double.IsNaN(smeltProgress)?0:Math.Max(0,Math.Min(smeltProgress,SmeltSeconds));
            if(slots[Ore].Empty || SmeltResult(slots[Ore].item)==ItemId.None)smeltProgress=0;
        }
        void Consume(int i)
        {
            var s=slots[i];s.amount--;s.Normalize();slots[i]=s;
        }
        public bool TryIgnite()
        {
            if(!CanIgnite)return false;
            Consume(Fuel);Consume(IgnitionA);Consume(IgnitionB);
            burnRemaining=FuelSeconds;return true;
        }
        public bool Tick(double seconds)
        {
            if(!Lit || seconds<=0)return false;
            while(seconds>0 && Lit)
            {
                double step=Math.Min(seconds,burnRemaining);
                if(CanSmelt)step=Math.Min(step,SmeltSeconds-smeltProgress);
                burnRemaining=Math.Max(0,burnRemaining-step);
                if(burnRemaining<Epsilon)burnRemaining=0;
                seconds-=step;
                if(CanSmelt)
                {
                    smeltProgress+=step;
                    if(smeltProgress>=SmeltSeconds-Epsilon)
                    {
                        var result=SmeltResult(slots[Ore].item);
                        Consume(Ore);
                        slots[Output]=new ItemStack(result,(slots[Output].Empty?0:slots[Output].amount)+1);
                        smeltProgress=0;
                    }
                }
                if(!Lit)
                {
                    if(CanSmelt && Has(Fuel,ItemId.Log)) {Consume(Fuel);burnRemaining=FuelSeconds;}
                    else smeltProgress=0;
                }
                // At a zero-length boundary a completed ore is processed above.
                if(step<=0 && !CanSmelt)break;
            }
            return true;
        }
        static bool Accepts(int index,ItemId id)
        {
            return index==Fuel?id==ItemId.Log:
                index==IgnitionA||index==IgnitionB?id==ItemId.Stick||id==ItemId.DryLeaves:
                index==Ore&&SmeltResult(id)!=ItemId.None;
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
            "FIRE: "+(int)Math.Ceiling(burnRemaining)+" s   |   ORE: "+(int)Math.Floor(smeltProgress/SmeltSeconds*100)+"%" :
            "COLD — add log, stick and dry leaves";
    }
}
