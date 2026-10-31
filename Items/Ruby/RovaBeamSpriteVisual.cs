using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using System;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    internal static class RovaBeamSpriteVisual
    {
        internal const int HandoffFadeTicks = 12;
        internal const int HeadFrameTicks = 4;
        private const int HeadBlendRows = 12;
        private static readonly string[] Names = { "Center", "Body1", "Body2", "End", "End2", "End3", "Impact", "Impact2", "Impact3" };
        private static readonly Asset<Texture2D>[] Textures = new Asset<Texture2D>[9];
        private static readonly Texture2D[] RowSources = new Texture2D[9];
        private static readonly bool[] UniformRows = new bool[9];

        private static Texture2D Texture(int index)
            => (Textures[index] ??= ModContent.Request<Texture2D>(
                "SariaMod/Items/Ruby/RovaBeam" + Names[index], AssetRequestMode.ImmediateLoad)).Value;

        internal static Texture2D BodyTexture(int index) => Texture(index);

        internal static void PrepareAssets()
        {
            for (int index = 0; index < Textures.Length; index++)
            {
                Texture2D texture = Texture(index);
                RovaCoreFlameFlicker.PrepareMask(texture, index + 6);
                if (index == 2) HasUniformRows(texture, index);
            }
            RovaBeamHeatWarp.PrepareAssets();
        }

        internal static float BodyEnd(float headDistance, float scale, bool surfaceContact = false)
            => Math.Max(0f, headDistance - Texture(3).Height * (surfaceContact ? 0.5f : 1f) * scale + HeadBlendRows * scale);

        internal static int GetHeadFrame(int age) => Math.Max(0, age) / HeadFrameTicks % 3;

        internal static float FadeIn(int age)
        {
            float progress = MathHelper.Clamp(age / 12f, 0f, 1f);
            return SmoothStep(progress);
        }

        internal static void GetHandoff(int age, out int current, out int next, out float oldAlpha, out float newAlpha)
        {
            age = Math.Max(0, age);
            int phase = age % (HandoffFadeTicks * 2);
            current = age / (HandoffFadeTicks * 2) % 3;
            next = (current + 1) % 3;
            newAlpha = SmoothStep(MathHelper.Clamp(phase / (float)HandoffFadeTicks, 0f, 1f));
            oldAlpha = 1f - SmoothStep(MathHelper.Clamp((phase - HandoffFadeTicks) / (float)HandoffFadeTicks, 0f, 1f));
        }

        private static float SmoothStep(float value) => value * value * (3f - 2f * value);

        internal static float GetIntensity(int age, int identity, bool underlay)
        {
            float phase = (identity & 255) * 0.37f;
            // Keep the live beam bright. The wider copy breathes at its own cadence.
            return underlay
                ? 0.86f + 0.09f * (float)Math.Sin(age * 0.37f + phase + 1.7f)
                    + 0.05f * (float)Math.Sin(age * 0.67f + phase * 0.73f)
                : 0.94f + 0.04f * (float)Math.Sin(age * 0.49f + phase)
                    + 0.02f * (float)Math.Sin(age * 0.91f + phase * 0.73f);
        }

        private static bool HasUniformRows(Texture2D texture, int index)
        {
            if (RowSources[index] == texture) return UniformRows[index];
            var pixels = new Color[texture.Width * texture.Height];
            texture.GetData(pixels);
            bool uniform = true;
            for (int i = texture.Width; i < pixels.Length && uniform; i++)
                uniform = pixels[i] == pixels[i % texture.Width];
            RowSources[index] = texture;
            return UniformRows[index] = uniform;
        }

        internal static void DrawBody(int index, Vector2 origin, float angle, float from, float to, float widthScale, float alpha,
            int age, int identity)
        {
            if (to <= from || alpha <= 0f || widthScale <= 0f) return;
            Texture2D texture = Texture(index);
            Vector2 direction = angle.ToRotationVector2();
            bool uniform = index != 1 && HasUniformRows(texture, index);
            // Uniform stripes need only one quad. For edited detail, tile the pixels
            // and apply all shimmer copies after the base so tile edges cannot show.
            for (int pass = 0; pass < 2; pass++)
            for (float distance = from; distance < to;)
            {
                int row = uniform ? 0 : (int)distance % texture.Height;
                int rows = uniform ? texture.Height : Math.Min(texture.Height - row, (int)Math.Ceiling(to - distance));
                float sectionAlpha = alpha;
                if (index == 1)
                {
                    rows = 1;
                    sectionAlpha *= SmoothStep(MathHelper.Clamp((to - distance - 0.5f) / 24f, 0f, 1f));
                }
                float length = uniform ? to - distance : Math.Min(rows, to - distance);
                Vector2 position = origin + direction * distance - Main.screenPosition;
                Rectangle source = new Rectangle(0, row, texture.Width, rows);
                Vector2 anchor = new Vector2(texture.Width * 0.5f, 0f);
                Vector2 scale = new Vector2(widthScale, length / rows);
                if (pass == 0)
                    Main.spriteBatch.Draw(texture, position, source, Color.White * sectionAlpha, angle - MathHelper.PiOver2,
                        anchor, scale, SpriteEffects.None, 0f);
                else
                    RovaCoreFlameFlicker.DrawSprite(Main.spriteBatch, texture, position, source, angle - MathHelper.PiOver2,
                        anchor, scale, index + 6, identity, age, sectionAlpha, 6);
                distance += length;
            }
        }

        internal static void DrawCenter(Vector2 position, float angle, float scale, float alpha, int age, int identity)
        {
            Texture2D texture = Texture(0);
            Main.spriteBatch.Draw(texture, position - Main.screenPosition, null, Color.White * alpha,
                angle - MathHelper.PiOver2, texture.Size() * 0.5f, scale, SpriteEffects.None, 0f);
            RovaCoreFlameFlicker.DrawSprite(Main.spriteBatch, texture, position - Main.screenPosition, null,
                angle - MathHelper.PiOver2, texture.Size() * 0.5f, new Vector2(scale), 6, identity, age, alpha, 6);
        }

        internal static void DrawHead(Vector2 position, float angle, float scale, float alpha, int age, float availableLength,
            int identity, bool surfaceContact = false)
            => DrawHandoff(3, position, angle, scale, alpha, age, availableLength, !surfaceContact, identity, normalFrames: true);

        internal static void DrawImpact(Vector2 position, float angle, float scale, float alpha, int age, float distanceFromSource, int identity)
            => DrawHandoff(6, position, angle, scale, alpha, age, distanceFromSource, false, identity);

        private static void DrawHandoff(int first, Vector2 position, float angle, float scale, float alpha,
            int age, float availableLength, bool tip, int identity, bool normalFrames = false)
        {
            if (scale <= 0f || alpha <= 0f || availableLength <= 0f) return;
            if (normalFrames)
                DrawFrame(first + GetHeadFrame(age), 1f);
            else
            {
                GetHandoff(age, out int current, out int next, out float oldAlpha, out float newAlpha);
                DrawFrame(first + current, oldAlpha);
                DrawFrame(first + next, newAlpha);
            }

            void DrawFrame(int index, float opacity)
            {
                if (opacity <= 0f) return;
                Texture2D texture = Texture(index);
                float anchorY = tip ? texture.Height : texture.Height * 0.5f;
                int firstRow = (int)Math.Ceiling(Math.Max(0f, anchorY - availableLength / scale));
                if (firstRow >= texture.Height) return;
                for (int pass = 0; pass < 2; pass++)
                for (int row = firstRow; row < texture.Height;)
                {
                    bool blend = normalFrames && row < HeadBlendRows;
                    int rows = blend ? 1 : texture.Height - row;
                    float rowAlpha = alpha * opacity * (blend ? SmoothStep((row + 0.5f) / HeadBlendRows) : 1f);
                    Rectangle source = new Rectangle(0, row, texture.Width, rows);
                    Vector2 anchor = new Vector2(texture.Width * 0.5f, anchorY - row);
                    if (pass == 0)
                        Main.spriteBatch.Draw(texture, position - Main.screenPosition, source, Color.White * rowAlpha,
                            angle - MathHelper.PiOver2, anchor, scale, SpriteEffects.None, 0f);
                    else
                        RovaCoreFlameFlicker.DrawSprite(Main.spriteBatch, texture, position - Main.screenPosition, source,
                            angle - MathHelper.PiOver2, anchor, new Vector2(scale), index + 6, identity, age, rowAlpha, 6);
                    row += rows;
                }
            }
        }

        internal static void Unload()
        {
            RovaBeamHeatWarp.Unload();
            Array.Clear(Textures, 0, Textures.Length);
            Array.Clear(RowSources, 0, RowSources.Length);
        }
    }
}
