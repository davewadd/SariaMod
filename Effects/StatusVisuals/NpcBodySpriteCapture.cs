using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Gores;
using SariaMod.Buffs;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod
{
    // Retain the actual body command only for the duration of this NPC draw.
    // NPCs use different pivots and draw offsets, including when they rotate.
    internal static class NpcBodySpriteCapture
    {
        private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static MethodInfo drawEndpoint, pushEndpoint;
        private static DrawHook drawHook;
        private static PushHook pushHook;
        [ThreadStatic] private static Context context;

        private struct Context
        {
            internal NPC Npc;
            internal SpriteBatch Batch;
            internal Texture2D Texture;
            internal Vector2 ScreenPosition;
            internal bool HasSprite, MatchesFrame;
            internal int Visibility;
            internal float FrostStrength;
            internal SpriteData Sprite;
        }

        internal readonly struct SpriteData
        {
            internal readonly Texture2D Texture;
            internal readonly Rectangle Source;
            internal readonly Vector2 ScreenPosition;
            internal readonly float X, Y, Width, Height, OriginX, OriginY, Sin, Cos;
            internal readonly SpriteEffects Effects;

            internal SpriteData(Texture2D texture, Rectangle source, Vector2 screenPosition,
                float x, float y, float width, float height, float originX, float originY,
                float sin, float cos, SpriteEffects effects)
            {
                Texture = texture; Source = source; ScreenPosition = screenPosition;
                X = x; Y = y; Width = width; Height = height;
                OriginX = originX; OriginY = originY; Sin = sin; Cos = cos; Effects = effects;
            }

            internal Vector2 WorldPoint(Vector2 sourcePoint)
            {
                float u = sourcePoint.X / Source.Width, v = sourcePoint.Y / Source.Height;
                // FNA mirrors the texture coordinates, not the sprite origin.
                if ((Effects & SpriteEffects.FlipHorizontally) != 0) u = 1f - u;
                if ((Effects & SpriteEffects.FlipVertically) != 0) v = 1f - v;
                float x = (u - OriginX) * Width, y = (v - OriginY) * Height;
                return ScreenPosition + new Vector2(X + Cos * x - Sin * y, Y + Sin * x + Cos * y);
            }

            internal void TransformAttachment(float localRotation, SpriteEffects localEffects,
                out float rotation, out SpriteEffects effects)
            {
                SpriteEffects bodyEffects = Effects;
                if (Width < 0f) bodyEffects ^= SpriteEffects.FlipHorizontally;
                if (Height < 0f) bodyEffects ^= SpriteEffects.FlipVertically;
                bool mirrored = ((bodyEffects & SpriteEffects.FlipHorizontally) != 0)
                    != ((bodyEffects & SpriteEffects.FlipVertically) != 0);
                rotation = MathF.Atan2(Sin, Cos) + (mirrored ? -localRotation : localRotation);
                effects = localEffects ^ bodyEffects;
            }
        }

        private delegate void DrawDelegate(Main self, SpriteBatch batch, NPC npc, bool behindTiles, Vector2 screenPosition);
        private delegate void DrawHook(DrawDelegate orig, Main self, SpriteBatch batch, NPC npc, bool behindTiles, Vector2 screenPosition);
        private delegate void PushDelegate(SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
            float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);
        private delegate void PushHook(PushDelegate orig, SpriteBatch self, Texture2D texture, float sx, float sy, float sw, float sh,
            float dx, float dy, float dw, float dh, Color color, float ox, float oy, float sin, float cos, float depth, byte effects);

        internal static void Load()
        {
            if (Main.dedServ || drawHook != null) return;
            try
            {
                drawEndpoint = typeof(Main).GetMethod("DrawNPCDirect", Methods, null,
                    new[] { typeof(SpriteBatch), typeof(NPC), typeof(bool), typeof(Vector2) }, null)
                    ?? throw new MissingMethodException("NPC body drawing endpoint was not found.");
                pushEndpoint = typeof(SpriteBatch).GetMethod("PushSprite", Methods)
                    ?? throw new MissingMethodException("NPC sprite submission endpoint was not found.");
                pushHook = Push;
                HookEndpointManager.Add(pushEndpoint, pushHook);
                drawHook = DrawNPC;
                HookEndpointManager.Add(drawEndpoint, drawHook);
            }
            catch { Unload(); throw; }
        }

        internal static void Unload()
        {
            if (drawHook != null) HookEndpointManager.Remove(drawEndpoint, drawHook);
            if (pushHook != null) HookEndpointManager.Remove(pushEndpoint, pushHook);
            drawHook = null; pushHook = null;
            drawEndpoint = pushEndpoint = null;
            context = default;
        }

        internal static bool TryGet(NPC npc, out SpriteData sprite)
        {
            sprite = context.Sprite;
            return context.HasSprite && ReferenceEquals(context.Npc, npc);
        }

        private static void DrawNPC(DrawDelegate orig, Main self, SpriteBatch batch, NPC npc,
            bool behindTiles, Vector2 screenPosition)
        {
            Context previous = context;
            context = default;
            try
            {
                if (npc != null && npc.active && !npc.IsABestiaryIconDummy
                    && (FrozenNPCVisualManager.HasChilledGoreEffect(npc.whoAmI)
                        || CharredNPCVisualManager.HasCharredEffect(npc.whoAmI)
                        || npc.HasBuff(ModContent.BuffType<Burning2>()))
                    && npc.type >= 0 && npc.type < TextureAssets.Npc.Length)
                {
                    var asset = TextureAssets.Npc[npc.type];
                    // DrawNPCDirect dispatches its body and PostDraw through
                    // Main.spriteBatch, even when passed another batch.
                    context = new Context { Npc = npc, Batch = Main.spriteBatch ?? batch,
                        Texture = asset != null && asset.IsLoaded ? asset.Value : null, ScreenPosition = screenPosition,
                        FrostStrength = FrozenNPCVisualManager.GetBodyFrostStrength(npc) };
                }
                // PostDraw runs inside this call, so attached visuals can use
                // the command before this scope releases all NPC/texture state.
                orig(self, batch, npc, behindTiles, screenPosition);
            }
            finally { context = previous; }
        }

        private static void Push(PushDelegate orig, SpriteBatch self, Texture2D texture,
            float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
            Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
        {
            if (context.Npc == null || context.Batch != self)
            {
                orig(self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects);
                return;
            }
            // The native draw may load an NPC's texture for the first time.
            if (context.Texture == null)
            {
                var asset = TextureAssets.Npc[context.Npc.type];
                if (asset != null && asset.IsLoaded) context.Texture = asset.Value;
            }
            bool bodyTexture = context.Texture == texture;
            Texture2D drawTexture = bodyTexture && context.FrostStrength > 0f
                ? NpcFrozenBodyPalette.GetTexture(texture, context.FrostStrength) : texture;
            orig(self, drawTexture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects);
            // Capture the original artwork for silhouette queries. The palette
            // texture only changes native body pixels, so PostDraw chunks/flames
            // keep their own artwork and remain above the body color.
            if (!bodyTexture
                || color == Color.Transparent || sw <= 0f || sh <= 0f || dw == 0f || dh == 0f)
                return;
            var source = new Rectangle((int)MathF.Round(sx * texture.Width), (int)MathF.Round(sy * texture.Height),
                (int)MathF.Round(sw * texture.Width), (int)MathF.Round(sh * texture.Height));
            if (source.Width <= 0 || source.Height <= 0 || source.X < 0 || source.Y < 0
                || source.Right > texture.Width || source.Bottom > texture.Height) return;
            bool matchesFrame = source == context.Npc.frame;
            int visibility = Math.Max(Math.Max(color.A, color.R), Math.Max(color.G, color.B));
            // Prefer the current frame and full body over faint afterimages.
            // Equal passes share the native final transform (e.g. a body glow).
            if (context.HasSprite && (context.MatchesFrame && !matchesFrame
                || context.MatchesFrame == matchesFrame && visibility < context.Visibility)) return;
            context.Sprite = new SpriteData(texture, source, context.ScreenPosition,
                dx, dy, dw, dh, ox, oy, sin, cos, (SpriteEffects)(effects & 3));
            context.HasSprite = true;
            context.MatchesFrame = matchesFrame;
            context.Visibility = visibility;
        }
    }
}
