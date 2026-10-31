using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static void CheckMeteorShower(RovaBeam beam, FairyPlayer fairy,
        List<(int type, int damage, float marker, Vector2 position, float kind)> spawned,
        List<Vector2> velocities)
    {
        var update = typeof(RovaBeam).GetMethod("UpdateMeteorShower", All);
        var reset = typeof(RovaBeam).GetMethod("ResetMeteorShower", All);
        var owner = GameMain.player[0];
        int age = 1000;
        void Tick(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                Set(beam, "BeamActiveTimer", ++age);
                update.Invoke(beam, new object[] { owner });
            }
        }
        void Reset(bool surface = false)
        {
            reset.Invoke(beam, null);
            Set(beam, "BeamEnding", false);
            Set(beam, "BeamTravelLength", 2000f);
            beam.Projectile.Center = new Vector2(1800, 3000);
            Set(beam, "SurfaceContactReached", surface);
            Set(beam, "SurfaceContactIsLiquid", false);
            Set(beam, "SurfaceNormal", Vector2.UnitY);
            beam.Projectile.rotation = -MathHelper.PiOver2;
            fairy.SariaUpgrade10 = true;
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        }
        RovaEmber Ember(Vector2? launch = null)
        {
            var value = new RovaEmber();
            var projectile = new Projectile { owner = 0, active = true, type = 0 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(value, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, value);
            value.SetDefaults(); projectile.ai[1] = -3f;
            projectile.Center = beam.Projectile.Center; projectile.velocity = launch ?? new Vector2(-3.2f,-2f);
            value.OnSpawn(new EntitySource_Parent(beam.Projectile));
            return value;
        }
        bool Meteor(RovaEmber ember) => (bool)typeof(RovaEmber).GetProperty("IsMeteorShowerEmber", All).GetValue(ember);
        var warning = typeof(RovaBeam).GetMethod("MeteorWarningIntensity", All);
        float Heat(Vector2 observer) => (float)warning.Invoke(beam, new object[] { observer });
        foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient })
        {
            Reset(); GameMain.netMode = mode; GameMain.myPlayer = mode == NetmodeID.SinglePlayer ? 0 : 1;
            Vector2 left = beam.Projectile.Center + new Vector2(-600, 200);
            Vector2 right = beam.Projectile.Center + new Vector2(600, 200);
            Tick(59);
            Check(Heat(left) == 0 && Heat(right) == 0, "meteor warning stays off during the first fifty-nine ticks, including remote clients");
            Tick();
            Check(Heat(left) > 0 && Heat(left) == Heat(right), "the full-second warning covers both sides for every observing player");
            Check(Heat(beam.Projectile.Center + new Vector2(950,0)) == 0
                && Heat(beam.Projectile.Center + new Vector2(0,1100)) == 0, "warning is limited to the local meteor area");
            beam.Projectile.rotation += MathHelper.ToRadians(11f); Tick();
            Check(Heat(left) == 0, "leaving the upward cone immediately stops adding warning heat");
            beam.Projectile.rotation = -MathHelper.PiOver2; Tick(59);
            Check(Heat(left) == 0, "a new upward pass must earn its own continuous second");
            Tick(); Set(beam, "BeamEnding", true);
            Check(Heat(left) == 0, "ending the beam stops the warning contribution");
        }
        Reset(); int start = spawned.Count;
        Tick(29);
        Check(spawned.Count == start, "upward aim must settle for half a second before the meteor shower begins");
        Tick();
        Check(spawned.Count == start + 2 && velocities[start].X < -3 && velocities[start + 1].X > 3
            && spawned.Skip(start).All(p => p.type == 805 && p.damage == beam.Projectile.damage / 4
                && p.marker == 0 && p.kind == -3 && Vector2.Distance(p.position, beam.Projectile.Center) < 0.01f),
            "open-air shower launches enhanced meteors from the core with their own damage");
        update.Invoke(beam, new object[] { owner });
        Check(spawned.Count == start + 2, "a repeated beam timer sample cannot duplicate a meteor pair");
        Tick(29); Check(spawned.Count == start + 2, "open-air shower waits thirty ticks between pairs");
        Tick(); Check(spawned.Count == start + 4, "open-air shower emits the next pair without a surface or an impact pulse");
        Tick(180);
        var launchSamples = velocities.Skip(start).Take(14).ToArray();
        Check(launchSamples.Length == 14 && launchSamples.Where((v, i) => i % 2 == 0).All(v => v.X < 0)
            && launchSamples.Where((v, i) => i % 2 == 1).All(v => v.X > 0)
            && launchSamples.Max(v => Math.Abs(v.X)) > 9,
            "successive pairs cover several distances on both sides instead of one narrow rain column");
        Reset(true); start = spawned.Count; Tick(90);
        Check(spawned.Count == start && Heat(beam.Projectile.Center + new Vector2(-600, 200)) == 0,
            "a beam stopped by a ceiling or liquid cannot start a meteor shower or its warning");
        Reset(); start = spawned.Count; beam.Projectile.rotation = 0; Tick(90);
        Check(spawned.Count == start, "sideways aim does not start an area meteor shower");
        foreach (float degrees in new[] { -10.1f, 10.1f, -9.9f, 9.9f })
        {
            Reset(); int before = spawned.Count;
            beam.Projectile.rotation += MathHelper.ToRadians(degrees); Tick(30);
            Check(spawned.Count == before + (Math.Abs(degrees) < 10f ? 2 : 0),
                "meteor activation respects the ten-degree limit at " + degrees + " degrees");
        }
        start = spawned.Count;
        Reset(); fairy.SariaUpgrade10 = false; Tick(90);
        Check(spawned.Count == start, "meteor shower uses the existing first eruption upgrade gate");
        Reset(); Set(beam, "BeamTravelLength", 100f); Tick(90);
        Check(spawned.Count == start, "a beam too short to clear its center cannot emit a shower");
        Reset(); Set(beam, "BeamTravelLength", 1999f); Tick(90);
        Check(spawned.Count == start && Heat(beam.Projectile.Center + new Vector2(-600, 200)) == 0,
            "a beam still extending toward its full reach cannot emit a shower or its warning");
        foreach (int mode in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
        {
            Reset(); GameMain.netMode = mode; GameMain.myPlayer = 1; Tick(90);
        }
        Check(spawned.Count == start, "servers and remote observers never duplicate the owner's meteor spawns");
        Reset(); Set(beam, "BeamEnding", true); Tick(90);
        Check(spawned.Count == start, "the shower stops when the beam fades out");
        Reset();
        var capped = new List<Projectile>();
        for (int i = 100; i < 116; i++)
        {
            var ember = Ember(); GameMain.projectile[i] = ember.Projectile; capped.Add(ember.Projectile);
        }
        Tick(90);
        Check(spawned.Count == start, "sixteen active shower embers cap further paired emissions");
        capped[0].active = capped[1].active = false; Tick(30);
        Check(spawned.Count == start + 2, "two available slots admit a complete left-right pair");
        foreach (var p in capped) p.active = false;
        // Flight checks below use their established 900 pixel tip.
        Set(beam, "BeamTravelLength", 900f);
        var original = Ember();
        Console.WriteLine($"Meteor setup: meteor={Meteor(original)}, marker={original.Projectile.ai[1]}, life={original.Projectile.timeLeft}, aiStyle={original.Projectile.aiStyle}, tiles={original.Projectile.tileCollide}");
        Check(Meteor(original) && original.Projectile.ai[1] == 0 && original.Projectile.timeLeft == 960
            && original.Projectile.aiStyle == -1 && original.Projectile.tileCollide,
            "meteor metadata selects guided flight with eight seconds of life and continuous tile collision");
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) original.SendExtraAI(writer);
        stream.Position = 0; var replica = Ember();
        using (var reader = new BinaryReader(stream)) replica.ReceiveExtraAI(reader);
        Check(Meteor(replica) && Convert.ToInt32(typeof(RovaEmber).GetProperty("SourceKind", All).GetValue(replica)) == 0,
            "meteor status survives network sync without entering heated-tile ember counts");

        var flight = typeof(RovaEmber).GetMethod("UpdateMeteorFlight", All);
        var appearance = typeof(RovaEmber).GetMethod("UpdateBeamFireball", All);
        void Step(RovaEmber ember)
        {
            flight.Invoke(ember,null); appearance.Invoke(ember,null);
            ember.Projectile.position += ember.Projectile.velocity;
        }
        bool Riding(RovaEmber ember) => Field<bool>(ember,"ridingBeam");
        var guided = Ember(); Vector2 launchCenter = guided.Projectile.Center;
        Step(guided);
        Check(Riding(guided) && guided.Projectile.Center.Y < launchCenter.Y && Math.Abs(guided.Projectile.Center.X-launchCenter.X) < 0.01f,
            "each individual meteor visibly travels upward from the core along the beam");
        beam.Projectile.rotation += MathHelper.ToRadians(8f); Step(guided);
        Vector2 expected = beam.Projectile.Center + beam.Projectile.rotation.ToRotationVector2() * Field<float>(guided,"rideDistance");
        Check(Riding(guided) && Vector2.Distance(guided.Projectile.Center,expected) < 0.01f,
            "a meteor follows the beam while its rotation remains inside the ten-degree window");
        beam.Projectile.rotation = -MathHelper.PiOver2 + MathHelper.ToRadians(10.1f);
        Vector2 beforeRelease = guided.Projectile.Center; Step(guided);
        Check(!Riding(guided) && guided.Projectile.velocity.Y >= 0 && Vector2.Distance(beforeRelease,guided.Projectile.Center) < 30f,
            "moving outside ten degrees releases a traveling meteor into a fall without teleporting it to the tip");
        beam.Projectile.rotation = -MathHelper.PiOver2; Step(guided);
        Check(!Riding(guided), "a released meteor does not reconnect when the beam points upward again");
        var stale = Ember(); Step(stale); beam.Projectile.identity++; Step(stale); beam.Projectile.identity--;
        Check(!Riding(stale) && stale.Projectile.velocity.Y >= 0, "reusing the parent beam slot cannot capture an old meteor");
        var ending = Ember(); Step(ending); Set(beam,"BeamEnding",true); Step(ending); Set(beam,"BeamEnding",false);
        Check(!Riding(ending) && ending.Projectile.velocity.Y >= 0, "a fading beam releases its remaining riders safely");
        var syncOriginal = Ember(); for (int i = 0; i < 8; i++) Step(syncOriginal);
        using (var flightStream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(flightStream,System.Text.Encoding.UTF8,true)) syncOriginal.SendExtraAI(writer);
            flightStream.Position = 0; var syncReplica = Ember();
            using (var reader = new BinaryReader(flightStream)) syncReplica.ReceiveExtraAI(reader);
            syncReplica.Projectile.position = syncOriginal.Projectile.position;
            syncReplica.Projectile.velocity = syncOriginal.Projectile.velocity;
            Step(syncReplica); Step(syncOriginal);
            Check(syncReplica.Projectile.Center == syncOriginal.Projectile.Center && syncReplica.Projectile.aiStyle == -1,
                "riding beam identity, progress and speed synchronize for remote clients");
            int originalSlot = beam.Projectile.whoAmI;
            const int remoteSlot = 117;
            Projectile previousRemote = GameMain.projectile[remoteSlot];
            GameMain.projectile[originalSlot] = new Projectile();
            GameMain.projectile[remoteSlot] = beam.Projectile;
            GameMain.myPlayer = 1; GameMain.netMode = NetmodeID.MultiplayerClient;
            Step(syncReplica);
            Check(Riding(syncReplica) && Field<int>(syncReplica,"guidingBeamIndex") == remoteSlot,
                "remote clients locate the correct beam by owner and identity when local projectile slots differ");
            GameMain.projectile[originalSlot] = beam.Projectile;
            GameMain.projectile[remoteSlot] = previousRemote;
            GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
        }
        var arcOriginal = Ember();
        for (int i = 0; i < 600 && !Field<bool>(arcOriginal,"meteorDescentRetimed"); i++) Step(arcOriginal);
        Check(Field<bool>(arcOriginal,"meteorDescentRetimed"), "the network fixture reaches the slower descending phase");
        using (var arcStream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(arcStream,System.Text.Encoding.UTF8,true)) arcOriginal.SendExtraAI(writer);
            arcStream.Position = 0; var arcReplica = Ember();
            using (var reader = new BinaryReader(arcStream)) arcReplica.ReceiveExtraAI(reader);
            arcReplica.Projectile.position = arcOriginal.Projectile.position;
            arcReplica.Projectile.velocity = arcOriginal.Projectile.velocity;
            GameMain.myPlayer = 1; GameMain.netMode = NetmodeID.MultiplayerClient;
            for (int i = 0; i < 30; i++) { Step(arcReplica); Step(arcOriginal); }
            Check(!Riding(arcReplica) && arcReplica.Projectile.Center == arcOriginal.Projectile.Center
                && arcReplica.Projectile.scale == arcOriginal.Projectile.scale,
                "released flight acceleration and visual growth synchronize without rerolling an arc on observers");
            GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
        }
        var distances = new List<float>();
        var returnTimes = new List<int>();
        foreach (Vector2 launch in launchSamples)
        {
            var ember = Ember(launch); var projectile = ember.Projectile;
            int elapsed = 0;
            bool rodeToTip = false; bool stayedInWorld = true;
            bool referenceStarted = false, unchangedAscent = true;
            Projectile reference = null;
            Vector2 referenceAcceleration = Vector2.Zero;
            int oldArrival = -1;
            float maxAscentDifference = 0f;
            for (; elapsed < 960; elapsed++)
            {
                bool wasRiding = Riding(ember); Step(ember);
                if (referenceStarted)
                {
                    reference.velocity += referenceAcceleration;
                    Vector2 next = reference.Center + reference.velocity;
                    next.X = MathHelper.Clamp(next.X, 32f, GameMain.maxTilesX * 16f - 32f);
                    next.Y = Math.Max(32f, next.Y);
                    reference.velocity = next - reference.Center;
                    reference.position += reference.velocity;
                    if (!Field<bool>(ember,"meteorDescentRetimed"))
                    {
                        maxAscentDifference = Math.Max(maxAscentDifference, Vector2.Distance(reference.Center, projectile.Center));
                        unchangedAscent &= reference.Center == projectile.Center;
                    }
                    if (oldArrival < 0 && reference.velocity.Y > 0 && reference.Center.Y >= beam.Projectile.Center.Y)
                        oldArrival = elapsed;
                }
                else if (Field<bool>(ember,"meteorFlightConfigured"))
                {
                    referenceStarted = true;
                    reference = new Projectile { position = projectile.position, velocity = projectile.velocity,
                        width = projectile.width, height = projectile.height };
                    referenceAcceleration = new Vector2(Field<float>(ember,"meteorAccelerationX"), Field<float>(ember,"meteorGravity"));
                }
                if (wasRiding && !Riding(ember)) rodeToTip = Vector2.Distance(projectile.Center,
                    beam.Projectile.Center + beam.Projectile.rotation.ToRotationVector2() * 900f) < 0.01f;
                stayedInWorld &= projectile.position.Y > 0 && projectile.position.X > 0;
                if (!Riding(ember) && projectile.velocity.Y > 0 && projectile.Center.Y >= beam.Projectile.Center.Y) break;
            }
            float distance = projectile.Center.X - beam.Projectile.Center.X; distances.Add(distance); returnTimes.Add(elapsed);
            Console.WriteLine($"Guided meteor: fan={launch}, landingOffset={distance:F1}, seconds={elapsed / 120f:F2}, tipReached={rodeToTip}");
            Check(elapsed < 480 && rodeToTip && stayedInWorld && projectile.scale >= 1.64f
                && Math.Sign(distance) == Math.Sign(launch.X) && Math.Abs(distance-launch.X/0.015f) < 40f,
                "each meteor travels to the tip, enlarges, and returns on its assigned side within four seconds");
            Console.WriteLine($"Rova descent diagnostic: oldArrival={oldArrival}, newArrival={elapsed}, ascentError={maxAscentDifference}, gravity={referenceAcceleration.Y}->{Field<float>(ember,"meteorGravity")}");
            Check(unchangedAscent && oldArrival > 0 && elapsed > oldArrival && elapsed - oldArrival < oldArrival * 0.09f + 2f,
                "Rova retains its exact upward arc and takes only slightly longer on the descending part");
        }
        Check(distances.Min() < -500 && distances.Max() > 500
            && distances.Any(d => d < -150 && d > -270) && distances.Any(d => d > 150 && d < 270),
            "varied meteor arcs cover nearby and distant ground on both sides of the core");
        Check(returnTimes.Max()-returnTimes.Min() > 50, "individual meteor arcs have noticeably different arrival times");
        var swept = Ember(); Step(swept);
        Set(swept,"previousMeteorCenter",new Vector2(1800,1800));
        swept.Projectile.Center = new Vector2(1800,1860);
        Check(swept.Colliding(swept.Projectile.Hitbox,new Rectangle(1795,1825,10,10)) == true
            && swept.Colliding(swept.Projectile.Hitbox,new Rectangle(1795,1910,10,10)) == false,
            "fast meteors hit enemies crossed in their last movement without hitting enemies ahead of them");
        beam.Projectile.Center = new Vector2(1800,200); Set(beam,"BeamTravelLength",900f);
        var space = Ember(); bool insideWorld = true;
        for (int i = 0; i < 160; i++) { Step(space); insideWorld &= space.Projectile.position.Y >= 0; }
        Check(insideWorld && !Riding(space) && space.Projectile.velocity.Y > 0,
            "near-space beam riders release at the world ceiling and return without leaving the world");
        Reset(); Set(beam, "BeamTravelLength", 900f);
        beam.Projectile.Center = new Vector2(800);
    }

    private static void CaptureMeteorFireballs(GraphicsDevice device, SpriteBatch batch)
    {
        using var file = File.OpenRead("Items/Ruby/Flame.png");
        using var texture = Texture2D.FromStream(device,file);
        Terraria.GameContent.TextureAssets.Projectile[803] = Terraria.GameContent.TextureAssets.Projectile[805] = Asset(texture);
        GameMain.projFrames[805] = GameMain.projFrames[803] = 6;
        using var target = new RenderTarget2D(device,1200,320,false,SurfaceFormat.Color,DepthFormat.None);
        device.SetRenderTarget(target); device.Clear(new Color(24,28,35));
        GameMain.screenPosition = Vector2.Zero;
        var population = new List<RovaEmber>();
        for (int i = 0; i < 5; i++)
        {
            var ember = new RovaEmber(); var projectile = new Projectile { owner = 0, active = true, type = 805, identity = i+20 };
            typeof(ModProjectile).GetProperty("Entity",All).SetValue(ember,projectile);
            typeof(Projectile).GetProperty("ModProjectile",All).SetValue(projectile,ember);
            ember.SetDefaults(); projectile.Center = new Vector2(110+i*200,175);
            projectile.velocity = new Vector2(0,i%2 == 0 ? 8 : -8);
            Set(ember,"isBeamEmber",i > 0); Set(ember,"isMeteorShowerEmber",i >= 3);
            Set(ember,"beamVisualGrowth",i > 0 && i%2 == 0 ? 1f : 0f);
            if (i > 0) typeof(RovaEmber).GetMethod("UpdateBeamFireball",All).Invoke(ember,null);
            population.Add(ember);
        }
        typeof(RovaEmber).Assembly.GetType("SariaMod.Items.Ruby.EruptionVisualBudget").GetMethod("ResetFrame",All).Invoke(null,null);
        batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.PointClamp,DepthStencilState.None,RasterizerState.CullNone);
        foreach (var ember in population) { Color light = Color.White; ember.PreDraw(ref light); }
        typeof(RovaEmber).Assembly.GetType("SariaMod.Items.Ruby.RovaBeamSpriteVisual").GetMethod("DrawImpact",All)
            .Invoke(null,new object[] { new Vector2(1110,175), MathHelper.PiOver2, 0.65f, 1f, 30, 1000f, 123 });
        batch.End(); device.SetRenderTarget(null);
        string directory = "Performance/Temporary/Reports/RovaMeteorRefinement"; Directory.CreateDirectory(directory);
        using (var png = File.Create(Path.Combine(directory,"FireballStages.png"))) target.SaveAsPng(png,1200,320);
        var pixels = new Color[1200*320]; target.GetData(pixels);
        int[] bright = Enumerable.Range(0,5).Select(panel => pixels.Where((c,i) => i%1200 >= panel*200 && i%1200 < (panel+1)*200 && c.R > 150).Count()).ToArray();
        Check(bright[0] > 0 && bright.Skip(1).All(count => count > bright[0]*4) && bright[4] > bright[3],
            "existing Flame artwork renders fuller beam fireballs and larger falling meteors while the ordinary ember remains small");
        var sizes = new List<Vector2>();
        foreach (int panel in new[] { 4,5 })
        {
            int[] indices = Enumerable.Range(0,pixels.Length).Where(i => i%1200 >= panel*200
                && i%1200 < (panel+1)*200 && pixels[i].R > 150).ToArray();
            sizes.Add(new Vector2(indices.Max(i => i%1200)-indices.Min(i => i%1200)+1,
                indices.Max(i => i/1200)-indices.Min(i => i/1200)+1));
        }
        Console.WriteLine($"Fireball size comparison: falling meteor={sizes[0]}, impact={sizes[1]}");
        Check(sizes[0].X <= sizes[1].X*1.35f && sizes[0].Y <= sizes[1].Y*1.35f
            && sizes[0].X >= sizes[1].X*0.75f && sizes[0].Y >= sizes[1].Y*0.75f,
            "the complete falling meteor flame cluster is approximately the impact sprite's size");
    }
}
