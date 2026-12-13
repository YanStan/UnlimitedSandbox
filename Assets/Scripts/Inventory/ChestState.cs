using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.Items
{
    // Each physical section owns its 27 slots. Linking or splitting never
    // moves stacks, duplicates their state, or changes saved coordinates.
    [Serializable]
    public sealed class ChestState
    {
        public const int SlotsPerSection=27, MaxSections=3;
        public int facing; // 0:+Z, 1:+X, 2:-Z, 3:-X
        public ItemStack[] slots=new ItemStack[SlotsPerSection];

        public void Normalize()
        {
            facing=((facing%4)+4)%4;
            if(slots==null || slots.Length!=SlotsPerSection)Array.Resize(ref slots,SlotsPerSection);
            for(int i=0;i<slots.Length;i++)slots[i].Normalize();
        }
        public static Vector3Int Side(int direction)
        {
            switch(direction&3) {
                case 1:return new Vector3Int(0,0,-1);
                case 2:return new Vector3Int(-1,0,0);
                case 3:return new Vector3Int(0,0,1);
                default:return new Vector3Int(1,0,0);
            }
        }
        public static int Facing(Vector3 towardPlayer)
        {
            if(Mathf.Abs(towardPlayer.x)>Mathf.Abs(towardPlayer.z))
                return towardPlayer.x>=0?1:3;
            return towardPlayer.z>=0?0:2;
        }
        static bool Matches(Vector3Int cell,int facing,Func<Vector3Int,ChestState> get)
        {
            var c=get(cell);return c!=null && c.facing==facing;
        }
        // Only a horizontal side-neighbour can link. Snap the new chest to
        // its neighbour's orientation, including when clicked from the side.
        // Front/back, vertical and differently oriented chests are separate.
        public static bool TryPlacement(Vector3Int cell,int preferred,Func<Vector3Int,ChestState> get,out int facing)
        {
            facing=preferred&3;
            if(get(cell)!=null)return false;
            bool picked=false;
            // Prefer a neighbour already facing the same way, then try the
            // other three orientations in a stable order.
            for(int turn=0;turn<4&&!picked;turn++){
                int f=(preferred+turn)&3;Vector3Int side=Side(f);
                if(Matches(cell-side,f,get)||Matches(cell+side,f,get)){facing=f;picked=true;}
            }
            var s=Side(facing);
            int count=1;
            for(int d=-1;d<=1;d+=2)
                for(int n=1;n<=MaxSections;n++)
                {
                    if(!Matches(cell+s*(n*d),facing,get))break;
                    if(++count>MaxSections)return false;
                }
            return true;
        }
        // Stable geometric order (local -X to +X); a click on ANY section
        // opens the exact same ordered row. Valid rows have at most 3 cells.
        public static List<Vector3Int> Row(Vector3Int cell,Func<Vector3Int,ChestState> get)
        {
            var result=new List<Vector3Int>(MaxSections);
            var state=get(cell);if(state==null)return result;
            int f=state.facing;var s=Side(f);var first=cell;
            for(int n=1;n<MaxSections&&Matches(first-s,f,get);n++)first-=s;
            for(int n=0;n<MaxSections&&Matches(first+s*n,f,get);n++)result.Add(first+s*n);
            return result;
        }
        public static bool Joined(Vector3Int cell,int facing,int sign,Func<Vector3Int,ChestState> get)
            => Matches(cell+Side(facing)*sign,facing,get);
    }

    // A non-owning view of a row. The save contains only the section arrays,
    // never a copy of the combined array or an additional inventory ledger.
    public sealed class ChestRowInventory
    {
        readonly ChestState[] sections;
        public ChestRowInventory(ChestState[] sections)
        {
            if(sections==null || sections.Length<1 || sections.Length>ChestState.MaxSections)
                throw new ArgumentException("Expected one to three chest sections");
            this.sections=(ChestState[])sections.Clone();
            foreach(var section in this.sections)if(section==null)throw new ArgumentException("Missing chest section");
        }
        public int SectionCount=>sections.Length;
        public int Count=>sections.Length*ChestState.SlotsPerSection;
        public bool TrySlot(int index,out ItemStack[] array,out int offset)
        {
            array=null;offset=0;
            if(index<0||index>=Count)return false;
            array=sections[index/ChestState.SlotsPerSection].slots;
            offset=index%ChestState.SlotsPerSection;return true;
        }
        public ItemStack Get(int index)
        {
            return TrySlot(index,out var array,out int slot)?array[slot]:default;
        }
        void Set(int index,ItemStack stack)
        {
            if(TrySlot(index,out var array,out int slot)){stack.Normalize();array[slot]=stack;}
        }
        public int Add(ItemStack stack)
        {
            if(stack.Empty)return 0;
            int remaining=stack.amount;
            // Stack existing piles first across all sections; preserve the
            // exact remaining durability when moving a nonstackable item.
            for(int pass=0;pass<2&&remaining>0;pass++)
                for(int i=0;i<Count&&remaining>0;i++){
                    var dest=Get(i);
                    if(pass==0&&(dest.Empty||dest.item!=stack.item))continue;
                    if(pass==1&&!dest.Empty)continue;
                    int space=ItemCatalog.StackLimit(stack.item)-(dest.Empty?0:dest.amount);
                    int take=Mathf.Min(remaining,space);if(take<=0)continue;
                    if(dest.Empty){dest=stack;dest.amount=0;}
                    dest.amount+=take;remaining-=take;Set(i,dest);
                }
            return remaining;
        }
        public bool TransferFromPlayer(InventoryModel model,int index)
        {
            if(index<0||index>=model.slots.Length||!model.held.Empty)return false;
            var stack=model.slots[index];if(stack.Empty)return false;
            int remain=Add(stack);if(remain==stack.amount)return false;
            stack.amount=remain;stack.Normalize();model.slots[index]=stack;return true;
        }
        public bool Click(InventoryModel model,int index,bool split,bool quick)
        {
            if(index<0||index>=Count)return false;
            var slot=Get(index);
            if(quick&&model.held.Empty){
                if(slot.Empty)return false;
                int remain=model.AddStack(slot);
                if(remain==slot.amount)return false;
                slot.amount=remain;Set(index,slot);return true;
            }
            var held=model.held;
            if(held.Empty){
                if(slot.Empty)return false;
                int take=split?(slot.amount+1)/2:slot.amount;
                held=slot;held.amount=take;slot.amount-=take;
            }else if(slot.Empty||slot.item==held.item){
                int take=Mathf.Min(split?1:held.amount,ItemCatalog.StackLimit(held.item)-(slot.Empty?0:slot.amount));
                if(take<=0)return false;
                if(slot.Empty){slot=held;slot.amount=0;}
                slot.amount+=take;held.amount-=take;
            }else{
                if(split)return false;
                var previous=slot;slot=held;held=previous;
            }
            held.Normalize();model.held=held;Set(index,slot);return true;
        }
    }
}
