using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.IO;
using SariaMod.Dusts;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public class PsychicJumpPlatformProjectile : ModProjectile
    {
        public const float BackHalf = 0f;
        public const float FrontHalf = 1f;
        public const int PlaySoundFlag = 1;
        public const int DrawAroundProjectileFlag = 2;
        public const int FlatSupportFlag = 4;

        private const int Lifetime = 28;
        private const int FlatLifetime = 38;
        private const int HalfRingSegments = 18;
        private readonly PsychicRingShapeDust.Handle[] ringDust = new PsychicRingShapeDust.Handle[3];
        private PsychicJumpPlatformProjectile ringSource;
        private int backIdentity = -1;
        private ulong nextPairLookup;

        public override void SendExtraAI(BinaryWriter writer) => writer.Write(backIdentity);
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            backIdentity = reader.ReadInt32();
            ringSource = null;
            nextPairLookup = 0;
        }

        private void ResolveRingSource()
        {
            if (!IsFrontHalf) { ringSource = this; return; }
            if (ringSource != null && ringSource.Projectile.active && ringSource.Projectile.identity == backIdentity) return;
            ringSource = null;
            if (backIdentity < 0 || Main.GameUpdateCount < nextPairLookup) return;
            nextPairLookup = Main.GameUpdateCount + 4;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile other = Main.projectile[i];
                if (other.active && other.owner == Projectile.owner && other.identity == backIdentity
                    && other.ModProjectile is PsychicJumpPlatformProjectile back && !back.IsFrontHalf)
                { ringSource = back; break; }
            }
        }

        public override void Kill(int timeLeft)
        {
            if (!IsFrontHalf)
                for (int i = 0; i < ringDust.Length; i++) PsychicRingShapeDust.Release(ref ringDust[i]);
        }

        private bool IsFrontHalf => Projectile.ai[0] == FrontHalf;
        private float GravityDirection => Projectile.ai[1] < 0f ? -1f : 1f;
        private int EffectFlags => Math.Max(0, (int)Math.Abs(Projectile.ai[1]) - 1);
        private bool ShouldPlaySound => (EffectFlags & PlaySoundFlag) != 0;
        private bool DrawAroundProjectile => (EffectFlags & DrawAroundProjectileFlag) != 0;
        private bool IsFlatSupport => (EffectFlags & FlatSupportFlag) != 0;
        private int EffectLifetime => IsFlatSupport ? FlatLifetime : Lifetime;

        public override string Texture => "SariaMod/Items/Strange/Ztarget2";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Psychic Jump Platform");
        }

        public override void SetDefaults()
        {
            Projectile.width = 2;
            Projectile.height = 2;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = Lifetime;
            Projectile.hide = true;
        }

        public override bool? CanDamage() => false;
        public override bool? CanCutTiles() => false;

        public static void SpawnPair(
            IEntitySource source,
            Vector2 position,
            int owner,
            float gravityDirection,
            int effectFlags)
        {
            int rear = SpawnHalf(source, position, owner, gravityDirection, BackHalf, effectFlags);
            int front = SpawnHalf(source, position, owner, gravityDirection, FrontHalf, effectFlags);
            if ((uint)rear < Main.maxProjectiles && (uint)front < Main.maxProjectiles
                && Main.projectile[rear].ModProjectile is PsychicJumpPlatformProjectile back
                && Main.projectile[front].ModProjectile is PsychicJumpPlatformProjectile forward)
            {
                back.ringSource = back;
                forward.ringSource = back;
                forward.backIdentity = back.Projectile.identity;
                forward.Projectile.netUpdate = true;
            }
        }

        private static int SpawnHalf(
            IEntitySource source,
            Vector2 position,
            int owner,
            float gravityDirection,
            float half,
            int effectFlags)
        {
            float encodedOptions = (effectFlags + 1) * (gravityDirection < 0f ? -1f : 1f);
            return Terraria.Projectile.NewProjectile(
                source,
                position,
                Vector2.Zero,
                ModContent.ProjectileType<PsychicJumpPlatformProjectile>(),
                0,
                0f,
                owner,
                half,
                encodedOptions);
        }

        public override void AI()
        {
            Projectile.velocity = Vector2.Zero;
            if (Projectile.localAI[0] == 0f && IsFlatSupport)
                Projectile.timeLeft = FlatLifetime;

            if (IsFrontHalf && ShouldPlaySound && Projectile.localAI[0] == 0f && !Main.dedServ)
            {
                SoundEngine.PlaySound(
                    SoundID.Item4 with
                    {
                        Volume = 0.32f,
                        Pitch = 0.55f,
                        PitchVariance = 0.1f,
                        MaxInstances = 3
                    },
                    Projectile.Center);
            }

            Projectile.localAI[0]++;
            if (!Main.dedServ)
            {
                ResolveRingSource();
                if (!IsFrontHalf)
                    for (int i = 0; i < ringDust.Length; i++)
                    {
                        RingSettings(i, out float delay, out float scale);
                        if (TryGetRingState(delay, scale, out Vector2 offset, out _, out _, out _))
                            PsychicRingShapeDust.Touch(ref ringDust[i], Projectile, Projectile.Center + offset);
                        else PsychicRingShapeDust.Release(ref ringDust[i]);
                    }
            }
            if (IsFrontHalf && TryGetRingState(0f, 1f, out Vector2 centerOffset, out float radiusX, out _, out float opacity))
            {
                Vector2 ringCenter = Projectile.Center + centerOffset;
                float lightIntensity = DrawAroundProjectile ? 1.15f : 0.85f;
                Vector3 light = Color.HotPink.ToVector3() * (lightIntensity * opacity);
                Lighting.AddLight(ringCenter, light);
                Lighting.AddLight(ringCenter + Vector2.UnitX * radiusX * 0.65f, light * 0.5f);
                Lighting.AddLight(ringCenter - Vector2.UnitX * radiusX * 0.65f, light * 0.5f);
            }
        }

        public override void DrawBehind(
            int index,
            List<int> behindNPCsAndTiles,
            List<int> behindNPCs,
            List<int> behindProjectiles,
            List<int> overPlayers,
            List<int> overWiresUI)
        {
            if (IsFrontHalf)
            {
                if (DrawAroundProjectile)
                {
                    overWiresUI.Add(index);
                }
                else
                {
                    overPlayers.Add(index);
                }
            }
            else
            {
                behindProjectiles.Add(index);
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (ringSource == null || !ringSource.Projectile.active) return false;
            for (int i = 0; i < ringDust.Length; i++)
            {
                if (!ringSource.ringDust[i].Active) continue;
                RingSettings(i, out float delay, out float scale);
                if (!ringSource.TryGetRingState(delay, scale, out Vector2 offset, out float x, out float y, out float opacity)) continue;
                if (IsFlatSupport) y *= 1.45f;
                Vector2 center = ringSource.Projectile.Center + offset - Main.screenPosition + new Vector2(0f, Projectile.gfxOffY);
                PsychicSpriteBatch.DrawFootDustHalf(Main.spriteBatch, center, new Vector2(x, y),
                    ringSource.Projectile.localAI[0] * .12f + i, .8f, opacity * .64f, IsFrontHalf);
            }
            return false;
        }

        private static void RingSettings(int index, out float delay, out float scale)
        {
            delay = index == 0 ? 0f : index == 1 ? .12f : .25f;
            scale = index == 0 ? 1f : index == 1 ? .65f : .42f;
        }

        private bool TryGetRingState(
            float delay,
            float scale,
            out Vector2 centerOffset,
            out float radiusX,
            out float radiusY,
            out float opacity)
        {
            // Flat rings can draw before their first AI tick, while timeLeft
            // still has the ordinary 28-tick default. Using that against their
            // 38-tick lifetime made them appear expanded, then snap inward when
            // AI set the longer lifetime. Their existing age counter starts at
            // zero on every peer and never rewinds. Keep ordinary rings intact.
            float age = IsFlatSupport ? Projectile.localAI[0] : EffectLifetime - Projectile.timeLeft;
            float totalProgress = MathHelper.Clamp(age / EffectLifetime, 0f, 1f);
            if (totalProgress < delay)
            {
                centerOffset = Vector2.Zero;
                radiusX = 0f;
                radiusY = 0f;
                opacity = 0f;
                return false;
            }

            float progress = MathHelper.Clamp((totalProgress - delay) / (1f - delay), 0f, 1f);
            float easedProgress = 1f - (float)Math.Pow(1f - progress, IsFlatSupport ? 2f : 3f);
            radiusX = MathHelper.Lerp(5f, 42f, easedProgress) * scale;
            radiusY = MathHelper.Lerp(2f, 8f, easedProgress) * MathHelper.Lerp(0.8f, 1f, scale);
            if (IsFlatSupport)
                radiusY = radiusX * 0.09f;
            float travelDistance = DrawAroundProjectile
                ? 18f + 6f * (1f - scale)
                : 30f + 10f * (1f - scale);
            if (IsFlatSupport)
                travelDistance = 4f + 2f * (1f - scale);
            centerOffset = Vector2.UnitY * GravityDirection * MathHelper.Lerp(0f, travelDistance, easedProgress);

            float fadeIn = MathHelper.Clamp(progress / 0.1f, 0f, 1f);
            float fadeOut = 1f - MathHelper.SmoothStep(0.42f, 1f, progress);
            opacity = fadeIn * fadeOut * MathHelper.Lerp(0.58f, 1f, scale);
            return opacity > 0f;
        }

        private void DrawEllipseHalf(
            Texture2D pixel,
            Vector2 center,
            float radiusX,
            float radiusY,
            Color color,
            float width)
        {
            float startAngle = IsFrontHalf ? 0f : MathHelper.Pi;
            Vector2 previous = center + new Vector2(
                (float)Math.Cos(startAngle) * radiusX,
                (float)Math.Sin(startAngle) * radiusY);

            for (int i = 1; i <= HalfRingSegments; i++)
            {
                float angle = startAngle + MathHelper.Pi * i / HalfRingSegments;
                Vector2 next = center + new Vector2(
                    (float)Math.Cos(angle) * radiusX,
                    (float)Math.Sin(angle) * radiusY);
                DrawLine(pixel, previous, next, color, width);
                previous = next;
            }
        }

        private static void DrawLine(
            Texture2D pixel,
            Vector2 start,
            Vector2 end,
            Color color,
            float width)
        {
            Vector2 difference = end - start;
            float length = difference.Length();
            if (length <= 0.001f)
            {
                return;
            }

            Main.spriteBatch.Draw(
                pixel,
                (start + end) * 0.5f,
                new Rectangle(0, 0, 1, 1),
                color,
                difference.ToRotation(),
                new Vector2(0.5f, 0.5f),
                new Vector2(length, width),
                SpriteEffects.None,
                0f);
        }
    }
}
