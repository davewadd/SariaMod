using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class LocatorPelletVisualBudget : ModSystem
    {
        internal const int FullEmissionPellets = 100;
        private const float ViewMargin = 96f;
        private struct Emitter
        {
            internal Projectile Projectile;
            internal int Identity, Owner;
            internal float Lightning, Triangle;
        }

        private static readonly Emitter[] emitters = new Emitter[Main.maxProjectiles];
        // Swarm pellets (PsychicPelletSwarm.cs) are keyed by swarm slot and
        // handle (slot + generation) instead of a projectile.
        private struct SwarmEmitter
        {
            internal int Handle;
            internal float Lightning, Triangle, Shimmer;
        }
        private static readonly SwarmEmitter[] swarmEmitters = new SwarmEmitter[PsychicPelletSwarm.Capacity];
        private static ulong countTick = ulong.MaxValue;
        private static int visiblePellets;
        // Visible pellets plus swarm pellets in the band out to EmissionMargin,
        // where pellets still make shapes (AdmitSwarm).
        private static int emittingPellets;
        private static Vector2 viewMinimum, viewMaximum;

        internal static int VisiblePellets
        {
            get { Refresh(); return visiblePellets; }
        }

        internal static bool Admit(Projectile projectile, bool lightning)
        {
            Refresh();
            if (visiblePellets <= FullEmissionPellets || !IsVisible(projectile)) return true;
            if ((uint)projectile.whoAmI >= emitters.Length) return true;
            ref Emitter emitter = ref emitters[projectile.whoAmI];
            if (!ReferenceEquals(emitter.Projectile, projectile)
                || emitter.Identity != projectile.identity || emitter.Owner != projectile.owner)
            {
                uint seed = unchecked((uint)projectile.identity * 747796405u
                    + (uint)projectile.owner * 2891336453u + (uint)projectile.whoAmI * 277803737u);
                emitter = new Emitter { Projectile = projectile, Identity = projectile.identity,
                    Owner = projectile.owner, Lightning = Phase(seed), Triangle = Phase(seed ^ 0x9e3779b9u) };
            }
            ref float credit = ref (lightning ? ref emitter.Lightning : ref emitter.Triangle);
            credit += FullEmissionPellets / (float)visiblePellets;
            if (credit < 1f) return false;
            credit -= 1f;
            return true;
        }

        // Same credit as Admit(Projectile) for a swarm pellet. A new handle in a
        // slot (a new pellet) gets fresh hashed phases, as a new projectile does.
        // Limiter per number of active pellets (the user, 2026-11-01, barrier
        // fights): every swarm pellet that makes shapes shares the shapes of
        // FullEmissionPellets, including those just outside the view. Those
        // used to skip the budget, which let hundreds of extra shapes live
        // around a screen full of barriers. Up to FullEmissionPellets nothing
        // changes.
        internal static bool AdmitSwarm(int swarmSlot, int swarmHandle, Vector2 pelletPosition, bool lightning)
            => AdmitSwarmEffect(swarmSlot, swarmHandle, lightning ? SwarmEffect.Lightning : SwarmEffect.Triangle);

        // The loose shimmer sparkles beside a swarm pellet's tail
        // (LocatorShimmerVisuals.UpdateSwarm) share the same limiter. Each
        // pellet made one every 4 to 6 ticks with no limit, about 2000 live
        // sparkles with 1000 pellets around barriers (recording
        // 20261101-091759), each updated, drawn and lit every tick until the
        // dust pool's half capacity refused more. Up to FullEmissionPellets
        // nothing changes.
        internal static bool AdmitSwarmShimmer(int swarmSlot, int swarmHandle)
            => AdmitSwarmEffect(swarmSlot, swarmHandle, SwarmEffect.Shimmer);

        private enum SwarmEffect { Lightning, Triangle, Shimmer }

        private static bool AdmitSwarmEffect(int swarmSlot, int swarmHandle, SwarmEffect effect)
        {
            Refresh();
            if (emittingPellets <= FullEmissionPellets) return true;
            if ((uint)swarmSlot >= swarmEmitters.Length) return true;
            ref SwarmEmitter emitter = ref swarmEmitters[swarmSlot];
            if (emitter.Handle != swarmHandle)
            {
                uint seed = unchecked((uint)swarmHandle * 747796405u + (uint)swarmSlot * 277803737u);
                emitter = new SwarmEmitter { Handle = swarmHandle, Lightning = Phase(seed),
                    Triangle = Phase(seed ^ 0x9e3779b9u), Shimmer = Phase(seed ^ 0x85ebca6bu) };
            }
            ref float credit = ref (effect == SwarmEffect.Lightning ? ref emitter.Lightning
                : ref (effect == SwarmEffect.Triangle ? ref emitter.Triangle : ref emitter.Shimmer));
            credit += FullEmissionPellets / (float)emittingPellets;
            if (credit < 1f) return false;
            credit -= 1f;
            return true;
        }

        private static float Phase(uint seed)
        {
            seed ^= seed >> 16;
            seed = unchecked(seed * 0x7feb352du);
            seed ^= seed >> 15;
            seed = unchecked(seed * 0x846ca68bu);
            seed ^= seed >> 16;
            return (seed >> 8) * (1f / 16777216f);
        }

        private static bool IsVisible(Projectile projectile) => projectile.position.X <= viewMaximum.X
            && projectile.position.Y <= viewMaximum.Y && projectile.position.X + projectile.width >= viewMinimum.X
            && projectile.position.Y + projectile.height >= viewMinimum.Y;

        private static void Refresh()
        {
            if (countTick == Main.GameUpdateCount) return;
            countTick = Main.GameUpdateCount;
            visiblePellets = 0;
            emittingPellets = 0;
            if (Main.dedServ) return;
            Vector2 screen = new Vector2(Main.screenWidth, Main.screenHeight);
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 size = screen / new Vector2(Math.Max(.01f, zoom.X), Math.Max(.01f, zoom.Y));
            viewMinimum = Main.screenPosition + (screen - size) * .5f - new Vector2(ViewMargin);
            viewMaximum = viewMinimum + size + new Vector2(ViewMargin * 2f);
            if (Main.projectile == null) return;
            for (int i = 0; i < Math.Min(Main.maxProjectiles, Main.projectile.Length); i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile is { active: true } && projectile.ModProjectile is LocatorPellet && IsVisible(projectile))
                    visiblePellets++;
            }
            // Swarm pellets count too, so emission and tail detail scale the same.
            Vector2 band = new Vector2(LocatorPelletFastPath.EmissionMargin - ViewMargin);
            visiblePellets += PsychicPelletSwarm.CountVisible(viewMinimum, viewMaximum,
                viewMinimum - band, viewMaximum + band, out int swarmBand);
            emittingPellets = visiblePellets + swarmBand;
        }

        private static void Clear()
        {
            countTick = ulong.MaxValue;
            visiblePellets = 0;
            emittingPellets = 0;
            Array.Clear(emitters, 0, emitters.Length);
            Array.Clear(swarmEmitters, 0, swarmEmitters.Length);
        }
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload() => Clear();
    }
}
