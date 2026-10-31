using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.SubWorlds
{
    public sealed class TrainingDimensionFade : ModSystem
    {
        private static Action afterBlack;
        private static bool revealing;
        internal static float Opacity { get; private set; }

        public override void Load()
        {
            if (!Main.dedServ) On.Terraria.Main.Draw += Draw;
        }

        public override void Unload()
        {
            On.Terraria.Main.Draw -= Draw;
            Clear();
        }

        internal static void Begin(Action action)
        {
            revealing = false;
            afterBlack = action;
        }

        internal static void Reveal() => revealing = true;

        internal static void CancelAndReveal()
        {
            afterBlack = null;
            revealing = true;
        }

        internal static void Clear()
        {
            afterBlack = null;
            revealing = false;
            Opacity = 0;
        }

        public override void UpdateUI(GameTime gameTime)
        {
            Advance((float)gameTime.ElapsedGameTime.TotalSeconds);
        }

        internal static void Advance(float elapsed)
        {
            float seconds = Math.Clamp(elapsed, 0f, 0.05f);
            if (afterBlack != null)
            {
                Opacity = Math.Min(1f, Opacity + seconds / 0.3f);
                if (Opacity >= 1f)
                {
                    Action action = afterBlack;
                    afterBlack = null;
                    action();
                }
            }
            else if (revealing)
            {
                Opacity = Math.Max(0f, Opacity - seconds / 0.4f);
                if (Opacity <= 0f) revealing = false;
            }
        }

        private static void Draw(On.Terraria.Main.orig_Draw orig, Main self, GameTime gameTime)
        {
            orig(self, gameTime);
            if (Opacity <= 0f || Main.spriteBatch == null || TextureAssets.MagicPixel?.IsLoaded != true)
                return;
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend,
                SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            Viewport viewport = self.GraphicsDevice.Viewport;
            Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value,
                new Rectangle(0, 0, viewport.Width, viewport.Height), Color.Black * Opacity);
            Main.spriteBatch.End();
        }
    }
}
