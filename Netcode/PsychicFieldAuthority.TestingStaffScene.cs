using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    internal static partial class PsychicFieldAuthority
    {
        internal static bool ValidScene(Vector2 center, int water, int psychic, int rova, int spirits, byte team, int spacing, int damage)
            => water >= 0 && water <= 999 && psychic >= 0 && psychic <= 999 && rova >= 0 && rova <= 999
                && spirits >= 0 && spirits <= 512 && team < PsychicFieldRules.TeamCount && spacing >= 0 && spacing <= 2400
                && damage >= 0 && damage <= 10000 && float.IsFinite(center.X) && float.IsFinite(center.Y)
                && center.X >= 0 && center.Y >= 0 && center.X < Main.maxTilesX * 16f && center.Y < Main.maxTilesY * 16f;

        internal static Vector2 ScenePosition(Vector2 center, int index, int count, int spacing, float offset)
        {
            int columns = (int)Math.Ceiling(Math.Sqrt(count)), rows = (count + columns - 1) / columns;
            Vector2 position = center + new Vector2((index % columns - (columns - 1) * .5f) * spacing,
                (index / columns - (rows - 1) * .5f) * spacing + offset);
            return Vector2.Clamp(position, new Vector2(1), new Vector2(Main.maxTilesX * 16f - 1, Main.maxTilesY * 16f - 1));
        }

        internal static void IssueScene(ulong world, uint session, int owner, uint sequence, Vector2 center,
            int water, int psychic, int rova, int spirits, byte team, int spacing, int damage, byte tileEffects)
        {
            if (!ValidScene(center, water, psychic, rova, spirits, team, spacing, damage) || tileEffects > TestingStaffFieldOptions.AllTiles
                || !AcceptStaffFieldRequest(world, session, owner, sequence)) return;
            Update();
            int available = 0;
            for (int slot = 0; slot < Main.maxProjectiles; slot++) if (!Main.projectile[slot].active) available++;
            foreach (var grant in fields.Values) if (grant.Field == null) available--;
            // Account for each core's field/pulse or ring/beam/endpoint children.
            int admittedWater = Math.Min(water, Math.Max(0, available) / 3);
            available -= admittedWater * 3;
            int admittedRova = Math.Min(rova, Math.Max(0, available) / 4);
            available -= admittedRova * 4;
            int admittedFields = Math.Min(psychic, Math.Max(0, available));
            for (int kind = 0; kind < 2; kind++)
            {
                int count = kind == 0 ? admittedWater : admittedRova;
                for (int i = 0; i < count && staffSceneGeneration < int.MaxValue; i++)
                {
                    int generation = -++staffSceneGeneration;
                    int type = kind == 0 ? ModContent.ProjectileType<TestingStaffWaterSummon>() : ModContent.ProjectileType<TestingStaffRovaCenter>();
                    int slot = Projectile.NewProjectile(Main.player[owner].GetSource_ItemUse(Main.player[owner].HeldItem),
                        ScenePosition(center, i, count, spacing, kind == 0 ? -200 : 200), Vector2.Zero, type, damage, 0, owner);
                    if (!Main.projectile.IndexInRange(slot) || !Main.projectile[slot].active) break;
                    Projectile p = Main.projectile[slot];
                    if (p.ModProjectile is TestingStaffWaterSummon waterCore) waterCore.TestGeneration = generation;
                    if (p.ModProjectile is TestingStaffRovaCenter rovaCore) rovaCore.ConfigureStaffTest(generation, damage);
                    p.originalDamage = damage; p.netUpdate = true;
                    if (Main.netMode == NetmodeID.Server) NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, slot);
                }
            }
            if (admittedFields > 0) IssueAcceptedTest(session, owner, center, damage, admittedFields, spirits, team, spacing, tileEffects);
        }

        internal static void CloseScene(ulong world, uint session, int owner, uint sequence)
        {
            if (!AcceptStaffFieldRequest(world, session, owner, sequence)) return;
            CloseAcceptedTest(session, owner, 0);
            foreach (Projectile p in Main.projectile)
            {
                if (!p.active || p.owner != owner) continue;
                if (p.ModProjectile is TestingStaffWaterSummon water) water.BeginUnsummon();
                else if (p.ModProjectile is TestingStaffRovaCenter) p.Kill();
            }
        }
    }
}
