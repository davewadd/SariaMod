using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class LocatorHitVisualBudget : ModSystem
    {
        internal const int NearbyLimit = 3;
        internal const float NearbyRadius = 192f;
        private struct Entry
        {
            internal LocatorHitVisual Visual;
            internal Projectile Projectile;
            internal Vector2 Center;
            internal int Identity, Owner, Neighbors;
        }
        private static readonly Entry[] entries = new Entry[Main.maxProjectiles];
        private static int count;

        internal static bool Admit(LocatorHitVisual visual)
        {
            if (Main.dedServ) return false;
            Prune();
            Projectile projectile = visual.Projectile;
            if (!float.IsFinite(projectile.Center.X) || !float.IsFinite(projectile.Center.Y)) return false;
            Span<int> neighbors = stackalloc int[NearbyLimit];
            int nearby = 0;
            for (int i = 0; i < count; i++)
            {
                ref Entry entry = ref entries[i];
                if (ReferenceEquals(entry.Visual, visual)) return true;
                if (Vector2.DistanceSquared(entry.Center, projectile.Center) > NearbyRadius * NearbyRadius) continue;
                if (entry.Neighbors >= NearbyLimit || nearby == NearbyLimit - 1) return false;
                neighbors[nearby++] = i;
            }
            if (count == entries.Length) return false;
            for (int i = 0; i < nearby; i++) entries[neighbors[i]].Neighbors++;
            entries[count++] = new Entry { Visual = visual, Projectile = projectile, Center = projectile.Center,
                Identity = projectile.identity, Owner = projectile.owner, Neighbors = nearby + 1 };
            return true;
        }

        private static void Prune()
        {
            for (int i = count - 1; i >= 0; i--)
            {
                Entry entry = entries[i];
                Projectile p = entry.Projectile;
                if (p.active && p.timeLeft > 0 && p.identity == entry.Identity && p.owner == entry.Owner
                    && ReferenceEquals(p.ModProjectile, entry.Visual)
                    && (uint)p.whoAmI < Main.projectile.Length && ReferenceEquals(Main.projectile[p.whoAmI], p)) continue;
                Remove(i);
            }
        }

        internal static void Release(LocatorHitVisual visual)
        {
            for (int i = count - 1; i >= 0; i--)
                if (ReferenceEquals(entries[i].Visual, visual)) { Remove(i); return; }
        }

        private static void Remove(int index)
        {
            Entry removed = entries[index];
            removed.Visual.ReleaseDust();
            for (int i = 0; i < count; i++)
                if (i != index && Vector2.DistanceSquared(entries[i].Center, removed.Center) <= NearbyRadius * NearbyRadius)
                    entries[i].Neighbors--;
            entries[index] = entries[--count];
            entries[count] = default;
        }

        internal static void Clear()
        {
            while (count > 0) Remove(count - 1);
        }
        public override void PostUpdateProjectiles() => Prune();
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload() => Clear();
    }
}
