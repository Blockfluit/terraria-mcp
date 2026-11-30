using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Npc;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Interact;
using LlmPlayer.Observe;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>What use_bed reports in the task's <c>result</c>.</summary>
public sealed record BedResult(int SpawnX, int SpawnY, string Message);

/// <summary>What use_bed sleep: true reports: game seconds asleep, world time passed (in-game minutes), the clock
/// before and after, why it got up, life.</summary>
public sealed record SleepResult(double SleptSeconds, int WorldMinutes, string ClockStart, string ClockEnd, string WokeBecause,
    bool TargetReached, int Life, int LifeMax);

/// <summary>When to get up again: a cycle position (dawn, dusk, H:MM) and/or a number of game seconds asleep.
/// <paramref name="Next"/>: sleep to the next occurrence even when the target time just passed
/// (<see cref="SleepRules.JustPassedTicks"/>); without it such a call succeeds at once ("already past dawn").</summary>
public readonly record struct SleepSpec(int? TargetPos, string? TargetText, double? Seconds, bool Next = false);

/// <summary>
/// Walk within vanilla interaction reach of a bed and right-click it.
/// <list type="bullet">
/// <item>Default: the foot half, setting the spawn point (<see cref="BedAccess.SetSpawn"/>: vanilla CheckSpawn/ChangeSpawn,
/// valid housing required). Fails with vanilla's reason (obstructed, not valid housing …).</item>
/// <item>Sleep (<see cref="SleepSpec"/>): the head half, vanilla's <c>Player.sleeping.StartSleeping</c> (the game lays
/// the player in the bed; no housing needed). Vanilla then runs time 5x while every player sleeps, unless an
/// invasion / Blood Moon / eclipse / lunar event / Pumpkin or Frost Moon is on or a boss is alive
/// (<see cref="SleepRules.NoFastTime"/>: refused up front, and the player gets up when one starts). It stays asleep
/// with no keys pressed until the target clock time or the seconds are reached, then gets up
/// (<c>StopSleeping</c>). It also gets up when hit (vanilla wakes a hit player anyway), when a visible hostile comes
/// within <see cref="WakeTiles"/> tiles, or when something else woke it (a reflex pressing keys); those end the task as
/// failed with the reason, so the danger is noticed.</item>
/// </list>
/// Fails if the bed is gone or still out of reach after <see cref="MaxWalks"/> walks.
/// </summary>
public sealed class UseBedTask : IGameTask<GameCtx>
{
    public const int MaxWalks = 3, WakeTiles = 25;

    private readonly BedRef _bed;
    private readonly string _label;
    private readonly SleepSpec? _sleep;
    private MoveToTask? _move;
    private int _walks;

    // Sleep state.
    private bool _asleep;
    private uint _sleepStart;
    private int _startPos, _lastPos, _worldTicks, _targetTicks, _lastLife;

    public string Name => "use_bed";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    public UseBedTask(BedRef bed, SleepSpec? sleep = null)
    {
        _bed = bed;
        _sleep = sleep;
        _label = $"bed at ({bed.X},{bed.Y})";
    }

    public static int CyclePosNow() => SleepRules.CyclePos(Main.dayTime, Main.time);

    /// <summary>Why time can't pass faster asleep right now (vanilla's conditions), or null.</summary>
    public static string? NoFastTime()
    {
        string? boss = null;
        foreach (var n in Main.npc)
            if (n.active && EntityReader.IsBoss(n)) { boss = n.GivenOrTypeName; break; }
        return SleepRules.NoFastTime(new SleepRules.WorldState(
            boss != null, boss, Main.invasionType > 0 || DD2Event.Ongoing, Main.bloodMoon, Main.eclipse,
            NPC.LunarApocalypseIsUp, Main.pumpkinMoon || Main.snowMoon, Main.fastForwardTimeToDawn || Main.fastForwardTimeToDusk));
    }

    /// <summary>The nearest visible hostile within <see cref="WakeTiles"/> tiles, or null.</summary>
    public static string? HostileNear(Player p)
    {
        string? best = null;
        float bestD = WakeTiles * 16f;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || EntityReader.KindOf(n) != EntityKind.Hostile || (n.damage <= 0 && !EntityReader.IsBoss(n))) continue;
            if (!Visibility.IsEntityVisible(n)) continue;
            float d = (n.Center - p.Center).Length();
            if (d <= bestD) { bestD = d; best = $"{n.GivenOrTypeName} {d / 16f:0} tiles away"; }
        }
        return best;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_asleep) return Sleeping(ctx, p);
        if (BedAccess.Resolve(_bed.X, _bed.Y) is not { } now || now != _bed) return Finish(ctx, GameTaskStatus.Failed, $"the {_label} is gone");

        var click = _sleep != null ? BedAccess.HeadTile(p, _bed) : BedAccess.ClickTile(p, _bed);
        if (click is { } c)
        {
            StopMove(ctx);
            ControlState.Pending = default;
            if (_sleep is { } spec) return LieDown(ctx, p, c.X, c.Y, spec);
            var (ok, msg, sx, sy) = BedAccess.SetSpawn(p, c.X, c.Y);
            if (!ok) return Finish(ctx, GameTaskStatus.Failed, $"can't set spawn at the {_label}: {msg}");
            Result = new BedResult(sx, sy, msg);
            Reason = msg;
            Progress = "spawn set";
            return GameTaskStatus.Succeeded;
        }

        if (_move == null)
        {
            if (_walks >= MaxWalks) return Finish(ctx, GameTaskStatus.Failed, $"still out of reach of the {_label} after {_walks} walks");
            _walks++;
            _move = new MoveToTask(new TilePoint(_bed.X + 1, _bed.Y + 1), tolerance: 2, name: Name);
        }
        var s = _move.Tick(ctx);
        Progress = $"walking to the {_label}" + (_move.Progress is { } mp ? $": {mp}" : "");
        if (s == GameTaskStatus.Running) return GameTaskStatus.Running;
        var why = _move.Reason;
        _move = null;
        ControlState.Pending = default;
        if (s != GameTaskStatus.Succeeded) return Finish(ctx, GameTaskStatus.Failed, $"couldn't reach the {_label}: {why}");
        return GameTaskStatus.Running;
    }

    private GameTaskStatus LieDown(GameCtx ctx, Player p, int x, int y, SleepSpec spec)
    {
        if (NoFastTime() is { } no) return Finish(ctx, GameTaskStatus.Failed, $"sleeping wouldn't make time pass faster: {no}");
        if (HostileNear(p) is { } h) return Finish(ctx, GameTaskStatus.Failed, $"can't sleep with an enemy near: {h}");
        _startPos = _lastPos = CyclePosNow();
        _targetTicks = spec.TargetPos is { } t ? SleepRules.TicksToSleep(_startPos, t, spec.Next) : int.MaxValue;
        if (_targetTicks == 0)
        {
            // The target is now or passed a little ago (woken early, a plan retry after dawn): don't sleep a whole
            // cycle to the next one; next: true asks for that.
            int since = SleepRules.JustPassed(_startPos, spec.TargetPos!.Value) ?? 0;
            string clock = SleepRules.Clock(_startPos);
            string why = since == 0 ? $"it is already {spec.TargetText}" : $"already past {spec.TargetText} ({SleepRules.Span(since)} ago, it is {clock})";
            Result = new SleepResult(0, 0, clock, clock, why, true, p.statLife, p.statLifeMax2);
            Progress = why;
            return Finish(ctx, GameTaskStatus.Succeeded, $"{why}; no sleep needed (next: true sleeps to the next {spec.TargetText})");
        }
        if (p.sleeping.isSleeping) p.sleeping.StopSleeping(p);
        p.sleeping.StartSleeping(p, x, y);
        if (!p.sleeping.isSleeping) return Finish(ctx, GameTaskStatus.Failed, $"couldn't lie down in the {_label}");
        _asleep = true;
        _sleepStart = Main.GameUpdateCount;
        _lastLife = p.statLife;
        _worldTicks = 0;
        Progress = $"asleep at {SleepRules.Clock(_startPos)}";
        return GameTaskStatus.Running;
    }

    private GameTaskStatus Sleeping(GameCtx ctx, Player p)
    {
        ControlState.Pending = default;
        int pos = CyclePosNow();
        _worldTicks += SleepRules.Advanced(_lastPos, pos);
        _lastPos = pos;
        double slept = (Main.GameUpdateCount - _sleepStart) / 60.0;
        double maxS = Math.Min(_sleep?.Seconds ?? SleepRules.MaxSeconds, SleepRules.MaxSeconds);

        string? woke = null;
        bool ok = false;
        if (_worldTicks >= _targetTicks) { woke = $"it is {_sleep?.TargetText ?? "time"}"; ok = true; }
        else if (slept >= maxS)
        {
            ok = _sleep?.Seconds != null;
            woke = ok ? $"slept {maxS:0} s" : $"the {SleepRules.MaxSeconds} s limit of one use_bed call (call again to sleep on)";
        }
        else if (!p.sleeping.isSleeping) woke = "something woke you (a key was pressed, a reflex acted, or the bed changed)";
        else if (p.statLife < _lastLife) woke = $"you were hit ({_lastLife - p.statLife} damage)";
        else if (HostileNear(p) is { } h) woke = $"an enemy is near: {h}";
        else if (NoFastTime() is { } no) woke = $"time stopped passing fast: {no}";
        _lastLife = Math.Max(_lastLife, p.statLife);

        if (woke == null)
        {
            Progress = $"asleep, {SleepRules.Clock(pos)}" + (_targetTicks != int.MaxValue ? $" ({(_targetTicks - _worldTicks) / 3600.0:0.0} in-game hours to {_sleep?.TargetText})" : "");
            return GameTaskStatus.Running;
        }
        if (p.sleeping.isSleeping) p.sleeping.StopSleeping(p);
        _asleep = false;
        Result = new SleepResult(Math.Round(slept, 1), _worldTicks / 60, SleepRules.Clock(_startPos), SleepRules.Clock(pos), woke, ok,
            p.statLife, p.statLifeMax2);
        string summary = $"slept {slept:0.0} s, {SleepRules.Clock(_startPos)} -> {SleepRules.Clock(pos)}";
        return Finish(ctx, ok ? GameTaskStatus.Succeeded : GameTaskStatus.Failed, ok ? $"{summary}: {woke}" : $"woke up early ({summary}): {woke}");
    }

    public void OnCancel(GameCtx ctx)
    {
        StopMove(ctx);
        ControlState.Pending = default;
        if (_asleep && ctx.Player.sleeping.isSleeping) ctx.Player.sleeping.StopSleeping(ctx.Player);
        _asleep = false;
    }

    private void StopMove(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        OnCancel(ctx);
        return status;
    }
}
