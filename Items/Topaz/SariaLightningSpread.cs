using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Utilities;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// Carries a finished strike over to the enemies bundled up around those it hit: whoever
    /// touches a struck enemy is zapped, and passes it on to the next. Calculation only.
    /// </summary>
    internal static class SariaLightningSpread
    {
        private const float JagStep = 10f;
        private const float JagWidth = 5f;

        internal readonly struct Struck
        {
            internal readonly Rectangle Hitbox;
            internal readonly int Body;

            // Taken before the damage, which may kill it.
            internal Struck(NPC npc)
            {
                Hitbox = npc.Hitbox;
                Body = SariaElectricity.BodyOf(npc);
            }
        }

        internal static List<(int npc, Vector2[] spark)> Find(List<Struck> struck, UnifiedRandom random)
        {
            var zapped = new List<(int, Vector2[])>();
            var bodies = new HashSet<int>();
            foreach (Struck hit in struck) bodies.Add(hit.Body);
            var bundle = new Queue<Rectangle>();
            foreach (Struck hit in struck) bundle.Enqueue(hit.Hitbox);
            while (bundle.TryDequeue(out Rectangle from))
            {
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC npc = Main.npc[i];
                    if (!npc.active || !npc.CanBeChasedBy() || !npc.Hitbox.Intersects(from) || !bodies.Add(SariaElectricity.BodyOf(npc))) continue;
                    zapped.Add((i, SariaLightningArc.Jag(new[] { from.Center.ToVector2(), npc.Center }, random, JagStep, JagWidth)));
                    bundle.Enqueue(npc.Hitbox);
                }
            }
            return zapped;
        }
    }
}
