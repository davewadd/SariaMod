using System;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    /// <summary>
    /// Wraps the complete Terraria update, then adds broad tModLoader phase
    /// timings inside that boundary. These timings remain useful even when the
    /// expensive work comes from vanilla, another mod, or a SariaMod path that
    /// does not yet have a focused scope.
    /// </summary>
    public sealed class PerformanceProfilerSystem : ModSystem
    {
        private long _playersStart;
        private long _npcsStart;
        private long _projectilesStart;
        private long _goreStart;
        private long _itemsStart;
        private long _dustStart;
        private long _worldStart;
        private ulong _lastEntitySampleTick;
        private bool _gameplayUpdateEntered;

        public override void Load()
        {
            PerformanceRecordingPaths.LocateSourceCheckout();
            PerformanceProfiler.Initialize();
            On.Terraria.Main.DoUpdate += MeasureWholeUpdate;
            PerformanceFrameHooks.Load(Mod);
            PerformanceGpuDiagnostics.Load();
        }

        public override void Unload()
        {
            On.Terraria.Main.DoUpdate -= MeasureWholeUpdate;
            PerformanceGpuDiagnostics.Unload();
            PerformanceFrameHooks.Unload();
            PerformanceProfiler.Shutdown();
            PerformanceRecordingPaths.ClearSourceCheckout();
        }

        public override void OnWorldLoad()
        {
            PerformanceProfiler.Reset();
            PerformanceSlowdownCapture.BeginWorld();
            _lastEntitySampleTick = 0UL;
        }

        public override void OnWorldUnload() => PerformanceSlowdownCapture.EndWorld();

        public override void PreUpdateEntities()
        {
            // This callback is after Terraria's frame-limiter early return,
            // menu handling and pause handling. Timing polls never reach it.
            _gameplayUpdateEntered = true;
        }

        public override void PreUpdatePlayers()
        {
            _playersStart = PerformanceProfiler.BeginTiming(PerformanceCategory.PlayersPhase);
        }

        public override void PostUpdatePlayers()
        {
            PerformanceProfiler.EndTiming(PerformanceCategory.PlayersPhase, _playersStart);
            _playersStart = 0L;
        }

        public override void PreUpdateNPCs()
        {
            _npcsStart = PerformanceProfiler.BeginTiming(PerformanceCategory.NpcsPhase);
        }

        public override void PostUpdateNPCs()
        {
            PerformanceProfiler.EndTiming(PerformanceCategory.NpcsPhase, _npcsStart);
            _npcsStart = 0L;
        }

        public override void PreUpdateProjectiles()
        {
            _projectilesStart = PerformanceProfiler.BeginTiming(PerformanceCategory.ProjectilesPhase);
        }

        public override void PostUpdateProjectiles()
        {
            PerformanceProfiler.EndTiming(PerformanceCategory.ProjectilesPhase, _projectilesStart);
            _projectilesStart = 0L;
        }

        public override void PreUpdateGores()
        {
            _goreStart = PerformanceProfiler.BeginTiming(PerformanceCategory.GorePhase);
        }

        public override void PostUpdateGores()
        {
            PerformanceProfiler.EndTiming(PerformanceCategory.GorePhase, _goreStart);
            _goreStart = 0L;
        }

        public override void PreUpdateItems()
        {
            _itemsStart = PerformanceProfiler.BeginTiming(PerformanceCategory.ItemsPhase);
        }

        public override void PostUpdateItems()
        {
            PerformanceProfiler.EndTiming(PerformanceCategory.ItemsPhase, _itemsStart);
            _itemsStart = 0L;
        }

        public override void PreUpdateDusts()
        {
            _dustStart = PerformanceProfiler.BeginTiming(PerformanceCategory.DustPhase);
        }

        public override void PostUpdateDusts()
        {
            PerformanceProfiler.EndTiming(PerformanceCategory.DustPhase, _dustStart);
            _dustStart = 0L;
        }

        public override void PreUpdateWorld()
        {
            _worldStart = PerformanceProfiler.BeginTiming(PerformanceCategory.WorldPhase);
        }

        public override void PostUpdateWorld()
        {
            PerformanceProfiler.EndTiming(PerformanceCategory.WorldPhase, _worldStart);
            _worldStart = 0L;
        }

        public override void PostUpdateEverything()
        {
            ulong currentTick = Main.GameUpdateCount;
            if (_lastEntitySampleTick == 0UL || currentTick - _lastEntitySampleTick >= 60UL)
            {
                using (PerformanceProfiler.Measure(PerformanceCategory.PerformanceLogger))
                    SampleEntityAndStateCounters();
                _lastEntitySampleTick = currentTick;
            }
        }

        private void MeasureWholeUpdate(
            On.Terraria.Main.orig_DoUpdate orig,
            Main self,
            ref GameTime gameTime)
        {
            if (!PerformanceProfiler.Enabled)
            {
                orig(self, ref gameTime);
                return;
            }

            _gameplayUpdateEntered = false;
            PerformanceProfiler.BeginUpdate();
            try
            {
                orig(self, ref gameTime);
            }
            finally
            {
                if (_gameplayUpdateEntered)
                {
                    PerformanceProfiler.CompleteUpdate();
                    if (Main.dedServ)
                        PerformanceProfiler.RecordHeadlessUpdate();
                }
                else
                {
                    PerformanceProfiler.DiscardUpdate();
                }
            }
        }

        private static void SampleEntityAndStateCounters()
        {
            int activeNpcs = 0;
            int hostileNpcs = 0;
            int burningNpcs = 0;
            double npcSlots = 0d;
            int burningBuff = ModContent.BuffType<Burning2>();
            if (Main.npc != null)
            {
                for (int index = 0; index < Main.npc.Length; index++)
                {
                    NPC npc = Main.npc[index];
                    if (npc == null || !npc.active)
                        continue;

                    activeNpcs++;
                    if (!npc.townNPC && npc.type != NPCID.SkeletonMerchant && !npc.dontCountMe)
                        npcSlots += npc.npcSlots;
                    if (!npc.friendly && !npc.townNPC && npc.lifeMax > 5)
                        hostileNpcs++;
                    if (npc.HasBuff(burningBuff))
                        burningNpcs++;
                }
            }

            int activeProjectiles = 0;
            int rovaBeams = 0;
            int flames = 0;
            int sariaForm = -1;
            int sariaAttack = -1;
            bool sariaHasReaj = false;
            bool corruptMind = false;
            bool linkCable = false;
            int flameType = ModContent.ProjectileType<Flame>();
            int sariaType = ModContent.ProjectileType<Saria>();
            SariaFollowPerformanceTotals followTotals = default;
            Diagnostics.LocatorPerformanceTotals locatorTotals = default;
            Diagnostics.PsychicSceneTotals psychicScene = default;
            if (Main.projectile != null)
            {
                for (int index = 0; index < Main.projectile.Length; index++)
                {
                    Projectile projectile = Main.projectile[index];
                    if (projectile == null || !projectile.active)
                        continue;

                    activeProjectiles++;
                    locatorTotals.Observe(projectile);
                    psychicScene.Observe(projectile);
                    if (projectile.ModProjectile is RovaBeam)
                        rovaBeams++;
                    if (projectile.type == flameType)
                        flames++;
                    if (projectile.type == sariaType && projectile.ModProjectile is Saria saria)
                    {
                        followTotals.Observe(saria);
                        FairyPlayer ownerState = null;
                        if (projectile.owner >= 0
                            && projectile.owner < Main.player.Length
                            && Main.player[projectile.owner].active)
                        {
                            ownerState = Main.player[projectile.owner].GetModPlayer<FairyPlayer>();
                            corruptMind |= ownerState.CorruptMind;
                            linkCable |= ownerState.LinkCable;
                        }

                        bool preferredState = projectile.owner == Main.myPlayer
                            || saria.SariaHasReajCandle
                            || ownerState?.CorruptMind == true
                            || ownerState?.LinkCable == true;
                        if (sariaForm < 0 || preferredState)
                        {
                            sariaForm = saria.Transform;
                            sariaAttack = saria.ChannelAttack;
                        }
                        sariaHasReaj |= saria.SariaHasReajCandle;
                    }
                }
            }

            int activeDust = 0;
            if (Main.dust != null)
            {
                for (int index = 0; index < Main.dust.Length; index++)
                {
                    locatorTotals.Observe(Main.dust[index]);
                    if (Main.dust[index] != null && Main.dust[index].active)
                        activeDust++;
                }
            }

            int activeGore = 0;
            if (Main.gore != null)
            {
                for (int index = 0; index < Main.gore.Length; index++)
                {
                    if (Main.gore[index] != null && Main.gore[index].active)
                        activeGore++;
                }
            }

            if (!Main.dedServ && Main.LocalPlayer != null && Main.LocalPlayer.active)
            {
                FairyPlayer fairyPlayer = Main.LocalPlayer.GetModPlayer<FairyPlayer>();
                corruptMind |= fairyPlayer.CorruptMind;
                linkCable |= fairyPlayer.LinkCable;
            }

            PerformanceProfiler.SetCounter(PerformanceCounter.ActiveNpcs, activeNpcs);
            psychicScene.Publish();
            PerformanceProfiler.SetCounter(PerformanceCounter.NpcSlots, (long)Math.Round(npcSlots));
            PerformanceProfiler.SetCounter(PerformanceCounter.HostileNpcs, hostileNpcs);
            PerformanceProfiler.SetCounter(PerformanceCounter.BurningNpcs, burningNpcs);
            PerformanceProfiler.SetCounter(PerformanceCounter.ActiveProjectiles, activeProjectiles);
            PerformanceProfiler.SetCounter(PerformanceCounter.RovaBeams, rovaBeams);
            PerformanceProfiler.SetCounter(PerformanceCounter.FlameProjectiles, flames);
            PerformanceProfiler.SetCounter(PerformanceCounter.ActiveDust, activeDust);
            PerformanceProfiler.SetCounter(PerformanceCounter.ActiveGore, activeGore);
            PerformanceProfiler.SetCounter(PerformanceCounter.SariaForm, sariaForm);
            PerformanceProjectileCosts.SariaForm = sariaForm;
            PerformanceProfiler.SetCounter(PerformanceCounter.SariaChannelAttack, sariaAttack);
            PerformanceProfiler.SetCounter(PerformanceCounter.ReajActive, sariaHasReaj ? 1 : 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.CorruptMindActive, corruptMind ? 1 : 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.LinkCableActive, linkCable ? 1 : 0);
            followTotals.Publish();
            locatorTotals.Publish();
        }
    }
}
