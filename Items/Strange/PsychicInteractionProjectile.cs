using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // One owner-spawned visual carries both locations through the normal
    // projectile channel, so observers see the same interaction once.
    public sealed class PsychicInteractionProjectile : ModProjectile
    {
        public override string Texture => "SariaMod/Items/Strange/Ztarget2";
        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 2;
            Projectile.timeLeft = 10;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.hide = true;
        }
        public override bool? CanDamage() => false;
        public override bool? CanCutTiles() => false;
        public override bool ShouldUpdatePosition() => false;
        internal static void Spawn(Projectile saria, Vector2 cursor)
        {
            if (Main.myPlayer != saria.owner) return;
            Vector2 sneezeSpot = saria.Center + new Vector2(saria.spriteDirection > 0 ? 3f : -12f, -10f);
            Projectile.NewProjectile(saria.GetSource_FromThis(), sneezeSpot,
                Vector2.Zero, ModContent.ProjectileType<PsychicInteractionProjectile>(), 0, 0f, saria.owner, cursor.X, cursor.Y);
        }
        public override void AI()
        {
            if (Projectile.localAI[0]++ != 0 || Main.dedServ) return;
            Vector2 cursor = new Vector2(Projectile.ai[0], Projectile.ai[1]);
            for (int i = 0; i < 16; i++)
            {
                Vector2 direction = (MathHelper.TwoPi * i / 16f).ToRotationVector2();
                Dust head = Dust.NewDustPerfect(Projectile.Center + direction * new Vector2(14f, 8f),
                    DustID.PinkTorch, direction * 0.5f, 120, Color.HotPink, 0.9f);
                head.noGravity = true;
                Dust burst = Dust.NewDustPerfect(cursor, DustID.PinkTorch, direction * 1.6f, 100, Color.HotPink, 1.1f);
                burst.noGravity = true;
            }
            SoundEngine.PlaySound(SoundID.Item4 with { Volume = 0.28f, Pitch = 0.5f, MaxInstances = 3 }, cursor);
        }
    }
}
