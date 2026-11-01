using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Netcode.SariaSoundSync;
using System;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;

namespace SariaMod.Netcode.FireSoundSync
{
    public enum FireSoundId : byte
    {
        Bomb = 1,
        Item116 = 2,
        Dragon = 3,
        IceBurst1 = 4,
        IceBurst2 = 5,
        EruptionBomb = 6,
        EruptionImpact = 7,
        MeteorBomb = 8,
        MeteorImpact = 9,
    }

    public static class FireSoundSyncMessage
    {
        // No engine instance cap: FireExplosionSoundLimiter decides by time and
        // distance instead, so far explosions cannot silence near ones.
        private static readonly SoundStyle ExplosionBombSound = new("SariaMod/Sounds/Bomb")
        {
            Identifier = "SariaMod:FireExplosionBomb",
            MaxInstances = 0
        };
        private static readonly SoundStyle ExplosionImpactSound = SoundID.Item116 with
        {
            Identifier = "SariaMod:FireExplosionImpact",
            MaxInstances = 0
        };

        internal static SoundStyle GetSoundStyle(FireSoundId soundId) => soundId switch
        {
            FireSoundId.Bomb => ExplosionBombSound,
            FireSoundId.Item116 => ExplosionImpactSound,
            FireSoundId.Dragon => SoundID.DD2_SkyDragonsFuryShot,
            FireSoundId.IceBurst1 => new SoundStyle("SariaMod/Sounds/IceBurst1"),
            FireSoundId.IceBurst2 => new SoundStyle("SariaMod/Sounds/IceBurst2"),
            FireSoundId.EruptionBomb => ExplosionBombSound with { Pitch = -0.35f, PitchVariance = 0.03f },
            FireSoundId.EruptionImpact => ExplosionImpactSound with { Pitch = -0.25f, PitchVariance = 0.03f, Volume = 0.85f },
            FireSoundId.MeteorBomb => ExplosionBombSound,
            FireSoundId.MeteorImpact => ExplosionImpactSound,
            _ => default
        };
        internal const byte PacketId = 249; // 250=Saria, 251=IceDome, 252=FrozenGore/TileGlow, 253=FrozenTimer, 254=Hookshot

        /// <summary>
        /// Sends a fire sound sync packet. Call this from the projectile owner.
        /// </summary>
        internal static void Write(ModPacket packet, Projectile projectile, FireSoundId soundId)
        {
            packet.Write(PacketId);
            packet.Write((byte)projectile.owner);
            packet.Write((short)projectile.identity);
            packet.Write((byte)soundId);
        }

        internal static void Receive(BinaryReader reader)
        {
            byte owner = reader.ReadByte();
            short identity = reader.ReadInt16();
            FireSoundId soundId = (FireSoundId)reader.ReadByte();

            PlaySound(owner, identity, soundId);
        }

        internal static void PlaySound(byte owner, short identity, FireSoundId soundId)
        {
            Projectile proj = null;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                if (Main.projectile[i].active
                    && Main.projectile[i].owner == owner
                    && Main.projectile[i].identity == identity
                    && ((Main.projectile[i].type == ModContent.ProjectileType<Explosion>())
                        || (Main.projectile[i].type == ModContent.ProjectileType<Explosion2>())
                        || (Main.projectile[i].type == ModContent.ProjectileType<Explosion3>())
                        || (Main.projectile[i].type == ModContent.ProjectileType<IceBurst>())))
                {
                    proj = Main.projectile[i];
                    break;
                }
            }

            if (proj == null)
                return;

            float pitchOffset = proj.ModProjectile is Explosion3 explosion ? explosion.SoundPitchOffset : 0f;
            PlayLocal(soundId, proj.Center, pitchOffset);
        }

        /// <summary>
        /// Plays a fire sound on this machine, through the explosion sound limiter.
        /// </summary>
        internal static void PlayLocal(FireSoundId soundId, Vector2 position, float pitchOffset = 0f)
        {
            SoundStyle style = GetSoundStyle(soundId);

            if (style != default && FireExplosionSoundLimiter.Admit(soundId, position))
                SoundEngine.PlaySound(pitchOffset == 0f ? style : style with { Pitch = style.Pitch + pitchOffset }, position);
        }
    }
}

