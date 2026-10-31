using System.IO;
using SariaMod.Netcode;

namespace SariaMod.Diagnostics
{
    internal static class SariaRareCloudPacketDiagnostics
    {
        internal static bool Replay(BinaryReader reader)
        {
            try
            {
                byte message = reader.ReadByte();
                LastSentPacketRecord.AddField("message", message.ToString(), 1);
                if (message == SariaRareCloudNetworking.AuthorityMessage)
                {
                    LastSentPacketRecord.AddField("authorityPlayer", reader.ReadInt16().ToString(), 2);
                    LastSentPacketRecord.AddField("epoch", reader.ReadUInt32().ToString(), 4);
                    return true;
                }
                if (message != SariaRareCloudNetworking.SnapshotMessage) return false;
                LastSentPacketRecord.AddField("epoch", reader.ReadUInt32().ToString(), 4);
                LastSentPacketRecord.AddField("sequence", reader.ReadUInt32().ToString(), 4);
                LastSentPacketRecord.AddField("cameraX", reader.ReadSingle().ToString(), 4);
                LastSentPacketRecord.AddField("screenWidth", reader.ReadUInt16().ToString(), 2);
                int count = reader.ReadByte();
                LastSentPacketRecord.AddField("rareCloudCount", count.ToString(), 1);
                if (count > SariaRareCloudProtocol.MaximumClouds) return false;
                for (int i = 0; i < count; i++)
                {
                    uint id = reader.ReadUInt32();
                    byte type = reader.ReadByte();
                    float x = reader.ReadSingle(), y = reader.ReadSingle();
                    float scale = reader.ReadSingle(), rotation = reader.ReadSingle();
                    float rotationSpeed = reader.ReadSingle(), scaleSpeed = reader.ReadSingle();
                    float alpha = reader.ReadSingle();
                    byte direction = reader.ReadByte();
                    bool kill = reader.ReadBoolean();
                    LastSentPacketRecord.AddField($"cloud[{i}]",
                        $"id={id}, type={type}, position=({x}, {y}), scale={scale}, rotation={rotation}, "
                        + $"rotationSpeed={rotationSpeed}, scaleSpeed={scaleSpeed}, alpha={alpha}, direction={direction}, kill={kill}",
                        SariaRareCloudProtocol.RecordSize);
                }
                return true;
            }
            catch (IOException) { return false; }
        }
    }
}
