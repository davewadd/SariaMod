using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using MonoMod.RuntimeDetour.HookGen;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private delegate void BarrierTransport(int type, int remote, int ignore, Terraria.Localization.NetworkText text,
        int number, float number2, float number3, float number4, int number5, int number6, int number7);

    private static void CheckBarrierMultiplayerLifecycle()
    {
        FlashBarrier Create()
        {
            var value = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(value,
                new Projectile { active = true, owner = 0, whoAmI = 20, identity = 75, type = 600 });
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(value.Projectile, value);
            value.SetDefaults(); value.Projectile.ai[1] = 19;
            return value;
        }
        byte[] Encode(FlashBarrier value)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            value.SendExtraAI(writer); return stream.ToArray();
        }
        void Decode(FlashBarrier value, byte[] bytes)
        {
            using var stream = new MemoryStream(bytes); using var reader = new BinaryReader(stream);
            value.ReceiveExtraAI(reader);
            Check(stream.Position == stream.Length, "lifecycle and impact snapshot consumes the full payload");
        }
        foreach (Projectile p in GameMain.projectile) p.active = false;
        var owner = NewOwner(); owner.LinkCable = false;
        var saria = NewSaria(); GameMain.projectile[0] = saria.Projectile;
        var server = Create(); GameMain.projectile[20] = server.Projectile;
        GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
        for (int tick = 0; tick < 220; tick++) server.AI();
        byte[] ready = Encode(server);
        int sends = 0;
        var send = typeof(NetMessage).GetMethod("SendData", All);
        BarrierTransport capture = (type, _, _, _, index, _, _, _, _, _, _) =>
        { if (type == MessageID.SyncProjectile && index == 20) sends++; };
        HookEndpointManager.Add(send, capture);
        try
        {
            new FlashBarrierSynchronization().PostUpdateProjectiles();
            int before = sends;
            // Impact occurs after the barrier's native update already finished.
            Call(server, "OnProjectileReflection", server.Projectile.Center + new Vector2(40, 0), -Vector2.UnitX);
            server.Projectile.netUpdate = false; // Native Update resets this flag.
            new FlashBarrierSynchronization().PostUpdateProjectiles();
            Check(sends == before + 1, "impact is published after all projectiles, independent of native netUpdate resets");
            byte[] activated = Encode(server);
            var observer = Create(); var controllingPlayer = Create(); var missedCycle = Create();
            GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
            Decode(observer, ready);
            Decode(missedCycle, ready); missedCycle.AI();
            saria.Projectile.active = false;
            for (int tick = 0; tick < 20; tick++) observer.AI();
            saria.Projectile.active = true;
            observer.AI();
            Check(Get<int>(observer, "setupShimmerTick") >= 180,
                "late observer and delayed parent packet cannot replay a completed startup");
            Decode(observer, activated); Decode(controllingPlayer, activated);
            observer.AI(); GameMain.myPlayer = 0; controllingPlayer.AI();
            Check(observer.Projectile.ai[0] == 250 && controllingPlayer.Projectile.ai[0] == 250
                && saria.FlashCooldownTimer > 1790, "owner and observer get the same expansion and Saria recharge state");
            Check(Get<ushort[]>(observer, "impactSequences")[0] == 1,
                "observing client receives the first impact rather than only the core expansion");
            for (int tick = 0; tick < 80; tick++) observer.AI();
            int elapsed = Get<int>(observer, "networkPhaseAge");
            Decode(observer, activated);
            Check(Get<int>(observer, "networkPhaseAge") == elapsed,
                "duplicate snapshots cannot rewind the ongoing guard presentation");
            Decode(observer, ready);
            Check(observer.Projectile.ai[0] > 0f && Get<ushort[]>(observer, "impactSequences")[0] == 1,
                "older core snapshot cannot restart startup or erase impact state");
            GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
            server.Projectile.ai[0] = 0f; // Native header from a stale owner packet.
            Decode(server, ready);
            Check(server.Projectile.ai[0] == 250f && Get<ushort[]>(server, "impactSequences")[0] == 1,
                "client snapshot cannot overwrite the server's current guard phase or impact events");
            for (int tick = 0; tick < 250; tick++) server.AI();
            Check(server.Projectile.ai[0] == -1f && server.Projectile.width == 260 && Get<bool>(server, "IsProtecting"),
                "server enters closing at the normal duration while keeping expanded protection");
            byte[] closing = Encode(server);
            Check(closing.Length == 96, "closing protection uses the existing lifecycle payload without extra network fields");
            GameMain.netMode = NetmodeID.MultiplayerClient;
            Decode(observer, closing); observer.AI();
            Check(observer.Projectile.ai[0] == -1f && observer.Projectile.width == 260 && Get<bool>(observer, "IsProtecting"),
                "clients receive the same expanded closing protection");
            int finishTicks = (int)typeof(SariaMod.Dusts.PsychicShimmerDust).GetField("FinishDuration", All).GetRawConstantValue();
            GameMain.netMode = NetmodeID.Server;
            for (int tick = 1; tick < finishTicks; tick++)
            {
                server.AI();
                Check(Get<bool>(server, "IsProtecting") && server.Projectile.width == 260,
                    "dedicated server reflects through every remaining closing tick without a visual clock");
            }
            GameMain.netMode = NetmodeID.MultiplayerClient;
            Decode(observer, Encode(server));
            Check(Get<bool>(observer, "IsProtecting"), "late closing snapshot retains protection before the expiry tick");
            observer.AI();
            Check(!Get<bool>(observer, "IsProtecting") && observer.Projectile.width == 88,
                "observer expires the closing shield at the synchronized boundary");
            Decode(observer, closing); observer.AI();
            Check(!Get<bool>(observer, "IsProtecting"), "duplicate closing snapshot cannot restore expired protection");
            GameMain.netMode = NetmodeID.Server;
            server.AI();
            Check(!Get<bool>(server, "IsProtecting") && server.Projectile.width == 88,
                "server stops reflection when the closing visual is gone");
            GameMain.netMode = NetmodeID.MultiplayerClient;
            var afterClosing = Create(); Decode(afterClosing, Encode(server)); afterClosing.AI();
            Check(!Get<bool>(afterClosing, "IsProtecting") && afterClosing.Projectile.width == 88,
                "late join during recharge cannot revive the closing shield");
            GameMain.netMode = NetmodeID.Server;
            for (int tick = 0; tick < 1550 - finishTicks; tick++) server.AI();
            Check(server.Projectile.ai[0] == 0f && Get<int>(server, "rechargeTicks") == 0,
                "server restores core after the same thirty-second recharge");
            GameMain.netMode = NetmodeID.MultiplayerClient;
            Decode(observer, Encode(server)); observer.AI();
            Check(Get<int>(observer, "setupShimmerTick") <= 2, "actual recharge gets a fresh setup on observers");
            Decode(missedCycle, Encode(server));
            Check(Get<int>(missedCycle, "networkPhaseAge") <= 1,
                "new recharge generation resets its clock even if that client missed the intervening phases");
            missedCycle.AI();
            Check(Get<int>(missedCycle, "setupShimmerTick") <= 2,
                "new recharge generation also restarts the actual setup presentation after missed phases");
            CheckReflectionHandoff();
        }
        finally
        {
            HookEndpointManager.Remove(send, capture);
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            foreach (Projectile p in GameMain.projectile) p.active = false;
        }
        Console.WriteLine("PASS: authoritative barrier lifecycle, late observer, delayed parent, repeated snapshots and reflected projectile handoff.");
    }

    private static void CheckReflectionHandoff()
    {
        var existing = new Projectile { active = true, type = ProjectileID.HarpyFeather, owner = 255,
            identity = 17, whoAmI = 81, hostile = true, friendly = false, projUUID = -1 };
        var unrelated = new Projectile { active = true, owner = 0, identity = 17, whoAmI = 82 };
        AttachBarrierShotGlobals(existing, new FairyProjectile());
        GameMain.projectile[81] = existing; GameMain.projectile[82] = unrelated;
        byte[] packet;
        using (var stream = new MemoryStream())
        {
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)255); writer.Write(17); writer.Write((int)ProjectileID.HarpyFeather);
            writer.Write((byte)0); writer.Write(76); packet = stream.ToArray();
        }
        Check(packet.Length == 14, "reflection handoff field sizes match the production packet schema");
        void Deliver()
        { using var stream = new MemoryStream(packet); using var reader = new BinaryReader(stream); FlashBarrierReflectionNetworking.HandlePacket(reader); }
        GameMain.netMode = NetmodeID.Server; Deliver();
        Check(existing.owner == 255, "server rejects client-authored reflected-projectile handoffs");
        GameMain.netMode = NetmodeID.MultiplayerClient; Deliver(); Deliver();
        Check(existing.owner == 0 && existing.identity == 76 && unrelated.identity == 17 && unrelated.active,
            "authoritative handoff reuses the hostile entity without replacing another owner's shot or duplicating it");
        var source = new FairyProjectile();
        Set(source, "FlashBarrierReflected", true); Set(source, "FlashBarrierTrailTicks", 240);
        existing.tileCollide = false; existing.timeLeft = 200;
        using var data = new MemoryStream(); using var payload = new MemoryStream();
        var bits = new BitWriter(); using var binary = new BinaryWriter(payload);
        source.SendExtraAI(existing, bits, binary);
        using var combined = new BinaryWriter(data); bits.Flush(combined); combined.Write(payload.ToArray());
        data.Position = 0; using var reader2 = new BinaryReader(data); var readerBits = new BitReader(reader2);
        var clientGlobal = new FairyProjectile(); var late = new Projectile { hostile = true };
        clientGlobal.ReceiveExtraAI(late, readerBits, reader2);
        Check(late.friendly && !late.hostile && !late.tileCollide && late.timeLeft == 200
            && Get<int>(clientGlobal, "FlashBarrierTrailTicks") == 240,
            "native reflected snapshot restores allegiance, collision, lifetime and shimmer trail on a late observer");
    }

    private static void CheckObserverBarrierShimmer(Action advanceDust, List<Dust> spawned, Func<int> magicCount)
    {
        var owner = NewOwner(); owner.LinkCable = false; owner.Player.Center = new Vector2(800, 800);
        var saria = NewSaria(); GameMain.projectile[0] = saria.Projectile;
        FlashBarrier Create()
        {
            var value = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(value,
                new Projectile { active = true, owner = 0, type = 600, identity = 75 });
            value.SetDefaults(); value.Projectile.ai[1] = saria.Projectile.identity;
            return value;
        }
        void Copy(FlashBarrier source, FlashBarrier destination)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            source.SendExtraAI(writer); stream.Position = 0;
            using var reader = new BinaryReader(stream); destination.ReceiveExtraAI(reader);
        }
        var server = Create();
        var openingObserver = Create();
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        Copy(server, openingObserver); openingObserver.AI();
        int openingSounds = magicCount();
        object openingPattern = Get<object>(openingObserver, "shimmerPattern");
        GameMain.netMode = NetmodeID.Server; server.AI();
        GameMain.netMode = NetmodeID.MultiplayerClient;
        Copy(server, openingObserver); openingObserver.AI();
        Check(magicCount() == openingSounds && ReferenceEquals(openingPattern, Get<object>(openingObserver, "shimmerPattern")),
            "first server acknowledgment preserves the initial setup particles and never repeats startup audio");
        openingObserver.Kill(0);
        GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
        for (int i = 0; i < 220; i++) server.AI();
        var observer = Create();
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        int before = spawned.Count, soundBefore = magicCount();
        Copy(server, observer); observer.AI();
        Check(spawned.Count == before && magicCount() == soundBefore,
            "completed startup snapshot does not restart the small core's shimmer or audio");
        for (int side = 0; side < 2; side++)
        {
            GameMain.netMode = NetmodeID.Server;
            Vector2 direction = side == 0 ? Vector2.UnitX : -Vector2.UnitX;
            Call(server, "OnProjectileReflection", server.Projectile.Center + direction * (side == 0 ? 44 : 130), -direction * 8);
            GameMain.netMode = NetmodeID.MultiplayerClient;
            Copy(server, observer);
            for (int i = 0; i < 30; i++) { observer.AI(); advanceDust(); }
            object pattern = Get<object>(observer, "shimmerPattern");
            Dust[] cells = Get<Dust[]>(pattern, "Particles");
            Check(cells.Any(d => d != null && d.active && Get<bool>(d.customData, "HoldThirdFrame") && d.frame.Y == 44),
                "network impact becomes visible held third-frame shimmer on the observing client");
            Check(Get<ushort[]>(observer, "displayedImpactSequences")[side * 4] == 1 && magicCount() == soundBefore + side + 1,
                "each replicated impact side produces its visual and exactly one magic sound");
            Copy(server, observer);
            for (int i = 0; i < 5; i++) { observer.AI(); advanceDust(); }
            Check(magicCount() == soundBefore + side + 1, "duplicate shield snapshot cannot replay impact sound or scatter");
        }
        observer.Kill(0);
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        Console.WriteLine("PASS: actual observer startup suppression, impact dust, held frames and exactly-once impact audio.");
    }
}
