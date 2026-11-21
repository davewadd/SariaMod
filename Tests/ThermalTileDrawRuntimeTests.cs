using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq.Expressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Performance;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private const int ThermalLeft = 100, ThermalTop = 100, ThermalColumns = 144, ThermalRows = 87;
    private static readonly List<float> thermalCapture = new();
    private static readonly List<uint> thermalLight = new();
    private static bool capturingThermal;
    private static Func<float> thermalOpacity, thermalHeatOpacity;
    private static readonly IceTileLighting thermalLighting = new();

    // Replays the thermal hooks native drawing runs for one foreground tile
    // rebuild of a 1920x1009 view: TileLoader.PreDraw, DrawSingleTile (with
    // GlobalTile.DrawEffects inside) and TileLoader.PostDraw for every tile.
    private static void ThermalTileDrawRules()
    {
        Type glow = typeof(TileGlowManager), heat = typeof(TileHeatManager), renderer = typeof(IceObjectSpriteRenderer);
        var visibleTiles = (IList)glow.GetField("visibleTiles", All).GetValue(null);
        var visibleIndices = (IDictionary)glow.GetField("visibleTileIndices", All).GetValue(null);
        var artwork = (IDictionary)heat.GetField("heatArtworkCurrent", All).GetValue(null);
        var artworkTicks = (IDictionary)heat.GetField("heatArtworkTicks", All).GetValue(null);
        var profilerReady = typeof(PerformanceProfiler).GetField("_initialized", All);
        var counters = (long[])typeof(PerformanceProfiler).GetField("CounterIntervalTotals", All).GetValue(null);
        var tilemap = GameMain.tile;
        int width = GameMain.maxTilesX, height = GameMain.maxTilesY;
        bool dedicated = GameMain.dedServ;
        object wasReady = profilerReady.GetValue(null);
        var contextField = renderer.GetField("context", All);
        thermalOpacity = Expression.Lambda<Func<float>>(Expression.Field(Expression.Field(null, contextField), "Opacity")).Compile();
        thermalHeatOpacity = Expression.Lambda<Func<float>>(Expression.Field(Expression.Field(null, contextField), "HeatOpacity")).Compile();

        var pre = (Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>)renderer.GetMethod("Pre", All)
            .CreateDelegate(typeof(Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>));
        var post = (Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>)renderer.GetMethod("Post", All)
            .CreateDelegate(typeof(Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>));
        var singleMethod = renderer.GetMethod("Single", All);
        Type singleType = singleMethod.GetParameters()[0].ParameterType;
        Delegate singleOrig = Delegate.CreateDelegate(singleType, typeof(PsychicFieldRuntimeTests).GetMethod(nameof(ThermalSingle), All));
        var tileX = Expression.Parameter(typeof(int)); var tileY = Expression.Parameter(typeof(int));
        var single = Expression.Lambda<Action<int, int>>(Expression.Call(singleMethod, Expression.Constant(singleOrig, singleType),
            Expression.Constant(null, typeof(TileDrawing)), Expression.Default(typeof(TileDrawInfo)), Expression.Constant(true),
            Expression.Constant(0), Expression.Constant(Vector2.Zero), Expression.Constant(Vector2.Zero), tileX, tileY), tileX, tileY).Compile();
        Func<int, int, int, SpriteBatch, bool> preOrig = (x, y, type, batch) => { ThermalRecord(); return true; };
        Action<int, int, int, SpriteBatch> postOrig = (x, y, type, batch) => ThermalRecord();

        void Rebuild()
        {
            for (int y = ThermalTop; y < ThermalTop + ThermalRows; y++)
            for (int x = ThermalLeft; x < ThermalLeft + ThermalColumns; x++)
            {
                int type = GameMain.tile[x, y].TileType;
                pre(preOrig, x, y, type, null);
                single(x, y);
                post(postOrig, x, y, type, null);
            }
        }
        double Time(int repeats)
        {
            for (int i = 0; i < 20; i++) Rebuild();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < repeats; i++) Rebuild();
            return (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency / repeats;
        }

        try
        {
            Reset(); GameMain.dedServ = GameMain.gameMenu = false;
            GameMain.maxTilesX = GameMain.maxTilesY = 512;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)512, (ushort)512 }, null);
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            // Solid stone with an object tile (torch) every seventh cell.
            for (int y = ThermalTop; y < ThermalTop + ThermalRows; y++)
            for (int x = ThermalLeft; x < ThermalLeft + ThermalColumns; x++)
            {
                Tile tile = GameMain.tile[x, y]; tile.HasTile = true;
                tile.TileType = (x * 3 + y) % 7 == 0 ? TileID.Torches : TileID.Stone;
            }
            for (int i = 0; i < 4; i++) Step();

            Type tileType = glow.GetNestedType("FrostDrawTile", All);
            void AddFrost(int x, int y, float strength)
            {
                object frost = Activator.CreateInstance(tileType);
                bool terrain = GameMain.tile[x, y].TileType == TileID.Stone;
                foreach (string name in new[] { "X", "Y" }) tileType.GetField(name, All).SetValue(frost, name == "X" ? x : y);
                tileType.GetField("Previous", All).SetValue(frost, new Vector4(.4f, .6f, 1f, strength));
                tileType.GetField("Current", All).SetValue(frost, new Vector4(.4f, .6f, 1f, strength));
                tileType.GetField("PreviousCrest", All).SetValue(frost, .5f);
                tileType.GetField("CurrentCrest", All).SetValue(frost, .5f);
                tileType.GetField("MaterialShape", All).SetValue(frost, terrain ? 0 : -1);
                visibleIndices.Add((x, y), visibleTiles.Count);
                visibleTiles.Add(frost);
            }
            Type exposureType = heat.GetNestedType("ArtworkExposure", All);
            void AddHeat(int x, int y, float strength)
            {
                object exposure = Activator.CreateInstance(exposureType);
                exposureType.GetField("Tick", All).SetValue(exposure, (int)GameMain.GameUpdateCount);
                exposureType.GetField("Strength", All).SetValue(exposure, strength);
                exposureType.GetField("NewestTick", All).SetValue(exposure, (int)GameMain.GameUpdateCount);
                exposureType.GetField("NewestStrength", All).SetValue(exposure, strength);
                artworkTicks[(x, y)] = exposure;
                artwork[(x, y)] = strength;
            }
            // About 450 frosted tiles and a heated patch of 2x2 tile nodes,
            // the counts seen in the 2026-11-02 Water recording.
            for (int y = 0; y < 15; y++)
            for (int x = 0; x < 30; x++)
                AddFrost(ThermalLeft + 20 + x, ThermalTop + 30 + y, .3f + (x + y) % 5 * .1f);
            for (int y = 0; y < 20; y++)
            for (int x = 0; x < 25; x++)
                AddHeat((ThermalLeft + 90) / 2 + x, (ThermalTop + 20) / 2 + y, .5f + x % 3 * .2f);
            heat.GetMethod("InvalidateHeatArtworkSamples", All).Invoke(null, null);
            glow.GetMethod("RebuildVisibleGrid", All).Invoke(null, null);
            Check((int)glow.GetField("visibleGridWidth", All).GetValue(null) == 30 && (int)glow.GetField("visibleGridHeight", All).GetValue(null) == 15,
                "the dense frost index spans the visible tiles' bounds");
            Check((bool)glow.GetProperty("HasRetainedTileVisuals", All).GetValue(null)
                && (bool)heat.GetProperty("HasRetainedArtwork", All).GetValue(null), "thermal draw fixture has frost and heat");

            thermalCapture.Clear(); thermalLight.Clear(); capturingThermal = true;
            try { Rebuild(); } finally { capturingThermal = false; }
            int coated = 0, tinted = 0;
            foreach (float value in thermalCapture) if (value > 1f / 255f) coated++;
            foreach (uint light in thermalLight) if (light != new Color(20, 30, 40, 255).PackedValue) tinted++;
            Check(coated > 100 && tinted > 300, $"thermal draw fixture coats and tints tiles (coats={coated}, tints={tinted})");

            int tiles = ThermalColumns * ThermalRows;
            long before = counters[(int)PerformanceCounter.ThermalTileLookups];
            Rebuild();
            Check(counters[(int)PerformanceCounter.ThermalTileLookups] - before == tiles,
                "the three native callbacks for a tile share one thermal lookup");

            var results = new List<string>();
            foreach (bool profiling in new[] { true, false })
            {
                profilerReady.SetValue(null, profiling);
                results.Add($"profiler {(profiling ? "on" : "off")}={Time(150):F3}ms");
            }
            visibleIndices.Clear(); visibleTiles.Clear(); artwork.Clear(); artworkTicks.Clear();
            heat.GetMethod("InvalidateHeatArtworkSamples", All).Invoke(null, null);
            glow.GetMethod("RebuildVisibleGrid", All).Invoke(null, null);
            profilerReady.SetValue(null, true);
            double idle = Time(150);
            Console.WriteLine($"Thermal tile hooks per {tiles}-tile rebuild: {string.Join("; ", results)}; no frost or heat={idle:F3}ms");
            PsychicCoatReplay(Time, idle);
        }
        finally
        {
            profilerReady.SetValue(null, wasReady);
            visibleIndices.Clear(); visibleTiles.Clear(); artwork.Clear(); artworkTicks.Clear();
            heat.GetMethod("InvalidateHeatArtworkSamples", All).Invoke(null, null);
            glow.GetMethod("RebuildVisibleGrid", All).Invoke(null, null);
            GameMain.tile = tilemap; GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.dedServ = dedicated;
        }
    }

    // What the psychic rules add when only psychic is on: the same tile hook
    // replay with a barrier over it, then a wall pass over 10,000 open wall cells.
    private static void PsychicCoatReplay(Func<int, double> time, double idle)
    {
        Type type = typeof(PsychicFieldTileVisuals), renderer = typeof(IceObjectSpriteRenderer);
        var update = (Action)type.GetMethod("UpdateSamples", All).CreateDelegate(typeof(Action));
        var clear = (Action)type.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        var view = GameMain.GameViewMatrix;
        SpriteBatch oldBatch = GameMain.spriteBatch; TileBatch oldTileBatch = GameMain.tileBatch;
        var instance = new IceObjectSpriteRenderer();
        var counters = (long[])typeof(PerformanceProfiler).GetField("CounterIntervalTotals", All).GetValue(null);
        var profilerReady = typeof(PerformanceProfiler).GetField("_initialized", All);
        const int WallLeft = 260, WallTop = 200, WallColumns = 125, WallRows = 80;
        try
        {
            GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1920, 1080));
            GameMain.screenWidth = 1920; GameMain.screenHeight = 1080;
            GameMain.screenPosition = new Vector2((ThermalLeft + 72) * 16 - 960, (ThermalTop + 43) * 16 - 540);
            NewField(0, new Vector2((ThermalLeft + 72) * 16, (ThermalTop + 43) * 16));
            for (int i = 0; i < 24; i++) { Step(); update(); }
            profilerReady.SetValue(null, true);
            double tiles = time(150);
            Console.WriteLine($"Psychic only tile hooks per {ThermalColumns * ThermalRows}-tile rebuild: {tiles:F3}ms with the tint and object coats, {idle:F3}ms with nothing on");
            Check(tiles < idle + 3.5f, $"the psychic tint and object lookups stay small in the tile hooks ({idle:F3} to {tiles:F3} ms)");

            // Open walls, in view, under one barrier.
            for (int y = WallTop; y < WallTop + WallRows; y++)
            for (int x = WallLeft; x < WallLeft + WallColumns; x++)
            { Tile tile = GameMain.tile[x, y]; tile.ClearEverything(); tile.WallType = WallID.Stone; }
            Reset();
            GameMain.screenPosition = new Vector2((WallLeft + WallColumns / 2) * 16 - 960, (WallTop + WallRows / 2) * 16 - 540);
            NewField(0, new Vector2((WallLeft + WallColumns / 2) * 16, (WallTop + WallRows / 2) * 16));
            for (int i = 0; i < 24; i++) { Step(); update(); }
            instance.Load();
            T Fake<T>() where T : class { var value = (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T)); GC.SuppressFinalize(value); return value; }
            void Defaults(SpriteBatch batch)
            {
                Set(batch, "sortMode", SpriteSortMode.Deferred); Set(batch, "blendState", BlendState.AlphaBlend);
                Set(batch, "depthStencilState", DepthStencilState.None); Set(batch, "customEffect", null);
                Set(batch, "transformMatrix", Matrix.Identity);
            }
            SpriteBatch owner = Fake<SpriteBatch>(), backing = Fake<SpriteBatch>(); TileBatch tileBatch = Fake<TileBatch>();
            Texture2D wallTexture = Fake<Texture2D>();
            Set(wallTexture, "<Width>k__BackingField", 468); Set(wallTexture, "<Height>k__BackingField", 180);
            Defaults(owner); Defaults(backing); Set(tileBatch, "_spriteBatch", backing);
            GameMain.spriteBatch = owner; GameMain.tileBatch = tileBatch;
            renderer.GetField("shader", All).SetValue(null, Fake<Effect>());
            var wallPre = (Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>)renderer.GetMethod("WallPre", All)
                .CreateDelegate(typeof(Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>));
            var wallPost = (Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>)renderer.GetMethod("WallPost", All)
                .CreateDelegate(typeof(Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>));
            var wallMethod = renderer.GetMethod("WallTile", All);
            Type wallDelegate = wallMethod.GetParameters()[0].ParameterType;
            Delegate wallOrig = Delegate.CreateDelegate(wallDelegate, typeof(PsychicFieldRuntimeTests).GetMethod(nameof(ThermalWallOrig), All));
            var batchParameter = Expression.Parameter(typeof(TileBatch)); var textureParameter = Expression.Parameter(typeof(Texture2D));
            var destinationParameter = Expression.Parameter(typeof(Vector4));
            var wallTile = Expression.Lambda<Action<TileBatch, Texture2D, Vector4>>(Expression.Call(wallMethod, Expression.Constant(wallOrig, wallDelegate),
                batchParameter, textureParameter, destinationParameter, Expression.Constant(new Rectangle(36, 36, 32, 32), typeof(Rectangle?)),
                Expression.Constant(new Terraria.Graphics.VertexColors(Color.White)), Expression.Constant(0f), Expression.Constant(Vector2.Zero),
                Expression.Constant(SpriteEffects.None), Expression.Constant(0f)), batchParameter, textureParameter, destinationParameter).Compile();
            Func<int, int, int, SpriteBatch, bool> preOrig = (x, y, wallType, batch) => true;
            Action<int, int, int, SpriteBatch> postOrig = (x, y, wallType, batch) => { };
            var contextField = renderer.GetField("context", All);
            object outer = Activator.CreateInstance(contextField.FieldType);
            contextField.FieldType.GetField("Batch", All).SetValue(outer, owner);
            contextField.FieldType.GetField("QueryCoordinates", All).SetValue(outer, true);
            contextField.FieldType.GetField("IsWall", All).SetValue(outer, true);
            var pending = (IList)renderer.GetField("pendingWalls", All).GetValue(null);
            var clearPending = (Action)renderer.GetMethod("ClearPendingWalls", All).CreateDelegate(typeof(Action));
            var prepare = (Action)type.GetMethod("PrepareWallCoverage", All).CreateDelegate(typeof(Action));
            void WallPass()
            {
                prepare();
                contextField.SetValue(null, outer);
                for (int y = WallTop; y < WallTop + WallRows; y++)
                for (int x = WallLeft; x < WallLeft + WallColumns; x++)
                {
                    wallPre(preOrig, x, y, WallID.Stone, owner);
                    wallTile(tileBatch, wallTexture, new Vector4(x * 16, y * 16, 32, 32));
                    wallPost(postOrig, x, y, WallID.Stone, owner);
                }
            }
            WallPass(); clearPending();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < 30; i++) { WallPass(); clearPending(); }
            double walls = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency / 30;
            WallPass();
            int coated = pending.Count;
            clearPending();
            // The barrier's circle is 40 tiles in radius: about 5,027 cells.
            Check(coated > 4900 && coated < 5150, $"a barrier coats the open walls under it ({coated} of {WallColumns * WallRows})");
            Console.WriteLine($"Psychic only wall pass, {WallColumns * WallRows} wall cells, {coated} coats queued: {walls:F3}ms per pass (the pass runs every 4th frame)");
            Check(walls < 3f, $"queueing a screen of psychic wall coats stays small ({walls:F3} ms per pass)");

            // Fire and ice on the same walls (the 2026-11-20 recording: 5.5 to 7.3 ms of
            // coats on each frame Terraria redrew its walls). With the DEBUG button
            // (2026-11-21) the lookup after Terraria draws a wall reuses the one before,
            // and the lookups are counted instead of timed.
            // Kept since the 2026-11-21 recordings (ThermalRework.Third); this turns it off to compare.
            Type fastType = renderer.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
            bool fastWas = (bool)fastType.GetProperty("ThirdEnabled", All).GetValue(null);
            void Fast(bool on) { if ((bool)fastType.GetProperty("ThirdEnabled", All).GetValue(null) != on) fastType.GetMethod("ToggleThird", All).Invoke(null, null); }
            try
            {
                var middle = new Vector2((WallLeft + WallColumns / 2) * 16, (WallTop + WallRows / 2) * 16);
                var rows = new Rectangle(WallLeft, WallTop, WallColumns, WallRows);
                typeof(TileHeatManager).GetMethod("ApplyHeatInBand", All).Invoke(null, new object[] { middle, 640f, rows, 100000, -1, 0 });
                typeof(TileGlowManager).GetMethod("ApplyGlowInBand", All).Invoke(null, new object[] { middle, 640f, rows, 100000 });
                var wallSamples = typeof(TileGlowManager).GetMethod("UpdateWallGlows", All);
                // Two frost wall pictures six ticks apart, then partway between them.
                for (int i = 0; i < 30; i++) { Step(); update(); }
                wallSamples.Invoke(null, null);
                for (int i = 0; i < 6; i++) { Step(); update(); }
                wallSamples.Invoke(null, null);
                for (int i = 0; i < 3; i++) { Step(); update(); }
                (double ms, List<uint> coats) ThermalPass(bool fast)
                {
                    Fast(fast);
                    WallPass(); clearPending();
                    long begun = Stopwatch.GetTimestamp();
                    for (int i = 0; i < 30; i++) { WallPass(); clearPending(); }
                    double ms = (Stopwatch.GetTimestamp() - begun) * 1000d / Stopwatch.Frequency / 30;
                    WallPass();
                    var coats = new List<uint>();
                    foreach (object command in pending) coats.Add(((Color)command.GetType().GetField("Color", All).GetValue(command)).PackedValue);
                    clearPending();
                    return (ms, coats);
                }
                var slow = ThermalPass(false); var quick = ThermalPass(true);
                bool same = System.Linq.Enumerable.SequenceEqual(slow.coats, quick.coats);
                Console.WriteLine($"Fire, ice and psychic wall pass, {WallColumns * WallRows} wall cells, {slow.coats.Count} coats queued: {slow.ms:F3}ms per pass, "
                    + $"DEBUG {quick.ms:F3}ms ({quick.coats.Count} coats, the same: {same})");
                Check(slow.coats.Count > 9000 && same, "DEBUG: every wall gets the same frost and heat coats");
                Check(quick.ms < slow.ms * 0.75, $"DEBUG: the fire and ice wall pass costs less ({slow.ms:F3} to {quick.ms:F3} ms)");
            }
            finally { Fast(fastWas); }
        }
        finally
        {
            instance.Unload();
            GameMain.spriteBatch = oldBatch; GameMain.tileBatch = oldTileBatch;
            clear(); Reset(); GameMain.GameViewMatrix = view;
            for (int y = WallTop; y < WallTop + WallRows; y++)
            for (int x = WallLeft; x < WallLeft + WallColumns; x++) GameMain.tile[x, y].ClearEverything();
        }
    }

    private static void ThermalWallOrig(TileBatch self, Texture2D texture, Vector4 destination, Rectangle? source,
        Terraria.Graphics.VertexColors colors, float rotation, Vector2 origin, SpriteEffects effects, float depth) { }

    // Runs the compiled coat shader on a real device: every tag restores its
    // depth and shows its own material, and the original sprite is untouched.
    private static void PsychicCoatGpuRules(GraphicsDevice device, RenderTarget2D target, Microsoft.Xna.Framework.Content.ContentManager content)
    {
        using var effect = new Effect(device, System.IO.File.ReadAllBytes("Effects/IceObjectFrost.fxb"));
        using var batch = new SpriteBatch(device);
        using var white = new Texture2D(device, 16, 16);
        var solid = new Color[16 * 16]; Array.Fill(solid, Color.White); white.SetData(solid);
        Type math = typeof(IceObjectSpriteRenderer).Assembly.GetType("SariaMod.TileGlow.IceObjectFrostMath", true);
        var projection = (Matrix)math.GetMethod("Projection", All).Invoke(null, new object[] { Matrix.Identity, target.Width, target.Height });
        effect.Parameters["MatrixTransform"].SetValue(projection);
        void Begin()
        {
            device.SetRenderTarget(target); device.Clear(new Color(14, 14, 26));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, effect, Matrix.Identity);
        }
        var pixels = new Color[target.Width * target.Height];
        Vector3 Block(int x, int y)
        {
            Vector3 sum = Vector3.Zero;
            for (int py = y; py < y + 64; py++)
            for (int px = x; px < x + 64; px++)
            { Color c = pixels[py * target.Width + px]; sum += new Vector3(c.R, c.G, c.B); }
            return sum / (64 * 64);
        }
        Begin();
        float[] tags = { .4f, -.4f, -3.4f, -5.4f };
        for (int i = 0; i < tags.Length; i++)
            batch.Draw(white, new Vector2(40 + i * 100, 40), null, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, tags[i]);
        batch.End();
        device.SetRenderTarget(null);
        target.GetData(pixels);
        Vector3 original = Block(40, 40), frost = Block(140, 40), heat = Block(240, 40), psychic = Block(340, 40);
        Console.WriteLine($"Coat shader on white: original={original}, frost={frost}, heat={heat}, psychic={psychic}");
        Check(original.X > 250 && original.Y > 250 && original.Z > 250, "an untagged sprite draws unchanged through the coat shader");
        Check(frost.Z > frost.X && frost.Z > 100, "the frost tag still shows blue");
        Check(heat.X > heat.Y * 2 && heat.X > heat.Z * 3, "the heat tag still shows crimson");
        Check(psychic.X > psychic.Z && psychic.Z > psychic.Y * 1.5f && psychic.X > 100,
            "the psychic tag restores its depth and shows pink, the molten material through the psychic color map");

        // A look at real sprites: original, then frost, heat and psychic coats.
        Texture2D[] art = { content.Load<Texture2D>("Images/Tiles_19"), content.Load<Texture2D>("Images/Tiles_4"), content.Load<Texture2D>("Images/Wall_1") };
        Rectangle[] frames = { new(0, 0, 54, 18), new(0, 0, 66, 22), new(36, 36, 108, 108) };
        Begin();
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 4; column++)
        {
            Vector2 at = new Vector2(40 + column * 460, 160 + row * 260);
            batch.Draw(art[row], at, frames[row], Color.White, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
            if (column > 0)
                batch.Draw(art[row], at, frames[row], Color.White * (row == 2 ? .58f : .76f), 0f, Vector2.Zero, 2f, SpriteEffects.None,
                    column == 1 ? -.001f : column == 2 ? -3f : -5f);
        }
        batch.End();
        device.SetRenderTarget(null);
        const string output = "Performance/Temporary/LiveCapture/PsychicCoat";
        System.IO.Directory.CreateDirectory(output);
        using (var file = System.IO.File.Create(output + "/CoatMaterials.png")) target.SaveAsPng(file, target.Width, target.Height);

        // The real wall coat path against the same coats through SpriteBatch:
        // the same picture, and what a screen of them costs to draw.
        Type renderer = typeof(IceObjectSpriteRenderer);
        var instance = new IceObjectSpriteRenderer();
        instance.Load();
        try
        {
            renderer.GetField("shader", All).SetValue(null, effect);
            var pending = (IList)renderer.GetField("pendingWalls", All).GetValue(null);
            var pendingCount = renderer.GetField("psychicPendingWalls", All);
            var draw = (Action)renderer.GetMethod("DrawPendingWalls", All).CreateDelegate(typeof(Action));
            Type commandType = renderer.GetNestedType("WallCommand", All);
            Rectangle wallFrame = new Rectangle(36, 36, 32, 32);
            object Command(Vector2 at, Color color, float rotation = 0f)
            {
                object command = Activator.CreateInstance(commandType);
                commandType.GetField("Texture", All).SetValue(command, art[2]);
                commandType.GetField("Destination", All).SetValue(command, new Vector4(at.X, at.Y, 32, 32));
                commandType.GetField("Source", All).SetValue(command, wallFrame);
                commandType.GetField("Color", All).SetValue(command, color);
                commandType.GetField("Rotation", All).SetValue(command, rotation);
                commandType.GetField("Psychic", All).SetValue(command, true);
                return command;
            }
            void Queue(object command)
            {
                if (pending.Count == 0)
                {
                    renderer.GetField("wallOwner", All).SetValue(null, batch);
                    renderer.GetField("wallTransform", All).SetValue(null, Matrix.Identity);
                    renderer.GetField("wallSampler", All).SetValue(null, SamplerState.PointClamp);
                    renderer.GetField("wallRasterizer", All).SetValue(null, RasterizerState.CullNone);
                }
                pending.Add(command);
                pendingCount.SetValue(null, pending.Count);
            }
            Color coat = Color.White * .58f;
            void Reference()
            {
                device.SetRenderTarget(target); device.Clear(new Color(14, 14, 26));
                effect.Parameters["MatrixTransform"].SetValue(projection);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, effect, Matrix.Identity);
                for (int i = 0; i < 40; i++)
                    batch.Draw(art[2], new Vector2(40 + i % 8 * 48, 40 + i / 8 * 48), wallFrame, coat, 0f, Vector2.Zero, 1f, SpriteEffects.None, -5f);
                batch.End();
            }
            Reference();
            device.SetRenderTarget(null);
            target.GetData(pixels);
            var reference = (Color[])pixels.Clone();
            device.SetRenderTarget(target); device.Clear(new Color(14, 14, 26));
            for (int i = 0; i < 40; i++) Queue(Command(new Vector2(40 + i % 8 * 48, 40 + i / 8 * 48), coat));
            draw();
            Check(pending.Count == 0 && (int)pendingCount.GetValue(null) == 0, "drawing the wall coats clears the queue");
            device.SetRenderTarget(null);
            target.GetData(pixels);
            int different = 0;
            for (int i = 0; i < pixels.Length; i++) if (pixels[i] != reference[i]) different++;
            Console.WriteLine($"Psychic wall quads against SpriteBatch: {different} of {pixels.Length} pixels differ");
            Check(different == 0, "psychic wall quads draw exactly what the SpriteBatch path draws");

            // A rotated wall takes the SpriteBatch path and still shows.
            device.SetRenderTarget(target); device.Clear(new Color(14, 14, 26));
            Queue(Command(new Vector2(40, 40), coat));
            Queue(Command(new Vector2(200, 200), coat, .5f));
            draw();
            device.SetRenderTarget(null);
            target.GetData(pixels);
            bool rotated = false;
            for (int y = 190; y < 240 && !rotated; y++)
            for (int x = 170; x < 240 && !rotated; x++) rotated = pixels[y * target.Width + x] != new Color(14, 14, 26);
            Check(rotated, "a rotated psychic wall still draws through the SpriteBatch path");

            // Cost: a screen of walls through each path.
            const int Walls = 8000, Rounds = 30;
            device.SetRenderTarget(target); device.Clear(new Color(14, 14, 26));
            effect.Parameters["MatrixTransform"].SetValue(projection);
            Stopwatch watch = Stopwatch.StartNew();
            for (int round = 0; round < Rounds; round++)
            {
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, effect, Matrix.Identity);
                for (int i = 0; i < Walls; i++)
                    batch.Draw(art[2], new Vector2(i % 120 * 16, i / 120 % 68 * 16), wallFrame, coat, 0f, Vector2.Zero, 1f, SpriteEffects.None, -5f);
                batch.End();
            }
            double spriteMs = watch.Elapsed.TotalMilliseconds / Rounds;
            var commands = new object[Walls];
            for (int i = 0; i < Walls; i++) commands[i] = Command(new Vector2(i % 120 * 16, i / 120 % 68 * 16), coat);
            double drawTicks = 0;
            for (int round = 0; round < Rounds; round++)
            {
                foreach (object command in commands) Queue(command);
                long started = Stopwatch.GetTimestamp();
                draw();
                drawTicks += Stopwatch.GetTimestamp() - started;
            }
            double quadMs = drawTicks * 1000d / Stopwatch.Frequency / Rounds;
            Console.WriteLine($"Drawing {Walls} psychic wall coats, CPU side per pass: SpriteBatch={spriteMs:F3}ms, wall quads={quadMs:F3}ms (the pass runs every 4th frame)");
            Check(quadMs < spriteMs, "the wall quad path costs less than SpriteBatch");
        }
        finally
        {
            renderer.GetField("shader", All).SetValue(null, null);
            instance.Unload();
            device.SetRenderTarget(null);
        }
    }

    private static void ThermalRecord()
    {
        if (!capturingThermal) return;
        thermalCapture.Add(thermalOpacity());
        thermalCapture.Add(thermalHeatOpacity());
    }

    private static void ThermalSingle(TileDrawing self, TileDrawInfo data, bool solid, int waterStyle,
        Vector2 screenPosition, Vector2 screenOffset, int x, int y)
    {
        ThermalRecord();
        var info = new TileDrawInfo { tileLight = new Color(20, 30, 40, 255) };
        thermalLighting.DrawEffects(x, y, GameMain.tile[x, y].TileType, null, ref info);
        if (capturingThermal) thermalLight.Add(info.tileLight.PackedValue);
    }
}
