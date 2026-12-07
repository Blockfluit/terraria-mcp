using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Observe;
using LlmPlayer.Safety;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Observe;

/// <summary>
/// <see cref="ITileGrid"/> over the live world (<c>Main.tile</c>). Main thread only.
/// <list type="bullet">
/// <item>Out of world → <see cref="TileInfo.Unbreakable"/>; not visible (fair vision) → Unknown.</item>
/// <item>Actuated tiles and non-solid tiles (grass plants, torches, vines…) → Air, unless a platform.</item>
/// <item>Closed doors 'D': Solid and protected, with <see cref="TileInfo.Door"/> set unless locked, so the pathfinder
/// can plan to open them (an open door is an 'F' object you can walk through).</item>
/// <item>Trees 'T', chests/containers 'C', crafting stations 'W', other multi-tile objects 'F' (their Kind is
/// Platform if you can stand on them (solidTop), else Solid or Air); ores get lowercase letters from
/// <see cref="OreGlyphs"/> with Name = the localized tile name.</item>
/// <item>Solid blocks carry their shape (<see cref="TileInfo.Slope"/>, <see cref="TileInfo.HalfBlock"/>).</item>
/// <item>Hazard: tiles that hurt on touch (<c>TileID.Sets.TouchDamageImmediate</c> &gt; 0: spikes, wooden spikes,
/// thorns, cactus…). Hot tiles (hellstone, meteorite: <c>TileID.Sets.TouchDamageHot</c>) stay solid ground but carry
/// <see cref="TileInfo.Hot"/> for a player without fire-block immunity (<c>fireWalk</c>): they burn on touch.</item>
/// <item>Liquid at least half full in a non-solid cell → Water / Honey; lava at any amount → Lava. Shimmer → Hazard (it drops you
/// through blocks).</item>
/// <item>PickPowerRequired: vanilla <see cref="PickPowerTable"/>, modded <c>ModTile.MinPick</c>; hammer-only
/// tiles → int.MaxValue. Protected: <see cref="Protection.IsProtected"/>, or locked right now
/// (<c>WorldGen.CanKillTile</c> false, e.g. grass holding up a tree), or a block the player placed into water that
/// still holds it (<see cref="Core.Gather.ExploreMemory.IsSealed"/>: mining it would let the water out).</item>
/// </list>
/// </summary>
public sealed class GameTileGrid : ITileGrid
{
    private readonly bool _fairVision;
    private readonly Player _player;
    private readonly ScreenRect _screen;
    private readonly PickContext _pick;
    private readonly bool _lavaImmune, _fireWalk, _lavaAsAir, _breathView, _fillLiquid;

    /// <param name="player">Whose eyes (buffs) to use; defaults to the local player.</param>
    /// <param name="fairVision">False only for safety checks that must see the real world (never for the LLM's view).</param>
    /// <param name="lavaAsAir">Lava reads as air (the lava-escape walk of a lava-immune player only: the planner then
    /// walks the bottom and jumps out; read as water it planned blocks at the top of water jumps, and vanilla never
    /// places a block into lava anyway).</param>
    /// <param name="breathView">Water/honey at ANY amount reads as liquid (default: from half full). For the surfacing
    /// reflex: vanilla's drown check (<c>Collision.DrownCollision</c>) counts any liquid in the head's row, so a pool's
    /// top cell under half full looked like air to the reflex while the player drowned in it (engine scenario
    /// 38-drown-thin-water-head; seen in play: "Bot is sleeping with the fish." on a pool's ledge, fixture
    /// drown_shaft_flood).</param>
    /// <param name="fillLiquid">An unseen cell with known water/honey above and below it in its column (only unseen
    /// cells between, <see cref="UnseenLiquid"/>) reads as that liquid. For the surfacing reflex: the dark middle of a
    /// deep flooded pit was unknown, so its walk out found no way up.</param>
    public GameTileGrid(Player? player = null, bool fairVision = true, bool lavaAsAir = false, bool breathView = false,
        bool fillLiquid = false)
    {
        _fillLiquid = fillLiquid && fairVision;
        _lavaAsAir = lavaAsAir;
        _breathView = breathView;
        _player = player ?? Main.LocalPlayer;
        // (Touching reads _player's live position; one grid is used within one frame.)
        _fairVision = fairVision;
        _screen = Visibility.Screen; // snapshot: one grid is used within one frame
        _pick = new PickContext(Main.worldSurface, Main.UnderworldLayer, Main.maxTilesX);
        _lavaImmune = _player.lavaImmune;
        _fireWalk = _player.fireWalk;
    }

    /// <summary>
    /// Tiles within one tile of the player's hitbox count as known even in the dark: the player feels what it stands
    /// on and bumps into. Seen in game: standing on an unlit cave floor, the pathfinder planned a fall through the
    /// "unknown" floor and got stuck replanning it.
    /// </summary>
    private bool Touching(int x, int y)
    {
        var p = _player.position;
        int left = (int)Math.Floor(p.X / 16f) - 1, right = (int)Math.Floor((p.X + _player.width - 1) / 16f) + 1;
        int top = (int)Math.Floor(p.Y / 16f) - 1, bottom = (int)Math.Floor((p.Y + _player.height - 1) / 16f) + 1;
        return x >= left && x <= right && y >= top && y <= bottom;
    }

    /// <summary>The tile with its background-wall flag (only for tiles the player can see: Unknown stays bare).</summary>
    /// <summary>Get calls on every live grid since the game started (get_perf divides work by it).</summary>
    public static long Reads;

    public TileInfo Get(int x, int y)
    {
        Reads++;
        var info = GetCore(x, y);
        if (info.Kind == TileKind.Unknown && _fillLiquid && UnseenLiquidAt(x, y) is { } lq)
            return new TileInfo(lq, Protected: info.Protected);
        if (info.Kind == TileKind.Unknown || !WorldGen.InWorld(x, y)) return info;
        var t = Main.tile[x, y];
        if (t.WallType != 0) info = info with { Wall = true };
        // A non-solid tile that isn't cuttable grass (furniture, torches, vines…) is passable but nothing can be placed
        // into it (seen in game: a planned platform into a cabin's furniture was never placed; the walk stalled).
        if (t.HasTile && !t.IsActuated && !Main.tileSolid[t.TileType] && !Main.tileCut[t.TileType] && info.Kind is not (TileKind.Solid or TileKind.Platform))
            info = info with { Occupied = true, Rope = Main.tileRope[t.TileType], Torch = t.TileType == TileID.Torches };
        // A cobweb slows the body to a crawl until it tears; walks break the ones on their way with a swing.
        if (t.HasTile && !t.IsActuated && t.TileType == TileID.Cobweb && info.Kind == TileKind.Air) info = info with { Web = true };
        // Water/honey inside a passable tile that keeps its own kind (a platform, a rubble pile, a pot, a Life Crystal:
        // GetCore returns those before looking at the liquid): a head there is under water (vanilla's drown check reads
        // only the liquid). Seen in play (fixture drown_lake_floor): piles and platforms on a lake's floor read as dry
        // air, the surfacing reflex swam back and forth between two of them and the player drowned.
        if (!info.ThinLiquid && info.Kind is TileKind.Air or TileKind.Platform && t.LiquidAmount > 0
            && t.LiquidType is LiquidID.Water or LiquidID.Honey)
            info = info with { ThinLiquid = true };
        return info;
    }

    // One grid lives for one frame: memo the column scans (a surfacing search in a dark pit read each unseen cell's
    // 32 neighbours over and over: 400 ms a tick, seen in the engine).
    private Dictionary<(int, int), TileKind?>? _unseenLiquid;

    private TileKind? UnseenLiquidAt(int x, int y)
    {
        _unseenLiquid ??= new();
        if (!_unseenLiquid.TryGetValue((x, y), out var lq))
            _unseenLiquid[(x, y)] = lq = UnseenLiquid.Between((cx, cy) => GetCore(cx, cy).Kind, x, y);
        return lq;
    }

    private TileInfo GetCore(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return TileInfo.Unbreakable;
        bool prot = Protection.IsProtected(x, y);
        if (_fairVision && !Touching(x, y) && !Visibility.IsTileVisible(x, y, _screen, _player))
            return new TileInfo(TileKind.Unknown, Protected: prot);

        var tile = Main.tile[x, y];
        if (tile.HasTile && !tile.IsActuated)
        {
            int type = tile.TileType;
            // Locked tiles (vanilla CanKillTile: e.g. the grass under a tree, a block holding up furniture) can't be
            // broken right now: treat them as protected so neither the pathfinder nor explore's digging plans on
            // breaking them (seen in game: explore swung at the grass under a tree root for 15 s).
            if (!prot && !Main.tileAxe[type] && !WorldGen.CanKillTile(x, y)) prot = true;
            // A block the player placed into water to wall it off (explore down): the water is still inside and would
            // pour out if it were mined (checked in the engine), so nothing plans to dig it.
            if (!prot && tile.LiquidAmount > 0 && Tasks.ExploreCavesTask.Memory.IsSealed(new Core.Grid.TilePoint(x, y))) prot = true;
            if (TileClass.IsTree(type)) return new TileInfo(TileKind.Air, 0, prot, 'T', TileClass.Name(type));
            if (Main.tileSolid[type] && TileLoader.IsClosedDoor(type))
                return new TileInfo(TileKind.Solid, PickPower(type, x, y, tile), prot, 'D', TileClass.Name(type),
                    Door: !WorldGen.IsLockedDoor(x, y));

            char glyph = TileClass.IsContainer(type) ? 'C'
                : TileClass.IsStation(type) ? 'W'
                : TileClass.IsMultiTileObject(type) ? 'F'
                : '\0';
            if (glyph != '\0')
            {
                var kind = Main.tileSolidTop[type] ? TileKind.Platform : Main.tileSolid[type] ? TileKind.Solid : TileKind.Air;
                return new TileInfo(kind, PickPower(type, x, y, tile), prot, glyph, TileClass.Name(type));
            }

            // Named, so plans and messages can tell a cactus (an axe cuts it from beside it) from spikes and thorns.
            if (TileID.Sets.TouchDamageImmediate[type] > 0)
            {
                bool thorns = type is TileID.CorruptThorns or TileID.CrimsonThorns or TileID.JungleThorns;
                // A touched thorn breaks (vanilla TouchDamageDestroyTile) for one small hit: passable while that's cheap.
                if (thorns && Core.Gather.HotRisk.ThornsCheap(TileID.Sets.TouchDamageImmediate[type], _player.statDefense,
                        _player.DefenseEffectiveness.Value, _player.statLife))
                    return new TileInfo(TileKind.Air, PickPower(type, x, y, tile), prot, 't', TileClass.Name(type), Thorns: true);
                return new TileInfo(TileKind.Hazard, PickPower(type, x, y, tile), prot, Name: TileClass.Name(type),
                    Cactus: type == TileID.Cactus, Thorns: thorns);
            }
            // Pressure plates trigger wired traps (boulders, darts, explosives): never step on one, never break it
            // (seen in game: "Bot was turned into monster food by Boulder" while exploring caves).
            if (type is TileID.PressurePlates or TileID.WeightedPressurePlate or TileID.ProjectilePressurePad)
                return new TileInfo(TileKind.Hazard, int.MaxValue, true, '^', TileClass.Name(type));
            // A Land Mine blows up under whoever steps on it: never stepped on, never dug.
            if (type == TileID.LandMine)
                return new TileInfo(TileKind.Hazard, int.MaxValue, true, '^', TileClass.Name(type));
            // Explosives (a wired trap's charge): nothing digs it or builds into it.
            if (type == TileID.Explosives)
                return new TileInfo(Main.tileSolid[type] ? TileKind.Solid : TileKind.Air, int.MaxValue, true, 'F', TileClass.Name(type));
            // A boulder is a trap too: it rolls when anything under it goes.
            if (type is TileID.Boulder or TileID.RollingCactus)
                return new TileInfo(TileKind.Solid, int.MaxValue, true, 'F', TileClass.Name(type));

            // Any solid-top tile stands and drops through like a platform (vanilla Collision.TileCollision), e.g. Planter
            // Boxes (tileSolid + tileSolidTop, not in Sets.Platforms): read as air, a row on the town street made every
            // move_to from it fail "stuck at Fall" (engine scenario 170).
            if (TileID.Sets.Platforms[type] || Main.tileSolidTop[type])
                return new TileInfo(TileKind.Platform, PickPower(type, x, y, tile), prot);

            if (Main.tileSolid[type] && !Main.tileSolidTop[type])
            {
                // Shape (vanilla Tile.Slope / IsHalfBlock): world gen slopes most hill and cave edges.
                var slope = (TileSlope)(byte)tile.Slope;
                bool half = tile.IsHalfBlock;
                // Hellstone in the Underworld leaves half a tile of lava when mined (Tasks.TileWorker.ReleasesLava).
                bool lavaSource = type == TileID.Hellstone && !_lavaImmune && y >= Main.UnderworldLayer - 10;
                // Burns on touch without fire-block immunity (Obsidian Skull / Obsidian Skin: fireWalk).
                bool hot = TileID.Sets.TouchDamageHot[type] && !_fireWalk;
                // Sand, Silt, Slush …: falls when what holds it goes, and suffocates a body inside it.
                bool falling = TileID.Sets.Falling[type];
                return TileClass.IsOre(type)
                    ? new TileInfo(TileKind.Solid, PickPower(type, x, y, tile), prot, OreGlyphs.For(type), TileClass.Name(type),
                        Slope: slope, HalfBlock: half, LavaSource: lavaSource, Hot: hot, Falling: falling, Biome: BiomeTiles.Of(type))
                    : new TileInfo(TileKind.Solid, PickPower(type, x, y, tile), prot, Slope: slope, HalfBlock: half, LavaSource: lavaSource, Hot: hot, Falling: falling,
                        Biome: BiomeTiles.Of(type));
            }
            // Non-solid decoration (plants, torches, vines): passable; falls through to the liquid check.
        }

        // Lava burns at any depth: a thin layer left by a mined Hellstone tile (half a tile spreading out) still sets the
        // player on fire when the feet touch it, so any lava counts. Other liquids from half full (swimming, drowning).
        // A lava-immune player (Obsidian Skin) wades through such a film (engine scenario 54: released lava covered the
        // whole corridor floor and left the immune miner nowhere to walk); deep lava stays deadly for everybody.
        if (tile.LiquidAmount >= 128 || (tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Lava && !_lavaImmune)
            || (_breathView && tile.LiquidAmount > 0 && tile.LiquidType is LiquidID.Water or LiquidID.Honey))
        {
            return tile.LiquidType switch
            {
                // (Occupied: the game places nothing into lava, so no walk plans a block or platform there.)
                LiquidID.Lava when _lavaAsAir => new TileInfo(TileKind.Air, Protected: prot, Occupied: true),
                LiquidID.Lava => new TileInfo(TileKind.Lava, Protected: prot),
                LiquidID.Honey => new TileInfo(TileKind.Honey, Protected: prot),
                LiquidID.Shimmer => new TileInfo(TileKind.Hazard, Protected: prot, Name: "shimmer"),
                _ => new TileInfo(TileKind.Water, Protected: prot),
            };
        }
        // A lava film an immune player wades is walkable air, but vanilla places no tile into lava (engine scenario 64:
        // a bridge planned over a sunk pool's thin top row was refused at every attempt and the walk stalled 20 s).
        if (tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Lava) return new TileInfo(TileKind.Air, Protected: prot, Occupied: true);
        // An empty cell with lava right beside it fills as soon as the lava flows: a platform placed there ends up in the
        // lava and burns whoever stands on it (engine scenario 66: a bridge laid into the just-mined crust row of a pool,
        // 72 damage). Nothing is built there; walking past is unaffected.
        if (!_lavaImmune && (LavaAt(x - 1, y) || LavaAt(x + 1, y))) return new TileInfo(TileKind.Air, Protected: prot, Occupied: true);
        // Water/honey under half full: air for moving, but a head in it can't breathe (TileInfo.ThinLiquid): a pool's
        // top cell, water streaming down a hole just mined into a lake's floor.
        if (tile.LiquidAmount > 0 && tile.LiquidType is LiquidID.Water or LiquidID.Honey)
            return new TileInfo(TileKind.Air, Protected: prot, ThinLiquid: true);
        // Plants the map should show (passable air all the same): herbs, also in Planter Boxes ('&', so nothing is
        // placed on an occupied box), and bait plants ('"': cut_plants makes bait from them).
        if (tile.HasTile && !tile.IsActuated)
        {
            if (Finder.HerbName(tile) is { } herb) return new TileInfo(TileKind.Air, Protected: prot, Glyph: '&', Name: herb);
            if (BaitPlants.Of(tile.TileType, tile.TileFrameX, tile.TileFrameY) is { } bait)
                return new TileInfo(TileKind.Air, Protected: prot, Glyph: '"', Name: bait.Name + " (bait plant: cut_plants)");
        }
        return prot ? new TileInfo(TileKind.Air, Protected: true) : TileInfo.Air;
    }

    /// <summary>Lava in a cell this grid may know about (fair vision: seen or touching).</summary>
    private bool LavaAt(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return false;
        if (_fairVision && !Touching(x, y) && !Visibility.IsTileVisible(x, y, _screen, _player)) return false;
        var t = Main.tile[x, y];
        return t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava && !(t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]);
    }

    private int PickPower(int type, int x, int y, Tile tile)
    {
        if (Main.tileHammer[type] || Main.tileAxe[type]) return int.MaxValue; // not breakable by a pickaxe
        var modTile = TileLoader.GetTile(type);
        if (modTile != null) return modTile.MinPick;
        return PickPowerTable.Required(type, x, y, _pick, Main.tileDungeon[type], tile.TileFrameY);
    }
}
