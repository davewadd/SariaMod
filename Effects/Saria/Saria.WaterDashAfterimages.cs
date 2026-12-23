using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private struct DashImage
        {
            public Vector2 Position;
            public float Rotation, Scale;
            public int Frame, Direction, Life;
        }

        private const int DashImageTicks = 18;
        private readonly DashImage[] waterDashImages = new DashImage[6];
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
            AddDashImage(waterDashImages, ref waterDashImageIndex, WaterDashDrawFrame);
        }

        private void AddDashImage(DashImage[] images, ref int index, int frame)
        {
            images[index] = new DashImage {
                Position = Projectile.Center + new Vector2(0, Projectile.gfxOffY + 1f),
                Rotation = Projectile.rotation, Scale = Projectile.scale,
                Frame = frame, Direction = Projectile.spriteDirection, Life = DashImageTicks
            };
            index = (index + 1) % images.Length;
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
            DrawDashImages(waterDashImages, waterDashImageIndex, 1, Projectile.GetAlpha(lightColor).MultiplyRGB(new Color(170, 215, 255)) * 0.22f);
        }

        // Oldest first. They fade with their age.
        private void DrawDashImages(DashImage[] images, int oldest, int form, Color color)
        {
            if (!Array.Exists(images, image => image.Life > 0)) return;
            const string root = "SariaMod/Items/Strange/";
            Texture2D face = SariaFaceColorKey.GetProcessedFace(ModContent.Request<Texture2D>(
                root + "GlobalSariaAnimations/SariaNormalFace").Value, form);
            Texture2D hornSheet = SariaHornComposite.GetHorn();
            Texture2D horn = hornSheet == null ? null : SariaFaceColorKey.GetProcessedFace(hornSheet, form);
            for (int offset = 0; offset < images.Length; offset++)
            {
                DashImage image = images[(oldest + offset) % images.Length];
                if (image.Life <= 0) continue;
                Color tint = color * ((float)image.Life / DashImageTicks);
                // The body sheet for the side the image faces (the zora's left sheets have the left tunic).
                Texture2D body = SariaBodyComposite.GetBody(form, Projectile, image.Direction < 0);
                DrawDashImageLayer(body, image, tint, true);
                if (horn != null)
                    DrawDashImageLayer(horn, image, tint, true);
                DrawDashImageLayer(face, image, tint, true);
                // The arm layer (SariaArmComposite), drawn the way the old direction arm sheets were.
                Texture2D armLayer = SariaArmComposite.IsArmLayerFrame(form, image.Frame)
                    ? SariaArmComposite.GetArmLayer(form, image.Direction >= 0) : null;
                if (armLayer != null)
                    DrawDashImageLayer(armLayer, image, tint, false, image.Direction < 0 ? -2 : 0);
            }
        }

        private void DrawDashImageLayer(Texture2D texture, DashImage image, Color tint, bool flip, int x = 0)
        {
            int height = texture.Height / Main.projFrames[Projectile.type];
            Rectangle frame = new Rectangle(0, height * image.Frame, texture.Width, height);
            Main.spriteBatch.Draw(texture, image.Position - Main.screenPosition + new Vector2(x, 0), frame,
                tint, image.Rotation, frame.Size() * 0.5f, image.Scale,
                flip && image.Direction < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }
    }
}
