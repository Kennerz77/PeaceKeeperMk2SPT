using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The inventory pictures. The game's icon studio washes these models out white, so the cells get pictures
    /// rendered at build time instead (icons/ beside the plugin): the Peacekeeper, the Pack-a-Punched one, and the
    /// battery clip. Each is fitted into the sprite the studio made, so it sits in the cell like any icon.
    /// The original's attachments each have a picture (part_&lt;name&gt;), and a gun with any fitted is pictured from layers
    /// (icons/layers/&lt;look&gt;/): one per part, all from one camera, each with its depth, laid over each other nearest
    /// first. Every combination gets its picture so, made once when first asked for and kept.
    /// </summary>
    internal static class PeacekeeperIcons
    {
        private static readonly string Dir = Path.Combine(Path.GetDirectoryName(typeof(PeacekeeperIcons).Assembly.Location)!, "icons");
        private static readonly Dictionary<string, Texture2D> Images = new Dictionary<string, Texture2D>();

        // Bumped whenever the pictures change, so the game's disk cache of older ones (the white studio photos) is retired
        private const int Salt = 0x4D340005;
        private const string LayersPrefix = "layers:";

        public static void Enable(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(ItemIconCreator), nameof(ItemIconCreator.RenderModel)),
                postfix: new HarmonyMethod(typeof(PeacekeeperIcons).GetMethod(nameof(RenderModelPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
            PeacekeeperIconSights.Enable(harmony);
        }

        /// <summary>Mixed into the icon hash of every Peacekeeper item (PeacekeeperModels adds the PaP look).</summary>
        public static int Salted(int hash) => hash * 31 + Salt;

        public static string ImageFor(Item item)
        {
            if (PeacekeeperIds.Is(item))
            {
                bool pap = PeacekeeperPaP.IsInfused(item), origins = pap && PeacekeeperPaP.IsOrigins(item);
                // Attachments fitted: stacked from the layers
                if (item is Weapon fitted && PeacekeeperParts.IconLayers(fitted) is List<string> layers)
                    return LayersPrefix + (origins ? "pap_origins" : pap ? "pap" : "plain") + "/" + string.Join(",", layers);
                string look = origins ? "peacekeeper_pap_origins" : pap ? "peacekeeper_pap" : "peacekeeper";
                // No magazine in it: its own picture, the clip left off (user, 2026-11-16)
                return item is Weapon gun && gun.GetCurrentMagazine() == null ? look + "_nomag" : look;
            }
            string template = item.TemplateId.ToString();
            string magazine = PeacekeeperIds.MagazineOf(template);
            if (magazine == "clip")
                return "clip";
            if (magazine != null)
                return "part_" + magazine;
            if (PeacekeeperIds.PartOf(template) is string part)
                return "part_" + part;
            return null;
        }

        /// <summary>A hash of the picture's name that stays the same from run to run (the game keeps icons on disk by hash).</summary>
        public static int Stable(string text)
        {
            unchecked
            {
                int h = (int)2166136261;
                foreach (char c in text ?? "")
                    h = (h ^ c) * 16777619;
                return h;
            }
        }

        private static void RenderModelPostfix(Item item, ref Task<IconCreatorBase<Item, ItemIcon>.RenderModelResult> __result)
        {
            string image = ImageFor(item);
            if (image != null && __result != null)
                __result = WithImage(__result, image);
        }

        private static async Task<IconCreatorBase<Item, ItemIcon>.RenderModelResult> WithImage(Task<IconCreatorBase<Item, ItemIcon>.RenderModelResult> task, string name)
        {
            var result = await task;
            try
            {
                Texture2D image = Load(name);
                // Already laid into the studio's shot of the sight fitted on it (PeacekeeperIconSights)
                if (result.sprite != null && result.sprite.texture.name == PeacekeeperIconSights.FittedName)
                    return result;
                if (result.sprite != null && image != null)
                    result.sprite = Fit(result.sprite, image);
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogError($"Peacekeeper icon {name} failed, keeping the studio's: {e.Message}");
            }
            return result;
        }

        /// <summary>The picture of an item as it's fitted, cut to what it holds; null when it has none.</summary>
        public static Texture2D Picture(Item item) => ImageFor(item) is string name ? Load(name) : null;

        private static Texture2D Load(string name)
        {
            if (Images.TryGetValue(name, out Texture2D cached) && cached != null)
                return cached;
            if (name.StartsWith(LayersPrefix))
            {
                Texture2D made = Composite(name.Substring(LayersPrefix.Length));
                if (made != null)
                    Images[name] = made;
                return made;
            }
            string path = Path.Combine(Dir, name + ".png");
            if (!File.Exists(path))
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper icon missing: {path}");
                return null;
            }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "peacekeeper_icon_" + name, wrapMode = TextureWrapMode.Clamp };
            tex.LoadImage(File.ReadAllBytes(path), false); // stays readable: Fit samples it on the CPU
            return Images[name] = Trim(tex);
        }

        /// <summary>
        /// The picture cut to what it holds (user, 2026-12-14: the gun looked small beside the others at the trader): a
        /// render framed on more than it shows leaves clear space round the gun, which Fit would scale in with it.
        /// </summary>
        private static Texture2D Trim(Texture2D tex)
        {
            Color32[] px = tex.GetPixels32();
            int w = tex.width, h = tex.height, minX = w, minY = h, maxX = -1, maxY = -1;
            for (int p = 0; p < px.Length; p++)
            {
                if (px[p].a < 8)
                    continue;
                int x = p % w, y = p / w;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            if (maxX < 0 || (minX == 0 && minY == 0 && maxX == w - 1 && maxY == h - 1))
                return tex;
            int cutW = maxX - minX + 1, cutH = maxY - minY + 1;
            var cut = new Color32[cutW * cutH];
            for (int y = 0; y < cutH; y++)
                System.Array.Copy(px, (minY + y) * w + minX, cut, y * cutW, cutW);
            var trimmed = new Texture2D(cutW, cutH, TextureFormat.RGBA32, false) { name = tex.name, wrapMode = TextureWrapMode.Clamp };
            trimmed.SetPixels32(cut);
            trimmed.Apply(false, false); // stays readable: Fit samples it on the CPU
            Object.Destroy(tex);
            return trimmed;
        }

        /// <summary>
        /// A gun's picture from its layers ("look/layer,layer,..."): at each pixel the layers there are laid nearest first,
        /// each over what's behind it, then the picture is cut to what it holds. A layer whose files are missing is left
        /// out, with a warning.
        /// </summary>
        private static Texture2D Composite(string spec)
        {
            int slash = spec.IndexOf('/');
            string dir = Path.Combine(Dir, "layers", spec.Substring(0, slash));
            var colours = new List<Color32[]>();
            var depths = new List<Color32[]>();
            int w = 0, h = 0;
            foreach (string layer in spec.Substring(slash + 1).Split(','))
            {
                string colourPath = Path.Combine(dir, layer + ".png"), depthPath = Path.Combine(dir, layer + "_depth.png");
                if (!File.Exists(colourPath) || !File.Exists(depthPath))
                {
                    PeacekeeperPlugin.Log.LogWarning($"Peacekeeper icon layer missing: {colourPath}");
                    continue;
                }
                Color32[] colour = Pixels(colourPath, out int cw, out int ch), depth = Pixels(depthPath, out int dw, out int dh);
                if (w == 0)
                {
                    w = cw;
                    h = ch;
                }
                if (cw != w || ch != h || dw != w || dh != h)
                {
                    PeacekeeperPlugin.Log.LogWarning($"Peacekeeper icon layer {layer} is a different size; left out");
                    continue;
                }
                colours.Add(colour);
                depths.Add(depth);
            }
            if (colours.Count == 0)
                return null;

            int n = colours.Count;
            var output = new Color32[w * h];
            var order = new int[n];
            var near = new float[n];
            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int p = 0; p < output.Length; p++)
            {
                // The layers with something here, nearest first (few: a plain insertion sort)
                int m = 0;
                for (int i = 0; i < n; i++)
                {
                    Color32 c = colours[i][p];
                    if (c.a == 0)
                        continue;
                    Color32 d = depths[i][p];
                    // An antialiased edge past the layer's depth: behind everything else there
                    float z = d.a == 0 ? 2f : d.r / 255f + d.g / 65025f;
                    int k = m++;
                    while (k > 0 && near[k - 1] > z)
                    {
                        near[k] = near[k - 1];
                        order[k] = order[k - 1];
                        k--;
                    }
                    near[k] = z;
                    order[k] = i;
                }
                if (m == 0)
                    continue;
                // Front to back, each over what's in front of it (the renders' edges are already darkened by their cover)
                float r = 0f, g = 0f, b = 0f, a = 0f;
                for (int k = 0; k < m && a < 0.998f; k++)
                {
                    Color32 c = colours[order[k]][p];
                    float left = 1f - a, ca = c.a / 255f;
                    r += left * c.r;
                    g += left * c.g;
                    b += left * c.b;
                    a += left * ca;
                }
                output[p] = new Color32((byte)Mathf.Min(255f, r), (byte)Mathf.Min(255f, g), (byte)Mathf.Min(255f, b), (byte)Mathf.Min(255f, a * 255f));
                int x = p % w, y = p / w;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            if (maxX < 0)
                return null;
            int cutW = maxX - minX + 1, cutH = maxY - minY + 1;
            var cut = new Color32[cutW * cutH];
            for (int y = 0; y < cutH; y++)
                System.Array.Copy(output, (minY + y) * w + minX, cut, y * cutW, cutW);
            var tex = new Texture2D(cutW, cutH, TextureFormat.RGBA32, false) { name = "peacekeeper_icon_layers", wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(cut);
            tex.Apply(false, false); // stays readable: Fit samples it on the CPU
            return tex;
        }

        private static Color32[] Pixels(string path, out int width, out int height)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                tex.LoadImage(File.ReadAllBytes(path), false);
                width = tex.width;
                height = tex.height;
                return tex.GetPixels32();
            }
            finally
            {
                Object.Destroy(tex);
            }
        }

        /// <summary>
        /// The picture scaled to fit the studio's sprite (same size, pivot and pixels per unit), centred, keeping its
        /// shape. On the CPU: a GPU blit from the studio's callbacks picks up its render state and washed icons out.
        /// </summary>
        private static Sprite Fit(Sprite like, Texture2D image)
        {
            int w = Mathf.Max(1, Mathf.RoundToInt(like.rect.width)), h = Mathf.Max(1, Mathf.RoundToInt(like.rect.height));
            // A hair of margin: the game's own icons run nearly to the cell's edges (0.92 left the gun looking small
            // beside them: user, 2026-12-14)
            float scale = Mathf.Min((float)w / image.width, (float)h / image.height) * 0.98f;
            float iw = image.width * scale, ih = image.height * scale;
            float x0 = (w - iw) / 2f, y0 = (h - ih) / 2f;
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f - x0) / iw, v = (y + 0.5f - y0) / ih;
                    pixels[y * w + x] = u < 0f || u > 1f || v < 0f || v > 1f ? Color.clear : image.GetPixelBilinear(u, v);
                }
            }
            var fitted = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = image.name, wrapMode = TextureWrapMode.Clamp };
            fitted.SetPixels(pixels);
            fitted.Apply(false, false); // readable: the game reads icons back to cache them
            var pivot = new Vector2(like.pivot.x / like.rect.width, like.pivot.y / like.rect.height);
            return Sprite.Create(fitted, new Rect(0, 0, w, h), pivot, like.pixelsPerUnit);
        }
    }
}
