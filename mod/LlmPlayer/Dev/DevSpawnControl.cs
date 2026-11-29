using Terraria;
using Terraria.ModLoader;

namespace LlmPlayer.Dev;

/// <summary>
/// dev_setup <c>no_spawns</c> (TEST instances only: only dev_setup, gated by <see cref="FastDevSystem.Require"/>, sets
/// it; entering a world clears it): no natural enemy spawns, so a scenario about terrain (mining beside lava in the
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
}
