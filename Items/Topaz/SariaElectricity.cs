using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using SariaMod.Netcode.HookshotNetworking;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Topaz
{
    /// <summary>What all attacks of Saria's electric form have in common.</summary>
    internal static class SariaElectricity
    {
        // How hard her small bolts push an enemy.
        internal const float NudgeSpeed = 3f;
        private const int DustSize = 4;
        // How long the two kinds of dust can be seen, and which part of their speed they keep when they appear.
        private const float SparkTicks = 43f;
        private const float SparkSpeed = 1.4f;
        private const float BurstTicks = 155f;
        private const float BurstSpeed = 0.4f;

        /// <summary>
        /// The colors of her electricity, which come from the biome she is in and not from the buffs it gives.
        /// This looks for her, so ask once for each attack and not for each of its pieces.
        /// </summary>
        internal static (Color color, int spark, int burst) GetColors(Player player)
        {
            player.Fairy().TryGetOwnedSaria(out Saria saria, out _);
            if (saria?.SariaZoneSnow == true)
                return (Color.HotPink, ModContent.DustType<StaticDustNormalPink>(), ModContent.DustType<StaticDustPink>());
            if (player.HasBuff(ModContent.BuffType<Overcharged>()))
                return (Color.MediumOrchid, ModContent.DustType<StaticDustNormalPurple>(), ModContent.DustType<StaticDustPurple>());
            if (saria?.IsWeakElectricPlace == true)
                return (Color.Red, ModContent.DustType<StaticDustNormalRed>(), ModContent.DustType<StaticDustRed>());
            if (saria?.IsStrongElectricPlace == true)
                return (Color.DeepSkyBlue, ModContent.DustType<StaticDustNormalBlue>(), ModContent.DustType<StaticDustBlue>());
            return (Color.Yellow, ModContent.DustType<StaticDustNormal>(), ModContent.DustType<StaticDust>());
        }

        internal static void ThrowSpark(Vector2 position, int spark, Vector2 velocity) => ThrowDust(position, spark, velocity, SparkTicks * SparkSpeed);
        internal static void ThrowBurst(Vector2 position, int burst, Vector2 velocity) => ThrowDust(position, burst, velocity, BurstTicks * BurstSpeed);

        // Dust flies through tiles by itself. It only gets the speed that takes it up to the next one.
        private static void ThrowDust(Vector2 position, int type, Vector2 velocity, float reach)
        {
            Vector2 end = SariaLightningPlanner.FarthestClear(position, position + velocity * reach, DustSize);
            if (end != position) Dust.NewDustPerfect(position, type, (end - position) / reach);
        }

        // All pieces of a worm are one enemy, or an attack would run through its whole body.
        internal static int BodyOf(NPC npc) => (NpcFrozenController.FindLeader(npc) ?? npc).whoAmI;

        internal static void Electrify(Projectile source, NPC target)
        {
            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.AddBuff(BuffID.Electrified, 300);
            Main.player[source.owner].Fairy().AwardSariaXp(1);
        }

        // Small bolts also push it a little.
        internal static void Nudge(NPC target, Vector2 from)
            => Push(target, target.knockBackResist > 0f ? (target.Center - from).SafeNormalize(-Vector2.UnitY) * NudgeSpeed : Vector2.Zero);

        // Every electric hit stops the enemy, except bosses.
        internal static void Stop(NPC target) => Push(target, Vector2.Zero);

        // A client cannot move an enemy by itself, so the server gets told.
        internal static void Push(NPC target, Vector2 velocity)
        {
            if (NpcFrozenController.IsBossFamily(target)) return;
            target.velocity = velocity;
            HookshotSyncMessage.SendLaunchEnemy(target.whoAmI, velocity);
        }

        internal static Projectile FindProjectile(int owner, int identity)
            => Array.Find(Main.projectile, p => p.active && p.owner == owner && p.identity == identity);

        // Drawn with the lightning Terraria uses for the Vortex and Cultist bolts.
        internal static void Draw(SariaLightningArc arc, float age, Color color)
        {
            float brightness = arc.Brightness(age);
            if (brightness <= 0f) return;
            Color core = Color.White;
            color.A = core.A = 0;
            float width = arc.Thickness * (0.5f + 0.5f * brightness + arc.Burst(age));
            DrawLayer(arc, age, width * 0.7f, color * (0.5f * brightness));
            DrawLayer(arc, age, width * 0.45f, Color.Lerp(color, core, 0.4f) * (0.6f * brightness));
            DrawLayer(arc, age, width * 0.2f, core * (0.9f * brightness));
        }

        private static void DrawLayer(SariaLightningArc arc, float age, float width, Color color)
        {
            Texture2D texture = TextureAssets.Extra[33].Value;
            DelegateMethods.f_1 = 1f;
            float passed = 0f;
            foreach ((Vector2 from, Vector2 to) in arc.Pieces(age))
            {
                passed += Vector2.Distance(from, to);
                float strength = arc.FadesIn ? passed / arc.Length : 1f;
                DelegateMethods.c_1 = color * strength;
                Utils.DrawLaser(Main.spriteBatch, texture, from - Main.screenPosition, to - Main.screenPosition,
                    new Vector2(width * (0.4f + 0.6f * strength)), DelegateMethods.LightningLaserDraw);
            }
        }
    }
}
