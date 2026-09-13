using System;
using System.IO;

namespace SariaMod.Netcode
{
    internal readonly struct RovaEmberSpawnMessage
    {
        internal RovaEmberSpawnMessage(
            int owner,
            ulong eventId,
            byte sourceKind,
            float positionX,
            float positionY,
            float velocityX,
            float velocityY,
            int damage)
        {
            Owner = owner;
            EventId = eventId;
            SourceKind = sourceKind;
            PositionX = positionX;
            PositionY = positionY;
            VelocityX = velocityX;
            VelocityY = velocityY;
            Damage = damage;
        }

        internal int Owner { get; }
        internal ulong EventId { get; }
        internal byte SourceKind { get; }
        internal float PositionX { get; }
        internal float PositionY { get; }
        internal float VelocityX { get; }
        internal float VelocityY { get; }
        internal int Damage { get; }
    }

    internal static class RovaEmberSpawnPacketCodec
    {
        internal static void Write(
            BinaryWriter writer,
            RovaEmberSpawnMessage message)
        {
            writer.Write((byte)message.Owner);
            writer.Write(message.EventId);
            writer.Write(message.SourceKind);
            writer.Write(message.PositionX);
            writer.Write(message.PositionY);
            writer.Write(message.VelocityX);
            writer.Write(message.VelocityY);
            writer.Write(message.Damage);
        }

        internal static bool TryRead(
            BinaryReader reader,
            out RovaEmberSpawnMessage message)
        {
            message = default;
            try
            {
                message = new RovaEmberSpawnMessage(
                    reader.ReadByte(),
                    reader.ReadUInt64(),
                    reader.ReadByte(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadInt32());
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }
    }

    internal static class RovaEmberSpawnPacketPolicy
    {
        internal static bool IsValid(
            RovaEmberSpawnMessage message,
            int maximumOwners,
            int maximumDamage,
            float maximumVelocity,
            float minimumWorldX,
            float maximumWorldX,
            float minimumWorldY,
            float maximumWorldY)
        {
            if (maximumOwners <= 0
                || message.Owner < 0
                || message.Owner >= maximumOwners
                || message.EventId == 0
                || (message.SourceKind != 1 && message.SourceKind != 2)
                || message.Damage <= 0
                || message.Damage > maximumDamage
                || !float.IsFinite(message.PositionX)
                || !float.IsFinite(message.PositionY)
                || !float.IsFinite(message.VelocityX)
                || !float.IsFinite(message.VelocityY)
                || message.PositionX < minimumWorldX
                || message.PositionX > maximumWorldX
                || message.PositionY < minimumWorldY
                || message.PositionY > maximumWorldY)
            {
                return false;
            }

            double velocityLengthSquared =
                (double)message.VelocityX * message.VelocityX
                + (double)message.VelocityY * message.VelocityY;
            return velocityLengthSquared
                <= (double)maximumVelocity * maximumVelocity;
        }

        internal static bool IsExactRecipient(
            int owner,
            int recipient,
            int maximumOwners)
        {
            return maximumOwners > 0
                && owner >= 0
                && owner < maximumOwners
                && recipient >= 0
                && recipient < maximumOwners
                && owner == recipient;
        }
    }

    /// <summary>
    /// Accepts each server event once while allowing a small amount of packet
    /// reordering. Events older than the retained 64-event window are rejected
    /// instead of being replayed.
    /// </summary>
    internal sealed class RovaEmberEventDeduplicator
    {
        private readonly ulong[] highestEventIds;
        private readonly ulong[] acceptedWindows;
        private readonly bool[] hasEvent;

        internal RovaEmberEventDeduplicator(int maximumOwners)
        {
            if (maximumOwners <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumOwners));

            highestEventIds = new ulong[maximumOwners];
            acceptedWindows = new ulong[maximumOwners];
            hasEvent = new bool[maximumOwners];
        }

        internal bool TryAccept(int owner, ulong eventId)
        {
            if (owner < 0
                || owner >= highestEventIds.Length
                || eventId == 0)
            {
                return false;
            }

            if (!hasEvent[owner])
            {
                hasEvent[owner] = true;
                highestEventIds[owner] = eventId;
                acceptedWindows[owner] = 1;
                return true;
            }

            ulong highest = highestEventIds[owner];
            if (eventId > highest)
            {
                ulong delta = eventId - highest;
                acceptedWindows[owner] = delta >= 64
                    ? 1
                    : (acceptedWindows[owner] << (int)delta) | 1;
                highestEventIds[owner] = eventId;
                return true;
            }

            ulong offset = highest - eventId;
            if (offset >= 64)
                return false;

            ulong bit = 1UL << (int)offset;
            if ((acceptedWindows[owner] & bit) != 0)
                return false;

            acceptedWindows[owner] |= bit;
            return true;
        }

        internal void ReleaseAfterFailedSpawn(int owner, ulong eventId)
        {
            if (owner < 0
                || owner >= highestEventIds.Length
                || !hasEvent[owner]
                || eventId == 0
                || eventId > highestEventIds[owner])
            {
                return;
            }

            ulong offset = highestEventIds[owner] - eventId;
            if (offset < 64)
                acceptedWindows[owner] &= ~(1UL << (int)offset);
        }

        internal void Clear()
        {
            Array.Clear(highestEventIds, 0, highestEventIds.Length);
            Array.Clear(acceptedWindows, 0, acceptedWindows.Length);
            Array.Clear(hasEvent, 0, hasEvent.Length);
        }
    }
}
