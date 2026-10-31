using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SariaMod.TileGlow;
using SariaMod.Buffs;

namespace SariaMod.Gores
{
    /// <summary>
    /// Manages cold-state timing, lighting, and the shading-preserving body palette.
    /// Native body rendering applies pale artwork before attached ice chunks draw.
    /// OPTIMIZED: Uses Dictionary for O(1) lookups instead of List with O(n) searches
    /// </summary>
    public class FrozenNPCVisualManager : ModSystem
    {
        private class FrozenNPCData
        {
            public int NPCIndex;
            public int CustomTimer;  // Custom timer that's synced across clients
            public int Duration;
            public bool HasEnemyFrozenBuff;
            public bool ProducesIceGores;

            public FrozenNPCData(int npcIndex, int customTimer, int duration)
            {
                NPCIndex = npcIndex;
                CustomTimer = customTimer;
                Duration = duration;
                HasEnemyFrozenBuff = false;
                ProducesIceGores = false;
            }
        }

        // OPTIMIZATION: Changed from List to Dictionary for O(1) lookups by NPC index
        private static Dictionary<int, FrozenNPCData> markedNPCs = new Dictionary<int, FrozenNPCData>();
        private static List<int> keysToRemove = new List<int>(); // Reusable list for cleanup
        public const int ChilledDurationTicks = 1200; // 20 seconds at 60 ticks per second

        // Saturated ice artwork and status metadata retain their existing palette.
        // Living body artwork uses the separate pale, shading-preserving palette.
        public static readonly Color FrozenPaletteColor = new Color(100, 180, 255);

        /// <summary>
        /// Applies the frozen gore palette to world lighting.
        /// </summary>
        public static Color ApplyFrozenPalette(Color lightingColor)
        {
            return new Color(
                (FrozenPaletteColor.R * lightingColor.R) / 255,
                (FrozenPaletteColor.G * lightingColor.G) / 255,
                (FrozenPaletteColor.B * lightingColor.B) / 255,
                lightingColor.A);
        }

        /// <summary>
        /// Validates that an NPC index is within valid bounds
        /// </summary>
        private static bool IsValidNPCIndex(int npcIndex)
        {
            return npcIndex >= 0 && npcIndex < Main.npc.Length;
        }

        public override void Load()
        {
            On.Terraria.NPC.UpdateNPC += Hook_NPC_UpdateNPC_CheckFrozenStatus;
            On.Terraria.NPC.GetNPCColorTintedByBuffs += Hook_NPC_GetNPCColorTintedByBuffs;
        }

        public override void Unload()
        {
            On.Terraria.NPC.UpdateNPC -= Hook_NPC_UpdateNPC_CheckFrozenStatus;
            On.Terraria.NPC.GetNPCColorTintedByBuffs -= Hook_NPC_GetNPCColorTintedByBuffs;
            markedNPCs?.Clear();
            markedNPCs = null;
            keysToRemove?.Clear();
            keysToRemove = null;
            NpcFrozenBodyPalette.Clear();
            Main.QueueMainThreadAction(NpcFrozenBodyPalette.DisposeRetiredTextures);
        }

        public override void PostDrawInterface(SpriteBatch spriteBatch)
        {
            NpcFrozenBodyPalette.DisposeRetiredTextures();
        }

        /// <summary>
        /// Increment all custom timers every game tick, but only if not currently frozen
        /// This runs once per game tick (60 times per second) instead of every frame
        /// </summary>
        public override void PostUpdateEverything()
        {
            keysToRemove.Clear();

            // OPTIMIZATION: Iterate dictionary values directly
            foreach (var kvp in markedNPCs)
            {
                int npcIndex = kvp.Key;
                FrozenNPCData data = kvp.Value;

                if (!IsValidNPCIndex(npcIndex))
                {
                    keysToRemove.Add(npcIndex);
                    continue;
                }

                NPC npc = Main.npc[npcIndex];

                // If the NPC is no longer active, clear the mark immediately so a new
                // NPC that reuses this whoAmI slot doesn't inherit the frozen status.
                if (!npc.active)
                {
                    keysToRemove.Add(npcIndex);
                    continue;
                }

                bool hasFrozenBuff = NpcFrozenController.HasFrozenEffect(npc);
                if (!hasFrozenBuff && data.HasEnemyFrozenBuff)
                    BurningBodyFlameVisuals.ResetNPCFrozenCoverage(npcIndex);
                
                // Only increment if not frozen
                if (!hasFrozenBuff && data.CustomTimer < data.Duration)
                {
                    data.CustomTimer++;
                }
                
                // Remove expired entries
                if (data.CustomTimer >= data.Duration)
                {
                    keysToRemove.Add(npcIndex);
                }
            }

            // Remove expired entries
            foreach (int key in keysToRemove)
            {
                UnmarkNPC(key);
            }
        }

        /// <summary>
        /// Apply a frozen state for an explicit cold event. This does not send a
        /// FreezeNPC request; weapon entry points send their own authoritative request.
        /// </summary>
        public static void MarkNPCAsFrozen(int npcIndex)
        {
            ApplyColdState(npcIndex, 0, true);
        }

        /// <summary>
        /// Apply frozen mark locally only — NO network send.
        /// Called when receiving a FreezeNPC packet on a client.
        /// </summary>
        public static void MarkNPCAsFrozenLocal(int npcIndex)
        {
            ApplyColdState(npcIndex, 0, true);
        }

        /// <summary>
        /// Mark an NPC as frozen for late joiners - called when receiving NPC sync data.
        /// Does not send network packets to avoid infinite loops.
        /// </summary>
        public static void MarkNPCAsFrozenForLateJoiner(int npcIndex)
        {
            if (IsValidNPCIndex(npcIndex)) SetColdState(npcIndex, 0, true);
        }

        /// <summary>
        /// Start or refresh the short blue Chilled state without
        /// applying the immobilizing EnemyFrozen gameplay buff.
        /// </summary>
        public static void MarkNPCAsChilledLocal(int npcIndex)
        {
            if (!IsValidNPCIndex(npcIndex) || Main.npc[npcIndex] == null) return;
            ApplyColdState(npcIndex, 0, Main.npc[npcIndex].HasBuff(ModContent.BuffType<EnemyFrozen>()));
        }

        /// <summary>
        /// Sync a chilled-state timer refresh from the existing SyncTimer packet.
        /// </summary>
        public static void SyncFrozenTimer(int npcIndex, int timerValue)
        {
            if (!IsValidNPCIndex(npcIndex) || Main.npc[npcIndex] == null) return;
            ApplyColdState(npcIndex, timerValue, Main.npc[npcIndex].HasBuff(ModContent.BuffType<EnemyFrozen>()));
        }

        private static void ApplyColdState(int npcIndex, int timerValue, bool frozen)
        {
            if (!IsValidNPCIndex(npcIndex)) return;
            NPC npc = Main.npc[npcIndex];
            if (!NpcThermalStatus.IsWorldNPC(npc)) return;
            bool changed = NpcThermalStatus.ApplyCold(npc);
            changed |= SetColdState(npcIndex, timerValue, frozen);
            NpcThermalStatus.SyncChangedState(npc, changed);
        }

        // Returns whether the synchronized state gained a record or changed
        // between chilled and frozen. Timer maintenance is not a new application.
        private static bool SetColdState(int npcIndex, int timerValue, bool frozen)
        {
            timerValue = System.Math.Clamp(timerValue, 0, ChilledDurationTicks);
            if (markedNPCs.TryGetValue(npcIndex, out FrozenNPCData existing))
            {
                bool changed = existing.CustomTimer >= existing.Duration
                    || existing.HasEnemyFrozenBuff != frozen || !existing.ProducesIceGores;
                if (existing.HasEnemyFrozenBuff && !frozen)
                    BurningBodyFlameVisuals.ResetNPCFrozenCoverage(npcIndex);
                existing.CustomTimer = timerValue;
                existing.HasEnemyFrozenBuff = frozen;
                existing.ProducesIceGores = true;
                return changed;
            }
            markedNPCs[npcIndex] = new FrozenNPCData(npcIndex, timerValue, ChilledDurationTicks)
            {
                HasEnemyFrozenBuff = frozen,
                ProducesIceGores = true
            };
            return true;
        }

        /// <summary>
        /// Maintains an already-active cold buff without changing either buff
        /// array or allowing buff update order to replace a newer Charred state.
        /// </summary>
        public static void RefreshChilledEffect(int npcIndex)
        {
            if (!IsValidNPCIndex(npcIndex)) return;
            NPC npc = Main.npc[npcIndex];
            bool frozen = NpcFrozenController.HasFrozenEffect(npc);
            if (!NpcThermalStatus.IsWorldNPC(npc) || !frozen && (CharredNPCVisualManager.HasCharredEffect(npcIndex)
                || npc.HasBuff(ModContent.BuffType<Burning2>()) || !NpcThermalStatus.HasColdBuff(npc))) return;
            bool changed = SetColdState(npcIndex, 0, frozen);
            NpcThermalStatus.SyncChangedState(npc, changed);
        }

        /// <summary>
        /// Check if an NPC is currently marked as frozen
        /// OPTIMIZATION: O(1) dictionary lookup instead of O(n) list search
        /// </summary>
        public static bool IsNPCFrozen(int npcIndex)
        {
            if (!IsValidNPCIndex(npcIndex))
                return false;

            // OPTIMIZATION: O(1) dictionary lookup
            if (markedNPCs.TryGetValue(npcIndex, out FrozenNPCData data))
            {
                if (data.CustomTimer < data.Duration)
                {
                    return true;
                }
                else
                {
                    UnmarkNPC(npcIndex);
                }
            }
            return false;
        }

        /// <summary>
        /// Check whether the NPC currently has the blue Chilled state that also
        /// changes its death gores to the ice theme.
        /// </summary>
        public static bool HasChilledGoreEffect(int npcIndex)
        {
            if (!IsValidNPCIndex(npcIndex))
                return false;

            if (NpcFrozenController.HasFrozenEffect(Main.npc[npcIndex])) return true;

            if (markedNPCs.TryGetValue(npcIndex, out FrozenNPCData data))
                return data.CustomTimer < data.Duration && data.ProducesIceGores;

            return false;
        }

        /// <summary>
        /// Gets the current chilled timer for NPC synchronization. The timer is
        /// intentionally returned only while the custom chilled/gore state is active.
        /// </summary>
        public static bool TryGetChilledTimer(int npcIndex, out int timerValue)
        {
            timerValue = 0;
            if (!IsValidNPCIndex(npcIndex))
                return false;

            if (markedNPCs.TryGetValue(npcIndex, out FrozenNPCData data)
                && data.CustomTimer < data.Duration
                && data.ProducesIceGores)
            {
                timerValue = System.Math.Clamp(data.CustomTimer, 0, ChilledDurationTicks);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Restores chilled state received as part of an NPC sync packet without
        /// sending another packet back to the server.
        /// </summary>
        public static void MarkNPCAsChilledForLateJoiner(int npcIndex, int timerValue)
        {
            if (!IsValidNPCIndex(npcIndex) || Main.npc[npcIndex] == null) return;
            SetColdState(npcIndex, timerValue, Main.npc[npcIndex].HasBuff(ModContent.BuffType<EnemyFrozen>()));
        }

        /// <summary>
        /// Check whether the active visual record still represents the actual
        /// immobilizing EnemyFrozen buff rather than only Chilled.
        /// </summary>
        public static bool WasActuallyFrozen(int npcIndex)
        {
            if (!IsValidNPCIndex(npcIndex))
                return false;

            if (markedNPCs.TryGetValue(npcIndex, out FrozenNPCData data))
                return data.CustomTimer < data.Duration && data.HasEnemyFrozenBuff;

            return false;
        }

        /// <summary>
        /// Get progress (0-1) of frozen effect duration using custom timer
        /// </summary>
        public static float GetFrozenProgress(int npcIndex)
        {
            if (!IsValidNPCIndex(npcIndex))
                return 0f;

            // OPTIMIZATION: O(1) dictionary lookup
            if (markedNPCs.TryGetValue(npcIndex, out FrozenNPCData data))
            {
                return data.CustomTimer / (float)data.Duration;
            }
            return 0f;
        }

        /// <summary>
        /// Get the frozen tint color for an NPC (used by GlobalNPC.DrawEffects)
        /// Returns null if NPC is not marked or effect has expired
        /// RGB uses the shared frozen palette and alpha carries the fading blend strength.
        /// </summary>
        public static Color? GetFrozenTintColor(int npcIndex)
        {
            if (!IsValidNPCIndex(npcIndex))
                return null;

            if (NpcFrozenController.HasFrozenEffect(Main.npc[npcIndex])) return FrozenPaletteColor;

            // OPTIMIZATION: O(1) dictionary lookup
            if (markedNPCs.TryGetValue(npcIndex, out FrozenNPCData data) && data.CustomTimer < data.Duration)
            {
                float progress = data.CustomTimer / (float)data.Duration;
                
                // Calculate fade multiplier (1.0 at start, 0.0 at end)
                float fadeMultiplier = 1f - progress;
                
                // Alpha represents how strongly to apply the effect (fades over time)
                byte blendAmount = (byte)(fadeMultiplier * 255);
                
                return new Color(
                    FrozenPaletteColor.R,
                    FrozenPaletteColor.G,
                    FrozenPaletteColor.B,
                    blendAmount);
            }
            return null;
        }

        internal static float GetBodyFrostStrength(NPC npc)
        {
            if (NpcFrozenController.HasFrozenEffect(npc)) return 1f;
            if (npc == null || CharredNPCVisualManager.HasCharredEffect(npc.whoAmI)
                || npc.HasBuff(ModContent.BuffType<Burning2>())) return 0f;
            Color? tint = GetFrozenTintColor(npc.whoAmI);
            if (!tint.HasValue) return 0f;
            // Frozen bodies receive the complete pale palette. Chilled bodies
            // retain more original pigment beneath their attached chunks.
            return tint.Value.A / 255f * (WasActuallyFrozen(npc.whoAmI) ? 1f : 0.65f);
        }

        /// <summary>
        /// Vanilla applies Hunter Potion highlighting after GlobalNPC.DrawEffects. For a
        /// marked NPC, run that one color calculation with Hunter vision temporarily
        /// disabled so the shared ice palette survives every vanilla NPC draw path.
        /// Other buff colors and every unmarked NPC still use vanilla behavior unchanged.
        /// </summary>
        private Color Hook_NPC_GetNPCColorTintedByBuffs(
            On.Terraria.NPC.orig_GetNPCColorTintedByBuffs orig,
            NPC self,
            Color npcColor)
        {
            bool validLocalPlayer = Main.myPlayer >= 0 && Main.myPlayer < Main.maxPlayers;
            Player localPlayer = validLocalPlayer ? Main.player[Main.myPlayer] : null;
            bool suppressHunterTint = localPlayer != null &&
                localPlayer.detectCreature &&
                GetFrozenTintColor(self.whoAmI).HasValue;

            if (!suppressHunterTint)
            {
                return orig(self, npcColor);
            }

            bool hunterWasActive = localPlayer.detectCreature;
            localPlayer.detectCreature = false;
            try
            {
                return orig(self, npcColor);
            }
            finally
            {
                localPlayer.detectCreature = hunterWasActive;
            }
        }

        /// <summary>
        /// Remove frozen mark from an NPC
        /// </summary>
        public static void UnmarkNPC(int npcIndex)
        {
            markedNPCs.Remove(npcIndex);
            BurningBodyFlameVisuals.ResetNPCFrozenCoverage(npcIndex);
        }

        /// <summary>
        /// Hook to continuously reset timer while NPC has frozen buff
        /// OPTIMIZATION: Only updates NPCs that are actually frozen, O(1) lookup
        /// </summary>
        private void Hook_NPC_UpdateNPC_CheckFrozenStatus(On.Terraria.NPC.orig_UpdateNPC orig, NPC self, int i)
        {
            orig(self, i);

            bool hasFrozenBuff = NpcFrozenController.HasFrozenEffect(self);
            
            // If NPC has frozen buff, reset its timer to 0 every frame
            if (hasFrozenBuff)
            {
                RefreshChilledEffect(self.whoAmI);
            }
            else
            {
                // NPC no longer has frozen buff - stop resetting the timer
                if (markedNPCs.TryGetValue(self.whoAmI, out FrozenNPCData data))
                {
                    if (data.HasEnemyFrozenBuff)
                        BurningBodyFlameVisuals.ResetNPCFrozenCoverage(self.whoAmI);
                    data.HasEnemyFrozenBuff = false;
                }
            }
        }

        /// <summary>
        /// Clear marked NPCs when world loads to prevent stuck states
        /// </summary>
        public override void OnWorldLoad()
        {
            ClearAllMarkedNPCs();
        }

        /// <summary>
        /// Clear marked NPCs when leaving world to prevent persistence
        /// </summary>
        public override void OnWorldUnload()
        {
            ClearAllMarkedNPCs();
        }

        /// <summary>
        /// Clear marked NPCs before the world is saved and quit
        /// </summary>
        public override void PreSaveAndQuit()
        {
            ClearAllMarkedNPCs();
        }

        /// <summary>
        /// Clear all marked NPCs
        /// </summary>
        public static void ClearAllMarkedNPCs()
        {
            if (markedNPCs != null)
                foreach (int npcIndex in markedNPCs.Keys)
                    BurningBodyFlameVisuals.ResetNPCFrozenCoverage(npcIndex);
            markedNPCs?.Clear();
            NpcFrozenBodyPalette.Clear();
        }
    }
}
