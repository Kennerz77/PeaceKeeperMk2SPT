using EFT.InventoryLogic;
using HarmonyLib;

namespace Peacekeeper
{
    /// <summary>
    /// The Peacekeeper magazine's size as it reads: 32/32, and 64/64 only in a Pack-a-Punched gun in a Kennerz Zombies match (user,
    /// 2026-11-16: normal play keeps 32 on the Writ of Shamash too). The item has room for the upgraded count (its template's),
    /// so the cartridge slot itself is set to the size it reads; a magazine taken out still holding more than 32 reads
    /// at the upgraded size until it runs down, in a match only (out of one it reads 32: user, 2026-11-16).
    /// </summary>
    internal static class PeacekeeperMagSize
    {
        public static void Enable(Harmony harmony)
        {
            harmony.Patch(AccessTools.PropertyGetter(typeof(Magazine), nameof(Magazine.MaxCount)),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(PeacekeeperMagSize), nameof(MaxCountPostfix))));
        }

        private static readonly System.Reflection.FieldInfo SlotMax = AccessTools.Field(typeof(StackSlot), "MaxCount");

        private static void MaxCountPostfix(Magazine __instance, ref int __result)
        {
            if (!PeacekeeperIds.IsClip(__instance))
                return;
            Item holder = __instance.CurrentAddress?.Container?.ParentItem;
            bool upgraded = holder is Weapon gun && PeacekeeperIds.Is(gun) ? PeacekeeperRounds.Upgraded(gun)
                : __instance.Count > PeacekeeperIds.Capacity(__instance, false) && PeacekeeperRounds.InZombiesMatch();
            __result = PeacekeeperIds.Capacity(__instance, upgraded);
            // The cartridge slot itself holds that many: the item has room for the Pack-a-Punched count, so 64 rounds
            // could be loaded into a mag reading /32 (user, 2026-11-16)
            if (SlotMax != null && __instance.Cartridges != null && __instance.Cartridges.MaxCount != __result)
                SlotMax.SetValue(__instance.Cartridges, __result);
        }
    }
}
