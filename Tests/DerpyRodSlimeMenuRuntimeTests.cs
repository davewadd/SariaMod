using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static class DerpyRodSlimeMenuRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type PanelType = typeof(DerpyRodUIPanel);
    private static int checks;

    private static object Call(DerpyRodUIPanel panel, string name, params object[] args) =>
        PanelType.GetMethod(name, All).Invoke(panel, args);
    private static T Field<T>(DerpyRodUIPanel panel, string name) => (T)PanelType.GetField(name, All).GetValue(panel);
    private static string Category(DerpyRodUIPanel panel) => Field<object>(panel, "variantCategory").ToString();
    private static Rectangle MainList(DerpyRodUIPanel panel) => (Rectangle)Call(panel, "GetNPCListViewport", panel.GetPanelBounds());
    private static Rectangle SidePanel(DerpyRodUIPanel panel) => (Rectangle)Call(panel, "GetVariantPanelBounds", panel.GetPanelBounds());
    private static Rectangle SideList(DerpyRodUIPanel panel) => (Rectangle)Call(panel, "GetVariantListViewport", SidePanel(panel));
    private static Rectangle Row(DerpyRodUIPanel panel, int row, bool slimes) =>
        (Rectangle)Call(panel, "GetOptionRowBounds", slimes ? SideList(panel) : MainList(panel), row, slimes);
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: Derpy slime menu: " + description);
        checks++;
    }

    public static void Run()
    {
        var restore = new List<Action>();
        void Replace(Type type, string name, object value)
        {
            FieldInfo field = type.GetField(name, All);
            if (field == null) throw new MissingFieldException(type.FullName, name);
            object previous = field.GetValue(null);
            restore.Add(() => field.SetValue(null, previous));
            field.SetValue(null, value);
        }

        try
        {
            var players = (Player[])GameMain.player.Clone();
            players[0] = new Player { active = true, width = 20, height = 40, selectedItem = 0 };
            players[0].Center = new Vector2(1750, 930);
            var item = new Item();
            typeof(Item).GetProperty("ModItem", All).SetValue(item, new DerpyRod());
            players[0].inventory[0] = item;
            Replace(typeof(GameMain), "player", players);
            Replace(typeof(GameMain), "myPlayer", 0);
            Replace(typeof(GameMain), "dedServ", false);
            Replace(typeof(GameMain), "gameMenu", false);
            Replace(typeof(GameMain), "screenPosition", Vector2.Zero);
            Replace(typeof(GameMain), "mouseLeft", false);
            Replace(typeof(GameMain), "mouseLeftRelease", true);
            Replace(typeof(GameMain), "_gameUpdateCount", (uint)0);
            Replace(typeof(GameMain), "_uiScaleMatrix", Matrix.Identity);
            Replace(typeof(PlayerInput), "_originalScreenWidth", 1920);
            Replace(typeof(PlayerInput), "_originalScreenHeight", 1080);
            Replace(typeof(PlayerInput), "MouseX", 0);
            Replace(typeof(PlayerInput), "MouseY", 0);
            Replace(typeof(PlayerInput), "ScrollWheelDelta", 0);
            Replace(typeof(PlayerInput), "MouseInModdedUI", new List<string>());
            Replace(typeof(SoundEngine), "<IsAudioSupported>k__BackingField", false);
            DerpyRodUISystem.SelectedCondition = DerpyRodCondition.Burned;
            Check(DerpyRodUISystem.CycleCondition(1) && DerpyRodUISystem.SelectedCondition == DerpyRodCondition.Frozen
                && DerpyRodUISystem.GetConditionName(DerpyRodUISystem.SelectedCondition) == "Frozen",
                "condition selector includes Frozen after Burned");
            Check(DerpyRodUISystem.CycleCondition(1) && DerpyRodUISystem.SelectedCondition == DerpyRodCondition.None,
                "Frozen wraps forward to No Buff");
            Check(DerpyRodUISystem.CycleCondition(-1) && DerpyRodUISystem.SelectedCondition == DerpyRodCondition.Frozen,
                "No Buff wraps backward to Frozen");
            var savedRod = new Terraria.ModLoader.IO.TagCompound();
            ((DerpyRod)item.ModItem).SaveData(savedRod);
            var restoredRod = new DerpyRod(); restoredRod.LoadData(savedRod);
            Check(restoredRod.SelectedCondition == DerpyRodCondition.Frozen, "Frozen survives rod save/load");
            FieldInfo viewField = typeof(GameMain).GetField("GameViewMatrix", All);
            object view = FormatterServices.GetUninitializedObject(viewField.FieldType);
            viewField.FieldType.GetField("_overrideSystemViewport", All).SetValue(view, true);
            viewField.FieldType.GetField("_needsRebuild", All).SetValue(view, false);
            viewField.FieldType.GetField("_zoomMatrix", All).SetValue(view, Matrix.Identity);
            Replace(typeof(GameMain), "GameViewMatrix", view);

            var panel = new DerpyRodUIPanel();
            Console.WriteLine("Derpy menu wheel fixture: one row per notch, with 30 UI updates to settle before selection checks.");
            Replace(typeof(DerpyRodUISystem), "panel", panel);
            Replace(typeof(DerpyRodUISystem), "<IsOpen>k__BackingField", false);
            CheckOpeningAndSelection(panel);
            CheckScrollAndDrag(panel);
            CheckSavedSelection(panel);
            CheckBossSelection(panel);
            CheckWormSelection(panel);
            CheckAddedCategories(panel);
            CheckAIModeCycling(panel);
            CheckSpawnCountControls(panel);
            CheckLayout(panel);
            Console.WriteLine($"Passed {checks} Derpy Rod variant menu interaction and layout checks.");
        }
        finally
        {
            for (int i = restore.Count - 1; i >= 0; i--) restore[i]();
        }
    }

    private static void CheckOpeningAndSelection(DerpyRodUIPanel panel)
    {
        DerpyRodUISystem.SelectedNPCIndex = DerpyRodUISystem.GetNPCIndex("Derpling");
        DerpyRodUISystem.ToggleUI();
        Check(!(Category(panel) == "Slimes"), "ordinary enemy opens only the main menu");
        int group = FindMainRow("Slimes");
        Rectangle groupRow = RevealRow(panel, group, false);
        Check(MainList(panel).Contains(groupRow.Center), "Slimes group can be reached through the main scrollbar");
        Click(panel, groupRow.Center);
        Check((Category(panel) == "Slimes") && DerpyRodUISystem.SelectedNPCType == NPCID.BlueSlime,
            "clicking Slimes opens variants and selects the default Blue Slime");
        Check(SidePanel(panel).Left > panel.GetPanelBounds().Right, "variant menu opens to the right of the main list");
        SetMouse(SidePanel(panel).Center);
        Check(panel.ContainsMouse() && DerpyRodUISystem.IsMouseOverPanel(), "right panel participates in the rod's spawn-blocking mouse check");

        int redRow = FindSlimeRow("Red Slime");
        Click(panel, Row(panel, redRow, true).Center);
        Check(DerpyRodUISystem.SelectedNPCName == "Red Slime" && DerpyRodUISystem.SelectedNPCType == NPCID.RedSlime,
            "variant click selects the mapped native NPC rather than its row number");
        Check(!GameMain.mouseLeftRelease && GameMain.LocalPlayer.mouseInterface, "variant click consumes UI input");

        Rectangle side = SidePanel(panel);
        Click(panel, new Point(side.Left + 12, side.Top + 10));
        Check(DerpyRodUISystem.SelectedNPCType == NPCID.RedSlime, "variant heading cannot change the spawn selection");
        Point track = ((Rectangle)Call(panel, "GetScrollTrack", SideList(panel))).Center;
        Click(panel, track);
        Check(DerpyRodUISystem.SelectedNPCType == NPCID.RedSlime, "variant scrollbar cannot select a row behind it");
    }

    private static void CheckScrollAndDrag(DerpyRodUIPanel panel)
    {
        float mainBefore = Field<float>(panel, "scrollY");
        Wheel(panel, SideList(panel).Center, -120);
        float slimeAfter = Field<float>(panel, "slimeScrollY");
        Check(slimeAfter > 0 && Field<float>(panel, "scrollY") == mainBefore,
            "scrolling the variant panel leaves the main list in place");
        Wheel(panel, MainList(panel).Center, 120);
        Check(Field<float>(panel, "scrollY") < mainBefore && Field<float>(panel, "slimeScrollY") == slimeAfter,
            "scrolling the main panel leaves variants in place");

        Rectangle viewport = SideList(panel);
        int visibleRow = -1;
        for (int row = 0; row < DerpyRodUISystem.SlimeOptionCount; row++)
        {
            if (viewport.Contains(Row(panel, row, true).Center)) { visibleRow = row; break; }
        }
        Check(visibleRow >= 0, "scrolled variant list exposes selectable content");
        Click(panel, Row(panel, visibleRow, true).Center);
        Check(DerpyRodUISystem.SelectedNPCIndex == DerpyRodUISystem.GetSlimeNPCIndex(visibleRow),
            "a scrolled row selects the displayed subtype");
        Check((int)Call(panel, "GetHoveredOption", viewport, new Point(viewport.Left + 10, viewport.Top - 1), true) == -1,
            "clipped rows above the viewport cannot be clicked");

        Rectangle thumb = (Rectangle)Call(panel, "GetScrollThumb", viewport, true);
        GameMain.mouseLeft = true;
        Call(panel, "HandleScrollbarDrag", viewport, thumb.Center, true);
        SetMouse(new Point(0, 0));
        Check(Field<bool>(panel, "variantScrollDragging") && panel.ContainsMouse(),
            "active variant dragging blocks world clicks even outside the panel");
        Call(panel, "HandleScrollbarDrag", viewport, new Point(thumb.Center.X, viewport.Bottom + 300), true);
        Check(Field<float>(panel, "scrollY") < mainBefore &&
            SideList(panel).Contains(Row(panel, DerpyRodUISystem.SlimeOptionCount - 1, true).Center),
            "dragging variants to the bottom reaches the final subtype without scrolling the main list");
        GameMain.mouseLeft = false;
        Call(panel, "HandleScrollbarDrag", viewport, new Point(0, 0), true);
        Check(!panel.ContainsMouse(), "releasing a scrollbar restores world input outside both panels");
    }

    private static void CheckSavedSelection(DerpyRodUIPanel panel)
    {
        foreach (string name in new[] { "Queen Slime", "King Slime", "Green Slime" })
        {
            DerpyRodUISystem.CloseUI();
            DerpyRodUISystem.SelectedNPCIndex = DerpyRodUISystem.GetNPCIndex(name);
            DerpyRodUISystem.ToggleUI();
            Rectangle selectedRow = Row(panel, FindSlimeRow(name), true);
            Check((Category(panel) == "Slimes") && DerpyRodUISystem.SelectedNPCName == name &&
                SideList(panel).Contains(selectedRow), name + " reopens selected and fully visible");
            Check(MainList(panel).Contains(Row(panel, FindMainRow("Slimes"), false)),
                name + " also restores the visible Slimes group in the main list");
        }

        int wyvernMainRow = FindMainRow("Wyvern");
        Click(panel, Row(panel, wyvernMainRow, false).Center);
        Check(!(Category(panel) == "Slimes") && DerpyRodUISystem.SelectedNPCType == NPCID.WyvernHead,
            "selecting a regular enemy closes the variants and preserves its catalog identity");
        SetMouse(SidePanel(panel).Center);
        Check(!panel.ContainsMouse(), "a hidden variant panel does not consume world input");
    }

    private static void CheckSpawnCountControls(DerpyRodUIPanel panel)
    {
        KeyboardState oldKeys = GameMain.keyState;
        Matrix oldScale = GameMain.UIScaleMatrix;
        try
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                typeof(GameMain).GetField("_uiScaleMatrix", All).SetValue(null, Matrix.CreateScale(scale));
                Rectangle bounds = panel.GetPanelBounds();
                Rectangle section = (Rectangle)Call(panel, "GetCountSection", bounds);
                Rectangle health = (Rectangle)Call(panel, "GetHealthSection", bounds);
                Rectangle minus = (Rectangle)Call(panel, "GetMinusButton", section);
                Rectangle plus = (Rectangle)Call(panel, "GetPlusButton", section);
                Check(bounds.Contains(section) && section.Contains(minus) && section.Contains(plus)
                    && !section.Intersects(MainList(panel)) && !section.Intersects(health),
                    "enemy count row fits without overlapping Health or the NPC list at UI scale " + scale);
                void Press(Rectangle button, params Keys[] keys)
                {
                    GameMain.keyState = new KeyboardState(keys);
                    SetMouse(button.Center);
                    GameMain.mouseLeft = false; panel.Update(new GameTime());
                    GameMain.mouseLeftRelease = true;
                    GameMain.mouseLeft = true; panel.Update(new GameTime());
                    int once = DerpyRodUISystem.SelectedSpawnCount;
                    panel.Update(new GameTime());
                    Check(DerpyRodUISystem.SelectedSpawnCount == once && !GameMain.mouseLeftRelease
                        && GameMain.LocalPlayer.mouseInterface, "enemy count changes once and consumes the click");
                    GameMain.mouseLeft = false; panel.Update(new GameTime());
                }
                DerpyRodUISystem.SelectedSpawnCount = 1;
                Press(plus); Check(DerpyRodUISystem.SelectedSpawnCount == 2, "normal enemy count click adds one");
                Press(plus, Keys.LeftShift); Check(DerpyRodUISystem.SelectedSpawnCount == 12, "Shift adds ten enemies");
                Press(plus, Keys.LeftControl); Check(DerpyRodUISystem.SelectedSpawnCount == 112, "Ctrl adds one hundred enemies");
                Press(plus, Keys.RightControl, Keys.RightShift);
                Check(DerpyRodUISystem.SelectedSpawnCount == GameMain.maxNPCs, "Ctrl takes priority over Shift and clamps to Terraria's NPC limit");
                Press(minus, Keys.RightControl); Check(DerpyRodUISystem.SelectedSpawnCount == 100, "Ctrl minus removes one hundred");
                Press(minus, Keys.RightShift); Check(DerpyRodUISystem.SelectedSpawnCount == 90, "Shift minus removes ten");
                Press(minus, Keys.LeftControl); Check(DerpyRodUISystem.SelectedSpawnCount == 1, "enemy count never falls below one");
                Press(minus); Check(DerpyRodUISystem.SelectedSpawnCount == 1, "minus at one stays at one");
            }
        }
        finally
        {
            GameMain.keyState = oldKeys;
            typeof(GameMain).GetField("_uiScaleMatrix", All).SetValue(null, oldScale);
        }
    }

    private static void CheckLayout(DerpyRodUIPanel panel)
    {
        foreach (var size in new[] { (1920, 1080, 1f), (1280, 720, 1.25f), (800, 600, 1f), (800, 600, 1.5f) })
        {
            typeof(PlayerInput).GetField("_originalScreenWidth", All).SetValue(null, size.Item1);
            typeof(PlayerInput).GetField("_originalScreenHeight", All).SetValue(null, size.Item2);
            typeof(GameMain).GetField("_uiScaleMatrix", All).SetValue(null, Matrix.CreateScale(size.Item3));
            GameMain.LocalPlayer.Center = new Vector2(size.Item1 - 15, size.Item2 - 15);
            DerpyRodUISystem.SelectedNPCIndex = DerpyRodUISystem.GetNPCIndex("Queen Slime");
            panel.ResetInteractionState();
            Rectangle bounds = new Rectangle(0, 0, (int)(size.Item1 / size.Item3), (int)(size.Item2 / size.Item3));
            Check(bounds.Contains(panel.GetPanelBounds()) && bounds.Contains(SidePanel(panel)),
                $"both panels remain on screen at {size.Item1}x{size.Item2}, UI scale {size.Item3}");
            Check(!panel.GetPanelBounds().Intersects(SidePanel(panel)), "side panel does not cover main controls after fitting");
            Rectangle selected = Row(panel, FindSlimeRow("Queen Slime"), true);
            SetMouse(selected.Center);
            Check(panel.ContainsMouse(), "scaled pointer coordinates reach the visible variant row");
        }
    }

    private static void CheckBossSelection(DerpyRodUIPanel panel)
    {
        Click(panel, RevealRow(panel, FindMainRow("Bosses"), false).Center);
        Check(Category(panel) == "Bosses" && DerpyRodUISystem.SelectedNPCType == NPCID.QueenBee,
            "Bosses opens a separate submenu with Queen Bee selected");
        Check(SidePanel(panel).Left > panel.GetPanelBounds().Right, "Bosses uses the compact right-side submenu");
        float savedSlimeScroll = Field<float>(panel, "slimeScrollY");
        Wheel(panel, SideList(panel).Center, -120);
        Check(Field<float>(panel, "bossScrollY") > 0 && Field<float>(panel, "slimeScrollY") == savedSlimeScroll,
            "scrolling Bosses leaves the remembered Slimes scroll position unchanged");

        foreach (string name in new[] { "Duke Fishron", "Destroyer", "Eater of Worlds", "Eye of Cthulhu",
            "Skeletron", "Skeletron Prime", "Plantera", "King Slime", "Queen Slime" })
        {
            int row = FindBossRow(name);
            Rectangle bounds = RevealRow(panel, row, true);
            Check(SideList(panel).Contains(bounds.Center), name + " is reachable in the Bosses submenu");
            Click(panel, bounds.Center);
            Check(DerpyRodUISystem.SelectedNPCIndex == DerpyRodUISystem.GetNPCIndex(name) && Category(panel) == "Bosses",
                name + " selects its existing catalog index through Bosses");
        }

        DerpyRodUISystem.CloseUI();
        DerpyRodUISystem.ToggleUI();
        Check(Category(panel) == "Bosses" && SideList(panel).Contains(Row(panel, FindBossRow("Queen Slime"), true)),
            "reopening a shared slime boss preserves the Bosses submenu and visible selection");
        float savedBossScroll = Field<float>(panel, "bossScrollY");
        Click(panel, Row(panel, FindMainRow("Slimes"), false).Center);
        Check(Category(panel) == "Slimes" && DerpyRodUISystem.SelectedNPCName == "Queen Slime"
            && SideList(panel).Contains(Row(panel, FindSlimeRow("Queen Slime"), true)),
            "switching from Bosses to Slimes retains the same Queen Slime selection");
        Wheel(panel, SideList(panel).Center, 120);
        savedSlimeScroll = Field<float>(panel, "slimeScrollY");
        Check(Field<float>(panel, "bossScrollY") == savedBossScroll, "Slimes scrolling leaves the Bosses position unchanged");
        Click(panel, Row(panel, FindMainRow("Bosses"), false).Center);
        Check(Category(panel) == "Bosses" && Field<float>(panel, "bossScrollY") == savedBossScroll
            && Field<float>(panel, "slimeScrollY") == savedSlimeScroll,
            "each submenu remembers its own scroll position across category changes");

        DerpyRodUISystem.CloseUI();
        DerpyRodUISystem.SelectedNPCIndex = DerpyRodUISystem.GetNPCIndex("Eye of Cthulhu");
        DerpyRodUISystem.ToggleUI();
        Check(Category(panel) == "Bosses" && SideList(panel).Contains(Row(panel, FindBossRow("Eye of Cthulhu"), true)),
            "a saved non-slime boss reopens its correct submenu and row");

        Click(panel, Row(panel, FindMainRow("Slimes"), false).Center);
        Check(Category(panel) == "Slimes" && DerpyRodUISystem.SelectedNPCType == NPCID.BlueSlime,
            "Slimes still selects its own default after a boss outside that group");
    }

    private static void CheckWormSelection(DerpyRodUIPanel panel)
    {
        Click(panel, RevealRow(panel, FindMainRow("Worms"), false).Center);
        Check(Category(panel) == "Worms" && DerpyRodUISystem.SelectedNPCType == NPCID.GiantWormHead,
            "Worms opens its own submenu and selects the Giant Worm head");
        float savedSlimeScroll = Field<float>(panel, "slimeScrollY");
        float savedBossScroll = Field<float>(panel, "bossScrollY");
        Wheel(panel, SideList(panel).Center, -120);
        Check(Field<float>(panel, "wormScrollY") > 0
            && Field<float>(panel, "slimeScrollY") == savedSlimeScroll
            && Field<float>(panel, "bossScrollY") == savedBossScroll,
            "Worms scrolls independently from Slimes and Bosses");

        for (int row = 0; row < DerpyRodUISystem.WormOptionCount; row++)
        {
            int npcIndex = DerpyRodUISystem.GetWormNPCIndex(row);
            Rectangle bounds = RevealRow(panel, row, true);
            Check(SideList(panel).Contains(bounds), DerpyRodUISystem.GetNPCName(npcIndex) + " is fully reachable in Worms");
            Click(panel, bounds.Center);
            Check(DerpyRodUISystem.SelectedNPCIndex == npcIndex && Category(panel) == "Worms",
                DerpyRodUISystem.GetNPCName(npcIndex) + " selects its native head index from Worms");
        }

        foreach (string name in new[] { "Destroyer", "Eater of Worlds" })
        {
            Click(panel, RevealRow(panel, FindWormRow(name), true).Center);
            DerpyRodUISystem.CloseUI();
            DerpyRodUISystem.ToggleUI();
            Check(Category(panel) == "Worms" && SideList(panel).Contains(Row(panel, FindWormRow(name), true)),
                name + " reopens in the remembered Worms submenu");
            float savedWormScroll = Field<float>(panel, "wormScrollY");
            Click(panel, RevealRow(panel, FindMainRow("Bosses"), false).Center);
            Check(Category(panel) == "Bosses" && DerpyRodUISystem.SelectedNPCName == name
                && SideList(panel).Contains(Row(panel, FindBossRow(name), true)),
                name + " preserves its selection when switching to Bosses");
            Click(panel, RevealRow(panel, FindMainRow("Worms"), false).Center);
            Check(Category(panel) == "Worms" && DerpyRodUISystem.SelectedNPCName == name
                && Field<float>(panel, "wormScrollY") == savedWormScroll,
                name + " preserves its selection and Worms scroll when switching back");
        }

        foreach (string name in new[] { "Blood Eel", "Giant Worm", "Wyvern" })
        {
            DerpyRodUISystem.CloseUI();
            DerpyRodUISystem.SelectedNPCIndex = DerpyRodUISystem.GetNPCIndex(name);
            DerpyRodUISystem.ToggleUI();
            Check(Category(panel) == "Worms" && SideList(panel).Contains(Row(panel, FindWormRow(name), true))
                && MainList(panel).Contains(Row(panel, FindMainRow("Worms"), false)),
                name + " reopens with its Worms row and category visible");
        }
    }

    private static Rectangle RevealRow(DerpyRodUIPanel panel, int row, bool variants)
    {
        int optionCount = variants ? (int)PanelType.GetProperty("VariantOptionCount", All).GetValue(panel) : DerpyRodUISystem.NPCMainOptionCount;
        for (int attempt = 0; attempt < optionCount + 2; attempt++)
        {
            Rectangle viewport = variants ? SideList(panel) : MainList(panel);
            Rectangle bounds = Row(panel, row, variants);
            if (viewport.Contains(bounds)) return bounds;
            Wheel(panel, viewport.Center, bounds.Top < viewport.Top ? 120 : -120);
        }
        throw new InvalidOperationException($"Could not reveal row {row}, category {Category(panel)}, "
            + $"main scroll {Field<float>(panel, "scrollY")}, worm scroll {Field<float>(panel, "wormScrollY")}, "
            + $"boss scroll {Field<float>(panel, "bossScrollY")}, slime scroll {Field<float>(panel, "slimeScrollY")}");
    }

    private static void CheckAddedCategories(DerpyRodUIPanel panel)
    {
        var categories = new (string Label, string Category, int Count, Func<int, int> Index, string Scroll)[]
        {
            ("Zombies", "Zombies", DerpyRodUISystem.ZombieOptionCount, DerpyRodUISystem.GetZombieNPCIndex, "zombieScrollY"),
            ("Corruption", "Corruption", DerpyRodUISystem.CorruptionOptionCount, DerpyRodUISystem.GetCorruptionNPCIndex, "corruptionScrollY"),
            ("Man Eaters", "ManEaters", DerpyRodUISystem.ManEaterOptionCount, DerpyRodUISystem.GetManEaterNPCIndex, "manEaterScrollY"),
            ("Ghosts", "Ghosts", DerpyRodUISystem.GhostOptionCount, DerpyRodUISystem.GetGhostNPCIndex, "ghostScrollY"),
        };
        Check(FindMainRow("Zombies") == FindMainRow("Slimes") + 1,
            "Zombies appears immediately beside Slimes in the scrolling main list");
        foreach (var category in categories)
        {
            Click(panel, RevealRow(panel, FindMainRow(category.Label), false).Center);
            Check(Category(panel) == category.Category, category.Label + " opens its own variant submenu");
            float slimeScroll = Field<float>(panel, "slimeScrollY");
            float bossScroll = Field<float>(panel, "bossScrollY");
            float wormScroll = Field<float>(panel, "wormScrollY");
            Wheel(panel, SideList(panel).Center, -120);
            Check(Field<float>(panel, "slimeScrollY") == slimeScroll
                && Field<float>(panel, "bossScrollY") == bossScroll
                && Field<float>(panel, "wormScrollY") == wormScroll,
                category.Label + " has independent scrolling from all existing submenus");
            if (category.Count > 5)
                Check(Field<float>(panel, category.Scroll) > 0, category.Label + " responds to the variant scrollbar");
            for (int row = 0; row < category.Count; row++)
            {
                int index = category.Index(row);
                Rectangle bounds = RevealRow(panel, row, true);
                Check(SideList(panel).Contains(bounds), DerpyRodUISystem.GetNPCName(index) + " is fully reachable in " + category.Label);
                Click(panel, bounds.Center);
                Check(DerpyRodUISystem.SelectedNPCIndex == index && Category(panel) == category.Category,
                    DerpyRodUISystem.GetNPCName(index) + " selects its native catalog identity");
            }
            DerpyRodUISystem.CloseUI();
            DerpyRodUISystem.ToggleUI();
            Check(Category(panel) == category.Category
                && SideList(panel).Contains(Row(panel, category.Count - 1, true))
                && MainList(panel).Contains(Row(panel, FindMainRow(category.Label), false)),
                category.Label + " reopens with its saved selection and main group visible");
        }

        DerpyRodUISystem.CloseUI();
        DerpyRodUISystem.SelectedNPCIndex = 2;
        DerpyRodUISystem.ToggleUI();
        Check(Category(panel) == "Ghosts" && DerpyRodUISystem.SelectedNPCType == NPCID.Ghost,
            "the original saved Ghost selection reopens inside Ghosts");
        Click(panel, RevealRow(panel, FindMainRow("Man Eaters"), false).Center);
        Click(panel, RevealRow(panel, DerpyRodUISystem.ManEaterOptionCount - 1, true).Center);
        Check(DerpyRodUISystem.SelectedNPCType == NPCID.Clinger, "Clinger is selectable through Man Eaters");
        Click(panel, RevealRow(panel, FindMainRow("Corruption"), false).Center);
        Check(Category(panel) == "Corruption" && DerpyRodUISystem.SelectedNPCType == NPCID.Clinger,
            "switching to Corruption retains the shared Clinger selection");
        Click(panel, RevealRow(panel, FindMainRow("Man Eaters"), false).Center);
        Check(Category(panel) == "ManEaters" && DerpyRodUISystem.SelectedNPCType == NPCID.Clinger,
            "switching back preserves Clinger and its plant submenu identity");
    }

    private static void CheckAIModeCycling(DerpyRodUIPanel panel)
    {
        DerpyRodUISystem.SelectedAIMode = DerpyRodAIMode.Stand;
        for (int expected = 1; expected < DerpyRodUISystem.AIModeOptionCount; expected++)
        {
            Check(DerpyRodUISystem.CycleAIMode(1) && (int)DerpyRodUISystem.SelectedAIMode == expected,
                "AI controls reach mode " + DerpyRodUISystem.GetAIModeName((DerpyRodAIMode)expected));
        }
        Check(DerpyRodUISystem.SelectedAIMode == DerpyRodAIMode.Sentry
            && DerpyRodUISystem.GetAIModeDescription(DerpyRodUISystem.SelectedAIMode)
                == "Stays in place while aiming and using its normal attacks against players. Contact still hurts.",
            "Sentry describes stationary player-targeted attacks and contact damage");
        Check(DerpyRodUISystem.CycleAIMode(1) && DerpyRodUISystem.SelectedAIMode == DerpyRodAIMode.Stand,
            "cycling past Sentry wraps to Stand");
        Check(DerpyRodUISystem.CycleAIMode(-1) && DerpyRodUISystem.SelectedAIMode == DerpyRodAIMode.Sentry,
            "cycling backwards from Stand reaches Sentry");
        DerpyRodUISystem.SelectedAIMode = (DerpyRodAIMode)255;
        Check(DerpyRodUISystem.SelectedAIMode == DerpyRodAIMode.Stand,
            "invalid AI modes still normalize to Stand");
    }

    private static int FindMainRow(string name)
    {
        for (int row = 0; row < DerpyRodUISystem.NPCMainOptionCount; row++)
            if (DerpyRodUISystem.GetNPCMainOptionName(row) == name) return row;
        throw new InvalidOperationException("Missing main menu entry " + name);
    }

    private static int FindBossRow(string name)
    {
        int index = DerpyRodUISystem.GetNPCIndex(name);
        for (int row = 0; row < DerpyRodUISystem.BossOptionCount; row++)
            if (DerpyRodUISystem.GetBossNPCIndex(row) == index) return row;
        throw new InvalidOperationException("Missing boss " + name);
    }

    private static int FindSlimeRow(string name)
    {
        int index = DerpyRodUISystem.GetNPCIndex(name);
        for (int row = 0; row < DerpyRodUISystem.SlimeOptionCount; row++)
            if (DerpyRodUISystem.GetSlimeNPCIndex(row) == index) return row;
        throw new InvalidOperationException("Missing slime variant " + name);
    }

    private static int FindWormRow(string name)
    {
        int index = DerpyRodUISystem.GetNPCIndex(name);
        for (int row = 0; row < DerpyRodUISystem.WormOptionCount; row++)
            if (DerpyRodUISystem.GetWormNPCIndex(row) == index) return row;
        throw new InvalidOperationException("Missing worm " + name);
    }

    private static void SetMouse(Point point)
    {
        Vector2 screen = Vector2.Transform(new Vector2(point.X, point.Y), GameMain.UIScaleMatrix);
        PlayerInput.MouseX = (int)Math.Round(screen.X);
        PlayerInput.MouseY = (int)Math.Round(screen.Y);
    }

    private static void Click(DerpyRodUIPanel panel, Point point)
    {
        SetMouse(point);
        GameMain.mouseLeft = false;
        panel.Update(new GameTime());
        GameMain.mouseLeftRelease = true;
        GameMain.mouseLeft = true;
        panel.Update(new GameTime());
        GameMain.mouseLeft = false;
        panel.Update(new GameTime());
    }

    private static void Wheel(DerpyRodUIPanel panel, Point point, int delta)
    {
        SetMouse(point);
        FieldInfo ticks = typeof(GameMain).GetField("_gameUpdateCount", All);
        ticks.SetValue(null, (uint)ticks.GetValue(null) + 1);
        PlayerInput.ScrollWheelDelta = delta;
        panel.CaptureScrollInput();
        PlayerInput.ScrollWheelDelta = 0;
        for (int i = 0; i < 30; i++)
            panel.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60)));
    }
}
