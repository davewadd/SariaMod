using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class WaterSummonDiagnostics
    {
        private sealed class SampleCount
        {
            internal int Pulses;
            internal int ExpirationTicks;
            internal int Crossings;
            internal int LiquidJoins;
            internal bool BackgroundRecorded;
            internal bool ForegroundRecorded;
            internal ulong BackgroundFrame;
            internal ulong ForegroundFrame;
        }

        private static readonly ConditionalWeakTable<Projectile, SampleCount> samples = new();
        private static int nativeLiquidSamples;
        private static int rippleMaskSamples;
        private static int pulseRippleSamples;
        private static int bodyWaveSamples;

        internal static void RecordBodyWaveSuppression(Terraria.Entity entity)
        {
            if (++bodyWaveSamples > 6) return;
            SariaDebug.LogSilent("WaterSummonBodyWaves", $"entity={entity.GetType().Name}, center={entity.Center}, velocity={entity.velocity}; repeated native body stamp suppressed inside summon field, boundary and pulse waves retained.");
        }

        internal static void RecordPulseRipple(Projectile pulse, int lifetime)
        {
            if (++pulseRippleSamples > 4) return;
            SariaDebug.LogSilent("WaterSummonRipples", $"Pulse front started: identity={pulse.identity}, center={pulse.Center}, visualLifetime={lifetime}, damageLifetime={pulse.timeLeft}; continuous feathered wave strip follows the bubble edge, no overlapping circular stamps.");
        }

        internal static void RecordPulseRippleReset(int count)
        {
            if (count == 0) return;
            SariaDebug.LogSilent("WaterSummonRipples", $"World/mod exit cleared {count} pulse emitters; an in-progress draw uses its value snapshot and graphics cleanup runs on the main thread.");
        }

        internal static void RecordRippleHook()
        {
            rippleMaskSamples = 0;
            SariaDebug.LogSilent("WaterSummonRipples", "Native water screen mask hook installed; native wave quality and simulation retained.");
        }

        internal static void RecordRippleMask(int count, int width, int height)
        {
            if (++rippleMaskSamples > 3) return;
            SariaDebug.LogSilent("WaterSummonRipples", $"Native distortion mask composed: fields={count}, size={width}x{height}, waveQuality={Main.WaveQuality}, waterOrigin={Main.sceneWaterPos}.");
        }

        internal static void RecordNativeLiquidHooks(bool legacy, int count)
        {
            nativeLiquidSamples = 0;
            SariaDebug.LogSilent("WaterSummonLiquidJoin", $"native surface hook installed: legacy={legacy}, draws={count}; all style slots use their own liquid artwork.");
        }

        internal static void RecordNativeLiquidSurface(int type, Rectangle source, Vector2 world, bool legacy)
        {
            if (++nativeLiquidSamples > 4) return;
            SariaDebug.LogSilent("WaterSummonLiquidJoin", $"native surface blended: type={type}, source={source}, position={world}, legacy={legacy}.");
        }

        internal static void RecordCore(Projectile core)
            => SariaDebug.LogSilent("WaterSummonLayout",
                $"core owner={core.owner}, identity={core.identity}, center={core.Center}, size={core.width}x{core.height}, scale={core.scale}; native WaterBall world layers.");

        internal static void RecordField(Projectile field, Projectile core)
        {
            samples.Remove(field);
            SariaDebug.LogSilent("WaterSummonLayout",
                $"field owner={field.owner}, identity={field.identity}, core={core.identity}, center={field.Center}, targetScale={field.ai[1]}; native water, three caustic layers, dust-paced growth=64 ticks after 2 tick delay, local edge ripples, stable body.");
        }

        internal static void RecordUnsummon(Projectile projectile)
            => SariaDebug.LogSilent("WaterSummonLifecycle",
                $"burst type={projectile.ModProjectile?.GetType().Name}, owner={projectile.owner}, identity={projectile.identity}, scale={projectile.scale}, duration=62 ticks.");

        internal static void RecordContinuousField(Projectile field, bool foreground)
        {
            SampleCount sample = samples.GetOrCreateValue(field);
            if (foreground) sample.ForegroundFrame = Main.GameUpdateCount;
            else sample.BackgroundFrame = Main.GameUpdateCount;
            if (foreground ? sample.ForegroundRecorded : sample.BackgroundRecorded) return;
            if (foreground) sample.ForegroundRecorded = true;
            else sample.BackgroundRecorded = true;
            SariaDebug.LogSilent("WaterSummonFieldDraw",
                $"identity={field.identity}, foreground={foreground}, radius={field.scale * 28f}; native liquid edge sprite, two overlapping six-second blue body cycles, caustics 56-84 pixels using 52-pixel source with blended frames and staggered fades, flips and shared flow, main alpha=0.72, foreground tint=0.17.");
        }

        internal static void RecordFieldProgress(Projectile field, int age)
        {
            if (age != 3 && age != 66 && age != 360 && age != 720) return;
            SampleCount sample = samples.GetOrCreateValue(field);
            SariaDebug.LogSilent("WaterSummonFieldProgress",
                $"identity={field.identity}, age={age}, active={field.active}, radius={field.scale * 28f}, targetRadius={field.ai[1] * 28f}, backgroundDrawn={sample.BackgroundRecorded}, foregroundDrawn={sample.ForegroundRecorded}, lastBackFrame={sample.BackgroundFrame}, lastFrontFrame={sample.ForegroundFrame}, now={Main.GameUpdateCount}.");
        }

        internal static void RecordExpirationTick(WaterSummon core)
        {
            Projectile projectile = core.Projectile;
            SampleCount sample = samples.GetOrCreateValue(projectile);
            int tick = ++sample.ExpirationTicks;
            if (tick != 1 && tick != 28 && tick != 62)
                return;
            SariaDebug.LogSilent("WaterSummonLifecycle",
                $"expiration identity={projectile.identity}, localTick={tick}, numUpdates={projectile.numUpdates}, extraUpdates={projectile.extraUpdates}, burst={core.IsExpirationFinalPhase}, complete={core.IsExpirationComplete}, active={projectile.active}.");
        }

        internal static void RecordSurfaceCrossing(Projectile field, Vector2 point, float width, float amplitude, int droplets)
        {
            if (++samples.GetOrCreateValue(field).Crossings > 3) return;
            SariaDebug.LogSilent("WaterSummonSurface",
                $"identity={field.identity}, point={point}, rippleWidth={width}, amplitude={amplitude}, droplets={droplets}; localized crossing, stable field.");
        }

        internal static void RecordPulse(Projectile core, int pulseSlot, Vector2 requestedCenter)
        {
            SampleCount count = samples.GetOrCreateValue(core);
            if (++count.Pulses > 3)
                return;
            Projectile pulse = Main.projectile.IndexInRange(pulseSlot) ? Main.projectile[pulseSlot] : null;
            SariaDebug.LogSilent("WaterSummonLayout",
                $"pulse core={core.identity}, coreCenter={core.Center}, requested={requestedCenter}, actual={pulse?.Center}, offset={requestedCenter - core.Center}, expectedOffset=(5,-2).");
        }

        internal static void RecordLiquidOverlap(Projectile field, bool overlapping, int maskSize)
        {
            if (++samples.GetOrCreateValue(field).LiquidJoins > 4) return;
            SariaDebug.LogSilent("WaterSummonLiquidJoin",
                $"identity={field.identity}, overlap={overlapping}, center={field.Center}, mask={maskSize}x{maskSize}; local rim fade, retained body and caustics, shared back/front mask.");
        }
    }
}
