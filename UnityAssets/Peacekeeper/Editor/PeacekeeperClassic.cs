using System.Collections.Generic;
using System.IO;
using System.Linq;
using Peacekeeper.ModelFormats;
using Peacekeeper.SEFormats;
using UnityEngine;

namespace Peacekeeper.Editor
{
    /// <summary>
    /// The original's HD Peacekeeper: the view model and its viewmodel animations, exported with GrayWolf as .cast and
    /// turned into SEModel / SEAnim by 99_Tools\cast_to_se.py (into the repo's source\ folder, kept out of git), then into
    /// the same <see cref="SrcModel"/> / <see cref="SrcAnim"/> the rest of the import (rig, retarget, controller) shares.
    ///
    /// The SEAnims hold each bone's transform relative to its parent but no hierarchy, and leave out the view
    /// bones above the arms. The hierarchy and the rest pose of anything an animation doesn't key come from the original's
    /// arms rig (am_t5_thundergun: same bone names) for the arms and view, and from the HD model for the gun's parts.
    /// All maths here is in the original game space; Unity's Quaternion and Vector3 are used as plain maths.
    /// </summary>
    public static class PeacekeeperClassic
    {
        public const string ModelName = "wpn_t7_loot_ar_peacekeeper_view";
        public const string UpgModelName = "wpn_t7_loot_ar_peacekeeper_view"; // no separate upgraded model

        /// <summary>
        /// The original's magazine is a model of its own (tag_clip, with the top round on tag_bullet), which the game hangs on
        /// the gun; the gun model has no tag_clip. It's merged into the gun model as a tag_clip under tag_weapon, at the mag
        /// well in front of the trigger guard (found by drawing the gun's side view with the mag at candidate spots,
        /// 2026-12-13; the reload animations key tag_clip as an offset from there).
        /// </summary>
        public const string MagModelName = "wpn_t7_loot_ar_peacekeeper_mag_view";
        private static readonly Vector3 MagAtCm = new Vector3(14.5f, 0f, 4.5f);
        public static string MagModelFile => Path.Combine(SourceDir, MagModelName, MagModelName + "_LOD0.semodel");
        public static string SourceDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../source"));
        public static string ModelDir => Path.Combine(SourceDir, ModelName);
        public static string ModelFile => Path.Combine(ModelDir, ModelName + "_LOD0.semodel");
        public static string UpgModelDir => Path.Combine(SourceDir, UpgModelName);
        public static string AnimDir => Path.Combine(SourceDir, "anims");

        /// <summary>The GrayWolf export's original images (the KZ_GRAYWOLF_ROOT user variable).</summary>
        public static string OriginalImages => @"E:\GrayWolf\Peacekeeper\bo3\images";

        /// <summary>
        /// The original image behind one of the model's materials ("mtl_wpn_..._1" + "_s" -> images\i_wpn_..._1_s.png),
        /// or null: specular (_s), gloss (_g) and the camo reveal map (_r).
        /// </summary>
        public static string OriginalImage(string material, string suffix)
        {
            if (!material.StartsWith("mtl_"))
                return null;
            string path = Path.Combine(OriginalImages, "i_" + material.Substring(4) + suffix + ".png");
            return File.Exists(path) ? path : null;
        }

        /// <summary>The gun attaches to the right hand's weapon tag with no offset, as in every the original game viewmodel.</summary>
        private const string GunParent = "tag_weapon_right";

        /// <summary>Materials left out: the camo paint overlays (see-through until a camo is applied, which we don't).</summary>
        private static bool Skipped(string material) => material.StartsWith("mtl_wpn_t7_paint_");

        public static SrcModel LoadModel(string file = null)
        {
            var model = new SrcModel();
            SEModel gunSe = SEModel.Load(file ?? ModelFile);
            if (file == null)
                BoreGun(gunSe);
            Append(model, gunSe, Vector3.zero, -1);
            if (file == null && File.Exists(MagModelFile))
                Append(model, SEModel.Load(MagModelFile), MagAtCm / 2.54f, 0);
            else if (file == null)
                Debug.LogError($"[Peacekeeper] No magazine model at {MagModelFile}");
            if (file == null)
                AppendAttachments(model);
            return model;
        }

        // The bore's line in the gun model (cm): tag_barrel and tag_flash sit on it, the handguard's tag 0.43 cm above
        public const float BoreZ = 8.76f;
        private const float HandguardTagZ = 9.19f;
        // Along it: the round's tip in the chamber (its head at PeacekeeperImporter.ChamberHead, 12.8, a 5.56 is 5.74 long),
        // the plain barrel's back end and its crown
        private const float ChamberTip = 18.6f, BarrelBack = 32.69f, BarrelCrown = 46.91f;

        /// <summary>
        /// The gun's own bore, from the chamber to the crown (user, 2026-12-14: "looking down the barrel of the gun model i
        /// cant see down to the bullet"): what crosses it in front of the chamber is cut away (the handguard's inner
        /// walls, the barrel's back end and its closed crown) and it's lined: the receiver's stretch on tag_weapon (always
        /// shown), the barrel's on tag_barrel (hidden with the plain barrel when the long one is fitted, which has its own).
        /// </summary>
        private static void BoreGun(SEModel se)
        {
            int weapon = se.Bones.FindIndex(b => b.Name == "tag_weapon"), barrel = se.Bones.FindIndex(b => b.Name == "tag_barrel");
            if (weapon < 0 || barrel < 0)
            {
                Debug.LogWarning("[Peacekeeper] Bore (gun): no tag_weapon or tag_barrel; not bored");
                return;
            }
            PeacekeeperBore.BoreLine(se, "gun", 0f, BoreZ, ChamberTip - 2f, BarrelCrown + 0.6f,
                (ChamberTip, BarrelBack, weapon), (BarrelBack, BarrelCrown, barrel));
        }

        // ---------- The original's attachments ----------

        /// <summary>
        /// The original's Peacekeeper attachments (attach_t7_loot_ar_peacekeeper_*_view, converted into source\attachments\ with
        /// cast_to_se.py --keep-colour --size 1024). Each model is built round its own root at the origin, and that root
        /// goes on the gun tag named here (checked by drawing each one on the gun with tools\attach_fit.py, 2026-12-13):
        /// the silencer sleeves the muzzle at tag_flash, the foregrip takes the angled handstop's place at tag_handstop and
        /// the laser hangs off the handguard's side from tag_handguard. The extended magazine rides tag_clip: the animations
        /// key its root (tag_ext_mag_attach_animate) exactly as they key tag_clip. The two dual (fast) magazines and their
        /// coupler are left out (user, 2026-12-13: "remove the fast mags").
        /// </summary>
        public static readonly (string name, string tag)[] Attachments =
        {
            ("barrel", "tag_barrel"), ("silencer", "tag_flash"), ("handguard", "tag_handguard"), ("dbal", "tag_handguard"),
            ("foregrip", "tag_handstop"), ("stock", "tag_stock"), ("grip", "tag_grip"), ("upper", "tag_upper"),
            ("bolt", "tag_bolt_animate"), ("ext_mag", ClipTag),
        };

        public const string ClipTag = "tag_clip";

        /// <summary>
        /// Where a magazine that isn't the original's (any the M4A1 takes) sits, in tag_clip's frame: EFT hangs it on
        /// mod_magazine, which rides the clip at this offset (PeacekeeperRetarget). Worked out from EFT's Colt AR-15
        /// magazine (its root at the top front of the body, +Y up, +Z forward) against the clip: the body's top at the
        /// clip's top (inside the well), centred fore and aft on it, square to the gun (2026-12-13).
        /// </summary>
        public static readonly Vector3 MagazineFitPosition = new Vector3(0.0281f, 0f, -0.0283f);

        /// <summary>
        /// The slot's turn in tag_clip's frame. A magazine's model hangs in the slot turned Euler(90, 0, 0) (EFT's
        /// SlotView.InsertItem does that to every mod), so the slot itself is square to the weapon bone, as the M4A1's and
        /// the SCAR's are: the magazine's up then lies along the clip's -Z and its forward along the clip's +X. (Until
        /// 2026-12-14 the slot carried that 90 degrees itself, and with EFT's on top the M4A1's magazines lay back along the gun.)
        /// </summary>
        public static readonly Quaternion MagazineFitRotation = Quaternion.LookRotation(Vector3.right, Vector3.back) * Quaternion.Euler(-90f, 0f, 0f);

        /// <summary>How EFT turns every mod's model in its slot (SlotView.InsertItem, for a model without a ModPlacer).</summary>
        public static readonly Quaternion ModInSlot = Quaternion.Euler(90f, 0f, 0f);
        private const string AttachmentPrefix = "attach_t7_loot_ar_peacekeeper_";

        public static string AttachmentFile(string name) =>
            Path.Combine(SourceDir, "attachments", $"{AttachmentPrefix}{name}_view", $"{AttachmentPrefix}{name}_view_LOD0.semodel");

        /// <summary>Attachment name by the name of its root bone in the loaded gun model.</summary>
        public static readonly Dictionary<string, string> AttachmentRoots = new Dictionary<string, string>();

        private static void AppendAttachments(SrcModel model)
        {
            AttachmentRoots.Clear();
            foreach (var (name, tag) in Attachments)
            {
                string path = AttachmentFile(name);
                int at = model.BoneIndex(tag);
                if (!File.Exists(path) || at < 0)
                {
                    Debug.LogWarning($"[Peacekeeper] Attachment {name} left out: {(at < 0 ? "no " + tag + " on the gun" : "no model at " + path)}");
                    continue;
                }
                SEModel se = SEModel.Load(path);
                // The suppressor bored through, so it can be seen through (PeacekeeperBore)
                if (name == "silencer")
                    PeacekeeperBore.Bore(se);
                // The long barrel bored through from its back end to its crown, the handguard where it crosses the bore
                // (both built round their tag, which is on the bore's line or just above it: see BoreGun)
                else if (name == "barrel")
                    PeacekeeperBore.BoreLine(se, "long barrel", 0f, 0f, -30f, 12f, (-27.3f, 9.17f, 0));
                else if (name == "handguard")
                    PeacekeeperBore.BoreLine(se, "handguard", 0f, BoreZ - HandguardTagZ, -30f, 30f);
                int root = model.Bones.Count;
                // The root sits where the tag sits, under the tag's own parent: the animations key the moving roots as
                // offsets from that rest spot, the same way they key the tags (tag_clip, tag_bolt_animate)
                SrcVec p = model.Bones[at].Rest.Pos;
                Append(model, se, new Vector3(p.X, p.Y, p.Z), model.Bones[at].Parent);
                // The grip's root has no tag name in the export (bone_75)
                if (!model.Bones[root].Name.StartsWith("tag_"))
                    model.Bones[root].Name = $"tag_{name}_attach";
                AttachmentRoots[model.Bones[root].Name] = name;
            }
        }

        /// <summary>
        /// Adds a model's bones, meshes and materials, moved by <paramref name="at"/> (inches); its root bones hang under
        /// bone <paramref name="rootParent"/> (-1: none).
        /// </summary>
        private static void Append(SrcModel model, SEModel se, Vector3 at, int rootParent)
        {
            int boneBase = model.Bones.Count;
            // Materials by name: an attachment that shares one of the gun's (the decals, the mag's body) uses the gun's
            var materialIndex = new int[se.Materials.Count];
            for (int i = 0; i < se.Materials.Count; i++)
            {
                SEMaterial m = se.Materials[i];
                materialIndex[i] = model.Materials.FindIndex(x => x.Name == m.Name);
                if (materialIndex[i] < 0)
                {
                    materialIndex[i] = model.Materials.Count;
                    model.Materials.Add(new SrcMaterial { Name = m.Name, Type = "", Image = m.DiffuseMap });
                }
            }
            foreach (SEBone b in se.Bones)
            {
                var q = new Quaternion(b.GlobalRotation.X, b.GlobalRotation.Y, b.GlobalRotation.Z, b.GlobalRotation.W);
                model.Bones.Add(new SrcBone { Name = b.Name, Parent = b.Parent < 0 ? rootParent : b.Parent + boneBase, Rest = Pose(V(b.GlobalPosition) + at, q) });
            }
            foreach (SEMesh m in se.Meshes)
            {
                int material = (m.MaterialIndices.Length > 0 ? m.MaterialIndices[0] : 0);
                if (material < se.Materials.Count && Skipped(se.Materials[material].Name))
                    continue;
                material = materialIndex[material];
                int baseIndex = model.Vertices.Count;
                for (int v = 0; v < m.VertexCount; v++)
                {
                    var vertex = new SrcVertex { Pos = (V(m.Positions[v]) + at).ToSrcVec() };
                    for (int i = 0; i < m.MaxInfluence; i++)
                    {
                        float w = m.WeightValues[v * m.MaxInfluence + i];
                        if (w > 0f)
                            vertex.Weights.Add((m.WeightBones[v * m.MaxInfluence + i] + boneBase, w));
                    }
                    if (vertex.Weights.Count == 0)
                        vertex.Weights.Add((boneBase, 1f));
                    model.Vertices.Add(vertex);
                }
                for (int f = 0; f < m.Faces.Length; f += 3)
                {
                    var face = new SrcFace { Material = material };
                    for (int c = 0; c < 3; c++)
                    {
                        int v = m.Faces[f + c];
                        face.Corners[c] = new SrcCorner
                        {
                            Vertex = baseIndex + v,
                            Normal = m.Normals != null ? new SrcVec { X = m.Normals[v].X, Y = m.Normals[v].Y, Z = m.Normals[v].Z } : new SrcVec { Z = 1 },
                            U = m.UVs != null ? m.UVs[v * 2] : 0f,
                            V = m.UVs != null ? m.UVs[v * 2 + 1] : 0f,
                        };
                    }
                    model.Faces.Add(face);
                }
            }
        }

        /// <summary>An HD viewmodel animation as world poses per frame, with its notetracks.</summary>
        public static SrcAnim LoadAnim(string name, SrcModel gun, SrcModel bind, out List<(int frame, string note)> notes)
        {
            SEAnim se = SEAnim.Load(Path.Combine(AnimDir, name + ".seanim"));
            notes = se.Notes;

            // Hierarchy and rest (local) transforms: the original's rig for arms and view, the HD model for the gun
            var parent = new Dictionary<string, string>();
            var restLocal = new Dictionary<string, (Vector3 p, Quaternion q)>();
            AddRig(bind, parent, restLocal);
            AddRig(gun, parent, restLocal);
            string gunRoot = gun.Bones[0].Name;
            parent[gunRoot] = GunParent;
            restLocal[gunRoot] = (Vector3.zero, Quaternion.identity);

            var tracks = se.Bones.ToDictionary(b => b.Name, b => b);
            // The gun's moving parts (pump, drums, arms, switches...) have their positions keyed as offsets from their
            // rest position on the model (the pump's slide on a shot is -8 from ~0); everything else is keyed in full
            var offsetKeyed = new HashSet<string>(gun.Bones.Skip(1).Select(b => b.Name));
            List<string> parts = parent.Keys.Union(parent.Values).Union(tracks.Keys).Distinct().ToList();
            var anim = new SrcAnim { FrameRate = se.FrameRate > 0 ? se.FrameRate : 30f, Parts = parts };

            for (int f = 0; f < Mathf.Max(1, se.FrameCount); f++)
            {
                var world = new Dictionary<string, (Vector3 p, Quaternion q)>();
                (Vector3 p, Quaternion q) World(string bone)
                {
                    if (world.TryGetValue(bone, out var w))
                        return w;
                    (Vector3 p, Quaternion q) local = restLocal.TryGetValue(bone, out var rest) ? rest : (Vector3.zero, Quaternion.identity);
                    if (tracks.TryGetValue(bone, out SEAnimBone track))
                    {
                        bool offset = offsetKeyed.Contains(bone);
                        if (track.Positions.Count > 0)
                            local.p = offset ? local.p + Sample(track.Positions, f) : Sample(track.Positions, f);
                        // Rotations are full transforms for every bone (the angled ammo arms are keyed at their rest angle)
                        if (track.Rotations.Count > 0)
                            local.q = Sample(track.Rotations, f);
                    }
                    if (parent.TryGetValue(bone, out string up))
                    {
                        var pw = World(up);
                        w = (pw.p + pw.q * local.p, (pw.q * local.q).normalized);
                    }
                    else
                    {
                        w = local; // the view root
                    }
                    world[bone] = w;
                    return w;
                }
                anim.Frames.Add(parts.Select(b => { var w = World(b); return Pose(w.p, w.q); }).ToArray());
            }
            return anim;
        }

        private static void AddRig(SrcModel model, Dictionary<string, string> parent, Dictionary<string, (Vector3, Quaternion)> restLocal)
        {
            foreach (SrcBone b in model.Bones)
            {
                (Vector3 p, Quaternion q) = FromPose(b.Rest);
                if (b.Parent >= 0)
                {
                    SrcBone up = model.Bones[b.Parent];
                    (Vector3 pp, Quaternion pq) = FromPose(up.Rest);
                    Quaternion inv = Quaternion.Inverse(pq);
                    parent[b.Name] = up.Name;
                    restLocal[b.Name] = (inv * (p - pp), (inv * q).normalized);
                }
                else if (!restLocal.ContainsKey(b.Name))
                {
                    restLocal[b.Name] = (p, q);
                }
            }
        }

        private static Vector3 Sample(List<SEKey<SEVec3>> keys, int frame)
        {
            int i = keys.FindLastIndex(k => k.Frame <= frame);
            if (i < 0) return V(keys[0].Value);
            if (i == keys.Count - 1 || keys[i].Frame == frame) return V(keys[i].Value);
            float t = (frame - keys[i].Frame) / (float)(keys[i + 1].Frame - keys[i].Frame);
            return Vector3.Lerp(V(keys[i].Value), V(keys[i + 1].Value), t);
        }

        private static Quaternion Sample(List<SEKey<SEQuat>> keys, int frame)
        {
            int i = keys.FindLastIndex(k => k.Frame <= frame);
            if (i < 0) return Q(keys[0].Value);
            if (i == keys.Count - 1 || keys[i].Frame == frame) return Q(keys[i].Value);
            float t = (frame - keys[i].Frame) / (float)(keys[i + 1].Frame - keys[i].Frame);
            return Quaternion.Slerp(Q(keys[i].Value), Q(keys[i + 1].Value), t);
        }

        // Greyhound exports in centimetres; the original game (and the rest of this import) works in inches
        private const float CmToInch = 1f / 2.54f;

        private static Vector3 V(SEVec3 v) => new Vector3(v.X, v.Y, v.Z) * CmToInch;
        private static Quaternion Q(SEQuat q) => new Quaternion(q.X, q.Y, q.Z, q.W).normalized;
        private static SrcVec ToSrcVec(this Vector3 v) => new SrcVec { X = v.x, Y = v.y, Z = v.z };

        /// <summary>the original game pose from a position and rotation: the rotated unit axes are the bone's X/Y/Z rows.</summary>
        private static SrcPose Pose(Vector3 p, Quaternion q) => new SrcPose
        {
            Pos = new SrcVec { X = p.x, Y = p.y, Z = p.z },
            AxisX = C(q * Vector3.right), AxisY = C(q * Vector3.up), AxisZ = C(q * Vector3.forward),
        };

        /// <summary>A the original game pose's rotation: the rotation taking the unit axes onto its (right-handed) X/Y/Z rows.</summary>
        private static (Vector3, Quaternion) FromPose(SrcPose pose)
        {
            Vector3 y = new Vector3(pose.AxisY.X, pose.AxisY.Y, pose.AxisY.Z), z = new Vector3(pose.AxisZ.X, pose.AxisZ.Y, pose.AxisZ.Z);
            return (new Vector3(pose.Pos.X, pose.Pos.Y, pose.Pos.Z), Quaternion.LookRotation(z, y));
        }

        private static SrcVec C(Vector3 v) => new SrcVec { X = v.x, Y = v.y, Z = v.z };
    }
}
