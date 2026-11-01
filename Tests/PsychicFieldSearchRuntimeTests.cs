using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// The pellets' closest-barrier search (Items/Strange/LocatorPelletFastPath.cs,
// FindClosestField) walks a grid of barriers when there are many. It must pick
// the same barrier as the original ascending scan: the nearest, and on a tie
// the lowest slot. Run with SARIA_FIELD_SEARCH_ONLY=1.
internal static partial class PsychicFieldRuntimeTests
{
    private static void FieldSearchRules()
    {
        var find = (Func<Vector2, int, Projectile>)typeof(LocatorPelletFastPath).GetMethod("FindClosestField", All)
            .CreateDelegate(typeof(Func<Vector2, int, Projectile>));
        var random = new UnifiedRandom(17);
        foreach (int count in new[] { 10, 60, 300 })
        {
            Reset(); GameMain.dedServ = true;
            for (int i = 0; i < count; i++)
            {
                // Some barriers share a spot, so exact ties happen.
                Vector2 position = i % 7 == 3 && i > 0
                    ? GameMain.projectile[nextSlot - 1].Center
                    : new Vector2(random.NextFloat(4000f, 26000f), random.NextFloat(4000f, 26000f));
                NewField(i % 3, position);
            }
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, ++tick);
            int mismatches = 0;
            for (int probe = 0; probe < 5000; probe++)
            {
                var center = new Vector2(random.NextFloat(0f, 30000f), random.NextFloat(0f, 30000f));
                Projectile expected = null;
                float best = float.MaxValue;
                for (int i = 0; i < GameMain.maxProjectiles; i++)
                {
                    Projectile p = GameMain.projectile[i];
                    if (!p.active || p.type != 991) continue;
                    float d = Vector2.DistanceSquared(center, p.Center);
                    if (d < best) { best = d; expected = p; }
                }
                Projectile actual = find(center, 991);
                if (!ReferenceEquals(expected, actual)) mismatches++;
            }
            Console.WriteLine($"Closest barrier search, {count} barriers: {mismatches} mismatches in 5000 probes");
            Check(mismatches == 0, $"grid search picks the same barrier as the full scan with {count} barriers");
        }
    }
}
