using SariaMod.Netcode.SariaSoundSync;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        /// <summary>Last eating frame of Eating 3 and 4 (F38).</summary>
        internal const int EatingFrameCount = SariaEatingLayout.FrameCount;
        private const int EatingStep2Frame = 24;
        private const int EatingFogFrame = 26;

        /// <summary>
        /// Eating counter: 0 when not eating, F1 to F38 while Eating is 3 or 4.
        /// The owner advances it in the frame step at the old eating frame rate
        /// and it is synced in ExtraAI. Every eating part and event follows it;
        /// the body frame loops 0 to 3 along the Bob row.
        /// </summary>
        public int EatingFrame;
        private int eatingFrameToSync;

        /// <summary>0-based eating frame (F1 = 0), matching the old eating frame numbers.</summary>
        internal int EatingFrameIndex => SariaEatingLayout.ClampFrame(EatingFrame - 1);

        /// <summary>Eating 3 or 4 with the counter under 60 and the body frame under 4.</summary>
        internal bool IsEatingAnimationActive => (Eating == 3 || Eating == 4) && EatingFrame < 60 && Projectile.frame < 4;

        /// <summary>The frame the old eating sheets showed (the counter frame while eating), otherwise projectile.frame.</summary>
        internal int EatingAwareFrame => IsEatingAnimationActive ? EatingFrameIndex : Projectile.frame;

        private bool IsEatingFogFrame => EatingFrame == EatingFogFrame && (Eating == 3 || Eating == 4);

        private bool IsEatingEndFrame => EatingFrame == EatingFrameCount && (Eating == 3 || Eating == 4);

        /// <summary>
        /// Owner frame step while Eating is 3 or 4: advances the counter, sets the
        /// body frame from it and plays Step2 on F24. Returns false when not eating.
        /// </summary>
        private bool AdvanceEatingFrame()
        {
            if (Eating != 3 && Eating != 4)
                return false;
            if (EatingFrame < EatingFrameCount)
                EatingFrame++;
            Projectile.frame = (EatingFrame - 1) % 4;
            if (EatingFrame == EatingStep2Frame && !Sleep)
                PlaySyncedSariaSound(SariaSoundId.Step2);
            return true;
        }
    }
}
