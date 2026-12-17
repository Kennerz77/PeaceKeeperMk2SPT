using System.Linq;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// An Peacekeeper holds exactly a magazine's worth: 32, 64 Pack-a-Punched. EFT keeps a round in the chamber on top of the
    /// clip, so a reload with a round still chambered came out at 33 (the Mark II's "one always left"). While the
    /// gun is held and not mid-reload, a chambered round plus a full clip is trimmed back by one round from the clip.
    /// </summary>
    internal static class PeacekeeperRounds
    {
        public const int Clip = 32, UpgradedClip = 64;

        /// <summary>
        /// A 64-round Writ of Shamash: Pack-a-Punched and in a Kennerz Zombies match. In normal play the Writ of Shamash keeps a
        /// 32-round magazine (user, 2026-11-16: "to avoid confusion with the mags").
        /// </summary>
        public static bool Upgraded(Weapon gun) => PeacekeeperPaP.IsInfused(gun) && InZombiesMatch();

        // The zombies core's match flag (KennerZombies.ZombiesMatch.Active), read by name: this mod needs no core
        private static System.Reflection.PropertyInfo _zombiesActive;
        private static bool _zombiesLooked;

        public static bool InZombiesMatch()
        {
            if (!_zombiesLooked)
            {
                _zombiesLooked = true;
                _zombiesActive = HarmonyLib.AccessTools.TypeByName("KennerZombies.ZombiesMatch")?.GetProperty("Active",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            }
            try
            {
                return _zombiesActive != null && (bool)_zombiesActive.GetValue(null);
            }
            catch
            {
                return false;
            }
        }

        public static void Check(Player.FirearmController fc)
        {
            try
            {
                if (!(fc?.Item is Weapon gun) || !PeacekeeperIds.Is(gun) || Reloading(fc))
                    return;
                Magazine mag = gun.GetCurrentMagazine();
                // An M4A1 magazine works as in any AR: its own size, plus one in the chamber
                if (mag == null || !PeacekeeperIds.IsClip(mag))
                    return;
                int chambered = gun.Chambers?.Count(c => c.ContainedItem != null) ?? 0;
                int most = PeacekeeperIds.Capacity(mag, Upgraded(gun));
                int extra = mag.Count + chambered - most;
                if (extra <= 0)
                    return;
                Ammo stack = mag.Cartridges.Items.OfType<Ammo>().LastOrDefault();
                if (stack == null)
                    return;
                if (stack.StackObjectsCount > extra)
                    stack.StackObjectsCount -= extra;
                else
                    mag.Cartridges.Remove(stack, false);
                PeacekeeperPlugin.Log.LogInfo($"Peacekeeper: {mag.Count + chambered + extra} rounds after a reload, trimmed to {most}");
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper round count check skipped: {e.Message}");
            }
        }

        private static bool Reloading(Player.FirearmController fc)
        {
            string op = fc.CurrentOperation?.GetType().Name ?? "";
            return op.IndexOf("Reload", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
