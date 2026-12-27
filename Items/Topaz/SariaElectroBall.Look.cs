using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;

namespace SariaMod.Items.Topaz
{
    // Everything here only shows, so every machine makes its own. All of it stays out of solid tiles.
    public partial class SariaElectroBall
    {
        // The ball: a closed ring, layers inside it that cover the player and Saria, and bolts across.
        private const int RingPoints = 26;
        private const int RingTicks = 3;
        private const int RingLifetimeTicks = 8;
        private const float RingThickness = 0.3f;
        private const float InnerThickness = 0.2f;
        private const int InnerLifetimeTicks = 6;
        private static readonly (float size, int pieces)[] InnerLayers = { (0.82f, 5), (0.6f, 4), (0.36f, 3) };
        private const float CrossingThickness = 0.18f;
        private const int CrossingCount = 2;
        // Its inertia follows its speed this quickly and pulls the rear back by this many ticks of it.
        private const float InertiaPull = 0.16f;
        private const float InertiaBend = 0.85f;

        private const int EchoTicks = 2;
        private const int EchoLifetimeTicks = 14;
        private const float EchoThickness = 0.2f;
        private const int TileBoltLifetimeTicks = 8;
        private const int TurnSparks = 22;
        private const int TurnBolts = 4;
        private const float TurnBoltReach = 70f;
        private const int CrashDust = 60;
        private const int TileGap = 4;

        // When it comes apart, its layers fly outward at their own speeds and slow down, like the smoke of an eruption.
        private const int BreakTicks = 44;
        private static readonly (float size, int pieces, float speed)[] BreakLayers = { (1.05f, 13, 7f), (0.85f, 11, 5f), (0.65f, 8, 3.2f), (0.45f, 6, 1.8f), (0.25f, 3, 0.8f) };
        private const float BreakDrag = 0.92f;
        private const float BreakDrift = 0.35f;
        private const float BreakThickness = 0.4f;
        private const int BreakSparks = 30;

        // A crackle while it travels, much quieter than the thunder of the launch and the crash. Cut from StaticFast without its silent ends.
        private const float TravelVolume = 0.7f;
        private readonly FadingSoundPlayer travelSound = new FadingSoundPlayer(fadeSpeed: 0.1f, fadeOutSpeed: 0.05f) { TargetVolume = TravelVolume };
        private bool IsTravelling => Phase is DashPhase.Dashing or DashPhase.Gliding;

        // Points relative to the ball, which moves on while they are visible.
        private readonly List<(SariaLightningArc arc, float start)> ballArcs = new List<(SariaLightningArc, float)>();
        // Bolts, echoes and the crash stay where they appeared.
        private List<(SariaLightningArc arc, float start)> worldArcs = new List<(SariaLightningArc, float)>();
        // The pieces of a ball that comes apart, relative to its middle.
        private readonly List<(SariaLightningArc arc, Vector2 travel)> fragments = new List<(SariaLightningArc, Vector2)>();
        private DashDirection shownDirection;
        private Vector2 inertia;

        private void UpdateLook()
        {
            RemoveFaded(ballArcs);
            RemoveFaded(worldArcs);
            SariaElectricColors colors = SariaElectricity.GetColors(Owner);
            switch (Phase)
            {
                case DashPhase.None:
                    UpdateBreakLook(colors);
                    break;
                case DashPhase.Crashed:
                    UpdateCrashLook(colors);
                    break;
                default:
                    UpdateBallLook(colors);
                    break;
            }
        }

        private void RemoveFaded(List<(SariaLightningArc arc, float start)> arcs)
            => arcs.RemoveAll(shown => shown.arc.IsOver(Age - shown.start));

        private void UpdateBallLook(SariaElectricColors colors)
        {
            if (Age == 1f) SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning"), Projectile.Center);
            if (shownDirection != Direction && shownDirection != DashDirection.None) ShowTurn(SariaElectricDashInput.VectorOf(shownDirection), colors);
            shownDirection = Direction;
            travelSound.SetSpatialSource(Projectile.Center);
            if (!travelSound.IsPlaying) travelSound.PlayManaged("SariaMod/Sounds/ElectricDashLoop",() => IsAlive && IsTravelling);
            inertia = Vector2.Lerp(inertia, Heading * Owner.GetModPlayer<SariaElectricDashPlayer>().Speed, InertiaPull);
            Lighting.AddLight(Projectile.Center, colors.Color.ToVector3());
            if (Age % RingTicks == 1f) AddBallArcs();
            if (Age % EchoTicks == 0f) worldArcs.Add((Place(Ring(EchoThickness, EchoLifetimeTicks), Vector2.Zero), Age - 1f));
            // Trailing: mostly to the back and the sides.
            if (Age % 2f == 0f) TryBoltToTile((-Heading).RotatedByRandom(MathHelper.ToRadians(110f)));
            Vector2 edge = Fit(Bend(Main.rand.NextVector2CircularEdge(Radius, Radius)));
            SariaElectricity.ThrowSpark(edge, colors.Spark, (edge - Projectile.Center).RotatedBy(MathHelper.PiOver2) * 0.05f);
        }

        private void AddBallArcs()
        {
            ballArcs.Add((Ring(RingThickness, RingLifetimeTicks), Age - 1f));
            foreach ((float size, int pieces) in InnerLayers)
            foreach (Vector2[] piece in SariaElectricShell.Layer(Radius * size, pieces, Main.rand))
                ballArcs.Add((new SariaLightningArc(piece, InnerThickness, 0f, 1, InnerLifetimeTicks), Age - 1f));
            for (int i = 0; i < CrossingCount; i++) ballArcs.Add((Crossing(), Age - 1f));
        }

        // Sparks fly on in the direction the ball was going until now.
        private void ShowTurn(Vector2 before, SariaElectricColors colors)
        {
            for (int i = 0; i < TurnSparks; i++)
            {
                Vector2 onward = before.RotatedByRandom(0.8f);
                SariaElectricity.ThrowSpark(Fit(onward * Radius), colors.Spark, onward * Main.rand.NextFloat(1.5f, 6f));
            }
            for (int i = 0; i < TurnBolts; i++)
            {
                Vector2 onward = before.RotatedByRandom(0.9f), from = Fit(onward * Radius * 0.9f);
                Vector2 to = SariaLightningPlanner.FarthestClear(from, from + onward * Main.rand.NextFloat(0.5f, 1f) * TurnBoltReach, TileGap);
                if (to != from) AddWorldBolt(from, to);
            }
        }

        // The crash and the end start to count from 0 again. What the ball left behind goes on fading.
        private void KeepEchoes()
        {
            ballArcs.Clear();
            worldArcs = worldArcs.ConvertAll(shown => (shown.arc, shown.start - Age));
        }

        private void UpdateCrashLook(SariaElectricColors colors)
        {
            if (Age == 1f)
            {
                worldArcs.Add((strike, 0f));
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning"), Projectile.Center);
            }
            if (Age <= SariaCrashLightning.LifetimeTicks) Lighting.AddLight(Projectile.Center, colors.Color.ToVector3() * 2f);
            if (Age != SariaCrashLightning.StrikeRunTicks) return;

            foreach (SariaLightningArc flash in SariaCrashLightning.Flashes(Projectile.Center, Main.rand)) worldArcs.Add((flash, 0f));
            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning2"), Projectile.Center);
            for (int i = 0; i < CrashDust; i++) SariaElectricity.ThrowBurst(Projectile.Center, colors.Burst, Main.rand.NextVector2CircularEdge(7f, 7f));
        }

        private void UpdateBreakLook(SariaElectricColors colors)
        {
            Lighting.AddLight(Projectile.Center, colors.Color.ToVector3() * Math.Max(0f, 1f - Age / BreakTicks));
            if (Age != 1f) return;

            Vector2 drift = inertia * BreakDrift;
            foreach ((float size, int pieces, float speed) in BreakLayers)
            foreach (Vector2[] piece in SariaElectricShell.Layer(Radius * size, pieces, Main.rand))
            {
                Vector2 outward = piece[piece.Length / 2].SafeNormalize(Vector2.UnitY);
                var arc = new SariaLightningArc(Array.ConvertAll(piece, Bend), BreakThickness, 0f, 1, Main.rand.Next(BreakTicks * 2 / 3, BreakTicks));
                fragments.Add((arc, outward * speed * Main.rand.NextFloat(0.85f, 1.15f) + drift));
            }
            for (int i = 0; i < BreakSparks; i++)
            {
                Vector2 outward = (MathHelper.TwoPi * i / BreakSparks).ToRotationVector2();
                SariaElectricity.ThrowSpark(Fit(outward * Radius * 0.8f), colors.Spark, outward * Main.rand.NextFloat(0.8f, 2.6f) + drift * 0.2f);
            }
        }

        // How far a fragment has come: it loses the same part of its speed every tick.
        private static Vector2 Travelled(Vector2 travel, float age) => travel * ((1f - MathF.Pow(BreakDrag, age)) / (1f - BreakDrag));

        private static SariaLightningArc Ring(float thickness, int lifetime)
        {
            var points = new Vector2[RingPoints + 1];
            float turn = Main.rand.NextFloat(MathHelper.TwoPi);
            for (int i = 0; i < RingPoints; i++)
                points[i] = (turn + MathHelper.TwoPi * i / RingPoints).ToRotationVector2() * Radius * (i % 2 == 0 ? Main.rand.NextFloat(0.78f, 0.96f) : Main.rand.NextFloat(0.94f, 1.12f));
            points[RingPoints] = points[0];
            return new SariaLightningArc(points, thickness, 0f, 1, lifetime);
        }

        // From one side of the ball to the other.
        private SariaLightningArc Crossing()
        {
            Vector2 center = Projectile.Center, from = Main.rand.NextVector2CircularEdge(Radius, Radius) * 0.9f, to = from.RotatedBy(Main.rand.NextFloat(1.6f, 4.6f));
            return new SariaLightningArc(SariaDashBolt.Shape(center + from, center + to), CrossingThickness, 0f, 1, InnerLifetimeTicks).Reshape(point => point - center);
        }

        // Its front leads and the rest is dragged along: the farther back, the more. After a turn the rear still swings out the old way.
        private Vector2 Bend(Vector2 offset)
        {
            float back = MathHelper.Clamp((Radius - Vector2.Dot(offset, Heading)) / (2f * Radius), 0f, 1f);
            return offset - inertia * (InertiaBend * back * back);
        }

        // Tiles press the ball in: a spot relative to its middle moves to the nearest place in the world that is free.
        private Vector2 Fit(Vector2 offset) => SariaLightningPlanner.FarthestClear(middle, Projectile.Center + offset, TileGap);
        private SariaLightningArc Place(SariaLightningArc arc, Vector2 shift) => arc.Reshape(point => Fit(Bend(point)) + shift);

        private void TryBoltToTile(Vector2 outward)
        {
            Vector2 edge = Fit(outward * Radius * 0.9f), far = edge + outward * BoltRange;
            Vector2 tile = SariaLightningPlanner.FarthestClear(edge, far, SariaDashBolt.TileGap);
            if (tile != far && tile != edge) AddWorldBolt(edge, tile);
        }

        private void AddWorldBolt(Vector2 from, Vector2 to)
            => worldArcs.Add((new SariaLightningArc(SariaDashBolt.Shape(from, to), SariaDashBolt.Thickness, 0f, SariaDashBolt.RunTicks, TileBoltLifetimeTicks), Age - 1f));

        // It covers the player and Saria.
        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs, List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI)
            => overPlayers.Add(index);

        public override bool PreDraw(ref Color lightColor)
        {
            Color color = SariaElectricity.GetColors(Owner).Color;
            foreach ((SariaLightningArc arc, float start) in worldArcs) SariaElectricity.Draw(arc, Age - start, color);
            var step = new Vector2(0f, Owner.gfxOffY);
            foreach ((SariaLightningArc arc, float start) in ballArcs) SariaElectricity.Draw(Place(arc, step), Age - start, color);
            foreach ((SariaLightningArc arc, Vector2 travel) in fragments)
            {
                Vector2 travelled = Travelled(travel, Age);
                SariaElectricity.Draw(arc.Reshape(point => Fit(point + travelled)), Age, color);
            }
            return false;
        }
    }
}
