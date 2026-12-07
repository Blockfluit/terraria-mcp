using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// fish: walk to a dry stand at the pool's edge (<see cref="MoveToTask"/>), hold the rod (<see cref="HeldItemLease"/>),
/// click toward the water to cast, watch the bobber and click again when it bites, repeat. Vanilla does the rest:
/// the bobber AI rolls the catch, the click reels it in (<c>Player.ItemCheck_CheckFishingBobbers</c>) and consumes bait.
/// <list type="bullet">
/// <item>Bite = what the player sees: vanilla bounces the bobber when a fish takes it (<c>ai[1] &lt; 0</c> with a
/// hooked catch in <c>localAI[1]</c>, counting back to 0 over ~0.5-2 s); a click in that window lands it.</item>
/// <item>A cast that doesn't land in water within <see cref="LandTicks"/> is reeled in and cast again; three in a row fail.</item>
/// <item>Stops on max catches / seconds, no bait left, no free main slot. Auto-defend may pause it (the bobber
/// vanishes when the weapon comes out); it then casts again.</item>
/// </list>
/// </summary>
public sealed class FishTask : IGameTask<GameCtx>
{
    public const int LandTicks = 150, CastTimeoutTicks = 60, ReturnTicks = 180, MaxMisses = 3;

    private enum Phase { Walk, Cast, Wait, Reel }

    private readonly Item _rod;
    private readonly TilePoint _aim;
    private readonly int _maxCatches;
    private readonly uint _end;
    private readonly int _baitAtStart, _poolTiles, _power;
    private readonly HeldItemLease _lease = new();
    private MoveToTask? _move;
    private Phase _phase = Phase.Walk;
    private int _ticks, _misses, _casts, _bites, _escaped, _hooked;
    private bool _pressedLast;
    private readonly Dictionary<string, int> _catches = new();

    public string Name => "fish";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result => new
    {
        Catches = _catches.Select(kv => new { Name = kv.Key, Count = kv.Value }).ToList(), Total = _catches.Values.Sum(), Casts = _casts, Bites = _bites, Escaped = _escaped,
        BaitUsed = _baitAtStart - BaitCount(Main.LocalPlayer), BaitLeft = BaitCount(Main.LocalPlayer),
        FishingPower = _power, PoolTiles = _poolTiles,
    };

    public FishTask(Player p, Item rod, TilePoint stand, TilePoint aim, int poolTiles, int maxCatches, float maxSeconds)
    {
        _rod = rod;
        _aim = aim;
        _poolTiles = poolTiles;
        _maxCatches = maxCatches;
        _end = Main.GameUpdateCount + (uint)(maxSeconds * 60);
        _baitAtStart = BaitCount(p);
        _power = p.GetFishingConditions().FinalFishingLevel; // rod + bait + buffs, as their tooltips add up
        _move = new MoveToTask(stand, allowDig: false, tolerance: 0, name: Name);
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_move != null)
        {
            var st = _move.Tick(ctx);
            if (st == GameTaskStatus.Running) { Progress = "walking to the water: " + _move.Progress; return st; }
            string? why = _move.Reason;
            _move = null;
            if (st != GameTaskStatus.Succeeded) return Done(st, "couldn't reach the fishing stand: " + why);
            _phase = Phase.Cast;
        }
        var bobber = Bobber(p);
        _ticks++;
        bool press = false;
        switch (_phase)
        {
            case Phase.Cast:
                if (bobber != null) { press = Click(); _phase = Phase.Reel; break; } // a leftover bobber: reel it in first
                if (_landed >= _maxCatches) return Done(GameTaskStatus.Succeeded, $"caught {_maxCatches}");
                if (Main.GameUpdateCount >= _end) return Done(GameTaskStatus.Succeeded, "time is up");
                if (BaitCount(p) == 0) return Done(Total > 0 ? GameTaskStatus.Succeeded : GameTaskStatus.Failed, "out of bait");
                if (!FreeSlot(p)) return Done(Total > 0 ? GameTaskStatus.Succeeded : GameTaskStatus.Failed, FullReason(p));
                if (!_lease.HoldItem(p, _rod)) { Progress = "taking out the rod"; _ticks = 0; break; }
                if (p.itemAnimation > 0 || p.itemTime > 0) break;
                if (_ticks > CastTimeoutTicks) return Done(GameTaskStatus.Failed, "the game didn't cast the rod");
                press = Click();
                Progress = $"casting ({Total} caught)";
                if (press) { _casts++; _phase = Phase.Wait; _ticks = 0; }
                break;
            case Phase.Wait:
                if (bobber == null)
                {
                    if (_ticks < CastTimeoutTicks) break; // the cast's projectile spawns with the swing
                    _phase = Phase.Cast; _ticks = 0; break; // gone (rod put away for a fight): cast again
                }
                if (bobber.ai[0] != 0) { _phase = Phase.Reel; _ticks = 0; break; }
                bool inWater = bobber.wet && !bobber.lavaWet && !bobber.honeyWet;
                if (!inWater && _ticks > LandTicks)
                {
                    if (++_misses >= MaxMisses) return Done(GameTaskStatus.Failed, $"the bobber didn't land in the water {MaxMisses} times (aim {_aim})");
                    press = Click(); _phase = Phase.Reel; _ticks = 0; break;
                }
                if (inWater) _misses = 0;
                if (Main.GameUpdateCount >= _end && bobber.ai[1] >= 0) { press = Click(); _phase = Phase.Reel; _ticks = 0; break; }
                if (bobber.ai[1] < 0 && bobber.localAI[1] != 0)
                {
                    press = Click();
                    if (press) { _bites++; _hooked = (int)bobber.localAI[1]; _phase = Phase.Reel; _ticks = 0; }
                    break;
                }
                Progress = $"waiting for a bite {_ticks / 60} s ({Total} caught, {_casts} casts)";
                break;
            case Phase.Reel:
                if (_hooked != 0 && bobber != null && bobber.ai[0] != 0)
                {
                    // ItemCheck has handled the click: ai[1] = the item now on the line, else it got away / an enemy came up.
                    if (bobber.ai[1] > 0)
                    {
                        Add(Lang.GetItemNameValue((int)bobber.ai[1]));
                        _landed++; // max_catches counts catches, not the items of a stack
                        _pendType = (int)bobber.ai[1];
                        _pendBefore = CountOf(p, _pendType);
                    }
                    else if (_hooked < 0) Add("enemy: " + Lang.GetNPCNameValue(-_hooked));
                    else _escaped++;
                    _hooked = 0;
                }
                if (bobber == null || _ticks > ReturnTicks)
                {
                    // Bomb Fish / Frost Daggerfish come in stacks (vanilla scales them with fishing power): count what
                    // arrived once the bobber is back (seen in play: "1 Bomb Fish" for 7 in the pack).
                    if (_pendBefore >= 0 && CountOf(p, _pendType) - _pendBefore is int got and > 1)
                        Add(Lang.GetItemNameValue(_pendType), got - 1);
                    _pendBefore = -1;
                    if (_hooked != 0) { _escaped++; _hooked = 0; }
                    _phase = Phase.Cast; _ticks = 0;
                }
                else if (bobber.ai[0] == 0) press = Click(); // our click didn't register yet
                Progress = $"reeling in ({Total} caught)";
                break;
        }
        _pressedLast = press;
        ControlState.Pending = default(ControlIntent) with { UseItem = press, CursorTile = _aim };
        return GameTaskStatus.Running;
    }

    private int Total => _catches.Values.Sum();

    private void Add(string name, int n = 1) => _catches[name] = _catches.GetValueOrDefault(name) + n;

    private int _pendType, _pendBefore = -1, _landed;

    private static int CountOf(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    /// <summary>A click is a press after a released tick (vanilla needs releaseUseItem for a new use).</summary>
    private bool Click() => !_pressedLast;

    private static Projectile? Bobber(Player p)
    {
        foreach (var pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.bobber) return pr;
        return null;
    }

    /// <summary>Bait vanilla can use: ammo slots 54-57 and main slots 0-49 (<c>ItemCheck_CheckFishingBobber_PickAndConsumeBait</c>).</summary>
    public static int BaitCount(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if ((i < 50 || i >= 54) && !p.inventory[i].IsAir && p.inventory[i].bait > 0) n += p.inventory[i].stack;
        return n;
    }

    /// <summary>The slot vanilla takes bait from: the first bait in the ammo slots, else in the main inventory; -1 if none.</summary>
    public static int NextBaitSlot(Player p)
    {
        for (int i = 54; i < 58; i++) if (!p.inventory[i].IsAir && p.inventory[i].bait > 0) return i;
        for (int i = 0; i < 50; i++) if (!p.inventory[i].IsAir && p.inventory[i].bait > 0) return i;
        return -1;
    }

    /// <summary>"inventory full (cheapest stacks: Bass 12 (…), …)": seen in play, the pack filled with junk fish and the
    /// bare "inventory full" left the LLM guessing what to free.</summary>
    private static string FullReason(Player p) =>
        $"inventory full (cheapest stacks: {string.Join(", ", Core.Inventory.FullInventory.Cheapest(LlmPlayer.Inventory.InventorySpace.SlotsOf(p)))}; "
        + "drop_item {item, trash: true} or sell them, or set_reflexes trash_when_full with the junk fish to keep 5 slots free while fishing)";

    private static bool FreeSlot(Player p)
    {
        for (int i = 0; i < 50; i++) if (p.inventory[i].IsAir) return true;
        return false;
    }

    private GameTaskStatus Done(GameTaskStatus st, string why)
    {
        Reason = $"{why}: {Total} caught in {_casts} casts" + (_catches.Count > 0 ? $" ({string.Join(", ", _catches.Select(kv => $"{kv.Value} {kv.Key}"))})" : "")
                 + $", {BaitCount(Main.LocalPlayer)} bait left";
        Cleanup(Main.LocalPlayer);
        return st;
    }

    private void Cleanup(Player p)
    {
        ControlState.Pending = default;
        _lease.Restore(p);
    }

    public void OnCancel(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        Cleanup(ctx.Player);
    }
}
