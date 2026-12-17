using System;
using System.Collections.Generic;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.WeaponModding;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// Gunsmith's magazine pin at the bottom of the Peacekeeper's magazine (user, 2026-12-14: "should be on the bottom too
    /// not top"). Gunsmith pins each slot at its transform, and mod_magazine has to stay in the well, where every magazine's
    /// top goes. So only while a modding screen builds its pins, the magazine slot of a Peacekeeper answers with the
    /// marker the importer puts near the magazine's bottom (peacekeeper_magazine_pin). Anything else asking for the slot's
    /// transform still gets mod_magazine. The pin then doesn't light the magazine up on hover.
    /// </summary>
    internal static class PeacekeeperGunsmithPins
    {
        // The laser module's slot moves off its middle too (PeacekeeperLaser.FitSlot)
        private static readonly Dictionary<string, string> Markers = new Dictionary<string, string>
        {
            ["mod_magazine"] = "peacekeeper_magazine_pin", ["mod_tactical"] = PeacekeeperLaser.PinName,
        };
        [ThreadStatic] private static int _building;

        public static void Enable(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(PeacekeeperGunsmithPins), nameof(BuildPrefix));
            var finalizer = new HarmonyMethod(typeof(PeacekeeperGunsmithPins), nameof(BuildFinalizer));
            foreach (Type screen in new[] { typeof(EditBuildScreen), typeof(WeaponModdingScreen) })
                harmony.Patch(AccessTools.Method(screen.BaseType, "CreateModSlotViews"), prefix: prefix, finalizer: finalizer);
            harmony.Patch(AccessTools.Method(typeof(ContainerCollectionView), nameof(ContainerCollectionView.GetBoneForSlot)),
                postfix: new HarmonyMethod(typeof(PeacekeeperGunsmithPins), nameof(BonePostfix)));
        }

        private static void BuildPrefix() => _building++;

        private static Exception BuildFinalizer(Exception __exception)
        {
            _building = Math.Max(0, _building - 1);
            return __exception;
        }

        private static void BonePostfix(IContainer container, ref Transform __result)
        {
            if (_building == 0 || __result == null || !(container is Slot slot) || !PeacekeeperIds.Is(slot.ParentItem))
                return;
            // Any other slot: where the M4A1's animations moved its bone away from its part (PeacekeeperM4Rig), else its own bone
            if (!Markers.TryGetValue(slot.ID, out string name))
                name = PeacekeeperM4Rig.PinPrefix + slot.ID;
            // The marker hangs under the weapon bone, mod_magazine's parent (looked for a few levels up, in case)
            Transform up = __result.parent;
            for (int level = 0; up != null && level < 4; level++, up = up.parent)
            {
                Transform marker = up.Find(name);
                if (marker != null)
                {
                    __result = marker;
                    return;
                }
            }
        }
    }
}
