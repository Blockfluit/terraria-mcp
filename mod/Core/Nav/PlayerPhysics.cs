namespace LlmPlayer.Core.Nav;

/// <summary>
/// The player's movement constants, in pixels and ticks (16 px per tile, 60 ticks per second).
/// Defaults are vanilla tModLoader 1.4.4 (Player fields reset each update: jumpSpeed 5.01, jumpHeight 15,
/// gravity 0.4, maxFallSpeed 10, maxRunSpeed 3, runAcceleration 0.08, runSlowdown 0.2; hitbox 20x42).
/// <see cref="Flight"/>: wings / rocket boots / run boots (<see cref="FlightStats"/>), null = jumping and running only.
/// </summary>
public sealed record PlayerPhysics(
    float JumpSpeed = 5.01f,
    int JumpHeight = 15,
    float Gravity = 0.4f,
    float MaxFallSpeed = 10f,
    float MaxRunSpeed = 3f,
    float RunAcceleration = 0.08f,
    float RunSlowdown = 0.2f,
    FlightStats? Flight = null,
    bool Distorted = false)
{
    /// <summary>Distorted (the Alien Queen's goop, 1.4.4 Player.vortexDebuff): no gravity, and each tick the vertical speed
    /// is pulled a fifth of the way to 5 px/tick × cos(2π × (centre x mod 120 px) / 120), up or down by where the player
    /// is; the jump still pushes, wings barely do. Tiles/tick at hitbox centre <paramref name="centerXTiles"/>.</summary>
    public static float DistortedPull(float centerXTiles)
    {
        float m = (centerXTiles * TilePx) % 120f;
        if (m < 0f) m += 120f;
        return 5f / TilePx * MathF.Cos(m / 120f * MathF.Tau);
    }

    public const int HitboxWidthPx = 20, HitboxHeightPx = 42, TilePx = 16;

    /// <summary>Hitbox width in tiles (1.25).</summary>
    public const float HitboxWidth = HitboxWidthPx / (float)TilePx;

    /// <summary>Hitbox left edge relative to the feet-left tile when centred in the 2-wide body (0.375).</summary>
    public const float CenterOffset = (2f - HitboxWidth) / 2f;

    public static readonly PlayerPhysics Vanilla = new();
}
