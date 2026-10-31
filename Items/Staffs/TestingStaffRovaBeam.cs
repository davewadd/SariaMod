using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public sealed class TestingStaffRovaBeam : RovaBeam, ITestingStaffSceneProjectile
    {
        public int TestGeneration => CenterEpochValue;
        public override string Texture => "SariaMod/Items/Ruby/RovaBeam";
        public override void Kill(int timeLeft)
        {
            base.Kill(timeLeft); PsychicFieldNetworking.PublishStaffRetirement(Projectile, TestGeneration);
        }
    }
}
