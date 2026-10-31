using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using SariaMod.TileGlow;
using Terraria;
using Terraria.GameContent;
using Terraria.Map;
using Terraria.ModLoader;

namespace SariaMod.UI
{
    // Map areas for everyone, on the fullscreen map, the minimap and the map overlay:
    //   - psychic fields: a soft disc with a brighter rim, the size of the field
    //     (pink for your own fields, purple for other players', like their icons),
    //   - heated tiles: a slight red tint, stronger while the tile is hotter.
    // Drawn from the start of PsychicFieldMapLayer.Draw (Items/Strange/PsychicField.cs)
    // so the areas sit under every mod map icon. Runs only while a map is drawn.
    // Fields and heat are already synced to every client; this only reads them.
    // Nothing is allocated per frame.
    public sealed class SariaMapAreas : ModSystem
    {
        private const float FieldFillAlpha = 0.3f;   // inside the disc texture
        private const float FieldRimStart = 0.94f;   // rim from 94% of the radius outward
        private static readonly Color OwnFieldColor = Color.DeepPink * 0.6f;
        private static readonly Color OtherFieldColor = Color.MediumPurple * 0.6f;
        private static readonly Color HeatColor = new Color(255, 40, 20);
        private const float HeatAlpha = 0.35f;

        private const int DiscSize = 256;
        private static Texture2D discTexture;
        private static readonly List<Projectile> fields = new();

        public override void Unload()
        {
            fields.Clear();
            Texture2D old = discTexture;
            discTexture = null;
            if (old != null) Main.QueueMainThreadAction(() => old.Dispose());
        }

        internal static void Draw(ref MapOverlayDrawContext context)
        {
            if (Main.dedServ)
                return;
            Vector2 mapPosition = SariaSentryMapLayer.MapPosition(context);
            Vector2 mapOffset = SariaSentryMapLayer.MapOffset(context);
            float mapScale = SariaSentryMapLayer.MapScale(context);
            Rectangle? clip = SariaSentryMapLayer.ClippingRectangle(context);
            Rectangle bounds = clip ?? new Rectangle(0, 0, Main.screenWidth, Main.screenHeight);

            DrawHeat(mapPosition, mapOffset, mapScale, bounds);
            DrawFields(mapPosition, mapOffset, mapScale, bounds);
        }

        private static void DrawHeat(Vector2 mapPosition, Vector2 mapOffset, float mapScale, Rectangle bounds)
        {
            Dictionary<(int x, int y), TileHeatData> heat = TileHeatManager.HeatedTilesForMap;
            if (heat == null || heat.Count == 0)
                return;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            int tick = (int)Main.GameUpdateCount;
            // Visible tile range, so off-map tiles are skipped with two compares.
            float left = mapPosition.X + (bounds.Left - mapOffset.X) / mapScale - 1f;
            float right = mapPosition.X + (bounds.Right - mapOffset.X) / mapScale + 1f;
            float top = mapPosition.Y + (bounds.Top - mapOffset.Y) / mapScale - 1f;
            float bottom = mapPosition.Y + (bounds.Bottom - mapOffset.Y) / mapScale + 1f;
            foreach (KeyValuePair<(int x, int y), TileHeatData> pair in heat)
            {
                (int x, int y) = pair.Key;
                if (x < left || x > right || y < top || y > bottom)
                    continue;
                float intensity = TileHeatManager.MapHeatIntensity(pair.Value, tick);
                if (intensity <= 0.02f)
                    continue;
                float screenX = (x - mapPosition.X) * mapScale + mapOffset.X;
                float screenY = (y - mapPosition.Y) * mapScale + mapOffset.Y;
                DrawClipped(pixel, new Vector4(screenX, screenY, mapScale, mapScale), new Rectangle(0, 0, 1, 1),
                    HeatColor * (HeatAlpha * MathHelper.Clamp(intensity, 0f, 1f)), bounds);
            }
        }

        private static void DrawFields(Vector2 mapPosition, Vector2 mapOffset, float mapScale, Rectangle bounds)
        {
            if (!PsychicFieldSystem.HasFields)
                return;
            PsychicFieldSystem.CopyActiveFields(fields);
            if (fields.Count == 0)
                return;
            Texture2D disc = GetDiscTexture();
            float radius = PsychicFieldSystem.FieldRadius / 16f * mapScale;
            for (int i = 0; i < fields.Count; i++)
            {
                Vector2 center = (fields[i].Center / 16f - mapPosition) * mapScale + mapOffset;
                DrawClipped(disc, new Vector4(center.X - radius, center.Y - radius, radius * 2f, radius * 2f),
                    new Rectangle(0, 0, DiscSize, DiscSize),
                    fields[i].owner == Main.myPlayer ? OwnFieldColor : OtherFieldColor, bounds);
            }
            fields.Clear();
        }

        // Draws texture source over destination (x, y, width, height), cut to the map's
        // clipping area by shrinking both rectangles, so nothing spills out of the minimap.
        private static void DrawClipped(Texture2D texture, Vector4 destination, Rectangle source, Color color, Rectangle clip)
        {
            float x0 = Math.Max(destination.X, clip.Left), y0 = Math.Max(destination.Y, clip.Top);
            float x1 = Math.Min(destination.X + destination.Z, clip.Right), y1 = Math.Min(destination.Y + destination.W, clip.Bottom);
            if (x1 <= x0 || y1 <= y0)
                return;
            float sx = source.Width / destination.Z, sy = source.Height / destination.W;
            var cutSource = new Rectangle(
                source.X + (int)((x0 - destination.X) * sx), source.Y + (int)((y0 - destination.Y) * sy),
                Math.Max(1, (int)Math.Ceiling((x1 - x0) * sx)), Math.Max(1, (int)Math.Ceiling((y1 - y0) * sy)));
            Main.spriteBatch.Draw(texture, new Vector2(x0, y0), cutSource, color, 0f, Vector2.Zero,
                new Vector2((x1 - x0) / cutSource.Width, (y1 - y0) / cutSource.Height), SpriteEffects.None, 0f);
        }

        // Built in code on first use (main thread): translucent fill with a solid rim.
        private static Texture2D GetDiscTexture()
        {
            if (discTexture != null && !discTexture.IsDisposed)
                return discTexture;
            var pixels = new Color[DiscSize * DiscSize];
            float half = DiscSize / 2f;
            float edge = 1.5f / half; // anti-aliased outer edge, about 1.5 texels
            for (int y = 0; y < DiscSize; y++)
            for (int x = 0; x < DiscSize; x++)
            {
                float dx = (x + .5f - half) / half, dy = (y + .5f - half) / half;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                float outside = MathHelper.Clamp((d - (1f - edge)) / edge, 0f, 1f);
                float rim = MathHelper.Clamp((d - FieldRimStart) / edge, 0f, 1f);
                float alpha = MathHelper.Lerp(FieldFillAlpha, 1f, rim) * (1f - outside);
                pixels[y * DiscSize + x] = Color.White * alpha;
            }
            discTexture = new Texture2D(Main.graphics.GraphicsDevice, DiscSize, DiscSize);
            discTexture.SetData(pixels);
            return discTexture;
        }
    }
}
