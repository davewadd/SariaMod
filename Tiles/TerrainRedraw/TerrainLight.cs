using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics;
using Terraria.Graphics.Light;

namespace SariaMod.Tiles.TerrainRedraw
{
    // Terraria's light for a block of tiles, copied out of its light engine once per
    // redraw. Terraria asks the engine through several calls for each tile and each
    // of its neighbors, about 100,000 times per redraw of a full screen.
    internal static class TerrainLight
    {
        private const BindingFlags Members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static Func<object> activeEngine;
        private static Func<LightingEngine, LightMap> activeMap;
        private static Func<LightingEngine, Rectangle> activeArea;
        private static Func<LightMap, Vector3[]> mapColors;
        private static Func<float> globalBrightness;
        private static readonly Vector128<float> colorOnly = Vector128.Create(-1, -1, -1, 0).AsSingle();
        private static Vector128<float>[] cells = Array.Empty<Vector128<float>>();

        internal static float Brightness { get; private set; }
        // Cells per row of the copy, its one tile border included.
        internal static int Stride { get; private set; }

        internal static void Load()
        {
            activeEngine = Read<Func<object>>(typeof(Lighting), "_activeEngine", typeof(object));
            globalBrightness = Expression.Lambda<Func<float>>(Expression.Property(null,
                typeof(Lighting).GetProperty("GlobalBrightness", Members))).Compile();
            activeMap = Read<Func<LightingEngine, LightMap>>(typeof(LightingEngine), "_activeLightMap");
            activeArea = Read<Func<LightingEngine, Rectangle>>(typeof(LightingEngine), "_activeProcessedArea");
            mapColors = Read<Func<LightMap, Vector3[]>>(typeof(LightMap), "_colors");
        }

        internal static void Unload()
        {
            activeEngine = null; globalBrightness = null; activeMap = null; activeArea = null; mapColors = null;
            cells = Array.Empty<Vector128<float>>();
        }

        internal static T Read<T>(Type owner, string name, Type result = null) where T : Delegate
        {
            FieldInfo field = owner.GetField(name, Members) ?? throw new MissingFieldException(owner.Name, name);
            ParameterExpression[] self = field.IsStatic ? Array.Empty<ParameterExpression>() : new[] { Expression.Parameter(owner) };
            Expression value = Expression.Field(field.IsStatic ? null : self[0], field);
            return Expression.Lambda<T>(result == null ? value : Expression.Convert(value, result), self).Compile();
        }

        // Only the color light mode uses this engine; the others keep Terraria's own drawing.
        internal static bool Available => Sse41.IsSupported && activeEngine?.Invoke() is LightingEngine;

        // Copies the light of these tiles and of the tiles next to them.
        internal static ref Vector128<float> Copy(Rectangle tiles)
        {
            var engine = (LightingEngine)activeEngine();
            LightMap map = activeMap(engine);
            Rectangle lit = activeArea(engine);
            Vector3[] colors = mapColors(map);
            Brightness = globalBrightness();
            Stride = tiles.Width + 2;
            int length = Stride * (tiles.Height + 2);
            if (cells.Length < length) cells = new Vector128<float>[length];
            Array.Clear(cells, 0, length);
            int left = tiles.Left - 1, top = tiles.Top - 1;
            int firstX = Math.Max(left, lit.Left), lastX = Math.Min(tiles.Right + 1, lit.Right);
            int firstY = Math.Max(top, lit.Top), lastY = Math.Min(tiles.Bottom + 1, lit.Bottom);
            for (int x = firstX; x < lastX; x++)
            {
                int source = (x - lit.Left) * map.Height + firstY - lit.Top;
                int target = (firstY - top) * Stride + x - left;
                for (int y = firstY; y < lastY; y++, source++, target += Stride)
                {
                    // The engine always keeps more colors than its area has, so the
                    // fourth value read here, the next color's red, is still in the array.
                    cells[target] = Sse.And(Unsafe.ReadUnaligned<Vector128<float>>(ref Unsafe.As<Vector3, byte>(ref colors[source])), colorOnly);
                }
            }
            return ref At(0, 0);
        }

        // The copied light of one of those tiles, counted from the first.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref Vector128<float> At(int column, int row) => ref cells[(row + 1) * Stride + column + 1];
    }

    // The arithmetic Terraria does on a light before it tints a piece with it, four
    // channels at a time. The steps and their order are Terraria's, so the bytes are too.
    internal static class TerrainLightMath
    {
        internal static readonly Vector128<int> ByteLimit = Vector128.Create(255);
        private static readonly Vector128<byte> opaque = Vector128.Create(0xFF000000u).AsByte();

        // Lighting.GetColor.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<int> Bytes(Vector128<float> light, Vector128<float> scale)
            => Sse41.Min(Sse2.ConvertToVector128Int32WithTruncation(Sse.Multiply(light, scale)), ByteLimit);

        // Four colors, packed as Color does, fully opaque.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Pack(Vector128<int> a, Vector128<int> b, Vector128<int> c, Vector128<int> d)
            => Sse2.Or(Sse2.PackUnsignedSaturate(Sse2.PackSignedSaturate(a, b), Sse2.PackSignedSaturate(c, d)), opaque).AsUInt32();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Color ToColor(Vector128<int> bytes) => new() { PackedValue = Pack(bytes, bytes, bytes, bytes).ToScalar() };

        // Color.ToVector3.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<float> ToLight(Color color) => Sse.Divide(Sse2.ConvertToVector128Single(Unpack(color)), Vector128.Create(255f));

        // The .NET 6 that tModLoader runs on can compile Vector128.Create(a, b, c, d) to
        // wrong values when its arguments are worked out in place or smaller than an int
        // (seen 2026-12-22 with both). These two take the values from memory instead.
        internal static Vector128<float> Create(Vector3 color) => Load(new Vector4(color, 0f));

        private static Vector128<float> Load(Vector4 values) => Unsafe.ReadUnaligned<Vector128<float>>(ref Unsafe.As<Vector4, byte>(ref values));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<int> Unpack(Color color)
            => Sse41.ConvertToVector128Int32(Vector128.CreateScalarUnsafe(color.PackedValue).AsByte());

        // Lighting.GetColor4Slice: at each corner of a tile, the darker of the two tiles beside it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void DarkerNeighbors(ref Vector128<float> center, int stride, out Vector128<float> upLeft,
            out Vector128<float> upRight, out Vector128<float> downLeft, out Vector128<float> downRight)
        {
            Vector128<float> up = Unsafe.Add(ref center, -stride), down = Unsafe.Add(ref center, stride);
            Vector128<float> left = Unsafe.Add(ref center, -1), right = Unsafe.Add(ref center, 1);
            float upSum = Sum(up), downSum = Sum(down), leftSum = Sum(left), rightSum = Sum(right);
            upLeft = upSum >= leftSum ? left : up; upRight = upSum >= rightSum ? right : up;
            downLeft = downSum >= leftSum ? left : down; downRight = downSum >= rightSum ? right : down;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Sum(Vector128<float> light) => light.GetElement(0) + light.GetElement(1) + light.GetElement(2);

        // Lighting.GetCornerColors.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static VertexColors Corners(ref Vector128<float> center, int stride, Vector128<float> quarterBytes)
        {
            Vector128<float> own = center, left = Unsafe.Add(ref center, -1), right = Unsafe.Add(ref center, 1);
            ref Vector128<float> up = ref Unsafe.Add(ref center, -stride), down = ref Unsafe.Add(ref center, stride);
            Vector128<uint> packed = Pack(Corner(up, Unsafe.Add(ref up, -1), left, own, quarterBytes), Corner(up, Unsafe.Add(ref up, 1), right, own, quarterBytes),
                Corner(down, Unsafe.Add(ref down, -1), left, own, quarterBytes), Corner(down, Unsafe.Add(ref down, 1), right, own, quarterBytes));
            VertexColors colors = default;
            colors.TopLeftColor.PackedValue = packed.GetElement(0); colors.TopRightColor.PackedValue = packed.GetElement(1);
            colors.BottomLeftColor.PackedValue = packed.GetElement(2); colors.BottomRightColor.PackedValue = packed.GetElement(3);
            return colors;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> Corner(Vector128<float> above, Vector128<float> diagonal, Vector128<float> beside, Vector128<float> own, Vector128<float> scale)
            => Sse2.ConvertToVector128Int32WithTruncation(Sse.Multiply(Sse.Add(Sse.Add(Sse.Add(above, diagonal), beside), own), scale));

        // Red, green or blue is above the limit's.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Brighter(Vector128<int> color, Vector128<int> limit)
            => (Sse.MoveMask(Sse2.CompareGreaterThan(color, limit).AsSingle()) & 7) != 0;
    }
}
