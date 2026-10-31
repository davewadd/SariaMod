using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class OldPsychic : ModProjectile
    {
        internal const int FormationTicks = 12, HoldTicks = 45, ImplosionTicks = 12, FadeTicks = 20;
        internal const int BurstTick = FormationTicks + HoldTicks + ImplosionTicks;
        internal const int DurationTicks = BurstTick + FadeTicks;
        internal bool IsEmptyCast => false;
        internal int FadeStart => BurstTick;
        private readonly OldPsychicVisuals visuals = new();
        private int age, targetType = -1;
        private uint targetLifetime;
        private Vector2 targetSize = new(48f);
        public override string Texture => "SariaMod/Items/Strange/Locator";
        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("oldpsychic");
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = 1600;
        }
        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 48;
            Projectile.timeLeft = DurationTicks + 2;
            Projectile.friendly = Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.netImportant = true;
        }
        public override bool? CanDamage() => false;
        public override bool? CanCutTiles() => false;
        public override bool ShouldUpdatePosition() => false;

        public override void AI()
        {
            Projectile.damage = Projectile.originalDamage = 0;
            Projectile.knockBack = 0f;
            Projectile.velocity = Vector2.Zero;
            if (age == 0 && Main.myPlayer == Projectile.owner)
            {
                int nearest = -1;
                float distance = float.MaxValue;
                foreach (NPC npc in Main.npc)
                {
                    if (npc == null || !npc.active || npc.life <= 0 || !npc.CanBeChasedBy()) continue;
                    Vector2 closest = Vector2.Clamp(Projectile.Center, npc.position, npc.position + npc.Size);
                    if (Vector2.DistanceSquared(closest, Projectile.Center) > Psychic.AcquisitionRadius * Psychic.AcquisitionRadius) continue;
                    float candidate = Vector2.DistanceSquared(Projectile.Center, npc.Center);
                    if (candidate < distance) { nearest = npc.whoAmI; distance = candidate; }
                }
                Projectile.ai[0] = nearest + 1;
                targetType = nearest >= 0 ? Main.npc[nearest].type : -1;
                targetLifetime = nearest >= 0 ? Main.npc[nearest].GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime : 0;
                Projectile.netUpdate = true;
            }
            age++;
            int target = (int)Projectile.ai[0] - 1;
            if ((uint)target < Main.maxNPCs)
            {
                NPC npc = Main.npc[target];
                uint lifetime = npc.active ? npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime : 0;
                if (npc.active && npc.life > 0 && npc.type == targetType && (targetLifetime == 0 || targetLifetime == lifetime))
                {
                    targetLifetime = lifetime;
                    Projectile.Center = npc.Center;
                    targetSize = npc.Size;
                }
                else
                {
                    Projectile.ai[0] = 0;
                    if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
                }
            }
            visuals.Update(Projectile, age, targetSize);
            if (age > DurationTicks) Projectile.Kill();
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(age); writer.Write(targetType);
            writer.Write(targetSize.X); writer.Write(targetSize.Y);
            writer.Write(targetLifetime);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            int receivedAge = reader.ReadInt32(), receivedType = reader.ReadInt32();
            Vector2 size = new(reader.ReadSingle(), reader.ReadSingle());
            uint lifetime = reader.ReadUInt32();
            age = System.Math.Clamp(receivedAge, 0, DurationTicks); targetType = receivedType;
            targetSize = float.IsFinite(size.X) && float.IsFinite(size.Y) && size.X > 0f && size.Y > 0f
                ? Vector2.Min(size, new Vector2(4096f)) : new Vector2(48f);
            targetLifetime = lifetime;
            Projectile.timeLeft = System.Math.Max(1, DurationTicks + 2 - age);
        }
        public override bool PreDraw(ref Color lightColor) { visuals.Draw(Projectile, age, targetSize); return false; }
        public override void Kill(int timeLeft) => visuals.Clear();
    }
}

