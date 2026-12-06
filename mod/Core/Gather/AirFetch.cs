using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Flying to a drop that rests in the air (Lunar Fragments and souls ignore gravity: after a pillar dies they float up to
/// ~25 tiles over the ground, where no stand is within grab range: pick_up_items failed on them with "unreachable" /
/// "goal_not_standable"). With wings: steer the hitbox centre at the item's centre, climb while the apex after letting
/// go stays under it, hover there (hold only while falling, <see cref="FlightMath.HoverHold"/>); vanilla's grab range
/// pulls the item in from ~2.6 tiles. Out of flight time: glide down (hold while falling, no fall damage) to refill on
/// the floor and take off again (a jump needs the key released for one update on the ground).
/// shortcut: flies straight at the item, no obstacle avoidance (open sky over an arena); the caller gives up after a time budget and falls back to the walk.
/// </summary>
public sealed class AirFetch
{
    /// <summary>A floor (solid or platform) this many rows under the item: a stand is in grab range, walk there.</summary>
    public const int FloorRows = 5;

    /// <summary>Brake (px/tick²) the horizontal steering plans with: pressing the other way in the air takes ~0.28.</summary>
    private const float Brake = 0.2f, Band = 0.3f;

    private bool _held, _refill;

    /// <summary>Gliding down to refill the wings.</summary>
    public bool Refilling => _refill;

    /// <summary>True when no floor lies within <see cref="FloorRows"/> under the item's tile (x, y).</summary>
    public static bool Floating(ITileGrid g, int x, int y)
    {
        for (int r = y + 1; r <= y + FloorRows; r++)
            if (g.Get(x, r).Kind is not (TileKind.Air or TileKind.Water or TileKind.Honey)) return false;
        return true;
    }

    /// <summary>Controls for one tick toward the item centre (<paramref name="tcx"/>, <paramref name="tcy"/>, px).</summary>
    public (int Dir, bool Hold) Tick(in PlayerKinematics me, float tcx, float tcy, FlightNow flight)
    {
        float pcx = (me.X + PlayerPhysics.HitboxWidth / 2f) * PlayerPhysics.TilePx;
        float pcy = (me.Y + 1f) * PlayerPhysics.TilePx - PlayerPhysics.HitboxHeightPx / 2f;
        float vx = me.VelX * PlayerPhysics.TilePx, vy = me.VelY * PlayerPhysics.TilePx;
        float dx = tcx - pcx, dy = tcy - pcy; // dy < 0: the item is above

        float want = MathF.Sign(dx) * MathF.Sqrt(2f * Brake * MathF.Abs(dx));
        int dir = vx < want - Band ? 1 : vx > want + Band ? -1 : 0;

        bool hold;
        if (me.OnGround)
        {
            _refill = false;
            hold = dy < -PlayerPhysics.TilePx && !_held; // release one update first, then jump
        }
        else
        {
            if (flight.WingLeft <= 0f) _refill = true;
            if (_refill) hold = FlightMath.HoverHold(vy); // no flight time: a glide
            else if (vy < 0f) hold = -dy > vy * vy / (2f * 0.4f) + 4f; // climb while the apex stays under it
            else hold = dy <= vy * vy / (2f * 0.6f) + 8f; // at or under it: hover; over it: fall, braking in time
        }
        _held = hold;
        return (dir, hold);
    }
}
