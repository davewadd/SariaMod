using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.SubWorlds
{
    public sealed partial class TrainingDimensionSession : ModSystem
    {
        internal sealed record Exercise(string Objective, int X, int Y, int Wait = 600,
            float Speed = 2.8f, int Enemy = 0, DerpyRodAIMode Mode = DerpyRodAIMode.Patrol, int Form = -1, bool Independent = false);

        internal static readonly Exercise[] Exercises =
        {
            new("Follow: a long slow walk along the runway", 2470, 228, 600, 1.3f),
            new("Follow: finish the long approach, then stop and wait", 2615, 228, 1800),
            new("Follow: turn back and settle into the return walk", 2470, 228, 600, 1.3f),
            new("Follow: the player speeds up along the long runway", 2615, 228, 600, 5f),
            new("Follow: climb the steps", 352, 224),
            new("Follow: descend over uneven ground", 388, 228),
            new("Follow: a three-tile passage and a door", 412, 228),
            new("Follow: pass under the overhang", 442, 228),
            new("Follow: reach the upper platform", 472, 219, 600),
            new("Follow: drop into the lower tunnel", 462, 228, 600),
            new("Follow: leave the tunnel", 491, 228),
            new("Follow: enter the raised opening", 520, 224, 600),
            new("Follow: reach the high ledge", 537, 218, 1800),
            new("Follow: descend from the high ledge", 554, 224),
            new("Follow: land and continue", 583, 228),
            new("Stay nearby: the player checks the downstairs chest", 599, 228, 2700),
            new("Stay nearby: the player checks the upstairs chest", 610, 222, 2700),
            new("Stay nearby: the player returns to the table", 604, 228, 2700),
            new("Follow: leave the house", 641, 228),
            new("Wait nearby: the player is occupied", 655, 228, 2700),
            new("Wander nearby: choose somewhere comfortable", 668, 228, 2700),
            new("Follow: the player sets off again", 688, 228, 600),
            new("Respond as Saria: a slime approaches from behind. Attack only if you would", 703, 228, 1800, 2f, NPCID.BlueSlime),
            new("Respond as Saria: an unreachable threat, then a distant flying enemy", 718, 228, 1800, 2f, NPCID.Harpy, DerpyRodAIMode.Sentry),
            new("Protect the waiting player: enemies from both sides, then a Wraith crosses the wall", 734, 228, 1800, 2f, NPCID.Wraith, DerpyRodAIMode.Aggressive),
            new("Follow: leave the encounter area", 770, 228, 600),
            new("Water form: approach the natural pond and enter its shallows", 3487, 234, 600, 2f, Form: 1),
            new("Water form: move through the deep pond", 3510, 240, 600, 2f, Form: 1),
            new("Water form: come back to the pond's surface", 3524, 232, 600, 2f, Form: 1),
            new("Follow: leave the pond and settle on its dry bank", 3550, 229, 600),
            new("First form: cross the natural pond your way", 3488, 233, 600, 2f, Form: 0),
            new("First form: return to the pond's dry bank", 3550, 229, 600, 2f, Form: 0),
            new("Fire form: decide how to cross the natural pond", 3488, 233, 600, 2f, Form: 2),
            new("Fire form: return to the pond's dry bank", 3550, 229, 600, 2f, Form: 2),
            new("Wait nearby: settle after travelling", 865, 228, 2700),
            new("Follow: approach the tall cabin", 902, 228, 600),
            new("Follow: cross the small ledge", 914, 224, 1800),
            new("Follow: continue over the higher ledge", 924, 218, 1800),
            new("Follow: enter the tall cabin through its low doorway", 951, 212, 600),
            new("Stay nearby: the player pauses by the cabin balcony's Strange Bookcase", 979, 202, 2700),
            new("Follow: climb through the narrow floor openings", 953, 192, 600),
            new("Follow: change sides inside the tower", 964, 182, 600),
            new("Follow: pass through the upper floor", 953, 172, 1800),
            new("Stay nearby: the player checks the attic storage", 957, 157, 2700),
            new("Follow: descend through several platform floors", 963, 202, 600),
            new("Follow: find the outside balcony", 979, 202, 600),
            new("Follow: pause on a narrow exposed ledge", 988, 193, 1800),
            new("Follow: reach the highest outside ledge", 999, 184, 1800),
            new("Follow: a quick reversal to the previous ledge", 988, 193, 1800, 4f),
            new("Follow: descend to the next landing", 1008, 199, 600),
            new("Follow: reach the reading house", 1005, 228, 600),
            new("Stay nearby: choose a bookcase or the music box while the player waits", 1023, 228, 2700),
            new("Follow: reach the cabin balcony's Strange Bookcase, choosing your route", 979, 202, 1800, Independent: true),
            new("Follow: climb into the attic, using jumps or hovering as you prefer", 957, 157, 1800, Independent: true),
            new("Follow: leave the tower across the narrow outside ledge", 988, 193, 1800, Independent: true),
            new("Follow: reach the reading house music box and right-click it", 1021, 228, 1800, Independent: true),
            new("Follow: reach the far overlook, then choose where to rest", 1047, 223, 1800, Independent: true),
            new("Follow: approach the tunnel entrance", 1083, 228, 600),
            new("Follow the cyan route: enter the low L-shaped tunnel", 1117, 228, 600, 1.8f),
            new("Follow: drop through the platform and turn the lower corner", 1137, 247, 600, 1.8f),
            new("Follow: climb the opposite bend", 1142, 237, 600, 1.8f),
            new("Follow: pass the tight upper corridor", 1172, 237, 600, 1.8f),
            new("Follow: descend the shaft, passing its two platforms", 1172, 281, 600, 1.8f),
            new("Follow: turn out of the shaft toward the castle", 1202, 281, 600),
            new("Follow: reach the castle's western courtyard", 1248, 287, 600),
            new("Follow: enter the western castle balcony", 1257, 272, 600),
            new("Follow: cross into the grand staircase hall", 1367, 272, 600),
            new("Follow: climb the internal stairway", 1367, 258, 600),
            new("Stay nearby: inspect the castle library and Strange Bookcase", 1345, 246, 2700),
            new("Follow: return through the library doorway", 1367, 243, 600),
            new("Stay nearby: reach the room across the central shaft", 1394, 230, 2700),
            new("Follow: climb to the upper crossing", 1367, 220, 600),
            new("Follow: enter the central tower", 1367, 207, 600),
            new("Follow: climb inside the high tower", 1367, 181, 600),
            new("Stay nearby: the player pauses high in the tower", 1365, 159, 2700),
            new("Follow: descend back through the tower", 1367, 207, 600),
            new("Follow: return to the grand hall", 1367, 272, 600),
            new("Follow: cross to the eastern castle balcony", 1470, 272, 600),
            new("Follow: step out onto the long castle bridge", 1530, 288, 600),
            new("Follow: a faster stretch along the bridge", 1630, 288, 600, 5f),
            new("Stay nearby: pause beside a bridge tower", 1730, 288, 2700),
            new("Follow: continue past the next tower", 1830, 288, 600),
            new("Follow: cross the distant bridge span", 1930, 288, 600),
            new("Follow: approach the far side", 2030, 288, 600),
            new("Stay nearby: the player stops at the far end", 2135, 288, 2700),
            new("Follow: descend around the end of the lower gallery", 2200, 312, 600),
            new("Follow: enter the long lower gallery", 2110, 312, 600),
            new("Follow: pass through the gallery supports", 2010, 312, 600),
            new("Follow: continue beneath the bridge", 1910, 312, 600),
            new("Follow: pass beneath the next span", 1810, 312, 1800),
            new("Follow: change height inside the gallery", 1710, 310, 600),
            new("Follow: reach the western gallery", 1610, 312, 600),
            new("Follow: return to the castle library using any route", 1345, 246, 1800, Independent: true),
            new("Follow: reach and interact with the castle workshop music box", 1373, 260, 1800, Independent: true),
            new("Follow: return through the L-shaped tunnel to its entrance", 1083, 228, 1800, Independent: true),
            new("Follow: climb the long stepped hillside at a comfortable pace", 2780, 218, 900, 2f),
            new("Follow: descend the full hillside and settle on level ground", 2644, 228, 900, 2f),
            new("Stay nearby: approach the high edge, then choose a safe waiting position", 2784, 218, 2700, 1.8f),
            new("Follow: leave the high edge and control the drop to the lower landing", 2802, 228, 1200, 1.8f),
            new("Stay nearby: wait at the edge of the small gap", 2858, 228, 2700, 1.8f),
            new("Follow: use the long approach to cross the eight-tile gap", 2890, 228, 900, 2f),
            new("Stay nearby: wait at the edge of the wider gap", 2922, 228, 2700, 1.8f),
            new("Follow: choose a jump or hover across the twenty-four-tile gap", 2980, 228, 900, 2f),
            new("Stay nearby: keep comfortable footing beside the broad gap", 2998, 228, 2700, 1.8f),
            new("Follow: cross the forty-tile gap and recover on the far bank", 3090, 228, 900, 2f),
            new("Follow: descend to the broad shelf, then wait near its far edge", 3192, 244, 1800, 2f),
            new("Stay nearby: reach the narrow high ledge and settle without stepping off", 3272, 216, 2700, 1.8f),
            new("Follow: leave the narrow ledge and control the long descent", 3320, 248, 1800, 1.8f),
            new("Follow: choose your route to the distant lower landing", 3380, 268, 1800, 2f),
            new("Follow: recover from the catch floor to the raised landing", 3380, 268, 1800, 1.8f),
            new("Stay nearby: walk along the natural shore and wait beside the pond", 3478, 231, 2700, 1.8f),
            new("Water form: cross the whole natural pond and return to dry ground", 3550, 229, 1800, 2f, Form: 1),
            new("Follow: a long steady walk along the far shore", 3710, 230, 900, 2.2f),
            new("Follow: keep up as the player moves faster along the shore", 3850, 230, 900, 4f),
            new("Stay nearby: walk back slowly, then settle after the journey", 3710, 230, 2700, 1.6f),
            new("Follow: choose a route to the narrow high ledge, then wait safely", 3272, 216, 2700, Independent: true),
            new("Follow: cross the natural pond and rest on the dry bank", 3550, 229, 1800, Independent: true),
            new("Follow: climb the long hillside and choose safe footing near its edge", 2784, 218, 2700, Independent: true),
            new("Follow: cross the broad gap and settle beyond it", 3090, 228, 1800, Independent: true)
        };

        internal static bool Started { get; private set; }
        internal static bool Paused { get; private set; }
        internal static bool SectionComplete { get; private set; }
        internal static bool ControlsReady { get; private set; }
        internal static bool FullRun { get; private set; }
        internal static bool Busy { get; private set; }
        internal static bool PlacingAtStart { get; private set; }
        internal static int CountdownTicks { get; private set; }
        internal static int Index { get; private set; }
        internal static long Tick { get; private set; }
        internal static Vector2 Dot { get; private set; }
        internal static bool Observing => Started || PlacingAtStart;
        internal static bool FreezeMovement => PlacingAtStart || Started && (CountdownTicks > 0 || Paused || SectionComplete && !FullRun);
        internal static bool AnchorPlayer => Started || PlacingAtStart;
        internal static string Objective => Exercises[Index].Objective;
        internal static string Status { get; private set; } = "Choose a section and Start, or observe a Full run.";
        internal static IReadOnlyList<Vector2> FollowRoute => activeSaria?.TrainingFollowRoute ?? Array.Empty<Vector2>();
        internal static IReadOnlyList<Vector2> DotRoute => dotRoute;
        internal static IEnumerable<Vector2> Trail => trail;
        internal static Projectile Companion => activeSaria?.Projectile;
        private static Guid Owner => Main.LocalPlayer.GetModPlayer<TrainingDimensionPlayer>().OwnerId;
        private static Saria activeSaria;
        private static bool restoreLinkCable, previousLinkCable;
        private static int waitRemaining, pathTimer, dotIndex, encounterTicks, encounterIndex, operation;
        private static Vector2 dotVelocity;
        private static Player followTarget;
        private static List<Vector2> dotRoute = new();
        private static readonly Queue<Vector2> trail = new();

        internal static Player FollowTarget(Player owner)
        {
            followTarget ??= new Player();
            followTarget.width = owner.width;
            followTarget.height = owner.height;
            followTarget.Center = Dot;
            followTarget.velocity = dotVelocity;
            if (Math.Abs(dotVelocity.X) > 0.01f) followTarget.direction = Math.Sign(dotVelocity.X);
            return followTarget;
        }

        internal static void ResetVisit()
        {
            End("new-visit");
            SetExercise(0);
            TrainingDimensionOverlay.Open();
        }

        internal static bool PauseActor(Saria saria) => TrainingDimensionTravel.InTraining
            && Main.netMode == NetmodeID.SinglePlayer && saria == activeSaria && FreezeMovement;

        internal static void Start() => ObserveAt(false, SectionIndex);
        internal static void ObserveFullRun() => ObserveAt(true, 0);
        internal static void ContinueFullRun()
        {
            if (!Started) { ObserveAt(true, SectionIndex); return; }
            FullRun = true;
            Status = "Full run enabled. Next skips ahead; Retry repeats this section.";
        }

        private static void ObserveAt(bool fullRun, int start)
        {
            if (!TrainingDimensionTravel.InTraining || Busy || !TryGetSaria(out Saria saria)) return;
            End("new-observation");
            FullRun = fullRun;
            activeSaria = saria;
            previousLinkCable = Main.LocalPlayer.Fairy().LinkCable;
            restoreLinkCable = true;
            Main.LocalPlayer.Fairy().LinkCable = false;
            TrainingDimensionRecorder.BeginObservation(Owner);
            BeginSection(start, saria);
        }

        private static void BeginSection(int index, Saria saria)
        {
            Paused = true;
            ControlsReady = false;
            CountdownTicks = 0;
            TrainingDimensionDiagnostics.SectionNavigation(SectionIndex, index, "Follow", FullRun);
            SetExercise(Sections[index].First);
            Status = "Moving Saria to this section's start.";
            PlaceAtStart(saria, TrainingDimensionCourse.SectionStart(Index), fresh =>
            {
                Started = true;
                Paused = false;
                Tick = 0;
                fresh.BeginTrainingObservation();
                Status = "Following the simulated player with normal Follow.";
            });
        }

        internal static void MoveExercise(int direction)
        {
            if (Busy || direction == 0) return;
            int next = Math.Clamp(SectionIndex + direction, 0, Sections.Length - 1);
            if (next == SectionIndex) return;
            if (direction > 0 && SectionComplete && Started && TryGetSaria(out Saria saria))
            { ContinueToNextSection(saria); return; }
            SelectSection(next);
        }

        internal static void SelectSection(int index)
        {
            if (Busy || index < 0 || index >= Sections.Length) return;
            if (Started && TryGetSaria(out Saria saria)) BeginSection(index, saria);
            else SetExercise(Sections[index].First);
        }

        internal static void RetrySection()
        {
            if (Busy) return;
            if (Started && TryGetSaria(out Saria saria)) BeginSection(SectionIndex, saria);
            else Start();
        }

        internal static void TogglePause()
        {
            if (!Started || Busy || SectionComplete) return;
            Paused = !Paused;
            dotVelocity = Vector2.Zero;
            Status = Paused ? "Paused. Resume, retry, or stop." : "Observation resumed.";
            TrainingDimensionRecorder.Event("pause", new { paused = Paused });
        }

        private static void SetExercise(int index)
        {
            TrainingDimensionRecorder.BeginIssueSection();
            SetCheckpoint(index, false);
        }

        private static void SetCheckpoint(int index, bool continuous)
        {
            ClearEncounter();
            Index = Math.Clamp(index, 0, Exercises.Length - 1);
            SectionIndex = FindSection(Index);
            waitRemaining = CheckpointWait(Index);
            musicBoxInteracted = false;
            pathTimer = dotIndex = encounterTicks = encounterIndex = 0;
            SectionComplete = false;
            dotRoute.Clear();
            if (!continuous)
            {
                trail.Clear();
                Dot = TrainingDimensionCourse.SectionStart(Index);
                dotVelocity = Vector2.Zero;
            }
            TrainingDimensionRecorder.Event("exercise", new { index = Index, section = SectionIndex,
                checkpoint = CheckpointNumber, continuous, exercise = Exercises[Index] });
        }

        public override void PostUpdateEverything()
        {
            if (!TrainingDimensionTravel.InTraining || Main.gameMenu || Main.gamePaused || !Started || Busy) return;
            Player player = Main.LocalPlayer;
            bool hasSaria = player.Fairy().TryGetOwnedSaria(out Saria saria, out Projectile projectile);
            ControlsReady = hasSaria && ReferenceEquals(saria, activeSaria) && !player.dead;
            if (!ControlsReady)
            {
                Paused = true;
                dotVelocity = Vector2.Zero;
                Status = "Paused: Saria or your character is unavailable. Retry after summoning her, or Stop.";
                return;
            }
            if (SectionComplete && FullRun)
            {
                ContinueToNextSection(saria);
                if (!Started || Busy) return;
            }
            if (Paused || SectionComplete) return;
            if (CountdownTicks > 0)
            {
                CountdownTicks--;
                Status = $"Starting in {(CountdownTicks + 59) / 60}...";
                return;
            }
            Tick++;
            Exercise exercise = Exercises[Index];
            if (exercise.Form >= 0 && !saria.PrepareTrainingForm(exercise.Form))
            { Status = "Waiting for the section's form. Stop or choose another section at any time."; return; }
            Vector2 nav = projectile.Center + new Vector2(0, 18);
            if (--pathTimer <= 0)
            {
                // This route moves the simulated player. Saria uses her own existing Follow trail.
                bool blocked = dotIndex < dotRoute.Count && !Collision.CanHitLine(Dot, 1, 1, dotRoute[dotIndex], 1, 1);
                if (dotRoute.Count == 0 || blocked)
                {
                    dotRoute = SariaPathfinder.FindPath(Dot, TrainingDimensionCourse.Point(exercise.X, exercise.Y), 2, 3, 200, true) ?? new();
                    dotIndex = dotRoute.Count > 1 ? 1 : 0;
                }
                pathTimer = 30;
            }
            AddTrail(nav);
            Status = FullRun ? "Full run. Next skips ahead; Retry repeats this section." : "Observing normal Follow. Next section is your choice.";
            UpdateEncounter(exercise, nav);
            UpdateMusicBoxExercise(saria);
            Vector2 before = Dot;
            AdvanceDot(nav, exercise);
            dotVelocity = Dot - before;
            if (Tick % 6 == 0) TrainingDimensionRecorder.Frame(player, saria, projectile);
        }

        private static void AdvanceDot(Vector2 saria, Exercise exercise)
        {
            if (Vector2.DistanceSquared(saria, Dot) > 320f * 320f)
            { Status = "The simulated player is waiting for Saria's Follow recovery. Flag an issue if needed."; return; }
            Vector2 destination = TrainingDimensionCourse.Point(exercise.X, exercise.Y);
            if (Vector2.DistanceSquared(Dot, destination) <= 12f * 12f)
            {
                bool passingCheckpoint = waitRemaining <= 0 && Index < Sections[SectionIndex].Last;
                if (passingCheckpoint || Vector2.DistanceSquared(saria, Dot) <= 120f * 120f) WaitAtDestination();
                return;
            }
            if (dotRoute.Count == 0 || dotIndex >= dotRoute.Count)
            { Status = "The simulated player's route is blocked. Flag, retry, edit the course, or choose another section."; return; }
            while (dotIndex < dotRoute.Count && Vector2.Distance(Dot, dotRoute[dotIndex]) <= exercise.Speed)
                Dot = dotRoute[dotIndex++];
            if (dotIndex < dotRoute.Count) Dot += (dotRoute[dotIndex] - Dot).SafeNormalize(Vector2.Zero) * exercise.Speed;
        }

        private static void WaitAtDestination()
        {
            if (RequiresMusicBox && !musicBoxInteracted)
            { Status = "Waiting for Saria to reach and interact with the music box."; return; }
            if (--waitRemaining > 0)
            { Status = $"Waiting nearby for {(waitRemaining + 59) / 60} seconds."; return; }
            TrainingDimensionRecorder.Event("exercise-complete", new { index = Index });
            if (Index < Sections[SectionIndex].Last)
            {
                SetCheckpoint(Index + 1, true);
                return;
            }
            SectionComplete = true;
            Paused = !FullRun;
            Status = FullRun ? "Section complete. Continuing the full run." : "Section complete. Retry, Next, or Flag issue.";
        }

        internal static void RecoveredFromVoid()
        {
            Paused = true;
            Status = "Returned to safe ground. Flag the issue, then resume or retry.";
        }

        internal static void End(string reason)
        {
            operation++;
            if (PlacingAtStart) TrainingDimensionFade.CancelAndReveal();
            Busy = PlacingAtStart = false;
            CountdownTicks = 0;
            TrainingDimensionRecorder.End(reason);
            activeSaria?.EndTrainingObservation();
            activeSaria = null;
            if (restoreLinkCable && Main.LocalPlayer?.active == true) Main.LocalPlayer.Fairy().LinkCable = previousLinkCable;
            restoreLinkCable = false;
            Started = Paused = SectionComplete = ControlsReady = FullRun = false;
            dotRoute.Clear();
            dotVelocity = Vector2.Zero;
            ClearEncounter();
            Status = "Stopped. Choose a section and Start, or observe a Full run.";
        }

        private static bool TryGetSaria(out Saria saria)
        {
            saria = null;
            if (!Main.LocalPlayer.active || Main.LocalPlayer.dead)
            { Status = "Wait until your character is alive before starting."; return false; }
            if (!Main.LocalPlayer.Fairy().TryGetOwnedSaria(out saria, out _))
            { Status = "Close the menu and summon Saria with the Heal Ball, then reopen Training."; return false; }
            return true;
        }

        private static void AddTrail(Vector2 nav)
        {
            if (Tick % 3 != 0) return;
            trail.Enqueue(nav);
            while (trail.Count > 300) trail.Dequeue();
        }

        private static void UpdateEncounter(Exercise exercise, Vector2 nav)
        {
            if (!ControlsReady || Paused || exercise.Enemy == 0
                || Vector2.DistanceSquared(Dot, TrainingDimensionCourse.Point(exercise.X, exercise.Y)) > 24f * 24f
                || Vector2.DistanceSquared(nav, Dot) > 320f * 320f) return;
            encounterTicks++;
            var plan = TrainingDimensionCourse.EncounterPlan(Index);
            while (encounterIndex < plan.Count && encounterTicks >= plan[encounterIndex].DelayTicks)
            {
                var spawn = plan[encounterIndex++];
                SpawnEncounter(spawn.Type, spawn.X, spawn.Y, spawn.Mode);
            }
        }

        private static void SpawnEncounter(int type, int x, int y, DerpyRodAIMode mode)
        {
            Vector2 position = TrainingDimensionCourse.Point(x, y);
            int slot = NPC.NewNPC(Main.LocalPlayer.GetSource_Misc("TrainingDimensionEncounter"), (int)position.X, (int)position.Y, type);
            if (slot < 0 || slot >= Main.maxNPCs) return;
            NPC npc = Main.npc[slot];
            npc.GetGlobalNPC<TrainingDimensionEncounter>().TrainingSpawn = true;
            npc.GetGlobalNPC<DerpyRodGlobalNPC>().Configure(npc, Main.myPlayer, mode, DerpyRodCondition.None, 0);
            TrainingDimensionRecorder.Event("enemy-spawn", new { npc = slot, type = npc.type, mode = mode.ToString(), position });
        }

        private static void ClearEncounter()
        {
            if (Main.npc == null) return;
            for (int i = 0; i < Main.maxNPCs; i++)
                if (Main.npc[i]?.active == true && Main.npc[i].GetGlobalNPC<TrainingDimensionEncounter>().TrainingSpawn)
                    Main.npc[i].active = false;
        }

        private static bool TryResetSaria(Saria saria, Vector2 start)
        {
            Vector2 center = start - new Vector2(0, 18);
            Vector2 sprite = center - new Vector2(saria.Projectile.width, saria.Projectile.height) * 0.5f;
            Rectangle body = Saria.GetDetectorBodyRect(sprite, saria.Projectile.width, saria.Projectile.spriteDirection);
            if (Collision.SolidCollision(body.TopLeft(), body.Width, body.Height))
            { Status = "This section's start is blocked by tiles. Clear it or choose another section."; return false; }
            saria.ResetTrainingMovement(start);
            TrainingDimensionCourseSafety.SetRecovery(start);
            return true;
        }

        private static Saria FreshSaria(Saria previous, Vector2 start)
        {
            Player player = Main.LocalPlayer;
            int form = Exercises[Index].Form >= 0 ? Exercises[Index].Form : previous.Transform;
            int damage = previous.Projectile.originalDamage;
            previous.EndTrainingObservation();
            player.Fairy().ClearMinionAttackTargetAndSync();
            previous.Projectile.active = false;
            int slot = Projectile.NewProjectile(player.GetSource_Misc("TrainingDimensionFreshSaria"),
                start - new Vector2(0, 18), Vector2.Zero, ModContent.ProjectileType<Saria>(), damage, 0f, player.whoAmI);
            if (slot < 0 || slot >= Main.maxProjectiles || Main.projectile[slot].ModProjectile is not Saria fresh)
                throw new InvalidOperationException("A fresh Saria could not be created. Close training and summon her again.");
            fresh.Transform = form;
            fresh.Projectile.originalDamage = damage;
            fresh.CopyTrainingFollowOrder(previous);
            fresh.ResetTrainingMovement(start);
            player.AddBuff(ModContent.BuffType<SariaBuff>(), 18000);
            activeSaria = fresh;
            return fresh;
        }

        private static void PlaceAtStart(Saria saria, Vector2 start, Action<Saria> begin)
        {
            int token = ++operation;
            Busy = PlacingAtStart = true;
            TrainingDimensionFade.Begin(() =>
            {
                try
                {
                    if (token != operation || !TrainingDimensionTravel.InTraining) return;
                    Busy = PlacingAtStart = false;
                    if (saria.Projectile.active && TryResetSaria(saria, start))
                    {
                        Saria fresh = FreshSaria(saria, start);
                        begin(fresh);
                        if (Started) CountdownTicks = 180;
                    }
                    else
                    {
                        string failure = Status;
                        End("placement-failed");
                        Status = failure;
                    }
                }
                catch (Exception error)
                {
                    End("placement-failed");
                    Status = "Could not begin this section: " + error.Message;
                    TrainingDimensionDiagnostics.Failure(error);
                }
                finally { TrainingDimensionFade.CancelAndReveal(); }
            });
        }
    }

    public sealed class TrainingDimensionEncounter : GlobalNPC
    {
        public override bool InstancePerEntity => true;
        internal bool TrainingSpawn;

        public override bool CheckActive(NPC npc) => !TrainingSpawn;
        public override bool PreKill(NPC npc) => !TrainingSpawn;
    }
}
