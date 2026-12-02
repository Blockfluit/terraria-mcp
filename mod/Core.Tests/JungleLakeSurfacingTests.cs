using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Tasks;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, fixture jungle_lake_real): a non-swimmer in a deep jungle lake at about (6000,1265) kept its
/// breath at 181-200 of 200 by jumping; the walk out was unreachable and the surfacing reflex paused every task (move_to,
/// explore_caves, place, use_item Magic Mirror) for minutes: its hold limits reset whenever a jump's dip took the breath
/// under 90 %, and each new task started it again (StartWet). Surfacing now hands back on a steady breath, the task then
/// keeps the controls until the breath is really low, and use_item is only interrupted when it nearly runs out.
/// </summary>
public class JungleLakeSurfacingTests
{
    private static ReflexInputs Wet(int breath, bool head = true, bool standing = false, bool startWet = false,
        bool trapped = false, bool urgentOnly = false, bool escaping = false) =>
        new(TaskPhase.Defendable, false, false, 300, 300, 0.5f, false, false, HeadInLiquid: head, Breath: breath,
            BreathMax: 200, StartWet: startWet, Standing: standing, Trapped: trapped, UrgentOnly: urgentOnly, Escaping: escaping);

    /// <summary>The real sawtooth: jumps keep the breath between ~155 and 200, the head in the water most ticks.</summary>
    private static int Saw(int t) => 155 + Math.Abs(t % 90 - 45);

    [Fact]
    public void SteadySawtoothBreath_HandsBack_ThenTheTaskKeepsTheControls()
    {
        var a = new ReflexArbiter();
        Assert.True(a.Tick(Wet(200, startWet: true, trapped: true)).Surface);
        int t = 0;
        while (a.Tick(Wet(Saw(t), head: t % 90 > 20, trapped: true)).Surface && t < 3000) t++;
        Assert.InRange(t, 300, 400);
        Assert.True(a.Relaxed);
        // A new task in the water, trapped, breath 70 %: no take-over (it would only hold the controls again).
        Assert.False(a.Tick(Wet(140, startWet: true, trapped: true)).Surface);
        Assert.False(a.Tick(Wet(135, trapped: true)).Surface);
        // Low: surfacing again.
        Assert.True(a.Tick(Wet(125, trapped: true)).Surface);
    }

    [Fact]
    public void Relaxed_EndsOnceTheHeadIsOutForAWhile()
    {
        var a = new ReflexArbiter();
        a.Tick(Wet(200, startWet: true));
        int t = 0;
        while (a.Tick(Wet(Saw(t), head: t % 90 > 20)).Surface && t < 3000) t++;
        Assert.True(a.Relaxed);
        for (int i = 0; i <= ReflexArbiter.DryResetTicks; i++) a.Tick(Wet(200, head: false, standing: true));
        Assert.False(a.Relaxed);
        Assert.True(a.Tick(Wet(200, startWet: true)).Surface); // a fresh dive into water: StartWet as before
    }

    [Fact]
    public void EscapeWalkRunning_IsNotHandedBackOnASteadyBreath()
    {
        var a = new ReflexArbiter();
        a.Tick(Wet(200, startWet: true));
        for (int t = 0; t < 500; t++) Assert.True(a.Tick(Wet(Saw(t), head: t % 90 > 20, escaping: true)).Surface);
    }

    [Fact]
    public void FallingBreath_KeepsSurfacing()
    {
        var a = new ReflexArbiter();
        a.Tick(Wet(80));
        for (int t = 0; t < 500; t++) Assert.True(a.Tick(Wet(Math.Max(1, 80 - t / 10))).Surface);
    }

    [Fact]
    public void UseItem_IsOnlyInterruptedWhenTheBreathIsNearlyGone()
    {
        var a = new ReflexArbiter();
        Assert.False(a.Tick(Wet(200, startWet: true, urgentOnly: true)).Surface);
        Assert.False(a.Tick(Wet(60, trapped: true, urgentOnly: true)).Surface);
        Assert.True(a.Tick(Wet(20, urgentOnly: true)).Surface);
        // Surfacing already running when the item use starts: it hands over.
        var b = new ReflexArbiter();
        Assert.True(b.Tick(Wet(60)).Surface);
        var d = b.Tick(Wet(60, urgentOnly: true));
        Assert.False(d.Surface);
        Assert.True(d.SurfaceEnded);
    }

    [Fact]
    public void Idle_NeverHandsBackOrRelaxes()
    {
        // Engine 39-surfacing-lake-floor-pocket-nobuild: idle on a lake floor with nothing to build, the reflex is the
        // only thing steering; handing back to nobody let the body sink until it was too late.
        var a = new ReflexArbiter();
        a.Tick(Wet(200, startWet: true, trapped: true) with { NoTask = true });
        for (int t = 0; t < 1000; t++)
            Assert.True(a.Tick(Wet(Saw(t), head: t % 90 > 20, trapped: true) with { NoTask = true }).Surface);
    }
}
