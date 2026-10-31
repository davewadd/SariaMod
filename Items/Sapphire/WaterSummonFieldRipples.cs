using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterSummonFieldRipples
    {
        internal const int Capacity = 8;
        internal const int Lifetime = 48;
        internal readonly Vector4[] Waves = new Vector4[Capacity];
        private readonly Dictionary<int, Sample> previous = new();
        private readonly List<int> stale = new();
        private readonly List<WaterBallSplashDropletVisual> splashes = new();
        private int tick;
        private int nextWave;

        private struct Sample
        {
            internal Terraria.Entity Entity;
            internal Vector2 Center;
            internal int Tick;
        }

        internal void Update(Projectile field, bool formed)
        {
            for (int i = splashes.Count - 1; i >= 0; i--)
            {
                splashes[i].Update();
                if (!splashes[i].Active) splashes.RemoveAt(i);
            }
            for (int i = 0; i < Waves.Length; i++)
            {
                if (Waves[i].Z == 0f) continue;
                Waves[i].W++;
                if (Waves[i].W >= Lifetime) Waves[i] = Vector4.Zero;
            }
            if (!formed)
            {
                previous.Clear();
                return;
            }

            tick++;
            float radius = WaterBall.HitboxRadius * field.scale;
            for (int i = 0; i < Main.maxPlayers; i++)
                if (Main.player[i].active && !Main.player[i].dead)
                    Track(i, Main.player[i], field, radius);
            for (int i = 0; i < Main.maxNPCs; i++)
                if (Main.npc[i].active)
                    Track(Main.maxPlayers + i, Main.npc[i], field, radius);
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile other = Main.projectile[i];
                if (other.active && other != field && other.alpha < 255
                    && !WaterBall.ShouldIgnoreProjectileForWaterInteraction(other))
                    Track(Main.maxPlayers + Main.maxNPCs + i, other, field, radius);
            }
            stale.Clear();
            foreach (var pair in previous)
                if (pair.Value.Tick != tick) stale.Add(pair.Key);
            foreach (int key in stale) previous.Remove(key);
        }

        internal void DrawSplashes(Color lightColor)
        {
            foreach (WaterBallSplashDropletVisual splash in splashes)
                splash.Draw(lightColor, 1f, Color.White);
        }

        internal void AddBeamImpact(Projectile field, Vector2 position, float strength)
        {
            Vector2 offset = position - field.Center;
            Waves[nextWave] = new Vector4(MathF.Atan2(offset.Y, offset.X), 28f, -2.5f * strength, 0f);
            nextWave = (nextWave + 1) % Capacity;
            WaterSummonWaterRipples.QueueRipple(position, offset.SafeNormalize(-Vector2.UnitY), 28f, strength * 0.6f);
            if (splashes.Count < 32 && strength > 0.2f)
                splashes.Add(WaterBallSplashDropletVisual.CreateForSurface(position, offset.SafeNormalize(-Vector2.UnitY), 0));
        }

        private void Track(int key, Terraria.Entity entity, Projectile field, float radius)
        {
            Vector2 position = entity.Center;
            if (previous.TryGetValue(key, out Sample sample) && ReferenceEquals(sample.Entity, entity))
            {
                Vector2 from = sample.Center - field.Center;
                Vector2 movement = position - sample.Center;
                float lengthSquared = movement.LengthSquared();
                if (lengthSquared > 0.01f)
                {
                    float b = Vector2.Dot(from, movement);
                    float c = from.LengthSquared() - radius * radius;
                    float discriminant = b * b - lengthSquared * c;
                    if (discriminant >= 0f)
                    {
                        float root = MathF.Sqrt(discriminant);
                        float enter = (-b - root) / lengthSquared;
                        float leave = (-b + root) / lengthSquared;
                        if (enter > 0f && enter <= 1f)
                            AddCrossing(field, from + movement * enter, entity.Size, MathF.Sqrt(lengthSquared));
                        if (leave > 0f && leave <= 1f && leave - enter > 0.001f)
                            AddCrossing(field, from + movement * leave, entity.Size, MathF.Sqrt(lengthSquared));
                    }
                }
            }
            previous[key] = new Sample { Entity = entity, Center = position, Tick = tick };
        }

        private void AddCrossing(Projectile field, Vector2 offset, Vector2 size, float speed)
        {
            float footprint = MathF.Max(size.X, size.Y);
            float width = MathHelper.Clamp(footprint * 0.65f + 8f, 12f, 96f);
            float amplitude = MathHelper.Clamp(0.7f + footprint * 0.035f + speed * 0.07f, 1f, 4.5f);
            Waves[nextWave] = new Vector4(MathF.Atan2(offset.Y, offset.X), width, amplitude, 0f);
            nextWave = (nextWave + 1) % Capacity;
            Vector2 normal = Vector2.Normalize(offset);
            WaterSummonWaterRipples.QueueRipple(field.Center + offset, normal, width, amplitude * 0.18f);
            int count = (int)MathHelper.Clamp(footprint / 20f + 1f, 2f, 5f);
            for (int i = 0; i < count && splashes.Count < 32; i++)
                splashes.Add(WaterBallSplashDropletVisual.CreateForSurface(field.Center + offset, normal, i));
            WaterSummonDiagnostics.RecordSurfaceCrossing(field, field.Center + offset, width, amplitude, count);
        }
    }
}
