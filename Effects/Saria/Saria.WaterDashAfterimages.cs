using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private struct WaterDashImage
        {
            public Vector2 Position;
            public float Rotation, Scale;
            public int Frame, Direction, Life;
        }

        private readonly WaterDashImage[] waterDashImages = new WaterDashImage[6];
        private int waterDashImageIndex, waterDashVisualAge;
        private byte waterDashPreviousVisual;

        private bool CanDrawWaterDash => _linkCableManual && Transform == 1 && CanShowJumpPeakVisual;
        private int WaterDashDrawFrame
        {
            get
            {
                if ((waterDashVisual & WaterDashThrust) == 0) return Projectile.frame;
                // Normal locomotion advances every 15 updates. Dash playback
                // is only ten percent faster and follows the chosen direction,
                // including the initial opposite push before thrust.
                int step = (int)(waterDashVisualAge * 1.1f / 15f);
                return (waterDashVisual & 7) == 4 ? 97 + step % 2 : 40 + step % 3;
            }
        }

        private void UpdateWaterDashAfterimages()
        {
            for (int i = 0; i < waterDashImages.Length; i++)
                if (waterDashImages[i].Life > 0) waterDashImages[i].Life--;
            if (!CanDrawWaterDash)
            {
                Array.Clear(waterDashImages, 0, waterDashImages.Length);
                waterDashVisualAge = 0;
                return;
            }
            if (waterDashPreviousVisual != waterDashVisual) waterDashVisualAge = 0;
            waterDashPreviousVisual = waterDashVisual;
            if ((waterDashVisual & 56) == 0) return;
            int age = waterDashVisualAge++;
            if (age % 3 != 0 || Projectile.velocity.LengthSquared() < 0.25f) return;
            waterDashImages[waterDashImageIndex] = new WaterDashImage {
                Position = Projectile.Center + new Vector2(0, Projectile.gfxOffY + 1f),
                Rotation = Projectile.rotation, Scale = Projectile.scale,
                Frame = WaterDashDrawFrame, Direction = Projectile.spriteDirection, Life = 18
            };
            waterDashImageIndex = (waterDashImageIndex + 1) % waterDashImages.Length;
        }

        private WaterDashDrawScope BeginWaterDashDraw()
        {
            int frame = CanDrawWaterDash && (waterDashVisual & 56) != 0 ? WaterDashDrawFrame : Projectile.frame;
            if ((waterDashVisual & 56) != 0)
                global::SariaMod.Diagnostics.SariaWaterDashDiagnostics.RecordPose(Projectile, waterDashVisual, frame);
            return new WaterDashDrawScope(Projectile, frame);
        }

        private readonly struct WaterDashDrawScope : IDisposable
        {
            private readonly Projectile projectile;
            private readonly int frame;
            public WaterDashDrawScope(Projectile projectile, int dashFrame)
            {
                this.projectile = projectile;
                frame = projectile.frame;
                projectile.frame = dashFrame;
            }
            public void Dispose() { projectile.frame = frame; }
        }

        private void DrawWaterDashAfterimages(Color lightColor)
        {
            if (!CanDrawWaterDash) return;
            bool any = false;
            foreach (WaterDashImage image in waterDashImages) any |= image.Life > 0;
            if (!any) return;
            const string root = "SariaMod/Items/Strange/";
            Texture2D face = SariaFaceColorKey.GetProcessedFace(ModContent.Request<Texture2D>(
                root + "GlobalSariaAnimations/SariaNormalFace").Value, 1);
            Texture2D hornSheet = SariaHornComposite.GetHorn();
            Texture2D horn = hornSheet == null ? null : SariaFaceColorKey.GetProcessedFace(hornSheet, 1);
            for (int offset = 0; offset < waterDashImages.Length; offset++)
            {
                WaterDashImage image = waterDashImages[(waterDashImageIndex + offset) % waterDashImages.Length];
                if (image.Life <= 0) continue;
                Color tint = Projectile.GetAlpha(lightColor).MultiplyRGB(new Color(170, 215, 255))
                    * (0.22f * image.Life / 18f);
                // The body sheet for the side the image faces (the zora's left sheets have the left tunic).
                Texture2D body = SariaBodyComposite.GetBody(1, Projectile, image.Direction < 0);
                DrawWaterDashImageLayer(body, image, tint, true);
                if (horn != null)
                    DrawWaterDashImageLayer(horn, image, tint, true);
                DrawWaterDashImageLayer(face, image, tint, true);
                // The arm layer (SariaArmComposite), drawn the way the old direction arm sheets were.
                Texture2D armLayer = SariaArmComposite.IsArmLayerFrame(1, image.Frame)
                    ? SariaArmComposite.GetArmLayer(1, image.Direction >= 0) : null;
                if (armLayer != null)
                    DrawWaterDashImageLayer(armLayer, image, tint, false, image.Direction < 0 ? -2 : 0);
            }
        }

        private void DrawWaterDashImageLayer(Texture2D texture, WaterDashImage image, Color tint, bool flip, int x = 0)
        {
            int height = texture.Height / Main.projFrames[Projectile.type];
            Rectangle frame = new Rectangle(0, height * image.Frame, texture.Width, height);
            Main.spriteBatch.Draw(texture, image.Position - Main.screenPosition + new Vector2(x, 0), frame,
                tint, image.Rotation, frame.Size() * 0.5f, image.Scale,
                flip && image.Direction < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }
    }
}
