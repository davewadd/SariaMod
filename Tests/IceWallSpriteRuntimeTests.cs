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
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;

// Runs the installed managed wall hooks, actual TileBatch.InternalDraw and FNA
// Draw normalization, TileBatch.End and owned SpriteBatch.Begin/End. A substituted
// WallDrawing body supplies commands; DrawBatch, PushSprite, FlushBatch
// and shader configuration stop before GPU submission.
// This verifies CPU geometry and scope, not painted pixels or in-game rendering.
internal static class IceWallSpriteRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Renderer = typeof(IceObjectSpriteRenderer);
    private static readonly List<NativeSubmission> originals = new();
    private static readonly List<Submission> submissions = new();
    private static readonly List<string> renderedOrder = new();
    private static Texture2D orderWallTexture;
    private static Texture2D orderObjectTexture;
    private static bool captureOrder;
    private static SpriteBatch ownedBatch;
    private static readonly Color lightColor = new Color(37, 91, 143, 201);
    private static Action nativeDraw;
    private static Action<SpriteBatch> callbackDraw;
    private static Effect flushEffect;
    private static Effect ownedFlushEffect;
    private static int nativeCalls, callbacks, lightQueries, flushes, configurations, passed;
    private static int nativeFlushes, ownedFlushes, ownedConfigurations;
    private static bool throwOnQueue, throwOnFlush, throwOnNativeEnd;
    private static SpriteBatch throwOnFlushBatch;
    private static Action<SpriteBatch, string> batchEvent;

    private sealed class NativeSubmission
    {
        internal TileBatch Batch;
        internal Texture2D Texture;
        internal Vector4 Destination, Source;
        internal Vector2 NegativeOrigin, TexStart, TexEnd;
        internal VertexColors Colors;
        internal float Rotation, Depth;
        internal bool Flushed;
    }

    private sealed class Submission
    {
        internal SpriteBatch Batch;
        internal Texture2D Texture;
        internal Color Color;
        // FNA normalized source, destination, normalized origin, sin/cos, depth, effects.
        internal float[] Geometry;
        internal float Depth => Geometry[12];
        internal bool Flushed;
    }

    private delegate void QueueRecorder(TileBatch self, Vector4 destination, Vector2 origin,
        VertexColors colors, Vector4 source, Vector2 texStart, Vector2 texEnd,
        Texture2D texture, float depth, float rotation);
    private delegate void QueueHook(QueueRecorder orig, TileBatch self, Vector4 destination, Vector2 origin,
        VertexColors colors, Vector4 source, Vector2 texStart, Vector2 texEnd,
        Texture2D texture, float depth, float rotation);
    private delegate void PushRecorder(SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects);

    private static void RecordQueue(QueueRecorder orig, TileBatch self, Vector4 destination, Vector2 origin,
        VertexColors colors, Vector4 source, Vector2 texStart, Vector2 texEnd,
        Texture2D texture, float depth, float rotation)
    {
        originals.Add(new NativeSubmission { Batch = self, Texture = texture,
            Destination = destination, Source = source, NegativeOrigin = origin,
            TexStart = texStart, TexEnd = texEnd, Colors = colors, Rotation = rotation, Depth = depth });
        if (throwOnQueue) throw new InvalidOperationException("fixture wall queue failure");
        // The installed QueueSprite/UpdateCurrentBatchDraw bodies only fill
        // managed arrays. Preserve their real geometry and queue count updates.
        orig(self, destination, origin, colors, source, texStart, texEnd, texture, depth, rotation);
    }

    private static void RecordPush(SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
    {
        submissions.Add(new Submission { Batch = self, Texture = texture, Color = color,
            Geometry = new[] { sx, sy, sw, sh, dx, dy, dw, dh, ox, oy, sin, cos, depth, effects } });
    }

    private static void RecordWalls(WallDrawing self) { nativeCalls++; nativeDraw(); }
    private static Color RecordLight(int x, int y) { lightQueries++; return lightColor; }
    private static void ConfigureWithoutGpu(SpriteBatch self)
    {
        if (ReferenceEquals(self, ownedBatch)) ownedConfigurations++;
        else configurations++;
        batchEvent?.Invoke(self, "configure");
    }
    private static void RecordFlush(SpriteBatch self)
    {
        if (ReferenceEquals(self, ownedBatch))
        {
            ownedFlushes++;
            ownedFlushEffect = (Effect)Get(self, "customEffect");
        }
        else
        {
            flushes++;
            flushEffect = (Effect)Get(self, "customEffect");
        }
        batchEvent?.Invoke(self, "flush");
        if (throwOnFlush && (throwOnFlushBatch == null || ReferenceEquals(self, throwOnFlushBatch)))
            throw new InvalidOperationException("fixture wall flush failure");
        if (captureOrder)
            foreach (Submission submission in submissions)
            {
                if (!ReferenceEquals(submission.Batch, self) || submission.Flushed) continue;
                submission.Flushed = true;
                string part = ReferenceEquals(submission.Texture, orderObjectTexture) ? "object"
                    : ReferenceEquals(submission.Texture, orderWallTexture) ? "coat" : "outline";
                if (part == "outline" && submission.Depth < 0) part = "outlineCoat";
                if (part == "object" && submission.Depth < 0) part = "objectCoat";
                renderedOrder.Add(part + (submission.Geometry[4] < 16 ? "A" : "B"));
            }
    }

    private static void RecordNativeFlush(TileBatch self)
    {
        nativeFlushes++;
        if (throwOnNativeEnd) throw new InvalidOperationException("fixture native wall End failure");
        if (captureOrder)
            foreach (NativeSubmission submission in originals)
                if (ReferenceEquals(submission.Batch, self) && !submission.Flushed)
                {
                    submission.Flushed = true;
                    renderedOrder.Add("native" + (submission.Destination.X < 16 ? "A" : "B"));
                }
        ResetNativeQueue(self);
    }

    private static bool NativeQueueEmpty(TileBatch batch) => (int)Get(batch, "_lastBatchDrawGroupIndex") == 0
        && (int)Get(((IList)Get(batch, "_batchDrawGroups"))[0], "SpriteCount") == 0;

    private static void ResetNativeQueue(TileBatch batch)
    {
        var groups = (IList)Get(batch, "_batchDrawGroups");
        int lastGroup = (int)Get(batch, "_lastBatchDrawGroupIndex");
        for (int i = 0; i <= lastGroup; i++)
            groups[i].GetType().GetMethod("Reset", Hidden).Invoke(groups[i], null);
        FieldInfo current = typeof(TileBatch).GetField("_currentBatchDrawInfo", Hidden);
        current.SetValue(batch, current.FieldType.GetField("Empty", Hidden).GetValue(null));
        Set(batch, "_lastBatchDrawGroupIndex", 0);
    }

    private static object Get(object target, string name) => target.GetType().GetField(name, Hidden).GetValue(target);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Hidden).SetValue(target, value);
    private static void Tick(uint value) => typeof(Main).GetField("_gameUpdateCount", Hidden).SetValue(null, value);
    private static T Fake<T>() where T : class
    {
        var result = (T)FormatterServices.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(result);
        return result;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: wall sprite: {message}; "
            + $"nativeCalls={nativeCalls}, callbacks={callbacks}, lightQueries={lightQueries}, "
            + $"originals={originals.Count}, spritePushes={submissions.Count}, "
            + $"flushes={flushes}, configurations={configurations}, nativeFlushes={nativeFlushes}, "
            + $"ownedFlushes={ownedFlushes}, pending={PendingCount()}");
        passed++;
        Console.WriteLine("PASS: wall sprite: " + message);
    }

    private static int OwnedHooks()
    {
        var owned = (IDictionary)typeof(HookEndpointManager).GetField("OwnedHookLists", Hidden).GetValue(null);
        return (owned[Renderer.Assembly] as IList)?.Count ?? 0;
    }

    private static (bool Negative, int Count) State(SpriteBatch batch)
    {
        object table = Renderer.GetField("batches", Hidden).GetValue(null);
        object[] args = { batch, null };
        if (!(bool)table.GetType().GetMethod("TryGetValue").Invoke(table, args)) return (false, 0);
        return ((bool)Get(args[1], "NegativeOriginal"),
            (int)Get(args[1], "Count") + (int)Get(args[1], "NativeWallCount"));
    }

    private static int PendingCount() => ((IList)Renderer.GetField("pendingWalls", Hidden).GetValue(null)).Count;

    private static void UnloadRenderer(IceObjectSpriteRenderer renderer)
    {
        // The uninitialized GPU stand-in has no native buffers to dispose.
        // Detach it before exercising the renderer's hook/state cleanup.
        if (ReferenceEquals(Renderer.GetField("wallBatch", Hidden).GetValue(null), ownedBatch))
            Renderer.GetField("wallBatch", Hidden).SetValue(null, null);
        renderer.Unload();
    }

    private static bool GettersCleared()
    {
        foreach (FieldInfo field in Renderer.GetFields(Hidden))
            if (field.IsStatic && typeof(Delegate).IsAssignableFrom(field.FieldType)
                && (field.Name == "isTileBatchEmpty" || field.Name.StartsWith("get", StringComparison.Ordinal)
                    || field.Name.StartsWith("set", StringComparison.Ordinal))
                && field.GetValue(null) != null) return false;
        return true;
    }

    private static void BatchDefaults(SpriteBatch batch, bool open)
    {
        Set(batch, "beginCalled", open);
        Set(batch, "sortMode", SpriteSortMode.Deferred);
        Set(batch, "blendState", BlendState.AlphaBlend);
        Set(batch, "samplerState", SamplerState.PointClamp);
        Set(batch, "depthStencilState", DepthStencilState.None);
        Set(batch, "rasterizerState", RasterizerState.CullCounterClockwise);
        Set(batch, "transformMatrix", Matrix.Identity);
        Set(batch, "customEffect", null);
    }

    private static void Fresh(SpriteBatch batch, MethodInfo flush)
    {
        throwOnQueue = throwOnFlush = throwOnNativeEnd = false;
        throwOnFlushBatch = null;
        flush.Invoke(batch, null);
        ResetNativeQueue(Main.tileBatch);
        originals.Clear();
        submissions.Clear();
        nativeCalls = callbacks = lightQueries = flushes = configurations = 0;
        nativeFlushes = ownedFlushes = ownedConfigurations = 0;
        flushEffect = null;
        ownedFlushEffect = null;
    }

    private static bool SameColors(VertexColors a, VertexColors b) =>
        a.TopLeftColor == b.TopLeftColor && a.TopRightColor == b.TopRightColor
        && a.BottomLeftColor == b.BottomLeftColor && a.BottomRightColor == b.BottomRightColor;

    private static bool SameNative(NativeSubmission a, NativeSubmission b) =>
        ReferenceEquals(a.Batch, b.Batch) && ReferenceEquals(a.Texture, b.Texture)
        && a.Destination == b.Destination && a.Source == b.Source && a.NegativeOrigin == b.NegativeOrigin
        && a.TexStart == b.TexStart && a.TexEnd == b.TexEnd && SameColors(a.Colors, b.Colors)
        && a.Rotation == b.Rotation && a.Depth == b.Depth;

    private static bool SameSprite(Submission a, Submission b, bool coating)
    {
        if (!ReferenceEquals(a.Batch, b.Batch) || !ReferenceEquals(a.Texture, b.Texture)) return false;
        for (int i = 0; i < a.Geometry.Length; i++)
        {
            float value = b.Geometry[i];
            if (i == 12 && coating) value = value == -2f ? 0f : -value;
            if (BitConverter.SingleToInt32Bits(a.Geometry[i]) != BitConverter.SingleToInt32Bits(value)) return false;
        }
        return true;
    }

    private static bool NativeGeometryMatches(NativeSubmission native, Submission coat)
    {
        if (!ReferenceEquals(native.Texture, coat.Texture)
            || coat.Depth != (native.Depth == 0f ? -2f : -native.Depth)) return false;
        float[] g = coat.Geometry;
        float sin = (float)Math.Sin(native.Rotation), cos = (float)Math.Cos(native.Rotation);
        for (int corner = 0; corner < 4; corner++)
        {
            int x = corner & 1, y = corner >> 1;
            float nx = (native.NegativeOrigin.X / native.Source.Z + x) * native.Destination.Z;
            float ny = (native.NegativeOrigin.Y / native.Source.W + y) * native.Destination.W;
            Vector2 expected = new Vector2(native.Destination.X + nx * cos - ny * sin,
                native.Destination.Y + nx * sin + ny * cos);
            float px = (x - g[8]) * g[6], py = (y - g[9]) * g[7];
            Vector2 actual = new Vector2(g[4] + px * g[11] - py * g[10],
                g[5] + px * g[10] + py * g[11]);
            Vector2 expectedUv = new Vector2(x == 0 ? native.TexStart.X : native.TexEnd.X,
                y == 0 ? native.TexStart.Y : native.TexEnd.Y);
            int effects = (int)g[13];
            Vector2 actualUv = new Vector2(g[0] + (x ^ (effects & 1)) * g[2],
                g[1] + (y ^ ((effects >> 1) & 1)) * g[3]);
            if (Vector2.DistanceSquared(expected, actual) > .000001f
                || Vector2.DistanceSquared(expectedUv, actualUv) > .00000000001f)
            {
                Console.WriteLine($"Diagnostic: wall corner={corner}, native={expected}, proxy={actual}, "
                    + $"nativeUV={expectedUv}, proxyUV={actualUv}, nativeDepth={native.Depth:R}, tag={coat.Depth:R}.");
                return false;
            }
        }
        return true;
    }

    private static void CheckCoat(Submission coat, Color originalColor, float opacity, string label)
    {
        float visibility = Math.Max(Math.Max(originalColor.A, originalColor.R), Math.Max(originalColor.G, originalColor.B)) / 255f;
        Assert(coat.Color == Color.White * (opacity * visibility), label + " uses cached wall opacity and original visibility");
    }

    // These checks cover the original wall coat path. DEBUG sends frost and heat
    // wall coats through the tile batch quads, which need a real graphics device
    // (HeatCoatingRuntimeTests.CheckCoatEverything covers the DEBUG limits).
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
        var renderer = new IceObjectSpriteRenderer();
        var installed = new List<(MethodInfo Target, Delegate Handler)>();
        var batch = Fake<SpriteBatch>();
        var backing = Fake<SpriteBatch>();
        var otherBatch = Fake<SpriteBatch>();
        ownedBatch = Fake<SpriteBatch>();
        var tileBatch = Fake<TileBatch>();
        var walls = Fake<WallDrawing>();
        var texture = Fake<Texture2D>();
        var paintedTexture = Fake<Texture2D>();
        var effect = Fake<Effect>();
        var customEffect = Fake<Effect>();
        MethodInfo flush = typeof(SpriteBatch).GetMethod("FlushBatch", Hidden);
        MethodInfo internalDraw = typeof(TileBatch).GetMethod("InternalDraw", Hidden);
        MethodInfo drawWalls = typeof(WallDrawing).GetMethod("DrawWalls", Hidden);
        MethodInfo endTiles = typeof(TileBatch).GetMethod("End", Hidden);
        FieldInfo pre = typeof(WallLoader).GetField("HookPreDraw", Hidden);
        FieldInfo post = typeof(WallLoader).GetField("HookPostDraw", Hidden);
        FieldInfo tilePre = typeof(TileLoader).GetField("HookPreDraw", Hidden);
        FieldInfo clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
        FieldInfo diagnostics = typeof(TileGlowManager).GetField("nextDiagnosticTick", Hidden);
        object oldPre = pre.GetValue(null), oldPost = post.GetValue(null), oldTilePre = tilePre.GetValue(null);
        object oldTick = clock.GetValue(null), oldDiagnostics = diagnostics.GetValue(null);
        SpriteBatch oldBatch = Main.spriteBatch;
        TileBatch oldTileBatch = Main.tileBatch;
        bool oldServer = Main.dedServ, oldMenu = Main.gameMenu;
        int oldMode = Main.netMode, oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
        Vector2 oldPosition = Main.screenPosition;
        var oldView = Main.GameViewMatrix;
        bool oldSolid = Main.tileSolid[TileID.Tables], oldTop = Main.tileSolidTop[TileID.Tables];
        bool oldImportant = Main.tileFrameImportant[TileID.Tables], oldNotSolid = TileID.Sets.NotReallySolid[TileID.Tables];
        var savedTiles = new List<(int X, bool HasTile, ushort Type, ushort Wall, bool Actuated, byte Liquid)>();
        foreach (int x in new[] { 100, 104, 110 })
        {
            Tile tile = Main.tile[x, 100];
            savedTiles.Add((x, tile.HasTile, tile.TileType, tile.WallType, tile.IsActuated, tile.LiquidAmount));
        }

        void Install(MethodInfo target, Delegate handler)
        {
            if (target == null) throw new MissingMethodException("Wall fixture endpoint was not found.");
            HookEndpointManager.Add(target, handler);
            installed.Add((target, handler));
        }
        void DrawNative(Texture2D image, Vector4 destination, Rectangle? source, Color color,
            float rotation, Vector2 origin, SpriteEffects effects, float depth) =>
            internalDraw.Invoke(tileBatch, new object[] { image, destination, source,
                new VertexColors(color), rotation, origin, effects, depth });
        void EndNative() => endTiles.Invoke(tileBatch, null);
        void RunWalls(Action body, bool end = true)
        {
            Action previousDraw = nativeDraw;
            nativeDraw = body;
            try { drawWalls.Invoke(walls, null); }
            finally { nativeDraw = previousDraw; }
            if (end) EndNative();
        }
        void SelectWall(int x, int y)
        {
            // Use the real native coordinate boundary without adding callback
            // artwork or callback counts to the geometry/lifecycle fixtures.
            object callbacksBefore = pre.GetValue(null);
            pre.SetValue(null, Array.Empty<Func<int, int, int, SpriteBatch, bool>>());
            try
            {
                if (!WallLoader.PreDraw(x, y, Main.tile[x, y].WallType, batch))
                    throw new InvalidOperationException("Fixture native wall boundary unexpectedly cancelled drawing.");
            }
            finally { pre.SetValue(null, callbacksBefore); }
        }
        Color NativeLight(int x, int y)
        {
            SelectWall(x, y);
            return Lighting.GetColor(x, y);
        }
        bool Sample(string method, int x, out float sampledOpacity)
        {
            object[] args = { x, 100, 0f };
            bool found = (bool)typeof(TileGlowManager).GetMethod(method, Hidden).Invoke(null, args);
            sampledOpacity = (float)args[2];
            return found;
        }

        try
        {
            Main.dedServ = Main.gameMenu = false;
            Main.netMode = NetmodeID.SinglePlayer;
            Main.screenPosition = new Vector2(1200.25f, 1200.5f);
            Main.screenWidth = 1280;
            Main.screenHeight = 720;
            Main.GameViewMatrix = new SpriteViewMatrix(null);
            Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1280, 720));
            Main.spriteBatch = batch;
            Main.tileBatch = tileBatch;
            Main.tileSolid[TileID.Tables] = false;
            Main.tileSolidTop[TileID.Tables] = Main.tileFrameImportant[TileID.Tables] = true;
            TileID.Sets.NotReallySolid[TileID.Tables] = false;
            foreach (var saved in savedTiles)
            {
                Tile tile = Main.tile[saved.X, 100];
                tile.HasTile = saved.X == 110;
                tile.TileType = TileID.Tables;
                tile.WallType = saved.X == 110 ? (ushort)0 : (ushort)WallID.Stone;
                tile.IsActuated = false;
                tile.LiquidAmount = 0;
            }
            TileGlowManager.ClearAllGlows();
            Tick(1000);
            TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
            TileGlowManager.ApplyGlowToTile(110, 100, 0f, 64f);
            diagnostics.SetValue(null, int.MaxValue);
            var manager = new TileGlowManager();
            foreach (uint tick in new uint[] { 1060, 1066 })
            {
                Tick(tick);
                typeof(TileGlowManager).GetMethod("UpdateGlowingTiles", Hidden).Invoke(manager, null);
            }
            Tick(1072);
            bool frosted = Sample("TryGetWallFrost", 100, out float opacity);
            Console.WriteLine($"Diagnostic: wall cache valid={frosted}, opacity={opacity:R}, tick={Main.GameUpdateCount}.");
            Assert(frosted && opacity > 1f / 255f && !Sample("TryGetObjectFrost", 100, out _),
                "wall-only cell is chilled in the separate wall cache without a foreground object");
            Assert(!Sample("TryGetWallFrost", 104, out _) && !Sample("TryGetWallFrost", 110, out _)
                && Sample("TryGetObjectFrost", 110, out _), "unaffected wall and chilled foreground cell do not borrow wall opacity");

            Set(texture, "<Width>k__BackingField", 128);
            Set(texture, "<Height>k__BackingField", 256);
            Set(paintedTexture, "<Width>k__BackingField", 96);
            Set(paintedTexture, "<Height>k__BackingField", 192);
            BatchDefaults(batch, true);
            BatchDefaults(backing, false); // TileBatch.Begin has already ended its backing SpriteBatch.
            BatchDefaults(otherBatch, true);
            BatchDefaults(ownedBatch, false);
            Set(tileBatch, "_spriteBatch", backing);
            Set(tileBatch, "_sortMode", SpriteSortMode.Deferred);
            FieldInfo nativeGroups = typeof(TileBatch).GetField("_batchDrawGroups", Hidden);
            var groups = (IList)Activator.CreateInstance(nativeGroups.FieldType);
            groups.Add(Activator.CreateInstance(nativeGroups.FieldType.GetGenericArguments()[0], true));
            nativeGroups.SetValue(tileBatch, groups);
            ResetNativeQueue(tileBatch);
            typeof(MonoModHooks).GetMethod("Initialize", Hidden).Invoke(null, null);
            Install(typeof(SpriteBatch).GetMethod("PushSprite", Hidden), (PushRecorder)RecordPush);
            Install(flush, (Action<SpriteBatch>)RecordFlush);
            Install(Renderer.GetMethod("ConfigureShader", Hidden), (Action<SpriteBatch>)ConfigureWithoutGpu);
            Install(typeof(TileBatch).GetMethod("QueueSprite", Hidden), (QueueHook)RecordQueue);
            Install(typeof(TileBatch).GetMethod("DrawBatch", Hidden), (Action<TileBatch>)RecordNativeFlush);
            Install(drawWalls, (Action<WallDrawing>)RecordWalls);
            Install(typeof(Lighting).GetMethod("GetColor", Hidden, null, new[] { typeof(int), typeof(int) }, null),
                (Func<int, int, Color>)RecordLight);
            int baselineOwned = OwnedHooks();
            var hooks = (List<(MethodInfo Target, Delegate Handler)>)Renderer.GetField("hooks", Hidden).GetValue(renderer);

            // Fail each added registration slot deliberately; these are lifecycle
            // negative controls, not alternate renderer implementation attempts.
            for (int failAt = 17; failAt <= 21; failAt++)
            {
                int attempted = 0;
                Func<MethodBase, Delegate, bool> reject = (target, handler) => {
                    if (handler.Method.DeclaringType == Renderer && ++attempted == failAt)
                        throw new InvalidOperationException("fixture wall registration failure");
                    return true;
                };
                bool rolledBack = false;
                HookEndpointManager.OnAdd += reject;
                try { renderer.Load(); }
                catch (Exception ex) when (ex.GetBaseException().Message == "fixture wall registration failure") { rolledBack = true; }
                finally { HookEndpointManager.OnAdd -= reject; }
                Assert(rolledBack && attempted == failAt && hooks.Count == 0 && OwnedHooks() == baselineOwned
                    && GettersCleared(), "registration failure at endpoint " + failAt + " removes every prior hook and getter");
            }
            var mod = new global::SariaMod.SariaMod();
            PropertyInfo modFile = typeof(Mod).GetProperty("File", Hidden);
            modFile.SetValue(mod, Activator.CreateInstance(modFile.PropertyType, Hidden, null,
                new object[] { "in-memory-wall-fixture.tmod", "SariaMod", new Version(1, 0) }, null));
            typeof(Mod).GetProperty("Code").SetValue(mod, Renderer.Assembly);
            // The object fixture already registers this ModSystem in the same
            // process. Repeating ILoadable.Load caused LoadErrorDuplicateName;
            // attach the fixture Mod and exercise Load without registering again.
            typeof(ModType).GetProperty("Mod", Hidden).SetValue(renderer, mod);
            Assert(ReferenceEquals(renderer.Mod, mod), "fixture Mod is attached without duplicate content registration");
            Console.WriteLine("Diagnostic: wall fixture calls renderer.Load directly; real MonoModHooks ownership policy remains active.");
            renderer.Load();
            Assert(hooks.Count == 21 && OwnedHooks() == baselineOwned + 21
                && hooks.TrueForAll(h => Equals(HookEndpointManager.GetOwner(h.Handler), Renderer.Assembly)),
                "real loader policy installs twenty-one managed hooks with SariaMod ownership");
            Assert(!((HashSet<Assembly>)typeof(MonoModHooks).GetField("NativeDetouringGranted", Hidden)
                .GetValue(null)).Contains(Renderer.Assembly), "wall support does not request native detouring permission");
            Assert(Renderer.GetField("shader", Hidden).GetValue(null) == null, "Load does not request the GPU shader asset");
            Renderer.GetField("shader", Hidden).SetValue(null, effect);
            Renderer.GetField("wallBatch", Hidden).SetValue(null, ownedBatch);
            pre.SetValue(null, new Func<int, int, int, SpriteBatch, bool>[] {
                (x, y, type, target) => { callbacks++; callbackDraw(target); return false; }
            });
            post.SetValue(null, new Action<int, int, int, SpriteBatch>[] {
                (x, y, type, target) => { callbacks++; callbackDraw(target); }
            });
            tilePre.SetValue(null, new Func<int, int, int, SpriteBatch, bool>[] {
                (x, y, type, target) => { callbacks++; callbackDraw(target); return false; }
            });

            var destination = new Vector4(31.25f, 47.75f, 72.5f, 53.25f);
            var frame = new Rectangle(19, 37, 24, 18);
            var origin = new Vector2(7.5f, 12.25f);
            Action nativeCommand = () => DrawNative(paintedTexture, destination, frame, lightColor,
                .3f, origin, SpriteEffects.FlipHorizontally, .4f);
            Action<SpriteBatch> spriteCommand = target => target.Draw(paintedTexture,
                new Vector2(destination.X, destination.Y), frame, lightColor, .3f, origin,
                new Vector2(destination.Z / frame.Width, destination.W / frame.Height), SpriteEffects.FlipHorizontally, .4f);
            callbackDraw = spriteCommand;

            string drainMode = Environment.GetEnvironmentVariable("SARIA_WALL_DRAIN_BASELINE");
            void RunDrainCases(string mode, bool focused)
            {
                // Deliberately withhold End interception after native drawing.
                // DrawBatch still uses the GPU recorder installed above. This
                // proves caller-boundary behavior, not a live JIT hook bypass.
                MethodInfo drawBatch = typeof(TileBatch).GetMethod("DrawBatch", Hidden);
                bool expectRecovery = mode == "fixed";
                int installedBeforeDrain = installed.Count;
                Action<SpriteBatch> previousCallback = callbackDraw;
                int endEntries = 0, pendingAtEndEntry = -1, pendingAtEndExit = -1;
                int queuedCount = 0, beforeCoated = 0;
                string route = "setup";
                Install(Renderer.GetMethod("WallEnd", Hidden),
                    (Action<Action<Action<TileBatch>, TileBatch>, Action<TileBatch>, TileBatch>)
                    ((next, nativeEnd, self) => {
                        endEntries++;
                        pendingAtEndEntry = PendingCount();
                        Console.WriteLine($"Diagnostic: wall drain route={route}, stage=WallEnd-entry, "
                            + $"endEntries={endEntries}, queuedCount={queuedCount}, pending={pendingAtEndEntry}.");
                        try { next(nativeEnd, self); }
                        finally
                        {
                            pendingAtEndExit = PendingCount();
                            Console.WriteLine($"Diagnostic: wall drain route={route}, stage=WallEnd-exit, "
                                + $"endEntries={endEntries}, pending={pendingAtEndExit}.");
                        }
                    }));
                int WallCoats() => (int)Renderer.GetField("wallSprites", Hidden).GetValue(null) - beforeCoated;
                void TraceDrain(string stage) => Console.WriteLine(
                    $"Diagnostic: wall drain mode={mode}, route={route}, stage={stage}, queuedCount={queuedCount}, "
                    + $"pending={PendingCount()}, endEntries={endEntries}, nativeQueued={originals.Count}, "
                    + $"nativeRenderedRecorded={originals.FindAll(s => s.Flushed).Count}, "
                    + $"nativeGroupIndex={Get(tileBatch, "_lastBatchDrawGroupIndex")}, "
                    + $"nativeGroup0Sprites={Get(((IList)Get(tileBatch, "_batchDrawGroups"))[0], "SpriteCount")}, "
                    + $"nativeQueueEmpty={NativeQueueEmpty(tileBatch)}, "
                    + $"nativeFlushes={nativeFlushes}, ownerFlushes={flushes}, ownedFlushes={ownedFlushes}, "
                    + $"walls={WallCoats()}, order={string.Join(",", renderedOrder)}.");

                // Seed a second adjacent cell only for this focused mode.
                Tile adjacent = Main.tile[101, 100];
                var savedAdjacent = (HasTile: adjacent.HasTile, Type: adjacent.TileType,
                    Wall: adjacent.WallType, Actuated: adjacent.IsActuated, Liquid: adjacent.LiquidAmount);
                try
                {
                    adjacent.HasTile = false;
                    adjacent.WallType = WallID.Stone;
                    adjacent.IsActuated = false;
                    adjacent.LiquidAmount = 0;
                    TileGlowManager.ApplyGlowToTile(101, 100, 0f, 64f);
                    foreach (uint tick in new uint[] { 1078, 1084 })
                    {
                        Tick(tick);
                        typeof(TileGlowManager).GetMethod("UpdateGlowingTiles", Hidden).Invoke(manager, null);
                    }
                    Tick(1090);
                    Assert(Sample("TryGetWallFrost", 100, out float firstOpacity) && firstOpacity > 1f / 255f
                        && Sample("TryGetWallFrost", 101, out float secondOpacity) && secondOpacity > 1f / 255f,
                        "drain baseline has two adjacent chilled wall cells");

                    foreach (bool deliverEnd in new[] { false, true })
                    {
                        Fresh(batch, flush);
                        if (!(bool)Get(batch, "beginCalled"))
                            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
                        renderedOrder.Clear();
                        orderWallTexture = paintedTexture;
                        captureOrder = true;
                        route = deliverEnd ? "delivered-End" : "withheld-End";
                        endEntries = queuedCount = 0;
                        pendingAtEndEntry = pendingAtEndExit = -1;
                        beforeCoated = (int)Renderer.GetField("wallSprites", Hidden).GetValue(null);
                        RunWalls(() => {
                            for (int piece = 0; piece < 2; piece++)
                            {
                                SelectWall(100 + piece, 100);
                                DrawNative(paintedTexture, new Vector4(piece * 16, 0, 32, 32),
                                    new Rectangle(0, 0, 32, 32), Color.White, 0, Vector2.Zero, SpriteEffects.None, 0);
                            }
                        }, end: false);
                        // Visible original outlines share Main's queue. Submit
                        // outside chilled scope so walls counts native coats only.
                        for (int piece = 0; piece < 2; piece++)
                            batch.Draw(texture, new Vector2(piece * 16 + 8, 0),
                                new Rectangle(0, 0, 16, 2), Color.White);
                        queuedCount = PendingCount();
                        TraceDrain("captured");
                        Assert(queuedCount == 2 && originals.Count == 2 && State(batch) == (false, 2)
                            && !NativeQueueEmpty(tileBatch) && (int)Get(groups[0], "SpriteCount") == 2
                            && originals[0].Destination == new Vector4(0, 0, 32, 32)
                            && originals[1].Destination == new Vector4(16, 0, 32, 32)
                            && submissions.Count == 2 && submissions.TrueForAll(s => s.Color == Color.White
                                && s.Depth == 0f && ReferenceEquals(s.Batch, batch))
                            && nativeFlushes == 0 && ownedFlushes == 0 && endEntries == 0 && WallCoats() == 0,
                            route + " captures overlapping 32px walls and queues two visible original outlines");

                        if (deliverEnd) EndNative();
                        else drawBatch.Invoke(tileBatch, null);
                        TraceDrain("after-native-draw");
                        Assert(nativeFlushes == 1 && originals.TrueForAll(s => s.Flushed)
                            && NativeQueueEmpty(tileBatch)
                            && endEntries == (deliverEnd ? 1 : 0)
                            && PendingCount() == (deliverEnd ? 0 : 2)
                            && WallCoats() == (deliverEnd ? 2 : 0)
                            && ownedFlushes == (deliverEnd ? 1 : 0)
                            && string.Join(",", renderedOrder) == (deliverEnd
                                ? "nativeA,nativeB,coatA,coatB" : "nativeA,nativeB")
                            && (!deliverEnd || pendingAtEndEntry == 2 && pendingAtEndExit == 0),
                            route + " records native rendering and observes whether the coating drain was delivered");

                        TraceDrain("before-owner-End");
                        batch.End(); // Actual FNA End reaches the hooked owner FlushBatch.
                        TraceDrain("after-owner-End");
                        bool expectCoats = deliverEnd || expectRecovery;
                        string expectedOrder = expectCoats ? "nativeA,nativeB,coatA,coatB,outlineA,outlineB"
                            : "nativeA,nativeB,outlineA,outlineB";
                        Assert(flushes == 1 && PendingCount() == 0 && State(batch) == (false, 0)
                            && Renderer.GetField("wallOwner", Hidden).GetValue(null) == null
                            && !(bool)Get(batch, "beginCalled") && submissions.TrueForAll(s => s.Flushed)
                            && endEntries == (deliverEnd ? 1 : 0) && WallCoats() == (expectCoats ? 2 : 0)
                            && ownedFlushes == (expectCoats ? 1 : 0)
                            && string.Join(",", renderedOrder) == expectedOrder,
                            route + (expectRecovery && !deliverEnd
                                ? " owner flush recovers coatings after native queue empty and before outlines"
                                : " owner flush preserves outline order and clears pending coatings and reservations"));

                        if (!deliverEnd)
                        {
                            EndNative();
                            TraceDrain("late-End");
                            Assert(endEntries == 1 && pendingAtEndEntry == 0 && pendingAtEndExit == 0
                                && PendingCount() == 0 && ownedFlushes == (expectRecovery ? 1 : 0)
                                && WallCoats() == (expectRecovery ? 2 : 0)
                                && submissions.Count == (expectRecovery ? 4 : 2)
                                && string.Join(",", renderedOrder) == expectedOrder,
                                expectRecovery ? "late delivered WallEnd does not replay recovered coatings"
                                    : "late delivered WallEnd cannot recover coatings removed by the owner flush");
                        }
                    }
                    if (expectRecovery)
                    {
                        var objectImage = Fake<Texture2D>();
                        Set(objectImage, "<Width>k__BackingField", 32);
                        Set(objectImage, "<Height>k__BackingField", 32);
                        orderObjectTexture = objectImage;
                        Assert(Sample("TryGetObjectFrost", 110, out float objectOpacity)
                            && objectOpacity > 1f / 255f, "recovery ordering control has a chilled foreground object");

                        void QueueRecoveryScene(bool taggedObject)
                        {
                            captureOrder = false;
                            batchEvent = null;
                            Fresh(batch, flush);
                            if (!(bool)Get(batch, "beginCalled"))
                                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
                            renderedOrder.Clear();
                            captureOrder = true;
                            endEntries = queuedCount = 0;
                            pendingAtEndEntry = pendingAtEndExit = -1;
                            beforeCoated = (int)Renderer.GetField("wallSprites", Hidden).GetValue(null);
                            RunWalls(() => {
                                for (int piece = 0; piece < 2; piece++)
                                {
                                    SelectWall(100 + piece, 100);
                                    DrawNative(paintedTexture, new Vector4(piece * 16, 0, 32, 32),
                                        new Rectangle(0, 0, 32, 32), Color.White, 0, Vector2.Zero, SpriteEffects.None, 0);
                                }
                            }, end: false);
                            for (int piece = 0; piece < 2; piece++)
                                batch.Draw(texture, new Vector2(piece * 16 + 8, 0),
                                    new Rectangle(0, 0, 16, 2), Color.White);
                            if (taggedObject)
                            {
                                callbackDraw = target => target.Draw(objectImage, new Vector2(64, 0),
                                    new Rectangle(0, 0, 16, 16), Color.White);
                                try { TileLoader.PreDraw(110, 100, TileID.Tables, batch); }
                                finally { callbackDraw = previousCallback; }
                            }
                            queuedCount = PendingCount();
                            TraceDrain("captured");
                            Assert(queuedCount == 2 && !NativeQueueEmpty(tileBatch)
                                && (int)Get(groups[0], "SpriteCount") == 2 && endEntries == 0
                                && State(batch) == (false, taggedObject ? 3 : 2)
                                && submissions.Count == (taggedObject ? 4 : 2)
                                && (!taggedObject || SameSprite(submissions[2], submissions[3], true)
                                    && submissions[3].Depth < 0 && submissions[3].Color != Color.Transparent),
                                route + " captures native walls and retains the owner's tagged object allowance");
                        }

                        foreach (string failure in new[] { "none", "coating", "owner" })
                        {
                            route = "recovery-" + failure;
                            QueueRecoveryScene(taggedObject: true);
                            var batchEvents = new List<string>();
                            var flushConfigurations = new List<string>();
                            string lastConfiguration = "none";
                            batchEvent = (currentBatch, stage) => {
                                string role = ReferenceEquals(currentBatch, ownedBatch) ? "coating" : "owner";
                                batchEvents.Add(role + "-" + stage);
                                if (stage == "configure") lastConfiguration = role;
                                else flushConfigurations.Add(role + "-uses-" + lastConfiguration);
                            };
                            drawBatch.Invoke(tileBatch, null);
                            TraceDrain("native-complete-before-owner");
                            Assert(NativeQueueEmpty(tileBatch) && PendingCount() == 2 && nativeFlushes == 1
                                && originals.TrueForAll(s => s.Flushed) && batchEvents.Count == 0 && endEntries == 0,
                                route + " native geometry completes with coatings pending and no owner configuration");
                            throwOnFlush = failure != "none";
                            throwOnFlushBatch = failure == "coating" ? ownedBatch : batch;
                            bool recoveryThrew = false;
                            try { batch.End(); }
                            catch (Exception ex) when (ex.GetBaseException().Message == "fixture wall flush failure")
                            { recoveryThrew = true; }
                            finally { throwOnFlush = false; throwOnFlushBatch = null; }
                            TraceDrain("owner-complete-or-threw");
                            bool ownerReached = failure != "coating";
                            Console.WriteLine($"Diagnostic: wall drain route={route}, threw={recoveryThrew}, "
                                + $"events={string.Join(",", batchEvents)}, configurations={string.Join(",", flushConfigurations)}.");
                            Assert(recoveryThrew == (failure != "none") && ownedConfigurations == 1 && ownedFlushes == 1
                                && configurations == (ownerReached ? 1 : 0) && flushes == (ownerReached ? 1 : 0)
                                && string.Join(",", batchEvents) == (ownerReached
                                    ? "coating-configure,coating-flush,owner-configure,owner-flush"
                                    : "coating-configure,coating-flush")
                                && string.Join(",", flushConfigurations) == (ownerReached
                                    ? "coating-uses-coating,owner-uses-owner" : "coating-uses-coating")
                                && ReferenceEquals(ownedFlushEffect, effect)
                                && (!ownerReached || ReferenceEquals(flushEffect, effect)),
                                route + " configures the shared shader for coatings before the tagged owner's configuration and flush");
                            string recoveryOrder = failure == "coating" ? "nativeA,nativeB"
                                : failure == "owner" ? "nativeA,nativeB,coatA,coatB"
                                    : "nativeA,nativeB,coatA,coatB,outlineA,outlineB,objectB,objectCoatB";
                            Assert(PendingCount() == 0 && State(batch) == (false, 0) && NativeQueueEmpty(tileBatch)
                                && Renderer.GetField("wallOwner", Hidden).GetValue(null) == null
                                && !(bool)Get(batch, "beginCalled") && !(bool)Get(ownedBatch, "beginCalled")
                                && Get(batch, "customEffect") == null && endEntries == 0
                                && submissions.Count == 6 && string.Join(",", renderedOrder) == recoveryOrder,
                                route + " clears pending state and restores owner effect on success or either flush exception");
                            int pushesAfterRecovery = submissions.Count;
                            EndNative();
                            TraceDrain("late-End-no-replay");
                            Assert(endEntries == 1 && pendingAtEndEntry == 0 && pendingAtEndExit == 0
                                && PendingCount() == 0 && submissions.Count == pushesAfterRecovery && ownedFlushes == 1
                                && string.Join(",", renderedOrder) == recoveryOrder,
                                route + " later WallEnd does not replay recovered or failed coating commands");
                        }

                        route = "early-owner-nonempty";
                        QueueRecoveryScene(taggedObject: false);
                        batch.End();
                        TraceDrain("owner-before-native");
                        Assert(!NativeQueueEmpty(tileBatch) && nativeFlushes == 0 && endEntries == 0
                            && PendingCount() == 0 && State(batch) == (false, 0) && ownedFlushes == 0 && WallCoats() == 0
                            && string.Join(",", renderedOrder) == "outlineA,outlineB",
                            "early owner flush drops pending coats without forcing queued native geometry to draw");
                        EndNative();
                        TraceDrain("native-after-early-owner");
                        Assert(NativeQueueEmpty(tileBatch) && nativeFlushes == 1 && endEntries == 1
                            && pendingAtEndEntry == 0 && PendingCount() == 0 && ownedFlushes == 0 && WallCoats() == 0
                            && string.Join(",", renderedOrder) == "outlineA,outlineB,nativeA,nativeB",
                            "normal later native End draws its pieces without replaying the dropped coatings");
                    }
                    if (focused)
                    {
                        UnloadRenderer(renderer);
                        Assert(hooks.Count == 0 && GettersCleared() && PendingCount() == 0
                            && Renderer.GetField("wallOwner", Hidden).GetValue(null) == null,
                            "drain baseline unload clears production hooks, pending commands and owner");
                        Console.WriteLine($"Diagnostic: wall drain stage=cleanup, endEntries={endEntries}, "
                            + $"pending={PendingCount()}, productionHooks={hooks.Count}, owner=null.");
                        Console.WriteLine($"Completed {passed} focused wall drain/setup checks "
                            + "(DrawBatch GPU recorder, intentional missed delivery, no live JIT or pixel proof).");
                    }
                }
                finally
                {
                    adjacent.HasTile = savedAdjacent.HasTile;
                    adjacent.TileType = savedAdjacent.Type;
                    adjacent.WallType = savedAdjacent.Wall;
                    adjacent.IsActuated = savedAdjacent.Actuated;
                    adjacent.LiquidAmount = savedAdjacent.Liquid;
                    callbackDraw = previousCallback;
                    throwOnFlush = false;
                    throwOnFlushBatch = null;
                    batchEvent = null;
                    captureOrder = false;
                    orderObjectTexture = null;
                    for (int i = installed.Count - 1; i >= installedBeforeDrain; i--)
                    {
                        HookEndpointManager.Remove(installed[i].Target, installed[i].Handler);
                        installed.RemoveAt(i);
                    }
                    if (!focused) BatchDefaults(batch, true);
                }
            }
            if (drainMode == "1" || drainMode == "fixed")
            {
                RunDrainCases(drainMode, focused: true);
                return;
            }

            // Focused attempt17 negative control. The native wall body calls
            // PreDraw before submitting its own geometry. A callback that
            // returns true without drawing must seed that outer scope even
            // when its subsequent lighting call does not reach our hook.
            // "1" captures attempt17; "fixed" runs only the corrected focused
            // cases. The same corrected cases also run in the normal suite.
            string nativeBoundary = Environment.GetEnvironmentVariable("SARIA_WALL_NATIVE_BASELINE");
            {
                bool expectGap = nativeBoundary == "1";
                object callbackPre = pre.GetValue(null);
                pre.SetValue(null, new Func<int, int, int, SpriteBatch, bool>[] {
                    (x, y, type, target) => { callbacks++; return true; }
                });
                try
                {
                    foreach (bool useTileBatch in new[] { true, false })
                    foreach (bool queryLighting in new[] { false, true })
                    {
                        Fresh(batch, flush);
                        int beforeCoated = (int)Renderer.GetField("wallSprites", Hidden).GetValue(null);
                        int beforeSkipped = (int)Renderer.GetField("unsupportedSprites", Hidden).GetValue(null);
                        bool drawAllowed = false;
                        float outerOpacity = -1f;
                        RunWalls(() => {
                            drawAllowed = WallLoader.PreDraw(100, 100, WallID.Stone, batch);
                            object outer = Renderer.GetField("context", Hidden).GetValue(null);
                            outerOpacity = (float)Get(outer, "Opacity");
                            if (queryLighting) Lighting.GetColor(100, 100);
                            if (drawAllowed)
                            {
                                if (useTileBatch) nativeCommand();
                                else spriteCommand(batch);
                            }
                        }, end: false);
                        int pendingBeforeEnd = PendingCount();
                        EndNative();
                        int coated = (int)Renderer.GetField("wallSprites", Hidden).GetValue(null) - beforeCoated;
                        int skipped = (int)Renderer.GetField("unsupportedSprites", Hidden).GetValue(null) - beforeSkipped;
                        int expectedCoats = expectGap && !queryLighting ? 0 : 1;
                        string route = useTileBatch ? "TileBatch" : "SpriteBatch";
                        Console.WriteLine($"Diagnostic: native wall boundary mode={nativeBoundary ?? "normal"}, route={route}, "
                            + $"cachedOpacity={opacity:R}, outerOpacityAfterPre={outerOpacity:R}, "
                            + $"preReturnsTrue={drawAllowed}, callbacks={callbacks}, lightQueries={lightQueries}, "
                            + $"nativeOriginals={originals.Count}, spritePushes={submissions.Count}, "
                            + $"pendingBeforeEnd={pendingBeforeEnd}, wallSprites={coated}, skipped={skipped}.");
                        Assert(drawAllowed && callbacks == 1 && nativeCalls == 1
                            && outerOpacity == (expectGap ? 0f : opacity)
                            && lightQueries == (queryLighting ? 1 : 0)
                            && originals.Count == (useTileBatch ? 1 : 0)
                            && submissions.Count == expectedCoats + (useTileBatch ? 0 : 1)
                            && pendingBeforeEnd == (useTileBatch ? expectedCoats : 0)
                            && PendingCount() == 0 && coated == expectedCoats && skipped == 0,
                            route + (queryLighting ? " explicit lighting hook positive control coats once"
                                : expectGap ? " attempt17 reproduces zero coatings after true PreDraw without lighting interception"
                                    : " true PreDraw seeds native geometry without lighting interception"));
                    }
                }
                finally { pre.SetValue(null, callbackPre); }
                if (nativeBoundary == "1" || nativeBoundary == "fixed")
                {
                    Console.WriteLine($"Completed {passed} focused wall boundary checks (substituted wall body, no GPU rendering).");
                    return;
                }
            }

            foreach (bool useTileBatch in new[] { true, false })
            {
                Fresh(batch, flush);
                Action geometry = useTileBatch ? nativeCommand : () => spriteCommand(batch);
                int beforeCoated = (int)Renderer.GetField("wallSprites", Hidden).GetValue(null);
                int beforeSkipped = (int)Renderer.GetField("unsupportedSprites", Hidden).GetValue(null);
                RunWalls(() => {
                    Lighting.GetColor(100, 100); geometry(); // No wall boundary yet.
                    SelectWall(100, 100);
                    Lighting.GetColor(104, 100); geometry(); // Incidental light cannot erase frost.
                    SelectWall(104, 100);
                    Lighting.GetColor(100, 100); geometry(); // Nor can it frost the next unaffected wall.
                    SelectWall(110, 100);
                    Lighting.GetColor(100, 100); geometry(); // A foreground object has no wall opacity.
                }, end: false);
                int pendingBeforeEnd = PendingCount();
                EndNative();
                int coated = (int)Renderer.GetField("wallSprites", Hidden).GetValue(null) - beforeCoated;
                int skipped = (int)Renderer.GetField("unsupportedSprites", Hidden).GetValue(null) - beforeSkipped;
                string route = useTileBatch ? "TileBatch" : "SpriteBatch";
                Console.WriteLine($"Diagnostic: native cell selection route={route}, callbacks={callbacks}, "
                    + $"lightQueries={lightQueries}, originals={originals.Count}, spritePushes={submissions.Count}, "
                    + $"pendingBeforeEnd={pendingBeforeEnd}, wallSprites={coated}, skipped={skipped}.");
                Assert(nativeCalls == 1 && callbacks == 0 && lightQueries == 4
                    && originals.Count == (useTileBatch ? 4 : 0) && submissions.Count == (useTileBatch ? 1 : 5)
                    && pendingBeforeEnd == (useTileBatch ? 1 : 0) && PendingCount() == 0
                    && coated == 1 && skipped == 0
                    && (useTileBatch ? NativeGeometryMatches(originals[1], submissions[0])
                        : SameSprite(submissions[1], submissions[2], true)),
                    route + " selects each wall at PreDraw and ignores incidental lighting before and after cell changes");
                CheckCoat(submissions[useTileBatch ? 0 : 2], lightColor, opacity, route + " selected wall");
            }

            foreach (int cancelledX in new[] { 100, 104 })
            {
                Fresh(batch, flush);
                int incidentalX = cancelledX == 100 ? 104 : 100;
                callbackDraw = target => { Lighting.GetColor(incidentalX, 100); spriteCommand(target); };
                bool allowed = true;
                RunWalls(() => {
                    SelectWall(incidentalX, 100);
                    allowed = WallLoader.PreDraw(cancelledX, 100, WallID.Stone, batch);
                    if (allowed) nativeCommand();
                    WallLoader.PostDraw(cancelledX, 100, WallID.Stone, batch);
                    Assert((float)Get(Renderer.GetField("context", Hidden).GetValue(null), "Opacity")
                        == (cancelledX == 100 ? opacity : 0f),
                        "cancelled PreDraw and its PostDraw retain the selected wall cell, x=" + cancelledX);
                    SelectWall(104, 100);
                    Lighting.GetColor(100, 100);
                    nativeCommand();
                });
                int expectedPushes = cancelledX == 100 ? 4 : 2;
                Console.WriteLine($"Diagnostic: cancelled wall x={cancelledX}, allowed={allowed}, "
                    + $"callbacks={callbacks}, lightQueries={lightQueries}, originals={originals.Count}, "
                    + $"spritePushes={submissions.Count}, pending={PendingCount()}.");
                Assert(!allowed && nativeCalls == 1 && callbacks == 2 && lightQueries == 3
                    && originals.Count == 1 && submissions.Count == expectedPushes && ownedFlushes == 0
                    && PendingCount() == 0,
                    "cancelled native geometry stays absent, callback art owns its cell and the next unaffected wall stays clear, x=" + cancelledX);
                if (cancelledX == 100)
                    Assert(SameSprite(submissions[0], submissions[1], true)
                        && SameSprite(submissions[2], submissions[3], true),
                        "cancelled chilled wall keeps exact PreDraw and PostDraw callback coatings");
                callbackDraw = spriteCommand;
            }

            foreach (int outerX in new[] { 100, 104 })
            {
                Fresh(batch, flush);
                int innerX = outerX == 100 ? 104 : 100;
                float restoredOpacity = -1f;
                RunWalls(() => {
                    SelectWall(outerX, 100);
                    nativeCommand();
                    RunWalls(() => {
                        SelectWall(innerX, 100);
                        Lighting.GetColor(outerX, 100);
                        nativeCommand();
                        spriteCommand(batch);
                    }, end: false);
                    restoredOpacity = (float)Get(Renderer.GetField("context", Hidden).GetValue(null), "Opacity");
                    Lighting.GetColor(innerX, 100);
                    nativeCommand();
                    spriteCommand(batch);
                });
                int expectedNativeCoats = outerX == 100 ? 2 : 1;
                Console.WriteLine($"Diagnostic: nested walls outerX={outerX}, innerX={innerX}, "
                    + $"restoredOpacity={restoredOpacity:R}, nativeCalls={nativeCalls}, callbacks={callbacks}, "
                    + $"lightQueries={lightQueries}, originals={originals.Count}, spritePushes={submissions.Count}.");
                Assert(restoredOpacity == (outerX == 100 ? opacity : 0f)
                    && nativeCalls == 2 && callbacks == 0 && lightQueries == 2 && originals.Count == 3
                    && submissions.Count == expectedNativeCoats + 3 && State(batch).Count == expectedNativeCoats + 1
                    && nativeFlushes == 1 && ownedFlushes == 1 && PendingCount() == 0,
                    "nested wall pass restores its parent's selected cell and both submission routes, outerX=" + outerX);
                Lighting.GetColor(100, 100);
                nativeCommand();
                spriteCommand(batch);
                Assert(originals.Count == 4 && submissions.Count == expectedNativeCoats + 4,
                    "leaving nested wall passes restores outside scope despite later lighting queries, outerX=" + outerX);
            }

            {
                Fresh(batch, flush);
                renderedOrder.Clear();
                orderWallTexture = paintedTexture;
                captureOrder = true;
                RunWalls(() => {
                    NativeLight(100, 100);
                    for (int piece = 0; piece < 2; piece++)
                    {
                        DrawNative(paintedTexture, new Vector4(piece * 16, 0, 32, 32),
                            new Rectangle(0, 0, 32, 32), Color.White, 0, Vector2.Zero, SpriteEffects.None, 0);
                        batch.Draw(texture, new Vector2(piece * 16, 0), new Rectangle(0, 0, 32, 32), Color.White);
                    }
                }, end: false);
                Assert(PendingCount() == 2 && originals.Count == 2 && submissions.Count == 4
                    && ownedFlushes == 0 && nativeFlushes == 0,
                    "overlapping native coatings remain pending while Main queues its original outlines");
                EndNative();
                Assert(nativeFlushes == 1 && ownedFlushes == 1 && ownedConfigurations == 1 && PendingCount() == 0
                    && ReferenceEquals(ownedFlushEffect, effect) && !(bool)Get(ownedBatch, "beginCalled")
                    && Get(ownedBatch, "customEffect") == null && (bool)Get(batch, "beginCalled")
                    && Get(batch, "customEffect") == null
                    && (SpriteSortMode)Get(ownedBatch, "sortMode") == SpriteSortMode.Deferred
                    && ReferenceEquals(Get(ownedBatch, "blendState"), BlendState.AlphaBlend)
                    && ReferenceEquals(Get(ownedBatch, "depthStencilState"), DepthStencilState.None)
                    && ReferenceEquals(Get(ownedBatch, "samplerState"), Get(backing, "samplerState"))
                    && ReferenceEquals(Get(ownedBatch, "rasterizerState"), Get(backing, "rasterizerState"))
                    && (Matrix)Get(ownedBatch, "transformMatrix") == (Matrix)Get(backing, "transformMatrix"),
                    "native End flushes pieces then one owned coating pass, leaving Main open for outlines");
                flush.Invoke(batch, null);
                Console.WriteLine("Diagnostic: wall overlap order=" + string.Join(",", renderedOrder));
                bool expectOldOrder = Environment.GetEnvironmentVariable("SARIA_WALL_ORDER_BASELINE") == "1";
                Assert(originals.Count == 2 && renderedOrder.Count == 8
                    && renderedOrder[0] == "nativeA" && renderedOrder[1] == "nativeB"
                    && (expectOldOrder ? renderedOrder.IndexOf("coatB") > renderedOrder.IndexOf("outlineA")
                        : string.Join(",", renderedOrder) == "nativeA,nativeB,coatA,coatB,outlineA,outlineCoatA,outlineB,outlineCoatB"),
                    expectOldOrder ? "negative control expects attempt15 overlap defect"
                        : "both overlapping 32px coatings flush before either Main outline");
                captureOrder = false;
                int coatsAfterEnd = submissions.Count;
                EndNative();
                Assert(PendingCount() == 0 && submissions.Count == coatsAfterEnd && ownedFlushes == 1,
                    "repeated native End cannot replay drained wall commands");
                if (expectOldOrder) return;
            }

            int geometryCases = 0;
            foreach (Texture2D image in new[] { texture, paintedTexture })
            foreach (Rectangle? source in new Rectangle?[] { null, frame })
            foreach (SpriteEffects effects in new[] { SpriteEffects.None, SpriteEffects.FlipHorizontally,
                SpriteEffects.FlipVertically, SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically })
            foreach (float depth in new[] { 0f, .4f, 1f })
            {
                Fresh(batch, flush);
                float rotation = geometryCases++ % 2 == 0 ? 0f : -.43f;
                DrawNative(image, destination, source, lightColor, rotation, origin, effects, depth);
                Assert(originals.Count == 1 && submissions.Count == 0, "out-of-wall native command passes through exactly once, case " + geometryCases);
                NativeSubmission baseline = originals[0];
                originals.Clear();
                RunWalls(() => {
                    Assert(NativeLight(100, 100) == lightColor, "native wall lighting result is preserved, case " + geometryCases);
                    DrawNative(image, destination, source, lightColor, rotation, origin, effects, depth);
                });
                Assert(nativeCalls == 1 && lightQueries == 1 && originals.Count == 1 && submissions.Count == 1
                    && SameNative(baseline, originals[0]) && ReferenceEquals(submissions[0].Batch, ownedBatch),
                    "native original is unchanged and proxy adds only one coating, case " + geometryCases);
                Assert(NativeGeometryMatches(originals[0], submissions[0]),
                    "native texture/frame, four positions/UVs, origin, rotation, flips and depth survive, case " + geometryCases);
                CheckCoat(submissions[0], lightColor, opacity, "native wall case " + geometryCases);
            }
            Console.WriteLine($"Diagnostic: compared {geometryCases} native wall geometry cases, including alternate painted texture and null source.");

            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); spriteCommand(batch); });
            Assert(nativeCalls == 1 && originals.Count == 0 && submissions.Count == 2
                && SameSprite(submissions[0], submissions[1], true) && submissions[0].Color == lightColor,
                "native SpriteBatch wall route retains its original and exact coating geometry");
            CheckCoat(submissions[1], lightColor, opacity, "SpriteBatch wall");
            submissions.Clear();
            spriteCommand(batch);
            Assert(submissions.Count == 1, "ending DrawWalls restores the outside SpriteBatch scope");

            foreach (bool usePost in new[] { false, true })
            {
                Fresh(batch, flush);
                bool result = true;
                RunWalls(() => {
                    NativeLight(100, 100);
                    if (usePost) WallLoader.PostDraw(104, 100, WallID.Stone, batch);
                    else result = WallLoader.PreDraw(104, 100, WallID.Stone, batch);
                    Assert(submissions.Count == 1, "unaffected wall callback cannot inherit prior wall opacity, post=" + usePost);
                    // Native PreDraw selects the next cell even when cancelled;
                    // PostDraw is only a callback and restores its parent cell.
                    if (!usePost)
                    {
                        Assert(!result && (float)Get(Renderer.GetField("context", Hidden).GetValue(null), "Opacity") == 0f,
                            "cancelled unaffected PreDraw replaces the prior native cell opacity");
                        SelectWall(100, 100);
                    }
                    nativeCommand();
                });
                Assert(callbacks == 1 && (usePost || !result) && originals.Count == 1 && submissions.Count == 2
                    && NativeGeometryMatches(originals[0], submissions[1]),
                    "wall callback executes once, preserves return and respects the selected native cell, post=" + usePost);

                Fresh(batch, flush);
                callbackDraw = target => { SelectWall(104, 100); Lighting.GetColor(104, 100); spriteCommand(target); };
                if (usePost) WallLoader.PostDraw(100, 100, WallID.Stone, batch);
                else result = WallLoader.PreDraw(100, 100, WallID.Stone, batch);
                Assert(callbacks == 1 && (usePost || !result) && submissions.Count == 2
                    && SameSprite(submissions[0], submissions[1], true),
                    "wall callback owns its coordinates independently of nested PreDraw and light queries, post=" + usePost);
                CheckCoat(submissions[1], lightColor, opacity, "scoped wall callback");
                submissions.Clear();
                spriteCommand(batch);
                Assert(submissions.Count == 1, "wall callback restores outside scope, post=" + usePost);
                callbackDraw = spriteCommand;
            }

            Fresh(batch, flush);
            RunWalls(() => {
                nativeCommand(); // No native wall coordinate boundary yet.
                NativeLight(100, 100); nativeCommand();
                NativeLight(104, 100); nativeCommand();
                NativeLight(110, 100); nativeCommand();
            });
            Assert(originals.Count == 4 && submissions.Count == 1 && NativeGeometryMatches(originals[1], submissions[0]),
                "only selected chilled wall draws coat; empty, unaffected and foreground-only coordinates clear opacity");
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); spriteCommand(otherBatch); });
            Assert(submissions.Count == 1 && ReferenceEquals(submissions[0].Batch, otherBatch) && State(otherBatch).Count == 0,
                "wall context does not coat an unrelated SpriteBatch");

            Fresh(batch, flush);
            callbackDraw = target => { throw new InvalidOperationException("fixture wall callback failure"); };
            bool callbackThrew = false;
            try { WallLoader.PreDraw(100, 100, WallID.Stone, batch); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture wall callback failure") { callbackThrew = true; }
            callbackDraw = spriteCommand;
            spriteCommand(batch);
            Assert(callbackThrew && callbacks == 1 && submissions.Count == 1, "throwing wall callback propagates once and restores scope");
            Fresh(batch, flush);
            throwOnQueue = true;
            bool queueThrew = false;
            try { RunWalls(() => { NativeLight(100, 100); nativeCommand(); }); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture wall queue failure") { queueThrew = true; }
            finally { throwOnQueue = false; }
            spriteCommand(batch);
            Assert(queueThrew && nativeCalls == 1 && originals.Count == 1 && submissions.Count == 1
                && State(batch).Count == 0, "throwing native queue propagates once without a proxy and restores wall scope");

            (string Field, object Value)[] unsupported = {
                ("blendState", BlendState.Additive), ("sortMode", SpriteSortMode.Texture),
                ("sortMode", SpriteSortMode.BackToFront), ("sortMode", SpriteSortMode.Immediate),
                ("depthStencilState", DepthStencilState.Default), ("customEffect", customEffect),
                ("transformMatrix", Matrix.CreateTranslation(0, 0, 1))
            };
            foreach (var item in unsupported)
            {
                Fresh(batch, flush);
                Set(batch, item.Field, item.Value);
                Set(backing, item.Field, item.Value);
                try
                {
                    RunWalls(() => { NativeLight(100, 100); nativeCommand(); });
                    Assert(originals.Count == 1 && submissions.Count == 0 && State(batch).Count == 0,
                        "unsupported matching batch " + item.Field + "=" + item.Value + " forwards original without proxy");
                    flush.Invoke(batch, null);
                    Assert(configurations == 0 && ReferenceEquals(flushEffect, item.Field == "customEffect" ? customEffect : null),
                        "unsupported batch preserves its own flush shader: " + item.Field);
                }
                finally { BatchDefaults(batch, true); BatchDefaults(backing, false); }
            }
            (string Field, object Value)[] mismatches = {
                ("transformMatrix", Matrix.CreateTranslation(5, 7, 0)), ("blendState", BlendState.Additive),
                ("depthStencilState", DepthStencilState.Default),
                ("customEffect", customEffect)
            };
            foreach (var item in mismatches)
            {
                Fresh(batch, flush);
                Set(backing, item.Field, item.Value);
                try
                {
                    RunWalls(() => { NativeLight(100, 100); nativeCommand(); });
                    Assert(originals.Count == 1 && submissions.Count == 0 && State(batch).Count == 0,
                        "mismatched backing SpriteBatch " + item.Field + " skips proxy and preserves original");
                }
                finally { BatchDefaults(backing, false); }
            }
            Matrix affine = Matrix.CreateScale(1.5f, .8f, 1f) * Matrix.CreateRotationZ(.3f)
                * Matrix.CreateTranslation(23.5f, -17.25f, 0);
            Fresh(batch, flush);
            Set(batch, "transformMatrix", affine);
            Set(backing, "transformMatrix", affine);
            try
            {
                RunWalls(() => { NativeLight(100, 100); nativeCommand(); });
                Assert(originals.Count == 1 && submissions.Count == 1 && NativeGeometryMatches(originals[0], submissions[0])
                    && (Matrix)Get(ownedBatch, "transformMatrix") == affine,
                    "matching supported affine transforms preserve native geometry");
            }
            finally { BatchDefaults(batch, true); BatchDefaults(backing, false); }
            foreach (float depth in new[] { -.4f, 1.1f, float.NaN })
            {
                Fresh(batch, flush);
                RunWalls(() => { NativeLight(100, 100);
                    DrawNative(texture, destination, frame, lightColor, .3f, origin, SpriteEffects.None, depth); });
                Assert(originals.Count == 1 && submissions.Count == 0 && State(batch).Count == 0,
                    "unsupported native depth is forwarded without a proxy: " + depth);
            }
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100);
                DrawNative(texture, destination, frame, Color.Transparent, 0, origin, SpriteEffects.None, 0);
                DrawNative(texture, destination, new Rectangle(0, 0, 0, 18), lightColor, 0, origin, SpriteEffects.None, 0); });
            Assert(originals.Count == 2 && submissions.Count == 0, "transparent and zero-width native frames preserve originals without coatings");
            Fresh(batch, flush);
            Renderer.GetField("shader", Hidden).SetValue(null, null);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); });
            Assert(originals.Count == 1 && submissions.Count == 0, "missing shader does not duplicate native wall artwork");
            Renderer.GetField("shader", Hidden).SetValue(null, effect);

            Fresh(batch, flush);
            batch.Draw(texture, Vector2.Zero, null, Color.White, 0, Vector2.Zero, 1f, SpriteEffects.None, -.4f);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); });
            Assert(originals.Count == 1 && submissions.Count == 1 && State(batch) == (true, 0),
                "negative original in shared SpriteBatch prevents wall proxy coatings");
            flush.Invoke(batch, null);
            Assert(configurations == 0 && flushEffect == null && State(batch) == (false, 0),
                "negative queue flush keeps its original shader and resets the guard");

            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); for (int i = 0; i < 1029; i++) nativeCommand(); });
            Assert(originals.Count == 1029 && submissions.Count == 1024 && State(batch).Count == 1024,
                "native wall cap admits 1024 coatings and forwards all 1029 originals");
            flush.Invoke(batch, null);
            Assert(flushes == 1 && configurations == 0 && flushEffect == null
                && ownedFlushes == 1 && ownedConfigurations == 1 && ReferenceEquals(ownedFlushEffect, effect)
                && Get(batch, "customEffect") == null && State(batch) == (false, 0) && PendingCount() == 0,
                "owned wall flush uses frost shader; Main flush resets the shared allowance without changing its shader");
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100);
                for (int i = 0; i < 512; i++) nativeCommand();
                for (int i = 0; i < 520; i++) spriteCommand(batch); });
            Assert(originals.Count == 512 && submissions.Count == 520 + 1024 && State(batch).Count == 1024,
                "native and SpriteBatch wall routes share the reset 1024 wall allowance");
            Fresh(batch, flush);
            callbackDraw = target => { for (int i = 0; i < 4090; i++) spriteCommand(target); };
            TileLoader.PreDraw(110, 100, TileID.Tables, batch);
            Assert(State(batch).Count == 4090, "foreground coatings fill their retained shared allowance");
            int beforeWalls = submissions.Count;
            RunWalls(() => { NativeLight(100, 100); for (int i = 0; i < 12; i++) nativeCommand(); });
            Assert(originals.Count == 12 && submissions.Count == beforeWalls + 6 && State(batch).Count == 4096,
                "wall allowance also respects the 4096 combined coating ceiling");
            callbackDraw = spriteCommand;
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); }, end: false);
            Assert(originals.Count == 1 && submissions.Count == 0 && PendingCount() == 1 && State(batch).Count == 1,
                "both wall and combined budgets admit pending coatings again after flush");
            throwOnFlush = true;
            bool flushThrew = false;
            try { EndNative(); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture wall flush failure") { flushThrew = true; }
            finally { throwOnFlush = false; }
            Assert(flushThrew && ownedConfigurations == 1 && ReferenceEquals(ownedFlushEffect, effect)
                && Get(batch, "customEffect") == null && (bool)Get(batch, "beginCalled")
                && !(bool)Get(ownedBatch, "beginCalled") && PendingCount() == 0,
                "throwing owned wall flush clears pending commands and closes its batch while Main remains open");
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); }, end: false);
            throwOnNativeEnd = true;
            bool nativeEndThrew = false;
            try { EndNative(); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture native wall End failure") { nativeEndThrew = true; }
            finally { throwOnNativeEnd = false; }
            Assert(nativeEndThrew && nativeFlushes == 1 && ownedFlushes == 0 && submissions.Count == 0
                && PendingCount() == 0 && (bool)Get(batch, "beginCalled"),
                "throwing original native End drops pending coatings before opening the owned pass");
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); }, end: false);
            Assert(!NativeQueueEmpty(tileBatch) && (int)Get(groups[0], "SpriteCount") == 1,
                "early owner flush starts with native geometry still queued");
            flush.Invoke(batch, null);
            int pendingAfterMainFlush = PendingCount();
            Assert(!NativeQueueEmpty(tileBatch), "early owner flush does not draw or reset the native queue");
            EndNative();
            Console.WriteLine($"Diagnostic: early Main flush leaves pending={pendingAfterMainFlush}, "
                + $"later End coating pushes={submissions.Count}, ownedFlushes={ownedFlushes}.");
            Assert(pendingAfterMainFlush == 0 && PendingCount() == 0 && submissions.Count == 0
                && ownedFlushes == 0 && State(batch) == (false, 0),
                "Main flush before native End discards pending commands instead of drawing them after outlines");

            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); }, end: false);
            // Give the unrelated batch its own tracked state so its flush also
            // exercises the cleanup finally, rather than only the early return.
            WallLoader.PreDraw(100, 100, WallID.Stone, otherBatch);
            flush.Invoke(otherBatch, null);
            bool unrelatedPreserved = PendingCount() == 1 && State(batch) == (false, 1)
                && ReferenceEquals(Renderer.GetField("wallOwner", Hidden).GetValue(null), batch);
            int beforeUnrelatedEnd = submissions.Count;
            EndNative();
            Assert(unrelatedPreserved && State(otherBatch) == (false, 0) && State(batch) == (false, 1)
                && PendingCount() == 0 && submissions.Count == beforeUnrelatedEnd + 1 && ownedFlushes == 1,
                "unrelated tracked batch flush preserves pending wall commands and the owner's reservation");

            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); }, end: false);
            throwOnFlush = true;
            bool ownerFlushThrew = false;
            try { flush.Invoke(batch, null); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture wall flush failure") { ownerFlushThrew = true; }
            finally { throwOnFlush = false; }
            int pendingAfterOwnerThrow = PendingCount();
            bool ownerStateCleared = State(batch) == (false, 0)
                && Renderer.GetField("wallOwner", Hidden).GetValue(null) == null;
            EndNative();
            Console.WriteLine($"Diagnostic: throwing owner flush leaves pending={pendingAfterOwnerThrow}, "
                + $"stateCleared={ownerStateCleared}, later End coating pushes={submissions.Count}, ownedFlushes={ownedFlushes}.");
            Assert(ownerFlushThrew && pendingAfterOwnerThrow == 0 && ownerStateCleared
                && PendingCount() == 0 && State(batch) == (false, 0) && submissions.Count == 0 && ownedFlushes == 0,
                "throwing owner Main flush clears pending commands and state so later End cannot replay coatings");

            RunDrainCases("fixed", focused: false);

            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); }, end: false);
            UnloadRenderer(renderer);
            Assert(hooks.Count == 0 && OwnedHooks() == baselineOwned && GettersCleared()
                && Renderer.GetField("shader", Hidden).GetValue(null) == null && PendingCount() == 0
                && Renderer.GetField("wallOwner", Hidden).GetValue(null) == null,
                "Unload removes all twenty-one endpoints, pending commands, shader and field getters");
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); spriteCommand(batch); });
            Assert(originals.Count == 1 && submissions.Count == 1 && submissions[0].Depth == .4f,
                "unloaded wall routes retain only their original commands");
            UnloadRenderer(renderer);
            renderer.Load();
            renderer.Load();
            Assert(hooks.Count == 21 && OwnedHooks() == baselineOwned + 21, "reload and repeated Load retain exactly twenty-one endpoints");
            Renderer.GetField("shader", Hidden).SetValue(null, effect);
            Renderer.GetField("wallBatch", Hidden).SetValue(null, ownedBatch);
            Fresh(batch, flush);
            RunWalls(() => { NativeLight(100, 100); nativeCommand(); });
            Assert(originals.Count == 1 && submissions.Count == 1 && NativeGeometryMatches(originals[0], submissions[0]),
                "reloaded wall renderer restores native coating path");
            UnloadRenderer(renderer);
            Main.dedServ = true;
            try { renderer.Load(); }
            finally { Main.dedServ = false; }
            Assert(hooks.Count == 0 && OwnedHooks() == baselineOwned, "dedicated server installs no wall or object hooks");
            Console.WriteLine($"Completed {passed} wall sprite geometry, scope, guard, cap and lifecycle checks (no GPU rendering).");
        }
        finally
        {
            UnloadRenderer(renderer);
            for (int i = installed.Count - 1; i >= 0; i--)
                HookEndpointManager.Remove(installed[i].Target, installed[i].Handler);
            pre.SetValue(null, oldPre);
            post.SetValue(null, oldPost);
            tilePre.SetValue(null, oldTilePre);
            Main.spriteBatch = oldBatch;
            Main.tileBatch = oldTileBatch;
            TileGlowManager.ClearAllGlows();
            foreach (var saved in savedTiles)
            {
                Tile tile = Main.tile[saved.X, 100];
                tile.HasTile = saved.HasTile;
                tile.TileType = saved.Type;
                tile.WallType = saved.Wall;
                tile.IsActuated = saved.Actuated;
                tile.LiquidAmount = saved.Liquid;
            }
            Main.tileSolid[TileID.Tables] = oldSolid;
            Main.tileSolidTop[TileID.Tables] = oldTop;
            Main.tileFrameImportant[TileID.Tables] = oldImportant;
            TileID.Sets.NotReallySolid[TileID.Tables] = oldNotSolid;
            Main.dedServ = oldServer;
            Main.gameMenu = oldMenu;
            Main.netMode = oldMode;
            Main.screenWidth = oldWidth;
            Main.screenHeight = oldHeight;
            Main.screenPosition = oldPosition;
            Main.GameViewMatrix = oldView;
            clock.SetValue(null, oldTick);
            diagnostics.SetValue(null, oldDiagnostics);
            originals.Clear();
            submissions.Clear();
            nativeDraw = null;
            callbackDraw = null;
            flushEffect = null;
            throwOnQueue = throwOnFlush = throwOnNativeEnd = false;
            throwOnFlushBatch = null;
            batchEvent = null;
            captureOrder = false;
            orderWallTexture = null;
            orderObjectTexture = null;
            renderedOrder.Clear();
            ownedBatch = null;
            ownedFlushEffect = null;
        }
    }
}
