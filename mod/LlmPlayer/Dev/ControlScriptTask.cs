using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Control;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Tasks;
using Terraria;

namespace LlmPlayer.Dev;

/// <summary>
/// TEST instances only (<c>dev_controls</c>): plays a fixed script of control segments (held keys for N ticks) and
/// records the player's movement every tick, to measure vanilla movement (wings, rocket boots, run boots) exactly as
/// the engine does it. The result: the movement stats at the start and one row per tick
/// <c>[t, x, y, vx, vy, wingTime, rocketTime, jump, grounded, hook, hookX, hookY, fallStart]</c> (x, y = hitbox top-left in
/// px; velocities px/tick; hook = the player's grappling hook projectile: -1 none, 0 flying, 1 retracting, 2 latched,
/// with its centre in px; fallStart = the tile row vanilla measures fall damage from). A segment may press the grapple
/// key (<c>hook</c>) aimed at a tile (<c>aim_x</c>, <c>aim_y</c>): how the hook's reach, speeds and latch rules were
/// measured (docs/hook.md).
/// </summary>
public sealed class ControlScriptTask : IGameTask<GameCtx>
{
    public readonly record struct Segment(int Ticks, bool Left, bool Right, bool Jump, bool Down, bool Up, bool Use,
        bool Hook = false, TilePoint? Aim = null);

    private readonly List<Segment> _segs;
    private readonly List<float[]> _rows = new();
    private int _seg, _segT, _t;
    private object? _stats;

    public ControlScriptTask(List<Segment> segs) => _segs = segs;

    public string Name => "dev_controls";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    public static List<Segment> Parse(JsonElement p)
    {
        if (!p.TryGetProperty("segments", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new CommandError(ErrorCodes.BadParams, "segments must be an array of {ticks, left, right, jump, down, up, use}");
        var list = new List<Segment>();
        foreach (var e in arr.EnumerateArray())
        {
            int ticks = Params.Int(e, "ticks");
            if (ticks <= 0 || ticks > 1200) throw new CommandError(ErrorCodes.BadParams, "ticks must be 1..1200");
            list.Add(new Segment(ticks, Params.Bool(e, "left", false), Params.Bool(e, "right", false),
                Params.Bool(e, "jump", false), Params.Bool(e, "down", false), Params.Bool(e, "up", false), Params.Bool(e, "use", false),
                Params.Bool(e, "hook", false),
                e.TryGetProperty("aim_x", out _) ? new TilePoint(Params.Int(e, "aim_x"), Params.Int(e, "aim_y")) : null));
        }
        if (list.Sum(s => s.Ticks) > 3600) throw new CommandError(ErrorCodes.BadParams, "at most 3600 ticks in all");
        return list;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        _stats ??= new
        {
            p.wingTimeMax, p.rocketTimeMax, p.rocketBoots, p.wingsLogic, p.accRunSpeed, p.maxRunSpeed, p.runAcceleration,
            p.runSlowdown, p.gravity, p.maxFallSpeed, JumpSpeed = Player.jumpSpeed, JumpHeight = Player.jumpHeight,
            Wings = p.equippedWings?.Name,
            Hook = p.miscEquips[4] is { IsAir: false } h ? new { h.Name, h.type, h.shoot, h.shootSpeed } : null,
        };
        float hook = -1f, hookX = 0f, hookY = 0f;
        for (int i = 0; i < Main.maxProjectiles; i++)
        {
            var pr = Main.projectile[i];
            if (!pr.active || pr.owner != p.whoAmI || pr.aiStyle != 7) continue;
            (hook, hookX, hookY) = (pr.ai[0], pr.Center.X, pr.Center.Y);
            break;
        }
        _rows.Add(new[] { _t, p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.wingTime, p.rocketTime, p.jump,
            p.velocity.Y == 0f ? 1f : 0f, hook, hookX, hookY, p.fallStart });
        if (_seg >= _segs.Count)
        {
            ControlState.Pending = default;
            Result = new { Stats = _stats, Rows = _rows };
            return GameTaskStatus.Succeeded;
        }
        var s = _segs[_seg];
        ControlState.Pending = new ControlIntent(s.Left, s.Right, s.Jump, s.Down, s.Use,
            s.Aim ?? (s.Use ? new TilePoint((int)(p.Center.X / 16f) + p.direction * 8, (int)(p.Center.Y / 16f)) : null), s.Up,
            Hook: s.Hook);
        _t++;
        if (++_segT >= s.Ticks)
        {
            _seg++;
            _segT = 0;
        }
        Progress = $"segment {_seg + 1}/{_segs.Count}";
        Result = new { Stats = _stats, Rows = _rows.Count };
        return GameTaskStatus.Running;
    }

    public void OnCancel(GameCtx ctx)
    {
        ControlState.Pending = default;
        Result = new { Stats = _stats, Rows = _rows };
    }
}
