using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The game's own parts on a Peacekeeper's inventory picture (user, 2026-12-14: "not seeing the scope i put on the gun
    /// in the preview"): the gun's picture is stacked from pictures made at build time (PeacekeeperIcons), which can't
    /// know every sight and magazine of the game. The game's icon studio draws those well (it's the gun's own materials
    /// it washes out), so with one fitted the studio photographs the gun with everything but those hidden, framed so
    /// that the gun's place in the shot is known, and the gun's picture is laid in there: under a sight, over a magazine.
    /// A gun wearing a camo of Dr. K's Weapon Camos is photographed whole instead, as no picture made at build time has
    /// the camo; the gun keeps its own shader in the shot, as the studio's is what washes it out.
    /// </summary>
    internal static class PeacekeeperIconSights
    {
        /// <summary>The finished picture's texture name (PeacekeeperIcons leaves it alone).</summary>
        public const string FittedName = "peacekeeper_icon_fitted";

        // The shot's margin, as PeacekeeperIcons.Fit leaves
        private const float Fill = 0.98f;

        // The gun's own materials are on the importer's copy of Unity's Standard shader, which has no icon version
        private const string GunShader = "Standard (";

        private const string OwnMagazine = "own magazine";

        private sealed class Shot
        {
            public bool Framed;
            // A gun in a camo: all of it is in the shot
            public bool Whole;
            // In the shot, 0 to 1 from its bottom left
            public Rect Gun, Sight;
            public readonly List<Renderer> Hidden = new List<Renderer>();
            // The gun's own materials, with the shader the studio takes off them
            public readonly List<(Renderer renderer, int index, Shader shader)> Own = new List<(Renderer, int, Shader)>();
        }

        private static readonly Dictionary<GameObject, Shot> Shots = new Dictionary<GameObject, Shot>();

        public static void Enable(Harmony harmony)
        {
            const BindingFlags Own = BindingFlags.Static | BindingFlags.NonPublic;
            harmony.Patch(AccessTools.Method(typeof(ItemIconCreator), nameof(ItemIconCreator.RenderModel)),
                prefix: new HarmonyMethod(typeof(PeacekeeperIconSights).GetMethod(nameof(RenderPrefix), Own)));
            harmony.Patch(AccessTools.Method(typeof(ItemIconCreator), nameof(ItemIconCreator.PoseModelByPivot)),
                postfix: new HarmonyMethod(typeof(PeacekeeperIconSights).GetMethod(nameof(PosePostfix), Own)));
        }

        private static void RenderPrefix(Item item, ref IconCreatorBase<Item, ItemIcon>.SpriteFactory spriteFactory)
        {
            if (!PeacekeeperIds.Is(item) || !(item is Weapon gun) || spriteFactory == null)
                return;
            bool whole = PeacekeeperCamos.Wears(item);
            if (!whole && !HasForeign(gun))
                return;
            IconCreatorBase<Item, ItemIcon>.SpriteFactory studio = spriteFactory;
            spriteFactory = (model, pivot) => Photograph(studio, model, pivot, gun, whole);
        }

        private static bool HasForeign(Weapon gun)
        {
            foreach (Slot slot in gun.Slots)
            {
                Item fitted = slot?.ContainedItem;
                if (fitted != null && (slot.ID == "mod_scope" || (slot.ID == "mod_magazine" && !PeacekeeperIds.IsClip(fitted))))
                    return true;
            }
            return false;
        }

        private static async Task<Sprite> Photograph(IconCreatorBase<Item, ItemIcon>.SpriteFactory studio, GameObject model, PreviewPivot pivot, Weapon gun, bool whole)
        {
            var shot = new Shot { Whole = whole };
            try
            {
                // The parts as fitted: what shows is what the gun's picture is measured on
                PeacekeeperClipShown.Apply(model, gun);
                model.GetComponentInChildren<PeacekeeperM4Rig>(true)?.Apply();
                if (whole)
                    FindOwn(model, shot);
                Shots[model] = shot;
            }
            catch (Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper icon: the fitted parts weren't set up: {e.Message}");
            }
            Sprite sprite;
            try
            {
                sprite = await studio(model, pivot);
            }
            finally
            {
                Shots.Remove(model);
                foreach (Renderer r in shot.Hidden)
                    if (r != null)
                        r.forceRenderingOff = false;
            }
            if (sprite == null || !shot.Framed)
                return sprite;
            if (whole)
            {
                // PeacekeeperIcons leaves it as it is
                sprite.texture.name = FittedName;
                return sprite;
            }
            try
            {
                Texture2D picture = PeacekeeperIcons.Picture(gun);
                return picture != null ? Merge(sprite, picture, shot) : sprite;
            }
            catch (Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper icon: the fitted sight wasn't added: {e.Message}");
                return sprite;
            }
        }

        private static void FindOwn(GameObject model, Shot shot)
        {
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    if (materials[i] != null && materials[i].shader.name.StartsWith(GunShader))
                        shot.Own.Add((r, i, materials[i].shader));
            }
        }

        // In the studio, the model just posed: hide the gun's own, and frame the shot on the gun and what's fitted
        private static void PosePostfix(GameObject model, Camera camera, float cameraAspect)
        {
            if (model == null || !Shots.TryGetValue(model, out Shot shot))
                return;
            // The studio has just given every material an icon shader; its own come back after the shot, as it knows them
            foreach (var (renderer, index, shader) in shot.Own)
            {
                if (renderer == null)
                    continue;
                Material[] materials = renderer.sharedMaterials;
                if (index < materials.Length && materials[index] != null && materials[index].shader != shader)
                    materials[index].shader = shader;
            }
            Transform eye = camera.transform;
            Bounds? gun = null, sight = null, all = null;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r.forceRenderingOff)
                    continue;
                string place = PlaceOf(r.transform, model.transform);
                bool foreign = place == "mod_scope" || place == "mod_magazine";
                if (!foreign && !shot.Whole)
                {
                    r.forceRenderingOff = true;
                    shot.Hidden.Add(r);
                }
                bool own = (place == "j_gun" && !r.name.Contains("upgraded_materials")) || place == OwnMagazine;
                if ((!own && !foreign) || r.name.Contains("linza") || r.bounds.extents == Vector3.zero)
                    continue;
                Bounds seen = Seen(r.bounds, eye);
                Add(ref all, seen);
                if (own)
                    Add(ref gun, seen);
                else if (place == "mod_scope")
                    Add(ref sight, seen);
            }
            if (gun == null || all == null)
                return;
            Vector3 centre = all.Value.center, half = all.Value.extents;
            model.transform.position -= eye.right * centre.x + eye.up * centre.y;
            float height = Mathf.Max(half.y, half.x / cameraAspect) / Fill;
            camera.orthographic = true;
            camera.orthographicSize = height;
            Rect InShot(Bounds b) => new Rect((b.min.x - centre.x) / (2f * height * cameraAspect) + 0.5f, (b.min.y - centre.y) / (2f * height) + 0.5f,
                b.size.x / (2f * height * cameraAspect), b.size.y / (2f * height));
            shot.Gun = InShot(gun.Value);
            shot.Sight = sight != null ? InShot(sight.Value) : default;
            shot.Framed = true;
        }

        /// <summary>What a renderer belongs to: the game's sight or magazine in its slot, the gun's own model or magazine; null for anything else.</summary>
        private static string PlaceOf(Transform t, Transform model)
        {
            string place = null;
            for (Transform below = null; t != null && t != model; below = t, t = t.parent)
            {
                if (t.name == "mod_scope" || t.name == "j_gun")
                    place = t.name;
                else if (t.name == "mod_magazine" && place == null && below != null)
                    // The Peacekeeper's own is on its picture already (and at full size only on the M4A1's animations)
                    place = !PeacekeeperM4Rig.IsOwnMagazine(below) ? t.name : t.localScale.x > 0.5f ? OwnMagazine : null;
            }
            return place;
        }

        /// <summary>A world box as the camera sees it: its box in the camera's own space.</summary>
        private static Bounds Seen(Bounds world, Transform eye)
        {
            Vector3 right = eye.right, up = eye.up, forward = eye.forward, e = world.extents, from = world.center - eye.position;
            float Reach(Vector3 axis) => Mathf.Abs(axis.x) * e.x + Mathf.Abs(axis.y) * e.y + Mathf.Abs(axis.z) * e.z;
            return new Bounds(new Vector3(Vector3.Dot(from, right), Vector3.Dot(from, up), Vector3.Dot(from, forward)),
                new Vector3(Reach(right), Reach(up), Reach(forward)) * 2f);
        }

        private static void Add(ref Bounds? sum, Bounds b)
        {
            if (sum == null)
            {
                sum = b;
                return;
            }
            Bounds s = sum.Value;
            s.Encapsulate(b);
            sum = s;
        }

        /// <summary>The gun's picture in its place in the studio's shot of the game's parts.</summary>
        private static Sprite Merge(Sprite studio, Texture2D picture, Shot shot)
        {
            Texture2D photo = studio.texture;
            int w = photo.width, h = photo.height;
            Color[] px = photo.GetPixels();
            Rect gun = shot.Gun, sight = shot.Sight;
            // A pixel's slack round the sight, for its smoothed edge
            float sx = 1.5f / w, sy = 1.5f / h;
            bool hasSight = sight.width > 0f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float fx = (x + 0.5f) / w, fy = (y + 0.5f) / h;
                    float u = (fx - gun.x) / gun.width, v = (fy - gun.y) / gun.height;
                    if (u < 0f || u > 1f || v < 0f || v > 1f)
                        continue;
                    Color own = picture.GetPixelBilinear(u, v), part = px[y * w + x];
                    bool onTop = hasSight && fx >= sight.x - sx && fx <= sight.xMax + sx && fy >= sight.y - sy && fy <= sight.yMax + sy;
                    Color front = onTop ? part : own, back = onTop ? own : part;
                    float left = 1f - front.a;
                    px[y * w + x] = new Color(Mathf.Min(1f, front.r + back.r * left), Mathf.Min(1f, front.g + back.g * left),
                        Mathf.Min(1f, front.b + back.b * left), Mathf.Min(1f, front.a + back.a * left));
                }
            }
            var merged = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = FittedName, wrapMode = TextureWrapMode.Clamp };
            merged.SetPixels(px);
            merged.Apply(false, false); // readable: the game reads icons back to cache them
            var pivot = new Vector2(studio.pivot.x / studio.rect.width, studio.pivot.y / studio.rect.height);
            Sprite sprite = Sprite.Create(merged, new Rect(0, 0, w, h), pivot, studio.pixelsPerUnit);
            UnityEngine.Object.Destroy(photo);
            return sprite;
        }
    }
}
