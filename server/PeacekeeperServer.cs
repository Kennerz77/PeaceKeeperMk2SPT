using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Modding.Custom;
using Path = System.IO.Path;

namespace PeacekeeperServer;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.kennerz.peacekeeper"; // same GUID as the client plugin (Forge rule)
    public string Name { get; init; } = "Kenner-PeacekeeperMK2";
    public string Author { get; init; } = "Kenner";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.0.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.0");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}

/// <summary>Fixed template ids. They share a prefix so the profile store can spot them in any item list.</summary>
internal static class PeacekeeperIds
{
    public const string Prefix = "6a7f3c5e9a115500000000";

    public static readonly MongoId Weapon = new(Prefix + "01");
    public static readonly MongoId Clip = new(Prefix + "02"); // the 32-round magazine

    /// <summary>EFT's 5.56x45 M855 (the M4A1's own default round): what the debug give loads.</summary>
    public static readonly MongoId DefaultRound = new("54527a984bdc2d4e668b4567");

    // Vanilla templates the Peacekeeper items are cloned from, or borrow from
    public static readonly MongoId Saiga = new("576165642459773c7a400233");      // the rig and controller our model is built on
    public static readonly MongoId M4A1 = new("5447a9cd4bdc2dbd208b4567");       // 5.56x45 recoil and ammo lists
    /// <summary>The M4A1's standard upper receiver: its mod_scope filter (rail sights and mounts) is the Peacekeeper's rail's.</summary>
    public static readonly MongoId M4A1Upper = new("55d355e64bdc2d962f8b4569");
    public static readonly MongoId StanagMagazine = new("55d4887d4bdc2d962f8b4570"); // Colt AR-15 30-round

    public const string WeaponParent = "5447b5f14bdc2d61278b4567";   // Assault rifle: the primary slots take the class
    public const string MagazineParent = "5448bc234bdc2d3c308b4569"; // Magazine
    public const string HandbookRifles = "5b5f78fc86f77409407a7f90"; // Assault rifles
    public const string HandbookMagazines = "5b5f754a86f774094242f19b";

    // Bundle keys: paths under the mod's bundles folder (bundles.json), built by build_bundle.ps1
    public const string BundleFolder = "Peacekeeper";
    public const string WeaponBundle = "weapon_peacekeeper_container.bundle";
    public const string ClipBundle = "mag_peacekeeper_clip.bundle";

    /// <summary>The original's magazine: 32 rounds, 64 Pack-a-Punched.</summary>
    public const int ClipShots = 32;
    public const int UpgradedClipShots = 64;

    /// <summary>The original's fire rate: a shot every 0.092 s (its fire sound is cut to it).</summary>
    public const int FireRate = 652;

    /// <summary>A plain gun's rounds per magazine, by magazine template: the Peacekeeper's own and the M4A1's (filled by
    /// PeacekeeperPartLoader). An unknown one counts as the plain clip.</summary>
    public static readonly Dictionary<MongoId, int> Shots = new();

    /// <summary>Handbook and trader prices in roubles.</summary>
    public const int WeaponPrice = 65_000, ClipPrice = 6_000;

    public static int ShotsOf(MongoId template) => Shots.TryGetValue(template, out int shots) ? shots : ClipShots;

    public static bool IsOurs(string? templateId) => templateId != null && templateId.StartsWith(Prefix);
}

/// <summary>
/// Adds the Peacekeeper MK2 and its 32-round magazine, firing EFT's own 5.56x45 rounds. Items must exist before profiles load,
/// hence Preload. Until the Peacekeeper bundle exists the clones keep the vanilla Saiga-12K's model.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 1)]
public class PeacekeeperItemLoader(
    ISptLogger<PeacekeeperItemLoader> logger,
    CustomItemService customItemService,
    TemplateTable templateTable,
    ItemConfig itemConfig,
    ItemFilterService itemFilterService) : IOnLoad
{
    /// <summary>
    /// Out of random raid loot and daily rewards. Not off the flea market (user, 2026-12-13: the gun wasn't on the flea or
    /// at Peacekeeper): it's bought, sold and listed there like any gun.
    /// </summary>
    public static void KeepOutOfLoot(ItemConfig itemConfig, ItemFilterService itemFilterService, IEnumerable<MongoId> ids)
    {
        List<MongoId> all = ids.ToList();
        foreach (MongoId id in all)
        {
            itemConfig.LootableItemBlacklist.Add(id);
            itemConfig.RewardItemBlacklist.Add(id);
        }
        itemFilterService.AddItemToLootableBlacklistCache(all);
    }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var items = templateTable.Items;
        if (!items.TryGetValue(PeacekeeperIds.M4A1, out TemplateItem? m4) || m4.Properties == null)
        {
            logger.Error("[Peacekeeper] The M4A1 template (5.56x45 recoil and ammo) wasn't found; no Peacekeeper MK2");
            return Task.CompletedTask;
        }
        TemplateItemProperties rifle = m4.Properties;
        HashSet<MongoId> rounds = [.. rifle.Chambers?.FirstOrDefault()?.Properties?.Filters?.FirstOrDefault()?.Filter ?? []];

        TemplateItem? clip = Clone(PeacekeeperIds.StanagMagazine, PeacekeeperIds.MagazineParent, PeacekeeperIds.Clip, "mag_peacekeeper_32_556x45",
            PeacekeeperIds.HandbookMagazines, PeacekeeperIds.ClipPrice, "Peacekeeper MK2 32-round 5.56x45 magazine", "PK MK2",
            "A 32-round magazine for the Peacekeeper MK2. Holds 64 in a Pack-a-Punched gun.");
        TemplateItem? weapon = Clone(PeacekeeperIds.Saiga, PeacekeeperIds.WeaponParent, PeacekeeperIds.Weapon, "weapon_peacekeeper_556x45",
            PeacekeeperIds.HandbookRifles, PeacekeeperIds.WeaponPrice, "Peacekeeper MK2", "PK MK2",
            "A compact, fully automatic 5.56x45 assault rifle. Fast-firing, easy to control and quick to reload.");
        if (clip?.Properties == null || weapon?.Properties == null)
            return Task.CompletedTask;

        clip.Properties.Width = 1;
        clip.Properties.Height = 2;
        // Always a 4x2 gun, loaded or not (user, 2026-11-16): the magazine adds no cells under it
        clip.Properties.ExtraSizeLeft = 0;
        clip.Properties.ExtraSizeRight = 0;
        clip.Properties.ExtraSizeUp = 0;
        clip.Properties.ExtraSizeDown = 0;
        clip.Properties.ExtraSizeForceAdd = false;
        clip.Properties.Weight = 0.25;
        // Room for the Pack-a-Punched 64: a plain gun keeps to 32 (the client trims it, as it reloads)
        SetCartridges(clip.Properties, PeacekeeperIds.UpgradedClipShots, rounds);

        TemplateItemProperties gun = weapon.Properties;
        gun.WeapClass = rifle.WeapClass;
        gun.AmmoCaliber = rifle.AmmoCaliber;
        gun.Weight = 3.4;
        gun.Width = 5;
        gun.Height = 2;
        gun.Foldable = false;
        gun.Ergonomics = 50;
        // Only the magazine slot: the Saiga's required handguard and grip slots would leave the gun unusable bare
        Slot? magazineSlot = gun.Slots?.FirstOrDefault(s => s.Name == "mod_magazine");
        gun.Slots = magazineSlot == null ? [] : [WithFilter(magazineSlot, [PeacekeeperIds.Clip])];
        gun.Chambers = gun.Chambers?.Select(c => WithFilter(c, rounds)).ToList();
        gun.DefMagType = PeacekeeperIds.Clip;
        gun.DefAmmo = rifle.DefAmmo;
        // Single and full auto at the original's pace
        gun.WeapFireType = ["single", "fullauto"];
        gun.BFirerate = PeacekeeperIds.FireRate;
        gun.SingleFireRate = 600;
        // The M4A1's recoil, softened as the MP40's was (the original is an easy, low-recoil gun). Softened again
        // (user, 2026-12-14: "make the guns recoil a bit less crazy"; was 0.4, 0.45, 0.5)
        gun.RecoilForceUp = rifle.RecoilForceUp * 0.3;
        gun.RecoilForceBack = rifle.RecoilForceBack * 0.35;
        gun.RecoilCamera = rifle.RecoilCamera * 0.35;
        gun.RecoilAngle = rifle.RecoilAngle;
        gun.RecolDispersion = rifle.RecolDispersion;
        // The M4A1's accuracy, not the Saiga shotgun's wide spread it was cloned with
        gun.CenterOfImpact = rifle.CenterOfImpact;
        gun.ShotgunDispersion = 0;
        gun.CameraSnap = rifle.CameraSnap;
        // Its effective range and how far it's heard, not the Saiga's 70 m
        gun.BEffDist = rifle.BEffDist;
        gun.BHearDist = rifle.BHearDist;
        gun.RecoilCategoryMultiplierHandRotation = rifle.RecoilCategoryMultiplierHandRotation;
        gun.WeaponRecoilSettings = rifle.WeaponRecoilSettings;
        // Handled with the M4A1's animations (client, PeacekeeperM4): its bolt catch, and its balance points, as the gun
        // sits in the M4A1's hands
        gun.IsBoltCatch = rifle.IsBoltCatch;
        gun.RecoilCenter = rifle.RecoilCenter;
        gun.RotationCenter = rifle.RotationCenter;
        gun.RotationCenterNoStock = rifle.RotationCenterNoStock;
        // It jams, misfeeds and misfires as the M4A1 does, and heats as it does, not as the Saiga it's cloned from (user,
        // 2026-12-14: "add malfunctions please")
        gun.AllowJam = rifle.AllowJam;
        gun.AllowFeed = rifle.AllowFeed;
        gun.AllowMisfire = rifle.AllowMisfire;
        gun.AllowSlide = rifle.AllowSlide;
        gun.BaseMalfunctionChance = rifle.BaseMalfunctionChance;
        gun.AllowOverheat = rifle.AllowOverheat;
        gun.HeatFactorGun = rifle.HeatFactorGun;
        gun.HeatFactorByShot = rifle.HeatFactorByShot;
        gun.CoolFactorGun = rifle.CoolFactorGun;
        gun.CoolFactorGunMods = rifle.CoolFactorGunMods;

        foreach (TemplateItem item in new[] { clip, weapon })
        {
            item.Properties!.CanSellOnRagfair = true;
            items[item.Id] = item;
        }
        UseOwnModels(weapon.Properties, clip.Properties);
        KeepOutOfLoot(itemConfig, itemFilterService, [PeacekeeperIds.Weapon, PeacekeeperIds.Clip]);
        logger.Success($"[Peacekeeper] Items added: Peacekeeper MK2, magazine (5.56x45: {rounds.Count} rounds)");
        return Task.CompletedTask;
    }

    private TemplateItem? Clone(MongoId from, string parent, MongoId id, string name, string handbookParent, int price,
        string locName, string shortName, string description)
    {
        CreateItemResult result = customItemService.CreateItemFromClone(new NewItemFromCloneDetails
        {
            ItemTplToClone = from,
            ParentId = parent,
            NewId = id,
            NewItemName = name,
            AddToHandbook = true,
            HandbookParentId = handbookParent,
            HandbookPriceRoubles = price,
            AddToFleaPriceDb = true,
            FleaPriceRoubles = price,
            AddToWeaponShelf = false,
            Locales = new Dictionary<string, LocaleDetails>
            {
                ["en"] = new() { Name = locName, ShortName = shortName, Description = description },
            },
        });
        if (result.Success != true || !templateTable.Items.TryGetValue(id, out TemplateItem? item))
        {
            logger.Error($"[Peacekeeper] Could not add {name}: {string.Join("; ", result.Errors ?? [])}");
            return null;
        }
        return item;
    }

    /// <summary>
    /// Points the items at the Peacekeeper's own bundles (bundles/Peacekeeper/, served through bundles.json). Without them the
    /// clones keep the vanilla models, so the items still work while the bundles are being built.
    /// </summary>
    private void UseOwnModels(TemplateItemProperties gun, TemplateItemProperties clip)
    {
        string dir = Path.Combine(Path.GetDirectoryName(typeof(PeacekeeperItemLoader).Assembly.Location)!, "bundles", PeacekeeperIds.BundleFolder);
        bool Has(string bundle) => File.Exists(Path.Combine(dir, bundle));
        if (!Has(PeacekeeperIds.WeaponBundle) || !Has(PeacekeeperIds.ClipBundle))
        {
            logger.Warning($"[Peacekeeper] Bundles missing in {dir}; using the vanilla models");
            return;
        }
        gun.Prefab = new Prefab { Path = $"{PeacekeeperIds.BundleFolder}/{PeacekeeperIds.WeaponBundle}", Rcid = "" };
        clip.Prefab = new Prefab { Path = $"{PeacekeeperIds.BundleFolder}/{PeacekeeperIds.ClipBundle}", Rcid = "" };
    }

    /// <summary>The clone shares nothing with the vanilla magazine: a fresh cartridges slot of its own size.</summary>
    private static void SetCartridges(TemplateItemProperties props, int count, HashSet<MongoId> filter)
    {
        Slot? cartridges = props.Cartridges?.FirstOrDefault();
        if (cartridges == null)
            return;
        props.Cartridges = [WithFilter(cartridges, filter) with { MaxCount = count }];
    }

    // New records all the way down, so the vanilla template's filter lists are never touched
    private static Slot WithFilter(Slot slot, HashSet<MongoId> filter) => slot with
    {
        Properties = new SlotProperties { Filters = [new SlotFilter { Filter = [.. filter], Shift = 0 }] },
    };
}
