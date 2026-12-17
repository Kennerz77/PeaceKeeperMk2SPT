using System.Collections;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The Peacekeeper fires with the game's own SCAR-L (FN Mk 16) shot sounds (user, 2026-12-14: "id be happy to just
    /// copy the shooting sounds for the scar"): its fire, tail and suppressed banks are lent to every plain Peacekeeper's
    /// sound player, so the shots go through EFT's own mix (indoors and outdoors, the automatic loop, the tail, the
    /// suppressor). A Pack-a-Punched gun keeps the original's Pack-a-Punched shot (PeacekeeperShotSound).
    /// The SCAR's bundles are loaded once, in the background, the first time a Peacekeeper model appears, and kept loaded
    /// (their token is never given back, so the banks can't be unloaded under the guns using them). Until they're in, the
    /// original's shot plays as before.
    /// </summary>
    internal class PeacekeeperScarSound : MonoBehaviour
    {
        public const string ScarTemplate = "6184055050224f204c1da540"; // weapon_fn_mk16_556x45

        /// <summary>A gun's shot sounds, as EFT's sound player takes them.</summary>
        internal sealed class Banks
        {
            public SoundBank Body, Tail, Doublet, BodySilenced, TailSilenced, DoubletSilenced;
        }

        /// <summary>The length of the fire's loop (16 shots), which the game's sound player times the tail by.</summary>
        public static readonly AccessTools.FieldRef<WeaponSoundPlayer, float> LoopLength = AccessTools.FieldRefAccess<WeaponSoundPlayer, float>("_firingLoopLength");
        private static readonly AccessTools.FieldRef<BaseSoundPlayer, BaseSoundPlayer.IObserverToPlayerBridge> PlayersBridge =
            AccessTools.FieldRefAccess<BaseSoundPlayer, BaseSoundPlayer.IObserverToPlayerBridge>("playersBridge");

        private static Banks _scar, _own;
        public static bool NonAuto;

        /// <summary>The set picked in F12 ("Shot sound").</summary>
        public static Banks Picked => PeacekeeperSettings.ShotSound.Value == PeacekeeperSettings.ShotSource.Peacekeeper && _own != null ? _own : _scar;

        /// <summary>The SCAR's banks are in.</summary>
        public static bool Ready { get; private set; }

        private static PeacekeeperScarSound _host;
        private static bool _started, _failed;
        // Held for good: the SCAR's bundles stay loaded while it is
        private static object _token;

        public static void Enable(GameObject host)
        {
            _host = host.AddComponent<PeacekeeperScarSound>();
            PeacekeeperSettings.ShotSound.SettingChanged += (_, __) => RefreshAll();
        }

        private static void RefreshAll()
        {
            foreach (PeacekeeperView view in PeacekeeperView.Live)
                if (view != null)
                    view.Refresh();
        }

        /// <summary>
        /// The gun is built as a single-shot sound player (its own shot is silent), and the game only listens for the
        /// trigger's release on automatic ones, once, as the gun is drawn. The SCAR's looped fire then never ended until
        /// the gun was put away (user, 2026-12-14). So ours is always set up as automatic; its real setting comes back after.
        /// </summary>
        public static void Enable(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.Init)),
                prefix: new HarmonyMethod(typeof(PeacekeeperScarSound), nameof(InitPrefix)),
                finalizer: new HarmonyMethod(typeof(PeacekeeperScarSound), nameof(InitFinalizer)));

        private static void InitPrefix(WeaponSoundPlayer __instance, out bool __state)
        {
            __state = __instance.Non_auto && PlayersBridge(__instance)?.Weapon is Item item && PeacekeeperIds.Is(item);
            if (__state)
                __instance.Non_auto = false;
        }

        private static void InitFinalizer(WeaponSoundPlayer __instance, bool __state)
        {
            if (__state)
                __instance.Non_auto = true;
        }

        /// <summary>Starts the load if it hasn't been (called as Peacekeeper models appear).</summary>
        public static void EnsureLoading()
        {
            if (_started || _failed || _host == null || !Singleton<ItemFactory>.Instantiated)
                return;
            _started = true;
            _host.StartCoroutine(Load());
        }

        private static IEnumerator Load()
        {
            Item scar = Singleton<ItemFactory>.Instance.CreateItem(MongoID.Generate(), ScarTemplate, null);
            if (scar == null)
            {
                Fail("the SCAR's template isn't in the game");
                yield break;
            }
            var token = scar.GetAllBundleTokens();
            _token = token;
            Task bundles = EasyAssetsExtensions.WaitForAllBundlesJob(token, () => { }, CancellationToken.None, null);
            while (!bundles.IsCompleted)
                yield return null;
            if (bundles.IsFaulted)
            {
                Fail("its bundles didn't load");
                yield break;
            }
            WeaponSoundPlayer player = null;
            try
            {
                GameObject prefab = Singleton<IEasyAssets>.Instance.GetAsset<GameObject>(scar.Prefab);
                player = prefab != null ? prefab.GetComponentInChildren<WeaponSoundPlayer>(true) : null;
            }
            catch (System.Exception e)
            {
                Fail(e.Message);
                yield break;
            }
            if (player == null || player.Body == null)
            {
                Fail("no sound player on its model");
                yield break;
            }
            _scar = Copy(player, "peacekeeper_scar_");
            NonAuto = player.Non_auto;
            Ready = true;
            // Guns already out take them now
            RefreshAll();

            // The original's own shots, shaped to the SCAR's (tools/match_scar.py), in copies of its banks: the close clips,
            // indoors and out; further off the SCAR's distant ones are as good as any 5.56's
            Banks own = Copy(player, "peacekeeper_own_");
            foreach (var (bank, suffix) in new[] { (own.Body, ""), (own.Tail, "_tail"), (own.BodySilenced, "_silenced"), (own.TailSilenced, "_silenced_tail") })
            {
                for (int indoor = 0; indoor < 2; indoor++)
                {
                    yield return null;
                    if (!Swap(bank, indoor, (indoor == 1 ? "pk_indoor" : "pk_outdoor") + (suffix.StartsWith("_silenced") ? "_silenced" : "") + "_close" + (suffix.EndsWith("_tail") ? "_tail" : "")))
                        yield break; // said why; the SCAR's play
                }
            }
            _own = own;
            RefreshAll();
        }

        // Copies, so the "Shot" volume slider (which scales banks named peacekeeper) never touches real SCARs
        private static Banks Copy(WeaponSoundPlayer player, string prefix)
        {
            SoundBank Bank(SoundBank bank)
            {
                if (bank == null)
                    return null;
                SoundBank copy = Instantiate(bank);
                copy.name = prefix + bank.name;
                return copy;
            }
            return new Banks
            {
                Body = Bank(player.Body), Tail = Bank(player.Tail), Doublet = Bank(player.Doublet),
                BodySilenced = Bank(player.BodySilenced), TailSilenced = Bank(player.TailSilenced), DoubletSilenced = Bank(player.DoubletSilenced),
            };
        }

        private static bool Swap(SoundBank bank, int environment, string sound)
        {
            AudioClip clip = PeacekeeperWav.Load(Path.Combine(Path.GetDirectoryName(typeof(PeacekeeperScarSound).Assembly.Location), "sounds", sound + ".wav"));
            if (clip == null || bank == null || bank.Environments.Length <= environment)
                return false;
            bank.Environments[environment][0].Clips = new[] { clip };
            return true;
        }

        private static void Fail(string why)
        {
            _failed = true;
            PeacekeeperPlugin.Log.LogWarning($"Peacekeeper: the SCAR's shot sounds didn't load ({why}); the original's shot plays instead");
        }
    }
}
