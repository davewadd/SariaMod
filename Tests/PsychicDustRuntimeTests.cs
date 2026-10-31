using System;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using LocatorLightShapeDust = SariaMod.Dusts.LocatorLightShapeDust;
using Terraria;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckPsychicDust()
    {
        Type type = typeof(Psychic).Assembly.GetType("SariaMod.Items.Strange.PsychicDustVisuals", true);
        var emit = (Action<Projectile, float, float, float, float, bool>)type.GetMethod("Emit", All)
            .CreateDelegate(typeof(Action<Projectile, float, float, float, float, bool>));
        var before = (Action)type.GetMethod("BeforeDustUpdate", All).CreateDelegate(typeof(Action));
        var after = (Action)type.GetMethod("AfterDustUpdate", All).CreateDelegate(typeof(Action));
        var clear = (Action)type.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        bool savedServer = GameMain.dedServ, savedMenu = GameMain.gameMenu;
        int savedWidth = GameMain.screenWidth, savedHeight = GameMain.screenHeight;
        Vector2 savedScreen = GameMain.screenPosition;
        uint tick = 81000;
        void Reset()
        {
            clear();
            for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust { dustIndex = i };
            GameMain.dedServ = GameMain.gameMenu = GameMain.gamePaused = false;
            GameMain.maxDustToDraw = 6000; Dust.dCount = 0;
            GameMain.screenPosition = new Vector2(1000, 1000);
            GameMain.screenWidth = GameMain.screenHeight = 1200;
            GameMain.rand = new UnifiedRandom(517);
            Tick(++tick);
        }
        void Step()
        {
            Tick(++tick);
            before(); Dust.UpdateDust(); after();
        }
        object[] Points(Dust dust) => Get<Array>(dust.customData, "Points").Cast<object>()
            .Take(Get<int>(dust.customData, "Count")).ToArray();
        Vector2 Center(Dust dust) => Points(dust).Aggregate(Vector2.Zero, (sum, p) => sum + Get<Vector2>(p, "Position"))
            / Get<int>(dust.customData, "Count");
        bool Guided(Dust dust) => dust.active && dust.customData != null && Get<object>(dust.customData, "Guide") != null;
        Dust[] GuidedShapes() => GameMain.dust.Where(d => d.active && d.type == ModContent.DustType<LocatorLightShapeDust>() && Guided(d)).ToArray();
        var owner = new Projectile { active = true, identity = 413, type = 582, width = 48, height = 48 };
        owner.Center = new Vector2(1600, 1600);
        try
        {
            Lighting.Initialize();
            Reset();
            emit(owner, 0.8f, 0.85f, 1f, 1f, true);
            Dust intake = GuidedShapes().Single();
            Check(Points(intake).Length == 9 && intake.noGravity && GameMain.dust.Count(d => d.active) == 1,
                "Psychic intake retains nine native points in one dust slot");
            Check(Points(intake).All(p => Get<Color>(p, "Color") == Color.Transparent),
                "triangle intake begins faded out");
            float initialDistance = Vector2.Distance(Center(intake), owner.Center);
            Vector2[] offsets = Points(intake).Select(p => Get<Vector2>(p, "Position") - Center(intake)).ToArray();
            for (int i = 0; i < 8; i++) Step();
            Check(intake.active && Points(intake).All(p => Get<bool>(p, "Active")) && Vector2.Distance(Center(intake), owner.Center) < initialDistance,
                "actual native dust update keeps the triangle visible as it is absorbed");
            for (int i = 0; i < Points(intake).Length; i++)
                Check(Vector2.Distance(Get<Vector2>(Points(intake)[i], "Position") - Center(intake), offsets[i]) < 0.002f,
                    "absorption preserves the Locator triangle silhouette");
            for (int i = 8; i < 16; i++) Step();
            Check(!intake.active, "absorbed triangles completely fade and release their dust slot");

            Reset();
            emit(owner, 1.09f, 1.1f, 1f, 1f, false);
            Dust[] lightning = GameMain.dust.Where(d => d.active && d.type == ModContent.DustType<LocatorLightShapeDust>()).ToArray();
            object bolt = lightning.Single().customData;
            int points = (int)bolt.GetType().GetField("Count", All).GetValue(bolt);
            Array boltPoints = (Array)bolt.GetType().GetField("Points", All).GetValue(bolt);
            Check(lightning.Length == 1 && points >= 16 && points <= 28
                && (Vector2)boltPoints.GetValue(0).GetType().GetField("Position", All).GetValue(boltPoints.GetValue(0)) == owner.Center,
                "one dust slot retains all Locator lightning points at the exact Psychic center");

            Reset();
            emit(owner, 5f, 5.05f, 1f, 1f, true);
            Dust[] outward = GuidedShapes();
            Check(outward.Length == 6 && outward.Sum(d => Points(d).Length) == 54,
                "eruption retains six nine-point triangles using exactly six dust slots");
            Dust triangle = outward[0];
            float previousDistance = 0;
            for (int i = 0; i < 10; i++)
            {
                Step();
                float distance = Vector2.Distance(Center(triangle), owner.Center);
                Check(distance >= previousDistance && triangle.active, "outgoing triangle flings outward continuously");
                previousDistance = distance;
            }
            Vector2 settled = Center(triangle);
            for (int i = 0; i < 3; i++) Step();
            Check(Vector2.Distance(Center(triangle), settled) < 0.002f && Get<Vector2>(triangle.customData, "Velocity") == Vector2.Zero,
                "outgoing triangle stops before its normal exit");
            Step();
            Check(outward.All(d => d.active && !Guided(d))
                && Points(triangle).All(p => Math.Abs(Get<float>(p, "Scale") - .85f) < .000001f && Get<float>(p, "FadeIn") == 1f),
                "outgoing triangles retain exact native scale/fade state when guidance releases");
            int exitTicks = 0;
            while (exitTicks++ < 180 && outward.Any(d => d.active)) Step();
            Check(outward.All(d => !d.active), "released triangles finish their ordinary native dust exit and despawn");
            Console.WriteLine($"Psychic Locator dust: one-slot nine-point intake, center lightning, six one-slot triangles, native exit {exitTicks} ticks.");

            Reset();
            var slowed = new SlowedPsychic();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(slowed, owner);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(owner, slowed);
            emit(owner, 5f, 5.05f, 1f, 1f, true);
            outward = GuidedShapes();
            for (int i = 0; i < 14; i++) Step();
            Check(outward.All(Guided), "SlowedPsychic also slows the triangle fling for inspection");
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) { before(); after(); }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Check(allocated == 0, "pooled native triangle guidance allocates no memory during motion");
            Console.WriteLine($"Psychic triangle guidance: {allocated} managed bytes across 120 updates of six triangles.");
            owner.active = false; Step();
            Check(outward.All(d => !Guided(d)), "removed owners release their guided dust safely");
        }
        finally
        {
            clear();
            foreach (Dust dust in GameMain.dust) dust.active = false;
            GameMain.dedServ = savedServer; GameMain.gameMenu = savedMenu;
            GameMain.screenWidth = savedWidth; GameMain.screenHeight = savedHeight; GameMain.screenPosition = savedScreen;
        }
    }
}
