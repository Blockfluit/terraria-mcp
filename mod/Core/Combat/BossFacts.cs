namespace LlmPlayer.Core.Combat;

/// <summary>Static strategy facts about one boss (Classic/normal mode, Terraria 1.4.4), for get_boss_info.</summary>
public sealed record BossFact(
    string Key, string Name, string Summon, string Recipe, string SummonWhen, string NaturalSpawn, string Leaves,
    string Stats, string[] Tips);

/// <summary>
/// The bosses get_boss_info knows about: Eye of Cthulhu, King Slime, Skeletron, Queen Bee, the Wall of Flesh, the Destroyer, the Twins, Skeletron Prime and Plantera, Golem, the Lunatic Cultist, the Celestial Pillars and Moon Lord. Short, factual, normal mode; the
/// world's defeated flags are added by the game side. Keep entries to what the vanilla game does, not guesses.
/// </summary>
public static class BossFacts
{
    public static readonly BossFact EyeOfCthulhu = new(
        Key: "eye_of_cthulhu",
        Name: "Eye of Cthulhu",
        Summon: "Suspicious Looking Eye (consumed on use)",
        Recipe: "6 Lens at a Demon Altar or Crimson Altar (Lens drop from Demon Eyes at night)",
        SummonWhen: "night only; nothing happens if used during the day",
        NaturalSpawn: "at nightfall, 1 in 3 chance if not yet defeated, a player has at least 200 max life and more "
            + "than 10 defense, and enough town NPCs live in the world (\"You feel an evil presence watching you...\")",
        Leaves: "flies away (despawns, no loot) at dawn, or if every player is dead or far away",
        Stats: "2800 life, 12 defense, contact 15; below 50% life it transforms (mouth form): contact 23, 0 defense, "
            + "dashes more often and faster. Summons Servants of Cthulhu (8 life, contact 12) that home in. Flies "
            + "through blocks.",
        Tips: new[]
        {
            "Fight on a wide arena: 2-3 rows of platforms 60-100 tiles long, ~5 tiles apart (build_platforms rows/spacing), with nothing to trip over.",
            "Ranged weapons work best (a bow with plenty of arrows); attack kites across the arena and dodges the dashes.",
            "Bring Lesser Healing Potions and raise the quick-heal threshold for the fight (attack heal_below, e.g. 0.5).",
            "Summon it right after dusk so the whole night is available; it leaves at 4:30 AM.",
            "Drops Demonite or Crimtane Ore and Corrupt/Crimson Seeds (Unholy Arrows in the Corruption).",
        });

    public static readonly BossFact KingSlime = new(
        Key: "king_slime",
        Name: "King Slime",
        Summon: "Slime Crown (consumed on use)",
        Recipe: "20 Gel + 1 Gold Crown (or Platinum Crown) at a Demon Altar or Crimson Altar",
        SummonWhen: "any time of day",
        NaturalSpawn: "rarely on the surface in the outer thirds of the world, or during a Slime Rain after enough "
            + "slimes are killed",
        Leaves: "despawns if every player is dead or far away",
        Stats: "2000 life, 10 defense, contact 40; jumps at the player, teleports when it can't reach you, and "
            + "releases Blue Slimes when hit. Shrinks as it loses life.",
        Tips: new[]
        {
            "A wide flat open area (80+ tiles, nothing to trip over): it hops toward you faster than you run (small, small, medium, big jumps), so run under it while it is high in the air rather than into a corner; attack does this itself.",
            "Platforms help little: its big jump reaches ~17 tiles up.",
            "Any weapon works; ranged lets you keep away from its jumps.",
            "Drops a Solidifier, often a Slime Hook, Slime Gun, Slimy Saddle or Ninja armor piece.",
        });

    public static readonly BossFact Skeletron = new(
        Key: "skeletron",
        Name: "Skeletron",
        Summon: "talk to the Old Man at the Dungeon entrance at night and press Curse (talk_to_npc name \"Old Man\" "
            + "option \"curse\"); it spawns at once. After its first defeat only a Clothier Voodoo Doll summons it",
        Recipe: "none (no summon item before the first kill)",
        SummonWhen: "night only (7:30 PM - 4:30 AM), once per night: the Old Man won't offer Curse again until the next day",
        NaturalSpawn: "never",
        Leaves: "never by itself: at dawn (4:30 AM) it enrages (permanent spin, 9999 damage and defense, kills on "
            + "touch), so summon right after dusk. Despawns if every player is dead or far away",
        Stats: "Head 4400 life, 10 defense, contact 32 (seen ~25-31 per hit through 17 defense); Hands 600 life, 14 "
            + "defense, contact 20 (~12-18 per hit), both fly through blocks. Every ~13.3 s the head spins for ~6.7 s: "
            + "defense 0, chases you at only ~5.6 tiles/s (you run ~9). Right after a spin it flies back up over you from "
            + "floor level at up to ~20 tiles/s: the hardest hits, deadly at an arena end. In Classic killing the hands "
            + "doesn't lower the head's defense, but removes their swipes. Inside the Dungeon before its defeat, "
            + "Dungeon Guardians kill instantly: fight it outside on the surface",
        Tips: new[]
        {
            "Arena: flat ground or one platform row at least 100 tiles long (120+ is better) next to the Dungeon entrance, nothing to trip over, no walls inside; the ends must be solid ground or blocks (a sky bridge you can be knocked off kills by fall damage).",
            "Benchmarked (160 life, 9+8 defense, 27 Lesser Healing Potions): attack target \"boss\", weapon Musket + Musket Ball, strategy auto (default), target_part \"hands_first\", heal_below 0.5, retreat_below 0, arena {x1,x2} = the arena's ends. auto waits near a quarter point of the arena while the head hovers and runs to the far side while it spins, so a spin never ends at an arena end.",
            "Engine results with those params: Musket 15 kills in 16 fights (~85 s each), Platinum Bow + Jester's Arrows 10 in 10 (~2 min). Shooting only the head was faster but died in about half the fights; strategy hold died at the second spin every time.",
            "Drink an Ironskin Potion (+8 defense) before cursing; Regeneration and Swiftness help too.",
            "Never fight it inside the Dungeon (Dungeon Guardian) or at day.",
            "Drops (Classic): 5-15 Healing Potions, often Skeletron Hand / Book of Skulls / Skeletron Mask; opens the Dungeon (Old Man becomes the Clothier, Water Bolt, Muramasa, Cobalt Shield, Golden Keys).",
        });

    public static readonly BossFact QueenBee = new(
        Key: "queen_bee",
        Name: "Queen Bee",
        Summon: "Abeemination (consumed on use), or break a Bee Larva inside a Bee Hive in the Underground Jungle",
        Recipe: "5 Honey Block + 1 Stinger + 5 Hive + 1 Bottled Honey, by hand (no station). Hive: mine Hive blocks "
            + "(any pickaxe; about 2 in 3 drop a Hive, and mining them releases honey). Honey Block: no recipe from "
            + "liquids; it forms where honey meets water, 1-2 per bucket: dig a 2-wide, 3-deep pit in dry floor, pour a "
            + "Honey Bucket into it, then a Water Bucket on top, mine the blocks at the pit bottom (drops land dry; blocks "
            + "made on a honey pool's surface drop into the honey and sink out of reach), repeat. Empty Bucket: 2 Iron/Lead "
            + "Bars at an Anvil; use_item it aimed at honey or water (within reach) to fill it, then aimed at an empty tile "
            + "to pour. Natural Honey Blocks near hives: find block 'Honey Block'. Bottled Honey: craft with a Bottle "
            + "while within ~4 tiles of honey (Bottle: Glass at a Furnace). Stinger: Hornets (Underground Jungle)",
        SummonWhen: "any time, but only while in the Jungle (surface or underground)",
        NaturalSpawn: "never on her own; only the Larva or the Abeemination",
        Leaves: "never despawns because you are far away (she follows you, even across the map); only if every player dies",
        Stats: "3400 life, 8 defense, contact 30, stingers 22 (1 in 3 poisons for 10 s). Charges horizontally 3 times "
            + "(always first): lines up level with you, then crosses the whole screen at ~0.75 tiles/tick, far faster "
            + "than you run. Then hovers above you firing stingers that fall slightly, or spawns Bees. Flies through "
            + "blocks. ENRAGED outside the Underground Jungle (above the surface layer, or not in the jungle): much faster "
            + "stingers and more aggressive movement.",
        Tips: new[]
        {
            "Fight in the UNDERGROUND Jungle (below the surface layer, jungle blocks around you: get_state biome must say jungle at the fight spot; a room dug in plain mud reads caverns and enrages her, attack progress then says ENRAGED). The whole arena must count: check_biome x1 x2 before summoning, stand at each end and read jungleTiles (140+ needed: Jungle Grass, jungle plants, vines, Hive, Lihzahrd Brick in a 169 x 124 box, not Mud); short ends get Jungle Grass Seeds on exposed Mud (plant). In engine tests the same 160-life character died every time within ~25-50 s on the surface (sky or surface jungle: enraged) and won every time underground.",
            "Arena: a room at least ~90 tiles WIDE (60-wide rooms: 18 deaths in 24 fights; 90-wide: no deaths in ~50), 24+ tall, lit by torches every ~6 tiles (fair vision sees nothing in the dark), a flat floor without holes; 2 extra platform rows 5 apart cut the damage taken a bit more.",
            "attack: target \"boss\", weapon Platinum Bow (or any bow), ammo Jester's Arrow (Unholy is as good; Flaming Arrows or a Musket with Musket Balls also won 3/3 for a 300-life character, Wooden Arrows only slowly), strategy hold, heal_below 0.5, retreat_below 0, arena = the room's columns; killed her in ~2-2.5 min taking ~90-155 damage. kite keep_distance 12 is as safe, a bit slower. Leave kill_minions off (it only slowed the kill) and dodge_projectiles on (off: ~2x the damage).",
            "Summon flow (engine-tested): explore_caves stop_on [\"larva\"] / find valuable 'Larva' and find liquid 'Honey' at the hive; craft the Abeemination (Recipe), then dig the room beside the hive with mine_area slices of 8x24 (one call each; tiles behind the lit face are mined as they come into view), place torches every ~6 tiles, use_item Abeemination standing in the room. Or, if a Larva touches the dug room, drink the potions, break it with collect allow_boss_summon, then move_to the room's middle before attack (fighting from the end wall cost a death). A 12-tall room lost every fight (no kills in 6, 1 death): dig the full 24.",
            "Stand ON the open room floor with free air above (never in a nook, under the hive or below the platform floor): instance 0 lost twice from a low nook at the lake edge (Queen contact 286 of 421 damage: her level charges can't be jumped under a low ceiling; attack progress now starts with CRAMPED there and a recent event says so). Engine, the 400-life / 18-defense character without any buff potion, 5 runs per variant: a 4-tall pocket 3 deaths in 10 (~490 damage, 2 potions, Queen contact 13-26 hits a run); the open 90x24 room beside it (east end, middle, solid or platform floor, with or without 2 platform rows) no death in 40 hold runs (10 more after the fix below). Call attack target \"boss\" AT ONCE after use_item Abeemination (it takes her while she is still off screen and waits; the real fights took their first hits waiting for her to show up), and stand on an unbroken floor: progress starting with HOLES means a dodge can end in the pit / water under a gap in the floor (attempt 2 died that way): fill the gaps (build_platforms) or move.",
            "Best loadout for that character (same runs, no potions drunk): Platinum Bow + Hellfire Arrow, hold: ~100-110 s, 50-115 damage, 0 potions (the blast kills her Bees) but 155-175 arrows a kill: with only 200 it ran out once in 20 runs at 4% left (attack then ends, named ammo never switches by itself): start attack again at once with the Musket. Musket + Musket Ball, hold: 20/20 kills, ~105-115 s, 180-260 damage, 0-0.4 potions, ~145 balls. kite 12 was twice as slow (Musket: ~450 damage, and it ran into the non-jungle end: enraged; Hellfire: ran out in 4 of 5). heal_below 0.7 was no better than 0.5; Titan and the Honey buff changed nothing measurable, Ironskin cut the Musket's damage taken ~15%.",
            "Drink Ironskin, Regeneration and Archery potions right before summoning; bring 10+ Lesser Healing Potions (tests rarely needed one underground).",
            "Her charges run level with you, far faster than you run: the dodge is vertical (a jump or a drop through a platform), which attack does itself; keep headroom above you.",
            "No Recall Potion / Magic Mirror while she lives: she follows you home across the map and is ENRAGED there, outside the Jungle (use_item refuses them unless force: true).",
            "Drops one of Bee Gun / Bee Keeper / The Bee's Knees, Bee Wax, Bottled Honey, Beenades, often the Hive Wand or Bee armor.",
        });

    public static readonly BossFact WallOfFlesh = new(
        Key: "wall_of_flesh",
        Name: "Wall of Flesh",
        Summon: "throw a Guide Voodoo Doll into lava in the Underworld while the Guide is alive (drop_item item \"Guide "
            + "Voodoo Doll\" direction toward the lava, from the end of the bridge); the Guide dies and the wall spawns",
        Recipe: "none: the Guide Voodoo Doll drops (100%) from Voodoo Demons in the Underworld. Kill one over solid "
            + "ground: if it dies over lava the doll falls in and summons the wall at once",
        SummonWhen: "any time, Underworld only, Guide alive (he can't respawn at night or during an event), one at a time",
        NaturalSpawn: "never",
        Leaves: "never; if it reaches the world's edge it despawns and kills every Horrified player. Leaving the "
            + "Underworld or falling 2.5+ tiles behind it means The Tongue: pulled into its mouth (no escape)",
        Stats: "8000 life shared by the mouth (defense 12) and two eyes (defense 0, 17.5 tiles above and below the mouth). "
            + "A screen-tall wall that spawns 70+ tiles from you on the side nearer the world's edge (the doll's x vs the "
            + "world's middle) and sweeps toward the middle at 1.5 px/tick (5.6 tiles/s), faster below 75/50/25/10% life "
            + "(up to ~3.3 px/tick, faster than you run); touching it: 50 (38 through 23 defense) and knocked ahead. Its "
            + "mouth stays in the middle of the open space between the Underworld's ceiling and floor. The Hungry (240 life, "
            + "contact 30/45/60 as the wall loses life) are tethered to it and reach ~24 tiles ahead of its front edge; hurt "
            + "ones detach (Hungry II, 80 life) and fly at you. Eye lasers 22-30 (more and faster at low life), Leeches "
            + "(worms) from the mouth.",
        Tips: new[]
        {
            "Hellbridge: one straight row of blocks (Stone Block) over the Underworld, 1400 tiles long from the summon spot toward the world's middle (engine, the 400-life kit: Musket-only kills used 1090-1350 tiles, with 32 Beenades 870-1100), 6 free rows above it and nothing standing on it, no lava on it. Build it with build_platforms item \"Stone Block\" clear_above 6 in 200-tile pieces, from the middle side toward the edge so the last piece ends at the summon spot (walking 1400 tiles back died to Bone Serpents), set_reflexes auto_defend with the Musket, quick_heal_threshold 0.75, a Grappling Hook equipped (the grapple reflex pulls you back onto the bridge after a knock-off). The build is the risky part, ~13-15 min under fire: with 400 life, 18 defense and no buff potion 9 of 10 engine builds over a lava sea finished (600-1650 damage, 1-10 potions, 250-470 Musket Balls; the death: knocked into the lava by a Bone Serpent). A death while building costs a respawn and the walk back, not the doll: put your coins in a chest first, and throw the doll only from a finished bridge. Obsidian Skin / Ironskin / a Calming Potion each piece make it safer (Calm cut a piece's damage from ~250 to ~66) but aren't needed.",
            "One call right after the doll: attack target \"boss\", weapons [{weapon: \"Beenade\"}, {weapon: \"Grenade\"}, {weapon: \"Musket\", ammo: \"Musket Ball\"}], strategy auto, kill_minions true, heal_below 0.75, retreat_below 0, arena {x1, x2} = the bridge's ends (set_reflexes reserve_ammo [\"Beenade\", \"Grenade\"] so auto-defend never throws them). It accepts the wall as soon as get_state lists it (in view or not), stands ready until the wall comes into view, then keeps it on screen (a 1363x1360 window shows only ~37 tiles each way: the second real fight was lost because the run kept the wall 50-70 tiles behind, out of sight, ~80 s without a shot), shooting an eye (defense 0) before the mouth and the Hungry/Leeches about to reach you first; each weapon of the list until it is gone or out of ammo, then the next by itself. Engine at the real window size on the repaired real bridge (1405 tiles, 5 runs each): 32 Beenades then Musket 5/5 in ~84 s using 617-756 tiles; 19 Beenades + 40 Grenades then Musket 5/5 ~98 s, 747-947; 19 Beenades 5/5 ~110 s, 846-985; 40 Grenades 5/5 ~141 s, 1018-1095; Musket only 4/5 ~195 s using 1310-1434 (the bridge is too short); Platinum Bow + Hellfire Arrows then Musket 5/5 but 1297-1396 tiles. Without Beenades: weapons [Grenade, Musket] 15/15 in ~145 s using up to 1295 tiles (so the 1400-tile bridge is needed; Ironskin ~50 less damage; Healing vs Lesser Healing Potions no difference); attack never throws a Grenade at anything within 10 tiles (its blast hurts you), the next weapon of the list takes that shot. Never melee (Bee Keeper 0 of 5), never raise keep_distance.",
            "Before the doll is thrown: check_bridge {x1, x2} over the whole bridge (walk it once first: only seen tiles count) until it says clear. The real Underworld is full of ruined houses and rock: a bridge tunnelled through one with clear_above 3 leaves a 3-row tunnel (no room to jump The Hungry), walls, doors and single blocks on the row. Instance 0 lost its first fight that way: a house stood ON the row 150 tiles from the summon spot with a solid column on the row; the run stopped there and the wall arrived 9 s later, after walls and blocks on the row had hidden the wall from every shot (30 damage dealt in 40 s). Remove everything it lists: mine_area {x1, y1: row-5, x2, y2: row} per stretch (6 free rows), fill gaps with Stone Block. build_platforms clear_above 6 over the finished row sweeps it too and lists what it could not clear (corridorLeft: protected tiles such as a door: inspect, open / remove by hand). Engine, that bridge rebuilt: as it was 0 of 5 (all dead within 42 s at the house); repaired, Musket 20 s then 32 Beenades 15 of 15 (~107 s, 760-1090 tiles); the Musket alone only 1 of 5 there (a kill takes ~200 s under the low ceiling, the 1405 tiles run out): the Beenades are needed. Obsidian Skin changed nothing in the fight.",
            "Guide Voodoo Doll: only from a Voodoo Demon (rare: about 1 in 70 Underworld spawns). attack and auto-defend hold fire at one while lava is under it; over the bridge only stone is under it, so wait on the finished bridge (at least 40 tiles from either end) with auto_defend on (wait 60 in a loop, watch life: 40-110 damage and ~30 Musket Balls a minute there; engine: 6 dolls in ~140 game minutes, none in the first 50, so plan 30-60 minutes and go home with the Magic Mirror to restock): when recent events say 'killed Voodoo Demon', the doll lies on the bridge near where it died: pick_up_items {items: [\"Guide Voodoo Doll\"]} (engine: 6 of 6 kills over the bridge left the doll on the stone, no wall). Keep it out of a favorited slot. If no wall appears within ~10 s of the throw, the doll landed on the bridge (pick it up and throw again from the very last tile) or the Guide is dead (check_housing).",
            "Stand at the bridge's end nearer the world's edge to summon; the wall comes from that side and pushes you along the bridge toward the middle.",
            "Never use a Recall Potion, Magic Mirror or other teleport while Horrified: it doesn't get you out (The Tongue pulls you back, and the Wall kills Horrified players when it reaches the world's edge); use_item refuses them unless force: true.",
            "Potions: none is needed with 400 life (60 engine fights without one). Carry 10+ healing potions for the fight (potion sickness: one per minute; 1-2 are drunk) and 20+ for the build, and 1500+ Musket Balls (the build's auto-defend uses 250-470, the fight 200-280, waiting for a Voodoo Demon ~30 a minute). Ironskin cuts the fight's damage by a quarter; Obsidian Skin makes a fall into lava survivable (drink it for the pieces over lava if you have one).",
            "Never fight it without a bridge: ash hills and lava lakes stop you, the wall doesn't stop.",
            "Drops (Classic): Pwnhammer, one emblem (Warrior/Ranger/Sorcerer/Summoner), one of Breaker Blade / Clockwork Assault Rifle / Laser Rifle / Firecracker, 5-15 Healing Potions; starts Hardmode.",
        });

    public static readonly BossFact Destroyer = new(
        Key: "the_destroyer",
        Name: "The Destroyer",
        Summon: "Mechanical Worm (consumed on use)",
        Recipe: "6 Rotten Chunk (or 6 Vertebra) + 5 Iron/Lead Bar + 6 Soul of Night at a Mythril or Orichalcum Anvil "
            + "(Souls of Night drop from enemies in the underground Corruption/Crimson in Hardmode)",
        SummonWhen: "night only (7:30 PM - 4:30 AM), any biome, Hardmode",
        NaturalSpawn: "Hardmode, after an altar was smashed: a small chance each night until defeated (\"You feel "
            + "vibrations from deep below...\")",
        Leaves: "at dawn (4:30 AM) or when every player is dead; it burrows away",
        Stats: "80000 life shared by 82 segments (~240 tiles long): head defense 0, body 30, tail 35; contact 70 / 55 / "
            + "40. Flies through blocks, very fast (20-35 tiles/s, measured), circles and rams. Body segments fire Death "
            + "Lasers (44) at you while they have a clear line to you; a hit body segment may release a Probe (1 in 25, "
            + "once per segment): Probes hover around you at range and fire Pink Lasers. Immune to debuffs.",
        Tips: new[]
        {
            "ARENA HEIGHT decides it: 3 rows of platforms 360 wide, 8 apart, hung 50+ tiles above the ground with open air under them (its segments fly freely through blocks and only fall through open air). Engine, the real 400-life kit: the same fight on rows ~13 above the ground lost 5 of 5 (the body hunts you from below), on rows 43 or 72 above no death in 10. attack warns LOW ARENA when it sees ground close below.",
            "Real kit plan (engine, 1363x1360 view, 400 life, defense 40): Titanium Repeater (13 Titanium Bars, Mythril Anvil) + Unholy Arrows (the Arms Dealer sells them in Hardmode, 40 copper each; ~1100 per kill) with Ironskin, Regeneration, Endurance, Archery and Swiftness: 5 of 5 kills summoned at 7:30 PM, ~7.4 min, ~1000 damage taken, 0-1 Healing Potions. The Cobalt Repeater with the same buffs survives the night but leaves it at 10-25% (4 kills in 15). Without Regeneration every fight died; Musket, Laser Rifle (60 mana), Platinum Bow, Hel-Fire and weapon auto (it picks the yoyo) are too weak.",
            "attack target \"boss\", weapon \"Titanium Repeater\" (or a Daedalus Stormbow), ammo \"Unholy Arrow\", kill_minions true, heal_below 0.6, retreat_below 0, arena = the rows' ends; summon at 7:30 PM sharp (it leaves at dawn, ~9 minutes later) and re-drink the 4-minute buffs halfway.",
            "The Daedalus Stormbow (Hallowed Mimic drop) is the best weapon if one drops (~3 min kills, works from a stone sky box). See docs/bosses/destroyer.md for the measured odds.",
            "Build the arena well below the sky layer (harpies and wyverns) and away from town; summon right after dusk.",
            "Drops: 25-40 Soul of Might (Megashark), 15-30 Hallowed Bar, 5-15 Greater Healing Potion.",
        });

    public static readonly BossFact Twins = new(
        Key: "the_twins",
        Name: "The Twins",
        Summon: "Mechanical Eye (consumed on use)",
        Recipe: "3 Lens + 5 Iron/Lead Bar + 6 Soul of Light at a Mythril or Orichalcum Anvil (Souls of Light drop from "
            + "enemies in the underground Hallow in Hardmode)",
        SummonWhen: "night only (7:30 PM - 4:30 AM), Hardmode",
        NaturalSpawn: "Hardmode, after an altar was smashed: a small chance each night until defeated (\"This is going "
            + "to be a terrible night...\")",
        Leaves: "at dawn (4:30 AM) or when every player is dead; loot only when both eyes are dead",
        Stats: "Retinazer 20000 life, defense 10 (20 below 40%), contact 45/67, lasers 40 (phase 2: 50, rapid 36, line of "
            + "sight only). Spazmatism 23000 life, defense 10 (28 below 40%), contact 50/75, cursed flames 50, phase 2 a "
            + "short-range flamethrower (60) and chasing charges. Both dash at you at ~13 px/tick (4x your run speed) "
            + "from 5-15 tiles away; they fly through blocks.",
        Tips: new[]
        {
            "Wings first: on foot the dashes can't be outrun or jumped (engine benchmarks: every fight lost on foot). With Angel/Demon Wings + Lightning Boots the dodges fly and the dashes are anticipated: 7 wins in 9.",
            "attack target \"boss\", target_part \"spazmatism_first\", strategy \"kite\", keep_distance 28 (out of the flamethrower's reach; the guns reach the band), heal_below 0.6, retreat_below 0, a wide flat arena (300 tiles, 2 platform rows, clear sky above); it goes on with the other eye after one dies. ~4 minutes per fight: summon right after dusk. Not fly_kite (it lost every run here).",
            "Hallowed armour (from the Destroyer's bars), 500 life (Life Fruit), Megashark + Crystal Bullets, Greater Healing Potions, Ironskin/Regeneration/Endurance/Archery. See docs/bosses/twins.md.",
            "Drops: 25-40 Soul of Sight, 15-30 Hallowed Bar, Greater Healing Potions.",
        });

    public static readonly BossFact SkeletronPrime = new(
        Key: "skeletron_prime",
        Name: "Skeletron Prime",
        Summon: "Mechanical Skull (consumed on use)",
        Recipe: "30 Bone + 5 Iron/Lead Bar + 3 Soul of Light + 3 Soul of Night at a Mythril or Orichalcum Anvil",
        SummonWhen: "night only (7:30 PM - 4:30 AM), Hardmode",
        NaturalSpawn: "Hardmode, after an altar was smashed: a small chance each night until defeated (\"The air is getting "
            + "colder around you...\")",
        Leaves: "at dawn (4:30 AM) or when every player is dead",
        Stats: "Head 28000 life, defense 24, contact 47; it spins for ~6.7 s every ~10 s: defense 48, contact 94, but it "
            + "only creeps after you (~2 px/tick). Four arms, each its own life: Prime Cannon 7000 (defense 23, bombs that "
            + "hit for 49-63), Prime Saw 9000 (38, contact 56), Prime Vice 9000 (34, contact 52), Prime Laser 6000 (20, Death "
            + "Lasers 18-31). Flies through blocks (measured in the engine).",
        Tips: new[]
        {
            "attack target \"boss\", target_part \"hands_first\" (the arms first, least life first: half the damage taken), strategy \"kite\", keep_distance 28, heal_below 0.6, retreat_below 0, a 300-wide arena; ~7 minutes, so summon right at dusk (it leaves at dawn).",
            "Same kit as the Twins: Hallowed armour, wings + Lightning Boots, 500 life, Megashark + Crystal Bullets, Greater Healing Potions, buffs. See docs/bosses/skeletron-prime.md.",
            "Drops: 25-40 Soul of Fright, 15-30 Hallowed Bar, Greater Healing Potions.",
        });

    public static readonly BossFact Plantera = new(
        Key: "plantera",
        Name: "Plantera",
        Summon: "break a Plantera's Bulb (pink, 2x2, on Jungle Grass in the Underground Jungle): find category valuable "
            + "'Plantera's Bulb', then collect {x, y, allow_boss_summon: true}; it spawns nearby, usually off screen",
        Recipe: "none (the bulb is natural; no summon item)",
        SummonWhen: "Hardmode, after all three mechanical bosses are dead (\"The jungle grows restless...\"): bulbs then "
            + "grow on Jungle Grass below the surface, one about every half day, at least 150 tiles apart; any time of day",
        NaturalSpawn: "never; only a broken bulb",
        Leaves: "when every player is dead or far away (long hallways of ~200 tiles have made her despawn)",
        Stats: "30000 life. Phase 1: defense 36, contact 50; shoots Seeds (44), and below 80% life Poison Seeds (54, "
            + "poisons) and bouncing Thorn Balls (62), only with a clear line to you, faster as her life drops; seeds fly "
            + "~15 px/tick and don't pass blocks. She moves on three hooks (invincible, contact 60) that grab blocks, and "
            + "flies through blocks herself (~2.4 px/tick, slower than you run). Phase 2 below 50%: defense 10, contact 70, "
            + "faster, 8 Tentacles (1000 life, contact 60, don't regrow in Classic) and Spores (70, 1 life, through blocks). "
            + "ENRAGES outside the Underground Jungle (double damage and defense, faster): fight in the jungle, below the surface",
        Tips: new[]
        {
            "Find a bulb fairly: explore_caves stop_on [\"plantera_bulb\"] in the Underground Jungle (it glows pink), or find category valuable name \"Plantera\"; mine and mine_area never break it.",
            "Arena (engine-benchmarked): dig a room ~160 wide and 22-30 tall next to the bulb in the Underground Jungle (mine_area slices of 9x22, ~40 s each with a Pickaxe Axe; carry ~300 platforms to climb and mine the scaffolding out afterwards), torches every ~8 tiles, NO platform rows inside (they cost hits). A 14-tall tunnel lost most fights. Check get_state biome says jungle standing in it: mud doesn't count, only jungle grass.",
            "attack target \"boss\", weapon Megashark + Crystal Bullet (or Hallowed Repeater + Chlorophyte Arrow), strategy \"kite\", keep_distance 28, heal_below 0.6, retreat_below 0, arena = the room's columns. auto stands too much: deaths.",
            "Kit: Hallowed armour, wings + Lightning Boots, 500 life, Greater Healing Potions, Ironskin/Regeneration/Endurance/Archery; a Ranger Emblem, Cross Necklace and Philosopher's Stone plus a Heart Lantern and Campfire cut the damage taken by half and the fight to ~2 minutes. See docs/bosses/plantera.md.",
            "Drops: Temple Key (Jungle Temple, Golem), a weapon (Grenade Launcher on the first kill), 5-15 Greater Healing Potions; after her Chlorophyte and the biome chests (biome keys) open up.",
        });

    public static readonly BossFact Golem = new(
        Key: "golem",
        Name: "Golem",
        Summon: "a Lihzahrd Power Cell used on the Lihzahrd Altar (in the Jungle Temple's altar room): stand by the altar, "
            + "collect {x, y, allow_boss_summon: true} on it (one cell is used up); Golem appears right over the altar",
        Recipe: "none: Lihzahrd Power Cells drop from temple enemies (Lihzahrds, Flying Snakes) and lie in Lihzahrd Chests",
        SummonWhen: "Hardmode, after Plantera; the temple's door opens only with the Temple Key (Plantera's drop): door "
            + "{x, y, action: \"open\"} unlocks it (the key is used up). Any time of day",
        NaturalSpawn: "never",
        Leaves: "when every player is dead or far away",
        Stats: "Body 15000 life, defense 26, contact 72: can't be hurt while its head is on; it hops at you (up to ~20 tiles "
            + "high, through blocks when it can't see you). Head 25000, defense 20, contact 64: bouncing Fireballs (36, 48 below "
            + "half; may set you on fire), Eye Beams through blocks (56) from half life; once it is down it flies free (16000, "
            + "can't be hurt, Eye Beams) and the body can be hurt. Two Fists 10000 each, defense 28, contact 59: punch straight "
            + "at you from across the room (~1-1.5 tiles/tick, 30-47 tiles out), through blocks. ENRAGES outside the Underground "
            + "Jungle (jumps faster, Eye Beams faster): the temple counts as jungle (engine: the Lihzahrd room reads biome jungle)",
        Tips: new[]
        {
            "Temple: walks never step on pressure plates (they fire the darts, flames, spears and spiky balls) and never break Lihzahrd Bricks (pick power 210: only after Golem). explore lights dark corridors with torches; a Dangersense Potion shows plates and traps in the dark (engine: both walked a trapped corridor without a hit).",
            "Arena (engine-benchmarked): a full-width platform row ~28 tiles above the altar room's floor (Golem can't jump that high) and a ladder of platforms (3 wide, every 4 rows) against a side wall, built BEFORE the summon; give attack an arena that keeps ~10 tiles clear of the ladder (a ladder beside the altar let Golem hop up it onto the row: 1 of 5). On the floor every fight was lost (0 of 33, 0 of 6 with the best kit); from the row 6 of 7, end to end 2 of 3.",
            "Flow: drink the buffs, collect {x, y, allow_boss_summon: true} on the altar, set_reflexes auto_defend false, move_to the row (up the ladder), set_reflexes auto_defend true, then attack target \"boss\", weapon Venus Magnum (or Megashark), ammo Chlorophyte Bullet, strategy auto, target_part hands_first, heal_below 0.6, retreat_below 0, arena = the room's columns. ~1.5-2 minutes. Stand on the FLOOR when you summon: it spawns ~2/3 up a tall room and falls through platforms only while above you, so with you on the row it lands on the row.",
            "Kit check (engine, a vanilla-sized 84x50 altar room, temple spawns): Titanium set + Harpy Wings + Hallowed Repeater at 420 life lost 0 of 155 fights (the fists punch every 3-4 s). With attack's fist dodge (it keeps running over the body, never standing: a punch, Fireball or Eye Beam is aimed at where you were) the real kit + Venus Magnum + Chlorophyte Bullets won 13 of 15 (~200 s; the losses to Eye Beams), 5 of 5 with the ladder at a side wall, the real kit + Chlorophyte armour (Repeater) 5 of 5; the real kit as it is, or + 500 life, still lost (the Repeater is too slow: ~4.5 min alive, ~5.5 min to kill). Lihzahrd Chests open without a key and hold one power cell each.",
            "Kit: Chlorophyte (ranged) armour, wings + Lightning Boots, 500 life, Ranger Emblem, Cross Necklace, Philosopher's Stone, Greater Healing Potions, Ironskin/Regeneration/Endurance/Swiftness/Wrath/Rage/Lifeforce, Heart Lantern + Campfire. See docs/bosses/golem.md.",
            "Drops: Picksaw (pick power 210: Lihzahrd Bricks) or a weapon (Stynger, Possessed Hatchet, Sun Stone, Eye of the Golem, Heat Ray, Staff of Earth, Golem Fist), Beetle Husks, Greater Healing Potions.",
        });

    public static readonly BossFact LunaticCultist = new(
        Key: "lunatic_cultist",
        Name: "Lunatic Cultist",
        Summon: "kill the Lunatic Devotees chanting around the Mysterious Tablet at the Dungeon entrance (their Cultist "
            + "Archers shoot arrows); when the last devotee dies the Cultist rises from the tablet (can't be hurt for a moment)",
        Recipe: "none",
        SummonWhen: "Hardmode, after Golem (and Skeletron); the devotees appear at the Dungeon entrance some time after "
            + "Golem dies and come back ~12 in-game hours after a lost fight. Any time of day",
        NaturalSpawn: "never",
        Leaves: "when every player is dead or far away from where it rose",
        Stats: "32000 life, defense 42 (27 below half), contact 50. Teleports above you between attacks: 3 homing "
            + "Fireballs (60), Ice Mist (70, through blocks, sheds shards), Lightning Orb (5 bolts of 90 with line of "
            + "sight); below half Ancient Light (two volleys of 5, 120, through blocks). Its RITUAL: it vanishes into a "
            + "ring of decoys (Ancient Cultists): a hit on the real one breaks it, a hit on a decoy or 7 s without a hit "
            + "summon a Phantasm Dragon (worm, 10000) or, while one lives, an Ancient Vision (2000, contact 90); the "
            + "decoys that survive fly with it shooting Shadow Fireballs",
        Tips: new[]
        {
            "attack target \"boss\": it shoots only the real Cultist (never a decoy) out to 50 tiles, heads to the far side of the ritual's real one to shoot it before the 7 s run out, and flies up to look when it teleported out of sight. Progress says RITUAL and lists its summons. See docs/bosses/lunatic-cultist.md for the measured arena and kit.",
            "Fight it on open, flat ground near the Dungeon entrance (it rises where the tablet stood and leaves if you go far).",
            "Its death starts the Lunar Events at once (four Celestial Pillars, docs/bosses/lunar-pillars.md): be ready, the only way out is beating all four. Drops the Ancient Manipulator.",
        });

    public static readonly BossFact LunarEvents = new(
        Key: "lunar_events",
        Name: "Celestial Pillars (Lunar Events)",
        Summon: "starts by itself when the Lunatic Cultist dies: four pillars (Solar, Vortex, Nebula, Stardust) rise "
            + "in four sections of the world; their icons show on the map and get_state.lunar lists them",
        Recipe: "none",
        SummonWhen: "right after the Cultist's death; it ends only when all four pillars are destroyed",
        NaturalSpawn: "never",
        Leaves: "never: pillars stay until destroyed, also when you die or leave",
        Stats: "each pillar 20000 life, defense 20, no contact damage; shielded until 100 of its own enemies died "
            + "in its zone (50 after Moon Lord's first defeat). Solar throws fragments that fall and explode; Vortex "
            + "opens portals that fire lightning or drop Alien Hornets; Stardust makes constellations that spawn "
            + "its enemies; Nebula has no attack of its own. Its enemies come thick and fast near it",
        Tips: new[]
        {
            "attack target \"pillar\" (the nearest one): it kites around the pillar and shoots its enemies (shooters first) until the shield is down, then the pillar; progress shows the shield's kills left. Engine: no pillar fell in one life; the shield count survives deaths, and the Solar Pillar fell over two lives (no wings, Venus Magnum + Crystal Bullets, never shooting through a Selenian). See docs/bosses/lunar-pillars.md. See docs/bosses/lunar-pillars.md.",
            "Solar: Selenians reflect arrows and bullets only while spinning, and leap at you (16 px/tick, from any range with a clear line; from ~15+ tiles they fall short); Srollers curl ~0.5 s, then roll and bounce at you; the attack forecasts both and dodges; Crawltipedes dive only at a player with no ground within 15 tiles below. Vortex: Storm Divers' shotguns, Alien Queens' Distorted debuff. Nebula: Brain Sucklers blind, Predictors and Floaters shoot fast (Floater lasers need a clear line: blocks stop them), Evolution Beasts fire homing Spheres through blocks (outrun them); walk-in with attack from the zone edge, not move_to. Stardust: Stargazers' lasers, Flow Invaders (kill early, dodge their death), Star Cells split. Walk-in: inside a pillar zone move_to never stops to fight; on open ground start attack target \"pillar\" at the zone edge.",
            "Each pillar drops its fragments (the Moon Lord's Celestial Sigil and lunar gear). After the fourth, Moon Lord comes 60 s later.",
        });

    public static readonly BossFact MoonLord = new(
        Key: "moon_lord",
        Name: "Moon Lord",
        Summon: "comes 60 s after the fourth Celestial Pillar dies (\"Impending doom approaches...\"); later a Celestial "
            + "Sigil (use_item: 12 s countdown)",
        Recipe: "Celestial Sigil: 20 of each lunar fragment at the Ancient Manipulator",
        SummonWhen: "after the pillars; the Sigil any time after Golem",
        NaturalSpawn: "never",
        Leaves: "when every player is dead; it teleports to you if you go more than ~150 tiles away",
        Stats: "Head eye 45000 (defense 50), two hand eyes 25000 each (40): each can be hurt only while open; the core "
            + "50000 (70) only once all three eyes are down. The head's Phantasmal Deathray (150, a 3 s sweep of ~120 "
            + "degrees after a 3 s charge), Phantasmal Bolts (60), Moon Leeches (Moon Bite: no lifesteal); the hands "
            + "Phantasmal Eyes (60) and Spheres (80, through blocks). A dead eye flies on as a True Eye of Cthulhu "
            + "(can't be hurt) with its own bolts, spheres and a thinner deathray",
        Tips: new[]
        {
            "attack target \"boss\" (= its core): it shoots the open head eye first (that stops the Deathray), then a hand eye, then the core once it opens; the Deathray is dodged as a sweeping beam. Engine (no Honey, 2026-12-07): Beetle armour + Vortex Beater + Chlorophyte Bullets, Endurance + Ironskin + Regeneration + Swiftness + Well Fed, Heart Lantern + Campfire, one 200-wide platform row, kite keep_distance 24, target_part \"head\", heal_below 0.6 won 39 of 40 (~5 min, 3-5 Super Healing); without Endurance 11 of 20, with hands_first 4 of 20. Endurance lasts 4 min, the fight ~5: before the Sigil set_reflexes keep_buffs [\"Endurance Potion\"] (carry 2-3; it re-drinks inside the attack: 39 of 40 vs 30 of 40 when it runs out; use_item + a new attack call won nothing back), then just wait_for_task: re-issuing attack mid-fight only costs. See docs/bosses/moon-lord.md \"No Honey\" and \"LLM steering\".",
            "Summon it in DAYTIME and not over Hallow if you can: Prismatic Lacewings (Hallow surface critters, 7:30 PM to midnight) die to a stray shot and a player kill summons the Empress of Light into the fight (instance 0, 2026-12-07: the Sigil at 11:30 PM over Pearlstone, the Empress did ~570 of the 1015 damage that killed the bot). attack and auto-defend hold fire while a visible Lacewing is near the line of fire, and observe warns when one is in view; a Guide to Critter Companionship in the inventory (Zoologist, 5 gold) makes your attacks unable to hurt critters at all.",
            "Drops Luminite, the Portal Gun and two of ten weapons (S.D.M.G., Celebration Mk2, Terrarian ...).",
        });

    public static readonly IReadOnlyList<BossFact> All = new[] { EyeOfCthulhu, KingSlime, Skeletron, QueenBee, WallOfFlesh, Destroyer, Twins, SkeletronPrime, Plantera, Golem, LunaticCultist, LunarEvents, MoonLord };

    /// <summary>Free rows above the head a charge dodge needs: a charging boss's hitbox is ~4 tiles tall (Queen Bee) and
    /// its charge runs level with the player, so a jump must rise 4+ tiles; with less the only way out is a platform to
    /// drop through.</summary>
    public const int ChargeDodgeHeadroom = 5;

    /// <summary>
    /// A warning when the fight spot is too low to jump a level charge (any ground boss fight: the dodge is a jump): a
    /// solid ceiling fewer than <see cref="ChargeDodgeHeadroom"/> rows above the head and no platform underfoot to drop
    /// through. null when the spot is fine. Instance 0 lost two Queen Bee fights from a nook under the hive (Queen
    /// contact 286 of 421 damage); engine: a 4-tall pocket 3 deaths in 10, the open room beside it none in 10.
    /// </summary>
    /// <param name="headroomRows">Free rows between the head and the lowest solid tile above it; null = open (none in scan range).</param>
    /// <param name="canDrop">Standing on a platform with an open floor below to drop onto.</param>
    public static string? CrampedSpot(float? headroomRows, bool canDrop) =>
        headroomRows is { } h && h < ChargeDodgeHeadroom && !canDrop
            ? $"CRAMPED fight spot: the ceiling is {MathF.Max(0f, h):0} rows above your head, too low to jump the boss's level charges "
              + $"(needs {ChargeDodgeHeadroom}+ free rows, or a platform to drop through): cancel, move_to open floor with free air above (a 24-tall room), attack again from there"
            : null;

    /// <summary>
    /// Queen Bee's enrage, from what the player knows about where it stands (get_state's biome and layer): vanilla
    /// enrages her while the player is not in the jungle biome or is above the surface layer line. A warning for
    /// attack's progress / a recent event, or null when she isn't enraged. Engine (scenario 75, 300 life): a room dug
    /// in plain mud (biome "caverns": mining turns jungle grass into mud) or one reaching above the surface line lost
    /// 6 of 6 fights, dead within 80-110 s with ~73% of her life left; the same room with jungle grass won.
    /// </summary>
    public static string? QueenBeeEnrage(bool inJungle, bool aboveSurface, string biome) =>
        inJungle && !aboveSurface ? null
            : "Queen Bee is ENRAGED: " + (inJungle ? "you are above the surface layer" : $"biome is {biome}, not jungle")
              + " (she enrages outside the Underground Jungle). Get below the surface layer with jungle grass / hive "
              + "blocks around you (get_state biome must say jungle; check_biome shows the jungle tile count, plant Jungle Grass "
              + "Seeds on exposed Mud where it is short), or expect to lose";

    /// <summary>Find by key or name, ignoring case, spaces and underscores ("eoc"/"eye" also match the Eye).</summary>
    public static BossFact? Find(string query)
    {
        string q = Norm(query);
        if (q is "eoc" or "eye") return EyeOfCthulhu;
        if (q is "ks" or "slime") return KingSlime;
        if (q is "skeletronhead" or "oldman" or "dungeon") return Skeletron;
        if (q is "qb" or "bee" or "queen") return QueenBee;
        if (q is "wof" or "wall" or "wallofflesh" or "flesh" or "guidevoodoodoll") return WallOfFlesh;
        if (q is "destroyer" or "mechanicalworm" or "mechworm") return Destroyer;
        if (q is "twins" or "mechanicaleye" or "retinazer" or "spazmatism") return Twins;
        if (q is "prime" or "skeletronprime" or "mechanicalskull") return SkeletronPrime;
        if (q is "plantera" or "planterasbulb" or "planterabulb" or "bulb") return Plantera;
        if (q is "golem" or "lihzahrdaltar" or "altar" or "lihzahrdpowercell" or "powercell" or "temple") return Golem;
        if (q is "cultist" or "lunaticcultist" or "lunaticdevotee" or "devotee" or "mysterioustablet" or "ancientcultist") return LunaticCultist;
        if (q is "pillars" or "pillar" or "celestialpillars" or "lunarevents" or "lunarevent" or "solarpillar" or "vortexpillar"
            or "nebulapillar" or "stardustpillar" or "lunarpillars") return LunarEvents;
        if (q is "moonlord" or "celestialsigil" or "moonlordscore") return MoonLord;
        foreach (var b in All)
            if (Norm(b.Key) == q || Norm(b.Name) == q) return b;
        return null;
    }

    /// <summary>Why a boss summon item may refuse to work (vanilla's CanUseItem conditions), for use_item's failure
    /// reason; null for other items. Seen in the engine: the Abeemination used in the sky just "didn't use".</summary>
    public static string? SummonConditionHint(string itemName) => Norm(itemName) switch
    {
        "suspiciouslookingeye" => "the Suspicious Looking Eye works only at night, with no Eye of Cthulhu alive",
        "abeemination" => "the Abeemination works only in the Jungle (get_state biome must say jungle: enough jungle grass / mud around you), with no Queen Bee alive",
        "wormfood" => "Worm Food works only in the Corruption, with no Eater of Worlds alive",
        "bloodyspine" => "the Bloody Spine works only in the Crimson, with no Brain of Cthulhu alive",
        "slimecrown" => "the Slime Crown fails while King Slime is alive",
        _ => null,
    };

    private static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
