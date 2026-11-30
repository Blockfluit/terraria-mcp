using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Auto-defend's target order among the Underworld's hostiles (hellmobs benchmarks): a Fire Imp is a caster
/// (a hit stops its Burning Sphere volley until its next teleport), so it comes before a Demon and a diving Hellbat.</summary>
public class HellmobsPriorityTests
{
    [Fact]
    public void FireImp_AsACaster_ComesBeforeADemonAndADivingHellbat()
    {
        float imp = ThreatRules.Priority(25f, 0f, shooter: true, caster: true);
        float demon = ThreatRules.Priority(15f, 0f, shooter: true);
        float hellbat = ThreatRules.Priority(8f, 0.3f);
        Assert.True(imp < demon, $"imp {imp} demon {demon}");
        Assert.True(imp < hellbat, $"imp {imp} hellbat {hellbat}");
    }

    [Fact]
    public void AHellbatOnThePlayer_StillBeatsAFarImp()
    {
        // The one hitting the player takes over (AttackerPriorityTiles) when it is right there.
        float imp = ThreatRules.Priority(30f, 0f, shooter: true, caster: true);
        float hellbat = ThreatRules.Priority(1f, 0.2f) - ThreatRules.AttackerPriorityTiles;
        Assert.True(hellbat < imp, $"imp {imp} hellbat {hellbat}");
    }
}
