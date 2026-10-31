using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private static void CheckDeepBubbles(WaterSummonField field)
    {
        Type bubbleType = typeof(WaterBall).Assembly.GetType("SariaMod.Dusts.WaterSummonDeepBubbleDust", true);
        var bubble = (ModDust)Activator.CreateInstance(bubbleType, true);
        typeof(ModDust).GetProperty("Type", All).SetValue(bubble, 520);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(bubbleType)
            .GetProperty("Instance", All).SetValue(null, bubble);
        object lights = typeof(WaterSummonField).GetField("AccentLights", All).GetValue(field);
        Type lightsType = lights.GetType();
        var update = (Action<WaterSummonField, bool>)lightsType.GetMethod("Update", All).CreateDelegate(typeof(Action<WaterSummonField, bool>), lights);
        var prepare = (Action<WaterSummonField>)lightsType.GetMethod("Prepare", All).CreateDelegate(typeof(Action<WaterSummonField>), lights);
        var positions = (Vector4[])lightsType.GetField("Positions", All).GetValue(lights);
        var colors = (Vector4[])lightsType.GetField("Colors", All).GetValue(lights);
        var accents = (Array)lightsType.GetField("accents", All).GetValue(lights);
        Type accentType = accents.GetType().GetElementType();
        MethodInfo newDust = typeof(Dust).GetMethod("NewDustPerfect", All);
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", new[] { typeof(Vector2), typeof(Vector3) });
        int births = 0, emittedLights = 0, pinkBubbles = 0, blueBubbles = 0;
        bool lightSourcesContained = true;
        float centerLightMaximum = 0f;
        Func<Vector2, int, Vector2?, int, Color, float, Dust> allocate = (p, type, v, alpha, color, scale) =>
        {
            int slot = Array.FindIndex(GameMain.dust, d => !d.active);
            var dust = new Dust { active = true, type = type, position = p, velocity = v ?? Vector2.Zero,
                scale = scale, frame = new Rectangle(0, 0, 8, 8) };
            bubble.OnSpawn(dust); GameMain.dust[slot] = dust; births++; return dust;
        };
        Action<Vector2, Vector3> capture = (position, color) => {
            emittedLights++;
            lightSourcesContained &= Vector2.Distance(position, field.Projectile.Center) < 28f * field.Projectile.scale;
            if (position == field.Projectile.Center) centerLightMaximum = Math.Max(centerLightMaximum, color.X);
        };
        HookEndpointManager.Add(newDust, allocate); HookEndpointManager.Add(light, capture);
        UnifiedRandom random = GameMain.rand;
        Vector2 oldCenter = field.Projectile.Center;
        float oldScale = field.Projectile.scale;
        var seen = new HashSet<object>();
        bool pink = false, blue = false, darkPulse = false, brightPulse = false;
        float minimumGap = float.MaxValue, maximumStep = 0f;
        var previous = new Dictionary<object, float>();
        bool contained = true;
        try
        {
            GameMain.dedServ = false; GameMain.rand = new UnifiedRandom(367);
            foreach (Dust dust in GameMain.dust) dust.active = false;
            float r = 0, g = 0, b = 0;
            new SariaMod.Tiles.CalmingCandleTile().ModifyLight(10, 10, ref r, ref g, ref b);
            Check((Vector3)lightsType.GetField("CalmColor", All).GetValue(null) == new Vector3(r, g, b),
                "calm accent matches the placed Calming Candle's actual light color");
            long population = 0, patchPopulation = 0; int maximum = 0;
            object centerAccent = null;
            float centerMinimum = float.MaxValue, centerMaximum = 0f;
            bool centerPersisted = true, centerStayedLit = true, longerLifetimes = true;
            for (int tick = 0; tick < 36000; tick++)
            {
                update(field, true); prepare(field);
                centerAccent ??= accents.GetValue(0);
                centerPersisted &= ReferenceEquals(centerAccent, accents.GetValue(0));
                centerStayedLit &= positions[0].W > 0f && colors[0].X == 1f && colors[0].Y == .55f
                    && positions[0].X == 0f && positions[0].Y == 0f
                    && positions[0].Z > 28f;
                if (tick >= 75) {
                    centerMinimum = Math.Min(centerMinimum, positions[0].W);
                    centerMaximum = Math.Max(centerMaximum, positions[0].W);
                }
                int count = 0;
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector4 p = positions[i];
                    if (p.W <= 0) continue;
                    patchPopulation++;
                    contained &= new Vector2(p.X, p.Y).Length() + p.Z * .65f <= 28f * field.Projectile.scale - 23.9f;
                    pink |= colors[i].X > .9f; blue |= colors[i].X < .2f;
                    for (int j = i + 1; j < positions.Length; j++)
                        if (positions[j].W > 0)
                            minimumGap = Math.Min(minimumGap, Vector2.Distance(new Vector2(p.X, p.Y),
                                new Vector2(positions[j].X, positions[j].Y)) - (p.Z + positions[j].Z) * .45f);
                    object accent = accents.GetValue(i);
                    int age = (int)accentType.GetField("Age", All).GetValue(accent);
                    int lifetime = (int)accentType.GetField("Lifetime", All).GetValue(accent);
                    if (i > 0) longerLifetimes &= lifetime >= 660 && lifetime <= 840;
                    if (age > 75 && age < lifetime - 210) { darkPulse |= p.W < .005f; brightPulse |= p.W > .99f; }
                    if (previous.TryGetValue(accent, out float before)) maximumStep = Math.Max(maximumStep, Math.Abs(p.W - before));
                    previous[accent] = p.W;
                }
                foreach (Dust dust in GameMain.dust)
                {
                    if (!dust.active || dust.type != 520) continue;
                    bubble.Update(dust); count++;
                    if (seen.Add(dust.customData))
                    {
                        if (((Vector3)accentType.GetProperty("Color", All).GetValue(dust.customData)).X > .3f) pinkBubbles++; else blueBubbles++;
                    }
                    if (dust.active) contained &= Vector2.Distance(dust.position, field.Projectile.Center) + 8 * dust.scale
                        <= 28f * field.Projectile.scale - 20f;
                }
                population += count; maximum = Math.Max(maximum, count);
            }
            double average = population / 36000.0, averagePatches = patchPopulation / 36000.0;
            Check(centerPersisted, "center candle glow persists without respawning");
            Check(centerStayedLit, "calming glow stays centered, softly lit and wider than the core on every active tick");
            Check(longerLifetimes, "roaming accents last eleven to fourteen seconds with a longer fade");
            Console.WriteLine($"Field accent diagnostic: patches={averagePatches:F2}, bubbles={average:F2}, maxBubbles={maximum}, births={births}, pink={pinkBubbles}, blue={blueBubbles}, gap={minimumGap:F2}px, largestStep={maximumStep:F4}, nativeLights={emittedLights}, pinkPeak={centerLightMaximum:F3}.");
            Check(averagePatches > 1.5 && averagePatches < 4 && average > .1 && average < 1.1 && maximum > 1 && maximum <= 3,
                "colored patches stay modest and their bubbles remain rare without a single-bubble cap");
            Check(centerMinimum >= .699f && centerMinimum < .71f && centerMaximum > 1.09f && centerMaximum <= 1.101f,
                "center's full-cycle minimum equals the previous peak while the new peak is brighter");
            Check(pink && blue && blueBubbles > 5 && pinkBubbles < blueBubbles / 2,
                "roaming colored bubbles stay predominantly blue, with rare non-blue accents");
            Check(minimumGap > 5f, "bright light centers stay separated while their broad faint tails can blend");
            Check(contained && lightSourcesContained && emittedLights > 36000 && centerLightMaximum > 1f,
                "contained accents also emit native light, with a candle-strength pink peak at the center");
            Check(darkPulse && brightPulse && maximumStep < .05f, "accents smoothly pulse on and off within their gradual lifetime fade");
            for (int i = 0; i < 10000 && !GameMain.dust.Any(d => d.active); i++) update(field, true);
            Dust last = GameMain.dust.First(d => d.active);
            field.Projectile.Center += new Vector2(800, -500);
            update(field, true); bubble.Update(last); prepare(field);
            Check(last.active && Vector2.Distance(last.position, field.Projectile.Center) < 28f * field.Projectile.scale - 20,
                "accent bubbles follow a relocated field without trailing into dry space");
            field.Projectile.scale = 1f;
            update(field, false); bubble.Update(last);
            Check(!last.active || Vector2.Distance(last.position, field.Projectile.Center) + 8f * last.scale <= 8f,
                "shrinking water cannot leave an accent bubble outside its boundary");
            field.Projectile.scale = 20f / 28f;
            update(field, false); bubble.Update(last);
            Check(!last.active, "a field too small to hold accents retires its remaining bubble");
            field.Projectile.scale = oldScale;
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(field, true);
            update(field, false); prepare(field);
            Check(positions.Any(p => p.W > 0f), "dismissal starts a soft accent release rather than an immediate color pop");
            for (int i = 0; i < 25; i++) update(field, false);
            prepare(field);
            Check(positions.All(p => p.W == 0f), "dismissal completely clears colored field accents");
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(field, false);
            for (int i = 0; i < 10000 && !accents.Cast<object>().Any(a => a != null); i++) update(field, true);
            field.Projectile.active = false; prepare(field);
            Check(positions.All(p => p.W == 0f), "removed fields cannot leave colored shader spots behind");
        }
        finally
        {
            HookEndpointManager.Remove(newDust, allocate); HookEndpointManager.Remove(light, capture);
            field.Projectile.active = true; field.Projectile.Center = oldCenter; field.Projectile.scale = oldScale;
            typeof(WaterBall).GetField("expirationStarted", All).SetValue(field, false);
            Array.Clear(accents, 0, accents.Length); prepare(field);
            GameMain.dedServ = true; GameMain.rand = random;
            foreach (Dust dust in GameMain.dust) dust.active = false;
        }
    }
}
