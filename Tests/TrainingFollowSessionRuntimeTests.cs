using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.SubWorlds;
using Terraria;
using Terraria.IO;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class TrainingDimensionRuntimeTests
{
    private static void CheckFollowSessionNavigation()
    {
        Type session = Feature("TrainingDimensionSession"), travel = Feature("TrainingDimensionTravel");
        Type visitType = travel.GetNestedType("Visit", All);
        Type content = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true);
        PropertyInfo fairyContent = content.MakeGenericType(typeof(FairyPlayer)).GetProperty("Instance", All);
        PropertyInfo sariaContent = content.MakeGenericType(typeof(Saria)).GetProperty("Instance", All);
        PropertyInfo trainingContent = content.MakeGenericType(typeof(TrainingDimensionPlayer)).GetProperty("Instance", All);
        object oldFairy = fairyContent.GetValue(null), oldSaria = sariaContent.GetValue(null), oldTraining = trainingContent.GetValue(null);
        object oldVisit = travel.GetField("visit", All).GetValue(null), oldOwner = Feature("TrainingDimensionWorld").GetProperty("Owner", All).GetValue(null);
        Player oldPlayer = GameMain.LocalPlayer;
        Projectile[] oldProjectiles = GameMain.projectile;
        WorldFileData oldWorld = GameMain.ActiveWorldFileData;
        bool oldMenu = GameMain.gameMenu, oldPaused = GameMain.gamePaused;
        object State(string name) => session.GetProperty(name, All).GetValue(null);
        void Put(string name, object value) => session.GetProperty(name, All).SetValue(null, value);
        void Field(string name, object value) => session.GetField(name, All).SetValue(null, value);
        try
        {
            Call("TrainingDimensionSession", "End", "navigation-fixture");
            Console.WriteLine($"Navigation fixture: initial gameMenu={oldMenu}, paused={oldPaused}; entering active-world updates.");
            GameMain.gameMenu = GameMain.gamePaused = false;
            var player = new Player { active = true, whoAmI = 0 };
            var fairy = new FairyPlayer { LinkCable = false };
            var training = new TrainingDimensionPlayer(); training.Initialize();
            PropertyInfo index = typeof(ModPlayer).GetProperty("Index", All);
            index.SetValue(training, Convert.ChangeType(1, index.PropertyType));
            typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
            typeof(ModPlayer).GetProperty("Entity", All).SetValue(training, player);
            typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy, training });
            fairyContent.SetValue(null, fairy); trainingContent.SetValue(null, training);
            GameMain.player[0] = player;
            var actor = new Saria { CanMove = 1 };
            var projectile = new Projectile { active = true, owner = 0, type = 100, width = 48, height = 78, spriteDirection = 1 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(actor, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, actor);
            sariaContent.SetValue(null, actor);
            GameMain.projectile = Enumerable.Range(0, oldProjectiles.Length).Select(_ => new Projectile()).ToArray();
            GameMain.projectile[0] = projectile;
            Guid owner = Guid.NewGuid();
            object visit = Activator.CreateInstance(visitType, true);
            visitType.GetField("Owner", All).SetValue(visit, owner);
            travel.GetField("visit", All).SetValue(null, visit);
            Feature("TrainingDimensionWorld").GetProperty("Owner", All).SetValue(null, owner);
            new WorldFileData((string)Call("TrainingDimensionStorage", "WorldPath", owner), false).SetAsActive();
            Call("TrainingDimensionSession", "SetExercise", 5);
            Put("Started", true); Put("FullRun", true); Field("activeSaria", actor);

            foreach (int direction in new[] { 1, -1 })
            {
                int previous = (int)State("SectionIndex");
                Call("TrainingDimensionSession", "MoveExercise", direction);
                Check((int)State("SectionIndex") == previous + direction && (bool)State("Started")
                    && (bool)State("Observing") && (bool)State("FullRun") && (bool)State("PlacingAtStart"),
                    "Next and Previous preserve observation and full-run mode while queuing the selected fixed start");
                Check((Vector2)State("Dot") == (Vector2)Call("TrainingDimensionCourse", "SectionStart", (int)State("Index")),
                    "section navigation resets the simulated player to the matching start");
                Call("TrainingDimensionFade", "Clear"); Put("Busy", false); Put("PlacingAtStart", false);
            }
            Call("TrainingDimensionSession", "RetrySection");
            Check((int)State("Index") == 5 && (bool)State("FullRun") && (bool)State("PlacingAtStart"),
                "Retry repeats the current section without losing full-run mode");
            Call("TrainingDimensionFade", "Clear"); Put("Busy", false); Put("PlacingAtStart", false);
            Put("Dot", CourseGoal(5));
            Put("SectionComplete", true); Put("Paused", true);
            ((ModSystem)Activator.CreateInstance(session)).PostUpdateEverything();
            Console.WriteLine($"Full-run continuation: section={State("Index")}, started={State("Started")}, placing={State("PlacingAtStart")}, ready={State("ControlsReady")}, status={State("Status")}");
            Check((int)State("Index") == 6 && !(bool)State("PlacingAtStart") && !(bool)State("FreezeMovement"),
                "adjacent completed full-run sections continue without placement, countdown or freezing");
            CheckConnectedCourseFlow(session, actor, projectile);
            Call("TrainingDimensionSession", "End", "navigation-stop");
            Check(!(bool)State("Started") && !(bool)State("Observing") && !(bool)State("PlacingAtStart"),
                "Stop cancels section continuation and returns control");
        }
        finally
        {
            Call("TrainingDimensionSession", "End", "navigation-cleanup");
            GameMain.player[0] = oldPlayer; GameMain.projectile = oldProjectiles;
            fairyContent.SetValue(null, oldFairy); sariaContent.SetValue(null, oldSaria); trainingContent.SetValue(null, oldTraining);
            travel.GetField("visit", All).SetValue(null, oldVisit);
            Feature("TrainingDimensionWorld").GetProperty("Owner", All).SetValue(null, oldOwner);
            oldWorld?.SetAsActive();
            GameMain.gameMenu = oldMenu; GameMain.gamePaused = oldPaused;
        }
    }
}
