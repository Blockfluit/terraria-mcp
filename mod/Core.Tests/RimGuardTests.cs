using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class RimGuardTests
{
    private const int Floor = 10, SafeFall = 20;

    /// <summary>Flat ground (top row <see cref="Floor"/>) 60 wide, 60 deep, with a chasm at columns
    /// <paramref name="c0"/>..<paramref name="c1"/> open to the bottom (an unbreakable floor 49 rows down: fatal).</summary>
    private static ArrayTileGrid Chasm(int c0 = 30, int c1 = 36, char chasmFill = '.')
    {
        var t = new TileInfo[60, 60];
        for (int x = 0; x < 60; x++)
            for (int y = 0; y < 60; y++)
            {
                bool inChasm = x >= c0 && x <= c1;
                t[x, y] = y < Floor ? TileInfo.Air
                    : inChasm ? (chasmFill == '?' ? new TileInfo(TileKind.Unknown) : chasmFill == '~' && y >= Floor + 3 ? new TileInfo(TileKind.Water) : TileInfo.Air)
                    : new TileInfo(TileKind.Solid);
            }
        return new ArrayTileGrid(0, 0, t);
    }

    private static TilePoint Stand(int x) => new(x, Floor - 1);

    [Fact]
    public void EdgeDistance_CountsFloorTilesToTheChasm()
    {
        var g = Chasm();
        Assert.Equal(0, RimGuard.EdgeDistance(g, Stand(28), 1, SafeFall));   // body 28..29, chasm at 30
        Assert.Equal(3, RimGuard.EdgeDistance(g, Stand(25), 1, SafeFall));   // floor 27, 28, 29
        Assert.Equal(int.MaxValue, RimGuard.EdgeDistance(g, Stand(25), -1, SafeFall));
        Assert.Equal(2, RimGuard.EdgeDistance(g, Stand(39), -1, SafeFall)); // floor 38, 37 on the far side
    }

    [Fact]
    public void EdgeDistance_DarkChasmIsFatal_WaterIsNot_OneWideHoleIsNot()
    {
        Assert.Equal(1, RimGuard.EdgeDistance(Chasm(chasmFill: '?'), Stand(27), 1, SafeFall));
        Assert.Equal(int.MaxValue, RimGuard.EdgeDistance(Chasm(chasmFill: '~'), Stand(27), 1, SafeFall));
        Assert.Equal(int.MaxValue, RimGuard.EdgeDistance(Chasm(30, 30), Stand(27), 1, SafeFall));
        // A shallow pit (safe fall) is not a fatal drop either.
        Assert.Equal(int.MaxValue, RimGuard.EdgeDistance(Chasm(30, 36), Stand(27), 1, safeFall: 60));
    }

    [Fact]
    public void EdgeDistance_WallStopsTheScan()
    {
        var g = Chasm();
        for (int y = Floor - 3; y < Floor; y++) g.Set(29, y, new TileInfo(TileKind.Solid));
        Assert.Equal(int.MaxValue, RimGuard.EdgeDistance(g, Stand(25), 1, SafeFall));
    }

    [Fact]
    public void BackOff_WalksAwayFromTheNearerEdge_AndStopsMidStrip()
    {
        Assert.Equal(-1, RimGuard.BackOffDir(int.MaxValue, 1));
        Assert.Equal(1, RimGuard.BackOffDir(0, int.MaxValue));
        Assert.Equal(0, RimGuard.BackOffDir(5, int.MaxValue));
        Assert.Equal(0, RimGuard.BackOffDir(3, 4)); // a narrow strip: stay in the middle
        Assert.Equal(1, RimGuard.BackOffDir(1, 4));
    }

    [Fact]
    public void Dodge_NeverTowardACloseEdge()
    {
        Assert.False(RimGuard.DodgeAllowed(1, int.MaxValue, 3));
        Assert.False(RimGuard.DodgeAllowed(1, int.MaxValue, RimGuard.SafeTiles)); // a dodge would end too close
        Assert.True(RimGuard.DodgeAllowed(1, int.MaxValue, RimGuard.DodgeRoomTiles));
        Assert.True(RimGuard.DodgeAllowed(-1, int.MaxValue, 3));
        Assert.True(RimGuard.DodgeAllowed(0, 0, 0));
    }

    /// <summary>Vanilla knockback: 4.5 px/tick away from the attacker, 3.5 px/tick up.</summary>
    private static PlayerKinematics KnockedRight(float feetLeftX) =>
        new(feetLeftX + PlayerPhysics.CenterOffset, Floor - 1, 4.5f / 16f, -3.5f / 16f, false);

    [Fact]
    public void Fly_UnbrakedKnockbackOneTileFromTheRim_FallsIn()
    {
        var g = Chasm();
        // Body 27..28, one floor tile (29) to the rim: drifting 4 tiles lands in the chasm.
        Assert.Null(RimGuard.Fly(g, KnockedRight(27), PlayerPhysics.Vanilla, 0, SafeFall, Floor - 1));
        Assert.NotNull(RimGuard.Fly(g, KnockedRight(27), PlayerPhysics.Vanilla, -1, SafeFall, Floor - 1));
    }

    [Fact]
    public void Recover_BrakesAgainstKnockbackTowardTheChasm()
    {
        var g = Chasm();
        Assert.Equal(-1, RimGuard.Recover(g, KnockedRight(27), PlayerPhysics.Vanilla, SafeFall, Floor - 1));
    }

    [Fact]
    public void Recover_DoesNothingFarFromAnyEdge_OrOnTheGround()
    {
        var g = Chasm();
        Assert.Null(RimGuard.Recover(g, KnockedRight(10), PlayerPhysics.Vanilla, SafeFall, Floor - 1));
        Assert.Null(RimGuard.Recover(g, new PlayerKinematics(27.375f, Floor - 1, 0.2f, 0f, true), PlayerPhysics.Vanilla,
            SafeFall, Floor - 1));
    }

    [Fact]
    public void Fly_KnockbackFiveTilesFromTheRim_LandsOnTheFloor()
    {
        // SafeTiles is enough even without braking.
        var g = Chasm();
        int x = 30 - 2 - RimGuard.SafeTiles; // body x..x+1, then SafeTiles floor tiles, then the chasm
        Assert.Equal(RimGuard.SafeTiles, RimGuard.EdgeDistance(g, Stand(x), 1, SafeFall));
        Assert.NotNull(RimGuard.Fly(g, KnockedRight(x), PlayerPhysics.Vanilla, 0, SafeFall, Floor - 1));
        Assert.NotNull(RimGuard.Fly(g, KnockedRight(x), PlayerPhysics.Vanilla, 1, SafeFall, Floor - 1));
    }

    [Fact]
    public void Recover_AfterAHit_BrakesWhenTheRideWouldLandOnTheRim()
    {
        // Five floor tiles to the chasm: riding the knockback out lands alive but right at the edge.
        var g = Chasm();
        int x = 30 - 2 - RimGuard.SafeTiles;
        Assert.Null(RimGuard.Recover(g, KnockedRight(x), PlayerPhysics.Vanilla, SafeFall, Floor - 1));
        Assert.Equal(-1, RimGuard.Recover(g, KnockedRight(x), PlayerPhysics.Vanilla, SafeFall, Floor - 1, keepOffRim: true));
        // Far from any edge there is nothing to keep off.
        Assert.Null(RimGuard.Recover(g, KnockedRight(10), PlayerPhysics.Vanilla, SafeFall, Floor - 1, keepOffRim: true));
    }
}
