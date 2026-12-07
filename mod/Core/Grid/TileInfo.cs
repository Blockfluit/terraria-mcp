namespace LlmPlayer.Core.Grid;

public enum TileKind { Air, Solid, Platform, Water, Lava, Honey, Hazard, Unknown }

/// <summary>Which biomes a solid block is typical of (<see cref="TileInfo.Biome"/>; vanilla decides a player's biome by
/// counting such blocks around it). Only blocks specific to a biome: Hardened Sand and Sandstone for the desert (plain
/// sand lies in pockets all over the caverns), Mud and Jungle Grass, Snow and Ice, the evil and hallowed stones, grasses,
/// sands and ices, Dungeon Brick, Mushroom Grass. Used for explore_caves' avoid (<see cref="Gather.BiomeMask"/>).</summary>
[Flags]
public enum BiomeTile : byte
{
    None = 0, Desert = 1, Jungle = 2, Snow = 4, Corrupt = 8, Crimson = 16, Hallow = 32, Dungeon = 64, Mushroom = 128,
}

/// <summary>A solid block's slope, as vanilla's <c>SlopeType</c> (same order and values). The name says which sides stay
/// solid: DownLeft = bottom and left (a floor slope whose surface falls toward the right, high at the left), DownRight =
/// bottom and right (high at the right); UpLeft / UpRight are ceiling slopes (top and left / top and right).</summary>
public enum TileSlope : byte { None = 0, DownLeft = 1, DownRight = 2, UpLeft = 3, UpRight = 4 }

/// <summary>
/// What the AI knows about one tile. PickPowerRequired == int.MaxValue means unbreakable.
/// Glyph/Name are optional overrides for the ASCII map (e.g. 'c' / "Copper Ore").
/// Door: a closed door the player can open by interacting with it (Kind stays Solid: it blocks until opened).
/// Locked doors are not flagged.
/// Slope / HalfBlock: the shape of a solid block (vanilla Tile.Slope / Tile.IsHalfBlock). Kind stays Solid; the
/// planner treats shaped blocks as full blocks for body clearance (conservative) and only the follower / sim care
/// that the player's feet ride on a floor slope or half block up to (almost) a tile lower.
/// Cactus: a <see cref="TileKind.Hazard"/> that is a cactus (vanilla TileID.Cactus), not spikes or thorns: it hurts on
/// touch but an axe cuts it from beside it (cutting a segment brings down everything above it). The pathfinder may cut
/// one as a last resort (<see cref="Nav.MovementProfile.CanChopCactus"/>); every other hazard but thorns is never entered or broken.
/// Thorns: a <see cref="TileKind.Hazard"/> that is a thorny bush (Corruption, Crimson, Jungle): hurts on touch, but any
/// pickaxe hit breaks it, so the pathfinder may mine one from beside it as a last resort (like a cactus, with the pickaxe).
/// When their touch is cheap for the player (<see cref="Gather.HotRisk.ThornsCheap"/>: vanilla breaks a touched thorn for
/// one small hit) the mod reads them as Kind Air with Thorns set (glyph 't'): walked, jumped and fallen through at
/// <see cref="Nav.Pathfinder.ThornCost"/> each.
/// LavaSource: breaking this solid tile leaves lava (Hellstone in the Underworld, for a player without lava immunity):
/// walks never dig it (the lava would pour onto the player in the hole); mine/mine_vein still may, with
/// <see cref="Gather.LavaRisk"/> choosing the stand.
/// Hot: a solid block that burns on touch for this player (vanilla <c>TileID.Sets.TouchDamageHot</c>: Hellstone,
/// Meteorite, Hellstone Brick …, unless the player has fire-block immunity, <c>Player.fireWalk</c>: Obsidian Skull and
/// its upgrades, the Obsidian Skin buff). Standing on one or brushing against it sets the player on fire (Burning:
/// rapid life loss and half speed); seen in the engine: a walk over a hellstone hill without Obsidian Skin burnt the
/// player to death. The pathfinder charges every position touching one (<see cref="Nav.Pathfinder.HotTouchPenalty"/>).
/// Rope: a climbable rope tile (vanilla <c>Main.tileRope</c>: Rope, Vine/Silk/Web Rope, Chain); Kind stays Air (the body
/// passes through it). The player holding Up/Down grabs it and climbs (<see cref="Nav.RopeClimb"/>).
/// Web: a cobweb (vanilla TileID.Cobweb); Kind stays Air. Touching one clamps the player's speed to about 1 px/tick
/// until it tears (0.33-1.67 s, wiki: Cobweb), but any swung tool or weapon breaks it at once, so walks clear the webs on
/// their way (<see cref="Nav.PathFollower"/>) instead of wading through them.
/// ThinLiquid: water or honey under half full (Kind stays Air: it doesn't hold or slow the body like a pool), e.g. a
/// pool's top cell or water streaming down a freshly opened hole; also any water/honey inside a passable tile that keeps
/// its own Kind (a platform, a rubble pile, a pot, a Life Crystal: Platform or Air). Seen in play (fixture
/// drown_lake_floor): rubble piles and platforms on a lake's floor read as dry, the surfacing reflex took them for an
/// air pocket and swam back and forth between two of them until the player drowned. Vanilla's drown check
/// (<c>Collision.DrownCollision</c>) counts any liquid in the head's row, so the pathfinder counts a head in it as under
/// water (<see cref="Nav.Pathfinder"/>, breath).
/// Torch: a placed torch (Occupied: nothing is placed into it); one pickaxe swing breaks it, so a rope hung down a
/// column mines it out of the way (instance 0: a Torch under a rope's end stopped every extension of it).
/// Falling: a solid block that falls when nothing holds it (vanilla <c>TileID.Sets.Falling</c>: Sand and its variants,
/// Silt, Slush …). A body inside one suffocates (20 life/s, wiki: Suffocation); mining what holds a stack of them drops
/// the whole stack (<see cref="Gather.FallingBlocks"/>, <see cref="Nav.Unbury"/>).
/// </summary>
public readonly record struct TileInfo(
    TileKind Kind,
    int PickPowerRequired = 0,
    bool Protected = false,
    char Glyph = '\0',
    string? Name = null,
    bool Door = false,
    bool Wall = false,
    bool Occupied = false,
    TileSlope Slope = TileSlope.None,
    bool HalfBlock = false,
    bool Cactus = false,
    bool LavaSource = false,
    bool Hot = false,
    bool Rope = false,
    bool Web = false,
    bool ThinLiquid = false,
    bool Falling = false,
    bool Thorns = false,
    BiomeTile Biome = BiomeTile.None,
    bool Torch = false)
{
    public static readonly TileInfo Air = new(TileKind.Air);
    public static readonly TileInfo Unbreakable = new(TileKind.Solid, int.MaxValue);

    public bool IsSolid => Kind == TileKind.Solid;
    public bool IsStandable => Kind is TileKind.Solid or TileKind.Platform;
    public bool BlocksBody => Kind == TileKind.Solid;
    public bool IsClosedDoor => Door && Kind == TileKind.Solid;
    /// <summary>A cactus tile (an axe cuts it; see <see cref="Cactus"/>).</summary>
    public bool IsCactus => Cactus && Kind == TileKind.Hazard;

    /// <summary>A solid block whose top surface lies below the tile's top: a half block or a floor slope
    /// (DownLeft/DownRight). The player walks over these without jumping and its feet sink into the tile's row.</summary>
    public bool IsLowTop => Kind == TileKind.Solid && (HalfBlock || Slope is TileSlope.DownLeft or TileSlope.DownRight);

    /// <summary>Short shape name for inspect ("half", "slope down-left"…), null for a full block.</summary>
    public string? ShapeName => HalfBlock ? "half block"
        : Slope switch
        {
            TileSlope.DownLeft => "slope down-left (floor, high at left)",
            TileSlope.DownRight => "slope down-right (floor, high at right)",
            TileSlope.UpLeft => "slope up-left (ceiling)",
            TileSlope.UpRight => "slope up-right (ceiling)",
            _ => null,
        };
}
