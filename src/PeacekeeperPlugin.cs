using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// Client side of the Peacekeeper. Pack-a-Punch support is optional (soft dependency): nothing here touches
    /// PaP unless it's installed.
    /// </summary>
    [BepInPlugin(PluginGuid, "Kenner-PeacekeeperMK2", "1.0.0")] // Forge rule: "Username-ModName"
    [BepInDependency("com.kennerz.paphideoutmodule", BepInDependency.DependencyFlags.SoftDependency)]
    public class PeacekeeperPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.kennerz.peacekeeper"; // same GUID as the server mod (Forge rule)

        internal static ManualLogSource Log;

        /// <summary>Runs the mod's coroutines.</summary>
        internal static MonoBehaviour Runner;

        private void Awake()
        {
            // Release builds: F12 shows players only their own settings
            ReleaseMenu.Install(this, d => d.Section == "1. Normal gameplay" || d.Section == PeacekeeperSettings.VolumeSection); // volumes + normal play only (user, 2026-11-17)
            Log = Logger;
            Runner = this;
            PeacekeeperSettings.Bind(Config);
            PeacekeeperNormalGame.Enable(Config, gameObject);
            PeacekeeperSounds.Enable();
            var harmony = new HarmonyLib.Harmony(PluginGuid);
            Try("Weapon root reset", () =>
            {
                PeacekeeperRootReset.Enable(harmony);
                gameObject.AddComponent<PeacekeeperFitKeeper>();
            });
            Try("Magazine size", () => PeacekeeperMagSize.Enable(harmony));
            Try("Check text", () => PeacekeeperCheckText.Enable(harmony));
            // No hideout wall buy or ammo box (user, 2026-12-14: "remove the chalk from the hideout"; the code went on
            // 2026-12-17, copy in 1_Releases\Backup\peacekeeper_wallbuy_20261217): the Peacekeeper trader and the flea
            // sell the gun, its magazines and its attachments. No sell price of its own either (user, 2026-12-17: "make
            // peacekeeper sell like normal gun"): traders pay their usual share for it and whatever is on it, and
            // Pack-a-Punch adds its own fee for an infused one.
            Try("Hip-fire aim", () => PeacekeeperAim.Enable(harmony));
            Try("SCAR shot sounds", () => PeacekeeperScarSound.Enable(gameObject));
            Try("Muzzle flash", () => PeacekeeperMuzzle.Enable(harmony));
            Try("M4A1 animations", () => PeacekeeperM4.Enable(harmony));
            Try("Laser module", () => PeacekeeperLaser.Enable(harmony));
            Try("Gunsmith pins", () => PeacekeeperGunsmithPins.Enable(harmony));
            Try("Dry click", () => PeacekeeperDryClick.Enable(harmony));
            Try("Shot loop", () => PeacekeeperScarSound.Enable(harmony));
            Try("Model and icon", () =>
            {
                PeacekeeperModels.Enable(harmony);
                PeacekeeperIcons.Enable(harmony);
            });
            Try("Item window centring", () => PeacekeeperPreview.Enable(harmony));
            Try("Draw and menu pose", () =>
            {
                PeacekeeperBootUp.Enable(harmony);
                PeacekeeperMenuPose.Enable(harmony);
            });
            Try("Shot sound", () =>
            {
                PeacekeeperShotSound.Enable(harmony);
                gameObject.AddComponent<PeacekeeperShotSound>();
            });
            PeacekeeperPaP.Setup();
            gameObject.AddComponent<PeacekeeperTracker>();
            Log.LogInfo("Peacekeeper loaded");
        }

        private static void Try(string what, System.Action enable)
        {
            try
            {
                enable();
            }
            catch (System.Exception e)
            {
                Log.LogError($"{what} patches failed: {e}");
            }
        }
    }
}
