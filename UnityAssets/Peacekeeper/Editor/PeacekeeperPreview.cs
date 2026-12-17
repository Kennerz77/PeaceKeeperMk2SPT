using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Peacekeeper.Editor
{
    /// <summary>
    /// Renders the weapon prefab with its clips sampled to logs/preview_*.png, so the retarget can be checked without
    /// the game. EFT's arm mesh isn't ours to ship, so the arms are drawn as sticks along the rig's bones.
    /// </summary>
    public static class PeacekeeperPreview
    {
        private static readonly (string clip, float t)[] Shots =
        {
            ("peacekeeper_idle_0_0", 0f),
            ("peacekeeper_firesoft_0_5", 0.3f),
            ("peacekeeper_reload_stow_0_22*", 0.6f),
            ("peacekeeper_reload_stow_22_*", 0.45f),
            ("peacekeeper_reload_stow_22_*", 0.8f),
            ("peacekeeper_reload_empty_30_52", 0.5f),
            ("peacekeeper_reload_empty_52_88*", 0.4f),
            ("peacekeeper_first_raise_0_38*", 0.5f),
            ("peacekeeper_magcheck_0_*", 0.75f),
            ("peacekeeper_magcheck_0_*", 1.3f),
            ("peacekeeper_magcheck_0_*", 1.8f),
            ("peacekeeper_inspect_0_*", 0.7f),
            ("peacekeeper_inspect_0_*", 1.2f),
            ("peacekeeper_inspect_0_*", 2.0f),
            ("peacekeeper_inspect_0_*", 2.8f),
            ("peacekeeper_inspect_0_*", 3.5f),
            ("peacekeeper_chambercheck_0_*", 0.6f),
            ("peacekeeper_chambercheck_0_*", 1.6f),
        };

        public static void RenderBatch()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PeacekeeperImporter.WeaponPrefabPath);
            GameObject go = Object.Instantiate(prefab);
            AddSticks(go.transform);

            var lightGo = new GameObject("light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.9f;
            lightGo.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            RenderSettings.ambientLight = new Color(0.35f, 0.35f, 0.38f);

            var camGo = new GameObject("cam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.12f, 0.13f, 0.15f);
            cam.nearClipPlane = 0.01f;
            var rt = new RenderTexture(960, 640, 24);
            cam.targetTexture = rt;
            Directory.CreateDirectory(PeacekeeperPaths.LogsDir);

            Transform eye = go.GetComponentsInChildren<Transform>(true).First(t => t.name == "Camera_animated");
            foreach (var (pattern, time) in Shots)
            {
                string file = Directory.GetFiles(PeacekeeperPaths.Clips, pattern.Replace("*", "") + (pattern.EndsWith("*") ? "*" : "") + ".anim")
                    .Concat(Directory.GetFiles(PeacekeeperPaths.Clips, pattern + ".anim")).FirstOrDefault();
                if (file == null)
                {
                    Debug.LogWarning($"[Peacekeeper] Preview: no clip {pattern}");
                    continue;
                }
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(file.Replace('\\', '/'));
                clip.SampleAnimation(go, Mathf.Min(time, clip.length));
                string tag = Path.GetFileNameWithoutExtension(file) + (pattern.Contains("check") || pattern.Contains("inspect") ? $"_{time:0.00}" : "");

                // First person: from EFT's camera bone (it looks down its local -Y with +Z up)
                cam.fieldOfView = 55f;
                cam.transform.position = eye.position;
                cam.transform.rotation = Quaternion.LookRotation(eye.rotation * Vector3.down, eye.rotation * Vector3.forward);
                Shoot(cam, rt, $"fp_{tag}");

                // From the right side, to judge arm reach and the gun's placement
                cam.fieldOfView = 40f;
                cam.transform.position = eye.position + new Vector3(1.6f, 0.1f, 0.35f);
                cam.transform.LookAt(eye.position + new Vector3(0f, -0.15f, 0.35f));
                Shoot(cam, rt, $"side_{tag}");
            }
            ArmClearance(go, eye);
            Showcase(go, cam);
            SuppressorBore(cam);
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(lightGo);
        }

        /// <summary>
        /// The loose suppressor (its own item model) looked down from the front and from behind against bright orange,
        /// so the bore shows as a hole you see through (PeacekeeperBore): logs/preview_bore_*.png.
        /// </summary>
        private static void SuppressorBore(Camera cam)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PeacekeeperImporter.PartPrefabPath("silencer"));
            if (prefab == null)
                return;
            // Well away from the gun, so nothing stands behind it
            GameObject part = Object.Instantiate(prefab, new Vector3(0f, 6f, 0f), Quaternion.identity);
            var renderers = part.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToList();
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers)
                b.Encapsulate(r.bounds);
            // Its axis: the longest side; its front: the end the bore's widest opening is at is unknown, so both ends
            Vector3 size = b.size;
            Vector3 axis = size.x >= size.y && size.x >= size.z ? Vector3.right : size.y >= size.z ? Vector3.up : Vector3.forward;
            // The bore's centre across the axis: the middle of the bounds (the rail on top shifts it a little)
            Color oldBg = cam.backgroundColor;
            float oldFov = cam.fieldOfView;
            cam.backgroundColor = new Color(1f, 0.5f, 0f);
            cam.fieldOfView = 20f;
            float length = Vector3.Dot(size, axis);
            Vector3 up = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.9f ? Vector3.forward : Vector3.up;
            foreach (var (name, dir) in new[] { ("end_a", axis), ("end_b", -axis) })
            {
                cam.transform.position = b.center + dir * (length * 0.5f + 0.25f);
                cam.transform.LookAt(b.center, up);
                Shoot(cam, cam.targetTexture, $"bore_{name}");
                cam.transform.position = b.center + (dir + Vector3.Cross(axis, up) * 0.35f).normalized * (length * 0.5f + 0.25f);
                cam.transform.LookAt(b.center, up);
                Shoot(cam, cam.targetTexture, $"bore_{name}_angle");
            }
            cam.backgroundColor = oldBg;
            cam.fieldOfView = oldFov;
            Object.DestroyImmediate(part);
        }

        /// <summary>The gun on its own at idle, from the side and three-quarters on, larger: pictures to look at the model by.</summary>
        private static void Showcase(GameObject go, Camera cam)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{PeacekeeperPaths.Clips}/peacekeeper_idle_0_0.anim");
            if (clip != null)
                clip.SampleAnimation(go, 0f);
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true).Where(t => t.name == "stick"))
                t.gameObject.SetActive(false);
            Transform gun = go.GetComponentsInChildren<Transform>(true).First(t => t.name == "j_gun");
            var bounds = new Bounds(gun.position, Vector3.zero);
            foreach (Renderer r in gun.GetComponentsInChildren<Renderer>())
                if (r.enabled)
                    bounds.Encapsulate(r.bounds);
            // The barrel's way (the root to the muzzle) and the side across it: j_gun's own axes aren't the gun's
            Transform flash = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "tag_flash");
            Vector3 barrel = flash != null ? (flash.position - gun.position).normalized : gun.forward;
            Vector3 side = Vector3.Cross(Vector3.up, barrel).normalized;
            // Lit for looking at: a key light from the front right above, a fill from the other side, brighter ambient
            var lights = new List<GameObject>();
            foreach (var (rot, power) in new[] { (Quaternion.LookRotation(-(side + barrel * 0.4f - Vector3.up * 0.8f).normalized), 1.1f),
                         (Quaternion.LookRotation((side - Vector3.up * 0.3f).normalized), 0.45f) })
            {
                var l = new GameObject("showcase_light");
                var light = l.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = power;
                l.transform.rotation = rot;
                lights.Add(l);
            }
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.53f);
            var big = new RenderTexture(1600, 900, 24) { antiAliasing = 8 };
            RenderTexture old = cam.targetTexture;
            cam.targetTexture = big;
            cam.fieldOfView = 30f;
            float dist = bounds.extents.magnitude / Mathf.Tan(15f * Mathf.Deg2Rad) * 0.62f;
            Vector3 up = Vector3.up;
            foreach (var (name, dir) in new[] { ("side_right", side), ("side_left", -side),
                         ("three_quarter", (side + barrel * 0.8f + Vector3.up * 0.35f).normalized),
                         ("three_quarter_back", (-side - barrel * 0.7f + Vector3.up * 0.3f).normalized) })
            {
                cam.transform.position = bounds.center + dir * dist;
                cam.transform.LookAt(bounds.center, up);
                Shoot(cam, big, $"showcase_{name}");
            }
            Closeups(go, cam, big, side, barrel);
            Loadouts(go, cam, big, bounds, side, barrel, dist);
            cam.targetTexture = old;
            Object.DestroyImmediate(big);
            foreach (GameObject l in lights)
                Object.DestroyImmediate(l);
        }

        /// <summary>
        /// The gun with sets of the original's attachments fitted, as the client fits them (PeacekeeperParts): each
        /// attachment's objects on, the gun's own part it replaces off, the silencer moved out to the long barrel's
        /// muzzle. logs/preview_kit_*.png, from the right side and three-quarters on.
        /// </summary>
        private static void Loadouts(GameObject go, Camera cam, RenderTexture rt, Bounds bounds, Vector3 side, Vector3 barrel, float dist)
        {
            var kits = new (string name, string[] fitted)[]
            {
                ("bare", new string[0]),
                ("full", new[] { "barrel", "silencer", "handguard", "dbal", "foregrip", "stock", "grip", "upper", "bolt", "ext_mag" }),
                ("long_ext", new[] { "barrel", "stock", "ext_mag" }),
                ("handguard_grip", new[] { "handguard", "foregrip", "grip", "dbal" }),
                ("silencer_upper_bolt", new[] { "silencer", "upper", "bolt" }),
            };
            var parts = go.GetComponentsInChildren<Transform>(true).Where(t => t.name.Contains("_" + PeacekeeperImporter.PartTag))
                .Select(t => (t.gameObject, part: t.name.Substring(t.name.IndexOf("_" + PeacekeeperImporter.PartTag) + PeacekeeperImporter.PartTag.Length + 1).Split('@')[0])).ToList();
            Transform Find(string n) => go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);
            Transform clip = Find("tag_clip"), flash = Find("peacekeeper_flash"), flashLong = Find("peacekeeper_flash_long");
            var clipParts = clip != null ? clip.GetComponentsInChildren<Renderer>(true).Select(r => r.gameObject).Where(g => !g.name.StartsWith("mod_") && !g.name.StartsWith("patron_")).ToList() : new List<GameObject>();
            var restLocal = parts.ToDictionary(p => p.gameObject, p => p.gameObject.transform.localPosition);
            foreach (var (name, fitted) in kits)
            {
                var on = new HashSet<string>(fitted);
                string[] replaces = { "barrel", "handguard", "stock", "grip", "bolt" };
                foreach (var (part, key) in parts)
                {
                    bool show = key.StartsWith("att_") ? on.Contains(key.Substring(4))
                        : key == "base_handstop" ? !on.Contains("foregrip")
                        : !(key.StartsWith("base_") && replaces.Contains(key.Substring(5)) && on.Contains(key.Substring(5)));
                    part.SetActive(show);
                    part.transform.localPosition = restLocal[part];
                    if (key == "att_silencer" && on.Contains("barrel") && flash != null && flashLong != null)
                        part.transform.position += flashLong.position - flash.position;
                }
                bool otherMag = fitted.Any(f => f.EndsWith("mag"));
                foreach (GameObject g in clipParts)
                    g.SetActive(!otherMag);
                var b = new Bounds(bounds.center, Vector3.zero);
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
                    if (r.enabled && r.gameObject.activeInHierarchy && r.name.Contains("weapon_peacekeeper"))
                        b.Encapsulate(r.bounds);
                float d = b.extents.magnitude / Mathf.Tan(15f * Mathf.Deg2Rad) * 0.62f;
                foreach (var (view, dir) in new[] { ("side", side), ("three_quarter", (side + barrel * 0.8f + Vector3.up * 0.35f).normalized), ("left", -side) })
                {
                    cam.transform.position = b.center + dir * d;
                    cam.transform.LookAt(b.center, Vector3.up);
                    Shoot(cam, rt, $"kit_{name}_{view}");
                }
                // Close: the muzzle end and the ejection port (the port is on the brass tag's side)
                Transform muzzle = on.Contains("silencer") ? Find("peacekeeper_flash") : on.Contains("barrel") ? flashLong : flash;
                Transform brass = Find("tag_brass");
                float fov = cam.fieldOfView;
                cam.fieldOfView = 32f;
                if (muzzle != null)
                {
                    Vector3 at = muzzle.position + (on.Contains("barrel") && on.Contains("silencer") ? flashLong.position - flash.position : Vector3.zero);
                    cam.transform.position = at + (side * 0.9f + Vector3.up * 0.25f).normalized * 0.32f;
                    cam.transform.LookAt(at, Vector3.up);
                    Shoot(cam, rt, $"kit_{name}_muzzle");
                }
                if (brass != null)
                {
                    Vector3 port = Vector3.Dot(brass.position - b.center, side) >= 0 ? side : -side;
                    cam.transform.position = brass.position + (port + Vector3.up * 0.3f).normalized * 0.28f;
                    cam.transform.LookAt(brass.position, Vector3.up);
                    Shoot(cam, rt, $"kit_{name}_port");
                }
                cam.fieldOfView = fov;
            }
            // Back to the bare gun for whatever renders next
            foreach (var (part, key) in parts)
            {
                part.SetActive(!key.StartsWith("att_"));
                part.transform.localPosition = restLocal[part];
            }
            OtherMagazines(go, cam, rt, side, barrel, clipParts);
            foreach (GameObject g in clipParts)
                g.SetActive(true);
        }

        // EFT's own magazines for the M4A1, read from the game's install (not shipped): the gun is drawn with each in its
        // magazine slot, to judge the fit (PeacekeeperClassic.MagazineFit). Skipped without the game.
        private const string GameBundles = "D:/OTHER LAUNCHERS/BUTTERSTATE/EscapeFromTarkov_Data/StreamingAssets/Windows/assets/content/items/mods/magazines";
        private static readonly string[] OtherMagazineBundles =
        {
            "mag_stanag_colt_ar15_std_556x45_30", "mag_stanag_magpul_pmag_gen_m3_556x45_40", "mag_stanag_magpul_pmag_d-60_556x45_60",
            "mag_stanag_surefire_mag5_556x45_100", "mag_stanag_magpul_pmag_gen_m3_556x45_10_blk",
        };

        /// <summary>
        /// The gun at idle with each of the M4A1's magazines in mod_magazine at full size, the original's clip hidden, as
        /// the client shows them (PeacekeeperParts.FitMagazine): logs/preview_mag_&lt;name&gt;_*.png. Their materials need
        /// EFT's shaders, so they're drawn in a plain grey.
        /// </summary>
        private static void OtherMagazines(GameObject go, Camera cam, RenderTexture rt, Vector3 side, Vector3 barrel, List<GameObject> clipParts)
        {
            Transform slot = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "mod_magazine");
            if (slot == null || !Directory.Exists(GameBundles))
            {
                Debug.LogWarning("[Peacekeeper] Preview: no mod_magazine or no game install; the M4A1 magazines aren't drawn");
                return;
            }
            var grey = new Material(Shader.Find("Standard")) { color = new Color(0.25f, 0.25f, 0.27f) };
            Vector3 oldScale = slot.localScale;
            slot.localScale = Vector3.one;
            foreach (GameObject g in clipParts)
                g.SetActive(false);
            foreach (string name in OtherMagazineBundles)
            {
                string file = Path.Combine(GameBundles, name + ".bundle");
                if (!File.Exists(file))
                    continue;
                AssetBundle bundle = AssetBundle.LoadFromFile(file);
                if (bundle == null)
                {
                    Debug.LogWarning($"[Peacekeeper] Preview: {name} wouldn't load");
                    continue;
                }
                GameObject source = bundle.LoadAllAssets<GameObject>().FirstOrDefault(g => g.transform.parent == null && g.name == name)
                    ?? bundle.LoadAllAssets<GameObject>().FirstOrDefault(g => g.transform.parent == null);
                if (source != null)
                {
                    GameObject mag = Object.Instantiate(source, slot, false);
                    mag.transform.localPosition = Vector3.zero;
                    mag.transform.localRotation = PeacekeeperClassic.ModInSlot; // as the game puts it in
                    mag.transform.localScale = Vector3.one;
                    // Only the first LOD, in grey
                    foreach (Renderer r in mag.GetComponentsInChildren<Renderer>(true))
                    {
                        r.enabled = r.name.EndsWith("LOD0") || !r.name.Contains("LOD");
                        r.sharedMaterials = Enumerable.Repeat(grey, r.sharedMaterials.Length).ToArray();
                    }
                    foreach (LODGroup lods in mag.GetComponentsInChildren<LODGroup>(true))
                        lods.enabled = false;
                    var b = new Bounds(slot.position, Vector3.zero);
                    foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
                        if (r.enabled && r.gameObject.activeInHierarchy && !r.name.Contains("stick"))
                            b.Encapsulate(r.bounds);
                    float d = b.extents.magnitude / Mathf.Tan(15f * Mathf.Deg2Rad) * 0.62f;
                    string tag = name.Replace("mag_stanag_", "");
                    foreach (var (view, dir) in new[] { ("side", side), ("three_quarter", (side + barrel * 0.8f + Vector3.up * 0.35f).normalized), ("left", -side) })
                    {
                        cam.transform.position = b.center + dir * d;
                        cam.transform.LookAt(b.center, Vector3.up);
                        Shoot(cam, rt, $"mag_{tag}_{view}");
                    }
                    // Close on the well, from the side and from below
                    float fov = cam.fieldOfView;
                    cam.fieldOfView = 32f;
                    Vector3 well = slot.position;
                    cam.transform.position = well + (side + Vector3.up * 0.1f).normalized * 0.3f;
                    cam.transform.LookAt(well, Vector3.up);
                    Shoot(cam, rt, $"mag_{tag}_well");
                    cam.transform.position = well + (barrel * 0.6f + side * 0.4f - Vector3.up * 0.2f).normalized * 0.3f;
                    cam.transform.LookAt(well, Vector3.up);
                    Shoot(cam, rt, $"mag_{tag}_front");
                    cam.fieldOfView = fov;
                    Object.DestroyImmediate(mag);
                }
                bundle.Unload(true);
            }
            slot.localScale = oldScale;
        }

        /// <summary>
        /// Close views of the working parts (user, 2026-12-13: the chamber, the magazine and its feed, the ejection): the
        /// ejection port from its side and from above, the bolt in the middle of a shot, and the magazine pulled down out of
        /// its well, its top from above and the well from below. logs/preview_close_*.png.
        /// </summary>
        private static void Closeups(GameObject go, Camera cam, RenderTexture rt, Vector3 side, Vector3 barrel)
        {
            Transform Find(string n) => go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);
            Transform brass = Find("tag_brass"), bore = Find("tag_barrel"), clip = Find("tag_clip");
            if (brass == null || bore == null)
            {
                Debug.LogWarning("[Peacekeeper] Close-ups: no tag_brass / tag_barrel");
                return;
            }
            // The port's side: where the brass tag sits off the bore
            Vector3 off = brass.position - bore.position;
            off -= barrel * Vector3.Dot(off, barrel);
            Vector3 port = (Vector3.Dot(off, side) >= 0 ? side : -side);
            Vector3 up = Vector3.Cross(barrel, port).normalized;
            if (Vector3.Dot(up, Vector3.up) < 0)
                up = -up;
            cam.fieldOfView = 32f;
            void View(string name, Vector3 at, Vector3 from, float dist)
            {
                cam.transform.position = at + from.normalized * dist;
                cam.transform.LookAt(at, up);
                Shoot(cam, rt, $"close_{name}");
            }
            // PK_DEBUG_INSIDE=1: the generated insides in loud colours (lining red, bolt green), to tell them from the model
            if (System.Environment.GetEnvironmentVariable("PK_DEBUG_INSIDE") == "1")
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                {
                    string m = r.sharedMaterial != null ? r.sharedMaterial.name : "";
                    if (m.StartsWith("peacekeeper_inside") || m.StartsWith("peacekeeper_bolt_steel"))
                        r.material = new Material(Shader.Find("Unlit/Color")) { color = m.StartsWith("peacekeeper_inside") ? Color.red : Color.green };
                }
            AddStandInRounds(go, clip);
            View("port", brass.position, port + up * 0.25f, 0.22f);
            View("port_above", brass.position, up + port * 0.4f, 0.22f);
            View("port_ahead", brass.position, barrel + port * 0.6f + up * 0.3f, 0.25f);
            // The bolt mid-shot (the shot clip's middle)
            string fire = Directory.GetFiles(PeacekeeperPaths.Clips, "peacekeeper_fire*.anim").FirstOrDefault();
            if (fire != null)
            {
                var clip0 = AssetDatabase.LoadAssetAtPath<AnimationClip>(fire.Replace('\\', '/'));
                for (int i = 1; i <= 3; i++)
                {
                    clip0.SampleAnimation(go, clip0.length * i / 4f);
                    View($"port_fire_{i}", brass.position, port + up * 0.25f, 0.22f);
                }
                var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{PeacekeeperPaths.Clips}/peacekeeper_idle_0_0.anim");
                if (idle != null)
                    idle.SampleAnimation(go, 0f);
            }
            if (clip != null)
            {
                Vector3 was = clip.position;
                Vector3 drop = -up * 0.16f;
                clip.position += drop;
                View("mag_top", clip.position, up + port * 0.35f - barrel * 0.2f, 0.2f);
                View("mag_side", clip.position, port, 0.35f);
                View("well_below", was, -up + port * 0.3f + barrel * 0.15f, 0.24f);
                clip.position = was;
            }
            // Every bone the gun has, where it is (for placing the inside parts)
            foreach (Transform t in Find("j_gun").GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("tag_")))
                Debug.Log($"[Peacekeeper] Bone {t.name}: along {Vector3.Dot(t.position - bore.position, barrel):0.000} side {Vector3.Dot(t.position - bore.position, port):0.000} up {Vector3.Dot(t.position - bore.position, up):0.000}");
        }

        /// <summary>
        /// Brass stand-ins for the rounds the client draws (PeacekeeperChamber, PeacekeeperMagRounds), placed the same
        /// way (5.56: 5.7 cm long, 9.6 mm across): one in the chamber, its head on the marker, and a staggered stack of
        /// ten in the magazine, top first, so the port and the holes can be judged without the game.
        /// </summary>
        private static void AddStandInRounds(GameObject go, Transform clip)
        {
            const float length = 0.057f, diameter = 0.0096f;
            var brassMat = new Material(Shader.Find("Standard")) { color = new Color(0.78f, 0.6f, 0.3f) };
            brassMat.SetFloat("_Metallic", 0.9f);
            brassMat.SetFloat("_Glossiness", 0.6f);
            GameObject Round(Transform parent, Vector3 centre, Vector3 axis)
            {
                var r = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                r.name = "standin_round";
                Object.DestroyImmediate(r.GetComponent<Collider>());
                r.GetComponent<Renderer>().sharedMaterial = brassMat;
                r.transform.SetParent(parent, false);
                r.transform.localPosition = centre;
                r.transform.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
                r.transform.localScale = new Vector3(diameter, length * 0.5f, diameter);
                return r;
            }
            Transform Find(string n) => go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);
            Transform chamber = Find("peacekeeper_chamber"), tip = Find("peacekeeper_chamber_tip");
            if (chamber != null && tip != null)
            {
                Vector3 fwd = (tip.position - chamber.position).normalized;
                Round(chamber.parent, chamber.parent.InverseTransformPoint(chamber.position + fwd * length * 0.5f), chamber.parent.InverseTransformDirection(fwd));
            }
            if (clip == null)
                return;
            // PeacekeeperMagRounds: the clip's frame, forward +X, down +Z, across +Y; the top in the middle of the meshes'
            // bounds, 1.4 mm forward; each round 0.75 + 0.55 per round diameters down, staggered 0.45 either side
            Bounds b = default;
            bool any = false;
            foreach (MeshFilter m in clip.GetComponentsInChildren<MeshFilter>(true))
            {
                if (m.sharedMesh == null || m.name.StartsWith("standin"))
                    continue;
                Bounds lb = m.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = lb.center + Vector3.Scale(lb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    Vector3 p = clip.InverseTransformPoint(m.transform.TransformPoint(corner));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            if (!any)
                return;
            Vector3 top = new Vector3(b.center.x, b.center.y, b.min.z) + Vector3.right * 0.0014f;
            for (int i = 0; i < 10; i++)
            {
                float drop = (i == 0 ? 0.7f : 0.75f + 0.7f + 0.55f * (i - 1)) * diameter;
                float side = i == 0 ? 0f : (i % 2 == 1 ? 0.45f : -0.45f) * diameter;
                Round(clip, top + Vector3.forward * drop + Vector3.up * side, Vector3.right);
            }
        }

        /// <summary>A thin box from each arm bone to each child, parented to the bone so it follows the pose.</summary>
        // Clips whose arms move off the original's (built here, not by Black Ops): each is checked for the arms
        // coming at the eye (user, 2026-12-14: the inspect "sends the arm into the player")
        private static readonly string[] ClearanceClips = { "peacekeeper_inspect_", "peacekeeper_magcheck_", "peacekeeper_chambercheck_", "peacekeeper_reload_stow", "peacekeeper_firemode_", "peacekeeper_reload_empty_", "peacekeeper_idle_" };
        // Nearer than this, in front of the eye and inside the view, an arm (a sleeve some 5 cm round) fills the screen
        private const float ClearanceWarn = 0.16f;

        /// <summary>
        /// Per clip, the nearest any arm bone (upper arm to hand, not the fingers) comes to the first-person eye while in
        /// front of it and inside a 60 degree cone round the view: logs it, and warns under ClearanceWarn.
        /// </summary>
        private static void ArmClearance(GameObject go, Transform eye)
        {
            var bones = go.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("Base Human") && !t.name.Contains("Digit") && (t.name.Contains("Forearm") || t.name.Contains("UpperArm") || t.name.Contains("Upperarm") || t.name.Contains("Palm")))
                .SelectMany(t => t.Cast<Transform>().Where(c => c.name.StartsWith("Base Human") && !c.name.Contains("Digit")).Select(c => (from: t, to: c)))
                .ToList();
            foreach (string file in Directory.GetFiles(PeacekeeperPaths.Clips, "*.anim").OrderBy(f => f))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!ClearanceClips.Any(name.StartsWith))
                    continue;
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(file.Replace('\\', '/'));
                int frames = Mathf.Max(1, Mathf.RoundToInt(clip.length * 30f));
                float best = float.MaxValue;
                int bestFrame = 0, close = 0;
                string bestBone = null;
                for (int f = 0; f <= frames; f++)
                {
                    clip.SampleAnimation(go, f / 30f);
                    Vector3 at = eye.position, look = eye.rotation * Vector3.down;
                    float nearest = float.MaxValue;
                    string bone = null;
                    foreach (var (from, to) in bones)
                    {
                        Vector3 a = from.position, b = to.position, ab = b - a;
                        float k = ab.sqrMagnitude < 1e-8f ? 0f : Mathf.Clamp01(Vector3.Dot(at - a, ab) / ab.sqrMagnitude);
                        Vector3 p = a + ab * k, d = p - at;
                        if (Vector3.Angle(look, d) > 60f)
                            continue;
                        if (d.magnitude < nearest)
                        {
                            nearest = d.magnitude;
                            bone = from.name;
                        }
                    }
                    if (nearest < ClearanceWarn)
                        close++;
                    if (nearest < best)
                    {
                        best = nearest;
                        bestFrame = f;
                        bestBone = bone;
                    }
                }
                string line = $"[Peacekeeper] Arm clearance {name}: nearest {best * 100f:0.0} cm ({bestBone}, frame {bestFrame}), {close} frame(s) under {ClearanceWarn * 100f:0} cm";
                if (close > 0)
                    Debug.LogWarning(line);
                else
                    Debug.Log(line);
            }
        }

        private static void AddSticks(Transform root)
        {
            var mat = new Material(Shader.Find("Standard")) { color = new Color(0.85f, 0.6f, 0.45f) };
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Base Human")).ToList())
            {
                foreach (Transform child in t.Cast<Transform>().Where(c => c.name.StartsWith("Base Human")).ToList())
                {
                    float length = child.localPosition.magnitude;
                    if (length < 1e-4f)
                        continue;
                    var stick = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    stick.name = "stick";
                    Object.DestroyImmediate(stick.GetComponent<Collider>());
                    stick.GetComponent<Renderer>().sharedMaterial = mat;
                    stick.transform.SetParent(t, false);
                    stick.transform.localPosition = child.localPosition * 0.5f;
                    stick.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, child.localPosition.normalized);
                    bool finger = t.name.Contains("Digit") || child.name.Contains("Digit");
                    float w = finger ? 0.012f : 0.035f;
                    stick.transform.localScale = new Vector3(w, w, length);
                }
            }
        }

        private static void Shoot(Camera cam, RenderTexture rt, string name)
        {
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(PeacekeeperPaths.LogsDir, $"preview_{name}.png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
