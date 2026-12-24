using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Generic;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Amber;
using SariaMod.Items.Amethyst;
using SariaMod.Items.Bands;
using SariaMod.Items.Emerald;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Topaz;
using SariaMod.Items.zPearls;
using SariaMod.Items.zTalking;
using SariaMod.Items.Strange;
using Terraria.Localization;
using System;
using Terraria.Map;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.ModLoader;
using System.Linq;
using SariaMod.Diagnostics;
using SariaMod.Netcode.SariaSoundSync;
using ReLogic.Utilities;
namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(Transform);
            writer.Write(Mood);
            writer.Write(MoveTimer);
            writer.Write(SleepHeal);
            writer.Write(Sleep);
            writer.Write(Cursed);
            writer.Write(Follow);
            writer.Write(ChannelTime);
            writer.Write(ChannelState);
            writer.Write(IsCharging);
            writer.Write(ChannelAttack);
            writer.Write(AttackSequenceId);
            writer.Write(Eating);
            writer.Write(ChangeForm);
            writer.Write(Holding);
            writer.Write(CanMove);
            writer.Write(SpecialAnimate);
            writer.Write(SoundTimer);
            writer.Write(SoundTimer2);
            writer.Write(SelectSound);
            writer.Write(IsPlayerAsleep);
            writer.Write(CantAttackTimer);
            writer.Write(SariaTalking);
            writer.Write(CantAttack);
            writer.Write(Sneezing);
            writer.Write(BloodSneeze);
            writer.Write(frameToSync);
            writer.Write(directionToSync);
            writer.Write(syncedFrameCounter);
            writer.Write(LegsIsCasual);
            writer.Write(LegsGoingToCasual);
            writer.Write(LegsIsProper);
            writer.Write(LegsGoingToProper);
            writer.Write(ArmsIsDown);
            writer.Write(ArmsGoingUp);
            writer.Write(ArmsIsUp);
            writer.Write(ArmsGoingDown);
            writer.Write(EyesLooking);
            writer.Write(EyesBlinking);
            writer.Write(EyesOpening);
            writer.Write(DisplayedMoodSync);
            IdleAnimator.Write(writer);
            writer.Write(FlashCooldownTimer);
            writer.Write(_moodOverrideTimer);
            writer.Write(_moodOverrideTarget);
            writer.Write(_moodPriority);
            writer.Write(SicknessBar);
            writer.Write(_smileActive);
            writer.Write(_smileInteractionUsed);
            writer.Write(_smileInteractionActive);
            writer.Write(_smileLockedUntilRoamReset);
            writer.Write(_playerHasLookedAway);
            writer.Write(_smileAngerTimer);
            writer.Write(_wasEyeRoaming);
            writer.Write(_playerStandingTimer);
            writer.Write(PendingTransform);
            writer.Write(TransformTimer);
            // Saria's own biome zones + depth + environment — packed into two ushorts (4 bytes)
            var (biomes, depthEnv) = PackSariaZones();
            writer.Write(biomes);
            writer.Write(depthEnv);
            writer.Write(_followMarkedPosition.X);
            writer.Write(_followMarkedPosition.Y);
            // A* path to the marked location — sent as compact tile-origin coords.
            int pathCount = _followPath.Count;
            if (pathCount > 255) pathCount = 255;
            writer.Write((byte)pathCount);
            for (int i = 0; i < pathCount; i++)
            {
                Vector2 c = _followPath[i];
                short ox = (short)Math.Round(c.X / 16f - FollowPathFootprintWidth  * 0.5f);
                short oy = (short)Math.Round(c.Y / 16f - FollowPathFootprintHeight * 0.5f);
                writer.Write(ox);
                writer.Write(oy);
            }
            writer.Write((byte)Math.Min(_followPathIndex, 254));
            // Teleport phase sync
            writer.Write(_inWallTeleportTimer);
            writer.Write(_tpActiveDuration);
            writer.Write(_inWallEscapeTarget.X);
            writer.Write(_inWallEscapeTarget.Y);
            // Observers need to know a far (idle) teleport is winding up, so
            // they hold her in place like the owner instead of flying her in.
            writer.Write(_idleTeleportTimer);
            writer.Write(_linkCableFollow);
            writer.Write(CurrentDamageScale);
            writer.Write(StatLowerVisualTimer);
            writer.Write(StatRaiseVisualTimer);
            WriteProbeDiagnosticSnapshot(writer);
            writer.Write((byte)_ownerMovementHealthBand);
            uint followDiagnosticSequence = PrepareFollowDiagnosticSendSequence();
            writer.Write(followDiagnosticSequence);
            LogFollowExtraAISendTrace(followDiagnosticSequence);
            writer.Write(_form2PassiveHealingGlowTarget);
            writer.Write(summonWeakened);
            writer.Write(Projectile.minionSlots);
            writer.Write(_linkCableManual);
            writer.Write(_followPlatformDropRow);
            writer.Write(RelaxedFollowEnabled);
            WriteWaterDashState(writer);
            WriteEatingState(writer);
            WriteTestState(writer);
            writer.Write((byte)ElectricCharge);
            WriteRoamState(writer);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            CaptureRemoteFollowReceiveStart();
            Transform = reader.ReadInt32();
            Mood = reader.ReadInt32();
            MoveTimer = reader.ReadInt32();
            SleepHeal = reader.ReadInt32();
            Sleep = reader.ReadBoolean();
            Cursed = reader.ReadBoolean();
            Follow = reader.ReadBoolean();
            ChannelTime = reader.ReadInt32();
            ChannelState = reader.ReadInt32();
            IsCharging = reader.ReadInt32();
            ChannelAttack = reader.ReadInt32();
            AttackSequenceId = reader.ReadInt32();
            Eating = reader.ReadInt32();
            ChangeForm = reader.ReadInt32();
            Holding = reader.ReadBoolean();
            CanMove = reader.ReadInt32();
            SpecialAnimate = reader.ReadInt32();
            SoundTimer = reader.ReadInt32();
            SoundTimer2 = reader.ReadInt32();
            SelectSound = reader.ReadBoolean();
            IsPlayerAsleep = reader.ReadBoolean();
            CantAttackTimer = reader.ReadInt32();
            SariaTalking = reader.ReadBoolean();
            CantAttack = reader.ReadBoolean();
            Sneezing = reader.ReadBoolean();
            BloodSneeze = reader.ReadBoolean();
            frameToSync = reader.ReadInt32();
            directionToSync = reader.ReadInt32() < 0 ? -1 : 1;
            syncedFrameCounter = reader.ReadInt32();
            Projectile.frame = frameToSync;
            Projectile.frameCounter = syncedFrameCounter;
            Projectile.spriteDirection = directionToSync;
            LegsIsCasual      = reader.ReadBoolean();
            LegsGoingToCasual = reader.ReadBoolean();
            LegsIsProper      = reader.ReadBoolean();
            LegsGoingToProper = reader.ReadBoolean();
            ArmsIsDown    = reader.ReadBoolean();
            ArmsGoingUp   = reader.ReadBoolean();
            ArmsIsUp      = reader.ReadBoolean();
            ArmsGoingDown = reader.ReadBoolean();
            EyesLooking  = reader.ReadBoolean();
            EyesBlinking = reader.ReadBoolean();
            EyesOpening  = reader.ReadBoolean();
            DisplayedMoodSync = reader.ReadInt32();
            IdleAnimator.Read(reader);
            FlashCooldownTimer = reader.ReadInt32();
            _moodOverrideTimer = reader.ReadInt32();
            _moodOverrideTarget = reader.ReadInt32();
            _moodPriority = reader.ReadInt32();
            ReceiveSickness(reader.ReadInt32());
            _smileActive = reader.ReadBoolean();
            _smileInteractionUsed = reader.ReadBoolean();
            _smileInteractionActive = reader.ReadBoolean();
            _smileLockedUntilRoamReset = reader.ReadBoolean();
            _playerHasLookedAway = reader.ReadBoolean();
            _smileAngerTimer = reader.ReadInt32();
            _wasEyeRoaming = reader.ReadBoolean();
            _playerStandingTimer = reader.ReadInt32();
            PendingTransform = reader.ReadInt32();
            TransformTimer = reader.ReadInt32();
            // Saria's own biome zones + depth + environment — packed into two ushorts (4 bytes)
            UnpackSariaZones(reader.ReadUInt16(), reader.ReadUInt16());
            _followMarkedPosition = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            // A* path to the marked location — rebuilt from compact tile-origin coords.
            int pathCount = reader.ReadByte();
            _followPath.Clear();
            for (int i = 0; i < pathCount; i++)
            {
                short ox = reader.ReadInt16();
                short oy = reader.ReadInt16();
                _followPath.Add(new Vector2(
                    (ox + FollowPathFootprintWidth  * 0.5f) * 16f,
                    (oy + FollowPathFootprintHeight * 0.5f) * 16f));
            }
            int syncedIndex = reader.ReadByte();
            _followPathIndex = Math.Min(syncedIndex, Math.Max(0, _followPath.Count - 1));
            // Teleport phase sync
            _inWallTeleportTimer = reader.ReadInt32();
            _tpActiveDuration    = reader.ReadInt32();
            _inWallEscapeTarget  = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            _idleTeleportTimer   = reader.ReadInt32();
            _linkCableFollow     = reader.ReadBoolean();
            CurrentDamageScale   = Math.Clamp(
                reader.ReadInt32(),
                1,
                SariaCombatExtensions.MaximumNetworkSariaDamageScale);
            // SyncProjectile's native damage field is a signed short. Recover
            // contact damage from the owner's full-width value before server
            // hit validation, including levels above the native packet range.
            Projectile.damage = Math.Max(1, CurrentDamageScale / 2);
            int previousStatLowerVisualTimer = StatLowerVisualTimer;
            StatLowerVisualTimer = Math.Max(0, reader.ReadInt32());
#if DEBUG
            if (previousStatLowerVisualTimer <= 0 && StatLowerVisualTimer > 0)
            {
                SariaDebug.LogSilent(
                    "StatLowerNet",
                    $"Saria visual timer received: owner={Projectile.owner}, identity={Projectile.identity}, ticks={StatLowerVisualTimer}");
            }
#endif
            int previousStatRaiseVisualTimer = StatRaiseVisualTimer;
            StatRaiseVisualTimer = Math.Max(0, reader.ReadInt32());
#if DEBUG
            if (previousStatRaiseVisualTimer <= 0 && StatRaiseVisualTimer > 0)
            {
                SariaDebug.LogSilent(
                    "StatRaiseNet",
                    $"Saria visual timer received: owner={Projectile.owner}, identity={Projectile.identity}, ticks={StatRaiseVisualTimer}");
            }
#endif
            ReadProbeDiagnosticSnapshot(reader);
            SariaMovementHealthBand receivedMovementHealthBand =
                SariaMovementHealthPolicy.Normalize(reader.ReadByte());
            if (Main.netMode != NetmodeID.MultiplayerClient
                || Main.myPlayer != Projectile.owner)
            {
                _ownerMovementHealthBand = receivedMovementHealthBand;
            }

            SetFollowDiagnosticReceivedSequence(reader.ReadUInt32());
            _form2PassiveHealingGlowTarget = reader.ReadBoolean();
            summonWeakened = reader.ReadBoolean();
            Projectile.minionSlots = Math.Clamp(reader.ReadSingle(), 0f, RequiredSummonSlots);
            _form2PassiveHealingGlowTargetInitialized = true;
            _linkCableManual = reader.ReadBoolean();
            short platformDropRow = reader.ReadInt16();
            _followPlatformDropRow = platformDropRow >= 0 && platformDropRow < Main.maxTilesY
                ? platformDropRow : (short)-1;
            RelaxedFollowEnabled = reader.ReadBoolean();
            ReadWaterDashState(reader);
            ReadEatingState(reader);
            ReadTestState(reader);
            ElectricCharge = reader.ReadByte();
            ReadRoamState(reader);

            RecordRemoteFollowSnapshot();
        }

        private void WriteProbeDiagnosticSnapshot(BinaryWriter writer)
        {
            uint flags = 0;
            if (ProbesActive) flags |= 1u << 0;
            if (_inWall) flags |= 1u << 1;
            if (_dbgOutOfBounds) flags |= 1u << 2;
            if (_cursedSeparated) flags |= 1u << 3;
            if (_followSight) flags |= 1u << 28;
            if (walkingStartupVisual) flags |= WalkingStartupVisualFlag;
            flags |= (uint)jumpPeakVisualPose << JumpPeakVisualShift;

            for (int i = 0; i < _detectorResults.Length; i++)
            {
                int bit = 4 + i * 6;
                if (_detectorResults[i].Pink)
                    flags |= 1u << bit;
                if (_detectorResults[i].Green)
                    flags |= 1u << (bit + 1);
                if (_detectorResults[i].Yellow)
                    flags |= 1u << (bit + 2);
                if (_detectorResults[i].Suppressed)
                    flags |= 1u << (bit + 3);
                if (_detectorResults[i].YellowSuppressed)
                    flags |= 1u << (bit + 4);
                if (_detectorResults[i].GreenPaused)
                    flags |= 1u << (bit + 5);
            }

            writer.Write(flags);
            writer.Write((byte)Math.Clamp(
                (int)MathF.Round(_dbgOverallCoverage * 100f), 0, 100));
            writer.Write((byte)Math.Clamp(
                (int)MathF.Round(_dbgOrangeCoverage * 100f), 0, 100));
            writer.Write((byte)Math.Min(_followTrailDots.Count, byte.MaxValue));
        }

        private void ReadProbeDiagnosticSnapshot(BinaryReader reader)
        {
            uint flags = reader.ReadUInt32();
            _syncedDiagnosticProbesActive = (flags & (1u << 0)) != 0;
            _syncedDiagnosticInWall = (flags & (1u << 1)) != 0;
            _syncedDiagnosticOutOfBounds = (flags & (1u << 2)) != 0;
            _syncedDiagnosticCursedSeparated = (flags & (1u << 3)) != 0;
            _syncedDiagnosticFollowSight = (flags & (1u << 28)) != 0;
            if (Main.netMode != NetmodeID.MultiplayerClient || Main.myPlayer != Projectile.owner)
            {
                walkingStartupVisual = (flags & WalkingStartupVisualFlag) != 0;
                jumpPeakVisualPose = (byte)((flags >> JumpPeakVisualShift) & 3u);
            }

            for (int i = 0; i < _syncedDiagnosticDetectorResults.Length; i++)
            {
                int bit = 4 + i * 6;
                SariaDetectorResult result = _syncedDiagnosticDetectorResults[i];
                result.Pink = (flags & (1u << bit)) != 0;
                result.Green = (flags & (1u << (bit + 1))) != 0;
                result.Yellow = (flags & (1u << (bit + 2))) != 0;
                result.Suppressed = (flags & (1u << (bit + 3))) != 0;
                result.YellowSuppressed = (flags & (1u << (bit + 4))) != 0;
                result.GreenPaused = (flags & (1u << (bit + 5))) != 0;
                result.IsActive = _detectorConfigs[i].GreenIsActive
                    ? result.Pink || result.Green
                    : result.Pink;
                _syncedDiagnosticDetectorResults[i] = result;
            }

            _syncedDiagnosticOverallCoverage = reader.ReadByte() / 100f;
            _syncedDiagnosticOrangeCoverage = reader.ReadByte() / 100f;
            _syncedFollowTrailDotCount = reader.ReadByte();
        }

        private (ushort biomes, ushort depthEnv) PackSariaZones()
        {
            ushort biomes = 0;
            if (SariaZoneSnow)            biomes |= ZoneBit_Snow;
            if (SariaZoneJungle)          biomes |= ZoneBit_Jungle;
            if (SariaZoneCorrupt)         biomes |= ZoneBit_Corrupt;
            if (SariaZoneCrimson)         biomes |= ZoneBit_Crimson;
            if (SariaZoneHallow)          biomes |= ZoneBit_Hallow;
            if (SariaZoneDesert)          biomes |= ZoneBit_Desert;
            if (SariaZoneGlowingMushroom) biomes |= ZoneBit_GlowingMushroom;
            if (SariaZoneGraveyard)       biomes |= ZoneBit_Graveyard;
            if (SariaZoneMeteor)          biomes |= ZoneBit_Meteor;
            if (SariaZoneForest)          biomes |= ZoneBit_Forest;
            if (SariaZoneRain)            biomes |= ZoneBit_Rain;
            if (SariaZoneBeach)           biomes |= ZoneBit_Beach;
            if (SariaZoneDungeon)         biomes |= ZoneBit_Dungeon;
            if (SariaZoneSandstorm)       biomes |= ZoneBit_Sandstorm;
            if (SariaZoneUndergroundDesert) biomes |= ZoneBit_UndergroundDesert;

            ushort depthEnv = 0;
            if (SariaZoneSkyHeight)       depthEnv |= DepthBit_SkyHeight;
            if (SariaZoneSpace)           depthEnv |= DepthBit_Space;
            if (SariaZoneOverworld)       depthEnv |= DepthBit_Overworld;
            if (SariaZoneUnderground)     depthEnv |= DepthBit_Underground;
            if (SariaZoneDirtLayer)       depthEnv |= DepthBit_DirtLayer;
            if (SariaZoneRockLayer)       depthEnv |= DepthBit_RockLayer;
            if (SariaZoneUnderworld)      depthEnv |= DepthBit_Underworld;
            if (SariaHasCampfire)         depthEnv |= EnvBit_Campfire;
            if (SariaHasHeartLantern)     depthEnv |= EnvBit_HeartLantern;
            if (SariaHasStarInBottle)     depthEnv |= EnvBit_StarInBottle;
            if (SariaHasWaterCandle)      depthEnv |= EnvBit_WaterCandle;
            if (SariaHasPeaceCandle)      depthEnv |= EnvBit_PeaceCandle;
            if (SariaHasCalmMindCandle)   depthEnv |= EnvBit_CalmMindCandle;
            if (SariaHasReajCandle)       depthEnv |= EnvBit_ReajCandle;

            return (biomes, depthEnv);
        }


        private void UnpackSariaZones(ushort biomes, ushort depthEnv)
        {
            SariaZoneSnow            = (biomes & ZoneBit_Snow)            != 0;
            SariaZoneJungle          = (biomes & ZoneBit_Jungle)          != 0;
            SariaZoneCorrupt         = (biomes & ZoneBit_Corrupt)         != 0;
            SariaZoneCrimson         = (biomes & ZoneBit_Crimson)         != 0;
            SariaZoneHallow          = (biomes & ZoneBit_Hallow)          != 0;
            SariaZoneDesert          = (biomes & ZoneBit_Desert)          != 0;
            SariaZoneGlowingMushroom = (biomes & ZoneBit_GlowingMushroom) != 0;
            SariaZoneGraveyard       = (biomes & ZoneBit_Graveyard)       != 0;
            SariaZoneMeteor          = (biomes & ZoneBit_Meteor)          != 0;
            SariaZoneForest          = (biomes & ZoneBit_Forest)          != 0;
            SariaZoneRain            = (biomes & ZoneBit_Rain)            != 0;
            SariaZoneBeach           = (biomes & ZoneBit_Beach)           != 0;
            SariaZoneDungeon         = (biomes & ZoneBit_Dungeon)         != 0;
            SariaZoneSandstorm       = (biomes & ZoneBit_Sandstorm)       != 0;
            SariaZoneUndergroundDesert = (biomes & ZoneBit_UndergroundDesert) != 0;

            SariaZoneSkyHeight       = (depthEnv & DepthBit_SkyHeight)    != 0;
            SariaZoneSpace           = (depthEnv & DepthBit_Space)        != 0;
            SariaZoneOverworld       = (depthEnv & DepthBit_Overworld)    != 0;
            SariaZoneUnderground     = (depthEnv & DepthBit_Underground)  != 0;
            SariaZoneDirtLayer       = (depthEnv & DepthBit_DirtLayer)    != 0;
            SariaZoneRockLayer       = (depthEnv & DepthBit_RockLayer)    != 0;
            SariaZoneUnderworld      = (depthEnv & DepthBit_Underworld)   != 0;
            SariaHasCampfire         = (depthEnv & EnvBit_Campfire)       != 0;
            SariaHasHeartLantern     = (depthEnv & EnvBit_HeartLantern)   != 0;
            SariaHasStarInBottle     = (depthEnv & EnvBit_StarInBottle)   != 0;
            SariaHasWaterCandle      = (depthEnv & EnvBit_WaterCandle)    != 0;
            SariaHasPeaceCandle      = (depthEnv & EnvBit_PeaceCandle)    != 0;
            SariaHasCalmMindCandle   = (depthEnv & EnvBit_CalmMindCandle)  != 0;
            SariaHasReajCandle       = (depthEnv & EnvBit_ReajCandle)      != 0;
        }

        /// <summary>
        /// Samples SceneMetrics at Saria's world position to populate her own zone fields.
        /// Only runs on the owner's client — results are synced to other clients via SendExtraAI.
    }
}
