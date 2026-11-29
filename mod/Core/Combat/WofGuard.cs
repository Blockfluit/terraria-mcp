using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// The Voodoo Demon rule (wiki: a Voodoo Demon always drops a Guide Voodoo Doll; a doll that touches lava while the
/// Guide lives summons the Wall of Flesh and kills the Guide). Killing one over lava starts the WoF fight wherever the
/// player happens to be, so target selection (auto-defend, attack nearest/all, attack by id) refuses it unless the
/// LLM asked for exactly that (<c>attack allow_wof_summon</c>).
/// <para>The doll falls straight down from where the demon dies (with a little sideways drift): every column within
/// <see cref="DriftTiles"/> of the demon's centre is scanned down from its bottom until a solid block or platform
/// catches it. Lava on the way, or an unseen cell (fair vision: it could be lava; the Underworld is mostly lava
/// lakes), counts as over lava. Scanning stops after <see cref="Depth"/> rows (treated as unseen).</para>
/// </summary>
public static class WofGuard
{
    public const int DriftTiles = 3, Depth = 120;

    public static bool OverLava(ITileGrid g, int centreX, int bottomY)
    {
        for (int x = centreX - DriftTiles; x <= centreX + DriftTiles; x++)
        {
            bool caught = false;
            for (int y = bottomY; y < bottomY + Depth && !caught; y++)
            {
                switch (g.Get(x, y).Kind)
                {
                    case TileKind.Lava:
                    case TileKind.Unknown:
                        return true;
                    case TileKind.Solid:
                    case TileKind.Platform:
                        caught = true;
                        break;
                }
            }
            if (!caught) return true;
        }
        return false;
    }

    public const string Explain =
        "a Voodoo Demon over lava (or over ground you can't see): killing it drops the Guide Voodoo Doll into lava, which " +
        "summons the Wall of Flesh and kills the Guide. Fight it over solid ground, or pass allow_wof_summon: true when " +
        "summoning the Wall is the plan";
}
