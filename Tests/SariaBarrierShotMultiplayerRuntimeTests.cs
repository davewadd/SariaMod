using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckBarrierStaffMultiplayer()
    {
        var mod = new SariaMod.SariaMod();
        var instance = typeof(SariaMod.SariaMod).GetProperty("Instance", All);
        object oldInstance = instance.GetValue(null);
        instance.SetValue(null, mod);
        var staff = new TestingStaff();
        typeof(ModItem).GetProperty("Entity", All).SetValue(staff, new Item { type = ItemID.DirtBlock });
        Register(staff);
        var owner = NewOwner(); owner.LinkCable = false;
        typeof(Item).GetProperty("ModItem", All).SetValue(staff.Item, staff);
        owner.Player.inventory[0] = staff.Item;
        owner.Player.Center = new Vector2(400, 400);
        var boltTemplate = new BarrierTestBolt();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(boltTemplate, new Projectile { type = 602 });
        Register(boltTemplate);
        foreach (Projectile p in GameMain.projectile) p.active = false;
        foreach (NPC npc in GameMain.npc) npc.active = false;
        var saria = NewSaria(); GameMain.projectile[0] = saria.Projectile;
        var barrier = new FlashBarrier();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(barrier,
            new Projectile { active = true, type = 600, whoAmI = 20, identity = 75, owner = 0 });
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(barrier.Projectile, barrier);
        barrier.SetDefaults(); barrier.Projectile.ai[1] = saria.Projectile.identity;
        barrier.Projectile.Center = new Vector2(400, 400);
        GameMain.projectile[20] = barrier.Projectile; Register(barrier);

        var packets = new List<byte[]>();
        var starts = new Dictionary<ModPacket, long>();
        var getPacket = typeof(Mod).GetMethod("GetPacket", All);
        Func<Mod, int, ModPacket> createPacket = (_, capacity) =>
        {
            var ctor = typeof(ModPacket).GetConstructors(All).Single();
            var values = ctor.GetParameters().Select(p => Convert.ChangeType(p.Name == "capacity" ? 256 : 0, p.ParameterType)).ToArray();
            var packet = (ModPacket)ctor.Invoke(values);
            starts[packet] = packet.BaseStream.Position;
            return packet;
        };
        var sendPacket = typeof(ModPacket).GetMethod("Send", All);
        Action<ModPacket, int, int> capturePacket = (packet, _, _) =>
            packets.Add(((MemoryStream)packet.BaseStream).ToArray().Skip((int)starts[packet]).ToArray());
        var spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        int spawns = 0, snapshots = 0;
        bool failSpawn = false;
        FairyProjectile shotGlobal = null;
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> createShot =
            (source, position, velocity, type, damage, knockback, playerIndex, ai0, ai1) =>
            {
                spawns++;
                if (failSpawn) return GameMain.maxProjectiles;
                var bolt = new BarrierTestBolt();
                var shot = new Projectile { active = true, type = type, whoAmI = 30, identity = 32,
                    owner = playerIndex, damage = damage, knockBack = knockback, velocity = velocity, projUUID = -1 };
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(bolt, shot);
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(shot, bolt);
                bolt.SetDefaults(); shot.Center = position; shot.ai[0] = ai0; shot.ai[1] = ai1;
                shotGlobal = new FairyProjectile(); Register(shotGlobal);
                AttachBarrierShotGlobals(shot, shotGlobal);
                shotGlobal.OnSpawn(shot, source);
                GameMain.projectile[30] = shot;
                return 30;
            };
        var send = typeof(NetMessage).GetMethod("SendData", All);
        BarrierTransport captureSnapshot = (type, remote, ignore, _, index, _, _, _, _, _, _) =>
        { if (type == MessageID.SyncProjectile) { snapshots++; Check(remote == -1 && ignore == -1, "server snapshot includes firing player and observer"); } };
        HookEndpointManager.Add(getPacket, createPacket);
        HookEndpointManager.Add(sendPacket, capturePacket);
        HookEndpointManager.Add(spawn, createShot);
        HookEndpointManager.Add(send, captureSnapshot);
        void Deliver(byte[] payload, int sender = 0)
        {
            using var stream = new MemoryStream(payload);
            using var reader = new BinaryReader(stream);
            mod.HandlePacket(reader, sender);
        }
        try
        {
            foreach (int selection in new[] { 14, 15 })
            {
                packets.Clear();
                GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 0; GameMain.dedServ = false;
                owner.TestingStaffProjectileIndex = selection; owner.TestingStaffShootSpeed = 12;
                GameMain.screenPosition = Vector2.Zero; GameMain.mouseX = 700; GameMain.mouseY = 450;
                int before = spawns;
                bool nativeSpawn = staff.Shoot(owner.Player, new EntitySource_ItemUse_WithAmmo(owner.Player, owner.Player.HeldItem, 0),
                    owner.Player.Center, Vector2.Zero, 602, 80, 13f);
                Check(!nativeSpawn && spawns == before && packets.Count == 1,
                    "client sends one barrier-shot request and creates no local duplicate");
                byte[] request = packets[0];
                Check(request.Length == 28 && request[0] == 26 && request[1] == selection - 14
                    && BitConverter.ToUInt16(request, 26) == 1,
                    "production request matches its packet ID, schema and selected incoming/preview mode");
                Vector2 expectedPosition, expectedVelocity;
                using (var reader = new BinaryReader(new MemoryStream(request.Skip(2).ToArray())))
                { expectedPosition = new Vector2(reader.ReadSingle(), reader.ReadSingle()); expectedVelocity = new Vector2(reader.ReadSingle(), reader.ReadSingle()); }
                Deliver(request);
                Check(spawns == before, "clients never execute a server spawn request");
                GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255; GameMain.dedServ = true;
                int previousSnapshots = snapshots;
                Deliver(request);
                Projectile shot = GameMain.projectile[30];
                Check(spawns == before + 1 && snapshots == previousSnapshots + 1 && shot.netUpdate,
                    "server creates and broadcasts the requested barrier test shot exactly once");
                SariaBarrierShotNativeInspection.TraceSpawn(shot, expectedPosition, expectedVelocity, shotGlobal.TestingStaffDamageOverride);
                Check(shot.Center == expectedPosition && shot.velocity == expectedVelocity && shot.damage == 80
                    && shot.originalDamage == 80 && shot.knockBack == 13f && shotGlobal.TestingStaffDamageOverride == 80,
                    "server preserves aim, speed, item source and configured test damage");
                shot.ModProjectile.AI();
                if (selection == 14)
                {
                    Check(shot.owner == 255 && shot.hostile && !shot.friendly, "incoming test shot uses native server ownership and hostile allegiance");
                    shot.Center = barrier.Projectile.Center;
                    shotGlobal.AI(shot);
                    Check(barrier.Projectile.ai[0] == 250 && Get<ushort[]>(barrier, "impactSequences")[0] == 1,
                        "actual incoming server shot activates the core through the unchanged shared reflection path");
                    Check(shot.owner == 0 && shot.friendly && !shot.hostile && Get<int>(shotGlobal, "FlashBarrierTrailTicks") == 240
                        && packets.Any(p => p[0] == 25), "server reflection publishes ownership handoff and the full shimmer trail");
                }
                else
                {
                    Check(shot.owner == 0 && shot.friendly && !shot.hostile && Get<int>(shotGlobal, "FlashBarrierTrailTicks") == 240,
                        "reflected preview remains a friendly player shot with shimmer and does not need shield activation");
                }
                int validCount = spawns;
                Deliver(request, -1); Deliver(request, 255);
                owner.Player.dead = true; Deliver(request); owner.Player.dead = false;
                owner.Player.inventory[0] = new Item { type = ItemID.Wood }; Deliver(request); owner.Player.inventory[0] = staff.Item;
                for (int length = 1; length < request.Length; length++) Deliver(request.Take(length).ToArray());
                byte[] malformed = (byte[])request.Clone(); malformed[1] = 2; Deliver(malformed);
                foreach (int offset in new[] { 2, 6, 10, 14, 22 })
                { malformed = (byte[])request.Clone(); BitConverter.GetBytes(float.NaN).CopyTo(malformed, offset); Deliver(malformed); }
                malformed = (byte[])request.Clone(); BitConverter.GetBytes(-1).CopyTo(malformed, 18); Deliver(malformed);
                ushort aboveMaximum = (ushort)((int)typeof(TestingStaffUISystem).GetField("MaximumSpawnCount", All).GetRawConstantValue() + 1);
                foreach (ushort count in new ushort[] { 0, aboveMaximum, ushort.MaxValue })
                { malformed = (byte[])request.Clone(); BitConverter.GetBytes(count).CopyTo(malformed, 26); Deliver(malformed); }
                Check(spawns == validCount, "invalid sender, wrong held item, dead player, truncated request and invalid numeric fields cannot create shots");

                foreach (int count in new[] { 5, 950 })
                {
                    packets.Clear();
                    GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 0; GameMain.dedServ = false;
                    owner.TestingStaffSpawnCount = count;
                    int batchStart = spawns, syncStart = snapshots;
                    staff.Shoot(owner.Player, new EntitySource_ItemUse_WithAmmo(owner.Player, owner.Player.HeldItem, 0),
                        owner.Player.Center, Vector2.Zero, 602, 80, 13f);
                    Check(packets.Count == 1 && spawns == batchStart && BitConverter.ToUInt16(packets[0], 26) == count,
                        "a projectile batch travels in one request without local duplicates");
                    byte[] batch = packets[0];
                    GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255; GameMain.dedServ = true;
                    Deliver(batch);
                    Check(spawns == batchStart + count && snapshots == syncStart + count,
                        "server spawns and synchronizes the full selected batch: " + count);
                }
                owner.TestingStaffSpawnCount = 1;
            }
            failSpawn = true;
            int beforeFailedSpawn = snapshots;
            Deliver(packets[0]);
            Check(snapshots == beforeFailedSpawn, "exhausted projectile slots never broadcast the native failure sentinel as a real projectile");
        }
        finally
        {
            HookEndpointManager.Remove(send, captureSnapshot);
            HookEndpointManager.Remove(spawn, createShot);
            HookEndpointManager.Remove(sendPacket, capturePacket);
            HookEndpointManager.Remove(getPacket, createPacket);
            instance.SetValue(null, oldInstance);
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; GameMain.dedServ = true;
            foreach (Projectile p in GameMain.projectile) p.active = false;
        }
        Console.WriteLine("PASS: multiplayer Testing Staff request, server spawn, broadcast, real core reflection, shimmer handoff, preview and invalid-request rejection.");
    }
}
