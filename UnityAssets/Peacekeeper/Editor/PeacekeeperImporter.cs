using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT;
using Peacekeeper.ModelFormats;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Peacekeeper.Editor
{
    /// <summary>
    /// Builds the Peacekeeper's prefabs from the original's HD model and viewmodel animations (no Blender/FBX):
    /// weapon_peacekeeper (EFT's weapon rig with the gun model, the original clips and the rebuilt Saiga controller),
    /// weapon_peacekeeper_container (WeaponPrefab, sound player and the other EFT components the game reads), and the
    /// magazine (the mag mesh, split off the gun: EFT shows the magazine item in mod_magazine).
    /// </summary>
    public static class PeacekeeperImporter
    {
        public static string WeaponPrefabPath => $"{PeacekeeperPaths.Root}/{PeacekeeperPaths.WeaponName}.prefab";
        public static string ContainerPrefabPath => $"{PeacekeeperPaths.Root}/{PeacekeeperPaths.ContainerName}.prefab";
        public static string MagPrefabPath => $"{PeacekeeperPaths.Root}/{PeacekeeperPaths.MagName}.prefab";
        public static string ControllerPath => $"{PeacekeeperPaths.Generated}/{PeacekeeperPaths.WeaponName}.controller";

        /// <summary>The magazine and the bones hanging off it (the top round): the magazine item's model.</summary>
        private const string ClipBone = "tag_clip", BulletBone = "tag_bullet", ExtBulletBone = "tag_ext_mag_bullet_attach";

        /// <summary>A gun part left out of the model (none on the Peacekeeper).</summary>
        private const string UsedBatteries = "";

        /// <summary>No glowing parts on the Peacekeeper (the shared code for them stays unused).</summary>
        public const string SourcePower = "";
        public const string PowerMaterial = "peacekeeper_body_power";

        /// <summary>Our name for one of the model's materials (peacekeeper_body_weapon, _sights, _clip, _decal).</summary>
        public static string AssetName(string source) => source.Replace("mtl_wpn_t7_loot_ar_peacekeeper", "peacekeeper").Replace("mtl_wpn_t7_", "peacekeeper_");

        private const string Anims = "vm_peacekeeper_";

        /// <summary>
        /// Which of the original's animations (and frame range, 30 fps) plays in each of the Saiga's Hands states. The
        /// reload is the original's empty reload (the tactical one has no bolt work for EFT's charge state), split at its
        /// own notes: mag out 17, mag in 43, bolt pulled back 64, bolt released 69, end 88. The first raise (the bolt
        /// pulled and released) is the arming draw and the inspect.
        /// </summary>
        private static readonly Dictionary<string, (string anim, int first, int last, bool loop)> HandsMap =
            new Dictionary<string, (string, int, int, bool)>
            {
                // The original's idle is one still frame: the gun held steady (EFT's own breathing sway moves it)
                ["IDLE"] = (Anims + "idle", 0, 0, true),
                ["TOO IDLE"] = (Anims + "idle", 0, 0, true),
                ["SPAWN"] = (Anims + "pullout", 0, 0, false),
                // A plain draw is the original's pullout; its first raise (the switch flicked on) only when the gun is
                // newly in the hands: OUT TO IDLE ARM, picked by the PeacekeeperBootUp bool (AddBootUpChoice, PeacekeeperBootUp)
                ["OUT TO IDLE"] = (Anims + "pullout", 0, 999, false),
                ["OUT TO IDLE ARM"] = (Anims + "first_raise", 0, 999, false),
                ["IDLE TO OUT"] = (Anims + "putaway", 0, 999, false),
                ["FAST IDLE TO OUT"] = (Anims + "putaway_quick", 0, 999, false),
                ["FIRE"] = (FireSoft, 0, 999, false),
                // An empty trigger is only the click: no shot animation, no kick
                ["DRY FIRE"] = (Anims + "idle", 0, 0, false),
                ["DRY FIRE DISARMED"] = (Anims + "idle", 0, 0, false),
                ["DRY FIRE JAMS"] = (Anims + "idle", 0, 0, false),
                // The normal reload (user, 2026-12-14: "pull the mag out, put it in his rig, take a new one and put it in"):
                // the mag out, carried down to the chest rig, a fresh one brought back up (ReloadStowAnim). The quick
                // reload (RELOAD OUT ALL) keeps the original's: the mag dropped
                ["RELOAD START"] = (ReloadStow, 0, StowOut, false),
                ["RELOAD OUT"] = (ReloadStow, StowOut, 999, false),
                ["RELOAD IN"] = (Anims + "reload_empty", 30, 52, false),
                // A round still in the chamber (EFT's RELOAD END): the tactical reload's end, no bolt (user, 2026-12-14: "if
                // reloading with bullet in chamber, no weapon cock needed"). Its magazine timing matches the empty one's
                // (out 17, in 43), so the states before it serve both. An empty chamber goes to RELOAD CHARGE END
                ["RELOAD END"] = (Anims + "reload", 52, 999, false),
                ["RELOAD CHARGE END"] = (Anims + "reload_empty", 52, 999, false),
                ["RELOAD START EMPTY"] = (Anims + "reload_empty", 11, 17, false),
                ["RELOAD OUT ALL"] = (Anims + "reload_empty", 0, 30, false),
                // Arms down for the inventory, and back up
                ["OPEN INVENTORY"] = (Anims + "putaway", 0, 999, false),
                ["IN INVENTORY"] = (Anims + "putaway", 999, 999, false),
                ["CLOSE INVENTORY"] = (Anims + "pullout", 0, 999, false),
                ["RELOAD INVENTORY END"] = (Anims + "putaway", 0, 999, false),
                ["INV TO RELOAD"] = (Anims + "pullout", 0, 10, false),
                ["HANDS OUT"] = (Anims + "putaway", 0, 999, false),
                ["HANDS IN"] = (Anims + "pullout", 0, 999, false),
                ["PATROL OUT"] = (Anims + "sprint_in", 0, 999, false),
                ["PATROL"] = (Anims + "sprint_loop", 0, 999, true),
                ["PATROL IN"] = (Anims + "sprint_out", 0, 999, false),
                // Inspecting the gun (user, 2026-12-13: "i want it in the game"): turned in both hands, left side up, then
                // the ejection port's side, and back (InspectAnim). The original has no inspect of its own
                ["LOOK"] = (Inspect, 0, 999, false),
                // The chamber check: the bolt eased half back to show the round in the chamber, or none (ChamberCheckAnim)
                ["CHECK CHAMBER"] = (ChamberCheck, 0, 999, false),
                ["CHECK CHAMBER CATCHED"] = (ChamberCheck, 0, 999, false),
                // The magazine check (user, 2026-11-16): built from the reload, mag out, held, back in (MagCheckAnim)
                ["CHECK"] = (MagCheck, 0, 999, false),
                // The fire mode switch and its check: the right hand's thumb flick, the gun rolled a little (the original
                // has none; EFT's selector sound lands halfway through)
                ["FIREMODE"] = (FireModeFlick, 0, 999, false),
                ["FIREMODE CHECK"] = (FireModeFlick, 0, 999, false),
            };

        /// <summary>
        /// Playback speed of some Hands states. EFT waits for the shot state to finish before the next trigger pull:
        /// the original fires a shot every 0.116 s (517 a minute: its 6-frame shot at 1.75x).
        /// </summary>
        /// <summary>The shot with its kick softened (see <see cref="Softened"/>).</summary>
        private const string FireSoft = "peacekeeper_firesoft";

        // The magazine check (user, 2026-11-16: take it out, bring it to the middle, look at the top and down it): the
        // plain reload (no bolt: an Peacekeeper's magazine comes out with the bolt where it is) to just after the mag is out,
        // then the left hand and the mag carried together to in front of the eyes, the mag's top turned towards them, held
        // a moment rocking a little, carried back, and the pull-out played backwards to seat it again. The arm follows
        // through the retarget's own reach (it solves the arm to wherever the hand is)
        private const string MagCheck = "peacekeeper_magcheck";
        private const int MagCheckOut = 17, MagCheckFrom = 22, MagCheckCarry = 14, MagCheckHold = 36;
        // Where the mag's top comes to (view space, inches: forward, left, up) and how far it rocks while held (degrees)
        private static readonly Vector3 MagCheckAt = new Vector3(12f, 1.5f, -3.5f);
        private const float MagCheckRock = 4f;
        // The most the hand and mag turn from the reload's pose (degrees), and how much of the way to MagCheckAt they go
        private const float MagCheckMaxTurn = 35f, MagCheckReach = 0.55f;

        // The normal reload's stow: the tactical reload to the mag out in the left hand (frame StowOut), the hand and mag
        // carried down to the chest rig at StowAt (view space, inches: forward, left, up; well under the view), held a
        // moment while the mag goes in and a fresh one comes out, and brought back up to the empty reload's pose with the
        // new mag at the well (frame StowIn), where RELOAD IN goes on. Lengths in frames (30 fps)
        private const string ReloadStow = "peacekeeper_reload_stow";
        private const int StowOut = 22, StowIn = 30, StowDown = 12, StowHold = 8, StowUp = 14;
        private static readonly Vector3 StowAt = new Vector3(8f, 2.5f, -17f);
        // The most the hand and mag turn to stand the mag upright in the pouch (degrees)
        private const float StowMaxTurn = 60f;

        private static SrcAnim ReloadStowAnim(SrcAnim reload, SrcAnim empty)
        {
            int clip = reload.PartIndex("tag_clip"), bullet = reload.PartIndex("tag_bullet");
            if (reload.Frames.Count <= StowOut || empty.Frames.Count <= StowIn || clip < 0 || bullet < 0 || !reload.Parts.SequenceEqual(empty.Parts))
            {
                Debug.LogWarning("[Peacekeeper] Reload stow: the reloads don't fit (length, parts); the original's reload instead");
                return null;
            }
            SrcPose[] held = reload.Frames[StowOut], fresh = empty.Frames[StowIn];
            Vector3 upT = new Vector3(-0.15f, 0f, 1f).normalized;
            Vector3 fwdT = Vector3.ProjectOnPlane(new Vector3(1f, 0f, 0f), upT).normalized;
            SrcPose[] AtRig(SrcPose[] pose)
            {
                Vector3 top = V(pose[bullet].Pos);
                Vector3 up0 = V(pose[clip].AxisZ).normalized, fwd0 = V(pose[clip].AxisX).normalized;
                Quaternion full = Quaternion.LookRotation(upT, fwdT) * Quaternion.Inverse(Quaternion.LookRotation(up0, fwd0));
                float angle = Quaternion.Angle(Quaternion.identity, full);
                Quaternion turn = Quaternion.Slerp(Quaternion.identity, full, angle > StowMaxTurn ? StowMaxTurn / angle : 1f);
                return Carried(reload, pose, top, turn, StowAt);
            }
            SrcPose[] rigOld = AtRig(held), rigNew = AtRig(fresh);
            var frames = new List<SrcPose[]>();
            for (int f = 0; f <= StowOut; f++)
                frames.Add(reload.Frames[f]);
            for (int k = 1; k <= StowDown; k++)
                frames.Add(LerpFrame(held, rigOld, Mathf.SmoothStep(0f, 1f, k / (float)StowDown)));
            for (int k = 1; k <= StowHold; k++)
                frames.Add(LerpFrame(rigOld, rigNew, Mathf.SmoothStep(0f, 1f, k / (float)StowHold)));
            for (int k = 1; k <= StowUp; k++)
                frames.Add(LerpFrame(rigNew, fresh, Mathf.SmoothStep(0f, 1f, k / (float)StowUp)));
            Debug.Log($"[Peacekeeper] Reload stow: {frames.Count} frames, the mag carried {Vector3.Distance(V(held[bullet].Pos), StowAt) * InchToCm:0} cm down to the rig");
            return new SrcAnim { FrameRate = reload.FrameRate, Parts = reload.Parts, Frames = frames };
        }

        /// <summary>The stow's sounds: the original's mag out, then EFT's own pouch sounds as the mag goes in and the fresh one comes out.</summary>
        private static List<(int, string)> ReloadStowNotes(List<(int frame, string sound)> reloadNotes)
        {
            var notes = (reloadNotes ?? new List<(int, string)>()).Where(n => n.frame <= StowOut).ToList();
            notes.Add((StowOut + StowDown - 2, "PeacekeeperPouchIn"));
            notes.Add((StowOut + StowDown + StowHold - 1, "PeacekeeperPouchOut"));
            return notes;
        }

        // The inspect: keys of (frame, turn about view-space up, roll about the barrel, move in inches: forward, left, up),
        // eased between, about a point on the gun 6 inches ahead of tag_weapon. Both hands go with the gun (the arms follow
        // through the retarget's reach); the camera stays put
        private const string Inspect = "peacekeeper_inspect";
        private static readonly (int frame, float yaw, float roll, Vector3 move)[] InspectKeys =
        {
            (0, 0f, 0f, Vector3.zero),
            // The near side, the muzzle turned left. Pushed out and down (user, 2026-12-14: the gun came up into the
            // face and the left arm ran across the view at eye level); more roll shows the side instead
            (20, 22f, 46f, new Vector3(3f, 2f, -1f)),
            (46, 26f, 52f, new Vector3(3f, 2f, -0.8f)),
            // The far side (the port), the muzzle turned right so the right side faces the eye. In idle the stock's
            // butt sits about 2 inches from the eye (tag_weapon is 13.4 inches ahead, 3.4 right, 5.3 below it): on the
            // way over and back the gun is pushed forward and down, so the butt passes under the view, not through it,
            // and at the far side the butt is out of the view on the left
            // (user, 2026-12-14: the right forearm came within 14 cm of the eye at the far side and filled the screen):
            // less turn, more roll, and the gun kept further out and lower while it's there
            (58, -12f, 0f, new Vector3(9f, -0.5f, -2.5f)),
            (72, -42f, -34f, new Vector3(7f, -1.5f, -0.8f)),
            (94, -45f, -38f, new Vector3(7f, -1.5f, -0.6f)),
            (106, -12f, 0f, new Vector3(7f, -0.5f, -2f)),
            (118, 0f, 0f, Vector3.zero),
        };

        // The chamber check: the empty reload's end played backwards (the hand comes up to the charging handle), the bolt
        // eased back ChamberCheckPull of its travel (its pull is frames 64 to 67), held, let forward, and the end played
        // on to idle. While the bolt is back the gun is rolled to show the port. Frames of the reload, and lengths in frames (30 fps)
        private const string ChamberCheck = "peacekeeper_chambercheck";
        private const int BoltHome = 64, BoltBack = 67, AfterRelease = 72, ReloadEnd = 88;
        private const int CheckBlend = 6, CheckPull = 9, CheckHold = 30, CheckRelease = 6;
        private const float ChamberCheckPull = 0.5f;
        // How much of the way round to the eye the right side (the port) is rolled while the bolt is back
        private const float ChamberCheckRoll = 0.8f;

        private static SrcAnim InspectAnim(SrcAnim idle)
        {
            SrcPose[] rest = idle.Frames[0];
            // The gun's own part in the original's animations is tag_weapon (j_gun hangs under it)
            int gun = idle.PartIndex("tag_weapon"), camera = idle.PartIndex("tag_camera");
            if (gun < 0)
            {
                Debug.LogWarning("[Peacekeeper] Inspect: no tag_weapon in the idle; the first raise instead");
                return null;
            }
            Vector3 barrel = V(rest[gun].AxisX).normalized;
            Vector3 pivot = V(rest[gun].Pos) + barrel * 6f;
            var frames = new List<SrcPose[]>();
            for (int k = 0; k + 1 < InspectKeys.Length; k++)
            {
                var a = InspectKeys[k];
                var b = InspectKeys[k + 1];
                for (int f = a.frame; f < b.frame; f++)
                {
                    float t = Mathf.SmoothStep(0f, 1f, (f - a.frame) / (float)(b.frame - a.frame));
                    Quaternion turn = Quaternion.AngleAxis(Mathf.Lerp(a.yaw, b.yaw, t), Vector3.forward)
                        * Quaternion.AngleAxis(Mathf.Lerp(a.roll, b.roll, t), barrel);
                    frames.Add(Turned(rest, camera, pivot, turn, Vector3.Lerp(a.move, b.move, t)));
                }
            }
            frames.Add(rest);
            return new SrcAnim { FrameRate = idle.FrameRate, Parts = idle.Parts, Frames = frames };
        }

        /// <summary>A frame with every part but the camera turned rigidly about pivot, then moved.</summary>
        private static SrcPose[] Turned(SrcPose[] pose, int camera, Vector3 pivot, Quaternion turn, Vector3 move)
        {
            var frame = (SrcPose[])pose.Clone();
            for (int p = 0; p < pose.Length; p++)
            {
                if (p == camera)
                    continue;
                SrcPose q = pose[p];
                frame[p] = new SrcPose
                {
                    Pos = S(pivot + move + turn * (V(q.Pos) - pivot)),
                    AxisX = S(turn * V(q.AxisX)),
                    AxisY = S(turn * V(q.AxisY)),
                    AxisZ = S(turn * V(q.AxisZ)),
                };
            }
            return frame;
        }

        // The fire mode flick: (frame, roll about the barrel, turn about view up, move in inches), about the right hand
        private const string FireModeFlick = "peacekeeper_firemode";
        private static readonly (int frame, float roll, float yaw, Vector3 move)[] FireModeKeys =
        {
            (0, 0f, 0f, Vector3.zero),
            (7, 14f, -3f, new Vector3(0f, 0.3f, 0.4f)),
            (12, 16f, -3f, new Vector3(0f, 0.3f, 0.4f)),
            (21, 0f, 0f, Vector3.zero),
        };

        /// <summary>The gun, hands and all, rolled a little to the right and back about the grip: the thumb at the selector.</summary>
        private static SrcAnim FireModeAnim(SrcAnim idle)
        {
            SrcPose[] rest = idle.Frames[0];
            int gun = idle.PartIndex("tag_weapon"), camera = idle.PartIndex("tag_camera");
            if (gun < 0)
                return null;
            Vector3 barrel = V(rest[gun].AxisX).normalized;
            Vector3 pivot = V(rest[gun].Pos);
            var frames = new List<SrcPose[]>();
            for (int k = 0; k + 1 < FireModeKeys.Length; k++)
            {
                var a = FireModeKeys[k];
                var b = FireModeKeys[k + 1];
                for (int f = a.frame; f < b.frame; f++)
                {
                    float t = Mathf.SmoothStep(0f, 1f, (f - a.frame) / (float)(b.frame - a.frame));
                    Quaternion turn = Quaternion.AngleAxis(Mathf.Lerp(a.yaw, b.yaw, t), Vector3.forward)
                        * Quaternion.AngleAxis(Mathf.Lerp(a.roll, b.roll, t), barrel);
                    frames.Add(Turned(rest, camera, pivot, turn, Vector3.Lerp(a.move, b.move, t)));
                }
            }
            frames.Add(rest);
            return new SrcAnim { FrameRate = idle.FrameRate, Parts = idle.Parts, Frames = frames };
        }

        private static SrcAnim ChamberCheckAnim(SrcAnim reload)
        {
            if (reload.Frames.Count <= ReloadEnd)
            {
                Debug.LogWarning("[Peacekeeper] Chamber check: the empty reload is too short; none");
                return null;
            }
            List<SrcPose[]> f = reload.Frames;
            SrcPose[] Pulled(float t) => LerpFrame(f[BoltHome], f[BoltBack], t);
            var frames = new List<SrcPose[]>();
            for (int k = ReloadEnd; k >= AfterRelease; k--)
                frames.Add(f[k]);
            for (int k = 1; k <= CheckBlend; k++)
                frames.Add(LerpFrame(f[AfterRelease], f[BoltHome], Mathf.SmoothStep(0f, 1f, k / (float)CheckBlend)));
            for (int k = 1; k <= CheckPull; k++)
                frames.Add(Pulled(ChamberCheckPull * Mathf.SmoothStep(0f, 1f, k / (float)CheckPull)));
            for (int k = 0; k < CheckHold; k++)
                frames.Add(Pulled(ChamberCheckPull));
            for (int k = 1; k <= CheckRelease; k++)
                frames.Add(Pulled(ChamberCheckPull * (1f - Mathf.SmoothStep(0f, 1f, k / (float)CheckRelease))));
            for (int k = 1; k <= CheckBlend; k++)
                frames.Add(LerpFrame(f[BoltHome], f[AfterRelease], Mathf.SmoothStep(0f, 1f, k / (float)CheckBlend)));
            for (int k = AfterRelease + 1; k <= ReloadEnd; k++)
                frames.Add(f[k]);

            // The reload's pull is done on the gun's left side, the port is on its right: while the bolt is back the
            // whole gun, hands and all, rolls about its barrel to bring the right side round to the eye
            int gun = reload.PartIndex("tag_weapon"), camera = reload.PartIndex("tag_camera");
            if (gun >= 0)
            {
                SrcPose[] held = Pulled(ChamberCheckPull);
                Vector3 barrel = V(held[gun].AxisX).normalized;
                Vector3 pivot = V(held[gun].Pos) + barrel * 4f;
                Vector3 eye = camera >= 0 ? V(held[camera].Pos) : Vector3.zero;
                Vector3 right = Vector3.ProjectOnPlane(-V(held[gun].AxisY), barrel);
                Vector3 toEye = Vector3.ProjectOnPlane(eye - pivot, barrel);
                float roll = Mathf.Clamp(Vector3.SignedAngle(right, toEye, barrel) * ChamberCheckRoll, -120f, 120f);
                Debug.Log($"[Peacekeeper] Chamber check: the gun rolls {roll:0} degrees to show the port");
                int start = ReloadEnd - AfterRelease + 1, held0 = start + CheckBlend + CheckPull, out0 = held0 + CheckHold;
                for (int i = start; i < out0 + CheckRelease + CheckBlend && i < frames.Count; i++)
                {
                    float w = i < held0 ? (i - start + 1) / (float)(CheckBlend + CheckPull)
                        : i < out0 ? 1f
                        : 1f - (i - out0 + 1) / (float)(CheckRelease + CheckBlend);
                    w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(w));
                    frames[i] = Turned(frames[i], camera, pivot, Quaternion.AngleAxis(roll * w, barrel), Vector3.zero);
                }
            }
            return new SrcAnim { FrameRate = reload.FrameRate, Parts = reload.Parts, Frames = frames };
        }

        /// <summary>The chamber check's sounds: the bolt back as it starts to move, forward as it's let go.</summary>
        private static List<(int, string)> ChamberCheckNotes()
        {
            int pull = (ReloadEnd - AfterRelease + 1) + CheckBlend;
            return new List<(int, string)> { (pull, "PeacekeeperBoltLock"), (pull + CheckPull + CheckHold, "PeacekeeperBoltRelease") };
        }

        private static Vector3 V(SrcVec v) => new Vector3(v.X, v.Y, v.Z);
        private static SrcVec S(Vector3 v) => new SrcVec { X = v.x, Y = v.y, Z = v.z };

        /// <summary>The left hand's parts and the magazine's (they move together).</summary>
        private static bool CarriedPart(string name) =>
            name == "tag_clip" || name == "tag_bullet" || name == "tag_weapon_left" || name.StartsWith("j_wrist_le") && !name.StartsWith("j_wristtwist")
            || name.Contains("_le_") || name.EndsWith("base_le") || name == "j_wristcrease_le";

        /// <summary>A frame with the hand and mag turned by <paramref name="turn"/> about the mag's top and moved to <paramref name="to"/>.</summary>
        private static SrcPose[] Carried(SrcAnim anim, SrcPose[] frame, Vector3 from, Quaternion turn, Vector3 to)
        {
            var moved = (SrcPose[])frame.Clone();
            for (int p = 0; p < anim.Parts.Count; p++)
            {
                if (!CarriedPart(anim.Parts[p]))
                    continue;
                SrcPose q = frame[p];
                moved[p] = new SrcPose
                {
                    Pos = S(to + turn * (V(q.Pos) - from)),
                    AxisX = S(turn * V(q.AxisX)),
                    AxisY = S(turn * V(q.AxisY)),
                    AxisZ = S(turn * V(q.AxisZ)),
                };
            }
            return moved;
        }

        private static SrcAnim MagCheckAnim(SrcAnim reload)
        {
            int at = Math.Min(MagCheckFrom, reload.Frames.Count - 1);
            SrcPose[] held = reload.Frames[at];
            int clip = reload.PartIndex("tag_clip"), bullet = reload.PartIndex("tag_bullet");
            var frames = new List<SrcPose[]>();
            for (int f = 0; f <= at; f++)
                frames.Add(reload.Frames[f]);
            if (clip < 0 || bullet < 0)
            {
                Debug.LogWarning("[Peacekeeper] Mag check: no tag_clip / tag_bullet in the reload; a plain out and in");
                for (int f = at - 1; f >= 0; f--)
                    frames.Add(reload.Frames[f]);
                return new SrcAnim { FrameRate = reload.FrameRate, Parts = reload.Parts, Frames = frames };
            }
            // The mag as it is (its top: the round under the feed lips), and as it should be: its top facing the eyes,
            // tipped up a little so they see down into it, its front (where the rounds point) off to the right
            Vector3 top = V(held[bullet].Pos);
            Vector3 up0 = V(held[clip].AxisZ).normalized, fwd0 = V(held[clip].AxisX).normalized;
            Vector3 upT = (-MagCheckAt.normalized + new Vector3(0f, 0f, 0.25f)).normalized;
            Vector3 fwdT = Vector3.ProjectOnPlane(new Vector3(0.2f, -1f, 0.1f), upT).normalized;
            // Turn taking (fwd0, up0) onto (fwdT, upT)
            Quaternion now = Quaternion.LookRotation(up0, fwd0), want = Quaternion.LookRotation(upT, fwdT);
            Quaternion full = want * Quaternion.Inverse(now);
            // Only part of that turn, and only part of the way over: the whole turn twisted the wrist and arm far past
            // what a hand does (user, 2026-11-16: "warps the hand way too much")
            float fullAngle = Quaternion.Angle(Quaternion.identity, full);
            Quaternion turn = Quaternion.Slerp(Quaternion.identity, full, fullAngle > MagCheckMaxTurn ? MagCheckMaxTurn / fullAngle : 1f);
            Vector3 to = Vector3.Lerp(top, MagCheckAt, MagCheckReach);
            Debug.Log($"[Peacekeeper] Mag check: full turn {fullAngle:0} deg, used {Quaternion.Angle(Quaternion.identity, turn):0}; carried {Vector3.Distance(top, to):0.0} of {Vector3.Distance(top, MagCheckAt):0.0} in");
            SrcPose[] Pose(float rock) => Carried(reload, held, top, Quaternion.AngleAxis(rock, fwdT) * turn, to);
            // Carried there, smoothly (SmoothStep: no sudden stop), held rocking, carried back
            for (int k = 1; k <= MagCheckCarry; k++)
                frames.Add(LerpFrame(held, Pose(0f), Mathf.SmoothStep(0f, 1f, k / (float)MagCheckCarry)));
            for (int k = 0; k < MagCheckHold; k++)
                frames.Add(Pose(MagCheckRock * Mathf.Sin(2f * Mathf.PI * k / MagCheckHold)));
            for (int k = MagCheckCarry - 1; k >= 0; k--)
                frames.Add(LerpFrame(held, Pose(0f), Mathf.SmoothStep(0f, 1f, k / (float)MagCheckCarry)));
            for (int f = at - 1; f >= 0; f--)
                frames.Add(reload.Frames[f]);
            return new SrcAnim { FrameRate = reload.FrameRate, Parts = reload.Parts, Frames = frames };
        }

        /// <summary>Where the mag check's out and in sounds fall (frames): out as the reload has it, in as it re-seats.</summary>
        private static List<(int, string)> MagCheckNotes()
        {
            int at = MagCheckFrom;
            int backAt = at + 1 + MagCheckCarry * 2 + MagCheckHold;
            return new List<(int, string)> { (MagCheckOut, "PeacekeeperMagOut"), (backAt + (at - 1 - MagCheckOut), "PeacekeeperMagIn") };
        }

        /// <summary>
        /// How much of the original's shot kick is kept (1 = all) and how many smoothing passes spread its snap. The
        /// Peacekeeper keeps half its kick (the Mark II's lesson, user 2026-11-15: the original's kick reads as too much in EFT).
        /// </summary>
        private const float KickScale = 0.3f; // 0.5 still too much (user, 2026-11-15)
        private const int KickSmoothPasses = 2;

        /// <summary>
        /// The shot softened: each pass averages every frame with its neighbours (the one-frame snap spread over about
        /// three), then every frame is pulled towards the first (the whole kick smaller). Arms and gun move together, so
        /// the hands stay on it; the moving parts (fins, flaps, bolt) keep their own motion.
        /// </summary>
        private static SrcAnim Softened(SrcAnim anim, float scale, int passes)
        {
            var frames = anim.Frames.Select(f => (SrcPose[])f.Clone()).ToList();
            for (int pass = 0; pass < passes; pass++)
            {
                var next = new List<SrcPose[]>(frames.Count) { frames[0] };
                for (int k = 1; k < frames.Count - 1; k++)
                    next.Add(LerpFrame(frames[k], LerpFrame(frames[k - 1], frames[k + 1], 0.5f), 0.5f));
                if (frames.Count > 1)
                    next.Add(frames[frames.Count - 1]);
                frames = next;
            }
            SrcPose[] rest = frames[0];
            frames = frames.Select(f => LerpFrame(rest, f, scale)).ToList();
            // The gun's own moving parts: their rest pose comes from the gun, which the kick no longer moves as much,
            // so they're left to the retarget's model pose
            return new SrcAnim { FrameRate = anim.FrameRate, Parts = anim.Parts, Frames = frames };
        }

        private static SrcPose[] LerpFrame(SrcPose[] a, SrcPose[] b, float t)
        {
            var result = new SrcPose[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                Quaternion qa = Rot(a[i]), qb = Rot(b[i]), q = Quaternion.Slerp(qa, qb, t);
                Vector3 pa = new Vector3(a[i].Pos.X, a[i].Pos.Y, a[i].Pos.Z), pb = new Vector3(b[i].Pos.X, b[i].Pos.Y, b[i].Pos.Z);
                Vector3 pos = Vector3.Lerp(pa, pb, t), x = q * Vector3.right, y = q * Vector3.up, z = q * Vector3.forward;
                result[i] = new SrcPose
                {
                    Pos = new SrcVec { X = pos.x, Y = pos.y, Z = pos.z },
                    AxisX = new SrcVec { X = x.x, Y = x.y, Z = x.z },
                    AxisY = new SrcVec { X = y.x, Y = y.y, Z = y.z },
                    AxisZ = new SrcVec { X = z.x, Y = z.y, Z = z.z },
                };
            }
            return result;
        }

        private static Quaternion Rot(SrcPose p) =>
            Quaternion.LookRotation(new Vector3(p.AxisZ.X, p.AxisZ.Y, p.AxisZ.Z), new Vector3(p.AxisY.X, p.AxisY.Y, p.AxisY.Z));

        private static readonly Dictionary<string, float> StateSpeeds = new Dictionary<string, float>
        {
            // The original's 7-frame shot at 652 a minute (0.092 s), with the same allowance for EFT's hand-over as the MP40's
            ["FIRE"] = 2.6f,
        };

        /// <summary>
        /// Frames over which a state's clip eases in from / out to the exact idle pose, where it starts or ends away
        /// from it (the reload, the draws), so states hand over without a hitch.
        /// </summary>
        private static readonly Dictionary<string, (int easeIn, int easeOut)> Ease = new Dictionary<string, (int, int)>
        {
            ["RELOAD START"] = (6, 0),
            ["RELOAD OUT ALL"] = (6, 0),
            ["RELOAD END"] = (0, 10),
            ["RELOAD CHARGE END"] = (0, 10),
            ["OUT TO IDLE"] = (0, 8),
            ["OUT TO IDLE ARM"] = (0, 10),
            ["CLOSE INVENTORY"] = (0, 8),
            ["HANDS IN"] = (0, 8),
        };

        /// <summary>
        /// The original's sound notes ("sndnt#alias") and the sound each plays: (our event, clip). States playing a range of an
        /// animation with notes get exactly those sounds instead of the Saiga's.
        /// </summary>
        private static readonly Dictionary<string, (string sound, string clip)> SoundAliases = new Dictionary<string, (string, string)>
        {
            ["fly_pk_bolt_back"] = ("PeacekeeperBoltLock", "fly_pk_bolt_back"),
            ["fly_pk_bolt_release"] = ("PeacekeeperBoltRelease", "fly_pk_bolt_release"),
            ["fly_pk_mag_out"] = ("PeacekeeperMagOut", "fly_pk_mag_out"),
            ["fly_pk_mag_in"] = ("PeacekeeperMagIn", "fly_pk_mag_in"),
        };

        /// <summary>Sounds the original's notes don't have.</summary>
        private static readonly Dictionary<string, (int frame, string sound, string clip)[]> ExtraNotes = new Dictionary<string, (int, string, string)[]>();

        /// <summary>Sound notes per animation, read from the animations as they load (frame, our sound event).</summary>
        private static readonly Dictionary<string, List<(int frame, string sound)>> Notetracks = new Dictionary<string, List<(int, string)>>();

        /// <summary>Our sound events and their clips (event name "Snd" + sound).</summary>
        private static Dictionary<string, string> NotetrackClips => SoundAliases.Values
            .Select(a => new KeyValuePair<string, string>(a.sound, a.clip))
            .Concat(ExtraNotes.Values.SelectMany(n => n).Select(n => new KeyValuePair<string, string>(n.sound, n.clip)))
            .Concat(new[]
            {
                // Not an animation note: the original's Pack-a-Punched shot, played by the client mod on an upgraded gun
                new KeyValuePair<string, string>("PeacekeeperPapShot", "peacekeeper_pap_shot"),
                // The plain shot and the tail, played by the client mod (PeacekeeperShotSound) from its own audio sources;
                // EFT's shot bank is silent (its weapon sound player muffled and cut them)
                new KeyValuePair<string, string>("PeacekeeperShot", "peacekeeper_shot"),
                new KeyValuePair<string, string>("PeacekeeperTail", "peacekeeper_tail"),
                // The normal reload's rig: EFT's own pouch sounds (exported from its generic weapon foley, 2026-12-14)
                new KeyValuePair<string, string>("PeacekeeperPouchIn", "eft_mag_pouch_in"),
                new KeyValuePair<string, string>("PeacekeeperPouchOut", "eft_mag_pouch_out"),
            })
            .GroupBy(kv => kv.Key).Select(g => g.First())
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        /// <summary>
        /// Every way into OUT TO IDLE (the plain pullout) gets a twin into OUT TO IDLE ARM (the first raise) that only
        /// runs while the PeacekeeperBootUp bool is set (PeacekeeperBootUp sets it as a draw starts); the plain one only without it.
        /// </summary>
        private static void AddBootUpChoice(AnimatorController controller)
        {
            const string param = "PeacekeeperBootUp";
            if (!controller.parameters.Any(p => p.name == param))
                controller.AddParameter(param, AnimatorControllerParameterType.Bool);
            int twins = 0;
            foreach (AnimatorControllerLayer layer in controller.layers)
            {
                AnimatorStateMachine sm = layer.stateMachine;
                AnimatorState plain = sm.states.Select(c => c.state).FirstOrDefault(st => st.name == "OUT TO IDLE");
                AnimatorState boot = sm.states.Select(c => c.state).FirstOrDefault(st => st.name == "OUT TO IDLE ARM");
                if (plain == null || boot == null)
                    continue;
                foreach (ChildAnimatorState from in sm.states)
                    foreach (AnimatorStateTransition t in from.state.transitions.Where(t => t.destinationState == plain).ToArray())
                    {
                        Twin(t, from.state.AddTransition(boot), param);
                        twins++;
                    }
                foreach (AnimatorStateTransition t in sm.anyStateTransitions.Where(t => t.destinationState == plain).ToArray())
                {
                    Twin(t, sm.AddAnyStateTransition(boot), param);
                    twins++;
                }
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Peacekeeper] First raise draw: {twins} way(s) into OUT TO IDLE twinned to OUT TO IDLE ARM on {param}");
        }

        private static void Twin(AnimatorStateTransition t, AnimatorStateTransition copy, string param)
        {
            copy.hasExitTime = t.hasExitTime;
            copy.exitTime = t.exitTime;
            copy.duration = t.duration;
            copy.offset = t.offset;
            copy.hasFixedDuration = t.hasFixedDuration;
            copy.interruptionSource = t.interruptionSource;
            copy.orderedInterruption = t.orderedInterruption;
            copy.canTransitionToSelf = t.canTransitionToSelf;
            foreach (AnimatorCondition c in t.conditions)
                copy.AddCondition(c.mode, c.threshold, c.parameter);
            copy.AddCondition(AnimatorConditionMode.If, 0f, param);
            t.AddCondition(AnimatorConditionMode.IfNot, 0f, param);
        }

        // A state can leave before its clip ends (EFT's transitions use exit times), so late notes are pulled in
        private const float LatestNote = 0.88f;

        private static Dictionary<string, List<(float, string)>> StateSounds(Dictionary<string, (string anim, int first, int last, bool loop)> map,
            Dictionary<string, int> lastFrame)
        {
            var result = new Dictionary<string, List<(float, string)>>
            {
                // The plain pullout plays no draw sound (the base gun's SndDraw is the first raise's): only the first
                // raise has its own
                ["OUT TO IDLE"] = new List<(float, string)>(),
            };
            foreach (var (state, (anim, first, last, _)) in map)
            {
                if (!Notetracks.TryGetValue(anim, out var notes))
                    continue;
                int span = Math.Max(1, last - first);
                // An empty list still replaces the Saiga's sounds: only the original's own play during the reload. A note on
                // the frame where one piece hands over to the next belongs to the next (it played in both)
                int end = lastFrame[anim];
                result[state] = notes.Where(n => n.frame >= first && (n.frame < last || last == end))
                    .Select(n => (Mathf.Min(LatestNote, (n.frame - first) / (float)span), n.sound)).ToList();
            }
            return result;
        }

        /// <summary>
        /// State pairs that play one the original animation in consecutive pieces (the reload's start, out, in and end): the
        /// next piece starts where the last one stopped, so the hand-over must be instant and at the very end. The
        /// Saiga's exit times and crossfades, tuned to its own clips, made the reload stall and jump.
        /// </summary>
        private static HashSet<(string from, string to)> Contiguous(Dictionary<string, (string anim, int first, int last, bool loop)> map)
        {
            var pairs = new HashSet<(string, string)>();
            foreach (var (from, a) in map)
                foreach (var (to, b) in map)
                    if (from != to && SameTiming(a.anim, b.anim) && a.last == b.first && a.last > a.first)
                        pairs.Add((from, to));
            // The stow ends on the empty reload's frame StowIn, where RELOAD IN starts
            if (map.TryGetValue("RELOAD OUT", out var stow) && stow.anim == ReloadStow && map.TryGetValue("RELOAD IN", out var seat)
                && seat.anim == Anims + "reload_empty" && seat.first == StowIn)
                pairs.Add(("RELOAD OUT", "RELOAD IN"));
            return pairs;
        }

        /// <summary>One animation, or the tactical and empty reloads, which match frame for frame up to the new magazine
        /// seated (52): RELOAD IN plays the empty one's piece, RELOAD END the tactical one's when a round is chambered.</summary>
        private static bool SameTiming(string a, string b) =>
            a == b || (a == Anims + "reload" || a == Anims + "reload_empty") && (b == Anims + "reload" || b == Anims + "reload_empty");

        [MenuItem("Peacekeeper/1. Import Peacekeeper")]
        public static void ImportAll()
        {
            // Clips are named after their animation and range: drop earlier imports' so none linger in the project
            AssetDatabase.DeleteAsset(PeacekeeperPaths.Clips);
            PeacekeeperPaths.EnsureDirs();
            var warnings = new List<string>();

            // The original's HD Peacekeeper; the original's arms rig (same bone names) gives the hierarchy above the arms
            SrcModel gun = PeacekeeperClassic.LoadModel();
            ComputeParts(gun);
            SrcModel bind = SrcModel.Load(Path.Combine(PeacekeeperPaths.ModelDir, PeacekeeperPaths.ArmsRig));
            Debug.Log($"[Peacekeeper] Gun model: {gun.Bones.Count} bones, {gun.Vertices.Count} verts, {gun.Faces.Count} faces, {gun.Materials.Count} materials");

            Dictionary<string, AudioClip> sounds = ImportSounds();

            var rig = new Dictionary<string, Transform>();
            GameObject root = PeacekeeperRig.Build(PeacekeeperPaths.WeaponName, rig);
            try
            {
                Transform weapon = rig["weapon"];
                // The gun model's root (j_gun) faces the way the original's identity pose does in prefab space: forward +Z, up +Y
                var jgun = new GameObject("j_gun").transform;
                jgun.SetParent(weapon, false);
                jgun.gameObject.layer = weapon.gameObject.layer;
                Quaternion jgunLocal = Quaternion.Inverse(weapon.rotation) * PeacekeeperSpace.Rot(gun.Bones[0].Rest);
                jgun.localRotation = jgunLocal;
                Dictionary<string, Transform> gunBones = BuildGunSkeleton(gun, jgun);

                var materials = new Dictionary<int, Material>();
                for (int m = 0; m < gun.Materials.Count; m++)
                    materials[m] = BuildMaterial(gun.Materials[m], false);
                BuildGunMeshes(gun, gunBones, materials);
                AddMuzzleMarkers(gun, gunBones);

                var anims = new Dictionary<string, SrcAnim>();
                Notetracks.Clear();
                SrcAnim Anim(string n)
                {
                    if (anims.TryGetValue(n, out SrcAnim a))
                        return a;
                    a = anims[n] = PeacekeeperClassic.LoadAnim(n, gun, bind, out var notes);
                    var noteSounds = new List<(int, string)>();
                    foreach (var (frame, note) in notes.Where(x => x.note.StartsWith("sndnt#")))
                    {
                        string alias = note.Substring("sndnt#".Length);
                        if (SoundAliases.TryGetValue(alias, out var s))
                            noteSounds.Add((frame, s.sound));
                        else
                            warnings.Add($"{n}: no sound for note {alias} at frame {frame}");
                    }
                    if (ExtraNotes.TryGetValue(n, out var extra))
                        noteSounds.AddRange(extra.Select(x => (x.frame, x.sound)));
                    if (noteSounds.Count > 0)
                        Notetracks[n] = noteSounds;
                    return a;
                }

                anims[FireSoft] = Softened(Anim(Anims + "fire"), KickScale, KickSmoothPasses);
                anims[MagCheck] = MagCheckAnim(Anim(Anims + "reload"));
                anims[ReloadStow] = ReloadStowAnim(Anim(Anims + "reload"), Anim(Anims + "reload_empty")) ?? Anim(Anims + "reload_empty");
                Notetracks[ReloadStow] = ReloadStowNotes(Notetracks.TryGetValue(Anims + "reload", out var reloadNotes) ? reloadNotes : null);
                Notetracks[MagCheck] = MagCheckNotes();
                anims[Inspect] = InspectAnim(Anim(Anims + "idle")) ?? Anim(Anims + "first_raise");
                anims[ChamberCheck] = ChamberCheckAnim(Anim(Anims + "reload_empty")) ?? Anim(Anims + "idle");
                anims[FireModeFlick] = FireModeAnim(Anim(Anims + "idle")) ?? Anim(Anims + "idle");
                {
                    // RELOAD IN (empty reload) hands over to RELOAD END (tactical reload) at frame 52: how far apart they are
                    SrcAnim tactical = Anim(Anims + "reload"), empty = Anim(Anims + "reload_empty");
                    float gap = 0f;
                    string worst = "";
                    foreach (string part in new[] { "tag_weapon", "tag_clip", "j_wrist_le", "j_wrist_ri", "j_elbow_le", "j_elbow_ri" })
                    {
                        int i = tactical.PartIndex(part), j = empty.PartIndex(part);
                        if (i < 0 || j < 0 || tactical.Frames.Count <= 52 || empty.Frames.Count <= 52)
                            continue;
                        float d = (V(tactical.Frames[52][i].Pos) - V(empty.Frames[52][j].Pos)).magnitude * InchToCm;
                        if (d > gap) { gap = d; worst = part; }
                    }
                    Debug.Log($"[Peacekeeper] Reload hand-over at frame 52: tactical and empty reloads differ by {gap:F2} cm at most ({worst})");
                }
                Notetracks[ChamberCheck] = ChamberCheckNotes();
                var retarget = new PeacekeeperRetarget(root.transform, rig, gun, gunBones, jgunLocal, bind, Anim(Anims + "idle"));
                Debug.Log($"[Peacekeeper] View space offset: {retarget.Offset}, shoulders moved {retarget.ShoulderShifts}");
                retarget.PlaceMarkers(Anim(Anims + "idle"), null);

                // One clip per distinct (animation, range)
                var clips = new Dictionary<string, AnimationClip>();
                var handsClips = new Dictionary<string, AnimationClip>();
                foreach (var (state, (anim, first, last, loop)) in HandsMap)
                {
                    SrcAnim a = Anim(anim);
                    int f0 = Math.Min(first, a.Frames.Count - 1), f1 = Math.Min(last, a.Frames.Count - 1);
                    Ease.TryGetValue(state, out var ease);
                    string key = $"{anim.Replace(Anims, "peacekeeper_")}_{f0}_{f1}" + (ease.easeIn + ease.easeOut > 0 ? $"_e{ease.easeIn}_{ease.easeOut}" : "");
                    if (!clips.TryGetValue(key, out AnimationClip clip))
                    {
                        var clipWarnings = new List<string>();
                        // The shot keeps the original's own kick (its fins and flaps snap with it)
                        clip = retarget.BakeClip(key, a, f0, f1, loop, clipWarnings, kick: false,
                            easeIn: ease.easeIn, easeOut: ease.easeOut);
                        string clipPath = $"{PeacekeeperPaths.Clips}/{key}.anim";
                        AssetDatabase.DeleteAsset(clipPath);
                        AssetDatabase.CreateAsset(clip, clipPath);
                        clips[key] = clip;
                        if (clipWarnings.Count > 0)
                            warnings.Add($"{key}: {clipWarnings.Count} frame(s) out of reach, first: {clipWarnings[0]}");
                    }
                    handsClips[state] = clip;
                }
                AnimationClip idle = handsClips["IDLE"];
                Debug.Log($"[Peacekeeper] Baked {clips.Count} clips for {handsClips.Count} Hands states");

                // HandsMap's "999" (to the end) is resolved per animation for the notetrack spans
                var resolved = HandsMap.ToDictionary(kv => kv.Key, kv => (kv.Value.anim, Math.Min(kv.Value.first, Anim(kv.Value.anim).Frames.Count - 1),
                    Math.Min(kv.Value.last, Anim(kv.Value.anim).Frames.Count - 1), kv.Value.loop));
                AnimatorController controller = PeacekeeperController.Build(ControllerPath, root.transform, handsClips, idle,
                    StateSounds(resolved, anims.ToDictionary(kv => kv.Key, kv => kv.Value.Frames.Count - 1)), Contiguous(resolved), StateSpeeds);
                AddBootUpChoice(controller);
                AddGunCollider(weapon, jgun);
                if (!rig.ContainsKey("fireport"))
                    warnings.Add("no fireport in the rig: the gun can't fire");

                // The clip is part of the gun model (the original animates it through every reload), so the magazine
                // item EFT hangs in the magazine slots, and the round it shows in the chamber, stay out of sight. The
                // slots still ride the clip's bones.
                foreach (string slot in new[] { "mod_magazine", "mod_magazine_new", "patron_in_weapon" })
                {
                    if (rig.TryGetValue(slot, out Transform t))
                        t.localScale = Vector3.one * 0.001f;
                }
                AddPartSlots(rig);

                // Rest pose for the prefab (inventory icons, and before the Animator runs): the idle
                retarget.ApplyFrame(Anim(Anims + "idle"), 0);
                PlacePartSlots(root.transform, rig);
                AddForegripPose(root.transform, rig);

                var animator = root.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var links = root.AddComponent<TransformLinks>();
                CopyFields(links, ComponentFields("TransformLinks", "_10_12g.generated"), r => ResolveInRig(r, root.transform));
                links.Self = root.transform;

                AssetDatabase.DeleteAsset(WeaponPrefabPath);
                GameObject weaponPrefab = PrefabUtility.SaveAsPrefabAsset(root, WeaponPrefabPath);
                BuildContainer(weaponPrefab, controller, sounds);
                BuildMag(gun, materials, MagPrefabPath);
                BuildPartPrefabs(gun, materials);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
            foreach (string w in warnings)
                Debug.LogWarning("[Peacekeeper] " + w);
            AssetDatabase.SaveAssets();
            Debug.Log("[Peacekeeper] Import done");
        }

        // ---------- Gun model ----------

        private static Dictionary<string, Transform> BuildGunSkeleton(SrcModel gun, Transform jgun)
        {
            var bones = new Dictionary<string, Transform> { [gun.Bones[0].Name] = jgun };
            Quaternion[] world = gun.Bones.Select(b => PeacekeeperSpace.Rot(b.Rest)).ToArray();
            Vector3[] pos = gun.Bones.Select(b => PeacekeeperSpace.Pos(b.Rest.Pos)).ToArray();
            for (int i = 1; i < gun.Bones.Count; i++)
            {
                SrcBone b = gun.Bones[i];
                var t = new GameObject(b.Name).transform;
                t.SetParent(bones[gun.Bones[b.Parent].Name], false);
                t.gameObject.layer = jgun.gameObject.layer;
                Quaternion parentRot = world[b.Parent];
                t.localPosition = Quaternion.Inverse(parentRot) * (pos[i] - pos[b.Parent]);
                t.localRotation = Quaternion.Inverse(parentRot) * world[i];
                bones[b.Name] = t;
            }
            return bones;
        }

        /// <summary>The model is rigid (one bone per vertex): a plain mesh per bone, no skinning.</summary>
        private static void BuildGunMeshes(SrcModel gun, Dictionary<string, Transform> bones, Dictionary<int, Material> materials)
        {
            int used = gun.BoneIndex(UsedBatteries);
            Dictionary<int, Texture2D> reveals = BuildMetalMaterials(gun, materials);
            try
            {
                // The well's bottom and the mag top's floor cut open, a dark lining behind each (see IsCut)
                int clipBone = gun.BoneIndex(ClipBone);
                if (clipBone >= 0)
                {
                    int wellBone = gun.Bones[clipBone].Parent;
                    if (wellBone >= 0 && bones.TryGetValue(gun.Bones[wellBone].Name, out Transform wellParent))
                        AddLining(gun, true, wellBone, wellParent, $"{PeacekeeperPaths.WeaponName}_well_inside");
                    if (bones.TryGetValue(ClipBone, out Transform clipParent))
                    {
                        AddLining(gun, false, clipBone, clipParent, $"{PeacekeeperPaths.WeaponName}_mag_inside");
                        AddMagInside(gun, clipBone, clipParent, $"{PeacekeeperPaths.WeaponName}_mag_hollow");
                    }
                }
                BuildPort(gun, bones);
                AddRailMarker(gun, bones);
                foreach (var group in gun.Faces.Where(f => !IsCut(gun, f) && !IsPortCover(gun, f) && !IsMagInnerWall(gun, f))
                             .GroupBy(f => (bone: FaceBone(gun, f), part: PartOf(f))).Where(g => g.Key.bone != used))
                {
                    int bone = group.Key.bone;
                    string boneName = gun.Bones[bone].Name;
                    // A switchable part's objects are named weapon_peacekeeper_part_<part>@<bone>_...: the client shows each
                    // by the attachments fitted (PeacekeeperParts)
                    string label = group.Key.part == null ? boneName : $"{PartTag}{group.Key.part}@{boneName}";
                    string assetLabel = label.Replace('@', '_');
                    Mesh mesh = BuildMesh(gun, group.ToList(), bone, $"{PeacekeeperPaths.WeaponName}_{assetLabel}", out List<int> mats);
                    if (mesh == null)
                        continue;
                    var go = new GameObject($"{PeacekeeperPaths.WeaponName}_{label}_LOD0");
                    go.layer = bones[boneName].gameObject.layer;
                    go.transform.SetParent(bones[boneName], false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterials = mats.Select(m => materials[m]).ToArray();
                    // The attachments start off: the bare gun is the plain one
                    bool attachment = group.Key.part != null && group.Key.part.StartsWith("att_");
                    go.SetActive(!attachment);

                    // The bare metal over it, cut out to the pixel (see BuildMetalMaterials)
                    List<SrcFace> metal = group.Where(f => reveals.TryGetValue(f.Material, out Texture2D r) && TouchesMetal(f, r))
                        .Select(f => new SrcFace { Object = f.Object, Material = MetalMaterialBase + f.Material, Corners = f.Corners }).ToList();
                    if (metal.Count == 0)
                        continue;
                    Mesh metalMesh = BuildMesh(gun, metal, bone, $"{PeacekeeperPaths.WeaponName}_{assetLabel}_metal", out List<int> metalMats);
                    if (metalMesh == null)
                        continue;
                    var over = new GameObject($"{PeacekeeperPaths.WeaponName}_{label}_metal_LOD0");
                    over.layer = go.layer;
                    over.transform.SetParent(bones[boneName], false);
                    over.AddComponent<MeshFilter>().sharedMesh = metalMesh;
                    var renderer = over.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = metalMats.Select(m => materials[m]).ToArray();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    over.SetActive(!attachment);
                }
            }
            finally
            {
                foreach (Texture2D t in reveals.Values)
                    Object.DestroyImmediate(t);
            }
        }

        /// <summary>
        /// A box around the gun, switched off like the vanilla guns' (the game turns it on when the gun is dropped).
        /// Left on, it pushes against the player's own body while held: the slide across the floor.
        /// </summary>
        private static void AddGunCollider(Transform weapon, Transform jgun)
        {
            var bounds = new Bounds();
            bool first = true;
            foreach (MeshFilter mf in jgun.GetComponentsInChildren<MeshFilter>())
            {
                foreach (Vector3 v in mf.sharedMesh.vertices)
                {
                    Vector3 p = weapon.InverseTransformPoint(mf.transform.TransformPoint(v));
                    if (first) { bounds = new Bounds(p, Vector3.zero); first = false; }
                    else bounds.Encapsulate(p);
                }
            }
            var go = new GameObject($"{PeacekeeperPaths.WeaponName}_collider");
            go.layer = weapon.gameObject.layer;
            go.transform.SetParent(weapon, false);
            var box = go.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;
            box.enabled = false;
        }

        /// <summary>
        /// Render queue that keeps Pack-a-Punch's camo off a material: PaP doesn't paint anything from the alpha-test
        /// queue up. Still drawn as solid. Used for the glowing power cells.
        /// </summary>
        private const int KeepLookQueue = 2450;

        private static int FaceBone(SrcModel gun, SrcFace f)
        {
            var votes = f.Corners.Select(c => gun.Vertices[c.Vertex].Weights.OrderByDescending(w => w.weight).First().bone).ToList();
            return votes.GroupBy(v => v).OrderByDescending(g => g.Count()).First().Key;
        }

        /// <summary>Faces into a mesh in the bone's local space, one submesh per material.</summary>
        private static Mesh BuildMesh(SrcModel gun, List<SrcFace> faces, int bone, string name, out List<int> materialOrder)
        {
            Quaternion inv = Quaternion.Inverse(PeacekeeperSpace.Rot(gun.Bones[bone].Rest));
            Vector3 origin = PeacekeeperSpace.Pos(gun.Bones[bone].Rest.Pos);
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var unique = new Dictionary<(int, Vector3, Vector2), int>();
            var submeshes = new Dictionary<int, List<int>>();

            foreach (SrcFace f in faces)
            {
                if (!submeshes.TryGetValue(f.Material, out List<int> tris))
                    submeshes[f.Material] = tris = new List<int>();
                var corner = new int[3];
                for (int c = 0; c < 3; c++)
                {
                    SrcCorner k = f.Corners[c];
                    Vector3 n = (inv * PeacekeeperSpace.Dir(k.Normal)).normalized;
                    var uv = new Vector2(k.U, 1f - k.V);
                    var key = (k.Vertex, n, uv);
                    if (!unique.TryGetValue(key, out int index))
                    {
                        index = vertices.Count;
                        unique[key] = index;
                        vertices.Add(inv * (PeacekeeperSpace.Pos(gun.Vertices[k.Vertex].Pos) - origin));
                        normals.Add(n);
                        uvs.Add(uv);
                    }
                    corner[c] = index;
                }
                tris.AddRange(corner);
            }
            if (vertices.Count == 0)
            {
                materialOrder = null;
                return null;
            }

            materialOrder = submeshes.Keys.OrderBy(k => k).ToList();
            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = materialOrder.Count;
            for (int i = 0; i < materialOrder.Count; i++)
            {
                int[] tris = submeshes[materialOrder[i]].ToArray();
                // The axis mirror flips winding: keep whichever winding agrees with the vertex normals
                int agree = 0;
                for (int t = 0; t < tris.Length; t += 3)
                {
                    Vector3 a = vertices[tris[t]], b = vertices[tris[t + 1]], c = vertices[tris[t + 2]];
                    if (Vector3.Dot(Vector3.Cross(b - a, c - a), normals[tris[t]]) > 0f)
                        agree++;
                }
                if (agree * 2 < tris.Length / 3)
                {
                    for (int t = 0; t < tris.Length; t += 3)
                        (tris[t + 1], tris[t + 2]) = (tris[t + 2], tris[t + 1]);
                }
                // The ammo bulbs are tiny cards set into the drum: draw them from both sides so none is culled away
                int matIndex = materialOrder[i];
                if (matIndex < gun.Materials.Count && gun.Materials[matIndex].Name.Contains("_glow_"))
                    tris = tris.Concat(Enumerable.Range(0, tris.Length / 3).SelectMany(t => new[] { tris[t * 3], tris[t * 3 + 2], tris[t * 3 + 1] })).ToArray();
                mesh.SetTriangles(tris, i);
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            string path = $"{PeacekeeperPaths.Generated}/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        // ---------- Open mag well and mag top ----------
        // The original closes both off (the mag never leaves the gun there, and a bullet sits in a shallow cradle on the
        // mag's top): the well's bottom is one flat cap and the mag's top a floor just under the feed lips. With the mag out
        // the well read as a solid block, and the loose mag as a closed box with no round showing (user, 2026-11-16). Both
        // caps are cut out and a dark lining put behind each hole, so you look up into the well and down into the mag
        // (where the real rounds are stacked, PeacekeeperMagRounds). Source units (cm, x forward, y left, z up).
        private const float WellCapZ = -1.31f, WellLiningHeight = 5.7f, MagLiningDepth = 5f;
        private const string LiningMaterialName = "peacekeeper_inside";
        private const bool CutCaps = false;

        // The loaded model is in inches (PeacekeeperClassic converts the export's cm): these sums are in cm
        private const float InchToCm = 2.54f;
        private static Vector3 SrcV(SrcVec v) => new Vector3(v.X, v.Y, v.Z) * InchToCm;

        /// <summary>The well's bottom cap (on the clip's parent bone) or the mag top's floor (on the clip): cut out.</summary>
        private static bool IsCut(SrcModel gun, SrcFace f, out bool well)
        {
            well = false;
            // The MP40's well bottom and mag-top floor cut (its geometry, its numbers): not done on the Peacekeeper yet
            if (!CutCaps)
                return false;
            int clip = gun.BoneIndex(ClipBone);
            if (clip < 0)
                return false;
            int bone = FaceBone(gun, f);
            Vector3 c = Vector3.zero, n = Vector3.zero;
            float zMin = float.MaxValue, zMax = float.MinValue;
            foreach (SrcCorner k in f.Corners)
            {
                Vector3 p = SrcV(gun.Vertices[k.Vertex].Pos);
                c += p / 3f;
                n += SrcV(k.Normal);
                zMin = Mathf.Min(zMin, p.z);
                zMax = Mathf.Max(zMax, p.z);
            }
            n.Normalize();
            if (bone == gun.Bones[clip].Parent && n.z < -0.9f && zMax - zMin < 0.05f && Mathf.Abs(c.z - WellCapZ) < 0.05f
                && c.x > 30.3f && c.x < 36.8f && Mathf.Abs(c.y) < 1.75f)
                return well = true;
            return bone == clip && n.z > 0.5f && c.z > 6.3f && c.z < 6.75f && Mathf.Abs(c.y) < 0.7f;
        }

        private static bool IsCut(SrcModel gun, SrcFace f) => IsCut(gun, f, out _);

        /// <summary>The source-space box behind a cut hole: the cut faces' outline, and how far in it goes.</summary>
        private static bool CutBox(SrcModel gun, bool well, out Vector3 min, out Vector3 max)
        {
            min = Vector3.one * float.MaxValue;
            max = Vector3.one * float.MinValue;
            int count = 0;
            foreach (SrcFace f in gun.Faces)
            {
                if (!IsCut(gun, f, out bool isWell) || isWell != well)
                    continue;
                count++;
                foreach (SrcCorner k in f.Corners)
                {
                    Vector3 p = SrcV(gun.Vertices[k.Vertex].Pos);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
            Debug.Log($"[Peacekeeper] {(well ? "Mag well bottom" : "Mag top floor")}: {count} faces cut, outline {min} .. {max}");
            if (count == 0)
                return false;
            // Just inside the hole's edge
            min += new Vector3(0.02f, 0.02f, 0f);
            max -= new Vector3(0.02f, 0.02f, 0f);
            if (well)
                max.z = min.z + WellLiningHeight;
            else
                min.z = max.z - MagLiningDepth;
            return true;
        }

        private static Material _lining;

        private static Material LiningMaterial()
        {
            if (_lining != null)
                return _lining;
            string path = $"{PeacekeeperPaths.Generated}/{LiningMaterialName}.mat";
            AssetDatabase.DeleteAsset(path);
            _lining = new Material(Shader.Find("Standard")) { name = LiningMaterialName, color = new Color(0.025f, 0.024f, 0.022f) };
            _lining.SetFloat("_Glossiness", 0.15f);
            // Pack-a-Punch never paints it (it skips the alpha-test queue up)
            _lining.renderQueue = KeepLookQueue;
            AssetDatabase.CreateAsset(_lining, path);
            return _lining;
        }

        /// <summary>
        /// A dark box behind a cut hole, faces turned inwards, open on the hole's side (the well: its bottom; the mag: its
        /// top), in <paramref name="bone"/>'s local space like BuildMesh.
        /// </summary>
        private static void AddLining(SrcModel gun, bool well, int bone, Transform parent, string name)
        {
            if (!CutBox(gun, well, out Vector3 a, out Vector3 b))
                return;
            Quaternion inv = Quaternion.Inverse(PeacekeeperSpace.Rot(gun.Bones[bone].Rest));
            Vector3 origin = PeacekeeperSpace.Pos(gun.Bones[bone].Rest.Pos);
            Vector3 To(Vector3 s) => inv * (PeacekeeperSpace.Pos(new SrcVec { X = s.x / InchToCm, Y = s.y / InchToCm, Z = s.z / InchToCm }) - origin);
            Vector3 Dir(Vector3 s) => (inv * PeacekeeperSpace.Dir(new SrcVec { X = s.x, Y = s.y, Z = s.z })).normalized;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 inward)
            {
                int i = vertices.Count;
                Vector3 n = Dir(inward);
                foreach (Vector3 p in new[] { p0, p1, p2, p3 })
                {
                    vertices.Add(To(p));
                    normals.Add(n);
                }
                // Whichever winding faces the inward normal (the axis mirror flips it)
                bool agree = Vector3.Dot(Vector3.Cross(vertices[i + 1] - vertices[i], vertices[i + 2] - vertices[i]), n) > 0f;
                tris.AddRange(agree ? new[] { i, i + 1, i + 2, i, i + 2, i + 3 } : new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            }
            // Sides
            Quad(new Vector3(a.x, a.y, a.z), new Vector3(a.x, b.y, a.z), new Vector3(a.x, b.y, b.z), new Vector3(a.x, a.y, b.z), Vector3.right);
            Quad(new Vector3(b.x, a.y, a.z), new Vector3(b.x, b.y, a.z), new Vector3(b.x, b.y, b.z), new Vector3(b.x, a.y, b.z), Vector3.left);
            Quad(new Vector3(a.x, a.y, a.z), new Vector3(b.x, a.y, a.z), new Vector3(b.x, a.y, b.z), new Vector3(a.x, a.y, b.z), Vector3.up);
            Quad(new Vector3(a.x, b.y, a.z), new Vector3(b.x, b.y, a.z), new Vector3(b.x, b.y, b.z), new Vector3(a.x, b.y, b.z), Vector3.down);
            // The closed end (the well: up inside the gun; the mag: down inside it)
            float endZ = well ? b.z : a.z;
            Quad(new Vector3(a.x, a.y, endZ), new Vector3(b.x, a.y, endZ), new Vector3(b.x, b.y, endZ), new Vector3(a.x, b.y, endZ),
                well ? Vector3.back : Vector3.forward);

            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, vertices.Select(_ => Vector2.zero).ToList());
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            string path = $"{PeacekeeperPaths.Generated}/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);

            var go = new GameObject($"{name}_LOD0");
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = well ? InteriorMaterial() : LiningMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ---------- Magazine holes and inside ----------

        private const string MagHolesFile = "peacekeeper_mag_holes.png";
        // The magazine's inside (source cm, the magazine's own frame, before MagAtCm): inside its walls (sides at |y| 1.5..1.7,
        // the back sloping from x -2.2 low down to -3.8 at the top, the front at 3.0..3.3), open at the top
        // (front and top kept inside the front wall and under the feed lips, or it shows past them)
        private static readonly Vector3 MagInsideMin = new Vector3(-2.2f, -1.38f, -12.7f), MagInsideMax = new Vector3(2.5f, 1.38f, 1.5f);

        /// <summary>
        /// The original magazine's own inner side walls (a box inside it, y +-0.73 cm, x -3.08..2.64, z -10.47..1.84 in its
        /// frame, faces turned in): drawn with the outside's texture, they stood between the holes and the rounds. Cut, so
        /// the holes show the rounds against the dark lining (its front, back and floor stay).
        /// </summary>
        private static bool IsMagInnerWall(SrcModel gun, SrcFace f)
        {
            int clip = gun.BoneIndex(ClipBone);
            int bone = FaceBone(gun, f);
            if (clip < 0 || (bone != clip && gun.Bones[bone].Parent != clip))
                return false;
            Vector3 c = Vector3.zero, n = Vector3.zero;
            foreach (SrcCorner k in f.Corners)
            {
                Vector3 p = SrcV(gun.Vertices[k.Vertex].Pos) - MagAtCm;
                if (Mathf.Abs(Mathf.Abs(p.y) - 0.73f) > 0.12f || p.z > 1.95f || p.z < -10.6f)
                    return false;
                c += p / 3f;
                n += SrcV(k.Normal);
            }
            n.Normalize();
            return Mathf.Abs(n.y) > 0.7f && Mathf.Sign(n.y) != Mathf.Sign(c.y);
        }
        private static readonly Vector3 MagAtCm = new Vector3(14.5f, 0f, 4.5f); // PeacekeeperClassic.MagAtCm

        /// <summary>A texture copied in again whenever its source is newer (ImportTexture keeps the first copy).</summary>
        private static Texture2D ImportFresh(string source)
        {
            string assetPath = $"{PeacekeeperPaths.Textures}/{Path.GetFileName(source)}";
            if (!File.Exists(assetPath) || File.GetLastWriteTimeUtc(assetPath) < File.GetLastWriteTimeUtc(source))
            {
                File.Copy(source, assetPath, true);
                AssetDatabase.ImportAsset(assetPath);
            }
            var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            if (!importer.sRGBTexture || importer.alphaIsTransparency || importer.maxTextureSize != 4096 || importer.textureType != TextureImporterType.Default)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaIsTransparency = false;
                importer.maxTextureSize = 4096;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        /// <summary>The magazine's dark inside, seen through its holes (and the rounds in it), on the clip bone.</summary>
        private static void AddMagInside(SrcModel gun, int clip, Transform parent, string name) =>
            AddBox(gun, clip, parent, name, MagInsideMin + MagAtCm, MagInsideMax + MagAtCm, true, 5, LiningMaterial());

        // ---------- Ejection port and chamber ----------
        //
        // The original's port is a closed plate (the dark panel with four rivets over the bore, under tag_brass, on the
        // right of the gun: the source's -Y). It is cut out (user, 2026-12-13: "sort out ... dynamic bullet in the chamber
        // and mag and feeding system and ejection"), and behind it go: a dark cavity, a steel bolt riding tag_bolt_animate
        // (so every shot shows it slide back and forward in the port, as the top slot's charging handle does), and a
        // marker for the chamber (peacekeeper_chamber, its tip-ward partner peacekeeper_chamber_tip) where the client draws
        // the round really in the chamber (PeacekeeperChamber). EFT throws the case from shellport (tag_brass, the port).
        // All in source cm (forward +X, left +Y, up +Z): measured from the model's mesh islands (the plate is its own
        // 28-face island, x 12.1..18.3, y -1.5..-1.0, z 9.0..10.2; the bore is at z 8.8, tag_barrel / tag_flash).

        private static readonly Vector3 PortCoverMin = new Vector3(12.0f, -1.6f, 8.9f), PortCoverMax = new Vector3(18.4f, -0.9f, 10.3f);
        private static readonly Vector3 CavityMin = new Vector3(11.6f, -1.55f, 7.95f), CavityMax = new Vector3(18.8f, 0.75f, 10.55f);
        // The bolt, closed: its face just inside the port's back edge (the case head sits against it)
        private static readonly Vector3 BoltMin = new Vector3(8.6f, -1.4f, 8.3f), BoltMax = new Vector3(12.75f, 0.6f, 10.3f);
        // The chambered round: its head at the bolt face, its axis a little above the bore and towards the port, so the
        // port (whose bottom edge is just above the bore) shows the round and not only the chamber's top
        private static readonly Vector3 ChamberHead = new Vector3(12.8f, -0.25f, 9.35f);
        // Its tip on the bore's line (y 0, z 8.76, PeacekeeperClassic.BoreZ) 5.74 cm on, so the bullet is seen down the
        // barrel (user, 2026-12-14): the round leans 4.5 degrees, which nobody can see through the port
        private static readonly Vector3 ChamberTipAt = new Vector3(12.8f + 5.74f, 0f, 8.8f);
        private const string BoltBone = "tag_bolt_animate", ChamberName = "peacekeeper_chamber";

        /// <summary>
        /// The port's cover plate, and whatever the original has inside the cavity behind it (a recessed back plate at
        /// y -0.3 that hid the cavity): every corner inside one of the two boxes, not on the magazine or the bolt.
        /// </summary>
        private static bool IsPortCover(SrcModel gun, SrcFace f)
        {
            int bone = FaceBone(gun, f);
            int clip = gun.BoneIndex(ClipBone);
            if (clip >= 0 && (bone == clip || gun.Bones[bone].Parent == clip))
                return false;
            if (gun.Bones[bone].Name == BoltBone)
                return false;
            // The attachments keep their own port side: the original's handguard attachment closes the port over with a
            // panel of its own, and cutting it left a ragged black hole (preview_kit_*_port, 2026-12-13)
            if (PartOf(f)?.StartsWith("att_") == true)
                return false;
            bool Inside(Vector3 a, Vector3 b)
            {
                foreach (SrcCorner k in f.Corners)
                {
                    Vector3 p = SrcV(gun.Vertices[k.Vertex].Pos);
                    if (p.x < a.x || p.x > b.x || p.y < a.y || p.y > b.y || p.z < a.z || p.z > b.z)
                        return false;
                }
                return true;
            }
            return Inside(PortCoverMin, PortCoverMax) || Inside(CavityMin, CavityMax);
        }

        private static Material _steel;

        private static Material SteelMaterial()
        {
            if (_steel != null)
                return _steel;
            string path = $"{PeacekeeperPaths.Generated}/peacekeeper_bolt_steel.mat";
            AssetDatabase.DeleteAsset(path);
            _steel = new Material(Shader.Find("Standard")) { name = "peacekeeper_bolt_steel", color = new Color(0.2f, 0.2f, 0.21f) };
            _steel.SetFloat("_Metallic", 0.85f);
            _steel.SetFloat("_Glossiness", 0.55f);
            KeepLook(_steel);
            AssetDatabase.CreateAsset(_steel, path);
            return _steel;
        }

        /// <summary>
        /// A box from <paramref name="a"/> to <paramref name="b"/> (source cm) in <paramref name="bone"/>'s local space, as
        /// BuildMesh's: its faces turned in (a lining) or out (a solid part), without the face on <paramref name="openSide"/>
        /// (0..5: -X, +X, -Y, +Y, -Z, +Z; -1 none).
        /// </summary>
        private static GameObject AddBox(SrcModel gun, int bone, Transform parent, string name, Vector3 a, Vector3 b, bool inward, int openSide, Material material)
        {
            Quaternion inv = Quaternion.Inverse(PeacekeeperSpace.Rot(gun.Bones[bone].Rest));
            Vector3 origin = PeacekeeperSpace.Pos(gun.Bones[bone].Rest.Pos);
            Vector3 To(Vector3 s) => inv * (PeacekeeperSpace.Pos(new SrcVec { X = s.x / InchToCm, Y = s.y / InchToCm, Z = s.z / InchToCm }) - origin);
            Vector3 Dir(Vector3 s) => (inv * PeacekeeperSpace.Dir(new SrcVec { X = s.x, Y = s.y, Z = s.z })).normalized;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int side = 0; side < 6; side++)
            {
                if (side == openSide)
                    continue;
                int axis = side / 2;
                bool max = side % 2 == 1;
                Vector3 outward = Vector3.zero;
                outward[axis] = max ? 1f : -1f;
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                var corners = new Vector3[4];
                for (int c = 0; c < 4; c++)
                {
                    Vector3 p = Vector3.zero;
                    p[axis] = max ? b[axis] : a[axis];
                    p[u] = (c == 1 || c == 2) ? b[u] : a[u];
                    p[v] = c >= 2 ? b[v] : a[v];
                    corners[c] = p;
                }
                int i = vertices.Count;
                Vector3 n = Dir(inward ? -outward : outward);
                for (int c = 0; c < 4; c++)
                {
                    vertices.Add(To(corners[c]));
                    normals.Add(n);
                    uvs.Add(new Vector2(corners[c][u], corners[c][v]) * 0.1f);
                }
                // Whichever winding faces the normal (the axis mirror flips it)
                bool agree = Vector3.Dot(Vector3.Cross(vertices[i + 1] - vertices[i], vertices[i + 2] - vertices[i]), n) > 0f;
                tris.AddRange(agree ? new[] { i, i + 1, i + 2, i, i + 2, i + 3 } : new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            string path = $"{PeacekeeperPaths.Generated}/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);

            var go = new GameObject($"{name}_LOD0");
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        /// <summary>The port's cavity, the bolt in it and the chamber's marker (see the notes above).</summary>
        // The top rail's middle, on its top face (cm, gun model): flat at 13.26 from 4 to 19 (measured from the mesh)
        private static readonly Vector3 RailTop = new Vector3(11.5f, 0f, 13.26f);
        public const string RailMarker = "peacekeeper_rail";

        /// <summary>A marker on the top rail's middle, where mod_scope goes (PlacePartSlots).</summary>
        private static void AddRailMarker(SrcModel gun, Dictionary<string, Transform> bones)
        {
            Transform rootBone = bones[gun.Bones[0].Name];
            Quaternion inv = Quaternion.Inverse(PeacekeeperSpace.Rot(gun.Bones[0].Rest));
            Vector3 origin = PeacekeeperSpace.Pos(gun.Bones[0].Rest.Pos);
            var rail = new GameObject(RailMarker).transform;
            rail.SetParent(rootBone, false);
            rail.localPosition = inv * (PeacekeeperSpace.Pos(new SrcVec { X = RailTop.x / InchToCm, Y = RailTop.y / InchToCm, Z = RailTop.z / InchToCm }) - origin);
        }

        private static void BuildPort(SrcModel gun, Dictionary<string, Transform> bones)
        {
            int cut = gun.Faces.Count(f => IsPortCover(gun, f));
            Debug.Log($"[Peacekeeper] Ejection port: {cut} cover and cavity faces cut; magazine inner walls cut: {gun.Faces.Count(f => IsMagInnerWall(gun, f))}");
            if (cut == 0)
            {
                Debug.LogWarning("[Peacekeeper] Ejection port: no cover faces found, port left closed");
                return;
            }
            int root = 0;
            Transform rootBone = bones[gun.Bones[root].Name];
            AddBox(gun, root, rootBone, $"{PeacekeeperPaths.WeaponName}_port_inside", CavityMin, CavityMax, true, 2, InteriorMaterial());
            // The receiver's inside under and ahead of the round (user, 2026-12-14: "sort out an entire interior to the
            // gun"): the chamber floor and feed ramp from the bolt face to the chamber, and the barrel extension round the
            // chamber's mouth, bored on the bore line so the bullet's tip still shows down the barrel
            AddBox(gun, root, rootBone, $"{PeacekeeperPaths.WeaponName}_port_floor", FloorMin, FloorMax, false, -1, SteelMaterial());
            AddTube(gun, root, rootBone, $"{PeacekeeperPaths.WeaponName}_port_extension", ExtensionFrom, ExtensionTo,
                PeacekeeperClassic.BoreZ, ExtensionInner, ExtensionOuter, SteelMaterial());
            int bolt = gun.BoneIndex(BoltBone);
            if (bolt >= 0 && bones.TryGetValue(BoltBone, out Transform boltBone))
            {
                AddBox(gun, bolt, boltBone, $"{PeacekeeperPaths.WeaponName}_port_bolt", BoltMin, BoltMax, false, -1, SteelMaterial());
                // The extractor claw along the bolt face's port side: a thin raised bar, so the face reads as a bolt
                AddBox(gun, bolt, boltBone, $"{PeacekeeperPaths.WeaponName}_port_extractor", new Vector3(BoltMax.x - 1.6f, BoltMin.y - 0.08f, 9.55f),
                    new Vector3(BoltMax.x + 0.05f, BoltMin.y + 0.1f, 9.95f), false, -1, SteelMaterial());
            }
            else
                Debug.LogWarning($"[Peacekeeper] Ejection port: no {BoltBone}, no bolt in the port");

            // The chamber's marker and a point 1 cm towards the round's tip from it (the client reads the round's way from the two)
            Quaternion inv = Quaternion.Inverse(PeacekeeperSpace.Rot(gun.Bones[root].Rest));
            Vector3 origin = PeacekeeperSpace.Pos(gun.Bones[root].Rest.Pos);
            Vector3 To(Vector3 s) => inv * (PeacekeeperSpace.Pos(new SrcVec { X = s.x / InchToCm, Y = s.y / InchToCm, Z = s.z / InchToCm }) - origin);
            var chamber = new GameObject(ChamberName).transform;
            chamber.SetParent(rootBone, false);
            chamber.localPosition = To(ChamberHead);
            var tip = new GameObject(ChamberName + "_tip").transform;
            tip.SetParent(rootBone, false);
            tip.localPosition = To(ChamberHead + (ChamberTipAt - ChamberHead).normalized);
            var up = new GameObject(ChamberName + "_up").transform;
            up.SetParent(rootBone, false);
            up.localPosition = To(ChamberHead + Vector3.forward);
            // Where the client's small chamber-check light goes: inside the receiver, between the round and the port
            var light = new GameObject(PortLightName).transform;
            light.SetParent(rootBone, false);
            light.localPosition = To(PortLightAt);
        }

        // The chamber floor (a solid block under the round: its top below the case at the head, 8.87, and at the mouth,
        // 8.6) and the barrel extension (a tube on the bore line, round the case mouth and bullet: the case leans 0.16 cm
        // off the bore there, so its inside clears the 0.31 cm case). Source cm, inside the cavity (z from 7.95, y to 0.75)
        private static readonly Vector3 FloorMin = new Vector3(12.75f, -0.9f, 7.95f), FloorMax = new Vector3(17.3f, 0.6f, 8.45f);
        private const float ExtensionFrom = 17.3f, ExtensionTo = 18.8f, ExtensionInner = 0.5f, ExtensionOuter = 0.75f;
        private static readonly Vector3 PortLightAt = new Vector3(15.0f, -0.7f, 9.3f);
        public const string PortLightName = "peacekeeper_port_light";

        private static Material _interior;

        /// <summary>
        /// The receiver's inside: dark worn steel with a faint glow of its own, so the gun's own shadow can't turn it black
        /// in game (the port's old lining was 0.025 grey: the user saw only black through it).
        /// </summary>
        private static Material InteriorMaterial()
        {
            if (_interior != null)
                return _interior;
            string path = $"{PeacekeeperPaths.Generated}/peacekeeper_interior.mat";
            AssetDatabase.DeleteAsset(path);
            _interior = new Material(Shader.Find("Standard")) { name = "peacekeeper_interior", color = new Color(0.13f, 0.13f, 0.135f) };
            _interior.SetFloat("_Metallic", 0.6f);
            _interior.SetFloat("_Glossiness", 0.4f);
            _interior.EnableKeyword("_EMISSION");
            _interior.SetColor("_EmissionColor", new Color(0.045f, 0.045f, 0.047f));
            _interior.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            KeepLook(_interior);
            AssetDatabase.CreateAsset(_interior, path);
            return _interior;
        }

        /// <summary>
        /// A tube along +X (source cm) on the line y 0, z <paramref name="z"/>, from <paramref name="x0"/> to
        /// <paramref name="x1"/>: its outside facing out, its inside facing in, and both ends closed between the two.
        /// </summary>
        private static void AddTube(SrcModel gun, int bone, Transform parent, string name, float x0, float x1, float z, float inner, float outer, Material material)
        {
            const int sides = 24;
            Quaternion inv = Quaternion.Inverse(PeacekeeperSpace.Rot(gun.Bones[bone].Rest));
            Vector3 origin = PeacekeeperSpace.Pos(gun.Bones[bone].Rest.Pos);
            Vector3 To(Vector3 p) => inv * (PeacekeeperSpace.Pos(new SrcVec { X = p.x / InchToCm, Y = p.y / InchToCm, Z = p.z / InchToCm }) - origin);
            Vector3 Dir(Vector3 d) => (inv * PeacekeeperSpace.Dir(new SrcVec { X = d.x, Y = d.y, Z = d.z })).normalized;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
            {
                int i = vertices.Count;
                foreach (var (p, n) in new[] { (a, na), (b, nb), (c, nc), (d, nd) })
                {
                    vertices.Add(To(p));
                    normals.Add(Dir(n));
                    uvs.Add(new Vector2(p.x, p.y + p.z) * 0.1f);
                }
                Vector3 avg = (normals[i] + normals[i + 1] + normals[i + 2] + normals[i + 3]).normalized;
                bool agree = Vector3.Dot(Vector3.Cross(vertices[i + 1] - vertices[i], vertices[i + 2] - vertices[i]), avg) > 0f;
                tris.AddRange(agree ? new[] { i, i + 1, i + 2, i, i + 2, i + 3 } : new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            }
            for (int k = 0; k < sides; k++)
            {
                float a0 = k * Mathf.PI * 2f / sides, a1 = (k + 1) * Mathf.PI * 2f / sides;
                Vector3 r0 = new Vector3(0f, Mathf.Cos(a0), Mathf.Sin(a0)), r1 = new Vector3(0f, Mathf.Cos(a1), Mathf.Sin(a1));
                Vector3 c0 = new Vector3(x0, 0f, z), c1 = new Vector3(x1, 0f, z);
                // Outside, inside, back end, front end
                Quad(c0 + r0 * outer, c1 + r0 * outer, c1 + r1 * outer, c0 + r1 * outer, r0, r0, r1, r1);
                Quad(c0 + r0 * inner, c0 + r1 * inner, c1 + r1 * inner, c1 + r0 * inner, -r0, -r1, -r1, -r0);
                Quad(c0 + r0 * inner, c0 + r0 * outer, c0 + r1 * outer, c0 + r1 * inner, Vector3.left, Vector3.left, Vector3.left, Vector3.left);
                Quad(c1 + r0 * inner, c1 + r1 * inner, c1 + r1 * outer, c1 + r0 * outer, Vector3.right, Vector3.right, Vector3.right, Vector3.right);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            string path = $"{PeacekeeperPaths.Generated}/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            var go = new GameObject($"{name}_LOD0");
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ---------- Magazine ----------

        /// <summary>
        /// The battery clip item model: the clip block with its three batteries (tag_clip and the bones under it),
        /// split off the gun model. The fresh and spent batteries a reload swaps (tag_battery_new/used_animate) stay out:
        /// at rest they sit inside the clip.
        /// </summary>
        private static void BuildMag(SrcModel gun, Dictionary<int, Material> materials, string path)
        {
            int clip = gun.BoneIndex(ClipBone);
            if (clip < 0)
            {
                Debug.LogError($"[Peacekeeper] No {ClipBone} in the gun model: no magazine model");
                return;
            }
            var clipBones = new HashSet<int> { clip };
            for (int i = 0; i < gun.Bones.Count; i++)
                if (gun.Bones[i].Parent == clip && gun.Bones[i].Name != UsedBatteries)
                    clipBones.Add(i);
            // Not the original's fixed top bullet (the real rounds stand in for it, PeacekeeperMagRounds: an empty mag looks
            // empty) and not the floor under it (cut open, see IsCut)
            int bulletBone = gun.BoneIndex(BulletBone);
            List<SrcFace> faces = gun.Faces.Where(f => !IsCut(gun, f) && !IsMagInnerWall(gun, f))
                .Where(f => { int b = FaceBone(gun, f); return clipBones.Contains(b) && b != bulletBone; }).ToList();
            string name = Path.GetFileNameWithoutExtension(path);
            Mesh mesh = BuildMesh(gun, faces, clip, $"{name}_mesh", out List<int> mats);
            if (mesh == null)
            {
                Debug.LogError($"[Peacekeeper] No clip geometry on {ClipBone}");
                return;
            }

            var root = new GameObject(name);
            try
            {
                var lod = new GameObject($"{name}_LOD0");
                lod.transform.SetParent(root.transform, false);
                lod.AddComponent<MeshFilter>().sharedMesh = mesh;
                lod.AddComponent<MeshRenderer>().sharedMaterials = mats.Select(m => materials[m]).ToArray();
                AddLining(gun, false, clip, root.transform, $"{name}_inside");
                AddMagInside(gun, clip, root.transform, $"{name}_hollow");
                // Off, like vanilla magazines: the clip rides in the gun, and an active collider there pushes
                // against the player's own body (the slide across the floor). The game enables it when dropped.
                var box = lod.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center;
                box.size = mesh.bounds.size;
                box.enabled = false;

                // EFT places the top rounds here; the charges live inside the batteries, so keep them out of sight
                foreach (string patron in new[] { "patron_001", "patron_002" })
                {
                    var p = new GameObject(patron).transform;
                    p.SetParent(root.transform, false);
                    p.localPosition = mesh.bounds.center;
                    p.localScale = Vector3.one * 0.01f;
                }

                var pivot = root.AddComponent<PreviewPivot>();
                CopyFields(pivot, ComponentFields("PreviewPivot", "mag_saiga12", "mag_components.json"), _ => null);
                pivot.pivotPosition = mesh.bounds.center;

                AssetDatabase.DeleteAsset(path);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log($"[Peacekeeper] Clip prefab {path}: {faces.Count} faces, bounds {mesh.bounds.size}");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // ---------- Attachments: switchable parts ----------
        // Every attachment of the original's is built into the gun model, each on its own objects, and so are the gun's
        // own parts that an attachment takes the place of (the barrel, handguard, stock, grip, charging handle and the
        // angled handstop). The client shows the ones the fitted EFT mods call for (PeacekeeperParts): every combination
        // is the original's own geometry, nothing is stitched together at run time. The mod items' own models (the loose
        // and inventory ones, mod_peacekeeper_<name>) are built from the same faces.

        /// <summary>Marks a switchable part's object names: weapon_peacekeeper_part_&lt;part&gt;@&lt;bone&gt;_LOD0.</summary>
        public const string PartTag = "part_";

        /// <summary>The gun's own parts an attachment can replace, by the material they're drawn with.</summary>
        private static readonly Dictionary<string, string> BaseParts = new Dictionary<string, string>
        {
            ["mtl_wpn_t7_loot_ar_peacekeeper_grip_base"] = "grip",
            ["mtl_wpn_t7_loot_ar_peacekeeper_stock_base"] = "stock",
            ["mtl_wpn_t7_loot_ar_peacekeeper_handguard_base"] = "handguard",
            ["mtl_wpn_t7_loot_ar_peacekeeper_barrel_base"] = "barrel",
            ["mtl_wpn_t7_loot_ar_peacekeeper_bolt_base"] = "bolt",
            ["mtl_wpn_t7_loot_ar_peacekeeper_handstop_base"] = "handstop",
        };

        /// <summary>Part of each face: "base_&lt;part&gt;", "att_&lt;attachment&gt;", or none (always shown).</summary>
        private static readonly Dictionary<SrcFace, string> FaceParts = new Dictionary<SrcFace, string>();

        private static string PartOf(SrcFace f) => FaceParts.TryGetValue(f, out string part) ? part : null;

        /// <summary>The attachment a bone belongs to (its root or under it), or null.</summary>
        private static string AttachmentOf(SrcModel gun, int bone)
        {
            for (int b = bone; b >= 0; b = gun.Bones[b].Parent)
                if (PeacekeeperClassic.AttachmentRoots.TryGetValue(gun.Bones[b].Name, out string name))
                    return name;
            return null;
        }

        private static Vector3 Centre(SrcModel gun, SrcFace f) =>
            f.Corners.Aggregate(Vector3.zero, (sum, c) => sum + V(gun.Vertices[c.Vertex].Pos)) / 3f;

        /// <summary>
        /// Sorts the faces into parts. The decal sheets (markings, the energy decal) are spread over the whole gun: each
        /// goes with the surface it sits on, the nearest face that isn't a decal: a base part's, so it hides with that part,
        /// or the always-shown gun's. (Bounding boxes missed the receiver markings on the handguard's panel, which then
        /// floated in the original handguard attachment's window.)
        /// </summary>
        private static void ComputeParts(SrcModel gun)
        {
            FaceParts.Clear();
            var attachmentOf = Enumerable.Range(0, gun.Bones.Count).Select(b => AttachmentOf(gun, b)).ToArray();
            var decals = new List<SrcFace>();
            var surfaces = new List<(Vector3 a, Vector3 b, Vector3 c, string part)>();
            foreach (SrcFace f in gun.Faces)
            {
                int bone = FaceBone(gun, f);
                string material = gun.Materials[f.Material].Name;
                if (attachmentOf[bone] != null)
                {
                    FaceParts[f] = "att_" + attachmentOf[bone];
                    continue;
                }
                // Any bone: the stock's "6" rides the stock's bone and stayed, floating, when the other stock replaced it
                // (user, 2026-12-14)
                if (material.Contains("decal"))
                {
                    decals.Add(f);
                    continue;
                }
                string part = BaseParts.TryGetValue(material, out string p) ? "base_" + p : null;
                // The iron sights: raised (tag_sights_on) unless a sight is on the rail, folded (tag_sights_off) with one
                string boneName = gun.Bones[bone].Name;
                if (boneName == "tag_sights_on")
                    part = "base_sights";
                else if (boneName == "tag_sights_off")
                    part = "att_scope";
                if (part != null)
                    FaceParts[f] = part;
                if (!material.Contains("decal"))
                    surfaces.Add((V(gun.Vertices[f.Corners[0].Vertex].Pos), V(gun.Vertices[f.Corners[1].Vertex].Pos), V(gun.Vertices[f.Corners[2].Vertex].Pos), part));
            }
            int routed = 0;
            foreach (SrcFace f in decals)
            {
                Vector3 c = Centre(gun, f);
                string best = null;
                float bestDistance = float.MaxValue;
                foreach (var (a, b, t, part) in surfaces)
                {
                    float d = (ClosestOnTriangle(c, a, b, t) - c).sqrMagnitude;
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = part;
                    }
                }
                if (best != null)
                {
                    FaceParts[f] = best;
                    routed++;
                }
            }
            Debug.Log($"[Peacekeeper] Parts: {string.Join(", ", FaceParts.Values.GroupBy(v => v).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))}; " +
                      $"{routed} of {decals.Count} decal faces went with a part");
        }

        /// <summary>The point of triangle abc nearest p (Ericson, Real-Time Collision Detection 5.1.5).</summary>
        private static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            float denom = 1f / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
        }

        /// <summary>
        /// Where the muzzle moves to: the long barrel's muzzle (its front past the plain barrel's, from tag_flash) and the
        /// silencer's front. Markers under the gun's root; the client moves the fireport and the silencer by them.
        /// </summary>
        private static void AddMuzzleMarkers(SrcModel gun, Dictionary<string, Transform> bones)
        {
            float Front(string part) => gun.Faces.Where(f => PartOf(f) == part).SelectMany(f => f.Corners)
                .Select(c => gun.Vertices[c.Vertex].Pos.X).DefaultIfEmpty(float.NaN).Max();
            int flash = gun.BoneIndex("tag_flash");
            float plain = Front("base_barrel"), longBarrel = Front("att_barrel"), silencer = Front("att_silencer");
            if (flash < 0 || float.IsNaN(plain))
                return;
            SrcVec at = gun.Bones[flash].Rest.Pos;
            Transform root = bones[gun.Bones[0].Name];
            void Marker(string name, float forward)
            {
                if (float.IsNaN(forward))
                    return;
                var t = new GameObject(name).transform;
                t.SetParent(root, false);
                // In the root bone's space, as BuildMesh places vertices
                t.localPosition = Quaternion.Inverse(PeacekeeperSpace.Rot(gun.Bones[0].Rest))
                                  * (PeacekeeperSpace.Pos(new SrcVec { X = at.X + forward, Y = at.Y, Z = at.Z }) - PeacekeeperSpace.Pos(gun.Bones[0].Rest.Pos));
            }
            Marker("peacekeeper_flash", 0f);
            Marker("peacekeeper_flash_long", longBarrel - plain);
            Marker("peacekeeper_flash_silenced", silencer - (at.X + 0f));
            Debug.Log($"[Peacekeeper] Muzzle: long barrel {(longBarrel - plain) * InchToCm:F1} cm further, silencer front {(silencer - at.X) * InchToCm:F1} cm past the flash");
        }

        /// <summary>The EFT slots the parts go in. The game hangs each fitted mod's own model on the transform named after
        /// its slot (and logs an error for a missing one): all kept tiny, as the magazine's, since the gun model shows them.</summary>
        public static readonly string[] PartSlots =
            { "mod_barrel", "mod_handguard", "mod_stock", "mod_pistol_grip", "mod_foregrip", "mod_muzzle", "mod_tactical", "mod_reciever", "mod_charge" };

        private static void AddPartSlots(Dictionary<string, Transform> rig)
        {
            Transform weapon = rig["weapon"];
            foreach (string slot in PartSlots)
            {
                if (!rig.TryGetValue(slot, out Transform t))
                {
                    t = new GameObject(slot).transform;
                    t.SetParent(weapon, false);
                    t.gameObject.layer = weapon.gameObject.layer;
                    rig[slot] = t;
                }
                t.localScale = Vector3.one * 0.001f;
            }
        }

        /// <summary>Each part slot's part: the gun's own piece where it has one, else the attachment.</summary>
        private static readonly Dictionary<string, string[]> SlotParts = new Dictionary<string, string[]>
        {
            ["mod_barrel"] = new[] { "base_barrel", "att_barrel" },
            ["mod_handguard"] = new[] { "base_handguard", "att_handguard" },
            ["mod_stock"] = new[] { "base_stock", "att_stock" },
            ["mod_pistol_grip"] = new[] { "base_grip", "att_grip" },
            ["mod_foregrip"] = new[] { "base_handstop", "att_foregrip" },
            ["mod_muzzle"] = new[] { "att_silencer" },
            ["mod_tactical"] = new[] { "att_dbal" },
            ["mod_reciever"] = new[] { "att_upper" },
            ["mod_charge"] = new[] { "base_bolt", "att_bolt" },
        };

        /// <summary>
        /// Gunsmith draws each slot's box from its transform (user, 2026-12-14: "the points for each part are in the
        /// complete wrong place"): the Saiga's leftovers, or the weapon bone's origin. Each goes to the middle of its
        /// part, at rest. Nothing keys them, so they stay there; the mods' own models in them are kept tiny anyway.
        /// The muzzle's goes to the front of the plain barrel, where a muzzle device starts.
        /// </summary>
        private static void PlacePartSlots(Transform root, Dictionary<string, Transform> rig)
        {
            MeshFilter[] meshes = root.GetComponentsInChildren<MeshFilter>(true);
            foreach (var (slot, parts) in SlotParts)
            {
                if (!rig.TryGetValue(slot, out Transform t))
                    continue;
                Bounds? found = null;
                foreach (string part in parts)
                {
                    foreach (MeshFilter mf in meshes.Where(m => m.sharedMesh != null && m.name.Contains("_part_" + part + "@")))
                    {
                        Bounds b = mf.sharedMesh.bounds;
                        for (int c = 0; c < 8; c++)
                        {
                            Vector3 corner = mf.transform.TransformPoint(b.center + Vector3.Scale(b.extents,
                                new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1)));
                            if (found == null)
                                found = new Bounds(corner, Vector3.zero);
                            else
                            {
                                Bounds e = found.Value;
                                e.Encapsulate(corner);
                                found = e;
                            }
                        }
                    }
                    if (found != null)
                        break;
                }
                Transform flash = slot == "mod_muzzle" ? root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "peacekeeper_flash") : null;
                if (flash != null)
                    t.position = flash.position;
                else if (found != null)
                    t.position = found.Value.center;
                else
                {
                    Debug.LogWarning($"[Peacekeeper] {slot}: none of {string.Join(", ", parts)} in the model; the slot stays put");
                    continue;
                }
                Debug.Log($"[Peacekeeper] {slot} at {t.parent.InverseTransformPoint(t.position) * 100f} cm in {t.parent.name}");
            }

            // The sight slot (user, 2026-12-14: "i dont see any sight attachment options"): full size, since the game's own
            // sights and mounts show in it, on the top rail, square to the weapon bone as every EFT slot is
            Transform rail = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == RailMarker);
            Transform weapon = rig["weapon"];
            if (rail == null)
            {
                Debug.LogWarning("[Peacekeeper] No rail marker: no mod_scope");
                return;
            }
            if (!rig.TryGetValue("mod_scope", out Transform scope))
            {
                scope = new GameObject("mod_scope").transform;
                scope.SetParent(weapon, false);
                scope.gameObject.layer = weapon.gameObject.layer;
                rig["mod_scope"] = scope;
            }
            scope.position = rail.position;
            scope.rotation = weapon.rotation;
            scope.localScale = Vector3.one;
            Debug.Log($"[Peacekeeper] mod_scope at {weapon.InverseTransformPoint(scope.position) * 100f} cm in weapon");

            // Gunsmith's magazine pin (user, 2026-12-14: "should be on the bottom too not top"): a marker near the bottom
            // of the plain magazine, under weapon. mod_magazine itself stays in the well, where any magazine's top goes;
            // the client hands Gunsmith this marker for the magazine slot's pin only (PeacekeeperGunsmithPins)
            Vector3? low = null;
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (MeshFilter mf in meshes.Where(m => m.sharedMesh != null && m.name.StartsWith("weapon_peacekeeper_tag_clip")))
            {
                Bounds b = mf.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = weapon.InverseTransformPoint(mf.transform.TransformPoint(b.center + Vector3.Scale(b.extents,
                        new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1))));
                    sum += corner;
                    count++;
                    if (low == null || corner.z < low.Value.z)
                        low = corner;
                }
            }
            if (count == 0)
            {
                Debug.LogWarning("[Peacekeeper] No plain magazine meshes: no magazine pin marker");
                return;
            }
            Vector3 middle = sum / count;
            var pin = new GameObject(MagazinePinMarker).transform;
            pin.SetParent(weapon, false);
            pin.localPosition = new Vector3(middle.x, middle.y, low.Value.z + 0.03f);
            pin.localRotation = Quaternion.identity;
            Debug.Log($"[Peacekeeper] Magazine pin marker at {pin.localPosition * 100f} cm in weapon");
        }

        // ---------- Foregrip hand pose ----------
        //
        // The left hand on the foregrip (user, 2026-12-14: "we need different hand positions for the attachments - the
        // foregrip would make it different"). EFT does this with a GripPose on the foregrip: Player.UpdateFirstPersonGrip
        // finds the active GripPose components under the weapon and makes the left one the left hand's IK target, and
        // HandPoser bends the fingers to its child bones. The pull is full while the animated weapon_L_IK_marker is on
        // weapon_L_hand_marker (the idle palm) and gone 10 cm away, so a reload's hand leaves the grip by itself. This
        // copies the KAC vertical grip's (reference/kac_vertical_grip_palm.json: the palm and its 15 finger joints, in the
        // grip's own frame) onto the original's foregrip, under its part object, so it's only there when the foregrip is.

        private const string GripPalmFile = "kac_vertical_grip_palm.json";
        // The KAC grip from its root (the rail clamp) to its handle's foot, m (its mesh bounds)
        private const float KacGripLength = 0.108f;
        public const string GripPoseName = "peacekeeper_grip_left";

        /// <summary>
        /// A vanilla vertical grip's frame in EFT's weapon frame: hung in a slot turned Euler(90, 0, 0), in an AR
        /// handguard's mod_foregrip (turned (0, 0.7071, -0.7071, 0) in the handguard, the handguard in its slot turned
        /// Euler(90, 0, 0) again). Its handle runs down its +Y, which comes out as the weapon's down.
        /// </summary>
        private static readonly Quaternion VanillaGripFrame =
            Quaternion.Euler(90f, 0f, 0f) * new Quaternion(0f, 0.70710677f, -0.70710677f, 0f) * Quaternion.Euler(90f, 0f, 0f);

        private static void AddForegripPose(Transform root, Dictionary<string, Transform> rig)
        {
            if (!rig.TryGetValue("weapon", out Transform weapon))
                return;
            MeshFilter[] grip = root.GetComponentsInChildren<MeshFilter>(true)
                .Where(m => m.sharedMesh != null && m.name.Contains("_part_att_foregrip@")).ToArray();
            if (grip.Length == 0)
            {
                Debug.LogWarning("[Peacekeeper] Foregrip hand pose: no foregrip part in the model");
                return;
            }
            // Where a vanilla grip's root (its rail clamp) would be, in the weapon frame. Found from the handle's bottom: the
            // part's top is no use, its cable runs up the handguard's side. The handle is the part's lowest 2 cm (its middle
            // across), and the root goes a KAC grip's length (10.8 cm, root to the handle's foot) above its foot, so the
            // hand sits as high up the handle as it does on the KAC
            var points = new List<Vector3>();
            foreach (MeshFilter mf in grip)
                points.AddRange(mf.sharedMesh.vertices.Select(v => weapon.InverseTransformPoint(mf.transform.TransformPoint(v))));
            float foot = points.Min(p => p.z);
            List<Vector3> handle = points.Where(p => p.z < foot + 0.02f).ToList();
            Vector3 top = new Vector3((handle.Min(p => p.x) + handle.Max(p => p.x)) * 0.5f, (handle.Min(p => p.y) + handle.Max(p => p.y)) * 0.5f,
                foot + KacGripLength);

            List<object> palm = MiniJson.Parse(File.ReadAllText(PeacekeeperPaths.Reference(GripPalmFile))).Arr();
            Vector3 V3(object o) { List<object> a = o.Arr(); return new Vector3(System.Convert.ToSingle(a[0]), System.Convert.ToSingle(a[1]), System.Convert.ToSingle(a[2])); }
            Quaternion Q(object o) { List<object> a = o.Arr(); return new Quaternion(System.Convert.ToSingle(a[0]), System.Convert.ToSingle(a[1]), System.Convert.ToSingle(a[2]), System.Convert.ToSingle(a[3])); }
            var made = new List<Transform>();
            foreach (object bone in palm)
            {
                int parent = bone.Int("parent", -1);
                var t = new GameObject(parent < 0 ? GripPoseName : $"{GripPoseName}_{bone.Str("name").Replace("Base Human", "").Replace(" 1", "")}").transform;
                if (parent < 0)
                {
                    t.SetParent(grip[0].transform, false);
                    t.position = weapon.TransformPoint(top + VanillaGripFrame * V3(bone.Get("pos")));
                    t.rotation = weapon.rotation * VanillaGripFrame * Q(bone.Get("rot"));
                    var pose = t.gameObject.AddComponent<GripPose>();
                    pose.Hand = 0;
                    pose.GripType = 0;
                    pose.DoorState = 7;
                }
                else
                {
                    t.SetParent(made[parent], false);
                    t.localPosition = V3(bone.Get("pos"));
                    t.localRotation = Q(bone.Get("rot"));
                }
                made.Add(t);
            }
            Vector3 at = weapon.InverseTransformPoint(made[0].position);
            string idle = rig.TryGetValue("weapon_L_hand_marker", out Transform hand)
                ? $"; {Vector3.Distance(hand.position, made[0].position) * 100f:0.0} cm from the idle left palm" : "";
            Debug.Log($"[Peacekeeper] Foregrip hand pose at {at * 100f} cm in weapon (handle foot {foot * 100f:0.0} cm, as if hung from {top * 100f}, handle down {VanillaGripFrame * Vector3.up}){idle}");
        }

        /// <summary>Gunsmith's magazine pin goes here (PeacekeeperGunsmithPins in the client looks it up by name).</summary>
        public const string MagazinePinMarker = "peacekeeper_magazine_pin";

        public static string PartPrefabPath(string attachment) => $"{PeacekeeperPaths.Root}/mod_peacekeeper_{attachment}.prefab";

        /// <summary>The mod items' own models: each attachment's faces round its root, with the PreviewPivot and switched-off
        /// collider the clip has. The magazines also get the patron transforms EFT puts the top rounds on.</summary>
        private static void BuildPartPrefabs(SrcModel gun, Dictionary<int, Material> materials)
        {
            foreach (var (name, _) in PeacekeeperClassic.Attachments)
            {
                int rootBone = gun.Bones.FindIndex(b => PeacekeeperClassic.AttachmentRoots.TryGetValue(b.Name, out string n) && n == name);
                // A magazine's fixed top round stays out, as the plain one's does (the real rounds stand in for it)
                int topRound = gun.BoneIndex(ExtBulletBone);
                List<SrcFace> faces = gun.Faces.Where(f => PartOf(f) == "att_" + name && !IsMagInnerWall(gun, f) && (topRound < 0 || FaceBone(gun, f) != topRound)).ToList();
                string path = PartPrefabPath(name);
                string prefabName = Path.GetFileNameWithoutExtension(path);
                Mesh mesh = null;
                List<int> mats = null;
                if (rootBone >= 0)
                    mesh = BuildMesh(gun, faces, rootBone, $"{prefabName}_mesh", out mats);
                if (mesh == null)
                {
                    Debug.LogError($"[Peacekeeper] No faces for the {name} attachment: no prefab");
                    continue;
                }
                var root = new GameObject(prefabName);
                try
                {
                    var lod = new GameObject($"{prefabName}_LOD0");
                    lod.transform.SetParent(root.transform, false);
                    lod.AddComponent<MeshFilter>().sharedMesh = mesh;
                    lod.AddComponent<MeshRenderer>().sharedMaterials = mats.Select(m => materials[m]).ToArray();
                    var box = lod.AddComponent<BoxCollider>();
                    box.center = mesh.bounds.center;
                    box.size = mesh.bounds.size;
                    box.enabled = false;
                    if (name.EndsWith("mag"))
                    {
                        // Its dark insides, behind its holes: the plain magazine's (they share the place)
                        AddMagInside(gun, gun.BoneIndex(ClipBone), root.transform, $"{prefabName}_hollow");
                        foreach (string patron in new[] { "patron_001", "patron_002" })
                        {
                            var p = new GameObject(patron).transform;
                            p.SetParent(root.transform, false);
                            p.localPosition = mesh.bounds.center;
                            p.localScale = Vector3.one * 0.01f;
                        }
                    }
                    var pivot = root.AddComponent<PreviewPivot>();
                    CopyFields(pivot, ComponentFields("PreviewPivot", "mag_saiga12", "mag_components.json"), _ => null);
                    pivot.pivotPosition = mesh.bounds.center;
                    AssetDatabase.DeleteAsset(path);
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    Debug.Log($"[Peacekeeper] Part prefab {path}: {faces.Count} faces, bounds {mesh.bounds.size}");
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        // ---------- Container (WeaponPrefab and friends) ----------

        private static void BuildContainer(GameObject weaponPrefab, AnimatorController controller, Dictionary<string, AudioClip> sounds)
        {
            var root = new GameObject(PeacekeeperPaths.ContainerName);
            try
            {
                // The original's automatic fire: a loop of shots at its own pace (the gun fires at the same 517 a
                // minute, so EFT's looping body stays in step) and the tail it ends on
                AudioClip[] shots = { sounds["silence"] }; // the client plays the shots (see NotetrackClips)
                AudioClip shot = shots[0];
                SoundBank body = BuildBank("peacekeeper_fire", 600f, shots);
                SoundBank tail = BuildBank("peacekeeper_tail", 600f, new[] { sounds["silence"] });
                SoundBank bodySilenced = BuildBank("peacekeeper_fire_silenced", 130f, shots);
                SoundBank tailSilenced = BuildBank("peacekeeper_tail_silenced", 130f, new[] { sounds["silence"] });

                Object Resolve(string r)
                {
                    if (r == null) return null;
                    if (r.StartsWith("GameObject:") && r.Contains(".generated")) return weaponPrefab;
                    if (r.StartsWith("SO:SoundBank:"))
                    {
                        string bank = r.Substring("SO:SoundBank:".Length);
                        return bank.EndsWith("tail_silenced") ? tailSilenced : bank.EndsWith("tail") ? tail : bank.EndsWith("silenced") ? bodySilenced : body;
                    }
                    if (r.StartsWith("MB:TransformLinks@")) return weaponPrefab.GetComponent<TransformLinks>();
                    if (r.StartsWith("Transform:")) return ResolveInRig(r, weaponPrefab.transform);
                    return null;
                }

                var wp = root.AddComponent<WeaponPrefab>();
                CopyFields(wp, ComponentFields("WeaponPrefab", "_container"), Resolve);
                wp._weaponObject = weaponPrefab;
                wp._weaponObjectSimple = weaponPrefab;
                wp._originalAnimatorController = controller;
                wp._animatorSimple = null;
                wp._animatorSpirit = null;
                wp._fastAnimatorControllerBinaryData = null;
                wp._avatar = null;
                wp.Colliders = new List<Collider>();
                wp.Renderers = new List<Renderer>();
                wp._originallyEnabledComponents = new List<Component>();
                wp.RegisteredComponentsToClean = new List<Component>();
                wp.PoolHistory = new List<string>();
                wp.Hierarchy = null;

                CopyFields(root.AddComponent<MuzzleManager>(), ComponentFields("MuzzleManager", "_container"), Resolve);
                CopyFields(root.AddComponent<ShellExtractionData>(), ComponentFields("ShellExtractionData", "_container"), Resolve);
                CopyFields(root.AddComponent<PreviewPivot>(), ComponentFields("PreviewPivot", "_container"), Resolve);

                var player = root.AddComponent<WeaponSoundPlayer>();
                CopyFields(player, ComponentFields("WeaponSoundPlayer", "_container"), Resolve);
                player.Body = body;
                player.Tail = tail;
                player.BodySilenced = bodySilenced;
                player.TailSilenced = tailSilenced;
                foreach (WeaponSoundPlayer_SoundElement e in player.AdditionalSounds)
                {
                    string clip = FoleyFor(e.EventName, out float volume);
                    e.SoundClips = new List<AudioClip> { sounds.TryGetValue(clip, out AudioClip c) ? c : sounds["silence"] };
                    e.Volume = volume;
                }
                foreach (var (sound, clip) in NotetrackClips)
                {
                    player.AdditionalSounds.Add(new WeaponSoundPlayer_SoundElement
                    {
                        EventName = "Snd" + sound, RollOff = 30, Volume = 1f,
                        SoundClips = new List<AudioClip> { sounds.TryGetValue(clip, out AudioClip c) ? c : sounds["silence"] },
                    });
                }
                player.MainSounds = player.MainSounds ?? new List<WeaponSoundPlayer_SoundElement>();
                foreach (WeaponSoundPlayer_SoundElement e in player.MainSounds)
                    e.SoundClips = new List<AudioClip> { shot };
                // Automatic: EFT loops the body sound while the trigger is held and cuts to the tail one beat after
                // the last shot (a single shot plays one beat of the loop, then the tail)
                player.Non_auto = 1;

                AssetDatabase.DeleteAsset(ContainerPrefabPath);
                PrefabUtility.SaveAsPrefabAsset(root, ContainerPrefabPath);
                Debug.Log($"[Peacekeeper] Container prefab {ContainerPrefabPath}: {player.AdditionalSounds.Count} foley events");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>The original's Peacekeeper foley for each of EFT's weapon sound events.</summary>
        private static string FoleyFor(string eventName, out float volume)
        {
            volume = 1f;
            switch (eventName)
            {
                case "SndDraw": return "fly_pk_bolt_release";
                case "SndHolster": volume = 0.5f; return "fly_pk_mag_in";
                case "SndMagOut": case "SndMagPullOut": case "SndMagOutAll": case "SndMagSbrosnik": return "fly_pk_mag_out";
                case "SndMagIn": return "fly_pk_mag_in";
                case "SndBoltOut": case "SndBoltOutSlow": case "SndBoltOutTry": return "fly_pk_bolt_back";
                case "SndBoltIn": return "fly_pk_bolt_release";
                // The fire mode switch: the game's own SCAR selector click (exported from its weapon bundle, 2026-12-14;
                // the mag-in clack it played before has two hits, which sounded like the click doubled)
                case "SndSelector": return "eft_scar_fireselector";
                case "SndMagHit": case "SndButton": case "SndModSwitch": volume = 0.5f; return "fly_pk_mag_in";
                // Empty trigger: EFT's own click (the Saiga's), exported from the game's audio bundle
                case "SndDryFire": case "SndMisfire": case "SndJam": return "eft_saiga_trigger_empty";
                default: return "silence";
            }
        }

        private static SoundBank BuildBank(string name, float rolloff, AudioClip[] clips)
        {
            string path = $"{PeacekeeperPaths.Generated}/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            var bank = ScriptableObject.CreateInstance<SoundBank>();
            bank.name = name;
            bank.BaseVolume = 1f;
            bank.BasePitch = 1f;
            bank.Rolloff = rolloff;
            bank.HasEnvironment = 1;
            bank._clipLiength = clips.Max(c => c.length);
            // Outdoor and indoor; close, distant and far (BlendOptions left empty: EFT then always uses the close set)
            bank.Environments = Enumerable.Range(0, 2).Select(_ => new SoundBank_EnvironmentVariety
            {
                Clips = Enumerable.Range(0, 3).Select(__ => new SoundBank_DistanceVarity { Clips = clips.ToList() }).ToList(),
            }).ToList();
            AssetDatabase.CreateAsset(bank, path);
            return bank;
        }

        // ---------- Sounds ----------

        private static Dictionary<string, AudioClip> ImportSounds()
        {
            // The original's Peacekeeper sounds, copied flat into sounds_source\ (tools\prepare_sounds.py)
            var sources = new List<string>();
            if (Directory.Exists(PeacekeeperPaths.SourceSoundDir))
                sources.AddRange(Directory.GetFiles(PeacekeeperPaths.SourceSoundDir, "*.wav"));
            foreach (string needed in new[] { "peacekeeper_shot", "peacekeeper_tail", "peacekeeper_pap_shot", "fly_pk_bolt_back", "fly_pk_bolt_release", "fly_pk_mag_out", "fly_pk_mag_in" })
            {
                if (!sources.Any(s => Path.GetFileNameWithoutExtension(s) == needed))
                    Debug.LogWarning($"[Peacekeeper] sound missing: {needed}.wav in {PeacekeeperPaths.SourceSoundDir}");
            }

            string silence = $"{PeacekeeperPaths.Audio}/silence.wav";
            if (!File.Exists(silence))
                File.WriteAllBytes(silence, SilentWav(0.05f));

            var clips = new Dictionary<string, AudioClip>();
            foreach (string source in sources)
            {
                string asset = $"{PeacekeeperPaths.Audio}/{Path.GetFileName(source)}";
                // Refreshed whenever the prepared sound changed (louder takes, 2026-11-15)
                if (!File.Exists(asset) || new FileInfo(asset).Length != new FileInfo(source).Length
                    || File.GetLastWriteTimeUtc(asset) < File.GetLastWriteTimeUtc(source))
                    File.Copy(source, asset, true);
            }

            // Replacements: a file in sounds_custom named like a sound (any format Unity imports) takes its place,
            // e.g. sounds_custom/peacekeeper_reload.mp3 replaces peacekeeper_reload
            var custom = new Dictionary<string, string>();
            if (Directory.Exists(PeacekeeperPaths.CustomSoundDir))
            {
                foreach (string file in Directory.GetFiles(PeacekeeperPaths.CustomSoundDir).Where(f => new[] { ".wav", ".mp3", ".ogg", ".aif", ".aiff" }.Contains(Path.GetExtension(f).ToLowerInvariant())))
                {
                    string asset = $"{PeacekeeperPaths.Audio}/custom_{Path.GetFileName(file)}";
                    File.Copy(file, asset, true);
                    custom[Path.GetFileNameWithoutExtension(file)] = asset;
                }
            }
            AssetDatabase.Refresh();
            foreach (string asset in Directory.GetFiles(PeacekeeperPaths.Audio).Where(f => !f.EndsWith(".meta") && !Path.GetFileName(f).StartsWith("custom_")))
            {
                string path = asset.Replace('\\', '/');
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null)
                    clips[Path.GetFileNameWithoutExtension(path)] = clip;
            }
            foreach (var (name, asset) in custom)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(asset);
                if (clip == null)
                    continue;
                clips[name] = clip;
                Debug.Log($"[Peacekeeper] Custom sound: {name} ({clip.length:F2}s)");
            }
            Debug.Log($"[Peacekeeper] {clips.Count} sounds");
            return clips;
        }

        private static byte[] SilentWav(float seconds)
        {
            const int rate = 22050;
            int samples = (int)(rate * seconds);
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + samples * 2);
                w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                w.Write(samples * 2);
                w.Write(new byte[samples * 2]);
                return ms.ToArray();
            }
        }

        // ---------- Materials ----------

        /// <summary>
        /// The Pack-a-Punched power cells (red): they ride on a switched-off renderer (peacekeeper_upgraded_materials) in the
        /// gun; the client swaps them in for the plain green ones on an upgraded gun, and back out.
        /// </summary>
        private static void AddUpgradedMaterials(SrcModel gun, Transform jgun)
        {
            var upgraded = new List<Material>();
            SrcMaterial power = gun.Materials.FirstOrDefault(m => m.Name == SourcePower);
            if (power != null)
                upgraded.Add(BuildMaterial(power, true));
            var go = new GameObject("peacekeeper_upgraded_materials");
            go.layer = jgun.gameObject.layer;
            go.transform.SetParent(jgun, false);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = upgraded.ToArray();
            r.enabled = false;
            Debug.Log($"[Peacekeeper] Upgraded materials: {string.Join(", ", upgraded.Select(m => m.name))}");
        }

        /// <summary>Glow of the power cells: the plain gun's green, the Pack-a-Punched gun's red.</summary>
        public static Color PowerGlow(bool upgraded) => upgraded ? new Color(1f, 0.12f, 0.08f) * 2.2f : new Color(0.25f, 1f, 0.2f) * 2.2f;

        // Standard (Specular setup) with EFT's weapon mark, so the weapon camo mod can paint the gun (PeacekeeperWeapon.shader)
        private static Shader WeaponShader => AssetDatabase.LoadAssetAtPath<Shader>("Assets/Peacekeeper/PeacekeeperWeapon.shader")
            ?? throw new FileNotFoundException("PeacekeeperWeapon.shader");

        /// <summary>
        /// Standard (Specular setup) from the converted per-material maps (_c colour, _n normal, _s specular with _g
        /// gloss in its alpha, _o occlusion). The power cells glow (emission) and keep their look on the PaP gun.
        /// </summary>
        public static Material BuildMaterial(SrcMaterial m, bool upgraded)
        {
            string path = $"{PeacekeeperPaths.Materials}/{AssetName(m.Name)}{(upgraded ? "_up" : "")}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(WeaponShader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = WeaponShader; // one left by an earlier import was on Unity's own
            mat.SetTexture("_EmissionMap", null);
            mat.SetColor("_EmissionColor", Color.black);
            mat.DisableKeyword("_EMISSION");

            string dir = upgraded && m.Name == SourcePower ? PeacekeeperClassic.UpgModelDir : PeacekeeperClassic.ModelDir;
            string folderName = upgraded && m.Name == SourcePower ? m.Name + "_upg" : m.Name;
            string folder = Path.Combine(dir, "_images", folderName);
            string albedo = FindBySuffix(folder, "_c.png");
            mat.SetTexture("_MainTex", albedo != null ? ImportTexture(albedo, TextureImporterType.Default, true) : null);
            // The magazine's witness holes cut through (tools/make_mag_holes.py): its colour map with alpha 0 in the holes
            string holes = FindBySuffix(folder, MagHolesFile);
            if (holes != null)
                mat.SetTexture("_MainTex", ImportFresh(holes));
            mat.color = Color.white;
            string normal = FindBySuffix(folder, "_n.png");
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", ImportTexture(normal, TextureImporterType.NormalMap, false));
                mat.EnableKeyword("_NORMALMAP");
            }
            // Specular and gloss from the original's own maps (the converter only bakes flat values for these, which
            // left the gun matte and burnt-looking), the baked flat ones as a fallback
            string spec = PeacekeeperClassic.OriginalImage(m.Name, "_s") ?? FindBySuffix(folder, "_s.png");
            if (spec != null)
            {
                mat.SetTexture("_SpecGlossMap", BuildSpecGloss(spec, PeacekeeperClassic.OriginalImage(m.Name, "_g") ?? FindBySuffix(folder, "_g.png")));
                mat.SetFloat("_GlossMapScale", 1f);
                mat.EnableKeyword("_SPECGLOSSMAP");
            }
            string occlusion = FindBySuffix(folder, "_o.png");
            if (occlusion != null)
                mat.SetTexture("_OcclusionMap", ImportTexture(occlusion, TextureImporterType.Default, false));

            if (m.Name == SourcePower)
            {
                // The cells' colour map is a flat dark green: the glow is the whole look
                mat.color = upgraded ? new Color(0.5f, 0.08f, 0.06f) : new Color(0.12f, 0.5f, 0.1f);
                SetEmission(mat, null, PowerGlow(upgraded));
                KeepLook(mat);
            }
            else if (holes != null)
            {
                // The holes: cut out (see MagHolesFile)
                MakeCutout(mat, 0.5f);
            }
            else if (m.Name.Contains("decal"))
            {
                // The markings: cut out by the colour map's alpha
                MakeCutout(mat, 0.5f);
            }
            else
            {
                mat.renderQueue = -1; // the shader's own
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>First synthetic material index: the bare-metal overlay copies of the body materials, by index.</summary>
        private const int MetalMaterialBase = 1000;

        /// <summary>
        /// Pack-a-Punch paints whole materials, but the Peacekeeper's materials mix painted panels with bare metal. The
        /// original's own camo reveal map (_r: white where its camo goes) marks the metal: every face that touches
        /// metal is drawn a second time, over the painted one, with a copy of its material whose colour map is cut out
        /// to the metal only (alpha = 1 - reveal). The cut-out copy sits in the alpha-test queue, which PaP leaves alone,
        /// so on a Pack-a-Punched gun the metal shows through the camo pixel for pixel; on a plain gun the two match.
        /// Returns the reveal maps (readable), by the model's material index, for the face test.
        /// </summary>
        private static Dictionary<int, Texture2D> BuildMetalMaterials(SrcModel gun, Dictionary<int, Material> materials)
        {
            var reveals = new Dictionary<int, Texture2D>();
            for (int m = 0; m < gun.Materials.Count; m++)
            {
                string revealPath = PeacekeeperClassic.OriginalImage(gun.Materials[m].Name, "_r");
                string albedoPath = FindBySuffix(Path.Combine(PeacekeeperClassic.ModelDir, "_images", gun.Materials[m].Name), "_c.png");
                if (revealPath == null || albedoPath == null || !materials.TryGetValue(m, out Material body))
                    continue;
                var reveal = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                reveal.LoadImage(File.ReadAllBytes(revealPath));
                reveals[m] = reveal;

                string texPath = $"{PeacekeeperPaths.Textures}/{body.name}_metal_c.png";
                // The magazine's holes stay holes in the metal over it too (the overlay would close them again)
                string holesPath = FindBySuffix(Path.GetDirectoryName(albedoPath), MagHolesFile);
                if (holesPath != null)
                    albedoPath = holesPath;
                if (!File.Exists(texPath) || File.GetLastWriteTimeUtc(texPath) < File.GetLastWriteTimeUtc(albedoPath))
                {
                    var albedo = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                    albedo.LoadImage(File.ReadAllBytes(albedoPath));
                    int w = albedo.width, h = albedo.height;
                    Color[] pixels = albedo.GetPixels();
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                            pixels[y * w + x].a = (holesPath != null ? pixels[y * w + x].a : 1f) * (1f - reveal.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h).r);
                    albedo.SetPixels(pixels);
                    File.WriteAllBytes(texPath, albedo.EncodeToPNG());
                    Object.DestroyImmediate(albedo);
                    AssetDatabase.ImportAsset(texPath);
                    var importer = (TextureImporter)AssetImporter.GetAtPath(texPath);
                    importer.sRGBTexture = true;
                    importer.alphaIsTransparency = false;
                    importer.maxTextureSize = 4096;
                    importer.SaveAndReimport();
                }
                string matPath = $"{PeacekeeperPaths.Materials}/{body.name}_metal.mat";
                AssetDatabase.DeleteAsset(matPath);
                var metal = new Material(body) { name = body.name + "_metal" };
                metal.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
                MakeCutout(metal, 0.5f);
                AssetDatabase.CreateAsset(metal, matPath);
                materials[MetalMaterialBase + m] = metal;
            }
            return reveals;
        }

        /// <summary>A face touching bare metal: any corner or its middle on black in the reveal map.</summary>
        private static bool TouchesMetal(SrcFace f, Texture2D reveal)
        {
            float u = 0f, v = 0f;
            foreach (SrcCorner c in f.Corners)
            {
                if (reveal.GetPixelBilinear(c.U, 1f - c.V).r < 0.5f)
                    return true;
                u += c.U;
                v += c.V;
            }
            return reveal.GetPixelBilinear(u / 3f, 1f - v / 3f).r < 0.5f;
        }

        /// <summary>
        /// Out of Pack-a-Punch's reach (see <see cref="KeepLookQueue"/>). Unity puts an opaque Standard material back
        /// in the shader's own queue whenever it validates it, so a custom queue alone never reached the bundle; a
        /// cutout that clips nothing keeps the alpha-test queue and draws exactly like the opaque one.
        /// </summary>
        private static void KeepLook(Material mat) => MakeCutout(mat, 0f);

        private static void MakeCutout(Material mat, float cutoff)
        {
            mat.SetFloat("_Mode", 1f);
            mat.SetFloat("_Cutoff", cutoff);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
            mat.SetInt("_ZWrite", 1);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHABLEND_ON");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }

        private static string FindBySuffix(string dir, string suffix) =>
            Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + suffix).FirstOrDefault(f => !Path.GetFileName(f).StartsWith("$")) : null;

        private static void SetEmission(Material mat, Texture2D map, Color color)
        {
            mat.SetTexture("_EmissionMap", map);
            mat.SetColor("_EmissionColor", color);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            mat.EnableKeyword("_EMISSION");
        }

        private static void MakeTransparent(Material mat, float alpha)
        {
            mat.SetFloat("_Mode", 2f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.renderQueue = 3000;
            Color c = mat.color;
            c.a = alpha;
            mat.color = c;
        }

        /// <summary>Prefers the port's full-resolution "_-g" maps over the "~-g" previews.</summary>
        private static string Pick(string dir, string suffix)
        {
            if (!Directory.Exists(dir))
                return null;
            string[] files = Directory.GetFiles(dir, "*" + suffix).Where(f => !Path.GetFileName(f).StartsWith("$")).ToArray();
            return files.FirstOrDefault(f => Path.GetFileName(f).StartsWith("_-")) ?? files.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }

        private static string Largest(string dir, string suffix) =>
            Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + suffix).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() : null;

        private static string FindContaining(string dir, string part) =>
            Directory.Exists(dir) ? Directory.GetFiles(dir, "*.png").FirstOrDefault(f => Path.GetFileName(f).Contains(part)) : null;

        private static Texture2D ImportTexture(string source, TextureImporterType type, bool srgb)
        {
            if (!File.Exists(source))
                return null;
            string assetPath = $"{PeacekeeperPaths.Textures}/{Path.GetFileName(source).Replace("&", "_").Replace("$", "_").Replace("~", "_")}";
            if (!File.Exists(assetPath))
            {
                File.Copy(source, assetPath);
                AssetDatabase.ImportAsset(assetPath);
            }
            var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            if (importer.textureType != type || importer.sRGBTexture != srgb || importer.maxTextureSize != 4096)
            {
                importer.textureType = type;
                importer.sRGBTexture = srgb;
                importer.maxTextureSize = 4096; // the port's full-resolution maps: 2K read pixelated in first person
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private const int EmissiveSize = 1024;

        /// <summary>
        /// The original's glow maps are small (the grille sections' is 128x128) and compressed they read as a grid of pixels up
        /// close. Imported as a smooth copy instead: upscaled bilinearly to <see cref="EmissiveSize"/>, blurred by
        /// about one source pixel so no texel edges remain, and stored uncompressed with trilinear filtering.
        /// </summary>
        private static Texture2D ImportEmissive(string source)
        {
            if (source == null || !File.Exists(source))
                return null;
            string assetPath = $"{PeacekeeperPaths.Textures}/{Path.GetFileNameWithoutExtension(source).Replace("&", "_").Replace("$", "_").Replace("~", "_")}_smooth.png";
            if (!File.Exists(assetPath))
            {
                var src = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                src.LoadImage(File.ReadAllBytes(source));
                int size = Mathf.Max(EmissiveSize, Mathf.Max(src.width, src.height));
                int radius = Mathf.Max(1, size / Mathf.Max(src.width, src.height) / 2);
                var up = new Color[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        up[y * size + x] = src.GetPixelBilinear((x + 0.5f) / size, (y + 0.5f) / size);
                Color[] smooth = BoxBlur(BoxBlur(up, size, radius, true), size, radius, false);
                var dst = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
                dst.SetPixels(smooth);
                File.WriteAllBytes(assetPath, dst.EncodeToPNG());
                AssetDatabase.ImportAsset(assetPath);
            }
            var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            if (importer.textureCompression != TextureImporterCompression.Uncompressed || importer.filterMode != FilterMode.Trilinear)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.maxTextureSize = 4096;
                importer.mipmapEnabled = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 4;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        /// <summary>One pass of a box blur, across rows or down columns (edges clamp).</summary>
        private static Color[] BoxBlur(Color[] pixels, int size, int radius, bool horizontal)
        {
            var result = new Color[pixels.Length];
            float weight = 1f / (radius * 2 + 1);
            for (int a = 0; a < size; a++)
            {
                for (int b = 0; b < size; b++)
                {
                    Color sum = Color.clear;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int c = Mathf.Clamp(b + k, 0, size - 1);
                        sum += horizontal ? pixels[a * size + c] : pixels[c * size + a];
                    }
                    result[horizontal ? a * size + b : b * size + a] = sum * weight;
                }
            }
            return result;
        }

        /// <summary>Standard (Specular setup) reads smoothness from the specular map's alpha, so pack _g into _s.a.</summary>
        private static Texture2D BuildSpecGloss(string specSource, string glossSource)
        {
            string assetPath = $"{PeacekeeperPaths.Textures}/{Path.GetFileNameWithoutExtension(specSource).Replace("&", "_").Replace("$", "_").Replace("~", "_")}_sg.png";
            if (!File.Exists(assetPath))
            {
                var spec = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                spec.LoadImage(File.ReadAllBytes(specSource));
                Texture2D gloss = null;
                if (glossSource != null)
                {
                    gloss = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    gloss.LoadImage(File.ReadAllBytes(glossSource));
                }
                int w = spec.width, h = spec.height;
                Color[] pixels = spec.GetPixels();
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        pixels[i].a = gloss != null ? gloss.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h).r : 0.4f;
                    }
                }
                spec.SetPixels(pixels);
                File.WriteAllBytes(assetPath, spec.EncodeToPNG());
                Object.DestroyImmediate(spec);
                if (gloss != null)
                    Object.DestroyImmediate(gloss);
                AssetDatabase.ImportAsset(assetPath);
                var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
                importer.maxTextureSize = 4096;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        // ---------- Copying the Saiga's component values ----------

        /// <summary>The dumped fields of the Saiga component of this class whose owner path contains <paramref name="ownerPart"/>.</summary>
        private static object ComponentFields(string cls, string ownerPart, string file = "saiga_components.json")
        {
            object all = MiniJson.Parse(File.ReadAllText(PeacekeeperPaths.Reference(file)));
            object entry = all.Arr().FirstOrDefault(c => c.Str("class") == cls && c.Str("owner").Contains(ownerPart));
            if (entry == null)
                throw new InvalidOperationException($"No {cls} on {ownerPart} in {file}");
            return entry.Get("fields");
        }

        /// <summary>Saiga rig paths are "Transform:weapon_..._10_12g.generated/a/b"; ours are the same below the root.</summary>
        private static Object ResolveInRig(string reference, Transform root)
        {
            if (reference == null || !reference.StartsWith("Transform:"))
                return null;
            string path = reference.Substring("Transform:".Length);
            int slash = path.IndexOf('/');
            if (slash < 0)
                return path.EndsWith(".generated") ? root : null;
            return root.Find(path.Substring(slash + 1));
        }

        /// <summary>
        /// Fills a stub's serialized fields from a dumped component: values by name, nested classes and lists
        /// recursively, object references through <paramref name="resolve"/> (unknown ones become null).
        /// </summary>
        public static void CopyFields(object target, object json, Func<string, Object> resolve)
        {
            foreach (FieldInfo field in target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object value = json.Get(field.Name);
                if (value == null && !(json is Dictionary<string, object> d && d.ContainsKey(field.Name)))
                    continue;
                field.SetValue(target, Convert(value, field.FieldType, resolve));
            }
        }

        private static object Convert(object value, Type type, Func<string, Object> resolve)
        {
            if (typeof(Object).IsAssignableFrom(type))
            {
                Object o = value is Dictionary<string, object> r ? resolve(r.Str("ref")) : null;
                return o != null && type.IsInstanceOfType(o) ? o : null;
            }
            if (value == null)
                return type.IsValueType ? Activator.CreateInstance(type) : null;
            if (type == typeof(string)) return value as string ?? "";
            if (type == typeof(float)) return (float)(double)value;
            if (type == typeof(double)) return (double)value;
            if (type == typeof(int)) return (int)(long)(double)value;
            if (type == typeof(uint)) return (uint)(long)(double)value;
            if (type == typeof(long)) return (long)(double)value;
            if (type == typeof(short)) return (short)(double)value;
            if (type == typeof(ushort)) return (ushort)(double)value;
            if (type == typeof(byte)) return value is bool b ? (byte)(b ? 1 : 0) : (byte)(double)value;
            if (type == typeof(sbyte)) return (sbyte)(double)value;
            if (type == typeof(bool)) return value is bool bb ? bb : (double)value != 0;
            if (type == typeof(Vector2)) return new Vector2(value.Num("x"), value.Num("y"));
            if (type == typeof(Vector3)) return new Vector3(value.Num("x"), value.Num("y"), value.Num("z"));
            if (type == typeof(Vector4)) return new Vector4(value.Num("x"), value.Num("y"), value.Num("z"), value.Num("w"));
            if (type == typeof(Quaternion)) return new Quaternion(value.Num("x"), value.Num("y"), value.Num("z"), value.Num("w"));
            if (type == typeof(Color)) return new Color(value.Num("r"), value.Num("g"), value.Num("b"), value.Num("a"));
            if (type == typeof(LayerMask)) return (LayerMask)value.Int("m_Bits");
            if (type == typeof(AnimationCurve))
            {
                var keys = (value.Get("m_Curve") as List<object> ?? new List<object>())
                    .Select(k => new Keyframe(k.Num("time"), k.Num("value"), k.Num("inSlope"), k.Num("outSlope"), k.Num("inWeight"), k.Num("outWeight"))).ToArray();
                return new AnimationCurve(keys);
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type element = type.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(type);
                if (value is List<object> items)
                    foreach (object item in items)
                        list.Add(Convert(item, element, resolve));
                return list;
            }
            if (type.IsClass || (type.IsValueType && !type.IsPrimitive))
            {
                object instance = Activator.CreateInstance(type);
                if (value is Dictionary<string, object>)
                    CopyFields(instance, value, resolve);
                return instance;
            }
            return null;
        }
    }
}
