using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Dusts
{
    public sealed partial class LocatorLightShapeDust : ModDust
    {
        private const int MaximumPoints = 28;
        private static readonly Shape[] shapes = new Shape[Main.maxDust];
        private static ulong nextGeneration;
        private static readonly BoltSetup[] boltSetups = CreateBoltSetups();
        private static bool drawingDust;
        private delegate void PushSprite(SpriteBatch batch, Texture2D texture,
            float sourceX, float sourceY, float sourceWidth, float sourceHeight,
            float x, float y, float width, float height, Color color,
            float originX, float originY, float sin, float cos, float depth, byte effects);
        private static readonly PushSprite pushSprite = CreateSpriteWriter();

        private static PushSprite CreateSpriteWriter()
        {
            MethodInfo method = typeof(SpriteBatch).GetMethod("PushSprite", BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) return null;
            try { return (PushSprite)method.CreateDelegate(typeof(PushSprite)); }
            catch (ArgumentException) { return null; }
        }

        private struct Point
        {
            internal bool Active;
            internal Vector2 Position;
            internal Rectangle Frame;
            internal Color Color, Primary, Secondary;
            internal float Scale, FadeIn;
            internal Vector3 Light;
        }

        private sealed class Shape
        {
            internal readonly Point[] Points = new Point[MaximumPoints];
            internal Dust Owner;
            internal int Count;
            internal Vector2 Velocity;
            internal float Rotation;
            internal object Guide;
            internal Vector2[] GuidanceOffsets;
            internal ulong Generation;
            internal bool EmitLight;
            internal bool ImpactBounds;
            internal float ContourWidth;
            internal bool Batched;
        }

        internal readonly struct Handle
        {
            private readonly Dust dust;
            private readonly ulong generation;
            internal Handle(Dust dust, ulong generation) { this.dust = dust; this.generation = generation; }
            internal Dust Dust => dust?.customData is Shape shape && ReferenceEquals(shape.Owner, dust)
                && shape.Generation == generation ? dust : null;
        }

        internal static Handle Capture(Dust dust) => dust?.customData is Shape shape && ReferenceEquals(shape.Owner, dust)
            ? new Handle(dust, shape.Generation) : default;

        private sealed class BoltSetup
        {
            internal readonly Color[] Colors;
            internal BoltSetup(int segments)
            {
                Colors = new Color[segments * 4];
                for (int segment = 0; segment < segments; segment++)
                    for (int point = 0; point <= 3; point++)
                        Colors[segment * 4 + point] = Color.Lerp(Color.DarkViolet, Color.MediumPurple, point / 3f)
                            * (1f - segment / (float)segments);
            }
        }

        private static BoltSetup[] CreateBoltSetups()
        {
            var result = new BoltSetup[7];
            for (int i = 0; i < result.Length; i++) result[i] = new BoltSetup(i + 1);
            return result;
        }

        public override string Texture => "Terraria/Images/Dust";

        public override void Load() => On.Terraria.Main.DrawDust += DrawDust;

        public override void Unload()
        {
            On.Terraria.Main.DrawDust -= DrawDust;
            Clear();
            drawingDust = false;
        }

        internal static void Clear()
        {
            foreach (Shape shape in shapes)
                if (shape?.Owner is Dust owner && ReferenceEquals(owner.customData, shape)) owner.active = false;
            Array.Clear(shapes, 0, shapes.Length);
        }

        public override void OnSpawn(Dust dust)
        {
            dust.color = Color.Transparent;
            dust.noGravity = true;
            dust.noLight = true;
        }

        internal static Dust SpawnLightning(Vector2 start, Vector2 velocity, float direction,
            float size, int segments, bool doublePrecisionAngles = false)
            => SpawnLightningCore(start, velocity, direction, size, segments, doublePrecisionAngles, false);

        internal static Dust SpawnImpactLightning(Vector2 start, float direction, float size, int segments)
            => SpawnLightningCore(start, Vector2.Zero, direction, size, segments, false, true);

        private static Dust SpawnLightningCore(Vector2 start, Vector2 velocity, float direction,
            float size, int segments, bool doublePrecisionAngles, bool impactBounds)
        {
            if (segments < 1 || segments > boltSetups.Length) return null;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorShapeSpawn);
            Shape shape = null;
            Dust owner = null;
            Vector2 current = start;
            bool reserved = false;
            BoltSetup setup = boltSetups[segments - 1];
            for (int segment = 0; segment < segments; segment++)
            {
                float angle = direction + Main.rand.NextFloat(-0.8f, 0.8f);
                Vector2 next = current + (doublePrecisionAngles
                    ? new Vector2((float)Math.Cos(angle) * size, (float)Math.Sin(angle) * size)
                    : new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * size);
                if (segment == 0) reserved = VisualDustLimiter.TryReserveHalfCapacitySlot();
                if (reserved)
                    for (int point = 0; point <= 3; point++)
                    {
                        float progress = point / 3f;
                        AddPoint(ref shape, ref owner, Vector2.Lerp(current, next, progress), velocity,
                            Color.Lerp(Color.DarkViolet, Color.MediumPurple, progress),
                            setup.Colors[segment * 4 + point], Main.rand.NextFloat(1f, 1.6f), 1.5f, impactBounds);
                    }
                current = next;
            }
            if (shape != null) PositionOwner(shape, DrawBounds());
            return owner;
        }

        internal static Dust SpawnTriangle(Vector2 position, Vector2 velocity, float rotation, float size, Color color)
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorShapeSpawn);
            if (!VisualDustLimiter.TryReserveHalfCapacitySlot()) return null;
            Vector2 a = new Vector2(size, 0f).RotatedBy(rotation);
            Vector2 b = new Vector2(size, 0f).RotatedBy(rotation + MathHelper.TwoPi / 3f);
            Vector2 c = new Vector2(size, 0f).RotatedBy(rotation + MathHelper.TwoPi * 2f / 3f);
            Shape shape = null;
            Dust owner = null;
            for (int edge = 0; edge < 3; edge++)
            {
                float progress = edge / 3f;
                AddPoint(ref shape, ref owner, position + Vector2.Lerp(a, b, progress), velocity, color, color, .8f, 1f);
                AddPoint(ref shape, ref owner, position + Vector2.Lerp(b, c, progress), velocity, color, color, .8f, 1f);
                AddPoint(ref shape, ref owner, position + Vector2.Lerp(c, a, progress), velocity, color, color, .8f, 1f);
            }
            if (shape != null) PositionOwner(shape, DrawBounds());
            return owner;
        }

        private static void AddPoint(ref Shape shape, ref Dust owner, Vector2 position, Vector2 velocity,
            Color spawnColor, Color color, float scale, float fadeIn, bool impactBounds = false)
        {
            if (impactBounds && !ImpactDrawBounds().Contains(position.ToPoint())) return;
            Rectangle frame;
            if (owner == null)
            {
                Dust dust = Dust.NewDustPerfect(impactBounds ? NativeViewAnchor(position) : position, 267, velocity, 0, spawnColor, scale);
                int index = dust.dustIndex;
                if ((uint)index >= shapes.Length || !ReferenceEquals(Main.dust[index], dust)
                    || !dust.active || dust.type != 267) return;
                owner = dust;
                shape = shapes[index] ??= new Shape();
                shape.Owner = owner;
                shape.Generation = ++nextGeneration;
                shape.EmitLight = true;
                shape.ImpactBounds = impactBounds;
                shape.ContourWidth = 0f;
                shape.Batched = false;
                shape.Count = 0;
                shape.Guide = null;
                shape.Velocity = velocity;
                shape.Rotation = 0f;
                frame = dust.frame;
                scale = dust.scale;
                dust.type = ModContent.DustType<LocatorLightShapeDust>();
                dust.customData = shape;
                dust.color = Color.Transparent;
                dust.scale = 1f;
                dust.rotation = 0f;
                dust.velocity = Vector2.Zero;
                dust.noGravity = true;
                dust.noLight = true;
                dust.shader = null;
            }
            else
            {
                if (!impactBounds && !CanSpawnPoint(position)) return;
                // Retain native type-267 initialization and random-call order,
                // without allocating a dust slot for each point in the shape.
                Main.rand.Next(1);
                Main.rand.Next(1);
                Main.rand.Next(-20, 21);
                Main.rand.Next(-20, 21);
                frame = new Rectangle(670, 60 + 10 * Main.rand.Next(3), 8, 8);
                scale *= 1f + Main.rand.Next(-20, 21) * .01f;
            }
            shape.Points[shape.Count++] = new Point
            {
                Active = true, Position = position, Frame = frame, Color = color, Scale = scale, FadeIn = fadeIn,
                Primary = new Color(color.R, color.G, color.B, 0),
                Secondary = new Color(Math.Max(0, color.R * 2 - 255), Math.Max(0, color.G * 2 - 255),
                    Math.Max(0, color.B * 2 - 255), 0),
                Light = new Vector3(color.R / 255f, color.G / 255f, color.B / 255f)
            };
        }

        internal static Dust SpawnGuidedHexagon(Vector2 center, object guide, float width = 4.5f)
        {
            if (!VisualDustLimiter.TryReserveHalfCapacitySlot()) return null;
            Shape shape = null;
            Dust owner = null;
            for (int edge = 0; edge < 6; edge++)
            {
                Vector2 a = (edge * MathHelper.TwoPi / 6f).ToRotationVector2();
                AddPoint(ref shape, ref owner, center + a, Vector2.Zero,
                    Color.White, Color.White, .8f, 1f, true);
            }
            if (shape != null)
            {
                shape.EmitLight = false;
                shape.ContourWidth = width;
                PositionOwner(shape, DrawBounds());
            }
            return BeginTriangleGuidance(owner, guide, center) ? owner : null;
        }

        private static bool CanSpawnPoint(Vector2 position)
        {
            if (Main.gameMenu || Main.gamePaused || WorldGen.gen || Main.netMode == NetmodeID.Server) return false;
            int margin = (int)(400f * (1f - Dust.dCount));
            var bounds = new Rectangle((int)(Main.screenPosition.X - margin), (int)(Main.screenPosition.Y - margin),
                Main.screenWidth + margin * 2, Main.screenHeight + margin * 2);
            return bounds.Intersects(new Rectangle((int)position.X, (int)position.Y, 10, 10));
        }

        public override bool Update(Dust dust)
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorShapeUpdate);
            if (dust.customData is not Shape shape || !ReferenceEquals(shape.Owner, dust))
            {
                dust.active = false;
                return false;
            }
            Vector2 movement = shape.Velocity;
            shape.Rotation += movement.X < 0f ? -1f : 1f;
            shape.Velocity.Y *= .98f;
            shape.Velocity.X *= .98f;
            shape.Velocity.X *= .99f;
            shape.Rotation += shape.Velocity.X * .5f;
            shape.Velocity *= .92f;
            bool any = false;
            int updated = 0;
            // A shape's points sit a few pixels apart, so most fall on one tile.
            // Lights are merged per tile by maximum anyway (Items/Strange/
            // LocatorPelletLights.cs), so neighbouring points on the same tile are
            // merged here first and handed over once: the same light, fewer lookups.
            bool lightRun = false;
            int lightX = 0, lightY = 0;
            Vector2 lightPosition = default;
            Vector3 lightColor = default;
            for (int i = 0; i < shape.Count; i++)
            {
                ref Point point = ref shape.Points[i];
                if (!point.Active) continue;
                updated++;
                if (point.Scale > 10f) point.Active = false;
                point.Position += movement;
                point.Scale += .02f;
                if (shape.EmitLight)
                {
                    float strength = Math.Min(1f, point.Scale * .8f);
                    Vector3 light = point.Light * strength;
                    int x = (int)(point.Position.X / 16f), y = (int)(point.Position.Y / 16f);
                    if (lightRun && x == lightX && y == lightY) lightColor = Vector3.Max(lightColor, light);
                    else
                    {
                        if (lightRun) global::SariaMod.Items.Strange.LocatorPelletLights.Add(lightPosition, lightColor);
                        lightRun = true;
                        lightX = x; lightY = y;
                        lightPosition = point.Position;
                        lightColor = light;
                    }
                }
                if (point.FadeIn > 0f && point.FadeIn < 100f)
                {
                    point.Scale += .03f;
                    if (point.Scale > point.FadeIn) point.FadeIn = 0f;
                }
                else point.Scale -= .01f;
                if (point.FadeIn == 0f) point.Scale -= .04f;
                if ((!shape.ImpactBounds && point.Position.Y > Main.screenPosition.Y + Main.screenHeight) || point.Scale < .1f)
                    point.Active = false;
                any |= point.Active;
            }
            if (lightRun) global::SariaMod.Items.Strange.LocatorPelletLights.Add(lightPosition, lightColor);
            dust.active = any;
            LocatorVisualDiagnostics.RecordShapeUpdate(updated, shape.EmitLight ? updated : 0);
            if (any) PositionOwner(shape, DrawBounds());
            return false;
        }

        private static Rectangle DrawBounds() => new((int)Main.screenPosition.X - 1000,
            (int)Main.screenPosition.Y - 1050, Main.screenWidth + 2000, Main.screenHeight + 2100);

        private static Rectangle ImpactDrawBounds()
        {
            Vector2 screen = new(Main.screenWidth, Main.screenHeight);
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 size = screen / new Vector2(Math.Max(.01f, zoom.X), Math.Max(.01f, zoom.Y));
            Vector2 start = Main.screenPosition + (screen - size) * .5f - new Vector2(192f);
            return new Rectangle((int)MathF.Floor(start.X), (int)MathF.Floor(start.Y),
                (int)MathF.Ceiling(size.X) + 385, (int)MathF.Ceiling(size.Y) + 385);
        }

        private static Vector2 NativeViewAnchor(Vector2 position) => Vector2.Clamp(position,
            Main.screenPosition + new Vector2(10f), Main.screenPosition
                + new Vector2(Math.Max(10, Main.screenWidth - 10), Math.Max(10, Main.screenHeight - 10)));

        private static void PositionOwner(Shape shape, Rectangle bounds)
        {
            if (shape.ImpactBounds) bounds = ImpactDrawBounds();
            for (int i = 0; i < shape.Count; i++)
                if (shape.Points[i].Active
                    && bounds.Intersects(new Rectangle((int)shape.Points[i].Position.X, (int)shape.Points[i].Position.Y, 4, 4)))
                {
                    shape.Owner.position = shape.ImpactBounds ? NativeViewAnchor(shape.Points[i].Position) : shape.Points[i].Position;
                    return;
                }
        }

        // Swarm pellet shapes (LocatorLightShapeVisuals.SpawnSwarmPellet*) draw
        // together in one batch before Terraria's own dust pass, instead of one
        // at a time from GetAlpha. Terraria's pass also looks up the tile light
        // for each shape and draws an invisible sprite for it; neither is needed,
        // so these shapes are hidden from that pass (marked inactive while it
        // runs, then restored). Same sprites, frames, colours, scale, rotation
        // and blending as GetAlpha draws; the only difference is that they now
        // sit under the other dust instead of mixed into its order.
        internal static void DrawInBatch(Dust dust)
        {
            if (dust?.customData is Shape shape && ReferenceEquals(shape.Owner, dust)
                && shape.ContourWidth <= 0f && !shape.ImpactBounds)
                shape.Batched = true;
        }

        private static readonly int[] hiddenDust = new int[Main.maxDust];

        private static void DrawDust(On.Terraria.Main.orig_DrawDust orig, Main self)
        {
            bool previous = drawingDust;
            drawingDust = true;
            int hidden = 0;
            try
            {
                int batched = 0;
                using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorShapeVisibility))
                {
                    Rectangle bounds = DrawBounds();
                    int type = ModContent.DustType<LocatorLightShapeDust>();
                    for (int i = 0; i < Math.Min(Main.maxDust, Main.dust.Length); i++)
                        if (Main.dust[i] is { active: true } dust && dust.type == type
                            && dust.customData is Shape shape && ReferenceEquals(shape.Owner, dust))
                        {
                            PositionOwner(shape, bounds);
                            if (shape.Batched && hidden < hiddenDust.Length) hiddenDust[hidden++] = i;
                        }
                }
                if (hidden > 0)
                {
                    using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorShapeDraw);
                    Rectangle bounds = DrawBounds();
                    Texture2D texture = TextureAssets.Dust.Value;
                    // Terraria's own dust pass settings (Main.DrawDust).
                    Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
                    try
                    {
                        for (int n = 0; n < hidden; n++)
                        {
                            Dust dust = Main.dust[hiddenDust[n]];
                            DrawPoints(dust, (Shape)dust.customData, texture, bounds);
                            if (dust.active) { dust.active = false; hiddenDust[batched++] = hiddenDust[n]; }
                        }
                    }
                    finally { Main.spriteBatch.End(); }
                }
                hidden = batched;
                orig(self);
            }
            finally
            {
                // Restore only carriers nothing replaced while they were hidden.
                int type = ModContent.DustType<LocatorLightShapeDust>();
                for (int n = 0; n < hidden; n++)
                    if (Main.dust[hiddenDust[n]] is { active: false } dust && dust.type == type
                        && dust.customData is Shape shape && ReferenceEquals(shape.Owner, dust))
                        dust.active = true;
                drawingDust = previous;
            }
        }

        public override Color? GetAlpha(Dust dust, Color lightColor)
        {
            if (!drawingDust || dust.customData is not Shape shape || !ReferenceEquals(shape.Owner, dust))
                return Color.Transparent;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorShapeDraw);
            Rectangle bounds = shape.ImpactBounds ? ImpactDrawBounds() : DrawBounds();
            Texture2D texture = TextureAssets.Dust.Value;
            if (shape.ContourWidth > 0f)
            {
                DrawContour(shape, texture, bounds);
                return Color.Transparent;
            }
            DrawPoints(dust, shape, texture, bounds);
            return Color.Transparent;
        }

        private static void DrawPoints(Dust dust, Shape shape, Texture2D texture, Rectangle bounds)
        {
            float sourceWidth = 8f / texture.Width, sourceHeight = 8f / texture.Height;
            float originX = 4f / sourceWidth / texture.Width, originY = 4f / sourceHeight / texture.Height;
            float sourceX = 670f / texture.Width;
            float sin = (float)Math.Sin(shape.Rotation), cos = (float)Math.Cos(shape.Rotation);
            bool any = false;
            int sprites = 0;
            for (int i = 0; i < shape.Count; i++)
            {
                ref Point point = ref shape.Points[i];
                if (!point.Active) continue;
                if (!bounds.Intersects(new Rectangle((int)point.Position.X, (int)point.Position.Y, 4, 4)))
                {
                    point.Active = false;
                    continue;
                }
                any = true;
                sprites += point.Secondary.PackedValue != 0 ? 2 : 1;
                Vector2 position = point.Position - Main.screenPosition;
                if (pushSprite != null && point.Frame.X == 670 && point.Frame.Width == 8 && point.Frame.Height == 8)
                {
                    float sourceY = point.Frame.Y / (float)texture.Height;
                    float size = point.Scale * 8f;
                    pushSprite(Main.spriteBatch, texture, sourceX, sourceY, sourceWidth, sourceHeight,
                        position.X, position.Y, size, size, point.Primary, originX, originY, sin, cos, 0f, 0);
                    if (point.Secondary.PackedValue != 0)
                        pushSprite(Main.spriteBatch, texture, sourceX, sourceY, sourceWidth, sourceHeight,
                            position.X, position.Y, size, size, point.Secondary, originX, originY, sin, cos, 0f, 0);
                    continue;
                }
                Main.spriteBatch.Draw(texture, position, point.Frame, point.Primary, shape.Rotation,
                    new Vector2(4f), point.Scale, SpriteEffects.None, 0f);
                if (point.Secondary.PackedValue != 0)
                    Main.spriteBatch.Draw(texture, position, point.Frame, point.Secondary, shape.Rotation,
                        new Vector2(4f), point.Scale, SpriteEffects.None, 0f);
            }
            dust.active = any;
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorShapeSpritesSubmitted, sprites);
        }

        private static void DrawContour(Shape shape, Texture2D texture, Rectangle bounds)
        {
            var projectile = (shape.Guide as ModProjectile)?.Projectile;
            Vector2 offset = new(0f, projectile?.gfxOffY ?? 0f);
            int submitted = 0;
            for (int i = 0; i < shape.Count; i++)
            {
                ref Point a = ref shape.Points[i];
                ref Point b = ref shape.Points[(i + 1) % shape.Count];
                if (!a.Active || !b.Active) continue;
                Vector2 delta = b.Position - a.Position;
                float length = delta.Length();
                if (length <= 1f || !bounds.Intersects(new Rectangle(
                    (int)Math.Min(a.Position.X, b.Position.X) - 8, (int)Math.Min(a.Position.Y, b.Position.Y) - 8,
                    (int)Math.Abs(delta.X) + 16, (int)Math.Abs(delta.Y) + 16))) continue;
                Vector2 position = (a.Position + b.Position) * .5f - Main.screenPosition + offset;
                // Stretch the bright center of the existing dust artwork along each
                // edge. Its vertical falloff joins the corners without dotted heads.
                Rectangle source = new(a.Frame.X + 3, a.Frame.Y + 2, 2, 4);
                Color color = a.Color;
                Color highlight = Color.Lerp(color, Color.White, .5f) * .9f;
                if (projectile != null) { color = projectile.GetAlpha(color); highlight = projectile.GetAlpha(highlight); }
                float rotation = delta.ToRotation();
                Main.spriteBatch.Draw(texture, position, source, color, rotation, new Vector2(1f, 2f),
                    new Vector2((length + .5f) / 2f, shape.ContourWidth / 4f), SpriteEffects.None, 0f);
                Main.spriteBatch.Draw(texture, position, source, highlight, rotation, new Vector2(1f, 2f),
                    new Vector2((length + .5f) / 2f, shape.ContourWidth / 8f), SpriteEffects.None, 0f);
                submitted += 2;
            }
            LocatorVisualDiagnostics.Count(PerformanceCounter.LocatorShapeSpritesSubmitted, submitted);
        }
    }
}
