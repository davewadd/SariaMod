using SariaMod.Items.Sapphire;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using System.Runtime.CompilerServices;

namespace SariaMod.Diagnostics
{
    public sealed class WaterBallLiquidDiagnostics : ModSystem
    {
        private bool wasInside;
        private int samples;
        private static int buoyancySamples, lightSamples, reactionSamples, heatSamples;
        private static Point lastLight;
        private sealed class SariaSample { internal int Count, State; }
        private static readonly ConditionalWeakTable<Projectile, SariaSample> sariaSamples = new();

        public override void OnWorldLoad()
        { wasInside = false; samples = buoyancySamples = lightSamples = reactionSamples = heatSamples = 0; lastLight = new Point(-1, -1); sariaSamples.Clear(); }

        internal static void ObserveHeatProtection(Terraria.Entity entity, bool prevented)
        {
            if (heatSamples++ >= 12) return;
            SariaDebug.LogSilent("WaterBallNativeLiquid",
                $"Liquid heat protection: entity={entity.GetType().Name}, position={entity.position}, prevented={prevented}; Burning2 uses native submersion depth.");
        }

        internal static void ObserveSariaSwimming(Projectile projectile, bool shoulders, bool grounded, bool swimming)
        {
            bool field = WaterBallLiquidSystem.Intersects(projectile.position, projectile.width, projectile.height);
            if (!sariaSamples.TryGetValue(projectile, out SariaSample sample))
            {
                if (!field) return;
                sample = sariaSamples.GetOrCreateValue(projectile);
            }
            int state = (field ? 1 : 0) | (projectile.wet ? 2 : 0) | (shoulders ? 4 : 0)
                | (grounded ? 8 : 0) | (swimming ? 16 : 0) | (projectile.lavaWet ? 32 : 0);
            if (sample.Count >= 12 || (sample.Count > 0 && sample.State == state)) return;
            sample.Count++; sample.State = state;
            SariaDebug.LogSilent("WaterBallNativeLiquid",
                $"Saria water transition: identity={projectile.identity}, owner={projectile.owner}, viewer={Main.myPlayer}, field={field}, wet={projectile.wet}, lava={projectile.lavaWet}, shoulders={shoulders}, grounded={grounded}, swimming={swimming}, frame={projectile.frame}, position={projectile.position}.");
        }

        internal static void ObserveBuoyancy(Vector2 position, int width, int height, bool wet, float surfaceTarget)
        {
            if (buoyancySamples >= 6 || !float.IsFinite(surfaceTarget)
                || !WaterBallLiquidSystem.Intersects(position, width, height)) return;
            buoyancySamples++;
            SariaDebug.LogSilent("WaterBallNativeLiquid", $"Frozen buoyancy: position={position}, size={width}x{height}, wet={wet}, surfaceTarget={surfaceTarget}.");
        }

        internal static void ObserveLight(int x, int y, int type)
        {
            if (lightSamples >= 6 || lastLight == new Point(x, y)) return;
            lightSamples++; lastLight = new Point(x, y);
            SariaDebug.LogSilent("WaterBallNativeLiquid", $"Submerged light: tile={x},{y}, type={type}; emission and flame disabled, original tile retained.");
        }

        internal static void ObserveReaction(int x, int y, int liquid, int result)
        {
            if (reactionSamples++ >= 6) return;
            SariaDebug.LogSilent("WaterBallNativeLiquid", $"Water contact reaction: tile={x},{y}, liquid={liquid}, resultTile={result}, netMode={Main.netMode}.");
        }

        public override void PostUpdatePlayers()
        {
            if (Main.dedServ || Main.gameMenu || samples >= 12) return;
            Player player = Main.LocalPlayer;
            bool inside = player.active && !player.dead
                && WaterBallLiquidSystem.Intersects(player.position, player.width, player.height);
            if (inside == wasInside) return;
            wasInside = inside;
            samples++;
            SariaDebug.LogSilent("WaterBallNativeLiquid",
                $"inside={inside}, wet={player.wet}, honey={player.honeyWet}, lava={player.lavaWet}, head={Collision.DrownCollision(player.position, player.width, player.height, player.gravDir)}, breath={player.breath}, breathCD={player.breathCD}, gills={player.gills}, merman={player.merman}, flipper={player.accFlipper}, waterWalk={player.waterWalk}; shared native water queries active.");
        }
    }
}
