using System;
using System.Linq.Expressions;
using Microsoft.Xna.Framework;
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
            On.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile_SlicedBlock += SlicedBlock;
        }

        public override void Unload()
        {
            if (!Main.dedServ && setHighQuality != null)
                On.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile_SlicedBlock -= SlicedBlock;
            getHighQuality = null; setHighQuality = null;
            getMediumQuality = null; setMediumQuality = null;
            tintedX = tintedY = -1;
        }

        public override void DrawEffects(int i, int j, int type, SpriteBatch spriteBatch, ref TileDrawInfo drawData)
        {
            if (!TileGlowManager.HasRetainedTileVisuals && !PsychicFieldTileVisuals.HasRetainedVisuals) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostNativeLighting);
            float psychic = PsychicFieldTileVisuals.StrengthAt(i, j);
            if (TileGlowManager.HasRetainedTileVisuals && TileGlowManager.TryGetDrawSample(i, j, out Vector4 visual, out float crest))
            {
                drawData.tileLight = FrostLight(drawData.tileLight, visual * (1f - psychic * .6f), crest);
                TileGlowManager.NativeTintCount++;
                if (PerformanceProfiler.Enabled)
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.FrostNativeTints);
            }
            if (psychic > 0f)
            {
                tintedX = i; tintedY = j; untintedLight = drawData.tileLight;
                Vector3 original = drawData.tileLight.ToVector3();
                Color tint = new Color(Vector3.Lerp(original, Vector3.Max(original, new Vector3(.9f, .35f, .78f)), psychic * .35f));
                tint.A = drawData.tileLight.A;
                drawData.tileLight = tint;
            }
        }

        private static void SlicedBlock(On.Terraria.GameContent.Drawing.TileDrawing.orig_DrawSingleTile_SlicedBlock orig,
            TileDrawing self, Vector2 normalTilePosition, int tileX, int tileY, TileDrawInfo drawData)
        {
            if (tileX != tintedX || tileY != tintedY)
            {
                orig(self, normalTilePosition, tileX, tileY, drawData);
                return;
            }
            tintedX = tintedY = -1;
            Color high = getHighQuality(self);
            // Already bright enough for 9 pieces without the tint: unchanged.
            if (untintedLight.R > high.R || untintedLight.G > high.G || untintedLight.B > high.B)
            {
                orig(self, normalTilePosition, tileX, tileY, drawData);
                return;
            }
            // Aggressive mode (DEBUG left-click): a tile that was too dark for
            // even 4 pieces without the tint is drawn as 1 tinted piece.
            Color medium = default;
            bool single = PsychicPelletFastMode.Enabled && getMediumQuality != null;
            if (single)
            {
                medium = getMediumQuality(self);
                single = untintedLight.R <= medium.R && untintedLight.G <= medium.G && untintedLight.B <= medium.B;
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
