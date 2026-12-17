using System.Collections.Generic;
using System.Reflection;
using EFT.Animations;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// EFT's procedural weapon animation layers sway, look and recoil rotation onto Weapon_root_anim's current local
    /// rotation every frame, trusting the weapon's animation to have put it back to rest first. On the Peacekeeper
    /// that reset didn't happen, so the rotations piled up and the gun slowly cartwheeled around the player. Our
    /// clips never rotate Weapon_root_anim (the gun moves through the weapon bone below it), so resetting it to rest
    /// here is exactly what the animation should do. Only Peacekeeper rigs are touched.
    /// The rest pose carries the F12 "View position" sliders, and the gun is sized by <see cref="PeacekeeperFit"/>.
    /// </summary>
    internal static class PeacekeeperRootReset
    {
        public static void Enable(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(PeacekeeperRootReset).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic));
            foreach (string method in new[] { "ApplyComplexRotation", "ApplySimpleRotation" })
                harmony.Patch(AccessTools.Method(typeof(ProceduralWeaponAnimation), method), prefix);
        }

        private static void Prefix(ProceduralWeaponAnimation __instance)
        {
            Transform rootAnim = __instance.HandsContainer?.WeaponRootAnim;
            if (rootAnim == null || !rootAnim.root.name.StartsWith("weapon_peacekeeper"))
                return;
            // On the M4A1's animations the root is animated (no reset), and the gun is fitted to them instead of sized
            if (!Rigs.TryGetValue(rootAnim, out PeacekeeperM4Rig m4))
            {
                if (Rigs.Count > 64)
                    Rigs.Clear();
                Rigs[rootAnim] = m4 = PeacekeeperM4Rig.Of(rootAnim);
            }
            if (m4 != null)
            {
                m4.ApplyView(rootAnim);
                return;
            }

            rootAnim.localRotation = PeacekeeperFit.ViewRotation;
            // The view offset goes on top of wherever the game put the root this frame: a root still showing what was
            // written last frame wasn't moved since, so its own place is the remembered one (nothing builds up)
            Vector3 pos = rootAnim.localPosition;
            if (Placed.TryGetValue(rootAnim, out var last) && pos == last.wrote)
                pos = last.own;
            rootAnim.localPosition = pos + PeacekeeperFit.ViewOffset;
            if (Placed.Count > 64)
                Placed.Clear(); // old rigs from earlier raids: keyed by destroyed transforms
            Placed[rootAnim] = (rootAnim.localPosition, pos);
            PeacekeeperFit.ApplyView(rootAnim);
        }

        private static readonly Dictionary<Transform, PeacekeeperM4Rig> Rigs = new Dictionary<Transform, PeacekeeperM4Rig>();

        private static readonly Dictionary<Transform, (Vector3 wrote, Vector3 own)> Placed = new Dictionary<Transform, (Vector3, Vector3)>();
    }
}
