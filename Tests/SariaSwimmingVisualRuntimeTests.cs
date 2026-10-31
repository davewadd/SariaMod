using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckSwimmingVisuals()
    {
        Type bubbleType = typeof(Saria).Assembly.GetType("SariaMod.Dusts.WaterBallAirBubbleDust", true);
        ModDust airBubble = (ModDust)Activator.CreateInstance(bubbleType, true);
        Dust colorBubble = new Dust { alpha = 85 };
        Color darkBubble = airBubble.GetAlpha(colorBubble, Color.Black).Value;
        Check(darkBubble.R >= 35 && darkBubble.B >= 55 && darkBubble.B < 65,
            "air bubbles have a faint but visible blue-gray floor in pitch black");
        Color dimLight = new Color(30, 36, 42);
        Color dimBubble = airBubble.GetAlpha(colorBubble, dimLight).Value;
        Color normalDim = dimLight * (1f - colorBubble.alpha / 255f);
        Check(dimBubble.R > normalDim.R && dimBubble.B > normalDim.B
            && dimBubble.R >= darkBubble.R && dimBubble.B >= darkBubble.B,
            "dim ambient light cannot fall below the new bubble visibility floor");
        Check(airBubble.GetAlpha(colorBubble, Color.White) == Color.White * (1f - colorBubble.alpha / 255f),
            "fully lit bubbles keep their existing opacity");
        airBubble.OnSpawn(colorBubble);
        Check(colorBubble.noLight, "air bubbles do not illuminate themselves in darkness");
        typeof(ModDust).GetProperty("Type", All).SetValue(airBubble, 502);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(bubbleType).GetProperty("Instance", All).SetValue(null, airBubble);
        var bubbles = new List<Dust>();
        int rings = 0;
        Func<Vector2, int, Vector2?, int, Color, float, Dust> spawn = (p, type, v, alpha, color, scale) =>
        {
            Check(type == 502, "swimming reuses the existing air bubble dust");
            var dust = new Dust { active = true, type = type, scale = scale };
            airBubble.OnSpawn(dust);
            dust.position = p;
            dust.velocity = v ?? Vector2.Zero;
            bubbles.Add(dust);
            return dust;
        };
        Action<IEntitySource, Vector2, int, float, int> ring = (source, p, owner, gravity, flags) => rings++;
        MethodInfo newDust = typeof(Dust).GetMethod("NewDustPerfect", All);
        MethodInfo spawnPair = typeof(PsychicJumpPlatformProjectile).GetMethod("SpawnPair", All);
        HookEndpointManager.Add(newDust, spawn);
        HookEndpointManager.Add(spawnPair, ring);
        bool savedDedicated = GameMain.dedServ;
        uint tick = 90000;
        void FillPool()
        {
            ResetTiles();
            for (int x = 23; x <= 30; x++)
            for (int y = 23; y <= 32; y++)
            {
                var tile = GameMain.tile[x, y];
                tile.LiquidType = LiquidID.Water;
                tile.LiquidAmount = 255;
            }
        }
        void Advance(Saria saria)
        {
            Tick(++tick);
            Call(saria, "UpdatePsychicMovementWaves");
        }
        void CheckLegDrawing(Saria saria, bool formal)
        {
            var animator = saria.IdleAnimator;
            SariaIdleAnimator.LegState original = animator.CurrentLegState;
            foreach (SariaIdleAnimator.LegState state in Enum.GetValues<SariaIdleAnimator.LegState>())
            {
                animator.CurrentLegState = state;
                bool ready = animator.IsSneezeReady;
                for (int frame = 0; frame < 4; frame++)
                {
                    int drawn = (int)Call(animator, "GetLegDrawFrame", saria.Projectile, frame);
                    Check(drawn == (formal ? 8 : (int)state * 4) + frame,
                        "swimming keeps formal idle leg frames while other conditions retain the normal leg cycle");
                    Check(animator.CurrentLegState == state && animator.IsSneezeReady == ready,
                        "formal swimming drawing cannot change the logical leg state or sneeze readiness");
                }
            }
            animator.CurrentLegState = original;
        }
        try
        {
            GameMain.dedServ = false;
            foreach (Dust dust in GameMain.dust) dust.active = false;
            FillPool();
            foreach (bool observer in new[] { false, true })
            foreach (bool moving in new[] { false, true })
            {
                GameMain.netMode = NetmodeID.MultiplayerClient;
                GameMain.myPlayer = observer ? 1 : 0;
                Saria saria = NewSaria();
                saria.Projectile.wet = true;
                saria.Projectile.frame = moving ? 40 : 0;
                saria.Projectile.velocity.X = moving ? 1f : 0f;
                saria.SariaTalking = true;
                Vector2 position = saria.Projectile.position, velocity = saria.Projectile.velocity;
                int frame = saria.Projectile.frame;
                bubbles.Clear(); rings = 0;
                float minimum = float.MaxValue, maximum = float.MinValue;
                for (int i = 0; i < 600; i++)
                {
                    Advance(saria);
                    Check(Get<bool>(saria, "swimmingVisualActive"), "unsupported submerged idle and flight both use swimming visuals");
                    saria.Projectile.gfxOffY = 3.75f;
                    using ((IDisposable)Call(saria, "BeginSwimmingDraw"))
                    {
                        float offset = saria.Projectile.gfxOffY - 3.75f;
                        minimum = Math.Min(minimum, offset); maximum = Math.Max(maximum, offset);
                        Check(Math.Abs(offset) <= 2.101f, "swimming bob remains within 2.1 pixels");
                    }
                    Near(saria.Projectile.gfxOffY, 3.75f, "drawing restores the original graphics offset");
                    Check(saria.Projectile.position == position && saria.Projectile.velocity == velocity
                        && saria.Projectile.frame == frame && saria.Projectile.frameCounter == 0
                        && saria.CanMove == 1 && !saria.Projectile.netUpdate,
                        "swimming visuals leave physical movement, animation, permissions and network update state alone");
                }
                Check(minimum < -0.5f && maximum > 0.5f, "a subtle full bob cycle is visible without changing the body position");
                Check(rings == 0, "submerged support and flight entry use bubbles instead of psychic rings");
                Check(bubbles.Count >= (moving ? 38 : 18) && bubbles.Count <= (moving ? 67 : 25),
                    $"modest body bubble emission: moving={moving}, count={bubbles.Count}");
                Check(bubbles.Exists(d => d.position.X < saria.Projectile.Center.X)
                    && bubbles.Exists(d => d.position.X > saria.Projectile.Center.X)
                    && bubbles.Exists(d => d.position.Y < saria.Projectile.Center.Y)
                    && bubbles.Exists(d => d.position.Y > saria.Projectile.Center.Y),
                    "bubbles surround the body instead of emitting only at the feet");
                foreach (Dust dust in bubbles)
                    Check(dust.scale >= 0.55f && dust.scale <= 0.9f && dust.velocity.Y < 0f
                        && dust.noGravity && saria.Projectile.Hitbox.Contains(dust.position.ToPoint()),
                        "small body bubbles rise naturally from within the body's liquid area");
                Check(Get<float>(saria, "psychicFeetOpacity") <= 0.001f, "psychic foot glow fades away while swimming");
                CheckLegDrawing(saria, true);
                Console.WriteLine($"Swimming sample: observer={observer}, moving={moving}, bubblesPerTenSeconds={bubbles.Count}, rings={rings}, bobRange={minimum:F2}..{maximum:F2}");

                int expectedPacketLength = Send(saria).Length;
                Set(saria, "_dbgGroundTouching", true);
                for (int i = 0; i < 90; i++) Advance(saria);
                Check(!Get<bool>(saria, "swimmingVisualActive") && Get<float>(saria, "psychicFeetOpacity") == 1f,
                    "standing on the liquid bed restores the original feet effect");
                CheckLegDrawing(saria, false);
                Check(Send(saria).Length == expectedPacketLength, "swimming adds no synchronized fields");
            }

            foreach (bool observer in new[] { false, true })
            foreach (int facing in new[] { -1, 1 })
            {
                FillPool();
                for (int x = 23; x <= 30; x++)
                for (int y = 23; y < 27; y++) GameMain.tile[x, y].LiquidAmount = 0;
                GameMain.netMode = NetmodeID.MultiplayerClient;
                GameMain.myPlayer = observer ? 1 : 0;
                Saria shoulders = NewSaria(); shoulders.Projectile.wet = true;
                shoulders.Projectile.spriteDirection = facing;
                shoulders.SariaTalking = true;
                bubbles.Clear(); rings = 0;
                for (int i = 0; i < 90; i++) Advance(shoulders);
                Check(Get<bool>(shoulders, "swimmingVisualActive") && rings == 0 && bubbles.Count > 0,
                    "shoulder-deep water enables bubbles and suppresses flat rings on owner and observer");
                Check(Get<float>(shoulders, "psychicFeetOpacity") <= 0.001f,
                    "shoulder-deep water hides the psychic feet effect while the head remains dry");
                CheckLegDrawing(shoulders, true);
                Check(bubbles.TrueForAll(d => d.position.Y >= 432f), "shoulder-deep bubbles only spawn beneath the actual surface");
                Check(shoulders.SariaTalking && shoulders.Projectile.frame == 0 && shoulders.CanMove == 1,
                    "shoulder threshold leaves dialogue and ordinary animation state alone");
                shoulders.Projectile.position.Y -= 2f;
                Advance(shoulders);
                Check(!Get<bool>(shoulders, "swimmingVisualActive"), "raising shoulders above water leaves the swimming condition");
                CheckLegDrawing(shoulders, false);
            }
            FillPool();
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            foreach (Action<Saria> block in new Action<Saria>[] {
                s => s.Sleep = true, s => Set(s, "IsPlayerAsleep", true), s => s.Eating = 3,
                s => Set(s, "Sneezing", true), s => s.ChannelState = 1, s => s.TransformTimer = 1,
                s => s.Projectile.frame = 44, s => s.Projectile.frame = 97, s => s.Projectile.ai[0] = 1 })
            {
                Saria saria = NewSaria(); Set(saria, "swimmingVisualBlend", 1f);
                block(saria);
                using ((IDisposable)Call(saria, "BeginSwimmingDraw"))
                    Near(saria.Projectile.gfxOffY, 0f, "other actions retain their original draw position");
            }

            Saria exit = NewSaria(); exit.Projectile.wet = true;
            Advance(exit);
            try
            {
                using ((IDisposable)Call(exit, "BeginSwimmingDraw"))
                    throw new InvalidOperationException("Expected swimming draw interruption");
            }
            catch (InvalidOperationException e) when (e.Message == "Expected swimming draw interruption") { }
            Near(exit.Projectile.gfxOffY, 0f, "interrupted drawing restores the graphics offset");
            exit.Projectile.wet = false; rings = 0;
            for (int i = 0; i < 90; i++) Advance(exit);
            Check(!Get<bool>(exit, "swimmingVisualActive") && Get<float>(exit, "swimmingVisualBlend") == 0f && rings > 0,
                "leaving liquid restores the original unsupported idle rings and clears bobbing");
            CheckLegDrawing(exit, false);

            foreach (bool shallow in new[] { false, true })
            {
                FillPool();
                Saria blocked = NewSaria(); blocked.Projectile.wet = true;
                if (shallow)
                    for (int x = 23; x <= 30; x++)
                    for (int y = 23; y <= 27; y++) GameMain.tile[x, y].LiquidAmount = 0;
                else blocked.Projectile.lavaWet = true;
                bubbles.Clear(); Advance(blocked);
                Check(!Get<bool>(blocked, "swimmingVisualActive") && bubbles.Count == 0,
                    "shallow immersion and lava do not receive water swimming bubbles");
            }
            FillPool();
            Saria server = NewSaria(); server.Projectile.wet = true;
            GameMain.netMode = NetmodeID.Server; GameMain.dedServ = true;
            bubbles.Clear(); Advance(server);
            Check(bubbles.Count == 0, "server does not create cosmetic bubbles");
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.dedServ = false;
            for (int i = 0; i < GameMain.maxDust / 2; i++) GameMain.dust[i].active = true;
            Saria crowded = NewSaria(); crowded.Projectile.wet = true;
            Advance(crowded);
            Check(bubbles.Count == 0, "body bubbles respect the shared dust capacity limit");
            Console.WriteLine("PASS: swimming bubbles, ring replacement, foot opacity, bounded draw-only bob, protected actions, dry/grounded recovery and local observer/server behavior.");
        }
        finally
        {
            HookEndpointManager.Remove(newDust, spawn);
            HookEndpointManager.Remove(spawnPair, ring);
            foreach (Dust dust in GameMain.dust) dust.active = false;
            GameMain.dedServ = savedDedicated;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            ResetTiles();
        }
    }
}
