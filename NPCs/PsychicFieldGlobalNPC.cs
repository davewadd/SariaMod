using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using SariaMod.Buffs;
using SariaMod.Items.Strange;
using SariaMod.Netcode;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.UI.Chat;

namespace SariaMod.NPCs
{
    public sealed class PsychicFieldGlobalNPC : GlobalNPC
    {
        public override bool InstancePerEntity => true;
        internal PsychicFieldMarks Marks { get; private set; }
        private readonly byte[] powers = new byte[PsychicFieldRules.TeamCount];
        private readonly uint[] lastRefresh = new uint[PsychicFieldRules.TeamCount];
        private readonly ushort[] durations = new ushort[PsychicFieldRules.TeamCount];
        private static readonly string[] powerLabels = { "0", "1", "2", "3", "4", "5", "6" };
        private static readonly Color[] teamColors = { Color.White, Color.Red, Color.LimeGreen,
            Color.DeepSkyBlue, Color.Yellow, Color.HotPink };
        private uint lifetime, lastSent;
        internal bool SummaryDirty { get; private set; }
        internal PsychicFieldMarks GetMarks() => Marks ??= new PsychicFieldMarks();

        internal void EnsureLifetime(NPC npc)
        {
            uint current = npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime;
            if (current == lifetime) return;
            lifetime = current;
            Marks?.Clear();
            Array.Clear(powers, 0, powers.Length);
            Array.Clear(durations, 0, durations.Length);
            Array.Clear(lastRefresh, 0, lastRefresh.Length);
            SummaryDirty = false;
            lastSent = 0;
        }

        internal int Power(int team)
            => (uint)team < powers.Length && Remaining(team) > 0 ? powers[team] : 0;

        private int Remaining(int team)
        {
            uint age = unchecked(PsychicFieldAuthority.Tick - lastRefresh[team]);
            return age < durations[team] ? durations[team] - (int)age : 0;
        }

        internal void RefreshSummary(NPC npc, uint tick)
        {
            Span<int> remaining = stackalloc int[PsychicFieldRules.TeamCount];
            if (Marks != null)
                for (int i = 0; i < Marks.Count; i++)
                {
                    PsychicFieldContribution entry = Marks[i];
                    uint age = unchecked(tick - entry.LastTouch);
                    if (age < PsychicFieldRules.MarkLifetime)
                        remaining[entry.Team] = Math.Max(remaining[entry.Team], (int)(PsychicFieldRules.MarkLifetime - age));
                }
            int highestPower = 0;
            bool any = false;
            for (int team = 0; team < powers.Length; team++)
            {
                byte power = (byte)(Marks?.Power(team) ?? 0);
                if (power != powers[team]) SummaryDirty = true;
                powers[team] = power;
                durations[team] = (ushort)remaining[team];
                lastRefresh[team] = tick;
                int buffType = PsychicFieldDebuff.ForTeam(team);
                if (power > 0)
                {
                    any = true;
                    highestPower = Math.Max(highestPower, power);
                    npc.buffImmune[buffType] = false;
                    int slot = npc.FindBuffIndex(buffType);
                    if (slot >= 0) npc.buffTime[slot] = remaining[team];
                    else if (CanInsertBuff(npc, buffType)) npc.AddBuff(buffType, remaining[team]);
                }
                else
                {
                    int slot = npc.FindBuffIndex(buffType);
                    if (slot >= 0) npc.DelBuff(slot);
                }
            }
            npc.GetGlobalNPC<FairyGlobalNPC>().psychicFieldPelletCount = highestPower;
            if (any && unchecked(tick - lastSent) >= 120) SummaryDirty = true;
        }

        private static bool CanInsertBuff(NPC npc, int buffType)
        {
            for (int i = 0; i < NPC.maxBuffs; i++)
                if (npc.buffType[i] == buffType || !Main.debuff[npc.buffType[i]]) return true;
            return false;
        }

        internal void WriteSummary(BinaryWriter writer)
        {
            int count = 0;
            for (int team = 0; team < powers.Length; team++) if (Power(team) > 0) count++;
            writer.Write((byte)count);
            for (int team = 0; team < powers.Length; team++)
                if (Power(team) > 0)
                { writer.Write((byte)team); writer.Write(powers[team]); writer.Write((ushort)Remaining(team)); }
        }

        internal void MarkSent() { SummaryDirty = false; lastSent = PsychicFieldAuthority.Tick; }

        internal static bool ReadSummary(BinaryReader reader, Span<byte> newPowers, Span<ushort> newTimes)
        {
            newPowers.Clear(); newTimes.Clear();
            int count = reader.ReadByte();
            if (count > PsychicFieldRules.MaximumMarkedTeams) return false;
            for (int i = 0; i < count; i++)
            {
                int team = reader.ReadByte(), power = reader.ReadByte(), time = reader.ReadUInt16();
                if (team >= PsychicFieldRules.TeamCount || power < 1 || power > 6 || time < 1 || time > 240
                    || newPowers[team] != 0) return false;
                newPowers[team] = (byte)power; newTimes[team] = (ushort)time;
            }
            return true;
        }

        internal void ApplySummary(NPC npc, uint generation, ReadOnlySpan<byte> newPowers, ReadOnlySpan<ushort> newTimes)
        {
            lifetime = generation;
            for (int i = 0; i < powers.Length; i++)
            {
                powers[i] = newPowers[i]; durations[i] = newTimes[i]; lastRefresh[i] = PsychicFieldAuthority.Tick;
                int buff = PsychicFieldDebuff.ForTeam(i), slot = npc.FindBuffIndex(buff);
                if (powers[i] > 0)
                {
                    npc.buffImmune[buff] = false;
                    if (slot >= 0) npc.buffTime[slot] = durations[i];
                    else npc.AddBuff(buff, durations[i], quiet: true);
                }
                else if (slot >= 0) npc.DelBuff(slot);
            }
        }

        public override void SendExtraAI(NPC npc, BitWriter bitWriter, BinaryWriter writer)
        {
            bool any = false;
            for (int team = 0; team < powers.Length; team++) any |= Power(team) > 0;
            bitWriter.WriteBit(any);
            if (!any) return;
            writer.Write(PsychicFieldAuthority.WorldSession);
            writer.Write(npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime);
            WriteSummary(writer);
        }

        public override void ReceiveExtraAI(NPC npc, BitReader bitReader, BinaryReader reader)
        {
            bool any = bitReader.ReadBit();
            if (!any)
            { Array.Clear(powers, 0, powers.Length); Array.Clear(durations, 0, durations.Length); return; }
            ulong world = reader.ReadUInt64(); uint generation = reader.ReadUInt32();
            Span<byte> newPowers = stackalloc byte[PsychicFieldRules.TeamCount];
            Span<ushort> newTimes = stackalloc ushort[PsychicFieldRules.TeamCount];
            if (ReadSummary(reader, newPowers, newTimes) && Main.netMode == NetmodeID.MultiplayerClient
                && generation != 0 && PsychicFieldAuthority.AcceptWorld(world)) ApplySummary(npc, generation, newPowers, newTimes);
        }

        public override void PostDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (lifetime == 0 || lifetime != npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime) return;
            int count = 0;
            for (int team = 0; team < powers.Length; team++) if (Power(team) > 0) count++;
            if (count == 0) return;
            using var measurement = global::SariaMod.Diagnostics.PsychicReserveDiagnostics.MeasureEnemyDrawing();
            Vector2 position = npc.Top - screenPos + new Vector2(-(count - 1) * 12f, -24f);
            Texture2D texture = TextureAssets.Buff[ModContent.BuffType<PsychicFieldDebuff>()].Value;
            for (int team = 0; team < powers.Length; team++)
            {
                int power = Power(team);
                if (power <= 0) continue;
                spriteBatch.Draw(texture, position, null, teamColors[team], 0f, texture.Size() * 0.5f,
                    0.65f, SpriteEffects.None, 0f);
                DrawPower(spriteBatch, power, position + new Vector2(5f, 0f));
                position.X += 24f;
            }
        }

        private static void DrawPower(SpriteBatch spriteBatch, int power, Vector2 position)
        {
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            string label = powerLabels[power];
            foreach (Vector2 direction in ChatManager.ShadowDirections)
                spriteBatch.DrawString(font, label, position + direction * 1.5f, Color.Black,
                    0f, Vector2.Zero, 0.7f, SpriteEffects.None, 0f);
            spriteBatch.DrawString(font, label, position, Color.White,
                0f, Vector2.Zero, 0.7f, SpriteEffects.None, 0f);
        }
    }
}
