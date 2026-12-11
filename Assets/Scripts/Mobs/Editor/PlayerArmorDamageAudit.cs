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
            int mantis=TestMonster.TierContactDamage(5), eye=TestMonster.TierContactDamage(10);
            Check(TestMonster.TierContactDamage(2)==400,"Beetle and jellyfish damage");
            Check(TestMonster.CrabDamage==400 && HumanoidGolemTest.Damage==200,"Starter damage unchanged");
            Check(mantis==1000 && eye==2000,"Expected raw damage");
            Check(model.EquippedArmorProtection==0,"Empty armor");
            Check(PlayerCombat.CalculateReceivedDamage(mantis,0)==1000,"Unarmored damage");

            CheckSet(model,ItemId.MistHelmet,80,200,400,mantis,eye);
            CheckSet(model,ItemId.CrabHelmet,86,140,280,mantis,eye);
            CheckSet(model,ItemId.BloodstoneHelmet,86,140,280,mantis,eye);
            CheckSet(model,ItemId.BeetleHelmet,90,100,200,mantis,eye);

            model.armor[0]=new ItemStack(ItemId.MistHelmet,1);
            Check(model.EquippedArmorProtection==88,"Mixed mist and beetle");
            Check(PlayerCombat.CalculateReceivedDamage(eye,model.EquippedArmorProtection)==240,"Mixed damage");
            model.armor[0]=new ItemStack(ItemId.BeetleChest,1);
            Check(model.EquippedArmorProtection==72,"Wrong-slot armor ignored");
            CheckSet(model,ItemId.BeetleHelmet,90,100,200,mantis,eye);
            for(int i=0;i<model.armor.Length;i++)model.armor[i].durability=1;
            int snapshot=model.EquippedArmorProtection;
            int hp=PlayerCombat.MaxHealth-PlayerCombat.CalculateReceivedDamage(eye,snapshot);
            Check(hp==800,"The last durability point still protects from this hit");
            model.WearArmor();
            Check(model.EquippedArmorProtection==0,"Armor broken only after the hit");
            Check(PlayerCombat.CalculateReceivedDamage(eye,model.EquippedArmorProtection)==2000,"Next hit uses new protection");
            Check(PlayerCombat.CalculateReceivedDamage(4000,100)==0,"Full protection");
            Check(PlayerCombat.CalculateReceivedDamage(4000,150)==0,"Clamp excessive protection");
            Check(PlayerCombat.CalculateReceivedDamage(4000,-1)==4000,"Clamp negative protection");
            Check(PlayerCombat.CalculateReceivedDamage(0,90)==0,"Zero attack");
            Debug.Log("[Combat] Incoming armor damage tests passed.");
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
