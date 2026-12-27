using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.UI
{
    // Draws the form change wheel as UI: eight translucent orbs around the screen
    // centre, a yellow ring on the hovered orb, and each form's animated icon (grey
    // while the form is locked). On opening, the orbs spread out from the centre and
    // a vignette darkens the screen edges, leaving a clear circle around the wheel.
    // Input lives in SariaFormChangeUISystem; this panel only reads its state.
    public sealed class SariaFormChangeUIPanel : UIState
    {
        // The overlay's colours (its Color.Lerp amounts clamped to 1): solid Yellow for
        // the highlight and WhiteSmoke for the icons. The orbs were GhostWhite at 25%;
        // they are now 40% so the circles read more clearly.
        private static readonly Color OrbColor = Color.Lerp(Color.GhostWhite, Color.Transparent, 0.6f);
        private static readonly Color HighlightColor = Color.Yellow;
        private static readonly Color IconColor = Color.WhiteSmoke;
        // Orb scale and offset are shared with the hit test (SariaFormChangeUISystem).
        private const float OrbScale = SariaFormChangeUISystem.OrbScale;
        private const float OrbOffsetX = SariaFormChangeUISystem.OrbOffsetX;

        // Animation frames per icon sheet (4 frames step every 6 ticks, 8 every 8).
        private static readonly int[] IconFrames = { 4, 8, 4, 4, 4, 8, 8, 8 };
        private static int[] unlockedIconTypes;
        private static int[] lockedIconTypes;

        private static Asset<Texture2D> orbTexture;
        private static Asset<Texture2D> highlightTexture;

        // Vignette: a radial alpha ramp built in code once (clear inside half its
        // radius, smooth to full darkness just inside the edge). One draw covers the
        // whole screen: the clamp sampler repeats the dark edge texels outward, so
        // there are no seams at any zoom.
        private const int VignetteSize = 256;
        private const float VignetteInner = 0.5f;
        private const float VignetteOuter = 0.98f;
        private const float VignetteDarkness = 0.4f;
        private const float VignetteMargin = 40f / 1.15f; // times WheelScale
        private static Texture2D vignetteTexture;

        internal static void CacheIconTypes()
        {
            int grey = ModContent.ProjectileType<GreyCharge>();
            int grey2 = ModContent.ProjectileType<GreyCharge2>();
            unlockedIconTypes = new[]
            {
                ModContent.ProjectileType<PinkCharge>(),
                ModContent.ProjectileType<BlueCharge>(),
                ModContent.ProjectileType<RedCharge>(),
                ModContent.ProjectileType<YellowCharge>(),
                ModContent.ProjectileType<GreenCharge>(),
                ModContent.ProjectileType<OrangeCharge>(),
                ModContent.ProjectileType<PurpleCharge>(),
                ModContent.ProjectileType<FairyCharge>(),
            };
            // Psyshock is always unlocked; the others use the grey sheet with the same frame count.
            lockedIconTypes = new[]
            {
                unlockedIconTypes[0], grey2, grey, grey, grey, grey2, grey2, grey2,
            };
        }

        internal static void ClearCache()
        {
            unlockedIconTypes = null;
            lockedIconTypes = null;
            orbTexture = null;
            highlightTexture = null;
            Texture2D old = vignetteTexture;
            vignetteTexture = null;
            if (old != null) Main.QueueMainThreadAction(() => old.Dispose());
        }

        // Created on first draw (main thread). 256x256 alpha only, black RGB.
        private static Texture2D GetVignetteTexture()
        {
            if (vignetteTexture != null && !vignetteTexture.IsDisposed)
                return vignetteTexture;
            var pixels = new Color[VignetteSize * VignetteSize];
            float half = VignetteSize / 2f;
            for (int y = 0; y < VignetteSize; y++)
            for (int x = 0; x < VignetteSize; x++)
            {
                float dx = (x + .5f - half) / half, dy = (y + .5f - half) / half;
                float t = MathHelper.Clamp(((float)System.Math.Sqrt(dx * dx + dy * dy) - VignetteInner) / (VignetteOuter - VignetteInner), 0f, 1f);
                float alpha = t * t * (3f - 2f * t); // smoothstep
                pixels[y * VignetteSize + x] = Color.Black * alpha;
            }
            vignetteTexture = new Texture2D(Main.graphics.GraphicsDevice, VignetteSize, VignetteSize);
            vignetteTexture.SetData(pixels);
            return vignetteTexture;
        }

        // Screen-pixel vignette around the wheel. The clear circle is the wheel's
        // finished size (ring plus orb plus a margin), the same at any zoom, times
        // growth (larger while opening and closing, so the darkness moves in and out).
        private static void DrawVignette(SpriteBatch spriteBatch, float strength, float growth, float orbRadius)
        {
            float alpha = VignetteDarkness * strength;
            if (alpha <= 0f)
                return;
            float zoom = Main.GameViewMatrix.Zoom.X;
            float clearRadius = ((175f + VignetteMargin) * SariaFormChangeUISystem.WheelScale + orbRadius) * zoom * growth;
            float texelSize = clearRadius / VignetteInner * 2f / VignetteSize; // screen pixels per texel
            float half = VignetteSize / 2f;
            Vector2 center = new Vector2(Main.screenWidth, Main.screenHeight) / 2f;

            // A source rectangle reaching past the texture on every side covers the
            // whole screen; the origin keeps the circle exactly on the screen centre.
            int sourceX = (int)System.Math.Floor(half - center.X / texelSize) - 1;
            int sourceY = (int)System.Math.Floor(half - center.Y / texelSize) - 1;
            var source = new Rectangle(sourceX, sourceY,
                (int)System.Math.Ceiling(Main.screenWidth / texelSize) + 3,
                (int)System.Math.Ceiling(Main.screenHeight / texelSize) + 3);

            spriteBatch.End();
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, Main.Rasterizer, null, Matrix.Identity);
            spriteBatch.Draw(GetVignetteTexture(), center, source, Color.White * alpha, 0f,
                new Vector2(half - sourceX, half - sourceY), texelSize, SpriteEffects.None, 0f);
        }

        protected override void DrawSelf(SpriteBatch spriteBatch)
        {
            if (unlockedIconTypes == null || !SariaFormChangeUISystem.IsVisible)
                return;

            Player player = Main.LocalPlayer;
            FairyPlayer modPlayer = player.GetModPlayer<FairyPlayer>();
            orbTexture ??= ModContent.Request<Texture2D>("SariaMod/Items/FormIcon");
            highlightTexture ??= ModContent.Request<Texture2D>("SariaMod/Items/FormHighlight");

            float scale = SariaFormChangeUISystem.WheelScale;
            SariaFormChangeUISystem.GetAnimation(out float spreadAmount, out float alpha,
                out float vignette, out float vignetteGrowth);
            float spread = scale * spreadAmount;
            Texture2D orb = orbTexture.Value;
            DrawVignette(spriteBatch, vignette, vignetteGrowth, orb.Width * 0.5f * OrbScale * scale);
            Color orbColor = OrbColor * alpha, iconColor = IconColor * alpha;

            // The batch state of the projectile pass the overlay drew in. The game view
            // matrix zooms about the screen centre (WheelScale divides that zoom out) and
            // mirrors with gravity just like Main.MouseWorld, which the hit test uses.
            spriteBatch.End();
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);

            Vector2 center = new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
            Vector2[] offsets = SariaFormChangeUISystem.SlotOffsets;

            Vector2 orbOrigin = orb.Size() / 2f;
            for (int i = 0; i < SariaFormChangeUISystem.SlotCount; i++)
            {
                Vector2 position = center + offsets[i] * spread;
                position.X += OrbOffsetX * scale;
                spriteBatch.Draw(orb, position, null, orbColor, 0f, orbOrigin, OrbScale * scale, SpriteEffects.None, 0f);
            }

            int hovered = SariaFormChangeUISystem.HoveredSlot;
            if (hovered >= 0)
            {
                Texture2D highlight = highlightTexture.Value;
                spriteBatch.Draw(highlight, center + offsets[hovered] * spread, null, HighlightColor, 0f,
                    highlight.Size() / 2f, scale, SpriteEffects.None, 0f);
            }

            for (int i = 0; i < SariaFormChangeUISystem.SlotCount; i++)
            {
                bool unlocked = SariaFormChangeUISystem.IsUnlocked(modPlayer, i);
                Texture2D icon = TextureAssets.Projectile[unlocked ? unlockedIconTypes[i] : lockedIconTypes[i]].Value;
                int frames = IconFrames[i];
                int frame = frames == 8
                    ? (int)Main.GameUpdateCount / 8 % 8
                    : (int)Main.GameUpdateCount / 6 % 4;
                Rectangle source = icon.Frame(1, frames, 0, frame);
                spriteBatch.Draw(icon, center + offsets[i] * spread, source, iconColor, 0f,
                    source.Size() / 2f, scale, SpriteEffects.None, 0f);
            }

            // Restore the state GameInterfaceLayer began this Game scale layer with.
            spriteBatch.End();
            spriteBatch.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.GameViewMatrix.ZoomMatrix);

            SariaFormChangeUISystem.ApplyHoverLabel(player, modPlayer);
        }
    }
}
