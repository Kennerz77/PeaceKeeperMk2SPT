using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// Loads the model of one of the game's own items, to borrow from: once, in the background, from the moment the item
    /// factory exists (the main menu). Its bundles stay loaded for good, so nothing borrowed goes missing.
    /// </summary>
    internal static class PeacekeeperVanilla
    {
        // Held for good: an item's bundles stay loaded while its token is
        private static readonly List<object> Tokens = new List<object>();

        /// <summary>Hands the item's prefab to <paramref name="use"/>; a failure is one warning, "<paramref name="what"/> ... (why); <paramref name="instead"/>". <paramref name="then"/> runs either way.</summary>
        public static void Borrow(string template, string what, string instead, Action<GameObject> use, Action then = null) =>
            PeacekeeperPlugin.Runner.StartCoroutine(Load(template, why =>
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper: {what} didn't load ({why}); {instead}"), use, then));

        private static IEnumerator Load(string template, Action<string> fail, Action<GameObject> use, Action then)
        {
            yield return Load(template, fail, use);
            then?.Invoke();
        }

        private static IEnumerator Load(string template, Action<string> fail, Action<GameObject> use)
        {
            var wait = new WaitForSecondsRealtime(1f);
            while (!Singleton<ItemFactory>.Instantiated || !Singleton<IEasyAssets>.Instantiated)
                yield return wait;
            Item item = null;
            Task bundles = null;
            try
            {
                item = Singleton<ItemFactory>.Instance.CreateItem(MongoID.Generate(), template, null);
                if (item != null)
                {
                    var token = item.GetAllBundleTokens();
                    Tokens.Add(token);
                    bundles = EasyAssetsExtensions.WaitForAllBundlesJob(token, () => { }, CancellationToken.None, null);
                }
            }
            catch (Exception e)
            {
                fail(e.Message);
                yield break;
            }
            if (bundles == null)
            {
                fail("its template isn't in the game");
                yield break;
            }
            while (!bundles.IsCompleted)
                yield return null;
            if (bundles.IsFaulted)
            {
                fail("its bundles failed");
                yield break;
            }
            try
            {
                GameObject prefab = Singleton<IEasyAssets>.Instance.GetAsset<GameObject>(item.Prefab);
                if (prefab == null)
                    fail("no model in its bundle");
                else
                    use(prefab);
            }
            catch (Exception e)
            {
                fail(e.Message);
            }
        }
    }
}
