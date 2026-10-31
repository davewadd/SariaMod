using System;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

// A focused guard-ownership reproduction. The engine's real Immediate End must
// run without an artificial FlushBatch; GPU sprite submission alone is stubbed.
internal static class IceObjectGuardRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static int commands, flushes;
    private delegate void PushDelegate(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);
    private static void Record(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects) => commands++;
    private static void RecordFlush(SpriteBatch self) => flushes++;
    private static void Set(object instance, string name, object value) => instance.GetType().GetField(name, Hidden).SetValue(instance, value);
    private static T Empty<T>() where T : class
    {
        T value = (T)FormatterServices.GetUninitializedObject(typeof(T)); GC.SuppressFinalize(value); return value;
    }
    public static void Run(bool baseline = false)
    {
        Type rendererType = typeof(IceObjectSpriteRenderer);
        var renderer = new IceObjectSpriteRenderer();
        SpriteBatch batch = Empty<SpriteBatch>(); Texture2D texture = Empty<Texture2D>(); Effect effect = Empty<Effect>();
        Set(texture, "<Width>k__BackingField", 32); Set(texture, "<Height>k__BackingField", 32);
        Set(batch, "beginCalled", true); Set(batch, "sortMode", SpriteSortMode.Immediate);
        Set(batch, "blendState", BlendState.AlphaBlend); Set(batch, "depthStencilState", DepthStencilState.None);
        Set(batch, "transformMatrix", Matrix.Identity);
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", Hidden), flush = typeof(SpriteBatch).GetMethod("FlushBatch", Hidden);
        PushDelegate record = Record; Action<SpriteBatch> recordFlush = RecordFlush;
        bool server = Main.dedServ; Main.dedServ = false;
        bool menu = Main.gameMenu, important = Main.tileFrameImportant[TileID.Tables];
        Vector2 position = Main.screenPosition; int width = Main.screenWidth, height = Main.screenHeight;
        FieldInfo clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
        object oldTick = clock.GetValue(null);
        FieldInfo pre = typeof(TileLoader).GetField("HookPreDraw", Hidden); object oldPre = pre.GetValue(null);
        HookEndpointManager.Add(push, record); HookEndpointManager.Add(flush, recordFlush);
        try
        {
            renderer.Load(); rendererType.GetField("shader", Hidden).SetValue(null, effect);
            commands = flushes = 0;
            batch.Draw(texture, Vector2.Zero, null, Color.White, 0, Vector2.Zero, 1, SpriteEffects.None, -0.25f);
            batch.End(); // Real FNA End, not mocked. Immediate must not flush.
            if (flushes != 0) throw new Exception("FAIL: Immediate guard control unexpectedly flushed.");
            object states = rendererType.GetField("batches", Hidden).GetValue(null);
            object[] args = { batch, null };
            bool found = (bool)states.GetType().GetMethod("TryGetValue").Invoke(states, args);
            bool guarded = found && (bool)args[1].GetType().GetField("NegativeOriginal").GetValue(args[1]);
            Main.gameMenu = false; Main.screenPosition = new Vector2(1200); Main.screenWidth = 1280; Main.screenHeight = 720;
            Main.tileFrameImportant[TileID.Tables] = true;
            Tile tile = Main.tile[100, 100]; tile.ClearEverything(); tile.HasTile = true; tile.TileType = TileID.Tables;
            TileGlowManager.ClearAllGlows(); clock.SetValue(null, 6000u);
            TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
            clock.SetValue(null, 6060u);
            typeof(TileGlowManager).GetField("nextDiagnosticTick", Hidden).SetValue(null, int.MaxValue);
            typeof(TileGlowManager).GetMethod("UpdateGlowingTiles", Hidden).Invoke(new TileGlowManager(), null);
            clock.SetValue(null, 6066u);
            pre.SetValue(null, new Func<int, int, int, SpriteBatch, bool>[] {
                (x, y, type, target) => { target.Draw(texture, Vector2.Zero, Color.White); return false; } });
            Set(batch, "beginCalled", true); Set(batch, "sortMode", SpriteSortMode.Deferred);
            commands = 0;
            TileLoader.PreDraw(100, 100, TileID.Tables, batch);
            Console.WriteLine($"Diagnostic: Immediate End flushes={flushes}, staleNegative={guarded}, nextDeferredCommands={commands}.");
            if (guarded != baseline || commands != (baseline ? 1 : 2))
                throw new Exception("FAIL: object guard baseline/corrected result differs from expected.");
            Console.WriteLine("Completed 3 object batch-guard checks (actual Immediate End, GPU submission mocked).");
        }
        finally
        {
            renderer.Unload(); HookEndpointManager.Remove(flush, recordFlush); HookEndpointManager.Remove(push, record);
            TileGlowManager.ClearAllGlows(); Main.tile[100, 100].ClearEverything();
            pre.SetValue(null, oldPre); clock.SetValue(null, oldTick);
            Main.dedServ = server; Main.gameMenu = menu; Main.tileFrameImportant[TileID.Tables] = important;
            Main.screenPosition = position; Main.screenWidth = width; Main.screenHeight = height;
        }
    }
}
