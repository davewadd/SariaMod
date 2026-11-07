using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;

// Real FNA Draw normalization and installed managed hook chains. Only native
// GPU submission/configuration and the bodies of tile-art passes are replaced.
// These are CPU submission/lifecycle checks, not rendered-image verification.
internal static class IceObjectSpriteRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Renderer = typeof(IceObjectSpriteRenderer);
    private static readonly List<Submission> submissions = new();
    private static Effect flushEffect;
    private static int callbacks, flushes, configurations, passed;
    private static bool throwOnFlush;
    private static Action<SpriteBatch> draw;
    private static Action<SpriteBatch> beforeRecordPush;
    private static Action<TileDrawing> nativeDraw;
    private static Texture2D queryTexture;
    private static readonly Color queryColor = new Color(37, 91, 143, 201);
    private static readonly string[] SpecialPasses = { "DrawTrees", "DrawGrass", "DrawMasterTrophies",
        "DrawTeleportationPylons", "DrawVoidLenses", "DrawMultiTileGrass", "DrawVines", "DrawReverseVines" };

    private sealed class Submission
    {
        internal Texture2D Texture;
        internal Color Color;
        internal float[] Geometry;
        internal float Depth => Geometry[12];
    }

    private delegate void PushRecorder(SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects);

    private static void RecordPush(SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
    {
        // Bounded queue-rollover simulation only. Native PushSprite is still
        // replaced by this recorder; no claim of reaching FNA's real capacity.
        beforeRecordPush?.Invoke(self);
        submissions.Add(new Submission { Texture = texture, Color = color,
            Geometry = new[] { sx, sy, sw, sh, dx, dy, dw, dh, ox, oy, sin, cos, depth, effects } });
    }

    private static void RecordFlush(SpriteBatch self)
    {
        flushes++;
        flushEffect = (Effect)Get(self, "customEffect");
        if (throwOnFlush) throw new InvalidOperationException("fixture flush failure");
    }

    private static void ConfigureWithoutGpu(SpriteBatch self) => configurations++;
    private static void RecordSpecial(TileDrawing self) { callbacks++; nativeDraw(self); }
    private static Color RecordLight(int x, int y) => queryColor;
    private static Texture2D RecordTexture(TileDrawing self, Tile tile, int x, int y) => queryTexture;
    private delegate void SingleRecorder(TileDrawing self, TileDrawInfo data, bool solid, int waterStyle,
        Vector2 screenPosition, Vector2 screenOffset, int x, int y);
    private static void RecordSingle(TileDrawing self, TileDrawInfo data, bool solid, int waterStyle,
        Vector2 screenPosition, Vector2 screenOffset, int x, int y)
    {
        callbacks++;
        draw(Main.spriteBatch);
    }
    private static object Get(object target, string name) => target.GetType().GetField(name, Hidden).GetValue(target);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Hidden).SetValue(target, value);
    private static void Tick(uint value) => typeof(Main).GetField("_gameUpdateCount", Hidden).SetValue(null, value);

    private static T Fake<T>() where T : class
    {
        var value = (T)FormatterServices.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value);
        return value;
    }

    private static (bool Negative, int Count) State(SpriteBatch batch)
    {
        object table = Renderer.GetField("batches", Hidden).GetValue(null);
        object[] args = { batch, null };
        if (!(bool)table.GetType().GetMethod("TryGetValue").Invoke(table, args))
            return (false, 0);
        return ((bool)Get(args[1], "NegativeOriginal"), (int)Get(args[1], "Count"));
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: object sprite: " + message);
        passed++;
        Console.WriteLine("PASS: object sprite: " + message);
    }

    private static int OwnedHooks()
    {
        var owned = (IDictionary)typeof(HookEndpointManager).GetField("OwnedHookLists", Hidden).GetValue(null);
        return (owned[Renderer.Assembly] as IList)?.Count ?? 0;
    }

    private static bool SameGeometry(Submission original, Submission actual, bool coating)
    {
        if (!ReferenceEquals(original.Texture, actual.Texture)) return false;
        for (int i = 0; i < original.Geometry.Length; i++)
        {
            float value = actual.Geometry[i];
            if (i == 12 && coating) value = value == -2f ? 0f : -value;
            if (BitConverter.SingleToInt32Bits(original.Geometry[i]) != BitConverter.SingleToInt32Bits(value))
                return false;
        }
        return true;
    }

    private static void Pair(string label, float opacity)
    {
        Assert(submissions.Count == 2, label + " submits one original and one coating; count=" + submissions.Count);
        Submission original = submissions[0], coat = submissions[1];
        float expectedDepth = original.Depth == 0f ? -2f : -original.Depth;
        Assert(SameGeometry(original, coat, true) && coat.Depth == expectedDepth,
            label + " preserves every geometry bit except the lossless depth tag");
        Color color = original.Color;
        float visibility = Math.Max(Math.Max(color.A, color.R), Math.Max(color.G, color.B)) / 255f;
        Assert(coat.Color == Color.White * (opacity * visibility) && coat.Color.A > 0,
            label + " coats with white times cached opacity times max(A,R,G,B)");
    }

    private static void Fresh(SpriteBatch batch, MethodInfo flush)
    {
        beforeRecordPush = null;
        throwOnFlush = false;
        flush.Invoke(batch, null);
        submissions.Clear();
        callbacks = flushes = configurations = 0;
        flushEffect = null;
    }

    // These checks cover the coat limits of the original path. DEBUG lifts them
    // (HeatCoatingRuntimeTests.CheckCoatEverything covers that side).
    public static void Run()
    {
        Type mode = typeof(IceObjectSpriteRenderer).Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        bool debug = (bool)mode.GetProperty("Enabled", Hidden).GetValue(null);
        if (debug) mode.GetMethod("Toggle", Hidden).Invoke(null, null);
        try { RunOriginal(); }
        finally { if (debug) mode.GetMethod("Toggle", Hidden).Invoke(null, null); }
    }

    private static void RunOriginal()
    {
        passed = 0;
        beforeRecordPush = null;
        var renderer = new IceObjectSpriteRenderer();
        var installed = new List<(MethodInfo Target, Delegate Handler)>();
        var batch = Fake<SpriteBatch>();
        var texture = Fake<Texture2D>();
        var otherTexture = Fake<Texture2D>();
        var effect = Fake<Effect>();
        var customEffect = Fake<Effect>();
        var native = Fake<TileDrawing>();
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", Hidden);
        MethodInfo flush = typeof(SpriteBatch).GetMethod("FlushBatch", Hidden);
        MethodInfo configure = Renderer.GetMethod("ConfigureShader", Hidden);
        FieldInfo pre = typeof(TileLoader).GetField("HookPreDraw", Hidden);
        FieldInfo post = typeof(TileLoader).GetField("HookPostDraw", Hidden);
        FieldInfo special = typeof(TileLoader).GetField("HookSpecialDraw", Hidden);
        FieldInfo clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
        object oldPre = pre.GetValue(null), oldTick = clock.GetValue(null);
        object oldPost = post.GetValue(null), oldSpecial = special.GetValue(null);
        SpriteBatch oldBatch = Main.spriteBatch;
        bool oldServer = Main.dedServ, oldMenu = Main.gameMenu;
        int oldMode = Main.netMode, oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
        Vector2 oldPosition = Main.screenPosition;
        var oldView = Main.GameViewMatrix;
        bool oldSolid = Main.tileSolid[TileID.Tables];
        bool oldTop = Main.tileSolidTop[TileID.Tables];
        bool oldImportant = Main.tileFrameImportant[TileID.Tables];
        bool oldNotSolid = TileID.Sets.NotReallySolid[TileID.Tables];
        bool oldStoneSolid = Main.tileSolid[TileID.Stone], oldStoneTop = Main.tileSolidTop[TileID.Stone];
        bool oldStoneImportant = Main.tileFrameImportant[TileID.Stone];
        bool oldStoneNotSolid = TileID.Sets.NotReallySolid[TileID.Stone];
        Tile tile = Main.tile[100, 100];
        bool oldHasTile = tile.HasTile, oldActuated = tile.IsActuated;
        ushort oldType = tile.TileType;
        byte oldLiquid = tile.LiquidAmount;
        callbacks = flushes = configurations = 0;
        throwOnFlush = false;
        flushEffect = null;
        submissions.Clear();

        void Install(MethodInfo target, Delegate handler)
        {
            HookEndpointManager.Add(target, handler);
            installed.Add((target, handler));
        }

        try
        {
            Main.dedServ = Main.gameMenu = false;
            Main.netMode = NetmodeID.SinglePlayer;
            Main.screenPosition = new Vector2(1200, 1200);
            Main.screenWidth = 1280;
            Main.screenHeight = 720;
            Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1280, 720));
            Main.spriteBatch = batch;
            Main.tileSolid[TileID.Tables] = false;
            Main.tileSolidTop[TileID.Tables] = true;
            Main.tileFrameImportant[TileID.Tables] = true;
            TileID.Sets.NotReallySolid[TileID.Tables] = false;
            tile.HasTile = true;
            tile.TileType = TileID.Tables;
            tile.IsActuated = false;
            tile.LiquidAmount = 0;

            TileGlowManager.ClearAllGlows();
            Tick(1000);
            TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
            var manager = new TileGlowManager();
            typeof(TileGlowManager).GetField("nextDiagnosticTick", Hidden).SetValue(null, int.MaxValue);
            Tick(1060);
            typeof(TileGlowManager).GetMethod("UpdateGlowingTiles", Hidden).Invoke(manager, null);
            Tick(1066);
            typeof(TileGlowManager).GetMethod("UpdateGlowingTiles", Hidden).Invoke(manager, null);
            Tick(1072);
            object[] sample = { 100, 100, 0f };
            bool frosted = (bool)typeof(TileGlowManager).GetMethod("TryGetObjectFrost", Hidden).Invoke(null, sample);
            float opacity = (float)sample[2];
            Console.WriteLine($"Diagnostic: object cache valid={frosted}, opacity={opacity:R}, tick={Main.GameUpdateCount}.");
            Assert(frosted && opacity > 1f / 255f, "actual visible manager cache contains chilled table artwork");

            Set(texture, "<Width>k__BackingField", 128);
            Set(texture, "<Height>k__BackingField", 128);
            Set(otherTexture, "<Width>k__BackingField", 64);
            Set(otherTexture, "<Height>k__BackingField", 96);
            Set(batch, "beginCalled", true);
            Set(batch, "sortMode", SpriteSortMode.Deferred);
            Set(batch, "blendState", BlendState.AlphaBlend);
            Set(batch, "depthStencilState", DepthStencilState.None);
            Set(batch, "transformMatrix", Matrix.Identity);
            Set(batch, "customEffect", null);

            typeof(MonoModHooks).GetMethod("Initialize", Hidden).Invoke(null, null);
            Install(push, (PushRecorder)RecordPush);
            Install(flush, (Action<SpriteBatch>)RecordFlush);
            Install(configure, (Action<SpriteBatch>)ConfigureWithoutGpu);
            MethodInfo single = typeof(TileDrawing).GetMethod("DrawSingleTile", Hidden);
            MethodInfo textureQuery = typeof(TileDrawing).GetMethod("GetTileDrawTexture", Hidden, null,
                new[] { typeof(Tile), typeof(int), typeof(int) }, null);
            Install(single, (SingleRecorder)RecordSingle);
            foreach (string name in SpecialPasses)
                Install(typeof(TileDrawing).GetMethod(name, Hidden), (Action<TileDrawing>)RecordSpecial);
            Install(typeof(Lighting).GetMethod("GetColor", Hidden, null,
                new[] { typeof(int), typeof(int) }, null), (Func<int, int, Color>)RecordLight);
            Install(textureQuery, (Func<TileDrawing, Tile, int, int, Texture2D>)RecordTexture);
            queryTexture = texture;
            int baselineOwned = OwnedHooks();

            int attempted = 0;
            Func<MethodBase, Delegate, bool> rejectFourth = (target, handler) => {
                if (handler.Method.DeclaringType == Renderer && ++attempted == 4)
                    throw new InvalidOperationException("fixture registration failure");
                return true;
            };
            bool rolledBack = false;
            HookEndpointManager.OnAdd += rejectFourth;
            try { renderer.Load(); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture registration failure")
            {
                rolledBack = true;
                Console.WriteLine("Diagnostic: injected fourth-registration failure exercises rollback.");
            }
            finally { HookEndpointManager.OnAdd -= rejectFourth; }
            var hooks = (List<(MethodInfo Target, Delegate Handler)>)Renderer.GetField("hooks", Hidden).GetValue(renderer);
            Assert(rolledBack && attempted == 4 && hooks.Count == 0 && OwnedHooks() == baselineOwned,
                "partial Load rolls back all successful owned endpoints");
            Assert(Renderer.GetField("getBlendState", Hidden).GetValue(null) == null,
                "partial Load rollback clears field getters");

            var mod = new global::SariaMod.SariaMod();
            PropertyInfo modFile = typeof(Mod).GetProperty("File", Hidden);
            modFile.SetValue(mod, Activator.CreateInstance(modFile.PropertyType, Hidden, null,
                new object[] { "in-memory-fixture.tmod", "SariaMod", new Version(1, 0) }, null));
            typeof(Mod).GetProperty("Code").SetValue(mod, Renderer.Assembly);
            ((ILoadable)renderer).Load(mod);
            Assert(hooks.Count == 21 && OwnedHooks() == baselineOwned + 21,
                "ModType.Load installs all twenty-one managed renderer endpoints under real loader policy");
            Assert(hooks.TrueForAll(h => Equals(HookEndpointManager.GetOwner(h.Handler), Renderer.Assembly)),
                "all renderer endpoints retain SariaMod ownership");
            Assert(!((HashSet<Assembly>)typeof(MonoModHooks).GetField("NativeDetouringGranted", Hidden)
                .GetValue(null)).Contains(Renderer.Assembly), "renderer does not request native detouring permission");
            Assert(Renderer.GetField("shader", Hidden).GetValue(null) == null,
                "Load completes without requesting the shader asset");
            Renderer.GetField("shader", Hidden).SetValue(null, effect);

            pre.SetValue(null, new Func<int, int, int, SpriteBatch, bool>[] {
                (x, y, type, target) => {
                    callbacks++;
                    draw(target);
                    return false;
                }
            });
            post.SetValue(null, new Action<int, int, int, SpriteBatch>[] {
                (x, y, type, target) => { callbacks++; draw(target); }
            });
            special.SetValue(null, new Action<int, int, int, SpriteBatch>[] {
                (x, y, type, target) => { callbacks++; draw(target); }
            });

            var source = new Rectangle(19, 37, 24, 18);
            var destination = new Rectangle(31, 47, 72, 54);
            var position = new Vector2(31.25f, 47.75f);
            var origin = new Vector2(7.5f, 12.25f);
            Action<SpriteBatch>[] overloads = {
                b => b.Draw(texture, position, Color.White),
                b => b.Draw(texture, position, source, Color.White),
                b => b.Draw(texture, position, source, Color.White, .3f, origin, 1.5f, SpriteEffects.FlipHorizontally, .4f),
                b => b.Draw(texture, position, source, Color.White, -.4f, origin, new Vector2(1.5f, .75f), SpriteEffects.FlipVertically, .6f),
                b => b.Draw(texture, destination, Color.White),
                b => b.Draw(texture, destination, source, Color.White),
                b => b.Draw(texture, destination, source, Color.White, .7f, origin,
                    SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically, .5f)
            };
            for (int i = 0; i < overloads.Length; i++)
            {
                Fresh(batch, flush);
                draw = overloads[i];
                draw(batch);
                Assert(submissions.Count == 1, "out-of-tile FNA Draw overload " + i + " is unchanged");
                Submission original = submissions[0];
                submissions.Clear();
                bool result = TileLoader.PreDraw(100, 100, TileID.Tables, batch);
                Pair("FNA Draw overload " + i, opacity);
                Assert(SameGeometry(original, submissions[0], false) && original.Color == submissions[0].Color,
                    "original command is unchanged for overload " + i);
                Assert(!result && callbacks == 1, "PreDraw returns false and calls once for overload " + i);
                flush.Invoke(batch, null);
                Assert(ReferenceEquals(flushEffect, effect) && configurations == 1 && flushes == 1
                    && Get(batch, "customEffect") == null && State(batch) == (false, 0),
                    "flush installs the shader temporarily and resets counters for overload " + i);
            }

            foreach (Color color in new[] { new Color(100, 80, 60, 0), new Color(0, 0, 0, 160),
                new Color(30, 110, 240, 20) })
            {
                Fresh(batch, flush);
                draw = b => b.Draw(texture, position, source, color);
                TileLoader.PreDraw(100, 100, TileID.Tables, batch);
                Pair("RGBA visibility " + color, opacity);
            }
            Fresh(batch, flush);
            draw = b => b.Draw(texture, position, source, Color.Transparent);
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Assert(submissions.Count == 1 && State(batch).Count == 0, "fully transparent RGBA gets no coating");

            draw = overloads[2];
            Action[] contexts = {
                () => TileLoader.PostDraw(100, 100, TileID.Tables, batch),
                () => TileLoader.SpecialDraw(TileID.Tables, 100, 100, batch),
                () => single.Invoke(native, new object[] { new TileDrawInfo(), false, 0,
                    new Vector2(1200), Vector2.Zero, 100, 100 })
            };
            for (int i = 0; i < contexts.Length; i++)
            {
                Fresh(batch, flush);
                contexts[i]();
                Pair("native/custom scoped callback " + i, opacity);
                Assert(callbacks == 1, "scoped original executes once for callback " + i);
                submissions.Clear();
                draw(batch);
                Assert(submissions.Count == 1, "entity/UI drawing after callback " + i + " remains uncoated");
            }

            foreach (string name in SpecialPasses)
            foreach (bool useTexture in new[] { false, true })
            {
                Fresh(batch, flush);
                nativeDraw = self => {
                    if (useTexture)
                        Assert(ReferenceEquals(textureQuery.Invoke(self, new object[] { tile, 100, 100 }), texture),
                            name + " preserves the texture query result");
                    else
                        Assert(Lighting.GetColor(100, 100) == queryColor, name + " preserves the lighting query result");
                    draw(batch);
                    if (useTexture) textureQuery.Invoke(self, new object[] { tile, 101, 100 });
                    else Lighting.GetColor(101, 100);
                    draw(batch);
                };
                typeof(TileDrawing).GetMethod(name, Hidden).Invoke(native, null);
                Assert(callbacks == 1 && submissions.Count == 3 && SameGeometry(submissions[0], submissions[1], true),
                    name + " coats queried artwork once and clears opacity at the unaffected coordinate, texture=" + useTexture);
                submissions.Clear();
                draw(batch);
                Assert(submissions.Count == 1, name + " restores the outside-drawing scope");
            }

            Fresh(batch, flush);
            TileLoader.PreDraw(101, 100, TileID.Tables, batch);
            Assert(submissions.Count == 1, "unaffected coordinates do not inherit object opacity");
            Fresh(batch, flush);
            draw = b => { throw new InvalidOperationException("fixture callback failure"); };
            bool callbackThrew = false;
            try { TileLoader.PreDraw(100, 100, TileID.Tables, batch); }
            catch (InvalidOperationException ex) when (ex.Message == "fixture callback failure") { callbackThrew = true; }
            draw = overloads[0];
            draw(batch);
            Assert(callbackThrew && callbacks == 1 && submissions.Count == 1,
                "throwing callback propagates once and restores the outside scope");

            // Reject unsupported batch state before adding a coating. Each case
            // flushes first, so per-batch guards cannot contaminate later cases.
            (string Field, object Value, object Restore)[] unsupported = {
                ("blendState", BlendState.Additive, BlendState.AlphaBlend),
                ("sortMode", SpriteSortMode.Texture, SpriteSortMode.Deferred),
                ("sortMode", SpriteSortMode.BackToFront, SpriteSortMode.Deferred),
                ("depthStencilState", DepthStencilState.Default, DepthStencilState.None),
                ("customEffect", customEffect, null),
                ("transformMatrix", Matrix.CreateTranslation(0, 0, 1), Matrix.Identity)
            };
            foreach (var item in unsupported)
            {
                Fresh(batch, flush);
                Set(batch, item.Field, item.Value);
                try
                {
                    TileLoader.PreDraw(100, 100, TileID.Tables, batch);
                    Assert(submissions.Count == 1 && State(batch).Count == 0,
                        "unsupported " + item.Field + " passes through without a coating");
                    flush.Invoke(batch, null);
                    Assert(configurations == 0 && ReferenceEquals(flushEffect,
                        item.Field == "customEffect" ? customEffect : null),
                        "unsupported " + item.Field + " retains its flush effect");
                }
                finally { Set(batch, item.Field, item.Restore); }
            }

            Fresh(batch, flush);
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            throwOnFlush = true;
            bool flushThrew = false;
            try { flush.Invoke(batch, null); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture flush failure") { flushThrew = true; }
            finally { throwOnFlush = false; }
            Assert(flushThrew && ReferenceEquals(flushEffect, effect) && configurations == 1
                && Get(batch, "customEffect") == null && State(batch) == (false, 0),
                "throwing native flush restores the effect and clears batch state in finally");

            Fresh(batch, flush);
            draw(batch);
            Submission unrelatedBefore = submissions[0];
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            batch.Draw(otherTexture, new Vector2(411.5f, 201.25f), new Color(23, 45, 67, 89));
            Assert(submissions.Count == 4 && SameGeometry(unrelatedBefore, submissions[1], false)
                && SameGeometry(submissions[1], submissions[2], true)
                && ReferenceEquals(submissions[3].Texture, otherTexture)
                && submissions[3].Color == new Color(23, 45, 67, 89),
                "mixed unrelated sprites and another texture retain original order, geometry and color");
            flush.Invoke(batch, null);
            Assert(ReferenceEquals(flushEffect, effect) && configurations == 1
                && Get(batch, "customEffect") == null && State(batch) == (false, 0),
                "mixed supported flush installs and restores the shader once");

            Matrix affine = Matrix.CreateScale(1.5f, .8f, 1f) * Matrix.CreateRotationZ(.3f)
                * Matrix.CreateTranslation(23.5f, -17.25f, 0);
            Set(batch, "transformMatrix", affine);
            try
            {
                foreach (bool negativeFirst in new[] { true, false })
                {
                    Fresh(batch, flush);
                    Action negative = () => batch.Draw(otherTexture, position, source, Color.White,
                        .3f, origin, 1.5f, SpriteEffects.FlipHorizontally, -.4f);
                    if (negativeFirst) negative();
                    TileLoader.PreDraw(100, 100, TileID.Tables, batch);
                    if (!negativeFirst) negative();
                    var state = State(batch);
                    Console.WriteLine($"Diagnostic: Deferred negativeFirst={negativeFirst}, "
                        + $"commands={submissions.Count}, guard={state.Negative}, Count={state.Count}.");
                    Assert(state.Negative && state.Count == (negativeFirst ? 0 : 1)
                        && submissions.Count == (negativeFirst ? 2 : 3),
                        "outside-scope negative original disables the entire flush, first=" + negativeFirst);
                    Submission negativeCommand = submissions[negativeFirst ? 0 : 2];
                    Assert(negativeCommand.Depth == -.4f && negativeCommand.Color == Color.White
                        && ReferenceEquals(negativeCommand.Texture, otherTexture),
                        "negative original remains unchanged, first=" + negativeFirst);
                    if (!negativeFirst)
                    {
                        Vector4 clipped = Vector4.Transform(new Vector4(31, 47, submissions[1].Depth, 1), affine);
                        Assert(clipped.Z < 0 && clipped.W == 1 && SameGeometry(submissions[0], submissions[1], true),
                            "already queued coating retains clipped negative Z under the accepted affine transform");
                    }
                    flush.Invoke(batch, null);
                    Assert(flushEffect == null && configurations == 0 && Get(batch, "customEffect") == null
                        && State(batch) == (false, 0),
                        "negative original prevents shader installation and flush clears its guard, first=" + negativeFirst);
                }
            }
            finally { Set(batch, "transformMatrix", Matrix.Identity); }

            // Simulate the native flush-before-enqueue order inside the supplied
            // original endpoint. Each clear below starts the recorded new queue.
            Fresh(batch, flush);
            draw = overloads[0];
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            beforeRecordPush = self => {
                beforeRecordPush = null;
                Assert(submissions.Count == 2 && State(self) == (false, 1),
                    "simulated rollover: old queue owns one coating before the incoming negative");
                flush.Invoke(self, null);
                Assert(ReferenceEquals(flushEffect, effect) && configurations == 1 && flushes == 1
                    && State(self) == (false, 0) && Get(self, "customEffect") == null,
                    "simulated rollover: old coating flush uses the shader before the negative is enqueued");
                submissions.Clear();
            };
            batch.Draw(otherTexture, position, source, Color.White, .3f, origin, 1.5f,
                SpriteEffects.FlipHorizontally, -.4f);
            Assert(beforeRecordPush == null && submissions.Count == 1 && submissions[0].Depth == -.4f
                && State(batch) == (true, 0),
                "simulated rollover: incoming negative belongs only to the new queue");
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Assert(submissions.Count == 2 && submissions[1].Depth == 0f && State(batch) == (true, 0),
                "simulated rollover: new queue negative blocks later object coatings");
            flush.Invoke(batch, null);
            Assert(flushEffect == null && configurations == 1 && flushes == 2 && State(batch) == (false, 0),
                "simulated rollover: new negative queue flush withholds the shader and clears its guard");

            Fresh(batch, flush);
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            int pushesUntilRollover = 2;
            Submission splitOriginal = null;
            beforeRecordPush = self => {
                if (--pushesUntilRollover != 0) return;
                beforeRecordPush = null;
                Assert(submissions.Count == 3 && State(self) == (false, 1),
                    "simulated split: original joins the old queue before its coating triggers rollover");
                splitOriginal = submissions[2];
                flush.Invoke(self, null);
                Assert(ReferenceEquals(flushEffect, effect) && configurations == 1 && flushes == 1
                    && State(self) == (false, 0),
                    "simulated split: old coating flush resets Count before the new coating is enqueued");
                submissions.Clear();
            };
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Assert(beforeRecordPush == null && pushesUntilRollover == 0 && submissions.Count == 1
                && State(batch) == (false, 1) && SameGeometry(splitOriginal, submissions[0], true)
                && submissions[0].Color == Color.White * opacity,
                "simulated split: new queue owns exactly the matching coating with Count one");
            flush.Invoke(batch, null);
            Assert(ReferenceEquals(flushEffect, effect) && configurations == 2 && flushes == 2
                && Get(batch, "customEffect") == null && State(batch) == (false, 0),
                "simulated split: new coating flush installs the shader and clears its own Count");

            Fresh(batch, flush);
            draw = b => { for (int i = 0; i < 4100; i++) overloads[0](b); };
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Assert(submissions.Count == 4100 * 2 && State(batch).Count == 4 && callbacks == 1 && flushes == 1,
                "dense frost retains every original and coating across the bounded 4096-coat flush");
            Fresh(batch, flush);
            draw = overloads[0];
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Pair("coating budget resets after flush", opacity);

            Fresh(batch, flush);
            Main.tileSolid[TileID.Stone] = true;
            Main.tileSolidTop[TileID.Stone] = false;
            Main.tileFrameImportant[TileID.Stone] = false;
            TileID.Sets.NotReallySolid[TileID.Stone] = false;
            tile.TileType = TileID.Stone;
            Tick(1078);
            typeof(TileGlowManager).GetMethod("UpdateGlowingTiles", Hidden).Invoke(manager, null);
            Tick(1084);
            sample[2] = 0f;
            bool stoneObject = (bool)typeof(TileGlowManager).GetMethod("TryGetObjectFrost", Hidden).Invoke(null, sample);
            TileLoader.PreDraw(100, 100, TileID.Stone, batch);
            Assert(!stoneObject && submissions.Count == 1, "cached terrain stone receives no object coating");
            tile.TileType = TileID.Tables;
            Tick(1090);
            typeof(TileGlowManager).GetMethod("UpdateGlowingTiles", Hidden).Invoke(manager, null);
            Tick(1096);
            sample[2] = 0f;
            Assert((bool)typeof(TileGlowManager).GetMethod("TryGetObjectFrost", Hidden).Invoke(null, sample),
                "restored table returns to the actual object cache");
            opacity = (float)sample[2];

            renderer.Unload();
            Assert(hooks.Count == 0 && Renderer.GetField("shader", Hidden).GetValue(null) == null
                && Renderer.GetField("getBlendState", Hidden).GetValue(null) == null && OwnedHooks() == baselineOwned,
                "Unload removes owned endpoints and clears shader/getter state");
            Fresh(batch, flush);
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Assert(submissions.Count == 1, "unloaded renderer adds no coating");
            renderer.Unload();
            Assert(OwnedHooks() == baselineOwned, "repeated Unload is safe");
            renderer.Load();
            renderer.Load();
            Assert(hooks.Count == 21 && OwnedHooks() == baselineOwned + 21, "reload and repeated Load do not duplicate endpoints");
            Renderer.GetField("shader", Hidden).SetValue(null, effect);
            Fresh(batch, flush);
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Pair("reloaded renderer", opacity);
            flush.Invoke(batch, null);
            renderer.Unload();
            Main.dedServ = true;
            try { renderer.Load(); }
            finally { Main.dedServ = false; }
            Assert(hooks.Count == 0 && OwnedHooks() == baselineOwned, "dedicated server installs no object renderer hooks");
            Console.WriteLine($"Completed {passed} object sprite geometry, scope, flush and lifecycle checks (no GPU rendering).");
        }
        finally
        {
            renderer.Unload();
            for (int i = installed.Count - 1; i >= 0; i--)
                HookEndpointManager.Remove(installed[i].Target, installed[i].Handler);
            pre.SetValue(null, oldPre);
            post.SetValue(null, oldPost);
            special.SetValue(null, oldSpecial);
            Main.spriteBatch = oldBatch;
            TileGlowManager.ClearAllGlows();
            Main.tileSolid[TileID.Tables] = oldSolid;
            Main.tileSolidTop[TileID.Tables] = oldTop;
            Main.tileFrameImportant[TileID.Tables] = oldImportant;
            TileID.Sets.NotReallySolid[TileID.Tables] = oldNotSolid;
            Main.tileSolid[TileID.Stone] = oldStoneSolid;
            Main.tileSolidTop[TileID.Stone] = oldStoneTop;
            Main.tileFrameImportant[TileID.Stone] = oldStoneImportant;
            TileID.Sets.NotReallySolid[TileID.Stone] = oldStoneNotSolid;
            tile.HasTile = oldHasTile;
            tile.TileType = oldType;
            tile.IsActuated = oldActuated;
            tile.LiquidAmount = oldLiquid;
            Main.dedServ = oldServer;
            Main.gameMenu = oldMenu;
            Main.netMode = oldMode;
            Main.screenWidth = oldWidth;
            Main.screenHeight = oldHeight;
            Main.screenPosition = oldPosition;
            Main.GameViewMatrix = oldView;
            clock.SetValue(null, oldTick);
            submissions.Clear();
            flushEffect = null;
            queryTexture = null;
            draw = null;
            beforeRecordPush = null;
            nativeDraw = null;
            throwOnFlush = false;
        }
    }
}
