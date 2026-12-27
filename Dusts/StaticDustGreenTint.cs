using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Dusts
{
    /// <summary>
    /// Green electric dust has no sprite of its own. It uses the palest yellow one, and this
    /// tint gives it the three shades the other colors have.
    /// </summary>
    internal static class StaticDustGreenTint
    {
        private const int ShadeHeight = 10;
        private const int PalestShade = 2;
        private static readonly Color[] Shades = { new Color(33, 243, 40), new Color(115, 220, 140), new Color(210, 255, 255) };

        internal static void ChooseShade(Dust dust)
        {
            dust.customData = dust.frame.Y / ShadeHeight;
            dust.frame.Y = PalestShade * ShadeHeight;
        }

        internal static Color Apply(Dust dust, Color light)
        {
            Color shade = Shades[dust.customData is int chosen ? chosen : 0];
            return new Color(light.R * shade.R / 255, light.G * shade.G / 255, light.B * shade.B / 255, light.A);
        }
    }
}
