using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Dusts
{
    public sealed partial class LocatorLightShapeDust
    {
        private static bool TryGetGuidedTriangle(Dust dust, object guide, out Shape shape)
        {
            shape = dust?.customData as Shape;
            return guide != null && dust is { active: true } && shape != null
                && ReferenceEquals(shape.Owner, dust) && ReferenceEquals(shape.Guide, guide);
        }

        internal static bool BeginTriangleGuidance(Dust dust, object guide, Vector2 origin)
        {
            if (dust is not { active: true } || dust.customData is not Shape shape
                || !ReferenceEquals(shape.Owner, dust) || guide == null) return false;
            shape.Guide = guide;
            if (shape.GuidanceOffsets == null || shape.GuidanceOffsets.Length < shape.Count)
                shape.GuidanceOffsets = new Vector2[shape.Count];
            for (int i = 0; i < shape.Count; i++)
            {
                shape.GuidanceOffsets[i] = shape.Points[i].Position - origin;
                SetPointColor(ref shape.Points[i], Color.Transparent);
            }
            return true;
        }

        internal static bool IsGuidedTriangle(Dust dust, object guide) => TryGetGuidedTriangle(dust, guide, out _);

        internal static bool ClaimLifetime(Dust dust, object guide, bool emitLight = true)
        {
            if (dust is not { active: true } || dust.customData is not Shape shape
                || !ReferenceEquals(shape.Owner, dust) || guide == null) return false;
            shape.Guide = guide;
            shape.EmitLight = emitLight;
            return true;
        }

        internal static bool TransformGuidedShape(Dust dust, object guide, Vector2 center,
            float radius, float rotation, Color color)
        {
            if (!TryGetGuidedTriangle(dust, guide, out Shape shape) || shape.GuidanceOffsets == null) return false;
            float sin = System.MathF.Sin(rotation), cos = System.MathF.Cos(rotation);
            shape.Velocity = Vector2.Zero;
            bool any = false;
            for (int i = 0; i < shape.Count; i++)
            {
                ref Point point = ref shape.Points[i];
                if (!point.Active) continue;
                Vector2 offset = shape.GuidanceOffsets[i] * radius;
                point.Position = center + new Vector2(offset.X * cos - offset.Y * sin, offset.X * sin + offset.Y * cos);
                point.Scale = .8f; point.FadeIn = 1f;
                SetPointColor(ref point, color); any = true;
            }
            if (any) PositionOwner(shape, DrawBounds());
            return any;
        }

        internal static void ResetGuidedTriangle(Dust dust, object guide)
        {
            if (!TryGetGuidedTriangle(dust, guide, out Shape shape)) return;
            shape.Velocity = Vector2.Zero;
            for (int i = 0; i < shape.Count; i++)
            {
                ref Point point = ref shape.Points[i];
                if (!point.Active) continue;
                point.Scale = .8f;
                point.FadeIn = 1f;
            }
        }

        internal static bool MoveGuidedTriangle(Dust dust, object guide, Vector2 center, Color color)
        {
            if (!TryGetGuidedTriangle(dust, guide, out Shape shape)) return false;
            bool any = false;
            shape.Velocity = Vector2.Zero;
            for (int i = 0; i < shape.Count; i++)
            {
                ref Point point = ref shape.Points[i];
                if (!point.Active) continue;
                any = true;
                point.Position = center + shape.GuidanceOffsets[i];
                point.Scale = .8f;
                SetPointColor(ref point, color);
            }
            if (any) PositionOwner(shape, DrawBounds());
            return any;
        }

        internal static void ReleaseGuidedTriangle(Dust dust, object guide, bool absorbed)
        {
            if (guide == null || dust?.customData is not Shape shape || !ReferenceEquals(shape.Owner, dust)
                || !ReferenceEquals(shape.Guide, guide)) return;
            shape.Guide = null;
            shape.Velocity = Vector2.Zero;
            if (absorbed)
            {
                for (int i = 0; i < shape.Count; i++) shape.Points[i].Active = false;
                dust.active = false;
            }
        }

        private static void SetPointColor(ref Point point, Color color)
        {
            point.Color = color;
            point.Primary = new Color(color.R, color.G, color.B, 0);
            point.Secondary = new Color(System.Math.Max(0, color.R * 2 - 255),
                System.Math.Max(0, color.G * 2 - 255), System.Math.Max(0, color.B * 2 - 255), 0);
            point.Light = new Vector3(color.R / 255f, color.G / 255f, color.B / 255f);
        }
    }
}
