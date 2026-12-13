#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using Unlimited.Items;

namespace Unlimited.Mobs
{
    internal static class PlayerArmorDamageAudit
    {
        [MenuItem("Unlimited/Combat/Test incoming armor damage")]
        static void Run()
        {
            var model=new InventoryModel();
            Check(PlayerCombat.StaffDamage==1000 && PlayerCombat.StaffRange==30f &&
                Mathf.Approximately(PlayerCombat.StaffCooldown,.325f),"existing staff combat stats");
            Check(PlayerCombat.StaffShotReady(80,-1,1f,0f),"initial staff shot");
            Check(!PlayerCombat.StaffShotReady(80,80,2f,1f+PlayerCombat.StaffCooldown),"two input paths cannot fire on the same frame");
            Check(!PlayerCombat.StaffShotReady(81,80,1.3f,1f+PlayerCombat.StaffCooldown),"staff cooldown blocks charge use");
            Check(PlayerCombat.StaffShotReady(82,80,1f+PlayerCombat.StaffCooldown,1f+PlayerCombat.StaffCooldown),"staff fires after cooldown");
            model.slots[0]=new ItemStack(ItemId.OphanimStaff,1);
            Check(model.WearSelected(out bool brokeStaff) && !brokeStaff &&
                model.slots[0].Durability==999,"one cast uses one charge");
            model.slots[0]=new ItemStack(ItemId.OphanimStaff,1){durability=1};
            Check(model.WearSelected(out brokeStaff) && brokeStaff && model.slots[0].Empty,"last charge breaks staff");
            int mantis=TestMonster.TierContactDamage(5), eye=TestMonster.TierContactDamage(10);
            Check(TestMonster.TierContactDamage(2)==133,"Beetle damage unchanged");
            Check(TestMonster.OphanimAttackRange==20f,"Ophanim range 20m");
            Check(Mathf.Approximately(TestMonster.OphanimMoveRate(10,ItemId.OphanimStaff),.2f),"held staff slows eye movement fivefold");
            Check(TestMonster.OphanimMoveRate(10,ItemId.IronSword)==1f &&
                TestMonster.OphanimMoveRate(10,ItemId.None)==1f,"unequipped staff restores movement speed");
            Check(TestMonster.OphanimMoveRate(2,ItemId.OphanimStaff)==1f &&
                TestMonster.OphanimMoveRate(5,ItemId.OphanimStaff)==1f,"staff does not slow other mobs");
            Check(TestMonster.CrabDamage==400 && HumanoidGolemTest.Damage==200,"Starter damage unchanged");
            Check(mantis==333 && eye==889,"Expected raw damage");
            Check(model.EquippedArmorProtection==0,"Empty armor");
            Check(PlayerCombat.CalculateReceivedDamage(mantis,0)==333,"Unarmored damage");

            CheckSet(model,ItemId.MistHelmet,80,67,178,mantis,eye);
            CheckSet(model,ItemId.CrabHelmet,86,47,124,mantis,eye);
            CheckSet(model,ItemId.BloodstoneHelmet,86,47,124,mantis,eye);
            CheckMetalSet(model,ItemId.BronzeHelmet,93f,70,200);
            CheckMetalSet(model,ItemId.IronHelmet,96.5f,35,300);
            CheckMetalSet(model,ItemId.BeetleHelmet,ItemCatalog.BeetleFullProtection,53,1000);

            model.armor[0]=new ItemStack(ItemId.MistHelmet,1);
            Check(model.EquippedArmorProtection==92,"Mixed mist and beetle");
            Check(PlayerCombat.CalculateReceivedDamage(eye,model.EquippedArmorProtectionExact)==73,"Mixed damage");
            model.armor[0]=new ItemStack(ItemId.BeetleChest,1);
            Check(model.EquippedArmorProtection==76,"Wrong-slot armor ignored");
            CheckMetalSet(model,ItemId.BeetleHelmet,ItemCatalog.BeetleFullProtection,53,1000);
            for(int i=0;i<model.armor.Length;i++)model.armor[i].durability=1;
            float snapshot=model.EquippedArmorProtectionExact;
            int hp=PlayerCombat.MaxHealth-PlayerCombat.CalculateReceivedDamage(eye,snapshot);
            Check(hp==953,"The last durability point still protects from this hit");
            model.WearArmor();
            Check(model.EquippedArmorProtection==0,"Armor broken only after the hit");
            Check(PlayerCombat.CalculateReceivedDamage(eye,model.EquippedArmorProtection)==889,"Next hit uses new protection");
            Check(PlayerCombat.CalculateReceivedDamage(4000,100)==0,"Full protection");
            Check(PlayerCombat.CalculateReceivedDamage(4000,150)==0,"Clamp excessive protection");
            Check(PlayerCombat.CalculateReceivedDamage(4000,-1)==4000,"Clamp negative protection");
            Check(PlayerCombat.CalculateReceivedDamage(0,90)==0,"Zero attack");
            Debug.Log("[Combat] Incoming armor damage tests passed.");
        }
        static void CheckMetalSet(InventoryModel model,ItemId helmet,float protection,int received,int durability)
        {
            for(int i=0;i<4;i++)
            {
                model.armor[i]=new ItemStack((ItemId)((int)helmet+i),1);
                Check(model.armor[i].Durability==durability,"Metal durability unchanged");
            }
            Check(Mathf.Abs(model.EquippedArmorProtectionExact-protection)<.0001f,"Exact armor "+helmet);
            Check(PlayerCombat.CalculateReceivedDamage(1000,model.EquippedArmorProtectionExact)==received,"Exact damage "+helmet);
        }
        static void CheckSet(InventoryModel model,ItemId helmet,int armor,int mantisDamage,int eyeDamage,int mantis,int eye)
        {
            for(int i=0;i<4;i++)model.armor[i]=new ItemStack((ItemId)((int)helmet+i),1);
            Check(model.EquippedArmorProtection==armor,"Armor "+helmet);
            Check(PlayerCombat.CalculateReceivedDamage(mantis,model.EquippedArmorProtection)==mantisDamage,"Mantis "+helmet);
            Check(PlayerCombat.CalculateReceivedDamage(eye,model.EquippedArmorProtection)==eyeDamage,"Ophanim "+helmet);
        }
        static void Check(bool condition,string message)
        {
            if(!condition)throw new InvalidOperationException("[Combat] "+message);
        }
    }
}
#endif
