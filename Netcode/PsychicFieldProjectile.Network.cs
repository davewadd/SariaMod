using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Netcode;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class PsychicFieldProjectile
    {
        internal ulong FieldId { get; private set; }
        internal ulong FieldWorld { get; private set; }
        internal uint OwnerSession { get; private set; }
        internal bool Acknowledged;
        internal PsychicFieldTestSettings Test { get; private set; }
        internal void InstallTest(PsychicFieldTestSettings settings) => Test = settings.Valid ? settings : default;
        internal ulong LinkGroupId { get; private set; }
        internal byte LinkMemberCount { get; private set; }
        internal byte VisualLayout { get; private set; } = byte.MaxValue;
        internal bool RetirementVisualCaptured;
        private uint visualAgeTick;
        private byte visualAge;
        internal byte VisualAge => (byte)Math.Min(72UL, (ulong)visualAge + unchecked(PsychicFieldAuthority.Tick - visualAgeTick));
        private uint unacknowledgedTicks;
        private Vector2 visualCenter;
        private bool hasVisualCenter;
        internal Vector2 DrawingCenter => hasVisualCenter ? visualCenter : Projectile.Center;

        public override void OnSpawn(IEntitySource source) => PsychicFieldAuthority.InitializeLocal(this);

        internal void InstallField(ulong world, uint session, ulong id, Vector2 center, int damage)
        {
            if (FieldWorld != world || OwnerSession != session || FieldId != id)
            {
                visualAge = 0; visualAgeTick = PsychicFieldAuthority.Tick;
                RetirementVisualCaptured = false;
            }
            FieldWorld = world; OwnerSession = session; FieldId = id;
            Projectile.Center = center;
            Projectile.velocity = Vector2.Zero;
            Projectile.damage = Projectile.originalDamage = damage;
            Projectile.localAI[0] = (float)id;
        }

        internal void UpdateNetworkVisual()
        {
            if (!hasVisualCenter) { visualCenter = Projectile.Center; hasVisualCenter = true; }
            else visualCenter = Vector2.Lerp(visualCenter, Projectile.Center, 0.3f);
            if (Main.netMode == NetmodeID.MultiplayerClient && Projectile.owner == Main.myPlayer
                && !Acknowledged && ++unacknowledgedTicks >= PsychicFieldRules.ReservationLifetime)
                Projectile.Kill();
        }

        internal void InstallLink(ulong group, byte members)
        {
            LinkGroupId = members >= 1 && members <= PsychicFieldRules.MaximumLinkedFields ? group : 0;
            LinkMemberCount = LinkGroupId != 0 ? members : (byte)0;
        }

        internal void InstallLayout(byte layout) => VisualLayout = layout < 5 ? layout : (byte)0;

        internal void InstallVisualAge(byte age)
        {
            visualAge = (byte)Math.Min(72, Math.Max((int)VisualAge, age));
            visualAgeTick = PsychicFieldAuthority.Tick;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(FieldWorld); writer.Write(OwnerSession); writer.Write(FieldId);
            writer.Write(LinkGroupId); writer.Write(LinkMemberCount);
            writer.Write(VisualLayout);
            Test.Write(writer);
            writer.Write(PsychicFieldAuthority.VisualAge(this));
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            ulong world = reader.ReadUInt64();
            uint session = reader.ReadUInt32();
            ulong id = reader.ReadUInt64();
            ulong group = reader.ReadUInt64();
            byte members = reader.ReadByte();
            byte layout = reader.ReadByte();
            PsychicFieldTestSettings test = PsychicFieldTestSettings.Read(reader);
            byte age = reader.ReadByte();
            if (Main.netMode == NetmodeID.Server)
                PsychicFieldAuthority.ReceiveField(this, world, session, id);
            else if (id != 0 && session != 0 && test.Valid && PsychicFieldAuthority.AcceptWorld(world))
            {
                InstallField(world, session, id, Projectile.Center, Projectile.damage);
                InstallTest(test);
                InstallLink(group, members);
                InstallLayout(layout);
                InstallVisualAge(age);
                Acknowledged = true;
                PsychicFieldSystem.InvalidateFields();
            }
        }
    }
}
