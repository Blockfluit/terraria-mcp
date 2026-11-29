using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Combat;

/// <param name="Me">The player's hitbox and motion.</param>
/// <param name="EdgeLeft">Floor tiles to the nearest fatal drop on each side (<see cref="RimGuard.Edges"/>).</param>
/// <param name="Enemies">Every hostile nearby that can reach the player (contact forecast).</param>
/// <param name="FloorBottom">The top edge of the floor under the player (tiles).</param>
/// <param name="ImmuneTicks">Ticks of hit immunity left (vanilla <c>immuneTime</c> while <c>immune</c>): contacts
/// during them do nothing.</param>
/// <param name="SafeInland">The next columns away from the drop are safe to step on (<see cref="StepSafety"/>).</param>
/// <param name="Ceiling">The bottom edge of the lowest solid tile above the head (−∞ = open): a jump stops there.</param>
public readonly record struct RimEscapeInputs(PlayerKinematics Me, int EdgeLeft, int EdgeRight,
    IReadOnlyList<EnemyMotion> Enemies, float FloorBottom, int ImmuneTicks, bool SafeInland,
    float Ceiling = float.NegativeInfinity);

public enum RimEscapeKind { None, Through, Over }

/// <param name="Dir">Run this way (0 = no escape: the fight owns the movement).</param>
/// <param name="Jump">Hold the jump key (pressed on the ground, held while rising).</param>
/// <param name="Started">An escape began this tick (report it).</param>
public readonly record struct RimEscapeDecision(int Dir, bool Jump, bool Started, RimEscapeKind Kind);

/// <summary>
/// Pinned between a fatal drop and the attackers: every hit's knockback throws the player away from the attacker, so
/// with the attackers on the land side each hit carries it toward the edge (about 5 tiles with no key held, a little
/// over 2 braked), and the back-off can't walk away from the rim because the attackers stand that way
/// (<see cref="RimBackOffGate"/> gives up: "fighting here"). Standing there the second or third hit throws it over.
/// Measured in engine bench 99-rim-edge-attackers-bench (a Nymph, a Giant Shelly and two zombies at a cliff with 3
/// tiles of floor): 13 deaths in 27 runs, every one a fall after two or three Nymph hits; the runs that lived were the
/// ones where a dodge hop happened to carry the player over the attackers to the land side.
/// The escape does that on purpose: get to the land side of the attackers, where a hit throws the player inland.
/// <list type="bullet">
/// <item><see cref="RimEscapeKind.Through"/>: run inland while that touches nothing that can hurt: through the
/// attackers during the hit immunity (vanilla: about 2/3 s after a hit), or up to them. A touch once the body's
/// centre is past the attacker's is fine: its knockback goes inland.</item>
/// <item><see cref="RimEscapeKind.Over"/>: a running jump over them, when the forecast of the whole jump touches
/// nothing (or only from their far side). Not with a flyer about (it meets the jump in the air).</item>
/// </list>
/// Enemies are forecast like <see cref="ContactPredictor"/> does (they keep their velocity; walkers stay on the
/// floor). Otherwise no escape: the defence fights where it stands.
/// </summary>
public sealed class RimEscape
{
    /// <summary>Pinned when the drop is closer than this: one unbraked knockback (~5 tiles) reaches it, so the escape
    /// starts before the first hit.</summary>
    public const int PinTiles = RimGuard.SafeTiles + 1;

    /// <summary>An attacker on the land side within this many tiles (centres) pins the player.</summary>
    public const float CloseTiles = 6f;

    /// <summary>A flyer this close rules out the jump.</summary>
    public const float FlyerTiles = 10f;

    public const int WalkHorizon = 30, JumpHorizon = 60;

    /// <summary>The body's centre this far (tiles) past an attacker's centre: its knockback goes inland.</summary>
    public const float PassMargin = 0.2f;

    private const int ReportGapTicks = 90;
    private const float HalfW = PlayerPhysics.HitboxWidthPx / 32f, HalfH = PlayerPhysics.HitboxHeightPx / 32f;

    private readonly PlayerPhysics _phys;
    private bool _over;
    private int _overDir, _idle = ReportGapTicks;

    public RimEscape(PlayerPhysics? phys = null) => _phys = phys ?? PlayerPhysics.Vanilla;

    /// <summary>A jump over the attackers is under way.</summary>
    public bool Jumping => _over;

    public void Reset()
    {
        _over = false;
        _overDir = 0;
        _idle = ReportGapTicks;
    }

    public RimEscapeDecision Tick(in RimEscapeInputs i)
    {
        var d = Decide(i);
        if (d.Dir == 0)
        {
            if (_idle < ReportGapTicks) _idle++;
            return d;
        }
        bool started = _idle >= ReportGapTicks;
        _idle = 0;
        return d with { Started = started };
    }

    private RimEscapeDecision Decide(in RimEscapeInputs i)
    {
        // The jump over them, once started, runs until the landing (the forecast covered all of it).
        if (_over)
        {
            if (!i.Me.OnGround) return new RimEscapeDecision(_overDir, true, false, RimEscapeKind.Over);
            _over = false;
        }
        int near = Math.Min(i.EdgeLeft, i.EdgeRight), far = Math.Max(i.EdgeLeft, i.EdgeRight);
        // Not near a drop, or a strip with a drop on both sides (nowhere inland).
        if (near >= PinTiles || far < RimGuard.DodgeRoomTiles) return default;
        int inland = i.EdgeLeft < i.EdgeRight ? 1 : -1;
        if (!Pinned(i, inland)) return default;
        if (i.Me.OnGround && !i.SafeInland) return default;

        if (Clear(i, new Maneuver(inland, false), inland, WalkHorizon))
            return new RimEscapeDecision(inland, false, false, RimEscapeKind.Through);
        if (i.Me.OnGround && !FlyerNear(i) && Clear(i, new Maneuver(inland, true), inland, JumpHorizon))
        {
            _over = true;
            _overDir = inland;
            return new RimEscapeDecision(inland, true, false, RimEscapeKind.Over);
        }
        return default;
    }

    /// <summary>A walking attacker stands on the land side within <see cref="CloseTiles"/>, about level with the player.</summary>
    private static bool Pinned(in RimEscapeInputs i, int inland)
    {
        float cx = i.Me.X + HalfW, cy = i.Me.Y + 1f - HalfH;
        foreach (var e in i.Enemies)
        {
            if (e.Gravity <= 0f) continue;
            float dx = (e.CX - cx) * inland;
            if (dx > 0f && dx <= CloseTiles && MathF.Abs(e.CY - cy) <= 3f) return true;
        }
        return false;
    }

    private static bool FlyerNear(in RimEscapeInputs i)
    {
        float cx = i.Me.X + HalfW, cy = i.Me.Y + 1f - HalfH;
        foreach (var e in i.Enemies)
        {
            if (e.Gravity > 0f) continue;
            float dx = e.CX - cx, dy = e.CY - cy;
            if (dx * dx + dy * dy <= FlyerTiles * FlyerTiles) return true;
        }
        return false;
    }

    /// <summary>
    /// The maneuver, followed for <paramref name="horizon"/> ticks, touches no enemy that can hurt: none after the
    /// immunity ends, except from an enemy's inland side (centre past its centre by <see cref="PassMargin"/>), where
    /// the knockback goes inland.
    /// </summary>
    public bool Clear(in RimEscapeInputs i, Maneuver m, int inland, int horizon)
    {
        float accel = _phys.RunAcceleration / 16f, max = _phys.MaxRunSpeed / 16f, slow = _phys.RunSlowdown / 16f;
        float g = _phys.Gravity / 16f, maxFall = _phys.MaxFallSpeed / 16f, js = _phys.JumpSpeed / 16f;
        float px = i.Me.X + HalfW, bottom = i.Me.Y + 1f, vx = i.Me.VelX, vy = i.Me.VelY;
        bool onGround = i.Me.OnGround;
        int jumpLeft = 0;
        int n = i.Enemies.Count;
        Span<float> ex = n <= 32 ? stackalloc float[n] : new float[n];
        Span<float> ey = n <= 32 ? stackalloc float[n] : new float[n];
        Span<float> evy = n <= 32 ? stackalloc float[n] : new float[n];
        for (int k = 0; k < n; k++)
        {
            ex[k] = i.Enemies[k].CX;
            ey[k] = i.Enemies[k].CY;
            evy[k] = i.Enemies[k].VY;
        }
        for (int t = 1; t <= horizon; t++)
        {
            vx = ContactPredictor.Run(vx, m.Dir, onGround, accel, max, slow);
            if (m.Jump && t == 1 && onGround)
            {
                vy = -js;
                jumpLeft = _phys.JumpHeight;
            }
            else if (jumpLeft > 0)
            {
                vy = -js;
                jumpLeft--;
            }
            vy = Math.Min(vy + g, maxFall);
            px += vx;
            bottom += vy;
            if (vy < 0f && bottom - 2f * HalfH < i.Ceiling)
            {
                bottom = i.Ceiling + 2f * HalfH;
                vy = 0f;
                jumpLeft = 0;
            }
            onGround = false;
            if (vy > 0f && bottom >= i.FloorBottom)
            {
                bottom = i.FloorBottom;
                vy = 0f;
                onGround = true;
            }
            for (int k = 0; k < n; k++)
            {
                var e = i.Enemies[k];
                ex[k] += e.VX;
                if (e.Gravity > 0f)
                {
                    evy[k] = Math.Min(evy[k] + e.Gravity, Math.Max(e.MaxFall, evy[k]));
                    ey[k] += evy[k];
                    if (ey[k] + e.HalfH > i.FloorBottom && e.CY + e.HalfH <= i.FloorBottom + 0.01f)
                    {
                        ey[k] = i.FloorBottom - e.HalfH;
                        evy[k] = 0f;
                    }
                }
                else ey[k] += e.VY;
                if (t <= i.ImmuneTicks) continue;
                float gap = Math.Max(Math.Abs(px - ex[k]) - HalfW - e.HalfW, Math.Abs(bottom - HalfH - ey[k]) - HalfH - e.HalfH);
                if (gap >= ContactPredictor.ContactMargin) continue;
                if ((px - ex[k]) * inland < PassMargin) return false;
            }
        }
        return true;
    }
}
