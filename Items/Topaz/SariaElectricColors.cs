using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// The color of Saria's electricity at one moment. Her charge takes it from red over yellow, green
    /// and light blue to purple, and snow turns it pink. Between two colors, light is mixed, sprites
    /// are faded over each other and dust comes in both.
    /// </summary>
    internal readonly struct SariaElectricColors
    {
        internal const int Red = 0, Yellow = 1, Green = 2, Blue = 3, Purple = 4;
        private const int Pink = 5;
        // By charge, from none to full.
        private static readonly int[] StepOfCharge = { Red, Red, Yellow, Yellow, Green, Blue, Purple };

        private static readonly Color[] Colors = { Color.Red, Color.Yellow, new Color(50, 235, 70), Color.DeepSkyBlue, Color.MediumOrchid, Color.HotPink };
        // Green has no sprites of its own. It takes the yellow ones and changes their four colors in memory.
        private static readonly string[] SmallBolts = { "LightningRed1", "LightningBody", "LightningBody", "LightningBlue1", "LightningPurple1", "LightningPink1" };
        private static readonly string[] LargeBolts = { "LightningRed", "LightningBody3", "LightningBody3", "LightningBlue", "LightningPurple", "LightningPink" };

        private static readonly Dictionary<Color, Color> YellowToGreen = new Dictionary<Color, Color>
        {
            [new Color(183, 178, 8)] = new Color(8, 183, 8), [new Color(214, 219, 115)] = new Color(115, 219, 115),
            [new Color(255, 253, 113)] = new Color(113, 255, 113), [new Color(255, 254, 210)] = new Color(210, 255, 210),
        };
        private const int GreenCacheGroup = 41;

        private readonly int step;
        // How much of the next color and of pink there is, from 0 to 1.
        private readonly float next;
        private readonly float snow;

        internal SariaElectricColors(float step, float snow)
        {
            step = MathHelper.Clamp(step, Red, Purple);
            this.step = Math.Min((int)step, Purple - 1);
            next = step - this.step;
            this.snow = MathHelper.Clamp(snow, 0f, 1f);
        }

        internal static float StepOf(int charge) => StepOfCharge[Math.Clamp(charge, 0, StepOfCharge.Length - 1)];

        internal Color Color => Color.Lerp(Color.Lerp(Colors[step], Colors[step + 1], next), Colors[Pink], snow);
        // For flashes that are almost white.
        internal Color PaleColor => Color.Lerp(Color, Color.White, 0.6f);

        // Each piece of dust has one of the colors, so ask for every single one.
        internal int Spark => Pick() switch
        {
            Red => ModContent.DustType<StaticDustNormalRed>(),
            Yellow => ModContent.DustType<StaticDustNormal>(),
            Green => ModContent.DustType<StaticDustNormalGreen>(),
            Blue => ModContent.DustType<StaticDustNormalBlue>(),
            Purple => ModContent.DustType<StaticDustNormalPurple>(),
            _ => ModContent.DustType<StaticDustNormalPink>(),
        };

        internal int Burst => Pick() switch
        {
            Red => ModContent.DustType<StaticDustRed>(),
            Yellow => ModContent.DustType<StaticDust>(),
            Green => ModContent.DustType<StaticDustGreen>(),
            Blue => ModContent.DustType<StaticDustBlue>(),
            Purple => ModContent.DustType<StaticDustPurple>(),
            _ => ModContent.DustType<StaticDustPink>(),
        };

        internal int Ring => Pick() switch
        {
            Red => ModContent.DustType<StaticDustRingRed>(),
            Yellow => ModContent.DustType<StaticDustRingYellow>(),
            Green => ModContent.DustType<StaticDustRingGreen>(),
            Blue => ModContent.DustType<StaticDustRingBlue>(),
            Purple => ModContent.DustType<StaticDustRingPurple>(),
            _ => ModContent.DustType<StaticDustRingPink>(),
        };

        private int Pick() => Main.rand.NextFloat() < snow ? Pink : Main.rand.NextFloat() < next ? step + 1 : step;

        /// <summary>One piece of the lightning from her thundercloud.</summary>
        internal void DrawBolt(Projectile piece, bool isLarge, Color lightColor)
        {
            Color color = piece.GetAlpha(lightColor);
            if (next < 1f && snow < 1f) DrawSprite(piece, isLarge, step, color);
            if (next > 0f && snow < 1f) DrawSprite(piece, isLarge, step + 1, color * next);
            if (snow > 0f) DrawSprite(piece, isLarge, Pink, color * snow);
        }

        private static void DrawSprite(Projectile piece, bool isLarge, int kind, Color color)
        {
            Texture2D texture = ModContent.Request<Texture2D>("SariaMod/Items/Topaz/" + (isLarge ? LargeBolts : SmallBolts)[kind]).Value;
            if (kind == Green) texture = TextureColorSwap.Apply(texture, YellowToGreen, GreenCacheGroup);
            int height = texture.Height / Main.projFrames[piece.type];
            var frame = new Rectangle(0, height * piece.frame, texture.Width, height);
            Main.spriteBatch.Draw(texture, piece.Center - Main.screenPosition + new Vector2(0f, piece.gfxOffY), frame, color,
                piece.rotation, frame.Size() / 2f, piece.scale, SpriteEffects.None, 0f);
        }
    }
}
