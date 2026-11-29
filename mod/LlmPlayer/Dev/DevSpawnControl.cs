using Terraria;
using Terraria.ModLoader;

namespace LlmPlayer.Dev;

/// <summary>
/// dev_setup <c>no_spawns</c> (TEST instances only: only dev_setup, gated by <see cref="FastDevSystem.Require"/>, sets
/// it; entering a world clears it): no natural enemy spawns (and no slime rain), so a scenario about terrain (mining beside lava in the
/// Underworld) isn't decided by a Bone Serpent that happened to spawn. Summons and dev_setup <c>spawn</c> still work.
/// </summary>
public sealed class DevSpawnControl : GlobalNPC
{
    public static bool NoSpawns { get; set; }

    public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
    {
        if (NoSpawns) maxSpawns = 0;
    }
}

/// <summary>Clears <see cref="DevSpawnControl.NoSpawns"/> on entering a world.</summary>
public sealed class DevSpawnControlPlayer : ModPlayer
{
    public override void OnEnterWorld() => DevSpawnControl.NoSpawns = false;

    /// <summary>A slime rain spawns outside the spawn limits (seen in engine bench 99-rim-edge-attackers-bench: Blue and
    /// Purple Slimes dropped into a no_spawns scene and took part in the fight): ended while no_spawns is on.</summary>
    public override void PostUpdate()
    {
        if (DevSpawnControl.NoSpawns && Main.slimeRain && Player.whoAmI == Main.myPlayer) Main.StopSlimeRain(false);
    }
}
