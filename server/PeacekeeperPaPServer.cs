using PaPHideoutServer;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace PeacekeeperServer;

/// <summary>
/// The Pack-a-Punched Peacekeeper (Writ of Shamash). Registered with PaP's server API (PaPServerApi), which runs it
/// inside PaP's own upgrade and strip and sends the changed gun back to the client: upgrading tops the loaded magazine
/// up to full, however many it had left; stripping trims it back to a plain gun's count. The doubled Peacekeeper
/// magazines (64, 96) are only in a Kennerz Zombies match, which the client handles. Without PaP installed none of this loads.
/// </summary>
internal static class PeacekeeperPaPServer
{
    private const string Chamber = "patron_in_weapon";
    private const string Cartridges = "cartridges";
    private const int MaxStack = 60; // every 5.56x45 round's own stack size

    internal static ISptLogger<PeacekeeperPaPHook>? Logger;

    public static PaPWeaponHandler Handler => new()
    {
        Name = "Peacekeeper",
        Upgraded = Recharge,
        Stripped = Trim,
    };

    /// <summary>
    /// Tops the loaded magazine up to full (32, 48 extended, or an M4A1 magazine's own size) where it sits (with the round type already in it): the chamber
    /// first, then the magazine's stacks. Writ of Shamash keeps a plain 32-round magazine in normal play (user,
    /// 2026-11-16: 64 only in a Kennerz Zombies match, which the client handles).
    /// </summary>
    private static void Recharge(PaPWeaponContext ctx)
    {
        Item? clip = ctx.InSlot("mod_magazine");
        if (clip == null)
            return;
        List<Item> stacks = Stacks(ctx, clip);
        Item? top = stacks.LastOrDefault();
        Item? inChamber = ctx.InSlot(Chamber);
        bool chambered = inChamber != null;
        MongoId round = top?.Template ?? inChamber?.Template ?? PeacekeeperIds.DefaultRound;
        int have = stacks.Sum(Count) + (chambered ? 1 : 0);
        int full = PeacekeeperIds.ShotsOf(clip.Template);
        int need = full - have;
        if (need <= 0)
            return;

        if (!chambered)
        {
            ctx.Attach(round, Chamber, upd: new Upd { StackObjectsCount = 1 });
            need--;
        }
        if (need > 0 && top != null && Count(top) < MaxStack)
        {
            int add = Math.Min(need, MaxStack - Count(top));
            ctx.SetStack(top, Count(top) + add);
            need -= add;
        }
        for (int at = stacks.Count; need > 0; at++)
        {
            // Not ctx.Attach: that replaces what's in the slot, and these go on top of the stacks already there
            int add = Math.Min(need, MaxStack);
            ctx.Items.Add(new Item
            {
                Id = new MongoId(), Template = round, ParentId = clip.Id.ToString(), SlotId = Cartridges, Location = at,
                Upd = new Upd { StackObjectsCount = add },
            });
            ctx.MarkChanged(clip);
            need -= add;
        }
        Logger?.Info($"[Peacekeeper] Writ of Shamash {ctx.Weapon.Id}: clip {clip.Id} topped up to {full} shots");
    }

    /// <summary>
    /// The magazine's stacks of rounds, bottom first. A big magazine (over 60) or a mixed load has several: counting only
    /// the first one put 139 rounds in a 100-round magazine, and the game then waited for ever on the machine's reply
    /// (user, 2026-12-14: "infinite loading for the pap machine").
    /// </summary>
    private static List<Item> Stacks(PaPWeaponContext ctx, Item clip)
    {
        string id = clip.Id.ToString();
        return ctx.Items.Where(i => i.ParentId == id && i.SlotId == Cartridges)
            .OrderBy(i => int.TryParse(i.Location?.ToString(), out int at) ? at : 0).ToList();
    }

    private static int Count(Item stack) => (int)(stack.Upd?.StackObjectsCount ?? 1);

    /// <summary>The loaded magazine keeps at most a plain gun's count for it (32, 48 extended; the chambered one counts first).</summary>
    private static void Trim(PaPWeaponContext ctx)
    {
        Item? clip = ctx.InSlot("mod_magazine");
        if (clip == null)
            return;
        List<Item> stacks = Stacks(ctx, clip);
        bool chambered = ctx.InSlot(Chamber) != null;
        int full = PeacekeeperIds.ShotsOf(clip.Template);
        int over = stacks.Sum(Count) - Math.Max(0, full - (chambered ? 1 : 0));
        if (over <= 0)
            return;
        // Off the top, so the stacks left keep their places
        for (int i = stacks.Count - 1; i >= 0 && over > 0; i--)
        {
            int count = Count(stacks[i]);
            if (count <= over)
                ctx.Remove(stacks[i]);
            else
                ctx.SetStack(stacks[i], count - over);
            over -= count;
        }
        Logger?.Info($"[Peacekeeper] Peacekeeper {ctx.Weapon.Id}: 115 powers stripped, clip back to {full} shots");
    }
}

/// <summary>Registers the Peacekeeper with PaP when the PaP Hideout Module's server mod is loaded.</summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public class PeacekeeperPaPHook(ISptLogger<PeacekeeperPaPHook> logger) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        // Our assembly references PaPHideoutServer, but only this class touches its types (at JIT time), so check first
        if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PaPHideoutServer"))
        {
            logger.Info("[Peacekeeper] PaP Hideout Module not installed; no Pack-a-Punched Peacekeeper");
            return Task.CompletedTask;
        }
        Enable(logger);
        return Task.CompletedTask;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Enable(ISptLogger<PeacekeeperPaPHook> logger)
    {
        PeacekeeperPaPServer.Logger = logger;
        try
        {
            PaPServerApi.Register(PeacekeeperIds.Weapon.ToString(), PeacekeeperPaPServer.Handler);
            logger.Info($"[Peacekeeper] Peacekeeper registered with Pack-a-Punch: upgrades top the loaded magazine up to full");
        }
        catch (Exception e)
        {
            // An older PaP without the server API
            logger.Error($"[Peacekeeper] Peacekeeper registration failed (PaP 1.1.0 or newer needed): {e.GetBaseException().Message}");
        }
    }
}
