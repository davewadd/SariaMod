using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.Netcode;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.GameInput;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static void StaffFieldRules(Action<int> inspectScene = null)
    {
        PelletReset(); clearReserves();
        // The staff's selections live on the held item's ModItem, so the held item is the staff.
        var staff = new TestingStaff(); Item held = GameMain.player[0].HeldItem; held.type = 990;
        typeof(ModItem).GetProperty("Entity", All).SetValue(staff, held); typeof(Item).GetProperty("ModItem", All).SetValue(held, staff); Register(staff);
        GameMain.player[0].team = 1; GameMain.player[0].Fairy().StoredPower = 47;
        StaffFieldUiRules();
        var spawnMethod = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        var killMethod = typeof(Projectile).GetMethod("Kill", All, null, Type.EmptyTypes, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> spawn =
            (source, center, velocity, type, damage, knockback, owner, ai0, ai1) =>
            {
                int slot = Array.FindIndex(GameMain.projectile, p => !p.active);
                if (slot < 0 || slot >= GameMain.maxProjectiles) return GameMain.maxProjectiles;
                var field = new PsychicFieldProjectile();
                var p = new Projectile { active = true, owner = owner, identity = slot, whoAmI = slot, type = type };
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(field, p);
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, field);
                field.SetDefaults(); p.Center = center; GameMain.projectile[slot] = p; field.OnSpawn(source); return slot;
            };
        Action<Projectile> kill = p => { p.ModProjectile?.Kill(0); p.active = false; };
        HookEndpointManager.Add(spawnMethod, spawn); HookEndpointManager.Add(killMethod, kill);
        try
        {
            void Spawn(int count = 9, int spirits = 240) => Call(typeof(PsychicFieldNetworking), null, "RequestStaffFields",
                new Vector2(3400, 3400), count, spirits, (byte)2, 900, 100);
            Spawn();
            Check(Fields.Count == 9 && (int)AuthorityCall("CountOwned", 0) == 0
                && (int)Call(typeof(PsychicFieldSystem), null, "CountOwnedFields", 0) == 0,
                "staff creates nine canonical fields without consuming ordinary owner capacity");
            Check(Fields.Values.Cast<object>().Select(g => Get<ushort>(Get<object>(g, "Test"), "Group")).Distinct().Count() == 3,
                "nine fields use three independent visual owners");
            Check(Fields.Values.Cast<object>().All(g => Get<byte>(Get<object>(g, "Test"), "Spirits") == 80), "preset assigns eighty per simulated owner");
            var first = Fields.Values.Cast<object>().Select(g => Get<Projectile>(g, "Field")).ToArray();
            Check(first.All(p => (int)Call(typeof(PsychicFieldSystem), null, "GetFieldTeam", p) == 2), "selected field team is used independently of real owner team");
            var npc = NewNpc(0, first[0].Center, 180);
            Step(); Check(Power(npc, 2) > 0 && Power(npc, 1) == 0, "functional staff fields mark enemies with selected team");
            Check(Fields.Values.Cast<object>().All(g => Get<byte>(Get<object>(g, "Test"), "TileEffects") == 4),
                "staff barriers start with the psychic tiles only");
            ulong sequence = 1;
            AuthorityCall("IssueTest", World, Session(0), 0, (uint)sequence, new Vector2(3400), 100, 9, 240, (byte)2, 900, (byte)4);
            Check(Fields.Count == 9, "replayed staff sequence cannot duplicate nine fields");
            AuthorityCall("IssueTest", World, Session(0), 0, 100u, new Vector2(float.NaN, 3400), 100, 9, 240, (byte)2, 900, (byte)4);
            Check(Fields.Count == 9, "invalid coordinates cannot create fields or consume valid sequence");
            Spawn(); Check(Fields.Count == 18, "second staff use adds another nine rather than replacing first set");
            GameMain.player[1].HeldItem.type = 990;
            AuthorityCall("CloseTest", World, Session(1), 1, 1u, 0);
            Check(Fields.Count == 18, "other owner cannot close caller's test fields");
            foreach (var grant in Fields.Values.Cast<object>()) Call(typeof(PsychicFieldProjectile), Get<Projectile>(grant, "Field").ModProjectile, "InstallVisualAge", (byte)72);
            Call(typeof(PsychicFieldNetworking), null, "RequestCloseStaffFields", 9);
            Check(Fields.Count == 9 && first.All(p => !p.active), "close oldest nine keeps newer nine alive");
            Check(GameMain.player[0].team == 1 && GameMain.player[0].Fairy().StoredPower == 47, "scene never modifies actual team or saved stored power");
            inspectScene?.Invoke(240);
            ulong oldToken = Get<ulong>(Get<object>(Fields.Values.Cast<object>().First(), "Test"), "Token");
            Call(typeof(PsychicFieldNetworking), null, "RequestCloseStaffFields", 0); Spawn();
            Check(Fields.Count == 9 && Fields.Values.Cast<object>().All(g => Get<ulong>(Get<object>(g, "Test"), "Token") != oldToken),
                "immediate group slot reuse carries a new lifetime token");
            inspectScene?.Invoke(240);
            Call(typeof(PsychicFieldNetworking), null, "RequestCloseStaffFields", 0);
            Check(Fields.Count == 0, "close all clears all caller test grants");
            Spawn(21, 512); Check(Fields.Count == 21, "staff accepts more than nine barriers");
            Check(Fields.Values.Cast<object>().GroupBy(g => Get<ushort>(Get<object>(g, "Test"), "Group"))
                .Sum(g => (int)Get<byte>(Get<object>(g.First(), "Test"), "Spirits")) == 512, "large scene distributes full bounded512 spirit budget");
            inspectScene?.Invoke(512);
            Call(typeof(PsychicFieldNetworking), null, "RequestCloseStaffFields", 0);
            for (int slot = 0; slot < GameMain.maxProjectiles - 1; slot++) GameMain.projectile[slot].active = true;
            Spawn();
            Check(Fields.Count == 1 && GameMain.projectile.Take(GameMain.maxProjectiles - 1).All(p => p.active),
                "almost-full native pool uses only its last actual slot and preserves existing projectiles");
            Reset(); GameMain.player[0].HeldItem.type = 990;
            StaffTileEffectRules(Spawn);
            Reset(); GameMain.player[0].HeldItem.type = 990;

            Reset(NetmodeID.Server); GameMain.player[0].HeldItem.type = 990;
            var sendGrant = typeof(PsychicFieldNetworking).GetMethod("SendGrant", All);
            Action<object> noPacket = _ => { };
            HookEndpointManager.Add(sendGrant, noPacket);
            try
            {
                AuthorityCall("IssueTest", World, Session(0), 0, 1u, new Vector2(3400), 100, 9, 240, (byte)3, 900, (byte)4);
                Check(Fields.Count == 9 && Fields.Values.Cast<object>().All(g => Grant.GetField("Field", All).GetValue(g) == null), "server grants stay pending until owner binds native identities");
                object grant = Fields.Values.Cast<object>().First(); ulong id = Get<ulong>(grant, "Id");
                Check((bool)AuthorityCall("Bind", World, Session(0), id, 0, 987), "staff grant uses authenticated native binding");
                var field = new PsychicFieldProjectile(); var p = new Projectile { owner = 0, identity = 987, whoAmI = 987, type = 991, active = true };
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(field, p); typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, field); GameMain.projectile[987] = p;
                Check((bool)AuthorityCall("ReceiveField", field, World, Session(0), id), "server registers initial staff field");
                Check(Get<byte>(Get<object>(field, "Test"), "Team") == 3 && Get<byte>(Get<object>(field, "Test"), "Spirits") == 80,
                    "server restores approved test metadata rather than client defaults");
                using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
                field.SendExtraAI(writer); writer.Flush(); stream.Position = 0;
                var remote = new PsychicFieldProjectile(); typeof(ModProjectile).GetProperty("Entity", All).SetValue(remote, new Projectile { owner = 0 });
                GameMain.netMode = NetmodeID.MultiplayerClient;
                using var reader = new BinaryReader(stream); remote.ReceiveExtraAI(reader);
                Check(Get<object>(field, "Test").Equals(Get<object>(remote, "Test")), "late client receives exact group/team/bank/lifetime metadata");
            }
            finally { HookEndpointManager.Remove(sendGrant, noPacket); }
        }
        finally
        {
            HookEndpointManager.Remove(spawnMethod, spawn); HookEndpointManager.Remove(killMethod, kill); Reset(); clearReserves();
            // Later scenes change the held item's type, so the staff's own item must stay a staff.
            typeof(ModItem).GetProperty("Entity", All).SetValue(staff, new Item { type = 990 });
            typeof(Item).GetProperty("ModItem", All).SetValue(held, null);
        }
    }

    // Tile effect checkboxes: the chosen mix goes to new barriers and, through
    // the effects message, to this player's placed ones; fire and ice barriers
    // apply heat and frost in their radius the way the attacks do.
    private static void StaffTileEffectRules(Action<int, int> spawn)
    {
        Type options = Authority.Assembly.GetType("SariaMod.Items.Strange.TestingStaffFieldOptions", true);
        var tileEffects = options.GetField("TileEffects", All);
        byte Effects(object grant) => Get<byte>(Get<object>(grant, "Test"), "TileEffects");
        byte FieldEffects(object grant) => Get<byte>(Get<object>(Get<Projectile>(grant, "Field").ModProjectile, "Test"), "TileEffects");
        int heatCalls = 0, frostCalls = 0;
        var heatMethod = typeof(TileHeatManager).GetMethod("ApplyHeatInRadius", All);
        var frostMethod = typeof(TileGlowManager).GetMethod("ApplyGlowInRadius", All);
        Action<Action<Vector2, float, int, int, int>, Vector2, float, int, int, int> heat = (orig, c, r, d, o, dmg) =>
        { if (r == PsychicFieldSystem.FieldRadius && o == 0 && dmg == 100) heatCalls++; };
        Action<Action<Vector2, float, int>, Vector2, float, int> frost = (orig, c, r, d) => { if (r == PsychicFieldSystem.FieldRadius) frostCalls++; };
        HookEndpointManager.Add(heatMethod, heat); HookEndpointManager.Add(frostMethod, frost);
        try
        {
            tileEffects.SetValue(null, (byte)3);
            spawn(3, 240);
            Check(Fields.Count == 3 && Fields.Values.Cast<object>().All(g => Effects(g) == 3 && FieldEffects(g) == 3),
                "new barriers take the chosen tile effects");
            // Another player's barriers cannot spawn here in single player, so the
            // other player's checkbox change is sent straight to the authority.
            GameMain.player[1].HeldItem.type = 990;
            AuthorityCall("SetTestTileEffects", World, Session(1), 1, 1u, (byte)6);
            Check(Fields.Values.Cast<object>().All(g => Effects(g) == 3), "another player's checkbox change leaves this player's barriers alone");
            tileEffects.SetValue(null, (byte)6);
            Call(typeof(PsychicFieldNetworking), null, "RequestStaffFieldEffects", (byte)6);
            Check(Fields.Values.Cast<object>().All(g => Effects(g) == 6 && FieldEffects(g) == 6),
                "changing the checkboxes changes every placed barrier and its field");
            Call(typeof(PsychicFieldNetworking), null, "RequestStaffFieldEffects", (byte)9);
            Check(Fields.Values.Cast<object>().Where(g => Get<int>(g, "Owner") == 0).All(g => Effects(g) == 6), "an unknown effect bit is refused");
            var fields = Fields.Values.Cast<object>().Where(g => Get<int>(g, "Owner") == 0)
                .Select(g => (PsychicFieldProjectile)Get<Projectile>(g, "Field").ModProjectile).ToArray();
            void Tick(uint value)
            {
                typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, value);
                foreach (var field in fields) Call(typeof(PsychicFieldProjectile), field, "UpdateTileEffects");
            }
            Tick(31); Check(heatCalls == 0 && frostCalls == 0, "between intervals a barrier applies nothing");
            Tick(30); Check(heatCalls == 0 && frostCalls == 3, "ice barriers frost their radius every ten ticks, no heat without the fire box");
            Call(typeof(PsychicFieldNetworking), null, "RequestStaffFieldEffects", (byte)7);
            Tick(60); Check(heatCalls == 3 && frostCalls == 6, "fire barriers heat their radius every fifteen ticks with the field's owner and damage");
            Call(typeof(PsychicFieldNetworking), null, "RequestStaffFieldEffects", (byte)0);
            Tick(90); Check(heatCalls == 3 && frostCalls == 6 && fields.All(f => !Get<bool>(f, "AppliesPsychicTiles")),
                "a barrier with every box off applies no tile effect at all");
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            fields[0].SendExtraAI(writer); writer.Flush(); stream.Position = 0;
            var remote = new PsychicFieldProjectile(); typeof(ModProjectile).GetProperty("Entity", All).SetValue(remote, new Projectile { owner = 0 });
            GameMain.netMode = NetmodeID.MultiplayerClient;
            try { using var reader = new BinaryReader(stream); remote.ReceiveExtraAI(reader); }
            finally { GameMain.netMode = NetmodeID.SinglePlayer; }
            Check(Get<byte>(Get<object>(remote, "Test"), "TileEffects") == 0, "the field's own sync carries the tile effects to other clients");
            Call(typeof(PsychicFieldNetworking), null, "RequestCloseStaffFields", 0);
        }
        finally
        {
            HookEndpointManager.Remove(heatMethod, heat); HookEndpointManager.Remove(frostMethod, frost);
            tileEffects.SetValue(null, (byte)4);
        }
    }

    private static void StaffFieldUiRules()
    {
        bool server = GameMain.dedServ; GameMain.dedServ = false;
        var panel = new TestingStaffUIPanel();
        Matrix matrix = GameMain.UIScaleMatrix;
        object scaleUsed = typeof(GameMain).GetField("_uiScaleUsed", All).GetValue(null);
        typeof(PlayerInput).GetField("_originalScreenWidth", All).SetValue(null, 1920);
        typeof(PlayerInput).GetField("_originalScreenHeight", All).SetValue(null, 1080);
        typeof(TestingStaffUISystem).GetProperty("IsOpen", All).SetValue(null, true);
        Type options = Authority.Assembly.GetType("SariaMod.Items.Strange.TestingStaffFieldOptions", true);
        try
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                typeof(GameMain).GetField("_uiScaleUsed", All).SetValue(null, scale);
                typeof(GameMain).GetField("_uiScaleMatrix", All).SetValue(null, Matrix.CreateScale(scale));
                TestingStaffUISystem.SelectedProjectileIndex = 19;
                Set(panel, "anchoredPanelPosition", new Point(1800, 1000)); Set(panel, "hasAnchoredPanelPosition", true);
                Rectangle main = panel.GetPanelBounds();
                Rectangle extra = (Rectangle)Call(typeof(TestingStaffUIPanel), null, "GetFieldOptionsBounds", main);
                Check(extra.Y >= main.Bottom && extra.Bottom <= 1080 / scale - 8 && extra.Right <= 1920 / scale - 8,
                    "extra staff panel remains on screen without covering projectile list at all UI scales");
                Rectangle row = (Rectangle)Call(typeof(TestingStaffUIPanel), null, "FieldRow", extra, 0);
                Rectangle minus = (Rectangle)Call(typeof(TestingStaffUIPanel), null, "FieldMinus", row);
                PlayerInput.MouseX = (int)(minus.Center.X * scale); PlayerInput.MouseY = (int)(minus.Center.Y * scale);
                GameMain.mouseX = minus.Center.X; GameMain.mouseY = minus.Center.Y;
                Check(panel.ContainsMouse(), "field options capture raw mouse coordinates at each UI scale");
                options.GetField("Spirits", All).SetValue(null, 240); TestingStaffUISystem.SelectedSpawnCount = 9;
                GameMain.mouseLeft = false; panel.Update(new GameTime()); GameMain.mouseLeft = true; panel.Update(new GameTime()); panel.Update(new GameTime());
                Check((int)options.GetField("Spirits", All).GetValue(null) == 239 && GameMain.LocalPlayer.mouseInterface,
                    "extra option changes once per press and blocks world use");
                float scroll = Get<float>(panel, "scrollY"); panel.CaptureScrollInput();
                Check(Get<float>(panel, "scrollY") == scroll, "wheel over extra controls cannot move projectile list");
                TestingStaffUISystem.SelectedProjectileIndex = 18;
                Check(!panel.ContainsMouse() && ((Rectangle)Call(typeof(TestingStaffUIPanel), null, "GetFieldOptionsBounds", main)).IsEmpty,
                    "extra controls disappear for other projectiles");
                TestingStaffUISystem.SelectedProjectileIndex = 20;
                main = panel.GetPanelBounds();
                extra = (Rectangle)Call(typeof(TestingStaffUIPanel), null, "GetFieldOptionsBounds", main);
                Check(extra.Y >= main.Bottom && extra.Bottom <= 1080 / scale - 8 && extra.Right <= 1920 / scale - 8,
                    "combined scene controls remain visible at each UI scale");
            }
        }
        finally
        {
            typeof(GameMain).GetField("_uiScaleUsed", All).SetValue(null, scaleUsed);
            typeof(GameMain).GetField("_uiScaleMatrix", All).SetValue(null, matrix);
            typeof(TestingStaffUISystem).GetProperty("IsOpen", All).SetValue(null, false);
            options.GetField("Spirits", All).SetValue(null, 240);
            GameMain.mouseLeft = false; GameMain.dedServ = server;
        }
    }
}
