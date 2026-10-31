using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader.IO;

// Main owns harness wiring. Call Run() against the rebuilt mod in an initialized
// engine harness. Bounded checks, no content registration, spawning or sends.
internal static class DerpyRodNpcRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly Type Network = typeof(DerpyRod).Assembly.GetType("SariaMod.Netcode.DerpyRodNetworking", true);
    private static int passed;
    private static object Call(string name, params object[] args) => Network.GetMethod(name, Hidden).Invoke(null, args);
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: Derpy Rod NPC: " + message);
        passed++;
        Console.WriteLine("PASS: Derpy Rod NPC: " + message);
    }

    private static void CheckCatalog()
    {
        string[] names = { "Derpling", "Hoplite", "Ghost", "Skeleton Archer", "Skeleton Sniper", "Demon Eye",
            "Eater of Souls", "King Slime", "Wyvern",
            "Green Slime",
            "Blue Slime",
            "Red Slime",
            "Purple Slime",
            "Yellow Slime",
            "Black Slime",
            "Pinky",
            "Baby Slime",
            "Mother Slime",
            "Jungle Slime",
            "Spiked Jungle Slime",
            "Ice Slime",
            "Spiked Ice Slime",
            "Sand Slime",
            "Lava Slime",
            "Dungeon Slime",
            "Umbrella Slime",
            "Corrupt Slime",
            "Slimeling",
            "Slimer",
            "Slimer (Grounded)",
            "Crimslime",
            "Small Crimslime",
            "Big Crimslime",
            "Illuminant Slime",
            "Rainbow Slime",
            "Golden Slime",
            "Spiked Slime",
            "Masked Slime",
            "Hoppin' Jack",
            "White Ribbon Slime",
            "Yellow Ribbon Slime",
            "Green Ribbon Slime",
            "Red Ribbon Slime",
            "Crystal Slime",
            "Bouncy Slime",
            "Heavenly Slime",
            "Queen Slime", "Queen Bee", "Duke Fishron", "Destroyer", "Eater of Worlds", "Eye of Cthulhu",
            "Skeletron", "Skeletron Prime", "Plantera", "Giant Worm", "Devourer", "Bone Serpent", "Digger",
            "World Feeder", "Leech", "Tomb Crawler", "Dune Splicer", "Crawltipede", "Milkyway Weaver",
            "Phantasm Dragon", "Blood Eel",
            "Zombie",
            "Small Zombie",
            "Big Zombie",
            "Bald Zombie",
            "Small Bald Zombie",
            "Big Bald Zombie",
            "Pincushion Zombie",
            "Small Pincushion Zombie",
            "Big Pincushion Zombie",
            "Slimed Zombie",
            "Small Slimed Zombie",
            "Big Slimed Zombie",
            "Swamp Zombie",
            "Small Swamp Zombie",
            "Big Swamp Zombie",
            "Twiggy Zombie",
            "Small Twiggy Zombie",
            "Big Twiggy Zombie",
            "Female Zombie",
            "Small Female Zombie",
            "Big Female Zombie",
            "Raincoat Zombie",
            "Small Raincoat Zombie",
            "Big Raincoat Zombie",
            "Frozen Zombie",
            "Spore Zombie",
            "Spore Zombie (Hat)",
            "Doctor Zombie",
            "Superman Zombie",
            "Pixie Zombie",
            "Christmas Zombie",
            "Sweater Zombie",
            "Zombie Elf",
            "Zombie Elf (Beard)",
            "Zombie Elf (Girl)",
            "Armed Zombie",
            "Armed Frozen Zombie",
            "Armed Pincushion Zombie",
            "Armed Slimed Zombie",
            "Armed Swamp Zombie",
            "Armed Twiggy Zombie",
            "Armed Female Zombie",
            "Blood Zombie",
            "Zombie Merman",
            "Torch Zombie",
            "Armed Torch Zombie",
            "Maggot Zombie",
            "Doctor Bones",
            "The Groom",
            "The Bride",
            "Small Eater of Souls",
            "Big Eater of Souls",
            "Corrupt Bunny",
            "Corrupt Goldfish",
            "Corrupt Penguin",
            "Corruptor",
            "Cursed Hammer",
            "Dark Mummy",
            "Corrupt Pigron",
            "Corrupt Mimic",
            "Vile Ghoul",
            "Corrupt Sandshark",
            "Clinger",
            "Man Eater",
            "Snatcher",
            "Angry Trapper",
            "Wraith",
            "Reaper",
            "Dungeon Spirit",
            "Poltergeist",
            "Pirate's Curse",
            "Desert Spirit",
            "Harpy",
        };
        int[] types = { NPCID.Derpling, 481, NPCID.Ghost, NPCID.SkeletonArcher, NPCID.SkeletonSniper,
            NPCID.DemonEye, NPCID.EaterofSouls, NPCID.KingSlime, NPCID.WyvernHead,
            NPCID.GreenSlime,
            NPCID.BlueSlime,
            NPCID.RedSlime,
            NPCID.PurpleSlime,
            NPCID.YellowSlime,
            NPCID.BlackSlime,
            NPCID.Pinky,
            NPCID.BabySlime,
            NPCID.MotherSlime,
            NPCID.JungleSlime,
            NPCID.SpikedJungleSlime,
            NPCID.IceSlime,
            NPCID.SpikedIceSlime,
            NPCID.SandSlime,
            NPCID.LavaSlime,
            NPCID.DungeonSlime,
            NPCID.UmbrellaSlime,
            NPCID.CorruptSlime,
            NPCID.Slimeling,
            NPCID.Slimer,
            NPCID.Slimer2,
            NPCID.Crimslime,
            NPCID.LittleCrimslime,
            NPCID.BigCrimslime,
            NPCID.IlluminantSlime,
            NPCID.RainbowSlime,
            NPCID.GoldenSlime,
            NPCID.SlimeSpiked,
            NPCID.SlimeMasked,
            NPCID.HoppinJack,
            NPCID.SlimeRibbonWhite,
            NPCID.SlimeRibbonYellow,
            NPCID.SlimeRibbonGreen,
            NPCID.SlimeRibbonRed,
            NPCID.QueenSlimeMinionBlue,
            NPCID.QueenSlimeMinionPink,
            NPCID.QueenSlimeMinionPurple,
            NPCID.QueenSlimeBoss, NPCID.QueenBee, NPCID.DukeFishron, NPCID.TheDestroyer,
            NPCID.EaterofWorldsHead, NPCID.EyeofCthulhu, NPCID.SkeletronHead, NPCID.SkeletronPrime,
            NPCID.Plantera, NPCID.GiantWormHead, NPCID.DevourerHead, NPCID.BoneSerpentHead, NPCID.DiggerHead,
            NPCID.SeekerHead, NPCID.LeechHead, NPCID.TombCrawlerHead, NPCID.DuneSplicerHead,
            NPCID.SolarCrawltipedeHead, NPCID.StardustWormHead, NPCID.CultistDragonHead, NPCID.BloodEelHead,
            NPCID.Zombie,
            NPCID.SmallZombie,
            NPCID.BigZombie,
            NPCID.BaldZombie,
            NPCID.SmallBaldZombie,
            NPCID.BigBaldZombie,
            NPCID.PincushionZombie,
            NPCID.SmallPincushionZombie,
            NPCID.BigPincushionZombie,
            NPCID.SlimedZombie,
            NPCID.SmallSlimedZombie,
            NPCID.BigSlimedZombie,
            NPCID.SwampZombie,
            NPCID.SmallSwampZombie,
            NPCID.BigSwampZombie,
            NPCID.TwiggyZombie,
            NPCID.SmallTwiggyZombie,
            NPCID.BigTwiggyZombie,
            NPCID.FemaleZombie,
            NPCID.SmallFemaleZombie,
            NPCID.BigFemaleZombie,
            NPCID.ZombieRaincoat,
            NPCID.SmallRainZombie,
            NPCID.BigRainZombie,
            NPCID.ZombieEskimo,
            NPCID.ZombieMushroom,
            NPCID.ZombieMushroomHat,
            NPCID.ZombieDoctor,
            NPCID.ZombieSuperman,
            NPCID.ZombiePixie,
            NPCID.ZombieXmas,
            NPCID.ZombieSweater,
            NPCID.ZombieElf,
            NPCID.ZombieElfBeard,
            NPCID.ZombieElfGirl,
            NPCID.ArmedZombie,
            NPCID.ArmedZombieEskimo,
            NPCID.ArmedZombiePincussion,
            NPCID.ArmedZombieSlimed,
            NPCID.ArmedZombieSwamp,
            NPCID.ArmedZombieTwiggy,
            NPCID.ArmedZombieCenx,
            NPCID.BloodZombie,
            NPCID.ZombieMerman,
            NPCID.TorchZombie,
            NPCID.ArmedTorchZombie,
            NPCID.MaggotZombie,
            NPCID.DoctorBones,
            NPCID.TheGroom,
            NPCID.TheBride,
            NPCID.LittleEater,
            NPCID.BigEater,
            NPCID.CorruptBunny,
            NPCID.CorruptGoldfish,
            NPCID.CorruptPenguin,
            NPCID.Corruptor,
            NPCID.CursedHammer,
            NPCID.DarkMummy,
            NPCID.PigronCorruption,
            NPCID.BigMimicCorruption,
            NPCID.DesertGhoulCorruption,
            NPCID.SandsharkCorrupt,
            NPCID.Clinger,
            NPCID.ManEater,
            NPCID.Snatcher,
            NPCID.AngryTrapper,
            NPCID.Wraith,
            NPCID.Reaper,
            NPCID.DungeonSpirit,
            NPCID.Poltergeist,
            NPCID.PirateGhost,
            NPCID.DesertDjinn,
            NPCID.Harpy,
        };
        Assert(DerpyRodUISystem.NPCOptionCount == names.Length && names.Length <= 256,
            "all original selections and new creature categories fit the byte-sized selection");
        Assert(names.Distinct().Count() == names.Length && types.Distinct().Count() == types.Length,
            "every option has a unique saved name and native spawn ID");
        for (int i = 0; i < names.Length; i++)
            Assert(DerpyRodUISystem.GetNPCName(i) == names[i] && DerpyRodUISystem.GetNPCType(i) == types[i]
                && DerpyRodUISystem.GetNPCIndex(names[i]) == i, $"index {i} maps and saves as {names[i]}");

        int[] mainRows = Enumerable.Range(0, DerpyRodUISystem.NPCMainOptionCount)
            .Select(DerpyRodUISystem.GetNPCMainOptionIndex).ToArray();
        int[] slimeRows = Enumerable.Range(0, DerpyRodUISystem.SlimeOptionCount)
            .Select(DerpyRodUISystem.GetSlimeNPCIndex).ToArray();
        int[] bossRows = Enumerable.Range(0, DerpyRodUISystem.BossOptionCount)
            .Select(DerpyRodUISystem.GetBossNPCIndex).ToArray();
        int[] wormRows = Enumerable.Range(0, DerpyRodUISystem.WormOptionCount)
            .Select(DerpyRodUISystem.GetWormNPCIndex).ToArray();
        int[] zombieRows = Enumerable.Range(0, DerpyRodUISystem.ZombieOptionCount).Select(DerpyRodUISystem.GetZombieNPCIndex).ToArray();
        int[] corruptionRows = Enumerable.Range(0, DerpyRodUISystem.CorruptionOptionCount).Select(DerpyRodUISystem.GetCorruptionNPCIndex).ToArray();
        int[] manEaterRows = Enumerable.Range(0, DerpyRodUISystem.ManEaterOptionCount).Select(DerpyRodUISystem.GetManEaterNPCIndex).ToArray();
        int[] ghostRows = Enumerable.Range(0, DerpyRodUISystem.GhostOptionCount).Select(DerpyRodUISystem.GetGhostNPCIndex).ToArray();
        Console.WriteLine("Derpy menu index diagnostic: " + string.Join(",", mainRows));
        Assert(mainRows.SequenceEqual(new int[] { 0, 1, -7, 3, 4, 5, 139, -5, 8, -1, -4, -2, -3, -6 })
            && DerpyRodUISystem.GetNPCMainOptionName(9) == "Slimes"
            && DerpyRodUISystem.GetNPCMainOptionName(10) == "Zombies"
            && DerpyRodUISystem.GetNPCMainOptionName(11) == "Bosses"
            && DerpyRodUISystem.GetNPCMainOptionName(12) == "Worms"
            && DerpyRodUISystem.GetNPCMainOptionName(13) == "Man Eaters"
            && DerpyRodUISystem.GetNPCMainOptionName(2) == "Ghosts"
            && DerpyRodUISystem.GetNPCMainOptionName(7) == "Corruption"
            && DerpyRodUISystem.GetNPCMainOptionName(6) == "Harpy",
            "main menu groups ghosts and corruption and places Zombies beside Slimes");
        Assert(slimeRows.Length == 39 && slimeRows.All(DerpyRodUISystem.IsSlimeNPCIndex)
            && DerpyRodUISystem.GetNPCType(slimeRows[0]) == NPCID.BlueSlime
            && slimeRows.Distinct().Count() == slimeRows.Length
            && bossRows.SequenceEqual(new[] { 47, 48, 49, 50, 51, 7, 46, 52, 53, 54 })
            && bossRows.All(DerpyRodUISystem.IsBossNPCIndex),
            "slimes retain all 39 variants and Bosses includes Skeletron, Skeletron Prime and Plantera");
        Assert(wormRows.Length == 15 && wormRows.Distinct().Count() == wormRows.Length
            && wormRows.All(DerpyRodUISystem.IsWormNPCIndex)
            && wormRows.Select(DerpyRodUISystem.GetNPCType).OrderBy(i => i).SequenceEqual(new int[]
            {
                NPCID.GiantWormHead, NPCID.DevourerHead, NPCID.BoneSerpentHead, NPCID.DiggerHead,
                NPCID.SeekerHead, NPCID.LeechHead, NPCID.TombCrawlerHead, NPCID.DuneSplicerHead,
                NPCID.WyvernHead, NPCID.SolarCrawltipedeHead, NPCID.StardustWormHead,
                NPCID.CultistDragonHead, NPCID.BloodEelHead, NPCID.EaterofWorldsHead, NPCID.TheDestroyer,
            }.OrderBy(i => i)), "Worms covers all fifteen vanilla enemy heads without standalone body or tail options");
        Assert(zombieRows.SequenceEqual(Enumerable.Range(67, 50)) && zombieRows.All(DerpyRodUISystem.IsZombieNPCIndex),
            "Zombies includes all fifty native forms, size variants and event variants");
        Assert(corruptionRows.SequenceEqual(new int[] { 6, 117, 118, 56, 50, 119, 120, 121, 26, 27, 28, 29, 122, 59, 129, 123, 124, 125, 126, 127, 128 })
            && corruptionRows.All(DerpyRodUISystem.IsCorruptionNPCIndex),
            "Corruption includes native size variants, corrupted animals and all hardmode biome enemies");
        Assert(manEaterRows.Select(DerpyRodUISystem.GetNPCType).SequenceEqual(new int[]
            { NPCID.ManEater, NPCID.Snatcher, NPCID.AngryTrapper, NPCID.Clinger })
            && manEaterRows.All(DerpyRodUISystem.IsManEaterNPCIndex),
            "Man Eaters contains the four supported native tethered enemies");
        Assert(ghostRows.Select(DerpyRodUISystem.GetNPCType).SequenceEqual(new int[]
            { NPCID.Ghost, NPCID.Wraith, NPCID.Reaper, NPCID.DungeonSpirit, NPCID.Poltergeist, NPCID.PirateGhost, NPCID.DesertDjinn })
            && ghostRows.All(DerpyRodUISystem.IsGhostNPCIndex) && ghostRows[0] == 2,
            "Ghosts retains the saved Ghost identity and adds six spectral enemies");
        Assert(mainRows.Where(i => i >= 0).Concat(slimeRows).Concat(bossRows).Concat(wormRows)
                .Concat(zombieRows).Concat(corruptionRows).Concat(manEaterRows).Concat(ghostRows).Distinct().OrderBy(i => i)
                .SequenceEqual(Enumerable.Range(0, names.Length))
            && slimeRows.Intersect(bossRows).OrderBy(i => i).SequenceEqual(new[] { 7, 46 })
            && wormRows.Intersect(bossRows).OrderBy(i => i).SequenceEqual(new[] { 49, 50 })
            && !wormRows.Intersect(slimeRows).Any()
            && Enumerable.Range(47, 20).All(i => !DerpyRodUISystem.IsSlimeNPCIndex(i))
            && corruptionRows.Intersect(manEaterRows).SequenceEqual(new int[] { 129 }),
            "every saved index remains reachable and shared categories reuse the same creature identity");
        Assert((byte)DerpyRodAIMode.Feral == 6 && (byte)DerpyRodAIMode.Sentry == 7 && DerpyRodUISystem.AIModeOptionCount == 8
            && DerpyRodUISystem.GetAIModeName(DerpyRodAIMode.Feral) == "Feral"
            && DerpyRodUISystem.GetAIModeDescription(DerpyRodAIMode.Feral).Contains("ignores players"),
            "Feral retains mode six and Sentry appends mode seven without changing saved modes");

        string[] projectiles = { "ColdWaveCenter", "Flame", "Locator", "LocatorPellet", "LocatorLoop", "Explosion", "Explosion2",
            "Explosion3", "IceBarrier", "IceBarrierDummy", "WaterBall", "IceImbuedWaterBall", "IceBurst",
            "FlashBarrier", "Barrier incoming shot", "Barrier reflected shot", "Psychic" };
        Assert(TestingStaffUISystem.ProjectileOptionCount == projectiles.Length
            && Enumerable.Range(0, projectiles.Length).All(i => TestingStaffUISystem.GetProjectileName(i) == projectiles[i]),
            "Testing Staff groups the locator loop with the locator choices and retains the barrier previews");
        Assert(Enumerable.Range(-1, 257).All(i => DerpyRodUISystem.IsValidNPCIndex(i) == (i >= 0 && i < names.Length))
            && !DerpyRodUISystem.IsValidNPCIndex(int.MinValue) && !DerpyRodUISystem.IsValidNPCIndex(int.MaxValue),
            "wire index whitelist accepts exactly the catalog indices without wrapping");

        bool controlsPreserved = true;
        for (int index = 0; index < names.Length; index++)
        foreach (DerpyRodAIMode mode in Enum.GetValues(typeof(DerpyRodAIMode)))
        foreach (DerpyRodCondition condition in Enum.GetValues(typeof(DerpyRodCondition)))
        {
            var original = new DerpyRod { SelectedNPCIndex = index, SelectedAIMode = mode, SelectedCondition = condition,
                SelectedDurationSeconds = index == 6 ? 1 : 300, SelectedHealthPercent = index == 6 ? 100 : index == 7 ? 50 : 10 };
            var tag = new TagCompound();
            original.SaveData(tag);
            var restored = new DerpyRod();
            restored.LoadData(tag);
            controlsPreserved &= restored.SelectedNPCIndex == index && restored.SelectedAIMode == mode
                && restored.SelectedCondition == condition && restored.SelectedDurationSeconds == original.SelectedDurationSeconds
                && restored.SelectedHealthPercent == original.SelectedHealthPercent;
        }
        Assert(controlsPreserved, "all AI and condition modes, duration bounds and health settings roundtrip for every entry");
    }

    private static void CheckValidation()
    {
        int savedX = Main.maxTilesX, savedY = Main.maxTilesY;
        try
        {
            Main.maxTilesX = Main.maxTilesY = 1024;
            var player = new Player { active = true, dead = false, whoAmI = 0, width = 20, height = 40 };
            player.Center = new Vector2(4000f);
            bool Valid(int index, Vector2 position, DerpyRodAIMode mode = DerpyRodAIMode.Aggressive,
                DerpyRodCondition condition = DerpyRodCondition.None, int duration = 10, int health = 100) =>
                (bool)Call("IsValidRequest", player, position, index, mode, condition, duration, health);
            Assert(Enumerable.Range(0, DerpyRodUISystem.NPCOptionCount).All(i => Valid(i, player.Center)), "existing packet validator accepts every catalog index");
            Assert(Enum.GetValues<DerpyRodAIMode>().All(mode => Valid(67, player.Center, mode: mode))
                && !Valid(67, player.Center, mode: (DerpyRodAIMode)8),
                "packet validation accepts all eight AI modes including Sentry and rejects the next undefined value");
            Assert(new[] { -1, DerpyRodUISystem.NPCOptionCount, 255, int.MaxValue }.All(i => !Valid(i, player.Center)), "packet validator rejects indices outside the catalog");
            Assert(!Valid(6, player.Center, mode: (DerpyRodAIMode)255)
                && !Valid(7, player.Center, condition: (DerpyRodCondition)255)
                && !Valid(8, player.Center, duration: 0) && !Valid(8, player.Center, duration: 301)
                && !Valid(6, player.Center, health: 99), "AI, condition, duration and health validation remains enforced");
            Assert(!Valid(6, new Vector2(float.NaN, 4000f)) && !Valid(7, new Vector2(4000f, float.PositiveInfinity))
                && !Valid(8, player.Center + new Vector2(2401f, 0f)) && !Valid(6, new Vector2(-3000f)),
                "existing position guards reject nonfinite, distant and out-of-world requests");
        }
        finally { Main.maxTilesX = savedX; Main.maxTilesY = savedY; }
    }

    private static void CheckNativeDefaults()
    {
        bool savedServer = Main.dedServ;
        try
        {
            Main.dedServ = true;
            foreach (int index in Enumerable.Range(0, DerpyRodUISystem.NPCOptionCount)
                .Where(i => i >= 9 || DerpyRodUISystem.IsBossNPCIndex(i)))
            {
                int netId = DerpyRodUISystem.GetNPCType(index);
                var npc = new NPC();
                npc.SetDefaults(netId);
                Assert(npc.netID == netId && npc.type > 0 && npc.width > 0 && npc.height > 0 && npc.lifeMax > 0,
                    DerpyRodUISystem.GetNPCName(index) + " initializes its native variant and stats");
                // Eater of Worlds sets its boss flag on the final dying segment,
                // rather than on the head's initial native defaults.
                if (netId == NPCID.EaterofWorldsHead)
                    Assert(npc.aiStyle == 6 && !npc.boss, "Eater of Worlds initializes its native split-worm head defaults");
                else if (DerpyRodUISystem.IsBossNPCIndex(index))
                    Assert(npc.boss, DerpyRodUISystem.GetNPCName(index) + " initializes as a boss");
            }
        }
        finally { Main.dedServ = savedServer; }
    }

    private static byte[] Payload()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)(DerpyRodUISystem.NPCOptionCount - 1));
        writer.Write((byte)DerpyRodAIMode.Aggressive);
        writer.Write((byte)DerpyRodCondition.None);
        writer.Write((short)10);
        writer.Write((byte)50);
        writer.Write(1600f);
        writer.Write(1700f);
        writer.Write((short)1);
        writer.Flush();
        return stream.ToArray();
    }

    private static void CheckProtocol()
    {
        var names = (IDictionary)typeof(NetworkProfiler).GetField("_knownNames", Hidden).GetValue(null);
        Assert((byte)Network.GetField("PacketId", Hidden).GetRawConstantValue() == 22
            && (string)names[(byte)22] == "DerpyRodSpawnRequest", "existing spawn packet remains ID 22");
        byte[] payload = Payload();
        using (var reader = new BinaryReader(new MemoryStream(payload)))
        {
            LastSentPacketRecord.Begin("DerpyRodSpawnRequest");
            PacketSchema.Replay(22, reader);
            Assert(reader.BaseStream.Position == 16 && LastSentPacketRecord.TotalBytes == 16
                && LastSentPacketRecord.Fields[4].Name == "healthPercent"
                && LastSentPacketRecord.Fields[4].Value == "50"
                && LastSentPacketRecord.Fields[7].Name == "spawnCount"
                && LastSentPacketRecord.Fields[7].Value == "1", "inspector schema includes health and enemy count");
        }
        int savedMode = Main.netMode;
        Player[] savedPlayers = Main.player;
        try
        {
            Main.player = new Player[Main.maxPlayers + 1];
            Main.netMode = NetmodeID.MultiplayerClient;
            using var clientStream = new MemoryStream(payload);
            using var clientReader = new BinaryReader(clientStream);
            Call("HandlePacket", clientReader, 0);
            bool clientRejected = clientStream.Position == 0
                && (int)Call("SpawnOnServer", null, Vector2.Zero, 8, DerpyRodAIMode.Aggressive, DerpyRodCondition.None, 10, 100) == -1;
            Main.netMode = NetmodeID.Server;
            for (int length = 0; length <= payload.Length; length++)
            {
                using var stream = new MemoryStream(payload, 0, length);
                using var reader = new BinaryReader(stream);
                Call("HandlePacket", reader, 0);
                if (length == payload.Length && stream.Position != 16)
                    throw new InvalidOperationException("Packet 22 reader did not consume the index, controls and position payload.");
            }
            foreach (int sender in new[] { -1, Main.maxPlayers })
            {
                using var stream = new MemoryStream(payload);
                using var reader = new BinaryReader(stream);
                Call("HandlePacket", reader, sender);
                if (stream.Position != 0) throw new InvalidOperationException("Invalid sender reached packet parsing.");
            }
            Assert(clientRejected, "client, truncated and invalid-sender requests are rejected; full payload consumes sixteen bytes");
        }
        finally { Main.netMode = savedMode; Main.player = savedPlayers; }

        var schemas = (IDictionary)typeof(PacketSchema).GetField("_schemas", Hidden).GetValue(null);
        Assert(!names.Contains((byte)23) && !schemas.Contains((byte)23)
            && typeof(DerpyRod).Assembly.GetType("SariaMod.Netcode.TestingStaffNPCNetworking") == null,
            "retired packet 23 has no helper, profiler entry or outgoing schema");
    }

    public static void Run()
    {
        passed = 0;
        CheckCatalog();
        CheckNativeDefaults();
        CheckValidation();
        CheckProtocol();
        Console.WriteLine($"Passed {passed} Derpy Rod NPC checks.");
    }
}
