using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Temporary Sarias placed with the Testing Staff (first option in its list).
    // A test Saria is owned by one player exactly like a normal Saria, so that
    // player's game runs her and her level, upgrades and damage are that player's.
    // Differences from a normal Saria:
    //   - she stays where she was placed (PostAI below),
    //   - she does not need SariaBuff and takes no summon slots,
    //   - SariaTeamCapSystem, HealBall summoning, SariaBuff and
    //     FairyPlayer.TryGetOwnedSaria ignore her, so she never blocks or
    //     replaces the player's real Saria and test Sarias never limit each other,
    //   - Mode (TestSariaMode): Sentry attacks on her own, Attack attacks like a
    //     normal Saria (owner holding HealBall), Stand never attacks. Those three
    //     stay where they were placed. Follow is not pinned: she follows her owner
    //     like a normal Saria, idling in a line behind the owner (one slot each).
    // Spawning and "Remove all" go through Netcode/TestSariaNetworking.cs.
    internal enum TestSariaMode : byte
    {
        Sentry,
        Attack,
        Stand,
        Follow,
    }

    public partial class Saria
    {
        internal const string TestSpawnContext = "TestingStaffSaria";

        internal bool IsTestSaria { get; private set; }
        internal TestSariaMode TestMode { get; private set; }
        private Vector2 testAnchor;

        // Sentry mode: attacks without the owner holding HealBall.
        internal bool TestSariaAttacksFreely => IsTestSaria && TestMode == TestSariaMode.Sentry;

        // Sentry, Attack and Stand stay where they were placed; Follow moves normally.
        internal bool IsPinnedTestSaria => IsTestSaria && TestMode != TestSariaMode.Follow;

        // Follow mode: her place in the line behind the owner (0 = first), and the
        // spacing between places, in pixels.
        private byte testFollowSlot;
        internal const float TestFollowSpacing = 48f;

        internal static bool IsValidTestMode(byte mode) => mode <= (byte)TestSariaMode.Follow;

        // True once a test Saria existed this session. Until then CountRealSarias
        // is the plain native count with no projectile scan.
        private static bool anyTestSarias;

        internal static IEntitySource TestSpawnSource(TestSariaMode mode)
            => new EntitySource_Misc(TestSpawnContext + ":" + (byte)mode);

        // Called first in OnSpawn, which runs before NewProjectile's first sync,
        // so the flag is already in the spawn packet's ExtraAI.
        private void InstallTestSpawn(IEntitySource source)
        {
            if (source is not EntitySource_Misc misc || misc.Context == null
                || !misc.Context.StartsWith(TestSpawnContext)) return;
            IsTestSaria = true;
            int separator = misc.Context.LastIndexOf(':');
            TestMode = separator >= 0 && byte.TryParse(misc.Context.AsSpan(separator + 1), out byte mode)
                && IsValidTestMode(mode) ? (TestSariaMode)mode : TestSariaMode.Sentry;
            testAnchor = Projectile.Center;
            anyTestSarias = true;
            if (TestMode == TestSariaMode.Follow)
                testFollowSlot = NextFollowSlot(Projectile.owner, Projectile.whoAmI);
        }

        // The first free place in the owner's line (one scan, only at spawn).
        private static byte NextFollowSlot(int owner, int self)
        {
            ulong taken = 0;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile p = Main.projectile[i];
                if (i != self && p.active && p.owner == owner
                    && p.ModProjectile is Saria { IsTestSaria: true, TestMode: TestSariaMode.Follow } other
                    && other.testFollowSlot < 64)
                    taken |= 1ul << other.testFollowSlot;
            }
            byte slot = 0;
            while (slot < 63 && (taken & (1ul << slot)) != 0) slot++;
            return slot;
        }

        // Runs on every machine (the anchor is synced), after all of her movement.
        public override void PostAI()
        {
            RaiseRequestedTeleportSync();
            HoldInElectricBall();
            UpdateElectricColors();
            UpdateElectricDashEchoes();
            if (!IsPinnedTestSaria) return;
            Projectile.Center = testAnchor;
            Projectile.velocity = Vector2.Zero;
        }

        // Appended last in SendExtraAI / ReceiveExtraAI (Netcode/Saria.NetSync.cs).
        private void WriteTestState(BinaryWriter writer)
        {
            writer.Write(IsTestSaria);
            if (!IsTestSaria) return;
            writer.Write((byte)TestMode);
            writer.WriteVector2(testAnchor);
            writer.Write(testFollowSlot);
        }

        private void ReadTestState(BinaryReader reader)
        {
            IsTestSaria = reader.ReadBoolean();
            if (!IsTestSaria) return;
            byte mode = reader.ReadByte();
            TestMode = IsValidTestMode(mode) ? (TestSariaMode)mode : TestSariaMode.Sentry;
            testAnchor = reader.ReadVector2();
            testFollowSlot = reader.ReadByte();
            anyTestSarias = true;
        }

        internal static bool IsTest(Projectile projectile) => projectile.ModProjectile is Saria { IsTestSaria: true };

        // ownedProjectileCounts[Saria] without test Sarias. Used wherever that count
        // means "this player has their own Saria" (HealBall, SariaBuff).
        internal static int CountRealSarias(Player player)
        {
            int type = ModContent.ProjectileType<Saria>();
            int count = player.ownedProjectileCounts[type];
            if (count <= 0 || !anyTestSarias) return count;
            count = 0;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile p = Main.projectile[i];
                if (p.active && p.type == type && p.owner == player.whoAmI && !IsTest(p)) count++;
            }
            return count;
        }

        // Spawns one test Saria owned by this game's player. Damage is the player's
        // own HealBall damage, the same value a normal summon starts from.
        internal static void SpawnLocalTestSaria(Vector2 position, TestSariaMode mode)
        {
            if (Main.dedServ || Main.myPlayer < 0 || Main.myPlayer >= Main.maxPlayers) return;
            Player player = Main.player[Main.myPlayer];
            if (player == null || !player.active) return;
            int damage = player.GetWeaponDamage(ContentSamples.ItemsByType[ModContent.ItemType<HealBall>()]);
            Projectile.NewProjectile(TestSpawnSource(mode), position, Vector2.Zero,
                ModContent.ProjectileType<Saria>(), damage, 0f, Main.myPlayer);
        }

        // Kills the test Sarias this game is responsible for: all of them in single
        // player, the local player's own in multiplayer (normal kill sync).
        internal static void KillLocalTestSarias()
        {
            if (Main.netMode == NetmodeID.Server) return;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile p = Main.projectile[i];
                if (p.active && IsTest(p)
                    && (Main.netMode == NetmodeID.SinglePlayer || p.owner == Main.myPlayer))
                    p.Kill();
            }
        }
    }
}
