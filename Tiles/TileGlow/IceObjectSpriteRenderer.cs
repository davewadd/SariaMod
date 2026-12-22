using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.TileGlow
{
    // Coat the native sprite silhouette, not its sixteen-pixel tile rectangle.
    // Original commands and callbacks remain intact. The second command shares
    // their exact geometry and batch, but the shader supplies ice or ember pigment.
    public sealed partial class IceObjectSpriteRenderer : ModSystem
    {
        private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        internal const int MaximumCoatingsPerFlush = 4096;
        internal const int MaximumWallCoatingsPerFlush = 1024;
        // A barrier covers far more walls than a frost or heat patch. Psychic wall
        // coats have their own bound, about a full 1080p screen of wall cells,
        // and do not use the frost and heat allowances.
        internal const int MaximumPsychicWallCoatings = 12288;
        // DEBUG (the user, 2026-11-07): every visible wall and object gets its frost
        // or heat coat. The 1,024 wall limit cut the coats off at a column that moved
        // with the zoom, because Terraria draws walls one column at a time. Where frost
        // or heat coats a sprite, the psychic coat is left off (they take over), so
        // psychic no longer uses up the thermal coats' room either.
        private static bool CoatEverything => Diagnostics.ThermalRework.Enabled;
        // DEBUG (the user, 2026-11-19): a crate, tree or other object that heat or
        // frost coats lost that coat under psychic: the coat was dimmed to 40% and
        // the psychic coat left off, so it looked put out. The heat or frost coat
        // now stays at full strength with the slight pink turn the terrain gets.
        // 2026-11-20: the pink is carried by that one coat (ThermalCoat) instead of
        // a second, psychic coat over it, which doubled the coats under psychic.
        private static bool PinkOverThermal => Diagnostics.ThermalRework.Second;

        // Frost and heat unchanged and the psychic turned into their pink, or the
        // earlier dimming with DEBUG off.
        private static void MixCoats(int x, int y, ref float frost, ref float heat, ref float psychic, out float pink)
        {
            pink = 0f;
            if (frost <= 0f && heat <= 0f) return;
            if (PinkOverThermal)
            {
                pink = Math.Clamp(psychic * PsychicFieldTileVisuals.ThermalPinkTurn, 0f, 1f);
                psychic = 0f;
                return;
            }
            float dim = PsychicFieldTileVisuals.ThermalOpacity(x, y);
            frost *= dim; heat *= dim;
        }

        // A frost or heat coat of this strength, turned pink by that much. Frost is
        // tinted as the frost terrain is (FrostTint). Heat cannot be: its pink
        // raises green and blue, so the shader takes the turn from how far blue
        // falls below alpha (Effects/IceObjectFrost.fx); at no turn they are equal.
        internal static Color ThermalCoat(bool heat, float strength, float pink)
        {
            Color coat = Color.White * strength;
            if (pink <= 0f) return coat;
            if (heat) { coat.B = (byte)Math.Round(coat.A * (1f - pink)); return coat; }
            return TileMaterialColorMath.Scale(Color.Lerp(Color.White, PsychicFieldTileVisuals.FrostPink, Math.Min(1f, pink * 1.4f)), strength);
        }
        private static int CoatingsPerFlush => CoatEverything ? int.MaxValue : MaximumCoatingsPerFlush;
        private static int WallCoatingsPerFlush => CoatEverything ? int.MaxValue : MaximumWallCoatingsPerFlush;
        private readonly List<(MethodInfo Target, Delegate Handler)> hooks = new();
        private static Func<SpriteBatch, BlendState> getBlendState;
        private static Func<SpriteBatch, SpriteSortMode> getSortMode;
        private static Func<SpriteBatch, DepthStencilState> getDepthState;
        private static Func<SpriteBatch, Effect> getEffect;
        private static Action<SpriteBatch, Effect> setEffect;
        private static Func<SpriteBatch, Matrix> getTransform;
        private static Func<SpriteBatch, SamplerState> getSamplerState;
        private static Func<SpriteBatch, RasterizerState> getRasterizerState;
        private static Func<TileBatch, SpriteBatch> getTileBatchSpriteBatch;
        private static Func<TileBatch, bool> getTileBatchIsEmpty;
        private static Action<SpriteBatch> flushBatch;
        private static ConditionalWeakTable<SpriteBatch, BatchState> batches = new();
        private static Effect shader;
        private static SpriteBatch wallBatch, wallOwner;
        private static Matrix wallTransform;
        private static SamplerState wallSampler;
        private static RasterizerState wallRasterizer;
        private static readonly List<WallCommand> pendingWalls = new(MaximumWallCoatingsPerFlush);

        private struct WallCommand
        {
            public Texture2D Texture;
            public Vector4 Destination;
            public Rectangle Source;
            public Color Color;
            public float Rotation, Depth;
            public Vector2 Origin;
            public SpriteEffects Effects;
            public bool Heat, Psychic;
        }
        private static int psychicPendingWalls, psychicSprites;
        private static bool psychicWallPassChecked, psychicWallPassValid;
        private static SpriteBatch psychicWallPassNative;
        private static BatchState psychicWallPassState;
        private static TileBatch psychicWallQuads;
        private static int coatedSprites, heatSprites, wallSprites, supportedFlushes, unsupportedSprites, negativeFlushes, capHits, nextDiagnosticTick;
        private static int wallPasses, wallCells, wallMatches, nativeWallCommands;
        private static int matchedWallCommands, queuedWallCoats, wallEndCalls, wallEndPending, wallAfterEndPending;
        private static int ownerWallRecoveries, ownerWallDrops;
        private static int foregroundHeatRollovers;
        private static int foregroundFrostRollovers;

        private sealed class BatchState
        {
            public int Count;
            public int WallCount;
            public int NativeWallCount;
            public bool NegativeOriginal;
        }

        private struct Context
        {
            public SpriteBatch Batch;
            public bool QueryCoordinates;
            public bool IsWall;
            public float Opacity;
            public float HeatOpacity;
            public float PsychicOpacity;
            // DEBUG: how far the frost or heat coat turns pink (MixCoats).
            public float Pink;
        }
        [ThreadStatic] private static Context context;

        private delegate void PushDelegate(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
            float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);
        private delegate void PushHook(PushDelegate orig, SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
            float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);
        private delegate void SingleDelegate(TileDrawing self, TileDrawInfo data, bool solid, int waterStyle,
            Vector2 screenPosition, Vector2 screenOffset, int x, int y);
        private delegate void SingleHook(SingleDelegate orig, TileDrawing self, TileDrawInfo data, bool solid, int waterStyle,
            Vector2 screenPosition, Vector2 screenOffset, int x, int y);
        private delegate void WallTileDelegate(TileBatch self, Texture2D texture, Vector4 destination, Rectangle? source,
            VertexColors colors, float rotation, Vector2 origin, SpriteEffects effects, float depth);
        private delegate void WallTileHook(WallTileDelegate orig, TileBatch self, Texture2D texture, Vector4 destination, Rectangle? source,
            VertexColors colors, float rotation, Vector2 origin, SpriteEffects effects, float depth);

        public override void Load()
        {
            if (Main.dedServ || hooks.Count != 0) return;
            try
            {
                getBlendState = Getter<BlendState>("blendState");
                getSortMode = Getter<SpriteSortMode>("sortMode");
                getDepthState = Getter<DepthStencilState>("depthStencilState");
                getEffect = Getter<Effect>("customEffect");
                getTransform = Getter<Matrix>("transformMatrix");
                getSamplerState = Getter<SamplerState>("samplerState");
                getRasterizerState = Getter<RasterizerState>("rasterizerState");
                var tileBatch = Expression.Parameter(typeof(TileBatch));
                getTileBatchSpriteBatch = Expression.Lambda<Func<TileBatch, SpriteBatch>>(
                    Expression.Field(tileBatch, "_spriteBatch"), tileBatch).Compile();
                var groups = Expression.Field(tileBatch, "_batchDrawGroups");
                var zero = Expression.Constant(0);
                var firstGroup = Expression.Property(groups, "Item", zero);
                Expression firstEmpty = Expression.Equal(Expression.Field(firstGroup, "SpriteCount"), zero);
                if (!firstGroup.Type.IsValueType)
                    firstEmpty = Expression.AndAlso(Expression.NotEqual(firstGroup, Expression.Constant(null, firstGroup.Type)), firstEmpty);
                getTileBatchIsEmpty = Expression.Lambda<Func<TileBatch, bool>>(
                    Expression.AndAlso(Expression.Equal(Expression.Field(tileBatch, "_lastBatchDrawGroupIndex"), zero),
                    Expression.AndAlso(Expression.NotEqual(groups, Expression.Constant(null, groups.Type)),
                    Expression.AndAlso(Expression.GreaterThan(Expression.Property(groups, "Count"), zero), firstEmpty))), tileBatch).Compile();
                var batch = Expression.Parameter(typeof(SpriteBatch));
                var effect = Expression.Parameter(typeof(Effect));
                setEffect = Expression.Lambda<Action<SpriteBatch, Effect>>(
                    Expression.Assign(Expression.Field(batch, "customEffect"), effect), batch, effect).Compile();
                flushBatch = Expression.Lambda<Action<SpriteBatch>>(
                    Expression.Call(batch, typeof(SpriteBatch).GetMethod("FlushBatch", Methods)), batch).Compile();
                Add(typeof(SpriteBatch).GetMethod("PushSprite", Methods), (PushHook)Push);
                Add(typeof(SpriteBatch).GetMethod("FlushBatch", Methods), (Action<Action<SpriteBatch>, SpriteBatch>)Flush);
                Add(typeof(TileDrawing).GetMethod("DrawSingleTile", Methods), (SingleHook)Single);
                Add(typeof(TileLoader).GetMethod("PreDraw", Methods), (Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>)Pre);
                Add(typeof(TileLoader).GetMethod("PostDraw", Methods), (Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>)Post);
                Add(typeof(TileLoader).GetMethod("SpecialDraw", Methods), (Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>)Special);
                foreach (string name in new[] { "DrawTrees", "DrawGrass", "DrawMasterTrophies", "DrawTeleportationPylons",
                    "DrawVoidLenses", "DrawMultiTileGrass", "DrawVines", "DrawReverseVines" })
                    Add(typeof(TileDrawing).GetMethod(name, Methods), (Action<Action<TileDrawing>, TileDrawing>)NativeSpecial);
                Add(typeof(Lighting).GetMethod("GetColor", Methods, null, new[] { typeof(int), typeof(int) }, null),
                    (Func<Func<int, int, Color>, int, int, Color>)Light);
                Add(typeof(TileDrawing).GetMethod("GetTileDrawTexture", Methods, null, new[] { typeof(Tile), typeof(int), typeof(int) }, null),
                    (Func<Func<TileDrawing, Tile, int, int, Texture2D>, TileDrawing, Tile, int, int, Texture2D>)Texture);
                Add(typeof(WallDrawing).GetMethod("DrawWalls", Methods), (Action<Action<WallDrawing>, WallDrawing>)NativeWalls);
                Add(typeof(WallLoader).GetMethod("PreDraw", Methods),
                    (Func<Func<int, int, int, SpriteBatch, bool>, int, int, int, SpriteBatch, bool>)WallPre);
                Add(typeof(WallLoader).GetMethod("PostDraw", Methods),
                    (Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch>)WallPost);
                Add(typeof(TileBatch).GetMethod("InternalDraw", Methods), (WallTileHook)WallTile);
                Add(typeof(TileBatch).GetMethod("End", Methods), (Action<Action<TileBatch>, TileBatch>)WallEnd);
            }
            catch { Unload(); throw; }
        }

        public override void PostSetupContent()
        {
            if (Main.dedServ) return;
            LoadWalls();
            shader = ModContent.Request<Effect>("SariaMod/Effects/IceObjectFrost", AssetRequestMode.ImmediateLoad).Value;
        }

        private static Func<SpriteBatch, T> Getter<T>(string name)
        {
            var batch = Expression.Parameter(typeof(SpriteBatch));
            return Expression.Lambda<Func<SpriteBatch, T>>(Expression.Field(batch, name), batch).Compile();
        }

        private void Add(MethodInfo target, Delegate handler)
        {
            if (target == null) throw new MissingMethodException("Native frost drawing endpoint was not found.");
            HookEndpointManager.Add(target, handler);
            hooks.Add((target, handler));
        }

        // Native tile drawing asks for the same tile three times in a row
        // (TileLoader.PreDraw, DrawSingleTile, TileLoader.PostDraw). The thermal
        // maps only change during updates, so PreDraw's answer is reused until
        // that tile's PostDraw. A timing scope per tile cost about as much as
        // the lookup, so the profiler counts lookups instead of timing them.
        private static int reusedX = int.MinValue, reusedY;
        private static uint reusedTick;
        private static float reusedOpacity, reusedHeatOpacity, reusedPsychicOpacity, reusedPink;

        // One lookup per tile: vanilla calls PreDraw, DrawSingleTile and PostDraw
        // for the same tile in a row, so the second and third reuse the first.
        private static Context At(SpriteBatch batch, int x, int y)
        {
            if (!TileGlowManager.HasRetainedTileVisuals && !TileHeatManager.HasHeatCoats
                && !PsychicFieldTileVisuals.HasRetainedVisuals)
                return new Context { Batch = batch };
            return ReusedAt(batch, x, y);
        }

        private static Context ReusedAt(SpriteBatch batch, int x, int y)
        {
            if (x == reusedX && y == reusedY && Main.GameUpdateCount == reusedTick)
                return new Context { Batch = batch, Opacity = reusedOpacity, HeatOpacity = reusedHeatOpacity, PsychicOpacity = reusedPsychicOpacity, Pink = reusedPink };
            Context fresh = FastLookup(batch, x, y);
            reusedX = x; reusedY = y; reusedTick = Main.GameUpdateCount;
            reusedOpacity = fresh.Opacity; reusedHeatOpacity = fresh.HeatOpacity; reusedPsychicOpacity = fresh.PsychicOpacity; reusedPink = fresh.Pink;
            return fresh;
        }

        // Lookup, skipping whichever effects have nothing on screen, plus the
        // psychic coat on anything that is not terrain surface.
        private static Context FastLookup(SpriteBatch batch, int x, int y)
        {
            PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalTileLookups);
            float opacity = 0f, heatOpacity = 0f;
            if (TileGlowManager.HasRetainedTileVisuals) TileGlowManager.TryGetObjectFrost(x, y, out opacity);
            if (TileHeatManager.HasHeatCoats) TileHeatManager.TryGetObjectHeat(x, y, out heatOpacity);
            float psychicOpacity = PsychicFieldTileVisuals.ObjectOpacityAt(x, y);
            MixCoats(x, y, ref opacity, ref heatOpacity, ref psychicOpacity, out float pink);
            return new Context { Batch = batch, Opacity = opacity, HeatOpacity = heatOpacity,
                PsychicOpacity = psychicOpacity, Pink = pink };
        }

        private static void ForgetReusedTile() => reusedX = int.MinValue;

        private static void Single(SingleDelegate orig, TileDrawing self, TileDrawInfo data, bool solid, int waterStyle,
            Vector2 screenPosition, Vector2 screenOffset, int x, int y)
        {
            Context previous = context;
            context = At(Main.spriteBatch, x, y);
            try { orig(self, data, solid, waterStyle, screenPosition, screenOffset, x, y); }
            finally { context = previous; }
        }

        private static bool Pre(Func<int, int, int, SpriteBatch, bool> orig, int x, int y, int type, SpriteBatch batch)
        {
            // DEBUG: the fire image draws this buried heated tile (HeatMoltenTerrain.Native.cs).
            if (TileHeatManager.SkipsNativeTile(x, y)) return false;
            Context previous = context;
            context = At(batch, x, y);
            try { return orig(x, y, type, batch); }
            finally { context = previous; }
        }

        private static void Post(Action<int, int, int, SpriteBatch> orig, int x, int y, int type, SpriteBatch batch)
        {
            if (TileHeatManager.SkipsNativeTile(x, y)) { orig(x, y, type, batch); return; }
            Context previous = context;
            context = At(batch, x, y);
            ForgetReusedTile();
            try { orig(x, y, type, batch); }
            finally { context = previous; }
        }

        private static void Special(Action<int, int, int, SpriteBatch> orig, int type, int x, int y, SpriteBatch batch)
        {
            Context previous = context;
            context = At(batch, x, y);
            try { orig(type, x, y, batch); }
            finally { context = previous; }
        }

        private static void NativeSpecial(Action<TileDrawing> orig, TileDrawing self)
        {
            Context previous = context;
            context = new Context { Batch = Main.spriteBatch, QueryCoordinates = true };
            try { orig(self); }
            finally { context = previous; }
        }

        // DEBUG (the user, 2026-11-21: "we need some more bold fixes"). In the
        // 2026-11-20 recording the coats cost 5.5 to 7.3 ms on each frame Terraria
        // redrew its walls and 1.3 to 2 ms on the others. Every wall was looked up
        // twice, before and after Terraria draws it, each time with about six
        // dictionary reads and a timing scope of its own; trees, grass and vines
        // were looked up again for each light or texture they asked for. Nothing
        // these lookups read changes during a frame, so with the button on the
        // after lookup reuses the before one, a tree's repeated asks reuse the
        // first, and the lookups are counted instead of timed (their time stays
        // in Terraria's wall and tile redraw timings).
        private static int queriedX = int.MinValue, queriedY, wallX = int.MinValue, wallY;
        private static uint queriedTick, wallTick;
        private static Context queried, wallContext;

        private static void Query(int x, int y)
        {
            if (context.QueryCoordinates && !context.IsWall)
            {
                if (ThermalRework.Third)
                {
                    if (x != queriedX || y != queriedY || Main.GameUpdateCount != queriedTick)
                    {
                        PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalTileLookups);
                        queried.PsychicOpacity = PsychicFieldTileVisuals.ObjectOpacityAt(x, y);
                        queried.Opacity = queried.HeatOpacity = queried.Pink = 0f;
                        if (TileGlowManager.HasRetainedTileVisuals || TileHeatManager.HasHeatCoats)
                        {
                            TileGlowManager.TryGetObjectFrost(x, y, out queried.Opacity);
                            TileHeatManager.TryGetObjectHeat(x, y, out queried.HeatOpacity);
                            MixCoats(x, y, ref queried.Opacity, ref queried.HeatOpacity, ref queried.PsychicOpacity, out queried.Pink);
                        }
                        queriedX = x; queriedY = y; queriedTick = Main.GameUpdateCount;
                    }
                    context.PsychicOpacity = queried.PsychicOpacity; context.Opacity = queried.Opacity;
                    context.HeatOpacity = queried.HeatOpacity; context.Pink = queried.Pink;
                    return;
                }
                // Trees, grass, vines and other native special draws.
                context.PsychicOpacity = PsychicFieldTileVisuals.ObjectOpacityAt(x, y);
                if (!TileGlowManager.HasRetainedTileVisuals && !TileHeatManager.HasHeatCoats)
                { context.Opacity = context.HeatOpacity = 0f; return; }
                using var measurement = PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteCoating);
                TileGlowManager.TryGetObjectFrost(x, y, out context.Opacity);
                TileHeatManager.TryGetObjectHeat(x, y, out context.HeatOpacity);
                MixCoats(x, y, ref context.Opacity, ref context.HeatOpacity, ref context.PsychicOpacity, out context.Pink);
            }
        }

        // WallAt, with the button on reusing the same wall's lookup this frame.
        private static Context WallLookup(SpriteBatch batch, int x, int y)
        {
            if (!ThermalRework.Third) return WallAt(batch, x, y);
            if (x != wallX || y != wallY || Main.GameUpdateCount != wallTick)
            {
                wallContext = WallAt(null, x, y);
                wallX = x; wallY = y; wallTick = Main.GameUpdateCount;
            }
            Context result = wallContext;
            result.Batch = batch;
            return result;
        }

        private static Context WallAt(SpriteBatch batch, int x, int y)
        {
            // The coverage mask is filled once per wall pass (PrepareWallCoverage).
            float psychicOpacity = PsychicFieldTileVisuals.WallOpacityAt(x, y);
            if (!TileGlowManager.HasRetainedWallVisuals && !TileHeatManager.HasHeatCoats)
                return new Context { Batch = batch, IsWall = true, PsychicOpacity = psychicOpacity };
            bool timed = !ThermalRework.Third;
            if (!timed) PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalTileLookups);
            using var measurement = timed ? PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteCoating) : default;
            WallCoats coats = ReadWallCoat(x, y, false);
            return new Context { Batch = batch, Opacity = coats.Frost, HeatOpacity = coats.Heat, IsWall = true, PsychicOpacity = coats.Psychic, Pink = coats.Pink };
        }

        // Shared: read from several threads at once (IceObjectSpriteRenderer.Walls.cs).
        private static WallCoats ReadWallCoat(int x, int y, bool shared)
        {
            var coats = new WallCoats { Psychic = PsychicFieldTileVisuals.WallOpacityAt(x, y) };
            TileGlowManager.TryGetWallFrost(x, y, out coats.Frost);
            TileHeatManager.ReadWallHeat(x, y, shared, out coats.Heat);
            if (!PinkOverThermal || coats.Frost <= 0f && coats.Heat <= 0f) return coats;
            coats.Pink = Math.Clamp(coats.Psychic * PsychicFieldTileVisuals.ThermalPinkTurn, 0f, 1f);
            coats.Psychic = 0f;
            return coats;
        }

        private static void NativeWalls(Action<WallDrawing> orig, WallDrawing self)
        {
            wallPasses++;
            psychicWallPassChecked = false;
            PsychicFieldTileVisuals.PrepareWallCoverage();
            if (TryDrawWalls(self)) return;
            Context previous = context;
            context = new Context { Batch = Main.spriteBatch, QueryCoordinates = true, IsWall = true };
            try { orig(self); }
            catch { pendingWalls.Clear(); wallOwner = null; wallSampler = null; wallRasterizer = null; throw; }
            finally { context = previous; }
        }

        private static bool WallPre(Func<int, int, int, SpriteBatch, bool> orig, int x, int y, int type, SpriteBatch batch)
        {
            Context previous = context;
            context = WallLookup(batch, x, y);
            if (previous.IsWall && previous.QueryCoordinates && previous.Batch == batch)
            {
                // This native boundary identifies every wall, even when its
                // lighting call was inlined or another lighting path is used.
                previous.Opacity = context.Opacity;
                previous.HeatOpacity = context.HeatOpacity;
                previous.PsychicOpacity = context.PsychicOpacity;
                previous.Pink = context.Pink;
                wallCells++;
                if (previous.Opacity > 1f / 255f || previous.HeatOpacity > 1f / 255f || previous.PsychicOpacity > 1f / 255f) wallMatches++;
            }
            try { return orig(x, y, type, batch); }
            finally { context = previous; }
        }

        private static void WallPost(Action<int, int, int, SpriteBatch> orig, int x, int y, int type, SpriteBatch batch)
        {
            Context previous = context;
            context = WallLookup(batch, x, y);
            try { orig(x, y, type, batch); }
            finally { context = previous; }
        }

        private static float Visibility(Color c) => Math.Max(Math.Max(c.A, c.R), Math.Max(c.G, c.B)) / 255f;

        private static void WallTile(WallTileDelegate orig, TileBatch self, Texture2D texture, Vector4 destination,
            Rectangle? source, VertexColors colors, float rotation, Vector2 origin, SpriteEffects effects, float depth)
        {
            orig(self, texture, destination, source, colors, rotation, origin, effects, depth);
            if (context.IsWall && self == Main.tileBatch) nativeWallCommands++;
            if (!context.IsWall || self != Main.tileBatch || context.Batch != Main.spriteBatch
                || context.Batch == null || shader == null) return;
            bool thermal = context.Opacity > 1f / 255f || context.HeatOpacity > 1f / 255f;
            if (context.PsychicOpacity > 1f / 255f && !(thermal && CoatEverything && !PinkOverThermal))
                QueuePsychicWall(self, texture, destination, source, colors, rotation, origin, effects, depth);
            if (!thermal) return;
            // DEBUG (2026-11-21): the batch checks below are made once per pass, as
            // for the psychic walls; the batches cannot change between Begin and End.
            bool once = ThermalRework.Third, timed = !once;
            using var measurement = timed ? PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteCoating) : default;
            matchedWallCommands++;
            SpriteBatch native = getTileBatchSpriteBatch(self);
            if (once ? !WallPassUsable(self) || !(depth >= 0f && depth <= 1f)
                : getTransform(native) != getTransform(context.Batch) || getBlendState(native) != BlendState.AlphaBlend
                || getDepthState(native) != DepthStencilState.None || getEffect(native) != null
                || getSortMode(native) != SpriteSortMode.Deferred || !(depth >= 0f && depth <= 1f)
                || getSortMode(context.Batch) != SpriteSortMode.Deferred || getBlendState(context.Batch) != BlendState.AlphaBlend
                || getDepthState(context.Batch) != DepthStencilState.None || getEffect(context.Batch) != null
                || !IceObjectFrostMath.Native2D(getTransform(native)))
            { unsupportedSprites++; return; }
            Rectangle frame = source ?? new Rectangle(0, 0, texture.Width, texture.Height);
            if (frame.Width == 0 || frame.Height == 0 || destination.Z == 0 || destination.W == 0) return;
            float visibility = Math.Max(Math.Max(Visibility(colors.TopLeftColor), Visibility(colors.TopRightColor)),
                Math.Max(Visibility(colors.BottomLeftColor), Visibility(colors.BottomRightColor)));
            BatchState state = once ? psychicWallPassState : batches.GetValue(context.Batch, static _ => new BatchState());
            if (state.NegativeOriginal) return;
            // Both materials reserve from the same original wall/total budgets.
            // A thermal transition may need both, but never gets a second quota.
            for (int material = 0; material < 2; material++)
            {
                float opacity = material == 0 ? context.Opacity : context.HeatOpacity;
                if (opacity <= 1f / 255f) continue;
                if (state.Count + state.NativeWallCount >= CoatingsPerFlush
                    || state.WallCount >= WallCoatingsPerFlush
                    || pendingWalls.Count - psychicPendingWalls >= WallCoatingsPerFlush)
                { CountCoatingCapSkip(); return; }
                Color coating = ThermalCoat(material == 1, opacity * Visibility(Color.White * visibility), context.Pink);
                if (coating == Color.Transparent) continue;
                if (pendingWalls.Count == 0)
                {
                    wallOwner = context.Batch;
                    wallTransform = getTransform(native);
                    wallSampler = getSamplerState(native);
                    wallRasterizer = getRasterizerState(native);
                }
                else if (!once && (wallOwner != context.Batch || wallTransform != getTransform(native)
                    || wallSampler != getSamplerState(native) || wallRasterizer != getRasterizerState(native))) return;
                pendingWalls.Add(new WallCommand { Texture = texture, Destination = destination, Source = frame,
                    Color = coating, Rotation = rotation, Origin = origin, Effects = effects, Depth = depth, Heat = material == 1 });
                queuedWallCoats++;
                state.NativeWallCount++;
                state.WallCount++;
            }
        }

        // The wall pass holds one native batch state from Begin to End, so a
        // whole screen of psychic walls checks it once instead of once per wall.
        // A pass with no usable state coats nothing, like the frost and heat guard.
        private static bool WallPassUsable(TileBatch self)
        {
            if (!psychicWallPassChecked)
            {
                psychicWallPassChecked = true;
                psychicWallPassNative = getTileBatchSpriteBatch(self);
                psychicWallPassState = batches.GetValue(context.Batch, static _ => new BatchState());
                psychicWallPassValid = getTransform(psychicWallPassNative) == getTransform(context.Batch)
                    && getBlendState(psychicWallPassNative) == BlendState.AlphaBlend
                    && getDepthState(psychicWallPassNative) == DepthStencilState.None && getEffect(psychicWallPassNative) == null
                    && getSortMode(psychicWallPassNative) == SpriteSortMode.Deferred
                    && getSortMode(context.Batch) == SpriteSortMode.Deferred && getBlendState(context.Batch) == BlendState.AlphaBlend
                    && getDepthState(context.Batch) == DepthStencilState.None && getEffect(context.Batch) == null
                    && IceObjectFrostMath.Native2D(getTransform(psychicWallPassNative));
            }
            return psychicWallPassValid;
        }

        private static void QueuePsychicWall(TileBatch self, Texture2D texture, Vector4 destination, Rectangle? source,
            VertexColors colors, float rotation, Vector2 origin, SpriteEffects effects, float depth)
        {
            if (!WallPassUsable(self) || !(depth >= 0f && depth <= 1f) || psychicWallPassState.NegativeOriginal)
            { unsupportedSprites++; return; }
            Rectangle frame = source ?? new Rectangle(0, 0, texture.Width, texture.Height);
            if (frame.Width == 0 || frame.Height == 0 || destination.Z == 0 || destination.W == 0) return;
            if (psychicPendingWalls >= MaximumPsychicWallCoatings) { CountCoatingCapSkip(); return; }
            float visibility = Math.Max(Math.Max(Visibility(colors.TopLeftColor), Visibility(colors.TopRightColor)),
                Math.Max(Visibility(colors.BottomLeftColor), Visibility(colors.BottomRightColor)));
            Color coating = Color.White * (context.PsychicOpacity * visibility);
            if (coating == Color.Transparent) return;
            if (pendingWalls.Count == 0)
            {
                wallOwner = context.Batch;
                wallTransform = getTransform(psychicWallPassNative);
                wallSampler = getSamplerState(psychicWallPassNative);
                wallRasterizer = getRasterizerState(psychicWallPassNative);
            }
            pendingWalls.Add(new WallCommand { Texture = texture, Destination = destination, Source = frame,
                Color = coating, Rotation = rotation, Origin = origin, Effects = effects, Depth = depth, Psychic = true });
            psychicPendingWalls++;
            queuedWallCoats++;
        }

        private static void WallEnd(Action<TileBatch> orig, TileBatch self)
        {
            if (self != Main.tileBatch) { orig(self); return; }
            wallEndCalls++;
            wallEndPending += pendingWalls.Count;
            try
            {
                orig(self);
                wallAfterEndPending += pendingWalls.Count;
                DrawPendingWalls();
            }
            finally { ClearPendingWalls(); }
        }

        private static void ClearPendingWalls()
        {
            pendingWalls.Clear(); wallOwner = null;
            wallSampler = null; wallRasterizer = null;
            psychicPendingWalls = 0; psychicWallPassChecked = false;
            psychicWallPassNative = null; psychicWallPassState = null;
        }

        private static void DrawPendingWalls()
        {
            using var measurement = pendingWalls.Count > 0
                ? PerformanceProfiler.Measure(psychicPendingWalls == pendingWalls.Count
                    ? PerformanceCategory.PsychicSpriteCoating : PerformanceCategory.ThermalSpriteFlush) : default;
            try
            {
                if (pendingWalls.Count == 0 || shader == null || wallOwner == null
                    || batches.TryGetValue(wallOwner, out BatchState ownerState) && ownerState.NegativeOriginal) return;
                // Native wall pieces have finished on the current target. Main's
                // queued outlines have NOT drawn yet. Coat once in between them.
                int quads = psychicPendingWalls > 0 || CoatEverything ? DrawPsychicWallQuads() : 0;
                if (quads == pendingWalls.Count) return;
                wallBatch ??= new SpriteBatch(wallOwner.GraphicsDevice);
                wallBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, wallSampler,
                    DepthStencilState.None, wallRasterizer, shader, wallTransform);
                try
                {
                    ConfigureShader(wallBatch);
                    foreach (WallCommand command in pendingWalls)
                    {
                        if (quads > 0 && IsTileBatchWallQuad(command)) continue;
                        Vector4 d = command.Destination;
                        wallBatch.Draw(command.Texture, new Vector2(d.X, d.Y), command.Source, command.Color,
                            command.Rotation, command.Origin, new Vector2(d.Z / command.Source.Width, d.W / command.Source.Height),
                            command.Effects, command.Psychic ? EncodePsychicDepth(command.Depth)
                                : command.Heat ? EncodeHeatDepth(command.Depth) : IceObjectFrostMath.EncodeDepth(command.Depth));
                        wallSprites++; coatedSprites++;
                        if (command.Psychic) { psychicSprites++; CountPsychicCoat(true); continue; }
                        if (command.Heat) heatSprites++;
                        CountThermalCoat(command.Heat, true);
                    }
                }
                finally
                {
                    wallBatch.End();
                    if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalCoatingFlushes);
                }
            }
            finally { ClearPendingWalls(); }
        }

        private static bool IsPsychicWallQuad(in WallCommand command) => command.Psychic && command.Rotation == 0f
            && command.Origin == Vector2.Zero && command.Effects == SpriteEffects.None;

        // DEBUG sends the frost and heat wall coats down the same path.
        private static bool IsTileBatchWallQuad(in WallCommand command) => (command.Psychic || CoatEverything)
            && command.Rotation == 0f && command.Origin == Vector2.Zero && command.Effects == SpriteEffects.None;

        // A screen of plain wall quads costs a third as much written straight into
        // a tile batch (the path the terrain material uses) as through SpriteBatch.
        // Rotated or flipped walls stay on the SpriteBatch path. Returns the count drawn.
        private static int DrawPsychicWallQuads()
        {
            if (!TileMaterialBatch.CanDrawTagged) return 0;
            psychicWallQuads ??= new TileBatch(wallOwner.GraphicsDevice);
            Viewport view = wallOwner.GraphicsDevice.Viewport;
            shader.Parameters["MatrixTransform"].SetValue(IceObjectFrostMath.Projection(wallTransform, view.Width, view.Height));
            psychicWallQuads.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, wallSampler,
                DepthStencilState.None, wallRasterizer, null, wallTransform);
            // TileBatch draws with whatever pass is applied once Begin has set the states.
            shader.CurrentTechnique.Passes[0].Apply();
            int drawn = 0;
            try
            {
                foreach (WallCommand command in pendingWalls)
                {
                    if (!IsTileBatchWallQuad(command)) continue;
                    TileMaterialBatch.DrawTagged(psychicWallQuads, command.Texture, command.Destination, command.Source,
                        command.Color, command.Psychic ? EncodePsychicDepth(command.Depth)
                            : command.Heat ? EncodeHeatDepth(command.Depth) : IceObjectFrostMath.EncodeDepth(command.Depth));
                    drawn++;
                    wallSprites++; coatedSprites++;
                    if (command.Psychic) { psychicSprites++; CountPsychicCoat(true); continue; }
                    if (command.Heat) heatSprites++;
                    CountThermalCoat(command.Heat, true);
                }
            }
            finally
            {
                psychicWallQuads.End();
                if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalCoatingFlushes);
            }
            return drawn;
        }

        private static Color Light(Func<int, int, Color> orig, int x, int y)
        {
            Query(x, y);
            return orig(x, y);
        }

        private static Texture2D Texture(Func<TileDrawing, Tile, int, int, Texture2D> orig, TileDrawing self, Tile tile, int x, int y)
        {
            Query(x, y);
            return orig(self, tile, x, y);
        }

        private static void Push(PushDelegate orig, SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
            float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
        {
            // Forward first, including any native internal flush. No recursion:
            // both submissions call the supplied original endpoint directly.
            orig(self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects);
            if (self == wallBatch) return;
            if (shader == null) return;
            if (depth < 0)
            {
                // Immediate submissions never enter a queue and End never flushes
                // them. Their depth must not invalidate the next deferred batch.
                if (getSortMode(self) == SpriteSortMode.Deferred)
                    batches.GetValue(self, static _ => new BatchState()).NegativeOriginal = true;
                return;
            }
            if (context.Batch != self || (context.Opacity <= 1f / 255f && context.HeatOpacity <= 1f / 255f && context.PsychicOpacity <= 1f / 255f)
                || color == Color.Transparent || sw == 0 || sh == 0) return;
            // DEBUG (2026-12-22): a timing scope for every coated sprite cost about as much as
            // coating it. The coats are still counted below, and timed in the redraws they are part of.
            bool timed = !ThermalRework.Debug;
            using var measurement = timed ? PerformanceProfiler.Measure(context.Opacity <= 1f / 255f && context.HeatOpacity <= 1f / 255f
                ? PerformanceCategory.PsychicSpriteCoating : PerformanceCategory.ThermalSpriteCoating) : default;
            BatchState state = batches.GetValue(self, static _ => new BatchState());
            if (state.NegativeOriginal || !(depth >= 0 && depth <= 1)
                || getSortMode(self) != SpriteSortMode.Deferred || getBlendState(self) != BlendState.AlphaBlend
                || getDepthState(self) != DepthStencilState.None || getEffect(self) != null
                || !IceObjectFrostMath.Native2D(getTransform(self)))
            {
                unsupportedSprites++;
                return;
            }
            float visibility = Math.Max(Math.Max(color.A, color.R), Math.Max(color.G, color.B)) / 255f;
            bool thermal = context.Opacity > 1f / 255f || context.HeatOpacity > 1f / 255f;
            for (int material = 0; material < 3; material++)
            {
                float opacity = material == 0 ? context.Opacity : material == 1 ? context.HeatOpacity : context.PsychicOpacity;
                if (opacity <= 1f / 255f || material == 2 && thermal && CoatEverything && !PinkOverThermal) continue;
                if (state.Count + state.NativeWallCount >= CoatingsPerFlush
                    && !TryContinueForegroundCoating(self, state))
                { CountCoatingCapSkip(); return; }
                if (context.IsWall && material != 2 && state.WallCount >= WallCoatingsPerFlush)
                { CountCoatingCapSkip(); return; }
                Color coating = material == 2 ? Color.White * (opacity * visibility) : ThermalCoat(material == 1, opacity * visibility, context.Pink);
                if (coating == Color.Transparent) continue;
                float taggedDepth = material == 0 ? IceObjectFrostMath.EncodeDepth(depth)
                    : material == 1 ? EncodeHeatDepth(depth) : EncodePsychicDepth(depth);
                orig(self, texture, sx, sy, sw, sh, dx, dy, dw, dh, coating, ox, oy, sin, cos, taggedDepth, effects);
                state.Count++;
                if (context.IsWall) { state.WallCount++; wallSprites++; }
                coatedSprites++;
                if (material == 2) { psychicSprites++; CountPsychicCoat(context.IsWall); continue; }
                if (material == 1) heatSprites++;
                CountThermalCoat(material == 1, context.IsWall);
            }
        }

        private static bool TryContinueForegroundCoating(SpriteBatch self, BatchState state)
        {
            if (context.IsWall || flushBatch == null
                || pendingWalls.Count != 0
                || Main.tileBatch != null && (getTileBatchIsEmpty == null || !getTileBatchIsEmpty(Main.tileBatch)))
                return false;

            // Push already checked the supported deferred batch state. Flush
            // through the existing hook so the shader is applied/restored and
            // its bounded counters reset. The current native sprite is queued
            // before this flush; its coating follows first in the next chunk.
            // Both temperatures must continue equally: a cooling tile must not
            // lose its frost coat when the last heat opacity reaches zero.
            // No End/Begin, draw reordering, or enlarged coating queue is needed.
            flushBatch(self);
            if (state.Count + state.NativeWallCount >= CoatingsPerFlush) return false;
            bool hasHeat = context.HeatOpacity > 1f / 255f;
            // A psychic only continuation is not a thermal rollover.
            if (!hasHeat && context.Opacity <= 1f / 255f) return true;
            if (hasHeat) foregroundHeatRollovers++;
            else foregroundFrostRollovers++;
            if (PerformanceProfiler.Enabled)
                PerformanceProfiler.IncrementCounter(hasHeat
                    ? PerformanceCounter.ThermalHeatCoatingRollovers : PerformanceCounter.ThermalFrostCoatingRollovers);
            return true;
        }

        private static void CountCoatingCapSkip()
        {
            capHits++;
            if (PerformanceProfiler.Enabled)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalCoatingCapSkips);
        }

        private static void CountThermalCoat(bool heat, bool wall)
        {
            if (!PerformanceProfiler.Enabled) return;
            PerformanceProfiler.IncrementCounter(heat ? PerformanceCounter.ThermalHeatCoats : PerformanceCounter.ThermalFrostCoats);
            if (wall) PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalWallCoats);
        }

        private static void CountPsychicCoat(bool wall)
        {
            if (PerformanceProfiler.Enabled)
                PerformanceProfiler.IncrementCounter(wall ? PerformanceCounter.PsychicWallCoats : PerformanceCounter.PsychicObjectCoats);
        }

        // The existing frost tag occupies [-1,0) and -2. Heat owns [-4,-3] and
        // psychic [-6,-5]. Only depth-disabled, affine 2D batches are eligible
        // for any tag.
        internal static float EncodeHeatDepth(float depth) => -3f - depth;
        internal static float EncodePsychicDepth(float depth) => -5f - depth;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ConfigureShader(SpriteBatch self)
        {
            Viewport view = self.GraphicsDevice.Viewport;
            shader.Parameters["MatrixTransform"].SetValue(IceObjectFrostMath.Projection(getTransform(self), view.Width, view.Height));
        }

        private static void Flush(Action<SpriteBatch> orig, SpriteBatch self)
        {
            if (!batches.TryGetValue(self, out BatchState state)) { orig(self); return; }
            using var measurement = state.Count > 0 || self == wallOwner && pendingWalls.Count > 0
                ? PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteFlush) : default;
            Effect previous = getEffect(self);
            try
            {
                // Recover a completed native wall batch if its End interception
                // did not deliver the coating pass. Do this BEFORE the owner's
                // shader setup and outlines. Never force still-queued geometry
                // to draw early, or reclaim the shared coating allowance here.
                if (self == wallOwner && pendingWalls.Count > 0 && !state.NegativeOriginal
                    && Main.tileBatch != null && getTileBatchIsEmpty(Main.tileBatch))
                {
                    ownerWallRecoveries++;
                    DrawPendingWalls();
                }
                if (state.Count > 0 && shader != null && previous == null && !state.NegativeOriginal)
                {
                    ConfigureShader(self);
                    setEffect(self, shader);
                    supportedFlushes++;
                    if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalCoatingFlushes);
                }
                else if (state.Count > 0 && state.NegativeOriginal)
                    negativeFlushes++;
                orig(self);
            }
            finally
            {
                setEffect(self, previous);
                // Undrained native geometry cannot be coated before its pieces.
                // Once owner outlines draw, drop rather than replay out of order.
                if (self == wallOwner)
                {
                    ownerWallDrops += pendingWalls.Count;
                    ClearPendingWalls();
                }
                state.Count = 0;
                state.WallCount = 0;
                state.NativeWallCount = 0;
                state.NegativeOriginal = false;
            }
        }

        public override void PostUpdateEverything()
        {
            int tick = (int)Main.GameUpdateCount;
            if (Main.dedServ || tick < nextDiagnosticTick) return;
            nextDiagnosticTick = tick + 300;
            if (coatedSprites + unsupportedSprites + capHits + wallMatches > 0 || TileGlowManager.WallVisibleCount > 0)
                SariaDebug.LogSilent("IceObjectFrost", $"sprites={coatedSprites}, heat={heatSprites}, psychic={psychicSprites}, walls={wallSprites}, flushes={supportedFlushes}, skipped={unsupportedSprites}, negativeBatches={negativeFlushes}, capHits={capHits}, heatRollovers={foregroundHeatRollovers}, frostRollovers={foregroundFrostRollovers}, wallPasses={wallPasses}, wallCells={wallCells}, wallMatches={wallMatches}, nativeWallCommands={nativeWallCommands}, matchedCommands={matchedWallCommands}, queuedCoats={queuedWallCoats}, wallEnds={wallEndCalls}, endPending={wallEndPending}, afterEndPending={wallAfterEndPending}, ownerRecoveries={ownerWallRecoveries}, ownerDrops={ownerWallDrops}.");
            coatedSprites = heatSprites = psychicSprites = wallSprites = supportedFlushes = unsupportedSprites = negativeFlushes = capHits = 0;
            foregroundHeatRollovers = foregroundFrostRollovers = 0;
            wallPasses = wallCells = wallMatches = nativeWallCommands = 0;
            matchedWallCommands = queuedWallCoats = wallEndCalls = wallEndPending = wallAfterEndPending = ownerWallRecoveries = ownerWallDrops = 0;
        }

        public override void OnWorldLoad() => ResetDiagnostics();

        public override void OnWorldUnload() => ResetDiagnostics();

        private static void ResetDiagnostics()
        {
            coatedSprites = heatSprites = psychicSprites = wallSprites = supportedFlushes = unsupportedSprites = negativeFlushes = capHits = nextDiagnosticTick = 0;
            foregroundHeatRollovers = foregroundFrostRollovers = 0;
            wallPasses = wallCells = wallMatches = nativeWallCommands = 0;
            matchedWallCommands = queuedWallCoats = wallEndCalls = wallEndPending = wallAfterEndPending = ownerWallRecoveries = ownerWallDrops = 0;
        }

        public override void Unload()
        {
            for (int i = hooks.Count - 1; i >= 0; i--)
                HookEndpointManager.Remove(hooks[i].Target, hooks[i].Handler);
            hooks.Clear();
            context = default;
            batches = new();
            shader = null; // The content repository owns this asset.
            UnloadWalls();
            getBlendState = null; getSortMode = null; getDepthState = null;
            getEffect = null; setEffect = null; getTransform = null;
            getSamplerState = null; getRasterizerState = null;
            getTileBatchSpriteBatch = null;
            getTileBatchIsEmpty = null;
            flushBatch = null;
            pendingWalls.Clear(); wallOwner = null;
            wallSampler = null; wallRasterizer = null;
            SpriteBatch owned = wallBatch;
            wallBatch = null;
            if (owned != null) Main.QueueMainThreadAction(owned.Dispose);
            TileBatch ownedQuads = psychicWallQuads;
            psychicWallQuads = null;
            if (ownedQuads != null) Main.QueueMainThreadAction(ownedQuads.Dispose);
            ResetDiagnostics();
        }
    }
}
