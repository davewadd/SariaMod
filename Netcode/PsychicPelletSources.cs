using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Netcode
{
    internal readonly struct PsychicHitSource
    {
        internal readonly int Owner, Identity, Type, Damage;
        internal readonly uint Stamp, Session, RetiredTick;
        internal readonly bool Psychic;
        internal readonly Vector2 Center, Velocity;
        internal readonly int Width, Height, HitCooldown;
        internal PsychicHitSource(Projectile p, PsychicPelletSourceGlobal tag)
        {
            Owner = p.ModProjectile is RovaEmber ember ? ember.SourceOwner : p.owner;
            Identity = p.identity; Type = p.type; Stamp = tag.Stamp;
            Session = tag.OwnerSession; RetiredTick = PsychicFieldAuthority.Tick;
            Psychic = p.ModProjectile is Psychic || tag.OriginalPsychicPellet;
            Center = p.Center; Velocity = p.velocity; Width = p.width; Height = p.height;
            HitCooldown = Psychic || (p.usesLocalNPCImmunity && p.localNPCHitCooldown == -1) ? -1
                : p.usesLocalNPCImmunity && p.localNPCHitCooldown > 0
                    ? Math.Max(1, (p.localNPCHitCooldown + p.extraUpdates) / (p.extraUpdates + 1)) : 1;
            Damage = p.ModProjectile is Psychic attack ? Math.Max(1, attack.SourceDamage / 3)
                : tag.OriginalPsychicPellet ? Math.Max(1, tag.BaselineDamage)
                : Math.Max(1, (int)Math.Round(p.damage * 0.2));
        }
    }

    internal static class PsychicPelletSources
    {
        private const int RecentCapacity = 2048;
        private static readonly Dictionary<(int, uint, uint), Projectile> active = new();
        private static readonly Dictionary<(int, uint, uint), PsychicHitSource> recent = new();
        private static readonly Dictionary<(int, uint, uint), HitHistory> histories = new();
        private static readonly (int Owner, uint Session, uint Stamp)[] activeKeys = new (int, uint, uint)[Main.maxProjectiles];
        private static readonly (int Owner, uint Session, uint Stamp)[] recentKeys = new (int, uint, uint)[RecentCapacity];
        private static int recentCursor;
        private static uint nextStamp, nextReflectedStamp;
        private sealed class HitHistory
        {
            internal readonly uint[] Lifetimes = new uint[Main.maxNPCs];
            internal readonly uint[] Ticks = new uint[Main.maxNPCs];
        }

        internal static void Reset()
        {
            active.Clear(); recent.Clear(); histories.Clear(); Array.Clear(activeKeys, 0, activeKeys.Length);
            Array.Clear(recentKeys, 0, recentKeys.Length); recentCursor = 0; nextStamp = nextReflectedStamp = 0;
        }

        internal static uint NextStamp() { nextStamp = (nextStamp + 1) & 0x7fffffffu; if (nextStamp == 0) ++nextStamp; return nextStamp; }

        internal static void Reassign(Projectile p)
        {
            var tag = p.GetGlobalProjectile<PsychicPelletSourceGlobal>();
            tag.OwnerSession = 0; tag.OriginalPsychicPellet = false; tag.BaselineDamage = 0;
            tag.Stamp = Main.netMode == NetmodeID.MultiplayerClient ? 0 : 0x80000000u | ++nextReflectedStamp;
            Register(p, tag);
        }

        // Saria's own body (her contact damage) never makes pellets; her shots still do.
        internal static bool Eligible(Projectile p)
            => p != null && (p.ModProjectile is Psychic attack ? attack.SourceDamage > 0 : p.damage > 0)
                && (p.friendly || p.ModProjectile is Psychic) && !p.hostile
                && (uint)p.owner < Main.maxPlayers && p.ModProjectile is not PsychicFieldProjectile
                && p.ModProjectile is not Saria
                && (p.ModProjectile is not LocatorPellet pellet || (!pellet.IsGoverned
                    && p.GetGlobalProjectile<PsychicPelletSourceGlobal>().OriginalPsychicPellet));

        internal static void Register(Projectile p, PsychicPelletSourceGlobal tag)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || tag.Stamp == 0
                || (uint)p.owner >= Main.maxPlayers || (uint)p.whoAmI >= activeKeys.Length) return;
            if (tag.OwnerSession == 0) tag.OwnerSession = PsychicFieldAuthority.Session(p.owner);
            var key = (p.owner, tag.OwnerSession, tag.Stamp);
            var previous = activeKeys[p.whoAmI];
            if (previous.Session != 0 && previous != key)
            { active.Remove(previous); if (!recent.ContainsKey(previous)) histories.Remove(previous); }
            activeKeys[p.whoAmI] = key; active[key] = p;
        }

        internal static void Retire(Projectile p, PsychicPelletSourceGlobal tag)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || tag.Stamp == 0 || (uint)p.owner >= Main.maxPlayers) return;
            var key = (p.owner, tag.OwnerSession, tag.Stamp);
            if (active.TryGetValue(key, out var current) && ReferenceEquals(current, p)) active.Remove(key);
            if ((uint)p.whoAmI < activeKeys.Length && activeKeys[p.whoAmI] == key) activeKeys[p.whoAmI] = default;
            if (!Eligible(p)) { if (!recent.ContainsKey(key)) histories.Remove(key); return; }
            if (recent.ContainsKey(key)) return;
            var old = recentKeys[recentCursor];
            if (old.Session != 0) { recent.Remove(old); histories.Remove(old); }
            recentKeys[recentCursor] = key; recentCursor = (recentCursor + 1) % RecentCapacity;
            recent[key] = new PsychicHitSource(p, tag);
        }

        internal static bool TryGet(int owner, uint stamp, int identity, int type, uint session, out PsychicHitSource source)
        {
            source = default;
            var key = (owner, session, stamp);
            if (active.TryGetValue(key, out Projectile p))
            {
                var tag = p.GetGlobalProjectile<PsychicPelletSourceGlobal>();
                if (p.active && p.owner == owner && p.identity == identity && p.type == type
                    && tag.Stamp == stamp && Eligible(p))
                {
                    source = new PsychicHitSource(p, tag);
                    return source.Session == session && source.Owner == owner;
                }
            }
            if (!recent.TryGetValue(key, out source)) return false;
            return source.Owner == owner && source.Stamp == stamp && source.Identity == identity
                && source.Type == type && source.Session == session
                && unchecked(PsychicFieldAuthority.Tick - source.RetiredTick) <= 120;
        }

        internal static bool AcceptHit(PsychicHitSource source, NPC target)
        {
            float allowance = Math.Max(2400f, source.Width + source.Height + target.width + target.height
                + (source.Velocity.Length() + target.velocity.Length()) * 120f);
            if (!float.IsFinite(allowance) || !float.IsFinite(source.Center.X) || !float.IsFinite(source.Center.Y)
                || Vector2.DistanceSquared(source.Center, target.Center) > allowance * allowance) return false;
            var key = (source.Owner, source.Session, source.Stamp);
            if (!histories.TryGetValue(key, out var history)) histories.Add(key, history = new HitHistory());
            int slot = target.whoAmI;
            uint lifetime = target.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime, tick = PsychicFieldAuthority.Tick;
            if (history.Lifetimes[slot] == lifetime && (source.HitCooldown < 0
                || unchecked(tick - history.Ticks[slot]) < source.HitCooldown)) return false;
            history.Lifetimes[slot] = lifetime; history.Ticks[slot] = tick; return true;
        }

        internal static bool TryOriginalParent(int owner, uint stamp, int identity, uint session, out int damage)
        {
            damage = 0;
            if (TryGet(owner, stamp, identity, ModContent.ProjectileType<Psychic>(), session, out var psychic))
            { damage = psychic.Damage; return true; }
            if (!active.TryGetValue((owner, session, stamp), out Projectile parent)
                || !Psychic.IsCurrentProjectile(parent, owner, identity)
                || parent.ModProjectile is not LocatorPellet { IsGoverned: false } pellet
                || (pellet.IsPsychicPellet && !pellet.IsPsychicWaiting)) return false;
            var tag = parent.GetGlobalProjectile<PsychicPelletSourceGlobal>();
            if (!tag.OriginalPsychicPellet || tag.Stamp != stamp || tag.OwnerSession != session || tag.BaselineDamage <= 0) return false;
            damage = tag.BaselineDamage;
            return true;
        }
    }

    public sealed class PsychicPelletSourceGlobal : GlobalProjectile
    {
        public override bool InstancePerEntity => true;
        internal uint Stamp;
        internal uint OwnerSession;
        internal bool OriginalPsychicPellet;
        internal int BaselineDamage;
        private uint parentStamp;
        private int parentIdentity;

        public override void OnSpawn(Projectile projectile, IEntitySource source)
        {
            Stamp = projectile.owner == Main.myPlayer ? PsychicPelletSources.NextStamp() : 0;
            OriginalPsychicPellet = projectile.ModProjectile is LocatorPellet { IsGoverned: false }
                && source is EntitySource_Parent parent && parent.Entity is Projectile originParent
                && originParent.owner == projectile.owner
                && (originParent.ModProjectile is Psychic
                    || originParent.ModProjectile is LocatorPellet { IsGoverned: false, IsPsychicWaiting: true }
                        && originParent.GetGlobalProjectile<PsychicPelletSourceGlobal>().OriginalPsychicPellet);
            BaselineDamage = OriginalPsychicPellet ? Math.Max(1, projectile.damage) : 0;
            if (OriginalPsychicPellet && source is EntitySource_Parent origin && origin.Entity is Projectile parentProjectile)
            {
                parentStamp = parentProjectile.GetGlobalProjectile<PsychicPelletSourceGlobal>().Stamp;
                parentIdentity = parentProjectile.identity;
            }
            PsychicPelletSources.Register(projectile, this);
        }

        public override void SendExtraAI(Projectile projectile, BitWriter bitWriter, BinaryWriter writer)
        {
            bitWriter.WriteBit(Stamp != 0);
            if (Stamp == 0) return;
            writer.Write(Stamp); bitWriter.WriteBit(OriginalPsychicPellet);
            if (OriginalPsychicPellet) { writer.Write(parentStamp); writer.Write(parentIdentity); }
        }

        public override void ReceiveExtraAI(Projectile projectile, BitReader bitReader, BinaryReader reader)
        {
            if (!bitReader.ReadBit()) return;
            uint stamp = reader.ReadUInt32(); bool original = bitReader.ReadBit();
            uint receivedParentStamp = original ? reader.ReadUInt32() : 0;
            int receivedParentIdentity = original ? reader.ReadInt32() : 0;
            if (stamp == 0 || (Stamp != 0 && Stamp != stamp)) return;
            if (Stamp == 0)
            {
                Stamp = stamp;
                OriginalPsychicPellet = original && projectile.ModProjectile is LocatorPellet { IsGoverned: false };
                BaselineDamage = OriginalPsychicPellet ? Math.Max(1, projectile.damage) : 0;
                parentStamp = receivedParentStamp; parentIdentity = receivedParentIdentity;
                if (Main.netMode == NetmodeID.Server && OriginalPsychicPellet)
                {
                    OriginalPsychicPellet = PsychicPelletSources.TryOriginalParent(projectile.owner, parentStamp, parentIdentity,
                        PsychicFieldAuthority.Session(projectile.owner), out int baseline);
                    BaselineDamage = OriginalPsychicPellet ? baseline : 0;
                }
            }
            PsychicPelletSources.Register(projectile, this);
        }

        public override void Kill(Projectile projectile, int timeLeft) => PsychicPelletSources.Retire(projectile, this);
    }
}
