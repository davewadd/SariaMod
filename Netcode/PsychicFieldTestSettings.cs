using System.IO;
using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Netcode
{
    internal readonly struct PsychicFieldTestSettings
    {
        internal readonly byte Team, Spirits;
        internal readonly ushort Group;
        internal readonly ulong Token;
        internal bool IsTest => Group != 0;
        internal PsychicFieldTestSettings(byte team, ushort group, byte spirits, ulong token)
        { Team = team; Group = group; Spirits = spirits; Token = token; }
        internal bool Valid => IsTest ? Team < PsychicFieldRules.TeamCount && Group <= Main.maxProjectiles
            && Spirits <= PsychicFieldRules.MaximumStoredPower && Token != 0 : Spirits == 0 && Token == 0;
        internal void Write(BinaryWriter writer)
        { writer.Write(IsTest ? Team : byte.MaxValue); writer.Write(Group); writer.Write(Spirits); writer.Write(Token); }
        internal static PsychicFieldTestSettings Read(BinaryReader reader)
            => new(reader.ReadByte(), reader.ReadUInt16(), reader.ReadByte(), reader.ReadUInt64());
    }
}
