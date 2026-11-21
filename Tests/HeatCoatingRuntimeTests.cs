using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.TileGlow;
using Terraria;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class HeatCoatingRuntimeLoader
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
        try { InitializePaths(); RunTests(args.Contains("--baseline-cold-cutoff")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunTests(bool baselineColdCutoff)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), all, null,
            new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        GameMain.sectionManager = null;
        GameMain.GameViewMatrix = new SpriteViewMatrix(null);
        GameMain.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 800, 600));
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.dedServ = true; GameMain.gameMenu = false;
        typeof(TileHeatManager).GetMethod("ClearAllHeat", all).Invoke(null, null);
        TileGlowManager.ClearAllGlows();
        typeof(MonoModHooks).GetMethod("Initialize", all).Invoke(null, null);
        Console.WriteLine("Compiled mod: " + typeof(TileHeatManager).Assembly.ManifestModule.ModuleVersionId);
        // These suites cover the original coat paths; the DEBUG side has its own check.
        Type mode = typeof(TileHeatManager).Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        if ((bool)mode.GetProperty("Enabled", all).GetValue(null)) mode.GetMethod("Toggle", all).Invoke(null, null);
        HeatCoatingRuntimeTests.Run(baselineColdCutoff);
        if (baselineColdCutoff) return;
        IceObjectFrostMathRuntimeTests.Run();
        HeatObjectSpriteRuntimeTests.Run();
        IceObjectGuardRuntimeTests.Run();
        IceObjectSpriteRuntimeTests.Run();
        IceWallSpriteRuntimeTests.Run();
    }
}

// Executes the production Push and Flush wrappers and their managed flush hook.
// Only GPU configuration/submission are replaced. The retained command oracle
// includes every native command and coating, independently of batch boundaries.
internal static class HeatCoatingRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Renderer => typeof(IceObjectSpriteRenderer);
    private sealed record Command(Texture2D Texture, Color Color, float[] Geometry);
    private static readonly List<Command> actual = new(), expected = new();
    private static readonly List<int> flushBoundaries = new(), flushedCoats = new();
    private static readonly List<Effect> flushEffects = new();
    private static bool throwOnFlush;
    private static int checks, configurations;

    private static T Fake<T>() where T : class
    {
        T value = (T)FormatterServices.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value); return value;
    }
    private static object Get(object value, string field) => value.GetType().GetField(field, All).GetValue(value);
    private static void Set(object value, string field, object data) => value.GetType().GetField(field, All).SetValue(value, data);
    private static object Static(string field) => Renderer.GetField(field, All).GetValue(null);
    private static void SetStatic(string field, object value) => Renderer.GetField(field, All).SetValue(null, value);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: heat coating rollover: " + message);
        checks++; Console.WriteLine("PASS: " + message);
    }
    private static object State(SpriteBatch batch)
    {
        object table = Static("batches");
        object[] args = { batch, null };
        if ((bool)table.GetType().GetMethod("TryGetValue").Invoke(table, args)) return args[1];
        object state = Activator.CreateInstance(Renderer.GetNestedType("BatchState", All), true);
        table.GetType().GetMethod("Add").Invoke(table, new[] { (object)batch, state });
        return state;
    }
    private static void SetContext(SpriteBatch batch, float frost, float heat, bool wall = false, float psychic = 0f, float pink = 0f)
    {
        object context = Activator.CreateInstance(Renderer.GetNestedType("Context", All));
        Set(context, "Batch", batch); Set(context, "Opacity", frost);
        Set(context, "HeatOpacity", heat); Set(context, "IsWall", wall);
        Set(context, "PsychicOpacity", psychic); Set(context, "Pink", pink);
        SetStatic("context", context);
    }
    private static Color ThermalCoat(bool heat, float strength, float pink)
        => (Color)Renderer.GetMethod("ThermalCoat", All).Invoke(null, new object[] { heat, strength, pink });
    // The second round of the rework (the DEBUG button work of 2026-11-19 and
    // 11-20, always on since 11-21).
    private static bool Button(bool on)
    {
        Type mode = Renderer.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        bool was = (bool)mode.GetProperty("SecondEnabled", All).GetValue(null);
        if (was != on) mode.GetMethod("ToggleSecond", All).Invoke(null, null);
        return was;
    }
    private static bool Debug(bool on)
    {
        Type mode = Renderer.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        bool was = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        if (was != on) mode.GetMethod("Toggle", All).Invoke(null, null);
        return was;
    }
    private static void RecordPush(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
        => actual.Add(new Command(texture, color, new[] { sx, sy, sw, sh, dx, dy, dw, dh, ox, oy, sin, cos, depth, effects }));
    private static void RecordFlush(SpriteBatch self)
    {
        flushBoundaries.Add(actual.Count);
        object state = State(self);
        flushedCoats.Add((int)Get(state, "Count") + (int)Get(state, "NativeWallCount"));
        flushEffects.Add((Effect)Get(self, "customEffect"));
        if (throwOnFlush) throw new InvalidOperationException("fixture rollover failure");
    }
    private static void ConfigureWithoutGpu(SpriteBatch self) => configurations++;
    private static void Reset(SpriteBatch batch)
    {
        object state = State(batch);
        Set(state, "Count", 0); Set(state, "WallCount", 0); Set(state, "NativeWallCount", 0);
        Set(state, "NegativeOriginal", false);
        Renderer.GetMethod("ClearPendingWalls", All).Invoke(null, null);
        Renderer.GetMethod("ResetDiagnostics", All).Invoke(null, null);
        Set(batch, "beginCalled", true); Set(batch, "sortMode", SpriteSortMode.Deferred);
        Set(batch, "blendState", BlendState.AlphaBlend); Set(batch, "depthStencilState", DepthStencilState.None);
        Set(batch, "customEffect", null); Set(batch, "transformMatrix", Matrix.Identity);
        Set(batch, "samplerState", SamplerState.PointClamp); Set(batch, "rasterizerState", RasterizerState.CullNone);
        GameMain.tileBatch = null;
        actual.Clear(); expected.Clear(); flushBoundaries.Clear(); flushedCoats.Clear(); flushEffects.Clear();
        throwOnFlush = false; configurations = 0;
    }

    private static void Submit(MethodInfo push, Delegate original, SpriteBatch batch, Texture2D texture,
        int index, float frost, float heat, bool expectCoats = true, bool wall = false, Color? nativeColor = null, float psychic = 0f,
        float pink = 0f)
    {
        SetContext(batch, frost, heat, wall, psychic, pink);
        Color color = nativeColor ?? new Color(100 + index % 140, 80, 60, 101 + index % 150);
        float depth = index % 7 == 0 ? 0f : 0.4f;
        float[] geometry = { .125f, .25f, .5f, .375f, 31.25f + index, 47.75f + index % 13,
            72f, 54f, .25f, .5f, .3f, .9f, depth, 3f };
        expected.Add(new Command(texture, color, geometry));
        if (expectCoats)
        {
            float visibility = Math.Max(Math.Max(color.A, color.R), Math.Max(color.G, color.B)) / 255f;
            if (frost > 1f / 255f)
            {
                float[] tagged = (float[])geometry.Clone(); tagged[12] = depth == 0f ? -2f : -depth;
                Color coat = ThermalCoat(false, frost * visibility, pink);
                if (coat != Color.Transparent) expected.Add(new Command(texture, coat, tagged));
            }
            if (heat > 1f / 255f)
            {
                float[] tagged = (float[])geometry.Clone(); tagged[12] = -3f - depth;
                Color coat = ThermalCoat(true, heat * visibility, pink);
                if (coat != Color.Transparent) expected.Add(new Command(texture, coat, tagged));
            }
            // The rework leaves the psychic coat off where frost or heat coats the sprite.
            if (psychic > 1f / 255f && frost <= 1f / 255f && heat <= 1f / 255f)
            {
                float[] tagged = (float[])geometry.Clone(); tagged[12] = -5f - depth;
                Color coat = Color.White * (psychic * visibility);
                if (coat != Color.Transparent) expected.Add(new Command(texture, coat, tagged));
            }
        }
        object[] args = { original, batch, texture, geometry[0], geometry[1], geometry[2], geometry[3],
            geometry[4], geometry[5], geometry[6], geometry[7], color, geometry[8], geometry[9],
            geometry[10], geometry[11], depth, (byte)3 };
        push.Invoke(null, args);
    }

    private static void CheckCommands(string label)
    {
        Check(actual.Count == expected.Count, label + " retains every native command and expected coating");
        bool exact = true;
        for (int i = 0; i < expected.Count; i++)
        {
            Command a = actual[i], e = expected[i];
            exact &= ReferenceEquals(a.Texture, e.Texture) && a.Color.PackedValue == e.Color.PackedValue;
            for (int j = 0; j < e.Geometry.Length; j++)
                exact &= BitConverter.SingleToInt32Bits(a.Geometry[j]) == BitConverter.SingleToInt32Bits(e.Geometry[j]);
        }
        Check(exact, label + " preserves exact geometry, RGBA, depth tags and command order across the cutoff");
    }

    internal static void Run(bool baselineColdCutoff = false)
    {
        checks = 0;
        var renderer = new IceObjectSpriteRenderer();
        var batch = Fake<SpriteBatch>(); var texture = Fake<Texture2D>(); var effect = Fake<Effect>();
        SpriteBatch oldBatch = GameMain.spriteBatch; TileBatch oldTileBatch = GameMain.tileBatch;
        bool oldServer = GameMain.dedServ;
        MethodInfo flush = typeof(SpriteBatch).GetMethod("FlushBatch", All);
        MethodInfo configure = Renderer.GetMethod("ConfigureShader", All);
        Action<SpriteBatch> recordFlush = RecordFlush, configureWithoutGpu = ConfigureWithoutGpu;
        HookEndpointManager.Add(flush, recordFlush); HookEndpointManager.Add(configure, configureWithoutGpu);
        // The checks below cover the original coat limits; CheckCoatEverything turns DEBUG on.
        bool debug = Debug(false);
        try
        {
            GameMain.dedServ = false; GameMain.spriteBatch = batch;
            renderer.Load(); SetStatic("shader", effect);
            MethodInfo push = Renderer.GetMethod("Push", All);
            Delegate original = Delegate.CreateDelegate(Renderer.GetNestedType("PushDelegate", All),
                typeof(HeatCoatingRuntimeTests).GetMethod("RecordPush", All));
            Reset(batch);
            if (baselineColdCutoff)
            {
                for (int i = 0; i < 9001; i++) Submit(push, original, batch, texture, i, .6f, 0f);
                Console.WriteLine($"Cold cutoff diagnostic: native=9001, expectedFrost=9001, actualFrost={actual.Count(command => command.Geometry[12] < 0f)}, "
                    + $"capSkips={Static("capHits")}, flushes={flushBoundaries.Count}.");
                CheckCommands("9,001 chilled commands without heat");
                return;
            }
            for (int i = 0; i < 9001; i++) Submit(push, original, batch, texture, i, 0f, .7f);
            CheckCommands("9,001 heated platform commands");
            Check(flushedCoats.SequenceEqual(new[] { 4096, 4096 }) && (int)Get(State(batch), "Count") == 809,
                "each rollover drains at the existing 4096 quota and keeps the final 809 coats");
            Check((int)Static("foregroundHeatRollovers") == 2 && (int)Static("capHits") == 0,
                "successful heat continuations are reported as rollovers without cap skips");
            Check(flushBoundaries.SequenceEqual(new[] { 8193, 16385 }),
                "each boundary native sprite is submitted before flushing and its matching coat follows");
            Check(flushEffects.All(item => ReferenceEquals(item, effect)) && configurations == 2
                && Get(batch, "customEffect") == null && (bool)Get(batch, "beginCalled")
                && (SpriteSortMode)Get(batch, "sortMode") == SpriteSortMode.Deferred
                && ReferenceEquals(Get(batch, "blendState"), BlendState.AlphaBlend)
                && (Matrix)Get(batch, "transformMatrix") == Matrix.Identity
                && ReferenceEquals(Get(batch, "samplerState"), SamplerState.PointClamp)
                && ReferenceEquals(Get(batch, "rasterizerState"), RasterizerState.CullNone),
                "rollovers apply the coating shader and preserve the open batch configuration");

            Reset(batch);
            Submit(push, original, batch, texture, 0, 0f, .7f);
            for (int i = 1; i <= 4501; i++) Submit(push, original, batch, texture, i, .6f, .7f);
            CheckCommands("mixed frost and heat across an odd shared quota");
            Check(flushedCoats.SequenceEqual(new[] { 4096, 4096 }) && (int)Get(State(batch), "Count") == 811,
                "mixed materials share bounded batches without losing the heat coat when frost fills the last slot");

            Reset(batch);
            Set(State(batch), "Count", 4096);
            Submit(push, original, batch, texture, 0, .6f, 0f);
            CheckCommands("frost-only saturation");
            Check(flushBoundaries.Count == 1 && (int)Get(State(batch), "Count") == 1
                && (int)Static("foregroundFrostRollovers") == 1 && (int)Static("foregroundHeatRollovers") == 0,
                "frost-only scenes continue through a bounded flush and report a frost rollover");

            CheckTemperatureTransitions(push, original, batch, texture);

            CheckGuards(push, original, batch, texture, effect);
            CheckFlushFailure(push, original, batch, texture, effect);
            CheckCoatEverything(push, original, batch, texture);
            CheckWorldReload(renderer);
            Console.WriteLine($"Completed {checks} heat coating rollover, geometry, guard and lifecycle checks (GPU submission mocked).");
        }
        finally
        {
            Debug(debug);
            throwOnFlush = false;
            renderer.Unload(); HookEndpointManager.Remove(configure, configureWithoutGpu); HookEndpointManager.Remove(flush, recordFlush);
            GameMain.spriteBatch = oldBatch; GameMain.tileBatch = oldTileBatch; GameMain.dedServ = oldServer;
            actual.Clear(); expected.Clear(); flushBoundaries.Clear(); flushedCoats.Clear(); flushEffects.Clear();
        }
    }

    private static void CheckTemperatureTransitions(MethodInfo push, Delegate original, SpriteBatch batch, Texture2D texture)
    {
        const float cutoff = 1f / 255f;
        var stages = new (string Name, float Heat, Color? Native)[] {
            ("heated", 1f, null), ("cooling", .02f, null),
            ("next float above heat cutoff", MathF.BitIncrement(cutoff), null),
            ("exact heat cutoff", cutoff, null), ("next float below heat cutoff", MathF.BitDecrement(cutoff), null),
            ("fully chilled", 0f, null), ("heat restored", 1f, null),
            ("heat quantizes transparent on dim native artwork", .02f, new Color(32, 16, 8, 16)) };
        Color[] firstFrost = null;
        foreach (var stage in stages)
        {
            Reset(batch);
            for (int i = 0; i < 9001; i++)
                Submit(push, original, batch, texture, i, .6f, stage.Heat, nativeColor: stage.Native);
            CheckCommands("thermal transition: " + stage.Name);
            Command[] frost = actual.Where(command => command.Geometry[12] < 0f && command.Geometry[12] > -3f).ToArray();
            Check(frost.Length == 9001 && (int)Static("capHits") == 0,
                stage.Name + " retains all 9,001 frost coats without a capacity seam");
            if (stage.Native == null)
            {
                Color[] colors = frost.Select(command => command.Color).ToArray();
                firstFrost ??= colors;
                Check(colors.SequenceEqual(firstFrost), stage.Name + " leaves every frost RGBA unchanged as heat fades or returns");
            }
            else
            {
                Check(actual.All(command => command.Geometry[12] > -3f),
                    "dim native artwork emits no transparent heat command while retaining visible frost");
            }
            int coats = expected.Count - 9001;
            int rolls = (coats - 1) / 4096;
            Check(flushedCoats.Count == rolls && flushedCoats.All(count => count == 4096)
                && (int)Get(State(batch), "Count") == coats - rolls * 4096,
                stage.Name + " retains the same 4096-coat queue bound");
            bool hasHeat = stage.Heat > cutoff;
            Check((int)Static("foregroundHeatRollovers") == (hasHeat ? rolls : 0)
                && (int)Static("foregroundFrostRollovers") == (hasHeat ? 0 : rolls),
                stage.Name + " reports rollovers using the heat eligibility threshold");
        }
    }

    private static void CheckGuards(MethodInfo push, Delegate original, SpriteBatch batch, Texture2D texture, Effect effect)
    {
        foreach (var guard in new (string Field, object Value)[] {
            ("blendState", BlendState.Additive), ("depthStencilState", DepthStencilState.Default),
            ("sortMode", SpriteSortMode.Texture), ("customEffect", effect),
            ("transformMatrix", Matrix.CreateTranslation(0, 0, 1)) })
        {
            Reset(batch); Set(State(batch), "Count", 4096); Set(batch, guard.Field, guard.Value);
            Submit(push, original, batch, texture, 0, 0f, .7f, false);
            CheckCommands("unsupported " + guard.Field);
            Check(flushBoundaries.Count == 0 && (int)Get(State(batch), "Count") == 4096,
                "unsupported " + guard.Field + " never forces a flush");
        }
        Reset(batch); Set(State(batch), "Count", 4096); Set(State(batch), "NegativeOriginal", true);
        Submit(push, original, batch, texture, 0, 0f, .7f, false);
        CheckCommands("negative original guard");
        Check(flushBoundaries.Count == 0, "negative original batch never rolls over");

        Reset(batch); Set(State(batch), "Count", 4096);
        Submit(push, original, batch, texture, 0, 0f, .7f, false, true);
        CheckCommands("wall callback saturation");
        Check(flushBoundaries.Count == 0, "wall callbacks retain their original cap and ordering boundary");

        Reset(batch); Set(State(batch), "Count", 4096);
        var pending = (IList)Static("pendingWalls");
        pending.Add(Activator.CreateInstance(Renderer.GetNestedType("WallCommand", All)));
        SetStatic("wallOwner", batch);
        Submit(push, original, batch, texture, 0, 0f, .7f, false);
        CheckCommands("pending native walls");
        Check(flushBoundaries.Count == 0 && pending.Count == 1 && ReferenceEquals(Static("wallOwner"), batch),
            "foreground saturation neither flushes nor drops still-pending wall coats");

        Reset(batch); Set(State(batch), "Count", 4096);
        GameMain.tileBatch = Fake<TileBatch>();
        object oldEmpty = Static("getTileBatchIsEmpty");
        try
        {
            Submit(push, original, batch, texture, 0, 0f, .7f, false);
            CheckCommands("uninitialized native tile batch");
            Check(flushBoundaries.Count == 0, "uninitialized native batch fails closed without dereferencing missing buffers");
            actual.Clear(); expected.Clear();
            SetStatic("getTileBatchIsEmpty", (Func<TileBatch, bool>)(_ => false));
            Submit(push, original, batch, texture, 0, 0f, .7f, false);
            CheckCommands("undrained native tile batch");
            Check(flushBoundaries.Count == 0, "undrained native geometry is never flushed early");
            actual.Clear(); expected.Clear();
            SetStatic("getTileBatchIsEmpty", (Func<TileBatch, bool>)(_ => true));
            Submit(push, original, batch, texture, 1, 0f, .7f);
            CheckCommands("drained native tile batch");
            Check(flushBoundaries.Count == 1 && (int)Get(State(batch), "Count") == 1,
                "completed native geometry permits a bounded foreground continuation");
        }
        finally { SetStatic("getTileBatchIsEmpty", oldEmpty); GameMain.tileBatch = null; }

        Reset(batch); Set(State(batch), "Count", 4096);
        object oldFlush = Static("flushBatch");
        try
        {
            SetStatic("flushBatch", null);
            Submit(push, original, batch, texture, 0, 0f, .7f, false);
            CheckCommands("unavailable managed flush endpoint");
            Check(flushBoundaries.Count == 0 && (int)Get(State(batch), "Count") == 4096,
                "missing flush endpoint cannot pretend to reset the coating quota");
            actual.Clear(); expected.Clear();
            int attempts = 0;
            SetStatic("flushBatch", (Action<SpriteBatch>)(_ => attempts++));
            Submit(push, original, batch, texture, 1, 0f, .7f, false);
            CheckCommands("flush endpoint that leaves the queue full");
            Check(attempts == 1 && (int)Get(State(batch), "Count") == 4096
                && (int)Static("foregroundHeatRollovers") == 0,
                "a flush that fails to drain cannot overfill the queue or report a successful rollover");
        }
        finally { SetStatic("flushBatch", oldFlush); }
    }

    private static void CheckFlushFailure(MethodInfo push, Delegate original, SpriteBatch batch, Texture2D texture, Effect effect)
    {
        Reset(batch); Set(State(batch), "Count", 4096); throwOnFlush = true;
        bool threw = false;
        try { Submit(push, original, batch, texture, 0, 0f, .7f); }
        catch (Exception exception) when (exception.GetBaseException().Message == "fixture rollover failure") { threw = true; }
        finally { throwOnFlush = false; }
        Check(threw && flushBoundaries.Count == 1 && ReferenceEquals(flushEffects[0], effect)
            && actual.Count == 1 && Get(batch, "customEffect") == null
            && (int)Get(State(batch), "Count") == 0 && (int)Get(State(batch), "WallCount") == 0
            && (int)Get(State(batch), "NativeWallCount") == 0 && !(bool)Get(State(batch), "NegativeOriginal"),
            "throwing rollover propagates once, restores the effect, resets counts and does not replay commands");
        actual.Clear(); expected.Clear();
        Submit(push, original, batch, texture, 1, 0f, .7f);
        CheckCommands("first submission after a throwing flush");
    }

    // DEBUG (IceObjectSpriteRenderer.CoatEverything): no coat limit per pass, so
    // nothing cuts the coats off partway across the screen, and a sprite frost or
    // heat coats gets no psychic coat on top.
    private static void CheckCoatEverything(MethodInfo push, Delegate original, SpriteBatch batch, Texture2D texture)
    {
        Debug(true);
        bool buttonWas = Button(false);
        try
        {
            Reset(batch);
            for (int i = 0; i < 9001; i++) Submit(push, original, batch, texture, i, 0f, .7f);
            CheckCommands("DEBUG: 9,001 heated commands");
            Check(flushBoundaries.Count == 0 && (int)Get(State(batch), "Count") == 9001 && (int)Static("capHits") == 0,
                "DEBUG: every heated sprite is coated with no limit and no forced flush");
            Reset(batch); Set(State(batch), "Count", 4096); Set(State(batch), "WallCount", 1024);
            Submit(push, original, batch, texture, 0, .6f, 0f, true, true);
            CheckCommands("DEBUG: wall past the original limits");
            Check(flushBoundaries.Count == 0 && (int)Static("capHits") == 0, "DEBUG: a wall past 1,024 coats is still coated");
            Reset(batch);
            Submit(push, original, batch, texture, 0, 0f, .7f, psychic: .8f);
            Submit(push, original, batch, texture, 1, .6f, 0f, psychic: .8f);
            Submit(push, original, batch, texture, 2, 0f, 0f, psychic: .8f);
            CheckCommands("DEBUG: psychic beside frost and heat");
            Check(actual.Count(command => command.Geometry[12] <= -5f) == 1,
                "DEBUG: frost and heat take over a psychic sprite, which keeps its psychic coat only where neither is");

            // The second round: the frost or heat coat stays whole and carries the
            // slight pink itself (2026-11-20), instead of a dimmed coat and no pink,
            // or a second, psychic coat over it.
            Button(true);
            object[] mix = { 5, 5, .6f, .7f, .8f, 0f };
            Renderer.GetMethod("MixCoats", All).Invoke(null, mix);
            float pink = (float)mix[5];
            Check((float)mix[2] == .6f && (float)mix[3] == .7f && (float)mix[4] == 0f && Math.Abs(pink - .8f * .35f) < 1e-6f,
                "second round: frost and heat keep their strength under psychic, which becomes their pink turn and no coat of its own");
            Reset(batch);
            Submit(push, original, batch, texture, 0, 0f, .7f, pink: pink);
            Submit(push, original, batch, texture, 1, .6f, 0f, pink: pink);
            Submit(push, original, batch, texture, 2, 0f, 0f, psychic: .8f);
            CheckCommands("second round: psychic over frost and heat");
            Check(actual.Count(command => command.Geometry[12] <= -5f) == 1, "second round: only the sprite neither frost nor heat coats gets a psychic coat");
            Color heatCoat = ThermalCoat(true, .7f, pink), frostCoat = ThermalCoat(false, .6f, pink);
            Check(heatCoat.R == heatCoat.A && heatCoat.G == heatCoat.A && Math.Abs(1f - heatCoat.B / (float)heatCoat.A - pink) < .01f
                && ThermalCoat(true, .7f, 0f) == Color.White * .7f,
                "second round: a heat coat carries its pink turn as blue below alpha, and is plain white without one");
            Check(frostCoat.A == (Color.White * .6f).A && frostCoat.G < frostCoat.R && frostCoat.B < frostCoat.R,
                "second round: a frost coat is tinted pink");
        }
        finally { Button(buttonWas); Debug(false); }
    }

    private static void CheckWorldReload(IceObjectSpriteRenderer renderer)
    {
        string[] fields = { "nextDiagnosticTick", "coatedSprites", "heatSprites", "wallSprites", "supportedFlushes",
            "unsupportedSprites", "negativeFlushes", "capHits", "wallPasses", "wallCells", "wallMatches",
            "nativeWallCommands", "matchedWallCommands", "queuedWallCoats", "wallEndCalls", "wallEndPending",
            "wallAfterEndPending", "ownerWallRecoveries", "ownerWallDrops", "foregroundHeatRollovers", "foregroundFrostRollovers" };
        foreach (string field in fields) SetStatic(field, 100000);
        renderer.OnWorldUnload();
        Check(fields.All(field => (int)Static(field) == 0), "world exit resets diagnostic clock and all coating interval counters");
        foreach (string field in fields) SetStatic(field, 100000);
        renderer.OnWorldLoad();
        Check(fields.All(field => (int)Static(field) == 0), "world reentry restarts diagnostics without waiting for the previous world's clock");
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        object previous = clock.GetValue(null);
        try
        {
            clock.SetValue(null, 1u); renderer.PostUpdateEverything();
            Check((int)Static("nextDiagnosticTick") == 301, "first new-world update schedules its own diagnostic interval");
        }
        finally { clock.SetValue(null, previous); }
    }
}
