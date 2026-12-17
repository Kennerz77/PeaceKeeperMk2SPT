using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The muzzle flash, its light, sparks, fumes and smoke (user, 2026-12-14: "not seeing bullet tracers or muzzle flash").
    /// The game keeps them as objects on the flash hider or suppressor fitted to a gun, and the Peacekeeper's are part of
    /// its model, so it had none; the flash's material, on the gun itself, was missing too ("JetMaterial == null" in the
    /// game's log). So copies of the M4A1's A2 flash hider's effects sit at the Peacekeeper's muzzle, those of a SureFire
    /// suppressor with its suppressor on, and the SCAR's flash material is lent.
    /// Tracers stay the game's: they're the ammunition's (M856 has them, M855 doesn't).
    /// </summary>
    internal sealed class PeacekeeperMuzzle
    {
        private const string OpenTemplate = "544a38634bdc2d58388b4568"; // muzzle_ar15_colt_usgi_a2_556x45
        private const string SilencedTemplate = "55d614004bdc2d86028b4568"; // silencer_socom_surefire_socom556_monster_556x45
        private const string HolderName = "peacekeeper_muzzle_effects";
        // The effect objects' names on the game's muzzle parts; the first is on the barrel's line, at the very front
        private const string EffectPrefix = "muzzleflash_", FrontEffect = "muzzleflash_000";

        private static GameObject _open, _silenced;
        private static Material _flame;
        private static int _atlasX, _atlasY;

        public static void Enable(Harmony harmony)
        {
            const string none = "no muzzle flash";
            PeacekeeperVanilla.Borrow(OpenTemplate, "the M4A1's muzzle flash", none, prefab => _open = prefab);
            PeacekeeperVanilla.Borrow(SilencedTemplate, "a suppressor's smoke", "none with the suppressor on", prefab => _silenced = prefab);
            PeacekeeperVanilla.Borrow(PeacekeeperScarSound.ScarTemplate, "the SCAR's muzzle flash material", none, prefab =>
            {
                MuzzleManager scar = prefab.GetComponentInChildren<MuzzleManager>(true);
                if (scar == null || scar.JetMaterial == null)
                    throw new InvalidOperationException("none on its model");
                _atlasX = scar.AtlasXCount;
                _atlasY = scar.AtlasYCount;
                _flame = scar.JetMaterial;
            });
            // Before the game takes the gun's flash material for the gun being drawn
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FirearmsEffects), nameof(FirearmsEffects.Init)),
                prefix: new HarmonyMethod(typeof(PeacekeeperMuzzle), nameof(InitPrefix)));
        }

        private static void InitPrefix(Transform hierarchy)
        {
            if (hierarchy == null || _flame == null)
                return;
            PeacekeeperView view = hierarchy.GetComponentInChildren<PeacekeeperView>(true);
            if (view != null)
                Lend(hierarchy.GetComponentInParent<MuzzleManager>() ?? hierarchy.GetComponentInChildren<MuzzleManager>(true));
        }

        /// <summary>Gives the gun the flash's material if it has none.</summary>
        private static bool Lend(MuzzleManager manager)
        {
            if (manager == null || manager.JetMaterial != null || _flame == null)
                return false;
            manager.AtlasXCount = _atlasX;
            manager.AtlasYCount = _atlasY;
            manager.JetMaterial = new Material(_flame);
            return true;
        }

        private readonly MuzzleManager _manager;
        private readonly Transform _fireport;
        private GameObject _holder;
        private bool _shownSilenced;
        private Vector3 _at;

        public PeacekeeperMuzzle(GameObject model, Component prefab)
        {
            _manager = prefab != null ? prefab.GetComponentInChildren<MuzzleManager>(true) : null;
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "fireport")
                    _fireport = t;
                // A copy of a model that had them
                else if (t.name == HolderName)
                    Remove(t.gameObject);
            }
        }

        /// <summary>The effects for the muzzle as it is now; cheap while nothing changed.</summary>
        public void Fit(bool silenced)
        {
            if (_manager == null || _fireport == null || _flame == null)
                return;
            GameObject from = silenced ? _silenced : _open;
            if (from == null)
                return;
            bool changed = Lend(_manager);
            if (_holder == null || _shownSilenced != silenced)
            {
                if (_holder != null)
                    Remove(_holder);
                _holder = Copy(from, _fireport);
                _shownSilenced = silenced;
                changed = true;
            }
            // The flash is one mesh on the gun, made for where the muzzle was: the long barrel moves it
            if ((_fireport.localPosition - _at).sqrMagnitude > 1e-8f)
            {
                _at = _fireport.localPosition;
                changed = true;
            }
            // Not in anyone's hands yet: the game gathers them itself as the gun is drawn
            if (changed && _manager.Hierarchy != null)
                _manager.UpdateJetsAndFumes();
        }

        // Out of the gun at once: the game gathers every effect object it finds on it, switched off or not
        private static void Remove(GameObject holder)
        {
            holder.SetActive(false);
            holder.transform.SetParent(null, false);
            UnityEngine.Object.Destroy(holder);
        }

        // All of them at one depth under the muzzle: the game only takes those deepest in the gun
        private static GameObject Copy(GameObject part, Transform fireport)
        {
            var effects = new List<Transform>();
            Transform front = null;
            foreach (Transform t in part.transform)
            {
                if (!t.name.StartsWith(EffectPrefix))
                    continue;
                effects.Add(t);
                if (t.name == FrontEffect)
                    front = t;
            }
            var holder = new GameObject(HolderName);
            holder.transform.SetParent(fireport, false);
            if (front == null)
                return holder;
            // Both fire along their own -Y: the front one sits on the muzzle, the rest round it as on the part
            Quaternion back = Quaternion.Inverse(front.localRotation);
            foreach (Transform t in effects)
            {
                GameObject copy = UnityEngine.Object.Instantiate(t.gameObject, holder.transform, false);
                copy.name = t.name;
                copy.transform.localPosition = back * (t.localPosition - front.localPosition);
                copy.transform.localRotation = back * t.localRotation;
                copy.transform.localScale = Vector3.one;
            }
            return holder;
        }
    }
}
