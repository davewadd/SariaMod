using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static readonly Type FieldDraw = typeof(PsychicFieldDrawSystem);
    private static int RetirementCount => (int)FieldDraw.GetField("retirementCount", All).GetValue(null);
    private static void AdvanceLifecycle(int count)
    { tick += (uint)count; typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick); }

    private static void FieldLifecycleRules()
    {
        Reset(); GameMain.dedServ = false; GameMain.gameMenu = false;
        var system = new PsychicFieldDrawSystem(); system.OnWorldLoad();
        var field = NewField(0, new Vector2(3000, 3000));
        Check(Get<byte>(field, "VisualAge") == 0, "new accepted field starts opening once");
        AdvanceLifecycle(18);
        Call(typeof(PsychicFieldProjectile), field, "InstallVisualAge", (byte)4);
        Check(Get<byte>(field, "VisualAge") == 18, "old position sync cannot rewind local opening age");
        uint originalTick = tick;
        tick = uint.MaxValue - 8; typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
        var wrap = NewField(1, new Vector2(3000)); AdvanceLifecycle(18);
        Check(Get<byte>(wrap, "VisualAge") == 18, "opening age advances across uint tick wrap");
        Call(typeof(PsychicFieldProjectile), wrap, "InstallVisualAge", (byte)72);
        Check(Get<byte>(wrap, "VisualAge") == 72, "mature opening age remains capped");
        wrap.Projectile.active = false;
        tick = originalTick; typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
        field.Kill(0); field.Projectile.active = false; field.Kill(0);
        Check(RetirementCount == 1, "inactive native Kill and repeated Kill capture exactly once");
        Array snapshots = (Array)FieldDraw.GetField("retirements", All).GetValue(null);
        object snapshot = snapshots.GetValue(0);
        float scale = Get<float>(snapshot, "Scale"); Vector2 center = Get<Vector2>(snapshot, "Center");
        Check(scale > .08f && scale < .4f, "opening retirement preserves its current small scale");
        field.Projectile.Center = new Vector2(9999);
        Check(Get<Vector2>(snapshots.GetValue(0), "Center") == center, "retirement holds copied geometry, not live projectile data");
        AdvanceLifecycle(90); system.PostUpdateEverything();
        Check(RetirementCount == 0, "retirement clears immediately at its finite lifetime");
        field.Kill(0); Check(RetirementCount == 0, "same lifetime cannot replay after its visual expires");
        Call(typeof(PsychicFieldProjectile), field, "InstallField", World, Get<uint>(field, "OwnerSession"),
            Get<ulong>(field, "FieldId") + 1000, field.Projectile.Center, 100);
        Check(Get<byte>(field, "VisualAge") == 0 && !Get<bool>(field, "RetirementVisualCaptured"),
            "new exact lifetime resets opening and dedupe even in the same native slot");

        Reset(); system.OnWorldLoad(); field = NewField(0, new Vector2(3000)); AdvanceLifecycle(100);
        using (var stream = new MemoryStream())
        {
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            field.SendExtraAI(writer); writer.Flush(); stream.Position = 0;
            GameMain.netMode = NetmodeID.MultiplayerClient;
            Call(typeof(PsychicFieldProjectile), field, "InstallField", 0UL, 0u, 0UL, field.Projectile.Center, 100);
            using var reader = new BinaryReader(stream); field.ReceiveExtraAI(reader);
            Check(Get<byte>(field, "VisualAge") == 72, "late client receives mature age without replaying startup");
            stream.Position = stream.Length - 1; writer.Write((byte)0); writer.Flush(); stream.Position = 0;
            field.ReceiveExtraAI(reader);
            Check(Get<byte>(field, "VisualAge") == 72, "stale native age packet cannot restart a mature field");
        }
        Type networking = Authority.Assembly.GetType("SariaMod.Netcode.PsychicFieldNetworking", true);
        Call(networking, null, "RetireLocally", World, Get<uint>(field, "OwnerSession"), Get<ulong>(field, "FieldId"));
        field.Kill(0);
        Check(!field.Projectile.active && RetirementCount == 1, "custom retirement and native Kill share one cosmetic snapshot");
        system.OnWorldUnload(); field = NewField(0, new Vector2(3000)); field.Kill(0);
        Check(RetirementCount == 0, "world teardown suppresses late cleanup bursts");

        Reset(); system.OnWorldLoad();
        field = NewField(0, new Vector2(3000)); Set(field, "Acknowledged", false); field.Kill(0);
        Check(RetirementCount == 0, "unaccepted owner grants do not produce retirement effects");
        Set(field, "Acknowledged", true); GameMain.dedServ = true; field.Kill(0);
        Check(RetirementCount == 0, "dedicated server has no visual records");
        GameMain.dedServ = false;
        for (int i = 0; i < 80; i++)
        {
            field = NewField(i % 3, new Vector2(3000 + i * 30, 3000));
            Call(typeof(PsychicFieldProjectile), field, "InstallVisualAge", (byte)72);
            field.Kill(0); field.Projectile.active = false;
            AdvanceLifecycle(1);
        }
        Check(RetirementCount == 64, "retirement storm has a fixed64 record bound");
        ulong oldest = snapshots.Cast<object>().Min(value => Get<ulong>(value, "Id"));
        Check(oldest == 18, "saturated pool replaces the oldest visual deterministically");
        AdvanceLifecycle(90); system.PostUpdateEverything();
        Check(RetirementCount == 0 && snapshots.Cast<object>().All(value => Get<ulong>(value, "Id") == 0),
            "expired pool clears all saved identities and geometry");
        system.OnWorldUnload(); Reset(); GameMain.dedServ = true;
    }

    private static void FieldLifecycleVisualRules(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target,
        Action<bool, bool, bool> render, Action<string> save, Action complete, PsychicFieldDrawSystem system)
    {
        PelletReset(); clearReserves(); GameMain.dedServ = false; system.OnWorldLoad();
        var field = NewField(0, new Vector2(3500, 3500));
        GameMain.screenPosition = field.Projectile.Center - new Vector2(960, 540);
        GameMain.GameViewMatrix.Zoom = new Vector2(.65f);
        var pixels = new Color[target.Width * target.Height];
        bool capture = Environment.GetEnvironmentVariable("SARIA_FIELD_PREVIEW_CAPTURE") == "1";
        if (capture) Directory.CreateDirectory("Performance/Temporary/Reports/PsychicFieldFlow/LifecycleFrames");
        int frame = 0;
        for (int age = 0; age <= 72; age += 2)
        {
            if (age > 0) AdvanceLifecycle(2);
            GameMain.GlobalTimeWrappedHourly = 12.5f + age / 60f;
            render(false, true, true);
            if (age % 18 == 0) save("Opening" + age);
            if (capture) save("LifecycleFrames/Frame" + (frame++).ToString("D3"));
        }
        field.Kill(0); field.Projectile.active = false;
        int active = GameMain.projectile.Count(p => p.active), dust = GameMain.dust.Count(d => d.active);
        for (int age = 0; age <= 90; age += 2)
        {
            if (age > 0) AdvanceLifecycle(2);
            system.PostUpdateEverything(); GameMain.GlobalTimeWrappedHourly = 13.7f + age / 60f;
            render(false, false, true);
            if (age % 18 == 0) save("Closing" + age);
            if (age == 54)
            {
                target.GetData(pixels);
                Check(pixels.Any(p => p != pixels[0]), "native harmless eruption remains visible after last real field is gone");
                device.SetRenderTarget(target);
                device.BlendState = BlendState.Additive; device.SamplerStates[0] = SamplerState.PointWrap;
                Call(FieldDraw, null, "DrawWorldLayer", false, false);
                Check(device.BlendState == BlendState.Additive && device.SamplerStates[0] == SamplerState.PointWrap,
                    "native eruption restores borrowed graphics state");
                device.SetRenderTarget(null);
            }
            if (capture) save("LifecycleFrames/Frame" + (frame++).ToString("D3"));
        }
        target.GetData(pixels);
        Check(RetirementCount == 0 && pixels.All(p => p == pixels[0]), "last retired field clears all pixels after90ticks");
        Check(active == GameMain.projectile.Count(p => p.active) && dust == GameMain.dust.Count(d => d.active),
            "opening and retirement rendering create no gameplay projectile or dust");

        PelletReset(); clearReserves(); system.OnWorldLoad(); GameMain.dedServ = false;
        for (int owner = 0; owner < 3; owner++)
        {
            GameMain.player[owner].Fairy().StoredPower = 70;
            for (int i = 0; i < 3; i++) NewField(owner, new Vector2(2500 + i * 900, 2500 + owner * 900));
        }
        Step(); for (int i = 0; i < 180; i++) AdvanceReserves();
        GameMain.screenPosition = new Vector2(3400 - 960, 3400 - 540); GameMain.GameViewMatrix.Zoom = new Vector2(.3f);
        for (int owner = 0; owner < 3; owner++) for (int i = 0; i < 3; i++)
        {
            field = NewField(owner, new Vector2(2500 + i * 900, 2500 + owner * 900));
            Call(typeof(PsychicFieldProjectile), field, "InstallVisualAge", (byte)72);
            field.Kill(0); field.Projectile.active = false;
        }
        for (int i = 0; i < 45; i++) { render(true, false, true); complete(); }
        var cpu = new double[90]; var completed = new double[90]; long bytes = 0;
        for (int i = 0; i < cpu.Length; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            render(true, false, true); long drawn = Stopwatch.GetTimestamp(); complete();
            cpu[i] = (drawn - start) * 1000d / Stopwatch.Frequency;
            completed[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Array.Sort(cpu); Array.Sort(completed);
        Console.WriteLine($"Nine live+nine imploding+210reserves: CPU median={cpu[45]:F3}ms,p95={cpu[85]:F3}ms;completedGPU/readback median={completed[45]:F3}ms,p95={completed[85]:F3}ms;allocation={bytes}");
        Check(RetirementCount == 9 && ReserveCount("ActiveCount") == 210 && bytes == 0,
            "nine live fields plus nine collapses and210reserves draw without warm allocation");
        save("NineLiveNineClosing210Reserves");
        Call(FieldDraw, null, "ClearRetirements");
        for (int i = 0; i < 64; i++)
        {
            field = NewField(0, new Vector2(50000 + i * 100, 50000));
            Call(typeof(PsychicFieldProjectile), field, "InstallVisualAge", (byte)72);
            field.Kill(0); field.Projectile.active = false;
        }
        render(true, false, true); target.GetData(pixels);
        Call(FieldDraw, null, "ClearRetirements"); render(true, false, true);
        var without = new Color[pixels.Length]; target.GetData(without);
        Check(pixels.SequenceEqual(without), "64 offscreen retirements add no pixels to live scene");
        system.OnWorldUnload(); clearReserves();
    }
}
