using System;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Hits go through one hidden LocatorPellet projectile (a stand-in) and the
    // vanilla Projectile.Damage, so every hook a projectile pellet's hit runs
    // still runs: LocatorPellet.ModifyHitNPC (buffs, sound, XP, spend), the
    // Fairy and other mods' globals, crits, whip tags, knockback, damage
    // variance and StrikeNPC.
    //
    // The stand-in is made with new Projectile() + SetDefaults only: it never
    // spawns (no OnSpawn), is never in Main.projectile, and its whoAmI is the
    // unused sentinel index Main.maxProjectiles. It never reaches
    // Projectile.Kill (which would clear the identity map entry of a real
    // projectile); in stand-in mode ModifyHitNPC reports the hit instead.
    //
    // Deliberate change: the test covers the whole path of the update (the box
    // the hitbox swept from its start to its end position), so a fast pellet no
    // longer skips a small enemy between two updates. Only updates in which the
    // pellet is harmful today (after startup, with a target, not recalling) test.
    //
    // Strike budget (DEBUG, waiting for the user's approval; 2026-10-31): a volley
    // reaching a crowd ran up to about 200 strikes in one tick (Damage 16 ms plus
    // the hit effects). At most StrikeBudget strikes run per tick. A pellet that
    // touches an enemy after that goes back to where its update started and tries
    // again next tick; it is homing on that enemy, so the hit lands a tick or two
    // later instead of being lost.
    public sealed partial class PsychicPelletSwarm
    {
        // 64 until 2026-10-31 evening: recording 20261031-215516 showed 64
        // strikes costing 11.5 ms in one tick (about 0.18 ms each, inside the
        // native hit pass). 32 halves the worst tick; a 999 volley still lands
        // within about half a second.
        private const int StrikeBudget = 32;
        private static int strikesThisTick;
        private static LocatorPellet hitPellet;
        private static readonly int[] npcCandidates = new int[Main.maxNPCs];
        private static readonly int[] hitOrder = new int[Main.maxNPCs];
        private static readonly float[] hitTimes = new float[Main.maxNPCs];

        private static LocatorPellet CreateStandIn()
        {
            var projectile = new Projectile();
            projectile.SetDefaults(ModContent.ProjectileType<LocatorPellet>());
            projectile.whoAmI = Main.maxProjectiles;
            projectile.active = false;
            var pellet = (LocatorPellet)projectile.ModProjectile;
            pellet.MarkSwarmStandIn();
            return pellet;
        }

        // Returns true when the record hit and ended.
        private static bool TryHit(int slot, int numUpdates, Vector2 from, Vector2 to)
        {
            float minX = Math.Min(from.X, to.X), minY = Math.Min(from.Y, to.Y);
            float maxX = Math.Max(from.X, to.X) + PelletWidth, maxY = Math.Max(from.Y, to.Y) + PelletHeight;
            int found = LocatorPelletFastPath.CollectTouchingNpcs(minX, minY, maxX, maxY, npcCandidates);
            if (found == 0) return false;

            // Real contacts only, ordered by where along the path they begin.
            int contacts = 0;
            for (int i = 0; i < found; i++)
            {
                NPC npc = Main.npc[npcCandidates[i]];
                if (!npc.active || !EntryTime(from, to, npc.Hitbox, out float time)) continue;
                int at = contacts++;
                while (at > 0 && hitTimes[at - 1] > time)
                {
                    hitTimes[at] = hitTimes[at - 1];
                    hitOrder[at] = hitOrder[at - 1];
                    at--;
                }
                hitTimes[at] = time;
                hitOrder[at] = npcCandidates[i];
            }
            if (contacts == 0) return false;

            // One scope for the pass; the Projectile.Damage detour inside nests
            // in it (LocatorPelletCombatDiagnostics), so it is not timed twice.
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorPelletDamage);
            for (int i = 0; i < contacts; i++)
            {
                if (strikesThisTick >= StrikeBudget)
                {
                    positions[slot] = from;
                    PsychicPelletSwarmDiagnostics.RecordHeld();
                    return false;
                }
                strikesThisTick++;
                PsychicPelletSwarmDiagnostics.RecordStrike();
                if (StrikeFrom(slot, numUpdates, Vector2.Lerp(from, to, hitTimes[i]))) return true;
            }
            return false;
        }

        // The first point (0..1 along from -> to) where the pellet's hitbox
        // overlaps the NPC hitbox as Projectile.Damage sees it: the pellet
        // position is truncated to whole pixels and Rectangle.Intersects is strict.
        // Per axis: (int)position + size > npc and (int)position < npc + npcSize,
        // so position lies in [npc - (size - 1), npc + npcSize). The inset keeps
        // the interpolated contact point inside after float rounding.
        private static bool EntryTime(Vector2 from, Vector2 to, Rectangle npc, out float time)
        {
            const float inset = .01f;
            float enter = 0f, exit = 1f;
            time = 0f;
            if (!Slab(from.X, to.X - from.X, npc.X - (PelletWidth - 1) + inset, npc.X + npc.Width - inset,
                ref enter, ref exit)) return false;
            if (!Slab(from.Y, to.Y - from.Y, npc.Y - (PelletHeight - 1) + inset, npc.Y + npc.Height - inset,
                ref enter, ref exit)) return false;
            time = enter;
            return true;
        }

        private static bool Slab(float start, float delta, float low, float high, ref float enter, ref float exit)
        {
            if (low > high) return false;
            if (Math.Abs(delta) < 1e-6f) return start >= low && start <= high;
            float a = (low - start) / delta, b = (high - start) / delta;
            if (a > b) { float swap = a; a = b; b = swap; }
            if (a > enter) enter = a;
            if (b < exit) exit = b;
            return enter <= exit;
        }

        // Loads the record into the stand-in at the contact point and runs the
        // vanilla damage pass. Order as today: spend (MarkExtraHit), buffs,
        // sound, XP and gore inside ModifyHitNPC, then the end of the pellet
        // (Finish(false) once, tail cleared) here.
        private static bool StrikeFrom(int slot, int numUpdates, Vector2 position)
        {
            LocatorPellet pellet = hitPellet ??= CreateStandIn();
            Projectile projectile = pellet.Projectile;
            PsychicPelletAccount account = accounts[slot];
            Vector2 velocity = velocities[slot];
            // Every per-pellet field of the shared stand-in is set again here.
            pellet.LoadSwarmStandIn(worlds[slot], account);
            projectile.active = true;
            projectile.whoAmI = Main.maxProjectiles;
            projectile.owner = account.Owner;
            projectile.position = position;
            projectile.velocity = velocity;
            projectile.numUpdates = numUpdates;
            projectile.timeLeft = timeLeft[slot];
            projectile.scale = scales[slot];
            projectile.alpha = alphas[slot];
            projectile.rotation = rotations[slot];
            projectile.friendly = true;
            projectile.hostile = false;
            projectile.knockBack = 10f;
            // Projectile.Update sets direction from the moved velocity, and
            // Damage uses it as the hit direction.
            projectile.direction = velocity.X < 0f ? -1 : 1;
            projectile.penetrate = 1;
            projectile.usesLocalNPCImmunity = true;
            projectile.localNPCHitCooldown = 7;
            Array.Clear(projectile.localNPCImmunity, 0, projectile.localNPCImmunity.Length);
            projectile.Fairy().TestingStaffDamageOverride = account.Damage;
            projectile.Damage();
            bool struck = pellet.SwarmStandInStruck;
            projectile.active = false;
            if (!struck) return false;
            extraHit[slot] = true;
            Kill(slot);
            return true;
        }
    }
}
