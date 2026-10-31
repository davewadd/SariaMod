using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Netcode;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public partial class RovaCenter
    {
        internal void ConfigureStaffTest(int generation, int damage)
        {
            ResetPhaseForFreshAdmission();
            CenterEpoch = generation;
            SariaDamageScale = Math.Max(1, damage);
            Projectile.ai[0] = Main.player[Projectile.owner].Fairy().HasRovaSentryPersistenceUpgrade ? 1f : 0f;
            Projectile.ai[1] = -1f;
            CurrentAngle = TargetAngle = -MathHelper.PiOver2;
            InitialAimSet = true; SuppressDespawnEruption = true;
        }

        private void UpdateStaffTest()
        {
            bool authority = Main.netMode != NetmodeID.MultiplayerClient;
            Player player = Main.player[Projectile.owner];
            if (!player.active || player.dead)
            {
                if (authority) Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 2;
            if (CenterEpoch >= 0) return;
            StateTimer++; Projectile.rotation += .025f;
            CurrentAngle = TargetAngle = -MathHelper.PiOver2; NextBeamAutoRotates = false;
            RovaLavaCoreVisual.Update(Projectile);
            ApplyPortalAura();
            if (!ChargeFire1PresentationStarted && StateTimer >= 1 && !Main.dedServ)
            {
                ChargeFire1PresentationStarted = true;
                if (Projectile.owner == Main.myPlayer && StateTimer <= 2)
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/ChargeFire1"), Projectile.Center);
                RestartRovaRing();
            }
            if (authority && !ChargeFire2Started && StateTimer >= ChargeFire2StartTicks)
            { ChargeFire2Started = true; RovaProjectileLink.SyncState(Projectile); }
            if (ChargeFire2Started && !ChargeFire2SoundPlayed && Projectile.owner == Main.myPlayer)
            {
                ChargeFire2SoundPlayed = true;
                if (StateTimer <= ChargeFire2StartTicks + 2)
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/ChargeFire2"), Projectile.Center);
            }
            HasActiveBeamThisTick = FindAttachedBeamVisual() != null;
            if (BeamFired && !HasActiveBeamThisTick)
            {
                BeamCooldownTimer++;
                if (authority && BeamCooldownTimer >= NextChargeDelayTicks)
                { BeginChargeSequence(); RovaProjectileLink.SyncState(Projectile); }
            }
            if (!authority || BeamFired || HasActiveBeamThisTick || StateTimer <= ChargeStartupTicks) return;
            if (TestingStaffUISystem.GetAvailableSpawnCount(1) == 0) return;
            int sequence = RovaCenterPhaseWatchdog.AdvanceShotSequence(BeamShotSequence);
            int slot = Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, -Vector2.UnitY * 2,
                ModContent.ProjectileType<TestingStaffRovaBeam>(), SariaDamageScaleValue, Projectile.knockBack,
                Projectile.owner, RovaProjectileLink.GetHandle(Projectile));
            if (slot < 0 || slot >= Main.maxProjectiles || Main.projectile[slot].ModProjectile is not TestingStaffRovaBeam beam) return;
            BeamShotSequence = sequence; BeamFired = true;
            ActiveBeamIdentity = beam.Projectile.identity; ActiveBeamProjectileIndex = slot;
            beam.ConfigureLifecycle(RovaProjectileLink.GetHandle(Projectile), CenterEpoch, sequence, 0, true, 0);
            RovaProjectileLink.SyncState(Projectile); RovaProjectileLink.SyncState(beam.Projectile);
        }
    }
}
