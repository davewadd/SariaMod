using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Gores;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class NpcBodySpriteRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault(arg => !arg.StartsWith("--"))
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); RunTests(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        string fixturePath = Path.Combine(Path.GetTempPath(), "SariaFrozenProfiler-" + Guid.NewGuid().ToString("N"));
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, fixturePath);
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, fixturePath);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunTests()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        typeof(MonoModHooks).GetMethod("Initialize", all).Invoke(null, null);
        NpcBodySpriteRuntimeTests.Run();
    }
}

// Runs the actual installed FNA Draw overloads and the production capture hooks.
// Only GPU submission and the native NPC draw body are replaced. This verifies
// the coordinates submitted to rendering, not a GPU-rendered screenshot.
internal static partial class NpcBodySpriteRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Capture = typeof(SariaMod.FairyGlobalNPC).Assembly.GetType("SariaMod.NpcBodySpriteCapture", true);
    private static readonly MethodInfo TryGet = Capture.GetMethod("TryGet", All);
    private static readonly Type SpriteData = TryGet.GetParameters()[1].ParameterType.GetElementType();
    private static readonly MethodInfo Point = SpriteData.GetMethod("WorldPoint", All);
    private static readonly MethodInfo Attachment = SpriteData.GetMethod("TransformAttachment", All);
    private static Action<GameMain, SpriteBatch, NPC, bool, Vector2> invokeDraw;
    private static Action<GameMain, SpriteBatch, NPC, bool, Vector2> nativeBody;
    private static Func<NPC, bool> hasCapture;
    private static Func<NPC, Vector2, Vector2> getPoint;
    private static Submission last;
    private static int submissions, checks, cooperatingPushes;

    private delegate void PushRecorder(SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects);
    private delegate void PushHook(PushRecorder original, SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects);

    private struct Submission
    {
        internal SpriteBatch Batch;
        internal Texture2D Texture;
        internal Color Color;
        internal float Sx, Sy, Sw, Sh, Dx, Dy, Dw, Dh, Ox, Oy, Sin, Cos, Depth;
        internal byte Effects;

        internal Vector2 NativePoint(Vector2 sourcePoint, Vector2 screenPosition)
        {
            float u = sourcePoint.X / (Sw * Texture.Width);
            float v = sourcePoint.Y / (Sh * Texture.Height);
            if ((Effects & 1) != 0) u = 1f - u;
            if ((Effects & 2) != 0) v = 1f - v;
            float x = (u - Ox) * Dw;
            float y = (v - Oy) * Dh;
            return new Vector2(Dx + Cos * x - Sin * y, Dy + Sin * x + Cos * y) + screenPosition;
        }

        internal bool Same(Submission other)
            => ReferenceEquals(Batch, other.Batch) && ReferenceEquals(Texture, other.Texture)
                && Color == other.Color && Bits(Sx, other.Sx) && Bits(Sy, other.Sy)
                && Bits(Sw, other.Sw) && Bits(Sh, other.Sh) && Bits(Dx, other.Dx)
                && Bits(Dy, other.Dy) && Bits(Dw, other.Dw) && Bits(Dh, other.Dh)
                && Bits(Ox, other.Ox) && Bits(Oy, other.Oy) && Bits(Sin, other.Sin)
                && Bits(Cos, other.Cos) && Bits(Depth, other.Depth) && Effects == other.Effects;
    }

    private static bool Bits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    private static void RecordPush(SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
    {
        submissions++;
        last = new Submission { Batch = self, Texture = texture, Sx = sx, Sy = sy, Sw = sw, Sh = sh,
            Dx = dx, Dy = dy, Dw = dw, Dh = dh, Color = color, Ox = ox, Oy = oy,
            Sin = sin, Cos = cos, Depth = depth, Effects = effects };
    }

    private static void RecordDraw(GameMain self, SpriteBatch batch, NPC npc, bool behindTiles, Vector2 screenPosition)
        => nativeBody(self, batch, npc, behindTiles, screenPosition);

    private static void CooperatingPush(PushRecorder original, SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
    {
        cooperatingPushes++;
        original(self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects);
    }

    private static T Fake<T>() where T : class
    {
        T value = (T)FormatterServices.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value);
        return value;
    }

    private static void Set(object target, string field, object value)
        => target.GetType().GetField(field, All).SetValue(target, value);

    private static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException("FAIL: NPC body capture: " + label);
        checks++;
    }

    private static void Near(Vector2 actual, Vector2 expected, string label)
        => Check(Vector2.DistanceSquared(actual, expected) < 0.000001f, label + ": " + actual + " vs " + expected);

    private static object Snapshot(NPC npc)
    {
        object[] args = { npc, null };
        return (bool)TryGet.Invoke(null, args) ? args[1] : null;
    }

    private static Vector2 WorldPoint(object data, Vector2 local)
        => (Vector2)Point.Invoke(data, new object[] { local });

    private static Asset<Texture2D> Asset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null,
            new object[] { "npc-body-runtime-fixture" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        Check(ReferenceEquals(asset.Value, texture), "fixture texture asset is loaded without a GPU");
        return asset;
    }

    private static SpriteBatch Batch()
    {
        SpriteBatch batch = Fake<SpriteBatch>();
        Set(batch, "beginCalled", true);
        Set(batch, "sortMode", SpriteSortMode.Deferred);
        Set(batch, "blendState", BlendState.AlphaBlend);
        Set(batch, "depthStencilState", DepthStencilState.None);
        Set(batch, "transformMatrix", Matrix.Identity);
        return batch;
    }

    private static void MarkChilled(NPC npc, IDictionary states)
    {
        Type dataType = typeof(FrozenNPCVisualManager).GetNestedType("FrozenNPCData", All);
        object data = Activator.CreateInstance(dataType, All, null, new object[] { npc.whoAmI, 0, 1200 }, null);
        dataType.GetField("ProducesIceGores", All).SetValue(data, true);
        dataType.GetField("HasEnemyFrozenBuff", All).SetValue(data, true);
        states[npc.whoAmI] = data;
    }

    private static void BindFastQueries(MethodInfo nativeDraw)
    {
        var self = Expression.Parameter(typeof(GameMain));
        var batch = Expression.Parameter(typeof(SpriteBatch));
        var npc = Expression.Parameter(typeof(NPC));
        var behind = Expression.Parameter(typeof(bool));
        var screen = Expression.Parameter(typeof(Vector2));
        invokeDraw = Expression.Lambda<Action<GameMain, SpriteBatch, NPC, bool, Vector2>>(
            Expression.Call(self, nativeDraw, batch, npc, behind, screen), self, batch, npc, behind, screen).Compile();
        var data = Expression.Variable(SpriteData);
        var local = Expression.Parameter(typeof(Vector2));
        hasCapture = Expression.Lambda<Func<NPC, bool>>(Expression.Block(new[] { data },
            Expression.Call(TryGet, npc, data)), npc).Compile();
        getPoint = Expression.Lambda<Func<NPC, Vector2, Vector2>>(Expression.Block(new[] { data },
            Expression.Condition(Expression.Call(TryGet, npc, data), Expression.Call(data, Point, local),
                Expression.Constant(new Vector2(float.NaN)))), npc, local).Compile();
    }

    private static int OwnedHooks()
    {
        var owned = (IDictionary)typeof(HookEndpointManager).GetField("OwnedHookLists", All).GetValue(null);
        return (owned[Capture.Assembly] as IList)?.Count ?? 0;
    }

    public static void Run()
    {
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", All);
        MethodInfo nativeDraw = typeof(GameMain).GetMethod("DrawNPCDirect", All, null,
            new[] { typeof(SpriteBatch), typeof(NPC), typeof(bool), typeof(Vector2) }, null);
        var hooks = new List<(MethodInfo Method, Delegate Handler)>();
        SpriteBatch batch = Batch(), otherBatch = Batch();
        Texture2D texture = Fake<Texture2D>(), otherTexture = Fake<Texture2D>();
        Set(texture, "<Width>k__BackingField", 128);
        Set(texture, "<Height>k__BackingField", 256);
        Set(otherTexture, "<Width>k__BackingField", 128);
        Set(otherTexture, "<Height>k__BackingField", 256);
        var main = Fake<GameMain>();
        NPC npc = Fake<NPC>(), nestedNpc = Fake<NPC>();
        npc.buffType = new int[5];
        npc.buffTime = new int[5];
        npc.buffImmune = new bool[BuffLoader.BuffCount];
        nestedNpc.buffType = new int[5];
        nestedNpc.buffTime = new int[5];
        nestedNpc.buffImmune = new bool[BuffLoader.BuffCount];
        Console.WriteLine($"NPC fixture buff arrays: body={npc.buffType.Length}/{npc.buffTime.Length}/{npc.buffImmune.Length}, nested={nestedNpc.buffType.Length}/{nestedNpc.buffTime.Length}/{nestedNpc.buffImmune.Length}");
        int burningBuff = ModContent.BuffType<SariaMod.Buffs.Burning2>();
        Check(npc.FindBuffIndex(burningBuff) == -1, "native body fixture buff lookup succeeds before any rendering hook");
        Check(nestedNpc.FindBuffIndex(burningBuff) == -1, "native nested fixture buff lookup succeeds before any rendering hook");
        npc.type = 2; npc.whoAmI = 0; npc.active = true; npc.scale = 1f;
        nestedNpc.type = 2; nestedNpc.whoAmI = 1; nestedNpc.active = true; nestedNpc.scale = 1f;
        npc.frame = nestedNpc.frame = new Rectangle(0, 64, 48, 64);
        npc.width = 22; npc.height = 20;
        nestedNpc.width = 64; nestedNpc.height = 22;
        var oldAsset = TextureAssets.Npc[npc.type];
        NPC[] oldNpcs = GameMain.npc;
        FieldInfo statesField = typeof(FrozenNPCVisualManager).GetField("markedNPCs", All);
        object oldStates = statesField.GetValue(null);
        FieldInfo charredStatesField = typeof(CharredNPCVisualManager).GetField("charredNPCs", All);
        object oldCharredStates = charredStatesField.GetValue(null);
        bool oldServer = GameMain.dedServ, oldMenu = GameMain.gameMenu;
        SpriteBatch oldBatch = GameMain.spriteBatch;
        Vector2 screenPosition = new(1234.5f, 567.75f);
        Action load = (Action)Capture.GetMethod("Load", All).CreateDelegate(typeof(Action));
        Action unload = (Action)Capture.GetMethod("Unload", All).CreateDelegate(typeof(Action));

        void Install(MethodInfo target, Delegate handler)
        {
            HookEndpointManager.Add(target, handler);
            hooks.Add((target, handler));
        }

        try
        {
            GameMain.dedServ = GameMain.gameMenu = false;
            GameMain.spriteBatch = batch;
            GameMain.npc = new NPC[GameMain.maxNPCs + 1];
            GameMain.npc[0] = npc; GameMain.npc[1] = nestedNpc;
            var states = (IDictionary)Activator.CreateInstance(statesField.FieldType);
            statesField.SetValue(null, states);
            charredStatesField.SetValue(null, Activator.CreateInstance(charredStatesField.FieldType));
            MarkChilled(npc, states); MarkChilled(nestedNpc, states);
            TextureAssets.Npc[npc.type] = Asset(texture);
            Install(push, (PushRecorder)RecordPush);
            Install(nativeDraw, (Action<GameMain, SpriteBatch, NPC, bool, Vector2>)RecordDraw);
            load();
            int activeHooks = OwnedHooks();
            Check(activeHooks >= 2, "production installs the NPC scope and native sprite hooks");
            load();
            Check(OwnedHooks() == activeHooks, "repeated load does not duplicate hooks");
            Install(push, (PushHook)CooperatingPush);
            BindFastQueries(nativeDraw);
            Check(!hasCapture(npc), "no NPC draw means no captured body");

            TransformCases(main, batch, npc, texture, screenPosition);
            Filtering(main, batch, otherBatch, npc, texture, otherTexture, screenPosition);
            EligibilityAndFirstLoad(main, batch, otherBatch, npc, texture, screenPosition);
            NativePaletteRouting(main, batch, npc, texture, otherTexture, screenPosition);
            CharredEligibility(main, batch, npc, texture, screenPosition, states);
            PalettePixels();
            PaletteCacheBudget(texture, otherTexture);
            BodyHelperRouting(main, batch, npc, texture, screenPosition);
            IceLayoutCacheAndState(texture);
            StatusVisualCoverage(main, batch, npc, texture, screenPosition);
            NestedScopes(main, batch, npc, nestedNpc, texture, screenPosition);
            AllocationCheck(main, batch, npc, texture, screenPosition);
            Check(cooperatingPushes == submissions, "another installed sprite hook receives each original submission exactly once");

            unload();
            Check(OwnedHooks() == 0 && !hasCapture(npc), "unload removes both hooks and clears the draw scope");
            nativeBody = (_, b, n, _, s) =>
            {
                b.Draw(texture, new Vector2(20, 30), n.frame, Color.White);
                Check(!hasCapture(n), "no capture remains active after unload");
            };
            invokeDraw(main, batch, npc, false, screenPosition);
            unload();
            Check(OwnedHooks() == 0, "repeated unload is harmless");
            ThermalStatusCoverage();
            SapphireColdStatusCoverage();
            FrozenBodyCoverageChecks();
            SapphireHealingBubbleCoverage();
            FrozenNativeAttackCoverage();
            FrozenBehaviorCoverage();
            Check(OwnedHooks() == 0, "thermal fixture removes its production hooks");
            GameMain.dedServ = true;
            load();
            Check(OwnedHooks() == 0, "dedicated servers install no graphics hooks");
            Console.WriteLine($"PASS: {checks} NPC body capture checks; actual FNA normalization, exact native forwarding, scope isolation, and warm allocations.");
            Console.WriteLine("Compiled mod: " + Capture.Assembly.ManifestModule.ModuleVersionId);
        }
        finally
        {
            unload();
            for (int i = hooks.Count - 1; i >= 0; i--)
                HookEndpointManager.Remove(hooks[i].Method, hooks[i].Handler);
            TextureAssets.Npc[npc.type] = oldAsset;
            statesField.SetValue(null, oldStates);
            charredStatesField.SetValue(null, oldCharredStates);
            GameMain.npc = oldNpcs;
            GameMain.dedServ = oldServer; GameMain.gameMenu = oldMenu; GameMain.spriteBatch = oldBatch;
            nativeBody = null;
        }
    }

    private static void NativePaletteRouting(GameMain main, SpriteBatch batch, NPC npc,
        Texture2D texture, Texture2D attachmentTexture, Vector2 screenPosition)
    {
        Type palette = Capture.Assembly.GetType("SariaMod.NpcFrozenBodyPalette", true);
        IDictionary textures = (IDictionary)palette.GetField("textures", All).GetValue(null);
        Type entryType = palette.GetNestedType("TextureEntry", All);
        object key = (texture, 32);
        object previous = textures[key];
        Texture2D frost = Fake<Texture2D>();
        Set(frost, "<Width>k__BackingField", texture.Width);
        Set(frost, "<Height>k__BackingField", texture.Height);
        object entry = Activator.CreateInstance(entryType, true);
        entryType.GetField("Texture", All).SetValue(entry, frost);
        textures[key] = entry;
        try
        {
            Color bodyColor = new Color(117, 153, 209, 167);
            Vector2 origin = new(12, 31), scale = new(-1.2f, .7f), destination = new(51, 77);
            batch.Draw(texture, destination, npc.frame, bodyColor, .37f, origin, scale,
                SpriteEffects.FlipVertically, .21f);
            Submission expected = last;
            expected.Texture = frost;
            nativeBody = (_, b, n, _, _) =>
            {
                int before = submissions;
                b.Draw(texture, destination, n.frame, bodyColor, .37f, origin, scale,
                    SpriteEffects.FlipVertically, .21f);
                Check(submissions == before + 1 && expected.Same(last),
                    "frost replaces exactly one body submission, preserving native alpha, light, geometry, and depth");
                Check(ReferenceEquals(SpriteData.GetField("Texture", All).GetValue(Snapshot(n)), texture),
                    "attachment silhouette uses original source artwork rather than cached palette pixels");
                b.Draw(attachmentTexture, new Vector2(50, 60), Color.White);
                Check(submissions == before + 2 && ReferenceEquals(last.Texture, attachmentTexture),
                    "PostDraw attachment artwork follows the frosted body without recoloring or another body overlay");
                Check(ReferenceEquals(SpriteData.GetField("Texture", All).GetValue(Snapshot(n)), texture),
                    "attachment submission cannot replace the captured native body");
            };
            invokeDraw(main, batch, npc, false, screenPosition);
        }
        finally
        {
            if (previous == null) textures.Remove(key); else textures[key] = previous;
        }
        Console.WriteLine("PASS: palette replacement keeps one native body draw, exact alpha and transform, original silhouette capture, and attachment draw order.");
    }

    private static void CharredEligibility(GameMain main, SpriteBatch batch, NPC npc,
        Texture2D texture, Vector2 screenPosition, IDictionary states)
    {
        object cold = states[npc.whoAmI];
        states.Remove(npc.whoAmI);
        try
        {
            CharredNPCVisualManager.RestoreCharredState(npc.whoAmI, 0);
            nativeBody = (_, b, n, _, s) =>
            {
                b.Draw(texture, new Vector2(39, 71), n.frame, Color.White, -.63f,
                    new Vector2(19, 26), new Vector2(1.2f, -.7f), SpriteEffects.FlipHorizontally, .1f);
                Check(hasCapture(n), "charred NPC captures its native body without requiring any chilled state");
                Near(getPoint(n, new Vector2(13, 17)), last.NativePoint(new Vector2(13, 17), s),
                    "charred flame attachment follows the same native pivot, frame, scale, and reflection");
                Check(ReferenceEquals(last.Texture, texture), "charred body does not receive the frozen palette texture");
            };
            invokeDraw(main, batch, npc, false, screenPosition);
            states[npc.whoAmI] = cold;
            invokeDraw(main, batch, npc, false, screenPosition);
            Check(CharredNPCVisualManager.CharredPaletteColor.R == 255
                && CharredNPCVisualManager.CharredPaletteColor.G >= 110
                && CharredNPCVisualManager.CharredPaletteColor.B >= 110
                && CharredNPCVisualManager.CharredPaletteColor.R > CharredNPCVisualManager.CharredPaletteColor.G
                && CharredNPCVisualManager.CharredPaletteColor.R > CharredNPCVisualManager.CharredPaletteColor.B,
                "living charred palette adds red without a nearly black color multiplier");
        }
        finally
        {
            states[npc.whoAmI] = cold;
            CharredNPCVisualManager.ClearAllCharredNPCs();
        }
        Console.WriteLine("PASS: charred-only capture and fire precedence over a simultaneous frozen state.");
    }

    private static void PalettePixels()
    {
        Type palette = Capture.Assembly.GetType("SariaMod.NpcFrozenBodyPalette", true);
        var recolor = (Func<Color, float, Color>)palette.GetMethod("RecolorPixel", All)
            .CreateDelegate(typeof(Func<Color, float, Color>));
        Color previous = recolor(Color.Black, 1f);
        for (int shade = 1; shade <= 255; shade++)
        {
            Color source = new(shade, shade, shade, 255);
            Color actual = recolor(source, 1f);
            Check(actual.R >= previous.R && actual.G >= previous.G && actual.B >= previous.B,
                "pale frost keeps source shading ordered through the entire greyscale ramp");
            previous = actual;
        }
        Color dark = recolor(new Color(25, 25, 25), 1f);
        Color middle = recolor(new Color(128, 128, 128), 1f);
        Color light = recolor(new Color(230, 230, 230), 1f);
        Check(middle.R >= 190 && middle.G >= 210 && middle.B >= 225,
            "body midtones become pale white-blue rather than saturated blue");
        Check(light.R - dark.R >= 70 && light.G - dark.G >= 50,
            "bright frosting retains visible shading contrast");
        Check(middle.B > middle.R && middle.G > middle.R, "pale source art retains a blue cast");
        for (int alpha = 0; alpha <= 255; alpha++)
        {
            Color source = new Color(180, 120, 60) * (alpha / 255f);
            foreach (float strength in new[] { 0f, .125f, .5f, .9f, 1f })
            {
                Color actual = recolor(source, strength);
                Check(actual.A == source.A, "recoloring preserves every source alpha value exactly");
                Check(actual.R <= actual.A && actual.G <= actual.A && actual.B <= actual.A,
                    "recoloring preserves premultiplied transparent edges");
                if (strength == 0f) Check(actual == source, "expired frost returns exact original pixels");
            }
        }
        Check(recolor(Color.Transparent, 1f) == Color.Transparent, "transparent holes remain clear");
        Console.WriteLine("PASS: pale midtones, retained contrast, monotonic shading, every alpha byte, and premultiplied edge pixels.");
    }

    private static void PaletteCacheBudget(Texture2D texture, Texture2D otherTexture)
    {
        Type palette = Capture.Assembly.GetType("SariaMod.NpcFrozenBodyPalette", true);
        MethodInfo reserve = palette.GetMethod("TryReserveTextureSpace", All);
        MethodInfo nearest = palette.GetMethod("GetNearestTexture", All);
        IDictionary textures = (IDictionary)palette.GetField("textures", All).GetValue(null);
        IList retired = (IList)palette.GetField("retiredTextures", All).GetValue(null);
        string[] names = { "textureBytes", "retiredBytes", "frameUploadBytes", "frameUploads" };
        int[] previous = names.Select(name => (int)palette.GetField(name, All).GetValue(null)).ToArray();
        void Value(string name, int value) => palette.GetField(name, All).SetValue(null, value);
        bool Reserve(int bytes) => (bool)reserve.Invoke(null, new object[] { bytes });
        Check(textures.Count == 0 && retired.Count == 0, "palette budget fixture begins without live GPU resources");
        try
        {
            foreach (string name in names) Value(name, 0);
            Value("retiredBytes", 16 * 1024 * 1024);
            Check(!Reserve(4), "pending world-batch textures still count against the resident GPU budget");
            Value("retiredBytes", 0);
            Value("frameUploads", 8);
            Check(!Reserve(4), "per-frame upload count bounds many small NPC textures");
            Value("frameUploads", 1);
            Value("frameUploadBytes", 2 * 1024 * 1024);
            Check(!Reserve(4), "per-frame byte allowance bounds recoloring and source readback work");
            Value("frameUploads", 0);
            Value("frameUploadBytes", 0);
            Check(Reserve(8 * 1024 * 1024), "one large source sheet can be prepared when the resident budget has room");
            Type entryType = palette.GetNestedType("TextureEntry", All);
            object entry = Activator.CreateInstance(entryType, true);
            entryType.GetField("Texture", All).SetValue(entry, texture);
            entryType.GetField("Bytes", All).SetValue(entry, 16 * 1024 * 1024);
            textures[(texture, 16)] = entry;
            Value("textureBytes", 16 * 1024 * 1024);
            Check(ReferenceEquals(nearest.Invoke(null, new object[] { texture, 20 }), texture),
                "budget fallback can reuse a palette belonging to the same original texture");
            Check(ReferenceEquals(nearest.Invoke(null, new object[] { otherTexture, 20 }), otherTexture),
                "budget fallback cannot borrow unrelated NPC artwork");
            Check(!Reserve(4) && textures.Count == 0 && retired.Count == 1
                && (int)palette.GetField("retiredBytes", All).GetValue(null) == 16 * 1024 * 1024,
                "eviction defers disposal and does not make queued texture bytes available early");
        }
        finally
        {
            textures.Clear();
            retired.Clear(); // Fixture textures have no GPU and must never be disposed.
            for (int i = 0; i < names.Length; i++) Value(names[i], previous[i]);
        }
        Console.WriteLine("PASS: resident bytes include pending textures; upload count and bytes are bounded; pressure fallback preserves source identity.");
    }

    private static void TransformCases(GameMain main, SpriteBatch batch, NPC npc, Texture2D texture, Vector2 screenPosition)
    {
        float[] rotations = { -2.9f, -1.5707964f, -.3f, 0f, .65f, 1.5707964f, 2.7f };
        Vector2[] scales = { Vector2.One, new(2f), new(.7f, 1.3f), new(-1f, 1f), new(1f, -.8f), new(-1.1f, -.8f) };
        Vector2[] origins = { Vector2.Zero, new(24f, 32f), new(7.25f, 57.5f) };
        Vector2[] probes = { Vector2.Zero, new(48f, 0f), new(0f, 64f), new(48f, 64f), new(24f, 32f), new(5.5f, 49.5f) };
        foreach (float rotation in rotations)
        foreach (Vector2 scale in scales)
        foreach (Vector2 origin in origins)
        for (int flip = 0; flip < 4; flip++)
        {
            var effects = (SpriteEffects)flip;
            npc.frame = new Rectangle((flip & 1) == 0 ? 0 : 16, (flip & 2) == 0 ? 64 : 128, 48, 64);
            Vector2 destination = new(71.25f, 93.5f);
            var color = new Color(79, 121, 233, 177);
            batch.Draw(texture, destination, npc.frame, color, rotation, origin, scale, effects, .375f);
            Submission original = last;
            int before = submissions;
            nativeBody = (_, b, n, _, s) =>
            {
                Check(!hasCapture(n), "each draw begins without the previous body's transform");
                b.Draw(texture, destination, n.frame, color, rotation, origin, scale, effects, .375f);
                Check(hasCapture(n), "matching body is visible inside the NPC's draw scope");
                object captured = Snapshot(n);
                Check(ReferenceEquals(SpriteData.GetField("Texture", All).GetValue(captured), texture), "body texture retained");
                Check((Rectangle)SpriteData.GetField("Source", All).GetValue(captured) == n.frame, "body source frame retained");
                foreach (Vector2 probe in probes)
                    Near(WorldPoint(captured, probe), original.NativePoint(probe, s), "attachment matches native source-pixel position");
                CheckAttachmentOrientation(captured, original);
            };
            invokeDraw(main, batch, npc, false, screenPosition);
            Check(submissions == before + 1 && original.Same(last), "capture forwards every native field unchanged exactly once");
            Check(!hasCapture(npc), "captured body cannot leak outside the NPC draw scope");
        }
        Console.WriteLine("PASS: rotations, both sprite flips, off-center origins, negative and nonuniform scales preserve source-pixel attachment positions.");
    }

    private static Vector2 Rotate(Vector2 point, float angle)
    {
        float sin = MathF.Sin(angle), cos = MathF.Cos(angle);
        return new Vector2(cos * point.X - sin * point.Y, sin * point.X + cos * point.Y);
    }

    private static Vector2 Flip(Vector2 point, SpriteEffects effects)
        => new((effects & SpriteEffects.FlipHorizontally) == 0 ? point.X : -point.X,
            (effects & SpriteEffects.FlipVertically) == 0 ? point.Y : -point.Y);

    private static void CheckAttachmentOrientation(object captured, Submission native)
    {
        // Attachment artwork keeps its existing size. Compare the independent
        // rotation/reflection matrix, not an unintended stretch of the shard.
        SpriteEffects bodyEffects = (SpriteEffects)native.Effects;
        if (native.Dw < 0f) bodyEffects ^= SpriteEffects.FlipHorizontally;
        if (native.Dh < 0f) bodyEffects ^= SpriteEffects.FlipVertically;
        foreach (float localRotation in new[] { -.63f, 0f, .81f })
        for (int flip = 0; flip < 4; flip++)
        {
            var localEffects = (SpriteEffects)flip;
            object[] args = { localRotation, localEffects, 0f, SpriteEffects.None };
            Attachment.Invoke(captured, args);
            foreach (Vector2 basis in new[] { Vector2.UnitX, Vector2.UnitY })
            {
                Vector2 expected = Flip(Rotate(Flip(basis, localEffects), localRotation), bodyEffects);
                expected = new Vector2(native.Cos * expected.X - native.Sin * expected.Y,
                    native.Sin * expected.X + native.Cos * expected.Y);
                Vector2 actual = Rotate(Flip(basis, (SpriteEffects)args[3]), (float)args[2]);
                Near(actual, expected, "shard orientation composes the body's rotation and reflection");
            }
        }
    }

    private static void Filtering(GameMain main, SpriteBatch batch, SpriteBatch otherBatch, NPC npc,
        Texture2D texture, Texture2D otherTexture, Vector2 screenPosition)
    {
        nativeBody = (_, b, n, _, s) =>
        {
            b.Draw(otherTexture, new Vector2(10, 20), n.frame, Color.White);
            Check(!hasCapture(n), "unrelated texture cannot become the NPC body");
            b.Draw(texture, new Vector2(10, 20), new Rectangle(0, 0, 48, 64), Color.White);
            Check(hasCapture(n), "a native special frame can supply a fallback body");
            Vector2 fallback = getPoint(n, new Vector2(9, 11));
            otherBatch.Draw(texture, new Vector2(10, 20), n.frame, Color.White);
            Near(getPoint(n, new Vector2(9, 11)), fallback, "sprite from another batch cannot replace the NPC body");
            b.Draw(texture, new Vector2(15, 25), n.frame, Color.White * .3f);
            Check(hasCapture(n), "matching translucent body can be captured");
            Submission frameMatch = last;
            b.Draw(texture, new Vector2(600, 700), new Rectangle(0, 0, 48, 64), Color.White);
            Near(getPoint(n, new Vector2(9, 11)), frameMatch.NativePoint(new Vector2(9, 11), s), "exact current frame takes precedence over a brighter old animation frame");
            b.Draw(texture, new Vector2(40, 60), n.frame, Color.White);
            Submission strongest = last;
            b.Draw(texture, new Vector2(300, 400), n.frame, Color.White * .5f);
            Near(getPoint(n, new Vector2(11, 21)), strongest.NativePoint(new Vector2(11, 21), s), "faint trailing sprites do not displace the brighter body");
            b.Draw(texture, new Vector2(50, 70), n.frame, Color.White);
            Near(getPoint(n, new Vector2(11, 21)), last.NativePoint(new Vector2(11, 21), s), "equally bright final body pass supplies the final native transform");
        };
        invokeDraw(main, batch, npc, false, screenPosition);
        nativeBody = (_, _, n, _, _) => Check(!hasCapture(n), "a subsequent draw with no body cannot reuse an earlier capture");
        invokeDraw(main, batch, npc, true, screenPosition);
        Check(!hasCapture(npc), "behind-tile scope restores its caller");
        Console.WriteLine("PASS: unrelated art, other batches, animation frames, and faint trails cannot replace the matching body.");
    }

    private static void EligibilityAndFirstLoad(GameMain main, SpriteBatch batch, SpriteBatch otherBatch,
        NPC npc, Texture2D texture, Vector2 screenPosition)
    {
        nativeBody = (_, _, n, _, s) =>
        {
            GameMain.spriteBatch.Draw(texture, new Vector2(70, 90), n.frame, Color.White);
            Check(hasCapture(n), "native global sprite batch is captured even if the method receives another batch");
            Near(getPoint(n, new Vector2(9, 21)), last.NativePoint(new Vector2(9, 21), s), "global-batch body uses the supplied native screen position");
        };
        invokeDraw(main, otherBatch, npc, false, screenPosition);

        var asset = TextureAssets.Npc[npc.type];
        FieldInfo state = asset.GetType().GetField("<State>k__BackingField", All);
        object loaded = state.GetValue(asset);
        state.SetValue(asset, Enum.ToObject(state.FieldType, 0));
        nativeBody = (_, b, n, _, _) =>
        {
            Check(!hasCapture(n), "unloaded texture leaves no stale body transform");
            state.SetValue(asset, loaded);
            b.Draw(texture, new Vector2(80, 110), n.frame, Color.White);
            Check(hasCapture(n), "a texture loaded by the first native draw is captured immediately");
        };
        invokeDraw(main, batch, npc, false, screenPosition);

        nativeBody = (_, b, n, _, _) =>
        {
            b.Draw(texture, new Vector2(1, 2), n.frame, Color.White);
            Check(!hasCapture(n), "ineligible NPCs do not record body state");
        };
        npc.active = false;
        invokeDraw(main, batch, npc, false, screenPosition);
        npc.active = true;
        npc.IsABestiaryIconDummy = true;
        invokeDraw(main, batch, npc, false, screenPosition);
        npc.IsABestiaryIconDummy = false;
        int index = npc.whoAmI;
        npc.whoAmI = 2;
        invokeDraw(main, batch, npc, false, screenPosition);
        npc.whoAmI = index;

        nativeBody = (_, b, n, _, _) =>
        {
            b.Draw(texture, new Vector2(1, 2), n.frame, Color.Transparent);
            Check(!hasCapture(n), "invisible body commands do not attach visible ice");
            b.Draw(texture, new Vector2(1, 2), n.frame, Color.White, 0f, Vector2.Zero, 0f, SpriteEffects.None, 0f);
            Check(!hasCapture(n), "zero-size body commands cannot supply a transform");
        };
        invokeDraw(main, batch, npc, false, screenPosition);
        Console.WriteLine("PASS: native global batch, first-load texture availability, and inactive, unchilled, invisible, and bestiary filtering.");
    }

    private static void NestedScopes(GameMain main, SpriteBatch batch, NPC npc, NPC nested, Texture2D texture, Vector2 screenPosition)
    {
        bool failNested = false;
        nativeBody = (self, b, n, _, s) =>
        {
            Check(!hasCapture(n), "nested or outer draw starts with an empty capture");
            if (ReferenceEquals(n, nested))
            {
                Check(!hasCapture(npc), "parent transform is inaccessible inside a different NPC scope");
                b.Draw(texture, new Vector2(700, 800), n.frame, Color.White, .8f, Vector2.Zero, 1f, SpriteEffects.FlipHorizontally, .2f);
                Check(hasCapture(n), "nested NPC captures its own transform");
                if (failNested) throw new InvalidOperationException("expected nested fixture failure");
                return;
            }
            b.Draw(texture, new Vector2(60, 80), n.frame, Color.White, -.4f, new Vector2(4, 7), 1.1f, SpriteEffects.None, .1f);
            Submission original = last;
            try { invokeDraw(self, b, nested, false, s + new Vector2(15, 20)); }
            catch (InvalidOperationException exception) when (exception.Message == "expected nested fixture failure") { }
            Check(hasCapture(n) && !hasCapture(nested), "returning from a nested draw restores only the parent capture");
            Near(getPoint(n, new Vector2(9, 17)), original.NativePoint(new Vector2(9, 17), s), "nested drawing preserves the parent's exact transform");
        };
        invokeDraw(main, batch, npc, false, screenPosition);
        failNested = true;
        invokeDraw(main, batch, npc, false, screenPosition);
        Check(!hasCapture(npc) && !hasCapture(nested), "failed nested draw leaves no stale capture outside either scope");
        nativeBody = (_, b, n, _, _) =>
        {
            b.Draw(texture, new Vector2(5, 7), n.frame, Color.White);
            throw new InvalidOperationException("expected outer fixture failure");
        };
        try { invokeDraw(main, batch, npc, false, screenPosition); }
        catch (InvalidOperationException exception) when (exception.Message == "expected outer fixture failure") { }
        Check(!hasCapture(npc), "failed outer draw also restores an empty scope");
        Console.WriteLine("PASS: nested NPC rendering and exceptions restore the correct caller scope without stale transforms.");
    }

    private static void BodyHelperRouting(GameMain main, SpriteBatch batch, NPC npc, Texture2D texture, Vector2 screenPosition)
    {
        Type visuals = Capture.Assembly.GetType("SariaMod.BurningBodyFlameVisuals", true);
        MethodInfo position = visuals.GetMethod("GetNPCBodyWorldPosition", All);
        MethodInfo iceScale = visuals.GetMethod("GetNPCIceBodyScale", All);
        MethodInfo mask = visuals.GetMethod("TryGetNPCBodyMask", All);
        Type keyType = visuals.GetNestedType("SpriteMaskKey", All);
        Type maskType = visuals.GetNestedType("SpriteAlphaMask", All);
        IDictionary masks = (IDictionary)visuals.GetField("AlphaMaskCache", All).GetValue(null);
        Rectangle bodyFrame = new(32, 16, 48, 64);
        object frameKey = Activator.CreateInstance(keyType, All, null, new object[] { texture, npc.frame }, null);
        object bodyKey = Activator.CreateInstance(keyType, All, null, new object[] { texture, bodyFrame }, null);
        object MakeMask() => Activator.CreateInstance(maskType, All, null,
            new object[] { true, new byte[48 * 64], 48, new Rectangle(0, 0, 48, 64),
                new List<Vector2> { new(11, 21) } }, null);
        object frameMask = MakeMask(), bodyMask = MakeMask();
        object oldFrameMask = masks[frameKey], oldBodyMask = masks[bodyKey];
        masks[frameKey] = frameMask; masks[bodyKey] = bodyMask;
        Vector2 local = new(11, 21);
        Vector2 oldPosition = (Vector2)position.Invoke(null, new object[] { npc, npc.frame, local, false });
        try
        {
            nativeBody = (_, b, n, _, s) =>
            {
                b.Draw(texture, new Vector2(72, 95), bodyFrame, Color.White, .6f, new Vector2(15, 21),
                    new Vector2(-1.8f, .8f), SpriteEffects.FlipHorizontally, .25f);
                Near((Vector2)iceScale.Invoke(null, new object[] { n }), new Vector2(1.8f, .8f),
                    "chilled density uses actual independent draw scales rather than NPC.scale");
                object[] iceMask = { n, Rectangle.Empty, null, true };
                object[] fireMask = { n, Rectangle.Empty, null, false };
                Check((bool)mask.Invoke(null, iceMask) && (Rectangle)iceMask[1] == bodyFrame
                    && ReferenceEquals(iceMask[2], bodyMask), "chilled mask follows the actual native source frame");
                Check((bool)mask.Invoke(null, fireMask) && (Rectangle)fireMask[1] == n.frame
                    && ReferenceEquals(fireMask[2], frameMask), "fire mask selection retains the previous NPC frame path");
                Near((Vector2)position.Invoke(null, new object[] { n, bodyFrame, local, true }),
                    last.NativePoint(local, s), "chilled caller uses the captured native pivot");
                Near((Vector2)position.Invoke(null, new object[] { n, n.frame, local, false }), oldPosition,
                    "fire position is unaffected even when this NPC has captured chilled art");
            };
            invokeDraw(main, batch, npc, false, screenPosition);
            Near((Vector2)iceScale.Invoke(null, new object[] { npc }), new Vector2(Math.Abs(npc.scale)),
                "draws without captured body geometry retain the NPC scale fallback");
        }
        finally
        {
            if (oldFrameMask == null) masks.Remove(frameKey); else masks[frameKey] = oldFrameMask;
            if (oldBodyMask == null) masks.Remove(bodyKey); else masks[bodyKey] = oldBodyMask;
        }
        Console.WriteLine("PASS: chilled helpers use the captured frame and pivot while fire keeps its existing geometry.");
    }

    private static void IceLayoutCacheAndState(Texture2D texture)
    {
        Type visuals = Capture.Assembly.GetType("SariaMod.BurningBodyFlameVisuals", true);
        Type keyType = visuals.GetNestedType("SpriteMaskKey", All);
        Type maskType = visuals.GetNestedType("SpriteAlphaMask", All);
        MethodInfo clear = visuals.GetMethod("ClearCache", All);
        MethodInfo layoutMethod = maskType.GetMethod("GetIceLayout", All);
        FieldInfo bytes = visuals.GetField("cachedMaskBytes", All);
        IDictionary masks = (IDictionary)visuals.GetField("AlphaMaskCache", All).GetValue(null);
        object queue = visuals.GetField("AlphaMaskCacheOrder", All).GetValue(null);
        byte[] variants = (byte[])visuals.GetField("NpcIceGoreVariants", All).GetValue(null);
        clear.Invoke(null, null);
        try
        {
            byte[] alpha = new byte[32 * 24];
            Array.Fill(alpha, (byte)255);
            Rectangle frame = new(0, 0, 32, 24);
            object key = Activator.CreateInstance(keyType, All, null, new object[] { texture, frame }, null);
            object mask = Activator.CreateInstance(maskType, All, null,
                new object[] { true, alpha, 32, frame, new List<Vector2> { new(16, 12) } }, null);
            masks.Add(key, mask);
            queue.GetType().GetMethod("Enqueue").Invoke(queue, new[] { key });
            maskType.GetProperty("CacheTracked", All).SetValue(mask, true);
            bytes.SetValue(null, alpha.Length);
            object layout = layoutMethod.Invoke(mask, null);
            int retained = (int)layout.GetType().GetProperty("CacheBytes", All).GetValue(layout);
            Check(retained > 0 && (int)bytes.GetValue(null) == alpha.Length + retained,
                "cached ice geometry is charged to the existing mask memory budget");
            Check(ReferenceEquals(layout, layoutMethod.Invoke(mask, null))
                && (int)bytes.GetValue(null) == alpha.Length + retained,
                "repeated draws reuse geometry without recounting its retained bytes");
            int budget = (int)visuals.GetField("MaximumCachedMaskBytes", All).GetRawConstantValue();
            visuals.GetMethod("MakeMaskCacheRoom", All).Invoke(null, new object[] { budget, false });
            Check(masks.Count == 0 && (int)bytes.GetValue(null) == 0
                && !(bool)maskType.GetProperty("CacheTracked", All).GetValue(mask),
                "mask eviction releases both alpha and ice geometry from the byte budget");
            Check(ReferenceEquals(layout, layoutMethod.Invoke(mask, null)) && (int)bytes.GetValue(null) == 0,
                "an evicted in-flight draw cannot add its geometry back into cache accounting");

            int slots = variants.Length / GameMain.maxNPCs;
            variants[3 * slots + 5] = variants[4 * slots + 5] = 2;
            visuals.GetMethod("ResetNPCIceGoreVariants", All).Invoke(null, new object[] { 3 });
            Check(Enumerable.Range(3 * slots, slots).All(i => variants[i] == 0) && variants[4 * slots + 5] == 2,
                "reusing an NPC slot clears its complete ice choices without touching another entity");
        }
        finally { clear.Invoke(null, null); }
        Console.WriteLine("PASS: ice geometry shares the bounded mask cache and attachment state resets per NPC slot.");
    }

    private static void AllocationCheck(GameMain main, SpriteBatch batch, NPC npc, Texture2D texture, Vector2 screenPosition)
    {
        Vector2 sink = Vector2.Zero;
        nativeBody = (_, b, n, _, _) =>
        {
            b.Draw(texture, new Vector2(31, 47), n.frame, Color.White, .3f, new Vector2(8, 11), 1.2f,
                SpriteEffects.FlipHorizontally, .5f);
            sink = getPoint(n, new Vector2(13, 27));
        };
        for (int i = 0; i < 2048; i++) invokeDraw(main, batch, npc, false, screenPosition);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) invokeDraw(main, batch, npc, false, screenPosition);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(allocated == 0 && float.IsFinite(sink.X) && float.IsFinite(sink.Y), "warmed captures and point transforms allocate no managed memory; bytes=" + allocated);
    }
}
