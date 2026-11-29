using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Nav;

/// <summary>
/// The player's equipped grappling hook as data for hook moves (<see cref="HookStats"/>, <see cref="HookSim"/>), and the
/// hook's state each tick (<see cref="HookState"/>). Reach and pull speed per hook are vanilla's (wiki "Hooks": reach in
/// tiles, pull speed 56 mph = 11 px/tick; the Grappling Hook's flight, pull and latch rules were measured in the engine,
/// docs/hook.md); the flight speed is the item's own shootSpeed. Hook moves are planned only for hooks that hold one
/// latch at a time ("Single": a new throw lets go of the old hook); with any other hook the stats come back with
/// <see cref="HookStats.Single"/> false (the grapple rescue reflex still uses it). A hook this table doesn't know gets
/// the Grappling Hook's numbers (the shortest reach of all) and counts as a multi-hook.
/// </summary>
public static class HookGear
{
    private const float MphPerPx = 56f / 11f;

    /// <summary>Item id → (reach in tiles, pull speed in mph, single latch).</summary>
    private static readonly Dictionary<int, (float Reach, float PullMph, bool Single)> Table = new()
    {
        [ItemID.GrapplingHook] = (18.75f, 56f, true),
        [ItemID.SquirrelHook] = (18.75f, 56f, true),
        [ItemID.AmethystHook] = (18.75f, 56f, true),
        [ItemID.TopazHook] = (20.625f, 56f, true),
        [ItemID.SapphireHook] = (22.5f, 56f, true),
        [ItemID.EmeraldHook] = (24.375f, 56f, true),
        [ItemID.RubyHook] = (26.25f, 56f, true),
        [ItemID.AmberHook] = (26.25f, 56f, true),
        [ItemID.DiamondHook] = (28.125f, 56f, true),
        [ItemID.BatHook] = (31.25f, 72f, true),
        [ItemID.CandyCaneHook] = (25f, 56f, true),
        [ItemID.WebSlinger] = (23.4375f, 56f, false),
        [ItemID.SkeletronHand] = (26.5625f, 56f, false),
        [ItemID.SlimeHook] = (18.75f, 56f, false),
        [ItemID.FishHook] = (25f, 56f, false),
        [ItemID.IvyWhip] = (25f, 56f, false),
        [ItemID.DualHook] = (27.5f, 64f, false),
        [ItemID.IlluminantHook] = (30f, 56f, false),
        [ItemID.WormHook] = (30f, 56f, false),
        [ItemID.TendonHook] = (30f, 56f, false),
        [ItemID.ThornHook] = (30f, 61f, false),
        [ItemID.SpookyHook] = (34.375f, 56f, false),
        [ItemID.ChristmasHook] = (34.375f, 56f, false),
        [ItemID.AntiGravityHook] = (31.25f, 56f, false),
        [ItemID.LunarHook] = (34.375f, 82f, false),
        [ItemID.StaticHook] = (37.5f, 31f, false),
    };

    /// <summary>The hook in the equipment's hook slot (vanilla's grapple key throws that one), null when there is none
    /// or the player rides a mount (throwing a hook dismounts).</summary>
    public static HookStats? Equipped(Player p)
    {
        if (p.mount.Active) return null;
        if (p.miscEquips[4] is not { IsAir: false } h || h.shoot <= 0 || h.shoot >= Main.projHook.Length || !Main.projHook[h.shoot]) return null;
        var (reach, pull, single) = Table.TryGetValue(h.type, out var row) ? row : (18.75f, 56f, false);
        float speed = h.shootSpeed > 1f ? h.shootSpeed : 11.5f;
        return new HookStats(reach * 16f, speed, pull / MphPerPx, single, h.Name);
    }

    /// <summary>The player's hook right now: latched to a tile (vanilla grappling[0]), or in the air on its way out.</summary>
    public static HookState State(Player p)
    {
        if (p.grapCount > 0 && p.grappling[0] >= 0 && p.grappling[0] < Main.maxProjectiles)
        {
            var hook = Main.projectile[p.grappling[0]];
            if (hook.active && hook.ai[0] == 2f)
                return new HookState(false, new TilePoint((int)(hook.Center.X / 16f), (int)(hook.Center.Y / 16f)));
        }
        return new HookState(Flying(p), null);
    }

    /// <summary>A hook of the player's is flying out (not yet latched, not on its way back).</summary>
    public static bool Flying(Player p)
    {
        for (int i = 0; i < Main.maxProjectiles; i++)
        {
            var pr = Main.projectile[i];
            if (pr.active && pr.owner == p.whoAmI && pr.aiStyle == 7 && pr.ai[0] == 0f) return true;
        }
        return false;
    }
}
