using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;

internal static partial class TrainingDimensionRuntimeTests
{
    private static Array CourseExercises => (Array)Feature("TrainingDimensionSession").GetField("Exercises", All).GetValue(null);
    private static Array CourseSections => (Array)Feature("TrainingDimensionSession").GetField("Sections", All).GetValue(null);
    private static int SectionLeg(object section, string name) => (int)section.GetType().GetProperty(name).GetValue(section);
    private static Vector2 CourseGoal(int index)
    {
        object exercise = CourseExercises.GetValue(index);
        return (Vector2)Call("TrainingDimensionCourse", "Point",
            (int)exercise.GetType().GetProperty("X").GetValue(exercise),
            (int)exercise.GetType().GetProperty("Y").GetValue(exercise));
    }

    private static void CheckConnectedCourseFlow(Type session, Saria actor, Projectile projectile)
    {
        object State(string name) => session.GetProperty(name, All).GetValue(null);
        void Put(string name, object value) => session.GetProperty(name, All).SetValue(null, value);
        int next = 0;
        var failures = new List<string>();
        Check(CourseSections.Length == 37 && CourseExercises.Length == 119,
            "119 original destinations are retained in 37 purposeful sections");
        foreach (object section in CourseSections)
        {
            int first = SectionLeg(section, "First"), last = SectionLeg(section, "Last");
            Check(first == next && last >= first, "grouped sections cover destinations in order without omissions or duplicates");
            next = last + 1;
            Vector2 from = (Vector2)Call("TrainingDimensionCourse", "SectionStart", first);
            for (int leg = first; leg <= last; leg++)
            {
                Vector2 goal = CourseGoal(leg);
                List<Vector2> route = SariaPathfinder.FindPath(from, goal, 2, 3, 200, true);
                if (route == null || route.Count == 0 || Vector2.DistanceSquared(route[^1], goal) > 24f * 24f)
                    failures.Add($"checkpoint {leg + 1}: {from / 16f} to {goal / 16f}");
                from = goal;
            }
        }
        Check(next == CourseExercises.Length && failures.Count == 0,
            "continuous routes reach every checkpoint with the existing 200-tile dot planner: " + string.Join("; ", failures));
        foreach (int leg in new[] { 11, 12, 13, 14, 35, 36, 37, 40, 41, 42, 47, 48, 57, 58, 59, 60, 61, 62, 63, 81, 82, 83, 85, 86, 87, 88, 89, 90, 91 })
            Check((int)Call("TrainingDimensionSession", "CheckpointWait", leg) == 0,
                "travel checkpoint adds no automatic wait: " + (leg + 1));
        foreach (int leg in new[] { 1, 15, 16, 17, 22, 23, 24, 39, 43, 46, 55, 68, 74, 80, 84, 93, 99, 101, 103 })
            Check((int)Call("TrainingDimensionSession", "CheckpointWait", leg) >= 1800,
                "purposeful waiting and encounter time remains: " + (leg + 1));

        Call("TrainingDimensionSession", "SetExercise", 11);
        Put("Paused", false); Put("CountdownTicks", 0); Put("FullRun", false);
        Put("Dot", CourseGoal(11)); Put("Tick", 720L);
        Vector2 position = projectile.position;
        var trail = (Queue<Vector2>)session.GetField("trail", All).GetValue(null);
        trail.Enqueue(new Vector2(1, 2));
        var follow = (List<Vector2>)typeof(Saria).GetField("_followPath", All).GetValue(actor);
        follow.Add(new Vector2(3, 4));
        Call("TrainingDimensionSession", "AdvanceDot", CourseGoal(11) - new Vector2(200, 0), CourseExercises.GetValue(11));
        Check((int)State("Index") == 12 && (int)State("SectionIndex") == 5 && !(bool)State("Paused")
            && !(bool)State("SectionComplete") && !(bool)State("Busy") && !(bool)State("FreezeMovement"),
            "a pillar checkpoint continues without stopping for the 120-pixel arrival radius");
        Check((Vector2)State("Dot") == CourseGoal(11) && projectile.position == position
            && (Projectile)State("Companion") == projectile && trail.Count == 1 && follow.Contains(new Vector2(3, 4))
            && (long)State("Tick") == 720 && (int)State("CountdownTicks") == 0,
            "checkpoint transitions preserve dot position, actor, Follow route, diagnostic trail and elapsed time");
        Put("Dot", CourseGoal(12));
        Call("TrainingDimensionSession", "AdvanceDot", CourseGoal(12) - new Vector2(400, 0), CourseExercises.GetValue(12));
        Check((int)State("Index") == 12, "the existing 320-pixel simulated-player catch-up limit still applies");
        Call("TrainingDimensionSession", "AdvanceDot", CourseGoal(12), CourseExercises.GetValue(12));
        Put("Dot", CourseGoal(13));
        Call("TrainingDimensionSession", "AdvanceDot", CourseGoal(13), CourseExercises.GetValue(13));
        Put("Dot", CourseGoal(14));
        Call("TrainingDimensionSession", "AdvanceDot", CourseGoal(14) - new Vector2(200, 0), CourseExercises.GetValue(14));
        Check(!(bool)State("SectionComplete"), "the end of a whole section waits for Saria to arrive");
        Call("TrainingDimensionSession", "AdvanceDot", CourseGoal(14), CourseExercises.GetValue(14));
        Check((int)State("Index") == 14 && (bool)State("Paused") && (bool)State("SectionComplete"),
            "individual-section mode stops once at the end of the whole pillar run");
        Call("TrainingDimensionSession", "MoveExercise", 1);
        Check((int)State("Index") == 15 && !(bool)State("Paused") && !(bool)State("Busy")
            && (Vector2)State("Dot") == CourseGoal(14) && (Projectile)State("Companion") == projectile,
            "Next after a finished section continues from the same actor and location when sections connect");

        Call("TrainingDimensionSession", "SetExercise", 13);
        Call("TrainingDimensionSession", "RetrySection");
        Check((int)State("Index") == 11 && (bool)State("PlacingAtStart"),
            "Retry from mid-section goes back to its first checkpoint");
        Call("TrainingDimensionFade", "Clear"); Put("Busy", false); Put("PlacingAtStart", false);
        Put("Paused", false); Put("FullRun", true);
        Call("TrainingDimensionSession", "SetExercise", 3);
        Put("Dot", CourseGoal(3));
        Call("TrainingDimensionSession", "AdvanceDot", CourseGoal(3), CourseExercises.GetValue(3));
        Check((bool)State("SectionComplete") && !(bool)State("FreezeMovement"),
            "full-run completion does not insert a freeze before continuing");
        ((ModSystem)Activator.CreateInstance(session)).PostUpdateEverything();
        Check((int)State("Index") == 4 && (bool)State("PlacingAtStart"),
            "a distant course region still uses safe fade and placement instead of an enormous connecting route");
        Call("TrainingDimensionFade", "Clear"); Put("Busy", false); Put("PlacingAtStart", false);
    }
}
