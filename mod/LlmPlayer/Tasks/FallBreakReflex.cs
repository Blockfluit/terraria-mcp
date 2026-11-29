using LlmPlayer.Core.Nav;
using LlmPlayer.Nav;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// Breaks a long fall with an extra jump (Cloud / Blizzard / Sandstorm in a Bottle, Fart in a Jar …): while the AI
/// drives and the player falls toward a known floor (fair grid) that the fall so far would hurt on, it presses jump
/// once a few rows above it (<see cref="FallBreak.ShouldJump"/>); the jump's upward speed resets vanilla's fallStart.
/// Runs under every task and reflex (applied last in AiModPlayer.SetControls). A jump key already held is released for a
/// tick first (an extra jump needs a fresh press). Nothing to do with wings / Lucky Horseshoe (no fall damage) or in
/// liquid.
/// </summary>
public static class FallBreakReflex
{
    /// <summary>Extra jumps used to break falls since the game started.</summary>
    public static int Breaks { get; private set; }

    private static bool _pressed;

    public static void Apply(Player p)
    {
        if (p.velocity.Y <= 0f || p.noFallDmg || p.equippedWings != null || p.wet || !ProfileBuilder.ExtraJumpReady(p)
            || p.grappling[0] >= 0)
        {
            _pressed = false;
            return;
        }
        int top = (int)(p.position.Y / 16f);
        int fallen = top - p.fallStart;
        int feet = (int)((p.position.Y + p.height - 1f) / 16f);
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1f) / 16f);
        var g = new GameTileGrid(p);
        int land = -1;
        for (int r = feet + 1; r <= feet + FallBreak.TriggerRows + 1 && land < 0; r++)
            for (int c = x0; c <= x1; c++)
            {
                var k = g.Get(c, r).Kind;
                if (k is Core.Grid.TileKind.Water or Core.Grid.TileKind.Honey) { _pressed = false; return; } // liquid breaks the fall
                if (k is Core.Grid.TileKind.Solid or Core.Grid.TileKind.Platform) { land = r - 1; break; }
            }
        if (land < 0 || !FallBreak.ShouldJump(fallen, land - feet, p.extraFall)) return;
        if (!p.releaseJump && !_pressed)
        {
            p.controlJump = false; // a fresh press next tick
            return;
        }
        if (!_pressed) Breaks++;
        _pressed = true;
        p.controlJump = true;
    }
}
