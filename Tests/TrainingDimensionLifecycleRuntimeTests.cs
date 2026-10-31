using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SariaMod.Performance;
using SariaMod.SubWorlds;
using Terraria;
using Terraria.IO;
using Terraria.GameInput;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class TrainingDimensionRuntimeTests
{
    private static void CheckTrainingLifecycle()
    {
        Type session = Feature("TrainingDimensionSession");
        object State(string name) => session.GetProperty(name, All).GetValue(null);
        void StateSet(string name, object value) => session.GetProperty(name, All).SetValue(null, value);
        Call("TrainingDimensionSession", "End", "fixture-start");
        int callbacks = 0;
        Call("TrainingDimensionFade", "Begin", (Action)(() => callbacks++));
        StateSet("Busy", true); StateSet("PlacingAtStart", true); StateSet("CountdownTicks", 180);
        StateSet("Paused", true);
        Call("TrainingDimensionSession", "End", "fixture-cancel");
        for (int i = 0; i < 24; i++) Call("TrainingDimensionFade", "Advance", 0.05f);
        Check(callbacks == 0 && FadeOpacity == 0f && !(bool)State("Started") && !(bool)State("Busy")
            && !(bool)State("PlacingAtStart") && (int)State("CountdownTicks") == 0,
            "stop during placement cancels the callback and releases fade, countdown and input");
        Call("TrainingDimensionSession", "SetExercise", 8);
        Call("TrainingDimensionSession", "MoveExercise", -1);
        Check((int)State("Index") == 6 && (int)State("SectionIndex") == 3, "Previous selects the start of the previous grouped course section");
        Call("TrainingDimensionSession", "MoveExercise", 1);
        Check((int)State("Index") == 8 && (int)State("SectionIndex") == 4, "Next selects the start of the next grouped course section");
        StateSet("Started", true); StateSet("Paused", true);
        Check((bool)State("FreezeMovement") && (bool)State("Observing"), "paused observation freezes the actor and retains the observation camera");
        Call("TrainingDimensionSession", "ContinueFullRun");
        Check((bool)State("FullRun") && (int)State("Index") == 8, "Continue all preserves the current section");
        Call("TrainingDimensionSession", "End", "fixture-end");
        Check(!(bool)State("AnchorPlayer") && !(bool)State("FreezeMovement") && !(bool)State("Observing"), "stop releases training state and the player anchor");
        var player = new Player { position = new Vector2(100, 200), velocity = new Vector2(2, 3), wet = true };
        Vector2 position = player.position;
        StateSet("Dot", new Vector2(800, 600));
        Player target = (Player)Call("TrainingDimensionSession", "FollowTarget", player);
        Check(target != player && target.Center == new Vector2(800, 600) && player.position == position
            && player.velocity == new Vector2(2, 3) && player.wet, "simulated Follow geometry never moves or changes the real player's environment");
        var assembly = typeof(TrainingDimension).Assembly;
        Check(assembly.GetType("SariaMod.SubWorlds.TrainingMovementPolicy") == null
            && assembly.GetType("SariaMod.Performance.TrainingDimensionRunLibrary") == null
            && session.GetMethod("StartDemonstration", All) == null,
            "adaptive policies, style loading and demonstrations are absent from the runtime");
        CheckTrainingEntranceRecovery(); CheckTrainingPanelPosition();
    }
    private static void CheckTrainingEntranceRecovery()
    {
        Player player = GameMain.LocalPlayer;
        Vector2 entrance = (Vector2)Feature("TrainingDimensionCourse").GetProperty("PlayerEntrance", All).GetValue(null);
        Check((Vector2)Call("TrainingDimensionTravel", "ResolvePlayerEntrance", player) == entrance,
            "an unchanged entrance always uses the fixed start rather than a saved exit position");
        Tile tile = GameMain.tile[260, 227];
        bool hadTile = tile.HasTile;
        ushort oldType = tile.TileType;
        try
        {
            tile.HasTile = true;
            tile.TileType = Terraria.ID.TileID.Stone;
            Vector2 recovered = (Vector2)Call("TrainingDimensionTravel", "ResolvePlayerEntrance", player);
            Check(recovered != entrance && Vector2.Distance(recovered, entrance) <= 10 * 16
                && (bool)Call("TrainingDimensionTravel", "SafePlayerPosition", player, recovered),
                "building across the arrival spot selects a nearby clear supported entrance position");
            Check(tile.HasTile && tile.TileType == Terraria.ID.TileID.Stone,
                "entrance recovery preserves the player's obstructing build instead of clearing tiles");
        }
        finally
        {
            tile.HasTile = hadTile;
            tile.TileType = oldType;
        }
    }
    private static void CheckTrainingPanelPosition()
    {
        Type type = typeof(TrainingDimension).Assembly.GetType("SariaMod.UI.SariaPanelPosition", true);
        object position = Activator.CreateInstance(type, true);
        object Invoke(object target, string method, params object[] args) => type.GetMethod(method, All).Invoke(target, args);
        Point screen = new(1920, 1080), size = new(1100, 596), fallback = new(16, 468);
        Check((Point)Invoke(position, "Resolve", screen, size, fallback) == fallback, "new panel keeps the default placement until dragged");
        Invoke(position, "BeginDrag", new Point(50, 480), fallback);
        Invoke(position, "Move", new Point(434, 212), screen, size);
        Invoke(position, "EndDrag");
        Point moved = (Point)Invoke(position, "Resolve", screen, size, fallback);
        Check(moved == new Point(400, 200), "shared panel dragging preserves the title grab offset");
        string path = Path.Combine(TestBuildRoot, "Panel.json");
        Invoke(position, "Save", path);
        object reloaded = Activator.CreateInstance(type, true);
        Invoke(reloaded, "Load", path);
        Check((Point)Invoke(reloaded, "Resolve", screen, size, fallback) == moved,
            "panel placement survives a new settings instance instead of depending on the temporary practice player");
        Check((Point)Invoke(reloaded, "Resolve", new Point(1280, 720), size, fallback) == new Point(172, 116)
            && (Point)Invoke(reloaded, "Resolve", screen, size, fallback) == moved,
            "smaller screens keep the panel accessible without overwriting its preferred position");
    }
}
