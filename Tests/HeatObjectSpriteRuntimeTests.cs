using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.Graphics;

// Calls the compiled coating handlers with captured native commands. Existing
// frost suites cover endpoint ownership/lifecycle. This adds mixed-material
// geometry, eligibility and shared-budget checks without claiming GPU output.
internal static class HeatObjectSpriteRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Renderer = typeof(IceObjectSpriteRenderer);
    private static readonly List<(Texture2D Texture, Color Color, float[] Geometry)> commands = new();
    private static int passed, nativeWalls;

    private static T Fake<T>() where T : class
    {
        var value = (T)FormatterServices.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(value);
        return value;
    }
    private static object Get(object target, string field) => target.GetType().GetField(field, Hidden).GetValue(target);
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, Hidden).SetValue(target, value);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: heat object coating: " + message);
        passed++;
    }
    private static void RecordPush(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
        float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
        => commands.Add((texture, color, new[] { sx, sy, sw, sh, dx, dy, dw, dh, ox, oy, sin, cos, depth, effects }));
    private static void RecordWall(TileBatch self, Texture2D texture, Vector4 destination, Rectangle? source,
        VertexColors colors, float rotation, Vector2 origin, SpriteEffects effects, float depth) => nativeWalls++;
    private static void Defaults(SpriteBatch batch)
    {
        Set(batch, "sortMode", SpriteSortMode.Deferred);
        Set(batch, "blendState", BlendState.AlphaBlend);
        Set(batch, "depthStencilState", DepthStencilState.None);
        Set(batch, "customEffect", null);
        Set(batch, "transformMatrix", Matrix.Identity);
    }
    private static void Context(SpriteBatch batch, float frost, float heat, bool wall = false)
    {
        object value = Activator.CreateInstance(Renderer.GetNestedType("Context", Hidden));
        Set(value, "Batch", batch); Set(value, "Opacity", frost);
        Set(value, "HeatOpacity", heat); Set(value, "IsWall", wall);
        Renderer.GetField("context", Hidden).SetValue(null, value);
    }
    private static object State(SpriteBatch batch)
    {
        object table = Renderer.GetField("batches", Hidden).GetValue(null);
        object[] args = { batch, null };
        if ((bool)table.GetType().GetMethod("TryGetValue").Invoke(table, args)) return args[1];
        object state = Activator.CreateInstance(Renderer.GetNestedType("BatchState", Hidden), true);
        table.GetType().GetMethod("Add").Invoke(table, new[] { (object)batch, state });
        return state;
    }
    private static void Reset(SpriteBatch batch)
    {
        object state = State(batch);
        Set(state, "Count", 0); Set(state, "WallCount", 0); Set(state, "NativeWallCount", 0);
        Set(state, "NegativeOriginal", false);
        Renderer.GetMethod("ClearPendingWalls", Hidden).Invoke(null, null);
        commands.Clear(); nativeWalls = 0; Defaults(batch);
    }

    // The psychic material on the shared coating path: its own depth tag, its
    // own wall allowance, and no change to what frost and heat receive.
    private static void PsychicCoatRules(SpriteBatch batch, Action submit, Action nativeWall, object[] args, IList pending)
    {
        void Psychic(float frost, float heat, float psychic, bool wall = false)
        {
            Context(batch, frost, heat, wall);
            FieldInfo field = Renderer.GetField("context", Hidden);
            object value = field.GetValue(null);
            Set(value, "PsychicOpacity", psychic);
            field.SetValue(null, value);
        }
        var encode = Renderer.GetMethod("EncodePsychicDepth", Hidden).CreateDelegate<Func<float, float>>();
        foreach (float depth in new[] { 0f, float.Epsilon, .0001f, .4f, .6f, 1f })
            Check(encode(depth) <= -5f && encode(depth) >= -6f && Math.Abs((-encode(depth) - 5f) - depth) < .000001f,
                "psychic depth decodes inside native range, clear of the frost and heat tags: " + depth);
        args[11] = new Color(100, 80, 60, 201);
        Reset(batch); Psychic(0f, 0f, .76f); submit();
        Check(commands.Count == 2 && commands[0].Color == (Color)args[11] && commands[1].Geometry[12] == encode(.4f)
            && commands[1].Color == Color.White * (.76f * (201f / 255f)),
            "psychic adds one coating with its own tag and the native command's visibility");
        bool shape = ReferenceEquals(commands[0].Texture, commands[1].Texture);
        for (int i = 0; i < commands[0].Geometry.Length; i++)
            if (i != 12) shape &= commands[0].Geometry[i] == commands[1].Geometry[i];
        Check(shape, "the psychic coat keeps the native source, destination, rotation, origin and flips");
        Reset(batch); Psychic(.6f, .7f, .76f); submit();
        Check(commands.Count == 4 && commands[1].Geometry[12] == -.4f && commands[2].Geometry[12] == -3.4f && commands[3].Geometry[12] == encode(.4f),
            "fire, ice and psychic on one sprite each get their own coat");
        Reset(batch); Psychic(0f, 0f, 0f); submit();
        Check(commands.Count == 1, "no psychic strength adds nothing");
        args[11] = Color.White;
        Reset(batch); Psychic(0f, 0f, .58f, true); nativeWall();
        Check(nativeWalls == 1 && pending.Count == 1 && (bool)Get(pending[0], "Psychic") && !(bool)Get(pending[0], "Heat")
            && (Vector4)Get(pending[0], "Destination") == new Vector4(21.25f, 37.75f, 32f, 48f)
            && (Rectangle)Get(pending[0], "Source") == new Rectangle(16, 24, 16, 24)
            && (float)Get(pending[0], "Depth") == .4f,
            "a native wall queues one psychic coat with the wall's exact geometry");
        Reset(batch); Psychic(0f, 0f, .58f, true);
        for (int i = 0; i < 2000; i++) nativeWall();
        Check(pending.Count == 2000 && (int)Get(State(batch), "WallCount") == 0 && (int)Get(State(batch), "NativeWallCount") == 0,
            "psychic walls pass the 1024 frost and heat wall limit and use none of their allowance");
        Psychic(.6f, 0f, 0f, true); nativeWall();
        Check(pending.Count == 2001 && (int)Get(State(batch), "WallCount") == 1,
            "frost still queues after 2000 psychic walls");
        int cap = (int)Renderer.GetField("MaximumPsychicWallCoatings", Hidden).GetRawConstantValue();
        Reset(batch); Psychic(0f, 0f, .58f, true);
        Renderer.GetField("psychicPendingWalls", Hidden).SetValue(null, cap); nativeWall();
        Check(pending.Count == 0, "psychic walls keep their own upper bound");
        Reset(batch);
        Set(batch, "blendState", BlendState.Additive); Psychic(0f, 0f, .58f, true); nativeWall();
        Check(pending.Count == 0, "an unsupported wall pass coats nothing");
        Reset(batch); Psychic(0f, 0f, .58f, true); nativeWall();
        Check(pending.Count == 1, "the next wall pass checks the batch state again");
        Reset(batch);
    }

    public static void Run()
    {
        passed = 0;
        var renderer = new IceObjectSpriteRenderer();
        var batch = Fake<SpriteBatch>(); var backing = Fake<SpriteBatch>();
        var tileBatch = Fake<TileBatch>(); var texture = Fake<Texture2D>(); var effect = Fake<Effect>();
        SpriteBatch oldBatch = Main.spriteBatch;
        TileBatch oldTileBatch = Main.tileBatch;
        bool oldServer = Main.dedServ;
        var push = Renderer.GetMethod("Push", Hidden);
        Delegate original = Delegate.CreateDelegate(Renderer.GetNestedType("PushDelegate", Hidden),
            typeof(HeatObjectSpriteRuntimeTests).GetMethod("RecordPush", Hidden));
        Delegate wallOriginal = Delegate.CreateDelegate(Renderer.GetNestedType("WallTileDelegate", Hidden),
            typeof(HeatObjectSpriteRuntimeTests).GetMethod("RecordWall", Hidden));
        object[] args = { original, batch, texture, .125f, .25f, .5f, .375f,
            31.25f, 47.75f, 72f, 54f, new Color(100, 80, 60, 201), .25f, .5f, .3f, .9f, .4f, (byte)3 };
        void Submit() => push.Invoke(null, args);
        void NativeWall() => Renderer.GetMethod("WallTile", Hidden).Invoke(null, new object[] {
            wallOriginal, tileBatch, texture, new Vector4(21.25f, 37.75f, 32f, 48f), new Rectangle(16, 24, 16, 24),
            new VertexColors(Color.White), .3f, new Vector2(3.5f, 5.25f), SpriteEffects.FlipHorizontally, .4f });
        try
        {
            Main.dedServ = false; Main.spriteBatch = batch; Main.tileBatch = tileBatch;
            Defaults(batch); Defaults(backing);
            Set(tileBatch, "_spriteBatch", backing);
            Set(texture, "<Width>k__BackingField", 128); Set(texture, "<Height>k__BackingField", 128);
            renderer.Load(); Renderer.GetField("shader", Hidden).SetValue(null, effect);
            Reset(batch); Context(batch, 0f, .7f); Submit();
            Check(commands.Count == 2 && commands[0].Color == (Color)args[11], "heat adds exactly one coating and forwards the original color");
            bool shape = ReferenceEquals(commands[0].Texture, commands[1].Texture);
            for (int i = 0; i < commands[0].Geometry.Length; i++)
                if (i != 12) shape &= commands[0].Geometry[i] == commands[1].Geometry[i];
            Check(shape && commands[1].Geometry[12] == -3.4f, "heat preserves native source, destination, rotation, origin and flips with its own depth tag");
            Check(commands[1].Color == Color.White * (.7f * (201f / 255f)), "cached heat opacity retains native command visibility");
            var encode = Renderer.GetMethod("EncodeHeatDepth", Hidden).CreateDelegate<Func<float, float>>();
            foreach (float depth in new[] { 0f, float.Epsilon, .0001f, .4f, .6f, 1f })
                Check(encode(depth) <= -3f && encode(depth) >= -4f && Math.Abs((-encode(depth) - 3f) - depth) < .0000003f,
                    "heat depth decodes inside native range within float arithmetic precision: " + depth);

            Reset(batch); Context(batch, .6f, .7f); Submit();
            Check(commands.Count == 3 && commands[1].Geometry[12] == -.4f && commands[2].Geometry[12] == -3.4f,
                "mixed temperatures keep the unchanged frost tag and separate heat tag");
            Reset(batch); Context(null, 0f, .7f); Submit();
            Check(commands.Count == 1, "out-of-scope sprite batch remains unchanged");
            Reset(batch); Context(batch, 0f, 0f); Submit();
            Check(commands.Count == 1, "unaffected artwork submits no coating");
            Reset(batch); Context(batch, 0f, .7f); args[11] = Color.Transparent; Submit();
            Check(commands.Count == 1, "transparent artwork commands remain uncoated");
            args[11] = new Color(100, 80, 60, 0); Reset(batch); Submit();
            Check(commands.Count == 2 && commands[1].Color == Color.White * (.7f * (100f / 255f)),
                "visible zero-alpha command emission remains eligible");
            args[11] = Color.White;
            foreach (var guard in new (string Field, object Value)[] {
                ("blendState", BlendState.Additive), ("depthStencilState", DepthStencilState.Default),
                ("sortMode", SpriteSortMode.Texture), ("customEffect", effect),
                ("transformMatrix", Matrix.CreateTranslation(0, 0, 1)) })
            {
                Reset(batch); Context(batch, .6f, .7f); Set(batch, guard.Field, guard.Value); Submit();
                Check(commands.Count == 1, "mixed coatings retain unsupported-batch guard: " + guard.Field);
            }
            Reset(batch); Context(batch, .6f, .7f); Set(State(batch), "Count", 4095); Submit();
            Check(commands.Count == 2 && (int)Get(State(batch), "Count") == 4096,
                "both materials share the 4096 limit while the native tile batch remains uninitialized");
            Reset(batch); Context(batch, .6f, .7f, true); Set(State(batch), "WallCount", 1023); Submit();
            Check(commands.Count == 2 && (int)Get(State(batch), "WallCount") == 1024,
                "wall callback materials share the 1024 wall limit");
            Reset(batch); Context(batch, .6f, .7f); Set(State(batch), "NegativeOriginal", true); Submit();
            Check(commands.Count == 1, "existing negative original guard skips both materials");

            Reset(batch); Context(batch, .6f, .7f, true); NativeWall();
            var pending = (IList)Renderer.GetField("pendingWalls", Hidden).GetValue(null);
            Check(nativeWalls == 1 && pending.Count == 2 && !(bool)Get(pending[0], "Heat") && (bool)Get(pending[1], "Heat"),
                "native walls queue one original and distinct frost/heat coatings");
            Check((Vector4)Get(pending[1], "Destination") == new Vector4(21.25f, 37.75f, 32f, 48f)
                && (Rectangle)Get(pending[1], "Source") == new Rectangle(16, 24, 16, 24)
                && (float)Get(pending[1], "Depth") == .4f && (Vector2)Get(pending[1], "Origin") == new Vector2(3.5f, 5.25f)
                && (SpriteEffects)Get(pending[1], "Effects") == SpriteEffects.FlipHorizontally,
                "queued heat walls retain exact native source, destination, depth, origin and flips");
            Reset(batch); Context(batch, .6f, .7f, true); Set(State(batch), "WallCount", 1023); NativeWall();
            Check(nativeWalls == 1 && pending.Count == 1 && (int)Get(State(batch), "WallCount") == 1024,
                "native wall materials share the existing wall cap");
            Reset(batch); Context(batch, .6f, .7f, true); Set(State(batch), "Count", 4095); NativeWall();
            Check(nativeWalls == 1 && pending.Count == 1 && (int)Get(State(batch), "NativeWallCount") == 1,
                "native wall materials reserve from the same foreground coating allowance");
            PsychicCoatRules(batch, Submit, NativeWall, args, pending);
            Console.WriteLine($"Completed {passed} heat sprite/wall submission and shared-budget checks (GPU drawing not exercised).");
        }
        finally
        {
            renderer.Unload(); commands.Clear();
            Main.spriteBatch = oldBatch; Main.tileBatch = oldTileBatch; Main.dedServ = oldServer;
        }
    }
}
