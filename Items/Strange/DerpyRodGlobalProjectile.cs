using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Items.Strange
{
    public class DerpyRodGlobalProjectile : GlobalProjectile
    {
        public override bool InstancePerEntity => true;

        public bool IsDerpyRodProjectile;
        public DerpyRodAIMode SourceAIMode = DerpyRodAIMode.Stand;

        public override void SetDefaults(Projectile projectile)
        {
            IsDerpyRodProjectile = false;
            SourceAIMode = DerpyRodAIMode.Stand;
        }

        public override void OnSpawn(Projectile projectile, IEntitySource source)
        {
            if (source is EntitySource_Parent parentSource)
            {
                if (parentSource.Entity is NPC parentNPC)
                {
                    DerpyRodGlobalNPC derpyNPC = parentNPC.GetGlobalNPC<DerpyRodGlobalNPC>();
                    if (derpyNPC.AIMode == DerpyRodAIMode.Follow
                        && DerpyRodGlobalNPC.IsFollowMovementTargetActive)
                    {
                        // A follow slot is movement-only. This also covers NPC
                        // AIs whose attack branch does not consult line of sight.
                        projectile.active = false;
                        return;
                    }

                    if (derpyNPC.UsesFriendlyProjectiles(parentNPC))
                        MarkAsFriendly(projectile, derpyNPC.AIMode);
                }
                else if (parentSource.Entity is Projectile parentProjectile)
                {
                    DerpyRodGlobalProjectile parentGlobal = parentProjectile.GetGlobalProjectile<DerpyRodGlobalProjectile>();
                    if (parentGlobal.IsDerpyRodProjectile)
                        MarkAsFriendly(projectile, parentGlobal.SourceAIMode);
                }
            }
        }

        public override void PostAI(Projectile projectile)
        {
            if (IsDerpyRodProjectile)
                ApplyFriendlyFlags(projectile);
        }

        public override bool? CanHitNPC(Projectile projectile, NPC target)
        {
            if (!IsDerpyRodProjectile)
                return null;

            if (SourceAIMode == DerpyRodAIMode.Follow)
                return target.active && !IsFriendlyTarget(target);
            if (SourceAIMode == DerpyRodAIMode.Ignore)
                return target.active && IsFriendlyTarget(target);
            if (SourceAIMode == DerpyRodAIMode.AttackAndDefend)
                return target.active && IsGuardTarget(target);

            return false;
        }

        public override bool CanHitPlayer(Projectile projectile, Player target)
        {
            return !IsDerpyRodProjectile;
        }

        public override void SendExtraAI(
            Projectile projectile,
            BitWriter bitWriter,
            BinaryWriter binaryWriter)
        {
            bitWriter.WriteBit(IsDerpyRodProjectile);
            if (IsDerpyRodProjectile)
                binaryWriter.Write((byte)SourceAIMode);
        }

        public override void ReceiveExtraAI(
            Projectile projectile,
            BitReader bitReader,
            BinaryReader binaryReader)
        {
            IsDerpyRodProjectile = bitReader.ReadBit();
            SourceAIMode = IsDerpyRodProjectile
                ? (DerpyRodAIMode)binaryReader.ReadByte()
                : DerpyRodAIMode.Stand;

            if (IsDerpyRodProjectile)
                ApplyFriendlyFlags(projectile);
        }

        private void MarkAsFriendly(Projectile projectile, DerpyRodAIMode aiMode)
        {
            IsDerpyRodProjectile = true;
            SourceAIMode = aiMode;
            ApplyFriendlyFlags(projectile);
        }

        private static void ApplyFriendlyFlags(Projectile projectile)
        {
            projectile.friendly = true;
            projectile.hostile = false;
            projectile.npcProj = false;
        }

        private static bool IsFriendlyTarget(NPC npc)
        {
            return npc.friendly || npc.type == NPCID.TargetDummy;
        }

        private static bool IsGuardTarget(NPC npc)
        {
            return npc.type == NPCID.TargetDummy || !IsFriendlyTarget(npc);
        }

    }
}
