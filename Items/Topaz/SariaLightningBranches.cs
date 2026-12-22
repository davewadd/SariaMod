using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Utilities;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// Decides where Saria's lightning splits. A branch leaves the strike at one of its bends,
    /// runs forward into an enemy or enemy projectile the strike just misses, and may turn
    /// toward another one from there. Calculation only: nothing is spawned or drawn here.
    /// </summary>
    internal static class SariaLightningBranches
    {
        // How many branches one strike can have. More branches may also sit closer together.
        internal const int BranchCount = 2;
        // How far from the damaging part of the strike a target can be.
        internal const float BranchRange = 30f;
        // Branches never start closer together than this, so a short strike has room for fewer.
        internal const float MinSpacing = 160f;
        // How far one branch can travel, with all its turns.
        internal const float MaxBranchLength = 240f;
        internal const int BranchRunTicks = 3;

        private const float StrikeEdge = SariaLightningPlanner.StrikeWidth * 0.5f;
        private const float BendCosine = 0.94f;       // a turn of at least 20 degrees
        private const float SteepestCosine = 0.5f;    // starts at most 60 degrees off the strike
        private const float FlattestCosine = 0.94f;   // and at least 20, or it would run inside the strike
        private const float JagStep = 14f;
        private const float JagWidth = 7f;

        internal readonly struct Branch
        {
            internal readonly Vector2[] Points;
            internal readonly float Root; // how far along the strike it starts
            internal readonly (byte owner, short identity)[] Projectiles;

            internal Branch(Vector2[] points, float root, (byte owner, short identity)[] projectiles)
            {
                Points = points;
                Root = root;
                Projectiles = projectiles;
            }

            internal void Write(BinaryWriter writer)
            {
                writer.Write((byte)Points.Length);
                foreach (Vector2 point in Points) writer.WriteVector2(point);
                writer.Write(Root);
                writer.Write((byte)Projectiles.Length);
                foreach ((byte owner, short identity) in Projectiles)
                {
                    writer.Write(owner);
                    writer.Write(identity);
                }
            }

            internal static Branch Read(BinaryReader reader)
            {
                var points = new Vector2[reader.ReadByte()];
                for (int i = 0; i < points.Length; i++) points[i] = reader.ReadVector2();
                float root = reader.ReadSingle();
                var projectiles = new (byte, short)[reader.ReadByte()];
                for (int i = 0; i < projectiles.Length; i++) projectiles[i] = (reader.ReadByte(), reader.ReadInt16());
                return new Branch(points, root, projectiles);
            }
        }

        private sealed class Target
        {
            internal Rectangle Hitbox;
            internal bool BesideStrike;
            internal Projectile Projectile; // none for an enemy

            // The closest spot well inside it, so the lightning visibly hits.
            internal Vector2 Aim(Vector2 from)
            {
                Rectangle inside = Hitbox;
                inside.Inflate(-Math.Min(16, Hitbox.Width / 2), -Math.Min(16, Hitbox.Height / 2));
                return Vector2.Clamp(from, inside.TopLeft(), inside.BottomRight());
            }
        }

        internal static Branch[] Find(Vector2[] strike, int strikeRunTicks, UnifiedRandom random)
        {
            var branches = new List<Branch>();
            List<Target> targets = FindTargets(strike, strikeRunTicks);
            if (!targets.Exists(target => target.BesideStrike)) return branches.ToArray();

            float spacing = Math.Max(MinSpacing, SariaLightningArc.LengthOf(strike) / (BranchCount * 2));
            float passed = 0f, nextRoot = 0f;
            for (int i = 1; i < strike.Length - 1 && branches.Count < BranchCount; i++)
            {
                passed += Vector2.Distance(strike[i - 1], strike[i]);
                if (passed < nextRoot || !IsBend(strike, i, out float turn)) continue;
                Vector2 heading = (strike[Math.Min(i + 2, strike.Length - 1)] - strike[Math.Max(i - 2, 0)]).SafeNormalize(Vector2.Zero);
                Target first = Nearest(targets, strike[i], MaxBranchLength, target => target.BesideStrike && Forks(strike[i], heading, turn, target));
                if (first == null) continue;
                branches.Add(Grow(strike[i], passed, first, targets, random));
                nextRoot = passed + spacing;
            }
            return branches.ToArray();
        }

        // Every target is taken out once a branch goes for it, so no two hit the same one.
        private static Branch Grow(Vector2 bend, float root, Target first, List<Target> targets, UnifiedRandom random)
        {
            var route = new List<Vector2> { bend };
            var projectiles = new List<(byte, short)>();
            float lengthLeft = MaxBranchLength;
            for (Target target = first; target != null; target = Nearest(targets, route[^1], lengthLeft, _ => true))
            {
                Vector2 aim = target.Aim(route[^1]);
                lengthLeft -= Vector2.Distance(route[^1], aim);
                route.Add(aim);
                targets.Remove(target);
                if (target.Projectile != null) projectiles.Add(((byte)target.Projectile.owner, (short)target.Projectile.identity));
            }
            return new Branch(SariaLightningArc.Jag(route, random, JagStep, JagWidth), root, projectiles.ToArray());
        }

        private static Target Nearest(List<Target> targets, Vector2 from, float reach, Predicate<Target> allowed)
        {
            Target nearest = null;
            foreach (Target target in targets)
            {
                Vector2 aim = target.Aim(from);
                float distance = Vector2.Distance(from, aim);
                if (distance >= reach || distance < 1f || !allowed(target) || !SariaLightningPlanner.HasSight(from, aim)) continue;
                reach = distance;
                nearest = target;
            }
            return nearest;
        }

        // Forward, and out of the tip of the bend: the strike turns one way and the branch goes on to the other.
        private static bool Forks(Vector2 bend, Vector2 heading, float turn, Target target)
        {
            Vector2 toTarget = (target.Aim(bend) - bend).SafeNormalize(Vector2.Zero);
            float cosine = Vector2.Dot(toTarget, heading);
            return cosine >= SteepestCosine && cosine <= FlattestCosine && Cross(heading, toTarget) * turn < 0f;
        }

        private static bool IsBend(Vector2[] strike, int i, out float turn)
        {
            Vector2 before = (strike[i] - strike[i - 1]).SafeNormalize(Vector2.Zero), after = (strike[i + 1] - strike[i]).SafeNormalize(Vector2.Zero);
            turn = Cross(before, after);
            return Vector2.Dot(before, after) < BendCosine;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

        // Everything the strike itself does not hit, where it will be when a branch gets there.
        private static List<Target> FindTargets(Vector2[] strike, int strikeRunTicks)
        {
            var targets = new List<Target>();
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (npc.active && npc.CanBeChasedBy()) Consider(npc.Hitbox, npc.velocity, null);
            }
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (IsEnemyProjectile(projectile)) Consider(projectile.Hitbox, projectile.velocity * projectile.MaxUpdates, projectile);
            }
            return targets;

            void Consider(Rectangle hitbox, Vector2 velocity, Projectile projectile)
            {
                (float distance, float progress) = Closest(strike, hitbox);
                if (distance > MaxBranchLength) return;
                Vector2 moved = velocity * (progress * strikeRunTicks + BranchRunTicks);
                hitbox.Offset((int)moved.X, (int)moved.Y);
                distance = Closest(strike, hitbox).distance;
                if (distance <= StrikeEdge) return;
                targets.Add(new Target { Hitbox = hitbox, BesideStrike = distance <= StrikeEdge + BranchRange, Projectile = projectile });
            }
        }

        // In multiplayer the server owns every enemy projectile. One that belongs to a player was turned around by her barrier.
        private static bool IsEnemyProjectile(Projectile projectile)
            => FlashBarrier.IsThreat(projectile) && (Main.netMode == NetmodeID.SinglePlayer || projectile.owner == Main.maxPlayers);

        private static (float distance, float progress) Closest(Vector2[] strike, Rectangle hitbox)
        {
            Vector2 topLeft = hitbox.TopLeft(), bottomRight = hitbox.BottomRight();
            float closest = float.MaxValue, passed = 0f, at = 0f;
            for (int i = 1; i < strike.Length; i++)
            {
                float length = Vector2.Distance(strike[i - 1], strike[i]);
                // Pieces that are too far away to be closer are skipped without measuring them exactly.
                if (Vector2.Distance(strike[i - 1], Vector2.Clamp(strike[i - 1], topLeft, bottomRight)) - length < closest)
                {
                    float distance = SariaLightningPlanner.Distance(strike[i - 1], strike[i], hitbox);
                    if (distance < closest) (closest, at) = (distance, passed);
                }
                passed += length;
            }
            return (closest, at / passed);
        }
    }
}
