using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static readonly Type BeamVisual = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaBeamSpriteVisual", true);
    private static readonly string[] BeamSpriteNames = { "Center", "Body1", "Body2", "End", "End2", "End3", "Impact", "Impact2", "Impact3" };
    private static Asset<Texture2D>[] BeamSprites => (Asset<Texture2D>[])BeamVisual.GetField("Textures", All).GetValue(null);

    private static void LoadBeamSprites(GraphicsDevice device, List<Texture2D> textures)
    {
        for (int i = 0; i < BeamSpriteNames.Length; i++)
        {
            using var file = File.OpenRead($"Items/Ruby/RovaBeam{BeamSpriteNames[i]}.png");
            Texture2D texture = Texture2D.FromStream(device, file);
            textures.Add(texture); BeamSprites[i] = Asset(texture);
        }
    }

    private static void CheckBeamSpriteMotion()
    {
        bool covered = true, entranceFirst = true, visitsAll = true;
        for (int age = 0; age < 144; age++)
        {
            object[] values = { age, 0, 0, 0f, 0f };
            BeamVisual.GetMethod("GetHandoff", All).Invoke(null, values);
            float oldAlpha = (float)values[3], newAlpha = (float)values[4];
            covered &= Math.Max(oldAlpha, newAlpha) == 1f;
            entranceFirst &= oldAlpha == 1f || newAlpha == 1f;
            visitsAll &= (int)values[1] == age / 24 % 3 && (int)values[2] == (age / 24 + 1) % 3;
        }
        Check(covered && entranceFirst && visitsAll,
            "traveling impacts retain their three-sprite fade handoff");
        var headFrames = Enumerable.Range(0, 24).Select(age => (int)BeamVisual.GetMethod("GetHeadFrame", All).Invoke(null, new object[] { age })).ToArray();
        Check(headFrames.SequenceEqual(Enumerable.Range(0, 24).Select(age => age / 4 % 3)),
            "the beam head advances normally every four ticks and loops after twelve ticks");
        float Fade(int age) => (float)BeamVisual.GetMethod("FadeIn", All).Invoke(null, new object[] { age });
        Check(Fade(0) == 0f && Fade(6) == 0.5f && Fade(12) == 1f,
            "the beam and each traveling impact fade in smoothly over twelve ticks");
    }

    private static void RegisterProjectile<T>(int type) where T : ModProjectile, new()
    {
        var instance = new T();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(instance, new Projectile { type = type });
        Console.WriteLine($"Projectile fixture diagnostic: {typeof(T).Name}, requested={type}, actual={instance.Type}");
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, instance);
    }

    private static RovaBeamImpactPulse Pulse(RovaBeam beam, int index = 2)
    {
        var pulse = new RovaBeamImpactPulse();
        var projectile = new Projectile { active = true, whoAmI = index, owner = 0, identity = index + 200 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(pulse, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, pulse);
        pulse.SetDefaults();
        projectile.ai[0] = beam.Projectile.whoAmI;
        projectile.Center = beam.Projectile.Center;
        pulse.OnSpawn(new EntitySource_Parent(beam.Projectile));
        GameMain.projectile[index] = projectile;
        return pulse;
    }

    private static void CheckImpactPulseGameplay()
    {
        int initialized = 0;
        for (int i = 0; i < GameMain.projectile.Length; i++)
            if (GameMain.projectile[i] == null) { GameMain.projectile[i] = new Projectile(); initialized++; }
        Console.WriteLine($"Projectile array diagnostic: initialized {initialized} empty fixture slots");
        RegisterProjectile<RovaBeamImpactPulse>(800);
        RegisterProjectile<Explosion2>(801);
        RegisterProjectile<Explosion>(802);
        RegisterProjectile<Flame>(803);
        RegisterProjectile<Explosion3>(804);
        RegisterProjectile<RovaEmber>(805);
        var fairy = new FairyPlayer();
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(FairyPlayer)).GetProperty("Instance", All).SetValue(null, fairy);
        var owner = new Player { whoAmI = 0, active = true };
        typeof(Player).GetField("modPlayers", All).SetValue(owner, new ModPlayer[] { fairy });
        GameMain.player[0] = owner; GameMain.myPlayer = 0;
        var beam = Beam();
        beam.Projectile.whoAmI = 1; beam.Projectile.Center = new Vector2(800);
        beam.Projectile.damage = 100;
        GameMain.projectile[1] = beam.Projectile;
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", new[] { typeof(IEntitySource), typeof(Vector2),
            typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) });
        var spawned = new List<(int type, int damage, float marker, Vector2 position, float kind)>();
        var spawnVelocities = new List<Vector2>();
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> record =
            (_, position, velocity, type, damage, knockback, player, ai0, ai1) =>
            { spawned.Add((type, damage, ai0, position, ai1)); spawnVelocities.Add(velocity); return 999; };
        HookEndpointManager.Add(spawn, record);
        MethodInfo dustMethod = typeof(Dust).GetMethod("NewDustPerfect", All);
        var ribbonFlames = new List<Dust>();
        Func<Vector2, int, Vector2?, int, Color, float, Dust> emit = (point, type, velocity, alpha, color, scale) =>
        { var dust = new Dust { position = point, velocity = velocity ?? Vector2.Zero, type = type }; ribbonFlames.Add(dust); return dust; };
        HookEndpointManager.Add(dustMethod, emit);
        try
        {
            var update = typeof(RovaBeam).GetMethod("UpdateImpactPulses", All);
            for (int tick = 1; tick <= 360; tick++)
            { Set(beam, "BeamActiveTimer", tick); update.Invoke(beam, new object[] { owner }); }
            Check(spawned.Count == 0, "no traveling impacts spawn without the first fire upgrade");
            fairy.SariaUpgrade11 = true; Set(beam, "BeamActiveTimer", 450); update.Invoke(beam, new object[] { owner });
            Check(spawned.Count == 0, "the permanent-center upgrade alone does not enable traveling impacts");
            fairy.SariaUpgrade10 = true;
            for (int tick = 451; tick <= 720; tick++)
            { Set(beam, "BeamActiveTimer", tick); update.Invoke(beam, new object[] { owner }); update.Invoke(beam, new object[] { owner }); }
            Check(spawned.Count == 3 && spawned.All(p => p.type == 800),
                "the first explosion upgrade launches one impact per ninety ticks without duplicate launches on repeated timer samples");
            GameMain.netMode = NetmodeID.Server; Set(beam, "BeamActiveTimer", 810); update.Invoke(beam, new object[] { owner });
            GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
            Set(beam, "BeamActiveTimer", 900); update.Invoke(beam, new object[] { owner });
            Check(spawned.Count == 3, "the server and observing clients do not duplicate the owning client's impact spawns");
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            var pulse = Pulse(beam);
            Set(pulse, "previousPosition", new Vector2(800)); Set(pulse, "hasPreviousPosition", true);
            pulse.Projectile.Center = new Vector2(818, 800);
            Check(pulse.Colliding(default, new Rectangle(815, 811, 2, 2)) == true
                && pulse.Colliding(default, new Rectangle(815, 818, 2, 2)) == false,
                "the traveling impact hits outside the narrow beam but stays within its twenty-six-pixel diameter");
            Set(beam, "BeamTravelLength", 300f);
            Check(beam.Colliding(default, new Rectangle(850, 807, 2, 2)) == true
                && (float)typeof(RovaBeam).GetField("BeamCollisionWidth", All).GetRawConstantValue() == 26f * 0.65f,
                "the normal beam hitbox matches the Body2 artwork at sixty-five percent size");
            pulse.Projectile.damage = 100;
            pulse.OnHitNPC(new NPC(), 100, 0f, false);
            pulse.OnHitNPC(new NPC(), 100, 0f, false);
            Check(spawned.Count == 4 && spawned[3].type == 804 && spawned[3].marker == -3f && spawned[3].damage == 20
                && spawned[3].kind == pulse.Projectile.rotation
                && pulse.CanDamage() == false && !pulse.Projectile.active,
                "one enemy impact spawns exactly one stationary Explosion3, erupts from its death callback and retires the pulse hitbox");
            Check(((IList)typeof(RovaBeam).GetField("CoreSplashGlobs", All).GetValue(beam)).Count == 14,
                "impact emits the existing molten splash in both directions");
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) pulse.SendExtraAI(writer);
            stream.Position = 0;
            var observer = Pulse(beam, 3);
            using (var reader = new BinaryReader(stream)) observer.ReceiveExtraAI(reader);
            Check((bool)typeof(RovaBeamImpactPulse).GetMethod("MatchesParent", All).Invoke(observer, new object[] { beam }),
                "pulse parent epoch and shot survive network serialization");
            Set(beam, "ShotSequence", 1);
            Check(!(bool)typeof(RovaBeamImpactPulse).GetMethod("MatchesParent", All).Invoke(observer, new object[] { beam }),
                "a pulse cannot attach itself to the next beam shot");
            pulse.Projectile.active = observer.Projectile.active = false;

            GameMain.maxTilesX = GameMain.maxTilesY = 256;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)256, (ushort)256 }, null);
            GameMain.tileSolid[TileID.Stone] = true;
            Set(beam, "BeamTravelLength", 600f);
            pulse = Pulse(beam);
            int launchGlobs = ((IList)typeof(RovaBeam).GetField("CoreSplashGlobs", All).GetValue(beam)).Count;
            for (int tick = 0; tick < 5; tick++) pulse.AI();
            Check(((IList)typeof(RovaBeam).GetField("CoreSplashGlobs", All).GetValue(beam)).Count == launchGlobs + 14,
                "launching a traveling impact produces exactly one extra lava-glob burst from the core");
            Check(ribbonFlames.Count == 40 && ribbonFlames.All(d => d.velocity.X < 0 && d.scale >= 1.29f
                && Math.Abs(d.velocity.Y) >= 1.2f && Math.Abs(Math.Abs(d.position.Y - 800) - 28f * 0.65f) < 0.001f),
                "after clearing the center, both wider rear edges emit larger outward-curling flames every tick");
            var trail = ribbonFlames.Where(d => d.velocity.Y > 0).ToArray();
            Check(trail.Skip(1).Select((d, i) => Vector2.Distance(d.position, trail[i].position)).Max() <= 4.01f,
                "spatial ribbon sampling fills the eighteen-pixel movement gaps while preserving their existing width");
            Check(pulse.Projectile.Center == new Vector2(890, 800) && pulse.Projectile.ai[1] == 90f,
                "the pulse advances along the beam at eighteen pixels per tick");
            beam.Projectile.rotation = MathHelper.PiOver2; pulse.AI();
            Check(Vector2.Distance(pulse.Projectile.Center, new Vector2(800, 908)) < 0.001f,
                "the traveling impact follows the beam when its aim changes");
            pulse.Projectile.active = false; beam.Projectile.rotation = 0f;
            Tile wall = GameMain.tile[56, 50]; wall.HasTile = true; wall.TileType = TileID.Stone;
            pulse = Pulse(beam);
            for (int tick = 0; tick < 10 && pulse.Projectile.ai[1] >= 0; tick++) pulse.AI();
            Console.WriteLine($"Pulse tile diagnostic: center={pulse.Projectile.Center}, state={pulse.Projectile.ai[1]}, explosions={spawned.Count}");
            Check(pulse.Projectile.ai[1] == -1f && Math.Abs(pulse.Projectile.Center.X - 896f) < 0.1f && spawned.Count == 5
                && spawned[4].type == 804 && spawned[4].position == pulse.Projectile.Center,
                "the larger swept hitbox spawns exactly one Explosion3 on the actual tile face");
            wall.HasTile = false; pulse.Projectile.active = false;

            int beforeFreeEnd = spawned.Count;
            Set(beam, "BeamTravelLength", 120f);
            pulse = Pulse(beam);
            for (int tick = 0; tick < 12 && pulse.Projectile.active; tick++) pulse.AI();
            var freeEndSpawns = spawned.Skip(beforeFreeEnd).ToArray();
            var embers = freeEndSpawns.Where(p => p.type == 805).ToArray();
            Check(freeEndSpawns.Count(p => p.type == 804) == 1 && embers.Length >= 2 && embers.Length <= 3
                && freeEndSpawns.All(p => p.position == new Vector2(920, 800)),
                "an unobstructed impact erupts once at the beam tip and releases two or three embers at that same point");
            var ember = new RovaEmber();
            var emberProjectile = new Projectile { owner = 0, active = true, type = 805 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(ember, emberProjectile);
            ember.SetDefaults();
            ember.OnSpawn(new EntitySource_Parent(pulse.Projectile));
            Check(emberProjectile.timeLeft == 480 * (emberProjectile.extraUpdates + 1),
                "impact embers receive eight seconds of lifetime with extra-update compensation");
            using var emberStream = new MemoryStream();
            using (var writer = new BinaryWriter(emberStream, System.Text.Encoding.UTF8, true)) ember.SendExtraAI(writer);
            emberStream.Position = 0;
            using (var reader = new BinaryReader(emberStream)) ember.ReceiveExtraAI(reader);
            Check(embers.All(p => p.marker == 0f && p.kind == 0f)
                && Convert.ToInt32(typeof(RovaEmber).GetProperty("SourceKind", All).GetValue(ember)) == 0,
                "free-end embers keep Endpoint metadata through synchronization, outside FallingTile and CenterOverheat counts");
            pulse.Projectile.active = false;

            MethodInfo budget = typeof(EruptionProjectileLimitGlobal).GetMethod("CanSpawn", All);
            for (int i = 10; i < 19; i++)
                GameMain.projectile[i] = new Projectile { active = true, owner = 0, type = 804, whoAmI = i };
            Check((bool)budget.Invoke(null, new object[] { 0, 804 }),
                "nine simultaneous Explosion3 projectiles still allow a tenth for the same player");
            GameMain.projectile[19] = new Projectile { active = true, owner = 0, type = 804, whoAmI = 19 };
            Check(!(bool)budget.Invoke(null, new object[] { 0, 804 })
                && (bool)budget.Invoke(null, new object[] { 1, 804 }),
                "ten Explosion3 projectiles reach the per-player limit without blocking another player");
            for (int i = 10; i <= 19; i++) GameMain.projectile[i].active = false;
            CheckImpactDeathPaths(beam, spawned);
            CheckImpactEmberLifetime(beam);
            CheckBeamEmbers(beam, fairy, spawned);
            CheckMeteorShower(beam, fairy, spawned, spawnVelocities);
            CheckCoreFirePulse(beam, ribbonFlames);
            CheckEmberExplosionVisuals();
        }
        finally { HookEndpointManager.Remove(dustMethod, emit); HookEndpointManager.Remove(spawn, record); beam.Projectile.active = false; GameMain.netMode = 0; GameMain.myPlayer = 0; }
    }

    private static void CaptureSpriteBeam(GraphicsDevice device, SpriteBatch batch, RovaCenter center, IDictionary states, MethodInfo draw)
    {
        using var target = new RenderTarget2D(device, 900, 480, false, SurfaceFormat.Color, DepthFormat.None);
        var beam = Beam(); beam.Projectile.whoAmI = 1; GameMain.projectile[1] = beam.Projectile;
        Set(beam, "BeamTravelLength", 650f);
        Set(center, "BeamFired", true); Set(center, "BeamCooldownTimer", 0); Set(center, "StateTimer", 400);
        Set(states[0], "BeamFadeStartAge", -1); Set(states[0], "Age", 400);
        var pulse = Pulse(beam);
        Set(pulse, "hasPreviousPosition", true); Set(pulse, "age", 18); pulse.Projectile.ai[1] = 260f;
        device.SetRenderTarget(target); device.Clear(new Color(24, 28, 35));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone);
        for (int row = 0; row < 3; row++)
        {
            Set(beam, "BeamActiveTimer", 6 + row * 12);
            Vector2 point = new Vector2(110, 80 + row * 160);
            beam.Projectile.Center = point; pulse.Projectile.Center = point + new Vector2(260, 0);
            draw.Invoke(null, new object[] { center.Projectile, point, beam });
            typeof(RovaBeam).GetMethod("DrawCoreConnectorOverCore", All).Invoke(beam, null);
        }
        batch.End(); device.SetRenderTarget(null);
        using var file = File.Create("Performance/Temporary/Reports/RovaLayeredCore/SpriteBeamStages.png");
        target.SaveAsPng(file, 900, 480);
        pulse.Projectile.active = beam.Projectile.active = false;
    }

    private static void CheckBeamHeadSeam(GraphicsDevice device, SpriteBatch batch)
    {
        using var target = new RenderTarget2D(device, 320, 320, false, SurfaceFormat.Color, DepthFormat.None);
        var beam = Beam(); beam.Projectile.Center = new Vector2(160);
        Set(beam, "BeamActiveTimer", 120);
        Color[] Frame(bool body)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            if (body)
            {
                typeof(RovaBeam).GetMethod("DrawMoltenBeamBody", All).Invoke(beam, new object[] { 1f, 0.65f, 0f, float.MaxValue });
                typeof(RovaBeam).GetMethod("DrawCoreConnectorOverCore", All).Invoke(beam, null);
            }
            typeof(RovaBeam).GetMethod("DrawSpriteHead", All).Invoke(beam, null);
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[320 * 320]; target.GetData(pixels); return pixels;
        }
        foreach (float length in new[] { 24f, 80f, 120f })
        foreach (float angle in new[] { 0f, MathHelper.PiOver2, MathHelper.Pi, MathHelper.PiOver4 })
        {
            beam.Projectile.rotation = angle; Set(beam, "BeamTravelLength", length);
            Color[] full = Frame(true), head = Frame(false);
            int leaks = 0;
            for (int y = 0; y < 320; y++)
            for (int x = 0; x < 320; x++)
            {
                Vector2 relative = new Vector2(x + 0.5f, y + 0.5f) - beam.Projectile.Center;
                float distance = Vector2.Dot(relative, angle.ToRotationVector2());
                if (distance >= length - 8f && distance <= length + 4f && full[y * 320 + x] != head[y * 320 + x]) leaks++;
            }
            Console.WriteLine($"Head seam diagnostic: length={length}, angle={angle}, body pixels around tip={leaks}");
            Check(leaks == 0, "neither body strip protrudes through or beyond the rounded beam head");
        }
        using var colors = new Texture2D(device, 18, 18);
        foreach (float alpha in new[] { 0.5f, 1f })
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaBeamHeatWarp").GetMethod("DrawBody", All).Invoke(null,
                new object[] { 2, new Vector2(160), 0f, 0f, 140f, 0.65f, alpha, 0f, 0f, 6, 6, 1 });
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[320 * 320]; target.GetData(pixels);
            int seams = 0;
            for (int x = 180; x < 290; x++)
            for (int y = 147; y < 174; y++)
                if (pixels[y * 320 + x] != pixels[y * 320 + 179]) seams++;
            Console.WriteLine($"Body repetition diagnostic: alpha={alpha}, varying pixels along uniform stripes={seams}");
            Check(seams == 0, "the repeated body has no shimmer bands at its tile joins, including during fade-in");
        }
        colors.SetData(Enumerable.Range(0, 324).Select(i => i % 18 < 6 ? new Color(146, 0, 0)
            : i % 18 < 12 ? Color.Transparent : new Color(253, 204, 53)).ToArray());
        var previous = BeamSprites[2]; BeamSprites[2] = Asset(colors);
        Color[] Shimmer(int age)
        {
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.RovaBeamHeatWarp").GetMethod("DrawBody", All).Invoke(null,
                new object[] { 2, new Vector2(160), 0f, 0f, 72f, 1f, 1f, 0f, 0f, age, age, 1 });
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[320 * 320]; target.GetData(pixels); return pixels;
        }
        Color[] first = Shimmer(0), same = Shimmer(5), next = Shimmer(6);
        Check(first.SequenceEqual(same) && !first.SequenceEqual(next), "beam colors use the same six-tick flame shimmer cadence as the core");
        Check(first.Where(p => p == new Color(146, 0, 0)).Count() == 72 * 6,
            "the beam's darker red band stays outside the yellow flame shimmer mask");
        BeamSprites[2] = previous;
        ResetFlames();
    }
}
