using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Tasks;

/// <summary>
/// The gun or bow a walk shoots a column of cobwebs clear with (<see cref="Core.Nav.ControlIntent.ShootWeb"/>): a
/// bullet or arrow cuts every web on its line (engine: one Musket Ball cleared a 2-wide shaft's column through two web
/// clumps), where a pickaxe breaks one per use and the swing's arc never reaches below the feet. Only cheap ammo
/// (<see cref="MaxAmmoValue"/>), never reserved ammo (<see cref="AmmoReserve"/>), and only with
/// <see cref="MinAmmo"/> or more of it carried, so a boss's supply is never spent on webs.
/// </summary>
public static class WebGun
{
    /// <summary>Most an ammo item may cost (copper, vanilla value): Musket Ball, Wooden / Flaming Arrow …</summary>
    public const int MaxAmmoValue = 50;
    /// <summary>Least ammo of the weapon's kind carried.</summary>
    public const int MinAmmo = 30;

    private static int _cacheTick = -1000, _cacheSlot = -1;

    /// <summary>The inventory slot of the fastest eligible weapon, or -1 (cached for 30 ticks).</summary>
    public static int Slot(Player p)
    {
        if (Main.GameUpdateCount - (uint)_cacheTick < 30 && _cacheTick >= 0) return Valid(p, _cacheSlot) ? _cacheSlot : -1;
        _cacheTick = (int)Main.GameUpdateCount;
        _cacheSlot = -1;
        int bestTime = int.MaxValue;
        for (int i = 0; i < 50; i++)
        {
            if (!Valid(p, i)) continue;
            int t = p.inventory[i].useTime;
            if (t < bestTime) (bestTime, _cacheSlot) = (t, i);
        }
        return _cacheSlot;
    }

    private static bool Valid(Player p, int i)
    {
        if (i < 0 || i >= 50) return false;
        var it = p.inventory[i];
        if (it == null || it.IsAir || it.channel || it.mana > 0) return false;
        if (it.useAmmo != AmmoID.Bullet && it.useAmmo != AmmoID.Arrow) return false;
        if (!it.DamageType.CountsAsClass(DamageClass.Ranged)) return false;
        var ammo = p.ChooseAmmo(it);
        if (ammo == null || ammo.IsAir || ammo.value > MaxAmmoValue || AmmoReserve.Types.Contains(ammo.type)) return false;
        int n = 0;
        for (int k = 0; k < 58; k++)
            if (p.inventory[k] is { IsAir: false } a && a.type == ammo.type) n += a.stack;
        return n >= MinAmmo;
    }

    /// <summary>A critter (never attacked) near the shot's line from the player down past the aim tile.</summary>
    public static bool CritterOnLine(Player p, Core.Grid.TilePoint aim)
    {
        var from = p.Center;
        var to = new Vector2(aim.X * 16 + 8, aim.Y * 16 + 8);
        float x0 = MathF.Min(from.X, to.X) - 48, x1 = MathF.Max(from.X, to.X) + 48;
        float y0 = MathF.Min(from.Y, to.Y) - 48, y1 = MathF.Max(from.Y, to.Y) + 16 * 20;
        foreach (var n in Main.ActiveNPCs)
        {
            if (!(n.CountsAsACritter || n.townNPC || NPCID.Sets.CountsAsCritter[n.type])) continue;
            if (n.Center.X >= x0 && n.Center.X <= x1 && n.Center.Y >= y0 && n.Center.Y <= y1) return true;
        }
        return false;
    }
}
