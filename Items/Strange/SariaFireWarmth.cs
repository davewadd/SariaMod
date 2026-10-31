using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ID;

namespace SariaMod
{
    internal static class SariaFireWarmth
    {
        internal const float WarmthRadius = 500f;
        private const int WarmthBuffDurationTicks = 20;

        internal static void ApplyToPlayer(Player player)
        {
            if (player == null || !player.active || player.dead)
                return;

            player.resistCold = true;
            player.AddBuff(BuffID.Warmth, WarmthBuffDurationTicks);
        }

        internal static void ApplyAroundProjectile(Projectile projectile)
        {
            if (projectile == null || !projectile.active)
                return;

            if (!IsSariaFireProjectile(projectile))
                return;

            ApplyAroundFireProjectile(projectile);
        }

        private static void ApplyAroundFireProjectile(Projectile projectile)
        {
            ApplyToPlayers(
                player => IsPlayerNearPoint(player, projectile.Center));
        }

        private static bool IsSariaFireProjectile(Projectile projectile)
        {
            if (projectile.ModProjectile is Items.Strange.LocatorPellet)
                return false;

            return projectile.ModProjectile is Explosion
                or Explosion2
                or Explosion3
                or Flame
                or ProjectileBurn
                or ProjectileBurn2
                or RovaBeam
                or RovaBeamEndpoint
                or RovaCenter
                or RovaEmber
                or EruptionClusterEmber
                or RovaFirePillar
                or RovaHeatField
                or RovaRing
                or RubyPsychicSeeker
                or Smokeball
                or WillOWisp
                or WillOWisp2;
        }

        internal static void ApplyAlongLine(
            Vector2 lineStart,
            Vector2 lineEnd,
            float lineWidth)
        {
            ApplyToPlayers(
                player => IsPlayerNearLine(player, lineStart, lineEnd, lineWidth));
        }

        private static void ApplyToPlayers(Func<Player, bool> isInWarmthArea)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                Player localPlayer = Main.LocalPlayer;
                if (localPlayer != null && isInWarmthArea(localPlayer))
                    ApplyToPlayer(localPlayer);
                return;
            }

            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player player = Main.player[i];
                if (player != null && isInWarmthArea(player))
                    ApplyToPlayer(player);
            }
        }

        private static bool IsPlayerNearPoint(Player player, Vector2 warmthCenter)
        {
            if (player == null || !player.active || player.dead)
                return false;

            return Vector2.DistanceSquared(player.Center, warmthCenter)
                < WarmthRadius * WarmthRadius;
        }

        private static bool IsPlayerNearLine(
            Player player,
            Vector2 lineStart,
            Vector2 lineEnd,
            float lineWidth)
        {
            if (player == null || !player.active || player.dead)
                return false;

            float collisionPoint = 0f;
            return Collision.CheckAABBvLineCollision(
                player.Hitbox.TopLeft(),
                player.Hitbox.Size(),
                lineStart,
                lineEnd,
                lineWidth + WarmthRadius,
                ref collisionPoint);
        }
    }
}
