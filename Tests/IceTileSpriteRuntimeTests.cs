using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;

// Real FNA Draw normalization and real installed hooks, with only the final GPU
// submission replaced by a recorder. No graphics device, game or save is opened.
internal static class IceTileSpriteRuntimeTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Public
        | BindingFlags.Instance | BindingFlags.Static;
    private static readonly List<Submission> submissions = new List<Submission>();
    private static Action<SpriteBatch> draw;
    private static int callbacks;
    private static int passed;

    private sealed class Submission
    {
        internal Texture2D Texture;
        internal Color Color;
        internal float[] Geometry;
    }

    private delegate void RecorderDelegate(SpriteBatch self, Texture2D texture,
        float sourceX, float sourceY, float sourceW, float sourceH,
        float destinationX, float destinationY, float destinationW, float destinationH,
        Color color, float originX, float originY, float rotationSin, float rotationCos,
        float depth, byte effects);

    private static List<(MethodInfo Target, Delegate Handler)> Registrations(IceTileSpriteRenderer renderer) =>
        (List<(MethodInfo, Delegate)>)typeof(IceTileSpriteRenderer).GetField("hooks", Private).GetValue(renderer);

    private static int OwnedHooks()
    {
        var owned = (IDictionary)typeof(HookEndpointManager).GetField("OwnedHookLists", Private).GetValue(null);
        return (owned[typeof(IceTileSpriteRenderer).Assembly] as IList)?.Count ?? 0;
    }

    private static bool HasNativePermission() =>
        ((HashSet<Assembly>)typeof(MonoModHooks).GetField("NativeDetouringGranted", Private).GetValue(null))
            .Contains(typeof(IceTileSpriteRenderer).Assembly);

    private static void Record(SpriteBatch self, Texture2D texture,
        float sourceX, float sourceY, float sourceW, float sourceH,
        float destinationX, float destinationY, float destinationW, float destinationH,
        Color color, float originX, float originY, float rotationSin, float rotationCos,
        float depth, byte effects)
    {
        submissions.Add(new Submission { Texture = texture, Color = color,
            Geometry = new[] { sourceX, sourceY, sourceW, sourceH, destinationX, destinationY,
                destinationW, destinationH, originX, originY, rotationSin, rotationCos, depth, effects } });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        passed++;
        Console.WriteLine("PASS: " + message);
    }

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, Private).SetValue(target, value);

    private static void Tick(int tick) => typeof(Main).GetField("_gameUpdateCount", Private)
        .SetValue(null, (uint)tick);

    private static bool SameGeometry(Submission a, Submission b)
    {
        if (a.Texture != b.Texture || a.Geometry.Length != b.Geometry.Length) return false;
        for (int i = 0; i < a.Geometry.Length; i++)
            if (BitConverter.SingleToInt32Bits(a.Geometry[i]) != BitConverter.SingleToInt32Bits(b.Geometry[i]))
                return false;
        return true;
    }

    private static void Pair(string label)
    {
        Assert(submissions.Count == 2, label + " submits one original and one coating; count=" + submissions.Count);
        Assert(SameGeometry(submissions[0], submissions[1]), label + " preserves every native geometry value");
        Assert(submissions[1].Color.A == 0 && submissions[1].Color.R > 0,
            label + " emits a visible additive coating without changing destination alpha");
    }

    public static void Run()
    {
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", Private);
        FieldInfo pre = typeof(TileLoader).GetField("HookPreDraw", Private);
        FieldInfo post = typeof(TileLoader).GetField("HookPostDraw", Private);
        FieldInfo special = typeof(TileLoader).GetField("HookSpecialDraw", Private);
        object oldPre = pre.GetValue(null), oldPost = post.GetValue(null), oldSpecial = special.GetValue(null);
        SpriteBatch oldBatch = Main.spriteBatch;
        var batch = (SpriteBatch)FormatterServices.GetUninitializedObject(typeof(SpriteBatch));
        var texture = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
        Set(batch, "beginCalled", true);
        Set(batch, "sortMode", SpriteSortMode.Deferred);
        Set(batch, "blendState", BlendState.AlphaBlend);
        Set(texture, "<Width>k__BackingField", 128);
        Set(texture, "<Height>k__BackingField", 128);
        Main.spriteBatch = batch;
        Main.dedServ = false;
        Main.netMode = NetmodeID.SinglePlayer;
        TileGlowManager.ClearAllGlows();
        Tile tile = Main.tile[100, 100];
        tile.HasTile = true;
        tile.TileType = TileID.Stone;
        tile.IsActuated = false;
        tile.LiquidAmount = 0;
        Tick(1000);
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
        Tick(1200);
        typeof(TileGlowManager).GetMethod("TryGetVisualColor", Private)
            .Invoke(null, new object[] { 100, 100, null });
        var renderer = new IceTileSpriteRenderer();
        // Use exactly the policy that rejected the previous renderer during mod loading.
        typeof(MonoModHooks).GetMethod("Initialize", Private).Invoke(null, null);
        bool rejectedRawHook = false;
        try
        {
            using var forbidden = new Hook(push, typeof(IceTileSpriteRuntimeTests).GetMethod(nameof(Record), Private));
        }
        catch (TargetInvocationException ex) when (ex.InnerException is UnauthorizedAccessException)
        {
            rejectedRawHook = true;
            Console.WriteLine("Diagnostic: installed loader rejected the raw hook as expected.");
        }
        Assert(rejectedRawHook, "actual loader permission policy rejects direct Hook registration");
        Assert(!HasNativePermission(), "SariaMod has no native detouring permission before load");
        int baselineOwned = OwnedHooks();
        RecorderDelegate recorder = Record;
        HookEndpointManager.Add(push, recorder);
        try
        {
            pre.SetValue(null, new Func<int, int, int, SpriteBatch, bool>[] {
                (x, y, type, target) => { callbacks++; draw(target); return false; } });
            post.SetValue(null, new Action<int, int, int, SpriteBatch>[] {
                (x, y, type, target) => { callbacks++; draw(target); } });
            special.SetValue(null, new Action<int, int, int, SpriteBatch>[] {
                (x, y, type, target) => { callbacks++; draw(target); } });
            int registrations = 0;
            Func<MethodBase, Delegate, bool> rejectFourth = (method, handler) =>
            {
                if (handler.Method.DeclaringType == typeof(IceTileSpriteRenderer) && ++registrations == 4)
                    throw new InvalidOperationException("fixture registration failure");
                return true;
            };
            bool rolledBack = false;
            HookEndpointManager.OnAdd += rejectFourth;
            try { renderer.Load(); }
            catch (Exception ex) when (ex.GetBaseException().Message == "fixture registration failure")
            {
                rolledBack = true;
                Console.WriteLine("Diagnostic: forced fourth-registration failure exercised Load rollback.");
            }
            finally { HookEndpointManager.OnAdd -= rejectFourth; }
            Assert(rolledBack && registrations == 4 && Registrations(renderer).Count == 0
                && OwnedHooks() == baselineOwned, "partial load removes all three successful owned endpoints");
            Assert(typeof(IceTileSpriteRenderer).GetField("getBlendState", Private).GetValue(null) == null,
                "failed load also clears renderer field getters");

            // Exercise the same ModType entry point shown in the user's stack trace.
            var mod = new global::SariaMod.SariaMod();
            PropertyInfo modFile = typeof(Mod).GetProperty("File", Private);
            modFile.SetValue(mod, Activator.CreateInstance(modFile.PropertyType, Private, null,
                new object[] { "in-memory-fixture.tmod", "SariaMod", new Version(1, 0) }, null));
            typeof(Mod).GetProperty("Code").SetValue(mod, typeof(IceTileSpriteRenderer).Assembly);
            ((ILoadable)renderer).Load(mod);
            var installed = Registrations(renderer);
            Assert(installed.Count == 15 && OwnedHooks() == baselineOwned + 15,
                "all fifteen renderer endpoints install through ModType.Load under the real loader policy");
            Assert(installed.TrueForAll(h => Equals(HookEndpointManager.GetOwner(h.Handler), typeof(IceTileSpriteRenderer).Assembly)),
                "all renderer endpoints belong to the SariaMod assembly");
            Assert(!HasNativePermission(), "managed renderer load does not grant native detouring permission");

            var source = new Rectangle(19, 37, 24, 18);
            var destination = new Rectangle(31, 47, 72, 54);
            var position = new Vector2(31.25f, 47.75f);
            var origin = new Vector2(7.5f, 12.25f);
            Action<SpriteBatch>[] overloads = {
                b => b.Draw(texture, position, Color.White),
                b => b.Draw(texture, position, source, Color.White),
                b => b.Draw(texture, position, source, Color.White, 0.3f, origin, 1.5f, SpriteEffects.FlipHorizontally, 0.4f),
                b => b.Draw(texture, position, source, Color.White, -0.4f, origin, new Vector2(1.5f, 0.75f), SpriteEffects.FlipVertically, 0.6f),
                b => b.Draw(texture, destination, Color.White),
                b => b.Draw(texture, destination, source, Color.White),
                b => b.Draw(texture, destination, source, Color.White, 0.7f, origin, SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically, 0.5f)
            };
            for (int i = 0; i < overloads.Length; i++)
            {
                draw = overloads[i];
                submissions.Clear();
                callbacks = 0;
                bool result = TileLoader.PreDraw(100, 100, TileID.Stone, batch);
                Pair("FNA Draw overload " + i);
                Assert(!result && callbacks == 1, "custom PreDraw false executes exactly once for overload " + i);
            }

            var native = (TileDrawing)FormatterServices.GetUninitializedObject(typeof(TileDrawing));
            MethodInfo basicTile = typeof(TileDrawing).GetMethod("DrawBasicTile", Private);
            var oldLightMode = Lighting.Mode;
            Lighting.Mode = Terraria.Graphics.Light.LightMode.Retro;
            try
            {
                for (int variant = 0; variant < 7; variant++)
                {
                    tile.TileType = variant == 6 ? TileID.Platforms : TileID.Stone;
                    tile.Slope = variant >= 1 && variant <= 4 ? (SlopeType)variant : SlopeType.Solid;
                    tile.IsHalfBlock = variant == 5;
                    var data = new TileDrawInfo { tileCache = tile, typeCache = tile.TileType,
                        tileFrameX = 19, tileFrameY = 37, drawTexture = texture,
                        tileWidth = 16, tileHeight = 16, halfBrickHeight = variant == 5 ? 8 : 0,
                        finalColor = Color.White, tileLight = Color.White, tileSpriteEffect = SpriteEffects.None };
                    draw = b => basicTile.Invoke(native, new object[] { new Vector2(0.25f, 0.75f),
                        new Vector2(192f, 192f), 100, 100, data,
                        new Rectangle(19, 37, 16, 16 - data.halfBrickHeight), position });
                    submissions.Clear();
                    TileLoader.PreDraw(100, 100, tile.TileType, batch);
                    bool matching = submissions.Count >= 2 && submissions.Count % 2 == 0;
                    for (int i = 0; i + 1 < submissions.Count; i += 2)
                        matching &= SameGeometry(submissions[i], submissions[i + 1]);
                    Assert(matching, "actual native block/slope/half/platform geometry is coated exactly, variant="
                        + variant + ", original pieces=" + submissions.Count / 2);
                }
            }
            finally
            {
                Lighting.Mode = oldLightMode;
                tile.TileType = TileID.Stone;
                tile.Slope = SlopeType.Solid;
                tile.IsHalfBlock = false;
            }

            draw = b => b.Draw(texture, position, source, new Color(100, 80, 60, 0));
            submissions.Clear();
            TileLoader.PreDraw(100, 100, TileID.Stone, batch);
            Pair("visible zero-alpha RGB halo");
            draw = b => b.Draw(texture, position, source, Color.Transparent);
            submissions.Clear();
            TileLoader.PreDraw(100, 100, TileID.Stone, batch);
            Assert(submissions.Count == 1, "fully empty RGBA does not get a coating");

            draw = overloads[2];
            submissions.Clear();
            TileLoader.PostDraw(100, 100, TileID.Stone, batch);
            Pair("custom PostDraw artwork");
            submissions.Clear();
            TileLoader.SpecialDraw(TileID.Stone, 100, 100, batch);
            Pair("custom SpecialDraw artwork");
            submissions.Clear();
            draw(batch);
            Assert(submissions.Count == 1, "entity/UI/out-of-tile drawing is unchanged after callbacks");

            submissions.Clear();
            TileLoader.PreDraw(101, 100, TileID.Stone, batch);
            Assert(submissions.Count == 1, "unaffected tiles do not inherit the previous tile context");
            Set(batch, "blendState", BlendState.Additive);
            submissions.Clear();
            TileLoader.PreDraw(100, 100, TileID.Stone, batch);
            Assert(submissions.Count == 1, "non-AlphaBlend custom batch is left untouched");
            Set(batch, "blendState", BlendState.AlphaBlend);
            Set(batch, "sortMode", SpriteSortMode.Texture);
            submissions.Clear();
            TileLoader.PreDraw(100, 100, TileID.Stone, batch);
            Assert(submissions.Count == 1, "order-changing custom batch is left untouched");
            Set(batch, "sortMode", SpriteSortMode.Deferred);

            draw = b => { throw new InvalidOperationException("fixture callback exception"); };
            try { TileLoader.PreDraw(100, 100, TileID.Stone, batch); }
            catch (InvalidOperationException ex) when (ex.Message == "fixture callback exception") { }
            submissions.Clear();
            overloads[0](batch);
            Assert(submissions.Count == 1, "throwing tile callback cannot leak its coating context");
            draw = overloads[0];
            renderer.Unload();
            submissions.Clear();
            TileLoader.PreDraw(100, 100, TileID.Stone, batch);
            Assert(submissions.Count == 1, "unload removes actual drawing hooks");
            Assert(installed.Count == 0 && OwnedHooks() == baselineOwned,
                "unload removes all fifteen exact owned registrations");
            renderer.Unload();
            Assert(OwnedHooks() == baselineOwned, "repeated unload is safe");
            renderer.Load();
            submissions.Clear();
            TileLoader.PreDraw(100, 100, TileID.Stone, batch);
            Pair("reload without duplicate coatings");
            Assert(Registrations(renderer).Count == 15 && OwnedHooks() == baselineOwned + 15,
                "reload registers exactly fifteen endpoints");
            renderer.Unload();
            Main.dedServ = true;
            try { renderer.Load(); }
            finally { Main.dedServ = false; }
            Assert(Registrations(renderer).Count == 0 && OwnedHooks() == baselineOwned,
                "dedicated server does not register renderer hooks");
            Assert(!HasNativePermission(), "native detouring permission remains ungranted after full lifecycle");
            Console.WriteLine($"Completed {passed} native ice-tile sprite checks.");
        }
        finally
        {
            renderer.Unload();
            HookEndpointManager.Remove(push, recorder);
            pre.SetValue(null, oldPre);
            post.SetValue(null, oldPost);
            special.SetValue(null, oldSpecial);
            Main.spriteBatch = oldBatch;
            TileGlowManager.ClearAllGlows();
            GC.SuppressFinalize(batch);
            GC.SuppressFinalize(texture);
            submissions.Clear();
        }
    }
}
