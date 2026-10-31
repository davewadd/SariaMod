using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent;

internal static partial class WaterSummonDrawRuntimeTests
{
    private static void CheckRovaLiquidContact()
    {
        var visuals = new RovaLiquidContactVisuals();
        var liquids = new WaterBallLiquidSystem();
        var oldPixel = TextureAssets.MagicPixel;
        Vector2 oldScreen = Main.screenPosition;
        int oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
        object oldTime = typeof(Main).GetField("_gameUpdateCount", All).GetValue(null);
        MethodInfo play = typeof(SariaExtinguishSoundSystem).GetMethod("TryPlayLoop", All);
        MethodInfo stop = typeof(FadingSoundPlayer).GetMethod("Stop");
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        string soundPath = null;
        Func<bool> soundLifetime = null;
        int stopped = 0;
        Func<FadingSoundPlayer, Func<bool>, bool> recordPlay = (_, lifetime) =>
        {
            soundPath = (string)typeof(SariaExtinguishSoundSystem).GetField("SoundPath", All).GetRawConstantValue();
            soundLifetime = lifetime;
            return true;
        };
        Action<FadingSoundPlayer> recordStop = _ => stopped++;
        Action<int, int, float, float, float> ignoreLight = (_, _, _, _, _) => { };
        HookEndpointManager.Add(play, recordPlay);
        HookEndpointManager.Add(stop, recordStop);
        HookEndpointManager.Add(light, ignoreLight);
        try
        {
            foreach (Projectile projectile in Main.projectile) if (projectile != null) projectile.active = false;
            liquids.OnWorldLoad(); visuals.OnWorldLoad();
            Main.screenPosition = Vector2.Zero; Main.screenWidth = 2560; Main.screenHeight = 2000;
            TextureAssets.MagicPixel = Asset(Texture(99, 1, 1, 1));
            for (int x = 100; x < 106; x++)
            for (int y = 100; y < 106; y++) Main.tile[x, y].LiquidAmount = 255;
            Projectile beamProjectile = Attach(typeof(RovaBeam), 60, 400, 904);
            var beam = (RovaBeam)beamProjectile.ModProjectile;
            typeof(RovaBeam).GetField("SurfaceContactIsLiquid", All).SetValue(beam, true);
            typeof(RovaBeam).GetField("SurfaceContactReached", All).SetValue(beam, true);
            typeof(RovaBeam).GetField("LiquidContactPosition", All).SetValue(beam, new Vector2(1600, 1632));
            typeof(RovaBeam).GetField("SurfaceNormal", All).SetValue(beam, -Vector2.UnitX);
            typeof(RovaBeam).GetMethod("UpdateLiquidContactEffects", All).Invoke(beam, null);
            Check(soundPath == "SariaMod/Sounds/mist" && soundLifetime(),
                "Rova liquid clash starts Saria's extinguishing sound with a live-source predicate");
            commands.Clear();
            typeof(RovaLiquidContactVisuals).GetMethod("Draw", All).Invoke(null, null);
            DrawCommand[] tint = commands.Where(command => command.DestinationHeight == 2).ToArray();
            Check(tint.Length > 200 && tint.All(command => command.X >= 1600 && command.Y >= 1600 && command.Y < 1696),
                "native-water red tint is clipped to wet pixels and remains local to contact");
            Check(tint.All(command => command.Color.R > command.Color.G * 3 || command.Color.A < 3)
                && tint.Max(command => command.Color.A) > 100, "water contact produces a visible red tint");
            int firstAlpha = tint.Max(command => command.Color.A);
            typeof(RovaBeam).GetField("SurfaceContactIsLiquid", All).SetValue(beam, false);
            typeof(RovaBeam).GetMethod("UpdateLiquidContactEffects", All).Invoke(beam, null);
            Check(!soundLifetime() && stopped > 0, "sizzle stops when the beam leaves water");
            uint clock = (uint)typeof(Main).GetField("_gameUpdateCount", All).GetValue(null);
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, clock + 21);
            commands.Clear(); typeof(RovaLiquidContactVisuals).GetMethod("Draw", All).Invoke(null, null);
            Check(commands.Count > 0 && commands.Max(command => command.Color.A) < firstAlpha / 2,
                "the heated water spot fades smoothly after contact ends");
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, clock + 42);
            commands.Clear(); typeof(RovaLiquidContactVisuals).GetMethod("Draw", All).Invoke(null, null);
            Check(commands.Count == 0, "expired contact leaves no stuck foreground glow");

            for (int x = 100; x < 106; x++)
            for (int y = 100; y < 106; y++) Main.tile[x, y].LiquidAmount = 0;
            Projectile ball = Attach(typeof(WaterBall), 61, 300, 905);
            ball.Center = new Vector2(1800, 1600); ball.scale = 5;
            liquids.OnWorldLoad();
            typeof(RovaBeam).GetField("SurfaceContactIsLiquid", All).SetValue(beam, true);
            typeof(RovaBeam).GetField("LiquidContactPosition", All).SetValue(beam, new Vector2(1660, 1600));
            typeof(RovaBeam).GetMethod("UpdateLiquidContactEffects", All).Invoke(beam, null);
            commands.Clear(); typeof(RovaLiquidContactVisuals).GetMethod("Draw", All).Invoke(null, null);
            tint = commands.Where(command => command.DestinationHeight == 2).ToArray();
            Check(tint.Length > 200 && tint.All(command => Vector2.Distance(new Vector2(command.X + 1, command.Y + 1), ball.Center) <= 140),
                "water-ball contact tint follows its circular edge rather than a tile square");
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, clock + 45);
            ball.active = false;
            commands.Clear(); typeof(RovaLiquidContactVisuals).GetMethod("Draw", All).Invoke(null, null);
            Check(commands.Count == 0, "dismissed projectile water immediately loses the red overlay");
            beamProjectile.active = false;
            Check(!soundLifetime(), "removing the beam invalidates its managed sizzle lifetime");
        }
        finally
        {
            visuals.OnWorldUnload(); liquids.OnWorldUnload();
            HookEndpointManager.Remove(play, recordPlay); HookEndpointManager.Remove(stop, recordStop);
            HookEndpointManager.Remove(light, ignoreLight);
            TextureAssets.MagicPixel = oldPixel;
            Main.screenPosition = oldScreen; Main.screenWidth = oldWidth; Main.screenHeight = oldHeight;
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, oldTime);
        }
    }
}
