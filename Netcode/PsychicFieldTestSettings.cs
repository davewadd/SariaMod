using System.IO;
using Terraria;
using SariaMod.Items.Strange;

namespace SariaMod.Netcode
{
    internal readonly struct PsychicFieldTestSettings
    {
        // Testing Staff barriers only: which tile effects the barrier applies
        // (TestingStaffFieldOptions.FireTiles, IceTiles, PsychicTiles).
        internal readonly byte Team, Spirits, TileEffects;
        internal readonly ushort Group;
        internal readonly ulong Token;
        internal bool IsTest => Group != 0;
        internal PsychicFieldTestSettings(byte team, ushort group, byte spirits, ulong token)
            : this(team, group, spirits, token, group != 0 ? TestingStaffFieldOptions.PsychicTiles : (byte)0) { }
        internal PsychicFieldTestSettings(byte team, ushort group, byte spirits, ulong token, byte tileEffects)
        { Team = team; Group = group; Spirits = spirits; Token = token; TileEffects = tileEffects; }
        internal bool Valid => IsTest ? Team < PsychicFieldRules.TeamCount && Group <= Main.maxProjectiles
            && Spirits <= PsychicFieldRules.MaximumStoredPower && Token != 0 && TileEffects <= TestingStaffFieldOptions.AllTiles
            : Spirits == 0 && Token == 0 && TileEffects == 0;
        internal PsychicFieldTestSettings WithTileEffects(byte tileEffects) => new(Team, Group, Spirits, Token, tileEffects);
        internal void Write(BinaryWriter writer)
        { writer.Write(IsTest ? Team : byte.MaxValue); writer.Write(Group); writer.Write(Spirits); writer.Write(Token); writer.Write(TileEffects); }
        internal static PsychicFieldTestSettings Read(BinaryReader reader)
            => new(reader.ReadByte(), reader.ReadUInt16(), reader.ReadByte(), reader.ReadUInt64(), reader.ReadByte());
    }
}
