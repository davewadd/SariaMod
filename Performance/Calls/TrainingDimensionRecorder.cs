using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.SubWorlds;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    internal static class TrainingDimensionRecorder
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            IncludeFields = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        private sealed record Entry(string Line = null, bool SectionStart = false, string SaveDirectory = null,
            TaskCompletionSource<string> Completion = null);
        private static Channel<Entry> output;
        private static int dropped;
        private static int lastTileHash;
        internal static string LastPath { get; private set; }
        internal static string Error { get; private set; }
        internal static Task Completion { get; private set; } = Task.CompletedTask;

        internal static void Interaction(Projectile saria, int x, int y, int tileType)
        {
            if (!TrainingDimensionTravel.InTraining || !TrainingDimensionSession.Started
                || TrainingDimensionSession.Paused || TrainingDimensionSession.CountdownTicks > 0) return;
            if (tileType == Terraria.ID.TileID.MusicBoxes)
                TrainingDimensionSession.AcceptMusicBoxInteraction(saria, x, y);
            Event("tile-interaction", new { tick = TrainingDimensionSession.Tick, section = TrainingDimensionSession.SectionIndex,
                checkpoint = TrainingDimensionSession.CheckpointNumber, x, y, tileType });
        }

        internal static void BeginObservation(Guid owner) => Start(owner);

        internal static string DirectoryFor(Guid owner) => Path.Combine(PerformanceRecordingPaths.GetLogDirectory(Main.SavePath), "TrainingDimension", owner.ToString("N"));

        private static FileStream CreateRecording(string directory, string prefix)
        {
            Directory.CreateDirectory(directory);
            for (int number = 1; ; number++)
            {
                string path = Path.Combine(directory, $"{prefix}-{number:000}.jsonl");
                if (File.Exists(path)) continue;
                try { return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, true); }
                catch (IOException) when (File.Exists(path)) { }
            }
        }

        private static void Start(Guid owner)
        {
            End("restarted");
            LastPath = null;
            Error = null;
            dropped = 0;
            lastTileHash = 0;
            try
            {
                var channel = Channel.CreateBounded<Entry>(new BoundedChannelOptions(256)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.Wait
                });
                output = channel;
                Completion = Task.Run(async () =>
                {
                    StreamWriter writer = null;
                    string path = null;
                    try
                    {
                        string header = null;
                        await foreach (Entry entry in channel.Reader.ReadAllAsync())
                        {
                            if (entry.SectionStart)
                            {
                                writer?.Dispose();
                                writer = null;
                                if (path != null) File.Delete(path);
                                var stream = CreateRecording(Path.Combine(DirectoryFor(owner), "PendingObservations"), "run");
                                path = stream.Name;
                                writer = new StreamWriter(stream);
                                if (header != null) await writer.WriteLineAsync(header);
                                await writer.FlushAsync();
                                LastPath = path;
                            }
                            if (entry.Line != null)
                            {
                                if (header == null) header = entry.Line;
                                if (writer != null) await writer.WriteLineAsync(entry.Line);
                            }
                            if (entry.SaveDirectory != null)
                            {
                                string savedPath = null;
                                try
                                {
                                    if (writer == null) throw new IOException("No section recording has started.");
                                    await writer.FlushAsync();
                                    // The flag file must be closed before the caller is told its path.
                                    using (var savedStream = CreateRecording(entry.SaveDirectory, "flag"))
                                    {
                                        savedPath = savedStream.Name;
                                        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, true);
                                        await source.CopyToAsync(savedStream);
                                        await savedStream.FlushAsync();
                                    }
                                    entry.Completion.TrySetResult(savedPath);
                                }
                                catch (Exception error)
                                {
                                    try { if (savedPath != null && File.Exists(savedPath)) File.Delete(savedPath); }
                                    catch { }
                                    entry.Completion.TrySetException(new IOException("Flag save failed. You can retry while this section is active.", error));
                                }
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        Error = "Recording failed: " + exception.Message;
                        channel.Writer.TryComplete(exception);
                        TrainingDimensionDiagnostics.Failure(exception);
                        while (channel.Reader.TryRead(out Entry pending)) pending.Completion?.TrySetException(exception);
                    }
                    finally
                    {
                        try { writer?.Dispose(); }
                        catch (Exception error) { TrainingDimensionDiagnostics.RecordFailure(error); }
                        try { if (path != null) File.Delete(path); }
                        catch (Exception error) { TrainingDimensionDiagnostics.RecordFailure(error); }
                    }
                });
                Event("observation-begin", new
                {
                    schema = 4, course = TrainingDimensionCourse.Version, owner, mode = "Follow",
                    startedUtc = DateTime.UtcNow, world = Main.ActiveWorldFileData.UniqueId,
                    width = Main.maxTilesX, height = Main.maxTilesY,
                    pathAllowance = 150, footprintWidth = 2, footprintHeight = 3,
                    objectives = TrainingDimensionSession.Exercises,
                    sections = TrainingDimensionSession.Sections,
                    notes = "Normal Follow observation. Diagnostic records never change movement."
                });
            }
            catch (Exception exception)
            {
                Error = "Recording could not start: " + exception.Message;
                TrainingDimensionDiagnostics.Failure(exception);
            }
        }

        internal static void Event(string kind, object data) => EventForSection(kind, data, TrainingDimensionSession.Index);

        internal static void EventForSection(string kind, object data, int exercise)
        {
            Channel<Entry> target = output;
            if (target == null) return;
            try
            {
                string line = JsonSerializer.Serialize(new
                {
                    kind, tick = TrainingDimensionSession.Tick, gameTick = Main.GameUpdateCount,
                    utc = DateTime.UtcNow, section = TrainingDimensionSession.SectionIndex, exercise, data
                }, Options);
                if (!target.Writer.TryWrite(new Entry(Line: line)))
                {
                    Interlocked.Increment(ref dropped);
                    Error = "Recording buffer could not keep up. Missing records: " + dropped;
                }
            }
            catch (Exception exception)
            {
                Interlocked.Increment(ref dropped);
                Error = "A recording sample failed: " + exception.Message;
            }
        }

        internal static void BeginIssueSection()
        {
            if (output != null && !output.Writer.TryWrite(new Entry(SectionStart: true)))
                Error = "Could not mark the start of this section's diagnostic recording.";
        }

        internal static Task<string> FlagIssue(Guid owner, Saria saria)
        {
            if (output == null) return Task.FromException<string>(new IOException("No active section recording is available."));
            Event("issue-flag", new { mode = "Follow", section = TrainingDimensionSession.SectionIndex + 1,
                checkpoint = TrainingDimensionSession.CheckpointNumber,
                objective = TrainingDimensionSession.Objective,
                snapshot = saria.TrainingIssueSample(), dot = TrainingDimensionSession.Dot,
                dotRoute = TrainingDimensionSession.DotRoute, followRoute = TrainingDimensionSession.FollowRoute });
            CaptureTiles((int)saria.Projectile.Center.X / 16 - 16, (int)saria.Projectile.Center.Y / 16 - 12, 32, 24, "flag-tiles");
            string folder = Path.Combine(DirectoryFor(owner), "IssueFlags");
            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!output.Writer.TryWrite(new Entry(SaveDirectory: folder, Completion: completion)))
                completion.TrySetException(new IOException("The recording queue is full. Please flag this section again."));
            return completion.Task;
        }

        internal static void Frame(Player player, Saria saria, Projectile projectile)
        {
            if (output == null) return;
            FairyPlayer controls = player.Fairy();
            Event("frame", new
            {
                dot = TrainingDimensionSession.Dot,
                active = TrainingDimensionSession.ControlsReady,
                paused = TrainingDimensionSession.Paused,
                controls = new
                {
                    movement = controls.LinkCableMovementInput,
                    jump = controls.LinkCableJumpHeld, jumpPressed = controls.LinkCableJumpPressed,
                    up = controls.LinkCableUpHeld, age = controls.LinkCableMovementInputAge,
                    leftMouse = Main.mouseLeft, rightMouse = Main.mouseRight,
                    ui = player.mouseInterface, aimHeld = controls.HealBallRightHoldActive
                },
                saria = saria?.TrainingMovementSample(),
                player = player.position,
                heldItem = player.HeldItem.type
            });
            if (projectile == null) return;
            if (TrainingDimensionSession.Tick % 6 == 0)
            {
                var enemies = new List<object>();
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc.active && Vector2.DistanceSquared(npc.Center, projectile.Center) < 1200f * 1200f)
                        enemies.Add(new { index = i, type = npc.type, position = npc.position, velocity = npc.velocity,
                            life = npc.life, target = npc.target, friendly = npc.friendly, buffs = npc.buffType });
                }
                Event("enemies", enemies);
            }
            if (TrainingDimensionSession.Tick % 30 == 0)
            {
                int x = (int)(projectile.Center.X / 16) - 16;
                int y = (int)(projectile.Center.Y / 16) - 12;
                CaptureTiles(x, y, 32, 24, "nearby-tiles");
            }
        }

        private static void CaptureTiles(int left, int top, int width, int height, string kind)
        {
            var tiles = new List<int[]>();
            var hash = new HashCode();
            hash.Add(left);
            hash.Add(top);
            for (int x = Math.Max(0, left); x < Math.Min(Main.maxTilesX, left + width); x++)
            for (int y = Math.Max(0, top); y < Math.Min(Main.maxTilesY, top + height); y++)
            {
                Tile tile = Main.tile[x, y];
                if (!tile.HasTile && tile.WallType == 0 && tile.LiquidAmount == 0) continue;
                int[] row = { x, y, tile.HasTile ? tile.TileType : -1, tile.WallType,
                    tile.TileFrameX, tile.TileFrameY, (int)tile.Slope, tile.IsHalfBlock ? 1 : 0,
                    tile.LiquidAmount, tile.LiquidType, tile.IsActuated ? 1 : 0 };
                foreach (int value in row) hash.Add(value);
                tiles.Add(row);
            }
            int currentHash = hash.ToHashCode();
            if (kind == "nearby-tiles" && currentHash == lastTileHash) return;
            lastTileHash = currentHash;
            Event(kind, new { left, top, width, height,
                columns = "x,y,tile(-1=none),wall,frameX,frameY,slope,half,liquidAmount,liquidType,actuated", tiles });
        }

        internal static void End(string reason)
        {
            if (output == null) return;
            Event("end", new { reason, missingRecords = dropped });
            output.Writer.TryComplete();
            output = null;
        }
    }

    public sealed class TrainingDimensionAttackRecording : GlobalProjectile
    {
        public override void OnSpawn(Projectile projectile, IEntitySource source)
        {
            if (!TrainingDimensionSession.Started || !TrainingDimensionTravel.InTraining
                || projectile.owner != Main.myPlayer || projectile.damage <= 0 || projectile.ModProjectile is Saria)
                return;
            TrainingDimensionRecorder.Event("projectile-created", new
            {
                type = projectile.type, projectile.identity, projectile.damage,
                projectile.position, projectile.velocity, projectile.friendly, projectile.hostile,
                leftMouse = Main.mouseLeft, rightMouse = Main.mouseRight,
                source = source.GetType().Name
            });
        }
    }
}

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal object TrainingMovementSample() => new
        {
            position = Projectile.position, velocity = Projectile.velocity,
            facing = Projectile.spriteDirection, frame = Projectile.frame,
            form = Transform, canMove = CanMove, moveTimer = MoveTimerValue,
            attack = ChannelAttack, attackSequence = AttackSequenceId,
            gravity = _linkCableGravity, jumpsUsed = _linkCableJumpsUsed,
            manual = _linkCableManual,
            navigation = SariaNavRef, target = _followMarkedPosition, routeNode = _followPathIndex,
            next = _followPath.Count > 0 ? _followPath[Math.Clamp(_followPathIndex, 0, _followPath.Count - 1)] : _followMarkedPosition,
            input = _linkCableLastInput, jumpHeld = _linkCableJumpWasHeld, jumpHold = _linkCableJumpHoldRemaining,
            body = GetDetectorBodyRect(Projectile.position, Projectile.width, Projectile.spriteDirection)
        };
    }
}
