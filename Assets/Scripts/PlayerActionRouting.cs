using Unlimited.Items;

// One authority for deciding what LMB means, shared by the input route
// and the animation player. A sword never enters resource mining.
public static class PlayerActionRouting
{
    public enum Kind { Combat, Work }
    public static bool IsSword(ItemId item)=>ItemCatalog.ToolShape(item)==ItemId.FlintSword;
    public static Kind Resolve(ItemId item,bool aimedAtMob,bool combatHeld,bool resourceAvailable)
    {
        return IsSword(item)||ItemCatalog.IsStaff(item)||aimedAtMob||combatHeld||!resourceAvailable?Kind.Combat:Kind.Work;
    }
}
