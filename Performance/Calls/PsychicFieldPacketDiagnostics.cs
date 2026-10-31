using System.IO;
using SariaMod.Netcode;

namespace SariaMod.Diagnostics
{
    internal static class PsychicFieldPacketDiagnostics
    {
        internal static bool Replay(BinaryReader reader)
        {
            try
            {
                byte kind = reader.ReadByte();
                LastSentPacketRecord.AddField("message", kind.ToString(), 1);
                void UInt64(string name) => LastSentPacketRecord.AddField(name, reader.ReadUInt64().ToString(), 8);
                void UInt32(string name) => LastSentPacketRecord.AddField(name, reader.ReadUInt32().ToString(), 4);
                void Int32(string name) => LastSentPacketRecord.AddField(name, reader.ReadInt32().ToString(), 4);
                void Float(string name) => LastSentPacketRecord.AddField(name, reader.ReadSingle().ToString(), 4);
                int Byte(string name) { int value = reader.ReadByte(); LastSentPacketRecord.AddField(name, value.ToString(), 1); return value; }
                int UInt16(string name) { int value = reader.ReadUInt16(); LastSentPacketRecord.AddField(name, value.ToString(), 2); return value; }
                if (kind == PsychicFieldNetworking.SummonMessage)
                { Int32("sariaIdentity"); Int32("chargeIdentity"); Float("positionX"); Float("positionY"); }
                else if (kind == PsychicFieldNetworking.GrantMessage)
                { UInt64("world"); UInt32("ownerSession"); UInt64("field"); Int32("sariaIdentity"); Int32("damage"); Float("positionX"); Float("positionY");
                    Byte("testTeam"); UInt16("testGroup"); Byte("testSpirits"); UInt64("testToken"); }
                else if (kind == PsychicFieldNetworking.SessionMessage)
                { UInt64("world"); UInt32("ownerSession"); }
                else if (kind == PsychicFieldNetworking.BindMessage || kind == PsychicFieldNetworking.DismissMessage
                    || kind == PsychicFieldNetworking.CancelMessage || kind == PsychicFieldNetworking.RetireMessage)
                {
                    UInt64("world"); UInt32("ownerSession"); UInt64("field");
                    if (kind == PsychicFieldNetworking.BindMessage) Int32("projectileIdentity");
                }
                else if (kind == PsychicFieldNetworking.MarksMessage)
                {
                    UInt64("world");
                    int count = reader.ReadUInt16();
                    LastSentPacketRecord.AddField("enemies", count.ToString(), 2);
                    if (count > 200) return false;
                    for (int i = 0; i < count; i++)
                    {
                        LastSentPacketRecord.AddField("enemy", reader.ReadUInt16().ToString(), 2);
                        UInt32("enemyLifetime");
                        int teams = reader.ReadByte();
                        LastSentPacketRecord.AddField("teams", teams.ToString(), 1);
                        if (teams > 3) return false;
                        for (int team = 0; team < teams; team++)
                        {
                            LastSentPacketRecord.AddField("team", reader.ReadByte().ToString(), 1);
                            LastSentPacketRecord.AddField("power", reader.ReadByte().ToString(), 1);
                            LastSentPacketRecord.AddField("remaining", reader.ReadUInt16().ToString(), 2);
                        }
                    }
                }
                else if (kind == PsychicFieldNetworking.PelletHitMessage)
                {
                    UInt64("world"); UInt32("ownerSession"); int count = Byte("hits");
                    if (count < 1 || count > PsychicFieldNetworking.MaximumHitBatch) return false;
                    for (int i = 0; i < count; i++)
                    { UInt32("sequence"); UInt32("sourceStamp"); Int32("sourceIdentity"); Int32("sourceType"); UInt16("enemy"); UInt32("enemyLifetime"); }
                }
                else if (kind == PsychicFieldNetworking.PelletGrantMessage)
                {
                    UInt64("world"); UInt32("ownerSession"); UInt64("ticket"); Byte("kind"); UInt64("field");
                    Int32("damage"); Byte("canRecover"); Float("positionX"); Float("positionY");
                    Float("velocityX"); Float("velocityY"); Float("knockback");
                }
                else if (kind == PsychicFieldNetworking.PelletBindMessage || kind == PsychicFieldNetworking.PelletFinishMessage
                    || kind == PsychicFieldNetworking.PelletSpentMessage || kind == PsychicFieldNetworking.PelletRetireMessage)
                {
                    UInt64("world"); UInt32("ownerSession"); UInt64("ticket");
                    if (kind == PsychicFieldNetworking.PelletBindMessage) Int32("identity");
                    if (kind == PsychicFieldNetworking.PelletFinishMessage) Byte("recover");
                    if (kind == PsychicFieldNetworking.PelletRetireMessage) { Byte("owner"); Byte("credit"); }
                }
                else if (kind == PsychicFieldNetworking.StaffPelletsMessage)
                {
                    UInt64("world"); UInt32("ownerSession"); UInt32("sequence"); Float("positionX"); Float("positionY");
                    Float("velocityX"); Float("velocityY"); Int32("damage"); Float("knockback"); UInt16("count");
                }
                else if (kind == PsychicFieldNetworking.StaffFieldsMessage)
                {
                    UInt64("world"); UInt32("ownerSession"); UInt32("sequence"); Float("positionX"); Float("positionY");
                    Int32("damage"); UInt16("count"); UInt16("spirits"); Byte("team"); UInt16("spacing");
                }
                else if (kind == PsychicFieldNetworking.StaffFieldsCloseMessage)
                { UInt64("world"); UInt32("ownerSession"); UInt32("sequence"); UInt16("count"); }
                else if (kind != PsychicFieldNetworking.SessionRequestMessage) return false;
                return true;
            }
            catch (EndOfStreamException) { return false; }
        }
    }
}
