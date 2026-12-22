using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SariaMod.Buffs
{
    internal static class LifeDewVisuals
    {
        private const int PlayerGlowIntervalTicks = 3 * 60;
        private const int SplashIntervalTicks = 6 * 60;
        private const int PlayerGlowDurationTicks = 60;
        private const int SplashDropTicks = 18;
        private const int SplashDurationTicks = 30;
        private const float VisualRange = 1200f;
        private const int PlayerGlowTextureSize = 65;
        private const int NpcSplashOrbCount = 4;
        private const int MaxConcurrentNpcSplashAnimations = 12;
        private const float PlayerGlowStrength = 0.34f;
        private static readonly Color PlayerGreen = new Color(105, 255, 145);
        private static Texture2D _playerGlowTexture;
        private static bool _playerGlowTextureCreationFailed;
        private static bool[] _npcSplashAnimationSlots;
        private static ulong _npcSplashSelectionTick = ulong.MaxValue;

        internal static bool ShouldDrawPlayerGlow(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return IsVisibleTarget(player.Center, player.active && !player.dead)
                && HasActiveLifeDew(player)
                && GetFadeAlpha(player.whoAmI, PlayerGlowIntervalTicks, PlayerGlowDurationTicks) > 0f;
        }

        internal static bool ShouldDrawPlayerSplash(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return IsVisibleTarget(player.Center, player.active && !player.dead)
                && HasActiveLifeDew(player)
                && TryGetSplashProgress(player.whoAmI, out _);
        }

        internal static void DrawPlayerGlow(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            float alpha = GetFadeAlpha(player.whoAmI, PlayerGlowIntervalTicks, PlayerGlowDurationTicks)
                * PlayerGlowStrength;
            if (alpha <= 0f)
            {
                return;
            }

            Vector2 screenCenter = player.Center - Main.screenPosition;
            float radius = MathHelper.Clamp(System.Math.Max(player.width, player.height) * 0.55f + 6f, 12f, 28f);
            AddPlayerGlowSoftGlob(drawInfo.DrawDataCache, screenCenter, radius, PlayerGreen * alpha);
        }

        internal static void AddPlayerWorldLight(Player player)
        {
            if (Main.dedServ || !player.active || player.dead || !HasActiveLifeDew(player))
            {
                return;
            }

            float fade = GetFadeAlpha(player.whoAmI, PlayerGlowIntervalTicks, PlayerGlowDurationTicks);
            if (fade <= 0f)
            {
                return;
            }

            float lightFade = fade * PlayerGlowStrength;
            Lighting.AddLight(
                player.Center,
                0.16f * lightFade,
                0.32f * lightFade,
                0.20f * lightFade);
        }

        internal static void AddNPCWorldLight(NPC npc)
        {
            if (Main.dedServ
                || !IsVisibleTarget(npc.Center, npc.active)
                || !HasActiveLifeDew(npc))
            {
                return;
            }

            float fade = GetFadeAlpha(npc.whoAmI, PlayerGlowIntervalTicks, PlayerGlowDurationTicks);
            if (fade <= 0f)
            {
                return;
            }

            float lightFade = fade * PlayerGlowStrength;
            Lighting.AddLight(
                npc.Center,
                0.16f * lightFade,
                0.32f * lightFade,
                0.20f * lightFade);
        }

        internal static void DrawPlayerSplash(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            if (!TryGetSplashProgress(player.whoAmI, out float progress))
            {
                return;
            }

            Vector2 center = player.Center - Main.screenPosition + new Vector2(0f, 6f);

            if (progress < 1f)
            {
                float dropProgress = SmoothStep(progress);
                Vector2 dropPosition = center - new Vector2(
                    0f,
                    player.height * 0.5f + 42f - dropProgress * (player.height * 0.5f + 42f));
                float dropAlpha = MathHelper.Lerp(0.30f, 0.52f, dropProgress);
                AddSoftGlob(
                    drawInfo.DrawDataCache,
                    dropPosition,
                    MathHelper.Lerp(3f, 5f, dropProgress),
                    PlayerGreen * dropAlpha);
                AddSoftGlob(
                    drawInfo.DrawDataCache,
                    dropPosition - new Vector2(0f, 5f),
                    2f,
                    Color.White * (dropAlpha * 0.7f));
                return;
            }

            float splashProgress = (progress - 1f) / (SplashDurationTicks / (float)SplashDropTicks);
            float easedProgress = SmoothStep(MathHelper.Clamp(splashProgress, 0f, 1f));
            float fade = 1f - easedProgress;
            float ringRadius = MathHelper.Lerp(8f, 48f, easedProgress);

            AddSoftGlob(
                drawInfo.DrawDataCache,
                center,
                MathHelper.Lerp(8f, 12f, easedProgress),
                PlayerGreen * (0.45f * fade));

            for (int i = 0; i < 8; i++)
            {
                float angle = MathHelper.TwoPi * i / 8f - easedProgress * 0.25f;
                Vector2 offset = new Vector2(
                    (float)System.Math.Cos(angle) * ringRadius,
                    (float)System.Math.Sin(angle) * ringRadius * 0.42f);
                Vector2 orbPosition = center + offset;
                AddSoftGlob(
                    drawInfo.DrawDataCache,
                    orbPosition,
                    MathHelper.Lerp(5f, 3f, easedProgress),
                    PlayerGreen * (0.32f * fade));
            }

            AddSoftGlobRing(
                drawInfo.DrawDataCache,
                center,
                MathHelper.Lerp(12f, 48f, easedProgress),
                MathHelper.Lerp(5f, 18f, easedProgress),
                -easedProgress * 0.18f,
                MathHelper.Lerp(6f, 4f, easedProgress),
                PlayerGreen * (0.22f * fade));
            AddSoftGlobRing(
                drawInfo.DrawDataCache,
                center,
                MathHelper.Lerp(7f, 36f, easedProgress),
                MathHelper.Lerp(3f, 12f, easedProgress),
                MathHelper.PiOver4 - easedProgress * 0.18f,
                MathHelper.Lerp(5f, 3f, easedProgress),
                PlayerGreen * (0.16f * fade));
        }

        internal static void DrawNPC(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos)
        {
            if (!IsVisibleTarget(npc.Center, npc.active) || !HasActiveLifeDew(npc))
            {
                return;
            }

            float glowAlpha = GetFadeAlpha(npc.whoAmI, PlayerGlowIntervalTicks, PlayerGlowDurationTicks)
                * PlayerGlowStrength;
            if (glowAlpha > 0f)
            {
                Vector2 screenCenter = npc.Center - screenPos;
                float radius = MathHelper.Clamp(System.Math.Max(npc.width, npc.height) * 0.55f + 6f, 12f, 28f);
                DrawPlayerGlowSoftGlob(spriteBatch, screenCenter, radius, PlayerGreen * glowAlpha);
            }

            if (IsNpcSplashAnimationSelected(npc.whoAmI)
                && TryGetSplashProgress(npc.whoAmI, out float progress))
            {
                DrawNPCSplash(npc, spriteBatch, screenPos, progress);
            }
        }

        private static void DrawNPCSplash(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, float progress)
        {
            Vector2 center = npc.Center - screenPos + new Vector2(0f, 6f);

            if (progress < 1f)
            {
                float dropProgress = SmoothStep(progress);
                Vector2 dropPosition = center - new Vector2(
                    0f,
                    npc.height * 0.5f + 42f - dropProgress * (npc.height * 0.5f + 42f));
                float dropAlpha = MathHelper.Lerp(0.30f, 0.52f, dropProgress);
                DrawSoftGlob(
                    spriteBatch,
                    dropPosition,
                    MathHelper.Lerp(3f, 5f, dropProgress),
                    PlayerGreen * dropAlpha);
                DrawSoftGlob(
                    spriteBatch,
                    dropPosition - new Vector2(0f, 5f),
                    2f,
                    Color.White * (dropAlpha * 0.7f));
                return;
            }

            float splashProgress = (progress - 1f) / (SplashDurationTicks / (float)SplashDropTicks);
            float easedProgress = SmoothStep(MathHelper.Clamp(splashProgress, 0f, 1f));
            float fade = 1f - easedProgress;
            float ringRadius = MathHelper.Lerp(8f, 48f, easedProgress);

            DrawSoftGlob(
                spriteBatch,
                center,
                MathHelper.Lerp(8f, 12f, easedProgress),
                PlayerGreen * (0.45f * fade));

            for (int i = 0; i < NpcSplashOrbCount; i++)
            {
                float angle = MathHelper.TwoPi * i / NpcSplashOrbCount - easedProgress * 0.25f;
                Vector2 offset = new Vector2(
                    (float)System.Math.Cos(angle) * ringRadius,
                    (float)System.Math.Sin(angle) * ringRadius * 0.42f);
                DrawSoftGlob(
                    spriteBatch,
                    center + offset,
                    MathHelper.Lerp(5f, 3f, easedProgress),
                    PlayerGreen * (0.32f * fade));
            }

            DrawSoftGlobRing(
                spriteBatch,
                center,
                MathHelper.Lerp(12f, 48f, easedProgress),
                MathHelper.Lerp(5f, 18f, easedProgress),
                -easedProgress * 0.18f,
                MathHelper.Lerp(6f, 4f, easedProgress),
                NpcSplashOrbCount,
                PlayerGreen * (0.22f * fade));
            DrawSoftGlobRing(
                spriteBatch,
                center,
                MathHelper.Lerp(7f, 36f, easedProgress),
                MathHelper.Lerp(3f, 12f, easedProgress),
                MathHelper.PiOver4 - easedProgress * 0.18f,
                MathHelper.Lerp(5f, 3f, easedProgress),
                NpcSplashOrbCount,
                PlayerGreen * (0.16f * fade));
        }

        private static bool IsVisibleTarget(Vector2 center, bool active)
        {
            return !Main.dedServ
                && active
                && Main.LocalPlayer != null
                && Main.LocalPlayer.active
                && Vector2.DistanceSquared(center, Main.LocalPlayer.Center) <= VisualRange * VisualRange;
        }

        private static bool HasActiveLifeDew(Player player)
        {
            return HasActiveLifeDew(player.buffType, player.buffTime);
        }

        private static bool HasActiveLifeDew(NPC npc)
        {
            return HasActiveLifeDew(npc.buffType, npc.buffTime);
        }

        private static bool HasActiveLifeDew(int[] buffTypes, int[] buffTimes)
        {
            for (int i = 0; i < buffTypes.Length; i++)
            {
                if (buffTimes[i] > 0 && LifeDewBuff.GetPriorityFromBuffType(buffTypes[i]) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static float GetFadeAlpha(int entityId, int intervalTicks, int durationTicks)
        {
            int phase = (int)((Main.GameUpdateCount + (ulong)(entityId * 17)) % (ulong)intervalTicks);
            if (phase >= durationTicks)
            {
                return 0f;
            }

            float progress = phase / (float)durationTicks;
            return progress < 0.5f
                ? SmoothStep(progress * 2f)
                : 1f - SmoothStep((progress - 0.5f) * 2f);
        }

        private static bool TryGetSplashProgress(int entityId, out float progress)
        {
            int phase = (int)((Main.GameUpdateCount + (ulong)(entityId * 31)) % SplashIntervalTicks);
            int totalDuration = SplashDropTicks + SplashDurationTicks;
            if (phase >= totalDuration)
            {
                progress = 0f;
                return false;
            }

            progress = phase / (float)SplashDropTicks;
            return true;
        }

        private static bool IsNpcSplashAnimationSelected(int npcWhoAmI)
        {
            if (npcWhoAmI < 0 || npcWhoAmI >= Main.maxNPCs)
            {
                return false;
            }

            EnsureNpcSplashAnimationSelection();
            return _npcSplashAnimationSlots != null
                && npcWhoAmI < _npcSplashAnimationSlots.Length
                && _npcSplashAnimationSlots[npcWhoAmI];
        }

        private static void EnsureNpcSplashAnimationSelection()
        {
            ulong currentTick = Main.GameUpdateCount;
            if (_npcSplashSelectionTick == currentTick)
            {
                return;
            }

            _npcSplashSelectionTick = currentTick;
            int npcCount = Main.npc?.Length ?? 0;
            if (_npcSplashAnimationSlots == null || _npcSplashAnimationSlots.Length != npcCount)
            {
                _npcSplashAnimationSlots = new bool[npcCount];
            }
            else
            {
                System.Array.Clear(_npcSplashAnimationSlots, 0, _npcSplashAnimationSlots.Length);
            }

            if (npcCount == 0)
            {
                return;
            }

            int selectedCount = 0;
            int startIndex = (int)(currentTick % (ulong)npcCount);
            for (int offset = 0; offset < npcCount && selectedCount < MaxConcurrentNpcSplashAnimations; offset++)
            {
                int index = (startIndex + offset) % npcCount;
                NPC npc = Main.npc[index];
                if (!IsVisibleTarget(npc.Center, npc.active)
                    || !HasActiveLifeDew(npc)
                    || !TryGetSplashProgress(npc.whoAmI, out _))
                {
                    continue;
                }

                _npcSplashAnimationSlots[index] = true;
                selectedCount++;
            }
        }

        private static float SmoothStep(float value)
        {
            value = MathHelper.Clamp(value, 0f, 1f);
            return value * value * (3f - 2f * value);
        }

        internal static void Unload()
        {
            Texture2D old = _playerGlowTexture;
            _playerGlowTexture = null;
            if (old != null) Main.QueueMainThreadAction(old.Dispose);
            _playerGlowTextureCreationFailed = false;
            _npcSplashAnimationSlots = null;
            _npcSplashSelectionTick = ulong.MaxValue;
        }

        private static bool TryGetPlayerGlowTexture(out Texture2D texture)
        {
            texture = _playerGlowTexture;
            if (Main.dedServ)
            {
                return false;
            }

            if (texture?.IsDisposed == true)
            {
                _playerGlowTexture = null;
                _playerGlowTextureCreationFailed = false;
            }

            if (_playerGlowTexture == null && !_playerGlowTextureCreationFailed)
            {
                _playerGlowTexture = CreatePlayerGlowTexture();
                _playerGlowTextureCreationFailed = _playerGlowTexture == null;
            }

            texture = _playerGlowTexture;
            return texture != null;
        }

        private static Texture2D CreatePlayerGlowTexture()
        {
            try
            {
                Color[] pixels = new Color[PlayerGlowTextureSize * PlayerGlowTextureSize];
                float center = (PlayerGlowTextureSize - 1) * 0.5f;

                for (int y = 0; y < PlayerGlowTextureSize; y++)
                {
                    for (int x = 0; x < PlayerGlowTextureSize; x++)
                    {
                        float normalizedX = (x - center) / center;
                        float normalizedY = (y - center) / center;
                        float distance = (float)System.Math.Sqrt(
                            normalizedX * normalizedX + normalizedY * normalizedY);
                        float alpha = 1f - SmoothStep(MathHelper.Clamp(distance, 0f, 1f));
                        alpha *= 0.88f + 0.12f * alpha;
                        pixels[y * PlayerGlowTextureSize + x] = Color.White * alpha;
                    }
                }

                Texture2D texture = new Texture2D(
                    Main.graphics.GraphicsDevice,
                    PlayerGlowTextureSize,
                    PlayerGlowTextureSize);
                texture.SetData(pixels);
                return texture;
            }
            catch
            {
                return null;
            }
        }

        private static void AddPlayerGlowSoftGlob(
            System.Collections.Generic.List<DrawData> drawData,
            Vector2 position,
            float radius,
            Color color)
        {
            if (color.A <= 1 || radius < 1f || !TryGetPlayerGlowTexture(out Texture2D texture))
            {
                return;
            }

            int diameter = System.Math.Max(1, (int)System.Math.Ceiling(radius * 2f));
            drawData.Add(new DrawData(
                texture,
                new Rectangle(
                    (int)position.X - diameter / 2,
                    (int)position.Y - diameter / 2,
                    diameter,
                    diameter),
                new Rectangle(0, 0, PlayerGlowTextureSize, PlayerGlowTextureSize),
                color));
        }

        private static void DrawPlayerGlowSoftGlob(
            SpriteBatch spriteBatch,
            Vector2 position,
            float radius,
            Color color)
        {
            if (color.A <= 1 || radius < 1f || !TryGetPlayerGlowTexture(out Texture2D texture))
            {
                return;
            }

            int diameter = System.Math.Max(1, (int)System.Math.Ceiling(radius * 2f));
            spriteBatch.Draw(
                texture,
                new Rectangle(
                    (int)position.X - diameter / 2,
                    (int)position.Y - diameter / 2,
                    diameter,
                    diameter),
                new Rectangle(0, 0, PlayerGlowTextureSize, PlayerGlowTextureSize),
                color);
        }

        private static void AddSoftGlob(
            System.Collections.Generic.List<DrawData> drawData,
            Vector2 position,
            float radius,
            Color color)
        {
            if (color.A <= 1 || radius < 1f)
            {
                return;
            }

            int frameRadius = (int)MathHelper.Clamp(radius, 1f, 32f);
            if (!RovaVisualAssets.TryGetSoftGlobFrame(frameRadius, out Texture2D atlas, out Rectangle source))
            {
                return;
            }

            const int atlasCenter = 32;
            drawData.Add(new DrawData(
                atlas,
                new Vector2((int)position.X - atlasCenter, (int)position.Y - atlasCenter),
                source,
                color));
        }

        private static void DrawSoftGlob(
            SpriteBatch spriteBatch,
            Vector2 position,
            float radius,
            Color color)
        {
            if (color.A <= 1 || radius < 1f)
            {
                return;
            }

            int frameRadius = (int)MathHelper.Clamp(radius, 1f, 32f);
            if (!RovaVisualAssets.TryGetSoftGlobFrame(frameRadius, out Texture2D atlas, out Rectangle source))
            {
                return;
            }

            const int atlasCenter = 32;
            spriteBatch.Draw(
                atlas,
                new Vector2((int)position.X - atlasCenter, (int)position.Y - atlasCenter),
                source,
                color);
        }

        private static void AddSoftGlobRing(
            System.Collections.Generic.List<DrawData> drawData,
            Vector2 center,
            float radiusX,
            float radiusY,
            float rotation,
            float globRadius,
            Color color)
        {
            if (color.A <= 1 || globRadius < 1f)
            {
                return;
            }

            const int globCount = 8;
            for (int i = 0; i < globCount; i++)
            {
                float angle = MathHelper.TwoPi * i / globCount + rotation;
                Vector2 radial = angle.ToRotationVector2();
                Vector2 position = center + new Vector2(radial.X * radiusX, radial.Y * radiusY);
                AddSoftGlob(drawData, position, globRadius, color);
            }
        }

        private static void DrawSoftGlobRing(
            SpriteBatch spriteBatch,
            Vector2 center,
            float radiusX,
            float radiusY,
            float rotation,
            float globRadius,
            int globCount,
            Color color)
        {
            for (int i = 0; i < globCount; i++)
            {
                float angle = MathHelper.TwoPi * i / globCount + rotation;
                Vector2 radial = angle.ToRotationVector2();
                Vector2 position = center + new Vector2(radial.X * radiusX, radial.Y * radiusY);
                DrawSoftGlob(spriteBatch, position, globRadius, color);
            }
        }
    }

    public sealed class LifeDewPlayerGlowLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition()
        {
            return new AfterParent(PlayerDrawLayers.HeldItem);
        }

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            return LifeDewVisuals.ShouldDrawPlayerGlow(drawInfo);
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            LifeDewVisuals.DrawPlayerGlow(ref drawInfo);
        }
    }

    public sealed class LifeDewPlayerSplashLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition()
        {
            return new AfterParent(PlayerDrawLayers.HeldItem);
        }

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            return LifeDewVisuals.ShouldDrawPlayerSplash(drawInfo);
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            LifeDewVisuals.DrawPlayerSplash(ref drawInfo);
        }
    }

    public sealed class LifeDewVisualPlayer : ModPlayer
    {
        public override void PostUpdate()
        {
            LifeDewVisuals.AddPlayerWorldLight(Player);
        }
    }

    public sealed class LifeDewVisualSystem : ModSystem
    {
        public override void Unload()
        {
            LifeDewVisuals.Unload();
        }
    }

    public sealed class LifeDewVisualGlobalNPC : GlobalNPC
    {
        public override void PostAI(NPC npc)
        {
            LifeDewVisuals.AddNPCWorldLight(npc);
        }

        public override void PostDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            LifeDewVisuals.DrawNPC(npc, spriteBatch, screenPos);
        }
    }
}
