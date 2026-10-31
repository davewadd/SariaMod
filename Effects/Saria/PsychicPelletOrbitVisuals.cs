using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Items.Strange
{
    internal sealed class PsychicPelletOrbitVisuals
    {
        private struct Triangle
        {
            internal bool Active;
            internal int Age, Plane;
            internal float Phase, Rotation, Size;
            internal Vector2 CenterOffset, CursorCenter;
            internal PsychicPelletGroup CursorGroup;
            internal bool Cursor;
            internal Color Color;
        }
        private readonly LocatorPellet[] pellets = new LocatorPellet[PsychicPelletGroup.MaximumPellets * 3];
        private readonly Triangle[] triangles = new Triangle[64];
        private readonly LocatorTrailRenderer.DepthTrailBatch trails = new();
        private int count;
        private ulong lastUpdate = ulong.MaxValue;
        private static readonly Rectangle DustFrame = new(670, 70, 8, 8);

        internal bool Register(LocatorPellet pellet)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(pellets[i], pellet)) return true;
                if (!pellets[i].Projectile.active || pellets[i].OrbitOwner == null) pellets[i] = pellets[--count];
            }
            if (count == pellets.Length) return false;
            pellets[count++] = pellet;
            return true;
        }

        internal void Update()
        {
            if (lastUpdate == Main.GameUpdateCount) return;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorOrbitUpdate);
            lastUpdate = Main.GameUpdateCount;
            for (int i = count - 1; i >= 0; i--)
                if (!pellets[i].Projectile.active || pellets[i].OrbitOwner == null) pellets[i] = pellets[--count];
            for (int i = 0; i < triangles.Length; i++)
            {
                ref Triangle particle = ref triangles[i];
                if (!particle.Active) continue;
                if (++particle.Age >= 41) { particle.Active = false; particle.CursorGroup = null; continue; }
                if (particle.CursorGroup?.Projectile is { active: true } anchor
                    && ReferenceEquals(anchor.ModProjectile, particle.CursorGroup)) particle.CursorCenter = anchor.Center;
                particle.Phase += LocatorPellet.OrbitStep * .65f;
                particle.Rotation += .7f / 60f;
            }
        }

        internal void Emit(Saria saria, LocatorPellet pellet)
        {
            for (int i = 0; i < triangles.Length; i++)
            {
                if (triangles[i].Active) continue;
                int color = Main.rand.Next(3);
                triangles[i] = new Triangle
                {
                    Active = true, Plane = pellet.OrbitPlane,
                    Phase = pellet.OrbitPhase - LocatorPellet.OrbitStep * 5.4f,
                    CenterOffset = pellet.OrbitCenter - saria.Projectile.Center,
                    Cursor = pellet.CursorOrbit, CursorCenter = pellet.OrbitCenter,
                    CursorGroup = pellet.CursorOrbit ? pellet.FindAssignedGroup() : null,
                    Rotation = Main.rand.NextFloat(MathHelper.TwoPi), Size = Main.rand.NextFloat(1.75f, 3.05f),
                    Color = color == 0 ? Color.LimeGreen : color == 1 ? Color.Cyan : new Color(200, 100, 255)
                };
                return;
            }
        }

        internal void Draw(Saria saria, bool front)
        {
            bool anyDust = false;
            foreach (Triangle particle in triangles) if (particle.Active) { anyDust = true; break; }
            if (count == 0 && !anyDust) return;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorOrbitDraw);
            var previous = new RovaCoreLayerWarp.BatchState(Main.spriteBatch);
            using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailFlush)) Main.spriteBatch.End();
            try
            {
                trails.Begin(previous.Transform);
                for (int i = 0; i < count; i++)
                {
                    LocatorPellet pellet = pellets[i];
                    if (!pellet.Projectile.active || !pellet.HasOrbitVisual || pellet.OrbitOwner != saria) continue;
                    LocatorTrailRenderer.DepthTrailCache cache = pellet.OrbitMesh;
                    cache.Prepare(pellet.Projectile, pellet.OrbitHistory, pellet.OrbitHistoryCount, pellet.OrbitTrailRevision);
                    trails.Add(cache, front);
                }
                trails.Flush();
            }
            finally
            {
                using (LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorTrailRestore)) previous.Restore(Main.spriteBatch);
            }
            for (int i = 0; i < count; i++)
            {
                LocatorPellet pellet = pellets[i];
                if (pellet.Projectile.active && pellet.HasOrbitVisual && pellet.OrbitOwner == saria
                    && (pellet.OrbitDepth >= 0f) == front) pellet.DrawOrbitHead();
            }
            if (!anyDust) return;
            Texture2D texture = TextureAssets.Dust.Value;
            foreach (Triangle particle in triangles)
            {
                if (!particle.Active) continue;
                Vector2 center = particle.Cursor ? particle.CursorCenter : saria.Projectile.Center + particle.CenterOffset;
                Vector3 pose = LocatorPellet.OrbitPosition(center, particle.Plane, particle.Phase);
                if ((pose.Z >= 0f) != front) continue;
                float age = particle.Age / 60f;
                Vector2 position = new(pose.X, pose.Y);
                position += (position - center).SafeNormalize(Vector2.UnitX) * (3f + age * 6f);
                float opacity = Math.Min(1f, age / .06f) * MathF.Pow(1f - particle.Age / 41f, 1.3f);
                Color color = particle.Color * opacity; color.A = 0;
                Vector2 a = position + particle.Rotation.ToRotationVector2() * particle.Size;
                for (int edge = 0; edge < 3; edge++)
                {
                    Vector2 b = position + (particle.Rotation + (edge + 1) * MathHelper.TwoPi / 3f).ToRotationVector2() * particle.Size;
                    for (int dot = 0; dot < 3; dot++)
                        Main.spriteBatch.Draw(texture, Vector2.Lerp(a, b, dot / 3f) - Main.screenPosition,
                            DustFrame, color, 0f, new Vector2(4f), .8f, SpriteEffects.None, 0f);
                    a = b;
                }
            }
        }
    }

    public partial class Saria
    {
        private PsychicPelletOrbitVisuals psychicPelletOrbitVisuals;
        internal bool RegisterPsychicOrbit(LocatorPellet pellet)
            => (psychicPelletOrbitVisuals ??= new()).Register(pellet);
        internal void EmitPsychicOrbitDust(LocatorPellet pellet) => psychicPelletOrbitVisuals?.Emit(this, pellet);
        private void UpdatePsychicPelletOrbitVisuals() => psychicPelletOrbitVisuals?.Update();
        private void DrawPsychicPelletOrbits(bool front) => psychicPelletOrbitVisuals?.Draw(this, front);
        internal void DrawPsychicCursorOrbitIfOffscreen()
        {
            if (psychicPelletOrbitVisuals == null) return;
            // Match Main.DrawProj's camera test so exactly one of Saria or the
            // cursor group owns the draw, including when the camera is zoomed.
            int fluff = ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type];
            Vector2 position = Main.Camera.ScaledPosition, size = Main.Camera.ScaledSize;
            var view = new Rectangle((int)position.X - fluff, (int)position.Y - fluff,
                (int)size.X + fluff * 2, (int)size.Y + fluff * 2);
            if (view.Intersects(Projectile.Hitbox)) return;
            DrawPsychicPelletOrbits(false);
            DrawPsychicPelletOrbits(true);
        }
    }
}
