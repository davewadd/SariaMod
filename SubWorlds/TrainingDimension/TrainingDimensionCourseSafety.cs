using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.SubWorlds
{
    public sealed class TrainingDimensionCourseSafety : ModSystem
    {
        private static Vector2 recovery = TrainingDimensionCourse.Point(282, 228);

        internal static bool OutsideCourse(Vector2 nav) => nav.X < 220 * 16 || nav.X > (TrainingDimensionCourse.Width - 160) * 16
            || nav.Y < 80 * 16 || nav.Y > (nav.X < 1076 * 16 ? 254 : 406) * 16;

        internal static void SetRecovery(Vector2 nav) => recovery = nav;

        public override void PostUpdateProjectiles()
        {
            if (!TrainingDimensionTravel.InTraining || !TrainingDimensionSession.Started
                || !Main.LocalPlayer.Fairy().TryGetOwnedSaria(out Saria saria, out Projectile projectile)) return;
            Vector2 nav = projectile.Center + new Vector2(0, 18);
            if (OutsideCourse(nav))
            {
                TrainingDimensionRecorder.Event("course-recovery", new { from = nav, to = recovery });
                saria.ResetTrainingMovement(recovery);
                TrainingDimensionSession.RecoveredFromVoid();
            }
            else if (SariaLinkCableMotion.IsGrounded(projectile.position, projectile.width,
                false, projectile.spriteDirection, projectile.velocity.X))
                recovery = nav;
        }

        public override void Load() => On.Terraria.NPC.AI += AimScriptedEncounter;
        public override void Unload() => On.Terraria.NPC.AI -= AimScriptedEncounter;

        private static void AimScriptedEncounter(On.Terraria.NPC.orig_AI orig, NPC npc)
        {
            if (!TrainingDimensionTravel.InTraining || !TrainingDimensionSession.Started
                || !npc.GetGlobalNPC<TrainingDimensionEncounter>().TrainingSpawn)
            { orig(npc); return; }
            // Native enemy AI reads the simulated player's location only during
            // this scripted encounter. Restore before player physics, contact,
            // networking, drawing or any recording of the actual character.
            WithSimulatedPlayer(Main.LocalPlayer, TrainingDimensionSession.Dot, () => orig(npc));
        }

        internal static void WithSimulatedPlayer(Player player, Vector2 center, System.Action action)
        {
            Vector2 position = player.position;
            Vector2 velocity = player.velocity;
            bool dayTime = Main.dayTime;
            try
            {
                player.Center = center;
                player.velocity = Vector2.Zero;
                Main.dayTime = false;
                action();
            }
            finally
            {
                player.position = position;
                player.velocity = velocity;
                Main.dayTime = dayTime;
            }
        }
    }
}
