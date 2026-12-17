using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.AssetsManager;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The local player, cheaply: the game world's main player in a raid (and the hideout), else the hideout player
    /// found by a scene search at most every few seconds.
    /// </summary>
    internal static class LocalPlayer
    {
        private static Player _cached;
        private static float _nextSearch;

        public static Player Get()
        {
            if (Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance.MainPlayer is Player main && main != null)
                return main;
            if (_cached != null)
                return _cached;
            if (Time.unscaledTime < _nextSearch)
                return null;
            _nextSearch = Time.unscaledTime + 3f;
            return _cached = Object.FindObjectsOfType<Player>().FirstOrDefault(p => p.IsYourPlayer);
        }
    }

    /// <summary>
    /// Every way the game builds an item model (icons, the inspect window, loot, the hands): a Peacekeeper model gets its
    /// <see cref="PeacekeeperView"/>; a charge's model (the copper slug it's cloned from: in the chamber, at the shell
    /// port as the gun "ejects" it) is hidden. Also our own icon hash, so the pictures in icons/ are cached on their own.
    /// </summary>
    internal static class PeacekeeperModels
    {
        public static void Enable(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(IconsHash), nameof(IconsHash.GetItemHash)),
                postfix: new HarmonyMethod(Method(nameof(IconHashPostfix))));
            // Every overload: the innermost one makes the mods on a gun too, its magazine among them
            foreach (MethodInfo create in AccessTools.GetDeclaredMethods(typeof(ObjectsFactory)).Where(m =>
                         m.Name == nameof(ObjectsFactory.CreateItemAsync) && m.ReturnType == typeof(Task<GameObject>)
                         && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(Item)))
                harmony.Patch(create, postfix: new HarmonyMethod(Method(nameof(CreateAsyncPostfix))));
            foreach (MethodInfo create in AccessTools.GetDeclaredMethods(typeof(ObjectsFactory)).Where(m =>
                         (m.Name == nameof(ObjectsFactory.CreateItem) || m.Name == nameof(ObjectsFactory.CreateCleanLootPrefab)
                          || m.Name == nameof(ObjectsFactory.CreateLootPrefab) || m.Name == nameof(ObjectsFactory.CreateItemUsablePrefab))
                         && m.ReturnType == typeof(GameObject)
                         && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(Item)))
                harmony.Patch(create, postfix: new HarmonyMethod(Method(nameof(CreatePostfix))));
        }

        private static MethodInfo Method(string name) => typeof(PeacekeeperModels).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);

        private static void IconHashPostfix(Item item, ref int __result)
        {
            // The picture chosen (its look, magazine and fitted attachments) is in the hash, so each gets its own cache entry
            if (PeacekeeperIcons.ImageFor(item) is string image)
                __result = PeacekeeperIcons.Salted(__result * 31 + PeacekeeperIcons.Stable(image));
        }

        private static void CreatePostfix(GameObject __result, Item item)
        {
            if (__result != null)
                Dress(__result, item);
        }

        private static void CreateAsyncPostfix(ref Task<GameObject> __result, Item item)
        {
            // The magazine too: a loose one made this way (the item window, loot) never got its rounds (user, 2026-11-16)
            if (PeacekeeperIds.Is(item) || PeacekeeperIds.IsCharge(item) || PeacekeeperIds.IsClip(item))
                __result = Dressed(__result, item);
        }

        private static async Task<GameObject> Dressed(Task<GameObject> task, Item item)
        {
            GameObject go = await task;
            if (go != null)
                Dress(go, item);
            return go;
        }

        private static void Dress(GameObject go, Item item)
        {
            try
            {
                if (PeacekeeperIds.Is(item))
                {
                    PeacekeeperTracker.Attach(go);
                    // A pooled model already had its view: redo its look for this gun
                    go.GetComponentInChildren<PeacekeeperView>(true)?.Refresh();
                    PeacekeeperClipShown.Apply(go, item);
                }
                HiddenCharge.Set(go, PeacekeeperIds.IsCharge(item));
                // A loose magazine's own model shows its rounds too (it looked empty: user, 2026-11-16)
                if (PeacekeeperIds.IsClip(item) && item is Magazine mag)
                    PeacekeeperMagRounds.OnLoose(go, mag);
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper model setup skipped: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Marks a charge's model as hidden. Models are pooled by prefab, and the charge shares the vanilla copper slug's,
    /// so a model built for a real slug afterwards gets its renderers back.
    /// </summary>
    internal class HiddenCharge : MonoBehaviour
    {
        public static void Set(GameObject go, bool hide)
        {
            HiddenCharge marker = go.GetComponent<HiddenCharge>();
            if (hide == (marker != null))
                return;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                r.forceRenderingOff = hide;
            if (hide)
                go.AddComponent<HiddenCharge>();
            else
                Destroy(marker);
        }
    }

    /// <summary>
    /// Twice a second: the Peacekeeper in the hands gets its view if the factory hooks missed it (a pooled model, say).
    /// </summary>
    internal class PeacekeeperTracker : MonoBehaviour
    {
        private float _next;

        private void Update()
        {
            if (Time.unscaledTime < _next)
                return;
            _next = Time.unscaledTime + 0.1f; // quick enough that a reload never shows 22
            Player player = LocalPlayer.Get();
            PeacekeeperDryClick.Tick(player?.HandsController as Player.FirearmController);
            if (!(player?.HandsController is Player.FirearmController hands) || !PeacekeeperIds.Is(hands.Item))
                return;
            PeacekeeperRounds.Check(hands);
            if (hands._weaponPrefab != null && hands._weaponPrefab.GetComponentInChildren<PeacekeeperView>(true) == null)
            {
                PeacekeeperPlugin.Log.LogInfo("Peacekeeper hands model had no view; attaching it from the firearm controller");
                Attach(hands._weaponPrefab.gameObject);
            }
        }

        /// <summary>A Peacekeeper model just built: the view goes on its animator (the weapon root).</summary>
        public static void Attach(GameObject model)
        {
            Animator animator = model.GetComponentInChildren<Animator>(true);
            if (animator == null)
                return;
            // A pooled model the menu froze (PeacekeeperMenuPose) animates again wherever it's used next
            if (PeacekeeperMenuPose.Frozen.Remove(animator))
                animator.enabled = true;
            if (animator.GetComponent<PeacekeeperView>() == null)
                animator.gameObject.AddComponent<PeacekeeperView>();
        }
    }

    /// <summary>
    /// A Peacekeeper model's look: its sound player at the F12 levels (and the original's Pack-a-Punched shot handed to
    /// PaP), PaP's camo by the gun's state, and the power cells green on a plain gun, red on a Pack-a-Punched one
    /// (the red material rides in the model on the switched-off renderer peacekeeper_upgraded_materials).
    /// </summary>
    internal class PeacekeeperView : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<WeaponPrefab, Weapon> WeaponData = AccessTools.FieldRefAccess<WeaponPrefab, Weapon>("_weaponData");

        private const string PowerMaterial = "peacekeeper_body_power";

        /// <summary>Live views, so a Pack-a-Punch change can refresh them at once.</summary>
        public static readonly HashSet<PeacekeeperView> Live = new HashSet<PeacekeeperView>();

        // Every renderer slot that draws the power cells
        private readonly List<(Renderer renderer, int index)> _power = new List<(Renderer, int)>();
        private Material _plain, _upgraded;
        private WeaponSoundPlayer _sounds;
        // The gun's own (silent) shot banks, as built: a Pack-a-Punched gun keeps them (PeacekeeperShotSound plays its shot)
        private SoundBank _ownBody, _ownTail, _ownDoublet, _ownBodySilenced, _ownTailSilenced, _ownDoubletSilenced;
        private bool _ownNonAuto;
        private bool? _shownInfused;
        private float _nextCheck;

        public WeaponPrefab Prefab { get; private set; }

        private void Awake() => Live.Add(this);

        private void OnDestroy() => Live.Remove(this);

        private void Start()
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                if (r.name == "peacekeeper_upgraded_materials")
                {
                    _upgraded = mats.FirstOrDefault(m => m != null && m.name.StartsWith(PowerMaterial));
                    continue;
                }
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && mats[i].name.StartsWith(PowerMaterial) && !mats[i].name.Contains("_up"))
                    {
                        _plain = _plain ?? mats[i];
                        _power.Add((r, i));
                    }
                }
            }
            Prefab = GetComponentInParent<WeaponPrefab>();
            _m4 = GetComponent<PeacekeeperM4Rig>();
            _clipParts = PeacekeeperClipShown.Parts(gameObject);
            // The original's attachments, as the gun's mods call for (PeacekeeperParts)
            _parts = PeacekeeperParts.On(gameObject);
            _muzzle = new PeacekeeperMuzzle(gameObject, Prefab);
            // The real rounds in the magazine (PeacekeeperMagRounds)
            if (_m4 == null)
                PeacekeeperMagRounds.OnGun(gameObject, this);
            // The round in the chamber, seen through the port, and its feed from the magazine (PeacekeeperChamber)
            PeacekeeperChamber.OnGun(gameObject, this);
            ShowParts();
            WeaponSoundPlayer sounds = Prefab?.GetComponent<WeaponSoundPlayer>();
            AudioClip papShot = sounds?.AdditionalSounds?.FirstOrDefault(e => e?.EventName == "SndPeacekeeperPapShot")?.SoundClips?.FirstOrDefault();
            // The Pack-a-Punched fire replaces the gun's own (Pack-a-Punch would only layer a sound over the plain
            // fire, which then still sounded plain: user, 2026-11-15). Built before the volume sliders scale the banks
            _sounds = sounds;
            if (sounds != null)
            {
                _ownBody = sounds.Body;
                _ownTail = sounds.Tail;
                _ownDoublet = sounds.Doublet;
                _ownBodySilenced = sounds.BodySilenced;
                _ownTailSilenced = sounds.TailSilenced;
                _ownDoubletSilenced = sounds.DoubletSilenced;
                _ownNonAuto = sounds.Non_auto;
            }
            if (sounds != null && papShot != null)
                PeacekeeperShotSound.Load(sounds);
            // A plain gun fires with the SCAR's sounds once they're in (Refresh lends them)
            PeacekeeperScarSound.EnsureLoading();
            PeacekeeperSounds.Register(sounds);
            PeacekeeperPaP.KeepOwnShot();
            Refresh();
        }

        /// <summary>The gun this model shows: the container's weapon data, else the local player's held Peacekeeper.</summary>
        public Weapon ShownWeapon()
        {
            Weapon w = Prefab != null ? WeaponData(Prefab) : null;
            if (w != null && PeacekeeperIds.Is(w))
                return w;
            Player me = LocalPlayer.Get();
            return me?.HandsController is Player.FirearmController fc && fc._weaponPrefab != null && fc._weaponPrefab == Prefab && PeacekeeperIds.Is(fc.Item)
                ? fc.Item as Weapon : null;
        }

        // The clip's mesh objects: hidden with no magazine fitted (PeacekeeperClipShown)
        private List<GameObject> _clipParts = new List<GameObject>();
        private PeacekeeperParts _parts;
        private PeacekeeperMuzzle _muzzle;
        private float _nextClip;

        /// <summary>The magazine (none fitted hides it, except mid-reload) and the attachments as fitted.</summary>
        private void ShowParts()
        {
            Weapon weapon = ShownWeapon();
            // On the M4A1's animations the magazine item in the slot shows itself (PeacekeeperM4Rig), never the built-in one
            bool wanted = _m4 == null && PeacekeeperClipShown.Wanted(weapon, Prefab);
            if (_parts != null && _parts.HasParts && weapon != null)
                _parts.Apply(weapon, wanted, _clipParts);
            else
                PeacekeeperClipShown.Show(_clipParts, wanted);
            // After the parts: they move the muzzle
            if (weapon != null)
                _muzzle?.Fit(PeacekeeperParts.Fitted(weapon, "silencer"));
            if (_m4 == null)
                _parts?.FitMagazine();
            else if (_m4.OwnMagazine != _magazine)
            {
                // A magazine just put in wears the gun's camo too
                _magazine = _m4.OwnMagazine;
                if (_magazine != null && Prefab != null && weapon != null && PeacekeeperPaP.IsInfused(weapon))
                    PeacekeeperPaP.ApplyCamo(Prefab.gameObject, weapon);
            }
        }

        private PeacekeeperM4Rig _m4;
        private Transform _magazine;

        private void Update()
        {
            if (Time.unscaledTime >= _nextClip)
            {
                _nextClip = Time.unscaledTime + 0.05f;
                ShowParts();
            }
            if (Time.unscaledTime < _nextCheck)
                return;
            _nextCheck = Time.unscaledTime + 0.5f;
            bool infused = PeacekeeperPaP.IsInfused(ShownWeapon());
            if (_shownInfused != infused)
                Refresh();
        }

        /// <summary>The power cells and the camo, by the gun's current state.</summary>
        public void Refresh()
        {
            // A pooled model shown for another gun: its parts are worked out afresh
            _parts?.Invalidate();
            Weapon weapon = ShownWeapon();
            bool infused = PeacekeeperPaP.IsInfused(weapon);
            _shownInfused = infused;
            if (_sounds != null && _ownBody != null)
            {
                bool scar = !infused && PeacekeeperScarSound.Ready;
                PeacekeeperScarSound.Banks shots = scar ? PeacekeeperScarSound.Picked : null;
                _sounds.Body = scar ? shots.Body : _ownBody;
                _sounds.Tail = scar ? shots.Tail : _ownTail;
                _sounds.Doublet = scar ? shots.Doublet : _ownDoublet;
                _sounds.BodySilenced = scar ? shots.BodySilenced : _ownBodySilenced;
                _sounds.TailSilenced = scar ? shots.TailSilenced : _ownTailSilenced;
                _sounds.DoubletSilenced = scar ? shots.DoubletSilenced : _ownDoubletSilenced;
                _sounds.Non_auto = scar ? PeacekeeperScarSound.NonAuto : _ownNonAuto;
                // The length of a beat comes from the bank, read once when the gun is drawn: a tail waits for the next beat
                SoundBank body = _sounds.IsSilenced && _sounds.BodySilenced != null ? _sounds.BodySilenced : _sounds.Body;
                if (body != null)
                    PeacekeeperScarSound.LoopLength(_sounds) = body.ClipLength;
                PeacekeeperSounds.Register(_sounds); // these banks at the slider's level
            }
            Material want = infused && _upgraded != null ? _upgraded : _plain;
            if (want != null)
            {
                foreach (var (renderer, index) in _power)
                {
                    if (renderer == null)
                        continue;
                    Material[] mats = renderer.sharedMaterials;
                    if (index < mats.Length && mats[index] != want)
                    {
                        mats[index] = want;
                        renderer.sharedMaterials = mats;
                    }
                }
            }
            if (Prefab != null && weapon != null)
                PeacekeeperPaP.ApplyCamo(Prefab.gameObject, weapon);
        }
    }
}
