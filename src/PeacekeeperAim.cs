using System.Linq;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The Peacekeeper's rounds go to the middle of the screen, from the hip and aimed in (user, 2026-11-16): EFT fires along
    /// the muzzle's own axis, which doesn't point there. Just before each shot the muzzle is turned onto what's under
    /// the screen's middle (the Ray Gun's way).
    /// </summary>
    internal static class PeacekeeperAim
    {
        private const float MaxRange = 1500f;
        // Hits closer than this are the player's own gun, arms or body
        private const float MinRange = 1.2f;
        private static FieldInfo _player;

        /// <summary>Dev switches (F12, Debug): the turn onto the screen's middle, and a log line per shot of how far it turned.</summary>
        public static BepInEx.Configuration.ConfigEntry<bool> ToCentre, LogTurn;

        public static void Bind(BepInEx.Configuration.ConfigFile config, string section)
        {
            ToCentre = config.Bind(section, "Shots go to the middle of the screen", true,
                "On: each shot's muzzle is turned onto what's under the middle of the screen, from the hip and aimed in. Off: EFT's own (along the barrel), to compare.");
            LogTurn = config.Bind(section, "Log the aim turn of each shot", false,
                "Writes how far each shot was turned onto the middle, and how far off the barrel pointed, to BepInEx\\LogOutput.log.");
        }

        public static void Enable(Harmony harmony)
        {
            _player = AccessTools.Field(typeof(Player.FirearmController), "_player");
            harmony.Patch(AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.Shot)),
                new HarmonyMethod(typeof(PeacekeeperAim).GetMethod(nameof(ShotPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void ShotPrefix(Player.FirearmController __instance, Weapon weapon)
        {
            try
            {
                if (!PeacekeeperIds.Is(weapon) || !(_player?.GetValue(__instance) is Player player) || !player.IsYourPlayer)
                    return;
                if (ToCentre != null && !ToCentre.Value)
                    return;
                // Aimed in too (user, 2026-11-16: left to the sights, aimed shots missed the middle): the middle of the
                // screen is where the sights look anyway
                BifacialTransform fireport = __instance.CurrentFireport;
                Camera cam = Camera.main;
                if (fireport?.Original == null || cam == null)
                    return;
                Vector3 from = cam.transform.position;
                AimAt(__instance, player, fireport, AimPoint(from, cam.transform.forward));
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper aim skipped: {e.Message}");
            }
        }

        /// <summary>
        /// Turns the fireport's muzzle so the shot EFT builds from it goes through the target, through EFT's own
        /// AdjustShotVectors (not a plain rotation, so refined a few times).
        /// </summary>
        private static void AimAt(Player.FirearmController controller, Player player, BifacialTransform fireport, Vector3 target)
        {
            Transform muzzle = fireport.Original;
            float total = 0f, first = -1f;
            for (int i = 0; i < 3; i++)
            {
                Vector3 position = fireport.position;
                Vector3 direction = muzzle.TransformDirection(player.LocalShotDirection);
                if (direction.sqrMagnitude < 1e-6f)
                    return;
                controller.AdjustShotVectors(ref position, ref direction);
                Vector3 want = target - position;
                if (want.sqrMagnitude < 1e-6f)
                    return;
                Quaternion turn = Quaternion.FromToRotation(direction, want);
                float angle = Quaternion.Angle(turn, Quaternion.identity);
                if (first < 0f)
                    first = angle;
                if (angle < 0.001f)
                    break;
                total += angle;
                muzzle.rotation = turn * muzzle.rotation;
            }
            if (LogTurn != null && LogTurn.Value)
                PeacekeeperPlugin.Log.LogInfo($"[aim] barrel {first:F2} degrees off the middle, turned {total:F2}, target {(target - fireport.position).magnitude:F1} m");
        }

        /// <summary>The first solid thing along the view beyond arm's reach, or a point far out.</summary>
        private static Vector3 AimPoint(Vector3 from, Vector3 forward)
        {
            float best = MaxRange;
            foreach (RaycastHit hit in Physics.RaycastAll(from, forward, MaxRange, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= MinRange && hit.distance < best)
                    best = hit.distance;
            }
            return from + forward * best;
        }
    }

}
