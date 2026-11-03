using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    // The frame closes after FNA EndDraw/Present, so drawing, asset handoff,
    // and buffer-swap waits belong to the same completed frame.
    internal static class PerformanceFrameHooks
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static MethodInfo endDrawMethod, assetMethod, modAssetMethod, slice9Method, slice4Method;
        private static readonly Action<Action<Game>, Game> EndDrawHandler = MeasureEndDraw;
        private static readonly Action<Action<AssetRepository>, AssetRepository> AssetsHandler = MeasureAssets;
        private static readonly Action<Action> ModAssetsHandler = MeasureModAssets;
        // Vanilla draws a solid tile in 9 lit pieces when its light passes the
        // high quality requirement (30 at full quality), 4 past the medium one,
        // otherwise 1. These count the 9 and 4 piece tiles per rebuild.
        private delegate void SliceCall(int x, int y, ref Vector3[] slices);
        private delegate void SliceHook(SliceCall orig, int x, int y, ref Vector3[] slices);
        private static readonly SliceHook Slice9Handler = Count9Slice;
        private static readonly SliceHook Slice4Handler = Count4Slice;
        private static int drawDepth, drawThread;
        private static bool InDraw => drawDepth > 0 && drawThread == Environment.CurrentManagedThreadId;
        internal static string CoverageNote { get; private set; } = "";

        internal static void Load(Mod mod)
        {
            if (Main.dedServ) return;
            On.Terraria.Main.Update += MeasureEngineUpdate;
            On.Terraria.Main.Draw += MeasureDraw;
            PerformanceFrameDiagnostics.DrawHook = true;
            try
            {
                // Use tModLoader's managed endpoint ownership, just like On.*.
                // Raw Hook instances require native access during real mod loading.
                MethodInfo method = typeof(Game).GetMethod("EndDraw", All);
                HookEndpointManager.Add(method, EndDrawHandler);
                endDrawMethod = method;
                PerformanceFrameDiagnostics.PresentationHook = true;
            }
            catch (Exception error)
            {
                CoverageNote = "Presentation timing unavailable; frames end after Draw.";
                mod?.Logger?.Warn(CoverageNote, error);
            }
            try
            {
                MethodInfo method = typeof(AssetRepository).GetMethod("TransferCompletedAssets", All);
                HookEndpointManager.Add(method, AssetsHandler);
                assetMethod = method;
                method = typeof(ModContent).GetMethod("TransferCompletedAssets", All);
                HookEndpointManager.Add(method, ModAssetsHandler);
                modAssetMethod = method;
            }
            catch (Exception error)
            {
                CoverageNote += " Asset transfer detail unavailable or partial; full drawing still includes it.";
                mod?.Logger?.Warn(CoverageNote, error);
            }
            try
            {
                Type[] sliceTypes = { typeof(int), typeof(int), typeof(Vector3[]).MakeByRefType() };
                slice9Method = typeof(Lighting).GetMethod("GetColor9Slice", All, null, sliceTypes, null);
                slice4Method = typeof(Lighting).GetMethod("GetColor4Slice", All, null, sliceTypes, null);
                HookEndpointManager.Add(slice9Method, Slice9Handler);
                HookEndpointManager.Add(slice4Method, Slice4Handler);
            }
            catch (Exception error)
            {
                slice9Method = slice4Method = null;
                mod?.Logger?.Warn("Tile piece counters unavailable.", error);
            }
            On.Terraria.Main.DrawTiles += MeasureDrawTiles;
            On.Terraria.Main.DrawWalls += MeasureDrawWalls;
            On.Terraria.Main.RenderTiles += MeasureRenderTiles;
            On.Terraria.Main.RenderTiles2 += MeasureRenderTiles2;
            On.Terraria.Main.RenderWalls += MeasureRenderWalls;
            On.Terraria.Main.DrawBackground += MeasureDrawBackground;
            On.Terraria.Main.RenderBackground += MeasureRenderBackground;
            On.Terraria.Main.DrawWater += MeasureDrawWater;
            On.Terraria.Main.RenderWater += MeasureRenderWater;
            On.Terraria.Main.DrawNPCs += MeasureDrawNPCs;
            On.Terraria.Main.DrawCachedNPCs += MeasureDrawCachedNPCs;
            On.Terraria.Main.DrawProjectiles += MeasureDrawProjectiles;
            On.Terraria.Main.DrawCachedProjs += MeasureDrawCachedProjs;
            On.Terraria.Main.DrawPlayers_BehindNPCs += MeasureDrawPlayers_BehindNPCs;
            On.Terraria.Main.DrawPlayers_AfterProjectiles += MeasureDrawPlayers_AfterProjectiles;
            On.Terraria.Main.DrawDust += MeasureDrawDust;
            On.Terraria.Main.DrawGore += MeasureDrawGore;
            On.Terraria.Main.DrawInterface += MeasureDrawInterface;
            On.Terraria.Main.DrawMap += MeasureDrawMap;
            On.Terraria.Main.DrawToMap += MeasureDrawToMap;
            On.Terraria.Main.EnsureRenderTargetContent += MeasureEnsureRenderTargetContent;
            On.Terraria.Lighting.LightTiles += MeasureLighting;
            On.Terraria.Main.DoDraw_UpdateCameraPosition += MeasureCamera;
            On.Terraria.Main.DrawProj += MeasureProjectileDraw;
            On.Terraria.Main.DrawNPC += MeasureNpcDraw;
        }

        internal static void Unload()
        {
            On.Terraria.Main.Update -= MeasureEngineUpdate;
            On.Terraria.Main.Draw -= MeasureDraw;
            if (slice9Method != null) HookEndpointManager.Remove(slice9Method, Slice9Handler);
            if (slice4Method != null) HookEndpointManager.Remove(slice4Method, Slice4Handler);
            slice9Method = slice4Method = null;
            On.Terraria.Main.DrawTiles -= MeasureDrawTiles;
            On.Terraria.Main.DrawWalls -= MeasureDrawWalls;
            On.Terraria.Main.RenderTiles -= MeasureRenderTiles;
            On.Terraria.Main.RenderTiles2 -= MeasureRenderTiles2;
            On.Terraria.Main.RenderWalls -= MeasureRenderWalls;
            On.Terraria.Main.DrawBackground -= MeasureDrawBackground;
            On.Terraria.Main.RenderBackground -= MeasureRenderBackground;
            On.Terraria.Main.DrawWater -= MeasureDrawWater;
            On.Terraria.Main.RenderWater -= MeasureRenderWater;
            On.Terraria.Main.DrawNPCs -= MeasureDrawNPCs;
            On.Terraria.Main.DrawCachedNPCs -= MeasureDrawCachedNPCs;
            On.Terraria.Main.DrawProjectiles -= MeasureDrawProjectiles;
            On.Terraria.Main.DrawCachedProjs -= MeasureDrawCachedProjs;
            On.Terraria.Main.DrawPlayers_BehindNPCs -= MeasureDrawPlayers_BehindNPCs;
            On.Terraria.Main.DrawPlayers_AfterProjectiles -= MeasureDrawPlayers_AfterProjectiles;
            On.Terraria.Main.DrawDust -= MeasureDrawDust;
            On.Terraria.Main.DrawGore -= MeasureDrawGore;
            On.Terraria.Main.DrawInterface -= MeasureDrawInterface;
            On.Terraria.Main.DrawMap -= MeasureDrawMap;
            On.Terraria.Main.DrawToMap -= MeasureDrawToMap;
            On.Terraria.Main.EnsureRenderTargetContent -= MeasureEnsureRenderTargetContent;
            On.Terraria.Lighting.LightTiles -= MeasureLighting;
            On.Terraria.Main.DoDraw_UpdateCameraPosition -= MeasureCamera;
            On.Terraria.Main.DrawProj -= MeasureProjectileDraw;
            On.Terraria.Main.DrawNPC -= MeasureNpcDraw;
            if (endDrawMethod != null) HookEndpointManager.Remove(endDrawMethod, EndDrawHandler);
            if (assetMethod != null) HookEndpointManager.Remove(assetMethod, AssetsHandler);
            if (modAssetMethod != null) HookEndpointManager.Remove(modAssetMethod, ModAssetsHandler);
            endDrawMethod = assetMethod = modAssetMethod = null;
            PerformanceFrameDiagnostics.PresentationHook = PerformanceFrameDiagnostics.DrawHook = false;
            drawDepth = 0; CoverageNote = "";
            PerformanceFrameDiagnostics.Reset();
        }

        private static void MeasureEngineUpdate(On.Terraria.Main.orig_Update orig, Main self, GameTime gameTime)
        {
            if (!PerformanceProfiler.Enabled) { orig(self, gameTime); return; }
            PerformanceFrameDiagnostics.NoteFocus(self.IsActive);
            long start = Stopwatch.GetTimestamp();
            try { orig(self, gameTime); }
            finally { PerformanceFrameDiagnostics.AddEngineUpdate(start); }
        }

        private static void MeasureDraw(On.Terraria.Main.orig_Draw orig, Main self, GameTime gameTime)
        {
            if (!PerformanceProfiler.Enabled) { orig(self, gameTime); return; }
            PerformanceFrameDiagnostics.NoteFocus(self.IsActive);
            drawThread = Environment.CurrentManagedThreadId;
            drawDepth++;
            long start = PerformanceProfiler.BeginTiming(PerformanceCategory.FullDraw);
            try { orig(self, gameTime); }
            finally
            {
                PerformanceProfiler.EndTiming(PerformanceCategory.FullDraw, start);
                if (--drawDepth == 0)
                {
                    PerformanceFrameDiagnostics.AddDraw(start);
                    if (!PerformanceFrameDiagnostics.PresentationHook) PerformanceProfiler.RecordFrame();
                }
            }
        }

        private static void MeasureEndDraw(Action<Game> orig, Game self)
        {
            if (self is not Main || !PerformanceProfiler.Enabled) { orig(self); return; }
            long start = PerformanceProfiler.BeginTiming(PerformanceCategory.FramePresentation);
            try { orig(self); }
            finally
            {
                PerformanceProfiler.EndTiming(PerformanceCategory.FramePresentation, start);
                PerformanceFrameDiagnostics.AddPresentation(start);
                PerformanceFrameDiagnostics.NoteFocus(self.IsActive);
                PerformanceProfiler.RecordFrame();
            }
        }

        private static void MeasureAssets(Action<AssetRepository> orig, AssetRepository self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawAssetTransfer) : default;
            orig(self);
        }

        private static void MeasureModAssets(Action orig)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawAssetTransfer) : default;
            orig();
        }

        private static void MeasureLighting(On.Terraria.Lighting.orig_LightTiles orig, int firstX, int lastX, int firstY, int lastY)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawLighting) : default;
            orig(firstX, lastX, firstY, lastY);
        }

        private static void MeasureCamera(On.Terraria.Main.orig_DoDraw_UpdateCameraPosition orig)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawCamera) : default;
            orig();
        }

        private static void MeasureProjectileDraw(On.Terraria.Main.orig_DrawProj orig, Main self, int index)
        {
            if (!InDraw || !PerformanceProfiler.Enabled) { orig(self, index); return; }
            Projectile entity = Main.projectile[index];
            int type = entity.type, identity = entity.identity, owner = entity.owner;
            long start = Stopwatch.GetTimestamp();
            bool completed = false;
            try { orig(self, index); completed = true; }
            finally { PerformanceFrameDiagnostics.ObserveEntity(true, true, type, index, identity, owner, start, !completed); }
        }

        private static void MeasureNpcDraw(On.Terraria.Main.orig_DrawNPC orig, Main self, int index, bool behindTiles)
        {
            if (!InDraw || !PerformanceProfiler.Enabled) { orig(self, index, behindTiles); return; }
            int type = Main.npc[index].type;
            long start = Stopwatch.GetTimestamp();
            bool completed = false;
            try { orig(self, index, behindTiles); completed = true; }
            finally { PerformanceFrameDiagnostics.ObserveEntity(true, false, type, index, -1, -1, start, !completed); }
        }

        private static void Count9Slice(SliceCall orig, int x, int y, ref Vector3[] slices)
        {
            PerformanceProfiler.IncrementCounter(PerformanceCounter.TerrainTiles9Slice);
            orig(x, y, ref slices);
        }

        private static void Count4Slice(SliceCall orig, int x, int y, ref Vector3[] slices)
        {
            PerformanceProfiler.IncrementCounter(PerformanceCounter.TerrainTiles4Slice);
            orig(x, y, ref slices);
        }

        private static void MeasureDrawTiles(On.Terraria.Main.orig_DrawTiles orig, Main self, bool solidLayer, bool forRenderTargets, bool intoRenderTargets, int waterStyle)
        {
            using var detail = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.TerrainTileDraw) : default;
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawTerrain) : default;
            orig(self, solidLayer, forRenderTargets, intoRenderTargets, waterStyle);
        }

        private static void MeasureDrawWalls(On.Terraria.Main.orig_DrawWalls orig, Main self)
        {
            using var detail = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.TerrainWallDraw) : default;
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawTerrain) : default;
            orig(self);
        }

        private static void MeasureRenderTiles(On.Terraria.Main.orig_RenderTiles orig, Main self)
        {
            using var detail = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.TerrainTileRebuild) : default;
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawTerrain) : default;
            orig(self);
        }

        private static void MeasureRenderTiles2(On.Terraria.Main.orig_RenderTiles2 orig, Main self)
        {
            using var detail = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.TerrainBackTileRebuild) : default;
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawTerrain) : default;
            orig(self);
        }

        private static void MeasureRenderWalls(On.Terraria.Main.orig_RenderWalls orig, Main self)
        {
            using var detail = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.TerrainWallRebuild) : default;
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawTerrain) : default;
            orig(self);
        }

        private static void MeasureDrawBackground(On.Terraria.Main.orig_DrawBackground orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawBackground) : default;
            orig(self);
        }

        private static void MeasureRenderBackground(On.Terraria.Main.orig_RenderBackground orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawBackground) : default;
            orig(self);
        }

        private static void MeasureDrawWater(On.Terraria.Main.orig_DrawWater orig, Main self, bool bg, int waterStyle, float alpha)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawLiquids) : default;
            orig(self, bg, waterStyle, alpha);
        }

        private static void MeasureRenderWater(On.Terraria.Main.orig_RenderWater orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawLiquids) : default;
            orig(self);
        }

        private static void MeasureDrawNPCs(On.Terraria.Main.orig_DrawNPCs orig, Main self, bool behindTiles)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawNpcs) : default;
            orig(self, behindTiles);
        }

        private static void MeasureDrawCachedNPCs(On.Terraria.Main.orig_DrawCachedNPCs orig, Main self, List<int> cache, bool behindTiles)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawNpcs) : default;
            orig(self, cache, behindTiles);
        }

        private static void MeasureDrawProjectiles(On.Terraria.Main.orig_DrawProjectiles orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawProjectiles) : default;
            orig(self);
        }

        private static void MeasureDrawCachedProjs(On.Terraria.Main.orig_DrawCachedProjs orig, Main self, List<int> cache, bool startSpriteBatch)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawProjectiles) : default;
            orig(self, cache, startSpriteBatch);
        }

        private static void MeasureDrawPlayers_BehindNPCs(On.Terraria.Main.orig_DrawPlayers_BehindNPCs orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawPlayers) : default;
            orig(self);
        }

        private static void MeasureDrawPlayers_AfterProjectiles(On.Terraria.Main.orig_DrawPlayers_AfterProjectiles orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawPlayers) : default;
            orig(self);
        }

        private static void MeasureDrawDust(On.Terraria.Main.orig_DrawDust orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawParticles) : default;
            orig(self);
        }

        private static void MeasureDrawGore(On.Terraria.Main.orig_DrawGore orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawParticles) : default;
            orig(self);
        }

        private static void MeasureDrawInterface(On.Terraria.Main.orig_DrawInterface orig, Main self, GameTime gameTime)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawInterface) : default;
            orig(self, gameTime);
        }

        private static void MeasureDrawMap(On.Terraria.Main.orig_DrawMap orig, Main self, GameTime gameTime)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawMap) : default;
            orig(self, gameTime);
        }

        private static void MeasureDrawToMap(On.Terraria.Main.orig_DrawToMap orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawMap) : default;
            orig(self);
        }

        private static void MeasureEnsureRenderTargetContent(On.Terraria.Main.orig_EnsureRenderTargetContent orig, Main self)
        {
            using var timing = InDraw ? PerformanceProfiler.Measure(PerformanceCategory.DrawRenderTargets) : default;
            orig(self);
        }

    }
}

