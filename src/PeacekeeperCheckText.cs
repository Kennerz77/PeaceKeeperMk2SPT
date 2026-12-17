using EFT;
using EFT.UI;
using HarmonyLib;

namespace Peacekeeper
{
    /// <summary>
    /// A magazine check on the Peacekeeper reads the game's own rough count ("Approx. 15", "Less than 5", "Full", "Empty")
    /// rather than the exact number (user, 2026-11-16): you only get a look down the top of the magazine.
    /// </summary>
    internal static class PeacekeeperCheckText
    {
        public static void Enable(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(AmmoCountPanel), nameof(AmmoCountPanel.GetAmmoCountByLevel)),
                new HarmonyMethod(AccessTools.Method(typeof(PeacekeeperCheckText), nameof(Prefix))));
        }

        private static void Prefix(ref int level)
        {
            try
            {
                Player me = LocalPlayer.Get();
                if (me?.HandsController?.Item != null && PeacekeeperIds.Is(me.HandsController.Item) && level > 1)
                    level = 1;
            }
            catch
            {
            }
        }
    }
}
