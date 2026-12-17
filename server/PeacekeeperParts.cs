using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Modding.Custom;
using Path = System.IO.Path;

namespace PeacekeeperServer;

/// <summary>
/// One of the original's Peacekeeper attachments as an EFT mod (user, 2026-12-13: "every possible variation"). The gun model
/// carries every attachment's geometry and shows the fitted ones (the client's PeacekeeperParts); the item's own model,
/// mod_peacekeeper_&lt;Attachment&gt;, is what shows loose and in the inventory. Each is cloned from the vanilla mod named
/// in CloneFrom for its category's behaviour (a suppressor silences, a tactical device has modes), then its stats set.
/// </summary>
internal record PartDef(string Suffix, string Attachment, string Slot, string CloneFrom, string Parent, string Handbook, int Price,
    string Name, string ShortName, string Description, int Width, int Height, Action<TemplateItemProperties> Tune)
{
    public MongoId Id => new(PeacekeeperIds.Prefix + Suffix);
    public string Bundle => $"mod_peacekeeper_{Attachment}.bundle";
}

internal static class PeacekeeperPartIds
{
    // Vanilla parents and handbook folders
    private const string Barrel = "555ef6e44bdc2de9068b457e", Silencer = "550aa4cd4bdc2dd8348b456c", Handguard = "55818a104bdc2db9688b4569",
        TacticalCombo = "55818b164bdc2ddc698b456c", Foregrip = "55818af64bdc2d5b648b4570", Stock = "55818a594bdc2db9688b456a",
        PistolGrip = "55818a684bdc2ddd698b456d", Receiver = "55818a304bdc2db5418b457d", Charge = "55818a6f4bdc2db9688b456b";
    private const string HbBarrels = "5b5f75c686f774094242f19f", HbSuppressors = "5b5f731a86f774093e6cb4f9", HbHandguards = "5b5f75e486f77447ec5d7712",
        HbTactical = "5b5f737886f774093e6cb4fb", HbForegrips = "5b5f71de86f774093f2ecf13", HbStocks = "5b5f757486f774093e6cb507",
        HbPistolGrips = "5b5f761f86f774094242f1a1", HbReceivers = "5b5f764186f77447ec5d7714", HbCharging = "5b5f751486f77447ec5d770c";

    /// <summary>Magazine sizes: plain, and Pack-a-Punched in a zombies match (the template holds the larger; the client trims).</summary>
    public const int ExtendedShots = 48, UpgradedExtendedShots = 96;

    public static readonly PartDef[] Parts =
    [
        new("03", "barrel", "mod_barrel", "5d440b9fa4b93601354d480c", Barrel, HbBarrels, 18_000,
            "Peacekeeper MK2 long barrel", "PK LB", "A longer barrel for the Peacekeeper MK2, with a heavy muzzle brake. Faster rounds and a steadier aim, at some cost in handling.",
            3, 1, p => { p.Ergonomics = -5; p.Recoil = -4; p.Velocity = 4; p.ExtraSizeLeft = 1; }),
        new("04", "silencer", "mod_muzzle", "55d614004bdc2d86028b4568", Silencer, HbSuppressors, 28_000,
            "Peacekeeper MK2 Dampensator suppressor", "Dampens.", "The Dampensator high-pressure gas suppression system for the Peacekeeper MK2. Clamps over the muzzle of either barrel.",
            2, 1, p => { p.Ergonomics = -6; p.Recoil = -8; p.ExtraSizeLeft = 1; }),
        new("05", "handguard", "mod_handguard", "5c9a25172e2216000f20314e", Handguard, HbHandguards, 14_000,
            "Peacekeeper MK2 Hellstorm handguard", "Hellstorm", "A faceted steel handguard for the Peacekeeper MK2. It covers the upper receiver, ejection port included.",
            2, 1, p => { p.Ergonomics = 6; p.Recoil = -2; }),
        new("06", "dbal", "mod_tactical", "5d2369418abbc306c62e0c80", TacticalCombo, HbTactical, 12_000,
            "Peacekeeper MK2 laser module", "PK laser", "A laser module that hangs off the Peacekeeper MK2's handguard, its pressure switch wired round to the grip.",
            1, 1, p => { p.Ergonomics = -1; }),
        new("07", "foregrip", "mod_foregrip", "5c87ca002e221600114cb150", Foregrip, HbForegrips, 6_000,
            "Peacekeeper MK2 vertical foregrip", "PK VFG", "A wrapped vertical foregrip for the Peacekeeper MK2, in place of its angled handstop.",
            1, 1, p => { p.Ergonomics = 4; p.Recoil = -4; }),
        new("08", "stock", "mod_stock", "5a9eb32da2750c00171b3f9c", Stock, HbStocks, 12_000,
            "Peacekeeper MK2 skeleton stock", "PK stock", "A skeletonised stock with a cheek rest for the Peacekeeper MK2.",
            2, 1, p => { p.Ergonomics = 4; p.Recoil = -12; }),
        new("09", "grip", "mod_pistol_grip", "55802f5d4bdc2dac148b458f", PistolGrip, HbPistolGrips, 5_000,
            "Peacekeeper MK2 faceted pistol grip", "PK PG", "A faceted steel pistol grip for the Peacekeeper MK2.",
            1, 1, p => { p.Ergonomics = 6; }),
        new("0a", "upper", "mod_reciever", "5d2c770c48f0354b4a07c100", Receiver, HbReceivers, 15_000,
            "Peacekeeper MK2 upper cover", "PK cover", "A reinforced cover for the Peacekeeper MK2's upper receiver, behind the rear sight.",
            1, 1, p => { p.Ergonomics = 0; p.Recoil = -3; }),
        new("0b", "bolt", "mod_charge", "55d44fd14bdc2d962f8b456e", Charge, HbCharging, 8_000,
            "Peacekeeper MK2 charging handle", "PK CH", "An extended charging handle and guide rails for the Peacekeeper MK2.",
            1, 1, p => { p.Ergonomics = 3; }),
        new("0c", "ext_mag", "mod_magazine", PeacekeeperIds.StanagMagazine.ToString(), PeacekeeperIds.MagazineParent, PeacekeeperIds.HandbookMagazines, 9_000,
            "Peacekeeper MK2 48-round 5.56x45 extended magazine", "PK 48", "An extended 48-round magazine for the Peacekeeper MK2. Holds 96 in a Pack-a-Punched gun.",
            1, 2, p => { p.Ergonomics = -3; p.Weight = 0.38; }),
    ];

    public static IEnumerable<PartDef> Magazines => Parts.Where(p => p.Slot == "mod_magazine");
}

/// <summary>
/// Adds the attachments, after the gun (PeacekeeperItemLoader): the items, the gun's slots for them, and the Peacekeeper
/// trader's stock (roubles, loyalty level 1, unlimited). Bundles missing: the clones keep their vanilla models.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 2)]
public class PeacekeeperPartLoader(
    ISptLogger<PeacekeeperPartLoader> logger,
    CustomItemService customItemService,
    TemplateTable templateTable,
    TradersTable tradersTable,
    ItemConfig itemConfig,
    ItemFilterService itemFilterService) : IOnLoad
{
    private const string Roubles = "5449016a4bdc2d6f028b456f";
    private static readonly MongoId PeacekeeperTrader = new("5935c25fb3acc3127c3d8cd9");

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var items = templateTable.Items;
        if (!items.TryGetValue(PeacekeeperIds.Weapon, out TemplateItem? weapon) || weapon.Properties == null
            || !items.TryGetValue(PeacekeeperIds.Clip, out TemplateItem? clip) || clip.Properties == null)
        {
            logger.Warning("[Peacekeeper] No Peacekeeper MK2 to fit attachments to");
            return Task.CompletedTask;
        }
        string bundles = Path.Combine(Path.GetDirectoryName(typeof(PeacekeeperPartLoader).Assembly.Location)!, "bundles", PeacekeeperIds.BundleFolder);
        var added = new List<PartDef>();
        foreach (PartDef part in PeacekeeperPartIds.Parts)
        {
            TemplateItem? item = Clone(part);
            if (item?.Properties == null)
                continue;
            TemplateItemProperties p = item.Properties;
            p.Width = part.Width;
            p.Height = part.Height;
            p.ExtraSizeLeft = 0;
            p.ExtraSizeRight = 0;
            p.ExtraSizeUp = 0;
            p.ExtraSizeDown = 0;
            p.ExtraSizeForceAdd = false;
            // Nothing hangs off a part: every slot is the gun's own
            p.Slots = [];
            p.ConflictingItems = [];
            p.CanSellOnRagfair = true;
            if (part.Slot == "mod_magazine")
            {
                // The magazines share the plain clip's cartridge filter; room for the Pack-a-Punched count
                bool extended = part.Attachment.StartsWith("ext");
                p.Cartridges = clip.Properties.Cartridges?.Select(c => c with
                {
                    MaxCount = extended ? PeacekeeperPartIds.UpgradedExtendedShots : PeacekeeperIds.UpgradedClipShots,
                    Properties = new SlotProperties { Filters = [new SlotFilter { Filter = [.. c.Properties?.Filters?.FirstOrDefault()?.Filter ?? []], Shift = 0 }] },
                }).ToList();
            }
            part.Tune(p);
            if (File.Exists(Path.Combine(bundles, part.Bundle)))
                p.Prefab = new Prefab { Path = $"{PeacekeeperIds.BundleFolder}/{part.Bundle}", Rcid = "" };
            else
                logger.Warning($"[Peacekeeper] No {part.Bundle}: the {part.Name} keeps the vanilla model");
            added.Add(part);
        }

        // Every magazine the M4A1 takes fits too, at its own size (PaP tops it up to that)
        List<MongoId> m4Magazines = items.TryGetValue(PeacekeeperIds.M4A1, out TemplateItem? m4)
            ? [.. m4.Properties?.Slots?.FirstOrDefault(s => s.Name == "mod_magazine")?.Properties?.Filters?.FirstOrDefault()?.Filter ?? []]
            : [];
        PeacekeeperIds.Shots[PeacekeeperIds.Clip] = PeacekeeperIds.ClipShots;
        foreach (PartDef mag in added.Where(p => p.Slot == "mod_magazine"))
            PeacekeeperIds.Shots[mag.Id] = mag.Attachment.StartsWith("ext") ? PeacekeeperPartIds.ExtendedShots : PeacekeeperIds.ClipShots;
        foreach (MongoId id in m4Magazines)
            if (items.TryGetValue(id, out TemplateItem? mag) && mag.Properties?.Cartridges?.FirstOrDefault()?.MaxCount is double max)
                PeacekeeperIds.Shots.TryAdd(id, (int)max);
        // The top rail takes what the M4A1's upper receiver's rail takes (user, 2026-12-14: "i dont see any sight
        // attachment options for the gun"): the original's iron sights fold down under any of them (client PeacekeeperParts)
        List<MongoId> railSights = items.TryGetValue(PeacekeeperIds.M4A1Upper, out TemplateItem? upper)
            ? [.. upper.Properties?.Slots?.FirstOrDefault(s => s.Name == "mod_scope")?.Properties?.Filters?.FirstOrDefault()?.Filter ?? []]
            : [];
        if (railSights.Count == 0)
            logger.Warning("[Peacekeeper] The M4A1 upper receiver's rail list wasn't found: no sights on the Peacekeeper");
        FitSlots(weapon.Properties, added, m4Magazines, railSights);
        int offers = Stock(added);
        PeacekeeperItemLoader.KeepOutOfLoot(itemConfig, itemFilterService, added.Select(a => a.Id));
        logger.Success($"[Peacekeeper] Attachments added: {added.Count}; Peacekeeper sells {offers} offer(s) (the gun, its magazine and the attachments); the magazine slot also takes the M4A1's {m4Magazines.Count} magazines, the rail its {railSights.Count} sights and mounts");
        return Task.CompletedTask;
    }

    private TemplateItem? Clone(PartDef part)
    {
        CreateItemResult result = customItemService.CreateItemFromClone(new NewItemFromCloneDetails
        {
            ItemTplToClone = new MongoId(part.CloneFrom),
            ParentId = part.Parent,
            NewId = part.Id,
            NewItemName = $"peacekeeper_{part.Attachment}",
            AddToHandbook = true,
            HandbookParentId = part.Handbook,
            HandbookPriceRoubles = part.Price,
            AddToFleaPriceDb = true,
            FleaPriceRoubles = part.Price,
            AddToWeaponShelf = false,
            Locales = new Dictionary<string, LocaleDetails>
            {
                ["en"] = new() { Name = part.Name, ShortName = part.ShortName, Description = part.Description },
            },
        });
        if (result.Success != true || !templateTable.Items.TryGetValue(part.Id, out TemplateItem? item))
        {
            logger.Error($"[Peacekeeper] Could not add {part.Name}: {string.Join("; ", result.Errors ?? [])}");
            return null;
        }
        return item;
    }

    /// <summary>
    /// The gun's slots: one per attachment slot, none required (the bare gun is whole), and the magazine slot takes the
    /// Peacekeeper's own magazines and every magazine the M4A1 takes (user, 2026-12-13: "allow any 5.56 mag the same as
    /// the m4a1 does"). New slot ids follow the item ids (prefix + 2x).
    /// </summary>
    private static void FitSlots(TemplateItemProperties gun, List<PartDef> parts, IEnumerable<MongoId> m4Magazines, List<MongoId> railSights)
    {
        Slot? magazine = gun.Slots?.FirstOrDefault(s => s.Name == "mod_magazine");
        if (magazine == null)
            return;
        var slots = new List<Slot>
        {
            magazine with
            {
                Properties = new SlotProperties
                {
                    Filters = [new SlotFilter { Filter = [.. new[] { PeacekeeperIds.Clip }.Concat(parts.Where(p => p.Slot == "mod_magazine").Select(p => p.Id)).Concat(m4Magazines).Distinct()], Shift = 0 }],
                },
            },
        };
        int n = 0;
        foreach (IGrouping<string, PartDef> group in parts.Where(p => p.Slot != "mod_magazine").GroupBy(p => p.Slot))
        {
            slots.Add(magazine with
            {
                Name = group.Key,
                Id = new MongoId(PeacekeeperIds.Prefix + (0x20 + n++).ToString("x2")),
                Required = false,
                Properties = new SlotProperties { Filters = [new SlotFilter { Filter = [.. group.Select(p => p.Id)], Shift = 0 }] },
            });
        }
        if (railSights.Count > 0)
            slots.Add(magazine with
            {
                Name = "mod_scope",
                Id = new MongoId(PeacekeeperIds.Prefix + (0x20 + n++).ToString("x2")),
                Required = false,
                Properties = new SlotProperties { Filters = [new SlotFilter { Filter = [.. railSights], Shift = 0 }] },
            });
        gun.Slots = slots;
    }

    /// <summary>
    /// Peacekeeper (the trader) sells the gun (with its magazine in it), the magazine and every attachment from loyalty
    /// level 1, in roubles at their handbook prices, without limit (user, 2026-12-13: "the gun isnt there"). There is no
    /// hideout wall buy any more (user, 2026-12-14). Trader offers also show on the flea market.
    /// </summary>
    private int Stock(List<PartDef> parts)
    {
        if (!tradersTable.TryGetValue(PeacekeeperTrader, out Trader? trader) || trader.Assort == null)
        {
            logger.Warning("[Peacekeeper] The Peacekeeper trader wasn't found: the gun and its attachments aren't sold there");
            return 0;
        }
        TraderAssort assort = trader.Assort;
        assort.Items ??= [];
        assort.BarterScheme ??= new();
        assort.LoyalLevelItems ??= new();
        int added = 0;
        // The offer's id: the item id with its first hex digit turned, so it never equals an item template id
        MongoId OfferId(MongoId template) => new("7" + template.ToString().Substring(1));
        void Offer(MongoId template, int price, List<Item>? inside = null)
        {
            MongoId offer = OfferId(template);
            if (assort.Items.Any(i => i.Id == offer))
                return;
            assort.Items.Add(new Item
            {
                Id = offer,
                Template = template,
                ParentId = "hideout",
                SlotId = "hideout",
                Upd = new Upd { UnlimitedCount = true, StackObjectsCount = 999999, BuyRestrictionMax = null },
            });
            if (inside != null)
                assort.Items.AddRange(inside);
            assort.BarterScheme[offer] = [[new BarterScheme { Template = new MongoId(Roubles), Count = price }]];
            assort.LoyalLevelItems[offer] = 1;
            added++;
        }
        // The gun comes with an (empty) magazine in it, as a gun bought from a trader does
        MongoId gunOffer = OfferId(PeacekeeperIds.Weapon);
        Offer(PeacekeeperIds.Weapon, PeacekeeperIds.WeaponPrice,
            [new Item { Id = new MongoId("8" + PeacekeeperIds.Weapon.ToString().Substring(1)), Template = PeacekeeperIds.Clip, ParentId = gunOffer.ToString(), SlotId = "mod_magazine" }]);
        Offer(PeacekeeperIds.Clip, PeacekeeperIds.ClipPrice);
        foreach (PartDef part in parts)
            Offer(part.Id, part.Price);
        return added;
    }
}
