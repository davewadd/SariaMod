using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class DerpyRodGlobalNPC
    {
        private static void InstallNativeBossHooks()
        {
            On.Terraria.NPC.VanillaAI += RunControlledBossAI;
            On.Terraria.NPC.TargetClosest += PreserveControlledTarget;
            On.Terraria.NPC.TargetClosestUpgraded += PreserveControlledTargetUpgraded;
            IL.Terraria.NPC.VanillaAI_Inner += KeepControlledPlantAnchors;
            IL.Terraria.NPC.AI_069_DukeFishron += KeepControlledDukeInNormalBiome;
            if (!Main.dedServ)
                IL.Terraria.Main.DrawNPCs += ResolvePlanteraDrawParents;
        }

        private static void RemoveNativeBossHooks()
        {
            On.Terraria.NPC.VanillaAI -= RunControlledBossAI;
            On.Terraria.NPC.TargetClosest -= PreserveControlledTarget;
            On.Terraria.NPC.TargetClosestUpgraded -= PreserveControlledTargetUpgraded;
            IL.Terraria.NPC.VanillaAI_Inner -= KeepControlledPlantAnchors;
            IL.Terraria.NPC.AI_069_DukeFishron -= KeepControlledDukeInNormalBiome;
            IL.Terraria.Main.DrawNPCs -= ResolvePlanteraDrawParents;
        }

        private static void RunControlledBossAI(On.Terraria.NPC.orig_VanillaAI orig, NPC npc)
        {
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (!global.IsDerpyRodSpawned)
            {
                orig(npc);
                return;
            }

            NPC controller = GetController(global.controllerIndex, global.familyId);
            int forcedTarget = GetForcedNativeTarget(npc, global);
            int originalTarget = npc.target;
            bool restoreCurrentTarget = redirectedPlayer && forcedTarget >= 0;
            if (forcedTarget >= 0)
                SetControlledTargetTracking(npc, forcedTarget, false);
            NPC plantera = npc.type == NPCID.Plantera ? npc
                : controller != null && controller.type == NPCID.Plantera ? controller : null;
            bool planteraPart = npc.type == NPCID.PlanterasHook || npc.type == NPCID.PlanterasTentacle;
            bool nightBoss = npc.type == NPCID.SkeletronHead || npc.type == NPCID.SkeletronPrime
                || npc.type == NPCID.EyeofCthulhu;
            bool jungleBoss = plantera != null || npc.type == NPCID.QueenBee;
            bool redirectController = controller != null && redirectedPlayer
                && redirectedPlayerIndex >= 0 && redirectedPlayerIndex < Main.maxPlayers;
            if (plantera == null && !planteraPart && !nightBoss && !jungleBoss && !redirectController)
            {
                try { orig(npc); }
                finally
                {
                    if (restoreCurrentTarget)
                        npc.target = originalTarget;
                }
                return;
            }

            bool dayTime = Main.dayTime;
            int plantBoss = NPC.plantBoss;
            int controllerTarget = controller?.target ?? -1;
            int environmentTargetIndex = jungleBoss ? GetAliveNativeTarget(npc, global) : -1;
            Player environmentTarget = environmentTargetIndex >= 0 ? Main.player[environmentTargetIndex] : null;
            bool zoneJungle = environmentTarget?.ZoneJungle ?? false;
            double worldSurface = Main.worldSurface;
            Span<int> hiddenParts = stackalloc int[Main.maxNPCs * 3];
            int hiddenCount = 0;
            try
            {
                // Hands, arms and hooks also read the parent's target directly.
                // Stand and Patrol may have reset that target while holding it still.
                if (redirectController)
                    controller.target = redirectedPlayerIndex;
                if (nightBoss)
                    Main.dayTime = false;
                if (jungleBoss && environmentTarget != null)
                {
                    environmentTarget.ZoneJungle = true;
                    Main.worldSurface = 0;
                    npc.target = environmentTargetIndex;
                }
                // An orphan attachment must take native parent-loss handling,
                // even if another Plantera is currently in the global slot.
                if (planteraPart)
                    NPC.plantBoss = plantera?.whoAmI ?? -1;
                if (plantera != null)
                {
                    NPC.plantBoss = plantera.whoAmI;
                    // Native Plantera scans every hook/tentacle, without checking
                    // ownership. Keep those scans inside this summoned family.
                    // Leave active set so NewNPC cannot reuse another part's slot.
                    for (int i = 0; i < Main.maxNPCs; i++)
                    {
                        NPC part = Main.npc[i];
                        if (part == null || !part.active
                            || (part.type != NPCID.PlanterasHook && part.type != NPCID.PlanterasTentacle))
                            continue;
                        DerpyRodGlobalNPC partGlobal = part.GetGlobalNPC<DerpyRodGlobalNPC>();
                        if (partGlobal.IsDerpyRodSpawned && partGlobal.familyId == global.familyId)
                            continue;
                        hiddenParts[hiddenCount++] = i;
                        hiddenParts[hiddenCount++] = part.type;
                        hiddenParts[hiddenCount++] = part.aiStyle;
                        part.type = NPCID.None;
                        part.aiStyle = 0;
                    }
                }
                orig(npc);
            }
            finally
            {
                for (int i = 0; i < hiddenCount; i += 3)
                {
                    NPC part = Main.npc[hiddenParts[i]];
                    part.type = hiddenParts[i + 1];
                    part.aiStyle = hiddenParts[i + 2];
                }
                NPC.plantBoss = plantBoss;
                Main.dayTime = dayTime;
                Main.worldSurface = worldSurface;
                if (environmentTarget != null)
                    environmentTarget.ZoneJungle = zoneJungle;
                if (redirectController)
                    controller.target = controllerTarget;
                if (restoreCurrentTarget)
                    npc.target = originalTarget;
            }
        }

        private static void PreserveControlledTarget(
            On.Terraria.NPC.orig_TargetClosest orig, NPC npc, bool faceTarget)
        {
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            if (!global.IsDerpyRodSpawned)
            {
                orig(npc, faceTarget);
                return;
            }

            int forcedTarget = GetForcedNativeTarget(npc, global);
            if (forcedTarget < 0)
            {
                orig(npc, faceTarget);
                return;
            }

            SetControlledTargetTracking(npc, forcedTarget, faceTarget);
        }

        private static void PreserveControlledTargetUpgraded(
            On.Terraria.NPC.orig_TargetClosestUpgraded orig, NPC npc, bool faceTarget, Vector2? checkPosition)
        {
            DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
            int forcedTarget = global.IsDerpyRodSpawned ? GetForcedNativeTarget(npc, global) : -1;
            if (forcedTarget < 0)
                orig(npc, faceTarget, checkPosition);
            else
                SetControlledTargetTracking(npc, forcedTarget, faceTarget);
        }

        private static int GetForcedNativeTarget(NPC npc, DerpyRodGlobalNPC global)
        {
            int forcedTarget = redirectedPlayer ? redirectedPlayerIndex : -1;
            if (forcedTarget < 0)
            {
                NPC controller = GetController(global.controllerIndex, global.familyId);
                if (controller != null)
                    forcedTarget = controller.target;
            }
            return forcedTarget >= 0 && forcedTarget < Main.maxPlayers
                && Main.player[forcedTarget] != null && Main.player[forcedTarget].active
                && !Main.player[forcedTarget].dead && !Main.player[forcedTarget].ghost ? forcedTarget : -1;
        }

        private static void SetControlledTargetTracking(NPC npc, int forcedTarget, bool faceTarget)
        {
            Player player = Main.player[forcedTarget];
            npc.target = forcedTarget;
            npc.targetRect = new Rectangle((int)player.position.X, (int)player.position.Y,
                player.width, player.height);
            if (faceTarget)
            {
                npc.direction = player.Center.X < npc.Center.X ? -1 : 1;
                npc.directionY = player.Center.Y < npc.Center.Y ? -1 : 1;
                if (npc.confused)
                    npc.direction *= -1;
            }
            if ((npc.target != npc.oldTarget || npc.direction != npc.oldDirection
                || npc.directionY != npc.oldDirectionY) && !npc.collideX && !npc.collideY)
                npc.netUpdate = true;
        }
    }
}
