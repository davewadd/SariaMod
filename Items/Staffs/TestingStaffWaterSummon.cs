using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public sealed class TestingStaffWaterSummon : WaterSummon, ITestingStaffSceneProjectile
    {
        public int TestGeneration { get; internal set; }
        public override void AI()
        {
            if (!IsExpiring && Main.player[Projectile.owner].active && !Main.player[Projectile.owner].dead)
                Projectile.timeLeft = System.Math.Max(1500, Projectile.timeLeft);
            base.AI();
        }
        public override void SendExtraAI(BinaryWriter writer) { base.SendExtraAI(writer); writer.Write(TestGeneration); }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            base.ReceiveExtraAI(reader); int generation = reader.ReadInt32();
            if (Main.netMode != NetmodeID.Server) TestGeneration = generation;
        }
        public override void Kill(int timeLeft)
        {
            base.Kill(timeLeft); PsychicFieldNetworking.PublishStaffRetirement(Projectile, TestGeneration);
        }
    }
}
