using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static readonly Type Reserve = typeof(PsychicFieldReserveVisuals);
    private static readonly Action updateReserves = (Action)Reserve.GetMethod("UpdateVisuals", All).CreateDelegate(typeof(Action));
    private static readonly Action drawReserves = (Action)Reserve.GetMethod("DrawVisuals", All).CreateDelegate(typeof(Action));
    private static readonly Action clearReserves = (Action)Reserve.GetMethod("Clear", All).CreateDelegate(typeof(Action));
    private static readonly FieldInfo reserveTick = typeof(GameMain).GetField("_gameUpdateCount", All);
    private static int ReserveCount(string property) => (int)Reserve.GetProperty(property, All).GetValue(null);
    private static Array Spirits => (Array)Reserve.GetField("spirits", All).GetValue(null);
    private static object[] LiveSpirits() => Spirits.Cast<object>().Where(s => Get<bool>(s, "Active")).ToArray();
    private static void AdvanceReserves()
    {
        reserveTick.SetValue(null, ++tick);
        updateReserves();
    }
    private static Asset<Texture2D> ReserveAsset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null, new object[] { "reserve-fixture" }, null);
        foreach (FieldInfo field in typeof(Asset<Texture2D>).GetFields(All).Where(f => !f.IsStatic))
        {
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    private static void ReserveVisualRules()
    {
        const string output = "Performance/Temporary/Reports/PsychicFieldRedesign/ReserveVisuals";
        Directory.CreateDirectory(output);
        string native = Path.Combine(PsychicFieldRuntimeLoader.Install, "Libraries/Native/Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        using var game = new Game();
        using var graphics = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = 1920, PreferredBackBufferHeight = 1080 };
        ((IGraphicsDeviceManager)graphics).CreateDevice();
        GraphicsDevice device = graphics.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var target = new RenderTarget2D(device, 1920, 1080, false, SurfaceFormat.Color, DepthFormat.None);
        using var content = new Microsoft.Xna.Framework.Content.ContentManager(game.Services,
            "C:/Program Files (x86)/Steam/steamapps/common/Terraria/Content");
        TextureAssets.Dust = ReserveAsset(content.Load<Texture2D>("Images/Dust"));
        TextureAssets.MagicPixel = ReserveAsset(content.Load<Texture2D>("Images/MagicPixel"));
        GameMain.spriteBatch = batch;
        GameMain.screenWidth = 1920; GameMain.screenHeight = 1080;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device) { Zoom = new Vector2(.4f) };
        GameMain.screenPosition = new Vector2(2400, 2500);
        GameMain.gameMenu = false; GameMain.dedServ = false;
        GameMain.dust = Enumerable.Range(0, GameMain.maxDust).Select(i => new Dust { dustIndex = i }).ToArray();
        var lighting = typeof(Lighting).GetMethod("AddLight", All, null, new[] { typeof(Vector2), typeof(Vector3) }, null);
        Action<Vector2, Vector3> noLight = (_, _) => { };
        HookEndpointManager.Add(lighting, noLight);
        var trailSystem = new LocatorTrailRenderer(); trailSystem.Load();
        try
        {
            if (Environment.GetEnvironmentVariable("SARIA_UNDERGROUND_TILE_ONLY") == "1")
            {
                TileUndergroundVisualRules(device, target, content); return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_COAT_GPU_ONLY") == "1")
            {
                PsychicCoatGpuRules(device, target, content); return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_TILE_GPU_ONLY") == "1")
            {
                TileMaterialGpuRules(device, target, content); return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_IMPACT_VISUAL_ONLY") == "1")
            {
                TextureAssets.Extra[98] = ReserveAsset(content.Load<Texture2D>("Images/Extra_98"));
                HitVisualRules(device, batch, target); return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_ENEMY_VISUAL_ONLY") == "1")
            {
                EnemyVisualRules(device, batch, content); return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_ART_ONLY") == "1")
            {
                FieldVisualRules(device, batch, target, game.Services); return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_ROUTE_ONLY") == "1")
            {
                CheckReserveRouteTransitions(); return;
            }
            CrossingActorRules();
            SetupReserveScene(70);
            for (int i = 0; i < 180; i++) AdvanceReserves();
            Check(ReserveCount("ActiveCount") == 210, "three owners retain seventy distinct reserve spirits each");
            Check(LiveSpirits().GroupBy(s => Get<int>(s, "Owner")).All(g => g.Count() == 70), "reserve count is not multiplied by linked friends");
            Check(LiveSpirits().GroupBy(s => (Get<int>(s, "Owner"), Get<ulong>(s, "HomeId"))).All(g => g.Count() == 35),
                "seventy reserves split evenly over each owner's two own fields");
            Check(GameMain.projectile.Count(p => p.active) == 6 && GameMain.dust.All(d => !d.active),
                "210 reserve spirits and shared accents allocate no native projectiles or dust");
            Check(Enumerable.Range(0, 3).All(i => GameMain.player[i].Fairy().StoredPower == 70), "visual simulation never changes the actual bank");
            int age = Get<int>(LiveSpirits()[0], "Age"); updateReserves();
            Check(Get<int>(LiveSpirits()[0], "Age") == age, "duplicate update call in one game tick does not advance visuals");

            void Render(bool reserves = true)
            {
                device.SetRenderTarget(target); device.Clear(new Color(18, 23, 34));
                if (reserves) drawReserves();
                device.SetRenderTarget(null);
            }
            void Save(string name)
            { using var file = File.Create(Path.Combine(output, name + ".png")); target.SaveAsPng(file, target.Width, target.Height); }
            Render(); Save("ThreeOwners70");
            device.BlendState = BlendState.Additive; device.DepthStencilState = DepthStencilState.Default;
            device.RasterizerState = RasterizerState.CullClockwise;
            Render();
            Check(device.BlendState == BlendState.Additive && device.DepthStencilState == DepthStencilState.Default
                && device.RasterizerState == RasterizerState.CullClockwise && ReserveCount("AccentCount") > 0,
                "complete reserve draw with active accents restores non-default graphics states");
            Console.WriteLine($"Reserve GPU: backend D3D11, device={device.Adapter.Description},1920x1080,zoom=.4,heads={ReserveCount("DrawnHeads")},samples={ReserveCount("TrailSamples")},batches={ReserveCount("DrawBatches")}");
            Check(ReserveCount("ActiveCount") == 210 && ReserveCount("VisibleCount") == 210
                && ReserveCount("DrawnHeads") > 0 && ReserveCount("DrawnHeads") < 210,
                "all210 spirits remain visible while merged interior heads are concealed");

            var onePixel = new Color[1];
            void Complete() => target.GetData(0, new Rectangle(0, 0, 1, 1), onePixel, 0, 1);
            double[] cpu = new double[180], completed = new double[180], update = new double[180], baseline = new double[180];
            for (int i = 0; i < 1200; i++) { AdvanceReserves(); Render(); Complete(); }
            long bytes = 0;
            long[] updateBytes = new long[cpu.Length], renderBytes = new long[cpu.Length], readBytes = new long[cpu.Length];
            for (int i = 0; i < cpu.Length; i++)
            {
                reserveTick.SetValue(null, ++tick);
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp(); updateReserves(); long drawn = Stopwatch.GetTimestamp();
                long afterUpdate = GC.GetAllocatedBytesForCurrentThread();
                Render(); long submitted = Stopwatch.GetTimestamp(); long afterRender = GC.GetAllocatedBytesForCurrentThread();
                Complete(); long done = Stopwatch.GetTimestamp();
                updateBytes[i] = afterUpdate - allocated; renderBytes[i] = afterRender - afterUpdate;
                readBytes[i] = GC.GetAllocatedBytesForCurrentThread() - afterRender;
                bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                update[i] = (drawn - start) * 1000d / Stopwatch.Frequency;
                cpu[i] = (submitted - drawn) * 1000d / Stopwatch.Frequency;
                completed[i] = (done - drawn) * 1000d / Stopwatch.Frequency;
            }
            for (int i = 0; i < baseline.Length; i++)
            { long start = Stopwatch.GetTimestamp(); Render(false); Complete(); baseline[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency; }
            string Stats(double[] values) { Array.Sort(values); return $"median={values[values.Length / 2]:F3}ms,p95={values[(int)(values.Length * .95)]:F3}ms"; }
            Console.WriteLine($"210 reserve update {Stats(update)}; draw CPU submission {Stats(cpu)}; completed render including readback {Stats(completed)}; clear/readback baseline {Stats(baseline)}; warm allocation={bytes}bytes/180frames");
            if (bytes != 0) for (int i = 0; i < cpu.Length; i++)
                if (updateBytes[i] + renderBytes[i] + readBytes[i] != 0) Console.WriteLine($"Allocation frame{i}:update={updateBytes[i]},render={renderBytes[i]},read={readBytes[i]}");
            Check(bytes == 0, "warmed update and full render allocate zero bytes with fixture tick boxing excluded");

            LocatorPellet[] nativePellets = CaptureNativeReservePellets();
            var parameter = Expression.Parameter(typeof(LocatorPellet));
            var drawFlight = Expression.Lambda<Func<LocatorPellet, bool>>(Expression.Call(
                typeof(LocatorTrailRenderer).GetMethod("TryDrawFlightPellet", All), parameter,
                Expression.Field(parameter, typeof(LocatorPellet).GetField("tailVisuals", All))), parameter).Compile();
            Action accentsDraw = (Action)Reserve.GetMethod("DrawAccents", All).CreateDelegate(typeof(Action));
            void RenderNative(int count, bool includeReserves)
            {
                device.SetRenderTarget(target); device.Clear(new Color(18, 23, 34));
                if (includeReserves) drawReserves();
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                for (int i = 0; i < count; i++)
                    if (!drawFlight(nativePellets[i])) throw new InvalidOperationException("Native combined pellet batch was unavailable");
                batch.End();
                if (!includeReserves) accentsDraw();
                device.SetRenderTarget(null);
            }
            Render(); Save("ReserveAdaptive");
            RenderNative(210, false); Save("OriginalPelletsSamePositions");
            foreach (bool mixed in new[] { false, true })
            {
                int count = mixed ? 135 : 210;
                for (int i = 0; i < 90; i++) { RenderNative(count, mixed); Complete(); }
                for (int i = 0; i < cpu.Length; i++)
                {
                    long start = Stopwatch.GetTimestamp(); RenderNative(count, mixed); long submitted = Stopwatch.GetTimestamp();
                    Complete(); long done = Stopwatch.GetTimestamp();
                    cpu[i] = (submitted - start) * 1000d / Stopwatch.Frequency;
                    completed[i] = (done - start) * 1000d / Stopwatch.Frequency;
                }
                Console.WriteLine($"{(mixed ? "210 reserves plus135 actual pellet renderers (30base+105extras)" : "210 original pellet renderers at same positions with same accents")}:CPU {Stats(cpu)};completed {Stats(completed)}");
            }

            GameMain.player[0].Fairy().StoredPower = 5; AdvanceReserves();
            Check(LiveSpirits().Count(s => Get<int>(s, "Owner") == 0) == 5 && ReserveCount("ActiveCount") == 145,
                "spending removes only that owner's visual units");
            GameMain.player[0].team = 1; Step(); AdvanceReserves();
            Check(LiveSpirits().Where(s => Get<int>(s, "Owner") == 0).All(s => Get<int>(s, "HistoryCount") <= 2),
                "team split clears old paths through incompatible fields");
            foreach (Projectile p in GameMain.projectile) if (p.owner == 0 && p.ModProjectile is PsychicFieldProjectile) p.active = false;
            Step(); AdvanceReserves();
            Check(LiveSpirits().All(s => Get<int>(s, "Owner") != 0) && GameMain.player[0].Fairy().StoredPower == 5,
                "field loss clears reserve carriers without spending bank");
            SetupReserveScene(int.MaxValue); AdvanceReserves();
            Check(ReserveCount("ActiveCount") == 240 && Enumerable.Range(0, 3).All(i => GameMain.player[i].Fairy().StoredPower == int.MaxValue),
                "overflow is represented by bounded samples and never allocates one state per bank value");
            Render();
            for (int owner = 0; owner < 3; owner++) GameMain.player[owner].Fairy().StoredPower = 0;
            AdvanceReserves(); Render();
            Check(new[] { "ActiveCount", "VisibleCount", "DrawnHeads", "TrailSamples", "DrawBatches", "HiddenSegments" }.All(p => ReserveCount(p) == 0),
                "empty reserve display clears all draw gauges");

            CheckReserveReplicaLifetimes();
            CheckReserveRouteTransitions();
            CheckReserveExteriorRoutes();
            CheckReserveLinkedTravel();
            PelletReset(); clearReserves(); GameMain.dedServ = false;
            GameMain.player[0].Fairy().StoredPower = 70;
            var singleField = NewField(0, new Vector2(3300, 3000)); Step();
            for (int i = 0; i < 1800; i++) AdvanceReserves();
            var mature = LiveSpirits();
            var distances = mature.Select(s => Vector2.Distance(Get<Vector2>(s, "Position"), singleField.Projectile.Center)).ToArray();
            Check(distances.Min() >= 672f && distances.Max() <= 756f,
                "mature single-field reserves stay just outside the640-pixel edge without outward drift");
            float smallestExtent = float.MaxValue, largestExtent = 0f;
            float smallestLeaderRadius = float.MaxValue, largestLeaderRadius = 0f;
            for (int frame = 0; frame < 1200; frame++)
            {
                AdvanceReserves();
                if (frame % 30 != 0) continue;
                var moving = LiveSpirits();
                Vector2 leader = Get<Vector2>(moving.First(s => Get<int>(s, "Ordinal") == 0), "Position");
                float leaderRadius = Vector2.Distance(leader, singleField.Projectile.Center);
                smallestLeaderRadius = Math.Min(smallestLeaderRadius, leaderRadius);
                largestLeaderRadius = Math.Max(largestLeaderRadius, leaderRadius);
                Check(moving.All(s => Vector2.Distance(Get<Vector2>(s, "Position"), singleField.Projectile.Center) is >= 672f and <= 756f),
                    "single-field wave stays bounded around the edge throughout the full clump cycle");
                float leaderAngle = (leader - singleField.Projectile.Center).ToRotation();
                float[] separations = moving.Select(s => Math.Abs(MathHelper.WrapAngle(
                    (Get<Vector2>(s, "Position") - singleField.Projectile.Center).ToRotation() - leaderAngle))).ToArray();
                Check(separations.Count(a => a < 1.1f) >= 56,
                    "a mature single-field stream always retains at least80percent in its main clump");
                smallestExtent = Math.Min(smallestExtent, separations.Max()); largestExtent = Math.Max(largestExtent, separations.Max());
            }
            Check(smallestExtent < 1.2f && largestExtent > 2.5f,
                "smaller single-field trails separate and visibly rejoin over a full cycle");
            Check(largestLeaderRadius - smallestLeaderRadius > 25f,
                "single-field stream follows a visibly wavering route instead of a perfect circular arc");
            GameMain.GameViewMatrix.Zoom = new Vector2(.65f);
            GameMain.screenPosition = singleField.Projectile.Center - new Vector2(960, 540);
            Render(); Save("SingleBarrierMature");

            SetupReserveScene(3);
            GameMain.GameViewMatrix.Zoom = Vector2.One;
            for (int i = 0; i < 180; i++) AdvanceReserves();
            GameMain.screenPosition = Get<Vector2>(LiveSpirits()[0], "Position") - new Vector2(960, 540);
            nativePellets = CaptureNativeReservePellets();
            Render(); Save("LowCountReserve");
            var reservePixels = new Color[1920 * 1080]; target.GetData(reservePixels);
            RenderNative(nativePellets.Length, false); Save("LowCountOriginal");
            var originalPixels = new Color[reservePixels.Length]; target.GetData(originalPixels);
            long difference = 0; int occupied = 0;
            for (int i = 0; i < reservePixels.Length; i++)
            {
                Color a = reservePixels[i], b = originalPixels[i];
                if (a != new Color(18, 23, 34) || b != new Color(18, 23, 34)) occupied++;
                difference += Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
            }
            double meanDifference = difference / (double)Math.Max(1, occupied * 3);
            Console.WriteLine($"Low-count normal-zoom native comparison: {occupied} occupied pixels,mean channel difference={meanDifference:F3}/255");
            Check(ReserveCount("DrawnHeads") > 0 && meanDifference < 8,
                "individual reserve heads and trails match original pellet rendering at normal zoom");

            SetupReserveScene(1);
            GameMain.player[1].Fairy().StoredPower = GameMain.player[2].Fairy().StoredPower = 0;
            AdvanceReserves();
            GameMain.screenPosition = Vector2.Zero;
            int liveIndex = Enumerable.Range(0, Spirits.Length).First(i => Get<bool>(Spirits.GetValue(i), "Active"));
            object offscreen = Spirits.GetValue(liveIndex);
            Set(offscreen, "Position", new Vector2(2100, 540));
            Set(offscreen, "HistoryCount", 30); Set(offscreen, "Cursor", 0); Set(offscreen, "Age", 100);
            Spirits.SetValue(offscreen, liveIndex);
            Vector2[] savedHistory = (Vector2[])Reserve.GetField("histories", All).GetValue(null);
            for (int ageIndex = 1; ageIndex <= 30; ageIndex++)
                savedHistory[liveIndex * 30 + (30 - ageIndex) % 30] = new Vector2(2100 - 30 * ageIndex, 540);
            Render();
            Check(ReserveCount("DrawnHeads") == 0 && ReserveCount("VisibleCount") == 1 && ReserveCount("TrailSamples") > 0,
                "offscreen head does not hide the visible part of its trailing stream");

            SetupReserveScene(70);
            GameMain.player[0].team = 6; Step(); AdvanceReserves(); Render();
            Check(ReserveCount("ActiveCount") == 140 && LiveSpirits().All(s => Get<int>(s, "Owner") != 0),
                "invalid owner team cannot index an empty cluster or disturb valid owners");

            PelletReset(); clearReserves(); GameMain.dedServ = false;
            GameMain.player[0].Fairy().StoredPower = 70;
            for (int i = 0; i < 3; i++) NewField(0, new Vector2(3000 + i * 2000, 3000));
            Step(); AdvanceReserves();
            Check(LiveSpirits().GroupBy(s => Get<ulong>(s, "HomeId")).Select(g => g.Count()).OrderBy(n => n)
                .SequenceEqual(new[] { 23, 23, 24 }), "seventy reserves distribute evenly across three separate owned fields");
            clearReserves();
            Check(ReserveCount("ActiveCount") == 0 && ReserveCount("AccentCount") == 0,
                "world reset clears visual states and secondary effects");
            Check((int)Reserve.GetField("lightCount", All).GetValue(null) == 0
                && ((uint[])Reserve.GetField("lightStamps", All).GetValue(null)).All(s => s == 0),
                "world reset clears bounded light scratch state");
            FieldVisualRules(device, batch, target, game.Services);
            HitVisualRules(device, batch, target);
        }
        finally
        {
            trailSystem.Unload(); clearReserves();
            Call(Reserve, null, "DisposeRenderer");
            HookEndpointManager.Remove(lighting, noLight);
            GameMain.dedServ = true;
        }
    }

    private static LocatorPellet[] CaptureNativeReservePellets()
    {
        Vector2[] history = (Vector2[])Reserve.GetField("histories", All).GetValue(null);
        return Spirits.Cast<object>().Select((s, i) => (s, i)).Where(p => Get<bool>(p.s, "Active")).Select(pair =>
        {
            object spirit = pair.s;
            var pellet = new LocatorPellet();
            var p = new Projectile { active = true, type = 992, owner = Get<int>(spirit, "Owner"), whoAmI = pair.i,
                width = 20, height = 20, scale = .5f, oldPos = new Vector2[30], timeLeft = 600 - Get<int>(spirit, "Age") * 2,
                velocity = Get<Vector2>(spirit, "Velocity") };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, pellet);
            p.Center = Get<Vector2>(spirit, "Position");
            int cursor = Get<int>(spirit, "Cursor");
            for (int age = 1; age <= 30; age++) p.oldPos[age - 1] = history[pair.i * 30 + (cursor - age + 30) % 30] - new Vector2(10f);
            Set(Get<object>(pellet, "tailVisuals"), "age", 30);
            return pellet;
        }).ToArray();
    }

    private static void CheckReserveReplicaLifetimes()
    {
        SetupReserveScene(70); AdvanceReserves();
        var linked = new System.Collections.Generic.List<Projectile>();
        Projectile removed = GameMain.projectile.First(p => p.active && p.ModProjectile is PsychicFieldProjectile);
        PsychicFieldSystem.GetLinkedFieldsTouching(removed, linked);
        GameMain.projectile[removed.whoAmI] = new Projectile { whoAmI = removed.whoAmI, active = true, type = 1, owner = 0 };
        AdvanceReserves();
        Check(ReserveCount("ActiveCount") == 210, "reused non-field native slot cannot crash or remain in reserve routes");

        SetupReserveScene(70); GameMain.netMode = NetmodeID.MultiplayerClient;
        ((uint[])Authority.GetField("sessions", All).GetValue(null))[1] = 0;
        AdvanceReserves();
        Check(Session(1) == 0 && LiveSpirits().Count(s => Get<int>(s, "Owner") == 1) == 70,
            "remote reserve owner uses acknowledged field session even without a local session entry");
        GameMain.player[1].Fairy().StoredPower = 17; AdvanceReserves();
        Check(LiveSpirits().Count(s => Get<int>(s, "Owner") == 1) == 17,
            "later remote progression changes the independent owner bank display");
        foreach (Projectile p in GameMain.projectile.Where(p => p.active && p.owner == 1 && p.ModProjectile is PsychicFieldProjectile))
            Set(p.ModProjectile, "OwnerSession", Get<uint>(p.ModProjectile, "OwnerSession") + 20U);
        AdvanceReserves();
        Check(LiveSpirits().Where(s => Get<int>(s, "Owner") == 1).All(s => Get<int>(s, "HistoryCount") == 2),
            "same field IDs in a replacement owner session reset old histories");
        GameMain.netMode = NetmodeID.SinglePlayer;
    }

    private static void CheckReserveLinkedTravel()
    {
        PelletReset(); clearReserves(); GameMain.dedServ = false;
        GameMain.player[0].Fairy().StoredPower = 70;
        var a = NewField(0, new Vector2(3000, 3000));
        var b = NewField(1, new Vector2(4200, 3000));
        var c = NewField(2, new Vector2(5400, 3000));
        Step();
        var visited = new System.Collections.Generic.HashSet<ulong>();
        float widestCohort = 0f, narrowestCohort = float.MaxValue;
        for (int frame = 0; frame < 1800; frame++)
        {
            AdvanceReserves();
            foreach (object spirit in LiveSpirits()) visited.Add(Get<ulong>(spirit, "TargetId"));
            if (frame > 500 && frame % 30 == 0)
            {
                var moving = LiveSpirits();
                Vector2 leader = Get<Vector2>(moving.First(s => Get<int>(s, "Ordinal") == 0), "Position");
                var distances = moving.Select(s => Vector2.Distance(leader, Get<Vector2>(s, "Position"))).ToArray();
                Check(distances.Count(d => d < 580f) >= 56, "linked flow retains its dominant clump while crossing fields");
                widestCohort = Math.Max(widestCohort, distances.Max()); narrowestCohort = Math.Min(narrowestCohort, distances.Max());
            }
        }
        Console.WriteLine($"Shallow linked chain: visited {string.Join(",", visited)}, expected {Get<ulong>(a,"FieldId")},{Get<ulong>(b,"FieldId")},{Get<ulong>(c,"FieldId")}");
        Check(visited.Contains(Get<ulong>(a, "FieldId")) && visited.Contains(Get<ulong>(b, "FieldId")) && visited.Contains(Get<ulong>(c, "FieldId")),
            "actual inertia carries reserves through every shallow-overlap friendly field in a chain");
        Check(widestCohort > 700f && narrowestCohort < 600f, "linked trailing spirits separate and rejoin their own home cohort");
    }

    private static void CheckReserveExteriorRoutes()
    {
        Vector2[][] arrangements =
        {
            new[] { new Vector2(0, 0), new Vector2(1100, 0), new Vector2(2200, 0) },
            new[] { new Vector2(0, 0), new Vector2(1100, 0), new Vector2(2200, 0), new Vector2(0, 1100), new Vector2(0, 2200), new Vector2(2200, 1100) },
            Enumerable.Range(0, 6).Select(i => new Vector2(MathF.Cos(i * MathHelper.TwoPi / 6), MathF.Sin(i * MathHelper.TwoPi / 6)) * 1100).ToArray(),
            Enumerable.Repeat(Vector2.Zero, 6).ToArray(),
            new[] { new Vector2(0, 0), new Vector2(-.005f, 0), new Vector2(0, .005f) }
        };
        for (int shape = 0; shape < arrangements.Length; shape++)
        {
            PelletReset(); clearReserves(); GameMain.dedServ = false;
            for (int owner = 0; owner < 3; owner++) GameMain.player[owner].Fairy().StoredPower = 70;
            Vector2 center = new Vector2(7000, 7000);
            var fields = arrangements[shape].Select((p, i) => NewField(i % 3, center + p)).ToArray();
            Step(); float smallest = float.MaxValue, largest = 0f, biggestStep = 0f;
            Vector2[] prior = new Vector2[210];
            for (int frame = 0; frame < 480; frame++)
            {
                if (frame >= 120)
                {
                    Vector2 move = new Vector2(6, 0); center += move;
                    foreach (var field in fields) field.Projectile.Center += move;
                }
                AdvanceReserves();
                var states = LiveSpirits();
                Check(states.Length == 210, "all three owners retain70 reserve states on exterior route");
                for (int i = 0; i < states.Length; i++)
                {
                    Vector2 position = Get<Vector2>(states[i], "Position");
                    if (frame > 0) biggestStep = Math.Max(biggestStep, Vector2.Distance(prior[i], position));
                    prior[i] = position;
                    float nearest = fields.Min(f => Vector2.Distance(position, f.Projectile.Center));
                    smallest = Math.Min(smallest, nearest); largest = Math.Max(largest, nearest);
                    Check(nearest >= 665f && nearest <= 750f, "reserve head stays outside current union and close to its exposed edge during6px drift");
                    if (shape == 2) Check(Vector2.Distance(position, center) > 1100f, "six-circle hole never captures the outer reserve flow");
                }
            }
            Console.WriteLine($"Exterior route shape{shape}: nearest={smallest:F2}..{largest:F2}, maximum moving head step={biggestStep:F2}px.");
            Check(biggestStep < 125f, "drifting exterior route and followers stay continuous without crossing a chord");
            Check(LiveSpirits().All(s => Get<int>(s, "HistoryCount") == 30), "ordinary drift preserves mature tails and guide lifetime");
        }
    }

    private static void CheckReserveRouteTransitions()
    {
        PelletReset(); clearReserves(); GameMain.dedServ = false;
        GameMain.player[0].Fairy().StoredPower = GameMain.player[1].Fairy().StoredPower = 70;
        GameMain.player[2].Fairy().StoredPower = 0;
        var unrelated = NewField(2, new Vector2(10000, 10000));
        var first = NewField(0, new Vector2(3000, 3000));
        var second = NewField(1, new Vector2(4000, 3000)); Step();
        for (int i = 0; i < 90; i++) AdvanceReserves();
        unrelated.Projectile.active = false; Step(); AdvanceReserves();
        void Outside()
        {
            var states = LiveSpirits(); Check(states.Length == 140, "route transitions preserve both owner quotas");
            Check(states.All(s =>
            {
                Vector2 point = Get<Vector2>(s, "Position");
                float distance = Math.Min(Vector2.Distance(point, first.Projectile.Center), Vector2.Distance(point, second.Projectile.Center));
                return float.IsFinite(distance) && distance >= 665f && distance <= 750f;
            }), "current route component keeps every head finite and outside members");
        }
        Outside(); Check(LiveSpirits().All(s => Get<int>(s, "HistoryCount") == 30), "unrelated retirement shifts cluster scratch without resetting mature cohort");
        tick = 99998; AdvanceReserves();
        Vector2[] beforeWrap = LiveSpirits().Select(s => Get<Vector2>(s, "Position")).ToArray();
        AdvanceReserves();
        Check(LiveSpirits().Select((s, i) => Vector2.Distance(beforeWrap[i], Get<Vector2>(s, "Position"))).All(d => d < 90f),
            "long-session wave remains continuous across100000 updates");
        ulong token = Group(first);
        GameMain.netMode = NetmodeID.MultiplayerClient;
        Call(typeof(PsychicFieldProjectile), second, "InstallLink", 0UL, (byte)0);
        InvalidateClusters(); AdvanceReserves();
        Check(Linked(first) == 1 && Linked(second) == 1 && ReserveCount("ActiveCount") == 140, "partial client group keeps singleton reserve ownership");
        Call(typeof(PsychicFieldProjectile), second, "InstallLink", token, (byte)2);
        InvalidateClusters(); AdvanceReserves(); Outside();
        second.Projectile.Center = new Vector2(8000, 3000);
        for (int i = 0; i < 90; i++) { AdvanceReserves(); Outside(); }
        second.Projectile.Center = new Vector2(4000, 3000);
        for (int i = 0; i < 90; i++) { AdvanceReserves(); Outside(); }
        Check(LiveSpirits().All(s => Get<int>(s, "HistoryCount") == 30), "disconnected drawing components rejoin without unbounded history or stale references");
        second.Projectile.active = false; InvalidateClusters(); AdvanceReserves();
        Check(ReserveCount("ActiveCount") == 70 && LiveSpirits().All(s => Get<int>(s, "Owner") == 0), "retired client member clears only its owner cohort");
        GameMain.netMode = NetmodeID.SinglePlayer;
    }

    private static void SetupReserveScene(int bank)
    {
        PelletReset(); clearReserves(); GameMain.dedServ = false;
        for (int owner = 0; owner < 3; owner++)
        {
            GameMain.player[owner].Fairy().StoredPower = bank;
            NewField(owner, new Vector2(3100 + owner * 200, 2900));
            NewField(owner, new Vector2(3100 + owner * 200, 3300));
        }
        Step();
    }
}
