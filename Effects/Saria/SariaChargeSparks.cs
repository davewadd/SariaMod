using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SariaMod.Items.Strange
{
    /// <summary>The sparks around Saria's electric form without their own color. They get the one that shows her charge.</summary>
    internal static class SariaChargeSparks
    {
        // The sprites have one light blue. In white they take on any color.
        private static readonly Dictionary<Color, Color> ToWhite = new Dictionary<Color, Color> { [new Color(139, 246, 255)] = Color.White };
        private const int CacheGroup = 40;

        internal static Texture2D WithoutColor(Texture2D sparks) => TextureColorSwap.Apply(sparks, ToWhite, CacheGroup);
    }
}
