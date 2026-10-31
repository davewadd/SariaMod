using System;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Xna.Framework;
using SariaMod.Gores;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    internal sealed class PsychicEnemyMovement : ModSystem
    {
        private struct Hold
        {
            internal NPC Npc;
            internal int Type;
            internal ulong RequestedTick, AppliedTick;
            internal bool Applied, Lifting, RestoreHorizontal;
            internal float VerticalSpeed, Slowdown, Control, UnslowedX, SlowedX;
        }

        private static readonly Hold[] holds = new Hold[Main.maxNPCs];
        // A hold that misses a few updates (an enemy at the edge of a cast's area)
        // keeps its lift state instead of restarting it. It still has no movement
        // effect on the missed updates.
        private const ulong GraceTicks = 4;
        private static readonly Func<float> readGravity = CreateGravityReader();

        private static Func<float> CreateGravityReader()
        {
            FieldInfo field = typeof(NPC).GetField("gravity", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                ?? throw new MissingFieldException(typeof(NPC).FullName, "gravity");
            var reader = new DynamicMethod("ReadPsychicNpcGravity", typeof(float), Type.EmptyTypes, typeof(NPC), true);
            ILGenerator il = reader.GetILGenerator();
            il.Emit(OpCodes.Ldsfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<float>)reader.CreateDelegate(typeof(Func<float>));
        }

        internal static float DamageFraction(NPC npc, int damage, int armorPenetration)
        {
            NPC root = NpcFrozenController.FindLeader(npc) ?? npc;
            int defense = Math.Max(0, npc.defense - (npc.ichor ? 15 : 0) - (npc.betsysCurse ? 40 : 0));
            double incoming = Math.Max(0, damage) + (double)npc.checkArmorPenetration(armorPenetration);
            if (FrozenNPCVisualManager.HasChilledGoreEffect(npc.whoAmI)) incoming += defense * .1d;
            // Use the normal noncritical hit, without rolling damage or invoking hit hooks.
            double dealt = Math.Max(1d, incoming - defense * .5d) * Math.Max(1f, npc.takenDamageMultiplier);
            return (float)Math.Clamp(dealt / Math.Max(1, root.lifeMax), 0d, 1d);
        }

        // Runs on the server and on every client, so each client predicts the same
        // hold the server applies; the server's 15-tick NPC sync corrects drift.
        // (Server-only holds made clients move the enemy freely between syncs.)
        internal static void Request(NPC npc, int damage, int armorPenetration = 0)
        {
            if ((uint)npc.whoAmI >= holds.Length) return;
            float fraction = DamageFraction(npc, damage, armorPenetration);
            // A segment retains its damage area; only its head receives movement control.
            npc = NpcFrozenController.FindLeader(npc) ?? npc;
            ref Hold hold = ref holds[npc.whoAmI];
            ulong tick = Main.GameUpdateCount;
            if (!ReferenceEquals(hold.Npc, npc) || hold.Type != npc.type || tick - hold.RequestedTick > GraceTicks)
                hold = new Hold { Npc = npc, Type = npc.type };
            float slowdown = fraction <= .1f ? .05f : fraction <= .25f
                ? MathHelper.Lerp(.05f, .35f, (fraction - .1f) / .15f)
                : MathHelper.Lerp(.35f, 1f, (fraction - .25f) / .75f);
            float control = fraction > (npc.boss ? .5f : .25f) ? (fraction - .25f) / .75f : 0f;
            // Multiple affected segments or casts cannot multiply the restraint.
            bool sameTick = hold.RequestedTick == tick;
            hold.Slowdown = sameTick ? Math.Max(hold.Slowdown, slowdown) : slowdown;
            hold.Control = sameTick ? Math.Max(hold.Control, control) : control;
            hold.RequestedTick = tick;
        }

        internal static void Apply(NPC npc)
        {
            if ((uint)npc.whoAmI >= holds.Length) return;
            ref Hold hold = ref holds[npc.whoAmI];
            if (hold.Npc == null) return;
            ulong tick = Main.GameUpdateCount;
            // Projectile AI requests the hold after NPCs have moved. Consume it
            // on the next NPC update, with no movement effect after it expires.
            if (!ReferenceEquals(hold.Npc, npc) || hold.Type != npc.type || !npc.active
                || !npc.CanBeChasedBy())
            {
                hold = default;
                return;
            }
            ulong idle = tick - hold.RequestedTick;
            if (idle > 1)
            {
                if (idle > GraceTicks) hold = default;
                return;
            }
            if (hold.Applied && hold.AppliedTick == tick) return;
            hold.Applied = true;
            hold.AppliedTick = tick;

            hold.UnslowedX = npc.velocity.X;
            npc.velocity.X *= 1f - hold.Slowdown;
            hold.RestoreHorizontal = hold.Control <= 0f;
            hold.SlowedX = npc.velocity.X;
            if (hold.Control <= 0f)
                hold.Lifting = false;
            else
            {
                float speedLimit = 4f * (1f - hold.Control);
                npc.velocity.X = Math.Clamp(npc.velocity.X, -speedLimit, speedLimit);
                if (!hold.Lifting) hold.VerticalSpeed = Math.Clamp(npc.velocity.Y, -speedLimit, speedLimit);
                hold.Lifting = true;
                hold.VerticalSpeed = MathHelper.Lerp(hold.VerticalSpeed, -.2f * hold.Control, .1f + .15f * hold.Control);
                hold.VerticalSpeed = Math.Clamp(hold.VerticalSpeed, Math.Min(-.2f, -speedLimit), speedLimit);
                // PostAI runs immediately before native gravity and collision.
                // NPC.gravity belongs to this NPC only while its update is running.
                npc.velocity.Y = hold.VerticalSpeed - (npc.noGravity ? 0f : readGravity());
            }
            if (Main.netMode != NetmodeID.MultiplayerClient && tick % 15 == 0) npc.netUpdate = true;
        }

        internal static void Restore(NPC npc)
        {
            if ((uint)npc.whoAmI >= holds.Length) return;
            ref Hold hold = ref holds[npc.whoAmI];
            if (!hold.RestoreHorizontal || hold.AppliedTick == Main.GameUpdateCount) return;
            // A weak slow changes this frame's travel, not next frame's AI input.
            // Leave collision responses and knockback from other attacks intact.
            if (ReferenceEquals(hold.Npc, npc) && hold.Type == npc.type && npc.active && npc.velocity.X == hold.SlowedX)
                npc.velocity.X = hold.UnslowedX;
            hold.RestoreHorizontal = false;
        }

        public override void OnWorldUnload() => Array.Clear(holds, 0, holds.Length);
        public override void Unload() => Array.Clear(holds, 0, holds.Length);
    }
}
