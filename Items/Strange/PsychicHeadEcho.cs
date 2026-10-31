using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Mirrors its parent cast on a segmented enemy's head without another attack.
    public sealed class PsychicHeadEcho : ModProjectile
    {
        private readonly PsychicVisuals visuals = new();
        private Psychic parent;
        private NPC head;
        private int headType = -1, age;
        private uint headLifetime;
        private bool detached;
        private Vector2 targetSize = new(48f);
        public override string Texture => "SariaMod/Items/Strange/Locator";

        public override void SetStaticDefaults()
            => Terraria.ID.ProjectileID.Sets.DrawScreenCheckFluff[Type] = 1600;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 2;
            Projectile.friendly = Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.netImportant = true;
            Projectile.timeLeft = Psychic.BurstTick + (int)Psychic.FadeTicks + 4;
        }

        public override bool? CanDamage() => false;
        public override bool? CanHitNPC(NPC target) => false;
        public override bool? CanCutTiles() => false;
        public override bool ShouldUpdatePosition() => false;

        public override void OnSpawn(IEntitySource source)
        {
            if (source is EntitySource_Parent { Entity: Projectile p } && p.ModProjectile is Psychic cast)
            { parent = cast; age = cast.Age; }
            CaptureHead();
        }

        private void CaptureHead()
        {
            int index = (int)Projectile.ai[0] - 1;
            if ((uint)index >= Main.maxNPCs) return;
            NPC candidate = Main.npc[index];
            if (!candidate.active || candidate.life <= 0 || headType >= 0 && candidate.type != headType) return;
            uint lifetime = candidate.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime;
            if (headLifetime != 0 && lifetime != 0 && headLifetime != lifetime)
            { detached = true; Projectile.ai[0] = 0; return; }
            head = candidate;
            headType = candidate.type;
            if (lifetime != 0) headLifetime = lifetime;
            targetSize = candidate.Size;
        }

        public override void AI()
        {
            Projectile.damage = Projectile.originalDamage = 0;
            Projectile.friendly = Projectile.hostile = false;
            Projectile.velocity = Vector2.Zero;
            int parentIdentity = (int)Projectile.ai[1] - 1;
            if (parent == null || !Psychic.IsCurrentProjectile(parent.Projectile, Projectile.owner, parentIdentity)
                || !ReferenceEquals(parent.Projectile.ModProjectile, parent))
            {
                parent = null;
                foreach (Projectile p in Main.projectile)
                    if (Psychic.IsCurrentProjectile(p, Projectile.owner, parentIdentity) && p.ModProjectile is Psychic cast)
                    { parent = cast; break; }
            }
            age = parent != null ? parent.Age : age + 1;
            if (!detached)
            {
                if (head == null) CaptureHead();
                if (head != null && head.active && head.life > 0 && head.type == headType
                    && ReferenceEquals(Main.npc[head.whoAmI], head)
                    && (headLifetime == 0 || head.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime == 0
                        || head.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime == headLifetime))
                {
                    if (headLifetime == 0) headLifetime = head.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime;
                    Projectile.Center = head.Center;
                    targetSize = head.Size;
                }
                else if (head != null) { detached = true; Projectile.ai[0] = 0; }
            }
            visuals.Update(Projectile, age, targetSize);
            Projectile.timeLeft = Math.Max(1, Psychic.BurstTick + (int)Psychic.FadeTicks + 4 - age);
            if (age >= Psychic.BurstTick + Psychic.FadeTicks + 4) Projectile.Kill();
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(age); writer.Write(headType); writer.Write(headLifetime); writer.Write(detached);
            writer.Write(targetSize.X); writer.Write(targetSize.Y);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            age = reader.ReadInt32(); headType = reader.ReadInt32(); headLifetime = reader.ReadUInt32(); detached = reader.ReadBoolean();
            targetSize = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            head = null;
            if (!detached) CaptureHead();
        }

        public override bool PreDraw(ref Color lightColor) { visuals.Draw(Projectile, age, targetSize); return false; }
        public override void Kill(int timeLeft) => visuals.Clear();
    }
}
