using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Audio;
using Terraria.Graphics.Light;
using ReLogic.Utilities;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static class SariaLinkCableRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        SariaLinkCableRuntimeTests.Run();
    }
}

internal static partial class SariaLinkCableRuntimeTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type Motion = typeof(Saria).Assembly.GetType("SariaMod.Items.Strange.SariaLinkCableMotion", true);
    private static int checks;
    private static int lastSerializedFieldCount;
    private delegate SlotId VisualSound(in SoundStyle style, Vector2? position);
    private sealed class CountingWriter : BinaryWriter
    {
        internal int Fields;
        internal CountingWriter(Stream stream) : base(stream) { }
        public override void Write(bool value) { Fields++; base.Write(value); }
        public override void Write(byte value) { Fields++; base.Write(value); }
        public override void Write(short value) { Fields++; base.Write(value); }
        public override void Write(ushort value) { Fields++; base.Write(value); }
        public override void Write(int value) { Fields++; base.Write(value); }
        public override void Write(uint value) { Fields++; base.Write(value); }
        public override void Write(float value) { Fields++; base.Write(value); }
    }
    private static object Call(object target, string method, params object[] args) =>
        (target.GetType().GetMethod(method, All) ?? throw new MissingMethodException(target.GetType().FullName, method)).Invoke(target, args);
    private static T Get<T>(object target, string field) => (T)(target.GetType().GetField(field, All) is FieldInfo info
        ? info.GetValue(target) : target.GetType().GetProperty(field, All).GetValue(target));
    private static void Set(object target, string field, object value)
    {
        if (target.GetType().GetField(field, All) is FieldInfo info) info.SetValue(target, value);
        else target.GetType().GetProperty(field, All).SetValue(target, value);
    }
    private static void Tick(uint tick) => typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + message);
        checks++;
    }
    private static void Near(float actual, float expected, string message) =>
        Check(Math.Abs(actual - expected) < 0.001f, $"{message}: actual={actual}, expected={expected}");
    private static void Register<T>(T instance) => typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
        .MakeGenericType(typeof(T)).GetProperty("Instance", All).SetValue(null, instance);
    private static Saria NewSaria()
    {
        var saria = new Saria { CanMove = 1 };
        var projectile = new Projectile { owner = 0, active = true, width = 48, height = 78,
            position = new Vector2(400, 400), type = 100, identity = 19, spriteDirection = 1 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, saria);
        return saria;
    }
    private static FairyPlayer NewOwner()
    {
        var player = new Player { whoAmI = 0, active = true, maxMinions = 3, maxRunSpeed = 3f,
            accRunSpeed = 6f, runAcceleration = 0.08f, runSlowdown = 0.2f, maxFallSpeed = 10f };
        var fairy = new FairyPlayer { LinkCable = true };
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
        // HealBall asks both, see SariaElectricDashPlayer.IsDashing. The index is the place in this list.
        var dash = new SariaElectricDashPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(dash, player);
        typeof(ModPlayer).GetProperty("Index", All).SetValue(dash, (ushort)1);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy, dash });
        Register(fairy);
        Register(dash);
        player.inventory[0].type = ItemID.Wood;
        player.ownedProjectileCounts[100] = 1;
        GameMain.player[0] = player;
        return fairy;
    }

    public static void Run()
    {
        SariaBarrierShotNativeInspection.Run();
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        GameMain.dedServ = true;
        GameMain.rand = new UnifiedRandom(17);
        GameMain.player = new Player[GameMain.maxPlayers + 1];
        for (int i = 0; i < GameMain.player.Length; i++) GameMain.player[i] = new Player();
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        GameMain.dust = new Dust[6001];
        for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust { dustIndex = i };
        var shapeDust = new SariaMod.Dusts.LocatorLightShapeDust();
        int shapeType = (int)typeof(DustLoader).GetMethod("ReserveDustID", All).Invoke(null, null);
        typeof(ModDust).GetProperty("Type", All).SetValue(shapeDust, shapeType);
        ((System.Collections.Generic.IList<ModDust>)typeof(DustLoader).GetField("dusts", All).GetValue(null)).Add(shapeDust);
        Register(shapeDust);
        var ringDust = new SariaMod.Dusts.PsychicRingShapeDust();
        int ringType = (int)typeof(DustLoader).GetMethod("ReserveDustID", All).Invoke(null, null);
        typeof(ModDust).GetProperty("Type", All).SetValue(ringDust, ringType);
        ((System.Collections.Generic.IList<ModDust>)typeof(DustLoader).GetField("dusts", All).GetValue(null)).Add(ringDust);
        Register(ringDust);
        GameMain.npc = new NPC[GameMain.maxNPCs + 1];
        for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC();
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        ResetTiles();
        var heal = new HealBall();
        typeof(ModItem).GetProperty("Entity", All).SetValue(heal, new Item { type = ItemID.Wood });
        Register(heal);
        Register(NewSaria());
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "armglow")
        {
            CheckArmGlowTrailFade();
            CheckArmGlowLifetime();
            CheckNetworkRoundTrips();
            Console.WriteLine($"PASS: {checks} arm glow fade assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "passage")
        {
            CheckManualHeadCollision();
            CheckThreeTileEntrances();
            CheckAirGapPassages();
            CheckNetworkRoundTrips();
            Console.WriteLine($"PASS: {checks} Link Cable head/body passage, furniture and synchronization assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "sneeze")
        {
            CheckSneezeAnimationExitCleanup();
            CheckSneezeInterruption();
            CheckLinkCableStateRestrictions();
            CheckChargingDirectionChanges();
            CheckEatingCounterSteps();
            CheckNetworkRoundTrips();
            Console.WriteLine($"PASS: {checks} sneeze cleanup, charging, protected-state and synchronization assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "charging-arms")
        {
            CheckWeakenedDialogueMenu();
            CheckChargingDirectionChanges();
            CheckPlayerProjectileInputHandoff();
            CheckHealBallUiInput();
            CheckNetworkRoundTrips();
            Console.WriteLine($"PASS: {checks} charging arm release, controls, cancellation and synchronization assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "wetwall")
        {
            CheckStandingWetWall();
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "corner")
        {
            CheckStandingWetWall();
            CheckDescendingFollowCorner();
            CheckNearbyPlayerWallNativeBoundary();
            CheckFollowPlatformDrop();
            CheckNetworkRoundTrips();
            Console.WriteLine($"PASS: {checks} descending corner, wall, platform and synchronization assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "apex")
        {
            CheckWalkStartupVisual();
            CheckJumpPeakVisual();
            CheckFollowApexVisual();
            CheckNetworkRoundTrips();
            Console.WriteLine($"PASS: {checks} furniture, jump, walk startup, dialogue and synchronization assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "follow")
        {
            CheckLinkCableStateRestrictions();
            CheckManualShoreGeometry();
            CheckRelaxedFollow();
            CheckLinkCableWaterSurface();
            CheckWaterDash();
            CheckControlsAndOrders();
            CheckNetworkRoundTrips();
            Console.WriteLine($"PASS: {checks} restored Follow and shared control runtime assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "facing")
        {
            CheckLinkCableAttackFacing();
            CheckLinkCableStateRestrictions();
            CheckPlayerProjectileInputHandoff();
            CheckControlsAndOrders();
            CheckManualControlRefinements();
            CheckChargingDirectionChanges();
            CheckSneezeInterruption();
            CheckNetworkRoundTrips();
            CheckLinkCableCamera();
            Console.WriteLine($"PASS: {checks} Link Cable facing, control, camera and synchronization runtime assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "water")
        {
            CheckNewTargetAndVisualRules();
            CheckWaterShotTileEdges();
            CheckWaterFastPlanner();
            Console.WriteLine($"PASS: {checks} water shot planner, ball arrival and tile edge assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "psychic-movement")
        {
            CheckPsychicMovementWaves();
            CheckFlatRingGeometry();
            Console.WriteLine($"PASS: {checks} psychic movement visual runtime assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "psychic-attack")
        {
            CheckPsychicAttack();
            Console.WriteLine($"PASS: {checks} psychic attack runtime assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "psychic")
        {
            CheckPsychicAttack();
            CheckPsychicDust();
            Console.WriteLine($"PASS: {checks} psychic attack runtime assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "oldpsychic")
        {
            CheckOldPsychicStaff();
            Console.WriteLine($"PASS: {checks} oldpsychic staff assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "staff")
        {
            CheckOldPsychicStaff();
            CheckBarrierStaffMultiplayer();
            Console.WriteLine($"PASS: {checks} Testing Staff selection and multiplayer assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "locator")
        {
            CheckPsychicShimmer();
            CheckLocatorShimmerRendering();
            CheckTestingStaffCount();
            Console.WriteLine($"PASS: {checks} locator and shared psychic shimmer runtime assertions.");
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_TEST_FILTER") == "barrier")
        {
            CheckPsychicShimmer();
            CheckBarrierStaffMultiplayer();
            CheckFlashBarrierReflection();
            CheckBarrierCoreAndSlots();
            Console.WriteLine($"PASS: {checks} barrier visuals, audio, reflection, lifecycle and multiplayer assertions.");
            return;
        }
        CheckLinkCableStateRestrictions();
        CheckPsychicShimmer();
        CheckBarrierStaffMultiplayer();
        CheckLinkCableEnvironmentBuffs();
        CheckLinkCableLocalPhysics();
        CheckIceAndBlizzard();
        CheckFlashBarrierReflection();
        CheckWeakenedDialogueMenu();
        CheckBarrierCoreAndSlots();
        CheckAirGapPassages();
        CheckLinkCableAutomaticAttacks();
        CheckLocatorShimmerRendering();
        CheckTestingStaffCount();
        CheckManualShoreGeometry();
        CheckNewTargetAndVisualRules();
        CheckWaterShotTileEdges();
        CheckWaterFastPlanner();
        Console.WriteLine($"Fixture ready: healType={ModContent.ItemType<HealBall>()}, sariaType={ModContent.ProjectileType<Saria>()}");
        CompareNativeRunning();
        CheckVerticalMotion();
        CheckThreeTileEntrances();
        CheckWallContactEscape();
        CheckNearbyPlayerWallNativeBoundary();
        CheckStandingWetWall();
        CheckFollowPlatformDrop();
        CheckRelaxedFollow();
        CheckCollision();
        CheckStepUp();
        CheckRepeatedStepUp();
        CheckWorldCoordinateSteps();
        CheckSlopeLedgeMomentum();
        CheckManualHeadCollision();
        CheckProbeAlignedCollision();
        CheckActuatedTileProbes();
        CheckPlayerProjectileInputHandoff();
        CheckControlsAndOrders();
        CheckManualControlRefinements();
        CheckChargingDirectionChanges();
        CheckLinkCableJump();
        CheckLinkCableWaterSurface();
        CheckWaterDash();
        CheckPsychicFieldJumps();
        CheckSlopeJumpReset();
        CheckJumpFlightEffects();
        CheckJumpAnimation();
        CheckEatingCounterSteps();
        CheckWaterWalkingAnimation();
        CheckWalkStartupVisual();
        CheckJumpPeakVisual();
        CheckFollowApexVisual();
        CheckSwimmingVisuals();
        CheckUnderwaterSneeze();
        CheckSariaWaterField();
        CheckFireSneeze();
        CheckUnderwaterSleep();
        CheckControlContext();
        CheckPsychicMovementWaves();
        CheckFlatRingGeometry();
        CheckSneezeInterruption();
        CheckSneezeAnimationExitCleanup();
        CheckArmGlowTrailFade();
        CheckArmGlowLifetime();
        CheckInteractionReach();
        CheckNativeDoorInteractions();
        CheckWorldInteractionRestrictions();
        CheckInteractionFeedback();
        CheckNetworkRoundTrips();
        CheckLinkCableCamera();
        CheckHealBallUiInput();
        Console.WriteLine($"PASS: {checks} Link Cable runtime assertions (installed engine movement/collision, controls, cancellation, sync and interpolation).");
    }

    private static void CompareNativeRunning()
    {
        foreach (float acceleration in new[] { 0.08f, 0.19f })
        foreach (float accessorySpeed in new[] { 3f, 6.75f })
        foreach (bool wings in new[] { false, true })
        {
            Player native = NewOwner().Player;
            native.accRunSpeed = accessorySpeed;
            native.runAcceleration = acceleration;
            native.wingsLogic = wings ? 1 : 0;
            float actual = 0f;
            for (int tick = 0; tick < 1200; tick++)
            {
                int input = tick < 500 ? 1 : tick < 1000 ? -1 : 0;
                native.controlLeft = input < 0;
                native.controlRight = input > 0;
                native.HorizontalMovement();
                actual = (float)Motion.GetMethod("RunVelocity", All).Invoke(null, new object[] {
                    actual, input, native.maxRunSpeed, native.accRunSpeed,
                    native.runAcceleration, native.runSlowdown, wings });
                Near(actual, native.velocity.X, $"native run tick={tick} accel={acceleration} accessory={accessorySpeed} wings={wings}");
            }
        }
        Console.WriteLine("PASS: native horizontal acceleration, accessory stage, reversals and braking.");
    }

    private static float Vertical(float velocity, int input) => (float)Motion.GetMethod("FlightVelocity", All)
        .Invoke(null, new object[] { velocity, input, 6f, 10f, 0.08f, 0.2f });
    private static void CheckVerticalMotion()
    {
        float velocity = 0f;
        for (int i = 0; i < 150; i++) velocity = Vertical(velocity, 1);
        Check(velocity > 4f, "down reaches the unchanged falling threshold during horizontal travel");
        Near(velocity, 10f, "downward speed cap");
        for (int i = 0; i < 200; i++) velocity = Vertical(velocity, -1);
        Near(velocity, -6f, "space/up reverses and reaches upward speed cap");
        for (int i = 0; i < 40; i++) velocity = Vertical(velocity, 0);
        Near(velocity, 0f, "release brakes to hover");
        for (int i = 0; i < 100; i++) velocity = Vertical(velocity, 0);
        Near(velocity, 0f, "hover does not accumulate gravity");
    }

    private static void ResetTiles()
    {
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.tileSolid[TileID.Stone] = true;
        GameMain.tileSolid[TileID.Platforms] = true;
        GameMain.tileSolidTop[TileID.Platforms] = true;
        GameMain.tileSolid[TileID.Tables] = true;
        GameMain.tileSolidTop[TileID.Tables] = true;
    }
    private static void Tile(int x, int y, ushort type = TileID.Stone)
    {
        var tile = GameMain.tile[x, y];
        tile.HasTile = true;
        tile.TileType = type;
        tile.TileFrameY = 0;
    }
    private static (Vector2 position, Vector2 velocity) Move(Vector2 bodyPosition, Vector2 velocity, bool down = false, int headDirection = 0)
    {
        object[] args = { bodyPosition - new Vector2(13, 36), velocity, 48, down, headDirection };
        Motion.GetMethod("MoveWithCollision", All).Invoke(null, args);
        return ((Vector2)args[0] + new Vector2(13, 36), (Vector2)args[1]);
    }
    private static void CheckCollision()
    {
        ResetTiles();
        for (int y = 10; y < 50; y++) Tile(40, y);
        var wall = Move(new Vector2(550, 400), new Vector2(120, 6));
        Check(wall.position.X + 22 <= 640.01f && wall.velocity.X == 0f, $"fast wall stops: {wall}");
        Check(wall.position.Y > 400, "wall collision allows movement along wall");
        ResetTiles();
        for (int x = 10; x < 60; x++) Tile(x, 40);
        var floor = Move(new Vector2(450, 500), new Vector2(3, 120));
        Check(floor.position.Y + 40 <= 640.01f && floor.velocity.Y == 0f, $"fast floor stops: {floor}");
        var ceiling = Move(new Vector2(450, 700), new Vector2(0, -120));
        Check(ceiling.position.Y >= 655.99f && ceiling.velocity.Y == 0f, $"ceiling stops: {ceiling}");
        ResetTiles();
        for (int x = 10; x < 60; x++) Tile(x, 40, TileID.Platforms);
        var platform = Move(new Vector2(450, 570), new Vector2(0, 30));
        Check(platform.position.Y + 40 <= 640.01f, "platform supports from above");
        var through = Move(new Vector2(450, 570), new Vector2(0, 30), true);
        Near(through.position.Y, 600f, "holding down drops through platforms");
        var rise = Move(new Vector2(450, 650), new Vector2(0, -60));
        Near(rise.position.Y, 590f, "platform allows upward movement");
        ResetTiles();
        Tile(40, 40);
        var halfTile = GameMain.tile[40, 40];
        halfTile.IsHalfBlock = true;
        Console.WriteLine($"Collision fixture: half-block={GameMain.tile[40, 40].IsHalfBlock}, tile=(40,40), expected surface=648");
        var half = Move(new Vector2(638, 570), new Vector2(0, 60));
        Near(half.position.Y + 40, 648f, "half block height");
        foreach (int shape in new[] { 1, 2, 3, 4 })
        {
            ResetTiles();
            Tile(40, 40);
            var slopeTile = GameMain.tile[40, 40];
            slopeTile.Slope = (SlopeType)shape;
            float bodyX = shape == 1 || shape == 3 ? 650 : 622;
            float expectedSurface = shape == 1 ? 650 : shape == 2 ? 654 : shape == 3 ? 646 : 642;
            var slopeHit = Move(new Vector2(bodyX, shape <= 2 ? 580 : 690),
                new Vector2(0, shape <= 2 ? 80 : -80));
            Console.WriteLine($"Slope fixture: shape={shape}, body={slopeHit.position}, velocity={slopeHit.velocity}, surface={expectedSurface}");
            Check(shape <= 2 ? slopeHit.position.Y + 40 <= expectedSurface + 0.01f
                : slopeHit.position.Y >= expectedSurface - 0.01f, $"slope {shape} stops entry into solid triangle");
        }
        ResetTiles();
        for (int y = 10; y < 50; y++)
        {
            Tile(40, y);
            var actuated = GameMain.tile[40, y];
            actuated.IsActuated = true;
        }
        var open = Move(new Vector2(550, 400), new Vector2(120, 0));
        Near(open.position.X, 670, "actuated tiles remain passable");
        ResetTiles();
        for (int x = 30; x < 45; x++) { Tile(x, 30); Tile(x, 34); }
        var corridor = Move(new Vector2(490, 504), new Vector2(100, 0));
        Near(corridor.position.X, 590f, "existing three-tile navigation footprint fits corridor");
        var edge = Move(new Vector2(20, 100), new Vector2(-100, 0));
        Check(edge.position.X >= 16 && edge.velocity.X == 0, "world boundary stops movement");
        Console.WriteLine("PASS: fast walls/floors, ceilings, platforms, half blocks, corridor and world bounds.");
    }

    private static void Capture(FairyPlayer owner, bool left = false, bool right = false,
        bool up = false, bool down = false, bool jump = false)
    {
        owner.Player.controlLeft = left; owner.Player.controlRight = right;
        owner.Player.controlUp = up; owner.Player.controlDown = down; owner.Player.controlJump = jump;
        Call(owner, "CaptureLinkCableMovementControls");
    }

    private static void CheckStepUp()
    {
        foreach (bool half in new[] { false, true })
        foreach (int direction in new[] { -1, 1 })
        {
            ResetTiles();
            for (int x = 20; x < 60; x++) Tile(x, 41);
            Tile(40, 40);
            var ledge = GameMain.tile[40, 40];
            ledge.IsHalfBlock = half;
            Vector2 start = new Vector2(direction > 0 ? 614 : 660, 616);
            Vector2 nativePosition = start;
            Vector2 nativeVelocity = new Vector2(direction * 8, 0);
            float stepSpeed = 0, graphicsOffset = 0;
            Collision.StepUp(ref nativePosition, ref nativeVelocity, 22, 40, ref stepSpeed, ref graphicsOffset);
            nativePosition += Collision.TileCollision(nativePosition, nativeVelocity, 22, 40);
            var actual = Move(start, new Vector2(direction * 8, 0));
            Console.WriteLine($"Step fixture: half={half}, direction={direction}, native={nativePosition}, actual={actual.position}");
            Near(actual.position.X, nativePosition.X, "ledge crossing matches native horizontal position");
            Near(actual.position.Y, nativePosition.Y, "ledge lift matches native player step-up");
            Near(actual.position.Y, half ? 608 : 600, "eight/sixteen pixel ledge is climbed");
            var dropping = Move(start, new Vector2(direction * 8, 0), true);
            Near(dropping.position.Y, start.Y, "down disables automatic step-up");

            // A ceiling above the starting body must prevent the upward shift.
            for (int x = 37; x < 44; x++) Tile(x, 37);
            var ceiling = Move(start, new Vector2(direction * 8, 0));
            Near(ceiling.position.Y, start.Y, "low ceiling prevents stepping into solid tiles");
        }
        ResetTiles();
        Tile(40, 40); Tile(40, 39);
        var tall = Move(new Vector2(614, 616), new Vector2(8, 0));
        Check(tall.position.X + 22 <= 640.01f && tall.position.Y == 616,
            "a two-tile wall cannot be climbed by step-up");
        ResetTiles();
        Tile(40, 40);
        var fast = Move(new Vector2(550, 616), new Vector2(120, 0));
        Near(fast.position.X, 670, "fast movement substeps preserve ledge traversal");
        Near(fast.position.Y, 600, "fast movement climbs exactly one tile");
        Console.WriteLine("PASS: native half/full ledge stepping both directions, ceiling clearance, tall walls and fast movement.");
    }

    private static void CheckRepeatedStepUp()
    {
        int stalls = 0;
        foreach (int direction in new[] { -1, 1 })
        foreach (bool half in new[] { false, true })
        foreach (float speed in new[] { 0.19f, 2.25f, 3.08f, 6.75f, 12.3f })
        foreach (float gravity in new[] { 0f, 0.4f })
        foreach (bool slopes in new[] { false, true })
        foreach (bool uneven in new[] { false, true })
        {
            ResetTiles();
            for (int x = 20; x < 120; x++)
            {
                int along = direction > 0 ? x - 40 : 99 - x;
                int rise = Math.Clamp(along / 5, 0, 10);
                if (uneven && along > 0)
                    rise = new[] { 0, 1, 2, 1, 0, 1, 0, 0, 1, 2, 3, 2 }[(along / 5) % 12];
                int top = 80 - (half ? (rise + 1) / 2 : rise);
                for (int y = top; y < 82; y++) Tile(x, y);
                var tile = GameMain.tile[x, top];
                tile.IsHalfBlock = half && rise % 2 != 0;
                if (slopes && !half && rise > 0 && rise < 10 && along % 5 == 0)
                    tile.Slope = direction > 0 ? SlopeType.SlopeDownLeft : SlopeType.SlopeDownRight;
            }
            Vector2 position = new Vector2(direction > 0 ? 620.3f : 1568.7f, 1240);
            float vy = 0;
            int ticks = (int)(600 / speed);
            for (int tick = 0; tick < ticks; tick++)
            {
                Vector2 requested = new Vector2(direction * speed, Math.Min(10, vy + gravity));
                var actual = Move(position, requested);
                if (Math.Abs(actual.velocity.X - requested.X) > 0.0001f)
                {
                    if (stalls < 12)
                        Console.WriteLine($"Step stall: dir={direction}, half={half}, slope={slopes}, uneven={uneven}, speed={speed}, gravity={gravity}, tick={tick}, position={position}, request={requested}, actual={actual}");
                    stalls++;
                }
                position = actual.position;
                vy = actual.velocity.Y;
            }
        }
        Check(stalls == 0, $"continuous full/half stair traversal preserves horizontal speed, stalls={stalls}");
        Console.WriteLine("PASS: continuous full/half stairs at fractional walking/running speeds, both directions, hover and gravity.");
    }

    private static void CheckWorldCoordinateSteps()
    {
        GameMain.maxTilesX = 4200;
        GameMain.maxTilesY = 600;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)4200, (ushort)600 }, null);
        for (int x = 1900; x < 2200; x++)
        {
            int rise = Math.Clamp((x - 2000) / 5, 0, 10);
            for (int y = 222 - (rise + 1) / 2; y < 225; y++) Tile(x, y);
            var tile = GameMain.tile[x, 222 - (rise + 1) / 2];
            tile.IsHalfBlock = rise % 2 != 0;
        }
        int stalls = 0;
        foreach (float speed in new[] { 0.19f, 2.25f, 3.08f, 6.75f })
        foreach (float initialOffset in new[] { -0.1f, 0f, 0.01f })
        {
            Vector2 position = new Vector2(31900.3f, 3512 + initialOffset);
            float vy = 0;
            for (int tick = 0; tick < (int)(1100 / speed); tick++)
            {
                var actual = Move(position, new Vector2(speed, vy + 0.4f));
                if (actual.velocity.X == 0)
                {
                    if (stalls < 12) Console.WriteLine($"World step stall: speed={speed}, offset={initialOffset}, tick={tick}, before={position}, after={actual}");
                    stalls++;
                }
                position = actual.position;
                vy = actual.velocity.Y;
            }
        }
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        ResetTiles();
        Check(stalls == 0, $"world-coordinate half-step traversal has no false stops, stalls={stalls}");
        Console.WriteLine("PASS: fractional full-world-coordinate steps and floor contact.");
    }

    private static void CheckSlopeLedgeMomentum()
    {
        foreach (int direction in new[] { -1, 1 })
        foreach (float gap in new[] { 0.21f, 0.535f, 3.68f })
        {
        ResetTiles();
        for (int x = 20; x < 60; x++) Tile(x, 41);
        Tile(40, 40);
        var slopeTile = GameMain.tile[40, 40];
        slopeTile.Slope = direction > 0 ? SlopeType.SlopeDownRight : SlopeType.SlopeDownLeft;
        for (int x = direction > 0 ? 41 : 20; x < (direction > 0 ? 60 : 40); x++) { Tile(x, 39); Tile(x, 40); }
        Vector2 position = new Vector2(direction > 0 ? 634 - gap : 640 + gap, 600 + gap);
        Vector2 velocity = new Vector2(direction * 4.056f, 0.4f);
        Vector2 nativePosition = position, nativeVelocity = velocity;
        float speed = 0f, gfx = 0f;
        Collision.StepUp(ref nativePosition, ref nativeVelocity, 22, 40, ref speed, ref gfx);
        nativeVelocity = Collision.TileCollision(nativePosition, nativeVelocity, 22, 40);
        nativePosition += nativeVelocity;
        Vector4 slope = Collision.SlopeCollision(nativePosition, nativeVelocity, 22, 40, 0.4f);
        nativePosition = new Vector2(slope.X, slope.Y);
        nativeVelocity = new Vector2(slope.Z, slope.W);
        var actual = Move(position, velocity);
        Console.WriteLine($"Slope-to-step momentum: native={nativePosition}/{nativeVelocity}, actual={actual}");
        Near(actual.velocity.X, nativeVelocity.X, "slope-to-ledge contact preserves native partial horizontal motion");
        Check(actual.velocity.X * direction > 0f, "a small ledge contact does not reset running speed to zero");
        }
    }

    private static void CheckManualHeadCollision()
    {
        foreach (int direction in new[] { -1, 1 })
        {
            ResetTiles();
            for (int x = 20; x < 60; x++) Tile(x, 24);
            var upward = Move(new Vector2(455, 448), new Vector2(0, -120), headDirection: direction);
            Console.WriteLine($"Head ceiling contact: direction={direction}, body={upward.position}, velocity={upward.velocity}");
            Near(upward.position.Y - 36 + 10, 400.01f, "unsupported head stops at the ceiling node with native ceiling clearance");
            Check(upward.velocity.Y == 0, "head collision cancels upward motion");

            ResetTiles();
            for (int x = 20; x < 60; x++) { Tile(x, 25); Tile(x, 31); }
            var nearbyFloor = Move(new Vector2(455, 448), new Vector2(0, -30), headDirection: direction);
            Near(nearbyFloor.position.Y - 36 + 10, 416.01f,
                "nearby yellow-zone floor does not suppress unsupported head collision");

            ResetTiles();
            for (int x = 20; x < 60; x++) { Tile(x, 30); Tile(x, 34); }
            var corridor = Move(new Vector2(490, 504), new Vector2(direction * 100, 0), headDirection: direction);
            Near(corridor.position.X, 490 + direction * 100, "foot contact allows three-tile corridor traversal with the head probe enabled");
            var crampedJump = Move(new Vector2(490, 504), new Vector2(0, -5), headDirection: direction);
            Near(crampedJump.position.Y, 499f, "jumping in a supported low passage uses the inner body's available headroom");

            for (int x = 20; x < 60; x++) Tile(x, 34, TileID.Platforms);
            var platformCorridor = Move(new Vector2(490, 504), new Vector2(direction * 100, 0), headDirection: direction);
            Near(platformCorridor.position.X, 490 + direction * 100,
                "real platform foot contact also permits a three-tile passage");

            ResetTiles();
            Tile(32, 25);
            var side = Move(new Vector2(direction > 0 ? 455 : 565, 436), new Vector2(direction * 120, 0), headDirection: direction);
            float headLeft = side.position.X - 13 + (direction > 0 ? 20 : 14);
            Check(direction > 0 ? headLeft + 14 <= 512.01f : headLeft >= 527.99f,
                "unsupported lateral flight cannot pass a tile touching only the head node");
        }
        Console.WriteLine("PASS: head-node ceiling/lateral collision, both facings, high speed and three-tile passages.");
    }

    private static void CheckThreeTileEntrances()
    {
        var nativePlayer = new Player();
        Rectangle innerBody = (Rectangle)typeof(Saria).GetMethod("GetDetectorBodyRect", All)
            .Invoke(null, new object[] { Vector2.Zero, 48, 1 });
        Check(innerBody.Width == 22 && innerBody.Height <= nativePlayer.height,
            "inner body keeps the approved width and is no taller than the native player");
        foreach (int direction in new[] { 1, -1 })
        foreach (float hover in new[] { 3f, 3.25f, 5f, 7.75f, 8f })
        foreach (float speed in new[] { 0.19f, 3.25f, 150f })
        {
            ResetTiles();
            for (int x = 35; x < 65; x++) { Tile(x, 30); Tile(x, 34); }
            Vector2 start = new Vector2(direction > 0 ? 500 : 1080, 504 - hover);
            var passage = (position: start, velocity: Vector2.Zero);
            float remaining = 150f;
            while (remaining > 0f)
            {
                float travel = Math.Min(speed, remaining);
                var before = passage.position;
                passage = Move(before, new Vector2(direction * travel, 0), headDirection: direction);
                Near(passage.position.X - before.X, direction * travel, "a player-height body enters a three-tile passage before feet touch the floor");
                remaining -= travel;
            }
            Console.WriteLine($"Three-tile entrance: direction={direction}, hover={hover}, speed={speed}, start={start}, actual={passage}");
            Near(passage.position.Y, start.Y, "passage entry does not pull a hovering Saria downward");
            var upward = Move(passage.position, new Vector2(0, -20), headDirection: direction);
            Check(upward.position.Y >= 495.99f, "the compact body still stops at the real passage ceiling");
            Vector2 sprite = passage.position - new Vector2(13, 36);
            var saria = NewSaria();
            saria.Projectile.position = sprite;
            saria.Projectile.spriteDirection = direction;
            Call(saria, "RefreshLinkCableProbeContacts");
            Check(Get<SariaDetectorResult[]>(saria, "_detectorResults")[1].Suppressed,
                "the debug head probe shows suppression inside the compact passage");
        }
        bool LowPassage(Vector2 sprite, bool down = false) => (bool)Motion.GetMethod("IsInLowPassage", All)
            .Invoke(null, new object[] { sprite, 48, 1, down });
        Vector2 inside = new Vector2(600, 465); // Body top 501, feet baseline 541.
        foreach (ushort floorType in new[] { TileID.Stone, TileID.Platforms, TileID.Tables })
        {
            ResetTiles();
            for (int x = 35; x < 65; x++) { Tile(x, 30); Tile(x, 34, floorType); }
            Collision.up = true; Collision.down = false;
            Collision.stair = true; Collision.stairFall = true; Collision.sloping = false;
            bool fits = LowPassage(inside);
            Check(fits, "passage clearance accepts native platforms and standable furniture support");
            Check(Collision.up && !Collision.down && Collision.stair && Collision.stairFall && !Collision.sloping,
                "read-only passage detection preserves native collision and slope flags");
            Check(LowPassage(inside, true) == (floorType == TileID.Stone), "Down releases platform-bounded compact clearance");
        }
        ResetTiles();
        for (int x = 35; x < 65; x++) Tile(x, 34);
        Check(!LowPassage(inside), "nearby floor without a low ceiling does not suppress the head");
        for (int x = 35; x < 65; x++) { Tile(x, 30); var tile = GameMain.tile[x, 30]; tile.IsActuated = true; }
        Check(!LowPassage(inside), "an actuated ceiling does not create compact passage clearance");
        foreach (ushort type in new[] { TileID.Tables, TileID.Platforms, TileID.Stone })
        {
            ResetTiles();
            for (int x = 35; x < 65; x++) { Tile(x, 30); Tile(x, 34); }
            Tile(38, 32, type);
            var interior = GameMain.tile[38, 32];
            interior.IsActuated = type == TileID.Stone;
            Check(LowPassage(inside), "passage occupancy ignores furniture, pass-through platform interiors and actuated solids");
        }
        ResetTiles();
        for (int x = 35; x < 65; x++) { Tile(x, 30); Tile(x, 33); var half = GameMain.tile[x, 33]; half.IsHalfBlock = true; }
        Check(LowPassage(new Vector2(600, 460)), "a forty-pixel half-block passage fits the actual body");
        foreach (SlopeType shape in new[] { SlopeType.SlopeDownLeft, SlopeType.SlopeDownRight, SlopeType.SlopeUpLeft, SlopeType.SlopeUpRight })
        {
            ResetTiles();
            bool floorSlope = (int)shape <= 2;
            bool left = shape == SlopeType.SlopeDownLeft || shape == SlopeType.SlopeUpLeft;
            // The body's edge overlaps only the empty triangle of the slope.
            float bodyX = left ? 618.25f : 591.75f;
            float surface = floorSlope ? 538.25f : 501.75f;
            float bodyY = floorSlope ? surface - 41f : surface + 1f;
            for (int x = 30; x < 45; x++) Tile(x, floorSlope ? 30 : 34);
            Tile(38, floorSlope ? 33 : 31);
            var slopeTile = GameMain.tile[38, floorSlope ? 33 : 31];
            slopeTile.Slope = shape;
            bool compact = LowPassage(new Vector2(bodyX - 13f, bodyY - 36f));
            Console.WriteLine($"Slope passage: shape={shape}, body=({bodyX},{bodyY}), compact={compact}");
            Check(compact, "native slope surface permits compact clearance in the empty triangle");
            foreach (int direction in new[] { -1, 1 })
            {
                Vector2 start = new Vector2(bodyX, bodyY);
                Vector2 travel = new Vector2(direction * 0.19f, 0f);
                var bodyOnly = Move(start, travel);
                var withHead = Move(start, travel, headDirection: direction);
                Near(withHead.position.X, bodyOnly.position.X, "compact slope movement retains native body horizontal travel");
                Near(withHead.position.Y, bodyOnly.position.Y, "compact slope movement avoids additional head displacement");
            }
        }
        ResetTiles();
        for (int x = 35; x < 65; x++) { Tile(x, 30); Tile(x, 33); }
        var tooShort = Move(new Vector2(500, 504), new Vector2(150, 0), headDirection: 1);
        Check(tooShort.position.X + 22 <= 560.01f, "a two-tile opening does not admit the full body");
        Console.WriteLine("PASS: hovering three-tile entrance clearance and solid ceiling/floor protection.");
    }

    private static void CheckWallContactEscape()
    {
        foreach (int direction in new[] { 1, -1 })
        foreach (float speed in new[] { 0.136f, 3.25f, 120f })
        {
            ResetTiles();
            for (int y = 10; y <= 40; y++) Tile(40, y);
            for (int x = 20; x < 60; x++) Tile(x, 41);
            var contact = Move(new Vector2(direction > 0 ? 617.95f : 656.05f, 616),
                new Vector2(direction * speed, 0.4f), headDirection: direction);
            var jump = Move(contact.position, new Vector2(0, -5), headDirection: direction);
            var retreat = Move(contact.position, new Vector2(-direction * 3, 0), headDirection: -direction);
            Vector2 sprite = contact.position - new Vector2(13, 36);
            object[] rects = { sprite, 48, direction, null, null, null };
            typeof(Saria).GetMethod("GetLinkCableContactRects", All).Invoke(null, rects);
            Rectangle head = (Rectangle)rects[5];
            bool headEmbedded = Collision.SolidCollision(head.TopLeft(), head.Width, head.Height);
            Console.WriteLine($"Wall escape fixture: direction={direction}, speed={speed}, contact={contact}, head={head}, embedded={headEmbedded}, jump={jump}, retreat={retreat}");
            Near(jump.position.Y, contact.position.Y - 5, "jumping beside a vertical wall is not blocked by a penetrating head probe");
            Check(!headEmbedded, "grounded wall contact keeps the actual head pink zone outside the wall");
            Near(retreat.position.X, contact.position.X - direction * 3, "turning away from the wall moves immediately");
            var slide = Move(contact.position, new Vector2(direction * speed, -0.4f), headDirection: direction);
            Near(slide.position.Y, contact.position.Y - 0.4f, "holding toward a wall still permits upward movement along it");
            for (int tick = 0; tick < 60; tick++)
            {
                var next = Move(contact.position, new Vector2(direction * speed, 0.4f), headDirection: direction);
                Check(next.position == contact.position, "continued wall pressure cannot creep into the wall or jitter vertically");
            }
            foreach (float overlap in new[] { 1f, 2f })
            {
                var before = sprite + new Vector2(direction * overlap, 0);
                Vector2 recovered = (Vector2)typeof(Saria).GetMethod("RecoverLinkCableWallOverlap", All)
                    .Invoke(null, new object[] { before, 48, direction });
                Check(recovered == sprite, "manual-entry recovery clears only the existing shallow wall overlap");
                var clearJump = Move(recovered + new Vector2(13, 36), new Vector2(0, -5), headDirection: direction);
                Near(clearJump.position.Y, contact.position.Y - 5, "the recovered wall contact can jump immediately");
            }

            // Tile placement or a too-small gap must not cause automatic travel
            // through a wall. Both blocked sides cancel the bounded recovery.
            for (int y = 10; y <= 40; y++) Tile(direction > 0 ? 38 : 42, y);
            Vector2 squeezed = sprite + new Vector2(direction * 2, 0);
            Vector2 unchanged = (Vector2)typeof(Saria).GetMethod("RecoverLinkCableWallOverlap", All)
                .Invoke(null, new object[] { squeezed, 48, direction });
            Check(unchanged == squeezed, "entry recovery does not force the body into the opposite wall");
        }
        ResetTiles();
        for (int y = 10; y <= 40; y++) Tile(40, y);
        for (int x = 20; x < 60; x++) Tile(x, 41);
        var saria = NewSaria();
        var owner = NewOwner();
        saria.Projectile.position = new Vector2(607, 580); // Previous right-side stop, two pixels too far.
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Near(saria.Projectile.position.X, 605f, "manual entry invokes shallow recovery under owner authority");
        saria.Projectile.position = new Vector2(607, 580);
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Near(saria.Projectile.position.X, 607f, "recovery is not repeated every movement tick");
        Set(saria, "_linkCableManual", false);
        Call(saria, "UpdateLinkCableManualControl", owner, false);
        Near(saria.Projectile.position.X, 607f, "observers never independently apply wall recovery");
        Console.WriteLine("PASS: grounded wall approach, jump/Up escape and immediate reversal in both directions.");
    }

    private static void CheckProbeAlignedCollision()
    {
        bool Ground(Vector2 sprite, int direction, bool down = false) =>
            (bool)Motion.GetMethod("IsGrounded", All).Invoke(null, new object[] { sprite, 48, down, direction, 0f });
        foreach (int direction in new[] { -1, 1 })
        {
            ResetTiles();
            var body = (Rectangle)typeof(Saria).GetMethod("GetDetectorBodyRect", All)
                .Invoke(null, new object[] { Vector2.Zero, 48, direction });
            Check(body == new Rectangle(13, 36, 22, 40), "physical body matches existing probe contact faces and foot inset");

            // Only the former navigation box touches these tiles. The actual
            // body/head/foot probes all fit, so this must not block movement.
            Tile(40, 37);
            var shoulder = Move(new Vector2(direction > 0 ? 650 : 660, 618), new Vector2(0, -3), headDirection: direction);
            Near(shoulder.position.Y, 615f, "sprite padding outside the real probes is not a ceiling collider");

            ResetTiles();
            Tile(40, 40);
            Vector2 sprite = new Vector2(direction > 0 ? 642 : 610, 564);
            Check(!Ground(sprite, direction), "a tile below the body but outside the mirrored foot probe is not foot support");
            sprite.X = direction > 0 ? 620 : 626;
            Check(Ground(sprite, direction), "the actual mirrored foot probe finds ground contact");
            Check(!Ground(sprite - new Vector2(0, 12), direction), "yellow-only proximity does not reset jumps or suppress head collision");
            var tile = GameMain.tile[40, 40];
            tile.IsActuated = true;
            Check(!Ground(sprite, direction), "actuated tiles do not support the foot node");
            tile.IsActuated = false;
            tile.TileType = TileID.Platforms;
            Check(Ground(sprite, direction) && !Ground(sprite, direction, true), "foot node respects one-way platform drop-through");
            tile.Slope = SlopeType.SlopeDownLeft;
            Check(Ground(sprite + new Vector2(0, 8), direction), "stationary contact on a sloped platform restores jumps");
            Check(!Ground(sprite + new Vector2(0, 8), direction, true), "Down releases sloped platform contact");
            tile.Slope = SlopeType.Solid;
            tile.TileType = TileID.Tables;
            Check(Ground(sprite, direction) && !Ground(sprite, direction, true), "native furniture tops support the feet and allow dropping through");
            var table = Move(new Vector2(638, 570), new Vector2(0, 50), headDirection: direction);
            Near(table.position.Y, 600f, "native physical sweep lands on the table top");

            ResetTiles();
            for (int y = 20; y < 50; y++) Tile(40, y);
            for (int x = 30; x < 50; x++) Tile(x, 40);
            var wall = Move(new Vector2(direction > 0 ? 600 : 680, 600), new Vector2(direction * 120, 0), headDirection: direction);
            Near(wall.position.X, direction > 0 ? 618f : 656f, "wall contact uses probe-derived body sides, not route-planning width");

            var saria = NewSaria();
            saria.Projectile.spriteDirection = direction;
            saria.Projectile.position = sprite;
            Set(saria, "_dbgGroundTouching", true);
            ResetTiles();
            Call(saria, "RefreshLinkCableProbeContacts");
            Check(!Get<bool>(saria, "_dbgGroundTouching"), "manual probe debug contact updates instead of retaining the last following contact");
        }
        Console.WriteLine("PASS: probe-derived body geometry, mirrored foot support, yellow exclusion, actuated tiles, furniture and live contact caches.");
    }

    private static void CheckLinkCableCamera()
    {
        int oldPlayer = GameMain.myPlayer, oldNetMode = GameMain.netMode;
        GameMain.myPlayer = 0;
        GameMain.netMode = NetmodeID.SinglePlayer;
        var owner = NewOwner();
        var saria = NewSaria();
        GameMain.projectile[0] = saria.Projectile;
        int oldWidth = GameMain.screenWidth, oldHeight = GameMain.screenHeight;
        bool oldMenu = GameMain.gameMenu, oldServer = GameMain.dedServ;
        Main oldInstance = GameMain.instance;
        var oldViewMatrix = GameMain.GameViewMatrix;
        var oldTiles = GameMain.tile;
        int oldMaxTilesY = GameMain.maxTilesY;
        Vector2 oldPan = GameMain.CurrentPan;
        var system = new SariaLinkCableCameraSystem();
        try
        {
            GameMain.screenWidth = 1281; GameMain.screenHeight = 721;
            GameMain.CurrentPan = new Vector2(0.65f, -0.35f);
            GameMain.cameraX = 0.4f;
            var target = new Vector2(3000.4f, 2000.7f);
            Vector2? previous = null;
            for (int i = 0; i < 20; i++)
            {
                owner.Player.position = new Vector2(1000 + i * 0.17f, 900 + i * 0.13f);
                owner.Player.gfxOffY = i * 0.12f;
                Vector2 origin = new Vector2(owner.Player.Center.X + GameMain.cameraX,
                    owner.Player.position.Y + owner.Player.height - 21f + owner.Player.gfxOffY)
                    - new Vector2(GameMain.screenWidth, GameMain.screenHeight) * 0.5f + GameMain.CurrentPan;
                Vector2 vanilla = new Vector2((int)origin.X, (int)origin.Y) + new Vector2(3, -2);
                Vector2 actual = (Vector2)typeof(SariaLinkCableCameraSystem).GetMethod("PositionOnSaria", All)
                    .Invoke(null, new object[] { vanilla, owner.Player, target });
                Check(previous == null || actual == previous.Value,
                    "fractional hidden-player movement cannot wobble Saria's camera, including odd viewport sizes");
                Vector2 expected = target - new Vector2(GameMain.screenWidth, GameMain.screenHeight) * 0.5f + GameMain.CurrentPan;
                Check(actual == new Vector2((int)expected.X, (int)expected.Y) + new Vector2(3, -2),
                    "Saria view retains pan and camera modifier displacement with one pixel snap");
                previous = actual;
            }

            GameMain.CurrentPan = Vector2.Zero;
            GameMain.cameraX = 0;
            foreach (bool half in new[] { false, true })
            {
                ResetTiles();
                for (int x = 20; x < 60; x++) Tile(x, 41);
                Tile(40, 40);
                Terraria.Tile stepTile = GameMain.tile[40, 40];
                stepTile.IsHalfBlock = half;
                owner = NewOwner();
                saria.Projectile.position = new Vector2(599.9f, 580);
                saria.Projectile.velocity = new Vector2(4, 0);
                for (uint frame = 0; frame < 12; frame++)
                {
                    Tick(4000 + frame); Capture(owner, right: true); Tick(4001 + frame);
                    Call(saria, "UpdateLinkCableManualControl", owner, true);
                    Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                    Vector2 vanilla = owner.Player.Center - new Vector2(GameMain.screenWidth, GameMain.screenHeight) * 0.5f;
                    GameMain.screenPosition = new Vector2((int)vanilla.X, (int)vanilla.Y);
                    owner.ModifyScreenPosition();
                    Vector2 onScreen = saria.Projectile.Center - GameMain.screenPosition;
                    Vector2 error = onScreen - new Vector2(GameMain.screenWidth, GameMain.screenHeight) * 0.5f;
                    Check(Math.Abs(error.X) < 1 && Math.Abs(error.Y) < 1,
                        $"Saria stays centered on every half/full step frame: half={half}, frame={frame}, error={error}");
                }
                owner.Player.inventory[0].type = ItemID.DirtBlock;
                GameMain.screenPosition = new Vector2(900, 800);
                owner.ModifyScreenPosition();
                Check(GameMain.screenPosition == new Vector2(900, 800), "leaving Saria view leaves the native player camera unchanged");
            }

            GameMain.dedServ = false; GameMain.gameMenu = false;
            GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            GameMain.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, GameMain.screenWidth, GameMain.screenHeight));
            GameMain.instance = (Main)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Main));
            PrepareCameraLightingFixture();
            system.Load();
            CheckNativeCameraLighting(system);
            GameMain.renderNow = false;
            Call(system, "UpdateCamera", (Action)(() => GameMain.screenPosition = new Vector2(800, 700)));
            Check(!GameMain.renderNow, "ordinary player view does not force scene refresh");
            owner.Player.inventory[0].type = ItemID.Wood;
            GameMain.renderNow = false;
            Call(system, "UpdateCamera", (Action)(() => GameMain.screenPosition = new Vector2(2400, 1800)));
            Check(GameMain.renderNow, "entering Saria view requests same-frame native scene refresh");
            GameMain.GetAreaToLight(out int left, out int right, out int top, out int bottom);
            Check(Get<int>(GameMain.instance, "firstTileX") == left && Get<int>(GameMain.instance, "lastTileX") == right
                && Get<int>(GameMain.instance, "firstTileY") == top && Get<int>(GameMain.instance, "lastTileY") == bottom,
                "refresh lighting bounds belong to the new final camera position");
            Lighting.LightTiles(left, right, top, bottom);
            Check(!Get<bool>(system, "refreshLighting"), "the native lighting call completes and consumes the transition refresh");
            GameMain.renderNow = false;
            Call(system, "UpdateCamera", (Action)(() => GameMain.screenPosition += Vector2.UnitX));
            Check(!GameMain.renderNow, "continuous Saria tracking does not rebuild every scene target each frame");
            owner.Player.inventory[0].type = ItemID.DirtBlock;
            Call(system, "UpdateCamera", (Action)(() => GameMain.screenPosition = new Vector2(800, 700)));
            Check(GameMain.renderNow, "returning to the player also refreshes the scene before draw");
        }
        finally
        {
            system.Unload();
            GameMain.instance = oldInstance;
            GameMain.GameViewMatrix = oldViewMatrix;
            GameMain.tile = oldTiles;
            GameMain.maxTilesY = oldMaxTilesY;
            GameMain.dedServ = oldServer; GameMain.gameMenu = oldMenu;
            GameMain.screenWidth = oldWidth; GameMain.screenHeight = oldHeight;
            GameMain.CurrentPan = oldPan; GameMain.cameraX = 0;
            GameMain.myPlayer = oldPlayer; GameMain.netMode = oldNetMode;
            GameMain.renderNow = false;
            saria.Projectile.active = false;
        }
        Console.WriteLine("PASS: stable camera origin, centered half/full steps, completed native destination lightmaps, subject switches and normal steady-frame rendering.");
    }

    private static void PrepareCameraLightingFixture()
    {
        // The usual tiny collision world is only 256 tiles high, making its
        // lower half the glowing Underworld. Use room for a dark underground.
        GameMain.maxTilesY = 512;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)256, (ushort)512 }, null);
        // Standalone native lighting needs the empty content hook arrays that
        // tModLoader normally creates when loading a world with no GlobalTiles.
        foreach (Type loader in new[] { typeof(TileLoader), typeof(WallLoader) })
        {
            FieldInfo hook = loader.GetField("HookModifyLight", All);
            Console.WriteLine($"Lighting content fixture: {loader.Name}.{hook?.Name}, initialized={hook?.GetValue(null) != null}");
            if (hook != null && hook.FieldType.IsArray && hook.GetValue(null) == null)
                hook.SetValue(null, Array.CreateInstance(hook.FieldType.GetElementType(), 0));
        }
        GameMain.mapEnabled = false;
        GameMain.worldSurface = 120;
        GameMain.tileColor = Color.White;
        GameMain.wallLight[0] = true;
        GameMain.SceneMetrics = new SceneMetrics();
        TimeLogger.Initialize();
        Lighting.Initialize();
    }

    private static void CheckNativeCameraLighting(SariaLinkCableCameraSystem system)
    {
        var engine = typeof(Lighting).GetField("NewEngine", All).GetValue(null);
        FieldInfo state = engine.GetType().GetField("_state", All);
        var underground = new Rectangle(40, 180, 20, 15);
        var surface = new Rectangle(180, 40, 20, 15);
        foreach (LightMode mode in Enum.GetValues<LightMode>())
        {
            foreach (bool returning in new[] { false, true })
            for (int phase = 0; phase < (mode == LightMode.Color ? 4 : 1); phase++)
            {
                Rectangle source = returning ? surface : underground;
                Rectangle destination = returning ? underground : surface;
                Lighting.Mode = mode;
                Lighting.Initialize();
                Lighting.Clear();
                GameMain.screenPosition = new Vector2(source.X, source.Y) * 16;
                GameMain.screenLastPosition = GameMain.screenPosition;
                GameMain.renderCount = 99;
                for (int i = 0; i < 8; i++)
                    Lighting.LightTiles(source.Left, source.Right, source.Top, source.Bottom);
                Color sourceColor = Lighting.GetColor(source.Center.X, source.Center.Y);
                Console.WriteLine($"Lighting source fixture: mode={mode}, returning={returning}, stage={phase}, color={sourceColor}, underworld={GameMain.UnderworldLayer}");
                Check((sourceColor.R > 0) == returning,
                    $"native {mode} source lightmap has the correct surface/underground light");
                if (mode == LightMode.Color && !returning && phase == 0)
                {
                    Lighting.LightTiles(destination.Left, destination.Right, destination.Top, destination.Bottom);
                    Lighting.LightTiles(destination.Left, destination.Right, destination.Top, destination.Bottom);
                    Color stale = Lighting.GetColor(destination.Center.X, destination.Center.Y);
                    Check(stale.R == 0 && stale.G == 0 && stale.B == 0,
                        "old two-pass camera refresh reproduces a black destination before Present");
                    Console.WriteLine($"Lighting baseline: two native refresh calls leave daylight destination {stale}");
                    Lighting.Initialize();
                    for (int i = 0; i < 8; i++)
                        Lighting.LightTiles(source.Left, source.Right, source.Top, source.Bottom);
                }
                if (mode == LightMode.Color)
                {
                    // Advance the real state machine, leaving its working scan
                    // on the OLD area if the transition starts at Blur (3).
                    while (Convert.ToInt32(state.GetValue(engine)) != phase)
                        Lighting.LightTiles(source.Left, source.Right, source.Top, source.Bottom);
                }
                GameMain.screenPosition = new Vector2(destination.X, destination.Y) * 16;
                GameMain.screenLastPosition = GameMain.screenPosition;
                Set(system, "refreshLighting", true);
                GameMain.renderNow = false;
                GameMain.renderCount = 99;
                // The actual native renderNow order: these calls happen before
                // tiles/background targets read the active lighting map.
                Lighting.LightTiles(destination.Left, destination.Right, destination.Top, destination.Bottom);
                Lighting.LightTiles(destination.Left, destination.Right, destination.Top, destination.Bottom);
                Color color = Lighting.GetColor(destination.Center.X, destination.Center.Y);
                Console.WriteLine($"Lighting destination fixture: mode={mode}, returning={returning}, startStage={phase}, color={color}");
                Check((color.R > 0 && color.G > 0 && color.B > 0) == !returning,
                    $"native destination lightmap is published before drawing: {mode}, returning={returning}, phase={phase}");
                if (mode == LightMode.Color)
                    Check(Get<Rectangle>(engine, "_activeProcessedArea").Contains(destination),
                        $"published modern lightmap covers the destination from stage {phase}, including an old pending scan");
                Check(!Get<bool>(system, "refreshLighting"), "lighting completion runs once per transition");
            }
        }
        Lighting.Mode = LightMode.Color;
        Call(system, "ResetCamera");
    }

    private static void CheckChargingDirectionChanges()
    {
        ResetTiles();
        FairyPlayer owner = NewOwner();
        Saria saria = NewSaria();
        GameMain.projectile[0] = saria.Projectile;
        uint tick = 5000;
        void MoveRight()
        {
            Tick(tick); Capture(owner, right: true); Tick(++tick);
            Call(saria, "UpdateLinkCableManualControl", owner, true);
            saria.CanMove = 1; // Normal AI recalculates permission before manual integration.
            Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
        }
        saria.ChannelState = 10;
        saria.IsCharging = 0;
        saria.Projectile.frame = 4;
        MoveRight();
        Check(saria.Projectile.velocity == Vector2.Zero && saria.CanMove == 0, "initial charging windup still blocks movement");
        saria.ChannelState = 21;
        saria.IsCharging = 1;
        saria.Projectile.frame = 8;
        MoveRight();
        Check(saria.Projectile.velocity == Vector2.Zero, "first charging frame still finishes before movement unlocks");
        saria.Projectile.frame = 9;
        MoveRight();
        Check(saria.Projectile.velocity.X > 0 && saria.CanMove == 1, "finishing charge startup unlocks manual movement");

        var native = new Player { maxRunSpeed = owner.Player.maxRunSpeed, accRunSpeed = owner.Player.accRunSpeed,
            runAcceleration = owner.Player.runAcceleration, runSlowdown = owner.Player.runSlowdown,
            velocity = saria.Projectile.velocity };
        for (int frame = 0; frame < 140; frame++)
        {
            int direction = (frame / 35) % 2 == 0 ? -1 : 1;
            // Reversals pass through the idle speed band, where the existing
            // charge animation returns to 8. Its pose must not replay startup.
            saria.Projectile.frame = frame % 5 == 0 ? 8 : 36;
            saria.ChannelState++;
            native.controlLeft = direction < 0;
            native.controlRight = direction > 0;
            native.HorizontalMovement();
            Tick(tick); Capture(owner, left: direction < 0, right: direction > 0); Tick(++tick);
            saria.CanMove = 1; // Reproduce the regular AI permission pass each tick.
            Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
            Near(saria.Projectile.velocity.X, native.velocity.X,
                $"charging reversal keeps native acceleration/braking through charge frame 8: frame={frame}");
            Check(saria.CanMove == 1, "established charge never replays its movement lock on a direction change");
            if (Math.Abs(native.velocity.X) > 0.05f)
                Check(saria.Projectile.spriteDirection == Math.Sign(native.velocity.X), "charge facing follows travel through braking");
        }
        saria.ChannelState = 0;
        saria.IsCharging = 0;
        MoveRight();
        saria.ChannelState = 21;
        saria.IsCharging = 1;
        saria.Projectile.frame = 8;
        MoveRight();
        Check(saria.Projectile.velocity == Vector2.Zero && saria.CanMove == 0,
            "a new charge gets its initial animation pause again");
        saria.Projectile.frame = 9;
        MoveRight();
        saria.IsCharging = 0;
        MoveRight();
        Check(saria.Projectile.velocity == Vector2.Zero, "interrupting active charge restores the startup movement lock");
        saria.IsCharging = 1;
        saria.Projectile.frame = 8;
        MoveRight();
        Check(saria.Projectile.velocity == Vector2.Zero, "resumed charge must finish its startup pose again");
        saria.Projectile.frame = 9;
        MoveRight();
        owner.Player.inventory[0].type = ItemID.DirtBlock;
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        owner.Player.inventory[0].type = ItemID.Wood;
        saria.Projectile.frame = 8;
        MoveRight();
        Check(saria.Projectile.velocity == Vector2.Zero,
            "leaving manual control clears the charge movement exemption");
        saria.Projectile.active = false;
        Console.WriteLine("PASS: intentional charge startup pause, repeated native reversals without renewed frame-8 stalls, new-charge and item-exit resets.");
    }

    private static void CheckManualControlRefinements()
    {
        ResetTiles();
        FairyPlayer owner = NewOwner();
        Saria saria = NewSaria();
        for (uint tick = 300; tick < 320; tick++)
        {
            Tick(tick); Capture(owner, up: true); Tick(tick + 1);
            Call(saria, "UpdateLinkCableManualControl", owner, true);
            Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
            if (tick == 302)
                Check(saria.Projectile.velocity.Y < -1f, "a brief Up press reaches the existing rising-animation threshold");
        }
        Check(saria.Projectile.position.Y < 350f && saria.Projectile.velocity.Y <= -5f,
            "held Up gains useful altitude with upward acceleration");
        Vector2 heldPosition = saria.Projectile.position;
        Vector2 expectedMarker = (Vector2)typeof(Saria).GetProperty("SariaNavRef", All).GetValue(saria);
        owner.Player.inventory[0].type = ItemID.DirtBlock;
        Tick(320); Capture(owner, right: true); Tick(321);
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(owner.Player.controlRight && !Get<bool>(saria, "_linkCableManual"), "item switch restores player movement");
        Check(owner.LinkCableTarget == expectedMarker && saria.Projectile.position == heldPosition
            && saria.Projectile.velocity == Vector2.Zero, "item switch anchors the marker at Saria and stops momentum");
        Check(saria.Projectile.netUpdate, "item-switch transition requests the existing projectile sync");
        owner.Player.inventory[0].type = ItemID.Wood;
        Tick(321); Capture(owner); Tick(322);
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(!Get<bool>(saria, "_linkCableManual") && owner.LinkCableTarget == expectedMarker,
            "returning to the Heal Ball without input preserves the hold marker");
        Tick(322); Capture(owner, left: true); Tick(323);
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(Get<bool>(saria, "_linkCableManual") && owner.LinkCableTarget == Vector2.Zero,
            "new keyboard movement cancels the automatic hold marker");
        owner.LinkCable = false;
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(!Get<bool>(saria, "_linkCableManual") && owner.LinkCableTarget == Vector2.Zero,
            "turning the cable off does not create a hold marker");
        Console.WriteLine("PASS: upward lift, item-switch marker, stationary handoff and keyboard takeover.");
    }

    private static void CheckControlContext()
    {
        FairyPlayer owner = NewOwner();
        owner.Player.position = new Vector2(100, 100);
        Saria saria = NewSaria();
        GameMain.projectile[37] = saria.Projectile;
        Saria otherSaria = NewSaria();
        otherSaria.Projectile.owner = 1;
        GameMain.projectile[4] = otherSaria.Projectile;
        Type contextType = typeof(Saria).Assembly.GetType("SariaMod.SariaControlContext", true);
        object Resolve(Projectile candidate = null) => contextType.GetMethod("Resolve", All)
            .Invoke(null, new object[] { owner.Player, owner, candidate });
        foreach (int peer in new[] { 0, 1, 255 })
        {
            GameMain.myPlayer = peer;
            object context = Resolve(otherSaria.Projectile);
            Check((bool)contextType.GetProperty("IsLinkCable", All).GetValue(context), "projectile can query the owner's cable state on every peer");
            Check(ReferenceEquals(contextType.GetProperty("Subject", All).GetValue(context), saria.Projectile),
                "linked checks select the correct owner's Saria regardless of local player or slot");
            Check((Vector2)contextType.GetProperty("Center", All).GetValue(context) == saria.Projectile.Center
                && (Rectangle)contextType.GetProperty("Hitbox", All).GetValue(context) == saria.Projectile.Hitbox,
                "linked spatial checks use Saria's center and hitbox");
        }
        owner.LinkCable = false;
        Check(ReferenceEquals(contextType.GetProperty("Subject", All).GetValue(Resolve()), owner.Player),
            "unlinked projectiles use the player");
        owner.LinkCable = true;
        saria.Projectile.active = false;
        Check(ReferenceEquals(contextType.GetProperty("Subject", All).GetValue(Resolve()), owner.Player),
            "missing Saria falls back to owner without selecting another player's Saria");
        otherSaria.Projectile.active = false;
        foreach (int invalidOwner in new[] { -1, GameMain.maxPlayers, GameMain.maxPlayers + 1 })
        {
            var unowned = new Projectile { owner = invalidOwner, position = new Vector2(20, 30) };
            object context = contextType.GetMethod("ForProjectile", All).Invoke(null, new object[] { unowned });
            Check(!(bool)contextType.GetProperty("IsLinkCable", All).GetValue(context)
                && ReferenceEquals(contextType.GetProperty("Subject", All).GetValue(context), unowned),
                "unowned projectiles have a safe non-linked context");
        }
        GameMain.myPlayer = 0;
        Console.WriteLine("PASS: shared projectile control context, owned Saria lookup, remote peers, unlink and missing-Saria fallback.");
    }
    private static void StepManual(Saria saria, FairyPlayer owner, ref uint tick,
        bool jump = false, bool up = false, bool down = false)
    {
        Tick(tick);
        Capture(owner, jump: jump, up: up, down: down);
        Tick(++tick);
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        if (Get<bool>(saria, "_linkCableManual"))
            Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
    }

    private static void CheckLinkCableJump()
    {
        float JumpArc(int holdTicks)
        {
            ResetTiles();
            for (int x = 10; x < 100; x++) Tile(x, 60);
            FairyPlayer controls = NewOwner();
            Saria jumper = NewSaria();
            jumper.Projectile.position.Y = 884;
            uint tick = 400;
            float highest = 884;
            int launches = 0;
            float previousYSpeed = 0;
            for (int frame = 0; frame < 180; frame++)
            {
                StepManual(jumper, controls, ref tick, jump: frame < holdTicks);
                if (frame == 0)
                    Check(jumper.Projectile.velocity.Y < -1f, "Space starts with a distinct upward jump impulse");
                if (jumper.Projectile.velocity.Y < 0 && previousYSpeed >= 0) launches++;
                previousYSpeed = jumper.Projectile.velocity.Y;
                highest = Math.Min(highest, jumper.Projectile.position.Y);
            }
            Console.WriteLine($"Jump arc: heldTicks={holdTicks}, rise={884 - highest}, launches={launches}, endY={jumper.Projectile.position.Y}");
            Near(jumper.Projectile.position.Y, 884, "gravity brings the jump back to the floor");
            Check(launches == 1 && jumper.Projectile.velocity == Vector2.Zero,
                "holding Space through landing cannot automatically jump again");
            Check(Get<bool>(jumper, "_linkCableGravity"), "gravity persists after landing until Up restores flight");
            StepManual(jumper, controls, ref tick);
            StepManual(jumper, controls, ref tick, jump: true);
            Check(jumper.Projectile.velocity.Y < -1f, "release and a fresh Space press allow another ground jump");
            return 884 - highest;
        }
        float tapRise = JumpArc(1);
        float heldRise = JumpArc(180);
        Check(heldRise > tapRise + 16 && heldRise < 200,
            "holding Space extends the jump but has a finite height");

        ResetTiles();
        FairyPlayer owner = NewOwner();
        Saria saria = NewSaria();
        uint clock = 700;
        for (int i = 0; i < 60; i++) StepManual(saria, owner, ref clock, jump: true);
        Check(saria.Projectile.velocity.Y > 1f && Get<bool>(saria, "_linkCableGravity"),
            "jumping from hover eventually falls even with Space held");
        StepManual(saria, owner, ref clock);
        StepManual(saria, owner, ref clock, jump: true);
        Check(saria.Projectile.velocity.Y < -1f && Get<int>(saria, "_linkCableJumpsUsed") == 2,
            "a fresh Space press gives the second jump in midair");
        StepManual(saria, owner, ref clock, jump: true, up: true);
        Check(!Get<bool>(saria, "_linkCableGravity") && saria.Projectile.velocity.Y < 0f,
            "Up takes priority over Space and catches the fall");
        for (int i = 0; i < 60; i++) StepManual(saria, owner, ref clock, jump: true);
        Check(!Get<bool>(saria, "_linkCableGravity") && saria.Projectile.velocity == Vector2.Zero,
            "releasing Up restores sustained hover and an already-held Space cannot restart the jump");
        StepManual(saria, owner, ref clock);
        StepManual(saria, owner, ref clock, jump: true);
        Check(Get<bool>(saria, "_linkCableGravity") && saria.Projectile.velocity.Y < 0,
            "a fresh Space press can jump from restored hover");
        Check(Get<int>(saria, "_linkCableJumpsUsed") == 1, "returning to flight refills all three jumps");
        for (int jump = 2; jump <= 3; jump++)
        {
            StepManual(saria, owner, ref clock);
            StepManual(saria, owner, ref clock, jump: true);
            Check(Get<int>(saria, "_linkCableJumpsUsed") == jump && saria.Projectile.velocity.Y < 0f,
                "restored flight allows both additional air jumps");
        }
        StepManual(saria, owner, ref clock);
        saria.Projectile.velocity.Y = 2f;
        StepManual(saria, owner, ref clock, jump: true);
        Check(saria.Projectile.velocity.Y > 0f && Get<int>(saria, "_linkCableJumpsUsed") == 3,
            "a fourth press cannot restart the jump until landing or flight is restored");
        owner.Player.inventory[0].type = ItemID.DirtBlock;
        StepManual(saria, owner, ref clock);
        Check(!Get<bool>(saria, "_linkCableGravity") && saria.Projectile.velocity == Vector2.Zero,
            "switching items resets jump gravity and holds the current position");

        ResetTiles();
        for (int x = 10; x < 100; x++) Tile(x, 20);
        owner = NewOwner(); saria = NewSaria();
        saria.Projectile.position.Y = 308;
        StepManual(saria, owner, ref clock, jump: true);
        Check(saria.Projectile.velocity.Y == 0f && Get<int>(saria, "_linkCableJumpHoldRemaining") == 0,
            "ceiling collision cancels the remaining jump extension");
        StepManual(saria, owner, ref clock, jump: true);
        Console.WriteLine($"Ceiling release: position={saria.Projectile.position}, velocity={saria.Projectile.velocity}, hold={Get<int>(saria, "_linkCableJumpHoldRemaining")}");
        Check(saria.Projectile.velocity.Y > 0f, "held Space cannot keep pushing upward into the ceiling");

        ResetTiles();
        owner = NewOwner(); saria = NewSaria();
        owner.LinkCable = false;
        StepManual(saria, owner, ref clock, jump: true);
        owner.LinkCable = true;
        StepManual(saria, owner, ref clock, jump: true);
        Check(!Get<bool>(saria, "_linkCableGravity"), "enabling the cable with Space already held does not manufacture a press");

        float originalSpeed = Player.jumpSpeed;
        int originalHeight = Player.jumpHeight;
        try
        {
            owner = NewOwner(); saria = NewSaria();
            owner.Player.jumpSpeedBoost = 1.5f;
            owner.Player.gravity = 0.1f;
            Player.jumpSpeed = 11f; Player.jumpHeight = 30;
            StepManual(saria, owner, ref clock, jump: true);
            Near(Get<float>(saria, "_linkCableJumpSpeed"), 6.51f, "jump keeps equipment bonuses without shared player jump values");
            Check(Get<int>(saria, "_linkCableJumpHoldRemaining") == 15, "dry Saria keeps her own finite jump window");
            Near(Player.jumpSpeed, 11f, "Saria does not overwrite the engine's shared jump values");
        }
        finally { Player.jumpSpeed = originalSpeed; Player.jumpHeight = originalHeight; }
        Console.WriteLine("PASS: finite Space jumps, gravity, hold/release, landing, ceiling, Up override and per-owner physics.");
    }

    private static void CheckJumpFlightEffects()
    {
        ResetTiles();
        var owner = NewOwner();
        var saria = NewSaria();
        uint tick = 2100;
        int rings = 0;
        MethodInfo spawn = typeof(PsychicJumpPlatformProjectile).GetMethod("SpawnPair", All);
        Action<IEntitySource, Vector2, int, float, int> record = (source, position, player, gravity, flags) =>
        {
            Check(flags == PsychicJumpPlatformProjectile.DrawAroundProjectileFlag,
                "jump uses original ring, without flat or landing-sound flags");
            rings++;
        };
        HookEndpointManager.Add(spawn, record);
        try
        {
            for (int jump = 1; jump <= 3; jump++)
            {
                StepManual(saria, owner, ref tick, jump: true);
                Check(saria.Projectile.frame == 40,
                    "accepted jump enters flight during movement, without waiting for an animation tick");
                // Native animation's delayed entry must not play another Fly.
                int previousSoundTick = Get<int[]>(saria, "_lastSoundTick")[2];
                Call(saria, "PlaySyncedSariaSound", SariaMod.Netcode.SariaSoundSync.SariaSoundId.Fly, false);
                Check(Get<int[]>(saria, "_lastSoundTick")[2] == previousSoundTick,
                    "animation flight sound waits for the accepted jump's single cue");
                Call(saria, "UpdatePsychicMovementWaves");
                Check(rings == jump && Get<int[]>(saria, "_lastSoundTick")[2] == (int)tick,
                    "each jump emits one original ring and Fly sound even inside the normal sound cooldown");
                saria.Projectile.frame = 40;
                Call(saria, "UpdatePsychicMovementWaves");
                Check(rings == jump, "entering the flight frames does not duplicate the jump ring");
                StepManual(saria, owner, ref tick);
                Call(saria, "UpdatePsychicMovementWaves");
            }
            StepManual(saria, owner, ref tick, jump: true);
            int lastSoundTick = Get<int[]>(saria, "_lastSoundTick")[2];
            Call(saria, "UpdatePsychicMovementWaves");
            Check(rings == 3 && Get<int[]>(saria, "_lastSoundTick")[2] == lastSoundTick,
                "rejected fourth jump emits no ring or sound");
        }
        finally { HookEndpointManager.Remove(spawn, record); }
        Console.WriteLine("PASS: three distinct original jump rings/sounds, rapid air jumps, delayed animation deduplication and rejected fourth press.");
    }

    private static void CheckJumpAnimation()
    {
        foreach (int state in new[] { 0, 3, 4 })
        foreach (int frame in new[] { 0, 3, 36, 39, 97, 98 })
        foreach (bool talking in new[] { false, true })
        {
            var saria = NewSaria();
            saria.SariaTalking = talking;
            saria.Projectile.ai[0] = state;
            saria.Projectile.frame = frame;
            saria.Projectile.frameCounter = 17;
            Call(saria, "StartLinkCableJumpAnimation");
            Check(saria.Projectile.frame == 40 && saria.Projectile.frameCounter == 0
                && saria.Projectile.netUpdate && saria.SariaTalking == talking,
                "jump immediately enters existing flight frames from locomotion, including during ordinary conversation");
        }
        foreach (int frame in new[] { 40, 41, 42 })
        foreach (bool talking in new[] { false, true })
        {
            var saria = NewSaria();
            saria.SariaTalking = talking;
            saria.Projectile.frame = frame;
            saria.Projectile.frameCounter = 17;
            Call(saria, "StartLinkCableJumpAnimation");
            Check(saria.Projectile.frame == frame && saria.Projectile.frameCounter == 17,
                "an existing running/flight cycle is not restarted by a jump");
        }
        foreach (Action<Saria> block in new Action<Saria>[] {
            s => s.Projectile.ai[0] = 1, s => s.Projectile.ai[0] = 2,
            s => s.Sleep = true, s => Set(s, "IsPlayerAsleep", true),
            s => s.Eating = 1, s => Set(s, "Sneezing", true), s => s.ChannelState = 1,
            s => s.TransformTimer = 1 })
        foreach (bool talking in new[] { false, true })
        {
            var saria = NewSaria();
            saria.SariaTalking = talking;
            saria.Projectile.frame = 18;
            saria.Projectile.frameCounter = 17;
            block(saria);
            Call(saria, "StartLinkCableJumpAnimation");
            Check(saria.Projectile.frame == 18 && saria.Projectile.frameCounter == 17,
                "jump entry preserves the active non-locomotion animation");
        }
        Console.WriteLine("PASS: immediate flight animation with ordinary conversation open or closed, ongoing flight/run preservation and protected animation states.");
    }

    private static void CheckPsychicMovementWaves()
    {
        MethodInfo spawnPair = typeof(PsychicJumpPlatformProjectile).GetMethod("SpawnPair", All);
        var emittedFlags = new System.Collections.Generic.List<int>();
        var emittedPositions = new System.Collections.Generic.List<Vector2>();
        Action<IEntitySource, Vector2, int, float, int> recordPair = (source, position, owner, gravity, flags) =>
        {
            emittedFlags.Add(flags);
            emittedPositions.Add(position);
            Console.WriteLine($"Psychic ring: owner={owner}, position={position}, flags={flags}");
        };
        HookEndpointManager.Add(spawnPair, recordPair);
        try
        {
            ResetTiles();
            Saria saria = NewSaria();
            Set(saria, "_linkCableManual", true);
            // Reproduce entering manual control after the normal detector last
            // saw ground. Its cached result remains true during manual flight.
            Set(saria, "_dbgGroundTouching", true);
            Set(saria, "wasGroundedForPsychicWave", true);
            saria.Projectile.frame = 40;
            saria.Projectile.velocity = new Vector2(0, -2);
            Call(saria, "UpdatePsychicMovementWaves");
            Console.WriteLine($"Flight-ring regression: cachedGround=true, emptyWorld=true, emitted={emittedFlags.Count}");
            Check(emittedFlags.Count == 1 && emittedFlags[0] == PsychicJumpPlatformProjectile.DrawAroundProjectileFlag,
                "manual flight emits the original ring despite the stale normal ground detector");
            Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == 1, "sustained flying emits no repeated entry rings");

            foreach (int surface in new[] { 0, 1, 2, 3, 4 })
            {
                ResetTiles();
                if (surface <= 1)
                    for (int x = 20; x < 60; x++) Tile(x, 40, surface == 1 ? TileID.Platforms : TileID.Stone);
                else
                {
                    Tile(40, 40);
                    var tile = GameMain.tile[40, 40];
                    if (surface == 2) tile.IsHalfBlock = true;
                    else tile.Slope = surface == 3 ? SlopeType.SlopeDownRight : SlopeType.SlopeDownLeft;
                }
                saria = NewSaria();
                Set(saria, "_linkCableManual", true);
                Set(saria, "_dbgGroundTouching", true);
                Set(saria, "wasGroundedForPsychicWave", true);
                // The probe body is 22x40 at (13,36); feet are narrower and mirror with facing.
                saria.Projectile.position = new Vector2(surface == 4 ? 615 : 630, 530);
                saria.Projectile.velocity = new Vector2(0, 6);
                saria.Projectile.frame = 97;
                int before = emittedFlags.Count;
                Call(saria, "UpdatePsychicMovementWaves");
                for (int tick = 0; tick < 30; tick++)
                {
                    object[] movement = { saria.Projectile.position, saria.Projectile.velocity, 48, false, 0 };
                    Motion.GetMethod("MoveWithCollision", All).Invoke(null, movement);
                    saria.Projectile.position = (Vector2)movement[0];
                    saria.Projectile.velocity = (Vector2)movement[1];
                    Call(saria, "UpdatePsychicMovementWaves");
                }
                Console.WriteLine($"Landing-ring fixture: surface={surface}, emitted={emittedFlags.Count - before}, position={saria.Projectile.position}");
                Check(emittedFlags.Skip(before).Count(flags => (flags & PsychicJumpPlatformProjectile.PlaySoundFlag) != 0) == 1
                    && emittedFlags[^1] == (PsychicJumpPlatformProjectile.DrawAroundProjectileFlag | PsychicJumpPlatformProjectile.PlaySoundFlag),
                    "native contact emits one landing ring with the original sound flags");
            }
            ResetTiles();
            for (int x = 20; x < 60; x++) Tile(x, 40, TileID.Platforms);
            saria = NewSaria();
            Set(saria, "_linkCableManual", true);
            Set(saria, "_dbgGroundTouching", true);
            Set(saria, "wasFallingForPsychicWave", true);
            Set(saria, "_linkCableLastInput", Vector2.UnitY);
            saria.Projectile.position = new Vector2(630, 564);
            saria.Projectile.velocity = new Vector2(0, 6);
            int beforeDrop = emittedFlags.Count;
            Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Skip(beforeDrop).All(flags => (flags & PsychicJumpPlatformProjectile.PlaySoundFlag) == 0)
                && !Get<bool>(saria, "wasGroundedForPsychicWave"),
                "dropping through a platform does not create a false landing ring");

            ResetTiles();
            saria = NewSaria();
            Set(saria, "_linkCableManual", true);
            Set(saria, "_dbgGroundTouching", true);
            saria.Projectile.frame = 40;
            GameMain.myPlayer = 1;
            int count = emittedFlags.Count;
            Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == count, "observers cannot spawn duplicate ring projectiles");
            GameMain.myPlayer = 0;
            saria = NewSaria();
            saria.Projectile.frame = 40;
            Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == count + 1, "normal non-manual flight still emits its original entry ring");
            saria = NewSaria();
            Set(saria, "_linkCableManual", true);
            count = emittedFlags.Count;
            for (int tick = 0; tick <= 120; tick++)
            {
                Set(saria, "psychicAnimationFrameStep", (uint)(tick / 15));
                Call(saria, "UpdatePsychicMovementWaves");
            }
            Check(emittedFlags.Count == count + 3
                && emittedFlags.Skip(count).All(flags => flags == (PsychicJumpPlatformProjectile.DrawAroundProjectileFlag | PsychicJumpPlatformProjectile.FlatSupportFlag)),
                "unsupported idle repeats the silent flat variant every fourth actual animation advance");
            Near(emittedPositions[^1].Y, saria.Projectile.position.Y + saria.Projectile.height - 3f,
                "flat support rings sit six pixels below the original wave baseline");
            saria.Projectile.frame = 36;
            count = emittedFlags.Count;
            for (uint frame = 9; frame <= 12; frame++)
            {
                Set(saria, "psychicAnimationFrameStep", frame);
                Call(saria, "UpdatePsychicMovementWaves");
            }
            Check(emittedFlags.Count == count + 1, "unsupported walking also receives the periodic ring");
            saria.Projectile.frame = 22;
            Set(saria, "Sneezing", true);
            count = emittedFlags.Count;
            for (uint frame = 13; frame <= 16; frame++)
            {
                Set(saria, "psychicAnimationFrameStep", frame);
                Call(saria, "UpdatePsychicMovementWaves");
            }
            Check(emittedFlags.Count == count + 1 && (emittedFlags[^1] & PsychicJumpPlatformProjectile.PlaySoundFlag) == 0,
                "a sneeze preserves the four-frame pulse phase and stays silent");
            count = emittedFlags.Count;
            for (int tick = 0; tick < 120; tick++) Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == count, "a paused animation cannot advance the support-ring timer");
            Set(saria, "Sneezing", false);
            saria.Projectile.frame = 97;
            count = emittedFlags.Count;
            for (int frame = 0; frame < 241; frame++) Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == count, "falling alone cannot trigger support rings");
            foreach (bool manual in new[] { false, true })
            foreach (int stance in new[] { 3, 4, 5, 8, 9, 10, 11 })
            {
                saria = NewSaria();
                Set(saria, "_linkCableManual", manual);
                saria.Eating = stance < 8 ? stance : 0;
                saria.ChannelState = stance >= 8 ? 100 : 0;
                saria.Projectile.frame = stance >= 8 ? stance : 22;
                count = emittedFlags.Count;
                for (int tick = 0; tick <= 120; tick++)
                {
                    Set(saria, "psychicAnimationFrameStep", (uint)(tick / 15));
                    Call(saria, "UpdatePsychicMovementWaves");
                }
                Console.WriteLine($"Support stance: manual={manual}, eating={saria.Eating}, charging={saria.ChannelState}, rings={emittedFlags.Count - count}, feetAlpha={Get<float>(saria, "psychicFeetOpacity")}");
                Check(emittedFlags.Count == count + 3 && emittedFlags.Skip(count).All(flags =>
                    flags == (PsychicJumpPlatformProjectile.DrawAroundProjectileFlag | PsychicJumpPlatformProjectile.FlatSupportFlag)),
                    "unsupported eating and stationary charging retain the silent fourth-frame pulse cadence");
                Near(Get<float>(saria, "psychicFeetOpacity"), 0.18f, "eating and stationary charging also fade the feet artwork beside the rings");
            }
            saria = NewSaria();
            saria.ChannelState = 100;
            saria.Projectile.frame = 8;
            saria.Projectile.velocity = new Vector2(1, 0);
            count = emittedFlags.Count;
            Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == count, "charging outside the stationary movement threshold does not gain a support pulse");
            saria.Projectile.velocity = Vector2.Zero;
            Set(saria, "_dbgGroundTouching", true);
            Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == count, "grounded charging keeps the normal grounded ring rule");
            saria.Eating = 3;
            saria.ChannelState = 0;
            saria.Projectile.frame = 22;
            Call(saria, "UpdatePsychicMovementWaves");
            Check(emittedFlags.Count == count, "grounded eating does not gain unsupported rings");
            foreach (int direction in new[] { -1, 1 })
            {
                saria.Projectile.spriteDirection = direction; saria.Projectile.scale = 1.5f;
                Call(saria, "SpawnPsychicFootWave", false, true);
                Near(emittedPositions[^1].X, saria.Projectile.Center.X + direction * 6f,
                    "resting foot rings shift four scaled pixels toward the current facing direction");
                Call(saria, "SpawnPsychicFootWave", false, false);
                Near(emittedPositions[^1].X, saria.Projectile.Center.X,
                    "ordinary takeoff and landing rings retain their original horizontal center");
            }
            Console.WriteLine("PASS: manual takeoff/landing rings, full blocks, platforms, half blocks, slopes and owner-only spawning.");
        }
        finally
        {
            GameMain.myPlayer = 0;
            HookEndpointManager.Remove(spawnPair, recordPair);
        }
    }

    private static void CheckFlatRingGeometry()
    {
        PsychicJumpPlatformProjectile Ring(int flags, int remaining)
        {
            var ring = new PsychicJumpPlatformProjectile();
            var projectile = new Projectile { timeLeft = remaining };
            projectile.ai[1] = flags + 1;
            projectile.localAI[0] = ((flags & PsychicJumpPlatformProjectile.FlatSupportFlag) != 0 ? 38 : 28) - remaining;
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(ring, projectile);
            return ring;
        }
        var normal = Ring(PsychicJumpPlatformProjectile.DrawAroundProjectileFlag, 21);
        var flat = Ring(PsychicJumpPlatformProjectile.DrawAroundProjectileFlag | PsychicJumpPlatformProjectile.FlatSupportFlag, 31);
        Check((int)typeof(PsychicJumpPlatformProjectile).GetProperty("EffectLifetime", All).GetValue(normal) == 28
            && (int)typeof(PsychicJumpPlatformProjectile).GetProperty("EffectLifetime", All).GetValue(flat) == 38,
            "flat pulse lasts longer while original event lifetime remains unchanged");
        foreach (float scale in new[] { 1f, 0.65f, 0.42f })
        {
            object[] state = { 0f, scale, Vector2.Zero, 0f, 0f, 0f };
            typeof(PsychicJumpPlatformProjectile).GetMethod("TryGetRingState", All).Invoke(flat, state);
            object[] original = { 0f, scale, Vector2.Zero, 0f, 0f, 0f };
            typeof(PsychicJumpPlatformProjectile).GetMethod("TryGetRingState", All).Invoke(normal, original);
            Near((float)state[4] / (float)state[3], 0.09f, "every nested ring has the same flattened ellipse ratio");
            Check((float)state[3] < (float)original[3] && ((Vector2)state[2]).Y < ((Vector2)original[2]).Y,
                "flat pulse expands slower and travels less downward at the same age");
        }
        int oldNetMode = GameMain.netMode;
        GameMain.netMode = NetmodeID.Server; // Exercise both halves without client lighting or audio.
        try
        {
            foreach (float half in new[] { PsychicJumpPlatformProjectile.BackHalf, PsychicJumpPlatformProjectile.FrontHalf })
            {
                var fresh = Ring(PsychicJumpPlatformProjectile.DrawAroundProjectileFlag | PsychicJumpPlatformProjectile.FlatSupportFlag, 28);
                fresh.SetDefaults();
                fresh.Projectile.localAI[0] = 0;
                fresh.Projectile.ai[0] = half;
                object[] birth = { 0f, 1f, Vector2.Zero, 0f, 0f, 0f };
                typeof(PsychicJumpPlatformProjectile).GetMethod("TryGetRingState", All).Invoke(fresh, birth);
                Console.WriteLine($"Flat ring birth: half={half}, remaining={fresh.Projectile.timeLeft}, age={fresh.Projectile.localAI[0]}, radius={birth[3]}, opacity={birth[5]}");
                Near((float)birth[5], 0f, "a flat ring cannot appear already expanded before its first AI tick");
                var previousRadius = new float[3];
                var previousTravel = new float[3];
                var previousOpacity = new float[3];
                float[] delays = { 0f, 0.12f, 0.25f };
                float[] scales = { 1f, 0.65f, 0.42f };
                for (int tick = 0; tick <= 38; tick++)
                {
                    for (int ringIndex = 0; ringIndex < scales.Length; ringIndex++)
                    {
                        object[] state = { delays[ringIndex], scales[ringIndex], Vector2.Zero, 0f, 0f, 0f };
                        typeof(PsychicJumpPlatformProjectile).GetMethod("TryGetRingState", All).Invoke(fresh, state);
                        float radius = (float)state[3], travel = ((Vector2)state[2]).Y, opacity = (float)state[5];
                        Check(radius >= previousRadius[ringIndex] && travel >= previousTravel[ringIndex],
                            $"flat ring flows only outward from birth through expiry: half={half}, ring={ringIndex}, tick={tick}");
                        Check(Math.Abs(opacity - previousOpacity[ringIndex]) < 0.2f,
                            $"flat ring fades continuously without a birth/reset pop: half={half}, ring={ringIndex}, tick={tick}");
                        previousRadius[ringIndex] = radius;
                        previousTravel[ringIndex] = travel;
                        previousOpacity[ringIndex] = opacity;
                    }
                    if (tick == 38) break;
                    fresh.AI();
                    fresh.Projectile.timeLeft--;
                }
                Check(previousOpacity.All(opacity => opacity == 0f), "every flat ring fades fully before expiry");
            }
        }
        finally { GameMain.netMode = oldNetMode; }
        Console.WriteLine("PASS: flat ring lifetime, flattening, slower expansion, reduced downward travel and continuous outward birth-to-expiry motion.");
    }

    private static void CheckSneezeInterruption()
    {
        void Buff<T>(T buff, int id) where T : ModBuff
        {
            typeof(ModBuff).GetProperty("Type", All).SetValue(buff, id);
            Register(buff);
        }
        Buff(new SariaMod.Buffs.StatLower(), 301);
        Buff(new SariaMod.Buffs.Sickness(), 302);
        Buff(new SariaMod.Buffs.BloodmoonBuff(), 303);
        Buff(new SariaMod.Buffs.EclipseBuff(), 304);
        var owner = NewOwner();
        var saria = NewSaria();
        foreach (int frame in new[] { 12, 21, 22, 35 })
        {
            Set(saria, "Sneezing", true);
            saria.Projectile.frame = frame;
            saria.Projectile.frameCounter = 8;
            saria.IdleAnimator.OnSneezeStart();
            if (frame >= 22) saria.IdleAnimator.OnSneezeDust();
            saria.IdleAnimator.Interrupt(saria);
            Check(!Get<bool>(saria, "Sneezing") && saria.Projectile.frame == 0 && saria.Projectile.frameCounter == 0,
                $"normal sneeze can be cleanly interrupted at frame {frame}");
            Near(saria.IdleAnimator.SneezeTimer, saria.IdleAnimator.SneezeThreshold / 2f, "interruption gives half cooldown even after dust");
            Check(!saria.IdleAnimator.IsSneezeQueued && saria.Projectile.netUpdate, "queue clears and existing sync is requested");
        }
        saria.IdleAnimator.SneezeBiomeRate = 1f;
        saria.IdleAnimator.TickSneezeTimer();
        float timer = saria.IdleAnimator.SneezeTimer;
        saria.IdleAnimator.Interrupt(saria);
        Near(saria.IdleAnimator.SneezeTimer, timer, "ordinary idle interruption does not refill the sneeze countdown");
        Set(saria, "Sneezing", true);
        Set(saria, "BloodSneeze", true);
        saria.Projectile.frame = 22;
        saria.IdleAnimator.Interrupt(saria);
        Check(Get<bool>(saria, "Sneezing") && saria.Projectile.frame == 22, "blood sneeze remains protected");
        Set(saria, "BloodSneeze", false);
        foreach (int buff in new[] { 301, 302, 303, 304 })
        {
            owner.Player.buffType[0] = buff;
            owner.Player.buffTime[0] = 600;
            Console.WriteLine($"Sneeze protection fixture: buff={buff}, present={owner.Player.HasBuff(buff)}, registeredStatLower={ModContent.BuffType<SariaMod.Buffs.StatLower>()}, active={Get<bool>(saria, "Sneezing")}");
            saria.IdleAnimator.Interrupt(saria);
            Check(Get<bool>(saria, "Sneezing"), "newly acquired blood-causing debuff protects the active sneeze");
        }
        owner.Player.buffType[0] = 0;
        owner.Player.buffTime[0] = 0;
        GameMain.myPlayer = 1;
        saria.IdleAnimator.Interrupt(saria);
        Check(Get<bool>(saria, "Sneezing"), "observer cannot cancel owner's sneeze");
        GameMain.myPlayer = 0;
        Tick(1900); Capture(owner, left: true); Tick(1901);
        saria.Projectile.velocity.X = 4f;
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
        Check(!Get<bool>(saria, "Sneezing") && saria.Projectile.velocity.X > 0 && saria.Projectile.spriteDirection == 1,
            "direction input cancels normal sneeze while braking preserves travel-facing");
        Call(saria, "TrySetSariaDirection", 1);
        Check(saria.Projectile.spriteDirection == 1, "late facing update also respects braking");
        Console.WriteLine("PASS: normal sneeze interruption, half timer, blood/debuff/observer protection and natural braking facing.");
    }

    private static void CheckInteractionReach()
    {
        ResetTiles();
        var owner = NewOwner();
        var saria = NewSaria();
        GameMain.projectile[0] = saria.Projectile;
        owner.Player.position = new Vector2(2000, 2000);
        Vector2 originalPosition = owner.Player.position;
        var geometry = (Player)Call(owner, "GetLinkCableInteractionGeometry", saria.Projectile);
        var system = new SariaLinkCableInteractions();
        system.Load();
        try
        {
            foreach (int peer in new[] { 0, 1, 255 })
            {
                GameMain.myPlayer = peer;
                for (int x = 15; x <= 38; x++)
                    for (int y = 15; y <= 38; y++)
                    {
                        Check(owner.Player.IsInTileInteractionRange(x, y) == geometry.IsInTileInteractionRange(x, y),
                            "native tile range uses Saria geometry on each peer");
                        Check(owner.Player.InInteractionRange(x, y) == geometry.InInteractionRange(x, y),
                            "native interaction range uses Saria geometry on each peer");
                    }
            }
            Check(owner.Player.position == originalPosition, "reach hooks never mutate the real player position");
            GameMain.myPlayer = 0;
            owner.LinkCable = false;
            Check(owner.Player.IsInTileInteractionRange(125, 125) && !owner.Player.IsInTileInteractionRange(26, 26),
                "unlinked reach immediately returns to real player");
            owner.LinkCable = true;
            owner.Player.inventory[0].type = ItemID.DirtBlock;
            Check(!owner.Player.IsInTileInteractionRange(26, 26), "another held item disables Saria interaction reach");
            owner.Player.inventory[0].type = ItemID.Wood;
            owner.HealBallRightHoldTimer = 4;
            Call(owner, "ConsumeLinkCableInteractionPress");
            Check(owner.HealBallRightHoldTimer == 0 && !owner.HealBallRightHoldActive && !owner.HealBallRightClick
                && !(bool)typeof(FairyPlayer).GetProperty("SariaRightControlDown", All).GetValue(owner),
                "consumed interaction press clears both route and aiming gestures");
        }
        finally { system.Unload(); GameMain.myPlayer = 0; saria.Projectile.active = false; }
        Console.WriteLine("PASS: native interaction hooks load/unload, owner/observer reach, gesture reservation and player position preservation.");
    }

    private static void CheckNativeDoorInteractions()
    {
        // The standalone harness has no GlobalTiles. Match the empty hook
        // arrays tModLoader installs during content loading before native hover.
        foreach (string name in new[] { "HookMouseOver", "HookRightClick" })
        {
            FieldInfo field = typeof(TileLoader).GetField(name, All);
            Console.WriteLine($"Native tile hook fixture: {name}, fieldType={field?.FieldType}, initialized={field?.GetValue(null) != null}");
            if (field != null && field.FieldType.IsArray && field.GetValue(null) == null)
                field.SetValue(null, Array.CreateInstance(field.FieldType.GetElementType(), 0));
        }
        var owner = NewOwner();
        var saria = NewSaria();
        GameMain.projectile[0] = saria.Projectile;
        saria.Projectile.position = new Vector2(408, 420);
        Set(saria, "_linkCableManual", true);
        owner.Player.position = new Vector2(2000, 2000);
        int visuals = 0;
        MethodInfo spawn = typeof(PsychicInteractionProjectile).GetMethod("Spawn", All);
        Action<Projectile, Vector2> record = (p, cursor) => visuals++;
        HookEndpointManager.Add(spawn, record);
        var system = new SariaLinkCableInteractions();
        system.Load();
        void Door(bool blocked = false, bool locked = false)
        {
            ResetTiles();
            GameMain.tileSolid[TileID.ClosedDoor] = true;
            Tile(28, 27); Tile(28, 31);
            for (int y = 28; y <= 30; y++)
            {
                Tile(28, y, TileID.ClosedDoor);
                var tile = GameMain.tile[28, y];
                tile.TileFrameY = (short)((locked ? 594 : 0) + (y - 28) * 18);
                if (blocked) { Tile(27, y); Tile(29, y); }
            }
        }
        try
        {
            Door();
            Call(saria, "UpdateTraversalDoors");
            Check(GameMain.tile[28, 29].TileType == TileID.OpenDoor && visuals == 1,
                "manual movement opens a real native door and emits one feedback effect");
            for (int i = 0; i < 20; i++) Call(saria, "UpdateTraversalDoors");
            Check(GameMain.tile[28, 29].TileType == TileID.OpenDoor && visuals == 1,
                "shared trail hinge tracking keeps the door open without repeated opening effects");
            saria.Projectile.position.X = 900;
            Console.WriteLine($"Door close fixture: NPC array ready={GameMain.npc.All(n => n != null)}, tracked={Get<System.Collections.Generic.HashSet<Point>>(saria, "_sariaOpenedDoors").Count}");
            Call(saria, "UpdateTraversalDoors");
            Check(GameMain.tile[28, 29].TileType == TileID.ClosedDoor,
                "manual traversal closes its tracked door after leaving, like dot-trail movement");
            saria.Projectile.position.X = 408;
            Set(saria, "_linkCableManual", false);
            var path = Get<System.Collections.Generic.List<Vector2>>(saria, "_followPath");
            path.Add(new Vector2(900, 420));
            Call(saria, "UpdateTraversalDoors");
            Check(GameMain.tile[28, 29].TileType == TileID.OpenDoor, "dot trail uses the same door handler");
            saria.Projectile.position.X = 900;
            Call(saria, "UpdateTraversalDoors");
            Check(GameMain.tile[28, 29].TileType == TileID.ClosedDoor, "dot-trail closing remains intact");
            path.Clear();
            saria.Projectile.position.X = 408;
            Set(saria, "_linkCableManual", true);
            Door(blocked: true);
            Call(saria, "UpdateTraversalDoors");
            Check(GameMain.tile[28, 29].TileType == TileID.ClosedDoor && visuals == 1,
                "obstructed native door stays closed without feedback");
            Door();
            Player.tileTargetX = 28; Player.tileTargetY = 29;
            owner.Player.releaseUseTile = true;
            owner.Player.tileInteractAttempted = true;
            GameMain.mouseRight = true;
            owner.Player.TileInteractionsCheck(28, 29);
            Check(owner.Player.cursorItemIconEnabled, "native mouse-over supplies the door icon near Saria");
            Check(GameMain.tile[28, 29].TileType == TileID.OpenDoor && visuals == 2,
                "native right-click opens a door using Saria reach while owner remains distant");
            Check(owner.Player.position == new Vector2(2000, 2000), "native interaction leaves owner location intact");
            owner.Player.TileInteractionsCheck(28, 29);
            Check(GameMain.tile[28, 29].TileType == TileID.OpenDoor && visuals == 2,
                "the same held press cannot toggle the door again");
            foreach (ushort type in new ushort[] { TileID.Chairs, TileID.Beds, TileID.CrystalBall, TileID.TeleportationPylon })
            {
                Tile(28, 29, type);
                owner.Player.cursorItemIconEnabled = false;
                typeof(FairyPlayer).GetProperty("LinkCableInteractionPressConsumed", All).SetValue(owner, false);
                owner.Player.TileInteractionsCheck(28, 29);
                Check(!owner.Player.cursorItemIconEnabled && visuals == 2
                    && owner.Player.position == new Vector2(2000, 2000),
                    $"native hover/use for excluded tile {type} cannot show an interaction or move the player");
            }
            foreach (ushort type in new ushort[] { TileID.Candles, TileID.WaterCandle, TileID.PeaceCandle, TileID.PlatinumCandle })
            {
                Tile(28, 29, type);
                var candle = GameMain.tile[28, 29];
                candle.TileFrameX = 0;
                foreach (short expectedFrame in new short[] { 18, 0 })
                {
                    int previousVisuals = visuals;
                    owner.Player.cursorItemIconEnabled = false;
                    typeof(FairyPlayer).GetProperty("LinkCableInteractionPressConsumed", All).SetValue(owner, false);
                    owner.Player.TileInteractionsCheck(28, 29);
                    Console.WriteLine($"Candle native toggle: type={type}, icon={owner.Player.cursorItemIconEnabled}, frameX={candle.TileFrameX}, expected={expectedFrame}, visuals={visuals}");
                    Check(owner.Player.cursorItemIconEnabled && candle.TileFrameX == expectedFrame,
                        $"candle {type} shows its native icon and toggles its light");
                    Check(visuals == previousVisuals + 1, "each candle toggle emits exactly one feedback effect");
                }
            }
        }
        finally
        {
            system.Unload(); HookEndpointManager.Remove(spawn, record);
            GameMain.mouseRight = false; saria.Projectile.active = false;
        }
        Console.WriteLine("PASS: native automatic and right-click doors, hover icon, obstruction, single-press consumption and feedback.");
    }

    private static void CheckWorldInteractionRestrictions()
    {
        ResetTiles();
        foreach (ushort type in new ushort[] { TileID.Chairs, TileID.Beds, TileID.Benches, TileID.Toilets,
            TileID.PicnicTable, TileID.TeleportationPylon, TileID.CrystalBall, TileID.SharpeningStation,
            TileID.BewitchingTable, TileID.AmmoBox, TileID.SliceOfCake, TileID.FoodPlatter, TileID.Dressers })
        {
            Tile(28, 29, type);
            Check(!(bool)typeof(SariaLinkCableInteractions).GetMethod("IsWorldInteraction", All).Invoke(null, new object[] { GameMain.tile[28, 29] }),
                $"player-altering tile {type} is excluded from Saria interaction");
        }
        foreach (ushort type in new ushort[] { TileID.Lever, TileID.Switches, TileID.Timers, TileID.MusicBoxes,
            TileID.ElderCrystalStand, TileID.Campfire, TileID.TallGateClosed, TileID.TrapdoorClosed,
            TileID.Candles, TileID.WaterCandle, TileID.PeaceCandle, TileID.PlatinumCandle, TileID.Torches })
        {
            Tile(28, 29, type);
            Check((bool)typeof(SariaLinkCableInteractions).GetMethod("IsWorldInteraction", All).Invoke(null, new object[] { GameMain.tile[28, 29] }),
                $"world tile {type} remains eligible for its native icon and right-click action");
        }
        Console.WriteLine("PASS: native interaction eligibility includes candles and excludes player-specific furniture, buffs, appearance, food and teleport actions.");
    }

    private static void CheckInteractionFeedback()
    {
        var saria = NewSaria();
        var visual = new PsychicInteractionProjectile();
        var projectile = new Projectile { width = 2, height = 2 };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(visual, projectile);
        Vector2 cursor = new Vector2(900, 700);
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> recordSpawn =
            (source, position, velocity, type, damage, knockback, owner, ai0, ai1) =>
            { projectile.Center = position; projectile.ai[0] = ai0; projectile.ai[1] = ai1; return 0; };
        MethodInfo dust = typeof(Dust).GetMethod("NewDustPerfect", All);
        var positions = new System.Collections.Generic.List<Vector2>();
        Func<Vector2, int, Vector2?, int, Color, float, Dust> recordDust = (position, type, velocity, alpha, color, scale) =>
        { positions.Add(position); return new Dust(); };
        MethodInfo sound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        int soundCount = 0;
        VisualSound recordSound = (in SoundStyle style, Vector2? position) =>
        { Check(position == cursor, "interaction magic sound is located only at the object"); soundCount++; return default; };
        HookEndpointManager.Add(spawn, recordSpawn);
        HookEndpointManager.Add(dust, recordDust);
        HookEndpointManager.Add(sound, recordSound);
        try
        {
            foreach (int facing in new[] { -1, 1 })
            {
                saria.Projectile.spriteDirection = facing;
                typeof(PsychicInteractionProjectile).GetMethod("Spawn", All).Invoke(null, new object[] { saria.Projectile, cursor });
                Check(projectile.Center == saria.Projectile.Center + new Vector2(facing > 0 ? 3 : -12, -10),
                    "head ring uses the exact normal sneeze position in both directions");
            }
            GameMain.dedServ = false;
            visual.AI();
            visual.AI();
            Check(soundCount == 1 && positions.Count == 32, "one interaction emits 16 head-ring particles, 16 cursor particles and one sound");
            Check(!positions.Contains(projectile.Center), "no particle burst is emitted from the middle of the head ring");
        }
        finally
        {
            GameMain.dedServ = true;
            HookEndpointManager.Remove(spawn, recordSpawn);
            HookEndpointManager.Remove(dust, recordDust);
            HookEndpointManager.Remove(sound, recordSound);
        }
        Console.WriteLine("PASS: exact sneeze-centered ring, no center burst, cursor burst and one magic sound.");
    }

    private static void CheckControlsAndOrders()
    {
        Tick(100);
        FairyPlayer owner = NewOwner();
        Saria saria = NewSaria();
        owner.LinkCableTarget = new Vector2(200, 300);
        saria._followMarkedPosition = owner.LinkCableTarget;
        Get<System.Collections.Generic.List<Vector2>>(saria, "_followPath").Add(owner.LinkCableTarget);
        Set(saria, "_pathTeleportTimer", 50);
        Set(saria, "_inWallTeleportTimer", 50);
        Set(saria, "_linkCableFollow", true);
        Capture(owner, right: true, jump: true);
        Check(!owner.Player.controlRight && !owner.Player.controlJump, "player movement/jump are consumed before native sync");
        Check((Vector2)typeof(FairyPlayer).GetProperty("LinkCableMovementInput", All).GetValue(owner) == new Vector2(1, 0)
            && (bool)typeof(FairyPlayer).GetProperty("LinkCableJumpHeld", All).GetValue(owner), "mapped direction and Space reach Saria separately");
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(Get<bool>(saria, "_linkCableManual") && !Get<bool>(saria, "_linkCableFollow"), "manual takes over path");
        Check(owner.LinkCableTarget == Vector2.Zero && saria._followMarkedPosition == Vector2.Zero
            && Get<System.Collections.Generic.List<Vector2>>(saria, "_followPath").Count == 0
            && Get<int>(saria, "_pathTeleportTimer") == 0 && Get<int>(saria, "_inWallTeleportTimer") == 0,
            "destination, route and pending teleport are canceled");
        Capture(owner);
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(Get<bool>(saria, "_linkCableManual"), "key release retains manual hover");
        ResetTiles();
        saria.Projectile.velocity = new Vector2(2, -2);
        for (uint tick = 100; tick < 130; tick++)
        {
            Tick(tick); Capture(owner);
            Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
        }
        Check(saria.Projectile.velocity == Vector2.Zero, "integrated manual release settles at rest");
        Vector2 restingPosition = saria.Projectile.position;
        Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
        Check(saria.Projectile.position == restingPosition, "manual idle remains suspended away from player");
        Capture(owner, right: true);
        Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, false);
        Check(saria.Projectile.position == restingPosition, "server/observer cannot integrate owner's inputs");
        saria.Eating = 3;
        Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
        Check(saria.Projectile.position == restingPosition && saria.Projectile.velocity == Vector2.Zero, "existing eating movement lock retained");
        saria.Eating = 0;
        Capture(owner);
        owner.LinkCableTarget = new Vector2(300, 400);
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(!Get<bool>(saria, "_linkCableManual") && saria.Projectile.netUpdate, "existing marker resumes automatic path mode and syncs transition");
        owner.Player.inventory[0].type = ItemID.DirtBlock;
        Capture(owner, left: true);
        Check(owner.Player.controlLeft, "another item restores player controls");
        Call(saria, "UpdateLinkCableManualControl", owner, true);
        Check(!Get<bool>(saria, "_linkCableManual"), "another item leaves manual mode");
        owner.Player.inventory[0].type = ItemID.Wood;
        owner.LinkCable = false;
        Capture(owner, down: true);
        Check(owner.Player.controlDown, "cable off preserves player input");
        owner.LinkCable = true;
        GameMain.drawingPlayerChat = true;
        Capture(owner, right: true);
        Check(!(bool)typeof(FairyPlayer).GetProperty("LinkCableMovementInputActive", All).GetValue(owner), "typing does not steer Saria");
        GameMain.drawingPlayerChat = false;
        Capture(owner, up: true);
        Tick(130);
        Check((Vector2)typeof(FairyPlayer).GetProperty("LinkCableMovementInput", All).GetValue(owner) == -Vector2.UnitY,
            "input survives the player-to-projectile update boundary");
        Tick(131);
        Check((Vector2)typeof(FairyPlayer).GetProperty("LinkCableMovementInput", All).GetValue(owner) == Vector2.Zero, "stale input cannot survive a skipped player update");
    }

    private static void CheckPlayerProjectileInputHandoff()
    {
        ResetTiles();
        foreach (int netMode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient })
        foreach (int key in new[] { 0, 1, 2, 3, 4 })
        {
            GameMain.netMode = netMode;
            FairyPlayer owner = NewOwner();
            Saria saria = NewSaria();
            owner.LinkCableTarget = new Vector2(200, 300);
            Set(saria, "_linkCableFollow", true);
            Vector2 direction = key == 0 ? -Vector2.UnitX : key == 1 ? Vector2.UnitX
                : key == 3 ? Vector2.UnitY : -Vector2.UnitY;
            for (uint tick = 200; tick < 220; tick++)
            {
                Tick(tick);
                Capture(owner, left: key == 0, right: key == 1, up: key == 2,
                    down: key == 3, jump: key == 4);
                Check(!owner.Player.controlLeft && !owner.Player.controlRight && !owner.Player.controlUp
                    && !owner.Player.controlDown && !owner.Player.controlJump,
                    "native player movement controls are suppressed");
                // Installed Main.DoUpdateInWorld increments _gameUpdateCount
                // after PostUpdatePlayers and before updating projectiles.
                Tick(tick + 1);
                Vector2 before = saria.Projectile.position;
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                if (tick == 200)
                    Console.WriteLine($"Input handoff: netMode={netMode}, key={key}, captureTick={tick}, projectileTick={GameMain.GameUpdateCount}, delta={saria.Projectile.position - before}");
                Check(Get<bool>(saria, "_linkCableManual") && owner.LinkCableTarget == Vector2.Zero,
                    "keyboard input cancels the route across the native update boundary");
                Check(Vector2.Dot(saria.Projectile.position - before, direction) > 0f,
                    $"key {key} actually moves Saria after the native update counter advances");
            }
            // Upward flight now reaches 6 px/tick in this fixture. Allow its
            // owner-derived 0.2 px/tick braking enough time to settle.
            for (uint tick = 220; tick < 260; tick++)
            {
                Tick(tick);
                Capture(owner);
                Tick(tick + 1);
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
            }
            Console.WriteLine($"Released input: netMode={netMode}, key={key}, velocity={saria.Projectile.velocity}, marker={owner.LinkCableTarget}");
            Check((key == 4 ? saria.Projectile.velocity.Y > 0f : saria.Projectile.velocity == Vector2.Zero)
                && owner.LinkCableTarget == Vector2.Zero,
                "released Space falls while released flight controls hover, without reviving the route");
        }
        GameMain.netMode = NetmodeID.SinglePlayer;
        FairyPlayer wrappingOwner = NewOwner();
        Tick(uint.MaxValue);
        Capture(wrappingOwner, right: true);
        Tick(0);
        Check((Vector2)typeof(FairyPlayer).GetProperty("LinkCableMovementInput", All).GetValue(wrappingOwner) == Vector2.UnitX,
            "the native uint counter rollover preserves the handoff");
        Tick(1);
        Check((Vector2)typeof(FairyPlayer).GetProperty("LinkCableMovementInput", All).GetValue(wrappingOwner) == Vector2.Zero,
            "a skipped capture still expires across counter rollover");
        Console.WriteLine("PASS: all five controls cross the native player/projectile timing boundary, cancel routes and release to hover.");
    }

    private static byte[] Send(Saria source)
    {
        using var stream = new MemoryStream();
        using var writer = new CountingWriter(stream);
        source.SendExtraAI(writer);
        lastSerializedFieldCount = writer.Fields;
        return stream.ToArray();
    }
    private static void Receive(Saria target, byte[] data, Vector2 position, Vector2 velocity)
    {
        target.Projectile.position = position;
        target.Projectile.velocity = velocity;
        using var stream = new MemoryStream(data);
        using var reader = new BinaryReader(stream);
        target.ReceiveExtraAI(reader);
        Check(stream.Position == stream.Length, "entire ExtraAI payload consumed in order");
    }
    private static void CheckEatingCounterSteps()
    {
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        int step2 = (int)SariaMod.Netcode.SariaSoundSync.SariaSoundId.Step2;
        uint clock = 500000;

        // Control: in idle the frame-18 heal still fires with the owner below 75% life.
        FairyPlayer idleOwner = NewOwner();
        idleOwner.Player.statLifeMax2 = 400; idleOwner.Player.statLife = 100;
        Saria idle = NewSaria();
        idle.Projectile.frame = 17; idle.Projectile.frameCounter = 28; idle.Projectile.velocity = Vector2.Zero;
        bool idleHealed = false;
        try { AdvanceJumpPeakAnimationFixture(idle); }
        catch (InvalidOperationException) { idleHealed = true; }
        Check(idleHealed && idle.Projectile.frame == 18, "idle still reaches frame 18 and its heal with low owner life");

        // Every starting frameCounter phase: rate, body loop, F24 Step2, F26 fog, F38 end, no heal while eating.
        for (int phase = 0; phase <= 28; phase += 2)
        {
            FairyPlayer owner = NewOwner();
            owner.Player.statLifeMax2 = 400; owner.Player.statLife = 100;
            Saria saria = NewSaria();
            saria.Eating = 3; saria.EatingFrame = 1;
            saria.Projectile.frame = 0; saria.Projectile.frameCounter = phase; saria.Projectile.velocity = Vector2.Zero;
            int[] soundTicks = Get<int[]>(saria, "_lastSoundTick");
            int firstStep = (30 - phase) / 2;
            int steps = 0, step2Plays = 0, fogTicks = 0, step2Expected = -1;
            int lastStep2 = soundTicks[step2];
            for (int tick = 1; tick <= 15 * 40 && saria.EatingFrame < 38; tick++)
            {
                Tick(++clock);
                Check(Get<bool>(saria, "IsEatingFogFrame") == (saria.EatingFrame == 26)
                    && !Get<bool>(saria, "IsEatingEndFrame"), "fog check matches F26 only and the end check stays off before F38");
                if (Get<bool>(saria, "IsEatingFogFrame")) fogTicks++;
                int before = saria.EatingFrame;
                AdvanceJumpPeakAnimationFixture(saria);
                Check(saria.Projectile.frame < 4 && saria.Projectile.frame == (saria.EatingFrame - 1) % 4,
                    "eating body frame stays under 4 and follows the Bob row");
                if (saria.EatingFrame != before)
                {
                    steps++;
                    Check(saria.EatingFrame == before + 1 && tick == firstStep + (steps - 1) * 15,
                        $"eating counter steps at the old rate from phase {phase}");
                    if (saria.EatingFrame == 24) step2Expected = (int)clock;
                }
                if (soundTicks[step2] != lastStep2) { step2Plays++; lastStep2 = soundTicks[step2]; }
            }
            Check(saria.EatingFrame == 38 && steps == 37, "eating counter runs F1 to F38");
            Check(step2Plays == 1 && soundTicks[step2] == step2Expected, $"Step2 plays once, on the tick the counter reaches F24 (phase {phase})");
            Check(fogTicks == 15, "the fog check covers the 15 ticks of F26");
            Check(Get<bool>(saria, "IsEatingEndFrame"), "the end check is on at F38");
            for (int tick = 0; tick < 30; tick++) { Tick(++clock); AdvanceJumpPeakAnimationFixture(saria); }
            Check(saria.EatingFrame == 38 && saria.Projectile.frame == 1, "the frame step holds F38 until the owner end check");
            saria.Eating = 5;
            Check(!Get<bool>(saria, "IsEatingEndFrame") && !Get<bool>(saria, "IsEatingFogFrame"), "fog and end checks only apply to Eating 3 and 4");
        }
        Console.WriteLine("PASS: eating counter phases, rate, body loop, F24 Step2, F26 fog, F38 end and no heal while eating.");
    }

    private static void CheckNetworkRoundTrips()
    {
        Saria owner = NewSaria();
        // A counter step must reach the snapshot through the owner's real change check.
        RunOwnerSyncChangeCheckFixture(owner);
        owner.Projectile.netUpdate = false;
        owner.EatingFrame = 26;
        RunOwnerSyncChangeCheckFixture(owner);
        Check(Get<int>(owner, "eatingFrameToSync") == 26 && owner.Projectile.netUpdate
            && owner.frameToSync == owner.Projectile.frame, "owner change check snapshots a counter step with its body frame and sends it");
        owner.Projectile.netUpdate = false;
        RunOwnerSyncChangeCheckFixture(owner);
        Check(!owner.Projectile.netUpdate, "an unchanged counter sends nothing");
        owner.Transform = 4; owner.Eating = 0; owner.AttackSequenceId = 123;
        owner.LegsIsProper = true; owner.FlashCooldownTimer = 321;
        Set(owner, "summonWeakened", true);
        owner.Projectile.minionSlots = 2f;
        Set(owner, "_linkCableManual", true);
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 0;
        byte[] packet = Send(owner);
        Console.WriteLine($"Serialization fixture: bytes={packet.Length}, fields={lastSerializedFieldCount}, profilerBytes={NetworkProfiler.SariaExtraAIPayloadBytes}, profilerFields={NetworkProfiler.SariaExtraAISyncedVarCount}");
        Check(packet.Length == NetworkProfiler.SariaExtraAIPayloadBytes,
            $"network profiler matches actual fixed payload: actual={packet.Length}, reported={NetworkProfiler.SariaExtraAIPayloadBytes}");
        Check(lastSerializedFieldCount == NetworkProfiler.SariaExtraAISyncedVarCount,
            "network profiler matches actual fixed field count");
        Saria server = NewSaria();
        GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
        Receive(server, packet, new Vector2(500, 500), new Vector2(6, -2));
        Check(Get<bool>(server, "_linkCableManual") && !server.ShouldUpdatePosition(), "server holds authoritative manual positions without second integration");
        byte[] relay = Send(server);
        Saria observer = NewSaria();
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
        Tick(200);
        Receive(observer, relay, new Vector2(500, 500), new Vector2(6, -2));
        Check(observer.Transform == 4 && observer.AttackSequenceId == 123 && observer.LegsIsProper
            && observer.FlashCooldownTimer == 321, "existing synced form/attack/animation fields survive relay");
        Check(server.EatingFrame == 26 && observer.EatingFrame == 26, "eating counter survives owner/server/observer relay");
        // Echo guard: the relay coming back to the owning client cannot rewind its counter.
        Saria echoOwner = NewSaria();
        echoOwner.EatingFrame = 30;
        GameMain.myPlayer = 0;
        Receive(echoOwner, relay, new Vector2(500, 500), Vector2.Zero);
        Check(echoOwner.EatingFrame == 30, "echoed packet does not rewind the owner's eating counter");
        // Clamp: an out-of-range counter byte reads as F38.
        byte[] clamped = (byte[])relay.Clone();
        int counterByte = clamped.Length - 4; // eating byte, then the IsTestSaria flag, the electric charge and the free roam byte
        Check(clamped[counterByte] == 26, "eating counter byte sits before the test state, the charge and free roam");
        clamped[counterByte] = 200;
        Saria clampObserver = NewSaria();
        GameMain.myPlayer = 1;
        Receive(clampObserver, clamped, new Vector2(500, 500), Vector2.Zero);
        Check(clampObserver.EatingFrame == 38, "out-of-range eating counter is clamped to F38");
        Check(observer.IsSummonWeakened && observer.Projectile.minionSlots == 2f,
            "owner capacity state and reserved slots survive server/observer relay");
        Check(Get<bool>(observer, "_linkCableManual") && !observer.ShouldUpdatePosition(), "late observer selects manual interpolation from packet alone");
        Call(observer, "UpdateRemoteFollowSimulation");
        Tick(210);
        Receive(observer, relay, new Vector2(560, 480), new Vector2(6, -2));
        Call(observer, "UpdateRemoteFollowSimulation");
        Near(observer.Projectile.position.X, 530, "manual mode uses existing five-tick snapshot interpolation");
        Vector2 rendered = observer.Projectile.position;
        observer.Projectile.position += new Vector2(999);
        Call(observer, "FinalizeRemoteFollowSimulation");
        Check(observer.Projectile.position == rendered, "remote local AI cannot move the reconciled snapshot");
        Set(owner, "_linkCableManual", false);
        Set(owner, "_linkCableFollow", true);
        Get<System.Collections.Generic.List<Vector2>>(owner, "_followPath").AddRange(
            new[] { new Vector2(576, 472), new Vector2(592, 472), new Vector2(608, 472) });
        GameMain.myPlayer = 0; packet = Send(owner); GameMain.myPlayer = 1;
        Check(packet.Length == NetworkProfiler.SariaExtraAIPayloadBytes + 12,
            "variable path nodes retain four bytes each before the appended mode flag");
        Receive(observer, packet, new Vector2(570, 480), new Vector2(2, 0));
        Check(!Get<bool>(observer, "_linkCableManual") && !observer.ShouldUpdatePosition()
            && Get<System.Collections.Generic.List<Vector2>>(observer, "_followPath").Count == 3,
            "path mode retains its variable path and existing interpolation");
        Set(owner, "_linkCableFollow", false);
        GameMain.myPlayer = 0; packet = Send(owner); GameMain.myPlayer = 1;
        Receive(observer, packet, new Vector2(570, 480), Vector2.Zero);
        Call(observer, "UpdateRemoteFollowSimulation");
        Check(observer.ShouldUpdatePosition() && !Get<bool>(observer, "_remoteSimulationActive"), "leaving control restores normal following and native position integration");
        Console.WriteLine("PASS: owner/server/observer ExtraAI relay, late join and remote mode transitions.");
    }
}
