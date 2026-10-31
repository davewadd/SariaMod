using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal static class HealBubbleSpawnHelper
    {
        public const int HealingPerRequest = 10;

        private const int MaxLiveBubblesPerOwner = 20;
        private static readonly bool[] HasShownOverflowPop = new bool[Main.maxPlayers];
        private static readonly ulong[] LastOverflowPopUpdate = new ulong[Main.maxPlayers];

        public static bool IsReserveFull(Player player)
        {
            FairyPlayer modPlayer = player.Fairy();
            return modPlayer.StoredHealth >= modPlayer.MaxStoredHealth;
        }

        public static void SpawnFromHit(Projectile projectile)
        {
            if (projectile.owner != Main.myPlayer)
                return;

            SpawnOrOverflow(
                projectile.GetSource_FromThis(),
                projectile.Center + Utils.RandomVector2(Main.rand, -24f, 24f),
                Vector2.One.RotatedByRandom(MathHelper.TwoPi) * 4f,
                1,
                projectile.knockBack,
                projectile.owner);
        }

        public static void SpawnOrOverflow(IEntitySource source, Vector2 position, Vector2 velocity, int damage, float knockback, int owner)
        {
            if (owner != Main.myPlayer || owner < 0 || owner >= Main.maxPlayers)
            {
                return;
            }
            if (!Main.player[owner].active || Main.player[owner].dead)
                return;

            int healBubbleType = ModContent.ProjectileType<HealBubble>();
            int liveBubbleCount = 0;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.owner == owner && projectile.type == healBubbleType)
                {
                    liveBubbleCount++;
                    if (liveBubbleCount >= MaxLiveBubblesPerOwner)
                    {
                        CreditOverflow(owner, HealingPerRequest);
                        return;
                    }
                }
            }

            float mode = IsReserveFull(Main.player[owner]) ? -1f : 0f;
            int projectileIndex = Projectile.NewProjectile(source, position, velocity, healBubbleType, 1, knockback, owner, HealingPerRequest, mode);
            if (projectileIndex < 0 || projectileIndex >= Main.maxProjectiles)
            {
                CreditOverflow(owner, HealingPerRequest);
                return;
            }

            Projectile spawnedProjectile = Main.projectile[projectileIndex];
            if (!spawnedProjectile.active || spawnedProjectile.owner != owner || spawnedProjectile.type != healBubbleType)
            {
                CreditOverflow(owner, HealingPerRequest);
            }
        }

        public static void PopAndCredit(Vector2 position, int owner, int healingValue)
        {
            ShowCursorPop(position);

            if (owner == Main.myPlayer && owner >= 0 && owner < Main.maxPlayers
                && Main.player[owner].active && !Main.player[owner].dead)
            {
                AddStoredHealth(Main.player[owner], healingValue);
            }
        }

        private static void CreditOverflow(int owner, int healingValue)
        {
            if (!AddStoredHealth(Main.player[owner], healingValue))
                return;

            ulong currentUpdate = Main.GameUpdateCount;
            if (HasShownOverflowPop[owner] && LastOverflowPopUpdate[owner] == currentUpdate)
            {
                return;
            }

            HasShownOverflowPop[owner] = true;
            LastOverflowPopUpdate[owner] = currentUpdate;
            ShowCursorPop(Main.MouseWorld + new Vector2(-20f, -5f));
        }

        private static bool AddStoredHealth(Player player, int healingValue)
        {
            FairyPlayer modPlayer = player.Fairy();
            int previous = modPlayer.StoredHealth;
            modPlayer.StoredHealth = System.Math.Clamp(
                modPlayer.StoredHealth + healingValue,
                0,
                modPlayer.MaxStoredHealth);
            return modPlayer.StoredHealth > previous;
        }

        internal static void ShowCursorPop(Vector2 position)
        {
            if (Main.dedServ)
            {
                return;
            }

            for (int i = 0; i < 30; i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(.5f, .5f);
                Dust dust = Dust.NewDustPerfect(position, ModContent.DustType<HealingDust>(), speed * 15, Scale: 1f);
                dust.noGravity = true;
            }

            SoundEngine.PlaySound(SoundID.Item86, position);
        }
    }
}
