using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

public enum MoveKind { Walk, StepUp, Jump, Fall, DropThrough, Swim, Dig, BuildPlatform, OpenDoor, CloseDoor, BuildDown, RopeDown, Climb, Hook, HookHang }

/// <summary>One step of a path. Pos is the standing position (feet-left tile) after the step.
/// WorkTile is the tile to dig (Dig), place a platform on (BuildPlatform, BuildDown) or the door tile to open/close
/// (OpenDoor/CloseDoor: Pos = the previous position, the player stands still and interacts).
/// RopeDown: WorkTile = (rope column, landing feet row): hang a rope there and climb down it to Pos.
/// Climb: WorkTile = (hanging body column, hang feet row): grab the rope hanging there (<see cref="RopeRide.RopeColumn"/>),
/// ride it up or down to the hang row and get off onto Pos (<see cref="RopeRide"/>).
/// Hook / HookHang (<see cref="HookRide"/>): WorkTile = the tile the grappling hook latches, Aim = the tile it is
/// thrown at (the hook catches the first tile its flight touches: along a wall's face that is a row or two short of
/// the aim, <see cref="HookSim.Shoot"/>); the pull brings the body beside the latched tile. Hook: jump off the hook onto the stand Pos. HookHang: stay hanging; Pos is the hanging
/// body's tile (<see cref="HookSim.HangTile"/>, nothing under it), the next step hooks on or lets go (a Fall).</summary>
public readonly record struct PathStep(TilePoint Pos, MoveKind Kind, TilePoint? WorkTile = null, TilePoint? Aim = null);

/// <param name="OpenDoors">Walk through closed doors, opening them on the way (an OpenDoor step before the Walk).</param>
/// <param name="CloseDoorsBehind">Close each door the path opened once the body is past it (best effort: a
/// CloseDoor step; the follower gives up on it if the door won't close).</param>
/// <param name="DigToGoal">A goal inside diggable rock is kept (the path digs the body out) instead of snapping to
/// the nearest open cell. For reaching a tile to mine when no open spot is in reach; needs AllowDig.</param>
/// <param name="BestEffort">When the goal can't be reached, return a path to the reached spot closest to it (if
/// that is closer than the start) instead of failing; ResolvedGoal is that spot. Used for goals beyond the planning
/// window.</param>
/// <param name="GoalSet">When set, the search ends at the first of these standing positions it reaches (its ResolvedGoal
/// is that position) and nowhere else: the goal and GoalTolerance only steer it, and a goal the body can't occupy is no
/// failure. For "anywhere within talk range of an NPC" (TalkStands). Partial plans to intermediate targets
/// (PlanJob) drop it.</param>
/// <param name="EndSubmergedOk">A <see cref="GoalSet"/> member may end the path with the head under water, standing on
/// the bottom (not afloat): for grabbing an item lying under water, where the caller walks back out right after. Without
/// it a non-swimmer's path never ends with the head under (it would be left there to drown).</param>
/// <param name="NoWork">Tiles the plan may not dig or cut (they stay solid / hazards): ones a swing was seen to do
/// nothing to this walk (out of the real reach, or harder than they looked), so the next plan finds another way.</param>
/// <param name="AvoidMoves">Moves (node → node) that failed while being followed this walk (<see cref="FailedMoves"/>):
/// extra cost each, never planned when infinite.</param>
/// <param name="AvoidStands">Stands that failed moves kept ending at (<see cref="FailedMoves"/>): extra cost of any move
/// into them, never when infinite.</param>
/// <param name="AllowHook">Plan grappling-hook moves when the profile has a hook (<see cref="MovementProfile.Hook"/>).</param>
/// <param name="StartHook">The start hangs on a hook latched to this tile (a replan in mid-climb), with its hitbox's
/// top-left at (<paramref name="StartLeftPx"/>, <paramref name="StartTopPx"/>) px: the plan may hook on from there, or
/// let go where the fall is safe.</param>
/// <param name="AvoidLatches">Tiles a hook move latching them failed this walk (<see cref="FailedMoves"/>): no hook move
/// latches them again.</param>
/// <param name="DigPenalty">Multiplies the cost of digging a tile (>= 1): walks that would rather go around, e.g.
/// explore_caves' legs (a tile takes ~10x as long to dig as to walk; at 1 its walks spent ~45% of the time digging).</param>
/// <param name="DigUnknown">Unknown tiles count as rock the pickaxe can dig (and stand on): the worst case for cost, and
/// the one every unseen tile can be handled as (a dug tile that turns out open is skipped by the follower, and plans
/// crossing Unknown are redone as tiles come into view). Only the fallback when the known tiles hold no route
/// (<see cref="Pathfinder.FindPathOrDigUnknown"/>): unseen tiles otherwise count as open air nothing stands on, which
/// can't be climbed through (no platform into an unseen cell, nothing to stand on to dig from). Needs AllowDig.</param>
public sealed record PathOptions(
    bool AllowDig = true,
    bool AllowBuild = true,
    int MaxNodes = 20000,
    int GoalTolerance = 1,
    bool OpenDoors = true,
    bool CloseDoorsBehind = true,
    bool DigToGoal = false,
    bool BestEffort = false,
    IReadOnlySet<TilePoint>? GoalSet = null,
    bool EndSubmergedOk = false,
    IReadOnlySet<TilePoint>? NoWork = null,
    bool DigUnknown = false,
    IReadOnlyDictionary<(TilePoint From, TilePoint To), float>? AvoidMoves = null,
    IReadOnlyDictionary<TilePoint, float>? AvoidStands = null,
    bool AllowHook = true,
    TilePoint? StartHook = null,
    IReadOnlySet<TilePoint>? AvoidLatches = null,
    float StartLeftPx = 0f,
    float StartTopPx = 0f,
    IReadOnlyList<TileRect>? NoBuild = null,
    float DigPenalty = 1f);

/// <summary>A tile rectangle (inclusive). <see cref="PathOptions.NoBuild"/>: no platform or block is ever placed in
/// one (a hellevator column: whatever is left inside it stops every later fall).</summary>
public readonly record struct TileRect(int X0, int Y0, int X1, int Y1)
{
    public bool Contains(int x, int y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
}

/// <param name="ResolvedGoal">Where the search actually aimed: the requested goal, or the nearest standable cell
/// when the requested one wasn't (snapped up to <see cref="Pathfinder.GoalSearchRadius"/> tiles). A successful
/// path ends within <see cref="PathOptions.GoalTolerance"/> of this, not necessarily of the requested goal.
/// Null on failure.</param>
public sealed record PathResult(
    bool Success,
    IReadOnlyList<PathStep> Steps,
    string? FailureReason,
    int NodesExpanded,
    TilePoint? ResolvedGoal = null)
{
    /// <summary>The search classified Unknown tiles (a failure there may have a route through unseen ground:
    /// <see cref="Pathfinder.ShouldDigUnknown"/>).</summary>
    public bool SawUnknown { get; init; }

    /// <summary>Moves the search dropped because they would stay under water/honey longer than breath allows.</summary>
    public int BreathCuts { get; init; }

    /// <summary>Block placements the search dropped because they would seal a water/honey surface
    /// (<see cref="MovementProfile.SealLiquid"/>).</summary>
    public int SealCuts { get; init; }

    /// <summary>Success: the most path steps in a row with the head under water/honey (honey counts twice).</summary>
    public int MaxSubmergedRun { get; init; }

    /// <summary>Failure: the shortest dive (submerged steps in a row) a route would have needed, 0 = none found or
    /// not about breath (<see cref="Pathfinder.FindPath"/>).</summary>
    public int Underwater { get; init; }
}
