using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The laser module works (user, 2026-12-14: "cant turn on the laser / flashlight - the game has all this already make
    /// it work"). Its item is a copy of the game's Steiner DBAL-PL, so the game's own keys, modes, saving and switch sound
    /// already apply; only its model had none of the lights those switch. The DBAL-PL's are lent to it: each of its modes
    /// (flashlight, laser, both, and the same in infrared) is copied into our model, the flashlights at the big module's
    /// lenses and the lasers at the small one's.
    /// On the gun, the attachment's geometry is the gun model's own, so the item's copy of it hides there; its slot sits
    /// where the gun's is and turns with it, so the lights come out of the lenses and point down the barrel.
    /// </summary>
    internal static class PeacekeeperLaser
    {
        private const string DbalTemplate = "5d2369418abbc306c62e0c80"; // tactical_all_steiner_9021_dbal_pl
        private const string ModelName = "mod_peacekeeper_dbal";
        private const string HolderName = "peacekeeper_dbal_lights"; // must not contain "mode_": the game looks for that
        public const string PinName = "peacekeeper_tactical_pin";

        // The lenses in our model's space (+X forward, +Y left, +Z up), metres: measured on its mesh
        private static readonly Vector3 Flashlight = new Vector3(0.166f, 0.0382f, 0.0565f), InfraredFlashlight = new Vector3(0.166f, 0.0382f, 0.0363f);
        private static readonly Vector3 Laser = new Vector3(0.152f, -0.0336f, 0.0513f), InfraredLaser = new Vector3(0.152f, -0.0336f, 0.0375f);

        // The turn the game gives every mod it puts in a slot
        private static readonly Quaternion ModTurn = Quaternion.Euler(90f, 0f, 0f);

        private static GameObject _dbal;
        // Modules built before the DBAL-PL was in: given their lights when it is
        private static readonly List<TacticalComboVisualController> Waiting = new List<TacticalComboVisualController>();

        public static void Enable(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(TacticalComboVisualController), nameof(TacticalComboVisualController.Init)),
                prefix: new HarmonyMethod(typeof(PeacekeeperLaser).GetMethod(nameof(InitPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
            harmony.Patch(AccessTools.Method(typeof(LaserBeam), nameof(LaserBeam.LateUpdate)),
                prefix: new HarmonyMethod(typeof(PeacekeeperLaserBody), nameof(PeacekeeperLaserBody.BeforeBeam)));
            PeacekeeperVanilla.Borrow(DbalTemplate, "the DBAL-PL's lights", "the laser module stays dark", prefab =>
            {
                _dbal = prefab;
                foreach (TacticalComboVisualController module in Waiting)
                {
                    if (module == null)
                        continue;
                    module.Init();
                    module.UpdateBeams(module.GetComponentInParent<EFT.Player>()?.IsYourPlayer ?? false);
                }
                Waiting.Clear();
            });
        }

        // The game finds a device's modes as it sets its model up: ours get theirs just before
        private static bool InitPrefix(TacticalComboVisualController __instance)
        {
            if (!__instance.name.StartsWith(ModelName))
                return true;
            if (_dbal == null)
            {
                if (!Waiting.Contains(__instance))
                    Waiting.Add(__instance);
                return false; // nothing to find yet (the game would log an error)
            }
            try
            {
                if (__instance.transform.Find(HolderName) == null)
                    Lend(__instance.transform);
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper laser module got no lights: {e.Message}");
            }
            return true;
        }

        private static void Lend(Transform model)
        {
            // The DBAL-PL's own space is +Z forward, +Y up
            Transform holder = new GameObject(HolderName).transform;
            holder.gameObject.layer = model.gameObject.layer;
            holder.SetParent(model, false);
            holder.localRotation = Quaternion.LookRotation(Vector3.right, Vector3.forward);
            foreach (Transform mode in _dbal.transform)
            {
                if (!mode.name.StartsWith("mode_"))
                    continue;
                Transform copy = Object.Instantiate(mode.gameObject, holder, false).transform;
                copy.name = mode.name;
                for (int i = copy.childCount - 1; i >= 0; i--)
                {
                    Transform part = copy.GetChild(i);
                    Vector3? at = part.name.StartsWith("light_") ? Flashlight
                        : part.name.StartsWith("IL_") ? InfraredFlashlight
                        : part.name.StartsWith("vis_switch") || part.name.StartsWith("ir_switch") ? (Vector3?)null
                        : part.name.StartsWith("vis_") ? Laser
                        : part.name.StartsWith("IR_") ? InfraredLaser : (Vector3?)null;
                    if (at == null)
                    {
                        // Its switches and battery lamp: our module has its own body
                        Object.DestroyImmediate(part.gameObject);
                        continue;
                    }
                    part.position = model.TransformPoint(at.Value);
                    // The lamp sits back in the DBAL-PL's body: at the lens here
                    Transform lamp = part.Find("Spotlight");
                    if (lamp != null)
                        lamp.localPosition = Vector3.zero;
                }
            }
            (model.GetComponent<PeacekeeperLaserBody>() ?? model.gameObject.AddComponent<PeacekeeperLaserBody>()).Lights(holder);
        }

        /// <summary>The gun's tactical slot laid over its own laser module, so an item in it lines up with that (once per model).</summary>
        public static void FitSlot(Transform slot, Transform module)
        {
            if (slot == null || module == null || slot.parent == null || slot.parent.Find(PinName) != null)
                return;
            // Gunsmith's pin stays in the middle of the module (PeacekeeperGunsmithPins)
            Transform pin = new GameObject(PinName).transform;
            pin.gameObject.layer = slot.gameObject.layer;
            pin.SetParent(slot.parent, false);
            pin.localPosition = slot.localPosition;
            slot.SetPositionAndRotation(module.position, module.rotation * Quaternion.Inverse(ModTurn));
            slot.localScale = Vector3.one;
        }
    }

    /// <summary>
    /// The laser module item's own body: drawn on its own, hidden on the gun (whose model has it). And where its lights
    /// point: along the barrel, but in your own hands at what's under the middle of the screen, where the shots go
    /// (PeacekeeperAim; user, 2026-12-14: "make sure the laser acts like normal guns ones where it points centre screen").
    /// With the gun turned away (a reload, an inspect, a sprint) they swing back to the barrel.
    /// </summary>
    internal sealed class PeacekeeperLaserBody : MonoBehaviour
    {
        // Degrees between the barrel and the middle of the screen: up to the first the lights point at the middle, past the
        // second along the barrel
        private const float Follow = 14f, LetGo = 28f;
        private const float Range = 300f, ArmsReach = 1.2f;

        private static readonly Dictionary<LaserBeam, PeacekeeperLaserBody> Beams = new Dictionary<LaserBeam, PeacekeeperLaserBody>();
        private static Vector3 _target;

        private Transform _holder;
        private readonly List<(Transform lamp, Quaternion rest)> _lamps = new List<(Transform, Quaternion)>();
        private EFT.Player _player;

        public void Lights(Transform holder)
        {
            _holder = holder;
            _lamps.Clear();
            foreach (Transform mode in holder)
                foreach (Transform lamp in mode)
                    _lamps.Add((lamp, lamp.localRotation));
            foreach (LaserBeam beam in holder.GetComponentsInChildren<LaserBeam>(true))
                Beams[beam] = this;
        }

        /// <summary>A laser about to draw itself (LaserBeam.LateUpdate): ours is pointed first.</summary>
        public static void BeforeBeam(LaserBeam __instance)
        {
            if (Beams.Count > 0 && Beams.TryGetValue(__instance, out PeacekeeperLaserBody body) && body != null)
                body.Aim();
        }

        private void OnEnable() => Show();

        private void OnTransformParentChanged() => Show();

        private void OnDestroy()
        {
            if (_holder != null)
                foreach (LaserBeam beam in _holder.GetComponentsInChildren<LaserBeam>(true))
                    Beams.Remove(beam);
        }

        // The flashlights (a laser points itself just before it draws)
        private void LateUpdate() => Aim();

        private void Show()
        {
            bool fitted = transform.parent != null && transform.parent.name == "mod_tactical";
            _player = fitted ? GetComponentInParent<EFT.Player>() : null;
            for (int i = 0; i < transform.childCount; i++)
            {
                // Its body is the direct children's renderers; the lights are deeper
                Renderer body = transform.GetChild(i).GetComponent<Renderer>();
                if (body != null)
                    body.forceRenderingOff = fitted;
            }
        }

        private void Aim()
        {
            if (_holder == null || !AnyLit())
                return;
            bool middle = InYourHands() && Target();
            foreach (var (lamp, rest) in _lamps)
            {
                if (lamp == null || !lamp.gameObject.activeInHierarchy)
                    continue;
                lamp.localRotation = rest;
                if (!middle)
                    continue;
                Quaternion turn = Quaternion.FromToRotation(_holder.forward, _target - lamp.position);
                float share = 1f - Mathf.InverseLerp(Follow, LetGo, Quaternion.Angle(Quaternion.identity, turn));
                if (share > 0f)
                    lamp.rotation = Quaternion.Slerp(Quaternion.identity, turn, share) * lamp.rotation;
            }
        }

        // On the gun in your hands, not on your back or another player's. The hands' gun isn't always under the player in the
        // scene, so the gun itself is compared
        private bool InYourHands()
        {
            EFT.Player me = LocalPlayer.Get();
            return me != null && (_player == null || _player == me) && me.HandsController is EFT.Player.FirearmController hands
                && PeacekeeperIds.Is(hands.Item) && hands._weaponPrefab != null && transform.parent != null
                && GetComponentInParent<PeacekeeperView>() is PeacekeeperView view && view != null && view.Prefab == hands._weaponPrefab;
        }

        private bool AnyLit()
        {
            foreach (var (lamp, _) in _lamps)
                if (lamp != null && lamp.gameObject.activeInHierarchy)
                    return true;
            return false;
        }

        // What's under the middle of the screen. One ray each time, only with a light on
        private static bool Target()
        {
            Camera eye = Camera.main;
            if (eye == null)
                return false;
            Vector3 from = eye.transform.position + eye.transform.forward * ArmsReach;
            _target = Physics.Raycast(from, eye.transform.forward, out RaycastHit hit, Range, _mask != 0 ? _mask : _mask = Mask(), QueryTriggerInteraction.Ignore)
                ? hit.point : from + eye.transform.forward * Range;
            return true;
        }

        private static int _mask;

        // What the game's own lasers stop on
        private static int Mask()
        {
            foreach (LaserBeam beam in Beams.Keys)
                if (beam != null && beam.Mask != 0)
                    return beam.Mask | LayerMask.GetMask("HitCollider");
            return Physics.DefaultRaycastLayers;
        }
    }
}
