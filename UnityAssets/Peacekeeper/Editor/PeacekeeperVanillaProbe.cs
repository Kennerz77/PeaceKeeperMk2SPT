using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Peacekeeper.Editor
{
    /// <summary>
    /// Dev check, never shipped: plays the game's own M4A1 and SCAR-L hands clips (read from the installed game's bundles) on
    /// the imported gun, with the fit the client gives it (src/PeacekeeperM4.cs: keep the numbers here the same), and
    /// writes where the hands, the bolt and the magazine go, plus pictures from the player's eye and from the gun's left.
    /// Run: Unity -batchmode -quit -projectPath UnityProject -executeMethod Peacekeeper.Editor.PeacekeeperVanillaProbe.Run
    /// </summary>
    public static class PeacekeeperVanillaProbe
    {
        private const string Game = @"D:\OTHER LAUNCHERS\BUTTERSTATE\EscapeFromTarkov_Data\StreamingAssets\Windows\assets\content\weapons\";
        private static readonly string Out = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "logs", "probe"));

        // As in src/PeacekeeperM4.cs
        private static readonly Vector3 GripShift = new Vector3(0f, -0.257f, -0.079f);
        private static readonly Vector3 M4Magazine = new Vector3(0.0001f, -0.4037f, -0.0115f), ScarMagazine = new Vector3(0f, -0.4085f, -0.0078f);
        private static readonly Vector3 M4Bolt = new Vector3(-0.0001f, -0.4205f, -0.0017f), ScarBolt = new Vector3(0f, -0.3830f, 0.0214f);

        private static readonly Vector3 M4LeftHand = new Vector3(-0.0417f, -0.4280f, -0.0871f), HoldShift = new Vector3(0f, -0.03f, 0f), HandleShift = new Vector3(-0.011f, 0.030f, 0.006f);

        private static readonly (string clip, bool scar)[] Clips =
        {
            ("m4a1_grip_0_armed", false), ("m4a1_mag_out_0", false), ("m4a1_mag_in_0", false), ("m4a1_check_0_3", false), ("m4a1_look", false),
            ("m4a1_reload_catch_0", false), ("m4a1_fire", false), ("m4a1_firemode_0", false), ("m4a1_check_chamber", false),
            ("scar_16_check_chamber", true), ("scar_16_misfire", true), ("scar_16_jam_shell", true), ("scar_16_jam_feed", true),
            ("scar_16_jam_hardslide", true), ("scar_16_jam_softslide", true), ("scar_16_charge_0", true), ("scar_16_out_to_idle_arm_0", true),
            ("scar_16_idle_armed", true),
        };

        public static void Run()
        {
            Directory.CreateDirectory(Out);
            var found = new Dictionary<string, AnimationClip>();
            foreach (string file in new[] { @"m4a1\client_assets.bundle", @"scar\client_assets.bundle", @"weapon_root_anim_fix.bundle",
                         @"scar\weapon_fn_mk16_556x45_fde_container.bundle" })
            {
                AssetBundle bundle = AssetBundle.LoadFromFile(Game + file);
                if (bundle == null)
                {
                    Debug.LogError("[Probe] Not loaded: " + file);
                    continue;
                }
                foreach (string name in bundle.GetAllAssetNames())
                    foreach (Object o in bundle.LoadAssetWithSubAssets(name).Where(o => o != null))
                    {
                        if (o is RuntimeAnimatorController c)
                        {
                            foreach (AnimationClip clip in c.animationClips)
                                if (clip != null)
                                    found[clip.name] = clip;
                        }
                        else if (o is AnimationClip alone)
                            found[alone.name] = alone;
                    }
                // Clips the bundle holds without listing them: loaded with whatever uses them
                foreach (AnimationClip clip in Resources.FindObjectsOfTypeAll<AnimationClip>())
                    if (!found.ContainsKey(clip.name))
                        found[clip.name] = clip;
                Debug.Log($"[Probe] {file}: {found.Count} clips so far");
            }
            Debug.Log($"[Probe] {found.Count} clips");
            var log = new StringBuilder();
            foreach ((string name, bool scar) in Clips)
            {
                if (!found.TryGetValue(name, out AnimationClip clip))
                {
                    log.AppendLine("MISSING " + name);
                    continue;
                }
                Play(clip, scar, log);
            }
            File.WriteAllText(Path.Combine(Out, "probe.txt"), log.ToString());
            AssetBundle.UnloadAllAssetBundles(true);
            Debug.Log("[Probe] done");
        }

        private static void Play(AnimationClip clip, bool scar, StringBuilder log)
        {
            GameObject gun = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PeacekeeperImporter.WeaponPrefabPath));
            try
            {
                Transform[] all = gun.GetComponentsInChildren<Transform>(true);
                Transform T(string n) => all.First(t => t.name == n);
                Transform weapon = all.First(t => t.name == "weapon" && t.parent.name == "Weapon_root_anim");
                Transform jgun = T("j_gun"), bolt = T("weapon_bolt"), boltMesh = T("tag_bolt_animate"), mag = T("mod_magazine"), clipBone = T("tag_clip");
                Vector3 magFix = mag.localPosition + GripShift - (scar ? ScarMagazine : M4Magazine);
                Vector3 clipOff = weapon.InverseTransformPoint(clipBone.position) - mag.localPosition;
                Quaternion clipTurn = Quaternion.Inverse(weapon.rotation) * clipBone.rotation;
                Vector3 boltRest = boltMesh.localPosition;
                jgun.localPosition += GripShift;
                foreach (Transform t in all)
                    if (t.name.Contains("_part_att_"))
                        t.gameObject.SetActive(false);
                foreach (string n in new[] { "mod_stock", "mod_pistol_grip", "mod_reciever" })
                    foreach (Renderer r in T(n).GetComponentsInChildren<Renderer>(true))
                        r.enabled = false;
                Material skin = new Material(Shader.Find("Standard")) { color = new Color(0.75f, 0.6f, 0.5f) };
                var joints = all.Where(t => t.name.Contains("Palm") || t.name.Contains("Digit")).ToList();
                var bones = new List<(Transform a, Transform b, Transform bar)>();
                foreach (Transform j in joints.Where(j => joints.Contains(j.parent)))
                    bones.Add((j.parent, j, Bar(skin, j.name.Contains("Digit") && j.parent.name.Contains("Palm") ? 0.011f : 0.009f)));
                Transform left = T("weapon_L_IK_marker"), right = T("weapon_R_IK_marker");
                Vector3 leftMove = Vector3.zero;
                log.AppendLine($"== {clip.name} {clip.length:F2}s");
                int frames = Mathf.Max(1, Mathf.RoundToInt(clip.length * 10f));
                int shots = 6;
                var sheet = new Texture2D(480 * shots, 360 * 2, TextureFormat.RGB24, false);
                for (int f = 0; f <= frames; f++)
                {
                    Sample(f / (float)frames);
                    Vector3 cm(Vector3 v) => v * 100f;
                    log.AppendLine($"  {f / (float)frames:F2} L {cm(left.localPosition):F1} palmL {cm(weapon.InverseTransformPoint(T("Base HumanLPalm").position)):F1} tipL {cm(weapon.InverseTransformPoint(T("Base HumanLDigit23").position)):F1} bolt {cm(bolt.localPosition):F1} mag {cm(mag.localPosition - magFix):F1} turn {mag.localEulerAngles:F0} patron {cm(T("patron_in_weapon").localPosition):F1} shell {cm(T("shellport").localPosition):F1} weapon {cm(weapon.localPosition):F1} index {T("Base HumanRDigit21").localEulerAngles:F0} {T("Base HumanRDigit22").localEulerAngles:F0}");
                }
                for (int s = 0; s < shots; s++)
                {
                    Sample((s + 0.5f) / shots);
                    Transform eye = T("Camera_animated");
                    // EFT's camera bone looks along its own -Y with +Z up, as its weapon space does
                    Shot(sheet, s * 480, 360, eye.position, weapon.parent.rotation * Quaternion.LookRotation(Vector3.down, Vector3.forward), 60f, false);
                    Vector3 mid = weapon.TransformPoint(new Vector3(0f, -0.42f, -0.02f));
                    Vector3 side = weapon.TransformDirection(Vector3.left);
                    Shot(sheet, s * 480, 0, mid + side * 1f, Quaternion.LookRotation(-side, weapon.TransformDirection(Vector3.forward)), 34f, true);
                }
                File.WriteAllBytes(Path.Combine(Out, clip.name + ".png"), sheet.EncodeToPNG());
                foreach (var (_, _, bar) in bones)
                    Object.DestroyImmediate(bar.gameObject);

                void Sample(float u)
                {
                    clip.SampleAnimation(gun, u * clip.length);
                    foreach (string n in new[] { "mod_stock", "mod_pistol_grip", "mod_reciever" })
                        T(n).localScale = Vector3.one * 0.001f;
                    Vector3 rest = scar ? ScarBolt : M4Bolt;
                    boltMesh.localPosition = boltRest + jgun.InverseTransformVector(weapon.TransformVector(bolt.localPosition - rest));
                    mag.localPosition += magFix;
                    float hold = Mathf.SmoothStep(1f, 0f, Vector3.Distance(left.localPosition, M4LeftHand) / 0.1f);
                    leftMove = weapon.TransformVector(Vector3.Lerp(scar ? HandleShift : magFix, HoldShift, hold));
                    clipBone.SetPositionAndRotation(weapon.TransformPoint(mag.localPosition + mag.localRotation * clipOff), weapon.rotation * mag.localRotation * clipTurn);
                    foreach (var (a, b, bar) in bones)
                    {
                        Vector3 move = a.name.Contains("HumanL") ? leftMove : Vector3.zero;
                        Vector3 p = a.position + move, q = b.position + move;
                        bar.position = (p + q) / 2f;
                        bar.localScale = new Vector3(bar.localScale.x, Mathf.Max(0.004f, (p - q).magnitude / 2f + 0.004f), bar.localScale.z);
                        if ((q - p).sqrMagnitude > 1e-8f)
                            bar.rotation = Quaternion.FromToRotation(Vector3.up, q - p);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(gun);
            }
        }

        private static Transform Bar(Material m, float radius)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.GetComponent<Renderer>().sharedMaterial = m;
            g.transform.localScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            return g.transform;
        }

        private static void Shot(Texture2D sheet, int x, int y, Vector3 at, Quaternion look, float fov, bool side)
        {
            var go = new GameObject("probe_cam");
            var light = new GameObject("probe_light");
            var rt = RenderTexture.GetTemporary(480, 360, 24);
            try
            {
                var l = light.AddComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.3f;
                light.transform.rotation = look * Quaternion.Euler(35f, 25f, 0f);
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.55f);
                var cam = go.AddComponent<Camera>();
                cam.transform.SetPositionAndRotation(at, look);
                cam.nearClipPlane = 0.01f;
                cam.fieldOfView = fov;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = side ? new Color(0.25f, 0.28f, 0.25f) : new Color(0.3f, 0.3f, 0.36f);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0, 0, 480, 360), x, y);
                sheet.Apply();
            }
            finally
            {
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(light);
            }
        }
    }
}
