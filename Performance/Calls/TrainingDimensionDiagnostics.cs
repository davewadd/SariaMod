using System;
using Terraria;
using Terraria.ModLoader;
using Microsoft.Xna.Framework;
using SariaMod.SubWorlds;

namespace SariaMod.Performance
{
    internal static class TrainingDimensionDiagnostics
    {
        internal static void State(string state) =>
            ModContent.GetInstance<SariaMod>().Logger.Info(
                $"TrainingDimension: {state}; gameMenu={Main.gameMenu}, menuMode={Main.menuMode}, "
                + $"world={Main.worldName}, generating={WorldGen.generatingWorld}, loadSuccess={WorldGen.loadSuccess}.");

        internal static void Failure(Exception error) =>
            ModContent.GetInstance<SariaMod>().Logger.Error("TrainingDimension travel failed. Existing saves were retained.", error);

        internal static void SectionNavigation(int from, int to, string activity, bool fullRun) =>
            TrainingDimensionRecorder.Event("section-navigation", new { from, to, activity, fullRun });

        internal static void RecordFailure(Exception error)
        {
            if (ModLoader.TryGetMod("SariaMod", out Mod mod))
                mod.Logger.Error("Training diagnostic recording failed.", error);
        }

        internal static void MenuLayoutFailure(string operation, Exception error)
        {
            if (ModLoader.TryGetMod("SariaMod", out Mod mod))
                mod.Logger.Warn($"Training menu position could not {operation}; the menu remains available.", error);
        }

        internal static void Blocked(string reason, Vector2 position, Vector2 target, int node, int count)
        {
            TrainingDimensionRecorder.Event("observation-blocked", new { reason, position, target, node, count });
            if (!Main.dedServ && ModLoader.TryGetMod("SariaMod", out Mod mod))
                mod.Logger.Info($"Training observation blocked: {reason} position={position}, target={target}, node={node}/{count}.");
        }
    }
}
