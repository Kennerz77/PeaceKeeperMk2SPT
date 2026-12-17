using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Peacekeeper.Editor
{
    /// <summary>
    /// Unity 2022.3.43f1 editor helpers for the Peacekeeper.
    /// Menu: Peacekeeper > 1. Import Peacekeeper, then Peacekeeper > 2. Build bundles.
    /// Batch: Unity.exe -batchmode -quit -projectPath ... -executeMethod Peacekeeper.Editor.PeacekeeperBundleTools.RunAllBatch
    /// </summary>
    public static class PeacekeeperBundleTools
    {
        private const string BuildDir = "AssetBundles";
        // Only this install. Do NOT point at D:\OTHER LAUNCHERS\BSTATE GAMES.
        private const string ServerModDir = @"D:\OTHER LAUNCHERS\BUTTERSTATE\SPT_Runtime\user\mods\Peacekeeper";
        // Bundle keys are paths under the server mod's bundles folder; the item templates point at the same keys
        private const string KeyFolder = "Peacekeeper";
        private const string PluginDir = @"D:\OTHER LAUNCHERS\BUTTERSTATE\BepInEx\plugins\Peacekeeper";

        // The gun, its magazine, and each attachment's mod item (mod_peacekeeper_<name>, see PeacekeeperImporter.BuildPartPrefabs)
        private static readonly (string bundle, string asset)[] Bundles = new[]
        {
            ($"{PeacekeeperPaths.ContainerName}.bundle", PeacekeeperImporter.ContainerPrefabPath),
            ($"{PeacekeeperPaths.MagName}.bundle", PeacekeeperImporter.MagPrefabPath),
        }.Concat(PeacekeeperClassic.Attachments.Select(a =>
            ($"{Path.GetFileNameWithoutExtension(PeacekeeperImporter.PartPrefabPath(a.name))}.bundle", PeacekeeperImporter.PartPrefabPath(a.name)))).ToArray();

        [MenuItem("Peacekeeper/2. Build bundles")]
        public static void BuildMenu()
        {
            if (Build())
                EditorUtility.RevealInFinder(Path.Combine(ServerModDir, "bundles"));
        }

        public static bool Build()
        {
            foreach (var (_, asset) in Bundles)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(asset) == null)
                {
                    Debug.LogError($"[Peacekeeper] No prefab at {asset}. Run the import first.");
                    return false;
                }
            }

            Directory.CreateDirectory(BuildDir);
            // EFT finds the prefab by name: the asset whose name is the bundle's file name without the extension
            AssetBundleBuild[] builds = Bundles.Select(b => new AssetBundleBuild { assetBundleName = b.bundle, assetNames = new[] { b.asset } })
                .ToArray();
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(BuildDir, builds, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
            if (manifest == null)
            {
                Debug.LogError("[Peacekeeper] Bundle build failed; see console.");
                return false;
            }

            string dest = Path.Combine(ServerModDir, "bundles", KeyFolder);
            Directory.CreateDirectory(dest);
            foreach (var (bundle, _) in Bundles)
            {
                File.Copy(Path.Combine(BuildDir, bundle), Path.Combine(dest, bundle), true);
                Debug.Log($"[Peacekeeper] {bundle}: {new FileInfo(Path.Combine(dest, bundle)).Length / 1024} KB");
            }

            // SPT loads a mod's bundles from bundles.json next to its DLL. Each bundle is self-contained (its shaders
            // and textures are inside), so nothing depends on the game's own bundles.
            string entries = string.Join(",\n", Bundles.Select(b => $"    {{ \"key\": \"{KeyFolder}/{b.bundle}\", \"dependencyKeys\": [] }}"));
            File.WriteAllText(Path.Combine(ServerModDir, "bundles.json"), "{\n  \"manifest\": [\n" + entries + "\n  ]\n}\n");
            Debug.Log($"[Peacekeeper] Built and copied bundles -> {dest}");

            return true;
        }

        public static void RunAllBatch()
        {
            try
            {
                PeacekeeperImporter.ImportAll();
                PeacekeeperPreview.RenderBatch();
                PeacekeeperIcons.RenderAll();
                if (!Build())
                    EditorApplication.Exit(1);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>Import and previews only (no bundles), for checking the retarget.</summary>
        /// <summary>The previews alone, from the prefab the last import left (no import): quick looks while working on it.</summary>
        public static void RenderOnlyBatch()
        {
            try
            {
                PeacekeeperPreview.RenderBatch();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        public static void PreviewBatch()
        {
            try
            {
                PeacekeeperImporter.ImportAll();
                PeacekeeperPreview.RenderBatch();
                PeacekeeperIcons.RenderAll();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }
    }
}
