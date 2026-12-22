using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Dusts;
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
        // The colors her electric attack has always had for each state she can be in.
        internal static (Color color, int spark, int burst) GetCharge(Player player)
        {
            if (player.ZoneSnow)
                return (Color.HotPink, ModContent.DustType<StaticDustNormalPink>(), ModContent.DustType<StaticDustPink>());
            if (player.HasBuff(ModContent.BuffType<Overcharged>()))
                return (Color.MediumOrchid, ModContent.DustType<StaticDustNormalPurple>(), ModContent.DustType<StaticDustPurple>());
            if (player.HasBuff(ModContent.BuffType<StatRaise>()))
                return (Color.DeepSkyBlue, ModContent.DustType<StaticDustNormalBlue>(), ModContent.DustType<StaticDustBlue>());
            if (player.HasBuff(ModContent.BuffType<StatLower>()))
                return (Color.Red, ModContent.DustType<StaticDustNormalRed>(), ModContent.DustType<StaticDustRed>());
            return (Color.Yellow, ModContent.DustType<StaticDustNormal>(), ModContent.DustType<StaticDust>());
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
        // The points can be relative to an anchor in the world.
        internal static void Draw(SariaLightningArc arc, float age, Player player, Vector2 anchor = default)
        {
            float brightness = arc.Brightness(age);
            if (brightness <= 0f) return;
            Color color = GetCharge(player).color, core = Color.White;
            color.A = core.A = 0;
            float width = arc.Thickness * (0.5f + 0.5f * brightness + arc.Burst(age));
            DrawLayer(arc, age, anchor, width * 0.7f, color * (0.5f * brightness));
            DrawLayer(arc, age, anchor, width * 0.45f, Color.Lerp(color, core, 0.4f) * (0.6f * brightness));
            DrawLayer(arc, age, anchor, width * 0.2f, core * (0.9f * brightness));
        }

        private static void DrawLayer(SariaLightningArc arc, float age, Vector2 anchor, float width, Color color)
        {
            Texture2D texture = TextureAssets.Extra[33].Value;
            DelegateMethods.c_1 = color;
            DelegateMethods.f_1 = 1f;
            foreach ((Vector2 from, Vector2 to) in arc.Pieces(age))
                Utils.DrawLaser(Main.spriteBatch, texture, from + anchor - Main.screenPosition, to + anchor - Main.screenPosition,
                    new Vector2(width), DelegateMethods.LightningLaserDraw);
        }
    }
}
