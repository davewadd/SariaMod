using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    internal static class TileMaterialColorMath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Color Pack(byte red, byte green, byte blue, byte alpha)
            => new Color { PackedValue = red | (uint)green << 8 | (uint)blue << 16 | (uint)alpha << 24 };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Color Scale(Color value, float amount)
        {
            if (!(amount >= 0f && amount <= 1f)) return value * amount;
            return Pack((byte)(int)(value.R * amount), (byte)(int)(value.G * amount),
                (byte)(int)(value.B * amount), (byte)(int)(value.A * amount));
        }
    }
}
