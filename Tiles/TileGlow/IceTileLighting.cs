using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // Let Terraria draw its own frames, slopes, rail pieces and modded tile art.
    public sealed class IceTileLighting : GlobalTile
    {
        // Terraria splits a solid block into 9 separately lit pieces when its
        // light passes _highQualityLightingRequirement, 4 pieces past the medium
        // requirement, otherwise 1. The psychic tint lifts dark cave tiles past
        // the high requirement, so every covered tile became 9 draws. A tile the
        // tint alone pushed over gets the native 4-piece path instead.
        private static readonly Color NoHighQualityRequirement = new(255, 255, 255, 255);
        private static Func<TileDrawing, Color> getHighQuality;
        private static Action<TileDrawing, Color> setHighQuality;
        private static Func<TileDrawing, Color> getMediumQuality;
        private static Action<TileDrawing, Color> setMediumQuality;
        private static int tintedX = -1, tintedY = -1;
        private static Color untintedLight;
        // DEBUG: this tile is heated (TileHeatManager.TryGetHeatRoute). Its heat
        // lights would make it 9 pieces whatever it looked like before them.
        private static bool heatRouted, heatRoutedSingle;
        private delegate void SlicedBlockCall(TileDrawing self, Vector2 normalTilePosition, int tileX, int tileY, TileDrawInfo drawData);
        private static readonly MethodInfo slicedBlock = typeof(TileDrawing).GetMethod("DrawSingleTile_SlicedBlock",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private static SlicedBlockCall nativeSlicedBlock;

        public override void Load()
        {
            if (Main.dedServ) return;
            try
            {
                var drawing = Expression.Parameter(typeof(TileDrawing));
                var value = Expression.Parameter(typeof(Color));
                var field = Expression.Field(drawing, "_highQualityLightingRequirement");
                getHighQuality = Expression.Lambda<Func<TileDrawing, Color>>(field, drawing).Compile();
                setHighQuality = Expression.Lambda<Action<TileDrawing, Color>>(Expression.Assign(field, value), drawing, value).Compile();
                try
                {
                    var medium = Expression.Field(drawing, "_mediumQualityLightingRequirement");
                    getMediumQuality = Expression.Lambda<Func<TileDrawing, Color>>(medium, drawing).Compile();
                    setMediumQuality = Expression.Lambda<Action<TileDrawing, Color>>(Expression.Assign(medium, value), drawing, value).Compile();
                }
                catch { getMediumQuality = null; setMediumQuality = null; }
            }
            catch
            {
                // Missing field: keep the original 9-piece path everywhere.
                getHighQuality = null; setHighQuality = null;
                return;
            }
            nativeSlicedBlock = slicedBlock.CreateDelegate<SlicedBlockCall>();
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawBasicTile += RouteSlicedBlock;
        }

        public override void Unload()
        {
            if (!Main.dedServ && setHighQuality != null)
                IL.Terraria.GameContent.Drawing.TileDrawing.DrawBasicTile -= RouteSlicedBlock;
            getHighQuality = null; setHighQuality = null;
            getMediumQuality = null; setMediumQuality = null;
            nativeSlicedBlock = null;
            tintedX = tintedY = -1;
            heatRouted = false;
        }

        // A sliced block is drawn for most solid tiles on screen. Rather than
        // detouring every one, the native call site sends only the tile the
        // psychic tint just brightened to SlicedBlock; the rest stay native.
        private static void RouteSlicedBlock(ILContext context)
        {
            var cursor = new ILCursor(context);
            if (!cursor.TryGotoNext(MoveType.AfterLabel, instruction => instruction.MatchCall(slicedBlock)))
                throw new InvalidOperationException("The native sliced block draw was not found.");
            Type[] types = { typeof(TileDrawing), typeof(Vector2), typeof(int), typeof(int), typeof(TileDrawInfo) };
            var arguments = new VariableDefinition[types.Length];
            for (int i = 0; i < types.Length; i++)
                context.Body.Variables.Add(arguments[i] = new VariableDefinition(context.Import(types[i])));
            for (int i = arguments.Length - 1; i >= 0; i--) cursor.Emit(OpCodes.Stloc, arguments[i]);
            ILLabel native = cursor.DefineLabel(), done = cursor.DefineLabel();
            cursor.Emit(OpCodes.Ldloc, arguments[2]);
            cursor.Emit(OpCodes.Ldloc, arguments[3]);
            cursor.Emit(OpCodes.Call, typeof(IceTileLighting).GetMethod(nameof(IsTinted)));
            cursor.Emit(OpCodes.Brfalse, native);
            foreach (VariableDefinition argument in arguments) cursor.Emit(OpCodes.Ldloc, argument);
            cursor.Emit(OpCodes.Call, typeof(IceTileLighting).GetMethod(nameof(SlicedBlock)));
            cursor.Emit(OpCodes.Br, done);
            cursor.MarkLabel(native);
            foreach (VariableDefinition argument in arguments) cursor.Emit(OpCodes.Ldloc, argument);
            cursor.Index++;
            cursor.MarkLabel(done);
        }

        // Public because the patched native method calls it directly.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsTinted(int tileX, int tileY) => tileX == tintedX && tileY == tintedY;

        public override void DrawEffects(int i, int j, int type, SpriteBatch spriteBatch, ref TileDrawInfo drawData)
        {
            heatRouted = TileHeatManager.TryGetHeatRoute(i, j, out heatRoutedSingle);
            if (heatRouted) { tintedX = i; tintedY = j; }
            if (!TileGlowManager.HasRetainedTileVisuals && !PsychicFieldTileVisuals.HasRetainedVisuals) return;
            // No timing scope per tile: the profiler counts these as thermal tile lookups.
            ApplyTint(i, j, ref drawData);
        }

        private static void ApplyTint(int i, int j, ref TileDrawInfo drawData)
        {
            // DEBUG: the dense copy of the psychic strengths, and frost or heat take
            // over a psychic tile, keeping only a slight pink (PsychicFieldTileVisuals).
            bool takeover = PsychicFieldTileVisuals.ThermalTakesOver;
            float psychic = takeover ? PsychicFieldTileVisuals.FastStrengthAt(i, j) : PsychicFieldTileVisuals.StrengthAt(i, j);
            Color native = drawData.tileLight;
            bool routed = false;
            if (TileGlowManager.HasRetainedTileVisuals && TileGlowManager.TryGetDrawSample(i, j, out Vector4 visual, out float crest))
            {
                drawData.tileLight = FrostLight(drawData.tileLight, takeover ? visual : visual * (1f - psychic * .6f), crest);
                if (takeover) psychic *= PsychicFieldTileVisuals.ThermalPinkTurn;
                TileGlowManager.NativeTintCount++;
                if (PerformanceProfiler.Enabled)
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.FrostNativeTints);
                // A dark tile the frost tint alone brightened keeps its native
                // piece count, the rule the psychic tint already follows,
                // instead of becoming 9 lit pieces.
                if (drawData.tileLight != native)
                {
                    tintedX = i; tintedY = j; untintedLight = native;
                    routed = true;
                }
            }
            else if (takeover && heatRouted) psychic *= PsychicFieldTileVisuals.ThermalPinkTurn;
            if (psychic > 0f)
            {
                tintedX = i; tintedY = j;
                if (!routed) untintedLight = drawData.tileLight;
                Vector3 original = drawData.tileLight.ToVector3();
                Color tint = new Color(Vector3.Lerp(original, Vector3.Max(original, new Vector3(.9f, .35f, .78f)), psychic * .35f));
                tint.A = drawData.tileLight.A;
                drawData.tileLight = tint;
            }
        }

        public static void SlicedBlock(TileDrawing self, Vector2 normalTilePosition, int tileX, int tileY, TileDrawInfo drawData)
        {
            SlicedBlockCall orig = nativeSlicedBlock;
            if (!IsTinted(tileX, tileY))
            {
                orig(self, normalTilePosition, tileX, tileY, drawData);
                return;
            }
            tintedX = tintedY = -1;
            bool heat = heatRouted;
            heatRouted = false;
            Color high = getHighQuality(self);
            // Already bright enough for 9 pieces without the tint: unchanged.
            if (!heat && (untintedLight.R > high.R || untintedLight.G > high.G || untintedLight.B > high.B))
            {
                orig(self, normalTilePosition, tileX, tileY, drawData);
                return;
            }
            // Aggressive mode (permanent since 2026-10-31): a tile that was too
            // dark for even 4 pieces without the tint is drawn as 1 tinted piece.
            Color medium = default;
            bool single = getMediumQuality != null;
            if (single)
            {
                medium = getMediumQuality(self);
                single = heat ? heatRoutedSingle : untintedLight.R <= medium.R && untintedLight.G <= medium.G && untintedLight.B <= medium.B;
            }
            setHighQuality(self, NoHighQualityRequirement);
            if (single) setMediumQuality(self, NoHighQualityRequirement);
            try { orig(self, normalTilePosition, tileX, tileY, drawData); }
            finally
            {
                setHighQuality(self, high);
                if (single) setMediumQuality(self, medium);
            }
        }

        internal static Color FrostLight(Color original, Vector4 visual, float crest)
        {
            // A restrained blue lift, never replace brighter local lighting
            // with a dimmer value. Intensity already includes depth and lifetime.
            float amount = MathHelper.Clamp(visual.W * MathHelper.Lerp(0.30f, 0.50f, crest), 0f, 1f);
            Vector3 light = original.ToVector3();
            Vector3 target = Vector3.Max(light, new Vector3(0.66f, 0.84f, 1f));
            Color result = new Color(Vector3.Lerp(light, target, amount));
            result.R = System.Math.Max(original.R, result.R);
            result.G = System.Math.Max(original.G, result.G);
            result.B = System.Math.Max(original.B, result.B);
            result.A = original.A;
            return result;
        }
    }
}
