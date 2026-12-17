using System;
using System.Reflection;
using EFT.InventoryLogic;

namespace Peacekeeper
{
    /// <summary>
    /// Whether a gun wears a camo of Dr. K's Weapon Camos, if that mod is there. Reached by reflection: neither mod needs the
    /// other, in any load order.
    /// </summary>
    internal static class PeacekeeperCamos
    {
        private static Func<Item, bool> _wears;
        private static bool _looked;

        public static bool Wears(Item gun)
        {
            if (!_looked)
                Find();
            if (_wears == null)
                return false;
            try
            {
                return _wears(gun);
            }
            catch (Exception e)
            {
                _wears = null;
                PeacekeeperPlugin.Log.LogWarning($"Weapon Camos can't be asked any more: {e.GetBaseException().Message}");
                return false;
            }
        }

        // First asked for an icon, long after every plugin has loaded
        private static void Find()
        {
            _looked = true;
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("com.kennerz.weaponcamos", out BepInEx.PluginInfo info) || info.Instance == null)
                return;
            try
            {
                MethodInfo wears = info.Instance.GetType().Assembly.GetType("WeaponCamos.WeaponCamoApi", true).GetMethod("Wears", BindingFlags.Static | BindingFlags.Public);
                _wears = (Func<Item, bool>)Delegate.CreateDelegate(typeof(Func<Item, bool>), wears);
            }
            catch (Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Weapon Camos is there but can't be asked: {e.GetBaseException().Message}");
            }
        }
    }
}
