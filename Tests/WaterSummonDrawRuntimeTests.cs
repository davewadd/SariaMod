using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

// Executes the compiled water-ball compositor and captures native draw commands.
// Only GPU texture construction and SpriteBatch's final submission are isolated.
internal static partial class WaterSummonDrawRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly List<DrawCommand> commands = new();
    private static readonly Dictionary<Texture2D, int> textureKinds = new();
    private static int checks;
    private static string stage;

    private record DrawCommand(string Stage, int Kind, Color Color, float SourceX, float SourceY,
        float SourceWidth, float SourceHeight, float X, float Y, float DestinationWidth,
        float DestinationHeight, float OriginX, float OriginY, float Sin, float Cos, byte Effects);

    private delegate void PushRecorder(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);

    private static void Capture(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
        => commands.Add(new DrawCommand(stage, textureKinds[texture], color, sx, sy, sw, sh,
            dx, dy, dw, dh, ox, oy, sin, cos, effects));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: water summon draw: " + message);
        checks++;
        Console.WriteLine("PASS: water summon draw: " + message);
    }

    private static T Fake<T>() where T : class
    {
        var value = (T)FormatterServices.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value);
        return value;
    }

    private static Texture2D Texture(int kind, int frames, int width = 88, int? height = null)
    {
        var texture = Fake<Texture2D>();
        typeof(Texture2D).GetField("<Width>k__BackingField", All).SetValue(texture, width);
        typeof(Texture2D).GetField("<Height>k__BackingField", All).SetValue(texture, height ?? 88 * frames);
        textureKinds.Add(texture, kind);
        return texture;
    }

    private static Asset<Texture2D> Asset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null,
            new object[] { "water-summon-draw-fixture" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static Projectile Attach(Type kind, int slot, int type, int identity)
    {
        var mod = (ModProjectile)Activator.CreateInstance(kind);
        var projectile = new Projectile { active = true, whoAmI = slot, owner = 0, identity = identity, type = type };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
        mod.SetDefaults();
        projectile.Center = new Vector2(1800f, 1600f);
        projectile.rotation = 0.27f;
        projectile.timeLeft = 1500;
        Main.projectile[slot] = projectile;
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(kind).GetProperty("Instance", All).SetValue(null, mod);
        return projectile;
    }

    private static DrawCommand[] Draw(Type parentType, float scale, SpriteBatch batch)
    {
        Main.projectile = new Projectile[Main.maxProjectiles + 1];
        for (int i = 0; i < Main.projectile.Length; i++) Main.projectile[i] = new Projectile { whoAmI = i };
        Projectile parent = Attach(parentType, 20, 300, 71);
        parent.scale = scale;
        parent.frame = 3;
        Type[] layerTypes = { typeof(WaterBallFrontOverlay), typeof(WaterBallFoamUnderlay), typeof(WaterBallFoam) };
        bool hasBallLayers = (bool)typeof(WaterBall).GetProperty("UsesWaterBallVisualLayers", All).GetValue(parent.ModProjectile);
        for (int i = 0; hasBallLayers && i < layerTypes.Length; i++)
        {
            Projectile layer = Attach(layerTypes[i], i, 301 + i, 80 + i);
            layer.ai[0] = parent.identity;
            layer.frame = i == 1 ? 2 : 7;
        }
        return CaptureLayers(parent, batch);
    }

    private static DrawCommand[] CaptureLayers(Projectile parent, SpriteBatch batch)
    {
        commands.Clear();
        stage = "behind tiles";
        typeof(WaterBall).GetMethod("DrawWorldBaseLayer", All).Invoke(parent.ModProjectile, new object[] { Color.White, batch });
        stage = "over players";
        typeof(WaterBall).GetMethod("DrawWorldForegroundLayers", All).Invoke(parent.ModProjectile, new object[] { Color.White, batch });
        return commands.ToArray();
    }

    private static void CheckPulseReaction(SpriteBatch batch)
    {
        DrawCommand[] still = Draw(typeof(WaterSummon), 1f, batch);
        Projectile core = Main.projectile[20];
        Projectile field = Attach(typeof(WaterSummonField), 21, 300, 72);
        field.ai[0] = core.identity;
        field.scale = 500f / 56f;
        typeof(WaterSummon).GetField("fieldCreated", All).SetValue(core.ModProjectile, true);
        Main.projectile[70] = new Projectile { active = true };
        Vector2 originalCenter = core.Center;
        Rectangle originalHitbox = core.Hitbox;
        MethodInfo pulse = typeof(WaterSummon).GetMethod("OnPulseCreated", All);
        FieldInfo strength = typeof(WaterBall).GetField("disturbanceStrength", All);
        FieldInfo phase = typeof(WaterBall).GetField("disturbancePhase", All);
        pulse.Invoke(core.ModProjectile, new object[] { 70 });
        DrawCommand[] jiggled = CaptureLayers(core, batch);
        Check((float)strength.GetValue(core.ModProjectile) == 1f, "pulse adds the center's normal water disturbance");
        for (int kind = 0; kind < 4; kind++)
            Check(!still.Where(d => d.Kind == kind).SequenceEqual(jiggled.Where(d => d.Kind == kind)),
                "pulse jiggle reaches water-ball layer " + kind);
        Check(core.Center == originalCenter && core.Hitbox == originalHitbox && field.scale == 500f / 56f
            && (float)strength.GetValue(field.ModProjectile) == 0f,
            "pulse jiggle leaves the core hitbox and large field steady");

        Projectile remote = Attach(typeof(WaterSummon), 24, 300, 73);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        core.ModProjectile.SendExtraAI(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        remote.ModProjectile.ReceiveExtraAI(reader);
        float remoteStrength = (float)strength.GetValue(remote.ModProjectile);
        float remotePhase = (float)phase.GetValue(remote.ModProjectile);
        Check(remoteStrength == 1f && stream.Position == stream.Length, "observer receives the pulse jiggle with synchronized state");
        stream.Position = 0;
        remote.ModProjectile.ReceiveExtraAI(reader);
        Check((float)strength.GetValue(remote.ModProjectile) == remoteStrength
            && (float)phase.GetValue(remote.ModProjectile) == remotePhase,
            "duplicate synchronization does not replay the pulse jiggle");
        pulse.Invoke(core.ModProjectile, new object[] { 70 });
        stream.SetLength(0);
        stream.Position = 0;
        core.ModProjectile.SendExtraAI(writer);
        stream.Position = 0;
        remote.ModProjectile.ReceiveExtraAI(reader);
        Check((float)strength.GetValue(remote.ModProjectile) > remoteStrength,
            "observer reacts again to a later pulse");

        Player[] oldPlayers = Main.player;
        NPC[] oldNpcs = Main.npc;
        try
        {
            Main.player = Enumerable.Range(0, Main.maxPlayers).Select(_ => new Player()).ToArray();
            Main.npc = Enumerable.Range(0, Main.maxNPCs).Select(_ => new NPC()).ToArray();
            MethodInfo update = typeof(WaterBall).GetMethod("UpdateVisualDisturbance", All);
            for (int tick = 0; tick < 90; tick++) update.Invoke(core.ModProjectile, null);
            Check((float)strength.GetValue(core.ModProjectile) == 0f,
                "pulse jiggle settles completely through normal water-ball damping");
        }
        finally
        {
            Main.player = oldPlayers;
            Main.npc = oldNpcs;
        }
    }

    private static void CheckLayers(DrawCommand[] draws, string label)
    {
        Check(draws.Any(d => d.Stage == "behind tiles" && d.Kind == 0)
            && draws.Where(d => d.Stage == "behind tiles").All(d => d.Kind == 0),
            label + " draws only the base water body before tiles");
        Check(draws.Where(d => d.Stage == "over players").Select(d => d.Kind).Distinct().SequenceEqual(new[] { 1, 2, 3 }),
            label + " draws front overlay, rotating foam underlay, then foam after players; captured="
                + string.Join(",", draws.Where(d => d.Stage == "over players").Select(d => d.Kind).Distinct())
                + $"; registeredTypes={ModContent.ProjectileType<WaterBallFrontOverlay>()},{ModContent.ProjectileType<WaterBallFoamUnderlay>()},{ModContent.ProjectileType<WaterBallFoam>()}; fixtureTypes=301,302,303");
        Check(draws.Where(d => d.Kind == 2).All(d => Math.Abs(d.Sin - MathF.Sin(0.27f + MathHelper.Pi)) < 0.0001f
            && Math.Abs(d.Cos - MathF.Cos(0.27f + MathHelper.Pi)) < 0.0001f),
            label + " retains the foam underlay's half-turn rotation");
        Check(draws.First(d => d.Kind == 0).SourceY == 3f / 4f
            && draws.First(d => d.Kind == 1).SourceY == 3f / 4f
            && Math.Abs(draws.First(d => d.Kind == 2).SourceY - 2f / 9f) < 0.0001f
            && Math.Abs(draws.First(d => d.Kind == 3).SourceY - 7f / 9f) < 0.0001f,
            label + " retains parent body/overlay frames and independent foam animation frames");
    }

    private static void CheckReefUnderlay(SpriteBatch batch)
    {
        DrawCommand[] plain = Draw(typeof(WaterSummon), 1f, batch);
        Projectile core = Main.projectile[20];
        Projectile field = Attach(typeof(WaterSummonField), 21, 300, 72);
        field.ai[0] = core.identity; field.scale = 304f / 28f;
        typeof(WaterBallLiquidSystem).GetMethod("Invalidate", All).Invoke(null, null);
        object lights = typeof(WaterSummonField).GetField("AccentLights", All).GetValue(field.ModProjectile);
        var accents = (Array)lights.GetType().GetField("accents", All).GetValue(lights);
        Type accentType = accents.GetType().GetElementType();
        object accent = Activator.CreateInstance(accentType, true);
        foreach (var setting in new (string Name, object Value)[] {
            ("Persistent", true), ("Calm", true), ("Age", 90), ("Period", 180f) })
            accentType.GetField(setting.Name, All).SetValue(accent, setting.Value);
        accents.SetValue(accent, 0);
        DrawCommand[] reef = CaptureLayers(core, batch);
        Check(plain.Where(d => d.Kind != 2).SequenceEqual(reef.Where(d => d.Kind != 2)),
            "reef edge color leaves the core body, front overlay and bright foam unchanged");
        Check(reef.Where(d => d.Kind == 2).Select(d => d.Color).Distinct().Count() > 4
            && reef.Where(d => d.Kind == 2).All(d => d.Color.A == plain.First(d => d.Kind == 2).Color.A),
            "faint foam underlay carries separated colored portions with its original opacity");
        typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, (uint)180);
        DrawCommand[] shifted = CaptureLayers(core, batch);
        Check(!reef.Where(d => d.Kind == 2).Select(d => d.Color).SequenceEqual(shifted.Where(d => d.Kind == 2).Select(d => d.Color)),
            "colored portions travel around the existing secondary ring over time");
        field.active = false;
        typeof(WaterBallLiquidSystem).GetMethod("Invalidate", All).Invoke(null, null);
        typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, (uint)45);
        Check(CaptureLayers(core, batch).SequenceEqual(plain), "removing the field restores the core's normal underlay drawing");
    }

    private static void CheckChargeCore(SpriteBatch batch)
    {
        Type coreType = typeof(WaterSummon).Assembly.GetType("SariaMod.Items.Sapphire.WaterSummonChargeCore", true);
        var oldPixel = TextureAssets.MagicPixel;
        TextureAssets.MagicPixel = Asset(Texture(4, 1, 1, 1));
        try
        {
            foreach (Type chargeType in new[] { typeof(SariaMod.Items.Strange.Ztarget3), typeof(SariaMod.Items.Strange.Ztarget6) })
            {
                Draw(typeof(WaterBall), 1f, batch);
                Projectile charge = Attach(chargeType, 30, 350, 171);
                foreach (Projectile other in Main.projectile)
                    if (other != charge) other.active = false;
                object preview = chargeType.GetProperty("ChargeCore", All).GetValue(charge.ModProjectile);
                MethodInfo update = coreType.GetMethod("Update", All);
                FieldInfo scale = coreType.GetField("scale", All);
                MethodInfo drawBase = typeof(WaterBallDrawSystem).GetMethod("DrawWaterBallBehindTilesStage", All);
                MethodInfo drawFront = coreType.GetMethod("DrawForeground", All);
                int worldCount = Main.projectile.Count(p => p.active);
                foreach (int chargeStage in new[] { 1, 2, 3 })
                {
                    float before = (float)scale.GetValue(preview);
                    update.Invoke(preview, new object[] { chargeStage });
                    float first = (float)scale.GetValue(preview);
                    float target = 0.4f + (chargeStage - 1) * 0.3f;
                    Check(first >= before && first < target, "charging core does not snap to stage " + chargeStage);
                    for (int tick = 1; tick < 24; tick++) update.Invoke(preview, new object[] { chargeStage });
                    Check((float)scale.GetValue(preview) < target,
                        "charging fill is still forming after the old instant growth window, stage " + chargeStage);
                    if (chargeStage == 1)
                    {
                        commands.Clear(); drawBase.Invoke(null, null);
                        Check(commands.Count == 0, "initial fill waits for water to reach and dissolve at the center");
                        drawFront.Invoke(preview, new object[] { charge, batch });
                        Check(commands.Count > 0 && commands.All(d => d.Kind == 4),
                            "incoming droplets remain visible before the first water fill appears");
                    }
                    float lastScale = (float)scale.GetValue(preview);
                    float largestStep = 0f;
                    bool monotonic = true;
                    for (int tick = 24; tick < 220; tick++)
                    {
                        update.Invoke(preview, new object[] { chargeStage });
                        float current = (float)scale.GetValue(preview);
                        monotonic &= current >= lastScale - 0.000001f;
                        largestStep = Math.Max(largestStep, current - lastScale);
                        lastScale = current;
                    }
                    Check(monotonic && largestStep < 0.01f,
                        "absorbed water produces continuous bounded growth through stage " + chargeStage);
                    Console.WriteLine($"Charging buildup diagnostic: {chargeType.Name}, stage={chargeStage}, largest scale step={largestStep:F5}.");
                    Check(Math.Abs((float)scale.GetValue(preview) - target) < 0.001f,
                        "charging core reaches its small core size at stage " + chargeStage);
                    commands.Clear();
                    stage = "behind tiles"; drawBase.Invoke(null, null);
                    Check(commands.Count > 0 && commands.All(d => d.Kind == 0),
                        "charging fills its droplet silhouette with only WaterBall.png at stage " + chargeStage);
                    DrawCommand[] bodyDraws = commands.ToArray();
                    commands.Clear();
                    stage = "over players"; drawFront.Invoke(preview, new object[] { charge, batch });
                    Check(commands.Where(d => d.Kind == 0).SequenceEqual(bodyDraws.Select(d =>
                        d with { Stage = "over players", Color = d.Color * 0.5f }))
                        && commands.Skip(bodyDraws.Length).Any()
                        && commands.Skip(bodyDraws.Length).All(d => d.Kind == 4 && d.Stage == "over players"),
                        "charging foreground draws an identical half-transparent body before the moving droplets at stage " + chargeStage);
                }
                for (int tick = 0; tick < 600; tick++) update.Invoke(preview, new object[] { 3 });
                Array droplets = (Array)coreType.GetField("droplets", All).GetValue(preview);
                Type dropletType = droplets.GetType().GetElementType();
                var active = droplets.Cast<object>().Where(d => (bool)dropletType.GetField("Active", All).GetValue(d)).ToArray();
                Check(active.Length >= 15 && active.Length <= 16
                    && active.Select(d => (int)dropletType.GetField("Age", All).GetValue(d)).Distinct().Count() == active.Length,
                    "held final charge keeps a bounded, staggered stream of fresh incoming droplets");
                MethodInfo offset = coreType.GetMethod("DropletOffset", All);
                object sample = active[0];
                FieldInfo dropAge = dropletType.GetField("Age", All);
                dropAge.SetValue(sample, 20);
                float edgeDistance = ((Vector2)offset.Invoke(preview, new[] { sample })).Length();
                dropAge.SetValue(sample, 32);
                float inwardDistance = ((Vector2)offset.Invoke(preview, new[] { sample })).Length();
                dropAge.SetValue(sample, 44);
                float centerDistance = ((Vector2)offset.Invoke(preview, new[] { sample })).Length();
                Check(edgeDistance > 20f && inwardDistance > 0f && inwardDistance < edgeDistance && centerDistance < 0.001f,
                    "droplets join the edge then cross the filled ball to its center before fading");
                Array.Clear(droplets, 0, droplets.Length);
                commands.Clear(); drawBase.Invoke(null, null);
                DrawCommand[] gatheredDraws = commands.ToArray();
                Vector2 center = charge.Center - Main.screenPosition;
                Check((Vector2)coreType.GetMethod("Center", All).Invoke(null, new object[] { charge }) == charge.Center,
                    "the forming water body and incoming droplets share the actual Z-target center");
                float left = gatheredDraws.Min(d => d.X), right = gatheredDraws.Max(d => d.X + d.DestinationWidth);
                float top = gatheredDraws.Min(d => d.Y), bottom = gatheredDraws.Max(d => d.Y + d.DestinationHeight);
                Check(left < center.X - 18f && right > center.X + 18f && top < center.Y - 18f && bottom > center.Y + 18f
                    && left > center.X - 30f && right < center.X + 30f && top > center.Y - 30f && bottom < center.Y + 30f,
                    "textured droplet silhouette stays within the normal small core size");
                for (int tick = 0; tick < 12; tick++) update.Invoke(preview, new object[] { 3 });
                Array.Clear(droplets, 0, droplets.Length);
                commands.Clear(); drawBase.Invoke(null, null);
                Check(!gatheredDraws.SequenceEqual(commands), "droplet-shaped textured edge keeps gently moving while held");
                Console.WriteLine($"Charging formation diagnostic: {chargeType.Name}, body strips={commands.Count}, overlay/foam draws={commands.Count(d => d.Kind is 1 or 2 or 3)}, bounds={right-left:F2}x{bottom-top:F2}.");
                Check(Main.projectile.Count(p => p.active) == worldCount && (float)scale.GetValue(preview) == 1f,
                    "charging preview creates no liquid or world projectiles and stops at normal core size");
                coreType.GetMethod("Release", All).Invoke(preview, null);
                for (int tick = 0; tick < 12; tick++) update.Invoke(preview, new object[] { 3 });
                commands.Clear();
                drawBase.Invoke(null, null);
                drawFront.Invoke(preview, new object[] { charge, batch });
                Check(commands.Count == 0 && !(bool)coreType.GetProperty("Visible", All).GetValue(preview),
                    "released charge clears gathered and incoming droplets");
                object recast = Activator.CreateInstance(coreType, true);
                for (int tick = 0; tick < 24; tick++) update.Invoke(recast, new object[] { 3 });
                Check((float)scale.GetValue(recast) == 0f,
                    "direct final-stage entry also gathers droplets before filling instead of popping in");
                coreType.GetMethod("Release", All).Invoke(recast, null);
                for (int tick = 0; tick < 12; tick++) update.Invoke(recast, new object[] { 3 });
                Check(!(bool)coreType.GetProperty("Visible", All).GetValue(recast),
                    "canceling before the fill starts still clears the formation");
            }
        }
        finally { TextureAssets.MagicPixel = oldPixel; }
    }

    private static void CheckEntityTransitions(Type fieldType)
    {
        Player[] oldPlayers = Main.player;
        NPC[] oldNpcs = Main.npc;
        MethodInfo lightMethod = typeof(Lighting).GetMethod("AddLight", new[] {
            typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        MethodInfo dropletsMethod = typeof(WaterBall).GetMethod("UpdateDropletVisuals", All);
        Action<int, int, float, float, float> light = (_, _, _, _, _) => { };
        Action<WaterBall> droplets = _ => { };
        var invokeBase = new DynamicMethod("WaterSummonDrawBaseVisualAi", typeof(void), new[] { typeof(WaterBall) }, true);
        ILGenerator il = invokeBase.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(WaterBall).GetMethod("AI", All));
        il.Emit(OpCodes.Ret);
        var update = (Action<WaterBall>)invokeBase.CreateDelegate(typeof(Action<WaterBall>));
        HookEndpointManager.Add(lightMethod, light);
        HookEndpointManager.Add(dropletsMethod, droplets);
        try
        {
            Main.player = Enumerable.Range(0, Main.maxPlayers).Select(_ => new Player()).ToArray();
            Main.npc = Enumerable.Range(0, Main.maxNPCs).Select(_ => new NPC()).ToArray();
            Projectile core = Attach(typeof(WaterSummon), 20, 300, 71);
            Projectile field = Attach(fieldType, 21, 300, 72);
            field.ai[0] = core.identity;
            field.scale = 500f / 56f;
            Player entrant = Main.player[0];
            entrant.active = true;
            entrant.width = 20;
            entrant.height = 42;
            entrant.Center = core.Center;
            update((WaterBall)core.ModProjectile);
            update((WaterBall)field.ModProjectile);
            FieldInfo strength = typeof(WaterBall).GetField("disturbanceStrength", All);
            FieldInfo splashes = typeof(WaterBall).GetField("transitionSplashDroplets", All);
            float coreEntryStrength = (float)strength.GetValue(core.ModProjectile);
            Check(coreEntryStrength > 0f && ((System.Collections.ICollection)splashes.GetValue(core.ModProjectile)).Count > 0,
                "entity entry retains the small core's ordinary wobble and splash structure");
            Check((float)strength.GetValue(field.ModProjectile) == 0f
                && ((System.Collections.ICollection)splashes.GetValue(field.ModProjectile)).Count == 0,
                "entity entry never adds giant-field shaking or transition splash droplets");
            entrant.Center += new Vector2(600f, 0f);
            update((WaterBall)core.ModProjectile);
            update((WaterBall)field.ModProjectile);
            Check((float)strength.GetValue(core.ModProjectile) > coreEntryStrength,
                "entity exit retains the small core's normal reaction");
            Check((float)strength.GetValue(field.ModProjectile) == 0f
                && ((System.Collections.ICollection)splashes.GetValue(field.ModProjectile)).Count == 0,
                "entity exit never adds giant-field shaking or transition splash droplets");
        }
        finally
        {
            HookEndpointManager.Remove(dropletsMethod, droplets);
            HookEndpointManager.Remove(lightMethod, light);
            Main.player = oldPlayers;
            Main.npc = oldNpcs;
        }
    }

    public static void Run()
    {
        Type fieldType = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterSummonField", true);
        MethodInfo pushMethod = typeof(SpriteBatch).GetMethod("PushSprite", All);
        PushRecorder capture = Capture;
        Projectile[] oldProjectiles = Main.projectile;
        bool oldServer = Main.dedServ;
        SpriteBatch oldBatch = Main.spriteBatch;
        object oldClock = typeof(Main).GetField("_gameUpdateCount", All).GetValue(null);
        var oldAssets = Enumerable.Range(300, 4).Select(type => TextureAssets.Projectile[type]).ToArray();
        var oldFrames = Enumerable.Range(300, 4).Select(type => Main.projFrames[type]).ToArray();
        var batch = Fake<SpriteBatch>();
        typeof(SpriteBatch).GetField("beginCalled", All).SetValue(batch, true);
        HookEndpointManager.Add(pushMethod, capture);
        try
        {
            checks = 0;
            Main.dedServ = false;
            Main.spriteBatch = batch;
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, (uint)45);
            for (int i = 0; i < 4; i++)
            {
                int frames = i < 2 ? 4 : 9;
                Main.projFrames[300 + i] = frames;
                TextureAssets.Projectile[300 + i] = Asset(Texture(i, frames));
            }
            Check(typeof(WaterSummon).GetMethod("DrawWorldForegroundLayers", All | BindingFlags.DeclaredOnly) == null,
                "small core inherits normal composition instead of redrawing its base above players");
            DrawCommand[] normal = Draw(typeof(WaterBall), 1f, batch);
            DrawCommand[] core = Draw(typeof(WaterSummon), 1f, batch);
            CheckLayers(core, "small core");
            Check(normal.SequenceEqual(core), "small core preserves every ordinary water-ball layer, color, wave and draw stage");
            CheckChargeCore(batch);
            CheckReefUnderlay(batch);
            CheckFieldRendering(fieldType, batch);
            CheckFieldSurfaceReactions(fieldType);
            CheckEntityTransitions(fieldType);
            CheckPulseReaction(batch);
            CheckRovaLiquidContact();
            CheckSubmergedTileDraw();
            CheckNativeLiquidSurface();
            CheckVirtualWaterRenderIsolation();
            CheckFieldWaterfalls();
            CheckFieldMap();
            Console.WriteLine($"Passed {checks} WaterSummon captured draw checks. GPU appearance still requires in-game review.");
        }
        finally
        {
            HookEndpointManager.Remove(pushMethod, capture);
            Main.projectile = oldProjectiles;
            Main.dedServ = oldServer;
            Main.spriteBatch = oldBatch;
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, oldClock);
            for (int i = 0; i < 4; i++)
            {
                TextureAssets.Projectile[300 + i] = oldAssets[i];
                Main.projFrames[300 + i] = oldFrames[i];
            }
            commands.Clear();
            textureKinds.Clear();
        }
    }
}
