using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Builds the current Saria silhouette in an effect's local frame space.
    /// The source art uses 128x80 frames, while StatLowerImage uses 64x40
    /// frames, so each source layer is reduced into the effect mask dimensions.
    /// </summary>
    public static class SariaSilhouetteMaskBuilder
    {
        private const int MainFrameCount = 99;
        private const int MainFrameWidth = 128;
        private const int MainFrameHeight = 80;
        private const int IdleOverlayFrameHeight = 80;
        private const int IdleFramesPerState = 4;

        private static int _cachedProjectileIndex = -1;
        private static int _cachedWidth = -1;
        private static int _cachedHeight = -1;
        private static int _cachedSignature;
        private static Texture2D _cachedMask;
        private static byte[] _cachedMaskAlpha;

        public static Texture2D GetMask(Saria saria, int width, int height)
        {
            EnsureMask(saria, width, height);
            return _cachedMask;
        }

        private static void EnsureMask(Saria saria, int width, int height)
        {
            if (saria == null || width <= 0 || height <= 0)
                return;

            Projectile projectile = saria.Projectile;
            int signature = CreateSignature(saria);

            if (_cachedMaskAlpha != null
                && _cachedProjectileIndex == projectile.whoAmI
                && _cachedWidth == width
                && _cachedHeight == height
                && _cachedSignature == signature)
            {
                return;
            }

            float scaleX = width / (float)MainFrameWidth;
            float scaleY = height / (float)MainFrameHeight;
            Vector2 maskScale = new Vector2(scaleX, scaleY);
            Vector2 maskCenter = new Vector2(width * 0.5f, height * 0.5f);
            Color[] maskPixels = new Color[width * height];

            DrawSilhouette(
                saria,
                maskCenter,
                maskScale,
                width,
                height,
                maskPixels);

            byte[] maskAlpha = new byte[maskPixels.Length];
            for (int i = 0; i < maskPixels.Length; i++)
                maskAlpha[i] = maskPixels[i].A;

            if (!SariaLayerMaskMath.IsValidMask(maskAlpha))
            {
                _cachedMask?.Dispose();
                _cachedMask = null;
                _cachedMaskAlpha = null;
                return;
            }

            Texture2D newMask = new Texture2D(
                Main.graphics.GraphicsDevice,
                width,
                height,
                false,
                SurfaceFormat.Color);
            newMask.SetData(maskPixels);

            _cachedMask?.Dispose();
            _cachedMask = newMask;
            _cachedMaskAlpha = maskAlpha;
            _cachedProjectileIndex = projectile.whoAmI;
            _cachedWidth = width;
            _cachedHeight = height;
            _cachedSignature = signature;
        }

        public static void ClearCache()
        {
            Texture2D old = _cachedMask;
            _cachedMask = null;
            if (old != null) Main.QueueMainThreadAction(old.Dispose);
            _cachedProjectileIndex = -1;
            _cachedWidth = -1;
            _cachedHeight = -1;
            _cachedSignature = 0;
            _cachedMaskAlpha = null;
        }

        private static int CreateSignature(Saria saria)
        {
            Projectile projectile = saria.Projectile;
            HashCode hash = new HashCode();
            hash.Add(projectile.frame);
            hash.Add(projectile.spriteDirection);
            hash.Add(saria.Transform);
            hash.Add(saria.Eating);
            hash.Add(saria.EatingFrame);
            hash.Add(saria.ChannelState);
            hash.Add(saria.IsCharging);
            hash.Add(saria.Sleep);
            hash.Add(saria.HasReleasedChargingArm);
            hash.Add(saria.ChargingArmFrame);
            hash.Add((int)saria.IdleAnimator.CurrentLegState);
            hash.Add((int)saria.IdleAnimator.CurrentArmState);
            return hash.ToHashCode();
        }

        private static void DrawSilhouette(
            Saria saria,
            Vector2 maskCenter,
            Vector2 maskScale,
            int maskWidth,
            int maskHeight,
            Color[] maskPixels)
        {
            Projectile projectile = saria.Projectile;
            int transform = Math.Clamp(saria.Transform, 0, 6);
            bool isEating = saria.IsEatingAnimationActive;
            // Sheets that showed the old eating frame now follow the eating counter.
            int sheetFrame = isEating ? saria.EatingFrameIndex : projectile.frame;
            bool isRight = projectile.spriteDirection == 1;
            bool isLeft = projectile.spriteDirection == -1;
            bool idleArms = projectile.frame <= SariaIdleAnimator.IdleFrameMax && saria.Eating <= 0;
            bool isChargingActive = saria.ChannelState > 0
                && (projectile.frame < 20 || saria.IsCharging >= 1);

            string directionSuffix = isRight ? "Right" : "Left";
            if (saria.Eating <= 2 || saria.Eating == 5)
            {
                AddTextureToMask(SariaFeetComposite.GetFeet(), projectile.frame, MainFrameCount,
                    maskCenter, maskScale, projectile, true, 0f, 4f, maskWidth, maskHeight, maskPixels);
            }
            else
            {
                AddIdleTextureToMask(SariaFeetComposite.GetIdleFeet(), SariaEatingLayout.LegsIdleFrame(saria.EatingFrameIndex),
                    maskCenter, maskScale, projectile, true, 0f, 4f, maskWidth, maskHeight, maskPixels);
            }

            DrawBodyAndHair(saria, transform, isEating, maskCenter, maskScale,
                maskWidth, maskHeight, maskPixels);

            if (transform != 6)
            {
                AddTextureToMask(
                    SariaHornComposite.GetHorn(),
                    sheetFrame,
                    MainFrameCount,
                    maskCenter,
                    maskScale,
                    projectile,
                    true,
                    0f,
                    0f,
                    maskWidth,
                    maskHeight,
                    maskPixels);
            }

            if (!idleArms)
            {
                // The arm layer (every arm that is not the idle arm).
                Texture2D sneezeArm = !isEating && SariaArmComposite.IsArmLayerFrame(transform, sheetFrame)
                    ? SariaArmComposite.GetArmLayer(transform, isRight) : null;
                if (isRight)
                {
                    AddTextureToMask(sneezeArm, sheetFrame, MainFrameCount, maskCenter, maskScale,
                        projectile, false, 0f, 0f, maskWidth, maskHeight, maskPixels);
                }
                else if (isLeft && !SariaAttackArmVisuals.HidesLeftArm(isChargingActive, projectile.frame))
                {
                    AddTextureToMask(sneezeArm, sheetFrame, MainFrameCount, maskCenter, maskScale,
                        projectile, false, -2f, 0f, maskWidth, maskHeight, maskPixels);
                }
            }

            // The attack arm, drawn above the body section by SariaAttackArmTopDraw.
            // It lives on the attack frames of the charge mask sheet (99 frames, SariaChargingMaskComposite).
            if (SariaAttackArmVisuals.IsAttackFrame(sheetFrame))
            {
                AddTextureToMask(
                    SariaChargingMaskComposite.GetMask(transform, isRight),
                    sheetFrame,
                    MainFrameCount,
                    maskCenter,
                    maskScale,
                    projectile,
                    false,
                    0f,
                    1f,
                    maskWidth,
                    maskHeight,
                    maskPixels);
            }

            if (projectile.frame <= SariaIdleAnimator.IdleFrameMax && saria.Eating <= 0)
            {
                int localFrame = projectile.frame % IdleFramesPerState;
                int legFrame = GetIdleFrame((int)saria.IdleAnimator.CurrentLegState, localFrame);
                int armFrame = GetIdleFrame((int)saria.IdleAnimator.CurrentArmState, localFrame);

                AddIdleTextureToMask(
                    SariaFeetComposite.GetIdleFeet(),
                    legFrame,
                    maskCenter,
                    maskScale,
                    projectile,
                    true,
                    0f,
                    4f,
                    maskWidth,
                    maskHeight,
                    maskPixels);

                // Back of the dress for the idle frames (drawn in its own pass under the legs).
                AddTextureToMask(SariaBodyComposite.GetBack(transform), projectile.frame, MainFrameCount,
                    maskCenter, maskScale, projectile, true, 0f, 0f, maskWidth, maskHeight, maskPixels);

                // The 18 frame idle legs sheet, built from the 5 poses (SariaLegComposite).
                Texture2D idleLegSheet = SariaLegComposite.GetIdleLegs(transform);
                AddTextureToMask(
                    idleLegSheet,
                    legFrame,
                    idleLegSheet == null ? 0 : idleLegSheet.Height / IdleOverlayFrameHeight,
                    maskCenter,
                    maskScale,
                    projectile,
                    true,
                    0f,
                    1f,
                    maskWidth,
                    maskHeight,
                    maskPixels);

                Texture2D idleArmSheet = SariaArmComposite.GetIdleArm(transform, isRight);
                AddTextureToMask(
                    idleArmSheet,
                    armFrame,
                    idleArmSheet == null ? 0 : idleArmSheet.Height / IdleOverlayFrameHeight,
                    maskCenter,
                    maskScale,
                    projectile,
                    true,
                    0f,
                    1f,
                    maskWidth,
                    maskHeight,
                    maskPixels);
            }

            // The glowing charging arm (SariaAttackArmVisuals.DrawCharging): the charge mask on the frame it shows,
            // which stays on the last charging frame after the charge is released, until the attack starts.
            if (!saria.Sleep
                && saria.Eating <= 0
                && SariaAttackArmVisuals.IsChargingArmVisible(projectile, saria.ChannelState, saria.IsCharging))
            {
                AddTextureToMask(
                    SariaChargingMaskComposite.GetMask(transform, isRight),
                    SariaAttackArmVisuals.ChargingVisualFrame(projectile),
                    MainFrameCount,
                    maskCenter,
                    maskScale,
                    projectile,
                    false,
                    0f,
                    0f,
                    maskWidth,
                    maskHeight,
                    maskPixels);
            }

            if (!saria.Sleep
                && saria.Eating <= 0
                && saria.ChannelState > 0
                && (projectile.frame < 20 || saria.IsCharging >= 1))
            {
                AddSheetToMask(
                    GetFormTexturePath(transform, $"SariaCharging{directionSuffix}"),
                    projectile.frame,
                    MainFrameCount,
                    maskCenter,
                    maskScale,
                    projectile,
                    false,
                    0f,
                    0f,
                    maskWidth,
                    maskHeight,
                    maskPixels);

                AddSheetToMask(
                    GetFormTexturePath(transform, "SariaChargingEyes"),
                    projectile.frame,
                    MainFrameCount,
                    maskCenter,
                    maskScale,
                    projectile,
                    false,
                    0f,
                    0f,
                    maskWidth,
                    maskHeight,
                    maskPixels);
            }
        }

        private static void DrawBodyAndHair(
            Saria saria,
            int transform,
            bool isEating,
            Vector2 maskCenter,
            Vector2 maskScale,
            int maskWidth,
            int maskHeight,
            Color[] maskPixels)
        {
            Projectile projectile = saria.Projectile;
            if (isEating)
            {
                // The eating hair and composite have 38 frames, picked by the eating counter.
                int eatingFrame = saria.EatingFrameIndex;
                if (transform == 2)
                {
                    AddTextureToMask(SariaEatingComposite.GetFireHair(), eatingFrame, SariaEatingLayout.FrameCount,
                        maskCenter, maskScale, projectile, false, 0f, -15f, maskWidth, maskHeight, maskPixels);
                }
                AddTextureToMask(SariaEatingComposite.GetComposite(transform), eatingFrame, SariaEatingLayout.FrameCount,
                    maskCenter, maskScale, projectile, false, 0f, 0f, maskWidth, maskHeight, maskPixels);
                return;
            }

            if (transform == 2)
            {
                AddTextureToMask(SariaBodyComposite.GetFireHair(projectile), projectile.frame, MainFrameCount, maskCenter, maskScale,
                    projectile, true, 0f, -15f, maskWidth, maskHeight, maskPixels);
            }

            AddTextureToMask(SariaBodyComposite.GetBody(transform, projectile), projectile.frame, MainFrameCount, maskCenter, maskScale,
                projectile, true, 0f, 0f, maskWidth, maskHeight, maskPixels);
        }

        private static void AddSheetToMask(
            string assetPath,
            int frame,
            int frameCount,
            Vector2 maskCenter,
            Vector2 maskScale,
            Projectile projectile,
            bool flip,
            float offsetX,
            float offsetY,
            int maskWidth,
            int maskHeight,
            Color[] maskPixels)
        {
            if (string.IsNullOrWhiteSpace(assetPath) || !ModContent.HasAsset(assetPath))
                return;

            Texture2D texture = ModContent.Request<Texture2D>(assetPath, AssetRequestMode.ImmediateLoad).Value;
            AddTextureToMask(texture, frame, frameCount, maskCenter, maskScale, projectile, flip,
                offsetX, offsetY, maskWidth, maskHeight, maskPixels);
        }

        /// <summary>
        /// Idle overlay sheets (feet, legs, idle arms) are read in 80 pixel frames, because
        /// the legs and feet sheets keep two more frames (B17 and B18) after the 16 idle ones.
        /// </summary>
        private static void AddIdleSheetToMask(
            string assetPath,
            int frame,
            Vector2 maskCenter,
            Vector2 maskScale,
            Projectile projectile,
            bool flip,
            float offsetX,
            float offsetY,
            int maskWidth,
            int maskHeight,
            Color[] maskPixels)
        {
            if (string.IsNullOrWhiteSpace(assetPath) || !ModContent.HasAsset(assetPath))
                return;

            Texture2D texture = ModContent.Request<Texture2D>(assetPath, AssetRequestMode.ImmediateLoad).Value;
            AddIdleTextureToMask(texture, frame, maskCenter, maskScale, projectile, flip,
                offsetX, offsetY, maskWidth, maskHeight, maskPixels);
        }

        // The same, for an idle sheet built in memory (the idle feet).
        private static void AddIdleTextureToMask(
            Texture2D texture,
            int frame,
            Vector2 maskCenter,
            Vector2 maskScale,
            Projectile projectile,
            bool flip,
            float offsetX,
            float offsetY,
            int maskWidth,
            int maskHeight,
            Color[] maskPixels)
        {
            if (texture == null)
                return;
            AddTextureToMask(texture, frame, texture.Height / IdleOverlayFrameHeight, maskCenter, maskScale, projectile, flip,
                offsetX, offsetY, maskWidth, maskHeight, maskPixels);
        }

        private static void AddTextureToMask(
            Texture2D texture,
            int frame,
            int frameCount,
            Vector2 maskCenter,
            Vector2 maskScale,
            Projectile projectile,
            bool flip,
            float offsetX,
            float offsetY,
            int maskWidth,
            int maskHeight,
            Color[] maskPixels)
        {
            if (texture == null || texture.Width <= 0 || texture.Height <= 0 || frameCount <= 0)
                return;

            int frameHeight = texture.Height / frameCount;
            int safeFrame = Math.Clamp(frame, 0, frameCount - 1);
            Rectangle sourceRectangle = new Rectangle(0, safeFrame * frameHeight, texture.Width, frameHeight);
            Color[] sourcePixels = new Color[sourceRectangle.Width * sourceRectangle.Height];
            texture.GetData(0, sourceRectangle, sourcePixels, 0, sourcePixels.Length);
            byte[] sourceAlpha = new byte[sourcePixels.Length];
            for (int i = 0; i < sourcePixels.Length; i++)
                sourceAlpha[i] = sourcePixels[i].A;

            bool flipHorizontally = flip && projectile.spriteDirection == -1;
            byte[] layerMask = SariaLayerMaskMath.BuildUnionMask(
                sourceAlpha,
                sourceRectangle.Width,
                sourceRectangle.Height,
                maskWidth,
                maskHeight,
                maskScale.X,
                maskScale.Y,
                offsetX,
                offsetY,
                flipHorizontally);

            for (int i = 0; i < maskPixels.Length; i++)
            {
                int existing = maskPixels[i].A;
                int added = layerMask[i];
                int combined = existing + ((255 - existing) * added + 127) / 255;
                if (combined > existing)
                    maskPixels[i] = new Color(255, 255, 255, combined);
            }
        }

        private static string GetFormTexturePath(int transform, string textureName)
        {
            int formNumber = transform + 1;
            return $"SariaMod/Items/Strange/{formNumber}SariaAnimations/{formNumber}{textureName}";
        }

        private static int GetIdleFrame(int state, int localFrame)
        {
            return state * IdleFramesPerState + Math.Clamp(localFrame, 0, IdleFramesPerState - 1);
        }
    }
}
