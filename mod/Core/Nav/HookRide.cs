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
/// <item>Latched: on another tile than planned, or hanging somewhere else than planned at the pull's end: Elsewhere
/// (the walk plans on from where it hangs; it never lets go by itself). Not latched after the hook came back: one more
/// throw, then Failed.</item>
/// <item>Off (Hook): once the body hangs exactly at rest, jump (lets go and jumps; with any speed left vanilla only
/// lets go), held until the feet are clear of the stand's floor
/// (<see cref="HookSim.HoldJump"/>), steered onto the stand; Done standing there, Elsewhere standing anywhere else.</item>
/// </list>
/// </summary>
public sealed class HookRide
{
    public const int SettleTicks = 90, MaxOffTicks = 120, MaxThrows = 2;
    private const float SetTolerance = 0.07f, StillSpeed = 0.02f, HangTolerance = 0.2f;

    private enum Phase { Set, Throw, Fly, Pull, Off }

    private readonly TilePoint _from, _latch, _pos, _aim;
    private readonly bool _toStand;
    private readonly float _brake;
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
    public HookRide(TilePoint from, TilePoint latch, TilePoint pos, bool toStand, PlayerPhysics phys, TilePoint? aim = null)
    {
        _aim = aim ?? latch;
        _from = from;
        _latch = latch;
        _pos = pos;
        _toStand = toStand;
        _brake = phys.RunSlowdown / PlayerPhysics.TilePx;
    }

    private HookRideStatus Fail(string why)
    {
        Failure = why;
        return HookRideStatus.Failed;
    }

    public HookRideStatus Tick(PlayerKinematics k, HookState hook, ref ControlIntent intent)
    {
        _ticks++;
        bool still = MathF.Abs(k.VelX) <= StillSpeed && MathF.Abs(k.VelY) <= StillSpeed;
        switch (_phase)
        {
            case Phase.Set:
                if (hook.Latched)
                {
                    if (still && ++_still >= 2) _phase = Phase.Throw;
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
                    if (_throws >= MaxThrows) return Fail("the hook didn't latch");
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
                        ? HookRideStatus.Done : HookRideStatus.Elsewhere;
                }
                // The jump off needs the body exactly at rest (vanilla: with any speed left, jump only lets go: seen in
                // the engine, the hook let go 0.03 px/tick short of rest and the body fell beside the rim).
                if (!k.OnGround || k.VelX != 0f)
                    return _ticks > HookSim.MaxPullTicks + 30 ? Fail("the pull never came to rest") : HookRideStatus.Riding;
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
