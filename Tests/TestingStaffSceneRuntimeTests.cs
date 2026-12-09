using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using SariaMod.Items.Ruby;
using SariaMod.Netcode;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static void StaffSceneRules()
    {
        Reset();
        ModProjectile Attach(ModProjectile mod, int type, int slot, int owner, Vector2 center)
        {
            var p = new Projectile { active = true, type = type, whoAmI = slot, identity = slot, owner = owner };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
            mod.SetDefaults(); p.Center = center; GameMain.projectile[slot] = p;
            return mod;
        }
        Register(Attach(new TestingStaffWaterSummon(), 992, 0, 0, Vector2.Zero));
        Register(Attach(new TestingStaffRovaCenter(), 993, 1, 0, Vector2.Zero));
        Register(Attach(new TestingStaffRovaBeam(), 994, 2, 0, Vector2.Zero));
        var eruption = new Explosion2(); typeof(ModProjectile).GetProperty("Entity", All).SetValue(eruption, new Projectile { type = 995 }); Register(eruption);
        Reset(); GameMain.player[0].HeldItem.type = 990;
        var spawnMethod = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        var killMethod = typeof(Projectile).GetMethod("Kill", All, null, Type.EmptyTypes, null);
        int spawnCalls = 0;
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> spawn =
            (source, center, velocity, type, damage, knockback, owner, ai0, ai1) =>
            {
                spawnCalls++;
                int slot = Array.FindIndex(GameMain.projectile, 0, GameMain.maxProjectiles, p => !p.active);
                if (slot < 0) return GameMain.maxProjectiles;
                ModProjectile mod = type == 992 ? new TestingStaffWaterSummon() : type == 993 ? new TestingStaffRovaCenter()
                    : type == 994 ? new TestingStaffRovaBeam() : new PsychicFieldProjectile();
                Attach(mod, type, slot, owner, center);
                mod.Projectile.velocity = velocity; mod.Projectile.ai[0] = ai0; mod.Projectile.ai[1] = ai1;
                if (mod is PsychicFieldProjectile) mod.OnSpawn(source);
                return slot;
            };
        Action<Projectile> kill = p =>
        {
            if (p.ModProjectile is RovaCenter or RovaBeam) { p.ModProjectile.PreKill(0); p.ModProjectile.Kill(0); }
            p.active = false;
        };
        HookEndpointManager.Add(spawnMethod, spawn); HookEndpointManager.Add(killMethod, kill);
        try
        {
            void Spawn(int water, int fields, int rova, uint sequence) => AuthorityCall("IssueScene", World, Session(0), 0,
                sequence, new Vector2(3400), water, fields, rova, 160, (byte)2, 900, 100, (byte)4);
            int Count<T>() => GameMain.projectile.Count(p => p.active && p.ModProjectile is T);
            Spawn(1, 6, 1, 1);
            Check(Count<TestingStaffWaterSummon>() == 1 && Count<TestingStaffRovaCenter>() == 1 && Fields.Count == 6,
                "combined default creates one water, six fields, one Rova");
            Spawn(3, 6, 3, 2);
            Check(Count<TestingStaffWaterSummon>() == 4 && Count<TestingStaffRovaCenter>() == 4 && Fields.Count == 12,
                "triple setup adds three water and Rova while retaining six psychic fields");
            var rovas = GameMain.projectile.Where(p => p.active && p.ModProjectile is TestingStaffRovaCenter).Select(p => (TestingStaffRovaCenter)p.ModProjectile).ToArray();
            Check(rovas.Select(r => r.TestGeneration).Distinct().Count() == 4 && rovas.All(r => r.TestGeneration < 0),
                "same-owner Rova test cores have distinct generations outside normal owner admissions");
            var ordinary = Attach(new RovaCenter(), 996, 899, 0, new Vector2(12000));
            var cycling = rovas[0];
            for (int cycle = 0; cycle < 2; cycle++)
            {
                for (int i = 0; i < 650 && !GameMain.projectile.Any(p => p.active && p.ModProjectile is TestingStaffRovaBeam); i++) cycling.AI();
                var beam = GameMain.projectile.FirstOrDefault(p => p.active && p.ModProjectile is TestingStaffRovaBeam)?.ModProjectile;
                Check(beam != null, "test center repeatedly creates a real beam after normal charge and cooldown");
                var guide = Attach(new ZtargetReal(), 997, 898, 0, cycling.Projectile.Center + new Vector2(100)); Register(guide);
                Call(typeof(RovaBeam), beam, "UpdateAim", GameMain.player[0]);
                Check(Math.Abs((float)typeof(RovaBeam).GetProperty("CurrentAngle", All).GetValue(beam) + MathHelper.PiOver2) < .0001f,
                    "test beam ignores normal guide and stays upward");
                beam.Projectile.Kill(); guide.Projectile.active = false;
                Check(ordinary.Projectile.active && cycling.Projectile.active, "beam retirement preserves test core and ordinary same-owner Rova");
            }
            foreach (var rova in rovas)
            {
                Check(Math.Abs(Get<float>(rova, "CurrentAngleValue") + MathHelper.PiOver2) < .0001f, "each test Rova initially points upward");
                using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
                rova.SendExtraAI(writer); writer.Flush(); stream.Position = 0;
                var remote = (TestingStaffRovaCenter)Attach(new TestingStaffRovaCenter(), 993, 900, 0, rova.Projectile.Center);
                GameMain.netMode = NetmodeID.MultiplayerClient;
                using var reader = new BinaryReader(stream); remote.ReceiveExtraAI(reader); GameMain.netMode = NetmodeID.SinglePlayer;
                Check(remote.TestGeneration == rova.TestGeneration, "late client receives exact independent test generation");
                remote.Projectile.active = false;
            }
            var retirementTarget = rovas[1];
            void RetirePacket(ulong world, int generation)
            {
                using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
                writer.Write(world); writer.Write((byte)0); writer.Write(retirementTarget.Projectile.identity);
                writer.Write(retirementTarget.Projectile.type); writer.Write(generation); writer.Flush(); stream.Position = 0;
                using var reader = new BinaryReader(stream);
                GameMain.netMode = NetmodeID.MultiplayerClient;
                Call(typeof(PsychicFieldNetworking), null, "HandleStaffScenePacket", (byte)20, reader, 255);
                GameMain.netMode = NetmodeID.SinglePlayer;
            }
            RetirePacket(World + 1, retirementTarget.TestGeneration); RetirePacket(World, retirementTarget.TestGeneration - 100);
            Check(retirementTarget.Projectile.active, "stale retirement cannot remove replacement or another world generation");
            RetirePacket(World, retirementTarget.TestGeneration);
            Check(!retirementTarget.Projectile.active && ordinary.Projectile.active, "matching server retirement removes only exact test core");
            Spawn(3, 6, 3, 2);
            Check(Count<TestingStaffWaterSummon>() == 4 && Fields.Count == 12, "replayed combined request is ignored");
            Spawn(-1, 6, 1, 3); Spawn(1, 6, 1000, 3);
            Check(Fields.Count == 12, "invalid individual counts do not spawn or consume request sequence");
            Spawn(0, 0, 1, 3);
            Check(Count<TestingStaffRovaCenter>() == 4 && Fields.Count == 12, "zero individual counts permit Rova-only test");
            int before = Count<TestingStaffRovaCenter>(); GameMain.player[0].HeldItem.type = 0; Spawn(1, 6, 1, 4);
            Check(Count<TestingStaffRovaCenter>() == before, "combined scene requires held testing staff");
            GameMain.player[0].HeldItem.type = 990;
            GameMain.player[1].HeldItem.type = 990; AuthorityCall("CloseScene", World, Session(1), 1, 1u);
            Check(Count<TestingStaffRovaCenter>() == before && Fields.Count == 12, "other owner cannot close test scene");
            AuthorityCall("CloseScene", World, Session(0), 0, 4u);
            Check(Count<TestingStaffRovaCenter>() == 0 && Fields.Count == 0
                && GameMain.projectile.Where(p => p.active && p.ModProjectile is TestingStaffWaterSummon).All(p => Get<bool>(p.ModProjectile, "IsExpiring")),
                "close scene retires owned cores and fields using normal water fade");
            Check(ordinary.Projectile.active, "test scene cleanup leaves ordinary same-owner Rova active");
            Reset(); GameMain.player[0].HeldItem.type = 990;
            for (int i = 0; i < GameMain.maxProjectiles - 2; i++) GameMain.projectile[i] = new Projectile { active = true, whoAmI = i };
            Spawn(1, 6, 1, 1);
            Check(Fields.Count == 2 && Count<TestingStaffRovaCenter>() == 0 && Count<TestingStaffWaterSummon>() == 0,
                "near-full pool admits only fields that fit without taking child slots or dummy sentinel");
            Check(GameMain.projectile.Take(GameMain.maxProjectiles - 2).All(p => p.active), "existing projectiles preserved at capacity");
            int beforeLateGrant = spawnCalls;
            GameMain.netMode = NetmodeID.MultiplayerClient;
            Check(!(bool)AuthorityCall("SpawnLocally", Fields.Values.Cast<object>().First()) && spawnCalls == beforeLateGrant,
                "late test field grant refuses native replacement when the client pool has filled");
            GameMain.netMode = NetmodeID.SinglePlayer;
            Reset(); GameMain.player[0].HeldItem.type = 990;
            Spawn(0, 0, 1, 1);
            var waiting = (TestingStaffRovaCenter)GameMain.projectile.First(p => p.active && p.ModProjectile is TestingStaffRovaCenter).ModProjectile;
            foreach (Projectile p in GameMain.projectile) p.active = true;
            int beforeFullPool = spawnCalls;
            for (int i = 0; i < 650; i++) waiting.AI();
            Check(spawnCalls == beforeFullPool, "charged test Rova waits without invoking native full-pool replacement");
            GameMain.projectile[500].active = false;
            waiting.AI();
            Check(spawnCalls == beforeFullPool + 1 && GameMain.projectile[500].ModProjectile is TestingStaffRovaBeam,
                "waiting test Rova resumes as soon as a real projectile slot opens");
            var fullBeam = (TestingStaffRovaBeam)GameMain.projectile[500].ModProjectile;
            Call(typeof(RovaBeam), fullBeam, "EnsureBeamEndpoint");
            Check(spawnCalls == beforeFullPool + 1, "test endpoint cannot invoke native full-pool replacement");
            Reset();
            Type options = Authority.Assembly.GetType("SariaMod.Items.Strange.TestingStaffSceneOptions", true);
            Call(options, null, "Preset", true); GameMain.dedServ = false;
            // The staff setup lives on the staff in hand.
            var heldStaff = new TestingStaff(); var heldItem = new Item();
            typeof(ModItem).GetProperty("Entity", All).SetValue(heldStaff, heldItem);
            typeof(Item).GetProperty("ModItem", All).SetValue(heldItem, heldStaff);
            GameMain.player[0].inventory[GameMain.player[0].selectedItem] = heldItem;
            heldStaff.SelectedProjectileIndex = 20;
            var request = typeof(PsychicFieldNetworking).GetMethod("RequestStaffScene", All);
            int requested = 0;
            Action<Vector2, int, int, int, int, byte, int, int> capture = (center, water, psychic, rova, spirits, team, spacing, damage) =>
            { Check(water == 3 && psychic == 6 && rova == 3 && spirits == 160, "combined staff shoot dispatches selected triple preset"); requested++; };
            HookEndpointManager.Add(request, capture);
            try
            {
                GameMain.player[0].altFunctionUse = 0;
                bool nativeSpawn = heldStaff.Shoot(GameMain.player[0], null, Vector2.Zero, Vector2.Zero, 0, 0, 0);
                Check(requested == 1 && !nativeSpawn, "combined use sends exactly one scene request with no extra generic projectile");
            }
            finally { HookEndpointManager.Remove(request, capture); TestingStaffUISystem.SelectedProjectileIndex = 19; Call(options, null, "Preset", false); GameMain.dedServ = true; }
        }
        finally { HookEndpointManager.Remove(spawnMethod, spawn); HookEndpointManager.Remove(killMethod, kill); Reset(); }
    }
}
