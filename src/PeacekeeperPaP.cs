using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using EFT;
using EFT.InventoryLogic;
using PaPHideoutModule;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// Everything the Peacekeeper asks of Pack-a-Punch. PaP is optional: callers go through <see cref="PeacekeeperPaP"/>,
    /// which only touches this class (and so only loads PaPHideoutModule.dll) when PaP is installed.
    /// </summary>
    internal static class PeacekeeperPaPBridge
    {
        public static bool IsInfused(Item item) => PaPApi.IsInfused(item) && !InMachine(item);

        public static bool IsOrigins(Item item) => IsInfused(item) && PaPApi.IsOriginsGun(item);

        /// <summary>What the machine added to the gun's worth: its fee, which depends on the mode picked in PaP.</summary>
        public static int InfusedFeeRub => PaPApi.BonusesActive ? 500_000 : 5_000;

        // Weapons infused when the set last changed (profile ids), so a change can tell which ones were just stripped
        private static HashSet<string> _infused = new HashSet<string>();

        // Guns the machine has just infused (profile id -> when): the server says yes before the gun goes in, but
        // like PaP's camo, the upgraded look waits until it comes back out (WeaponUpgraded). The timeout only
        // covers a sequence that never finishes (leaving the hideout mid-way); the machine takes about 4 s
        private static readonly Dictionary<string, float> Upgrading = new Dictionary<string, float>();
        private const float MachineTimeout = 15f;

        private static bool InMachine(Item item)
        {
            if (Upgrading.Count == 0)
                return false;
            string id = PaPApi.OriginalId(item.Id);
            if (!Upgrading.TryGetValue(id, out float since))
                return false;
            if (Time.time - since < MachineTimeout)
                return true;
            Upgrading.Remove(id);
            return false;
        }

        public static void Setup()
        {
            PaPApi.RegisterName(PeacekeeperIds.Weapon, PeacekeeperIds.UpgradedName);
            // Its own shot stays as it is (the original's Pack-a-Punched shot replaces it, registered by the view)
            PaPApi.NoShotTail(PeacekeeperIds.Weapon);
            // The bare metal (split off by the original's camo map) and the glowing cells keep their look in the Origins
            // machine too (its look paints cut-out materials unless told not to)
            PaPApi.KeepOriginsPlain("_metal");
            PaPApi.KeepOriginsPlain("peacekeeper_body_power");
            // Without these the whole gun went blue (its parts are drawn as the gun itself): the crystal stays on the
            // receiver, everything fitted to it is metal plating (user, 2026-12-14)
            foreach (string part in OriginsMetal)
                PaPApi.SetOriginsLook("peacekeeper_" + part, false);
            // The camo drawn smaller (user, 2026-11-15); where it goes is split at build time by the original's own
            // camo map (bare metal keeps its look). PaP 2.1.2+ only: an older PaP just keeps its size
            try
            {
                SmallerCamo();
            }
            catch (System.MissingMethodException)
            {
            }
            PaPApi.WeaponUpgraded += OnUpgraded;
            PaPApi.InfusedChanged += OnInfusedChanged;
            _infused = new HashSet<string>(PaPApi.InfusedIds);
        }

        // Material names after "peacekeeper_": both the gun's own parts and the original's attachments
        private static readonly string[] OriginsMetal =
        {
            "sights", "barrel", "silencer", "handguard", "handstop", "foregrip", "grip", "stock", "bolt", "mag_", "ext_mag", "dbal",
        };

        public const float CamoTiling = 1f;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void SmallerCamo()
        {
            try
            {
                OwnLooks();
            }
            catch (System.MissingMethodException)
            {
                // PaP before 2.2.1: one size for every look
                PaPApi.SetCamoTiling("peacekeeper_body", CamoTiling);
            }
        }

        /// <summary>
        /// The default camo small; the Origins crystal's dark splotches big and bold (bigger pattern, less glow over
        /// it: user, 2026-11-15). PaP 2.2.1+.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void OwnLooks()
        {
            PaPApi.SetCamoTiling("peacekeeper_body", CamoTiling, OriginsTiling);
            PaPApi.SetOriginsGlow("peacekeeper_body", OriginsGlow);
        }

        public const float OriginsTiling = 1f;
        public const float OriginsGlow = 1f;

        // Out of the machine: the red power cells and the camo show
        private static void OnUpgraded(Item item)
        {
            if (item != null && Upgrading.Remove(item.Id))
                RefreshAll();
        }

        /// <summary>
        /// The infused set changed (an upgrade, a strip, a profile sync): every live Peacekeeper model redoes its power
        /// cells and camo at once, rather than when the gun is next drawn.
        /// </summary>
        private static void OnInfusedChanged()
        {
            var now = new HashSet<string>(PaPApi.InfusedIds);
            // One gun newly infused while in the hideout is the machine at work (a profile sync happens at the menu,
            // with no player, and can bring several at once)
            List<string> added = now.Where(id => !_infused.Contains(id)).ToList();
            if (added.Count == 1 && LocalPlayer.Get() is HideoutPlayer)
                Upgrading[added[0]] = Time.time;
            foreach (string id in _infused.Where(id => !now.Contains(id)))
                Upgrading.Remove(id);
            _infused = now;
            RefreshAll();
        }

        private static void RefreshAll()
        {
            foreach (PeacekeeperView view in PeacekeeperView.Live.ToList())
                view?.Refresh();
        }

        public static string OriginalId(string itemId) => PaPApi.OriginalId(itemId);

        public static void ApplyCamo(GameObject model, Item item) => PaPApi.ApplyCamo(model, item);

        public static void KeepOwnShot() => PaPApi.KeepOwnShotSound(PeacekeeperIds.Weapon);
    }

    /// <summary>Pack-a-Punch hooks that are safe to call with or without PaP installed.</summary>
    internal static class PeacekeeperPaP
    {
        // PaP 2.0.0 or newer: older ones lack the API these features call (an older one is treated as not installed)
        public static readonly bool Installed =
            Chainloader.PluginInfos.TryGetValue("com.kennerz.paphideoutmodule", out BepInEx.PluginInfo pap) && pap.Metadata.Version >= new System.Version(2, 0, 0);
        private static bool _shotRegistered;

        public static void Setup()
        {
            if (Installed)
                PeacekeeperPaPBridge.Setup();
        }

        public static bool IsInfused(Item item) => Installed && item != null && PeacekeeperPaPBridge.IsInfused(item);

        /// <summary>Upgraded in PaP's Origins machine.</summary>
        public static bool IsOrigins(Item item) => Installed && item != null && PeacekeeperPaPBridge.IsOrigins(item);

        public static int InfusedFeeRub => Installed ? PeacekeeperPaPBridge.InfusedFeeRub : 0;

        /// <summary>The profile id behind a hideout weapons-mode copy (the id itself without PaP).</summary>
        public static string OriginalId(string itemId) => Installed ? PeacekeeperPaPBridge.OriginalId(itemId) : itemId;

        /// <summary>PaP's camo on (or off) a model, by the gun's current state. Nothing without PaP.</summary>
        public static void ApplyCamo(GameObject model, Item item)
        {
            if (Installed && model != null && item != null)
                PeacekeeperPaPBridge.ApplyCamo(model, item);
        }

        /// <summary>The original's Pack-a-Punched shot (in the weapon bundle) becomes the upgraded Peacekeeper's sound.</summary>
        /// <summary>The gun plays its own Pack-a-Punched fire (the view swaps it in): Pack-a-Punch adds nothing on top.</summary>
        public static void KeepOwnShot()
        {
            if (!Installed || _shotRegistered)
                return;
            PeacekeeperPaPBridge.KeepOwnShot();
            _shotRegistered = true;
        }
    }

    internal static class PeacekeeperIds
    {
        public const string Weapon = "6a7f3c5e9a11550000000001";
        public const string Clip = "6a7f3c5e9a11550000000002";
        public const string Charge = ""; // fires EFT's own 5.56x45: no charge item
        public const string Name = "Peacekeeper MK2";
        public const string UpgradedName = "Writ of Shamash";

        public static bool Is(Item item) => item != null && item.TemplateId.ToString() == Weapon;

        /// <summary>Either of the Peacekeeper's own magazines (the plain one and the original's extended mag).</summary>
        public static bool IsClip(Item item) => item != null && MagazineOf(item.TemplateId.ToString()) != null;

        public static bool IsCharge(Item item) => false;

        // The original's attachments as EFT mods (server PeacekeeperParts.cs): template id by attachment name, the name
        // the gun model's part objects carry (weapon_peacekeeper_part_att_<name>@...)
        public const string Prefix = "6a7f3c5e9a115500000000";
        public static readonly System.Collections.Generic.Dictionary<string, string> Parts = new System.Collections.Generic.Dictionary<string, string>
        {
            [Prefix + "03"] = "barrel", [Prefix + "04"] = "silencer", [Prefix + "05"] = "handguard", [Prefix + "06"] = "dbal",
            [Prefix + "07"] = "foregrip", [Prefix + "08"] = "stock", [Prefix + "09"] = "grip", [Prefix + "0a"] = "upper",
            [Prefix + "0b"] = "bolt", [Prefix + "0c"] = "ext_mag",
        };

        /// <summary>The attachment a template is ("barrel", "ext_mag"...), or null.</summary>
        public static string PartOf(string template) => template != null && Parts.TryGetValue(template, out string name) ? name : null;

        /// <summary>A magazine template's kind: "clip" (the plain one), "ext_mag", or null (not the Peacekeeper's own).</summary>
        public static string MagazineOf(string template)
        {
            if (template == Clip)
                return "clip";
            string part = PartOf(template);
            return part != null && part.EndsWith("mag") ? part : null;
        }

        /// <summary>Rounds a magazine holds: 32 or 48 (extended), doubled Pack-a-Punched in a zombies match.</summary>
        public static int Capacity(Item magazine, bool upgraded)
        {
            string kind = magazine != null ? MagazineOf(magazine.TemplateId.ToString()) : null;
            int plain = kind != null && kind.StartsWith("ext") ? 48 : 32;
            return upgraded ? plain * 2 : plain;
        }
    }
}
