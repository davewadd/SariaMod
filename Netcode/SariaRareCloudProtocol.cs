using System;
using System.Collections.Generic;
using System.IO;

namespace SariaMod.Netcode
{
    internal readonly struct SariaRareCloudState
    {
        public uint Id { get; }
        public byte Type { get; }
        public float X { get; }
        public float Y { get; }
        public float Scale { get; }
        public float Rotation { get; }
        public float RotationSpeed { get; }
        public float ScaleSpeed { get; }
        public float Alpha { get; }
        public byte SpriteDirection { get; }
        public bool Kill { get; }

        public SariaRareCloudState(
            uint id,
            byte type,
            float x,
            float y,
            float scale,
            float rotation,
            float rotationSpeed,
            float scaleSpeed,
            float alpha,
            byte spriteDirection,
            bool kill)
        {
            Id = id;
            Type = type;
            X = x;
            Y = y;
            Scale = scale;
            Rotation = rotation;
            RotationSpeed = rotationSpeed;
            ScaleSpeed = scaleSpeed;
            Alpha = alpha;
            SpriteDirection = spriteDirection;
            Kill = kill;
        }
    }

    internal sealed class SariaRareCloudSnapshot
    {
        public uint Epoch { get; }
        public uint Sequence { get; }
        public float CameraX { get; }
        public ushort ScreenWidth { get; }
        public SariaRareCloudState[] Clouds { get; }

        public SariaRareCloudSnapshot(
            uint epoch,
            uint sequence,
            float cameraX,
            ushort screenWidth,
            SariaRareCloudState[] clouds)
        {
            Epoch = epoch;
            Sequence = sequence;
            CameraX = cameraX;
            ScreenWidth = screenWidth;
            Clouds = clouds;
        }
    }

    internal static class SariaRareCloudProtocol
    {
        public const int MaximumClouds = 200;
        public const int SnapshotIntervalTicks = 600;
        public const int MinimumPublishIntervalTicks = 60;
        public const int RecordSize = 35;

        public static void WriteSnapshot(BinaryWriter writer, SariaRareCloudSnapshot snapshot)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.Clouds == null || snapshot.Clouds.Length > MaximumClouds)
                throw new ArgumentOutOfRangeException(nameof(snapshot));

            writer.Write(snapshot.Epoch);
            writer.Write(snapshot.Sequence);
            writer.Write(snapshot.CameraX);
            writer.Write(snapshot.ScreenWidth);
            writer.Write((byte)snapshot.Clouds.Length);

            for (int i = 0; i < snapshot.Clouds.Length; i++)
            {
                SariaRareCloudState cloud = snapshot.Clouds[i];
                writer.Write(cloud.Id);
                writer.Write(cloud.Type);
                writer.Write(cloud.X);
                writer.Write(cloud.Y);
                writer.Write(cloud.Scale);
                writer.Write(cloud.Rotation);
                writer.Write(cloud.RotationSpeed);
                writer.Write(cloud.ScaleSpeed);
                writer.Write(cloud.Alpha);
                writer.Write(cloud.SpriteDirection);
                writer.Write(cloud.Kill);
            }
        }

        public static bool TryReadSnapshot(
            BinaryReader reader,
            int minRareType,
            int maxRareType,
            out SariaRareCloudSnapshot snapshot)
        {
            snapshot = null;
            try
            {
                uint epoch = reader.ReadUInt32();
                uint sequence = reader.ReadUInt32();
                float cameraX = reader.ReadSingle();
                ushort screenWidth = reader.ReadUInt16();
                int count = reader.ReadByte();
                if (epoch == 0 || sequence == 0
                    || !IsFiniteWithin(cameraX, -2000000f, 2000000f)
                    || screenWidth < 1 || screenWidth > 16384
                    || count > MaximumClouds)
                {
                    return false;
                }

                SariaRareCloudState[] clouds = new SariaRareCloudState[count];
                HashSet<uint> ids = new HashSet<uint>();
                for (int i = 0; i < count; i++)
                {
                    uint id = reader.ReadUInt32();
                    byte type = reader.ReadByte();
                    float x = reader.ReadSingle();
                    float y = reader.ReadSingle();
                    float scale = reader.ReadSingle();
                    float rotation = reader.ReadSingle();
                    float rotationSpeed = reader.ReadSingle();
                    float scaleSpeed = reader.ReadSingle();
                    float alpha = reader.ReadSingle();
                    byte spriteDirection = reader.ReadByte();
                    byte kill = reader.ReadByte();
                    if (id == 0 || !ids.Add(id)
                        || type < minRareType || type > maxRareType
                        || !IsFiniteWithin(x, -2000000f, 2000000f)
                        || !IsFiniteWithin(y, -32768f, 32768f)
                        || !IsFiniteWithin(scale, 0.1f, 4f)
                        || !IsFiniteWithin(rotation, -4f, 4f)
                        || !IsFiniteWithin(rotationSpeed, -1f, 1f)
                        || !IsFiniteWithin(scaleSpeed, -1f, 1f)
                        || !IsFiniteWithin(alpha, 0f, 1f)
                        || spriteDirection > 1 || kill > 1)
                    {
                        return false;
                    }

                    clouds[i] = new SariaRareCloudState(
                        id, type, x, y, scale, rotation, rotationSpeed,
                        scaleSpeed, alpha, spriteDirection, kill != 0);
                }

                snapshot = new SariaRareCloudSnapshot(
                    epoch, sequence, cameraX, screenWidth, clouds);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        public static bool IsNewer(uint sequence, uint previous)
        {
            return previous == 0 || unchecked((int)(sequence - previous)) > 0;
        }

        public static float GetParallax(float scale)
        {
            if (scale == 1f)
                scale -= 0.0001f;
            if ((double)scale == 1.15)
                scale -= 0.0001f;

            if (scale < 1f)
            {
                float factor = (scale + 0.15f + 1f) / 2f;
                factor *= factor;
                return 0.07f * factor;
            }

            if ((double)scale <= 1.15)
            {
                float factor = scale - 0.075f;
                factor *= factor;
                return 0.19f * factor;
            }

            float frontFactor = scale - 0.15f - 0.075f;
            frontFactor *= frontFactor;
            return 0.23f * frontFactor;
        }

        public static float MapCloudX(
            float x,
            float scale,
            float sourceCameraX,
            int sourceWidth,
            float targetCameraX,
            int targetWidth)
        {
            return x
                + ((sourceCameraX + sourceWidth * 0.5f)
                    - (targetCameraX + targetWidth * 0.5f)) * GetParallax(scale)
                + (targetWidth - sourceWidth) * 0.5f;
        }

        private static bool IsFiniteWithin(float value, float minimum, float maximum)
        {
            return float.IsFinite(value) && value >= minimum && value <= maximum;
        }
    }
}
