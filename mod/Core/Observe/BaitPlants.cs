namespace LlmPlayer.Core.Observe;

/// <summary>
/// Tiles that release a bait critter when cut (vanilla 1.4.4 <c>WorldGen.KillTile_DropBait</c>): grass plants (Grasshopper,
/// Worm), jungle plants (Grubby) and some small rubble piles (Worm). <see cref="OneIn"/> is the best per-cut chance.
/// Mushrooms (grass style 8) are left out: they are a harvest, not bait plants.
/// </summary>
public static class BaitPlants
{
    public const int Grass = 3, TallGrass = 73, JunglePlant = 61, TallJunglePlant = 74, BigJunglePlant = 233,
        SmallPile = 185, LargePile = 186, LargePile2 = 187;

    /// <summary>The plant's name and the 1-in-N chance of its likeliest critter, or null if cutting it releases none.</summary>
    public static (string Name, int OneIn)? Of(int type, int frameX, int frameY) => type switch
    {
        Grass when frameX != 144 => ("Grass", 100),            // Grasshopper 1/100, Worm 1/400
        TallGrass => ("Tall Grass", 50),                       // Grasshopper 1/50, Worm 1/200
        JunglePlant when frameX != 144 => ("Jungle Plant", 80), // Grubby (frameX 144: the Jungle Spore plant)
        TallJunglePlant => ("Tall Jungle Plant", 40),
        BigJunglePlant => ("Big Jungle Plant", 10),
        SmallPile when (frameY == 0 && frameX < 214) || (frameY == 18 && (frameX < 214 || frameX >= 1368)) => ("Rubble", 6),
        LargePile when frameX >= 378 && frameX <= 700 => ("Rubble", 6),
        LargePile2 when (frameX >= 756 && frameX <= 916) || frameX <= 322 => ("Rubble", 6),
        _ => null,
    };

    /// <summary>Glowing Mushroom (71), the surface Mushroom (grass frameX 144), Jungle Spores (jungle plant frameX 144) and
    /// herbs (82-84): a harvest a swing cuts too. cut_plants keeps <see cref="HarvestGap"/> tiles off them (engine 276:
    /// swings at jungle plants beside a glowing mushroom patch put the mushrooms in the pack).</summary>
    public static bool IsHarvest(int type, int frameX) =>
        type is 71 or 82 or 83 or 84 || (type is Grass or JunglePlant && frameX == 144);

    public const int HarvestGap = 3;

    /// <summary>
    /// find bait_plant: bait plants grouped into patches (20 tiles across, 10 down), one candidate per patch at its tile
    /// nearest (ox,oy), named "12 bait plants x 100-119 (Tall Grass 8, Grass 4)": where to send cut_plants.
    /// </summary>
    public static List<FindCandidate> Patches(IEnumerable<(int X, int Y, string Name)> plants, int ox, int oy)
    {
        var list = new List<FindCandidate>();
        foreach (var g in plants.GroupBy(p => (Floor(p.X, 20), Floor(p.Y, 10))))
        {
            var near = g.OrderBy(p => (long)(p.X - ox) * (p.X - ox) + (long)(p.Y - oy) * (p.Y - oy)).First();
            string kinds = string.Join(", ", g.GroupBy(p => p.Name).OrderByDescending(k => k.Count()).Select(k => $"{k.Key} {k.Count()}"));
            list.Add(new FindCandidate($"{g.Count()} bait plants x {g.Min(p => p.X)}-{g.Max(p => p.X)} ({kinds})", near.X, near.Y));
        }
        return list;
    }

    private static int Floor(int v, int size) => (int)Math.Floor(v / (double)size);
}
