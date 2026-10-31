using System;
using Microsoft.Xna.Framework;

namespace SariaMod.UI
{
    internal struct SariaScrollMotion
    {
        private float target;
        private bool moving;

        internal bool ApplyWheel(float position, int wheel, float rowHeight, float maximum)
        {
            if (wheel == 0) return false;
            float previousTarget = moving ? Math.Clamp(target, 0f, maximum) : position;
            float start = previousTarget;
            // Reversing the wheel should reverse the visible motion immediately.
            if ((start - position) * wheel > 0f) start = position;
            target = Math.Clamp(start - wheel / 120f * rowHeight, 0f, maximum);
            moving = true;
            return Math.Abs(target - previousTarget) > 0.01f;
        }

        internal float Advance(float position, float maximum, GameTime gameTime)
        {
            position = Math.Clamp(position, 0f, maximum);
            if (!moving) return position;
            target = Math.Clamp(target, 0f, maximum);
            float seconds = (float)Math.Clamp(gameTime.ElapsedGameTime.TotalSeconds, 0d, 0.05d);
            if (seconds <= 0f) return position;
            position += (target - position) * (1f - MathF.Exp(-20f * seconds));
            if (Math.Abs(target - position) <= 0.25f)
            {
                position = target;
                moving = false;
            }
            return position;
        }

        internal void Reset()
        {
            target = 0f;
            moving = false;
        }
    }
}
