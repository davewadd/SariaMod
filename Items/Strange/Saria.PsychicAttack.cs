using Microsoft.Xna.Framework;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal int PsychicStoredPellets
        {
            get => Main.player[Projectile.owner].Fairy().StoredPower;
            set => Main.player[Projectile.owner].Fairy().StoredPower = value;
        }

        private PsychicPelletGroup cachedPsychicGroup;
        internal PsychicPelletGroup FindPsychicGroup()
        {
            if (cachedPsychicGroup != null
                && Psychic.IsCurrentProjectile(cachedPsychicGroup.Projectile, Projectile.owner, cachedPsychicGroup.Projectile.identity)
                && ReferenceEquals(cachedPsychicGroup.Projectile.ModProjectile, cachedPsychicGroup)
                && cachedPsychicGroup.SariaIdentity == Projectile.identity) return cachedPsychicGroup;
            cachedPsychicGroup = null;
            foreach (Projectile candidate in Main.projectile)
                if (candidate.active && candidate.owner == Projectile.owner
                    && candidate.ModProjectile is PsychicPelletGroup group
                    && group.SariaIdentity == Projectile.identity)
                    return cachedPsychicGroup = group;
            return null;
        }

        internal bool HasPendingPsychic()
        {
            foreach (Projectile candidate in Main.projectile)
                if (candidate.active && candidate.owner == Projectile.owner
                    && candidate.ModProjectile is Psychic psychic
                    && psychic.SariaIdentity == Projectile.identity && !psychic.HasBurst)
                    return true;
            return false;
        }

        internal bool CanBeginPsychicAttack()
        {
            if (ChannelAttack != 0) return true;
            PsychicPelletGroup group = FindPsychicGroup();
            if (HasPendingPsychic() || group?.HasIncoming == true) return false;
            if (group?.Firing == true) return false;
            if (!HasPsychicTargetInView()) return false;
            if (group == null || group.WaitingCount == 0 || group.WaitingForBatch || group.PrefersPsychic) return true;
            if (group.ReadyToRelease && !group.Firing) return true;
            return PsychicPelletGroup.IsManual(Main.player[Projectile.owner])
                && group.NormalCount < PsychicPelletGroup.MaximumPellets;
        }

        internal void BeginPsychicAttack()
        {
            if (Main.myPlayer != Projectile.owner || ChannelAttack != 0) return;
            PsychicPelletGroup group = FindPsychicGroup();
            group?.RefreshControlMode();
            if (group?.Firing == true) return;
            if (!HasPsychicTargetInView()) return;
            bool manual = PsychicPelletGroup.IsManual(Main.player[Projectile.owner]);
            // After a volley the next attack is a Psychic, which adds to what
            // gathered meanwhile; the attack after it releases them all.
            bool psychicFirst = group?.PrefersPsychic == true;
            bool release = !psychicFirst && group?.ReadyToRelease == true && !group.Firing;
            if (release) group.BeginVolley();
            if ((!manual && release) || HasPendingPsychic() || group?.HasIncoming == true) return;
            if (!manual && !psychicFirst && group?.WaitingCount > 0 && !group.WaitingForBatch) return;
            if (group != null && !release && !group.WaitingForBatch
                && group.NormalCount >= PsychicPelletGroup.MaximumPellets) return;

            SariaCursorNetworking.PublishLocalCursor(Projectile);
            int target = manual ? -1 : Psychic.FindCastTarget(Main.player[Projectile.owner], Projectile.Center);
            Vector2 castPosition;
            if (manual)
            {
                if (!TryGetPsychicManualPoint(out castPosition)) return;
            }
            else
            {
                if (target < 0) return;
                castPosition = Main.npc[target].Center;
            }
            int damage = SariaCombatExtensions.GetSariaDamage(Main.player[Projectile.owner]);
            int index = Projectile.NewProjectile(Projectile.GetSource_FromThis(), castPosition,
                Vector2.Zero, ModContent.ProjectileType<Psychic>(), damage, 0f,
                Projectile.owner, target + 1, Projectile.identity + 1);
            if (Main.projectile.IndexInRange(index) && Main.projectile[index].ModProjectile is Psychic psychic)
            {
                if (manual) psychic.SetManualCast();
                group?.ClearPsychicNext();
            }
        }

        // The owner's Saria in her Psychic form, if any (test Sarias excluded).
        // Barrier pellets for this owner join her attack group instead of flying
        // free (PsychicPelletAuthority.SpawnLocally).
        internal static Saria FindPsychicFormSaria(int owner)
        {
            if ((uint)owner >= Main.maxPlayers) return null;
            foreach (Projectile candidate in Main.projectile)
                if (candidate.active && candidate.owner == owner && candidate.ModProjectile is Saria saria
                    && saria.Transform == 0 && !saria.IsTransforming && !saria.IsTestSaria)
                    return saria;
            return null;
        }

        internal void SelectPsychicBaseTarget(bool hasManualTarget, ref bool foundTarget, ref Vector2 targetCenter, ref bool canSee)
        {
            if (Transform != 0 || ChannelAttack != 0 || hasManualTarget) return;
            SariaCursorNetworking.PublishLocalCursor(Projectile);
            int target = Psychic.FindCastTarget(Main.player[Projectile.owner], Projectile.Center);
            foundTarget = target >= 0;
            if (foundTarget) targetCenter = Main.npc[target].Center;
            canSee = foundTarget;
        }

        private bool HasPsychicTargetInView()
        {
            Player owner = Main.player[Projectile.owner];
            return PsychicPelletGroup.IsManual(owner)
                ? TryGetPsychicManualPoint(out Vector2 position) && Psychic.IsWithinAttackView(owner, position)
                : Psychic.FindTarget(owner, Projectile.Center) >= 0;
        }

        private bool TryGetPsychicManualPoint(out Vector2 position)
        {
            float nearest = Psychic.TargetRange * Psychic.TargetRange;
            bool found = false;
            position = Projectile.Center;
            foreach (Projectile candidate in Main.projectile)
            {
                if (!candidate.active || candidate.owner != Projectile.owner || candidate.ModProjectile is not ZtargetReal) continue;
                float distance = Vector2.DistanceSquared(Projectile.Center, candidate.Center);
                if (distance >= nearest) continue;
                position = candidate.Center;
                nearest = distance;
                found = true;
            }
            return found || SariaCursorNetworking.TryGetCursor(Projectile.owner, out position);
        }

        internal PsychicPelletGroup GetOrCreatePsychicGroup(Vector2 origin)
        {
            PsychicPelletGroup group = FindPsychicGroup();
            if (group != null || Main.myPlayer != Projectile.owner) return group;
            int index = Projectile.NewProjectile(Projectile.GetSource_FromThis(), origin,
                Vector2.Zero, ModContent.ProjectileType<PsychicPelletGroup>(), 0, 0f,
                Projectile.owner, Projectile.identity + 1);
            return Main.projectile.IndexInRange(index)
                ? Main.projectile[index].ModProjectile as PsychicPelletGroup : null;
        }
    }
}
