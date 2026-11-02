using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckLocatorShimmerRendering()
    {
        var pellet = new LocatorPellet();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, new Projectile { type = 580 });
        Register(pellet);
        var loop = new LocatorLoop();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(loop, new Projectile { type = 581 });
        Register(loop);
        Type visualType = typeof(Locator).Assembly.GetType("SariaMod.Items.Strange.LocatorShimmerVisuals", true);
        MethodInfo draw = visualType.GetMethod("Draw", All);
        var rendered = new List<Projectile>();
        Action<object, Projectile> capture = (self, projectile) => rendered.Add(projectile);
        Console.WriteLine($"Locator draw hook: target={draw}, callbackParameters={capture.Method.GetParameters().Length}");
        HookEndpointManager.Add(draw, capture);
        try
        {
            foreach (ModProjectile locator in new ModProjectile[] { new Locator(), new Locator2(), new LocatorLoop() })
            {
                var projectile = new Projectile { active = true, owner = 0, position = new Vector2(1200, 1600),
                    velocity = new Vector2(8, -3), damage = 80, timeLeft = 350 };
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(locator, projectile);
                int before = rendered.Count;
                Color color = Color.White;
                bool drawOriginal = locator.PreDraw(ref color);
                Check(!drawOriginal && rendered.Count == before + 1 && ReferenceEquals(rendered[before], projectile),
                    locator.GetType().Name + " renders the shared psychic shimmer visual and suppresses the old sprite");
                Check(projectile.position == new Vector2(1200, 1600) && projectile.velocity == new Vector2(8, -3)
                    && projectile.damage == 80 && projectile.timeLeft == 350,
                    locator.GetType().Name + " drawing leaves combat and movement state unchanged");
                Console.WriteLine($"Locator visual routing: {locator.GetType().Name} -> psychic shimmer renderer");
            }
        }
        finally { HookEndpointManager.Remove(draw, capture); }

        Check(TestingStaffUISystem.GetProjectileDisplayName(2) == "Psychic Locator"
            && TestingStaffUISystem.GetProjectileDisplayName(3) == "Locator Pellet"
            && TestingStaffUISystem.GetProjectileType(2) == ModContent.ProjectileType<Locator>()
            && TestingStaffUISystem.GetProjectileType(3) == ModContent.ProjectileType<LocatorPellet>(),
            "Testing Staff exposes the updated Psychic Locator directly beside Locator Pellet");
        var fairy = NewOwner();
        TestingStaffUISystem.RestoreSavedSettings(fairy, "Locator", 12, 80);
        Check(fairy.TestingStaffProjectileIndex == 2 && TestingStaffUISystem.GetProjectileName(2) == "Locator",
            "the readable Psychic Locator label preserves existing saved staff selections");
        TestingStaffUISystem.RestoreSavedSettings(fairy, "FlashBarrier", 12, 80);
        Check(fairy.TestingStaffProjectileIndex == 13,
            "existing saved selections follow their names when the loop entry is inserted");
        Check(TestingStaffUISystem.GetProjectileDisplayName(4) == "Psychic Locator Loop"
            && TestingStaffUISystem.GetProjectileType(4) == ModContent.ProjectileType<LocatorLoop>(),
            "the Testing Staff loop choice sits immediately after Locator Pellet");
        CheckLocatorLoopMotion(loop);
        CheckLocatorLoopStaffSpawn(fairy);
        CheckLocatorAccentEmission(visualType);
        CheckLocatorRingAnimation(visualType);
    }

    private static void CheckLocatorRingAnimation(Type visualType)
    {
        var shimmer = new SariaMod.Dusts.PsychicShimmerDust();
        typeof(ModDust).GetProperty("Type", All).SetValue(shimmer, 400);
        Register(shimmer);
        Type shimmerType = shimmer.GetType();
        MethodInfo updateRings = visualType.GetMethod("UpdateRings", All);
        MethodInfo newDust = typeof(Dust).GetMethod("NewDustPerfect", All);
        MethodInfo drawShimmer = visualType.GetMethod("DrawShimmer", All);
        MethodInfo drawTail = typeof(LocatorTrailRenderer).GetMethod("Draw", All);
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) }, null);
        MethodInfo coreLight = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(Vector2), typeof(Vector3) }, null);
        int spawns = 0;
        Func<Vector2, int, Vector2?, int, Color, float, Dust> create = (p, type, v, alpha, color, scale) =>
        {
            var dust = new Dust { active = true, type = type };
            shimmer.OnSpawn(dust); dust.position = p; spawns++; return dust;
        };
        float coreRotation = 0f;
        Action<Projectile, Texture2D, Vector2, int, float, float, float, Color?> captureCore =
            (p, texture, center, frame, scale, rotation, opacity, tint) => coreRotation = rotation;
        Action<Projectile> skipTail = p => { };
        Action<Vector2, float, float, float> skipLight = (p, r, g, b) => { };
        Action<Vector2, Vector3> skipCoreLight = (p, color) => { };
        HookEndpointManager.Add(newDust, create); HookEndpointManager.Add(drawShimmer, captureCore);
        HookEndpointManager.Add(drawTail, skipTail); HookEndpointManager.Add(light, skipLight);
        HookEndpointManager.Add(coreLight, skipCoreLight);
        bool savedServer = GameMain.dedServ, savedMenu = GameMain.gameMenu;
        int savedMode = GameMain.netMode;
        GameMain.dedServ = false; GameMain.gameMenu = false; GameMain.netMode = 0;
        try
        {
            MethodInfo setupFlash = shimmerType.GetMethod("SpawnSetupFlash", All);
            int beforeFlash = spawns;
            setupFlash.Invoke(null, new object[] { new Vector2(500), 12f, 5 });
            Check(spawns - beforeFlash == 6, "pellet absorption keeps its center flash with five scatter particles instead of ten");
            beforeFlash = spawns;
            setupFlash.Invoke(null, new object[] { new Vector2(500), 12f, Type.Missing });
            Check(spawns - beforeFlash == 11, "the default setup flash keeps its original dust count for the barrier");
            foreach (ModProjectile variant in new ModProjectile[] { new Locator(), new Locator2(), new LocatorLoop() })
            foreach (float scale in new[] { 0.5f, 1f, 2f })
            {
                var projectile = new Projectile { active = true, scale = scale, oldPos = new Vector2[100] };
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(variant, projectile);
                object visuals = variant.GetType().GetField("shimmerVisuals", All).GetValue(variant);
                Array rings = null;
                var allDust = new List<Dust>();
                float priorRadius = 0f;
                for (int tick = 0; tick < 216; tick++)
                {
                    Tick((uint)(55000 + tick));
                    projectile.Center = new Vector2(500 + tick * 2, 500 + MathF.Sin(tick * 0.1f) * 80f);
                    visualType.GetField("age", All).SetValue(visuals, tick + 1);
                    updateRings.Invoke(visuals, new object[] { projectile });
                    // The rings are made on their first update.
                    rings ??= (Array)visualType.GetField("rings", All).GetValue(visuals);
                    visualType.GetMethod("DrawVisuals", All).Invoke(visuals, new object[] { projectile, null, null });
                    Near(coreRotation, -tick * MathHelper.TwoPi / 128f, "center keeps its direction with 25 percent slower spin");
                    for (int layer = 0; layer < 2; layer++)
                    {
                        object ring = rings.GetValue(layer);
                        var particles = (Dust[])ring.GetType().GetField("Particles", All).GetValue(ring);
                        if (tick < layer * 36)
                        {
                            Check(particles == null || Array.TrueForAll(particles, d => d == null || !d.active), "second ring retains its staggered birth"); continue;
                        }
                        int ringAge = (tick - layer * 36) % 72;
                        float outerRotation = ringAge * MathHelper.TwoPi / (layer == 0 ? 96f : 120f) + layer * MathHelper.PiOver4;
                        float radius = (20f + 45f * ringAge / 72f) * scale;
                        float halfWidth = 0f, halfHeight = 0f;
                        Check(particles.Length == 28, "ring uses one bounded shell of native shimmer cells");
                        var centers = new List<Vector2>();
                        foreach (Dust dust in particles)
                        {
                            Check(dust.active && dust.type == 400 && dust.customData != null, "rings use real psychic shimmer particles");
                            if (!allDust.Contains(dust)) allDust.Add(dust);
                            Vector2 center = dust.position + new Vector2(7).RotatedBy(dust.rotation) * dust.scale;
                            Vector2 offset = (center - projectile.Center).RotatedBy(-outerRotation);
                            halfWidth = Math.Max(halfWidth, Math.Abs(offset.X));
                            halfHeight = Math.Max(halfHeight, Math.Abs(offset.Y));
                            centers.Add(offset);
                            Near(Math.Abs(offset.X) + Math.Abs(offset.Y) * 0.75f, radius,
                                "all particle centers lie on straight pointed diamond sides");
                            Check(dust.frame.Y == (ringAge / 12 % 4) * 22, "native frame animation remains active");
                            float expectedAlpha = ringAge < 6 ? ringAge / 6f : 1f - Math.Max(0f, (ringAge - 36) / 36f);
                            Check(Math.Abs(shimmer.GetAlpha(dust, Color.White).Value.A / 255f - expectedAlpha) < 0.005f, "native shimmer fade remains active");

                            Vector2 movement = new Vector2(37f, -11f);
                            projectile.Center += movement;
                            shimmer.Update(dust);
                            if (dust.active)
                            {
                                Vector2 updatedCenter = dust.position + new Vector2(7).RotatedBy(dust.rotation) * dust.scale;
                                Check(Vector2.Distance(updatedCenter, center + movement) < 0.002f,
                                    "native dust follows the head after extra projectile movement");
                            }
                            projectile.Center -= movement;
                        }
                        Near(halfWidth, radius, "diamond keeps its original outward width");
                        Near(halfHeight, radius * 4f / 3f, "diamond has taller pointed proportions instead of square proportions");
                        for (int i = 0; i < centers.Count; i++)
                        {
                            int next = (i + 1) % centers.Count;
                            float nativePitch = MathF.Sqrt(2f) * 11f * particles[i].scale;
                            Near(Vector2.Distance(centers[i], centers[next]), nativePitch,
                                "every neighbor uses the native shimmer lattice pitch, including corners");
                            if (ringAge >= 24 && i % 7 != 6)
                            {
                                float edge = (centers[next] - centers[i]).ToRotation() + outerRotation;
                                float difference = MathHelper.WrapAngle(edge - particles[i].rotation - MathHelper.PiOver4);
                                // Update above advances the native pose but leaves the ring's rotation unchanged.
                                Near(difference, 0f, "native shimmer edges follow each side without notches");
                            }
                        }
                        if (layer == 0)
                        {
                            if (ringAge > 0) Check(radius > priorRadius, "ring expands throughout its lifetime");
                            else Near(radius, 20f * scale, "wave restarts beside the center");
                            priorRadius = radius;
                        }
                    }
                }
                variant.Kill(0);
                Check(allDust.TrueForAll(d => !d.active), "death retires owned rings without orphan particles");
            }
            Console.WriteLine($"Locator native rings: {spawns} particles; all variants, scales, independent spin, pointed outline, native spacing, animation and cleanup verified.");
        }
        finally
        {
            HookEndpointManager.Remove(newDust, create); HookEndpointManager.Remove(drawShimmer, captureCore);
            HookEndpointManager.Remove(drawTail, skipTail); HookEndpointManager.Remove(light, skipLight);
            HookEndpointManager.Remove(coreLight, skipCoreLight);
            GameMain.dedServ = savedServer; GameMain.gameMenu = savedMenu; GameMain.netMode = savedMode;
        }
    }

    private static void CheckLocatorAccentEmission(Type visualType)
    {
        bool savedServer = GameMain.dedServ, savedMenu = GameMain.gameMenu;
        int savedMode = GameMain.netMode;
        GameMain.dedServ = false; GameMain.gameMenu = false; GameMain.netMode = 0;
        object visuals = Activator.CreateInstance(visualType, true);
        MethodInfo update = visualType.GetMethod("Update", All);
        MethodInfo ringsUpdate = visualType.GetMethod("UpdateRings", All);
        Action<object, Projectile> skipRings = (self, p) => { };
        HookEndpointManager.Add(ringsUpdate, skipRings);
        MethodInfo loose = typeof(SariaMod.Dusts.PsychicShimmerDust).GetMethod("TrySpawnLoose", All);
        MethodInfo smallTriangle = typeof(Locator).Assembly.GetType("SariaMod.Items.Strange.LocatorLightShapeVisuals")
            .GetMethod("SpawnSmallDustTriangle", All);
        MethodInfo lightningMethod = smallTriangle.DeclaringType.GetMethod("SpawnLightningDust", All);
        var positions = new List<Vector2>();
        var smallTriangles = new List<(Vector2 Center, Color Color)>();
        int lightning = 0;
        Func<Vector2, Vector2, float, float, bool> captureLoose = (center, velocity, scale, brightness) =>
        { positions.Add(center); return true; };
        Action<Vector2, Vector2, float, float, Color> skipSmallTriangle = (center, velocity, rotation, size, color) =>
        { smallTriangles.Add((center, color)); };
        Action<Vector2, Vector2, float, float, int, bool> captureLightning = (center, velocity, direction, size, segments, precise) => lightning++;
        HookEndpointManager.Add(loose, captureLoose);
        HookEndpointManager.Add(smallTriangle, skipSmallTriangle);
        HookEndpointManager.Add(lightningMethod, captureLightning);
        try
        {
            var projectile = new Projectile { width = 100, height = 100, Center = new Vector2(700, 700),
                velocity = new Vector2(1.675f, 0f), timeLeft = 500, oldPos = new Vector2[100] };
            for (int i = 0; i < 100; i++) projectile.oldPos[i] = projectile.position - new Vector2(i * 1.675f, 0f);
            for (int tick = 0; tick < 120; tick++)
            {
                Tick((uint)(50000 + tick));
                projectile.timeLeft = 500 - tick * 2;
                update.Invoke(visuals, new object[] { projectile });
                update.Invoke(visuals, new object[] { projectile });
                Check(visualType.GetField("lightShapes", All) == null
                    && typeof(LocatorSmall).GetField("lightShapes", All) == null
                    && smallTriangle.DeclaringType.GetMethod("Draw", All) == null,
                    "large light triangles have no renderer in primary or secondary locators");
                if (tick == 49) Check(lightning == 0, "lightning waits until the normal locator launch phase");
            }
            int onTrail = positions.FindAll(center => Math.Abs(center.Y - 700f) <= 3.01f).Count;
            int outside = positions.FindAll(center => Math.Abs(center.Y - 700f) >= 8.99f).Count;
            Console.WriteLine($"Locator slow trail: emitted={positions.Count}, onTrail={onTrail}, outside={outside}, lightningDust={lightning}");
            Check(positions.Count >= 20 && positions.Count <= 30 && Math.Abs(onTrail - outside) <= 1
                && onTrail + outside == positions.Count,
                "slow loop motion emits a bounded mix of shimmers on the trail and around its glow, once per game tick");
            Check(lightning > 0, "purple lightning is restored after launch");
            Check(smallTriangles.Count == 30, "original small triangles emit every eight AI updates at low speed");
            Check(smallTriangles.Exists(triangle => triangle.Color == Color.LimeGreen)
                && smallTriangles.Exists(triangle => triangle.Color == Color.Cyan)
                && smallTriangles.Exists(triangle => triangle.Color == new Color(200, 100, 255)),
                "original random green, cyan and purple dust triangle colors are restored");
            Check(smallTriangles.Exists(triangle => triangle.Center.X < 606f),
                "original dust triangles use the full trail instead of the shortened replacement range");
            int before = positions.Count;
            GameMain.dedServ = true; Tick(50200);
            update.Invoke(visuals, new object[] { projectile });
            Check(positions.Count == before, "dedicated servers skip locator visual emissions");
        }
        finally
        {
            HookEndpointManager.Remove(ringsUpdate, skipRings);
            HookEndpointManager.Remove(loose, captureLoose);
            HookEndpointManager.Remove(smallTriangle, skipSmallTriangle);
            HookEndpointManager.Remove(lightningMethod, captureLightning);
            GameMain.dedServ = savedServer; GameMain.gameMenu = savedMenu; GameMain.netMode = savedMode;
        }
    }

    private static void CheckLocatorLoopMotion(LocatorLoop loop)
    {
        bool savedServer = GameMain.dedServ;
        GameMain.dedServ = true;
        try
        {
            loop.SetDefaults();
            Vector2 center = new Vector2(1500, 1800);
            loop.Projectile.ai[0] = center.X;
            loop.Projectile.ai[1] = center.Y;
            loop.Projectile.Center = center + new Vector2(64, 0);
            Check(loop.CanDamage() == false && loop.CanCutTiles() == false && !loop.ShouldUpdatePosition()
                && !loop.Projectile.friendly && !loop.Projectile.hostile && !loop.Projectile.tileCollide,
                "the staff loop is a harmless preview with exactly one position update");
            Check(loop.Projectile.timeLeft == 2400 && loop.Projectile.extraUpdates == 1,
                "the preview lasts twenty seconds with its two updates per tick");
            for (int step = 0; step < 240; step++)
            {
                loop.AI();
                Near(Vector2.Distance(loop.Projectile.Center, center), 64f, "loop keeps a fixed small radius");
            }
            Check(Vector2.Distance(loop.Projectile.Center, center + new Vector2(64, 0)) < 0.01f,
                "loop completes one revolution every two seconds");
            for (int step = 0; step < 37; step++) loop.AI();
            var remote = new LocatorLoop();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(remote, new Projectile());
            remote.SetDefaults();
            remote.Projectile.ai[0] = center.X; remote.Projectile.ai[1] = center.Y;
            using var packet = new MemoryStream();
            loop.SendExtraAI(new BinaryWriter(packet));
            packet.Position = 0;
            remote.ReceiveExtraAI(new BinaryReader(packet));
            loop.AI(); remote.AI();
            Near(Vector2.Distance(loop.Projectile.Center, remote.Projectile.Center), 0f,
                "an observer resumes the same circle phase after synchronization");
        }
        finally { GameMain.dedServ = savedServer; }
    }

    private static void CheckLocatorLoopStaffSpawn(SariaMod.FairyPlayer owner)
    {
        int savedPlayer = GameMain.myPlayer;
        int savedMode = GameMain.netMode;
        bool savedServer = GameMain.dedServ;
        foreach (Projectile p in GameMain.projectile) p.active = false;
        GameMain.myPlayer = owner.Player.whoAmI;
        GameMain.netMode = 0;
        GameMain.dedServ = false;
        owner.TestingStaffProjectileIndex = 4;
        var staff = new TestingStaff();
        typeof(ModItem).GetProperty("Entity", All).SetValue(staff, new Item());
        Vector2 cursor = GameMain.MouseWorld;
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int),
                typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        int spawns = 0;
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> capture =
            (source, position, velocity, type, damage, knockback, player, ai0, ai1) =>
            {
                Console.WriteLine($"Loop staff spawn: selection={TestingStaffUISystem.SelectedProjectileIndex}, "
                    + $"type={type}, position={position}, anchor=({ai0},{ai1}), cursor={cursor}, damage={damage}");
                Check(position == cursor + new Vector2(64, 0) && new Vector2(ai0, ai1) == cursor
                    && velocity == Vector2.Zero && damage == 0 && type == ModContent.ProjectileType<LocatorLoop>(),
                    "the staff places a harmless loop around the cursor independently of launch speed");
                spawns++;
                return GameMain.maxProjectiles + 1;
            };
        HookEndpointManager.Add(spawn, capture);
        try
        {
            foreach (int speed in new[] { 0, 4, 100 })
            {
                owner.TestingStaffShootSpeed = speed;
                staff.Shoot(owner.Player, null, owner.Player.Center, Vector2.Zero, 581, 80, 0f);
            }
            Check(spawns == 3, "each staff click produces one loop preview");
        }
        finally
        {
            HookEndpointManager.Remove(spawn, capture);
            GameMain.myPlayer = savedPlayer;
            GameMain.netMode = savedMode;
            GameMain.dedServ = savedServer;
        }
    }
}
