using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    // The Testing Staff setup lives on the staff itself, read from the one in hand.
    private static TestingStaff HoldTestingStaff(SariaMod.FairyPlayer owner)
    {
        var staff = new TestingStaff();
        var item = new Item();
        typeof(ModItem).GetProperty("Entity", All).SetValue(staff, item);
        typeof(Item).GetProperty("ModItem", All).SetValue(item, staff);
        owner.Player.inventory[owner.Player.selectedItem] = item;
        return staff;
    }

    private static void CheckOldPsychicStaff()
    {
        GameMain.dedServ = false;
        var owner = NewOwner();
        var staff = HoldTestingStaff(owner);
        var oldPsychic = new OldPsychic();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(oldPsychic, new Projectile { type = 592 });
        Register(oldPsychic);
        staff.SelectedProjectileIndex = 18; staff.SelectedSpawnCount = 2;
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int),
                typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        int calls = 0;
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> capture =
            (source, center, velocity, type, damage, knockback, player, ai0, ai1) =>
            {
                Check(type == 592 && damage == 0 && center == GameMain.MouseWorld && velocity == Vector2.Zero,
                    "oldpsychic starts harmless and stationary at the cursor before its first packet");
                int slot = calls++;
                GameMain.projectile[slot] = new Projectile { active = true, type = type, damage = damage };
                return slot;
            };
        HookEndpointManager.Add(spawn, capture);
        try
        {
            foreach (int speed in new[] { 0, 12, 100 })
            {
                foreach (Projectile p in GameMain.projectile) p.active = false;
                calls = 0; staff.SelectedShootSpeed = speed;
                staff.Shoot(owner.Player, null, new Vector2(500), Vector2.One, 0, 10000, 13f);
                Check(calls == 2 && GameMain.projectile.Take(2).All(p => p.originalDamage == 0),
                    "oldpsychic honors selected count without using staff damage or speed");
            }
            TestingStaffUISystem.RestoreSavedSettings(staff, "oldpsychic", 12, 10000);
            Check(staff.SelectedProjectileIndex == 18 && TestingStaffUISystem.GetProjectileDisplayName(18) == "oldpsychic",
                "oldpsychic retains its exact requested display and saved name");
            var menuIndex = typeof(TestingStaffUISystem).GetMethod("GetMenuProjectileIndex", All);
            int[] menu = Enumerable.Range(0, TestingStaffUISystem.ProjectileOptionCount)
                .Select(row => (int)menuIndex.Invoke(null, new object[] { row })).ToArray();
            Check(menu.Length == 23 && menu.Distinct().Count() == 23 && menu[0] == (int)typeof(TestingStaffUISystem).GetField("TestSariaIndex", All).GetValue(null)
                && menu[8] == 18 && menu[9] == 19 && menu[10] == 5,
                "new menu row preserves existing projectile selection identities");
            GameMain.myPlayer = 1; int previous = calls;
            staff.Shoot(owner.Player, null, Vector2.Zero, Vector2.Zero, 0, 10000, 0f);
            Check(calls == previous, "remote client cannot duplicate the preview spawn");
            GameMain.myPlayer = 0; owner.Player.altFunctionUse = 2;
            staff.Shoot(owner.Player, null, Vector2.Zero, Vector2.Zero, 0, 10000, 0f);
            Check(calls == previous, "opening staff menu does not spawn preview");
        }
        finally
        {
            HookEndpointManager.Remove(spawn, capture);
            foreach (Projectile p in GameMain.projectile) p.active = false;
            GameMain.myPlayer = 0; owner.Player.altFunctionUse = 0;
        }
    }

    private static void CheckTestingStaffCount()
    {
        bool savedServer = GameMain.dedServ;
        int savedMode = GameMain.netMode, savedPlayer = GameMain.myPlayer;
        GameMain.dedServ = false; GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        var owner = NewOwner();
        var staff = HoldTestingStaff(owner);
        var psychic = new Psychic();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(psychic, new Projectile { type = 590 });
        Register(psychic);
        var slowed = new SlowedPsychic();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(slowed, new Projectile { type = 591 });
        Register(slowed);
        var oldPsychic = new OldPsychic();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(oldPsychic, new Projectile { type = 592 });
        Register(oldPsychic);
        Type serializer = typeof(TagCompound).Assembly.GetType("Terraria.ModLoader.IO.TagSerializer");
        Type booleanSerializer = serializer.Assembly.GetTypes().Single(type => !type.IsAbstract
            && serializer.IsAssignableFrom(type) && type.BaseType.IsGenericType
            && type.BaseType.GetGenericArguments()[0] == typeof(bool));
        Console.WriteLine("Staff persistence fixture initializes " + booleanSerializer.FullName);
        serializer.GetMethod("AddSerializer", All).Invoke(null, new[] { Activator.CreateInstance(booleanSerializer, true) });
        var saved = new TagCompound();
        staff.SelectedSpawnCount = 999; staff.SaveData(saved);
        var restored = new TestingStaff(); restored.LoadData(saved);
        Check(restored.SelectedSpawnCount == 999, "staff count survives saving and reloading the staff");
        saved.Remove("SpawnCount"); restored.LoadData(saved);
        Check(restored.SelectedSpawnCount == 1, "staffs saved without a count default to one projectile per use");
        foreach (int value in new[] { int.MinValue, 0, 1, 7, 950, 999, 1000, int.MaxValue })
        {
            saved["SpawnCount"] = value; restored.LoadData(saved);
            TestingStaffUISystem.SelectedSpawnCount = value;
            Check(restored.SelectedSpawnCount == Math.Clamp(value, 1, 999)
                && TestingStaffUISystem.SelectedSpawnCount == Math.Clamp(value, 1, 999),
                "saved and selected counts stay within 1 to 999");
        }
        TestingStaffUISystem.SelectedProjectileIndex = 1;
        float flameHue = staff.HueShift;
        TestingStaffUISystem.SelectedProjectileIndex = 16;
        Check(flameHue != 0f && Math.Abs(staff.HueShift) < 10f,
            "selecting a projectile turns the staff hue, and Psychic keeps the original purple");
        TestingStaffUISystem.SelectedProjectileIndex = 1;
        saved = new TagCompound(); staff.SaveData(saved); restored.LoadData(saved);
        Check(restored.SelectedProjectileIndex == 1 && restored.HueShift == flameHue,
            "the selected projectile and its hue are saved on the staff");
        var secondStaff = new TestingStaff();
        Check(secondStaff.SelectedProjectileIndex == 0 && secondStaff.SelectedSpawnCount == 1,
            "another staff keeps its own setup");

        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int),
                typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        int calls = 0, kills = 0;
        bool fail = false;
        var indices = new List<int>();
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> capture =
            (source, center, velocity, type, damage, knockback, player, ai0, ai1) =>
            {
                calls++;
                if (fail) return GameMain.maxProjectiles;
                int index = Array.FindIndex(GameMain.projectile, 0, GameMain.maxProjectiles, p => !p.active);
                if (index < 0) throw new InvalidOperationException("staff attempted to overfill native projectile slots");
                GameMain.projectile[index] = new Projectile { active = true, whoAmI = index, type = type,
                    owner = player, Center = center, velocity = velocity, damage = damage, knockBack = knockback };
                GameMain.projectile[index].ai[0] = ai0; GameMain.projectile[index].ai[1] = ai1;
                indices.Add(index);
                return index;
            };
        Action<Projectile> captureKill = projectile => { kills++; projectile.active = false; };
        MethodInfo kill = typeof(Projectile).GetMethod("Kill", All, null, Type.EmptyTypes, null);
        HookEndpointManager.Add(spawn, capture); HookEndpointManager.Add(kill, captureKill);
        void Clear() { foreach (Projectile p in GameMain.projectile) p.active = false; indices.Clear(); calls = 0; kills = 0; }
        void Shoot() => staff.Shoot(owner.Player, null, new Vector2(500, 500), Vector2.Zero, 0, 80, 13f);
        try
        {
            staff.SelectedProjectileIndex = 3; staff.SelectedShootSpeed = 0;
            foreach (int count in new[] { 1, 7, 100, 950, 999 })
            {
                Clear(); TestingStaffUISystem.SelectedSpawnCount = count; Shoot();
                Check(calls == count && indices.Distinct().Count() == count && indices.All(index =>
                    GameMain.projectile[index].Center == GameMain.MouseWorld
                    && GameMain.projectile[index].velocity == Vector2.Zero
                    && GameMain.projectile[index].type == ModContent.ProjectileType<LocatorPellet>()
                    && GameMain.projectile[index].originalDamage == 80),
                    "one staff use spawns the exact batch at the cursor with configured damage: " + count);
            }
            Clear(); staff.SelectedSpawnCount = 9; staff.SelectedShootSpeed = 12; Shoot();
            Check(calls == 9 && indices.All(index => GameMain.projectile[index].Center == new Vector2(500, 500)
                && Math.Abs(GameMain.projectile[index].velocity.Length() - 12f) < 0.001f),
                "all moving shots use the existing aim and selected speed");
            Clear(); staff.SelectedSpawnCount = 999; Shoot();
            Check(calls == 999 && indices.Distinct().Count() == 999 && indices.All(index =>
                GameMain.projectile[index].type == ModContent.ProjectileType<LocatorPellet>()
                && GameMain.projectile[index].Center == new Vector2(500, 500)
                && Math.Abs(GameMain.projectile[index].velocity.Length() - 12f) < 0.001f
                && GameMain.projectile[index].originalDamage == 80),
                "one moving staff use issues exactly 999 Locator pellet spawns from the same origin");
            foreach (int occupied in new[] { 1, 2, GameMain.maxProjectiles - 1, GameMain.maxProjectiles })
            {
                Clear(); staff.SelectedSpawnCount = 999;
                for (int i = 0; i < occupied; i++)
                    GameMain.projectile[i] = new Projectile { active = true, whoAmI = i,
                        type = i == 0 ? ModContent.ProjectileType<Saria>() : 1, owner = 0 };
                var existing = GameMain.projectile.Take(occupied).ToArray();
                Shoot();
                Check(calls == Math.Min(999, GameMain.maxProjectiles - occupied) && kills == 0
                    && existing.Select((projectile, index) => ReferenceEquals(projectile, GameMain.projectile[index]) && projectile.active).All(value => value),
                    "999-shot batch respects occupied native slots and preserves existing Saria/ordinary projectiles: " + occupied);
            }
            Clear(); staff.SelectedProjectileIndex = 16; staff.SelectedSpawnCount = 3;
            foreach (NPC npc in GameMain.npc) npc.active = false;
            Shoot();
            Check(calls == 3 && indices.All(index => GameMain.projectile[index].Center == GameMain.MouseWorld
                && GameMain.projectile[index].velocity == Vector2.Zero && GameMain.projectile[index].ai[0] == 0),
                "Psychic spawns independently at the cursor even with nonzero staff speed and no enemy");
            MethodInfo menuIndex = typeof(TestingStaffUISystem).GetMethod("GetMenuProjectileIndex", All);
            int[] menu = Enumerable.Range(0, TestingStaffUISystem.ProjectileOptionCount)
                .Select(row => (int)menuIndex.Invoke(null, new object[] { row })).ToArray();
            Check(menu.Distinct().Count() == menu.Length && menu[5] == 4 && menu[6] == 16 && menu[7] == 17 && menu[8] == 18 && menu[9] == 19 && menu[10] == 5,
                "Psychic and SlowedPsychic sit beside the locators while saved selection identities stay unchanged");
            Clear(); staff.SelectedProjectileIndex = 17; staff.SelectedSpawnCount = 2;
            Shoot();
            Check(calls == 2 && indices.All(index => GameMain.projectile[index].Center == GameMain.MouseWorld
                && GameMain.projectile[index].velocity == Vector2.Zero && GameMain.projectile[index].type == 591
                && GameMain.projectile[index].damage == 0 && GameMain.projectile[index].originalDamage == 0),
                "SlowedPsychic always starts stationary at the cursor with zero damage regardless of staff controls");
            TestingStaffUISystem.RestoreSavedSettings(staff, nameof(SlowedPsychic), 12, 10000);
            Check(staff.SelectedProjectileIndex == 17 && TestingStaffUISystem.GetProjectileType(17) == 591,
                "SlowedPsychic selection saves by name without changing normal Psychic's index");
            Clear(); staff.SelectedProjectileIndex = 18; staff.SelectedSpawnCount = 2; Shoot();
            Check(calls == 2 && indices.All(index => GameMain.projectile[index].Center == GameMain.MouseWorld
                && GameMain.projectile[index].velocity == Vector2.Zero && GameMain.projectile[index].type == 592
                && GameMain.projectile[index].damage == 0 && GameMain.projectile[index].originalDamage == 0),
                "oldpsychic is a stationary harmless cursor preview with the selected count");
            TestingStaffUISystem.RestoreSavedSettings(staff, "oldpsychic", 12, 10000);
            Check(staff.SelectedProjectileIndex == 18 && TestingStaffUISystem.GetProjectileType(18) == 592
                && TestingStaffUISystem.GetProjectileDisplayName(18) == "oldpsychic",
                "oldpsychic saves and displays under its requested name");
            var panel = new TestingStaffUIPanel(); Set(panel, "scrollY", 3f * 26f);
            Check((int)Call(panel, "GetHoveredOption", new Rectangle(0, 0, 300, 60), new Point(20, 55)) == 16,
                "clicking Psychic's visible menu row selects Psychic rather than the underlying row number");
            staff.SelectedProjectileIndex = 3;
            foreach (int count in new[] { 100, 950, 999 })
            {
                Clear(); staff.SelectedSpawnCount = count;
                for (int i = 0; i < GameMain.maxProjectiles - 3; i++) GameMain.projectile[i].active = true;
                Shoot(); Check(calls == 3 && kills == 0, "a batch uses only free slots without deleting existing projectiles: " + count);
                Shoot(); Check(calls == 3, "a full projectile pool creates no additional shots: " + count);
            }
            Clear(); fail = true; Shoot(); fail = false;
            Check(calls == 1, "native spawn failure stops the batch immediately");
            Clear(); owner.Player.altFunctionUse = 2; Shoot(); owner.Player.altFunctionUse = 0;
            Check(calls == 0, "opening the menu never creates a projectile batch");
            GameMain.myPlayer = 1; Shoot(); GameMain.myPlayer = 0;
            Check(calls == 0, "remote clients do not duplicate the owner's batch");

            Clear(); staff.SelectedProjectileIndex = 4; staff.SelectedSpawnCount = 4;
            for (int i = 0; i < 3; i++) GameMain.projectile[i] = new Projectile
                { active = true, type = ModContent.ProjectileType<LocatorLoop>(), owner = 0 };
            Shoot();
            Check(calls == 4 && kills == 3 && indices.All(index => GameMain.projectile[index].active
                && GameMain.projectile[index].damage == 0 && GameMain.projectile[index].originalDamage == 0),
                "loop preview clears its previous batch once, then retains all newly requested harmless loops");
            Console.WriteLine("PASS: Testing Staff count persistence, 1/7/100/950/999 batches, 999 moving pellet requests, occupied-slot preservation, pool exhaustion and loop batch replacement.");
        }
        finally
        {
            HookEndpointManager.Remove(kill, captureKill); HookEndpointManager.Remove(spawn, capture);
            Clear(); staff.SelectedSpawnCount = 1;
            GameMain.dedServ = savedServer; GameMain.netMode = savedMode; GameMain.myPlayer = savedPlayer;
        }
    }
}
