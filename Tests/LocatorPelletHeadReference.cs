using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using GameMain = Terraria.Main;

// Frozen head drawing from the installed build before the stress optimizations.
internal static class LocatorPelletHeadReference
{
    private static readonly Func<Projectile, Color, Color> alpha = (Func<Projectile, Color, Color>)
        typeof(LocatorTrailRenderer).GetMethod("ApplyAlpha", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate(typeof(Func<Projectile, Color, Color>));

    internal static void Draw(Projectile projectile)
    {
        Texture2D texture = TextureAssets.MagicPixel.Value;
        float t = GameMain.GlobalTimeWrappedHourly;
        Vector2 center = projectile.Center;
        float radius = 8f * projectile.scale;
        float rotation = t * 4.5f;
        float width = 1.75f * projectile.scale;
        Color color = Color.Lerp(Color.DeepPink, Color.HotPink, (float)Math.Sin(t * 2.2f) * .5f + .5f);
        Span<Vector2> points = stackalloc Vector2[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = rotation + MathHelper.TwoPi * (i / 6f);
            points[i] = center + new Vector2(radius, 0f).RotatedBy(angle);
        }
        Color fill = Color.MediumPurple * .7f;
        for (int i = 1; i < 5; i++)
        {
            Vector2 difference = points[i] - center;
            float length = difference.Length();
            if (length <= .001f) continue;
            float angle = difference.ToRotation();
            Vector2 middle = (center + points[i]) * .5f - GameMain.screenPosition + new Vector2(0f, projectile.gfxOffY);
            Line(texture, middle, alpha(projectile, fill * .5f), angle, new Vector2(length, width * 2f));
        }
        Outlines(projectile, points, color, Color.Lerp(color, Color.White, .5f) * .9f, width, width * .45f, texture);
        Lighting.AddLight(center, color.ToVector3() * .65f);
        t = GameMain.GlobalTimeWrappedHourly;
        float animationTime = (600 - projectile.timeLeft) * .01f;
        float progress = animationTime % 1.5f;
        float expandingRadius = MathHelper.Lerp(radius, radius * 2.5f, progress);
        float opacity = MathHelper.Clamp(1f - progress * .8f, 0f, 1f);
        Color expanding;
        if (progress < .5f)
        {
            Color start = Color.Lerp(Color.DeepPink, Color.HotPink, (float)Math.Sin(t * 2.2f) * .5f + .5f);
            expanding = Color.Lerp(start, Color.White, progress * 2f);
        }
        else expanding = Color.Lerp(Color.White, Color.MediumPurple, (progress - .5f) * 2f);
        expanding *= opacity;
        for (int i = 0; i < 6; i++)
        {
            float angle = rotation + MathHelper.TwoPi * (i / 6f);
            points[i] = center + new Vector2(expandingRadius, 0f).RotatedBy(angle);
        }
        Outlines(projectile, points, expanding, Color.Lerp(expanding, Color.White, .4f) * (opacity * .6f),
            width * .8f, width * .3f, texture);
        Lighting.AddLight(center, expanding.ToVector3() * opacity * .4f);
    }

    private static void Outlines(Projectile projectile, ReadOnlySpan<Vector2> points, Color outer, Color inner,
        float outerWidth, float innerWidth, Texture2D texture)
    {
        Span<Vector4> lines = stackalloc Vector4[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 a = points[i], b = points[(i + 1) % points.Length];
            Vector2 difference = b - a;
            float length = difference.Length();
            Vector2 middle = (a + b) * .5f - GameMain.screenPosition + new Vector2(0f, projectile.gfxOffY);
            lines[i] = new Vector4(middle.X, middle.Y, difference.ToRotation(), length);
            if (length <= .001f) continue;
            Line(texture, middle, alpha(projectile, outer), lines[i].Z, new Vector2(length, outerWidth));
        }
        foreach (Vector4 line in lines)
        {
            if (line.W <= .001f) continue;
            Line(texture, new Vector2(line.X, line.Y), alpha(projectile, inner), line.Z, new Vector2(line.W, innerWidth));
        }
    }

    private static void Line(Texture2D texture, Vector2 position, Color color, float rotation, Vector2 scale)
        => GameMain.spriteBatch.Draw(texture, position, new Rectangle(0, 0, 1, 1), color, rotation,
            new Vector2(.5f), scale, SpriteEffects.None, 0f);
}

