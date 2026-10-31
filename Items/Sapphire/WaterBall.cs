using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Generic;
using System;
using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Dusts;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using SariaMod;

namespace SariaMod.Items.Sapphire
{
    public class WaterBall : CircularHitboxProjectile
    {
        private const int FrameSpeed = 15;
        private const int StartupFrameSpeed = 8;
        private const int StartupPhaseTicks = 60;
        private const int StartupFormationTicks = 12;
        private const int SariaWaterBallLaunchFrame = 51;
        private const float StartupFlag = 1f;
        private const float StartupStartingScale = 1.12f;
        private const float StartupEndingScale = 1f;
        private const float StartupStartingOpacity = 0.12f;
        internal const int LifetimeTicks = 20 * 60;
        private const int DropletSpawnInterval = 24;
        private const int MaximumAttachedDroplets = 4;
        private const float LightPulseSpeed = 0.08f;
        private const float EdgeWaveSpeed = 0.012f;
        private const float EdgeWaveWidth = 0.09f;
        private const float EdgeWaveOffset = 4.5f;
        private const int EdgeWaveRippleCount = 3;
        private const float WaveSpeedReference = 8f;
        private const float WaveSpeedStrength = 0.35f;
        private const int NpcOccupantKeyOffset = 100000;
        private const int ProjectileOccupantKeyOffset = 200000;
        private const float DisturbanceDecay = 0.91f;
        private const float DisturbancePhaseStep = 0.55f;
        private const float DisturbancePerTransition = 0.75f;
        private const float MaximumDisturbanceStrength = 1.6f;
        private const float DisturbanceWaveStrength = 1.4f;
        private const float DisturbanceEdgeOffset = 8f;
        private const float DisturbanceCenterJitter = 2.5f;
        private const float DisturbanceSpeedStrength = 0.45f;
        private const float MaximumDisturbanceSpeedFactor = 2.5f;
        private const int MaximumTransitionSplashDroplets = 8;
        private const int TransitionSplashDropletsPerEvent = 3;
        private const int IceParticleSpawnInterval = 8;
        private const int ExpirationSwellStartTick = 5;
        internal const float ImageRadius = 28f;
        internal const float HitboxRadius = 28f;
        internal const int ProjectileSize = 88;
        private readonly List<WaterBallDropletVisual> dropletVisuals = new List<WaterBallDropletVisual>(MaximumAttachedDroplets);
        private readonly List<WaterBallSplashDropletVisual> transitionSplashDroplets =
            new List<WaterBallSplashDropletVisual>(MaximumTransitionSplashDroplets);
        private WaterBallExpirationVisual expirationVisual;
        private HashSet<int> occupiedEntities = new HashSet<int>();
        private HashSet<int> nextOccupiedEntities = new HashSet<int>();
        private int nextDropletSpawnTick = DropletSpawnInterval;
        private int nextDropletSequence;
        private int nextTransitionSplashSequence;
        private int iceParticleTimer;
        private int iceParticlePhase = -1;
        private bool spawnSnowParticleNext;
        private float disturbanceStrength;
        private float disturbancePhase;
        private bool expirationStarted;
        private int expirationTimer;
        private bool expirationBurstStarted;
        private bool expirationDrawDiagnosticLogged;
        private WaterBallStartupVisual startupVisual;
        private int startupTimer;
        private bool startupActive;
        private bool visualLayersCreated;

        internal float VisualDisturbanceStrength => disturbanceStrength;

        internal float VisualDisturbancePhase => disturbancePhase;

        internal bool IsExpiring => expirationStarted;

        internal bool IsExpirationFinalPhase => expirationBurstStarted;

        internal bool IsExpirationComplete => expirationStarted
            && expirationTimer >= WaterBallExpirationVisual.LifetimeTicks;

        internal bool IsStarting => startupActive;

        protected virtual bool IsIceImbued => false;

        protected virtual Color FullyLitTint => Color.White;

        /// <summary>
        /// Active lifetime used by the WaterBall lifecycle. Specialized balls
        /// can shorten or extend this without having the base startup and
        /// release transitions restore the default lifetime.
        /// </summary>
        protected virtual int ActiveLifetimeTicks => LifetimeTicks;

        protected virtual bool UsesStartupAnimation => true;

        protected virtual bool UsesStationaryFormation => false;

        protected virtual bool UsesExpirationAnimation => true;

        protected virtual bool ReactsToEntityTransitions => true;

        protected virtual bool UsesWaterBallVisualLayers => true;

        protected virtual bool UsesWaterBallDroplets => true;

        protected virtual int VisualAgeTicks => ActiveLifetimeTicks - Projectile.timeLeft;

        protected virtual float VisualOpacityMultiplier => 1f;

        internal virtual bool IsWaterActive => Projectile.scale > 0f && !IsStarting && !IsExpiring;

        protected virtual Texture2D GetVisualTexture(Projectile layer)
            => TextureAssets.Projectile[layer.type].Value;

        internal float VisualScale => startupActive
            ? GetStartupVisualScale()
            : Projectile.scale;

        internal float VisualOpacity => VisualOpacityMultiplier * (startupActive
            ? GetStartupVisualOpacity()
            : 1f);

        internal float ExpirationVisualScale
        {
            get
            {
                if (!expirationStarted)
                    return Projectile.scale;

                float swellProgress = MathHelper.Clamp(
                    (expirationTimer - ExpirationSwellStartTick)
                        / (float)Math.Max(
                            1,
                            WaterBallExpirationVisual.BurstStartTick
                                - ExpirationSwellStartTick),
                    0f,
                    1f);
                swellProgress = MathHelper.SmoothStep(0f, 1f, swellProgress);
                return Projectile.scale * MathHelper.Lerp(1f, 1.14f, swellProgress);
            }
        }

        internal float ExpirationVisualOpacity
        {
            get
            {
                if (!expirationStarted)
                    return 1f;

                float fadeProgress = MathHelper.Clamp(
                    (expirationTimer - WaterBallExpirationVisual.FadeStartTick)
                        / (float)Math.Max(
                            1,
                            WaterBallExpirationVisual.BurstStartTick
                                - WaterBallExpirationVisual.FadeStartTick),
                    0f,
                    1f);
                return 1f - MathHelper.SmoothStep(0f, 1f, fadeProgress);
            }
        }

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Water Ball");
            Main.projFrames[Projectile.type] = 4;
            ProjectileID.Sets.MinionShot[Projectile.type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = ProjectileSize;
            Projectile.height = ProjectileSize;
            Projectile.netImportant = true;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = ActiveLifetimeTicks;
            Projectile.hide = true;
        }

        internal static Vector2 GetHandPosition(Projectile saria)
        {
            float facing = saria.spriteDirection == 0
                ? 1f
                : saria.spriteDirection;
            return saria.Center + new Vector2(16f * facing, -19f);
        }

        public override void OnSpawn(IEntitySource source)
        {
            WaterBallLiquidSystem.Invalidate();
            startupActive = UsesStartupAnimation
                && (UsesStationaryFormation || Math.Abs(Projectile.ai[1] - StartupFlag) <= 0.01f);
            if (startupActive)
            {
                Projectile.scale = StartupStartingScale;
                if (!Main.dedServ)
                    startupVisual = WaterBallStartupVisual.Create(Projectile);

                if (!Main.dedServ && Main.myPlayer == Projectile.owner)
                {
                    SoundEngine.PlaySound(
                        SoundID.Splash,
                        Projectile.Center);
                }

            }

            CreateVisualLayers();
        }

        private void CreateVisualLayers()
        {
            if (!UsesWaterBallVisualLayers || visualLayersCreated || Main.myPlayer != Projectile.owner)
                return;

            visualLayersCreated = true;

            Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                Projectile.Center,
                Vector2.Zero,
                ModContent.ProjectileType<WaterBallFrontOverlay>(),
                0,
                0f,
                Projectile.owner,
                Projectile.identity);

            Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                Projectile.Center,
                Vector2.Zero,
                ModContent.ProjectileType<WaterBallFoamUnderlay>(),
                0,
                0f,
                Projectile.owner,
                Projectile.identity);

            Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                Projectile.Center,
                Vector2.Zero,
                ModContent.ProjectileType<WaterBallFoam>(),
                0,
                0f,
                Projectile.owner,
                Projectile.identity);
        }

        internal void SynchronizeVisualLayerCenters()
        {
            Projectile frontOverlay = FindVisualChild<WaterBallFrontOverlay>();
            if (frontOverlay != null)
                frontOverlay.Center = Projectile.Center;

            Projectile foamUnderlay = FindVisualChild<WaterBallFoamUnderlay>();
            if (foamUnderlay != null)
                foamUnderlay.Center = Projectile.Center;

            Projectile foam = FindVisualChild<WaterBallFoam>();
            if (foam != null)
                foam.Center = Projectile.Center;

            SariaDebug.LogSilent(
                "WaterBall",
                $"Synchronized attached visual centers for projectile={Projectile.whoAmI}, "
                    + $"center={Projectile.Center}, front={frontOverlay != null}, "
                    + $"underlay={foamUnderlay != null}, foam={foam != null}.");
        }

        public override void DrawBehind(
            int index,
            List<int> behindNPCsAndTiles,
            List<int> behindNPCs,
            List<int> behindProjectiles,
            List<int> overPlayers,
            List<int> overWiresUI)
        {
        }

        public override void AI()
        {
            if (startupActive)
            {
                UpdateStartupPhase();
                return;
            }

            if (UsesExpirationAnimation && !expirationStarted && Projectile.timeLeft <= 2)
                BeginExpiration();

            if (expirationStarted)
            {
                expirationTimer++;
                if (!expirationBurstStarted
                    && expirationTimer >= WaterBallExpirationVisual.BurstStartTick)
                {
                    expirationBurstStarted = true;
                    OnExpirationBurstStarted();
                }

                if (expirationTimer >= WaterBallExpirationVisual.LifetimeTicks)
                {
                    Projectile.Kill();
                    return;
                }

                Projectile.timeLeft =
                    WaterBallExpirationVisual.LifetimeTicks - expirationTimer;
            }

            Projectile.frameCounter++;
            if (Projectile.frameCounter >= FrameSpeed)
            {
                Projectile.frameCounter = 0;
                Projectile.frame++;
                if (Projectile.frame >= Main.projFrames[Projectile.type])
                    Projectile.frame = 0;
            }

            if (!Main.dedServ)
            {
                float lightPulse = GetLightPulse(Projectile);
                Lighting.AddLight(
                    Projectile.Center,
                    new Vector3(0.05f, 0.55f, 0.8f) * lightPulse * Projectile.scale * VisualOpacityMultiplier);
                if (!expirationStarted && ReactsToEntityTransitions)
                    UpdateVisualDisturbance();
                if (IsIceImbued)
                    UpdateIceImbuedVisuals();
                if (UsesWaterBallDroplets || expirationStarted)
                    UpdateDropletVisuals();
            }
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(startupActive);
            writer.Write(startupTimer);
            writer.Write(expirationStarted);
            writer.Write(expirationTimer);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            bool remoteStartupActive = reader.ReadBoolean();
            int remoteStartupTimer = Math.Max(0, reader.ReadInt32());
            bool remoteExpirationStarted = reader.ReadBoolean();
            int remoteExpirationTimer = Math.Max(0, reader.ReadInt32());

            if (remoteStartupActive)
            {
                startupActive = true;
                startupTimer = Math.Max(startupTimer, remoteStartupTimer);
                Projectile.timeLeft = ActiveLifetimeTicks;
            }
            else if (startupActive)
            {
                BeginActivePhase(playSound: false);
            }

            if (!remoteExpirationStarted)
                return;

            if (!expirationStarted)
            {
                expirationStarted = true;
                expirationTimer = remoteExpirationTimer;
                InitializeExpirationVisual("ReceiveExtraAI", playEffects: true);
                Projectile.timeLeft = Math.Max(
                    1,
                    WaterBallExpirationVisual.LifetimeTicks - expirationTimer);
                return;
            }

            expirationTimer = Math.Max(expirationTimer, remoteExpirationTimer);
        }

        internal static void DrawStableFrame(
            Projectile visualProjectile,
            SpriteBatch spriteBatch,
            ref Color lightColor,
            bool reduceDarkLighting,
            Projectile pulseSource,
            bool waveEdges,
            float inversePulseMinimum = 0.8f,
            int waveIdentity = -1,
            float disturbanceStrength = 0f,
            float disturbancePhase = 0f,
            float projectileSpeedOverride = -1f,
            float visualScaleOverride = -1f,
            float visualOpacityOverride = -1f)
        {
            Texture2D texture = pulseSource?.ModProjectile is WaterBall waterBall
                ? waterBall.GetVisualTexture(visualProjectile)
                : TextureAssets.Projectile[visualProjectile.type].Value;
            Rectangle source = texture.Frame(
                1,
                Main.projFrames[visualProjectile.type],
                0,
                visualProjectile.frame);
            Vector2 drawPosition = visualProjectile.Center
                - Main.screenPosition
                + new Vector2(0f, visualProjectile.gfxOffY);
            Color drawLightColor = reduceDarkLighting
                ? GetFullyLitWaterBallColor(pulseSource, inversePulseMinimum)
                : lightColor;
            Color drawColor = visualProjectile.GetAlpha(drawLightColor);
            if (visualOpacityOverride >= 0f)
                drawColor *= MathHelper.Clamp(visualOpacityOverride, 0f, 1f);
            float drawScale = visualScaleOverride >= 0f
                ? visualScaleOverride
                : visualProjectile.scale;

            if (waveEdges)
            {
                float reefStrength = 0f;
                if (pulseSource?.ModProjectile is WaterSummon && visualProjectile.ModProjectile is WaterBallFoamUnderlay
                    && WaterBallLiquidSystem.TryGetSummonField(pulseSource.Center, out WaterSummonField field, out _))
                    reefStrength = field.AccentLights.CenterIntensity;
                DrawEdgeWave(
                    texture,
                    source,
                    drawPosition,
                    drawColor,
                    drawScale,
                    visualProjectile.rotation,
                    waveIdentity >= 0
                        ? waveIdentity
                        : visualProjectile.identity,
                    projectileSpeedOverride >= 0f
                        ? projectileSpeedOverride
                        : visualProjectile.velocity.Length(),
                    spriteBatch,
                    disturbanceStrength,
                    disturbancePhase,
                    reefStrength);
            }
            else
            {
                spriteBatch.Draw(
                    texture,
                    drawPosition,
                    source,
                    drawColor,
                    visualProjectile.rotation,
                    source.Size() / 2f,
                    drawScale,
                    SpriteEffects.None,
                    0f);
            }
        }

        private static void DrawEdgeWave(
            Texture2D texture,
            Rectangle source,
            Vector2 drawPosition,
            Color drawColor,
            float scale,
            float rotation,
            int identity,
            float projectileSpeed,
            SpriteBatch spriteBatch,
            float disturbanceStrength,
            float disturbancePhase,
            float reefStrength = 0f)
        {
            int edgeWidth = Math.Min(10, source.Width / 5);
            int sliceHeight = 4;
            Rectangle centerSource = new Rectangle(
                source.X + edgeWidth,
                source.Y,
                source.Width - edgeWidth * 2,
                source.Height);
            float waveFront = (float)((Main.GameUpdateCount * EdgeWaveSpeed
                + identity * 0.173f) % 1f);
            float speedFactor = MathHelper.Clamp(
                projectileSpeed / WaveSpeedReference,
                0f,
                1f);
            float disturbance = MathHelper.Clamp(
                disturbanceStrength,
                0f,
                MaximumDisturbanceStrength);
            float disturbanceSpeedFactor = MathHelper.Clamp(
                projectileSpeed / WaveSpeedReference,
                0f,
                MaximumDisturbanceSpeedFactor);
            float disturbanceAmplitude = MathHelper.Clamp(
                disturbance
                    * (1f + disturbanceSpeedFactor * DisturbanceSpeedStrength),
                0f,
                MaximumDisturbanceStrength * 2f);
            float waveStrength = 1f
                + WaveSpeedStrength * speedFactor
                + DisturbanceWaveStrength * disturbanceAmplitude;
            float bodyWidth = 1f
                + 0.05f * waveStrength * MathF.Sin(waveFront * MathHelper.TwoPi)
                + 0.035f * disturbanceAmplitude * MathF.Sin(disturbancePhase);
            float bodyHeight = 1f
                + 0.03f * waveStrength * MathF.Cos(waveFront * MathHelper.TwoPi)
                + 0.025f
                    * disturbanceAmplitude
                    * MathF.Cos(disturbancePhase * 1.17f);
            float scaledWidth = scale * bodyWidth;
            float scaledHeight = scale * bodyHeight;
            Vector2 disturbedDrawPosition = drawPosition + new Vector2(
                MathF.Sin(disturbancePhase)
                    * DisturbanceCenterJitter
                    * disturbanceAmplitude,
                MathF.Cos(disturbancePhase * 1.17f)
                    * DisturbanceCenterJitter
                    * 0.75f
                    * disturbanceAmplitude);

            if (reefStrength > 0f)
            {
                for (int y = 0; y < source.Height; y += sliceHeight)
                {
                    int height = Math.Min(sliceHeight, source.Height - y);
                    for (int x = 0; x < centerSource.Width; x += 8)
                    {
                        int width = Math.Min(8, centerSource.Width - x);
                        Vector2 local = new Vector2(x + width * 0.5f - centerSource.Width * 0.5f,
                            y + height * 0.5f - source.Height * 0.5f);
                        spriteBatch.Draw(texture,
                            disturbedDrawPosition + (local * new Vector2(scaledWidth, scaledHeight)).RotatedBy(rotation),
                            new Rectangle(centerSource.X + x, source.Y + y, width, height),
                            WaterSummonReefColors.FoamColor(drawColor, local.RotatedBy(rotation), reefStrength),
                            rotation, new Vector2(width * 0.5f, height * 0.5f),
                            new Vector2(scaledWidth, scaledHeight), SpriteEffects.None, 0f);
                    }
                }
            }
            else spriteBatch.Draw(
                texture,
                disturbedDrawPosition,
                centerSource,
                drawColor,
                rotation,
                centerSource.Size() / 2f,
                new Vector2(scaledWidth, scaledHeight),
                SpriteEffects.None,
                0f);

            for (int y = 0; y < source.Height; y += sliceHeight)
            {
                int height = Math.Min(sliceHeight, source.Height - y);
                float yProgress = 1f - (y + height * 0.5f) / source.Height;
                float ripplePhase =
                    (yProgress - waveFront) * EdgeWaveRippleCount;
                float distance = Math.Abs(
                    ripplePhase - MathF.Round(ripplePhase))
                    / EdgeWaveRippleCount;
                float influence = 1f - MathHelper.SmoothStep(
                    0f,
                    1f,
                    MathHelper.Clamp(distance / EdgeWaveWidth, 0f, 1f));
                float localDisturbance = MathF.Sin(
                    disturbancePhase
                    + yProgress * MathHelper.TwoPi * 1.5f)
                    * DisturbanceEdgeOffset
                    * disturbanceAmplitude;
                float inwardOffset =
                    EdgeWaveOffset * waveStrength * influence * scaledWidth
                    + localDisturbance * influence;
                float yPosition = disturbedDrawPosition.Y
                    + (y + height * 0.5f - source.Height * 0.5f) * scaledHeight;

                Rectangle leftSource = new Rectangle(
                    source.X,
                    source.Y + y,
                    edgeWidth,
                    height);
                Rectangle rightSource = new Rectangle(
                    source.Right - edgeWidth,
                    source.Y + y,
                    edgeWidth,
                    height);
                Vector2 leftPosition = new Vector2(
                    disturbedDrawPosition.X
                        + (-source.Width * 0.5f + edgeWidth * 0.5f) * scaledWidth
                        + inwardOffset,
                    yPosition);
                Vector2 rightPosition = new Vector2(
                    disturbedDrawPosition.X
                        + (source.Width * 0.5f - edgeWidth * 0.5f) * scaledWidth
                        - inwardOffset,
                    yPosition);

                spriteBatch.Draw(
                    texture,
                    leftPosition,
                    leftSource,
                    reefStrength > 0f ? WaterSummonReefColors.FoamColor(drawColor,
                        (leftPosition - disturbedDrawPosition) / scale, reefStrength) : drawColor,
                    rotation,
                    new Vector2(edgeWidth * 0.5f, height * 0.5f),
                    new Vector2(scaledWidth, scaledHeight),
                    SpriteEffects.None,
                    0f);
                spriteBatch.Draw(
                    texture,
                    rightPosition,
                    rightSource,
                    reefStrength > 0f ? WaterSummonReefColors.FoamColor(drawColor,
                        (rightPosition - disturbedDrawPosition) / scale, reefStrength) : drawColor,
                    rotation,
                    new Vector2(edgeWidth * 0.5f, height * 0.5f),
                    new Vector2(scaledWidth, scaledHeight),
                    SpriteEffects.None,
                    0f);
            }
        }

        private void UpdateIceImbuedVisuals()
        {
            if (Main.dedServ)
                return;

            int currentPhase = expirationStarted
                ? 2
                : startupActive
                    ? 0
                    : 1;
            if (currentPhase != iceParticlePhase)
            {
                iceParticlePhase = currentPhase;
                iceParticleTimer = 0;
            }

            iceParticleTimer++;
            if (iceParticleTimer < IceParticleSpawnInterval)
                return;

            iceParticleTimer = 0;
            if (IsIceImbued
                ? !VisualDustLimiter.TryReserveChilledWaterBallDustSlot()
                : !VisualDustLimiter.TryReserveColdDustSlot())
                return;

            float angle = Main.rand.NextFloat(MathHelper.TwoPi);
            float radius = MathF.Sqrt(Main.rand.NextFloat())
                * ImageRadius
                * Projectile.scale
                * 0.78f;
            Vector2 position = Projectile.Center + angle.ToRotationVector2() * radius;
            int dustType = spawnSnowParticleNext
                ? ModContent.DustType<Snow2>()
                : ModContent.DustType<Cold>();
            spawnSnowParticleNext = !spawnSnowParticleNext;

            Dust.NewDustPerfect(
                position,
                dustType,
                Main.rand.NextVector2Circular(0.45f, 0.45f),
                Scale: 1.6f);
        }

        internal virtual void DisturbSurface(Vector2 position, float strength)
            => AddVisualDisturbance(0.3f * strength);

        protected void AddVisualDisturbance(float strength, float phaseShift = 0.8f)
        {
            disturbanceStrength = MathHelper.Clamp(
                disturbanceStrength + strength, 0f, MaximumDisturbanceStrength);
            disturbancePhase += phaseShift;
        }

        private void UpdateVisualDisturbance()
        {
            if (disturbanceStrength > 0.001f)
            {
                disturbancePhase += DisturbancePhaseStep
                    + disturbanceStrength * 0.08f;
                disturbanceStrength *= DisturbanceDecay;
            }
            else
            {
                disturbanceStrength = 0f;
            }

            nextOccupiedEntities.Clear();

            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player player = Main.player[i];
                if (player.active
                    && !player.dead
                    && IsInsideWaterBall(player.Hitbox))
                {
                    nextOccupiedEntities.Add(i);
                }
            }

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (npc.active && IsInsideWaterBall(npc.Hitbox))
                {
                    nextOccupiedEntities.Add(NpcOccupantKeyOffset + i);
                }
            }

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile other = Main.projectile[i];
                if (!other.active
                    || i == Projectile.whoAmI
                    || ShouldIgnoreProjectileForVisualDisturbance(other)
                    || !IsInsideWaterBall(other.Hitbox))
                {
                    continue;
                }

                nextOccupiedEntities.Add(ProjectileOccupantKeyOffset + i);
            }

            int transitionCount = 0;
            foreach (int occupant in nextOccupiedEntities)
            {
                if (!occupiedEntities.Contains(occupant))
                    transitionCount++;
            }

            foreach (int occupant in occupiedEntities)
            {
                if (!nextOccupiedEntities.Contains(occupant))
                    transitionCount++;
            }

            if (transitionCount > 0)
            {
                AddVisualDisturbance(DisturbancePerTransition * transitionCount, transitionCount * 0.8f);
                SpawnTransitionSplashDroplets(transitionCount);
            }

            HashSet<int> previousEntities = occupiedEntities;
            occupiedEntities = nextOccupiedEntities;
            nextOccupiedEntities = previousEntities;
            nextOccupiedEntities.Clear();
        }

        internal static bool IsPlayerHeadInsideAnyWaterBall(Player player)
        {
            if (player == null || !player.active || player.dead)
                return false;

            return IsPointInsideAnyWaterBall(new Vector2(
                player.position.X + player.width * 0.5f,
                player.position.Y + 6f));
        }

        internal static bool IsWaterBallProjectile(Projectile projectile)
        {
            return projectile != null
                && projectile.ModProjectile is WaterBall;
        }

        internal static bool IsProjectileHeadInsideAnyWaterBall(Projectile projectile)
        {
            if (projectile == null || !projectile.active)
                return false;

            return IsPointInsideAnyWaterBall(new Vector2(
                projectile.position.X + projectile.width * 0.5f,
                projectile.position.Y + 6f));
        }

        private static bool IsPointInsideAnyWaterBall(Vector2 point)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile waterBall = Main.projectile[i];
                if (!waterBall.active || !IsWaterBallProjectile(waterBall))
                    continue;

                if (waterBall.ModProjectile is WaterBall waterBallMod
                    && !waterBallMod.IsWaterActive)
                {
                    continue;
                }

                Vector2 difference = waterBall.Center - point;
                float radius = HitboxRadius * waterBall.scale;
                if (difference.LengthSquared() <= radius * radius)
                    return true;
            }

            return false;
        }

        internal static void PlayWaterEntryEffects(Vector2 position)
        {
            if (Main.dedServ)
                return;

            SoundEngine.PlaySound(SoundID.Splash, position);
            if (!VisualDustLimiter.TryReserveHalfCapacitySlots(6))
                return;

            for (int i = 0; i < 6; i++)
            {
                Dust splash = Dust.NewDustPerfect(
                    position + Main.rand.NextVector2Circular(5f, 2f),
                    Dust.dustWater(),
                    Main.rand.NextVector2Circular(1.4f, 0.35f)
                        + new Vector2(0f, -1.2f),
                    Scale: Main.rand.NextFloat(0.8f, 1.25f));
                splash.noGravity = false;
            }
        }

        internal static bool IsInsideAnyWaterBall(Rectangle targetHitbox)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile waterBall = Main.projectile[i];
                if (!waterBall.active || !IsWaterBallProjectile(waterBall))
                    continue;

                if (waterBall.ModProjectile is WaterBall waterBallMod
                    && !waterBallMod.IsWaterActive)
                {
                    continue;
                }

                if (SapphireBarrierHealing.IntersectsBarrierCircle(
                    waterBall.Hitbox,
                    targetHitbox,
                    HitboxRadius * waterBall.scale))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsInsideWaterBall(Rectangle targetHitbox)
        {
            if (!IsWaterActive)
                return false;

            return SapphireBarrierHealing.IntersectsBarrierCircle(
                Projectile.Hitbox,
                targetHitbox,
                HitboxRadius * Projectile.scale);
        }

        internal static bool IsWaterBallVisualProjectile(Projectile projectile)
        {
            return IsWaterBallProjectile(projectile)
                || projectile.type == ModContent.ProjectileType<WaterBallFrontOverlay>()
                || projectile.type == ModContent.ProjectileType<WaterBallFoam>()
                || projectile.type == ModContent.ProjectileType<WaterBallFoamUnderlay>();
        }

        internal static bool ShouldIgnoreProjectileForWaterInteraction(Projectile projectile)
        {
            return projectile.hide
                || projectile.ModProjectile is HealCursor or HealCursorVisual
                || IsWaterBallVisualProjectile(projectile)
                || projectile.ModProjectile is WaterBarrier
                || projectile.type == ModContent.ProjectileType<WaterBarrier2>()
                || projectile.type == ModContent.ProjectileType<WaterBarrier3>()
                || projectile.type == ModContent.ProjectileType<WaterBarrierSmall>();
        }

        private static bool ShouldIgnoreProjectileForVisualDisturbance(Projectile projectile)
        {
            return ShouldIgnoreProjectileForWaterInteraction(projectile)
                || projectile.alpha >= 255;
        }

        internal static Color GetWaterBallTint(Projectile visualProjectile)
        {
            if (visualProjectile != null
                && visualProjectile.ModProjectile is WaterBall waterBall)
            {
                return waterBall.FullyLitTint;
            }

            return Color.White;
        }

        internal static Color ApplyWaterBallTint(Color color, Color tint)
        {
            return new Color(
                (byte)(color.R * tint.R / 255),
                (byte)(color.G * tint.G / 255),
                (byte)(color.B * tint.B / 255),
                color.A);
        }

        internal static Color ApplyWaterBallLighting(Color color, Color lightColor)
        {
            Color drawLightColor = GetReducedDarkLightingColor(lightColor);
            return new Color(
                (byte)(color.R * drawLightColor.R / 255),
                (byte)(color.G * drawLightColor.G / 255),
                (byte)(color.B * drawLightColor.B / 255),
                color.A);
        }

        private static Color GetReducedDarkLightingColor(Color lightColor)
        {
            return Color.Lerp(lightColor, Color.White, 0.35f);
        }

        internal static float GetWaterBallPulseBrightness(
            Projectile visualProjectile,
            float inversePulseMinimum)
        {
            float pulse = (GetLightPulse(visualProjectile) - 0.8f) / 0.2f;
            return MathHelper.Clamp(
                MathHelper.Lerp(
                    inversePulseMinimum,
                    1f,
                    1f - pulse),
                0f,
                1f);
        }

        private static float GetLightPulse(Projectile visualProjectile)
        {
            return 0.8f
                + 0.2f * (0.5f + 0.5f * MathF.Sin(
                    (float)Main.GameUpdateCount * LightPulseSpeed + visualProjectile.identity));
        }

        internal static Color GetFullyLitWaterBallColor(
            Projectile visualProjectile,
            float inversePulseMinimum)
        {
            float brightness = GetWaterBallPulseBrightness(
                visualProjectile,
                inversePulseMinimum);
            Color tint = GetWaterBallTint(visualProjectile);
            return new Color(
                (byte)(tint.R * brightness),
                (byte)(tint.G * brightness),
                (byte)(tint.B * brightness),
                255);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            return false;
        }

        public override bool ShouldUpdatePosition() => true;

        private void UpdateStartupPhase()
        {
            startupTimer = Math.Min(startupTimer + 1, StartupPhaseTicks);
            Projectile.timeLeft = ActiveLifetimeTicks;

            if (!Main.dedServ)
            {
                startupVisual ??= WaterBallStartupVisual.Create(Projectile);
                startupVisual.Update(Projectile.Center, Projectile.scale);
            }

            float progress = GetStartupProgress();
            Projectile.scale = MathHelper.Lerp(
                StartupStartingScale,
                StartupEndingScale,
                MathHelper.SmoothStep(0f, 1f, progress));

            Projectile.frameCounter++;
            if (Projectile.frameCounter >= StartupFrameSpeed)
            {
                Projectile.frameCounter = 0;
                Projectile.frame++;
                if (Projectile.frame >= Main.projFrames[Projectile.type])
                    Projectile.frame = 0;
            }

            if (!Main.dedServ)
            {
                Lighting.AddLight(
                    Projectile.Center,
                    new Vector3(0.05f, 0.55f, 0.8f)
                        * Projectile.scale
                        * MathHelper.Lerp(
                            StartupStartingOpacity,
                            1f,
                            MathHelper.SmoothStep(0f, 1f, progress)));

                if (IsIceImbued)
                    UpdateIceImbuedVisuals();
            }

            if (ShouldStartActivePhase())
                BeginActivePhase(playSound: true);
        }

        private float GetStartupProgress()
        {
            float rawProgress = MathHelper.Clamp(
                (startupTimer - 1) / (float)Math.Max(1, StartupFormationTicks - 1),
                0f,
                1f);
            return MathHelper.Clamp(
                (float)Math.Pow(rawProgress, 1.25f),
                0f,
                1f);
        }

        private bool ShouldStartActivePhase()
        {
            // ai[0] names Saria's slot on the owner, not on other machines.
            // Observers and the server receive the owner's phase in ExtraAI.
            if (Main.netMode == NetmodeID.Server
                || (Main.netMode == NetmodeID.MultiplayerClient && Projectile.owner != Main.myPlayer))
                return false;

            if (UsesStationaryFormation)
                return startupTimer >= StartupFormationTicks;

            int parentIndex = (int)Projectile.ai[0];
            if (Projectile.ai[0] >= 0f
                && Main.projectile.IndexInRange(parentIndex)
                && Main.projectile[parentIndex].active
                && Main.projectile[parentIndex].ModProjectile is Saria)
            {
                return Main.projectile[parentIndex].frame >= SariaWaterBallLaunchFrame;
            }

            return startupTimer >= StartupPhaseTicks;
        }

        private void BeginActivePhase(bool playSound)
        {
            if (!startupActive)
                return;

            startupActive = false;
            startupTimer = 0;
            startupVisual = null;
            Projectile.ai[1] = 0f;
            Projectile.scale = StartupEndingScale;
            Projectile.frame = 0;
            Projectile.frameCounter = 0;
            Projectile.timeLeft = ActiveLifetimeTicks;
            CreateVisualLayers();

            if (playSound && !Main.dedServ && Main.myPlayer == Projectile.owner)
            {
                SoundEngine.PlaySound(
                    new SoundStyle("SariaMod/Sounds/Water2"),
                    Projectile.Center);
            }

            Projectile.netUpdate = true;
            SariaDebug.LogSilent(
                "WaterBall",
                $"WaterBall entered active phase who={Projectile.whoAmI} "
                    + $"center={Projectile.Center} velocity={Projectile.velocity} "
                    + $"timeLeft={Projectile.timeLeft}.");
        }

        private float GetStartupVisualProgress()
        {
            float formationProgress = startupVisual?.FormationProgress
                ?? GetStartupProgress();
            return MathHelper.SmoothStep(
                0f,
                1f,
                formationProgress);
        }

        private float GetStartupVisualScale()
        {
            return MathHelper.Lerp(
                StartupStartingScale,
                StartupEndingScale,
                GetStartupVisualProgress());
        }

        private float GetStartupVisualOpacity()
        {
            return MathHelper.Lerp(
                StartupStartingOpacity,
                1f,
                GetStartupVisualProgress());
        }

        internal void DrawStartupFormation(Color lightColor)
        {
            if (Main.dedServ || !startupActive)
                return;

            startupVisual ??= WaterBallStartupVisual.Create(Projectile);
            startupVisual.DrawGlobs(
                Projectile,
                VisualScale,
                VisualOpacity,
                GetWaterBallTint(Projectile));
        }

        private void UpdateDropletVisuals()
        {
            if (!expirationStarted)
            {
                int elapsedTicks = VisualAgeTicks;
                if (elapsedTicks >= nextDropletSpawnTick)
                {
                    int sequence = nextDropletSequence++;
                    nextDropletSpawnTick += DropletSpawnInterval;
                    int capacity = WaterBallLiquidSystem.IntersectsSummonField(Projectile.Center, 0f, 0f)
                        ? 16 : MaximumAttachedDroplets;
                    if (dropletVisuals.Count < capacity)
                    {
                        dropletVisuals.Add(
                            WaterBallDropletVisual.Create(Projectile, sequence));
                    }
                }
            }

            for (int i = dropletVisuals.Count - 1; i >= 0; i--)
            {
                WaterBallDropletVisual droplet = dropletVisuals[i];
                droplet.Update(Projectile);
                if (!droplet.Active)
                    dropletVisuals.RemoveAt(i);
            }

            for (int i = transitionSplashDroplets.Count - 1; i >= 0; i--)
            {
                WaterBallSplashDropletVisual droplet =
                    transitionSplashDroplets[i];
                droplet.Update();
                if (!droplet.Active)
                    transitionSplashDroplets.RemoveAt(i);
            }

            if (expirationVisual != null)
            {
                expirationVisual.Update(Projectile, ExpirationVisualScale);
                if (!expirationVisual.Active)
                    expirationVisual = null;
            }
        }

        internal void DrawDropletVisuals(Color lightColor)
        {
            if (Main.dedServ)
                return;

            if (expirationStarted)
            {
                if (expirationVisual == null)
                {
                    expirationVisual = WaterBallExpirationVisual.Create(Projectile);
                    if (!expirationDrawDiagnosticLogged)
                    {
                        SariaDebug.LogSilent(
                            "WaterBallExpiration",
                            $"Lazy-created expiration visual for projectile {Projectile.whoAmI}.");
                        expirationDrawDiagnosticLogged = true;
                    }
                }

                expirationVisual?.Draw(
                    Projectile,
                    lightColor,
                    ExpirationVisualScale,
                    ExpirationVisualOpacity,
                    disturbanceStrength,
                    disturbancePhase);
                return;
            }

            Color attachedPulseColor =
                GetFullyLitWaterBallColor(Projectile, 0.9f);
            Color waterBallTint = GetWaterBallTint(Projectile);
            for (int i = 0; i < dropletVisuals.Count; i++)
                dropletVisuals[i].Draw(
                    lightColor,
                    attachedPulseColor,
                    waterBallTint,
                    VisualOpacityMultiplier);

            for (int i = 0; i < transitionSplashDroplets.Count; i++)
                transitionSplashDroplets[i].Draw(
                    lightColor,
                    waterBallTint);

        }

        internal virtual void DrawWorldBaseLayer(Color lightColor, SpriteBatch spriteBatch)
        {
            if (Main.dedServ || expirationStarted)
                return;

            DrawStableFrame(
                Projectile,
                spriteBatch,
                ref lightColor,
                reduceDarkLighting: true,
                pulseSource: Projectile,
                waveEdges: true,
                disturbanceStrength: disturbanceStrength,
                disturbancePhase: disturbancePhase,
                visualScaleOverride: VisualScale,
                visualOpacityOverride: VisualOpacity);
        }

        internal virtual void DrawWorldForegroundLayers(Color lightColor, SpriteBatch spriteBatch)
        {
            if (Main.dedServ)
                return;

            if (expirationStarted)
                DrawDropletVisuals(lightColor);
            else
                DrawForegroundLayers(lightColor, spriteBatch);
        }

        private void DrawForegroundLayers(Color lightColor, SpriteBatch spriteBatch)
        {
            if (Main.dedServ || expirationStarted)
                return;

            Projectile frontOverlay = FindVisualChild<WaterBallFrontOverlay>();
            if (frontOverlay != null)
            {
                DrawStableFrame(
                    frontOverlay,
                    spriteBatch,
                    ref lightColor,
                    reduceDarkLighting: true,
                    pulseSource: Projectile,
                    waveEdges: true,
                    waveIdentity: Projectile.identity,
                    disturbanceStrength: disturbanceStrength,
                    disturbancePhase: disturbancePhase,
                    projectileSpeedOverride: Projectile.velocity.Length(),
                    visualScaleOverride: VisualScale,
                    visualOpacityOverride: VisualOpacity);
            }

            Projectile foamUnderlay = FindVisualChild<WaterBallFoamUnderlay>();
            if (foamUnderlay != null)
            {
                DrawStableFrame(
                    foamUnderlay,
                    spriteBatch,
                    ref lightColor,
                    reduceDarkLighting: true,
                    pulseSource: Projectile,
                    waveEdges: true,
                    inversePulseMinimum: 0.9f,
                    waveIdentity: Projectile.identity,
                    disturbanceStrength: disturbanceStrength,
                    disturbancePhase: disturbancePhase,
                    projectileSpeedOverride: Projectile.velocity.Length(),
                    visualScaleOverride: VisualScale,
                    visualOpacityOverride: VisualOpacity);
            }

            Projectile foam = FindVisualChild<WaterBallFoam>();
            if (foam != null)
            {
                DrawStableFrame(
                    foam,
                    spriteBatch,
                    ref lightColor,
                    reduceDarkLighting: true,
                    pulseSource: Projectile,
                    waveEdges: true,
                    inversePulseMinimum: 0.9f,
                    waveIdentity: Projectile.identity,
                    disturbanceStrength: disturbanceStrength,
                    disturbancePhase: disturbancePhase,
                    projectileSpeedOverride: Projectile.velocity.Length(),
                    visualScaleOverride: VisualScale,
                    visualOpacityOverride: VisualOpacity);
            }

            if (startupActive)
                DrawStartupFormation(lightColor);
            else
                DrawDropletVisuals(lightColor);
        }

        private Projectile FindVisualChild<T>()
            where T : ModProjectile
            => FindVisualChild<T>(Projectile);

        internal static Projectile FindVisualChild<T>(Projectile parent)
            where T : ModProjectile
        {
            int childType = ModContent.ProjectileType<T>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile child = Main.projectile[i];
                if (child.active
                    && child.type == childType
                    && child.owner == parent.owner
                    && child.ai[0] == parent.identity
                    && child.ModProjectile is WaterBallVisualLayer layer
                    && layer.MatchesParent(parent))
                {
                    layer.SynchronizeWithParent(parent);
                    return child;
                }
            }

            return null;
        }

        /// <summary>
        /// Allows specialized WaterBall projectiles to add gameplay effects
        /// at the exact tick when the expiration visual launches its globs.
        /// </summary>
        protected virtual void OnExpirationBurstStarted()
        {
        }

        protected void BeginExpiration(string trigger = "AI")
        {
            if (expirationStarted)
                return;

            expirationStarted = true;
            expirationTimer = 0;
            InitializeExpirationVisual(trigger, playEffects: true);
            Projectile.netUpdate = true;
            Projectile.timeLeft = WaterBallExpirationVisual.LifetimeTicks;
        }

        private void InitializeExpirationVisual(string trigger, bool playEffects)
        {
            startupActive = false;
            startupTimer = 0;
            startupVisual = null;
            expirationVisual = Main.dedServ
                ? null
                : WaterBallExpirationVisual.Create(Projectile);
            dropletVisuals.Clear();
            transitionSplashDroplets.Clear();
            occupiedEntities.Clear();
            nextOccupiedEntities.Clear();

            if (playEffects && !Main.dedServ)
                PlayWaterEntryEffects(Projectile.Center);

            SariaDebug.LogSilent(
                "WaterBallExpiration",
                $"Started trigger={trigger}, projectile={Projectile.whoAmI}, "
                    + $"timeLeft={Projectile.timeLeft}, visualCreated={expirationVisual != null}.");
        }

        public override bool PreKill(int timeLeft)
        {
            if (UsesExpirationAnimation && !expirationStarted && timeLeft <= 1)
            {
                BeginExpiration("PreKill");
                return false;
            }

            return true;
        }

        private void SpawnTransitionSplashDroplets(int transitionCount)
        {
            int available = MaximumTransitionSplashDroplets
                - transitionSplashDroplets.Count;
            int spawnCount = Math.Min(
                available,
                TransitionSplashDropletsPerEvent
                    * Math.Max(1, Math.Min(transitionCount, 2)));
            for (int i = 0; i < spawnCount; i++)
            {
                transitionSplashDroplets.Add(
                    WaterBallSplashDropletVisual.Create(
                        Projectile,
                        nextTransitionSplashSequence++));
            }
        }

        protected void SpawnReleaseSplash()
        {
            if (Main.dedServ)
                return;

            SpawnTransitionSplashDroplets(2);
        }

        public override bool? CanCutTiles()
        {
            return false;
        }

        protected override float GetCircularHitboxDiameter()
        {
            return HitboxRadius * 2f;
        }

        public override void Kill(int timeLeft)
        {
            dropletVisuals.Clear();
            transitionSplashDroplets.Clear();
            expirationVisual = null;
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (expirationStarted)
                return false;

            return base.Colliding(projHitbox, targetHitbox);
        }

        public override bool MinionContactDamage()
        {
            return false;
        }

        public override bool? CanHitNPC(NPC target)
        {
            return false;
        }
    }
}
