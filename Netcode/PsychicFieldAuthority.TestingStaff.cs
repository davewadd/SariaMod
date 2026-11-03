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
        private static readonly uint[] staffSequences = new uint[Main.maxPlayers];
        private static readonly uint[] staffSessions = new uint[Main.maxPlayers];
        private static readonly bool[] staffGroups = new bool[Main.maxProjectiles + 1];
        private static int staffSceneGeneration;

        private static void ResetStaffFields()
        {
            Array.Clear(staffSequences, 0, staffSequences.Length);
            Array.Clear(staffSessions, 0, staffSessions.Length);
            Array.Clear(staffGroups, 0, staffGroups.Length);
            staffSceneGeneration = 0;
            PsychicFieldNetworking.ResetStaffFields();
        }

        private static bool AcceptStaffFieldRequest(ulong world, uint session, int owner, uint sequence)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || sequence == 0 || !IsCurrent(world, owner, session)
                || Main.player[owner].HeldItem.type != ModContent.ItemType<TestingStaff>()) return false;
            if (staffSessions[owner] != session) { staffSessions[owner] = session; staffSequences[owner] = 0; }
            if (sequence <= staffSequences[owner]) return false;
            staffSequences[owner] = sequence;
            return true;
        }

        // Testing Staff barriers give hit pellets from the staff allowance.
        internal static bool IsTestField(ulong id) => fields.TryGetValue(id, out var grant) && grant.Test.IsTest;

        internal static int TestSpiritCapacity(int count) => Math.Min(512, (Math.Clamp(count, 1, 999) + 2) / 3 * 80);

        internal static void IssueTest(ulong world, uint session, int owner, uint sequence, Vector2 center,
            int damage, int count, int spirits, byte team, int spacing, byte tileEffects)
        {
            if (count < 1 || count > 999 || spirits < 0 || spirits > 512 || team >= PsychicFieldRules.TeamCount
                || spacing < 0 || spacing > 2400 || damage < 0 || damage > 10000
                || tileEffects > TestingStaffFieldOptions.AllTiles
                || !float.IsFinite(center.X) || !float.IsFinite(center.Y) || center.X < 0 || center.Y < 0
                || center.X >= Main.maxTilesX * 16f || center.Y >= Main.maxTilesY * 16f
                || !AcceptStaffFieldRequest(world, session, owner, sequence)) return;
            IssueAcceptedTest(session, owner, center, damage, count, spirits, team, spacing, tileEffects);
        }

        // New tile effects for every placed test barrier of this owner and
        // session. The field's own sync carries the change to other clients.
        internal static void SetTestTileEffects(ulong world, uint session, int owner, uint sequence, byte tileEffects)
        {
            if (tileEffects > TestingStaffFieldOptions.AllTiles || !AcceptStaffFieldRequest(world, session, owner, sequence)) return;
            foreach (var grant in fields.Values)
            {
                if (grant.Owner != owner || grant.Session != session || !grant.Test.IsTest
                    || grant.Test.TileEffects == tileEffects) continue;
                grant.Test = grant.Test.WithTileEffects(tileEffects);
                if (grant.Field != null && grant.Field.ModProjectile is PsychicFieldProjectile field)
                {
                    field.InstallTest(grant.Test);
                    grant.Field.netUpdate = true;
                }
            }
        }

        private static void IssueAcceptedTest(uint session, int owner, Vector2 center,
            int damage, int count, int spirits, byte team, int spacing, byte tileEffects)
        {
            Update();
            int available = 0;
            for (int slot = 0; slot < Main.maxProjectiles; slot++) if (!Main.projectile[slot].active) available++;
            Array.Clear(staffGroups, 0, staffGroups.Length);
            foreach (var grant in fields.Values)
            {
                if (grant.Field == null) available--;
                if (grant.Test.IsTest) staffGroups[grant.Test.Group] = true;
            }
            count = Math.Min(count, Math.Min(available, Main.maxProjectiles - fields.Count));
            if (count <= 0) return;
            spirits = Math.Min(spirits, TestSpiritCapacity(count));
            int groups = (count + 2) / 3, columns = (int)Math.Ceiling(Math.Sqrt(count));
            int rows = (count + columns - 1) / columns, groupSlot = 1;
            PsychicFieldTestSettings settings = default;
            for (int i = 0; i < count && nextFieldId < ulong.MaxValue; i++)
            {
                if (i % 3 == 0)
                {
                    while (groupSlot < staffGroups.Length && staffGroups[groupSlot]) groupSlot++;
                    if (groupSlot == staffGroups.Length) break;
                    staffGroups[groupSlot] = true;
                    int bank = spirits / groups + (i / 3 < spirits % groups ? 1 : 0);
                    settings = new PsychicFieldTestSettings(team, (ushort)groupSlot, (byte)bank, nextFieldId + 1, tileEffects);
                }
                Vector2 position = center + new Vector2(i % columns - (columns - 1) * .5f, i / columns - (rows - 1) * .5f) * spacing;
                position = Vector2.Clamp(position, new Vector2(1), new Vector2(Main.maxTilesX * 16f - 1, Main.maxTilesY * 16f - 1));
                var grant = new PsychicFieldGrant { Id = ++nextFieldId, Owner = owner, Session = session,
                    CreatedTick = Tick, SariaIdentity = -1, Damage = Math.Max(1, damage), Position = position, Test = settings };
                fields.Add(grant.Id, grant);
                if (Main.netMode == NetmodeID.Server) PsychicFieldNetworking.SendGrant(grant);
                else if (!SpawnLocally(grant)) { Retire(grant.Id); break; }
            }
        }

        internal static void CloseTest(ulong world, uint session, int owner, uint sequence, int count)
        {
            if (count < 0 || count > 999 || !AcceptStaffFieldRequest(world, session, owner, sequence)) return;
            CloseAcceptedTest(session, owner, count);
        }

        private static void CloseAcceptedTest(uint session, int owner, int count)
        {
            Span<ulong> closing = stackalloc ulong[Main.maxProjectiles];
            int length = 0;
            foreach (var pair in fields)
                if (pair.Value.Owner == owner && pair.Value.Session == session && pair.Value.Test.IsTest)
                    closing[length++] = pair.Key;
            closing = closing.Slice(0, length); closing.Sort();
            if (count != 0) length = Math.Min(length, count);
            for (int i = 0; i < length; i++) Retire(closing[i]);
        }
    }
}
