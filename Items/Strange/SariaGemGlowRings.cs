using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// The gem form's (Transform 4) glow rings: a faint light around each glow part.
    ///
    /// The layers she is drawn with this frame are put together in one 128x80 frame (with room around it).
    /// The pink ring comes from the 5SariaMask1Swap colors and the cyan ring from the 5SariaMask2Swap colors.
    /// Every pixel that is not one of that part's own glowing pixels gets the part's ring color at a set
    /// opacity by its straight-line distance to the part's nearest glowing pixel. The cyan ring is drawn
    /// under her (before the feet), so it only shows past her edges. The pink ring is drawn over her body
    /// (after the body glows, before the faces) and is lighter over her than past her edges. Each ring fades
    /// with its part's pulse. Built once per pose and kept.
    /// </summary>
    public class SariaGemGlowRings : ILoadable
    {
        private const int GemTransform = 4;
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int MainFrameCount = 99;
        private const int IdleOverlayFrameHeight = 80;
        private const int Pad = 8;
        private const int CanvasWidth = FrameWidth + Pad * 2;
        private const int CanvasHeight = FrameHeight + Pad * 2 + 4;
        private const int MaxCachedPoses = 256;

        // Ring steps: up to this distance (in pixels) from the part's glowing pixels, this opacity.
        private static readonly float[] RingDistance = { 1.5f, 3f, 4.5f, 6f };
        private static readonly float[] RingOpacity = { 0.35f, 0.22f, 0.12f, 0.05f };
        // The pink ring over her body is this much of its strength past her edges.
        private const float PinkOverBody = 0.35f;

        private static readonly Color PinkRing = new Color(0xFF, 0xB7, 0xFB);
        private static readonly Color CyanRing = new Color(0x00, 0xE4, 0xCC);

        private static readonly Dictionary<int, (Texture2D Pink, Texture2D Cyan)> _cache = new();

        public void Load(Mod mod) { }

        public void Unload()
        {
            ClearCache();
        }

        private static void ClearCache()
        {
            var old = _cache.Values.ToArray();
            _cache.Clear();
            Main.QueueMainThreadAction(() =>
            {
                foreach (var rings in old)
                {
                    rings.Pink?.Dispose();
                    rings.Cyan?.Dispose();
                }
            });
        }

        /// <summary>The cyan (hair) ring, drawn before everything else of hers so she covers it.</summary>
        internal static void DrawUnder(Projectile projectile)
        {
            if (projectile.ModProjectile is not Saria saria || saria.Transform != GemTransform)
                return;
            var rings = GetRings(saria);
            DrawRing(projectile, rings.Cyan, 1f - SariaDrawingExtensions.alpha2);
        }

        /// <summary>The pink (dress) ring, drawn after the body glows and before the faces.</summary>
        internal static void DrawOver(Projectile projectile)
        {
            if (projectile.ModProjectile is not Saria saria || saria.Transform != GemTransform)
                return;
            var rings = GetRings(saria);
            DrawRing(projectile, rings.Pink, 1f - SariaDrawingExtensions.alpha1);
        }

        private static void DrawRing(Projectile projectile, Texture2D ring, float fade)
        {
            if (ring == null || fade <= 0f)
                return;
            Vector2 position = projectile.Center - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
            Vector2 origin = new Vector2(Pad + FrameWidth / 2f, Pad + FrameHeight / 2f);
            Main.spriteBatch.Draw(ring, position, null, Color.White * fade, projectile.rotation, origin,
                projectile.scale, SpriteEffects.None, 0f);
        }

        private static (Texture2D Pink, Texture2D Cyan) GetRings(Saria saria)
        {
            int key = PoseKey(saria);
            if (_cache.TryGetValue(key, out var rings))
                return rings;
            if (_cache.Count >= MaxCachedPoses)
                ClearCache();
            rings = BuildRings(saria);
            _cache[key] = rings;
            return rings;
        }

        private static int PoseKey(Saria saria)
        {
            Projectile projectile = saria.Projectile;
            HashCode hash = new HashCode();
            hash.Add(projectile.frame);
            hash.Add(projectile.spriteDirection);
            hash.Add(saria.Eating);
            hash.Add(saria.IsEatingAnimationActive);
            hash.Add(saria.EatingFrameIndex);
            hash.Add(saria.ChannelState);
            hash.Add(saria.IsCharging);
            hash.Add(saria.Sleep);
            hash.Add(saria.HasReleasedChargingArm);
            hash.Add(saria.ChargingArmFrame);
            int localFrame = projectile.frame % 4;
            hash.Add(saria.IdleAnimator.GetLegDrawFrame(projectile, localFrame));
            hash.Add(saria.IdleAnimator.GetIdleArmFrame(projectile, localFrame));
            return hash.ToHashCode();
        }

        // ── Putting her frame together ──

        // 0 = empty, 1 = her (no glow), 2 = pink glow part, 3 = cyan glow part
        private const byte Empty = 0, Body = 1, PinkPart = 2, CyanPart = 3;

        private static (Texture2D Pink, Texture2D Cyan) BuildRings(Saria saria)
        {
            Projectile projectile = saria.Projectile;
            int transform = GemTransform;
            bool isRight = projectile.spriteDirection == 1;
            bool isEating = saria.IsEatingAnimationActive;
            int sheetFrame = isEating ? saria.EatingFrameIndex : projectile.frame;
            bool idle = projectile.frame <= SariaIdleAnimator.IdleFrameMax && saria.Eating <= 0;
            bool chargingArmVisible = SariaAttackArmVisuals.IsChargingArmVisible(projectile, saria.ChannelState, saria.IsCharging);
            bool hideLeftArm = SariaAttackArmVisuals.HidesLeftArm(projectile, saria.ChannelState, saria.IsCharging);
            int localFrame = projectile.frame % 4;
            int legFrame = saria.IdleAnimator.GetLegDrawFrame(projectile, localFrame);
            int armFrame = saria.IdleAnimator.GetIdleArmFrame(projectile, localFrame);

            var pink = SariaBodyMaskKey.GetForm5Mask1Colors();
            var cyan = SariaBodyMaskKey.GetForm5Mask2Colors();
            byte[] canvas = new byte[CanvasWidth * CanvasHeight];

            // Same layers and places the game draws her with, back to front.
            bool eatingFeet = !(saria.Eating <= 2 || saria.Eating == 5);
            if (eatingFeet)
                AddLayer(canvas, SariaFeetComposite.GetIdleFeet(), SariaEatingLayout.LegsIdleFrame(saria.EatingFrameIndex),
                    IdleOverlayFrameHeight, isRight, true, 0, 4, null, null);
            else
                AddLayer(canvas, SariaFeetComposite.GetFeet(), projectile.frame, -MainFrameCount, isRight, true, 0, 4, null, null);

            if (idle)
            {
                AddLayer(canvas, SariaFeetComposite.GetIdleFeet(), legFrame, IdleOverlayFrameHeight, isRight, true, 0, 4, null, null);
                AddLayer(canvas, SariaBodyComposite.GetBack(transform), projectile.frame, -MainFrameCount, isRight, true, 0, 1, null, null);
                AddLayer(canvas, SariaLegComposite.GetIdleLegs(transform), legFrame, IdleOverlayFrameHeight, isRight, true, 0, 1, pink, cyan);
            }

            if (isEating)
                AddLayer(canvas, SariaEatingComposite.GetComposite(transform), saria.EatingFrameIndex, -SariaEatingLayout.FrameCount,
                    isRight, false, 0, 1, pink, cyan);
            else
                AddLayer(canvas, SariaBodyComposite.GetBody(transform, projectile), projectile.frame, -MainFrameCount,
                    isRight, true, 0, 1, pink, cyan);

            if (!idle && !isEating && SariaArmComposite.IsArmLayerFrame(transform, projectile.frame))
            {
                Texture2D armLayer = SariaArmComposite.GetArmLayer(transform, isRight);
                if (isRight)
                    AddLayer(canvas, armLayer, projectile.frame, -MainFrameCount, isRight, false, 0, 1, pink, cyan);
                else if (!hideLeftArm)
                    AddLayer(canvas, armLayer, projectile.frame, -MainFrameCount, isRight, false, -2, 1, pink, cyan);
            }

            if (idle)
                AddLayer(canvas, SariaArmComposite.GetIdleArm(transform, isRight), armFrame, IdleOverlayFrameHeight,
                    isRight, true, 0, 1, pink, cyan);

            // The attack arm and the glowing charging arm cover her but have no gem glow of their own.
            if (SariaAttackArmVisuals.IsAttackFrame(sheetFrame))
                AddLayer(canvas, SariaChargingMaskComposite.GetMask(transform, isRight), sheetFrame, -MainFrameCount,
                    isRight, false, 0, 1, null, null);
            if (!saria.Sleep && saria.Eating <= 0 && chargingArmVisible)
                AddLayer(canvas, SariaChargingMaskComposite.GetMask(transform, isRight), SariaAttackArmVisuals.ChargingVisualFrame(projectile),
                    -MainFrameCount, isRight, false, 0, 1, null, null);

            Texture2D pinkRing = BuildRing(canvas, PinkPart, PinkRing, PinkOverBody);
            Texture2D cyanRing = BuildRing(canvas, CyanPart, CyanRing, 1f);
            return (pinkRing, cyanRing);
        }

        /// <param name="frameSize">Positive: frame height in pixels. Negative: number of frames in the sheet.</param>
        private static void AddLayer(byte[] canvas, Texture2D texture, int frame, int frameSize, bool isRight, bool flip,
            int offsetX, int offsetY, Dictionary<Color, Color> pink, Dictionary<Color, Color> cyan)
        {
            if (texture == null || texture.Width <= 0 || texture.Height <= 0)
                return;
            int frameHeight = frameSize > 0 ? frameSize : texture.Height / -frameSize;
            if (frameHeight <= 0)
                return;
            int frameCount = texture.Height / frameHeight;
            int safeFrame = Math.Clamp(frame, 0, frameCount - 1);
            Rectangle source = new Rectangle(0, safeFrame * frameHeight, texture.Width, frameHeight);
            Color[] pixels = new Color[source.Width * source.Height];
            texture.GetData(0, source, pixels, 0, pixels.Length);

            bool mirrored = flip && !isRight;
            // Layers are drawn centered on her, so a frame of another size keeps its center on hers.
            int left = Pad + (FrameWidth - source.Width) / 2 + offsetX;
            int top = Pad + (FrameHeight - source.Height) / 2 + offsetY;
            for (int y = 0; y < source.Height; y++)
            {
                int cy = top + y;
                if (cy < 0 || cy >= CanvasHeight)
                    continue;
                for (int x = 0; x < source.Width; x++)
                {
                    Color c = pixels[y * source.Width + x];
                    if (c.A == 0)
                        continue;
                    int cx = left + (mirrored ? source.Width - 1 - x : x);
                    if (cx < 0 || cx >= CanvasWidth)
                        continue;
                    byte part = Body;
                    if (pink != null && pink.ContainsKey(c)) part = PinkPart;
                    else if (cyan != null && cyan.ContainsKey(c)) part = CyanPart;
                    canvas[cy * CanvasWidth + cx] = part;
                }
            }
        }

        // Offsets within the ring's reach, nearest first, with the ring step each one falls in.
        private static (int Dx, int Dy, int Step)[] _ringOffsets;

        private static (int Dx, int Dy, int Step)[] RingOffsets()
        {
            if (_ringOffsets != null)
                return _ringOffsets;
            int reach = (int)Math.Ceiling(RingDistance[RingDistance.Length - 1]);
            var list = new List<(int Dx, int Dy, int Step, float D)>();
            for (int dy = -reach; dy <= reach; dy++)
                for (int dx = -reach; dx <= reach; dx++)
                {
                    float d = MathF.Sqrt(dx * dx + dy * dy);
                    if (d == 0f)
                        continue;
                    for (int b = 0; b < RingDistance.Length; b++)
                    {
                        if (d <= RingDistance[b])
                        {
                            list.Add((dx, dy, b, d));
                            break;
                        }
                    }
                }
            list.Sort((a, b) => a.D.CompareTo(b.D));
            _ringOffsets = list.ConvertAll(o => (o.Dx, o.Dy, o.Step)).ToArray();
            return _ringOffsets;
        }

        private static Texture2D BuildRing(byte[] canvas, byte part, Color ringColor, float overBody)
        {
            var offsets = RingOffsets();
            Color[] ring = new Color[canvas.Length];
            bool any = false;
            for (int y = 0; y < CanvasHeight; y++)
            {
                for (int x = 0; x < CanvasWidth; x++)
                {
                    int i = y * CanvasWidth + x;
                    if (canvas[i] == part)
                        continue;
                    // The first glowing pixel found is the nearest one, so its step is this pixel's ring step.
                    foreach (var (dx, dy, step) in offsets)
                    {
                        int sx = x + dx, sy = y + dy;
                        if (sx < 0 || sy < 0 || sx >= CanvasWidth || sy >= CanvasHeight || canvas[sy * CanvasWidth + sx] != part)
                            continue;
                        float opacity = RingOpacity[step] * (canvas[i] == Empty ? 1f : overBody);
                        ring[i] = ringColor * opacity;
                        any = true;
                        break;
                    }
                }
            }
            if (!any)
                return null;
            var texture = new Texture2D(Main.graphics.GraphicsDevice, CanvasWidth, CanvasHeight);
            texture.SetData(ring);
            return texture;
        }
    }
}
