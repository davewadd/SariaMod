using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Items.Strange
{
    public partial class DerpyRodGlobalNPC : GlobalNPC
    {
        private const float CombatTargetRange = 1200f;
        private const float GuardRadius = 600f;
        private const float FollowDistance = 80f;
        private const float FollowTeleportDistance = 1200f;
        private const float FollowStopDistance = 12f;
        private const float PatrolSpeed = 1.8f;
        private const float PatrolTurnDistance = 240f;
        private const int FriendlyContactCooldownTicks = 30;
        private const int FriendlyContactHitboxPadding = 8;
        private const int WyvernPatrolPeriod = 1080;
        private const float WormPatrolWidth = 480f;
        private const float WormPatrolHeight = 240f;

        private static bool redirectedPlayer;
        private static int redirectedPlayerIndex = -1;
        private static Vector2 redirectedPlayerPosition;
        private static Vector2 redirectedPlayerVelocity;
        private static int redirectedPlayerWidth;
        private static int redirectedPlayerHeight;
        private static bool followMovementTarget;
        private static int nextFamilyId;

        private bool followingTarget;
        private bool ignoreTarget;
        private int friendlyContactAttackCooldown;
        private int friendlyContactDefenseCooldown;
        private Vector2 guardPosition;
        private bool atFollowDestination;
        private int originalAIStyle;
        private int segmentHeadIndex = -1;
        private int familyId;
        private int wyvernPatrolTick;
        private int controllerIndex = -1;
        private int combatTargetIndex = -1;
        private bool hasTargetDecision;
        private int spawnHealthPercent = 100;

        public override bool InstancePerEntity => true;

        public override void Load()
        {
            On.Terraria.Collision.CanHitLine += ForceFollowTargetLineInvisible;
            On.Terraria.NPC.SetDefaultsKeepPlayerInteraction += PreserveWormSplitControls;
            On.Terraria.NPC.AI_037_Destroyer += KeepControlledDestroyerActive;
            On.Terraria.NPC.AI_006_Worms += KeepControlledWormActive;
            On.Terraria.NPC.UpdateNPC += KeepSentryPositionAfterUpdate;
            InstallNativeBossHooks();
        }

        public override void Unload()
        {
            On.Terraria.Collision.CanHitLine -= ForceFollowTargetLineInvisible;
            On.Terraria.NPC.SetDefaultsKeepPlayerInteraction -= PreserveWormSplitControls;
            On.Terraria.NPC.AI_037_Destroyer -= KeepControlledDestroyerActive;
            On.Terraria.NPC.AI_006_Worms -= KeepControlledWormActive;
            On.Terraria.NPC.UpdateNPC -= KeepSentryPositionAfterUpdate;
            RemoveNativeBossHooks();
            followMovementTarget = false;
        }

        public bool IsDerpyRodSpawned;
        public int OwnerPlayerIndex = -1;
        public DerpyRodAIMode AIMode = DerpyRodAIMode.Stand;
        public DerpyRodCondition Condition = DerpyRodCondition.None;
        public int DurationSeconds;
        public int PatrolDirection = 1;

        internal static bool IsFollowMovementTargetActive => followMovementTarget;
        internal int GetChainHeadIndex(NPC npc) => segmentHeadIndex >= 0 ? segmentHeadIndex : npc.whoAmI;
        internal int FamilyId => familyId;
        internal int ControllerIndex(NPC npc) => controllerIndex >= 0 ? controllerIndex : npc.whoAmI;
        internal int SpawnHealthPercent
        {
            get => spawnHealthPercent;
            set => spawnHealthPercent = Math.Clamp(value, 1, 100);
        }

        public override void SetDefaults(NPC npc)
        {
            IsDerpyRodSpawned = false;
            OwnerPlayerIndex = -1;
            AIMode = DerpyRodAIMode.Stand;
            Condition = DerpyRodCondition.None;
            DurationSeconds = 0;
            PatrolDirection = 1;
            followingTarget = false;
            ignoreTarget = false;
            friendlyContactAttackCooldown = 0;
            friendlyContactDefenseCooldown = 0;
            guardPosition = Vector2.Zero;
            atFollowDestination = false;
            originalAIStyle = npc.aiStyle;
            segmentHeadIndex = -1;
            familyId = 0;
            wyvernPatrolTick = 0;
            controllerIndex = -1;
            combatTargetIndex = -1;
            hasTargetDecision = false;
            spawnHealthPercent = 100;
            sentryPartPlacementPending = false;
            NoLoot = false;
        }

        public void Configure(
            NPC npc,
            int ownerPlayerIndex,
            DerpyRodAIMode aiMode,
            DerpyRodCondition condition,
            int durationSeconds)
        {
            IsDerpyRodSpawned = true;
            OwnerPlayerIndex = ownerPlayerIndex;
            AIMode = aiMode;
            Condition = condition;
            DurationSeconds = durationSeconds;
            PatrolDirection = npc.direction < 0 ? -1 : 1;
            friendlyContactAttackCooldown = 0;
            friendlyContactDefenseCooldown = 0;
            guardPosition = npc.Center;
            atFollowDestination = false;
            originalAIStyle = npc.aiStyle;
            segmentHeadIndex = -1;
            familyId = ++nextFamilyId;
            if (familyId <= 0)
                familyId = nextFamilyId = 1;
            wyvernPatrolTick = 0;
            controllerIndex = -1;
            combatTargetIndex = -1;
            hasTargetDecision = false;
            spawnHealthPercent = npc.lifeMax > 0
                ? Math.Clamp((int)Math.Round(100d * npc.life / npc.lifeMax), 1, 100) : 100;
            InitializePlantAnchor(npc);
            sentryPartPlacementPending = false;

            if (aiMode == DerpyRodAIMode.Stand)
            {
                // Linked enemies need native AI to create their segments and
                // retain the style that their segment validation expects.
                npc.friendly = false;
                npc.aiStyle = originalAIStyle;
                npc.velocity = Vector2.Zero;
                npc.netUpdate = true;
                return;
            }

            npc.netAlways = true;
            npc.friendly = aiMode == DerpyRodAIMode.Follow;
            npc.aiStyle = originalAIStyle;
            npc.velocity = Vector2.Zero;
            npc.netUpdate = true;
        }

        public override void OnSpawn(NPC npc, IEntitySource source)
        {
            if (source is not EntitySource_Parent parentSource)
                return;

            if (parentSource.Entity is NPC parent)
            {
                DerpyRodGlobalNPC parentGlobal = parent.GetGlobalNPC<DerpyRodGlobalNPC>();
                if (!parentGlobal.IsDerpyRodSpawned)
                    return;

                if (IsNativeWormSegment(npc, parentGlobal.originalAIStyle))
                    InheritSegment(npc, parent, parentGlobal);
                else
                    InheritOffspring(npc, parent, parentGlobal);
            }
            else if (parentSource.Entity is Projectile projectile)
            {
                DerpyRodGlobalProjectile parentGlobal = projectile.GetGlobalProjectile<DerpyRodGlobalProjectile>();
                if (parentGlobal.HasDerpyRodSource)
                {
                    NPC controller = GetController(parentGlobal.SourceNPCIndex, parentGlobal.SourceFamilyId);
                    if (controller != null)
                        InheritOffspring(npc, controller, controller.GetGlobalNPC<DerpyRodGlobalNPC>());
                    else
                    {
                        Configure(npc, parentGlobal.SourceOwnerIndex, parentGlobal.SourceAIMode,
                            parentGlobal.SourceCondition, parentGlobal.SourceDurationSeconds);
                        familyId = parentGlobal.SourceFamilyId;
                        controllerIndex = parentGlobal.SourceNPCIndex;
                        spawnHealthPercent = parentGlobal.SourceHealthPercent;
                        ApplyInheritedSpawnSettings(npc, parentGlobal.SourceConditionTicks);
                    }
                }
            }
        }

        private void InheritOffspring(NPC npc, NPC parent, DerpyRodGlobalNPC parentGlobal)
        {
            Configure(npc, parentGlobal.OwnerPlayerIndex, parentGlobal.AIMode,
                parentGlobal.Condition, parentGlobal.DurationSeconds);
            familyId = parentGlobal.familyId;
            controllerIndex = parentGlobal.ControllerIndex(parent);
            spawnHealthPercent = parentGlobal.spawnHealthPercent;
            if (AIMode != DerpyRodAIMode.Sentry)
                guardPosition = parentGlobal.guardPosition;
            sentryPartPlacementPending = AIMode == DerpyRodAIMode.Sentry && IsAttachedBossPart(npc);
            PatrolDirection = parentGlobal.PatrolDirection;
            ApplyInheritedSpawnSettings(npc, parentGlobal.GetConditionTicks(parent));
        }

        internal int GetConditionTicks(NPC npc)
        {
            int pending = Condition == DerpyRodCondition.Frozen ? DerpyRodFrozenSpawns.GetPendingTicks(npc) : 0;
            if (pending > 0)
                return pending;
            int buffType = GetConditionBuffType();
            int index = buffType > 0 ? npc.FindBuffIndex(buffType) : -1;
            return index >= 0 ? npc.buffTime[index] : 0;
        }

        private int GetConditionBuffType() => Condition switch
        {
            DerpyRodCondition.Chilled => ModContent.BuffType<Frostburn2>(),
            DerpyRodCondition.Burned => ModContent.BuffType<Burning2>(),
            DerpyRodCondition.Frozen => ModContent.BuffType<EnemyFrozen>(),
            _ => 0,
        };

        private void ApplyInheritedSpawnSettings(NPC npc, int conditionTicks)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            if (npc.lifeMax > 0)
                npc.life = Math.Clamp((int)((long)npc.lifeMax * spawnHealthPercent / 100), 1, npc.lifeMax);
            if (Condition == DerpyRodCondition.Frozen)
            {
                DerpyRodFrozenSpawns.Queue(npc, conditionTicks);
                return;
            }
            int buffType = GetConditionBuffType();
            if (buffType > 0 && conditionTicks > 0)
                npc.AddBuff(buffType, conditionTicks);
        }

        private static NPC GetController(int index, int family)
        {
            if (index < 0 || index >= Main.maxNPCs)
                return null;
            NPC npc = Main.npc[index];
            if (npc == null || !npc.active || npc.life <= 0)
                return null;
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            return global.IsDerpyRodSpawned && global.familyId == family ? npc : null;
        }

        private static bool IsAssemblyHead(NPC npc) => npc.type == NPCID.SkeletronHead
            || npc.type == NPCID.SkeletronPrime || npc.type == NPCID.Plantera;

        private static bool IsAttachedBossPart(NPC npc) => npc.type == NPCID.SkeletronHand
            || npc.type == NPCID.PrimeCannon || npc.type == NPCID.PrimeSaw
            || npc.type == NPCID.PrimeVice || npc.type == NPCID.PrimeLaser
            || npc.type == NPCID.PlanterasHook || npc.type == NPCID.PlanterasTentacle;

        private bool NeedsNativeLinks(NPC npc) => IsWormAI(originalAIStyle)
            || IsAssemblyHead(npc) || IsAttachedBossPart(npc);

        private static bool IsWormAI(int style) => style == 6 || style == 37;

        private static bool IsNativeWormSegment(NPC npc, int parentStyle)
        {
            if (npc.aiStyle != parentStyle)
                return false;
            return parentStyle == 37
                ? npc.type == NPCID.TheDestroyerBody || npc.type == NPCID.TheDestroyerTail
                : parentStyle == 6 && npc.type is NPCID.WyvernLegs or NPCID.WyvernBody
                    or NPCID.WyvernBody2 or NPCID.WyvernBody3 or NPCID.WyvernTail
                    or NPCID.EaterofWorldsBody or NPCID.EaterofWorldsTail
                    or NPCID.GiantWormBody or NPCID.GiantWormTail
                    or NPCID.DevourerBody or NPCID.DevourerTail
                    or NPCID.BoneSerpentBody or NPCID.BoneSerpentTail
                    or NPCID.DiggerBody or NPCID.DiggerTail
                    or NPCID.SeekerBody or NPCID.SeekerTail
                    or NPCID.LeechBody or NPCID.LeechTail
                    or NPCID.TombCrawlerBody or NPCID.TombCrawlerTail
                    or NPCID.DuneSplicerBody or NPCID.DuneSplicerTail
                    or NPCID.SolarCrawltipedeBody or NPCID.SolarCrawltipedeTail
                    or NPCID.StardustWormBody or NPCID.StardustWormTail
                    or NPCID.CultistDragonBody1 or NPCID.CultistDragonBody2
                    or NPCID.CultistDragonBody3 or NPCID.CultistDragonBody4 or NPCID.CultistDragonTail
                    or NPCID.BloodEelBody or NPCID.BloodEelTail;
        }

        private static void PreserveWormSplitControls(
            On.Terraria.NPC.orig_SetDefaultsKeepPlayerInteraction orig, NPC npc, int type)
        {
            DerpyRodGlobalNPC previous = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            bool preserve = previous.IsDerpyRodSpawned && previous.originalAIStyle == 6
                && (type == NPCID.EaterofWorldsHead || type == NPCID.EaterofWorldsTail);
            orig(npc, type);
            if (!preserve)
                return;

            // Eater splits replace every per-entity GlobalNPC. Restore controls
            // after that reset; native AI restores its own links and life next.
            DerpyRodGlobalNPC current = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            current.IsDerpyRodSpawned = true;
            current.OwnerPlayerIndex = previous.OwnerPlayerIndex;
            current.AIMode = previous.AIMode;
            current.Condition = previous.Condition;
            current.DurationSeconds = previous.DurationSeconds;
            current.PatrolDirection = previous.PatrolDirection;
            current.guardPosition = previous.guardPosition;
            current.originalAIStyle = npc.aiStyle;
            current.familyId = previous.familyId;
            current.NoLoot = previous.NoLoot;
            current.spawnHealthPercent = previous.spawnHealthPercent;
            current.controllerIndex = type == NPCID.EaterofWorldsHead ? -1 : previous.controllerIndex;
            current.segmentHeadIndex = type == NPCID.EaterofWorldsHead ? -1 : previous.segmentHeadIndex;
            npc.friendly = current.AIMode == DerpyRodAIMode.Follow;
            npc.netAlways = true;
            npc.netUpdate = true;
        }

        private static void KeepControlledDestroyerActive(On.Terraria.NPC.orig_AI_037_Destroyer orig, NPC npc)
        {
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (!global.IsDerpyRodSpawned)
            {
                orig(npc);
                return;
            }
            int aliveTarget = GetAliveNativeTarget(npc, global);
            if (aliveTarget < 0)
            {
                npc.velocity = Vector2.Zero;
                return;
            }

            // Native daytime retreat can deactivate every Destroyer segment,
            // including other test creatures. Limit the night context to this
            // controlled NPC's native AI and restore it even if that AI fails.
            bool dayTime = Main.dayTime;
            int previousTarget = npc.target;
            try
            {
                Main.dayTime = false;
                npc.target = aliveTarget;
                orig(npc);
            }
            finally
            {
                Main.dayTime = dayTime;
                npc.target = previousTarget;
            }
        }

        private static void KeepControlledWormActive(On.Terraria.NPC.orig_AI_006_Worms orig, NPC npc)
        {
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (!global.IsDerpyRodSpawned || global.segmentHeadIndex >= 0)
            {
                orig(npc);
                return;
            }

            int playerIndex = GetAliveNativeTarget(npc, global);
            if (playerIndex < 0)
            {
                npc.velocity = Vector2.Zero;
                return;
            }

            Player target = Main.player[playerIndex];
            bool corrupt = target.ZoneCorrupt;
            bool desert = target.ZoneUndergroundDesert;
            bool dayTime = Main.dayTime;
            double worldSurface = Main.worldSurface;
            int previousTarget = npc.target;
            try
            {
                if (npc.type == NPCID.EaterofWorldsHead || npc.type == NPCID.DevourerHead)
                    target.ZoneCorrupt = true;
                if (npc.type == NPCID.TombCrawlerHead || npc.type == NPCID.DuneSplicerHead)
                    target.ZoneUndergroundDesert = true;
                if (npc.type == NPCID.BloodEelHead)
                    Main.dayTime = false;
                // Underground worms otherwise abandon a surface training target.
                if (npc.type is NPCID.GiantWormHead or NPCID.BoneSerpentHead or NPCID.DiggerHead
                    or NPCID.LeechHead or NPCID.DuneSplicerHead)
                    Main.worldSurface = 0;
                npc.target = playerIndex;
                orig(npc);
            }
            finally
            {
                target.ZoneCorrupt = corrupt;
                target.ZoneUndergroundDesert = desert;
                Main.dayTime = dayTime;
                Main.worldSurface = worldSurface;
                npc.target = previousTarget;
            }
        }

        private static int GetAliveNativeTarget(NPC npc, DerpyRodGlobalNPC global)
        {
            static bool Alive(int index) => index >= 0 && index < Main.maxPlayers
                && Main.player[index] != null && Main.player[index].active
                && !Main.player[index].dead && !Main.player[index].ghost;
            if (Alive(npc.target)) return npc.target;
            if (Alive(global.OwnerPlayerIndex)) return global.OwnerPlayerIndex;
            for (int i = 0; i < Main.maxPlayers; i++)
                if (Alive(i)) return i;
            return -1;
        }

        private void InheritSegment(NPC npc, NPC parent, DerpyRodGlobalNPC parentGlobal)
        {
            IsDerpyRodSpawned = true;
            OwnerPlayerIndex = parentGlobal.OwnerPlayerIndex;
            AIMode = parentGlobal.AIMode;
            Condition = parentGlobal.Condition;
            DurationSeconds = parentGlobal.DurationSeconds;
            PatrolDirection = parentGlobal.PatrolDirection;
            guardPosition = AIMode == DerpyRodAIMode.Sentry ? npc.Center : parentGlobal.guardPosition;
            sentryPartPlacementPending = AIMode == DerpyRodAIMode.Sentry;
            segmentHeadIndex = parentGlobal.segmentHeadIndex >= 0
                ? parentGlobal.segmentHeadIndex : parent.whoAmI;
            originalAIStyle = npc.aiStyle;
            familyId = parentGlobal.familyId;
            controllerIndex = parentGlobal.ControllerIndex(parent);
            spawnHealthPercent = parentGlobal.spawnHealthPercent;
            NoLoot = parentGlobal.NoLoot;
            npc.friendly = AIMode == DerpyRodAIMode.Follow;
            npc.netAlways = true;
            npc.netUpdate = true;

            ApplyInheritedSpawnSettings(npc, parentGlobal.GetConditionTicks(parent));
        }

        private void TryInheritLinkedSegment(NPC npc)
        {
            if (IsDerpyRodSpawned || !IsWormAI(npc.aiStyle))
                return;

            int headIndex = npc.realLife;
            if (npc.type == NPCID.EaterofWorldsBody || npc.type == NPCID.EaterofWorldsTail)
                headIndex = (int)npc.ai[1];
            if (headIndex < 0 || headIndex >= Main.maxNPCs || headIndex == npc.whoAmI)
                return;
            NPC head = Main.npc[headIndex];
            if (head == null || !head.active)
                return;

            DerpyRodGlobalNPC headGlobal = head.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (headGlobal.IsDerpyRodSpawned && IsNativeWormSegment(npc, headGlobal.originalAIStyle))
                InheritSegment(npc, head, headGlobal);
        }

        private void RefreshEaterHeadLink(NPC npc)
        {
            if (segmentHeadIndex < 0 || (npc.type != NPCID.EaterofWorldsBody && npc.type != NPCID.EaterofWorldsTail))
                return;
            int previousIndex = (int)npc.ai[1];
            if (previousIndex < 0 || previousIndex >= Main.maxNPCs || previousIndex == npc.whoAmI)
                return;
            NPC previous = Main.npc[previousIndex];
            if (previous == null || !previous.active)
                return;
            DerpyRodGlobalNPC previousGlobal = previous.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (previousGlobal.IsDerpyRodSpawned && previousGlobal.familyId == familyId)
            {
                segmentHeadIndex = previousGlobal.GetChainHeadIndex(previous);
                controllerIndex = previousGlobal.ControllerIndex(previous);
            }
        }

        public override bool CheckActive(NPC npc)
        {
            if (!IsDerpyRodSpawned || AIMode == DerpyRodAIMode.Stand || npc.life <= 0)
                return true;

            // Derpy Rod NPCs are controlled training companions. Keep them active
            // even when they leave the screen so Follow can bring them back.
            npc.timeLeft = 750;
            npc.netAlways = true;
            return false;
        }

        private static bool ForceFollowTargetLineInvisible(
            On.Terraria.Collision.orig_CanHitLine orig,
            Vector2 position1,
            int width1,
            int height1,
            Vector2 position2,
            int width2,
            int height2)
        {
            if (followMovementTarget)
                return false;

            return orig(position1, width1, height1, position2, width2, height2);
        }

        public bool UsesFriendlyProjectiles(NPC npc)
        {
            return IsDerpyRodSpawned && IsNPCCombatMode(AIMode);
        }

        public bool CanFriendlyProjectileHit(NPC target)
        {
            if (!IsDerpyRodSpawned || target == null || !target.active || IsFamilyMember(target))
                return false;

            return CanModeAttackNPC(AIMode, target);
        }

        public override bool PreAI(NPC npc)
        {
            RestoreRedirectedPlayer();
            followMovementTarget = false;
            followingTarget = false;
            ignoreTarget = false;
            atFollowDestination = false;

            TryInheritLinkedSegment(npc);

            if (!IsDerpyRodSpawned)
                return true;

            RefreshEaterHeadLink(npc);

            if (AIMode == DerpyRodAIMode.Sentry)
                return PrepareSentryAI(npc);

            if (controllerIndex < 0 || GetController(controllerIndex, familyId) == null)
            {
                int selectedTarget = SelectCombatTarget(npc)?.whoAmI ?? -1;
                if (combatTargetIndex != selectedTarget && Main.netMode != NetmodeID.MultiplayerClient)
                    npc.netUpdate = true;
                combatTargetIndex = selectedTarget;
                hasTargetDecision = true;
            }

            if (segmentHeadIndex >= 0)
            {
                SeparateOverlappingSegment(npc);
                // The head controls movement. Native links position the body;
                // segments with attacks still need the head's combat target.
                return PrepareAttachedPartAI(npc);
            }

            if (IsAttachedBossPart(npc))
                return PrepareAttachedPartAI(npc);

            bool needsAssembly = IsAssemblyHead(npc)
                && (npc.type == NPCID.Plantera ? npc.localAI[0] == 0f : npc.ai[0] == 0f);
            bool needsTentacles = npc.type == NPCID.Plantera && npc.localAI[0] == 1f
                && npc.life <= npc.lifeMax / 2;
            // Milkyway Weaver uses worm movement but its entire body is artwork,
            // so it never fills ai[0] with a separately spawned segment.
            if (IsWormAI(originalAIStyle) && npc.type != NPCID.StardustWormHead && npc.ai[0] == 0f
                || needsAssembly || needsTentacles)
            {
                // Even Stand and Patrol need one native update to create the
                // complete chain. Subsequent updates control only its head.
                npc.aiStyle = originalAIStyle;
                npc.target = OwnerIsValid() ? OwnerPlayerIndex : Main.maxPlayers;
                followMovementTarget = AIMode == DerpyRodAIMode.Stand || AIMode == DerpyRodAIMode.Patrol
                    || GetCombatTarget(npc) == null && AIMode != DerpyRodAIMode.Aggressive;
                NPC target = GetCombatTarget(npc);
                if (target != null && OwnerIsValid())
                    BeginNPCTargetRedirect(OwnerPlayerIndex, target);
                return true;
            }

            if (AIMode == DerpyRodAIMode.Stand)
            {
                npc.aiStyle = originalAIStyle;
                StopNPC(npc);
                return false;
            }

            npc.timeLeft = 750;
            npc.netAlways = true;
            npc.friendly = AIMode == DerpyRodAIMode.Follow;

            switch (AIMode)
            {
                case DerpyRodAIMode.Patrol:
                    return false;

                case DerpyRodAIMode.Aggressive:
                    NPC controller = GetController(controllerIndex, familyId);
                    if (controller != null)
                        npc.target = controller.target;
                    return true;

                case DerpyRodAIMode.Follow:
                    return PrepareFollowAI(npc);

                case DerpyRodAIMode.Ignore:
                case DerpyRodAIMode.Feral:
                    return PrepareIgnoreAI(npc);

                case DerpyRodAIMode.AttackAndDefend:
                    return PrepareAttackAndDefendAI(npc);

                default:
                    StopNPC(npc);
                    return false;
            }
        }

        public override void PostAI(NPC npc)
        {
            RestoreRedirectedPlayer();
            followMovementTarget = false;

            if (IsDerpyRodSpawned)
                UpdateControlledWormAppearance(npc);

            if (IsDerpyRodSpawned && AIMode == DerpyRodAIMode.Sentry)
            {
                if (sentryPartPlacementPending)
                {
                    // Native AI gets one update to place a newly-created body
                    // segment or boss attachment before its position is held.
                    guardPosition = npc.Center;
                    sentryPartPlacementPending = false;
                    npc.netUpdate = true;
                }
                HoldSentryPosition(npc);
                return;
            }

            if (IsDerpyRodSpawned && npc.type == NPCID.DemonEye && Main.dayTime)
            {
                // Derpy Rod Demon Eyes stay available for daytime testing instead of
                // inheriting vanilla's upward escape behavior when the sun is out.
                npc.velocity.Y = 0f;
                npc.timeLeft = 750;
            }

            if (!IsDerpyRodSpawned || AIMode == DerpyRodAIMode.Stand)
            {
                if (IsDerpyRodSpawned && (IsWormAI(originalAIStyle) || IsAssemblyHead(npc)) && segmentHeadIndex < 0)
                    StopNPC(npc);
                return;
            }

            if (friendlyContactAttackCooldown > 0)
                friendlyContactAttackCooldown--;
            if (friendlyContactDefenseCooldown > 0)
                friendlyContactDefenseCooldown--;

            if (segmentHeadIndex >= 0 || IsAttachedBossPart(npc))
            {
                npc.friendly = AIMode == DerpyRodAIMode.Follow;
                if (IsNPCCombatMode(AIMode))
                    ApplyFriendlyContactDamage(npc);
                return;
            }

            if (AIMode == DerpyRodAIMode.Patrol)
            {
                UpdatePatrolMovement(npc);
                return;
            }

            if (AIMode == DerpyRodAIMode.Follow)
            {
                npc.friendly = true;
                followMovementTarget = false;
                if (!OwnerIsValid())
                {
                    StopNPC(npc);
                }
                else if (followingTarget)
                {
                    Vector2 targetCenter = GetFollowTargetCenter(npc);
                    if (Vector2.DistanceSquared(npc.Center, targetCenter)
                        > FollowTeleportDistance * FollowTeleportDistance)
                        TryTeleportToFollowSlot(npc, targetCenter);
                }
                else
                {
                    Vector2 targetCenter = GetFollowTargetCenter(npc);
                    if (atFollowDestination
                        || Vector2.DistanceSquared(npc.Center, targetCenter)
                        <= FollowStopDistance * FollowStopDistance)
                    {
                        Vector2 targetPosition = targetCenter
                            - new Vector2(npc.width * 0.5f, npc.height * 0.5f);
                        if (IsSafeTeleportPosition(targetPosition, npc.width, npc.height))
                        {
                            npc.position = targetPosition;
                            atFollowDestination = true;
                            EnterFollowStand(npc);
                        }
                    }
                }
                ApplyFriendlyContactDamage(npc);
                return;
            }

            npc.friendly = false;
            if ((AIMode == DerpyRodAIMode.Ignore || AIMode == DerpyRodAIMode.Feral) && !ignoreTarget)
            {
                StopNPC(npc);
            }
            if (IsNPCCombatMode(AIMode))
                ApplyFriendlyContactDamage(npc);
        }

        public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot)
        {
            if (IsDerpyRodSpawned
                && IsNPCCombatMode(AIMode))
            {
                return false;
            }

            return true;
        }

        public override bool? CanHitNPC(NPC npc, NPC target)
        {
            if (!IsDerpyRodSpawned || target == null || !target.active)
                return null;

            if (IsSameRodFamily(npc, target))
                return false;

            if (IsNPCCombatMode(AIMode))
                return CanModeAttackNPC(AIMode, target);

            return null;
        }

        public override void SendExtraAI(NPC npc, BitWriter bitWriter, BinaryWriter binaryWriter)
        {
            bitWriter.WriteBit(IsDerpyRodSpawned);
            if (!IsDerpyRodSpawned)
                return;

            binaryWriter.Write((byte)(OwnerPlayerIndex < 0 ? 255 : OwnerPlayerIndex));
            binaryWriter.Write((byte)AIMode);
            binaryWriter.Write((byte)Condition);
            binaryWriter.Write((short)DurationSeconds);
            binaryWriter.Write((byte)(PatrolDirection < 0 ? 255 : 1));
            binaryWriter.Write(guardPosition.X);
            binaryWriter.Write(guardPosition.Y);
            binaryWriter.Write((short)segmentHeadIndex);
            binaryWriter.Write((ushort)wyvernPatrolTick);
            binaryWriter.Write(familyId);
            binaryWriter.Write((short)controllerIndex);
            binaryWriter.Write((short)combatTargetIndex);
            binaryWriter.Write((byte)spawnHealthPercent);
        }

        public override void ReceiveExtraAI(NPC npc, BitReader bitReader, BinaryReader binaryReader)
        {
            IsDerpyRodSpawned = bitReader.ReadBit();
            if (!IsDerpyRodSpawned)
            {
                OwnerPlayerIndex = -1;
                AIMode = DerpyRodAIMode.Stand;
                Condition = DerpyRodCondition.None;
                DurationSeconds = 0;
                PatrolDirection = 1;
                segmentHeadIndex = -1;
                familyId = 0;
                wyvernPatrolTick = 0;
                controllerIndex = -1;
                combatTargetIndex = -1;
                hasTargetDecision = false;
                spawnHealthPercent = 100;
                return;
            }

            int savedOwner = binaryReader.ReadByte();
            OwnerPlayerIndex = savedOwner == 255 ? -1 : savedOwner;
            AIMode = (DerpyRodAIMode)binaryReader.ReadByte();
            Condition = (DerpyRodCondition)binaryReader.ReadByte();
            DurationSeconds = binaryReader.ReadInt16();
            PatrolDirection = binaryReader.ReadByte() == 255 ? -1 : 1;
            guardPosition = new Vector2(binaryReader.ReadSingle(), binaryReader.ReadSingle());
            segmentHeadIndex = binaryReader.ReadInt16();
            wyvernPatrolTick = binaryReader.ReadUInt16() % WyvernPatrolPeriod;
            familyId = binaryReader.ReadInt32();
            controllerIndex = binaryReader.ReadInt16();
            combatTargetIndex = binaryReader.ReadInt16();
            hasTargetDecision = true;
            spawnHealthPercent = binaryReader.ReadByte();
            sentryPartPlacementPending = false;
        }

        private NPC SelectCombatTarget(NPC npc)
        {
            if (!IsNPCCombatMode(AIMode))
                return null;
            Vector2 center = AIMode == DerpyRodAIMode.AttackAndDefend ? guardPosition : npc.Center;
            float range = AIMode == DerpyRodAIMode.AttackAndDefend ? GuardRadius : CombatTargetRange;
            // Keep a valid opponent through native charge/retreat phases instead
            // of switching whenever the boss flies nearer another creature.
            if (combatTargetIndex >= 0 && combatTargetIndex < Main.maxNPCs)
            {
                NPC current = Main.npc[combatTargetIndex];
                if (IsEligibleCombatTarget(npc, current)
                    && Vector2.DistanceSquared(center, current.Center) <= range * range)
                    return current;
            }
            NPC closest = null;
            float closestDistance = range * range;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC candidate = Main.npc[i];
                if (!IsEligibleCombatTarget(npc, candidate))
                    continue;
                float distance = Vector2.DistanceSquared(center, candidate.Center);
                if (distance >= closestDistance)
                    continue;
                closest = candidate;
                closestDistance = distance;
            }
            return closest;
        }

        private NPC GetCombatTarget(NPC npc)
        {
            NPC controller = GetController(controllerIndex, familyId) ?? npc;
            DerpyRodGlobalNPC global = controller.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (!global.hasTargetDecision)
            {
                global.combatTargetIndex = global.SelectCombatTarget(controller)?.whoAmI ?? -1;
                global.hasTargetDecision = true;
            }
            int index = global.combatTargetIndex;
            if (index < 0 || index >= Main.maxNPCs)
                return null;
            NPC target = Main.npc[index];
            return IsEligibleCombatTarget(npc, target) ? target : null;
        }

        private bool PrepareAttachedPartAI(NPC npc)
        {
            // Segments, hands, weapons and vines keep native attachment movement.
            // Only the head chooses a combat target or reserves a follow slot.
            npc.aiStyle = originalAIStyle;
            npc.friendly = AIMode == DerpyRodAIMode.Follow;
            npc.timeLeft = 750;
            NPC controller = GetController(controllerIndex, familyId);
            if (controller == null)
                return true; // Native AI handles the destroyed parent.
            NPC target = GetCombatTarget(npc);
            int playerIndex = FindTargetPlayer(controller);
            if (AIMode == DerpyRodAIMode.Aggressive)
            {
                npc.target = controller.target;
                return true;
            }
            if (playerIndex < 0)
            {
                StopNPC(npc);
                return false;
            }
            if (target != null)
                BeginNPCTargetRedirect(playerIndex, target);
            else
                BeginPlayerRedirect(playerIndex, controller.Center);
            npc.target = playerIndex;
            followMovementTarget = target == null;
            return true;
        }

        private bool PrepareFollowAI(NPC npc)
        {
            if (!OwnerIsValid())
            {
                StopNPC(npc);
                return false;
            }

            Vector2 targetCenter = GetFollowTargetCenter(npc);
            bool tooFarFromFollowSlot = Vector2.DistanceSquared(npc.Center, targetCenter)
                > FollowTeleportDistance * FollowTeleportDistance;

            if (tooFarFromFollowSlot && TryTeleportToFollowSlot(npc, targetCenter))
                return false;

            NPC target = GetCombatTarget(npc);
            int targetPlayerIndex = OwnerPlayerIndex;

            if (target != null)
            {
                PreparePlantPursuitAnchor(npc, target.Center);
                // With a target, use the selected NPC's normal attack AI. The
                // owner's player copy is placed at the hostile NPC and restored
                // immediately after this NPC's AI update.
                npc.friendly = false;
                npc.aiStyle = originalAIStyle;
                followMovementTarget = false;
                BeginNPCTargetRedirect(targetPlayerIndex, target);
                npc.target = targetPlayerIndex;
                followingTarget = true;
                return true;
            }

            if (Vector2.DistanceSquared(npc.Center, targetCenter)
                <= FollowStopDistance * FollowStopDistance)
            {
                Vector2 targetPosition = targetCenter
                    - new Vector2(npc.width * 0.5f, npc.height * 0.5f);
                if (IsSafeTeleportPosition(targetPosition, npc.width, npc.height))
                {
                    npc.position = targetPosition;
                    atFollowDestination = true;
                    EnterFollowStand(npc);
                    return false;
                }
            }

            if (IsWormAI(originalAIStyle) || IsAssemblyHead(npc))
            {
                // Vanilla wyverns continually fly past a target and circle back.
                // Arrive at the owner's slot instead, keeping the native chain.
                Vector2 offset = targetCenter - npc.Center;
                float distance = offset.Length();
                if (distance <= 0.01f)
                {
                    StopNPC(npc);
                    return false;
                }
                Vector2 desiredVelocity = offset * (Math.Min(8f, distance * 0.1f) / distance);
                npc.velocity = Vector2.Lerp(npc.velocity, desiredVelocity, 0.12f);
                if (IsWormAI(originalAIStyle))
                    FaceWormMovement(npc, npc.velocity);
                npc.target = targetPlayerIndex;
                return false;
            }

            // The follower slot is a real vanilla-AI movement target, but it is
            // deliberately invisible to all collision/line-of-sight checks while
            // this AI update runs. That makes ranged NPCs walk toward the slot
            // without treating it as something to attack.
            npc.friendly = false;
            npc.aiStyle = originalAIStyle;
            PreparePlantPursuitAnchor(npc, targetCenter);
            BeginPlayerRedirect(targetPlayerIndex, targetCenter);
            npc.target = targetPlayerIndex;
            followMovementTarget = true;
            return true;
        }

        private bool PrepareIgnoreAI(NPC npc)
        {
            NPC target = GetCombatTarget(npc);
            if (target == null)
            {
                StopNPC(npc);
                return false;
            }

            int targetPlayerIndex = FindTargetPlayer(npc);
            if (targetPlayerIndex < 0)
            {
                StopNPC(npc);
                return false;
            }

            PreparePlantPursuitAnchor(npc, target.Center);
            BeginNPCTargetRedirect(targetPlayerIndex, target);
            npc.aiStyle = originalAIStyle;
            npc.target = targetPlayerIndex;
            ignoreTarget = true;
            return true;
        }

        private bool PrepareAttackAndDefendAI(NPC npc)
        {
            NPC target = GetCombatTarget(npc);
            if (target == null)
            {
                return PrepareReturnToGuard(npc);
            }

            int targetPlayerIndex = FindTargetPlayer(npc);
            if (targetPlayerIndex < 0)
            {
                StopNPC(npc);
                return false;
            }

            PreparePlantPursuitAnchor(npc, target.Center);
            BeginNPCTargetRedirect(targetPlayerIndex, target);
            npc.aiStyle = originalAIStyle;
            npc.target = targetPlayerIndex;
            followingTarget = true;
            return true;
        }

        private static Vector2 GetFollowTargetCenter(NPC npc)
        {
            Player owner = Main.player[npc.GetGlobalNPC<DerpyRodGlobalNPC>().OwnerPlayerIndex];
            float facingDirection = owner.direction < 0 ? -1f : 1f;
            int followerCount = 0;
            int followerSlot = 0;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC candidate = Main.npc[i];
                if (!candidate.active)
                    continue;

                DerpyRodGlobalNPC candidateGlobal = candidate.GetGlobalNPC<DerpyRodGlobalNPC>();
                if (!candidateGlobal.IsDerpyRodSpawned
                    || candidateGlobal.segmentHeadIndex >= 0
                    || IsAttachedBossPart(candidate)
                    || candidateGlobal.AIMode != DerpyRodAIMode.Follow
                    || candidateGlobal.OwnerPlayerIndex != npc.GetGlobalNPC<DerpyRodGlobalNPC>().OwnerPlayerIndex)
                {
                    continue;
                }

                followerCount++;
                if (candidate.whoAmI < npc.whoAmI)
                    followerSlot++;
            }

            float sideOffset = (followerSlot - (followerCount - 1) * 0.5f) * 36f;
            return owner.Center + new Vector2(-facingDirection * FollowDistance, sideOffset);
        }

        private void UpdatePatrolMovement(NPC npc)
        {
            if (IsWormAI(originalAIStyle))
            {
                wyvernPatrolTick = (wyvernPatrolTick + 1) % WyvernPatrolPeriod;
                float phase = wyvernPatrolTick * MathHelper.TwoPi / WyvernPatrolPeriod;
                Vector2 destination = guardPosition + new Vector2(
                    PatrolDirection * WormPatrolWidth * (float)Math.Sin(phase),
                    WormPatrolHeight * (float)Math.Sin(phase * 2f));
                npc.velocity = destination - npc.Center;
                FaceWormMovement(npc, npc.velocity);
                npc.target = Main.maxPlayers;
                return;
            }

            float speed = npc.noGravity ? 2.4f : PatrolSpeed;
            float destinationX = guardPosition.X + PatrolDirection * PatrolTurnDistance;
            float remaining = destinationX - npc.Center.X;
            Vector2 step = new Vector2(PatrolDirection * Math.Min(speed, Math.Abs(remaining)), 0f);
            bool blocked = !npc.noTileCollide && Math.Abs(Collision.TileCollision(
                npc.position, step, npc.width, npc.height).X) < Math.Abs(step.X) * 0.5f;
            if (remaining * PatrolDirection <= speed || blocked)
            {
                PatrolDirection *= -1;
                npc.netUpdate = true;
            }
            // Let UpdateNPC apply gravity, collision and animation after PostAI.
            // Position is never rewound to oldPosition and falling speed survives.
            npc.velocity.X = PatrolDirection * speed;
            if (npc.noGravity)
                npc.velocity.Y = Math.Clamp(guardPosition.Y - npc.Center.Y, -speed, speed);
            npc.direction = npc.spriteDirection = PatrolDirection;
            npc.target = Main.maxPlayers;
            UpdateMobilePlantAnchor(npc);
        }

        private static void FaceWyvernMovement(NPC npc, Vector2 movement)
        {
            if (movement.LengthSquared() <= 0.0001f)
                return;

            npc.rotation = (float)Math.Atan2(movement.Y, movement.X) + 1.57f;
            if (movement.X != 0f)
            {
                npc.direction = movement.X < 0f ? -1 : 1;
                // Native Wyvern artwork uses the opposite facing convention.
                npc.spriteDirection = -npc.direction;
            }
        }

        private static void StopNPC(NPC npc)
        {
            npc.velocity.X = 0f;
            if (npc.noGravity)
                npc.velocity.Y = 0f;
            npc.target = Main.maxPlayers;
        }

        private void EnterFollowStand(NPC npc)
        {
            npc.aiStyle = originalAIStyle;
            StopNPC(npc);
        }

        private static bool TryTeleportToFollowSlot(NPC npc, Vector2 targetCenter)
        {
            Vector2 targetPosition = targetCenter
                - new Vector2(npc.width * 0.5f, npc.height * 0.5f);
            if (!IsSafeTeleportPosition(targetPosition, npc.width, npc.height))
                return false;

            Vector2 teleportOffset = targetPosition - npc.position;
            MovePlantAnchor(npc, teleportOffset);
            npc.position = targetPosition;
            npc.velocity = Vector2.Zero;
            npc.target = Main.maxPlayers;
            npc.collideX = false;
            npc.collideY = false;
            npc.netUpdate = true;
            DerpyRodGlobalNPC headGlobal = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (IsAssemblyHead(npc))
            {
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC part = Main.npc[i];
                    if (!part.active || !IsAttachedBossPart(part))
                        continue;
                    DerpyRodGlobalNPC partGlobal = part.GetGlobalNPC<DerpyRodGlobalNPC>();
                    if (!partGlobal.IsDerpyRodSpawned || partGlobal.familyId != headGlobal.familyId
                        || partGlobal.controllerIndex != npc.whoAmI)
                        continue;
                    part.position += teleportOffset;
                    part.oldPosition += teleportOffset;
                    if (part.type == NPCID.PlanterasHook)
                    {
                        part.ai[0] = part.ai[1] = 0f;
                        part.localAI[0] = 0f;
                    }
                    part.velocity = Vector2.Zero;
                    part.netUpdate = true;
                }
            }
            if (IsWormAI(headGlobal.originalAIStyle))
            {
                int nextIndex = (int)npc.ai[0];
                for (int remaining = Main.maxNPCs; remaining > 0 && nextIndex > 0 && nextIndex < Main.maxNPCs; remaining--)
                {
                    NPC segment = Main.npc[nextIndex];
                    if (!segment.active || segment.whoAmI == npc.whoAmI)
                        break;

                    DerpyRodGlobalNPC segmentGlobal = segment.GetGlobalNPC<DerpyRodGlobalNPC>();
                    if (!segmentGlobal.IsDerpyRodSpawned || segmentGlobal.familyId != headGlobal.familyId
                        || !IsNativeWormSegment(segment, headGlobal.originalAIStyle))
                        break;

                    segment.position += teleportOffset;
                    segment.oldPosition += teleportOffset;
                    for (int j = 0; j < segment.oldPos.Length; j++)
                        segment.oldPos[j] += teleportOffset;
                    segment.velocity = Vector2.Zero;
                    segment.netUpdate = true;
                    segmentGlobal.segmentHeadIndex = npc.whoAmI;
                    int followingIndex = (int)segment.ai[0];
                    if (followingIndex == nextIndex)
                        break;
                    nextIndex = followingIndex;
                }
            }
            return true;
        }

        private static bool IsSafeTeleportPosition(Vector2 position, int width, int height)
        {
            if (position.X < 0f
                || position.Y < 0f
                || position.X + width > Main.maxTilesX * 16f
                || position.Y + height > Main.maxTilesY * 16f)
            {
                return false;
            }

            return !Collision.SolidCollision(position, width, height, true);
        }

        private static void BeginPlayerRedirect(int playerIndex, Vector2 targetCenter)
        {
            if (playerIndex < 0 || playerIndex >= Main.maxPlayers)
                return;

            Player targetPlayer = Main.player[playerIndex];
            redirectedPlayer = true;
            redirectedPlayerIndex = playerIndex;
            redirectedPlayerPosition = targetPlayer.position;
            redirectedPlayerVelocity = targetPlayer.velocity;
            redirectedPlayerWidth = targetPlayer.width;
            redirectedPlayerHeight = targetPlayer.height;
            targetPlayer.position = targetCenter - new Vector2(targetPlayer.width * 0.5f, targetPlayer.height * 0.5f);
            targetPlayer.velocity = Vector2.Zero;
        }

        private static void BeginNPCTargetRedirect(int playerIndex, NPC target)
        {
            BeginPlayerRedirect(playerIndex, target.Center);
            if (!redirectedPlayer)
                return;
            Player player = Main.player[playerIndex];
            player.width = target.width;
            player.height = target.height;
            player.position = target.position;
            player.velocity = target.velocity;
        }

        private static NPC FindTrainingDummy(NPC npc, float maxRange)
        {
            NPC closest = null;
            float closestDistance = maxRange * maxRange;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC candidate = Main.npc[i];
                if (!candidate.active || candidate.type != NPCID.TargetDummy || candidate.life <= 0)
                    continue;

                float distance = Vector2.DistanceSquared(npc.Center, candidate.Center);
                if (distance >= closestDistance)
                    continue;

                closest = candidate;
                closestDistance = distance;
            }

            return closest;
        }

        private static NPC FindNearestNPC(
            NPC npc,
            bool wantFriendly,
            float maxRange)
        {
            NPC closest = null;
            float closestDistance = maxRange * maxRange;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC candidate = Main.npc[i];
                if (!candidate.active
                    || candidate.whoAmI == npc.whoAmI
                    || candidate.life <= 0
                    || IsSameRodFamily(npc, candidate)
                    || IsFriendlyTarget(candidate) != wantFriendly)
                {
                    continue;
                }

                float distance = Vector2.DistanceSquared(npc.Center, candidate.Center);
                if (distance >= closestDistance)
                    continue;

                closest = candidate;
                closestDistance = distance;
            }

            return closest;
        }

        private static bool IsFriendlyTarget(NPC npc)
        {
            return npc.friendly || npc.type == NPCID.TargetDummy;
        }

        private static bool IsSameRodFamily(NPC npc, NPC target)
        {
            DerpyRodGlobalNPC sourceGlobal = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            DerpyRodGlobalNPC targetGlobal = target.GetGlobalNPC<DerpyRodGlobalNPC>();
            return sourceGlobal.IsDerpyRodSpawned && targetGlobal.IsDerpyRodSpawned
                && sourceGlobal.familyId != 0 && sourceGlobal.familyId == targetGlobal.familyId;
        }

        private bool IsFamilyMember(NPC target)
        {
            DerpyRodGlobalNPC targetGlobal = target.GetGlobalNPC<DerpyRodGlobalNPC>();
            return familyId != 0 && targetGlobal.IsDerpyRodSpawned && familyId == targetGlobal.familyId;
        }

        private static bool IsGuardTarget(NPC npc)
        {
            return npc.type == NPCID.TargetDummy || !IsFriendlyTarget(npc);
        }

        private void KeepInsideGuardRadius(NPC npc)
        {
            Vector2 offset = npc.Center - guardPosition;
            float distance = offset.Length();
            if (distance <= GuardRadius || distance <= 0.01f)
                return;

            npc.Center = guardPosition + offset * (GuardRadius / distance);
            npc.velocity = Vector2.Zero;
            npc.netUpdate = true;
        }

        private void ApplyFriendlyContactDamage(NPC npc)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || npc.damage <= 0)
                return;

            Rectangle contactHitbox = npc.Hitbox;
            contactHitbox.Inflate(FriendlyContactHitboxPadding, FriendlyContactHitboxPadding);

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC target = Main.npc[i];
                if (!target.active
                    || target.life <= 0
                    || target.whoAmI == npc.whoAmI
                    || IsSameRodFamily(npc, target)
                    || !IsEligibleCombatTarget(npc, target)
                    || !contactHitbox.Intersects(target.Hitbox))
                {
                    continue;
                }

                if (friendlyContactAttackCooldown <= 0)
                {
                    if (DealControlledContactDamage(npc, target))
                        friendlyContactAttackCooldown = FriendlyContactCooldownTicks;
                }

                DerpyRodGlobalNPC targetGlobal = target.GetGlobalNPC<DerpyRodGlobalNPC>();
                if (friendlyContactDefenseCooldown <= 0 && target.damage > 0
                    && (!targetGlobal.IsDerpyRodSpawned || !IsNPCCombatMode(targetGlobal.AIMode)))
                {
                    if (DealControlledContactDamage(target, npc))
                        friendlyContactDefenseCooldown = FriendlyContactCooldownTicks;
                }

                if (!npc.active)
                    return;
            }
        }

        private int FindTargetPlayer(NPC npc)
        {
            if (OwnerIsValid())
                return OwnerPlayerIndex;

            int closestPlayer = -1;
            float closestDistance = float.MaxValue;
            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player player = Main.player[i];
                if (!player.active || player.dead || player.ghost)
                    continue;

                float distance = Vector2.DistanceSquared(npc.Center, player.Center);
                if (distance >= closestDistance)
                    continue;

                closestPlayer = i;
                closestDistance = distance;
            }

            return closestPlayer;
        }

        private bool OwnerIsValid()
        {
            return OwnerPlayerIndex >= 0
                && OwnerPlayerIndex < Main.maxPlayers
                && Main.player[OwnerPlayerIndex].active
                && !Main.player[OwnerPlayerIndex].dead
                && !Main.player[OwnerPlayerIndex].ghost;
        }

        private static void RestoreRedirectedPlayer()
        {
            if (!redirectedPlayer)
                return;

            if (redirectedPlayerIndex >= 0 && redirectedPlayerIndex < Main.maxPlayers)
            {
                Player player = Main.player[redirectedPlayerIndex];
                if (player != null)
                {
                    player.position = redirectedPlayerPosition;
                    player.velocity = redirectedPlayerVelocity;
                    player.width = redirectedPlayerWidth;
                    player.height = redirectedPlayerHeight;
                }
            }

            redirectedPlayer = false;
            redirectedPlayerIndex = -1;
            redirectedPlayerPosition = Vector2.Zero;
            redirectedPlayerVelocity = Vector2.Zero;
            redirectedPlayerWidth = redirectedPlayerHeight = 0;
        }
    }
}
