using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Performance;

namespace SariaMod.SubWorlds
{
    public sealed partial class TrainingDimensionSession
    {
        internal sealed record Section(string Objective, int First, int Last);

        // Exercises remain the individual destinations, including their form and encounter IDs.
        // A section follows all of its destinations without resetting the actor or her Follow trail.
        internal static readonly Section[] Sections =
        {
            new("Runway: pace changes and turns", 0, 3),
            new("Climb the steps", 4, 4),
            new("Uneven ground", 5, 5),
            new("Doorway and low ceiling", 6, 7),
            new("Platforms and lower tunnel", 8, 10),
            new("Pillars and raised openings", 11, 14),
            new("House: chests and table", 15, 17),
            new("Leave, wait, and set off again", 18, 21),
            new("Approaching slime", 22, 22),
            new("Distant and unreachable enemies", 23, 23),
            new("Wraith and mixed threats", 24, 25),
            new("Water form: complete pond route", 26, 29),
            new("First form: pond and dry bank", 30, 31),
            new("Fire form: pond and dry bank", 32, 33),
            new("Cabin approach and bookcase", 34, 39),
            new("Cabin: upper floors and attic", 40, 43),
            new("Outside ledges to reading house", 44, 51),
            new("Cabin return and music box", 52, 56),
            new("L-shaped tunnel and shafts", 57, 63),
            new("Castle entrance to library", 64, 68),
            new("Castle rooms and high tower", 69, 74),
            new("Tower descent to bridge", 75, 80),
            new("Cross the remaining bridge", 81, 84),
            new("Lower gallery and supports", 85, 91),
            new("Library and workshop music box", 92, 93),
            new("Return through the L-tunnel", 94, 94),
            new("Hillside climb and descent", 95, 96),
            new("High edge and controlled drop", 97, 98),
            new("Small, medium, and broad gaps", 99, 104),
            new("High ledges and long descent", 105, 108),
            new("Recover from the catch floor", 109, 109),
            new("Natural shore and pond crossing", 110, 111),
            new("Far shore: pace and return", 112, 114),
            new("Narrow high ledge", 115, 115),
            new("Pond crossing and rest", 116, 116),
            new("Hillside edge and safe footing", 117, 117),
            new("Broad gap and final landing", 118, 118)
        };

        internal static int SectionIndex { get; private set; }
        internal static int CheckpointNumber => Index - Sections[SectionIndex].First + 1;
        internal static int CheckpointCount => Sections[SectionIndex].Last - Sections[SectionIndex].First + 1;

        private static int FindSection(int exercise) => Array.FindIndex(Sections,
            section => exercise >= section.First && exercise <= section.Last);

        private static int CheckpointWait(int exercise) => exercise switch
        {
            // Keep intentional resting, interaction and encounter time. Travel destinations
            // are checkpoints, so merely reaching another pillar or corridor adds no wait.
            1 or 15 or 16 or 17 or 19 or 20 or 22 or 23 or 24 or 34 or 39 or 43 or 46
                or 51 or 52 or 53 or 55 or 56 or 68 or 70 or 74 or 80 or 84 or 93
                or 97 or 99 or 101 or 103 or 105 or 106 or 110 or 114 or 115 or 116
                or 117 or 118 => Exercises[exercise].Wait,
            _ => 0
        };

        private static bool CanContinueIntoSection(int section)
        {
            if (section < 0 || section >= Sections.Length) return false;
            Vector2 start = TrainingDimensionCourse.SectionStart(Sections[section].First);
            return Vector2.DistanceSquared(Dot, start) <= 32f * 32f;
        }

        private static void ContinueToNextSection(Saria saria)
        {
            int next = SectionIndex + 1;
            if (next >= Sections.Length)
            {
                End("full-run-complete");
                Status = "Full observation complete.";
            }
            else if (CanContinueIntoSection(next))
            {
                TrainingDimensionRecorder.BeginIssueSection();
                SetCheckpoint(Sections[next].First, true);
                Paused = false;
                Status = "Continuing into the next section.";
            }
            else BeginSection(next, saria);
        }
    }
}
