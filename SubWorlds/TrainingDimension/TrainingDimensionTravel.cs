using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.Utilities;

namespace SariaMod.SubWorlds
{
    public sealed class TrainingDimensionTravel : ModSystem
    {
        private enum TravelPhase { SavingHome, Generating, LoadingTraining, Inside, SavingTraining, LoadingHome }

        private sealed class Visit
        {
            internal Guid Owner;
            internal PlayerFileData HomePlayer;
            internal WorldFileData HomeWorld;
            internal Vector2 HomePosition;
            internal bool LinkCable;
            internal SariaArrival Companion;
            internal TravelPhase Phase;
        }

        private readonly struct SariaArrival
        {
            internal readonly bool Present;
            internal readonly int Form;
            internal readonly int Damage;
            internal readonly Vector2 Offset;

            internal SariaArrival(Player player)
            {
                Present = player.Fairy().TryGetOwnedSaria(out Saria saria, out Projectile projectile);
                Form = Present ? saria.Transform : 0;
                Damage = Present ? projectile.originalDamage : 0;
                Offset = Present ? projectile.Center - player.Center : Vector2.Zero;
            }

            internal void Restore(Player player, bool training)
            {
                if (player.Fairy().TryGetOwnedSaria(out Saria existing, out _))
                {
                    if (training) existing.ResetTrainingMovement(ResolveSariaEntrance(player) + new Vector2(0, 18));
                    return;
                }
                if (!Present)
                    return;
                Vector2 center = training ? ResolveSariaEntrance(player)
                    : player.Center + Offset;
                if (!SafeCenter(center))
                    center = player.Center + new Vector2(36f, -28f);
                int slot = Projectile.NewProjectile(player.GetSource_Misc("TrainingDimensionTravel"),
                    center, Vector2.Zero, ModContent.ProjectileType<Saria>(), Damage, 0f, player.whoAmI);
                if (slot < 0 || slot >= Main.maxProjectiles)
                    return;
                Main.projectile[slot].originalDamage = Damage;
                ((Saria)Main.projectile[slot].ModProjectile).Transform = Form;
                if (training) ((Saria)Main.projectile[slot].ModProjectile).ResetTrainingMovement(center + new Vector2(0, 18));
                player.AddBuff(ModContent.BuffType<SariaBuff>(), 18000);
            }
        }

        private static Visit visit;
        private static Task generation;
        private static SariaArrival arrivalCompanion;
        private static int arrivalDelay;
        private static bool arrivalIsTraining;
        private static Vector2 trainingPlayerAnchor = TrainingDimensionCourse.PlayerEntrance;
        internal static Vector2 PlayerAnchor => trainingPlayerAnchor;
        internal static bool Busy => visit != null && visit.Phase != TravelPhase.Inside;
        internal static bool Generating => visit?.Phase == TravelPhase.Generating;
        internal static Guid GeneratingOwner => Generating ? visit.Owner : Guid.Empty;
        internal static bool InTraining => visit != null && TrainingDimensionWorld.Owner == visit.Owner
            && TrainingDimensionStorage.BelongsTo(visit.Owner, Main.ActiveWorldFileData?.Path);

        public override void Load()
        {
            On.Terraria.WorldGen.SaveAndQuitCallBack += SaveAndQuit;
            On.Terraria.WorldGen.playWorldCallBack += LoadWorld;
        }

        public override void Unload()
        {
            On.Terraria.WorldGen.SaveAndQuitCallBack -= SaveAndQuit;
            On.Terraria.WorldGen.playWorldCallBack -= LoadWorld;
            visit = null;
            generation = null;
            arrivalDelay = 0;
        }

        internal static void Toggle(Player player)
        {
            if (Main.netMode != NetmodeID.SinglePlayer || Main.dedServ)
            {
                if (!Main.dedServ)
                    Main.NewText("TrainingDimension travel is available in single-player only.", Color.LightPink);
                return;
            }
            if (Busy || Main.gameMenu || player.dead)
                return;
            RunSafely(() =>
            {
                if (InTraining)
                {
                    TrainingDimensionSession.End("return");
                    visit.Phase = TravelPhase.SavingTraining;
                    TrainingDimensionFade.Begin(() => RunSafely(() => StartSave(LoadHome)));
                    return;
                }
                if (visit != null || Main.ActivePlayerFileData == null || Main.ActiveWorldFileData == null
                    || Main.ServerSideCharacter || Main.ActivePlayerFileData.ServerSideCharacter)
                    throw new InvalidOperationException("This character cannot travel right now.");

                Guid owner = player.GetModPlayer<TrainingDimensionPlayer>().OwnerId;
                Directory.CreateDirectory(Path.GetDirectoryName(TrainingDimensionStorage.WorldPath(owner)));
                Directory.CreateDirectory(Path.GetDirectoryName(TrainingDimensionStorage.PracticePlayerPath(owner)));
                visit = new Visit
                {
                    Owner = owner,
                    HomePlayer = Main.ActivePlayerFileData,
                    HomeWorld = Main.ActiveWorldFileData,
                    HomePosition = player.position,
                    LinkCable = player.Fairy().LinkCable,
                    Companion = new SariaArrival(player),
                    Phase = TravelPhase.SavingHome
                };
                TrainingDimensionFade.Begin(() => RunSafely(() => StartSave(LoadTraining)));
            });
        }

        private static void StartSave(Action next)
        {
            Main.gameMenu = true;
            Main.menuMode = 10;
            TrainingDimensionDiagnostics.State(visit.Phase.ToString());
            WorldGen.SaveAndQuit(() => Main.QueueMainThreadAction(() => RunSafely(next)));
        }

        private static void SaveAndQuit(On.Terraria.WorldGen.orig_SaveAndQuitCallBack orig, object context)
        {
            Visit current = visit;
            if (current == null)
            {
                orig(context);
                return;
            }
            bool quitToMenu = current.Phase == TravelPhase.Inside;
            try
            {
                // SaveWorld uses TryEnter and otherwise silently skips the save.
                // Own the same reentrant lock so an earlier autosave finishes first.
                object saveLock = typeof(WorldFile).GetField("IOLock", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
                    ?? throw new InvalidOperationException("The Terraria world-save lock is unavailable.");
                lock (saveLock)
                    orig(context);
                if (quitToMenu)
                    Main.QueueMainThreadAction(() => RunSafely(RestoreCharacterAtMenu));
            }
            catch (Exception error)
            {
                Main.QueueMainThreadAction(() => Fail(error));
            }
        }

        private static PlayerFileData ReadHomeCharacter()
        {
            PlayerFileData loaded = Player.LoadPlayer(visit.HomePlayer.Path, visit.HomePlayer.IsCloudSave);
            if (loaded?.Player == null || loaded.Player.loadStatus != 0 || loaded.customDataFail != null)
                throw new IOException("The saved departure character could not be read. Its files have been retained.");
            if (loaded.Player.GetModPlayer<TrainingDimensionPlayer>().OwnerId != visit.Owner)
                throw new IOException("The departure character does not match this TrainingDimension.");
            return loaded;
        }

        private static void LoadTraining()
        {
            PlayerFileData copy = ReadHomeCharacter();
            var practice = new PlayerFileData(TrainingDimensionStorage.PracticePlayerPath(visit.Owner), false)
            {
                Player = copy.Player,
                Metadata = FileMetadata.FromCurrentSettings(FileType.Player)
            };
            practice.SetAsActive();
            Main.LocalPlayer.whoAmI = Main.myPlayer;
            Main.LocalPlayer.Fairy().LinkCable = false;

            string path = TrainingDimensionStorage.WorldPath(visit.Owner);
            if (File.Exists(path))
            {
                WorldFileData saved = WorldFile.GetAllMetadata(path, false);
                if (saved == null || !saved.IsValid)
                    throw new IOException("Your existing TrainingDimension could not be read. It will not be regenerated over your builds.");
                saved.SetAsActive();
                BeginLoad(TravelPhase.LoadingTraining);
                return;
            }
            if (File.Exists(Path.ChangeExtension(path, ".twld")) || File.Exists(path + ".bak"))
                throw new IOException("TrainingDimension has existing save or backup data but no world file. Restore that save before creating another course.");

            var world = new WorldFileData(path, false)
            {
                Name = "TrainingDimension",
                CreationTime = DateTime.Now,
                Metadata = FileMetadata.FromCurrentSettings(FileType.World),
                UniqueId = Guid.NewGuid(),
                WorldGeneratorVersion = 1065151889409UL,
                GameMode = visit.HomeWorld.GameMode
            };
            world.SetSeed("7429103");
            world.SetWorldSize(TrainingDimensionCourse.Width, TrainingDimensionCourse.Height);
            world.SetAsActive();
            Main.worldName = world.Name;
            Main.GameMode = world.GameMode;
            Main.maxTilesX = world.WorldSizeX;
            Main.maxTilesY = world.WorldSizeY;
            WorldGen.setWorldSize();
            WorldGen.drunkWorldGen = false;
            WorldGen.notTheBees = false;
            WorldGen.getGoodWorldGen = false;
            WorldGen.tenthAnniversaryWorldGen = false;
            WorldGen.dontStarveWorldGen = false;
            visit.Phase = TravelPhase.Generating;
            TrainingDimensionDiagnostics.State("Generating first personal course");
            generation = WorldGen.CreateNewWorld();
            Task pending = generation;
            Visit current = visit;
            _ = QueueAfterCompletion(pending, error =>
            {
                if (visit != current || generation != pending)
                    return;
                generation = null;
                TrainingDimensionDiagnostics.State("Generation finished; continuing destination load");
                RunSafely(() =>
                {
                    if (error != null)
                        throw new IOException("TrainingDimension generation failed.", error);
                    CompleteGeneration();
                });
            });
        }

        internal static async Task QueueAfterCompletion(Task operation, Action<Exception> completed)
        {
            Exception failure = null;
            try { await operation.ConfigureAwait(false); }
            catch (Exception error) { failure = error; }
            Main.QueueMainThreadAction(() => completed(failure));
        }

        private static void CompleteGeneration()
        {
            string path = TrainingDimensionStorage.WorldPath(visit.Owner);
            if (!TrainingDimensionWorld.GenerationFinished || !File.Exists(path)
                || !File.Exists(Path.ChangeExtension(path, ".twld"))
                || WorldFile.GetAllMetadata(path, false)?.IsValid != true)
                throw new IOException("TrainingDimension generation did not produce a complete save.");
            BeginLoad(TravelPhase.LoadingTraining);
        }

        private static void LoadHome()
        {
            ReadHomeCharacter().SetAsActive();
            Main.LocalPlayer.whoAmI = Main.myPlayer;
            visit.HomeWorld.SetAsActive();
            BeginLoad(TravelPhase.LoadingHome);
        }

        private static void BeginLoad(TravelPhase phase)
        {
            visit.Phase = phase;
            Main.gameMenu = true;
            Main.menuMode = 10;
            TrainingDimensionDiagnostics.State(phase.ToString());
            WorldGen.playWorld();
        }

        private static void LoadWorld(On.Terraria.WorldGen.orig_playWorldCallBack orig, object context)
        {
            if (visit == null)
            {
                orig(context);
                return;
            }
            try
            {
                orig(context);
                if (WorldGen.loadFailed || !WorldGen.loadSuccess)
                    throw new IOException("Terraria could not load the destination world. Your save files have been retained.");
            }
            catch (Exception error)
            {
                Main.QueueMainThreadAction(() => Fail(error));
            }
        }

        internal static void Arrive(Player player)
        {
            if (visit == null)
                return;
            RunSafely(() =>
            {
                bool training = visit.Phase == TravelPhase.LoadingTraining;
                if (training && (!InTraining || player.GetModPlayer<TrainingDimensionPlayer>().OwnerId != visit.Owner))
                    throw new IOException("The TrainingDimension save does not belong to this character.");
                if (!training && visit.Phase != TravelPhase.LoadingHome)
                    return;
                Vector2 desired = training
                    ? ResolvePlayerEntrance(player)
                    : visit.HomePosition;
                if (SafePlayerPosition(player, desired))
                    player.position = desired;
                if (training) trainingPlayerAnchor = desired;
                player.velocity = Vector2.Zero;
                player.fallStart = (int)(player.position.Y / 16f);
                player.Fairy().LinkCable = !training && visit.LinkCable;
                arrivalCompanion = visit.Companion;
                arrivalIsTraining = training;
                arrivalDelay = 3;
                if (training)
                {
                    visit.Phase = TravelPhase.Inside;
                    TrainingDimensionWorld.UpgradeCourse();
                    TrainingDimensionSession.ResetVisit();
                    Main.NewText("TrainingDimension: choose an AI and a section in Saria Training, then Observe or Demonstrate.", Color.LightPink);
                }
                else
                {
                    visit = null;
                    Main.NewText("Returned from TrainingDimension. Your course changes are saved.", Color.LightPink);
                }
                TrainingDimensionDiagnostics.State(training ? "Entered personal course" : "Returned home");
            });
        }

        public override void PostUpdatePlayers()
        {
            if (!Main.gameMenu && arrivalDelay > 0 && --arrivalDelay == 0)
            {
                RunSafely(() =>
                {
                    arrivalCompanion.Restore(Main.LocalPlayer, arrivalIsTraining);
                    TrainingDimensionFade.Reveal();
                });
            }
        }

        public override void PreSaveAndQuit()
        {
            if (InTraining)
                TrainingDimensionSession.End("save-and-quit");
        }

        private static void RestoreCharacterAtMenu()
        {
            if (visit == null)
                return;
            ReadHomeCharacter().SetAsActive();
            visit.HomeWorld.SetAsActive();
            visit = null;
            Main.gameMenu = true;
            Main.menuMode = 0;
            TrainingDimensionFade.Clear();
        }

        internal static bool SafePlayerPosition(Player player, Vector2 position) =>
            float.IsFinite(position.X) && float.IsFinite(position.Y)
            && position.X > 32f && position.Y > 32f
            && position.X + player.width < Main.maxTilesX * 16f - 32f
            && position.Y + player.height < Main.maxTilesY * 16f - 32f
            && !Collision.SolidCollision(position, player.width, player.height);

        internal static Vector2 ResolvePlayerEntrance(Player player)
        {
            Vector2 entrance = TrainingDimensionCourse.PlayerEntrance;
            for (int rise = 0; rise <= 12; rise++)
            for (int distance = 0; distance <= 10; distance++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector2 candidate = entrance + new Vector2(distance * sign * 16, -rise * 16);
                if (SafePlayerPosition(player, candidate)
                    && Collision.SolidCollision(candidate + new Vector2(0, player.height), player.width, 8, true))
                    return candidate;
            }
            throw new IOException("The entrance is completely obstructed. Your world and builds have been retained.");
        }

        private static Vector2 ResolveSariaEntrance(Player player)
        {
            Vector2 entrance = TrainingDimensionCourse.Point(264, 228) - new Vector2(0, 18);
            if (SafeCenter(entrance)) return entrance;
            Vector2 nearby = player.Center + new Vector2(36f, -28f);
            for (int rise = 0; rise <= 8; rise++)
            for (int distance = 0; distance <= 6; distance++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector2 candidate = nearby + new Vector2(distance * sign * 16, -rise * 16);
                if (SafeCenter(candidate)) return candidate;
            }
            throw new IOException("Saria's entrance is obstructed. Your world and builds have been retained.");
        }

        private static bool SafeCenter(Vector2 center) =>
            float.IsFinite(center.X) && float.IsFinite(center.Y)
            && center.X > 64f && center.Y > 64f
            && center.X < Main.maxTilesX * 16f - 64f && center.Y < Main.maxTilesY * 16f - 64f
            && !Collision.SolidCollision(center + new Vector2(-11f, -2f), 22, 40);

        private static void RunSafely(Action action)
        {
            try { action(); }
            catch (Exception error) { Fail(error); }
        }

        private static void Fail(Exception error)
        {
            TrainingDimensionDiagnostics.Failure(error);
            Main.gameMenu = true;
            Main.menuMode = 0;
            WorldGen.gen = false;
            WorldGen.generatingWorld = false;
            WorldGen.noTileActions = false;
            WorldGen.noMapUpdate = false;
            if (visit != null)
            {
                visit.HomePlayer.SetAsActive();
                visit.HomeWorld.SetAsActive();
            }
            visit = null;
            generation = null;
            arrivalDelay = 0;
            TrainingDimensionFade.Clear();
            Utils.ShowFancyErrorMessage("TrainingDimension travel stopped.\n" + error.Message, 0);
        }
    }
}
