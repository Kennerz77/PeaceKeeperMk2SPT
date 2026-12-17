using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The original's attachments on a Peacekeeper model (user, 2026-12-13). The gun model carries every attachment's own
    /// geometry, each on objects named weapon_peacekeeper_part_att_&lt;name&gt;@..., and the gun's own parts an attachment
    /// replaces on weapon_peacekeeper_part_base_&lt;part&gt;@... (PeacekeeperImporter). The fitted EFT mods pick what shows:
    /// an attachment's objects on, the part it replaces off. The mods' own models, which EFT hangs in the slots, are kept
    /// tiny there (as the magazine's). Also: the muzzle (fireport) moves out to the long barrel's and the suppressor's
    /// front, and the suppressor moves out to the long barrel's muzzle. Any other 5.56 magazine (the M4A1's) shows its own
    /// model in the magazine slot instead of the original's clip (FitMagazine).
    /// Cheap: the fitted set is compared as a short string a few times a second, and objects change only when it does.
    /// </summary>
    internal class PeacekeeperParts
    {
        private const string PartTag = "_part_";
        // The gun's own parts each attachment hides
        private static readonly Dictionary<string, string> Replaces = new Dictionary<string, string>
        {
            ["base_barrel"] = "barrel", ["base_handguard"] = "handguard", ["base_stock"] = "stock", ["base_grip"] = "grip",
            ["base_bolt"] = "bolt", ["base_handstop"] = "foregrip",
            // Any sight on the rail folds the original's iron sights down (att_scope is the folded pair, base_sights the raised)
            ["base_sights"] = ScopeKey,
        };

        /// <summary>The fitted set's name for anything in mod_scope (the game's own sights and mounts).</summary>
        public const string ScopeKey = "scope";

        /// <summary>The magazine kind of a magazine that isn't the Peacekeeper's own (an M4A1's).</summary>
        public const string OtherMagazine = "other";

        // The magazine slot's size with the Peacekeeper's own magazine in it: hidden, as the gun model shows that one
        private const float HiddenSlot = 0.001f;

        private readonly List<(GameObject go, string part)> _parts = new List<(GameObject, string)>();
        // Where moved objects sit as built. Kept per transform for the model's whole life: EFT pools models, so one handed
        // back with its suppressor already moved out must not take that as its rest.
        private static readonly ConditionalWeakTable<Transform, StrongBox<Vector3>> Rests = new ConditionalWeakTable<Transform, StrongBox<Vector3>>();
        private readonly Transform _flash, _flashLong, _flashSilenced;
        private readonly List<(Transform port, Vector3 rest)> _muzzle = new List<(Transform, Vector3)>();
        private readonly Transform _magazineSlot;
        private string _shown;

        /// <summary>The magazine kind last seen in the gun: shown while a reload has none in it.</summary>
        public string LastMagazine { get; private set; } = "clip";

        private PeacekeeperParts(GameObject model)
        {
            Transform tactical = null, module = null;
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            {
                int at = t.name.IndexOf(PartTag, System.StringComparison.Ordinal);
                if (at >= 0 && t.name.StartsWith("weapon_peacekeeper"))
                {
                    int end = t.name.IndexOf('@', at);
                    if (end > at)
                    {
                        _parts.Add((t.gameObject, t.name.Substring(at + PartTag.Length, end - at - PartTag.Length)));
                        Rest(t);
                    }
                }
                else if (t.name == "peacekeeper_flash")
                    _flash = t;
                else if (t.name == "peacekeeper_flash_long")
                    _flashLong = t;
                else if (t.name == "peacekeeper_flash_silenced")
                    _flashSilenced = t;
                else if (t.name == "fireport" || t.name == "smokeport")
                    _muzzle.Add((t, Rest(t)));
                else if (t.name == "mod_magazine")
                    _magazineSlot = t;
                else if (t.name == "mod_tactical" && tactical == null)
                    tactical = t;
                else if (t.name == "tag_dbal_attach")
                    module = t;
            }
            PeacekeeperLaser.FitSlot(tactical, module);
        }

        public static PeacekeeperParts On(GameObject model) => new PeacekeeperParts(model);

        /// <summary>The transform's local position as first seen (as built).</summary>
        private static Vector3 Rest(Transform t) => Rests.GetValue(t, x => new StrongBox<Vector3>(x.localPosition)).Value;

        /// <summary>Shows the parts afresh on the next Apply (a pooled model shown for another gun).</summary>
        public void Invalidate() => _shown = null;

        public bool HasParts => _parts.Count > 0;

        /// <summary>Whether the gun has this attachment ("barrel", "silencer"...) fitted in one of its slots.</summary>
        public static bool Fitted(Weapon gun, string attachment)
        {
            if (gun?.Slots == null)
                return false;
            foreach (Slot slot in gun.Slots)
                if (slot?.ContainedItem != null && PeacekeeperIds.PartOf(slot.ContainedItem.TemplateId.ToString()) == attachment)
                    return true;
            return false;
        }

        /// <summary>
        /// The icon layers that picture this gun as fitted (PeacekeeperIcons.Composite), as Apply shows the model; null when
        /// nothing of the original's is fitted (the plain gun has its own picture).
        /// </summary>
        public static List<string> IconLayers(Weapon gun)
        {
            string fitted = FittedKey(gun, out string magazine);
            if (fitted.Length == 0 && (magazine == null || magazine == "clip"))
                return null;
            var on = new HashSet<string>(fitted.Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries));
            var layers = new List<string> { "core" };
            foreach (var replaced in Replaces)
                if (!on.Contains(replaced.Value))
                    layers.Add(replaced.Key);
            foreach (string name in on)
                layers.Add(name == "silencer" && on.Contains("barrel") ? "att_silencer_long" : "att_" + name);
            // An M4A1 magazine has no layer: the gun is pictured without one
            if (magazine != null && magazine != OtherMagazine)
            {
                layers.Add("clip_inside");
                layers.Add(magazine == "clip" ? "clip" : "att_" + magazine);
            }
            return layers;
        }

        /// <summary>The fitted attachments (not the magazine), sorted, as one string; and the magazine kind in the gun or null.</summary>
        private static string FittedKey(Weapon gun, out string magazine)
        {
            magazine = null;
            if (gun?.Slots == null)
                return "";
            var names = new List<string>();
            foreach (Slot slot in gun.Slots)
            {
                Item item = slot?.ContainedItem;
                if (item == null)
                    continue;
                string template = item.TemplateId.ToString();
                string mag = PeacekeeperIds.MagazineOf(template);
                if (mag != null)
                    magazine = mag;
                else if (item is Magazine)
                    magazine = OtherMagazine;
                else if (PeacekeeperIds.PartOf(template) is string part)
                    names.Add(part);
                else if (slot.ID == "mod_scope" && !names.Contains(ScopeKey))
                    names.Add(ScopeKey);
            }
            names.Sort(System.StringComparer.Ordinal);
            return string.Join(",", names);
        }

        /// <summary>
        /// Shows this gun's parts. <paramref name="magazineShown"/>: whether a magazine shows at all (PeacekeeperClipShown:
        /// none fitted and not mid-reload hides it); <paramref name="plainClip"/> are the plain magazine's own meshes.
        /// </summary>
        public void Apply(Weapon gun, bool magazineShown, List<GameObject> plainClip)
        {
            string fitted = FittedKey(gun, out string magazine);
            if (magazine != null)
                LastMagazine = magazine;
            string key = fitted + "|" + LastMagazine + "|" + magazineShown;
            if (key == _shown)
                return;
            _shown = key;
            var on = new HashSet<string>(fitted.Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries));
            GameObject gripChanged = null;
            foreach (var (go, part) in _parts)
            {
                if (go == null)
                    continue;
                bool show;
                if (part.StartsWith("att_"))
                {
                    string name = part.Substring(4);
                    show = name.EndsWith("mag") ? magazineShown && LastMagazine == name : on.Contains(name);
                }
                else
                {
                    show = !(Replaces.TryGetValue(part, out string by) && on.Contains(by));
                }
                if (go.activeSelf != show)
                {
                    go.SetActive(show);
                    if (part == "att_foregrip")
                        gripChanged = go;
                }
                // The suppressor clamps on at whichever muzzle the barrel has
                if (part == "att_silencer")
                    go.transform.localPosition = Rest(go.transform) + (on.Contains("barrel") ? LocalDelta(go.transform.parent, _flash, _flashLong) : Vector3.zero);
            }
            // The plain magazine's own meshes, only when it's the plain one (the insides behind its holes stay with the
            // original's other magazines; an M4A1 magazine hides them all)
            if (plainClip != null)
            {
                bool plain = magazineShown && LastMagazine == "clip";
                bool own = magazineShown && LastMagazine != OtherMagazine;
                foreach (GameObject g in plainClip)
                {
                    bool show = plain || (own && !IsPlainClipMesh(g));
                    if (g != null && g.activeSelf != show)
                        g.SetActive(show);
                }
            }
            if (gripChanged != null)
                RefreshGrip(gripChanged);
            // The muzzle: past the long barrel's brake, past the suppressor's front
            foreach (var (port, rest) in _muzzle)
            {
                if (port == null)
                    continue;
                Vector3 local = rest;
                if (on.Contains("barrel"))
                    local += LocalDelta(port.parent, _flash, _flashLong);
                if (on.Contains("silencer"))
                    local += LocalDelta(port.parent, _flash, _flashSilenced);
                port.localPosition = local;
            }
        }

        /// <summary>
        /// The foregrip carries the left hand's GripPose (PeacekeeperImporter.AddForegripPose). EFT looks for grip poses
        /// when the hands take the gun and when a mod goes on or off, which can be before this switches the foregrip's
        /// objects; so it's asked again here, for the player holding this gun, whenever the foregrip shows or hides.
        /// </summary>
        private static void RefreshGrip(GameObject foregrip)
        {
            Player player = foregrip.GetComponentInParent<Player>();
            if (player == null || !(player.HandsController is Player.FirearmController hands) || !PeacekeeperIds.Is(hands.Item))
                return;
            try
            {
                player.UpdateFirstPersonGrip(GripPose.EGripType.Common, hands.HandsHierarchy);
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper foregrip hand pose not refreshed: {e.Message}");
            }
        }

        /// <summary>The plain magazine's body (weapon_peacekeeper_tag_clip_...), not the dark insides generated behind its holes.</summary>
        private static bool IsPlainClipMesh(GameObject g) => g != null && g.name.StartsWith("weapon_peacekeeper_tag_clip");

        /// <summary>The offset from one marker to another, in <paramref name="space"/>'s local frame.</summary>
        private static Vector3 LocalDelta(Transform space, Transform from, Transform to)
        {
            if (space == null || from == null || to == null)
                return Vector3.zero;
            return space.InverseTransformVector(to.position - from.position);
        }

        /// <summary>
        /// The magazine slot at full size while it holds a magazine that isn't the Peacekeeper's own (an M4A1's), so its own
        /// model shows; tiny otherwise, as the gun model shows the original's. The slot rides the clip, placed so a
        /// standard AR magazine sits in the clip's well (PeacekeeperClassic.MagazineFit). Checked a few times a second.
        /// </summary>
        public void FitMagazine()
        {
            if (_magazineSlot == null)
                return;
            bool other = false;
            for (int i = 0; i < _magazineSlot.childCount && !other; i++)
            {
                Transform child = _magazineSlot.GetChild(i);
                other = child.gameObject.activeSelf && child.name.IndexOf("peacekeeper", System.StringComparison.OrdinalIgnoreCase) < 0;
            }
            float size = other ? 1f : HiddenSlot;
            if (!Mathf.Approximately(_magazineSlot.localScale.x, size))
                _magazineSlot.localScale = Vector3.one * size;
        }
    }
}
