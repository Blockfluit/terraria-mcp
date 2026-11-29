using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

public enum HookRideStatus { Riding, Done, Failed, Elsewhere }

/// <summary>
/// Follows one Hook / HookHang step (<see cref="Pathfinder"/>, <see cref="HookSim"/>): get set, throw the hook at the
/// step's tile, wait for it to latch, let the pull bring the body beside it, then stay hanging (HookHang) or jump off
/// onto the stand (Hook). Pure: the game glue presses the grapple key (vanilla QuickGrapple throws the equipped hook at
/// the cursor) and reports the hook's state.
/// <list type="number">
/// <item>Set: standing, centred and still at the step's source (the shot was planned from that stance); or hanging at
/// rest on the hook the plan hooks on from.</item>
/// <item>Throw: the grapple key for a tick, the cursor on the tile. A single hook lets go of the old latch at once, so
/// from a hang the body falls while the new hook flies (the planner counted that fall).</item>
/// <item>Latched on another tile than planned: Elsewhere (the walk plans on from where it hangs). Hanging somewhere
/// else than planned at the pull's end, or (checked with <see cref="HookSim"/> from exactly where the body hangs) a
/// throw or a jump off that wouldn't hold: Failed, still hanging (the move is remembered as failed and the walk plans
/// on from the hang). It never lets go by itself. Not latched after the hook came back: one more
/// throw, then Failed.</item>
/// <item>Off (Hook): once the body hangs exactly at rest, jump (lets go and jumps; with any speed left vanilla only
/// lets go), held until the feet are clear of the stand's floor
/// (<see cref="HookSim.HoldJump"/>), steered onto the stand; Done standing there, Elsewhere standing anywhere else.</item>
/// </list>
/// </summary>
public sealed class HookRide
{
    public const int SettleTicks = 90, MaxOffTicks = 120, MaxThrows = 2;
    private const float SetTolerance = 0.07f, StillSpeed = 0.02f, HangTolerance = 0.07f;

    private enum Phase { Set, Throw, Fly, Pull, Off }

    private readonly TilePoint _from, _latch, _pos;
    private TilePoint _aim;
    private readonly bool _toStand;
    private readonly float _brake;
    private readonly PlayerPhysics _phys;
    private readonly HookStats? _stats;
    private Phase _phase = Phase.Set;
    private int _ticks, _throws, _still;
    private bool _offHeld;

    public string? Failure { get; private set; }
    public int Throws => _throws;
    public string PhaseName => _phase switch
    {
        Phase.Set => "getting set for the hook",
        Phase.Throw or Phase.Fly => "hook thrown",
        Phase.Pull => "pulled by the hook",
        _ => "jumping off the hook",
    };

    /// <param name="from">The step's source (the stand the shot is taken from).</param>
    /// <param name="latch">The tile the hook latches.</param>
    /// <param name="aim">The tile it is thrown at (default: the latch).</param>
    /// <param name="pos">Where the step ends: the stand (<paramref name="toStand"/>) or the hang tile.</param>
    public HookRide(TilePoint from, TilePoint latch, TilePoint pos, bool toStand, PlayerPhysics phys, TilePoint? aim = null, HookStats? stats = null)
    {
        _phys = phys;
        _stats = stats;
        _aim = aim ?? latch;
        _from = from;
        _latch = latch;
        _pos = pos;
        _toStand = toStand;
        _brake = phys.RunSlowdown / PlayerPhysics.TilePx;
    }

    /// <summary>Thrown from the hang at this hitbox, the hook latches the planned tile and the pull from where the body
    /// has fallen to by then comes to rest.</summary>
    private bool ThrowHolds(ITileGrid g, float x, float y)
    {
        float cx = x + PlayerPhysics.HitboxWidthPx / 2f, cy = y + PlayerPhysics.HitboxHeightPx / 2f;
        if (HookSim.Shoot(g, cx, cy, _aim, _stats!, out int flight, _phys) != _latch) return false;
        return HookSim.Drop(g, x, y, flight + 1, _phys) is { } fell && HookSim.Pull(g, fell.X, fell.Y, _latch, _stats!) != null;
    }

    private HookRideStatus Fail(string why)
    {
        Failure = why;
        return HookRideStatus.Failed;
    }

    public HookRideStatus Tick(PlayerKinematics k, HookState hook, ITileGrid grid, ref ControlIntent intent)
    {
        float leftPx = k.X * PlayerPhysics.TilePx, topPx = (k.Y + 1f) * PlayerPhysics.TilePx - PlayerPhysics.HitboxHeightPx;
        _ticks++;
        bool still = MathF.Abs(k.VelX) <= StillSpeed && MathF.Abs(k.VelY) <= StillSpeed;
        switch (_phase)
        {
            case Phase.Set:
                if (hook.Latched)
                {
                    if (still && ++_still >= 2)
                    {
                        // Letting go of this latch for the throw: only when, from exactly where the body hangs, the
                        // throw latches the planned tile and the pull (after the fall while it flies) ends well. A
                        // body a few pixels off the planned hang could miss, and a miss here is a free fall.
                        if (_stats == null || !ThrowHolds(grid, leftPx, topPx)) return Fail("the throw from this hang wouldn't hold");
                        _phase = Phase.Throw;
                    }
                }
                else if (k.OnGround)
                {
                    float tx = _from.X + PlayerPhysics.CenterOffset;
                    if (MathF.Abs(k.X - tx) <= SetTolerance && still) _phase = Phase.Throw;
                    else
                    {
                        int key = PathFollower.SteerKey(tx, k.X, k.VelX, _brake);
                        intent.Left = key < 0;
                        intent.Right = key > 0;
                    }
                }
                else if (_throws > 0)
                {
                    // In the air with no hook after a throw that missed (thrown from a hang): throw again at once, at the
                    // tile itself; whatever it catches stops the fall (Elsewhere: the walk plans on from there).
                    _aim = _latch;
                    _phase = Phase.Throw;
                }
                if (_phase == Phase.Set && _ticks > SettleTicks) return Fail("couldn't get set for the hook shot");
                if (_phase != Phase.Throw) return HookRideStatus.Riding;
                goto case Phase.Throw;

            case Phase.Throw:
                intent.Hook = true;
                intent.CursorTile = _aim;
                _phase = Phase.Fly;
                _ticks = 0;
                _still = 0;
                _throws++;
                return HookRideStatus.Riding;

            case Phase.Fly:
                intent.CursorTile = _aim;
                if (hook.Latched)
                {
                    if (hook.Tile != _latch) return HookRideStatus.Elsewhere;
                    _phase = Phase.Pull;
                    _ticks = 0;
                    return HookRideStatus.Riding;
                }
                if ((!hook.Flying && _ticks > 3) || _ticks > 2 * HookSim.MaxFlightTicks)
                {
                    // It came back without a latch.
                    if (_throws >= MaxThrows && k.OnGround) return Fail("the hook didn't latch");
                    if (_throws >= MaxThrows + 4) return Fail("the hook didn't latch");
                    _phase = Phase.Set;
                    _ticks = 0;
                }
                return HookRideStatus.Riding;

            case Phase.Pull:
                if (!hook.Latched) return Fail("the hook let go during the pull");
                if (hook.Tile != _latch) return HookRideStatus.Elsewhere;
                _still = still ? _still + 1 : 0;
                if (_still < 2)
                    return _ticks > HookSim.MaxPullTicks + 30 ? Fail("the pull never came to rest") : HookRideStatus.Riding;
                if (!_toStand)
                {
                    // Hanging where the plan says (the next shot is planned from exactly there)?
                    int side = HookSim.HangSide(_pos, _latch);
                    var (hx, hy) = HookSim.HangPx(_latch, side);
                    float feet = (hy + PlayerPhysics.HitboxHeightPx) / PlayerPhysics.TilePx - 1f;
                    return side != 0 && MathF.Abs(k.X - hx / PlayerPhysics.TilePx) <= HangTolerance && MathF.Abs(k.Y - feet) <= HangTolerance
                        ? HookRideStatus.Done : Fail("the pull ended somewhere else than planned");
                }
                // The jump off needs the body exactly at rest (vanilla: with any speed left, jump only lets go: seen in
                // the engine, the hook let go 0.03 px/tick short of rest and the body fell beside the rim).
                if (!k.OnGround || k.VelX != 0f)
                    return _ticks > HookSim.MaxPullTicks + 30 ? Fail("the pull never came to rest") : HookRideStatus.Riding;
                // Jump off only when, from exactly where the body hangs, the jump lands on the stand (a pull that ended
                // under the tile instead of beside it bonks and falls: seen in the real-terrain fuzz, 26 rows).
                if (HookSim.JumpOff(grid, leftPx, topPx, _pos, _phys) == null) return Fail("no jump onto the stand from where the hook left the body");
                _phase = Phase.Off;
                _ticks = 0;
                _offHeld = true;
                intent.Jump = true;
                return HookRideStatus.Riding;

            default:
            {
                if (k.OnGround && !hook.Latched && _ticks > 2)
                    return MathF.Abs(k.X - (_pos.X + PlayerPhysics.CenterOffset)) <= 0.5f && MathF.Abs(k.Y - _pos.Y) <= 0.5f
                        ? HookRideStatus.Done : HookRideStatus.Elsewhere;
                if (_ticks > MaxOffTicks) return Fail("the jump off the hook never landed");
                _offHeld &= HookSim.HoldJump((k.Y + 1f) * PlayerPhysics.TilePx, (_pos.Y + 1) * PlayerPhysics.TilePx);
                intent.Jump = _offHeld;
                int key = PathFollower.SteerIntoKey(_pos, k.X, k.VelX, _brake, _pos.X + PlayerPhysics.CenterOffset);
                intent.Left = key < 0;
                intent.Right = key > 0;
                return HookRideStatus.Riding;
            }
        }
    }
}
