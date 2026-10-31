using System;
using System.IO;
using System.Text;
using SariaMod.Netcode;

namespace SariaMod.Tests
{
    internal static class SariaRareCloudProtocolTests
    {
        private const int HeaderSize = 15;
        private const int MinimumRareType = 22;
        private const int MaximumRareType = 42;
        private static int passed;

        public static void Main()
        {
            CheckRoundTripsAndSize();
            CheckTruncatedPayloads();
            CheckHeaderValidation();
            CheckCloudValidation();
            CheckSequenceOrdering();
            CheckParallaxAndMapping();
            CheckPublicationBounds();
            Console.WriteLine($"Passed {passed} rare cloud protocol checks.");
        }

        private static void CheckRoundTripsAndSize()
        {
            SariaRareCloudState[] clouds =
            {
                CreateCloud(1, MinimumRareType),
                new SariaRareCloudState(
                    uint.MaxValue, MaximumRareType, -123.25f, 58.5f, 1.3f,
                    -0.02f, -0.0002f, 0.001f, 0.5f, 1, true)
            };
            SariaRareCloudSnapshot original = new SariaRareCloudSnapshot(
                12, 44, 12345.5f, 1920, clouds);
            byte[] payload = Serialize(original);
            Assert(payload.Length == HeaderSize + clouds.Length * SariaRareCloudProtocol.RecordSize,
                "two-cloud snapshot uses the fixed wire size");
            Assert(TryRead(payload, out SariaRareCloudSnapshot result),
                "vanilla and custom rare clouds round trip");
            Assert(result.Epoch == original.Epoch && result.Sequence == original.Sequence
                && result.CameraX == original.CameraX && result.ScreenWidth == original.ScreenWidth,
                "snapshot authority and camera data round trip exactly");
            for (int i = 0; i < clouds.Length; i++)
                AssertCloudEqual(clouds[i], result.Clouds[i]);

            SariaRareCloudSnapshot empty = CreateSnapshot(Array.Empty<SariaRareCloudState>());
            Assert(Serialize(empty).Length == HeaderSize && TryRead(Serialize(empty), out result)
                && result.Clouds.Length == 0,
                "empty snapshot explicitly clears the shared rare population");

            SariaRareCloudState[] maximum = new SariaRareCloudState[SariaRareCloudProtocol.MaximumClouds];
            for (int i = 0; i < maximum.Length; i++)
                maximum[i] = CreateCloud((uint)i + 1, (byte)(MinimumRareType + i % 21));
            byte[] maximumPayload = Serialize(CreateSnapshot(maximum));
            Assert(maximumPayload.Length == 7015 && TryRead(maximumPayload, out result)
                && result.Clouds.Length == maximum.Length,
                "maximum vanilla cloud population remains bounded to 7015 payload bytes");

            using MemoryStream appendedStream = new MemoryStream();
            appendedStream.Write(payload, 0, payload.Length);
            appendedStream.WriteByte(0x5A);
            appendedStream.Position = 0;
            using BinaryReader reader = new BinaryReader(appendedStream);
            Assert(SariaRareCloudProtocol.TryReadSnapshot(
                reader, MinimumRareType, MaximumRareType, out result)
                && appendedStream.Position == payload.Length && reader.ReadByte() == 0x5A,
                "reader consumes exactly its snapshot and leaves the following message intact");
        }

        private static void CheckTruncatedPayloads()
        {
            byte[] complete = Serialize(CreateSnapshot(new[] { CreateCloud(1), CreateCloud(2) }));
            for (int length = 0; length < complete.Length; length++)
            {
                byte[] truncated = new byte[length];
                Array.Copy(complete, truncated, length);
                if (TryRead(truncated, out SariaRareCloudSnapshot snapshot) || snapshot != null)
                    throw new InvalidOperationException($"FAILED: accepted truncated payload length {length}");
            }
            Assert(true, "every truncated header and cloud record is rejected without a partial snapshot");
        }

        private static void CheckHeaderValidation()
        {
            byte[] valid = Serialize(CreateSnapshot(new[] { CreateCloud(1) }));
            AssertRejected(ChangeBytes(valid, 0, BitConverter.GetBytes(0u)), "zero authority epoch");
            AssertRejected(ChangeBytes(valid, 4, BitConverter.GetBytes(0u)), "zero sequence");
            AssertRejected(ChangeBytes(valid, 8, BitConverter.GetBytes(float.NaN)), "NaN camera position");
            AssertRejected(ChangeBytes(valid, 8, BitConverter.GetBytes(float.NegativeInfinity)), "infinite camera position");
            AssertRejected(ChangeBytes(valid, 8, BitConverter.GetBytes(2000001f)), "camera position beyond its bound");
            AssertRejected(ChangeBytes(valid, 12, BitConverter.GetBytes((ushort)0)), "zero screen width");
            AssertRejected(ChangeBytes(valid, 12, BitConverter.GetBytes((ushort)16385)), "oversized screen width");
            AssertRejected(ChangeBytes(valid, 14, new byte[] { 201 }), "cloud count above the engine capacity");

            foreach (ushort width in new ushort[] { 1, 16384 })
            {
                foreach (float camera in new[] { -2000000f, 2000000f })
                {
                    SariaRareCloudSnapshot boundary = new SariaRareCloudSnapshot(
                        1, 1, camera, width, Array.Empty<SariaRareCloudState>());
                    Assert(TryRead(Serialize(boundary), out _), "inclusive camera and screen-width boundaries");
                }
            }
        }

        private static void CheckCloudValidation()
        {
            byte[] valid = Serialize(CreateSnapshot(new[] { CreateCloud(1), CreateCloud(2) }));
            AssertRejected(ChangeBytes(valid, HeaderSize, BitConverter.GetBytes(0u)), "zero cloud identity");
            AssertRejected(ChangeBytes(valid, HeaderSize + SariaRareCloudProtocol.RecordSize,
                BitConverter.GetBytes(1u)), "duplicate cloud identities");
            AssertRejected(ChangeBytes(valid, HeaderSize + 4, new byte[] { MinimumRareType - 1 }), "ordinary cloud type");
            AssertRejected(ChangeBytes(valid, HeaderSize + 4, new byte[] { MaximumRareType + 1 }), "unknown cloud type");
            AssertRejected(ChangeBytes(valid, HeaderSize + 33, new byte[] { 2 }), "invalid sprite direction");
            AssertRejected(ChangeBytes(valid, HeaderSize + 34, new byte[] { 2 }), "non-Boolean kill flag");

            int[] floatOffsets = { 5, 9, 13, 17, 21, 25, 29 };
            float[] tooSmall = { -2000001f, -32769f, 0.099f, -4.01f, -1.01f, -1.01f, -0.001f };
            float[] tooLarge = { 2000001f, 32769f, 4.01f, 4.01f, 1.01f, 1.01f, 1.001f };
            string[] names = { "X", "Y", "scale", "rotation", "rotation speed", "scale speed", "alpha" };
            for (int i = 0; i < floatOffsets.Length; i++)
            {
                int offset = HeaderSize + floatOffsets[i];
                AssertRejected(ChangeBytes(valid, offset, BitConverter.GetBytes(tooSmall[i])), $"{names[i]} below its bound");
                AssertRejected(ChangeBytes(valid, offset, BitConverter.GetBytes(tooLarge[i])), $"{names[i]} above its bound");
                AssertRejected(ChangeBytes(valid, offset, BitConverter.GetBytes(float.NaN)), $"NaN {names[i]}");
                AssertRejected(ChangeBytes(valid, offset, BitConverter.GetBytes(float.PositiveInfinity)), $"infinite {names[i]}");
            }

            SariaRareCloudState minimum = new SariaRareCloudState(
                1, MinimumRareType, -2000000f, -32768f, 0.1f, -4f, -1f, -1f, 0f, 0, false);
            SariaRareCloudState maximum = new SariaRareCloudState(
                2, MaximumRareType, 2000000f, 32768f, 4f, 4f, 1f, 1f, 1f, 1, true);
            Assert(TryRead(Serialize(CreateSnapshot(new[] { minimum, maximum })), out _),
                "all cloud field boundaries are inclusive");
        }

        private static void CheckSequenceOrdering()
        {
            Assert(SariaRareCloudProtocol.IsNewer(1, 0), "first sequence initializes an empty receiver");
            Assert(SariaRareCloudProtocol.IsNewer(101, 100), "new publication advances the sequence");
            Assert(!SariaRareCloudProtocol.IsNewer(100, 100), "duplicate publication is ignored");
            Assert(!SariaRareCloudProtocol.IsNewer(99, 100), "stale publication is ignored");
            Assert(SariaRareCloudProtocol.IsNewer(1, uint.MaxValue), "sequence rollover accepts the new generation");
            Assert(!SariaRareCloudProtocol.IsNewer(uint.MaxValue, 1), "rollover does not revive an old publication");
            Assert(!SariaRareCloudProtocol.IsNewer(0x80000001u, 1), "ambiguous half-range jump is rejected");
        }

        private static void CheckParallaxAndMapping()
        {
            AssertNear(SariaRareCloudProtocol.GetParallax(0.8f), 0.06654375f,
                "distant cloud follows the native slow parallax layer");
            AssertNear(SariaRareCloudProtocol.GetParallax(1.1f), 0.19961875f,
                "middle cloud follows the native middle parallax layer");
            AssertNear(SariaRareCloudProtocol.GetParallax(1.3f), 0.26579375f,
                "near cloud follows the native front parallax layer");
            Assert(SariaRareCloudProtocol.GetParallax(1f) < 0.1f,
                "exact unit scale uses the native boundary adjustment");
            AssertNear(SariaRareCloudProtocol.GetParallax(1.15f), 0.21956875f,
                "upper middle scale preserves the native promoted-double boundary comparison");

            const float originalX = 340f;
            const float scale = 1.3f;
            float mapped = SariaRareCloudProtocol.MapCloudX(originalX, scale, 1000f, 1920, 1300f, 2560);
            AssertNear(mapped, originalX - 620f * 0.26579375f + 320f,
                "camera movement and wider screen map the shared cloud consistently");
            AssertNear(SariaRareCloudProtocol.MapCloudX(originalX, scale, 1000f, 1920, 680f, 2560),
                originalX + 320f,
                "equal camera centers preserve cloud placement relative to the screen center");
            AssertNear(SariaRareCloudProtocol.MapCloudX(mapped, scale, 1300f, 2560, 1000f, 1920), originalX,
                "camera and resolution mapping is reversible without cumulative drift");
            AssertNear(SariaRareCloudProtocol.MapCloudX(originalX, scale, 1000f, 1920, 1000f, 1920), originalX,
                "identical views retain the original cloud position");
        }

        private static void CheckPublicationBounds()
        {
            Assert(SariaRareCloudProtocol.MinimumPublishIntervalTicks == 60,
                "spawn bursts can be coalesced to at most one publication per second");
            Assert(SariaRareCloudProtocol.SnapshotIntervalTicks == 600,
                "unchanged rare-cloud recovery uses a ten-second interval");
            Assert(SariaRareCloudProtocol.SnapshotIntervalTicks
                >= SariaRareCloudProtocol.MinimumPublishIntervalTicks,
                "periodic recovery cannot bypass the publication throttle");

            bool rejected = false;
            try
            {
                Serialize(CreateSnapshot(new SariaRareCloudState[SariaRareCloudProtocol.MaximumClouds + 1]));
            }
            catch (ArgumentOutOfRangeException)
            {
                rejected = true;
            }
            Assert(rejected, "writer cannot wrap an oversized cloud count into its single-byte field");
        }

        private static SariaRareCloudState CreateCloud(uint id, byte type = MinimumRareType)
        {
            return new SariaRareCloudState(id, type, 400f, -25f, 0.8f, 0.01f, 0.0001f, 0f, 1f, 0, false);
        }

        private static SariaRareCloudSnapshot CreateSnapshot(SariaRareCloudState[] clouds)
        {
            return new SariaRareCloudSnapshot(1, 1, 1000f, 1920, clouds);
        }

        private static byte[] Serialize(SariaRareCloudSnapshot snapshot)
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
                SariaRareCloudProtocol.WriteSnapshot(writer, snapshot);
            return stream.ToArray();
        }

        private static bool TryRead(byte[] payload, out SariaRareCloudSnapshot snapshot)
        {
            using MemoryStream stream = new MemoryStream(payload);
            using BinaryReader reader = new BinaryReader(stream);
            return SariaRareCloudProtocol.TryReadSnapshot(reader, MinimumRareType, MaximumRareType, out snapshot);
        }

        private static byte[] ChangeBytes(byte[] original, int offset, byte[] replacement)
        {
            byte[] changed = (byte[])original.Clone();
            Array.Copy(replacement, 0, changed, offset, replacement.Length);
            return changed;
        }

        private static void AssertCloudEqual(SariaRareCloudState expected, SariaRareCloudState actual)
        {
            Assert(expected.Id == actual.Id && expected.Type == actual.Type
                && expected.X == actual.X && expected.Y == actual.Y && expected.Scale == actual.Scale
                && expected.Rotation == actual.Rotation && expected.RotationSpeed == actual.RotationSpeed
                && expected.ScaleSpeed == actual.ScaleSpeed && expected.Alpha == actual.Alpha
                && expected.SpriteDirection == actual.SpriteDirection && expected.Kill == actual.Kill,
                $"cloud identity {expected.Id} retains every visual field");
        }

        private static void AssertRejected(byte[] payload, string name)
        {
            Assert(!TryRead(payload, out SariaRareCloudSnapshot snapshot) && snapshot == null,
                $"rejects {name}");
        }

        private static void AssertNear(float actual, float expected, string name)
        {
            Assert(float.IsFinite(actual) && Math.Abs(actual - expected) < 0.0001f,
                $"{name}: expected {expected}, actual {actual}");
        }

        private static void Assert(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException($"FAILED: {name}");
            passed++;
            Console.WriteLine($"PASS: {name}");
        }
    }
}
