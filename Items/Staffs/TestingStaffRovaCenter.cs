using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public sealed class TestingStaffRovaCenter : RovaCenter, ITestingStaffSceneProjectile
    {
        public int TestGeneration => CenterEpochValue;
        public override string Texture => "SariaMod/Items/Ruby/RovaCenter";
        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults(); ProjectileID.Sets.DrawScreenCheckFluff[Type] = RovaBeam.BeamDrawScreenFluff;
        }
        public override void Kill(int timeLeft)
        {
            SuppressDespawnEruption = true;
            base.Kill(timeLeft); PsychicFieldNetworking.PublishStaffRetirement(Projectile, TestGeneration);
        }
    }
}
