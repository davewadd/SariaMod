using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SariaMod.Items.Strange
{
    /// <summary>The colors of the sparks around Saria's electric form. They show how much charge she has.</summary>
    internal static class SariaChargeSparks
    {
        // Red with the first charge, purple when she is full.
        private static readonly Color[] Colors =
        {
            new Color(255, 55, 50), new Color(255, 145, 35), new Color(255, 235, 70),
            new Color(85, 255, 95), new Color(65, 150, 255), new Color(190, 75, 255),
        };

        // The sprites have one light blue. In white they take on any color.
        private static readonly Dictionary<Color, Color> ToWhite = new Dictionary<Color, Color> { [new Color(139, 246, 255)] = Color.White };
        private const int CacheGroup = 40;

        internal static Color ColorOf(int charge) => Colors[Math.Clamp(charge, 1, Colors.Length) - 1];

        internal static Texture2D WithoutColor(Texture2D sparks) => TextureColorSwap.Apply(sparks, ToWhite, CacheGroup);
    }
}
