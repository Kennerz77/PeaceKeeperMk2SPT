using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// A Peacekeeper model on the M4A1's animations (and the SCAR's, PeacekeeperM4). The clips move the weapon's standard
    /// bones (the hand and elbow targets, the magazine slot, the bolt, the chamber and shell port, the aim camera); the
    /// Peacekeeper's own geometry hangs under bones they don't touch. So, once: the gun's own geometry and slots move by the
    /// offset that puts its trigger and pistol grip where the M4A1's are (GripShift). Every frame, after the animation:
    ///  - the animated bones the gun uses move by the same fit: the magazine slot into the Peacekeeper's well, the chamber
    ///    and shell port to its port, the aim camera to its sights;
    ///  - the magazine item in the slot shows as itself, seated as the original's, so a reload takes out and puts in the
    ///    magazines it's really about (user, 2026-12-14: "dynamically reload the right magazines in and out pls"). The gun
    ///    model's built-in magazine stays hidden (PeacekeeperClipShown);
    ///  - the original's bolt and charging handle follow the animated bolt;
    ///  - the left hand goes with the magazine, to the Peacekeeper's handle, and to its own hold on the handguard;
    ///  - the slots whose attachments are part of the gun model are kept tiny: the clips size them too, which blew the
    ///    hidden stock and grips up to full size (user, 2026-12-14: "a stock floating in the gun??");
    ///  - the F12 fit sliders (PeacekeeperFit) go on top.
    /// The bones' pose as the animation left it is remembered with what was written, so nothing builds up when a bone
    /// isn't animated (a model on the ground, the item window) or this runs twice in a frame. The fit lives in serialized
    /// fields, as the game copies its models from a pattern.
    /// The dev probe UnityAssets/Peacekeeper/Editor/PeacekeeperVanillaProbe.cs plays the real clips with these numbers.
    /// </summary>
    internal class PeacekeeperM4Rig : MonoBehaviour
    {
        // The rest pose of the bones this fits, in the weapon bone's space (EFT weapon space: +X right, -Y forward, +Z up)
        private static readonly Vector3 M4Magazine = new Vector3(0.0001f, -0.4037f, -0.0115f), ScarMagazine = new Vector3(0f, -0.4085f, -0.0078f);
        private static readonly Vector3 M4Chamber = new Vector3(0.0001f, -0.4194f, -0.0015f), ScarChamber = new Vector3(0f, -0.4329f, 0.0044f);
        private static readonly Vector3 M4Bolt = new Vector3(-0.0001f, -0.4205f, -0.0017f), ScarBolt = new Vector3(0f, -0.3830f, 0.0214f);
        private static readonly Vector3 M4Smokeport = new Vector3(0.0116f, -0.3942f, 0.0038f);
        private static readonly Vector3 M4LeftHand = new Vector3(-0.0417f, -0.4280f, -0.0871f);
        private static readonly Vector3 M4Aim = new Vector3(0f, -0.1136f, 0.0746f);
        private static readonly Quaternion M4AimTurn = new Quaternion(0f, 1f, 0f, 0f);

        // From the Peacekeeper's place under its weapon bone to the M4A1's: its trigger blade is at (y, z) -5.2, 2.0 cm and
        // the M4A1's at -31.5, -6.3; its grip's front top at -2.5, 2.4 and an A2 grip's at -28.1, -5.1; its grip's back
        // bottom at 4.8, -6.6 and the A2's at -19.3, -14.0. (The hand markers don't say: the original's is off its grip.)
        // The SCAR's trigger, grip slot and right hand are within half a centimetre of the M4A1's
        private static readonly Vector3 GripShift = new Vector3(0f, -0.257f, -0.079f);

        // The left hand's hold, forward of the M4A1's: its wrist clears the magazine well and the palm closes on the
        // handstop (the fingers then reach from 25 to 33 cm forward). And how near its hold the hand has to be
        private static readonly Vector3 HoldShift = new Vector3(0f, -0.03f, 0f);
        private const float HoldReach = 0.1f;
        // From the SCAR's charging handle to the Peacekeeper's
        private static readonly Vector3 HandleShift = new Vector3(-0.011f, 0.030f, 0.006f);

        // How far back the original's bolt goes, at a shot and at a charge alike (its own animations). The M4A1's locks back at
        // 10.1 cm and the SCAR's pulls 10.5, which sank the handle into the gun (user, 2026-12-14: "comes too far back into the
        // gun when reloading")
        private const float BoltTravel = 0.0737f;

        // The weapon bone's children the clips animate (the rest is the gun's own and moves with it)
        private static readonly HashSet<string> Animated = new HashSet<string>
        {
            "aim_camera", "Bend_Goal_Left", "Bend_Goal_Right", "mod_charge", "mod_magazine", "mod_magazine_new", "mod_pistol_grip",
            "mod_reciever", "mod_stock", "patron_in_weapon", "shellport", "smokeport", "weapon_bolt", "weapon_bolt_catch",
            "weapon_release", "weapon_selector", "weapon_trigger", "weapon_L_hand_marker", "weapon_L_IK_marker",
            "weapon_LCollarbone_marker", "weapon_R_hand_marker", "weapon_R_IK_marker", "weapon_RCollarbone_marker", "weapon_vest_IK_marker",
        };

        // Slots the clips size whose fitted items the gun model draws itself, and the chamber (PeacekeeperChamber draws it)
        private static readonly string[] Tiny = { "mod_stock", "mod_pistol_grip", "mod_reciever", "patron_in_weapon" };
        private const float TinySize = 0.001f;
        /// <summary>Marks where a slot's part really is on the gun, for Gunsmith's pin: this, then the slot's name.</summary>
        public const string PinPrefix = "peacekeeper_pin_";
        private static readonly string[] Pinned = { "mod_stock", "mod_pistol_grip", "mod_reciever", "mod_charge" };
        private const int HandsLayer = 1;

        public Transform Weapon, Aim, Magazine, MagazineNew, Chamber, Shellport, Smokeport, Bolt, LeftHand, LeftIk, RightHand, RightIk, LeftBend, RightBend;
        public Transform[] TinySlots, BoltMeshes;
        public Vector3[] BoltRests;
        // The moves that fit the animated bones to the gun, in the weapon bone's space
        public Vector3 MagazineFix, ChamberFix, ShellportFix, SmokeportFix, AimFix;
        public Quaternion AimTurnFix = Quaternion.identity;
        // The original's magazine off its slot, in the weapon bone's space: where the magazine items sit in it
        public Vector3 ClipOffset;
        public Quaternion ClipTurn = Quaternion.identity;
        public Animator Hands;
        // How far the sliders have moved the gun so far, and whether the bones show the fit (a copy made from such a model
        // starts over from the rest pose: what was remembered isn't copied)
        public Vector3 Tuned;
        public bool Applied;

        private struct Kept
        {
            public Vector3 Wrote, Own;
            public Quaternion WroteTurn, OwnTurn;
        }

        private readonly Dictionary<Transform, Kept> _kept = new Dictionary<Transform, Kept>();
        private int _viewFrame = -1, _jamLayer = -1;

        /// <summary>The magazine item's model in the slot now, if it's one of the Peacekeeper's own.</summary>
        public Transform OwnMagazine { get; private set; }

        /// <summary>Fits a freshly built model (its bones at the original's rest) to the animations.</summary>
        public static void Setup(GameObject model)
        {
            if (model == null || model.GetComponent<PeacekeeperM4Rig>() != null)
                return;
            Transform[] all = model.GetComponentsInChildren<Transform>(true);
            Transform weapon = all.FirstOrDefault(t => t.name == "weapon" && t.parent != null && t.parent.name == "Weapon_root_anim");
            if (weapon == null)
            {
                PeacekeeperPlugin.Log.LogWarning("Peacekeeper M4A1 fit: no weapon bone; the gun isn't fitted to the animations");
                return;
            }
            var rig = model.AddComponent<PeacekeeperM4Rig>();
            rig.Weapon = weapon;
            rig.Hands = model.GetComponent<Animator>();
            rig.Aim = weapon.Find("aim_camera");
            rig.Magazine = weapon.Find("mod_magazine");
            rig.MagazineNew = weapon.Find("mod_magazine_new");
            rig.Chamber = weapon.Find("patron_in_weapon");
            rig.Shellport = weapon.Find("shellport");
            rig.Smokeport = weapon.Find("smokeport");
            rig.Bolt = weapon.Find("weapon_bolt");
            rig.LeftHand = weapon.Find("weapon_L_hand_marker");
            rig.LeftIk = weapon.Find("weapon_L_IK_marker");
            rig.RightHand = weapon.Find("weapon_R_hand_marker");
            rig.RightIk = weapon.Find("weapon_R_IK_marker");
            rig.LeftBend = weapon.Find("Bend_Goal_Left");
            rig.RightBend = weapon.Find("Bend_Goal_Right");
            rig.TinySlots = Tiny.Select(n => weapon.Find(n)).Where(t => t != null).ToArray();
            // The bolt with its handle, and the extended handle that takes its place
            rig.BoltMeshes = all.Where(t => t.name == "tag_bolt_animate" || t.name == "tag_bolt_attach_animate").ToArray();
            rig.BoltRests = rig.BoltMeshes.Select(t => t.localPosition).ToArray();

            if (rig.Magazine != null)
            {
                rig.MagazineFix = rig.Magazine.localPosition + GripShift - M4Magazine;
                Transform clip = all.FirstOrDefault(t => t.name == "tag_clip");
                if (clip != null)
                {
                    Quaternion back = Quaternion.Inverse(rig.Magazine.localRotation);
                    rig.ClipOffset = back * (weapon.InverseTransformPoint(clip.position) - rig.Magazine.localPosition);
                    rig.ClipTurn = back * (Quaternion.Inverse(weapon.rotation) * clip.rotation);
                }
            }
            if (rig.Chamber != null)
                rig.ChamberFix = rig.Chamber.localPosition + GripShift - M4Chamber;
            if (rig.Shellport != null)
                rig.ShellportFix = rig.Shellport.localPosition + GripShift - M4Chamber;
            if (rig.Smokeport != null)
                rig.SmokeportFix = rig.Smokeport.localPosition + GripShift - M4Smokeport;
            if (rig.Aim != null)
            {
                rig.AimFix = rig.Aim.localPosition + GripShift - M4Aim;
                rig.AimTurnFix = Quaternion.Inverse(M4AimTurn) * rig.Aim.localRotation;
            }

            // Gunsmith pins each slot at its bone, and these bones go to the M4A1's places: their own places are kept for it
            // (PeacekeeperGunsmithPins)
            foreach (string slot in Pinned)
            {
                Transform bone = all.FirstOrDefault(t => t.name == slot);
                if (bone == null)
                    continue;
                Transform pin = new GameObject(PinPrefix + slot).transform;
                pin.gameObject.layer = bone.gameObject.layer;
                pin.SetParent(weapon, false);
                pin.localPosition = weapon.InverseTransformPoint(bone.position);
            }

            // Everything moves with the grip (the animated bones too: a rough place until the animation sets them), then the
            // ones fitted every frame start at the M4A1's rest, the pose a model nothing animates keeps
            for (int i = 0; i < weapon.childCount; i++)
                weapon.GetChild(i).localPosition += GripShift;
            rig.ToRest();
            rig.Tune();
        }

        private void Awake()
        {
            if (!Applied)
                return;
            Applied = false;
            ToRest();
        }

        private void ToRest()
        {
            Put(Magazine, M4Magazine);
            Put(MagazineNew, M4Magazine);
            Put(Chamber, M4Chamber);
            Put(Shellport, M4Chamber);
            Put(Smokeport, M4Smokeport);
            Put(Bolt, M4Bolt);
            Put(LeftHand, M4LeftHand);
            Put(LeftIk, M4LeftHand);
            Put(Aim, M4Aim);
            if (Aim != null)
                Aim.localRotation = M4AimTurn;
        }

        private static void Put(Transform t, Vector3 at)
        {
            if (t != null)
                t.localPosition = at;
        }

        /// <summary>The gun moved in the hands by its slider, when that changed.</summary>
        private void Tune()
        {
            Vector3 want = PeacekeeperFit.GunInHands;
            if (want == Tuned)
                return;
            Vector3 by = want - Tuned;
            Tuned = want;
            for (int i = 0; i < Weapon.childCount; i++)
                if (!Animated.Contains(Weapon.GetChild(i).name))
                    Weapon.GetChild(i).localPosition += by;
            MagazineFix += by;
            ChamberFix += by;
            ShellportFix += by;
            SmokeportFix += by;
            AimFix += by;
        }

        /// <summary>The rig of a first person weapon root, or null (called by PeacekeeperRootReset for Peacekeeper roots only).</summary>
        public static PeacekeeperM4Rig Of(Transform rootAnim) => rootAnim != null ? rootAnim.GetComponentInParent<PeacekeeperM4Rig>() : null;

        // A model the weapon root's hook doesn't reach first (on the ground, in the item window, third person): fitted here
        private void LateUpdate() => Apply();

        /// <summary>First person, before the game puts the hands on the gun: the fit, then the view sliders.</summary>
        public void ApplyView(Transform rootAnim)
        {
            Apply();
            PeacekeeperFit.ApplyFinger(rootAnim);
            // Once a frame: the animation sets the root again before the next, and the game turns it further after this
            if (_viewFrame == Time.frameCount)
                return;
            _viewFrame = Time.frameCount;
            rootAnim.localPosition += PeacekeeperFit.ViewOffset;
            rootAnim.localRotation *= PeacekeeperFit.ViewRotation;
        }

        /// <summary>The animated bones fitted to the gun, right after the animation.</summary>
        public void Apply()
        {
            // Called more than once a frame (the weapon root's hook and LateUpdate, in either order, maybe around the
            // game's own animator update): each bone's fit comes from its remembered pose, so a repeat writes the same
            if (Weapon == null)
                return;
            Tune();
            Applied = true;
            float scar = ScarWeight();
            // A jam's own layer holds the bolt and the shell in the M4A1's places, whatever the hands play
            float port = scar > 0f && Jammed() ? 0f : scar;
            Vector3 magazine = MagazineFix + (M4Magazine - ScarMagazine) * scar;
            Vector3 chamber = (M4Chamber - ScarChamber) * port;

            // The bolt past the original's travel: not shown, and the hand pulling it stops with it
            Vector3 boltRest = Vector3.Lerp(M4Bolt, ScarBolt, port);
            float past = Bolt != null ? Mathf.Max(0f, Bolt.localPosition.y - boltRest.y - BoltTravel) : 0f;

            Size();
            float hold = LeftHand != null ? Mathf.SmoothStep(1f, 0f, Vector3.Distance(Own(LeftHand).Item1, M4LeftHand) / HoldReach) : 0f;
            Vector3 left = Vector3.Lerp(Vector3.Lerp(magazine, Tuned + HandleShift, scar), Tuned + HoldShift, hold) + PeacekeeperFit.LeftHandMove(Hands);
            left.y -= past * scar * (1f - hold);
            Fix(LeftHand, left, PeacekeeperFit.LeftHandTurn);
            Fix(LeftIk, left, PeacekeeperFit.LeftHandTurn);
            Fix(RightHand, PeacekeeperFit.RightHandMove, PeacekeeperFit.RightHandTurn);
            Fix(RightIk, PeacekeeperFit.RightHandMove, PeacekeeperFit.RightHandTurn);
            Fix(LeftBend, PeacekeeperFit.LeftElbowMove(Hands), Quaternion.identity);
            Fix(RightBend, PeacekeeperFit.RightElbowMove, Quaternion.identity);
            Fix(Magazine, magazine, Quaternion.identity);
            Fix(MagazineNew, magazine, Quaternion.identity);
            Fix(Chamber, ChamberFix + chamber, Quaternion.identity);
            Fix(Shellport, ShellportFix + chamber, Quaternion.identity);
            Fix(Smokeport, SmokeportFix, Quaternion.identity);
            Fix(Aim, AimFix + PeacekeeperFit.EyeMove, AimTurnFix);

            // The original's bolt and handle slide as far as the animated bolt does
            if (Bolt != null && BoltMeshes != null)
            {
                Vector3 slide = Weapon.TransformVector(Bolt.localPosition - boltRest - new Vector3(0f, past, 0f));
                for (int i = 0; i < BoltMeshes.Length; i++)
                    if (BoltMeshes[i] != null)
                        BoltMeshes[i].localPosition = BoltRests[i] + BoltMeshes[i].parent.InverseTransformVector(slide);
            }
            foreach (Transform slot in TinySlots)
                if (slot != null && slot.localScale.x != TinySize)
                    slot.localScale = Vector3.one * TinySize;
            Transform seated = Seat(Magazine), coming = Seat(MagazineNew);
            OwnMagazine = seated != null ? seated : coming;
        }

        /// <summary>How much of a SCAR clip the hands are playing, 0 to 1, through the blends in and out of it.</summary>
        private float ScarWeight()
        {
            if (Hands == null || !Hands.isActiveAndEnabled || Hands.layerCount <= HandsLayer)
                return 0f;
            float now = PeacekeeperM4.IsScar(Hands.GetCurrentAnimatorStateInfo(HandsLayer).shortNameHash) ? 1f : 0f;
            if (!Hands.IsInTransition(HandsLayer))
                return now;
            float next = PeacekeeperM4.IsScar(Hands.GetNextAnimatorStateInfo(HandsLayer).shortNameHash) ? 1f : 0f;
            return Mathf.Lerp(now, next, Hands.GetAnimatorTransitionInfo(HandsLayer).normalizedTime);
        }

        private bool Jammed()
        {
            if (_jamLayer < 0)
                _jamLayer = Hands.GetLayerIndex("Malfunction");
            return _jamLayer >= 0 && Hands.GetLayerWeight(_jamLayer) > 0.5f;
        }

        // The whole gun sized about the right hand, with the hands on it
        private void Size()
        {
            float s = PeacekeeperFit.Size.Value;
            if (Mathf.Approximately(s, 1f) && !_kept.ContainsKey(Weapon))
                return;
            var (pos, turn) = Own(Weapon);
            Vector3 about = RightIk != null ? Own(RightIk).Item1 + PeacekeeperFit.SizeCentre : Vector3.zero;
            Weapon.localScale = Vector3.one * s;
            Weapon.localPosition = pos + turn * (about * (1f - s));
            Keep(Weapon, pos, turn);
        }

        /// <summary>
        /// The slot at full size, and one of the Peacekeeper's own magazines in it seated as the original's (the game hangs
        /// any mod turned a quarter; another gun's magazine is made for that). Returns that magazine.
        /// </summary>
        private Transform Seat(Transform slot)
        {
            if (slot == null)
                return null;
            if (slot.localScale.x != 1f)
                slot.localScale = Vector3.one;
            for (int i = 0; i < slot.childCount; i++)
            {
                Transform item = slot.GetChild(i);
                if (!item.gameObject.activeSelf || !IsOwnMagazine(item))
                    continue;
                if (item.localPosition != ClipOffset)
                    item.localPosition = ClipOffset;
                if (item.localRotation != ClipTurn)
                    item.localRotation = ClipTurn;
                return item;
            }
            return null;
        }

        /// <summary>Whether a model hanging in the magazine slot is one of the Peacekeeper's own magazines.</summary>
        public static bool IsOwnMagazine(Transform item) => item.name.IndexOf("peacekeeper", System.StringComparison.OrdinalIgnoreCase) >= 0;

        private void Fix(Transform bone, Vector3 move, Quaternion turnBy)
        {
            if (bone == null)
                return;
            var (pos, turn) = Own(bone);
            bone.localPosition = pos + move;
            bone.localRotation = turn * turnBy;
            Keep(bone, pos, turn);
        }

        // The bone's pose as the animation left it this frame: what was written last frame means it wasn't animated since
        private (Vector3, Quaternion) Own(Transform t)
        {
            if (_kept.TryGetValue(t, out Kept k) && t.localPosition == k.Wrote && t.localRotation == k.WroteTurn)
                return (k.Own, k.OwnTurn);
            return (t.localPosition, t.localRotation);
        }

        private void Keep(Transform t, Vector3 pos, Quaternion turn) =>
            _kept[t] = new Kept { Wrote = t.localPosition, WroteTurn = t.localRotation, Own = pos, OwnTurn = turn };
    }
}
