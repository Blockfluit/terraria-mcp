using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Notices tool swings that do nothing. Seen in game: a planned cactus cut out of the Copper Axe's real reach was swung at
/// ("used Copper Axe" every time) until the 20 s stall watchdog cancelled the walk. Fed once per tick while a tool is
/// swung at one tile, with the player's <c>itemAnimation</c> (a swing starts when it goes up: from 0, or back to the
/// maximum for an auto-reusing tool) and the damage the game has recorded on that tile (vanilla <c>Player.hitTile</c>;
/// 0 = none). <see cref="Observe"/> turns true once <see cref="MaxIdleSwings"/> whole swings landed no damage.
/// A new target starts over; a broken tile is the caller's business (its step is done).
/// </summary>
public sealed class SwingProgress
{
    /// <summary>Whole swings without damage before the swinging counts as doing nothing.</summary>
    public const int MaxIdleSwings = 3;

    private TilePoint? _target;
    private int _damage, _idle, _prevAnimation;

    /// <summary>Swings started at the current target since its damage last went up.</summary>
    public int IdleSwings => _idle;

    public void Reset()
    {
        _target = null;
        _idle = 0;
    }

    /// <summary>One tick of swinging at <paramref name="target"/>. True when the swings there are doing nothing.</summary>
    public bool Observe(TilePoint target, int itemAnimation, int damage)
    {
        if (_target != target)
        {
            _target = target;
            _damage = damage;
            _idle = 0;
            _prevAnimation = itemAnimation;
            return false;
        }
        bool started = itemAnimation > _prevAnimation;
        _prevAnimation = itemAnimation;
        if (!started) return false;
        // At each swing's start the one before it has landed (or not).
        if (damage > _damage)
        {
            _damage = damage;
            _idle = 0;
            return false;
        }
        _damage = damage;
        // The first start counts too: its swing has not hit yet, so MaxIdleSwings + 1 starts = MaxIdleSwings swings seen.
        return ++_idle > MaxIdleSwings;
    }
}
