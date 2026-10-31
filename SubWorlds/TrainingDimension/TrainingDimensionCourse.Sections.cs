using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria.ID;

namespace SariaMod.SubWorlds
{
    internal sealed record TrainingDimensionEncounterSpawn(int DelayTicks, int Type, int X, int Y,
        DerpyRodAIMode Mode, string Kind);

    internal static partial class TrainingDimensionCourse
    {
        internal static Vector2 SectionStart(int index)
        {
            (int X, int Y)? fixedStart = index switch
            {
                <= 0 => (2328, 228),
                1 => (2470, 228),
                2 => (2615, 228),
                3 => (2470, 228),
                4 => (330, 228),
                26 => (3428, 231),
                27 => (3487, 234),
                28 => (3510, 240),
                29 => (3524, 232),
                30 => (3550, 229),
                31 => (3488, 233),
                32 => (3550, 229),
                33 => (3488, 233),
                34 => (838, 228),
                95 => (2644, 228),
                96 => (2780, 218),
                97 => (2644, 228),
                98 => (2784, 218),
                99 => (2810, 228),
                100 => (2810, 228),
                101 => (2890, 228),
                102 => (2890, 228),
                103 => (2970, 228),
                104 => (2970, 228),
                105 => (3090, 228),
                106 => (3180, 244),
                107 => (3272, 216),
                108 => (3320, 248),
                109 => (3350, 286),
                110 => (3418, 231),
                111 => (3478, 231),
                112 => (3550, 229),
                113 => (3710, 230),
                114 => (3850, 230),
                115 => (3180, 244),
                116 => (3428, 231),
                117 => (2644, 228),
                118 => (2970, 228),
                _ => null
            };
            if (fixedStart.HasValue) return Point(fixedStart.Value.X, fixedStart.Value.Y);
            if (index == 65) return Point(1247, 287);
            if (index == 75) return Point(1364, 159);
            if (index == 79) return Point(1531, 288);
            if (index == 92) return Point(1470, 272);
            if (index == 94) return Point(1184, 281);
            var previous = TrainingDimensionSession.Exercises[Math.Min(index - 1, TrainingDimensionSession.Exercises.Length - 1)];
            return Point(previous.X, previous.Y);
        }

        internal static Rectangle SectionBounds(int index)
        {
            index = Math.Clamp(index, 0, TrainingDimensionSession.Exercises.Length - 1);
            Vector2 start = SectionStart(index);
            var exercise = TrainingDimensionSession.Exercises[index];
            Vector2 end = Point(exercise.X, exercise.Y);
            int left = Math.Max(220 * 16, (int)Math.Min(start.X, end.X) - 28 * 16);
            int top = Math.Max(80 * 16, (int)Math.Min(start.Y, end.Y) - 25 * 16);
            int right = Math.Min((Width - 160) * 16, (int)Math.Max(start.X, end.X) + 28 * 16);
            int bottom = Math.Min(406 * 16, (int)Math.Max(start.Y, end.Y) + 20 * 16);
            return new Rectangle(left, top, right - left, bottom - top);
        }

        internal static IReadOnlyList<TrainingDimensionEncounterSpawn> EncounterPlan(int exerciseIndex) => exerciseIndex switch
        {
            22 => new[]
            {
                new TrainingDimensionEncounterSpawn(180, NPCID.BlueSlime, 681, 228, DerpyRodAIMode.Aggressive, "approaching-left")
            },
            23 => new[]
            {
                new TrainingDimensionEncounterSpawn(180, NPCID.Zombie, 746, 228, DerpyRodAIMode.Aggressive, "unreachable-behind-wall"),
                new TrainingDimensionEncounterSpawn(420, NPCID.Harpy, 766, 206, DerpyRodAIMode.Aggressive, "distant-ranged-approach")
            },
            24 => new[]
            {
                new TrainingDimensionEncounterSpawn(180, NPCID.BlueSlime, 709, 228, DerpyRodAIMode.Aggressive, "approaching-left"),
                new TrainingDimensionEncounterSpawn(420, NPCID.Harpy, 766, 211, DerpyRodAIMode.Aggressive, "approaching-right-above"),
                new TrainingDimensionEncounterSpawn(660, NPCID.Wraith, 754, 226, DerpyRodAIMode.Aggressive, "wall-crossing-threat")
            },
            _ => Array.Empty<TrainingDimensionEncounterSpawn>()
        };
    }
}
