using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.UI;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.Items.Strange
{
    public class TestingStaffUISystem : ModSystem
    {
        private static readonly string[] ProjectileNames =
        {
            nameof(ColdWaveCenter),
            nameof(Flame),
            nameof(Locator),
            nameof(LocatorPellet),
            nameof(LocatorLoop),
            nameof(Explosion),
            nameof(Explosion2),
            nameof(Explosion3),
            nameof(IceBarrier),
            nameof(IceBarrierDummy),
            nameof(WaterBall),
            nameof(IceImbuedWaterBall),
            nameof(IceBurst),
            nameof(FlashBarrier),
            "Barrier incoming shot",
            "Barrier reflected shot",
            nameof(Psychic),
            nameof(SlowedPsychic),
            "oldpsychic",
            "Psychic Field",
            "Combined barrier test",
            "Test Saria",
            "Tile effect area",
        };

        // Saved selections use these indices, so new options are appended above
        // and placed in the menu here. Test Saria (21) is the first menu row.
        internal const int TestSariaIndex = 21;
        internal const int TileAreaIndex = 22;
        private static readonly int[] ProjectileMenuOrder = { TestSariaIndex, 0, 1, 2, 3, 4, 16, 17, 18, 19, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 20, TileAreaIndex };
        internal static int GetMenuProjectileIndex(int row) => ProjectileMenuOrder[WrapProjectileIndex(row)];
        internal static int GetProjectileMenuRow(int index) => System.Array.IndexOf(ProjectileMenuOrder, WrapProjectileIndex(index));

        private const int MinimumShootSpeed = 0;
        private const int MaximumShootSpeed = 100;
        private const int MinimumDamage = 0;
        private const int MaximumDamage = 10000;
        private const int DefaultProjectileIndex = 0;
        private const int DefaultShootSpeed = 4;
        private const int DefaultDamage = 80;
        internal const int MaximumSpawnCount = 999;
        private const int DefaultSpawnCount = 1;

        private static TestingStaffUIPanel panel;
        private UserInterface testingStaffInterface;

        public static bool IsOpen { get; private set; }
        public static int ProjectileOptionCount => ProjectileNames.Length;

        public static int SelectedProjectileIndex
        {
            get
            {
                FairyPlayer fairyPlayer = GetLocalFairyPlayer();
                return WrapProjectileIndex(fairyPlayer?.TestingStaffProjectileIndex ?? DefaultProjectileIndex);
            }
            set
            {
                int wrappedIndex = WrapProjectileIndex(value);
                FairyPlayer fairyPlayer = GetLocalFairyPlayer();
                if (fairyPlayer != null)
                    fairyPlayer.TestingStaffProjectileIndex = wrappedIndex;
            }
        }

        public static int SelectedShootSpeed
        {
            get
            {
                FairyPlayer fairyPlayer = GetLocalFairyPlayer();
                int shootSpeed = fairyPlayer?.TestingStaffShootSpeed ?? DefaultShootSpeed;
                return System.Math.Clamp(shootSpeed, MinimumShootSpeed, MaximumShootSpeed);
            }
            set
            {
                int clampedSpeed = System.Math.Clamp(value, MinimumShootSpeed, MaximumShootSpeed);
                FairyPlayer fairyPlayer = GetLocalFairyPlayer();
                if (fairyPlayer != null)
                    fairyPlayer.TestingStaffShootSpeed = clampedSpeed;
            }
        }

        public static int SelectedDamage
        {
            get
            {
                FairyPlayer fairyPlayer = GetLocalFairyPlayer();
                return GetDamage(fairyPlayer);
            }
            set
            {
                int clampedDamage = System.Math.Clamp(value, MinimumDamage, MaximumDamage);
                FairyPlayer fairyPlayer = GetLocalFairyPlayer();
                if (fairyPlayer != null)
                    fairyPlayer.TestingStaffDamage = clampedDamage;
            }
        }

        public static int GetDamage(FairyPlayer fairyPlayer)
        {
            int damage = fairyPlayer?.TestingStaffDamage ?? DefaultDamage;
            return System.Math.Clamp(damage, MinimumDamage, MaximumDamage);
        }

        public static int SelectedSpawnCount
        {
            get => GetSpawnCount(GetLocalFairyPlayer());
            set
            {
                FairyPlayer fairyPlayer = GetLocalFairyPlayer();
                if (fairyPlayer != null)
                    fairyPlayer.TestingStaffSpawnCount = System.Math.Clamp(value, 1, MaximumSpawnCount);
            }
        }

        public static int GetSpawnCount(FairyPlayer fairyPlayer)
            => System.Math.Clamp(fairyPlayer?.TestingStaffSpawnCount ?? DefaultSpawnCount, 1, MaximumSpawnCount);

        internal static int GetAvailableSpawnCount(int requestedCount)
        {
            int limit = System.Math.Clamp(requestedCount, 1, MaximumSpawnCount);
            int available = 0;
            for (int i = 0; i < Main.maxProjectiles && available < limit; i++)
                if (!Main.projectile[i].active) available++;
            return available;
        }

        public static int SelectedProjectileType => GetProjectileType(SelectedProjectileIndex);
        public static string SelectedProjectileName => GetProjectileDisplayName(SelectedProjectileIndex);

        public override void Load()
        {
            if (Main.dedServ)
                return;

            panel = new TestingStaffUIPanel();
            panel.Activate();
            testingStaffInterface = new UserInterface();
            testingStaffInterface.SetState(panel);
        }

        public override void Unload()
        {
            panel = null;
            testingStaffInterface = null;
            IsOpen = false;
        }

        public override void UpdateUI(GameTime gameTime)
        {
            if (Main.dedServ || testingStaffInterface == null)
                return;

            if (Main.gameMenu || !Main.LocalPlayer.active)
            {
                IsOpen = false;
                return;
            }

            if (IsOpen)
                testingStaffInterface.Update(gameTime);
        }

        public override void PostUpdateInput()
        {
            if (Main.dedServ || !IsOpen || panel == null)
                return;
            if (SariaSentryInputCapture.BlocksLayerInput("SariaMod: Testing Staff UI"))
                return;

            // PostUpdateInput runs after controls are polled but before the
            // player consumes them. Capture both the lock and the list scroll
            // here so the same input cannot change the active hotbar item.
            panel.CaptureScrollInput();
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.dedServ)
                return;

            int mouseTextIndex = layers.FindIndex(layer => layer.Name.Equals("Vanilla: Mouse Text"));
            if (mouseTextIndex < 0)
                return;

            layers.Insert(mouseTextIndex, new LegacyGameInterfaceLayer(
                "SariaMod: Testing Staff UI",
                delegate
                {
                    if (IsOpen && testingStaffInterface != null)
                        testingStaffInterface.Draw(Main.spriteBatch, new GameTime());
                    return true;
                },
                InterfaceScaleType.UI));
        }

        public static void ToggleUI()
        {
            IsOpen = !IsOpen;
            if (IsOpen)
                panel?.ResetInteractionState();
            SoundEngine.PlaySound(IsOpen ? SoundID.MenuOpen : SoundID.MenuClose);
        }

        public static void CloseUI()
        {
            if (IsOpen)
                SoundEngine.PlaySound(SoundID.MenuClose);
            IsOpen = false;
        }

        public static bool IsMouseOverPanel()
        {
            return IsOpen && panel != null && panel.ContainsMouse();
        }

        public static void CycleProjectile(int direction)
        {
            if (direction != 0)
                SelectProjectile(GetMenuProjectileIndex(GetProjectileMenuRow(SelectedProjectileIndex) + System.Math.Sign(direction)));
        }

        public static bool SelectProjectile(int index, bool playSound = true)
        {
            int wrappedIndex = WrapProjectileIndex(index);
            if (wrappedIndex == SelectedProjectileIndex)
                return false;

            SelectedProjectileIndex = wrappedIndex;
            if (playSound)
                SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool AdjustShootSpeed(int amount)
        {
            int previousSpeed = SelectedShootSpeed;
            SelectedShootSpeed += amount;
            if (SelectedShootSpeed == previousSpeed)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool AdjustDamage(int amount)
        {
            int previousDamage = SelectedDamage;
            SelectedDamage += amount;
            if (SelectedDamage == previousDamage)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static bool AdjustSpawnCount(int amount)
        {
            int previousCount = SelectedSpawnCount;
            SelectedSpawnCount = (int)System.Math.Clamp((long)previousCount + amount, 1, MaximumSpawnCount);
            if (SelectedSpawnCount == previousCount)
                return false;

            SoundEngine.PlaySound(SoundID.MenuTick);
            return true;
        }

        public static string GetProjectileName(int index)
        {
            return ProjectileNames[WrapProjectileIndex(index)];
        }

        public static string GetProjectileDisplayName(int index)
        {
            return GetProjectileName(index) switch
            {
                nameof(Locator) => "Psychic Locator",
                nameof(LocatorPellet) => "Locator Pellet",
                nameof(LocatorLoop) => "Psychic Locator Loop",
                string name => name,
            };
        }

        public static int GetProjectileType(int index)
        {
            return WrapProjectileIndex(index) switch
            {
                0 => ModContent.ProjectileType<ColdWaveCenter>(),
                1 => ModContent.ProjectileType<Flame>(),
                2 => ModContent.ProjectileType<Locator>(),
                3 => ModContent.ProjectileType<LocatorPellet>(),
                4 => ModContent.ProjectileType<LocatorLoop>(),
                5 => ModContent.ProjectileType<Explosion>(),
                6 => ModContent.ProjectileType<Explosion2>(),
                7 => ModContent.ProjectileType<Explosion3>(),
                8 => ModContent.ProjectileType<IceBarrier>(),
                9 => ModContent.ProjectileType<IceBarrierDummy>(),
                10 => ModContent.ProjectileType<WaterBall>(),
                11 => ModContent.ProjectileType<IceImbuedWaterBall>(),
                12 => ModContent.ProjectileType<IceBurst>(),
                13 => ModContent.ProjectileType<FlashBarrier>(),
                14 or 15 => ModContent.ProjectileType<BarrierTestBolt>(),
                16 => ModContent.ProjectileType<Psychic>(),
                17 => ModContent.ProjectileType<SlowedPsychic>(),
                18 => ModContent.ProjectileType<OldPsychic>(),
                19 => ModContent.ProjectileType<PsychicFieldProjectile>(),
                20 => ModContent.ProjectileType<PsychicFieldProjectile>(),
                // Not Saria: TestingStaff.Shoot spawns her through TestSariaNetworking
                // so the attached player's game owns her. This only keeps Shoot running.
                TestSariaIndex => ModContent.ProjectileType<ColdWaveCenter>(),
                _ => ModContent.ProjectileType<ColdWaveCenter>(),
            };
        }

        public static void RestoreSavedSettings(
            FairyPlayer fairyPlayer,
            string projectileName,
            int shootSpeed,
            int damage,
            int spawnCount = DefaultSpawnCount)
        {
            int savedIndex = System.Array.IndexOf(ProjectileNames, projectileName);
            fairyPlayer.TestingStaffProjectileIndex = savedIndex >= 0 ? savedIndex : 0;
            fairyPlayer.TestingStaffShootSpeed = System.Math.Clamp(shootSpeed, MinimumShootSpeed, MaximumShootSpeed);
            fairyPlayer.TestingStaffDamage = System.Math.Clamp(damage, MinimumDamage, MaximumDamage);
            fairyPlayer.TestingStaffSpawnCount = System.Math.Clamp(spawnCount, 1, MaximumSpawnCount);
        }

        public static void GetSpawnAI(Player player, int projectileType, out float ai0, out float ai1)
        {
            // Flame normally receives its owner in ai[0]. Explosion receives the
            // Fire Upgrade 1 snapshot in ai[1], matching its normal attack spawn.
            ai0 = projectileType == ModContent.ProjectileType<FlashBarrier>()
                ? FlashBarrier.ExpandedTicks
                : projectileType == ModContent.ProjectileType<WaterBall>()
                || projectileType == ModContent.ProjectileType<IceImbuedWaterBall>()
                    ? -1f
                    : projectileType == ModContent.ProjectileType<Flame>()
                        ? player.whoAmI
                        : 0f;
            ai1 = projectileType == ModContent.ProjectileType<FlashBarrier>() ? -1f
                : (projectileType == ModContent.ProjectileType<WaterBall>()
                || projectileType == ModContent.ProjectileType<IceImbuedWaterBall>())
                ? 1f
                : projectileType == ModContent.ProjectileType<Explosion>()
                    && player.Fairy().HasEruptionClusterUpgrade
                        ? 1f
                        : 0f;
            if (projectileType == ModContent.ProjectileType<BarrierTestBolt>())
                ai0 = WrapProjectileIndex(player.Fairy().TestingStaffProjectileIndex) == 15 ? 1f : 0f;
            if (projectileType == ModContent.ProjectileType<Psychic>())
            {
                ai0 = 0;
                ai1 = 0;
                foreach (Projectile p in Main.projectile)
                    if (p.active && p.owner == player.whoAmI && p.ModProjectile is Saria)
                    { ai1 = p.identity + 1; break; }
            }
        }

        internal static void GetBarrierTestShotMotion(Player player, int selection, float speed,
            Vector2 cursor, Vector2 normalOrigin, out Vector2 position, out Vector2 velocity)
        {
            bool incoming = WrapProjectileIndex(selection) == 14;
            position = incoming || speed <= 0f ? cursor : normalOrigin;
            Vector2 target = cursor;
            if (incoming)
            {
                target = player.Center;
                // Aim at a Testing Staff preview when one was placed nearby;
                // otherwise the regular core follows the staff-holding player.
                float closest = float.MaxValue;
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile shield = Main.projectile[i];
                    if (!shield.active || shield.owner != player.whoAmI
                        || shield.type != ModContent.ProjectileType<FlashBarrier>() || shield.ai[0] < 0f) continue;
                    float distance = Vector2.DistanceSquared(cursor, shield.Center);
                    if (distance < closest) { closest = distance; target = shield.Center; }
                }
            }
            velocity = speed <= 0f ? Vector2.Zero
                : (target - position).SafeNormalize(new Vector2(player.direction, 0f)) * speed;
        }

        private static int WrapProjectileIndex(int index)
        {
            int wrapped = index % ProjectileNames.Length;
            if (wrapped < 0)
                wrapped += ProjectileNames.Length;
            return wrapped;
        }

        private static FairyPlayer GetLocalFairyPlayer()
        {
            if (Main.dedServ || Main.myPlayer < 0 || Main.myPlayer >= Main.maxPlayers)
                return null;

            Player player = Main.player[Main.myPlayer];
            if (player == null || !player.active)
                return null;

            return player.GetModPlayer<FairyPlayer>();
        }
    }
}
