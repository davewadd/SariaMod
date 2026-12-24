using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.Creative;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Buffs;
using SariaMod.Items.zTalking;

namespace SariaMod.Items.Strange
{
    /// <summary>How she is. All of it follows from her sickness meter.</summary>
    internal enum SariaCondition : byte { Healthy, Wounded, CursedForm }

    // Her sickness meter and what it does to her. ChangeSickness and RefillByKill are the only ways to move it.
    // Hits only count while she moves on her own or is steered by her owner. In normal following she cannot be hurt.
    public partial class Saria
    {
        // A hit takes this much of the share of their life her owner would have lost by it.
        private const float HitShare = 0.6f;
        // She is badly wounded from the point where her owner gets the sickness, and better again a little above it.
        private const int WoundedAt = SicknessBarMax / 5, RecoversAt = SicknessBarMax / 4, ReturnsAt = SicknessBarMax * 3 / 4;
        private const int RefillPerKill = SicknessBarMax / 40, RefillPerBoss = SicknessBarMax / 4;
        // As long as a player is safe after a hit.
        private const int SafeTicks = 40, SafeTicksLong = 80;
        // The pause between two attacks while she is badly wounded.
        private const int WoundedAttackPause = 480;
        // Her meter never drops this much at once without a hit, see the natural decay.
        private const int LargestDecay = 24;

        private SariaCondition condition;
        private int safeTicks;
        private bool attackedLastTick, knowsSickness;

        internal SariaCondition Condition => condition;
        internal bool IsWounded => condition == SariaCondition.Wounded;

        /// <summary>Her meter ran empty: she cannot be hurt, called back or told anything until it has filled up again.</summary>
        internal bool InCursedForm => condition == SariaCondition.CursedForm;

        /// <summary>The Heal Ball does nothing for this player until she is back.</summary>
        internal static bool IgnoresHealBallOf(Player player) => player.Fairy().TryGetOwnedSaria(out Saria saria, out _) && saria.InCursedForm;

        /// <summary>Sleep, treats, biomes and hits. None of it reaches her in her cursed form.</summary>
        internal void ChangeSickness(int change)
        {
            if (!InCursedForm) SetSickness(SicknessBar + change);
        }

        private void SetSickness(int sickness)
        {
            if (Main.myPlayer != Projectile.owner) return;
            sickness = Math.Clamp(sickness, 0, SicknessBarMax);
            if (sickness == SicknessBar) return;
            SicknessBar = sickness;
            Projectile.netUpdate = true;
        }

        /// <summary>What she kills in her cursed form brings her back, a little at a time. A player does so at once.</summary>
        internal void RefillByKill(NPC killed)
        {
            if (InCursedForm) SetSickness(SicknessBar + (killed.boss ? RefillPerBoss : RefillPerKill));
        }

        internal void RefillByKilledPlayer()
        {
            if (InCursedForm) SetSickness(SicknessBarMax);
        }

        private void UpdateCondition(Player owner, bool isOwnerAuthority)
        {
            if (!isOwnerAuthority || IsTestSaria) return;
            SariaCondition next = condition;
            if (InCursedForm) { if (SicknessBar >= ReturnsAt) next = SariaCondition.Healthy; }
            else if (SicknessBar <= 0) next = SariaCondition.CursedForm;
            else if (SicknessBar > RecoversAt || owner.HasBuff(ModContent.BuffType<Soothing>())) next = SariaCondition.Healthy;
            else if (SicknessBar <= WoundedAt) next = SariaCondition.Wounded;
            if (next != condition) BeginCondition(next, owner);
            if (!InCursedForm) return;
            if (Main.GameUpdateCount % 30 == 0) SariaCurseWhip.Grow(this);
            // Nothing takes her away from there, not even the end of the bond that called her.
            if (!owner.dead && !owner.HasBuff(ModContent.BuffType<SariaBuff>())) owner.AddBuff(ModContent.BuffType<SariaBuff>(), 18000);
        }

        private void BeginCondition(SariaCondition next, Player owner)
        {
            bool wasCursed = InCursedForm;
            condition = next;
            Projectile.netUpdate = true;
            // What she was told before still counts once she is well again.
            if (next == SariaCondition.Wounded && roamOrder == SariaRoamOrder.Off) roamHome = Projectile.Center;
            if (next == SariaCondition.CursedForm)
            {
                if (Sleep) RequestLinkCableWake();
                Eating = 0;
                ChangeForm = 0;
                DropAttack();
                strolls = false;
                if (SariaTalking) SariaUISystem.CloseDialogue();
                RemoveFlashBarrier();
                SariaCurseWhip.Grow(this);
                SoundEngine.PlaySound(SoundID.Roar, Projectile.Center);
            }
            else if (wasCursed) owner.ClearBuff(ModContent.BuffType<Sickness>());
            BeginOrEndRoam();
        }

        // Also one that is only being charged, or letting go of the button would still fire it.
        private void DropAttack()
        {
            CancelHealBallUseForUI();
            ChannelAttack = 0;
            if (Projectile.ai[0] == 0f) return;
            Projectile.ai[0] = Projectile.ai[1] = 0f;
            Projectile.frame = Projectile.frameCounter = 0;
        }

        /// <summary>For the Feeling Rod and the tests: moves her meter so that she gets there, or back to full if she already is.</summary>
        internal void SetConditionForTesting(SariaCondition wanted)
        {
            int sickness = SicknessBarMax;
            if (wanted != condition && wanted == SariaCondition.CursedForm) sickness = 0;
            else if (wanted != condition && wanted == SariaCondition.Wounded) sickness = WoundedAt;
            SetSickness(sickness);
            UpdateCondition(Main.player[Projectile.owner], Main.myPlayer == Projectile.owner);
        }

        /// <summary>Very long pauses between the attacks of a badly wounded Saria.</summary>
        private void PaceWoundedAttacks(bool isOwnerAuthority)
        {
            bool attacks = Projectile.ai[0] != 0f;
            if (isOwnerAuthority && IsWounded && attackedLastTick && !attacks) CantAttackTimer = Math.Max(CantAttackTimer, WoundedAttackPause);
            attackedLastTick = attacks;
        }

        // --- Getting hit ---

        // A marker of the Link Cable is a way of steering her too.
        private bool CanBeHurt => !IsTestSaria && !InCursedForm && (FreeRoaming || _linkCableManual || _linkCableFollow)
            && _inWallTeleportTimer <= 0 && !IsInElectricBall && !IsTransforming && SicknessBar > 0;

        private void TakeHits(Player owner, bool isOwnerAuthority)
        {
            if (!isOwnerAuthority || !CanBeHurt) return;
            if (safeTicks > 0) { safeTicks--; return; }
            Rectangle body = GetDetectorBodyRect(Projectile.position, Projectile.width, Projectile.spriteDirection);
            body.Inflate(-2, -2);
            int damage = TouchedBy(owner, body);
            if (damage <= 0 && !ReflectsShots) damage = ShotBy(owner, body);
            if (damage <= 0) return;
            safeTicks = owner.longInvince ? SafeTicksLong : SafeTicks;
            ChangeSickness(-SicknessOfHit(owner, damage));
            SariaFreeRoamPlayer.Of(owner).Fought();
            ShowHurt();
        }

        private static int TouchedBy(Player owner, Rectangle body)
        {
            foreach (NPC npc in Main.npc)
            {
                if (!npc.active || npc.friendly || npc.damage <= 0 || owner.npcTypeNoAggro[npc.type]) continue;
                int slot = -1;
                float strength = 1f;
                Rectangle box = npc.Hitbox;
                NPC.GetMeleeCollisionData(body, npc.whoAmI, ref slot, ref strength, ref box);
                if (body.Intersects(box) && NPCLoader.CanHitPlayer(npc, owner, ref slot)) return (int)(npc.damage * strength);
            }
            return 0;
        }

        private static int ShotBy(Player owner, Rectangle body)
        {
            foreach (Projectile shot in Main.projectile)
                if (shot.active && shot.hostile && shot.damage > 0 && !OnlyWarns(shot) && shot.Colliding(shot.Hitbox, body) && ProjectileLoader.CanHitPlayer(shot, owner))
                    return DamageOfShot(shot);
            return 0;
        }

        // The lances and the sun dance of the Empress of Light show where they will be before they hurt (Projectile.CanDamage).
        private static bool OnlyWarns(Projectile shot) => ProjectileLoader.CanDamage(shot) == false
            || shot.type is ProjectileID.FairyQueenLance or ProjectileID.FairyQueenSunDance && shot.localAI[0] <= 60f;

        // The game strengthens hostile shots when they hit (Projectile.Damage). The damage of enemies already has it.
        private static int DamageOfShot(Projectile shot)
        {
            float strength = Main.GameModeInfo.EnemyDamageMultiplier;
            if (Main.GameModeInfo.IsJourneyMode)
            {
                var slider = CreativePowerManager.Instance.GetPower<CreativePowers.DifficultySliderPower>();
                if (slider.GetIsUnlocked()) strength = slider.StrengthMultiplierToGiveNPCs;
            }
            return (int)(shot.damage * strength) * 2;
        }

        /// <summary>The part of their life her owner would lose to this, after their armor.</summary>
        internal static float ShareOfLife(Player owner, int damage)
        {
            double taken = Math.Max(1.0, Main.CalculateDamagePlayersTake(damage, owner.statDefense) * (1f - owner.endurance));
            return (float)Math.Min(1.0, taken / Math.Max(1, owner.statLifeMax2));
        }

        internal static int SicknessOfHit(Player owner, int damage) => (int)Math.Ceiling(ShareOfLife(owner, damage) * HitShare * SicknessBarMax);

        private void ShowHurt()
        {
            if (Main.dedServ) return;
            SoundEngine.PlaySound(SoundID.FemaleHit, Projectile.Center);
            for (int i = 0; i < 8; i++)
                Dust.NewDust(Projectile.Center - new Vector2(10f, 18f), 20, 36, DustID.Blood, Main.rand.NextFloat(-2f, 2f), -1f);
        }

        // Everyone else sees a hit by what it did to her meter.
        private void ReceiveSickness(int sickness)
        {
            if (knowsSickness && SicknessBar - sickness > LargestDecay) ShowHurt();
            knowsSickness = true;
            SicknessBar = sickness;
        }
    }
}
