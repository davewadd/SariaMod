using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Gores;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod
{
    /// <summary>
    /// Draws small fire and ice status sprites directly on opaque entity pixels.
    /// These are draw effects only and never create Flame projectiles or Gore objects.
    /// </summary>
    internal static class BurningBodyFlameVisuals
    {
        private const int FlameFrameCount = 6;
        private const int MinimumBodyVisualCount = 3;
        private const float BodyVisualSizeStep = 42f;
        private const byte OpaqueAlphaThreshold = 48;
        private const int MaximumCachedMasks = 1024;
        private const int MaximumCachedMaskBytes = 32 * 1024 * 1024;
        private const float MinimumPlayerFlameSpacingSquared = 64f;
        private const float MinimumPlayerIceSpacingSquared = 49f;
        private const float MinimumBodyFlameScale = 0.24f;
        private const float MaximumBodyFlameScale = 0.78f;
        private const float MinimumBodyFlameGeometryScale = 0.55f;
        private const float MaximumBodyFlameGeometryScale = 1.35f;
        private const float FlameReferenceBodyWidth = 24f;
        private const float FlameScaleVariationMinimum = 0.88f;
        private const float FlameScaleVariationMaximum = 1.12f;
        private const float PlayerIceGoreScaleMinimum = 0.30f;
        private const float PlayerIceGoreScaleMaximum = 0.42f;
        private const int PlayerIceFadeTransitionTicks = 120;

        // Flame's later frames begin before the full 64-pixel cell ends. These
        // baselines keep the following frame from bleeding into the current one.
        private static readonly int[] FlameBodyBaselineSourceYs = { 34, 35, 37, 38, 38, 35 };

        // The first three anchors cover a normal body. Large NPCs progressively
        // receive the remaining anchors so the extra flames stay well spread out.
        private static readonly Vector2[] BodyAnchors =
        {
            new Vector2(0.00f, 0.22f),
            new Vector2(-0.28f, -0.06f),
            new Vector2(0.28f, -0.14f),
            new Vector2(-0.18f, -0.35f),
            new Vector2(0.22f, 0.35f),
            new Vector2(0.13f, -0.43f),
            new Vector2(-0.36f, 0.28f),
            new Vector2(-0.40f, -0.28f),
            new Vector2(0.40f, 0.10f),
            new Vector2(0.00f, 0.42f),
            new Vector2(0.00f, -0.20f),
            new Vector2(-0.10f, 0.08f)
        };

        // Keep the player face clear. The large shard is reserved for the lower
        // body, while the two small shards sit out on the sides of the torso.
        private static readonly Vector2[] PlayerIceAnchors =
        {
            new Vector2(0.00f, 0.34f),
            new Vector2(-0.38f, 0.10f),
            new Vector2(0.38f, 0.16f)
        };

        private static readonly Dictionary<SpriteMaskKey, SpriteAlphaMask> AlphaMaskCache =
            new Dictionary<SpriteMaskKey, SpriteAlphaMask>();
        private static readonly Queue<SpriteMaskKey> AlphaMaskCacheOrder = new Queue<SpriteMaskKey>();
        private static readonly int[] PlayerBodyDrawStarts = new int[Main.maxPlayers];
        private static readonly List<DrawData>[] PlayerBodyDrawCaches = new List<DrawData>[Main.maxPlayers];
        // Keep a stable size choice for each ice attachment, with room to adapt
        // when the visible body grows. This is cosmetic state, reset on slot reuse.
        private static readonly byte[] NpcIceGoreVariants =
            new byte[Main.maxNPCs * NpcIceBodyLayout.MaximumAttachments];
        private static readonly NpcStatusAttachments[] NpcAttachments = new NpcStatusAttachments[Main.maxNPCs];
        private static readonly HashSet<int> CoatingDiagnosticTypes = new();
        private const int MaximumSavedBodyPatterns = 256;
        private static readonly Dictionary<SpriteMaskKey, NpcIceBodyLayout[]> SavedBodyPatterns = new();
        private static readonly Queue<SpriteMaskKey> SavedBodyPatternOrder = new();
        // Cosmetic client state only. Normal player buff synchronization determines
        // when each observer starts these short fades.
        private static readonly int[] PlayerFlameFadeTicks = new int[Main.maxPlayers];
        private static readonly int[] PlayerIceFadeTicks = new int[Main.maxPlayers];
        private static bool playerFadeDiagnosticsLogged;
        private static Texture2D cachedFlameTexture;
        private static Texture2D cachedIceGore1Texture;
        private static Texture2D cachedIceGore2Texture;
        private static int cachedMaskBytes;

        internal static void ClearCache()
        {
            NpcFrozenBodyCoating.Clear();
            CoatingDiagnosticTypes.Clear();
            foreach (SpriteAlphaMask mask in AlphaMaskCache.Values)
                mask.CacheTracked = false;
            AlphaMaskCache.Clear();
            AlphaMaskCacheOrder.Clear();
            cachedFlameTexture = null;
            cachedIceGore1Texture = null;
            cachedIceGore2Texture = null;
            cachedMaskBytes = 0;
            PerformanceProfiler.SetCounter(PerformanceCounter.MaskCacheEntries, 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.MaskCacheBytes, 0);
            Array.Clear(PlayerBodyDrawStarts, 0, PlayerBodyDrawStarts.Length);
            Array.Clear(PlayerBodyDrawCaches, 0, PlayerBodyDrawCaches.Length);
            Array.Clear(NpcIceGoreVariants, 0, NpcIceGoreVariants.Length);
            Array.Clear(NpcAttachments, 0, NpcAttachments.Length);
            SavedBodyPatterns.Clear();
            SavedBodyPatternOrder.Clear();
            ClearPlayerFlameFades();
            ClearPlayerIceFades();
            playerFadeDiagnosticsLogged = false;
        }

        internal static void ResetNPCIceGoreVariants(int npcIndex)
        {
            if (npcIndex < 0 || npcIndex >= Main.maxNPCs)
            {
                return;
            }

            Array.Clear(NpcIceGoreVariants, npcIndex * NpcIceBodyLayout.MaximumAttachments,
                NpcIceBodyLayout.MaximumAttachments);
            NpcAttachments[npcIndex]?.ClearFrozenCoverage();
            NpcAttachments[npcIndex] = null;
        }

        internal static void ClearNPCAttachments()
        {
            NpcFrozenBodyCoating.Clear();
            CoatingDiagnosticTypes.Clear();
            Array.Clear(NpcAttachments, 0, NpcAttachments.Length);
            Array.Clear(NpcIceGoreVariants, 0, NpcIceGoreVariants.Length);
            SavedBodyPatterns.Clear();
            SavedBodyPatternOrder.Clear();
        }

        internal static void ResetNPCFrozenCoverage(int npcIndex)
        {
            if ((uint)npcIndex < (uint)NpcAttachments.Length && NpcAttachments[npcIndex] != null)
                NpcAttachments[npcIndex].ClearFrozenCoverage();
        }

        internal static void ClearPlayerFlameFades()
        {
            Array.Clear(PlayerFlameFadeTicks, 0, PlayerFlameFadeTicks.Length);
        }

        internal static void ClearPlayerIceFades()
        {
            Array.Clear(PlayerIceFadeTicks, 0, PlayerIceFadeTicks.Length);
        }

        internal static void UpdatePlayerFlameFades()
        {
            if (Main.dedServ)
            {
                return;
            }

            Player[] players = Main.player;
            int playerCount = players?.Length ?? 0;
            int boundedPlayerCount = Math.Min(PlayerFlameFadeTicks.Length, playerCount);
            if (!playerFadeDiagnosticsLogged)
            {
                int activePlayerCount = 0;
                for (int i = 0; i < boundedPlayerCount; i++)
                {
                    if (players[i]?.active == true)
                    {
                        activePlayerCount++;
                    }
                }

                SariaDebug.LogSilent(
                    "PlayerVisuals",
                    $"PLAYER_FADE_INIT tick={Main.GameUpdateCount} " +
                    $"mainMaxPlayers={Main.maxPlayers} playerArrayLength={playerCount} " +
                    $"fadeArrayLength={PlayerFlameFadeTicks.Length} activePlayers={activePlayerCount}");
                playerFadeDiagnosticsLogged = true;
            }

            for (int i = 0; i < boundedPlayerCount; i++)
            {
                Player player = players[i];
                if (player == null || !player.active || player.dead)
                {
                    PlayerFlameFadeTicks[i] = 0;
                    PlayerIceFadeTicks[i] = 0;
                    continue;
                }
                else if (IsPlayerBurning2Active(player))
                {
                    PlayerFlameFadeTicks[i] = CharredNPCVisualManager.BodyFlameFadeOutTicks;
                }
                else if (PlayerFlameFadeTicks[i] > 0)
                {
                    PlayerFlameFadeTicks[i]--;
                }

                if (IsPlayerIceActive(player))
                {
                    if (PlayerIceFadeTicks[i] < PlayerIceFadeTransitionTicks)
                    {
                        PlayerIceFadeTicks[i]++;
                    }
                }
                else if (PlayerIceFadeTicks[i] > 0)
                {
                    PlayerIceFadeTicks[i]--;
                }
            }

            for (int i = boundedPlayerCount; i < PlayerFlameFadeTicks.Length; i++)
            {
                PlayerFlameFadeTicks[i] = 0;
                PlayerIceFadeTicks[i] = 0;
            }
        }

        internal static bool IsPlayerBurning2Active(Player player)
        {
            return player != null
                && player.active
                && (player.HasBuff(ModContent.BuffType<Burning2>())
                    || player.HasBuff(ModContent.BuffType<Extinguished>())
                    || (player.TryGetModPlayer(out FairyPlayer fairyPlayer)
                        && fairyPlayer.Burning2));
        }

        internal static float GetPlayerFlameOpacity(Player player)
        {
            if (player == null || player.whoAmI < 0 || player.whoAmI >= PlayerFlameFadeTicks.Length)
            {
                return 0f;
            }

            if (IsPlayerBurning2Active(player))
            {
                return 1f;
            }

            return PlayerFlameFadeTicks[player.whoAmI]
                / (float)CharredNPCVisualManager.BodyFlameFadeOutTicks;
        }

        internal static bool IsPlayerIceActive(Player player)
        {
            return player != null
                && player.active
                && (player.HasBuff(ModContent.BuffType<Frostburn2>())
                    || player.HasBuff(ModContent.BuffType<Frostburn3>())
                    || player.HasBuff(ModContent.BuffType<Frozen2>())
                    || player.HasBuff(BuffID.Chilled)
                    || player.frozen
                    || (player.TryGetModPlayer(out FairyPlayer fairyPlayer)
                        && fairyPlayer.Frostburn2));
        }

        internal static float GetPlayerIceOpacity(Player player)
        {
            if (player == null || player.whoAmI < 0 || player.whoAmI >= PlayerIceFadeTicks.Length)
            {
                return 0f;
            }

            return MathHelper.Clamp(
                PlayerIceFadeTicks[player.whoAmI]
                    / (float)PlayerIceFadeTransitionTicks,
                0f,
                1f);
        }

        internal static void DrawNPCFlames(NPC npc, SpriteBatch spriteBatch, Vector2 screenPosition)
        {
            bool burning2Active = npc != null
                && (npc.GetGlobalNPC<FairyGlobalNPC>().Burning2
                    || npc.HasBuff(ModContent.BuffType<Burning2>()));
            float effectStrength = burning2Active
                ? 1f
                : CharredNPCVisualManager.GetBodyFlameOpacity(npc?.whoAmI ?? -1);
            if (Main.netMode == Terraria.ID.NetmodeID.Server
                || npc == null
                || !npc.active
                || npc.whoAmI < 0 || npc.whoAmI >= Main.maxNPCs
                || npc.IsABestiaryIconDummy
                || effectStrength <= 0f)
            {
                return;
            }

            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.BurningFlameDraw);

            if (!TryGetNPCBodyMask(npc, out Rectangle sourceRectangle, out SpriteAlphaMask mask, useCapturedSprite: true))
            {
                return;
            }

            Vector2 bodyScale = GetNPCIceBodyScale(npc);
            byte pattern = npc.GetGlobalNPC<FairyGlobalNPC>().GetBodyVisualPattern(npc);
            if (pattern == 0) return;
            NpcStatusAttachments state = GetNPCStatusAttachments(npc, sourceRectangle, mask, bodyScale, pattern - 1);
            DrawNPCFlameAttachments(npc, spriteBatch, screenPosition, sourceRectangle, mask, bodyScale, state, effectStrength);
        }

        private static void DrawNPCFlameAttachments(NPC npc, SpriteBatch spriteBatch, Vector2 screenPosition,
            Rectangle sourceRectangle, SpriteAlphaMask mask, Vector2 bodyScale, NpcStatusAttachments state, float effectStrength)
        {
            float sizeMultiplier = state.GetSizeMultiplier(sourceRectangle, bodyScale);
            for (int i = 0; i < state.Attachments.Length; i++)
            {
                NpcIceBodyLayout.Attachment attachment = state.Attachments[i];
                if (!state.Tracker.TryResolve(mask.Alpha, sourceRectangle.Width, sourceRectangle.Height, i,
                    out Vector2 sourcePoint))
                    continue;

                float patchScale = attachment.Scale * sizeMultiplier;
                // Use the same body patches as ice. Broad pieces become a small
                // fire cluster; narrow pieces carry one smaller flame.
                int flameCount = attachment.Large ? 3 : 1;
                for (int flame = 0; flame < flameCount; flame++)
                {
                    Vector2 flamePoint = sourcePoint;
                    if (flame > 0 && bodyScale.X > 0f)
                    {
                        flamePoint.X += (flame == 1 ? -1f : 1f) * 8f * patchScale / bodyScale.X;
                        if (!mask.IsOpaque((int)MathF.Floor(flamePoint.X), (int)MathF.Floor(flamePoint.Y)))
                            continue;
                    }
                    int visualOffset = npc.whoAmI * 17 + attachment.Slot * 31 + flame * 11;
                    float localBodyThickness = mask.GetLocalOpaqueWidth(flamePoint) * bodyScale.X;
                    float flameScale = GetFlameScale(localBodyThickness, visualOffset, 0.48f)
                        * MathHelper.Clamp(patchScale / 0.6f, 0.35f, 1.35f)
                        * (flame == 0 ? 1f : 0.78f);
                    Vector2 worldPosition = GetNPCBodyWorldPosition(npc, sourceRectangle, flamePoint, useCapturedSprite: true);
                    DrawFlameSprite(spriteBatch, worldPosition - screenPosition, flameScale,
                        effectStrength, visualOffset, (npc.whoAmI + attachment.Slot + flame) % 2 == 0);
                }
            }
        }

        internal static void DrawNPCIceGores(NPC npc, SpriteBatch spriteBatch, Vector2 screenPosition)
        {
            if (npc?.ModNPC is FrozenCorpseNPC) return; // Its native-art proxy draws the coating.
            if (Main.netMode == NetmodeID.Server
                || npc == null
                || !npc.active
                || npc.whoAmI < 0 || npc.whoAmI >= Main.maxNPCs
                || npc.IsABestiaryIconDummy
                || npc.GetGlobalNPC<FairyGlobalNPC>().Burning2
                || npc.HasBuff(ModContent.BuffType<Burning2>())
                || CharredNPCVisualManager.HasCharredEffect(npc.whoAmI)
                || !FrozenNPCVisualManager.HasChilledGoreEffect(npc.whoAmI))
            {
                return;
            }

            Color? frozenTint = FrozenNPCVisualManager.GetFrozenTintColor(npc.whoAmI);
            if (!frozenTint.HasValue
                || !TryGetNPCBodyMask(npc, out Rectangle sourceRectangle, out SpriteAlphaMask mask, useCapturedSprite: true))
            {
                return;
            }

            float effectStrength = frozenTint.Value.A / 255f;
            Vector2 bodyScale = GetNPCIceBodyScale(npc);
            byte pattern = npc.GetGlobalNPC<FairyGlobalNPC>().GetBodyVisualPattern(npc);
            if (pattern == 0) return;
            NpcStatusAttachments state = GetNPCStatusAttachments(npc, sourceRectangle, mask, bodyScale, pattern - 1);
            if (NpcFrozenController.HasFrozenEffect(npc))
            {
                NpcStatusAttachments frozen = FindFrozenAttachments(state, sourceRectangle);
                if (frozen == null && NpcFrozenBodyCoating.TryReserveLayout())
                {
                    NpcFrozenBodyCoating.TryGetArtwork(GetIceGoreTexture(true), GetIceGoreTexture(false),
                        out NpcFrozenBodyLayout.Artwork large, out NpcFrozenBodyLayout.Artwork small);
                    int visualSeed = ReferenceEquals(npc, FrozenCorpseNPC.DrawingProxy) ? FrozenCorpseNPC.DrawingSeed : npc.whoAmI;
                    frozen = GetFrozenAttachments(state, sourceRectangle, mask, bodyScale, large, small, visualSeed);
                }
                if (frozen != null && TryDrawFrozenSprites(npc, spriteBatch, screenPosition, sourceRectangle, frozen, effectStrength))
                    return;
            }
            else
                state.ClearFrozenCoverage();
            float sizeMultiplier = state.GetSizeMultiplier(sourceRectangle, bodyScale);
            for (int i = 0; i < state.Attachments.Length; i++)
            {
                NpcIceBodyLayout.Attachment attachment = state.Attachments[i];
                if (!state.Tracker.TryResolve(mask.Alpha, sourceRectangle.Width, sourceRectangle.Height, i,
                    out Vector2 sourcePoint))
                    continue;
                Vector2 worldPosition = GetNPCBodyWorldPosition(
                    npc,
                    sourceRectangle,
                    sourcePoint,
                    useCapturedSprite: true);
                DrawIceGoreSprite(
                    npc,
                    spriteBatch,
                    worldPosition,
                    worldPosition - screenPosition,
                    attachment.Scale * sizeMultiplier,
                    effectStrength,
                    npc.whoAmI * 23 + attachment.Slot * 37,
                    (npc.whoAmI + attachment.Slot) % 2 == 0,
                    attachment.Large);
            }
        }

        private static Vector2 GetNPCIceBodyScale(NPC npc)
        {
            if (NpcBodySpriteCapture.TryGet(npc, out NpcBodySpriteCapture.SpriteData body))
                return new Vector2(Math.Abs(body.Width / body.Source.Width), Math.Abs(body.Height / body.Source.Height));
            return new Vector2(Math.Abs(npc.scale));
        }

        internal static float GetNPCIceGoreScale(NPC npc, bool large, int variant = 0)
        {
            if (npc == null) return NpcIceBodyLayout.GetBodyChunkScale(0);
            NpcStatusAttachments state = (uint)npc.whoAmI < NpcAttachments.Length ? NpcAttachments[npc.whoAmI] : null;
            int bodyType = npc.ModNPC is FrozenCorpseNPC corpse && corpse.Snapshot != null ? corpse.Snapshot.Type : npc.type;
            if (state != null && state.NpcType == bodyType && state.Attachments.Length > 0)
            {
                int matching = 0;
                float largest = 0;
                foreach (var piece in state.Attachments)
                {
                    if (piece.Large == large) matching++;
                    largest = Math.Max(largest, piece.Scale);
                }
                if (matching > 0)
                {
                    int selected = (variant & int.MaxValue) % matching;
                    foreach (var piece in state.Attachments)
                        if (piece.Large == large && selected-- == 0) return piece.Scale * state.LastSizeMultiplier;
                }
                // A narrow enemy may have only small attachments. Fit a large
                // drop to their footprint instead of introducing an oversized shard.
                return largest * state.LastSizeMultiplier * (large ? 10f / 24f : 1f);
            }
            // Off-screen enemies may not have a drawn layout yet. Reuse the
            // body's scale rule without a texture readback or a new layout build.
            return NpcIceBodyLayout.GetBodyChunkScale(Math.Max(npc.width, npc.height) * Math.Abs(npc.scale));
        }

        private static NpcStatusAttachments GetFrozenAttachments(NpcStatusAttachments chilled,
            Rectangle source, SpriteAlphaMask mask, Vector2 bodyScale,
            NpcFrozenBodyLayout.Artwork large, NpcFrozenBodyLayout.Artwork small, int npcIndex)
        {
            NpcStatusAttachments cached = FindFrozenAttachments(chilled, source);
            if (cached != null) return cached;
            float sizeMultiplier = chilled.GetSizeMultiplier(source, bodyScale);
            var seeds = new NpcIceBodyLayout.Attachment[chilled.Attachments.Length];
            int count = 0;
            for (int i = 0; i < chilled.Attachments.Length; i++)
            {
                if (!chilled.Tracker.TryResolve(mask.Alpha, source.Width, source.Height, i, out Vector2 point)) continue;
                var piece = chilled.Attachments[i];
                seeds[count++] = new NpcIceBodyLayout.Attachment(point, piece.Scale * sizeMultiplier, piece.Large, piece.Slot);
            }
            if (count != seeds.Length) Array.Resize(ref seeds, count);
            if (chilled.FrozenSizeReferences == null)
            {
                var references = new List<NpcIceBodyLayout.Attachment>();
                if (chilled.Texture != null)
                {
                    Span<NpcIceBodyLayout.Attachment> scratch = stackalloc NpcIceBodyLayout.Attachment[NpcIceBodyLayout.MaximumAttachments];
                    Span<byte> variants = stackalloc byte[NpcIceBodyLayout.MaximumAttachments];
                    foreach (NpcIceBodyLayout pattern in GetSavedBodyPatterns(chilled.Texture, source, mask))
                    {
                        variants.Clear();
                        int written = pattern.WriteAttachments(chilled.OriginalBodyScale.X,
                            chilled.OriginalBodyScale.Y, scratch, variants);
                        for (int i = 0; i < written; i++) references.Add(scratch[i]);
                    }
                }
                else references.AddRange(chilled.Attachments);
                chilled.FrozenSizeReferences = references.ToArray();
            }
            var sizedReferences = new NpcIceBodyLayout.Attachment[chilled.FrozenSizeReferences.Length];
            for (int i = 0; i < sizedReferences.Length; i++)
            {
                var reference = chilled.FrozenSizeReferences[i];
                sizedReferences[i] = new NpcIceBodyLayout.Attachment(reference.Position,
                    reference.Scale * sizeMultiplier, reference.Large, reference.Slot);
            }
            var coverage = NpcFrozenBodyLayout.Create(mask.Alpha, source.Width, source.Height,
                bodyScale.X, bodyScale.Y, seeds, large, small, npcIndex, sizedReferences);
            chilled.FrozenCoverage = new NpcStatusAttachments(chilled.NpcType, chilled.Texture, source,
                bodyScale, chilled.Pattern, coverage, trackAttachments: false)
                {
                    FrozenSeedCount = count - NpcFrozenBodyLayout.LastDiagnostics.RemovedSeeds,
                    FrozenDiagnostics = NpcFrozenBodyLayout.LastDiagnostics,
                    FrozenSprites = large == null || small == null ? null
                        : NpcFrozenBodySprites.Create(coverage, source.Width, source.Height, bodyScale, npcIndex)
                };
            chilled.FrozenFrames ??= new Dictionary<Rectangle, NpcStatusAttachments>();
            chilled.FrozenFrameOrder ??= new Queue<Rectangle>();
            while (chilled.FrozenFrames.Count >= 4)
            {
                Rectangle oldest = chilled.FrozenFrameOrder.Dequeue();
                chilled.FrozenFrames.Remove(oldest);
            }
            chilled.FrozenFrames.Add(source, chilled.FrozenCoverage);
            chilled.FrozenFrameOrder.Enqueue(source);
            return chilled.FrozenCoverage;
        }

        private static NpcStatusAttachments FindFrozenAttachments(NpcStatusAttachments chilled, Rectangle source)
        {
            if (chilled.FrozenCoverage != null && chilled.FrozenCoverage.Source == source)
                return chilled.FrozenCoverage;
            if (chilled.FrozenFrames != null && chilled.FrozenFrames.TryGetValue(source, out NpcStatusAttachments cached))
                return chilled.FrozenCoverage = cached;
            return null;
        }

        private static bool TryDrawFrozenSprites(NPC npc, SpriteBatch batch, Vector2 screenPosition,
            Rectangle source, NpcStatusAttachments frozen, float strength)
        {
            if (frozen.FrozenSprites == null) return false;
            if (CoatingDiagnosticTypes.Count < 64 && CoatingDiagnosticTypes.Add(npc.type))
            {
                float maximumScale = 0f, largeSeedScale = 0f, smallSeedScale = 0f;
                foreach (var seed in frozen.Attachments)
                {
                    if (seed.Slot >= NpcIceBodyLayout.MaximumAttachments) continue;
                    if (seed.Large) largeSeedScale = Math.Max(largeSeedScale, seed.Scale);
                    else smallSeedScale = Math.Max(smallSeedScale, seed.Scale);
                }
                float maximumRatio = 0f;
                int largeCount = 0, smallCount = 0;
                foreach (NpcIceBodyLayout.Attachment piece in frozen.Attachments)
                {
                    if (piece.Large) largeCount++;
                    else smallCount++;
                    maximumScale = Math.Max(maximumScale, piece.Scale);
                    float seedScale = piece.Large ? largeSeedScale : smallSeedScale;
                    if (seedScale > 0f) maximumRatio = Math.Max(maximumRatio, piece.Scale / seedScale);
                }
                SariaDebug.LogSilent("FrozenIceSprites", $"npcType={npc.type} pieces={frozen.Attachments.Length} "
                    + $"large={largeCount} small={smallCount} "
                    + $"seeds={frozen.FrozenSeedCount} maxScale={maximumScale:F3} maxSameKindRatio={maximumRatio:F3} "
                    + $"pieceCapReached={frozen.Attachments.Length >= NpcFrozenBodyLayout.MaximumPieces} "
                    + $"source={source.Width}x{source.Height} nativeSubmissions={frozen.FrozenSprites.Count}");
                var fitting = frozen.FrozenDiagnostics;
                SariaDebug.LogSilent("FrozenIceFitting", $"npcType={npc.type} candidates={fitting.CandidateCount} "
                    + $"covered={fitting.CoveredSamples}/{fitting.BodySamples} outsideSamples={fitting.OutsideSamples} "
                    + $"smallAdded={fitting.SmallAdded} largeAdded={fitting.LargeAdded} "
                    + $"exteriorBudget={fitting.ExteriorBudget} exteriorRejected={fitting.ExteriorRejections} "
                    + $"gainRejected={fitting.GainRejections} templateRasters={fitting.TemplateRasters} "
                    + $"denseLargeRejected={fitting.DenseLargeRejections} removedSeeds={fitting.RemovedSeeds} "
                    + $"redundant={fitting.RedundantPieces} minUnique={fitting.MinimumUniqueFraction:F3} "
                    + $"tripleSamples={fitting.TripleSamples} meanDepth={fitting.MeanDepth:F3} maxDepth={fitting.MaximumDepth} "
                    + $"translatedFootprints={fitting.TranslatedFootprints} "
                    + $"grid={fitting.GridWidth}x{fitting.GridHeight} sampleStep={fitting.SampleStep} "
                    + $"footprintBytes={fitting.FootprintBytes} "
                    + $"preparationMs={fitting.PreparationMilliseconds:F3}");
            }
            if (!NpcBodySpriteCapture.TryGet(npc, out NpcBodySpriteCapture.SpriteData body))
            {
                Vector2 center = GetNPCBodyWorldPosition(npc, source, new Vector2(source.Width * 0.5f, source.Height * 0.5f));
                body = new NpcBodySpriteCapture.SpriteData(frozen.Texture, source, screenPosition,
                    center.X - screenPosition.X, center.Y - screenPosition.Y, source.Width * npc.scale, source.Height * npc.scale,
                    0.5f, 0.5f, MathF.Sin(npc.rotation), MathF.Cos(npc.rotation),
                    npc.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
            }
            Vector2 worldCenter = body.WorldPoint(new Vector2(source.Width * 0.5f, source.Height * 0.5f));
            Color light = Lighting.GetColor((int)(worldCenter.X / 16f), (int)(worldCenter.Y / 16f));
            float pulse = 0.5f + 0.5f * MathF.Sin((float)(Main.GameUpdateCount % 180) * MathHelper.TwoPi / 180f);
            frozen.FrozenSprites.Draw(batch, body, screenPosition,
                NpcFrozenBodyPalette.GetTexture(GetIceGoreTexture(true), 0.20f),
                NpcFrozenBodyPalette.GetTexture(GetIceGoreTexture(false), 0.20f),
                GetNPCIceColor(light, strength, pulse));
            FrozenGoreSystem.AddFrozenGoreLight(worldCenter, MathHelper.Clamp(strength, 0f, 1f) * 0.8f);
            return true;
        }

        private static NpcStatusAttachments GetNPCStatusAttachments(NPC npc, Rectangle sourceRectangle,
            SpriteAlphaMask mask, Vector2 bodyScale, int pattern)
        {
            Texture2D texture = NpcBodySpriteCapture.TryGet(npc, out NpcBodySpriteCapture.SpriteData body)
                ? body.Texture : TextureAssets.Npc[npc.type].Value;
            pattern = Math.Clamp(pattern, 0, NpcIceBodyLayout.PatternCount - 1);
            NpcStatusAttachments state = NpcAttachments[npc.whoAmI];
            if (state == null || (!state.HasDrawableScale && bodyScale.X > 0f && bodyScale.Y > 0f)
                || state.NpcType != npc.type || state.Pattern != pattern || !ReferenceEquals(state.Texture, texture))
            {
                state?.ClearFrozenCoverage();
                Span<NpcIceBodyLayout.Attachment> attachments =
                    stackalloc NpcIceBodyLayout.Attachment[NpcIceBodyLayout.MaximumAttachments];
                if (state != null && state.Pattern != pattern)
                    Array.Clear(NpcIceGoreVariants, npc.whoAmI * NpcIceBodyLayout.MaximumAttachments, NpcIceBodyLayout.MaximumAttachments);
                int count = GetSavedBodyPatterns(texture, sourceRectangle, mask)[pattern]
                    .WriteAttachments(bodyScale.X, bodyScale.Y, attachments,
                    NpcIceGoreVariants.AsSpan(npc.whoAmI * NpcIceBodyLayout.MaximumAttachments,
                        NpcIceBodyLayout.MaximumAttachments));
                state = new NpcStatusAttachments(npc.type, texture, sourceRectangle, bodyScale, pattern, attachments.Slice(0, count));
                NpcAttachments[npc.whoAmI] = state;
            }
            state.LastSizeMultiplier = state.GetSizeMultiplier(sourceRectangle, bodyScale);
            return state;
        }

        private static NpcIceBodyLayout[] GetSavedBodyPatterns(Texture2D texture, Rectangle source, SpriteAlphaMask mask)
        {
            // Animation changes the source rectangle's position, not the saved
            // patterns. All instances using this canvas reuse the same three.
            var key = new SpriteMaskKey(texture, new Rectangle(0, 0, source.Width, source.Height));
            if (SavedBodyPatterns.TryGetValue(key, out NpcIceBodyLayout[] patterns)) return patterns;
            // Every client seeds from the same first nonempty frame, regardless
            // of the animation pose first seen when this NPC entered view.
            SpriteAlphaMask canonicalMask = null;
            int columns = texture.Width / source.Width, rows = texture.Height / source.Height;
            int frameLimit = Math.Min(32, columns * rows);
            for (int frame = 0; frame < frameLimit; frame++)
            {
                var candidate = new Rectangle(frame % columns * source.Width, frame / columns * source.Height,
                    source.Width, source.Height);
                SpriteAlphaMask candidateMask;
                if (candidate == source) candidateMask = mask;
                else if (!TryGetMask(texture, candidate, out candidateMask)) continue;
                if (!candidateMask.Readable || candidateMask.OpaqueSamples.Count == 0) continue;
                canonicalMask = candidateMask;
                break;
            }
            patterns = new NpcIceBodyLayout[NpcIceBodyLayout.PatternCount];
            byte[] alpha = canonicalMask?.Alpha ?? Array.Empty<byte>();
            patterns[0] = canonicalMask?.GetIceLayout() ?? NpcIceBodyLayout.Create(alpha, source.Width, source.Height);
            for (int pattern = 1; pattern < patterns.Length; pattern++)
                patterns[pattern] = NpcIceBodyLayout.CreatePattern(alpha, source.Width, source.Height,
                    pattern, OpaqueAlphaThreshold);
            while (SavedBodyPatterns.Count >= MaximumSavedBodyPatterns)
                SavedBodyPatterns.Remove(SavedBodyPatternOrder.Dequeue());
            SavedBodyPatterns.Add(key, patterns);
            SavedBodyPatternOrder.Enqueue(key);
            return patterns;
        }

        private sealed class NpcStatusAttachments
        {
            internal readonly int NpcType;
            internal readonly Texture2D Texture;
            internal readonly int Pattern;
            internal readonly bool HasDrawableScale;
            internal readonly Rectangle Source;
            internal readonly Vector2 OriginalBodyScale;
            internal float LastSizeMultiplier = 1f;
            internal readonly NpcIceBodyLayout.Attachment[] Attachments;
            internal readonly NpcBodyAttachmentTracker Tracker;
            internal NpcStatusAttachments FrozenCoverage;
            internal Dictionary<Rectangle, NpcStatusAttachments> FrozenFrames;
            internal Queue<Rectangle> FrozenFrameOrder;
            internal NpcFrozenBodySprites FrozenSprites;
            internal NpcIceBodyLayout.Attachment[] FrozenSizeReferences;
            internal int FrozenSeedCount;
            internal NpcFrozenBodyLayout.Diagnostics FrozenDiagnostics;
            private readonly Vector2 originalDrawSize;

            internal NpcStatusAttachments(int npcType, Texture2D texture, Rectangle source, Vector2 bodyScale, int pattern,
                ReadOnlySpan<NpcIceBodyLayout.Attachment> attachments)
                : this(npcType, texture, source, bodyScale, pattern, attachments, true) { }

            internal NpcStatusAttachments(int npcType, Texture2D texture, Rectangle source, Vector2 bodyScale, int pattern,
                ReadOnlySpan<NpcIceBodyLayout.Attachment> attachments, bool trackAttachments)
            {
                NpcType = npcType;
                Texture = texture;
                Pattern = pattern;
                Source = source;
                OriginalBodyScale = bodyScale;
                HasDrawableScale = bodyScale.X > 0f && bodyScale.Y > 0f;
                Attachments = attachments.ToArray();
                if (trackAttachments)
                {
                    var points = new Vector2[attachments.Length];
                    for (int i = 0; i < attachments.Length; i++) points[i] = attachments[i].Position;
                    Tracker = new NpcBodyAttachmentTracker(points, source.Width, source.Height);
                }
                originalDrawSize = new Vector2(source.Width * bodyScale.X, source.Height * bodyScale.Y);
            }

            internal void ClearFrozenCoverage()
            {
                if (FrozenFrames != null)
                {
                    FrozenFrames.Clear();
                    FrozenFrameOrder.Clear();
                }
                FrozenCoverage = null;
            }

            internal float GetSizeMultiplier(Rectangle source, Vector2 bodyScale)
            {
                if (originalDrawSize.X <= 0f || originalDrawSize.Y <= 0f) return 0f;
                return Math.Min(source.Width * bodyScale.X / originalDrawSize.X,
                    source.Height * bodyScale.Y / originalDrawSize.Y);
            }
        }

        internal static void AddPlayerFlames(ref PlayerDrawSet drawInfo)
        {
            using var performanceScope =
                PerformanceProfiler.Measure(PerformanceCategory.PlayerBurningFlameDraw);

            Player player = drawInfo.drawPlayer;
            float effectStrength = GetPlayerFlameOpacity(player);
            if (player.whoAmI < 0
                || player.whoAmI >= PlayerBodyDrawStarts.Length
                || effectStrength <= 0f
                || !ReferenceEquals(PlayerBodyDrawCaches[player.whoAmI], drawInfo.DrawDataCache))
            {
                return;
            }

            int bodyDrawDataStart = PlayerBodyDrawStarts[player.whoAmI];
            int originalDrawDataCount = drawInfo.DrawDataCache.Count;
            if (bodyDrawDataStart < 0 || bodyDrawDataStart >= originalDrawDataCount)
            {
                return;
            }

            Vector2 visualTopLeft = drawInfo.Position - Main.screenPosition;
            Rectangle searchArea = new Rectangle(
                (int)Math.Floor(visualTopLeft.X - 6f),
                (int)Math.Floor(visualTopLeft.Y - 7f),
                player.width + 12,
                player.height + 8);

            float visualSize = Math.Max(searchArea.Width, searchArea.Height);
            int playerFlameCount = GetBodyVisualCount(visualSize);
            List<Vector2> usedPoints = new List<Vector2>(playerFlameCount);
            for (int i = 0; i < playerFlameCount; i++)
            {
                Vector2 anchor = BodyAnchors[i];
                Vector2 target = new Vector2(
                    searchArea.Center.X + anchor.X * searchArea.Width,
                    searchArea.Center.Y + anchor.Y * searchArea.Height);
                if (!TryFindNearestOpaquePlayerPoint(
                    target,
                    searchArea,
                    drawInfo.DrawDataCache,
                    bodyDrawDataStart,
                    originalDrawDataCount,
                    usedPoints,
                    MinimumPlayerFlameSpacingSquared,
                    out Vector2 bodyPoint))
                {
                    continue;
                }

                usedPoints.Add(bodyPoint);
                float localBodyThickness = GetLocalPlayerOpaqueWidth(
                    bodyPoint,
                    searchArea,
                    drawInfo.DrawDataCache,
                    bodyDrawDataStart,
                    originalDrawDataCount);
                AddFlameDrawData(
                    drawInfo.DrawDataCache,
                    bodyPoint,
                    GetFlameScale(localBodyThickness, player.whoAmI * 19 + i * 29, 0.40f),
                    effectStrength,
                    player.whoAmI * 19 + i * 29,
                    (player.whoAmI + i) % 2 == 0);
            }
        }

        internal static void AddPlayerIceGores(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            float effectStrength = GetPlayerIceOpacity(player);
            if (player.whoAmI < 0
                || player.whoAmI >= PlayerBodyDrawStarts.Length
                || effectStrength <= 0f
                || !ReferenceEquals(PlayerBodyDrawCaches[player.whoAmI], drawInfo.DrawDataCache))
            {
                return;
            }

            int bodyDrawDataStart = PlayerBodyDrawStarts[player.whoAmI];
            int originalDrawDataCount = drawInfo.DrawDataCache.Count;
            if (bodyDrawDataStart < 0 || bodyDrawDataStart >= originalDrawDataCount)
            {
                return;
            }

            Vector2 visualTopLeft = drawInfo.Position - Main.screenPosition;
            Rectangle searchArea = new Rectangle(
                (int)Math.Floor(visualTopLeft.X - 6f),
                (int)Math.Floor(visualTopLeft.Y - 7f),
                player.width + 12,
                player.height + 8);
            float visualSize = Math.Max(searchArea.Width, searchArea.Height);
            int iceGoreCount = Math.Min(GetBodyVisualCount(visualSize), PlayerIceAnchors.Length);
            float iceGoreScale = MathHelper.Clamp(
                0.28f + visualSize / 500f,
                PlayerIceGoreScaleMinimum,
                PlayerIceGoreScaleMaximum);
            List<Vector2> usedPoints = new List<Vector2>(iceGoreCount);
            Lighting.AddLight(player.Center, new Vector3(0.6f, 0.85f, 1f) * (0.45f * effectStrength));

            for (int i = 0; i < iceGoreCount; i++)
            {
                Vector2 anchor = PlayerIceAnchors[i];
                Vector2 target = new Vector2(
                    searchArea.Center.X + anchor.X * searchArea.Width,
                    searchArea.Center.Y + anchor.Y * searchArea.Height);
                if (!TryFindNearestOpaquePlayerPoint(
                    target,
                    searchArea,
                    drawInfo.DrawDataCache,
                    bodyDrawDataStart,
                    originalDrawDataCount,
                    usedPoints,
                    MinimumPlayerIceSpacingSquared,
                    out Vector2 bodyPoint))
                {
                    continue;
                }

                usedPoints.Add(bodyPoint);
                Vector2 worldPosition = bodyPoint + Main.screenPosition;
                AddIceGoreDrawData(
                    drawInfo.DrawDataCache,
                    worldPosition,
                    bodyPoint,
                    iceGoreScale,
                    effectStrength,
                    player.whoAmI * 31 + i * 41,
                    (player.whoAmI + i) % 2 == 0,
                    i == 0);
            }
        }

        internal static void RecordPlayerBodyDrawStart(ref PlayerDrawSet drawInfo)
        {
            int playerIndex = drawInfo.drawPlayer.whoAmI;
            if (playerIndex < 0 || playerIndex >= PlayerBodyDrawStarts.Length)
            {
                return;
            }

            PlayerBodyDrawStarts[playerIndex] = drawInfo.DrawDataCache.Count;
            PlayerBodyDrawCaches[playerIndex] = drawInfo.DrawDataCache;
        }

        private static bool TryGetNPCBodyMask(
            NPC npc,
            out Rectangle sourceRectangle,
            out SpriteAlphaMask mask,
            bool useCapturedSprite = false)
        {
            sourceRectangle = Rectangle.Empty;
            mask = null;
            if (npc.type < 0 || npc.type >= TextureAssets.Npc.Length)
            {
                return false;
            }

            Texture2D npcTexture;
            if (useCapturedSprite && NpcBodySpriteCapture.TryGet(npc, out NpcBodySpriteCapture.SpriteData body))
            {
                sourceRectangle = body.Source;
                return TryGetMask(body.Texture, sourceRectangle, out mask) && mask.OpaqueSamples.Count > 0;
            }
            try
            {
                npcTexture = TextureAssets.Npc[npc.type].Value;
            }
            catch
            {
                return false;
            }

            sourceRectangle = npc.frame;
            if (!IsValidSourceRectangle(npcTexture, sourceRectangle))
            {
                int frameCount = Math.Max(1, Main.npcFrameCount[npc.type]);
                sourceRectangle = npcTexture.Frame(verticalFrames: frameCount);
            }

            return TryGetMask(npcTexture, sourceRectangle, out mask)
                && mask.OpaqueSamples.Count > 0;
        }

        private static Vector2 GetNPCBodyWorldPosition(
            NPC npc,
            Rectangle sourceRectangle,
            Vector2 sourcePoint,
            bool useCapturedSprite = false)
        {
            if (useCapturedSprite && NpcBodySpriteCapture.TryGet(npc, out NpcBodySpriteCapture.SpriteData body)
                && body.Source == sourceRectangle)
                return body.WorldPoint(sourcePoint);

            // Retain the previous fallback for draws outside the native NPC
            // scope. Chilled NPCs use the captured native pivot and transform.
            Vector2 drawOrigin = new Vector2(
                sourceRectangle.Width * 0.5f,
                sourceRectangle.Height - 4f);
            Vector2 localOffset = sourcePoint - drawOrigin;

            if (npc.spriteDirection == 1)
            {
                localOffset.X *= -1f;
            }

            localOffset *= npc.scale;
            localOffset = localOffset.RotatedBy(npc.rotation);
            return npc.Bottom
                + new Vector2(0f, npc.gfxOffY + Main.NPCAddHeight(npc))
                + localOffset;
        }

        private static Vector2 GetMaskTarget(SpriteAlphaMask mask, Vector2 anchor)
        {
            return new Vector2(
                mask.OpaqueBounds.Center.X + anchor.X * mask.OpaqueBounds.Width,
                mask.OpaqueBounds.Center.Y + anchor.Y * mask.OpaqueBounds.Height);
        }

        private static int FindNearestUnusedPoint(
            List<Vector2> points,
            Vector2 target,
            List<int> usedPoints,
            out int candidatesScanned)
        {
            int bestIndex = -1;
            float bestDistanceSquared = float.MaxValue;
            candidatesScanned = 0;
            for (int i = 0; i < points.Count; i++)
            {
                candidatesScanned++;
                if (usedPoints.Contains(i))
                {
                    continue;
                }

                float distanceSquared = Vector2.DistanceSquared(points[i], target);
                if (distanceSquared < bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        private static bool TryFindNearestOpaquePlayerPoint(
            Vector2 target,
            Rectangle searchArea,
            List<DrawData> drawDataCache,
            int bodyDrawDataStart,
            int bodyDrawDataEnd,
            List<Vector2> usedPoints,
            float minimumSpacingSquared,
            out Vector2 bodyPoint)
        {
            Point roundedTarget = target.ToPoint();
            int maximumRadius = Math.Max(searchArea.Width, searchArea.Height);
            for (int radius = 0; radius <= maximumRadius; radius += 2)
            {
                for (int yOffset = -radius; yOffset <= radius; yOffset += 2)
                {
                    for (int xOffset = -radius; xOffset <= radius; xOffset += 2)
                    {
                        if (radius > 0
                            && Math.Abs(xOffset) != radius
                            && Math.Abs(yOffset) != radius)
                        {
                            continue;
                        }

                        Vector2 candidate = new Vector2(
                            roundedTarget.X + xOffset,
                            roundedTarget.Y + yOffset);
                        if (!searchArea.Contains(candidate.ToPoint())
                            || IsTooCloseToExistingPoint(candidate, usedPoints, minimumSpacingSquared)
                            || !IsOpaqueInPlayerDrawData(
                                candidate,
                                drawDataCache,
                                bodyDrawDataStart,
                                bodyDrawDataEnd))
                        {
                            continue;
                        }

                        bodyPoint = candidate;
                        return true;
                    }
                }
            }

            bodyPoint = Vector2.Zero;
            return false;
        }

        private static bool IsTooCloseToExistingPoint(
            Vector2 candidate,
            List<Vector2> usedPoints,
            float minimumSpacingSquared)
        {
            for (int i = 0; i < usedPoints.Count; i++)
            {
                if (Vector2.DistanceSquared(candidate, usedPoints[i]) < minimumSpacingSquared)
                {
                    return true;
                }
            }

            return false;
        }

        private static float GetLocalPlayerOpaqueWidth(
            Vector2 bodyPoint,
            Rectangle searchArea,
            List<DrawData> drawDataCache,
            int bodyDrawDataStart,
            int bodyDrawDataEnd)
        {
            int centerX = Math.Clamp((int)Math.Floor(bodyPoint.X), searchArea.Left, searchArea.Right - 1);
            int centerY = Math.Clamp((int)Math.Floor(bodyPoint.Y), searchArea.Top, searchArea.Bottom - 1);
            float widthSum = 0f;
            float weightSum = 0f;

            // A short vertical average avoids making the flame size depend on a
            // single aliased row while keeping the measurement local to this limb
            // or body section.
            for (int yOffset = -2; yOffset <= 2; yOffset++)
            {
                int y = centerY + yOffset;
                if (y < searchArea.Top || y >= searchArea.Bottom
                    || !IsOpaqueInPlayerDrawData(
                        new Vector2(centerX, y),
                        drawDataCache,
                        bodyDrawDataStart,
                        bodyDrawDataEnd))
                {
                    continue;
                }

                int left = centerX;
                while (left > searchArea.Left
                    && IsOpaqueInPlayerDrawData(
                        new Vector2(left - 1, y),
                        drawDataCache,
                        bodyDrawDataStart,
                        bodyDrawDataEnd))
                {
                    left--;
                }

                int right = centerX;
                while (right < searchArea.Right - 1
                    && IsOpaqueInPlayerDrawData(
                        new Vector2(right + 1, y),
                        drawDataCache,
                        bodyDrawDataStart,
                        bodyDrawDataEnd))
                {
                    right++;
                }

                float weight = 3f - Math.Abs(yOffset);
                widthSum += (right - left + 1) * weight;
                weightSum += weight;
            }

            return weightSum > 0f ? widthSum / weightSum : 0f;
        }

        private static float GetFlameScale(
            float localBodyThickness,
            int variationSeed,
            float fallbackScale)
        {
            float geometryScale = MinimumBodyFlameGeometryScale;
            if (localBodyThickness > 0f)
            {
                // Thin sections such as legs stay compact, while broad torso
                // sections can carry a noticeably larger flame.
                float thicknessProgress = MathHelper.Clamp(
                    localBodyThickness / FlameReferenceBodyWidth,
                    0f,
                    1f);
                geometryScale = MathHelper.Lerp(
                    MinimumBodyFlameGeometryScale,
                    MaximumBodyFlameGeometryScale,
                    thicknessProgress);
            }
            else
            {
                geometryScale = fallbackScale > 0f
                    ? 1f
                    : MinimumBodyFlameGeometryScale;
            }

            float scale = fallbackScale * geometryScale;

            int hash = unchecked(variationSeed * 1103515245 + 12345);
            float random = (hash & 0x7fffffff) / (float)int.MaxValue;
            float variation = MathHelper.Lerp(
                FlameScaleVariationMinimum,
                FlameScaleVariationMaximum,
                random);
            return MathHelper.Clamp(
                scale * variation,
                MinimumBodyFlameScale,
                MaximumBodyFlameScale);
        }

        private static bool IsOpaqueInPlayerDrawData(
            Vector2 screenPoint,
            List<DrawData> drawDataCache,
            int bodyDrawDataStart,
            int bodyDrawDataEnd)
        {
            // Only the range recorded between the Skin and Head layers qualifies.
            // This excludes wings, mounts, balloons, held items and effect layers.
            for (int i = bodyDrawDataEnd - 1; i >= bodyDrawDataStart; i--)
            {
                DrawData drawData = drawDataCache[i];
                if (drawData.texture == null
                    || drawData.texture.IsDisposed
                    || drawData.color.PackedValue == 0
                    || drawData.useDestinationRectangle)
                {
                    continue;
                }

                Rectangle sourceRectangle = drawData.sourceRect
                    ?? new Rectangle(0, 0, drawData.texture.Width, drawData.texture.Height);
                if (sourceRectangle.Width < 4
                    || sourceRectangle.Height < 4
                    || !IsValidSourceRectangle(drawData.texture, sourceRectangle))
                {
                    continue;
                }

                Vector2 scale = drawData.scale;
                if (Math.Abs(scale.X) < 0.001f || Math.Abs(scale.Y) < 0.001f)
                {
                    continue;
                }

                Vector2 localPoint = (screenPoint - drawData.position).RotatedBy(-drawData.rotation);
                localPoint.X /= scale.X;
                localPoint.Y /= scale.Y;
                localPoint += drawData.origin;

                // SpriteEffects flips texture coordinates inside the same drawn
                // rectangle. It does not mirror the rectangle around its origin.
                int sourceX = (int)Math.Floor(localPoint.X);
                int sourceY = (int)Math.Floor(localPoint.Y);
                if ((drawData.effect & SpriteEffects.FlipHorizontally) != 0)
                {
                    sourceX = sourceRectangle.Width - 1 - sourceX;
                }
                if ((drawData.effect & SpriteEffects.FlipVertically) != 0)
                {
                    sourceY = sourceRectangle.Height - 1 - sourceY;
                }
                if (sourceX < 0
                    || sourceY < 0
                    || sourceX >= sourceRectangle.Width
                    || sourceY >= sourceRectangle.Height)
                {
                    continue;
                }

                if (TryGetMask(drawData.texture, sourceRectangle, out SpriteAlphaMask mask)
                    && mask.IsOpaque(sourceX, sourceY))
                {
                    return true;
                }
            }

            return false;
        }

        private static void DrawFlameSprite(
            SpriteBatch spriteBatch,
            Vector2 screenPosition,
            float scale,
            float effectStrength,
            int animationOffset,
            bool flipHorizontally)
        {
            Texture2D flameTexture = GetFlameTexture();
            int frameIndex = GetFlameFrame(animationOffset);
            Rectangle sourceRectangle = flameTexture.Frame(verticalFrames: FlameFrameCount, frameY: frameIndex);
            sourceRectangle.Height = FlameBodyBaselineSourceYs[frameIndex];
            Vector2 origin = new Vector2(sourceRectangle.Width * 0.5f, sourceRectangle.Height);
            SpriteEffects effects = SpriteEffects.FlipVertically;
            if (flipHorizontally)
            {
                effects |= SpriteEffects.FlipHorizontally;
            }

            // The attachment position has already followed the body transform.
            // Keep the flame upright around that base, independent of NPC rotation.
            spriteBatch.Draw(
                flameTexture,
                screenPosition,
                sourceRectangle,
                GetFlameDrawColor(effectStrength),
                0f,
                origin,
                scale,
                effects,
                0f);
        }

        private static void AddFlameDrawData(
            List<DrawData> drawDataCache,
            Vector2 screenPosition,
            float scale,
            float effectStrength,
            int animationOffset,
            bool flipHorizontally)
        {
            Texture2D flameTexture = GetFlameTexture();
            int frameIndex = GetFlameFrame(animationOffset);
            Rectangle sourceRectangle = flameTexture.Frame(verticalFrames: FlameFrameCount, frameY: frameIndex);
            sourceRectangle.Height = FlameBodyBaselineSourceYs[frameIndex];
            Vector2 origin = new Vector2(sourceRectangle.Width * 0.5f, sourceRectangle.Height);
            SpriteEffects effects = SpriteEffects.FlipVertically;
            if (flipHorizontally)
            {
                effects |= SpriteEffects.FlipHorizontally;
            }

            drawDataCache.Add(new DrawData(
                flameTexture,
                screenPosition,
                sourceRectangle,
                GetFlameDrawColor(effectStrength),
                0f,
                origin,
                scale,
                effects,
                0));
        }

        private static Color GetFlameDrawColor(float effectStrength)
        {
            return new Color(255, 255, 255, 230)
                * MathHelper.Clamp(effectStrength, 0f, 1f);
        }

        private static void DrawIceGoreSprite(
            NPC npc,
            SpriteBatch spriteBatch,
            Vector2 worldPosition,
            Vector2 screenPosition,
            float baseScale,
            float effectStrength,
            int visualOffset,
            bool flipHorizontally,
            bool useIceGore1)
        {
            Texture2D texture = NpcFrozenBodyPalette.GetTexture(GetIceGoreTexture(useIceGore1), 0.20f);
            GetIceGoreTransform(
                baseScale,
                visualOffset,
                flipHorizontally,
                out float scale,
                out float rotation,
                out SpriteEffects effects);
            if (NpcBodySpriteCapture.TryGet(npc, out NpcBodySpriteCapture.SpriteData body))
                body.TransformAttachment(rotation, effects, out rotation, out effects);
            Color light = Lighting.GetColor((int)(worldPosition.X / 16f), (int)(worldPosition.Y / 16f));
            float pulse = 0.5f + 0.5f * MathF.Sin((float)(Main.GameUpdateCount % 180) * MathHelper.TwoPi / 180f);
            Color drawColor = GetNPCIceColor(light, effectStrength, pulse);

            spriteBatch.Draw(
                texture,
                screenPosition,
                null,
                drawColor,
                rotation,
                texture.Size() * 0.5f,
                scale,
                effects,
                0f);

            FrozenGoreSystem.AddFrozenGoreLight(
                worldPosition,
                GetIceGoreLightIntensity(effectStrength, scale, useIceGore1));
        }

        internal static Color GetNPCIceColor(Color light, float strength, float whitePulse)
        {
            // One premultiplied pass keeps the white peak translucent instead of
            // adding a second bright layer that washes out the body underneath.
            whitePulse = MathHelper.Clamp(whitePulse, 0f, 1f);
            Color icy = new Color(light.R * 190 / 255, light.G * 222 / 255, light.B, light.A);
            Color peak = Color.Lerp(light, Color.White, 0.32f);
            float opacity = MathHelper.Lerp(0.40f, 0.68f, whitePulse) * MathHelper.Clamp(strength, 0f, 1f);
            return Color.Lerp(icy, peak, whitePulse) * opacity;
        }

        private static void AddIceGoreDrawData(
            List<DrawData> drawDataCache,
            Vector2 worldPosition,
            Vector2 screenPosition,
            float baseScale,
            float effectStrength,
            int visualOffset,
            bool flipHorizontally,
            bool useIceGore1)
        {
            Texture2D texture = GetIceGoreTexture(useIceGore1);
            GetIceGoreTransform(
                baseScale,
                visualOffset,
                flipHorizontally,
                out float scale,
                out float rotation,
                out SpriteEffects effects);

            drawDataCache.Add(new DrawData(
                texture,
                screenPosition,
                null,
                GetIceGoreDrawColor(worldPosition, effectStrength),
                rotation,
                texture.Size() * 0.5f,
                scale,
                effects,
                0));

            drawDataCache.Add(new DrawData(
                texture,
                screenPosition,
                null,
                GetIceGoreGlowColor(effectStrength),
                rotation,
                texture.Size() * 0.5f,
                scale,
                effects,
                0));

            FrozenGoreSystem.AddFrozenGoreLight(
                worldPosition,
                GetIceGoreLightIntensity(effectStrength, scale, useIceGore1));
        }

        internal static void GetIceGoreTransform(
            float baseScale,
            int visualOffset,
            bool flipHorizontally,
            out float scale,
            out float rotation,
            out SpriteEffects effects)
        {
            // Ice attached to a body remains rigid. The offset still gives each
            // shard a stable angle, but scale and rotation no longer pulse or sway.
            scale = baseScale;
            rotation = ((visualOffset % 7) - 3) * 0.14f;
            effects = flipHorizontally ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        }

        private static Color GetIceGoreDrawColor(Vector2 worldPosition, float effectStrength)
        {
            Color frozenColor = FrozenGoreSystem.GetFrozenGoreDrawColor(worldPosition);
            return Color.Lerp(Color.Transparent, frozenColor, MathHelper.Clamp(effectStrength, 0f, 1f));
        }

        private static Color GetIceGoreGlowColor(float effectStrength)
        {
            float progress = 1f - MathHelper.Clamp(effectStrength, 0f, 1f);
            Color glowColor = FrozenGoreSystem.GetFrozenGoreGlowColor(progress);
            glowColor.A = 0;
            return glowColor;
        }

        private static float GetIceGoreLightIntensity(
            float effectStrength,
            float scale,
            bool useIceGore1)
        {
            float intensity = MathHelper.Clamp(effectStrength, 0f, 1f) * 0.8f;
            return useIceGore1 ? intensity * scale : intensity;
        }

        private static int GetBodyVisualCount(float visualSize)
        {
            int sizeScaledCount = 2 + (int)(Math.Max(0f, visualSize) / BodyVisualSizeStep);
            return Math.Clamp(sizeScaledCount, MinimumBodyVisualCount, BodyAnchors.Length);
        }

        private static int GetFlameFrame(int animationOffset)
        {
            int gameTicks = (int)(Main.GameUpdateCount % 1000000);
            int frameSpeed = 5 + Math.Abs(animationOffset % 4);
            return (gameTicks / frameSpeed + Math.Abs(animationOffset)) % FlameFrameCount;
        }

        private static Texture2D GetFlameTexture()
        {
            if (cachedFlameTexture == null || cachedFlameTexture.IsDisposed)
            {
                cachedFlameTexture = ModContent.Request<Texture2D>("SariaMod/Items/Ruby/Flame").Value;
            }

            return cachedFlameTexture;
        }

        private static Texture2D GetIceGoreTexture(bool useIceGore1)
        {
            if (useIceGore1)
            {
                if (cachedIceGore1Texture == null || cachedIceGore1Texture.IsDisposed)
                {
                    cachedIceGore1Texture = ModContent.Request<Texture2D>("SariaMod/Gores/IceGore1").Value;
                }

                return cachedIceGore1Texture;
            }

            if (cachedIceGore2Texture == null || cachedIceGore2Texture.IsDisposed)
            {
                cachedIceGore2Texture = ModContent.Request<Texture2D>("SariaMod/Gores/IceGore2").Value;
            }

            return cachedIceGore2Texture;
        }

        private static bool TryGetMask(
            Texture2D texture,
            Rectangle sourceRectangle,
            out SpriteAlphaMask mask)
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.FireMaskLookup);

            SpriteMaskKey key = new SpriteMaskKey(texture, sourceRectangle);
            if (AlphaMaskCache.TryGetValue(key, out mask))
            {
                PerformanceProfiler.IncrementCounter(PerformanceCounter.MaskHits);
                return mask.Readable;
            }

            PerformanceProfiler.IncrementCounter(PerformanceCounter.MaskMisses);
            mask = SpriteAlphaMask.Create(texture, sourceRectangle);
            int newMaskBytes = mask.CacheBytes;
            MakeMaskCacheRoom(newMaskBytes, reserveEntry: true);

            AlphaMaskCache[key] = mask;
            mask.CacheTracked = true;
            AlphaMaskCacheOrder.Enqueue(key);
            cachedMaskBytes += newMaskBytes;
            PerformanceProfiler.SetCounter(PerformanceCounter.MaskCacheEntries, AlphaMaskCache.Count);
            PerformanceProfiler.SetCounter(PerformanceCounter.MaskCacheBytes, cachedMaskBytes);
            return mask.Readable;
        }

        private static void MakeMaskCacheRoom(int additionalBytes, bool reserveEntry)
        {
            int evictions = 0;
            while (((reserveEntry && AlphaMaskCache.Count >= MaximumCachedMasks)
                    || cachedMaskBytes + additionalBytes > MaximumCachedMaskBytes)
                && AlphaMaskCacheOrder.Count > 0)
            {
                SpriteMaskKey oldestKey = AlphaMaskCacheOrder.Dequeue();
                if (AlphaMaskCache.Remove(oldestKey, out SpriteAlphaMask oldestMask))
                {
                    cachedMaskBytes -= oldestMask.CacheBytes;
                    oldestMask.CacheTracked = false;
                    evictions++;
                }
            }

            if (evictions > 0)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.MaskEvictions, evictions);

            PerformanceProfiler.SetCounter(PerformanceCounter.MaskCacheEntries, AlphaMaskCache.Count);
            PerformanceProfiler.SetCounter(PerformanceCounter.MaskCacheBytes, cachedMaskBytes);
        }

        private static bool IsValidSourceRectangle(Texture2D texture, Rectangle rectangle)
        {
            return texture != null
                && !texture.IsDisposed
                && rectangle.Width > 0
                && rectangle.Height > 0
                && rectangle.X >= 0
                && rectangle.Y >= 0
                && rectangle.Right <= texture.Width
                && rectangle.Bottom <= texture.Height;
        }

        private readonly struct SpriteMaskKey : IEquatable<SpriteMaskKey>
        {
            private readonly Texture2D texture;
            private readonly Rectangle sourceRectangle;

            internal SpriteMaskKey(Texture2D texture, Rectangle sourceRectangle)
            {
                this.texture = texture;
                this.sourceRectangle = sourceRectangle;
            }

            public bool Equals(SpriteMaskKey other)
            {
                return ReferenceEquals(texture, other.texture)
                    && sourceRectangle.Equals(other.sourceRectangle);
            }

            public override bool Equals(object obj)
            {
                return obj is SpriteMaskKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(RuntimeHelpers.GetHashCode(texture), sourceRectangle);
            }
        }

        private sealed class SpriteAlphaMask
        {
            internal bool Readable { get; }
            internal byte[] Alpha { get; }
            internal int Width { get; }
            internal Rectangle OpaqueBounds { get; }
            internal List<Vector2> OpaqueSamples { get; }
            internal bool CacheTracked { get; set; }
            internal int CacheBytes => Alpha.Length + (iceLayout?.CacheBytes ?? 0);
            private int[] bodyAnchorSampleIndices;
            private float[] bodyAnchorOpaqueWidths;
            private NpcIceBodyLayout iceLayout;

            private SpriteAlphaMask(
                bool readable,
                byte[] alpha,
                int width,
                Rectangle opaqueBounds,
                List<Vector2> opaqueSamples)
            {
                Readable = readable;
                Alpha = alpha;
                Width = width;
                OpaqueBounds = opaqueBounds;
                OpaqueSamples = opaqueSamples;
            }

            internal NpcIceBodyLayout GetIceLayout()
            {
                if (iceLayout == null)
                {
                    iceLayout = NpcIceBodyLayout.Create(Alpha, Width, Width > 0 ? Alpha.Length / Width : 0,
                        OpaqueAlphaThreshold);
                    if (CacheTracked)
                    {
                        cachedMaskBytes += iceLayout.CacheBytes;
                        MakeMaskCacheRoom(0, reserveEntry: false);
                    }
                }
                return iceLayout;
            }

            internal int[] GetBodyAnchorSampleIndices()
            {
                if (bodyAnchorSampleIndices != null)
                {
                    return bodyAnchorSampleIndices;
                }

                int[] resolvedIndices = new int[BodyAnchors.Length];
                Array.Fill(resolvedIndices, -1);
                List<int> usedPoints = new List<int>(BodyAnchors.Length);
                long candidatesScanned = 0L;

                for (int i = 0; i < BodyAnchors.Length; i++)
                {
                    Vector2 target = GetMaskTarget(this, BodyAnchors[i]);
                    int pointIndex = FindNearestUnusedPoint(
                        OpaqueSamples,
                        target,
                        usedPoints,
                        out int anchorCandidatesScanned);
                    candidatesScanned += anchorCandidatesScanned;
                    resolvedIndices[i] = pointIndex;
                    if (pointIndex >= 0)
                    {
                        usedPoints.Add(pointIndex);
                    }
                }

                bodyAnchorSampleIndices = resolvedIndices;
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.NpcBodyAnchorResolutions);
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.NpcBodyAnchorCandidatesScanned,
                    candidatesScanned);
                return bodyAnchorSampleIndices;
            }

            internal float GetLocalOpaqueWidth(Vector2 point)
            {
                if (!Readable || Width <= 0 || Alpha.Length == 0)
                {
                    return 0f;
                }

                int height = Alpha.Length / Width;
                int centerX = Math.Clamp((int)Math.Floor(point.X), 0, Width - 1);
                int centerY = Math.Clamp((int)Math.Floor(point.Y), 0, height - 1);
                float widthSum = 0f;
                float weightSum = 0f;

                // Average a few nearby rows to smooth texture antialiasing without
                // accidentally measuring the full width of a disconnected part.
                for (int yOffset = -2; yOffset <= 2; yOffset++)
                {
                    int y = centerY + yOffset;
                    if (y < 0 || y >= height || !IsOpaque(centerX, y))
                    {
                        continue;
                    }

                    int left = centerX;
                    while (left > 0 && IsOpaque(left - 1, y))
                    {
                        left--;
                    }

                    int right = centerX;
                    while (right < Width - 1 && IsOpaque(right + 1, y))
                    {
                        right++;
                    }

                    float weight = 3f - Math.Abs(yOffset);
                    widthSum += (right - left + 1) * weight;
                    weightSum += weight;
                }

                return weightSum > 0f ? widthSum / weightSum : 0f;
            }

            internal float[] GetBodyAnchorOpaqueWidths()
            {
                if (bodyAnchorOpaqueWidths != null)
                {
                    return bodyAnchorOpaqueWidths;
                }

                int[] sampleIndices = GetBodyAnchorSampleIndices();
                float[] resolvedWidths = new float[BodyAnchors.Length];
                for (int i = 0; i < resolvedWidths.Length; i++)
                {
                    int sampleIndex = sampleIndices[i];
                    if (sampleIndex >= 0)
                    {
                        resolvedWidths[i] = GetLocalOpaqueWidth(OpaqueSamples[sampleIndex]);
                    }
                }

                bodyAnchorOpaqueWidths = resolvedWidths;
                return bodyAnchorOpaqueWidths;
            }

            internal static SpriteAlphaMask Create(Texture2D texture, Rectangle sourceRectangle)
            {
                using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.FireMaskBuild);

                int pixelCount = sourceRectangle.Width * sourceRectangle.Height;
                PerformanceProfiler.IncrementCounter(PerformanceCounter.MaskBuilds);
                try
                {
                    Color[] pixels = new Color[pixelCount];
                    using (PerformanceProfiler.Measure(PerformanceCategory.TextureReadback))
                    {
                        texture.GetData(0, sourceRectangle, pixels, 0, pixelCount);
                    }
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.MaskPixelsRead, pixelCount);
                    byte[] alpha = new byte[pixelCount];
                    int minimumX = sourceRectangle.Width;
                    int minimumY = sourceRectangle.Height;
                    int maximumX = -1;
                    int maximumY = -1;

                    for (int y = 0; y < sourceRectangle.Height; y++)
                    {
                        for (int x = 0; x < sourceRectangle.Width; x++)
                        {
                            int index = x + y * sourceRectangle.Width;
                            byte pixelAlpha = pixels[index].A;
                            alpha[index] = pixelAlpha;
                            if (pixelAlpha >= OpaqueAlphaThreshold)
                            {
                                minimumX = Math.Min(minimumX, x);
                                minimumY = Math.Min(minimumY, y);
                                maximumX = Math.Max(maximumX, x);
                                maximumY = Math.Max(maximumY, y);
                            }
                        }
                    }

                    Rectangle opaqueBounds = maximumX >= minimumX && maximumY >= minimumY
                        ? new Rectangle(
                            minimumX,
                            minimumY,
                            maximumX - minimumX + 1,
                            maximumY - minimumY + 1)
                        : Rectangle.Empty;
                    List<Vector2> samples = BuildOpaqueSamples(
                        alpha,
                        sourceRectangle.Width,
                        sourceRectangle.Height);

                    return new SpriteAlphaMask(true, alpha, sourceRectangle.Width, opaqueBounds, samples);
                }
                catch
                {
                    // Some dynamically generated textures cannot be read back. Do
                    // not guess a body position for them because that could place a
                    // flame over a transparent part of the sprite.
                    return new SpriteAlphaMask(false, Array.Empty<byte>(), 0, Rectangle.Empty, new List<Vector2>());
                }
            }

            internal bool IsOpaque(int x, int y)
            {
                int index = x + y * Width;
                return Readable
                    && x >= 0
                    && y >= 0
                    && Width > 0
                    && index >= 0
                    && index < Alpha.Length
                    && Alpha[index] >= OpaqueAlphaThreshold;
            }

            private static List<Vector2> BuildOpaqueSamples(byte[] alpha, int width, int height)
            {
                int sampleStep = Math.Max(1, Math.Min(width, height) / 24);
                List<Vector2> samples = new List<Vector2>();
                for (int y = 0; y < height; y += sampleStep)
                {
                    for (int x = 0; x < width; x += sampleStep)
                    {
                        if (alpha[x + y * width] >= OpaqueAlphaThreshold)
                        {
                            samples.Add(new Vector2(x + 0.5f, y + 0.5f));
                        }
                    }
                }

                // A very thin sprite can fall between the sampling lines. Preserve
                // the opaque-pixel guarantee by finding exact pixels in that case.
                if (samples.Count == 0)
                {
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            if (alpha[x + y * width] >= OpaqueAlphaThreshold)
                            {
                                samples.Add(new Vector2(x + 0.5f, y + 0.5f));
                            }
                        }
                    }
                }

                return samples;
            }
        }
    }

    public sealed class BurningBodyFlameVisualSystem : ModSystem
    {
        public override void Load()
        {
            NpcBodySpriteCapture.Load();
        }

        public override void PostUpdatePlayers()
        {
            BurningBodyFlameVisuals.UpdatePlayerFlameFades();
        }

        public override void PostDrawInterface(SpriteBatch spriteBatch)
        {
            NpcFrozenBodyCoating.EndFrame();
        }

        public override void OnWorldLoad()
        {
            BurningBodyFlameVisuals.ClearNPCAttachments();
            BurningBodyFlameVisuals.ClearPlayerFlameFades();
            BurningBodyFlameVisuals.ClearPlayerIceFades();
        }

        public override void OnWorldUnload()
        {
            BurningBodyFlameVisuals.ClearNPCAttachments();
            BurningBodyFlameVisuals.ClearPlayerFlameFades();
            BurningBodyFlameVisuals.ClearPlayerIceFades();
        }

        public override void Unload()
        {
            NpcBodySpriteCapture.Unload();
            BurningBodyFlameVisuals.ClearCache();
            Main.QueueMainThreadAction(NpcFrozenBodyCoating.EndFrame);
        }
    }

    public sealed class BurningBodyFlameMaskStartLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition()
        {
            return new BeforeParent(PlayerDrawLayers.Skin);
        }

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            return BurningBodyFlamePlayerLayer.ShouldDrawBodyVisuals(drawInfo);
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            BurningBodyFlameVisuals.RecordPlayerBodyDrawStart(ref drawInfo);
        }
    }

    public sealed class BurningBodyFlamePlayerLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition()
        {
            // Skin, legs, torso, armor and head are now available for alpha
            // testing. Later accessories and the held item cannot become roots.
            return new AfterParent(PlayerDrawLayers.Head);
        }

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            return ShouldDrawBodyVisuals(drawInfo);
        }

        internal static bool ShouldDrawFlames(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return IsDrawablePlayer(drawInfo)
                && BurningBodyFlameVisuals.GetPlayerFlameOpacity(player) > 0f;
        }

        internal static bool ShouldDrawIceGores(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return IsDrawablePlayer(drawInfo)
                && !BurningBodyFlameVisuals.IsPlayerBurning2Active(player)
                && BurningBodyFlameVisuals.GetPlayerIceOpacity(player) > 0f;
        }

        internal static bool ShouldDrawBodyVisuals(PlayerDrawSet drawInfo)
        {
            return ShouldDrawFlames(drawInfo) || ShouldDrawIceGores(drawInfo);
        }

        private static bool IsDrawablePlayer(PlayerDrawSet drawInfo)
        {
            return drawInfo.shadow <= 0f
                && drawInfo.drawPlayer.active
                && !drawInfo.drawPlayer.dead;
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            if (ShouldDrawFlames(drawInfo))
            {
                BurningBodyFlameVisuals.AddPlayerFlames(ref drawInfo);
            }
            else if (ShouldDrawIceGores(drawInfo))
            {
                BurningBodyFlameVisuals.AddPlayerIceGores(ref drawInfo);
            }
        }
    }
}
