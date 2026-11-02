using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public partial class RovaBeam
    {
        // With the eruption upgrade, eruption meteors fall from the sky onto
        // the tiles this beam has recently hit.
        private const int MeteorWarmupTicks = 30;
        private const int MeteorSpawnIntervalTicks = 20;
        private const int MeteorSpawnIntervalJitter = 4;
        internal const int MaximumShowerMeteorsPerOwner = 10;
        private const int MeteorImpactHistoryLength = 8;
        private const int MeteorImpactSampleTicks = 6;
        private const int MeteorImpactLifetimeTicks = 90;
        private const float MeteorImpactSpacing = 24f;
        private const float MeteorNearLandingOffset = 24f;
        private const float MeteorLandingSpread = 196f;
        private const int MeteorSurfaceSearchAboveTiles = 8;
        private const int MeteorSurfaceSearchBelowTiles = 16;
        private readonly Vector2[] meteorImpactPoints = new Vector2[MeteorImpactHistoryLength];
        private readonly int[] meteorImpactTicks = new int[MeteorImpactHistoryLength];
        private int meteorImpactCount;
        private int meteorContactTicks;
        private int meteorSpawnTimer;
        private int lastMeteorUpdate = -1;

        internal float MeteorWarningIntensity(Vector2 observer)
        {
            if (BeamEnding || meteorContactTicks <= 0 || !HasLiveMeteorImpact()) return 0f;
            float strongest = 0f;
            for (int i = 0; i < meteorImpactCount; i++)
            {
                if (!IsMeteorImpactLive(i)) continue;
                // Meteors land up to about 220 pixels to either side of a hit.
                Vector2 offset = observer - meteorImpactPoints[i];
                float horizontal = 1f - MathHelper.Clamp((Math.Abs(offset.X) - 240f) / 160f, 0f, 1f);
                float vertical = 1f - MathHelper.Clamp((Math.Abs(offset.Y) - 220f) / 260f, 0f, 1f);
                strongest = Math.Max(strongest, horizontal * vertical);
            }
            float rampUp = Math.Min(1f, meteorContactTicks / (float)MeteorWarmupTicks);
            return strongest * rampUp * GetBeamEndpointAlpha();
        }

        private bool IsMeteorImpactLive(int index)
            => BeamActiveTimer - meteorImpactTicks[index] <= MeteorImpactLifetimeTicks;

        private bool HasLiveMeteorImpact()
        {
            for (int i = 0; i < meteorImpactCount; i++)
                if (IsMeteorImpactLive(i)) return true;
            return false;
        }

        private void RecordMeteorImpact(Vector2 contact)
        {
            // Index 0 is the newest point. A beam resting on one spot refreshes
            // it, while a sweeping beam leaves a trail of separate points.
            if (meteorImpactCount > 0 && IsMeteorImpactLive(0)
                && Vector2.DistanceSquared(meteorImpactPoints[0], contact) < MeteorImpactSpacing * MeteorImpactSpacing)
            {
                meteorImpactTicks[0] = BeamActiveTimer;
                return;
            }
            int kept = Math.Min(meteorImpactCount, MeteorImpactHistoryLength - 1);
            Array.Copy(meteorImpactPoints, 0, meteorImpactPoints, 1, kept);
            Array.Copy(meteorImpactTicks, 0, meteorImpactTicks, 1, kept);
            meteorImpactPoints[0] = contact;
            meteorImpactTicks[0] = BeamActiveTimer;
            meteorImpactCount = kept + 1;
        }

        private void UpdateMeteorShower(Player owner)
        {
            if (lastMeteorUpdate == BeamActiveTimer) return;
            lastMeteorUpdate = BeamActiveTimer;
            if (BeamEnding || !owner.Fairy().HasEruptionClusterUpgrade)
            {
                meteorImpactCount = meteorContactTicks = meteorSpawnTimer = 0;
                return;
            }
            // Every client records the synchronized contact for the warning,
            // while only the owner creates meteors.
            if (HasSurfaceContact() && (meteorContactTicks == 0 || BeamActiveTimer % MeteorImpactSampleTicks == 0))
                RecordMeteorImpact(GetSurfaceContactPosition());
            if (!HasLiveMeteorImpact())
            {
                meteorContactTicks = meteorSpawnTimer = 0;
                return;
            }
            meteorContactTicks = Math.Min(MeteorWarmupTicks, meteorContactTicks + 1);
            if (Main.netMode != NetmodeID.SinglePlayer
                && (Main.netMode != NetmodeID.MultiplayerClient || Main.myPlayer != Projectile.owner)) return;
            if (meteorContactTicks < MeteorWarmupTicks || meteorSpawnTimer-- > 0) return;
            meteorSpawnTimer = MeteorSpawnIntervalTicks - 1
                + Main.rand.Next(-MeteorSpawnIntervalJitter, MeteorSpawnIntervalJitter + 1);
            if (CountShowerMeteors(Projectile.owner) >= MaximumShowerMeteorsPerOwner) return;

            int pick = Main.rand.Next(meteorImpactCount);
            for (int attempt = 0; attempt < meteorImpactCount && !IsMeteorImpactLive(pick); attempt++)
                pick = (pick + 1) % meteorImpactCount;
            SpawnShowerMeteor(meteorImpactPoints[pick]);
        }

        internal static int CountShowerMeteors(int owner)
        {
            int active = 0;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (candidate.active && candidate.owner == owner
                    && candidate.ModProjectile is EruptionClusterEmber meteor && meteor.IsSkyFall) active++;
            }
            return active;
        }

        private void SpawnShowerMeteor(Vector2 impact)
        {
            // Most meteors land close to the hit, a few reach farther out.
            float reach = MeteorNearLandingOffset + MeteorLandingSpread * MathF.Pow(Main.rand.NextFloat(), 1.6f);
            float landingX = MathHelper.Clamp(impact.X + Main.rand.NextBool().ToDirectionInt() * reach,
                96f, Main.maxTilesX * 16f - 96f);
            Vector2 landing = FindMeteorLanding(landingX, impact);
            float baseDrop = Main.rand.NextFloat(760f, 1100f);
            float approach = Main.rand.NextFloatDirection() * Main.rand.NextFloat(80f, 320f);
            float drop = Math.Min(GetHiddenMeteorDrop(landing, baseDrop, approach), Math.Max(1f, landing.Y - 48f));
            // A higher start keeps the same slant on the way down.
            float slant = Math.Max(1f, drop / baseDrop);
            Vector2 start = new Vector2(MathHelper.Clamp(landing.X - approach * slant, 48f, Main.maxTilesX * 16f - 48f),
                landing.Y - drop);
            int index = Projectile.NewProjectile(Projectile.GetSource_FromThis(), start, Vector2.Zero,
                ModContent.ProjectileType<EruptionClusterEmber>(), Math.Max(1, Projectile.damage / 4), 0f,
                Projectile.owner, landing.Y, Main.rand.Next(EruptionClusterEmber.EmberCount));
            if (Main.projectile.IndexInRange(index) && Main.projectile[index].ModProjectile is EruptionClusterEmber meteor)
                meteor.ConfigureSkyFall(landing);
        }

        // Raises the start above the top of every living player's view that
        // the flight could cross, up to the sky-fall maximum. Anything still
        // visible from there fades in on that player's client instead.
        internal static float GetHiddenMeteorDrop(Vector2 landing, float baseDrop, float approach)
        {
            Vector2 view = EruptionClusterEmber.AssumedViewHalfSize();
            float maximumSlant = EruptionClusterEmber.MaximumSkyFallDrop / Math.Max(1f, baseDrop);
            float pathReach = view.X + Math.Abs(approach) * Math.Max(1f, maximumSlant) + EruptionClusterEmber.SkyFallViewMargin;
            float drop = baseDrop;
            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player player = Main.player[i];
                if (player == null || !player.active || player.dead ||Math.Abs(player.Center.X - landing.X) > pathReach) continue;
                float viewTop = player.Center.Y - view.Y - EruptionClusterEmber.SkyFallViewMargin;
                drop = Math.Max(drop, landing.Y - viewTop);
            }
            return Math.Min(drop, Math.Max(baseDrop, EruptionClusterEmber.MaximumSkyFallDrop));
        }

        // The top of the first floor in this column near the hit. Without one
        // (a wall or ceiling with no floor nearby) the meteor aims at the hit
        // height and the eruption tile collision finds whatever is below.
        private static Vector2 FindMeteorLanding(float landingX, Vector2 impact)
        {
            int column = (int)(landingX / 16f);
            int impactRow = (int)(impact.Y / 16f);
            int top = Math.Max(1, impactRow - MeteorSurfaceSearchAboveTiles);
            int bottom = Math.Min(Main.maxTilesY - 2, impactRow + MeteorSurfaceSearchBelowTiles);
            for (int row = top; row <= bottom; row++)
            {
                if (WorldGen.SolidTile(column, row) && !WorldGen.SolidTile(column, row - 1))
                    return new Vector2(landingX, row * 16f);
            }
            return new Vector2(landingX, impact.Y);
        }

        private void ResetMeteorShower()
        {
            meteorImpactCount = meteorContactTicks = meteorSpawnTimer = 0;
            lastMeteorUpdate = -1;
        }
    }
}
