using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.SubWorlds;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private bool trainingObservation;
        private bool trainingPriorRelaxed;
        private bool IsTrainingObservation => trainingObservation && TrainingDimensionTravel.InTraining
            && TrainingDimensionSession.Observing && Main.netMode == Terraria.ID.NetmodeID.SinglePlayer;
        internal IReadOnlyList<Vector2> TrainingFollowRoute => _followPath;
        internal void CopyTrainingFollowOrder(Saria previous)
        {
            SetRelaxedFollow(previous.RelaxedFollowEnabled);
            SetRoamOrder(previous.RoamOrder);
            SicknessBar = previous.SicknessBar;
            condition = previous.condition;
        }
        private Player GetFollowTargetPlayer(Player owner) => IsTrainingObservation
            ? TrainingDimensionSession.FollowTarget(owner) : owner;

        internal void BeginTrainingObservation()
        {
            if (!TrainingDimensionTravel.InTraining || Main.myPlayer != Projectile.owner) return;
            if (!trainingObservation) trainingPriorRelaxed = RelaxedFollowEnabled;
            trainingObservation = true;
            _linkCableManual = _linkCableFollow = false;
            Main.player[Projectile.owner].Fairy().LinkCableTarget = Vector2.Zero;
            if (FreeRoaming) return;  // the course tries out whichever way of following she has been given
            SetRelaxedFollow(true);
            Follow = true;
        }

        internal void EndTrainingObservation()
        {
            if (!trainingObservation) return;
            trainingObservation = false;
            SetRelaxedFollow(trainingPriorRelaxed);
        }

        internal void ResetTrainingMovement(Vector2 navigationPosition)
        {
            Projectile.Center = navigationPosition - new Vector2(0, SariaNavRefOffsetY);
            Projectile.velocity = Vector2.Zero;
            Main.player[Projectile.owner].Fairy().LinkCableTarget = Vector2.Zero;
            _linkCableManual = _linkCableFollow = false;
            ResetFollowTrail();
            ResetLinkCableJump();
            roamMind?.Rest();
            Projectile.netUpdate = true;
        }

        internal bool PrepareTrainingForm(int form)
        {
            if (Transform == form && !IsTransforming) return true;
            if (!IsSummonWeakened && !IsTransforming && !Cursed && !Sleep && Eating <= 0 && !Sneezing)
            {
                PendingTransform = form;
                TransformTimer = TransformDuration;
                Projectile.netUpdate = true;
            }
            return false;
        }

        internal bool TrainingCanAdvance => CanMove > 0 && !IsLinkCableMovementStateBlocked() && !IsTransforming;
    }
}
