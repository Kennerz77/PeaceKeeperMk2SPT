using System.Collections;
using BepInEx.Configuration;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The F12 settings: volumes (kept for players), and the dev section with the debug give
    /// (hidden in release builds).
    /// </summary>
    internal static class PeacekeeperSettings
    {
        public const string VolumeSection = "Volume";
        public const string DebugSection = "9. Debug (dev)";

        public static ConfigEntry<float> ShotVolume, FoleyVolume;

        public enum ShotSource { Scar, Peacekeeper }

        public static ConfigEntry<ShotSource> ShotSound;
        private static ConfigEntry<bool> _giveGun, _giveClip, _giveParts, _giveZombies;

        public static void Bind(ConfigFile config)
        {
            ShotVolume = config.Bind(VolumeSection, "Shot", 1f, Volume("The Peacekeeper's fire. (The Pack-a-Punched fire is Pack-a-Punch's \"Pack-a-Punch shot\" slider.)"));
            ShotSound = config.Bind(VolumeSection, "Shot sound", ShotSource.Peacekeeper,
                "Peacekeeper: the gun's original shots, shaped to the SCAR's tone and echo. Scar: the game's own SCAR-L. Both work indoors, outdoors and suppressed. Changes at once.");
            FoleyVolume = config.Bind(VolumeSection, "Reload and handling", 1f, Volume("Drawing, reloading, the bolt and the dry click."));


            _giveGun = config.Bind(DebugSection, "Give an Peacekeeper (hideout)", false,
                "Puts a loaded Peacekeeper and three full magazines in your stash. Use it in the hideout.");
            _giveClip = config.Bind(DebugSection, "Give a magazine (hideout)", false,
                "Puts one full Peacekeeper magazine in your stash. Use it in the hideout.");
            _giveGun.SettingChanged += (_, __) => Press(_giveGun, "weapon");
            _giveParts = config.Bind(DebugSection, "Give every attachment (hideout)", false,
                "Puts one of each Peacekeeper attachment in your stash, the magazines full, to try them in the gunsmith. Use it in the hideout.");
            _giveClip.SettingChanged += (_, __) => Press(_giveClip, "clip");
            _giveParts.SettingChanged += (_, __) => Press(_giveParts, "parts");
            _giveZombies = config.Bind(DebugSection, "Give in a zombies match", false,
                "Hands you the Peacekeeper in a Kennerz Zombies match the way the mystery box does (a full mag, drawn). Only in a match.");
            _giveZombies.SettingChanged += (_, __) =>
            {
                if (!_giveZombies.Value)
                    return;
                _giveZombies.Value = false;
                PeacekeeperZombiesGive.Give();
            };
            PeacekeeperAim.Bind(config, DebugSection);
            PeacekeeperM4.Bind(config, DebugSection);
            PeacekeeperFit.Bind(config);
        }

        /// <summary>A tick box used as a button: it sends the give, then unticks itself.</summary>
        private static void Press(ConfigEntry<bool> entry, string what)
        {
            if (!entry.Value)
                return;
            entry.Value = false;
            PeacekeeperDebugGive.Send(what);
        }


        private static ConfigDescription Volume(string description) => new ConfigDescription(description, new AcceptableValueRange<float>(0f, 1f));
    }
}
