using System;
using System.Reflection;
using System.IO;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckBarrierCoreAndSlots()
    {
        var light = typeof(Lighting).GetMethod("AddLight", All, null,
            new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) }, null);
        Action<Vector2, float, float, float> ignoreLight = (p, r, g, b) => { };
        var kill = typeof(Projectile).GetMethod("Kill", All);
        Action<Projectile> retire = p => p.active = false;
        HookEndpointManager.Add(light, ignoreLight);
        HookEndpointManager.Add(kill, retire);
        var slots = new SariaSummonSlots();
        slots.Load();
        try
        {
            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.myPlayer = 0;
            foreach (Projectile p in GameMain.projectile) p.active = false;
            var owner = NewOwner();
            var saria = NewSaria();
            saria.Projectile.minion = true;
            saria.Projectile.netImportant = true;
            GameMain.projectile[0] = saria.Projectile;
            var barrier = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(barrier,
                new Projectile { owner = 0, active = true, type = 600, whoAmI = 20 });
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(barrier.Projectile, barrier);
            barrier.SetDefaults();
            barrier.Projectile.ai[1] = saria.Projectile.identity;
            GameMain.projectile[20] = barrier.Projectile;
            Register(barrier);
            owner.Player.Center = new Vector2(100, 100);
            saria.Projectile.Center = new Vector2(800, 800);
            foreach (bool linked in new[] { false, true })
            foreach (bool held in new[] { false, true })
            {
                owner.LinkCable = linked;
                owner.Player.inventory[0].type = held ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock;
                barrier.AI();
                Check(barrier.Projectile.Center == (linked && held ? saria.Projectile.Center : owner.Player.Center),
                    "core center requires BOTH Link Cable and held Heal Ball");
                Check(barrier.Projectile.width == 88 && barrier.Projectile.netImportant && barrier.Projectile.timeLeft == 2,
                    "small round core persists and is protected from native projectile recycling");
            }
            Call(barrier, "OnProjectileReflection", barrier.Projectile.Center + new Vector2(40, 0), -Vector2.UnitX);
            Check(barrier.Projectile.width == 260 && barrier.Projectile.ai[0] == 250 && saria.FlashCooldownTimer == 1800,
                "first reflection expands the SAME core and starts recharge");
            Check(Get<ushort[]>(barrier, "impactSequences")[0] == 1 && Get<float[]>(barrier, "impactRadii")[0] == 44f,
                "first reflection records the actual core contact for its localized impact");
            saria.FlashCooldownTimer = 1700;
            Call(barrier, "OnReflection");
            Check(saria.FlashCooldownTimer == 1700, "expanded reflections do not restart recharge");
            for (int i = 0; i < 250; i++) barrier.AI();
            Check(barrier.Projectile.active && barrier.Projectile.ai[0] == -1 && barrier.Projectile.width == 260,
                "expanded barrier keeps its protection area during the closing visual");
            Check((bool)typeof(FlashBarrier).GetMethod("Intersects", All).Invoke(null,
                new object[] { barrier.Projectile, barrier.Projectile.Hitbox }), "closing barrier still reflects");
            int finishTicks = (int)typeof(SariaMod.Dusts.PsychicShimmerDust).GetField("FinishDuration", All).GetRawConstantValue();
            for (int i = 0; i < finishTicks; i++) barrier.AI();
            Check(barrier.Projectile.width == 88, "protection area returns to core size after the closing visual disappears");
            Check(!(bool)typeof(FlashBarrier).GetMethod("Intersects", All).Invoke(null,
                new object[] { barrier.Projectile, barrier.Projectile.Hitbox }), "recharging core cannot reflect after the closing visual");
            saria.FlashCooldownTimer = 0;
            barrier.AI();
            Check(barrier.Projectile.ai[0] == 0 && barrier.Projectile.width == 88,
                "cooldown completion automatically restores core");

            var minion = new Projectile { active = true, owner = 0, minion = true, minionSlots = 1f, type = ProjectileID.BabySlime };
            GameMain.projectile[30] = minion;
            Call(saria, "UpdateSummonCapacity", owner.Player, true);
            Check(saria.Projectile.minionSlots == 3 && !minion.active, "summoning Saria reserves three slots by native minion replacement");
            Check(owner.Player.maxMinions == 3 && saria.Projectile.minion, "reservation restores temporary native fields");
            saria.Projectile.minionSlots = 0f;
            minion.active = true;
            GameMain.projectile[50] = new Projectile { active = true, owner = 0, minion = true, minionSlots = 1f, type = ProjectileID.BabySlime };
            owner.Player.slotsMinions = 1f;
            owner.Player.numMinions = 1;
            On.Terraria.Projectile.orig_Update summonDuringUpdate = (p, index) =>
                Call(saria, "UpdateSummonCapacity", owner.Player, true);
            typeof(SariaSummonSlots).GetMethod("TrackProjectileUpdate", All).Invoke(null,
                new object[] { summonDuringUpdate, new Projectile(), 40 });
            Check(!minion.active && !GameMain.projectile[50].active && owner.Player.slotsMinions == 0f && owner.Player.numMinions == 0,
                "mid-update summoning removes stale counts only for already updated minions");
            Check(owner.Player.slotsMinions + saria.Projectile.minionSlots <= owner.Player.maxMinions,
                "Saria passes native capacity enforcement on her first update after the ball opens");
            minion.active = true; // Simulate a custom summon bypassing the staff replacement path.
            slots.PreUpdateProjectiles();
            Check(!minion.active && saria.Projectile.active, "capacity enforcement preserves Saria even for a directly spawned competing minion");
            Item staff = new Item(); staff.SetDefaults(ItemID.SlimeStaff);
            typeof(Player).GetMethod("FreeUpPetsAndMinions", All).Invoke(owner.Player, new object[] { staff });
            Check(saria.Projectile.active && saria.Projectile.minion && owner.Player.maxMinions == 3,
                "native summon replacement cannot sacrifice Saria and restores fields");
            var slotPlayer = new SariaSummonSlotPlayer();
            typeof(ModPlayer).GetProperty("Entity", All).SetValue(slotPlayer, owner.Player);
            Check(!slotPlayer.CanUseItem(staff), "other minions cannot consume Saria's reserved three slots");
            owner.Player.maxMinions = 4;
            Check(slotPlayer.CanUseItem(staff), "spare slots remain usable by other minions");
            minion.active = true;
            typeof(Player).GetMethod("FreeUpPetsAndMinions", All).Invoke(owner.Player, new object[] { staff });
            Check(!minion.active && saria.Projectile.active, "other minions replace each other around Saria's reservation");

            foreach (int capacity in new[] { 2, 1, 0 })
            {
                owner.Player.maxMinions = capacity;
                saria.Transform = 2; saria.PendingTransform = 4; saria.TransformTimer = 120;
                saria.ChannelState = 60; saria.ChannelTime = 60; saria.ChangeForm = 1;
                saria.Projectile.ai[0] = 1f;
                slots.PreUpdateProjectiles();
                Check(saria.IsSummonWeakened && saria.Transform == 2 && saria.PendingTransform == 0 && saria.TransformTimer == Saria.TransformDuration,
                    "low capacity starts the existing animated transformation back to first form");
                for (int remaining = Saria.TransformDuration - 1; remaining > 0; remaining--)
                {
                    saria.TransformTimer = remaining;
                    slots.PreUpdateProjectiles();
                    Call(saria, "UpdateSummonCapacity", owner.Player, true);
                    Check(saria.TransformTimer == remaining && saria.PendingTransform == 0,
                        "both capacity checks preserve the running transformation countdown");
                }
                saria.TransformTimer = 0;
                saria.Transform = saria.PendingTransform;
                saria.PendingTransform = -1;
                Call(saria, "UpdateSummonCapacity", owner.Player, true);
                Check(saria.Transform == 0 && !saria.IsTransforming && saria.PendingTransform == -1,
                    "completed first form does not start another transformation");
                Check(saria.Projectile.active && saria.Projectile.minionSlots == capacity
                    && saria.ChannelState == 0 && saria.ChannelTime == 0 && saria.ChangeForm == 1,
                    "weakened Saria remains summoned, reserves available slots and cannot charge");
                Check(!saria.MinionContactDamage() && saria.CanHitNPC(new NPC()) == false,
                    "weakened contact damage is disabled");
                Check((bool)typeof(SariaExtensions1).GetMethod("HasEnvironmentalSadFace", All).Invoke(null,
                    new object[] { saria.Projectile, owner.Player, 0 }), "weakened first form uses the existing sad face");
                Call(barrier, "OnReflection");
                Check(barrier.Projectile.ai[0] > 0f, "weakened Saria retains core reflection and expansion");
                barrier.Projectile.ai[0] = 0;
            }
            owner.Player.maxMinions = 3;
            Call(saria, "UpdateSummonCapacity", owner.Player, true);
            Check(!saria.IsSummonWeakened && saria.Projectile.minionSlots == 3, "capacity recovery removes weak restrictions without resummoning");
            for (int facing = -1; facing <= 1; facing += 2)
            {
                owner.LinkCable = true;
                owner.Player.inventory[0].type = ModContent.ItemType<HealBall>();
                saria.Projectile.spriteDirection = facing;
                saria.Projectile.velocity = new Vector2(facing * 2f, 0f);
                uint tick = (uint)(22000 + facing * 100);
                Tick(tick); Capture(owner, left: facing > 0, right: facing < 0); Tick(++tick);
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                Call(saria, "TrySetSariaDirection", -facing);
                Check(saria.Projectile.spriteDirection == facing && Math.Sign(saria.Projectile.velocity.X) == facing,
                    "single opposite tap brakes without flipping early, including late facing override");
                Tick(tick); Capture(owner); Tick(++tick);
                Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                Check(saria.Projectile.spriteDirection == facing, "releasing a one-frame reversal preserves natural facing");
                for (int i = 0; i < 16; i++)
                {
                    Tick(tick); Capture(owner, left: facing > 0, right: facing < 0); Tick(++tick);
                    Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                }
                Check(saria.Projectile.spriteDirection == -facing && Math.Sign(saria.Projectile.velocity.X) == -facing,
                    "sustained reversal turns when she actually changes direction");
            }
            saria.Projectile.active = false;
            barrier.AI();
            Check(!barrier.Projectile.active, "unsummoning Saria retires her persistent core");
        }
        finally
        {
            slots.Unload();
            HookEndpointManager.Remove(kill, retire);
            HookEndpointManager.Remove(light, ignoreLight);
            foreach (Projectile p in GameMain.projectile) p.active = false;
        }
        Console.WriteLine("PASS: persistent core phases, centering, weakened defense, native summon reservation/protection and capacity recovery.");
        CheckBarrierImpactSync();
    }

    private static void CheckBarrierImpactSync()
    {
        FlashBarrier Create()
        {
            var barrier = new FlashBarrier();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(barrier,
                new Projectile { owner = 0, active = true, width = 260, height = 260 });
            barrier.Projectile.ai[0] = 100f;
            return barrier;
        }
        byte[] SendBarrier(FlashBarrier barrier)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            barrier.SendExtraAI(writer);
            return stream.ToArray();
        }
        void ReceiveBarrier(FlashBarrier barrier, byte[] packet)
        {
            using var stream = new MemoryStream(packet);
            using var reader = new BinaryReader(stream);
            barrier.ReceiveExtraAI(reader);
            Check(stream.Position == stream.Length, "barrier impact payload is consumed completely");
        }
        var owner = Create();
        var observer = Create();
        Call(owner, "OnProjectileReflection", owner.Projectile.Center + new Vector2(120, 0), new Vector2(-8, 0));
        byte[] first = SendBarrier(owner);
        Call(owner, "OnProjectileReflection", owner.Projectile.Center - new Vector2(0, 120), new Vector2(0, 8));
        byte[] second = SendBarrier(owner);
        GameMain.netMode = NetmodeID.MultiplayerClient;
        ReceiveBarrier(observer, second);
        Check(Get<ushort[]>(observer, "impactSequences")[0] == 1 && Get<ushort[]>(observer, "impactSequences")[6] == 1,
            "independent right/top impact sides survive authority-to-observer relay");
        ReceiveBarrier(observer, first);
        ReceiveBarrier(observer, second);
        Check(Get<ushort[]>(observer, "impactSequences")[0] == 1 && Get<ushort[]>(observer, "impactSequences")[6] == 1,
            "old and duplicate packets do not replay or erase impact events");
        Get<ushort[]>(owner, "impactSequences")[0] = ushort.MaxValue;
        Get<ushort[]>(observer, "impactSequences")[0] = ushort.MaxValue;
        GameMain.netMode = NetmodeID.SinglePlayer;
        Call(owner, "OnProjectileReflection", owner.Projectile.Center + new Vector2(120, 0), -Vector2.UnitX);
        GameMain.netMode = NetmodeID.MultiplayerClient;
        ReceiveBarrier(observer, SendBarrier(owner));
        Check(Get<ushort[]>(observer, "impactSequences")[0] == 0, "impact event sequence handles wraparound");
        Get<ushort[]>(owner, "impactSequences")[2] = 50000;
        var lateObserver = Create();
        ReceiveBarrier(lateObserver, SendBarrier(owner));
        Check(Get<ushort[]>(lateObserver, "impactSequences")[2] == 50000,
            "late observer accepts its first full snapshot even past half the sequence range");
        int side = (int)typeof(FlashBarrier).GetMethod("GetImpactSide", All).Invoke(null,
            new object[] { Vector2.Zero, Vector2.UnitX });
        Check(side == 4, "center-overlapping projectile uses its incoming velocity to identify the struck side");
        Check(owner.Projectile.ai[0] == 100f, "later impacts do not extend barrier duration");
        var precise = Create();
        GameMain.netMode = NetmodeID.SinglePlayer;
        Vector2 direction = new Vector2(1, 0).RotatedBy(0.21f);
        Call(precise, "OnProjectileReflection", precise.Projectile.Center + direction * 130f, -direction * 8f);
        var preciseObserver = Create();
        GameMain.netMode = NetmodeID.MultiplayerClient;
        ReceiveBarrier(preciseObserver, SendBarrier(precise));
        Near(Get<float[]>(preciseObserver, "impactAngles")[0], 0.21f, "impact replication preserves the precise contact angle inside a side bucket");
        Near(Get<float[]>(preciseObserver, "impactRadii")[0], 130f, "impact replication preserves the contacted surface radius");
        GameMain.netMode = NetmodeID.SinglePlayer;
        CheckBarrierMultiplayerLifecycle();
        Console.WriteLine("PASS: localized impact side events, incoming direction fallback and replicated event ordering.");
    }
}
