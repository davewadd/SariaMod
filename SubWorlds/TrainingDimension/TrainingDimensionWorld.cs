using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;
using Terraria.GameContent.Generation;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.WorldBuilding;

namespace SariaMod.SubWorlds
{
    public sealed class TrainingDimensionWorld : ModSystem
    {
        internal static Guid Owner { get; private set; }
        internal static bool GenerationFinished { get; private set; }
        internal static bool HasPlayerPosition { get; private set; }
        internal static bool HasSariaPosition { get; private set; }
        internal static Vector2 LastPlayerPosition { get; private set; }
        internal static Vector2 LastSariaPosition { get; private set; }
        private static bool extensionBuilt;
        private static bool castleBuilt;
        private static int expandedAreasBuilt;
        private static int courseVersion;
        private static int previousBeachDistance;
        private static bool usingCourseBeaches;

        private static void ResetWorld()
        {
            if (usingCourseBeaches)
            {
                WorldGen.beachDistance = previousBeachDistance;
                usingCourseBeaches = false;
            }
            Owner = Guid.Empty;
            GenerationFinished = false;
            HasPlayerPosition = false;
            HasSariaPosition = false;
            LastPlayerPosition = Vector2.Zero;
            LastSariaPosition = Vector2.Zero;
            extensionBuilt = false;
            castleBuilt = false;
            expandedAreasBuilt = 0;
            courseVersion = 0;
        }

        public override void OnWorldLoad() => ResetWorld();

        public override void ModifyWorldGenTasks(List<GenPass> tasks, ref float totalWeight)
        {
            if (!TrainingDimensionTravel.Generating)
                return;
            tasks.Clear();
            tasks.Add(new PassLegacy("TrainingDimension", (progress, configuration) =>
            {
                progress.Message = "Building your personal TrainingDimension";
                Owner = TrainingDimensionTravel.GeneratingOwner;
                TrainingDimensionCourse.Build();
                extensionBuilt = true;
                castleBuilt = true;
                expandedAreasBuilt = TrainingDimensionCourse.AllExpandedAreas;
                courseVersion = TrainingDimensionCourse.Version;
                WorldGen.noTileActions = false;
                WorldGen.gen = false;
                GenerationFinished = true;
            }));
            totalWeight = 1f;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (Owner == Guid.Empty)
                return;
            if (!Main.gameMenu || !TrainingDimensionTravel.Generating)
            {
                Player player = Main.LocalPlayer;
                if (player?.active == true && player.GetModPlayer<TrainingDimensionPlayer>().OwnerId == Owner)
                {
                    LastPlayerPosition = player.position;
                    HasPlayerPosition = true;
                    if (player.Fairy().TryGetOwnedSaria(out _, out Projectile saria))
                    {
                        LastSariaPosition = saria.Center;
                        HasSariaPosition = true;
                    }
                }
            }
            tag["owner"] = Owner.ToString("N");
            tag["courseVersion"] = courseVersion;
            tag["extensionBuilt"] = extensionBuilt;
            tag["castleBuilt"] = castleBuilt;
            tag["expandedAreasBuilt"] = expandedAreasBuilt;
            tag["hasPlayerPosition"] = HasPlayerPosition;
            tag["hasSariaPosition"] = HasSariaPosition;
            tag["playerPosition"] = LastPlayerPosition;
            tag["sariaPosition"] = LastSariaPosition;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            if (!Guid.TryParse(tag.GetString("owner"), out Guid owner) || owner == Guid.Empty)
                return;
            Owner = owner;
            extensionBuilt = tag.GetBool("extensionBuilt");
            castleBuilt = tag.GetBool("castleBuilt");
            expandedAreasBuilt = tag.GetInt("expandedAreasBuilt") & TrainingDimensionCourse.AllExpandedAreas;
            courseVersion = tag.GetInt("courseVersion");
            if (!usingCourseBeaches)
            {
                previousBeachDistance = WorldGen.beachDistance;
                usingCourseBeaches = true;
            }
            WorldGen.beachDistance = 80;
            HasPlayerPosition = tag.GetBool("hasPlayerPosition");
            HasSariaPosition = tag.GetBool("hasSariaPosition");
            LastPlayerPosition = tag.Get<Vector2>("playerPosition");
            LastSariaPosition = tag.Get<Vector2>("sariaPosition");
        }

        public override void ModifyTimeRate(ref double timeRate, ref double tileUpdateRate, ref double eventUpdateRate)
        {
            if (!TrainingDimensionTravel.InTraining)
                return;
            timeRate = 0;
            eventUpdateRate = 0;
        }

        internal static void UpgradeCourse()
        {
            if (Owner == Guid.Empty) return;
            bool restoreCabin = extensionBuilt && courseVersion < 3;
            bool restoreCastle = castleBuilt && courseVersion < 3;
            if (courseVersion < TrainingDimensionCourse.Version || !extensionBuilt || !castleBuilt)
                TrainingDimensionStorage.BackupBeforeCourseUpgrade(Owner, courseVersion);
            ExpandWorldBounds();
            if (!extensionBuilt && TrainingDimensionCourse.ExtensionAreaIsEmpty())
            {
                TrainingDimensionCourse.BuildExtension();
                extensionBuilt = true;
            }
            if (!castleBuilt && TrainingDimensionCourse.CastleAreaIsEmpty())
            {
                TrainingDimensionCourse.BuildCastleWing();
                castleBuilt = true;
                Main.NewText("TrainingDimension: expanded the map and added the complete castle, tunnel bends and new course objectives.", Color.LightPink);
            }
            if (!extensionBuilt || !castleBuilt)
                Main.NewText("TrainingDimension: your builds occupy part of a new course area, so those tiles were preserved. Skip any unavailable objectives.", Color.LightPink);
            if (courseVersion < 3)
            {
                int cabin = restoreCabin ? TrainingDimensionCabinLayout.Data.RestoreLegacy(940, 145) : 0;
                int castle = restoreCastle ? TrainingDimensionCastleLayout.Data.RestoreLegacy(TrainingDimensionCourse.CastleLeft, TrainingDimensionCourse.CastleTop) : 0;
                if (restoreCabin) TrainingDimensionCourse.AddBookcases();
                if (restoreCastle) TrainingDimensionCourse.AddCastleReadingSpots();
                int slopes = TrainingDimensionCourse.RestoreLegacyGroundSlopes();
                TrainingDimensionImportDiagnostics.Restored(courseVersion, cabin, castle, slopes);
                if (cabin + castle + slopes > 0)
                    Main.NewText("TrainingDimension: restored original schematic materials and slope directions while preserving changed tiles and chest contents. The previous save is in its Backups folder.", Color.LightPink);
            }
            if (courseVersion < 4)
            {
                TrainingDimensionCourse.RestoreLegacyPoolConnector();
                expandedAreasBuilt = TrainingDimensionCourse.BuildExpandedCourse(expandedAreasBuilt, true);
                Main.NewText("TrainingDimension: added spacious runs, ledges and a natural oasis. Changed tiles were preserved, and the previous save is in its Backups folder.", Color.LightPink);
                if (expandedAreasBuilt != TrainingDimensionCourse.AllExpandedAreas)
                    Main.NewText("TrainingDimension: an occupied expansion area was kept as you built it. Skip its unavailable objectives.", Color.LightPink);
            }
            if (courseVersion < 5)
            {
                if (castleBuilt && TrainingDimensionCourse.LinkHouseTeleporter() > 0)
                    Main.NewText("TrainingDimension: added a teleporter in the starting house, wired to the castle teleporter. Stand on a pad and flip its switch.", Color.LightPink);
                else
                    Main.NewText("TrainingDimension: the starting house or castle teleporter was changed, so the castle teleporter link was not added.", Color.LightPink);
            }
            courseVersion = TrainingDimensionCourse.Version;
        }

        internal static void ExpandWorldBounds()
        {
            int width = Math.Max(Main.maxTilesX, TrainingDimensionCourse.Width);
            int height = Math.Max(Main.maxTilesY, TrainingDimensionCourse.Height);
            // Terraria allocates its largest tile/map buffers before loading any
            // world. Expand the saved dimensions within those existing buffers,
            // without reallocating TileData or disturbing tile-entity coordinates.
            if (Main.tile.Width < width || Main.tile.Height < height)
                throw new InvalidOperationException("The loaded tile buffer is too small for the expanded training course.");
            if (width != Main.maxTilesX || height != Main.maxTilesY)
            {
                Main.maxTilesX = width;
                Main.maxTilesY = height;
                WorldGen.setWorldSize();
                Main.ActiveWorldFileData?.SetWorldSize(width, height);
                Main.sectionManager = new Terraria.WorldSections(Main.maxSectionsX, Main.maxSectionsY);
                Main.sectionManager.SetAllFramesLoaded();
                Main.refreshMap = true;
            }
            Main.worldSurface = 420;
            Main.rockLayer = 620;
        }

        public override void OnWorldUnload()
        {
            TrainingDimensionSession.End("world-unload");
            ResetWorld();
        }
    }

    public sealed class TrainingDimensionSpawns : GlobalNPC
    {
        public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
        {
            if (TrainingDimensionTravel.InTraining)
            {
                spawnRate = int.MaxValue;
                maxSpawns = 0;
            }
        }
    }
}
