using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AnimationEventSystem;
using BepInEx.Configuration;
using EFT.Animations;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The Peacekeeper handled with the game's own M4A1 animations (user, 2026-12-14: "switch to m4 anims make it make
    /// sense for the gun though still"): its hands controller (reloads, inspect, magazine check, firemode switch, door and
    /// loot gestures) is lent to every Peacekeeper model built after it's loaded, and PeacekeeperM4Rig fits the gun to it.
    /// Whatever works the charging handle (the chamber check, the first draw, the charge after a reload, every malfunction
    /// fix) plays the SCAR-L's own clip instead, with its own event times: its handle is on the left at the front, as the
    /// Peacekeeper's is, the M4A1's at the back (user, 2026-12-14: "needs to use the one for scar since it has a bolt in the
    /// same side"). Both guns' controllers have the same states.
    /// Sounds: the Peacekeeper's own wherever it has one, the game's for the rest.
    /// Both load once, at the main menu, and stay loaded; a model built before that keeps the original's animations.
    /// F12, Debug: "M4A1 animations (restart)" off brings the original's animations back.
    /// </summary>
    internal static class PeacekeeperM4
    {
        public const string M4Template = "5447a9cd4bdc2dbd208b4567"; // weapon_colt_m4a1_556x45

        public static ConfigEntry<bool> Use;

        // The M4A1's clips that work its charging handle, and the SCAR's for the same
        private static readonly Dictionary<string, string> HandleClips = new Dictionary<string, string>
        {
            ["m4a1_check_chamber"] = "scar_16_check_chamber",
            ["m4a1_misfire"] = "scar_16_misfire",
            ["m4a1_jam_shell_repair_no_fwd_assist"] = "scar_16_jam_shell",
            ["m4a1_jam_feed_repair_no_fwd_assist"] = "scar_16_jam_feed",
            ["m4a1_jam_hard_repair"] = "scar_16_jam_hardslide",
            ["m4a1_jam_soft_repair"] = "scar_16_jam_softslide",
            ["m4a1_reload_charge_0"] = "scar_16_charge_0",
            ["m4a1_reload_charge_2"] = "scar_16_charge_0",
            ["m4a1_out_to_idle_arm_0"] = "scar_16_out_to_idle_arm_0",
            ["m4a1_out_to_idle_arm_1"] = "scar_16_out_to_idle_arm_1",
            ["m4a1_out_to_idle_arm_2"] = "scar_16_out_to_idle_arm_2",
        };

        /// <summary>The hands states those clips play in.</summary>
        private static readonly string[] HandleStates =
        {
            "CHECK CHAMBER", "RECHAMBER", "JAM_REPAIR", "MISFIRE_REPAIR", "FEED_REPAIR", "HARD_SLIDE_REPAIR", "SOFT_SLIDE_REPAIR",
            "RELOAD CHARGE END", "OUT TO IDLE ARM",
        };

        // Sound events of the game's that have another name on the Peacekeeper's list
        private static readonly Dictionary<string, string> SameSound = new Dictionary<string, string>
        {
            ["SndBoltInFast"] = "SndBoltIn", ["SndBoltInCatch"] = "SndBoltIn", ["SndBoltInSlow"] = "SndBoltIn", ["SndMagInCheck"] = "SndMagIn",
        };

        // Always the game's: the magazine into and out of the pouch, and the laser's switch (user, 2026-12-14: "use the games
        // existing clicky sounds not the bo3 gun ones for that")
        private static readonly HashSet<string> GameSound = new HashSet<string> { "SndMagSbrosnik", "SndMagPullOut", "SndModSwitch" };

        public static RuntimeAnimatorController Controller { get; private set; }
        private static int[] _layerDefaults;
        private static readonly List<BaseSoundPlayer.SoundElement> Sounds = new List<BaseSoundPlayer.SoundElement>();
        private static RuntimeAnimatorController _scar;
        // The SCAR's events for the handle states, by the state's full name hash (the two controllers share them)
        private static readonly Dictionary<int, (AnimatorControllerStaticData data, int list)> ScarEvents = new Dictionary<int, (AnimatorControllerStaticData, int)>();
        private static readonly HashSet<int> ScarStates = new HashSet<int>();

        public static bool Ready => Controller != null;

        /// <summary>Whether a hands state (its short name hash) plays a SCAR clip.</summary>
        public static bool IsScar(int state) => ScarStates.Contains(state);

        public static void Bind(ConfigFile config, string section)
        {
            Use = config.Bind(section, "M4A1 animations (restart)", true,
                "On: the gun is handled with the game's own M4A1 animations, and the SCAR-L's for the charging handle. Off: the original's own animations. Takes effect after a restart. The fit sliders have a set for each.");
        }

        public static void Enable(Harmony harmony)
        {
            if (!Use.Value)
                return;
            harmony.Patch(AccessTools.Method(typeof(WeaponPrefab), nameof(WeaponPrefab.CreateObjectInstance)),
                prefix: new HarmonyMethod(Method(nameof(CreatePrefix))), postfix: new HarmonyMethod(Method(nameof(CreatePostfix))));
            harmony.Patch(AccessTools.Method(typeof(AnimationEventsStateBehaviour), nameof(AnimationEventsStateBehaviour.OnStateEnter),
                    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) }),
                prefix: new HarmonyMethod(Method(nameof(StateEnterPrefix))));
            harmony.Patch(AccessTools.Method(typeof(ProceduralWeaponAnimation), nameof(ProceduralWeaponAnimation.CheckShouldMoveWeaponCloser)),
                postfix: new HarmonyMethod(Method(nameof(StockPostfix))));
            // The SCAR first: the controller is put together when the M4A1's is in, with or without it
            PeacekeeperVanilla.Borrow(PeacekeeperScarSound.ScarTemplate, "the SCAR's animations", "the M4A1's work the charging handle instead", TakeScar,
                () => PeacekeeperVanilla.Borrow(M4Template, "the M4A1's animations", "the original's animations play instead", TakeM4));
        }

        private static MethodInfo Method(string name) => typeof(PeacekeeperM4).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);

        // The game holds a gun with no stock item fitted 5 cm closer and turns it about another point: the plain
        // Peacekeeper, whose stock is part of it, came out big and swung across the screen (seen in game, 2026-12-14)
        private static void StockPostfix(ProceduralWeaponAnimation __instance, EFT.Player.FirearmController ____firearmController)
        {
            if (__instance._shouldMoveWeaponCloser && Ready && ____firearmController != null && PeacekeeperIds.Is(____firearmController.Item))
                __instance._shouldMoveWeaponCloser = false;
        }

        private static void TakeScar(GameObject prefab)
        {
            RuntimeAnimatorController scar = prefab.GetComponent<WeaponPrefab>()?.AnimatorController;
            if (scar == null)
                throw new System.InvalidOperationException("no hands controller on its model");
            // A controller's events hang on its states, which only an animator playing it has
            var go = new GameObject("peacekeeper_scar_states") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                Animator animator = go.AddComponent<Animator>();
                animator.fireEvents = false;
                animator.runtimeAnimatorController = scar;
                animator.Rebind();
                TakeEvents(animator.GetBehaviours<AnimationEventsStateBehaviour>());
                // Should that animator not have started yet: the controller's own states, loaded with it
                if (ScarEvents.Count < HandleStates.Length)
                    TakeEvents(Resources.FindObjectsOfTypeAll<AnimationEventsStateBehaviour>().Where(s => s != null && s.EventsData != null && s.EventsData.name.StartsWith(scar.name)));
            }
            finally
            {
                Object.Destroy(go);
            }
            // Its clips without its events would work the bolt and chamber at the wrong moments
            if (ScarEvents.Count < HandleStates.Length)
            {
                ScarEvents.Clear();
                throw new System.InvalidOperationException("its animation events weren't found");
            }
            _scar = scar;
            AddSounds(prefab);
        }

        private static void TakeEvents(IEnumerable<AnimationEventsStateBehaviour> states)
        {
            foreach (AnimationEventsStateBehaviour state in states)
                if (state != null && state.EventsData != null && HandleStates.Any(s => state.FullName == "Hands." + s))
                    ScarEvents[state.FullNameHash] = (state.EventsData, state.EventsListId);
        }

        private static void TakeM4(GameObject prefab)
        {
            WeaponPrefab weapon = prefab.GetComponent<WeaponPrefab>();
            if (weapon == null || weapon.AnimatorController == null)
                throw new System.InvalidOperationException("no hands controller on its model");
            _layerDefaults = weapon.LayersDefaultStates?.ToArray();
            AddSounds(prefab);
            Controller = _scar != null ? WithScar(weapon.AnimatorController) : weapon.AnimatorController;
            ConvertIdle();
        }

        private static RuntimeAnimatorController WithScar(RuntimeAnimatorController m4)
        {
            var scarClips = new Dictionary<string, AnimationClip>();
            foreach (AnimationClip clip in _scar.animationClips)
                if (clip != null)
                    scarClips[clip.name] = clip;
            var swaps = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            foreach (AnimationClip clip in m4.animationClips.Distinct())
                if (clip != null && HandleClips.TryGetValue(clip.name, out string name) && scarClips.TryGetValue(name, out AnimationClip scar))
                    swaps.Add(new KeyValuePair<AnimationClip, AnimationClip>(clip, scar));
            if (swaps.Count < HandleClips.Count)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper: only {swaps.Count} of {HandleClips.Count} SCAR clips found; the M4A1's work the charging handle instead");
                ScarEvents.Clear();
                return m4;
            }
            var mixed = new AnimatorOverrideController(m4) { name = "peacekeeper_m4a1_scar" };
            mixed.ApplyOverrides(swaps);
            foreach (string state in HandleStates)
                ScarStates.Add(Animator.StringToHash(state));
            return mixed;
        }

        private static void AddSounds(GameObject prefab)
        {
            WeaponSoundPlayer player = prefab.GetComponentInChildren<WeaponSoundPlayer>(true);
            if (player?.AdditionalSounds == null)
                return;
            foreach (BaseSoundPlayer.SoundElement e in player.AdditionalSounds)
                if (e != null && Sounds.All(s => s.EventName != e.EventName))
                    Sounds.Add(e);
        }

        // A state about to play a SCAR clip on a Peacekeeper takes the SCAR's events with it (once: each model's animator has
        // its own copy of every state). For any other gun or state this is one dictionary lookup
        private static void StateEnterPrefix(AnimationEventsStateBehaviour __instance, Animator animator)
        {
            if (!ScarEvents.TryGetValue(__instance.FullNameHash, out var scar) || __instance.EventsData == scar.data
                || animator.runtimeAnimatorController != Controller)
                return;
            __instance.EventsData = scar.data;
            __instance.EventsListId = scar.list;
        }

        private static bool IsOurs(WeaponPrefab prefab) =>
            prefab != null && prefab._weaponObject != null && prefab._weaponObject.name.StartsWith("weapon_peacekeeper");

        // The model's controller: set on the prefab before the game builds the model, so the game sets it up as its own
        private static void CreatePrefix(WeaponPrefab __instance, out bool __state)
        {
            __state = false;
            if (!Ready || __instance._objectInstance != null || !IsOurs(__instance))
                return;
            Lend(__instance);
            __state = true;
        }

        private static void CreatePostfix(WeaponPrefab __instance, bool __state)
        {
            if (!__state || __instance._objectInstance == null)
                return;
            try
            {
                PeacekeeperM4Rig.Setup(__instance._objectInstance);
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper M4A1 fit skipped: {e.Message}");
            }
        }

        /// <summary>The controller, its layers' start states and the sounds on this gun model's prefab.</summary>
        private static void Lend(WeaponPrefab prefab)
        {
            prefab._originalAnimatorController = Controller;
            if (_layerDefaults != null)
                prefab.LayersDefaultStates = _layerDefaults.ToArray();
            WeaponSoundPlayer player = prefab.GetComponent<WeaponSoundPlayer>();
            if (player == null)
                return;
            List<BaseSoundPlayer.SoundElement> own = player.AdditionalSounds ?? new List<BaseSoundPlayer.SoundElement>();
            BaseSoundPlayer.SoundElement Own(string name) => own.FirstOrDefault(e => e != null && e.EventName == name
                && e.SoundClips != null && e.SoundClips.Any(c => c != null && c.name != "silence"));
            var added = new List<BaseSoundPlayer.SoundElement>();
            foreach (BaseSoundPlayer.SoundElement game in Sounds)
            {
                BaseSoundPlayer.SoundElement from = game;
                if (!GameSound.Contains(game.EventName))
                {
                    if (Own(game.EventName) != null)
                        continue;
                    if (SameSound.TryGetValue(game.EventName, out string same))
                        from = Own(same) ?? game;
                }
                // A copy: the volume slider scales it, never the M4A1's own
                added.Add(new BaseSoundPlayer.SoundElement { EventName = game.EventName, RollOff = from.RollOff, Volume = from.Volume, SoundClips = from.SoundClips });
            }
            // First in the list: the game plays the first of a name
            own.InsertRange(0, added);
            player.AdditionalSounds = own;
        }

        /// <summary>
        /// Models the game built before the M4A1 was in and hasn't shown yet (the pools' patterns, which every later copy
        /// is made from): switched over now.
        /// </summary>
        private static void ConvertIdle()
        {
            foreach (WeaponPrefab prefab in Resources.FindObjectsOfTypeAll<WeaponPrefab>())
            {
                try
                {
                    GameObject model = prefab._objectInstance;
                    if (model == null || !prefab.gameObject.scene.IsValid() || !IsOurs(prefab)
                        || model.GetComponent<PeacekeeperM4Rig>() != null || model.GetComponentInChildren<PeacekeeperView>(true) != null)
                        continue;
                    Lend(prefab);
                    Animator animator = model.GetComponent<Animator>();
                    if (animator != null)
                        animator.runtimeAnimatorController = Controller;
                    PeacekeeperM4Rig.Setup(model);
                }
                catch (System.Exception e)
                {
                    PeacekeeperPlugin.Log.LogWarning($"Peacekeeper M4A1 switch-over skipped on a model: {e.Message}");
                }
            }
        }
    }
}
