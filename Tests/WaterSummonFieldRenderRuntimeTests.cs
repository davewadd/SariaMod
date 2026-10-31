using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using Terraria;

internal static partial class WaterSummonDrawRuntimeTests
{
    private delegate void SurfaceRecorder(SpriteBatch batch, Effect effect, Texture2D water, Texture2D caustic, Texture2D body,
        Vector2 center, float radius, ulong tick, bool foreground, float opacity, Vector4[] ripples, Projectile source);

    private static void CheckFieldRendering(Type fieldType, SpriteBatch batch)
    {
        Type renderer = typeof(WaterSummonFieldRenderer);
        Type textures = typeof(WaterSummonFieldTextures);
        MethodInfo waterMethod = renderer.GetMethod("GetWaterTexture", All);
        MethodInfo causticMethod = renderer.GetMethod("GetCausticTexture", All);
        MethodInfo effectMethod = renderer.GetMethod("GetFieldEffect", All);
        MethodInfo bodyMethod = renderer.GetMethod("GetBodyTexture", All);
        MethodInfo surfaceMethod = renderer.GetMethod("DrawSurface", All);
        Texture2D nativeWater = Texture(4, 16, 48, 1296);
        Texture2D caustic = Texture(5, 9);
        Func<Texture2D> water = () => nativeWater;
        Func<Texture2D> spots = () => caustic;
        Func<Texture2D> body = () => Terraria.GameContent.TextureAssets.Projectile[300].Value;
        Func<Effect> effect = () => null;
        var surfaces = new List<(Texture2D Water, Texture2D Caustic, Vector2 Center, float Radius, ulong Tick, bool Front, float Opacity)>();
        SurfaceRecorder capture = (batch, effect, water, caustic, body, center, radius, tick, foreground, opacity, ripples, source)
            => surfaces.Add((water, caustic, center, radius, tick, foreground, opacity));
        Vector2 oldScreen = Main.screenPosition;
        int oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
        object oldClock = typeof(Main).GetField("_gameUpdateCount", All).GetValue(null);
        HookEndpointManager.Add(waterMethod, water);
        HookEndpointManager.Add(causticMethod, spots);
        HookEndpointManager.Add(effectMethod, effect);
        HookEndpointManager.Add(bodyMethod, body);
        HookEndpointManager.Add(surfaceMethod, capture);
        try
        {
            Main.screenPosition = new Vector2(1100, 900);
            Main.screenWidth = Main.screenHeight = 1400;
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, (uint)45);
            CheckWaterRecolor(textures);
            var frame = (Func<ulong, int>)renderer.GetMethod("GetWaterFrame", All).CreateDelegate(typeof(Func<ulong, int>));
            Check(frame(0) == 0 && frame(10) == 1 && frame(159) == 15 && frame(160) == 0,
                "continuous field retains native water animation timing");
            foreach (float diameter in new[] { 500f, 1000f })
            {
                surfaces.Clear();
                DrawCommand[] field = Draw(fieldType, diameter / 56f, batch);
                Check(field.Length == 0 && surfaces.Count == 2 && !surfaces[0].Front && surfaces[1].Front,
                    "field " + diameter + " submits only one continuous surface at each original world stage");
                Check(surfaces.All(s => s.Water == nativeWater && s.Caustic == caustic && Math.Abs(s.Radius * 2f - diameter - 4f) < 0.001f)
                    && Math.Abs(Main.projectile[20].scale * 56f - diameter) < 0.001f,
                    "field " + diameter + " adds two visual pixels per edge without changing its physics radius");
                Check(surfaces.All(s => s.Center == new Vector2(700, 700) && s.Tick == 45 && s.Opacity == 1f),
                    "field " + diameter + " keeps pulse anchor, clock and complete active coverage");
            }
            Projectile expiring = Attach(fieldType, 21, 300, 72);
            expiring.scale = 500f / 56f;
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(expiring.ModProjectile, true);
            typeof(WaterBall).GetField("expirationTimer", All).SetValue(expiring.ModProjectile, 21);
            MethodInfo draw = renderer.GetMethod("Draw", All);
            surfaces.Clear();
            foreach (bool foreground in new[] { false, true })
                draw.Invoke(null, new object[] { expiring, batch, Color.White, foreground });
            Check(surfaces.Count == 2 && surfaces.All(s => Math.Abs(s.Opacity - 0.5f) < 0.001f),
                "expiration fades both continuous shader passes together");
            surfaces.Clear();
            typeof(WaterBall).GetField("expirationTimer", All).SetValue(expiring.ModProjectile, 28);
            draw.Invoke(null, new object[] { expiring, batch, Color.White, true });
            Check(surfaces.Count == 0, "completed surface fade leaves only the existing droplet burst");
            CheckFieldExpirationDroplets(fieldType, textures);
            Main.screenPosition = new Vector2(10000, 10000);
            surfaces.Clear();
            Draw(fieldType, 1000f / 56f, batch);
            Check(surfaces.Count == 0, "offscreen field submits no shader work");
        }
        finally
        {
            HookEndpointManager.Remove(surfaceMethod, capture);
            HookEndpointManager.Remove(effectMethod, effect);
            HookEndpointManager.Remove(bodyMethod, body);
            HookEndpointManager.Remove(causticMethod, spots);
            HookEndpointManager.Remove(waterMethod, water);
            Main.screenPosition = oldScreen;
            Main.screenWidth = oldWidth;
            Main.screenHeight = oldHeight;
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, oldClock);
        }
    }
    private static void CheckFieldExpirationDroplets(Type fieldType, Type textures)
    {
        Type visualType = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterBallExpirationVisual", true);
        MethodInfo create = visualType.GetMethod("Create", All);
        MethodInfo draw = visualType.GetMethod("Draw", All);
        MethodInfo update = visualType.GetMethod("Update", All);
        MethodInfo composite = visualType.GetMethod("DrawComposite", All);
        FieldInfo globList = visualType.GetField("globs", All);
        Type globType = visualType.GetNestedType("Glob", All);
        FieldInfo radiusField = globType.GetField("radius", All);
        FieldInfo outer = globType.GetField("outerColor", All);
        FieldInfo deep = globType.GetField("deepColor", All);
        Color fieldLight = (Color)textures.GetField("LightWater", All).GetValue(null);
        Color fieldDark = (Color)textures.GetField("DarkWater", All).GetValue(null);
        Projectile normal = Attach(typeof(WaterBall), 22, 300, 73);
        Projectile core = Attach(typeof(WaterSummon), 23, 300, 73);
        Projectile field = Attach(fieldType, 24, 300, 73);
        normal.scale = core.scale = 1f;
        field.scale = 500f / 56f;
        object normalVisual = create.Invoke(null, new object[] { normal });
        object coreVisual = create.Invoke(null, new object[] { core });
        object fieldVisual = create.Invoke(null, new object[] { field });
        object[] Globs(object visual) => ((System.Collections.IEnumerable)globList.GetValue(visual)).Cast<object>().ToArray();
        Check(Globs(normalVisual).Length == 31 && Globs(coreVisual).Length == 31 && Globs(fieldVisual).Length == 109,
            "field removal produces 109 large droplets while ordinary balls and the small core retain 31");
        Check(Globs(fieldVisual).All(glob => (Color)outer.GetValue(glob) == fieldLight && (Color)deep.GetValue(glob) == fieldDark)
            && Globs(normalVisual).All(glob => (Color)outer.GetValue(glob) != fieldLight && (Color)deep.GetValue(glob) != fieldDark),
            "field droplets use both requested water-ball blues while ordinary expiration colors remain unchanged");
        int compositeCalls = 0;
        Action<Projectile, Color, float, float, float, float> captureComposite = (_, _, _, _, _, _) => compositeCalls++;
        HookEndpointManager.Add(composite, captureComposite);
        try
        {
            draw.Invoke(normalVisual, new object[] { normal, Color.White, 1f, 1f, 0f, 0f });
            draw.Invoke(coreVisual, new object[] { core, Color.White, 1f, 1f, 0f, 0f });
            Check(compositeCalls == 2, "ordinary ball and small-core expiration retain their original layered composite");
            draw.Invoke(fieldVisual, new object[] { field, Color.White, field.scale, 1f, 0f, 0f });
            Check(compositeCalls == 2, "field expiration skips the obsolete enlarged water-ball composite entirely");
        }
        finally
        {
            HookEndpointManager.Remove(composite, captureComposite);
        }
        for (int age = 0; age < 14; age++)
        {
            update.Invoke(normalVisual, new object[] { normal, 1.14f });
            update.Invoke(fieldVisual, new object[] { field, field.scale * 1.14f });
        }
        float[] normalRadii = Globs(normalVisual).Select(glob => (float)radiusField.GetValue(glob)).ToArray();
        float[] fieldRadii = Globs(fieldVisual).Select(glob => (float)radiusField.GetValue(glob)).ToArray();
        Check(fieldRadii.All(radius => radius >= 7f * 1.14f - 0.001f && radius <= 12f * 1.14f + 0.001f)
            && fieldRadii.Min() > normalRadii.Max(),
            "formed field droplets stay within enlarged seven-to-twelve-pixel radii plus the normal swell");
        field.scale = 1000f / 56f;
        object cloudVisual = create.Invoke(null, new object[] { field });
        for (int age = 0; age < 14; age++) update.Invoke(cloudVisual, new object[] { field, field.scale * 1.14f });
        float[] cloudRadii = Globs(cloudVisual).Select(glob => (float)radiusField.GetValue(glob)).ToArray();
        Check(cloudRadii.Length == 109 && cloudRadii.Zip(fieldRadii).All(pair => Math.Abs(pair.First - pair.Second) < 0.001f),
            "thundercloud field spreads its burst farther without scaling each droplet into an oversized water ball");
    }

    private static void CheckFieldSurfaceReactions(Type fieldType)
    {
        Player[] savedPlayers = Main.player;
        NPC[] savedNpcs = Main.npc;
        Projectile[] savedProjectiles = Main.projectile;
        var lights = new List<(int X, int Y, Vector3 Color)>();
        MethodInfo lightMethod = typeof(Lighting).GetMethod("AddLight", new[] {
            typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        Action<int, int, float, float, float> light = (x, y, r, g, b) => lights.Add((x, y, new Vector3(r, g, b)));
        HookEndpointManager.Add(lightMethod, light);
        try
        {
            Main.player = Enumerable.Range(0, Main.maxPlayers).Select(_ => new Player()).ToArray();
            Main.npc = Enumerable.Range(0, Main.maxNPCs).Select(_ => new NPC()).ToArray();
            Main.projectile = Enumerable.Range(0, Main.maxProjectiles + 1).Select(_ => new Projectile()).ToArray();
            Projectile core = Attach(typeof(WaterSummon), 20, 300, 71);
            Projectile field = Attach(fieldType, 21, 300, 72);
            field.ai[0] = core.identity;
            float radius = (float)typeof(WaterSummon).GetProperty("WaterFieldScale", All).GetValue(core.ModProjectile) * 28f;
            field.ai[1] = radius / 28f;
            Player entrant = Main.player[0];
            entrant.active = true;
            entrant.width = 20;
            entrant.height = 42;
            entrant.Center = core.Center + new Vector2(radius + 25f, -2f);
            Vector4[] waves = (Vector4[])fieldType.GetProperty("SurfaceRipples", All).GetValue(field.ModProjectile);
            for (int tick = 0; tick < 66; tick++) field.ModProjectile.AI();
            Console.WriteLine($"Surface fixture after growth: radius={field.scale * 28f}, activeRipples={waves.Count(w => w.Z > 0f)}");
            Check(waves.All(w => w.Z == 0f), "field growth does not mistake stationary entities for surface crossings");
            Vector2 center = field.Center;
            lights.Clear();
            entrant.Center = center + new Vector2(radius - 10f, 0f);
            field.ModProjectile.AI();
            Vector4 playerWave = waves.Single(w => w.Z > 0f);
            Console.WriteLine($"Surface crossing: player width={playerWave.Y}, amplitude={playerWave.Z}, angle={playerWave.X}, lights={lights.Count}");
            Check(Math.Abs(playerWave.X) < 0.001f && playerWave.Y > 20f && playerWave.Y < 50f,
                "player entry creates a local edge wave sized in world pixels");
            object surface = fieldType.GetField("surfaceRipples", All).GetValue(field.ModProjectile);
            var splashes = (System.Collections.IList)surface.GetType().GetField("splashes", All).GetValue(surface);
            Check(splashes.Count == 3 && splashes.Cast<object>().All(splash =>
                (Vector2)splash.GetType().GetField("center", All).GetValue(splash) == center + new Vector2(radius, 0f)),
                "small entry splash starts at the actual boundary crossing rather than the field center");
            Check(field.Center == center && Math.Abs(field.scale * 28f - radius) < 0.001f
                && (float)typeof(WaterBall).GetField("disturbanceStrength", All).GetValue(field.ModProjectile) == 0f,
                "localized ripples leave field position, size and body disturbance unchanged");
            Check(lights.Count < 85 && lights.Any(l => l.X * 16 < center.X - 180f && l.Color.Z > l.Color.X)
                && lights.Any(l => l.X * 16 > center.X + 180f && l.Color.Z > l.Color.X)
                && lights.Any(l => l.Color.X == l.Color.Z && l.Color.X > l.Color.Y),
                "blue lighting still reaches both field edges alongside the new candle-pink native light");
            field.ModProjectile.AI();
            Check(waves.Count(w => w.Z > 0f) == 1 && waves.Single(w => w.Z > 0f).W == 1f,
                "standing inside does not retrigger the entry wave");
            entrant.Center = center + new Vector2(radius + 20f, 0f);
            field.ModProjectile.AI();
            Check(waves.Count(w => w.Z > 0f) == 2, "player exit produces its own fading local ripple");
            Check(splashes.Count == 6, "exit adds its own small boundary splash");
            entrant.active = false;
            NPC large = Main.npc[0];
            large.active = true;
            large.width = 100;
            large.height = 140;
            large.Center = center + new Vector2(radius + 20f, 0f);
            field.ModProjectile.AI();
            large.Center = center + new Vector2(radius - 10f, 0f);
            field.ModProjectile.AI();
            Vector4 largeWave = waves.Single(w => w.Z > 0f && w.W == 0f);
            Check(largeWave.Y > playerWave.Y && largeWave.Z > playerWave.Z && largeWave.Z <= 4.5f,
                "large NPC makes a wider ripple with bounded edge displacement");
            large.active = false;
            var shot = new Projectile { active = true, type = 1, width = 6, height = 6 };
            Main.projectile[50] = shot;
            shot.Center = center + new Vector2(radius + 20f, 0f);
            field.ModProjectile.AI();
            shot.Center = center + new Vector2(radius - 10f, 0f);
            field.ModProjectile.AI();
            Vector4 smallWave = waves.Single(w => w.Z > 0f && w.W == 0f);
            Check(smallWave.Y < playerWave.Y && smallWave.Z < playerWave.Z,
                "small projectile makes a narrower, gentler ripple than a player");
            shot.Center = center + new Vector2(-radius - 50f, 0f);
            field.ModProjectile.AI();
            Array.Clear(waves, 0, waves.Length);
            shot.Center = center + new Vector2(radius + 50f, 0f);
            field.ModProjectile.AI();
            Vector4[] fastWaves = waves.Where(w => w.Z > 0f).ToArray();
            Check(fastWaves.Length == 2 && Math.Abs(fastWaves[0].X - fastWaves[1].X) > 3f,
                "fast projectile crossing the whole field creates entry and exit waves");
            for (int tick = 0; tick < 48; tick++) field.ModProjectile.AI();
            Check(waves.All(w => w.Z == 0f), "all surface crossings settle after forty-eight ticks");
            Check(splashes.Count == 0, "localized splash droplets finish their normal water-ball lifetime");
            field.ai[1] = 1000f / 56f;
            entrant.active = true;
            entrant.Center = center + new Vector2(radius + 25f, 0f);
            field.ModProjectile.AI();
            entrant.Center = center + new Vector2(radius - 10f, 0f);
            field.ModProjectile.AI();
            Check(waves.Single(w => w.Z > 0f).Y == playerWave.Y && Math.Abs(field.scale * 28f - radius) < 0.001f,
                "former larger field parameter cannot enlarge either the field or the player's ripple footprint");
        }
        finally
        {
            HookEndpointManager.Remove(lightMethod, light);
            Main.player = savedPlayers;
            Main.npc = savedNpcs;
            Main.projectile = savedProjectiles;
        }
    }

    private static void CheckWaterRecolor(Type textures)
    {
        var recolor = (Func<Color, float, float, Color>)textures.GetMethod("RecolorWaterPixel", All)
            .CreateDelegate(typeof(Func<Color, float, float, Color>));
        Color dark = new Color(6, 126, 144);
        Color light = new Color(43, 214, 239);
        Check(ColorNear(recolor(Color.Black, 0f, 1f), dark) && ColorNear(recolor(Color.White, 0f, 1f), light),
            "native water remaps its dark and light pixels to the actual water-ball palette");
        Check(recolor(Color.Transparent, 0f, 1f) == Color.Transparent
            && ColorNear(recolor(new Color(128, 128, 128, 128), 0f, 1f), light * (128f / 255f)),
            "water recoloring retains transparent pixels and premultiplied partial alpha");
        Color midpoint = recolor(new Color(128, 128, 128, 255), 0f, 1f);
        Check(midpoint.R > dark.R && midpoint.R < light.R
            && midpoint.G > dark.G && midpoint.G < light.G
            && midpoint.B > dark.B && midpoint.B < light.B,
            "water recoloring preserves internal light-to-dark texture variation");
    }

    private static bool ColorNear(Color actual, Color expected)
        => Math.Abs(actual.R - expected.R) <= 1 && Math.Abs(actual.G - expected.G) <= 1
            && Math.Abs(actual.B - expected.B) <= 1 && actual.A == expected.A;

}
