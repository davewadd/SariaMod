using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class PsychicFieldCrossingVisuals : ModSystem
    {
        private const int PatchLimit = 64, CooldownTicks = 30, RippleTicks = 48;
        private const float PatchRadius = 160f, MaximumStep = 192f;
        private struct Actor
        {
            internal object Entity;
            internal ulong Tick, Token;
            internal int Type;
            internal Vector2 Center;
        }
        private struct Field
        {
            internal ulong Tick, World, Id;
            internal uint Session;
            internal Vector2 Center, Previous;
            internal bool Primed;
        }
        private struct Patch
        {
            internal bool Active;
            internal ulong Tick;
            internal Vector2 Position;
        }
        private static readonly Actor[] players = new Actor[Main.maxPlayers];
        private static readonly Actor[] enemies = new Actor[Main.maxNPCs];
        private static readonly Actor[] companions = new Actor[Main.maxProjectiles];
        private static readonly Field[] records = new Field[Main.maxProjectiles];
        private static readonly Patch[] patches = new Patch[PatchLimit];
        private static readonly List<Projectile> fields = new(12);
        private static readonly PsychicFieldGapGeometry crossingGap = new();
        private static readonly SoundStyle crossingSound = SoundID.Item8 with
            { Volume = .28f, Pitch = -.35f, PitchVariance = .12f, MaxInstances = PatchLimit };
        private static ulong updated = ulong.MaxValue;
        internal static int ActiveRipples { get; private set; }

        public override void PostSetupContent() { if (!Main.dedServ) crossingSound.GetRandomSound(); }
        public override void PostUpdateEverything() => UpdateVisuals();
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload() => Clear();
        internal static void Clear()
        {
            Array.Clear(players, 0, players.Length); Array.Clear(enemies, 0, enemies.Length);
            Array.Clear(companions, 0, companions.Length); Array.Clear(records, 0, records.Length);
            Array.Clear(patches, 0, patches.Length); fields.Clear(); updated = ulong.MaxValue; ActiveRipples = 0;
            crossingGap.Prepare(ReadOnlySpan<Vector2>.Empty);
        }
        private static bool Finite(Vector2 position) => float.IsFinite(position.X) && float.IsFinite(position.Y);
        internal static void UpdateVisuals()
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu || updated == Main.GameUpdateCount) return;
            using var measurement = global::SariaMod.Diagnostics.PsychicReserveDiagnostics.MeasureCrossings();
            updated = Main.GameUpdateCount;
            ActiveRipples = 0;
            for (int i = 0; i < patches.Length; i++)
            {
                if (patches[i].Active && updated - patches[i].Tick >= RippleTicks) patches[i].Active = false;
                if (patches[i].Active) ActiveRipples++;
            }
            PsychicFieldSystem.CopyActiveFields(fields);
            if (fields.Count == 0) { ClearActors(); return; }
            foreach (Projectile p in fields)
            {
                var field = (PsychicFieldProjectile)p.ModProjectile;
                ref Field record = ref records[p.whoAmI];
                Vector2 center = field.DrawingCenter;
                bool same = record.Tick + 1 == updated && record.World == field.FieldWorld
                    && record.Id == field.FieldId && record.Session == field.OwnerSession;
                record.Primed = same && Finite(center) && Vector2.DistanceSquared(center, record.Center) <= MaximumStep * MaximumStep;
                record.Previous = record.Center; record.Center = center; record.Tick = updated;
                record.World = field.FieldWorld; record.Id = field.FieldId; record.Session = field.OwnerSession;
            }
            for (int i = 0; i < players.Length; i++)
            {
                Player p = Main.player[i];
                if (p == null || !p.active || p.dead) { players[i] = default; continue; }
                if (p.teleportTime > 0f) players[i] = default;
                Track(ref players[i], p, 0, 0, p.Center);
            }
            for (int i = 0; i < enemies.Length; i++)
            {
                NPC n = Main.npc[i];
                if (n == null || !n.active || n.friendly || n.life <= 0) { enemies[i] = default; continue; }
                Track(ref enemies[i], n, n.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime, n.type, n.Center);
            }
            for (int i = 0; i < companions.Length; i++)
            {
                Projectile p = Main.projectile[i];
                if (p == null || !p.active || p.ModProjectile is not Saria) { companions[i] = default; continue; }
                Track(ref companions[i], p.ModProjectile, ((ulong)(uint)p.identity << 32) | (uint)p.owner, p.type, p.Center);
            }
            fields.Clear();
        }
        private static void ClearActors()
        {
            Array.Clear(players, 0, players.Length); Array.Clear(enemies, 0, enemies.Length);
            Array.Clear(companions, 0, companions.Length);
        }
        private static void Track(ref Actor actor, object entity, ulong token, int type, Vector2 center)
        {
            bool sweep = ReferenceEquals(actor.Entity, entity) && actor.Token == token && actor.Type == type
                && actor.Tick + 1 == updated && Finite(center) && Finite(actor.Center)
                && Vector2.DistanceSquared(center, actor.Center) <= MaximumStep * MaximumStep;
            if (sweep)
                foreach (Projectile p in fields)
                {
                    ref Field field = ref records[p.whoAmI];
                    if (!field.Primed) continue;
                    Vector2 a = actor.Center - field.Previous, b = center - field.Center;
                    float reach = PsychicFieldSystem.FieldRadius + MaximumStep * 2f;
                    if (a.LengthSquared() > reach * reach) continue;
                    if (!TryCrossing(a, b, out float fraction)) continue;
                    Vector2 contact = Vector2.Lerp(field.Previous, field.Center, fraction)
                        + Vector2.Lerp(a, b, fraction).SafeNormalize(Vector2.UnitX) * PsychicFieldSystem.FieldRadius;
                    if (!Exposed(p, contact) || !Nearby(contact)) continue;
                    if (AddRipple(contact)) SoundEngine.PlaySound(crossingSound, contact);
                }
            actor = new Actor { Entity = entity, Token = token, Type = type, Tick = updated, Center = center };
        }
        internal static bool TryCrossing(Vector2 a, Vector2 b, out float fraction)
        {
            fraction = 0f;
            if (!Finite(a) || !Finite(b)) return false;
            Vector2 delta = b - a;
            float length = delta.LengthSquared();
            if (length < .001f) return false;
            float projection = Vector2.Dot(a, delta);
            float radius = PsychicFieldSystem.FieldRadius;
            float discriminant = projection * projection - length * (a.LengthSquared() - radius * radius);
            if (discriminant <= 0f) return false;
            float root = MathF.Sqrt(discriminant);
            float first = (-projection - root) / length, second = (-projection + root) / length;
            fraction = first > .0001f && first <= 1f ? first : second;
            return fraction > .0001f && fraction <= 1f;
        }
        private static bool Exposed(Projectile field, Vector2 contact)
        {
            Vector2 outward = (contact - records[field.whoAmI].Center).SafeNormalize(Vector2.UnitY);
            PsychicFieldDrawSystem.PrepareVisualGap(field, crossingGap);
            if (crossingGap.Contains(contact + outward * .5f)) return false;
            foreach (Projectile other in fields)
                if (other != field && PsychicFieldSystem.AreFieldsLinked(field, other)
                    && Vector2.DistanceSquared(contact, records[other.whoAmI].Center) < 620f * 620f) return false;
            return true;
        }
        private static bool Nearby(Vector2 contact)
        {
            float zoom = Math.Max(.1f, Main.GameViewMatrix.Zoom.X);
            Vector2 middle = Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) * .5f;
            float reach = Math.Max(Main.screenWidth, Main.screenHeight) / zoom * .65f + 300f;
            return Vector2.DistanceSquared(contact, middle) <= reach * reach;
        }
        internal static bool AddRipple(Vector2 contact)
        {
            if (!Finite(contact)) return false;
            int free = -1;
            for (int i = 0; i < patches.Length; i++)
            {
                ref Patch patch = ref patches[i];
                if (!patch.Active || Main.GameUpdateCount - patch.Tick >= RippleTicks) { if (free < 0) free = i; continue; }
                if (Vector2.DistanceSquared(contact, patch.Position) >= PatchRadius * PatchRadius) continue;
                if (Main.GameUpdateCount - patch.Tick < CooldownTicks) return false;
                free = i;
            }
            if (free < 0) return false;
            if (!patches[free].Active || Main.GameUpdateCount - patches[free].Tick >= RippleTicks) ActiveRipples++;
            patches[free] = new Patch { Active = true, Tick = Main.GameUpdateCount, Position = contact };
            return true;
        }
        internal static float Displacement(Vector2 position)
        {
            if (ActiveRipples == 0) return 0f;
            float value = 0;
            for (int i = 0; i < patches.Length; i++)
            {
                ref Patch patch = ref patches[i];
                if (!patch.Active) continue;
                float age = Main.GameUpdateCount - patch.Tick;
                if (age >= RippleTicks) continue;
                float distanceSquared = Vector2.DistanceSquared(position, patch.Position), reach = 70f + age * 3f;
                if (distanceSquared >= reach * reach) continue;
                float distance = MathF.Sqrt(distanceSquared);
                float envelope = 1f - age / RippleTicks;
                value += MathF.Sin(distance * .055f - age * .36f) * 12f * envelope * envelope
                    * (1f - PsychicVisuals.Smooth(distance / reach));
            }
            return Math.Clamp(value, -18f, 18f);
        }
    }
}
