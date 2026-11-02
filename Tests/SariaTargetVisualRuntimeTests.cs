using System;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Gores;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static NPC AimEnemy(int index, Vector2 center, Vector2 velocity, bool frozen = false)
    {
        NPC npc = new NPC { whoAmI = index, type = NPCID.Harpy, active = true, life = 300, lifeMax = 300,
            damage = 10, width = 24, height = 24, noTileCollide = true, noGravity = true, realLife = -1,
            velocity = velocity };
        npc.Center = center;
        if (frozen) { npc.buffType[0] = ModContent.BuffType<EnemyFrozen>(); npc.buffTime[0] = 600; }
        GameMain.npc[index] = npc;
        return npc;
    }

    private static object WaterPlan(Vector2 origin)
    {
        Type planner = typeof(Saria).Assembly.GetType("SariaMod.Items.Sapphire.SariaWaterShotPlanner");
        object[] args = { origin, origin, 108, 1f, null };
        bool valid = (bool)planner.GetMethod("TryPlan", All).Invoke(null, args);
        object plan = args[4];
        Console.WriteLine($"Water plan: valid={valid}, destination={Get<Vector2>(plan, "Destination")}, burst={Get<Vector2>(plan, "BurstCenter")}, useful={Get<int>(plan, "UsefulHits")}, direct={Get<int>(plan, "DirectHits")}, tick={Get<int>(plan, "BurstTick")}, tile={Get<bool>(plan, "TileImpact")}");
        return plan;
    }

    private static void ClearAimEnemies()
    {
        foreach (NPC npc in GameMain.npc) npc.active = false;
    }

    private static void CheckNewTargetAndVisualRules()
    {
        // These pin the original planner; the DEBUG planner has its own checks
        // (SariaWaterFastPlannerRuntimeTests.cs).
        bool savedDebug = SetWaterDebug(false);
        try { CheckNewTargetAndVisualRulesOriginal(); }
        finally { SetWaterDebug(savedDebug); }
    }

    private static void CheckNewTargetAndVisualRulesOriginal()
    {
        var frozen = new EnemyFrozen();
        typeof(ModBuff).GetProperty("Type", All).SetValue(frozen, 320);
        Register(frozen);
        ResetTiles(); ClearAimEnemies();
        Vector2 origin = new Vector2(1600, 1600);
        AimEnemy(0, origin + new Vector2(90, 0), Vector2.Zero, true);
        AimEnemy(1, origin + new Vector2(260, -230), new Vector2(1, -0.2f));
        object fresh = WaterPlan(origin);
        Check(Get<int>(fresh, "UsefulHits") == 1 && Get<Vector2>(fresh, "Destination").Y < origin.Y - 100,
            "a valid fresh flying enemy takes priority over a nearer frozen enemy");
        ClearAimEnemies();
        AimEnemy(0, origin + new Vector2(170, 0), Vector2.Zero, true);
        object finisher = WaterPlan(origin);
        Check(Get<int>(finisher, "DirectHits") == 1, "all-frozen fallback requires direct ball damage");
        for (int y = 20; y < 230; y++) { Tile tile = GameMain.tile[106, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
        Check(Get<int>(WaterPlan(origin), "UsefulHits") == 0, "a frozen enemy across a wall cannot attract an ice-burst-only shot");
        GameMain.npc[0].buffType[0] = 0;
        object wall = WaterPlan(origin);
        Check(Get<int>(wall, "UsefulHits") == 1 && Get<bool>(wall, "TileImpact"),
            "a fresh enemy behind a thin wall can be reached by the real collision-point burst");
        GameMain.npc[0].Center = origin + new Vector2(600, 0);
        Check(Get<int>(WaterPlan(origin), "UsefulHits") == 0, "a wall impact cannot claim enemies beyond the burst radius");

        ResetTiles(); ClearAimEnemies();
        for (int x = 20; x < 230; x++) { Tile tile = GameMain.tile[x, 104]; tile.HasTile = true; tile.TileType = TileID.Stone; }
        AimEnemy(0, origin + new Vector2(-270, -80), new Vector2(-2, -0.5f));
        AimEnemy(1, origin + new Vector2(270, -80), new Vector2(2, -0.5f));
        AimEnemy(2, origin + new Vector2(0, -220), new Vector2(0, -3));
        object floor = WaterPlan(origin);
        Check(Get<int>(floor, "UsefulHits") == 3 && Get<bool>(floor, "TileImpact") && Get<Vector2>(floor, "BurstCenter").Y > origin.Y,
            "spread-out nearby flyers favor a fast floor burst before they escape");

        ResetTiles(); ClearAimEnemies();
        AimEnemy(0, origin + new Vector2(400, -260), new Vector2(-0.9f, 0.6f));
        AimEnemy(1, origin + new Vector2(490, -230), new Vector2(-1.4f, 0.2f));
        AimEnemy(2, origin + new Vector2(410, -330), new Vector2(-0.3f, 0.8f));
        Check(Get<int>(WaterPlan(origin), "UsefulHits") == 3, "moving airborne cluster can be covered by a direct or waiting placement");
        ClearAimEnemies();
        AimEnemy(0, origin + new Vector2(-600, 0), new Vector2(2, 0));
        AimEnemy(1, origin + new Vector2(600, 0), new Vector2(-2, 0));
        object waiting = WaterPlan(origin);
        Check(Get<int>(waiting, "UsefulHits") == 2 && Get<int>(waiting, "DirectHits") == 0
            && Get<int>(waiting, "BurstTick") == 133 && !Get<bool>(waiting, "TileImpact"),
            "converging enemies favor an air placement that waits for the unchanged natural burst");
        ClearAimEnemies();
        var chilled = AimEnemy(0, origin + new Vector2(170, 0), Vector2.Zero);
        FrozenNPCVisualManager.MarkNPCAsChilledLocal(0);
        for (int y = 20; y < 230; y++) { Tile tile = GameMain.tile[106, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
        Check(Get<int>(WaterPlan(origin), "UsefulHits") == 0, "already chilled enemies do not attract wall-burst-only shots");
        ResetTiles();
        Check(Get<int>(WaterPlan(origin), "DirectHits") == 1, "chilled enemies remain valid direct high-damage targets");
        ClearAimEnemies();
        CheckPlannedArrivalAndSync();
        CheckSharedSariaAggro();
        CheckFeetFade();
        ResetTiles(); ClearAimEnemies();
        foreach (Projectile p in GameMain.projectile) p.active = false;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        Console.WriteLine("PASS: water placement, frozen/chilled priorities, arrival clock, projectile sync, shared aggro and feet fading.");
    }

    private static IceImbuedWaterBall PlannedBall()
    {
        var ball = new IceImbuedWaterBall();
        var p = new Projectile { active = true, owner = 0, type = 502, width = 56, height = 56, timeLeft = 108, scale = 1f };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(ball, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, ball);
        var attachment = new SariaAttackAttachmentGlobalProjectile();
        Register(attachment);
        FieldInfo globals = typeof(Projectile).GetField("globalProjectiles", All);
        Type entryType = globals.FieldType.GetElementType();
        Array entries = Array.CreateInstance(entryType, 1);
        entries.SetValue(Activator.CreateInstance(entryType, All, null, new object[] { (ushort)0, attachment }, null), 0);
        globals.SetValue(p, entries);
        p.Center = new Vector2(1200, 1200);
        return ball;
    }

    private static void CheckPlannedArrivalAndSync()
    {
        var ball = PlannedBall();
        Vector2 marker = ball.Projectile.Center + new Vector2(53, 17);
        Call(ball, "SetPlannedDestination", marker);
        Set(ball, "releaseCommitted", true);
        Set(ball, "lifecycleInitialized", true);
        for (int tick = 0; tick < 20; tick++)
        {
            int before = ball.Projectile.timeLeft;
            Call(ball, "UpdatePlannedDestination");
            Check(ball.Projectile.timeLeft == before && !(bool)typeof(WaterBall).GetProperty("IsExpiring", All).GetValue(ball), "travel/arrival never changes the burst timer");
            ball.Projectile.position += ball.Projectile.velocity;
            ball.Projectile.timeLeft--;
        }
        Near(Vector2.Distance(ball.Projectile.Center, marker), 0f, "ball reaches its exact marker without overshooting");
        Near(ball.Projectile.velocity.Length(), 0f, "ball waits at its marker");
        using var memory = new MemoryStream();
        ball.SendExtraAI(new BinaryWriter(memory));
        memory.Position = 0;
        var remote = PlannedBall();
        remote.ReceiveExtraAI(new BinaryReader(memory));
        Check(memory.Position == memory.Length, "planned destination packet is consumed exactly");
        Check(Get<bool>(remote, "hasPlannedDestination") && Get<bool>(remote, "reachedPlannedDestination"), "late observer receives both marker and arrival state");
        Near(Vector2.Distance(Get<Vector2>(remote, "plannedDestination"), marker), 0f, "marker survives full projectile ExtraAI round trip");
        var ordinary = PlannedBall();
        Set(ordinary, "releaseCommitted", true);
        ordinary.Projectile.velocity = new Vector2(6, 2);
        Call(ordinary, "UpdatePlannedDestination");
        Check(ordinary.Projectile.velocity == new Vector2(6, 2) && ordinary.Projectile.timeLeft == 108,
            "ordinary/manual water balls retain their original motion and lifetime");
    }

    private static void CheckSharedSariaAggro()
    {
        ResetTiles();
        var owner = NewOwner();
        var saria = NewSaria();
        Register(saria);
        GameMain.projectile[0] = saria.Projectile;
        saria.Projectile.Center = new Vector2(1500, 1550);
        NPC npc = AimEnemy(0, new Vector2(1400, 1600), Vector2.Zero);
        npc.noTileCollide = false;
        npc.aiStyle = 14;
        var rod = new DerpyRodGlobalNPC { IsDerpyRodSpawned = true, AIMode = DerpyRodAIMode.Sentry };
        Register(rod);
        Set(rod, "originalAIStyle", 14);
        Set(rod, "guardPosition", npc.Center);
        FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
        Array entries = Array.CreateInstance(globals.FieldType.GetElementType(), 1);
        entries.SetValue(Activator.CreateInstance(globals.FieldType.GetElementType(), All, null, new object[] { (ushort)0, rod }, null), 0);
        globals.SetValue(npc, entries);
        var global = new FairyGlobalNPC();
        owner.Player.Center = new Vector2(1700, 1600);
        owner.Player.velocity = new Vector2(2, 3);
        for (int y = 20; y < 230; y++) { Tile tile = GameMain.tile[100, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
        Vector2 realPosition = owner.Player.position;
        foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient, NetmodeID.Server })
        {
            GameMain.netMode = mode;
            Check(global.PreAI(npc), "global anchor preserves native AI execution");
            Near(Vector2.Distance(owner.Player.Center, saria.Projectile.Center), 0f, "blocked player plus visible Saria redirects below 500 pixels");
            Call(rod, "PrepareSentryAI", npc);
            Check(npc.target == 0, "unchanged Sentry native target selection sees the shared anchor");
            new FairyGlobalNPC().PostAI(npc);
            Check(owner.Player.position == realPosition && owner.Player.velocity == new Vector2(2, 3), "player state is restored, including after GlobalNPC replacement");
        }
        npc.noTileCollide = true;
        global.PreAI(npc);
        Check(owner.Player.position == realPosition, "tile-phasing enemies do not use the blocked-line-of-sight exception");
        global.PostAI(npc);
        owner.Player.Center = new Vector2(2300, 1600);
        realPosition = owner.Player.position;
        global.PreAI(npc);
        Near(Vector2.Distance(owner.Player.Center, saria.Projectile.Center), 0f, "original distance rule still works for tile-phasing enemies and Sentries");
        global.PostAI(npc);
        rod.AIMode = DerpyRodAIMode.Follow;
        global.PreAI(npc);
        Check(owner.Player.position == realPosition, "explicit friendly rod commands keep their original targets");
        global.PostAI(npc);
    }

    private static void CheckFeetFade()
    {
        var saria = NewSaria();
        float previous = 1f;
        for (int i = 0; i < 90; i++)
        {
            Call(saria, "UpdatePsychicFeetOpacity", true);
            float next = Get<float>(saria, "psychicFeetOpacity");
            Check(next <= previous && previous - next < 0.081f, "rest transparency fades smoothly without a pop");
            previous = next;
        }
        Near(previous, 0.18f, "resting feet are slightly more visible than the previous twelve percent");
        var color = new Color(200, 170, 230, 240);
        Color FeetColor() => (Color)typeof(Saria).GetMethod("ResolvePsychicFeetColor", All).Invoke(null,
            new object[] { saria.Projectile, color });
        Check(FeetColor() != color * previous, "resting feet blend toward the flat rings' pink");
        saria.Projectile.velocity = new Vector2(0.2f, 0);
        saria.Projectile.frame = 36;
        for (int i = 0; i < 45; i++)
        {
            Call(saria, "UpdatePsychicFeetOpacity", true);
            float next = Get<float>(saria, "psychicFeetOpacity");
            Check(next >= previous && next - previous < 0.15f, "moving feet ramp up gradually");
            previous = next;
        }
        Check(previous > 0.99f, "normal moving visibility returns");
        Check(FeetColor() == color, $"even slow walking restores exactly the original color and alpha: actual={FeetColor()}, original={color}, opacity={previous}");
        saria.Projectile.velocity = Vector2.Zero;
        saria.Projectile.frame = 0;
        for (int i = 0; i < 90; i++) Call(saria, "UpdatePsychicFeetOpacity", false);
        Check(FeetColor() == color, "standing without support rings retains the original feet artwork");
    }
}
