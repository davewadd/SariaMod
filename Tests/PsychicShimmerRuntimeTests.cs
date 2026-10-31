using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Dusts;
using SariaMod.Items;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckPsychicShimmer()
    {
        var shimmer = new PsychicShimmerDust();
        typeof(ModDust).GetProperty("Type", All).SetValue(shimmer, 400);
        Register(shimmer);
        var ring = new PsychicRingDust();
        typeof(ModDust).GetProperty("Type", All).SetValue(ring, 401);
        Register(ring);
        void Clear() => typeof(PsychicShimmerDust).GetMethod("ClearPattern", All).Invoke(null, null);
        Vector2 Snap(Vector2 p)
        {
            object cell = typeof(PsychicShimmerDust).GetMethod("GetCell", All).Invoke(null, new object[] { p });
            return (Vector2)typeof(PsychicShimmerDust).GetMethod("GetCenter", All).Invoke(null, new[] { cell });
        }
        var spawned = new List<Dust>();
        var spawnPositions = new List<Vector2>();
        MethodInfo newDust = typeof(Dust).GetMethod("NewDustPerfect", All);
        Func<Vector2, int, Vector2?, int, Color, float, Dust> create = (p, type, v, alpha, color, scale) =>
        {
            var dust = new Dust { active = true, type = type, position = p + new Vector2(2, 3), velocity = new Vector2(5, 8), scale = 1.25f };
            if (type == 400) shimmer.OnSpawn(dust);
            // Match native NewDustPerfect's assignments AFTER ModDust.OnSpawn.
            dust.position = p;
            dust.velocity = v ?? dust.velocity;
            spawned.Add(dust);
            spawnPositions.Add(p);
            return dust;
        };
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) }, null);
        int lightCalls = 0;
        bool invalidPinkLight = false;
        Action<Vector2, float, float, float> ignoreLight = (p, r, g, b) =>
        {
            RecordBarrierLight(p, r, g, b);
            lightCalls++;
            invalidPinkLight |= r > 0.081f || g > b || b > r;
        };
        HookEndpointManager.Add(newDust, create);
        HookEndpointManager.Add(light, ignoreLight);
        bool savedMenu = GameMain.gameMenu;
        GameMain.gameMenu = false;
        GameMain.dedServ = false;
        try
        {
            Clear();
            Tick(12000);
            Vector2 requested = new Vector2(443.3f, 426.8f);
            Check(PsychicShimmerDust.TrySpawn(requested), "first grid cell accepts a shimmer");
            Dust dust = spawned[0];
            Vector2 center = Snap(requested);
            Check(!PsychicShimmerDust.TrySpawn(center), "another emitter cannot stack a shimmer in the same cell");
            int[] frames = { 0, 1, 2, 3, 0, 1 };
            float lastOpacity = 1f;
            for (int age = 0; age < 72; age++)
            {
                if (age > 0) Check(!shimmer.Update(dust), "custom dust bypasses native gravity and drift");
                Check(dust.active && dust.velocity == Vector2.Zero, "shimmer remains stationary and alive throughout its sequence");
                Check(dust.frame.Y == frames[age / 12] * 22 && dust.frame.Width == 22 && dust.frame.Height == 22,
                    "frame order is 1,2,3,4,1,2 with identical frame dimensions");
                Vector2 renderedCenter = dust.position + new Vector2(7).RotatedBy(dust.rotation) * dust.scale;
                Near(Vector2.Distance(renderedCenter, center), 0f, "native corner-origin drawing keeps the visible center fixed throughout the spin");
                if (age >= 24) Near(dust.rotation, 0f, "third frame and fade sequence remain upright");
                float opacity = shimmer.GetAlpha(dust, Color.Black).Value.A / 255f;
                if (age >= 36) Check(opacity <= lastOpacity, "fourth, first and second frames fade monotonically");
                lastOpacity = opacity;
            }
            shimmer.Update(dust);
            Check(!dust.active && lastOpacity < 0.05f, "fade reaches near zero before retirement");
            Check(PsychicShimmerDust.TrySpawn(center), "expired shimmer releases its grid cell");
            Dust recycled = spawned[^1];
            recycled.customData = null;
            Check(PsychicShimmerDust.TrySpawn(center), "recycled engine slots do not leave stale cell reservations");

            Clear();
            spawned.Clear();
            spawnPositions.Clear();
            Tick(12001);
            var flash = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(flash,
                new Projectile { width = 260, height = 260, position = new Vector2(800, 700) });
            Vector2 barrierCenter = flash.Projectile.Center;
            float lastDistance = -1f;
            for (int tick = 0; tick < 36; tick++)
            {
                Tick((uint)(12001 + tick));
                int before = spawnPositions.Count;
                Call(flash, "UpdateSetupShimmer");
                for (int i = before; i < spawnPositions.Count; i++)
                {
                    Vector2 p = spawnPositions[i];
                    float distance = Vector2.DistanceSquared(p, barrierCenter);
                    if (distance < lastDistance) Console.WriteLine($"Setup radius probe: tick={tick}, previousSquared={lastDistance}, currentSquared={distance}, point={p}, center={barrierCenter}");
                    Check(distance + 0.05f >= lastDistance, "barrier setup emits grid cells from center outward (world-coordinate float tolerance)");
                    Vector2 offset = p - barrierCenter;
                    Near(offset.X / 12.54f, MathF.Round(offset.X / 12.54f), "barrier grid is local and 5 percent smaller");
                    Near(offset.Y / 12.54f, MathF.Round(offset.Y / 12.54f), "barrier rows retain diamond spacing");
                    Check(Vector2.Distance(p, barrierCenter) <= 143.201f,
                        "edge diamonds may protrude slightly but remain within one diamond of the circle");
                    lastDistance = distance;
                }
            }
            int total = spawnPositions.Count;
            var expected = (List<Vector2>)typeof(PsychicShimmerDust).GetMethod("GetBarrierPatternOffsets", All)
                .Invoke(null, new object[] { 130f });
            Check(total == expected.Count && total > 100 && new HashSet<Vector2>(spawnPositions).Count == total,
                "circular setup covers every local cell once, with a feathered circular rim");
            foreach (float radius in new[] { 44f, 130f })
            foreach (Vector2 origin in new[] { barrierCenter, new Vector2(443.3f, 426.8f), new Vector2(-31.1f, -7.8f) })
            {
                var cells = (List<Vector2>)typeof(PsychicShimmerDust).GetMethod("GetCircularPatternCenters", All)
                    .Invoke(null, new object[] { origin, radius });
                for (int ringIndex = 0; ringIndex <= 10; ringIndex++)
                for (int angle = 0; angle < 360; angle += 3)
                {
                    Vector2 point = origin + new Vector2(radius * ringIndex / 10f, 0).RotatedBy(MathHelper.ToRadians(angle));
                    Check(cells.Exists(cell => Math.Abs(point.X - cell.X) + Math.Abs(point.Y - cell.Y) <= 13.201f),
                        $"largest diamond lattice covers circle through its boundary: radius={radius}, ring={ringIndex}, angle={angle}");
                }
                Check(cells.Exists(cell => Vector2.Distance(cell, origin) > radius),
                    "whole edge diamonds are retained rather than clipping to an inset circle");
            }
            flash.Projectile.ai[1] = -1f; // This check covers the two grid passes, without the core-only finish flash.
            for (int i = 0; i < 100; i++) Call(flash, "UpdateSetupShimmer");
            Check(spawnPositions.Count == total, "barrier reveal does not duplicate live cells");
            for (int tick = 0; tick < 300; tick++)
            {
                Tick((uint)(13000 + tick));
                foreach (Dust particle in spawned.ToArray()) if (particle.active) shimmer.Update(particle);
                Call(flash, "UpdateSetupShimmer");
            }
            Check(spawnPositions.Count == total * 2, $"barrier reveal stops after exactly two passes: first={total}, all={spawnPositions.Count}");
            CheckRefinedShimmer(shimmer, spawned, spawnPositions);
            Check(lightCalls > 0 && !invalidPinkLight, "only small pink dust light is submitted, with no green shield light");
            CheckInitialFlashBarrier();
            GameMain.dedServ = true;
            Check(!PsychicShimmerDust.TrySpawn(new Vector2(2000)), "dedicated server does not create visual dust");
        }
        finally
        {
            Clear();
            GameMain.dedServ = true;
            GameMain.gameMenu = savedMenu;
            HookEndpointManager.Remove(newDust, create);
            HookEndpointManager.Remove(light, ignoreLight);
        }
        Console.WriteLine("PASS: psychic shimmer spin/pivot, upright frame sequence, fade, diamond spacing, occupancy and outward barrier reveal.");
    }

    private static void CheckInitialFlashBarrier()
    {
        EnvironmentBuff(new SariaMod.Buffs.Sickness(), 314);
        EnvironmentBuff(new SariaMod.Buffs.BloodmoonBuff(), 315);
        EnvironmentBuff(new SariaMod.Buffs.EclipseBuff(), 316);
        var flash = new FlashBarrier();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(flash, new Projectile { type = 600 });
        Register(flash);
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(float), typeof(float), typeof(float), typeof(float), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        int barriers = 0;
        Vector2 spawnCenter = Vector2.Zero;
        Func<IEntitySource, float, float, float, float, int, int, float, int, float, float, int> record =
            (source, x, y, vx, vy, type, damage, kb, owner, ai0, ai1) =>
            { barriers++; spawnCenter = new Vector2(x, y); Check(type == 600, "startup uses the ordinary FlashBarrier projectile");
                GameMain.projectile[900] = new Projectile { active = true, owner = owner, type = type }; return 900; };
        MethodInfo sound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        VisualSound silent = (in SoundStyle style, Vector2? p) => default;
        HookEndpointManager.Add(spawn, record);
        HookEndpointManager.Add(sound, silent);
        try
        {
            foreach (bool linked in new[] { false, true })
            foreach (int restriction in new[] { 0, 1, 2, 3, 4, 5 })
            {
                var owner = NewOwner();
                owner.LinkCable = linked;
                var saria = NewSaria();
                GameMain.projectile[900].active = false;
                barriers = 0;
                if (restriction == 1) saria.FlashCooldownTimer = 100;
                if (restriction >= 2 && restriction <= 4)
                { owner.Player.buffType[0] = 312 + restriction; owner.Player.buffTime[0] = 100; }
                for (int tick = 0; tick < 89; tick++)
                    Call(saria, "UpdateInitialFlashBarrier", owner.Player, owner, restriction != 5);
                Check(barriers == 0, "startup barrier waits the full 1.5 seconds");
                Call(saria, "UpdateInitialFlashBarrier", owner.Player, owner, restriction != 5);
                Check(barriers == (restriction == 0 ? 1 : 0), "startup respects cooldown, sickness, events and owner authority");
                if (restriction == 0)
                {
                    Check(spawnCenter == (linked ? saria.Projectile.Center : owner.Player.Center), "initial barrier uses the existing player/Saria control context");
                    Check(saria.FlashCooldownTimer == 0 && saria.Projectile.netUpdate, "initial ready core does not consume recharge before a reflection");
                }
                for (int tick = 0; tick < 150; tick++)
                    Call(saria, "UpdateInitialFlashBarrier", owner.Player, owner, restriction != 5);
                Check(barriers == (restriction == 0 ? 1 : 0), "initial setup runs once per Saria spawn");
            }
        }
        finally { GameMain.projectile[900].active = false; HookEndpointManager.Remove(spawn, record); HookEndpointManager.Remove(sound, silent); }
    }
}
