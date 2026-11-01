using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldDrawSystem : ModSystem
    {
        private const float DrawPadding = 1100f;
        private static readonly List<Projectile> fields = new(12);
        private struct FieldSprite
        {
            internal Vector2 Position;
            internal float Scale, Aspect, Rotation, Opacity;
            internal Color Color;
            internal int Texture;
            internal bool Rim;
        }
        private struct Neighbor
        {
            internal Vector2 Center;
            internal bool Linked, Kept;
        }
        private static readonly FieldSprite[] sprites = new FieldSprite[256];
        private static readonly Neighbor[] neighbors = new Neighbor[Main.maxProjectiles];
        private static readonly uint[] rimMemberMarks = new uint[Main.maxProjectiles];
        private static uint rimMemberStamp;
        private static int spriteCount, neighborCount;
        private static RasterizerState clippedRasterizer, layerRasterizer;
        private static Vector2 viewMin, viewMax;
        private static Matrix transform;
        private static bool subscribed, preview;
        internal static bool RearLayerAvailable { get; private set; }
        internal static bool ForegroundLayerAvailable { get; private set; }

        public override void Load()
        {
            if (Main.dedServ) return;
            IL.Terraria.Main.DoDraw += InjectRearLayer;
            LoadGlowLayer();
            subscribed = true;
        }

        private static void InjectRearLayer(ILContext il)
        {
            RearLayerAvailable = false;
            var cursor = new ILCursor(il);
            if (cursor.TryGotoNext(MoveType.Before, instruction => instruction.MatchCall("Terraria.Main", "DoDraw_WallsTilesNPCs")))
            {
                cursor.EmitDelegate(DrawRearLayer);
                RearLayerAvailable = true;
            }
            PsychicReserveDiagnostics.RecordFieldLayer(RearLayerAvailable);
            ForegroundLayerAvailable = false;
            var foreground = new ILCursor(il);
            if (foreground.TryGotoNext(MoveType.Before, instruction => instruction.MatchCall("Terraria.Main", "DrawInfernoRings")))
            {
                foreground.EmitDelegate(DrawForegroundLayer);
                ForegroundLayerAvailable = true;
            }
            PsychicReserveDiagnostics.RecordFieldForeground(ForegroundLayerAvailable);
        }

        private static void DrawRearLayer() => DrawWorldLayer(true, true);
        private static void DrawForegroundLayer() => DrawForegroundWorldLayer(true);
        internal static void DrawForegroundWorldLayer(bool batchOpen) => DrawWorldPass(false, batchOpen, true);
        public override void PostDrawTiles()
        {
            if (!RearLayerAvailable) DrawWorldLayer(true, false);
            DrawWorldLayer(false, false);
            if (!ForegroundLayerAvailable) DrawForegroundWorldLayer(false);
        }
        public override void OnWorldLoad()
        { fields.Clear(); linkedForDrawing.Clear(); neighborCount = 0; ClearRetirements(); ClearGaps(); ClearRimRecords(); lifecycleEnabled = true; }
        public override void OnWorldUnload()
        { lifecycleEnabled = false; ClearRetirements(); ClearGaps(); ClearRimRecords(); fields.Clear(); linkedForDrawing.Clear(); neighborCount = 0; }
        public override void Unload()
        {
            if (subscribed) { IL.Terraria.Main.DoDraw -= InjectRearLayer; UnloadGlowLayer(); }
            subscribed = RearLayerAvailable = ForegroundLayerAvailable = false;
            lifecycleEnabled = false; ClearRetirements();
            ClearGaps(); ClearRimRecords();
            fields.Clear(); linkedForDrawing.Clear(); neighborCount = 0;
            if (!Main.dedServ) Main.QueueMainThreadAction(DisposeRenderer);
        }
        private static void DisposeRenderer()
        { clippedRasterizer?.Dispose(); clippedRasterizer = null; spriteCount = neighborCount = 0; }

        internal static void DrawWorldLayer(bool rear, bool batchOpen)
            => DrawWorldPass(rear, batchOpen, false);

        private static void DrawWorldPass(bool rear, bool batchOpen, bool foreground)
        {
            if (Main.dedServ || Main.gameMenu) return;
            if (rear && !foreground) unchecked { rimFrame++; }
            PsychicFieldSystem.CopyActiveFields(fields);
            PrepareThinning();
            if (rear && !foreground) PsychicReserveDiagnostics.RecordFieldScene(fields, retirementCount);
            if (fields.Count == 0 && retirementCount == 0) return;
            preview = false;
            SetView(Main.GameViewMatrix.TransformationMatrix);
            bool visible = false;
            foreach (Projectile p in fields)
                if (Visible(((PsychicFieldProjectile)p.ModProjectile).DrawingCenter, DrawPadding)) { visible = true; break; }
            if (!visible && !HasVisibleRetirement() && (!rear || foreground || DrawCenterLinks(false) == 0)) return;
            using var timing = PsychicReserveDiagnostics.MeasureFieldDraw();
            RovaCoreLayerWarp.BatchState previous = default;
            if (batchOpen) { previous = new RovaCoreLayerWarp.BatchState(Main.spriteBatch); Main.spriteBatch.End(); transform = previous.Transform; }
            try { DrawLayer(rear, null, 1f, foreground); }
            finally { if (batchOpen) previous.Restore(Main.spriteBatch); }
        }

        internal static void DrawPreview(PsychicFieldProjectile field, float minimumWidth)
        {
            if (Main.dedServ) return;
            var previous = new RovaCoreLayerWarp.BatchState(Main.spriteBatch);
            Main.spriteBatch.End();
            Main.spriteBatch.GraphicsDevice.RasterizerState = previous.Rasterizer;
            preview = true; transform = previous.Transform;
            try
            {
                float width = Math.Max(1f, minimumWidth / 8f);
                DrawLayer(true, field, width); DrawLayer(false, field, width); DrawLayer(false, field, width, true);
            }
            finally { preview = false; previous.Restore(Main.spriteBatch); }
        }

        private static void SetView(Matrix matrix)
        {
            transform = matrix;
            Matrix inverse = Matrix.Invert(matrix);
            Vector2 a = Vector2.Transform(Vector2.Zero, inverse) + Main.screenPosition;
            Vector2 b = Vector2.Transform(new Vector2(Main.screenWidth, Main.screenHeight), inverse) + Main.screenPosition;
            viewMin = Vector2.Min(a, b); viewMax = Vector2.Max(a, b);
        }
        private static bool Visible(Vector2 position, float padding)
        {
            if (preview) return true;
            position = fieldPivot + (position - fieldPivot) * fieldScale;
            padding *= fieldScale;
            return position.X + padding >= viewMin.X && position.Y + padding >= viewMin.Y
                && position.X - padding <= viewMax.X && position.Y - padding <= viewMax.Y;
        }

        private static void DrawLayer(bool rear, PsychicFieldProjectile single, float widthScale, bool foreground = false)
        {
            GraphicsDevice device = Main.spriteBatch.GraphicsDevice;
            BlendState blend = device.BlendState; DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState; SamplerState sampler = device.SamplerStates[0];
            Texture texture = device.Textures[0];
            try
            {
                device.BlendState = BlendState.AlphaBlend; device.DepthStencilState = DepthStencilState.None;
                RasterizerState drawState = preview && rasterizer.ScissorTestEnable
                    ? clippedRasterizer ??= new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true }
                    : RasterizerState.CullNone;
                layerRasterizer = drawState;
                BuildSprites(rear, widthScale);
                PsychicSpriteBatch.Begin(Vector2.Zero, 1f, 1f);
                PsychicSpriteBatch.UseIndexedGeometry();
                PsychicSpriteBatch.SetTransform(transform);
                PsychicSpriteBatch.SetRasterizer(drawState);
                if (single != null) DrawField(single, rear, foreground);
                else foreach (Projectile p in fields)
                    if (p.active && p.ModProjectile is PsychicFieldProjectile field && Visible(field.DrawingCenter, DrawPadding)) DrawField(field, rear, foreground);
                if (single == null && rear && !foreground) { DrawGaps(); DrawCenterLinks(true); }
                hasRimGap = false;
                if (single == null) DrawRetirements(rear, foreground);
                PsychicSpriteBatch.Flush();
            }
            finally
            {
                neighborCount = 0;
                device.BlendState = blend; device.DepthStencilState = depth; device.RasterizerState = rasterizer;
                device.SamplerStates[0] = sampler; device.Textures[0] = texture;
            }
        }

        // Barriers stacked on, or close to, the same spot (centres within 224 px).
        // Each barrier's body (the four large rear glows and the interior) is
        // drawn at 1/overlap strength so overlapping barriers look like one. In a
        // stack only a few bodies are drawn: once per pass, barriers are taken in
        // field id order and a barrier keeps its body unless 2 barriers already
        // kept are within 224 px. Body coverage counts only kept barriers, so the
        // kept bodies add up to one barrier's brightness, and every barrier has a
        // kept body nearby, so a crowd has no empty spots. Rims are thin strips
        // and cheap to fill: every barrier draws its rim, with the original
        // coverage that counts all barriers.
        // (2026-10-31, first version: per-barrier rank in its own stack, rims
        // included. Overlapping staff grids could leave spots where no barrier
        // was drawn and dimmed the rims of the rest; see
        // Learning/Performance/PsychicBarrierGpuOptimization20261031.txt.)
        private const float StackDistance = PsychicFieldSystem.FieldRadius * .35f;
        private const int StackKeep = 2;
        private static readonly bool[] bodyThinned = new bool[Main.maxProjectiles];
        private static readonly ulong[] thinIds = new ulong[Main.maxProjectiles];
        private static readonly int[] thinSlots = new int[Main.maxProjectiles];
        private static readonly Vector2[] keptCenters = new Vector2[Main.maxProjectiles];
        // Kept centers by grid cell (a little over StackDistance wide), so a barrier
        // only checks kept barriers in its own and the eight neighbouring cells.
        // Same result as checking every kept barrier: anything closer than
        // StackDistance is in one of those cells. Before (2026-11-01) every barrier
        // checked every kept one, four times per frame: about 2 ms of the 2.7 ms
        // barrier draw with 600 barriers mostly off screen
        // (performance-samples-20261101-082944-887-SP-60960.csv).
        private const float StackCell = StackDistance + 16f;
        private const int StackBuckets = 2048;
        private static readonly int[] stackBucketHead = new int[StackBuckets];
        private static readonly long[] stackBucketCell = new long[StackBuckets];
        private static readonly uint[] stackBucketStamp = new uint[StackBuckets];
        private static readonly int[] keptNext = new int[Main.maxProjectiles];
        private static uint stackStamp;

        private static void PrepareThinning()
        {
            int count = 0;
            foreach (Projectile p in fields)
            {
                if (!p.active || p.ModProjectile is not PsychicFieldProjectile field) continue;
                bodyThinned[p.whoAmI] = false;
                thinIds[count] = field.FieldId;
                thinSlots[count++] = p.whoAmI;
            }
            // Ids are unique, so the order is the same every frame and in every pass.
            Array.Sort(thinIds, thinSlots, 0, count);
            if (++stackStamp == 0) { Array.Clear(stackBucketStamp, 0, StackBuckets); stackStamp = 1; }
            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                Projectile p = Main.projectile[thinSlots[i]];
                Vector2 center = ((PsychicFieldProjectile)p.ModProjectile).DrawingCenter + new Vector2(0f, p.gfxOffY);
                // A center that is not finite is never close to anything (NaN and infinite distances).
                bool finite = float.IsFinite(center.X) && float.IsFinite(center.Y);
                int close = 0;
                if (finite)
                {
                    int cellX = StackCellOf(center.X), cellY = StackCellOf(center.Y);
                    for (int x = cellX - 1; x <= cellX + 1 && close < StackKeep; x++)
                    for (int y = cellY - 1; y <= cellY + 1 && close < StackKeep; y++)
                        for (int k = stackBucketHead[StackBucket(x, y, false)]; k >= 0 && close < StackKeep; k = keptNext[k])
                            if (Vector2.DistanceSquared(center, keptCenters[k]) < StackDistance * StackDistance) close++;
                }
                if (close >= StackKeep) { bodyThinned[p.whoAmI] = true; continue; }
                keptCenters[kept] = center;
                if (finite)
                {
                    int bucket = StackBucket(StackCellOf(center.X), StackCellOf(center.Y), true);
                    keptNext[kept] = stackBucketHead[bucket];
                    stackBucketHead[bucket] = kept;
                }
                kept++;
            }
        }

        private static int StackCellOf(float value) => (int)Math.Clamp(MathF.Floor(value / StackCell), -1e6f, 1e6f);

        // The bucket of a cell (open addressing); an empty, unclaimed bucket has head -1.
        private static int StackBucket(int x, int y, bool claim)
        {
            long cell = ((long)x << 32) | (uint)y;
            int bucket = (int)((uint)(x * 73856093 ^ y * 19349663) & (StackBuckets - 1));
            while (stackBucketStamp[bucket] == stackStamp)
            {
                if (stackBucketCell[bucket] == cell) return bucket;
                bucket = (bucket + 1) & (StackBuckets - 1);
            }
            if (claim) { stackBucketStamp[bucket] = stackStamp; stackBucketCell[bucket] = cell; }
            stackBucketHead[bucket] = -1;
            return bucket;
        }

        private static bool DrawsBody(PsychicFieldProjectile field) => preview || !bodyThinned[field.Projectile.whoAmI];

        private static Color LiquidColor(float phase, bool rear)
        {
            Color blue = rear ? new Color(28, 12, 169) : new Color(66, 37, 212);
            Color pink = rear ? new Color(184, 8, 121) : new Color(225, 34, 174);
            return Color.Lerp(blue, pink, .5f + .5f * MathF.Sin(phase));
        }

        private static void PrepareNeighbors(PsychicFieldProjectile field, bool needsRim)
        {
            hasRimGap = false;
            neighborCount = 0;
            if (preview) return;
            if (needsRim)
            {
                PrepareVisualGap(field.Projectile, rimGap);
                hasRimGap = rimGap.HoleCount > 0;
                if (++rimMemberStamp == 0)
                {
                    Array.Clear(rimMemberMarks, 0, rimMemberMarks.Length);
                    rimMemberStamp = 1;
                }
                foreach (Projectile member in gapMembers) rimMemberMarks[member.whoAmI] = rimMemberStamp;
            }
            Vector2 center = field.DrawingCenter + new Vector2(0f, field.Projectile.gfxOffY);
            float reach = PsychicFieldSystem.FieldRadius * 2f + 160f;
            foreach (Projectile other in fields)
            {
                if (other == field.Projectile || !other.active || other.ModProjectile is not PsychicFieldProjectile otherField) continue;
                Vector2 otherCenter = otherField.DrawingCenter;
                if (Vector2.DistanceSquared(center, otherCenter) > reach * reach) continue;
                neighbors[neighborCount++] = new Neighbor { Center = otherCenter, Kept = !bodyThinned[other.whoAmI],
                    Linked = needsRim && rimMemberMarks[other.whoAmI] == rimMemberStamp };
            }
        }

        private static float Coverage(Vector2 point, bool rim)
        {
            if (rim && hasRimGap && rimGap.Contains(point)) return 0f;
            int overlap = 1;
            float exposure = 1f;
            float radius = PsychicFieldSystem.FieldRadius;
            float reach = radius + (rim ? 80f : 0f);
            for (int i = 0; i < neighborCount; i++)
            {
                ref Neighbor other = ref neighbors[i];
                float distanceSquared = Vector2.DistanceSquared(point, other.Center);
                // Bodies split their strength among the kept bodies only; rims among all rims.
                if (distanceSquared < reach * reach && (rim || other.Kept)) overlap++;
                if (rim && other.Linked && distanceSquared < radius * radius)
                {
                    exposure = Math.Min(exposure, MathHelper.Clamp((MathF.Sqrt(distanceSquared) - radius + 40f) / 40f, 0f, 1f));
                    if (exposure == 0f) return 0f;
                }
            }
            return exposure / overlap;
        }

        private static float edgeWidth;
        private static readonly Vector2[] edgePoints = new Vector2[80];
        private static readonly float[] edgeExposure = new float[80];

        private static void BuildSprites(bool rear, float widthScale)
        {
            spriteCount = 0;
            edgeWidth = .85f * widthScale;
            float time = Main.GlobalTimeWrappedHourly;
            float breathe = 1f + .018f * MathF.Sin(time * .65f);
            if (rear)
            {
                sprites[spriteCount++] = new FieldSprite { Texture = PsychicSpriteBatch.Soft4, Scale = 31f * breathe, Aspect = 1f,
                    Position = new Vector2(0, -28), Opacity = .48f, Color = new Color(24, 3, 43), Rotation = time * .018f };
                sprites[spriteCount++] = new FieldSprite { Texture = PsychicSpriteBatch.Soft7, Scale = 24f, Aspect = 1f,
                    Position = new Vector2(-90, -65), Opacity = .27f, Color = new Color(49, 3, 60), Rotation = time * .025f };
                sprites[spriteCount++] = new FieldSprite { Texture = PsychicSpriteBatch.Soft6, Scale = 16f / breathe, Aspect = .95f,
                    Opacity = .38f, Color = new Color(6, 2, 18), Rotation = -time * .03f };
            }
            sprites[spriteCount++] = new FieldSprite { Texture = PsychicSpriteBatch.Soft3, Scale = 26f * breathe, Aspect = 1f,
                Position = new Vector2(0, -20), Opacity = rear ? .17f : .075f,
                Color = new Color(72, 8, 110), Rotation = -time * .035f };
        }

        private static void DrawField(PsychicFieldProjectile field, bool rear, bool foreground)
        {
            Vector2 center = field.DrawingCenter + new Vector2(0f, field.Projectile.gfxOffY);
            float opacity = 1f - field.Projectile.alpha / 255f;
            bool body = DrawsBody(field);
            PsychicFieldLayout layout = PsychicFieldLayout.For(field.VisualLayout);
            byte age = preview ? (byte)72 : field.VisualAge;
            float scale = OpeningScale(age);
            // The thin edge reuses this frame's rear rim (PsychicFieldDrawSystem.RimReuse.cs).
            replayingRim = foreground ? RecordedRim(field, center, scale, RimMargin(edgeWidth * .38f)) : null;
            recordingRim = rear && !foreground ? StartRimRecord(field, center, scale) : null;
            if (replayingRim == null) PrepareNeighbors(field, rear || foreground);
            activeGlowCell = body && rear && !foreground ? GlowCellFor(field) : -1;
            try { DrawFieldPose(center, layout, opacity * OpeningOpacity(age), scale, rear, foreground, body); }
            finally { activeGlowCell = -1; recordingRim = replayingRim = null; }
        }

        private static void DrawFieldPose(Vector2 center, PsychicFieldLayout layout, float opacity, float scale, bool rear, bool foreground,
            bool body = true)
        {
            Vector2 previousPivot = fieldPivot;
            float previousScale = fieldScale;
            fieldPivot = center; fieldScale = scale;
            using var space = new PsychicSpriteBatch.LocalSpace((center - Main.screenPosition) * (1f - scale), scale, 1f);
            try { DrawFieldArtwork(center, layout, opacity, rear, foreground, body); }
            finally { fieldPivot = previousPivot; fieldScale = previousScale; }
        }

        private static void DrawFieldArtwork(Vector2 center, PsychicFieldLayout layout, float opacity, bool rear, bool foreground, bool body)
        {
            if (foreground) { DrawRim(center, opacity, edgeWidth * .38f, false); return; }
            if (body)
            {
                // The four rear glows, pre-drawn into the glow layer (PsychicFieldDrawSystem.GlowLayer.cs).
                if (rear && activeGlowCell >= 0) DrawGlowCell(activeGlowCell, center, layerRasterizer);
                else for (int i = 0; i < spriteCount; i++)
                {
                    ref FieldSprite sprite = ref sprites[i];
                    Vector2 position = center + layout.Transform(sprite.Position);
                    float padding = sprite.Scale * 44f * MathF.Sqrt(1f + sprite.Aspect * sprite.Aspect);
                    if (!Visible(position, padding)) continue;
                    PsychicSpriteBatch.Sprite(sprite.Texture, position - Main.screenPosition, sprite.Scale, sprite.Color,
                        sprite.Opacity * opacity * Coverage(position, false), sprite.Rotation + layout.Rotation, sprite.Aspect, crop: true);
                }
                DrawInterior(center, rear, opacity, layout);
            }
            if (rear)
            {
                DrawRim(center, opacity, edgeWidth, true);
            }
        }

        private static void DrawRim(Vector2 center, float opacity, float width, bool rear)
        {
            float time = Main.GlobalTimeWrappedHourly;
            PreparePaths(time);
            float margin = RimMargin(width);
            // Only the drawn barrier's own rim; closing barriers drawn after it never record or replay.
            RimRecord record = recordingRim, replay = replayingRim;
            recordingRim = replayingRim = null;
            for (int strand = 0; strand < 2; strand++)
            {
                float lead = time * .14f + strand * MathHelper.Pi;
                for (int i = 0; i < edgePoints.Length; i++)
                {
                    int slot = strand * edgePoints.Length + i;
                    Vector2 point;
                    if (replay != null) point = replay.Points[slot];
                    else
                    {
                        Vector2 radial = rimNormals[strand, i];
                        Vector2 resting = center + rimOffsets[strand, i];
                        float ripple = preview ? 0f : PsychicFieldCrossingVisuals.Displacement(resting);
                        point = resting + radial * ripple;
                    }
                    edgePoints[i] = point - Main.screenPosition;
                    edgeExposure[i] = !Visible(point, margin) ? 0f : replay != null ? replay.Exposure[slot] : Coverage(point, true);
                    if (record != null) { record.Points[slot] = point; record.Exposure[slot] = edgeExposure[i]; }
                }
                PsychicSpriteBatch.FieldEdge(edgePoints, edgeExposure, width, opacity * (rear ? 1.4f : 1.05f), lead);
            }
            if (record != null) { record.Margin = margin; record.Frame = rimFrame; }
            if (rear) DrawEdgeRibbons(center, time, opacity);
        }
        private static void DrawInterior(Vector2 center, bool rear, float opacity, PsychicFieldLayout layout)
        {
            float time = Main.GlobalTimeWrappedHourly;
            float coverage = Coverage(center, false) * opacity;
            DrawBackgroundDistortion(center, time, rear, coverage, layout);
            for (int layer = 0; layer < 4; layer++)
            {
                float angle = layer * MathHelper.PiOver2 + time * .12f;
                Vector2 position = center + new Vector2(MathF.Cos(angle) * 100f, MathF.Sin(angle) * 65f);
                float depth = .5f + .5f * MathF.Sin(angle);
                int texture = layer % 2 == 0 ? PsychicSpriteBatch.SoftLeft9 : PsychicSpriteBatch.SoftRight10;
                PsychicSpriteBatch.Sprite(texture, position - Main.screenPosition, 14f + layer * .4f,
                    LiquidColor(angle, rear), (rear ? 1f - depth : depth) * .12f * coverage,
                    angle * .7f, .82f, crop: true);
            }
            DrawSmallPsychicEffects(center, time + layout.Phase, rear, coverage, layout);
            Span<Vector2> ribbon = stackalloc Vector2[25];
            PreparePaths(time);
            for (int strand = 0; strand < 3; strand++)
            {
                for (int i = 0; i < ribbon.Length; i++)
                    ribbon[i] = center - Main.screenPosition + interiorRibbonOffsets[strand, i];
                PsychicSpriteBatch.Ribbon(ribbon, .46f, coverage * interiorEnvelopes[strand] * (rear ? .32f : .2f));
            }
        }

        private static void DrawSmallPsychicEffects(Vector2 center, float time, bool rear, float opacity, PsychicFieldLayout layout)
        {
            for (int incoming = 0; incoming < 2; incoming++)
            {
                float phase = (time * .5f + incoming * 2.2f) % 5.5f;
                PsychicVisuals.IncomingPose((incoming + layout.IncomingPair) % 4, phase, out Vector2 local, out float radius,
                    out float alpha, out float hollow, out Color color);
                if (alpha < .001f || rear != (incoming == 0)) continue;
                Vector2 position = center + layout.Transform(local * 4.2f) - Main.screenPosition;
                PsychicSpriteBatch.Sprite(6, position, radius / 27f * 1.2f, color,
                    opacity * alpha * .36f, mask: 1, parameter: hollow);
                PsychicSpriteBatch.Sprite(11, position, radius / 31f * 1.2f, color,
                    opacity * alpha * hollow * .3f, crop: true);
            }
            Span<RingSprite> rings = stackalloc RingSprite[9];
            rings.Clear();
            for (int ring = 0; ring < rings.Length; ring++)
            {
                float phase = (time * .65f + ring * .73f) % PsychicVisuals.Duration;
                PsychicVisuals.RingPose(ring, phase, out Vector2 local, out float radius,
                    out float alpha, out Color color, out float release, out float depth);
                if (alpha < .001f) continue;
                Vector2 anchor = ringAnchors[ring];
                local = anchor * 6f + new Vector2(MathF.Sin(time * .075f + ring) * 8f, MathF.Cos(time * .06f + ring) * 6f);
                Vector2 position = center + layout.Transform(local) - Main.screenPosition;
                float front = PsychicVisuals.Smooth((depth + .23f) / .46f);
                float weight = (rear ? 1f - front : front) * opacity * alpha;
                float size = radius / 31f * 2.1f;
                float full = 1f - PsychicVisuals.Ramp(release, .32f, .88f);
                rings[ring] = new RingSprite { Position = position, Size = size, Color = color,
                    Weight = weight, Radius = radius, Release = release, Full = full };
                PsychicSpriteBatch.Sprite(2, position, size * .8f, Color.White, weight * .22f,
                    mask: 2, parameter: phase);
                float pulse = PsychicVisuals.Ramp(release, .03f, .14f) * (1f - PsychicVisuals.Ramp(release, .5f, .85f));
                if (pulse > .001f)
                    PsychicSpriteBatch.Sprite(6, position, size * 1.5f, color, weight * pulse * .3f,
                        mask: 4, parameter: release);
            }
            for (int ring = 0; ring < rings.Length; ring++)
            {
                ref RingSprite sprite = ref rings[ring];
                if (sprite.Weight <= .0001f) continue;
                PsychicSpriteBatch.Sprite(11, sprite.Position, sprite.Size, sprite.Color,
                    sprite.Weight * .5f * sprite.Full, light: .8f);
                for (int side = -1; side <= 1; side += 2)
                {
                    float angle = ring * 1.6f + sprite.Release * .75f;
                    Vector2 offset = (angle + (side > 0 ? 0f : MathHelper.Pi)).ToRotationVector2()
                        * sprite.Release * sprite.Radius * .7f;
                    int texture = side < 0 ? PsychicSpriteBatch.Left9 : PsychicSpriteBatch.Right10;
                    PsychicSpriteBatch.Sprite(texture, sprite.Position + offset, sprite.Size * 1.1f, sprite.Color,
                        sprite.Weight * (1f - sprite.Full) * .7f, angle, light: .8f);
                }
            }
        }

        // Each ring's resting place, RingPose at the fixed time 3.8. It never
        // changes, so it is worked out once instead of for every ring of every
        // barrier in every pass.
        private static readonly Vector2[] ringAnchors = CreateRingAnchors();

        private static Vector2[] CreateRingAnchors()
        {
            var anchors = new Vector2[9];
            for (int ring = 0; ring < anchors.Length; ring++)
                PsychicVisuals.RingPose(ring, 3.8f, out anchors[ring], out _, out _, out _, out _, out _);
            return anchors;
        }

        private struct RingSprite
        {
            internal Vector2 Position;
            internal Color Color;
            internal float Size, Weight, Radius, Release, Full;
        }
    }
}
