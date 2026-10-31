using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using SariaMod.TileGlow;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ID;
using GameMain = Terraria.Main;
using MonoMod.RuntimeDetour.HookGen;

internal static partial class PsychicFieldRuntimeTests
{
    private static void TileUndergroundVisualRules(GraphicsDevice device, RenderTarget2D target, ContentManager content)
    {
        const string output = "Performance/Temporary/Reports/PsychicUnderground20261029";
        Directory.CreateDirectory(output);
        var renderer = new PsychicFieldTileVisuals();
        var update = (Action)typeof(PsychicFieldTileVisuals).GetMethod("UpdateSamples", All).CreateDelegate(typeof(Action));
        var clear = (Action)typeof(PsychicFieldTileVisuals).GetMethod("Clear", All).CreateDelegate(typeof(Action));
        var oldTiles = GameMain.tile; var oldBatch = GameMain.tileBatch;
        int oldWidth = GameMain.maxTilesX, oldHeight = GameMain.maxTilesY;
        var oldStone = TextureAssets.Tile[TileID.Stone];
        using var tiles = new TileBatch(device); GameMain.tileBatch = tiles;
        TextureAssets.Tile[TileID.Stone] = ReserveAsset(content.Load<Texture2D>("Images/Tiles_1"));
        var pixels = new Color[target.Width * target.Height]; var fence = new Color[1];
        var hashes = new System.Collections.Generic.List<string>();
        bool probe = Environment.GetEnvironmentVariable("SARIA_TILE_PHASE_PROBE") == "1", measuring = false;
        bool compareQueue = Environment.GetEnvironmentVariable("SARIA_TILE_QUEUE_COMPARE") == "1";
        long prepTicks = 0, foundationTicks = 0, reliefTicks = 0, flushTicks = 0, flushBytes = 0;
        var prepMethod = typeof(PsychicFieldTileVisuals).GetMethod("PrepareMaterial", All);
        var drawMethod = typeof(PsychicFieldTileVisuals).GetMethod("DrawMaterial", All);
        var endMethod = typeof(TileBatch).GetMethod("End", All);
        Action<Action> prepProbe = orig => { long started = Stopwatch.GetTimestamp(); orig(); if (measuring) prepTicks += Stopwatch.GetTimestamp() - started; };
        Action<Action<TileBatch, bool>, TileBatch, bool> drawProbe = (orig, batch, relief) =>
        {
            long started = Stopwatch.GetTimestamp(); orig(batch, relief);
            if (measuring) { if (relief) reliefTicks += Stopwatch.GetTimestamp() - started; else foundationTicks += Stopwatch.GetTimestamp() - started; }
        };
        Action<Action<TileBatch>, TileBatch> endProbe = (orig, batch) =>
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), started = Stopwatch.GetTimestamp(); orig(batch);
            if (measuring && ReferenceEquals(batch, tiles)) { flushTicks += Stopwatch.GetTimestamp() - started; flushBytes += GC.GetAllocatedBytesForCurrentThread() - allocated; }
        };
        if (probe) { HookEndpointManager.Add(prepMethod, prepProbe); HookEndpointManager.Add(drawMethod, drawProbe); HookEndpointManager.Add(endMethod, endProbe); }
        try
        {
            Reset(); clear(); GameMain.gameMenu = GameMain.dedServ = false;
            GameMain.maxTilesX = GameMain.maxTilesY = 512;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)512, (ushort)512 }, null);
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            for (int x = 40; x < 470; x++)
            for (int y = 40; y < 470; y++)
            {
                Tile tile = GameMain.tile[x, y]; tile.HasTile = x % 13 >= 2 && y % 11 >= 2;
                tile.TileType = TileID.Stone; tile.TileFrameX = (short)(18 * (x % 10)); tile.TileFrameY = (short)(18 * (y % 10));
                int shape = (x * 13 + y * 17) % 31;
                tile.IsHalfBlock = shape == 5;
                tile.Slope = shape >= 1 && shape <= 4 ? (SlopeType)shape : SlopeType.Solid;
            }
            for (int i = 0; i < 12; i++) NewField(i / 3 % 3, new Vector2(2500 + i % 3 * 900, 2500 + i / 3 * 900));
            GameMain.screenPosition = new Vector2(3200.25f, 3400.75f);
            foreach (float zoom in probe ? new[] { 1f } : new[] { 1f, .65f, .3f })
            {
                GameMain.GameViewMatrix.Zoom = new Vector2(zoom);
                for (int i = 0; i < 60; i++) { Step(); update(); }
                void Render(Color background)
                {
                    device.SetRenderTarget(target); device.Clear(background);
                    renderer.PostDrawTiles(); device.SetRenderTarget(null);
                }
                foreach (Color background in new[] { new Color(20, 25, 38), new Color(95, 150, 238) })
                {
                    Render(background); target.GetData(pixels);
                    Check(pixels.Any(pixel => pixel != background), "underground tile material really renders at zoom " + zoom);
                    hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()))));
                    if (zoom == 1f && background.B == 38)
                    {
                        using var image = File.Create(output + "/Tiles" + (Environment.GetEnvironmentVariable("SARIA_TILE_BASELINE") == "1" ? "Before" : "After") + ".png");
                        target.SaveAsPng(image, target.Width, target.Height);
                    }
                }
                for (int i = 0; i < 30; i++) Render(new Color(20, 25, 38));
                var timings = new double[compareQueue ? 180 : 90]; var completed = new double[timings.Length]; long allocated = 0;
                var nativeQueue = typeof(TileMaterialBatch).GetField("queue", All);
                object fastQueue = nativeQueue.GetValue(null);
                if (compareQueue)
                    for (int i = 0; i < 30; i++) { nativeQueue.SetValue(null, i % 2 == 0 ? fastQueue : null); Render(new Color(20, 25, 38)); }
                measuring = true;
                for (int i = 0; i < timings.Length; i++)
                {
                    if (compareQueue) nativeQueue.SetValue(null, i % 2 == 0 ? fastQueue : null);
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    Render(new Color(20, 25, 38)); long submitted = Stopwatch.GetTimestamp();
                    allocated += GC.GetAllocatedBytesForCurrentThread() - before;
                    target.GetData(0, new Rectangle(0, 0, 1, 1), fence, 0, 1);
                    timings[i] = (submitted - start) * 1000d / Stopwatch.Frequency;
                    completed[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                }
                nativeQueue.SetValue(null, fastQueue);
                if (compareQueue)
                {
                    var fast = timings.Where((_, i) => i % 2 == 0).OrderBy(v => v).ToArray();
                    var slow = timings.Where((_, i) => i % 2 != 0).OrderBy(v => v).ToArray();
                    Console.WriteLine($"Alternating same-scene queue: fast={fast[45]:F3}ms, native={slow[45]:F3}ms, delegatePresent={fastQueue != null}");
                }
                Array.Sort(timings); Array.Sort(completed);
                measuring = false;
                Console.WriteLine($"Underground pink tiles zoom={zoom}: CPU {timings[timings.Length / 2]:F3}/{timings[(int)(timings.Length * .95)]:F3}ms, completed {completed[completed.Length / 2]:F3}/{completed[(int)(completed.Length * .95)]:F3}ms median/p95, bytes/frame={allocated / timings.Length}, quads={typeof(PsychicFieldTileVisuals).GetField("quads", All).GetValue(null)}");
                Check(allocated <= timings.Length * 40L, "underground draw adds no allocation beyond native TileBatch's measured 40-byte frame cost");
                if (probe) Console.WriteLine($"Pink phases ms/frame: prepare={prepTicks * 1000d / Stopwatch.Frequency / timings.Length:F3}, foundation={foundationTicks * 1000d / Stopwatch.Frequency / timings.Length:F3}, relief={reliefTicks * 1000d / Stopwatch.Frequency / timings.Length:F3}, flush={flushTicks * 1000d / Stopwatch.Frequency / timings.Length:F3}; flush bytes/frame={flushBytes / timings.Length}");
            }
            string path = output + "/TileHashes.csv";
            if (Environment.GetEnvironmentVariable("SARIA_TILE_BASELINE") == "1") File.WriteAllLines(path, hashes);
            else Check(File.ReadAllLines(path).Take(hashes.Count).SequenceEqual(hashes), "underground images exactly match before optimization");
            if (!probe)
            {
                Color background = new(20, 25, 38);
                void DrawMutation()
                {
                    device.SetRenderTarget(target); device.Clear(background);
                    renderer.PostDrawTiles(); device.SetRenderTarget(null); target.GetData(pixels);
                    Check(((System.Collections.IList)typeof(PsychicFieldTileVisuals).GetField("materialCells", All).GetValue(null)).Count == 0,
                        "prepared tile references are released after every invocation");
                }
                for (int x = 40; x < 470; x++) for (int y = 40; y < 470; y++) { Tile tile = GameMain.tile[x, y]; tile.IsActuated = true; }
                DrawMutation();
                Check(pixels.All(p => p == background), "same-tick tile actuation removes every stale prepared tile");
                for (int x = 40; x < 470; x++) for (int y = 40; y < 470; y++) { Tile tile = GameMain.tile[x, y]; tile.IsActuated = false; }
                DrawMutation(); Check(pixels.Any(p => p != background), "same-tick restored terrain renders again");
                foreach (Projectile field in GameMain.projectile.Where(p => p.active && p.ModProjectile is PsychicFieldProjectile).ToArray())
                    AuthorityCall("MoveField", field, field.Center + new Vector2(20000, 20000));
                DrawMutation();
                Check(pixels.All(p => p == background), "same-tick field movement removes old tile coverage without waiting for sampling");
            }
        }
        finally
        {
            if (probe) { HookEndpointManager.Remove(prepMethod, prepProbe); HookEndpointManager.Remove(drawMethod, drawProbe); HookEndpointManager.Remove(endMethod, endProbe); }
            clear(); Reset(); GameMain.tile = oldTiles; GameMain.tileBatch = oldBatch;
            GameMain.maxTilesX = oldWidth; GameMain.maxTilesY = oldHeight; TextureAssets.Tile[TileID.Stone] = oldStone;
            device.SetRenderTarget(null);
        }
    }
}
