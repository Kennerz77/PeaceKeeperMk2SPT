using System.Text.Json.Serialization;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Inventory;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.DI.Routing;
using SPTarkov.Server.Core.Utils;

namespace PeacekeeperServer;

/// <summary>Body of the client's debug give: "weapon" (the gun, loaded), "clip" (a full spare clip) or "parts" (one of
/// every attachment, and a few of the M4A1's magazines, the magazines full).</summary>
public record PeacekeeperGiveRequest : BaseInteractionRequestData
{
    [JsonPropertyName("item")]
    public string? Item { get; set; }
}

/// <summary>
/// The F12 debug give (hideout, for testing): the gun loaded plus three spare clips, one more clip, or one of every
/// attachment plus a few of the M4A1's magazines (to try them in the gunsmith), straight into
/// the stash through the reply, so the client sees them at once. Free. The client only offers it in dev builds.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class PeacekeeperDebugGive(ISptLogger<PeacekeeperDebugGive> logger, InventoryHelper inventoryHelper, HttpResponseUtil httpResponseUtil)
{
    public const string GiveAction = "PeacekeeperDebugGive";

    // Colt AR-15 30, Magpul PMAG 40, Magpul PMAG D-60, SureFire MAG5-100
    private static readonly MongoId[] M4Magazines =
        [new("55d4887d4bdc2d962f8b4570"), new("544a378f4bdc2d30388b4567"), new("59c1383d86f774290a37e0ca"), new("5c6592372e221600133e47d7")];

    public ItemEventRouterResponse Give(PmcData pmcData, PeacekeeperGiveRequest body, MongoId sessionId, ItemEventRouterResponse output)
    {
        var bundles = new List<List<Item>>();
        if (body.Item == "weapon")
        {
            bundles.Add(Weapon());
            for (int i = 0; i < 3; i++)
                bundles.Add(Clip(null, null, PeacekeeperIds.ClipShots));
        }
        else if (body.Item == "clip")
        {
            bundles.Add(Clip(null, null, PeacekeeperIds.ClipShots));
        }
        else if (body.Item == "parts")
        {
            foreach (PartDef part in PeacekeeperPartIds.Parts)
                bundles.Add(part.Slot == "mod_magazine"
                    ? Magazine(part.Id, part.Attachment.StartsWith("ext") ? PeacekeeperPartIds.ExtendedShots : PeacekeeperIds.ClipShots)
                    : [new Item { Id = new MongoId(), Template = part.Id }]);
            // The M4A1's magazines fit too: a standard, a 40, a drum and a quad stack, each as long as the server has it
            foreach (MongoId mag in M4Magazines.Where(PeacekeeperIds.Shots.ContainsKey))
                bundles.Add(Magazine(mag, PeacekeeperIds.ShotsOf(mag)));
        }
        if (bundles.Count == 0)
            return httpResponseUtil.AppendErrorToOutput(output, "Nothing to give.");
        if (!inventoryHelper.CanPlaceItemsInInventory(sessionId, bundles))
            return httpResponseUtil.AppendErrorToOutput(output, "No room in your stash.");
        inventoryHelper.AddItemsToStash(sessionId, new AddItemsDirectRequest { ItemsWithModsToAdd = bundles, FoundInRaid = false }, pmcData, output);
        logger.Info($"[Peacekeeper] Debug give to {pmcData.Info?.Nickname}: {body.Item} ({bundles.Count} item(s))");
        return output;
    }

    /// <summary>The gun ready to fire: one charge chambered, the rest of a full clip in it.</summary>
    private static List<Item> Weapon()
    {
        MongoId gun = new();
        var items = new List<Item>
        {
            new() { Id = gun, Template = PeacekeeperIds.Weapon, Upd = new Upd { FireMode = new UpdFireMode { FireMode = "fullauto" } } },
            new() { Id = new MongoId(), Template = PeacekeeperIds.DefaultRound, ParentId = gun.ToString(), SlotId = "patron_in_weapon", Upd = new Upd { StackObjectsCount = 1 } },
        };
        items.AddRange(Clip(gun.ToString(), "mod_magazine", PeacekeeperIds.ClipShots - 1));
        return items;
    }

    private static List<Item> Clip(string? parent, string? slot, int shots) => Magazine(PeacekeeperIds.Clip, shots, parent, slot);

    /// <summary>A magazine of the given template, holding <paramref name="shots"/> rounds (its normal-play size).</summary>
    private static List<Item> Magazine(MongoId template, int shots, string? parent = null, string? slot = null)
    {
        MongoId clip = new();
        var items = new List<Item> { new() { Id = clip, Template = template, ParentId = parent, SlotId = slot } };
        if (shots > 0)
            items.Add(new Item { Id = new MongoId(), Template = PeacekeeperIds.DefaultRound, ParentId = clip.ToString(), SlotId = "cartridges", Location = 0, Upd = new Upd { StackObjectsCount = shots } });
        return items;
    }
}

/// <summary>Routes the client's PeacekeeperDebugGive item event.</summary>
[Injectable(TypePriority = OnLoadOrder.Routers)]
public class PeacekeeperDebugGiveRouter(PeacekeeperDebugGive give) : ItemEventRouter([
    new ItemRouteAction<PeacekeeperGiveRequest>(PeacekeeperDebugGive.GiveAction,
        (url, pmcData, body, sessionID, output, cancellationToken) => ValueTask.FromResult(give.Give(pmcData, body, sessionID, output))),
]) { }
