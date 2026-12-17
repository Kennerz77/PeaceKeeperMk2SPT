using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Peacekeeper.Editor
{
    /// <summary>
    /// Inventory pictures, rendered here instead of by the game's icon studio (which washes these models out white):
    /// the Peacekeeper, the Pack-a-Punched one in PaP's own camo (default and Origins looks) and the battery clip. Written
    /// as transparent PNGs to icons/ in the project root; the client plugin ships them and swaps them into the cells.
    /// </summary>
    public static class PeacekeeperIcons
    {
        public static string IconsDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../icons"));

        // PaP's camo albedo (read only, never changed) and the tiling PaP paints it with
        private const string CamoAlbedo = @"C:\Git\3_Working\PaPHideoutModule\UnityProject\Assets\PaP\Camo\pap_camo_albedo.png";
        private const float CamoTiling = 1f; // as the client asks PaP for (PeacekeeperPaP.CamoTiling)
        private const float CamoEmission = 0.06f;
        private const string OriginsCrystalPath = @"C:\Git\3_Working\PaPHideoutModule\UnityProject\Assets\PaP\Camo\origins_crystal_c.png";
        private static Texture2D _crystal;

        private const int Width = 1024;

        public static void RenderAll()
        {
            Directory.CreateDirectory(IconsDir);
            var rig = new List<Object>();
            try
            {
                rig.AddRange(Lights());
                RenderGun("peacekeeper", camo: null, upgraded: false);
                RenderGun("peacekeeper_nomag", camo: null, upgraded: false, noMag: true);
                Texture2D camo = LoadTexture(CamoAlbedo);
                if (camo != null)
                {
                    rig.Add(camo);
                    RenderGun("peacekeeper_pap", camo, upgraded: true);
                    RenderGun("peacekeeper_pap_nomag", camo, upgraded: true, noMag: true);
                    _crystal = LoadTexture(OriginsCrystalPath);
                    if (_crystal != null)
                    {
                        rig.Add(_crystal);
                        RenderGun("peacekeeper_pap_origins", camo, upgraded: true, origins: true);
                        RenderGun("peacekeeper_pap_origins_nomag", camo, upgraded: true, origins: true, noMag: true);
                    }
                }
                else
                {
                    Debug.LogWarning($"[Peacekeeper] PaP camo not found at {CamoAlbedo}; no Pack-a-Punched icon");
                }
                RenderClip("clip");
                // The attachments: one picture each, and the gun's layers the client stacks into a picture of any fitted set
                RenderParts();
                RenderLayers("plain", null, false, false);
                if (camo != null)
                {
                    RenderLayers("pap", camo, true, false);
                    if (_crystal != null)
                        RenderLayers("pap_origins", camo, true, true);
                }
            }
            finally
            {
                foreach (Object o in rig)
                    Object.DestroyImmediate(o);
            }
        }

        private static IEnumerable<Object> Lights()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.42f, 0.42f, 0.45f);
            foreach (var (rotation, intensity) in new[] { (Quaternion.Euler(30f, 60f, 0f), 1.0f), (Quaternion.Euler(-20f, -120f, 0f), 0.45f) })
            {
                var go = new GameObject("icon_light");
                Light light = go.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = intensity;
                go.transform.rotation = rotation;
                yield return go;
            }
        }

        private static Texture2D LoadTexture(string path)
        {
            if (!File.Exists(path))
                return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            tex.LoadImage(File.ReadAllBytes(path));
            return tex;
        }

        /// <summary>
        /// The gun from its left side, muzzle to the left as EFT pictures its guns. Laid out in the original game space
        /// through j_gun: the barrel (+X) along +Z, up (+Z) along +Y, its left (+Y) along -X.
        /// </summary>
        private static void RenderGun(string name, Texture2D camo, bool upgraded, bool origins = false, bool noMag = false)
        {
            GameObject go = GunInSpace();
            try
            {
                // A gun with no magazine (its own picture, user 2026-11-16): the clip's meshes left out
                if (noMag)
                {
                    Transform clip = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "tag_clip");
                    if (clip != null)
                        foreach (Renderer r in clip.GetComponentsInChildren<Renderer>(true))
                            Object.DestroyImmediate(r.gameObject);
                }
                Dress(go, camo, upgraded, origins);
                Shoot(go, name, forward: Vector3.right, up: Vector3.up);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>The gun model alone (j_gun and below), laid out as RenderGun says.</summary>
        private static GameObject GunInSpace()
        {
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PeacekeeperImporter.WeaponPrefabPath));
            Transform jgun = go.GetComponentsInChildren<Transform>(true).First(t => t.name == "j_gun");
            jgun.SetParent(null, true);
            jgun.position = Vector3.zero;
            jgun.rotation = PeacekeeperSpace.Rot(PeacekeeperClassic.LoadModel().Bones[0].Rest);
            Object.DestroyImmediate(go);
            return jgun.gameObject;
        }

        // ---------- Attachments ----------

        /// <summary>The layer a renderer of the gun model belongs to: its part (base_*, att_*), the clip's body or insides, or core.</summary>
        private static string LayerOf(Renderer r)
        {
            string name = r.gameObject.name;
            string tag = "_" + PeacekeeperImporter.PartTag;
            int at = name.IndexOf(tag, System.StringComparison.Ordinal);
            if (at >= 0)
            {
                int end = name.IndexOf('@', at);
                if (end > at)
                    return name.Substring(at + tag.Length, end - at - tag.Length);
            }
            for (Transform t = r.transform; t != null; t = t.parent)
                if (t.name == "tag_clip")
                    return name.StartsWith($"{PeacekeeperPaths.WeaponName}_tag_clip") ? "clip" : "clip_inside";
            return "core";
        }

        /// <summary>The gun's renderers by layer, every attachment's objects switched on (they're built off).</summary>
        private static Dictionary<string, List<Renderer>> Layers(GameObject gun)
        {
            foreach (Transform t in gun.GetComponentsInChildren<Transform>(true))
                if (t.name.Contains("_" + PeacekeeperImporter.PartTag + "att_"))
                    t.gameObject.SetActive(true);
            return gun.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled)
                .GroupBy(LayerOf).ToDictionary(g => g.Key, g => g.ToList());
        }

        /// <summary>Moves the suppressor out to the long barrel's muzzle, or back (as the client does, PeacekeeperParts).</summary>
        private static void SilencerOnLongBarrel(GameObject gun, List<Renderer> silencer, bool on)
        {
            Transform[] all = gun.GetComponentsInChildren<Transform>(true);
            Transform flash = all.First(t => t.name == "peacekeeper_flash"), flashLong = all.First(t => t.name == "peacekeeper_flash_long");
            Vector3 delta = (flashLong.position - flash.position) * (on ? 1f : -1f);
            foreach (Transform t in silencer.Select(r => r.transform).Distinct())
                t.position += delta;
        }

        /// <summary>
        /// Each attachment's own picture (part_&lt;name&gt;.png): its objects on the gun model, alone, from the gun's left as
        /// the gun is pictured, so it looks as it does fitted.
        /// </summary>
        private static void RenderParts()
        {
            foreach (var (name, _) in PeacekeeperClassic.Attachments)
            {
                GameObject go = GunInSpace();
                try
                {
                    Dictionary<string, List<Renderer>> layers = Layers(go);
                    if (!layers.TryGetValue("att_" + name, out List<Renderer> mine))
                    {
                        Debug.LogWarning($"[Peacekeeper] No objects for attachment {name}; no icon");
                        continue;
                    }
                    foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                        r.enabled = mine.Contains(r);
                    Dress(go, null, false, false);
                    Shoot(go, "part_" + name, forward: Vector3.right, up: Vector3.up);
                }
                finally
                {
                    Object.DestroyImmediate(go);
                }
            }
        }

        private const int LayerWidth = 768;

        /// <summary>
        /// The gun in layers for one look (icons/layers/&lt;look&gt;/&lt;layer&gt;.png and &lt;layer&gt;_depth.png): its core, the
        /// clip's body and insides, each part it can swap and each attachment (the suppressor also as on the long barrel,
        /// att_silencer_long), every one from the same camera, framed on the gun with everything fitted. The client lays
        /// the layers of a gun's fitted set over each other nearest first by their depth (PeacekeeperIcons.Composite), so
        /// every combination gets its picture from these few.
        /// </summary>
        private static void RenderLayers(string look, Texture2D camo, bool upgraded, bool origins)
        {
            Shader depth = Shader.Find("Hidden/PeacekeeperIconDepth");
            if (depth == null)
            {
                Debug.LogError("[Peacekeeper] Icon depth shader missing; no icon layers");
                return;
            }
            string dir = Path.Combine(IconsDir, "layers", look);
            Directory.CreateDirectory(dir);
            GameObject go = GunInSpace();
            try
            {
                Dictionary<string, List<Renderer>> layers = Layers(go);
                Dress(go, camo, upgraded, origins);
                Renderer[] all = go.GetComponentsInChildren<Renderer>(true);
                // Framed on everything: the suppressor out on the long barrel reaches furthest
                layers.TryGetValue("att_silencer", out List<Renderer> silencer);
                if (silencer != null)
                    SilencerOnLongBarrel(go, silencer, true);
                Vector3 forward = Vector3.right, up = Vector3.up;
                Frame(layers.Values.SelectMany(l => l), forward, up, LayerWidth, out Vector3 centre, out float size, out float range, out int width, out int height);
                if (silencer != null)
                    SilencerOnLongBarrel(go, silencer, false);

                var shots = layers.ToList();
                if (silencer != null)
                    shots.Add(new KeyValuePair<string, List<Renderer>>("att_silencer_long", silencer));
                foreach (var (layer, members) in shots)
                {
                    bool moved = layer == "att_silencer_long";
                    if (moved)
                        SilencerOnLongBarrel(go, silencer, true);
                    foreach (Renderer r in all)
                        r.enabled = members.Contains(r);
                    ShootLayer(Path.Combine(dir, layer), centre, forward, up, size, range, width, height, depth);
                    if (moved)
                        SilencerOnLongBarrel(go, silencer, false);
                }
                Debug.Log($"[Peacekeeper] Icon layers {look}: {shots.Count} at {width}x{height}");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>The camera that frames these renderers from <paramref name="forward"/>: its centre, half height, depth range and picture size.</summary>
        private static void Frame(IEnumerable<Renderer> renderers, Vector3 forward, Vector3 up, int wide,
            out Vector3 centre, out float halfHeight, out float range, out int width, out int height)
        {
            Quaternion view = Quaternion.LookRotation(forward, up);
            Quaternion inv = Quaternion.Inverse(view);
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (Renderer r in renderers)
            {
                Bounds wb = r.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = wb.center + Vector3.Scale(wb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    Vector3 p = inv * corner;
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
            centre = view * ((min + max) / 2f);
            float w = max.x - min.x, h = max.y - min.y;
            halfHeight = h / 2f * 1.04f;
            range = max.z - min.z;
            width = wide;
            height = Mathf.Max(64, Mathf.RoundToInt(wide * h / w));
        }

        /// <summary>One layer: its colour (antialiased, transparent round it) and its depth (path_depth.png).</summary>
        private static void ShootLayer(string path, Vector3 centre, Vector3 forward, Vector3 up, float halfHeight, float range,
            int width, int height, Shader depthShader)
        {
            var camGo = new GameObject("icon_cam");
            try
            {
                Camera cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = halfHeight;
                cam.aspect = (float)width / height;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.transform.rotation = Quaternion.LookRotation(forward, up);
                cam.transform.position = centre - forward.normalized * (range + 1f);
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = range * 2f + 4f;

                var colour = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
                cam.targetTexture = colour;
                cam.Render();
                Save(colour, path + ".png", false);

                // Depth: no antialiasing, so each pixel holds one surface's distance
                var depth = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Shader.SetGlobalFloat("_PeacekeeperIconNear", cam.nearClipPlane);
                Shader.SetGlobalFloat("_PeacekeeperIconFar", cam.farClipPlane);
                cam.targetTexture = depth;
                cam.RenderWithShader(depthShader, "");
                Save(depth, path + "_depth.png", true);
                cam.targetTexture = null;
            }
            finally
            {
                Object.DestroyImmediate(camGo);
            }
        }

        private static void Save(RenderTexture rt, string path, bool linear)
        {
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, linear);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
        }

        /// <summary>
        /// The magazine from its side, standing up as it sits in its tall 1x2 cell (user, 2026-11-16): looking along its
        /// thinnest axis, its longest axis up the picture, the feed end (the model's origin, where it meets the gun) at
        /// the top.
        /// </summary>
        private static void RenderClip(string name)
        {
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PeacekeeperImporter.MagPrefabPath));
            try
            {
                Dress(go, null, false, false);
                MeshFilter mf = go.GetComponentInChildren<MeshFilter>();
                Vector3 size = mf.sharedMesh.bounds.size;
                Vector3 thin = size.x <= size.y && size.x <= size.z ? Vector3.right : size.y <= size.z ? Vector3.up : Vector3.forward;
                Vector3 longest = size.x >= size.y && size.x >= size.z ? Vector3.right : size.y >= size.z ? Vector3.up : Vector3.forward;
                Vector3 forward = mf.transform.TransformDirection(thin);
                // The mesh hangs away from its origin: up points from the mesh's middle back towards the origin
                float side = Vector3.Dot(mf.sharedMesh.bounds.center, longest);
                Vector3 up = mf.transform.TransformDirection(side <= 0f ? longest : -longest);
                Shoot(go, name, forward, up);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>Copies of the model's materials: the power cells green or red, the rest in camo where PaP would paint it.</summary>
        private static void Dress(GameObject go, Texture2D camo, bool upgraded, bool origins)
        {
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterials = r.sharedMaterials.Select(m =>
                {
                    if (m == null)
                        return null;
                    var copy = new Material(m);
                    if (m.name.StartsWith(PeacekeeperImporter.PowerMaterial))
                    {
                        copy.SetColor("_EmissionColor", PeacekeeperImporter.PowerGlow(upgraded));
                        return copy;
                    }
                    // As PaPCamo.ShouldPaint: nothing from the alpha-test queue up, nothing without a colour map
                    Texture2D skin = origins ? _crystal : camo;
                    if (camo != null && skin != null && m.renderQueue < 2450 && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)
                    {
                        copy.SetTexture("_MainTex", skin);
                        copy.SetTextureScale("_MainTex", Vector2.one * CamoTiling);
                        copy.color = Color.white;
                        copy.SetTexture("_EmissionMap", skin);
                        copy.SetTextureScale("_EmissionMap", Vector2.one * CamoTiling);
                        copy.SetColor("_EmissionColor", new Color(CamoEmission, CamoEmission, CamoEmission));
                        copy.EnableKeyword("_EMISSION");
                    }
                    return copy;
                }).ToArray();
            }
        }

        /// <summary>An orthographic shot framing the model tightly, transparent around it.</summary>
        private static void Shoot(GameObject go, string name, Vector3 forward, Vector3 up)
        {
            // Only what's drawn: switched-off attachments (the suppressor reaches 25 cm past the muzzle) left the gun
            // small in its picture
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
            Quaternion view = Quaternion.LookRotation(forward, up);
            Quaternion inv = Quaternion.Inverse(view);
            // Bounds in the camera's frame: corners of every renderer's world bounds
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (Renderer r in renderers)
            {
                Bounds wb = r.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = wb.center + Vector3.Scale(wb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    Vector3 p = inv * corner;
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
            Vector3 centre = view * ((min + max) / 2f);
            float w = max.x - min.x, h = max.y - min.y;
            int width = Width, height = Mathf.Max(64, Mathf.RoundToInt(Width * h / w));

            var camGo = new GameObject("icon_cam");
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            try
            {
                Camera cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = h / 2f * 1.04f;
                cam.aspect = (float)width / height;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.transform.rotation = view;
                cam.transform.position = centre - forward.normalized * ((max.z - min.z) + 1f);
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = (max.z - min.z) * 2f + 4f;
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(IconsDir, $"{name}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[Peacekeeper] Icon {name}.png: {width}x{height}");
            }
            finally
            {
                RenderTexture.active = null;
                Object.DestroyImmediate(camGo);
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }
    }
}
