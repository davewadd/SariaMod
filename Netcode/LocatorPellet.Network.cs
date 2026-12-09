using System.IO;
using SariaMod.Netcode;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class LocatorPellet
    {
        internal ulong PelletWorld { get; private set; }
        internal ulong PelletTicket { get; private set; }
        internal uint PelletSession { get; private set; }
        internal bool PelletAcknowledged;
        private PsychicPelletAccount pelletAccount;
        internal bool IsGoverned => PelletTicket != 0;
        public override void OnSpawn(IEntitySource source) => PsychicPelletAuthority.InitializeLocal(this);

        // Terraria clears netUpdate at the start of each projectile update and
        // sends only what was flagged during it. A flag set from outside this
        // pellet's update (the attack group launching or arranging it, a Psychic
        // adding it, a packet handler) is cleared before it is ever sent, so the
        // request is kept here and raised again in PostAI.
        private bool ownerSyncRequested;

        internal void RequestOwnerSync()
        {
            if (Main.myPlayer != Projectile.owner) return;
            Projectile.netUpdate = true;
            ownerSyncRequested = true;
        }

        private void RaiseRequestedSync()
        {
            if (!ownerSyncRequested) return;
            ownerSyncRequested = false;
            if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
        }

        internal void InstallAccount(ulong world, PsychicPelletAccount account)
        {
            PelletWorld = world; PelletSession = account.OwnerSession; PelletTicket = account.Ticket;
            pelletAccount = account;
            // A barrier pellet in Saria's Psychic attack group (the account is
            // installed again when the authority acknowledges it, and on every
            // client that receives it) keeps its attack pellet state and damage.
            if (psychicPhase != 0 && groupIdentity >= 0) return;
            psychicPhase = 0;
            Projectile.damage = Projectile.originalDamage = account.Damage;
            Projectile.penetrate = 1; Projectile.localNPCHitCooldown = 7;
            if (ExtraRecalling) Projectile.friendly = false;
        }

        private void WriteAccount(BinaryWriter writer)
        {
            writer.Write(IsGoverned);
            if (!IsGoverned) return;
            writer.Write(PelletWorld); writer.Write(PelletSession); writer.Write(PelletTicket);
            writer.Write((byte)pelletAccount.Kind); writer.Write(pelletAccount.FieldId);
            writer.Write(pelletAccount.Damage); writer.Write(pelletAccount.CanRecover);
            writer.Write(ExtraHit); writer.Write(ExtraRecalling); writer.Write(extraRecallFade);
        }

        private void ReadAccount(BinaryReader reader)
        {
            if (!reader.ReadBoolean())
            {
                if (IsGoverned || (Main.netMode == NetmodeID.Server && PsychicPelletAuthority.ExpectsAccount(Projectile))) Projectile.active = false;
                return;
            }
            ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(); ulong ticket = reader.ReadUInt64();
            var kind = (PsychicPelletKind)reader.ReadByte(); ulong field = reader.ReadUInt64();
            int damage = reader.ReadInt32(); bool recover = reader.ReadBoolean();
            bool hit = reader.ReadBoolean(), recalling = reader.ReadBoolean(); byte fade = reader.ReadByte();
            if (ticket == 0 || session == 0 || damage <= 0 || kind > PsychicPelletKind.PsychicBonus
                || !PsychicFieldAuthority.AcceptWorld(world)
                || (IsGoverned && (PelletWorld != world || PelletSession != session || PelletTicket != ticket)))
            { Projectile.active = false; return; }
            ExtraHit |= hit; ExtraRecalling |= recalling; extraRecallFade = System.Math.Max(extraRecallFade, System.Math.Min((byte)12, fade));
            if (Main.netMode == NetmodeID.Server)
                PsychicPelletAuthority.ReceivePellet(this, world, session, ticket);
            else
            {
                InstallAccount(world, new PsychicPelletAccount(ticket, Projectile.owner, session, kind, field,
                    damage, recover, PsychicFieldAuthority.Tick));
                PelletAcknowledged = true;
            }
        }
    }
}
