using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The original's first raise (its start-up, with its sound, the bolt racked) only when the gun is newly in your
    /// hands in a Kennerz Zombies match, out of the mystery box or Pack-a-Punch (the core calls <see cref="Next"/> just
    /// before drawing it); every other draw, and every draw in normal play, is the plain pullout (user, 2026-12-14). The controller picks
    /// the draw by its own bool (OUT TO IDLE ARM = first raise, OUT TO IDLE = pullout); it's set here as EFT starts the
    /// draw (SetActiveParam).
    /// </summary>
    public static class PeacekeeperBootUp
    {
        public const string Param = "PeacekeeperBootUp";
        private static readonly int ParamHash = Animator.StringToHash(Param);
        private static float _until = -1f;

        /// <summary>The next Peacekeeper draw (within 10 s) is the first raise.</summary>
        public static void Next() => _until = Time.time + 10f;

        internal static void Enable(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(ObjectInHandsAnimator), nameof(ObjectInHandsAnimator.SetActiveParam));
            if (m != null)
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(PeacekeeperBootUp), nameof(ActivePrefix)));
        }

        private static void ActivePrefix(ObjectInHandsAnimator __instance, bool active)
        {
            if (!active)
                return;
            try
            {
                var a = __instance?.Animator;
                if (a == null || !a.HasParameter(ParamHash))
                    return;
                // Only when asked for: out of the mystery box or Pack-a-Punch in a zombies match (the zombies core calls
                // Next). Normal play draws with the plain pullout (user, 2026-12-14: "gun is cocked everytime it is pulled
                // out - not needed i want it to be more for spt gameplay than zombies here"; it was every draw since
                // 2026-11-16)
                bool boot = Time.time < _until;
                a.SetBool(ParamHash, boot);
                if (boot)
                    _until = -1f;
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper first raise choice failed: {e.Message}");
            }
        }
    }
}
