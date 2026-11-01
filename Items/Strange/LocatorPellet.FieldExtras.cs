using System;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using SariaMod.Netcode;
using Terraria;
using Terraria.Audio;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class LocatorPellet
    {
        internal bool ExtraHit;
        internal bool ExtraRecalling;
        private bool extraFinished;
        private byte extraRecallFade;
        private int extraUnacknowledgedTicks;

        private void MarkExtraHit()
        {
            if (!IsGoverned) return;
            ExtraHit = true;
            if (Projectile.owner == Main.myPlayer) PsychicFieldNetworking.SpendPellet(this);
        }

        private bool UpdateFieldExtra()
        {
            if (!IsGoverned)
            {
                if (Main.netMode == NetmodeID.Server && !PsychicPelletAuthority.IsAllowedPellet(this))
                { Projectile.active = false; return true; }
                return false;
            }
            if (Main.netMode == NetmodeID.Server && !PsychicPelletAuthority.IsRegistered(this))
            { Projectile.active = false; return true; }
            if ((uint)Projectile.owner >= Main.maxPlayers || !Main.player[Projectile.owner].active || Main.player[Projectile.owner].dead)
            { Projectile.Kill(); return true; }
            if (Main.netMode == NetmodeID.MultiplayerClient && !PelletAcknowledged
                && ++extraUnacknowledgedTicks >= 600) { Projectile.Kill(); return true; }
            // A barrier pellet in Saria's Psychic attack group keeps the attack
            // pellets' damage (PsychicPelletAuthority.TrySpawnInAttackGroup).
            int damage = IsPsychicPellet ? PsychicBaselineDamage : pelletAccount.Damage;
            Projectile.damage = Projectile.originalDamage = damage;
            Projectile.Fairy().TestingStaffDamageOverride = damage;
            if (!ExtraRecalling) return false;
            Projectile.timeLeft = PelletLifetime;
            Projectile.friendly = false; Projectile.velocity = Vector2.Zero; Projectile.scale = 0.5f;
            if (Projectile.numUpdates == 0)
            {
                Vector2 destination = Main.player[Projectile.owner].Center;
                Projectile.Center = PsychicPelletGroup.Approach(Projectile.Center, destination);
                if (Vector2.DistanceSquared(Projectile.Center, destination) < 64f)
                {
                    extraRecallFade = (byte)Math.Min(12, extraRecallFade + 1);
                    if (extraRecallFade == 1 && !Main.dedServ)
                    {
                        if (LocatorPelletFastPath.AdmitSound(LocatorPelletFastPath.RecallSound))
                            SoundEngine.PlaySound(SoundID.Item86, Projectile.Center);
                        if (LocatorPelletFastPath.NearView(Projectile, LocatorPelletFastPath.EmissionMargin))
                            PsychicShimmerDust.SpawnSetupFlash(Projectile.Center, 12f, 5);
                    }
                    if (extraRecallFade == 12 && Main.myPlayer == Projectile.owner)
                    {
                        FinishExtra(true); Projectile.Kill(); return true;
                    }
                }
            }
            Projectile.scale *= 1f - extraRecallFade / 12f;
            Projectile.alpha = extraRecallFade * 255 / 12;
            tailVisuals.Update(Projectile);
            return true;
        }

        private bool TryRecallFieldExtra(bool noTarget)
        {
            if (!IsGoverned || !pelletAccount.CanRecover || ExtraHit || ExtraRecalling
                || Projectile.owner != Main.myPlayer || (!noTarget && Projectile.timeLeft > 60)) return false;
            ExtraRecalling = true; Projectile.friendly = false; Projectile.velocity = Vector2.Zero;
            Projectile.timeLeft = PelletLifetime; Projectile.netUpdate = true;
            return true;
        }

        private void FinishExtra(bool recover)
        {
            if (!IsGoverned || extraFinished || Projectile.owner != Main.myPlayer) return;
            extraFinished = true;
            PsychicFieldNetworking.FinishPellet(this, recover && !ExtraHit);
        }
    }
}
