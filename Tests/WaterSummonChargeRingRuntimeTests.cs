using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Utilities;
using SariaMod.Dusts;
using SariaMod.Items;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private delegate SlotId ChargeSound(in SoundStyle style, Vector2? position);

    private static void CheckChargeSounds()
    {
        Player player = GameMain.player[0];
        var saria = (Saria)GameMain.projectile[1].ModProjectile;
        int savedMana = player.statMana, savedMaxMana = player.statManaMax2, savedDelay = player.manaRegenDelay;
        int savedCharging = saria.IsCharging, savedForm = saria.Transform;
        bool savedServer = GameMain.dedServ;
        var soundMethod = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        var sounds = new List<(int Tick, SoundStyle Style)>();
        int tick = 0;
        ChargeSound record = (in SoundStyle style, Vector2? position) => { sounds.Add((tick, style)); return default; };
        HookEndpointManager.Add(soundMethod, record);
        try
        {
            GameMain.dedServ = true;
            saria.IsCharging = 1; saria.Transform = 1;
            Attach<WaterSummon>(55, 106).Projectile.active = false;
            Attach<WaterCheck>(56, 153).Projectile.active = false;
            Register(new SariaMod.Dusts.BubbleDust3());
            foreach (bool insufficientMana in new[] { false, true })
            foreach (bool alternate in new[] { false, true })
            {
                player.statManaMax2 = 800;
                player.statMana = insufficientMana ? 0 : 800;
                ModProjectile charge = alternate ? Attach<Ztarget6>(52, 152) : Attach<Ztarget3>(51, 151);
                charge.Projectile.ai[1] = 1;
                sounds.Clear();
                int duration = insufficientMana ? 400 : 1000;
                for (tick = 1; tick <= duration; tick++) charge.AI();
                int[] Ticks(string name) => sounds.Where(s => s.Style.SoundPath == "SariaMod/Sounds/" + name)
                    .Select(s => s.Tick).ToArray();
                Console.WriteLine($"Charge sound trace: {charge.GetType().Name}, insufficientMana={insufficientMana}, "
                    + string.Join(", ", sounds.Select(s => $"{s.Tick}:{s.Style.SoundPath.Split('/').Last()}")));
                Check(Ticks("ZtargetDeep").SequenceEqual(new[] { 1 }), "water charge retains its original opening cue exactly once");
                Check(Ticks("WaterFormLoop").SequenceEqual(insufficientMana ? new[] { 134, 335 } : new[] { 134, 335, 536, 737, 938 }),
                    "water loop begins with the first charge stage and keeps its original 201-update cadence, including mana stalls");
                foreach (string name in new[] { "ZtargetDeep", "WaterFormLoop", "Switch1", "Switch2", "Switch3" })
                    Check(sounds.Where(s => s.Style.SoundPath == "SariaMod/Sounds/" + name)
                        .All(s => s.Style.Equals(new SoundStyle("SariaMod/Sounds/" + name))),
                        "charge preserves the original sound style: " + name);
                Check(Ticks("Switch1").SequenceEqual(insufficientMana ? Array.Empty<int>() : new[] { 134 })
                    && Ticks("Switch2").SequenceEqual(insufficientMana ? Array.Empty<int>() : new[] { 367 })
                    && Ticks("Switch3").SequenceEqual(insufficientMana ? Array.Empty<int>() : new[] { 600 }),
                    "three water charge cues retain their order, shortened timing and mana gates");
                Check(player.statMana == (insufficientMana ? 0 : 100), "water charge retains all three original mana costs without repeats");
                charge.Projectile.active = false;
            }
        }
        finally
        {
            HookEndpointManager.Remove(soundMethod, record);
            GameMain.dedServ = savedServer;
            saria.IsCharging = savedCharging; saria.Transform = savedForm;
            player.statMana = savedMana; player.statManaMax2 = savedMaxMana; player.manaRegenDelay = savedDelay;
            foreach (int slot in new[] { 51, 52, 55, 56 }) GameMain.projectile[slot].active = false;
        }
    }

    private static void CheckChargeRing()
    {
        Type ring = typeof(WaterSummon).Assembly.GetType("SariaMod.Items.Sapphire.WaterSummonChargeRing", true);
        Type geometry = typeof(WaterSummon).Assembly.GetType("SariaMod.Items.Sapphire.WaterSummonPulseVisuals", true);
        var emit = (Action<Projectile, int>)ring.GetMethod("Emit", All).CreateDelegate(typeof(Action<Projectile, int>));
        var fieldCenter = (Func<Projectile, Vector2>)ring.GetMethod("FieldCenter", All).CreateDelegate(typeof(Func<Projectile, Vector2>));
        var surface = (Func<float, float, ulong, float>)geometry.GetMethod("FieldSurfaceRadius", All)
            .CreateDelegate(typeof(Func<float, float, ulong, float>));
        var stageRadius = (Func<int, float>)ring.GetMethod("StageRadius", All).CreateDelegate(typeof(Func<int, float>));
        Check(Math.Abs(stageRadius(2) - (stageRadius(1) + stageRadius(3)) * 0.5f) < 0.001f, "middle charge ring is halfway between the first ring and full field");
        var visualRadius = (Func<float, float>)geometry.GetMethod("FieldVisualRadius", All).CreateDelegate(typeof(Func<float, float>));
        var bubble = new BubbleDust2();
        typeof(ModDust).GetProperty("Type", All).SetValue(bubble, 529);
        Register(bubble);
        var allocateMethod = typeof(Dust).GetMethod("NewDustPerfect", All);
        var lookup = typeof(DustLoader).GetMethod("GetDust", All);
        var clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        object oldClock = clock.GetValue(null);
        Dust[] oldDust = GameMain.dust;
        bool oldServer = GameMain.dedServ;
        int oldHeight = GameMain.screenHeight, oldLimit = GameMain.maxDustToDraw;
        Vector2 oldScreen = GameMain.screenPosition;
        var spawned = new List<Dust>();
        Func<Vector2, int, Vector2?, int, Color, float, Dust> allocate = (p, type, v, alpha, color, scale) => {
            var dust = new Dust { active = true, type = type, position = p, velocity = v ?? Vector2.Zero,
                scale = scale, frame = new Rectangle(0, 0, 8, 8) };
            GameMain.dust[spawned.Count] = dust; spawned.Add(dust); return dust;
        };
        Func<int, ModDust> getDust = type => type == 529 ? bubble : null;
        HookEndpointManager.Add(allocateMethod, allocate);
        HookEndpointManager.Add(lookup, getDust);
        try
        {
            GameMain.dedServ = false;
            GameMain.screenPosition = Vector2.Zero;
            GameMain.screenHeight = GameMain.maxDustToDraw = 6000;
            Projectile[] charges = { Attach<Ztarget3>(51, 151).Projectile, Attach<Ztarget6>(52, 152).Projectile };
            foreach (Projectile charge in charges)
            foreach (int chargeStage in new[] { 1, 2, 3 })
            {
                charge.ModProjectile.GetType().GetField("Stage", All).SetValue(charge.ModProjectile, chargeStage);
                GameMain.dust = Enumerable.Range(0, oldDust.Length).Select(_ => new Dust()).ToArray();
                spawned.Clear(); clock.SetValue(null, (uint)0);
                charge.active = true;
                Vector2 emissionCenter = fieldCenter(charge);
                emit(charge, chargeStage);
                Check(spawned.All(d => d.position == fieldCenter(charge)), "charge ring starts at the center before moving outward");
                Check(spawned.Count == 50 && spawned.All(d => d.customData?.GetType() == ring && d.noGravity),
                    charge.ModProjectile.Name + " keeps the charge's existing bubble count and dust behavior");
                Check(fieldCenter(charge) == charge.position + new Vector2(45f, 38f),
                    "charge ring uses the eventual summon pulse anchor");
                bool staysAtOrigin = true, fullSize = true;
                float largestError = 0f;
                for (int tick = 1; tick <= 42; tick++)
                {
                    charge.position += new Vector2(2f, -1f);
                    clock.SetValue(null, (uint)tick);
                    Dust.UpdateDust();
                    foreach (Dust dust in spawned)
                    {
                        float angle = (float)ring.GetField("angle", All).GetValue(dust.customData);
                        float actual = Vector2.Distance(dust.position, emissionCenter);
                        // MidUpdate places the sprite before native dust loses another 0.05 scale.
                        float remaining = 1f - Math.Min(tick / 36f, 1f);
                        float progress = 1f - remaining * remaining * remaining;
                        float expected = (surface(stageRadius(chargeStage), angle, (ulong)tick)
                            - (dust.scale + 0.05f) * MathF.Sqrt(32f)) * progress;
                        float error = Math.Abs(actual - expected);
                        largestError = Math.Max(largestError, error);
                        staysAtOrigin &= dust.active && error < 0.5f;
                        fullSize &= actual < stageRadius(chargeStage) && dust.velocity == Vector2.Zero;
                        if (tick >= 36) fullSize &= actual > stageRadius(chargeStage) - 30f;
                        if (tick == 1) fullSize &= actual > 2f && actual < stageRadius(chargeStage) * 0.1f;
                    }
                }
                Console.WriteLine($"Charge boundary diagnostic: {charge.ModProjectile.GetType().Name}, largest edge error={largestError:F4}.");
                Check(staysAtOrigin && fullSize, "charge bubbles travel to the same stage sizes around their emission point while the target moves away");
                Vector2 firstOrigin = (Vector2)ring.GetField("origin", All).GetValue(spawned[0].customData);
                int firstCount = spawned.Count;
                emit(charge, chargeStage);
                Check(firstOrigin == emissionCenter
                    && (Vector2)ring.GetField("origin", All).GetValue(spawned[firstCount].customData) == fieldCenter(charge)
                    && fieldCenter(charge) != emissionCenter,
                    "a later emitted ring uses the new target position without moving the older ring");
                charge.ModProjectile.GetType().GetField("Stage", All).SetValue(charge.ModProjectile, 0);
                Vector2 lastPoint = spawned[0].position;
                for (int tick = 0; tick < 6; tick++) { charge.position += Vector2.One * 5f; Dust.UpdateDust(); }
                Check(spawned[0].position == lastPoint && bubble.GetAlpha(spawned[0], Color.White).Value.R < 180,
                    "retired charge rings stay at their last position and visibly fade");
                for (int tick = 0; tick < 8; tick++) Dust.UpdateDust();
                Check(spawned.All(d => !d.active), "retired charge preview clears within twelve dust updates");
                charge.active = false;
            }
            GameMain.dedServ = true; spawned.Clear(); emit(charges[0], 3);
            Check(spawned.Count == 0, "dedicated server does not allocate charge preview dust");
        }
        finally
        {
            HookEndpointManager.Remove(lookup, getDust);
            HookEndpointManager.Remove(allocateMethod, allocate);
            GameMain.dust = oldDust; GameMain.dedServ = oldServer;
            GameMain.screenHeight = oldHeight; GameMain.maxDustToDraw = oldLimit;
            GameMain.screenPosition = oldScreen; clock.SetValue(null, oldClock);
            GameMain.projectile[51].active = GameMain.projectile[52].active = false;
        }
    }
}
