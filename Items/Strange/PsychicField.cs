using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Ruby;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;
using SariaMod.Netcode;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Strange
{
    public static partial class PsychicFieldSystem
    {
        /// <summary>
        /// Maximum fields one player can own after Psychic Upg 1.
        /// </summary>
        public const int MaxOwnedFields = 3;
        public const int DefaultOwnedFields = 1;
        private const int DefaultChargeTicks = 60 * 3;
        private static int nextFieldSpawnOrder = 1;

        /// <summary>
        /// Base radius (world pixels) of each psychic field.
        /// </summary>
        public const float FieldRadius = 640f;

        /// <summary>
        /// Pellet damage = sourceDamage * PelletDamageMultiplier.
        /// </summary>
        public const float PelletDamageMultiplier = 0.2f;

        /// <summary>
        /// Matches the minimum gravity multiplier Terraria uses in space.
        /// </summary>
        public const float SpaceGravityMultiplier = 0.25f;

        /// <summary>
        /// Airborne movement-speed bonus, expressed as 25 percentage points.
        /// </summary>
        public const float AirborneMoveSpeedBonus = 0.25f;

        /// <summary>
        /// Existing movement bonuses above 50% prevent the field bonus.
        /// </summary>
        public const float AirborneMoveSpeedBonusCutoff = 1.5f;

        /// <summary>
        /// Extra downward velocity per tick applied while holding down inside a field.
        /// </summary>
        public const float PortalFallAcceleration = 0.6f;

        /// <summary>
        /// Maximum fast-fall speed while holding down inside a field.
        /// </summary>
        public const float PortalFallMaxSpeed = 10f * 3.5f;

        public const float PelletLaunchSpeed = 6f;

        // Reused once-per-update cache shared by gameplay checks and field-link drawing.
        private static readonly List<int> activeFieldIndices = new List<int>();
        private static readonly int[] clusterIdByFieldIndex = new int[Main.maxProjectiles];
        private static readonly int[] clusterSizeByFieldIndex = new int[Main.maxProjectiles];
        private static readonly int[] cachedTeamByFieldIndex = new int[Main.maxProjectiles];
        private static ulong cachedFieldUpdate = ulong.MaxValue;
        private static ulong refreshedEnemyBuffsUpdate = ulong.MaxValue;

        public static bool TrySummonFieldFromCharge(Projectile sariaProjectile, Projectile chargeProjectile)
        {
            if (Main.myPlayer != sariaProjectile.owner)
            {
                return false;
            }

            Vector2 fieldPosition = chargeProjectile.Center;
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                PsychicFieldNetworking.RequestFieldSummon(sariaProjectile, chargeProjectile, fieldPosition);
                chargeProjectile.Kill();
                return true;
            }

            return TrySummonFieldAuthoritatively(sariaProjectile, chargeProjectile, fieldPosition);
        }

        internal static bool TrySummonFieldFromNetwork(
            int requester,
            int sariaIdentity,
            int chargeIdentity,
            Vector2 fieldPosition)
        {
            if (Main.netMode != NetmodeID.Server || requester < 0 || requester >= Main.maxPlayers)
            {
                return false;
            }

            Player owner = Main.player[requester];
            if (!owner.active || owner.dead || !IsFiniteWorldPosition(fieldPosition))
            {
                return false;
            }

            Projectile sariaProjectile = FindOwnedProjectile(requester, ModContent.ProjectileType<Saria>(), sariaIdentity);
            Projectile chargeProjectile = FindOwnedProjectile(requester, ModContent.ProjectileType<Ztarget2>(), chargeIdentity);
            if (sariaProjectile == null || chargeProjectile == null
                || !(chargeProjectile.ModProjectile is Ztarget2 psychicCharge)
                || psychicCharge.ChannelTimer < GetRequiredChargeTicks(owner))
            {
                return false;
            }

            return TrySummonFieldAuthoritatively(sariaProjectile, chargeProjectile, chargeProjectile.Center);
        }

        private static bool TrySummonFieldAuthoritatively(
            Projectile sariaProjectile,
            Projectile chargeProjectile,
            Vector2 fieldPosition)
        {
            Player owner = Main.player[sariaProjectile.owner];
            int maxFields = GetMaxOwnedFields(owner);

            // Field limits are owner-scoped. Team size and Saria count do not gate field creation.
            if (maxFields <= 0)
            {
                RejectCharge(chargeProjectile);
                return false;
            }

            if (!PsychicFieldAuthority.Issue(sariaProjectile, fieldPosition, maxFields)) return false;

            SoundEngine.PlaySound(SoundID.DD2_EtherianPortalSpawnEnemy, fieldPosition);
            chargeProjectile.Kill();
            return true;
        }

        internal static int GetRequiredChargeTicks(Player owner)
        {
            return DefaultChargeTicks;
        }

        private static int GetMaxOwnedFields(Player owner)
        {
            return owner.Fairy().SariaUpgrade4 ? MaxOwnedFields : DefaultOwnedFields;
        }

        internal static int CountOwnedFields(int ownerIndex)
        {
            EnsureFieldClusterCache();
            int count = 0;
            for (int i = 0; i < activeFieldIndices.Count; i++)
            {
                Projectile field = Main.projectile[activeFieldIndices[i]];
                if (IsActiveField(field) && field.owner == ownerIndex && !((PsychicFieldProjectile)field.ModProjectile).Test.IsTest)
                {
                    count++;
                }
            }

            return count;
        }

        private static Projectile FindOwnedProjectile(int owner, int type, int identity)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.owner == owner && projectile.type == type && projectile.identity == identity)
                {
                    return projectile;
                }
            }

            return null;
        }

        private static bool IsFiniteWorldPosition(Vector2 position)
        {
            return !float.IsNaN(position.X) && !float.IsInfinity(position.X)
                && !float.IsNaN(position.Y) && !float.IsInfinity(position.Y)
                && position.X >= 0f && position.Y >= 0f
                && position.X < Main.maxTilesX * 16f && position.Y < Main.maxTilesY * 16f;
        }

        private static void RejectCharge(Projectile chargeProjectile)
        {
            if (Main.netMode != NetmodeID.Server)
            {
                SoundEngine.PlaySound(SoundID.MenuClose, chargeProjectile.Center);
            }

            chargeProjectile.Kill();
        }

        private static void RemoveOldestOwnedField(int owner)
        {
            int oldestFieldIndex = -1;
            float oldestSpawnOrder = float.MaxValue;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile field = Main.projectile[i];
                if (!IsActiveField(field) || field.owner != owner)
                {
                    continue;
                }

                if (field.localAI[0] < oldestSpawnOrder)
                {
                    oldestSpawnOrder = field.localAI[0];
                    oldestFieldIndex = i;
                }
            }

            if (oldestFieldIndex >= 0)
            {
                Main.projectile[oldestFieldIndex].Kill();
            }
        }

        public static void SpawnPelletsForProjectileHit(Projectile sourceProjectile, NPC target)
            => PsychicPelletAuthority.RequestHit(sourceProjectile, target);

        public static bool IsActiveField(Projectile projectile)
        {
            return projectile.active && projectile.type == ModContent.ProjectileType<PsychicFieldProjectile>()
                && (Main.netMode != NetmodeID.MultiplayerClient
                    || projectile.ModProjectile is PsychicFieldProjectile { Acknowledged: true })
                && (Main.netMode != NetmodeID.Server || PsychicFieldAuthority.IsRegistered(projectile));
        }

        /// <summary>
        /// No-fall-damage setup. Called from PostUpdateMiscEffects.
        /// Gravity and fast-fall movement are applied in a later hook after movement effects settle.
        /// Returns true if the player is inside any field.
        /// </summary>
        public static bool TryApplyPortalFallSetup(Player player)
        {
            if (!PlayerIsInsideField(player))
            {
                return false;
            }
            
            player.noFallDmg = true;
            player.fallStart = (int)(player.position.Y / 16f);
            player.fallStart2 = player.fallStart;
            return true;
        }
        
        /// <summary>
        /// Applies space gravity while holding up inside a field, with the existing fast fall while holding down.
        /// Called from PostUpdateRunSpeeds after other movement effects have settled.
        /// </summary>
        public static void ApplyPortalFallAmplification(Player player)
        {
            if (!PlayerIsInsideField(player))
            {
                return;
            }

            if (player.controlUp)
            {
                player.gravity = Math.Min(player.gravity, Player.defaultGravity * SpaceGravityMultiplier);
            }

            if (player.controlDown && player.velocity.Y > 0f)
            {
                player.maxFallSpeed = Math.Max(player.maxFallSpeed, PortalFallMaxSpeed);
                player.velocity.Y += PortalFallAcceleration;
                if (player.velocity.Y > PortalFallMaxSpeed)
                {
                    player.velocity.Y = PortalFallMaxSpeed;
                }
            }
        }


        private static bool PlayerIsInsideField(Player player)
        {
            return player.active && IsInsideField(player.Center);
        }

        internal static bool IsInsideField(Vector2 center)
        {
            float radiusSquared = FieldRadius * FieldRadius;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile field = Main.projectile[i];
                if (IsActiveField(field) && Vector2.DistanceSquared(center, field.Center) <= radiusSquared) return true;
            }
            EnsureFieldClusterCache();
            for (int cluster = 1; cluster <= clusterCount; cluster++)
                if (gaps[cluster]?.Contains(center) == true) return true;
            return false;
        }

        /// <summary>
        /// Fills the connected cluster containing <paramref name="sourceField"/> for rendering.
        /// </summary>
        public static int GetLinkedFieldsTouching(Projectile sourceField, List<Projectile> linkedFields)
        {
            linkedFields.Clear();

            if (!IsActiveField(sourceField))
            {
                return 0;
            }

            EnsureFieldClusterCache();
            int clusterId = clusterIdByFieldIndex[sourceField.whoAmI];
            if (clusterId <= 0)
            {
                return 0;
            }

            for (int i = 0; i < clusterCounts[clusterId]; i++)
            {
                int fieldIndex = clusterMembers[clusterId, i];
                if (CanFieldsFuse(sourceField, Main.projectile[fieldIndex]))
                {
                    linkedFields.Add(Main.projectile[fieldIndex]);
                }
            }

            return linkedFields.Count;
        }

        public static void RefreshEnemyBuffs()
        {
            if (refreshedEnemyBuffsUpdate == Main.GameUpdateCount)
            {
                return;
            }

            refreshedEnemyBuffsUpdate = Main.GameUpdateCount;
            RefreshEnemyMarksCore();
        }

        private static bool CanFieldsFuse(Projectile firstField, Projectile secondField)
        {
            if (!TryGetActiveFieldOwner(firstField, out Player firstOwner)
                || !TryGetActiveFieldOwner(secondField, out Player secondOwner))
            {
                return false;
            }

            return PsychicFieldRules.CanLinkTeams(GetFieldTeam(firstField), GetFieldTeam(secondField));
        }

        internal static int GetFieldTeam(Projectile field)
            => field.ModProjectile is PsychicFieldProjectile psychic && psychic.Test.IsTest
                ? psychic.Test.Team : Main.player[field.owner].team;

        private static bool TryGetActiveFieldOwner(Projectile field, out Player owner)
        {
            owner = null;
            if (!IsActiveField(field) || field.owner < 0 || field.owner >= Main.maxPlayers)
            {
                return false;
            }

            owner = Main.player[field.owner];
            return owner.active && !owner.dead;
        }
    }

    [SariaSentry("Psychic field", MarkerColor = SariaSentryMarkerColor.Psychic)]
    public partial class PsychicFieldProjectile : ModProjectile
    {
        private readonly List<Projectile> linkedFields = new List<Projectile>();
        public override string Texture => "SariaMod/Items/Strange/Ztarget2";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Psychic Field");
            ProjectileID.Sets.MinionShot[Projectile.type] = false;
            ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type] = (int)PsychicFieldSystem.FieldRadius * 2 + 96;
        }

        public override void SetDefaults()
        {
            Projectile.width = 80;
            Projectile.height = 80;
            Projectile.netImportant = true;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 2;
        }

        public override bool? CanCutTiles() => false;
        public override bool? CanHitNPC(NPC target) => false;
        public override bool MinionContactDamage() => false;

        public override void Kill(int timeLeft)
        {
            PsychicFieldDrawSystem.CaptureRetirement(this);
            PsychicFieldSystem.InvalidateFields();
        }

        public override void AI()
        {
            if (Main.netMode == NetmodeID.Server && !PsychicFieldAuthority.IsRegistered(Projectile))
            { Projectile.active = false; return; }
            if ((uint)Projectile.owner >= Main.maxPlayers) { Projectile.Kill(); return; }
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            Projectile.velocity = Vector2.Zero;
            Projectile.timeLeft = 2;
            Projectile.rotation += 0.015f;
            UpdateNetworkVisual();
            UpdateTileEffects();

            Lighting.AddLight(Projectile.Center, Color.DeepPink.ToVector3() * 0.65f);
            PsychicFieldSystem.RefreshEnemyBuffs();
            SpawnIdleDust();
        }

        public override bool PreDraw(ref Color lightColor)
        {
            return false;
        }

        private void SpawnIdleDust()
        {
            if (!Main.rand.NextBool(5))
            {
                return;
            }

            if (!VisualDustLimiter.TryReserveHalfCapacitySlot())
            {
                return;
            }

            Vector2 edge = Projectile.Center + Main.rand.NextVector2CircularEdge(PsychicFieldSystem.FieldRadius, PsychicFieldSystem.FieldRadius);
            Dust dust = Dust.NewDustPerfect(edge, ModContent.DustType<AbsorbPsychic>(), (Projectile.Center - edge).SafeNormalize(Vector2.Zero) * 2f, Scale: Main.rand.NextFloat(1.1f, 1.7f));
            dust.noGravity = true;
            // Add a secondary bright dust at the edge for visibility
            if (Main.rand.NextBool(3) && VisualDustLimiter.TryReserveHalfCapacitySlot())
            {
                Dust brightDust = Dust.NewDustPerfect(edge, ModContent.DustType<Psychic3>(), Vector2.Zero, Scale: 0.8f);
                brightDust.noGravity = true;
            }
        }

    }

    public class PsychicFieldMapLayer : ModMapLayer
    {
        public override void Draw(ref MapOverlayDrawContext context, ref string text)
        {
            // Field areas and heated tiles first, so they sit under the icons.
            UI.SariaMapAreas.Draw(ref context);
            Texture2D icon = TextureAssets.Extra[98].Value;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile field = Main.projectile[i];
                if (!PsychicFieldSystem.IsActiveField(field))
                {
                    continue;
                }

                if (field.owner == Main.myPlayer && UI.SariaSentryUISystem.ShowMapMarkers)
                    continue;

                Color iconColor = field.owner == Main.myPlayer ? Color.DeepPink : Color.MediumPurple;
                var result = context.Draw(
                    icon,
                    field.Center / 16f,
                    iconColor,
                    new SpriteFrame(1, 1, 0, 0),
                    0.16f,
                    0.16f,
                    Alignment.Center);

                if (result.IsMouseOver)
                {
                    string ownerName = field.owner >= 0 && field.owner < Main.maxPlayers && Main.player[field.owner].active
                        ? Main.player[field.owner].name
                        : "unknown owner";
                    text = field.owner == Main.myPlayer
                        ? "Psychic Field (click to unsummon)"
                        : $"Psychic Field ({ownerName})";

                    if (field.owner == Main.myPlayer && Main.mouseLeft && Main.mouseLeftRelease)
                    {
                        if (field.ModProjectile is PsychicFieldProjectile psychicField)
                            PsychicFieldNetworking.RequestDismiss(psychicField);
                        Main.mouseLeftRelease = false;
                    }
                }
            }
        }
    }
}
