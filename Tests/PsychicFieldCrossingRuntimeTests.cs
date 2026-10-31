using System;
using System.IO;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Utilities;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private delegate SlotId CrossingSound(in SoundStyle style, Vector2? position);
    private static void CrossingActorRules()
    {
        Type type = typeof(PsychicFieldCrossingVisuals);
        var clear = (Action)type.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        var update = (Action)type.GetMethod("UpdateVisuals", All).CreateDelegate(typeof(Action));
        var sound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        int sounds = 0;
        CrossingSound capture = (in SoundStyle style, Vector2? position) => { sounds++; return default; };
        HookEndpointManager.Add(sound, capture);
        try
        {
            Reset(); clear(); GameMain.dedServ = false; GameMain.gameMenu = false;
            foreach (Player p in GameMain.player) p.active = false;
            Player player = GameMain.player[0]; player.active = true;
            Vector2 center = new(3000, 3000);
            NewField(0, center);
            GameMain.screenPosition = center - new Vector2(960, 540);
            void StepCrossing() { Step(); update(); }
            player.Center = center + new Vector2(690, 0); StepCrossing();
            Check(sounds == 0, "first actor and field observation primes without sound");
            player.Center = center + new Vector2(590, 0); player.teleportTime = 1; StepCrossing();
            Check(sounds == 0, "a short hundred-pixel player teleport does not trigger a false crossing");
            player.teleportTime = 0; StepCrossing();
            player.Center = center + new Vector2(650, 0); StepCrossing();
            Check(sounds == 1, "normal walking exit triggers one local sound after teleport recovery");
            player.Center = center + new Vector2(630, 0); StepCrossing();
            Check(sounds == 1, "rapid reentry shares the same local cooldown");
            player.Center = center; StepCrossing();
            NPC enemy = NewNpc(0, center - new Vector2(690, 0), 1); StepCrossing();
            enemy.Center = center - new Vector2(590, 0); StepCrossing();
            Check(sounds == 2, "enemy crossing on the opposite side responds independently");
            clear(); sounds = 0;
            enemy.Center = center - new Vector2(690, 0); StepCrossing();
            Set(enemy.GetGlobalNPC<SariaMod.FairyGlobalNPC>(), "FrozenLifetime", 2u);
            enemy.Center = center - new Vector2(590, 0); StepCrossing();
            Check(sounds == 0, "reused enemy lifetime primes without a false sound");
            var saria = new Saria();
            var companion = new Projectile { active = true, owner = 0, whoAmI = 5, identity = 33, type = 993 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, companion);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(companion, saria);
            GameMain.projectile[5] = companion;
            companion.Center = center + new Vector2(0, 690); StepCrossing();
            companion.Center = center + new Vector2(0, 590); StepCrossing();
            Check(sounds == 1, "Saria crossing creates a cosmetic local response");
            clear(); Check((int)type.GetProperty("ActiveRipples", All).GetValue(null) == 0, "crossing world reset removes all ripples");
        }
        finally { HookEndpointManager.Remove(sound, capture); clear(); }
    }
    private static void CrossingRules()
    {
        Type type = typeof(PsychicFieldCrossingVisuals);
        var clear = (Action)type.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        var add = (Func<Vector2, bool>)type.GetMethod("AddRipple", All).CreateDelegate(typeof(Func<Vector2, bool>));
        var displacement = (Func<Vector2, float>)type.GetMethod("Displacement", All).CreateDelegate(typeof(Func<Vector2, float>));
        bool Cross(Vector2 a, Vector2 b, out float fraction)
        {
            object[] args = { a, b, 0f };
            bool result = (bool)Call(type, null, "TryCrossing", args); fraction = (float)args[2]; return result;
        }
        Check(Cross(new Vector2(650, 0), new Vector2(630, 0), out float entry) && Math.Abs(entry - .5f) < .001f,
            "entry intersects the real barrier boundary at the contact point");
        Check(Cross(new Vector2(630, 0), new Vector2(650, 0), out float exit) && Math.Abs(exit - .5f) < .001f,
            "exit detects the same boundary in reverse");
        Check(Cross(new Vector2(-90, 638), new Vector2(90, 638), out _),
            "a fast grazing sweep registers even when both endpoints are outside");
        Check(!Cross(new Vector2(10), new Vector2(30), out _) && !Cross(new Vector2(float.NaN), Vector2.One, out _),
            "interior movement and invalid coordinates create no crossings");
        clear(); Vector2 contact = new(640, 0);
        Check(add(contact), "first crossing creates a local response");
        for (int i = 0; i < 150; i++) Check(!add(contact + new Vector2(i % 3 - 1, i % 5 - 2)),
            "crowded neighboring contacts share one area cooldown");
        Check(add(new Vector2(-640, 0)), "a separate edge area responds independently");
        reserveTick.SetValue(null, ++tick);
        Check(Math.Abs(displacement(contact + new Vector2(10, 0))) > .01f, "accepted contact bends the edge locally");
        Check(displacement(new Vector2(0, 640)) == 0f, "distant edge is unaffected");
        tick += 30; reserveTick.SetValue(null, tick);
        Check(add(contact), "local area responds again after its cooldown");
        tick += 48; reserveTick.SetValue(null, tick);
        Check(displacement(contact) == 0f, "old ripple expires without leaving a permanent bend");
        clear();
        for (int i = 0; i < 64; i++) Check(add(new Vector2(i * 200, 0)), "fixed ripple slot accepts independent area");
        Check(!add(new Vector2(20000, 0)), "full effect pool stays bounded without replacing active effects");
        long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        float accumulated = 0;
        for (int frame = 0; frame < 200; frame++)
            for (int point = 0; point < 128 * 9 * 2; point++) accumulated += displacement(new Vector2(point % 128 * 10, point / 128 * 50));
        double cost = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency / 200;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Console.WriteLine($"Nine field contours with64 active ripple patches: {cost:F3}ms/frame,allocation={bytes},checksum={accumulated:F3}");
        Check(bytes == 0, "saturated local ripple pool samples without allocations");
        clear(); Check(displacement(contact) == 0 && add(contact), "world cleanup clears cooldown and ripple state"); clear();
    }

    private static void OldPsychicRules()
    {
        var old = new OldPsychic();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(old, new Projectile { owner = 0 });
        old.SetDefaults();
        Check(old.CanDamage() == false && old.CanCutTiles() == false && !old.Projectile.friendly
            && !old.Projectile.hostile && !old.ShouldUpdatePosition(), "oldpsychic is a stationary harmless visual preview");
        void Receive(int age, float x, float y)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            writer.Write(age); writer.Write(10); writer.Write(x); writer.Write(y); writer.Write(3u);
            stream.Position = 0; using var reader = new BinaryReader(stream); old.ReceiveExtraAI(reader);
        }
        Receive(44, 72, 85);
        using var roundtrip = new MemoryStream(); using var output = new BinaryWriter(roundtrip);
        old.SendExtraAI(output); roundtrip.Position = 0; using var input = new BinaryReader(roundtrip);
        Check(input.ReadInt32() == 44 && input.ReadInt32() == 10 && input.ReadSingle() == 72 && input.ReadSingle() == 85
            && input.ReadUInt32() == 3 && old.Projectile.timeLeft == 47, "oldpsychic extra state roundtrips with bounded remaining lifetime");
        Receive(-1000000, float.NaN, float.PositiveInfinity);
        Check(Get<int>(old, "age") == 0 && old.Projectile.timeLeft == 91 && Get<Vector2>(old, "targetSize") == new Vector2(48),
            "invalid packet age and size cannot create unbounded lifetime or nonfinite geometry");
        Receive(int.MaxValue, 999999, -2);
        Check(Get<int>(old, "age") == 89 && old.Projectile.timeLeft == 2 && Get<Vector2>(old, "targetSize") == new Vector2(48),
            "expired or invalid preview packets remain safely bounded");
        var visual = typeof(OldPsychic).Assembly.GetType("SariaMod.Items.Strange.OldPsychicVisuals");
        Check(Math.Abs((float)Call(visual, null, "GetOpacity", old.Projectile, 79) - .5f) < .001f,
            "archived preview fades smoothly halfway through its original twenty-tick fade");
        old.Kill(0);
    }
}
