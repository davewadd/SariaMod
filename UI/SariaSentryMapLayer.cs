using System;
using System.Linq.Expressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.UI
{
    public sealed class SariaSentryMapLayer : ModMapLayer
    {
        // This tModLoader version keeps the map transform private. Compile accessors once.
        // Also used by SariaMapAreas (field areas and heated tiles).
        internal static readonly Func<MapOverlayDrawContext, Vector2> MapPosition = ContextField<Vector2>("_mapPosition");
        internal static readonly Func<MapOverlayDrawContext, Vector2> MapOffset = ContextField<Vector2>("_mapOffset");
        internal static readonly Func<MapOverlayDrawContext, float> MapScale = ContextField<float>("_mapScale");
        internal static readonly Func<MapOverlayDrawContext, float> DrawScale = ContextField<float>("_drawScale");
        internal static readonly Func<MapOverlayDrawContext, Rectangle?> ClippingRectangle = ContextField<Rectangle?>("_clippingRect");

        private static Func<MapOverlayDrawContext, T> ContextField<T>(string name)
        {
            var context = Expression.Parameter(typeof(MapOverlayDrawContext));
            return Expression.Lambda<Func<MapOverlayDrawContext, T>>(Expression.Field(context, name), context).Compile();
        }

        public override void Draw(ref MapOverlayDrawContext context, ref string text)
        {
            SariaSentryTooltip.Clear();
            if (!SariaSentryUISystem.ShowMapMarkers) return;
            Texture2D marker = ModContent.Request<Texture2D>("SariaMod/MapMarker").Value;
            bool panelHasPointer = SariaSentryUISystem.CapturesPointer;
            for (int i = 0; i < SariaSentryUISystem.Entries.Count; i++)
            {
                var entry = SariaSentryUISystem.Entries[i];
                if (!SariaSentryUISystem.IsCurrent(entry)) continue;

                var result = context.Draw(marker, entry.Projectile.Center / 16f,
                    GetMarkerColor(entry.Definition.MarkerColor), new SpriteFrame(1, 1, 0, 0),
                    0.75f, panelHasPointer ? 0.75f : 0.9f, Alignment.Center);
                if (result.IsMouseOver && !panelHasPointer)
                {
                    text = string.Empty;
                    SariaSentryTooltip.Show(entry);
                }
            }
            DrawNumbers(ref context, marker.Height);
        }

        private static void DrawNumbers(ref MapOverlayDrawContext context, int markerHeight)
        {
            if (!SariaSentryUISystem.ShowMapMarkers || !SariaSentryUISystem.CapturesPointer) return;
            Vector2 mapPosition = MapPosition(context), mapOffset = MapOffset(context);
            float mapScale = MapScale(context), drawScale = DrawScale(context);
            Rectangle? clippingRectangle = ClippingRectangle(context);
            float scale = 0.8f * drawScale;
            for (int i = 0; i < SariaSentryUISystem.Entries.Count; i++)
            {
                var entry = SariaSentryUISystem.Entries[i];
                if (!SariaSentryUISystem.IsCurrent(entry)) continue;
                Vector2 position = (entry.Projectile.Center / 16f - mapPosition) * mapScale + mapOffset;
                if (clippingRectangle is Rectangle mapClip && !mapClip.Contains(position.ToPoint())) continue;
                position.Y -= (markerHeight * 0.75f * 0.5f + 3f) * drawScale;
                string number = (i + 1).ToString();
                Vector2 size = FontAssets.MouseText.Value.MeasureString(number) * scale;
                Rectangle bounds = new Rectangle((int)Math.Floor(position.X - size.X * 0.5f) - 2,
                    (int)Math.Floor(position.Y - size.Y) - 2, (int)Math.Ceiling(size.X) + 4, (int)Math.Ceiling(size.Y) + 4);
                if (clippingRectangle is Rectangle clip && !clip.Contains(bounds)) continue;
                Utils.DrawBorderString(Main.spriteBatch, number, position, new Color(239, 230, 216), scale, 0.5f, 1f);
            }
        }

        internal static Color GetMarkerColor(SariaSentryMarkerColor color) => color switch
        {
            SariaSentryMarkerColor.Psychic => Color.HotPink,
            SariaSentryMarkerColor.Water => new Color(70, 160, 255),
            SariaSentryMarkerColor.Fire => Color.Lerp(new Color(255, 65, 35), new Color(255, 160, 35),
                0.5f + 0.5f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 3f)),
            SariaSentryMarkerColor.Electric => new Color(255, 230, 70),
            SariaSentryMarkerColor.GemGreen => new Color(65, 220, 115),
            SariaSentryMarkerColor.GemPurple => new Color(190, 90, 210),
            SariaSentryMarkerColor.GemRed => new Color(225, 65, 85),
            SariaSentryMarkerColor.GemSilver => new Color(210, 218, 230),
            SariaSentryMarkerColor.Bug => new Color(255, 155, 45),
            SariaSentryMarkerColor.Ghost => new Color(95, 45, 150),
            _ => Color.White,
        };
    }
}
