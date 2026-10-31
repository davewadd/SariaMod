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
using Terraria.Graphics;

// Executes production drawing and native TileBatch Begin/Draw/QueueSprite on the
// CPU. Only SpriteBatch.End and TileBatch.DrawBatch GPU endpoints are replaced.
// Queued vertices are evidence of CPU submission, not GPU or in-game rendering.
internal static class IceFrostDrawRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<VertexPositionColorTexture> vertices = new();
    private static readonly List<int> groupSizes = new();
    private static int begins, flushes, passed;
    private static bool batchCorrect, texturesCorrect;
    private static Texture2D atlas;
    private static MethodInfo sourceMethod;
    private static SpriteBatch spriteBatch;
    private static TileBatch tileBatch;

    private static object Get(object instance, string name) => instance.GetType().GetField(name, Hidden).GetValue(instance);
    private static void Set(object instance, string name, object value) => instance.GetType().GetField(name, Hidden).SetValue(instance, value);

    // Native TileBatch.Begin calls the real SpriteBatch.Begin followed by End.
    private static void End(SpriteBatch self)
    {
        begins++;
        batchCorrect &= ReferenceEquals(self, spriteBatch) && (bool)Get(self, "beginCalled")
            && ReferenceEquals(Get(self, "blendState"), BlendState.AlphaBlend)
            && ReferenceEquals(Get(self, "samplerState"), SamplerState.PointClamp)
            && (SpriteSortMode)Get(self, "sortMode") == SpriteSortMode.Deferred
            && (SpriteSortMode)Get(tileBatch, "_sortMode") == SpriteSortMode.Deferred;
        Set(self, "beginCalled", false);
    }

    private static void Record(TileBatch self)
    {
        flushes++;
        batchCorrect &= ReferenceEquals(self, tileBatch);
        IList groups = (IList)Get(self, "_batchDrawGroups");
        int last = (int)Get(self, "_lastBatchDrawGroupIndex");
        if (last == 0 && (int)Get(groups[0], "SpriteCount") == 0) return;

        // This native helper only completes the CPU batch metadata. Capture the
        // real queue before replacing DrawBatch's GPU upload and reset tail.
        typeof(TileBatch).GetMethod("FlushRemainingBatch", Hidden).Invoke(self, null);
        for (int i = 0; i <= last; i++)
        {
            object group = groups[i];
            int sprites = (int)Get(group, "SpriteCount");
            groupSizes.Add(sprites);
            var queued = (VertexPositionColorTexture[])Get(group, "VertexArray");
            for (int v = 0; v < sprites * 4; v++) vertices.Add(queued[v]);
            Array batches = (Array)Get(group, "BatchDraws");
            int count = (int)Get(group, "BatchDrawCount");
            texturesCorrect &= count == 1;
            if (count == 1)
            {
                object info = batches.GetValue(0);
                texturesCorrect &= ReferenceEquals(Get(info, "Texture"), atlas)
                    && (int)Get(info, "Index") == 0 && (int)Get(info, "Count") == sprites;
            }
            group.GetType().GetMethod("Reset", Hidden).Invoke(group, null);
        }
        Type infoType = typeof(TileBatch).GetNestedType("BatchDrawInfo", Hidden);
        Set(self, "_currentBatchDrawInfo", infoType.GetField("Empty", Hidden).GetValue(null));
        Set(self, "_lastBatchDrawGroupIndex", 0);
    }

    private static void Assert(bool value, string message)
    {
        if (!value) throw new InvalidOperationException($"FAIL: {message}; begins={begins}, flushes={flushes}, "
            + $"quads={vertices.Count / 4}, groups=[{string.Join(",", groupSizes)}], "
            + $"batchCorrect={batchCorrect}, texturesCorrect={texturesCorrect}");
        passed++; Console.WriteLine("PASS: " + message);
    }

    private static void ResetRecording()
    {
        vertices.Clear(); groupSizes.Clear(); begins = flushes = 0;
        batchCorrect = texturesCorrect = true;
    }

    private static Rectangle Source(int x, int y, int shape = 1) =>
        (Rectangle)sourceMethod.Invoke(null, new object[] { x, y, Math.Max(0, shape) });

    private static object Grid(Type gridType, float[] samples)
    {
        object grid = Activator.CreateInstance(gridType);
        Set(grid, "Center", samples[4]);
        Set(grid, "Edges", new Vector4(samples[3], samples[5], samples[1], samples[7]));
        Set(grid, "Corners", new Vector4(samples[0], samples[2], samples[6], samples[8]));
        return grid;
    }

    private static void Populate(IList visible, Type entryType, object previous, object current, int count, int shape = 1)
    {
        visible.Clear();
        for (int i = 0; i < count; i++)
        {
            int x = 100 + i % 64, y = 100 + i / 64;
            object tile = Activator.CreateInstance(entryType);
            Set(tile, "X", x); Set(tile, "Y", y); Set(tile, "MaterialShape", shape);
            Set(tile, "MaterialSource", Source(x, y, shape));
            Set(tile, "PreviousMaterial", previous); Set(tile, "CurrentMaterial", current);
            // Material samples already contain opacity. Independent legacy visual
            // values catch accidental second multiplication by strength or crest.
            Set(tile, "Previous", new Vector4(0.2f)); Set(tile, "Current", new Vector4(0.4f));
            Set(tile, "PreviousCrest", 0.1f); Set(tile, "CurrentCrest", 0.3f);
            visible.Add(tile);
        }
    }

    private static void CheckVertices(int cells, float[] samples, int shape = 1)
    {
        int mask = new[] { 15, 13, 14, 7, 11, 12 }[shape];
        int quads = System.Numerics.BitOperations.PopCount((uint)mask);
        Assert(vertices.Count == cells * quads * 4, "native queue omits only entirely empty shape quadrants");
        for (int cell = 0; cell < cells; cell++)
        {
            int x = 100 + cell % 64, y = 100 + cell / 64;
            Vector2 position = new Vector2(x * 16f, y * 16f) - Main.screenPosition;
            Rectangle source = Source(x, y, shape);
            int seen = 0;
            for (int quad = 0; quad < quads; quad++)
            {
                int start = (cell * quads + quad) * 4;
                Vector3 first = vertices[start].Position;
                int qx = (int)Math.Round((first.X - position.X) / 8f);
                int qy = (int)Math.Round((first.Y - position.Y) / 8f);
                if (qx < 0 || qx > 1 || qy < 0 || qy > 1 || (seen & (1 << (qy * 2 + qx))) != 0)
                    throw new InvalidOperationException($"FAIL: cell {cell}, quad {quad}, duplicate/outside quarter at {first}");
                seen |= 1 << (qy * 2 + qx);
                if ((mask & (1 << (qy * 2 + qx))) == 0) throw new InvalidOperationException("empty quadrant submitted");
                // Installed QueueSprite stores TL, TR, BL, BR in that order.
                for (int corner = 0; corner < 4; corner++)
                {
                    int gx = qx + (corner & 1), gy = qy + (corner >> 1);
                    VertexPositionColorTexture actual = vertices[start + corner];
                    Vector3 expectedPosition = new Vector3(position.X + gx * 8, position.Y + gy * 8, 0f);
                    Vector2 expectedUv = new Vector2((source.X + gx * 8) / 288f, (source.Y + gy * 8) / 108f);
                    Color expectedColor = Color.White * samples[gy * 3 + gx];
                    if (Vector3.DistanceSquared(actual.Position, expectedPosition) > 0.000001f
                        || Vector2.DistanceSquared(actual.TextureCoordinate, expectedUv) > 0.0000000001f
                        || actual.Color != expectedColor)
                        throw new InvalidOperationException($"FAIL: cell {cell}, quad {quad}, corner {corner}: "
                            + $"position {actual.Position} expected {expectedPosition}; UV {actual.TextureCoordinate} expected {expectedUv}; "
                            + $"color {actual.Color} expected {expectedColor}");
                }
            }
        }
        Assert(true, "actual queued positions, UVs and all nine gradient opacity samples match, including shared quarter vertices");
    }

    public static void Run()
    {
        passed = 0;
        Type manager = typeof(TileGlowManager);
        IList visible = (IList)manager.GetProperty("VisibleTiles", Hidden).GetValue(null);
        Type entryType = manager.GetNestedType("FrostDrawTile", Hidden);
        Type material = manager.Assembly.GetType("SariaMod.TileGlow.IceFrostMaterial");
        Type gridType = material.GetNestedType("Grid", Hidden);
        sourceMethod = material.GetMethod("Source", Hidden, null, new[] { typeof(int), typeof(int), typeof(int) }, null);
        spriteBatch = (SpriteBatch)FormatterServices.GetUninitializedObject(typeof(SpriteBatch));
        tileBatch = (TileBatch)FormatterServices.GetUninitializedObject(typeof(TileBatch));
        atlas = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
        GC.SuppressFinalize(spriteBatch); GC.SuppressFinalize(tileBatch); GC.SuppressFinalize(atlas);
        Set(atlas, "<Width>k__BackingField", 288); Set(atlas, "<Height>k__BackingField", 108);
        Set(tileBatch, "_spriteBatch", spriteBatch);
        FieldInfo groupsField = typeof(TileBatch).GetField("_batchDrawGroups", Hidden);
        IList groups = (IList)Activator.CreateInstance(groupsField.FieldType);
        Type groupType = typeof(TileBatch).GetNestedType("BatchDrawGroup", Hidden);
        groups.Add(Activator.CreateInstance(groupType, true)); // Native CPU-only array allocation.
        groupsField.SetValue(tileBatch, groups);
        var renderer = new IceTileSpriteRenderer(); Set(renderer, "frostTexture", atlas);
        SpriteBatch oldBatch = Main.spriteBatch;
        TileBatch oldTileBatch = Main.tileBatch;
        Vector2 oldPosition = Main.screenPosition;
        var oldView = Main.GameViewMatrix;
        MethodInfo flush = typeof(TileBatch).GetMethod("DrawBatch", Hidden);
        MethodInfo end = typeof(SpriteBatch).GetMethod("End", Hidden);
        Action<TileBatch> record = Record;
        Action<SpriteBatch> finish = End;
        HookEndpointManager.Add(flush, record);
        try
        {
            HookEndpointManager.Add(end, finish);
            try
            {
                TileGlowManager.ClearAllGlows();
                Main.spriteBatch = spriteBatch; Main.tileBatch = tileBatch;
                Main.screenPosition = new Vector2(1200.25f, 1200.5f);
                Main.GameViewMatrix = new SpriteViewMatrix(null);
                Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 1280, 720));
                MethodInfo draw = typeof(IceTileSpriteRenderer).GetMethod("DrawFrostMaterial", Hidden);
                float[] before = { 0.05f, 0.50f, 0.10f, 0.30f, 0.80f, 0.40f, 0.15f, 0.60f, 0.20f };
                float[] after = { 0.20f, 0.55f, 0.15f, 0.35f, 0.60f, 0.45f, 0.10f, 0.25f, 0.05f };
                object previous = Grid(gridType, before), current = Grid(gridType, after);
                ResetRecording();
                Assert((int)material.GetField("AtlasWidth", Hidden).GetValue(null) == 288
                    && (int)material.GetField("AtlasHeight", Hidden).GetValue(null) == 108
                    && (int)material.GetField("FrameSize", Hidden).GetValue(null) == 18
                    && (int)material.GetField("ShapeCount", Hidden).GetValue(null)
                        * (int)material.GetField("PhaseCount", Hidden).GetValue(null) == 96,
                    "material atlas is 288 by 108 with 96 guttered frames");

                Populate(visible, entryType, previous, current, 1);
                for (int elapsed = 0; elapsed <= 6; elapsed += 3)
                {
                    manager.GetField("lastVisualTick", Hidden).SetValue(null, (int)Main.GameUpdateCount - elapsed);
                    float blend = elapsed / 6f;
                    float[] expected = new float[9];
                    for (int i = 0; i < expected.Length; i++) expected[i] = MathHelper.Lerp(before[i], after[i], blend);
                    ResetRecording();
                    draw.Invoke(renderer, new object[] { visible });
                    Assert(begins == 1 && flushes == 1 && batchCorrect && texturesCorrect
                        && groupSizes.Count == 1 && groupSizes[0] == 3,
                        $"material blend {blend} uses one alpha-composited point-sampled TileBatch pass");
                    CheckVertices(1, expected);
                }
                Assert(!(bool)Get(spriteBatch, "beginCalled") && (int)Get(groups[0], "SpriteCount") == 0,
                    "coating pass finishes before mist drawing and releases queued geometry");

                ResetRecording();
                Populate(visible, entryType, previous, current, 1, -1);
                draw.Invoke(renderer, new object[] { visible });
                Assert(vertices.Count == 0 && begins == 0 && flushes == 0,
                    "excluded objects submit neither coating geometry nor a coating batch");
                ResetRecording();
                object zero = Grid(gridType, new float[9]);
                Populate(visible, entryType, zero, zero, 1);
                draw.Invoke(renderer, new object[] { visible });
                Assert(vertices.Count == 0 && groupSizes.Count == 0 && begins == flushes && begins <= 1,
                    "fully faded material submits zero quads and leaves no open pass");

                ResetRecording();
                Populate(visible, entryType, current, current, 2048);
                draw.Invoke(renderer, new object[] { visible });
                Assert(vertices.Count == 6144 * 4 && begins == 1 && flushes == 1 && batchCorrect && texturesCorrect
                    && groupSizes.Count == 3 && groupSizes.TrueForAll(count => count == 2048),
                    "2048 sloped terrain cells queue 6144 visible quarter quads in three native groups and one batch");
                CheckVertices(2048, after);
                for (int shape = 0; shape < 6; shape++)
                {
                    ResetRecording(); Populate(visible, entryType, current, current, 1, shape);
                    draw.Invoke(renderer, new object[] { visible }); CheckVertices(1, after, shape);
                }
                Assert(ReferenceEquals(Get(renderer, "frostTexture"), atlas), "drawing reuses its single cached atlas");
            }
            finally { HookEndpointManager.Remove(end, finish); }
        }
        finally
        {
            HookEndpointManager.Remove(flush, record);
            Set(renderer, "frostTexture", null);
            Main.spriteBatch = oldBatch; Main.tileBatch = oldTileBatch;
            Main.screenPosition = oldPosition; Main.GameViewMatrix = oldView;
            TileGlowManager.ClearAllGlows();
            vertices.Clear(); groupSizes.Clear();
            spriteBatch = null; tileBatch = null; atlas = null;
        }
        Console.WriteLine($"Completed {passed} frost CPU draw-submission checks (two GPU endpoints mocked, no GPU rendering).");
    }
}
