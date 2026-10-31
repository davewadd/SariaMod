using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode.SariaSoundSync;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckWaterDash()
    {
        uint tick = 99000;
        void Pool()
        {
            ResetTiles();
            for (int x = 15; x < 240; x++)
            for (int y = 30; y < 240; y++)
            {
                var tile = GameMain.tile[x, y];
                tile.LiquidType = LiquidID.Water; tile.LiquidAmount = 255;
            }
        }
        Saria Swimmer()
        {
            Saria s = NewSaria(); s.Transform = 1;
            s.Projectile.position = new Vector2(1600, 1600);
            s.Projectile.wet = true;
            Set(s, "_linkCableManual", true);
            return s;
        }
        FairyPlayer controls = NewOwner();
        void Step(Saria s, Vector2 input, bool jump = false)
        {
            Tick(++tick);
            Call(s, "ApplyControlledMovement", controls.Player, controls, true, input, jump,
                jump && !Get<bool>(s, "_linkCableJumpWasHeld"), input.Y < 0, 0f);
        }
        void DoubleTap(Saria s, Vector2 input)
        { Step(s, input); Step(s, Vector2.Zero); Step(s, input); }
        MethodInfo sound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        int sounds = 0, leaps = 0;
        VisualSound recordSound = (in SoundStyle style, Vector2? location) =>
        {
            bool leap = style.SoundPath == SoundID.Splash.SoundPath && style.Volume == SoundID.Splash.Volume;
            Check((leap || style.SoundPath == "SariaMod/Sounds/Water2" && style.Volume == .55f) && location.HasValue,
                "dash and water exit use their distinct existing water cues at Saria's position");
            if (leap) leaps++;
            sounds++; return default;
        };
        HookEndpointManager.Add(sound, recordSound);
        try
        {
            foreach (Vector2 direction in new[] { -Vector2.UnitX, Vector2.UnitX, -Vector2.UnitY, Vector2.UnitY })
            {
                Pool(); Saria s = Swimmer(); s.SariaTalking = true;
                s.Projectile.damage = 137; s.Projectile.originalDamage = 137;
                int activeProjectiles = 0;
                foreach (Projectile p in GameMain.projectile) if (p.active) activeProjectiles++;
                int beforeSounds = sounds;
                DoubleTap(s, direction);
                Check(Vector2.Dot(s.Projectile.velocity, direction) < 0 && Get<int>(s, "waterDashDirection") > 0,
                    "double-tap starts immediately with a small opposite push in each direction");
                int originalFrame = s.Projectile.frame;
                using ((IDisposable)Call(s, "BeginWaterDashDraw"))
                    Check(s.Projectile.frame == (direction.Y > 0 ? 97 : 40), "dash presentation starts in its chosen direction immediately without waiting for the animation clock");
                Check(s.Projectile.frame == originalFrame, "dash drawing restores the actual animation frame");
                float lastSpeed = -2f;
                float pullback = -Vector2.Dot(s.Projectile.velocity, direction);
                for (int i = 0; i < 12; i++)
                {
                    Step(s, direction);
                    float speed = Vector2.Dot(s.Projectile.velocity, direction);
                    Check(speed >= lastSpeed && speed <= 14.5f, "startup eases continuously into thrust");
                    lastSpeed = speed;
                    if (speed < 0) pullback -= speed;
                }
                Near(pullback, 8f, "startup has a noticeable eight-pixel pullback");
                for (int i = 0; i < 40; i++) Step(s, direction);
                Check(s.Projectile.velocity == direction * 14.5f && sounds == beforeSounds + 1,
                    "holding underwater sustains the speed without repeating its opening sound");
                Vector2 release = s.Projectile.position;
                float previousSpeed = 14.5f;
                for (int i = 0; i < 14; i++)
                {
                    Step(s, Vector2.Zero);
                    float speed = s.Projectile.velocity.Length();
                    Check(speed < previousSpeed, "braking visibly decelerates every update");
                    previousSpeed = speed;
                }
                Vector2 afterBrake = s.Projectile.position;
                Check(previousSpeed > 0f && previousSpeed < 1.5f,
                    "most dash speed is lost before the gentle forward drift begins");
                for (int i = 0; i < 20; i++)
                {
                    Step(s, Vector2.Zero);
                    float speed = Vector2.Dot(s.Projectile.velocity, direction);
                    Check(speed >= 0f && speed < previousSpeed,
                        "the remaining current slows continuously without reversing direction or accelerating again");
                    previousSpeed = speed;
                }
                float drift = Vector2.Dot(s.Projectile.position - afterBrake, direction);
                float glide = Vector2.Distance(release, s.Projectile.position);
                // The previous stop ended about 55.4 pixels after release.
                float extraTravel = glide - 55.4f;
                Console.WriteLine($"Water dash: direction={direction}, pullback={pullback}, forwardGlide={glide}, tailDrift={drift}, extraTravel={extraTravel}, finalVelocity={s.Projectile.velocity}");
                Check(drift > 8f && drift < 16f && extraTravel > 16f && extraTravel < 32f
                    && s.Projectile.velocity == Vector2.Zero && !Get<bool>(s, "waterDashBraking")
                    && Get<int>(s, "waterDashDirection") == 0,
                    "release settles forward with only one to two tiles of extra travel compared with the old stop");
                int afterProjectiles = 0;
                foreach (Projectile p in GameMain.projectile) if (p.active) afterProjectiles++;
                Check(s.Projectile.damage == 137 && s.Projectile.originalDamage == 137 && s.Projectile.width == 48
                    && s.Projectile.height == 78 && s.SariaTalking && afterProjectiles == activeProjectiles,
                    "dash preserves ordinary contact damage and body size, adds no attack projectile and allows conversation");
            }
            Pool(); Saria delayed = Swimmer(); Step(delayed, Vector2.UnitX);
            for (int i = 0; i < 17; i++) Step(delayed, Vector2.Zero);
            Step(delayed, Vector2.UnitX);
            Check(Get<int>(delayed, "waterDashDirection") == 0, "widely spaced taps remain ordinary swimming");
            foreach (Action<Saria> disable in new Action<Saria>[] {
                s => s.Transform = 0, s => Set(s, "_linkCableManual", false), s => s.Projectile.position.Y = 350,
                s => s.Sleep = true, s => Set(s, "Cursed", true), s => s.Eating = 1, s => Set(s, "Sneezing", true),
                s => s.CanMove = 0 })
            {
                Saria disabled = Swimmer(); disable(disabled); int before = sounds;
                DoubleTap(disabled, Vector2.UnitX);
                Check(Get<int>(disabled, "waterDashDirection") == 0 && sounds == before,
                    "dash requires manual water-form swimming and obeys protected movement states");
            }
            Saria jump = Swimmer(); DoubleTap(jump, Vector2.UnitX); Step(jump, Vector2.Zero, jump: true);
            Check(Get<int>(jump, "waterDashDirection") == 0 && jump.Projectile.velocity.X == 0
                && jump.Projectile.velocity.Y < 0 && Get<bool>(jump, "_linkCableGravity"),
                "a fresh jump ends a dash and uses the existing jump rather than carrying dash momentum into air");
            foreach (Vector2 direction in new[] { -Vector2.UnitX, Vector2.UnitX, -Vector2.UnitY, Vector2.UnitY })
            {
                Pool(); Saria wall = Swimmer();
                int x = direction.X < 0 ? 98 : 104, y = direction.Y < 0 ? 98 : 107;
                for (int i = 90; i < 112; i++)
                    if (direction.X != 0) Tile(x, i); else Tile(i, y);
                DoubleTap(wall, direction);
                for (int i = 0; i < 20; i++) Step(wall, direction);
                Rectangle body = (Rectangle)typeof(Saria).GetMethod("GetDetectorBodyRect", All).Invoke(null,
                    new object[] { wall.Projectile.position, wall.Projectile.width, wall.Projectile.spriteDirection });
                Check(!Collision.SolidCollision(body.TopLeft(), body.Width, body.Height)
                    && Get<int>(wall, "waterDashDirection") == 0,
                    "all four dash directions stop at native tile collision without tunneling");
            }
            Pool(); Saria surface = Swimmer(); surface.Projectile.position.Y = 510;
            int beforeLeap = leaps;
            DoubleTap(surface, -Vector2.UnitY);
            for (int i = 0; i < 24; i++) Step(surface, -Vector2.UnitY);
            Check(!Get<bool>(surface, "_waterSurfaceHeld") && Get<int>(surface, "waterDashDirection") == 0
                && Get<bool>(surface, "waterDashLaunching") && Get<bool>(surface, "_linkCableGravity")
                && surface.Projectile.position.Y < 360f && surface.Projectile.velocity.Y < 0,
                "upward dash launches high out of water and held Up cannot cancel the ballistic arc");
            Check(leaps == beforeLeap + 1, "actual water exit emits one stronger leap sound");
            Step(surface, Vector2.Zero); Step(surface, -Vector2.UnitY);
            Check(!Get<bool>(surface, "waterDashLaunching") && !Get<bool>(surface, "_linkCableGravity"),
                "release and fresh Up deliberately returns the launch to normal hovering");
            Pool(); Saria exit = Swimmer(); DoubleTap(exit, Vector2.UnitX);
            for (int i = 0; i < 8; i++) Step(exit, Vector2.UnitX);
            ResetTiles();
            for (int i = 0; i < 20; i++) Step(exit, Vector2.UnitX);
            Check(Get<int>(exit, "waterDashDirection") == 0 && exit.Projectile.velocity.X < 1f,
                "leaving liquid ends sustained dash speed even when the direction is still held");
            Check(!Get<bool>(exit, "waterDashLaunching"), "vanishing water cannot fake crossing a water boundary");
            CheckWaterFieldDashExits(Swimmer, DoubleTap, Step);
            CheckWaterDashPoseTransitions(Swimmer);
            Pool(); Saria owner = Swimmer(); DoubleTap(owner, Vector2.UnitX);
            int beforePacket = sounds;
            byte[] packet = Send(owner);
            GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
            Saria server = NewSaria(); Receive(server, packet, owner.Projectile.position, owner.Projectile.velocity);
            byte[] relay = Send(server);
            GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
            Saria observer = NewSaria(); Receive(observer, relay, owner.Projectile.position, owner.Projectile.velocity);
            Check(Get<byte>(observer, "waterDashVisual") == Get<byte>(owner, "waterDashVisual")
                && Get<ushort>(observer, "waterDashSequence") == Get<ushort>(owner, "waterDashSequence")
                && Get<int>(observer, "waterDashDirection") == 0 && sounds == beforePacket,
                "owner-to-server-to-observer sync carries visual state without simulating dash controls or replaying its sound");
            Vector2 remotePosition = observer.Projectile.position;
            Call(observer, "ApplyControlledMovement", controls.Player, controls, false, Vector2.UnitX, false, false, false, 0f);
            Check(observer.Projectile.position == remotePosition, "observers cannot integrate a second dash movement");
            CheckWaterDashBubbles(owner, observer, relay);
            Step(owner, Vector2.Zero);
            Receive(observer, Send(owner), owner.Projectile.position, owner.Projectile.velocity);
            Check((Get<byte>(observer, "waterDashVisual") & 16) != 0
                && Get<bool>(observer, "waterDashBubbleBurstPending"), "braking reaches observers as its own feedback event");
            Set(observer, "waterDashBubbleBurstPending", false);
            Receive(observer, Send(owner), owner.Projectile.position, owner.Projectile.velocity);
            Check(!Get<bool>(observer, "waterDashBubbleBurstPending"), "duplicate brake packets do not replay the stopping burst");
            Call(owner, "SetWaterDashVisual", (byte)32, true);
            Receive(observer, Send(owner), owner.Projectile.position, owner.Projectile.velocity);
            Check((Get<byte>(observer, "waterDashVisual") & 32) != 0
                && Get<bool>(observer, "waterDashBubbleBurstPending") && !Get<bool>(observer, "waterDashLaunching"),
                "launch feedback is relayed without observers starting their own gravity simulation");
            Call(owner, "SetWaterDashVisual", (byte)0, false);
            Receive(observer, Send(owner), owner.Projectile.position, owner.Projectile.velocity);
            Check(!Get<bool>(observer, "waterDashBubbleBurstPending"), "a completed event cannot leave a delayed bubble burst pending");
            GameMain.projectile[0] = observer.Projectile;
            Type soundSync = typeof(Saria).Assembly.GetType("SariaMod.Netcode.SariaSoundSync.SariaSoundSyncMessage", true);
            Console.WriteLine("Water dash sound fixture: " + soundSync.Assembly.Location + ", methods="
                + string.Join(",", Array.ConvertAll(soundSync.GetMethods(All), method => method.Name)));
            soundSync.GetMethod("PlaySound", All).Invoke(null, new object[] { (byte)observer.Projectile.owner,
                (short)observer.Projectile.identity, SariaSoundId.WaterDash });
            Check(sounds == beforePacket + 1, "the existing multiplayer sound route resolves the new water cue");
            int remoteLeap = leaps;
            soundSync.GetMethod("PlaySound", All).Invoke(null, new object[] { (byte)observer.Projectile.owner,
                (short)observer.Projectile.identity, SariaSoundId.WaterLeap });
            Check(leaps == remoteLeap + 1, "multiplayer uses the same stronger water-leap sound");
            Saria stale = NewSaria(); Set(owner, "waterDashVisual", (byte)2);
            Receive(stale, Send(owner), owner.Projectile.position, Vector2.Zero);
            Check(!Get<bool>(stale, "waterDashBubbleBurstPending"), "joining after a completed dash does not replay its old burst");
        }
        finally
        {
            HookEndpointManager.Remove(sound, recordSound);
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; GameMain.dedServ = true;
            GameMain.projectile[0] = new Projectile(); ResetTiles();
        }
        Console.WriteLine("PASS: water dash input, four directions, release braking, protected states, unchanged damage, collision, effects and multiplayer relay.");
    }

    private static void CheckWaterDashPoseTransitions(Func<Saria> swimmer)
    {
        foreach (byte phase in new byte[] { 8, 16, 32 })
        foreach (int frame in new[] { 97, 98 })
        {
            Saria s = swimmer(); s.Projectile.frame = frame; s.Projectile.rotation = 0.17f;
            s.Projectile.velocity = new Vector2(2f, 4f);
            Set(s, "waterDashVisual", (byte)(phase | 4));
            using ((IDisposable)Call(s, "BeginWaterDashDraw"))
                Check(s.Projectile.frame == (phase == 8 ? 97 : frame) && s.Projectile.rotation == .17f,
                    "downward thrust starts falling immediately, while braking and leap keep normal falling without rotation");
            Check(s.Projectile.frame == frame && s.Projectile.rotation == .17f,
                "dash drawing does not alter persistent animation state");
            Console.WriteLine($"Water dash falling pose: phase={phase}, original={frame}, drawn={typeof(Saria).GetProperty("WaterDashDrawFrame", All).GetValue(s)}");
        }
        foreach (int direction in new[] { 1, 2, 3, 4 })
        {
            Saria s = swimmer(); Set(s, "waterDashVisual", (byte)(8 | direction));
            foreach (int age in new[] { 0, 6, 13, 14, 27, 28, 150 })
            {
                Set(s, "waterDashVisualAge", age);
                int step = (int)(age * 1.1f / 15f);
                using ((IDisposable)Call(s, "BeginWaterDashDraw"))
                    Check(s.Projectile.frame == (direction == 4 ? 97 + step % 2 : 40 + step % 3),
                        "all directional dash poses play only ten percent faster than normal locomotion");
            }
        }
    }

    private static void CheckWaterFieldDashExits(Func<Saria> swimmer, Action<Saria, Vector2> doubleTap,
        Action<Saria, Vector2, bool> step)
    {
        ResetTiles();
        var liquid = new WaterBallLiquidSystem(); liquid.OnWorldLoad();
        Projectile core = new Projectile { active = true, whoAmI = 90, identity = 901, owner = 0 };
        WaterSummon summon = new WaterSummon();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(summon, core);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(core, summon);
        Projectile field = new Projectile { active = true, whoAmI = 91, identity = 902, owner = 0 };
        WaterSummonField water = new WaterSummonField();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(water, field);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(field, water);
        GameMain.projectile[90] = core; GameMain.projectile[91] = field;
        field.ai[0] = core.identity;
        Call(water, "SynchronizeWithCore", core);
        field.Center = new Vector2(1624, 1632); field.scale = 120f / 28f;
        try
        {
            foreach (Vector2 direction in new[] { -Vector2.UnitX, Vector2.UnitX, -Vector2.UnitY, Vector2.UnitY })
            {
                Saria s = swimmer(); doubleTap(s, direction);
                for (int i = 0; i < 40 && !Get<bool>(s, "waterDashLaunching"); i++) step(s, direction, false);
                Console.WriteLine($"Water field exit: direction={direction} position={s.Projectile.position} velocity={s.Projectile.velocity} launch={Get<bool>(s, "waterDashLaunching")}");
                Check(Get<bool>(s, "waterDashLaunching") && Get<bool>(s, "_linkCableGravity")
                    && Vector2.Dot(s.Projectile.velocity, direction) >= 17.9f,
                    "the actual curved water field boundary allows outward launches through all four sides");
            }
        }
        finally { core.active = field.active = false; liquid.OnWorldUnload(); }
    }

    private static void CheckWaterDashBubbles(Saria owner, Saria observer, byte[] packet)
    {
        Type bubbleType = typeof(Saria).Assembly.GetType("SariaMod.Dusts.WaterBallAirBubbleDust", true);
        ModDust bubble = (ModDust)Activator.CreateInstance(bubbleType, true);
        typeof(ModDust).GetProperty("Type", All).SetValue(bubble, 502);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(bubbleType)
            .GetProperty("Instance", All).SetValue(null, bubble);
        var particles = new List<Dust>();
        Func<Vector2, int, Vector2?, int, Color, float, Dust> spawn = (p, type, v, alpha, color, scale) =>
        {
            Check(type == 502, "dash reuses existing air bubbles");
            var dust = new Dust { position = p, active = true }; particles.Add(dust); return dust;
        };
        MethodInfo method = typeof(Dust).GetMethod("NewDustPerfect", All);
        HookEndpointManager.Add(method, spawn);
        try
        {
            GameMain.dedServ = false;
            foreach (Dust dust in GameMain.dust) dust.active = false;
            foreach (Saria actor in new[] { owner, observer })
            {
                Tick(GameMain.GameUpdateCount + 1);
                particles.Clear(); Call(actor, "UpdateWaterDashVisuals");
                Check(particles.Count == 28 && !Get<bool>(actor, "waterDashBubbleBurstPending"),
                    "both controlling and observing clients receive one substantial opening bubble burst");
                foreach (Dust dust in particles) Check(dust.velocity.Y < 0 && dust.scale >= .8f && dust.scale <= 1.5f,
                    "dash bubbles have visible varied sizes and rise through the water");
            }
            particles.Clear(); Receive(observer, packet, observer.Projectile.position, observer.Projectile.velocity);
            Call(observer, "UpdateWaterDashVisuals");
            Check(particles.Count == 0, "duplicate position packets do not duplicate the opening burst");
            for (int i = 0; i < 9; i++) { Tick(GameMain.GameUpdateCount + 1); Call(observer, "UpdateWaterDashVisuals"); }
            Check(particles.Count == 12, "held dash produces a bounded stream of bubbles between updates");
            Set(observer, "waterDashVisual", (byte)2); particles.Clear();
            for (int i = 0; i < 9; i++) Call(observer, "UpdateWaterDashVisuals");
            Check(particles.Count == 0, "stopping the dash stops its extra bubble stream");
            Set(observer, "waterDashVisual", (byte)(2 | 16));
            Set(observer, "waterDashBubbleBurstPending", true);
            Call(observer, "UpdateWaterDashVisuals");
            Check(particles.Count == 20, "braking emits a distinct forward bubble burst");
            foreach (Dust dust in particles) Check(dust.velocity.X > -0.6f, "braking water is pushed ahead of the dash");
            Array images = Get<Array>(observer, "waterDashImages");
            int CountImages()
            {
                int count = 0;
                foreach (object image in images) if ((int)image.GetType().GetField("Life").GetValue(image) > 0) count++;
                return count;
            }
            Check(CountImages() > 0 && images.Length == 6, "dash and brake retain a bounded set of six afterimages");
            Set(observer, "waterDashVisual", (byte)2);
            for (int i = 0; i < 18; i++) Call(observer, "UpdateWaterDashAfterimages");
            Check(CountImages() == 0, "afterimages fade completely after the dash stops");
        }
        finally { HookEndpointManager.Remove(method, spawn); GameMain.dedServ = true; }
    }
}
